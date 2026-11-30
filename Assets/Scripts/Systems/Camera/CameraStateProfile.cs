using System;
using UnityEngine;

namespace PirateGame.Cameras
{
    /// <summary>The camera states the controller can be in.</summary>
    public enum CameraStateId
    {
        Exploration = 0,
        CombatFree = 1,
        LockOnNormal = 2,
        LockOnBoss = 3,
        TightSpace = 4,
        Death = 5
    }

    /// <summary>
    /// Tunable numbers for ONE camera state. The controller smoothly blends the live values
    /// toward whichever profile is active (see <see cref="CameraProfileBlender"/>).
    /// </summary>
    [Serializable]
    public sealed class CameraStateProfile
    {
        public CameraStateId id;

        [Header("Placement")]
        [Tooltip("Orbit radius in metres (camera distance from the pivot).")]
        [Min(1f)] public float distance = 5f;
        [Tooltip("Height of the orbit pivot above the hero's origin (roughly chest height).")]
        public float pivotHeight = 1.15f;
        [Tooltip("Height of the point the camera looks at, above the hero's origin. Higher = hero sits lower on screen.")]
        public float lookHeight = 1.6f;
        [Tooltip("Pitch (degrees) the camera relaxes toward. Positive = camera above, looking down.")]
        [Range(-30f, 80f)] public float pitch = 14f;
        [Range(-30f, 80f)] public float pitchMin = -10f;
        [Range(-30f, 89f)] public float pitchMax = 60f;

        [Header("Lens")]
        [Range(30f, 100f)] public float fov = 60f;

        [Header("Damping (seconds, lower = tighter)")]
        [Tooltip("OrbitalFollow position damping per axis (x, y, z).")]
        public Vector3 followDamping = new Vector3(0.2f, 0.35f, 0.2f);
        [Tooltip("RotationComposer damping (pan, tilt).")]
        public Vector2 aimDamping = new Vector2(0.3f, 0.35f);

        [Header("Composition")]
        [Tooltip("RotationComposer screen position. 0 = centre, +-0.5 = screen edge.")]
        public Vector2 screenPosition = Vector2.zero;

        [Header("Behaviour")]
        [Tooltip("0..1 scale of yaw auto-align toward the movement direction.")]
        [Range(0f, 1f)] public float autoAlign = 1f;
        [Tooltip("0..1 how much the player's mouse-wheel zoom applies in this state.")]
        [Range(0f, 1f)] public float zoomInfluence = 1f;
        [Tooltip("Unlocked only: 0..1 bias of the look point toward the nearest threat.")]
        [Range(0f, 1f)] public float threatBias = 0f;
        [Tooltip("Locked only: 0..1 position of the look point between hero (0) and target (1).")]
        [Range(0f, 1f)] public float lockFocusBias = 0.4f;
        [Tooltip("Seconds to blend INTO this state.")]
        [Min(0.05f)] public float blendTime = 0.6f;

        public void CopyFrom(CameraStateProfile o)
        {
            id = o.id;
            distance = o.distance; pivotHeight = o.pivotHeight; lookHeight = o.lookHeight;
            pitch = o.pitch; pitchMin = o.pitchMin; pitchMax = o.pitchMax;
            fov = o.fov;
            followDamping = o.followDamping; aimDamping = o.aimDamping;
            screenPosition = o.screenPosition;
            autoAlign = o.autoAlign; zoomInfluence = o.zoomInfluence;
            threatBias = o.threatBias; lockFocusBias = o.lockFocusBias;
            blendTime = o.blendTime;
        }

        /// <summary>Soulslike-sane defaults for all six states.</summary>
        public static CameraStateProfile[] CreateDefaults()
        {
            return new[]
            {
                // Exploration: roomy, loose, auto-aligns to travel direction. Close to the old rig (r=5, fov 60)
                // but with much tighter follow (old damping 1s felt floaty).
                new CameraStateProfile
                {
                    id = CameraStateId.Exploration,
                    distance = 5.2f, pivotHeight = 1.15f, lookHeight = 1.6f,
                    pitch = 15f, pitchMin = -10f, pitchMax = 65f,
                    fov = 60f,
                    followDamping = new Vector3(0.2f, 0.35f, 0.2f), aimDamping = new Vector2(0.3f, 0.35f),
                    screenPosition = Vector2.zero,
                    autoAlign = 1f, zoomInfluence = 1f, threatBias = 0f, lockFocusBias = 0.4f, blendTime = 0.8f
                },
                // CombatFree: enemies near but not locked. Pull back a touch, flatten pitch, stop auto-drift,
                // lean the look point toward the nearest threat.
                new CameraStateProfile
                {
                    id = CameraStateId.CombatFree,
                    distance = 5.8f, pivotHeight = 1.15f, lookHeight = 1.55f,
                    pitch = 13f, pitchMin = -6f, pitchMax = 48f,
                    fov = 60f,
                    followDamping = new Vector3(0.22f, 0.35f, 0.22f), aimDamping = new Vector2(0.3f, 0.35f),
                    screenPosition = Vector2.zero,
                    autoAlign = 0.2f, zoomInfluence = 0.8f, threatBias = 0.2f, lockFocusBias = 0.4f, blendTime = 0.8f
                },
                // LockOnNormal: human-sized enemy. Hero low-left, enemy centre-right, crisp response.
                new CameraStateProfile
                {
                    id = CameraStateId.LockOnNormal,
                    distance = 5.4f, pivotHeight = 1.2f, lookHeight = 1.5f,
                    pitch = 12f, pitchMin = -4f, pitchMax = 38f,
                    fov = 58f,
                    followDamping = new Vector3(0.15f, 0.3f, 0.15f), aimDamping = new Vector2(0.16f, 0.2f),
                    screenPosition = Vector2.zero,
                    autoAlign = 0f, zoomInfluence = 0.3f, threatBias = 0f, lockFocusBias = 0.42f, blendTime = 0.45f
                },
                // LockOnBoss: further back, higher focus bias, slightly wider than normal so a big body fits.
                new CameraStateProfile
                {
                    id = CameraStateId.LockOnBoss,
                    distance = 6.6f, pivotHeight = 1.25f, lookHeight = 1.6f,
                    pitch = 15f, pitchMin = -3f, pitchMax = 42f,
                    fov = 58f,
                    followDamping = new Vector3(0.18f, 0.3f, 0.18f), aimDamping = new Vector2(0.2f, 0.25f),
                    screenPosition = Vector2.zero,
                    autoAlign = 0f, zoomInfluence = 0.25f, threatBias = 0f, lockFocusBias = 0.5f, blendTime = 0.7f
                },
                // TightSpace: corridors, low ceilings, doorways. Close camera + wider FOV to compensate.
                new CameraStateProfile
                {
                    id = CameraStateId.TightSpace,
                    distance = 3.2f, pivotHeight = 1.2f, lookHeight = 1.55f,
                    pitch = 10f, pitchMin = -4f, pitchMax = 40f,
                    fov = 64f,
                    followDamping = new Vector3(0.14f, 0.3f, 0.14f), aimDamping = new Vector2(0.25f, 0.3f),
                    screenPosition = Vector2.zero,
                    autoAlign = 0.6f, zoomInfluence = 0.2f, threatBias = 0.1f, lockFocusBias = 0.4f, blendTime = 0.5f
                },
                // Death: slow pull-back and rise, narrow FOV, heavy damping. Input is suppressed by the controller.
                new CameraStateProfile
                {
                    id = CameraStateId.Death,
                    distance = 6.5f, pivotHeight = 1.0f, lookHeight = 1.0f,
                    pitch = 24f, pitchMin = 8f, pitchMax = 45f,
                    fov = 50f,
                    followDamping = new Vector3(0.8f, 0.8f, 0.8f), aimDamping = new Vector2(0.8f, 0.8f),
                    screenPosition = Vector2.zero,
                    autoAlign = 0f, zoomInfluence = 0f, threatBias = 0f, lockFocusBias = 0f, blendTime = 1.8f
                }
            };
        }
    }

    /// <summary>
    /// Critically-damped blend of a live <see cref="CameraStateProfile"/> toward a target profile.
    /// Mathf.SmoothDamp is framerate-independent and eases in AND out, and re-targeting mid-blend
    /// never pops (velocity is preserved), which is why it is used instead of a timed Lerp.
    /// </summary>
    public sealed class CameraProfileBlender
    {
        public readonly CameraStateProfile Value = new CameraStateProfile();

        private float vDist, vPivot, vLook, vPitch, vPMin, vPMax, vFov, vAlign, vZoom, vThreat, vFocus;
        private Vector3 vFollow;
        private Vector2 vAim, vScreen;

        public void Snap(CameraStateProfile t)
        {
            Value.CopyFrom(t);
            vDist = vPivot = vLook = vPitch = vPMin = vPMax = vFov = vAlign = vZoom = vThreat = vFocus = 0f;
            vFollow = Vector3.zero; vAim = Vector2.zero; vScreen = Vector2.zero;
        }

        public void Step(CameraStateProfile t, float dt)
        {
            float s = Mathf.Max(0.02f, t.blendTime);
            CameraStateProfile v = Value;
            v.id = t.id;
            v.distance = Mathf.SmoothDamp(v.distance, t.distance, ref vDist, s, Mathf.Infinity, dt);
            v.pivotHeight = Mathf.SmoothDamp(v.pivotHeight, t.pivotHeight, ref vPivot, s, Mathf.Infinity, dt);
            v.lookHeight = Mathf.SmoothDamp(v.lookHeight, t.lookHeight, ref vLook, s, Mathf.Infinity, dt);
            v.pitch = Mathf.SmoothDamp(v.pitch, t.pitch, ref vPitch, s, Mathf.Infinity, dt);
            v.pitchMin = Mathf.SmoothDamp(v.pitchMin, t.pitchMin, ref vPMin, s, Mathf.Infinity, dt);
            v.pitchMax = Mathf.SmoothDamp(v.pitchMax, t.pitchMax, ref vPMax, s, Mathf.Infinity, dt);
            v.fov = Mathf.SmoothDamp(v.fov, t.fov, ref vFov, s, Mathf.Infinity, dt);
            v.autoAlign = Mathf.SmoothDamp(v.autoAlign, t.autoAlign, ref vAlign, s, Mathf.Infinity, dt);
            v.zoomInfluence = Mathf.SmoothDamp(v.zoomInfluence, t.zoomInfluence, ref vZoom, s, Mathf.Infinity, dt);
            v.threatBias = Mathf.SmoothDamp(v.threatBias, t.threatBias, ref vThreat, s, Mathf.Infinity, dt);
            v.lockFocusBias = Mathf.SmoothDamp(v.lockFocusBias, t.lockFocusBias, ref vFocus, s, Mathf.Infinity, dt);
            v.followDamping = Vector3.SmoothDamp(v.followDamping, t.followDamping, ref vFollow, s, Mathf.Infinity, dt);
            v.aimDamping = Vector2.SmoothDamp(v.aimDamping, t.aimDamping, ref vAim, s, Mathf.Infinity, dt);
            v.screenPosition = Vector2.SmoothDamp(v.screenPosition, t.screenPosition, ref vScreen, s, Mathf.Infinity, dt);
        }
    }
}
