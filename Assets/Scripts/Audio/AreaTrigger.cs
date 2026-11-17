using UnityEngine;

[RequireComponent(typeof(Collider))]
public class AreaTrigger : MonoBehaviour
{
    [Header("Area Information")]
    [SerializeField] private string areaName = "Forgotten Shore";

    [Header("Ambient Audio")]
    [SerializeField] private AudioClip ambienceClip;

    [SerializeField, Range(0f, 1f)]
    private float ambienceVolume = 1f;

    [SerializeField, Min(0f)]
    private float crossfadeDuration = 3f;

    [Header("Location Display")]
    [SerializeField] private bool showAreaName = true;

    [Header("Player Detection")]
    [SerializeField] private string playerTag = "Player";

    [Header("Occupant Gate (optional)")]
    [Tooltip("A second actor that must also be inside this box, for example the boss of an arena. " +
             "Leave empty for a plain player-only area.")]
    [SerializeField] private Transform requiredOccupant;

    [Tooltip("Only enter this area — and only start its audio — while the required occupant is inside " +
             "the box as well. The occupant leaving, dying and being destroyed, or being disabled all " +
             "end the area.")]
    [SerializeField] private bool requireOccupantInside = false;

    [Tooltip("Slack added to the box on every axis when testing the occupant, so a fight drifting near " +
             "the rim or a jump through the ceiling does not cut the audio.")]
    [SerializeField, Min(0f)] private float occupantPadding = 3f;

    private Collider triggerCollider;
    private int playerContacts;
    private bool areaEntered;

    /// <summary>True while this area is really entered: the player is inside and any occupant gate is satisfied.</summary>
    public bool IsEntered { get { return areaEntered; } }

    private void Awake()
    {
        triggerCollider = GetComponent<Collider>();
        triggerCollider.isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!IsPlayer(other))
            return;

        playerContacts++;
        Evaluate();
    }

    private void OnTriggerExit(Collider other)
    {
        if (!IsPlayer(other))
            return;

        if (playerContacts > 0) playerContacts--;
        Evaluate();
    }

    private void Update()
    {
        // The occupant can arrive, leave, or be destroyed while the player never moves a step, so a
        // gated area has to be re-tested every frame rather than trusting the player's trigger events.
        if (requireOccupantInside) Evaluate();
    }

    private void OnDisable()
    {
        playerContacts = 0;

        if (!areaEntered) return;

        areaEntered = false;
        AreaExit();
    }

    /// <summary>
    /// Resolves the single entered/left state the area is allowed to have and fires the matching
    /// transition once, so overlapping colliders and per-frame polling cannot double-fire the audio.
    /// </summary>
    private void Evaluate()
    {
        bool inside = playerContacts > 0 && (!requireOccupantInside || OccupantInside());

        if (inside == areaEntered) return;

        areaEntered = inside;

        if (inside) AreaEnter();
        else AreaExit();
    }

    private void AreaEnter()
    {
        if (AreaAmbienceManager.Instance != null)
        {
            AreaAmbienceManager.Instance.EnterArea(
                this,
                ambienceClip,
                ambienceVolume,
                crossfadeDuration
            );
        }

        if (showAreaName && AreaNameUI.Instance != null)
        {
            AreaNameUI.Instance.ShowArea(areaName);
        }
    }

    private void AreaExit()
    {
        if (AreaAmbienceManager.Instance != null)
        {
            AreaAmbienceManager.Instance.ExitArea(this, crossfadeDuration);
        }
    }

    private bool OccupantInside()
    {
        if (requiredOccupant == null) return false;
        if (!requiredOccupant.gameObject.activeInHierarchy) return false;
        if (triggerCollider == null) return false;

        Bounds bounds = triggerCollider.bounds;

        if (occupantPadding > 0f)
            bounds.Expand(occupantPadding);

        return bounds.Contains(requiredOccupant.position);
    }

    /// <summary>
    /// A character's colliders are rarely the tagged root: the CharacterController or a limb collider
    /// is often a child of it, or a rigidbody carries the tag instead. Accept either so the trigger
    /// does not go quiet just because the collider that entered was not the tagged object.
    /// </summary>
    private bool IsPlayer(Collider other)
    {
        if (other == null) return false;
        if (CompareTagSafe(other.gameObject, playerTag)) return true;

        Rigidbody body = other.attachedRigidbody;
        if (body != null && CompareTagSafe(body.gameObject, playerTag)) return true;

        Transform root = other.transform.root;
        return root != null && CompareTagSafe(root.gameObject, playerTag);
    }

    private static bool CompareTagSafe(GameObject candidate, string tag)
    {
        if (candidate == null || string.IsNullOrEmpty(tag)) return false;

        try { return candidate.CompareTag(tag); }
        catch (UnityException) { return false; }
    }
}
