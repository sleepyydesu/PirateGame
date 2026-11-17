using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

// ----------------------------------------------------------------------------------------
// Save data. Every field must stay JsonUtility-friendly (public fields, [Serializable],
// List<T> instead of arrays/dictionaries). When you add, rename or reinterpret a field,
// bump SaveData.CurrentVersion and add a step to SaveSystem.Migrate.
// ----------------------------------------------------------------------------------------

[Serializable]
public class ObjectiveProgress
{
    public string id;          // e.g. "find_the_map"
    public int progress;       // e.g. 3 (of 5 crates destroyed)
    public bool completed;
}

[Serializable]
public class QuestSaveEntry
{
    public string id;
    public int status;         // PirateGame.Quests.QuestStatus as int
    public int stageIndex = -1;
    public int progress;
    public int chosenReward = -1;
}

[Serializable]
public class QuestSaveData
{
    public bool hasData;       // false until a QuestManager has written once
    public List<QuestSaveEntry> entries = new();
    public List<string> flags = new();
    public string trackedQuestId = "";
}

[Serializable]
public class ItemStackSave
{
    public string id;
    public int count;
}

[Serializable]
public class InventorySaveData
{
    public bool hasData;
    public int gold;
    public List<ItemStackSave> items = new();
}

[Serializable]
public class ShopDiscountSave
{
    public string shopId;
    public float discount;
}

[Serializable]
public class UpgradesSaveData
{
    public bool hasData;
    public float weaponDamageBonus;
    public List<ShopDiscountSave> shopDiscounts = new();
}

[Serializable]
public class ProgressionSaveData
{
    public bool hasData;
    public int doubloons;
    public int totalExperience;
    public int level = 1;      // informational; the level is recomputed from XP on load
}

[Serializable]
public class SaveData
{
    public const int CurrentVersion = 3;

    // Deliberately NOT initialised: a file written before versioning existed has no
    // "version" key, so it loads as 0 and Migrate can tell it apart from a current save.
    public int version;
    public string savedAtUtc = "";
    public float playTimeSeconds;

    // Respawn point (only changed by lighting / resting at a torch).
    public string lastCheckpointId = "";
    public string lastCheckpointScene = "";

    // Permanent world state.
    public List<string> litTorches = new();
    public List<string> defeatedBosses = new();

    // Progression.
    public List<ObjectiveProgress> objectives = new();
    public QuestSaveData quests = new();
    public InventorySaveData inventory = new();
    public UpgradesSaveData upgrades = new();
    public ProgressionSaveData progression = new();   // doubloons, XP, level (v3)
}

/// <summary>
/// Static save/load facade. Data lives in memory (<see cref="Data"/>) and is written to
/// disk by <see cref="Save"/> (immediately) or <see cref="RequestSave"/> (batched).
///
/// Soulslike rule: progression (doubloons, XP, items, quests, objectives) is only written
/// at torches and boss kills. Dying throws away everything earned since then
/// (<see cref="BeginDiscardUnsaved"/>); quitting without resting loses it too.
///
/// Writes are crash-safe: the file is written to a temp file, flushed, then swapped in,
/// keeping the previous good save as a .bak. A corrupt or empty save never blocks the game;
/// the backup (or a fresh save) is used instead.
/// </summary>
public static class SaveSystem
{
#if UNITY_EDITOR
    const string FileName = "save_editor.json";   // keeps Editor testing away from build saves
#else
    const string FileName = "save.json";
#endif
    const float RequestSaveDelay = 0.5f;

    static SaveData cache;
    static bool dirty;
    static float dirtySince;
    static string lastWrittenJson;

    /// <summary>Tests only: redirect saves to another folder. Null = Application.persistentDataPath.</summary>
    public static string DirectoryOverride { get; set; }

    public static string FilePath => Path.Combine(DirectoryOverride ?? Application.persistentDataPath, FileName);
    static string BackupPath => FilePath + ".bak";
    static string TempPath => FilePath + ".tmp";

    /// <summary>Raised right before writing. Systems that keep their own state (quests,
    /// inventory…) copy it into the SaveData here.</summary>
    public static event Action<SaveData> BeforeSave;

    /// <summary>Raised after the in-memory data was replaced (new game, delete, reload).</summary>
    public static event Action DataReset;

    public static SaveData Data
    {
        get
        {
            if (cache == null)
            {
                cache = LoadFromDisk();
                GameRunner.Ensure();
            }
            return cache;
        }
    }

    public static bool HasSave => File.Exists(FilePath) || File.Exists(BackupPath);
    public static bool HasPendingChanges => dirty;

    /// <summary>True while unsaved progress is being thrown away (player died). Systems must not
    /// copy their state into <see cref="Data"/> during this time (e.g. in OnDestroy when the
    /// scene unloads), or the progress the player just lost would sneak back in.</summary>
    public static bool IsDiscardingUnsaved { get; private set; }

    /// <summary>Death: drop everything not written to disk and keep systems from re-adding it
    /// while the scene unloads. Call <see cref="EndDiscardUnsaved"/> once the new scene is loaded.</summary>
    public static void BeginDiscardUnsaved()
    {
        IsDiscardingUnsaved = true;
        ReloadFromDisk();
    }

    public static void EndDiscardUnsaved() => IsDiscardingUnsaved = false;

    /// <summary>For systems that keep their own state: copy it into Data when their scene unloads
    /// (so it survives a normal scene change), unless unsaved progress is being discarded.</summary>
    public static bool ShouldCaptureOnUnload => !IsDiscardingUnsaved && cache != null;

    // ------------------------------------------------------------------ saving

    /// <summary>Write to disk now. Returns false if the write failed (the old save is kept).</summary>
    public static bool Save()
    {
        SaveData data = Data;
        dirty = false;

        try { BeforeSave?.Invoke(data); }
        catch (Exception e) { Debug.LogException(e); } // one broken contributor must not block saving

        data.version = SaveData.CurrentVersion;

        // Skip identical writes (timestamp excluded from the comparison).
        string previousStamp = data.savedAtUtc;
        data.savedAtUtc = "";
        string comparable = JsonUtility.ToJson(data);
        if (comparable == lastWrittenJson && File.Exists(FilePath))
        {
            data.savedAtUtc = previousStamp;
            return true;
        }

        data.savedAtUtc = DateTime.UtcNow.ToString("o");
        string json = JsonUtility.ToJson(data, true);

        try
        {
            WriteAtomically(json);
            lastWrittenJson = comparable;
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveSystem] Save failed, previous save kept: {e.Message}");
            return false;
        }
    }

    /// <summary>Mark data as changed; it is written shortly (batched) and always before
    /// quitting, respawning or changing scene through the checkpoint system.</summary>
    public static void RequestSave()
    {
        if (!dirty) dirtySince = Time.unscaledTime;
        dirty = true;
        GameRunner.Ensure();
    }

    /// <summary>Writes any pending <see cref="RequestSave"/> immediately.</summary>
    public static void FlushPendingSave()
    {
        if (dirty) Save();
    }

    internal static void Tick()
    {
        if (dirty && Time.unscaledTime - dirtySince >= RequestSaveDelay) Save();
        if (cache != null && Time.timeScale > 0f) cache.playTimeSeconds += Time.unscaledDeltaTime;
    }

    static void WriteAtomically(string json)
    {
        string dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        byte[] bytes = new UTF8Encoding(false).GetBytes(json);
        using (var fs = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(true); // make sure it is really on disk before we swap
        }

        if (!File.Exists(FilePath))
        {
            File.Move(TempPath, FilePath);
            return;
        }

        try
        {
            File.Replace(TempPath, FilePath, BackupPath, true);
        }
        catch (Exception) // File.Replace is not supported on every platform/filesystem
        {
            File.Copy(FilePath, BackupPath, true);
            File.Delete(FilePath);
            File.Move(TempPath, FilePath);
        }
    }

    // ------------------------------------------------------------------ loading

    static SaveData LoadFromDisk()
    {
        if (TryRead(FilePath, out SaveData data)) return data;

        if (TryRead(BackupPath, out data))
        {
            Debug.LogWarning("[SaveSystem] Main save unreadable — loaded the backup instead.");
            QuarantineCorruptMainFile();
            return data;
        }

        if (File.Exists(FilePath))
        {
            Debug.LogError("[SaveSystem] Save file and backup are unreadable — starting a new save.");
            QuarantineCorruptMainFile();
        }
        return NewData();
    }

    static bool TryRead(string path, out SaveData data)
    {
        data = null;
        if (!File.Exists(path)) return false;
        try
        {
            string text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text)) return false;
            data = JsonUtility.FromJson<SaveData>(text);
            if (data == null) return false;
            Migrate(data);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[SaveSystem] Could not read '{path}': {e.Message}");
            data = null;
            return false;
        }
    }

    // Moves a broken save aside so the next save doesn't turn it into the ".bak".
    static void QuarantineCorruptMainFile()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            string target = FilePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(FilePath, target);
            Debug.LogWarning($"[SaveSystem] Corrupt save moved to {target}");
        }
        catch (Exception e) { Debug.LogWarning($"[SaveSystem] Could not move corrupt save: {e.Message}"); }
    }

    static SaveData NewData() => new SaveData { version = SaveData.CurrentVersion };

    /// <summary>Upgrades older save files in place. Add a step every time you bump CurrentVersion.</summary>
    static void Migrate(SaveData d)
    {
        // Missing objects/lists in old files → empty, never null.
        d.lastCheckpointId ??= "";
        d.lastCheckpointScene ??= "";
        d.savedAtUtc ??= "";
        d.litTorches ??= new List<string>();
        d.defeatedBosses ??= new List<string>();
        d.objectives ??= new List<ObjectiveProgress>();
        d.quests ??= new QuestSaveData();
        d.quests.entries ??= new List<QuestSaveEntry>();
        d.quests.flags ??= new List<string>();
        d.quests.trackedQuestId ??= "";
        d.inventory ??= new InventorySaveData();
        d.inventory.items ??= new List<ItemStackSave>();
        d.upgrades ??= new UpgradesSaveData();
        d.upgrades.shopDiscounts ??= new List<ShopDiscountSave>();
        d.progression ??= new ProgressionSaveData();

        // v2 → v3: progression added. Old saves have hasData = false, so the player keeps the
        // Inspector starting values until the first save writes real ones. Nothing to convert.

        if (d.version < 2)
        {
            // v0/v1 had no scene name for the checkpoint. Empty scene = "match in any scene",
            // which is how the old PlayerSpawner behaved.
            d.lastCheckpointScene = "";
        }

        if (d.version > SaveData.CurrentVersion)
            Debug.LogWarning($"[SaveSystem] Save is from a newer version ({d.version}). Unknown data may be lost when saving.");

        d.version = SaveData.CurrentVersion;
    }

    // ------------------------------------------------------------------ new game / delete / reload

    /// <summary>Deletes the save files and starts with empty data.</summary>
    public static void DeleteSave()
    {
        TryDelete(FilePath);
        TryDelete(BackupPath);
        TryDelete(TempPath);
        ReplaceData(NewData());
    }

    /// <summary>Same as DeleteSave, kept for readability at call sites ("New Game").</summary>
    public static void NewGame() => DeleteSave();

    /// <summary>Throws away all changes that were not written to disk.</summary>
    public static void ReloadFromDisk() => ReplaceData(LoadFromDisk());

    static void ReplaceData(SaveData data)
    {
        cache = data;
        dirty = false;
        lastWrittenJson = null;
        DataReset?.Invoke();
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) { Debug.LogWarning($"[SaveSystem] Could not delete '{path}': {e.Message}"); }
    }

    // ------------------------------------------------------------------ convenience queries

    public static bool IsTorchLit(string torchId) => !string.IsNullOrEmpty(torchId) && Data.litTorches.Contains(torchId);

    public static void MarkTorchLit(string torchId)
    {
        if (string.IsNullOrEmpty(torchId) || Data.litTorches.Contains(torchId)) return;
        Data.litTorches.Add(torchId);
    }

    public static void SetCheckpoint(string torchId, string sceneName)
    {
        Data.lastCheckpointId = torchId ?? "";
        Data.lastCheckpointScene = sceneName ?? "";
    }

    public static bool IsBossDefeated(string bossId) => !string.IsNullOrEmpty(bossId) && Data.defeatedBosses.Contains(bossId);

    public static void MarkBossDefeated(string bossId)
    {
        if (string.IsNullOrEmpty(bossId) || Data.defeatedBosses.Contains(bossId)) return;
        Data.defeatedBosses.Add(bossId);
    }

    /// <summary>Stable id for scene objects: "SceneName/Parent/Child". Used when no explicit id is set.</summary>
    public static string BuildSceneObjectId(Transform t)
    {
        var sb = new StringBuilder(t.name);
        for (Transform p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
        return t.gameObject.scene.name + "/" + sb;
    }

    // ------------------------------------------------------------------ domain-reload-off safety

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        cache = null;
        dirty = false;
        lastWrittenJson = null;
        DirectoryOverride = null;
        IsDiscardingUnsaved = false;
        BeforeSave = null;
        DataReset = null;
    }
}
