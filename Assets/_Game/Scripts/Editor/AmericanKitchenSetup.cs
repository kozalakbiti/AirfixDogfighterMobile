using System.Collections.Generic;
using System.Text;
using AirfixDogfighter.AI;
using AirfixDogfighter.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/10. Üst Kat Amerikan Mutfağını Kur" (savaş sahnesi; tekrar çalıştırılabilir):
    ///  • AmericanKitchen.fbx (Blender, 1 birim = 1 m; 4.6 × 3.2 m, tavan 3.28 m) materyalleri URP Lit'e çevrilir
    ///    (Assets/_Game/Materials/Kitchen). Model Blender'da Unity eksenlerinde kuruldu: güney (−z) ve batı (−x) kenarı arka L tezgah.
    ///  • "Airfix_AmericanKitchen" kökü her çalıştırmada silinip yeniden kurulur: ×10 ölçekle x −21…+25, z −17…+15 bölgesine,
    ///    üst kat zeminine (y ≈ 34.95) tam oturur. Konak duvarları, banyo, halı ve diğer kökler değiştirilmez.
    ///  • Tezgah, ada, kuzine, davlumbaz, dolap ve taburelerin her birine katı BoxCollider; cam kapaklara collider yok.
    ///  • Ada ve tezgahlardaki porselen tabak/kase/kupalar editörde yerleştirilmiş BreakableProp olur (kırılınca ödül fırlar).
    ///  • Düşman devriye hacimleri: hava üssü filosu yeni FleetPatrol değerlerine (güney sınırı z = +22) çekilir; mutfak
    ///    hacmine taşan diğer düşman uçaklarının devriye kutuları en az alan kaybettiren yönden kırpılır.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string KitchenFbx = ModelsFolder + "/AmericanKitchen.fbx";
        private const string KitchenMaterialFolder = "Assets/_Game/Materials/Kitchen";
        private const string KitchenRootName = "Airfix_AmericanKitchen";
        private const float KitchenScale = 10f;   // Blender metre → Unity (10 birim = 1 m)
        private static readonly Vector3 KitchenCenter = new Vector3(2f, 0f, -1f);   // x −21…+25, z −17…+15
        private static readonly Vector3 KitchenSize = new Vector3(46f, 32.8f, 32f);
        private const float KitchenAirMargin = 7f;   // devriye kutusu mutfaktan en az bu kadar uzak (güney sınırı z = 15 + 7 = 22)

        private static readonly string[] KitchenDishPrefixes = { "Kitchen_Plate", "Kitchen_Bowl", "Kitchen_Mug" };
        private const string KitchenGlassName = "Kitchen_Glass";
        private const string KitchenRangeName = "Kitchen_Range";
        private const float RangeCooktopHeight = 0.935f;   // m: platform (0.035) + gövde + ocak gözleri
        private const float RangeShieldDepth = 0.2f;       // m: arka kalkan + ısıtma rafı derinliği

        private static readonly Dictionary<string, MatSpec> KitchenSpecs = new Dictionary<string, MatSpec>
        {
            { "Kitchen_Walnut", new MatSpec(0f, 0.5f, "Kitchen_Walnut") },
            { "Kitchen_WalnutDark", new MatSpec(0f, 0.4f) },
            { "Kitchen_Marble", new MatSpec(0f, 0.85f, "Kitchen_Marble") },
            { "Kitchen_FloorTile", new MatSpec(0f, 0.7f, "Kitchen_FloorTile") },
            { "Kitchen_TileCream", new MatSpec(0f, 0.75f, "Kitchen_TileCream") },
            { "Kitchen_Brass", new MatSpec(1f, 0.75f, color: new Color(0.85f, 0.64f, 0.3f)) },
            { "Kitchen_Copper", new MatSpec(1f, 0.68f, color: new Color(0.8f, 0.42f, 0.25f)) },
            { "Kitchen_CastIron", new MatSpec(0.6f, 0.4f, color: new Color(0.055f, 0.055f, 0.06f)) },
            { "Kitchen_Glass", new MatSpec(0f, 0.95f, alpha: 0.3f, color: new Color(0.72f, 0.85f, 0.9f)) },
            { "Kitchen_Leather", new MatSpec(0f, 0.5f, color: new Color(0.33f, 0.065f, 0.045f)) },
            { "Kitchen_Porcelain", new MatSpec(0f, 0.88f, color: new Color(0.95f, 0.94f, 0.9f)) },
            { "Kitchen_PorcelainBlue", new MatSpec(0f, 0.88f, color: new Color(0.1f, 0.22f, 0.58f)) },
            { "Kitchen_CabinetInterior", new MatSpec(0f, 0.3f, color: new Color(0.16f, 0.09f, 0.05f)) },
        };

        [MenuItem("Airfix/10. Üst Kat Amerikan Mutfağını Kur", false, 10)]
        public static void SetupAmericanKitchen()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != BattleScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            }

            var report = new StringBuilder("[Airfix] Amerikan mutfak:");
            if (!PrepareKitchenImporter())
            {
                Debug.LogError("[Airfix] " + KitchenFbx + " bulunamadı — mutfak kurulmadı.");
                return;
            }
            report.Append("\n  Materyaller: ").Append(ConvertFbxMaterials(KitchenFbx, KitchenMaterialFolder, KitchenSpecs));

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Amerikan Mutfak");
            int undoGroup = Undo.GetCurrentGroup();
            report.Append("\n  Sahne: ").Append(BuildKitchen(scene));
            report.Append("\n  Devriye: ").Append(ClampPatrolVolumesAwayFromKitchen());
            Undo.CollapseUndoOperations(undoGroup);

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            report.Append('\n').Append(saved ? "Kaydedildi: " : "KAYDEDİLEMEDİ: ").Append(scene.path);
            Debug.Log(report.ToString());
        }

        /// <summary>
        /// İçe aktarma ayarları. Eksen dönüşümü GÖMÜLMEZ: Blender modeli Unity eksenlerinde (x doğu, z kuzey) kurulduğu için
        /// varsayılan içe aktarma doğru yöndedir; bakeAxisConversion modeli Y çevresinde 180° çeviriyordu. Alt objeler 270° X
        /// dönüşü taşır; BoxCollider yerel mesh sınırlarına oturduğundan yine eksenlidir.
        /// </summary>
        private static bool PrepareKitchenImporter()
        {
            var importer = AssetImporter.GetAtPath(KitchenFbx) as ModelImporter;
            if (importer == null) return false;
            bool changed = false;
            if (importer.bakeAxisConversion) { importer.bakeAxisConversion = false; changed = true; }
            if (importer.importAnimation) { importer.importAnimation = false; changed = true; }
            if (importer.importCameras || importer.importLights) { importer.importCameras = false; importer.importLights = false; changed = true; }
            if (changed) importer.SaveAndReimport();
            return true;
        }

        private static string BuildKitchen(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == KitchenRootName) Undo.DestroyObjectImmediate(root);
            }

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(KitchenFbx);
            if (model == null) return KitchenFbx + " yüklenemedi";

            // Üst kat zemini: mutfak merkezinin altı (konak zemini; halı/eşya değil)
            Physics.SyncTransforms();
            float floorY = UpperFloorSurfaceY;
            if (Physics.Raycast(new Vector3(KitchenCenter.x, UpperFloorSurfaceY + 5f, KitchenCenter.z), Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore))
                floorY = hit.point.y;

            var rootGo = new GameObject(KitchenRootName);
            Undo.RegisterCreatedObjectUndo(rootGo, "Kitchen Root");
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            rootGo.transform.position = new Vector3(KitchenCenter.x, floorY, KitchenCenter.z);

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            instance.name = "AmericanKitchen";
            Transform t = instance.transform;
            t.SetParent(rootGo.transform, false);
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one * KitchenScale;

            // Model tabanı (zemin platformunun alt yüzü) zemine tam sıfır otursun
            Physics.SyncTransforms();
            if (TryGetRendererBounds(t, out Bounds raw))
                t.position += new Vector3(KitchenCenter.x - raw.center.x, floorY - raw.min.y, KitchenCenter.z - raw.center.z);
            TryGetRendererBounds(t, out Bounds final);

            int colliders = 0, dishes = 0;
            foreach (MeshRenderer r in instance.GetComponentsInChildren<MeshRenderer>(true))
            {
                GameObject go = r.gameObject;
                if (IsKitchenDish(go.name))
                {
                    var prop = go.AddComponent<BreakableProp>();
                    var so = new SerializedObject(prop);
                    SetBool(so, "_preplaced", true);
                    SetColor(so, "_shardColor", new Color(0.95f, 0.94f, 0.9f, 1f));
                    so.ApplyModifiedPropertiesWithoutUndo();
                    dishes++;
                    continue;
                }
                if (go.name == KitchenGlassName)
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // cam: gölge ve collider yok (dolap gövdesi zaten katı)
                    continue;
                }
                if (go.name == KitchenRangeName)
                {
                    colliders += AddRangeColliders(go, r.bounds, floorY);
                    continue;
                }
                var box = go.AddComponent<BoxCollider>();   // yerel mesh sınırlarına oturur
                box.isTrigger = false;
                colliders++;
            }

            Vector3 size = final.size;
            return "x " + final.min.x.ToString("0.0") + "…" + final.max.x.ToString("0.0") + ", z " + final.min.z.ToString("0.0") + "…" + final.max.z.ToString("0.0") +
                   ", y " + final.min.y.ToString("0.00") + "…" + final.max.y.ToString("0.00") + " (" + size.x.ToString("0.0") + " × " + size.z.ToString("0.0") +
                   " × " + size.y.ToString("0.0") + "), " + colliders + " BoxCollider, " + dishes + " kırılabilir porselen";
        }

        /// <summary>
        /// Kuzine: tek sınır kutusu arka ısıtma rafının yüksekliğinde tüm ocak üstünü kapatırdı (görünmez duvar). İki katı kutu:
        /// gövde + ocak gözleri (zeminden ocak üstüne) ve arka kalkan/ısıtma rafı (arka 0.2 m şerit). Dünya kutuları yerel eksene çevrilir.
        /// </summary>
        private static int AddRangeColliders(GameObject go, Bounds world, float floorY)
        {
            float cooktopTop = floorY + RangeCooktopHeight * KitchenScale;
            var body = new Bounds();
            body.SetMinMax(world.min, new Vector3(world.max.x, Mathf.Min(cooktopTop, world.max.y), world.max.z));
            var shield = new Bounds();
            shield.SetMinMax(world.min, new Vector3(world.max.x, world.max.y, world.min.z + RangeShieldDepth * KitchenScale));
            AddWorldBox(go.transform, body);
            AddWorldBox(go.transform, shield);
            return 2;
        }

        private static void AddWorldBox(Transform t, Bounds world)
        {
            var box = t.gameObject.AddComponent<BoxCollider>();
            box.isTrigger = false;
            box.center = t.InverseTransformPoint(world.center);
            Vector3 s = t.InverseTransformVector(world.size);
            box.size = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }

        private static bool IsKitchenDish(string name)
        {
            for (int i = 0; i < KitchenDishPrefixes.Length; i++)
            {
                if (name.StartsWith(KitchenDishPrefixes[i])) return true;
            }
            return false;
        }

        /// <summary>
        /// Hava üssü filosunu yeni FleetPatrol hacmine çeker; mutfağa (+ KitchenAirMargin) taşan diğer düşman uçaklarının devriye
        /// kutusunu dört yatay yönden en az hacim kaybettirenle kırpar (ör. M4_Boss: güney sınırı z = +22).
        /// </summary>
        private static string ClampPatrolVolumesAwayFromKitchen()
        {
            var keepOut = new Bounds(new Vector3(KitchenCenter.x, UpperFloorSurfaceY + KitchenSize.y * 0.5f, KitchenCenter.z), KitchenSize);
            Vector3 kMin = keepOut.min - new Vector3(KitchenAirMargin, 0f, KitchenAirMargin);
            Vector3 kMax = keepOut.max + new Vector3(KitchenAirMargin, 0f, KitchenAirMargin);
            var changed = new List<string>();

            foreach (EnemyFighterAI ai in Object.FindObjectsByType<EnemyFighterAI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (ai.gameObject.scene != SceneManager.GetActiveScene()) continue;
                var so = new SerializedObject(ai);
                SerializedProperty centerProp = so.FindProperty("_patrolCenter");
                SerializedProperty extentsProp = so.FindProperty("_patrolExtents");
                SerializedProperty routeProp = so.FindProperty("_patrolRoute");
                if (centerProp == null || extentsProp == null) continue;

                Vector3 c = centerProp.vector3Value, e = extentsProp.vector3Value;
                Vector3 nc = c, ne = e;
                bool fleet = ai.name.StartsWith("M4_Airbase_Fighter") || (routeProp != null && routeProp.objectReferenceValue != null &&
                             routeProp.objectReferenceValue.name == "M4_Airbase_PatrolRoute");
                if (fleet)
                {
                    nc = FleetPatrolCenter;
                    ne = FleetPatrolExtents;
                }
                else if (!ClipBoxAway(c - e, c + e, kMin, kMax, out nc, out ne))
                {
                    continue;
                }
                if ((nc - c).sqrMagnitude < 0.0001f && (ne - e).sqrMagnitude < 0.0001f) continue;

                Undo.RecordObject(ai, "Kitchen Patrol Clamp");
                centerProp.vector3Value = nc;
                extentsProp.vector3Value = ne;
                so.ApplyModifiedProperties();
                changed.Add(ai.name + " z " + (nc.z - ne.z).ToString("0") + "…" + (nc.z + ne.z).ToString("0") + ", x " + (nc.x - ne.x).ToString("0") + "…" + (nc.x + ne.x).ToString("0"));
            }
            return changed.Count == 0 ? "değişiklik yok" : string.Join("; ", changed);
        }

        /// <summary>
        /// [min, max] kutusu [kMin, kMax] (yalnız yatayda kırpılır; dikeyde örtüşme şart) ile kesişiyorsa kutuyu güney/kuzey/
        /// doğu/batı yönlerinden en az hacim kaybettiren tek yönde kırpar. Kesişmiyor ya da kırpılamıyorsa false.
        /// </summary>
        private static bool ClipBoxAway(Vector3 min, Vector3 max, Vector3 kMin, Vector3 kMax, out Vector3 center, out Vector3 extents)
        {
            center = (min + max) * 0.5f;
            extents = (max - min) * 0.5f;
            bool overlap = min.x < kMax.x && max.x > kMin.x && min.z < kMax.z && max.z > kMin.z && min.y < kMax.y && max.y > kMin.y;
            if (!overlap) return false;

            const float minSpan = 8f;
            float bestKeep = -1f;
            Vector3 bestMin = min, bestMax = max;
            // 0: kuzeyde kal (min.z = kMax.z), 1: güneyde (max.z = kMin.z), 2: doğuda (min.x = kMax.x), 3: batıda (max.x = kMin.x)
            for (int side = 0; side < 4; side++)
            {
                Vector3 a = min, b = max;
                if (side == 0) a.z = Mathf.Max(a.z, kMax.z);
                else if (side == 1) b.z = Mathf.Min(b.z, kMin.z);
                else if (side == 2) a.x = Mathf.Max(a.x, kMax.x);
                else b.x = Mathf.Min(b.x, kMin.x);
                if (b.x - a.x < minSpan || b.z - a.z < minSpan) continue;
                float keep = (b.x - a.x) * (b.z - a.z);
                if (keep > bestKeep) { bestKeep = keep; bestMin = a; bestMax = b; }
            }
            if (bestKeep < 0f) return false;
            center = (bestMin + bestMax) * 0.5f;
            extents = (bestMax - bestMin) * 0.5f;
            return true;
        }
    }
}
