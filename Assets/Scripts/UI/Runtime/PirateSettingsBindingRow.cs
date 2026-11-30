using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PirateGame.UI
{
    /// <summary>
    /// One key-binding line in the Controls tab: the action name, the key it is currently on and a
    /// forged CHANGE button. The settings menu clones a single authored template row for every
    /// binding in the input asset, so this component only holds the references and the two states.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PirateSettingsBindingRow : MonoBehaviour
    {
        [SerializeField] private TMP_Text nameLabel;
        [SerializeField] private TMP_Text keyLabel;
        [SerializeField] private Button changeButton;
        [SerializeField] private TMP_Text changeLabel;

        [SerializeField] private Color idleText = new Color(0.635f, 0.612f, 0.549f, 1f);
        [SerializeField] private Color listeningText = new Color(0.753f, 0.224f, 0.169f, 1f);
        [SerializeField] private string idleCaption = "CHANGE";
        [SerializeField] private string listeningCaption = "PRESS...";

        public Button ChangeButton { get { return changeButton; } }

        public void Bind(TMP_Text actionName, TMP_Text key, Button button, TMP_Text caption)
        {
            nameLabel = actionName;
            keyLabel = key;
            changeButton = button;
            changeLabel = caption;
        }

        public void SetContent(string actionName, string key)
        {
            if (nameLabel != null) nameLabel.text = actionName;
            if (keyLabel != null) keyLabel.text = key;
        }

        /// <summary>Switches the row between "CHANGE" and "PRESS...", and tints the listening row brass.</summary>
        public void SetListening(bool listening)
        {
            if (changeLabel != null)
            {
                changeLabel.text = listening ? listeningCaption : idleCaption;
                changeLabel.color = listening ? listeningText : idleText;
            }
        }
    }
}
