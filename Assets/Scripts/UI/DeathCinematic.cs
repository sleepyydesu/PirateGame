using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using PirateGame.Combat;

/// <summary>
/// The death beat used by cinematic action games: the frame the killing blow lands drops into
/// near-still time, the ragdoll and camera crawl through the last of the animation, the image
/// desaturates behind letterbox bars, and a wide-tracked title card fades up. Player death ends
/// with the world stopped dead so the respawn panel can take over; a boss death releases time
/// again so the fight can continue.
///
/// Everything is driven in unscaled time, so the whole sequence keeps running at a
/// Time.timeScale of zero.
/// </summary>
[DisallowMultipleComponent]
public sealed class DeathCinematic : MonoBehaviour
{
    [Header("Death sources")]
    [SerializeField] private Health playerHealth;
    [SerializeField] private Health bossHealth;

    [Header("Player death")]
    [SerializeField] private string playerTitle = "YOU DIED";
    [SerializeField] private Color playerTitleColor = new Color(.55f, .07f, .06f, 1f);
    [Tooltip("A held near-freeze on the killing blow, before the slow motion starts.")]
    [SerializeField, Min(0f)] private float playerHitStopSeconds = .06f;
    [SerializeField, Range(0f, 1f)] private float playerHitStopScale = .02f;
    [SerializeField, Range(.01f, 1f)] private float playerSlowScale = .22f;
    [SerializeField, Min(0f)] private float playerSlowRampSeconds = .35f;
    [SerializeField, Min(0f)] private float playerBannerHoldSeconds = 2.6f;
    [SerializeField, Min(0f)] private float playerFreezeRampSeconds = .7f;
    [SerializeField, Min(0f)] private float playerFrozenHoldSeconds = 2f;

    [Header("Boss death")]
    [SerializeField] private string bossTitle = "ENEMY FELLED";
    [SerializeField] private Color bossTitleColor = new Color(.86f, .72f, .34f, 1f);
    [SerializeField, Min(0f)] private float bossHitStopSeconds = .05f;
    [SerializeField, Range(0f, 1f)] private float bossHitStopScale = .05f;
    [SerializeField, Range(.01f, 1f)] private float bossSlowScale = .35f;
    [SerializeField, Min(0f)] private float bossSlowRampSeconds = .25f;
    [SerializeField, Min(0f)] private float bossHoldSeconds = 4.5f;
    [SerializeField, Min(0f)] private float bossReleaseSeconds = .8f;

    [Header("Title card")]
    [SerializeField] private TMP_FontAsset titleFont;
    [SerializeField, Min(8f)] private float titleSize = 104f;
    [Tooltip("Wide letter tracking, in TMP font units. Souls-likes use a very loose setting.")]
    [SerializeField] private float titleTracking = 16f;
    [SerializeField, Min(0f)] private float titleFadeInSeconds = .8f;
    [SerializeField, Min(0f)] private float titleFadeOutSeconds = .5f;

    [Header("Frame dressing")]
    [Tooltip("Height of each letterbox bar as a fraction of a 1080p frame.")]
    [SerializeField, Range(0f, .3f)] private float barFraction = .105f;
    [SerializeField, Min(0f)] private float barSeconds = .4f;
    [SerializeField, Range(0f, 1f)] private float darkenAlpha = .4f;
    [SerializeField, Range(-100f, 0f)] private float desaturation = -100f;
    [SerializeField, Range(0f, 1f)] private float vignetteIntensity = .45f;
    [SerializeField, Min(0f)] private float presentationFadeSeconds = .45f;
    [Tooltip("Gameplay HUD cleared away while the card is on screen. Optional, but without it the health bar, boss bar and map sit on top of the shot.")]
    [SerializeField] private CanvasGroup hudGroup;

    private const float ReferenceHeight = 1080f;

    private float defaultFixedDeltaTime = .02f;

    private Canvas overlayCanvas;
    private CanvasGroup titleGroup;
    private RectTransform titleRect;
    private TMP_Text titleText;
    private Image titleRule;
    private Image darken;
    private RectTransform topBar, bottomBar;

    private Volume deathVolume;
    private VolumeProfile runtimeProfile;

    public bool IsPlaying { get; private set; }

    private void Awake()
    {
        defaultFixedDeltaTime = Time.fixedDeltaTime;
        BuildOverlay();
        BuildVolume();
        HideTitleInstant();
        SetBarsInstant(0f);
        SetDarkenInstant(0f);
        SetVolumeInstant(0f);
    }

    private void OnEnable()
    {
        if (playerHealth != null)
        {
            playerHealth.OnDeath += PlayPlayerDeath;
            playerHealth.OnRevived += HandleRevived;
        }
        else
        {
            Debug.LogWarning($"{name}: no player Health assigned to {nameof(DeathCinematic)}.", this);
        }

        if (bossHealth != null) bossHealth.OnDeath += PlayBossDeath;
    }

    private void OnDisable()
    {
        if (playerHealth != null)
        {
            playerHealth.OnDeath -= PlayPlayerDeath;
            playerHealth.OnRevived -= HandleRevived;
        }

        if (bossHealth != null) bossHealth.OnDeath -= PlayBossDeath;

        // Only un-freeze if this component is what froze the game. A finished player sequence
        // deliberately leaves Time.timeScale at 0 for the respawn panel.
        if (IsPlaying) Cancel();
        else StopAllCoroutines();
    }

    private void OnDestroy()
    {
        if (runtimeProfile != null) Destroy(runtimeProfile);
        if (overlayCanvas != null) Destroy(overlayCanvas.gameObject);
    }

    // ================================================================ public triggers

    public void PlayPlayerDeath()
    {
        // A player death outranks an in-flight boss card: cut the boss sequence short and play
        // the player's own, otherwise the death that actually matters is swallowed.
        if (IsPlaying) StopAllCoroutines();
        IsPlaying = false;
        StartCoroutine(PlayerSequence());
    }

    public void PlayBossDeath()
    {
        if (IsPlaying || (playerHealth != null && playerHealth.IsDead)) return;
        StartCoroutine(BossSequence());
    }

    /// <summary>Clears the card and restores time. Used on revival and on teardown.</summary>
    public void Cancel()
    {
        StopAllCoroutines();
        IsPlaying = false;
        HideTitleInstant();
        SetBarsInstant(0f);
        SetDarkenInstant(0f);
        SetVolumeInstant(0f);
        SetHudInstant(1f);
        Time.timeScale = 1f;
        Time.fixedDeltaTime = defaultFixedDeltaTime;
    }

    private void HandleRevived()
    {
        Cancel();
    }

    // ================================================================ sequences

    private IEnumerator PlayerSequence()
    {
        IsPlaying = true;
        ResetPresentation();

        // 1. The killing blow lands: hold almost still for a beat, which sells the impact.
        ApplyTimeScale(playerHitStopScale);
        yield return WaitUnscaled(playerHitStopSeconds);

        // 2. Fall into slow motion while the ragdoll and the camera crawl.
        yield return RampTimeScale(playerHitStopScale, playerSlowScale, playerSlowRampSeconds);

        // 3. Dress the frame: letterbox closes in, colour drains out, the HUD gets out of the way.
        StartCoroutine(FadeVolume(1f, presentationFadeSeconds));
        StartCoroutine(FadeDarken(0f, darkenAlpha, presentationFadeSeconds));
        StartCoroutine(FadeHud(0f, presentationFadeSeconds));
        yield return AnimateBars(0f, barFraction, barSeconds);

        // 4. Title card.
        yield return ShowTitle(playerTitle, playerTitleColor, titleFadeInSeconds);

        // 5. Hold, then let the world settle to a full stop for the respawn panel.
        yield return WaitUnscaled(playerBannerHoldSeconds);
        yield return RampTimeScale(playerSlowScale, 0f, playerFreezeRampSeconds);
        yield return WaitUnscaled(playerFrozenHoldSeconds);

        // 6. Clear the frame before the respawn panel appears.
        StartCoroutine(FadeVolume(0f, titleFadeOutSeconds));
        StartCoroutine(FadeDarken(darkenAlpha, 0f, titleFadeOutSeconds));
        StartCoroutine(AnimateBars(barFraction, 0f, barSeconds));
        yield return HideTitle(titleFadeOutSeconds);

        // Time.timeScale is intentionally left at 0: the player is still dead.
        IsPlaying = false;
    }

    private IEnumerator BossSequence()
    {
        IsPlaying = true;
        ResetPresentation();

        ApplyTimeScale(bossHitStopScale);
        yield return WaitUnscaled(bossHitStopSeconds);
        yield return RampTimeScale(bossHitStopScale, bossSlowScale, bossSlowRampSeconds);

        StartCoroutine(FadeVolume(1f, presentationFadeSeconds));
        StartCoroutine(FadeDarken(0f, darkenAlpha * .6f, presentationFadeSeconds));
        StartCoroutine(FadeHud(0f, presentationFadeSeconds));
        yield return AnimateBars(0f, barFraction * .8f, barSeconds);

        yield return ShowTitle(bossTitle, bossTitleColor, titleFadeInSeconds);
        yield return WaitUnscaled(bossHoldSeconds);

        // Gameplay is still going, so hand time back while the card is on screen.
        yield return RampTimeScale(bossSlowScale, 1f, bossReleaseSeconds);

        // The fight is over for this boss, so the HUD comes back with the rest of the frame.
        StartCoroutine(FadeVolume(0f, titleFadeOutSeconds));
        StartCoroutine(FadeDarken(darkenAlpha * .6f, 0f, titleFadeOutSeconds));
        StartCoroutine(FadeHud(1f, titleFadeOutSeconds));
        StartCoroutine(AnimateBars(barFraction * .8f, 0f, barSeconds));
        yield return HideTitle(titleFadeOutSeconds);

        IsPlaying = false;
    }

    private void ResetPresentation()
    {
        // No StopAllCoroutines here: the sequences call this from inside their own coroutine,
        // and a coroutine that stops all coroutines on its host kills itself.
        HideTitleInstant();
        SetBarsInstant(0f);
        SetDarkenInstant(0f);
        SetVolumeInstant(0f);
    }

    // ================================================================ time

    private void ApplyTimeScale(float scale)
    {
        Time.timeScale = Mathf.Max(0f, scale);
        // Keep the physics solver stepping at a sane substep instead of letting a small
        // timeScale starve it.
        Time.fixedDeltaTime = defaultFixedDeltaTime * Mathf.Max(scale, .05f);
    }

    private IEnumerator RampTimeScale(float from, float to, float seconds)
    {
        if (seconds <= 0f)
        {
            ApplyTimeScale(to);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / seconds));
            ApplyTimeScale(Mathf.Lerp(from, to, t));
            yield return null;
        }

        ApplyTimeScale(to);
    }

    private static IEnumerator WaitUnscaled(float seconds)
    {
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    // ================================================================ presentation

    private IEnumerator ShowTitle(string line, Color color, float seconds)
    {
        if (titleText == null) yield break;

        titleText.text = line;
        titleText.color = color;
        titleText.characterSpacing = 4f;
        if (titleRule != null) titleRule.color = new Color(color.r, color.g, color.b, .5f);

        if (seconds <= 0f)
        {
            titleGroup.alpha = 1f;
            titleRect.localScale = Vector3.one;
            titleText.characterSpacing = titleTracking;
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / seconds));
            titleGroup.alpha = t;
            titleRect.localScale = Vector3.one * Mathf.Lerp(1.06f, 1f, t);
            titleText.characterSpacing = Mathf.Lerp(4f, titleTracking, t);
            yield return null;
        }

        titleGroup.alpha = 1f;
        titleRect.localScale = Vector3.one;
        titleText.characterSpacing = titleTracking;
    }

    private IEnumerator HideTitle(float seconds)
    {
        if (titleGroup == null) yield break;

        float from = titleGroup.alpha;
        if (seconds <= 0f || from <= 0f)
        {
            HideTitleInstant();
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            titleGroup.alpha = Mathf.Lerp(from, 0f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / seconds)));
            yield return null;
        }

        HideTitleInstant();
    }

    private void HideTitleInstant()
    {
        if (titleGroup != null) titleGroup.alpha = 0f;
        if (titleRect != null) titleRect.localScale = Vector3.one;
        if (titleRule != null) titleRule.color = new Color(1f, 1f, 1f, 0f);
    }

    private IEnumerator AnimateBars(float from, float to, float seconds)
    {
        if (seconds <= 0f)
        {
            SetBarsInstant(to);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            SetBarsInstant(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / seconds))));
            yield return null;
        }

        SetBarsInstant(to);
    }

    private void SetBarsInstant(float fraction)
    {
        float height = ReferenceHeight * Mathf.Clamp01(fraction);
        if (topBar != null) topBar.sizeDelta = new Vector2(0f, height);
        if (bottomBar != null) bottomBar.sizeDelta = new Vector2(0f, height);
    }

    private IEnumerator FadeDarken(float from, float to, float seconds)
    {
        if (darken == null) yield break;

        if (seconds <= 0f)
        {
            SetDarkenInstant(to);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            SetDarkenInstant(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / seconds))));
            yield return null;
        }

        SetDarkenInstant(to);
    }

    private void SetDarkenInstant(float alpha)
    {
        if (darken != null) darken.color = new Color(0f, 0f, 0f, Mathf.Clamp01(alpha));
    }

    private IEnumerator FadeVolume(float to, float seconds)
    {
        if (deathVolume == null) yield break;

        float from = deathVolume.weight;
        if (seconds <= 0f)
        {
            deathVolume.weight = to;
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            deathVolume.weight = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / seconds)));
            yield return null;
        }

        deathVolume.weight = to;
    }

    private void SetVolumeInstant(float weight)
    {
        if (deathVolume != null) deathVolume.weight = Mathf.Clamp01(weight);
    }

    private IEnumerator FadeHud(float to, float seconds)
    {
        if (hudGroup == null) yield break;

        float from = hudGroup.alpha;
        if (seconds <= 0f)
        {
            SetHudInstant(to);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            SetHudInstant(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / seconds))));
            yield return null;
        }

        SetHudInstant(to);
    }

    private void SetHudInstant(float alpha)
    {
        if (hudGroup == null) return;

        float value = Mathf.Clamp01(alpha);
        hudGroup.alpha = value;

        // A hidden HUD must not keep eating clicks: the respawn panel lives on a lower-sorting
        // canvas, so its buttons have to stay reachable while this one is faded out.
        bool visible = value > .99f;
        hudGroup.blocksRaycasts = visible;
        hudGroup.interactable = visible;
    }

    // ================================================================ construction

    private void BuildOverlay()
    {
        if (overlayCanvas != null) return;

        GameObject canvasGo = new GameObject("Death Cinematic Canvas", typeof(RectTransform));
        // Root canvas, deliberately: a canvas nested under the scene's own Canvas ignores its
        // CanvasScaler and inherits the parent's rect, which collapses the overlay.
        canvasGo.transform.SetParent(null, false);
        canvasGo.layer = 5;

        overlayCanvas = canvasGo.AddComponent<Canvas>();
        overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        overlayCanvas.sortingOrder = 5000;

        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, ReferenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = .5f;

        // Full-frame darkening, behind the bars and the card.
        darken = CreateImage(canvasGo.transform, "Darken", new Color(0f, 0f, 0f, 0f));
        Stretch(darken.rectTransform);

        topBar = CreateBar(canvasGo.transform, "Top Bar", true);
        bottomBar = CreateBar(canvasGo.transform, "Bottom Bar", false);

        GameObject titleGo = new GameObject("Title Card", typeof(RectTransform), typeof(CanvasGroup));
        titleGo.transform.SetParent(canvasGo.transform, false);
        titleRect = (RectTransform)titleGo.transform;
        titleRect.anchorMin = titleRect.anchorMax = new Vector2(.5f, .5f);
        titleRect.pivot = new Vector2(.5f, .5f);
        titleRect.sizeDelta = new Vector2(1600f, 260f);
        titleRect.anchoredPosition = new Vector2(0f, 30f);

        titleGroup = titleGo.GetComponent<CanvasGroup>();
        titleGroup.alpha = 0f;
        titleGroup.interactable = false;
        titleGroup.blocksRaycasts = false;

        GameObject textGo = new GameObject("Line", typeof(RectTransform));
        textGo.transform.SetParent(titleGo.transform, false);
        titleText = textGo.AddComponent<TextMeshProUGUI>();
        titleText.font = titleFont != null ? titleFont : TMP_Settings.defaultFontAsset;
        titleText.fontSize = titleSize;
        titleText.textWrappingMode = TextWrappingModes.NoWrap;
        titleText.overflowMode = TextOverflowModes.Overflow;
        titleText.alignment = TextAlignmentOptions.Center;
        titleText.raycastTarget = false;
        titleText.text = playerTitle;
        titleText.characterSpacing = titleTracking;
        Stretch(titleText.rectTransform);

        titleRule = CreateImage(titleGo.transform, "Rule", new Color(1f, 1f, 1f, 0f));
        RectTransform ruleRect = titleRule.rectTransform;
        ruleRect.anchorMin = ruleRect.anchorMax = new Vector2(.5f, .5f);
        ruleRect.pivot = new Vector2(.5f, .5f);
        ruleRect.sizeDelta = new Vector2(520f, 3f);
        ruleRect.anchoredPosition = new Vector2(0f, -92f);

        HideTitleInstant();
        SetBarsInstant(0f);
        SetDarkenInstant(0f);
    }

    private void BuildVolume()
    {
        if (deathVolume != null) return;

        GameObject volumeGo = new GameObject("Death Cinematic Volume");
        volumeGo.transform.SetParent(transform, false);
        deathVolume = volumeGo.AddComponent<Volume>();
        deathVolume.isGlobal = true;
        deathVolume.priority = 100f;
        deathVolume.weight = 0f;

        // Created at runtime so the scene's shared post-processing profile is never modified.
        runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        runtimeProfile.name = "Death Cinematic Profile";

        ColorAdjustments adjust = runtimeProfile.Add<ColorAdjustments>(true);
        adjust.saturation.overrideState = true;
        adjust.saturation.value = desaturation;
        adjust.contrast.overrideState = true;
        adjust.contrast.value = 12f;

        Vignette vignette = runtimeProfile.Add<Vignette>(true);
        vignette.intensity.overrideState = true;
        vignette.intensity.value = vignetteIntensity;
        vignette.smoothness.overrideState = true;
        vignette.smoothness.value = .6f;
        vignette.color.overrideState = true;
        vignette.color.value = Color.black;

        deathVolume.sharedProfile = runtimeProfile;
    }

    private static Image CreateImage(Transform parent, string name, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);

        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static RectTransform CreateBar(Transform parent, string name, bool atTop)
    {
        Image image = CreateImage(parent, name, Color.black);
        image.color = new Color(0f, 0f, 0f, 1f);

        RectTransform rect = image.rectTransform;
        float anchorY = atTop ? 1f : 0f;
        rect.anchorMin = new Vector2(0f, anchorY);
        rect.anchorMax = new Vector2(1f, anchorY);
        rect.pivot = new Vector2(.5f, atTop ? 1f : 0f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
