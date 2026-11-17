using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public enum ArenaState { Calm, Combat, PhaseTwo, Defeated }

[System.Serializable]
public class ArenaMood
{
    [Header("Lights")]
    public float moonIntensity = 0.2f;
    public Color moonColor = new Color(0.353f, 0.498f, 0.659f);
    public float backLightIntensity = 0f;
    public Color backLightColor = new Color(1f, 0.42f, 0.16f);
    [Tooltip("Front fill on the boss so the silhouette stays readable against the backlight.")]
    public float fillIntensity = 3f;
    [Tooltip("Camera-relative fill so the fighter and boss stay readable from the player's viewpoint.")]
    public float cameraFillIntensity = 0f;
    public Color cameraFillColor = new Color(0.7f, 0.78f, 0.9f);

    [Header("Fog and ambient")]
    public Color fogColor = new Color(0.055f, 0.1f, 0.14f);
    public float fogDensity = 0.01f;
    public float ambientIntensity = 1f;
    [Tooltip("Ambient sky colour. Equator is derived at 3x and ground at 0.38x to keep the trilight ramp coherent.")]
    public Color ambientColor = new Color(0.086f, 0.165f, 0.267f);

    [Header("Sky")]
    public Color skyTint = new Color(0.043f, 0.082f, 0.133f);
    public float skyExposure = 0.4f;

    [Header("Post-processing")]
    public float postExposure = -0.3f;
    public float contrast = 0f;
    public float saturation = 0f;
    public float bloomIntensity = 0.8f;
    public Color bloomTint = Color.white;
    public float bloomThreshold = 0.9f;
    public float vignetteIntensity = 0.3f;
    public Color vignetteColor = Color.black;
    public float vignetteSmoothness = 0.4f;
    public Color splitShadows = new Color(0.227f, 0.373f, 0.471f);
    public Color splitHighlights = new Color(1f, 0.69f, 0.439f);
    [Range(-100f, 100f)] public float splitBalance = 0f;
    public float chromaticAberration = 0f;
    public float filmGrain = 0f;

    [Header("Eclipse and particles")]
    [ColorUsage(false, true)] public Color eclipseColor = new Color(1f, 0.42f, 0.16f);
    public float eclipseGlow = 0f;
    public float mistRate = 4f;
    public float emberRate = 5f;

    [Header("Lightning")]
    [Tooltip("Average lightning strikes per minute in this mood. 0 disables lightning for the mood.")]
    public float lightningRate = 0f;
    [Tooltip("Multiplies the brightness of every strike while this mood is active.")]
    public float lightningIntensity = 1f;

    public ArenaMood Clone() { return (ArenaMood)MemberwiseClone(); }
}

public class ArenaAtmosphereController : MonoBehaviour
{
    [Header("Scene references")]
    [SerializeField] private Light moonLight;
    [SerializeField] private Light backLight;
    [SerializeField] private Light fillLight;
    [Tooltip("Optional camera-relative fill light. Created at runtime on the main camera when left empty.")]
    [SerializeField] private Light cameraFill;
    [SerializeField] private Volume volume;
    [SerializeField] private Renderer eclipseGlowRenderer;
    [SerializeField] private ParticleSystem mistParticles;
    [SerializeField] private ParticleSystem emberParticles;

    [Header("Fight hooks (optional, wired automatically)")]
    [Tooltip("Boss health. First damage starts the fight, death plays the defeat mood.")]
    [SerializeField] private PirateGame.Combat.Health bossHealth;
    [Tooltip("Boss AI. Its phase transition drives the phase-two mood.")]
    [SerializeField] private PirateGame.Enemies.BossAI bossAI;
    [Tooltip("Camera shake used to punctuate the intro, phase change and defeat.")]
    [SerializeField] private CameraShake cameraShake;

    [Header("Transition times (seconds)")]
    [SerializeField] private float introDuration = 3f;
    [SerializeField] private float phaseTwoDuration = 2f;
    [SerializeField] private float defeatDuration = 4f;
    [SerializeField] private float calmDuration = 2f;
    [Tooltip("How long the arena grade takes to arrive when the player first walks in. The blend starts from whatever the scene already looks like, so the lights dim instead of snapping off.")]
    [SerializeField] private float activationFadeDuration = 3.5f;
    [Tooltip("How long the scene takes to return to its own lighting when the player leaves the arena.")]
    [SerializeField] private float exitFadeDuration = 2.5f;

    [Header("Timing")]
    [Tooltip("Run transitions on unscaled time so hit-stop and slow motion never stall the mood.")]
    [SerializeField] private bool useUnscaledTime = true;

    [Header("Reuse")]
    [Tooltip("Fill any unassigned scene reference from the scene this component wakes up in, so it can be dropped into a new scene without manual wiring.")]
    [SerializeField] private bool autoResolveReferences = true;

    [Header("Flash")]
    [SerializeField] private Color lightningColor = new Color(0.72f, 0.85f, 1f);
    [Tooltip("Extra sky exposure added by a full-strength strike. This is what reads as the flash in the sky.")]
    [SerializeField] private float lightningSkyBoost = 1.6f;

    [Header("Periodic lightning")]
    [Tooltip("Strike on its own timer. The cadence comes from the active mood's lightningRate.")]
    [SerializeField] private bool periodicLightning = true;
    [Tooltip("Random multiplier applied to the gap between strikes, so the rhythm never sounds mechanical.")]
    [SerializeField] private Vector2 lightningGapJitter = new Vector2(0.55f, 1.7f);
    [Tooltip("Brightness range of one strike, before the mood's lightningIntensity multiplier.")]
    [SerializeField] private Vector2 lightningPeakRange = new Vector2(1.6f, 4.2f);
    [Tooltip("How long one strike lasts, in seconds.")]
    [SerializeField] private Vector2 lightningDurationRange = new Vector2(0.14f, 0.34f);
    [Tooltip("Camera shake amplitude range per strike. Leave both at 0 to keep lightning purely visual.")]
    [SerializeField] private Vector2 lightningShakeRange = new Vector2(0.04f, 0.16f);

    [Header("Moods")]
    [SerializeField] private ArenaMood calm = new ArenaMood
    {
        moonIntensity = 0.55f, moonColor = new Color(0.46f, 0.58f, 0.72f),
        backLightIntensity = 0f, fillIntensity = 4f,
        cameraFillIntensity = 7f, cameraFillColor = new Color(0.72f, 0.80f, 0.95f),
        fogColor = new Color(0.1f, 0.15f, 0.2f), fogDensity = 0.009f, ambientIntensity = 1.4f,
        ambientColor = new Color(0.13f, 0.21f, 0.33f),
        skyTint = new Color(0.09f, 0.14f, 0.21f), skyExposure = 0.65f,
        postExposure = 0.3f, contrast = 0f, saturation = 0f,
        bloomIntensity = 0.65f, bloomTint = Color.white, bloomThreshold = 0.95f,
        vignetteIntensity = 0.16f, vignetteColor = Color.black, vignetteSmoothness = 0.55f,
        splitShadows = new Color(0.227f, 0.373f, 0.471f), splitHighlights = new Color(1f, 0.69f, 0.439f),
        splitBalance = 0f, chromaticAberration = 0.02f, filmGrain = 0.05f,
        eclipseColor = new Color(1f, 0.42f, 0.16f),
        eclipseGlow = 1f, mistRate = 4f, emberRate = 6f,
        lightningRate = 0.6f, lightningIntensity = 1f
    };

    [SerializeField] private ArenaMood combat = new ArenaMood
    {
        moonIntensity = 0.65f, moonColor = new Color(0.44f, 0.56f, 0.7f),
        backLightIntensity = 90f, backLightColor = new Color(1f, 0.42f, 0.16f), fillIntensity = 8f,
        cameraFillIntensity = 13f, cameraFillColor = new Color(0.70f, 0.78f, 0.92f),
        fogColor = new Color(0.12f, 0.16f, 0.2f), fogDensity = 0.011f, ambientIntensity = 1.45f,
        ambientColor = new Color(0.13f, 0.21f, 0.31f),
        skyTint = new Color(0.1f, 0.13f, 0.18f), skyExposure = 0.6f,
        postExposure = 0.5f, contrast = 4f, saturation = 6f,
        bloomIntensity = 1.05f, bloomTint = Color.white, bloomThreshold = 0.85f,
        vignetteIntensity = 0.22f, vignetteColor = Color.black, vignetteSmoothness = 0.52f,
        splitShadows = new Color(0.18f, 0.32f, 0.44f), splitHighlights = new Color(1f, 0.72f, 0.46f),
        splitBalance = 0f, chromaticAberration = 0.08f, filmGrain = 0.1f,
        eclipseColor = new Color(1f, 0.42f, 0.16f),
        eclipseGlow = 2.4f, mistRate = 9f, emberRate = 30f,
        lightningRate = 4f, lightningIntensity = 1.1f
    };

    [SerializeField] private ArenaMood phaseTwo = new ArenaMood
    {
        // Key light stays close to neutral so skin and armour keep their own hue in phase two.
        // Everything must stay readable: the mood is carried by hue and contrast, not by crushing the frame.
        moonIntensity = 0.60f, moonColor = new Color(0.66f, 0.62f, 0.64f),
        backLightIntensity = 115f, backLightColor = new Color(1f, 0.34f, 0.14f), fillIntensity = 2f,
        cameraFillIntensity = 20f, cameraFillColor = new Color(0.78f, 0.80f, 0.88f),
        fogColor = new Color(0.17f, 0.08f, 0.058f), fogDensity = 0.005f, ambientIntensity = 1.10f,
        ambientColor = new Color(0.195f, 0.12f, 0.11f),
        skyTint = new Color(0.20f, 0.10f, 0.085f), skyExposure = 0.28f,
        postExposure = 0.20f, contrast = 4f, saturation = 6f,
        bloomIntensity = 1.25f, bloomTint = new Color(1f, 0.86f, 0.78f), bloomThreshold = 0.85f,
        vignetteIntensity = 0.10f, vignetteColor = new Color(0.055f, 0.012f, 0.01f), vignetteSmoothness = 0.50f,
        splitShadows = new Color(0.2f, 0.13f, 0.14f), splitHighlights = new Color(1f, 0.72f, 0.5f),
        splitBalance = -6f, chromaticAberration = 0.08f, filmGrain = 0.1f,
        eclipseColor = new Color(1f, 0.3f, 0.12f),
        eclipseGlow = 3.5f, mistRate = 7f, emberRate = 45f,
        lightningRate = 8f, lightningIntensity = 1.15f
    };

    [SerializeField] private ArenaMood defeated = new ArenaMood
    {
        moonIntensity = 0.6f, moonColor = new Color(0.7f, 0.7f, 0.66f),
        backLightIntensity = 0f, backLightColor = new Color(1f, 0.42f, 0.16f), fillIntensity = 5f,
        cameraFillIntensity = 9f, cameraFillColor = new Color(0.80f, 0.84f, 0.90f),
        fogColor = new Color(0.16f, 0.18f, 0.2f), fogDensity = 0.011f, ambientIntensity = 1.4f,
        ambientColor = new Color(0.2f, 0.23f, 0.26f),
        skyTint = new Color(0.18f, 0.2f, 0.24f), skyExposure = 0.72f,
        postExposure = 0.45f, contrast = 3f, saturation = -8f,
        bloomIntensity = 0.8f, bloomTint = Color.white, bloomThreshold = 0.9f,
        vignetteIntensity = 0.14f, vignetteColor = Color.black, vignetteSmoothness = 0.56f,
        splitShadows = new Color(0.24f, 0.3f, 0.38f), splitHighlights = new Color(0.95f, 0.82f, 0.62f),
        splitBalance = 0f, chromaticAberration = 0f, filmGrain = 0.06f,
        eclipseColor = new Color(1f, 0.42f, 0.16f),
        eclipseGlow = 0.7f, mistRate = 5f, emberRate = 2f,
        lightningRate = 0.5f, lightningIntensity = 0.8f
    };

    private ColorAdjustments colorAdjustments;
    private Bloom bloom;
    private Vignette vignette;
    private SplitToning splitToning;
    private ChromaticAberration chromaticAberration;
    private FilmGrain filmGrain;

    private Material eclipseMaterial;
    private Material skyMaterial;
    private Material skySource;
    private GameObject cameraFillObject;
    private ArenaMood current;
    private ArenaMood held;
    private Coroutine transition;
    private Coroutine flashRoutine;
    private Coroutine exitFade;

    private float flashAmount;
    private float flashPeak;
    private Color flashColor = Color.white;

    private float nextStrikeIn = -1f;
    private float nextCameraFillAttempt;

    private bool fightStarted;
    private ArenaState state = ArenaState.Calm;

    // Everything a mood overwrites, captured once before the first Apply(). Without this the
    // atmosphere can only ever be switched on: disabling it would leave the island with the
    // last mood's fog, lights and post grade instead of the daylight setup it arrived with.
    private bool baselineCaptured;
    private float baseMoonIntensity;
    private Color baseMoonColor;
    private bool baseBackIntensitySet;
    private float baseBackIntensity;
    private Color baseBackColor;
    private bool baseBackEnabled;
    private float baseFillIntensity;
    private bool baseFillEnabled;
    private bool baseFog;
    private Color baseFogColor;
    private float baseFogDensity;
    private float baseAmbientIntensity;
    private Color baseAmbientSky;
    private Color baseAmbientEquator;
    private Color baseAmbientGround;
    private Material baseSkybox;
    private Color baseSkyTint;
    private float baseSkyExposure;
    private float basePostExposure;
    private float baseContrast;
    private float baseSaturation;
    private float baseBloomIntensity;
    private Color baseBloomTint;
    private float baseBloomThreshold;
    private float baseVignetteIntensity;
    private Color baseVignetteColor;
    private float baseVignetteSmoothness;
    private Color baseSplitShadows;
    private Color baseSplitHighlights;
    private float baseSplitBalance;
    private float baseChromaticAberration;
    private float baseFilmGrain;
    private Color baseEclipseColor;
    private float baseMistRate;
    private float baseEmberRate;

    public ArenaState State => state;

    /// <summary>True while the arena grade is blending back out to the scene's own lighting.</summary>
    public bool IsFadingOut { get { return exitFade != null; } }

    // ---------------------------------------------------------------- lifecycle

    private void Awake()
    {
        if (autoResolveReferences) ResolveReferences();

        if (volume != null)
        {
            // volume.profile returns an instance, so the saved profile asset is not modified.
            VolumeProfile profile = volume.profile;
            colorAdjustments = Ensure<ColorAdjustments>(profile);
            bloom = Ensure<Bloom>(profile);
            vignette = Ensure<Vignette>(profile);
            splitToning = Ensure<SplitToning>(profile);
            chromaticAberration = Ensure<ChromaticAberration>(profile);
            filmGrain = Ensure<FilmGrain>(profile);
        }

        if (eclipseGlowRenderer != null)
            eclipseMaterial = eclipseGlowRenderer.material;

        EnsureCameraFill();
        CaptureSkySource();
        CaptureBaseline();

        // Arrive instead of switching: start from the grade the scene is actually using right now and
        // ease into the calm mood, so the island dims over a few seconds rather than snapping to night.
        held = calm.Clone();
        current = CaptureLiveMood();
        GoTo(held, activationFadeDuration);
    }

    private void Update()
    {
        EnsureCameraFill();
        TickLightning(DeltaTime);
    }

    private void OnEnable()
    {
        if (bossHealth != null)
        {
            bossHealth.OnDamaged += HandleBossDamaged;
            bossHealth.OnDeath += HandleBossDeath;
        }

        if (bossAI != null)
            bossAI.onPhaseTransitionStarted.AddListener(HandlePhaseTransition);
    }

    private void OnDisable()
    {
        if (bossHealth != null)
        {
            bossHealth.OnDamaged -= HandleBossDamaged;
            bossHealth.OnDeath -= HandleBossDeath;
        }

        if (bossAI != null)
            bossAI.onPhaseTransitionStarted.RemoveListener(HandlePhaseTransition);

        if (transition != null) { StopCoroutine(transition); transition = null; }
        if (flashRoutine != null) { StopCoroutine(flashRoutine); flashRoutine = null; }
        if (exitFade != null) { StopCoroutine(exitFade); exitFade = null; }
        flashAmount = 0f;

        if (cameraFillObject != null) Destroy(cameraFillObject);
        cameraFillObject = null;
        cameraFill = null;
        nextStrikeIn = -1f;

        // Hand the scene back exactly as it was found. This is what lets the island return to
        // its daylight grade the moment the player leaves the arena.
        RestoreBaseline();
    }

    private void OnDestroy()
    {
        // Instance created in Awake purely so the authored skybox asset is never written to at runtime.
        if (skyMaterial != null)
        {
            if (RenderSettings.skybox == skyMaterial) RenderSettings.skybox = skySource;
            Destroy(skyMaterial);
        }
    }

    // ------------------------------------------------------------ fight hooks

    private void HandleBossDamaged(PirateGame.Combat.DamageInfo info)
    {
        if (fightStarted) return;
        fightStarted = true;

        StartBossIntro();
        FlashLightning(new Color(1f, 0.55f, 0.25f), 2.5f, 0.35f);
        if (cameraShake != null) cameraShake.Shake(0.45f, 2.5f, 0.35f);
    }

    private void HandlePhaseTransition()
    {
        EnterPhaseTwo();
        FlashLightning(phaseTwo.eclipseColor, 4f, 0.5f);
        if (cameraShake != null) cameraShake.Shake(0.9f, 2.2f, 0.6f);
    }

    private void HandleBossDeath()
    {
        BossDefeated();
    }

    // ------------------------- Public methods (safe to call from UnityEvents) --

    public void EnterCalm() { state = ArenaState.Calm; GoTo(calm, calmDuration); }

    /// <summary>
    /// Re-apply the mood the controller is already holding, easing in from the scene's current grade.
    /// Awake only runs on the first activation, so a later re-entry into the arena needs this to put
    /// the mood back. It also cancels a blend back out that the player walked into mid-way.
    /// </summary>
    public void ReapplyCurrentMood()
    {
        if (held == null) held = calm.Clone();

        StopExitFade();

        current = CaptureLiveMood();
        GoTo(held, activationFadeDuration);
    }

    /// <summary>
    /// Blend the scene back to the lighting it had before the arena took over, then switch this root
    /// off. Called by the arena trigger instead of a hard SetActive(false) so leaving the arena does
    /// not snap the island back to daylight.
    /// </summary>
    public void FadeOutAndDeactivate(float seconds)
    {
        if (!isActiveAndEnabled)
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
            return;
        }

        if (transition != null) { StopCoroutine(transition); transition = null; }
        if (exitFade != null) StopCoroutine(exitFade);

        exitFade = StartCoroutine(ExitFadeRoutine(Mathf.Max(0.01f, seconds)));
    }

    private void StopExitFade()
    {
        if (exitFade == null) return;

        StopCoroutine(exitFade);
        exitFade = null;
    }

    public void StartBossIntro() { state = ArenaState.Combat; GoTo(combat, introDuration); }
    public void EnterPhaseTwo() { state = ArenaState.PhaseTwo; GoTo(phaseTwo, phaseTwoDuration); }
    public void BossDefeated() { state = ArenaState.Defeated; GoTo(defeated, defeatDuration); }

    public void FlashLightning() { FlashLightning(lightningColor, 3f, 0.15f); }
    public void FlashLightning(float peakIntensity) { FlashLightning(lightningColor, peakIntensity, 0.15f); }
    public void FlashLightning(float peakIntensity, float seconds) { FlashLightning(lightningColor, peakIntensity, seconds); }

    /// <summary>One strike at a random brightness and length taken from the configured ranges.</summary>
    public void StrikeLightning()
    {
        float peak = RandomRange(lightningPeakRange, 3f);
        float seconds = RandomRange(lightningDurationRange, 0.15f);
        FlashLightning(lightningColor, peak, seconds);

        if (cameraShake == null || lightningShakeRange.y <= 0f) return;
        cameraShake.Shake(RandomRange(lightningShakeRange, 0f), 3f, 0.12f);
    }

    /// <summary>Turn the automatic timer on or off at runtime. Does not interrupt a strike already in flight.</summary>
    public void SetPeriodicLightning(bool enabled)
    {
        periodicLightning = enabled;
        nextStrikeIn = -1f;
    }

    /// <summary>
    /// Spike the sky/ambient light briefly. Restarts cleanly if called while a flash is already running,
    /// so the phase-change burst can never be cut short by an older flash ending.
    /// </summary>
    public void FlashLightning(Color color, float peakIntensity, float seconds)
    {
        if (flashRoutine != null) StopCoroutine(flashRoutine);
        flashRoutine = StartCoroutine(FlashRoutine(color, peakIntensity, seconds));
    }

    // ---------- Test buttons: in Play mode, right-click this component's header ----------

    [ContextMenu("Test Calm")] private void TestCalm() { EnterCalm(); }
    [ContextMenu("Test Boss Intro")] private void TestIntro() { StartBossIntro(); }
    [ContextMenu("Test Phase Two")] private void TestPhaseTwo() { EnterPhaseTwo(); }
    [ContextMenu("Test Defeated")] private void TestDefeated() { BossDefeated(); }
    [ContextMenu("Test Flash")] private void TestFlash() { FlashLightning(); }
    [ContextMenu("Test Lightning Strike")] private void TestLightningStrike() { StrikeLightning(); }

    // ------------------------------------------------------------------ internals

    private static T Ensure<T>(VolumeProfile profile) where T : VolumeComponent
    {
        T component;
        if (profile.TryGet(out component)) return component;
        return profile.Add<T>(true);
    }

    /// <summary>
    /// Fill the references this component can discover on its own, so the same object can be dropped
    /// into another scene without hand-wiring. Anything already assigned in the inspector always wins,
    /// and purely decorative slots (back light, fill light, eclipse glow, particles) are left alone.
    /// </summary>
    private void ResolveReferences()
    {
        if (bossAI == null) bossAI = FindOne<PirateGame.Enemies.BossAI>();
        if (bossHealth == null && bossAI != null) bossHealth = bossAI.GetComponent<PirateGame.Combat.Health>();
        if (cameraShake == null) cameraShake = FindOne<CameraShake>();
        if (volume == null) volume = FindGradedVolume();
        if (moonLight == null) moonLight = FindKeyLight();
    }

    [ContextMenu("Resolve Scene References")]
    private void ResolveReferencesFromMenu() { ResolveReferences(); }

    private static T FindOne<T>() where T : UnityEngine.Object
    {
        return UnityEngine.Object.FindAnyObjectByType<T>(FindObjectsInactive.Exclude);
    }

    /// <summary>Prefer a global volume that actually grades bloom, since that is what the mood drives.</summary>
    private static Volume FindGradedVolume()
    {
        Volume[] volumes = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude);

        Volume fallback = null;

        for (int i = 0; i < volumes.Length; i++)
        {
            VolumeProfile profile = volumes[i].sharedProfile;
            if (profile == null) continue;

            Bloom candidate;
            if (!profile.TryGet(out candidate)) continue;

            if (volumes[i].isGlobal) return volumes[i];
            if (fallback == null) fallback = volumes[i];
        }

        return fallback;
    }

    private static Light FindKeyLight()
    {
        Light[] lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);

        for (int i = 0; i < lights.Length; i++)
            if (lights[i].type == LightType.Directional && lights[i].isActiveAndEnabled) return lights[i];

        return null;
    }

    /// <summary>
    /// A spot light parented to the camera, aimed where the player is looking. The moon and the boss
    /// backlight both come from behind the characters, so without this their camera-facing side
    /// receives ambient only and reads as a black silhouette.
    /// </summary>
    private void EnsureCameraFill()
    {
        if (cameraFill != null) return;

        // Awake can run before the camera exists on a nested or additive scene load, so retry slowly
        // instead of giving up for the rest of the session.
        float now = useUnscaledTime ? Time.unscaledTime : Time.time;
        if (now < nextCameraFillAttempt) return;
        nextCameraFillAttempt = now + 1f;

        Camera cam = Camera.main;
        if (cam == null) return;

        if (cameraFillObject == null)
        {
            cameraFillObject = new GameObject("Arena Camera Fill");
            cameraFillObject.transform.SetParent(cam.transform, false);
            cameraFillObject.transform.localPosition = Vector3.zero;
            cameraFillObject.transform.localRotation = Quaternion.identity;
        }

        Light light = cameraFillObject.GetComponent<Light>();
        if (light == null) light = cameraFillObject.AddComponent<Light>();

        light.type = LightType.Spot;
        light.spotAngle = 75f;
        light.innerSpotAngle = 25f;
        light.range = 50f;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
        light.color = Color.white;
        light.intensity = 0f;

        cameraFill = light;
    }

    private void CaptureSkySource()
    {
        if (RenderSettings.skybox == null) return;

        skySource = RenderSettings.skybox;
        if (!skySource.HasProperty("_SkyTint") && !skySource.HasProperty("_Exposure")) return;

        skyMaterial = new Material(skySource) { name = skySource.name + " (Arena Instance)" };
        RenderSettings.skybox = skyMaterial;
    }

    private float DeltaTime => useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;

    private void GoTo(ArenaMood target, float seconds)
    {
        if (target == null) return;

        held = target.Clone();

        if (transition != null) StopCoroutine(transition);
        transition = StartCoroutine(TransitionRoutine(target, seconds));
    }

    private IEnumerator TransitionRoutine(ArenaMood target, float seconds)
    {
        ArenaMood from = current.Clone();
        float t = 0f;
        float safety = 0f;

        while (t < 1f)
        {
            // Guard against a zero/negative duration or a paused delta.
            float dt = DeltaTime;
            if (dt <= 0f) { yield return null; continue; }

            safety += dt;
            if (safety > seconds + 1f)
            {
                // timeScale is 0 and unscaled time is off: snap so the mood cannot hang forever.
                break;
            }

            t += dt / Mathf.Max(0.01f, seconds);
            float eased = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
            Blend(from, target, eased);
            Apply();
            yield return null;
        }

        current = target.Clone();
        Apply();
        transition = null;

        // Re-arm at the end, not the start: a countdown scheduled while the old mood was still
        // current would otherwise hold the old cadence for its whole duration.
        nextStrikeIn = -1f;
    }

    private IEnumerator FlashRoutine(Color color, float peak, float seconds)
    {
        flashColor = color;
        flashPeak = Mathf.Max(0.001f, peak);
        seconds = Mathf.Max(0.05f, seconds);

        float t = 0f;
        while (t < 1f)
        {
            t += DeltaTime / seconds;
            flashAmount = flashPeak * FlickerEnvelope(Mathf.Clamp01(t));
            Apply();
            yield return null;
        }

        flashAmount = 0f;
        flashRoutine = null;
        Apply();
    }

    /// <summary>
    /// Lightning is not one smooth bump. A bright leader stroke decays fast, a brief dip follows,
    /// then one or two weaker return strokes before it dies away. A linear ramp reads as a lamp
    /// fading in, which is why the envelope is shaped rather than lerped.
    /// </summary>
    private static float FlickerEnvelope(float t)
    {
        float leader = Mathf.Exp(-7f * t);
        float secondStroke = 0.6f * Mathf.Exp(-16f * Mathf.Abs(t - 0.28f));
        float thirdStroke = 0.35f * Mathf.Exp(-14f * Mathf.Abs(t - 0.52f));
        return Mathf.Clamp01(leader + secondStroke + thirdStroke);
    }

    // ------------------------------------------------------------- periodic lightning

    private void TickLightning(float dt)
    {
        if (dt <= 0f) return;

        if (!periodicLightning || current == null || current.lightningRate <= 0.01f)
        {
            // Re-arm so the first strike after a mood that allows lightning is not immediate.
            nextStrikeIn = -1f;
            return;
        }

        if (nextStrikeIn < 0f)
        {
            nextStrikeIn = NextStrikeDelay(current.lightningRate);
            return;
        }

        nextStrikeIn -= dt;
        if (nextStrikeIn > 0f) return;

        StrikeLightning();
        nextStrikeIn = NextStrikeDelay(current.lightningRate);
    }

    private float NextStrikeDelay(float strikesPerMinute)
    {
        float average = 60f / Mathf.Max(0.01f, strikesPerMinute);
        return average * RandomRange(lightningGapJitter, 1f);
    }

    private static float RandomRange(Vector2 range, float fallback)
    {
        float low = Mathf.Min(range.x, range.y);
        float high = Mathf.Max(range.x, range.y);
        if (high <= 0f) return fallback;
        return Random.Range(Mathf.Max(0f, low), high);
    }

    private void Blend(ArenaMood a, ArenaMood b, float t)
    {
        current.moonIntensity = Mathf.Lerp(a.moonIntensity, b.moonIntensity, t);
        current.moonColor = Color.Lerp(a.moonColor, b.moonColor, t);
        current.backLightIntensity = Mathf.Lerp(a.backLightIntensity, b.backLightIntensity, t);
        current.backLightColor = Color.Lerp(a.backLightColor, b.backLightColor, t);
        current.fillIntensity = Mathf.Lerp(a.fillIntensity, b.fillIntensity, t);
        current.cameraFillIntensity = Mathf.Lerp(a.cameraFillIntensity, b.cameraFillIntensity, t);
        current.cameraFillColor = Color.Lerp(a.cameraFillColor, b.cameraFillColor, t);

        current.fogColor = Color.Lerp(a.fogColor, b.fogColor, t);
        current.fogDensity = Mathf.Lerp(a.fogDensity, b.fogDensity, t);
        current.ambientIntensity = Mathf.Lerp(a.ambientIntensity, b.ambientIntensity, t);
        current.ambientColor = Color.Lerp(a.ambientColor, b.ambientColor, t);

        current.skyTint = Color.Lerp(a.skyTint, b.skyTint, t);
        current.skyExposure = Mathf.Lerp(a.skyExposure, b.skyExposure, t);

        current.postExposure = Mathf.Lerp(a.postExposure, b.postExposure, t);
        current.contrast = Mathf.Lerp(a.contrast, b.contrast, t);
        current.saturation = Mathf.Lerp(a.saturation, b.saturation, t);
        current.bloomIntensity = Mathf.Lerp(a.bloomIntensity, b.bloomIntensity, t);
        current.bloomTint = Color.Lerp(a.bloomTint, b.bloomTint, t);
        current.bloomThreshold = Mathf.Lerp(a.bloomThreshold, b.bloomThreshold, t);
        current.vignetteIntensity = Mathf.Lerp(a.vignetteIntensity, b.vignetteIntensity, t);
        current.vignetteColor = Color.Lerp(a.vignetteColor, b.vignetteColor, t);
        current.vignetteSmoothness = Mathf.Lerp(a.vignetteSmoothness, b.vignetteSmoothness, t);
        current.splitShadows = Color.Lerp(a.splitShadows, b.splitShadows, t);
        current.splitHighlights = Color.Lerp(a.splitHighlights, b.splitHighlights, t);
        current.splitBalance = Mathf.Lerp(a.splitBalance, b.splitBalance, t);
        current.chromaticAberration = Mathf.Lerp(a.chromaticAberration, b.chromaticAberration, t);
        current.filmGrain = Mathf.Lerp(a.filmGrain, b.filmGrain, t);

        current.eclipseColor = Color.Lerp(a.eclipseColor, b.eclipseColor, t);
        current.eclipseGlow = Mathf.Lerp(a.eclipseGlow, b.eclipseGlow, t);
        current.mistRate = Mathf.Lerp(a.mistRate, b.mistRate, t);
        current.emberRate = Mathf.Lerp(a.emberRate, b.emberRate, t);
        current.lightningRate = Mathf.Lerp(a.lightningRate, b.lightningRate, t);
        current.lightningIntensity = Mathf.Lerp(a.lightningIntensity, b.lightningIntensity, t);
    }

    // ------------------------------------------------------- live grade / baseline helpers

    /// <summary>
    /// Read the scene exactly as it looks right now into a mood. This is the "from" side of every
    /// blend that has no previous mood to start from: entering the arena, or walking back into one
    /// that was already handed back to the island.
    /// </summary>
    private ArenaMood CaptureLiveMood()
    {
        ArenaMood live = calm != null ? calm.Clone() : new ArenaMood();

        if (moonLight != null)
        {
            live.moonIntensity = moonLight.intensity;
            live.moonColor = moonLight.color;
        }

        if (backLight != null)
        {
            live.backLightIntensity = backLight.enabled ? backLight.intensity : 0f;
            live.backLightColor = backLight.color;
        }

        if (fillLight != null) live.fillIntensity = fillLight.enabled ? fillLight.intensity : 0f;

        if (cameraFill != null)
        {
            live.cameraFillIntensity = cameraFill.intensity;
            live.cameraFillColor = cameraFill.color;
        }

        live.fogColor = RenderSettings.fogColor;
        live.fogDensity = RenderSettings.fogDensity;
        live.ambientIntensity = RenderSettings.ambientIntensity;
        live.ambientColor = RenderSettings.ambientSkyColor;

        if (skyMaterial != null)
        {
            if (skyMaterial.HasProperty("_SkyTint")) live.skyTint = skyMaterial.GetColor("_SkyTint");
            if (skyMaterial.HasProperty("_Exposure")) live.skyExposure = skyMaterial.GetFloat("_Exposure");
        }

        if (colorAdjustments != null)
        {
            live.postExposure = colorAdjustments.postExposure.value;
            live.contrast = colorAdjustments.contrast.value;
            live.saturation = colorAdjustments.saturation.value;
        }

        if (bloom != null)
        {
            live.bloomIntensity = bloom.intensity.value;
            live.bloomTint = bloom.tint.value;
            live.bloomThreshold = bloom.threshold.value;
        }

        if (vignette != null)
        {
            live.vignetteIntensity = vignette.intensity.value;
            live.vignetteColor = vignette.color.value;
            live.vignetteSmoothness = vignette.smoothness.value;
        }

        if (splitToning != null)
        {
            live.splitShadows = splitToning.shadows.value;
            live.splitHighlights = splitToning.highlights.value;
            live.splitBalance = splitToning.balance.value;
        }

        if (chromaticAberration != null) live.chromaticAberration = chromaticAberration.intensity.value;
        if (filmGrain != null) live.filmGrain = filmGrain.intensity.value;

        if (eclipseMaterial != null && eclipseMaterial.HasProperty("_BaseColor"))
        {
            live.eclipseColor = eclipseMaterial.GetColor("_BaseColor");
            live.eclipseGlow = 1f;
        }

        live.mistRate = RateOf(mistParticles);
        live.emberRate = RateOf(emberParticles);

        return live;
    }

    /// <summary>The scene's own lighting, expressed as a mood, so leaving the arena can blend into it.</summary>
    private ArenaMood BaselineMood()
    {
        ArenaMood target = calm != null ? calm.Clone() : new ArenaMood();

        target.moonIntensity = baseMoonIntensity;
        target.moonColor = baseMoonColor;
        target.backLightIntensity = baseBackIntensitySet ? baseBackIntensity : 0f;
        target.backLightColor = baseBackColor;
        target.fillIntensity = baseFillIntensity;
        target.cameraFillIntensity = 0f;

        target.fogColor = baseFogColor;
        target.fogDensity = baseFogDensity;
        target.ambientIntensity = baseAmbientIntensity;
        target.ambientColor = baseAmbientSky;

        target.skyTint = baseSkyTint;
        target.skyExposure = baseSkyExposure;

        target.postExposure = basePostExposure;
        target.contrast = baseContrast;
        target.saturation = baseSaturation;
        target.bloomIntensity = baseBloomIntensity;
        target.bloomTint = baseBloomTint;
        target.bloomThreshold = baseBloomThreshold;
        target.vignetteIntensity = baseVignetteIntensity;
        target.vignetteColor = baseVignetteColor;
        target.vignetteSmoothness = baseVignetteSmoothness;
        target.splitShadows = baseSplitShadows;
        target.splitHighlights = baseSplitHighlights;
        target.splitBalance = baseSplitBalance;
        target.chromaticAberration = baseChromaticAberration;
        target.filmGrain = baseFilmGrain;

        target.eclipseColor = baseEclipseColor;
        target.eclipseGlow = 1f;
        target.mistRate = baseMistRate;
        target.emberRate = baseEmberRate;

        // The scene had no storm; the arena's cadence must not survive the blend out.
        target.lightningRate = 0f;
        target.lightningIntensity = 1f;

        return target;
    }

    private IEnumerator ExitFadeRoutine(float seconds)
    {
        ArenaMood from = current != null ? current.Clone() : CaptureLiveMood();
        ArenaMood to = BaselineMood();

        float t = 0f;
        float safety = 0f;

        while (t < 1f)
        {
            float dt = DeltaTime;
            if (dt <= 0f) { yield return null; continue; }

            safety += dt;
            if (safety > seconds + 1f) break;

            t += dt / Mathf.Max(0.01f, seconds);
            Blend(from, to, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t)));
            Apply();
            yield return null;
        }

        current = to.Clone();
        Apply();

        exitFade = null;

        // OnDisable puts the captured baseline back one last time and lets the trigger arm again.
        if (gameObject.activeSelf) gameObject.SetActive(false);
    }

    private void Apply()
    {
        float flash01 = flashPeak > 0.001f ? Mathf.Clamp01(flashAmount / flashPeak) : 0f;

        // The mood scales a strike, so phase two can punch harder with the same timer.
        float moodScale = Mathf.Max(0f, current.lightningIntensity);
        float strike = flash01 * moodScale;
        float flashLight = flashAmount * moodScale;

        if (moonLight != null)
        {
            moonLight.intensity = current.moonIntensity + flashLight;
            moonLight.color = Color.Lerp(current.moonColor, flashColor, strike * 0.85f);
        }

        if (backLight != null)
        {
            backLight.intensity = current.backLightIntensity + flashLight * 0.5f;
            backLight.color = current.backLightColor;
            backLight.enabled = backLight.intensity > 0.01f;
        }

        if (fillLight != null)
        {
            fillLight.intensity = current.fillIntensity;
            fillLight.enabled = fillLight.intensity > 0.01f;
        }

        if (cameraFill != null)
        {
            cameraFill.intensity = current.cameraFillIntensity;
            cameraFill.color = current.cameraFillColor;
            cameraFill.enabled = current.cameraFillIntensity > 0.001f;
        }

        RenderSettings.fog = true;
        RenderSettings.fogColor = Color.Lerp(current.fogColor, flashColor, strike * 0.45f);
        RenderSettings.fogDensity = current.fogDensity;
        RenderSettings.ambientIntensity = current.ambientIntensity + strike * 0.6f;

        // Trilight ambient: keep the authored sky/equator/ground ramp so the fill stays coherent.
        RenderSettings.ambientSkyColor = current.ambientColor;
        RenderSettings.ambientEquatorColor = current.ambientColor * 3f;
        RenderSettings.ambientGroundColor = current.ambientColor * 0.38f;

        if (skyMaterial != null)
        {
            // Disabling the atmosphere puts the authored skybox back, so re-entering has to reclaim it.
            if (RenderSettings.skybox != skyMaterial) RenderSettings.skybox = skyMaterial;

            if (skyMaterial.HasProperty("_SkyTint")) skyMaterial.SetColor("_SkyTint", current.skyTint);
            if (skyMaterial.HasProperty("_Exposure")) skyMaterial.SetFloat("_Exposure", current.skyExposure + strike * lightningSkyBoost);
        }

        if (colorAdjustments != null)
        {
            colorAdjustments.postExposure.value = current.postExposure;
            colorAdjustments.contrast.value = current.contrast;
            colorAdjustments.saturation.value = current.saturation;
        }

        if (bloom != null)
        {
            bloom.intensity.value = current.bloomIntensity;
            bloom.tint.value = current.bloomTint;
            bloom.threshold.value = current.bloomThreshold;
        }

        if (vignette != null)
        {
            vignette.intensity.value = current.vignetteIntensity;
            vignette.color.value = current.vignetteColor;
            vignette.smoothness.value = current.vignetteSmoothness;
        }

        if (splitToning != null)
        {
            splitToning.shadows.value = current.splitShadows;
            splitToning.highlights.value = current.splitHighlights;
            splitToning.balance.value = current.splitBalance;
        }

        if (chromaticAberration != null) chromaticAberration.intensity.value = current.chromaticAberration;
        if (filmGrain != null) filmGrain.intensity.value = current.filmGrain;

        if (eclipseMaterial != null)
        {
            Color c = current.eclipseColor;
            float g = current.eclipseGlow;
            eclipseMaterial.SetColor("_BaseColor", new Color(c.r * g, c.g * g, c.b * g, 1f));
        }

        SetRate(mistParticles, current.mistRate);
        SetRate(emberParticles, current.emberRate);
    }

    /// <summary>
    /// Snapshot everything Apply() overwrites. Runs after CaptureSkySource() so the authored
    /// skybox, not the runtime instance, is what gets remembered.
    /// </summary>
    private void CaptureBaseline()
    {
        if (baselineCaptured) return;
        baselineCaptured = true;

        if (moonLight != null)
        {
            baseMoonIntensity = moonLight.intensity;
            baseMoonColor = moonLight.color;
        }

        if (backLight != null)
        {
            baseBackIntensitySet = true;
            baseBackIntensity = backLight.intensity;
            baseBackColor = backLight.color;
            baseBackEnabled = backLight.enabled;
        }

        if (fillLight != null)
        {
            baseFillIntensity = fillLight.intensity;
            baseFillEnabled = fillLight.enabled;
        }

        baseFog = RenderSettings.fog;
        baseFogColor = RenderSettings.fogColor;
        baseFogDensity = RenderSettings.fogDensity;
        baseAmbientIntensity = RenderSettings.ambientIntensity;
        baseAmbientSky = RenderSettings.ambientSkyColor;
        baseAmbientEquator = RenderSettings.ambientEquatorColor;
        baseAmbientGround = RenderSettings.ambientGroundColor;
        baseSkybox = skySource;

        if (skyMaterial != null)
        {
            if (skyMaterial.HasProperty("_SkyTint")) baseSkyTint = skyMaterial.GetColor("_SkyTint");
            if (skyMaterial.HasProperty("_Exposure")) baseSkyExposure = skyMaterial.GetFloat("_Exposure");
        }

        if (colorAdjustments != null)
        {
            basePostExposure = colorAdjustments.postExposure.value;
            baseContrast = colorAdjustments.contrast.value;
            baseSaturation = colorAdjustments.saturation.value;
        }

        if (bloom != null)
        {
            baseBloomIntensity = bloom.intensity.value;
            baseBloomTint = bloom.tint.value;
            baseBloomThreshold = bloom.threshold.value;
        }

        if (vignette != null)
        {
            baseVignetteIntensity = vignette.intensity.value;
            baseVignetteColor = vignette.color.value;
            baseVignetteSmoothness = vignette.smoothness.value;
        }

        if (splitToning != null)
        {
            baseSplitShadows = splitToning.shadows.value;
            baseSplitHighlights = splitToning.highlights.value;
            baseSplitBalance = splitToning.balance.value;
        }

        if (chromaticAberration != null) baseChromaticAberration = chromaticAberration.intensity.value;
        if (filmGrain != null) baseFilmGrain = filmGrain.intensity.value;

        if (eclipseMaterial != null && eclipseMaterial.HasProperty("_BaseColor"))
            baseEclipseColor = eclipseMaterial.GetColor("_BaseColor");

        baseMistRate = RateOf(mistParticles);
        baseEmberRate = RateOf(emberParticles);
    }

    /// <summary>Write the captured baseline back over everything the atmosphere has driven.</summary>
    public void RestoreBaseline()
    {
        if (!baselineCaptured) return;

        if (moonLight != null)
        {
            moonLight.intensity = baseMoonIntensity;
            moonLight.color = baseMoonColor;
        }

        if (backLight != null && baseBackIntensitySet)
        {
            backLight.intensity = baseBackIntensity;
            backLight.color = baseBackColor;
            backLight.enabled = baseBackEnabled;
        }

        if (fillLight != null)
        {
            fillLight.intensity = baseFillIntensity;
            fillLight.enabled = baseFillEnabled;
        }

        RenderSettings.fog = baseFog;
        RenderSettings.fogColor = baseFogColor;
        RenderSettings.fogDensity = baseFogDensity;
        RenderSettings.ambientIntensity = baseAmbientIntensity;
        RenderSettings.ambientSkyColor = baseAmbientSky;
        RenderSettings.ambientEquatorColor = baseAmbientEquator;
        RenderSettings.ambientGroundColor = baseAmbientGround;

        if (baseSkybox != null) RenderSettings.skybox = baseSkybox;

        if (colorAdjustments != null)
        {
            colorAdjustments.postExposure.value = basePostExposure;
            colorAdjustments.contrast.value = baseContrast;
            colorAdjustments.saturation.value = baseSaturation;
        }

        if (bloom != null)
        {
            bloom.intensity.value = baseBloomIntensity;
            bloom.tint.value = baseBloomTint;
            bloom.threshold.value = baseBloomThreshold;
        }

        if (vignette != null)
        {
            vignette.intensity.value = baseVignetteIntensity;
            vignette.color.value = baseVignetteColor;
            vignette.smoothness.value = baseVignetteSmoothness;
        }

        if (splitToning != null)
        {
            splitToning.shadows.value = baseSplitShadows;
            splitToning.highlights.value = baseSplitHighlights;
            splitToning.balance.value = baseSplitBalance;
        }

        if (chromaticAberration != null) chromaticAberration.intensity.value = baseChromaticAberration;
        if (filmGrain != null) filmGrain.intensity.value = baseFilmGrain;

        if (eclipseMaterial != null && eclipseMaterial.HasProperty("_BaseColor"))
            eclipseMaterial.SetColor("_BaseColor", baseEclipseColor);

        SetRate(mistParticles, baseMistRate);
        SetRate(emberParticles, baseEmberRate);
    }

    private static float RateOf(ParticleSystem ps)
    {
        if (ps == null) return 0f;
        return ps.emission.rateOverTime.constant;
    }

    private static void SetRate(ParticleSystem ps, float rate)
    {
        if (ps == null) return;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = rate;
    }
}
