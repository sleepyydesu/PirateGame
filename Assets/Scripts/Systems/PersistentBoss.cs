using System.Collections;
using PirateGame.Combat;
using PirateGame.Enemies;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

/// <summary>
/// Keeps a boss dead forever. Killing the boss saves the whole game right away (not at the
/// next torch), and on every later load the boss is removed.
///
/// Added automatically to every <see cref="BossAI"/> when a scene loads, so it works without
/// setup. Add it by hand only if you want a fixed id or the extra objects/events below.
/// </summary>
[DisallowMultipleComponent]
public class PersistentBoss : MonoBehaviour
{
    [Tooltip("Unique across the whole game. Leave empty to use 'SceneName/Hierarchy/Path'. " +
             "Don't change it after release — existing saves would forget the defeat.")]
    [SerializeField] string bossId = "";

    [Tooltip("Hide the boss object when loading a save where it is already defeated.")]
    [SerializeField] bool hideBossWhenDefeated = true;

    [Tooltip("Turned OFF once the boss is defeated (now or on load): fog walls, arena blockers…")]
    [SerializeField] GameObject[] disableWhenDefeated = new GameObject[0];

    [Tooltip("Turned ON once the boss is defeated (now or on load): shortcut doors, loot, NPCs…")]
    [SerializeField] GameObject[] enableWhenDefeated = new GameObject[0];

    public UnityEvent onDefeated = new UnityEvent();             // the moment it dies
    public UnityEvent onAlreadyDefeatedOnLoad = new UnityEvent(); // scene loaded with boss already dead

    public string Id { get; private set; }
    public bool IsDefeated => SaveSystem.IsBossDefeated(Id);

    Health health;

    void Awake()
    {
        Id = string.IsNullOrWhiteSpace(bossId) ? SaveSystem.BuildSceneObjectId(transform) : bossId.Trim();
        health = GetComponent<Health>();
        if (health == null) health = GetComponentInChildren<Health>();
        if (health == null) Debug.LogWarning($"[PersistentBoss {Id}] No Health found — defeat can't be detected.", this);

        if (IsDefeated) ApplyAlreadyDefeated();
    }

    void OnEnable()
    {
        if (health != null) health.OnDeath += HandleDeath;
    }

    void OnDisable()
    {
        if (health != null) health.OnDeath -= HandleDeath;
    }

    void HandleDeath()
    {
        if (IsDefeated) return;
        SaveSystem.MarkBossDefeated(Id);
        SetDefeatedObjects();
        onDefeated.Invoke();

        // A boss kill is a full save (like resting, but the respawn point doesn't move).
        // Saving only the boss would let dying undo the quest step / loot for a boss that can
        // never be fought again — a soft-lock. Wait a frame so every other OnDeath listener
        // (loot payout, quest "enemy_defeated" report) has run before we save.
        GameRunner.Instance.StartCoroutine(SaveNextFrame());
    }

    static IEnumerator SaveNextFrame()
    {
        yield return null;
        if (!SaveSystem.IsDiscardingUnsaved) SaveSystem.Save();
    }

    void ApplyAlreadyDefeated()
    {
        SetDefeatedObjects();
        onAlreadyDefeatedOnLoad.Invoke();
        if (hideBossWhenDefeated) gameObject.SetActive(false);
    }

    void SetDefeatedObjects()
    {
        foreach (GameObject go in disableWhenDefeated) if (go != null) go.SetActive(false);
        foreach (GameObject go in enableWhenDefeated) if (go != null) go.SetActive(true);
    }

    // ------------------------------------------------------------------ auto-attach to bosses

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded; // safe with domain reload disabled
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    // Runs after Awake/OnEnable of the scene's objects but before any Start().
    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (BossAI boss in root.GetComponentsInChildren<BossAI>(true))
                if (boss.GetComponent<PersistentBoss>() == null)
                    boss.gameObject.AddComponent<PersistentBoss>();
    }
}
