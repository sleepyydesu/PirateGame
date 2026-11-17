using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using PirateGame.Combat;
using PirateGame.UI.Editor;

namespace PirateGame.UI.EditorTools
{
    /// <summary>
    /// Builds a world-space enemy health bar over the selected enemy.
    ///
    /// The look itself lives in <see cref="PirateEnemyHealthBarStyler"/> so a bar created here is
    /// identical to one restyled by the Style Enemy Health Bars command, and the thin forged plate
    /// stays defined in exactly one place.
    /// </summary>
    public static class CreateEnemyHealthBarUITool
    {
        private const string MenuPath =
            "Tools/Pirate Game/Create Enemy Health Bar UI";

        private const string CanvasName = "EnemyHealthBarCanvas";

        [MenuItem(MenuPath)]
        private static void CreateEnemyHealthBar()
        {
            GameObject selected = Selection.activeGameObject;

            if (selected == null)
            {
                EditorUtility.DisplayDialog(
                    "Enemy Health Bar",
                    "Select an enemy GameObject in the Hierarchy first.",
                    "OK"
                );
                return;
            }

            // Find the Health component on the selected enemy,
            // a parent, or one of its children.
            Health health = selected.GetComponentInParent<Health>();

            if (health == null)
                health = selected.GetComponentInChildren<Health>(true);

            if (health == null)
            {
                EditorUtility.DisplayDialog(
                    "Enemy Health Bar",
                    "No Health component was found on the selected object, " +
                    "its parents, or its children.\n\n" +
                    "Select an enemy that uses PirateGame.Combat.Health.",
                    "OK"
                );
                return;
            }

            if (EditorUtility.IsPersistent(health.gameObject))
            {
                EditorUtility.DisplayDialog(
                    "Enemy Health Bar",
                    "Select an enemy instance in the Hierarchy, " +
                    "or open the enemy prefab in Prefab Mode, " +
                    "then try again.",
                    "OK"
                );
                return;
            }

            // Prevent accidental duplicate health bars.
            EnemyHealthBar existing =
                health.GetComponentInChildren<EnemyHealthBar>(true);

            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing.gameObject);

                EditorUtility.DisplayDialog(
                    "Enemy Health Bar",
                    "This enemy already has an EnemyHealthBar component. " +
                    "The existing health bar has been selected.",
                    "OK"
                );
                return;
            }

            CreateUI(health);
        }

        private static void CreateUI(Health health)
        {
            Transform enemyTransform = health.transform;
            Camera gameCamera = FindGameCamera();

            // -------------------------------------------------
            // 1. THE WORLD SPACE CANVAS
            // -------------------------------------------------

            GameObject canvasObject = new GameObject(
                CanvasName,
                typeof(RectTransform),
                typeof(Canvas)
            );

            Undo.RegisterCreatedObjectUndo(
                canvasObject,
                "Create Enemy Health Bar"
            );

            Undo.SetTransformParent(
                canvasObject.transform,
                enemyTransform,
                "Parent Enemy Health Bar"
            );

            RectTransform canvasRect =
                canvasObject.GetComponent<RectTransform>();

            canvasRect.localPosition = Vector3.zero;
            canvasRect.localRotation = Quaternion.identity;
            canvasRect.localScale = Vector3.one * 0.01f;
            canvasRect.sizeDelta = new Vector2(
                PirateEnemyHealthBarStyler.BarWidth,
                PirateEnemyHealthBarStyler.BarHeight
            );

            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = gameCamera;
            canvas.pixelPerfect = false;
            canvas.sortingOrder = 0;

            // -------------------------------------------------
            // 2. THE BAR ITSELF
            // -------------------------------------------------

            EnemyHealthBar healthBar =
                Undo.AddComponent<EnemyHealthBar>(canvasObject);

            SerializedObject serializedBar =
                new SerializedObject(healthBar);

            serializedBar.Update();

            SetObjectReference(
                serializedBar, "followTarget", enemyTransform
            );

            SetFloat(
                serializedBar, "heightOffset", 2.2f
            );

            SetObjectReference(
                serializedBar, "targetCamera", gameCamera
            );

            SetFloat(
                serializedBar, "damageTrailDelay", 0.2f
            );

            SetFloat(
                serializedBar, "damageTrailSpeed", 1.2f
            );

            SetObjectReference(
                serializedBar, "healthValueText", null
            );

            SetBool(
                serializedBar, "hideWhenDead", true
            );

            serializedBar.ApplyModifiedProperties();

            // Paints the forged plate, the recessed channel and both fills, and
            // re-points healthFill / damageTrailFill / worldCanvas at the new art.
            PirateEnemyHealthBarStyler.Apply(
                canvasObject,
                PirateEnemyHealthBarStyler.EnsureArt()
            );

            // Record prefab overrides when working on a prefab instance.
            if (PrefabUtility.IsPartOfPrefabInstance(health.gameObject))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(
                    enemyTransform
                );

                PrefabUtility.RecordPrefabInstancePropertyModifications(
                    canvas
                );

                PrefabUtility.RecordPrefabInstancePropertyModifications(
                    healthBar
                );
            }

            EditorSceneManager.MarkSceneDirty(
                health.gameObject.scene
            );

            Selection.activeGameObject = canvasObject;
            EditorGUIUtility.PingObject(canvasObject);
            SceneView.RepaintAll();

            Debug.Log(
                $"Enemy health bar created for '{health.gameObject.name}'.",
                canvasObject
            );
        }

        // -----------------------------------------------------
        // HELPER METHODS
        // -----------------------------------------------------

        private static Camera FindGameCamera()
        {
            Camera mainCamera = Camera.main;

            if (mainCamera != null)
                return mainCamera;

            Camera[] cameras =
                Object.FindObjectsByType<Camera>(
                    FindObjectsSortMode.None
                );

            foreach (Camera camera in cameras)
            {
                if (camera != null && camera.enabled)
                    return camera;
            }

            return null;
        }

        private static void SetObjectReference(
            SerializedObject serializedObject,
            string propertyName,
            Object value)
        {
            SerializedProperty property =
                serializedObject.FindProperty(propertyName);

            if (property != null)
                property.objectReferenceValue = value;
        }

        private static void SetFloat(
            SerializedObject serializedObject,
            string propertyName,
            float value)
        {
            SerializedProperty property =
                serializedObject.FindProperty(propertyName);

            if (property != null)
                property.floatValue = value;
        }

        private static void SetBool(
            SerializedObject serializedObject,
            string propertyName,
            bool value)
        {
            SerializedProperty property =
                serializedObject.FindProperty(propertyName);

            if (property != null)
                property.boolValue = value;
        }
    }
}
