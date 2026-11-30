using System;
using System.Collections.Generic;
using System.Linq;
using PirateGame.Enemies;
using PirateGame.Quests;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PirateGame.Ships.EditorTools
{
    /// <summary>
    /// Builds the placeholder ship prefabs from Assets/Prefabs/Ship/Models/PlaceholderShip.fbx
    /// (made in Blender, source in BlenderSource/PlaceholderShip.blend) and a test scene.
    ///
    ///   Tools > Pirate Game > Ship > Build Ship Prefabs      → PlayerShip.prefab + EnemyShip.prefab (variant)
    ///   Tools > Pirate Game > Ship > Build Ship Test Scene   → Assets/Scenes/TestScene_Ship.unity
    ///
    /// The prefab layout is the template for the real model: a root with ShipController, and one
    /// child per station (Helm, SailRope_L/R, Anchor, Cannons/Cannon_xx, Ladder_L/R) whose model
    /// parts are just children — replace those meshes and the system keeps working.
    /// </summary>
    public static class ShipPrefabBuilder
    {
        public const string Folder = "Assets/Prefabs/Ship";
        public const string ModelPath = Folder + "/Models/PlaceholderShip.fbx";
        public const string PlayerShipPath = Folder + "/PlayerShip.prefab";
        public const string EnemyShipPath = Folder + "/EnemyShip.prefab";
        public const string CannonballPath = Folder + "/Cannonball.prefab";
        public const string FxSetPath = Folder + "/ShipFxSet.asset";
        public const string MaterialsFolder = Folder + "/Materials";
        public const string ScenePath = "Assets/Scenes/TestScene_Ship.unity";
        public const string SourceScenePath = "Assets/Scenes/TestScene.unity";
        private const string Cfxr = "Assets/JMO Assets/Cartoon FX Remaster/CFXR Prefabs/";

        private static readonly string[] CannonSides = { "L", "R" };

        [MenuItem("Tools/Pirate Game/Ship/Build Ship Prefabs")]
        public static void BuildPrefabsMenu()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PlayerShipPath) != null &&
                !EditorUtility.DisplayDialog("Rebuild ship prefabs",
                    "This rebuilds PlayerShip.prefab and EnemyShip.prefab from the placeholder model.\n\n" +
                    "Any changes made by hand to those prefabs (e.g. the real ship model) will be LOST.",
                    "Rebuild", "Cancel")) return;
            Debug.Log("[ShipBuilder]\n" + BuildPrefabs());
        }

        [MenuItem("Tools/Pirate Game/Ship/Build Ship Test Scene")]
        public static void BuildSceneMenu()
        {
            if (!EditorUtility.DisplayDialog("Build ship test scene",
                    $"This rebuilds {ScenePath} from scratch (player/camera/UI copied from TestScene). The ship prefabs are not touched.",
                    "Build", "Cancel")) return;
            Debug.Log("[ShipBuilder]\n" + BuildTestScene());
        }

        // ================================================================ prefabs

        public static string BuildPrefabs()
        {
            if (Application.isPlaying) return "Exit play mode first.";
            var log = new System.Text.StringBuilder();
            EnsureFolder(MaterialsFolder);

            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (modelAsset == null) return "Missing " + ModelPath;

            Material trailMat = MakeMaterial(MaterialsFolder + "/M_ShipTrail.mat", "Sprites/Default", Color.white);
            Material chainMat = MakeMaterial(MaterialsFolder + "/M_AnchorChain.mat", "Sprites/Default", new Color(0.13f, 0.13f, 0.14f));
            ShipFxSet fx = BuildFxSet(trailMat, log);

            GameObject root = BuildShip(modelAsset, fx, chainMat, log);
            PrefabUtility.SaveAsPrefabAsset(root, PlayerShipPath);
            Object.DestroyImmediate(root);
            log.AppendLine("Saved " + PlayerShipPath);

            BuildEnemyVariant(log);
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        private static ShipFxSet BuildFxSet(Material trailMat, System.Text.StringBuilder log)
        {
            var fx = AssetDatabase.LoadAssetAtPath<ShipFxSet>(FxSetPath);
            if (fx == null)
            {
                fx = ScriptableObject.CreateInstance<ShipFxSet>();
                AssetDatabase.CreateAsset(fx, FxSetPath);
            }
            fx.muzzleFlash = Load(Cfxr + "Misc/CFXR Flash.prefab");
            fx.muzzleSmoke = Load(Cfxr + "Explosions/CFXR Explosion Smoke 2 Solo (HDR).prefab");
            fx.waterSplash = Load(Cfxr + "Liquids/CFXR Water Splash (Smaller).prefab");
            fx.hullImpact = Load(Cfxr + "Explosions/CFXR Explosion 1.prefab");
            fx.landImpact = Load(Cfxr + "Impacts/CFXR2 Ground Hit.prefab");
            fx.smokeLoop = Load(Cfxr + "Misc/CFXR Smoke Source 3D.prefab");
            fx.fireLoop = Load(Cfxr + "Fire/CFXR Fire.prefab");
            fx.sinkExplosion = Load(Cfxr + "Explosions/CFXR2 WW Explosion.prefab");
            fx.cannonballPrefab = BuildCannonball(trailMat);
            EditorUtility.SetDirty(fx);
            log.AppendLine("FX set: " + FxSetPath + " (CFXR prefabs" + (fx.muzzleFlash == null ? " NOT found — procedural fallback" : "") + ")");
            return fx;
        }

        private static GameObject BuildCannonball(Material trailMat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Cannonball";
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.localScale = Vector3.one * 0.36f;
            Material iron = FindModelMaterial("Ship_Iron");
            if (iron != null) go.GetComponent<Renderer>().sharedMaterial = iron;
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.35f;
            trail.widthMultiplier = 0.25f;
            trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            trail.sharedMaterial = trailMat;
            trail.startColor = new Color(0.85f, 0.85f, 0.85f, 0.55f);
            trail.endColor = new Color(0.85f, 0.85f, 0.85f, 0f);
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.AddComponent<Cannonball>();
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, CannonballPath);
            Object.DestroyImmediate(go);
            return prefab;
        }

        private static GameObject BuildShip(GameObject modelAsset, ShipFxSet fx, Material chainMat, System.Text.StringBuilder log)
        {
            var root = new GameObject("PlayerShip");
            var ship = root.AddComponent<ShipController>();
            var health = root.AddComponent<ShipHealth>();
            var effects = root.AddComponent<ShipEffects>();
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var impulse = root.AddComponent<CinemachineImpulseSource>();
            impulse.ImpulseDefinition.ImpulseDuration = 0.35f;
            var rig = root.AddComponent<ShipCameraRig>();

            // ---- model (unpacked so station parts can be re-parented under their pivots)
            var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            Transform m = model.transform;

            // ---- colliders the player walks on and cannonballs hit
            Transform cols = Node("Colliders", root.transform, Vector3.zero).transform;
            AddMeshCollider(cols, m.Find("Hull"));
            AddMeshCollider(cols, m.Find("Deck"));
            var mast = Node("MastCollider", cols, new Vector3(0f, 9.5f, 1.5f)).AddComponent<CapsuleCollider>();
            mast.direction = 1; mast.height = 15f; mast.radius = 0.32f;
            AddBoxFromRenderer(m.Find("HelmPedestal"));

            // ---- helm
            Transform wheel = m.Find("Wheel");
            var helmGo = Node("Helm", root.transform, wheel.position);
            Reparent(wheel, helmGo.transform);
            var helmStand = Node("StandPoint", helmGo.transform, new Vector3(0f, 2.02f, -8.75f), Quaternion.identity, worldSpace: true);
            var helm = helmGo.AddComponent<ShipHelm>();
            Set(helm, so =>
            {
                so.FindProperty("wheelVisual").objectReferenceValue = wheel;
                so.FindProperty("standPoint").objectReferenceValue = helmStand.transform;
                so.FindProperty("range").floatValue = 2.2f;
                so.FindProperty("promptText").stringValue = "Take the wheel";
            });

            // ---- sail ropes (one each side, on the walls by the wheel)
            foreach (string side in CannonSides)
            {
                Transform pulley = m.Find("SailPulley_" + side);
                Transform rope = m.Find("SailRope_" + side);
                float sx = side == "R" ? 1f : -1f;
                var ropeGo = Node("SailRope_" + side, root.transform, pulley.position);
                Reparent(pulley, ropeGo.transform);
                if (rope != null) Reparent(rope, ropeGo.transform);
                var stand = Node("StandPoint", ropeGo.transform, new Vector3(sx * 1.75f, 2.02f, pulley.position.z),
                                 Quaternion.LookRotation(new Vector3(sx, 0f, 0f)), worldSpace: true);
                var st = ropeGo.AddComponent<ShipSailRope>();
                Set(st, so =>
                {
                    so.FindProperty("standPoint").objectReferenceValue = stand.transform;
                    so.FindProperty("range").floatValue = 2f;
                    so.FindProperty("promptText").stringValue = "Work the sails";
                });
            }

            // ---- sail (pivot on the top edge, at the yard)
            Transform sail = m.Find("Sail");
            var sailComp = sail.gameObject.AddComponent<ShipSail>();
            Set(sailComp, so => so.FindProperty("ship").objectReferenceValue = ship);

            // ---- anchor capstan + anchor
            Transform capstan = m.Find("Capstan");
            Transform anchorMesh = m.Find("Anchor");
            var anchorGo = Node("Anchor", root.transform, capstan.position);
            Reparent(capstan, anchorGo.transform);
            Reparent(anchorMesh, anchorGo.transform);
            var chainStart = Node("ChainStart", anchorGo.transform, anchorMesh.position + new Vector3(-0.35f, 0.15f, 0f), Quaternion.identity, worldSpace: true);
            AddCapsule(capstan.gameObject, 0.5f, 1.1f, new Vector3(0f, 0.55f, 0f));
            var anchor = anchorGo.AddComponent<ShipAnchor>();
            Set(anchor, so =>
            {
                so.FindProperty("anchorVisual").objectReferenceValue = anchorMesh;
                so.FindProperty("capstanVisual").objectReferenceValue = capstan;
                so.FindProperty("chainStart").objectReferenceValue = chainStart.transform;
                so.FindProperty("chainMaterial").objectReferenceValue = chainMat;
                so.FindProperty("range").floatValue = 2.4f;
                so.FindProperty("startLowered").boolValue = true;
            });

            // ---- cannons
            Transform cannonsRoot = Node("Cannons", root.transform, Vector3.zero).transform;
            int cannonCount = 0;
            foreach (string side in CannonSides)
            {
                float sx = side == "R" ? 1f : -1f;
                for (int i = 1; i <= 8; i++)
                {
                    Transform carriage = m.Find($"Cannon_{side}{i}_Carriage");
                    Transform barrel = m.Find($"Cannon_{side}{i}_Barrel");
                    if (carriage == null || barrel == null) continue;
                    var cGo = Node($"Cannon_{side}{i}", cannonsRoot, carriage.position);
                    var yaw = Node("YawPivot", cGo.transform, barrel.position, Quaternion.LookRotation(new Vector3(sx, 0f, 0f)), worldSpace: true);
                    var pitch = Node("PitchPivot", yaw.transform, Vector3.zero);
                    Reparent(carriage, yaw.transform);
                    Reparent(barrel, pitch.transform);
                    AddBoxFromRenderer(carriage);
                    var muzzle = Node("Muzzle", pitch.transform, new Vector3(0f, 0f, 1.5f));
                    var camGo = Node("CannonCamera", pitch.transform, new Vector3(0f, 1.6f, -4.2f), Quaternion.Euler(12f, 0f, 0f));
                    var vcam = camGo.AddComponent<CinemachineCamera>();
                    var lens = LensSettings.Default; lens.FieldOfView = 50f; lens.NearClipPlane = 0.1f; lens.FarClipPlane = 2500f;
                    vcam.Lens = lens;
                    vcam.Priority.Value = 0;
                    camGo.AddComponent<CinemachineImpulseListener>();
                    var stand = Node("StandPoint", cGo.transform, carriage.position + new Vector3(-sx * 0.45f, 0.02f, -1.3f),
                                     Quaternion.LookRotation(new Vector3(sx, 0f, 0f)), worldSpace: true);
                    var cannon = cGo.AddComponent<ShipCannon>();
                    Set(cannon, so =>
                    {
                        so.FindProperty("yawPivot").objectReferenceValue = yaw.transform;
                        so.FindProperty("pitchPivot").objectReferenceValue = pitch.transform;
                        so.FindProperty("muzzle").objectReferenceValue = muzzle.transform;
                        so.FindProperty("recoilVisual").objectReferenceValue = barrel;
                        so.FindProperty("cannonCamera").objectReferenceValue = vcam;
                        so.FindProperty("standPoint").objectReferenceValue = stand.transform;
                        so.FindProperty("range").floatValue = 1.6f;
                        so.FindProperty("promptText").stringValue = "Use cannon";
                        so.FindProperty("hitMask").intValue = ShipMask();
                    });
                    cannonCount++;
                }
            }

            // ---- ladders (board from a dock)
            Material trim = FindModelMaterial("Ship_WoodTrim");
            Transform laddersRoot = Node("Ladders", root.transform, Vector3.zero).transform;
            foreach (string side in CannonSides)
            {
                float sx = side == "R" ? 1f : -1f;
                var lGo = Node("Ladder_" + side, laddersRoot, new Vector3(sx * 3.12f, 1.0f, 0.8f));
                BuildLadderMesh(lGo.transform, trim);
                var top = Node("TopPoint", lGo.transform, new Vector3(sx * 2.0f, 2.05f, 0.8f), Quaternion.LookRotation(new Vector3(-sx, 0f, 0f)), worldSpace: true);
                var ladder = lGo.AddComponent<ShipLadder>();
                Set(ladder, so =>
                {
                    so.FindProperty("topPoint").objectReferenceValue = top.transform;
                    so.FindProperty("range").floatValue = 3.5f;
                    so.FindProperty("promptText").stringValue = "Climb aboard";
                });
            }

            // ---- camera
            var camTarget = Node("CameraTarget", root.transform, new Vector3(0f, 4f, 0f));
            var shipCamGo = Node("ShipCamera", root.transform, new Vector3(0f, 8f, -15f));
            var shipCam = shipCamGo.AddComponent<CinemachineCamera>();
            var shipLens = LensSettings.Default; shipLens.FieldOfView = 55f; shipLens.NearClipPlane = 0.2f; shipLens.FarClipPlane = 2500f;
            shipCam.Lens = shipLens;
            shipCam.Priority.Value = 0;
            shipCam.Follow = camTarget.transform;
            shipCam.LookAt = camTarget.transform;
            var orbital = shipCamGo.AddComponent<CinemachineOrbitalFollow>();
            orbital.OrbitStyle = CinemachineOrbitalFollow.OrbitStyles.Sphere;
            orbital.Radius = 15f;
            orbital.TrackerSettings.BindingMode = Unity.Cinemachine.TargetTracking.BindingMode.LockToTargetWithWorldUp;
            orbital.VerticalAxis.Range = new Vector2(0f, 60f);
            orbital.VerticalAxis.Value = 14f;
            shipCamGo.AddComponent<CinemachineRotationComposer>();
            shipCamGo.AddComponent<CinemachineImpulseListener>();
            Set(rig, so =>
            {
                so.FindProperty("ship").objectReferenceValue = ship;
                so.FindProperty("shipCamera").objectReferenceValue = shipCam;
                so.FindProperty("cameraTarget").objectReferenceValue = camTarget.transform;
                so.FindProperty("impulse").objectReferenceValue = impulse;
            });

            // ---- fx points
            Transform fxRoot = Node("FX", root.transform, Vector3.zero).transform;
            var wake = Node("WakePoint", fxRoot, new Vector3(0f, 0f, -10.2f));
            var bow = Node("BowPoint", fxRoot, new Vector3(0f, 0f, 10.9f));
            var dmg = new[]
            {
                Node("DamagePoint_Mid", fxRoot, new Vector3(0.8f, 2.3f, -2.6f)),
                Node("DamagePoint_Fore", fxRoot, new Vector3(-0.9f, 2.3f, 4.6f)),
                Node("DamagePoint_Aft", fxRoot, new Vector3(-0.6f, 2.3f, -6.6f)),
            };
            Set(effects, so =>
            {
                so.FindProperty("fxSet").objectReferenceValue = fx;
                so.FindProperty("wakePoint").objectReferenceValue = wake.transform;
                so.FindProperty("bowPoint").objectReferenceValue = bow.transform;
                var list = so.FindProperty("damagePoints");
                list.arraySize = dmg.Length;
                for (int i = 0; i < dmg.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = dmg[i].transform;
            });

            // ---- controller wiring
            ship.FindMissingParts();
            Set(health, so =>
            {
                so.FindProperty("maxHealth").floatValue = 300f;
                so.FindProperty("canBeDestroyed").boolValue = false; // acceptance: player ship takes damage but can't be destroyed
            });
            Set(ship, so =>
            {
                so.FindProperty("shipName").stringValue = "The Sleepy Gull";
                so.FindProperty("isPlayerShip").boolValue = true;
                so.FindProperty("team").intValue = 0;
                so.FindProperty("collisionMask").intValue = ShipMask() & ~LayerMask.GetMask("Enemy");
                so.FindProperty("hullCenter").vector3Value = new Vector3(0f, 0.6f, 0.6f);
                so.FindProperty("hullSize").vector3Value = new Vector3(5.6f, 4f, 20.5f);
                so.FindProperty("deckCenter").vector3Value = new Vector3(0f, 4.1f, 0.5f);
                so.FindProperty("deckSize").vector3Value = new Vector3(6.4f, 4.6f, 21.5f);
                so.FindProperty("boardingPoint").objectReferenceValue = ship.Ladders.Count > 0 ? ship.Ladders[0].TopPoint : null;
            });

            log.AppendLine($"Ship built: helm, {ship.SailRopes.Count} sail ropes, {ship.Sails.Count} sail, anchor, {cannonCount} cannons, {ship.Ladders.Count} ladders");
            return root;
        }

        private static void BuildEnemyVariant(System.Text.StringBuilder log)
        {
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerShipPath);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
            inst.name = "EnemyShip";
            Set(inst.GetComponent<ShipController>(), so =>
            {
                so.FindProperty("shipName").stringValue = "The Black Mackerel";
                so.FindProperty("isPlayerShip").boolValue = false;
                so.FindProperty("team").intValue = 1;
                so.FindProperty("allowPlayerStations").boolValue = false;
            });
            Set(inst.GetComponent<ShipHealth>(), so =>
            {
                so.FindProperty("maxHealth").floatValue = 250f;
                so.FindProperty("canBeDestroyed").boolValue = true;
            });
            var anchor = inst.GetComponentInChildren<ShipAnchor>();
            Set(anchor, so => so.FindProperty("startLowered").boolValue = false);
            if (inst.GetComponent<EnemyShipAI>() == null) inst.AddComponent<EnemyShipAI>();

            // Dark sails so it reads as the enemy.
            Material sailMat = FindModelMaterial("Ship_Sail");
            if (sailMat != null)
            {
                string p = MaterialsFolder + "/M_EnemySail.mat";
                var dark = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (dark == null) { dark = new Material(sailMat); AssetDatabase.CreateAsset(dark, p); }
                dark.color = new Color(0.16f, 0.12f, 0.12f);
                if (dark.HasProperty("_BaseColor")) dark.SetColor("_BaseColor", new Color(0.16f, 0.12f, 0.12f));
                EditorUtility.SetDirty(dark);
                foreach (ShipSail s in inst.GetComponentsInChildren<ShipSail>())
                {
                    var r = s.GetComponent<Renderer>();
                    if (r != null) r.sharedMaterial = dark;
                }
            }

            PrefabUtility.SaveAsPrefabAsset(inst, EnemyShipPath);
            Object.DestroyImmediate(inst);
            log.AppendLine("Saved " + EnemyShipPath + " (variant of PlayerShip: team 1, 250 HP, AI, dark sails)");
        }

        private static void BuildLadderMesh(Transform parent, Material mat)
        {
            void Piece(string n, Vector3 lp, Vector3 size)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = n;
                Object.DestroyImmediate(g.GetComponent<Collider>());
                g.transform.SetParent(parent, false);
                g.transform.localPosition = lp;
                g.transform.localScale = size;
                if (mat != null) g.GetComponent<Renderer>().sharedMaterial = mat;
            }
            Piece("RailA", new Vector3(0f, 0.6f, -0.32f), new Vector3(0.08f, 2.4f, 0.08f));
            Piece("RailB", new Vector3(0f, 0.6f, 0.32f), new Vector3(0.08f, 2.4f, 0.08f));
            for (int i = 0; i < 6; i++) Piece("Rung" + i, new Vector3(0f, -0.4f + i * 0.4f, 0f), new Vector3(0.07f, 0.06f, 0.64f));
        }

        // ================================================================ test scene

        public static string BuildTestScene()
        {
            if (Application.isPlaying) return "Exit play mode first.";
            var log = new System.Text.StringBuilder();
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PlayerShipPath) == null || AssetDatabase.LoadAssetAtPath<GameObject>(EnemyShipPath) == null)
                log.Append(BuildPrefabs());

            Scene scene;
            if (System.IO.File.Exists(ScenePath)) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            else
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            foreach (GameObject go in scene.GetRootGameObjects()) Object.DestroyImmediate(go);
            MergeFromTestScene(scene, log);

            // ---- world
            Transform env = new GameObject("Environment").transform;
            Material water = AssetDatabase.LoadAssetAtPath<Material>("Assets/Quests/Generated/Materials/M_Water.mat");
            Material sand = AssetDatabase.LoadAssetAtPath<Material>("Assets/Quests/Generated/Materials/M_Sand.mat");
            Material rock = AssetDatabase.LoadAssetAtPath<Material>("Assets/Quests/Generated/Materials/M_Rock.mat");
            Material wood = FindModelMaterial("Ship_WoodDeck");

            var sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
            sea.name = "Sea";
            sea.transform.SetParent(env);
            sea.transform.localScale = new Vector3(300f, 1f, 300f);
            Object.DestroyImmediate(sea.GetComponent<Collider>()); // ships/balls use the water level, not a collider
            sea.layer = LayerMask.NameToLayer("Water");
            if (water != null) sea.GetComponent<Renderer>().sharedMaterial = water;

            var floor = Box("SeaFloor", env, new Vector3(0f, -40f, 0f), new Vector3(3000f, 2f, 3000f), sand);
            floor.GetComponent<Renderer>().enabled = false;

            Box("Island", env, new Vector3(-42f, -2.1f, 0f), new Vector3(64f, 6f, 90f), sand);
            Box("Pier", env, new Vector3(-6.75f, 0.65f, -1f), new Vector3(4.5f, 0.5f, 26f), wood);
            for (int i = 0; i < 6; i++)
                Box("PierPost" + i, env, new Vector3(i % 2 == 0 ? -8.8f : -4.7f, -1.5f, -12f + (i / 2) * 11f), new Vector3(0.4f, 4f, 0.4f), wood);

            var rng = new System.Random(4);
            Vector3[] rocks =
            {
                new Vector3(35f, 0f, 90f), new Vector3(-30f, 0f, 140f), new Vector3(70f, 0f, 30f),
                new Vector3(15f, 0f, 200f), new Vector3(-80f, 0f, 220f), new Vector3(110f, 0f, 160f),
            };
            for (int i = 0; i < rocks.Length; i++)
            {
                float s = 6f + (float)rng.NextDouble() * 8f;
                var r = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                r.name = "SeaRock_" + i;
                r.transform.SetParent(env);
                r.transform.position = rocks[i] + Vector3.up * (s * 0.15f);
                r.transform.localScale = new Vector3(s, s * 0.9f, s * 1.2f);
                r.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                if (rock != null) r.GetComponent<Renderer>().sharedMaterial = rock;
            }

            // ---- ships
            var playerShip = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PlayerShipPath));
            playerShip.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var enemy = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(EnemyShipPath));
            enemy.name = "EnemyShip_AI";
            enemy.transform.SetPositionAndRotation(new Vector3(40f, 0f, 300f), Quaternion.Euler(0f, 200f, 0f));

            var dummy = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(EnemyShipPath));
            dummy.name = "EnemyShip_TargetPractice";
            dummy.transform.SetPositionAndRotation(new Vector3(-75f, 0f, 170f), Quaternion.Euler(0f, 75f, 0f));
            Object.DestroyImmediate(dummy.GetComponent<EnemyShipAI>());
            Set(dummy.GetComponent<ShipController>(), so => so.FindProperty("shipName").stringValue = "Target Hulk");

            // ---- systems
            var systems = new GameObject("ShipSystems");
            systems.AddComponent<ShipHUD>();
            systems.AddComponent<ShipAudio>();

            // ---- player on the pier, next to the ladder
            GameObject player = scene.GetRootGameObjects().FirstOrDefault(g => g.GetComponent<PlayerController>() != null);
            if (player != null)
            {
                Vector3 start = new Vector3(-6.0f, 0.95f, 0.8f);
                Vector3 delta = start - player.transform.position;
                player.transform.SetPositionAndRotation(start, Quaternion.LookRotation(Vector3.right));
                player.tag = "Player";
                if (player.GetComponent<InteractionController>() == null) player.AddComponent<InteractionController>();
                foreach (GameObject go in scene.GetRootGameObjects())
                {
                    if (go.GetComponent<CinemachineCamera>() != null || go.GetComponent<Camera>() != null) go.transform.position += delta;
                    var c = go.GetComponent<Camera>();
                    if (c != null) c.farClipPlane = Mathf.Max(c.farClipPlane, 2500f);
                    var vc = go.GetComponent<CinemachineCamera>();
                    if (vc != null) { var l = vc.Lens; l.FarClipPlane = Mathf.Max(l.FarClipPlane, 2500f); vc.Lens = l; }
                }
                log.AppendLine("Player placed on the pier (tag Player, InteractionController added).");
            }
            else log.AppendLine("!! No PlayerController found in " + SourceScenePath);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            log.AppendLine("Built " + ScenePath);
            return log.ToString();
        }

        private static void MergeFromTestScene(Scene target, System.Text.StringBuilder log)
        {
            const string temp = "Assets/Scenes/__ShipBuild_Temp.unity";
            AssetDatabase.DeleteAsset(temp);
            AssetDatabase.CopyAsset(SourceScenePath, temp);
            Scene src = EditorSceneManager.OpenScene(temp, OpenSceneMode.Additive);
            EditorSceneManager.MergeScenes(src, target);
            AssetDatabase.DeleteAsset(temp);
            SceneManager.SetActiveScene(target);
            foreach (GameObject go in target.GetRootGameObjects())
            {
                bool drop = go.name == "Ground" || go.name == "Plane" || go.name == "NavMeshSurface" || go.name.StartsWith("Route_") ||
                            go.GetComponent<EnemyAI>() != null || go.GetComponent<PatrolRoute>() != null;
                if (drop) Object.DestroyImmediate(go);
            }
            log.AppendLine("Player, cameras, light, volume, death UI and EventSystem copied from " + SourceScenePath);
        }

        // ================================================================ helpers

        private static int ShipMask() =>
            ~LayerMask.GetMask("Player", "Water", "UI", "Ignore Raycast", "TransparentFX");

        /// <summary>New child. Positions are local unless worldSpace (the ship root and its
        /// grouping children sit at the origin while building, so "local" there is ship space).</summary>
        private static GameObject Node(string name, Transform parent, Vector3 pos, Quaternion? rot = null, bool worldSpace = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            if (worldSpace)
            {
                go.transform.position = pos;
                go.transform.rotation = rot ?? Quaternion.identity;
            }
            else
            {
                go.transform.localPosition = pos;
                go.transform.localRotation = rot ?? Quaternion.identity;
            }
            return go;
        }

        private static void Reparent(Transform t, Transform newParent)
        {
            if (t != null) t.SetParent(newParent, true);
        }

        private static void AddMeshCollider(Transform parent, Transform meshSource)
        {
            if (meshSource == null) return;
            var mf = meshSource.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;
            var go = new GameObject(meshSource.name + "Collider");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(meshSource.position, meshSource.rotation);
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
        }

        private static void AddBoxFromRenderer(Transform t)
        {
            if (t == null) return;
            var mf = t.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;
            var box = t.gameObject.AddComponent<BoxCollider>();
            box.center = mf.sharedMesh.bounds.center;
            box.size = mf.sharedMesh.bounds.size;
        }

        private static void AddCapsule(GameObject go, float radius, float height, Vector3 center)
        {
            var c = go.AddComponent<CapsuleCollider>();
            c.radius = radius; c.height = height; c.center = center; c.direction = 1;
        }

        private static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material mat)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            g.transform.SetParent(parent);
            g.transform.position = pos;
            g.transform.localScale = size;
            if (mat != null) g.GetComponent<Renderer>().sharedMaterial = mat;
            return g;
        }

        private static Material FindModelMaterial(string name)
        {
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(ModelPath))
                if (o is Material mat && mat.name == name) return mat;
            return null;
        }

        private static Material MakeMaterial(string path, string shader, Color color)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find(shader));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = color;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject Load(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path);

        private static void Set(Object target, Action<SerializedObject> edit)
        {
            if (target == null) return;
            var so = new SerializedObject(target);
            edit(so);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
