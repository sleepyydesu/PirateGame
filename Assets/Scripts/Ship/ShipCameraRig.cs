using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using PirateGame.Quests;

namespace PirateGame.Ships
{
    /// <summary>
    /// The ship's third-person camera (spec §4): goes live while the player holds the wheel,
    /// sits 15 m back, mouse orbits, scroll zooms 10–25 m, and pulls back to 20 m in combat.
    /// Also owns camera shake for hits on this ship (Cinemachine impulse).
    /// </summary>
    [DisallowMultipleComponent]
    public class ShipCameraRig : MonoBehaviour
    {
        [SerializeField] private ShipController ship;
        [SerializeField] private CinemachineCamera shipCamera;
        [Tooltip("What the camera orbits. Kept level (yaw only) so the camera doesn't roll with the waves.")]
        [SerializeField] private Transform cameraTarget;
        [SerializeField] private Vector3 targetOffset = new Vector3(0f, 5f, 0f);

        [Header("Distance (spec §4)")]
        [SerializeField] private float defaultDistance = 15f;
        [SerializeField] private float minDistance = 10f;
        [SerializeField] private float maxDistance = 25f;
        [SerializeField] private float combatDistance = 20f;
        [SerializeField] private float zoomStep = 2f;
        [SerializeField] private float zoomSmoothing = 6f;
        [Tooltip("On = the distances above are measured from the end of the hull, not its centre " +
                 "(so a long ship isn't filling the screen at 15 m).")]
        [SerializeField] private bool measureFromHullEnd = true;

        [Header("Orbit")]
        [SerializeField] private float mouseSensitivity = 0.12f;
        [SerializeField] private float startElevation = 20f;
        [SerializeField] private float minElevation = 2f;
        [SerializeField] private float maxElevation = 45f;
        [SerializeField] private int livePriority = 50;

        [Header("Shake")]
        [SerializeField] private CinemachineImpulseSource impulse;
        [SerializeField] private float shakeForce = 0.6f;

        private CinemachineOrbitalFollow orbital;
        private float targetDistance;
        private bool helmLive;

        public bool IsLive => helmLive;
        public CinemachineCamera ShipCamera => shipCamera;
        public float Distance => targetDistance;

        private void Awake()
        {
            if (ship == null) ship = GetComponentInParent<ShipController>();
            if (shipCamera != null)
            {
                orbital = shipCamera.GetComponent<CinemachineOrbitalFollow>();
                shipCamera.Priority.Value = 0;
                shipCamera.enabled = false; // off until someone takes the wheel
                if (cameraTarget != null) shipCamera.Follow = shipCamera.LookAt = cameraTarget;
            }
            if (impulse == null) impulse = GetComponent<CinemachineImpulseSource>();
            targetDistance = defaultDistance;
            if (orbital != null)
            {
                orbital.Radius = defaultDistance;
                orbital.VerticalAxis.Value = startElevation;
            }
        }

        private void OnEnable()
        {
            if (ship != null) ship.StateChanged += OnShipState;
        }

        private void OnDisable()
        {
            if (ship != null) ship.StateChanged -= OnShipState;
        }

        private void Start()
        {
            EnsureImpulseListeners();
        }

        /// <summary>Switch to / from the ship camera (called by the wheel).</summary>
        public void SetHelmCamera(bool on)
        {
            helmLive = on;
            if (shipCamera == null) return;
            if (on && orbital != null)
            {
                // Start behind the ship, a little above.
                orbital.HorizontalAxis.Value = 0f;
                orbital.VerticalAxis.Value = startElevation;
                targetDistance = ship != null && ship.State == ShipState.InCombat ? combatDistance : defaultDistance;
            }
            shipCamera.Priority.Value = on ? livePriority : 0;
            shipCamera.enabled = on;
        }

        private void OnShipState(ShipState from, ShipState to)
        {
            if (to == ShipState.InCombat) targetDistance = Mathf.Max(targetDistance, combatDistance);
            else if (from == ShipState.InCombat) targetDistance = defaultDistance;
        }

        private void Update()
        {
            if (orbital == null) return;
            if (helmLive && !PlayerControlLock.IsLocked)
            {
                Mouse m = Mouse.current;
                if (m != null)
                {
                    Vector2 d = m.delta.ReadValue() * mouseSensitivity;
                    orbital.HorizontalAxis.Value = Mathf.Repeat(orbital.HorizontalAxis.Value + d.x + 180f, 360f) - 180f;
                    orbital.VerticalAxis.Value = Mathf.Clamp(orbital.VerticalAxis.Value - d.y, minElevation, maxElevation);
                    float scroll = m.scroll.ReadValue().y;
                    if (Mathf.Abs(scroll) > 0.01f)
                        targetDistance = Mathf.Clamp(targetDistance - Mathf.Sign(scroll) * zoomStep, minDistance, maxDistance);
                }
            }
            float extra = measureFromHullEnd && ship != null ? ship.HullSize.z * 0.5f : 0f;
            orbital.Radius = Mathf.Lerp(orbital.Radius, targetDistance + extra, 1f - Mathf.Exp(-zoomSmoothing * Time.deltaTime));
        }

        private void LateUpdate()
        {
            if (cameraTarget == null || ship == null) return;
            cameraTarget.SetPositionAndRotation(
                ship.transform.position + Quaternion.Euler(0f, ship.Yaw, 0f) * targetOffset,
                Quaternion.Euler(0f, ship.Yaw, 0f));
        }

        /// <summary>Screen shake for the player aboard this ship (spec §6).</summary>
        public void Shake(float strength)
        {
            if (impulse != null) impulse.GenerateImpulseWithForce(shakeForce * strength);
        }

        /// <summary>Every Cinemachine camera needs a listener to feel the shake — add one where missing.</summary>
        public static void EnsureImpulseListeners()
        {
            foreach (CinemachineCamera cam in FindObjectsByType<CinemachineCamera>())
                if (cam.GetComponent<CinemachineImpulseListener>() == null)
                    cam.gameObject.AddComponent<CinemachineImpulseListener>();
        }
    }
}
