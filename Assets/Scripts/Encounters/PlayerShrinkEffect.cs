using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using PirateGame.Combat;

namespace PirateGame.Encounters
{
    public enum ShrinkRestoreMode
    {
        [Tooltip("Stays small until the encounter explicitly restores the player.")]
        StaySmall,

        [Tooltip("Restores automatically after the Hold time.")]
        RestoreAfterDelay,

        [Tooltip("Stays small until the trap sequence ends.")]
        RestoreWhenEncounterEnds
    }

    /// <summary>
    /// Shrinks the player without touching the Player root or the CharacterController's transform.
    ///
    /// Why not scale the Player root: PlayerMotor.Validate() requires lossyScale == Vector3.one, and
    /// PlayerMotor.Probe() mixes local capsule units into world-space casts, so a scaled root breaks
    /// ground detection. Why not scale the SkinnedMeshRenderer: skinning cancels the renderer's own
    /// transform, so scaling Alpha_Surface has no visual effect.
    ///
    /// So this scales the humanoid Hips bone (the real visual root) and multiplies its local position
    /// by the same factor, which reproduces scaling about the Player root origin - the feet. That
    /// keeps the model planted instead of making it float on the hips pivot. The hips are re-written
    /// in LateUpdate because the Animator overwrites them every frame.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    [DisallowMultipleComponent]
    public sealed class PlayerShrinkEffect : MonoBehaviour
    {
        [Header("Enable")]
        [Tooltip("When off, Play() does nothing. The final phase simply skips shrinking.")]
        [SerializeField] private bool shrinkEnabled = true;

        [Header("Scale")]
        [Tooltip("Final scale as a fraction of normal size. 0.45 means 45% of the original height.")]
        [Range(0.1f, 1f)]
        [SerializeField] private float scaleMultiplier = 0.45f;

        [Tooltip("Seconds to reach the final scale. 0 snaps instantly.")]
        [Min(0f)]
        [SerializeField] private float shrinkDuration = 0.6f;

        [Tooltip("Seconds to return to normal size.")]
        [Min(0f)]
        [SerializeField] private float restoreDuration = 0.8f;

        [Tooltip("Interpolation used for both directions. Defaults to smooth ease in/out.")]
        [SerializeField] private AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("Restore")]
        [SerializeField] private ShrinkRestoreMode restoreMode = ShrinkRestoreMode.RestoreWhenEncounterEnds;

        [Tooltip("Only used by RestoreAfterDelay.")]
        [Min(0f)]
        [SerializeField] private float holdSeconds = 25f;

        [Header("Collision")]
        [Tooltip("Shrink the CharacterController with the model so the hurtbox matches what the player sees. " +
                 "While shrunk, crouch changes are overridden - the capsule is re-asserted every LateUpdate.")]
        [SerializeField] private bool shrinkColliders = true;

        [Header("Visual root")]
        [Tooltip("Leave empty to use the humanoid Hips bone automatically. Only override for a non-humanoid rig.")]
        [SerializeField] private Transform visualRootOverride;

        [Tooltip("Multiplies the hips local position by the scale so the model shrinks toward the feet. " +
                 "Turn off only if the rig's pivot is already at the feet.")]
        [SerializeField] private bool keepFeetPlanted = true;

        [Header("Presentation")]
        [SerializeField] private GameObject shrinkVfxPrefab;
        [SerializeField] private GameObject restoreVfxPrefab;
        [Tooltip("How long spawned shrink effects are kept alive.")]
        [Min(0.1f)]
        [SerializeField] private float vfxLifetime = 3f;

        [SerializeField] private AudioClip shrinkSound;
        [Range(0f, 1f)] [SerializeField] private float shrinkVolume = 1f;
        [SerializeField] private AudioClip restoreSound;
        [Range(0f, 1f)] [SerializeField] private float restoreVolume = 1f;

        [Header("Events")]
        public UnityEvent onShrinkStarted = new UnityEvent();
        public UnityEvent onShrinkFinished = new UnityEvent();
        public UnityEvent onRestored = new UnityEvent();

        private Transform visualRoot;
        private Animator animator;
        private CharacterController capsule;
        private Health health;

        private Vector3 baseHipsScale = Vector3.one;
        private Vector3 animatedHipsPosition;
        private Vector3 lastWrittenPosition;
        private bool rigCaptured;

        private float baseHeight, baseRadius, baseSkinWidth;
        private Vector3 baseCenter;
        private bool colliderCaptured;

        private Coroutine routine;
        private float currentScale = 1f;
        private bool active;
        private bool applied;

        public bool IsShrunk => active || currentScale < 0.999f;
        public float CurrentScale => currentScale;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            capsule = GetComponent<CharacterController>();
            health = GetComponent<Health>();

            if (visualRootOverride != null)
            {
                visualRoot = visualRootOverride;
            }
            else if (animator != null && animator.isHuman)
            {
                visualRoot = animator.GetBoneTransform(HumanBodyBones.Hips);
            }

            if (visualRoot == null)
            {
                Debug.LogWarning(
                    name + ": PlayerShrinkEffect found no humanoid Hips bone. Assign Visual Root Override.",
                    this);
            }
        }

        // ------------------------------------------------------------------ public API

        /// <summary>Begins the shrink. Safe to call repeatedly - a second call is ignored while active.</summary>
        public void Play()
        {
            if (!shrinkEnabled || visualRoot == null)
                return;

            if (active)
                return;

            if (health != null && health.IsDead)
                return;

            active = true;
            onShrinkStarted.Invoke();
            SpawnPresentation(shrinkVfxPrefab, shrinkSound, shrinkVolume);

            if (routine != null)
                StopCoroutine(routine);

            routine = StartCoroutine(BlendTo(scaleMultiplier, shrinkDuration, true));
        }

        /// <summary>Returns the player to normal size. Safe to call when not shrunk.</summary>
        public void RestoreNow()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }

            if (!active && !applied)
            {
                currentScale = 1f;
                return;
            }

            active = false;
            SpawnPresentation(restoreVfxPrefab, restoreSound, restoreVolume);
            routine = StartCoroutine(BlendTo(1f, restoreDuration, false));
        }

        /// <summary>Snaps back to the original size and releases the rig. Used on disable / destroy.</summary>
        public void RestoreImmediate()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }

            active = false;
            currentScale = 1f;

            if (applied)
                ApplyVisual(1f);

            applied = false;
            RestoreCollider();
            rigCaptured = false;
            colliderCaptured = false;
        }

        // ------------------------------------------------------------------ blending

        private IEnumerator BlendTo(float target, float duration, bool shrinking)
        {
            float start = currentScale;
            float elapsed = 0f;

            if (duration <= 0f)
            {
                currentScale = target;
            }
            else
            {
                while (elapsed < duration)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / duration);
                    float eased = easing != null && easing.length > 0 ? easing.Evaluate(t) : t;
                    currentScale = Mathf.LerpUnclamped(start, target, eased);

                    applied = true;
                    yield return null;
                }

                currentScale = target;
            }

            applied = true;
            ApplyVisual(currentScale);

            if (shrinkColliders)
                ApplyCollider(currentScale);

            routine = null;

            if (shrinking)
            {
                onShrinkFinished.Invoke();

                if (restoreMode == ShrinkRestoreMode.RestoreAfterDelay)
                {
                    // Realtime: a hit-stop or pause must not leave the player stuck small.
                    yield return new WaitForSecondsRealtime(Mathf.Max(0f, holdSeconds));
                    RestoreNow();
                }
            }
            else
            {
                // Finished restoring.
                applied = false;
                RestoreCollider();
                rigCaptured = false;
                colliderCaptured = false;
                onRestored.Invoke();
            }
        }

        private void LateUpdate()
        {
            if (!applied)
                return;

            // The Animator rewrites the hips every frame, so the override has to run after it.
            ApplyVisual(currentScale);

            // PlayerMotor.TryCrouch and Step also rewrite these, so keep the hurtbox matching the model.
            if (shrinkColliders)
                ApplyCollider(currentScale);
        }

        // ------------------------------------------------------------------ rig

        private void ApplyVisual(float scale)
        {
            if (visualRoot == null)
                return;

            if (!rigCaptured)
            {
                baseHipsScale = visualRoot.localScale;
                animatedHipsPosition = visualRoot.localPosition;
                lastWrittenPosition = animatedHipsPosition;
                rigCaptured = true;
            }

            Vector3 current = visualRoot.localPosition;

            // If the Animator moved the hips this frame, remember that as the animated baseline.
            // Comparing against our own last write keeps a paused/disabled Animator from drifting.
            if ((current - lastWrittenPosition).sqrMagnitude > 1e-10f)
                animatedHipsPosition = current;

            lastWrittenPosition = keepFeetPlanted
                ? animatedHipsPosition * scale
                : animatedHipsPosition;

            visualRoot.localPosition = lastWrittenPosition;
            visualRoot.localScale = baseHipsScale * scale;
        }

        // ------------------------------------------------------------------ collider

        private void ApplyCollider(float scale)
        {
            if (capsule == null)
                return;

            if (!colliderCaptured)
            {
                baseHeight = capsule.height;
                baseRadius = capsule.radius;
                baseCenter = capsule.center;
                baseSkinWidth = capsule.skinWidth;
                colliderCaptured = true;
            }

            float k = Mathf.Max(0.05f, scale);

            capsule.height = baseHeight * k;
            capsule.radius = baseRadius * k;
            capsule.center = baseCenter * k;
            capsule.skinWidth = baseSkinWidth * k;
        }

        private void RestoreCollider()
        {
            if (capsule == null || !colliderCaptured)
                return;

            capsule.height = baseHeight;
            capsule.radius = baseRadius;
            capsule.center = baseCenter;
            capsule.skinWidth = baseSkinWidth;
            colliderCaptured = false;
        }

        // ------------------------------------------------------------------ presentation

        private void SpawnPresentation(GameObject vfxPrefab, AudioClip clip, float volume)
        {
            if (vfxPrefab != null)
            {
                GameObject effect = Instantiate(vfxPrefab, transform.position, Quaternion.identity);

                foreach (ParticleSystem particles in effect.GetComponentsInChildren<ParticleSystem>(true))
                    particles.Play(true);

                Destroy(effect, Mathf.Max(0.1f, vfxLifetime));
            }

            if (clip != null && volume > 0f)
                AudioSource.PlayClipAtPoint(clip, transform.position, Mathf.Clamp01(volume));
        }

        private void OnDisable()
        {
            RestoreImmediate();
        }

        private void OnDestroy()
        {
            RestoreImmediate();
        }
    }
}
