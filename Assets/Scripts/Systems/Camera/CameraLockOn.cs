using System;
using UnityEngine;
using PirateGame.Combat;

namespace PirateGame.Cameras
{
    /// <summary>
    /// Target acquisition, switching and release rules for the lock-on camera.
    /// Pure logic: it never moves the camera. ThirdPersonCameraController drives it every frame.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CameraLockOn : MonoBehaviour
    {
        [Header("Layers (0 = auto-detect)")]
        [Tooltip("Layers that can be locked onto. Auto: layers named Enemy / Enemies / Boss.")]
        [SerializeField] private LayerMask targetLayers;
        [Tooltip("Layers that block line of sight. Auto: everything except character / UI / water layers.")]
        [SerializeField] private LayerMask occluderLayers;

        [Header("Acquire")]
        [SerializeField, Min(1f)] private float acquireDistance = 22f;
        [Tooltip("Max angle from camera forward for a target to be lockable (degrees).")]
        [SerializeField, Range(10f, 180f)] private float acquireHalfAngle = 100f;
        [Tooltip("Targets closer than this can be locked even when behind the camera.")]
        [SerializeField, Min(0f)] private float behindAcquireDistance = 5f;
        [Tooltip("Score cost per metre of distance, in degrees (lower score wins).")]
        [SerializeField, Min(0f)] private float distanceWeight = 2.5f;
        [SerializeField, Min(0f)] private float bossScoreBonus = 25f;

        [Header("Maintain / release")]
        [SerializeField, Min(1f)] private float releaseDistance = 32f;
        [SerializeField, Min(0.1f)] private float occlusionReleaseTime = 1.6f;
        [Tooltip("Seconds the camera stays on a dead target before retargeting or releasing.")]
        [SerializeField, Min(0f)] private float deathHoldTime = 0.7f;
        [SerializeField, Min(0f)] private float deathRetargetRadius = 12f;
        [SerializeField] private float eyeHeight = 1.5f;

        [Header("Switching")]
        [SerializeField, Min(0f)] private float switchMinAngle = 4f;
        [SerializeField, Min(0f)] private float switchCooldown = 0.35f;

        [Header("Auto registration")]
        [SerializeField] private bool autoRegisterTargets = true;
        [SerializeField, Min(5f)] private float scanRadius = 35f;
        [SerializeField, Min(0.05f)] private float scanInterval = 0.3f;

        private readonly Collider[] scanBuffer = new Collider[48];
        private readonly RaycastHit[] rayBuffer = new RaycastHit[16];
        private LockOnTarget current;
        private bool locked;
        private bool dying;
        private float dyingTimer;
        private float occludedTime;
        private float nextScan;
        private float nextSwitchAllowed;
        private Vector3 lastAim;

        public event Action<LockOnTarget, LockOnTarget> LockChanged;

        public bool IsLocked { get { return locked; } }
        public LockOnTarget Current { get { return current; } }
        public bool TargetDying { get { return dying; } }
        public float TimeLocked { get; private set; }
        public Vector3 FocusPosition { get { return current != null ? current.AimPosition : lastAim; } }
        public float TargetHeight { get { return current != null ? current.Height : 1.8f; } }
        public float TargetRadius { get { return current != null ? current.Radius : 0.5f; } }

        private void Awake()
        {
            if (targetLayers.value == 0) targetLayers = LayerMask.GetMask("Enemy", "Enemies", "Boss");
            if (targetLayers.value == 0)
            {
                targetLayers = ~LayerMask.GetMask("Player");
                Debug.LogWarning("CameraLockOn: no 'Enemy' layer found. Scanning all layers except Player; set Target Layers.", this);
            }
            if (occluderLayers.value == 0)
                occluderLayers = ~LayerMask.GetMask("Player", "Enemy", "Enemies", "Boss", "Ignore Raycast", "UI", "Water", "TransparentFX");
        }

        public void Tick(Transform hero, Camera cam, float dt)
        {
            if (hero == null) return;

            if (autoRegisterTargets && Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + scanInterval;
                Scan(hero);
            }

            if (!locked) return;
            TimeLocked += dt;

            bool gone = current == null || !current.IsAlive || !current.Lockable;
            Vector3 heroPos = hero.position;

            if (!gone)
            {
                lastAim = current.AimPosition;
                dying = false;
                dyingTimer = 0f;

                if (Flat(lastAim - heroPos).magnitude > releaseDistance) { Release(); return; }

                Vector3 eye = heroPos + Vector3.up * eyeHeight;
                if (IsBlocked(eye, lastAim, current, hero))
                {
                    occludedTime += dt;
                    if (occludedTime >= occlusionReleaseTime)
                    {
                        // Prefer hopping to a visible target over dropping the lock entirely.
                        LockOnTarget alt = FindBest(hero, cam, acquireDistance, true, current);
                        if (alt != null) SetTarget(alt); else Release();
                    }
                }
                else occludedTime = 0f;
            }
            else
            {
                dying = true;
                dyingTimer += dt;
                if (dyingTimer >= deathHoldTime)
                {
                    LockOnTarget next = FindBest(hero, cam, deathRetargetRadius, false, current);
                    if (next != null) SetTarget(next); else Release();
                }
            }
        }

        public bool TryAcquire(Transform hero, Camera cam)
        {
            LockOnTarget best = FindBest(hero, cam, acquireDistance, true, null);
            if (best == null) return false;
            SetTarget(best);
            return true;
        }

        public void Release()
        {
            if (!locked) return;
            LockOnTarget prev = current;
            current = null;
            locked = false;
            dying = false;
            dyingTimer = 0f;
            occludedTime = 0f;
            TimeLocked = 0f;
            if (LockChanged != null) LockChanged(prev, null);
        }

        /// <param name="direction">+1 = next target to the right on screen, -1 = to the left.</param>
        public bool SwitchTarget(int direction, Transform hero, Camera cam)
        {
            if (!locked || current == null || direction == 0 || Time.unscaledTime < nextSwitchAllowed) return false;

            Vector3 fwd = CameraForwardFlat(hero, cam);
            Vector3 heroPos = hero.position;
            float curAngle = Vector3.SignedAngle(fwd, Flat(current.AimPosition - heroPos), Vector3.up);

            LockOnTarget best = null;
            float bestScore = float.MaxValue;
            for (int i = 0; i < LockOnTarget.All.Count; i++)
            {
                LockOnTarget t = LockOnTarget.All[i];
                if (t == null || t == current || !t.Lockable || !t.IsAlive) continue;
                Vector3 to = Flat(t.AimPosition - heroPos);
                float dist = to.magnitude;
                if (dist > acquireDistance) continue;

                float angle = Vector3.SignedAngle(fwd, to, Vector3.up);
                float delta = Mathf.DeltaAngle(curAngle, angle) * Mathf.Sign(direction); // + = requested side
                if (delta < switchMinAngle) continue;
                if (IsBlocked(heroPos + Vector3.up * eyeHeight, t.AimPosition, t, hero)) continue;

                float score = delta + dist * 0.3f;
                if (score < bestScore) { bestScore = score; best = t; }
            }

            if (best == null) return false;
            nextSwitchAllowed = Time.unscaledTime + switchCooldown;
            SetTarget(best);
            return true;
        }

        public LockOnTarget FindNearestThreat(Vector3 heroPos, float radius)
        {
            LockOnTarget best = null;
            float bestSqr = radius * radius;
            for (int i = 0; i < LockOnTarget.All.Count; i++)
            {
                LockOnTarget t = LockOnTarget.All[i];
                if (t == null || !t.Lockable || !t.IsAlive) continue;
                float sqr = Flat(t.AimPosition - heroPos).sqrMagnitude;
                if (sqr < bestSqr) { bestSqr = sqr; best = t; }
            }
            return best;
        }

        /// <summary>Average position of up to 3 other living enemies inside the radius (for crowd framing).</summary>
        public Vector3 GetCrowdCentroid(Vector3 heroPos, float radius, LockOnTarget exclude, out int count)
        {
            Vector3 sum = Vector3.zero;
            count = 0;
            float rSqr = radius * radius;
            for (int i = 0; i < LockOnTarget.All.Count && count < 3; i++)
            {
                LockOnTarget t = LockOnTarget.All[i];
                if (t == null || t == exclude || !t.Lockable || !t.IsAlive) continue;
                Vector3 p = t.AimPosition;
                if (Flat(p - heroPos).sqrMagnitude > rSqr) continue;
                sum += p;
                count++;
            }
            return count > 0 ? sum / count : heroPos;
        }

        // ---------------------------------------------------------------- internals

        private void SetTarget(LockOnTarget next)
        {
            LockOnTarget prev = current;
            current = next;
            lastAim = next.AimPosition;
            dying = false;
            dyingTimer = 0f;
            occludedTime = 0f;
            if (!locked) { locked = true; TimeLocked = 0f; }
            if (LockChanged != null) LockChanged(prev, next);
        }

        private LockOnTarget FindBest(Transform hero, Camera cam, float maxDistance, bool honorAngle, LockOnTarget exclude)
        {
            Vector3 heroPos = hero.position;
            Vector3 fwd = CameraForwardFlat(hero, cam);
            Vector3 eye = heroPos + Vector3.up * eyeHeight;

            LockOnTarget best = null;
            float bestScore = float.MaxValue;
            for (int i = 0; i < LockOnTarget.All.Count; i++)
            {
                LockOnTarget t = LockOnTarget.All[i];
                if (t == null || t == exclude || !t.Lockable || !t.IsAlive) continue;

                Vector3 to = Flat(t.AimPosition - heroPos);
                float dist = to.magnitude;
                if (dist > maxDistance) continue;

                float angle = Vector3.Angle(fwd, to);
                if (honorAngle && angle > acquireHalfAngle && dist > behindAcquireDistance) continue;
                if (IsBlocked(eye, t.AimPosition, t, hero)) continue;

                float score = angle + dist * distanceWeight - t.PriorityBonus - (t.IsBoss ? bossScoreBonus : 0f);
                if (score < bestScore) { bestScore = score; best = t; }
            }
            return best;
        }

        private bool IsBlocked(Vector3 from, Vector3 to, LockOnTarget target, Transform hero)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 0.05f) return false;
            int n = Physics.RaycastNonAlloc(from, d / len, rayBuffer, len, occluderLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Transform t = rayBuffer[i].collider.transform;
                if (target != null && t.IsChildOf(target.transform)) continue;
                if (hero != null && t.IsChildOf(hero)) continue;
                return true;
            }
            return false;
        }

        // Adds LockOnTarget to anything damageable on the target layers near the hero.
        private void Scan(Transform hero)
        {
            int n = Physics.OverlapSphereNonAlloc(hero.position, scanRadius, scanBuffer, targetLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = scanBuffer[i];
                if (c == null || c.transform.IsChildOf(hero)) continue;
                if (c.GetComponentInParent<LockOnTarget>() != null) continue;

                IDamageable d = c.GetComponentInParent<IDamageable>();
                Component comp = d as Component;
                if (comp == null || comp.transform == hero || hero.IsChildOf(comp.transform)) continue;
                comp.gameObject.AddComponent<LockOnTarget>();
            }
        }

        private static Vector3 CameraForwardFlat(Transform hero, Camera cam)
        {
            Vector3 f = cam != null ? Flat(cam.transform.forward) : Vector3.zero;
            if (f.sqrMagnitude < 1e-4f) f = Flat(hero.forward);
            return f.sqrMagnitude < 1e-4f ? Vector3.forward : f.normalized;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
