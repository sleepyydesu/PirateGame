using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The "you have entered ..." banner, built in the same forged language as the HUD's empty-flask
/// notice: one nine-sliced crimson plate in the centre of the screen, a bold capitalised title and
/// a small blood-red caption under it.
///
/// The tree is built in code so the canvas can be dropped into any scene without hand-wiring
/// children, and the canvas deliberately carries no GraphicRaycaster: the banner can never swallow a
/// click that belongs to the HUD or the settings screen.
/// </summary>
[DisallowMultipleComponent]
public sealed class AreaNameUI : MonoBehaviour
{
    public static AreaNameUI Instance { get; private set; }

    [Header("Art (same set as the flask notice)")]
    [Tooltip("Nine-sliced crimson banner. Leave empty to fall back to a flat translucent plate.")]
    [SerializeField] private Sprite plateSprite;
    [SerializeField] private Sprite whiteSprite;
    [SerializeField] private TMP_FontAsset font;

    [Header("Layout")]
    [Tooltip("Size of the banner in reference-resolution units (1920x1080).")]
    [SerializeField] private Vector2 bannerSize = new Vector2(560f, 104f);
    [Tooltip("Vertical offset from the exact centre of the screen. 0 keeps the banner dead centre.")]
    [SerializeField] private float centreOffsetY = 0f;
    [SerializeField] private float titleSize = 34f;
    [SerializeField] private float captionSize = 12f;
    [Tooltip("Shown under the area name. Leave empty to hide the caption line.")]
    [SerializeField] private string captionText = "AREA DISCOVERED";

    [Header("Timing (unscaled seconds)")]
    [SerializeField, Min(0f)] private float fadeInDuration = 1.1f;
    [SerializeField, Min(0f)] private float displayDuration = 2.6f;
    [SerializeField, Min(0f)] private float fadeOutDuration = 1.2f;
    [Tooltip("Re-entering (or re-triggering) the same area inside this window is ignored.")]
    [SerializeField, Min(0f)] private float repeatGuardSeconds = 8f;

    [Header("Announcement")]
    [Tooltip("Announce an area name only the first time it is entered. Turn off to let the banner come " +
             "back every time the player walks in again.")]
    [SerializeField] private bool showOnlyOncePerArea = true;

    [Header("Sorting")]
    [Tooltip("Above the HUD, below the settings screen (60).")]
    [SerializeField] private int sortingOrder = 55;

    // ---- palette, matched to the flask notice -------------------------------------------------
    private static readonly Color Parchment = new Color(0.929f, 0.894f, 0.812f, 1f);
    private static readonly Color Alert = new Color(0.910f, 0.337f, 0.290f, 1f);

    private CanvasGroup group;
    private Canvas canvas;
    private Image plate;
    private TMP_Text title;
    private TMP_Text caption;

    private Coroutine displayCoroutine;
    private int displayVersion;
    private string lastArea;
    private float lastShownAt = -999f;
    private readonly HashSet<string> announcedAreas =
        new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

    public bool IsShowing { get { return displayCoroutine != null; } }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("Multiple AreaNameUI instances exist; keeping the first one.", this);
            enabled = false;
            return;
        }

        Instance = this;

        EnsureCanvas();
        Build();

        if (group != null)
        {
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>Show "AREA DISCOVERED" over the area name.</summary>
    public void ShowArea(string areaName)
    {
        ShowArea(areaName, captionText);
    }

    /// <summary>Show the area name with a caller-supplied caption. An empty caption hides that line.</summary>
    public void ShowArea(string areaName, string captionLine)
    {
        if (!isActiveAndEnabled) return;
        if (string.IsNullOrWhiteSpace(areaName)) return;

        string display = areaName.Trim();

        // Announce once per area. OnTriggerEnter fires again for every collider that crosses the
        // boundary — the player carries several — so the old time-based guard only hid the repeat
        // for a few seconds and the banner kept coming back mid-exploration.
        if (showOnlyOncePerArea && announcedAreas.Contains(display)) return;

        bool sameArea = lastArea != null &&
            string.Equals(lastArea, display, System.StringComparison.OrdinalIgnoreCase);

        if (!showOnlyOncePerArea && sameArea && Time.unscaledTime - lastShownAt < repeatGuardSeconds) return;

        announcedAreas.Add(display);
        lastArea = display;
        lastShownAt = Time.unscaledTime;

        EnsureCanvas();
        Build();

        if (title == null)
        {
            Debug.LogWarning("AreaNameUI could not build its banner.", this);
            return;
        }

        displayVersion++;
        int version = displayVersion;

        if (displayCoroutine != null) StopCoroutine(displayCoroutine);

        title.text = display.ToUpperInvariant();

        if (caption != null)
        {
            bool hasCaption = !string.IsNullOrWhiteSpace(captionLine);
            caption.text = hasCaption ? captionLine.Trim().ToUpperInvariant() : string.Empty;
            caption.gameObject.SetActive(hasCaption);
        }

        displayCoroutine = StartCoroutine(DisplayArea(version));
    }

    /// <summary>Fade the banner out early (used when another screen takes over the centre).</summary>
    public void Hide()
    {
        displayVersion++;

        if (displayCoroutine != null)
        {
            StopCoroutine(displayCoroutine);
            displayCoroutine = null;
        }

        if (group == null) return;
        group.alpha = 0f;
    }

    /// <summary>Forgets which areas have been announced, so each name can show again.</summary>
    public void ForgetAnnouncements()
    {
        announcedAreas.Clear();
        lastArea = null;
        lastShownAt = -999f;
    }

    // ---------------------------------------------------------------------------------------------

    private void EnsureCanvas()
    {
        if (canvas == null)
        {
            canvas = GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
        }

        // Overlay keeps the banner independent of which camera is live (including cinematic cuts).
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.overrideSorting = false;
        canvas.sortingOrder = sortingOrder;

        if (GetComponent<CanvasScaler>() == null)
        {
            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
        }

        if (group == null)
        {
            group = GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();
        }
    }

    private void Build()
    {
        if (title != null) return;
        if (font == null) font = TMP_Settings.defaultFontAsset;

        RectTransform banner = Plate("Banner", transform, Vector2.zero, bannerSize, new Vector2(0.5f, 0.5f));
        banner.anchoredPosition = new Vector2(0f, centreOffsetY);

        // Nine-sliced crimson plate, translucent so the world still reads behind the caption.
        RectTransform plateRect = Plate("Plate", banner, Vector2.zero, bannerSize, new Vector2(0.5f, 0.5f));
        plate = plateRect.gameObject.AddComponent<Image>();
        plate.sprite = plateSprite != null ? plateSprite : whiteSprite;
        plate.type = plateSprite != null && plateSprite.border != Vector4.zero
            ? Image.Type.Sliced
            : Image.Type.Simple;
        plate.color = plateSprite != null
            ? new Color(1f, 1f, 1f, 0.72f)
            : new Color(0.13f, 0.04f, 0.045f, 0.72f);
        plate.raycastTarget = false;

        bool hasCaption = !string.IsNullOrWhiteSpace(captionText);

        title = Label("Title", banner, false);
        title.fontSize = titleSize;
        title.color = Parchment;
        title.rectTransform.sizeDelta = new Vector2(bannerSize.x - 64f, titleSize * 1.6f);
        title.rectTransform.anchoredPosition = new Vector2(0f, hasCaption ? 14f : 0f);

        if (hasCaption)
        {
            caption = Label("Caption", banner, true);
            caption.fontSize = captionSize;
            caption.color = Alert;
            caption.text = captionText.Trim().ToUpperInvariant();
            caption.rectTransform.sizeDelta = new Vector2(bannerSize.x - 64f, captionSize * 2.2f);
            caption.rectTransform.anchoredPosition = new Vector2(0f, -26f);
        }
    }

    private IEnumerator DisplayArea(int version)
    {
        yield return Fade(0f, 1f, fadeInDuration, version);
        if (version != displayVersion) yield break;

        yield return new WaitForSecondsRealtime(Mathf.Max(0f, displayDuration));
        if (version != displayVersion) yield break;

        yield return Fade(1f, 0f, fadeOutDuration, version);
        if (version != displayVersion) yield break;

        if (group != null) group.alpha = 0f;
        displayCoroutine = null;
    }

    private IEnumerator Fade(float start, float end, float duration, int version)
    {
        if (group == null) yield break;

        if (duration <= 0f)
        {
            if (version == displayVersion) group.alpha = end;
            yield break;
        }

        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (version != displayVersion) yield break;

            elapsed += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(elapsed / duration);
            group.alpha = Mathf.Lerp(start, end, Mathf.SmoothStep(0f, 1f, t));

            yield return null;
        }

        if (version == displayVersion) group.alpha = end;
    }

    // ------------------------------------------------------------------------------- helpers

    private static RectTransform Plate(string name, Transform parent, Vector2 position, Vector2 size, Vector2 anchor)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private TMP_Text Label(string name, Transform parent, bool small)
    {
        RectTransform rect = Plate(name, parent, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));

        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.text = string.Empty;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.fontStyle = FontStyles.Bold;
        text.characterSpacing = small ? 6f : 3.5f;
        text.enableAutoSizing = false;

        // Same offset drop shadow the flask notice uses, so the lettering sits on the plate.
        Shadow shadow = text.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
        shadow.effectDistance = new Vector2(1.5f, -1.5f);

        return text;
    }
}
