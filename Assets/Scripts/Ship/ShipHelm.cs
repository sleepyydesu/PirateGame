using UnityEngine;
using UnityEngine.InputSystem;

namespace PirateGame.Ships
{
    /// <summary>
    /// The steering wheel. E takes the wheel and switches to the ship's third-person camera;
    /// A/D turn the rudder, Space boosts/dodges, S (sails up, stopped) backs the ship up, E leaves.
    /// Put this on the wheel object of any ship model and drag the spinning part into Wheel Visual.
    /// </summary>
    public class ShipHelm : ShipStation
    {
        [Header("Wheel")]
        [Tooltip("The part that spins when steering (optional).")]
        [SerializeField] private Transform wheelVisual;
        [Tooltip("Local axis the wheel spins around.")]
        [SerializeField] private Vector3 wheelSpinAxis = Vector3.forward;
        [Tooltip("Wheel turns from centre to hard over.")]
        [SerializeField] private float wheelTurnsAtFullRudder = 1.25f;

        [Header("Controls")]
        [Tooltip("Also let W/S work the sails from the wheel (handy when sailing solo). Off = sails only from the ropes.")]
        [SerializeField] private bool sailControlFromWheel = false;
        [SerializeField] private Key steerLeft = Key.A;
        [SerializeField] private Key steerRight = Key.D;
        [SerializeField] private Key boostKey = Key.Space;

        private Quaternion wheelRest;

        protected override bool LocksCameraLook => true;
        public override string PromptText => IsInUse ? "Leave the wheel" : promptText;
        public override string ControlsHint => sailControlFromWheel
            ? "A/D  Steer     W/S  Sails     Space  Boost     Mouse  Look     Scroll  Zoom     E  Leave wheel"
            : "A/D  Steer     Space  Boost     S  Reverse (sails up)     Mouse  Look     Scroll  Zoom     E  Leave wheel";

        protected override void Awake()
        {
            base.Awake();
            if (string.IsNullOrEmpty(promptText) || promptText == "Interact") promptText = "Take the wheel";
            if (wheelVisual != null) wheelRest = wheelVisual.localRotation;
        }

        protected override void OnOccupied()
        {
            if (ship.CameraRig != null) ship.CameraRig.SetHelmCamera(true);
        }

        protected override void OnReleased()
        {
            if (ship.CameraRig != null) ship.CameraRig.SetHelmCamera(false);
        }

        protected override void StationUpdate(float dt)
        {
            float steer = Axis(steerLeft, steerRight, Key.LeftArrow, Key.RightArrow);
            ship.Steer(steer, dt);

            float fwd = Axis(Key.S, Key.W, Key.DownArrow, Key.UpArrow);
            if (sailControlFromWheel && Mathf.Abs(fwd) > 0f) ship.AdjustSail(fwd * ship.SailChangeRate * dt);
            if (fwd < 0f) ship.HoldReverse();

            if (Pressed(boostKey))
            {
                if (!ship.TryBoost(steer))
                    ShipHUD.Notify(ship.AnchorEngaged ? "Raise the anchor first" : $"Boost ready in {ship.BoostCooldownRemaining:0.0}s");
            }
        }

        private void LateUpdate()
        {
            if (wheelVisual == null || ship == null) return;
            float angle = ship.Rudder * 360f * wheelTurnsAtFullRudder;
            wheelVisual.localRotation = wheelRest * Quaternion.AngleAxis(-angle, wheelSpinAxis);
        }
    }
}
