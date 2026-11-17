using PirateGame.Enemies;
using UnityEngine;

/// <summary>
/// Plays a combat loop while the player is really fighting something, and hands the mix back to the
/// area ambience once the fight is over.
///
/// A fight is detected from the AI itself rather than from the player swinging: a land pirate counts
/// while it is chasing, circling, attacking, defending or staggered, and the boss counts while it is
/// out of Idle / Dead / ReturnHome. Enemies further than <c>maxEngagementDistance</c> from the player
/// are ignored, so a distant chase cannot start the music.
/// </summary>
[DisallowMultipleComponent]
public sealed class CombatMusicController : MonoBehaviour
{
    [Header("Audio")]
    [Tooltip("Looping combat track. The controller stays silent while this is empty.")]
    [SerializeField] private AudioClip combatClip = null;

    [SerializeField, Range(0f, 1f)] private float volume = 0.7f;
    [SerializeField, Min(0f)] private float fadeInDuration = 1.5f;
    [SerializeField, Min(0f)] private float fadeOutDuration = 3f;

    [Header("Detection")]
    [SerializeField] private string playerTag = "Player";

    [Tooltip("Seconds between scans for fights.")]
    [SerializeField, Min(0.05f)] private float scanInterval = 0.25f;

    [Tooltip("Enemies further away than this from the player never start the music.")]
    [SerializeField, Min(0f)] private float maxEngagementDistance = 40f;

    [Tooltip("The music keeps playing this long after the last enemy disengages, so a short break in " +
             "the fight does not restart the track.")]
    [SerializeField, Min(0f)] private float combatLinger = 3f;

    [Tooltip("Also count the boss. On, every boss state except Idle, Dead and ReturnHome counts as combat.")]
    [SerializeField] private bool includeBoss = true;

    [Header("Mix")]
    [Tooltip("Push the area ambience down while the combat track plays, so a boss-arena theme and the " +
             "fight music never run at the same time.")]
    [SerializeField] private bool duckAreaAmbience = true;

    [SerializeField, Range(0f, 1f)] private float areaDuckLevel = 0f;

    private AudioSource source;
    private Transform player;

    private EnemyAI[] enemyCache;
    private BossAI[] bossCache;
    private float nextCacheRefresh;
    private float nextPlayerSearch;
    private float nextScan;
    private float lastEngagedAt = -999f;

    private bool fighting;
    private bool ducked;

    /// <summary>True while the combat track is meant to be audible.</summary>
    public bool IsFighting { get { return fighting; } }

    private void Awake()
    {
        source = GetComponent<AudioSource>();

        if (source == null) source = gameObject.AddComponent<AudioSource>();

        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f;
        source.volume = 0f;
    }

    private void OnDisable()
    {
        ReleaseDuck();
    }

    private void Update()
    {
        if (!ResolvePlayer()) return;

        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + scanInterval;

            RefreshCacheIfNeeded();

            if (AnyEnemyEngaged()) lastEngagedAt = Time.unscaledTime;
        }

        bool shouldFight = combatClip != null &&
            Time.unscaledTime - lastEngagedAt <= combatLinger;

        SetFighting(shouldFight);
        UpdateVolume();
    }

    // --------------------------------------------------------------------------------- detection

    private void RefreshCacheIfNeeded()
    {
        if (Time.unscaledTime < nextCacheRefresh) return;

        // Enemies do not spawn or die every second; a two-second cache keeps the per-frame cost at zero.
        nextCacheRefresh = Time.unscaledTime + 2f;

        enemyCache = Object.FindObjectsOfType<EnemyAI>();
        bossCache = includeBoss ? Object.FindObjectsOfType<BossAI>() : null;
    }

    private bool AnyEnemyEngaged()
    {
        if (enemyCache != null)
        {
            for (int i = 0; i < enemyCache.Length; i++)
            {
                EnemyAI enemy = enemyCache[i];

                if (enemy == null || !enemy.isActiveAndEnabled) continue;
                if (!Engaged(enemy.CurrentState)) continue;
                if (!InRange(enemy.transform)) continue;

                return true;
            }
        }

        if (bossCache != null)
        {
            for (int i = 0; i < bossCache.Length; i++)
            {
                BossAI boss = bossCache[i];

                if (boss == null || !boss.isActiveAndEnabled) continue;
                if (!Engaged(boss.CurrentState)) continue;
                if (!InRange(boss.transform)) continue;

                return true;
            }
        }

        return false;
    }

    private bool InRange(Transform enemy)
    {
        if (enemy == null || player == null) return false;
        if (maxEngagementDistance <= 0f) return true;

        float sqrDistance = (enemy.position - player.position).sqrMagnitude;
        return sqrDistance <= maxEngagementDistance * maxEngagementDistance;
    }

    private static bool Engaged(EnemyAI.State state)
    {
        return state == EnemyAI.State.Chase
            || state == EnemyAI.State.Circle
            || state == EnemyAI.State.Attack
            || state == EnemyAI.State.Defend
            || state == EnemyAI.State.Stagger;
    }

    private static bool Engaged(BossAI.State state)
    {
        return state != BossAI.State.Idle
            && state != BossAI.State.Dead
            && state != BossAI.State.ReturnHome;
    }

    private bool ResolvePlayer()
    {
        if (player != null) return true;
        if (Time.unscaledTime < nextPlayerSearch) return false;

        nextPlayerSearch = Time.unscaledTime + 0.5f;

        GameObject found = GameObject.FindGameObjectWithTag(playerTag);
        if (found == null) return false;

        player = found.transform;
        return true;
    }

    // ------------------------------------------------------------------------------------- audio

    private void SetFighting(bool value)
    {
        if (fighting == value) return;

        fighting = value;

        if (fighting)
        {
            if (!source.isPlaying)
            {
                source.clip = combatClip;
                source.loop = true;
                source.volume = 0f;
                source.Play();
            }

            ApplyDuck();
            return;
        }

        ReleaseDuck();
    }

    private void UpdateVolume()
    {
        float target = fighting ? volume : 0f;

        if (Mathf.Approximately(source.volume, target)) return;

        // Linear in seconds, so the fade length is honoured whatever the clip's level is.
        float duration = fighting ? fadeInDuration : fadeOutDuration;
        float rate = volume / Mathf.Max(0.01f, duration);

        source.volume = Mathf.MoveTowards(
            source.volume,
            target,
            rate * Time.unscaledDeltaTime
        );

        if (!fighting && source.volume <= 0.0001f && source.isPlaying) source.Stop();
    }

    private void ApplyDuck()
    {
        if (!duckAreaAmbience) return;
        if (AreaAmbienceManager.Instance == null) return;

        ducked = true;
        AreaAmbienceManager.Instance.SetDuck(areaDuckLevel, Mathf.Max(0.2f, fadeInDuration * 0.5f));
    }

    private void ReleaseDuck()
    {
        if (!ducked) return;

        ducked = false;

        if (AreaAmbienceManager.Instance == null) return;

        AreaAmbienceManager.Instance.SetDuck(1f, Mathf.Max(0.2f, fadeOutDuration * 0.5f));
    }
}
