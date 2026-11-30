using UnityEngine;

public class LockDebug : MonoBehaviour
{
    ThirdPersonCameraController cam;
    bool wasLocked;

    [System.Obsolete]
    void Start() { cam = FindFirstObjectByType<ThirdPersonCameraController>(); }

    void Update()
    {
        if (cam == null) return;

        if (cam.IsLockedOn != wasLocked)
        {
            wasLocked = cam.IsLockedOn;
            Debug.Log(wasLocked ? "Locked on: " + cam.LockedTarget.name : "Lock released");
        }
    }
}