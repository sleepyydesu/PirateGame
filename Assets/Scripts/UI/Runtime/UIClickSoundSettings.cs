using UnityEngine;

/// <summary>Kind of UI sound a button makes. Each kind has its own clip in <see cref="UIClickSoundSettings"/>.</summary>
public enum UISound
{
    Default,  // ordinary buttons
    Confirm,  // start / continue / accept (New Voyage, Rise Again, Set Sail…)
    Back,     // cancel / close / quit (Quit, Return, Stay Ashore, Abandon Ship…)
    Tab,      // switching tabs or pages
    Danger,   // destructive actions (delete save…)
}

/// <summary>
/// UI button sounds. Lives at Assets/Resources/UIClickSoundSettings.asset so it can be loaded at
/// runtime without any scene setup. Set one clip per <see cref="UISound"/> kind; a kind left
/// empty uses <see cref="clickClip"/>.
/// </summary>
[CreateAssetMenu(fileName = "UIClickSoundSettings", menuName = "Pirate Game/UI Click Sound Settings")]
public sealed class UIClickSoundSettings : ScriptableObject
{
    public const string ResourcePath = "UIClickSoundSettings";

    [Tooltip("Default click, also used by any kind below that has no clip.")]
    public AudioClip clickClip;
    [Range(0f, 1f)] public float volume = 0.8f;
    [Tooltip("Random pitch variation (+/-) so repeated clicks don't sound identical.")]
    [Range(0f, 0.2f)] public float pitchVariation = 0.04f;

    [Header("Per kind (empty = default click)")]
    public AudioClip confirmClip;
    public AudioClip backClip;
    public AudioClip tabClip;
    public AudioClip dangerClip;

    public AudioClip ClipFor(UISound sound)
    {
        AudioClip clip = sound switch
        {
            UISound.Confirm => confirmClip,
            UISound.Back => backClip,
            UISound.Tab => tabClip,
            UISound.Danger => dangerClip,
            _ => null,
        };
        return clip != null ? clip : clickClip;
    }
}
