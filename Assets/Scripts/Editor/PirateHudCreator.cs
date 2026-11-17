#if UNITY_EDITOR
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using PirateGame.Combat;
using PirateGame.Enemies;

namespace PirateGame.UI.Editor
{
    /// <summary>
    /// Creates a scene-local, screen-space pirate HUD in the same forged dark-fantasy language as
    /// the item rack: blackened steel plates, steel rims, crimson vitals, brass accents, bone text.
    /// Top-left : circular XP medallion (ring fill + gain trail + skull + level badge) with tightly
    ///            stacked, forged Health and Doubloons bars.
    /// Top-right: forged compass frame around the live treasure map.
    /// Top-centre: boss health bar that fades in when the boss engages.
    /// </summary>
    public static class PirateHudCreator
    {
        private const string Menu = "Tools/Pirate Game/Create Pirate HUD";

        private const string WhiteSpritePath = "Assets/PirateGameUI/Generated/PirateHudWhite.png";
        private const string CircleSpritePath = "Assets/PirateGameUI/Generated/PirateHudCircle.png";
        private const string PlateSpritePath = "Assets/PirateGameUI/Generated/PirateHudForgePlate.png";
        private const string WellSpritePath = "Assets/PirateGameUI/Generated/PirateHudBarWell.png";
        private const string FillSpritePath = "Assets/PirateGameUI/Generated/PirateHudBarFill.png";
        private const string MedallionSpritePath = "Assets/PirateGameUI/Generated/PirateHudMedallion.png";
        private const string ThreadSpritePath = "Assets/PirateGameUI/Generated/PirateHudXpThread.png";
        private const string MapFrameSpritePath = "Assets/PirateGameUI/Generated/PirateHudMapFrame.png";
        private const string CoinSpritePath = "Assets/PirateGameUI/Generated/PirateHudCoin.png";
        // The supplied skull art. Transparent PNG; the medallion clips it to a circle.
        private const string SkullSpritePath = "Assets/Art/UI/PirateSkull.png";

        private const int PlateRes = 64;
        private const float PlateCut = 10f;
        private const int WellRes = 64;
        private const float WellCut = 8f;
        private const int FillRes = 64;
        private const int DiscRes = 256;
        private const int CoinRes = 128;

        // ---- Forged steel -------------------------------------------------
        private static readonly Color Etch = Hex("#04070A");
        private static readonly Color ForgeDeep = Hex("#0B1015");
        private static readonly Color ForgeLit = Hex("#3A4450");
        private static readonly Color ForgeGlint = Hex("#C8D2DA");
        private static readonly Color SteelDeep = Hex("#12171C");
        private static readonly Color SteelLit = Hex("#96A1AA");
        private static readonly Color SteelGlint = Hex("#EAF0F4");
        private static readonly Color WellDeep = Hex("#05080A");
        private static readonly Color WellLit = Hex("#232B33");
        private static readonly Color SeaDeep = Hex("#0A0E13");

        // ---- Crimson, brass and ink ---------------------------------------
        private static readonly Color BloodGlow = Hex("#8E2A22");
        private static readonly Color BrassDeep = Hex("#4A3312");
        private static readonly Color Brass = Hex("#C79A46");
        private static readonly Color BrassLit = Hex("#E8C377");
        private static readonly Color BrassGlint = Hex("#FFF3D2");
        private static readonly Color Bone = Hex("#EDE4CF");
        private static readonly Color Dull = Hex("#C79A8E");
        private static readonly Color Alert = Hex("#E8564A");

        // ---- Tints applied on top of the painted artwork -------------------
        private static readonly Color HealthTint = Hex("#C0342A");
        private static readonly Color DamageTint = Hex("#E8C377");
        private static readonly Color RegenTint = Hex("#6E9E86");
        private static readonly Color GainTint = new Color(0.918f, 0.941f, 0.957f, 0.38f);
        private static readonly Color CoinInk = Hex("#F5DEA8");

        /// <summary>The generated artwork the HUD is built from.</summary>
        internal sealed class HudArt
        {
            public Sprite white, circle, plate, well, fill, medallion, thread, mapFrame, coin;

            public bool IsComplete()
            {
                return white != null && circle != null && plate != null && well != null &&
                       fill != null && medallion != null && thread != null &&
                       mapFrame != null && coin != null;
            }
        }

        [MenuItem(Menu)]
        public static void Create()
        {
            CreateHud(false);
        }

        [MenuItem("Tools/Pirate Game/Rebuild Pirate HUD")]
        public static void Rebuild()
        {
            CreateHud(true);
        }

        private static void CreateHud(bool replaceExisting)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                EditorUtility.DisplayDialog("Pirate HUD", "Exit Play Mode and open a gameplay scene first.", "OK");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            Canvas existing = FindHud(scene);
            if (existing != null && !replaceExisting)
            {
                Selection.activeGameObject = existing.gameObject;
                EditorUtility.DisplayDialog("Pirate HUD", "PirateHUD already exists in this scene.", "OK");
                return;
            }

            // Two references point at things the generated hierarchy does not own: the minimap
            // RenderTexture and the skull art. Carry them over so a rebuild never loses them.
            Texture previousMap = null;
            Sprite previousSkull = null;
            if (existing != null)
            {
                PirateHudController old = existing.GetComponent<PirateHudController>();
                if (old != null)
                {
                    SerializedObject serialized = new SerializedObject(old);
                    previousMap = ReadObject<Texture>(serialized, "mapTexture");
                    previousSkull = ReadObject<Sprite>(serialized, "pirateSkullSprite");
                }

                Undo.DestroyObjectImmediate(existing.gameObject);
            }

            TMP_FontAsset font = TMP_Settings.defaultFontAsset;
            if (font == null)
            {
                EditorUtility.DisplayDialog("TMP resources required", "Import TextMeshPro Essential Resources, then run this command again.", "OK");
                return;
            }

            EditorUtility.DisplayProgressBar("Pirate HUD", "Painting the forge plates...", 0.25f);
            HudArt art = EnsureArt();
            EditorUtility.ClearProgressBar();

            if (!art.IsComplete())
            {
                Debug.LogError("Pirate HUD could not paint its sprites. Check the console for the failing asset.");
                return;
            }

            Sprite skull = previousSkull != null ? previousSkull : LoadSkullSprite();

            GameObject root = new GameObject("PirateHUD", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup), typeof(PirateHudController));

            Canvas canvasRoot = root.GetComponent<Canvas>();
            canvasRoot.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasRoot.sortingOrder = 25;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            PirateHudController hud = root.GetComponent<PirateHudController>();
            CreateStatus(root.transform, art, skull, font, hud);
            CreateMap(root.transform, art, font, hud);
            CreateBossBar(root.transform, art, font);

            // SetPirateSkull stores the sprite on the controller and re-applies it in RefreshSkull();
            // without this the next refresh would clear the medallion artwork.
            if (skull != null) hud.SetPirateSkull(skull);
            if (previousMap != null) hud.SetMapTexture(previousMap);

            // DeathCinematic fades the HUD through this CanvasGroup. Destroying the old canvas
            // severs that reference, so hand the fresh one to any consumer left holding null.
            RewireHudConsumers(root.GetComponent<CanvasGroup>());

            Undo.RegisterCreatedObjectUndo(root, "Create Pirate HUD");
            Selection.activeGameObject = root;

            // The rack is built by its own tool, so reinstall it; a rebuild must never leave the
            // HUD without its sword and flask medallions.
            EditorUtility.DisplayProgressBar("Pirate HUD", "Restoring the item rack...", 0.7f);
            PirateItemSlotCreator.Install();
            EditorUtility.ClearProgressBar();

            EditorSceneManager.MarkSceneDirty(scene);

            if (skull == null)
                Debug.LogWarning("Skull image not found at " + SkullSpritePath + ". A simple fallback skull was used.", root);
            Debug.Log("Pirate HUD created in the forged dark palette. It finds the Player-tagged Health and PlayerProgression automatically; assign a minimap RenderTexture on Pirate Hud Controller when ready.", root);
        }

        private static void RewireHudConsumers(CanvasGroup group)
        {
            if (group == null) return;

            foreach (DeathCinematic cinematic in Object.FindObjectsByType<DeathCinematic>(FindObjectsInactive.Include))
            {
                SerializedObject serialized = new SerializedObject(cinematic);
                SerializedProperty property = serialized.FindProperty("hudGroup");
                if (property == null || property.objectReferenceValue != null) continue;
                property.objectReferenceValue = group;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static Canvas FindHud(Scene scene)
        {
            foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include))
            {
                if (canvas.name == "PirateHUD" && canvas.gameObject.scene == scene)
                    return canvas;
            }

            return null;
        }

        // ------------------------------------------------------------------
        // TOP-LEFT: medallion + stacked forged bars (no gaps, like the reference)
        // ------------------------------------------------------------------
        private static void CreateStatus(Transform parent, HudArt art, Sprite skull, TMP_FontAsset font, PirateHudController hud)
        {
            const float emblemSize = 160f;          // forged frame diameter
            const float cx = emblemSize * 0.5f;     // medallion centre (x and -y) inside the status rect
            const float barLeft = 100f;             // bars start tucked UNDER the medallion
            const float textInset = 68f;            // content starts just right of the medallion edge

            RectTransform status = Rect(parent, "CaptainStatus", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(500f, 205f));

            // ---- Bars are created FIRST so the medallion draws on top of them ----

            // Health bar (top). The plate art carries its own etched rim, so no Outline component:
            // a second hard outline would read as a cartoon double line.
            RectTransform healthPanel = Box(status, "HealthPanel", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(barLeft, -32f), new Vector2(380f, 36f), art.plate, Color.white);

            RectTransform track = Rect(healthPanel, "HealthTrack", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(textInset, 0f), new Vector2(304f, 24f));
            Image trackImage = track.gameObject.AddComponent<Image>();
            trackImage.sprite = art.well;
            trackImage.type = Image.Type.Sliced;
            trackImage.color = Color.white;
            trackImage.raycastTarget = false;
            track.gameObject.AddComponent<Mask>();   // clips both fills to the cut corners

            // Damage trail first so it sits BEHIND the real fill
            Image trail = StretchImage(track, "HealthTrail", art.fill, DamageTint, 0f);
            trail.type = Image.Type.Filled;
            trail.fillMethod = Image.FillMethod.Horizontal;
            trail.fillOrigin = (int)Image.OriginHorizontal.Left;
            trail.fillAmount = 1f;

            Image fill = StretchImage(track, "HealthFill", art.fill, HealthTint, 0f);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 1f;

            TMP_Text hp = Label(track, "Value", "100 / 100", font, 17, Bone, Vector2.zero, new Vector2(304f, 24f), TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f));

            // Your existing HealthBarUI drives the fill, the brass damage trail and the numbers.
            // PirateHudController hands it the player's Health at runtime.
            HealthBarUI healthBar = track.gameObject.AddComponent<HealthBarUI>();
            healthBar.healthFill = fill;
            healthBar.damageTrail = trail;
            healthBar.valueText = hp;
            healthBar.showNumbers = true;
            healthBar.damageDelay = 0.45f;
            healthBar.trailSpeed = 0.6f;
            healthBar.regenColor = RegenTint;

            // Doubloons bar (directly under health, borders overlap slightly so it reads as one unit)
            RectTransform coinsPanel = Box(status, "CoinsPanel", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(barLeft, -66f), new Vector2(300f, 32f), art.plate, Color.white);
            Image coin = CreateImage(coinsPanel, "Coin", art.coin, Color.white, new Vector2(textInset, 0f), new Vector2(24f, 24f), new Vector2(0f, 0.5f));
            Label(coin.transform, "Mark", "D", font, 13, CoinInk, Vector2.zero, new Vector2(24f, 24f), TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f));
            TMP_Text coins = Label(coinsPanel, "Coins", "DOUBLOONS  0", font, 17, Bone, new Vector2(textInset + 32f, 0f), new Vector2(200f, 28f), TextAlignmentOptions.Left, new Vector2(0f, 0.5f));

            // ---- Medallion (drawn over the bars) ----
            RectTransform emblem = Rect(status, "ExperienceEmblem", new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), new Vector2(cx, -cx), new Vector2(emblemSize, emblemSize));
            CreateImage(emblem, "Medallion", art.medallion, Color.white, Vector2.zero, new Vector2(emblemSize, emblemSize), new Vector2(0.5f, 0.5f));
            CreateImage(emblem, "ExperienceTrack", art.thread, WellDeep, Vector2.zero, new Vector2(150f, 150f), new Vector2(0.5f, 0.5f));

            // Circular inset that clips the skull artwork to the circle
            Image inset = CreateImage(emblem, "SeaInset", art.circle, SeaDeep, Vector2.zero, new Vector2(114f, 114f), new Vector2(0.5f, 0.5f));
            inset.gameObject.AddComponent<Mask>().showMaskGraphic = true;

            RectTransform skullLayer = Rect(inset.transform, "SkullLayer", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(114f, 114f));
            GameObject fallback = CreateSkullFallback(skullLayer, art.circle, art.white);
            Image skullImage = CreateImage(skullLayer, "CustomSkull", skull != null ? skull : art.white, Color.white, Vector2.zero, new Vector2(126f, 100f), new Vector2(0.5f, 0.5f));
            skullImage.preserveAspect = true;
            skullImage.enabled = skull != null;
            fallback.SetActive(skull == null);

            // XP gain preview ring (pale steel, jumps instantly) sits BEHIND the real XP ring
            Image xpGain = CreateImage(emblem, "ExperienceGain", art.thread, GainTint, Vector2.zero, new Vector2(150f, 150f), new Vector2(0.5f, 0.5f));
            xpGain.type = Image.Type.Filled;
            xpGain.fillMethod = Image.FillMethod.Radial360;
            xpGain.fillOrigin = (int)Image.Origin360.Top;
            xpGain.fillClockwise = true;
            xpGain.fillAmount = 0f;

            // Real XP ring (brass) - catches up to the gain preview
            Image xpFill = CreateImage(emblem, "ExperienceRing", art.thread, BrassLit, Vector2.zero, new Vector2(150f, 150f), new Vector2(0.5f, 0.5f));
            xpFill.type = Image.Type.Filled;
            xpFill.fillMethod = Image.FillMethod.Radial360;
            xpFill.fillOrigin = (int)Image.Origin360.Top;
            xpFill.fillClockwise = true;
            xpFill.fillAmount = 0f;

            HudFillTrail xpTrail = emblem.gameObject.AddComponent<HudFillTrail>();
            xpTrail.Init(xpFill, xpGain, HudFillTrail.Mode.GainTrail, 0.25f, 0.35f);

            // Level badge overlapping the bottom of the circle
            RectTransform rankPlate = Box(status, "RankPlate", new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), new Vector2(cx, -(emblemSize - 4f)), new Vector2(112f, 26f), art.plate, Color.white);
            TMP_Text rank = Label(rankPlate, "Rank", "LEVEL  1", font, 15, BrassLit, Vector2.zero, new Vector2(112f, 26f), TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f));

            // XP numbers tucked right under the badge
            TMP_Text xp = Label(status, "Experience", "XP  0 / 100", font, 15, SteelLit, new Vector2(cx - 90f, -(emblemSize + 20f)), new Vector2(180f, 22f), TextAlignmentOptions.Center, new Vector2(0f, 1f));

            SetPrivate(hud, "healthBar", healthBar);
            SetPrivate(hud, "levelText", rank);
            SetPrivate(hud, "experienceText", xp);
            SetPrivate(hud, "experienceFill", xpFill);
            SetPrivate(hud, "experienceTrail", xpTrail);
            SetPrivate(hud, "coinsText", coins);
            SetPrivate(hud, "skullImage", skullImage);
            SetPrivate(hud, "skullFallback", fallback);
        }

        // ------------------------------------------------------------------
        // TOP-RIGHT: forged compass frame around the live map
        // ------------------------------------------------------------------
        private static void CreateMap(Transform parent, HudArt art, TMP_FontAsset font, PirateHudController hud)
        {
            RectTransform panel = Rect(parent, "TreasureMap", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-30f, -30f), new Vector2(250f, 250f));

            // The frame overhangs the panel: its inner edge is painted at 0.825 of the half width,
            // which lines up with the 226 px viewport drawn over it.
            CreateImage(panel, "Frame", art.mapFrame, Color.white, Vector2.zero, new Vector2(274f, 274f), new Vector2(0.5f, 0.5f));

            Image viewport = CreateImage(panel, "MapViewport", art.circle, SeaDeep, Vector2.zero, new Vector2(226f, 226f), new Vector2(0.5f, 0.5f));
            viewport.gameObject.AddComponent<Mask>().showMaskGraphic = true;

            // The placeholder is created FIRST so the live map covers it. While no RenderTexture is
            // assigned the map image is fully transparent, so the mark shows through instead of
            // sitting on top of a real map.
            Label(viewport.transform, "Placeholder", "X", font, 72, new Color(SteelLit.r, SteelLit.g, SteelLit.b, 0.22f), Vector2.zero, new Vector2(226f, 226f), TextAlignmentOptions.Center);
            RawImage raw = StretchRawImage(viewport.transform, "MapTexture", null, 0f);
            raw.color = new Color(1f, 1f, 1f, 0f);
            raw.raycastTarget = false;
            Image marker = CreateImage(viewport.transform, "PlayerMarker", art.white, Alert, Vector2.zero, new Vector2(16f, 22f), new Vector2(0.5f, 0.5f));
            marker.rectTransform.localEulerAngles = new Vector3(0f, 0f, 45f);

            // North marker sits on the forged compass rim
            Label(panel, "North", "N", font, 17, SteelLit, new Vector2(0f, -1f), new Vector2(30f, 22f), TextAlignmentOptions.Center, new Vector2(0.5f, 1f));

            // Small title plate overlapping the bottom of the circle
            RectTransform plate = Box(panel, "TitlePlate", new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, 4f), new Vector2(150f, 24f), art.plate, Color.white);
            Label(plate, "Title", "TREASURE MAP", font, 13, Brass, Vector2.zero, new Vector2(150f, 24f), TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f));

            SetPrivate(hud, "mapImage", raw);
            SetPrivate(hud, "playerMarker", marker.rectTransform);
        }

        // ------------------------------------------------------------------
        // TOP-CENTER: boss health bar (fades in when the boss engages)
        // ------------------------------------------------------------------
        private static void CreateBossBar(Transform parent, HudArt art, TMP_FontAsset font)
        {
            BossAI boss = Object.FindAnyObjectByType<BossAI>(FindObjectsInactive.Include);
            Health playerHealth = null;
            GameObject taggedPlayer = GameObject.FindGameObjectWithTag("Player");
            if (taggedPlayer != null) playerHealth = taggedPlayer.GetComponentInChildren<Health>();

            GameObject rootObject = new GameObject("BossHealthBar", typeof(RectTransform), typeof(CanvasGroup));
            RectTransform root = rootObject.GetComponent<RectTransform>();
            root.SetParent(parent, false);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 1f);
            root.pivot = new Vector2(0.5f, 1f);
            root.anchoredPosition = new Vector2(0f, -28f);
            root.sizeDelta = new Vector2(640f, 72f);

            TMP_Text nameText = Label(root, "Name", "BOSS", font, 24, Bone, Vector2.zero, new Vector2(640f, 30f), TextAlignmentOptions.Center, new Vector2(0.5f, 1f));

            RectTransform panel = Box(root, "BossPanel", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(640f, 34f), art.plate, Color.white);

            RectTransform track = Rect(panel, "BossTrack", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(624f, 22f));
            Image trackImage = track.gameObject.AddComponent<Image>();
            trackImage.sprite = art.well;
            trackImage.type = Image.Type.Sliced;
            trackImage.color = Color.white;
            trackImage.raycastTarget = false;
            track.gameObject.AddComponent<Mask>();

            Image trail = StretchImage(track, "BossTrail", art.fill, DamageTint, 0f);
            trail.type = Image.Type.Filled;
            trail.fillMethod = Image.FillMethod.Horizontal;
            trail.fillOrigin = (int)Image.OriginHorizontal.Left;
            trail.fillAmount = 1f;

            Image fill = StretchImage(track, "BossFill", art.fill, HealthTint, 0f);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 1f;

            TMP_Text value = Label(track, "Value", "-- / --", font, 15, Bone, Vector2.zero, new Vector2(624f, 22f), TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f));

            // BossHealthUI requires a CanvasGroup and a HealthBarUI on the same object.
            HealthBarUI bar = rootObject.AddComponent<HealthBarUI>();
            bar.healthFill = fill;
            bar.damageTrail = trail;
            bar.nameText = nameText;
            bar.valueText = value;
            bar.showNumbers = true;
            bar.displayName = boss != null ? boss.name.Replace('_', ' ').ToUpperInvariant() : "BOSS";
            bar.damageDelay = 0.5f;
            bar.trailSpeed = 0.5f;
            bar.regenColor = RegenTint;

            BossHealthUI bossUi = rootObject.AddComponent<BossHealthUI>();
            bossUi.bar = bar;
            bossUi.group = rootObject.GetComponent<CanvasGroup>();
            bossUi.boss = boss;
            bossUi.playerHealth = playerHealth;

            if (boss == null)
                Debug.LogWarning("No BossAI found in the scene. Assign one on PirateHUD > BossHealthBar > Boss Health UI, or call SetBoss() at runtime.", rootObject);
        }

        // ------------------------------------------------------------------
        // Artwork
        // ------------------------------------------------------------------
        /// <summary>
        /// Paints (or repaints) every shared HUD sprite. Internal so the settings screen can reuse the
        /// exact same forge plates, bar wells and fills instead of shipping a second art style.
        /// </summary>
        internal static HudArt EnsureArt()
        {
            PirateUiPaint.EnsureFolders();

            HudArt art = new HudArt();
            art.white = EnsureWhiteSprite();
            art.circle = EnsureShapeSprite(CircleSpritePath, false);
            art.plate = PirateUiPaint.Paint(PlateSpritePath, PlateRes, PlateRes, ForgePlateShader,
                new Vector4(PlateCut, PlateCut, PlateCut, PlateCut), 3);
            art.well = PirateUiPaint.Paint(WellSpritePath, WellRes, WellRes, BarWellShader,
                new Vector4(WellCut, WellCut, WellCut, WellCut), 3);
            art.fill = PirateUiPaint.Paint(FillSpritePath, FillRes, FillRes, BarFillShader, Vector4.zero, 2);
            art.medallion = PirateUiPaint.Paint(MedallionSpritePath, DiscRes, DiscRes, MedallionShader, Vector4.zero, 3);
            art.thread = PirateUiPaint.Paint(ThreadSpritePath, DiscRes, DiscRes, XpThreadShader, Vector4.zero, 3);
            art.mapFrame = PirateUiPaint.Paint(MapFrameSpritePath, DiscRes, DiscRes, MapFrameShader, Vector4.zero, 3);
            art.coin = PirateUiPaint.Paint(CoinSpritePath, CoinRes, CoinRes, CoinShader, Vector4.zero, 3);
            return art;
        }

        /// <summary>
        /// Blackened forged plate with 45-degree cut corners. The vertical profile MUST stay flat
        /// between the nine-slice caps: a sliced image stretches the middle band, so any gradient
        /// there is averaged away and leaves a visible seam.
        /// </summary>
        private static Color ForgePlateShader(float u, float v)
        {
            float x = u * PlateRes;
            float y = v * PlateRes;

            float ex = Mathf.Min(x, PlateRes - x);
            float ey = Mathf.Min(y, PlateRes - y);

            float edge;
            if (ex < PlateCut && ey < PlateCut) edge = (ex + ey - PlateCut) * 0.70710678f;
            else edge = Mathf.Min(ex, ey);
            if (edge <= 0f) return new Color(0f, 0f, 0f, 0f);

            const float lo = PlateCut / PlateRes;
            const float hi = 1f - PlateCut / PlateRes;
            float q = y / PlateRes;

            // The bright lip is deliberately squeezed into the last few pixels of the top cap:
            // a full-height ramp there turns a 36 px bar into a bright chrome frame instead of
            // blackened plate with a lit edge.
            float lipStart = hi + (1f - hi) * 0.55f;

            float profile;
            if (q < lo) profile = Mathf.Lerp(0.02f, 0.26f, PirateUiPaint.Smooth(0f, lo, q));
            else if (q > hi) profile = Mathf.Lerp(0.26f, 0.92f, PirateUiPaint.Smooth(lipStart, 1f, q));
            else profile = 0.26f;

            // Faint brushed streaks along the length keep the flat middle band from looking dead.
            float brush = PirateUiPaint.Hash(Mathf.Floor(x * 0.35f), 7f);
            profile += (brush - 0.5f) * 0.06f;

            Color c = Color.Lerp(ForgeDeep, ForgeLit, Mathf.Clamp01(profile));

            // Only the very top edge glints.
            c = Color.Lerp(c, ForgeGlint, PirateUiPaint.Smooth(lipStart, 1f, q) * 0.55f);

            // Etched contour just inside the silhouette, including the diagonal cut.
            c = Color.Lerp(c, Etch, Mathf.Clamp01(1f - edge / 1.7f) * 0.92f);

            // A lit strip a few pixels inside each end reads as a forged, chamfered edge.
            c = Color.Lerp(c, ForgeGlint, Mathf.Exp(-Mathf.Pow((ex - 3.4f) / 1.1f, 2f)) * 0.22f);

            c.a = 1f;
            return c;
        }

        /// <summary>
        /// The recessed channel a bar fill runs in: shadowed along the top, catching a little light
        /// along the bottom, and flat through the middle for the same nine-slice reason.
        /// </summary>
        private static Color BarWellShader(float u, float v)
        {
            float x = u * WellRes;
            float y = v * WellRes;

            float ex = Mathf.Min(x, WellRes - x);
            float ey = Mathf.Min(y, WellRes - y);

            float edge;
            if (ex < WellCut && ey < WellCut) edge = (ex + ey - WellCut) * 0.70710678f;
            else edge = Mathf.Min(ex, ey);
            if (edge <= 0f) return new Color(0f, 0f, 0f, 0f);

            const float lo = WellCut / WellRes;
            const float hi = 1f - WellCut / WellRes;
            float q = y / WellRes;

            float profile;
            if (q < lo) profile = Mathf.Lerp(0.60f, 0.26f, PirateUiPaint.Smooth(0f, lo, q));
            else if (q > hi) profile = Mathf.Lerp(0.26f, 0.02f, PirateUiPaint.Smooth(hi, 1f, q));
            else profile = 0.26f;

            Color c = Color.Lerp(WellDeep, WellLit, Mathf.Clamp01(profile));
            c = Color.Lerp(c, Etch, Mathf.Clamp01(1f - edge / 1.4f) * 0.90f);

            c.a = 1f;
            return c;
        }

        /// <summary>
        /// Greyscale fluid used as both the health and the boss fill; the runtime tint supplies the
        /// crimson. A specular band near the top gives the bar a wet, liquid read at any length.
        /// </summary>
        private static Color BarFillShader(float u, float v)
        {
            float q = v;

            float level;
            if (q > 0.78f) level = Mathf.Lerp(1.00f, 0.80f, (q - 0.78f) / 0.22f);
            else if (q > 0.58f) level = Mathf.Lerp(0.66f, 1.00f, (q - 0.58f) / 0.20f);
            else level = Mathf.Lerp(0.32f, 0.66f, q / 0.58f);

            // Vertical striations, so a long bar is not a flat slab of colour.
            level *= 0.96f + 0.04f * PirateUiPaint.Hash(Mathf.Floor(u * 56f), 11f);
            if (q < 0.07f) level *= 0.78f;

            level = Mathf.Clamp01(level);
            return new Color(level, level, level, 1f);
        }

        /// <summary>
        /// The medallion the XP ring is mounted on: a knurled steel bezel, an engraved groove and a
        /// countersunk floor that crimson light climbs out of from below.
        /// </summary>
        private static Color MedallionShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
            if (r > 1.005f) return new Color(0f, 0f, 0f, 0f);

            float angle = Mathf.Atan2(dy, dx);
            float lit = Mathf.Clamp01(0.5f + 0.5f * Mathf.Cos(angle - 2.356194f));

            float tone;
            if (r > 0.985f) tone = 0.02f;
            else if (r > 0.925f) tone = 0.34f + 0.38f * lit;     // knurled bezel
            else if (r > 0.895f) tone = 0.05f;                    // engraved groove
            else if (r > 0.780f) tone = 0.18f + 0.26f * lit;      // flat face
            else if (r > 0.740f) tone = 0.50f + 0.34f * lit;      // inner chamfer
            else tone = 0.07f;                                    // countersunk floor

            Color c = Color.Lerp(SteelDeep, SteelLit, tone);
            c = Color.Lerp(c, SteelGlint, Mathf.Clamp01((tone - 0.62f) / 0.38f) * 0.70f);

            // Knurling, applied only across the bezel band.
            if (r > 0.925f && r <= 0.985f)
            {
                float ticks = 0.5f + 0.5f * Mathf.Cos(angle * 140f);
                c *= 0.90f + 0.14f * ticks;
            }

            // Crimson bounce climbing out of the recess, strongest on the lower half.
            float lower = Mathf.Clamp01(0.5f - 0.5f * Mathf.Sin(angle));
            float inner = Mathf.Clamp01((0.780f - r) / 0.05f);
            c = Color.Lerp(c, BloodGlow, inner * lower * 0.75f);

            c.a = Mathf.Clamp01((1.005f - r) / 0.006f);
            return c;
        }

        /// <summary>
        /// Thin forged thread the XP is drawn on. Authored greyscale so the runtime brass tint only
        /// changes hue, never the machined light-to-dark structure.
        /// </summary>
        private static Color XpThreadShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;

            const float inner = 0.855f;
            if (r < inner || r > 1.005f) return new Color(0f, 0f, 0f, 0f);

            float angle = Mathf.Atan2(dy, dx);
            float lit = Mathf.Clamp01(0.5f + 0.5f * Mathf.Cos(angle - 2.356194f));
            float t = (r - inner) / (1f - inner);

            float tone;
            if (t < 0.14f) tone = 0.06f;
            else if (t < 0.32f) tone = Mathf.Lerp(0.22f, 0.58f, Mathf.InverseLerp(0.14f, 0.32f, t));
            else if (t < 0.58f) tone = 0.58f + 0.42f * lit;
            else if (t < 0.74f) tone = 0.20f;
            else if (t < 0.92f) tone = 0.70f + 0.30f * lit;
            else tone = 0.06f;

            float a = Mathf.Clamp01((r - inner) / 0.004f) * Mathf.Clamp01((1.005f - r) / 0.006f);
            return new Color(tone, tone, tone, a);
        }

        /// <summary>
        /// The compass rim around the map. The map viewport is drawn over its middle, so only the
        /// 0.825..1.0 band is ever visible; the cardinal studs and the bright inner lip live there.
        /// </summary>
        private static Color MapFrameShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;

            const float inner = 0.825f;
            if (r < inner || r > 1.005f) return new Color(0f, 0f, 0f, 0f);

            float angle = Mathf.Atan2(dy, dx);
            float lit = Mathf.Clamp01(0.5f + 0.5f * Mathf.Cos(angle - 2.356194f));
            float t = (r - inner) / (1f - inner);

            float tone;
            if (t < 0.10f) tone = 0.66f + 0.30f * lit;              // bright inner lip
            else if (t < 0.24f) tone = 0.07f;                       // engraved groove
            else if (t < 0.62f) tone = 0.22f + 0.24f * lit;         // flat face
            else if (t < 0.72f) tone = 0.12f;                       // second groove
            else if (t < 0.92f) tone = 0.48f + 0.34f * lit;         // outer bevel
            else tone = 0.03f;                                      // etched rim

            // Four cardinal studs lift the groove into a forged tab at N, E, S and W.
            float toAxis = Mathf.Repeat(angle + 0.785398f, 1.570796f) - 0.785398f;
            float stud = Mathf.Clamp01(1f - Mathf.Abs(toAxis) / 0.11f);
            if (t >= 0.10f && t < 0.30f) tone = Mathf.Lerp(tone, 0.56f + 0.30f * lit, stud * 0.85f);

            Color c = Color.Lerp(SteelDeep, SteelLit, tone);
            c = Color.Lerp(c, SteelGlint, Mathf.Clamp01((tone - 0.66f) / 0.34f) * 0.70f);

            // Knurling across the outer bevel.
            if (t >= 0.72f && t < 0.92f)
            {
                float ticks = 0.5f + 0.5f * Mathf.Cos(angle * 96f);
                c *= 0.92f + 0.10f * ticks;
            }

            // The same crimson bounce the item frames use, so the HUD reads as one set.
            float lower = Mathf.Clamp01(0.5f - 0.5f * Mathf.Sin(angle));
            c = Color.Lerp(c, BloodGlow, Mathf.Clamp01((0.24f - t) / 0.24f) * lower * 0.55f);

            c.a = Mathf.Clamp01((r - inner) / 0.004f) * Mathf.Clamp01((1.005f - r) / 0.006f);
            return c;
        }

        /// <summary>Struck doubloon: raised knurled rim, dark field and a recessed centre for the mark.</summary>
        private static Color CoinShader(float u, float v)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
            if (r > 1.005f) return new Color(0f, 0f, 0f, 0f);

            float angle = Mathf.Atan2(dy, dx);
            float lit = Mathf.Clamp01(0.5f + 0.5f * Mathf.Cos(angle - 2.356194f));

            float tone;
            if (r > 0.965f) tone = 0.04f;
            else if (r > 0.900f) tone = 0.68f + 0.32f * lit;   // raised rim
            else if (r > 0.855f) tone = 0.10f;                  // groove
            else if (r > 0.790f) tone = 0.46f + 0.26f * lit;    // field
            else if (r > 0.755f) tone = 0.28f;                  // inner step
            else tone = 0.12f + 0.06f * lit;                    // recessed centre

            Color c = Color.Lerp(BrassDeep, BrassLit, Mathf.Clamp01(tone));
            c = Color.Lerp(c, BrassGlint, Mathf.Clamp01((tone - 0.78f) / 0.22f) * 0.75f);

            if (r > 0.900f && r <= 0.965f)
            {
                float ticks = 0.5f + 0.5f * Mathf.Cos(angle * 120f);
                c *= 0.90f + 0.14f * ticks;
            }

            c.a = Mathf.Clamp01((1.005f - r) / 0.008f);
            return c;
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
        private static RectTransform Box(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size, Sprite sprite, Color color)
        {
            RectTransform rect = Rect(parent, name, anchor, pivot, position, size);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.color = color;
            image.raycastTarget = false;
            return rect;
        }

        private static RectTransform Rect(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        private static Image CreateImage(Transform parent, string name, Sprite sprite, Color color, Vector2 position, Vector2 size, Vector2 anchor)
        {
            RectTransform rect = Rect(parent, name, anchor, anchor, position, size);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static GameObject CreateSkullFallback(Transform parent, Sprite circle, Sprite white)
        {
            RectTransform root = Rect(parent, "FallbackSkull", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(96f, 96f));
            CreateImage(root, "Cranium", circle, Bone, new Vector2(0f, 7f), new Vector2(60f, 58f), new Vector2(0.5f, 0.5f));
            CreateImage(root, "Jaw", white, Bone, new Vector2(0f, -25f), new Vector2(40f, 18f), new Vector2(0.5f, 0.5f));
            CreateImage(root, "Bandana", white, Alert, new Vector2(0f, 27f), new Vector2(62f, 8f), new Vector2(0.5f, 0.5f));
            CreateImage(root, "LeftEye", circle, Etch, new Vector2(-14f, 8f), new Vector2(17f, 17f), new Vector2(0.5f, 0.5f));
            CreateImage(root, "RightEye", circle, Etch, new Vector2(14f, 8f), new Vector2(17f, 17f), new Vector2(0.5f, 0.5f));
            CreateImage(root, "Nose", white, Etch, new Vector2(0f, -7f), new Vector2(8f, 8f), new Vector2(0.5f, 0.5f));
            CreateImage(root, "Teeth", white, Etch, new Vector2(0f, -23f), new Vector2(25f, 3f), new Vector2(0.5f, 0.5f));
            return root.gameObject;
        }

        private static Image StretchImage(Transform parent, string name, Sprite sprite, Color color, float inset)
        {
            RectTransform rect = Rect(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static RawImage StretchRawImage(Transform parent, string name, Texture texture, float inset)
        {
            RectTransform rect = Rect(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
            RawImage image = rect.gameObject.AddComponent<RawImage>();
            image.texture = texture;
            return image;
        }

        private static TMP_Text Label(Transform parent, string name, string value, TMP_FontAsset font, float size, Color color, Vector2 position, Vector2 bounds, TextAlignmentOptions alignment, Vector2? anchor = null)
        {
            Vector2 a = anchor ?? new Vector2(0f, 1f);
            RectTransform rect = Rect(parent, name, a, a, position, bounds);
            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            Shadow shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.75f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            return text;
        }

        private static T ReadObject<T>(SerializedObject serialized, string name) where T : Object
        {
            SerializedProperty property = serialized.FindProperty(name);
            if (property == null)
            {
                Debug.LogError("PirateHudController has no serialized field named '" + name + "'.");
                return null;
            }

            return property.objectReferenceValue as T;
        }

        private static void SetPrivate<T>(PirateHudController hud, string name, T value) where T : Object
        {
            SerializedObject serialized = new SerializedObject(hud);
            SerializedProperty property = serialized.FindProperty(name);
            if (property == null)
            {
                Debug.LogError("PirateHudController has no serialized field named '" + name + "'.", hud);
                return;
            }
            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Color Hex(string html)
        {
            ColorUtility.TryParseHtmlString(html, out Color color);
            return color;
        }

        /// <summary>Loads the supplied skull PNG as a sprite, or returns null if it has not been added yet.</summary>
        private static Sprite LoadSkullSprite()
        {
            if (!File.Exists(SkullSpritePath)) return null;
            TextureImporter importer = AssetImporter.GetAtPath(SkullSpritePath) as TextureImporter;
            if (importer == null) return null;
            if (importer.textureType != TextureImporterType.Sprite || importer.mipmapEnabled || !importer.alphaIsTransparency)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(SkullSpritePath);
        }

        private static Sprite EnsureWhiteSprite()
        {
            PirateUiPaint.EnsureFolders();
            if (!File.Exists(WhiteSpritePath))
            {
                Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                texture.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
                texture.Apply();
                File.WriteAllBytes(WhiteSpritePath, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(WhiteSpritePath);
            }
            TextureImporter importer = AssetImporter.GetAtPath(WhiteSpritePath) as TextureImporter;
            if (importer == null) return null;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSpritePath);
        }

        private static Sprite EnsureShapeSprite(string path, bool ring)
        {
            PirateUiPaint.EnsureFolders();
            if (!File.Exists(path))
            {
                const int size = 128;
                const float outerRadius = 63f;
                const float innerRadius = 49f;
                Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                Color[] pixels = new Color[size * size];
                Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float distance = Vector2.Distance(new Vector2(x, y), center);
                        float alpha = Mathf.Clamp01(outerRadius - distance + 0.5f);
                        if (ring) alpha *= Mathf.Clamp01(distance - innerRadius + 0.5f);
                        pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                    }
                }
                texture.SetPixels(pixels);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(path);
            }
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return null;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
    }
}
#endif
