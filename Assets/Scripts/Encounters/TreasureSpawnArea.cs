using UnityEngine;
using UnityEngine.AI;

namespace PirateGame.Encounters
{
    /// <summary>
    /// Describes a region the treasure may teleport into, and answers "is this a valid place to stand?"
    ///
    /// Put this on an empty at the centre of the region. Validation is deliberately conservative:
    /// a candidate must hit real ground, be flat enough, be clear of props, and optionally be on the
    /// NavMesh. Anything that fails is rejected and the search retries, so the treasure is never left
    /// invisible at an unusable destination.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TreasureSpawnArea : MonoBehaviour
    {
        public enum AreaShape
        {
            Disc,
            Rectangle
        }

        [Header("Region")]
        [SerializeField] private AreaShape shape = AreaShape.Disc;

        [Tooltip("Radius of the disc, measured on the XZ plane.")]
        [Min(0.5f)]
        [SerializeField] private float radius = 60f;

        [Tooltip("Full width (X) and length (Z) of the rectangle. Used when Shape is Rectangle.")]
        [SerializeField] private Vector2 rectangleSize = new Vector2(80f, 80f);

        [Tooltip("Keeps candidate points away from the region edge.")]
        [Min(0f)]
        [SerializeField] private float edgePadding = 2f;

        [Header("Ground")]
        [Tooltip("Layers treated as walkable ground. WorldSolid is the project's scenery layer.")]
        [SerializeField] private LayerMask groundLayers = 1 << 11;

        [Tooltip("How far above the region's own Y the ground probe starts. Keep this small: " +
                 "this scene has rock arches overhead, and a tall probe would hit the roof " +
                 "instead of the floor.")]
        [Min(0f)]
        [SerializeField] private float probeOffsetAboveArea = 3f;

        [Tooltip("How far down the ground probe reaches.")]
        [Min(1f)]
        [SerializeField] private float probeDistance = 40f;

        [Tooltip("Maximum ground slope a destination may have.")]
        [Range(0f, 60f)]
        [SerializeField] private float maximumSlope = 25f;

        [Header("Clearance")]
        [Tooltip("Rejects a destination that overlaps anything on Clearance Layers.")]
        [Min(0f)]
        [SerializeField] private float clearanceRadius = 1.5f;

        [Tooltip("Props that must not overlap the destination. Leave empty to skip the check.")]
        [SerializeField] private LayerMask clearanceLayers;

        [Header("NavMesh (optional)")]
        [Tooltip("Require the destination to be on a baked NavMesh. Leave off when the island has no NavMesh.")]
        [SerializeField] private bool requireNavMesh;

        [SerializeField] private int navMeshAreaMask = NavMesh.AllAreas;
        [Min(0.1f)] [SerializeField] private float navMeshSnapDistance = 2f;

        [Header("Search")]
        [Tooltip("Random candidates tested per request before giving up.")]
        [Min(1)]
        [SerializeField] private int attemptsPerSearch = 40;

        private bool warnedAboutNavMesh;

        public float Radius => radius;

        /// <summary>Finds a validated world position inside the region, away from <paramref name="avoidPoint"/>.</summary>
        public bool TryFindPoint(Vector3 avoidPoint, float avoidRadius, out Vector3 position)
        {
            position = transform.position;

            for (int i = 0; i < Mathf.Max(1, attemptsPerSearch); i++)
            {
                Vector3 candidate = RandomPointInRegion();

                if (!TryValidate(candidate, out Vector3 grounded))
                    continue;

                if (avoidRadius > 0f &&
                    (grounded - avoidPoint).sqrMagnitude < avoidRadius * avoidRadius)
                {
                    continue;
                }

                position = grounded;
                return true;
            }

            return false;
        }

        /// <summary>True when the point is valid ground for a destination. Applies the uniform checks only.</summary>
        public bool TryValidate(Vector3 candidate, out Vector3 grounded)
        {
            grounded = candidate;

            // Probe from a fixed height above the region, not from above the candidate, so an
            // overhead rock arch cannot be mistaken for the floor.
            Vector3 origin = new Vector3(
                candidate.x, transform.position.y + probeOffsetAboveArea, candidate.z);

            if (!Physics.Raycast(
                    origin,
                    Vector3.down,
                    out RaycastHit hit,
                    probeDistance,
                    groundLayers,
                    QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            if (Vector3.Angle(hit.normal, Vector3.up) > maximumSlope)
                return false;

            Vector3 point = hit.point;

            if (requireNavMesh && !TrySampleNavMesh(point, out point))
                return false;

            if (clearanceRadius > 0f && clearanceLayers.value != 0 &&
                Physics.CheckSphere(point + Vector3.up * (clearanceRadius * 0.5f),
                    clearanceRadius, clearanceLayers, QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            grounded = point;
            return true;
        }

        private bool TrySampleNavMesh(Vector3 point, out Vector3 result)
        {
            result = point;

            if (NavMesh.SamplePosition(point, out NavMeshHit navHit, navMeshSnapDistance, navMeshAreaMask))
            {
                result = navHit.position;
                return true;
            }

            if (!warnedAboutNavMesh)
            {
                warnedAboutNavMesh = true;
                Debug.LogWarning(
                    name + ": Require NavMesh is enabled but no NavMesh was found near the spawn area. " +
                    "Bake a NavMesh or disable Require NavMesh.", this);
            }

            return false;
        }

        private Vector3 RandomPointInRegion()
        {
            Vector3 centre = transform.position;

            float usableRadius = Mathf.Max(0.1f, radius - edgePadding);
            float usableWidth = Mathf.Max(0.1f, rectangleSize.x * 0.5f - edgePadding);
            float usableLength = Mathf.Max(0.1f, rectangleSize.y * 0.5f - edgePadding);

            if (shape == AreaShape.Rectangle)
            {
                Vector3 local = new Vector3(
                    Random.Range(-usableWidth, usableWidth),
                    0f,
                    Random.Range(-usableLength, usableLength));

                return centre + transform.rotation * local;
            }

            Vector2 circle = Random.insideUnitCircle * usableRadius;
            return centre + transform.rotation * new Vector3(circle.x, 0f, circle.y);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.3f, 0.85f, 1f, 0.9f);

            if (shape == AreaShape.Rectangle)
            {
                Gizmos.matrix = Matrix4x4.TRS(
                    transform.position, transform.rotation, Vector3.one);
                Gizmos.DrawWireCube(
                    Vector3.zero, new Vector3(rectangleSize.x, 0.5f, rectangleSize.y));
                Gizmos.matrix = Matrix4x4.identity;
            }
            else
            {
                Gizmos.DrawWireSphere(transform.position, radius);
            }

            if (clearanceRadius > 0f)
            {
                Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.5f);
                Gizmos.DrawWireSphere(transform.position, clearanceRadius);
            }
        }
    }
}
