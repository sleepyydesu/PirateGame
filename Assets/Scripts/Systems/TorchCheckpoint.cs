using System.Collections;
using System.Collections.Generic;
using PirateGame.Combat;
using PirateGame.PlayerV2;
using PirateGame.Quests;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Bonfire-style checkpoint.
///  • Unlit: "Press L to light the fire" → lights it, sets the respawn point, heals, saves.
///  • Lit:   "Press L to rest" → sets the respawn point, saves, and (by default) reloads the
///           area so regular enemies, health and potions reset.
/// Lit state is restored from the save on load.
/// </summary>
[RequireComponent(typeof(Collider))]
public class TorchCheckpoint : MonoBehaviour
{
    static readonly Dictionary<string, TorchCheckpoint> active = new();
    static string savedMessageTorchId;
    static bool savedMessageSuccess;

    [Header("Identity")]
    [Tooltip("Must be unique across the WHOLE game (all scenes). Leave empty to use 'SceneName/Hierarchy/Path' automatically.")]
    [SerializeField] string torchId = "";

    [Header("References")]
    [Tooltip("The fire to show when lit. Can be a child object in the scene OR a prefab asset (it is spawned at Fire Anchor).")]
    [SerializeField] GameObject fire;
    [Tooltip("Where a fire prefab is spawned. Defaults to this transform.")]
    [SerializeField] Transform fireAnchor;
    [Tooltip("Where the player appears when respawning here. Defaults to this transform.")]
    [SerializeField] Transform spawnPoint;
    [SerializeField] TextMeshProUGUI promptText;    // "Press L to light the fire"
    [SerializeField] TextMeshProUGUI savedText;     // "Game Saved"

    [Header("Input")]
    [Tooltip("Rebind here (keyboard + gamepad).")]
    [SerializeField] InputAction interactAction = CreateDefaultAction();
    [Tooltip("{0} is replaced by the current binding, e.g. 'L'.")]
    [SerializeField] string lightPrompt = "Press {0} to light the fire";
    [SerializeField] string restPrompt = "Press {0} to rest";

    [Header("Resting")]
    [Tooltip("Resting reloads the area: regular enemies respawn, health and potions refill (like a bonfire). " +
             "Off = resting only heals, refills and saves.")]
    [SerializeField] bool reloadWorldOnRest = true;

    [Header("Animation (optional)")]
    [SerializeField] bool playAnimation = true;
    [SerializeField] string animationTrigger = "LightTorch";
    [Tooltip("Seconds after the animation starts before the fire appears / the rest begins")]
    [SerializeField] float fireDelay = 1.2f;

    [Header("Messages")]
    [SerializeField] string savedMessage = "Game Saved";
    [SerializeField] string saveFailedMessage = "Save Failed";
    [SerializeField] float savedMessageTime = 2f;

    public string Id { get; private set; }
    public Transform SpawnPoint => spawnPoint != null ? spawnPoint : transform;
    public bool IsLit { get; private set; }

    readonly HashSet<Collider> playerColliders = new();
    GameObject player;
    GameObject fireInstance;
    PlayerInputReader lockedInput;
    bool busy;
    bool warnedMissingTrigger;
    Coroutine messageRoutine;

    // ------------------------------------------------------------------ registry

    public static bool TryFind(string id, out TorchCheckpoint torch)
    {
        torch = null;
        return !string.IsNullOrEmpty(id) && active.TryGetValue(id, out torch) && torch != null;
    }

    /// <summary>Makes the torch with this id show "Game Saved" after the next scene load.</summary>
    public static void ShowSavedMessageOnLoad(string id, bool success)
    {
        savedMessageTorchId = id;
        savedMessageSuccess = success;
    }

    static InputAction CreateDefaultAction()
    {
        var action = new InputAction("Interact", InputActionType.Button);
        action.AddBinding("<Keyboard>/l");
        action.AddBinding("<Gamepad>/dpad/up");
        return action;
    }

    // ------------------------------------------------------------------ lifecycle

    void Awake()
    {
        Id = string.IsNullOrWhiteSpace(torchId) ? SaveSystem.BuildSceneObjectId(transform) : torchId.Trim();
        ResolveFire();

        var col = GetComponent<Collider>();
        if (!col.isTrigger)
            Debug.LogWarning($"[Torch {Id}] Collider is not a trigger — the prompt will never appear.", this);
        if (spawnPoint == null)
            Debug.LogWarning($"[Torch {Id}] No spawn point assigned; the torch's own position is used.", this);
    }

    void OnEnable()
    {
        if (active.TryGetValue(Id, out TorchCheckpoint other) && other != null && other != this)
            Debug.LogError($"[Torch] Duplicate torch id '{Id}' on '{name}' and '{other.name}'. Give each torch a unique id.", this);
        else
            active[Id] = this;

        interactAction.Enable();
    }

    void OnDisable()
    {
        if (active.TryGetValue(Id, out TorchCheckpoint t) && t == this) active.Remove(Id);
        interactAction.Disable();
        SetPrompt(null);
        ReleasePlayerInput();
        busy = false;
    }

    void Start()
    {
        IsLit = SaveSystem.IsTorchLit(Id);
        SetFireVisible(IsLit);
        SetPrompt(null);
        if (savedText != null) savedText.gameObject.SetActive(false);

        if (savedMessageTorchId == Id)
        {
            ShowMessage(savedMessageSuccess ? savedMessage : saveFailedMessage);
            savedMessageTorchId = null;
        }
    }

    // ------------------------------------------------------------------ range detection

    void OnTriggerEnter(Collider other)
    {
        GameObject root = FindPlayerRoot(other);
        if (root == null) return;
        player = root;
        playerColliders.Add(other);
    }

    void OnTriggerExit(Collider other) => playerColliders.Remove(other);

    static GameObject FindPlayerRoot(Collider c)
    {
        for (Transform t = c.transform; t != null; t = t.parent)
            if (t.CompareTag("Player")) return t.gameObject;
        return null;
    }

    // Disabling a collider (e.g. on death) does not send OnTriggerExit, so clean up ourselves.
    bool PlayerInRange()
    {
        playerColliders.RemoveWhere(c => c == null || !c.enabled || !c.gameObject.activeInHierarchy);
        return player != null && playerColliders.Count > 0;
    }

    bool PlayerCanAct()
    {
        if (PlayerControlLock.IsLocked || CheckpointRespawn.IsBusy || Time.timeScale <= 0f) return false;
        var health = player.GetComponent<Health>();
        return health == null || !health.IsDead;
    }

    // ------------------------------------------------------------------ interaction

    void Update()
    {
        bool canUse = !busy && PlayerInRange() && PlayerCanAct();
        if (!canUse) { SetPrompt(null); return; }

        string binding = interactAction.GetBindingDisplayString();
        SetPrompt(string.Format(IsLit ? restPrompt : lightPrompt, binding));

        if (interactAction.WasPressedThisFrame())
            StartCoroutine(IsLit ? RestRoutine() : LightRoutine());
    }

    IEnumerator LightRoutine()
    {
        busy = true;
        SetPrompt(null);
        yield return PlayInteractAnimation();

        IsLit = true;
        SetFireVisible(true);

        // Lighting counts as resting, but without reloading the area.
        bool saved = CheckpointRespawn.Rest(this, player, reloadWorld: false);
        ShowMessage(saved ? savedMessage : saveFailedMessage);
        busy = false;
    }

    IEnumerator RestRoutine()
    {
        busy = true;
        SetPrompt(null);
        yield return PlayInteractAnimation();

        bool saved = CheckpointRespawn.Rest(this, player, reloadWorldOnRest);
        if (!reloadWorldOnRest) ShowMessage(saved ? savedMessage : saveFailedMessage);
        busy = false; // with a reload this object is about to be destroyed anyway
    }

    IEnumerator PlayInteractAnimation()
    {
        if (!playAnimation || player == null || string.IsNullOrEmpty(animationTrigger)) yield break;

        Animator animator = FindAnimatorWithTrigger(player, animationTrigger);
        if (animator == null)
        {
            if (!warnedMissingTrigger)
                Debug.LogWarning($"[Torch {Id}] No Animator on the player has a '{animationTrigger}' trigger. Skipping the animation.", this);
            warnedMissingTrigger = true;
            yield break;
        }

        // Face the torch and stop gameplay input while the animation plays.
        Vector3 look = transform.position - player.transform.position;
        look.y = 0f;
        if (look.sqrMagnitude > 0.01f) player.transform.rotation = Quaternion.LookRotation(look);

        lockedInput = player.GetComponent<PlayerInputReader>();
        if (lockedInput != null) lockedInput.SetGameplayEnabled(false);

        animator.SetTrigger(animationTrigger);
        yield return new WaitForSeconds(fireDelay);

        ReleasePlayerInput();
    }

    void ReleasePlayerInput()
    {
        if (lockedInput == null) return;
        if (!PlayerControlLock.IsLocked) lockedInput.SetGameplayEnabled(true);
        lockedInput = null;
    }

    static Animator FindAnimatorWithTrigger(GameObject root, string trigger)
    {
        foreach (Animator a in root.GetComponentsInChildren<Animator>())
        {
            if (!a.isActiveAndEnabled || a.runtimeAnimatorController == null) continue;
            foreach (AnimatorControllerParameter p in a.parameters)
                if (p.type == AnimatorControllerParameterType.Trigger && p.name == trigger) return a;
        }
        return null;
    }

    // ------------------------------------------------------------------ visuals

    void ResolveFire()
    {
        if (fire == null)
        {
            Debug.LogWarning($"[Torch {Id}] No fire object assigned.", this);
            return;
        }

        // A prefab asset (not an object in the scene) was dragged in: spawn a copy here.
        if (!fire.scene.IsValid())
        {
            Transform parent = fireAnchor != null ? fireAnchor : transform;
            fireInstance = Instantiate(fire, parent.position, parent.rotation, parent);
            fireInstance.name = fire.name;
        }
        else
        {
            fireInstance = fire;
        }
        fireInstance.SetActive(false);
    }

    void SetFireVisible(bool visible)
    {
        if (fireInstance != null) fireInstance.SetActive(visible);
    }

    void SetPrompt(string text)
    {
        if (promptText == null) return;
        bool show = !string.IsNullOrEmpty(text);
        if (show) promptText.text = text;
        if (promptText.gameObject.activeSelf != show) promptText.gameObject.SetActive(show);
    }

    void ShowMessage(string text)
    {
        if (savedText == null || !isActiveAndEnabled) return;
        if (messageRoutine != null) StopCoroutine(messageRoutine);
        messageRoutine = StartCoroutine(MessageRoutine(text));
    }

    IEnumerator MessageRoutine(string text)
    {
        savedText.text = text;
        savedText.gameObject.SetActive(true);
        yield return new WaitForSecondsRealtime(savedMessageTime);
        savedText.gameObject.SetActive(false);
        messageRoutine = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        active.Clear();
        savedMessageTorchId = null;
    }
}
