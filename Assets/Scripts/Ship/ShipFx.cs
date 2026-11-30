using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// Spawns ship effects from a <see cref="ShipFxSet"/>, falling back to small procedural
    /// particle bursts when a slot is empty — the ship is fully testable without art.
    /// </summary>
    public static class ShipFx
    {
        private static Material lineMat, ballMat, particleMat;
        private static Texture2D softDot;

        public static Material DefaultLineMaterial
        {
            get
            {
                if (lineMat == null) lineMat = new Material(Shader.Find("Sprites/Default")) { name = "ShipLine (runtime)" };
                return lineMat;
            }
        }

        public static Material DefaultBallMaterial
        {
            get
            {
                if (ballMat == null)
                {
                    Shader s = Shader.Find("Universal Render Pipeline/Lit");
                    if (s == null) s = Shader.Find("Standard");
                    ballMat = new Material(s) { name = "Cannonball (runtime)" };
                    ballMat.color = new Color(0.07f, 0.07f, 0.08f);
                    if (ballMat.HasProperty("_Smoothness")) ballMat.SetFloat("_Smoothness", 0.45f);
                    if (ballMat.HasProperty("_Metallic")) ballMat.SetFloat("_Metallic", 0.7f);
                }
                return ballMat;
            }
        }

        public static Material DefaultParticleMaterial
        {
            get
            {
                if (particleMat == null)
                {
                    particleMat = new Material(Shader.Find("Sprites/Default")) { name = "ShipParticle (runtime)" };
                    particleMat.mainTexture = SoftDot;
                }
                return particleMat;
            }
        }

        private static Texture2D SoftDot
        {
            get
            {
                if (softDot != null) return softDot;
                const int n = 64;
                softDot = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "SoftDot", wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = new Vector2(x - n / 2f + 0.5f, y - n / 2f + 0.5f).magnitude / (n / 2f);
                    float a = Mathf.Clamp01(1f - d);
                    softDot.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
                softDot.Apply();
                return softDot;
            }
        }

        /// <summary>Instantiate an effect prefab, auto-destroyed after <paramref name="life"/> seconds (0 = keep).</summary>
        public static GameObject Spawn(GameObject prefab, Vector3 pos, Quaternion rot, float scale, float life, Transform parent = null)
        {
            if (prefab == null) return null;
            GameObject go = Object.Instantiate(prefab, pos, rot, parent);
            go.transform.localScale = prefab.transform.localScale * scale;
            if (life > 0f) Object.Destroy(go, life);
            return go;
        }

        public static void MuzzleBlast(ShipFxSet set, Vector3 pos, Quaternion rot)
        {
            bool any = false;
            if (set != null)
            {
                any |= Spawn(set.muzzleFlash, pos, rot, set.muzzleFlashScale, 3f) != null;
                any |= Spawn(set.muzzleSmoke, pos, rot, set.muzzleSmokeScale, 5f) != null;
            }
            if (any) return;
            Burst(pos, rot, new Color(1f, 0.75f, 0.3f, 1f), 18, 9f, 0.9f, 0.18f, 0f, 18f);
            Burst(pos, rot, new Color(0.75f, 0.75f, 0.72f, 0.7f), 26, 3.5f, 1.8f, 2.2f, -0.05f, 25f);
        }

        public static void WaterSplash(ShipFxSet set, Vector3 pos)
        {
            if (set != null && Spawn(set.waterSplash, pos, Quaternion.identity, set.splashScale, 4f) != null) return;
            Burst(pos, Quaternion.LookRotation(Vector3.up), new Color(0.9f, 0.96f, 1f, 0.85f), 40, 9f, 0.7f, 1.2f, 1.6f, 20f);
            Burst(pos, Quaternion.LookRotation(Vector3.up), new Color(1f, 1f, 1f, 0.5f), 12, 1.5f, 2.5f, 1.6f, 0f, 80f);
        }

        public static void HullImpact(ShipFxSet set, Vector3 pos, Vector3 normal)
        {
            Quaternion rot = normal.sqrMagnitude > 0.01f ? Quaternion.LookRotation(normal) : Quaternion.identity;
            if (set != null && Spawn(set.hullImpact, pos, rot, set.impactScale, 4f) != null) return;
            Burst(pos, rot, new Color(1f, 0.6f, 0.2f, 1f), 20, 7f, 0.6f, 0.35f, 0.3f, 50f);
            Burst(pos, rot, new Color(0.35f, 0.22f, 0.12f, 1f), 18, 6f, 0.25f, 1.1f, 2f, 45f);   // splinters
            Burst(pos, rot, new Color(0.25f, 0.25f, 0.25f, 0.6f), 14, 1.5f, 2f, 2f, -0.05f, 40f);
        }

        public static void LandImpact(ShipFxSet set, Vector3 pos, Vector3 normal)
        {
            Quaternion rot = normal.sqrMagnitude > 0.01f ? Quaternion.LookRotation(normal) : Quaternion.identity;
            GameObject prefab = set != null ? (set.landImpact != null ? set.landImpact : set.hullImpact) : null;
            if (prefab != null && Spawn(prefab, pos, rot, set.impactScale, 4f) != null) return;
            Burst(pos, rot, new Color(0.55f, 0.48f, 0.38f, 0.8f), 30, 5f, 1.2f, 1.4f, 1f, 50f);
        }

        /// <summary>One-shot particle burst. coneAngle in degrees around rot's forward.</summary>
        public static ParticleSystem Burst(Vector3 pos, Quaternion rot, Color color, int count, float speed, float size,
                                           float life, float gravity, float coneAngle)
        {
            var go = new GameObject("ShipFxBurst");
            go.transform.SetPositionAndRotation(pos, rot);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 0.1f;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size * 1.2f);
            main.startColor = color;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(count, 8);
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneAngle;
            shape.radius = 0.15f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.6f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = DefaultParticleMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Emit(count);
            Object.Destroy(go, life + 0.5f);
            return ps;
        }

        /// <summary>A looping emitter (smoke/fire) used when the FX set has no prefab.</summary>
        public static ParticleSystem Loop(Transform parent, Vector3 localPos, Color color, float rate, float speed,
                                          float size, float life, float gravity)
        {
            var go = new GameObject("ShipFxLoop");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.rotation = Quaternion.LookRotation(Vector3.up);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.7f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size);
            main.startColor = color;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            var emission = ps.emission;
            emission.rateOverTime = rate;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.3f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 2f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = DefaultParticleMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }
    }
}
