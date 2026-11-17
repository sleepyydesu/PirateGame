using System;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Newtonsoft.Json.Linq;

// Commits the scene and the Island1 TerrainData to disk.
public static class SaveIsland
{
    public static string Execute(JObject args)
    {
        StringBuilder sb = new StringBuilder();

        Terrain T = null;
        foreach (Terrain t in UnityEngine.Object.FindObjectsOfType<Terrain>()) if (t.name == "Island1") T = t;
        if (T != null)
        {
            EditorUtility.SetDirty(T.terrainData);
            EditorUtility.SetDirty(T);
        }

        var scene = EditorSceneManager.GetActiveScene();
        bool saved = EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        sb.AppendLine("scene saved=" + saved + " (" + scene.name + ")");
        if (T != null)
        {
            float h = T.SampleHeight(new Vector3(2178.7f, 0f, 1001.4f));
            sb.AppendLine("after save: terrain@seal=" + h.ToString("F3") + " (expect ~11.03)");
        }
        return sb.ToString();
    }
}
