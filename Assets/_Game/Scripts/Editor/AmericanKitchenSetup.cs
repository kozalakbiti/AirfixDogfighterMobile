using System.Collections.Generic;
using System.Text;
using AirfixDogfighter.AI;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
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
    ///    (Assets/_Game/Materials/Kitchen). Model Blender'da Unity eksenlerinde kuruldu: yerel −z kenarı arka tezgah sırtı, yerel −x
    ///    kenarı L'nin yan kolu; zemin platformu dolap/ada hizasında biter. Model ×12 yerleşime göre kesildi: yan kol güney duvar
    ///    sütununun (Holder 34) önünde, yan üst dolap ve fayans eski aplik yerinde (x ≈ 23.9) biter — kesik uç
    ///    CompleteKitchenWestWing ile tamamlanır (uç modülü + sırt paneli tezgah ucuna, aplik Holder 34 yüzüne); baca tavana kırpıldı;
    ///    doğu duvar sütununun (Holder 27) kaidesi ve başlığı için kuzine/fayans/baca sırtında 4–6 cm oyuk vardır.
    ///  • "Airfix_AmericanKitchen" kökü her çalıştırmada silinip yeniden kurulur: ×12 ölçekle Y çevresinde −90° döndürülüp üst kat
    ///    güney salonunun güneydoğu köşesine oturur: arka tezgah sırtı penceresiz doğu ahşap duvarına (x ≈ 44.71), yan kol tablolu/
    ///    aplikli penceresiz güney duvar parçasına (z ≈ −28.33) sıfır yaslanır (ikisi de ışınla ölçülür). Ada ve bar tabureleri
    ///    batıya, salonun açık merkezine ve kırmızı perdeli pencerelere bakar. Zemin platformu üst kat zeminine (y ≈ 34.95) oturur.
    ///  • Şömine (Mantel) ışığı ve üstündeki vazoyla birlikte mutfak dolaplarından ~1 birim boşluk kalacak kadar kuzeye kaydırılır
    ///    (hedef konuma göre: tekrar çalıştırmada birikmez; kuzeydeki kitaplığa çarpacak kadar kaydırılmaz).
    ///  • Yalnızca mutfak parçalarının hacmiyle fiilen kesişen dekor eşyaları (kitaplık ve kitapları, tablo, aplik, saksılar)
    ///    devre dışı bırakılır (SetActive false, silinmez) ve "_ClearedDecor" altında kaydedilir; bir sonraki çalıştırmada önce geri
    ///    açılır. Duvar, zemin, tavan, perde, pencere, sütun, merdiven, şömine ve oyun birimleri asla kapatılmaz.
    ///  • Tezgah, ada, kuzine, davlumbaz, dolap ve taburelerin her birine katı BoxCollider; L biçimli zemin platformuna MeshCollider;
    ///    cam kapaklara collider yok.
    ///  • Ada ve tezgahlardaki porselen tabak/kase/kupalar editörde yerleştirilmiş BreakableProp olur (kırılınca ödül fırlar).
    ///  • Düşman devriye hacimleri: hava üssü filosu FleetPatrol değerlerine çekilir; mutfak hacmine taşan diğer düşman uçaklarının
    ///    devriye kutuları en az alan kaybettiren yönden kırpılır, kırpılamayan (tamamen mutfak üstündeki) kutu ve uçak dışarı taşınır.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string KitchenFbx = ModelsFolder + "/AmericanKitchen.fbx";
        private const string KitchenMaterialFolder = "Assets/_Game/Materials/Kitchen";
        private const string KitchenRootName = "Airfix_AmericanKitchen";
        private const string ClearedRecordName = "_ClearedDecor";
        private const float KitchenScale = 12f;   // Blender metre → Unity (sahne 10 birim = 1 m; mutfak %20 büyük yerleşir)
        // Y −90°: yerel −z (sırt) → dünya +x (doğu duvarı), yerel −x (yan kol) → dünya −z (güney duvarı),
        // yerel +z (bar/tabureler) → dünya −x (salon merkezi), yerel +x (açık uç) → dünya +z (şömine tarafı).
        private const float KitchenYaw = -90f;
        private static readonly Vector3 EastWallProbe = new Vector3(30f, 48f, -12f);    // doğu duvarına (+x) ışın
        private static readonly Vector3 SouthWallProbe = new Vector3(30f, 48f, -15f);   // güney duvarına (−z) ışın
        private const float EastWallFallback = 44.71f;
        private const float SouthWallFallback = -28.33f;
        private const float KitchenAirMargin = 7f;         // devriye kutusu mutfaktan en az bu kadar uzak
        private const float OverlapTolerance = 0.02f;      // mutfak parçasına bu kadar dokunan (duvar yüzü gibi) çakışma sayılmaz
        private const float PropRootSearchPad = 10f;       // devre dışı bırakılacak üst obje: tüm renderer'ları mutfağa bu kadar yakın

        private const string FireplaceName = "Mantel (1)";
        private const string FireplaceNeighbourName = "BookShelf_1 (5)";   // şöminenin kuzeyindeki kitaplık (taşınmaz)
        private const float FireplaceGap = 1.2f;           // mutfak dolaplarının ucu ile şömine arası hedef boşluk
        private const float FireplaceNeighbourGap = 0.1f;

        private static readonly string[] StructuralKeywords =
        {
            "wall", "floor", "ceiling", "curtain", "window", "holder", "door", "stair", "banister", "roof", "carpet", "rug", "mantel"
        };

        private static readonly string[] KitchenDishPrefixes = { "Kitchen_Plate", "Kitchen_Bowl", "Kitchen_Mug" };
        private static readonly string[] KitchenBackRunNames = { "Kitchen_CounterSouthA", "Kitchen_CounterSouthB", "Kitchen_UpperSouthA", "Kitchen_UpperSouthB", "Kitchen_WorktopSouthB" };
        private const string KitchenGlassName = "Kitchen_Glass";
        private const string KitchenRangeName = "Kitchen_Range";
        private const string KitchenFloorName = "Kitchen_Floor";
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
            report.Append("\n  Sahne: ").Append(BuildKitchen(scene, out Bounds kitchenBounds, out string cleared, out string fireplace));
            report.Append("\n  Şömine: ").Append(fireplace);
            report.Append("\n  Devre dışı (mutfakla çakışan): ").Append(cleared);
            report.Append("\n  Devriye: ").Append(ClampPatrolVolumesAwayFromKitchen(kitchenBounds));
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

        private static string BuildKitchen(Scene scene, out Bounds final, out string cleared, out string fireplace)
        {
            final = default;
            cleared = "-";
            fireplace = "-";
            int restored = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != KitchenRootName) continue;
                restored += RestoreClearedDecor(scene, root.transform);
                Undo.DestroyObjectImmediate(root);
            }

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(KitchenFbx);
            if (model == null) return KitchenFbx + " yüklenemedi";

            Physics.SyncTransforms();
            float eastX = ProbeWall(EastWallProbe, Vector3.right, EastWallFallback, out bool eastFound);
            float southZ = ProbeWall(SouthWallProbe, Vector3.back, SouthWallFallback, out bool southFound);

            // Üst kat zemini (yalnızca "Floor" vuruşu; halı/eşya değil)
            float floorY = UpperFloorSurfaceY;
            foreach (RaycastHit h in Physics.RaycastAll(new Vector3(eastX - 16f, UpperFloorSurfaceY + 5f, southZ + 20f), Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.name.StartsWith("Floor")) { floorY = h.point.y; break; }
            }

            var rootGo = new GameObject(KitchenRootName);
            Undo.RegisterCreatedObjectUndo(rootGo, "Kitchen Root");
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            rootGo.transform.SetPositionAndRotation(new Vector3(eastX - 16f, floorY, southZ + 23f), Quaternion.Euler(0f, KitchenYaw, 0f));

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            instance.name = "AmericanKitchen";
            Transform t = instance.transform;
            t.SetParent(rootGo.transform, false);
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one * KitchenScale;

            // Sırt doğu duvarına, yan kol güney duvarına, platform tabanı zemine sıfır
            Physics.SyncTransforms();
            if (TryGetRendererBounds(t, out Bounds raw))
                t.position += new Vector3(eastX - raw.max.x, floorY - raw.min.y, southZ - raw.min.z);
            Physics.SyncTransforms();
            TryGetRendererBounds(t, out final);

            fireplace = MoveFireplaceClear(scene, instance.transform);
            Physics.SyncTransforms();
            // Batı kolun kesik ucu: uç modülü + sırt paneli + aplik sütuna (çakışan dekor taramasından ÖNCE: aplik kapatılmasın)
            fireplace += "; batı kolu: " + CompleteKitchenWestWing(scene, instance.transform);
            cleared = (restored > 0 ? "önceki " + restored + " eşya geri açıldı; " : "") + DisableDecorOverlappingKitchen(scene, rootGo.transform);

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
                    colliders += AddRangeColliders(go, r.bounds, floorY, rootGo.transform.rotation * Vector3.back);
                    continue;
                }
                if (go.name == KitchenFloorName)
                {
                    // L biçimli platform (şömine önü ve pencere sütunu köşesi kesik): sınır kutusu kesik bölgeleri de kaplardı
                    var mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
                    mc.convex = false;
                    colliders++;
                    continue;
                }
                if (go.TryGetComponent(out Collider _)) continue;   // batı uç modülü kendi collider'ı ile gelir
                var box = go.AddComponent<BoxCollider>();   // yerel mesh sınırlarına oturur
                box.isTrigger = false;
                colliders++;
            }

            Vector3 size = final.size;
            return "doğu duvarı x " + eastX.ToString("0.00") + (eastFound ? "" : " (varsayılan)") + ", güney duvarı z " + southZ.ToString("0.00") +
                   (southFound ? "" : " (varsayılan)") + "; x " + final.min.x.ToString("0.0") + "…" + final.max.x.ToString("0.0") + ", z " +
                   final.min.z.ToString("0.0") + "…" + final.max.z.ToString("0.0") + ", y " + final.min.y.ToString("0.00") + "…" + final.max.y.ToString("0.00") +
                   " (" + size.x.ToString("0.0") + " × " + size.z.ToString("0.0") + " × " + size.y.ToString("0.0") + "), " + colliders + " BoxCollider, " +
                   dishes + " kırılabilir porselen";
        }

        /// <summary>Duvarın iç yüzü: ışının vurduğu en yakın "Wall" objesi (önündeki dekor/sütun sayılmaz).</summary>
        private static float ProbeWall(Vector3 origin, Vector3 dir, float fallback, out bool found)
        {
            found = false;
            float best = float.MaxValue, value = fallback;
            foreach (RaycastHit h in Physics.RaycastAll(origin, dir, 40f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (!h.collider.name.StartsWith("Wall") || h.distance >= best) continue;
                best = h.distance;
                value = Mathf.Abs(dir.x) > 0.5f ? h.point.x : h.point.z;
                found = true;
            }
            return value;
        }

        /// <summary>
        /// Şömineyi (ve sınırları içindeki ışık/vazo gibi eşyaları) mutfak dolaplarının ucundan FireplaceGap kadar boşluk kalacak
        /// konuma kuzeye kaydırır; kuzeydeki kitaplığa çarpmayacak kadar sınırlar. Hedef konuma göre: tekrar çalıştırmada birikmez.
        /// </summary>
        private static string MoveFireplaceClear(Scene scene, Transform kitchen)
        {
            Transform mansion = FindRootChild(scene, "VictorianMansion_Root", FireplaceName);
            if (mansion == null) return FireplaceName + " yok — atlandı";
            if (!TryGetColliderOrRendererBounds(mansion, out Bounds fb)) return "şömine sınırı okunamadı";

            float cabinetEnd = float.MinValue;
            foreach (string n in KitchenBackRunNames)
            {
                Transform p = kitchen.Find(n);
                Renderer r = p != null ? p.GetComponent<Renderer>() : null;
                if (r != null) cabinetEnd = Mathf.Max(cabinetEnd, r.bounds.max.z);
            }
            if (cabinetEnd == float.MinValue) return "mutfak dolapları bulunamadı";

            float limit = float.MaxValue;
            Transform neighbour = FindRootChild(scene, "VictorianMansion_Root", FireplaceNeighbourName);
            if (neighbour != null && TryGetColliderOrRendererBounds(neighbour, out Bounds nb)) limit = nb.min.z - FireplaceNeighbourGap - fb.max.z;

            float wanted = cabinetEnd + FireplaceGap - fb.min.z;
            float delta = Mathf.Min(Mathf.Max(0f, wanted), limit);
            if (delta <= 0.001f) return "kaydırma gerekmedi (dolap ucu z " + cabinetEnd.ToString("0.00") + ", şömine z " + fb.min.z.ToString("0.00") + ")";

            // Şöminenin üstündeki/içindeki eşyalar (ışık, vazo): konumu şömine sınırında olan kök çocukları
            var movers = new List<Transform> { mansion };
            Bounds zone = fb;
            zone.Expand(new Vector3(1f, 0f, 1f));
            foreach (Transform c in mansion.parent)
            {
                if (c == mansion || !c.gameObject.activeSelf || !zone.Contains(c.position)) continue;
                string n = c.name.ToLowerInvariant();
                if (n.Contains("wall") || n.Contains("holder") || n.Contains("bookshelf") || n.Contains("carpet") || n.Contains("floor") || n.Contains("ceiling")) continue;
                movers.Add(c);
            }
            var names = new List<string>();
            foreach (Transform m in movers)
            {
                Undo.RecordObject(m, "Kitchen Move Fireplace");
                m.position += new Vector3(0f, 0f, delta);
                names.Add(m.name);
            }
            return "+" + delta.ToString("0.00") + " birim kuzeye (" + string.Join(", ", names) + "); dolap ucu z " + cabinetEnd.ToString("0.00") +
                   " → şömine z " + (fb.min.z + delta).ToString("0.00") + (delta < wanted - 0.001f ? " (kuzeydeki kitaplık sınırı)" : "");
        }

        private const string WestEndModuleName = "Kitchen_UpperWestEnd";
        private const string WestWingSconceName = "Lamp_2 (12)";
        private const string WestWingPillarName = "Holder (34)";
        private const float SconceWallInset = 0.31f;   // apliğin arka plakasının duvara gömülü kısmı (orijinal yerleşimden)

        /// <summary>
        /// Batı (yan) kolun kesik ucunu tamamlar (tekrar çalıştırılabilir, hedef konuma göre):
        ///  • Model yan üst dolabı ve fayans sırtı eski aplik yerinde (x ≈ 23.9) kesik bitiyordu; tezgah ise duvar sütununa
        ///    (Holder 34) kadar uzanıyordu. Kesik uca, sağlam güney üst dolap modülünün (UpperSouthB) odaya dönük bir kopyası,
        ///    tezgah ucuna kadar boşluğu dolduracak kadar ölçeklenip eklenir (kendi cam kapaklarıyla; yan paneli kesik kenarı kapatır).
        ///  • Fayans / ahşap sırt paneli doğu ucu sabit kalarak tezgah ucuna kadar uzatılır (BoxCollider ölçekle birlikte uzar).
        ///  • Duvar apliği (Lamp_2 (12)) dolapların önünden alınıp mutfak ile kırmızı perde arasındaki duvar sütununun yüzüne taşınır.
        /// </summary>
        public static string CompleteKitchenWestWing(Scene scene, Transform kitchen)
        {
            Transform west = kitchen.Find("Kitchen_UpperWest");
            Transform module = kitchen.Find("Kitchen_UpperSouthB");
            Transform back = kitchen.Find("Kitchen_BackPanelWest");
            Transform counter = kitchen.Find("Kitchen_CounterWest");
            Transform glass = kitchen.Find(KitchenGlassName);
            if (west == null || module == null || back == null || counter == null) return "parça bulunamadı";

            Transform old = kitchen.Find(WestEndModuleName);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            Physics.SyncTransforms();

            Bounds wb = west.GetComponent<Renderer>().bounds;
            float endX = counter.GetComponent<Renderer>().bounds.min.x;   // tezgah ucu (duvar sütununun önü)
            float gap = wb.min.x - endX;
            if (gap < 0.5f) return "boşluk yok";

            // 1) Uç modülü: UpperSouthB kopyası, Y +90° ile odaya (+z) döner, uzunluğu boşluğa göre ölçeklenir
            GameObject end = Object.Instantiate(module.gameObject, kitchen);
            end.name = WestEndModuleName;
            Undo.RegisterCreatedObjectUndo(end, "Kitchen West End");
            Transform et = end.transform;
            et.rotation = Quaternion.Euler(0f, 90f, 0f) * module.rotation;
            Renderer er = end.GetComponent<Renderer>();
            StretchAlongWorldX(et, gap / er.bounds.size.x);
            Bounds nb = er.bounds;
            et.position += new Vector3((endX + wb.min.x) * 0.5f - nb.center.x, wb.min.y - nb.min.y, wb.min.z - nb.min.z);
            if (!end.TryGetComponent(out BoxCollider _)) end.AddComponent<BoxCollider>().isTrigger = false;

            // Cam kapaklar: ortak cam mesh'inden UpperSouthB'ye ait üçgenler modülün yerel uzayına alınır
            int glassTris = 0;
            if (glass != null) glassTris = AddModuleGlass(glass, module, et);

            // 2) Sırt paneli: doğu ucu sabit, tezgah ucuna kadar
            Undo.RecordObject(back, "Kitchen Back Panel");
            Renderer br = back.GetComponent<Renderer>();
            float fixedMax = br.bounds.max.x;
            StretchAlongWorldX(back, (fixedMax - endX) / br.bounds.size.x);
            back.position += new Vector3(fixedMax - br.bounds.max.x, 0f, 0f);

            // 3) Aplik: duvar sütununun yüzüne (sütun ortası, arka plaka yüzeye gömülü)
            string sconce = "aplik/sütun bulunamadı";
            Transform lamp = FindRootChild(scene, "VictorianMansion_Root", WestWingSconceName);
            Transform pillar = FindRootChild(scene, "VictorianMansion_Root", WestWingPillarName);
            if (lamp != null && pillar != null && TryGetRendererBounds(pillar, out Bounds pb))
            {
                Undo.RecordObject(lamp, "Move Sconce");
                Bounds lb = lamp.GetComponent<Renderer>().bounds;
                lamp.position += new Vector3(pb.center.x - lb.center.x, 0f, (pb.max.z - SconceWallInset) - lb.min.z);
                sconce = "aplik x " + lb.center.x.ToString("0.00") + " → " + pb.center.x.ToString("0.00") + " (duvar sütunu yüzü)";
            }
            Physics.SyncTransforms();
            return "uç modülü x " + endX.ToString("0.00") + "…" + wb.min.x.ToString("0.00") + " (" + glassTris + " cam üçgeni), sırt paneli x " +
                   endX.ToString("0.00") + "'e uzadı; " + sconce;
        }

        /// <summary>Dünya X'ine hizalı yerel ekseni (90° katı dönüşler) verilen oranla ölçekler.</summary>
        private static void StretchAlongWorldX(Transform t, float factor)
        {
            int axis = 0;
            float best = 0f;
            for (int i = 0; i < 3; i++)
            {
                Vector3 a = Vector3.zero;
                a[i] = 1f;
                float d = Mathf.Abs(Vector3.Dot(t.rotation * a, Vector3.right));
                if (d > best) { best = d; axis = i; }
            }
            Vector3 s = t.localScale;
            s[axis] *= factor;
            t.localScale = s;
        }

        /// <summary>Ortak cam mesh'inden kaynak modülün sınırları içindeki üçgenleri kopyalar, yeni modülün çocuğu olarak ekler.</summary>
        private static int AddModuleGlass(Transform glass, Transform source, Transform target)
        {
            Mesh src = glass.GetComponent<MeshFilter>().sharedMesh;
            Bounds area = source.GetComponent<Renderer>().bounds;
            area.Expand(0.5f);
            Matrix4x4 toSource = source.worldToLocalMatrix * glass.localToWorldMatrix;
            Matrix4x4 toWorld = glass.localToWorldMatrix;
            Vector3[] v = src.vertices;
            Vector3[] n = src.normals;
            Vector2[] uv = src.uv;
            int[] tris = src.triangles;
            var map = new Dictionary<int, int>();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var outTris = new List<int>();
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 c = toWorld.MultiplyPoint3x4((v[tris[i]] + v[tris[i + 1]] + v[tris[i + 2]]) / 3f);
                if (!area.Contains(c)) continue;
                for (int k = 0; k < 3; k++)
                {
                    int idx = tris[i + k];
                    if (!map.TryGetValue(idx, out int ni))
                    {
                        ni = verts.Count;
                        map[idx] = ni;
                        verts.Add(toSource.MultiplyPoint3x4(v[idx]));
                        norms.Add(n.Length > idx ? toSource.MultiplyVector(n[idx]).normalized : Vector3.up);
                        uvs.Add(uv.Length > idx ? uv[idx] : Vector2.zero);
                    }
                    outTris.Add(ni);
                }
            }
            if (outTris.Count == 0) return 0;

            var mesh = new Mesh { name = "Kitchen_GlassWestEnd" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(outTris, 0);
            mesh.RecalculateBounds();

            var go = new GameObject(KitchenGlassName);
            Undo.RegisterCreatedObjectUndo(go, "Kitchen West End Glass");
            go.transform.SetParent(target, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = glass.GetComponent<Renderer>().sharedMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // cam: gölge ve collider yok
            go.isStatic = glass.gameObject.isStatic;
            return outTris.Count / 3;
        }

        private static Transform FindRootChild(Scene scene, string rootName, string childName)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != rootName) continue;
                Transform c = root.transform.Find(childName);
                if (c != null) return c;
            }
            return null;
        }

        private static bool TryGetColliderOrRendererBounds(Transform t, out Bounds b)
        {
            b = default;
            bool any = false;
            foreach (Collider c in t.GetComponentsInChildren<Collider>(false))
            {
                if (!c.enabled || c.isTrigger) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            return any || TryGetRendererBounds(t, out b);
        }

        /// <summary>
        /// Kuzine: tek sınır kutusu arka ısıtma rafının yüksekliğinde tüm ocak üstünü kapatırdı (görünmez duvar). İki katı kutu:
        /// gövde + ocak gözleri (zeminden ocak üstüne) ve arka kalkan/ısıtma rafı (arka 0.2 m şerit). Dünya kutuları yerel eksene çevrilir.
        /// </summary>
        private static int AddRangeColliders(GameObject go, Bounds world, float floorY, Vector3 backDir)
        {
            float cooktopTop = floorY + RangeCooktopHeight * KitchenScale;
            var body = new Bounds();
            body.SetMinMax(world.min, new Vector3(world.max.x, Mathf.Min(cooktopTop, world.max.y), world.max.z));
            // Arka şerit: mutfağın sırt yönündeki (dünya ekseninde) kenardan RangeShieldDepth kadar
            float d = RangeShieldDepth * KitchenScale;
            Vector3 sMin = world.min, sMax = world.max;
            if (Mathf.Abs(backDir.x) > Mathf.Abs(backDir.z))
            {
                if (backDir.x < 0f) sMax.x = sMin.x + d; else sMin.x = sMax.x - d;
            }
            else
            {
                if (backDir.z < 0f) sMax.z = sMin.z + d; else sMin.z = sMax.z - d;
            }
            var shield = new Bounds();
            shield.SetMinMax(sMin, sMax);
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

        // ================================================================ Çakışan dekor

        /// <summary>
        /// Yalnızca mutfak parçalarının (her parçanın kendi sınır kutusu, toplam dış kutu değil) hacmiyle fiilen kesişen dekor
        /// eşyalarını devre dışı bırakır; bunların üstünde duran küçük eşyalar havada kalmasın diye onlar da. Kapatılan birim: tüm
        /// renderer'ları mutfağın yakınında kalan en üst ata (ör. Clock, Books_Group_1 (7)); uzak parçaları olan ortak ebeveynler
        /// (ör. tabloyu taşıyan Table_2) kapatılmaz. Kapatılanlar mutfak kökünün altına kaydedilir (bir sonraki kurulumda geri açılır).
        /// </summary>
        private static string DisableDecorOverlappingKitchen(Scene scene, Transform kitchen)
        {
            var parts = new List<Bounds>();
            Bounds near = default;
            bool hasNear = false;
            foreach (Renderer r in kitchen.GetComponentsInChildren<Renderer>(false))
            {
                Bounds b = r.bounds;
                if (!hasNear) { near = b; hasNear = true; } else near.Encapsulate(b);
                b.Expand(-2f * OverlapTolerance);
                parts.Add(b);
            }
            near.Expand(2f * PropRootSearchPad);

            var disabled = new List<GameObject>();
            var disabledBounds = new List<Bounds>();
            var names = new List<string>();
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root.transform == kitchen || !root.activeInHierarchy) continue;
                    foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!r.enabled || r is ParticleSystemRenderer) continue;
                        Transform prop = PropRoot(r.transform, root.transform, near);
                        if (prop == null || !prop.gameObject.activeInHierarchy || disabled.Contains(prop.gameObject)) continue;
                        if (IsStructuralOrGameplay(r.transform, prop)) continue;

                        Bounds rb = r.bounds;
                        bool hit = pass == 0 ? IntersectsAny(rb, parts) : RestsOnAny(rb, disabledBounds);
                        if (!hit) continue;

                        TryGetRendererBounds(prop, out Bounds pb);
                        Undo.RecordObject(prop.gameObject, "Kitchen Clear Decor");
                        prop.gameObject.SetActive(false);
                        disabled.Add(prop.gameObject);
                        disabledBounds.Add(pb);
                        names.Add(PathFromRoot(prop));
                    }
                }
            }

            // Kayıt: _ClearedDecor/<sahne yolu> (bir sonraki kurulumda RestoreClearedDecor geri açar)
            var record = new GameObject(ClearedRecordName);
            record.transform.SetParent(kitchen, false);
            record.SetActive(false);
            foreach (string n in names) new GameObject(n).transform.SetParent(record.transform, false);
            return names.Count == 0 ? "yok" : names.Count + " eşya: " + string.Join(", ", names);
        }

        /// <summary>Önceki kurulumun kapattığı eşyaları geri açar (kayıt yolu: "Kök/Çocuk/..." ).</summary>
        private static int RestoreClearedDecor(Scene scene, Transform oldKitchen)
        {
            Transform record = oldKitchen.Find(ClearedRecordName);
            if (record == null) return 0;
            int count = 0;
            for (int i = 0; i < record.childCount; i++)
            {
                string path = record.GetChild(i).name;
                int slash = path.IndexOf('/');
                if (slash <= 0) continue;
                string rootName = path.Substring(0, slash), rest = path.Substring(slash + 1);
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root.name != rootName) continue;
                    Transform t = root.transform.Find(rest);
                    if (t == null || t.gameObject.activeSelf) continue;
                    Undo.RecordObject(t.gameObject, "Kitchen Restore Decor");
                    t.gameObject.SetActive(true);
                    count++;
                    break;
                }
            }
            return count;
        }

        /// <summary>Renderer'dan yukarı: tüm renderer'ları "near" içinde kalan en üst ata (kök hariç).</summary>
        private static Transform PropRoot(Transform t, Transform root, Bounds near)
        {
            if (t == root) return null;
            Transform best = t;
            for (Transform p = t.parent; p != null && p != root; p = p.parent)
            {
                if (!AllRenderersInside(p, near)) break;
                best = p;
            }
            return best;
        }

        private static bool AllRenderersInside(Transform t, Bounds near)
        {
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
            {
                Bounds b = r.bounds;
                if (!near.Contains(b.min) || !near.Contains(b.max)) return false;
            }
            return true;
        }

        private static string PathFromRoot(Transform t)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        private static bool IsStructuralOrGameplay(Transform renderer, Transform prop)
        {
            for (Transform p = renderer; p != null; p = p.parent)
            {
                string n = p.name.ToLowerInvariant();
                for (int k = 0; k < StructuralKeywords.Length; k++)
                {
                    if (n.Contains(StructuralKeywords[k])) return true;
                }
                if (p == prop) break;
            }
            return prop.GetComponentInChildren<Rigidbody>(true) != null || prop.GetComponentInChildren<EnemyFighterAI>(true) != null ||
                   prop.GetComponentInChildren<ToyTankAI>(true) != null || prop.GetComponentInChildren<WaypointRoute>(true) != null;
        }

        private static bool IntersectsAny(Bounds b, List<Bounds> parts)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Intersects(b)) return true;
            }
            return false;
        }

        /// <summary>b, devre dışı bırakılan bir eşyanın üst yüzünde duruyor mu (ayak izi içinde, tabanı üst yüze yakın)?</summary>
        private static bool RestsOnAny(Bounds b, List<Bounds> supports)
        {
            for (int i = 0; i < supports.Count; i++)
            {
                Bounds s = supports[i];
                bool inside = b.center.x > s.min.x && b.center.x < s.max.x && b.center.z > s.min.z && b.center.z < s.max.z;
                if (inside && b.min.y > s.min.y + 0.5f && Mathf.Abs(b.min.y - s.max.y) < 1f) return true;
            }
            return false;
        }

        private static bool IsKitchenDish(string name)
        {
            for (int i = 0; i < KitchenDishPrefixes.Length; i++)
            {
                if (name.StartsWith(KitchenDishPrefixes[i])) return true;
            }
            return false;
        }

        // ================================================================ Devriye

        /// <summary>
        /// Hava üssü filosunu FleetPatrol hacmine çeker; mutfağa (+ KitchenAirMargin) taşan diğer düşman uçaklarının devriye kutusunu
        /// dört yatay yönden en az hacim kaybettirenle kırpar. Hiçbir yönde kırpılamayan (kutusu mutfağın üstünde kalan) uçağın kutusu
        /// ve kendisi en kısa yönde mutfak dışına taşınır.
        /// </summary>
        private static string ClampPatrolVolumesAwayFromKitchen(Bounds keepOut)
        {
            if (keepOut.size.sqrMagnitude < 1f) return "mutfak sınırı yok — atlandı";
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
                Vector3 shift = Vector3.zero;
                bool fleet = ai.name.StartsWith("M4_Airbase_Fighter") || (routeProp != null && routeProp.objectReferenceValue != null &&
                             routeProp.objectReferenceValue.name == "M4_Airbase_PatrolRoute");
                if (fleet)
                {
                    nc = FleetPatrolCenter;
                    ne = FleetPatrolExtents;
                }
                else if (!ClipBoxAway(c - e, c + e, kMin, kMax, out nc, out ne))
                {
                    if (!ShiftBoxAway(c - e, c + e, kMin, kMax, out shift)) continue;
                    nc = c + shift;
                    ne = e;
                }
                if ((nc - c).sqrMagnitude < 0.0001f && (ne - e).sqrMagnitude < 0.0001f) continue;

                Undo.RecordObject(ai, "Kitchen Patrol Clamp");
                centerProp.vector3Value = nc;
                extentsProp.vector3Value = ne;
                so.ApplyModifiedProperties();

                // Uçağın kendisi mutfak hacminin (+ pay) içindeyse kutuyla birlikte taşı
                Vector3 pos = ai.transform.position;
                bool inside = pos.x > kMin.x && pos.x < kMax.x && pos.z > kMin.z && pos.z < kMax.z && pos.y > kMin.y && pos.y < kMax.y;
                if (inside)
                {
                    Vector3 move = shift != Vector3.zero ? shift : new Vector3(Mathf.Clamp(pos.x, nc.x - ne.x, nc.x + ne.x) - pos.x, 0f, Mathf.Clamp(pos.z, nc.z - ne.z, nc.z + ne.z) - pos.z);
                    Undo.RecordObject(ai.transform, "Kitchen Move Fighter");
                    ai.transform.position = pos + move;
                }
                changed.Add(ai.name + " z " + (nc.z - ne.z).ToString("0") + "…" + (nc.z + ne.z).ToString("0") + ", x " + (nc.x - ne.x).ToString("0") + "…" +
                            (nc.x + ne.x).ToString("0") + (inside ? " (uçak taşındı)" : ""));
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
            if (!Overlaps(min, max, kMin, kMax)) return false;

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

        /// <summary>
        /// Kırpılamayan kutu: mutfaktan çıkması için en kısa yatay öteleme (kuzey/güney/doğu/batı); yeni merkezi konak içinde
        /// (altında üst kat zemini, üstünde tavan) kalmayan yönler (ör. doğu duvarının dışı) elenir.
        /// </summary>
        private static bool ShiftBoxAway(Vector3 min, Vector3 max, Vector3 kMin, Vector3 kMax, out Vector3 shift)
        {
            shift = Vector3.zero;
            if (!Overlaps(min, max, kMin, kMax)) return false;
            Vector3 center = (min + max) * 0.5f;
            var options = new[]
            {
                new Vector3(0f, 0f, kMax.z - min.z), new Vector3(0f, 0f, kMin.z - max.z),
                new Vector3(kMax.x - min.x, 0f, 0f), new Vector3(kMin.x - max.x, 0f, 0f)
            };
            float best = float.MaxValue;
            for (int i = 0; i < options.Length; i++)
            {
                float len = options[i].magnitude;
                if (len >= best || !IsIndoorsUpper(center + options[i])) continue;
                best = len;
                shift = options[i];
            }
            return best < float.MaxValue;
        }

        private static bool IsIndoorsUpper(Vector3 p)
        {
            if (Physics.CheckSphere(p, 2f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (!Physics.Raycast(p, Vector3.down, out RaycastHit floor, 40f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (floor.point.y < UpperFloorSurfaceY - 1f || floor.point.y > UpperFloorSurfaceY + 6f) return false;
            return Physics.Raycast(p, Vector3.up, 40f, ~0, QueryTriggerInteraction.Ignore);
        }

        private static bool Overlaps(Vector3 min, Vector3 max, Vector3 kMin, Vector3 kMax) =>
            min.x < kMax.x && max.x > kMin.x && min.z < kMax.z && max.z > kMin.z && min.y < kMax.y && max.y > kMin.y;
    }
}
