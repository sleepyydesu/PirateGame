using PirateGame.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Main menu: CONTINUE · NEW VOYAGE · LOAD GAME · SETTINGS · CREDITS · QUIT.
///
///  • W/S, arrows, D-pad or left stick move the selection; E, Enter, Space or gamepad South select;
///    the mouse hovers/clicks rows directly. Escape closes the credits / confirmation.
///  • CONTINUE and LOAD GAME load the save (last torch's scene, player at that torch). They are
///    disabled when there is no save. The single save slot means both do the same for now.
///  • NEW VOYAGE asks for confirmation when a save exists, then wipes it and loads the first scene.
///  • SETTINGS opens the shared settings screen (PirateSettingsMenu) in this scene.
///
/// Built by Tools > Pirate Game > Build Main Menu Scene.
/// </summary>
public sealed class MainMenuController : MonoBehaviour
{
    public const string SceneName = "MainMenu";

    [Header("Scenes")]
    [Tooltip("Scene for NEW VOYAGE, and for CONTINUE when the save has no checkpoint yet.")]
    [SerializeField] string firstGameplayScene = "TestScene";

    [Header("Menu rows (top to bottom)")]
    [SerializeField] MainMenuItem continueItem;
    [SerializeField] MainMenuItem newVoyageItem;
    [SerializeField] MainMenuItem loadGameItem;
    [SerializeField] MainMenuItem settingsItem;
    [SerializeField] MainMenuItem creditsItem;
    [SerializeField] MainMenuItem quitItem;

    [Header("Visuals")]
    [Tooltip("Red banner behind the last clicked menu row.")]
    [SerializeField] RectTransform selectionBanner;

    [Tooltip("Skull marker that follows the hovered or focused menu row.")]
    [SerializeField] RectTransform skullMarker;
    [SerializeField] TMP_Text versionText;
    [SerializeField] Color labelNormal = new Color(0.80f, 0.75f, 0.64f, 1f);
    [SerializeField] Color labelSelected = new Color(0.97f, 0.92f, 0.82f, 1f);
    [SerializeField] Color labelDisabled = new Color(0.42f, 0.40f, 0.36f, 1f);

    [Header("Panels")]
    [SerializeField] PirateSettingsMenu settingsMenu;
    [SerializeField] GameObject creditsPanel;
    [SerializeField] Button creditsCloseButton;
    [SerializeField] GameObject confirmPanel;
    [SerializeField] Button confirmYesButton;
    [SerializeField] Button confirmNoButton;
    [SerializeField] CheckpointSelectionUI checkpointSelectionUI;

    const float RepeatDelay = 0.35f;
    const float RepeatRate = 0.11f;

    MainMenuItem[] items;
    int selected = -1;       // Current hovered/focused item (skull)
    int bannerSelected = -1; // Last clicked/activated item (banner)

    int heldDirection;
    float nextRepeat;

    float bannerVelocity;
    float skullVelocity;
    bool leaving;
    int confirmChoice; // 0 = yes, 1 = no

    // ------------------------------------------------------------------ lifecycle

    void Awake()
    {
        // The menu always reflects what is on disk: anything a previous play session didn't save
        // (quit/died before a torch) is gone, exactly like quitting the game.
        SaveSystem.ReloadFromDisk();
        Time.timeScale = 1f;

        items = new[] { continueItem, newVoyageItem, loadGameItem, settingsItem, creditsItem, quitItem };
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] == null) continue;
            items[i].Menu = this;
            items[i].Index = i;
        }

        Hook(continueItem, ContinueVoyage);
        Hook(loadGameItem, OpenLoadGame);
        Hook(newVoyageItem, NewVoyage);
        Hook(settingsItem, OpenSettings);
        Hook(creditsItem, OpenCredits);
        Hook(quitItem, Quit);

        if (creditsCloseButton != null) creditsCloseButton.onClick.AddListener(CloseCredits);
        if (confirmYesButton != null) confirmYesButton.onClick.AddListener(StartNewVoyage);
        if (confirmNoButton != null) confirmNoButton.onClick.AddListener(CloseConfirm);
    }

    void Start()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (versionText != null) versionText.text = "v" + Application.version;
        if (creditsPanel != null) creditsPanel.SetActive(false);
        if (confirmPanel != null) confirmPanel.SetActive(false);

        Refresh();
        Select(FirstInteractable(SaveSystem.HasSave ? 0 : 1, +1), snap: true);
    }

    void Hook(MainMenuItem item, UnityEngine.Events.UnityAction action)
    {
        if (item == null || item.Button == null)
            return;

        // Clicking commits the current selection to the red banner.
        item.Button.onClick.AddListener(() => CommitSelection(item.Index));

        // Execute the original menu action.
        item.Button.onClick.AddListener(action);
    }

    /// <summary>Enables CONTINUE / LOAD GAME only when a save exists and fills in the save summary.</summary>
    public void Refresh()
    {
        bool hasSave = SaveSystem.HasSave;
        SetInteractable(continueItem, hasSave);
        SetInteractable(loadGameItem, hasSave);

        if (continueItem != null && continueItem.Details != null)
        {
            continueItem.Details.text = hasSave ? DescribeSave(SaveSystem.Data) : "";
            continueItem.Details.gameObject.SetActive(hasSave);
        }
        UpdateLabels();
    }

    static string DescribeSave(SaveData d)
    {
        int level = d.progression.hasData ? Mathf.Max(1, d.progression.level) : 1;
        int doubloons = d.progression.hasData ? d.progression.doubloons : 0;
        string where = string.IsNullOrEmpty(d.lastCheckpointId) ? "Start of voyage" : "Last checkpoint";
        return $"Level {level} · {doubloons:N0} doubloons · {where}";
    }

    static void SetInteractable(MainMenuItem item, bool on)
    {
        if (item != null && item.Button != null) item.Button.interactable = on;
    }

    // ------------------------------------------------------------------ input

    void Update()
    {
        if (leaving || CheckpointRespawn.IsBusy) return;
        if (settingsMenu != null && settingsMenu.IsOpen) return; // the settings screen owns input
        if (checkpointSelectionUI != null && checkpointSelectionUI.IsOpen)
            return;

        Keyboard kb = Keyboard.current;
        Gamepad pad = Gamepad.current;

        bool confirmOpen = confirmPanel != null && confirmPanel.activeSelf;
        bool creditsOpen = creditsPanel != null && creditsPanel.activeSelf;

        bool back = (kb != null && kb.escapeKey.wasPressedThisFrame) || (pad != null && pad.buttonEast.wasPressedThisFrame);
        bool submit = (kb != null && (kb.eKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame ||
                                      kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame))
                      || (pad != null && pad.buttonSouth.wasPressedThisFrame);

        if (creditsOpen)
        {
            if (back || submit)
            {
                UIClickSounds.Play(UISound.Back); // closed by key, not by a button press
                CloseCredits();
            }
            return;
        }

        if (confirmOpen)
        {
            int h = ReadDirection(kb, pad, horizontal: true);
            if (h != 0) SetConfirmChoice(h < 0 ? 0 : 1);
            if (back)
            {
                UIClickSounds.Play(UISound.Back);
                CloseConfirm();
            }
            else if (submit) (confirmChoice == 0 ? confirmYesButton : confirmNoButton)?.onClick.Invoke();
            return;
        }

        int dir = ReadDirection(kb, pad, horizontal: false);
        if (dir != 0) Select(FirstInteractable(selected + dir, dir));
        if (submit && selected >= 0 && items[selected] != null) items[selected].Activate();
    }

    /// <summary>-1/+1 on the first press and then at a repeat rate while held; 0 otherwise.
    /// Vertical: -1 = up. Horizontal: -1 = left.</summary>
    int ReadDirection(Keyboard kb, Gamepad pad, bool horizontal)
    {
        int raw = 0;
        if (horizontal)
        {
            if ((kb != null && (kb.aKey.isPressed || kb.leftArrowKey.isPressed)) || (pad != null && (pad.dpad.left.isPressed || pad.leftStick.x.ReadValue() < -0.5f))) raw = -1;
            else if ((kb != null && (kb.dKey.isPressed || kb.rightArrowKey.isPressed)) || (pad != null && (pad.dpad.right.isPressed || pad.leftStick.x.ReadValue() > 0.5f))) raw = 1;
        }
        else
        {
            if ((kb != null && (kb.wKey.isPressed || kb.upArrowKey.isPressed)) || (pad != null && (pad.dpad.up.isPressed || pad.leftStick.y.ReadValue() > 0.5f))) raw = -1;
            else if ((kb != null && (kb.sKey.isPressed || kb.downArrowKey.isPressed)) || (pad != null && (pad.dpad.down.isPressed || pad.leftStick.y.ReadValue() < -0.5f))) raw = 1;
        }

        if (raw == 0) { heldDirection = 0; return 0; }
        float now = Time.unscaledTime;
        if (raw != heldDirection)
        {
            heldDirection = raw;
            nextRepeat = now + RepeatDelay;
            return raw;
        }
        if (now >= nextRepeat)
        {
            nextRepeat = now + RepeatRate;
            return raw;
        }
        return 0;
    }

    // ------------------------------------------------------------------ selection

    int FirstInteractable(int start, int step)
    {
        if (items == null || items.Length == 0) return -1;
        step = step < 0 ? -1 : 1;
        for (int n = 0; n < items.Length; n++)
        {
            int i = ((start + step * n) % items.Length + items.Length) % items.Length; // wraps around
            if (items[i] != null && items[i].Interactable) return i;
        }
        return -1;
    }

    public void Select(int index) => Select(index, snap: false);

    void Select(int index, bool snap)
    {
        if (index < 0 || index >= items.Length || items[index] == null)
            return;

        selected = index;

        UpdateLabels();

        if (snap)
        {
            bannerSelected = index;

            if (selectionBanner != null)
            {
                Vector2 p = selectionBanner.anchoredPosition;
                p.y = items[index].Rect.anchoredPosition.y;
                selectionBanner.anchoredPosition = p;
            }

            if (skullMarker != null && skullMarker.parent != null)
            {
                Vector3 localPos = skullMarker.localPosition;

                localPos.y = TargetSkullY();

                skullMarker.localPosition = localPos;
            }
        }
    }

    public void CommitSelection(int index)
    {
        if (index < 0 || index >= items.Length || items[index] == null)
            return;

        // Move the banner's target only when clicked or activated.
        bannerSelected = index;
    }

    void UpdateLabels()
    {
        if (items == null) return;
        for (int i = 0; i < items.Length; i++)
        {
            MainMenuItem item = items[i];
            if (item == null || item.Label == null) continue;
            item.Label.color = !item.Interactable ? labelDisabled : i == selected ? labelSelected : labelNormal;
        }
    }

    float TargetBannerY()
    {
        if (bannerSelected < 0 || items[bannerSelected] == null)
            return 0f;

        return items[bannerSelected].Rect.anchoredPosition.y;
    }

    float TargetSkullY()
    {
        if (selected < 0 || items[selected] == null || skullMarker == null)
            return 0f;

        // Convert the menu item's world position into the skull's parent space.
        return skullMarker.parent.InverseTransformPoint(
            items[selected].Rect.position
        ).y;
    }
    void LateUpdate()
    {
        // Skull follows hover / keyboard / controller selection.
        if (skullMarker != null && selected >= 0)
        {
            Vector3 p = skullMarker.localPosition;

            p.y = Mathf.SmoothDamp(
                p.y,
                TargetSkullY(),
                ref skullVelocity,
                0.07f,
                Mathf.Infinity,
                Time.unscaledDeltaTime
            );

            skullMarker.localPosition = p;
        }

        // Red banner follows only committed selection.
        if (selectionBanner != null && bannerSelected >= 0)
        {
            Vector2 p = selectionBanner.anchoredPosition;

            p.y = Mathf.SmoothDamp(
                p.y,
                TargetBannerY(),
                ref bannerVelocity,
                0.07f,
                Mathf.Infinity,
                Time.unscaledDeltaTime
            );

            selectionBanner.anchoredPosition = p;
        }
    }

    // ------------------------------------------------------------------ actions

    void ContinueVoyage()
    {
        if (leaving || !SaveSystem.HasSave) return;
        leaving = true;
        CheckpointRespawn.ContinueGame(firstGameplayScene);
    }

    void OpenLoadGame()
    {
        if (leaving || !SaveSystem.HasSave)
            return;

        if (checkpointSelectionUI == null)
        {
            Debug.LogWarning("[MainMenu] Checkpoint Selection UI is not assigned.", this);
            return;
        }

        checkpointSelectionUI.Open(
            OnCheckpointSelected,
            OnCheckpointSelectionClosed
        );
    }

    void OnCheckpointSelected(string checkpointId)
    {
        if (leaving)
            return;

        bool started = CheckpointRespawn.LoadAtCheckpoint(
            checkpointId,
            firstGameplayScene
        );

        if (started)
        {
            leaving = true;
        }
    }

    void OnCheckpointSelectionClosed()
    {
        // Return control to the existing main menu.
    }

    void NewVoyage()
    {
        if (leaving) return;
        if (SaveSystem.HasSave && confirmPanel != null)
        {
            confirmPanel.SetActive(true);
            SetConfirmChoice(1); // default to "no": wiping a save should take a deliberate choice
            return;
        }
        StartNewVoyage();
    }

    void StartNewVoyage()
    {
        if (leaving) return;
        leaving = true;
        if (confirmPanel != null) confirmPanel.SetActive(false);
        CheckpointRespawn.StartNewGame(firstGameplayScene);
    }

    void CloseConfirm()
    {
        if (confirmPanel != null) confirmPanel.SetActive(false);
    }

    void SetConfirmChoice(int choice)
    {
        confirmChoice = choice;
        // Reuse the Button's own highlight colours to show the keyboard choice.
        Highlight(confirmYesButton, choice == 0);
        Highlight(confirmNoButton, choice == 1);
    }

    static void Highlight(Button b, bool on)
    {
        if (b == null || b.targetGraphic == null) return;
        b.targetGraphic.CrossFadeColor(on ? b.colors.highlightedColor : b.colors.normalColor, 0.08f, true, true);
    }

    void OpenSettings()
    {
        if (settingsMenu != null) settingsMenu.Open();
        else Debug.LogWarning("[MainMenu] No settings screen in this scene.", this);
    }

    void OpenCredits()
    {
        if (creditsPanel != null) creditsPanel.SetActive(true);
    }

    void CloseCredits()
    {
        if (creditsPanel != null) creditsPanel.SetActive(false);
    }

    void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
