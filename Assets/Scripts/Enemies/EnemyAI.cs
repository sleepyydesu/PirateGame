using UnityEngine;
using UnityEngine.AI;
using PirateGame.Combat;
using PirateGame.Progression;
using PirateGame.PlayerV2;

namespace PirateGame.Enemies
{
    /// <summary>
    /// Finite-state-machine enemy AI for land pirates (FSM approach from the
    /// Jojik "Unity 3D RPG Combat System" tutorial, extended for group combat).
    ///
    /// States:
    ///   Idle    — stand at spawn (or wait between patrol points)
    ///   Patrol  — walk between patrol points (optional; idles if none set)
    ///   Chase   — run toward the player after spotting them
    ///   Circle  — engaged but waiting for an attack token: strafe on a ring
    ///             around the player (this is what makes groups feel coordinated)
    ///   Attack  — windup → hit → recovery, with a parry window during windup
    ///   Stagger — briefly stunned (after being parried or hit)
    ///   Return  — lost the player, walk back to spawn/patrol
    ///   Dead    — terminal
    ///
    /// PARRY SUPPORT (for the future parry system):
    ///   * During the attack WINDUP phase, <see cref="IsInParryWindow"/> is true.
    ///   * The player's parry code should call <see cref="OnParried"/> in that
    ///     window — the enemy cancels its attack and enters Stagger.
    ///
    /// ANIMATION SLOTS (all optional — nothing breaks if the Animator or a
    /// parameter is missing; hook these up when animations are ready):
    ///   float   "Speed"     — 0..1 normalized movement speed (blend tree idle/walk/run)
    ///   trigger "Attack"    — fired at the start of the attack windup
    ///   trigger "Hit"       — fired when this enemy takes damage
    ///   trigger "Parried"   — fired when the player parries this enemy
    ///   trigger "Die"       — fired on death
    ///   Optional animation events on the attack clip:
    ///     AnimEvent_AttackImpact() — the exact frame the sword should deal damage
    ///     AnimEvent_AttackEnd()    — the last frame of the attack animation
    ///   (until events are wired, timing falls back to the inspector durations)
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class EnemyAI : MonoBehaviour, IIncomingDamageFilter
    {
        public enum State { Idle, Patrol, Chase, Circle, Attack, Stagger, Defend, Return, Dead }

        private enum AttackPhase { None, Windup, Impact, Recovery }

        [Header("Detection")]
        [Tooltip("How far the enemy can see the player.")]
        [SerializeField] private float viewRadius = 12f;
        [Tooltip("Field of view in degrees (full cone).")]
        [SerializeField] private float viewAngle = 110f;
        [Tooltip("Inside this radius the player is noticed even behind the enemy.")]
        [SerializeField] private float instantDetectRadius = 2.5f;
        [Tooltip("Layers that block line of sight (walls, rocks...). Leave as Everything minus the characters.")]
        [SerializeField] private LayerMask obstacleMask = ~0;
        [Tooltip("Seconds the player must stay unseen before the enemy gives up.")]
        [SerializeField] private float loseSightTime = 4f;

        [Header("Movement")]
        [Tooltip("Speed while patrolling / returning home.")]
        [SerializeField] private float walkSpeed = 2f;
        [Tooltip("Speed while CHASING the player. Keep this well above walk speed so the charge reads clearly.")]
        [SerializeField] private float runSpeed = 6f;
        [Tooltip("How fast the enemy gets up to speed. Higher = snappier lunge when it spots you.")]
        [SerializeField] private float acceleration = 30f;

        [Header("Patrol")]
        [Tooltip("Route to walk. Leave EMPTY to make this enemy a stationary guard that idles at its spawn point.")]
        [SerializeField] private PatrolRoute patrolRoute;
        [Tooltip("Alternative to a PatrolRoute: drop individual waypoint transforms here. Ignored if a Patrol Route is set.")]
        [SerializeField] private Transform[] patrolPoints;
        [Tooltip("Seconds to pause at each waypoint (plays the idle animation).")]
        [SerializeField] private float patrolWaitTime = 2f;
        [Tooltip("Random extra wait on top, so a group of enemies doesn't move in lockstep.")]
        [SerializeField] private float patrolWaitVariance = 1f;
        [Tooltip("Start at the nearest waypoint instead of the first one.")]
        [SerializeField] private bool startAtNearestWaypoint = true;

        [Header("Guard behaviour (stationary enemies)")]
        [Tooltip("Stationary guards slowly sweep their view around, so they feel alive and can still catch you.")]
        [SerializeField] private bool scanWhileGuarding = true;
        [Tooltip("How far to the left/right the guard sweeps, in degrees.")]
        [SerializeField] private float scanAngle = 60f;
        [Tooltip("Seconds for one full left-right-left sweep.")]
        [SerializeField] private float scanPeriod = 6f;

        [Header("Combat")]
        [SerializeField] private float attackRange = 1.8f;
        [Tooltip("Ring distance kept while circling / waiting for an attack token.")]
        [SerializeField] private float circleRadius = 3.5f;
        [Tooltip("Sideways strafe speed while circling the player.")]
        [SerializeField] private float circleSpeed = 1.5f;
        [SerializeField] private float attackDamage = 10f;
        [Tooltip("How far a landed hit shoves the player back.")]
        [Min(0f)] private float attackKnockbackDistance = 0.9f;
        [Tooltip("Seconds the knockback shove takes.")]
        [Min(0.05f)] private float attackKnockbackSeconds = 0.22f;
        [Tooltip("Seconds of telegraph before the hit lands. This is the PARRY WINDOW.")]
        [SerializeField] private float attackWindupTime = 0.6f;
        [Tooltip("Seconds after the hit before the enemy can act again.")]
        [SerializeField] private float attackRecoveryTime = 0.9f;
        [SerializeField] private float attackCooldown = 1.5f;
        [Tooltip("Seconds stunned after being parried.")]
        [SerializeField] private float parryStaggerTime = 2f;
        [Tooltip("Seconds stunned when taking a normal hit.")]
        [SerializeField] private float hitStaggerTime = 0.35f;
        [Tooltip("If an enemy holds an attack slot this long without landing a strike, it gives the slot to a crewmate.")]
        [SerializeField] private float maxTokenHoldTime = 3f;

        [Header("Ragdoll")]
        [SerializeField] private GameObject ragdollPrefab;
        [SerializeField] private Transform ragdollRootBone; // root bone reference on the RAGDOLL prefab, matching the animated skeleton's hierarchy

        [Header("Animation (optional)")]
        [SerializeField] private Animator animator;
        [Tooltip("How many attack clips sit in the Attack state's blend tree (thresholds 0,1,2...). " +
                 "One is picked at random per swing. Set to 1 if you only have a single attack clip.")]
        [SerializeField] private int attackVariantCount = 3;
        [Tooltip("If true, damage is applied by AnimEvent_AttackImpact() on the attack clip instead of the windup timer.")]
        [SerializeField] private bool useAnimationEvents = false;

        [Header("Defense")]
        [Tooltip("Raise Enemy_Defense as a guard before a visible player attack, and control the knockback hits apply.")]
        [SerializeField] private DefenseSettings defense = new DefenseSettings();

        [System.Serializable]
        public sealed class DefenseSettings
        {
            [Tooltip("Off keeps this enemy purely offensive: it never guards and takes no knockback.")]
            public bool enabled = true;

            [Header("Reaction")]
            [Tooltip("Player attacks noticed further away than this are ignored.")]
            [Min(0.1f)] public float noticeDistance = 3.6f;
            [Tooltip("How far off this enemy's facing the player can be and still be noticed.")]
            [Range(1f, 180f)] public float sightHalfAngle = 85f;
            [Tooltip("The player must be facing this enemy within this angle before it reacts.")]
            [Range(1f, 180f)] public float playerAttackHalfAngle = 80f;
            [Tooltip("Delay between seeing the attack and the guard coming up.")]
            public Vector2 reactionSeconds = new Vector2(0.18f, 0.30f);
            [Range(0f, 1f)] public float guardChance = 0.45f;

            [Header("Guard")]
            [Tooltip("How long the enemy holds the defense animation.")]
            [Min(0.1f)] public float guardHoldSeconds = 0.85f;
            [Tooltip("Safety net: if the Defend clip fires no AE_GuardOn within this many seconds, the guard is abandoned.")]
            [Min(0.1f)] public float guardRaiseWatchdog = 0.65f;
            [Tooltip("Seconds after the guard drops before it can be raised again.")]
            [Min(0f)] public float guardCooldown = 1f;
            [Tooltip("Hits arriving outside this angle around the enemy's facing are not blocked.")]
            [Range(0f, 180f)] public float blockHalfAngle = 60f;
            [Tooltip("Fraction of the damage that still gets through a successful block.")]
            [Range(0f, 1f)] public float chipFraction = 0.05f;
            [Tooltip("Scales both the guard push and the knockback for Heavy hits.")]
            [Min(1f)] public float heavyMultiplier = 1.5f;

            [Header("Push and knockback")]
            [Tooltip("Distance the guard is shoved back when it absorbs a hit.")]
            [Min(0f)] public float guardPushDistance = 0.15f;
            [Min(0.05f)] public float guardPushSeconds = 0.12f;
            [Tooltip("Distance the enemy is knocked back by a hit that got through.")]
            [Min(0f)] public float hitKnockbackDistance = 0.45f;
            [Min(0.05f)] public float hitKnockbackSeconds = 0.18f;
        }

        // ---- public state (read by other systems / debugging) ----
        public State CurrentState { get; private set; } = State.Idle;

        /// <summary>True while this enemy's attack can be parried (windup phase).</summary>
        public bool IsInParryWindow => attackPhase == AttackPhase.Windup;

        // ---- internals ----
        private NavMeshAgent agent;
        private Health health;
        private EnemyGroupCoordinator crew;   // cached in OnEnable — the squad's brain
        private Transform player;
        private Health playerHealth;

        private Vector3 spawnPosition;
        private Quaternion spawnRotation;
        private int patrolIndex;
        private int patrolDirection = 1;   // for PingPong routes
        private float currentWaitTime;     // this stop's randomised pause
        private float stateTimer;          // generic per-state timer
        private float lastSeenTimer;       // time since player was last visible
        private Vector3 lastKnownPlayerPos;
        private float attackCooldownTimer;
        private AttackPhase attackPhase = AttackPhase.None;
        private float circleDirection = 1f; // 1 = clockwise, -1 = counter-clockwise
        private float circleDirTimer;
        private float repathTimer;
        private float tokenHoldTimer;
        private EnemyLoot loot;

        // ---- defense / knockback ----
        private PlayerCombat playerCombat;
        private Transform combatOwner;
        private uint observedAttackSerial;
        private bool defendPending, guardActive, guardEverRaised;
        private float defendAt, defendExpires, defendReadyAt;
        private Vector3 pushDirection;
        private float pushDistance, pushElapsed, pushDuration;

        // Animator parameter caching so missing parameters never spam warnings.
        private static readonly int SpeedParam = Animator.StringToHash("Speed");
        private static readonly int AttackParam = Animator.StringToHash("Attack");
        private static readonly int HitParam = Animator.StringToHash("Hit");
        private static readonly int ParriedParam = Animator.StringToHash("Parried");
        private static readonly int DieParam = Animator.StringToHash("Die");
        private static readonly int DefendParam = Animator.StringToHash("Defend");
        private static readonly int GuardingParam = Animator.StringToHash("Guarding");
        private static readonly int AttackVariantParam = Animator.StringToHash("AttackVariant");
        private static readonly int DefendStateHash = Animator.StringToHash("Base Layer.Defend");
        private System.Collections.Generic.HashSet<int> animatorParams;

        // ================================================================ lifecycle

        private void Awake()
        {
            loot = GetComponent<EnemyLoot>();
            agent = GetComponent<NavMeshAgent>();
            health = GetComponent<Health>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            CacheAnimatorParams();

            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
        }

        private void OnEnable()
        {
            crew = EnemyGroupCoordinator.Instance;
            crew.Register(this);
            if (health != null)
            {
                health.OnDamaged += HandleDamaged;
                health.OnDeath += HandleDeath;
                health.InstallDamageFilter(this);;
            }
        }

        private void OnDisable()
        {
            // Use Existing, never Instance — this runs during scene teardown, and
            // creating a GameObject there makes Unity log a cleanup error.
            if (EnemyGroupCoordinator.Existing != null)
                EnemyGroupCoordinator.Existing.Unregister(this);
            if (health != null)
            {
                health.OnDamaged -= HandleDamaged;
                health.OnDeath -= HandleDeath;
                health.RemoveDamageFilter(this);;
            }
        }

        private void Start()
        {
            FindPlayer();

            // Begin at whichever waypoint we're already standing near, so enemies
            // don't all walk back to waypoint 0 when the scene starts.
            if (startAtNearestWaypoint && patrolRoute != null && patrolRoute.Count > 0)
                patrolIndex = patrolRoute.GetClosestIndex(transform.position);

            EnterState(HasPatrolPath ? State.Patrol : State.Idle);
        }

        private void Update()
        {
            if (CurrentState == State.Dead) return;

            if (player == null)
            {
                // Player may spawn after us — keep looking occasionally.
                if (Time.frameCount % 60 == 0) FindPlayer();
            }

            attackCooldownTimer -= Time.deltaTime;

            TickDefenseIntent();
            TickPush();
            attackCooldownTimer -= Time.deltaTime;

            switch (CurrentState)
            {
                case State.Idle:    TickIdle();    break;
                case State.Patrol:  TickPatrol();  break;
                case State.Chase:   TickChase();   break;
                case State.Circle:  TickCircle();  break;
                case State.Attack:  TickAttack();  break;
                case State.Stagger: TickStagger(); break;
                case State.Defend:  TickDefend();  break;
                case State.Return:  TickReturn();  break;
            }

            UpdateAnimator();
        }

        // ================================================================ state machine core

        private void EnterState(State next)
        {
            // ----- exit current -----
            switch (CurrentState)
            {
                case State.Attack:
                    attackPhase = AttackPhase.None;
                    crew.ReleaseAttackToken(this);
                    break;
                case State.Defend:
                    guardActive = false;
                    SetBool(GuardingParam, false);
                    break;
            }

            CurrentState = next;
            stateTimer = 0f;

            // ----- enter next -----
            switch (next)
            {
                case State.Idle:
                    SetAgentStopped(true);
                    agent.speed = walkSpeed;
                    SetAgentAutoRotate(true);
                    // Randomise each pause so a squad on the same route desynchronises.
                    currentWaitTime = patrolWaitTime + Random.Range(0f, patrolWaitVariance);
                    break;

                case State.Patrol:
                    SetAgentStopped(false);
                    agent.speed = walkSpeed;
                    agent.acceleration = acceleration;
                    agent.stoppingDistance = 0.2f;
                    SetAgentAutoRotate(true);
                    if (HasPatrolPath) SetDestinationSafe(CurrentPatrolPoint());
                    break;

                case State.Chase:
                    SetAgentStopped(false);
                    // Charge — noticeably faster than the patrol walk.
                    agent.speed = runSpeed;
                    agent.acceleration = acceleration;
                    agent.stoppingDistance = attackRange * 0.8f;
                    SetAgentAutoRotate(true);
                    crew.ReportEngaged(this);
                    break;

                case State.Circle:
                    SetAgentStopped(false);
                    agent.speed = circleSpeed;
                    agent.stoppingDistance = 0.1f;
                    // We face the player ourselves while strafing, so the agent must
                    // not also rotate us toward its movement direction (they fight).
                    SetAgentAutoRotate(false);
                    circleDirTimer = Random.Range(2f, 4f);
                    break;

                case State.Attack:
                    SetAgentStopped(true);
                    SetAgentAutoRotate(false);
                    attackPhase = AttackPhase.Windup;
                    // Pick one of the slash variants so a group doesn't swing in unison.
                    SetFloat(AttackVariantParam, Random.Range(0, attackVariantCount));
                    SetTrigger(AttackParam);
                    break;

                case State.Stagger:
                    SetAgentStopped(true);
                    SetAgentAutoRotate(false);
                    break;

                case State.Defend:
                    SetAgentStopped(true);
                    SetAgentAutoRotate(false);
                    crew.ReleaseAttackToken(this);
                    guardEverRaised = false;
                    guardActive = false;
                    defendPending = false;
                    defendReadyAt = Time.time + Mathf.Max(0.1f, defense.guardHoldSeconds) +
                        Mathf.Max(0f, defense.guardCooldown);
                    SetBool(GuardingParam, true);
                    SetTrigger(DefendParam);
                    break;

                case State.Return:
                    SetAgentStopped(false);
                    agent.speed = walkSpeed;
                    agent.acceleration = acceleration;
                    agent.stoppingDistance = 0.2f;
                    SetAgentAutoRotate(true);
                    // Patrollers rejoin their route at the nearest waypoint rather
                    // than trekking all the way back to where they spawned.
                    if (patrolRoute != null && patrolRoute.Count > 0)
                    {
                        patrolIndex = patrolRoute.GetClosestIndex(transform.position);
                        SetDestinationSafe(patrolRoute.GetPosition(patrolIndex));
                    }
                    else SetDestinationSafe(spawnPosition);
                    crew.ReportDisengaged(this);
                    break;

                case State.Dead:
                    SetAgentStopped(true);
                    agent.enabled = false;
                    crew.ReportDisengaged(this);
                    foreach (var col in GetComponentsInChildren<Collider>()) col.enabled = false;
                    // Hide the animated mesh renderer(s) immediately since the ragdoll replaces it
                    foreach (var renderer in GetComponentsInChildren<Renderer>())
                        renderer.enabled = false;
                    break;
            }
        }

        // ---- NavMeshAgent guards: calling these off-navmesh logs errors, so check first ----

        private void SetAgentStopped(bool stopped)
        {
            if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = stopped;
        }

        private void SetAgentAutoRotate(bool enabled)
        {
            if (agent != null) agent.updateRotation = enabled;
        }

        private void SetDestinationSafe(Vector3 destination)
        {
            if (agent != null && agent.enabled && agent.isOnNavMesh) agent.SetDestination(destination);
        }

        // ================================================================ states

        private void TickIdle()
        {
            if (TryDetectPlayer()) return;

            if (HasPatrolPath)
            {
                // Pausing at a waypoint — the animator sits at Speed 0, so whatever
                // clip is in the blend tree's Idle slot plays here.
                stateTimer += Time.deltaTime;
                if (stateTimer >= currentWaitTime)
                {
                    AdvancePatrolIndex();
                    EnterState(State.Patrol);
                }
                return;
            }

            // No route at all — this is a stationary guard. Sweep its gaze so it
            // isn't a statue and can still notice someone sneaking past.
            if (scanWhileGuarding)
            {
                stateTimer += Time.deltaTime;
                float t = Mathf.Sin(stateTimer * Mathf.PI * 2f / Mathf.Max(0.01f, scanPeriod));
                transform.rotation = spawnRotation * Quaternion.Euler(0f, t * scanAngle * 0.5f, 0f);
            }
        }

        private void TickPatrol()
        {
            if (TryDetectPlayer()) return;

            if (!agent.pathPending && agent.remainingDistance <= agent.stoppingDistance)
                EnterState(State.Idle);
        }

        // ---- patrol path helpers (a PatrolRoute wins over the loose points array) ----

        private bool HasPatrolPath =>
            (patrolRoute != null && patrolRoute.Count > 0) ||
            (patrolPoints != null && patrolPoints.Length > 0);

        private int PatrolPointCount =>
            patrolRoute != null && patrolRoute.Count > 0 ? patrolRoute.Count
            : (patrolPoints != null ? patrolPoints.Length : 0);

        private Vector3 CurrentPatrolPoint()
        {
            if (patrolRoute != null && patrolRoute.Count > 0)
                return patrolRoute.GetPosition(patrolIndex);

            if (patrolPoints != null && patrolPoints.Length > 0)
            {
                int i = Mathf.Clamp(patrolIndex, 0, patrolPoints.Length - 1);
                if (patrolPoints[i] != null) return patrolPoints[i].position;
            }
            return spawnPosition;
        }

        private void AdvancePatrolIndex()
        {
            if (patrolRoute != null && patrolRoute.Count > 0)
                patrolIndex = patrolRoute.GetNextIndex(patrolIndex, ref patrolDirection);
            else if (PatrolPointCount > 0)
                patrolIndex = (patrolIndex + 1) % PatrolPointCount;
        }

        private void TickChase()
        {
            if (!UpdatePlayerVisibility()) return;

            float dist = DistanceToPlayer();

            // Close enough to fight — either take an attack slot or circle and wait.
            if (dist <= circleRadius + 0.5f)
            {
                if (attackCooldownTimer <= 0f &&
                    dist <= attackRange &&
                    crew.RequestAttackToken(this))
                {
                    EnterState(State.Attack);
                    return;
                }

                if (dist <= circleRadius)
                {
                    EnterState(State.Circle);
                    return;
                }
            }

            // Keep running at the player's last known position (repath a few times a second).
            repathTimer -= Time.deltaTime;
            if (repathTimer <= 0f)
            {
                SetDestinationSafe(lastKnownPlayerPos);
                repathTimer = 0.2f;
            }
        }

        private void TickCircle()
        {
            if (!UpdatePlayerVisibility()) return;

            float dist = DistanceToPlayer();

            // Our turn to attack?
            if (attackCooldownTimer <= 0f &&
                crew.RequestAttackToken(this))
            {
                if (dist <= attackRange)
                {
                    tokenHoldTimer = 0f;
                    EnterState(State.Attack);
                }
                else
                {
                    // Token acquired but out of range — rush in for the strike.
                    agent.speed = runSpeed;
                    SetDestinationSafe(player.position);

                    // Don't hog the slot forever if we can't close the gap (player
                    // kiting, blocked path...) — hand it to a crewmate who can.
                    tokenHoldTimer += Time.deltaTime;
                    if (tokenHoldTimer >= maxTokenHoldTime)
                    {
                        tokenHoldTimer = 0f;
                        attackCooldownTimer = attackCooldown * 0.5f;
                        crew.ReleaseAttackToken(this);
                    }
                }
                FaceTowards(player.position);
                return;
            }
            tokenHoldTimer = 0f;

            // Player broke away — chase again.
            if (dist > circleRadius * 2f)
            {
                EnterState(State.Chase);
                return;
            }

            // Swap strafe direction now and then so it looks alive.
            circleDirTimer -= Time.deltaTime;
            if (circleDirTimer <= 0f)
            {
                circleDirection = -circleDirection;
                circleDirTimer = Random.Range(2f, 4f);
            }

            // Hold formation: move toward my personal slot on the ring around the
            // player, nudged sideways so the whole group slowly orbits.
            Vector3 slot = crew
                .GetSurroundPosition(this, player.position, circleRadius);
            Vector3 tangent = Vector3.Cross(Vector3.up, (transform.position - player.position).normalized);
            Vector3 target = slot + tangent * circleDirection * 1.5f;

            agent.speed = circleSpeed;
            SetDestinationSafe(target);
            FaceTowards(player.position);
        }

        private void TickAttack()
        {
            stateTimer += Time.deltaTime;
            if (player != null) FaceTowards(player.position);

            switch (attackPhase)
            {
                case AttackPhase.Windup:
                    // <<< PARRY WINDOW OPEN — player parry should call OnParried() now >>>
                    if (!useAnimationEvents && stateTimer >= attackWindupTime)
                    {
                        DoAttackImpact();
                    }
                    break;

                case AttackPhase.Impact:
                    attackPhase = AttackPhase.Recovery;
                    break;

                case AttackPhase.Recovery:
                    if (!useAnimationEvents && stateTimer >= attackWindupTime + attackRecoveryTime)
                    {
                        FinishAttack();
                    }
                    break;
            }
        }

        private void TickStagger()
        {
            stateTimer += Time.deltaTime;
            if (stateTimer >= (wasParried ? parryStaggerTime : hitStaggerTime))
            {
                wasParried = false;
                EnterState(player != null && !PlayerIsDead ? State.Chase : State.Return);
            }
        }

        private void TickReturn()
        {
            if (TryDetectPlayer()) return;

            if (!agent.pathPending && agent.remainingDistance <= agent.stoppingDistance)
            {
                transform.rotation = spawnRotation;
                EnterState(HasPatrolPath ? State.Patrol : State.Idle);
            }
        }

        // ================================================================ attack helpers

        private bool wasParried;

        /// <summary>
        /// Live check rather than a cached flag — so if the player respawns or is
        /// healed, the enemies notice and re-engage instead of ignoring them forever.
        /// </summary>
        private bool PlayerIsDead => playerHealth != null && playerHealth.IsDead;

        private void DoAttackImpact()
        {
            attackPhase = AttackPhase.Impact;

            if (player != null)
            {
                float dist = DistanceToPlayer();
                Vector3 toPlayer = (player.position - transform.position).normalized;
                bool inFront = Vector3.Angle(transform.forward, toPlayer) < 75f;

                if (dist <= attackRange * 1.25f && inFront && playerHealth != null)
                {
                    Vector3 approxHitPoint = player.position + Vector3.up * 1.2f; // roughly torso height
                    DamageInfo info = new DamageInfo(attackDamage, gameObject, approxHitPoint);

                    // Shove the player away from this enemy. PlayerCombat forwards this to
                    // PlayerMotor, and scales it down itself when the player is blocking.
                    Vector3 away = player.position - transform.position;
                    away.y = 0f;
                    if (away.sqrMagnitude < 0.0001f) away = transform.forward;
                    info.KnockbackDirection = away.normalized;
                    info.KnockbackDistance = Mathf.Max(0f, attackKnockbackDistance);
                    info.KnockbackSeconds = Mathf.Max(0.05f, attackKnockbackSeconds);

                    playerHealth.TakeDamage(info);
                }
            }
        }

        private void FinishAttack()
        {
            attackCooldownTimer = attackCooldown;
            crew.ReleaseAttackToken(this);
            attackPhase = AttackPhase.None;

            if (PlayerIsDead)
            {
                EnterState(State.Return);
                return;
            }
            EnterState(State.Circle);
        }

        /// <summary>
        /// Call from the player's parry system while <see cref="IsInParryWindow"/> is
        /// true. Cancels the attack and staggers this enemy, leaving it punishable.
        /// </summary>
        public void OnParried()
        {
            if (CurrentState != State.Attack || !IsInParryWindow) return;

            wasParried = true;
            SetTrigger(ParriedParam);
            attackCooldownTimer = attackCooldown;
            EnterState(State.Stagger);
        }

        // ---- Animation event hooks (add these events on the attack clip later) ----

        /// <summary>Animation event: the frame the weapon should connect.</summary>
        public void AnimEvent_AttackImpact()
        {
            if (CurrentState == State.Attack && attackPhase == AttackPhase.Windup)
                DoAttackImpact();
        }

        /// <summary>Animation event: the attack animation finished.</summary>
        public void AnimEvent_AttackEnd()
        {
            if (CurrentState == State.Attack)
                FinishAttack();
        }

        // ================================================================ perception

        private void FindPlayer()
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go != null)
            {
                player = go.transform;
                playerHealth = go.GetComponent<Health>();
            }
        }

        private float DistanceToPlayer()
        {
            Vector3 a = transform.position; a.y = 0f;
            Vector3 b = player.position;    b.y = 0f;
            return Vector3.Distance(a, b);
        }

        private bool CanSeePlayer()
        {
            if (player == null || PlayerIsDead) return false;

            float dist = Vector3.Distance(transform.position, player.position);
            if (dist > viewRadius) return false;

            // Very close = noticed regardless of facing (footsteps, presence).
            if (dist > instantDetectRadius)
            {
                Vector3 dirToPlayer = (player.position - transform.position).normalized;
                if (Vector3.Angle(transform.forward, dirToPlayer) > viewAngle * 0.5f)
                    return false;
            }

            // Line of sight — blocked by obstacles?
            Vector3 eye = transform.position + Vector3.up * 1.6f;
            Vector3 targetPoint = player.position + Vector3.up * 1.2f;
            if (Physics.Linecast(eye, targetPoint, out RaycastHit hit, obstacleMask,
                                 QueryTriggerInteraction.Ignore))
            {
                if (hit.transform != player && !hit.transform.IsChildOf(player))
                    return false;
            }
            return true;
        }

        /// <summary>Used by passive states — start the fight if the player is spotted.</summary>
        private bool TryDetectPlayer()
        {
            if (!CanSeePlayer()) return false;

            lastKnownPlayerPos = player.position;
            lastSeenTimer = 0f;

            // Tell the crew — nearby pirates join the attack together.
            crew.AlertNearbyEnemies(this, player.position);

            EnterState(State.Chase);
            return true;
        }

        /// <summary>
        /// Used by engaged states. Tracks the player while visible, follows the last
        /// known position for a while when not, gives up after loseSightTime.
        /// Returns false if the state changed (gave up / player died).
        /// </summary>
        private bool UpdatePlayerVisibility()
        {
            if (player == null || PlayerIsDead)
            {
                EnterState(State.Return);
                return false;
            }

            if (CanSeePlayer())
            {
                lastSeenTimer = 0f;
                lastKnownPlayerPos = player.position;
            }
            else
            {
                lastSeenTimer += Time.deltaTime;
                if (lastSeenTimer >= loseSightTime)
                {
                    EnterState(State.Return);
                    return false;
                }
            }
            return true;
        }

        /// <summary>Called by the coordinator when a crewmate spots the player.</summary>
        public void OnGroupAlert(Vector3 playerPosition)
        {
            if (CurrentState == State.Idle || CurrentState == State.Patrol || CurrentState == State.Return)
            {
                lastKnownPlayerPos = playerPosition;
                lastSeenTimer = 0f;
                EnterState(State.Chase);
            }
        }

        // ================================================================ defense

        private float ReactionDelay()
        {
            float a = Mathf.Min(defense.reactionSeconds.x, defense.reactionSeconds.y);
            float b = Mathf.Max(defense.reactionSeconds.x, defense.reactionSeconds.y);
            return Random.Range(Mathf.Max(0.01f, a), Mathf.Max(0.02f, b));
        }

        /// <summary>Spots a newly started player attack and books a guard decision.</summary>
        private void TickDefenseIntent()
        {
            if (!defense.enabled || player == null) return;

            if (combatOwner != player)
            {
                combatOwner = player;
                playerCombat = player.GetComponentInParent<PlayerCombat>();
                if (playerCombat == null) playerCombat = player.GetComponentInChildren<PlayerCombat>();
                observedAttackSerial = 0;
            }

            if (playerCombat == null || !playerCombat.Ready)
            {
                defendPending = false;
                return;
            }

            if (playerCombat.IsAttackAnimationVisible &&
                playerCombat.AttackSerial != observedAttackSerial)
            {
                observedAttackSerial = playerCombat.AttackSerial;
                TryBookGuard();
            }

            if (!defendPending) return;

            if (CurrentState != State.Chase && CurrentState != State.Circle)
            {
                defendPending = false;
                return;
            }

            if (Time.time < defendAt) return;

            // One roll per observed attack, never a new chance every frame.
            defendPending = false;
            if (playerCombat.AttackSerial != observedAttackSerial ||
                !playerCombat.IsAttackAnimationVisible ||
                Time.time > defendExpires || PlayerIsDead ||
                DistanceToPlayer() > defense.noticeDistance)
                return;

            if (Random.value > Mathf.Clamp01(defense.guardChance)) return;
            EnterState(State.Defend);
        }

        private void TryBookGuard()
        {
            if (CurrentState != State.Chase && CurrentState != State.Circle) return;
            if (Time.time < defendReadyAt || PlayerIsDead) return;
            if (DistanceToPlayer() > defense.noticeDistance || !CanSeePlayer()) return;

            Vector3 towardPlayer = player.position - transform.position;
            towardPlayer.y = 0f;
            if (towardPlayer.sqrMagnitude < 0.001f) return;
            if (Vector3.Angle(transform.forward, towardPlayer) > defense.sightHalfAngle) return;
            if (Vector3.Angle(playerCombat.transform.forward, -towardPlayer) >
                defense.playerAttackHalfAngle) return;

            defendPending = true;
            defendAt = Time.time + ReactionDelay();
            defendExpires = Time.time + 0.8f;
        }

        private void TickDefend()
        {
            stateTimer += Time.deltaTime;

            if (player != null && !PlayerIsDead) FaceTowards(player.position);

            // Clip-driven: AE_GuardOn / AE_GuardOff on the Defend clip own the window.
            if (!guardEverRaised && stateTimer >= Mathf.Max(0.1f, defense.guardRaiseWatchdog))
            {
                Debug.LogWarning("Enemy guard never raised: add an AE_GuardOn event to the Defend clip.", this);
                EnterState(State.Circle);
                return;
            }

            if (player == null || PlayerIsDead)
            {
                EnterState(State.Return);
                return;
            }

            // guardHoldSeconds owns the whole defensive beat, clip length or not.
            if (stateTimer >= Mathf.Max(0.1f, defense.guardHoldSeconds))
                EnterState(State.Circle);
        }

        /// <summary>Animation event on the Defend clip: the guard is up and can absorb hits.</summary>
        public void AE_GuardOn(AnimationEvent e)
        {
            if (!AcceptDefendEvent(e)) return;
            guardActive = true;
            guardEverRaised = true;
        }

        /// <summary>Animation event on the Defend clip: the guard is down again.</summary>
        public void AE_GuardOff(AnimationEvent e)
        {
            if (!AcceptDefendEvent(e)) return;
            guardActive = false;
        }

        // Only the Defend state may open or close the guard; a blended-out clip must not.
        private bool AcceptDefendEvent(AnimationEvent e)
        {
            return isActiveAndEnabled && CurrentState == State.Defend && e != null &&
                e.isFiredByAnimator && e.animatorStateInfo.fullPathHash == DefendStateHash;
        }

        // Health resolves this before HP changes. Never change the FSM in here.
        public bool FilterIncoming(ref DamageInfo info)
        {
            if (!defense.enabled || CurrentState != State.Defend || !guardActive) return true;
            if (info.WasBlocked) return true;

            Vector3 source;
            if (!TryDamageSource(info, out source)) return true;

            Vector3 toward = source - transform.position;
            toward.y = 0f;
            if (toward.sqrMagnitude < 0.001f) return true;
            if (Vector3.Angle(transform.forward, toward) > defense.blockHalfAngle) return true;

            float strength = info.Reaction == HitReactionType.Heavy
                ? Mathf.Max(1f, defense.heavyMultiplier) : 1f;

            QueuePush(-toward.normalized,
                defense.guardPushDistance * strength, defense.guardPushSeconds);
            SetTrigger(DefendParam); // Replays the guard clip as the impact reaction.

            info.WasBlocked = true;
            info.Amount *= Mathf.Clamp01(defense.chipFraction);
            return info.Amount > 0f;
        }

        private static bool TryDamageSource(DamageInfo info, out Vector3 source)
        {
            if (info.HasImpactOrigin) { source = info.ImpactOrigin; return true; }
            if (info.Attacker != null) { source = info.Attacker.transform.position; return true; }
            source = Vector3.zero;
            return false;
        }

        private void ApplyHitKnockback(DamageInfo info)
        {
            if (!defense.enabled || defense.hitKnockbackDistance <= 0f) return;

            Vector3 source;
            if (!TryDamageSource(info, out source)) source = transform.position + transform.forward;
            Vector3 direction = transform.position - source;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.001f) direction = -transform.forward;

            float strength = info.Reaction == HitReactionType.Heavy
                ? Mathf.Max(1f, defense.heavyMultiplier) : 1f;

            QueuePush(direction.normalized,
                defense.hitKnockbackDistance * strength, defense.hitKnockbackSeconds);
        }

        private bool HasPush => pushElapsed < pushDuration;

        /// <summary>One shared shove for guard absorption and hit knockback.</summary>
        private void QueuePush(Vector3 direction, float distance, float seconds)
        {
            direction.y = 0f;
            if (distance <= 0f || direction.sqrMagnitude < 0.0001f) return;
            pushDirection = direction.normalized;
            pushDistance = distance;
            pushDuration = Mathf.Max(0.05f, seconds);
            pushElapsed = 0f;
        }

        private void TickPush()
        {
            if (!HasPush) return;
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
            {
                pushElapsed = pushDuration;
                return;
            }

            float before = pushElapsed / pushDuration;
            pushElapsed = Mathf.Min(pushDuration, pushElapsed + Time.deltaTime);
            float after = pushElapsed / pushDuration;
            float progress = (1f - before) * (1f - before) - (1f - after) * (1f - after);
            if (progress <= 0f) return;

            Vector3 start = transform.position;
            Vector3 target = start + pushDirection * (pushDistance * progress);
            if (NavMesh.Raycast(start, target, out NavMeshHit edge, agent.areaMask)) target = edge.position;
            Vector3 step = target - start;
            step.y = 0f;
            if (step.sqrMagnitude > 0.0000001f) agent.Move(step);
        }

        // ================================================================ damage / death

        private void HandleDamaged(DamageInfo info)
        {
            if (CurrentState == State.Dead) return;

            if (info.WasBlocked)
            {
                // The guard ate it: no hurt reaction, no stagger, guard stays up.
                if (player != null) { lastKnownPlayerPos = player.position; lastSeenTimer = 0f; }
                return;
            }

            SetTrigger(HitParam);

            // Getting hit reveals the attacker even from behind.
            if (player != null)
            {
                lastKnownPlayerPos = player.position;
                lastSeenTimer = 0f;
            }

            if (CurrentState == State.Idle || CurrentState == State.Patrol || CurrentState == State.Return)
            {
                crew.ReportEngaged(this);
                crew.AlertNearbyEnemies(this,
                    player != null ? player.position : transform.position);
            }

            // Light hit-stun (interrupts attacks that are still in windup).
            if (CurrentState != State.Attack || IsInParryWindow)
                EnterState(State.Stagger);

            ApplyHitKnockback(info);
        }

        private void HandleDeath()
        {
            loot?.DropLoot();
            EnterState(State.Dead);

            if (ragdollPrefab != null)
            {
                GameObject ragdollInstance = Instantiate(ragdollPrefab, transform.position, transform.rotation);
                // Optional: match the ragdoll bones' current pose to the animated corpse's last pose,
                // otherwise it'll snap to whatever pose the ragdoll prefab was saved in (usually T-pose or idle).

                MatchRagdollPose(ragdollInstance);

                // Keep the body around for a few seconds, then clean up.
                Destroy(gameObject);
                Destroy(ragdollInstance, 6f);
            }
        }

        void MatchRagdollPose(GameObject ragdollInstance)
        {
            Transform[] animatedBones = GetComponentsInChildren<Transform>();
            Transform[] ragdollBones = ragdollInstance.GetComponentsInChildren<Transform>();

            foreach (Transform ragdollBone in ragdollBones)
            {
                foreach (Transform animatedBone in animatedBones)
                {
                    if (animatedBone.name == ragdollBone.name)
                    {
                        ragdollBone.position = animatedBone.position;
                        ragdollBone.rotation = animatedBone.rotation;
                        break;
                    }
                }
            }
        }

        // ================================================================ misc helpers

        private void FaceTowards(Vector3 worldPos)
        {
            Vector3 dir = worldPos - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) return;
            Quaternion look = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.Slerp(transform.rotation, look, 10f * Time.deltaTime);
        }

        // ---- animator (all calls safe when no Animator/controller/parameter exists) ----

        /// <summary>
        /// Builds the set of parameters the controller actually has, so a missing one
        /// is a no-op instead of a warning every frame.
        ///
        /// Called lazily rather than once in Awake: an Animator often has not
        /// initialised that early and returns an EMPTY parameter array, which left the
        /// cache permanently empty and silently stopped Speed / Attack / Hit from ever
        /// being written. Retrying until it reports parameters fixes that.
        /// </summary>
        private void CacheAnimatorParams()
        {
            animatorParams = new System.Collections.Generic.HashSet<int>();
            if (animator == null || animator.runtimeAnimatorController == null) return;
            foreach (var p in animator.parameters) animatorParams.Add(p.nameHash);
        }

        private bool HasParam(int hash)
        {
            if (animator == null || animator.runtimeAnimatorController == null) return false;
            if (animatorParams == null || animatorParams.Count == 0) CacheAnimatorParams();
            return animatorParams.Contains(hash);
        }

        private void SetTrigger(int hash)
        {
            if (HasParam(hash)) animator.SetTrigger(hash);
        }

        private void SetFloat(int hash, float value)
        {
            if (HasParam(hash)) animator.SetFloat(hash, value);
        }

        private void SetBool(int hash, bool value)
        {
            if (HasParam(hash)) animator.SetBool(hash, value);
        }

        private void UpdateAnimator()
        {
            if (!HasParam(SpeedParam)) return;

            float v = agent.enabled ? agent.velocity.magnitude : 0f;

            // Map actual speed onto the blend tree's thresholds:
            //   0        -> 0.0  (Idle clip, pure)
            //   walkSpeed-> 0.5  (Walk clip, pure)
            //   runSpeed -> 1.0  (Run clip, pure)
            // A plain velocity/runSpeed would land patrol walking at ~0.33 and blend
            // a third of the idle pose into the walk, which looks like wading.
            float t;
            if (v <= walkSpeed)
                t = Mathf.Lerp(0f, 0.5f, walkSpeed <= 0.01f ? 0f : v / walkSpeed);
            else
                t = Mathf.Lerp(0.5f, 1f, Mathf.Clamp01((v - walkSpeed) / Mathf.Max(0.01f, runSpeed - walkSpeed)));

            animator.SetFloat(SpeedParam, t, 0.1f, Time.deltaTime);
        }

        // ================================================================ editor gizmos

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(transform.position, viewRadius);
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(transform.position, attackRange);
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, circleRadius);

            Vector3 left = Quaternion.Euler(0f, -viewAngle * 0.5f, 0f) * transform.forward;
            Vector3 right = Quaternion.Euler(0f, viewAngle * 0.5f, 0f) * transform.forward;
            Gizmos.color = Color.yellow;
            Gizmos.DrawRay(transform.position, left * viewRadius);
            Gizmos.DrawRay(transform.position, right * viewRadius);
        }
    }
}
