using System.Collections.Generic;
using AirfixDogfighter.AI;
using AirfixDogfighter.Flight;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    public enum GroundModelKind { Tank, Soldier, AaTurret }

    /// <summary>
    /// Blender'dan gelen 3D yer hedefi modelleri (Assets/_Game/Models: ToyTank, ToySoldier, AATurret) için birim prefab'ları kurar
    /// ve savaş sahnesindeki eski kutu/silindir tank, asker ve uçaksavarları bunlarla değiştirir.
    ///
    ///  • Materyaller: FBX'e gömülü materyaller renkleri korunarak Assets/_Game/Materials/GroundModels altında URP Lit materyallere
    ///    dönüştürülür, metalik/pürüzsüzlük değerleri atanır ve FBX import ayarına remap edilir (pembe/yanlış shader olmaz).
    ///  • Prefab'lar (Assets/_Game/Prefabs/GroundTargets): oyun ölçeğine normalize (asker ≈ 1.4, tank ≈ 4.0 boy (namlu dahil), uçaksavar ≈ 1.8 en;
    ///    1 m = 10 birim), pivot tabanda, katı BoxCollider + kinematik Rigidbody. "Turret_Rotator" ve "Gun_Elevation" düz eksenli
    ///    TurretPivot / BarrelPivot altına alınır (ToyTankAI: taret Y ekseninde döner, namlu X ekseninde kalkar). Aynı malzemeli
    ///    parçalar mobil için birleştirilir (tank ~230 renderer → birkaç renderer).
    ///  • Sahne adımı yalnızca GroundUnits / WingUnits / MissionUnits altındaki tank, asker ve uçaksavar birimlerine dokunur; duvar,
    ///    banyo, kapı ve konak objeleri değişmez. Tekrar çalıştırmak güvenlidir (değiştirilmiş birimler atlanır).
    /// </summary>
    public static class GroundModelUnits
    {
        public const string ModelChildName = "Model3D";

        private const string ScenePath = "Assets/_Game/Scenes/VictorianAirfixBattle.unity";
        private const string ModelFolder = "Assets/_Game/Models";
        private const string MaterialFolder = "Assets/_Game/Materials/GroundModels";
        private const string PrefabFolder = "Assets/_Game/Prefabs/GroundTargets";
        private const string MeshFolder = PrefabFolder + "/Meshes";
        private const string TracerPath = "Assets/_Game/Materials/Villa/Fx_EnemyTracer.mat";

        private const float TankLength = 4.0f;   // namlu dahil; gövde ≈ 3 (eski kutu tank ≈ 2.9)
        private const float SoldierHeight = 1.4f;
        private const float AaWidth = 1.8f;
        private const float UpperFloorY = 25f;     // bunun üstündeki birimler üst kat sayılır (zemin ≈ 0, masalar ≈ 6–12)
        private const int UpperAaCount = 3;

        private static readonly string[] UnitRoots = { "GroundUnits", "WingUnits", "MissionUnits" };

        // Blender'daki PBR değerleri (mobil sahnede yansıma probu az olduğundan metaller biraz yumuşatıldı)
        private static readonly Dictionary<string, Vector2> MetallicSmoothness = new Dictionary<string, Vector2>
        {
            { "OliveDrab_Paint", new Vector2(0.35f, 0.45f) },
            { "Gunmetal_Dark", new Vector2(0.7f, 0.5f) },
            { "Brass", new Vector2(0.85f, 0.72f) },
            { "Barrel_Steel", new Vector2(0.8f, 0.65f) },
            { "Seat_Leather", new Vector2(0f, 0.35f) },
            { "ArmyMan_GreenPlastic", new Vector2(0f, 0.72f) },
            { "Tank_Camo_OD", new Vector2(0.3f, 0.42f) },
            { "Track_Rubber", new Vector2(0f, 0.12f) },
            { "Gun_Steel", new Vector2(0.8f, 0.62f) },
            { "Dark_Steel", new Vector2(0.7f, 0.5f) },
            { "Insignia_White", new Vector2(0f, 0.45f) },
            { "Headlight_Glass", new Vector2(0f, 0.9f) },
        };

        // ================================================================ Menü

        [MenuItem("Airfix/4. Yer Hedeflerini 3D Modellerle Değiştir", false, 4)]
        public static void ReplaceGroundTargets()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            string materials = EnsureMaterials();
            string prefabs = BuildPrefabs();

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Yer Hedeflerini 3D Modellerle Değiştir");
            int undoGroup = Undo.GetCurrentGroup();

            string units = ReplaceUnits(scene);

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            Debug.Log("[Airfix] 3D yer hedefleri:\n  Materyaller: " + materials + "\n  Prefab'lar: " + prefabs + "\n  Sahne: " + units +
                      "\n" + (saved ? "Kaydedildi: " + scene.path : "KAYDEDİLEMEDİ: " + scene.path));
        }

        // ================================================================ Diğer kuruculardan kullanım

        /// <summary>Prefab varsa birimi oluşturur (VictorianSceneSetup tekrar çalıştırıldığında kutu modeller geri gelmesin).</summary>
        public static GameObject TryInstantiate(GroundModelKind kind, Transform parent, string name, Vector3 position, float yaw, AircraftController player)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(kind));
            if (prefab == null) return null;

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.name = name;
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            var ai = go.GetComponent<EnemyUnitBase>();
            if (ai != null && player != null)
            {
                var so = new SerializedObject(ai);
                SetObject(so, "_player", player);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            return go;
        }

        private static string PrefabPath(GroundModelKind kind) => PrefabFolder + "/" + PrefabName(kind) + ".prefab";

        private static string PrefabName(GroundModelKind kind) =>
            kind == GroundModelKind.Tank ? "ToyTankUnit" : kind == GroundModelKind.Soldier ? "ToySoldierUnit" : "AATurretUnit";

        private static string FbxPath(GroundModelKind kind) =>
            ModelFolder + "/" + (kind == GroundModelKind.Tank ? "ToyTank" : kind == GroundModelKind.Soldier ? "ToySoldier" : "AATurret") + ".fbx";

        // ================================================================ 1. Materyaller (URP Lit)

        private static string EnsureMaterials()
        {
            EnsureFolder(MaterialFolder);
            Shader lit = Shader.Find(LitShader);
            int created = 0, remapped = 0;
            foreach (GroundModelKind kind in new[] { GroundModelKind.Tank, GroundModelKind.Soldier, GroundModelKind.AaTurret })
            {
                string fbx = FbxPath(kind);
                var importer = AssetImporter.GetAtPath(fbx) as ModelImporter;
                if (importer == null) return fbx + " bulunamadı";

                var existingMap = importer.GetExternalObjectMap();
                var embedded = new List<Material>();
                foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbx))
                {
                    if (o is Material mat) embedded.Add(mat);
                }

                bool changed = false;
                foreach (Material source in embedded)
                {
                    string matName = source.name;
                    string path = MaterialFolder + "/" + System.IO.Path.GetFileNameWithoutExtension(fbx) + "_" + matName + ".mat";
                    var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (material == null)
                    {
                        material = new Material(lit) { name = System.IO.Path.GetFileNameWithoutExtension(path) };
                        Color color = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor")
                                    : source.HasProperty("_Color") ? source.GetColor("_Color") : Color.gray;
                        color.a = 1f;
                        material.SetColor("_BaseColor", color);
                        Vector2 ms = MetallicSmoothness.TryGetValue(matName, out Vector2 v) ? v : new Vector2(0f, 0.4f);
                        material.SetFloat("_Metallic", ms.x);
                        material.SetFloat("_Smoothness", ms.y);
                        material.enableInstancing = true;
                        AssetDatabase.CreateAsset(material, path);
                        created++;
                    }

                    var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), matName);
                    if (!existingMap.TryGetValue(id, out Object mapped) || mapped != material)
                    {
                        importer.AddRemap(id, material);
                        changed = true;
                        remapped++;
                    }
                }
                if (changed) importer.SaveAndReimport();
            }
            AssetDatabase.SaveAssets();
            return created + " URP Lit materyal oluşturuldu, " + remapped + " FBX materyali yeniden eşlendi";
        }

        // ================================================================ 2. Prefab'lar

        private static string BuildPrefabs()
        {
            EnsureFolder(PrefabFolder);
            EnsureFolder(MeshFolder);
            var tracer = AssetDatabase.LoadAssetAtPath<Material>(TracerPath);
            var report = new System.Text.StringBuilder();
            foreach (GroundModelKind kind in new[] { GroundModelKind.Tank, GroundModelKind.Soldier, GroundModelKind.AaTurret })
            {
                try
                {
                    report.Append(BuildPrefab(kind, tracer)).Append("; ");
                }
                catch (System.Exception e)
                {
                    // Yarım kalan geçici kurulum objesi sahnede kalmasın
                    GameObject leftover = GameObject.Find(PrefabName(kind));
                    if (leftover != null && leftover.transform.parent == null) Object.DestroyImmediate(leftover);
                    report.Append(PrefabName(kind)).Append(" HATA: ").Append(e.Message).Append("; ");
                    Debug.LogException(e);
                }
            }
            AssetDatabase.SaveAssets();
            return report.ToString();
        }

        private static string BuildPrefab(GroundModelKind kind, Material tracer)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath(kind));
            if (source == null) return FbxPath(kind) + " yok";

            var root = new GameObject(PrefabName(kind));
            Transform model = new GameObject(ModelChildName).transform;
            model.SetParent(root.transform, false);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.transform.SetParent(model, false);

            Transform turretPivot = null, barrelPivot = null, muzzle;
            if (kind == GroundModelKind.Soldier)
            {
                // Tüfek namlusunun ucu (Blender: x 0.088, y -1.05, z 1.535 → Unity: -x, z↔y, -y)
                muzzle = Empty(instance.transform, "RifleMuzzle", new Vector3(-0.088f, 1.535f, 1.07f));
            }
            else
            {
                Transform rotator = FindDeep(instance.transform, "Turret_Rotator");
                Transform elevation = FindDeep(instance.transform, "Gun_Elevation");
                if (rotator == null || elevation == null)
                {
                    Object.DestroyImmediate(root);
                    return PrefabName(kind) + ": Turret_Rotator / Gun_Elevation bulunamadı";
                }

                // Taret pivotu: düz (Y yukarı), namlunun yatay yönüne bakar → sonra gövdenin önüne (+Z) çevrilir
                Vector3 dir = BarrelDirection(kind, model);
                turretPivot = new GameObject("TurretPivot").transform;
                turretPivot.SetParent(model, false);
                turretPivot.SetPositionAndRotation(rotator.position, Quaternion.LookRotation(Flat(dir), Vector3.up));
                rotator.SetParent(turretPivot, true);
                turretPivot.rotation = Quaternion.identity;

                // Namlu pivotu: namlu ekseninde → sonra yatay (AI eğimi 0'dan sürer)
                dir = BarrelDirection(kind, model);
                barrelPivot = new GameObject("BarrelPivot").transform;
                barrelPivot.SetParent(turretPivot, false);
                barrelPivot.SetPositionAndRotation(elevation.position, Quaternion.LookRotation(dir, Vector3.up));
                elevation.SetParent(barrelPivot, true);
                barrelPivot.localRotation = Quaternion.identity;

                muzzle = new GameObject("Muzzle").transform;
                muzzle.SetParent(barrelPivot, false);
                muzzle.localPosition = new Vector3(0f, 0f, MaxLocalZ(barrelPivot) + 0.1f);
            }

            // Aynı malzemeli parçaları sahibine göre (gövde / taret / namlu) birleştir
            CombineGroup(kind, model, new[] { turretPivot }, "Body");
            if (turretPivot != null) CombineGroup(kind, turretPivot, new[] { barrelPivot }, "Turret");
            if (barrelPivot != null) CombineGroup(kind, barrelPivot, null, "Barrel");
            PruneEmpty(model, new[] { muzzle });

            // Ölçek: oyun ölçeği (1 m = 10 birim; eski kutu birimlerle aynı boy)
            Bounds all = RendererBounds(root.transform, null);
            float scale;
            if (kind == GroundModelKind.Tank) scale = TankLength / all.size.z;
            else if (kind == GroundModelKind.Soldier) scale = SoldierHeight / all.size.y;
            else
            {
                Bounds body = RendererBounds(model, turretPivot);   // kaide genişliği ≈ AaWidth; namlular dışarı taşabilir
                scale = AaWidth / Mathf.Max(body.size.x, body.size.z);
            }
            model.localScale = Vector3.one * scale;

            // Pivot tabanın ortasında (gövde/kaide izdüşümü), alt yüzey y = 0
            Bounds footprint = RendererBounds(model, turretPivot);
            all = RendererBounds(root.transform, null);
            model.localPosition -= new Vector3(footprint.center.x, all.min.y, footprint.center.z);

            // Katı collider (namlu hariç gövde + taret) ve kinematik Rigidbody
            Bounds solid = RendererBounds(root.transform, barrelPivot);
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var box = root.AddComponent<BoxCollider>();
            box.center = solid.center;
            box.size = solid.size;

            if (kind == GroundModelKind.AaTurret) barrelPivot.localRotation = Quaternion.Euler(-28f, 0f, 0f);   // dinlenme: göğe dönük

            ConfigureAi(kind, root, turretPivot, barrelPivot, muzzle, tracer);

            string path = PrefabPath(kind);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            int renderers = root.GetComponentsInChildren<Renderer>(true).Length;
            Object.DestroyImmediate(root);
            return PrefabName(kind) + " (ölçek " + scale.ToString("F3") + ", boyut " + all.size.ToString("F2") + ", " + renderers + " renderer)";
        }

        private static void ConfigureAi(GroundModelKind kind, GameObject root, Transform turret, Transform barrel, Transform muzzle, Material tracer)
        {
            if (kind == GroundModelKind.Soldier)
            {
                var so = new SerializedObject(root.AddComponent<ToySoldierAI>());
                SetObject(so, "_rifleMuzzle", muzzle);
                SetObject(so, "_tracerMaterial", tracer);
                SetFloat(so, "_maxHealth", 15f);
                SetInt(so, "_scoreValue", 75);
                SetColor(so, "_debrisColor", new Color(0.24f, 0.4f, 0.14f));
                SetInt(so, "_debrisCount", 4);
                SetFloat(so, "_explosionScale", 0.25f);
                SetFloat(so, "_respawnDelay", 10f);
                SetFloat(so, "_fireRange", 50f);
                SetFloat(so, "_bulletSpeed", 80f);
                SetFloat(so, "_bulletDamage", 2f);
                SetFloat(so, "_spreadAngle", 3.5f);
                SetInt(so, "_bulletPoolSize", 6);
                so.ApplyModifiedPropertiesWithoutUndo();
                return;
            }

            var ai = new SerializedObject(root.AddComponent<ToyTankAI>());
            SetObject(ai, "_turret", turret);
            SetObject(ai, "_barrel", barrel);
            SetObject(ai, "_muzzle", muzzle);
            SetObject(ai, "_tracerMaterial", tracer);
            SetFloat(ai, "_respawnDelay", 15f);
            if (kind == GroundModelKind.Tank)
            {
                SetFloat(ai, "_maxHealth", 90f);
                SetInt(ai, "_scoreValue", 150);
                SetColor(ai, "_debrisColor", new Color(0.22f, 0.26f, 0.16f));
                SetInt(ai, "_debrisCount", 10);
                SetFloat(ai, "_explosionScale", 0.6f);
                SetFloat(ai, "_fireRange", 55f);
                SetFloat(ai, "_bulletSpeed", 85f);
                SetFloat(ai, "_bulletDamage", 2.5f);
                SetFloat(ai, "_spreadAngle", 3f);
                SetFloat(ai, "_tracerLength", 1.1f);
                SetFloat(ai, "_tracerWidth", 0.11f);
            }
            else
            {
                SetFloat(ai, "_maxHealth", 70f);
                SetInt(ai, "_scoreValue", 220);
                SetColor(ai, "_debrisColor", new Color(0.26f, 0.3f, 0.2f));
                SetInt(ai, "_debrisCount", 10);
                SetFloat(ai, "_explosionScale", 0.45f);
                SetFloat(ai, "_fireRange", 95f);
                SetFloat(ai, "_bulletSpeed", 125f);
                SetFloat(ai, "_bulletDamage", 1.5f);
                SetFloat(ai, "_spreadAngle", 2f);
                SetFloat(ai, "_moveSpeed", 0f);
                SetFloat(ai, "_turretTurnRate", 140f);
                SetFloat(ai, "_barrelTurnRate", 110f);
                SetFloat(ai, "_minBarrelPitch", 0f);
                SetFloat(ai, "_maxBarrelPitch", 88f);
                SetFloat(ai, "_aimTolerance", 6f);
                SetFloat(ai, "_fireInterval", 1.3f);
                SetInt(ai, "_burstCount", 5);
                SetFloat(ai, "_burstInterval", 0.09f);
                SetFloat(ai, "_aimError", 3f);
                SetInt(ai, "_bulletPoolSize", 16);
                SetFloat(ai, "_tracerLength", 2f);
                SetFloat(ai, "_tracerWidth", 0.12f);
                SetFloat(ai, "_turretLaunchSpeed", 7f);
            }
            ai.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Vector3 BarrelDirection(GroundModelKind kind, Transform model)
        {
            Vector3 from, to;
            if (kind == GroundModelKind.Tank)
            {
                from = FindDeep(model, "Gun_Sleeve").position;
                to = FindDeep(model, "Muzzle_Counterweight").position;
            }
            else
            {
                from = (FindDeep(model, "Barrel_Jacket_L").position + FindDeep(model, "Barrel_Jacket_R").position) * 0.5f;
                to = (FindDeep(model, "Flash_Hider_L").position + FindDeep(model, "Flash_Hider_R").position) * 0.5f;
            }
            return (to - from).normalized;
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }

        private static float MaxLocalZ(Transform pivot)
        {
            float max = 0f;
            foreach (MeshFilter mf in pivot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                foreach (Vector3 v in mf.sharedMesh.vertices)
                {
                    max = Mathf.Max(max, pivot.InverseTransformPoint(mf.transform.TransformPoint(v)).z);
                }
            }
            return max;
        }

        // ---------------------------------------------------------------- Birleştirme

        /// <summary>owner altındaki (excluded alt ağaçları hariç) MeshRenderer'ları malzeme başına bir alt-mesh olacak şekilde tek mesh'e birleştirir.</summary>
        private static void CombineGroup(GroundModelKind kind, Transform owner, Transform[] excluded, string label)
        {
            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            var consumed = new List<MeshRenderer>();
            Matrix4x4 toOwner = owner.worldToLocalMatrix;
            foreach (MeshRenderer r in owner.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (IsUnder(r.transform, excluded)) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Mesh mesh = mf.sharedMesh;
                Material[] mats = r.sharedMaterials;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    Material mat = mats[Mathf.Min(s, mats.Length - 1)];
                    if (!byMaterial.TryGetValue(mat, out List<CombineInstance> list)) byMaterial[mat] = list = new List<CombineInstance>();
                    list.Add(new CombineInstance { mesh = mesh, subMeshIndex = s, transform = toOwner * r.transform.localToWorldMatrix });
                }
                consumed.Add(r);
            }
            if (consumed.Count == 0) return;

            var parts = new List<CombineInstance>();
            var materials = new List<Material>();
            var temps = new List<Mesh>();
            foreach (KeyValuePair<Material, List<CombineInstance>> pair in byMaterial)
            {
                var merged = new Mesh { indexFormat = IndexFormat.UInt32 };
                merged.CombineMeshes(pair.Value.ToArray(), true, true);
                temps.Add(merged);
                parts.Add(new CombineInstance { mesh = merged, transform = Matrix4x4.identity });
                materials.Add(pair.Key);
            }

            // Var olan mesh asset'i yerinde yeniden doldurulur (GUID ve prefab/sahne referansları korunur)
            string meshName = PrefabName(kind) + "_" + label;
            string path = MeshFolder + "/" + meshName + ".asset";
            var combined = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = combined == null;
            if (isNew) combined = new Mesh { name = meshName };
            combined.Clear();
            combined.indexFormat = IndexFormat.UInt32;
            combined.CombineMeshes(parts.ToArray(), false, false);
            combined.RecalculateBounds();
            foreach (Mesh t in temps) Object.DestroyImmediate(t);
            if (isNew) AssetDatabase.CreateAsset(combined, path);
            else EditorUtility.SetDirty(combined);

            var go = new GameObject(label + "_Combined");
            go.transform.SetParent(owner, false);
            go.AddComponent<MeshFilter>().sharedMesh = combined;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials.ToArray();
            renderer.shadowCastingMode = ShadowCastingMode.On;

            foreach (MeshRenderer r in consumed)
            {
                GameObject owned = r.gameObject;
                Object.DestroyImmediate(r);
                var mf = owned.GetComponent<MeshFilter>();
                if (mf != null) Object.DestroyImmediate(mf);
            }
        }

        private static bool IsUnder(Transform t, Transform[] roots)
        {
            if (roots == null) return false;
            foreach (Transform r in roots)
            {
                if (r != null && (t == r || t.IsChildOf(r))) return true;
            }
            return false;
        }

        /// <summary>Bileşensiz ve çocuksuz kalan boş objeleri siler (pivotlar ve keep listesi hariç).</summary>
        private static void PruneEmpty(Transform root, Transform[] keep)
        {
            bool removed = true;
            while (removed)
            {
                removed = false;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t == root || t.childCount > 0 || t.GetComponents<Component>().Length > 1) continue;
                    if (System.Array.IndexOf(keep, t) >= 0 || t.name == "Turret_Rotator" || t.name == "Gun_Elevation") continue;
                    Object.DestroyImmediate(t.gameObject);
                    removed = true;
                }
            }
        }

        private static Bounds RendererBounds(Transform root, Transform excluded)
        {
            var bounds = new Bounds();
            bool any = false;
            Transform[] ex = { excluded };
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (IsUnder(r.transform, ex)) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return bounds;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name) return t;
            }
            return null;
        }

        // ================================================================ 3. Sahne

        private struct OldUnit
        {
            public GroundModelKind Kind;
            public Transform Parent;
            public int Sibling;
            public string Name;
            public Vector3 Position;
            public float Yaw;
            public bool HasPatrol;
            public Vector3 PatrolCenter;
            public Vector2 PatrolExtents;
        }

        private static string ReplaceUnits(Scene scene)
        {
            AircraftController player = null;
            var roots = new List<Transform>();
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (player == null) player = go.GetComponentInChildren<AircraftController>(true);
                if (System.Array.IndexOf(UnitRoots, go.name) >= 0) roots.Add(go.transform);
            }
            if (roots.Count == 0) return "GroundUnits / WingUnits / MissionUnits yok";

            var olds = new List<OldUnit>();
            int skipped = 0;
            foreach (Transform root in roots)
            {
                foreach (EnemyUnitBase unit in root.GetComponentsInChildren<EnemyUnitBase>(true))
                {
                    if (!TryClassify(unit, out GroundModelKind kind)) continue;
                    if (unit.transform.Find(ModelChildName) != null) { skipped++; continue; }   // zaten 3D model

                    var o = new OldUnit
                    {
                        Kind = kind, Parent = unit.transform.parent, Sibling = unit.transform.GetSiblingIndex(), Name = unit.name,
                        Position = unit.transform.position, Yaw = unit.transform.eulerAngles.y
                    };
                    if (unit is ToyTankAI)
                    {
                        var so = new SerializedObject(unit);
                        o.HasPatrol = true;
                        o.PatrolCenter = so.FindProperty("_patrolCenter").vector3Value;
                        o.PatrolExtents = so.FindProperty("_patrolExtents").vector2Value;
                    }
                    olds.Add(o);
                }
            }

            // Önce eskileri sil ki zemin ışınları eski collider'lara çarpmasın
            foreach (Transform root in roots)
            {
                foreach (EnemyUnitBase unit in root.GetComponentsInChildren<EnemyUnitBase>(true))
                {
                    if (TryClassify(unit, out _) && unit.transform.Find(ModelChildName) == null) Undo.DestroyObjectImmediate(unit.gameObject);
                }
            }
            Physics.SyncTransforms();

            int tanks = 0, soldiers = 0, aa = 0, squad = 0, moved = 0;
            var placedUnits = new List<Vector3>();
            foreach (OldUnit o in olds)
            {
                float radius = o.Kind == GroundModelKind.Soldier ? 0.35f : o.Kind == GroundModelKind.Tank ? 1.1f : 0.8f;
                Vector3 p = SnapToSurface(o.Position);
                if (!IsSupported(p, radius) && TryFindSupportedNear(p, radius, 2f, out Vector3 better)) { p = better; moved++; }

                GameObject go = TryInstantiate(o.Kind, o.Parent, o.Name, p, o.Yaw, player);
                if (go == null) continue;
                go.transform.SetSiblingIndex(Mathf.Min(o.Sibling, o.Parent.childCount - 1));
                placedUnits.Add(p);
                if (o.HasPatrol)
                {
                    var so = new SerializedObject(go.GetComponent<ToyTankAI>());
                    SetVector3(so, "_patrolCenter", o.PatrolCenter);
                    SetVector2(so, "_patrolExtents", o.PatrolExtents);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                Physics.SyncTransforms();

                if (o.Kind == GroundModelKind.Tank) tanks++;
                else if (o.Kind == GroundModelKind.AaTurret) aa++;
                else
                {
                    soldiers++;
                    // Alt kat salon / masa noktaları: askerin yanına iki kişilik manga
                    if (o.Parent.name == "GroundUnits" && p.y < UpperFloorY) squad += BuildSquad(o, p, player, placedUnits);
                }
            }

            int upperAa = PlaceUpperAa(roots, player, placedUnits);
            return tanks + " tank, " + soldiers + " asker (+" + squad + " manga askeri), " + aa + " uçaksavar değiştirildi; " +
                   upperAa + " üst kat uçaksavarı eklendi; " + moved + " birim kenardan içeri kaydırıldı; " + skipped + " birim zaten 3D (atlandı)";
        }

        private static bool TryClassify(EnemyUnitBase unit, out GroundModelKind kind)
        {
            kind = GroundModelKind.Soldier;
            if (unit is ToySoldierAI) return true;
            if (!(unit is ToyTankAI)) return false;
            string n = unit.name;
            if (n.Contains("_AA_")) { kind = GroundModelKind.AaTurret; return true; }
            if (n.Contains("Tank")) { kind = GroundModelKind.Tank; return true; }
            return false;   // karargah, gemi vb. değişmez
        }

        private static int BuildSquad(OldUnit leader, Vector3 leaderPos, AircraftController player, List<Vector3> placed)
        {
            int count = 0;
            Quaternion yaw = Quaternion.Euler(0f, leader.Yaw, 0f);
            Vector3[] offsets = { new Vector3(1.2f, 0f, -0.8f), new Vector3(-1.2f, 0f, -0.8f), new Vector3(0f, 0f, -1.5f), new Vector3(1.6f, 0f, 0.4f), new Vector3(-1.6f, 0f, 0.4f) };
            foreach (Vector3 offset in offsets)
            {
                if (count >= 2) break;
                Vector3 probe = leaderPos + yaw * offset;
                if (!Physics.Raycast(probe + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(hit.point.y - leaderPos.y) > 0.25f || hit.normal.y < 0.9f) continue;
                if (!IsSupported(hit.point, 0.35f) || !IsClear(hit.point, 0.3f, 1.3f) || !FarFrom(hit.point, placed, 0.9f)) continue;

                count++;
                TryInstantiate(GroundModelKind.Soldier, leader.Parent, leader.Name + "_Manga" + (count + 1), hit.point,
                    leader.Yaw + Random.Range(-25f, 25f), player);
                placed.Add(hit.point);
                Physics.SyncTransforms();
            }
            return count;
        }

        /// <summary>Üst kattaki birimlerin çevresinde (aynı seviyede, desteklenen ve boş) en fazla UpperAaCount uçaksavar; "M4_" önekli (üst kat görevi).</summary>
        private static int PlaceUpperAa(List<Transform> roots, AircraftController player, List<Vector3> placed)
        {
            Transform ground = roots.Find(r => r.name == "GroundUnits");
            if (ground == null) return 0;
            var usedNames = new HashSet<string>();
            foreach (Transform t in ground) if (t.name.StartsWith("M4_AA_")) usedNames.Add(t.name);
            int missing = UpperAaCount - usedNames.Count;   // eksik olanlar tamamlanır (tekrar çalıştırmak çoğaltmaz)
            if (missing <= 0) return 0;

            // Tüm mevcut birimlerden uzak dur; üst kattakiler çapa noktasıdır
            var anchors = new List<Vector3>();
            placed = new List<Vector3>(placed);
            foreach (Transform root in roots)
            {
                foreach (EnemyUnitBase unit in root.GetComponentsInChildren<EnemyUnitBase>(true))
                {
                    Vector3 p = unit.transform.position;
                    placed.Add(p);
                    if (p.y >= UpperFloorY && !unit.name.StartsWith("M4_AA_")) anchors.Add(p);
                }
            }

            int count = 0, index = 0;
            float[] distances = { 6f, 8f, 10f, 4.5f };
            foreach (Vector3 anchor in anchors)
            {
                if (count >= missing) break;
                if (!FarFromAa(anchor, ground, 11f)) continue;   // bu çapanın uçaksavarı zaten var
                bool done = false;
                foreach (float d in distances)
                {
                    for (int a = 0; a < 12 && !done; a++)
                    {
                        Vector3 probe = anchor + Quaternion.Euler(0f, a * 30f, 0f) * Vector3.forward * d;
                        if (!Physics.Raycast(probe + Vector3.up * 4f, Vector3.down, out RaycastHit hit, 8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                        if (Mathf.Abs(hit.point.y - anchor.y) > 2f || hit.normal.y < 0.9f) continue;
                        if (IsBreakable(hit.collider)) continue;   // tabak/vazo kırılınca kule havada kalmasın
                        if (!IsSupported(hit.point, 0.95f) || !IsClear(hit.point, 1.1f, 2.4f) || !FarFrom(hit.point, placed, 5f)) continue;

                        count++;
                        do index++; while (usedNames.Contains("M4_AA_" + index));
                        float yaw = Quaternion.LookRotation(Flat(hit.point - anchor)).eulerAngles.y;
                        TryInstantiate(GroundModelKind.AaTurret, ground, "M4_AA_" + index, hit.point, yaw, player);
                        placed.Add(hit.point);
                        Physics.SyncTransforms();
                        done = true;
                    }
                    if (done) break;
                }
            }
            return count;
        }

        private static bool FarFromAa(Vector3 p, Transform ground, float distance)
        {
            foreach (Transform t in ground)
            {
                if (t.name.StartsWith("M4_AA_") && (t.position - p).sqrMagnitude < distance * distance) return false;
            }
            return true;
        }

        private static bool IsBreakable(Collider collider)
        {
            return collider.GetComponentInParent<AirfixDogfighter.Combat.BreakableProp>() != null ||
                   collider.transform.root.name == "Airfix_Ceramics";
        }

        // ---------------------------------------------------------------- Zemin testleri

        private static Vector3 SnapToSurface(Vector3 p)
        {
            if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 3.5f, ~0, QueryTriggerInteraction.Ignore)) return hit.point;
            return p;
        }

        /// <summary>Taban çevresinde 8 nokta aynı yüzeye (±0.2) oturuyorsa true — masa kenarından taşma yok.</summary>
        private static bool IsSupported(Vector3 p, float radius)
        {
            for (int i = 0; i < 8; i++)
            {
                Vector3 probe = p + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * radius + Vector3.up * 0.6f;
                if (!Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 1.2f, ~0, QueryTriggerInteraction.Ignore)) return false;
                if (Mathf.Abs(hit.point.y - p.y) > 0.2f) return false;
            }
            return true;
        }

        private static bool TryFindSupportedNear(Vector3 p, float radius, float maxShift, out Vector3 result)
        {
            for (float d = 0.25f; d <= maxShift; d += 0.25f)
            {
                for (int i = 0; i < 16; i++)
                {
                    Vector3 c = p + Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward * d;
                    if (!Physics.Raycast(c + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 1.2f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (Mathf.Abs(hit.point.y - p.y) > 0.2f) continue;
                    if (IsSupported(hit.point, radius)) { result = hit.point; return true; }
                }
            }
            result = p;
            return false;
        }

        private static bool IsClear(Vector3 p, float radius, float height)
        {
            return !Physics.CheckCapsule(p + Vector3.up * (radius + 0.05f), p + Vector3.up * Mathf.Max(radius + 0.05f, height - radius), radius, ~0,
                QueryTriggerInteraction.Ignore);
        }

        private static bool FarFrom(Vector3 p, List<Vector3> points, float distance)
        {
            foreach (Vector3 q in points)
            {
                if ((q - p).sqrMagnitude < distance * distance) return false;
            }
            return true;
        }
    }
}
