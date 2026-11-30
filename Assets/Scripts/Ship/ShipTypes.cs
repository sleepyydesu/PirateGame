using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>Ship states from the spec (§2). Docked = anchor down and stopped.</summary>
    public enum ShipState { Docked, Sailing, InCombat, Destroyed }

    /// <summary>Side of the hull, relative to the ship's heading.</summary>
    public enum ShipSide { Left, Right, Front, Back }

    public enum ShipDamageKind { Cannonball, ShipCollision, LandCollision, Other }

    /// <summary>One hit on a ship — what the HUD damage indicator and the FX listen to.</summary>
    public struct ShipHitInfo
    {
        public ShipController Ship;
        public float Amount;
        public Vector3 Point;
        public ShipSide Side;
        public ShipDamageKind Kind;
        public GameObject Attacker;
    }
}
