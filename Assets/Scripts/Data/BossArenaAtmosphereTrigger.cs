using UnityEngine;
using PirateGame.Combat;

/// <summary>
/// Arms the arena atmosphere only once the player physically arrives in the boss arena,
/// and only while the boss is actually present and alive. Leaving the arena switches it back
/// off, which returns the island to the daylight grade it had before the player arrived.
/// </summary>
[DisallowMultipleComponent]
public class BossArenaAtmosphereTrigger : MonoBehaviour
{
    [Header("Arena")]
    [Tooltip("Atmosphere root switched on when the player reaches the arena. Held inactive until then.")]
    [SerializeField] private GameObject atmosphereRoot;

    [Tooltip("Boss root. The atmosphere is never armed while this object is inactive.")]
    [SerializeField] private GameObject bossRoot;

    [Tooltip("Boss health. The atmosphere is never armed once the boss is dead.")]
    [SerializeField] private Health bossHealth;

    [Header("Player")]
    [Tooltip("Tag used to find the player.")]
    [SerializeField] private string playerTag = "Player";

    [Tooltip("Extra slack added to the trigger box on each axis.")]
    [SerializeField] private Vector3 containmentPadding = Vector3.zero;

    [Tooltip("Seconds the player must stay outside before the daylight grade is restored. Stops a roll or a leap across the boundary from flickering the lighting.")]
    [SerializeField] private float exitDelay = 1.5f;

    [Tooltip("Seconds the arena's own lighting takes to blend back into the island's grade once the player really has left.")]
    [SerializeField] private float exitFadeDuration = 2.5f;

    private BoxCollider area;
    private Transform player;
    private ArenaAtmosphereController atmosphereController;
    private float nextPlayerSearch;
    private float outsideSince = -1f;
    private bool activated;

    /// <summary>True once the atmosphere has been switched on at least once.</summary>
    public bool Activated { get { return activated; } }

    /// <summary>True while the arena atmosphere is currently running.</summary>
    public bool IsAtmosphereActive { get { return atmosphereRoot != null && atmosphereRoot.activeSelf; } }

    private void Awake()
    {
        area = GetComponent<BoxCollider>();
        if (area != null) area.isTrigger = true;

        // The trigger owns the atmosphere, so it always starts dormant. Otherwise the island is
        // already graded for a night boss fight before the player has walked anywhere near it.
        if (atmosphereRoot != null && atmosphereRoot != gameObject)
        {
            atmosphereController = atmosphereRoot.GetComponent<ArenaAtmosphereController>();
            atmosphereRoot.SetActive(false);
        }
    }

    private void Update()
    {
        if (atmosphereRoot == null) return;
        if (!ResolvePlayer()) return;

        bool inside = Contains(player.position);

        if (atmosphereRoot.activeSelf)
        {
            if (inside)
            {
                outsideSince = -1f;

                // Walked back in while the grade was still blending out: return to the held mood
                // instead of letting the island finish taking its lighting back.
                if (activated && atmosphereController != null && atmosphereController.IsFadingOut)
                    atmosphereController.ReapplyCurrentMood();

                return;
            }

            // A blend back out is already running; it switches the root off itself when it lands.
            if (atmosphereController != null && atmosphereController.IsFadingOut) return;

            if (outsideSince < 0f) outsideSince = Time.unscaledTime;
            if (Time.unscaledTime - outsideSince < Mathf.Max(0f, exitDelay)) return;

            outsideSince = -1f;

            // Leaving gives the island its own lighting back as a blend, not a cut.
            if (atmosphereController != null)
                atmosphereController.FadeOutAndDeactivate(exitFadeDuration);
            else
                atmosphereRoot.SetActive(false);

            return;
        }

        if (!inside) return;
        if (!BossAvailable()) return;

        atmosphereRoot.SetActive(true);

        // Awake runs only on the first activation. A later re-entry has to ask the controller to
        // put the mood it is still holding back onto the scene.
        if (activated && atmosphereController != null) atmosphereController.ReapplyCurrentMood();
        activated = true;
    }

    private bool ResolvePlayer()
    {
        if (player != null) return true;
        if (Time.unscaledTime < nextPlayerSearch) return false;

        nextPlayerSearch = Time.unscaledTime + 0.5f;

        GameObject found = GameObject.FindGameObjectWithTag(playerTag);
        if (found == null) return false;

        player = found.transform;
        return true;
    }

    private bool Contains(Vector3 worldPosition)
    {
        if (area == null) return false;

        Vector3 local = transform.InverseTransformPoint(worldPosition) - area.center;
        Vector3 half = area.size * 0.5f + containmentPadding;

        return Mathf.Abs(local.x) <= half.x
            && Mathf.Abs(local.y) <= half.y
            && Mathf.Abs(local.z) <= half.z;
    }

    private bool BossAvailable()
    {
        if (bossRoot != null && !bossRoot.activeInHierarchy) return false;

        if (bossHealth == null && bossRoot != null)
            bossHealth = bossRoot.GetComponent<Health>();

        return bossHealth == null || !bossHealth.IsDead;
    }

    private void OnDrawGizmosSelected()
    {
        BoxCollider box = area != null ? area : GetComponent<BoxCollider>();
        if (box == null) return;

        Matrix4x4 previous = Gizmos.matrix;
        Gizmos.matrix = transform.localToWorldMatrix;

        Gizmos.color = new Color(1f, 0.36f, 0.16f, 0.22f);
        Gizmos.DrawCube(box.center, box.size);

        Gizmos.color = new Color(1f, 0.36f, 0.16f, 0.9f);
        Gizmos.DrawWireCube(box.center, box.size);

        Gizmos.matrix = previous;
    }
}
