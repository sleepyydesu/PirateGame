using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PirateGame.UI
{
    /// <summary>
    /// A forged toggle switch for the settings screen: a recessed track, a brass fill that lights the
    /// "on" half, and a struck-steel knob that slides across. Clicking anywhere on the row flips it.
    /// Requires a Button on the same GameObject; the Button only supplies the click, every visual is
    /// driven here so the switch reads as one piece of metal rather than a tinted image.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PirateSettingsToggle : MonoBehaviour
    {
        [Header("Visuals")]
        [SerializeField] private Image fill;
        [SerializeField] private RectTransform knob;
        [SerializeField] private Image knobImage;
        [SerializeField] private TMP_Text stateLabel;

        [Header("Colours")]
        [SerializeField] private Color onFill = new Color(0.780f, 0.604f, 0.275f, 0.92f);
        [SerializeField] private Color offFill = new Color(0.780f, 0.604f, 0.275f, 0.10f);
        [SerializeField] private Color onKnob = new Color(1.000f, 0.953f, 0.824f, 1f);
        [SerializeField] private Color offKnob = new Color(0.588f, 0.631f, 0.667f, 1f);
        [SerializeField] private Color onText = new Color(0.788f, 0.765f, 0.706f, 1f);
        [SerializeField] private Color offText = new Color(0.443f, 0.451f, 0.435f, 1f);

        [Header("Layout")]
        [Tooltip("Knob travel in pixels, measured from the centre of the track to each end.")]
        [SerializeField] private float travel = 18f;
        [SerializeField] private float speed = 14f;

        private bool value = true;
        private float level = 1f;
        private Button button;

        /// <summary>Raised with the new value whenever the player flips the switch.</summary>
        public event Action<bool> Changed;

        public bool Value { get { return value; } }

        private void Awake()
        {
            button = GetComponent<Button>();
            if (button != null) button.onClick.AddListener(Flip);
            level = value ? 1f : 0f;
            ApplyVisuals();
        }

        private void OnDestroy()
        {
            if (button != null) button.onClick.RemoveListener(Flip);
        }

        /// <summary>Sets the switch and raises Changed when the value actually changes.</summary>
        public void SetValue(bool next)
        {
            if (value == next) return;
            value = next;
            if (Changed != null) Changed(value);
        }

        /// <summary>Sets the switch without raising Changed (used when loading saved settings).</summary>
        public void SetValueWithoutNotify(bool next)
        {
            value = next;
            level = next ? 1f : 0f;
            ApplyVisuals();
        }

        public void Flip() { SetValue(!value); }

        private void Update()
        {
            float target = value ? 1f : 0f;
            if (Mathf.Approximately(level, target)) return;

            level = Mathf.MoveTowards(level, target, speed * Time.unscaledDeltaTime);
            ApplyVisuals();
        }

        private void ApplyVisuals()
        {
            if (fill != null) fill.color = Color.Lerp(offFill, onFill, level);

            if (knob != null)
            {
                Vector2 position = knob.anchoredPosition;
                position.x = Mathf.Lerp(-travel, travel, level);
                knob.anchoredPosition = position;
            }

            if (knobImage != null) knobImage.color = Color.Lerp(offKnob, onKnob, level);

            if (stateLabel != null)
            {
                stateLabel.text = value ? "ON" : "OFF";
                stateLabel.color = Color.Lerp(offText, onText, level);
            }
        }

        /// <summary>Wires the parts from the builder; everything stays serialized on the component.</summary>
        public void Bind(Image fillImage, RectTransform knobRect, Image knobGraphic, TMP_Text state)
        {
            fill = fillImage;
            knob = knobRect;
            knobImage = knobGraphic;
            stateLabel = state;
            ApplyVisuals();
        }
    }
}
