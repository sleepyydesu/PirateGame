using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Hidden, persistent (DontDestroyOnLoad) helper created on demand. It:
///  • flushes batched saves (<see cref="SaveSystem.RequestSave"/>) and tracks play time,
///  • writes pending saves when the game quits or is paused (mobile/alt-tab),
///  • hosts coroutines that must survive scene loads (respawn, rest),
///  • owns a full-screen black overlay used for fades.
/// Nothing needs to be placed in a scene.
/// </summary>
[DefaultExecutionOrder(-1000)]
public sealed class GameRunner : MonoBehaviour
{
    static GameRunner instance;
    static bool quitting;

    CanvasGroup fadeGroup;

    public static GameRunner Instance
    {
        get { Ensure(); return instance; }
    }

    public static void Ensure()
    {
        if (instance != null || quitting || !Application.isPlaying) return;
        var go = new GameObject("[GameRunner]");
        go.hideFlags = HideFlags.DontSave;
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GameRunner>();
        instance.BuildFadeOverlay();
    }

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
    }

    void LateUpdate() => SaveSystem.Tick();

    void OnApplicationPause(bool paused)
    {
        if (paused) SaveSystem.FlushPendingSave();
    }

    void OnApplicationQuit()
    {
        SaveSystem.FlushPendingSave();
        quitting = true;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    // ------------------------------------------------------------------ fading

    void BuildFadeOverlay()
    {
        var canvasGo = new GameObject("Fade Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000; // above every HUD / death panel

        fadeGroup = canvasGo.GetComponent<CanvasGroup>();
        fadeGroup.alpha = 0f;
        fadeGroup.blocksRaycasts = false;
        fadeGroup.interactable = false;

        var imageGo = new GameObject("Black", typeof(RectTransform), typeof(Image));
        imageGo.transform.SetParent(canvasGo.transform, false);
        var rt = (RectTransform)imageGo.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        imageGo.GetComponent<Image>().color = Color.black;
    }

    public bool IsFadedOut => fadeGroup != null && fadeGroup.alpha >= 0.99f;

    /// <summary>Fade to black (unscaled time, so it works while the game is paused).</summary>
    public IEnumerator FadeOut(float duration) => Fade(1f, duration);

    public IEnumerator FadeIn(float duration) => Fade(0f, duration);

    IEnumerator Fade(float target, float duration)
    {
        if (fadeGroup == null) yield break;
        fadeGroup.blocksRaycasts = target > 0.5f;
        float start = fadeGroup.alpha;
        if (duration <= 0f) { fadeGroup.alpha = target; yield break; }
        for (float t = 0f; t < duration; t += Time.unscaledDeltaTime)
        {
            fadeGroup.alpha = Mathf.Lerp(start, target, t / duration);
            yield return null;
        }
        fadeGroup.alpha = target;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        quitting = false;
    }
}
