using UnityEngine;
using UnityEngine.UI;

namespace PirateGame.UI
{
    /// <summary>
    /// The HUD's entry point into the settings screen: the cog in the bottom-right corner.
    ///
    /// The screen lives on its own overlay canvas, so this resolves it at click time instead of
    /// holding a reference that rebuilding the settings canvas would leave pointing at a dead object.
    /// </summary>
    [RequireComponent(typeof(Button))]
    public sealed class PirateHudSettingsButton : MonoBehaviour
    {
        [Tooltip("Screen to open. Left empty, the first PirateSettingsMenu in the scene is used.")]
        [SerializeField] private PirateSettingsMenu menu;

        [SerializeField] private Button button;

        private void Awake()
        {
            if (button == null) button = GetComponent<Button>();
            if (button != null) button.onClick.AddListener(Open);
        }

        private void OnDestroy()
        {
            if (button != null) button.onClick.RemoveListener(Open);
        }

        /// <summary>Opens the settings screen. Safe to wire to a persistent listener as well.</summary>
        public void Open()
        {
            if (menu == null)
            {
                menu = FindAnyObjectByType<PirateSettingsMenu>(FindObjectsInactive.Include);
            }

            if (menu == null)
            {
                Debug.LogWarning("No PirateSettingsMenu in the scene, so the HUD settings button did nothing.", this);
                return;
            }

            menu.Open();
        }
    }
}
