using System;
using PirateGame.Combat;
using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// Hull points for a ship (spec §6: player 300, enemy 250). Damage normally arrives through
    /// <see cref="ShipController.ApplyDamage"/>, which applies the "no damage while docked" rule
    /// first. Also implements <see cref="IDamageable"/> so swords/other weapons can hit a ship.
    /// </summary>
    [DisallowMultipleComponent]
    public class ShipHealth : MonoBehaviour, IDamageable
    {
        [SerializeField] private float maxHealth = 300f;
        [Tooltip("Acceptance criteria: the player's ship can take damage but cannot be destroyed (HP stops at 1). " +
                 "Tick this for the 'ship sinks at 0 HP -> lose' rule.")]
        [SerializeField] private bool canBeDestroyed = true;
        [Tooltip("At or below this fraction the ship smokes and burns (spec: 20%).")]
        [SerializeField, Range(0f, 1f)] private float criticalThreshold = 0.2f;

        private ShipController ship;

        public float Max => maxHealth;
        public float Current { get; private set; }
        public float Normalized => maxHealth > 0f ? Current / maxHealth : 0f;
        public bool IsDead => Current <= 0f;
        public bool IsCritical => Normalized <= criticalThreshold;
        public bool CanBeDestroyed { get => canBeDestroyed; set => canBeDestroyed = value; }

        /// <summary>Fired whenever HP changes (damage or repair).</summary>
        public event Action<float> Changed;
        /// <summary>Fired once when HP reaches zero.</summary>
        public event Action Died;

        private void Awake()
        {
            ship = GetComponent<ShipController>();
            Current = maxHealth;
        }

        public void TakeDamage(DamageInfo info)
        {
            if (ship != null) ship.ApplyDamage(info.Amount, info.HitPoint, info.Attacker, ShipDamageKind.Other);
            else ApplyDamage(info.Amount);
        }

        /// <summary>Raw HP change — prefer ShipController.ApplyDamage so the ship's rules apply.</summary>
        public void ApplyDamage(float amount)
        {
            if (IsDead || amount <= 0f) return;
            float floor = canBeDestroyed ? 0f : 1f;
            Current = Mathf.Max(floor, Current - amount);
            Changed?.Invoke(Current);
            if (Current <= 0f) Died?.Invoke();
        }

        public void Repair(float amount)
        {
            if (IsDead || amount <= 0f) return;
            Current = Mathf.Min(maxHealth, Current + amount);
            Changed?.Invoke(Current);
        }

        public void ResetHealth()
        {
            Current = maxHealth;
            Changed?.Invoke(Current);
        }

        public void SetMax(float value, bool refill)
        {
            maxHealth = Mathf.Max(1f, value);
            Current = refill ? maxHealth : Mathf.Min(Current, maxHealth);
            Changed?.Invoke(Current);
        }
    }
}
