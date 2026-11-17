using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using PirateGame.Combat;
using PirateGame.PlayerV2;

namespace PirateGame.UI
{
    /// <summary>
    /// The styled settings screen: four forged tabs over one blackened-steel window.
    ///
    /// Every option here is wired to something that already exists in the build, so nothing on this
    /// screen is decorative:
    ///   GAMEPLAY  HUD visibility, enemy health bars, blood splatter
    ///   CONTROLS  full rebinding of PlayerControls_V2, conflict-checked and saved to PlayerPrefs
    ///   CAMERA    look sensitivity, invert vertical look, camera shake
    ///   AUDIO     master volume (AudioListener.volume - the project has no AudioMixer)
    ///
    /// F1 opens and closes it, Escape closes it. While it is open the game is paused with
    /// Time.timeScale = 0, the cursor is released and gameplay input is switched off.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(200)]
    public sealed class PirateSettingsMenu : MonoBehaviour
    {
        [Header("Shell")]
        [SerializeField] private CanvasGroup group;
        [SerializeField] private GameObject window;

        [Header("Tabs")]
        [SerializeField] private Button[] tabButtons = new Button[4];
        [SerializeField] private Image[] tabPlates = new Image[4];
        [SerializeField] private Image[] tabAccents = new Image[4];
        [SerializeField] private TMP_Text[] tabLabels = new TMP_Text[4];
        [SerializeField] private GameObject[] pages = new GameObject[4];

        [Header("Gameplay tab")]
        [SerializeField] private PirateSettingsToggle showHudToggle;
        [SerializeField] private PirateSettingsToggle enemyBarsToggle;
        [SerializeField] private PirateSettingsToggle bloodToggle;

        [Header("Camera tab")]
        [SerializeField] private PirateSettingsSlider sensitivitySlider;
        [SerializeField] private PirateSettingsToggle invertToggle;
        [SerializeField] private PirateSettingsToggle shakeToggle;

        [Header("Audio tab")]
        [SerializeField] private PirateSettingsSlider volumeSlider;

        [Header("Controls tab")]
        [SerializeField] private RectTransform bindingContent;
        [SerializeField] private GameObject bindingRowTemplate;
        [SerializeField] private ScrollRect bindingScroll;
        [SerializeField] private TMP_Text bindingStatus;
        [SerializeField] private Button resetBindingsButton;

        [Header("Footer")]
        [SerializeField] private Button restoreDefaultsButton;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button closeButtonTop;

        [Header("Behaviour")]
        [Tooltip("Used when the scene has no player (main menu): the same actions asset the player uses, " +
                 "so bindings changed here are saved under the same key and applied in game.")]
        [SerializeField] private InputActionAsset fallbackActions;

        [SerializeField] private Key toggleKey = Key.F1;
        [SerializeField] private bool blockWhileDead = true;
        [SerializeField] private float bindingRowGap = 4f;

        private static readonly Color TabPlateIdle = new Color(0.42f, 0.45f, 0.49f, 1f);
        private static readonly Color TabPlateActive = Color.white;
        private static readonly Color TabLabelIdle = new Color(0.47f, 0.49f, 0.48f, 1f);
        private static readonly Color TabLabelActive = new Color(0.937f, 0.914f, 0.847f, 1f);

        private const string HintIdle =
            "Click CHANGE, then press a new key or mouse button. Escape cancels the change.";

        // ---- runtime state --------------------------------------------------
        private bool open;
        private int currentTab;
        private float previousTimeScale = 1f;
        private CursorLockMode previousCursorLock;
        private bool previousCursorVisible;
        private bool cameraMapWasEnabled;

        private PlayerInput playerInput;
        private PlayerInputReader reader;
        private InputActionAsset asset;
        private InputActionMap playerMap;
        private InputActionMap cameraMap;
        private Health playerHealth;

        private InputActionRebindingExtensions.RebindingOperation operation;
        private PirateSettingsBindingRow listeningRow;
        private readonly List<PirateSettingsBindingRow> rows = new List<PirateSettingsBindingRow>();
        private readonly List<InputAction> rowActions = new List<InputAction>();
        private readonly List<int> rowBindings = new List<int>();

        public bool IsOpen { get { return open; } }

        // ---------------------------------------------------------------------
        // Lifecycle
        // ---------------------------------------------------------------------

        private void Start()
        {
            EnsureInput();

            PirateSettingsStore.Load();
            PirateSettingsStore.ApplyAll();

            HookWidgets();
            PushValuesToWidgets();

            BuildBindingRows();
            SelectTab(0);
            SetVisible(false);
        }

        private void Update()
        {
            // A key press belongs to the rebind while one is running, never to the menu toggle.
            if (operation != null) return;

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;

            bool togglePressed = keyboard[toggleKey].wasPressedThisFrame;
            if (togglePressed)
            {
                if (open) Close();
                else Open();
                return;
            }

            if (open && keyboard.escapeKey.wasPressedThisFrame) Close();
        }

        private void OnDisable()
        {
            if (open) Close();
        }

        // ---------------------------------------------------------------------
        // Open / close
        // ---------------------------------------------------------------------

        public void Open()
        {
            if (open) return;

            EnsureInput();

            if (blockWhileDead && playerHealth != null && playerHealth.IsDead) return;

            open = true;
            previousTimeScale = Time.timeScale <= 0f ? 1f : Time.timeScale;
            previousCursorLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;

            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            cameraMapWasEnabled = cameraMap != null && cameraMap.enabled;
            SetGameplayActive(false);

            PushValuesToWidgets();
            RefreshBindingLabels();
            SetStatus(HintIdle);
            SelectTab(currentTab);
            SetVisible(true);
        }

        public void Close()
        {
            if (!open) return;
            open = false;

            CancelRebind();

            Time.timeScale = previousTimeScale;
            Cursor.lockState = previousCursorLock;
            Cursor.visible = previousCursorVisible;

            SetGameplayActive(true);
            SetVisible(false);
        }

        private void SetVisible(bool visible)
        {
            if (window != null) window.SetActive(visible);

            if (group == null) return;
            group.alpha = visible ? 1f : 0f;
            group.interactable = visible;
            group.blocksRaycasts = visible;
        }

        private void SetGameplayActive(bool active)
        {
            if (reader != null) reader.SetGameplayEnabled(active);

            if (cameraMap == null) return;
            if (active)
            {
                if (cameraMapWasEnabled) cameraMap.Enable();
            }
            else
            {
                cameraMap.Disable();
            }
        }

        // ---------------------------------------------------------------------
        // Wiring
        // ---------------------------------------------------------------------

        private void EnsureInput()
        {
            if (playerInput == null) playerInput = FindAnyObjectByType<PlayerInput>();
            if (playerInput != null && asset == null) asset = playerInput.actions;
            if (asset == null && fallbackActions != null)
            {
                // No player here (main menu): edit the shared asset, with the saved bindings applied.
                asset = fallbackActions;
                PlayerControlsMenu.LoadSavedBindings(asset);
            }

            if (asset != null)
            {
                if (playerMap == null) playerMap = asset.FindActionMap("Player", false);
                if (cameraMap == null) cameraMap = asset.FindActionMap("CameraControls", false);
            }

            if (reader == null && playerInput != null) reader = playerInput.GetComponent<PlayerInputReader>();

            if (playerHealth == null)
            {
                GameObject tagged = null;
                try { tagged = GameObject.FindGameObjectWithTag("Player"); } catch (UnityException) { }
                if (tagged != null) playerHealth = tagged.GetComponentInChildren<Health>();
            }
        }

        private void HookWidgets()
        {
            for (int i = 0; i < tabButtons.Length; i++)
            {
                if (tabButtons[i] == null) continue;
                int index = i;
                tabButtons[i].onClick.AddListener(delegate { SelectTab(index); });
            }

            if (showHudToggle != null) showHudToggle.Changed += PirateSettingsStore.SetHudVisible;
            if (enemyBarsToggle != null) enemyBarsToggle.Changed += PirateSettingsStore.SetEnemyBarsVisible;
            if (bloodToggle != null) bloodToggle.Changed += PirateSettingsStore.SetBloodEnabled;
            if (invertToggle != null) invertToggle.Changed += PirateSettingsStore.SetInvertLook;
            if (shakeToggle != null) shakeToggle.Changed += PirateSettingsStore.SetCameraShakeEnabled;
            if (sensitivitySlider != null) sensitivitySlider.Changed += PirateSettingsStore.SetLookSensitivity;
            if (volumeSlider != null) volumeSlider.Changed += PirateSettingsStore.SetMasterVolume;

            if (restoreDefaultsButton != null) restoreDefaultsButton.onClick.AddListener(RestoreDefaults);
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (closeButtonTop != null) closeButtonTop.onClick.AddListener(Close);
            if (resetBindingsButton != null) resetBindingsButton.onClick.AddListener(ResetBindings);
        }

        /// <summary>Copies the stored values into the widgets without firing their Changed events.</summary>
        private void PushValuesToWidgets()
        {
            if (showHudToggle != null) showHudToggle.SetValueWithoutNotify(PirateSettingsStore.HudVisible);
            if (enemyBarsToggle != null) enemyBarsToggle.SetValueWithoutNotify(PirateSettingsStore.EnemyBarsVisible);
            if (bloodToggle != null) bloodToggle.SetValueWithoutNotify(PirateSettingsStore.BloodEnabled);
            if (invertToggle != null) invertToggle.SetValueWithoutNotify(PirateSettingsStore.InvertLook);
            if (shakeToggle != null) shakeToggle.SetValueWithoutNotify(PirateSettingsStore.CameraShakeEnabled);
            if (sensitivitySlider != null) sensitivitySlider.SetValueWithoutNotify(PirateSettingsStore.LookSensitivity);
            if (volumeSlider != null) volumeSlider.SetValueWithoutNotify(PirateSettingsStore.MasterVolume);
        }

        // ---------------------------------------------------------------------
        // Tabs
        // ---------------------------------------------------------------------

        public void SelectTab(int index)
        {
            if (pages == null || pages.Length == 0) return;
            currentTab = Mathf.Clamp(index, 0, pages.Length - 1);

            for (int i = 0; i < pages.Length; i++)
            {
                if (pages[i] != null) pages[i].SetActive(i == currentTab);
            }

            for (int i = 0; i < tabButtons.Length; i++)
            {
                bool active = i == currentTab;
                if (i < tabPlates.Length && tabPlates[i] != null)
                    tabPlates[i].color = active ? TabPlateActive : TabPlateIdle;
                if (i < tabAccents.Length && tabAccents[i] != null)
                    tabAccents[i].enabled = active;
                if (i < tabLabels.Length && tabLabels[i] != null)
                    tabLabels[i].color = active ? TabLabelActive : TabLabelIdle;
            }

            if (currentTab == 1) RefreshBindingLabels();
        }

        // ---------------------------------------------------------------------
        // Binding rows
        // ---------------------------------------------------------------------

        private void BuildBindingRows()
        {
            if (bindingRowTemplate == null || bindingContent == null) return;
            if (playerMap == null) return;

            bindingRowTemplate.SetActive(false);

            float rowHeight = 30f;
            RectTransform templateRect = bindingRowTemplate.GetComponent<RectTransform>();
            if (templateRect != null) rowHeight = templateRect.sizeDelta.y;

            float cursor = 0f;

            foreach (InputAction action in playerMap.actions)
            {
                for (int i = 0; i < action.bindings.Count; i++)
                {
                    // Composite wrappers and chord parts are not separately rebindable lines.
                    if (action.bindings[i].isComposite) continue;

                    GameObject clone = Instantiate(bindingRowTemplate, bindingContent);
                    clone.name = "Bind " + action.name + " " + i;
                    clone.SetActive(true);

                    PirateSettingsBindingRow row = clone.GetComponent<PirateSettingsBindingRow>();
                    if (row == null) { Destroy(clone); continue; }

                    RectTransform rect = clone.GetComponent<RectTransform>();
                    rect.anchoredPosition = new Vector2(0f, -cursor);
                    cursor += rowHeight + bindingRowGap;

                    InputAction capturedAction = action;
                    int capturedIndex = i;
                    if (row.ChangeButton != null)
                    {
                        row.ChangeButton.onClick.AddListener(
                            delegate { StartRebind(capturedAction, capturedIndex, row); });
                    }

                    rows.Add(row);
                    rowActions.Add(action);
                    rowBindings.Add(i);
                }
            }

            bindingContent.sizeDelta = new Vector2(bindingContent.sizeDelta.x, Mathf.Max(cursor, 1f));
            if (bindingScroll != null) bindingScroll.verticalNormalizedPosition = 1f;

            RefreshBindingLabels();
            SetStatus(HintIdle);
        }

        private void RefreshBindingLabels()
        {
            for (int i = 0; i < rows.Count && i < rowActions.Count; i++)
            {
                InputAction action = rowActions[i];
                InputBinding binding = action.bindings[rowBindings[i]];

                string name = Spaced(action.name);
                if (binding.isPartOfComposite && !string.IsNullOrEmpty(binding.name))
                    name += " / " + Spaced(binding.name);

                rows[i].SetContent(name, action.GetBindingDisplayString(rowBindings[i]));
                rows[i].SetListening(false);
            }
        }

        /// <summary>"DrawWeapon" reads as a variable name, not a label: split it into words here.</summary>
        private static string Spaced(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;

            System.Text.StringBuilder text = new System.Text.StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char letter = value[i];
                if (i > 0 && char.IsUpper(letter) && !char.IsUpper(value[i - 1]) && value[i - 1] != ' ')
                    text.Append(' ');
                text.Append(letter);
            }

            return text.ToString();
        }

        private void StartRebind(InputAction action, int index, PirateSettingsBindingRow row)
        {
            if (operation != null || action == null) return;
            EnsureInput();

            if (listeningRow != null) listeningRow.SetListening(false);
            listeningRow = row;
            if (listeningRow != null) listeningRow.SetListening(true);

            // The map must be off while sampling, otherwise the press it records also drives the hero.
            if (reader != null) reader.SetGameplayEnabled(false);
            action.actionMap?.Disable();
            action.Disable();

            string rollback = asset != null ? asset.SaveBindingOverridesAsJson() : string.Empty;

            InputBinding binding = action.bindings[index];
            bool modifier = binding.isPartOfComposite &&
                binding.name.StartsWith("modifier", StringComparison.OrdinalIgnoreCase);

            SetStatus(modifier
                ? "Press a new modifier key for " + action.name + ". Escape cancels."
                : "Press a new key or mouse button for " + action.name + ". Escape cancels.");

            operation = action.PerformInteractiveRebinding(index)
                .WithExpectedControlType("Button")
                .WithControlsHavingToMatchPath("<Keyboard>")
                .WithControlsExcluding("<Keyboard>/escape")
                .WithControlsExcluding("<Keyboard>/f1")
                .WithCancelingThrough("<Keyboard>/escape")
                .WithTimeout(15f)
                .OnMatchWaitForAnother(0.1f)
                .OnCancel(op => FinishRebind(op, rollback, false))
                .OnComplete(op => FinishRebind(op, rollback, true));

            if (!modifier) operation.WithControlsHavingToMatchPath("<Mouse>");
            operation.Start();
        }

        private void FinishRebind(InputActionRebindingExtensions.RebindingOperation op,
            string rollback, bool completed)
        {
            if (op != null) op.Dispose();
            operation = null;

            if (listeningRow != null) listeningRow.SetListening(false);
            listeningRow = null;

            string problem = null;

            if (completed && asset != null)
            {
                problem = FindConflict();
                if (problem != null)
                {
                    asset.LoadBindingOverridesFromJson(rollback);
                }
                else
                {
                    string key = PirateSettingsStore.BindingSaveKey(asset);
                    PlayerPrefs.SetString(key, asset.SaveBindingOverridesAsJson());
                    PlayerPrefs.Save();
                }
            }

            if (playerMap != null) playerMap.Enable();

            // The rebind may have completed while the menu was closing.
            if (open && reader != null) reader.SetGameplayEnabled(false);

            RefreshBindingLabels();

            if (problem != null) SetStatus(problem + " Previous binding restored.");
            else if (completed) SetStatus("Controls saved.");
            else SetStatus("Change cancelled.");
        }

        private void CancelRebind()
        {
            if (operation == null) return;
            operation.Cancel();
        }

        /// <summary>
        /// Rejects a binding that would collide with another action. Movement directions count as
        /// plain keys; chord parts are matched as "modifier + primary" pairs.
        /// </summary>
        private string FindConflict()
        {
            if (playerMap == null) return null;

            Dictionary<string, string> used = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> modifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (InputAction action in playerMap.actions)
            {
                for (int i = 0; i < action.bindings.Count; i++)
                {
                    InputBinding binding = action.bindings[i];
                    string modifier = string.Empty;
                    string primary;

                    if (binding.isComposite)
                    {
                        if (action.name == "Move") continue;
                        primary = string.Empty;
                        for (int j = i + 1;
                             j < action.bindings.Count && action.bindings[j].isPartOfComposite; j++)
                        {
                            InputBinding part = action.bindings[j];
                            if (part.name.Equals("modifier", StringComparison.OrdinalIgnoreCase))
                                modifier = part.effectivePath;
                            else
                                primary = part.effectivePath;
                        }

                        if (string.IsNullOrEmpty(modifier) || string.IsNullOrEmpty(primary))
                            return "A combination needs two buttons.";
                        if (modifier.Equals(primary, StringComparison.OrdinalIgnoreCase))
                            return "A combination needs two different buttons.";

                        modifiers.Add(modifier);
                    }
                    else if (binding.isPartOfComposite)
                    {
                        // Movement directions behave like plain keys; other chord parts belong to
                        // their composite and were handled above.
                        if (action.name != "Move") continue;
                        primary = binding.effectivePath;
                    }
                    else
                    {
                        primary = binding.effectivePath;
                    }

                    if (string.IsNullOrEmpty(primary)) continue;

                    string signature = modifier + "|" + primary;
                    string owner;
                    if (used.TryGetValue(signature, out owner) && owner != action.name)
                        return "That binding is already used by " + owner + ".";

                    used[signature] = action.name;
                }
            }

            // A press action sitting on a modifier key would fire before the chord could complete.
            foreach (InputAction action in playerMap.actions)
            {
                if (action.name == "Move" || action.name == "Sprint" || action.name == "Defense") continue;

                foreach (InputBinding binding in action.bindings)
                {
                    if (binding.isComposite || binding.isPartOfComposite) continue;
                    if (string.IsNullOrEmpty(binding.effectivePath)) continue;
                    if (!modifiers.Contains(binding.effectivePath)) continue;

                    return "That key is used as a modifier by another action.";
                }
            }

            return null;
        }

        private void ResetBindings()
        {
            if (asset == null) return;

            CancelRebind();
            asset.RemoveAllBindingOverrides();

            string key = PirateSettingsStore.BindingSaveKey(asset);
            if (!string.IsNullOrEmpty(key))
            {
                PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }

            if (reader != null) reader.Clear();
            RefreshBindingLabels();
            SetStatus("Default controls restored.");
        }

        private void RestoreDefaults()
        {
            PirateSettingsStore.RestoreDefaults();
            PushValuesToWidgets();
            SetStatus("Every option is back to its default.");
        }

        private void SetStatus(string message)
        {
            if (bindingStatus != null) bindingStatus.text = message;
        }
    }
}
