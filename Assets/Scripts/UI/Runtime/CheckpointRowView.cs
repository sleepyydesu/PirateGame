using TMPro;
using UnityEngine;

public class CheckpointRowView : MonoBehaviour
{
    [SerializeField] TMP_Text nameText;
    [SerializeField] TMP_Text detailsText;

    public string Name => nameText != null ? nameText.text : string.Empty;

    public void Set(string title, string details)
    {
        if (nameText != null) nameText.text = title;
        if (detailsText != null) detailsText.text = details;
    }
}