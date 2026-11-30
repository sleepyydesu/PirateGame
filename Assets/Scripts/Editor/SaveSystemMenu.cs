using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Editor helpers for testing the save system.</summary>
public static class SaveSystemMenu
{
    [MenuItem("Tools/Pirate Game/Save/Delete Save")]
    static void DeleteSave()
    {
        if (!EditorUtility.DisplayDialog("Delete save", $"Delete\n{SaveSystem.FilePath}\nand its backup?", "Delete", "Cancel"))
            return;
        SaveSystem.DeleteSave();
        Debug.Log("[SaveSystem] Save deleted.");
    }

    [MenuItem("Tools/Pirate Game/Save/Open Save Folder")]
    static void OpenFolder() => EditorUtility.RevealInFinder(SaveSystem.FilePath);

    [MenuItem("Tools/Pirate Game/Save/Log Save Contents")]
    static void LogContents()
    {
        string path = SaveSystem.FilePath;
        Debug.Log(File.Exists(path) ? File.ReadAllText(path) : $"No save at {path}");
    }

    [MenuItem("Tools/Pirate Game/Save/Save Now", true)]
    static bool SaveNowValidate() => Application.isPlaying;

    [MenuItem("Tools/Pirate Game/Save/Save Now")]
    static void SaveNow() => Debug.Log(SaveSystem.Save() ? "[SaveSystem] Saved." : "[SaveSystem] Save failed.");
}
