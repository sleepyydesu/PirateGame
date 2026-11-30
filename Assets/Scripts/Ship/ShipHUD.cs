using System.Collections.Generic;
using PirateGame.Quests;
using UnityEngine;

namespace PirateGame.Ships
{
    /// <summary>
    /// Placeholder ship HUD (IMGUI — swap for real UI later; everything it shows is public on
    /// ShipController / ShipCannon). Shows while the player is aboard a ship:
    /// hull bar, speed, sails, rudder, anchor, boost, a hull diagram that flashes on the side
    /// that was hit (spec §6 damage indicator), the cannon crosshair + reload, target markers on
    /// enemy ships inside the cannon's arc (spec §5), station controls, toasts and the
    /// victory / defeat banner. Created automatically if the scene has none.
    /// </summary>
    public class ShipHUD : MonoBehaviour
    {
        [Tooltip("The ship info panel, bottom left (hull, speed, sails, rudder, anchor, boost, hit diagram).")]
        [SerializeField] private bool showShipPanel = true;
        [Tooltip("The key hints along the bottom while using a station.")]
        [SerializeField] private bool showControlsHint = true;
        [SerializeField] private float enemyMarkerRange = 220f;

        private static ShipHUD instance;
        private readonly List<(string text, float time)> toasts = new List<(string, float)>();
        private readonly float[] sideFlash = new float[4];
        private string banner;
        private float bannerTime;
        private Color bannerColor;
        private ShipController hookedShip;
        private GUIStyle label, small, title, bannerStyle, center, prompt;
        private float scale = 1f;

        private static ShipHUD Get()
        {
            if (instance == null)
            {
                instance = FindAnyObjectByType<ShipHUD>();
                if (instance == null && Application.isPlaying) instance = new GameObject("ShipHUD").AddComponent<ShipHUD>();
            }
            return instance;
        }

        /// <summary>Show/hide the bottom-left ship info panel from code (e.g. off in builds).</summary>
        public static bool ShowShipPanel
        {
            get => Get() != null && Get().showShipPanel;
            set { ShipHUD h = Get(); if (h != null) h.showShipPanel = value; }
        }

        /// <summary>Make sure a HUD exists (ShipController calls this for the player's ship).</summary>
        public static void Ensure() => Get();

        /// <summary>Short message at the bottom of the screen.</summary>
        public static void Notify(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            ShipHUD h = Get();
            if (h == null) return;
            h.toasts.RemoveAll(t => t.text == message);
            h.toasts.Add((message, Time.unscaledTime));
            if (h.toasts.Count > 4) h.toasts.RemoveAt(0);
        }

        /// <summary>Notify only if the player is on (or crewing) that ship.</summary>
        public static void NotifyFor(ShipController ship, string message)
        {
            if (ship != null && (ship.IsPlayerAboard || (ShipStation.Active != null && ShipStation.Active.Ship == ship))) Notify(message);
        }

        private void Awake() => instance = this;
        private void OnEnable() => ShipController.AnyShipDestroyed += OnShipDestroyed;
        private void OnDisable()
        {
            ShipController.AnyShipDestroyed -= OnShipDestroyed;
            Hook(null);
        }

        private void Update()
        {
            Hook(ShipController.PlayerAboard);
            for (int i = 0; i < 4; i++) sideFlash[i] = Mathf.Max(0f, sideFlash[i] - Time.deltaTime);
        }

        private void Hook(ShipController ship)
        {
            if (ship == hookedShip) return;
            if (hookedShip != null) hookedShip.Hit -= OnHit;
            hookedShip = ship;
            if (hookedShip != null) hookedShip.Hit += OnHit;
        }

        private void OnHit(ShipHitInfo info)
        {
            sideFlash[(int)info.Side] = 1.6f;
        }

        private void OnShipDestroyed(ShipController s)
        {
            ShipController mine = PlayerShip();
            if (mine == null) return;
            if (s == mine) ShowBanner("YOUR SHIP WAS SUNK", new Color(1f, 0.35f, 0.3f));
            else if (mine.IsHostileTo(s)) ShowBanner("VICTORY!  " + s.ShipName.ToUpper() + " SUNK", new Color(1f, 0.82f, 0.35f));
        }

        private void ShowBanner(string text, Color c)
        {
            banner = text;
            bannerColor = c;
            bannerTime = Time.unscaledTime;
        }

        private static ShipController PlayerShip()
        {
            if (ShipController.PlayerAboard != null && ShipController.PlayerAboard.IsPlayerShip) return ShipController.PlayerAboard;
            foreach (ShipController s in ShipController.All) if (s != null && s.IsPlayerShip) return s;
            return ShipController.PlayerAboard;
        }

        // ================================================================== drawing

        private void Styles()
        {
            if (label != null) return;
            label = new GUIStyle(GUI.skin.label) { fontSize = 17, normal = { textColor = new Color(0.95f, 0.93f, 0.87f) } };
            small = new GUIStyle(label) { fontSize = 14, normal = { textColor = new Color(0.75f, 0.77f, 0.8f) } };
            title = new GUIStyle(label) { fontSize = 21, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.82f, 0.4f) } };
            center = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
            prompt = new GUIStyle(center) { fontSize = 20, fontStyle = FontStyle.Bold };
            bannerStyle = new GUIStyle(center) { fontSize = 52, fontStyle = FontStyle.Bold };
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            Styles();
            scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale, h = Screen.height / scale;

            ShipController ship = ShipController.PlayerAboard;
            ShipStation station = ShipStation.Active;
            if (station != null && station.Ship != null) ship = station.Ship;

            DrawEnemyMarkers(ship, station as ShipCannon);
            if (ship != null && showShipPanel) DrawShipPanel(ship, h);
            if (station is ShipCannon cannon) DrawCannon(cannon, w, h);

            float y = h - 60f;
            if (station != null && showControlsHint) { Text(new Rect(0, y, w, 30), station.ControlsHint, center, 0.9f); y -= 40f; }
            if (QuestUI.Instance == null) y = DrawPromptFallback(w, y);
            DrawToasts(w, y);
            DrawBanner(w, h);

            GUI.matrix = Matrix4x4.identity;
        }

        private void DrawShipPanel(ShipController ship, float h)
        {
            const float pw = 360f, ph = 300f;
            var r = new Rect(24f, h - ph - 24f, pw, ph);
            Box(r, new Color(0.03f, 0.04f, 0.06f, 0.72f));
            float x = r.x + 16f, y = r.y + 12f, bw = pw - 32f;

            GUI.Label(new Rect(x, y, bw, 28f), ship.ShipName, title);
            string st = ship.State == ShipState.InCombat ? "IN COMBAT" : ship.State.ToString().ToUpper();
            Color sc = ship.State == ShipState.InCombat ? new Color(1f, 0.45f, 0.35f) : ship.State == ShipState.Docked ? new Color(0.5f, 0.8f, 1f) : new Color(0.6f, 0.9f, 0.6f);
            Text(new Rect(x, y, bw, 28f), st, new GUIStyle(label) { alignment = TextAnchor.UpperRight, fontStyle = FontStyle.Bold, normal = { textColor = sc } }, 1f);
            y += 36f;

            ShipHealth hp = ship.Health;
            if (hp != null)
            {
                float n = hp.Normalized;
                Color hc = hp.IsCritical ? new Color(0.95f, 0.25f, 0.2f) : n < 0.5f ? new Color(0.95f, 0.65f, 0.2f) : new Color(0.4f, 0.85f, 0.4f);
                Bar(new Rect(x, y, bw, 18f), n, hc);
                Text(new Rect(x, y - 2f, bw, 22f), $"Hull  {Mathf.CeilToInt(hp.Current)} / {Mathf.CeilToInt(hp.Max)}", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } }, 1f);
                y += 28f;
            }

            float speed = ship.Speed;
            GUI.Label(new Rect(x, y, bw, 22f), $"Speed  {Mathf.Abs(speed):0.0} m/s  ({Mathf.Abs(speed) * 1.944f:0} kn){(speed < -0.1f ? "  reverse" : "")}{(ship.IsBoosting ? "  BOOST" : "")}", label);
            y += 24f;
            GUI.Label(new Rect(x, y, 90f, 22f), "Sails", label);
            Bar(new Rect(x + 90f, y + 4f, bw - 90f, 14f), ship.SailLevel, new Color(0.9f, 0.86f, 0.72f));
            Text(new Rect(x + 90f, y, bw - 90f, 22f), $"{ship.SailLevel * 100f:0}%", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.black } }, 1f);
            y += 24f;

            GUI.Label(new Rect(x, y, 90f, 22f), "Rudder", label);
            var track = new Rect(x + 90f, y + 9f, bw - 90f, 4f);
            Box(track, new Color(1f, 1f, 1f, 0.25f));
            Box(new Rect(track.center.x - 1f, y + 4f, 2f, 14f), new Color(1f, 1f, 1f, 0.5f));
            float mx = track.center.x + ship.Rudder * track.width * 0.5f;
            Box(new Rect(mx - 4f, y + 3f, 8f, 16f), new Color(1f, 0.82f, 0.4f));
            y += 24f;

            string anchorText = "—";
            if (ship.Anchor != null)
                anchorText = ship.Anchor.IsDown ? (ship.Anchor.IsMoving ? "Dropping…" : "Down") : (ship.Anchor.IsMoving ? $"Raising… {ship.Anchor.Progress * 100f:0}%" : "Up");
            GUI.Label(new Rect(x, y, bw, 22f), "Anchor  " + anchorText, label);
            y += 24f;

            if (ship.BoostReady) GUI.Label(new Rect(x, y, bw, 22f), "Boost  READY  (Space at the wheel)", label);
            else
            {
                GUI.Label(new Rect(x, y, 90f, 22f), "Boost", label);
                float k = 1f - ship.BoostCooldownRemaining / Mathf.Max(0.01f, ship.BoostCooldown);
                Bar(new Rect(x + 90f, y + 4f, bw - 90f, 14f), ship.AnchorEngaged ? 0f : k, new Color(0.45f, 0.75f, 1f));
            }
            y += 30f;

            DrawHullDiagram(new Rect(x, y, 70f, 60f), ship);
            if (ship.CurrentTarget != null)
                GUI.Label(new Rect(x + 86f, y + 4f, bw - 86f, 44f), $"Enemy: {ship.CurrentTarget.ShipName}\n{ship.HorizontalDistance(ship.CurrentTarget.transform.position):0} m", small);
            else if (ship.State == ShipState.Docked)
                GUI.Label(new Rect(x + 86f, y + 4f, bw - 86f, 44f), "Docked — can't sail\nor be damaged", small);
        }

        /// <summary>Little top-down hull; the side that was just hit flashes red.</summary>
        private void DrawHullDiagram(Rect r, ShipController ship)
        {
            var hull = new Rect(r.center.x - 12f, r.y + 6f, 24f, r.height - 12f);
            Box(hull, new Color(0.45f, 0.32f, 0.2f, 0.9f));
            Color hit = new Color(1f, 0.15f, 0.1f);
            Flash(new Rect(hull.x - 7f, hull.y, 5f, hull.height), sideFlash[(int)ShipSide.Left], hit);
            Flash(new Rect(hull.xMax + 2f, hull.y, 5f, hull.height), sideFlash[(int)ShipSide.Right], hit);
            Flash(new Rect(hull.x, hull.y - 6f, hull.width, 4f), sideFlash[(int)ShipSide.Front], hit);
            Flash(new Rect(hull.x, hull.yMax + 2f, hull.width, 4f), sideFlash[(int)ShipSide.Back], hit);
            Box(new Rect(hull.center.x - 3f, hull.y - 2f, 6f, 6f), new Color(1f, 0.82f, 0.4f)); // bow marker
            for (int i = 0; i < 4; i++)
            {
                if (sideFlash[i] <= 0f) continue;
                string s = i == 0 ? "PORT" : i == 1 ? "STARBOARD" : i == 2 ? "BOW" : "STERN";
                Text(new Rect(r.x - 10f, r.yMax - 2f, 120f, 20f), s + " HIT", new GUIStyle(small) { fontStyle = FontStyle.Bold, normal = { textColor = hit } }, Mathf.Clamp01(sideFlash[i]));
                break;
            }
        }

        private void Flash(Rect r, float t, Color c)
        {
            if (t <= 0f) { Box(r, new Color(1f, 1f, 1f, 0.12f)); return; }
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 18f);
            Box(r, new Color(c.r, c.g, c.b, Mathf.Clamp01(t) * pulse + 0.2f));
        }

        private void DrawCannon(ShipCannon cannon, float w, float h)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 aim = cannon.PredictImpact();
            Vector3 sp = cam.WorldToScreenPoint(aim);
            if (sp.z <= 0f) return;
            var c = new Vector2(sp.x / scale, (Screen.height - sp.y) / scale);
            bool ready = cannon.IsLoaded;
            string block = cannon.Ship != null ? cannon.Ship.CannonBlockReason() : null;
            Color col = !ready || block != null ? new Color(1f, 1f, 1f, 0.45f) : new Color(1f, 0.85f, 0.4f, 0.95f);
            Box(new Rect(c.x - 14f, c.y - 1f, 10f, 2f), col);
            Box(new Rect(c.x + 4f, c.y - 1f, 10f, 2f), col);
            Box(new Rect(c.x - 1f, c.y - 14f, 2f, 10f), col);
            Box(new Rect(c.x - 1f, c.y + 4f, 2f, 10f), col);
            Box(new Rect(c.x - 2f, c.y - 2f, 4f, 4f), col);

            if (!ready)
            {
                Bar(new Rect(c.x - 40f, c.y + 22f, 80f, 6f), cannon.ReloadProgress, new Color(1f, 0.85f, 0.4f));
                Text(new Rect(c.x - 80f, c.y + 30f, 160f, 22f), "Reloading", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter }, 1f);
            }
            else if (block != null)
            {
                Text(new Rect(c.x - 200f, c.y + 22f, 400f, 22f), block, new GUIStyle(small) { alignment = TextAnchor.MiddleCenter }, 1f);
            }
            float dist = Vector3.Distance(cannon.Muzzle.position, aim);
            Text(new Rect(c.x + 18f, c.y - 24f, 120f, 20f), $"{dist:0} m", small, 0.8f);
        }

        private void DrawEnemyMarkers(ShipController mine, ShipCannon cannon)
        {
            Camera cam = Camera.main;
            if (cam == null || mine == null) return;
            foreach (ShipController s in ShipController.All)
            {
                if (s == null || s.IsDestroyed || !mine.IsHostileTo(s)) continue;
                float d = mine.HorizontalDistance(s.transform.position);
                if (d > enemyMarkerRange) continue;
                Vector3 top = s.transform.position + Vector3.up * 16f;
                Vector3 sp = cam.WorldToScreenPoint(top);
                if (sp.z <= 0f) continue;
                var p = new Vector2(sp.x / scale, (Screen.height - sp.y) / scale);
                bool inArc = cannon != null && cannon.CanTarget(s.transform.position + Vector3.up * 1.5f);
                Color c = inArc ? new Color(1f, 0.3f, 0.25f) : new Color(1f, 1f, 1f, 0.8f);

                Vector3 hullSp = cam.WorldToScreenPoint(s.transform.position + Vector3.up * 2f);
                if (inArc && hullSp.z > 0f)
                {
                    // Target marker (spec §5): brackets around the hull while it's inside the cannon's arc.
                    var hc = new Vector2(hullSp.x / scale, (Screen.height - hullSp.y) / scale);
                    float size = Mathf.Clamp(2400f / Mathf.Max(1f, d), 26f, 120f);
                    Brackets(new Rect(hc.x - size, hc.y - size * 0.6f, size * 2f, size * 1.2f), c);
                    Text(new Rect(hc.x - 100f, hc.y + size * 0.6f + 4f, 200f, 20f), "TARGET IN RANGE", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, normal = { textColor = c } }, 1f);
                }

                ShipHealth hp = s.Health;
                Text(new Rect(p.x - 100f, p.y - 40f, 200f, 20f), $"{s.ShipName}  {d:0} m", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, normal = { textColor = c } }, 1f);
                if (hp != null)
                {
                    Box(new Rect(p.x - 51f, p.y - 19f, 102f, 10f), new Color(0f, 0f, 0f, 0.6f));
                    Box(new Rect(p.x - 50f, p.y - 18f, 100f * hp.Normalized, 8f), hp.IsCritical ? new Color(1f, 0.3f, 0.2f) : new Color(0.9f, 0.3f, 0.25f, 0.9f));
                }
            }
        }

        private float DrawPromptFallback(float w, float y)
        {
            GameObject p = QuestPlayer.GameObject;
            if (p == null || PlayerControlLock.IsLocked) return y;
            Interactable best = null;
            float bestD = float.MaxValue;
            foreach (Interactable it in Interactable.All)
            {
                if (!(it is ShipStation) || it == null || !it.isActiveAndEnabled || it.Key != UnityEngine.InputSystem.Key.E) continue;
                float d = it.HorizontalDistance(p.transform.position);
                if (d > it.Range || Mathf.Abs(it.transform.position.y - p.transform.position.y) > 3f) continue;
                if (!it.CanInteract(p)) continue;
                if (d < bestD) { bestD = d; best = it; }
            }
            if (best == null) return y;
            Rect r = new Rect(w * 0.5f - 200f, y - 6f, 400f, 36f);
            Box(r, new Color(0.03f, 0.04f, 0.06f, 0.75f));
            GUI.Label(r, $"[E]  {best.PromptText}", prompt);
            return y - 46f;
        }

        private void DrawToasts(float w, float y)
        {
            float now = Time.unscaledTime;
            toasts.RemoveAll(t => now - t.time > 3f);
            for (int i = toasts.Count - 1; i >= 0; i--)
            {
                float a = Mathf.Clamp01(3f - (now - toasts[i].time));
                Text(new Rect(0, y - 30f, w, 30f), toasts[i].text, new GUIStyle(prompt) { normal = { textColor = new Color(1f, 0.88f, 0.55f) } }, a);
                y -= 30f;
            }
        }

        private void DrawBanner(float w, float h)
        {
            if (string.IsNullOrEmpty(banner)) return;
            float t = Time.unscaledTime - bannerTime;
            if (t > 6f) { banner = null; return; }
            float a = Mathf.Clamp01(t * 3f) * Mathf.Clamp01(6f - t);
            Box(new Rect(0, h * 0.28f, w, 90f), new Color(0f, 0f, 0f, 0.55f * a));
            Text(new Rect(0, h * 0.28f, w, 90f), banner, new GUIStyle(bannerStyle) { normal = { textColor = bannerColor } }, a);
        }

        // ------------------------------------------------------------------ primitives

        private static void Box(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static void Bar(Rect r, float t, Color c)
        {
            Box(r, new Color(0f, 0f, 0f, 0.5f));
            Box(new Rect(r.x, r.y, r.width * Mathf.Clamp01(t), r.height), c);
        }

        private static void Brackets(Rect r, Color c)
        {
            float l = Mathf.Min(r.width, r.height) * 0.3f, t = 3f;
            Box(new Rect(r.x, r.y, l, t), c); Box(new Rect(r.x, r.y, t, l), c);
            Box(new Rect(r.xMax - l, r.y, l, t), c); Box(new Rect(r.xMax - t, r.y, t, l), c);
            Box(new Rect(r.x, r.yMax - t, l, t), c); Box(new Rect(r.x, r.yMax - l, t, l), c);
            Box(new Rect(r.xMax - l, r.yMax - t, l, t), c); Box(new Rect(r.xMax - t, r.yMax - l, t, l), c);
        }

        private static void Text(Rect r, string s, GUIStyle style, float alpha)
        {
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f * alpha);
            GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), s, style);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Label(r, s, style);
            GUI.color = old;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;
    }
}
