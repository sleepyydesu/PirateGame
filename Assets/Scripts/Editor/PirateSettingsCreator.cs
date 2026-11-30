#if UNITY_EDITOR
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using PirateGame.PlayerV2;

namespace PirateGame.UI.Editor
{
    /// <summary>
    /// Builds the settings screen in the dark-fantasy idiom: one open column of flat option lines
    /// beneath a row of carved stone tabs.
    ///
    /// The reference layout is a console-style sheet, so there is no window plate, no heading and no
    /// ornamental chrome around the options - the tabs name the page, the lines carry the options,
    /// and only the line under the pointer is lit. Everything else is carried by the material:
    /// charcoal stone, pitted steel, bone lettering and a single blood-red accent.
    ///
    /// GAMEPLAY  Interface · Enemy health bars · Gore and blood
    /// CONTROLS  Rebinding of every PlayerControls_V2 binding, conflict checked
    /// CAMERA    Look sensitivity · Invert vertical look · Camera shake
    /// AUDIO     Master volume (AudioListener.volume - the project has no AudioMixer)
    ///
    /// All artwork is painted procedurally through <see cref="PirateUiPaint"/> so the screen ships
    /// with the project and stays consistent with the rest of the interface.
    /// </summary>
    public static class PirateSettingsCreator
    {
        private const string Menu = "Tools/Pirate Game/Create Settings UI";
        private const string CanvasName = "PirateSettingsCanvas";

        // ---- Layout, in 1920 x 1080 reference pixels -----------------------
        private const float ColumnW = 1180f;
        private const float PageH = 716f;
        private const float ContentTop = -256f;

        // Heading block above the tabs, with the rules that run out of the word.
        private const float TitleY = -52f;
        private const float TitleSize = 46f;
        private const float TitleGap = 286f;
        private const float RuleLength = 300f;

        private const float TabW = 268f;
        private const float TabH = 64f;
        private const float TabGap = 32f;
        private const float TabTop = -132f;

        private const float RowH = 92f;
        private const float BindRowH = 46f;

        private const float LabelX = 40f;
        private const float ArrowX = 668f;
        private const float ValueCol = 704f;
        private const float ValueW = 200f;
        private const float ArrowRightX = 912f;

        // ---- Sprite resolutions (borders are in sprite pixels) -------------
        private const int TabResW = 256;
        private const int TabResH = 64;
        private const int PlateResW = 384;
        private const int PlateResH = 96;
        private const int WellResW = 96;
        private const int WellResH = 28;
        private const int KeyResW = 128;
        private const int KeyResH = 40;
        private const int DiscRes = 96;
        private const int ArrowRes = 48;

        private const string SpriteRoot = PirateUiPaint.GeneratedFolder + "/";

        /// <summary>Stamped display face used on the plaques; the option lines keep the reading face.</summary>
        private const string HeaderFontPath = "Assets/UI/BlackOpsOne-Regular SDF.asset";

        // ---- Palette ------------------------------------------------------
        private static readonly Color Void = PirateUiPaint.Hex("#05070A");
        private static readonly Color StoneDeep = PirateUiPaint.Hex("#0B0F14");
        private static readonly Color StoneLit = PirateUiPaint.Hex("#2A323C");
        private static readonly Color SteelMid = PirateUiPaint.Hex("#4A545F");
        private static readonly Color SteelLit = PirateUiPaint.Hex("#8E99A4");
        private static readonly Color Bone = PirateUiPaint.Hex("#DCD6C6");
        private static readonly Color BoneWarm = PirateUiPaint.Hex("#EFE9D8");
        private static readonly Color BoneDim = PirateUiPaint.Hex("#A29C8C");
        private static readonly Color BloodDeep = PirateUiPaint.Hex("#3E0B0B");
        private static readonly Color Blood = PirateUiPaint.Hex("#8E1B1B");
        private static readonly Color BloodLit = PirateUiPaint.Hex("#C0392B");
        private static readonly Color Ember = PirateUiPaint.Hex("#C2735C");

        private static readonly Color RuleFaint = new Color(0.29f, 0.33f, 0.37f, 0.42f);

        private struct DfArt
        {
            public Sprite white, vignette, titleRule, tab, tabFrame, highlight, well, fill, diamond, arrowLeft, arrowRight, keycap;
        }

        private static DfArt art;
        private static TMP_FontAsset font;
        private static TMP_FontAsset headerFont;
        private static Transform window;

        // Per-tab collections the menu needs.
        private static Button[] tabButtons = new Button[4];
        private static Image[] tabPlates = new Image[4];
        private static Image[] tabAccents = new Image[4];
        private static TMP_Text[] tabLabels = new TMP_Text[4];
        private static GameObject[] pages = new GameObject[4];

        private static PirateSettingsToggle showHudToggle;
        private static PirateSettingsToggle enemyBarsToggle;
        private static PirateSettingsToggle bloodToggle;
        private static PirateSettingsSlider sensitivitySlider;
        private static PirateSettingsToggle invertToggle;
        private static PirateSettingsToggle shakeToggle;
        private static PirateSettingsSlider volumeSlider;

        private static RectTransform bindingContent;
        private static GameObject bindingRowTemplate;
        private static ScrollRect bindingScroll;
        private static TMP_Text bindingStatus;
        private static Button resetBindingsButton;

        private static Button restoreDefaultsButton;
        private static Button closeButton;
        private static Button closeButtonTop;

        [MenuItem(Menu)]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                EditorUtility.DisplayDialog("Settings UI", "Exit Play Mode and open a gameplay scene first.", "OK");
                return;
            }

            TMP_FontAsset resolvedFont = TMP_Settings.defaultFontAsset;
            if (resolvedFont == null)
            {
                EditorUtility.DisplayDialog("TextMeshPro required",
                    "Import TextMeshPro Essential Resources, then run this command again.", "OK");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();

            // A previous run can leave a disabled copy behind, and GameObject.Find cannot see those,
            // so every existing screen is removed explicitly instead of only the active one.
            foreach (PirateSettingsMenu stale in Object.FindObjectsByType<PirateSettingsMenu>(
                         FindObjectsInactive.Include))
            {
                if (stale == null) continue;
                Undo.DestroyObjectImmediate(stale.gameObject);
            }

            art = PaintArt();
            if (!ArtIsComplete())
            {
                EditorUtility.ClearProgressBar();
                Debug.LogError("Settings UI could not paint its artwork.");
                return;
            }

            font = resolvedFont;
            headerFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(HeaderFontPath);
            if (headerFont == null) headerFont = resolvedFont;

            GameObject root = new GameObject(CanvasName, typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup), typeof(PirateSettingsMenu));

            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;

            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            CanvasGroup group = root.GetComponent<CanvasGroup>();
            group.alpha = 1f;

            BuildBackdrop(root.transform);
            BuildWindow(root.transform);

            PirateSettingsMenu menu = root.GetComponent<PirateSettingsMenu>();
            WireMenu(menu, group, root);

            // The old F1 IMGUI screen is exactly what this replaces; leaving it enabled would open
            // both menus on the same key and fight over Time.timeScale.
            DisableLegacyControlsScreen();

            // The cog is the way into this screen from the HUD, so it is placed with the screen
            // rather than needing a second command to remember.
            PirateHudSettingsButtonCreator.EnsureButton();

            Undo.RegisterCreatedObjectUndo(root, "Create Settings UI");
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            EditorGUIUtility.PingObject(root);

            Debug.Log("Settings screen created in the dark-fantasy idiom. F1 opens it in play mode; " +
                      "every tab is wired to a real system in the project.", root);
        }

        private static void DisableLegacyControlsScreen()
        {
            foreach (PlayerControlsMenu legacy in Object.FindObjectsByType<PlayerControlsMenu>(
                         FindObjectsInactive.Include))
            {
                if (legacy == null || !legacy.enabled) continue;
                Undo.RecordObject(legacy, "Disable Legacy Controls Screen");
                legacy.enabled = false;
                Debug.Log("Disabled the legacy IMGUI controls screen on '" + legacy.name +
                          "'. The styled settings menu replaces it.", legacy);
            }
        }

        // ------------------------------------------------------------------
        // Shell
        // ------------------------------------------------------------------
        private static void BuildBackdrop(Transform parent)
        {
            // A near-black field first, so the world behind never competes with the lettering, then
            // the blood-red vignette that frames it.
            Image scrim = Stretch(parent, "Scrim", art.white, new Color(0.012f, 0.014f, 0.018f, 0.88f));
            scrim.raycastTarget = true;

            Image vignette = Stretch(parent, "Vignette", art.vignette, Color.white);
            vignette.raycastTarget = false;
        }

        private static void BuildWindow(Transform parent)
        {
            // A bare container: the reference screen has no window frame, only the column of options.
            RectTransform panel = Rect(parent, "Window", Centre, Centre, Vector2.zero, new Vector2(1920f, 1080f));
            window = panel;

            BuildTitle(panel);
            BuildTabStrip(panel);
            BuildContent(panel);
            BuildFooter(panel);
        }

        private static void BuildTitle(Transform parent)
        {
            RectTransform block = Rect(parent, "Title", TopCentre, TopCentre,
                new Vector2(0f, TitleY), new Vector2(ColumnW, 76f));

            // A hairline falls away from either side of the word and ends on a struck diamond, so
            // the heading sits in the same forged family as the tabs instead of floating on its own.
            // The rule artwork is bright at its source end and fades out, which means the left copy
            // is mirrored about its own left edge rather than painted twice.
            Rule(block, "RuleRight", new Vector2(TitleGap, 0f), 1f);
            Rule(block, "RuleLeft", new Vector2(-TitleGap, 0f), -1f);

            float flourishX = TitleGap + RuleLength + 16f;
            Flourish(block, "FlourishLeft", new Vector2(-flourishX, 0f));
            Flourish(block, "FlourishRight", new Vector2(flourishX, 0f));

            TMP_Text title = Text(block, "Label", "Settings", TitleSize, BoneWarm,
                Centre, Centre, Vector2.zero, new Vector2(520f, 76f),
                TextAlignmentOptions.Center, false, headerFont);
            title.characterSpacing = 8f;
        }

        private static void Rule(Transform parent, string name, Vector2 position, float direction)
        {
            RectTransform rect = Rect(parent, name, Centre, MidLeft, position, new Vector2(RuleLength, 2f));
            rect.localScale = new Vector3(direction, 1f, 1f);

            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = art.titleRule;
            image.type = Image.Type.Simple;
            image.color = new Color(0.78f, 0.75f, 0.68f, 0.62f);
            image.raycastTarget = false;
        }

        private static void Flourish(Transform parent, string name, Vector2 position)
        {
            RectTransform rect = Rect(parent, name, Centre, Centre, position, new Vector2(20f, 20f));
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = art.diamond;
            image.type = Image.Type.Simple;
            image.color = Color.white;
            image.raycastTarget = false;
        }

        private static void BuildTabStrip(Transform parent)
        {
            float stripW = TabW * 4f + TabGap * 3f;
            RectTransform strip = Rect(parent, "TabStrip", TopCentre, TopCentre,
                new Vector2(0f, TabTop), new Vector2(stripW, TabH));

            string[] names = { "GAMEPLAY", "CONTROLS", "CAMERA", "AUDIO" };

            for (int i = 0; i < names.Length; i++)
            {
                RectTransform slot = Rect(strip, "Tab" + i, TopLeft, TopLeft,
                    new Vector2(i * (TabW + TabGap), 0f), new Vector2(TabW, TabH));

                Image plate = slot.gameObject.AddComponent<Image>();
                plate.sprite = art.tab;
                plate.type = Image.Type.Sliced;
                plate.color = Color.white;
                plate.raycastTarget = true;

                Button tab = slot.gameObject.AddComponent<Button>();
                tab.targetGraphic = plate;
                tab.transition = Selectable.Transition.ColorTint;
                tab.colors = HoverColors();
                tab.navigation = new Navigation { mode = Navigation.Mode.None };

                tabButtons[i] = tab;
                tabPlates[i] = plate;

                // The lit frame only ever shows on the active tab; the menu toggles it by index.
                Image frame = Stretch(slot, "Frame", art.tabFrame, Color.white);
                frame.raycastTarget = false;
                frame.enabled = i == 0;
                tabAccents[i] = frame;

                TMP_Text label = Text(slot, "Label", names[i], 22f, BoneDim,
                    Centre, Centre, Vector2.zero, new Vector2(TabW, TabH), TextAlignmentOptions.Center,
                    false, headerFont);
                label.characterSpacing = 10f;
                tabLabels[i] = label;
            }
        }

        private static void BuildContent(Transform parent)
        {
            RectTransform content = Rect(parent, "Content", TopCentre, TopCentre,
                new Vector2(0f, ContentTop), new Vector2(ColumnW, PageH));

            pages[0] = BuildGameplayPage(content);
            pages[1] = BuildControlsPage(content);
            pages[2] = BuildCameraPage(content);
            pages[3] = BuildAudioPage(content);
        }

        private static void BuildFooter(Transform parent)
        {
            restoreDefaultsButton = ForgedButton(parent, "RestoreDefaults", "RESTORE DEFAULTS", 14f, BoneDim,
                BottomLeft, BottomLeft, new Vector2(LabelX, 34f), new Vector2(280f, 46f));

            closeButton = ForgedButton(parent, "CloseFooter", "CLOSE", 16f, BoneWarm,
                BottomRight, BottomRight, new Vector2(-LabelX, 34f), new Vector2(220f, 48f));

            Text(parent, "FooterHint", "F1 OR ESCAPE CLOSES THIS SCREEN", 13f, BoneDim,
                BottomCentre, BottomCentre, new Vector2(0f, 38f), new Vector2(560f, 30f),
                TextAlignmentOptions.Center).characterSpacing = 8f;
        }

        // ------------------------------------------------------------------
        // Pages
        // ------------------------------------------------------------------
        private static GameObject BuildGameplayPage(Transform content)
        {
            RectTransform page = Page(content, "GameplayPage");

            showHudToggle = ToggleRow(page, "Interface", 0f, "Interface", true);
            enemyBarsToggle = ToggleRow(page, "EnemyBars", -RowH, "Enemy health bars", true);
            bloodToggle = ToggleRow(page, "Blood", -RowH * 2f, "Gore and blood visuals", true);

            return page.gameObject;
        }

        private static GameObject BuildCameraPage(Transform content)
        {
            RectTransform page = Page(content, "CameraPage");

            sensitivitySlider = SliderRow(page, "Sensitivity", 0f, "Look sensitivity",
                0.25f, 3f, "%", 100f, 1f);

            invertToggle = ToggleRow(page, "Invert", -RowH, "Invert vertical look", false);
            shakeToggle = ToggleRow(page, "Shake", -RowH * 2f, "Camera shake", true);

            return page.gameObject;
        }

        private static GameObject BuildAudioPage(Transform content)
        {
            RectTransform page = Page(content, "AudioPage");

            volumeSlider = SliderRow(page, "Volume", 0f, "Master volume", 0f, 1f, "%", 100f, 1f);

            Text(page, "Note",
                "Every sound in the game routes through one master level, so this moves music, " +
                "effects and interface clicks together. There is no separate bus to split them yet.",
                15f, BoneDim, TopLeft, TopLeft, new Vector2(LabelX, -RowH - 10f),
                new Vector2(ColumnW - LabelX * 2f, 120f), TextAlignmentOptions.TopLeft, true);

            return page.gameObject;
        }

        private static GameObject BuildControlsPage(Transform content)
        {
            RectTransform page = Page(content, "ControlsPage");

            bindingStatus = Text(page, "Status",
                "Click CHANGE, then press a new key or mouse button. Escape cancels the change.",
                15f, BoneDim, TopLeft, TopLeft, new Vector2(LabelX, -8f),
                new Vector2(ColumnW - LabelX * 2f - 230f, 40f), TextAlignmentOptions.TopLeft, true);

            resetBindingsButton = ForgedButton(page, "ResetBindings", "RESET KEYS", 14f, BoneDim,
                TopRight, TopRight, new Vector2(-LabelX, -4f), new Vector2(200f, 38f));

            // Scrollable ledger of every rebindable binding. The viewport is an invisible hit area:
            // the lines themselves are what the eye reads.
            RectTransform viewport = Rect(page, "Viewport", TopLeft, TopLeft,
                new Vector2(LabelX, -60f), new Vector2(ColumnW - LabelX * 2f, PageH - 60f));

            Image viewportImage = viewport.gameObject.AddComponent<Image>();
            viewportImage.sprite = art.white;
            viewportImage.color = new Color(1f, 1f, 1f, 0f);
            viewportImage.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();

            RectTransform view = Rect(viewport, "Content", TopCentre, TopCentre, Vector2.zero, Vector2.zero);
            view.anchorMin = new Vector2(0f, 1f);
            view.anchorMax = new Vector2(1f, 1f);
            view.pivot = new Vector2(0.5f, 1f);
            view.sizeDelta = Vector2.zero;
            view.anchoredPosition = Vector2.zero;
            bindingContent = view;

            ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.content = view;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 34f;
            scroll.inertia = false;
            bindingScroll = scroll;

            bindingRowTemplate = BindingRow(view).gameObject;
            bindingRowTemplate.SetActive(false);

            return page.gameObject;
        }

        // ------------------------------------------------------------------
        // Rows
        // ------------------------------------------------------------------
        /// <summary>
        /// One option line, exactly as the reference reads it: name on the left, the state in the
        /// value column, arrows either side, and a hairline under it. Clicking anywhere on the line
        /// flips it; the line lights while the pointer is on it.
        /// </summary>
        private static PirateSettingsToggle ToggleRow(Transform page, string name, float y,
            string title, bool initial)
        {
            RectTransform row = Row(page, name + "Row", y);

            Image selection = SelectionPlate(row, RowH - 12f);

            Text(row, "Label", title, 25f, Bone, MidLeft, MidLeft,
                new Vector2(LabelX, 0f), new Vector2(560f, 36f), TextAlignmentOptions.Left);

            TMP_Text state = Text(row, "Value", initial ? "On" : "Off", 25f, BoneDim,
                MidLeft, MidLeft, new Vector2(ValueCol, 0f), new Vector2(ValueW, 36f),
                TextAlignmentOptions.Center);

            // PirateSettingsToggle only needs the state label here: the reference has no switch, so
            // the arrows are the control and the component just owns the value.
            PirateSettingsToggle toggle = row.gameObject.AddComponent<PirateSettingsToggle>();
            toggle.Bind(null, null, null, state);
            toggle.SetValueWithoutNotify(initial);

            HoverButton(row, selection, true);

            Arrow(row, "Prev", art.arrowLeft, new Vector2(ArrowX, 0f), toggle);
            Arrow(row, "Next", art.arrowRight, new Vector2(ArrowRightX, 0f), toggle);

            return toggle;
        }

        /// <summary>A slider line: name on the left, the carved channel in the value column, the number at the far right.</summary>
        private static PirateSettingsSlider SliderRow(Transform page, string name, float y,
            string title, float min, float max, string suffix, float displayScale, float initial)
        {
            RectTransform row = Row(page, name + "Row", y);

            Image selection = SelectionPlate(row, RowH - 12f);
            HoverButton(row, selection, false);

            Text(row, "Label", title, 25f, Bone, MidLeft, MidLeft,
                new Vector2(LabelX, 0f), new Vector2(560f, 36f), TextAlignmentOptions.Left);

            // The slider reads the channel's pivot as the origin of the handle travel, so the track
            // must keep a left pivot and the handle must be anchored to its left edge.
            RectTransform track = Rect(row, "Track", MidLeft, MidLeft,
                new Vector2(ValueCol, 0f), new Vector2(300f, 16f));
            Image trackImage = track.gameObject.AddComponent<Image>();
            trackImage.sprite = art.well;
            trackImage.type = Image.Type.Sliced;
            trackImage.color = Color.white;
            trackImage.raycastTarget = true;

            Image trackFill = Stretch(track, "Fill", art.fill, Color.white);
            trackFill.rectTransform.offsetMin = new Vector2(3f, 3f);
            trackFill.rectTransform.offsetMax = new Vector2(-3f, -3f);
            trackFill.type = Image.Type.Filled;
            trackFill.fillMethod = Image.FillMethod.Horizontal;
            trackFill.fillOrigin = (int)Image.OriginHorizontal.Left;

            Image handle = Rect(track, "Handle", MidLeft, Centre,
                Vector2.zero, new Vector2(34f, 34f)).gameObject.AddComponent<Image>();
            handle.sprite = art.diamond;
            handle.color = Color.white;
            handle.raycastTarget = false;

            TMP_Text value = Text(row, "Value", "100" + suffix, 25f, BoneDim,
                MidRight, MidRight, new Vector2(-LabelX, 0f), new Vector2(150f, 36f),
                TextAlignmentOptions.Right);

            PirateSettingsSlider slider = track.gameObject.AddComponent<PirateSettingsSlider>();
            slider.Bind(track, trackFill, handle.rectTransform, value, min, max, false, suffix, displayScale);
            slider.SetValueWithoutNotify(initial);

            return slider;
        }

        /// <summary>One rebindable line: action name, a struck key tile for the current key, and a carved CHANGE button.</summary>
        private static PirateSettingsBindingRow BindingRow(Transform view)
        {
            RectTransform row = Rect(view, "BindingRowTemplate", TopCentre, TopCentre,
                Vector2.zero, new Vector2(0f, BindRowH));
            row.anchorMin = new Vector2(0f, 1f);
            row.anchorMax = new Vector2(1f, 1f);
            row.pivot = new Vector2(0.5f, 1f);
            row.sizeDelta = new Vector2(0f, BindRowH);
            row.anchoredPosition = Vector2.zero;

            Image selection = SelectionPlate(row, BindRowH - 4f);
            HoverButton(row, selection, false);

            TMP_Text name = Text(row, "Name", "ACTION", 19f, Bone,
                MidLeft, MidLeft, new Vector2(LabelX, 0f), new Vector2(520f, 28f), TextAlignmentOptions.Left);

            RectTransform cap = Rect(row, "KeyCap", MidLeft, MidLeft,
                new Vector2(ValueCol, 0f), new Vector2(168f, 36f));
            Image capImage = cap.gameObject.AddComponent<Image>();
            capImage.sprite = art.keycap;
            capImage.type = Image.Type.Sliced;
            capImage.color = Color.white;
            capImage.raycastTarget = false;

            TMP_Text key = Text(cap, "Key", "-", 17f, BoneWarm,
                Centre, Centre, Vector2.zero, new Vector2(168f, 36f), TextAlignmentOptions.Center);
            key.characterSpacing = 4f;

            Button change = ForgedButton(row, "Change", "CHANGE", 14f, BoneDim,
                MidRight, MidRight, new Vector2(-LabelX, 0f), new Vector2(150f, 38f));
            TMP_Text changeLabel = change.GetComponentInChildren<TMP_Text>(true);

            Image rule = Rect(row, "Rule", BottomCentre, BottomCentre,
                Vector2.zero, new Vector2(0f, 1f)).gameObject.AddComponent<Image>();
            rule.sprite = art.white;
            rule.color = RuleFaint;
            rule.raycastTarget = false;
            RectTransform ruleRect = rule.rectTransform;
            ruleRect.anchorMin = new Vector2(0f, 0f);
            ruleRect.anchorMax = new Vector2(1f, 0f);
            ruleRect.offsetMin = new Vector2(LabelX, 0f);
            ruleRect.offsetMax = new Vector2(-LabelX, 1f);

            PirateSettingsBindingRow binding = row.gameObject.AddComponent<PirateSettingsBindingRow>();
            binding.Bind(name, key, change, changeLabel);
            binding.SetContent("ACTION", "-");

            return binding;
        }

        // ------------------------------------------------------------------
        // Row parts
        // ------------------------------------------------------------------
        /// <summary>A full-width option line: the lit plate slot, then the hairline under it.</summary>
        private static RectTransform Row(Transform page, string name, float y)
        {
            RectTransform row = Rect(page, name, TopLeft, TopLeft,
                new Vector2(0f, y), new Vector2(ColumnW, RowH));

            Image rule = Rect(row, "Rule", BottomCentre, BottomCentre,
                Vector2.zero, new Vector2(0f, 1f)).gameObject.AddComponent<Image>();
            rule.sprite = art.white;
            rule.color = RuleFaint;
            rule.raycastTarget = false;

            RectTransform ruleRect = rule.rectTransform;
            ruleRect.anchorMin = new Vector2(0f, 0f);
            ruleRect.anchorMax = new Vector2(1f, 0f);
            ruleRect.offsetMin = new Vector2(LabelX, 0f);
            ruleRect.offsetMax = new Vector2(-LabelX, 1f);

            return row;
        }

        /// <summary>The carved bar that lights up under the pointer. Sits first so it stays behind every label.</summary>
        private static Image SelectionPlate(RectTransform row, float height)
        {
            RectTransform rect = Rect(row, "Selection", Centre, Centre, Vector2.zero, new Vector2(0f, height));
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.offsetMin = new Vector2(0f, -height * 0.5f);
            rect.offsetMax = new Vector2(0f, height * 0.5f);

            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = art.highlight;
            image.type = Image.Type.Sliced;
            image.color = Color.white;
            image.raycastTarget = true;
            return image;
        }

        /// <summary>
        /// Drives the selection plate from the pointer. A ColorTint Selectable is enough: normal is
        /// fully transparent, hovered is opaque, and a line left "keepLit" stays lit while selected.
        /// </summary>
        private static Button HoverButton(RectTransform row, Image plate, bool keepLit)
        {
            Button button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = plate;
            button.transition = Selectable.Transition.ColorTint;
            button.navigation = new Navigation { mode = Navigation.Mode.None };

            Color clear = new Color(1f, 1f, 1f, 0f);
            ColorBlock colors = button.colors;
            colors.normalColor = clear;
            colors.highlightedColor = Color.white;
            colors.pressedColor = Color.white;
            colors.selectedColor = keepLit ? Color.white : clear;
            colors.disabledColor = clear;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.10f;
            button.colors = colors;

            return button;
        }

        private static Button Arrow(RectTransform row, string name, Sprite sprite, Vector2 position,
            PirateSettingsToggle toggle)
        {
            RectTransform rect = Rect(row, name, MidLeft, MidLeft, position, new Vector2(26f, 26f));

            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = BoneWarm;
            image.raycastTarget = true;

            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.navigation = new Navigation { mode = Navigation.Mode.None };

            ColorBlock colors = button.colors;
            colors.normalColor = new Color(0.80f, 0.80f, 0.80f, 1f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(0.60f, 0.58f, 0.54f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.4f, 0.4f, 0.4f, 0.5f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            if (toggle != null)
            {
                // A serialized call, so the arrow keeps working without a runtime wiring pass.
                UnityEventTools.AddVoidPersistentListener(button.onClick, toggle.Flip);
            }

            return button;
        }

        // ------------------------------------------------------------------
        // Wiring
        // ------------------------------------------------------------------
        private static void WireMenu(PirateSettingsMenu menu, CanvasGroup group, GameObject root)
        {
            SerializedObject serialized = new SerializedObject(menu);
            serialized.Update();

            SetReference(serialized, "group", group);
            SetReference(serialized, "window", window != null ? window.gameObject : null);

            SetArray(serialized, "tabButtons", tabButtons);
            SetArray(serialized, "tabPlates", tabPlates);
            SetArray(serialized, "tabAccents", tabAccents);
            SetArray(serialized, "tabLabels", tabLabels);
            SetArray(serialized, "pages", pages);

            SetReference(serialized, "showHudToggle", showHudToggle);
            SetReference(serialized, "enemyBarsToggle", enemyBarsToggle);
            SetReference(serialized, "bloodToggle", bloodToggle);

            SetReference(serialized, "sensitivitySlider", sensitivitySlider);
            SetReference(serialized, "invertToggle", invertToggle);
            SetReference(serialized, "shakeToggle", shakeToggle);

            SetReference(serialized, "volumeSlider", volumeSlider);

            SetReference(serialized, "bindingContent", bindingContent);
            SetReference(serialized, "bindingRowTemplate", bindingRowTemplate);
            SetReference(serialized, "bindingScroll", bindingScroll);
            SetReference(serialized, "bindingStatus", bindingStatus);
            SetReference(serialized, "resetBindingsButton", resetBindingsButton);

            SetReference(serialized, "restoreDefaultsButton", restoreDefaultsButton);
            SetReference(serialized, "closeButton", closeButton);
            SetReference(serialized, "closeButtonTop", closeButtonTop);

            serialized.ApplyModifiedPropertiesWithoutUndo();

            // Only the first tab is shown until the menu runs.
            for (int i = 1; i < pages.Length; i++)
            {
                if (pages[i] != null) pages[i].SetActive(false);
            }
        }

        private static void SetReference(SerializedObject serialized, string field, Object value)
        {
            SerializedProperty property = serialized.FindProperty(field);
            if (property == null)
            {
                Debug.LogError("PirateSettingsMenu has no serialized field named '" + field + "'.");
                return;
            }

            property.objectReferenceValue = value;
        }

        private static void SetArray(SerializedObject serialized, string field, Object[] values)
        {
            SerializedProperty property = serialized.FindProperty(field);
            if (property == null)
            {
                Debug.LogError("PirateSettingsMenu has no serialized field named '" + field + "'.");
                return;
            }

            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
        }

        // ------------------------------------------------------------------
        // Artwork
        // ------------------------------------------------------------------
        private static DfArt PaintArt()
        {
            PirateUiPaint.EnsureFolders();

            DfArt painted = new DfArt();

            EditorUtility.DisplayProgressBar("Settings UI", "Painting the void...", 0.05f);
            painted.white = PirateUiPaint.Paint(SpriteRoot + "DF_White.png", 8, 8,
                delegate { return Color.white; }, Vector4.zero, 1);

            EditorUtility.DisplayProgressBar("Settings UI", "Drawing the title rules...", 0.10f);
            painted.titleRule = PirateUiPaint.Paint(SpriteRoot + "DF_TitleRule.png", 64, 4,
                TitleRuleShader, Vector4.zero, 1);

            EditorUtility.DisplayProgressBar("Settings UI", "Painting the vignette...", 0.15f);
            painted.vignette = PirateUiPaint.Paint(SpriteRoot + "DF_Vignette.png", 128, 128,
                VignetteShader, Vector4.zero, 2);

            EditorUtility.DisplayProgressBar("Settings UI", "Carving the tabs...", 0.30f);
            painted.tab = PirateUiPaint.Paint(SpriteRoot + "DF_Tab.png", TabResW, TabResH,
                TabPlateShader, new Vector4(48f, 48f, 14f, 14f), 3);
            painted.tabFrame = PirateUiPaint.Paint(SpriteRoot + "DF_TabFrame.png", TabResW, TabResH,
                TabFrameShader, new Vector4(48f, 48f, 14f, 14f), 3);

            EditorUtility.DisplayProgressBar("Settings UI", "Carving the selection bar...", 0.50f);
            painted.highlight = PirateUiPaint.Paint(SpriteRoot + "DF_Highlight.png", PlateResW, PlateResH,
                HighlightShader, new Vector4(48f, 48f, 20f, 20f), 3);

            EditorUtility.DisplayProgressBar("Settings UI", "Recessing the channels...", 0.70f);
            painted.well = PirateUiPaint.Paint(SpriteRoot + "DF_Well.png", WellResW, WellResH,
                WellShader, new Vector4(14f, 14f, 6f, 6f), 3);
            painted.fill = PirateUiPaint.Paint(SpriteRoot + "DF_Fill.png", 32, 16,
                FillShader, Vector4.zero, 2);

            EditorUtility.DisplayProgressBar("Settings UI", "Striking the fittings...", 0.85f);
            painted.diamond = PirateUiPaint.Paint(SpriteRoot + "DF_Diamond.png", DiscRes, DiscRes,
                DiamondShader, Vector4.zero, 3);
            painted.arrowLeft = PirateUiPaint.Paint(SpriteRoot + "DF_ArrowLeft.png", ArrowRes, ArrowRes,
                ArrowLeftShader, Vector4.zero, 3);
            painted.arrowRight = PirateUiPaint.Paint(SpriteRoot + "DF_ArrowRight.png", ArrowRes, ArrowRes,
                ArrowRightShader, Vector4.zero, 3);
            painted.keycap = PirateUiPaint.Paint(SpriteRoot + "DF_Keycap.png", KeyResW, KeyResH,
                KeycapShader, new Vector4(16f, 16f, 9f, 9f), 3);

            EditorUtility.ClearProgressBar();
            AssetDatabase.SaveAssets();
            return painted;
        }

        private static bool ArtIsComplete()
        {
            return art.white != null && art.vignette != null && art.titleRule != null &&
                   art.tab != null && art.tabFrame != null &&
                   art.highlight != null && art.well != null && art.fill != null && art.diamond != null &&
                   art.arrowLeft != null && art.arrowRight != null && art.keycap != null;
        }

        /// <summary>Signed distance to the inside of a box with its four corners chamfered.</summary>
        private static float PlateEdge(float x, float y, float w, float h, float cut)
        {
            float ex = Mathf.Min(x, w - x);
            float ey = Mathf.Min(y, h - y);
            if (ex < cut && ey < cut) return (ex + ey - cut) * 0.70710678f;
            return Mathf.Min(ex, ey);
        }

        private static float SegmentDistance(float px, float py, float ax, float ay, float bx, float by)
        {
            float vx = bx - ax;
            float vy = by - ay;
            float wx = px - ax;
            float wy = py - ay;
            float t = Mathf.Clamp01((wx * vx + wy * vy) / Mathf.Max(1e-5f, vx * vx + vy * vy));
            float dx = wx - vx * t;
            float dy = wy - vy * t;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static Color Clear()
        {
            return new Color(0f, 0f, 0f, 0f);
        }

        private static Color Tint(Color c, float amount)
        {
            return new Color(c.r + amount, c.g + amount, c.b + amount, c.a);
        }

        /// <summary>
        /// A bone hairline that is solid at its source end and fades out. The left-hand title rule
        /// reuses this same strip mirrored, so the bright end always points at the word.
        /// </summary>
        private static Color TitleRuleShader(float u, float v)
        {
            float alpha = 1f - PirateUiPaint.Smooth(0.06f, 1f, u);
            if (alpha <= 0.01f) return Clear();

            Color c = BoneWarm;
            c.a = alpha;
            return c;
        }

        /// <summary>Radial fall-off into a blood-black rim. Soft, so four samples are plenty.</summary>
        private static Color VignetteShader(float u, float v)
        {
            float cx = (u - 0.5f) * 2f;
            float cy = (v - 0.5f) * 2f;
            float r = Mathf.Sqrt(cx * cx + cy * cy) * 0.70710678f;

            float alpha = Mathf.Lerp(0.40f, 0.97f, PirateUiPaint.Smooth(0.02f, 1f, r));
            Color c = Color.Lerp(new Color(0.012f, 0.016f, 0.022f), new Color(0.115f, 0.020f, 0.028f),
                PirateUiPaint.Smooth(0.45f, 1f, r));
            c.a = alpha;
            return c;
        }

        /// <summary>
        /// Carved stone tab plaque. The vertical profile stays flat between the fourteen-pixel caps:
        /// a sliced image stretches that band, so any gradient in it would smear into a seam.
        /// </summary>
        private static Color TabPlateShader(float u, float v)
        {
            float x = u * TabResW;
            float y = v * TabResH;
            float d = PlateEdge(x, y, TabResW, TabResH, 14f);
            if (d <= 0f) return Clear();

            float shade;
            if (y > TabResH - 14f) shade = Mathf.Lerp(0.16f, 0.34f, PirateUiPaint.Smooth(TabResH - 14f, TabResH, y));
            else if (y < 14f) shade = Mathf.Lerp(0.16f, 0.02f, PirateUiPaint.Smooth(14f, 0f, y));
            else shade = 0.16f;

            Color c = Color.Lerp(StoneDeep, StoneLit, shade);

            float grain = (PirateUiPaint.Hash(Mathf.Floor(x * 0.6f), Mathf.Floor(y * 0.6f)) - 0.5f) * 0.05f;
            c = Tint(c, grain);

            if (d < 1.4f) c = Void;
            else if (d < 4.6f) c = Color.Lerp(SteelMid, SteelLit, PirateUiPaint.Smooth(1.4f, 4.6f, d));
            else if (d < 6.4f) c = Color.Lerp(Void, StoneLit, 0.4f);

            // Only the top chamfer catches a bone glint.
            c = Color.Lerp(c, BoneWarm,
                Mathf.Exp(-Mathf.Pow((d - 3.4f) / 1.2f, 2f)) * PirateUiPaint.Smooth(TabResH - 24f, TabResH, y) * 0.65f);

            c.a = 1f;
            return c;
        }

        /// <summary>The lit outline laid over the active tab, drawn without any fill.</summary>
        private static Color TabFrameShader(float u, float v)
        {
            float x = u * TabResW;
            float y = v * TabResH;
            float d = PlateEdge(x, y, TabResW, TabResH, 14f);

            float glow = Mathf.Exp(-Mathf.Pow((d - 3.2f) / 1.5f, 2f));
            if (d <= 0f || glow < 0.02f) return Clear();

            Color c = Color.Lerp(Blood, BoneWarm, PirateUiPaint.Smooth(TabResH * 0.25f, TabResH, y));
            c.a = glow;
            return c;
        }

        /// <summary>
        /// The selection bar: a charcoal plate with a bright steel rim. Nothing is struck into the
        /// caps - an end ornament reads as a floating glyph on a near-black field, and it sat directly
        /// beside the first letter of every label.
        /// </summary>
        private static Color HighlightShader(float u, float v)
        {
            float x = u * PlateResW;
            float y = v * PlateResH;
            float d = PlateEdge(x, y, PlateResW, PlateResH, 20f);
            if (d <= 0f) return Clear();

            // The middle band must stay flat so the sliced stretch never shows a seam; the lift is
            // uniform, so the plate reads as a lit bar instead of a hole in the scrim.
            float shade;
            if (y > PlateResH - 20f) shade = Mathf.Lerp(0.30f, 0.46f, PirateUiPaint.Smooth(PlateResH - 20f, PlateResH, y));
            else if (y < 20f) shade = Mathf.Lerp(0.30f, 0.14f, PirateUiPaint.Smooth(20f, 0f, y));
            else shade = 0.30f;

            Color c;
            float a;

            if (d < 1.6f)
            {
                c = Void;
                a = 1f;
            }
            else if (d < 3.2f)
            {
                c = SteelLit;
                a = 1f;
            }
            else if (d < 4.8f)
            {
                c = Color.Lerp(Void, SteelMid, 0.6f);
                a = 1f;
            }
            else
            {
                c = Color.Lerp(Void, StoneLit, shade);
                a = 0.96f;
            }

            c.a = a;
            return c;
        }

        private static Color WellShader(float u, float v)
        {
            float x = u * WellResW;
            float y = v * WellResH;
            float d = PlateEdge(x, y, WellResW, WellResH, 6f);
            if (d <= 0f) return Clear();

            float shade;
            if (y > WellResH - 7f) shade = Mathf.Lerp(0.10f, 0.02f, PirateUiPaint.Smooth(WellResH - 7f, WellResH, y));
            else if (y < 7f) shade = Mathf.Lerp(0.10f, 0.30f, PirateUiPaint.Smooth(7f, 0f, y));
            else shade = 0.10f;

            Color c = Color.Lerp(Void, StoneLit, shade);

            // The rail has to read against a near-black field, so the rim is a real steel line
            // rather than another shade of charcoal.
            if (d < 1.6f) c = Void;
            else if (d < 4.2f) c = Color.Lerp(SteelMid, SteelLit, PirateUiPaint.Smooth(1.6f, 4.2f, d));
            else if (d < 5.4f) c = Void;

            c.a = 1f;
            return c;
        }

        private static Color FillShader(float u, float v)
        {
            float y = v * 16f;
            Color c;
            if (y > 13f) c = Color.Lerp(BloodLit, Ember, PirateUiPaint.Smooth(13f, 16f, y));
            else if (y > 6f) c = Color.Lerp(Blood, BloodLit, PirateUiPaint.Smooth(6f, 13f, y));
            else c = Color.Lerp(BloodDeep, Blood, PirateUiPaint.Smooth(0f, 6f, y));

            c.a = 1f;
            return c;
        }

        /// <summary>A struck steel diamond with a red core: the slider handle.</summary>
        private static Color DiamondShader(float u, float v)
        {
            float x = u * DiscRes;
            float y = v * DiscRes;
            float d = Mathf.Abs(x - DiscRes * 0.5f) + Mathf.Abs(y - DiscRes * 0.5f);
            if (d > 42f) return Clear();

            Color c;
            if (y >= DiscRes * 0.5f) c = x < DiscRes * 0.5f ? SteelLit : SteelMid;
            else c = x < DiscRes * 0.5f ? Color.Lerp(SteelMid, Void, 0.28f) : Color.Lerp(SteelMid, Void, 0.55f);

            if (d > 37f) c = Void;
            else if (d > 30f) c = Color.Lerp(c, BoneWarm, 0.40f);

            if (d < 11f) c = Blood;
            if (d < 5.5f) c = BloodLit;

            c.a = 1f;
            return c;
        }

        private static Color ArrowLeftShader(float u, float v)
        {
            return ArrowShader(u, v, false);
        }

        private static Color ArrowRightShader(float u, float v)
        {
            return ArrowShader(u, v, true);
        }

        private static Color ArrowShader(float u, float v, bool right)
        {
            float x = u * ArrowRes;
            float y = v * ArrowRes;

            float near = right ? 15f : 33f;
            float far = right ? 33f : 15f;

            float distance = Mathf.Min(
                SegmentDistance(x, y, near, 33f, far, 24f),
                SegmentDistance(x, y, far, 24f, near, 15f));

            if (distance > 4.6f) return Clear();

            Color c;
            if (distance < 1.8f) c = BoneWarm;
            else if (distance < 3.2f) c = SteelLit;
            else c = Void;

            c.a = 1f;
            return c;
        }

        /// <summary>A squared stone key tile with a lit top lip, used for keys and every carved button.</summary>
        private static Color KeycapShader(float u, float v)
        {
            float x = u * KeyResW;
            float y = v * KeyResH;
            float d = PlateEdge(x, y, KeyResW, KeyResH, 9f);
            if (d <= 0f) return Clear();

            float shade;
            if (y > KeyResH - 9f) shade = Mathf.Lerp(0.18f, 0.36f, PirateUiPaint.Smooth(KeyResH - 9f, KeyResH, y));
            else if (y < 9f) shade = Mathf.Lerp(0.18f, 0.04f, PirateUiPaint.Smooth(9f, 0f, y));
            else shade = 0.18f;

            Color c = Color.Lerp(StoneDeep, StoneLit, shade);

            float grain = (PirateUiPaint.Hash(Mathf.Floor(x * 0.7f), Mathf.Floor(y * 0.7f)) - 0.5f) * 0.05f;
            c = Tint(c, grain);

            if (d < 1.7f) c = Void;
            else if (d < 4.4f) c = Color.Lerp(SteelMid, SteelLit, PirateUiPaint.Smooth(1.7f, 4.4f, d));
            else if (d < 5.6f) c = Color.Lerp(Void, StoneLit, 0.35f);

            c = Color.Lerp(c, BoneWarm,
                Mathf.Exp(-Mathf.Pow((d - 3.1f) / 1.1f, 2f)) * PirateUiPaint.Smooth(KeyResH - 14f, KeyResH, y) * 0.6f);

            c.a = 1f;
            return c;
        }

        // ------------------------------------------------------------------
        // Small helpers
        // ------------------------------------------------------------------
        private static readonly Vector2 Centre = new Vector2(0.5f, 0.5f);
        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);
        private static readonly Vector2 TopCentre = new Vector2(0.5f, 1f);
        private static readonly Vector2 TopRight = new Vector2(1f, 1f);
        private static readonly Vector2 MidLeft = new Vector2(0f, 0.5f);
        private static readonly Vector2 MidRight = new Vector2(1f, 0.5f);
        private static readonly Vector2 BottomLeft = new Vector2(0f, 0f);
        private static readonly Vector2 BottomCentre = new Vector2(0.5f, 0f);
        private static readonly Vector2 BottomRight = new Vector2(1f, 0f);

        private static RectTransform Page(Transform content, string name)
        {
            return Rect(content, name, TopLeft, TopLeft, Vector2.zero, new Vector2(ColumnW, PageH));
        }

        private static RectTransform Rect(Transform parent, string name, Vector2 anchor, Vector2 pivot,
            Vector2 position, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        private static Image Stretch(Transform parent, string name, Sprite sprite, Color color)
        {
            RectTransform rect = Rect(parent, name, Centre, Centre, Vector2.zero, Vector2.zero);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TMP_Text Text(Transform parent, string name, string value, float size, Color color,
            Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 bounds,
            TextAlignmentOptions alignment, bool wrap = false, TMP_FontAsset face = null)
        {
            RectTransform rect = Rect(parent, name, anchor, pivot, position, bounds);
            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = face != null ? face : font;
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            text.overflowMode = wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;

            Shadow shadow = rect.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.80f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            return text;
        }

        /// <summary>A carved stone button: key tile, bone caption, and a brightening hover tint.</summary>
        private static Button ForgedButton(Transform parent, string name, string caption, float size,
            Color captionColor, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 bounds)
        {
            RectTransform rect = Rect(parent, name, anchor, pivot, position, bounds);

            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = art.keycap;
            image.type = Image.Type.Sliced;
            image.color = Color.white;
            image.raycastTarget = true;

            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = HoverColors();
            button.navigation = new Navigation { mode = Navigation.Mode.None };

            TMP_Text label = Text(rect, "Label", caption, size, captionColor,
                Centre, Centre, Vector2.zero, bounds, TextAlignmentOptions.Center, false, headerFont);
            label.characterSpacing = 6f;

            return button;
        }

        private static ColorBlock HoverColors()
        {
            ColorBlock colors = ColorBlock.defaultColorBlock;
            colors.normalColor = new Color(0.88f, 0.88f, 0.88f, 1f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(0.66f, 0.66f, 0.66f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.10f;
            return colors;
        }
    }
}
#endif
