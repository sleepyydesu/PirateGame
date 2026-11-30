using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PirateGame.UI
{
    /// <summary>
    /// Selection look for one main-menu button: the crimson ribbon fades in and slides in from
    /// the left, the skull appears, and the label brightens to cream.
    ///
    /// Hovering with the mouse selects the button too, so mouse, keyboard and gamepad all share
    /// one highlight and it can never be on two buttons at once.
    /// </summary>
    [RequireComponent(typeof(UnityEngine.UI.Selectable))]
    public sealed class MenuButtonFX : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerEnterHandler
    {
        [Header("Parts (children of this button)")]
        [SerializeField] private CanvasGroup ribbon;   // Ribbon image with a CanvasGroup
        [SerializeField] private CanvasGroup skull;    // Skull image with a CanvasGroup
        [SerializeField] private TMP_Text label;

        [Header("Look")]
        [SerializeField] private Color normalInk = new Color32(0xA8, 0x9A, 0x7E, 0xFF);
        [SerializeField] private Color selectedInk = new Color32(0xF6, 0xE7, 0xC4, 0xFF);
        [SerializeField] private float slideDistance = 16f;
        [SerializeField, Min(0.01f)] private float duration = 0.22f;

        private RectTransform ribbonRect;
        private Vector2 ribbonHome;
        private float t;        // 0 = unselected, 1 = selected
        private float target;

        private void Awake()
        {
            if (ribbon != null)
            {
                ribbonRect = (RectTransform)ribbon.transform;
                ribbonHome = ribbonRect.anchoredPosition;
            }
            Apply(0f);
        }

        private void OnDisable()
        {
            t = target = 0f;
            Apply(0f);
        }

        public void OnSelect(BaseEventData eventData) => target = 1f;
        public void OnDeselect(BaseEventData eventData) => target = 0f;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(gameObject);
        }

        private void Update()
        {
            if (Mathf.Approximately(t, target))
                return;

            t = Mathf.MoveTowards(t, target, Time.unscaledDeltaTime / duration);
            Apply(t);
        }

        private void Apply(float value)
        {
            float eased = 1f - (1f - value) * (1f - value); // ease-out

            if (ribbon != null)
            {
                ribbon.alpha = eased;
                ribbonRect.anchoredPosition = ribbonHome + new Vector2(-slideDistance * (1f - eased), 0f);
            }

            if (skull != null)
                skull.alpha = eased;

            if (label != null)
                label.color = Color.Lerp(normalInk, selectedInk, eased);
        }
    }
}
