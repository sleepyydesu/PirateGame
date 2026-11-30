using System;
using System.Collections.Generic;
using UnityEngine;

namespace PirateGame.Ships
{
    public enum ShipSound
    {
        CannonFire, CannonHit, CannonHitLand, CannonSplash, CannonReady,
        HullCreak, ShipSinking, AnchorChain, SailRope, Boost, ShipCrash,
    }

    /// <summary>
    /// Every ship sound in one place (spec §10). Drop real clips into the override lists when the
    /// audio team has them; until then each sound is synthesised so everything is testable.
    /// Also runs the ambience for the ship the player is on: wind that gets louder with speed,
    /// and hull creaks that get more frequent as the ship takes damage.
    /// One instance is created automatically if the scene doesn't have one.
    /// </summary>
    public class ShipAudio : MonoBehaviour
    {
        [Serializable]
        public class SoundOverride
        {
            public ShipSound sound;
            public AudioClip clip;
            [Range(0f, 1f)] public float volume = 1f;
        }

        [SerializeField, Range(0f, 1f)] private float masterVolume = 0.8f;
        [SerializeField] private List<SoundOverride> soundOverrides = new List<SoundOverride>();
        [Tooltip("Optional wind/sail loop. Synthesised if empty.")]
        [SerializeField] private AudioClip windLoop;
        [SerializeField, Range(0f, 1f)] private float windMinVolume = 0.08f;
        [SerializeField, Range(0f, 1f)] private float windMaxVolume = 0.55f;

        private static ShipAudio instance;
        private readonly Dictionary<ShipSound, AudioClip> cache = new Dictionary<ShipSound, AudioClip>();
        private AudioSource wind;
        private AudioSource ui;
        private float nextCreak;
        private const int Rate = 44100;

        private static ShipAudio Get()
        {
            if (instance == null)
            {
                instance = FindAnyObjectByType<ShipAudio>();
                if (instance == null && Application.isPlaying)
                    instance = new GameObject("ShipAudio").AddComponent<ShipAudio>();
            }
            return instance;
        }

        private void Awake()
        {
            instance = this;
            ui = gameObject.AddComponent<AudioSource>();
            ui.playOnAwake = false;
            ui.spatialBlend = 0f;

            wind = gameObject.AddComponent<AudioSource>();
            wind.clip = windLoop != null ? windLoop : MakeWind();
            wind.loop = true;
            wind.volume = 0f;
            wind.spatialBlend = 0f;
            wind.Play();
        }

        private void OnDestroy() { if (instance == this) instance = null; }

        /// <summary>Make sure the audio manager exists (wind/creak ambience).</summary>
        public static void Ensure() => Get();

        /// <summary>Play a one-shot at a world position (3D) or as 2D UI audio when at is null.</summary>
        public static void Play(ShipSound sound, Vector3? at = null, float volume = 1f)
        {
            ShipAudio a = Get();
            if (a == null) return;
            AudioClip clip = a.ClipFor(sound, out float v);
            if (clip == null) return;
            volume *= v * a.masterVolume;
            if (!at.HasValue) { a.ui.PlayOneShot(clip, volume); return; }

            var go = new GameObject("ShipSfx_" + sound);
            go.transform.position = at.Value;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = volume;
            src.spatialBlend = 1f;
            src.minDistance = sound == ShipSound.CannonFire || sound == ShipSound.ShipSinking ? 25f : 10f;
            src.maxDistance = 400f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.pitch = UnityEngine.Random.Range(0.93f, 1.07f);
            src.Play();
            Destroy(go, clip.length / src.pitch + 0.1f);
        }

        private void Update()
        {
            ShipController ship = ShipController.PlayerAboard;
            float speed01 = ship != null && !ship.IsDestroyed ? Mathf.Clamp01(Mathf.Abs(ship.Speed) / Mathf.Max(0.1f, ship.MaxSpeed)) : 0f;
            float sail = ship != null ? ship.SailLevel : 0f;
            float target = ship == null ? 0f : Mathf.Lerp(windMinVolume, windMaxVolume, speed01 * 0.8f + sail * 0.2f);
            wind.volume = Mathf.MoveTowards(wind.volume, target * masterVolume, Time.deltaTime * 0.5f);
            wind.pitch = Mathf.Lerp(0.85f, 1.15f, speed01);

            // Damaged hulls creak (spec §10), more often the worse it gets.
            if (ship != null && ship.Health != null && !ship.IsDestroyed && ship.Health.Normalized < 0.75f && Time.time >= nextCreak)
            {
                float dmg = 1f - ship.Health.Normalized;
                Play(ShipSound.HullCreak, null, Mathf.Lerp(0.25f, 0.6f, dmg));
                nextCreak = Time.time + Mathf.Lerp(10f, 2.5f, dmg) * UnityEngine.Random.Range(0.7f, 1.3f);
            }
        }

        private AudioClip ClipFor(ShipSound s, out float volume)
        {
            volume = 1f;
            foreach (SoundOverride o in soundOverrides)
                if (o != null && o.sound == s && o.clip != null) { volume = o.volume; return o.clip; }
            if (!cache.TryGetValue(s, out AudioClip clip))
            {
                clip = Generate(s);
                cache[s] = clip;
            }
            return clip;
        }

        // =============================================================== synthesis (placeholders)

        private static AudioClip Generate(ShipSound s)
        {
            switch (s)
            {
                case ShipSound.CannonFire: return Boom("cannon_fire", 1.6f, 55f, 0.9f, 3.2f);
                case ShipSound.CannonHit: return Crunch("cannon_hit", 1.1f);
                case ShipSound.CannonHitLand: return Boom("cannon_hit_land", 0.8f, 70f, 0.5f, 5f);
                case ShipSound.CannonSplash: return Splash("cannon_splash", 1.3f, 0.7f);
                case ShipSound.CannonReady: return Clack("cannon_ready");
                case ShipSound.HullCreak: return Creak("hull_creak", 1.6f);
                case ShipSound.ShipSinking: return Sinking();
                case ShipSound.AnchorChain: return Chain();
                case ShipSound.SailRope: return RopeSqueak();
                case ShipSound.Boost: return Splash("boost", 1.0f, 0.55f, whoosh: true);
                case ShipSound.ShipCrash: return Crunch("ship_crash", 1.5f);
            }
            return null;
        }

        private static AudioClip Boom(string name, float len, float freq, float noiseGain, float decay)
        {
            int n = (int)(len * Rate);
            var d = new float[n];
            var rng = new System.Random(name.GetHashCode());
            float lp = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                lp += (white - lp) * 0.08f;
                lp2 += (lp - lp2) * 0.3f;
                float f = freq * (1f + 1.5f * Mathf.Exp(-t * 25f));
                float body = Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * decay) * 0.9f;
                float crack = white * Mathf.Exp(-t * 60f) * 0.6f;
                float rumble = lp2 * 6f * noiseGain * Mathf.Exp(-t * decay * 0.6f);
                d[i] = Mathf.Clamp((body + crack + rumble) * Mathf.Min(1f, t * 400f), -1f, 1f);
            }
            return Make(name, d);
        }

        private static AudioClip Crunch(string name, float len)
        {
            int n = (int)(len * Rate);
            var d = new float[n];
            var rng = new System.Random(name.GetHashCode());
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                lp += (white - lp) * 0.3f;
                float gate = Mathf.PerlinNoise(t * 55f, 3.1f) > 0.5f - t * 0.2f ? 1f : 0.15f;
                float splinter = lp * gate * Mathf.Exp(-t * 3.5f) * 0.9f;
                float thud = Mathf.Sin(2f * Mathf.PI * (80f - t * 30f) * t) * Mathf.Exp(-t * 7f) * 0.8f;
                d[i] = Mathf.Clamp(splinter + thud, -1f, 1f);
            }
            return Make(name, d);
        }

        private static AudioClip Splash(string name, float len, float gain, bool whoosh = false)
        {
            int n = (int)(len * Rate);
            var d = new float[n];
            var rng = new System.Random(name.GetHashCode());
            float lp = 0f, hp = 0f, prev = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                float cut = whoosh ? Mathf.Lerp(0.05f, 0.5f, Mathf.Sin(Mathf.PI * t / len)) : 0.5f;
                lp += (white - lp) * cut;
                hp = 0.9f * (hp + lp - prev);
                prev = lp;
                float env = whoosh ? Mathf.Sin(Mathf.PI * t / len) : Mathf.Min(1f, t * 60f) * Mathf.Exp(-t * 3f);
                float plop = whoosh ? 0f : Mathf.Sin(2f * Mathf.PI * (180f - t * 120f) * t) * Mathf.Exp(-t * 18f) * 0.4f;
                d[i] = Mathf.Clamp((lp * 0.6f + hp * 0.5f) * env * gain + plop, -1f, 1f);
            }
            return Make(name, d);
        }

        private static AudioClip Clack(string name)
        {
            int n = (int)(0.5f * Rate);
            var d = new float[n];
            var rng = new System.Random(21);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float a = ClickAt(t, 0f, rng) + ClickAt(t, 0.16f, rng) * 0.8f;
                d[i] = a;
            }
            return Make(name, d);
        }

        private static float ClickAt(float t, float at, System.Random rng)
        {
            float u = t - at;
            if (u < 0f) return 0f;
            float white = (float)rng.NextDouble() * 2f - 1f;
            return (white * 0.5f + Mathf.Sin(2f * Mathf.PI * 900f * u) * 0.5f) * Mathf.Exp(-u * 70f) * 0.6f
                   + Mathf.Sin(2f * Mathf.PI * 140f * u) * Mathf.Exp(-u * 30f) * 0.3f;
        }

        private static AudioClip Creak(string name, float len)
        {
            int n = (int)(len * Rate);
            var d = new float[n];
            var rng = new System.Random(5);
            float lp = 0f;
            float baseF = 120f + (float)rng.NextDouble() * 60f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                lp += (white - lp) * 0.02f;
                float f = baseF - t * 30f + Mathf.Sin(t * 24f) * 9f;
                float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / len));
                float saw = ((f * t) % 1f) * 2f - 1f;
                float stick = 0.4f + 0.6f * Mathf.PerlinNoise(t * 30f, 0.2f);
                d[i] = (saw * 0.22f * stick + lp * 1.6f) * env;
            }
            return Make(name, d);
        }

        private static AudioClip Sinking()
        {
            int n = (int)(6f * Rate);
            var d = new float[n];
            var rng = new System.Random(31);
            float brown = 0f, lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                brown = Mathf.Clamp(brown + white * 0.03f, -1f, 1f) * 0.998f;
                lp += (white - lp) * 0.3f;
                float f = 70f - t * 6f + Mathf.Sin(t * 5f) * 5f;
                float groan = Mathf.Sin(2f * Mathf.PI * f * t) * 0.35f * Mathf.Clamp01(t * 2f) * Mathf.Exp(-t * 0.35f);
                float rush = brown * 1.8f * Mathf.Exp(-t * 0.4f);
                float bubbles = (Mathf.PerlinNoise(t * 18f, 4f) > 0.68f ? 1f : 0f) * Mathf.Sin(2f * Mathf.PI * (300f + 200f * Mathf.PerlinNoise(t * 9f, 1f)) * t) * 0.2f * Mathf.Clamp01(t - 1f);
                float crack = lp * (Mathf.PerlinNoise(t * 40f, 7f) > 0.7f ? 0.7f : 0f) * Mathf.Exp(-t * 0.8f);
                d[i] = Mathf.Clamp(groan + rush + bubbles + crack, -1f, 1f) * Mathf.Clamp01((6f - t) * 1.5f);
            }
            return Make("ship_sinking", d);
        }

        private static AudioClip Chain()
        {
            int n = (int)(1.4f * Rate);
            var d = new float[n];
            var rng = new System.Random(41);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float local = (t * 14f) % 1f;                    // ~14 links per second
                float white = (float)rng.NextDouble() * 2f - 1f;
                float link = (white * 0.4f + Mathf.Sin(2f * Mathf.PI * 2400f * t) * 0.3f) * Mathf.Exp(-local * 25f);
                d[i] = link * Mathf.Clamp01((1.4f - t) * 3f) * 0.7f;
            }
            return Make("anchor_chain", d);
        }

        private static AudioClip RopeSqueak()
        {
            int n = (int)(0.4f * Rate);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float f = 700f + 250f * Mathf.Sin(t * 20f);
                float saw = ((f * t) % 1f) * 2f - 1f;
                d[i] = saw * 0.12f * Mathf.Sin(Mathf.PI * t / 0.4f);
            }
            return Make("sail_rope", d);
        }

        private static AudioClip MakeWind()
        {
            int n = 8 * Rate;
            var d = new float[n];
            var rng = new System.Random(13);
            float brown = 0f, lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float white = (float)rng.NextDouble() * 2f - 1f;
                brown = Mathf.Clamp(brown + white * 0.02f, -1f, 1f) * 0.999f;
                float cutoff = 0.02f + 0.06f * Mathf.PerlinNoise(t * 0.35f, 0.5f);
                lp += (white - lp) * cutoff;
                float gust = 0.5f + 0.5f * Mathf.PerlinNoise(t * 0.5f, 2.2f);
                d[i] = (brown * 0.6f + lp * 2.5f) * gust;
            }
            int fade = Rate / 2;
            int m = n - fade;
            var o = new float[m];
            Array.Copy(d, o, m);
            for (int i = 0; i < fade; i++)
            {
                float k = i / (float)fade;
                o[i] = d[i] * k + d[m + i] * (1f - k);
            }
            return Make("ship_wind", o);
        }

        private static AudioClip Make(string name, float[] data)
        {
            var clip = AudioClip.Create(name, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
