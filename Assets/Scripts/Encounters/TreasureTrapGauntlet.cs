using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using PirateGame.Combat;
using PirateGame.Quests;

namespace PirateGame.Encounters
{
    public enum GauntletSelectionMode
    {
        [Tooltip("Runs through the attack list in order, looping.")]
        FixedOrder,

        [Tooltip("Picks uniformly at random.")]
        Random,

        [Tooltip("Picks using each attack's Weight.")]
        WeightedRandom
    }

    public enum GauntletEndCondition
    {
        [Tooltip("Ends at whichever comes first: Max Attacks or Max Total Duration. This is the default.")]
        EitherLimit,

        [Tooltip("Always fires every scheduled attack, even if Max Total Duration is exceeded.")]
        CompleteAllAttacks,

        [Tooltip("Ends only when Max Total Duration is reached.")]
        DurationOnly,

        [Tooltip("Ends only when Max Attacks have been fired.")]
        AttackCountOnly
    }

    public enum GauntletPlayerDeathBehaviour
    {
        [Tooltip("The sequence keeps scheduling attacks.")]
        Continue,

        [Tooltip("No new attacks are scheduled until the player is revived. Live hazards stay active.")]
        PauseSequence,

        [Tooltip("The whole sequence stops immediately and cleans up.")]
        StopSequence
    }

    /// <summary>
    /// Schedules a configurable barrage of magical hazards around an encounter anchor.
    ///
    /// Guarantees enforced here:
    ///  - one running sequence only (StartSequence is idempotent, so no duplicate coroutines),
    ///  - a hard cap on simultaneous hazards and on total spawns,
    ///  - every hazard self-terminates on unscaled time, so nothing runs forever,
    ///  - StopSequence stops the scheduler and destroys every live hazard and its effects.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TreasureTrapGauntlet : MonoBehaviour
    {
        [Header("Sequence")]
        [Tooltip("Master switch. When off, StartSequence does nothing.")]
        [SerializeField] private bool enableTrapSequence = true;

        [Tooltip("Delay before the first attack after the sequence starts.")]
        [Min(0f)]
        [SerializeField] private float warmupSeconds = 0.5f;

        [Tooltip("Anchor the attacks are placed around. Leave empty to use this transform.")]
        [SerializeField] private Transform anchor;

        [Header("Attack list")]
        [SerializeField] private HazardAttackDefinition[] attacks = new HazardAttackDefinition[0];
        [SerializeField] private GauntletSelectionMode selectionMode = GauntletSelectionMode.WeightedRandom;

        [Header("Limits")]
        [Tooltip("Stop condition. EitherLimit ends at whichever limit is reached first.")]
        [SerializeField] private GauntletEndCondition endCondition = GauntletEndCondition.EitherLimit;

        [Tooltip("Maximum attacks fired. 0 means unlimited (use with DurationOnly).")]
        [Min(0)]
        [SerializeField] private int maximumAttacks = 12;

        [Tooltip("Maximum total sequence duration in seconds. 0 means unlimited.")]
        [Min(0f)]
        [SerializeField] private float maximumDuration = 45f;

        [Tooltip("Minimum gap between attacks.")]
        [Min(0f)]
        [SerializeField] private float minimumDelay = 0.8f;

        [Tooltip("Maximum gap between attacks.")]
        [Min(0f)]
        [SerializeField] private float maximumDelay = 2.2f;

        [Tooltip("How many hazards may be alive at once.")]
        [Min(1)]
        [SerializeField] private int maximumSimultaneous = 2;

        [Tooltip("Allows the same attack definition twice in a row.")]
        [SerializeField] private bool allowConsecutiveRepeat = false;

        [Tooltip("Allow different attacks to run at the same time. When off, attacks never overlap.")]
        [SerializeField] private bool allowOverlap = true;

        [Header("Placement")]
        [Tooltip("Snap hazards down onto real ground before spawning.")]
        [SerializeField] private bool snapToGround = true;

        [SerializeField] private LayerMask groundLayers = 1 << 11;

        [Tooltip("How far above the hazard's own spawn point the ground probe starts. Keep this " +
                 "small: this scene has a rock arch roughly 16 units above the treasure, and a " +
                 "tall probe would snap hazards onto the roof instead of the floor.")]
        [Min(0f)]
        [SerializeField] private float groundProbeOffset = 2f;

        [Tooltip("How far down the ground probe reaches.")]
        [Min(1f)]
        [SerializeField] private float groundProbeDistance = 30f;

        [Header("Damage")]
        [Tooltip("Who hazards may damage. PlayerHurtBox is the player's layer.")]
        [SerializeField] private LayerMask victims = 1 << 12;

        [Tooltip("Blocks line of sight. Leave empty to disable the occlusion test.")]
        [SerializeField] private LayerMask blocking = 1 << 11;

        [Tooltip("Reject hits that cannot see the hazard centre. Turn off for effects that should pass through geometry.")]
        [SerializeField] private bool respectLineOfSight = false;

        [Header("Stop rules")]
        [SerializeField] private GauntletPlayerDeathBehaviour playerDeathBehaviour =
            GauntletPlayerDeathBehaviour.PauseSequence;

        [Tooltip("Stop the sequence when the player leaves the encounter area.")]
        [SerializeField] private bool stopWhenPlayerLeaves = true;

        [Tooltip("Distance from the anchor beyond which the sequence stops.")]
        [Min(1f)]
        [SerializeField] private float leaveRadius = 40f;

        [Tooltip("Allow StartSequence again after a sequence has finished.")]
        [SerializeField] private bool restartable = true;

        [Header("Events")]
        public UnityEvent onSequenceStarted = new UnityEvent();
        public UnityEvent onSequenceEnded = new UnityEvent();
        public UnityEvent<string> onAttackFired = new UnityEvent<string>();

        private readonly List<HazardAttackInstance> liveHazards = new List<HazardAttackInstance>();
        private Coroutine routine;
        private Transform resolvedAnchor;
        private Health playerHealth;
        private bool running;
        private bool completedOnce;
        private int firedCount;
        private int lastIndex = -1;
        private int orderedCursor;
        private float startTime;

        public bool IsRunning => running;
        public int AttacksFired => firedCount;
        public int LiveHazardCount => liveHazards.Count;
        public int TotalAttackEntries => attacks != null ? attacks.Length : 0;

        private void Awake()
        {
            resolvedAnchor = anchor != null ? anchor : transform;
        }

        // ------------------------------------------------------------------ public API

        public void StartSequence()
        {
            if (!enableTrapSequence)
                return;

            if (running)
                return;

            if (completedOnce && !restartable)
                return;

            if (attacks == null || attacks.Length == 0)
            {
                Debug.LogWarning(name + ": TreasureTrapGauntlet has no attacks configured.", this);
                return;
            }

            if (!AnyUsableAttack())
            {
                Debug.LogWarning(
                    name + ": every configured attack has zero damage, zero weight or zero active time. " +
                    "Nothing can be scheduled.", this);
                return;
            }

            resolvedAnchor = anchor != null ? anchor : transform;
            playerHealth = ResolvePlayerHealth();

            running = true;
            firedCount = 0;
            lastIndex = -1;
            orderedCursor = 0;
            startTime = Time.unscaledTime;

            onSequenceStarted.Invoke();
            routine = StartCoroutine(ScheduleLoop());
        }

        public void StopSequence()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }

            bool wasRunning = running;
            running = false;

            for (int i = liveHazards.Count - 1; i >= 0; i--)
            {
                HazardAttackInstance hazard = liveHazards[i];

                if (hazard != null)
                    hazard.StopNow();
            }

            liveHazards.Clear();

            if (wasRunning)
            {
                completedOnce = true;
                onSequenceEnded.Invoke();
            }
        }

        public void RestartSequence()
        {
            StopSequence();
            completedOnce = false;
            StartSequence();
        }

        // ------------------------------------------------------------------ scheduling

        private IEnumerator ScheduleLoop()
        {
            float deadline = maximumDuration > 0f
                ? startTime + maximumDuration
                : float.PositiveInfinity;

            if (warmupSeconds > 0f)
                yield return WaitUnscaled(warmupSeconds);

            while (running)
            {
                // ---- stop rules
                if (stopWhenPlayerLeaves && PlayerDistanceFromAnchor() > leaveRadius)
                {
                    StopSequence();
                    yield break;
                }

                if (playerHealth != null && playerHealth.IsDead)
                {
                    if (playerDeathBehaviour == GauntletPlayerDeathBehaviour.StopSequence)
                    {
                        StopSequence();
                        yield break;
                    }

                    if (playerDeathBehaviour == GauntletPlayerDeathBehaviour.PauseSequence)
                    {
                        // Hold the schedule; live hazards still resolve themselves.
                        yield return null;
                        continue;
                    }
                }

                float elapsed = Time.unscaledTime - startTime;
                bool timeUp = elapsed >= maximumDuration && maximumDuration > 0f;
                bool countUp = maximumAttacks > 0 && firedCount >= maximumAttacks;

                switch (endCondition)
                {
                    case GauntletEndCondition.DurationOnly:
                        if (timeUp) { StopSequence(); yield break; }
                        break;

                    case GauntletEndCondition.AttackCountOnly:
                        if (countUp) { StopSequence(); yield break; }
                        break;

                    case GauntletEndCondition.CompleteAllAttacks:
                        if (countUp) { StopSequence(); yield break; }
                        break;

                    default: // EitherLimit
                        if (timeUp || countUp) { StopSequence(); yield break; }
                        break;
                }

                // ---- concurrency gate
                PruneFinishedHazards();

                int allowedSimultaneous = allowOverlap ? Mathf.Max(1, maximumSimultaneous) : 1;

                if (liveHazards.Count >= allowedSimultaneous)
                {
                    yield return null;
                    continue;
                }

                // ---- fire one attack
                if (!TryPickAttack(out HazardAttackDefinition definition))
                {
                    StopSequence();
                    yield break;
                }

                Fire(definition);
                firedCount++;

                float gap = Random.Range(
                    Mathf.Max(0f, minimumDelay),
                    Mathf.Max(Mathf.Max(0f, minimumDelay), maximumDelay));

                yield return WaitUnscaled(gap);
            }
        }

        private void Fire(HazardAttackDefinition definition)
        {
            Vector3 position = ResolveSpawnPoint(definition, out Quaternion rotation);

            // Probe from just above the resolved point, never from high overhead: the rock arch
            // above the treasure would be hit first and hazards would land on the roof.
            if (snapToGround &&
                Physics.Raycast(
                    position + Vector3.up * groundProbeOffset,
                    Vector3.down,
                    out RaycastHit hit,
                    groundProbeOffset + groundProbeDistance,
                    groundLayers,
                    QueryTriggerInteraction.Ignore))
            {
                position = hit.point;
                rotation = Quaternion.FromToRotation(Vector3.up, hit.normal) * rotation;
            }

            HazardAttackInstance hazard = HazardAttackInstance.Spawn(
                definition,
                position,
                rotation,
                gameObject,
                victims,
                blocking,
                respectLineOfSight,
                OnHazardFinished);

            if (hazard != null)
                liveHazards.Add(hazard);

            onAttackFired.Invoke(definition.attackName);
        }

        private Vector3 ResolveSpawnPoint(HazardAttackDefinition definition, out Quaternion rotation)
        {
            Vector3 anchorPoint = resolvedAnchor != null ? resolvedAnchor.position : transform.position;
            Vector3 playerPoint = GetPlayerPosition();

            switch (definition.targeting)
            {
                case HazardTargeting.AtPlayer:
                    rotation = FaceFrom(anchorPoint, playerPoint);
                    return playerPoint;

                case HazardTargeting.BetweenPlayerAndTreasure:
                {
                    Vector3 point = Vector3.Lerp(
                        anchorPoint, playerPoint, Random.Range(0.15f, 0.85f));
                    rotation = FaceFrom(anchorPoint, playerPoint);
                    return point;
                }

                case HazardTargeting.FixedPoints:
                {
                    Transform[] points = definition.fixedPoints;

                    if (points != null && points.Length > 0)
                    {
                        Transform chosen = points[Random.Range(0, points.Length)];

                        if (chosen != null)
                        {
                            rotation = FaceFrom(anchorPoint, chosen.position);
                            return chosen.position;
                        }
                    }

                    // No usable fixed point: fall back to a ring around the anchor rather than failing.
                    rotation = FaceFrom(anchorPoint, playerPoint);
                    return RandomRingPoint(anchorPoint, definition);
                }

                default: // AroundTreasure
                    rotation = FaceFrom(anchorPoint, playerPoint);
                    return RandomRingPoint(anchorPoint, definition);
            }
        }

        private static Vector3 RandomRingPoint(Vector3 anchorPoint, HazardAttackDefinition definition)
        {
            float min = Mathf.Max(0f, definition.minimumDistanceFromAnchor);
            float max = Mathf.Max(min + 0.1f, definition.maximumDistanceFromAnchor);
            float distance = Random.Range(min, max);

            Vector2 direction = Random.insideUnitCircle.normalized;

            if (direction.sqrMagnitude < 0.0001f)
                direction = Vector2.right;

            return anchorPoint + new Vector3(direction.x, 0f, direction.y) * distance;
        }

        private static Quaternion FaceFrom(Vector3 anchorPoint, Vector3 target)
        {
            Vector3 forward = target - anchorPoint;
            forward.y = 0f;

            if (forward.sqrMagnitude < 0.0001f)
                return Quaternion.identity;

            return Quaternion.LookRotation(forward.normalized, Vector3.up);
        }

        // ------------------------------------------------------------------ selection

        private bool TryPickAttack(out HazardAttackDefinition definition)
        {
            definition = null;

            int count = attacks.Length;
            int candidate = -1;

            for (int attempt = 0; attempt < count * 3; attempt++)
            {
                int index = selectionMode == GauntletSelectionMode.FixedOrder
                    ? orderedCursor % count
                    : PickIndex();

                if (selectionMode == GauntletSelectionMode.FixedOrder)
                    orderedCursor++;

                if (index < 0 || index >= count)
                    continue;

                HazardAttackDefinition entry = attacks[index];

                if (entry == null || !entry.IsUsable)
                    continue;

                if (!allowConsecutiveRepeat && count > 1 && index == lastIndex)
                    continue;

                candidate = index;
                break;
            }

            if (candidate < 0)
            {
                // Everything was rejected (only one entry, or consecutive-repeat lockout).
                for (int i = 0; i < count; i++)
                {
                    if (attacks[i] != null && attacks[i].IsUsable)
                    {
                        candidate = i;
                        break;
                    }
                }
            }

            if (candidate < 0)
                return false;

            lastIndex = candidate;
            definition = attacks[candidate];
            return true;
        }

        private int PickIndex()
        {
            int count = attacks.Length;

            if (selectionMode != GauntletSelectionMode.WeightedRandom)
                return Random.Range(0, count);

            float total = 0f;

            for (int i = 0; i < count; i++)
                if (attacks[i] != null && attacks[i].IsUsable)
                    total += attacks[i].weight;

            if (total <= 0f)
                return Random.Range(0, count);

            float roll = Random.value * total;

            for (int i = 0; i < count; i++)
            {
                HazardAttackDefinition entry = attacks[i];

                if (entry == null || !entry.IsUsable || entry.weight <= 0f)
                    continue;

                roll -= entry.weight;

                if (roll <= 0f)
                    return i;
            }

            return Random.Range(0, count);
        }

        private bool AnyUsableAttack()
        {
            for (int i = 0; i < attacks.Length; i++)
                if (attacks[i] != null && attacks[i].IsUsable)
                    return true;

            return false;
        }

        // ------------------------------------------------------------------ helpers

        private void OnHazardFinished(HazardAttackInstance hazard)
        {
            liveHazards.Remove(hazard);
        }

        private void PruneFinishedHazards()
        {
            for (int i = liveHazards.Count - 1; i >= 0; i--)
                if (liveHazards[i] == null || liveHazards[i].Finished)
                    liveHazards.RemoveAt(i);
        }

        private static IEnumerator WaitUnscaled(float seconds)
        {
            float end = Time.unscaledTime + Mathf.Max(0f, seconds);

            while (Time.unscaledTime < end)
                yield return null;
        }

        private float PlayerDistanceFromAnchor()
        {
            if (!QuestPlayer.TryGetPosition(out Vector3 player))
                return 0f;

            Vector3 anchorPoint = resolvedAnchor != null ? resolvedAnchor.position : transform.position;
            return Vector3.Distance(player, anchorPoint);
        }

        private Vector3 GetPlayerPosition()
        {
            if (QuestPlayer.TryGetPosition(out Vector3 position))
                return position;

            return resolvedAnchor != null ? resolvedAnchor.position : transform.position;
        }

        private Health ResolvePlayerHealth()
        {
            GameObject player = QuestPlayer.GameObject;
            return player != null ? player.GetComponent<Health>() : null;
        }

        private void OnDisable()
        {
            StopSequence();
        }

        private void OnDrawGizmosSelected()
        {
            Transform target = anchor != null ? anchor : transform;

            Gizmos.color = new Color(1f, 0.35f, 0.3f, 0.6f);
            Gizmos.DrawWireSphere(target.position, leaveRadius);

            if (attacks == null)
                return;

            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.5f);

            foreach (HazardAttackDefinition definition in attacks)
            {
                if (definition == null)
                    continue;

                Gizmos.DrawWireSphere(target.position, definition.maximumDistanceFromAnchor);
            }
        }
    }
}
