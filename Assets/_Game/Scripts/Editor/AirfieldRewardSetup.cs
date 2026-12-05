using System.Collections.Generic;
using AirfixDogfighter.Cameras;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/5. Maket Hava Üssü ve 3D Ödülleri Kur" (Blender modelleri: Assets/_Game/Models):
    ///  • Materyaller: MiniatureAirfield.fbx ve Pickup_*.fbx gömülü materyalleri Assets/_Game/Materials/{Airfield,Pickups} altında
    ///    URP Lit'e çevrilir (doku, metalik/pürüzsüzlük, emission, saydam cam) ve FBX'e remap edilir.
    ///  • Ödüller: Resources/AirfixRewardModels.asset (RewardModelLibrary) doldurulur → yıldız/Mihver haçı taşıyıcıları ile
    ///    Tamir/Yakıt/Cephane kutuları çalışma anında bu modelleri kullanır ("Airfix/11" yalnızca bu adımı sahnesiz çalıştırır).
    ///  • Sahne: çalışma odasındaki "Airfix_LibraryRunway" objesinin YALNIZCA içeriği (eski düz siyah karton pist) maket hava
    ///    üssüyle değiştirilir; konum/yön korunur. Pist BoxCollider'ı tek parça ve asfalt üst yüzeyinde (tekerlek takılmaz);
    ///    hangar kabuğu/kum torbaları/variller MeshCollider, kule BoxCollider; çizgi, lamba, rüzgâr tulumu collider'sız.
    ///    Oyuncu pist başına, tekerlekleri asfaltın üstüne yeniden oturtulur; takip kamerası arkasına alınır.
    ///    Duvar, banyo, kapı ve konak objelerine dokunulmaz. Tekrar çalıştırmak güvenlidir.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string BattleScenePath = "Assets/_Game/Scenes/VictorianAirfixBattle.unity";
        private const string ModelsFolder = "Assets/_Game/Models";
        private const string TextureFolder = ModelsFolder + "/Textures";
        private const string AirfieldFbx = ModelsFolder + "/MiniatureAirfield.fbx";
        private const string AirfieldMaterialFolder = "Assets/_Game/Materials/Airfield";
        private const string PickupMaterialFolder = "Assets/_Game/Materials/Pickups";
        private const string RewardLibraryPath = "Assets/_Game/Resources/" + RewardModelLibrary.ResourceName + ".asset";
        private const string AirfieldChildName = "MiniatureAirfield";

        private const float AirfieldLength = 20f;            // Blender'da pist asfaltı 20 × 5 birim (1:1 içe aktarılır)
        private const float AirfieldSurface = 0.14f;         // asfalt üst yüzeyi (ahşap taban 0.12 + asfalt 0.02)
        private const float AirfieldBaseWidth = 6.6f;
        private const float AirfieldBaseFront = -0.6f;       // ahşap taban: z −0.6 … 20.6
        private const float AirfieldBaseBack = 20.6f;

        private struct MatSpec
        {
            public float Metallic, Smoothness, Emission, Alpha;
            public string Texture;
            public Color? Color;
            public MatSpec(float metallic, float smoothness, string texture = null, float emission = 0f, float alpha = 1f, Color? color = null)
            {
                Metallic = metallic; Smoothness = smoothness; Texture = texture; Emission = emission; Alpha = alpha; Color = color;
            }
        }

        private static readonly Dictionary<string, MatSpec> AirfieldSpecs = new Dictionary<string, MatSpec>
        {
            { "Airfield_Wood", new MatSpec(0f, 0.3f, "Airfield_Wood") },
            { "Airfield_Asphalt", new MatSpec(0f, 0.15f, "Airfield_Asphalt") },
            { "Airfield_Concrete", new MatSpec(0f, 0.2f, "Airfield_Concrete") },
            { "Airfield_Corrugated", new MatSpec(0.55f, 0.5f, "Airfield_Corrugated") },
            { "Airfield_Burlap", new MatSpec(0f, 0.1f, "Airfield_Burlap") },
            { "Airfield_PaintWhite", new MatSpec(0f, 0.45f) },
            { "Airfield_PaintYellow", new MatSpec(0f, 0.45f) },
            { "Airfield_DarkMetal", new MatSpec(0.75f, 0.55f) },
            { "Airfield_Glass", new MatSpec(0f, 0.95f, alpha: 0.35f, color: new Color(0.7f, 0.86f, 0.93f)) },
            { "Airfield_LightWhite", new MatSpec(0f, 0.8f, emission: 3f, color: new Color(1f, 0.9f, 0.65f)) },
            { "Airfield_LightGreen", new MatSpec(0f, 0.8f, emission: 3f, color: new Color(0.2f, 1f, 0.35f)) },
            { "Airfield_LightRed", new MatSpec(0f, 0.8f, emission: 3f, color: new Color(1f, 0.15f, 0.1f)) },
            { "Airfield_SockRed", new MatSpec(0f, 0.35f) },
            { "Airfield_SockWhite", new MatSpec(0f, 0.35f) },
            { "Airfield_BarrelRed", new MatSpec(0.55f, 0.55f) },
            { "Airfield_BarrelOlive", new MatSpec(0.5f, 0.5f) },
            { "Airfield_RoofTar", new MatSpec(0f, 0.2f) },
        };

        // Ödüller: Tamir/Yakıt materyallerinde emission açık (AirfixPickup hafif parıltı darbesi verir)
        private static readonly Dictionary<string, MatSpec> PickupSpecs = new Dictionary<string, MatSpec>
        {
            { "Pickup_Gold", new MatSpec(1f, 0.75f, emission: 0.35f, color: new Color(1f, 0.78f, 0.32f)) },
            { "Pickup_GoldDark", new MatSpec(1f, 0.65f, emission: 0.15f, color: new Color(0.78f, 0.55f, 0.2f)) },
            { "Pickup_CrossRed", new MatSpec(0.3f, 0.65f, emission: 0.3f, color: new Color(0.82f, 0.08f, 0.06f)) },
            { "Pickup_CrossBlack", new MatSpec(0.5f, 0.7f) },
            { "Pickup_CrossWhite", new MatSpec(0f, 0.5f, emission: 0.001f) },
            { "Pickup_JerrycanRed", new MatSpec(0.6f, 0.6f, emission: 0.001f, color: new Color(0.72f, 0.12f, 0.08f)) },
            { "Pickup_Steel", new MatSpec(1f, 0.7f, emission: 0.001f) },
            { "Pickup_DarkMetal", new MatSpec(0.8f, 0.6f, emission: 0.001f) },
            { "Pickup_CaseKhaki", new MatSpec(0f, 0.3f, emission: 0.001f) },
            // Cephane sandığı (Pickup_Ammo.fbx): koyu askeri yeşil boyalı ahşap + metal köşebent, pirinç kilit, sarı şerit/roket ikonu
            { "Pickup_AmmoOlive", new MatSpec(0f, 0.3f, "Pickup_AmmoOlive", emission: 0.001f) },
            { "Pickup_AmmoOliveMetal", new MatSpec(0.7f, 0.5f, emission: 0.001f, color: new Color(0.11f, 0.13f, 0.08f)) },
            { "Pickup_Brass", new MatSpec(1f, 0.72f, emission: 0.001f, color: new Color(0.85f, 0.62f, 0.26f)) },
            { "Pickup_AmmoYellow", new MatSpec(0f, 0.5f, emission: 0.35f, color: new Color(0.98f, 0.78f, 0.1f)) },
            { "Pickup_Copper", new MatSpec(1f, 0.65f, emission: 0.001f, color: new Color(0.8f, 0.4f, 0.22f)) },
        };

        private static readonly string[] PickupModelNames = { "Pickup_Star", "Pickup_AxisCross", "Pickup_Fuel", "Pickup_Repair", "Pickup_Ammo" };

        // ================================================================ Menü

        [MenuItem("Airfix/5. Maket Hava Üssü ve 3D Ödülleri Kur", false, 5)]
        public static void SetupAirfieldAndRewards()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != BattleScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            }

            string mats = ConvertFbxMaterials(AirfieldFbx, AirfieldMaterialFolder, AirfieldSpecs);
            foreach (string n in PickupModelNames)
            {
                mats += "; " + ConvertFbxMaterials(ModelsFolder + "/" + n + ".fbx", PickupMaterialFolder, PickupSpecs);
            }
            string library = BuildRewardLibrary();

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Maket Hava Üssü");
            int undoGroup = Undo.GetCurrentGroup();
            string airfield = ReplaceLibraryRunwayWithAirfield(scene);
            Undo.CollapseUndoOperations(undoGroup);

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            Debug.Log("[Airfix] Maket hava üssü ve 3D ödüller:\n  Materyaller: " + mats + "\n  Ödül kütüphanesi: " + library +
                      "\n  Sahne: " + airfield + "\n" + (saved ? "Kaydedildi: " + scene.path : "KAYDEDİLEMEDİ: " + scene.path));
        }

        /// <summary>
        /// Yalnızca 3D ödül modellerini yeniler (Pickup_*.fbx materyalleri + Resources/AirfixRewardModels.asset); sahneye
        /// dokunmaz. Yeni Pickup_Ammo (cephane sandığı) gibi bir model eklendiğinde hava üssünü yeniden kurmadan çalıştırılır.
        /// </summary>
        [MenuItem("Airfix/11. 3D Ödül Modellerini Yenile (Cephane Sandığı)", false, 11)]
        public static void RefreshRewardModels()
        {
            string mats = "";
            foreach (string n in PickupModelNames)
            {
                mats += (mats.Length > 0 ? "; " : "") + ConvertFbxMaterials(ModelsFolder + "/" + n + ".fbx", PickupMaterialFolder, PickupSpecs);
            }
            Debug.Log("[Airfix] 3D ödül modelleri:\n  Materyaller: " + mats + "\n  Ödül kütüphanesi: " + BuildRewardLibrary());
        }

        // ================================================================ Materyaller

        private static string ConvertFbxMaterials(string fbx, string folder, Dictionary<string, MatSpec> specs)
        {
            var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (importer == null) return fbx + " yok";
            EnsureFolder(folder);
            Shader lit = Shader.Find(LitShader);
            var map = importer.GetExternalObjectMap();
            int created = 0, remapped = 0;
            bool changed = false;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbx))
            {
                if (!(o is Material source)) continue;
                string name = source.name;
                string path = folder + "/" + name + ".mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    MatSpec spec = specs.TryGetValue(name, out MatSpec s) ? s : new MatSpec(0f, 0.4f);
                    material = new Material(lit) { name = name, enableInstancing = true };
                    Color color = spec.Color ?? GetMaterialColor(source);
                    Texture2D tex = spec.Texture != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(TextureFolder + "/" + spec.Texture + ".png") : null;
                    if (tex != null)
                    {
                        material.SetTexture("_BaseMap", tex);
                        color = Color.white;
                    }
                    color.a = spec.Alpha;
                    material.SetColor("_BaseColor", color);
                    material.SetFloat("_Metallic", spec.Metallic);
                    material.SetFloat("_Smoothness", spec.Smoothness);
                    if (spec.Emission > 0f)
                    {
                        material.EnableKeyword("_EMISSION");
                        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                        Color e = spec.Emission < 0.01f ? Color.black : new Color(color.r, color.g, color.b) * spec.Emission;
                        material.SetColor("_EmissionColor", e);
                    }
                    if (spec.Alpha < 1f) MakeTransparent(material);
                    AssetDatabase.CreateAsset(material, path);
                    created++;
                }

                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), name);
                if (!map.TryGetValue(id, out Object mapped) || mapped != material)
                {
                    importer.AddRemap(id, material);
                    changed = true;
                    remapped++;
                }
            }
            if (changed) importer.SaveAndReimport();
            AssetDatabase.SaveAssets();
            return System.IO.Path.GetFileNameWithoutExtension(fbx) + ": " + created + " yeni, " + remapped + " remap";
        }

        private static void MakeTransparent(Material m)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }

        // ================================================================ Ödül kütüphanesi

        private static string BuildRewardLibrary()
        {
            EnsureFolder("Assets/_Game/Resources");
            var library = AssetDatabase.LoadAssetAtPath<RewardModelLibrary>(RewardLibraryPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<RewardModelLibrary>();
                AssetDatabase.CreateAsset(library, RewardLibraryPath);
            }

            var so = new SerializedObject(library);
            var report = new List<string>();
            foreach (var pair in new[] { ("_star", "Pickup_Star"), ("_axisCross", "Pickup_AxisCross"), ("_fuel", "Pickup_Fuel"), ("_repair", "Pickup_Repair"), ("_ammo", "Pickup_Ammo") })
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelsFolder + "/" + pair.Item2 + ".fbx");
                MeshFilter filter = model != null ? model.GetComponentInChildren<MeshFilter>(true) : null;
                var renderer = filter != null ? filter.GetComponent<MeshRenderer>() : null;
                if (filter == null || filter.sharedMesh == null || renderer == null)
                {
                    report.Add(pair.Item2 + " yok");
                    continue;
                }

                // Mesh → model kökü dönüşü (Blender Z-yukarı: kök/alt obje 270° X); sınırlar bu eksende
                Quaternion rotation = filter.transform == model.transform
                    ? model.transform.localRotation
                    : model.transform.localRotation * filter.transform.localRotation;
                Bounds b = filter.sharedMesh.bounds;
                Vector3 size = rotation * b.size;
                size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));

                SerializedProperty p = so.FindProperty(pair.Item1);
                p.FindPropertyRelative("Mesh").objectReferenceValue = filter.sharedMesh;
                SerializedProperty mats = p.FindPropertyRelative("Materials");
                Material[] shared = renderer.sharedMaterials;
                mats.arraySize = shared.Length;
                for (int i = 0; i < shared.Length; i++) mats.GetArrayElementAtIndex(i).objectReferenceValue = shared[i];
                p.FindPropertyRelative("Rotation").quaternionValue = rotation;
                p.FindPropertyRelative("Center").vector3Value = b.center;
                p.FindPropertyRelative("Size").vector3Value = size;
                report.Add(pair.Item2 + " (" + shared.Length + " materyal, " + filter.sharedMesh.triangles.Length / 3 + " üçgen)");
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            return string.Join(", ", report);
        }

        // ================================================================ Hava üssü

        /// <summary>Pist kökünün içini (eski karton pist parçaları) hava üssü modeliyle değiştirir; kök konumu/yönü korunur.</summary>
        private static string ReplaceLibraryRunwayWithAirfield(Scene scene)
        {
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform library = wingsGo != null ? wingsGo.transform.Find(LibraryWing) : null;
            Transform runway = library != null ? library.Find(RunwayName) : null;
            if (runway == null) return RunwayName + " yok — önce '2. Savaş Sahnesini Güncelle' pisti kurmalı";
            GameObject playerGo = FindSceneRoot(scene, PlayerName);
            if (playerGo == null || playerGo.GetComponent<AircraftController>() == null) return PlayerName + " yok";

            // Mevcut plan: kök = pist başlangıç kenarı ortası, ileri = kalkış yönü; eski pistin uzunluğu "Board" ölçeğinden
            Transform board = runway.Find("Board");
            if (board != null && board.localScale.z - 0.8f < AirfieldLength - 0.01f)
                return "mevcut pist " + (board.localScale.z - 0.8f).ToString("0") + " birim; hava üssü 20 birim ister — atlandı";

            if (!PopulateAirfield(runway)) return AirfieldFbx + " yüklenemedi";

            Physics.SyncTransforms();
            string blocked = CheckAirfieldClearance(runway, playerGo);
            string tanks = MoveTankPatrolsOffAirfield(scene, runway);

            Vector3 dir = runway.forward;
            Vector3 planePos = runway.position + dir * RunwayPlaneOffset + Vector3.up * (AirfieldSurface + PlaneBottomOffset + 0.03f);
            Undo.RecordObject(playerGo.transform, "Move Player To Airfield");
            playerGo.transform.SetPositionAndRotation(planePos, Quaternion.LookRotation(dir, Vector3.up));

            int cameras = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (ChaseCameraController chase in root.GetComponentsInChildren<ChaseCameraController>(true))
                {
                    Undo.RecordObject(chase.transform, "Position Chase Camera");
                    chase.transform.position = playerGo.transform.TransformPoint(new Vector3(0f, RunwayCameraUp, -RunwayCameraBack));
                    chase.transform.LookAt(planePos + dir * 6f);
                    cameras++;
                }
            }

            return "pist içeriği maket hava üssüyle değiştirildi (" + runway.position.ToString("F1") + "), oyuncu asfaltta (y " +
                   planePos.y.ToString("F2") + ")" + (cameras > 0 ? ", kamera arkasında" : "") +
                   (blocked.Length > 0 ? "; ÇAKIŞMA: " + blocked : "; hangar/kule/tulum çevresi boş") + "; " + tanks;
        }

        private const float TankPatrolHalf = 6f;      // hava üssü yanındaki tankın yeni devriye yarı genişliği
        private const float AirfieldTankMargin = 3f;

        /// <summary>
        /// Devriye alanı hava üssüyle (pist + hangar + kule) kesişen tankları üssten uzağa, desteklenen ve boş zemine kaydırır;
        /// devriye merkezi/genişliği güncellenir (tank pistin üstünde dolaşıp kalkışı engellemesin, hangarın içine girmesin).
        /// </summary>
        private static string MoveTankPatrolsOffAirfield(Scene scene, Transform runway)
        {
            Transform model = runway.Find(AirfieldChildName);
            if (model == null || !TryGetRendererBounds(model, out Bounds field)) return "tank denetimi atlandı";
            field.Expand(new Vector3(AirfieldTankMargin * 2f, 0f, AirfieldTankMargin * 2f));

            int moved = 0, kept = 0;
            var notes = new List<string>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (AI.ToyTankAI tank in root.GetComponentsInChildren<AI.ToyTankAI>(true))
                {
                    var so = new SerializedObject(tank);
                    SerializedProperty center = so.FindProperty("_patrolCenter");
                    SerializedProperty extents = so.FindProperty("_patrolExtents");
                    Vector3 c = center.vector3Value == Vector3.zero ? tank.transform.position : center.vector3Value;
                    Vector2 e = extents.vector2Value;
                    if (Mathf.Abs(c.y - field.center.y) > 10f || !RectHitsBounds(c, e, field)) continue;

                    Vector3 away = Vector3.ProjectOnPlane(c - field.center, Vector3.up);
                    away = away.sqrMagnitude > 0.01f ? away.normalized : -runway.right;
                    var half = new Vector2(TankPatrolHalf, TankPatrolHalf);
                    bool found = false;
                    Vector3 spot = c;
                    for (float d = 0f; d <= 40f && !found; d += 2f)
                    {
                        for (int a = 0; a < 5 && !found; a++)
                        {
                            Vector3 dir = Quaternion.Euler(0f, (a == 0 ? 0 : (a % 2 == 1 ? 1 : -1) * ((a + 1) / 2) * 30f), 0f) * away;
                            Vector3 p = c + dir * d;
                            if (RectHitsBounds(p, half, field)) continue;
                            if (!TrySupportedTankSpot(p, runway, tank.transform, out Vector3 ground)) continue;
                            spot = ground;
                            found = true;
                        }
                    }
                    if (!found)
                    {
                        kept++;
                        notes.Add(tank.name + " için boş yer yok");
                        continue;
                    }

                    Undo.RecordObject(tank.transform, "Move Tank Off Airfield");
                    tank.transform.position = spot;
                    center.vector3Value = spot;
                    extents.vector2Value = half;
                    so.ApplyModifiedProperties();
                    moved++;
                    notes.Add(tank.name + " → " + spot.ToString("F0"));
                }
            }
            return moved + kept == 0 ? "devriyesi üsse taşan tank yok" : "tanklar: " + string.Join(", ", notes);
        }

        private static bool RectHitsBounds(Vector3 c, Vector2 half, Bounds b)
        {
            return c.x + half.x > b.min.x && c.x - half.x < b.max.x && c.z + half.y > b.min.z && c.z - half.y < b.max.z;
        }

        /// <summary>Düz zemin (üss dışı) ve tank gövdesi kadar boş hacim.</summary>
        private static bool TrySupportedTankSpot(Vector3 p, Transform runway, Transform tank, out Vector3 ground)
        {
            ground = p;
            if (!Physics.Raycast(new Vector3(p.x, p.y + 6f, p.z), Vector3.down, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (hit.normal.y < 0.95f || Mathf.Abs(hit.point.y - p.y) > 1.5f || hit.collider.transform.IsChildOf(runway)) return false;
            ground = hit.point;
            foreach (Collider c in Physics.OverlapBox(ground + Vector3.up * 1.6f, new Vector3(2.5f, 1.3f, 2.5f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            {
                if (c.attachedRigidbody != null || c.transform.IsChildOf(tank)) continue;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Kökün tüm çocuklarını siler ve hava üssü modelini (prefab bağlantılı) koyar; collider ve statik bayrakları kurar.
        /// VictorianSceneSetup.BuildRunwayVisual da (20 birimlik pistlerde) bunu kullanır.
        /// </summary>
        private static bool PopulateAirfield(Transform runway)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(AirfieldFbx);
            if (model == null) return false;

            for (int i = runway.childCount - 1; i >= 0; i--) Undo.DestroyObjectImmediate(runway.GetChild(i).gameObject);

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, runway.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(instance, "Create Miniature Airfield");
            instance.name = AirfieldChildName;
            instance.transform.SetParent(runway, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            // Tekerlek yüzeyi: tek parça kutu, üstü asfalt kotunda (parça birleşim yeri yok → takılma yok)
            var surface = new GameObject("RunwaySurfaceCollider");
            Undo.RegisterCreatedObjectUndo(surface, "Runway Collider");
            surface.transform.SetParent(runway, false);
            var box = surface.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, AirfieldSurface * 0.5f, (AirfieldBaseFront + AirfieldBaseBack) * 0.5f);
            box.size = new Vector3(AirfieldBaseWidth, AirfieldSurface, AirfieldBaseBack - AirfieldBaseFront);

            foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
            {
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
                var r = t.GetComponent<MeshRenderer>();
                if (r == null) continue;
                string n = t.name;
                bool flat = n.StartsWith("Runway_") || n.StartsWith("Windsock_Seg") || n.StartsWith("Tower_Mullion") ||
                            n.StartsWith("Tower_Rail") || n.StartsWith("Tower_Post") || n == "Tower_Beacon" || n == "Tower_Mast";
                if (flat) r.shadowCastingMode = ShadowCastingMode.Off;

                if (n == "Hangar_Shell" || n == "Hangar_Ribs" || n == "Hangar_BackWall" || n.StartsWith("Sandbags_") || n == "Barrels_Fuel")
                {
                    t.gameObject.AddComponent<MeshCollider>();
                }
                else if (n == "Apron_Slab" || n == "Hangar_Floor" || n.StartsWith("Hangar_DoorPanel") || n == "Tower_Base" || n == "Tower_Deck" ||
                         n == "Tower_Cab" || n == "Tower_CabGlass" || n == "Tower_Roof" || n == "Tower_Stair" || n == "Windsock_Pole" ||
                         n == "Windsock_Base" || n.StartsWith("Hangar_RoofVent"))
                {
                    t.gameObject.AddComponent<BoxCollider>();
                }
            }
            GameObjectUtility.SetStaticEditorFlags(surface, StaticEditorFlags.BatchingStatic);
            return true;
        }

        /// <summary>Hangar, kule ve rüzgâr tulumu bloklarının duvar/mobilya ile çakışmasını denetler (yalnızca rapor).</summary>
        private static string CheckAirfieldClearance(Transform runway, GameObject playerGo)
        {
            var blocked = new List<string>();
            Transform model = runway.Find(AirfieldChildName);
            foreach (string group in new[] { "Hangar_Shell", "Tower_Base", "Tower_CabGlass", "Windsock_Pole", "Sandbags_HangarSide", "Barrels_Fuel" })
            {
                Transform part = model != null ? model.Find(group) : null;
                var r = part != null ? part.GetComponent<Renderer>() : null;
                if (r == null) continue;
                Bounds b = r.bounds;
                Vector3 half = b.extents;
                Vector3 center = b.center + Vector3.up * 0.15f;   // zemin/halıya değmesin
                half.y = Mathf.Max(0.05f, half.y - 0.15f);
                foreach (Collider c in Physics.OverlapBox(center, half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (c.transform.IsChildOf(runway) || c.attachedRigidbody != null || c.transform.IsChildOf(playerGo.transform)) continue;
                    if (c.bounds.max.y < b.min.y + 0.4f) continue;   // halı / kilim
                    blocked.Add(group + "↔" + c.name);
                }
            }
            return string.Join(", ", blocked);
        }
    }
}
