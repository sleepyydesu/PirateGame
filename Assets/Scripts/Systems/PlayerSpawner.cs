using PirateGame.PlayerV2;
using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// On the player. When a scene starts, moves the player to the spawn point of the last
/// lit torch — but only if that torch belongs to this scene. Otherwise the player keeps
/// the position it was placed at in the scene.
/// </summary>
[DefaultExecutionOrder(-50)] // before most gameplay Start() calls, after torches registered in OnEnable
public class PlayerSpawner : MonoBehaviour
{
    void Start() => TrySpawnAtCheckpoint();

    public bool TrySpawnAtCheckpoint()
    {
        SaveData data = SaveSystem.Data;

        // First priority: a temporary checkpoint selected from the Load Game menu.
        string selectedId = CheckpointRespawn.ConsumeSelectedCheckpointId();

        if (!string.IsNullOrEmpty(selectedId))
        {
            if (TorchCheckpoint.TryFind(selectedId, out TorchCheckpoint selectedTorch))
            {
                Transform selectedSpawn = selectedTorch.SpawnPoint;
                Teleport(selectedSpawn.position, selectedSpawn.rotation);

                Debug.Log($"[PlayerSpawner] Spawned at selected checkpoint: {selectedId}");
                return true;
            }

            Debug.LogWarning(
                $"[PlayerSpawner] Selected checkpoint '{selectedId}' was not found. " +
                "Falling back to the latest saved checkpoint.");
        }

        // Normal behaviour: Continue, death respawn, and regular scene loading.
        string id = data.lastCheckpointId;

        if (string.IsNullOrEmpty(id))
            return false;

        string scene = data.lastCheckpointScene;

        if (!string.IsNullOrEmpty(scene) && scene != gameObject.scene.name)
            return false;

        if (!TorchCheckpoint.TryFind(id, out TorchCheckpoint torch))
        {
            Debug.LogWarning(
                $"[PlayerSpawner] Last checkpoint '{id}' not found in scene " +
                $"'{gameObject.scene.name}'. Using the scene start position.", this);

            return false;
        }

        Transform spawn = torch.SpawnPoint;
        Teleport(spawn.position, spawn.rotation);

        return true;
    }

    /// <summary>Moves the player safely and tells the cameras so they cut instead of swooping.</summary>
    public void Teleport(Vector3 position, Quaternion rotation)
    {
        Vector3 delta = position - transform.position;

        var cc = GetComponent<CharacterController>();
        bool ccWasEnabled = cc != null && cc.enabled;
        if (cc != null) cc.enabled = false; // the CharacterController overrides direct position writes
        transform.SetPositionAndRotation(position, rotation);
        if (cc != null) cc.enabled = ccWasEnabled;
        Physics.SyncTransforms();

        var motor = GetComponent<PlayerMotor>();
        if (motor != null) motor.ResetMotion(); // no leftover fall speed / knockback

        // Cinemachine 3: every camera following this transform snaps by the same offset.
        CinemachineCore.OnTargetObjectWarped(transform, delta);

        foreach (var cam in FindObjectsByType<ThirdPersonCameraController>())
            cam.NotifyHeroTeleported();
    }
}
