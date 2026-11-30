using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// One row of the main menu (CONTINUE, NEW VOYAGE…). The Button supplies mouse clicks (and the
/// shared click sound); hovering with the mouse moves the menu selection here.
/// </summary>
[RequireComponent(typeof(Button))]
public sealed class MainMenuItem : MonoBehaviour, IPointerEnterHandler
{
    [SerializeField] TMP_Text label;
    [Tooltip("Optional second line (e.g. the save summary under CONTINUE).")]
    [SerializeField] TMP_Text details;

    Button button;
    // Lazy: the menu may ask for it in its Awake before this row's Awake has run.
    public Button Button => button != null ? button : (button = GetComponent<Button>());
    public TMP_Text Label => label;
    public TMP_Text Details => details;
    public bool Interactable => Button != null && Button.interactable && gameObject.activeInHierarchy;
    public RectTransform Rect => (RectTransform)transform;

    internal MainMenuController Menu { get; set; }
    internal int Index { get; set; }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (Menu != null && Interactable) Menu.Select(Index);
    }

    /// <summary>Same as clicking it (runs the Button's onClick, which also plays the click sound).</summary>
    public void Activate()
    {
        if (Interactable) Button.onClick.Invoke();
    }
}
