using UnityEngine;
using UnityEngine.UI;
using TMPro;
using PirateGame.Combat;

namespace PirateGame.UI
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(300)]
    public sealed class HealthBarUI : MonoBehaviour
    {
        [Header("Whose health this bar shows")]
        public Health source;
        public string displayName = "PLAYER";

        [Header("UI references; assigned by the creation menu")]
        public Image healthFill;
        [Tooltip("The delayed damage trail behind the health fill.")]
        public Image damageTrail;
        public TMP_Text nameText;
        public TMP_Text valueText;
        public bool showNumbers = true;

        [Header("Damage trail timing")]
        [Tooltip("Seconds the trail waits before it starts draining.")]
        [Min(0f)] public float damageDelay = 0.35f;
        [Tooltip("How fast the trail drains, in fill fraction per second.")]
        [Min(0.01f)] public float trailSpeed = 1.2f;

        [Header("Regeneration trail")]
        [Tooltip("Colour of the band marking the health being regenerated. Applies to the trail this bar builds for itself.")]
        public Color regenColor = new Color(0.45f, 0.85f, 0.52f, 0.9f);
        [Tooltip("How fast the bar refills, in fill fraction per second. 0 restores the old instant snap.")]
        [Min(0f)] public float regenSpeed = 0.6f;
        [Tooltip("Optional. Left empty, a trail is built from healthFill on the first refresh.")]
        public Image regenTrail;

        [Header("Bar growth on level up")]
        [Tooltip("Optional. Left empty, the health fill's parent is used.")]
        public RectTransform healthTrack;
        [Tooltip("Optional. Plate behind the track; widened by the same amount so the bar keeps its margins.")]
        public RectTransform healthPanel;
        [Tooltip("Colour of the sweep that crosses the bar when the health pool grows.")]
        public Color levelUpGainColor = new Color(0.910f, 0.765f, 0.467f, 0.95f);
        [Tooltip("How fast the bar reaches its new length, in length multipliers per second.")]
        [Min(0.01f)] public float growSpeed = 2f;
        [Tooltip("Seconds the gold sweep takes to cross the bar.")]
        [Min(0.05f)] public float levelUpSweepSeconds = 0.55f;
        [Tooltip("Safety cap on how far the bar may stretch, as a multiple of its starting length.")]
        [Min(1f)] public float maxGrowth = 3f;

        private Health boundSource;
        private bool initialized, regenTrailBuilt;
        private float previousHealth, previousMaximum, target, displayed, trail, hold, regenEnd;
        private string previousName;
        private bool previousShowNumbers;

        // Bar-length state, expressed as a multiple of the geometry and pool captured on first bind.
        private float baseMaximum, baseTrackWidth, baseTrackHeight, basePanelWidth, basePanelHeight;
        private float growth = 1f;
        private Image levelUpSweep;
        private float sweepStart = -1f;

        private void OnEnable() { initialized = false; }

        private void LateUpdate()
        {
            Refresh(Time.unscaledDeltaTime);
        }

        // Public for a future encounter manager or a newly spawned player.
        public void SetSource(Health next)
        {
            source = next;
            initialized = false;
        }

        public void Refresh(float dt)
        {
            if (nameText != null && previousName != displayName)
            {
                nameText.text = displayName;
                previousName = displayName;
            }

            EnsureRegenTrail();

            if (source == null)
            {
                SetFill(healthFill, 0f);
                SetFill(damageTrail, 0f);
                SetRegenBand(0f, 0f);
                if (valueText != null) valueText.text = showNumbers ? "-- / --" : "";
                initialized = false;
                boundSource = null;
                return;
            }

            // Health.Heal has no event in the supplied Health script. Reading these
            // values covers damage, healing and revival without editing Health.
            float maximum = Mathf.Max(0.0001f, source.MaxHealth);
            float current = Mathf.Clamp(source.CurrentHealth, 0f, maximum);
            float fraction = Mathf.Clamp01(current / maximum);
            bool rebind = !initialized || source != boundSource;
            bool maximumChanged = !rebind && !Mathf.Approximately(maximum, previousMaximum);
            bool snap = rebind;
            bool changed = snap || maximumChanged || !Mathf.Approximately(current, previousHealth);

            if (snap)
            {
                CaptureBaseGeometry(maximum);
                target = displayed = trail = fraction;
                hold = 0f;
                regenEnd = 0f;
                growth = TargetGrowth(maximum);
                ApplyGrowth();
            }
            else if (maximumChanged)
            {
                // A larger pool: the bar lengthens and a gold sweep crosses it, so the gain reads
                // even with the number text hidden.
                BeginMaximumIncrease(maximum, current);
            }
            else if (changed)
            {
                if (fraction < target)
                {
                    // The fill drops at once; the trail keeps the lost portion.
                    displayed = Mathf.Min(displayed, fraction);
                    trail = Mathf.Max(trail, target);
                    hold = Mathf.Max(0f, damageDelay);
                    // A heal that was interrupted still refills up to the new value.
                    regenEnd = fraction > displayed ? fraction : 0f;
                }
                else
                {
                    // Regeneration: the fill catches up at regenSpeed while the band
                    // marks the gained portion, so health never jumps instantly.
                    trail = displayed;
                    hold = 0f;
                    regenEnd = fraction;
                }

                target = fraction;
            }

            if (changed || previousShowNumbers != showNumbers)
            {
                if (valueText != null)
                {
                    if (showNumbers)
                        valueText.SetText("{0:0} / {1:0}", Mathf.Ceil(current), Mathf.Ceil(maximum));
                    else valueText.text = "";
                }
            }

            // A newly observed hit gets its full delay, even on a slow frame.
            if (!changed)
            {
                float remaining = Mathf.Max(0f, dt);
                float used = Mathf.Min(hold, remaining);
                hold -= used;
                remaining -= used;
                trail = Mathf.MoveTowards(trail, displayed,
                    Mathf.Max(0.01f, trailSpeed) * remaining);
            }

            // The regenerated portion is drawn before it is filled, then consumed.
            if (displayed < target)
            {
                displayed = regenSpeed <= 0f
                    ? target
                    : Mathf.MoveTowards(displayed, target,
                        regenSpeed * Mathf.Max(0f, dt));
            }

            trail = Mathf.Clamp(trail, displayed, 1f);
            SetFill(healthFill, displayed);
            SetFill(damageTrail, trail);
            SetRegenBand(displayed, regenEnd);
            UpdateGrowth(maximum, dt);
            UpdateLevelUpSweep();
            previousHealth = current;
            previousMaximum = maximum;
            previousShowNumbers = showNumbers;
            boundSource = source;
            initialized = true;
        }

        // Builds the regeneration trail from the health fill when none is assigned,
        // so bars created before this feature still get one.
        private void EnsureRegenTrail()
        {
            if (regenTrailBuilt) return;
            regenTrailBuilt = true;

            if (regenTrail == null && healthFill != null)
            {
                GameObject clone = Instantiate(healthFill.gameObject, healthFill.transform.parent);
                clone.name = "RegenTrail";
                regenTrail = clone.GetComponent<Image>();
                if (regenTrail != null)
                {
                    regenTrail.type = Image.Type.Simple;
                    regenTrail.fillAmount = 1f;
                    regenTrail.raycastTarget = false;
                    regenTrail.color = regenColor;
                }
            }

            if (regenTrail == null) return;

            // Sits directly behind the fill so only the part still to be refilled shows.
            if (healthFill != null && healthFill.transform.parent == regenTrail.transform.parent)
                regenTrail.transform.SetSiblingIndex(healthFill.transform.GetSiblingIndex());

            regenTrail.rectTransform.offsetMin = Vector2.zero;
            regenTrail.rectTransform.offsetMax = Vector2.zero;
            regenTrail.gameObject.SetActive(false);
        }

        // The band spans the health still pending, so it shrinks as the fill catches up.
        private void SetRegenBand(float from, float to)
        {
            if (regenTrail == null) return;

            bool visible = initialized && to > from + 0.0005f;
            if (regenTrail.gameObject.activeSelf != visible)
                regenTrail.gameObject.SetActive(visible);
            if (!visible) return;

            RectTransform rect = regenTrail.rectTransform;
            rect.anchorMin = new Vector2(Mathf.Clamp01(from), 0f);
            rect.anchorMax = new Vector2(Mathf.Clamp01(to), 1f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        // The starting pool and bar geometry are captured once; every later increase is expressed
        // as a multiple of them, so the bar's length follows the health pool exactly.
        private void CaptureBaseGeometry(float maximum)
        {
            if (healthTrack == null && healthFill != null)
                healthTrack = healthFill.transform.parent as RectTransform;

            if (healthPanel == null && healthTrack != null)
                healthPanel = healthTrack.parent as RectTransform;

            if (baseTrackWidth <= 0f && healthTrack != null)
            {
                baseTrackWidth = healthTrack.sizeDelta.x;
                baseTrackHeight = healthTrack.sizeDelta.y;
            }

            if (basePanelWidth <= 0f && healthPanel != null)
            {
                basePanelWidth = healthPanel.sizeDelta.x;
                basePanelHeight = healthPanel.sizeDelta.y;
            }

            // Re-captured downward so a fresh, unlevelled actor rebinds against its own pool.
            if (baseMaximum <= 0f || maximum < baseMaximum)
                baseMaximum = maximum;
        }

        private float TargetGrowth(float maximum)
        {
            if (baseMaximum <= 0.0001f) return 1f;
            return Mathf.Clamp(maximum / baseMaximum, 1f, Mathf.Max(1f, maxGrowth));
        }

        private void UpdateGrowth(float maximum, float dt)
        {
            if (healthTrack == null || baseTrackWidth <= 0f) return;

            growth = Mathf.MoveTowards(growth, TargetGrowth(maximum),
                Mathf.Max(0.01f, growSpeed) * Mathf.Max(0f, dt));
            ApplyGrowth();
        }

        private void ApplyGrowth()
        {
            if (healthTrack == null || baseTrackWidth <= 0f) return;

            float width = baseTrackWidth * growth;
            if (Mathf.Approximately(healthTrack.sizeDelta.x, width)) return;

            healthTrack.sizeDelta = new Vector2(width, baseTrackHeight);

            if (healthPanel != null)
                healthPanel.sizeDelta = new Vector2(basePanelWidth + (width - baseTrackWidth), basePanelHeight);

            // The numbers are centred on the track, so they widen with it and stay centred.
            if (valueText != null)
                valueText.rectTransform.sizeDelta = new Vector2(width, valueText.rectTransform.sizeDelta.y);
        }

        private void BeginMaximumIncrease(float maximum, float current)
        {
            target = Mathf.Clamp01(current / maximum);
            displayed = Mathf.Clamp(displayed, 0f, target);
            trail = Mathf.Clamp(trail, displayed, 1f);
            hold = 0f;
            regenEnd = 0f;
            StartLevelUpSweep();
        }

        private void StartLevelUpSweep()
        {
            EnsureLevelUpSweep();
            if (levelUpSweep == null) return;

            sweepStart = Time.unscaledTime;
            levelUpSweep.fillAmount = 0f;
            levelUpSweep.color = levelUpGainColor;
            levelUpSweep.gameObject.SetActive(true);
        }

        private void UpdateLevelUpSweep()
        {
            if (levelUpSweep == null || sweepStart < 0f) return;

            float progress = (Time.unscaledTime - sweepStart) / Mathf.Max(0.05f, levelUpSweepSeconds);
            if (progress >= 1f)
            {
                levelUpSweep.fillAmount = 0f;
                levelUpSweep.gameObject.SetActive(false);
                sweepStart = -1f;
                return;
            }

            levelUpSweep.fillAmount = Mathf.Clamp01(progress);
            Color color = levelUpGainColor;
            color.a *= 1f - progress;
            levelUpSweep.color = color;
        }

        // Built from the health fill's own clone so it inherits the bar sprite and its fade banding.
        private void EnsureLevelUpSweep()
        {
            if (levelUpSweep != null || healthFill == null) return;

            GameObject clone = Instantiate(healthFill.gameObject, healthFill.transform.parent);
            clone.name = "LevelUpSweep";
            levelUpSweep = clone.GetComponent<Image>();
            if (levelUpSweep == null) return;

            levelUpSweep.type = Image.Type.Filled;
            levelUpSweep.fillMethod = Image.FillMethod.Horizontal;
            levelUpSweep.fillOrigin = 0;
            levelUpSweep.fillAmount = 0f;
            levelUpSweep.raycastTarget = false;
            levelUpSweep.color = levelUpGainColor;

            // Above the fill, below the number text.
            levelUpSweep.transform.SetSiblingIndex(healthFill.transform.GetSiblingIndex() + 1);
            levelUpSweep.gameObject.SetActive(false);
        }

        private static void SetFill(Image image, float value)
        {
            if (image != null && !Mathf.Approximately(image.fillAmount, value))
                image.fillAmount = value;
        }
    }
}