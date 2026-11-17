using TMPro;
using UnityEngine;
using UnityEngine.UI;
using PirateGame.UI;

namespace PirateGame.Progression
{
    /// <summary>
    /// Top-centre rank announcement for the Pirate HUD. A forged plate with the new level in a
    /// crimson diamond badge (crossed cutlasses behind it), "Level Up" in the display face, and
    /// what the level was worth underneath: "MAX HEALTH +20". It swaps to a capstone variant,
    /// with a gold title on the max plate, the moment the last level is reached.
    ///
    /// The health figure is read back from <see cref="PlayerProgression.HealthBonusForLevel"/>
    /// rather than being written into the text, so retuning the level curve retunes the message.
    ///
    /// The entrance is a scale punch: in big, a slight overshoot, then settle, while it drops the
    /// last few pixels into place. The red glow behind it flares and then settles, and a shine
    /// sweeps across the plate once it lands.
    ///
    /// The tree is built in code, so the component only needs to sit on the HUD canvas and can
    /// resolve the player itself. It is anchored below <c>PirateLootToast</c>, because a killing
    /// blow both pays loot and can level the player, and the two banners must not collide. The
    /// badge pokes up above the plate, so <c>topOffset</c> leaves room for it under the
    /// loot plate (which ends at 112 + 58 = 170).
    ///
    /// Every art slot is optional. With none assigned it falls back to flat shapes, so it
    /// still runs while the sprites are being painted.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PirateLevelUpBanner : MonoBehaviour
    {
        [Header("Source")]
        [Tooltip("Left empty, the Player-tagged object is used.")]
        [SerializeField] private Transform player;
        [Tooltip("Left empty, it is resolved from the player.")]
        [SerializeField] private PlayerProgression progression;

        [Header("Art")]
        [Tooltip("Nine-sliced forged plate (pointed ends, brass rim, dark fill).")]
        [SerializeField] private Sprite plateSprite;
        [Tooltip("Optional capstone plate. Left empty, the normal plate is reused.")]
        [SerializeField] private Sprite maxPlateSprite;
        [Tooltip("Solid white sprite. Used for the rule and for any fallback shapes.")]
        [SerializeField] private Sprite ruleSprite;
        [Tooltip("Brass diamond frame for the level badge. Left empty, a rotated square is drawn.")]
        [SerializeField] private Sprite badgeFrameSprite;
        [Tooltip("Inner diamond, painted white or grey, tinted with Accent. Left empty, a rotated square.")]
        [SerializeField] private Sprite badgeFillSprite;
        [Tooltip("Crossed cutlasses behind the badge. Optional.")]
        [SerializeField] private Sprite cutlassesSprite;
        [Tooltip("Soft blurred blob behind the banner, painted white so Accent tints it. Optional.")]
        [SerializeField] private Sprite glowSprite;
        [Tooltip("Thin diagonal white streak that sweeps across the plate. Optional.")]
        [SerializeField] private Sprite glintSprite;

        [Header("Colour")]
        [Tooltip("Badge fill and glow. Crimson by default. Try sea teal #0F5A5E.")]
        [SerializeField] private Color accent = new Color32(0x8E, 0x1A, 0x1F, 0xFF);

        [Header("Text")]
        [Tooltip("Display face for the title and badge number (e.g. Pirata One SDF).")]
        [SerializeField] private TMP_FontAsset displayFont;
        [Tooltip("Body face for the line under the title (e.g. Cinzel SDF).")]
        [SerializeField] private TMP_FontAsset bodyFont;

        [Header("Layout")]
        [Tooltip("Distance from the top edge of the screen to the top of the plate. Leaves room for the badge under the loot toast.")]
        [SerializeField] private float topOffset = 214f;
        [SerializeField] private float plateWidth = 440f;
        [SerializeField] private float plateHeight = 112f;
        [SerializeField] private float ruleWidth = 180f;
        [SerializeField] private float badgeSize = 64f;
        [SerializeField] private Vector2 cutlassesSize = new Vector2(176f, 76f);

        [Header("Timing")]
        [Tooltip("Length of the scale punch / fade in.")]
        [SerializeField, Min(0f)] private float fadeInSeconds = 0.32f;
        [SerializeField, Min(0.1f)] private float holdSeconds = 2.4f;
        [SerializeField, Min(0f)] private float fadeOutSeconds = 0.5f;
        [Tooltip("Scale the banner starts from before settling to 1.")]
        [SerializeField, Min(1f)] private float popFromScale = 1.18f;
        [SerializeField, Min(0f)] private float glintSeconds = 0.55f;
        [SerializeField, Min(0f)] private float glowSettleSeconds = 0.8f;

        private static readonly Color TitleInk = Hex("#F1E2BF");
        private static readonly Color MaxTitleInk = Hex("#FFD37A");
        private static readonly Color SubtitleInk = Hex("#D9C9A3");
        private static readonly Color BadgeInk = Hex("#F6E7C4");
        private static readonly Color Brass = Hex("#C39A4A");
        private static readonly Color RuleInk = new Color(0.765f, 0.604f, 0.290f, 0.9f);
        private static readonly Color TitleGlow = new Color(0.82f, 0.16f, 0.16f, 0.55f);
        private const string HealthInkHex = "#EF6A5E";

        private RectTransform root;
        private CanvasGroup group;
        private Image plateImage;
        private Image glowImage;
        private RectTransform glintRect;
        private GameObject crest;
        private Image badgeFill;
        private TMP_Text badgeText;
        private RectTransform ruleRect;
        private TMP_Text titleText;
        private TMP_Text subtitleText;

        private PlayerProgression subscribedProgression;
        private float shownAt = -999f;
        private float holdUntil;
        private float alphaCurrent;
        private bool visible;

        private void Awake()
        {
            Build();
            HideImmediate();
        }

        private void OnEnable()
        {
            ResolveSource();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void Update()
        {
            if (subscribedProgression == null)
                ResolveSource();

            if (!visible)
                return;

            float now = Time.unscaledTime;
            float dt = Time.unscaledDeltaTime;

            float targetAlpha;
            float appear;

            if (now < shownAt + fadeInSeconds)
            {
                appear = Mathf.Clamp01((now - shownAt) / Mathf.Max(0.0001f, fadeInSeconds));
                // Opaque by halfway through the punch, so the overshoot is seen at full strength.
                targetAlpha = Mathf.Clamp01(appear * 2f);
            }
            else if (now <= holdUntil)
            {
                appear = 1f;
                targetAlpha = 1f;
            }
            else
            {
                appear = 1f;
                float fade = Mathf.Max(0.05f, fadeOutSeconds);
                float outT = (now - holdUntil) / fade;
                if (outT >= 1f)
                {
                    HideImmediate();
                    return;
                }

                targetAlpha = 1f - outT;
            }

            // Smoothed so a level-up that lands mid-fade-out climbs back to full instead of snapping.
            alphaCurrent = Mathf.MoveTowards(alphaCurrent, targetAlpha, dt / 0.06f);

            if (group != null)
                group.alpha = alphaCurrent;

            // Scale punch: starts large, overshoots below 1, settles.
            float scale = Mathf.LerpUnclamped(popFromScale, 1f, EaseOutBack(appear));
            root.localScale = new Vector3(scale, scale, 1f);

            float eased = appear * appear * (3f - 2f * appear);

            // Drops the last few pixels into place, so the banner arrives rather than appears.
            root.anchoredPosition = new Vector2(0f, -(topOffset - Mathf.Lerp(8f, 0f, eased)));

            // The rule draws itself outward from the centre as the title lands.
            if (ruleRect != null)
                ruleRect.sizeDelta = new Vector2(ruleWidth * eased, ruleRect.sizeDelta.y);

            UpdateGlow(now);
            UpdateGlint(now);
        }

        private void UpdateGlow(float now)
        {
            if (glowImage == null || !glowImage.enabled)
                return;

            // Flares to full on arrival, then settles to a soft idle level.
            float t = glowSettleSeconds > 0f ? Mathf.Clamp01((now - shownAt) / glowSettleSeconds) : 1f;
            Color c = accent;
            c.a = Mathf.Lerp(1f, 0.55f, t);
            glowImage.color = c;
        }

        private void UpdateGlint(float now)
        {
            if (glintRect == null)
                return;

            // One sweep, starting the moment the punch has landed.
            float start = shownAt + fadeInSeconds;
            float t = glintSeconds > 0f ? (now - start) / glintSeconds : 1f;
            float edge = plateWidth * 0.5f + 60f;
            float x = t <= 0f ? -edge : t >= 1f ? edge : Mathf.Lerp(-edge, edge, t * t * (3f - 2f * t));
            glintRect.anchoredPosition = new Vector2(x, 0f);
        }

        // ------------------------------------------------------------------
        // Source
        // ------------------------------------------------------------------
        private void ResolveSource()
        {
            if (progression == null)
            {
                Transform candidate = player;

                if (candidate == null)
                {
                    GameObject taggedPlayer = GameObject.FindGameObjectWithTag("Player");
                    if (taggedPlayer != null)
                    {
                        candidate = taggedPlayer.transform;
                        player = candidate;
                    }
                }

                if (candidate != null)
                    progression = candidate.GetComponent<PlayerProgression>();
            }

            if (progression == null || progression == subscribedProgression)
                return;

            Unsubscribe();
            subscribedProgression = progression;
            subscribedProgression.LevelUp += HandleLevelUp;
        }

        private void Unsubscribe()
        {
            if (subscribedProgression != null)
            {
                subscribedProgression.LevelUp -= HandleLevelUp;
                subscribedProgression = null;
            }
        }

        // ------------------------------------------------------------------
        // Announcements
        // ------------------------------------------------------------------
        private void HandleLevelUp(int level)
        {
            PlayerProgression source = subscribedProgression;
            bool capped = source != null && source.IsMaximumLevel;

            if (capped)
            {
                Show("Max Level", "THE HIGHEST RANK", MaxTitleInk,
                    maxPlateSprite != null ? maxPlateSprite : plateSprite, level.ToString());
                return;
            }

            int bonus = source != null ? source.HealthBonusForLevel(level) : 0;
            string line = bonus > 0
                ? $"MAX HEALTH <color={HealthInkHex}>+{bonus}</color>"
                : "NEW RANK REACHED";

            Show("Level Up", line, TitleInk, plateSprite, level.ToString());
        }

        /// <summary>Shows an arbitrary rank message with no badge. Kept for existing callers.</summary>
        public void Show(string title, string subtitle, Color titleInk, Sprite plate) =>
            Show(title, subtitle, titleInk, plate, null);

        /// <summary>
        /// Shows a rank message. <paramref name="badge"/> is the text in the diamond (usually the
        /// level number). Pass null to hide the badge and cutlasses.
        /// </summary>
        public void Show(string title, string subtitle, Color titleInk, Sprite plate, string badge)
        {
            if (root == null)
                return;

            if (titleText != null)
            {
                titleText.text = title;
                titleText.color = titleInk;
            }

            if (subtitleText != null)
                subtitleText.text = subtitle;

            if (crest != null)
                crest.SetActive(!string.IsNullOrEmpty(badge));

            if (badgeText != null)
                badgeText.text = badge ?? string.Empty;

            if (badgeFill != null)
                badgeFill.color = accent;

            if (plateImage != null && plate != null)
            {
                plateImage.sprite = plate;
                plateImage.type = plate.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
                plateImage.color = Color.white;
            }

            if (ruleRect != null)
                ruleRect.sizeDelta = new Vector2(0f, ruleRect.sizeDelta.y);

            shownAt = Time.unscaledTime;
            holdUntil = shownAt + holdSeconds;
            alphaCurrent = 0f;
            visible = true;

            if (group != null)
                group.alpha = 0f;

            root.localScale = new Vector3(popFromScale, popFromScale, 1f);
            root.gameObject.SetActive(true);
        }

        private void HideImmediate()
        {
            visible = false;
            alphaCurrent = 0f;

            if (group != null)
                group.alpha = 0f;

            if (root != null)
                root.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------
        // Visual tree
        // ------------------------------------------------------------------
        private void Build()
        {
            if (root != null)
                return;

            if (displayFont == null)
                displayFont = TMP_Settings.defaultFontAsset;

            if (bodyFont == null)
                bodyFont = displayFont;

            Vector2 centre = new Vector2(0.5f, 0.5f);
            Vector2 topCentre = new Vector2(0.5f, 1f);

            RectTransform banner = Rect(transform, "LevelUpBanner", topCentre, topCentre,
                new Vector2(0f, -topOffset), new Vector2(plateWidth, plateHeight));

            root = banner;
            group = banner.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            // Glow sits first so everything draws over it.
            glowImage = CreateImage(banner, "Glow", glowSprite, accent, centre, centre,
                Vector2.zero, new Vector2(plateWidth * 1.45f, plateHeight * 2.1f));
            glowImage.enabled = glowSprite != null;

            // Plate, with a RectMask2D so the glint is clipped to it.
            RectTransform plate = Rect(banner, "Plate", centre, centre, Vector2.zero,
                new Vector2(plateWidth, plateHeight));
            plateImage = plate.gameObject.AddComponent<Image>();
            plateImage.sprite = plateSprite != null ? plateSprite : ruleSprite;
            plateImage.type = plateSprite != null && plateSprite.border != Vector4.zero
                ? Image.Type.Sliced
                : Image.Type.Simple;
            plateImage.color = plateSprite != null ? Color.white : new Color(0.07f, 0.05f, 0.04f, 0.92f);
            plateImage.raycastTarget = false;

            if (glintSprite != null)
            {
                plate.gameObject.AddComponent<RectMask2D>();
                Image glint = CreateImage(plate, "Glint", glintSprite, new Color(1f, 0.95f, 0.8f, 0.55f),
                    centre, centre, new Vector2(-plateWidth, 0f), new Vector2(46f, plateHeight * 1.6f));
                glintRect = glint.rectTransform;
                glintRect.localRotation = Quaternion.Euler(0f, 0f, -20f);
            }

            BuildCrest(banner, topCentre);

            titleText = Label(banner, "Title", "Level Up", displayFont, 44f, TitleInk,
                new Vector2(0f, -30f), new Vector2(plateWidth - 80f, 46f), 1f);
            PirateTextFx.Apply(titleText, TitleGlow);

            RectTransform rule = Rect(banner, "Rule", topCentre, centre,
                new Vector2(0f, -80f), new Vector2(0f, 1.5f));
            ruleRect = rule;
            Image ruleImage = rule.gameObject.AddComponent<Image>();
            ruleImage.sprite = ruleSprite;
            ruleImage.color = RuleInk;
            ruleImage.raycastTarget = false;
            ruleImage.enabled = ruleSprite != null;

            // Small brass diamond at the centre of the rule.
            Image gem = CreateImage(banner, "RuleGem", ruleSprite, Brass, topCentre, centre,
                new Vector2(0f, -80f), new Vector2(7f, 7f));
            gem.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            gem.enabled = ruleSprite != null;

            subtitleText = Label(banner, "Subtitle", "MAX HEALTH +20", bodyFont, 17f, SubtitleInk,
                new Vector2(0f, -86f), new Vector2(plateWidth - 60f, 22f), 3f);
            subtitleText.richText = true;
            PirateTextFx.Apply(subtitleText);
        }

        private void BuildCrest(RectTransform banner, Vector2 topCentre)
        {
            Vector2 centre = new Vector2(0.5f, 0.5f);

            // The crest is centred on the plate's top edge, so half of it rises above the plate.
            RectTransform crestRect = Rect(banner, "Crest", topCentre, centre, Vector2.zero,
                new Vector2(cutlassesSize.x, Mathf.Max(badgeSize, cutlassesSize.y)));
            crest = crestRect.gameObject;

            if (cutlassesSprite != null)
            {
                Image cutlasses = CreateImage(crestRect, "Cutlasses", cutlassesSprite, Color.white,
                    centre, centre, new Vector2(0f, 4f), cutlassesSize);
                cutlasses.preserveAspect = true;
            }

            // With no badge art, a square rotated 45 degrees reads as a diamond. Its side is
            // about 0.72 of the badge size so the points land at the badge edge.
            bool fallbackFrame = badgeFrameSprite == null;
            Image frame = CreateImage(crestRect, "BadgeFrame",
                fallbackFrame ? ruleSprite : badgeFrameSprite,
                fallbackFrame ? Brass : Color.white,
                centre, centre, Vector2.zero,
                Vector2.one * (fallbackFrame ? badgeSize * 0.72f : badgeSize));
            if (fallbackFrame)
                frame.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            frame.preserveAspect = !fallbackFrame;

            bool fallbackFill = badgeFillSprite == null;
            badgeFill = CreateImage(crestRect, "BadgeFill",
                fallbackFill ? ruleSprite : badgeFillSprite, accent,
                centre, centre, Vector2.zero,
                Vector2.one * (fallbackFill ? badgeSize * 0.62f : badgeSize));
            if (fallbackFill)
                badgeFill.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            badgeFill.preserveAspect = !fallbackFill;

            badgeText = Label(crestRect, "BadgeNumber", "6", displayFont, 30f, BadgeInk,
                Vector2.zero, new Vector2(badgeSize, badgeSize), 0f, centre);
            PirateTextFx.Apply(badgeText);
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
        private static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float p = x - 1f;
            return 1f + c3 * p * p * p + c1 * p * p;
        }

        private static RectTransform Rect(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        private static Image CreateImage(Transform parent, string name, Sprite sprite, Color color, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            RectTransform rect = Rect(parent, name, anchor, pivot, position, size);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TMP_Text Label(Transform parent, string name, string value, TMP_FontAsset atlas, float size, Color color,
            Vector2 position, Vector2 bounds, float tracking, Vector2? anchor = null)
        {
            Vector2 a = anchor ?? new Vector2(0.5f, 1f);
            RectTransform rect = Rect(parent, name, a, a, position, bounds);

            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = atlas;
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = TextAlignmentOptions.Midline;
            text.characterSpacing = tracking;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.fontStyle = FontStyles.Normal;
            return text;
        }

        private static Color Hex(string html)
        {
            ColorUtility.TryParseHtmlString(html, out Color color);
            return color;
        }
    }
}