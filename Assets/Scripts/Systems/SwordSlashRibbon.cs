using System;
using UnityEngine;
using UnityEngine.Rendering;

[Serializable]
public sealed class SlashTrailProfile
{
    [ColorUsage(true, true)] public Color color = new Color(.72f, .92f, 1f, 1f);
    [Tooltip("Thickness of the slash band, in world units.")]
    [Min(.001f)] public float width = .18f;
    [Min(.01f)] public float lifetime = .16f;
    [Min(.001f)] public float sampleDistance = .015f;
    [Range(8, 96)] public int maxSamples = 48;
    [Min(.01f)] public float bladeWidthMultiplier = 1f;
    [Range(0f, 1f)] public float midSwingBulge = .2f;
    [Range(.01f, .45f)] public float endTaper = .2f;
    [Tooltip("Bows the crescent sideways, in world units. Sign picks the direction.")]
    [Range(-1.5f, 1.5f)] public float curveBulge = .45f;
    [Min(.05f)] public float maxEmissionTime = 1.2f;
    public bool useUnscaledTime;
    public float uvScrollSpeed;

    public static SlashTrailProfile PlayerDefault() => new SlashTrailProfile {
        color = new Color(.58f, .86f, 1f, 1f), width = .18f, lifetime = .22f,
        sampleDistance = .008f, maxSamples = 96, bladeWidthMultiplier = 1f,
        midSwingBulge = .1f, endTaper = .28f, curveBulge = .45f, maxEmissionTime = .9f
    };

    public static SlashTrailProfile BossDefault() => new SlashTrailProfile {
        color = new Color(1f, .28f, .12f, 1f), width = .2f,
        lifetime = .3f, sampleDistance = .01f, maxSamples = 96,
        bladeWidthMultiplier = 1f, midSwingBulge = .16f,
        endTaper = .24f, curveBulge = .55f, maxEmissionTime = 1.2f
    };
}

/// <summary>Smooth world-space sword slash ribbons with independent fading trails.</summary>
[DisallowMultipleComponent]
public sealed class SwordSlashRibbon : MonoBehaviour
{
    [Header("Material")]
    [SerializeField] Material ribbonMaterial;
    [SerializeField] SlashTrailProfile defaultProfile;
    [Tooltip("Optional shared profile asset. Takes priority over the inline profile above.")]
    [SerializeField] SlashTrailProfileAsset profileAsset;
    [SerializeField, Range(1, 8)] int initialPoolSize = 3;
    [SerializeField, Range(8, 96)] int poolMaxSamples = 72;
    [SerializeField] string shaderName = "PirateGame/Procedural Slash Additive";
    [SerializeField, Range(2, 6)] int subdivisionsPerSample = 4;

    sealed class Slot
    {
        public GameObject go;
        public Mesh mesh;
        public MeshRenderer renderer;
        public Vector3[] bases, tips, vertices;
        public Vector3[] smoothBases, smoothTips;
        public Vector2[] uvs;
        public Color[] colors;
        public int[] triangles;
        public float[] times;
        public int count;
        public bool emitting, occupied;
        public float startedAt, endedAt, lastEmitAt;
        public Transform bladeBase, bladeTip;
        public SlashTrailProfile profile;
    }

    Slot[] slots;
    /// <summary>1-2-1 low-pass passes applied to the sampled path before it is lofted.</summary>
    const int PathSmoothingPasses = 2;
    Material runtimeMaterial;
    MaterialPropertyBlock block;
    Transform configuredBase, configuredTip;
    SlashTrailProfile configuredProfile;
    public event Action<Vector3> BladeImpactPoint;

    void Awake()
    {
        if (profileAsset != null) defaultProfile = profileAsset.Profile;
        if (defaultProfile == null) defaultProfile = SlashTrailProfile.PlayerDefault();
        EnsureMaterial();
        EnsurePool(Mathf.Max(1, initialPoolSize));
    }

    // Legacy API used by EquipmentSystem.
    public void Configure(Transform baseTransform, Transform tipTransform, Material material,
        Color color, float trailDuration, float sampleDistance, float widthMultiplier, int maximumSamples)
    {
        configuredBase = baseTransform;
        configuredTip = tipTransform;
        if (material != null) ribbonMaterial = material;
        configuredProfile = new SlashTrailProfile {
            color = color, lifetime = Mathf.Max(.01f, trailDuration),
            sampleDistance = Mathf.Max(.001f, sampleDistance),
            maxSamples = Mathf.Clamp(maximumSamples, 8, 96),
            bladeWidthMultiplier = 1f,
            // widthMultiplier is the trail's thickness in world units (EquipmentSystem's
            // slashRibbonBladeWidth), so feed it straight through as the band width.
            width = Mathf.Max(.001f, widthMultiplier),
            midSwingBulge = .25f, endTaper = .2f, curveBulge = .45f, maxEmissionTime = 1.5f
        };
        EnsureMaterial();
        EnsurePool(Mathf.Max(1, initialPoolSize));
    }

    public void ConfigureProfile(Transform baseTransform, Transform tipTransform,
        SlashTrailProfile profile, Material material = null)
    {
        configuredBase = baseTransform;
        configuredTip = tipTransform;
        configuredProfile = profile != null ? profile : defaultProfile;
        if (material != null) ribbonMaterial = material;
        EnsureMaterial();
        EnsurePool(Mathf.Max(1, initialPoolSize));
    }

public void BeginSlash(Transform bladeBase, Transform bladeTip, SlashTrailProfile profile)
    {
        if (bladeBase == null || bladeTip == null)
        {
            Debug.LogWarning($"{name}: BeginSlash needs blade base and tip transforms.", this);
            return;
        }

        // Animation events are broadcast to every component on the GameObject, so a clip
        // that fires 'Begin' reaches both WeaponSlashTrail and this component. One slot per
        // component keeps a single cut from producing two crescents.
        if (slots != null)
        {
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] != null && slots[i].emitting) return;
        }

        EnsureMaterial();
        EnsurePool(Mathf.Max(1, initialPoolSize));
        SlashTrailProfile chosen = profile != null ? profile :
            (configuredProfile != null ? configuredProfile : defaultProfile);
        Slot slot = AcquireSlot();
        if (slot == null) return;

        slot.bladeBase = bladeBase;
        slot.bladeTip = bladeTip;
        slot.profile = chosen;
        slot.count = 0;
        slot.emitting = slot.occupied = true;
        slot.startedAt = Now(chosen);
        slot.endedAt = slot.startedAt;
        slot.lastEmitAt = float.NegativeInfinity;
        slot.mesh.Clear(false);
        slot.renderer.enabled = true;
        slot.go.SetActive(true);
        AddSample(slot, slot.startedAt, true);
    }

    public void EndSlash()
    {
        if (slots == null) return;
        Slot newest = null;
        foreach (Slot s in slots)
            if (s != null && s.occupied && s.emitting &&
                (newest == null || s.startedAt >= newest.startedAt)) newest = s;
        if (newest == null) return;

        float now = Now(newest.profile);
        if (newest.bladeBase != null && newest.bladeTip != null) AddSample(newest, now, true);
        newest.emitting = false;
        newest.endedAt = now;
        newest.bladeBase = newest.bladeTip = null;
    }

    public void SlashStart() => BeginSlash(configuredBase, configuredTip, configuredProfile);
    public void SlashEnd() => EndSlash();
    public void Begin() => SlashStart();
    public void End() => SlashEnd();

    public void NotifyBladeImpact()
    {
        Transform tip = configuredTip;
        if (tip == null && slots != null)
            for (int i = slots.Length - 1; i >= 0; --i)
                if (slots[i] != null && slots[i].bladeTip != null) { tip = slots[i].bladeTip; break; }
        if (tip != null) BladeImpactPoint?.Invoke(tip.position);
    }

    public void CancelAndClear()
    {
        if (slots == null) return;
        foreach (Slot s in slots) ResetSlot(s);
    }

    void LateUpdate()
    {
        if (slots == null) return;
        foreach (Slot s in slots)
        {
            if (s == null || !s.occupied) continue;
            float now = Now(s.profile);

            if (s.emitting)
            {
                if (now - s.startedAt >= s.profile.maxEmissionTime || s.bladeBase == null || s.bladeTip == null)
                {
                    s.emitting = false;
                    s.endedAt = now;
                    s.bladeBase = s.bladeTip = null;
                }
                else TryAddSample(s, now);
            }

            Rebuild(s, now);
            if (!s.emitting && now - s.endedAt >= Mathf.Max(.01f, s.profile.lifetime)) ResetSlot(s);
        }
    }

    void TryAddSample(Slot s, float now)
    {
        if (s.count == 0) { AddSample(s, now, true); return; }
        int last = s.count - 1;
        float moved = Mathf.Max(Vector3.Distance(s.bases[last], s.bladeBase.position),
                                Vector3.Distance(s.tips[last], s.bladeTip.position));
        // Distance-based sampling plus a 90 Hz fallback reduces gaps during quick swings.
        if (moved >= s.profile.sampleDistance || now - s.lastEmitAt >= 1f / 90f)
            AddSample(s, now, false);
    }

    void AddSample(Slot s, float now, bool force)
    {
        if (s.bladeBase == null || s.bladeTip == null) return;
        int capacity = Mathf.Clamp(s.profile.maxSamples, 8, s.bases.Length);
        if (s.count >= capacity)
        {
            Array.Copy(s.bases, 1, s.bases, 0, capacity - 1);
            Array.Copy(s.tips, 1, s.tips, 0, capacity - 1);
            Array.Copy(s.times, 1, s.times, 0, capacity - 1);
            s.count = capacity - 1;
        }

        Vector3 b = s.bladeBase.position, t = s.bladeTip.position;
        // A blade transform that has been driven non-finite (NaN bone, killed rig, bad
        // root motion) would poison every subsequent sample and vertex. Reject it here so
        // the corruption never enters the trail at all.
        if (!IsFinite(b) || !IsFinite(t)) return;
        if (!force && s.count > 0 &&
            Vector3.Distance(s.bases[s.count - 1], b) < .0001f &&
            Vector3.Distance(s.tips[s.count - 1], t) < .0001f) return;

        // Store the true blade positions. The band's thickness is applied when the mesh
        // is built, so the recorded sweep is never distorted by the width setting.
        s.bases[s.count] = b;
        s.tips[s.count] = t;
        s.times[s.count] = now;
        s.count++;
        s.lastEmitAt = now;
    }

    void Rebuild(Slot s, float now)
    {
        if (s.count < 2) { s.mesh.Clear(false); return; }

        int steps = Mathf.Max(2, subdivisionsPerSample);
        int pairs = (s.count - 1) * steps + 1;
        int vertexCount = pairs * 2;
        int triangleCount = (pairs - 1) * 12;
        float life = Mathf.Max(.01f, s.profile.lifetime);

        float edge = Mathf.Clamp(s.profile.endTaper, .01f, .45f);
        int last = s.count - 1;
        // World-unit thickness of the band, independent of the weapon's length.
        float bandWidth = Mathf.Max(.001f, s.profile.width * s.profile.bladeWidthMultiplier);

        // Samples arrive once per frame and therefore carry the rig's per-frame jitter, so a
        // curve threaded straight through them reproduces that jitter - which is what reads
        // as a zigzag rather than a smooth arc. Low-pass the path first, pinning both ends
        // so the crescent still starts and finishes on the recorded blade positions.
        SmoothPath(s.bases, s.smoothBases, s.count, PathSmoothingPasses);
        SmoothPath(s.tips, s.smoothTips, s.count, PathSmoothingPasses);

        // Bow along whichever side the path already curves, so a positive curveBulge always
        // DEEPENS the crescent instead of flattening it. The direction is the perpendicular
        // offset of the middle sample from the chord; a dead-straight stroke falls back to
        // the averaged blade axis, which is the other in-plane perpendicular.
        Vector3 chord = s.smoothBases[last] - s.smoothBases[0];
        Vector3 bulgeDir = Vector3.zero;
        if (chord.sqrMagnitude > 1e-8f)
        {
            Vector3 chordDir = chord.normalized;
            Vector3 toMid = s.smoothBases[s.count / 2] - s.smoothBases[0];
            bulgeDir = toMid - chordDir * Vector3.Dot(toMid, chordDir);
        }
        if (bulgeDir.sqrMagnitude < 1e-8f)
        {
            for (int k = 0; k < s.count; k++)
            {
                Vector3 blade = s.smoothTips[k] - s.smoothBases[k];
                float bladeLen = blade.magnitude;
                if (bladeLen > 1e-5f) bulgeDir += blade / bladeLen;
            }
            if (chord.sqrMagnitude > 1e-8f)
            {
                Vector3 chordDir = chord.normalized;
                bulgeDir -= chordDir * Vector3.Dot(bulgeDir, chordDir);
            }
        }
        bulgeDir = bulgeDir.sqrMagnitude > 1e-8f ? bulgeDir.normalized : Vector3.zero;

        // Loft the crescent along the swept path of the blade POINT (SwordTrailPoint, the
        // far end 0.70 from the hand) - the outermost path the swing produces, and the one
        // that reads as the sword's curve. Give it a thin tunable thickness across the
        // blade axis so the band always lies in the swing plane. The centripetal Catmull-Rom
        // in Curve fills the gaps between samples, and subdivisionsPerSample subdivides it.
        for (int i = 0; i < pairs; i++)
        {
            float f = i / (float)steps;                          // continuous sample index
            int seg = Mathf.Min(Mathf.FloorToInt(f), last - 1);
            float lt = f - seg;

            Vector3 basePt = Curve(GetBase(s, seg - 1), GetBase(s, seg),
                                   GetBase(s, seg + 1), GetBase(s, seg + 2), lt);
            Vector3 tipPt = Curve(GetTip(s, seg - 1), GetTip(s, seg),
                                  GetTip(s, seg + 1), GetTip(s, seg + 2), lt);

            float u = pairs > 1 ? i / (float)(pairs - 1) : 0f;

            // taper and bulge now only modulate the width the blade already gives us.
            float taper = Mathf.Clamp01(Mathf.Min(u / edge, (1f - u) / edge));
            taper *= taper * (3f - 2f * taper);
            float bulge = 1f + s.profile.midSwingBulge * Mathf.Sin(u * Mathf.PI);
            float wide = taper * bulge;

            Vector3 spine = basePt + bulgeDir * (s.profile.curveBulge * Mathf.Sin(u * Mathf.PI));
            Vector3 axis = tipPt - basePt;
            float axisLen = axis.magnitude;
            axis = axisLen > 1e-5f ? axis / axisLen : Vector3.up;
            Vector3 halfVec = axis * (bandWidth * .5f * wide);

            int v = i * 2;
            s.vertices[v] = spine - halfVec;
            s.vertices[v + 1] = spine + halfVec;
            s.uvs[v] = new Vector2(u, 0f);
            s.uvs[v + 1] = new Vector2(u, 1f);

            // Age fade across the actual samples, interpolated between neighbours so the
            // tail dissolves smoothly instead of stepping once per recorded sample.
            float ageA = Mathf.Max(0f, now - s.times[seg]);
            float ageB = Mathf.Max(0f, now - s.times[Mathf.Min(seg + 1, last)]);
            float age = Mathf.Lerp(ageA, ageB, lt);
            float ageFade = 1f - Mathf.Clamp01(age / life);
            Color c = s.profile.color;
            c.a *= ageFade * ageFade;
            s.colors[v] = s.colors[v + 1] = c;
        }

        int tr = 0;
        for (int i = 0; i < pairs - 1; i++)
        {
            int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
            s.triangles[tr++] = a; s.triangles[tr++] = c; s.triangles[tr++] = b;
            s.triangles[tr++] = b; s.triangles[tr++] = c; s.triangles[tr++] = d;
            s.triangles[tr++] = b; s.triangles[tr++] = c; s.triangles[tr++] = a;
            s.triangles[tr++] = d; s.triangles[tr++] = c; s.triangles[tr++] = b;
        }

        // Final gate: never hand Unity a vertex buffer containing NaN or infinity.
        if (!VerticesAreFinite(s.vertices, vertexCount)) { s.mesh.Clear(false); return; }

        s.mesh.Clear(false);
        s.mesh.SetVertices(s.vertices, 0, vertexCount);
        s.mesh.SetUVs(0, s.uvs, 0, vertexCount);
        s.mesh.SetColors(s.colors, 0, vertexCount);
        s.mesh.SetTriangles(s.triangles, 0, triangleCount, 0, false);
        s.mesh.RecalculateBounds();

        if (block == null) block = new MaterialPropertyBlock();
        s.renderer.GetPropertyBlock(block);
        block.SetFloat("_UVScrollSpeed", s.profile.uvScrollSpeed);
        s.renderer.SetPropertyBlock(block);
    }

    /// <summary>
    /// Centripetal Catmull-Rom (Barry-Goldman, alpha = 0.5) through four samples. Passes
    /// exactly through p1 at t=0 and p2 at t=1, which is what lets the lofted crescent sit on
    /// the recorded blade positions. Centripetal knot spacing is used instead of the uniform
    /// form because frame-rate sampling produces unevenly spaced points, and the uniform form
    /// overshoots and folds into cusps on those - visible as sharp kinks along the arc.
    /// </summary>
    static Vector3 Curve(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        // Clamped neighbours at either end of the sample list can coincide with their
        // neighbour, giving a zero-length knot span that the recursion would divide by.
        float k0 = Mathf.Max(Mathf.Sqrt(Vector3.Distance(p0, p1)), 1e-4f);
        float k1 = Mathf.Max(Mathf.Sqrt(Vector3.Distance(p1, p2)), 1e-4f);
        float k2 = Mathf.Max(Mathf.Sqrt(Vector3.Distance(p2, p3)), 1e-4f);

        float t0 = 0f, t1 = k0, t2 = t1 + k1, t3 = t2 + k2;
        float u = Mathf.Lerp(t1, t2, t);

        Vector3 a1 = (t1 - u) / (t1 - t0) * p0 + (u - t0) / (t1 - t0) * p1;
        Vector3 a2 = (t2 - u) / (t2 - t1) * p1 + (u - t1) / (t2 - t1) * p2;
        Vector3 a3 = (t3 - u) / (t3 - t2) * p2 + (u - t2) / (t3 - t2) * p3;
        Vector3 b1 = (t2 - u) / (t2 - t0) * a1 + (u - t0) / (t2 - t0) * a2;
        Vector3 b2 = (t3 - u) / (t3 - t1) * a2 + (u - t1) / (t3 - t1) * a3;
        return (t2 - u) / (t2 - t1) * b1 + (u - t1) / (t2 - t1) * b2;
    }

    /// <summary>
    /// 1-2-1 low-pass over a sampled path with the first and last points pinned. Removes the
    /// frame-to-frame wobble a swing picks up from the rig without shortening or reshaping the
    /// overall arc.
    /// </summary>
    static void SmoothPath(Vector3[] source, Vector3[] target, int count, int passes)
    {
        if (target == null || count <= 0) return;
        Array.Copy(source, target, count);
        if (count < 3) return;

        int limit = Mathf.Min(count - 1, target.Length - 1);
        for (int p = 0; p < passes; p++)
        {
            Vector3 previous = target[0];
            for (int i = 1; i < limit; i++)
            {
                Vector3 current = target[i];
                target[i] = (previous + current * 2f + target[i + 1]) * .25f;
                previous = current;
            }
        }
    }

    static float Now(SlashTrailProfile p) =>
        p != null && p.useUnscaledTime ? Time.unscaledTime : Time.time;

    static Vector3 GetBase(Slot s, int i) => s.smoothBases[Mathf.Clamp(i, 0, s.count - 1)];
    static Vector3 GetTip(Slot s, int i) => s.smoothTips[Mathf.Clamp(i, 0, s.count - 1)];

    static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);



    /// <summary>
    /// Guards the mesh write: a single NaN vertex makes the renderer's world AABB invalid,
    /// which URP reports as 'Invalid AABB a' plus the IsFinite(distanceForSort /
    /// distanceAlongView) assertions while the scene view culls the object.
    /// </summary>
    static bool VerticesAreFinite(Vector3[] vertices, int count)
    {
        int limit = Mathf.Min(count, vertices.Length);
        for (int i = 0; i < limit; i++)
            if (!IsFinite(vertices[i])) return false;
        return true;
    }

    Slot AcquireSlot()
    {
        foreach (Slot s in slots) if (!s.occupied) return s;
        EnsurePool(Mathf.Min(8, slots.Length + 1));
        foreach (Slot s in slots) if (!s.occupied) return s;

        int oldest = -1;
        float oldestTime = float.PositiveInfinity;
        for (int i = 0; i < slots.Length; i++)
            if (!slots[i].emitting && slots[i].endedAt < oldestTime)
            { oldest = i; oldestTime = slots[i].endedAt; }

        if (oldest >= 0) { ResetSlot(slots[oldest]); return slots[oldest]; }
        Debug.LogWarning($"{name}: slash trail pool is full; increase Initial Pool Size.", this);
        return null;
    }

    void EnsurePool(int count)
    {
        if (slots == null) slots = Array.Empty<Slot>();
        count = Mathf.Clamp(count, 1, 8);
        if (slots.Length >= count) return;

        Slot[] expanded = new Slot[count];
        Array.Copy(slots, expanded, slots.Length);
        for (int i = slots.Length; i < expanded.Length; i++) expanded[i] = CreateSlot(i);
        slots = expanded;
        EnsureMaterial();
    }

    Slot CreateSlot(int index)
    {
        int capacity = Mathf.Clamp(poolMaxSamples, 8, 96);
        int pairs = (capacity - 1) * Mathf.Max(2, subdivisionsPerSample) + 1;
        GameObject go = new GameObject($"Pooled Slash Ribbon {index}");
        // Vertices are world-space, so keep the renderer at the world origin.
        go.transform.SetParent(null, false);
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        go.transform.localScale = Vector3.one;

        Mesh mesh = new Mesh { name = $"Slash Ribbon Mesh {index}" };
        mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer r = go.AddComponent<MeshRenderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        r.enabled = false;
        go.SetActive(false);

        return new Slot {
            go = go, mesh = mesh, renderer = r,
            bases = new Vector3[capacity], tips = new Vector3[capacity], times = new float[capacity],
            smoothBases = new Vector3[capacity], smoothTips = new Vector3[capacity],
            vertices = new Vector3[pairs * 2], uvs = new Vector2[pairs * 2],
            colors = new Color[pairs * 2], triangles = new int[(pairs - 1) * 12]
        };
    }

    void EnsureMaterial()
    {
        if (ribbonMaterial == null && runtimeMaterial == null)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) { Debug.LogError($"{name}: no slash shader found.", this); return; }

            runtimeMaterial = new Material(shader) { name = "Runtime Procedural Slash Additive" };
            if (runtimeMaterial.HasProperty("_BaseColor")) runtimeMaterial.SetColor("_BaseColor", Color.white);
            if (runtimeMaterial.HasProperty("_Color")) runtimeMaterial.SetColor("_Color", Color.white);
        }

        Material chosen = ribbonMaterial != null ? ribbonMaterial : runtimeMaterial;
        if (slots != null)
            foreach (Slot s in slots)
                if (s != null && s.renderer != null) s.renderer.sharedMaterial = chosen;
    }

    void ResetSlot(Slot s)
    {
        if (s == null) return;
        s.count = 0;
        s.emitting = s.occupied = false;
        s.bladeBase = s.bladeTip = null;
        s.profile = null;
        if (s.mesh != null) s.mesh.Clear(false);
        if (s.renderer != null) s.renderer.enabled = false;
        if (s.go != null) s.go.SetActive(false);
    }

    void OnDisable() => CancelAndClear();

    void OnDestroy()
    {
        if (slots != null)
            foreach (Slot s in slots)
            {
                if (s == null) continue;
                if (s.mesh != null) Destroy(s.mesh);
                if (s.go != null) Destroy(s.go);
            }
        if (runtimeMaterial != null) Destroy(runtimeMaterial);
    }
}
