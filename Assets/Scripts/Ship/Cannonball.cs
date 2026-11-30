using PirateGame.Combat;
using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// A cannonball. Moves itself (no Rigidbody) and ray-casts each frame so it can't tunnel.
    /// Hits a ship → 40 damage + impact FX; hits water → splash (a miss); hits land → dust.
    /// Spec §5/§6: straight line, 30 m/s, same damage at any distance up to 150 m.
    /// </summary>
    public class Cannonball : MonoBehaviour
    {
        private ShipController owner;
        private ShipFxSet fx;
        private Vector3 velocity;
        private float damage;
        private float maxDistance;
        private float travelled;
        private bool gravity;
        private LayerMask mask;
        private float waterLevel;
        private bool done;

        private static readonly RaycastHit[] hits = new RaycastHit[8];

        /// <summary>Spawn and launch a ball (uses the fx set's prefab if there is one).</summary>
        public static Cannonball Launch(ShipController owner, Vector3 position, Vector3 velocity, float damage,
                                        float range, bool useGravity, LayerMask mask, ShipFxSet fx)
        {
            GameObject go;
            if (fx != null && fx.cannonballPrefab != null)
            {
                go = Instantiate(fx.cannonballPrefab, position, Quaternion.LookRotation(velocity));
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "Cannonball";
                Destroy(go.GetComponent<Collider>());
                go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(velocity));
                go.transform.localScale = Vector3.one * 0.36f;
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = ShipFx.DefaultBallMaterial;
                var trail = go.AddComponent<TrailRenderer>();
                trail.time = 0.35f;
                trail.widthMultiplier = 0.25f;
                trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
                trail.sharedMaterial = ShipFx.DefaultLineMaterial;
                trail.startColor = new Color(0.85f, 0.85f, 0.85f, 0.55f);
                trail.endColor = new Color(0.85f, 0.85f, 0.85f, 0f);
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            foreach (Collider c in go.GetComponentsInChildren<Collider>()) Destroy(c);

            var ball = go.GetComponent<Cannonball>();
            if (ball == null) ball = go.AddComponent<Cannonball>();
            ball.owner = owner;
            ball.fx = fx;
            ball.velocity = velocity;
            ball.damage = damage;
            ball.maxDistance = range;
            ball.gravity = useGravity;
            ball.mask = mask & ~LayerMask.GetMask("Player", "Water", "UI", "Ignore Raycast", "TransparentFX");
            ball.waterLevel = owner != null ? owner.WaterLevel : 0f;
            return ball;
        }

        private void Update()
        {
            if (done) return;
            float dt = Time.deltaTime;
            if (gravity) velocity += Physics.gravity * dt;
            Vector3 pos = transform.position;
            Vector3 step = velocity * dt;
            float len = step.magnitude;
            if (len <= 0f) return;
            Vector3 dir = step / len;

            // Solid hits first (closest that isn't our own ship).
            int n = Physics.RaycastNonAlloc(pos, dir, hits, len, mask, QueryTriggerInteraction.Ignore);
            RaycastHit best = default;
            float bestD = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || c is CharacterController) continue;
                if (owner != null && c.transform.IsChildOf(owner.transform)) continue;
                if (hits[i].distance < bestD) { bestD = hits[i].distance; best = hits[i]; }
            }

            // Water plane crossing.
            float waterT = float.MaxValue;
            if (pos.y > waterLevel && pos.y + step.y <= waterLevel) waterT = (pos.y - waterLevel) / -step.y * len;

            if (best.collider != null && best.distance <= waterT)
            {
                HitSolid(best);
                return;
            }
            if (waterT <= len)
            {
                Splash(pos + dir * waterT);
                return;
            }

            transform.position = pos + step;
            transform.rotation = Quaternion.LookRotation(dir);
            travelled += len;
            if (travelled >= maxDistance)
            {
                // Out of range: the ball falls short into the sea.
                Vector3 p = transform.position;
                Splash(new Vector3(p.x, waterLevel, p.z));
            }
        }

        private void HitSolid(RaycastHit hit)
        {
            ShipController ship = hit.collider.GetComponentInParent<ShipController>();
            if (ship != null)
            {
                ship.ApplyDamage(damage, hit.point, owner != null ? owner.gameObject : null, ShipDamageKind.Cannonball);
                ShipFx.HullImpact(fx, hit.point, hit.normal);
                ShipAudio.Play(ShipSound.CannonHit, hit.point);
            }
            else
            {
                var dmg = hit.collider.GetComponentInParent<IDamageable>();
                if (dmg != null && !dmg.IsDead)
                    dmg.TakeDamage(new DamageInfo(damage, owner != null ? owner.gameObject : null, hit.point));
                ShipFx.LandImpact(fx, hit.point, hit.normal);
                ShipAudio.Play(ShipSound.CannonHitLand, hit.point);
            }
            Finish(hit.point);
        }

        private void Splash(Vector3 at)
        {
            ShipFx.WaterSplash(fx, at);
            ShipAudio.Play(ShipSound.CannonSplash, at);
            Finish(at);
        }

        private void Finish(Vector3 at)
        {
            done = true;
            transform.position = at;
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
                if (!(r is TrailRenderer)) r.enabled = false;
            Destroy(gameObject, 0.4f); // let the trail fade
        }
    }
}
