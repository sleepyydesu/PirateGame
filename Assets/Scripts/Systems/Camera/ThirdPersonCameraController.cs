using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Cinemachine;
using PirateGame.Cameras;
using PirateGame.Combat;

/// <summary>
/// Soulslike third-person camera brain (replaces the old zoom-only controller; same GameObject).
///
/// It does not replace Cinemachine, it DRIVES it every frame:
///   CinemachineOrbitalFollow   -> Radius, TargetOffset, axes (yaw / pitch), position damping
///   CinemachineRotationComposer-> look target (a runtime focus proxy), damping, screen position
///   CinemachineCamera.Lens     -> field of view
///   CameraCollisionExtension   -> wall / floor / ceiling avoidance
///   CameraShake                -> impact shake
///   CameraLockOn               -> target acquire / switch / release
///
/// Runs at execution order -1000 in LateUpdate so every value is written BEFORE CinemachineBrain evaluates
/// the camera in the same frame (no one-frame lag, no jitter against the CharacterController).
/// Requires: OrbitalFollow (Binding Mode = World Space, Sphere), RotationComposer, CinemachineInputAxisController.
/// </summary>
[DefaultExecutionOrder(-1000)]
[DisallowMultipleComponent]
[RequireComponent(typeof(CinemachineCamera))]
public class ThirdPersonCameraController : MonoBehaviour
{
    // ------------------------------------------------------------------ references
    [Header("References (all auto-found if empty)")]
    [SerializeField] private PlayerInput playerInput;
    [Tooltip("The hero root. Auto: PlayerInput's transform, then the object tagged Player.")]
    [SerializeField] private Transform hero;
    [Tooltip("The Unity Camera that holds the CinemachineBrain. Auto: brain output camera, then Camera.main.")]
    [SerializeField] private Camera outputCamera;
    [SerializeField] private CinemachineInputAxisController inputController;

    // ------------------------------------------------------------------ input
    [Header("Input action names (optional: code fallbacks exist)")]
    [SerializeField] private string lookActionPath = "CameraControls/Look";
    [SerializeField] private string zoomActionName = "MouseZoom";
    [Tooltip("Button. Optional. Fallback: middle mouse / Tab / right-stick click.")]
    [SerializeField] private string lockOnActionName = "LockOn";
    [Tooltip("float or Vector2 (x). Optional. Fallback: mouse flick / right stick flick.")]
    [SerializeField] private string switchTargetActionName = "SwitchTarget";
    [SerializeField] private bool useFallbackInput = true;
    [Tooltip("Accumulated mouse X (pixels, decays ~0.1 s) that counts as a target-switch flick while locked.")]
    [SerializeField, Min(10f)] private float mouseFlickThreshold = 140f;
    [SerializeField] private Key switchLeftKey = Key.None;
    [SerializeField] private Key switchRightKey = Key.None;
    [SerializeField] private bool gamepadZoomWithDpad = false;
    [SerializeField] private bool lockCursorOnStart = true;

    // ------------------------------------------------------------------ zoom (legacy names kept: old values carry over)
    [Header("Zoom")]
    [SerializeField] private float zoomSpeed = 2f;
    [SerializeField] private float zoomLerpSpeed = 10f;
    [SerializeField] private float minDistance = 3f;
    [SerializeField] private float maxDistance = 15f;
    [Tooltip("Absolute ceiling for the final orbit radius, whatever the state adds on top.")]
    [SerializeField, Min(5f)] private float hardMaxDistance = 18f;
    [SerializeField, Min(0.5f)] private float absoluteMinRadius = 1.4f;
    [SerializeField, Min(0.01f)] private float distanceSmoothTime = 0.22f;

    // ------------------------------------------------------------------ states
    [Header("Camera states")]
    [SerializeField] private CameraStateProfile[] profiles = CameraStateProfile.CreateDefaults();

    // ------------------------------------------------------------------ exploration feel
    [Header("Exploration: yaw auto-align (never fights look input)")]
    [SerializeField, Min(0f)] private float autoAlignDelay = 1.2f;
    [SerializeField, Min(0f)] private float autoAlignMinSpeed = 0.6f;
    [Tooltip("1/seconds. Higher = swings behind you faster.")]
    [SerializeField, Min(0f)] private float autoAlignStrength = 1.4f;
    [SerializeField, Min(1f)] private float autoAlignMaxDegPerSecond = 70f;
    [Tooltip("Below this angle between camera heading and travel direction, align at full strength.")]
    [SerializeField, Range(0f, 180f)] private float autoAlignFullAngle = 100f;
    [Tooltip("At or above this angle (running toward the camera) auto-align is off, so you never spin to follow.")]
    [SerializeField, Range(0f, 180f)] private float autoAlignZeroAngle = 165f;
    [SerializeField] private bool idleAlignToFacing = true;
    [SerializeField, Min(0f)] private float idleAlignDelay = 3.5f;
    [SerializeField, Min(0f)] private float idleAlignStrength = 0.6f;
    [SerializeField] private bool autoPitchRecenter = true;
    [SerializeField, Min(0f)] private float pitchRecenterDelay = 2.5f;
    [SerializeField, Min(0f)] private float pitchRecenterStrength = 0.6f;

    [Header("Movement response")]
    [SerializeField, Min(0.1f)] private float walkSpeedReference = 2.5f;
    [SerializeField, Min(0.2f)] private float sprintSpeedReference = 6.5f;
    [Tooltip("Extra FOV (degrees) at full sprint (unlocked).")]
    [SerializeField, Min(0f)] private float sprintFovBoost = 5f;
    [Tooltip("Leading room: look point shifts this far along the travel direction at full speed.")]
    [SerializeField, Min(0f)] private float lookaheadMeters = 0.6f;
    [Tooltip("While airborne the vertical follow damping is raised to at least this (calmer jumps / falls).")]
    [SerializeField, Min(0f)] private float airVerticalDamping = 0.75f;
    [Tooltip("A one-frame hero move bigger than this is a teleport: the camera snaps instead of sweeping.")]
    [SerializeField, Min(1f)] private float teleportDistance = 8f;

    // ------------------------------------------------------------------ lock-on feel
    [Header("Lock-on: rotation")]
    [SerializeField, Min(0.05f)] private float lockBlendTime = 0.6f;
    [SerializeField, Min(0.02f)] private float lockAcquireYawTime = 0.35f;
    [SerializeField, Min(0.02f)] private float lockYawTime = 0.12f;
    [Tooltip("Degrees/second cap while swinging onto a NEW lock (stops 180-degree whiplash).")]
    [SerializeField, Min(30f)] private float lockAcquireMaxYawSpeed = 300f;
    [SerializeField, Min(30f)] private float lockMaxYawSpeed = 480f;
    [Tooltip("Yaw offset from the hero->target line. Negative = over the hero's right shoulder.")]
    [SerializeField, Range(-25f, 25f)] private float lockShoulderYaw = -6f;
    [SerializeField, Min(0.02f)] private float lockPitchTime = 0.28f;
    [Tooltip("How much the camera pitches to follow target elevation (target above you = camera drops to look up).")]
    [SerializeField, Range(0f, 1f)] private float lockPitchFollow = 0.6f;
    [Tooltip("Extra pitch (degrees) per metre of target height above 2 m, so tall bosses show their head.")]
    [SerializeField, Min(0f)] private float pitchPerExtraMeter = 2f;

    [Header("Lock-on: distance and framing")]
    [SerializeField, Min(0f)] private float sizeDistancePerMeter = 1.1f;
    [SerializeField, Min(0f)] private float separationStart = 4f;
    [SerializeField, Min(0f)] private float separationDistancePerMeter = 0.22f;
    [SerializeField, Min(0f)] private float maxLockExtraDistance = 6f;
    [Tooltip("Multiplier on locked distance when TightSpace detection is fully on (1 = off).")]
    [SerializeField, Range(0.4f, 1f)] private float tightLockDistanceScale = 0.72f;
    [SerializeField, Min(0.05f)] private float focusSmoothSwitch = 0.28f;
    [SerializeField, Min(0.02f)] private float focusSmoothSteady = 0.10f;
    [SerializeField, Min(0f)] private float crowdRadius = 8f;
    [SerializeField, Range(0f, 0.5f)] private float crowdBias = 0.12f;

    [Header("Lock-on: screen containment")]
    [Tooltip("Hero and target are kept inside this viewport margin by pulling the camera back.")]
    [SerializeField, Range(0.02f, 0.4f)] private float containmentMarginX = 0.12f;
    [SerializeField, Range(0.02f, 0.4f)] private float containmentMarginY = 0.14f;
    [SerializeField, Min(0f)] private float containmentMaxExtra = 4f;
    [SerializeField, Min(0.02f)] private float containmentGrowTime = 0.25f;
    [SerializeField, Min(0.02f)] private float containmentShrinkTime = 1.2f;

    // ------------------------------------------------------------------ combat awareness
    [Header("Combat awareness")]
    [SerializeField, Min(1f)] private float combatEnterRadius = 12f;
    [SerializeField, Min(1f)] private float combatExitRadius = 16f;
    [SerializeField, Min(0f)] private float combatGraceSeconds = 2f;
    [SerializeField, Min(0f)] private float threatMaxOffset = 2.2f;
    [Tooltip("Metres the camera backs off while the hero is staggered, so the attacker stays readable.")]
    [SerializeField, Min(0f)] private float staggerPullBack = 0.9f;
    [SerializeField, Range(0f, 0.5f)] private float staggerFocusBoost = 0.18f;

    // ------------------------------------------------------------------ tight space
    [Header("Tight-space detection")]
    [SerializeField, Min(0.02f)] private float probeInterval = 0.1f;
    [SerializeField, Min(1f)] private float tightProbeRadius = 3.5f;
    [SerializeField, Min(1f)] private float ceilingProbe = 3f;
    [Tooltip("Average open fraction of the 8 horizontal probes: above = open field, below Closed = corridor.")]
    [SerializeField, Range(0f, 1f)] private float tightOpennessOpen = 0.62f;
    [SerializeField, Range(0f, 1f)] private float tightOpennessClosed = 0.32f;
    [Tooltip("Ceiling height above ground: above = free, below Low = fully tight.")]
    [SerializeField, Min(1f)] private float tightCeilingFree = 4.5f;
    [SerializeField, Min(1f)] private float tightCeilingLow = 2.6f;
    [SerializeField, Range(0f, 1f)] private float tightEnter = 0.6f;
    [SerializeField, Range(0f, 1f)] private float tightExit = 0.35f;

    [Header("Lock-on: manual nudge")]
    [SerializeField] private bool allowLockLook = true;
    [SerializeField, Min(0f)] private float maxLockYawOffset = 25f;
    [SerializeField, Min(0f)] private float maxLockPitchOffset = 10f;
    [Tooltip("Degrees of nudge per unit of look input.")]
    [SerializeField, Min(0f)] private float lockLookSensitivity = 0.1f;

    private float lockYawOffset, lockPitchOffset;

    // ------------------------------------------------------------------ misc feel
    [Header("Presentation")]
    [SerializeField] private float deathOrbitDegPerSecond = 4f;
    [Tooltip("FOV punch (degrees, narrower) on being hit; scaled by damage.")]
    [SerializeField, Min(0f)] private float hitFovPunch = 3f;
    [Tooltip("FOV punch (degrees, wider) at the start of a dodge.")]
    [SerializeField, Min(0f)] private float dodgeFovPunch = 1.5f;

    // ------------------------------------------------------------------ runtime
    private CinemachineCamera cam;
    private CinemachineOrbitalFollow orbital;
    private CinemachineRotationComposer composer;
    private CameraShake shake;
    private CameraLockOn lockOn;
    private CameraCollisionExtension collision;
    private CameraProfileBlender blender;
    private Transform focus;
    private CharacterController cc;
    private IDamageable playerDamageable;
    private InputAction lookAction, zoomAction, lockAction, switchAction;

    private bool initialized;
    private CameraStateId currentState = CameraStateId.Exploration;
    private CameraStateId? forcedState;
    private bool inputBlocked;
    private bool playerDead;
    private bool lastLockWasBoss;

    private Vector3 lastHeroPos;
    private Vector3 moveDir = Vector3.forward;
    private float speed, speed01, speed01Vel;
    private float timeSinceGrounded, airBlend, airVel;
    private bool airborne;

    private float userDistance, targetUserDistance, smoothedDistance, distVel;
    private float lastLookTime = -100f;
    private bool lookActive;
    private float flickAccum;
    private bool switchLatched;

    private float lockBlend;
    private float yawVel, pitchVel;
    private bool recentering;
    private float recenterYaw;

    private Vector3 focusOffset, focusVel;
    private float containmentExtra, containmentVel;

    private LockOnTarget nearestThreat;
    private float nextCombatCheck, combatTimer;
    private bool inCombat;

    private float nextProbe, tightRaw, tightness, tightVel;
    private bool tightLatched;

    private float dodgeTimer, staggerTimer;
    private float fovPunch, fovPunchVel;

    // ------------------------------------------------------------------ public API
    public event Action<CameraStateId, CameraStateId> StateChanged;

    public CameraStateId CurrentState { get { return currentState; } }
    public bool IsLockedOn { get { return lockOn != null && lockOn.IsLocked; } }
    public LockOnTarget LockedTarget { get { return lockOn != null ? lockOn.Current : null; } }
    public CameraCollisionExtension Collision { get { return collision; } }

    /// <summary>Call when the hero starts a dodge / roll. Freezes auto-align for the duration and adds a tiny FOV kick.</summary>
    public void NotifyDodge(float duration = 0.45f)
    {
        dodgeTimer = Mathf.Max(dodgeTimer, duration);
        fovPunch = Mathf.Max(fovPunch, dodgeFovPunch);
    }

    /// <summary>Call when the hero takes damage. damage01 = damage / max health. Shakes, kicks and punches the FOV.</summary>
    public void NotifyPlayerHit(float damage01, Vector3 sourceWorldPosition)
    {
        float k = Mathf.Clamp01(damage01);
        if (shake != null)
        {
            shake.ShakeFromDamage(k);
            if (hero != null)
            {
                Vector3 away = Flat(hero.position - sourceWorldPosition);
                if (away.sqrMagnitude > 0.01f) shake.Kick(away, 0.08f + 0.12f * k);
            }
        }
        fovPunch = Mathf.Min(fovPunch, -hitFovPunch * Mathf.Clamp01(k + 0.3f));
    }

    /// <summary>Call when the hero is in hit-stun. The camera backs off a little and leans toward the attacker.</summary>
    public void NotifyPlayerStaggered(float duration)
    {
        staggerTimer = Mathf.Max(staggerTimer, duration);
    }

    /// <summary>Call after teleporting / respawning the hero. Large one-frame moves are also detected automatically.</summary>
    public void NotifyHeroTeleported() { OnHeroWarped(); }

    /// <summary>Hold a state regardless of gameplay (cutscenes, execution, scripted moments). ClearForcedState to release.</summary>
    public void ForceState(CameraStateId id) { forcedState = id; }

    public void ClearForcedState() { forcedState = null; }

    /// <summary>Suspend all player camera input (cutscene, menu). Zoom wheel is ignored too.</summary>
    public void SetInputBlocked(bool blocked) { inputBlocked = blocked; }

    public void ReleaseLockOn() { if (lockOn != null) lockOn.Release(); }

    [ContextMenu("Reset State Profiles To Defaults")]
    private void ResetProfilesToDefaults() { profiles = CameraStateProfile.CreateDefaults(); }

    // ------------------------------------------------------------------ lifecycle
    private void Awake()
    {
        cam = GetComponent<CinemachineCamera>();
        orbital = GetComponent<CinemachineOrbitalFollow>();
        composer = GetComponent<CinemachineRotationComposer>();
        if (inputController == null) inputController = GetComponent<CinemachineInputAxisController>();
        shake = GetComponent<CameraShake>();

        lockOn = GetComponent<CameraLockOn>();
        if (lockOn == null) lockOn = gameObject.AddComponent<CameraLockOn>();
        collision = GetComponent<CameraCollisionExtension>();
        if (collision == null) collision = gameObject.AddComponent<CameraCollisionExtension>();

        if (orbital == null || composer == null)
        {
            Debug.LogError("ThirdPersonCameraController needs CinemachineOrbitalFollow and CinemachineRotationComposer on this GameObject.", this);
            enabled = false;
            return;
        }

        EnsureProfiles();
        blender = new CameraProfileBlender();

        GameObject proxy = new GameObject("CameraFocus (runtime)");
        focus = proxy.transform;
    }

    private void OnEnable()
    {
        if (lockOn != null) lockOn.LockChanged += OnLockChanged;
    }

    private void OnDisable()
    {
        if (lockOn != null) lockOn.LockChanged -= OnLockChanged;
        if (inputController != null) inputController.enabled = true; // never leave the player without look input
    }

    private void OnDestroy()
    {
        if (focus != null) Destroy(focus.gameObject);
    }

    private void Start()
    {
        if (lockCursorOnStart) Cursor.lockState = CursorLockMode.Locked;
        TryInitialize();
    }

    private void LateUpdate()
    {
        if (!initialized && !TryInitialize()) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return; // paused: leave the camera exactly where it is

        UpdateHeroMotion(dt);
        HandleInput(dt);
        lockOn.Tick(hero, outputCamera, dt);
        UpdateCombatAwareness(dt);
        UpdateEnvironmentProbe(dt);
        UpdateState(dt);
        DriveAxes(dt);
        DriveRig(dt);
    }

    // ------------------------------------------------------------------ setup
    private bool TryInitialize()
    {
        if (cam == null || orbital == null || composer == null) return false;

        if (hero == null)
        {
            if (playerInput != null) hero = playerInput.transform;
            if (hero == null)
            {
                try
                {
                    GameObject p = GameObject.FindGameObjectWithTag("Player");
                    if (p != null) hero = p.transform;
                }
                catch (UnityException) { /* Player tag not defined */ }
            }
        }
        if (hero == null) return false;

        if (outputCamera == null)
        {
            CinemachineBrain brain = CinemachineCore.FindPotentialTargetBrain(cam);
            if (brain != null) outputCamera = brain.OutputCamera;
            if (outputCamera == null) outputCamera = Camera.main;
        }

        BindActions();

        cc = hero.GetComponent<CharacterController>();
        playerDamageable = hero.GetComponentInParent<IDamageable>();
        if (playerDamageable == null) playerDamageable = hero.GetComponentInChildren<IDamageable>();

        // Follow the hero, look at the runtime focus proxy.
        CameraTarget t = cam.Target;
        t.TrackingTarget = hero;
        t.LookAtTarget = focus;
        t.CustomLookAtTarget = true;
        cam.Target = t;

        CameraStateProfile start = GetProfile(CameraStateId.Exploration);
        blender.Snap(start);
        currentState = CameraStateId.Exploration;
        userDistance = targetUserDistance = Mathf.Clamp(start.distance, minDistance, maxDistance);
        smoothedDistance = start.distance;

        lastHeroPos = hero.position;
        moveDir = Flat(hero.forward).sqrMagnitude > 0.01f ? Flat(hero.forward).normalized : Vector3.forward;
        focus.position = hero.position + Vector3.up * start.lookHeight;

        orbital.HorizontalAxis.Wrap = true;
        orbital.HorizontalAxis.Range = new Vector2(-180f, 180f);
        orbital.VerticalAxis.Wrap = false;
        orbital.HorizontalAxis.Value = WrapAngle(hero.eulerAngles.y); // start behind the hero
        orbital.VerticalAxis.Value = start.pitch;

        // Yaw logic assumes world-space binding (camera yaw independent of hero rotation).
        if (orbital.TrackerSettings.BindingMode.ToString() != "WorldSpace")
            Debug.LogWarning("ThirdPersonCameraController: set OrbitalFollow Binding Mode to World Space (yaw logic assumes it).", this);

        cam.PreviousStateIsValid = false;
        initialized = true;
        return true;
    }

    private void BindActions()
    {
        if (playerInput == null) playerInput = FindFirstObjectByType<PlayerInput>();
        if (playerInput == null || playerInput.actions == null) return;
        InputActionAsset a = playerInput.actions;
        lookAction = Find(a, lookActionPath);
        zoomAction = Find(a, zoomActionName);
        lockAction = Find(a, lockOnActionName);
        switchAction = Find(a, switchTargetActionName);
    }

    private static InputAction Find(InputActionAsset asset, string name)
    {
        return string.IsNullOrEmpty(name) ? null : asset.FindAction(name, false);
    }

    private void EnsureProfiles()
    {
        bool ok = profiles != null && profiles.Length >= 6;
        if (ok)
        {
            foreach (CameraStateId id in Enum.GetValues(typeof(CameraStateId)))
            {
                bool found = false;
                for (int i = 0; i < profiles.Length; i++)
                    if (profiles[i] != null && profiles[i].id == id) { found = true; break; }
                if (!found) { ok = false; break; }
            }
        }
        if (!ok) profiles = CameraStateProfile.CreateDefaults();
    }

    private CameraStateProfile GetProfile(CameraStateId id)
    {
        for (int i = 0; i < profiles.Length; i++)
            if (profiles[i] != null && profiles[i].id == id) return profiles[i];
        return profiles[0];
    }

    // ------------------------------------------------------------------ per-frame inputs and sensing
    private void UpdateHeroMotion(float dt)
    {
        Vector3 pos = hero.position;
        Vector3 delta = pos - lastHeroPos;
        if (delta.sqrMagnitude > teleportDistance * teleportDistance)
        {
            OnHeroWarped();
            delta = Vector3.zero;
        }
        lastHeroPos = pos;

        Vector3 vel = cc != null ? cc.velocity : delta / dt;
        Vector3 flatVel = Flat(vel);
        speed = flatVel.magnitude;
        if (speed > 0.4f)
        {
            Vector3 d = flatVel / speed;
            moveDir = Vector3.Slerp(moveDir, d, 1f - Mathf.Exp(-12f * dt));
            moveDir = Flat(moveDir);
            moveDir = moveDir.sqrMagnitude > 1e-4f ? moveDir.normalized : d;
        }

        float s01 = Mathf.Clamp01(Mathf.InverseLerp(walkSpeedReference, sprintSpeedReference, speed));
        speed01 = Mathf.SmoothDamp(speed01, s01, ref speed01Vel, 0.25f, Mathf.Infinity, dt);

        bool grounded = cc == null || cc.isGrounded;
        timeSinceGrounded = grounded ? 0f : timeSinceGrounded + dt;
        airborne = timeSinceGrounded > 0.15f; // grace: isGrounded flickers on stairs and slopes
        airBlend = Mathf.SmoothDamp(airBlend, airborne ? 1f : 0f, ref airVel, 0.2f, Mathf.Infinity, dt);

        playerDead = playerDamageable != null && playerDamageable.IsDead;
        if (playerDead && lockOn.IsLocked) lockOn.Release();

        if (dodgeTimer > 0f) dodgeTimer -= dt;
        if (staggerTimer > 0f) staggerTimer -= dt;
        fovPunch = Mathf.SmoothDamp(fovPunch, 0f, ref fovPunchVel, 0.25f, Mathf.Infinity, dt);
    }

    private void HandleInput(float dt)
    {
        // Zoom (works in every state, scaled per state by zoomInfluence).
        if (!inputBlocked)
        {
            float zoom = ReadZoom();
            if (Mathf.Abs(zoom) > 0.001f)
                targetUserDistance = Mathf.Clamp(targetUserDistance - zoom * zoomSpeed, minDistance, maxDistance);
        }
        userDistance = Mathf.Lerp(userDistance, targetUserDistance, 1f - Mathf.Exp(-zoomLerpSpeed * dt)); // framerate-independent lerp

        Vector2 look = ReadLook();
        lookActive = look.sqrMagnitude > 1e-4f;
        if (lookActive && !lockOn.IsLocked) lastLookTime = Time.time;

        if (inputBlocked || playerDead) return;

        if (LockPressed())
        {
            if (lockOn.IsLocked) lockOn.Release();
            else if (!lockOn.TryAcquire(hero, outputCamera)) BeginRecenter(); // Souls convention: lock with no target recenters behind you
            flickAccum = 0f;
        }
        else if (lockOn.IsLocked)
        {
            int dir = ReadSwitchDirection(dt);
            if (dir != 0) lockOn.SwitchTarget(dir, hero, outputCamera);
        }
        else
        {
            flickAccum = 0f;
            switchLatched = false;
        }
    }

    private Vector2 ReadLook()
    {
        if (lookAction != null)
        {
            try { return lookAction.ReadValue<Vector2>(); }
            catch (InvalidOperationException) { lookAction = null; }
        }
        Vector2 v = Vector2.zero;
        if (Mouse.current != null) v += Mouse.current.delta.ReadValue() * 0.1f;
        if (Gamepad.current != null) v += Gamepad.current.rightStick.ReadValue();
        return v;
    }

    private float ReadZoom()
    {
        float y = 0f;
        if (zoomAction != null)
        {
            try { y = zoomAction.ReadValue<Vector2>().y; }
            catch (InvalidOperationException) { zoomAction = null; }
        }
        else if (useFallbackInput && Mouse.current != null)
        {
            y = Mouse.current.scroll.ReadValue().y;
        }
        if (Mathf.Abs(y) > 5f) y /= 120f; // some platforms report 120 units per wheel notch

        if (gamepadZoomWithDpad && Gamepad.current != null)
        {
            if (Gamepad.current.dpad.up.wasPressedThisFrame) y += 1f;
            if (Gamepad.current.dpad.down.wasPressedThisFrame) y -= 1f;
        }
        return y;
    }

    private bool LockPressed()
    {
        if (lockAction != null && lockAction.WasPressedThisFrame()) return true;
        if (!useFallbackInput) return false;
        if (Mouse.current != null && Mouse.current.middleButton.wasPressedThisFrame) return true;
        if (Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame) return true;
        if (Gamepad.current != null && Gamepad.current.rightStickButton.wasPressedThisFrame) return true;
        return false;
    }

    private int ReadSwitchDirection(float dt)
    {
        // Keyboard keys (optional).
        if (Keyboard.current != null)
        {
            if (switchRightKey != Key.None && Keyboard.current[switchRightKey].wasPressedThisFrame) return 1;
            if (switchLeftKey != Key.None && Keyboard.current[switchLeftKey].wasPressedThisFrame) return -1;
        }

        // Action or stick: edge-triggered so one flick = one switch.
        float axis = 0f;
        if (switchAction != null)
        {
            try
            {
                axis = switchAction.expectedControlType == nameof(Vector2)
                    ? switchAction.ReadValue<Vector2>().x
                    : switchAction.ReadValue<float>();
            }
            catch (InvalidOperationException) { switchAction = null; }
        }
        if (useFallbackInput && Gamepad.current != null)
        {
            float sx = Gamepad.current.rightStick.ReadValue().x;
            if (Mathf.Abs(sx) > Mathf.Abs(axis)) axis = sx;
        }
        if (Mathf.Abs(axis) > 0.75f && !switchLatched) { switchLatched = true; return axis > 0f ? 1 : -1; }
        if (Mathf.Abs(axis) < 0.35f) switchLatched = false;

        // Mouse flick: leaky accumulator so it works at any framerate.
        if (useFallbackInput && Mouse.current != null)
        {
            flickAccum += Mouse.current.delta.ReadValue().x;
            flickAccum *= Mathf.Exp(-10f * dt);
            if (Mathf.Abs(flickAccum) > mouseFlickThreshold)
            {
                int dir = flickAccum > 0f ? 1 : -1;
                flickAccum = 0f;
                return dir;
            }
        }
        return 0;
    }

    private void UpdateCombatAwareness(float dt)
    {
        if (Time.unscaledTime >= nextCombatCheck)
        {
            nextCombatCheck = Time.unscaledTime + 0.2f;
            nearestThreat = lockOn.FindNearestThreat(hero.position, inCombat ? combatExitRadius : combatEnterRadius);
            if (nearestThreat != null) combatTimer = combatGraceSeconds;
        }
        if (combatTimer > 0f) combatTimer -= dt;
        inCombat = combatTimer > 0f;
        if (!inCombat) nearestThreat = null;
    }

    // Eight horizontal probes + one ceiling probe -> "how enclosed is the hero?" (0 open .. 1 corridor).
    private void UpdateEnvironmentProbe(float dt)
    {
        if (Time.unscaledTime >= nextProbe)
        {
            nextProbe = Time.unscaledTime + probeInterval;
            LayerMask mask = collision.CollisionMask;
            Vector3 o = hero.position + Vector3.up * 1.1f;

            float sum = 0f;
            for (int i = 0; i < 8; i++)
            {
                float a = i * 45f * Mathf.Deg2Rad;
                Vector3 d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                RaycastHit h;
                sum += Physics.Raycast(o, d, out h, tightProbeRadius, mask, QueryTriggerInteraction.Ignore) ? h.distance : tightProbeRadius;
            }
            float openness = sum / (8f * tightProbeRadius);

            RaycastHit up;
            float ceilingHeight = Physics.Raycast(hero.position + Vector3.up * 1.6f, Vector3.up, out up, ceilingProbe, mask, QueryTriggerInteraction.Ignore)
                ? 1.6f + up.distance
                : 1.6f + ceilingProbe;

            float enclosed = Mathf.Clamp01(Mathf.InverseLerp(tightOpennessOpen, tightOpennessClosed, openness));
            float low = Mathf.Clamp01(Mathf.InverseLerp(tightCeilingFree, tightCeilingLow, ceilingHeight)) * 0.85f;
            tightRaw = Mathf.Max(enclosed, low);
        }

        tightness = Mathf.SmoothDamp(tightness, tightRaw, ref tightVel, 0.5f, Mathf.Infinity, dt);
        if (!tightLatched && tightness > tightEnter) tightLatched = true;
        else if (tightLatched && tightness < tightExit) tightLatched = false;
    }

    // ------------------------------------------------------------------ state machine
    private CameraStateId ChooseState()
    {
        if (forcedState.HasValue) return forcedState.Value;
        if (playerDead) return CameraStateId.Death;
        if (lockOn.IsLocked)
        {
            bool boss = lockOn.Current != null ? lockOn.Current.IsBoss : lastLockWasBoss;
            return boss ? CameraStateId.LockOnBoss : CameraStateId.LockOnNormal;
        }
        if (tightLatched) return CameraStateId.TightSpace;
        if (inCombat) return CameraStateId.CombatFree;
        return CameraStateId.Exploration;
    }

    private void UpdateState(float dt)
    {
        CameraStateId desired = ChooseState();
        if (desired != currentState)
        {
            CameraStateId prev = currentState;
            currentState = desired;
            if (StateChanged != null) StateChanged(prev, desired);
        }
        blender.Step(GetProfile(currentState), dt);

        if (lockOn.IsLocked) lockBlend = Mathf.MoveTowards(lockBlend, 1f, dt / lockBlendTime);
        else lockBlend = 0f;
    }

    private void OnLockChanged(LockOnTarget prev, LockOnTarget next)
    {
        lockYawOffset = 0f;
        lockPitchOffset = 0f;
        recentering = false;
        if (next == null) return;
        lastLockWasBoss = next.IsBoss;
        if (prev == null)
        {
            yawVel = 0f;
            pitchVel = 0f;
            lockBlend = 0f;
        }
        else
        {
            lockBlend = Mathf.Min(lockBlend, 0.25f); // slower, softer swing onto the new target
        }
    }

    private void BeginRecenter()
    {
        recentering = true;
        recenterYaw = WrapAngle(hero.eulerAngles.y);
        yawVel = 0f;
        pitchVel = 0f;
    }

    private void OnHeroWarped()
    {
        if (cam != null) cam.PreviousStateIsValid = false;
        if (collision != null) collision.ResetState();
        if (lockOn != null && lockOn.IsLocked) lockOn.Release();
        if (hero != null) lastHeroPos = hero.position;
        focusOffset = Vector3.zero;
        focusVel = Vector3.zero;
        distVel = 0f;
        containmentExtra = 0f;
        containmentVel = 0f;
    }

    // ------------------------------------------------------------------ yaw / pitch
    private void DriveAxes(float dt)
    {
        CameraStateProfile v = blender.Value;
        orbital.VerticalAxis.Range = new Vector2(v.pitchMin, v.pitchMax);

        bool locked = lockOn.IsLocked && !playerDead;
        bool freeInput = !locked && !playerDead && !inputBlocked;
        if (inputController != null && inputController.enabled != freeInput) inputController.enabled = freeInput;

        if (locked) DriveLockedAxes(dt, v);
        else DriveFreeAxes(dt, v);

        orbital.VerticalAxis.Value = Mathf.Clamp(orbital.VerticalAxis.Value, v.pitchMin, v.pitchMax);
    }

    private void DriveFreeAxes(float dt, CameraStateProfile v)
    {
        float yaw = orbital.HorizontalAxis.Value;
        float pitch = orbital.VerticalAxis.Value;
        float sinceLook = Time.time - lastLookTime;

        if (playerDead)
        {
            // Slow cinematic drift, no input.
            yaw += deathOrbitDegPerSecond * dt;
            pitch = Mathf.SmoothDamp(pitch, v.pitch, ref pitchVel, 1.2f, Mathf.Infinity, dt);
        }
        else if (recentering)
        {
            if (lookActive) recentering = false; // the player always wins
            else
            {
                yaw = Mathf.SmoothDampAngle(yaw, recenterYaw, ref yawVel, 0.22f, 720f, dt);
                pitch = Mathf.SmoothDamp(pitch, v.pitch, ref pitchVel, 0.25f, Mathf.Infinity, dt);
                if (Mathf.Abs(Mathf.DeltaAngle(yaw, recenterYaw)) < 1f) recentering = false;
            }
        }
        else
        {
            yawVel = 0f;
            pitchVel = 0f;
            bool suppress = lookActive || dodgeTimer > 0f || staggerTimer > 0f || inputBlocked;
            if (!suppress && v.autoAlign > 0.01f && sinceLook > autoAlignDelay)
            {
                if (speed > autoAlignMinSpeed)
                {
                    // Align toward the travel direction. Weight fades to 0 as you run TOWARD the camera,
                    // so reversing direction never spins the camera around.
                    float heading = Mathf.Atan2(moveDir.x, moveDir.z) * Mathf.Rad2Deg;
                    float diff = Mathf.Abs(Mathf.DeltaAngle(yaw, heading));
                    float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(autoAlignFullAngle, autoAlignZeroAngle, diff));
                    float speedW = Mathf.Clamp01(Mathf.InverseLerp(autoAlignMinSpeed, autoAlignMinSpeed + 2f, speed));
                    AlignYaw(ref yaw, heading, autoAlignStrength * w * speedW * v.autoAlign, autoAlignMaxDegPerSecond, dt);

                    if (autoPitchRecenter && sinceLook > pitchRecenterDelay)
                        pitch += (v.pitch - pitch) * (1f - Mathf.Exp(-pitchRecenterStrength * v.autoAlign * dt));
                }
                else if (idleAlignToFacing && sinceLook > idleAlignDelay)
                {
                    AlignYaw(ref yaw, hero.eulerAngles.y, idleAlignStrength * v.autoAlign, 25f, dt);
                }
            }
        }

        orbital.HorizontalAxis.Value = WrapAngle(yaw);
        orbital.VerticalAxis.Value = pitch;
    }

    // Exponential approach with a degrees-per-second cap. Frame-rate independent.
    private static void AlignYaw(ref float yaw, float heading, float strength, float maxDegPerSecond, float dt)
    {
        float diff = Mathf.DeltaAngle(yaw, heading);
        float step = diff * (1f - Mathf.Exp(-strength * dt));
        float cap = maxDegPerSecond * dt;
        yaw += Mathf.Clamp(step, -cap, cap);
    }

    private void DriveLockedAxes(float dt, CameraStateProfile v)
    {
        Vector3 heroPos = hero.position;
        Vector3 aim = lockOn.FocusPosition;
        Vector3 flat = Flat(aim - heroPos);
        float flatDist = flat.magnitude;

        // Yaw: put the camera on the line target -> hero (camera behind hero, looking at target).
        // OrbitalFollow world-space: camera sits at hero - (sin(yaw), 0, cos(yaw)) * r, so yaw = atan2(dx, dz) of hero->target.
        if (flatDist > 0.45f) // closer than this the direction is unstable: hold yaw
        {
            float desiredYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg + lockShoulderYaw + lockYawOffset;
            float yawTime = Mathf.Lerp(lockAcquireYawTime, lockYawTime, lockBlend);
            float maxSpeed = Mathf.Lerp(lockAcquireMaxYawSpeed, lockMaxYawSpeed, lockBlend);
            float next = Mathf.SmoothDampAngle(orbital.HorizontalAxis.Value, desiredYaw, ref yawVel, yawTime, maxSpeed, dt);
            orbital.HorizontalAxis.Value = WrapAngle(next);
        }

        // Pitch: target above you -> camera lowers to look up; tall target -> camera rises to show its head.
        float heightDelta = aim.y - (heroPos.y + v.lookHeight);
        float elevation = Mathf.Atan2(heightDelta, Mathf.Max(flatDist, 1.5f)) * Mathf.Rad2Deg;
        float desiredPitch = v.pitch - elevation * lockPitchFollow;
        desiredPitch += Mathf.Max(0f, lockOn.TargetHeight - 2f) * pitchPerExtraMeter;
        desiredPitch = Mathf.Clamp(desiredPitch + lockPitchOffset, v.pitchMin, v.pitchMax);
        orbital.VerticalAxis.Value = Mathf.SmoothDamp(orbital.VerticalAxis.Value, desiredPitch, ref pitchVel, lockPitchTime, Mathf.Infinity, dt);
    }

    // ------------------------------------------------------------------ apply to Cinemachine
    private void DriveRig(float dt)
    {
        CameraStateProfile v = blender.Value;
        bool locked = lockOn.IsLocked && !playerDead;
        Vector3 heroPos = hero.position;
        Vector3 baseLook = heroPos + Vector3.up * v.lookHeight;

        // ---- distance: state distance x zoom, plus lock-on adaptations
        float exploreDist = Mathf.Max(0.5f, GetProfile(CameraStateId.Exploration).distance);
        float zoomFactor = Mathf.Lerp(1f, userDistance / exploreDist, v.zoomInfluence);
        float dist = v.distance * zoomFactor;

        Vector3 desiredOffset = Vector3.zero;
        float focusSmooth = 0.15f;

        if (locked)
        {
            Vector3 aim = lockOn.FocusPosition;
            float flatDist = Flat(aim - heroPos).magnitude;

            // Bigger target => further back. Further target => further back (keeps both on screen).
            float sizeExtra = Mathf.Max(0f, lockOn.TargetHeight - 1.8f) * sizeDistancePerMeter
                            + Mathf.Max(0f, lockOn.TargetRadius - 0.6f) * 0.8f;
            float sepExtra = Mathf.Clamp(flatDist - separationStart, 0f, 10f) * separationDistancePerMeter;
            float staggerExtra = staggerTimer > 0f ? staggerPullBack : 0f;
            float contain = UpdateContainment(dt, aim, heroPos + Vector3.up * 1.6f);

            float extra = Mathf.Min(sizeExtra + sepExtra + staggerExtra + contain, maxLockExtraDistance);
            dist = (dist + extra) * Mathf.Lerp(1f, tightLockDistanceScale, tightness);

            // Look point between hero and target. Bias toward the target (more while staggered: show the attacker).
            float bias = Mathf.Clamp01(v.lockFocusBias + (staggerTimer > 0f ? staggerFocusBoost : 0f));
            desiredOffset = (aim - baseLook) * bias;

            int crowd;
            Vector3 centroid = lockOn.GetCrowdCentroid(heroPos, crowdRadius, lockOn.Current, out crowd);
            if (crowd > 0) desiredOffset += Vector3.ClampMagnitude(Flat(centroid - baseLook) * crowdBias, 1.5f);

            focusSmooth = Mathf.Lerp(focusSmoothSwitch, focusSmoothSteady, lockBlend);
        }
        else
        {
            containmentExtra = Mathf.SmoothDamp(containmentExtra, 0f, ref containmentVel, containmentShrinkTime, Mathf.Infinity, dt);

            if (nearestThreat != null)
            {
                float tb = v.threatBias + (staggerTimer > 0f ? 0.1f : 0f);
                if (tb > 0.001f)
                {
                    Vector3 to = nearestThreat.AimPosition - baseLook;
                    to.y *= 0.5f;
                    desiredOffset = Vector3.ClampMagnitude(to * tb, threatMaxOffset);
                }
            }
            // Leading room: look slightly ahead of where the hero is running.
            desiredOffset += moveDir * (speed01 * lookaheadMeters);
        }

        dist = Mathf.Clamp(dist, absoluteMinRadius, hardMaxDistance);
        smoothedDistance = Mathf.SmoothDamp(smoothedDistance, dist, ref distVel, distanceSmoothTime, Mathf.Infinity, dt);
        orbital.Radius = smoothedDistance;
        orbital.TargetOffset = new Vector3(0f, v.pivotHeight, 0f);

        // ---- follow damping (raised vertically in the air)
        Vector3 fd = v.followDamping;
        fd.y = Mathf.Lerp(fd.y, Mathf.Max(fd.y, airVerticalDamping), airBlend);
        orbital.TrackerSettings.PositionDamping = fd;

        // ---- aim composition
        composer.Damping = v.aimDamping;
        composer.Composition.ScreenPosition = v.screenPosition;
        composer.TargetOffset = Vector3.zero; // all offsets live in the focus proxy

        // ---- lens
        float fov = v.fov + sprintFovBoost * speed01 * (locked ? 0.3f : 1f) + fovPunch;
        cam.Lens.FieldOfView = fov;

        // ---- focus proxy: hero look point is exact; only the extra offset is smoothed
        focusOffset = Vector3.SmoothDamp(focusOffset, desiredOffset, ref focusVel, focusSmooth, Mathf.Infinity, dt);
        focus.position = baseLook + focusOffset;

        // ---- collision settings
        collision.SetPivotHeight(v.pivotHeight);
        collision.SetIgnoreRoots(hero, lockOn.Current != null ? lockOn.Current.transform : null);
    }

    // Pulls the camera back when hero or target would leave the viewport margin. Grows fast, shrinks slowly (no pumping).
    private float UpdateContainment(float dt, Vector3 aim, Vector3 heroHead)
    {
        float overflow = 0f;
        if (outputCamera != null)
            overflow = Mathf.Max(ViewportOverflow(aim), ViewportOverflow(heroHead));

        float target = Mathf.Clamp01(overflow) * containmentMaxExtra * lockBlend; // ignore the transient swing right after acquiring
        float time = target > containmentExtra ? containmentGrowTime : containmentShrinkTime;
        containmentExtra = Mathf.SmoothDamp(containmentExtra, target, ref containmentVel, time, Mathf.Infinity, dt);
        return containmentExtra;
    }

    private float ViewportOverflow(Vector3 world)
    {
        Vector3 vp = outputCamera.WorldToViewportPoint(world);
        if (vp.z <= 0.05f) return 1f; // behind the lens
        float mx = Mathf.Max(0f, containmentMarginX - vp.x, vp.x - (1f - containmentMarginX)) / containmentMarginX;
        float my = Mathf.Max(0f, containmentMarginY - vp.y, vp.y - (1f - containmentMarginY)) / containmentMarginY;
        return Mathf.Max(mx, my);
    }

    // ------------------------------------------------------------------ helpers
    private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    private static float WrapAngle(float a) { return Mathf.Repeat(a + 180f, 360f) - 180f; }

    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || focus == null) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(focus.position, 0.15f);
        if (lockOn != null && lockOn.IsLocked)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(lockOn.FocusPosition, 0.3f);
            if (hero != null) Gizmos.DrawLine(hero.position + Vector3.up, lockOn.FocusPosition);
        }
    }
}