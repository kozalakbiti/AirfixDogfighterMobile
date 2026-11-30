using AirfixDogfighter.AI;
using AirfixDogfighter.Cameras;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using AirfixDogfighter.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/Test Sahnesini Kur": açık sahneye test odası, oyuncu uçağı, takip kamerası ve HUD kurar.
    /// Tekrar çalıştırıldığında önceki test objelerini silip yeniden oluşturur. Ctrl+Z ile geri alınabilir.
    /// </summary>
    public static class TestSceneBuilder
    {
        private const string RoomName = "TestRoom";
        private const string PlayerName = "PlayerPlane";
        private const string HudName = "GameHUD";
        private const string TargetsName = "TestTargets";
        private const string FxName = "CombatFX";
        private const string EnemiesName = "Enemies";
        private const string MaterialFolder = "Assets/_Game/Materials/TestScene";

        private const string LitShader = "Universal Render Pipeline/Lit";
        private const string UnlitShader = "Universal Render Pipeline/Unlit";
        private const string ParticleUnlitShader = "Universal Render Pipeline/Particles/Unlit";
        private const string ParticleLitShader = "Universal Render Pipeline/Particles/Lit";

        private const float RoomHalf = 75f;
        private const float WallHeight = 60f;

        private static readonly Vector3 PlayerStartPosition = new Vector3(0f, 5f, 0f);

        [MenuItem("Airfix/Test Sahnesini Kur")]
        public static void BuildTestScene()
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Test Sahnesini Kur");
            int undoGroup = Undo.GetCurrentGroup();

            RemoveExisting(RoomName);
            RemoveExisting(PlayerName);
            RemoveExisting(HudName);
            RemoveExisting(TargetsName);
            RemoveExisting(FxName);
            RemoveExisting(EnemiesName);

            BuildRoom();
            BuildCombatFx();
            BuildTargets();
            AircraftController aircraft = BuildPlayerPlane();
            BuildEnemies(aircraft);
            SetupCamera(aircraft);
            BuildHud(aircraft);

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Selection.activeGameObject = aircraft.gameObject;

            Debug.Log("[Airfix] Test sahnesi kuruldu. WASD/Ok = uçuş, Shift = Turbo, Space = Fren, Sol Tık/F = Ateş, Sağ Tık/R = Roket.");
        }

        // ---------------------------------------------------------------- Düşmanlar

        private static void BuildEnemies(AircraftController player)
        {
            Material black = GetOrCreateMaterial("EnemyBlack", new Color(0.08f, 0.08f, 0.09f));
            Material red = GetOrCreateMaterial("EnemyRed", new Color(0.75f, 0.08f, 0.06f));
            Material canopy = GetOrCreateMaterial("EnemyCanopy", new Color(0.45f, 0.55f, 0.65f));
            Material prop = GetOrCreateMaterial("TestPlanePropeller", new Color(0.12f, 0.12f, 0.12f));
            Material tracer = GetOrCreateMaterial("FxEnemyTracer", new Color(1f, 0.3f, 0.2f), UnlitShader);
            Material smoke = GetOrCreateTransparentParticleMaterial("FxSmoke");

            var root = new GameObject(EnemiesName);
            Undo.RegisterCreatedObjectUndo(root, "Create Enemies");

            CreateEnemy(root.transform, "Enemy_1", new Vector3(-45f, 25f, -50f), 45f, player, black, red, canopy, prop, tracer, smoke);
            CreateEnemy(root.transform, "Enemy_2", new Vector3(45f, 32f, 45f), -135f, player, black, red, canopy, prop, tracer, smoke);
            CreateEnemy(root.transform, "Enemy_3", new Vector3(45f, 20f, -45f), -45f, player, black, red, canopy, prop, tracer, smoke);
        }

        /// <summary>Bf-109 tarzı siyah gövde, kırmızı burun/kuyruk/kanat uçları.</summary>
        private static void CreateEnemy(Transform parent, string name, Vector3 position, float yaw, AircraftController player,
            Material black, Material red, Material canopy, Material propMat, Material tracer, Material smoke)
        {
            var plane = new GameObject(name);
            plane.transform.SetParent(parent, false);
            plane.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));

            var rb = plane.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            var collider = plane.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, 0f, 0.05f);
            collider.size = new Vector3(3f, 0.6f, 2.3f);

            Transform visual = new GameObject("Visual").transform;
            visual.SetParent(plane.transform, false);

            CreateVisualPart(visual, "Fuselage", Vector3.zero, new Vector3(0.36f, 0.4f, 2.2f), black);
            CreateVisualPart(visual, "Canopy", new Vector3(0f, 0.25f, 0.2f), new Vector3(0.24f, 0.16f, 0.55f), canopy);
            CreateVisualPart(visual, "Wing", new Vector3(0f, -0.12f, 0.3f), new Vector3(2.9f, 0.07f, 0.55f), black);
            CreateVisualPart(visual, "WingTip_L", new Vector3(-1.3f, -0.12f, 0.3f), new Vector3(0.32f, 0.08f, 0.56f), red);
            CreateVisualPart(visual, "WingTip_R", new Vector3(1.3f, -0.12f, 0.3f), new Vector3(0.32f, 0.08f, 0.56f), red);
            CreateVisualPart(visual, "TailWing", new Vector3(0f, 0.08f, -0.95f), new Vector3(1.1f, 0.05f, 0.32f), black);
            CreateVisualPart(visual, "TailFin", new Vector3(0f, 0.32f, -0.95f), new Vector3(0.06f, 0.5f, 0.38f), red);
            CreateVisualPart(visual, "NoseCone", new Vector3(0f, 0f, 1.15f), new Vector3(0.3f, 0.32f, 0.18f), red);

            Transform propeller = new GameObject("Propeller").transform;
            propeller.SetParent(plane.transform, false);
            propeller.localPosition = new Vector3(0f, 0f, 1.28f);
            CreateVisualPart(propeller, "Blade_V", Vector3.zero, new Vector3(0.1f, 1f, 0.03f), propMat);
            CreateVisualPart(propeller, "Blade_H", Vector3.zero, new Vector3(1f, 0.1f, 0.03f), propMat);
            CreateVisualPart(propeller, "Spinner", new Vector3(0f, 0f, 0.05f), new Vector3(0.14f, 0.14f, 0.12f), red);

            Transform muzzleL = CreateEmpty(plane.transform, "Muzzle_L", new Vector3(-0.9f, -0.1f, 0.8f));
            Transform muzzleR = CreateEmpty(plane.transform, "Muzzle_R", new Vector3(0.9f, -0.1f, 0.8f));

            var ai = plane.AddComponent<EnemyFighterAI>();
            var so = new SerializedObject(ai);
            SetObjectField(so, "_player", player);
            SetObjectField(so, "_propeller", propeller);
            SetObjectField(so, "_tracerMaterial", tracer);
            SetObjectField(so, "_smokeMaterial", smoke);
            SerializedProperty muzzles = so.FindProperty("_muzzles");
            muzzles.arraySize = 2;
            muzzles.GetArrayElementAtIndex(0).objectReferenceValue = muzzleL;
            muzzles.GetArrayElementAtIndex(1).objectReferenceValue = muzzleR;
            // Devriye alanı: oda içi, duvar/zemin/tavandan pay bırakarak.
            so.FindProperty("_patrolCenter").vector3Value = new Vector3(0f, WallHeight * 0.47f, 0f);
            so.FindProperty("_patrolExtents").vector3Value = new Vector3(RoomHalf - 13f, WallHeight * 0.37f, RoomHalf - 13f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>URP Particles/Unlit, saydam (alpha blend) — duman için.</summary>
        private static Material GetOrCreateTransparentParticleMaterial(string name)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            Material material = GetOrCreateMaterial(name, Color.white, ParticleUnlitShader);
            if (material.HasProperty("_Surface"))
            {
                material.SetFloat("_Surface", 1f); // Transparent
                material.SetFloat("_Blend", 0f);   // Alpha
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssets();
            }
            return material;
        }

        // ---------------------------------------------------------------- Oda

        private static void BuildRoom()
        {
            Material floorMat = GetOrCreateMaterial("TestFloor", new Color(0.55f, 0.42f, 0.3f));
            Material shelfMat = GetOrCreateMaterial("TestBookshelf", new Color(0.35f, 0.2f, 0.12f));
            Material columnMat = GetOrCreateMaterial("TestColumn", new Color(0.85f, 0.85f, 0.8f));
            Material bookMatA = GetOrCreateMaterial("TestBookRed", new Color(0.75f, 0.18f, 0.15f));
            Material bookMatB = GetOrCreateMaterial("TestBookBlue", new Color(0.18f, 0.35f, 0.75f));

            var room = new GameObject(RoomName);
            Undo.RegisterCreatedObjectUndo(room, "Create Test Room");

            // Zemin: Plane 10x10 birim, ölçek 15 => 150x150 m
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor";
            floor.transform.SetParent(room.transform, false);
            floor.transform.localScale = new Vector3(15f, 1f, 15f);
            SetMaterial(floor, floorMat);

            // Dört duvar: zeminin kenarlarında (±75 m), iç yüzeyleri zemin kenarıyla hizalı
            const float wallThickness = 2f;
            const float wallLength = RoomHalf * 2f + wallThickness * 2f;
            float wallCenter = RoomHalf + wallThickness * 0.5f;
            Material wallMat = GetOrCreateMaterial("TestWall", new Color(0.78f, 0.74f, 0.66f));

            CreateBlock(room.transform, "Wall_North", new Vector3(0f, WallHeight * 0.5f, wallCenter), new Vector3(wallLength, WallHeight, wallThickness), 0f, wallMat);
            CreateBlock(room.transform, "Wall_South", new Vector3(0f, WallHeight * 0.5f, -wallCenter), new Vector3(wallLength, WallHeight, wallThickness), 0f, wallMat);
            CreateBlock(room.transform, "Wall_East", new Vector3(wallCenter, WallHeight * 0.5f, 0f), new Vector3(wallThickness, WallHeight, wallLength), 0f, wallMat);
            CreateBlock(room.transform, "Wall_West", new Vector3(-wallCenter, WallHeight * 0.5f, 0f), new Vector3(wallThickness, WallHeight, wallLength), 0f, wallMat);

            // Tavan sınırı: gölge düşürmez (yoksa güneş ışığı odayı tamamen karartır).
            GameObject ceiling = CreateBlock(room.transform, "Ceiling", new Vector3(0f, WallHeight + wallThickness * 0.5f, 0f), new Vector3(wallLength, wallThickness, wallLength), 0f, wallMat);
            ceiling.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Dev kitaplıklar (raflı) — duvar kenarları ve oda ortası
            CreateBookshelf(room.transform, "Bookshelf_North", new Vector3(-25f, 0f, 55f), 0f, shelfMat, bookMatA, bookMatB);
            CreateBookshelf(room.transform, "Bookshelf_NorthEast", new Vector3(20f, 0f, 55f), 0f, shelfMat, bookMatB, bookMatA);
            CreateBookshelf(room.transform, "Bookshelf_West", new Vector3(-55f, 0f, 0f), -90f, shelfMat, bookMatA, bookMatB);
            CreateBookshelf(room.transform, "Bookshelf_Center", new Vector3(15f, 0f, -20f), 35f, shelfMat, bookMatB, bookMatA);

            // Kolonlar
            CreateBlock(room.transform, "Column_A", new Vector3(-20f, 17.5f, 15f), new Vector3(5f, 35f, 5f), 0f, columnMat);
            CreateBlock(room.transform, "Column_B", new Vector3(30f, 17.5f, 25f), new Vector3(5f, 35f, 5f), 0f, columnMat);
            CreateBlock(room.transform, "Column_C", new Vector3(-10f, 17.5f, -40f), new Vector3(5f, 35f, 5f), 0f, columnMat);

            // Alçak engel (masa benzeri) — altından geçilebilir
            CreateBlock(room.transform, "Table_Top", new Vector3(-30f, 9f, -25f), new Vector3(22f, 1f, 12f), 0f, shelfMat);
            CreateBlock(room.transform, "Table_Leg1", new Vector3(-40f, 4.25f, -30f), new Vector3(1f, 8.5f, 1f), 0f, shelfMat);
            CreateBlock(room.transform, "Table_Leg2", new Vector3(-20f, 4.25f, -30f), new Vector3(1f, 8.5f, 1f), 0f, shelfMat);
            CreateBlock(room.transform, "Table_Leg3", new Vector3(-40f, 4.25f, -20f), new Vector3(1f, 8.5f, 1f), 0f, shelfMat);
            CreateBlock(room.transform, "Table_Leg4", new Vector3(-20f, 4.25f, -20f), new Vector3(1f, 8.5f, 1f), 0f, shelfMat);
        }

        private static void CreateBookshelf(Transform parent, string name, Vector3 position, float yaw, Material frameMat, Material bookA, Material bookB)
        {
            const float width = 24f;
            const float height = 30f;
            const float depth = 5f;
            const int shelfCount = 4;

            var shelf = new GameObject(name);
            shelf.transform.SetParent(parent, false);
            shelf.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));

            // Gövde: arka panel + yan paneller + raflar
            CreateBlock(shelf.transform, "Back", new Vector3(0f, height * 0.5f, depth * 0.5f - 0.25f), new Vector3(width, height, 0.5f), 0f, frameMat, true);
            CreateBlock(shelf.transform, "SideL", new Vector3(-width * 0.5f + 0.5f, height * 0.5f, 0f), new Vector3(1f, height, depth), 0f, frameMat, true);
            CreateBlock(shelf.transform, "SideR", new Vector3(width * 0.5f - 0.5f, height * 0.5f, 0f), new Vector3(1f, height, depth), 0f, frameMat, true);

            float spacing = height / shelfCount;
            for (int i = 0; i <= shelfCount; i++)
            {
                float y = Mathf.Min(i * spacing + 0.4f, height - 0.4f);
                CreateBlock(shelf.transform, "Shelf_" + i, new Vector3(0f, y, 0f), new Vector3(width, 0.8f, depth), 0f, frameMat, true);

                if (i == shelfCount) continue;

                // Kitap blokları (ölçek hissi için)
                float bookHeight = spacing * 0.7f;
                CreateBlock(shelf.transform, "Books_" + i + "_A", new Vector3(-width * 0.22f, y + 0.4f + bookHeight * 0.5f, 0.3f), new Vector3(width * 0.35f, bookHeight, depth * 0.7f), 0f, i % 2 == 0 ? bookA : bookB, true);
                CreateBlock(shelf.transform, "Books_" + i + "_B", new Vector3(width * 0.25f, y + 0.4f + bookHeight * 0.4f, 0.3f), new Vector3(width * 0.25f, bookHeight * 0.8f, depth * 0.7f), 0f, i % 2 == 0 ? bookB : bookA, true);
            }
        }

        private static GameObject CreateBlock(Transform parent, string name, Vector3 position, Vector3 scale, float yaw, Material material, bool local = false)
        {
            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.SetParent(parent, false);
            if (local)
            {
                block.transform.localPosition = position;
                block.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            }
            else
            {
                block.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            }
            block.transform.localScale = scale;
            block.isStatic = true;
            SetMaterial(block, material);
            return block;
        }

        // ---------------------------------------------------------------- Uçak

        private static AircraftController BuildPlayerPlane()
        {
            Material bodyMat = GetOrCreateMaterial("TestPlaneBody", new Color(0.4f, 0.5f, 0.3f));
            Material wingMat = GetOrCreateMaterial("TestPlaneWing", new Color(0.33f, 0.42f, 0.25f));
            Material propMat = GetOrCreateMaterial("TestPlanePropeller", new Color(0.12f, 0.12f, 0.12f));
            Material accentMat = GetOrCreateMaterial("TestPlaneAccent", new Color(0.9f, 0.75f, 0.2f));

            var plane = new GameObject(PlayerName);
            Undo.RegisterCreatedObjectUndo(plane, "Create Player Plane");
            plane.transform.SetPositionAndRotation(PlayerStartPosition, Quaternion.identity);

            var rb = plane.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.mass = 1f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.constraints = RigidbodyConstraints.FreezeRotation;

            var collider = plane.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, 0f, 0.05f);
            collider.size = new Vector3(3.2f, 0.6f, 2.4f);

            // Görsel parçalar (collider'sız)
            Transform visual = new GameObject("Visual").transform;
            visual.SetParent(plane.transform, false);

            CreateVisualPart(visual, "Fuselage", new Vector3(0f, 0f, 0f), new Vector3(0.4f, 0.4f, 2.2f), bodyMat);
            CreateVisualPart(visual, "Cockpit", new Vector3(0f, 0.25f, 0.15f), new Vector3(0.28f, 0.18f, 0.5f), accentMat);
            CreateVisualPart(visual, "Wing", new Vector3(0f, -0.05f, 0.25f), new Vector3(3.2f, 0.08f, 0.6f), wingMat);
            CreateVisualPart(visual, "TailWing", new Vector3(0f, 0.05f, -0.95f), new Vector3(1.2f, 0.06f, 0.35f), wingMat);
            CreateVisualPart(visual, "TailFin", new Vector3(0f, 0.3f, -0.95f), new Vector3(0.06f, 0.5f, 0.35f), wingMat);
            CreateVisualPart(visual, "NoseCone", new Vector3(0f, 0f, 1.15f), new Vector3(0.3f, 0.3f, 0.15f), accentMat);

            // Pervane: pivot burunda, kanatlar pivot etrafında döner (yerel Z ekseni)
            Transform propeller = new GameObject("Propeller").transform;
            propeller.SetParent(plane.transform, false);
            propeller.localPosition = new Vector3(0f, 0f, 1.27f);

            CreateVisualPart(propeller, "Blade_V", Vector3.zero, new Vector3(0.1f, 1.1f, 0.03f), propMat);
            CreateVisualPart(propeller, "Blade_H", Vector3.zero, new Vector3(1.1f, 0.1f, 0.03f), propMat);
            CreateVisualPart(propeller, "Spinner", new Vector3(0f, 0f, 0.05f), new Vector3(0.14f, 0.14f, 0.12f), accentMat);

            var aircraft = plane.AddComponent<AircraftController>();

            // Private [SerializeField] alanları script'e dokunmadan bağla.
            var so = new SerializedObject(aircraft);
            SetObjectField(so, "_propeller", propeller);
            SetFloatField(so, "_groundHeight", 0f);
            so.ApplyModifiedPropertiesWithoutUndo();

            // Silahlar: kanat namluları + gövde altı roket rampası
            Transform muzzleL = CreateEmpty(plane.transform, "Muzzle_L", new Vector3(-1.1f, -0.05f, 0.75f));
            Transform muzzleR = CreateEmpty(plane.transform, "Muzzle_R", new Vector3(1.1f, -0.05f, 0.75f));
            Transform launcher = CreateEmpty(plane.transform, "RocketLauncher", new Vector3(0f, -0.35f, 0.8f));

            var weapon = plane.AddComponent<WeaponSystem>();
            var weaponSo = new SerializedObject(weapon);
            SerializedProperty muzzles = weaponSo.FindProperty("_muzzles");
            muzzles.arraySize = 2;
            muzzles.GetArrayElementAtIndex(0).objectReferenceValue = muzzleL;
            muzzles.GetArrayElementAtIndex(1).objectReferenceValue = muzzleR;
            SetObjectField(weaponSo, "_rocketLauncher", launcher);
            SetObjectField(weaponSo, "_tracerMaterial", GetOrCreateMaterial("FxTracer", new Color(1f, 0.78f, 0.25f), UnlitShader));
            SetObjectField(weaponSo, "_rocketBodyMaterial", GetOrCreateMaterial("FxRocketBody", new Color(0.85f, 0.85f, 0.8f)));
            SetObjectField(weaponSo, "_rocketTrailMaterial", GetOrCreateMaterial("FxRocketTrail", Color.white, ParticleUnlitShader));
            weaponSo.ApplyModifiedPropertiesWithoutUndo();

            return aircraft;
        }

        private static void CreateVisualPart(Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localScale = localScale;
            SetMaterial(part, material);
        }

        // ---------------------------------------------------------------- Kamera & HUD

        private static void SetupCamera(AircraftController aircraft)
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                var cameraGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                cameraGo.tag = "MainCamera";
                Undo.RegisterCreatedObjectUndo(cameraGo, "Create Main Camera");
                camera = cameraGo.GetComponent<Camera>();
            }

            Undo.RecordObject(camera, "Setup Chase Camera");
            camera.farClipPlane = Mathf.Max(camera.farClipPlane, 500f);

            var chase = camera.GetComponent<ChaseCameraController>();
            if (chase == null) chase = Undo.AddComponent<ChaseCameraController>(camera.gameObject);

            var so = new SerializedObject(chase);
            SetObjectField(so, "_target", aircraft);
            so.ApplyModifiedProperties();

            // Editörde de doğru görünmesi için kamerayı uçağın arkasına yerleştir.
            Undo.RecordObject(camera.transform, "Position Chase Camera");
            Transform t = aircraft.transform;
            camera.transform.position = t.position + new Vector3(0f, 2.2f, -7.5f);
            camera.transform.LookAt(t.position + t.forward * 6f);
        }

        private static void BuildHud(AircraftController aircraft)
        {
            var hudGo = new GameObject(HudName);
            Undo.RegisterCreatedObjectUndo(hudGo, "Create Game HUD");
            var hud = hudGo.AddComponent<MobileFlightHUD>();

            var so = new SerializedObject(hud);
            SetObjectField(so, "_aircraft", aircraft);
            SetObjectField(so, "_weapon", aircraft.GetComponent<WeaponSystem>());
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------------------------------------------------------------- Savaş efektleri & hedefler

        private static void BuildCombatFx()
        {
            var fxGo = new GameObject(FxName);
            Undo.RegisterCreatedObjectUndo(fxGo, "Create Combat FX");
            var fx = fxGo.AddComponent<CombatFx>();

            var so = new SerializedObject(fx);
            SetObjectField(so, "_particleMaterial", GetOrCreateMaterial("FxParticle", Color.white, ParticleUnlitShader));
            SetObjectField(so, "_debrisMaterial", GetOrCreateMaterial("FxDebris", Color.white, ParticleLitShader));
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildTargets()
        {
            Material red = GetOrCreateMaterial("TargetBalloonRed", new Color(0.9f, 0.15f, 0.12f));
            Material orange = GetOrCreateMaterial("TargetBalloonOrange", new Color(1f, 0.5f, 0.1f));
            Material stringMat = GetOrCreateMaterial("TargetString", new Color(0.95f, 0.95f, 0.9f));
            Material towerMat = GetOrCreateMaterial("TargetTower", new Color(0.85f, 0.35f, 0.1f));
            Material towerAccent = GetOrCreateMaterial("TargetTowerAccent", new Color(0.95f, 0.85f, 0.75f));

            var root = new GameObject(TargetsName);
            Undo.RegisterCreatedObjectUndo(root, "Create Test Targets");
            Transform parent = root.transform;

            // Masa üstü (masa yüzeyi y = 9.5)
            CreateBalloon(parent, "Balloon_Table", new Vector3(-34f, 9.5f, -25f), 4f, red, stringMat);
            CreateTower(parent, "Tower_Table", new Vector3(-24f, 9.5f, -25f), 3, towerMat, towerAccent);

            // Kitaplık önleri
            CreateBalloon(parent, "Balloon_ShelfNorth", new Vector3(-25f, 14f, 48f), 5f, orange, stringMat);
            CreateTower(parent, "Tower_ShelfNorthEast", new Vector3(20f, 0f, 47f), 5, towerMat, towerAccent);
            CreateBalloon(parent, "Balloon_ShelfWest", new Vector3(-48f, 18f, 4f), 5f, red, stringMat);

            // Havada süzülenler
            CreateFloatingBalloon(parent, "Balloon_Air1", new Vector3(0f, 15f, 25f), orange);
            CreateFloatingBalloon(parent, "Balloon_Air2", new Vector3(28f, 24f, -5f), red);
            CreateFloatingBalloon(parent, "Balloon_Air3", new Vector3(-5f, 30f, -12f), orange);
            CreateFloatingBalloon(parent, "Balloon_Air4", new Vector3(-45f, 36f, 40f), red);

            // Açık alanda kule
            CreateTower(parent, "Tower_Floor", new Vector3(48f, 0f, 12f), 6, towerMat, towerAccent);
        }

        /// <summary>Zemine/yüzeye ipiyle bağlı balon. anchor = ipin bağlandığı nokta.</summary>
        private static void CreateBalloon(Transform parent, string name, Vector3 anchor, float stringLength, Material balloonMat, Material stringMat)
        {
            const float radius = 1.8f;

            var balloon = new GameObject(name);
            balloon.transform.SetParent(parent, false);
            balloon.transform.position = anchor;

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            body.name = "Body";
            body.transform.SetParent(balloon.transform, false);
            body.transform.localPosition = new Vector3(0f, stringLength + radius, 0f);
            body.transform.localScale = new Vector3(radius * 2f, radius * 2.3f, radius * 2f);
            SetMaterial(body, balloonMat);

            GameObject rope = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rope.name = "String";
            Object.DestroyImmediate(rope.GetComponent<Collider>());
            rope.transform.SetParent(balloon.transform, false);
            rope.transform.localPosition = new Vector3(0f, stringLength * 0.5f, 0f);
            rope.transform.localScale = new Vector3(0.06f, stringLength * 0.5f, 0.06f);
            SetMaterial(rope, stringMat);

            ConfigureTarget(balloon, 25f, GetMaterialColor(balloonMat), 14, 1f, 0f, 0f);
        }

        private static void CreateFloatingBalloon(Transform parent, string name, Vector3 position, Material balloonMat)
        {
            const float radius = 2f;

            var balloon = new GameObject(name);
            balloon.transform.SetParent(parent, false);
            balloon.transform.position = position;

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            body.name = "Body";
            body.transform.SetParent(balloon.transform, false);
            body.transform.localScale = new Vector3(radius * 2f, radius * 2.3f, radius * 2f);
            SetMaterial(body, balloonMat);

            // Balon ağzı
            GameObject knot = GameObject.CreatePrimitive(PrimitiveType.Cube);
            knot.name = "Knot";
            Object.DestroyImmediate(knot.GetComponent<Collider>());
            knot.transform.SetParent(balloon.transform, false);
            knot.transform.localPosition = new Vector3(0f, -radius * 1.2f, 0f);
            knot.transform.localScale = new Vector3(0.35f, 0.35f, 0.35f);
            SetMaterial(knot, balloonMat);

            ConfigureTarget(balloon, 25f, GetMaterialColor(balloonMat), 14, 1f, 1.2f, 20f);
        }

        /// <summary>Üst üste daralan bloklardan maket kule.</summary>
        private static void CreateTower(Transform parent, string name, Vector3 basePosition, int levels, Material mainMat, Material accentMat)
        {
            var tower = new GameObject(name);
            tower.transform.SetParent(parent, false);
            tower.transform.position = basePosition;

            float y = 0f;
            for (int i = 0; i < levels; i++)
            {
                float width = Mathf.Lerp(4f, 2f, levels > 1 ? (float)i / (levels - 1) : 0f);
                const float height = 2.4f;

                GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                block.name = "Level_" + i;
                block.transform.SetParent(tower.transform, false);
                block.transform.localPosition = new Vector3(0f, y + height * 0.5f, 0f);
                block.transform.localScale = new Vector3(width, height, width);
                SetMaterial(block, i % 2 == 0 ? mainMat : accentMat);
                y += height;
            }

            GameObject top = GameObject.CreatePrimitive(PrimitiveType.Cube);
            top.name = "Top";
            top.transform.SetParent(tower.transform, false);
            top.transform.localPosition = new Vector3(0f, y + 0.9f, 0f);
            top.transform.localRotation = Quaternion.Euler(45f, 0f, 45f);
            top.transform.localScale = new Vector3(1.3f, 1.3f, 1.3f);
            SetMaterial(top, accentMat);

            ConfigureTarget(tower, 40f + levels * 15f, GetMaterialColor(mainMat), 20 + levels * 4, 1.2f + levels * 0.15f, 0f, 0f);
        }

        private static void ConfigureTarget(GameObject go, float health, Color debrisColor, int debrisCount, float explosionScale, float bobAmplitude, float spinSpeed)
        {
            var target = go.AddComponent<DestructibleTarget>();
            var so = new SerializedObject(target);
            SetFloatField(so, "_maxHealth", health);
            SetFloatField(so, "_explosionScale", explosionScale);
            SetFloatField(so, "_bobAmplitude", bobAmplitude);
            SetFloatField(so, "_spinSpeed", spinSpeed);
            SetFloatField(so, "_respawnDelay", 10f);
            so.FindProperty("_debrisColor").colorValue = debrisColor;
            so.FindProperty("_debrisCount").intValue = debrisCount;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Transform CreateEmpty(Transform parent, string name, Vector3 localPosition)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPosition;
            return t;
        }

        // ---------------------------------------------------------------- Yardımcılar

        private static void RemoveExisting(string name)
        {
            GameObject existing = GameObject.Find(name);
            if (existing != null) Undo.DestroyObjectImmediate(existing);
        }

        private static Material GetOrCreateMaterial(string name, Color color, string shaderName = LitShader)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;

            EnsureFolder(MaterialFolder);

            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning("[Airfix] Shader bulunamadı: " + shaderName + "; Standard shader kullanılıyor.");
                shader = Shader.Find("Standard");
            }

            material = new Material(shader) { name = name };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.25f);

            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;

            int slash = path.LastIndexOf('/');
            string parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }

        private static void SetMaterial(GameObject go, Material material)
        {
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null) renderer.sharedMaterial = material;
        }

        private static void SetObjectField(SerializedObject so, string fieldName, Object value)
        {
            SerializedProperty property = so.FindProperty(fieldName);
            if (property != null) property.objectReferenceValue = value;
            else Debug.LogWarning("[Airfix] Alan bulunamadı: " + so.targetObject.GetType().Name + "." + fieldName);
        }

        private static void SetFloatField(SerializedObject so, string fieldName, float value)
        {
            SerializedProperty property = so.FindProperty(fieldName);
            if (property != null) property.floatValue = value;
            else Debug.LogWarning("[Airfix] Alan bulunamadı: " + so.targetObject.GetType().Name + "." + fieldName);
        }

        private static Color GetMaterialColor(Material material)
        {
            if (material.HasProperty("_BaseColor")) return material.GetColor("_BaseColor");
            if (material.HasProperty("_Color")) return material.GetColor("_Color");
            return Color.white;
        }
    }
}
