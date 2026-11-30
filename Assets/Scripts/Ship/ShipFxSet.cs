using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// The effect prefabs a ship uses. Leave any slot empty and a simple procedural effect is
    /// used instead, so the system always works. Create > Pirate Game > Ships > FX Set.
    /// </summary>
    [CreateAssetMenu(menuName = "Pirate Game/Ships/FX Set", fileName = "ShipFxSet")]
    public class ShipFxSet : ScriptableObject
    {
        [Header("Cannon")]
        [Tooltip("Optional cannonball model. A Cannonball component is added if it has none.")]
        public GameObject cannonballPrefab;
        public GameObject muzzleFlash;
        public float muzzleFlashScale = 0.35f;
        public GameObject muzzleSmoke;
        public float muzzleSmokeScale = 0.9f;

        [Header("Hits")]
        public GameObject waterSplash;
        public float splashScale = 1.6f;
        public GameObject hullImpact;
        public GameObject landImpact;
        public float impactScale = 1f;

        [Header("Damage states (looping)")]
        public GameObject smokeLoop;
        public GameObject fireLoop;
        public float damageLoopScale = 1f;

        [Header("Sinking")]
        public GameObject sinkExplosion;

        [Header("Water trail")]
        [Tooltip("Material for the foam wake particles (optional).")]
        public Material wakeMaterial;
    }
}
