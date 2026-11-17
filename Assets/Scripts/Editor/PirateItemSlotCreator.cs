#if UNITY_EDITOR
using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PirateGame.UI;

namespace PirateGame.UI.Editor
{
    /// <summary>
    /// Installs the bottom-left item rack on the existing Pirate HUD and paints its art.
    ///
    /// The frames are not flat shapes: each sprite is supersampled from a small shader that
    /// shades a rounded metal band, a recessed cup, or a faceted gem with a fixed light, then
    /// etches the silhouette in near-black. Icons are painted with a signed-distance outline
    /// and an inner bevel so they read against the dark cup. Art is regenerated on every run
    /// so the look can be iterated without deleting files.
    /// </summary>
    public static class PirateItemSlotCreator
    {
        private const string Menu = "Tools/Pirate Game/Add Pirate Item Slots";
        private const string GeneratedFolder = "Assets/PirateGameUI/Generated";

        private const string SwordPath = "Assets/PirateGameUI/Generated/PirateHudSwordGlyph.png";
        private const string FlaskPath = "Assets/PirateGameUI/Generated/PirateHudFlaskGlyph.png";
        private const string RingPath = "Assets/PirateGameUI/Generated/PirateHudSlotRing.png";
        private const string WellPath = "Assets/PirateGameUI/Generated/PirateHudSlotWell.png";
        private const string ShadowPath = "Assets/PirateGameUI/Generated/PirateHudSlotShadow.png";
        private const string GemPath = "Assets/PirateGameUI/Generated/PirateHudSipGem.png";
        private const string SelectionPath = "Assets/PirateGameUI/Generated/PirateHudSlotSelection.png";
        private const string NoticePlatePath = "Assets/PirateGameUI/Generated/PirateHudBarbPlateRed.png";

        private const int IconRes = 192;
        private const int FrameRes = 256;
        private const int GemRes = 128;
        private const int GlowRes = 128;
        private const int SelectionRes = 256;
        private const int PlateW = 192;
        private const int PlateH = 48;

        private static readonly Vector4 PlateBorder = new Vector4(40f, 10f, 40f, 10f);

        // ---- art palette (sampled from the reference set) ------------------------------
        private static readonly Color Clear = new Color(0f, 0f, 0f, 0f);
        private static readonly Color Etch = Hex("#04070A");
        private static readonly Color OutlineInk = Hex("#050809");
        private static readonly Color BevelLit = Hex("#DCE6EC");

        private static readonly Color SteelDeep = Hex("#12171C");
        private static readonly Color SteelMid = Hex("#4E5862");
        private static readonly Color SteelLit = Hex("#96A1AA");
        private static readonly Color SteelGlint = Hex("#EAF0F4");
        private static readonly Color BloodGlow = Hex("#8E2A22");

        private static readonly Color WellFloor = Hex("#0B1116");
        private static readonly Color WellWall = Hex("#04070A");
        private static readonly Color BloodPool = Hex("#5E1714");

        private static readonly Color BrassDeep = Hex("#4A3312");
        private static readonly Color BrassLit = Hex("#E8C377");
        private static readonly Color GemLit = Hex("#9E2A22");
        private static readonly Color GemDeep = Hex("#360A0B");
        private static readonly Color GemSpark = Hex("#FFC9B8");

        private static readonly Color PlateDeep = Hex("#0B1015");
        private static readonly Color PlateLit = Hex("#3A4450");
        private static readonly Color PlateGlint = Hex("#C8D2DA");
        private static readonly Color NoticeAccent = Hex("#B03A2E");

        private static readonly Color BladeFuller = Hex("#454E56");
        private static readonly Color BladeEdge = Hex("#C3CCD3");
        private static readonly Color BladeGlint = Hex("#F4F8FA");
        private static readonly Color GoldDeep = Hex("#6E4A16");
        private static readonly Color GoldLit = Hex("#E8C377");
        private static readonly Color PommelBright = Hex("#C4352A");
        private static readonly Color PommelDark = Hex("#4A0F0D");
        private static readonly Color PommelSpark = Hex("#FFB9A6");
        private static readonly Color LeatherDeep = Hex("#241A17");
        private static readonly Color LeatherLit = Hex("#55423A");

        private static readonly Color CorkDeep = Hex("#6B5330");
        private static readonly Color CorkLit = Hex("#C8A874");
        private static readonly Color GlassDeep = Hex("#152430");
        private static readonly Color GlassLit = Hex("#5E8593");
        private static readonly Color GlassSpark = Hex("#CFE9F2");
        private static readonly Color PotionBright = Hex("#C63A28");
        private static readonly Color PotionDeep = Hex("#5E1310");
        private static readonly Color PotionSurface = Hex("#F08A6E");

        // Directional light shared by every frame shader: upper-left, slightly toward the viewer.
        private const float LightX = -0.620f;
        private const float LightY = 0.720f;
        private const float LightZ = 0.320f;

        // Outline and bevel widths, in normalised icon units.
        private const float OutlineReach = 0.030f;
        private const float ContourWidth = 0.008f;
        private const float BevelWidth = 0.031f;

        [MenuItem(Menu)]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Pirate Item Slots", "Exit Play Mode first.", "OK");
                return;
            }

            GameObject hud = FindHud();
            if (hud == null)
            {
                EditorUtility.DisplayDialog(
                    "Pirate Item Slots",
                    "No PirateHUD canvas in this scene. Run Tools > Pirate Game > Create Pirate HUD first.",
                    "OK");
                return;
            }

            EditorUtility.DisplayProgressBar("Pirate Item Slots", "Painting the forge frames...", 0.15f);

            Sprite sword = Paint(SwordPath, IconRes, IconRes, SwordShader, Vector4.zero, 2);
            Sprite flask = Paint(FlaskPath, IconRes, IconRes, FlaskShader, Vector4.zero, 2);
            Sprite ring = Paint(RingPath, FrameRes, FrameRes, RingShader, Vector4.zero, 3);
            Sprite well = Paint(WellPath, FrameRes, FrameRes, WellShader, Vector4.zero, 3);
            Sprite shadow = Paint(ShadowPath, GlowRes, GlowRes, ShadowShader, Vector4.zero, 2);
            Sprite gem = Paint(GemPath, GemRes, GemRes, GemShader, Vector4.zero, 3);
            Sprite selection = Paint(SelectionPath, SelectionRes, SelectionRes, SelectionShader, Vector4.zero, 2);
            Sprite notice = Paint(NoticePlatePath, PlateW, PlateH,
                delegate (float u, float v) { return PlateShader(u, v, NoticeAccent, 0.95f); },
                PlateBorder, 3);

            EditorUtility.ClearProgressBar();

            if (sword == null || flask == null || ring == null || well == null ||
                shadow == null || gem == null || selection == null || notice == null)
            {
                EditorUtility.DisplayDialog("Pirate Item Slots", "Could not paint the sprites. Check the console.", "OK");
                return;
            }

            PirateItemSlotsUI slots = hud.GetComponent<PirateItemSlotsUI>();
            if (slots == null) slots = Undo.AddComponent<PirateItemSlotsUI>(hud);

            // The rack is built at runtime, so drop any leftover copy before saving.
            Transform stale = hud.transform.Find("ItemSlots");
            if (stale != null) Undo.DestroyObjectImmediate(stale.gameObject);
            Transform staleNotice = hud.transform.Find("ItemNotice");
            if (staleNotice != null) Undo.DestroyObjectImmediate(staleNotice.gameObject);

            SerializedObject serialized = new SerializedObject(slots);
            Assign(serialized, "swordIcon", sword);
            Assign(serialized, "flaskIcon", flask);
            Assign(serialized, "slotRingSprite", ring);
            Assign(serialized, "slotWellSprite", well);
            Assign(serialized, "slotShadowSprite", shadow);
            Assign(serialized, "sipGemSprite", gem);
            Assign(serialized, "selectionGlowSprite", selection);
            Assign(serialized, "noticePlateSprite", notice);
            Assign(serialized, "whiteSprite", AssetDatabase.LoadAssetAtPath<Sprite>("Assets/PirateGameUI/Generated/PirateHudWhite.png"));
            Assign(serialized, "font", TMP_Settings.defaultFontAsset);
            serialized.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(hud.scene);
            Selection.activeGameObject = hud;
            Debug.Log("Pirate item slots installed on " + hud.name +
                      ". Forged frames and painted icons appear at the bottom-left of the HUD in Play Mode.", hud);
        }

        private static GameObject FindHud()
        {
            Scene scene = SceneManager.GetActiveScene();
            foreach (Canvas canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include))
            {
                if (canvas.name == "PirateHUD" && canvas.gameObject.scene == scene)
                    return canvas.gameObject;
            }

            return null;
        }

        private static void Assign(SerializedObject serialized, string field, UnityEngine.Object value)
        {
            SerializedProperty property = serialized.FindProperty(field);
            if (property == null)
            {
                Debug.LogError("PirateItemSlotsUI has no serialized field named '" + field + "'.");
                return;
            }

            property.objectReferenceValue = value;
        }

        // ------------------------------------------------------------------
        // Rasteriser
        // ------------------------------------------------------------------

        /// <summary>Supersampled colour with alpha, in normalised texture space.</summary>
        private delegate Color PixelShader(float u, float v);

        private static Sprite Paint(string path, int width, int height, PixelShader shader, Vector4 border, int samples)
        {
            EnsureFolders();

            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[width * height];
            int total = samples * samples;
            float step = 1f / (samples + 1);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float ar = 0f, ag = 0f, ab = 0f, aa = 0f;
                    for (int sy = 1; sy <= samples; sy++)
                    {
                        float v = (y + sy * step) / height;
                        for (int sx = 1; sx <= samples; sx++)
                        {
                            float u = (x + sx * step) / width;
                            Color c = shader(u, v);
                            // Premultiplied accumulation keeps the edge colour from bleeding black.
                            ar += c.r * c.a;
                            ag += c.g * c.a;
                            ab += c.b * c.a;
                            aa += c.a;
                        }
                    }

                    pixels[y * width + x] = aa > 1e-5f
                        ? new Color(ar / aa, ag / aa, ab / aa, aa / total)
                        : Clear;
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path);

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return null;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = border;
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = NextPow2(Mathf.Max(width, height));
            importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/PirateGameUI"))
                AssetDatabase.CreateFolder("Assets", "PirateGameUI");
            if (!AssetDatabase.IsValidFolder(GeneratedFolder))
                AssetDatabase.CreateFolder("Assets/PirateGameUI", "Generated");
        }

        private static int NextPow2(int value)
        {
            int power = 32;
            while (power < value) power <<= 1;
            return power;
        }

        private static Color Hex(string html)
        {
            ColorUtility.TryParseHtmlString(html, out Color color);
            return color;
        }

        // ------------------------------------------------------------------
        // Forge frame: barbed steel ring
        // ------------------------------------------------------------------

        /// <summary>
        /// A forged band with four long blade-fins on the diagonals and four short ones on the
        /// axes. The band is deliberately NOT shaded as a torus: a rounded cross-section turns
        /// it into a chrome tube. Instead it keeps one flat face, a narrow chamfer on each edge
        /// and a hard etched rim, which is what reads as hammered plate at small sizes.
        /// </summary>
        private static Color RingShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
            if (r > 1.06f) return Clear;

            float angle = Mathf.Atan2(dy, dx);

            // Blade-fins use a TRIANGULAR radial falloff: a cosine lobe has a rounded peak and
            // reads as a cog tooth, while a linear taper reads as a forged spike.
            float toDiagonal = Mathf.Repeat(angle, 1.570796f) - 0.785398f;
            float toAxis = Mathf.Repeat(angle + 0.785398f, 1.570796f) - 0.785398f;
            float major = Mathf.Clamp01(1f - Mathf.Abs(toDiagonal) / 0.160f);
            float minor = Mathf.Clamp01(1f - Mathf.Abs(toAxis) / 0.165f);

            float outer = 0.880f + 0.120f * major + 0.075f * minor;
            const float inner = 0.680f;

            if (r <= inner || r >= outer) return Clear;

            float t = Mathf.Clamp01((r - inner) / Mathf.Max(1e-4f, outer - inner));

            float lit = Mathf.Clamp01(0.5f + 0.5f * Mathf.Cos(angle - 2.356194f));

            // Machined cross-section: etched rim, inner chamfer, flat face, engraved groove,
            // bright outer bevel, etched rim. The crisp steps are what read as forged plate.
            float tone;
            if (t < 0.10f) tone = 0.02f;
            else if (t < 0.30f) tone = Mathf.Lerp(0.06f, 0.42f, Mathf.InverseLerp(0.10f, 0.30f, t));
            else if (t < 0.62f) tone = 0.42f + 0.26f * lit;
            else if (t < 0.74f) tone = 0.07f;
            else if (t < 0.90f) tone = 0.56f + 0.44f * lit;
            else tone = 0.02f;

            Color metal = Color.Lerp(SteelDeep, SteelLit, tone);
            metal = Color.Lerp(metal, SteelGlint, Mathf.Clamp01((tone - 0.74f) / 0.26f) * 0.80f);

            // Crimson bounce climbing out of the recess, strongest on the lower half.
            float innerChamfer = Mathf.Clamp01((0.30f - t) / 0.30f);
            float lower = Mathf.Clamp01(0.5f - 0.5f * Mathf.Sin(angle));
            metal = Color.Lerp(metal, BloodGlow, innerChamfer * lower * 0.85f);

            float ripple = 0.5f + 0.5f * Mathf.Sin(angle * 18f + t * 5f);
            metal *= 0.94f + 0.06f * ripple;

            metal.a = 1f;
            return metal;
        }

        // ------------------------------------------------------------------
        // Forge frame: recessed cup
        // ------------------------------------------------------------------

        /// <summary>
        /// The dark cup the icon sits in. It is a shallow depression: the lower wall catches
        /// sky light, the upper wall is in shadow, and crimson light pools along the bottom
        /// where it meets the ring.
        /// </summary>
        private static Color WellShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
            const float edge = 0.770f;
            if (r >= edge) return Clear;

            float t = r / edge;
            Color c = Color.Lerp(WellFloor, WellWall, Mathf.SmoothStep(0f, 1f, t * t));

            float up = Mathf.Clamp01(dy * 2f + 0.5f);
            c *= Mathf.Lerp(1.25f, 0.55f, up);

            float pool = Mathf.Clamp01(1f - up) * Mathf.SmoothStep(0f, 1f, t);
            c += BloodPool * (pool * pool * 0.62f);

            if (t > 0.88f) c = Color.Lerp(c, Etch, Mathf.Clamp01((t - 0.88f) / 0.12f) * 0.90f);

            c.a = 1f;
            return c;
        }

        // ------------------------------------------------------------------
        // Forge frame: ground shadow
        // ------------------------------------------------------------------

        private static Color ShadowShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = (v - 0.5f) * 1.15f;
            float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
            float a = Mathf.Clamp01(1f - r);
            a *= a;
            return new Color(0.015f, 0.020f, 0.030f, a * 0.62f);
        }

        // ------------------------------------------------------------------
        // Selection halo
        // ------------------------------------------------------------------

        /// <summary>
        /// The ring of light a slot throws while its item is in use. It is drawn at 1.75x the
        /// frame, so the frame's own edge lands at r = 0.571 of this texture. The halo therefore
        /// peaks at 0.600 and the fang-tips at 0.680: a band of light hugging the forged edge
        /// rather than a broad orb washing over it. Authored white; the runtime tints it.
        /// </summary>
        private static Color SelectionShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;

            float halo = Mathf.Exp(-Mathf.Pow((r - 0.600f) / 0.062f, 2f));
            float bloom = Mathf.Exp(-Mathf.Pow((r - 0.560f) / 0.260f, 2f)) * 0.10f;
            float a = halo * 0.95f + bloom;

            float angle = Mathf.Atan2(dy, dx);
            float toDiagonal = Mathf.Repeat(angle, 1.570796f) - 0.785398f;
            float fang = Mathf.Clamp01(1f - Mathf.Abs(toDiagonal) / 0.100f);
            a += fang * Mathf.Exp(-Mathf.Pow((r - 0.680f) / 0.048f, 2f)) * 0.85f;

            // Fade out at the texture edge so the halo never shows a hard circular cut.
            a *= Mathf.Clamp01((1.02f - r) / 0.14f);

            a = Mathf.Clamp01(a);
            return new Color(1f, 1f, 1f, a);
        }

        // ------------------------------------------------------------------
        // Sip gem badge
        // ------------------------------------------------------------------

        /// <summary>
        /// A chamfered brass bezel around a faceted crimson stone. The gem is deliberately
        /// dark so the near-white sip count reads on top of it.
        /// </summary>
        private static Color GemShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;

            const float outerHalf = 0.470f;
            const float innerHalf = 0.378f;
            const float outerCut = 0.158f;
            const float innerCut = 0.132f;

            float outerBox = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) - outerHalf;
            float outerDia = (Mathf.Abs(dx) + Mathf.Abs(dy) - (2f * outerHalf - outerCut)) * 0.7071068f;
            float sdfOuter = Mathf.Max(outerBox, outerDia);
            if (sdfOuter > 0f) return Clear;

            float innerBox = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) - innerHalf;
            float innerDia = (Mathf.Abs(dx) + Mathf.Abs(dy) - (2f * innerHalf - innerCut)) * 0.7071068f;
            float sdfInner = Mathf.Max(innerBox, innerDia);

            if (sdfInner > 0f)
            {
                // Brass bezel. b runs 0 at the stone to 1 at the outer silhouette.
                float b = Mathf.Clamp01(sdfInner / Mathf.Max(1e-4f, sdfInner - sdfOuter));
                float vert = Mathf.Clamp01((dy + outerHalf) / (2f * outerHalf));
                float shade = Mathf.Clamp01(0.20f + 0.55f * b + 0.48f * vert);
                Color bezel = Color.Lerp(BrassDeep, BrassLit, shade);
                if (b < 0.13f) bezel = Color.Lerp(Etch, bezel, b / 0.13f);
                if (b > 0.86f) bezel = Color.Lerp(bezel, Etch, (b - 0.86f) / 0.14f);
                bezel.a = 1f;
                return bezel;
            }

            float rr = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy) / (innerHalf * 0.98f));
            float ang = Mathf.Atan2(dy, dx);
            int facet = Mathf.Clamp(Mathf.FloorToInt((ang + Mathf.PI) / 0.785398f), 0, 7);

            Color gem = Color.Lerp(GemLit, GemDeep, Mathf.SmoothStep(0f, 1f, rr));
            gem *= (facet % 2 == 0) ? 1.10f : 0.82f;

            float sparkDist = Vector2.Distance(new Vector2(u, v), new Vector2(0.372f, 0.632f));
            gem = Color.Lerp(gem, GemSpark, Mathf.Clamp01(1f - sparkDist / 0.115f) * 0.85f);

            gem = Color.Lerp(gem, Etch, rr * 0.35f);
            gem.a = 1f;
            return gem;
        }

        // ------------------------------------------------------------------
        // Nine-sliced banners
        // ------------------------------------------------------------------

        /// <summary>
        /// Elongated hexagon banner with a pointed chevron at each end.
        ///
        /// The vertical profile is FLAT between the two nine-slice caps on purpose: a sliced
        /// image stretches the middle band, so any vertical gradient there would be averaged
        /// away and leave a seam. All bevel and glow therefore live inside the caps.
        /// </summary>
        private static Color PlateShader(float u, float v, Color accent, float accentStrength)
        {
            float x = u * PlateW;
            float y = v * PlateH;

            const float tipLeft = 2f;
            const float tipRight = PlateW - 2f;
            const float shoulderLeft = 28f;
            const float shoulderRight = PlateW - 28f;
            float mid = PlateH * 0.5f;
            float full = mid - 1f;

            float half;
            if (x < shoulderLeft)
                half = full * Mathf.Clamp01((x - tipLeft) / (shoulderLeft - tipLeft));
            else if (x > shoulderRight)
                half = full * Mathf.Clamp01((tipRight - x) / (tipRight - shoulderRight));
            else
                half = full;

            float inside = half - Mathf.Abs(y - mid);
            if (inside <= 0f) return Clear;

            float q = Mathf.Clamp01((y - 1f) / (PlateH - 2f));

            // Cap boundaries: 10 px of 48 on the bottom, 10 px of 48 on the top.
            const float lo = 0.196f;
            const float hi = 0.804f;

            float profile;
            if (q < lo) profile = Mathf.Lerp(0.08f, 0.55f, q / lo);
            else if (q > hi) profile = Mathf.Lerp(0.55f, 1.00f, (q - hi) / (1f - hi));
            else profile = 0.55f;

            Color c = Color.Lerp(PlateDeep, PlateLit, profile);
            float accentRamp = Mathf.Pow(Mathf.Clamp01((lo - q) / lo), 0.55f);
            c = Color.Lerp(c, accent, accentRamp * accentStrength);
            float lip = Mathf.Clamp01((q - hi) / (1f - hi));
            c = Color.Lerp(c, PlateGlint, lip * 0.90f);

            if (inside < 1.5f) c = Color.Lerp(Etch, c, inside / 1.5f);

            c.a = 1f;
            return c;
        }

        // ------------------------------------------------------------------
        // Icons: shared silhouette treatment
        // ------------------------------------------------------------------

        private delegate bool InsideTest(float u, float v);

        /// <summary>
        /// Approximate signed distance to a silhouette in normalised units, negative inside.
        /// Only the first few rings are searched, which is all the bevel and outline need.
        /// </summary>
        private static float SignedDistance(InsideTest test, float u, float v, float search, int dirs, int rings)
        {
            bool inside = test(u, v);
            float best = search;

            for (int ring = 1; ring <= rings; ring++)
            {
                float radius = search * ring / rings;
                for (int i = 0; i < dirs; i++)
                {
                    float angle = Mathf.PI * 2f * i / dirs;
                    if (test(u + Mathf.Cos(angle) * radius, v + Mathf.Sin(angle) * radius) != inside)
                    {
                        if (radius < best) best = radius;
                        break;
                    }
                }
            }

            return inside ? -best : best;
        }

        /// <summary>
        /// Paints a silhouette: near-black contour, a bright inner bevel, then the body colour.
        /// This is what makes the icons read against the dark cup instead of dissolving into it.
        /// </summary>
        private static Color Glyph(InsideTest test, Func<float, float, Color> body, float u, float v)
        {
            float d = SignedDistance(test, u, v, 0.045f, 12, 8);

            if (d > OutlineReach) return Clear;

            if (d >= 0f)
            {
                float a = Mathf.Clamp01((OutlineReach - d) / (OutlineReach * 0.45f));
                return new Color(OutlineInk.r, OutlineInk.g, OutlineInk.b, a);
            }

            Color c = body(u, v);

            float bevel = Mathf.Clamp01(1f - (-d) / BevelWidth);
            c = Color.Lerp(c, BevelLit, bevel * bevel * 0.60f);

            float contour = Mathf.Clamp01(1f - (-d) / ContourWidth);
            c = Color.Lerp(c, OutlineInk, contour * 0.92f);

            c.a = 1f;
            return c;
        }

        /// <summary>Distance to a capsule whose radius tapers from r0 to r1 along its length.</summary>
        private static float TaperedCapsuleDistance(float u, float v, float ax, float ay, float bx, float by, float r0, float r1)
        {
            float pax = u - ax, pay = v - ay;
            float bax = bx - ax, bay = by - ay;
            float lengthSquared = bax * bax + bay * bay;
            float h = lengthSquared > 0f ? Mathf.Clamp01((pax * bax + pay * bay) / lengthSquared) : 0f;
            float dx = pax - bax * h, dy = pay - bay * h;
            return Mathf.Sqrt(dx * dx + dy * dy) - Mathf.Lerp(r0, r1, h);
        }

        /// <summary>Distance to a capsule, negative inside. Shared by the hilt and the flask.</summary>
        private static float CapsuleDistance(float u, float v, float ax, float ay, float bx, float by, float radius)
        {
            float pax = u - ax, pay = v - ay;
            float bax = bx - ax, bay = by - ay;
            float lengthSquared = bax * bax + bay * bay;
            float h = lengthSquared > 0f ? Mathf.Clamp01((pax * bax + pay * bay) / lengthSquared) : 0f;
            float dx = pax - bax * h, dy = pay - bay * h;
            return Mathf.Sqrt(dx * dx + dy * dy) - radius;
        }

        // ------------------------------------------------------------------
        // Sword
        // ------------------------------------------------------------------

        /// <summary>Half-width of the blade at a given height; tapers only over the last eighth.</summary>
        private static float SwordBladeHalf(float v)
        {
            return v <= 0.845f
                ? 0.082f
                : Mathf.Max(0.002f, 0.082f * (0.931f - v) / (0.931f - 0.845f));
        }

        private static bool SwordBladeInside(float u, float v)
        {
            if (v < 0.404f || v > 0.931f) return false;
            return Mathf.Abs(u - 0.5f) <= SwordBladeHalf(v);
        }

        // A crossguard, not a bar: the arms taper to points and droop away from the blade,
        // with a raised block where they meet. A constant-radius capsule reads as a banana.
        private static bool SwordGuardInside(float u, float v)
        {
            if (TaperedCapsuleDistance(u, v, 0.500f, 0.392f, 0.268f, 0.366f, 0.042f, 0.019f) <= 0f) return true;
            if (TaperedCapsuleDistance(u, v, 0.500f, 0.392f, 0.732f, 0.366f, 0.042f, 0.019f) <= 0f) return true;
            return CapsuleDistance(u, v, 0.500f, 0.372f, 0.500f, 0.416f, 0.048f) <= 0f;
        }

        private static bool SwordGripInside(float u, float v)
        {
            return CapsuleDistance(u, v, 0.500f, 0.386f, 0.500f, 0.193f, 0.041f) <= 0f;
        }

        private static bool SwordPommelInside(float u, float v)
        {
            float dx = u - 0.5f, dy = v - 0.131f;
            return Mathf.Sqrt(dx * dx + dy * dy) <= 0.062f;
        }

        private static bool SwordInside(float u, float v)
        {
            return SwordBladeInside(u, v) || SwordGuardInside(u, v)
                || SwordGripInside(u, v) || SwordPommelInside(u, v);
        }

        private static Color SwordShader(float u, float v)
        {
            return Glyph(SwordInside, SwordBodyColor, u, v);
        }

        private static Color SwordBodyColor(float u, float v)
        {
            if (SwordBladeInside(u, v))
            {
                float half = SwordBladeHalf(v);
                float du = Mathf.Clamp01(Mathf.Abs(u - 0.5f) / half);

                // Bright along both edges, dark fuller down the middle.
                Color blade = Color.Lerp(BladeFuller, BladeEdge, 0.22f + 0.78f * Mathf.Pow(du, 0.75f));
                float leftLit = Mathf.Clamp01((0.5f - u) * 4f);
                return Color.Lerp(blade, BladeGlint, leftLit * Mathf.Pow(du, 3f) * 0.75f);
            }

            if (SwordGuardInside(u, v))
            {
                // Top face of each quillon catches the key light, underside drops to deep brass.
                Color gold = Color.Lerp(GoldDeep, GoldLit, Mathf.Pow(Mathf.Clamp01((v - 0.348f) / 0.078f), 0.80f));
                float leftLit = Mathf.Clamp01((0.52f - u) * 3.2f);
                return Color.Lerp(gold, GoldLit, leftLit * 0.35f);
            }

            if (SwordPommelInside(u, v))
            {
                float dx = u - 0.5f, dy = v - 0.131f;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / 0.062f;
                Color pommel = Color.Lerp(PommelBright, PommelDark, Mathf.Clamp01(d));
                float sparkDist = Vector2.Distance(new Vector2(u, v), new Vector2(0.478f, 0.155f));
                return Color.Lerp(pommel, PommelSpark, Mathf.Clamp01(1f - sparkDist / 0.030f) * 0.90f);
            }

            // Leather grip with wrap bands.
            float band = 0.5f + 0.5f * Mathf.Sin((v - 0.193f) * 190f);
            return Color.Lerp(LeatherDeep, LeatherLit, band * 0.70f);
        }

        // ------------------------------------------------------------------
        // Flask
        // ------------------------------------------------------------------

        private static bool FlaskBodyInside(float u, float v)
        {
            // A tall ellipse, not a circle: a round body with a stopper on top reads as a bomb.
            float dx = (u - 0.5f) / 0.215f;
            float dy = (v - 0.360f) / 0.258f;
            return dx * dx + dy * dy <= 1f;
        }

        private static bool FlaskNeckInside(float u, float v)
        {
            return CapsuleDistance(u, v, 0.500f, 0.440f, 0.500f, 0.688f, 0.055f) <= 0f;
        }

        private static bool FlaskCollarInside(float u, float v)
        {
            return CapsuleDistance(u, v, 0.396f, 0.690f, 0.604f, 0.690f, 0.036f) <= 0f;
        }

        private static bool FlaskCorkInside(float u, float v)
        {
            return CapsuleDistance(u, v, 0.500f, 0.742f, 0.500f, 0.818f, 0.064f) <= 0f;
        }

        private static bool FlaskInside(float u, float v)
        {
            return FlaskBodyInside(u, v) || FlaskNeckInside(u, v)
                || FlaskCollarInside(u, v) || FlaskCorkInside(u, v);
        }

        private static Color FlaskShader(float u, float v)
        {
            return Glyph(FlaskInside, FlaskBodyColor, u, v);
        }

        private static Color FlaskBodyColor(float u, float v)
        {
            if (FlaskCorkInside(u, v) && !FlaskBodyInside(u, v))
                return Color.Lerp(CorkDeep, CorkLit, Mathf.Clamp01((v - 0.730f) / 0.110f));

            if (FlaskCollarInside(u, v) && !FlaskBodyInside(u, v))
                return Color.Lerp(GoldDeep, GoldLit, Mathf.Clamp01((v - 0.654f) / 0.072f));

            if (FlaskBodyInside(u, v))
            {
                float du = (u - 0.5f) / 0.215f;
                float dv = (v - 0.360f) / 0.258f;

                // The meniscus bows up in the middle; a dead-flat line reads as a plastic capsule.
                float surface = 0.330f + 0.026f * Mathf.Clamp01(1f - du * du);
                if (v < surface)
                {
                    Color potion = Color.Lerp(PotionBright, PotionDeep, Mathf.Clamp01((surface - v) / 0.228f));
                    if (v > surface - 0.022f)
                        potion = Color.Lerp(potion, PotionSurface, Mathf.Clamp01((v - (surface - 0.022f)) / 0.022f) * 0.90f);
                    return Color.Lerp(potion, PotionSurface, Mathf.Clamp01((0.5f - u) * 2.6f) * 0.35f);
                }

                // Empty upper glass. It only reads as glass when the wall catches light near
                // the silhouette, so the rim brightens as it curves away from the viewer.
                float rim = Mathf.Clamp01(Mathf.Sqrt(du * du + dv * dv));
                Color glass = Color.Lerp(GlassDeep, GlassLit, Mathf.Clamp01((0.5f - u) * 1.9f + 0.52f));
                glass = Color.Lerp(glass, GlassSpark, Mathf.Pow(rim, 4f) * 0.34f);
                float sparkDist = Vector2.Distance(new Vector2(u, v), new Vector2(0.412f, 0.452f));
                return Color.Lerp(glass, GlassSpark, Mathf.Clamp01(1f - sparkDist / 0.075f) * 0.85f);
            }

            return Color.Lerp(GlassDeep, GlassLit, Mathf.Clamp01((0.5f - u) * 2.4f + 0.55f));
        }
    }
}
#endif
