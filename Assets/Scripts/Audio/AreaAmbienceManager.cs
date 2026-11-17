using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class AreaAmbienceManager : MonoBehaviour
{
    public static AreaAmbienceManager Instance { get; private set; }

    [Header("Audio Sources")]
    [SerializeField] private AudioSource sourceA;
    [SerializeField] private AudioSource sourceB;

    [Header("Crossfade Settings")]
    [SerializeField, Min(0.1f)]
    private float crossfadeDuration = 3f;

    [SerializeField, Range(0f, 1f)]
    private float masterVolume = 0.7f;

    [Header("Default Ambience (outside every area)")]
    [Tooltip("Looping bed that plays whenever the player is not inside any AreaTrigger.")]
    [SerializeField] private AudioClip defaultClip;

    [SerializeField, Range(0f, 1f)]
    private float defaultVolume = 0.6f;

    [Tooltip("Start the default bed as soon as the scene loads, before any area is entered.")]
    [SerializeField] private bool playDefaultOnStart = true;

    private AudioSource activeSource;
    private AudioSource inactiveSource;

    private Coroutine crossfadeCoroutine;
    private Coroutine pendingTransitionCoroutine;

    private AudioClip currentClip;
    private float currentTargetVolume = -1f;
    private int transitionVersion;
    private float activeVolume;
    private float duckMultiplier = 1f;
    private Coroutine duckCoroutine;

    // Occupant counts per trigger. A character crosses a trigger with several colliders, so one
    // limb leaving the box must not be read as the player having left the area.
    private readonly Dictionary<AreaTrigger, int> areaOccupants = new Dictionary<AreaTrigger, int>();

    public bool IsTransitioning { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogError(
                "Multiple AreaAmbienceManagers exist. " +
                "Keep only one manager in the scene.",
                this
            );

            enabled = false;
            return;
        }

        Instance = this;

        if (sourceA == null || sourceB == null)
        {
            Debug.LogError(
                "Assign both AudioSources in AreaAmbienceManager.",
                this
            );

            enabled = false;
            return;
        }

        ConfigureSource(sourceA);
        ConfigureSource(sourceB);

        activeSource = sourceA;
        inactiveSource = sourceB;

        activeSource.volume = 0f;
        inactiveSource.volume = 0f;
    }

    private void Start()
    {
        if (playDefaultOnStart) PlayDefault();
    }

    private void ConfigureSource(AudioSource source)
    {
        source.playOnAwake = false;
        source.loop = true;
        source.volume = 0f;
        source.spatialBlend = 0f;
    }

    /// <summary>
    /// Called by an <see cref="AreaTrigger"/> when the player crosses into it.
    /// </summary>
    public void EnterArea(AreaTrigger trigger, AudioClip newClip, float targetVolume, float fadeDuration)
    {
        if (trigger != null)
        {
            int occupants;
            areaOccupants.TryGetValue(trigger, out occupants);
            areaOccupants[trigger] = occupants + 1;
        }

        ChangeArea(newClip, targetVolume, fadeDuration);
    }

    /// <summary>
    /// Called by an <see cref="AreaTrigger"/> when the player crosses back out. The default bed only
    /// resumes once no area trigger is occupied any more, so overlapping areas never flicker.
    /// </summary>
    public void ExitArea(AreaTrigger trigger, float fadeDuration = -1f)
    {
        if (trigger != null && areaOccupants.ContainsKey(trigger))
        {
            int occupants = areaOccupants[trigger] - 1;

            if (occupants > 0) areaOccupants[trigger] = occupants;
            else areaOccupants.Remove(trigger);
        }

        if (areaOccupants.Count > 0) return;

        PlayDefault(fadeDuration);
    }

    /// <summary>Crossfade to the default "outside any area" ambience.</summary>
    public void PlayDefault(float fadeDuration = -1f)
    {
        if (!isActiveAndEnabled)
            return;

        if (defaultClip == null)
        {
            // No default bed configured: only make sure a stale area clip is not left running.
            if (currentClip != null)
                StopAmbience(fadeDuration >= 0f ? fadeDuration : crossfadeDuration);

            return;
        }

        ChangeArea(defaultClip, defaultVolume, fadeDuration);
    }

    /// <summary>
    /// Scales whatever ambience is playing without forgetting which clip is queued, so combat music
    /// can take the mix over and hand it straight back when the fight ends.
    /// </summary>
    public void SetDuck(float multiplier, float duration = 0.8f)
    {
        float target = Mathf.Clamp01(multiplier);

        if (duckCoroutine != null)
        {
            StopCoroutine(duckCoroutine);
            duckCoroutine = null;
        }

        if (!isActiveAndEnabled || duration <= 0f)
        {
            duckMultiplier = target;
            ApplyDuck();
            return;
        }

        duckCoroutine = StartCoroutine(RampDuck(duckMultiplier, target, duration));
    }

    private IEnumerator RampDuck(float start, float end, float duration)
    {
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;

            duckMultiplier = Mathf.Lerp(
                start,
                end,
                Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration))
            );

            ApplyDuck();
            yield return null;
        }

        duckMultiplier = end;
        ApplyDuck();
        duckCoroutine = null;
    }

    private void ApplyDuck()
    {
        // A running crossfade writes both sources every frame and already multiplies by the duck,
        // so the steady-state write must keep out of its way.
        if (crossfadeCoroutine != null) return;
        if (activeSource == null || !activeSource.isPlaying) return;

        activeSource.volume = activeVolume * duckMultiplier;
    }

    public void ChangeArea(
        AudioClip newClip,
        float targetVolume = 1f,
        float fadeDuration = -1f)
    {
        if (!isActiveAndEnabled)
            return;

        if (newClip == null)
        {
            Debug.LogWarning(
                "The new area has no ambience AudioClip.",
                this
            );

            return;
        }

        float clampedTarget = Mathf.Clamp01(targetVolume);

        // Only a no-op when the same clip is already playing at the same level.
        // A repeat request after an interrupted fade must be allowed through so
        // it can repair a mix that was left half-faded.
        if (currentClip == newClip &&
            Mathf.Abs(currentTargetVolume - clampedTarget) < 0.001f &&
            activeSource != null &&
            activeSource.isPlaying &&
            activeSource.clip == newClip)
        {
            return;
        }

        currentClip = newClip;
        currentTargetVolume = clampedTarget;

        if (crossfadeCoroutine != null)
        {
            StopCoroutine(crossfadeCoroutine);
            crossfadeCoroutine = null;
        }

        if (pendingTransitionCoroutine != null)
        {
            StopCoroutine(pendingTransitionCoroutine);
            pendingTransitionCoroutine = null;
        }

        transitionVersion++;
        int version = transitionVersion;

        IsTransitioning = true;

        float duration = fadeDuration >= 0f
            ? fadeDuration
            : crossfadeDuration;

        targetVolume = Mathf.Clamp01(targetVolume) * masterVolume;

        // Fade the previous ambience to zero and finish
        // the new ambience fade-in using the same transition.
        crossfadeCoroutine = StartCoroutine(
            Crossfade(
                newClip,
                targetVolume,
                Mathf.Max(0.01f, duration),
                version
            )
        );
    }

    public void StopAmbience(float fadeDuration = 2f)
    {
        if (!isActiveAndEnabled)
            return;

        transitionVersion++;
        int version = transitionVersion;

        if (crossfadeCoroutine != null)
        {
            StopCoroutine(crossfadeCoroutine);
            crossfadeCoroutine = null;
        }

        if (pendingTransitionCoroutine != null)
        {
            StopCoroutine(pendingTransitionCoroutine);
            pendingTransitionCoroutine = null;
        }

        currentClip = null;
        currentTargetVolume = -1f;
        IsTransitioning = true;

        crossfadeCoroutine = StartCoroutine(
            FadeOutAll(
                Mathf.Max(0.01f, fadeDuration),
                version
            )
        );
    }

    private IEnumerator Crossfade(
        AudioClip newClip,
        float targetVolume,
        float duration,
        int version)
    {
        // The quieter source is the incoming one. Taking the fixed inactive
        // source would hard-stop the clip that a previous interrupted fade had
        // already started raising, which is what caused the audible cut.
        AudioSource incoming = sourceA.volume <= sourceB.volume ? sourceA : sourceB;
        AudioSource outgoing = incoming == sourceA ? sourceB : sourceA;

        float outStart = outgoing.volume;
        float inStart = 0f;

        bool alreadyPlaying = incoming.isPlaying && incoming.clip == newClip;

        if (alreadyPlaying)
        {
            // Resuming a clip that is still fading — continue from its level.
            inStart = incoming.volume;
        }
        else
        {
            incoming.Stop();
            incoming.clip = newClip;
            incoming.loop = true;
            incoming.volume = 0f;
            incoming.Play();
        }

        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (version != transitionVersion)
            {
                IsTransitioning = false;
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(elapsed / duration);

            // Smooth audio transition.
            float blend = Mathf.SmoothStep(0f, 1f, t);

            outgoing.volume = Mathf.Lerp(outStart, 0f, blend) * duckMultiplier;
            incoming.volume = Mathf.Lerp(inStart, targetVolume, blend) * duckMultiplier;

            yield return null;
        }

        if (version != transitionVersion)
        {
            IsTransitioning = false;
            yield break;
        }

        outgoing.volume = 0f;
        outgoing.Stop();

        activeVolume = targetVolume;
        incoming.volume = targetVolume * duckMultiplier;

        activeSource = incoming;
        inactiveSource = outgoing;

        IsTransitioning = false;
        crossfadeCoroutine = null;
    }

    private IEnumerator FadeOutAll(float duration, int version)
    {
        float startA = sourceA.volume;
        float startB = sourceB.volume;

        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (version != transitionVersion)
            {
                IsTransitioning = false;
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(elapsed / duration);
            float blend = Mathf.SmoothStep(0f, 1f, t);

            sourceA.volume = Mathf.Lerp(startA, 0f, blend);
            sourceB.volume = Mathf.Lerp(startB, 0f, blend);

            yield return null;
        }

        if (version != transitionVersion)
        {
            IsTransitioning = false;
            yield break;
        }

        sourceA.volume = 0f;
        sourceB.volume = 0f;

        activeVolume = 0f;

        sourceA.Stop();
        sourceB.Stop();

        IsTransitioning = false;
        crossfadeCoroutine = null;
    }

    private void OnDestroy()
    {
        areaOccupants.Clear();

        if (Instance == this)
            Instance = null;
    }
}