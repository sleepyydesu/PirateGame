using System.Collections.Generic;
using UnityEngine;
using PirateGame.Combat;

namespace PirateGame.Cameras
{
    /// <summary>
    /// Marks something the camera can lock onto. You do NOT have to add this by hand:
    /// CameraLockOn adds it automatically to anything with an IDamageable on the target layers.
    /// Add it manually only to override the aim point, force Boss/Normal, or mark a target unlockable.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LockOnTarget : MonoBehaviour
    {
        public enum TargetClass { Auto, Normal, Boss }

        public static readonly List<LockOnTarget> All = new List<LockOnTarget>();

        [SerializeField] private TargetClass targetClass = TargetClass.Auto;
        [Tooltip("Optional. Exact point the camera aims at (e.g. a chest bone). Empty = computed from collider bounds.")]
        [SerializeField] private Transform aimPoint;
        [Tooltip("Where on the body to aim when no Aim Point is set (0 = feet, 1 = top of head).")]
        [SerializeField, Range(0.2f, 0.95f)] private float aimHeight01 = 0.62f;
        [SerializeField] private bool lockable = true;
        [Tooltip("Auto class: anything at least this tall counts as a boss-sized target.")]
        [SerializeField, Min(1f)] private float bossHeightThreshold = 3.5f;
        [Tooltip("Auto class: a component with this type name on the object or a parent marks it a boss.")]
        [SerializeField] private string bossTypeName = "BossAI";
        [Tooltip("Added to the target's lock-on score (higher = preferred when acquiring).")]
        [SerializeField] private float priorityBonus = 0f;

        private IDamageable damageable;
        private Collider[] colliders;
        private Bounds bounds;
        private float nextRefresh;
        private bool bossResolved;
        private bool isBossByType;

        public bool Lockable { get { return lockable && isActiveAndEnabled; } }
        public bool IsAlive { get { return damageable == null || !damageable.IsDead; } }
        public float PriorityBonus { get { return priorityBonus; } }

        public bool IsBoss
        {
            get
            {
                if (targetClass == TargetClass.Boss) return true;
                if (targetClass == TargetClass.Normal) return false;
                ResolveBossType();
                return isBossByType || Height >= bossHeightThreshold;
            }
        }

        public float Height { get { Refresh(); return Mathf.Max(0.5f, bounds.size.y); } }
        public float Radius { get { Refresh(); return Mathf.Max(0.25f, Mathf.Max(bounds.extents.x, bounds.extents.z)); } }

        public Vector3 AimPosition
        {
            get
            {
                if (aimPoint != null) return aimPoint.position;
                Refresh();
                return new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * aimHeight01, bounds.center.z);
            }
        }

        private void Awake()
        {
            damageable = GetComponentInParent<IDamageable>();
        }

        private void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
            nextRefresh = 0f;
        }

        private void OnDisable()
        {
            All.Remove(this);
        }

        // Boss detection by TYPE NAME so the camera assembly needs no reference to the enemy code.
        private void ResolveBossType()
        {
            if (bossResolved) return;
            bossResolved = true;
            if (string.IsNullOrEmpty(bossTypeName)) return;
            MonoBehaviour[] all = GetComponentsInParent<MonoBehaviour>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].GetType().Name == bossTypeName) { isBossByType = true; return; }
            }
        }

        // Union of enabled, non-trigger collider bounds. Refreshed twice a second (animations / ragdolls change it).
        private void Refresh()
        {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.5f;
            if (colliders == null) colliders = GetComponentsInChildren<Collider>(true);

            bool has = false;
            Bounds b = new Bounds(transform.position + Vector3.up * 0.9f, new Vector3(0.7f, 1.8f, 0.7f));
            for (int i = 0; i < colliders.Length; i++)
            {
                Collider c = colliders[i];
                if (c == null || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy) continue;
                if (!has) { b = c.bounds; has = true; }
                else b.Encapsulate(c.bounds);
            }
            bounds = b;
        }
    }
}
