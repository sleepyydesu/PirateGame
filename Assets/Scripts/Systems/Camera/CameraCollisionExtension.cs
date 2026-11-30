using UnityEngine;
using Unity.Cinemachine;

namespace PirateGame.Cameras
{
    /// <summary>
    /// Wall / floor / ceiling avoidance for the orbit camera (Cinemachine 3 extension).
    ///
    /// Why custom instead of CinemachineDeoccluder: we need (a) fast but never-clipping pull-in,
    /// (b) delayed, slow recovery so corners do not pump, (c) the hero and the locked enemy ignored,
    /// and (d) the live distance exposed for tight-space detection. All of it works through
    /// CameraState.PositionCorrection, which is the supported way to nudge a camera without
    /// disturbing OrbitalFollow's damping state.
    ///
    /// Algorithm: sphere-cast from the hero's pivot toward the camera. The shortest valid hit is the
    /// distance LIMIT. The limit drops quickly when blocked and rises slowly after a short delay.
    /// Output distance = min(desired orbit distance, limit).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CameraCollisionExtension : CinemachineExtension
    {
        [Header("Mask (0 = auto: everything except characters / UI / water)")]
        [SerializeField] private LayerMask collisionMask;

        [Header("Shape")]
        [Tooltip("Camera sphere radius. Must exceed near-clip + a margin so geometry never pokes into the lens.")]
        [SerializeField, Min(0.05f)] private float radius = 0.28f;
        [Tooltip("The camera never gets closer to the pivot than this (unless the desired distance is smaller).")]
        [SerializeField, Min(0.1f)] private float minDistance = 0.6f;

        [Header("Response")]
        [Tooltip("Seconds to pull in when blocked (small = snappy).")]
        [SerializeField, Min(0.001f)] private float pullInSmoothTime = 0.05f;
        [Tooltip("The camera may sit at most this far inside the safe distance while pulling in (metres). Keep below Radius - near clip.")]
        [SerializeField, Min(0f)] private float maxClipLag = 0.1f;
        [Tooltip("Seconds the path must stay clear before the camera starts moving back out.")]
        [SerializeField, Min(0f)] private float recoverDelay = 0.2f;
        [Tooltip("Seconds to move back out once clear (large = calm, small = twitchy).")]
        [SerializeField, Min(0.01f)] private float recoverSmoothTime = 0.5f;

        private readonly RaycastHit[] hits = new RaycastHit[16];
        private Transform ignoreA;
        private Transform ignoreB;
        private float pivotHeight = 1.2f;
        private float limit = float.PositiveInfinity;
        private float limitVel;
        private float lastBlockedTime = -10f;
        private bool initialized;

        public LayerMask CollisionMask { get { return collisionMask; } }
        /// <summary>Distance actually used last frame.</summary>
        public float CurrentDistance { get; private set; }
        /// <summary>0 = unobstructed, 1 = pulled all the way in. Use it to fade the player mesh when very close.</summary>
        public float Occlusion01 { get; private set; }
        public bool IsObstructed { get { return Occlusion01 > 0.02f; } }

        public void SetPivotHeight(float h) { pivotHeight = h; }

        public void SetIgnoreRoots(Transform a, Transform b) { ignoreA = a; ignoreB = b; }

        /// <summary>Forget smoothing state (call after teleporting the hero).</summary>
        public void ResetState() { initialized = false; limit = float.PositiveInfinity; limitVel = 0f; }

        protected override void Awake()
        {
            base.Awake();
            if (collisionMask.value == 0)
                collisionMask = ~LayerMask.GetMask("Player", "Enemy", "Enemies", "Boss", "Ignore Raycast", "UI", "Water", "TransparentFX");
        }

        protected override void PostPipelineStageCallback(CinemachineVirtualCameraBase vcam, CinemachineCore.Stage stage,
            ref CameraState state, float deltaTime)
        {
            // Body stage: OrbitalFollow has just placed the camera on its sphere; correct it before the Aim stage.
            if (stage != CinemachineCore.Stage.Body) return;
            Transform follow = vcam.Follow;
            if (follow == null) return;

            Vector3 pivot = follow.position + Vector3.up * pivotHeight;
            Vector3 camPos = state.GetCorrectedPosition();
            Vector3 toCam = camPos - pivot;
            float desired = toCam.magnitude;
            if (desired < 0.01f) return;
            Vector3 dir = toCam / desired;

            // 1) Find the nearest valid obstruction between pivot and camera.
            float raw = float.PositiveInfinity;
            int n = Physics.SphereCastNonAlloc(pivot, radius, dir, hits, desired, collisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || IsIgnored(c)) continue;
                if (hits[i].distance < raw) raw = hits[i].distance;
            }

            // 2) Smooth the limit: drop fast, rise slowly after a delay.
            bool liveFrame = deltaTime >= 0f && Application.isPlaying;
            if (!initialized || !liveFrame)
            {
                limit = Mathf.Min(raw, desired + 1f);
                limitVel = 0f;
                initialized = true;
                if (raw < desired) lastBlockedTime = Time.time;
            }
            else if (raw < limit)
            {
                limit = Mathf.SmoothDamp(limit, raw, ref limitVel, pullInSmoothTime, Mathf.Infinity, deltaTime);
                limit = Mathf.Min(limit, raw + maxClipLag); // hard bound: lag can never put the lens in the wall
                lastBlockedTime = Time.time;
            }
            else
            {
                if (raw < desired + 0.02f) lastBlockedTime = Time.time;                // still blocked, just further out
                if (float.IsPositiveInfinity(raw) && limit >= desired) limit = desired + 1f; // free: no lag on zoom-out

                if (Time.time - lastBlockedTime >= recoverDelay)
                    limit = Mathf.SmoothDamp(limit, Mathf.Min(raw, desired + 1f), ref limitVel, recoverSmoothTime, Mathf.Infinity, deltaTime);
                else
                    limitVel = 0f;
            }

            // 3) Apply.
            float dist = Mathf.Min(desired, Mathf.Max(minDistance, limit));
            CurrentDistance = dist;
            Occlusion01 = Mathf.Clamp01(1f - dist / desired);
            if (dist < desired - 0.001f)
                state.PositionCorrection += (pivot + dir * dist) - camPos;
        }

        private bool IsIgnored(Collider c)
        {
            Transform t = c.transform;
            return (ignoreA != null && t.IsChildOf(ignoreA)) || (ignoreB != null && t.IsChildOf(ignoreB));
        }
    }
}
