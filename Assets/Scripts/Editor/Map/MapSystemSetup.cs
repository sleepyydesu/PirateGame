#if UNITY_EDITOR
using System;
using System.Linq;
using PirateGame.PlayerV2;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class MapSystemSetup
{
    private const string ScenePath = "Assets/Scenes/Island1.unity";
    private const string RenderTexturePath = "Assets/Art/UI/PirateMap_RT.renderTexture";

    [MenuItem("Tools/Pirate Game/Configure Island 1 Map Tracking")]
    private static void ConfigureFromMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        ConfigureIsland1();
    }

    public static void ConfigureIsland1()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        IllustratedWorldMapController worldMap = FindSingle<IllustratedWorldMapController>();
        PlayerMotor playerMotor = FindSingle<PlayerMotor>();
        RawImage mapImage = FindSingle<RawImage>(image => image.name == "MapTexture");
        Camera mapCamera = FindSingle<Camera>(camera => camera.name.StartsWith("WorldFollowCamera", StringComparison.Ordinal));
        RectTransform marker = mapImage.transform.parent.Find("PlayerMarker") as RectTransform;
        RenderTexture liveMapTexture = AssetDatabase.LoadAssetAtPath<RenderTexture>(RenderTexturePath);

        if (marker == null) throw new InvalidOperationException("Island 1 minimap PlayerMarker was not found beside MapTexture.");
        if (liveMapTexture == null) throw new InvalidOperationException("Missing minimap render texture at " + RenderTexturePath);

        MinimapController minimap = mapImage.GetComponent<MinimapController>();
        if (minimap == null) minimap = mapImage.gameObject.AddComponent<MinimapController>();

        SerializedObject minimapProperties = new SerializedObject(minimap);
        SetObject(minimapProperties, "mapImage", mapImage);
        SetObject(minimapProperties, "playerMarker", marker);
        SetObject(minimapProperties, "mapCamera", mapCamera);
        SetObject(minimapProperties, "player", playerMotor.transform);
        SetObject(minimapProperties, "liveMapTexture", liveMapTexture);
        minimapProperties.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject worldMapProperties = new SerializedObject(worldMap);
        SetObject(worldMapProperties, "player", playerMotor.transform);
        SetBool(worldMapProperties, "constrainPlayerToMapBounds", true);
        SetBool(worldMapProperties, "showMapCoverageGrid", false);
        SetBool(worldMapProperties, "enableMappingDiagnostics", false);
        worldMapProperties.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject motorProperties = new SerializedObject(playerMotor);
        SetObject(motorProperties, "playableMap", worldMap);
        motorProperties.ApplyModifiedPropertiesWithoutUndo();

        float minX = worldMapProperties.FindProperty("worldMinX").floatValue;
        float maxX = worldMapProperties.FindProperty("worldMaxX").floatValue;
        float minZ = worldMapProperties.FindProperty("worldMinZ").floatValue;
        float maxZ = worldMapProperties.FindProperty("worldMaxZ").floatValue;
        float aspect = (float)liveMapTexture.width / liveMapTexture.height;
        float halfHeight = Mathf.Max(
            (maxZ - minZ) * 0.5f,
            (maxX - minX) / (2f * aspect));

        Undo.RecordObjects(new UnityEngine.Object[] { mapCamera, mapCamera.transform, mapImage }, "Configure Island 1 map tracking");
        mapCamera.orthographic = true;
        mapCamera.orthographicSize = halfHeight;
        mapCamera.targetTexture = liveMapTexture;
        mapCamera.transform.SetPositionAndRotation(
            new Vector3((minX + maxX) * 0.5f, 500f, (minZ + maxZ) * 0.5f),
            Quaternion.Euler(90f, 0f, 0f));
        mapImage.texture = liveMapTexture;
        mapImage.color = Color.white;

        EditorUtility.SetDirty(minimap);
        EditorUtility.SetDirty(worldMap);
        EditorUtility.SetDirty(playerMotor);
        EditorUtility.SetDirty(mapCamera);
        EditorUtility.SetDirty(mapImage);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);

        Debug.Log(
            $"Island 1 map tracking configured. Player: {playerMotor.name}; " +
            $"world X [{minX}, {maxX}], Z [{minZ}, {maxZ}]; " +
            $"minimap camera size {halfHeight}.");
    }

    private static T FindSingle<T>(Func<T, bool> predicate = null) where T : Component
    {
        T[] objects = UnityEngine.Object
            .FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(item => item.gameObject.scene.IsValid())
            .ToArray();

        if (predicate != null) objects = objects.Where(predicate).ToArray();
        if (objects.Length == 1) return objects[0];

        throw new InvalidOperationException(
            $"Expected exactly one matching {typeof(T).Name} in Island 1, found {objects.Length}.");
    }

    private static void SetObject(SerializedObject properties, string name, UnityEngine.Object value)
    {
        SerializedProperty property = properties.FindProperty(name);
        if (property == null) throw new InvalidOperationException($"Missing serialized property '{name}'.");
        property.objectReferenceValue = value;
    }

    private static void SetBool(SerializedObject properties, string name, bool value)
    {
        SerializedProperty property = properties.FindProperty(name);
        if (property == null) throw new InvalidOperationException($"Missing serialized property '{name}'.");
        property.boolValue = value;
    }
}
#endif
