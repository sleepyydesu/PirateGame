using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using PirateGame.Combat;

namespace PirateGame.Encounters
{
    /// <summary>
    /// One live hazard: telegraph -> dangerous window -> damage -> cleanup.
    ///
    /// The visual effect is never the authority for damage. Every hit is resolved by an explicit
    /// physics overlap against the configured victim layers, following the same contract the
    /// project already uses in BossGroundBurst (NonAlloc buffer, GetComponentInParent&lt;IDamageable&gt;,
    /// optional line-of-sight, DamageInfo with HasImpactOrigin).
    ///
    /// All of this instance's internal timing uses unscaled time so a hit-stop or a zero timeScale
    /// can never leave an attack running forever.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HazardAttackInstance : MonoBehaviour
    {
        private const int BufferSize = 64;
        private const int OutlineSegments = 64;

        private HazardAttackDefinition definition;
        private GameObject owner;
        private LayerMask victims;
        private LayerMask blocking;
        private bool respectLineOfSight;
        private Action<HazardAttackInstance> onFinished;

        private readonly Collider[] buffer = new Collider[BufferSize];
        private readonly Dictionary<IDamageable, float> nextHitTime = new Dictionary<IDamageable, float>();
        private readonly List<GameObject> trackedVisuals = new List<GameObject>();
        private readonly List<LineRenderer> outlines = new List<LineRenderer>();

        private AudioSource audioSource;
        private Vector3 center;
        private Quaternion rotation;
        private GameObject liveVisual;
        private GameObject warningVisual;
        private float spinAngle;
        private bool stopped;

        public bool Finished { get; private set; }
        public string AttackName => definition != null ? definition.attackName : "Hazard";
        public Vector3 Center => center;

        /// <summary>Creates the hazard object and starts its lifecycle immediately.</summary>
        public static HazardAttackInstance Spawn(
            HazardAttackDefinition definition,
            Vector3 center,
            Quaternion rotation,
            GameObject owner,
            LayerMask victims,
            LayerMask blocking,
            bool respectLineOfSight,
            Action<HazardAttackInstance> onFinished)
        {
            var host = new GameObject("Hazard - " + (definition != null ? definition.attackName : "Attack"));
            host.transform.SetPositionAndRotation(center, rotation);

            HazardAttackInstance instance = host.AddComponent<HazardAttackInstance>();
            instance.Begin(definition, center, rotation, owner, victims, blocking, respectLineOfSight, onFinished);
            return instance;
        }

        private void Begin(
            HazardAttackDefinition def,
            Vector3 spawnCenter,
            Quaternion spawnRotation,
            GameObject attackOwner,
            LayerMask victimMask,
            LayerMask blockingMask,
            bool lineOfSight,
            Action<HazardAttackInstance> finished)
        {
            definition = def;
            center = spawnCenter;
            rotation = spawnRotation;
            owner = attackOwner;
            victims = victimMask;
            blocking = blockingMask;
            respectLineOfSight = lineOfSight;
            onFinished = finished;

            if (definition == null)
            {
                Finish();
                return;
            }

            StartCoroutine(Run());
        }

        // ------------------------------------------------------------------ lifecycle

        private IEnumerator Run()
        {
            float warning = Mathf.Max(0f, definition.warningSeconds);

            // Telegraph. The outline draws the true damage footprint, so the danger is readable
            // even when no warning prefab is assigned.
            if (definition.drawWarningOutline)
                BuildOutlines(definition.warningOutlineColor);

            if (definition.warningVfxPrefab != null)
                warningVisual = SpawnVisual(definition.warningVfxPrefab, 0.5f);

            PlayOneShot(definition.warningSound, definition.warningVolume);

            float warningEnd = Time.unscaledTime + warning;
            while (!stopped && Time.unscaledTime < warningEnd)
                yield return null;

            if (stopped)
            {
                Finish();
                yield break;
            }

            // Become dangerous.
            if (warningVisual != null)
            {
                Destroy(warningVisual);
                warningVisual = null;
            }

            foreach (LineRenderer line in outlines)
                if (line != null)
                    line.enabled = false;

            if (definition.vfxPrefab != null)
                liveVisual = SpawnVisual(definition.vfxPrefab, 1f);

            if (definition.impactVfxPrefab != null)
            {
                GameObject impact = SpawnVisual(definition.impactVfxPrefab, 1f);
                if (impact != null)
                    Release(impact);
            }

            PlayOneShot(definition.impactSound, definition.impactVolume);

            // Tick damage over the active window on unscaled time.
            float activeEnd = Time.unscaledTime + Mathf.Max(0.01f, definition.activeSeconds);
            nextHitTime.Clear();
            ApplyDamage();

            while (!stopped && Time.unscaledTime < activeEnd)
            {
                if (liveVisual != null && definition.spinVfx && definition.spinDegreesPerSecond != 0f)
                {
                    spinAngle += definition.spinDegreesPerSecond * Time.unscaledDeltaTime;
                    liveVisual.transform.rotation = rotation * Quaternion.Euler(definition.vfxEulerOffset) *
                                                    Quaternion.Euler(0f, spinAngle, 0f);
                }

                ApplyDamage();
                yield return null;
            }

            Finish();
        }

        /// <summary>Stops the hazard immediately. Safe to call more than once.</summary>
        public void StopNow()
        {
            if (stopped)
                return;

            stopped = true;
            StopAllCoroutines();
            Finish();
        }

        private void Finish()
        {
            if (Finished)
                return;

            Finished = true;

            foreach (LineRenderer line in outlines)
                if (line != null)
                    Destroy(line.gameObject);

            outlines.Clear();

            if (warningVisual != null)
            {
                Destroy(warningVisual);
                warningVisual = null;
            }

            // Let the live effect play out, then remove it. Detached so it survives this object.
            foreach (GameObject visual in trackedVisuals)
                if (visual != null)
                    Release(visual);

            trackedVisuals.Clear();
            liveVisual = null;

            Action<HazardAttackInstance> callback = onFinished;
            onFinished = null;
            callback?.Invoke(this);

            Destroy(gameObject);
        }

        private void Release(GameObject visual)
        {
            if (visual == null)
                return;

            foreach (ParticleSystem particles in visual.GetComponentsInChildren<ParticleSystem>(true))
                particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            Destroy(visual, Mathf.Max(0.05f, definition.vfxExtraLifetime));
        }

        // ------------------------------------------------------------------ damage

        private void ApplyDamage()
        {
            if (definition == null || definition.damage <= 0f)
                return;

            int count = OverlapShape();

            Collider[] contacts = buffer;
            if (count == buffer.Length)
            {
                // The NonAlloc buffer saturated; take the exact (allocating) answer once.
                contacts = OverlapShapeAlloc();
                count = contacts.Length;
            }

            for (int i = 0; i < count; i++)
            {
                Collider col = contacts[i];

                if (col == null)
                    continue;

                if (owner != null && col.transform.IsChildOf(owner.transform))
                    continue;

                IDamageable receiver = col.GetComponentInParent<IDamageable>();

                if (receiver == null || receiver.IsDead)
                    continue;

                if (!WithinShape(col))
                    continue;

                if (respectLineOfSight &&
                    Physics.Linecast(
                        center + Vector3.up * 0.15f,
                        col.bounds.center,
                        blocking,
                        QueryTriggerInteraction.Ignore))
                {
                    continue;
                }

                float now = Time.unscaledTime;

                if (nextHitTime.TryGetValue(receiver, out float allowedAt) && now < allowedAt)
                    continue;

                nextHitTime[receiver] = definition.damageMode == HazardDamageMode.OneTime
                    ? float.PositiveInfinity
                    : now + Mathf.Max(0.05f, definition.damageInterval);

                receiver.TakeDamage(BuildDamageInfo(col));
            }
        }

        private DamageInfo BuildDamageInfo(Collider col)
        {
            Vector3 contact = col.ClosestPoint(center);

            DamageInfo info = new DamageInfo(
                definition.damage,
                owner,
                contact,
                definition.hitReaction,
                definition.hitReactionMode);

            info.HasImpactOrigin = true;
            info.ImpactOrigin = center;

            if (definition.knockbackDistance > 0f)
            {
                Vector3 away = col.bounds.center - center;
                away.y = 0f;

                if (away.sqrMagnitude < 0.0001f)
                    away = rotation * Vector3.forward;

                info.KnockbackDirection = away.normalized;
                info.KnockbackDistance = definition.knockbackDistance;
                info.KnockbackSeconds = Mathf.Max(0.05f, definition.knockbackSeconds);
            }

            return info;
        }

        private int OverlapShape()
        {
            switch (definition.shape)
            {
                case HazardShape.Box:
                    return Physics.OverlapBoxNonAlloc(
                        center, HalfExtents(), buffer, rotation, victims, QueryTriggerInteraction.Collide);

                case HazardShape.Capsule:
                {
                    Vector3 up = rotation * Vector3.up;
                    float half = Mathf.Max(0f, definition.capsuleLength * 0.5f - definition.capsuleRadius);
                    return Physics.OverlapCapsuleNonAlloc(
                        center - up * half, center + up * half, definition.capsuleRadius,
                        buffer, victims, QueryTriggerInteraction.Collide);
                }

                case HazardShape.Cylinder:
                    // Unity has no cylinder overlap. Use the cylinder's bounding box as the broad
                    // phase; WithinShape then applies the radial test horizontally and Box Height
                    // vertically, so a tall column is covered all the way up.
                    return Physics.OverlapBoxNonAlloc(
                        center, CylinderHalfExtents(), buffer, rotation, victims, QueryTriggerInteraction.Collide);

                default:
                    return Physics.OverlapSphereNonAlloc(
                        center, definition.radius, buffer, victims, QueryTriggerInteraction.Collide);
            }
        }

        private Collider[] OverlapShapeAlloc()
        {
            switch (definition.shape)
            {
                case HazardShape.Box:
                    return Physics.OverlapBox(center, HalfExtents(), rotation, victims, QueryTriggerInteraction.Collide);

                case HazardShape.Capsule:
                {
                    Vector3 up = rotation * Vector3.up;
                    float half = Mathf.Max(0f, definition.capsuleLength * 0.5f - definition.capsuleRadius);
                    return Physics.OverlapCapsule(center - up * half, center + up * half, definition.capsuleRadius,
                        victims, QueryTriggerInteraction.Collide);
                }

                case HazardShape.Cylinder:
                    return Physics.OverlapBox(center, CylinderHalfExtents(), rotation, victims,
                        QueryTriggerInteraction.Collide);

                default:
                    return Physics.OverlapSphere(center, definition.radius, victims, QueryTriggerInteraction.Collide);
            }
        }

        private Vector3 HalfExtents()
        {
            return new Vector3(
                Mathf.Max(0.05f, definition.boxWidth) * 0.5f,
                Mathf.Max(0.05f, definition.boxHeight) * 0.5f,
                Mathf.Max(0.05f, definition.boxLength) * 0.5f);
        }

        private Vector3 CylinderHalfExtents()
        {
            float r = Mathf.Max(0.05f, definition.radius);
            return new Vector3(r, Mathf.Max(0.05f, definition.boxHeight) * 0.5f, r);
        }

        /// <summary>
        /// Tightens the broad-phase answer so the damage footprint matches the visible danger zone:
        /// the collider's closest point must lie inside the shape, and the vertical span must be close.
        /// </summary>
        private bool WithinShape(Collider col)
        {
            Vector3 closest = col.ClosestPoint(center);
            Vector3 offset = closest - center;

            if (Mathf.Abs(offset.y) > VerticalHalfSpan() + Mathf.Max(0f, definition.verticalTolerance))
                return false;

            offset.y = 0f;

            switch (definition.shape)
            {
                case HazardShape.Box:
                    return Mathf.Abs(offset.x) <= definition.boxWidth * 0.5f + 0.05f &&
                           Mathf.Abs(offset.z) <= definition.boxLength * 0.5f + 0.05f;

                case HazardShape.Capsule:
                    return offset.magnitude <= definition.capsuleRadius + 0.05f;

                default:
                    return offset.sqrMagnitude <=
                           (definition.radius + 0.05f) * (definition.radius + 0.05f);
            }
        }

        private float VerticalHalfSpan()
        {
            switch (definition.shape)
            {
                case HazardShape.Box:
                case HazardShape.Cylinder:
                    return definition.boxHeight * 0.5f;

                case HazardShape.Capsule:
                    return definition.capsuleLength * 0.5f;

                default:
                    return definition.radius;
            }
        }

        // ------------------------------------------------------------------ presentation

        private GameObject SpawnVisual(GameObject prefab, float scaleFactor)
        {
            // Spawned unparented so an encounter anchor with a non-unit scale (the treasure is
            // scaled x16) cannot distort the effect, and so the effect can outlive this object.
            GameObject visual = Instantiate(
                prefab,
                center,
                rotation * Quaternion.Euler(definition.vfxEulerOffset));

            visual.transform.localScale = Vector3.Scale(
                prefab.transform.localScale,
                definition.vfxScale * Mathf.Max(0.01f, scaleFactor));

            foreach (ParticleSystem particles in visual.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = particles.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                particles.Play(true);
            }

            trackedVisuals.Add(visual);
            return visual;
        }

        private void PlayOneShot(AudioClip clip, float volume)
        {
            if (clip == null || volume <= 0f)
                return;

            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.playOnAwake = false;
                audioSource.spatialBlend = 1f;
                audioSource.rolloffMode = AudioRolloffMode.Linear;
                audioSource.minDistance = 4f;
                audioSource.maxDistance = 60f;
                audioSource.dopplerLevel = 0f;
            }

            audioSource.PlayOneShot(clip, Mathf.Clamp01(volume));
        }

        /// <summary>
        /// Draws the true damage footprint as a ground outline. This is the telegraph of last
        /// resort and needs no prefab or material asset - Sprites/Default ships with URP.
        /// </summary>
        private void BuildOutlines(Color color)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
                return;

            var material = new Material(shader) { hideFlags = HideFlags.DontSave };

            float y = center.y + 0.06f;

            switch (definition.shape)
            {
                case HazardShape.Box:
                    AddRectOutline(material, color, y,
                        definition.boxWidth * 0.5f, definition.boxLength * 0.5f);
                    break;

                case HazardShape.Capsule:
                {
                    Vector3 up = rotation * Vector3.up;
                    Vector3 a = center - up * Mathf.Max(0f, definition.capsuleLength * 0.5f - definition.capsuleRadius);
                    AddCircleOutline(material, color, new Vector3(a.x, y, a.z), definition.capsuleRadius);
                    AddCircleOutline(material, color, new Vector3(center.x, y, center.z), definition.capsuleRadius);
                    break;
                }

                default:
                    AddCircleOutline(material, color, new Vector3(center.x, y, center.z), definition.radius);
                    break;
            }
        }

        private void AddCircleOutline(Material material, Color color, Vector3 origin, float radius)
        {
            Vector3[] points = new Vector3[OutlineSegments + 1];

            for (int i = 0; i <= OutlineSegments; i++)
            {
                float angle = (i / (float)OutlineSegments) * Mathf.PI * 2f;
                points[i] = origin + new Vector3(
                    Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            }

            AddOutline(material, color, points);
        }

        private void AddRectOutline(Material material, Color color, float y, float halfWidth, float halfLength)
        {
            Vector3[] points = new Vector3[5];

            Vector3[] corners =
            {
                new Vector3(-halfWidth, 0f, -halfLength),
                new Vector3(-halfWidth, 0f, halfLength),
                new Vector3(halfWidth, 0f, halfLength),
                new Vector3(halfWidth, 0f, -halfLength)
            };

            for (int i = 0; i < 4; i++)
                points[i] = center + rotation * corners[i] + Vector3.up * (y - center.y);

            points[4] = points[0];
            AddOutline(material, color, points);
        }

        private void AddOutline(Material material, Color color, Vector3[] points)
        {
            GameObject host = new GameObject("Hazard Outline");
            host.transform.SetParent(transform, false);

            LineRenderer line = host.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.loop = false;
            line.material = material;
            line.startColor = color;
            line.endColor = color;
            line.startWidth = 0.22f;
            line.endWidth = 0.22f;
            line.numCornerVertices = 2;
            line.numCapVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.positionCount = points.Length;
            line.SetPositions(points);

            outlines.Add(line);
        }
    }
}
