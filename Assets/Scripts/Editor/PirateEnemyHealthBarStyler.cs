#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using PirateGame.UI;

namespace PirateGame.UI.Editor
{
    /// <summary>
    /// Repaints the world-space enemy health bar in the same forged language as the rest of the HUD:
    /// a blackened steel mount, a recessed channel, a crimson vitals fill and a brass damage trail.
    ///
    /// The bar is deliberately thinner than the old one (18 -> 12 UI units), which is why it gets its
    /// own sprite set instead of the HUD's 64 px plates: the HUD plate's 10 px nine-slice caps would
    /// swallow a 12 px bar entirely. These sprites are drawn at the exact aspect the bar uses and are
    /// applied as Image.Type.Simple, so no slicing maths is involved.
    ///
    /// All four enemies in TestScene instance the same prefab, so the tool edits the prefab asset and
    /// every instance follows. Scene-only bars are restyled in place.
    /// </summary>
    public static class PirateEnemyHealthBarStyler
    {
        private const string Menu = "Tools/Pirate Game/Style Enemy Health Bars";
        private const string PrefabFolder = "Assets/Prefabs";

        public const string PlatePath = PirateUiPaint.GeneratedFolder + "/PirateEnemyBarPlate.png";
        public const string WellPath = PirateUiPaint.GeneratedFolder + "/PirateEnemyBarWell.png";
        public const string FillPath = PirateUiPaint.GeneratedFolder + "/PirateEnemyBarFill.png";

        // 180 : 12 = 15 : 1, so the plate is authored at 480 x 32 without distortion.
        public const float BarWidth = 180f;
        public const float BarHeight = 12f;

        private const int PlateW = 480, PlateH = 32;
        private const int WellW = 480, WellH = 20;
        private const int FillW = 256, FillH = 16;

        // ---- Forged steel -------------------------------------------------
        private static readonly Color Etch = PirateUiPaint.Hex("#04070A");
        private static readonly Color ForgeDeep = PirateUiPaint.Hex("#0B1015");
        private static readonly Color ForgeLit = PirateUiPaint.Hex("#3A4450");
        private static readonly Color ForgeGlint = PirateUiPaint.Hex("#C8D2DA");
        private static readonly Color WellDeep = PirateUiPaint.Hex("#05080A");
        private static readonly Color WellLit = PirateUiPaint.Hex("#232B33");

        // ---- Tints ---------------------------------------------------------
        private static readonly Color HealthTint = PirateUiPaint.Hex("#C0342A");
        private static readonly Color DamageTint = PirateUiPaint.Hex("#E8C377");

        /// <summary>The three generated sprites the bar is assembled from.</summary>
        internal sealed class BarArt
        {
            public Sprite plate, well, fill;

            public bool IsComplete()
            {
                return plate != null && well != null && fill != null;
            }
        }

        [MenuItem(Menu)]
        private static void StyleAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Enemy Health Bars", "Exit Play Mode first.", "OK");
                return;
            }

            BarArt art = EnsureArt();
            if (!art.IsComplete())
            {
                Debug.LogError("Enemy health bar art could not be painted. Check the generated folder.");
                return;
            }

            int prefabs = StylePrefabs(art);
            int instances = StyleSceneBars(art);

            AssetDatabase.SaveAssets();
            Scene scene = SceneManager.GetActiveScene();
            if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);

            Debug.Log("Enemy health bars restyled in the forged palette (" + BarWidth + " x " + BarHeight +
                      "). Prefabs updated: " + prefabs + ", scene-only bars updated: " + instances + ".");
        }

        // ------------------------------------------------------------------
        // Artwork
        // ------------------------------------------------------------------
        internal static BarArt EnsureArt()
        {
            PirateUiPaint.EnsureFolders();

            BarArt art = new BarArt();
            art.plate = PirateUiPaint.Paint(PlatePath, PlateW, PlateH, PlateShader, Vector4.zero, 3);
            art.well = PirateUiPaint.Paint(WellPath, WellW, WellH, WellShader, Vector4.zero, 3);
            art.fill = PirateUiPaint.Paint(FillPath, FillW, FillH, FillShader, Vector4.zero, 2);
            return art;
        }

        /// <summary>Blackened mount with a chamfered end and a single lit lip along the top edge.</summary>
        private static Color PlateShader(float u, float v)
        {
            float x = u * PlateW;
            float y = v * PlateH;

            const float cut = 6f;
            float ex = Mathf.Min(x, PlateW - x);
            float ey = Mathf.Min(y, PlateH - y);

            float edge;
            if (ex < cut && ey < cut) edge = (ex + ey - cut) * 0.70710678f;
            else edge = Mathf.Min(ex, ey);
            if (edge <= 0f) return new Color(0f, 0f, 0f, 0f);

            float q = v;

            float profile;
            if (q < 0.06f) profile = 0.02f;                                        // etched underside
            else if (q < 0.20f) profile = Mathf.Lerp(0.02f, 0.32f, PirateUiPaint.Smooth(0.06f, 0.20f, q));
            else if (q < 0.72f) profile = 0.24f;                                   // flat forged body
            else if (q < 0.90f) profile = Mathf.Lerp(0.24f, 0.62f, PirateUiPaint.Smooth(0.72f, 0.90f, q));
            else profile = Mathf.Lerp(0.62f, 0.95f, PirateUiPaint.Smooth(0.90f, 1f, q));

            // Faint brushed streaks so the body is not a flat slab of colour.
            profile += (PirateUiPaint.Hash(Mathf.Floor(x * 0.6f), 9f) - 0.5f) * 0.05f;

            Color c = Color.Lerp(ForgeDeep, ForgeLit, Mathf.Clamp01(profile));
            c = Color.Lerp(c, ForgeGlint, PirateUiPaint.Smooth(0.90f, 1f, q) * 0.70f);

            // Etched contour just inside the silhouette, including the chamfered ends.
            c = Color.Lerp(c, Etch, Mathf.Clamp01(1f - edge / 1.5f) * 0.92f);

            // A lit strip a few pixels inside each end reads as a forged, chamfered edge.
            c = Color.Lerp(c, ForgeGlint, Mathf.Exp(-Mathf.Pow((ex - 3f) / 0.9f, 2f)) * 0.28f);

            c.a = 1f;
            return c;
        }

        /// <summary>The recess the vitals run in: shadowed under the upper lip, lit along the floor.</summary>
        private static Color WellShader(float u, float v)
        {
            float x = u * WellW;
            float y = v * WellH;

            const float cut = 4f;
            float ex = Mathf.Min(x, WellW - x);
            float ey = Mathf.Min(y, WellH - y);

            float edge;
            if (ex < cut && ey < cut) edge = (ex + ey - cut) * 0.70710678f;
            else edge = Mathf.Min(ex, ey);
            if (edge <= 0f) return new Color(0f, 0f, 0f, 0f);

            float q = v;

            float profile;
            if (q > 0.86f) profile = 0.02f;                                        // shadow under the lip
            else if (q > 0.58f) profile = Mathf.Lerp(0.30f, 0.02f, PirateUiPaint.Smooth(0.58f, 0.86f, q));
            else if (q > 0.22f) profile = 0.30f;                                   // flat floor
            else profile = Mathf.Lerp(0.58f, 0.30f, PirateUiPaint.Smooth(0f, 0.22f, q));

            Color c = Color.Lerp(WellDeep, WellLit, Mathf.Clamp01(profile));
            c = Color.Lerp(c, Etch, Mathf.Clamp01(1f - edge / 1.2f) * 0.90f);

            c.a = 1f;
            return c;
        }

        /// <summary>
        /// Greyscale fluid for both the health fill and the brass damage trail; the runtime tint
        /// supplies the colour. Matches the HUD's BarFillShader profile so the bars read as a set.
        /// </summary>
        private static Color FillShader(float u, float v)
        {
            float q = v;

            float level;
            if (q > 0.78f) level = Mathf.Lerp(1.00f, 0.80f, (q - 0.78f) / 0.22f);
            else if (q > 0.58f) level = Mathf.Lerp(0.66f, 1.00f, (q - 0.58f) / 0.20f);
            else level = Mathf.Lerp(0.32f, 0.66f, q / 0.58f);

            level *= 0.96f + 0.04f * PirateUiPaint.Hash(Mathf.Floor(u * 56f), 11f);
            if (q < 0.07f) level *= 0.78f;

            level = Mathf.Clamp01(level);
            return new Color(level, level, level, 1f);
        }

        // ------------------------------------------------------------------
        // Prefabs
        // ------------------------------------------------------------------
        internal static int StylePrefabs(BarArt art)
        {
            if (!AssetDatabase.IsValidFolder(PrefabFolder)) return 0;

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabFolder });
            int updated = 0;

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path)) continue;

                GameObject contents = null;
                try
                {
                    contents = PrefabUtility.LoadPrefabContents(path);
                    if (contents == null) continue;

                    EnemyHealthBar bar = contents.GetComponentInChildren<EnemyHealthBar>(true);
                    if (bar == null) continue;

                    Apply(bar.gameObject, art);
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    updated++;
                }
                catch (System.Exception error)
                {
                    Debug.LogWarning("Could not restyle the enemy bar on " + path + ": " + error.Message);
                }
                finally
                {
                    if (contents != null) PrefabUtility.UnloadPrefabContents(contents);
                }
            }

            return updated;
        }

        // ------------------------------------------------------------------
        // Scene instances that do not come from a prefab
        // ------------------------------------------------------------------
        internal static int StyleSceneBars(BarArt art)
        {
            int updated = 0;

            foreach (EnemyHealthBar bar in Object.FindObjectsByType<EnemyHealthBar>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (bar == null) continue;
                if (PrefabUtility.IsPartOfPrefabInstance(bar.gameObject)) continue;

                Undo.RegisterFullObjectHierarchyUndo(bar.gameObject, "Style Enemy Health Bar");
                Apply(bar.gameObject, art);
                updated++;
            }

            return updated;
        }

        // ------------------------------------------------------------------
        // The bar itself
        // ------------------------------------------------------------------
        /// <summary>
        /// Rebuilds the canvas contents: plate, recessed well, brass trail then crimson fill, and
        /// re-points the EnemyHealthBar at the two new fills. Safe to run on a prefab or a scene object.
        /// </summary>
        internal static void Apply(GameObject canvasObject, BarArt art)
        {
            if (canvasObject == null || art == null) return;

            if (!art.IsComplete())
            {
                BarArt fresh = EnsureArt();
                art.plate = fresh.plate;
                art.well = fresh.well;
                art.fill = fresh.fill;
                if (!art.IsComplete()) return;
            }

            RectTransform canvasRect = canvasObject.GetComponent<RectTransform>();
            if (canvasRect != null)
            {
                canvasRect.sizeDelta = new Vector2(BarWidth, BarHeight);
                if (canvasRect.localScale == Vector3.one) canvasRect.localScale = Vector3.one * 0.01f;
            }

            // Rebuild from scratch so a previously styled bar does not accumulate layers.
            for (int i = canvasObject.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = canvasObject.transform.GetChild(i);
                if (Application.isPlaying) Object.Destroy(child.gameObject);
                else Object.DestroyImmediate(child.gameObject);
            }

            Image plate = Child(canvasObject.transform, "Plate", art.plate, Color.white);
            Stretch(plate.rectTransform, 0f, 0f);

            Image well = Child(canvasObject.transform, "Well", art.well, Color.white);
            Stretch(well.rectTransform, 2.2f, 4f);

            // The trail is created first so it renders BEHIND the real fill.
            Image trail = Child(canvasObject.transform, "DamageTrail", art.fill, DamageTint);
            Stretch(trail.rectTransform, 3f, 5.2f);
            ConfigureFilled(trail);

            Image fill = Child(canvasObject.transform, "Fill", art.fill, HealthTint);
            Stretch(fill.rectTransform, 3f, 5.2f);
            ConfigureFilled(fill);

            EnemyHealthBar healthBar = canvasObject.GetComponent<EnemyHealthBar>();
            if (healthBar == null) return;

            SerializedObject serialized = new SerializedObject(healthBar);
            serialized.Update();

            SetReference(serialized, "healthFill", fill);
            SetReference(serialized, "damageTrailFill", trail);

            SerializedProperty canvasProperty = serialized.FindProperty("worldCanvas");
            if (canvasProperty != null && canvasProperty.objectReferenceValue == null)
                canvasProperty.objectReferenceValue = canvasObject.GetComponent<Canvas>();

            serialized.ApplyModifiedPropertiesWithoutUndo();

            if (!Application.isPlaying)
                PrefabUtility.RecordPrefabInstancePropertyModifications(healthBar);
        }

        private static Image Child(Transform parent, string name, Sprite sprite, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);

            Image image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static void Stretch(RectTransform rect, float verticalInset, float horizontalInset)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(horizontalInset, verticalInset);
            rect.offsetMax = new Vector2(-horizontalInset, -verticalInset);
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
        }

        private static void ConfigureFilled(Image image)
        {
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = (int)Image.OriginHorizontal.Left;
            image.fillAmount = 1f;
        }

        private static void SetReference(SerializedObject serialized, string name, Object value)
        {
            SerializedProperty property = serialized.FindProperty(name);
            if (property == null)
            {
                Debug.LogWarning("EnemyHealthBar has no serialized field named '" + name + "'.");
                return;
            }

            property.objectReferenceValue = value;
        }
    }
}
#endif
