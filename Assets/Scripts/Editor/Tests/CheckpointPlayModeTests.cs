using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PirateGame.Combat;
using PirateGame.Enemies;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Smoke test of the checkpoint flow in TestScene: torch lighting, respawn at the torch,
/// permanent boss defeat across a reload. Uses the Editor save file (save_editor.json),
/// which is backed up before and restored after the test.
/// </summary>
public class CheckpointPlayModeTests
{
    const string ScenePath = "Assets/Scenes/TestScene.unity";
    static string SavePath => Path.Combine(Application.persistentDataPath, "save_editor.json");
    static string BackupCopy => SavePath + ".testbackup";

    // Everything below is recomputed after each domain reload (no locals survive EnterPlayMode).

    [UnityTest]
    public IEnumerator TorchRespawnAndBossPersistence_InTestScene()
    {
        LogAssert.ignoreFailingMessages = true;
        if (!Application.isPlaying)
        {
            BackUpRealSave();
            EditorSceneManager.OpenScene(ScenePath);
            yield return new EnterPlayMode();
        }

        // ---------- first life ----------
        // Unrelated scene errors (e.g. broken script references) must not fail this flow test.
        LogAssert.ignoreFailingMessages = true;
        yield return Frames(10);

        Assert.IsTrue(TorchCheckpoint.TryFind("torch_01", out TorchCheckpoint torch), "torch_01 should register");
        Assert.IsFalse(torch.IsLit, "fresh save: torch starts unlit");

        Transform fire = torch.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "CFXR Fire");
        Assert.IsNotNull(fire, "fire prefab should be spawned under the torch");
        Assert.IsFalse(fire.gameObject.activeSelf, "fire hidden while unlit");

        // The Boss is disabled in TestScene, so include inactive objects and switch it on.
        BossAI[] bosses = Object.FindObjectsByType<BossAI>(FindObjectsInactive.Include);
        Assert.IsNotEmpty(bosses, "TestScene should contain a boss");
        foreach (BossAI b in bosses)
            Assert.IsNotNull(b.GetComponent<PersistentBoss>(), $"{b.name} should get PersistentBoss automatically");
        bosses[0].gameObject.SetActive(true);
        yield return Frames(3);

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        Assert.IsNotNull(player, "player tagged 'Player' expected");

        var progression = player.GetComponent<PirateGame.Progression.PlayerProgression>();
        Assert.IsTrue(progression != null, "player should have PlayerProgression");
        Health playerHealth = player.GetComponent<Health>();

        // TestScene has no QuestManager, so make one to check that quest state rolls back too.
        var quests = new GameObject("Test QuestManager").AddComponent<PirateGame.Quests.QuestManager>();
        quests.SetFlag("flag_saved_at_torch");

        // Progress earned before lighting the torch is committed by the torch.
        progression.AwardLoot(50, 120);

        // Light the torch (same call the L key ends up making, minus the animation).
        Assert.IsTrue(CheckpointRespawn.Rest(torch, player, reloadWorld: false), "save should succeed");
        Assert.IsTrue(File.Exists(SavePath));
        StringAssert.Contains("torch_01", File.ReadAllText(SavePath));
        StringAssert.Contains("\"lastCheckpointScene\": \"TestScene\"", File.ReadAllText(SavePath));
        StringAssert.Contains("flag_saved_at_torch", File.ReadAllText(SavePath));

        // Spawner puts the player back at the torch.
        player.GetComponent<PlayerSpawner>().Teleport(new Vector3(500f, 50f, 500f), Quaternion.identity);
        Assert.IsTrue(player.GetComponent<PlayerSpawner>().TrySpawnAtCheckpoint());
        Assert.Less(Vector3.Distance(player.transform.position, torch.SpawnPoint.position), 0.05f);

        // Kill the boss → full save (next frame, after loot/quest listeners ran).
        BossAI boss = bosses[0];
        Assert.IsTrue(boss != null, "boss object destroyed");
        PersistentBoss persistent = boss.GetComponent<PersistentBoss>();
        Assert.IsTrue(persistent != null, "PersistentBoss missing after activation");
        string bossId = persistent.Id;
        Assert.IsFalse(string.IsNullOrEmpty(bossId), "PersistentBoss.Id not set (Awake didn't run?)");
        Health bossHealth = boss.GetComponent<Health>();
        Assert.IsTrue(bossHealth != null, "boss has no Health on the BossAI object");
        for (int i = 0; i < 20 && !bossHealth.IsDead; i++)
        {
            bossHealth.TakeDamage(new DamageInfo(100000f, player));
            yield return Frames(2);
        }
        Assert.IsTrue(bossHealth.IsDead, "boss should die from damage");
        yield return Frames(3);
        Assert.IsTrue(SaveSystem.IsBossDefeated(bossId));
        StringAssert.Contains(bossId, File.ReadAllText(SavePath), "boss defeat must be on disk right away");

        // This is the last saved state (torch + boss kill, incl. any boss loot).
        int savedDoubloons = progression.Doubloons;
        int savedXp = progression.TotalExperience;
        int savedLevel = progression.CurrentLevel;
        float savedMaxHealth = playerHealth.MaxHealth;

        // Earn more WITHOUT saving: coins, XP (level-up) and a quest flag.
        progression.AwardLoot(123, 1000);
        quests.SetFlag("flag_after_save");
        Assert.Greater(progression.Doubloons, savedDoubloons);
        Assert.Greater(progression.CurrentLevel, savedLevel, "1000 XP should level the player up");

        // Die before resting → respawn at the torch, unsaved progress is lost.
        playerHealth.TakeDamage(new DamageInfo(100000f, boss.gameObject));
        yield return Frames(2);
        CheckpointRespawn.RespawnAtLastCheckpoint();

        float timeout = Time.realtimeSinceStartup + 30f;
        while ((CheckpointRespawn.IsBusy || player != null) && Time.realtimeSinceStartup < timeout) yield return null;
        yield return Frames(10);

        // ---------- after respawn ----------
        Assert.IsTrue(TorchCheckpoint.TryFind("torch_01", out torch), "torch after reload");
        Assert.IsTrue(torch.IsLit, "torch stays lit after reload");
        player = GameObject.FindGameObjectWithTag("Player");
        Assert.IsNotNull(player);
        playerHealth = player.GetComponent<Health>();
        Assert.IsFalse(playerHealth.IsDead, "player is alive again");
        Assert.Less(Vector3.Distance(player.transform.position, torch.SpawnPoint.position), 1.0f, "player respawned at the torch");

        progression = player.GetComponent<PirateGame.Progression.PlayerProgression>();
        Assert.AreEqual(savedDoubloons, progression.Doubloons, "unsaved doubloons are lost on death");
        Assert.AreEqual(savedXp, progression.TotalExperience, "unsaved XP is lost on death");
        Assert.AreEqual(savedLevel, progression.CurrentLevel, "unsaved level-ups are lost on death");
        Assert.AreEqual(savedMaxHealth, playerHealth.MaxHealth, 0.01f, "max health back to the saved level");
        Assert.AreEqual(savedMaxHealth, playerHealth.CurrentHealth, 0.01f, "respawn at full health");

        Assert.Contains("flag_saved_at_torch", SaveSystem.Data.quests.flags, "saved quest state is kept");
        CollectionAssert.DoesNotContain(SaveSystem.Data.quests.flags, "flag_after_save", "unsaved quest state is lost on death");
        CollectionAssert.DoesNotContain(File.ReadAllText(SavePath).Split('"'), "flag_after_save", "unsaved quest state never reached the disk");

        // Plain loop on purpose: a lambda capturing a local breaks across the Play Mode domain reload.
        BossAI respawnedBoss = null;
        foreach (BossAI b in Object.FindObjectsByType<BossAI>(FindObjectsInactive.Include))
            if (SaveSystem.BuildSceneObjectId(b.transform) == bossId) respawnedBoss = b;
        Assert.IsNotNull(respawnedBoss, "boss object still exists (hidden)");
        Assert.IsNotNull(respawnedBoss.GetComponent<PersistentBoss>(), "PersistentBoss re-attached after reload");
        // The scene has it disabled anyway, so switch it on: PersistentBoss must hide it again.
        respawnedBoss.gameObject.SetActive(true);
        yield return Frames(2);
        Assert.IsFalse(respawnedBoss.gameObject.activeInHierarchy, "defeated boss stays dead after reload");

        // ---------- quest completion auto-saves ----------
        var questManager = new GameObject("Test QuestManager 2").AddComponent<PirateGame.Quests.QuestManager>();
        var quest = ScriptableObject.CreateInstance<PirateGame.Quests.QuestDefinition>();
        quest.questId = "test_autosave_quest";
        quest.title = "Autosave Test";
        questManager.Register(quest);

        progression.AwardLoot(40, 60);                       // earned before completing the quest
        Assert.IsTrue(questManager.Complete(quest), "quest should complete");
        int questDoubloons = progression.Doubloons;
        int questXp = progression.TotalExperience;
        int questLevel = progression.CurrentLevel;
        StringAssert.Contains("test_autosave_quest", File.ReadAllText(SavePath), "completing a quest writes the save");

        progression.AwardLoot(500, 2000);                    // earned after completing, never saved
        Assert.Greater(progression.Doubloons, questDoubloons);

        player.GetComponent<Health>().TakeDamage(new DamageInfo(100000f, player));
        yield return Frames(2);
        CheckpointRespawn.RespawnAtLastCheckpoint();
        timeout = Time.realtimeSinceStartup + 30f;
        while ((CheckpointRespawn.IsBusy || player != null) && Time.realtimeSinceStartup < timeout) yield return null;
        yield return Frames(10);

        player = GameObject.FindGameObjectWithTag("Player");
        Assert.IsNotNull(player, "player after second death");
        progression = player.GetComponent<PirateGame.Progression.PlayerProgression>();
        Assert.AreEqual(questDoubloons, progression.Doubloons, "doubloons kept up to the quest completion");
        Assert.AreEqual(questXp, progression.TotalExperience, "XP kept up to the quest completion");
        Assert.AreEqual(questLevel, progression.CurrentLevel, "level kept up to the quest completion");
        QuestSaveEntry savedQuest = null;
        foreach (QuestSaveEntry e in SaveSystem.Data.quests.entries)
            if (e.id == "test_autosave_quest") savedQuest = e;
        Assert.IsNotNull(savedQuest, "completed quest is in the save");
        Assert.AreEqual((int)PirateGame.Quests.QuestStatus.Completed, savedQuest.status, "quest stays completed after death");
        Object.Destroy(quest);
        Assert.IsTrue(TorchCheckpoint.TryFind("torch_01", out torch), "torch after second reload");

        // ---------- rest at the lit torch (saves, then reloads the area) ----------
        progression.AwardLoot(77, 50);
        int restedDoubloons = progression.Doubloons;
        int restedXp = progression.TotalExperience;
        int restedLevel = progression.CurrentLevel;
        float restedMaxHealth = player.GetComponent<Health>().MaxHealth;

        Assert.IsTrue(CheckpointRespawn.Rest(torch, player, reloadWorld: true), "rest save should succeed");
        timeout = Time.realtimeSinceStartup + 30f;
        while ((CheckpointRespawn.IsBusy || player != null) && Time.realtimeSinceStartup < timeout) yield return null;
        yield return Frames(10);

        player = GameObject.FindGameObjectWithTag("Player");
        Assert.IsNotNull(player, "player after rest");
        progression = player.GetComponent<PirateGame.Progression.PlayerProgression>();
        Assert.AreEqual(restedDoubloons, progression.Doubloons, "resting saves doubloons");
        Assert.AreEqual(restedXp, progression.TotalExperience, "resting saves XP");
        Assert.AreEqual(restedLevel, progression.CurrentLevel, "resting saves level");
        Assert.AreEqual(restedMaxHealth, player.GetComponent<Health>().MaxHealth, 0.01f, "max health survives resting");
        // The Test Runner returns to Edit Mode by itself; SaveRestorer puts the real save back.
    }

    static IEnumerator Frames(int n)
    {
        for (int i = 0; i < n; i++) yield return null;
    }

    static void BackUpRealSave()
    {
        if (File.Exists(BackupCopy)) File.Delete(BackupCopy);
        if (File.Exists(SavePath)) File.Move(SavePath, BackupCopy);
        else File.WriteAllText(BackupCopy + ".none", ""); // marker: there was no save to restore
        foreach (string extra in new[] { SavePath + ".bak", SavePath + ".tmp" })
            if (File.Exists(extra)) File.Delete(extra);
    }

    internal static void RestoreRealSave()
    {
        if (!File.Exists(BackupCopy) && !File.Exists(BackupCopy + ".none")) return;
        foreach (string f in new[] { SavePath, SavePath + ".bak", SavePath + ".tmp" })
            if (File.Exists(f)) File.Delete(f);
        if (File.Exists(BackupCopy)) File.Move(BackupCopy, SavePath);
        if (File.Exists(BackupCopy + ".none")) File.Delete(BackupCopy + ".none");
    }

    /// <summary>Puts the real Editor save back once the editor is out of Play Mode again
    /// (after the domain reload that follows the test), even if the test failed.</summary>
    [UnityEditor.InitializeOnLoad]
    static class SaveRestorer
    {
        static SaveRestorer()
        {
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (!UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) RestoreRealSave();
            };
        }
    }
}
