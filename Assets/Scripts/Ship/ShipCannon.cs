using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PirateGame.Ships
{
    /// <summary>
    /// A broadside cannon (spec §5). Walk up and press E to man it: the view switches to the
    /// cannon camera, the mouse aims inside a 45° arc out to the side, LMB fires a 40-damage ball
    /// at 30 m/s in a straight line (150 m range), then 5 s to reload. E steps away.
    ///
    /// Hierarchy for any cannon model:
    ///   Cannon (this)          — on the deck, any orientation
    ///     YawPivot             — forward = the direction the cannon points at rest (out to sea)
    ///       PitchPivot         — barrel trunnion
    ///         Barrel mesh, Muzzle (forward = firing direction), CannonCamera
    /// </summary>
    public class ShipCannon : ShipStation
    {
        [Header("Pivots")]
        [SerializeField] private Transform yawPivot;
        [SerializeField] private Transform pitchPivot;
        [Tooltip("Ball spawn point; its forward is the firing direction.")]
        [SerializeField] private Transform muzzle;
        [Tooltip("Slides back on recoil (optional).")]
        [SerializeField] private Transform recoilVisual;
        [SerializeField] private float recoilDistance = 0.35f;

        [Header("Aim (spec: 45° arc to the side, no forward/back shots)")]
        [Tooltip("Total horizontal arc in degrees, centred on the rest direction.")]
        [SerializeField] private float yawArc = 45f;
        [SerializeField] private float minPitch = -6f;
        [SerializeField] private float maxPitch = 14f;
        [SerializeField] private float mouseSensitivity = 0.08f;

        [Header("Firing (spec §5)")]
        [SerializeField] private float damage = 40f;
        [SerializeField] private float ballSpeed = 30f;
        [SerializeField] private float shotRange = 150f;
        [SerializeField] private float reloadTime = 5f;
        [Tooltip("Off = straight line as in the spec. On = drops with gravity.")]
        [SerializeField] private bool ballUsesGravity = false;
        [SerializeField] private LayerMask hitMask = ~0;

        [Header("Camera")]
        [SerializeField] private CinemachineCamera cannonCamera;
        [SerializeField] private int liveCameraPriority = 60;

        private float yaw, pitch;
        private Quaternion yawRest, pitchRest;
        private Vector3 recoilRest;
        private float reloadTimer;
        private float recoilT = 1f;

        public float Yaw => yaw;
        public float Pitch => pitch;
        public float Range => shotRange;
        public float BallSpeed => ballSpeed;
        public bool IsLoaded => reloadTimer <= 0f;
        public float ReloadProgress => reloadTime <= 0f ? 1f : 1f - Mathf.Clamp01(reloadTimer / reloadTime);
        public Transform Muzzle => muzzle != null ? muzzle : transform;
        public ShipSide Side { get; private set; }
        public CinemachineCamera CannonCamera => cannonCamera;

        protected override bool LocksCameraLook => true;
        public override string PromptText => IsInUse ? "Leave the cannon" : promptText;
        public override string ControlsHint => "Mouse  Aim     LMB  Fire     E  Leave cannon";

        protected override void Awake()
        {
            base.Awake();
            if (string.IsNullOrEmpty(promptText) || promptText == "Interact") promptText = "Use cannon";
            if (yawPivot != null) yawRest = yawPivot.localRotation;
            if (pitchPivot != null) pitchRest = pitchPivot.localRotation;
            if (recoilVisual != null) recoilRest = recoilVisual.localPosition;
            if (cannonCamera != null) { cannonCamera.Priority.Value = 0; cannonCamera.enabled = false; }
            if (ship != null)
            {
                Vector3 local = ship.transform.InverseTransformDirection(Muzzle.forward);
                Side = Mathf.Abs(local.x) >= Mathf.Abs(local.z)
                    ? (local.x < 0f ? ShipSide.Left : ShipSide.Right)
                    : (local.z > 0f ? ShipSide.Front : ShipSide.Back);
            }
        }

        protected override void OnOccupied()
        {
            if (cannonCamera != null) { cannonCamera.Priority.Value = liveCameraPriority; cannonCamera.enabled = true; }
        }

        protected override void OnReleased()
        {
            if (cannonCamera != null) { cannonCamera.Priority.Value = 0; cannonCamera.enabled = false; }
        }

        protected override void StationUpdate(float dt)
        {
            Mouse m = Mouse.current;
            if (m == null) return;
            Vector2 d = m.delta.ReadValue() * mouseSensitivity;
            yaw = Mathf.Clamp(yaw + d.x, -yawArc * 0.5f, yawArc * 0.5f);
            pitch = Mathf.Clamp(pitch + d.y, minPitch, maxPitch);

            if (m.leftButton.wasPressedThisFrame)
            {
                if (!TryFire(out string reason)) ShipHUD.Notify(reason);
            }
        }

        protected override void Update()
        {
            base.Update();
            if (reloadTimer > 0f)
            {
                reloadTimer -= Time.deltaTime;
                if (reloadTimer <= 0f) ShipAudio.Play(ShipSound.CannonReady, transform.position, IsInUse ? 0.9f : 0.4f);
            }
        }

        private void LateUpdate()
        {
            if (yawPivot != null) yawPivot.localRotation = yawRest * Quaternion.Euler(0f, yaw, 0f);
            if (pitchPivot != null) pitchPivot.localRotation = pitchRest * Quaternion.Euler(-pitch, 0f, 0f);
            if (recoilVisual != null && recoilT < 1f)
            {
                recoilT = Mathf.Min(1f, recoilT + Time.deltaTime / 0.6f);
                float k = recoilT < 0.12f ? recoilT / 0.12f : 1f - Mathf.SmoothStep(0f, 1f, (recoilT - 0.12f) / 0.88f);
                recoilVisual.localPosition = recoilRest + Vector3.back * (recoilDistance * k);
            }
        }

        /// <summary>Fire if loaded and the ship's rules allow it.</summary>
        public bool TryFire(out string reason)
        {
            reason = ship != null ? ship.CannonBlockReason() : null;
            if (reason != null) return false;
            if (!IsLoaded) { reason = $"Reloading… {reloadTimer:0.0}s"; return false; }
            Fire(Muzzle.forward);
            return true;
        }

        private void Fire(Vector3 direction)
        {
            Transform mz = Muzzle;
            Cannonball.Launch(ship, mz.position, direction.normalized * ballSpeed, damage, shotRange, ballUsesGravity, hitMask,
                              ship != null && ship.Effects != null ? ship.Effects.FxSet : null);
            reloadTimer = reloadTime;
            recoilT = 0f;
            ShipFx.MuzzleBlast(ship != null && ship.Effects != null ? ship.Effects.FxSet : null, mz.position, mz.rotation);
            ShipAudio.Play(ShipSound.CannonFire, mz.position);
            if (IsInUse && ship != null && ship.CameraRig != null) ship.CameraRig.Shake(0.5f);
        }

        // ------------------------------------------------------------------ AI / targeting helpers

        /// <summary>Yaw/pitch (relative to rest) needed to point at a world position.</summary>
        public bool SolveAim(Vector3 worldTarget, out float wantYaw, out float wantPitch)
        {
            Transform frame = yawPivot != null ? yawPivot.parent : transform;
            Quaternion rest = (frame != null ? frame.rotation : Quaternion.identity) * yawRest;
            Vector3 origin = pitchPivot != null ? pitchPivot.position : Muzzle.position;
            Vector3 l = Quaternion.Inverse(rest) * (worldTarget - origin);
            wantYaw = Mathf.Atan2(l.x, l.z) * Mathf.Rad2Deg;
            wantPitch = Mathf.Atan2(l.y, new Vector2(l.x, l.z).magnitude) * Mathf.Rad2Deg;
            return Mathf.Abs(wantYaw) <= yawArc * 0.5f && wantPitch >= minPitch - 2f && wantPitch <= maxPitch + 2f && l.z > 0f;
        }

        /// <summary>Set the aim directly (degrees from the rest direction; clamped to the arc).</summary>
        public void SetAim(float yawDegrees, float pitchDegrees)
        {
            yaw = Mathf.Clamp(yawDegrees, -yawArc * 0.5f, yawArc * 0.5f);
            pitch = Mathf.Clamp(pitchDegrees, minPitch, maxPitch);
        }

        /// <summary>Is the target inside this cannon's firing arc and range?</summary>
        public bool CanTarget(Vector3 worldTarget)
        {
            if (!SolveAim(worldTarget, out _, out _)) return false;
            return Vector3.Distance(Muzzle.position, worldTarget) <= shotRange;
        }

        /// <summary>AI: swing towards a target and fire when lined up. Returns true if it fired.</summary>
        public bool AITrack(Vector3 worldTarget, float turnSpeed, float tolerance, bool allowFire)
        {
            if (!SolveAim(worldTarget, out float wy, out float wp))
            {
                yaw = Mathf.MoveTowards(yaw, 0f, turnSpeed * Time.deltaTime);
                return false;
            }
            yaw = Mathf.MoveTowards(yaw, Mathf.Clamp(wy, -yawArc * 0.5f, yawArc * 0.5f), turnSpeed * Time.deltaTime);
            pitch = Mathf.MoveTowards(pitch, Mathf.Clamp(wp, minPitch, maxPitch), turnSpeed * Time.deltaTime);
            bool lined = Mathf.Abs(yaw - wy) <= tolerance && Mathf.Abs(pitch - wp) <= tolerance;
            if (!allowFire || !lined || !IsLoaded) return false;
            if (Vector3.Distance(Muzzle.position, worldTarget) > shotRange) return false;
            return TryFire(out _);
        }

        /// <summary>Where a shot fired now would end up (for the crosshair).</summary>
        public Vector3 PredictImpact()
        {
            Transform mz = Muzzle;
            if (Physics.Raycast(mz.position, mz.forward, out RaycastHit hit, shotRange, hitMask, QueryTriggerInteraction.Ignore)
                && (ship == null || !hit.collider.transform.IsChildOf(ship.transform)))
                return hit.point;
            float water = ship != null ? ship.WaterLevel : 0f;
            if (mz.forward.y < -0.001f)
            {
                float t = (water - mz.position.y) / mz.forward.y;
                if (t > 0f && t < shotRange) return mz.position + mz.forward * t;
            }
            return mz.position + mz.forward * shotRange;
        }

        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();
            Transform mz = Muzzle;
            Transform frame = yawPivot != null ? yawPivot : mz;
            Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.8f);
            Quaternion r = frame.rotation;
            Gizmos.DrawLine(mz.position, mz.position + (r * Quaternion.Euler(0, -yawArc * 0.5f, 0)) * Vector3.forward * 15f);
            Gizmos.DrawLine(mz.position, mz.position + (r * Quaternion.Euler(0, yawArc * 0.5f, 0)) * Vector3.forward * 15f);
        }
    }
}
