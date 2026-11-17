using System;
using UnityEngine;
using PirateGame.Combat;

namespace PirateGame.Encounters
{
    /// <summary>Ownership of the damage volume. Never taken from the VFX prefab.</summary>
    public enum HazardShape
    {
        [Tooltip("Round burst. Uses Radius.")]
        Sphere,

        [Tooltip("Box aligned to the attack rotation. Uses Box Width/Length/Height. A directional laser is a long thin box.")]
        Box,

        [Tooltip("Vertical column, e.g. a tornado. Uses Radius and Box Height.")]
        Cylinder,

        [Tooltip("Capsule aligned to the attack rotation's up axis. Uses Capsule Radius/Length.")]
        Capsule
    }

    public enum HazardTargeting
    {
        [Tooltip("Spawn where the player is standing when the attack is scheduled.")]
        AtPlayer,

        [Tooltip("Spawn at a random point around the encounter anchor.")]
        AroundTreasure,

        [Tooltip("Spawn at a random point on the line between the anchor and the player.")]
        BetweenPlayerAndTreasure,

        [Tooltip("Use the Fixed Points list, in order or at random.")]
        FixedPoints
    }

    public enum HazardDamageMode
    {
        [Tooltip("Each target is damaged once per activation.")]
        OneTime,

        [Tooltip("Damage repeats every Damage Interval while the target stays inside.")]
        Periodic
    }

    /// <summary>
    /// Data-only description of a single magical attack. The visual prefab supplies presentation
    /// only; every number that decides damage, timing and reach lives here.
    /// </summary>
    [Serializable]
    public sealed class HazardAttackDefinition
    {
        [Header("Identity")]
        [Tooltip("Shown in the Console when this attack fires, and used to spot it in the Inspector.")]
        public string attackName = "Laser AOE";

        [Tooltip("Relative chance of being picked when the gauntlet uses Weighted selection. 0 disables.")]
        [Min(0f)]
        public float weight = 1f;

        [Header("Visuals - presentation only, never damage")]
        [Tooltip("The dangerous-looking effect. It is expected to contain no colliders and no damage logic.")]
        public GameObject vfxPrefab;

        [Tooltip("Optional telegraph played during the warning window.")]
        public GameObject warningVfxPrefab;

        [Tooltip("Optional second effect played the moment the attack becomes dangerous.")]
        public GameObject impactVfxPrefab;

        [Tooltip("Extra rotation applied to the spawned effects.")]
        public Vector3 vfxEulerOffset = Vector3.zero;

        [Tooltip("Uniform-ish scale applied to the spawned effects.")]
        public Vector3 vfxScale = Vector3.one;

        [Tooltip("Spin the live effect around the world up axis.")]
        public bool spinVfx = true;

        [Tooltip("Degrees per second when spinning.")]
        public float spinDegreesPerSecond = 90f;

        [Tooltip("How long the effect is kept alive after the attack stops being dangerous.")]
        [Min(0f)]
        public float vfxExtraLifetime = 1.5f;

        [Header("Warning outline")]
        [Tooltip("Draws the exact damage footprint on the ground during the warning window. " +
                 "Guarantees a readable telegraph even when no warning prefab is assigned.")]
        public bool drawWarningOutline = true;

        public Color warningOutlineColor = new Color(1f, 0.28f, 0.2f, 0.95f);

        [Header("Audio")]
        public AudioClip warningSound;
        [Range(0f, 1f)] public float warningVolume = 0.8f;
        public AudioClip impactSound;
        [Range(0f, 1f)] public float impactVolume = 1f;

        [Header("Timing")]
        [Tooltip("Telegraph time before the attack can damage anything.")]
        [Min(0f)]
        public float warningSeconds = 1.2f;

        [Tooltip("How long the attack stays dangerous.")]
        [Min(0.05f)]
        public float activeSeconds = 2f;

        [Header("Targeting")]
        public HazardTargeting targeting = HazardTargeting.AtPlayer;

        [Tooltip("Used when Targeting is FixedPoints.")]
        public Transform[] fixedPoints = Array.Empty<Transform>();

        [Min(0f)] public float minimumDistanceFromAnchor = 3f;
        [Min(0.1f)] public float maximumDistanceFromAnchor = 16f;

        [Header("Damage")]
        [Min(0f)] public float damage = 20f;

        [Tooltip("OneTime hits each target once. Periodic re-hits every Damage Interval.")]
        public HazardDamageMode damageMode = HazardDamageMode.OneTime;

        [Tooltip("Per-target delay between hits while inside a Periodic hazard.")]
        [Min(0.05f)]
        public float damageInterval = 0.5f;

        public HitReactionType hitReaction = HitReactionType.Default;

        [Tooltip("Flinch does not cancel movement or attacks. Stagger interrupts. Prefer Flinch for traps.")]
        public HitReactionMode hitReactionMode = HitReactionMode.Flinch;

        [Header("Damage shape")]
        public HazardShape shape = HazardShape.Sphere;

        [Min(0.1f)] public float radius = 3f;

        [Tooltip("Rejects targets far above or below the hazard, so a ground effect cannot hit through a cliff.")]
        [Min(0f)]
        public float verticalTolerance = 2f;

        [Min(0.1f)] public float boxWidth = 3f;
        [Min(0.1f)] public float boxLength = 12f;
        [Min(0.1f)] public float boxHeight = 4f;

        [Min(0.1f)] public float capsuleRadius = 1f;
        [Min(0.1f)] public float capsuleLength = 8f;

        [Header("Knockback")]
        [Min(0f)] public float knockbackDistance = 0f;
        [Min(0.05f)] public float knockbackSeconds = 0.2f;

        public bool IsUsable => damage > 0f && weight > 0f && activeSeconds > 0f;
    }
}
