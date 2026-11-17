#if UNITY_EDITOR
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace PirateGame.UI.Editor
{
    /// <summary>
    /// Rebuilds the "You Died" death panel in the open scene:
    ///
    ///            crossed cutlasses + skull
    ///   ───────────────────────────────────────────   gold rule
    ///                    You Died                       red, glowing, on a dark band
    ///            SENT TO DAVY JONES' LOCKER
    ///   ───────────────────────────────────────────   gold rule
    ///     YOU HAVE DIED CHILD. BUT YOU HAVE ANOTHER CHANCE.
    ///        [ RISE AGAIN ]      [ ABANDON SHIP ]
    ///         You will return to the last checkpoint.
    ///
    /// The panel object itself is kept (DeathPanelController.deathPanel keeps pointing at it); its
    /// children are replaced. Buttons are wired to DeathPanelController.RestartGame / QuitGame.
    /// Uses the existing skull_icon, cutlasses and loot_plate sprites; the red plate, vignette,
    /// band and rules are painted into Assets/PirateGameUI/Generated.
    ///
    /// Fonts: if the project contains a TMP font asset whose name matches one of the names in
    /// <see cref="TitleFontNames"/> / <see cref="BodyFontNames"/> it is used, otherwise
    /// BlackOpsOne (title) and the TMP default font (everything else).
    /// </summary>
    public static class PirateDeathPanelCreator
    {
        private const string Menu = "Tools/Pirate Game/Rebuild Death Panel";
        private const string PanelName = "You Died";

        private const string SpriteFolder = "Assets/PirateGameUI/Sprites/";
        private const string SkullPath = SpriteFolder + "skull_icon.png";
        private const string SwordsPath = SpriteFolder + "cutlasses.png";
        private const string DarkPlatePath = SpriteFolder + "loot_plate.png";
        private const string GlowPath = SpriteFolder + "glow_soft.png";
        private const string Gen = PirateUiPaint.GeneratedFolder + "/";
        private const string FallbackTitleFontPath = "Assets/UI/BlackOpsOne-Regular SDF.asset";

        // Blackletter / pirate display faces first, then serif capitals. Drop any of these into the
        // project as a TMP font asset and re-run the menu to use it.
        private static readonly string[] TitleFontNames = { "UnifrakturCook", "UnifrakturMaguntia", "Pirata", "Fraktur", "Blackletter", "Grenze", "MedievalSharp" };
        private static readonly string[] BodyFontNames = { "Cinzel", "Marcellus", "Trajan", "Cormorant", "IMFell", "Garamond" };

        // ---- Palette ------------------------------------------------------
        private static readonly Color Backdrop = PirateUiPaint.Hex("#0C1016");
        private static readonly Color BloodEdge = PirateUiPaint.Hex("#5E0A10");
        private static readonly Color BandInk = PirateUiPaint.Hex("#020304");
        private static readonly Color Gold = PirateUiPaint.Hex("#C9A86A");
        private static readonly Color GoldDim = PirateUiPaint.Hex("#9C8257");
        private static readonly Color TitleRed = PirateUiPaint.Hex("#C0161E");
        private static readonly Color Parchment = PirateUiPaint.Hex("#B9B1A3");
        private static readonly Color ParchmentDim = PirateUiPaint.Hex("#8F887C");
        private static readonly Color LabelCream = PirateUiPaint.Hex("#F1E6CC");

        private static TMP_FontAsset titleFont, bodyFont;
        private static bool titleIsBlackletter;

        [MenuItem(Menu)]
        public static void Build()
        {
            DeathPanelController controller = Object.FindAnyObjectByType<DeathPanelController>(FindObjectsInactive.Include);
            GameObject panel = FindPanel(controller);
            if (panel == null)
            {
                EditorUtility.DisplayDialog("Rebuild Death Panel",
                    "No death panel found. Expected DeathPanelController.deathPanel, or a GameObject named " +
                    $"'{PanelName}' under a Canvas, in the open scene.", "OK");
                return;
            }

            ResolveFonts();
            Art art = PaintArt();

            Undo.RegisterFullObjectHierarchyUndo(panel, "Rebuild Death Panel");
            FixCanvas(panel);
            ClearChildren(panel.transform);

            var root = (RectTransform)panel.transform;
            Stretch(root);
            // The panel's own Image only catches clicks (so the HUD/settings underneath can't be clicked);
            // it is fully transparent. The visible backdrop is a dedicated child, so whatever colour the
            // old panel Image had doesn't leak through.
            // Explicit null checks: in the Editor a missing GetComponent result is a "fake null" that ?? doesn't catch.
            Image clickBlocker = panel.GetComponent<Image>();
            if (clickBlocker == null) clickBlocker = Undo.AddComponent<Image>(panel);
            Undo.RecordObject(clickBlocker, "Rebuild Death Panel");
            clickBlocker.sprite = null;
            clickBlocker.color = new Color(0f, 0f, 0f, 0f);
            clickBlocker.raycastTarget = true;
            CanvasGroup group = panel.GetComponent<CanvasGroup>();
            if (group == null) group = Undo.AddComponent<CanvasGroup>(panel);
            Undo.RecordObject(group, "Rebuild Death Panel");
            group.alpha = 1f;
            group.interactable = true;
            group.blocksRaycasts = true;

            // ---- Backdrop: near-opaque dark navy, red vignette at the edges ----
            Stretch(NewImage("Backdrop", root, null, new Color(Backdrop.r, Backdrop.g, Backdrop.b, 0.96f)).rectTransform);
            Stretch(NewImage("Blood Vignette", root, art.vignette, Color.white).rectTransform);

            // ---- Emblem ----
            Image swords = NewImage("Cutlasses", root, art.swords, new Color(0.82f, 0.84f, 0.88f, 0.9f));
            Place(swords.rectTransform, 0f, 282f, 236f, 102f);
            Image skull = NewImage("Skull", root, art.skull, PirateUiPaint.Hex("#E3D3AE"));
            Place(skull.rectTransform, 0f, 290f, 62f, 67f);

            // ---- Band with gold rules ----
            Image band = NewImage("Band", root, art.band, Color.white);
            Place(band.rectTransform, 0f, 78f, 0f, 276f, stretchX: true);
            Image ruleTop = NewImage("Rule Top", root, art.rule, Color.white);
            Place(ruleTop.rectTransform, 0f, 78f + 138f, 0f, 2f, stretchX: true);
            Image ruleBottom = NewImage("Rule Bottom", root, art.rule, Color.white);
            Place(ruleBottom.rectTransform, 0f, 78f - 138f, 0f, 2f, stretchX: true);

            Image glow = NewImage("Title Glow", root, art.glow, new Color(0.75f, 0.05f, 0.07f, 0.28f));
            Place(glow.rectTransform, 0f, 108f, 860f, 240f);

            TMP_Text title = NewText("Title", root, titleIsBlackletter ? "You Died" : "YOU DIED", titleFont,
                titleIsBlackletter ? 150f : 124f, TitleRed, titleIsBlackletter ? 0f : 6f);
            Place(title.rectTransform, 0f, 112f, 1400f, 180f);
            title.fontSharedMaterial = TitleGlowMaterial(titleFont);
            title.fontStyle = titleIsBlackletter ? FontStyles.Normal : FontStyles.Bold;

            TMP_Text subtitle = NewText("Subtitle", root, "SENT TO DAVY JONES' LOCKER", bodyFont, 24f, Gold, 38f);
            Place(subtitle.rectTransform, 0f, -6f, 1200f, 40f);
            subtitle.fontStyle = FontStyles.Bold;

            // ---- Message, buttons, hint ----
            TMP_Text message = NewText("Message", root, "YOU HAVE DIED CHILD. BUT YOU HAVE ANOTHER CHANCE.", bodyFont, 23f, Parchment, 4f);
            Place(message.rectTransform, 0f, -128f, 1400f, 40f);

            Button rise = NewButton("Rise Again", root, art.redPlate, art.labelFrame, "RISE AGAIN", -216f, -250f, 480f, 88f);
            Button abandon = NewButton("Abandon Ship", root, art.darkPlate, art.labelFrame, "ABANDON SHIP", 262f, -250f, 390f, 88f);

            TMP_Text hint = NewText("Hint", root, "You will return to the last checkpoint.", bodyFont, 20f, ParchmentDim, 3f);
            hint.fontStyle = FontStyles.SmallCaps;
            Place(hint.rectTransform, 0f, -334f, 1200f, 34f);

            // Keyboard / gamepad: left-right between the two buttons.
            SetNavigation(rise, abandon);
            PirateMainMenuCreator.SetSound(rise, UISound.Confirm);
            PirateMainMenuCreator.SetSound(abandon, UISound.Back);

            if (controller != null) Wire(controller, panel, rise, abandon);
            else Debug.LogWarning("[DeathPanel] No DeathPanelController in the scene — buttons are not wired.");

            panel.SetActive(false); // the controller shows it on death
            EditorSceneManager.MarkSceneDirty(panel.scene);
            Selection.activeGameObject = panel;
            Debug.Log($"[DeathPanel] Rebuilt '{panel.name}'. Title font: {titleFont?.name}, body font: {bodyFont?.name}. " +
                      "Enable the object temporarily to preview it, then save the scene.", panel);
        }

        // ================================================================ scene lookup / wiring

        private static GameObject FindPanel(DeathPanelController controller)
        {
            if (controller != null)
            {
                var so = new SerializedObject(controller);
                var prop = so.FindProperty("deathPanel");
                if (prop != null && prop.objectReferenceValue is GameObject go) return go;
            }
            return Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include)
                .Where(t => t.name == PanelName && t.GetComponentInParent<Canvas>(true) != null)
                .Select(t => t.gameObject)
                .FirstOrDefault();
        }

        private static void Wire(DeathPanelController controller, GameObject panel, Button rise, Button abandon)
        {
            UnityEventTools.AddPersistentListener(rise.onClick, controller.RestartGame);
            UnityEventTools.AddPersistentListener(abandon.onClick, controller.QuitGame);

            var so = new SerializedObject(controller);
            so.FindProperty("deathPanel").objectReferenceValue = panel;
            SerializedProperty first = so.FindProperty("firstSelected");
            if (first != null) first.objectReferenceValue = rise;
            so.ApplyModifiedProperties();
        }

        // The panel's Canvas used Constant Pixel Size; scale with the screen so the layout holds at any resolution.
        private static void FixCanvas(GameObject panel)
        {
            Canvas canvas = panel.GetComponentInParent<Canvas>(true);
            if (canvas == null) return;
            canvas = canvas.rootCanvas;
            Undo.RecordObject(canvas, "Rebuild Death Panel");
            canvas.sortingOrder = Mathf.Max(canvas.sortingOrder, 100); // above HUD and settings

            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = Undo.AddComponent<CanvasScaler>(canvas.gameObject);
            Undo.RecordObject(scaler, "Rebuild Death Panel");
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                Undo.DestroyObjectImmediate(t.GetChild(i).gameObject);
        }

        // ================================================================ builders

        private static Image NewImage(string name, Transform parent, Sprite sprite, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            Undo.RegisterCreatedObjectUndo(go, "Rebuild Death Panel");
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            img.preserveAspect = false;
            return img;
        }

        private static TMP_Text NewText(string name, Transform parent, string text, TMP_FontAsset font, float size, Color color, float spacing)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            Undo.RegisterCreatedObjectUndo(go, "Rebuild Death Panel");
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.characterSpacing = spacing;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Button NewButton(string name, Transform parent, Sprite plate, Sprite labelFrame, string label,
                                        float x, float y, float w, float h)
        {
            Image plateImage = NewImage(name, parent, plate, Color.white);
            plateImage.type = Image.Type.Sliced;
            plateImage.raycastTarget = true;
            Place(plateImage.rectTransform, x, y, w, h);

            var button = Undo.AddComponent<Button>(plateImage.gameObject);
            button.targetGraphic = plateImage;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(0.86f, 0.86f, 0.86f, 1f);
            colors.highlightedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.68f, 0.68f, 0.68f, 1f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            // Small inset gold box around the label, sized to the text.
            Image frame = NewImage("Label Frame", plateImage.transform, labelFrame, new Color(Gold.r, Gold.g, Gold.b, 0.85f));
            frame.type = Image.Type.Sliced;
            var frameRect = frame.rectTransform;
            frameRect.anchorMin = frameRect.anchorMax = frameRect.pivot = new Vector2(0.5f, 0.5f);
            frameRect.anchoredPosition = new Vector2(0f, 1f);
            var layout = Undo.AddComponent<HorizontalLayoutGroup>(frame.gameObject);
            layout.padding = new RectOffset(12, 12, 3, 3);
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fitter = Undo.AddComponent<ContentSizeFitter>(frame.gameObject);
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            TMP_Text text = NewText("Label", frame.transform, label, bodyFont, 27f, LabelCream, 4f);
            text.fontStyle = FontStyles.Bold;
            return button;
        }

        private static void SetNavigation(Button left, Button right)
        {
            left.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = right };
            right.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = left };
        }

        private static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            r.pivot = new Vector2(0.5f, 0.5f);
        }

        /// <summary>Centre-anchored placement in 1920x1080 reference pixels (y up from screen centre).</summary>
        private static void Place(RectTransform r, float x, float y, float w, float h, bool stretchX = false)
        {
            r.pivot = new Vector2(0.5f, 0.5f);
            if (stretchX)
            {
                r.anchorMin = new Vector2(0f, 0.5f);
                r.anchorMax = new Vector2(1f, 0.5f);
                r.sizeDelta = new Vector2(0f, h);
            }
            else
            {
                r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
                r.sizeDelta = new Vector2(w, h);
            }
            r.anchoredPosition = new Vector2(x, y);
        }

        // ================================================================ fonts

        private static void ResolveFonts()
        {
            TMP_FontAsset[] all = AssetDatabase.FindAssets("t:TMP_FontAsset")
                .Select(g => AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(f => f != null)
                .ToArray();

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

        /// <summary>Material preset of the title font with a soft red underlay = glow behind the letters.</summary>
        private static Material TitleGlowMaterial(TMP_FontAsset font)
        {
            if (font == null || font.material == null) return null;
            PirateUiPaint.EnsureFolders();
            string path = Gen + $"DeathPanel_TitleGlow_{Sanitize(font.name)}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(font.material);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.CopyPropertiesFromMaterial(font.material);
            mat.EnableKeyword("UNDERLAY_ON");
            mat.SetColor("_UnderlayColor", new Color(0.85f, 0.02f, 0.05f, 0.55f));
            mat.SetFloat("_UnderlaySoftness", 1f);
            mat.SetFloat("_UnderlayDilate", 0.35f);
            mat.SetFloat("_UnderlayOffsetX", 0f);
            mat.SetFloat("_UnderlayOffsetY", 0f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        private static string Sanitize(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray());

        // ================================================================ artwork

        private struct Art
        {
            public Sprite skull, swords, darkPlate, redPlate, glow, vignette, band, rule, labelFrame;
        }

        private static Art PaintArt()
        {
            var art = new Art
            {
                skull = AssetDatabase.LoadAssetAtPath<Sprite>(SkullPath),
                swords = AssetDatabase.LoadAssetAtPath<Sprite>(SwordsPath),
                darkPlate = AssetDatabase.LoadAssetAtPath<Sprite>(DarkPlatePath),
                glow = AssetDatabase.LoadAssetAtPath<Sprite>(GlowPath),
            };

            // Red edges fading into the dark middle.
            art.vignette = PirateUiPaint.Paint(Gen + "DeathPanel_Vignette.png", 256, 256, (u, v) =>
            {
                float dx = (u - 0.5f) * 2f, dy = (v - 0.5f) * 2f;
                float r = Mathf.Sqrt(dx * dx * 0.85f + dy * dy * 1.1f);
                float a = PirateUiPaint.Smooth(0.42f, 1.32f, r);
                return new Color(BloodEdge.r, BloodEdge.g, BloodEdge.b, a * 0.92f);
            }, Vector4.zero, 2);

            // Near-black band behind the title: full strength across most of the width, fading out
            // only near the screen sides (so the title area reads darker than the backdrop).
            art.band = PirateUiPaint.Paint(Gen + "DeathPanel_Band.png", 512, 32, (u, v) =>
            {
                float fade = FadeAtSides(u, 0.01f, 0.14f);
                return new Color(BandInk.r, BandInk.g, BandInk.b, 0.92f * fade);
            }, Vector4.zero, 2);

            // Thin gold rule framing the band: even along its length, fading away near the sides.
            art.rule = PirateUiPaint.Paint(Gen + "DeathPanel_Rule.png", 512, 4, (u, v) =>
            {
                float fade = FadeAtSides(u, 0.02f, 0.18f);
                return new Color(GoldDim.r, GoldDim.g, GoldDim.b, 0.8f * fade);
            }, Vector4.zero, 2);

            // 1.5 px rounded outline for the label box (9-sliced).
            const int fw = 48, fh = 32;
            art.labelFrame = PirateUiPaint.Paint(Gen + "DeathPanel_LabelFrame.png", fw, fh, (u, v) =>
            {
                float px = u * fw, py = v * fh;
                float d = RoundedRectDistance(px - fw * 0.5f, py - fh * 0.5f, fw * 0.5f - 1.5f, fh * 0.5f - 1.5f, 3f);
                float a = 1f - PirateUiPaint.Smooth(0.5f, 1.3f, Mathf.Abs(d));
                return new Color(1f, 1f, 1f, a);
            }, new Vector4(8, 8, 8, 8), 4);

            art.redPlate = PaintRedPlate();
            return art;
        }

        /// <summary>
        /// 0 at both ends, 1 across the middle. Fades in between <paramref name="start"/> and
        /// <paramref name="end"/> (fractions of the width) on the left, mirrored on the right.
        /// The right side mirrors u instead of passing reversed edges: PirateUiPaint.Smooth only
        /// supports edge0 &lt; edge1 (reversed edges collapse to a 1-pixel step).
        /// </summary>
        private static float FadeAtSides(float u, float start, float end) =>
            PirateUiPaint.Smooth(start, end, u) * PirateUiPaint.Smooth(start, end, 1f - u);

        private static float RoundedRectDistance(float x, float y, float halfW, float halfH, float radius)
        {
            float qx = Mathf.Abs(x) - (halfW - radius);
            float qy = Mathf.Abs(y) - (halfH - radius);
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        /// <summary>The loot_plate hexagon with its dark fill turned crimson; the gold rim is kept.</summary>
        private static Sprite PaintRedPlate()
        {
            string sourcePath = DarkPlatePath;
            if (!File.Exists(sourcePath)) return AssetDatabase.LoadAssetAtPath<Sprite>(sourcePath);

            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            source.LoadImage(File.ReadAllBytes(sourcePath)); // reads the PNG directly; import settings untouched
            int w = source.width, h = source.height;

            Color top = PirateUiPaint.Hex("#9E1A21");
            Color bottom = PirateUiPaint.Hex("#4E080D");

            Sprite sprite = PirateUiPaint.Paint(Gen + "DeathPanel_PlateRed.png", w, h, (u, v) =>
            {
                Color c = source.GetPixelBilinear(u, v);
                if (c.a <= 0.001f) return c;
                bool gold = c.r > 0.3f && c.r - c.b > 0.12f;
                if (gold) return c;

                float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b));       // ~0.05–0.18 in the source fill
                Color red = Color.Lerp(bottom, top, Mathf.Clamp01(v * 1.1f));
                red *= Mathf.Lerp(0.8f, 1.25f, Mathf.InverseLerp(0.04f, 0.18f, lum));
                red.a = c.a;
                return red;
            }, new Vector4(64, 0, 64, 0), 2);

            Object.DestroyImmediate(source);
            return sprite;
        }
    }
}
#endif
