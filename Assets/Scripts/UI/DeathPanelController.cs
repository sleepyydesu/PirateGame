using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PirateGame.Combat;

public class DeathPanelController : MonoBehaviour
{
    [SerializeField] Health playerHealth;
    [SerializeField] GameObject deathPanel;
    [SerializeField] float freezeDelay = 1.5f; // let ragdoll settle first

    [Tooltip("Seconds the panel stays up before respawning automatically at the last torch. 0 = wait for the button.")]
    [SerializeField] float autoRespawnSeconds = 0f;

    [Tooltip("Button selected when the panel opens, so keyboard/gamepad can use it right away.")]
    [SerializeField] Button firstSelected;
    [Tooltip("Fade-in time of the panel (needs a CanvasGroup on the panel). Unscaled, works while paused.")]
    [SerializeField] float fadeInSeconds = 0.6f;

    bool respawning;

    void OnEnable()
    {
        if (playerHealth != null) playerHealth.OnDeath += HandleDeath;
    }

    void OnDisable()
    {
        if (playerHealth != null) playerHealth.OnDeath -= HandleDeath;
    }

    void HandleDeath()
    {
        StartCoroutine(ShowDeathPanelAfterDelay());
    }

    IEnumerator ShowDeathPanelAfterDelay()
    {
        // Real-time wait so the ragdoll settle delay still works even if
        // timeScale is already 0 when this runs.
        yield return new WaitForSecondsRealtime(freezeDelay);

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Time.timeScale = 0f;

        if (deathPanel != null)
        {
            deathPanel.SetActive(true);
            if (firstSelected != null && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(firstSelected.gameObject);

            CanvasGroup group = deathPanel.GetComponent<CanvasGroup>();
            if (group != null && fadeInSeconds > 0f)
            {
                group.alpha = 0f;
                for (float t = 0f; t < fadeInSeconds; t += Time.unscaledDeltaTime)
                {
                    group.alpha = t / fadeInSeconds;
                    yield return null;
                }
                group.alpha = 1f;
            }
        }

        if (autoRespawnSeconds > 0f)
        {
            yield return new WaitForSecondsRealtime(autoRespawnSeconds);
            RestartGame();
        }
    }

    /// <summary>Button: respawn at the last lit torch (or the scene start if none was lit).</summary>
    public void RestartGame()
    {
        if (respawning) return;
        respawning = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        CheckpointRespawn.RespawnAtLastCheckpoint();
    }

    /// <summary>Button "Abandon Ship": back to the main menu (or quit if there is no main menu scene).</summary>
    public void QuitGame()
    {
        if (respawning) return;
        if (CheckpointRespawn.ReturnToMainMenu())
        {
            respawning = true;
            return;
        }

        Time.timeScale = 1f;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
