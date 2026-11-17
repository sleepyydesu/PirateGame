#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using PirateGame.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
// Name the global controller explicitly: if a PirateGame.UI.MainMenuController ever exists again,
// it would otherwise win inside this namespace (that's what broke the first menu build).
using MenuController = global::MainMenuController;

namespace PirateGame.UI.Editor
{
    /// <summary>
    /// Adds the main menu UI to Assets/Scenes/MainMenu.unity (your existing scene: its camera,
    /// lights and other objects are kept; a re-run only replaces what this tool built): a left column (emblem, title, tagline, menu rows, input
    /// hints) over a painted night-sea backdrop (moon, ship silhouette, moonlit water), plus the
    /// shared settings screen, a credits overlay and a "start a new voyage?" confirmation.
    /// Puts MainMenu first in the build list (so the built game opens on it) and keeps TestScene
    /// as the first gameplay scene.
    /// </summary>
    public static class PirateMainMenuCreator
    {
        private const string Menu = "Tools/Pirate Game/Build Main Menu Scene";
        private const string ScenePath = "Assets/Scenes/MainMenu.unity";
        private const string FirstGameplayScenePath = "Assets/Scenes/TestScene.unity";
        private const string ActionsPath = "Assets/Scripts/Player/Integration/PlayerControls_V2.inputactions";

        private const string SpriteFolder = "Assets/PirateGameUI/Sprites/";
        private const string Gen = PirateUiPaint.GeneratedFolder + "/";
        private const string FallbackTitleFontPath = "Assets/UI/BlackOpsOne-Regular SDF.asset";

        private static readonly string[] TitleFontNames = { "UnifrakturCook", "UnifrakturMaguntia", "Pirata", "Fraktur", "Blackletter", "Grenze", "MedievalSharp" };
        private static readonly string[] BodyFontNames = { "Cinzel", "Marcellus", "Trajan", "Cormorant", "IMFell", "Garamond" };

        // ---- Palette ------------------------------------------------------
        private static readonly Color Cream = PirateUiPaint.Hex("#EFE3C2");
        private static readonly Color Gold = PirateUiPaint.Hex("#C9A86A");
        private static readonly Color GoldDim = PirateUiPaint.Hex("#9C8257");
        private static readonly Color Parchment = PirateUiPaint.Hex("#CBBFA3");
        private static readonly Color ParchmentDim = PirateUiPaint.Hex("#8F887C");
        private static readonly Color Bone = PirateUiPaint.Hex("#E3D3AE");

        // ---- Layout (1920x1080, measured from the top-left) ---------------
        private const float ColumnX = 165f;
        private const float RowX = 180f;          // row hit area / banner start
        private const float LabelInset = 51f;     // label x inside a row (=> 231 on screen)
        private const float RowWidth = 560f;
        private static readonly float[] RowCentersY = { 538f, 622f, 699f, 772f, 849f, 922f };

        private static TMP_FontAsset titleFont, bodyFont;
        private static bool titleIsBlackletter;

        private struct Art
        {
            public Sprite background, leftShade, emblem, banner, marker, rule, keycap, skull, swords, plateDark, plateRed, confirmPlate;
        }

        // Hand-made menu art (Assets/PirateGameUI/Sprites/Menu). Painted stand-ins are only used if one is missing.
        private const string MenuFolder = SpriteFolder + "Menu/";

        [MenuItem(Menu)]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Main Menu", "Exit Play Mode first.", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            try
            {
                EditorUtility.DisplayProgressBar("Main Menu", "Painting artwork…", 0.2f);
                ResolveFonts();
                Art art = PaintArt();

                EditorUtility.DisplayProgressBar("Main Menu", "Building scene…", 0.6f);
                // Add the menu to your existing MainMenu scene (camera, lights and anything else you
                // placed stay). Running it again only replaces the parts this tool built.
                Scene scene = System.IO.File.Exists(ScenePath)
                    ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
                    : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                RemovePreviousBuild();
                EnsureCameraAndEvents();
                MenuController controller = BuildMenuCanvas(art);

                // The same settings screen as in game; bindings edited here use the player's actions asset.
                PirateSettingsCreator.Create();
                PirateSettingsMenu settings = Object.FindAnyObjectByType<PirateSettingsMenu>(FindObjectsInactive.Include);
                if (settings != null)
                {
                    var so = new SerializedObject(settings);
                    SerializedProperty fallback = so.FindProperty("fallbackActions");
                    if (fallback != null) fallback.objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
                    so.ApplyModifiedPropertiesWithoutUndo();

                    var cso = new SerializedObject(controller);
                    cso.FindProperty("settingsMenu").objectReferenceValue = settings;
                    cso.ApplyModifiedPropertiesWithoutUndo();
                }

                EditorSceneManager.SaveScene(scene, ScenePath);
                UpdateBuildList();
                Debug.Log("[MainMenu] Built " + ScenePath + " and set it as the first scene in the build list. " +
                          "New Voyage / Continue open TestScene.", controller);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        // ================================================================ scene shell

        /// <summary>Deletes only what an earlier run of this tool created (menu canvas, settings screen).</summary>
        private static void RemovePreviousBuild()
        {
            foreach (MenuController old in Object.FindObjectsByType<MenuController>(FindObjectsInactive.Include))
                Object.DestroyImmediate(old.gameObject);
            foreach (PirateSettingsMenu old in Object.FindObjectsByType<PirateSettingsMenu>(FindObjectsInactive.Include))
                Object.DestroyImmediate(old.gameObject);
            // An earlier run could end up with the other MainMenuController on the canvas; the canvas
            // name is how this tool recognises its own object.
            foreach (GameObject rootObject in SceneManager.GetActiveScene().GetRootGameObjects())
                if (rootObject.name == "MainMenuCanvas") Object.DestroyImmediate(rootObject);
        }

        /// <summary>Uses the scene's existing camera / EventSystem; adds them only if missing.</summary>
        private static void EnsureCameraAndEvents()
        {
            Camera cam = Object.FindAnyObjectByType<Camera>();
            if (cam == null)
            {
                var go = new GameObject("Main Camera", typeof(Camera));
                go.tag = "MainCamera";
                cam = go.GetComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
            }
            // Needed for the button click sounds.
            if (Object.FindAnyObjectByType<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();

            EventSystem es = Object.FindAnyObjectByType<EventSystem>();
            if (es == null) es = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
            InputSystemUIInputModule module = es.GetComponent<InputSystemUIInputModule>();
            if (es.GetComponent<BaseInputModule>() == null)
                module = es.gameObject.AddComponent<InputSystemUIInputModule>(); // assigns default UI actions itself at runtime

            // An earlier run copied the default actions INTO the scene; clear that copy so the module
            // uses the package's defaults like a normally created EventSystem.
            if (module != null && module.actionsAsset != null && !AssetDatabase.Contains(module.actionsAsset))
                module.actionsAsset = null;
        }

        private static MenuController BuildMenuCanvas(Art art)
        {
            var root = new GameObject("MainMenuCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster), typeof(MenuController));
            root.layer = LayerMask.NameToLayer("UI");
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10; // settings screen (60) draws above
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            Transform r = root.transform;

            // ---- Backdrop: night sea, darkened behind the menu column ----
            Stretch(NewImage("Background", r, art.background, Color.white));
            if (art.leftShade != null)
            {
                Image shade = NewImage("Left Shade", r, art.leftShade, new Color(1f, 1f, 1f, 0.9f));
                RectTransform sr = shade.rectTransform;
                sr.anchorMin = new Vector2(0f, 0f);
                sr.anchorMax = new Vector2(0f, 1f);
                sr.pivot = new Vector2(0f, 0.5f);
                sr.sizeDelta = new Vector2(1150f, 0f);
                sr.anchoredPosition = Vector2.zero;
            }

            // ---- Emblem, title, tagline ----
            if (art.emblem != null)
            {
                Image emblem = NewImage("Title Emblem", r, art.emblem, Color.white);
                TopLeft(emblem.rectTransform, 243f, 174f, 140f, 70f, new Vector2(0.5f, 0.5f)); // 320x160 source, 2:1
            }
            else
            {
                Image swords = NewImage("Cutlasses", r, art.swords, new Color(0.82f, 0.84f, 0.88f, 0.9f));
                TopLeft(swords.rectTransform, 243f, 176f, 132f, 57f, new Vector2(0.5f, 0.5f));
                Image skull = NewImage("Skull", r, art.skull, Bone);
                TopLeft(skull.rectTransform, 243f, 171f, 36f, 39f, new Vector2(0.5f, 0.5f));
            }

            string titleText = Nicify(PlayerSettings.productName);
            TMP_Text title = NewText("Title", r, titleIsBlackletter ? titleText : titleText.ToUpperInvariant(), titleFont,
                titleIsBlackletter ? 120f : 96f, Cream, titleIsBlackletter ? 0f : 3f, TextAlignmentOptions.Left);
            TopLeft(title.rectTransform, ColumnX, 285f, 1100f, 140f, new Vector2(0f, 0.5f));
            title.fontSharedMaterial = TitleGlowMaterial(titleFont);
            title.fontStyle = titleIsBlackletter ? FontStyles.Normal : FontStyles.Bold;

            Image rule = NewImage("Title Rule", r, art.rule, Color.white);
            TopLeft(rule.rectTransform, ColumnX, 376f, 470f, 2f, new Vector2(0f, 0.5f));

            TMP_Text tagline = NewText("Tagline", r, "A TALE OF THE CURSED SEAS", bodyFont, 21f, Gold, 9f, TextAlignmentOptions.Left);
            tagline.fontStyle = FontStyles.Bold;
            TopLeft(tagline.rectTransform, ColumnX, 405f, 900f, 36f, new Vector2(0f, 0.5f));

            // ---- Selection banner (behind the rows) ----
            Image banner = NewImage("Selection Banner", r, art.banner, Color.white);
            bool bannerSliced = art.banner.border != Vector4.zero;
            banner.type = bannerSliced ? Image.Type.Sliced : Image.Type.Simple;
            // menu_ribbon.png is 660x76 including its faded, notched tail: shown at that size.
            TopLeft(banner.rectTransform, RowX + 6f, RowCentersY[0], bannerSliced ? 460f : 660f, bannerSliced ? 80f : 76f, new Vector2(0f, 0.5f));
            bool handMadeMarker = art.marker != art.skull;
            Image marker = NewImage("Skull Marker", banner.transform, art.marker, handMadeMarker ? Color.white : Bone);
            RectTransform mr = marker.rectTransform;
            mr.anchorMin = mr.anchorMax = new Vector2(0f, 0.5f);
            mr.pivot = new Vector2(0.5f, 0.5f);
            mr.sizeDelta = handMadeMarker ? new Vector2(44f, 44f) : new Vector2(34f, 37f);
            mr.anchoredPosition = new Vector2(4f, 0f);

            // ---- Rows ----
            string[] labels = { "CONTINUE", "NEW VOYAGE", "LOAD GAME", "SETTINGS", "CREDITS", "QUIT" };
            var items = new MainMenuItem[labels.Length];
            for (int i = 0; i < labels.Length; i++)
                items[i] = NewRow(r, labels[i], RowCentersY[i], withDetails: i == 0);
            // Sound kind per row (clips are set in Resources/UIClickSoundSettings; empty kinds use the default click).
            SetSound(items[0].GetComponent<Button>(), UISound.Confirm); // Continue
            SetSound(items[1].GetComponent<Button>(), UISound.Confirm); // New Voyage
            SetSound(items[2].GetComponent<Button>(), UISound.Confirm); // Load Game
            SetSound(items[5].GetComponent<Button>(), UISound.Back);    // Quit

            // ---- Input hints, version ----
            KeyHint(r, "W/S", "NAVIGATE", ColumnX, 1010f, art.keycap);
            KeyHint(r, "E", "SELECT", ColumnX + 213f, 1010f, art.keycap);

            TMP_Text version = NewText("Version", r, "v" + PlayerSettings.bundleVersion, bodyFont, 18f, ParchmentDim, 3f, TextAlignmentOptions.Right);
            RectTransform vr = version.rectTransform;
            vr.anchorMin = vr.anchorMax = new Vector2(1f, 0f);
            vr.pivot = new Vector2(1f, 0.5f);
            vr.sizeDelta = new Vector2(240f, 30f);
            vr.anchoredPosition = new Vector2(-90f, 70f);

            // ---- Overlays ----
            BuildCredits(r, art, out GameObject credits, out Button creditsClose);
            BuildConfirm(r, art, out GameObject confirm, out Button yes, out Button no);

            // ---- Wire the controller ----
            MenuController controller = root.GetComponent<MenuController>();
            var so = new SerializedObject(controller);
            so.FindProperty("firstGameplayScene").stringValue = System.IO.Path.GetFileNameWithoutExtension(FirstGameplayScenePath);
            so.FindProperty("continueItem").objectReferenceValue = items[0];
            so.FindProperty("newVoyageItem").objectReferenceValue = items[1];
            so.FindProperty("loadGameItem").objectReferenceValue = items[2];
            so.FindProperty("settingsItem").objectReferenceValue = items[3];
            so.FindProperty("creditsItem").objectReferenceValue = items[4];
            so.FindProperty("quitItem").objectReferenceValue = items[5];
            so.FindProperty("selectionBanner").objectReferenceValue = banner.rectTransform;
            so.FindProperty("versionText").objectReferenceValue = version;
            so.FindProperty("creditsPanel").objectReferenceValue = credits;
            so.FindProperty("creditsCloseButton").objectReferenceValue = creditsClose;
            so.FindProperty("confirmPanel").objectReferenceValue = confirm;
            so.FindProperty("confirmYesButton").objectReferenceValue = yes;
            so.FindProperty("confirmNoButton").objectReferenceValue = no;
            so.ApplyModifiedPropertiesWithoutUndo();
            return controller;
        }

        private static MainMenuItem NewRow(Transform parent, string label, float centerY, bool withDetails)
        {
            float height = withDetails ? 84f : 66f;
            Image hit = NewImage(label, parent, null, new Color(0f, 0f, 0f, 0f));
            hit.raycastTarget = true;
            TopLeft(hit.rectTransform, RowX, centerY, RowWidth, height, new Vector2(0f, 0.5f));

            var button = hit.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;           // the menu colours the label
            button.navigation = new Navigation { mode = Navigation.Mode.None }; // the menu does keyboard/gamepad

            TMP_Text text = NewText("Label", hit.transform, label, bodyFont, 31f, Parchment, 5f, TextAlignmentOptions.Left);
            text.fontStyle = FontStyles.Bold;
            RectTransform tr = text.rectTransform;
            tr.anchorMin = tr.anchorMax = new Vector2(0f, 0.5f);
            tr.pivot = new Vector2(0f, 0.5f);
            tr.sizeDelta = new Vector2(RowWidth - LabelInset, 40f);
            tr.anchoredPosition = new Vector2(LabelInset, withDetails ? 13f : 0f);

            TMP_Text details = null;
            if (withDetails)
            {
                details = NewText("Details", hit.transform, "Level 1 · 0 doubloons · Last checkpoint", bodyFont, 18f, Parchment, 1f, TextAlignmentOptions.Left);
                details.fontStyle = FontStyles.SmallCaps;
                RectTransform dr = details.rectTransform;
                dr.anchorMin = dr.anchorMax = new Vector2(0f, 0.5f);
                dr.pivot = new Vector2(0f, 0.5f);
                dr.sizeDelta = new Vector2(RowWidth, 26f);
                dr.anchoredPosition = new Vector2(LabelInset, -21f);
            }

            var item = hit.gameObject.AddComponent<MainMenuItem>();
            var so = new SerializedObject(item);
            so.FindProperty("label").objectReferenceValue = text;
            so.FindProperty("details").objectReferenceValue = details;
            so.ApplyModifiedPropertiesWithoutUndo();
            return item;
        }

        private static void KeyHint(Transform parent, string key, string label, float x, float centerY, Sprite keycap)
        {
            float keyWidth = Mathf.Max(36f, 18f + key.Length * 13f);
            Image cap = NewImage("Key " + key, parent, keycap, new Color(Gold.r, Gold.g, Gold.b, 0.85f));
            cap.type = Image.Type.Sliced;
            TopLeft(cap.rectTransform, x, centerY, keyWidth, 34f, new Vector2(0f, 0.5f));
            TMP_Text k = NewText("Key", cap.transform, key, bodyFont, 17f, Gold, 0f, TextAlignmentOptions.Center);
            k.fontStyle = FontStyles.Bold;
            Stretch(k.rectTransform);

            TMP_Text t = NewText("Hint " + label, parent, label, bodyFont, 18f, ParchmentDim, 4f, TextAlignmentOptions.Left);
            TopLeft(t.rectTransform, x + keyWidth + 12f, centerY, 200f, 30f, new Vector2(0f, 0.5f));
        }

        private static void BuildCredits(Transform parent, Art art, out GameObject panel, out Button close)
        {
            Image backdrop = NewImage("Credits", parent, null, new Color(0.02f, 0.027f, 0.04f, 0.94f));
            backdrop.raycastTarget = true;
            Stretch(backdrop);
            panel = backdrop.gameObject;
            Transform p = panel.transform;

            TMP_Text heading = NewText("Heading", p, titleIsBlackletter ? "Credits" : "CREDITS", titleFont, 64f, Cream, titleIsBlackletter ? 0f : 4f, TextAlignmentOptions.Center);
            Center(heading.rectTransform, 0f, 300f, 900f, 90f);
            Image rule = NewImage("Rule", p, art.rule, Color.white);
            Center(rule.rectTransform, 0f, 245f, 520f, 2f);

            TMP_Text body = NewText("Body", p,
                "<size=26><color=#C9A86A>" + Nicify(PlayerSettings.productName).ToUpperInvariant() + "</color></size>\n\n" +
                "Design & Development\n<color=#EFE3C2>Your team here</color>\n\n" +
                "Art, Music & Sound\n<color=#EFE3C2>Asset authors here</color>\n\n" +
                "Made with Unity",
                bodyFont, 24f, Parchment, 2f, TextAlignmentOptions.Center);
            body.textWrappingMode = TextWrappingModes.Normal;
            Center(body.rectTransform, 0f, 20f, 1000f, 420f);

            close = NewPlateButton(p, "Return", "RETURN", art.plateDark, 0f, -300f, 300f, 76f);
            SetSound(close, UISound.Back);
            panel.SetActive(false);
        }

        private static void BuildConfirm(Transform parent, Art art, out GameObject panel, out Button yes, out Button no)
        {
            Image backdrop = NewImage("Confirm New Voyage", parent, null, new Color(0f, 0f, 0f, 0.72f));
            backdrop.raycastTarget = true;
            Stretch(backdrop);
            panel = backdrop.gameObject;
            Transform p = panel.transform;

            Image plate = NewImage("Plate", p, art.confirmPlate, Color.white);
            plate.type = Image.Type.Sliced;
            Center(plate.rectTransform, 0f, 10f, 860f, 330f);

            TMP_Text heading = NewText("Heading", p, titleIsBlackletter ? "A New Voyage?" : "A NEW VOYAGE?", titleFont, 50f, Cream, titleIsBlackletter ? 0f : 3f, TextAlignmentOptions.Center);
            Center(heading.rectTransform, 0f, 90f, 760f, 70f);
            TMP_Text body = NewText("Body", p, "Your saved progress will be lost.", bodyFont, 23f, Parchment, 2f, TextAlignmentOptions.Center);
            Center(body.rectTransform, 0f, 30f, 760f, 40f);

            yes = NewPlateButton(p, "Set Sail", "SET SAIL", art.plateRed, -170f, -70f, 300f, 76f);
            no = NewPlateButton(p, "Stay Ashore", "STAY ASHORE", art.plateDark, 170f, -70f, 300f, 76f);
            SetSound(yes, UISound.Danger); // wipes the save
            SetSound(no, UISound.Back);
            panel.SetActive(false);
        }

        private static Button NewPlateButton(Transform parent, string name, string label, Sprite plate, float x, float y, float w, float h)
        {
            Image img = NewImage(name, parent, plate, Color.white);
            img.type = Image.Type.Sliced;
            img.raycastTarget = true;
            Center(img.rectTransform, x, y, w, h);
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            ColorBlock c = b.colors;
            c.normalColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            c.highlightedColor = Color.white;
            c.selectedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            c.pressedColor = new Color(0.66f, 0.66f, 0.66f, 1f);
            c.fadeDuration = 0.08f;
            b.colors = c;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            TMP_Text t = NewText("Label", img.transform, label, bodyFont, 25f, PirateUiPaint.Hex("#F1E6CC"), 4f, TextAlignmentOptions.Center);
            t.fontStyle = FontStyles.Bold;
            Stretch(t.rectTransform);
            return b;
        }

        /// <summary>Gives a button a specific UI sound kind (saved in the scene, editable in the Inspector).</summary>
        internal static void SetSound(Button button, UISound sound)
        {
            if (button == null) return;
            ButtonClickSound s = button.GetComponent<ButtonClickSound>();
            if (s == null) s = button.gameObject.AddComponent<ButtonClickSound>();
            s.sound = sound;
        }

        // ================================================================ build list

        private static void UpdateBuildList()
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            scenes.RemoveAll(s => s.path == ScenePath || s.path == FirstGameplayScenePath);
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            scenes.Insert(1, new EditorBuildSettingsScene(FirstGameplayScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ================================================================ small builders

        private static Image NewImage(string name, Transform parent, Sprite sprite, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.layer = LayerMask.NameToLayer("UI");
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static TMP_Text NewText(string name, Transform parent, string text, TMP_FontAsset font, float size, Color color,
                                        float spacing, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.layer = LayerMask.NameToLayer("UI");
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.characterSpacing = spacing;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static void Stretch(Graphic g) => Stretch(g.rectTransform);

        private static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        /// <summary>Anchored to the top-left; (x, y) measured from the top-left in reference pixels.</summary>
        private static void TopLeft(RectTransform r, float x, float y, float w, float h, Vector2 pivot)
        {
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = pivot;
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, -y);
        }

        private static void Center(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, y);
        }

        /// <summary>"PirateGame" → "Pirate Game".</summary>
        private static string Nicify(string s) => string.IsNullOrEmpty(s) ? "Pirate Game" : ObjectNames.NicifyVariableName(s);

        // ================================================================ fonts

        private static void ResolveFonts()
        {
            TMP_FontAsset[] all = AssetDatabase.FindAssets("t:TMP_FontAsset")
                .Select(g => AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(f => f != null).ToArray();
            titleFont = FirstMatch(all, TitleFontNames);
            titleIsBlackletter = titleFont != null;
            if (titleFont == null) titleFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FallbackTitleFontPath);
            if (titleFont == null) titleFont = TMP_Settings.defaultFontAsset;
            bodyFont = FirstMatch(all, BodyFontNames) ?? TMP_Settings.defaultFontAsset;
        }

        private static TMP_FontAsset FirstMatch(TMP_FontAsset[] fonts, string[] names)
        {
            foreach (string n in names)
            {
                TMP_FontAsset f = fonts.FirstOrDefault(x => x.name.Replace(" ", "").IndexOf(n, System.StringComparison.OrdinalIgnoreCase) >= 0);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>Title font with a soft warm underlay (the glow around the title).</summary>
        private static Material TitleGlowMaterial(TMP_FontAsset font)
        {
            if (font == null || font.material == null) return null;
            string path = Gen + $"MainMenu_TitleGlow_{new string(font.name.Where(char.IsLetterOrDigit).ToArray())}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(font.material);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.CopyPropertiesFromMaterial(font.material);
            mat.EnableKeyword("UNDERLAY_ON");
            mat.SetColor("_UnderlayColor", new Color(0.78f, 0.36f, 0.12f, 0.45f));
            mat.SetFloat("_UnderlaySoftness", 1f);
            mat.SetFloat("_UnderlayDilate", 0.3f);
            mat.SetFloat("_UnderlayOffsetX", 0f);
            mat.SetFloat("_UnderlayOffsetY", 0f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        // ================================================================ artwork

        private static Art PaintArt()
        {
            PirateUiPaint.EnsureFolders();
            var art = new Art
            {
                skull = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + "skull_icon.png"),
                swords = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + "cutlasses.png"),
                plateDark = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + "loot_plate.png"),
                confirmPlate = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + "banner_plate.png"),
                plateRed = AssetDatabase.LoadAssetAtPath<Sprite>(Gen + "DeathPanel_PlateRed.png"),
                keycap = AssetDatabase.LoadAssetAtPath<Sprite>(Gen + "DeathPanel_LabelFrame.png"),
            };
            if (art.plateRed == null) art.plateRed = art.plateDark;

            art.background = LoadMenuSprite("menu_background.png");
            art.leftShade = LoadMenuSprite("left_shade.png");
            art.emblem = LoadMenuSprite("title_emblem.png");
            art.rule = LoadMenuSprite("title_divider.png");
            art.banner = LoadMenuSprite("menu_ribbon.png");
            art.marker = LoadMenuSprite("menu_skull.png");
            Sprite badge = LoadMenuSprite("key_badge.png", sliceBorder: 14);
            if (badge != null) art.keycap = badge;

            // Painted stand-ins for anything missing from the Menu folder.
            if (art.keycap == null) art.keycap = PaintKeycap();
            if (art.marker == null) art.marker = art.skull;
            if (art.background == null)
                art.background = PirateUiPaint.Paint(Gen + "MainMenu_Background.png", BgW, BgH, Backdrop, Vector4.zero, 2);
            if (art.banner == null)
                art.banner = PirateUiPaint.Paint(Gen + "MainMenu_Selection.png", 512, 80, SelectionBanner, new Vector4(12, 0, 92, 0), 3);
            if (art.rule == null)
                art.rule = PirateUiPaint.Paint(Gen + "MainMenu_TitleRule.png", 512, 4, (u, v) =>
                {
                    float fade = PirateUiPaint.Smooth(0f, 0.04f, u) * PirateUiPaint.Smooth(0f, 0.55f, 1f - u);
                    return new Color(GoldDim.r, GoldDim.g, GoldDim.b, 0.85f * fade);
                }, Vector4.zero, 2);
            return art;
        }

        /// <summary>Loads a sprite from the Menu folder; with <paramref name="sliceBorder"/>, gives it a
        /// 9-slice border (if it has none) so it can stretch without distorting its corners.</summary>
        private static Sprite LoadMenuSprite(string file, int sliceBorder = 0)
        {
            string path = MenuFolder + file;
            if (sliceBorder > 0 && AssetImporter.GetAtPath(path) is TextureImporter importer && importer.spriteBorder == Vector4.zero)
            {
                importer.spriteBorder = new Vector4(sliceBorder, sliceBorder, sliceBorder, sliceBorder);
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static Sprite PaintKeycap()
        {
            const int w = 48, h = 32;
            return PirateUiPaint.Paint(Gen + "MainMenu_Keycap.png", w, h, (u, v) =>
            {
                float px = u * w - w * 0.5f, py = v * h - h * 0.5f;
                float qx = Mathf.Abs(px) - (w * 0.5f - 4.5f), qy = Mathf.Abs(py) - (h * 0.5f - 4.5f);
                float d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - 3f;
                return new Color(1f, 1f, 1f, 1f - PirateUiPaint.Smooth(0.5f, 1.3f, Mathf.Abs(d)));
            }, new Vector4(8, 8, 8, 8), 4);
        }

        /// <summary>Crimson banner with a gold top edge, fading and narrowing to a ragged point on the right.</summary>
        private static Color SelectionBanner(float u, float v)
        {
            float px = u * 512f;
            float tipStart = 512f - 92f;
            float halfHeight = 0.5f;
            if (px > tipStart)
            {
                float t = (px - tipStart) / 92f;                      // 0 → 1 across the tip
                halfHeight = Mathf.Lerp(0.5f, 0.04f, t * t);
                halfHeight += 0.03f * Mathf.Sin(t * 19f) * (1f - t);  // torn-cloth notches
            }
            float dv = Mathf.Abs(v - 0.5f);
            float edge = 1f - PirateUiPaint.Smooth(halfHeight - 0.02f, halfHeight, dv);
            if (edge <= 0f) return Color.clear;

            Color deep = PirateUiPaint.Hex("#5E0D13"), lit = PirateUiPaint.Hex("#9E1B22");
            Color c = Color.Lerp(deep, lit, Mathf.Clamp01(0.35f + v * 0.65f));
            c *= Mathf.Lerp(1f, 0.8f, u);                              // darker toward the point
            float alpha = 0.96f * edge * Mathf.Lerp(1f, 0.85f, PirateUiPaint.Smooth(0.6f, 1f, u));

            // Thin gold line along the top edge, fading out toward the tip.
            float top = 1f - PirateUiPaint.Smooth(0.012f, 0.03f, Mathf.Abs(v - (0.5f + halfHeight - 0.02f)));
            float goldFade = 1f - PirateUiPaint.Smooth(0.55f, 0.85f, u);
            c = Color.Lerp(c, Gold, top * goldFade * 0.9f);
            c.a = alpha;
            return c;
        }

        // Night sea, painted in the reference's 1280x720 coordinate space (y measured from the top).
        private const int BgW = 1280, BgH = 720;
        private const float Horizon = 470f;

        private static Color Backdrop(float u, float v)
        {
            float x = u * BgW, y = (1f - v) * BgH;
            Color c;

            if (y < Horizon)
            {
                // Sky: deep blue-black, a touch lighter toward the horizon.
                float t = y / Horizon;
                c = Color.Lerp(PirateUiPaint.Hex("#0A0F16"), PirateUiPaint.Hex("#141D28"), t * t);

                // Thin haze bands drifting past the moon.
                float haze = Gauss(y - 176f, 18f) * PirateUiPaint.Smooth(560f, 860f, x) * (1f - PirateUiPaint.Smooth(1150f, 1280f, x));
                haze += 0.6f * Gauss(y - 118f, 10f) * PirateUiPaint.Smooth(700f, 900f, x) * (1f - PirateUiPaint.Smooth(1060f, 1200f, x));
                c = Add(c, PirateUiPaint.Hex("#1E2935"), haze * 0.55f);

                // Moon glow, then the disc with a cloud streak across its lower half.
                float dm = Vector2.Distance(new Vector2(x, y), new Vector2(985f, 145f));
                c = Add(c, PirateUiPaint.Hex("#3C4552"), Gauss(dm, 130f) * 0.32f + Gauss(dm, 70f) * 0.25f);
                if (dm < 55f)
                {
                    Color disc = Color.Lerp(PirateUiPaint.Hex("#DDD7C6"), PirateUiPaint.Hex("#BDB6A4"), Mathf.Clamp01((y - 100f) / 100f));
                    float streak = Gauss(y - 160f, 6f) * 0.55f + Gauss(y - 178f, 4f) * 0.35f;
                    disc = Color.Lerp(disc, c, streak);
                    float rim = 1f - PirateUiPaint.Smooth(53.5f, 55f, dm);
                    c = Color.Lerp(c, disc, rim);
                }

                // Distant headland on the right.
                float cliffTop = Horizon - CliffHeight(x);
                if (y > cliffTop) c = Color.Lerp(c, PirateUiPaint.Hex("#0D131A"), 0.85f);
            }
            else
            {
                // Sea: darker with depth.
                float t = (y - Horizon) / (BgH - Horizon);
                c = Color.Lerp(PirateUiPaint.Hex("#0C131B"), PirateUiPaint.Hex("#04070B"), Mathf.Sqrt(t));

                // Moonlight column on the water, with a gentle shimmer.
                float column = Gauss(x - 985f, 62f) * (1f - 0.55f * t);
                float shimmer = 0.78f + 0.22f * Mathf.Sin(y * 1.9f + Mathf.Sin(x * 0.07f) * 2f);
                c = Add(c, PirateUiPaint.Hex("#2B3440"), column * shimmer * 0.75f);

                // Bright glints across the column.
                c = Add(c, PirateUiPaint.Hex("#59616D"), Streak(x, y, 521f, 880f, 1090f) * 0.7f);
                c = Add(c, PirateUiPaint.Hex("#59616D"), Streak(x, y, 560f, 920f, 1050f) * 0.6f);
                c = Add(c, PirateUiPaint.Hex("#59616D"), Streak(x, y, 610f, 860f, 1110f) * 0.45f);
            }

            // Ship silhouette (with its red pennant).
            float ship = ShipCoverage(x, y, out bool flag);
            if (ship > 0f) c = Color.Lerp(c, flag ? PirateUiPaint.Hex("#8E1B1B") : PirateUiPaint.Hex("#05080C"), ship);

            // Darken the left third for the menu text, and the corners.
            c *= Mathf.Lerp(0.42f, 1f, PirateUiPaint.Smooth(240f, 760f, x));
            float dx = (u - 0.5f) * 2f, dy = (v - 0.5f) * 2f;
            c *= 1f - 0.35f * PirateUiPaint.Smooth(0.7f, 1.45f, Mathf.Sqrt(dx * dx + dy * dy));
            c.a = 1f;
            return c;
        }

        private static float Gauss(float d, float width) => Mathf.Exp(-(d * d) / (width * width));

        private static Color Add(Color c, Color light, float amount) =>
            new Color(c.r + light.r * amount, c.g + light.g * amount, c.b + light.b * amount, 1f);

        private static float Streak(float x, float y, float sy, float x0, float x1)
        {
            float line = 1f - PirateUiPaint.Smooth(0.6f, 1.6f, Mathf.Abs(y - sy));
            float span = PirateUiPaint.Smooth(x0, x0 + 40f, x) * PirateUiPaint.Smooth(-x1, -(x1 - 40f), -x);
            return line * span;
        }

        private static float CliffHeight(float x)
        {
            float[] xs = { 1020f, 1090f, 1140f, 1210f, 1280f };
            float[] hs = { 0f, 70f, 125f, 155f, 148f };
            if (x <= xs[0]) return 0f;
            for (int i = 1; i < xs.Length; i++)
                if (x <= xs[i]) return Mathf.Lerp(hs[i - 1], hs[i], (x - xs[i - 1]) / (xs[i] - xs[i - 1]));
            return hs[hs.Length - 1];
        }

        private static readonly Rect[] Sails =
        {
            // mast at x≈850
            Rect.MinMaxRect(820f, 318f, 880f, 365f), Rect.MinMaxRect(814f, 371f, 886f, 428f),
            // main mast at x≈912
            Rect.MinMaxRect(880f, 292f, 946f, 326f), Rect.MinMaxRect(875f, 331f, 951f, 380f), Rect.MinMaxRect(870f, 386f, 956f, 442f),
            // mast at x≈967
            Rect.MinMaxRect(940f, 332f, 996f, 372f), Rect.MinMaxRect(936f, 378f, 1001f, 428f),
        };

        /// <summary>0..1 coverage of the ship at (x, y); flag = the pixel belongs to the pennant.</summary>
        private static float ShipCoverage(float x, float y, out bool flag)
        {
            flag = false;

            // Pennant at the main mast head.
            if (x >= 914f && x <= 936f && y >= 268f && y <= 277f)
            {
                float half = 4.5f * (1f - (x - 914f) / 22f);
                if (Mathf.Abs(y - 272.5f) <= half) { flag = true; return 1f; }
            }

            // Hull: wider at the deck, tapering to the waterline; raised stern on the left.
            if (y >= 462f && y <= 490f)
            {
                float k = (y - 462f) / 28f;
                float left = Mathf.Lerp(770f, 800f, k), right = Mathf.Lerp(1050f, 1030f, k);
                if (x >= left && x <= right) return 1f;
            }
            if (x >= 772f && x <= 805f && y >= 448f && y <= 462f) return 1f;
            if (x >= 1030f && x <= 1048f && y >= 455f && y <= 462f) return 1f;

            // Bowsprit.
            if (x >= 1040f && x <= 1098f)
            {
                float lineY = Mathf.Lerp(462f, 440f, (x - 1040f) / 58f);
                if (Mathf.Abs(y - lineY) <= 1.4f) return 1f;
            }

            // Masts.
            if (Mathf.Abs(x - 850f) <= 1.8f && y >= 300f && y <= 462f) return 1f;
            if (Mathf.Abs(x - 912f) <= 2f && y >= 266f && y <= 462f) return 1f;
            if (Mathf.Abs(x - 967f) <= 1.8f && y >= 312f && y <= 462f) return 1f;

            // Sails, each with a slightly billowing bottom edge.
            foreach (Rect s in Sails)
            {
                if (x < s.xMin || x > s.xMax || y < s.yMin) continue;
                float bulge = 5f * Mathf.Sin(Mathf.PI * (x - s.xMin) / s.width);
                if (y <= s.yMax + bulge) return 1f;
            }

            // Rigging lines from the main mast head to bow and stern.
            if (OnLine(x, y, 912f, 268f, 1092f, 442f) || OnLine(x, y, 912f, 268f, 780f, 450f)) return 0.55f;
            return 0f;
        }

        private static bool OnLine(float x, float y, float x0, float y0, float x1, float y1)
        {
            if (x < Mathf.Min(x0, x1) || x > Mathf.Max(x0, x1)) return false;
            float t = (x - x0) / (x1 - x0);
            return Mathf.Abs(y - Mathf.Lerp(y0, y1, t)) <= 0.7f;
        }
    }
}
#endif
