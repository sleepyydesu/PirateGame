using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Plays a UI sound when this Button is clicked (mouse, or Submit on keyboard/gamepad).
///
/// Added automatically (as <see cref="UISound.Default"/>) to every Button in the game, including
/// buttons created at runtime. Add it by hand to pick a different sound for a button:
///  • Sound: a kind (Confirm, Back…) whose clip is set once in Resources/UIClickSoundSettings, or
///  • Override Clip: a clip just for this button, or
///  • Mute: no sound.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class ButtonClickSound : MonoBehaviour
{
    [Tooltip("Which shared sound this button uses (clips are set in Resources/UIClickSoundSettings).")]
    public UISound sound = UISound.Default;
    [Tooltip("Optional clip just for this button; wins over Sound.")]
    public AudioClip overrideClip;
    [Tooltip("Silence this button.")]
    public bool mute;
    [Range(0f, 2f)] public float volumeScale = 1f;

    Button button;

    // Awake (not at add time) so Instantiate()'d copies of a button also get their listener:
    // runtime listeners aren't copied, but this component is, and its Awake runs on the copy.
    void Awake()
    {
        button = GetComponent<Button>();
        if (button != null) button.onClick.AddListener(Play);
    }

    void OnDestroy()
    {
        if (button != null) button.onClick.RemoveListener(Play);
    }

    void Play()
    {
        if (!mute) UIClickSounds.Play(sound, overrideClip, volumeScale);
    }
}

/// <summary>
/// Global UI click sounds. Created automatically when the game starts (nothing to place in a
/// scene): it adds <see cref="ButtonClickSound"/> to every Button in loaded scenes and keeps
/// picking up Buttons created later, and plays the clip through a single 2D AudioSource that
/// keeps working while the game is paused (death panel, menus).
/// </summary>
public sealed class UIClickSounds : MonoBehaviour
{
    const float RescanInterval = 0.25f;

    static UIClickSounds instance;

    AudioSource source;
    UIClickSoundSettings settings;
    float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("[UIClickSounds]");
        go.hideFlags = HideFlags.DontSave;
        DontDestroyOnLoad(go);
        instance = go.AddComponent<UIClickSounds>();
    }

    /// <summary>Gives a Button the click sound right away (use for Buttons built in code).</summary>
    public static void Attach(Button button)
    {
        if (button != null && button.GetComponent<ButtonClickSound>() == null)
            button.gameObject.AddComponent<ButtonClickSound>();
    }

    /// <summary>Plays the clip for <paramref name="sound"/> (or <paramref name="clip"/> if given).
    /// Also usable from code, e.g. UIClickSounds.Play(UISound.Back) when a menu closes by key.</summary>
    public static void Play(UISound sound = UISound.Default, AudioClip clip = null, float volumeScale = 1f)
    {
        if (instance == null) Bootstrap();
        instance.PlayInternal(sound, clip, volumeScale);
    }

    void Awake()
    {
        settings = Resources.Load<UIClickSoundSettings>(UIClickSoundSettings.ResourcePath);
        if (settings == null || settings.clickClip == null)
            Debug.LogWarning("[UIClickSounds] No click clip: assign one in Assets/Resources/UIClickSoundSettings.asset.");

        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;          // 2D
        source.ignoreListenerPause = true; // still clicks when audio is paused for menus
        source.priority = 32;

        SceneManager.sceneLoaded += OnSceneLoaded;
        ScanAll(includeInactive: true);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (instance == this) instance = null;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ScanAll(includeInactive: true);

    // Cheap safety net for Buttons created after a scene loads (runtime-built UI).
    void Update()
    {
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + RescanInterval;
        ScanAll(includeInactive: false);
    }

    static readonly List<Button> scratch = new();

    void ScanAll(bool includeInactive)
    {
        scratch.Clear();
        scratch.AddRange(FindObjectsByType<Button>(includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude));
        foreach (Button b in scratch) Attach(b);
        scratch.Clear();
    }

    void PlayInternal(UISound sound, AudioClip clip, float volumeScale)
    {
        if (clip == null) clip = settings != null ? settings.ClipFor(sound) : null; // Unity null check, not ??
        if (clip == null || source == null) return;
        float variation = settings != null ? settings.pitchVariation : 0f;
        source.pitch = 1f + Random.Range(-variation, variation);
        float volume = (settings != null ? settings.volume : 1f) * volumeScale;
        source.PlayOneShot(clip, volume);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;
}
