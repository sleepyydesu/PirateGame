using System.Collections.Generic;
using UnityEngine;
using Unity.Cinemachine;

/// <summary>
/// Impact-driven camera shake (replaces the old CameraShake; same GameObject, same serialized
/// field names so your inspector values carry over).
///
/// Chosen over Perlin gains / CinemachineImpulse because:
///  - it needs no noise-profile asset (the 6D Shake preset is not loadable by path at runtime),
///  - it is applied at the Noise stage, AFTER aim and collision, so it can never fight the player's aim,
///  - one stacking budget with an intensity cap, distance falloff and an accessibility scale.
/// alternative: CinemachineImpulseSource + CinemachineImpulseListener if you want scene-wide propagating impulses.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-900)]
public sealed class CameraShake : CinemachineExtension
{
    // Legacy field names kept on purpose so existing inspector values survive the script swap.
    [Header("Defaults used by Shake() with no arguments")]
    [SerializeField] private float shakeAmplitude = 1f;
    [SerializeField] private float shakeFrequency = 2f;
    [SerializeField] private float shakeDuration = 0.15f;

    [Header("Limits")]
    [Tooltip("Hard cap on the summed amplitude of all active shakes.")]
    [SerializeField, Min(0.1f)] private float maxAmplitude = 2.5f;
    [Tooltip("Accessibility / taste scale. 0 disables shake entirely.")]
    [SerializeField, Range(0f, 1.5f)] private float intensityScale = 1f;
    [SerializeField, Min(1)] private int maxSimultaneous = 8;
    [Tooltip("Keep shaking while Time.timeScale is 0 (hit-stop).")]
    [SerializeField] private bool useUnscaledTime = true;

    [Header("Strength per 1.0 amplitude")]
    [SerializeField, Min(0f)] private float positionPerAmplitude = 0.04f;   // metres
    [SerializeField, Min(0f)] private float rotationPerAmplitude = 0.8f;    // degrees
    [SerializeField, Min(0.1f)] private float noiseRate = 10f;              // noise samples per second at frequency 1

    private struct Active
    {
        public float amplitude, frequency, duration, elapsed;
    }

    private readonly List<Active> active = new List<Active>(8);
    private float phase;
    private Vector3 posOffset;
    private Vector3 rotOffset;
    private Vector3 kick;
    private Vector3 kickVel;

    public static CameraShake Instance { get; private set; }

    protected override void Awake()
    {
        base.Awake();
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ----------------------------------------------------------------- API

    /// <summary>Accessibility / taste scale. 0 disables shake entirely. Driven by the settings menu.</summary>
    public float IntensityScale
    {
        get { return intensityScale; }
        set
        {
            intensityScale = Mathf.Max(0f, value);
            if (intensityScale <= 0f)
            {
                active.Clear();
                posOffset = Vector3.zero;
                rotOffset = Vector3.zero;
                kick = Vector3.zero;
                kickVel = Vector3.zero;
            }
        }
    }

    public void Shake() { Shake(shakeAmplitude, shakeFrequency, shakeDuration); }

    public void Shake(float amplitude, float duration) { Shake(amplitude, shakeFrequency, duration); }

    public void Shake(float amplitude, float frequency, float duration)
    {
        if (amplitude <= 0f || duration <= 0f || intensityScale <= 0f) return;
        if (active.Count >= maxSimultaneous) active.RemoveAt(0);
        active.Add(new Active { amplitude = amplitude, frequency = Mathf.Max(0.1f, frequency), duration = duration, elapsed = 0f });
    }

    /// <summary>Shake that fades with distance from the source (explosions, boss slams, meteor impacts).</summary>
    public void ShakeAt(Vector3 worldPosition, float amplitude, float duration, float falloffDistance = 25f)
    {
        float k = 1f - Mathf.Clamp01(Vector3.Distance(transform.position, worldPosition) / Mathf.Max(0.1f, falloffDistance));
        Shake(amplitude * k * k, shakeFrequency, duration);
    }

    /// <summary>Damage-scaled shake. damage01 = damage / max health (0..1).</summary>
    public void ShakeFromDamage(float damage01)
    {
        float k = Mathf.Clamp01(damage01);
        Shake(Mathf.Lerp(0.6f, 2.2f, k), Mathf.Lerp(2f, 3f, k), Mathf.Lerp(0.14f, 0.3f, k));
    }

    /// <summary>One-off positional shove (hit recoil). Recovers on its own.</summary>
    public void Kick(Vector3 worldDirection, float distance)
    {
        if (intensityScale <= 0f) return;
        kick += worldDirection.normalized * Mathf.Min(distance, 0.35f) * intensityScale;
    }

    // ----------------------------------------------------------------- simulation

    private void LateUpdate()
    {
        float dt = useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;

        float total = 0f;
        float freqSum = 0f;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            Active a = active[i];
            a.elapsed += dt;
            if (a.elapsed >= a.duration) { active.RemoveAt(i); continue; }
            active[i] = a;

            float k = 1f - a.elapsed / a.duration; // linear fade, squared = ease-out (sharp hit, soft tail)
            float amp = a.amplitude * k * k;
            total += amp;
            freqSum += amp * a.frequency;
        }

        float freq = total > 0.0001f ? freqSum / total : shakeFrequency; // amplitude-weighted average frequency
        total = Mathf.Min(total, maxAmplitude) * intensityScale;
        phase += dt * noiseRate * Mathf.Max(0.1f, freq); // accumulated phase: frequency changes never cause a jump

        if (total > 0.0001f)
        {
            posOffset = new Vector3(N(0), N(1), N(2) * 0.5f) * (total * positionPerAmplitude);
            rotOffset = new Vector3(N(3), N(4), N(5) * 0.6f) * (total * rotationPerAmplitude);
        }
        else
        {
            posOffset = Vector3.zero;
            rotOffset = Vector3.zero;
        }

        kick = Vector3.SmoothDamp(kick, Vector3.zero, ref kickVel, 0.12f, Mathf.Infinity, dt);
    }

    // Smooth noise in -1..1 for channel c.
    private float N(int c)
    {
        return Mathf.PerlinNoise(phase, c * 17.31f) * 2f - 1f;
    }

    protected override void PostPipelineStageCallback(CinemachineVirtualCameraBase vcam, CinemachineCore.Stage stage,
        ref CameraState state, float deltaTime)
    {
        if (stage != CinemachineCore.Stage.Noise) return;
        if (posOffset == Vector3.zero && rotOffset == Vector3.zero && kick == Vector3.zero) return;

        Quaternion orientation = state.RawOrientation * state.OrientationCorrection;
        state.PositionCorrection += orientation * posOffset + kick;
        state.OrientationCorrection = state.OrientationCorrection * Quaternion.Euler(rotOffset);
    }
}