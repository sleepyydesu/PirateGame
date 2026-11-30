using PirateGame.Quests;
using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// Climb aboard from a dock (or the water). Spec §8: can't board while the ship is moving
    /// faster than 1 m/s.
    /// </summary>
    public class ShipLadder : ShipStation
    {
        [Tooltip("Where the player ends up on deck.")]
        [SerializeField] private Transform topPoint;
        [SerializeField] private float maxBoardingSpeed = 1f;

        public Transform TopPoint => topPoint != null ? topPoint : transform;
        protected override bool Occupiable => false;

        public override string PromptText =>
            ship != null && Mathf.Abs(ship.Speed) > maxBoardingSpeed ? "Ship moving too fast to board" : promptText;

        protected override void Awake()
        {
            base.Awake();
            if (string.IsNullOrEmpty(promptText) || promptText == "Interact") promptText = "Climb aboard";
        }

        public override bool CanInteract(GameObject player)
        {
            if (ship == null || ship.IsDestroyed || Active != null) return false;
            return !ship.IsOnDeck(player.transform.position); // only from outside the ship
        }

        protected override void Use(GameObject player)
        {
            if (Mathf.Abs(ship.Speed) > maxBoardingSpeed)
            {
                ShipHUD.Notify("Too fast to board — wait for the ship to slow down");
                return;
            }
            Transform t = TopPoint;
            Vector3 f = t.forward; f.y = 0f;
            Quaternion? rot = null;
            if (f.sqrMagnitude > 0.001f) rot = Quaternion.LookRotation(f);
            QuestPlayer.Teleport(t.position + Vector3.up * 0.1f, rot);
        }
    }
}
