using System;
using System.Collections.Generic;
using PirateGame.Quests;
using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// The brain of a ship. Sits on the ship's root object and owns movement, steering, the
    /// anchor/docked rules, boost, collisions, combat state, damage routing and sinking.
    ///
    /// Sea of Thieves style crewing: nothing here reads the keyboard. The player walks to a
    /// station on deck — <see cref="ShipHelm"/> (steer + boost), <see cref="ShipSailRope"/>
    /// (sail height = speed), <see cref="ShipAnchor"/>, <see cref="ShipCannon"/> — and the
    /// station calls into this component. AI ships (<see cref="EnemyShipAI"/>) use the same API.
    ///
    /// Swapping the model: every part is a reference in the "Ship parts" section, so put the
    /// station components on the new model's wheel/ropes/anchor/cannons and drag them in (or
    /// right-click the component > Find Ship Parts In Children).
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-20)]
    public class ShipController : MonoBehaviour
    {
        public static readonly List<ShipController> All = new List<ShipController>();
        public static event Action<ShipController> AnyShipDestroyed;

        /// <summary>The ship the local player is standing on (null when ashore / in the water).</summary>
        public static ShipController PlayerAboard { get; private set; }

        [Header("Identity")]
        [SerializeField] private string shipName = "Placeholder Sloop";
        [Tooltip("The player's own ship: drives the HUD and rescues the player if they fall overboard.")]
        [SerializeField] private bool isPlayerShip = true;
        [Tooltip("Ships on different teams are enemies (player = 0).")]
        [SerializeField] private int team = 0;
        [Tooltip("Let the player use this ship's wheel, ropes, anchor and cannons. Off for AI ships.")]
        [SerializeField] private bool allowPlayerStations = true;

        [Header("Ship parts (drag in, or right-click > Find Ship Parts In Children)")]
        [SerializeField] private ShipHealth health;
        [SerializeField] private ShipHelm helm;
        [SerializeField] private List<ShipSailRope> sailRopes = new List<ShipSailRope>();
        [SerializeField] private List<ShipSail> sails = new List<ShipSail>();
        [SerializeField] private ShipAnchor anchor;
        [SerializeField] private List<ShipCannon> cannons = new List<ShipCannon>();
        [SerializeField] private List<ShipLadder> ladders = new List<ShipLadder>();
        [SerializeField] private ShipCameraRig cameraRig;
        [SerializeField] private ShipEffects effects;
        [Tooltip("Where the player is put back on deck (fell overboard).")]
        [SerializeField] private Transform boardingPoint;

        [Header("Volumes (local space, drawn as gizmos when selected)")]
        [Tooltip("Box swept forward each frame to detect land and other ships.")]
        [SerializeField] private Vector3 hullCenter = new Vector3(0f, 0.6f, 0.6f);
        [SerializeField] private Vector3 hullSize = new Vector3(5.6f, 4f, 20.5f);
        [Tooltip("Anyone standing inside this box rides along with the ship.")]
        [SerializeField] private Vector3 deckCenter = new Vector3(0f, 4f, 0.5f);
        [SerializeField] private Vector3 deckSize = new Vector3(6.2f, 4.6f, 21f);

        [Header("Speed (spec §3) — sail height sets the target speed")]
        [SerializeField] private float maxSpeed = 12f;
        [SerializeField] private float acceleration = 2f;
        [Tooltip("How fast the ship slows down with the sails raised (no input).")]
        [SerializeField] private float coastDeceleration = 0.8f;
        [Tooltip("Sail lowered/raised per second while a rope is worked.")]
        [SerializeField] private float sailChangeRate = 0.5f;
        [SerializeField] private float anchorDeceleration = 6f;
        [Tooltip("Hold S at the wheel with the sails raised and the ship stopped to back up.")]
        [SerializeField] private bool allowReverse = true;
        [SerializeField] private float reverseSpeed = 4f;
        [SerializeField] private float reverseAcceleration = 1f;

        [Header("Steering (spec §3)")]
        [SerializeField] private float rudderSpeed = 1.2f;
        [Tooltip("Off = Sea of Thieves style: the wheel stays where you leave it.")]
        [SerializeField] private bool rudderReturnsToCenter = false;
        [Tooltip("Turn rate (deg/s) at low speed — ships turn faster when slow.")]
        [SerializeField] private float turnRateSlow = 30f;
        [Tooltip("Turn rate (deg/s) at max speed.")]
        [SerializeField] private float turnRateFast = 12f;
        [Tooltip("Steering authority when stopped (0 = the ship can't turn on the spot; it has to be moving).")]
        [SerializeField, Range(0f, 1f)] private float steerWhenStopped = 0f;
        [Tooltip("Speed (m/s) at which the rudder has full effect. Below it, turning fades out towards Steer When Stopped.")]
        [SerializeField] private float fullSteerSpeed = 2f;

        [Header("Boost / dodge (spec §7) — Space at the wheel")]
        [SerializeField] private float boostSpeed = 6f;
        [SerializeField] private float boostDuration = 1f;
        [SerializeField] private float boostCooldown = 4f;
        [Tooltip("Quick turn to the side (towards the wheel input / rudder).")]
        [SerializeField] private float dodgeTurnAngle = 30f;
        [SerializeField] private float dodgeTurnTime = 0.4f;

        [Header("Collisions (spec §7)")]
        [SerializeField] private LayerMask collisionMask = ~0;
        [Tooltip("Closing speed (m/s) above which a ship-on-ship bump does damage.")]
        [SerializeField] private float ramSpeed = 4f;
        [SerializeField] private float shipCollisionDamage = 15f;
        [SerializeField] private float landCollisionDamage = 25f;
        [Tooltip("Hitting land slower than this just stops the ship without damage.")]
        [SerializeField] private float minLandImpactSpeed = 1.5f;
        [SerializeField] private float collisionSlowTime = 1f;
        [SerializeField, Range(0f, 1f)] private float collisionSlowFactor = 0.35f;
        [SerializeField] private float collisionCooldown = 1.5f;

        [Header("Combat rules (spec §2, §6, §8)")]
        [Tooltip("Enemy ship closer than this = In Combat (also the cannon range).")]
        [SerializeField] private float combatRange = 150f;
        [Tooltip("Spec §8: cannons only fire with an enemy ship within combat range.")]
        [SerializeField] private bool requireCombatToFire = true;
        [Tooltip("Let the cannons fire while the anchor is down.")]
        [SerializeField] private bool canFireWhileDocked = true;
        [Tooltip("Spec §2: a docked (anchored + stopped) ship can't take damage.")]
        [SerializeField] private bool invulnerableWhileDocked = true;

        [Header("Water & motion feel")]
        [Tooltip("On = the ship's height when the scene starts is the water level.")]
        [SerializeField] private bool waterLevelFromStartHeight = true;
        [SerializeField] private float waterLevel = 0f;
        [SerializeField] private float bobAmplitude = 0.12f;
        [SerializeField] private float bobFrequency = 0.3f;
        [SerializeField] private float pitchAmplitude = 1.0f;
        [SerializeField] private float rollAmplitude = 2.0f;
        [Tooltip("Degrees the hull heels over in a hard turn at full speed.")]
        [SerializeField] private float turnLean = 4f;

        [Header("Sinking (spec §9)")]
        [SerializeField] private float sinkDuration = 10f;
        [SerializeField] private float sinkDepth = 14f;
        [SerializeField] private float sinkTilt = 25f;
        [SerializeField] private bool disableAfterSinking = true;

        [Header("Player safety")]
        [Tooltip("There's no swimming yet: a player who falls in near the ship is put back on deck.")]
        [SerializeField] private bool rescuePlayerOverboard = true;
        [SerializeField] private float overboardDepth = 2.5f;

        // ------------------------------------------------------------------ events / state
        public event Action<ShipState, ShipState> StateChanged;
        public event Action<ShipHitInfo> Hit;
        public event Action Boosted;

        public string ShipName => shipName;
        public bool IsPlayerShip => isPlayerShip;
        public int Team => team;
        public bool AllowPlayerStations => allowPlayerStations;
        public ShipState State { get; private set; } = ShipState.Sailing;
        public bool IsDestroyed => State == ShipState.Destroyed;
        /// <summary>Signed forward speed in m/s (negative = reversing), boost included.</summary>
        public float Speed { get; private set; }
        public float MaxSpeed => maxSpeed;
        /// <summary>0 = sails raised (stopped), 1 = fully lowered (full speed).</summary>
        public float SailLevel { get; private set; }
        public float SailChangeRate => sailChangeRate;
        /// <summary>-1 hard to port (left) … +1 hard to starboard (right).</summary>
        public float Rudder { get; private set; }
        public bool AnchorEngaged => anchor != null && anchor.Engaged;
        public bool IsBoosting => boostTimer > 0f;
        public float BoostCooldownRemaining => Mathf.Max(0f, nextBoostTime - Time.time);
        public float BoostCooldown => boostCooldown;
        public bool BoostReady => !IsDestroyed && !AnchorEngaged && Time.time >= nextBoostTime;
        public Vector3 Forward => Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        public Vector3 Velocity => Forward * Speed;
        public float Yaw => yaw;
        public float WaterLevel => waterLevel;
        public float CombatRange => combatRange;
        public bool RequireCombatToFire => requireCombatToFire;
        /// <summary>Closest enemy ship within combat range (null if none).</summary>
        public ShipController CurrentTarget { get; private set; }
        public bool IsPlayerAboard => PlayerAboard == this;

        public ShipHealth Health => health;
        public ShipHelm Helm => helm;
        public ShipAnchor Anchor => anchor;
        public IReadOnlyList<ShipCannon> Cannons => cannons;
        public IReadOnlyList<ShipSail> Sails => sails;
        public IReadOnlyList<ShipSailRope> SailRopes => sailRopes;
        public IReadOnlyList<ShipLadder> Ladders => ladders;
        public ShipCameraRig CameraRig => cameraRig;
        public ShipEffects Effects => effects;
        public Transform BoardingPoint => boardingPoint != null ? boardingPoint : transform;
        public Vector3 HullCenter => hullCenter;
        public Vector3 HullSize => hullSize;

        private Rigidbody body;
        private Vector3 planar;
        private float yaw;
        private float yawRate;
        private float baseSpeed;
        private float boostTimer;
        private float nextBoostTime;
        private float dodgeRemaining;
        private float dodgeRate;
        private float slowTimer;
        private float nextCollisionTime;
        private bool reverseHeld;
        private bool steeredThisFrame;
        private float phase;
        private float lean;
        private float sinkT;
        private Vector3 sinkStartPos;
        private Quaternion sinkStartRot;
        private Transform playerOriginalParent;
        private float lastAboardTime = -999f;
        private readonly RaycastHit[] sweepHits = new RaycastHit[24];
        private static int lastSyncFrame = -1;

        // ------------------------------------------------------------------ lifecycle
        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            if (body == null) body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.None;

            FindMissingParts();
            planar = transform.position;
            yaw = transform.eulerAngles.y;
            if (waterLevelFromStartHeight) waterLevel = transform.position.y;
            phase = UnityEngine.Random.value * 10f;
            if (health != null) health.Died += OnHealthDepleted;
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }

        private void OnDisable()
        {
            All.Remove(this);
            if (PlayerAboard == this) ReleasePlayer();
        }

        private void OnDestroy()
        {
            if (health != null) health.Died -= OnHealthDepleted;
        }

        private void Start()
        {
            if (isPlayerShip)
            {
                // Stations are Interactables; make sure the player has the component that uses them.
                GameObject p = QuestPlayer.GameObject;
                if (p != null && p.GetComponent<InteractionController>() == null) p.AddComponent<InteractionController>();
                ShipHUD.Ensure();
                ShipAudio.Ensure();
            }
            UpdateState();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (State == ShipState.Destroyed)
            {
                UpdateSinking(dt);
                return;
            }

            UpdatePassenger();
            UpdateSpeed(dt);
            UpdateHeading(dt);
            Move(dt);
            UpdateState();
            ApplyPose(dt);

            // One-frame inputs from stations are consumed; stations set them again next frame.
            steeredThisFrame = false;
            reverseHeld = false;

            if (isPlayerShip) CheckOverboard();
        }

        private void LateUpdate()
        {
            // The player's CharacterController moves in FixedUpdate. Push the ship's new pose
            // (and the parented player) into physics once per frame so it collides with the
            // deck where it actually is now.
            if (lastSyncFrame == Time.frameCount) return;
            lastSyncFrame = Time.frameCount;
            Physics.SyncTransforms();
        }

        // ------------------------------------------------------------------ input API (stations / AI)

        /// <summary>Turn the wheel. input -1..1, called every frame the key is held.</summary>
        public void Steer(float input, float dt)
        {
            if (IsDestroyed || Mathf.Abs(input) < 0.01f) return;
            Rudder = Mathf.Clamp(Rudder + input * rudderSpeed * dt, -1f, 1f);
            steeredThisFrame = true;
        }

        /// <summary>Set the rudder directly (AI).</summary>
        public void SetRudder(float value)
        {
            Rudder = Mathf.Clamp(value, -1f, 1f);
            steeredThisFrame = true;
        }

        public void SetSail(float level) { if (!IsDestroyed) SailLevel = Mathf.Clamp01(level); }
        public void AdjustSail(float delta) => SetSail(SailLevel + delta);

        /// <summary>Hold to reverse (only with the sails raised and the ship stopped).</summary>
        public void HoldReverse() => reverseHeld = true;

        /// <summary>Spec §7 dodge: quick turn to the side + 1 s speed boost, 4 s cooldown.</summary>
        public bool TryBoost(float direction)
        {
            if (!BoostReady) return false;
            boostTimer = boostDuration;
            nextBoostTime = Time.time + boostCooldown;
            float dir = Mathf.Abs(direction) > 0.1f ? Mathf.Sign(direction)
                      : Mathf.Abs(Rudder) > 0.1f ? Mathf.Sign(Rudder) : 0f;
            dodgeRemaining = dir * dodgeTurnAngle;
            dodgeRate = dodgeTurnAngle / Mathf.Max(0.05f, dodgeTurnTime);
            Boosted?.Invoke();
            ShipAudio.Play(ShipSound.Boost, transform.position);
            if (effects != null) effects.PlayBoost();
            return true;
        }

        /// <summary>Why the cannons can't fire right now (null = they can).</summary>
        public string CannonBlockReason()
        {
            if (IsDestroyed) return "The ship is sinking!";
            if (!canFireWhileDocked && State == ShipState.Docked) return "Can't fire while docked — raise the anchor";
            // CurrentTarget, not the state: an anchored ship reads "Docked" even with an enemy in range.
            if (requireCombatToFire && CurrentTarget == null) return "No enemy ship in range";
            return null;
        }

        public bool CanFireCannons => CannonBlockReason() == null;

        public bool IsHostileTo(ShipController other) => other != null && other != this && other.team != team;

        /// <summary>Move the ship instantly (spawning, respawning).</summary>
        public void Teleport(Vector3 position, float newYaw)
        {
            planar = position;
            yaw = newYaw;
            transform.SetPositionAndRotation(new Vector3(position.x, waterLevel, position.z), Quaternion.Euler(0f, yaw, 0f));
            // Passengers' CharacterControllers must see the jump right away, or their next
            // Move() starts from the old spot and they drop into the sea.
            Physics.SyncTransforms();
        }

        /// <summary>Stop dead (used by the anchor and by scripts).</summary>
        public void StopImmediately()
        {
            baseSpeed = 0f;
            Speed = 0f;
            boostTimer = 0f;
        }

        // ------------------------------------------------------------------ damage

        public bool AcceptsDamage =>
            State != ShipState.Destroyed && !(invulnerableWhileDocked && State == ShipState.Docked);

        /// <summary>Every source of ship damage goes through here (cannonballs, rams, rocks, swords).</summary>
        public void ApplyDamage(float amount, Vector3 point, GameObject attacker, ShipDamageKind kind)
        {
            if (!AcceptsDamage || health == null || amount <= 0f) return;
            health.ApplyDamage(amount);

            var info = new ShipHitInfo
            {
                Ship = this, Amount = amount, Point = point, Side = GetSide(point), Kind = kind, Attacker = attacker,
            };
            Hit?.Invoke(info);
            if (effects != null) effects.OnHit(info);
            if (IsPlayerAboard && cameraRig != null) cameraRig.Shake(kind == ShipDamageKind.Cannonball ? 1f : 1.4f);
            if (UnityEngine.Random.value < 0.6f) ShipAudio.Play(ShipSound.HullCreak, point, 0.7f);
        }

        /// <summary>Which side of the hull a world point is on.</summary>
        public ShipSide GetSide(Vector3 worldPoint)
        {
            Vector3 l = Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f)) * (worldPoint - transform.position);
            float nx = l.x / Mathf.Max(0.1f, hullSize.x * 0.5f);
            float nz = (l.z - hullCenter.z) / Mathf.Max(0.1f, hullSize.z * 0.5f);
            if (Mathf.Abs(nx) >= Mathf.Abs(nz)) return nx < 0f ? ShipSide.Left : ShipSide.Right;
            return nz > 0f ? ShipSide.Front : ShipSide.Back;
        }

        private void OnHealthDepleted() => BeginSinking();

        // ------------------------------------------------------------------ movement

        private void UpdateSpeed(float dt)
        {
            float target, rate;
            if (AnchorEngaged)
            {
                target = 0f;
                rate = anchorDeceleration;
            }
            else
            {
                target = SailLevel * maxSpeed;
                if (allowReverse && reverseHeld && SailLevel <= 0.01f && baseSpeed <= 0.3f) target = -reverseSpeed;
                if (target < 0f) rate = baseSpeed > target ? reverseAcceleration : coastDeceleration;
                else rate = baseSpeed < target ? acceleration : coastDeceleration;
            }
            baseSpeed = Mathf.MoveTowards(baseSpeed, target, rate * dt);

            if (boostTimer > 0f) boostTimer -= dt;
            if (slowTimer > 0f) slowTimer -= dt;

            // Full boost for the first half, fading out over the second half.
            float boost = boostTimer > 0f ? boostSpeed * Mathf.Clamp01(boostTimer / boostDuration * 2f) : 0f;
            float s = baseSpeed + boost;
            if (slowTimer > 0f) s *= collisionSlowFactor;
            Speed = s;
        }

        private void UpdateHeading(float dt)
        {
            if (rudderReturnsToCenter && !steeredThisFrame) Rudder = Mathf.MoveTowards(Rudder, 0f, rudderSpeed * dt);

            float abs = Mathf.Abs(Speed);
            float rate = Mathf.Lerp(turnRateSlow, turnRateFast, abs / Mathf.Max(0.1f, maxSpeed));
            float authority = Mathf.Lerp(steerWhenStopped, 1f, Mathf.Clamp01(abs / Mathf.Max(0.01f, fullSteerSpeed)));
            if (AnchorEngaged && abs < 0.5f) authority = 0f;
            float dir = Speed < -0.1f ? -1f : 1f;
            float dyaw = Rudder * rate * authority * dir * dt;

            if (Mathf.Abs(dodgeRemaining) > 0.001f)
            {
                float step = Mathf.Sign(dodgeRemaining) * Mathf.Min(Mathf.Abs(dodgeRemaining), dodgeRate * dt);
                dodgeRemaining -= step;
                dyaw += step;
            }

            float newYaw = Mathf.Repeat(yaw + dyaw, 360f);
            if (Mathf.Abs(dyaw) > 1e-4f && HullBlockedAt(newYaw) && !HullBlockedAt(yaw))
            {
                // Turning would swing the hull into a rock / pier / ship — hold the heading.
                dodgeRemaining = 0f;
                dyaw = 0f;
            }
            else yaw = newYaw;
            yawRate = dyaw / dt;
        }

        private void Move(float dt)
        {
            Vector3 delta = Forward * (Speed * dt);
            float dist = delta.magnitude;
            if (dist < 1e-5f) return;
            Vector3 dir = delta / dist;

            if (SweepHull(dir, dist, out RaycastHit hit))
            {
                planar += dir * Mathf.Max(0f, hit.distance - 0.05f);
                OnHullCollision(hit);
            }
            else
            {
                planar += delta;
            }
        }

        private bool SweepHull(Vector3 dir, float dist, out RaycastHit best)
        {
            best = default;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 center = new Vector3(planar.x, waterLevel, planar.z) + rot * hullCenter;
            int n = Physics.BoxCastNonAlloc(center, hullSize * 0.5f, dir, sweepHits, rot, dist + 0.05f,
                                            collisionMask, QueryTriggerInteraction.Ignore);
            float bestD = float.MaxValue;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = sweepHits[i];
                if (h.collider == null) continue;
                if (h.distance <= 0f && h.point == Vector3.zero) continue; // started overlapping — ignore
                if (h.collider.transform.IsChildOf(transform)) continue;   // our own hull / passengers
                if (h.collider is CharacterController) continue;
                if (h.distance < bestD) { bestD = h.distance; best = h; found = true; }
            }
            return found;
        }

        private readonly Collider[] overlapHits = new Collider[24];

        private bool HullBlockedAt(float atYaw)
        {
            Quaternion rot = Quaternion.Euler(0f, atYaw, 0f);
            Vector3 center = new Vector3(planar.x, waterLevel, planar.z) + rot * hullCenter;
            int n = Physics.OverlapBoxNonAlloc(center, hullSize * 0.49f, overlapHits, rot, collisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = overlapHits[i];
                if (c == null || c is CharacterController || c.transform.IsChildOf(transform)) continue;
                return true;
            }
            return false;
        }

        private void OnHullCollision(RaycastHit hit)
        {
            ShipController other = hit.collider.GetComponentInParent<ShipController>();
            if (other != null && other != this)
            {
                Vector3 toOther = other.transform.position - transform.position;
                toOther.y = 0f;
                toOther.Normalize();
                float closing = Vector3.Dot(Velocity - other.Velocity, toOther);
                if (Time.time >= nextCollisionTime && closing > 0.5f)
                {
                    nextCollisionTime = other.nextCollisionTime = Time.time + collisionCooldown;
                    if (closing >= ramSpeed)
                    {
                        ApplyDamage(shipCollisionDamage, hit.point, other.gameObject, ShipDamageKind.ShipCollision);
                        other.ApplyDamage(shipCollisionDamage, hit.point, gameObject, ShipDamageKind.ShipCollision);
                    }
                    slowTimer = other.slowTimer = collisionSlowTime;
                    ShipAudio.Play(ShipSound.ShipCrash, hit.point, Mathf.Clamp01(closing / 8f));
                    if (effects != null) effects.PlayImpact(hit.point, hit.normal, false);
                }
                // Blocked by the other hull: can't go faster than it is moving away from us,
                // so leaning on a ship doesn't keep re-ramming it.
                float away = Mathf.Max(0f, Vector3.Dot(other.Velocity, Forward));
                baseSpeed = Mathf.Min(baseSpeed, away);
                return;
            }

            // Land / rocks: stop completely, damage if we hit it at speed.
            float impact = Mathf.Abs(Speed);
            if (impact >= minLandImpactSpeed && Time.time >= nextCollisionTime)
            {
                nextCollisionTime = Time.time + collisionCooldown;
                ApplyDamage(landCollisionDamage, hit.point, hit.collider.gameObject, ShipDamageKind.LandCollision);
                ShipAudio.Play(ShipSound.ShipCrash, hit.point, 1f);
                if (effects != null) effects.PlayImpact(hit.point, hit.normal, true);
            }
            StopImmediately();
        }

        private void UpdateState()
        {
            if (IsDestroyed) return;
            float range = combatRange * (State == ShipState.InCombat ? 1.1f : 1f); // small hysteresis
            CurrentTarget = FindClosestHostile(range, out _);
            bool docked = AnchorEngaged && Mathf.Abs(Speed) < 0.25f;
            SetState(docked ? ShipState.Docked : CurrentTarget != null ? ShipState.InCombat : ShipState.Sailing);
        }

        private void SetState(ShipState next)
        {
            if (next == State) return;
            ShipState prev = State;
            State = next;
            StateChanged?.Invoke(prev, next);
        }

        public ShipController FindClosestHostile(float maxRange, out float distance)
        {
            ShipController best = null;
            distance = float.MaxValue;
            foreach (ShipController s in All)
            {
                if (s == null || s.IsDestroyed || !IsHostileTo(s)) continue;
                float d = HorizontalDistance(s.transform.position);
                if (d <= maxRange && d < distance) { distance = d; best = s; }
            }
            return best;
        }

        public float HorizontalDistance(Vector3 p)
        {
            Vector3 d = p - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        private void ApplyPose(float dt)
        {
            float t = Time.time + phase;
            float w = Mathf.PI * 2f * bobFrequency;
            float speed01 = Mathf.Clamp01(Mathf.Abs(Speed) / Mathf.Max(0.1f, maxSpeed));
            float bob = Mathf.Sin(t * w) * bobAmplitude;
            float pitch = Mathf.Sin(t * w * 0.83f + 1.3f) * pitchAmplitude - speed01 * 1.2f; // bow lifts with speed
            float targetLean = Mathf.Clamp(yawRate / 25f, -1f, 1f) * speed01 * turnLean;       // heel out of the turn
            lean = Mathf.Lerp(lean, targetLean, 1f - Mathf.Exp(-2.5f * dt));
            float roll = Mathf.Sin(t * w * 0.61f + 0.4f) * rollAmplitude + lean;
            transform.SetPositionAndRotation(new Vector3(planar.x, waterLevel + bob, planar.z),
                Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(pitch, 0f, roll));
        }

        // ------------------------------------------------------------------ passengers

        private void UpdatePassenger()
        {
            GameObject p = QuestPlayer.GameObject;
            if (p == null) return;
            Transform pt = p.transform;

            bool atOurStation = ShipStation.Active != null && ShipStation.Active.Ship == this;
            Vector3 local = transform.InverseTransformPoint(pt.position);
            bool inside = atOurStation || InBox(local, deckCenter, deckSize, PlayerAboard == this ? 0.5f : 0f);

            if (inside && PlayerAboard != this)
            {
                if (PlayerAboard != null) return; // already riding another ship
                playerOriginalParent = pt.parent;
                pt.SetParent(transform, true);
                PlayerAboard = this;
            }
            else if (!inside && PlayerAboard == this)
            {
                ReleasePlayer();
            }

            if (PlayerAboard == this) lastAboardTime = Time.time;
        }

        private void ReleasePlayer()
        {
            GameObject p = QuestPlayer.GameObject;
            if (p != null && p.transform.parent == transform)
            {
                Transform back = playerOriginalParent != null && playerOriginalParent.GetComponentInParent<ShipController>() == null
                    ? playerOriginalParent : null;
                p.transform.SetParent(back, true);
                p.transform.rotation = Quaternion.Euler(0f, p.transform.eulerAngles.y, 0f);
            }
            if (PlayerAboard == this) PlayerAboard = null;
        }

        private static bool InBox(Vector3 local, Vector3 center, Vector3 size, float margin)
        {
            Vector3 d = local - center;
            Vector3 h = size * 0.5f + Vector3.one * margin;
            return Mathf.Abs(d.x) <= h.x && Mathf.Abs(d.y) <= h.y && Mathf.Abs(d.z) <= h.z;
        }

        public bool IsOnDeck(Vector3 worldPos) => InBox(transform.InverseTransformPoint(worldPos), deckCenter, deckSize, 0f);

        private void CheckOverboard()
        {
            if (!rescuePlayerOverboard || PlayerAboard != null) return;
            Transform p = QuestPlayer.Transform;
            if (p == null || p.position.y > waterLevel - overboardDepth) return;
            if (Time.time - lastAboardTime > 60f && HorizontalDistance(p.position) > 60f) return;
            RescuePlayer();
        }

        /// <summary>Put the player back on deck at the boarding point.</summary>
        public void RescuePlayer()
        {
            Transform bp = BoardingPoint;
            QuestPlayer.Teleport(bp.position + Vector3.up * 0.15f, Quaternion.Euler(0f, yaw, 0f));
            ShipHUD.Notify("Man overboard! Back aboard the " + shipName);
        }

        // ------------------------------------------------------------------ sinking

        private void BeginSinking()
        {
            if (IsDestroyed) return;
            if (ShipStation.Active != null && ShipStation.Active.Ship == this) ShipStation.Active.Release();
            SetState(ShipState.Destroyed);
            StopImmediately();
            SailLevel = 0f;
            CurrentTarget = null;
            sinkT = 0f;
            sinkStartPos = transform.position;
            sinkStartRot = transform.rotation;
            if (effects != null) effects.PlaySinking();
            ShipAudio.Play(ShipSound.ShipSinking, transform.position);
            AnyShipDestroyed?.Invoke(this);
        }

        private void UpdateSinking(float dt)
        {
            if (sinkT >= 1f) return;
            sinkT = Mathf.Min(1f, sinkT + dt / Mathf.Max(0.1f, sinkDuration));
            float down = sinkT * sinkT;                      // slow at first, then slips under
            float tilt = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(sinkT * 1.6f));
            transform.SetPositionAndRotation(
                sinkStartPos + Vector3.down * (sinkDepth * down),
                sinkStartRot * Quaternion.Euler(-sinkTilt * tilt, 0f, sinkTilt * 0.35f * tilt));
            if (sinkT >= 1f && disableAfterSinking) gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ setup helpers

        /// <summary>Fill any empty part slots from the children.</summary>
        public void FindMissingParts()
        {
            if (health == null) health = GetComponent<ShipHealth>();
            if (effects == null) effects = GetComponent<ShipEffects>();
            if (cameraRig == null) cameraRig = GetComponentInChildren<ShipCameraRig>(true);
            if (helm == null) helm = GetComponentInChildren<ShipHelm>(true);
            if (anchor == null) anchor = GetComponentInChildren<ShipAnchor>(true);
            if (sailRopes.Count == 0) sailRopes.AddRange(GetComponentsInChildren<ShipSailRope>(true));
            if (sails.Count == 0) sails.AddRange(GetComponentsInChildren<ShipSail>(true));
            if (cannons.Count == 0) cannons.AddRange(GetComponentsInChildren<ShipCannon>(true));
            if (ladders.Count == 0) ladders.AddRange(GetComponentsInChildren<ShipLadder>(true));
            if (boardingPoint == null && ladders.Count > 0 && ladders[0] != null) boardingPoint = ladders[0].TopPoint;
            sailRopes.RemoveAll(x => x == null);
            sails.RemoveAll(x => x == null);
            cannons.RemoveAll(x => x == null);
            ladders.RemoveAll(x => x == null);
        }

        [ContextMenu("Find Ship Parts In Children")]
        private void FindShipPartsMenu()
        {
            health = null; effects = null; cameraRig = null; helm = null; anchor = null; boardingPoint = null;
            sailRopes.Clear(); sails.Clear(); cannons.Clear(); ladders.Clear();
            FindMissingParts();
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
            Debug.Log($"[Ship] {name}: helm={(helm ? helm.name : "none")}, ropes={sailRopes.Count}, sails={sails.Count}, " +
                      $"anchor={(anchor ? anchor.name : "none")}, cannons={cannons.Count}, ladders={ladders.Count}", this);
        }

        [ContextMenu("Fit Hull And Deck Volumes To Model")]
        private void FitVolumesMenu()
        {
            var renderers = GetComponentsInChildren<Renderer>(true);
            bool any = false;
            var b = new Bounds();
            foreach (Renderer r in renderers)
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                if (r.GetComponentInParent<ShipSail>() != null) continue; // sails/masts would make the box huge
                Bounds rb = r.bounds;
                if (rb.size.y > 8f) continue;
                Vector3 c = transform.InverseTransformPoint(rb.center);
                Vector3 e = rb.extents;
                var lb = new Bounds(c, e * 2f);
                if (!any) { b = lb; any = true; } else b.Encapsulate(lb);
            }
            if (!any) { Debug.LogWarning("[Ship] No renderers found to fit.", this); return; }
            hullCenter = new Vector3(b.center.x, b.center.y, b.center.z);
            hullSize = new Vector3(b.size.x * 0.92f, b.size.y, b.size.z * 0.97f);
            float deckTop = b.max.y;
            deckCenter = new Vector3(b.center.x, deckTop + 1.2f, b.center.z);
            deckSize = new Vector3(b.size.x + 0.4f, 4.6f, b.size.z + 0.4f);
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
            Debug.Log("[Ship] Volumes fitted — check the gizmos and adjust the deck box so its bottom sits just under the deck.", this);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.55f, 0.1f, 0.9f);
            Gizmos.DrawWireCube(hullCenter, hullSize);
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.6f);
            Gizmos.DrawWireCube(deckCenter, deckSize);
            Gizmos.matrix = Matrix4x4.identity;
            Gizmos.color = Color.cyan;
            Vector3 p = transform.position;
            Gizmos.DrawLine(p, p + transform.forward * 6f);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            All.Clear();
            PlayerAboard = null;
            AnyShipDestroyed = null;
            lastSyncFrame = -1;
        }
    }
}
