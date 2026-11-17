using System;
using UnityEngine;

/// <summary>
/// Simple objective tracker stored in SaveSystem.Data.objectives.
/// Safe to call from anywhere: if no ObjectiveManager is in the scene, one is created.
/// </summary>
[DefaultExecutionOrder(-200)]
public class ObjectiveManager : MonoBehaviour
{
    static ObjectiveManager instance;
    static bool quitting;

    public static ObjectiveManager Instance
    {
        get
        {
            if (instance == null && !quitting && Application.isPlaying)
            {
                instance = FindAnyObjectByType<ObjectiveManager>();
                if (instance == null) instance = new GameObject("ObjectiveManager").AddComponent<ObjectiveManager>();
            }
            return instance;
        }
    }

    public static event Action<ObjectiveProgress> OnObjectiveChanged; // for UI

    [Tooltip("Off (default, soulslike): progress is saved at the next torch or boss kill; dying or quitting before that loses it.\n" +
             "On: every change saves the WHOLE game right away (coins, XP, quests too), so nothing is ever lost on death.")]
    [SerializeField] bool saveImmediately = false;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("Two ObjectiveManagers in the scene — keeping the first.", this);
            Destroy(this);
            return;
        }
        instance = this;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void OnApplicationQuit() => quitting = true;

    ObjectiveProgress Find(string id) =>
        string.IsNullOrEmpty(id) ? null : SaveSystem.Data.objectives.Find(o => o.id == id);

    ObjectiveProgress GetOrCreate(string id)
    {
        var obj = Find(id);
        if (obj == null)
        {
            obj = new ObjectiveProgress { id = id };
            SaveSystem.Data.objectives.Add(obj);
        }
        return obj;
    }

    public bool IsCompleted(string id) => Find(id)?.completed ?? false;

    public int GetProgress(string id) => Find(id)?.progress ?? 0;

    public void AddProgress(string id, int amount, int required)
    {
        if (string.IsNullOrEmpty(id) || amount <= 0) return;
        required = Mathf.Max(1, required);

        var obj = GetOrCreate(id);
        if (obj.completed) return;

        obj.progress = Mathf.Min(obj.progress + amount, required);
        if (obj.progress >= required) obj.completed = true;

        Changed(obj);
    }

    public void Complete(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        var obj = GetOrCreate(id);
        if (obj.completed) return;
        obj.completed = true;
        Changed(obj);
    }

    void Changed(ObjectiveProgress obj)
    {
        OnObjectiveChanged?.Invoke(obj);
        if (saveImmediately) SaveSystem.RequestSave();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        quitting = false;
        OnObjectiveChanged = null;
    }
}
