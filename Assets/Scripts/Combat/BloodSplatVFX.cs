using UnityEngine;
using PirateGame.Combat;

[RequireComponent(typeof(Health))]
public class BloodSplatVFX : MonoBehaviour
{
    /// <summary>Global switch driven by the settings menu. Off = no splatter is spawned.</summary>
    public static bool Enabled = true;

    [SerializeField] GameObject bloodSplatPrefab;
    [SerializeField] float vfxLifeTime = 2f;
    [SerializeField] private CameraShake cameraShake;

    Health health;

    void Awake()
    {
        health = GetComponent<Health>();
    }

    void OnEnable()
    {
        health.OnDamaged += HandleDamaged;
    }

    void OnDisable()
    {
        health.OnDamaged -= HandleDamaged;
    }

    void HandleDamaged(DamageInfo info)
    {
        if (!Enabled)
        {
            return;
        }
        if (health.IsDead)
        {
            return;
        }
        if (bloodSplatPrefab == null)
        {
            return;
        }

        if (cameraShake != null)
        {
            cameraShake.Shake();
        }

        Vector3 spawnPosition = info.HitPoint != Vector3.zero ? info.HitPoint : transform.position + Vector3.up * 1.2f;

        GameObject vfx = Instantiate(bloodSplatPrefab, spawnPosition, Quaternion.identity);
        Destroy(vfx, vfxLifeTime);
    }
}
