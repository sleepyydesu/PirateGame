using UnityEngine;

namespace PirateGame.Progression
{
    /// <summary>
    /// Celebratory feedback for a level-up: a burst of particles around the player plus an
    /// optional chime.
    ///
    /// It listens to <see cref="PlayerProgression.LevelUp"/>, so it also covers XP payouts that
    /// cross two thresholds at once - a big reward fires it once per level gained, which is the
    /// behaviour the level curve was designed around.
    ///
    /// The effect is parented to the player so the aura travels with them: Hovl's auras simulate
    /// in local space, which means a child emitter follows the character while an unparented one
    /// is left hanging in the air. The player root is unit-scaled, so parenting costs no
    /// distortion. Its looping systems are switched to one-shot on the instance, otherwise the
    /// aura would only ever end by the object being destroyed mid-particle.
    ///
    /// The sound is played through a dedicated 2D source so it never depends on the player's
    /// footstep or voice emitters.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerLevelUpPresenter : MonoBehaviour
    {
        [Header("Source")]
        [Tooltip("Left empty, the PlayerProgression on this object is used.")]
        [SerializeField] private PlayerProgression playerProgression;

        [Header("Visual")]
        [Tooltip("Particle prefab spawned on the player each time a level is gained.")]
        [SerializeField] private ParticleSystem levelUpEffectPrefab;

        [Tooltip("Offset in the player's local space. Kept near chest height.")]
        [SerializeField] private Vector3 localSpawnOffset = new Vector3(0f, 1.1f, 0f);

        [SerializeField, Min(0.1f)] private float destroyAfterSeconds = 5f;

        [Header("Sound")]
        [Tooltip("Optional. Left empty, the level-up is silent.")]
        [SerializeField] private AudioClip levelUpSound;
        [SerializeField] private bool playSound = true;
        [SerializeField, Range(0f, 1f)] private float soundVolume = 0.85f;

        private AudioSource soundSource;

        private void OnEnable()
        {
            if (playerProgression == null)
                playerProgression = GetComponent<PlayerProgression>();

            if (playerProgression == null)
            {
                Debug.LogError($"Assign a {nameof(PlayerProgression)} to {nameof(PlayerLevelUpPresenter)}.", this);
                return;
            }

            playerProgression.LevelUp += HandleLevelUp;
        }

        private void OnDisable()
        {
            if (playerProgression != null)
                playerProgression.LevelUp -= HandleLevelUp;
        }

        private void HandleLevelUp(int newLevel)
        {
            SpawnEffect();
            PlaySound();
        }

        private void SpawnEffect()
        {
            if (levelUpEffectPrefab == null)
            {
                Debug.LogWarning($"No level-up ParticleSystem prefab is assigned on '{name}'.", this);
                return;
            }

            // Parented to this transform (the player) so the aura travels with the character.
            ParticleSystem effect = Instantiate(levelUpEffectPrefab, transform, false);
            effect.transform.localPosition = localSpawnOffset;
            effect.transform.localRotation = Quaternion.identity;

            // The prefab's systems loop forever; one cycle reads as a level-up flourish and lets
            // the live particles fade on their own instead of vanishing when the object is destroyed.
            foreach (ParticleSystem system in effect.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = system.main;
                main.loop = false;
            }

            effect.Play(true);
            Destroy(effect.gameObject, destroyAfterSeconds);
        }

        private void PlaySound()
        {
            if (!playSound || levelUpSound == null)
                return;

            if (soundSource == null)
            {
                soundSource = gameObject.AddComponent<AudioSource>();
                soundSource.playOnAwake = false;
                soundSource.spatialBlend = 0f;
                soundSource.loop = false;
                soundSource.dopplerLevel = 0f;
            }

            soundSource.PlayOneShot(levelUpSound, soundVolume);
        }
    }
}
