using UnityEngine;
using UnityEngine.InputSystem;

namespace PirateGame.Ships
{
    /// <summary>
    /// A sail rope / pulley on the ship's wall. E grabs the rope; hold W to lower the sails
    /// (more sail = faster) and S to raise them (slower / stop); E lets go.
    /// All ropes on a ship control the same sail level — put one on each side.
    /// </summary>
    public class ShipSailRope : ShipStation
    {
        [Header("Rope")]
        [Tooltip("Optional part that slides along the rope as the sails go up/down.")]
        [SerializeField] private Transform handleVisual;
        [SerializeField] private Vector3 handleTravel = new Vector3(0f, -0.35f, 0f);
        [Tooltip("Optional pulley wheel that spins while the rope moves.")]
        [SerializeField] private Transform sheaveVisual;
        [SerializeField] private Vector3 sheaveAxis = Vector3.right;
        [SerializeField] private Key lowerKey = Key.W;
        [SerializeField] private Key raiseKey = Key.S;

        private Vector3 handleRest;
        private float lastLevel;
        private float creakCooldown;

        public override string PromptText => IsInUse ? "Let go of the rope" : promptText;
        public override string ControlsHint => "W  Lower sails (faster)     S  Raise sails (slower)     E  Let go";

        protected override void Awake()
        {
            base.Awake();
            if (string.IsNullOrEmpty(promptText) || promptText == "Interact") promptText = "Work the sails";
            if (handleVisual != null) handleRest = handleVisual.localPosition;
        }

        protected override void StationUpdate(float dt)
        {
            float dir = Axis(raiseKey, lowerKey, Key.DownArrow, Key.UpArrow);
            if (Mathf.Abs(dir) < 0.01f) return;
            float before = ship.SailLevel;
            ship.AdjustSail(dir * ship.SailChangeRate * dt);
            creakCooldown -= dt;
            if (!Mathf.Approximately(before, ship.SailLevel) && creakCooldown <= 0f)
            {
                ShipAudio.Play(ShipSound.SailRope, transform.position, 0.6f);
                creakCooldown = 0.45f;
            }
        }

        private void LateUpdate()
        {
            if (ship == null) return;
            float level = ship.SailLevel;
            if (handleVisual != null) handleVisual.localPosition = handleRest + handleTravel * level;
            if (sheaveVisual != null && !Mathf.Approximately(level, lastLevel))
                sheaveVisual.Rotate(sheaveAxis, (level - lastLevel) * 720f, Space.Self);
            lastLevel = level;
        }
    }
}
