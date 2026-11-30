using System.Collections;
using PirateGame.Combat;
using PirateGame.PlayerV2;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Soulslike checkpoint flow.
///
///  • Death   → <see cref="RespawnAtLastCheckpoint"/>: fade out, reload the checkpoint's scene,
///              player appears at the last torch (PlayerSpawner), fade in.
///  • Resting → <see cref="Rest"/>: save the checkpoint, then either reload the scene the same
///              way (regular enemies, potions and health reset, like a bonfire) or just heal.
///
/// Reloading the scene is what resets regular enemies. Anything that must survive it
/// (lit torches, defeated bosses, quests, inventory, objectives) is in SaveSystem.
///
/// Dying discards all progress since the last save (torch or boss kill): doubloons, XP,
/// items, quest steps and objectives go back to what they were at that save.
/// </summary>
public static class CheckpointRespawn
{
    public const float FadeOutSeconds = 0.8f;
    public const float FadeInSeconds = 0.8f;

    // Temporary spawn destination used only when selecting a torch from Load Game.
    // It never changes SaveData.lastCheckpointId.
    static string selectedCheckpointId;

    public static string ConsumeSelectedCheckpointId()
    {
        string id = selectedCheckpointId;
        selectedCheckpointId = null;
        return id;
    }

    public static bool IsBusy { get; private set; }

    /// <summary>Respawn the (dead) player at the last lit torch.</summary>
    public static void RespawnAtLastCheckpoint()
    {
        if (IsBusy) return;
        GameRunner.Instance.StartCoroutine(ReloadWorldRoutine(discardUnsaved: true));
    }

    /// <summary>Called by a torch when the player rests (or lights it).</summary>
    public static bool Rest(TorchCheckpoint torch, GameObject player, bool reloadWorld)
    {
        if (IsBusy || torch == null) return false;

        SaveSystem.MarkTorchLit(torch.Id);
        SaveSystem.SetCheckpoint(torch.Id, torch.gameObject.scene.name);
        bool saved = SaveSystem.Save();

        if (reloadWorld)
        {
            TorchCheckpoint.ShowSavedMessageOnLoad(torch.Id, saved);
            GameRunner.Instance.StartCoroutine(ReloadWorldRoutine(discardUnsaved: false));
        }
        else
        {
            RestorePlayer(player);
        }
        return saved;
    }

    /// <summary>Main menu "Continue": loads the scene of the last checkpoint.</summary>
    public static void ContinueGame(string fallbackScene)
    {
        if (IsBusy) return;
        string scene = SaveSystem.Data.lastCheckpointScene;
        if (!CanLoad(scene)) scene = fallbackScene;
        GameRunner.Instance.StartCoroutine(LoadSceneRoutine(scene));
    }

    /// <summary>
    /// Load the gameplay scene and spawn at a selected unlocked torch.
    /// Does not change the player's saved latest checkpoint or progression.
    /// </summary>
    public static bool LoadAtCheckpoint(string checkpointId, string fallbackScene)
    {
        if (IsBusy || string.IsNullOrEmpty(checkpointId))
            return false;

        // Only allow checkpoints that have actually been unlocked.
        if (SaveSystem.Data.litTorches == null ||
            !SaveSystem.Data.litTorches.Contains(checkpointId))
        {
            Debug.LogWarning(
                $"[Checkpoint] Cannot load checkpoint '{checkpointId}' because it is not unlocked.");
            return false;
        }

        string scene = SaveSystem.Data.lastCheckpointScene;

        if (!CanLoad(scene))
            scene = fallbackScene;

        if (!CanLoad(scene))
        {
            Debug.LogError($"[Checkpoint] Cannot load gameplay scene '{scene}'.");
            return false;
        }

        selectedCheckpointId = checkpointId;
        GameRunner.Instance.StartCoroutine(LoadSceneRoutine(scene));
        return true;
    }

    /// <summary>Main menu "New Game": wipes the save and loads the first scene.</summary>
    public static void StartNewGame(string firstScene)
    {
        if (IsBusy) return;
        SaveSystem.NewGame();
        GameRunner.Instance.StartCoroutine(LoadSceneRoutine(firstScene));
    }

    /// <summary>
    /// Back to the main menu (fade, load). Unsaved progress is not written; the menu reloads the
    /// save from disk, so anything since the last torch / boss kill / quest completion is gone.
    /// Returns false when the main menu scene isn't in the build list.
    /// </summary>
    public static bool ReturnToMainMenu()
    {
        if (IsBusy || !CanLoad(MainMenuController.SceneName)) return false;
        SaveSystem.BeginDiscardUnsaved();
        GameRunner.Instance.StartCoroutine(LoadSceneRoutine(MainMenuController.SceneName, discardUnsaved: true));
        return true;
    }

    /// <summary>Full health and potions (used when resting without reloading the world).</summary>
    public static void RestorePlayer(GameObject player)
    {
        if (player == null) return;
        var health = player.GetComponent<Health>();
        if (health != null)
        {
            if (health.IsDead) health.Revive();
            else health.Heal(health.MaxHealth);
        }
        var potion = player.GetComponent<PlayerPotion>();
        if (potion != null) potion.Refill();
    }

    // ------------------------------------------------------------------ internals

    static IEnumerator ReloadWorldRoutine(bool discardUnsaved)
    {
        if (discardUnsaved)
        {
            // Death: everything earned since the last torch / boss kill is lost. The flag stays
            // up until the new scene is loaded so nothing copies its state back while unloading.
            SaveSystem.BeginDiscardUnsaved();
        }
        else
        {
            SaveSystem.FlushPendingSave();
        }

        string scene = SaveSystem.Data.lastCheckpointScene;
        if (!CanLoad(scene)) scene = SceneManager.GetActiveScene().name;
        yield return LoadSceneRoutine(scene, discardUnsaved);
    }

    static IEnumerator LoadSceneRoutine(string sceneName, bool discardUnsaved = false)
    {
        if (!CanLoad(sceneName))
        {
            Debug.LogError($"[Checkpoint] Scene '{sceneName}' can't be loaded. Add it to File > Build Profiles > Scene List.");
            if (discardUnsaved) SaveSystem.EndDiscardUnsaved();
            yield break;
        }

        IsBusy = true;
        GameRunner runner = GameRunner.Instance;

        yield return runner.FadeOut(FadeOutSeconds);
        if (discardUnsaved) SaveSystem.ReloadFromDisk(); // drop anything gained during the fade
        else SaveSystem.FlushPendingSave();
        Time.timeScale = 1f;

        AsyncOperation op = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
        while (op != null && !op.isDone) yield return null;
        if (discardUnsaved) SaveSystem.EndDiscardUnsaved();

        // One frame so every Start() (PlayerSpawner teleport, camera snap) has run.
        yield return null;
        IsBusy = false;
        yield return runner.FadeIn(FadeInSeconds);
    }

    static bool CanLoad(string sceneName) =>
        !string.IsNullOrEmpty(sceneName) && Application.CanStreamedLevelBeLoaded(sceneName);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        IsBusy = false;
        selectedCheckpointId = null;
    }
}
