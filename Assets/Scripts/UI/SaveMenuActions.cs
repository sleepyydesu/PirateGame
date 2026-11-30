using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Put on the main menu and hook the buttons' OnClick to Continue / NewGame / DeleteSave.
/// Continue loads the scene of the last lit torch and spawns the player there.
/// </summary>
public class SaveMenuActions : MonoBehaviour
{
    [Tooltip("Scene used for New Game, and for Continue when the save has no checkpoint yet. Must be in the Build Profile scene list.")]
    [SerializeField] string firstGameplayScene = "Island1";

    [Header("Optional UI")]
    [SerializeField] Button continueButton;
    [SerializeField] Button deleteSaveButton;
    [Tooltip("Shows e.g. 'Last saved 12 Nov 2026 18:04 · 3h 12m played'.")]
    [SerializeField] TextMeshProUGUI saveInfoText;

    void OnEnable() => Refresh();

    public void Continue()
    {
        if (!SaveSystem.HasSave) { NewGame(); return; }
        CheckpointRespawn.ContinueGame(firstGameplayScene);
    }

    /// <summary>Wipes the current save! Put a confirmation dialog in front of this button if a save exists.</summary>
    public void NewGame() => CheckpointRespawn.StartNewGame(firstGameplayScene);

    public void DeleteSave()
    {
        SaveSystem.DeleteSave();
        Refresh();
    }

    public void Refresh()
    {
        bool hasSave = SaveSystem.HasSave;
        if (continueButton != null) continueButton.interactable = hasSave;
        if (deleteSaveButton != null) deleteSaveButton.interactable = hasSave;
        if (saveInfoText != null) saveInfoText.text = hasSave ? Describe(SaveSystem.Data) : "No save";
    }

    static string Describe(SaveData d)
    {
        string when = DateTime.TryParse(d.savedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime utc)
            ? utc.ToLocalTime().ToString("d MMM yyyy HH:mm")
            : "unknown";
        TimeSpan played = TimeSpan.FromSeconds(d.playTimeSeconds);
        return $"Last saved {when} · {(int)played.TotalHours}h {played.Minutes:00}m played";
    }
}
