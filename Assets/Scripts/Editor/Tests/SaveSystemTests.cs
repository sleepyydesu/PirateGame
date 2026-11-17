using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Edit Mode tests for SaveSystem integrity. They run in a temp folder and never touch the
/// real save. Window > General > Test Runner > EditMode > Run All.
/// </summary>
public class SaveSystemTests
{
    string dir;
    string MainPath => SaveSystem.FilePath;
    string BackupPath => SaveSystem.FilePath + ".bak";
    string TempPath => SaveSystem.FilePath + ".tmp";

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(Path.GetTempPath(), "PirateSaveTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        SaveSystem.DirectoryOverride = dir;
        SaveSystem.ReloadFromDisk(); // empty folder → fresh data
    }

    [TearDown]
    public void TearDown()
    {
        SaveSystem.DirectoryOverride = null;
        SaveSystem.ReloadFromDisk();
        try { Directory.Delete(dir, true); } catch { /* temp folder, ignore */ }
    }

    // ------------------------------------------------------------------ round trip

    [Test]
    public void SaveAndReload_RestoresEverything()
    {
        var d = SaveSystem.Data;
        SaveSystem.MarkTorchLit("torch_a");
        SaveSystem.SetCheckpoint("torch_a", "Island1");
        SaveSystem.MarkBossDefeated("Island1/Captain");
        d.objectives.Add(new ObjectiveProgress { id = "crates", progress = 3 });
        d.quests.hasData = true;
        d.quests.flags.Add("storm_done");
        d.quests.entries.Add(new QuestSaveEntry { id = "find_map", status = 3, stageIndex = 1, progress = 2 });
        d.inventory.hasData = true;
        d.inventory.gold = 420;
        d.inventory.items.Add(new ItemStackSave { id = "rum", count = 2 });
        d.progression.hasData = true;
        d.progression.doubloons = 555;
        d.progression.totalExperience = 260;
        d.progression.level = 3;

        Assert.IsTrue(SaveSystem.Save());
        SaveSystem.ReloadFromDisk(); // simulates quitting and relaunching

        d = SaveSystem.Data;
        Assert.AreEqual(SaveData.CurrentVersion, d.version);
        Assert.IsTrue(SaveSystem.IsTorchLit("torch_a"));
        Assert.AreEqual("torch_a", d.lastCheckpointId);
        Assert.AreEqual("Island1", d.lastCheckpointScene);
        Assert.IsTrue(SaveSystem.IsBossDefeated("Island1/Captain"));
        Assert.AreEqual(3, d.objectives.Find(o => o.id == "crates").progress);
        Assert.Contains("storm_done", d.quests.flags);
        Assert.AreEqual(1, d.quests.entries.Find(e => e.id == "find_map").stageIndex);
        Assert.AreEqual(420, d.inventory.gold);
        Assert.AreEqual(2, d.inventory.items.Find(i => i.id == "rum").count);
        Assert.IsTrue(d.progression.hasData);
        Assert.AreEqual(555, d.progression.doubloons);
        Assert.AreEqual(260, d.progression.totalExperience);
        Assert.IsNotEmpty(d.savedAtUtc);
    }

    [Test]
    public void MarkTorchLitAndBossDefeated_NoDuplicates()
    {
        SaveSystem.MarkTorchLit("t");
        SaveSystem.MarkTorchLit("t");
        SaveSystem.MarkBossDefeated("b");
        SaveSystem.MarkBossDefeated("b");
        Assert.AreEqual(1, SaveSystem.Data.litTorches.Count);
        Assert.AreEqual(1, SaveSystem.Data.defeatedBosses.Count);
    }

    [Test]
    public void UnsavedChanges_AreDiscardedByReloadFromDisk()
    {
        SaveSystem.MarkTorchLit("saved");
        SaveSystem.Save();
        SaveSystem.MarkTorchLit("not_saved");

        SaveSystem.ReloadFromDisk(); // what happens on death

        Assert.IsTrue(SaveSystem.IsTorchLit("saved"));
        Assert.IsFalse(SaveSystem.IsTorchLit("not_saved"));
    }

    [Test]
    public void DeathDiscard_RevertsToLastSave_AndBlocksUnloadCapture()
    {
        SaveSystem.Data.progression.hasData = true;
        SaveSystem.Data.progression.doubloons = 100;
        SaveSystem.Save();                                   // rested at a torch with 100

        SaveSystem.Data.progression.doubloons = 120;         // picked up 20 more, didn't rest
        Assert.IsTrue(SaveSystem.ShouldCaptureOnUnload);

        SaveSystem.BeginDiscardUnsaved();                    // died
        try
        {
            Assert.AreEqual(100, SaveSystem.Data.progression.doubloons);
            Assert.IsFalse(SaveSystem.ShouldCaptureOnUnload, "systems must not copy their state back while discarding");
        }
        finally { SaveSystem.EndDiscardUnsaved(); }

        Assert.IsTrue(SaveSystem.ShouldCaptureOnUnload);
        SaveSystem.ReloadFromDisk();
        Assert.AreEqual(100, SaveSystem.Data.progression.doubloons, "disk never saw the unsaved 120");
    }

    [Test]
    public void RequestSave_IsWrittenByFlush()
    {
        SaveSystem.MarkTorchLit("queued");
        SaveSystem.RequestSave();
        Assert.IsTrue(SaveSystem.HasPendingChanges);

        SaveSystem.FlushPendingSave();
        Assert.IsFalse(SaveSystem.HasPendingChanges);

        SaveSystem.ReloadFromDisk();
        Assert.IsTrue(SaveSystem.IsTorchLit("queued"));
    }

    // ------------------------------------------------------------------ crash / corruption

    [Test]
    public void SecondSave_KeepsPreviousSaveAsBackup()
    {
        SaveSystem.MarkTorchLit("first");
        SaveSystem.Save();
        SaveSystem.MarkTorchLit("second");
        SaveSystem.Save();

        Assert.IsTrue(File.Exists(BackupPath), "backup should exist after the second save");
        Assert.IsFalse(File.Exists(TempPath), "temp file should be gone after a successful save");
        StringAssert.Contains("first", File.ReadAllText(BackupPath));
        StringAssert.DoesNotContain("second", File.ReadAllText(BackupPath));
        StringAssert.Contains("second", File.ReadAllText(MainPath));
    }

    [Test]
    public void CorruptMainFile_FallsBackToBackup_AndQuarantinesIt()
    {
        SaveSystem.MarkTorchLit("good");
        SaveSystem.Save();
        SaveSystem.MarkTorchLit("good2");
        SaveSystem.Save();  // .bak now holds a valid save with "good"

        File.WriteAllText(MainPath, "{ \"litTorches\": [\"go"); // crash mid-write
        LogAssert.ignoreFailingMessages = true;

        SaveSystem.ReloadFromDisk();

        Assert.IsTrue(SaveSystem.IsTorchLit("good"), "should have loaded the backup");
        Assert.IsFalse(File.Exists(MainPath), "corrupt main file should be moved aside");
        Assert.IsNotEmpty(Directory.GetFiles(dir, "*.corrupt-*"));
    }

    [Test]
    public void EmptyMainFile_NoBackup_StartsFreshWithoutThrowing()
    {
        File.WriteAllText(MainPath, "");
        LogAssert.ignoreFailingMessages = true;

        Assert.DoesNotThrow(() => SaveSystem.ReloadFromDisk());
        Assert.IsNotNull(SaveSystem.Data);
        Assert.IsEmpty(SaveSystem.Data.litTorches);
        Assert.IsTrue(SaveSystem.Save(), "saving after a corrupt load must work");
    }

    [Test]
    public void GarbageMainFile_NoBackup_StartsFreshWithoutThrowing()
    {
        File.WriteAllText(MainPath, "\0\0\0 not json at all");
        LogAssert.ignoreFailingMessages = true;

        Assert.DoesNotThrow(() => SaveSystem.ReloadFromDisk());
        Assert.IsNotNull(SaveSystem.Data.defeatedBosses);
    }

    [Test]
    public void LeftoverTempFileFromCrash_IsIgnored()
    {
        SaveSystem.MarkTorchLit("intact");
        SaveSystem.Save();
        File.WriteAllText(TempPath, "{ half written");

        SaveSystem.ReloadFromDisk();
        Assert.IsTrue(SaveSystem.IsTorchLit("intact"));

        SaveSystem.MarkTorchLit("after");
        Assert.IsTrue(SaveSystem.Save(), "a stale .tmp must not block the next save");
    }

    [Test]
    public void ThrowingBeforeSaveListener_DoesNotBlockSaving()
    {
        Action<SaveData> bad = _ => throw new InvalidOperationException("broken contributor");
        SaveSystem.BeforeSave += bad;
        try
        {
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: broken contributor");
            SaveSystem.MarkTorchLit("still_saved");
            Assert.IsTrue(SaveSystem.Save());
        }
        finally { SaveSystem.BeforeSave -= bad; }

        SaveSystem.ReloadFromDisk();
        Assert.IsTrue(SaveSystem.IsTorchLit("still_saved"));
    }

    // ------------------------------------------------------------------ versioning

    [Test]
    public void LegacySaveWithoutNewFields_LoadsAndMigrates()
    {
        // Exactly what the old SaveSystem wrote: no version, no scene, no quests/inventory.
        File.WriteAllText(MainPath,
            "{\n \"lastCheckpointId\": \"torch_01\",\n \"litTorches\": [\"torch_01\"],\n" +
            " \"defeatedBosses\": [],\n \"objectives\": [{\"id\":\"crates\",\"progress\":2,\"completed\":false}]\n}");

        SaveSystem.ReloadFromDisk();
        var d = SaveSystem.Data;

        Assert.AreEqual(SaveData.CurrentVersion, d.version);
        Assert.AreEqual("torch_01", d.lastCheckpointId);
        Assert.AreEqual("", d.lastCheckpointScene, "old saves match the checkpoint in any scene");
        Assert.IsTrue(SaveSystem.IsTorchLit("torch_01"));
        Assert.AreEqual(2, d.objectives[0].progress);
        Assert.IsNotNull(d.quests);
        Assert.IsNotNull(d.quests.entries);
        Assert.IsFalse(d.quests.hasData);
        Assert.IsNotNull(d.inventory?.items);
        Assert.IsNotNull(d.upgrades?.shopDiscounts);
        Assert.IsNotNull(d.progression);
        Assert.IsFalse(d.progression.hasData, "old saves keep the Inspector starting values");
    }

    // ------------------------------------------------------------------ new game / delete

    [Test]
    public void DeleteSave_RemovesFilesAndResetsData()
    {
        SaveSystem.MarkTorchLit("x");
        SaveSystem.Save();
        SaveSystem.MarkTorchLit("y");
        SaveSystem.Save();
        Assert.IsTrue(SaveSystem.HasSave);

        SaveSystem.DeleteSave();

        Assert.IsFalse(SaveSystem.HasSave);
        Assert.IsFalse(File.Exists(MainPath));
        Assert.IsFalse(File.Exists(BackupPath));
        Assert.IsEmpty(SaveSystem.Data.litTorches);
        Assert.AreEqual("", SaveSystem.Data.lastCheckpointId);
    }

    [Test]
    public void DataReset_IsRaisedOnDeleteAndReload()
    {
        int calls = 0;
        Action handler = () => calls++;
        SaveSystem.DataReset += handler;
        try
        {
            SaveSystem.DeleteSave();
            SaveSystem.ReloadFromDisk();
        }
        finally { SaveSystem.DataReset -= handler; }
        Assert.AreEqual(2, calls);
    }
}
