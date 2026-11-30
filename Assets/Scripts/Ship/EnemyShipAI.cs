using System.Collections.Generic;
using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// Simple enemy captain driving a <see cref="ShipController"/> through the same API the player
    /// uses (sails, rudder, cannons). Patrols a circle until a hostile ship comes close, then
    /// turns to show a broadside, keeps a fighting distance and fires the cannons on that side
    /// when they line up. Good enough to test the ship battle loop; replace with a real AI later.
    /// </summary>
    [RequireComponent(typeof(ShipController))]
    public class EnemyShipAI : MonoBehaviour
    {
        [Header("Patrol")]
        [SerializeField] private float patrolRadius = 70f;
        [SerializeField, Range(0f, 1f)] private float patrolSail = 0.45f;
        [SerializeField] private bool patrolClockwise = true;

        [Header("Combat")]
        [SerializeField] private float detectRange = 220f;
        [SerializeField] private float preferredRange = 65f;
        [SerializeField, Range(0f, 1f)] private float combatSail = 0.7f;
        [Tooltip("Degrees of random error added to every shot.")]
        [SerializeField] private float aimSpread = 3.5f;
        [SerializeField] private float cannonTurnSpeed = 30f;
        [Tooltip("Random delay between cannons in a volley.")]
        [SerializeField] private Vector2 volleyStagger = new Vector2(0.3f, 1.2f);
        [SerializeField] private bool useBoostToDodge = true;

        [Header("Steering")]
        [Tooltip("Heading error (deg) that gives full rudder.")]
        [SerializeField] private float fullRudderAngle = 35f;

        private ShipController ship;
        private Vector3 home;
        private readonly Dictionary<ShipCannon, float> nextShot = new Dictionary<ShipCannon, float>();
        private readonly Dictionary<ShipCannon, Vector3> aimError = new Dictionary<ShipCannon, Vector3>();
        private float lastHp;

        public ShipController Target { get; private set; }

        private void Awake()
        {
            ship = GetComponent<ShipController>();
            home = transform.position + transform.right * (patrolClockwise ? patrolRadius : -patrolRadius);
        }

        private void Start()
        {
            if (ship.Anchor != null) ship.Anchor.SetLowered(false);
            if (ship.Health != null) lastHp = ship.Health.Current;
        }

        private void Update()
        {
            if (ship.IsDestroyed) return;
            Target = ship.FindClosestHostile(detectRange, out float dist);
            if (Target == null) Patrol();
            else Engage(Target, dist);

            // Took a hit and boost is up? Swerve.
            if (useBoostToDodge && ship.Health != null)
            {
                if (ship.Health.Current < lastHp - 0.1f && ship.BoostReady && Random.value < 0.35f)
                    ship.TryBoost(Random.value < 0.5f ? -1f : 1f);
                lastHp = ship.Health.Current;
            }
        }

        private void Patrol()
        {
            ship.SetSail(patrolSail);
            Vector3 toHome = home - transform.position; toHome.y = 0f;
            float d = toHome.magnitude;
            Vector3 tangent = Vector3.Cross(Vector3.up, toHome.normalized) * (patrolClockwise ? -1f : 1f);
            // Blend towards the circle if we drifted off it.
            Vector3 want = (tangent + toHome.normalized * Mathf.Clamp((d - patrolRadius) / patrolRadius, -1f, 1f)).normalized;
            SteerTowards(want);
        }

        private void Engage(ShipController target, float dist)
        {
            Vector3 to = target.transform.position - transform.position; to.y = 0f;
            Vector3 toN = to.normalized;
            Vector3 fwd = ship.Forward;

            Vector3 want;
            if (dist > preferredRange * 1.7f)
            {
                // Close in, angled so a broadside comes round naturally.
                float side = Vector3.Dot(Vector3.Cross(fwd, toN), Vector3.up) >= 0f ? 1f : -1f;
                want = Quaternion.Euler(0f, -side * 25f, 0f) * toN;
                ship.SetSail(1f);
            }
            else
            {
                // Present a broadside: steer perpendicular to the target, whichever way is closer.
                Vector3 perpA = Vector3.Cross(Vector3.up, toN);
                Vector3 perp = Vector3.Dot(perpA, fwd) >= 0f ? perpA : -perpA;
                float drift = Mathf.Clamp((dist - preferredRange) / preferredRange, -1f, 1f) * 25f; // open/close distance
                float towards = Vector3.Dot(Vector3.Cross(perp, toN), Vector3.up) >= 0f ? 1f : -1f;
                want = Quaternion.Euler(0f, drift * towards, 0f) * perp;
                ship.SetSail(dist < 30f ? 0.35f : combatSail);
            }
            SteerTowards(want);
            FireAt(target, dist);
        }

        private void SteerTowards(Vector3 dir)
        {
            if (dir.sqrMagnitude < 0.001f) return;
            float err = Vector3.SignedAngle(ship.Forward, dir, Vector3.up);
            ship.SetRudder(Mathf.Clamp(err / fullRudderAngle, -1f, 1f));
        }

        private void FireAt(ShipController target, float dist)
        {
            // Lead the target: where will it be when the ball arrives?
            foreach (ShipCannon c in ship.Cannons)
            {
                if (c == null) continue;
                float flight = dist / Mathf.Max(1f, c.BallSpeed);
                Vector3 aimPoint = target.transform.position + target.Velocity * flight + Vector3.up * 1.2f;
                if (!aimError.TryGetValue(c, out Vector3 err) || c.IsLoaded == false)
                {
                    float spread = Mathf.Tan(aimSpread * Mathf.Deg2Rad) * dist;
                    err = new Vector3(Random.Range(-spread, spread), Random.Range(-spread * 0.4f, spread * 0.4f), Random.Range(-spread, spread));
                    aimError[c] = err;
                }
                bool canFire = ship.CanFireCannons && c.IsLoaded && (!nextShot.TryGetValue(c, out float t) || Time.time >= t);
                if (c.AITrack(aimPoint + err, cannonTurnSpeed, 1.5f, canFire))
                {
                    nextShot[c] = Time.time + Random.Range(volleyStagger.x, volleyStagger.y);
                    foreach (ShipCannon other in ship.Cannons)
                        if (other != null && other != c && other.Side == c.Side)
                            nextShot[other] = Mathf.Max(nextShot.TryGetValue(other, out float o) ? o : 0f, Time.time + Random.Range(volleyStagger.x, volleyStagger.y));
                }
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.5f);
            Vector3 h = Application.isPlaying ? home : transform.position + transform.right * (patrolClockwise ? patrolRadius : -patrolRadius);
            Gizmos.DrawWireSphere(h, patrolRadius);
            Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.3f);
            Gizmos.DrawWireSphere(transform.position, detectRange);
        }
    }
}
