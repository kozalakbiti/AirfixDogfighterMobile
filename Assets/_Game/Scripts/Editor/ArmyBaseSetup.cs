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
    /// <summary>
    /// "Airfix/9. Kara Üsleri, Devriye ve Düşman Hava Üssünü Kur" (savaş sahnesi; tekrar çalıştırılabilir):
    ///  • ArmyBase.fbx (Blender) materyalleri URP Lit'e çevrilir (Assets/_Game/Materials/ArmyBase).
    ///  • Kendi köklerinde: "Airfix_ArmyBases" (GroundBase_Downstairs alt kat salonu, GroundBase_Upstairs üst kat, EnemyAirbase
    ///    (MiniatureAirfield kopyası + pist kilidi) ve devriye rotaları) ve "Airfix_BaseDefense" (yeni birimler). Bu iki kök her
    ///    çalıştırmada silinip yeniden kurulur; konak duvarları, banyo, kapılar ve diğer kökler silinmez.
    ///  • Birim adları görev önekini taşır (MissionManager): M2_ = alt kat salonu görevi, M4_ = üst kat finali.
    ///    Askerler kum torbası siperlerinin arkasında ve girişte sabit; uçaksavarlar üslerin savunma hattında + merdiven başı ve
    ///    merdiven dibinde (hepsi zeminde); tanklar üs çevresinde ve koridorlarda WaypointRoute ile ileri-geri devriye. Mevcut tanklara (GroundUnits /
    ///    WingUnits) yalnızca rota atanır. Hava üssü uçakları park yerinden sırayla kalkar, rota devriyesi ve touch-and-go yapar.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string ArmyBaseFbx = ModelsFolder + "/ArmyBase.fbx";
        private const string ArmyBaseMaterialFolder = "Assets/_Game/Materials/ArmyBase";
        private const string ArmyBasesRootName = "Airfix_ArmyBases";
        private const string BaseDefenseRootName = "Airfix_BaseDefense";

        private const float BaseClearRadius = 14.5f;      // üs + AA hattı + tank rotası için boş zemin yarıçapı
        private const float BaseRouteRadius = 13f;
        private const float BaseAaRadius = 9.8f;
        private const float UpperFloorSurfaceY = 34.95f;

        // Tarama ile bulunan geniş boş zeminler (Airfix/9 öncesi raycast taraması); kurulumda yeniden doğrulanır
        private static readonly Vector3 DownstairsBaseGuess = new Vector3(7f, 0f, 91f);
        private static readonly Vector3 UpstairsBaseGuess = new Vector3(18f, UpperFloorSurfaceY, 64f);
        // Üst katın kuzey yarısı, merdiven boşluğunun doğusu: taban tamamen parkede (halı yok), kuzeye kalkış ve güneyden yaklaşma
        // tam açık. Güney bölgesi uygun değil: güneydoğu odasında dış duvar açıklığı var (uçak konaktan çıkabiliyordu).
        private static readonly Vector3 AirbaseGuess = new Vector3(-12f, UpperFloorSurfaceY, 110f);
        // Filo devriye alanı: konağın ana gövdesi (doğu duvarı x ≈ 44.7 ve güneydoğu açıklığından uzak).
        // Güney sınırı z = +28: üst kattaki Amerikan mutfak (güneydoğu köşesinde, x 6.3…44.7, z −28.3…+20.9) + 7 birim pay devriye
        // hacminin dışında kalır, düşman uçaklar ada/dolaplara/davlumbaza çarpmaz. Kuzey sınırı z = 170 (eskisiyle aynı). Güneybatı açıklığı kapatılmaz.
        private static readonly Vector3 FleetPatrolCenter = new Vector3(-5f, 50f, 99f);
        private static readonly Vector3 FleetPatrolExtents = new Vector3(36f, 11f, 71f);
        private static readonly Vector3 StairFoot = new Vector3(-30.5f, 0f, 92f);
        private static readonly Vector3 StairTopGuess = new Vector3(-23f, UpperFloorSurfaceY, 25f);

        private static readonly Dictionary<string, MatSpec> ArmyBaseSpecs = new Dictionary<string, MatSpec>
        {
            { "ArmyBase_Dirt", new MatSpec(0f, 0.08f) },
            { "ArmyBase_Burlap", new MatSpec(0f, 0.1f, "Airfield_Burlap") },
            { "ArmyBase_Camo", new MatSpec(0f, 0.2f, "ArmyBase_Camo") },
            { "ArmyBase_CanvasDark", new MatSpec(0f, 0.15f) },
            { "ArmyBase_Wood", new MatSpec(0f, 0.3f, "Airfield_Wood") },
            { "ArmyBase_Steel", new MatSpec(0.85f, 0.55f) },
            { "ArmyBase_DishGrey", new MatSpec(0.7f, 0.6f) },
            { "ArmyBase_BarrelRed", new MatSpec(0.5f, 0.55f) },
            { "ArmyBase_BarrelGreen", new MatSpec(0.5f, 0.5f) },
            { "ArmyBase_FlagGreen", new MatSpec(0f, 0.3f) },
            { "ArmyBase_FlagYellow", new MatSpec(0f, 0.4f) },
            { "ArmyBase_PaintWhite", new MatSpec(0f, 0.45f) },
            { "ArmyBase_StripeRed", new MatSpec(0f, 0.45f) },
        };

        // Model yerel koordinatı (Unity): giriş +Z yönünde; Blender (x, y) → Unity (−x, −y)
        private static readonly float[] SoldierRingAngles ={ 0f, 180f, 40f, 140f, -25f, -155f };   // Blender açıları (derece)
        private static readonly Vector3[] SoldierEntranceLocal =
        {
            new Vector3(-3.9f, 0f, 7.2f), new Vector3(3.9f, 0f, 7.2f),    // giriş yanındaki yarım ay makineli tüfek yuvaları
            new Vector3(-1.9f, 0f, 5.4f), new Vector3(1.9f, 0f, 5.4f),    // giriş boşluğunun iç kenarları
        };
        private static readonly float[] AaRingAngles = { 90f, 20f, 160f };

        private struct Zone
        {
            public Vector3 Center;
            public float Radius;
        }

        [MenuItem("Airfix/9. Kara Üsleri, Devriye ve Düşman Hava Üssünü Kur", false, 9)]
        public static void SetupArmyBasesAndAirbase()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Scene scene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);

            string materials = ConvertFbxMaterials(ArmyBaseFbx, ArmyBaseMaterialFolder, ArmyBaseSpecs);

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Kara Üsleri ve Hava Üssü");
            int group = Undo.GetCurrentGroup();
            var report = new System.Text.StringBuilder();
            report.Append("Materyaller: ").Append(materials);

            BuildBasesAndUnits(scene, report);

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            foreach (string line in report.ToString().Split('\n')) Debug.Log("[Airfix/9] " + line);
            Debug.Log("[Airfix/9] " + (saved ? "Kaydedildi: " : "KAYDEDİLEMEDİ: ") + scene.path);
        }

        private static void BuildBasesAndUnits(Scene scene, System.Text.StringBuilder report)
        {
            foreach (string n in new[] { ArmyBasesRootName, BaseDefenseRootName })
            {
                GameObject old = FindSceneRoot(scene, n);
                if (old != null) Undo.DestroyObjectImmediate(old);
            }
            Physics.SyncTransforms();

            AircraftController player = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                player = go.GetComponentInChildren<AircraftController>(true);
                if (player != null) break;
            }
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ArmyBaseFbx);
            if (model == null || player == null)
            {
                report.Append("\n").Append(model == null ? ArmyBaseFbx + " yok" : "oyuncu uçağı yok").Append(" — atlandı");
                return;
            }

            var basesRoot = new GameObject(ArmyBasesRootName);
            Undo.RegisterCreatedObjectUndo(basesRoot, "Create Army Bases");
            var unitsRoot = new GameObject(BaseDefenseRootName);
            Undo.RegisterCreatedObjectUndo(unitsRoot, "Create Base Defense");
            var routesRoot = new GameObject("PatrolRoutes");
            Undo.RegisterCreatedObjectUndo(routesRoot, "Create Routes");
            routesRoot.transform.SetParent(basesRoot.transform, false);

            var zones = new List<Zone>();
            var taken = new List<Vector3>();

            // 1) Kara üsleri
            Transform down = PlaceGroundBase(model, basesRoot.transform, "GroundBase_Downstairs", DownstairsBaseGuess, StairFoot, report);
            if (down != null) zones.Add(new Zone { Center = down.position, Radius = 11.5f });
            Transform up = PlaceGroundBase(model, basesRoot.transform, "GroundBase_Upstairs", UpstairsBaseGuess, AirbaseGuess, report);
            if (up != null) zones.Add(new Zone { Center = up.position, Radius = 11.5f });

            // 2) Düşman hava üssü (üst kat)
            EnemyAirbase airbase = PlaceEnemyAirbase(basesRoot.transform, report);
            Physics.SyncTransforms();
            if (airbase != null && TryGetRendererBounds(airbase.transform.parent, out Bounds fieldBounds))
            {
                zones.Add(new Zone { Center = fieldBounds.center, Radius = Mathf.Max(fieldBounds.extents.x, fieldBounds.extents.z) + 3f });
            }
            foreach (Transform t in AllAirfieldModels(scene))
            {
                if (TryGetRendererBounds(t, out Bounds b)) zones.Add(new Zone { Center = b.center, Radius = Mathf.Max(b.extents.x, b.extents.z) + 3f });
            }

            // 3) Savunma birimleri
            if (down != null) DefendBase(down, "M2_Base", unitsRoot.transform, routesRoot.transform, player, zones, taken, report);
            if (up != null) DefendBase(up, "M4_Base", unitsRoot.transform, routesRoot.transform, player, zones, taken, report);
            PlaceStrategicAa(scene, unitsRoot.transform, player, taken, report);

            // 4) Mevcut tanklar: koridor rotası
            AssignCorridorRoutes(scene, routesRoot.transform, zones, report);

            // 5) Hava üssü filosu
            if (airbase != null) BuildAirbaseFleet(scene, airbase, unitsRoot.transform, routesRoot.transform, player, report);
        }

        // ================================================================ Kara üssü modeli

        private static Transform PlaceGroundBase(GameObject model, Transform parent, string name, Vector3 guess, Vector3 faceToward, System.Text.StringBuilder report)
        {
            if (!TryFindOpenSpot(guess, BaseClearRadius, 10f, out Vector3 spot))
            {
                report.Append("\n").Append(name).Append(": ").Append(guess.ToString("F0")).Append(" çevresinde ").Append(BaseClearRadius)
                      .Append(" yarıçaplı boş zemin bulunamadı — en yakın uygun nokta kullanıldı");
                spot = SnapDown(guess);
            }

            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, parent.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.name = name;
            go.transform.SetParent(parent, true);
            Vector3 to = faceToward - spot;
            to.y = 0f;
            float yaw = to.sqrMagnitude > 0.01f ? Quaternion.LookRotation(to.normalized).eulerAngles.y : 0f;
            yaw = Mathf.Round(yaw / 15f) * 15f;
            go.transform.SetPositionAndRotation(spot, Quaternion.Euler(0f, yaw, 0f));

            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            {
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
                var r = t.GetComponent<MeshRenderer>();
                if (r == null) continue;
                if (t.name == "Base_Ground" || t.name == "Base_Flag") r.shadowCastingMode = ShadowCastingMode.Off;
                if (t.name != "Base_Flag") t.gameObject.AddComponent<MeshCollider>();
            }
            report.Append("\n").Append(name).Append(": ").Append(spot.ToString("F1")).Append(", yön ").Append(yaw.ToString("0")).Append("°");
            return go.transform;
        }

        /// <summary>Blender açısı (derece, +X'ten saat yönü tersine) ve yarıçap → üs yerel (Unity) noktası; giriş +Z.</summary>
        private static Vector3 BaseLocal(float blenderAngle, float radius)
        {
            float a = blenderAngle * Mathf.Deg2Rad;
            return new Vector3(-Mathf.Cos(a) * radius, 0f, -Mathf.Sin(a) * radius);
        }

        // ================================================================ Üs savunması

        private static void DefendBase(Transform baseRoot, string prefix, Transform unitsRoot, Transform routesRoot, AircraftController player,
            List<Zone> zones, List<Vector3> taken, System.Text.StringBuilder report)
        {
            int soldiers = 0, aa = 0, skipped = 0;
            var folder = new GameObject(prefix + "_Units").transform;
            Undo.RegisterCreatedObjectUndo(folder.gameObject, "Base Units");
            folder.SetParent(unitsRoot, false);
            Physics.SyncTransforms();

            // Askerler: siperin arkasında (iç halka), yüzleri dışa
            foreach (float ang in SoldierRingAngles)
            {
                Vector3 local = BaseLocal(ang, 5.35f);
                if (PlaceUnit(GroundModelKind.Soldier, folder, prefix + "_Soldier_" + (soldiers + 1), baseRoot.TransformPoint(local),
                        YawOf(baseRoot, local), player, 0.45f, 1.4f, 0.8f, taken)) soldiers++;
                else skipped++;
            }
            foreach (Vector3 local in SoldierEntranceLocal)
            {
                if (PlaceUnit(GroundModelKind.Soldier, folder, prefix + "_Soldier_" + (soldiers + 1), baseRoot.TransformPoint(local),
                        YawOf(baseRoot, Vector3.forward), player, 0.45f, 1.4f, 0.8f, taken)) soldiers++;
                else skipped++;
            }
            // Uçaksavarlar: savunma hattı (siperin dışı)
            foreach (float ang in AaRingAngles)
            {
                Vector3 local = BaseLocal(ang, BaseAaRadius);
                if (PlaceUnit(GroundModelKind.AaTurret, folder, prefix + "_AA_" + (aa + 1), baseRoot.TransformPoint(local),
                        YawOf(baseRoot, local), player, 1.35f, 2.2f, 2.5f, taken)) aa++;
                else skipped++;
            }

            // Tanklar: üs çevresinde yay şeklinde rota (girişin önünden geçmez), iki tank karşılıklı uçlardan ileri-geri
            WaypointRoute route = BuildArcRoute(baseRoot, routesRoot, prefix + "_TankRoute", zones);
            int tanks = 0;
            if (route != null)
            {
                for (int i = 0; i < 2; i++)
                {
                    Transform wp = route.transform.GetChild(i == 0 ? 0 : route.transform.childCount - 1);
                    Vector3 next = route.transform.GetChild(i == 0 ? 1 : route.transform.childCount - 2).position;
                    Vector3 dir = next - wp.position;
                    dir.y = 0f;
                    GameObject tank = GroundModelUnits.TryInstantiate(GroundModelKind.Tank, folder, prefix + "_Tank_" + (i + 1), wp.position,
                        Quaternion.LookRotation(dir.normalized).eulerAngles.y, player);
                    if (tank == null) continue;
                    ConfigureTankRoute(tank.GetComponent<ToyTankAI>(), route);
                    tanks++;
                }
            }
            report.Append("\n").Append(prefix).Append(": ").Append(soldiers).Append(" asker, ").Append(aa).Append(" uçaksavar, ").Append(tanks)
                  .Append(" tank (rota ").Append(route != null ? route.transform.childCount + " nokta" : "YOK").Append(")");
            if (skipped > 0) report.Append(", yer bulunamayan ").Append(skipped);
        }

        private static float YawOf(Transform baseRoot, Vector3 localDir)
        {
            Vector3 d = baseRoot.TransformDirection(localDir);
            d.y = 0f;
            return d.sqrMagnitude < 0.0001f ? baseRoot.eulerAngles.y : Quaternion.LookRotation(d.normalized).eulerAngles.y;
        }

        private static bool PlaceUnit(GroundModelKind kind, Transform parent, string name, Vector3 desired, float yaw, AircraftController player,
            float radius, float height, float maxShift, List<Vector3> taken)
        {
            if (!TryFindStandSpot(desired, radius, height, maxShift, taken, out Vector3 spot)) return false;
            GameObject go = GroundModelUnits.TryInstantiate(kind, parent, name, spot, yaw, player);
            if (go == null) return false;
            taken.Add(spot);
            Physics.SyncTransforms();
            return true;
        }

        // ================================================================ Stratejik uçaksavarlar

        private static void PlaceStrategicAa(Scene scene, Transform unitsRoot, AircraftController player, List<Vector3> taken, System.Text.StringBuilder report)
        {
            var folder = new GameObject("Strategic_AA").transform;
            Undo.RegisterCreatedObjectUndo(folder.gameObject, "Strategic AA");
            folder.SetParent(unitsRoot, false);
            var notes = new List<string>();

            // Merdiven başı (üst kat sahanlığı), merdivene bakar
            if (PlaceUnit(GroundModelKind.AaTurret, folder, "M4_StairTop_AA", StairTopGuess, 0f, player, 1.35f, 2.2f, 4f, taken))
                notes.Add("merdiven başı");

            // Merdiven dibi (alt kat salonu), zeminde. Mobilya üstleri (kitaplık/dolap/şömine) kule için uygun değil:
            // şömine rafı ~1 birim dar, alt kat kitaplık tepeleri tavan collider'ının içinde, üst kat kitaplıklarında tavan
            // aralığı ~1 birim (üst kat kitaplığındaki mevcut M4_AA_2 olduğu gibi kalır).
            if (PlaceUnit(GroundModelKind.AaTurret, folder, "M2_StairFoot_AA", StairFootAaGuess, 180f, player, 1.35f, 2.2f, 6f, taken))
                notes.Add("merdiven dibi");

            report.Append("\nStratejik uçaksavar: ").Append(notes.Count).Append(" (").Append(string.Join(", ", notes)).Append(")");
        }

        private static readonly Vector3 StairFootAaGuess = new Vector3(-16f, 0f, 98f);

        // ================================================================ Tank rotaları

        private static WaypointRoute CreateRoute(Transform routesRoot, string name, List<Vector3> points, bool pingPong)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create Route");
            go.transform.SetParent(routesRoot, false);
            for (int i = 0; i < points.Count; i++)
            {
                var wp = new GameObject("WP_" + i);
                wp.transform.SetParent(go.transform, false);
                wp.transform.position = points[i];
            }
            var route = go.AddComponent<WaypointRoute>();
            var so = new SerializedObject(route);
            SetBool(so, "_pingPong", pingPong);
            so.ApplyModifiedPropertiesWithoutUndo();
            return route;
        }

        /// <summary>Üs çevresinde girişin iki yanını birleştiren 300°'lik yay (yarıçap boş zemine göre 12–15). Engelli noktalar atlanır.</summary>
        private static WaypointRoute BuildArcRoute(Transform baseRoot, Transform routesRoot, string name, List<Zone> zones)
        {
            var points = new List<Vector3>();
            for (int i = 0; i <= 10; i++)
            {
                float ang = -60f + i * 30f;   // Blender açısı: -60° (giriş sağı) → 240° (giriş solu); giriş -90°'de
                Vector3? chosen = null;
                foreach (float r in new[] { BaseRouteRadius, BaseRouteRadius + 1.5f, BaseRouteRadius - 1f, BaseRouteRadius + 3f })
                {
                    Vector3 p = SnapDown(baseRoot.TransformPoint(BaseLocal(ang, r)) + Vector3.up * 0.5f);
                    if (Mathf.Abs(p.y - baseRoot.position.y) > 0.3f || !TankFits(p)) continue;
                    if (points.Count > 0 && !TankPathClear(points[points.Count - 1], p)) continue;
                    chosen = p;
                    break;
                }
                if (chosen.HasValue) points.Add(chosen.Value);
            }
            return points.Count >= 2 ? CreateRoute(routesRoot, name, points, true) : null;
        }

        private static bool TankFits(Vector3 ground)
        {
            return !OverlapsSolid(ground + Vector3.up * 1.3f, new Vector3(1.6f, 1f, 2.3f), Quaternion.identity);
        }

        private static bool TankPathClear(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            d.y = 0f;
            float len = d.magnitude;
            if (len < 0.1f) return true;
            Vector3 dir = d / len;
            var hits = new RaycastHit[16];
            int n = Physics.BoxCastNonAlloc(a + Vector3.up * 1.3f, new Vector3(1.3f, 0.9f, 0.5f), dir, hits, Quaternion.LookRotation(dir), len,
                ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (!IsUnitCollider(hits[i].collider)) return false;
            }
            return true;
        }

        private static void ConfigureTankRoute(ToyTankAI tank, WaypointRoute route)
        {
            if (tank == null) return;
            var so = new SerializedObject(tank);
            SetObject(so, "_route", route);
            SetVector3(so, "_patrolCenter", route.transform.GetChild(0).position);
            so.ApplyModifiedProperties();
        }

        /// <summary>
        /// Mevcut tanklar (adında "Tank" geçen, hareketli ToyTankAI): bulunduğu yerden 4 yönde boş koridor uzunluğu ölçülür; en uzun
        /// eksende iki uç + orta noktadan oluşan ileri-geri rota atanır. Hava üsleri ve kara üsleri (zones) rotaya girmez.
        /// </summary>
        private static void AssignCorridorRoutes(Scene scene, Transform routesRoot, List<Zone> zones, System.Text.StringBuilder report)
        {
            var notes = new List<string>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == BaseDefenseRootName || root.name == ArmyBasesRootName) continue;
                foreach (ToyTankAI tank in root.GetComponentsInChildren<ToyTankAI>(true))
                {
                    if (!tank.name.Contains("Tank")) continue;
                    var so = new SerializedObject(tank);
                    if (so.FindProperty("_moveSpeed").floatValue <= 0f) continue;

                    Vector3 p = tank.transform.position;
                    Vector3 bestA = p, bestB = p;
                    float bestLen = 0f;
                    foreach (Vector3 axis in new[] { Vector3.right, Vector3.forward, (Vector3.right + Vector3.forward).normalized, (Vector3.right - Vector3.forward).normalized })
                    {
                        Vector3 a = p + axis * FreeRun(p, axis, zones);
                        Vector3 b = p - axis * FreeRun(p, -axis, zones);
                        float len = (a - b).magnitude;
                        if (len > bestLen)
                        {
                            bestLen = len;
                            bestA = a;
                            bestB = b;
                        }
                    }
                    if (bestLen < 8f)
                    {
                        notes.Add(tank.name + ": koridor yok (rastgele devriye kaldı)");
                        continue;
                    }
                    var pts = new List<Vector3> { bestA, (bestA + bestB) * 0.5f, bestB };
                    WaypointRoute route = CreateRoute(routesRoot, tank.name + "_CorridorRoute", pts, true);
                    ConfigureTankRoute(tank, route);
                    notes.Add(tank.name + " " + bestLen.ToString("0") + " birim");
                }
            }
            report.Append("\nKoridor rotaları: ").Append(string.Join("; ", notes));
        }

        /// <summary>Tankın yönde engelsiz, zemini aynı kotta ve yasak bölgeye girmeden gidebileceği mesafe (en fazla 26, uçtan 3 pay).</summary>
        private static float FreeRun(Vector3 from, Vector3 dir, List<Zone> zones)
        {
            const float step = 1f, max = 26f, margin = 3f;
            float d = 0f;
            Vector3 prev = from;
            while (d < max)
            {
                Vector3 p = from + dir * (d + step);
                Vector3 ground = SnapDown(p + Vector3.up * 0.5f);
                if (Mathf.Abs(ground.y - from.y) > 0.3f || !TankFits(new Vector3(p.x, from.y, p.z)) || InZone(p, zones, 2f)) break;
                if (!TankPathClear(prev, new Vector3(p.x, from.y, p.z))) break;
                prev = new Vector3(p.x, from.y, p.z);
                d += step;
            }
            return Mathf.Max(0f, d - margin);
        }

        private static bool InZone(Vector3 p, List<Zone> zones, float pad)
        {
            foreach (Zone z in zones)
            {
                if (Mathf.Abs(z.Center.y - p.y) > 15f) continue;
                float dx = p.x - z.Center.x, dz = p.z - z.Center.z;
                if (dx * dx + dz * dz < (z.Radius + pad) * (z.Radius + pad)) return true;
            }
            return false;
        }

        private static IEnumerable<Transform> AllAirfieldModels(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == ArmyBasesRootName) continue;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == AirfieldChildName) yield return t;
                }
            }
        }

        // ================================================================ Düşman hava üssü

        /// <summary>
        /// MiniatureAirfield kopyasını üst kattaki geniş boş alana kurar; dört yönden kalkış tırmanışı ve yaklaşma süzülüşü en açık
        /// olanı seçilir. Kök: "EnemyAirbase" (model + pist collider'ı, PopulateAirfield ile), pist eşiği: "RunwayThreshold" (EnemyAirbase).
        /// </summary>
        private static EnemyAirbase PlaceEnemyAirbase(Transform parent, System.Text.StringBuilder report)
        {
            var go = new GameObject("EnemyAirbase");
            Undo.RegisterCreatedObjectUndo(go, "Create Enemy Airbase");
            go.transform.SetParent(parent, false);
            Vector3 center = SnapDown(AirbaseGuess + Vector3.up * 0.5f);
            Vector3 footprintCenterLocal = new Vector3(-1.9f, 0f, 10f);   // hangar (−x) … rüzgâr tulumu (+x), pist 0 … 20

            float bestScore = float.MinValue, bestYaw = 0f;
            string bestNote = "";
            for (int k = 0; k < 4; k++)
            {
                float yaw = k * 90f;
                Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
                Vector3 origin = center - rot * footprintCenterLocal;
                float score = ScoreAirbase(origin, rot, out string note);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestYaw = yaw;
                    bestNote = note;
                }
            }
            Quaternion r = Quaternion.Euler(0f, bestYaw, 0f);
            go.transform.SetPositionAndRotation(center - r * footprintCenterLocal, r);

            if (!PopulateAirfield(go.transform))
            {
                report.Append("\nEnemyAirbase: ").Append(AirfieldFbx).Append(" yüklenemedi");
                return null;
            }

            var threshold = new GameObject("RunwayThreshold");
            Undo.RegisterCreatedObjectUndo(threshold, "Runway Threshold");
            threshold.transform.SetParent(go.transform, false);
            threshold.transform.localPosition = new Vector3(0f, AirfieldSurface, 1f);
            threshold.transform.localRotation = Quaternion.identity;
            var airbase = threshold.AddComponent<EnemyAirbase>();
            var so = new SerializedObject(airbase);
            SetFloat(so, "_runwayLength", AirfieldLength - 1f);
            so.ApplyModifiedPropertiesWithoutUndo();

            report.Append("\nEnemyAirbase: ").Append(go.transform.position.ToString("F1")).Append(", kalkış yönü ").Append(bestYaw.ToString("0"))
                  .Append("° (").Append(bestNote).Append(")");
            return airbase;
        }

        /// <summary>Hava üssü yerleşim puanı: taban alanı boş mu, kalkış tırmanışı ve yaklaşma süzülüşü ne kadar açık (SphereCast).</summary>
        private static float ScoreAirbase(Vector3 origin, Quaternion rot, out string note)
        {
            Vector3 dir = rot * Vector3.forward;
            Vector3 threshold = origin + rot * new Vector3(0f, AirfieldSurface, 1f);
            float score = 0f;

            bool footprintFree = !OverlapsSolid(origin + rot * new Vector3(-1.9f, 2.8f, 10f), new Vector3(11f, 2.5f, 10.8f), rot);
            if (!footprintFree) score -= 100f;
            // Taban tek düzlemde mi (halı / basamak üstüne yarım oturma yok)
            bool flat = true;
            for (float lx = -11f; lx <= 7.5f && flat; lx += 3f)
            {
                for (float lz = -0.5f; lz <= 20.5f; lz += 3f)
                {
                    Vector3 p = origin + rot * new Vector3(lx, 0f, lz);
                    if (!Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out RaycastHit h, 3f, ~0, QueryTriggerInteraction.Ignore) ||
                        Mathf.Abs(h.point.y - origin.y) > 0.07f)
                    {
                        flat = false;
                        break;
                    }
                }
            }
            if (!flat) score -= 100f;

            // Kalkış: pist sonundan 14° tırmanış, 7 birim yükseklikten sonra 20 birim düz
            Vector3 end = threshold + dir * 19f + Vector3.up * 1.2f;
            Vector3 climbTop = end + dir * 28f + Vector3.up * 7f;
            float climb = ClearDistance(end, climbTop, 1.4f) + ClearDistance(climbTop, climbTop + dir * 20f, 1.4f);
            // Yaklaşma: EnemyAirbase varsayılanları (22 geriden 7 yukarıdan) teker koyma noktasına; 8 birimlik ara nokta
            Vector3 approach = threshold - dir * 22f + Vector3.up * 7f;
            Vector3 touch = threshold + dir * 4f + Vector3.up * 1.2f;
            float glide = ClearDistance(approach - dir * 8f, approach, 1.4f) + ClearDistance(approach, touch - (touch - approach).normalized * 3f, 1.2f);
            float climbMax = (climbTop - end).magnitude + 20f;
            float glideMax = 8f + (touch - approach).magnitude - 3f;
            score += climb / climbMax * 50f + glide / glideMax * 50f;
            note = (footprintFree ? "alan boş" : "ALAN ÇAKIŞIYOR") + (flat ? ", taban düz" : ", TABAN DÜZ DEĞİL") + ", tırmanış %" + (climb / climbMax * 100f).ToString("0") +
                   ", yaklaşma %" + (glide / glideMax * 100f).ToString("0") + " açık";
            return score;
        }

        private static float ClearDistance(Vector3 a, Vector3 b, float radius)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.01f) return 0f;
            var hits = new RaycastHit[16];
            int n = Physics.SphereCastNonAlloc(a, radius, d / len, hits, len, ~0, QueryTriggerInteraction.Ignore);
            float closest = len;
            for (int i = 0; i < n; i++)
            {
                if (IsUnitCollider(hits[i].collider) || hits[i].distance <= 0f) continue;   // başlangıçta temas (zemin vb.) engel sayılmaz
                closest = Mathf.Min(closest, hits[i].distance);
            }
            return closest;
        }

        private static void BuildAirbaseFleet(Scene scene, EnemyAirbase airbase, Transform unitsRoot, Transform routesRoot, AircraftController player,
            System.Text.StringBuilder report)
        {
            GameObject enemies = FindSceneRoot(scene, EnemiesName);
            EnemyFighterAI template = enemies != null ? enemies.GetComponentInChildren<EnemyFighterAI>(true) : null;
            if (template == null)
            {
                report.Append("\nHava üssü filosu: şablon düşman uçağı (" + EnemiesName + ") yok — atlandı");
                return;
            }

            WaypointRoute patrol = BuildUpperPatrolRoute(airbase, routesRoot);
            var folder = new GameObject("M4_Airbase_Fleet").transform;
            Undo.RegisterCreatedObjectUndo(folder.gameObject, "Airbase Fleet");
            folder.SetParent(unitsRoot, false);

            Transform field = airbase.transform.parent;
            float[] parkZ = { 1.5f, 5.5f, 9.5f };
            float[] circuit = { 35f, 47f, 59f };
            int built = 0;
            for (int i = 0; i < parkZ.Length; i++)
            {
                var go = (GameObject)Object.Instantiate(template.gameObject, folder);
                Undo.RegisterCreatedObjectUndo(go, "Airbase Fighter");
                go.name = "M4_Airbase_Fighter_" + (i + 1);
                go.SetActive(true);
                Quaternion rot = field.rotation * Quaternion.Euler(0f, -90f, 0f);   // pist tarafına (−x) bakar
                go.transform.SetPositionAndRotation(field.TransformPoint(new Vector3(5.2f, 0f, parkZ[i])), rot);
                Physics.SyncTransforms();
                float bottom = go.transform.position.y;
                if (TryGetRendererBounds(go.transform, out Bounds b)) bottom = b.min.y;
                float offset = go.transform.position.y - bottom;
                go.transform.position = new Vector3(go.transform.position.x, airbase.SurfaceY + offset + 0.02f, go.transform.position.z);

                var ai = go.GetComponent<EnemyFighterAI>();
                var so = new SerializedObject(ai);
                SetObject(so, "_player", player);
                SetObject(so, "_airbase", airbase);
                SetObject(so, "_patrolRoute", patrol);
                SetFloat(so, "_circuitInterval", circuit[i]);
                SetVector3(so, "_patrolCenter", FleetPatrolCenter);
                SetVector3(so, "_patrolExtents", FleetPatrolExtents);
                so.ApplyModifiedPropertiesWithoutUndo();
                built++;
            }
            report.Append("\nHava üssü filosu: ").Append(built).Append(" uçak park yerinde (şablon ").Append(template.name).Append("), devriye rotası ")
                  .Append(patrol != null ? patrol.transform.childCount + " nokta" : "YOK (rastgele)");
        }

        /// <summary>Üst kat devriye döngüsü: geniş boş alanların üstünde (y ≈ 50) birbirini gören noktalar; hava üssünden başlar.</summary>
        private static WaypointRoute BuildUpperPatrolRoute(EnemyAirbase airbase, Transform routesRoot)
        {
            // Üst kat hava hacminde ızgara düğümleri (duvar kapı/pencere açıklıkları yükseklik farkıyla yakalansın diye iki kat)
            var nodes = new List<Vector3>();
            foreach (float y in new[] { 44f, 50f })
            {
                for (float x = -70f; x <= 40f; x += 10f)
                {
                    for (float z = -55f; z <= 175f; z += 10f)
                    {
                        var p = new Vector3(x, y, z);
                        Vector3 local = p - FleetPatrolCenter;
                        if (Mathf.Abs(local.x) > FleetPatrolExtents.x - 4f || Mathf.Abs(local.z) > FleetPatrolExtents.z - 4f) continue;
                        if (Physics.CheckSphere(p, 2.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                        // Yalnızca konağın içi: altında üst kat zemini, üstünde tavan
                        if (!Physics.Raycast(p, Vector3.down, out RaycastHit floor, 20f, ~0, QueryTriggerInteraction.Ignore) ||
                            floor.point.y < UpperFloorSurfaceY - 1f || floor.point.y > UpperFloorSurfaceY + 4f) continue;
                        if (!Physics.Raycast(p, Vector3.up, 30f, ~0, QueryTriggerInteraction.Ignore)) continue;
                        nodes.Add(p);
                    }
                }
            }
            if (nodes.Count < 3) return null;

            // Pist sonunun üstündeki havaya en yakın, oradan görülen düğüm başlangıç (kalkan uçak buradan rotaya katılır)
            Vector3 climbTop = airbase.Threshold + airbase.Direction * airbase.RunwayLength + Vector3.up * 8f;
            int start = -1;
            float startSqr = float.MaxValue;
            for (int i = 0; i < nodes.Count; i++)
            {
                float sqr = (nodes[i] - climbTop).sqrMagnitude;
                if (sqr < startSqr && Visible(climbTop, nodes[i])) { startSqr = sqr; start = i; }
            }
            if (start < 0) return null;

            // BFS (kenar: ≤ 22 birim, 1.8 yarıçaplı gövde için açık görüş hattı); en uzak (adım, sonra mesafe) düğüme yol
            var parent = new int[nodes.Count];
            var hops = new int[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) { parent[i] = -2; hops[i] = -1; }
            var queue = new Queue<int>();
            queue.Enqueue(start);
            parent[start] = -1;
            hops[start] = 0;
            int far = start;
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                for (int j = 0; j < nodes.Count; j++)
                {
                    if (parent[j] != -2 || (nodes[j] - nodes[cur]).sqrMagnitude > 22f * 22f || !Visible(nodes[cur], nodes[j])) continue;
                    parent[j] = cur;
                    hops[j] = hops[cur] + 1;
                    queue.Enqueue(j);
                    if (hops[j] > hops[far] || (hops[j] == hops[far] && (nodes[j] - nodes[start]).sqrMagnitude > (nodes[far] - nodes[start]).sqrMagnitude)) far = j;
                }
            }
            var path = new List<Vector3>();
            for (int k = far; k >= 0; k = parent[k]) path.Add(nodes[k]);
            path.Reverse();

            // İp germe: görüş hattı açık en uzak düğüme atla (gereksiz ara noktalar kalkar)
            var route = new List<Vector3> { path[0] };
            int at = 0;
            while (at < path.Count - 1)
            {
                int next = at + 1;
                for (int k = path.Count - 1; k > at + 1; k--)
                {
                    if ((path[k] - path[at]).sqrMagnitude <= 40f * 40f && Visible(path[at], path[k])) { next = k; break; }
                }
                route.Add(path[next]);
                at = next;
            }
            return route.Count >= 2 ? CreateRoute(routesRoot, "M4_Airbase_PatrolRoute", route, true) : null;
        }

        private static bool Visible(Vector3 a, Vector3 b)
        {
            return ClearDistance(a, b, 1.8f) >= (b - a).magnitude - 0.1f;
        }

        // ================================================================ Zemin / boşluk yardımcıları

        private static readonly Collider[] OverlapBuffer = new Collider[64];

        private static bool IsUnitCollider(Collider c)
        {
            return c.GetComponentInParent<EnemyUnitBase>() != null || c.GetComponentInParent<EnemyFighterAI>() != null ||
                   c.GetComponentInParent<AircraftController>() != null;
        }

        /// <summary>Kutunun içinde (tetikleyici ve hareketli birimler hariç) katı collider var mı.</summary>
        private static bool OverlapsSolid(Vector3 center, Vector3 halfExtents, Quaternion rot)
        {
            int n = Physics.OverlapBoxNonAlloc(center, halfExtents, OverlapBuffer, rot, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (!IsUnitCollider(OverlapBuffer[i])) return true;
            }
            return false;
        }

        private static Vector3 SnapDown(Vector3 p)
        {
            if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 4f, ~0, QueryTriggerInteraction.Ignore)) return hit.point;
            return p;
        }

        /// <summary>Tahmin noktası çevresinde (spiral arama) radius yarıçapında boş ve düz zemin.</summary>
        private static bool TryFindOpenSpot(Vector3 guess, float radius, float maxShift, out Vector3 spot)
        {
            for (float d = 0f; d <= maxShift; d += 1f)
            {
                int steps = d < 0.5f ? 1 : 12;
                for (int i = 0; i < steps; i++)
                {
                    Vector3 c = guess + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * d;
                    Vector3 ground = SnapDown(c + Vector3.up * 0.5f);
                    if (Mathf.Abs(ground.y - guess.y) > 0.3f) continue;
                    if (OverlapsSolid(ground + Vector3.up * 3.2f, new Vector3(radius * 0.72f, 3f, radius * 0.72f), Quaternion.identity)) continue;
                    if (!IsSupported(ground, radius * 0.9f)) continue;
                    spot = ground;
                    return true;
                }
            }
            spot = guess;
            return false;
        }

        private static bool TryFindStandSpot(Vector3 desired, float radius, float height, float maxShift, List<Vector3> taken, out Vector3 spot)
        {
            for (float d = 0f; d <= maxShift; d += 0.2f)
            {
                int steps = d < 0.1f ? 1 : 16;
                for (int i = 0; i < steps; i++)
                {
                    Vector3 c = desired + Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward * d;
                    if (!Physics.Raycast(c + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 2.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (hit.normal.y < 0.9f || IsUnitCollider(hit.collider)) continue;
                    Vector3 p = hit.point;
                    if (!IsSupported(p, radius) || !IsClear(p, radius, height)) continue;
                    bool near = false;
                    foreach (Vector3 q in taken)
                    {
                        if ((q - p).sqrMagnitude < (radius * 2f) * (radius * 2f)) { near = true; break; }
                    }
                    if (near) continue;
                    spot = p;
                    return true;
                }
            }
            spot = desired;
            return false;
        }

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

        private static bool IsClear(Vector3 p, float radius, float height)
        {
            Vector3 a = p + Vector3.up * (radius + 0.06f);
            Vector3 b = p + Vector3.up * Mathf.Max(radius + 0.06f, height - radius);
            int n = Physics.OverlapCapsuleNonAlloc(a, b, radius, OverlapBuffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (!IsUnitCollider(OverlapBuffer[i])) return false;
            }
            return true;
        }
    }
}
