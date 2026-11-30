using System.Collections.Generic;
using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// Visual feedback for one ship (spec §9):
    ///  • Water trail — foam behind the stern and spray at the bow, bigger the faster you go.
    ///  • Damage states — light / medium / critical (≤20%: smoke and fire).
    ///  • Sinking — explosion, splash and bubbles.
    /// Point the transforms at your model; anything left empty is skipped or created for you.
    /// </summary>
    [DisallowMultipleComponent]
    public class ShipEffects : MonoBehaviour
    {
        [SerializeField] private ShipFxSet fxSet;

        [Header("Water trail")]
        [Tooltip("Stern, at the waterline.")]
        [SerializeField] private Transform wakePoint;
        [Tooltip("Bow, at the waterline.")]
        [SerializeField] private Transform bowPoint;
        [SerializeField] private float wakeWidth = 4f;
        [SerializeField] private float maxWakeRate = 45f;
        [SerializeField] private float maxSprayRate = 30f;

        [Header("Damage states (HP fraction)")]
        [SerializeField, Range(0f, 1f)] private float lightDamageAt = 0.75f;
        [SerializeField, Range(0f, 1f)] private float mediumDamageAt = 0.5f;
        [Tooltip("Points on deck where smoke/fire appear. Empty = ship centre.")]
        [SerializeField] private List<Transform> damagePoints = new List<Transform>();
        [Tooltip("Optional extra objects to switch on per stage (scorch decals, broken planks, a damaged mesh…).")]
        [SerializeField] private List<GameObject> lightDamageObjects = new List<GameObject>();
        [SerializeField] private List<GameObject> mediumDamageObjects = new List<GameObject>();
        [SerializeField] private List<GameObject> criticalDamageObjects = new List<GameObject>();

        private ShipController ship;
        private ParticleSystem wake, spray;
        private int stage = -1;
        private readonly List<GameObject> spawnedLoops = new List<GameObject>();

        public ShipFxSet FxSet => fxSet;
        /// <summary>0 = fine, 1 = light, 2 = medium, 3 = critical.</summary>
        public int DamageStage => Mathf.Max(0, stage);

        private void Awake()
        {
            ship = GetComponent<ShipController>();
            SetObjects(lightDamageObjects, false);
            SetObjects(mediumDamageObjects, false);
            SetObjects(criticalDamageObjects, false);
        }

        private void Start()
        {
            if (wakePoint != null) wake = MakeWake(wakePoint);
            if (bowPoint != null) spray = MakeSpray(bowPoint);
            if (ship != null && ship.Health != null)
            {
                ship.Health.Changed += _ => RefreshDamageStage();
                RefreshDamageStage();
            }
        }

        private void LateUpdate()
        {
            if (ship == null) return;
            float t = ship.IsDestroyed ? 0f : Mathf.Clamp01(Mathf.Abs(ship.Speed) / Mathf.Max(0.1f, ship.MaxSpeed));
            UpdateEmitter(wake, wakePoint, t, maxWakeRate, Mathf.Lerp(1.2f, 3.2f, t));
            UpdateEmitter(spray, bowPoint, t, maxSprayRate, Mathf.Lerp(0.5f, 1.4f, t));
        }

        private void UpdateEmitter(ParticleSystem ps, Transform anchor, float t, float maxRate, float size)
        {
            if (ps == null || anchor == null) return;
            // Pin to the water surface, not the bobbing hull.
            Vector3 p = anchor.position;
            ps.transform.position = new Vector3(p.x, ship.WaterLevel + 0.06f, p.z);
            ps.transform.rotation = Quaternion.Euler(0f, ship.Yaw, 0f);
            var em = ps.emission;
            em.rateOverTime = t < 0.03f ? 0f : maxRate * t;
            var main = ps.main;
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.7f, size);
        }

        // ------------------------------------------------------------------ events from ShipController

        public void OnHit(ShipHitInfo info) { /* impact FX are spawned by the projectile; stages follow HP */ }

        public void PlayImpact(Vector3 point, Vector3 normal, bool land)
        {
            if (land) ShipFx.LandImpact(fxSet, point, normal);
            else ShipFx.HullImpact(fxSet, point, normal);
        }

        public void PlayBoost()
        {
            if (wakePoint != null) ShipFx.WaterSplash(fxSet, new Vector3(wakePoint.position.x, ship.WaterLevel, wakePoint.position.z));
            if (bowPoint != null)
                ShipFx.Burst(new Vector3(bowPoint.position.x, ship.WaterLevel + 0.2f, bowPoint.position.z),
                             Quaternion.LookRotation(Vector3.up + ship.Forward * 0.6f), new Color(0.92f, 0.97f, 1f, 0.8f),
                             40, 8f, 0.8f, 1.2f, 1.5f, 35f);
        }

        public void PlaySinking()
        {
            Vector3 c = transform.position + Vector3.up * 2f;
            if (fxSet != null && fxSet.sinkExplosion != null) ShipFx.Spawn(fxSet.sinkExplosion, c, Quaternion.identity, 2f, 6f);
            else ShipFx.Burst(c, Quaternion.LookRotation(Vector3.up), new Color(1f, 0.55f, 0.2f, 1f), 60, 12f, 2f, 1f, 0.5f, 60f);
            ShipFx.WaterSplash(fxSet, new Vector3(c.x, ship.WaterLevel, c.z));
            ShipFx.Loop(transform, Vector3.zero, new Color(0.85f, 0.95f, 1f, 0.7f), 25f, 2.5f, 0.5f, 1.5f, -0.2f); // bubbles
            if (wake != null) { var em = wake.emission; em.enabled = false; }
            if (spray != null) { var em = spray.emission; em.enabled = false; }
        }

        // ------------------------------------------------------------------ damage stages

        private void RefreshDamageStage()
        {
            ShipHealth h = ship.Health;
            float n = h.Normalized;
            int s = h.IsCritical ? 3 : n <= mediumDamageAt ? 2 : n <= lightDamageAt ? 1 : 0;
            if (s == stage) return;
            stage = s;

            SetObjects(lightDamageObjects, s >= 1);
            SetObjects(mediumDamageObjects, s >= 2);
            SetObjects(criticalDamageObjects, s >= 3);

            foreach (GameObject go in spawnedLoops) if (go != null) Destroy(go);
            spawnedLoops.Clear();
            if (s == 0) return;

            List<Transform> pts = damagePoints.FindAll(p => p != null);
            if (pts.Count == 0) pts.Add(transform);
            int smokeCount = s == 1 ? 1 : s == 2 ? Mathf.Min(2, pts.Count) : pts.Count;
            for (int i = 0; i < smokeCount; i++)
            {
                Color smoke = s == 1 ? new Color(0.45f, 0.45f, 0.45f, 0.35f) : s == 2 ? new Color(0.3f, 0.3f, 0.3f, 0.55f) : new Color(0.12f, 0.12f, 0.12f, 0.75f);
                AddLoop(fxSet != null ? fxSet.smokeLoop : null, pts[i], smoke, s == 1 ? 4f : s == 2 ? 9f : 16f, s == 3 ? 2.2f : 1.4f);
                if (s == 3) AddLoop(fxSet != null ? fxSet.fireLoop : null, pts[i], new Color(1f, 0.5f, 0.12f, 0.9f), 22f, 0.7f, fire: true);
            }
            if (s >= 2 && ship.IsPlayerAboard) ShipHUD.Notify(s == 3 ? "Hull critical — she's burning!" : "Hull damaged");
        }

        private void AddLoop(GameObject prefab, Transform at, Color fallbackColor, float rate, float size, bool fire = false)
        {
            GameObject go = null;
            if (prefab != null)
            {
                float scale = fxSet != null ? fxSet.damageLoopScale : 1f;
                go = ShipFx.Spawn(prefab, at.position, Quaternion.identity, scale * (fire ? 1f : size * 0.6f), 0f, at);
            }
            if (go == null)
            {
                ParticleSystem ps = fire
                    ? ShipFx.Loop(at, Vector3.zero, fallbackColor, rate, 1.5f, size, 0.7f, -0.3f)
                    : ShipFx.Loop(at, Vector3.zero, fallbackColor, rate, 2.2f, size, 3.5f, -0.05f);
                go = ps.gameObject;
            }
            spawnedLoops.Add(go);
        }

        private static void SetObjects(List<GameObject> list, bool on)
        {
            foreach (GameObject go in list) if (go != null && go.activeSelf != on) go.SetActive(on);
        }

        // ------------------------------------------------------------------ wake

        private ParticleSystem MakeWake(Transform at)
        {
            var go = new GameObject("WaterTrail");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.8f);
            main.startColor = new Color(1f, 1f, 1f, 0.55f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 800;
            var em = ps.emission; em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(wakeWidth, 0.05f, 0.5f);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.8f, 0.1f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.4f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            r.sharedMaterial = fxSet != null && fxSet.wakeMaterial != null ? fxSet.wakeMaterial : ShipFx.DefaultParticleMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.sortingFudge = -10f;
            ps.Play();
            return ps;
        }

        private ParticleSystem MakeSpray(Transform at)
        {
            var go = new GameObject("BowSpray");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 4.5f);
            main.startColor = new Color(0.92f, 0.97f, 1f, 0.7f);
            main.gravityModifier = 1.2f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            var em = ps.emission; em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 55f;
            shape.radius = 0.6f;
            shape.rotation = new Vector3(-60f, 0f, 0f); // up and forward
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = ShipFx.DefaultParticleMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }
    }
}
