using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using PirateGame.Quests;

namespace PirateGame.Encounters
{
    public enum TreasurePlacementSource
    {
        [Tooltip("Only use the hand-placed Spawn Points list.")]
        SpawnPoints,

        [Tooltip("Only use the randomized Treasure Spawn Area.")]
        RandomArea,

        [Tooltip("Try spawn points first, then fall back to the randomized area.")]
        Both
    }

    public enum TreasureSelectionMode
    {
        [Tooltip("Walk through the spawn points in list order.")]
        Sequential,

        [Tooltip("Pick uniformly at random.")]
        Random,

        [Tooltip("Random, but never the immediately previous location.")]
        RandomNoImmediateRepeat
    }

    /// <summary>
    /// A treasure that vanishes, relocates, and reappears a configurable number of times, then
    /// triggers a final challenge (player shrink + trap gauntlet) at its last location.
    ///
    /// Only the treasure's Renderers and Colliders are toggled when it hides - never the GameObject -
    /// so this component keeps running and the relocation sequence can always complete.
    ///
    /// Proximity uses a position test against the Player-tagged object rather than a physics trigger,
    /// which is the same choice QuestZone makes so it survives CharacterController movement,
    /// ragdolls and teleports alike.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TeleportingTreasure : MonoBehaviour
    {
        [Header("Player detection")]
        [Tooltip("Distance at which approaching the player triggers this treasure.")]
        [Min(0.5f)]
        [SerializeField] private float proximityRadius = 7f;

        [Tooltip("Extra distance the player must move away before the treasure can trigger again.")]
        [Min(0f)]
        [SerializeField] private float rearmMargin = 3f;

        [Tooltip("After reappearing, allow an instant re-trigger even if the player never left the radius.")]
        [SerializeField] private bool allowImmediateRetrigger = false;

        [Header("Relocation")]
        [SerializeField] private TreasurePlacementSource placementSource = TreasurePlacementSource.RandomArea;

        [Tooltip("Hand-placed destinations. Drag empty GameObjects here.")]
        [SerializeField] private Transform[] spawnPoints = new Transform[0];

        [Tooltip("Randomized destination region.")]
        [SerializeField] private TreasureSpawnArea spawnArea;

        [SerializeField] private TreasureSelectionMode selectionMode = TreasureSelectionMode.RandomNoImmediateRepeat;

        [Tooltip("How many relocations this treasure performs before the final phase.")]
        [Min(0)]
        [SerializeField] private int relocationCount = 3;

        [Tooltip("When on, the original location counts as location 1, so the treasure relocates Relocation Count - 1 times.")]
        [SerializeField] private bool treatFirstLocationAsOneRelocation = false;

        [Tooltip("Allow returning to a location that was already used.")]
        [SerializeField] private bool allowRevisit = false;

        [Tooltip("Allow the same location twice in a row.")]
        [SerializeField] private bool allowConsecutiveRepeat = false;

        [Tooltip("Minimum distance from the previous destination, used to keep relocations feeling like real moves.")]
        [Min(0f)]
        [SerializeField] private float minimumDistanceFromPrevious = 12f;

        [Tooltip("Never relocate on top of the player.")]
        [Min(0f)]
        [SerializeField] private float minimumDistanceFromPlayer = 10f;

        [Header("Disappearance presentation")]
        [Tooltip("Magic circle left behind at the old position. Hovl 'Magic circle' or 'Teleport' work well.")]
        [SerializeField] private GameObject disappearVfxPrefab;

        [Tooltip("How long the departure effect is kept alive.")]
        [Min(0.1f)]
        [SerializeField] private float disappearVfxLifetime = 3f;

        [Tooltip("Delay between the effect playing and the treasure actually hiding.")]
        [Min(0f)]
        [SerializeField] private float disappearDelay = 0.4f;

        [Tooltip("Hide the treasure's renderers and colliders while it is away.")]
        [SerializeField] private bool hideDuringTeleport = true;

        [Header("Reappearance presentation")]
        [Tooltip("Delay between teleporting and the treasure becoming visible again.")]
        [Min(0f)]
        [SerializeField] private float reappearDelay = 1.6f;

        [Tooltip("Spawn the persistent glow this many seconds before the treasure itself appears.")]
        [SerializeField] private bool glowBeforeTreasure = true;

        [Tooltip("Lead time for the glow. Clamped to the reappear delay.")]
        [Min(0f)]
        [SerializeField] private float glowLeadTime = 0.8f;

        [Header("Persistent glow")]
        [Tooltip("Effect that marks the new location. Hovl 'Star aura' / 'Lightning aura' / vfx_Electricity_01 work well.")]
        [SerializeField] private GameObject glowVfxPrefab;

        [Tooltip("Keep the glow centred on the treasure as it moves.")]
        [SerializeField] private bool glowFollowsTreasure = true;

        [Tooltip("Offset applied to the glow, in world space.")]
        [SerializeField] private Vector3 glowOffset = Vector3.zero;

        [Tooltip("Spin the glow around the world up axis. Negative values reverse it.")]
        [SerializeField] private float glowSpinDegreesPerSecond = 45f;

        [Tooltip("Keep the glow running at the final location once the challenge begins.")]
        [SerializeField] private bool keepGlowDuringFinalPhase = true;

        [Header("Audio")]
        [SerializeField] private AudioClip disappearSound;
        [Range(0f, 1f)] [SerializeField] private float disappearVolume = 1f;
        [SerializeField] private AudioClip appearSound;
        [Range(0f, 1f)] [SerializeField] private float appearVolume = 1f;

        [Tooltip("0 = 2D, 1 = fully 3D positioned.")]
        [Range(0f, 1f)] [SerializeField] private float audioSpatialBlend = 1f;
        [Min(0f)] [SerializeField] private float audioMinDistance = 5f;
        [Min(1f)] [SerializeField] private float audioMaxDistance = 60f;

        [Header("Final phase")]
        [Tooltip("Run the shrink + trap challenge at the last location.")]
        [SerializeField] private bool enableFinalPhase = true;

        [Tooltip("Shrink the player when the final location is reached.")]
        [SerializeField] private bool triggerShrink = true;

        [Tooltip("Shrink controller. Leave empty to find (or add) one on the player.")]
        [SerializeField] private PlayerShrinkEffect shrinkEffect;

        [Tooltip("Add the shrink controller automatically when the player has none.")]
        [SerializeField] private bool autoCreateShrinkEffect = true;

        [Tooltip("Start the trap gauntlet when the final location is reached.")]
        [SerializeField] private bool triggerTrapSequence = true;

        [Tooltip("Gauntlet to run. Leave empty to search this object and its children.")]
        [SerializeField] private TreasureTrapGauntlet trapGauntlet;

        [Header("Events")]
        public UnityEvent onApproached = new UnityEvent();
        public UnityEvent onDisappeared = new UnityEvent();
        public UnityEvent onRelocated = new UnityEvent();
        public UnityEvent onFinalPhaseStarted = new UnityEvent();
        public UnityEvent onEncounterCompleted = new UnityEvent();

        [Header("Debug")]
        [Tooltip("Log every phase transition. Useful while tuning; turn off for shipping.")]
        [SerializeField] private bool logStateChanges = true;

        [Tooltip("Reset relocation progress on Start. Useful for playtesting.")]
        [SerializeField] private bool resetOnStart = true;

        private readonly List<Vector3> visitedPositions = new List<Vector3>();
        private readonly List<Renderer> cachedRenderers = new List<Renderer>();
        private readonly List<Collider> cachedColliders = new List<Collider>();

        private AudioSource audioSource;
        private GameObject glowInstance;
        private bool busy;
        private bool triggerLatch = true;
        private bool finalPhaseTriggered;
        private bool warnedNoDestination;
        private int relocationsDone;
        private int sequentialCursor;
        private int lastSpawnPointIndex = -1;
        private int resolvedSpawnPointIndex = -1;
        private Vector3 lastDestination;
        private bool hasPreviousDestination;
        private float glowSpin;

        public bool IsBusy => busy;
        public bool FinalPhaseTriggered => finalPhaseTriggered;
        public int RelocationsDone => relocationsDone;
        public int RelocationsRequired =>
            Mathf.Max(0, relocationCount - (treatFirstLocationAsOneRelocation ? 1 : 0));

        private void Awake()
        {
            CacheTreasureParts();

            audioSource = GetComponent<AudioSource>();

            if (audioSource == null)
                audioSource = gameObject.AddComponent<AudioSource>();

            audioSource.playOnAwake = false;
            audioSource.spatialBlend = Mathf.Clamp01(audioSpatialBlend);
            audioSource.rolloffMode = AudioRolloffMode.Linear;
            audioSource.minDistance = Mathf.Max(0f, audioMinDistance);
            audioSource.maxDistance = Mathf.Max(audioMinDistance, audioMaxDistance);
            audioSource.dopplerLevel = 0f;

            if (trapGauntlet == null)
                trapGauntlet = GetComponent<TreasureTrapGauntlet>();

            if (trapGauntlet == null)
                trapGauntlet = GetComponentInChildren<TreasureTrapGauntlet>(true);

            lastDestination = transform.position;
        }

        private void Start()
        {
            if (resetOnStart)
                ResetSequence();
        }

        private void CacheTreasureParts()
        {
            cachedRenderers.Clear();
            cachedColliders.Clear();

            foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
                if (renderer != null)
                    cachedRenderers.Add(renderer);

            foreach (Collider collider in GetComponentsInChildren<Collider>(true))
                if (collider != null)
                    cachedColliders.Add(collider);
        }

        private void Update()
        {
            // Presentation upkeep runs even mid-sequence so the glow tracks a moving treasure.
            if (glowInstance != null && glowFollowsTreasure)
                glowInstance.transform.position = transform.position + glowOffset;

            if (glowInstance != null && glowSpinDegreesPerSecond != 0f)
            {
                glowSpin += glowSpinDegreesPerSecond * Time.deltaTime;
                glowInstance.transform.rotation = Quaternion.Euler(0f, glowSpin, 0f);
            }

            if (busy)
                return;

            Vector3 playerPosition = QuestPlayer.TryGetPosition(out Vector3 position)
                ? position
                : Vector3.zero;

            bool hasPlayer = QuestPlayer.GameObject != null;
            bool inside = hasPlayer &&
                          (playerPosition - transform.position).sqrMagnitude <= proximityRadius * proximityRadius;

            // Re-arm only once the player has genuinely walked away.
            if (!inside && !triggerLatch)
            {
                triggerLatch = true;

                if (logStateChanges)
                    Debug.Log(name + ": player left the radius, treasure re-armed.", this);
            }

            if (!inside || !triggerLatch || !hasPlayer)
                return;

            if (finalPhaseTriggered)
                return;

            triggerLatch = false;
            onApproached.Invoke();

            if (relocationsDone < RelocationsRequired)
                StartCoroutine(RelocateRoutine());
            else
                StartCoroutine(BeginFinalPhaseRoutine());
        }

        // ------------------------------------------------------------------ relocation

        private IEnumerator RelocateRoutine()
        {
            busy = true;

            if (logStateChanges)
            {
                Debug.Log(
                    name + ": player approached. Relocating (" + (relocationsDone + 1) + "/" +
                    RelocationsRequired + ").", this);
            }

            Vector3 departurePosition = transform.position;

            // The magic circle belongs to the position being abandoned.
            PlayEffect(disappearVfxPrefab, departurePosition, disappearVfxLifetime);
            PlayClip(disappearSound, disappearVolume);
            onDisappeared.Invoke();

            if (disappearDelay > 0f)
                yield return WaitUnscaled(disappearDelay);

            if (!TryResolveNextDestination(out Vector3 destination))
            {
                // Never leave the treasure hidden on a failed search.
                SetTreasureVisible(true);
                WarnNoDestination();
                busy = false;
                yield break;
            }

            if (hideDuringTeleport)
                SetTreasureVisible(false);

            transform.position = destination;

            if (logStateChanges)
                Debug.Log(name + ": moved to " + destination + ".", this);

            // Glow may lead the treasure in, which makes the new spot readable before it exists.
            float lead = glowBeforeTreasure
                ? Mathf.Clamp(glowLeadTime, 0f, Mathf.Max(0f, reappearDelay))
                : 0f;

            float waitBeforeGlow = Mathf.Max(0f, reappearDelay - lead);

            if (waitBeforeGlow > 0f)
                yield return WaitUnscaled(waitBeforeGlow);

            SpawnGlow();

            if (lead > 0f)
                yield return WaitUnscaled(lead);

            SetTreasureVisible(true);
            PlayClip(appearSound, appearVolume);

            relocationsDone++;
            visitedPositions.Add(destination);
            lastDestination = destination;
            lastSpawnPointIndex = resolvedSpawnPointIndex;
            hasPreviousDestination = true;

            onRelocated.Invoke();

            // Either re-arm immediately, or wait until Update sees the player leave the radius.
            if (allowImmediateRetrigger)
                triggerLatch = true;

            busy = false;
        }

        private bool TryResolveNextDestination(out Vector3 destination)
        {
            destination = transform.position;
            resolvedSpawnPointIndex = -1;

            bool usePoints = placementSource == TreasurePlacementSource.SpawnPoints ||
                             placementSource == TreasurePlacementSource.Both;

            bool useArea = placementSource == TreasurePlacementSource.RandomArea ||
                           placementSource == TreasurePlacementSource.Both;

            if (usePoints && spawnPoints != null && spawnPoints.Length > 0)
            {
                if (TryChooseSpawnPoint(out destination, out int index))
                {
                    resolvedSpawnPointIndex = index;
                    return true;
                }
            }

            if (useArea && spawnArea != null)
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    Vector3 avoid = hasPreviousDestination ? lastDestination : transform.position;

                    if (!spawnArea.TryFindPoint(avoid, Mathf.Max(minimumDistanceFromPrevious, 0.01f),
                            out Vector3 candidate))
                    {
                        break;
                    }

                    if (!IsAcceptable(candidate, false, -1))
                        continue;

                    destination = candidate;
                    return true;
                }
            }

            return false;
        }

        private bool TryChooseSpawnPoint(out Vector3 destination, out int chosenIndex)
        {
            destination = transform.position;
            chosenIndex = -1;

            int count = spawnPoints.Length;

            if (selectionMode == TreasureSelectionMode.Sequential)
            {
                for (int step = 0; step < count; step++)
                {
                    int index = (sequentialCursor + step) % count;
                    Transform point = spawnPoints[index];

                    if (point == null)
                        continue;

                    if (!IsAcceptable(point.position, true, index))
                        continue;

                    destination = point.position;
                    chosenIndex = index;
                    sequentialCursor = (index + 1) % count;
                    return true;
                }

                return false;
            }

            // Gather every acceptable point, then choose.
            var candidates = new List<int>(count);

            for (int i = 0; i < count; i++)
            {
                Transform point = spawnPoints[i];

                if (point != null && IsAcceptable(point.position, true, i))
                    candidates.Add(i);
            }

            // RandomNoImmediateRepeat normally drops the previous point so the treasure never
            // reappears where it just was. AllowConsecutiveRepeat opts back out of that rule.
            if (selectionMode == TreasureSelectionMode.RandomNoImmediateRepeat &&
                !allowConsecutiveRepeat &&
                candidates.Count > 1)
            {
                candidates.Remove(lastSpawnPointIndex);
            }

            if (candidates.Count == 0)
                return false;

            chosenIndex = candidates[Random.Range(0, candidates.Count)];
            destination = spawnPoints[chosenIndex].position;
            return true;
        }

        private bool IsAcceptable(Vector3 candidate, bool isSpawnPoint, int spawnPointIndex)
        {
            // Never on top of the previous destination.
            if (hasPreviousDestination &&
                (candidate - lastDestination).sqrMagnitude < minimumDistanceFromPrevious * minimumDistanceFromPrevious)
            {
                return false;
            }

            // Never on top of the player.
            if (minimumDistanceFromPlayer > 0f &&
                QuestPlayer.TryGetPosition(out Vector3 player) &&
                (candidate - player).sqrMagnitude < minimumDistanceFromPlayer * minimumDistanceFromPlayer)
            {
                return false;
            }

            // Already used. Consecutive-repeat is handled separately by removing the previous index,
            // and AllowConsecutiveRepeat exempts the point that was just used from this revisit check.
            bool exemptAsConsecutiveRepeat = allowConsecutiveRepeat && spawnPointIndex == lastSpawnPointIndex;

            if (!allowRevisit && !exemptAsConsecutiveRepeat && isSpawnPoint && spawnPointIndex >= 0)
            {
                Transform point = spawnPoints[spawnPointIndex];

                if (point != null)
                {
                    foreach (Vector3 visited in visitedPositions)
                        if ((visited - point.position).sqrMagnitude < 0.25f)
                            return false;
                }
            }

            // Designer-authored points are trusted; random candidates were already ground-validated.
            return true;
        }

        // ------------------------------------------------------------------ final phase

        private IEnumerator BeginFinalPhaseRoutine()
        {
            busy = true;
            finalPhaseTriggered = true;

            if (logStateChanges)
                Debug.Log(name + ": final phase starting.", this);

            if (!keepGlowDuringFinalPhase)
                DestroyGlow();

            PlayEffect(disappearVfxPrefab, transform.position, disappearVfxLifetime);
            PlayClip(appearSound, appearVolume);

            onFinalPhaseStarted.Invoke();

            if (enableFinalPhase)
            {
                if (triggerShrink)
                    ApplyShrink();

                if (triggerTrapSequence)
                    StartGauntlet();
            }

            onEncounterCompleted.Invoke();
            busy = false;
            yield break;
        }

        private void ApplyShrink()
        {
            if (shrinkEffect == null)
            {
                GameObject player = QuestPlayer.GameObject;

                if (player == null)
                {
                    Debug.LogWarning(name + ": no player found, so the shrink was skipped.", this);
                    return;
                }

                shrinkEffect = player.GetComponent<PlayerShrinkEffect>();

                if (shrinkEffect == null && autoCreateShrinkEffect)
                {
                    shrinkEffect = player.AddComponent<PlayerShrinkEffect>();

                    if (logStateChanges)
                        Debug.Log(name + ": added PlayerShrinkEffect to the player automatically.", this);
                }
            }

            if (shrinkEffect == null)
            {
                Debug.LogWarning(
                    name + ": shrink is enabled but no PlayerShrinkEffect was found or created.", this);
                return;
            }

            shrinkEffect.Play();
        }

        private void StartGauntlet()
        {
            if (trapGauntlet == null)
            {
                Debug.LogWarning(
                    name + ": trap sequence is enabled but no TreasureTrapGauntlet is assigned.", this);
                return;
            }

            trapGauntlet.StartSequence();
        }

        // ------------------------------------------------------------------ visibility

        /// <summary>Toggles renderers and colliders only. Never disables this GameObject.</summary>
        public void SetTreasureVisible(bool visible)
        {
            foreach (Renderer renderer in cachedRenderers)
                if (renderer != null)
                    renderer.enabled = visible;

            foreach (Collider collider in cachedColliders)
                if (collider != null)
                    collider.enabled = visible;
        }

        // ------------------------------------------------------------------ glow

        private void SpawnGlow()
        {
            DestroyGlow();

            if (glowVfxPrefab == null)
                return;

            glowInstance = Instantiate(
                glowVfxPrefab,
                transform.position + glowOffset,
                Quaternion.identity);

            foreach (ParticleSystem particles in glowInstance.GetComponentsInChildren<ParticleSystem>(true))
                particles.Play(true);
        }

        private void DestroyGlow()
        {
            if (glowInstance == null)
                return;

            foreach (ParticleSystem particles in glowInstance.GetComponentsInChildren<ParticleSystem>(true))
                particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            // Short grace so looping effects do not pop out of existence.
            Destroy(glowInstance, 1.5f);
            glowInstance = null;
        }

        // ------------------------------------------------------------------ audio / fx

        private void PlayEffect(GameObject prefab, Vector3 position, float lifetime)
        {
            if (prefab == null)
                return;

            GameObject effect = Instantiate(prefab, position, Quaternion.identity);

            foreach (ParticleSystem particles in effect.GetComponentsInChildren<ParticleSystem>(true))
                particles.Play(true);

            Destroy(effect, Mathf.Max(0.1f, lifetime));
        }

        private void PlayClip(AudioClip clip, float volume)
        {
            if (clip == null || audioSource == null || volume <= 0f)
                return;

            audioSource.PlayOneShot(clip, Mathf.Clamp01(volume));
        }

        // ------------------------------------------------------------------ reset / debug

        /// <summary>Restores the treasure to its starting state so the encounter can be replayed.</summary>
        public void ResetSequence()
        {
            StopAllCoroutines();

            busy = false;
            finalPhaseTriggered = false;
            triggerLatch = true;
            relocationsDone = 0;
            sequentialCursor = 0;
            lastSpawnPointIndex = -1;
            resolvedSpawnPointIndex = -1;
            hasPreviousDestination = false;
            warnedNoDestination = false;
            lastDestination = transform.position;

            visitedPositions.Clear();

            DestroyGlow();
            SetTreasureVisible(true);

            if (trapGauntlet != null)
                trapGauntlet.StopSequence();
        }

        public void ForceRelocateNow()
        {
            if (busy || finalPhaseTriggered)
                return;

            StartCoroutine(RelocateRoutine());
        }

        public void ForceFinalPhaseNow()
        {
            if (busy || finalPhaseTriggered)
                return;

            StartCoroutine(BeginFinalPhaseRoutine());
        }

        private void WarnNoDestination()
        {
            if (warnedNoDestination)
                return;

            warnedNoDestination = true;

            Debug.LogWarning(
                name + ": no valid relocation destination was found. The treasure stayed where it was. " +
                "Check that Spawn Points are assigned, or that the Treasure Spawn Area's Ground Layers " +
                "match the island and its region actually contains walkable ground.", this);
        }

        private static IEnumerator WaitUnscaled(float seconds)
        {
            float end = Time.unscaledTime + Mathf.Max(0f, seconds);

            while (Time.unscaledTime < end)
                yield return null;
        }

        private void OnDisable()
        {
            // If the sequence was interrupted while the treasure was hidden, never leave it invisible.
            if (busy)
            {
                busy = false;
                SetTreasureVisible(true);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, proximityRadius);

            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.35f);
            Gizmos.DrawWireSphere(transform.position, proximityRadius + rearmMargin);

            if (spawnPoints == null)
                return;

            Gizmos.color = new Color(0.3f, 1f, 0.6f, 0.9f);

            for (int i = 0; i < spawnPoints.Length; i++)
            {
                Transform point = spawnPoints[i];

                if (point == null)
                    continue;

                Gizmos.DrawWireSphere(point.position, 1.5f);
            }
        }
    }
}
