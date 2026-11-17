using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PirateGame.UI
{
    /// <summary>
    /// A forged slider: a recessed channel, a brass fill and a struck doubloon for a handle.
    /// Clicking anywhere on the channel jumps the handle there; dragging follows the pointer.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PirateSettingsSlider : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [Header("References")]
        [Tooltip("The clickable channel. Its width defines the full travel of the handle.")]
        [SerializeField] private RectTransform track;
        [SerializeField] private Image fill;
        [SerializeField] private RectTransform handle;
        [SerializeField] private TMP_Text valueLabel;

        [Header("Range")]
        [SerializeField] private float minimum = 0f;
        [SerializeField] private float maximum = 1f;
        [SerializeField] private bool wholeNumbers;

        [Tooltip("Shown after the number, for example \"%\" or \"x\".")]
        [SerializeField] private string suffix = string.Empty;

        [Tooltip("Multiplier applied before printing, so a 0..1 value can read as 0..100.")]
        [SerializeField] private float displayScale = 1f;

        [SerializeField] private float value = 1f;

        private bool dragging;

        /// <summary>Raised continuously while the player clicks or drags.</summary>
        public event Action<float> Changed;

        public float Value { get { return value; } }

        private void Awake()
        {
            ApplyVisuals();
        }

        public void SetValue(float next)
        {
            next = Snap(next);
            if (Mathf.Approximately(value, next)) return;
            value = next;
            ApplyVisuals();
            if (Changed != null) Changed(value);
        }

        public void SetValueWithoutNotify(float next)
        {
            value = Snap(next);
            ApplyVisuals();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            dragging = true;
            Apply(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (dragging) Apply(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            dragging = false;
        }

        private void Apply(PointerEventData eventData)
        {
            if (track == null) return;

            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    track, eventData.position, eventData.pressEventCamera, out local))
            {
                return;
            }

            Rect rect = track.rect;
            float left = -rect.width * track.pivot.x;
            float t = Mathf.Clamp01((local.x - left) / Mathf.Max(1f, rect.width));
            SetValue(Mathf.Lerp(minimum, maximum, t));
        }

        private float Snap(float input)
        {
            float clamped = Mathf.Clamp(input, minimum, maximum);
            return wholeNumbers ? Mathf.Round(clamped) : clamped;
        }

        private void ApplyVisuals()
        {
            float span = maximum - minimum;
            float t = span > 1e-5f ? Mathf.Clamp01((value - minimum) / span) : 0f;

            if (fill != null) fill.fillAmount = t;

            if (handle != null && track != null)
            {
                Rect rect = track.rect;
                float left = -rect.width * track.pivot.x;
                float half = handle.rect.width * 0.5f;
                Vector2 position = handle.anchoredPosition;
                // Inset by half the handle so it never hangs off either end of the channel.
                position.x = left + half + Mathf.Max(0f, rect.width - 2f * half) * t;
                handle.anchoredPosition = position;
            }

            if (valueLabel != null)
            {
                valueLabel.text = (value * displayScale).ToString("0") + suffix;
            }
        }

        /// <summary>Wires the parts from the builder, including the numeric range.</summary>
        public void Bind(RectTransform trackRect, Image fillImage, RectTransform handleRect,
            TMP_Text label, float min, float max, bool integers, string unit, float scale)
        {
            track = trackRect;
            fill = fillImage;
            handle = handleRect;
            valueLabel = label;
            minimum = min;
            maximum = max;
            wholeNumbers = integers;
            suffix = unit;
            displayScale = scale;
            ApplyVisuals();
        }
    }
}
