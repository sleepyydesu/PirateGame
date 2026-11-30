#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PirateGame.UI.Editor
{
    /// <summary>
    /// Paints the settings cog and hangs it in the bottom-right corner of the existing HUD canvas.
    ///
    /// This is an additive pass, deliberately: rebuilding the HUD would throw away every hand
    /// adjustment made in the scene since it was last generated. The button only owns its own child
    /// object, which is replaced on a re-run.
    /// </summary>
    public static class PirateHudSettingsButtonCreator
    {
        private const string Menu = "Tools/Pirate Game/Add HUD Settings Button";
        private const string HudName = "PirateHUD";
        private const string ButtonName = "SettingsButton";

        private const int GearRes = 96;
        private const float ButtonSize = 52f;
        private const float ButtonMargin = 30f;

        private const string GearPath = PirateUiPaint.GeneratedFolder + "/DF_Gear.png";

        private static readonly Color StoneLit = PirateUiPaint.Hex("#2A323C");
        private static readonly Color SteelMid = PirateUiPaint.Hex("#4A545F");
        private static readonly Color SteelLit = PirateUiPaint.Hex("#8E99A4");
        private static readonly Color Bone = PirateUiPaint.Hex("#DCD6C6");

        [MenuItem(Menu)]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("HUD Settings Button",
                    "Exit Play Mode before adding the button.", "OK");
                return;
            }

            EnsureButton();
        }

        /// <summary>Paints the cog if needed and puts the button in place. Idempotent.</summary>
        public static void EnsureButton()
        {
            Sprite gear = PaintGear();

            GameObject hud = GameObject.Find(HudName);
            if (hud == null)
            {
                Debug.LogWarning("No GameObject named '" + HudName + "' in the open scene, so the settings " +
                                 "button was not placed. The cog sprite was still painted.");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();

            Transform existing = hud.transform.Find(ButtonName);
            if (existing != null) Undo.DestroyObjectImmediate(existing.gameObject);

            GameObject go = new GameObject(ButtonName, typeof(RectTransform), typeof(Image), typeof(Button),
                typeof(PirateHudSettingsButton));

            RectTransform rect = go.GetComponent<RectTransform>();
            rect.SetParent(hud.transform, false);
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-ButtonMargin, ButtonMargin);
            rect.sizeDelta = new Vector2(ButtonSize, ButtonSize);

            Image image = go.GetComponent<Image>();
            image.sprite = gear;
            image.type = Image.Type.Simple;
            image.color = Color.white;
            image.raycastTarget = true;
            image.preserveAspect = true;

            Button button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.navigation = new Navigation { mode = Navigation.Mode.None };

            ColorBlock colors = ColorBlock.defaultColorBlock;
            colors.normalColor = new Color(0.78f, 0.78f, 0.76f, 0.88f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(0.60f, 0.58f, 0.55f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.4f, 0.4f, 0.4f, 0.4f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.10f;
            button.colors = colors;

            Undo.RegisterCreatedObjectUndo(go, "Add HUD Settings Button");
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = go;

            Debug.Log("HUD settings cog placed in the bottom-right corner of '" + HudName + "'. " +
                      "It opens the settings screen on click; F1 still works too.", go);
        }

        private static Sprite PaintGear()
        {
            PirateUiPaint.EnsureFolders();
            Sprite gear = PirateUiPaint.Paint(GearPath, GearRes, GearRes, GearShader, Vector4.zero, 4);
            AssetDatabase.SaveAssets();
            return gear;
        }

        private static Color Clear()
        {
            return new Color(0f, 0f, 0f, 0f);
        }

        /// <summary>
        /// An eight-toothed cog with an open axle. The silhouette is a cosine so the teeth carry no
        /// hard corners, which keeps it clean at the fifty-pixel size the HUD gives it.
        /// </summary>
        private static Color GearShader(float u, float v)
        {
            float x = (u - 0.5f) * 2f;
            float y = (v - 0.5f) * 2f;

            float radius = Mathf.Sqrt(x * x + y * y);
            float angle = Mathf.Atan2(y, x);

            float edge = 0.80f + 0.15f * Mathf.Cos(angle * 8f);
            float tooth = edge - radius;
            float axle = radius - 0.26f;

            if (tooth <= 0f || axle <= 0f) return Clear();

            Color c;
            if (tooth < 0.07f) c = Color.Lerp(SteelLit, Bone, 0.28f);
            else if (axle < 0.06f) c = Color.Lerp(SteelMid, SteelLit, 0.55f);
            else c = Color.Lerp(StoneLit, SteelMid, 0.80f);

            // Light falls from the upper left, matching every other fitting in the interface.
            float light = Mathf.Clamp01(0.5f + (y - x) * 0.5f);
            c = Color.Lerp(c, Bone, light * 0.14f);

            c.a = 1f;
            return c;
        }
    }
}
#endif
