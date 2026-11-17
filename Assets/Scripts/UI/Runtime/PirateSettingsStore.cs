using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PirateGame.UI
{
    /// <summary>
    /// The single place every configurable option in Pirate Game is read from and written to.
    ///
    /// Only options that genuinely change something in the build right now are represented here:
    ///  - HUD visibility           -> the PirateHUD Canvas
    ///  - Enemy health bars        -> EnemyHealthBar.BarsEnabled (read every frame by every bar)
    ///  - Blood splatter           -> BloodSplatVFX.Enabled
    ///  - Look sensitivity/invert  -> the CinemachineInputAxisController look gains
    ///  - Camera shake             -> CameraShake.IntensityScale
    ///  - Master volume            -> AudioListener.volume
    ///  - Key bindings             -> the PlayerControls_V2 binding overrides
    ///
    /// There is no AudioMixer in the project, so there is deliberately no music / SFX bus split.
    /// </summary>
    public static class PirateSettingsStore
    {
        // ---- preference keys ------------------------------------------------
        public const string HudKey = "Pirate.Settings.ShowHud";
        public const string EnemyBarsKey = "Pirate.Settings.EnemyBars";
        public const string BloodKey = "Pirate.Settings.Blood";
        public const string SensitivityKey = "Pirate.Settings.LookSensitivity";
        public const string InvertKey = "Pirate.Settings.InvertY";
        public const string ShakeKey = "Pirate.Settings.CameraShake";
        public const string VolumeKey = "Pirate.Settings.MasterVolume";

        /// <summary>Same key the legacy on-screen controls screen used, so saves stay compatible.</summary>
        public static string BindingSaveKey(InputActionAsset asset)
        {
            return asset == null ? null : "Pirate.Controls.Chords.v1." + asset.name;
        }

        // ---- ranges ---------------------------------------------------------
        public const float MinSensitivity = 0.25f;
        public const float MaxSensitivity = 3f;
        public const float DefaultSensitivity = 1f;

        // ---- live values ----------------------------------------------------
        public static bool HudVisible { get; private set; }

        public static bool EnemyBarsVisible { get; private set; }

        public static bool BloodEnabled { get; private set; }

        public static float LookSensitivity { get; private set; }

        public static bool InvertLook { get; private set; }

        public static bool CameraShakeEnabled { get; private set; }

        public static float MasterVolume { get; private set; }

        /// <summary>True once Load has run, so callers can avoid re-reading PlayerPrefs.</summary>
        public static bool Loaded { get; private set; }

        // Cached scene objects, resolved lazily.
        private static Canvas hudCanvas;
        private static bool hudCanvasResolved;

        // Cinemachine look gains as authored in the scene, captured before we ever scale them.
        private static readonly Dictionary<string, float> baselineGains =
            new Dictionary<string, float>(StringComparer.Ordinal);

        // ---------------------------------------------------------------------
        // Load / save
        // ---------------------------------------------------------------------

        public static void Load()
        {
            HudVisible = PlayerPrefs.GetInt(HudKey, 1) != 0;
            EnemyBarsVisible = PlayerPrefs.GetInt(EnemyBarsKey, 1) != 0;
            BloodEnabled = PlayerPrefs.GetInt(BloodKey, 1) != 0;
            LookSensitivity = Mathf.Clamp(
                PlayerPrefs.GetFloat(SensitivityKey, DefaultSensitivity), MinSensitivity, MaxSensitivity);
            InvertLook = PlayerPrefs.GetInt(InvertKey, 0) != 0;
            CameraShakeEnabled = PlayerPrefs.GetInt(ShakeKey, 1) != 0;
            MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 1f));
            Loaded = true;
        }

        public static void SetHudVisible(bool value)
        {
            HudVisible = value;
            PlayerPrefs.SetInt(HudKey, value ? 1 : 0);
            PlayerPrefs.Save();
            ApplyHud();
        }

        public static void SetEnemyBarsVisible(bool value)
        {
            EnemyBarsVisible = value;
            PlayerPrefs.SetInt(EnemyBarsKey, value ? 1 : 0);
            PlayerPrefs.Save();
            ApplyEnemyBars();
        }

        public static void SetBloodEnabled(bool value)
        {
            BloodEnabled = value;
            PlayerPrefs.SetInt(BloodKey, value ? 1 : 0);
            PlayerPrefs.Save();
            ApplyBlood();
        }

        public static void SetLookSensitivity(float value)
        {
            LookSensitivity = Mathf.Clamp(value, MinSensitivity, MaxSensitivity);
            PlayerPrefs.SetFloat(SensitivityKey, LookSensitivity);
            PlayerPrefs.Save();
            ApplyCamera();
        }

        public static void SetInvertLook(bool value)
        {
            InvertLook = value;
            PlayerPrefs.SetInt(InvertKey, value ? 1 : 0);
            PlayerPrefs.Save();
            ApplyCamera();
        }

        public static void SetCameraShakeEnabled(bool value)
        {
            CameraShakeEnabled = value;
            PlayerPrefs.SetInt(ShakeKey, value ? 1 : 0);
            PlayerPrefs.Save();
            ApplyCamera();
        }

        public static void SetMasterVolume(float value)
        {
            MasterVolume = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(VolumeKey, MasterVolume);
            PlayerPrefs.Save();
            ApplyAudio();
        }

        /// <summary>Puts every option back to its shipped default. Bindings are handled by the menu.</summary>
        public static void RestoreDefaults()
        {
            SetHudVisible(true);
            SetEnemyBarsVisible(true);
            SetBloodEnabled(true);
            SetInvertLook(false);
            SetCameraShakeEnabled(true);
            SetMasterVolume(1f);

            // Applied last so the sensitivity rebaseline does not fight the other camera values.
            SetLookSensitivity(DefaultSensitivity);
        }

        // ---------------------------------------------------------------------
        // Apply
        // ---------------------------------------------------------------------

        public static void ApplyAll()
        {
            if (!Loaded) Load();
            ApplyHud();
            ApplyEnemyBars();
            ApplyBlood();
            ApplyCamera();
            ApplyAudio();
        }

        public static void ApplyHud()
        {
            if (!hudCanvasResolved)
            {
                GameObject root = GameObject.Find("PirateHUD");
                hudCanvas = root != null ? root.GetComponent<Canvas>() : null;
                hudCanvasResolved = hudCanvas != null;
            }

            // Setting Canvas.enabled (rather than the CanvasGroup alpha that DeathCinematic owns)
            // keeps the two systems from overwriting each other.
            if (hudCanvas != null) hudCanvas.enabled = HudVisible;
        }

        public static void ApplyEnemyBars()
        {
            EnemyHealthBar.BarsEnabled = EnemyBarsVisible;
        }

        public static void ApplyBlood()
        {
            BloodSplatVFX.Enabled = BloodEnabled;
        }

        public static void ApplyAudio()
        {
            AudioListener.volume = MasterVolume;
        }

        public static void ApplyCamera()
        {
            CinemachineInputAxisController rig = ResolveCameraRig();
            if (rig != null)
            {
                // The element type is nested inside Cinemachine's generic controller base, so it is
                // reached with var rather than written out by name.
                var controllers = rig.Controllers;
                if (controllers != null)
                {
                    for (int i = 0; i < controllers.Count; i++)
                    {
                        var controller = controllers[i];
                        if (controller == null || controller.Input == null || controller.Name == null) continue;
                        if (controller.Name.IndexOf("Look Orbit", StringComparison.Ordinal) < 0) continue;

                        float baseline;
                        if (!baselineGains.TryGetValue(controller.Name, out baseline))
                        {
                            baseline = controller.Input.Gain;
                            baselineGains[controller.Name] = baseline;
                        }

                        // The authored sign is the "not inverted" direction, so invert flips it.
                        bool vertical = controller.Name.EndsWith("Y", StringComparison.Ordinal);
                        float sign = baseline < 0f ? -1f : 1f;
                        if (vertical && InvertLook) sign = -sign;

                        controller.Input.Gain = Mathf.Abs(baseline) * LookSensitivity * sign;
                    }
                }
            }

            CameraShake shake = CameraShake.Instance;
            if (shake == null) shake = UnityEngine.Object.FindAnyObjectByType<CameraShake>();
            if (shake != null) shake.IntensityScale = CameraShakeEnabled ? 1f : 0f;
        }

        public static CinemachineInputAxisController ResolveCameraRig()
        {
            return UnityEngine.Object.FindAnyObjectByType<CinemachineInputAxisController>();
        }
    }
}
