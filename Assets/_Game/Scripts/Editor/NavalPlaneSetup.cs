using System.Collections.Generic;
using AirfixDogfighter.AI;
using AirfixDogfighter.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/6. Küvet Savaş Gemisi ve Yeni Uçakları Kur" (Blender modelleri: Assets/_Game/Models):
    ///  • ToyWarship.fbx → Prefabs/GroundTargets/ToyWarshipUnit.prefab: yüzen ToyTankAI; ön taret ana silah, kıça bakan arka taret
    ///    ek taret (ikisi de oyuncu uçağına döner ve ateş eder). Su hattı kökte (y = 0), katı BoxCollider + kinematik Rigidbody.
    ///  • Savaş sahnesi: küvetteki eski kutu gemiler (M3_Destroyer / M3_Gunboat) aynı yer, yön, devriye ve dengeyle bu modelle
    ///    değiştirilir. Düşman avcıları (boss hariç) sırayla Mustang / Corsair / Stuka maketi giyer (pervane döner).
    ///  • Oyuncu ve ana menü (MainMenuWorkbench) PlaneModelSelector'ı 6 uçakla yeniden yapılandırılır; 3 boya deseni yeni
    ///    uçaklarda PlanePaint tonlamasıyla çalışır (nişanlar boyanmaz).
    /// Duvar, banyo, kapı ve konak objelerine dokunulmaz; sahneler sıfırdan kurulmaz. Tekrar çalıştırmak güvenlidir.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string MenuScenePath = "Assets/_Game/Scenes/MainMenuWorkbench.unity";
        private const string WarshipFbx = ModelsFolder + "/ToyWarship.fbx";
        private const string WarshipPrefabPath = "Assets/_Game/Prefabs/GroundTargets/ToyWarshipUnit.prefab";
        private const string ShipMaterialFolder = "Assets/_Game/Materials/Ships";
        private const string PlaneMaterialFolder = "Assets/_Game/Materials/Planes";
        private const string EnemyTracerPath = "Assets/_Game/Materials/Villa/Fx_EnemyTracer.mat";
        private const string ModelChild = "Model3D";

        private const float WarshipLength = 4.4f;        // eski kutu Destroyer ≈ 4.3 birim (10 × 0.4 + pruva)
        private const float GunboatModelRatio = 0.78f;   // eski Gunboat / Destroyer oranı
        private const float EnemyPlaneSpan = 3.4f;       // prosedürel maketle aynı kanat açıklığı (collider / kamera buna göre)

        private static readonly Dictionary<string, MatSpec> ShipSpecs = new Dictionary<string, MatSpec>
        {
            { "Ship_HullGrey", new MatSpec(0.35f, 0.5f) },
            { "Ship_SuperstructureGrey", new MatSpec(0.3f, 0.5f) },
            { "Ship_DeckTeak", new MatSpec(0f, 0.25f) },
            { "Ship_BottomRed", new MatSpec(0.1f, 0.4f) },
            { "Ship_BootBlack", new MatSpec(0.2f, 0.5f) },
            { "Ship_GunSteel", new MatSpec(0.85f, 0.6f) },
            { "Ship_BridgeGlass", new MatSpec(0f, 0.95f) },
            { "Ship_RaftOrange", new MatSpec(0f, 0.4f) },
            { "Ship_Brass", new MatSpec(1f, 0.7f) },
            { "Ship_SearchLight", new MatSpec(0f, 0.8f, emission: 2f, color: new Color(1f, 0.92f, 0.75f)) },
        };

        // ================================================================ Menü

        [MenuItem("Airfix/6. Küvet Savaş Gemisi ve Yeni Uçakları Kur", false, 6)]
        public static void SetupWarshipAndPlanes()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var log = new List<string>();
            log.Add("Materyaller: " + ConvertFbxMaterials(WarshipFbx, ShipMaterialFolder, ShipSpecs));
            foreach (string path in AircraftModelBuilder.BlenderPlanePaths)
            {
                log.Add("  " + ConvertFbxMaterials(path, PlaneMaterialFolder, PlaneSpecs(path)));
            }
            log.Add("Gemi prefab'ı: " + BuildWarshipPrefab());

            // --- Savaş sahnesi
            Scene battle = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            log.Add("Küvet gemileri: " + ReplaceBathShips(battle));
            log.Add("Düşman avcıları: " + VaryEnemyFighters(battle));
            log.Add("Oyuncu uçağı seçicisi: " + ReconfigureSelectors(battle));
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(battle);
            log.Add(EditorSceneManager.SaveScene(battle) ? "Kaydedildi: " + battle.path : "KAYDEDİLEMEDİ: " + battle.path);

            // --- Ana menü (UÇAK & BOYA masası): yalnızca seçici yeniden yapılandırılır
            Scene menu = EditorSceneManager.OpenScene(MenuScenePath, OpenSceneMode.Single);
            log.Add("Ana menü seçicisi: " + ReconfigureSelectors(menu));
            EditorSceneManager.MarkSceneDirty(menu);
            log.Add(EditorSceneManager.SaveScene(menu) ? "Kaydedildi: " + menu.path : "KAYDEDİLEMEDİ: " + menu.path);

            EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            foreach (string line in log) Debug.Log("[Airfix/6] " + line);
        }

        /// <summary>Uçak materyalleri: ada göre PBR (cam saydam, lastik mat, metal parlak); renk FBX'ten gelir.</summary>
        private static Dictionary<string, MatSpec> PlaneSpecs(string fbx)
        {
            var specs = new Dictionary<string, MatSpec>();
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbx))
            {
                if (!(o is Material mat)) continue;
                string n = mat.name;
                MatSpec s;
                if (n.EndsWith("_Glass")) s = new MatSpec(0f, 0.95f, alpha: 0.35f, color: new Color(0.7f, 0.85f, 0.95f));
                else if (n.EndsWith("_Tire")) s = new MatSpec(0f, 0.1f);
                else if (n.Contains("DarkMetal") || n.Contains("Prop")) s = new MatSpec(0.75f, 0.55f);
                else if (n.Contains("Insignia")) s = new MatSpec(0f, 0.45f);
                else if (n.StartsWith("Mustang_Paint")) s = new MatSpec(0.7f, 0.7f);
                else s = new MatSpec(0.3f, 0.5f);
                specs[n] = s;
            }
            return specs;
        }

        // ================================================================ Savaş gemisi prefab'ı

        private static string BuildWarshipPrefab()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(WarshipFbx);
            if (model == null) return WarshipFbx + " yok";
            // Var olan prefab yeniden kaydedilmez: sahnedeki gemilerin (eski gemiden kopyalanan) ayar override'ları korunur.
            // Modeli değiştirdikten sonra yenilemek için prefab'ı silip adımı tekrar çalıştırın.
            if (AssetDatabase.LoadAssetAtPath<GameObject>(WarshipPrefabPath) != null) return WarshipPrefabPath + " zaten var (korundu)";
            EnsureFolder("Assets/_Game/Prefabs/GroundTargets");

            var root = new GameObject("ToyWarshipUnit");
            try
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
                PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                inst.name = ModelChild;
                inst.transform.SetParent(root.transform, false);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;

                if (!TryGetRendererBounds(inst.transform, out Bounds raw)) return "model boş";
                float scale = WarshipLength / Mathf.Max(0.01f, raw.size.z);
                inst.transform.localScale = Vector3.one * scale;          // su hattı Blender z = 0 → kök y = 0
                inst.transform.localPosition = new Vector3(-raw.center.x * scale, 0f, -raw.center.z * scale);

                Transform foreTurret = BuildShipTurret(root.transform, inst.transform, "Fore", 0f, out Transform foreBarrel, out Transform foreMuzzle);
                Transform aftTurret = BuildShipTurret(root.transform, inst.transform, "Aft", 180f, out Transform aftBarrel, out Transform aftMuzzle);
                if (foreTurret == null || aftTurret == null) return "Turret_Fore / Turret_Aft bulunamadı";

                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                TryGetRendererBounds(root.transform, out Bounds b);
                var rb = root.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                var box = root.AddComponent<BoxCollider>();
                box.center = root.transform.InverseTransformPoint(b.center);
                box.size = new Vector3(b.size.x, b.size.y, b.size.z * 0.96f);

                var ai = root.AddComponent<ToyTankAI>();
                var so = new SerializedObject(ai);
                SetObject(so, "_turret", foreTurret);
                SetObject(so, "_barrel", foreBarrel);
                SetObject(so, "_muzzle", foreMuzzle);
                SetObjectArray(so, "_extraTurrets", new Object[] { aftTurret });
                SetObjectArray(so, "_extraBarrels", new Object[] { aftBarrel });
                SetObjectArray(so, "_extraMuzzles", new Object[] { aftMuzzle });
                SetObject(so, "_tracerMaterial", AssetDatabase.LoadAssetAtPath<Material>(EnemyTracerPath));
                SetFloat(so, "_maxBarrelPitch", 65f);
                SetFloat(so, "_bobAmplitude", 0.12f);
                SetFloat(so, "_sinkSpeed", 1.2f);
                so.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, WarshipPrefabPath, out bool ok);
                int tris = 0;
                foreach (MeshFilter f in root.GetComponentsInChildren<MeshFilter>(true)) tris += f.sharedMesh != null ? f.sharedMesh.triangles.Length / 3 : 0;
                return ok ? WarshipPrefabPath + " (" + tris + " üçgen, boy " + b.size.z.ToString("0.0") + ", ön + arka taret)" : "kaydedilemedi";
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Taret mesh'inin orijininde gövde eksenine hizalı TurretPivot (arka taret 180° kıça bakar), namlu orijininde BarrelPivot
        /// (yerel +Z = namlu yönü) ve namlu ucunda Muzzle kurar; mesh'ler pivotların altına alınır.
        /// </summary>
        private static Transform BuildShipTurret(Transform root, Transform model, string id, float restYaw, out Transform barrelPivot, out Transform muzzle)
        {
            barrelPivot = null;
            muzzle = null;
            Transform turretMesh = FindChildDeep(model, "Turret_" + id);
            Transform gunMesh = FindChildDeep(model, "Guns_" + id);
            if (turretMesh == null || gunMesh == null) return null;

            var pivot = new GameObject("TurretPivot_" + id).transform;
            pivot.SetParent(root, false);
            pivot.position = turretMesh.position;
            pivot.localRotation = Quaternion.Euler(0f, restYaw, 0f);

            barrelPivot = new GameObject("BarrelPivot_" + id).transform;
            barrelPivot.SetParent(pivot, false);
            barrelPivot.position = gunMesh.position;
            barrelPivot.localRotation = Quaternion.identity;

            turretMesh.SetParent(pivot, true);
            gunMesh.SetParent(barrelPivot, true);

            // Namlu ucu: namlu mesh sınırlarının barrelPivot uzayındaki en ileri noktası
            Renderer gr = gunMesh.GetComponent<Renderer>();
            Bounds lb = new Bounds(Vector3.zero, Vector3.zero);
            if (gr != null)
            {
                Bounds wb = gr.bounds;
                bool first = true;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3((i & 1) == 0 ? wb.min.x : wb.max.x, (i & 2) == 0 ? wb.min.y : wb.max.y, (i & 4) == 0 ? wb.min.z : wb.max.z);
                    Vector3 local = barrelPivot.InverseTransformPoint(corner);
                    if (first) { lb = new Bounds(local, Vector3.zero); first = false; }
                    else lb.Encapsulate(local);
                }
            }
            muzzle = new GameObject("Muzzle_" + id).transform;
            muzzle.SetParent(barrelPivot, false);
            muzzle.localPosition = new Vector3(0f, lb.center.y, lb.max.z + 0.02f);
            return pivot;
        }

        private static Transform FindChildDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name) return t;
            }
            return null;
        }

        /// <summary>VictorianSceneSetup.CreateWarship için: prefab varsa yerleştirir (su hattı waterPoint'te) ve parçaları döndürür.</summary>
        private static GameObject TryInstantiateWarship(Transform parent, string name, Vector3 waterPoint, float yaw, bool destroyer,
            out Transform turret, out Transform barrel, out Transform muzzle)
        {
            turret = barrel = muzzle = null;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WarshipPrefabPath);
            if (prefab == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = name;
            go.transform.SetPositionAndRotation(waterPoint, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * (destroyer ? 1f : GunboatModelRatio);
            turret = go.transform.Find("TurretPivot_Fore");
            barrel = turret != null ? turret.Find("BarrelPivot_Fore") : null;
            muzzle = barrel != null ? barrel.Find("Muzzle_Fore") : null;
            return go;
        }

        // ================================================================ Sahne: küvet gemileri

        private static readonly HashSet<string> ShipPartFields = new HashSet<string>
        {
            "_turret", "_barrel", "_muzzle", "_extraTurrets", "_extraBarrels", "_extraMuzzles", "m_Script"
        };

        /// <summary>Eski kutu gemileri (ad: Destroyer / Gunboat) aynı su noktası, yön ve AI ayarlarıyla ToyWarship'e çevirir.</summary>
        private static string ReplaceBathShips(Scene scene)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WarshipPrefabPath);
            if (prefab == null) return "prefab yok";
            var olds = new List<ToyTankAI>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (ToyTankAI ai in root.GetComponentsInChildren<ToyTankAI>(true))
                {
                    string n = ai.name;
                    if (!(n.Contains("Destroyer") || n.Contains("Gunboat"))) continue;
                    if (PrefabUtility.GetCorrespondingObjectFromSource(ai.gameObject) == prefab) continue;   // zaten model
                    olds.Add(ai);
                }
            }

            var notes = new List<string>();
            foreach (ToyTankAI old in olds)
            {
                Transform t = old.transform;
                bool destroyer = old.name.Contains("Destroyer");
                float waterY = t.position.y + 0.55f * t.lossyScale.y;   // CreateWarship: gövdenin yarısı su altında
                Vector3 water = new Vector3(t.position.x, waterY, t.position.z);

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, t.parent);
                Undo.RegisterCreatedObjectUndo(go, "Create ToyWarship");
                go.name = old.name;
                go.transform.SetSiblingIndex(t.GetSiblingIndex());
                go.transform.SetPositionAndRotation(water, Quaternion.Euler(0f, t.eulerAngles.y, 0f));
                go.transform.localScale = Vector3.one * (destroyer ? 1f : GunboatModelRatio);

                // Denge / devriye / sağlık ayarları eski gemiden; parça referansları prefab'tan
                var ai = go.GetComponent<ToyTankAI>();
                var src = new SerializedObject(old);
                var dst = new SerializedObject(ai);
                SerializedProperty it = src.GetIterator();
                for (bool enter = true; it.NextVisible(enter); enter = false)
                {
                    if (ShipPartFields.Contains(it.name)) continue;
                    dst.CopyFromSerializedProperty(it);
                }
                dst.ApplyModifiedProperties();

                notes.Add(old.name + " → ToyWarship (" + (destroyer ? "1.0" : GunboatModelRatio.ToString("0.00")) + "×, su " + waterY.ToString("0.0") + ")");
                Undo.DestroyObjectImmediate(old.gameObject);
            }
            return notes.Count == 0 ? "değiştirilecek eski gemi yok" : string.Join(", ", notes);
        }

        // ================================================================ Sahne: düşman avcıları

        /// <summary>
        /// Boss dışındaki düşman avcılarına sırayla Mustang / Corsair / Stuka maketi giydirir: prosedürel "Visual" ve pervane
        /// silinir, FBX kanat açıklığı 3.4 birime ölçeklenip merkeze alınır, FBX pervanesi burun eksenine hizalı yeni "Propeller"
        /// pivotuna taşınır (EnemyFighterAI onu yerel Z'de döndürür). Collider, muzzle ve AI ayarları değişmez.
        /// </summary>
        private static string VaryEnemyFighters(Scene scene)
        {
            var models = new GameObject[AircraftModelBuilder.BlenderPlanePaths.Length];
            for (int i = 0; i < models.Length; i++) models[i] = AssetDatabase.LoadAssetAtPath<GameObject>(AircraftModelBuilder.BlenderPlanePaths[i]);

            var fighters = new List<EnemyFighterAI>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (EnemyFighterAI f in root.GetComponentsInChildren<EnemyFighterAI>(true))
                {
                    if (f.name.Contains("Boss") || f.transform.Find(ModelChild) != null) continue;
                    fighters.Add(f);
                }
            }
            fighters.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            var counts = new int[models.Length];
            int next = 0;
            foreach (EnemyFighterAI f in fighters)
            {
                int k = next++ % models.Length;
                if (models[k] == null) continue;
                if (DressFighter(f, models[k])) counts[k]++;
            }
            return fighters.Count + " avcı: Mustang " + counts[0] + ", Corsair " + counts[1] + ", Stuka " + counts[2] + " (boss prosedürel kaldı)";
        }

        private static bool DressFighter(EnemyFighterAI fighter, GameObject model)
        {
            Transform plane = fighter.transform;
            var so = new SerializedObject(fighter);
            SerializedProperty propRef = so.FindProperty("_propeller");

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            Undo.RegisterCreatedObjectUndo(inst, "Dress Enemy Fighter");
            inst.name = ModelChild;
            inst.transform.SetParent(plane, false);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;   // Blender −Y burun → Unity +Z, Z yukarı → +Y
            inst.transform.localScale = Vector3.one;

            // Uçak kökü uzayında sınırlar → ölçek (kanat açıklığı) ve merkez
            Bounds lb = new Bounds();
            bool any = false;
            foreach (MeshFilter mf in inst.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;   // mesh uzayı: uçak dünyada dönükse bile şişmez
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z);
                    Vector3 c = plane.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { lb = new Bounds(c, Vector3.zero); any = true; }
                    else lb.Encapsulate(c);
                }
            }
            if (!any)
            {
                Object.DestroyImmediate(inst);
                return false;
            }
            float scale = EnemyPlaneSpan / Mathf.Max(0.01f, lb.size.x);
            inst.transform.localScale = Vector3.one * scale;
            inst.transform.localPosition = -lb.center * scale;

            // Pervane: burun eksenine hizalı pivot (EnemyFighterAI yerel Vector3.forward etrafında döndürür)
            Transform fbxProp = FindChildDeep(inst.transform, "Propeller");
            Transform pivot = null;
            if (fbxProp != null)
            {
                pivot = new GameObject("Propeller").transform;
                Undo.RegisterCreatedObjectUndo(pivot.gameObject, "Propeller Pivot");
                pivot.SetParent(plane, false);
                pivot.position = fbxProp.position;
                pivot.localRotation = Quaternion.identity;
                fbxProp.SetParent(pivot, true);
                fbxProp.name = "PropellerMesh";
            }

            // Eski prosedürel görsel ve pervane
            Transform visual = plane.Find("Visual");
            if (visual != null) Undo.DestroyObjectImmediate(visual.gameObject);
            if (propRef.objectReferenceValue is Transform oldProp && oldProp != pivot && oldProp != null) Undo.DestroyObjectImmediate(oldProp.gameObject);

            int layer = plane.gameObject.layer;
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            if (pivot != null) foreach (Transform t in pivot.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;

            so.Update();
            propRef.objectReferenceValue = pivot;
            so.ApplyModifiedProperties();
            return true;
        }

        // ================================================================ Uçak seçicileri (oyuncu + ana menü)

        /// <summary>Sahnedeki PlaneModelSelector'ları mevcut bağlantılarıyla (gizlenen parçalar, muzzle, boya) 6 uçağa günceller.</summary>
        private static string ReconfigureSelectors(Scene scene)
        {
            var notes = new List<string>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (PlaneModelSelector sel in root.GetComponentsInChildren<PlaneModelSelector>(true))
                {
                    var so = new SerializedObject(sel);
                    GameObject[] hidden = ReadObjects<GameObject>(so.FindProperty("_proceduralParts"));
                    Transform[] muzzles = ReadObjects<Transform>(so.FindProperty("_muzzles"));
                    var launcher = so.FindProperty("_rocketLauncher").objectReferenceValue as Transform;
                    Object aircraft = so.FindProperty("_aircraft").objectReferenceValue;
                    var paint = so.FindProperty("_paint").objectReferenceValue as PlanePaint;
                    bool apply = so.FindProperty("_applySavedOnAwake").boolValue;
                    Undo.RecordObject(sel, "Configure Plane Models");
                    string info = AircraftModelBuilder.ConfigureImportedModels(sel, hidden, muzzles, launcher, aircraft, paint, apply);
                    EditorUtility.SetDirty(sel);
                    notes.Add(sel.name + ": " + sel.Count + " uçak\n    " + info);
                }
            }
            return notes.Count == 0 ? "PlaneModelSelector yok" : string.Join("; ", notes);
        }

        private static T[] ReadObjects<T>(SerializedProperty arr) where T : Object
        {
            var list = new List<T>();
            for (int i = 0; arr != null && i < arr.arraySize; i++)
            {
                if (arr.GetArrayElementAtIndex(i).objectReferenceValue is T t) list.Add(t);
            }
            return list.ToArray();
        }
    }
}
