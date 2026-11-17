using TMPro;
using UnityEngine;
using UnityEngine.UI;
using PirateGame.Progression;

namespace PirateGame.UI
{
    /// <summary>
    /// Top-centre payout banner for the Pirate HUD. It reports what an enemy kill was worth -
    /// doubloons on the left with the coin medallion, XP on the right as a wordmark - and fades
    /// away on its own.
    ///
    /// Sustained fights are the interesting case: kills that land inside the accumulate window are
    /// summed into the banner that is already showing and its hold timer is refreshed, so a pack of
    /// enemies produces one readable total instead of a stream of overlapping popups. Only the
    /// first payout of a fresh banner plays the optional sound, which keeps a multi-kill from
    /// stacking the same clip on top of itself.
    ///
    /// Adding to a banner that is already up must not restart its entrance, so a repeat payout is
    /// answered with a quick bump and a brightening of the amounts while the totals count up to
    /// their new value. The fade is smoothed rather than recomputed from a single timestamp, which
    /// is what lets a payout that lands mid-fade-out climb back to full instead of snapping.
    ///
    /// The tree is built in code so it needs no scene wiring and survives a HUD rebuild. It is
    /// anchored under the boss bar (which owns the very top edge of the screen) rather than at the
    /// top edge itself, so the two never overlap.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PirateLootToast : MonoBehaviour
    {
        private const float PlateWidth = 440f;
        private const float PlateHeight = 58f;

        // Proportions taken from the reference banner: the medallion is about half the plate height,
        // the amount carries the size, and the XP wordmark trails it at two thirds.
        private const float CoinSize = 32f;
        private const float CoinGap = 8f;
        private const float IconWidth = 22f;
        private const float IconHeight = 24f;
        private const float IconGap = 8f;
        private const float AmountSize = 24f;
        private const float WordmarkSize = 16f;
        private const float WordmarkGap = 8f;

        [Header("Sources")]
        [Tooltip("Left empty, the Player-tagged object is used.")]
        [SerializeField] private Transform player;
        [SerializeField] private PlayerProgression progression;

        [Header("Art")]
        [Tooltip("Nine-sliced forged plate behind the banner.")]
        [SerializeField] private Sprite plateSprite;
        [Tooltip("Coin medallion drawn beside the doubloon amount.")]
        [SerializeField] private Sprite coinSprite;
        [SerializeField] private Sprite whiteSprite;
        [Tooltip("Optional half-plate for the XP side (pointed right end), painted white so Accent tints it. Left empty, an inset tinted rectangle is used.")]
        [SerializeField] private Sprite xpPanelSprite;
        [Tooltip("Optional emblem before the XP wordmark (e.g. a skull). Left empty, the wordmark stands alone.")]
        [SerializeField] private Sprite xpIconSprite;

        [Header("Colour")]
        [Tooltip("Tint behind the XP half. Match the level-up banner's Accent.")]
        [SerializeField] private Color accent = new Color32(0x8E, 0x1A, 0x1F, 0xFF);
        [Tooltip("How far the fallback XP tint stays clear of the plate's pointed right end.")]
        [SerializeField, Min(0f)] private float xpPanelEndInset = 26f;
        [Tooltip("Inset of the crimson XP half top and bottom, so the plate's brass rim stays continuous.")]
        [SerializeField, Min(0f)] private float xpPanelInset = 4f;

        [Header("Text")]
        [Tooltip("Body face for the amounts. Left empty, the project's default TMP font is used.")]
        [SerializeField] private TMP_FontAsset font;
        [Tooltip("Display face used for the XP wordmark.")]
        [SerializeField] private TMP_FontAsset xpFont;

        [Header("Layout")]
        [Tooltip("Distance below the top edge of the screen. Kept clear of the 72px boss bar.")]
        [SerializeField] private float topOffset = 112f;

        [Header("Timing")]
        [SerializeField, Min(0f)] private float fadeInSeconds = 0.12f;
        [SerializeField, Min(0.1f)] private float holdSeconds = 1.8f;
        [SerializeField, Min(0f)] private float fadeOutSeconds = 0.45f;
        [Tooltip("Payouts that land inside this window add to the banner already on screen.")]
        [SerializeField, Min(0f)] private float accumulateSeconds = 2.2f;
        [Tooltip("How fast the amounts count up to a new total, in fractions of the gap per second.")]
        [SerializeField, Min(1f)] private float countUpRate = 11f;
        [Tooltip("Bump played when a payout adds to a banner that is already on screen.")]
        [SerializeField, Min(0f)] private float pulseSeconds = 0.22f;
        [SerializeField, Min(0f)] private float pulseScale = 0.06f;
        [Tooltip("How long the amounts stay brightened after a new payout lands.")]
        [SerializeField, Min(0f)] private float flashSeconds = 0.28f;

        [Header("Sound")]
        [Tooltip("Optional. Left empty, the banner is silent.")]
        [SerializeField] private AudioClip appearSound;
        [SerializeField] private bool playSound = true;
        [SerializeField, Range(0f, 1f)] private float soundVolume = 0.7f;

        // Gold coin side, cream-on-crimson XP side, brass divider: the two rewards read apart at a glance.
        private static readonly Color CoinInk = Hex("#F0C96A");
        private static readonly Color XpInk = Hex("#CE8884");
        private static readonly Color XpAmountInk = Hex("#F6E7C4");
        private static readonly Color DividerInk = new Color(0.07f, 0.045f, 0.035f, 0.9f);

        private RectTransform root;
        private CanvasGroup group;
        private GameObject coinGroup;
        private GameObject xpGroup;
        private GameObject xpPanel;
        private GameObject dividerObject;
        private TMP_Text coinValue;
        private TMP_Text xpValue;
        private TMP_Text xpWordmark;

        private PlayerProgression subscribedProgression;
        private AudioSource soundSource;

        private int pendingCoins;
        private int pendingExperience;
        private float displayCoins;
        private float displayExperience;
        private int writtenCoins = -1;
        private int writtenExperience = -1;
        private float shownAt;
        private float holdUntil;
        private float lastAwardTime = -999f;
        private float alphaCurrent;
        private float pulseAt = -999f;
        private float flashUntil = -999f;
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

            UpdateAmounts(dt);
            ApplyAmountInk(now);

            float appear;
            float targetAlpha;

            if (now < shownAt + fadeInSeconds)
            {
                appear = Mathf.Clamp01((now - shownAt) / Mathf.Max(0.0001f, fadeInSeconds));
                targetAlpha = appear * appear * (3f - 2f * appear);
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

            // Smoothed instead of recomputed, so a payout that lands while the banner is fading
            // out climbs back to full rather than snapping to opaque on that frame.
            alphaCurrent = Mathf.MoveTowards(alphaCurrent, targetAlpha, dt / 0.10f);

            if (group != null)
                group.alpha = alphaCurrent;

            float eased = appear * appear * (3f - 2f * appear);
            float scale = Mathf.Lerp(0.93f, 1f, eased);

            // A payout added to a banner that is already up bumps the plate rather than restarting
            // the entrance, so a pack of kills reads as one banner whose total keeps climbing.
            if (pulseSeconds > 0f)
            {
                float pulseT = (now - pulseAt) / pulseSeconds;
                if (pulseT >= 0f && pulseT < 1f)
                    scale *= 1f + pulseScale * Mathf.Sin(pulseT * Mathf.PI);
            }

            if (root == null)
                return;

            root.localScale = new Vector3(scale, scale, 1f);

            // Drops the last few pixels into place, so the banner arrives rather than appears.
            root.anchoredPosition = new Vector2(0f, -(topOffset - Mathf.Lerp(10f, 0f, eased)));
        }

        // ------------------------------------------------------------------
        // Sources
        // ------------------------------------------------------------------
        private void ResolveSource()
        {
            if (progression == null)
            {
                Transform root = player;
                if (root == null)
                {
                    GameObject taggedPlayer = GameObject.FindGameObjectWithTag("Player");
                    if (taggedPlayer != null)
                    {
                        root = taggedPlayer.transform;
                        player = root;
                    }
                }

                if (root != null)
                    progression = root.GetComponent<PlayerProgression>();
            }

            if (progression == null || progression == subscribedProgression)
                return;

            Unsubscribe();
            subscribedProgression = progression;
            subscribedProgression.LootAwarded += HandleLootAwarded;
        }

        private void Unsubscribe()
        {
            if (subscribedProgression != null)
            {
                subscribedProgression.LootAwarded -= HandleLootAwarded;
                subscribedProgression = null;
            }
        }

        // ------------------------------------------------------------------
        // Payouts
        // ------------------------------------------------------------------
        private void HandleLootAwarded(int coins, int experience)
        {
            float now = Time.unscaledTime;

            // A banner that already faded out starts a fresh total; one still on screen keeps adding.
            bool startFresh = !visible || now - lastAwardTime > accumulateSeconds;
            if (startFresh)
            {
                pendingCoins = 0;
                pendingExperience = 0;
                displayCoins = 0f;
                displayExperience = 0f;
                writtenCoins = -1;
                writtenExperience = -1;
                shownAt = now;
                alphaCurrent = 0f;
                PlaySound();
            }
            else
            {
                // Already on screen: bump and brighten instead of replaying the entrance.
                pulseAt = now;
            }

            pendingCoins += Mathf.Max(0, coins);
            pendingExperience += Mathf.Max(0, experience);
            lastAwardTime = now;
            holdUntil = now + holdSeconds;
            flashUntil = now + flashSeconds;

            ShowRoot();
            RefreshAmounts();
        }

        private void UpdateAmounts(float dt)
        {
            // Climbing toward the total rather than snapping to it is what makes a second kill
            // read as the banner growing instead of being replaced.
            if (displayCoins < pendingCoins)
                displayCoins = Mathf.Min(pendingCoins,
                    displayCoins + Mathf.Max(1f, pendingCoins - displayCoins) * countUpRate * dt);

            if (displayExperience < pendingExperience)
                displayExperience = Mathf.Min(pendingExperience,
                    displayExperience + Mathf.Max(1f, pendingExperience - displayExperience) * countUpRate * dt);

            WriteAmounts();
        }

        private void WriteAmounts()
        {
            int coinsShown = Mathf.RoundToInt(displayCoins);
            if (coinValue != null && coinsShown != writtenCoins)
            {
                writtenCoins = coinsShown;
                coinValue.text = "+" + coinsShown.ToString("N0");
            }

            int xpShown = Mathf.RoundToInt(displayExperience);
            if (xpValue != null && xpShown != writtenExperience)
            {
                writtenExperience = xpShown;
                xpValue.text = "+" + xpShown.ToString("N0");
            }
        }

        private void ApplyAmountInk(float now)
        {
            float flash = flashSeconds > 0f ? Mathf.Clamp01((flashUntil - now) / flashSeconds) : 0f;

            if (coinValue != null)
                coinValue.color = Color.Lerp(CoinInk, Color.white, flash);

            if (xpValue != null)
                xpValue.color = Color.Lerp(XpAmountInk, Color.white, flash);
        }

        private void RefreshAmounts()
        {
            WriteAmounts();

            // An enemy may only pay one of the two, so each half hides rather than showing "+0".
            if (coinGroup != null)
                coinGroup.SetActive(pendingCoins > 0);

            if (xpGroup != null)
                xpGroup.SetActive(pendingExperience > 0);

            // The crimson half and its seam only exist while both rewards are on show. A lone
            // reward is centred across the whole plate instead of leaving half of it empty.
            bool both = pendingCoins > 0 && pendingExperience > 0;

            if (xpPanel != null)
                xpPanel.SetActive(both);

            if (dividerObject != null)
                dividerObject.SetActive(both);

            LayoutHalves();
        }

        // ------------------------------------------------------------------
        // Centring
        // ------------------------------------------------------------------
        private void LayoutHalves()
        {
            bool both = pendingCoins > 0 && pendingExperience > 0;
            float areaWidth = both ? PlateWidth * 0.5f : PlateWidth;

            if (pendingCoins > 0 && coinGroup != null)
                LayoutHalf((RectTransform)coinGroup.transform, 0f, areaWidth,
                    CoinSize, CoinGap, coinValue, pendingCoins, null, 0f);

            if (pendingExperience > 0 && xpGroup != null)
                LayoutHalf((RectTransform)xpGroup.transform, both ? PlateWidth * 0.5f : 0f, areaWidth,
                    xpIconSprite != null ? IconWidth : 0f, xpIconSprite != null ? IconGap : 0f,
                    xpValue, pendingExperience, xpWordmark, WordmarkGap);
        }

        // Places one half's contents as a single centred run: emblem, amount, optional wordmark.
        private void LayoutHalf(RectTransform half, float areaX, float areaWidth, float iconWidth, float iconGap,
            TMP_Text amount, int value, TMP_Text trailing, float trailingGap)
        {
            if (half == null || amount == null)
                return;

            float amountWidth = TextWidth(amount, "+" + value.ToString("N0"));
            float trailingWidth = trailing != null ? TextWidth(trailing, trailing.text) : 0f;

            RectTransform amountRect = (RectTransform)amount.transform;
            amountRect.sizeDelta = new Vector2(amountWidth, amountRect.sizeDelta.y);
            amountRect.anchoredPosition = new Vector2(iconWidth + iconGap, 0f);

            if (trailing != null)
            {
                RectTransform trailingRect = (RectTransform)trailing.transform;
                trailingRect.sizeDelta = new Vector2(trailingWidth, trailingRect.sizeDelta.y);
                trailingRect.anchoredPosition = new Vector2(iconWidth + iconGap + amountWidth + trailingGap, 0f);
            }

            float total = iconWidth + iconGap + amountWidth + (trailing != null ? trailingGap + trailingWidth : 0f);

            half.sizeDelta = new Vector2(total, half.sizeDelta.y);
            half.anchoredPosition = new Vector2(areaX + (areaWidth - total) * 0.5f, 0f);
        }

        // TMP measures the string rather than the label's rect, so the run is centred on the total
        // being counted up to instead of on the half-written number, which keeps it from creeping.
        private static float TextWidth(TMP_Text label, string text)
        {
            if (label == null)
                return 0f;

            float width = label.GetPreferredValues(text).x + Mathf.Abs(label.characterSpacing) * Mathf.Max(0, text.Length - 1);

            // A label that has never been laid out can report nothing; fall back to an estimate.
            if (width < 1f)
                width = text.Length * label.fontSize * 0.62f;

            return width + 2f;
        }

        private void PlaySound()
        {
            if (!playSound || appearSound == null)
                return;

            if (soundSource == null)
            {
                soundSource = gameObject.AddComponent<AudioSource>();
                soundSource.playOnAwake = false;
                soundSource.spatialBlend = 0f;
                soundSource.loop = false;
                soundSource.dopplerLevel = 0f;
            }

            soundSource.PlayOneShot(appearSound, soundVolume);
        }

        // ------------------------------------------------------------------
        // Presentation
        // ------------------------------------------------------------------
        private void ShowRoot()
        {
            if (root == null)
                return;

            if (!root.gameObject.activeSelf)
                root.gameObject.SetActive(true);

            if (group != null)
                group.alpha = alphaCurrent;

            visible = true;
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

            if (font == null)
                font = TMP_Settings.defaultFontAsset;

            RectTransform banner = Rect(transform, "LootToast",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -topOffset), new Vector2(PlateWidth, PlateHeight));

            root = banner;
            group = banner.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            RectTransform plate = Rect(banner, "Plate",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(PlateWidth, PlateHeight));

            Image plateImage = plate.gameObject.AddComponent<Image>();
            plateImage.sprite = plateSprite != null ? plateSprite : whiteSprite;
            plateImage.type = plateSprite != null && plateSprite.border != Vector4.zero
                ? Image.Type.Sliced
                : Image.Type.Simple;
            plateImage.color = plateSprite != null ? Color.white : new Color(0.06f, 0.08f, 0.10f, 0.82f);
            plateImage.raycastTarget = false;

            BuildXpPanel(plate);

            // Dark seam where the forged half meets the crimson half, so the plate still reads as one
            // continuous banner rather than two plates butted together. Hidden when only one half shows.
            RectTransform divider = Rect(plate, "Divider",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(2f, PlateHeight - xpPanelInset * 2f));
            Image dividerImage = divider.gameObject.AddComponent<Image>();
            dividerImage.sprite = whiteSprite;
            dividerImage.color = DividerInk;
            dividerImage.raycastTarget = false;
            dividerImage.enabled = whiteSprite != null;
            dividerObject = divider.gameObject;

            BuildCoinHalf(plate);
            BuildXpHalf(plate);
        }

        // Crimson tint behind the XP half. It is drawn before the divider and labels, so they sit on top.
        private void BuildXpPanel(RectTransform plate)
        {
            Sprite sprite = xpPanelSprite != null ? xpPanelSprite : whiteSprite;
            if (sprite == null)
                return;

            RectTransform rect = new GameObject("XpTint", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(plate, false);
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);

            if (xpPanelSprite != null)
            {
                // Fills the right half, but inset top and bottom so the plate's brass rim runs
                // continuously around the crimson side as well.
                rect.offsetMin = new Vector2(0f, xpPanelInset);
                rect.offsetMax = new Vector2(0f, -xpPanelInset);
            }
            else
            {
                // Inside the brass rim, and short of the pointed end so it doesn't spill past it.
                rect.offsetMin = new Vector2(1f, 3f);
                rect.offsetMax = new Vector2(-xpPanelEndInset, -3f);
            }

            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            Color tint = accent;
            tint.a = xpPanelSprite != null ? 1f : 0.85f;
            image.color = tint;
            image.raycastTarget = false;

            xpPanel = rect.gameObject;
        }

        private void BuildCoinHalf(RectTransform plate)
        {
            // Left-anchored so the pair can be centred in its half (or across the whole plate when
            // the player is only paid one of the two rewards). LayoutHalf sizes and places it.
            coinGroup = Rect(plate, "Doubloons",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(CoinSize, PlateHeight - 12f)).gameObject;

            Image coin = CreateImage(coinGroup.transform, "Coin",
                coinSprite != null ? coinSprite : whiteSprite,
                coinSprite != null ? Color.white : CoinInk,
                Vector2.zero, new Vector2(CoinSize, CoinSize), new Vector2(0f, 0.5f));
            coin.preserveAspect = true;

            coinValue = Label(coinGroup.transform, "Amount", "+0", AmountSize, CoinInk,
                new Vector2(CoinSize + CoinGap, 0f), new Vector2(140f, 34f),
                TextAlignmentOptions.MidlineLeft, new Vector2(0f, 0.5f));
        }

        private void BuildXpHalf(RectTransform plate)
        {
            xpGroup = Rect(plate, "Experience",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(PlateWidth * 0.5f, 0f), new Vector2(PlateWidth * 0.5f, PlateHeight - 12f)).gameObject;

            // Skull, then the amount, then the wordmark: the number is the headline and the
            // "XP" label only identifies which currency it is.
            float x = 0f;
            if (xpIconSprite != null)
            {
                Image icon = CreateImage(xpGroup.transform, "Emblem", xpIconSprite, Color.white,
                    Vector2.zero, new Vector2(IconWidth, IconHeight), new Vector2(0f, 0.5f));
                icon.preserveAspect = true;
                x = IconWidth + IconGap;
            }

            xpValue = Label(xpGroup.transform, "Amount", "+0", AmountSize, XpAmountInk,
                new Vector2(x, 0f), new Vector2(140f, 34f),
                TextAlignmentOptions.MidlineLeft, new Vector2(0f, 0.5f));

            xpWordmark = Label(xpGroup.transform, "Wordmark", "XP", WordmarkSize, XpInk,
                new Vector2(x + 140f, 0f), new Vector2(52f, 34f),
                TextAlignmentOptions.MidlineLeft, new Vector2(0f, 0.5f));
            xpWordmark.font = xpFont != null ? xpFont : font;
            xpWordmark.characterSpacing = 10f;
            xpWordmark.fontStyle = FontStyles.Normal;
            PirateTextFx.Apply(xpWordmark); // the font swap reset the material, so apply again
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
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

        private static Image CreateImage(Transform parent, string name, Sprite sprite, Color color, Vector2 position, Vector2 size, Vector2 anchor)
        {
            RectTransform rect = Rect(parent, name, anchor, anchor, position, size);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private TMP_Text Label(Transform parent, string name, string value, float size, Color color, Vector2 position, Vector2 bounds, TextAlignmentOptions alignment, Vector2? anchor = null)
        {
            Vector2 a = anchor ?? new Vector2(0f, 1f);
            RectTransform rect = Rect(parent, name, a, a, position, bounds);
            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.fontStyle = FontStyles.Bold;
            // UGUI's Shadow component does nothing on TMP text, so the shadow goes in the material.
            PirateTextFx.Apply(text);
            return text;
        }

        private static Color Hex(string html)
        {
            ColorUtility.TryParseHtmlString(html, out Color color);
            return color;
        }
    }
}