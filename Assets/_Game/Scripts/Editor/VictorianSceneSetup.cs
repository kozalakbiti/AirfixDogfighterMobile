using System.Collections.Generic;
using AirfixDogfighter.AI;
using AirfixDogfighter.Cameras;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using AirfixDogfighter.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/Açık Sahneye Oyunu Kur": açık olan hazır konak sahnesini (ör. Victorian Interiors "Test Scene_4") oyuna çevirir.
    ///
    ///  1. Tüm root objeleri "VictorianMansion_Root" altında toplar ve 10× ölçekler (1 m = 10 birim, maket uçak dünyası).
    ///     Kamera, Canvas ve EventSystem kökte kalır. Nokta/spot ışıkların range'i 10×, şiddeti 100× (ters-kare düşüşü korur),
    ///     reflection probe kutuları 10× büyütülür. Bozuk FPSController objeleri silinir.
    ///  2. Collider'ı olmayan (≥ 30 cm) mesh'lere MeshCollider ekler (uçak duvara çarpsın, zemin analizi yapılabilsin).
    ///  3. Konağı ışın taramasıyla analiz eder: tavanlı iç zeminler (+ halılar), uçuş boşluğu genişliği ve mobilya üst yüzeyleri.
    ///     En geniş salon boşluğuna oyuncu uçağı (zeminden ≈ 12 birim), farklı odalara 3 düşman uçağı, açık zemin/halılara
    ///     4 tank, düz masa/sehpa/dolap üstlerine 8 asker yerleştirir; kamera (MainCamera + ChaseCameraController) ve HUD kurar.
    ///  4. Sahneyi Assets/_Game/Scenes/VictorianAirfixBattle.unity olarak kaydeder; orijinal sahne dosyası değişmez.
    ///
    /// Tekrar çalıştırılırsa (konak zaten ölçekliyse) yalnızca oyun objelerini yeniden kurar.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string MansionRootName = "VictorianMansion_Root";
        private const string SceneFolder = "Assets/_Game/Scenes";
        private const string TargetScenePath = SceneFolder + "/VictorianAirfixBattle.unity";
        private const string MaterialFolder = "Assets/_Game/Materials/Villa";

        private const string PlayerName = "PlayerPlane";
        private const string HudName = "GameHUD";
        private const string FxName = "CombatFX";
        private const string EnemiesName = "Enemies";
        private const string GroundUnitsName = "GroundUnits";

        /// <summary>Konak ölçeği: gerçek 1 m = 10 Unity birimi.</summary>
        private const float ToyScale = 10f;

        /// <summary>URP nokta/spot ışıkları ters-kare düşer: mesafe 10× olunca aynı aydınlık için şiddet 100× olmalı.</summary>
        private const float LightIntensityScale = ToyScale * ToyScale;

        private const float PlayerFloorClearance = 12f;
        private const float MinColliderExtent = 3f;      // bundan küçük (≈ 30 cm altı) eşyalara collider eklenmez
        private const float TankScale = 0.325f;
        private const float SoldierScale = 0.4f;
        private const float PlayerMaxHealth = 250f;

        private static readonly string[] LivingRoomWords = { "living", "salon", "lounge", "parlor", "parlour", "sitting", "drawing", "hall", "oturma" };
        private static readonly string[] RugWords = { "rug", "carpet", "mat", "hali", "kilim" };
        private static readonly string[] FurnitureTopWords =
        {
            "table", "desk", "cabinet", "dresser", "sideboard", "commode", "chest", "console", "bureau", "piano", "counter",
            "shelf", "drawer", "buffet", "nightstand", "bedside", "cupboard", "wardrobe", "masa", "sehpa", "dolap", "komodin"
        };

        public static void SetupOpenScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogWarning("[Airfix] Açık bir sahne yok.");
                return;
            }

            if (!EditorUtility.DisplayDialog("Airfix — Açık Sahneye Oyunu Kur",
                    "'" + scene.name + "' sahnesi 10× maket ölçeğine çevrilecek, oyun objeleri yerleştirilecek ve sonuç\n" +
                    TargetScenePath + "\nolarak kaydedilecek (varsa üzerine yazılır).\n\nOrijinal sahne dosyası değiştirilmez.",
                    "Kur ve Kaydet", "Vazgeç"))
            {
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Açık Sahneye Oyunu Kur");
            int undoGroup = Undo.GetCurrentGroup();

            RemoveExisting(PlayerName);
            RemoveExisting(HudName);
            RemoveExisting(FxName);
            RemoveExisting(EnemiesName);
            RemoveExisting(GroundUnitsName);

            int removedFps = RemoveFpsControllers(scene);
            Camera camera = FindOrCreateMainCamera(scene);
            Transform mansion = GroupAndScaleMansion(scene, out bool newlyScaled);
            int scaledLights = newlyScaled ? ScaleLightsAndProbes(mansion) : 0;
            int addedColliders = EnsureColliders(mansion);
            Physics.SyncTransforms();

            if (!TryGetRendererBounds(mansion, out Bounds bounds))
            {
                Debug.LogError("[Airfix] Konakta görünür mesh bulunamadı; kurulum durduruldu.");
                Undo.CollapseUndoOperations(undoGroup);
                return;
            }

            Survey survey = Survey.Run(bounds);
            Materials m = CreateMaterials();

            BuildCombatFx(m);
            AircraftController player = BuildPlayer(m, survey, bounds, out Vector3 playerPos);
            int enemies = BuildEnemyPlanes(m, survey, player, playerPos);
            int tanks = BuildTanks(m, survey, player, playerPos);
            int soldiers = BuildSoldiers(m, survey, player, playerPos);
            SetupCamera(camera, player, bounds);
            BuildHud(player);
            string lighting = ApplyLighting(mansion, survey);

            Undo.CollapseUndoOperations(undoGroup);
            Selection.activeGameObject = player.gameObject;

            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);

            Debug.Log("[Airfix] Konak kuruldu: ölçek " + (newlyScaled ? "10× uygulandı" : "zaten 10× (atlandı)") +
                      ", " + scaledLights + " ışık/probe ölçeklendi, " + removedFps + " FPSController silindi, " +
                      addedColliders + " MeshCollider eklendi. Zemin örneği: " + survey.Floors.Count + ", mobilya üstü: " + survey.Tops.Count +
                      ". Yerleşen: 1 oyuncu, " + enemies + "/3 düşman uçak, " + tanks + "/4 tank, " + soldiers + "/8 asker. " +
                      lighting + " " + (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        // ================================================================ Hazır odaları kapılara bağla (zemin: banyo + kütüphane, üst kat: yatak odası + aynalı kütüphane)

        private const string WingsRootName = "Airfix_Wings";
        private const string WingUnitsName = "WingUnits";
        private const float MinPassageWidth = 8f;          // uçak gövdesi 3.4 birim; 0.8 m'den dar kapılar atlanır
        private const float WingStagingOffset = 20000f;    // hizalama öncesi geçici konum (konaktan uzak)
        private const float WingSillGap = 0.08f;           // iki eşik/dış duvar yüzü 0.08 birim ayrık: aynı düzlemde z-fighting olmasın
        private const float UpperFloorRise = 15f;          // en alt kapı zemininden ≥ 1.5 m yukarıdaki kapılar üst kat sayılır
        private const float SealThickness = 2f;            // odanın dışına çıkışı kapatan görünmez collider kabuğu
        private const float MaxCoreExtent = 300f;          // 30 m'den büyük parçalar (gökyüzü küresi, arazi) oda sınırına katılmaz
        private const int WingTanks = 1;
        private const int WingSoldiers = 3;

        private static readonly string[] DoorExcludeWords =
            { "frame", "handle", "knob", "hinge", "trim", "casing", "lock", "stopper", "doormat", "bell", "sign", "arch", "way" };
        private static readonly string[] ExcludedRootWords = { "fpscontroller", "firstperson", "fps_", "player", "camera" };

        private static readonly string[] FrameWords = { "frame", "casing", "jamb", "architrave", "trim", "doorway" };
        private static readonly string[] FrameExcludeWords = { "window", "picture", "painting", "photo", "portrait", "mirror", "bed" };

        private struct ReadyRoomSpec
        {
            public string Name;
            public string[] SourceScenes;   // ilk sahne kullanılır (zorunlu bağlama)
            public Vector3 Scale;           // (-10, 10, 10): X'te aynalanmış, alt kattaki kopyadan farklı düzen
            public bool UpperFloor;         // üst kattaki kapılara bağlanır
        }

        private static readonly ReadyRoomSpec[] ReadyRooms =
        {
            new ReadyRoomSpec { Name = "Wing_Bathroom", SourceScenes = new[] { "Test Scene_3" }, Scale = new Vector3(10f, 10f, 10f) },
            new ReadyRoomSpec { Name = "Wing_Library", SourceScenes = new[] { "Test Scene_2" }, Scale = new Vector3(10f, 10f, 10f) },
            // Üst kat odaları (Wing_UpperBedroom / Wing_UpperLibrary) hatalı hizalandığı için kaldırıldı; bkz. "Airfix/Üst Kat Odalarını Kaldır".
        };

        // ---------------------------------------------------------------- Oda girişi z-fighting düzeltmesi

        // Önce 0.25 denendi (duvar kalınlığına yetmedi); şimdi +2.5 daha: toplam 2.75 birim. Uygulanan miktar işaret objesinin
        // adında tutulur, komut tekrar çalışınca yalnızca eksik kalan kadar kaydırılır.
        private const float EntranceExtraGap = 2.75f;
        private const float EntranceFrameReach = 1.5f;     // girişe bu mesafedeki kendi kasa/çerçeve parçaları gizlenir
        private const string LegacyEntranceMarker = "Airfix_EntranceGapApplied";   // ilk sürüm: 0.25 uygulanmış
        private const string EntranceMarkerPrefix = "Airfix_EntranceGap=";
        private const int MaxOpeningPanels = 8;
        private static readonly string[] WoodMaterialWords = { "wood", "oak", "walnut", "mahogany", "timber", "cherry", "pine", "ahsap" };
        private static readonly string[] WingAuxSuffixes = { "_ExitSeal", "_Threshold", "_DoorTunnel", "_OpeningPanels", "_Ceiling" };

        private static bool IsWingAux(string name)
        {
            for (int i = 0; i < WingAuxSuffixes.Length; i++)
            {
                if (name.EndsWith(WingAuxSuffixes[i], System.StringComparison.Ordinal)) return true;
            }
            return false;
        }
        private static readonly string[] EntranceFrameWords =
            { "frame", "casing", "jamb", "architrave", "trim", "doorway", "molding", "moulding", "lintel", "threshold" };

        private struct Entrance
        {
            public bool AlongX;      // giriş normali X ekseninde mi (değilse Z)
            public float Sign;       // konaktan odaya (+1 / −1)
            public float WingFace;   // odanın konağa bakan yüzünün eksen koordinatı
            public float Pass;       // geçiş ortası (teğet eksende)
            public float HalfWidth, Floor, Top;
        }

        /// <summary>
        /// "Airfix/Oda Girişlerindeki Titremeyi Gider": Wing_Bathroom / Wing_Library'yi (ve ExitSeal kabuklarını) kapının dış normali
        /// yönünde toplam 2.75 birim kaydırır (eksik kalan kadar), girişe 1.5 birim içindeki kendi kasa/çerçeve Renderer'larını kapatır,
        /// aradaki 2.83 birimlik boşluğu koyu ahşap DoorTunnel ile kapatır ve oda içinden dış boşluğa açılan kapı/boşlukların arkasına panel koyar.
        /// </summary>
        public static void FixWingEntrances()
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform wingsRoot = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == WingsRootName) wingsRoot = go.transform;
            }
            if (wingsRoot == null)
            {
                Debug.LogWarning("[Airfix] Açık sahnede " + WingsRootName + " yok; önce 'Airfix/Hazır Odaları Kapılara Bağla' çalıştırın.");
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Oda Girişlerindeki Titremeyi Gider");
            int undoGroup = Undo.GetCurrentGroup();

            var wings = new List<Transform>();
            foreach (Transform child in wingsRoot)
            {
                string n = child.name;
                if (n.StartsWith("Wing_", System.StringComparison.Ordinal) && !n.StartsWith(UpperWingPrefix, System.StringComparison.Ordinal) && !IsWingAux(n))
                {
                    wings.Add(child);
                }
            }

            Material fallbackWood = Mat("Airfix_ThresholdWood", new Color(0.16f, 0.09f, 0.05f), 0.35f);
            var report = new System.Text.StringBuilder();
            foreach (Transform wing in wings)
            {
                report.Append("\n  ").Append(wing.name).Append(": ");
                Transform seal = wingsRoot.Find(wing.name + "_ExitSeal");
                if (!TryGetEntrance(wing, seal, out Entrance e))
                {
                    report.Append("giriş (ExitSeal) bulunamadı — atlandı");
                    continue;
                }

                // 1. Konak dış duvarından ayır: toplam 2.75 birime tamamla (daha önce uygulanan miktar işaretten okunur)
                float applied = ReadEntranceGap(wing, out Transform marker);
                float shiftBy = EntranceExtraGap - applied;
                if (Mathf.Abs(shiftBy) > 0.001f)
                {
                    Vector3 shift = (e.AlongX ? Vector3.right : Vector3.forward) * (e.Sign * shiftBy);
                    Undo.RecordObject(wing, "Shift Wing Out");
                    wing.position += shift;
                    Undo.RecordObject(seal, "Shift Wing Seal Out");
                    seal.position += shift;
                    e.WingFace += e.Sign * shiftBy;
                }
                if (marker == null)
                {
                    var markerGo = new GameObject(EntranceMarkerPrefix) { tag = "EditorOnly" };
                    Undo.RegisterCreatedObjectUndo(markerGo, "Entrance Marker");
                    markerGo.transform.SetParent(wing, false);
                    marker = markerGo.transform;
                }
                Undo.RecordObject(marker.gameObject, "Entrance Marker");
                marker.name = EntranceMarkerPrefix + EntranceExtraGap.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                Physics.SyncTransforms();

                // 2. Kendi kasa/çerçeveleri gizle, 3. aradaki boşluğu koyu ahşap tünelle kapat
                int frames = HideEntranceFrames(wing, e);
                RemoveExisting(wing.name + "_Threshold");   // önceki ince kaplama (0.33'lük boşluk için)
                Material wood = PickWoodMaterial(wing, fallbackWood);
                BuildDoorTunnel(wingsRoot, wing.name + "_DoorTunnel", e, wood);

                // 4. Odanın içinden konak dışındaki boşluğa açılan diğer kapı/kapı boşluklarının arkasına kapatıcı panel
                Material wall = PickWallMaterial(wing, wood);
                int panels = SealOpenings(wingsRoot, wing, e, wall);

                report.Append(Mathf.Abs(shiftBy) > 0.001f
                          ? shiftBy.ToString("0.##") + " birim daha dışarı kaydırıldı (toplam " + EntranceExtraGap + ", " + (e.AlongX ? "X" : "Z") + (e.Sign > 0f ? "+" : "−") + ")"
                          : "zaten " + EntranceExtraGap + " birim dışarıdaydı")
                      .Append(", gizlenen kendi kasa/çerçeve: ").Append(frames)
                      .Append(", DoorTunnel (").Append((WingSillGap + EntranceExtraGap).ToString("0.##")).Append(" birim, ").Append(wood.name).Append(")")
                      .Append(", dış boşluğa açılan kapı/boşluk paneli: ").Append(panels)
                      .Append(" (geçiş ").Append((e.HalfWidth * 2f / ToyScale).ToString("0.00")).Append(" m)");
            }

            Physics.SyncTransforms();
            Undo.CollapseUndoOperations(undoGroup);
            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);
            Debug.Log("[Airfix] Oda girişleri: " + wings.Count + " oda işlendi." + report + "\n" +
                      (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        /// <summary>
        /// Girişi ExitSeal'in konağa bakan parçalarından okur: Near_A/Near_B (geçişin iki yanı), Near_Top (geçiş üstü),
        /// Near_Below (eşik altı). Parçalar odanın kendi duvarının içindedir; konağa en yakın yüzleri odanın giriş yüzüdür.
        /// </summary>
        private static bool TryGetEntrance(Transform wing, Transform seal, out Entrance e)
        {
            e = default;
            if (seal == null || !TryGetCoreBounds(wing, out Bounds core)) return false;
            bool hasA = TrySealPiece(seal, "Near_A", out Bounds a), hasB = TrySealPiece(seal, "Near_B", out Bounds b);
            bool hasTop = TrySealPiece(seal, "Near_Top", out Bounds top), hasBelow = TrySealPiece(seal, "Near_Below", out Bounds below);
            Bounds side = hasA ? a : hasB ? b : hasTop ? top : below;
            if (!hasA && !hasB && !hasTop) return false;

            e.AlongX = side.size.x < side.size.z;
            float sideAxis = e.AlongX ? side.center.x : side.center.z, coreAxis = e.AlongX ? core.center.x : core.center.z;
            float toMansion = Mathf.Sign(sideAxis - coreAxis);   // parça, oda merkezine göre konak tarafında
            e.Sign = -toMansion;
            e.WingFace = toMansion > 0f ? (e.AlongX ? side.max.x : side.max.z) : (e.AlongX ? side.min.x : side.min.z);

            float lowEdge, highEdge;
            if (hasTop)
            {
                lowEdge = e.AlongX ? top.min.z : top.min.x;
                highEdge = e.AlongX ? top.max.z : top.max.x;
            }
            else if (hasA && hasB)
            {
                lowEdge = Mathf.Min(e.AlongX ? a.max.z : a.max.x, e.AlongX ? b.max.z : b.max.x);
                highEdge = Mathf.Max(e.AlongX ? a.min.z : a.min.x, e.AlongX ? b.min.z : b.min.x);
            }
            else
            {
                return false;
            }
            e.Pass = (lowEdge + highEdge) * 0.5f;
            e.HalfWidth = (highEdge - lowEdge) * 0.5f;
            e.Floor = hasBelow ? below.max.y : side.min.y;
            e.Top = hasTop ? top.min.y : e.Floor + 23f;
            return e.HalfWidth > 0.5f;
        }

        private static bool TrySealPiece(Transform seal, string name, out Bounds bounds)
        {
            bounds = default;
            Transform piece = seal.Find(name);
            var box = piece != null ? piece.GetComponent<BoxCollider>() : null;
            if (box == null) return false;
            bounds = new Bounds(piece.TransformPoint(box.center), Vector3.Scale(box.size, piece.lossyScale));
            return true;
        }

        /// <summary>Girişin 1.5 birim çevresindeki odanın kendi kasa/çerçeve/pervaz parçalarının Renderer'larını kapatır.</summary>
        private static int HideEntranceFrames(Transform wing, Entrance e)
        {
            Vector3 center = EntrancePoint(e, e.WingFace, e.Pass, (e.Floor + e.Top) * 0.5f);
            Vector3 size = e.AlongX
                ? new Vector3(EntranceFrameReach * 2f, e.Top - e.Floor + EntranceFrameReach * 2f, e.HalfWidth * 2f + EntranceFrameReach * 2f)
                : new Vector3(e.HalfWidth * 2f + EntranceFrameReach * 2f, e.Top - e.Floor + EntranceFrameReach * 2f, EntranceFrameReach * 2f);
            var region = new Bounds(center, size);

            int hidden = 0;
            var accepted = new HashSet<Transform>();
            foreach (Transform t in wing.GetComponentsInChildren<Transform>(false))
            {
                if (HasAcceptedAncestor(t, accepted)) continue;
                string n = t.name.ToLowerInvariant();
                if (!ContainsAny(n, EntranceFrameWords) || ContainsAny(n, FrameExcludeWords)) continue;
                if (!TryGetMeshBounds(t, out Bounds b) || !region.Intersects(b)) continue;
                accepted.Add(t);
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                {
                    if (!r.enabled) continue;
                    Undo.RecordObject(r, "Hide Entrance Frame");
                    r.enabled = false;
                }
                hidden++;
            }
            return hidden;
        }

        /// <summary>
        /// Konak dış duvarı ile oda duvarı arasındaki 2.83 birimlik (0.08 + 2.75) boşluğu 4 duvarlı kapalı koyu ahşap tünelle
        /// birleştirir: zemin (iki zeminden 0.06 yukarıda, aynı düzlemde değil), iki yan duvar, tavan. Duvarlar geçiş kenarından
        /// 0.05 dışarıda durur (geçişi daraltmaz, konak kasası yüzeyiyle çakışmaz); uçları her iki duvarın 0.3 içine gömülür,
        /// arada siyah çizgi ya da dışarıya boşluk kalmaz. Kutuların collider'ı vardır (uçak tünelden dışarı çıkamaz).
        /// </summary>
        private static void BuildDoorTunnel(Transform parent, string name, Entrance e, Material wood)
        {
            RemoveExisting(name);
            var root = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(root, "Create Door Tunnel");
            root.transform.SetParent(parent, false);

            float gap = WingSillGap + EntranceExtraGap;
            float mansionFace = e.WingFace - e.Sign * gap;
            float n0 = mansionFace - e.Sign * 0.3f, n1 = e.WingFace + e.Sign * 0.3f;
            float hw = e.HalfWidth;
            const float wall = 0.8f;

            EntranceBox(root.transform, "Floor", e, wood, mansionFace, e.WingFace, e.Pass - hw - wall, e.Pass + hw + wall, e.Floor - wall, e.Floor + 0.06f);
            EntranceBox(root.transform, "Wall_A", e, wood, n0, n1, e.Pass - hw - 0.05f - wall, e.Pass - hw - 0.05f, e.Floor - wall, e.Top + 0.05f + wall);
            EntranceBox(root.transform, "Wall_B", e, wood, n0, n1, e.Pass + hw + 0.05f, e.Pass + hw + 0.05f + wall, e.Floor - wall, e.Top + 0.05f + wall);
            EntranceBox(root.transform, "Ceiling", e, wood, n0, n1, e.Pass - hw - 0.05f - wall, e.Pass + hw + 0.05f + wall, e.Top + 0.05f, e.Top + 0.05f + wall);
        }

        /// <summary>Uygulanmış dış kaydırma miktarı (işaret objesinin adından); ilk sürümün işareti 0.25 sayılır.</summary>
        private static float ReadEntranceGap(Transform wing, out Transform marker)
        {
            marker = null;
            foreach (Transform child in wing)
            {
                if (child.name == LegacyEntranceMarker)
                {
                    marker = child;
                    return 0.25f;
                }
                if (!child.name.StartsWith(EntranceMarkerPrefix, System.StringComparison.Ordinal)) continue;
                marker = child;
                return float.TryParse(child.name.Substring(EntranceMarkerPrefix.Length), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : 0f;
            }
            return 0f;
        }

        /// <summary>
        /// Tünel için odanın kendi ahşap dokulu materyalini (en geniş alanda kullanılan, dokusu olan "wood/oak/walnut…")
        /// koyulaştırılmış kopya olarak döndürür (Materials/Villa/Airfix_DoorTunnelWood.mat); bulunamazsa düz koyu ahşap.
        /// </summary>
        private static Material PickWoodMaterial(Transform wing, Material fallback)
        {
            Material source = MostUsedMaterial(wing, WoodMaterialWords, true);
            if (source == null) return fallback;

            string path = MaterialFolder + "/Airfix_DoorTunnelWood.mat";
            var tunnel = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (tunnel == null)
            {
                EnsureFolder(MaterialFolder);
                tunnel = new Material(source) { name = "Airfix_DoorTunnelWood" };
                AssetDatabase.CreateAsset(tunnel, path);
            }
            else
            {
                Undo.RecordObject(tunnel, "Tunnel Wood");
                tunnel.shader = source.shader;
                tunnel.CopyPropertiesFromMaterial(source);
            }
            var darken = new Color(0.55f, 0.5f, 0.45f, 1f);
            if (tunnel.HasProperty("_BaseColor")) tunnel.SetColor("_BaseColor", tunnel.GetColor("_BaseColor") * darken);
            if (tunnel.HasProperty("_Color")) tunnel.SetColor("_Color", tunnel.GetColor("_Color") * darken);
            EditorUtility.SetDirty(tunnel);
            AssetDatabase.SaveAssets();
            return tunnel;
        }

        /// <summary>Kapatıcı paneller için odanın en geniş alanda kullanılan duvar materyali (adı wall/tile/plaster…); yoksa verilen.</summary>
        private static Material PickWallMaterial(Transform wing, Material fallback)
        {
            Material m = MostUsedMaterial(wing, WallMaterialWords, false);
            return m != null ? m : fallback;
        }

        private static readonly string[] WallMaterialWords = { "wall", "tile", "plaster", "paint", "duvar", "fayans" };

        private static Material MostUsedMaterial(Transform root, string[] words, bool needTexture)
        {
            var scores = new Dictionary<Material, float>();
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!r.enabled) continue;
                float area = r.bounds.size.sqrMagnitude;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || !ContainsAny(m.name.ToLowerInvariant(), words)) continue;
                    if (needTexture && !HasTexture(m, "_BaseMap") && !HasTexture(m, "_MainTex")) continue;
                    scores.TryGetValue(m, out float s);
                    scores[m] = s + area;
                }
            }
            Material best = null;
            float bestScore = 0f;
            foreach (KeyValuePair<Material, float> kv in scores)
            {
                if (kv.Value <= bestScore) continue;
                best = kv.Key;
                bestScore = kv.Value;
            }
            return best;
        }

        private static bool HasTexture(Material m, string property)
        {
            return m.HasProperty(property) && m.GetTexture(property) != null;
        }

        /// <summary>
        /// Odanın konağa bakmayan 3 yanında, oda ortasından dışarı doğru yatay ışın ızgarası (0.4 m aralık) atar; odanın kendi
        /// hiçbir yüzeyine çarpmadan oda sınırını geçen ışınlar (açık kapı, kapı boşluğu, pencere aralığı → konak dışındaki boşluk)
        /// kümelenir ve her kümenin arkasına, oda sınırının 0.1 dışına, odanın duvar materyaliyle collider'lı kapatıcı panel konur.
        /// </summary>
        private static int SealOpenings(Transform wingsRoot, Transform wing, Entrance e, Material wall)
        {
            string name = wing.name + "_OpeningPanels";
            RemoveExisting(name);
            Physics.SyncTransforms();
            if (!TryGetCoreBounds(wing, out Bounds b)) return 0;

            var root = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(root, "Create Opening Panels");
            root.transform.SetParent(wingsRoot, false);

            const float step = 4f;
            float y0 = e.Floor + 3f, y1 = Mathf.Min(e.Floor + 40f, b.max.y - 2f);
            Vector3 towardMansion = (e.AlongX ? Vector3.right : Vector3.forward) * -e.Sign;
            Vector3[] sides = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            int panels = 0;

            foreach (Vector3 dir in sides)
            {
                if (Vector3.Dot(dir, towardMansion) > 0.5f) continue;   // konağa bakan yüz: bağlantı geçişi
                bool alongX = Mathf.Abs(dir.x) > 0.5f;
                float sgn = alongX ? dir.x : dir.z;
                float face = sgn > 0f ? (alongX ? b.max.x : b.max.z) : (alongX ? b.min.x : b.min.z);
                float centerN = alongX ? b.center.x : b.center.z;
                float distToFace = Mathf.Abs(face - centerN);
                float tMin = alongX ? b.min.z : b.min.x, tMax = alongX ? b.max.z : b.max.x;

                bool open = false;
                float c0 = 0f, c1 = 0f, cy0 = 0f, cy1 = 0f, lastT = 0f;
                for (float t = tMin + step * 0.5f; t < tMax; t += step)
                {
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (float y = y0; y <= y1; y += step)
                    {
                        Vector3 origin = alongX ? new Vector3(centerN, y, t) : new Vector3(t, y, centerN);
                        if (!Escapes(origin, dir, distToFace, wing)) continue;
                        lo = Mathf.Min(lo, y);
                        hi = Mathf.Max(hi, y);
                    }
                    if (lo > hi) continue;   // bu sütunda kaçış yok

                    if (open && t - lastT <= step * 1.5f)
                    {
                        c1 = t;
                        cy0 = Mathf.Min(cy0, lo);
                        cy1 = Mathf.Max(cy1, hi);
                    }
                    else
                    {
                        if (open) panels += OpeningPanel(root.transform, alongX, sgn, face, c0, c1, cy0, cy1, e.Floor, b.max.y, wall, panels);
                        open = true;
                        c0 = t; c1 = t; cy0 = lo; cy1 = hi;
                    }
                    lastT = t;
                }
                if (open) panels += OpeningPanel(root.transform, alongX, sgn, face, c0, c1, cy0, cy1, e.Floor, b.max.y, wall, panels);
            }

            if (panels == 0) Undo.DestroyObjectImmediate(root);
            return panels;
        }

        /// <summary>Işın odanın kendi hiçbir collider'ına çarpmadan sınıra ulaşıyorsa true (ExitSeal, tünel, paneller, birimler sayılmaz).</summary>
        private static bool Escapes(Vector3 origin, Vector3 dir, float distToFace, Transform wing)
        {
            foreach (RaycastHit h in Physics.RaycastAll(origin, dir, distToFace + 0.5f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform.IsChildOf(wing)) return false;
            }
            return true;
        }

        private static int OpeningPanel(Transform parent, bool alongX, float sgn, float face, float t0, float t1, float cy0, float cy1,
            float floor, float ceiling, Material wall, int index)
        {
            if (index >= MaxOpeningPanels) return 0;
            const float margin = 4f;   // ızgara aralığı kadar pay: boşluğun kenarları da örtülsün
            float n0 = face + sgn * 0.1f, n1 = face + sgn * 0.6f;
            float lo = Mathf.Max(floor - 1f, cy0 - margin), hi = Mathf.Min(ceiling + 0.5f, cy1 + margin);
            Vector3 min = alongX ? new Vector3(Mathf.Min(n0, n1), lo, t0 - margin) : new Vector3(t0 - margin, lo, Mathf.Min(n0, n1));
            Vector3 max = alongX ? new Vector3(Mathf.Max(n0, n1), hi, t1 + margin) : new Vector3(t1 + margin, hi, Mathf.Max(n0, n1));
            BoxMinMax(parent, "Panel_" + index, min, max, wall, false, true);
            return 1;
        }

        private static void EntranceBox(Transform parent, string name, Entrance e, Material material, float axisA, float axisB, float t0, float t1, float y0, float y1)
        {
            Vector3 p0 = EntrancePoint(e, Mathf.Min(axisA, axisB), t0, y0);
            Vector3 p1 = EntrancePoint(e, Mathf.Max(axisA, axisB), t1, y1);
            BoxMinMax(parent, name, Vector3.Min(p0, p1), Vector3.Max(p0, p1), material, false, true);
        }

        private static Vector3 EntrancePoint(Entrance e, float axis, float tangent, float y)
        {
            return e.AlongX ? new Vector3(axis, y, tangent) : new Vector3(tangent, y, axis);
        }

        private const string UpperWingPrefix = "Wing_Upper";
        private static readonly string[] CeilingWords = { "ceiling", "roof", "tavan", "cati", "çatı" };

        /// <summary>
        /// "Airfix/Üst Kat Odalarını Kaldır": Wing_Upper* odalarını, ExitSeal kabuklarını ve o odalara ait tank/asker/uçakları siler;
        /// bu odalar için açılan konak kapılarını, gizlenen üst kat duvar panellerini ve gizlenen bahçe objelerini (yalnızca o odaların
        /// çevresindekileri) geri açar. Kalan odaların ve konağın tavan collider'larını etkinleştirir. Işıklara ve Volume'e dokunmaz.
        /// </summary>
        public static void RemoveUpperRooms()
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform mansion = null, wingsRoot = null, unitsRoot = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == MansionRootName) mansion = go.transform;
                else if (go.name == WingsRootName) wingsRoot = go.transform;
                else if (go.name == WingUnitsName) unitsRoot = go.transform;
            }
            if (mansion == null || wingsRoot == null)
            {
                Debug.LogWarning("[Airfix] Açık sahnede " + MansionRootName + " / " + WingsRootName + " yok; kaldırılacak oda bulunamadı.");
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Üst Kat Odalarını Kaldır");
            int undoGroup = Undo.GetCurrentGroup();

            // 1. Silinecekler ve konakta geri açılacak bölgeler (oda sınırı; yatayda 2.5 m, dikeyde yalnızca 0.2 m genişletilmiş —
            //    alt kattaki banyo/kütüphane geçişlerine dokunulmasın)
            var regions = new List<Bounds>();
            var doomed = new List<GameObject>();
            var removedNames = new List<string>();
            foreach (Transform child in wingsRoot)
            {
                if (!child.name.StartsWith(UpperWingPrefix, System.StringComparison.Ordinal)) continue;
                if (TryGetCoreBounds(child, out Bounds b))
                {
                    b.Expand(new Vector3(50f, 4f, 50f));
                    regions.Add(b);
                }
                doomed.Add(child.gameObject);
                removedNames.Add(child.name);
            }
            int removedUnits = 0;
            if (unitsRoot != null)
            {
                foreach (Transform unit in unitsRoot)
                {
                    if (!unit.name.StartsWith(UpperWingPrefix, System.StringComparison.Ordinal)) continue;
                    doomed.Add(unit.gameObject);
                    removedUnits++;
                }
            }
            foreach (GameObject go in doomed) Undo.DestroyObjectImmediate(go);

            // 2. Üst kat panelleri, kapılar ve bahçe objeleri geri
            int restored = RestoreMansionPartsIn(mansion, regions);

            // 3. Kalan odaların durumu + tavan collider'ları
            var groundReport = new System.Text.StringBuilder();
            foreach (Transform child in wingsRoot)
            {
                if (IsWingAux(child.name)) continue;
                Vector3 s = child.localScale;
                bool positive = s.x > 0f && s.y > 0f && s.z > 0f;
                groundReport.Append("\n  ").Append(child.name).Append(": ölçek ").Append(s)
                            .Append(positive ? "" : " (UYARI: negatif ölçek)");
            }
            int ceilings = EnsureCeilingColliders(wingsRoot, mansion);
            Physics.SyncTransforms();

            Undo.CollapseUndoOperations(undoGroup);
            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);
            Debug.Log("[Airfix] Üst kat odaları kaldırıldı: " + (removedNames.Count > 0 ? string.Join(", ", removedNames) : "(zaten yoktu)") +
                      "; " + removedUnits + " birim silindi; konakta geri açılan panel/kapı/bahçe objesi: " + restored +
                      "; etkinleştirilen/eklenen tavan collider'ı: " + ceilings + ". Kalan odalar:" + groundReport + "\n" +
                      (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        /// <summary>
        /// Verilen bölgelerle kesişen konak parçalarını geri açar: geçiş için gizlenen paneller ([AirfixHidden]), Renderer'ları
        /// gizlenmiş kapılar ve odaya yer açmak için pasifleştirilen bahçe/ağaç objeleri.
        /// </summary>
        private static int RestoreMansionPartsIn(Transform mansion, List<Bounds> regions)
        {
            if (regions.Count == 0) return 0;
            int restored = 0;
            foreach (Transform t in mansion.GetComponentsInChildren<Transform>(true))
            {
                if (!TryGetMeshBounds(t, out Bounds b) || !Intersects(regions, b)) continue;
                string n = t.name.ToLowerInvariant();

                bool panel = t.name.EndsWith(HiddenPanelSuffix, System.StringComparison.Ordinal);
                bool clutter = !t.gameObject.activeSelf && ContainsAny(n, OutdoorClutterWords);
                bool door = false;
                if (!panel && !clutter && n.Contains("door") && !ContainsAny(n, DoorExcludeWords))
                {
                    Renderer[] renderers = t.GetComponentsInChildren<Renderer>(true);
                    door = renderers.Length > 0;
                    foreach (Renderer r in renderers)
                    {
                        if (r.enabled) door = false;
                    }
                }
                if (!panel && !clutter && !door) continue;

                Undo.RecordObject(t.gameObject, "Restore Mansion Part");
                if (panel) t.name = t.name.Substring(0, t.name.Length - HiddenPanelSuffix.Length);
                if (clutter)
                {
                    t.gameObject.SetActive(true);
                }
                else
                {
                    foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                    {
                        Undo.RecordObject(r, "Restore Mansion Part");
                        r.enabled = true;
                    }
                    foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
                    {
                        Undo.RecordObject(c, "Restore Mansion Part");
                        c.enabled = true;
                    }
                }
                restored++;
            }
            return restored;
        }

        private static bool Intersects(List<Bounds> regions, Bounds b)
        {
            for (int i = 0; i < regions.Count; i++)
            {
                if (regions[i].Intersects(b)) return true;
            }
            return false;
        }

        /// <summary>
        /// Uçak tavandan dışarı çıkamasın: odalardaki ve konaktaki adı tavan/çatı olan görünür mesh'lerin collider'larını
        /// etkinleştirir, collider'ı olmayanlara MeshCollider ekler; her odanın ExitSeal kabuğunun collider'larını açar,
        /// kabuğu olmayan odaya oda sınırının üstüne görünmez tavan kutusu ekler.
        /// </summary>
        private static int EnsureCeilingColliders(Transform wingsRoot, Transform mansion)
        {
            int count = 0;
            foreach (Transform root in new[] { wingsRoot, mansion })
            {
                foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled || r.name.EndsWith(HiddenPanelSuffix, System.StringComparison.Ordinal)) continue;
                    if (!NameHas(r.transform, CeilingWords)) continue;
                    Collider[] colliders = r.GetComponents<Collider>();
                    if (colliders.Length == 0)
                    {
                        var filter = r.GetComponent<MeshFilter>();
                        if (filter == null || filter.sharedMesh == null) continue;
                        var mc = Undo.AddComponent<MeshCollider>(r.gameObject);
                        mc.sharedMesh = filter.sharedMesh;
                        count++;
                        continue;
                    }
                    foreach (Collider c in colliders)
                    {
                        if (c.enabled) continue;
                        Undo.RecordObject(c, "Enable Ceiling Collider");
                        c.enabled = true;
                        count++;
                    }
                }
            }

            var wings = new List<Transform>();
            foreach (Transform child in wingsRoot)
            {
                if (!IsWingAux(child.name)) wings.Add(child);
            }
            foreach (Transform wing in wings)
            {
                Transform seal = wingsRoot.Find(wing.name + "_ExitSeal");
                if (seal != null)
                {
                    foreach (Collider c in seal.GetComponentsInChildren<Collider>(true))
                    {
                        if (c.enabled && c.gameObject.activeSelf) continue;
                        Undo.RecordObject(c, "Enable Seal Collider");
                        Undo.RecordObject(c.gameObject, "Enable Seal Collider");
                        c.enabled = true;
                        c.gameObject.SetActive(true);
                        count++;
                    }
                    continue;
                }
                if (!TryGetCoreBounds(wing, out Bounds b)) continue;
                var cap = new GameObject(wing.name + "_ExitSeal");
                Undo.RegisterCreatedObjectUndo(cap, "Create Ceiling Seal");
                cap.transform.SetParent(wingsRoot, false);
                SealBox(cap.transform, "Ceiling", new Vector3(b.min.x - SealThickness, b.max.y, b.min.z - SealThickness),
                    new Vector3(b.max.x + SealThickness, b.max.y + SealThickness, b.max.z + SealThickness));
                count++;
            }
            return count;
        }

        private struct DoorCandidate
        {
            public Transform Door;       // null: kapısı olmayan açık oda kenarı
            public Vector3 Center, Outward;
            public float Width, Height, FloorY, Headroom, OuterOffset;
        }

        /// <summary>
        /// "Airfix/Hazır Odaları Kapılara Bağla": zemin katta Test Scene_3 (banyo) + Test Scene_2 (kütüphane), üst katta Test Scene_4 (yatak odası) + X'te aynalanmış Test Scene_2 sahnelerindeki tüm mimari ve
        /// mobilyayı (FPSController, kamera, UI, directional ışık ve global Volume hariç) iç düzeni bozulmadan birer grup olarak
        /// 10× ölçekte kopyalar. Her odanın dış kapısını konağın farklı bir dış kapısıyla eşik eşiğe hizalayacak şekilde döndürüp
        /// yerleştirir, iki kapının Renderer/Collider'larını gizler. Kapının arkasındaki bahçe/ağaç/arazi engel sayılmaz, gizlenir. Her odaya tank, asker, 1 düşman uçak ve gölgesiz tavan
        /// dolgu ışıkları ekler. Konağın (ana salon) ışıklarına ve Airfix_Lighting'e dokunmaz.
        /// </summary>
        public static void AttachReadyRooms()
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform mansion = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == MansionRootName) mansion = go.transform;
            }
            GameObject playerGo = GameObject.Find(PlayerName);
            AircraftController player = playerGo != null ? playerGo.GetComponent<AircraftController>() : null;
            if (mansion == null || player == null)
            {
                Debug.LogWarning("[Airfix] Açık sahnede " + MansionRootName + " / " + PlayerName + " yok; önce 'Airfix/Açık Sahneye Oyunu Kur' çalıştırın.");
                return;
            }
            if (!EditorUtility.DisplayDialog("Airfix — Hazır Odaları Kapılara Bağla",
                    "Zemin kat: Test Scene_3 → Wing_Bathroom, Test Scene_2 → Wing_Library. Odalar bütün halinde kopyalanıp konağın iki farklı kapısına zorunlu olarak bağlanır; odalardan dışarıya çıkış görünmez duvarlarla kapatılır " +
                    "(kaynak sahneler değişmez). Önceki ek kanatlar silinir. Sonuç " + TargetScenePath + " olarak kaydedilir.", "Bağla ve Kaydet", "Vazgeç"))
            {
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Hazır Odaları Kapılara Bağla");
            int undoGroup = Undo.GetCurrentGroup();

            RemoveExisting(WingsRootName);
            RemoveExisting(WingUnitsName);
            int restoredDoors = RestoreOpenedDoors(mansion);   // önceki kanatlar için açılmış kapılar geri kapanır
            restoredDoors += RestoreHiddenPanels(mansion);     // önceki çalıştırmada geçiş için gizlenen duvar/kapı panelleri
            Physics.SyncTransforms();

            // Önce arkası boş doğrulanmış dış kapılar, ardından konak merkezinden en uzak (en dış cephedeki) diğer kapılar
            List<DoorCandidate> mansionDoors = FindExteriorDoors(mansion, out int blockedDoors);
            int verifiedDoors = mansionDoors.Count;
            AddFacadeDoors(mansion, mansionDoors);
            TryGetCoreBounds(mansion, out Bounds mansionCore);
            int syntheticDoors = 0;
            float groundFloorY = float.MaxValue;
            foreach (DoorCandidate d in mansionDoors) groundFloorY = Mathf.Min(groundFloorY, d.FloorY);
            var wingsRoot = new GameObject(WingsRootName);
            Undo.RegisterCreatedObjectUndo(wingsRoot, "Create Wings");
            var unitsRoot = new GameObject(WingUnitsName);
            Undo.RegisterCreatedObjectUndo(unitsRoot, "Create Wing Units");

            Materials m = CreateMaterials();
            Vector3 playerPos = player.transform.position;
            var usedDoors = new HashSet<int>();
            var report = new System.Text.StringBuilder();
            int built = 0, tanks = 0, soldiers = 0, enemies = 0, fills = 0;

            foreach (ReadyRoomSpec spec in ReadyRooms)
            {
                string sourceScene = spec.SourceScenes[0];
                report.Append("\n  ").Append(spec.Name).Append(" [").Append(sourceScene).Append("]: ");
                var cleared = new List<GameObject>();
                Transform wing = CopyWholeScene(spec.Name, sourceScene, spec.Scale, wingsRoot.transform, mansion, out int copiedRoots, out string error, out string note);
                if (wing == null)
                {
                    report.Append("KOPYALANAMADI — ").Append(error);   // yalnızca sahne dosyası yok/boşsa
                    continue;
                }
                if (note != null) report.Append("(uyarı: ").Append(note).Append(") ");

                // Geçici konumda (konaktan uzakta): collider'lar, odanın kendi bahçesi/arazisi, oda sınırı ve kapısı
                wing.position = new Vector3(0f, 0f, WingStagingOffset);
                EnsureColliders(wing);
                Physics.SyncTransforms();
                int hiddenOwn = HideOutdoorClutter(wing);
                Physics.SyncTransforms();
                if (!TryGetCoreBounds(wing, out Bounds core)) core = new Bounds(wing.position, Vector3.one * 40f);

                // Oda kapısı: dışa açılan kapı → açık kenar → odanın en dış kapısı → (son çare) oda sınırının bir yüzü
                List<DoorCandidate> wingDoors = FindExteriorDoors(wing, out _);
                if (wingDoors.Count == 0) AddOpenSides(wing, core, wingDoors);
                if (wingDoors.Count == 0) AddFacadeDoors(wing, wingDoors);
                if (wingDoors.Count == 0) wingDoors.Add(FaceCandidate(core, Vector3.back));
                DoorCandidate wd = wingDoors[0];

                // Bağlantı kapısının kasası/çerçevesi gizlenir (konak eşiğiyle üst üste binip yanıp sönmesin);
                // odanın diğer aralık kapıları kapatılır
                int hiddenFrames = HideDoorFrames(wing, wd);
                int closedDoors = CloseOtherDoors(wing, wd.Door);

                // Konak kapısı: istenen kattaki sıradaki kullanılmamış kapı (her oda farklı kapıya); o katta yoksa herhangi bir boş kapı;
                // hiç kapı kalmadıysa konak cephesinin ortası
                int mi = -1;
                for (int pass = 0; pass < 2 && mi < 0; pass++)
                {
                    for (int i = 0; i < mansionDoors.Count && mi < 0; i++)
                    {
                        if (usedDoors.Contains(i)) continue;
                        bool upper = mansionDoors[i].FloorY >= groundFloorY + UpperFloorRise;
                        if (pass == 0 && upper != spec.UpperFloor) continue;
                        mi = i;
                    }
                    if (pass == 0 && mi < 0) report.Append(spec.UpperFloor ? "(üst katta boş kapı yok: başka kata bağlandı) " : "(zemin katta boş kapı yok: başka kata bağlandı) ");
                }
                DoorCandidate md;
                if (mi >= 0)
                {
                    usedDoors.Add(mi);
                    md = mansionDoors[mi];
                }
                else
                {
                    md = FaceCandidate(mansionCore, (syntheticDoors++ & 1) == 0 ? Vector3.right : Vector3.left);
                    report.Append("(konakta boş kapı kalmadı: cephe ortasına bağlandı) ");
                }

                PlaceWing(wing, core, md, wd, cleared);
                OpenDoor(md.Door);
                OpenDoor(wd.Door);
                Physics.SyncTransforms();

                // Geçişin önünü kapatan konak duvar/kapı panelleri (özellikle üst kat) gizlenir: konaktan odaya doğrudan uçulabilsin
                float holeWidth = Mathf.Min(md.Width, wd.Width), holeHeight = Mathf.Max(15f, Mathf.Min(md.Height, wd.Height));
                int clearedPanels = ClearMansionPassage(mansion, md, holeWidth, holeHeight, out int bigBlockers);
                Physics.SyncTransforms();

                // Oda birimleri ve gölgesiz tavan dolgu ışıkları (yalnızca bu odanın yüzeylerinde)
                TryGetCoreBounds(wing, out core);
                Survey ws = Survey.Run(core).Within(wing);
                int t = BuildTanks(m, ws, player, playerPos, WingTanks, unitsRoot.transform, spec.Name + "_Tank_");
                int s = BuildSoldiers(m, ws, player, playerPos, WingSoldiers, unitsRoot.transform, spec.Name + "_Soldier_");
                int e = BuildWingEnemy(m, ws, unitsRoot.transform, spec.Name + "_Enemy", player);
                var fillRoot = new GameObject("FillLights");
                fillRoot.transform.SetParent(wing, false);
                int f = BuildFillLights(fillRoot.transform, ws, out _);
                tanks += t;
                soldiers += s;
                enemies += e;
                fills += f;
                built++;

                // Odadan konak dışındaki boşluğa çıkış yok: bağlantı geçişi hariç her yönü kapatan görünmez kabuk
                SealWing(wing, wingsRoot.transform, spec.Name + "_ExitSeal", md, holeWidth, holeHeight);
                report.Append("kat: ").Append(md.FloorY >= groundFloorY + UpperFloorRise ? "üst" : "zemin")
                      .Append(", ölçek ").Append(spec.Scale).Append(", gizlenen kasa: ").Append(hiddenFrames)
                      .Append(", kapatılan iç kapı: ").Append(closedDoors)
                      .Append(", geçişi açmak için gizlenen konak paneli: ").Append(clearedPanels)
                      .Append(bigBlockers > 0 ? " (UYARI: " + bigBlockers + " büyük duvar parçası geçişi kapatıyor, gizlenmedi)" : "").Append("; ");

                report.Append(copiedRoots).Append(" kök obje; konak ").Append(md.Door != null ? "kapısı '" + md.Door.name + "'" : "cephesi").Append(" ↔ ")
                      .Append(wd.Door != null ? "oda kapısı '" + wd.Door.name + "'" : "odanın açık kenarı")
                      .Append(", geçiş ").Append((Mathf.Min(md.Width, wd.Width) / ToyScale).ToString("0.00")).Append(" m; ")
                      .Append(t).Append(" tank, ").Append(s).Append(" asker, ").Append(e).Append(" düşman uçak, ").Append(f).Append(" dolgu ışığı; ")
                      .Append("odanın kendi dış bahçesinden gizlenen: ").Append(hiddenOwn).Append(", konak bahçesinden gizlenen: ").Append(cleared.Count);
                for (int i = 0; i < cleared.Count && i < 8; i++) report.Append(i == 0 ? " (" : ", ").Append(cleared[i].name);
                if (cleared.Count > 0) report.Append(cleared.Count > 8 ? ", …)" : ")");
            }

            // Sinematik ışık dengesi + URP Global Volume (konak ışıkları, Airfix_Lighting dolguları, ortam ışığı)
            string lighting = RebuildLighting(scene, mansion);

            Undo.CollapseUndoOperations(undoGroup);
            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);
            Debug.Log("[Airfix] " + lighting);
            Debug.Log("[Airfix] Hazır odalar: " + built + "/" + ReadyRooms.Length + " bağlandı (konakta arkası boş dış kapı: " + verifiedDoors +
                      ", en dış cepheden eklenen kapı: " + (mansionDoors.Count - verifiedDoors) + ", geri kapatılan eski kapı: " + restoredDoors + "). Toplam " +
                      tanks + " tank, " + soldiers + " asker, " + enemies + " düşman uçak, " + fills + " dolgu ışığı." + report + "\n" +
                      (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        /// <summary>
        /// Kaynak sahneyi ek olarak açar, tüm aktif kök objelerini (oyuncu/kamera/UI/güneş/global Volume hariç) dünya
        /// konumlarıyla birebir kopyalayıp tek grupta toplar, grubu 10× ölçekler ve sahneyi kapatır.
        /// </summary>
        private static Transform CopyWholeScene(string wingName, string sourceScene, Vector3 scale, Transform parent, Transform mansion, out int copied, out string error, out string note)
        {
            copied = 0;
            note = null;
            error = null;
            string path = FindScenePath(sourceScene);
            Scene active = SceneManager.GetActiveScene();
            if (path == null)
            {
                error = "kaynak sahne bulunamadı — bağlanmadı";
                return null;
            }
            if (path == active.path)
            {
                error = "kaynak sahne şu an açık olan sahnenin kendisi — bağlanmadı";
                return null;
            }

            Scene existing = SceneManager.GetSceneByPath(path);
            bool wasLoaded = existing.IsValid() && existing.isLoaded;
            Scene src = wasLoaded ? existing : EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var roots = new List<GameObject>();
                foreach (GameObject root in src.GetRootGameObjects())
                {
                    if (root.activeSelf && !IsExcludedRoot(root)) roots.Add(root);
                }
                if (roots.Count == 0)
                {
                    error = "kaynak sahnede kopyalanacak obje yok — bağlanmadı";
                    return null;
                }
                if (IsSameAsMansion(roots, mansion))
                {
                    note = "bu sahnenin kök objeleri konakla aynı; konağın ikinci bir kopyası olarak eklendi";
                }

                var wingGo = new GameObject(wingName);
                Undo.RegisterCreatedObjectUndo(wingGo, "Copy Ready Room");
                foreach (GameObject root in roots)
                {
                    GameObject copy = Object.Instantiate(root);
                    copy.name = root.name;
                    SceneManager.MoveGameObjectToScene(copy, active);
                    copy.transform.SetPositionAndRotation(root.transform.position, root.transform.rotation);
                    copy.transform.localScale = root.transform.localScale;
                    copy.transform.SetParent(wingGo.transform, true);
                    copied++;
                }

                wingGo.transform.SetParent(parent, true);
                wingGo.transform.localScale = scale;
                CleanWingCopy(wingGo.transform);
                return wingGo.transform;
            }
            finally
            {
                if (!wasLoaded) EditorSceneManager.CloseScene(src, true);
                SceneManager.SetActiveScene(active);
            }
        }

        /// <summary>
        /// Kopyalanan sahnenin kendi dış bahçe/ağaç/arazi objelerini gizler (yoksa konağın içine taşarlar). Yalnızca üstü açık
        /// (tavanı olmayan) olanlar gizlenir; odanın içindeki saksı/çiçek gibi eşyalar kalır.
        /// </summary>
        private static int HideOutdoorClutter(Transform wing)
        {
            var hidden = new HashSet<GameObject>();
            foreach (Terrain terrain in wing.GetComponentsInChildren<Terrain>(false))
            {
                Undo.RecordObject(terrain.gameObject, "Hide Room Terrain");
                terrain.gameObject.SetActive(false);
                hidden.Add(terrain.gameObject);
            }
            foreach (Collider c in wing.GetComponentsInChildren<Collider>(false))
            {
                if (!c.gameObject.activeInHierarchy || !IsOutdoorClutter(c, out GameObject clutter, out _) || clutter == null) continue;
                if (hidden.Contains(clutter) || !clutter.transform.IsChildOf(wing)) continue;
                Bounds b = c.bounds;
                if (RaycastSolid(new Vector3(b.center.x, b.max.y + 0.1f, b.center.z), Vector3.up, 400f, out _)) continue;   // çatı altında: iç eşya
                Undo.RecordObject(clutter, "Hide Room Garden");
                clutter.SetActive(false);
                hidden.Add(clutter);
            }
            return hidden.Count;
        }

        private static bool IsExcludedRoot(GameObject root)
        {
            if (ContainsAny(root.name.ToLowerInvariant(), ExcludedRootWords)) return true;
            if (root.GetComponent<Camera>() != null || root.GetComponent<Canvas>() != null || root.GetComponent<EventSystem>() != null) return true;
            Light light = root.GetComponent<Light>();
            if (light != null && light.type == LightType.Directional) return true;   // ana ışık (güneş)
            foreach (Component c in root.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "Volume") return true;          // sahne geneli post-process/renk
            }
            return false;
        }

        /// <summary>Kaynağın kök adlarının çoğu konağın doğrudan çocuklarında da varsa, konak zaten bu sahneden kurulmuştur.</summary>
        private static bool IsSameAsMansion(List<GameObject> roots, Transform mansion)
        {
            var names = new HashSet<string>();
            foreach (Transform child in mansion) names.Add(child.name);
            int matched = 0;
            foreach (GameObject root in roots)
            {
                if (names.Contains(root.name)) matched++;
            }
            return matched >= Mathf.Max(1, Mathf.CeilToInt(roots.Count * 0.6f));
        }

        /// <summary>
        /// Kopyadaki iç içe oyuncu/kamera objelerini siler, güneşleri kapatır, kaynak sahnenin lightmap indekslerini temizler
        /// (bu sahnede yanlış lightmap'e işaret ederler) ve lamba/probe'ları 10× ölçeğe uyarlar.
        /// </summary>
        private static void CleanWingCopy(Transform wing)
        {
            var doomed = new List<GameObject>();
            foreach (Transform t in wing.GetComponentsInChildren<Transform>(true))
            {
                if (t == wing) continue;
                string n = t.name.ToLowerInvariant();
                if (n.Contains("fpscontroller") || n.Contains("firstpersoncontroller") || t.GetComponent<Camera>() != null || t.GetComponent<AudioListener>() != null)
                {
                    doomed.Add(t.gameObject);
                }
            }
            foreach (GameObject go in doomed)
            {
                if (go != null) Object.DestroyImmediate(go);
            }

            foreach (Light light in wing.GetComponentsInChildren<Light>(true))
            {
                if (light.type == LightType.Directional) light.enabled = false;
                light.shadows = LightShadows.None;   // mobil performans: kopyalanan odalarda gölge hesaplayan ışık yok
            }
            foreach (Renderer r in wing.GetComponentsInChildren<Renderer>(true))
            {
                r.lightmapIndex = -1;
            }
            ScaleLightsAndProbes(wing);
        }

        /// <summary>Gökyüzü küresi/arazi gibi 30 m'yi aşan parçalar hariç görünür mesh sınırı (odanın kendisi).</summary>
        private static bool TryGetCoreBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                Vector3 size = r.bounds.size;
                if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) > MaxCoreExtent) continue;
                if (!any)
                {
                    bounds = r.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return any;
        }

        /// <summary>Kapısı olmayan oda: ortadaki zeminden 4 yöne bakılır, duvarı olmayan (açık) kenar geçiş olarak kullanılır.</summary>
        private static void AddOpenSides(Transform wing, Bounds core, List<DoorCandidate> list)
        {
            Survey s = Survey.Run(core).Within(wing);
            if (s.Floors.Count == 0) return;
            FloorSample mid = s.Floors[0];
            float best = float.MaxValue;
            foreach (FloorSample f in s.Floors)
            {
                float d = FlatDistance(f.Point, core.center);
                if (d >= best) continue;
                best = d;
                mid = f;
            }

            Vector3 origin = mid.Point + Vector3.up * 10f;
            for (int i = 0; i < 4; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward;
                if (RaycastSolid(origin, dir, 400f, out _)) continue;
                float reach = dir.x > 0.5f ? core.max.x - origin.x : dir.x < -0.5f ? origin.x - core.min.x
                            : dir.z > 0.5f ? core.max.z - origin.z : origin.z - core.min.z;
                list.Add(new DoorCandidate
                {
                    Door = null,
                    Center = origin + dir * reach,
                    Outward = dir,
                    Width = 40f,
                    Height = mid.Headroom,
                    FloorY = mid.Point.y,
                    Headroom = mid.Headroom,
                    OuterOffset = 0f
                });
            }
        }

        /// <summary>
        /// Bağlantı kapısının çevresindeki (kapı genişliği mesafesinde) kasa/çerçeve/söve objelerini gizler: konağın kapı kasasıyla
        /// aynı yere düşüp z-fighting yapmasınlar. Duvar boyu uzun pervazlar (kapının 2.5 katından geniş) ve pencere/tablo çerçeveleri kalır.
        /// </summary>
        private static int HideDoorFrames(Transform wing, DoorCandidate wd)
        {
            int hidden = 0;
            float reach = Mathf.Max(wd.Width, MinPassageWidth);
            var accepted = new HashSet<Transform>();
            foreach (Transform t in wing.GetComponentsInChildren<Transform>(false))
            {
                if (HasAcceptedAncestor(t, accepted)) continue;
                string n = t.name.ToLowerInvariant();
                if (!ContainsAny(n, FrameWords) || ContainsAny(n, FrameExcludeWords) || !TryGetMeshBounds(t, out Bounds b)) continue;
                if (FlatDistance(b.center, wd.Center) > reach) continue;
                if (b.max.y < wd.FloorY - 1f || b.min.y > wd.FloorY + wd.Height + 10f) continue;
                if (Mathf.Max(b.size.x, b.size.z) > wd.Width * 2.5f) continue;
                accepted.Add(t);
                OpenDoor(t);   // Renderer + Collider gizle
                hidden++;
            }
            return hidden;
        }

        /// <summary>
        /// Odadaki bağlantı kapısı dışındaki tüm kapı kanatlarını kapalı rotasyona getirir: Y açısı 90°'nin katı değilse
        /// (aralık duruyorsa) 0°'ye çekilir. Collider'ları açık kalır.
        /// </summary>
        private static int CloseOtherDoors(Transform wing, Transform connecting)
        {
            int closed = 0;
            var accepted = new HashSet<Transform>();
            foreach (Transform t in wing.GetComponentsInChildren<Transform>(false))
            {
                if (HasAcceptedAncestor(t, accepted)) continue;
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("door") || ContainsAny(n, DoorExcludeWords) || ContainsAny(n, FrameWords) || !TryGetMeshBounds(t, out Bounds b)) continue;
                if (b.size.y < 12f || b.size.y > 45f) continue;
                accepted.Add(t);
                if (connecting != null && (t == connecting || t.IsChildOf(connecting) || connecting.IsChildOf(t))) continue;

                Vector3 euler = t.localEulerAngles;
                float y = Mathf.DeltaAngle(0f, euler.y);
                if (Mathf.Abs(y - Mathf.Round(y / 90f) * 90f) < 2f) continue;   // 90°'nin katında: kapalı (ya da bilerek tam açık) — dokunma
                Undo.RecordObject(t, "Close Room Door");
                t.localRotation = Quaternion.Euler(euler.x, 0f, euler.z);
                closed++;
            }
            return closed;
        }

        /// <summary>
        /// Odanın görünür sınırını saran görünmez BoxCollider kabuğu (zemin, tavan, 4 yan). Konağa bakan yüzde yalnızca bağlantı
        /// geçişi kadar boşluk bırakılır; böylece pencere, açık kenar ya da kapı aralığından konak dışındaki boşluğa çıkılamaz.
        /// Kabuk konağa bakan yüzde odanın kendi duvarının içine, diğer yüzlerde dışına konur (konak odalarına taşmaz).
        /// </summary>
        private static void SealWing(Transform wing, Transform parent, string name, DoorCandidate md, float holeWidth, float holeHeight)
        {
            if (!TryGetCoreBounds(wing, out Bounds b)) return;
            var seal = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(seal, "Create Exit Seal");
            seal.transform.SetParent(parent, false);

            const float t = SealThickness;
            Vector3 toMansion = -md.Outward;   // odadan konağa
            Vector3 lo = b.min, hi = b.max;

            SealBox(seal.transform, "Floor", new Vector3(lo.x - t, lo.y - t, lo.z - t), new Vector3(hi.x + t, lo.y, hi.z + t));
            SealBox(seal.transform, "Ceiling", new Vector3(lo.x - t, hi.y, lo.z - t), new Vector3(hi.x + t, hi.y + t, hi.z + t));

            Vector3[] sides = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            foreach (Vector3 dir in sides)
            {
                bool alongX = Mathf.Abs(dir.x) > 0.5f;
                float face = alongX ? (dir.x > 0f ? hi.x : lo.x) : (dir.z > 0f ? hi.z : lo.z);
                bool near = Vector3.Dot(dir, toMansion) > 0.5f;
                float a = near ? face - (alongX ? dir.x : dir.z) * t : face;            // yakın yüz: odanın içine doğru
                float c = near ? face : face + (alongX ? dir.x : dir.z) * t;            // diğerleri: dışına doğru
                float n0 = Mathf.Min(a, c), n1 = Mathf.Max(a, c);
                float t0 = alongX ? lo.z - t : lo.x - t, t1 = alongX ? hi.z + t : hi.x + t;   // yüz boyunca

                if (!near)
                {
                    SealSlab(seal.transform, "Side_" + dir, alongX, n0, n1, t0, t1, lo.y, hi.y);
                    continue;
                }

                // Konağa bakan yüz: geçiş boşluğu (kapı genişliği × yüksekliği, eşikten başlar) hariç
                float pass = alongX ? md.Center.z : md.Center.x;
                float hw = holeWidth * 0.5f, floor = md.FloorY, top = Mathf.Min(md.FloorY + holeHeight, hi.y);
                SealSlab(seal.transform, "Near_A", alongX, n0, n1, t0, pass - hw, lo.y, hi.y);
                SealSlab(seal.transform, "Near_B", alongX, n0, n1, pass + hw, t1, lo.y, hi.y);
                SealSlab(seal.transform, "Near_Top", alongX, n0, n1, pass - hw, pass + hw, top, hi.y);
                SealSlab(seal.transform, "Near_Below", alongX, n0, n1, pass - hw, pass + hw, lo.y, floor);
            }
        }

        /// <summary>alongX: yüz normali X ekseninde (n = x, t = z); değilse n = z, t = x.</summary>
        private static void SealSlab(Transform parent, string name, bool alongX, float n0, float n1, float t0, float t1, float y0, float y1)
        {
            if (t1 - t0 <= 0.01f || y1 - y0 <= 0.01f) return;
            Vector3 min = alongX ? new Vector3(n0, y0, t0) : new Vector3(t0, y0, n0);
            Vector3 max = alongX ? new Vector3(n1, y1, t1) : new Vector3(t1, y1, n1);
            SealBox(parent, name, min, max);
        }

        private static void SealBox(Transform parent, string name, Vector3 min, Vector3 max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = (min + max) * 0.5f;
            var box = go.AddComponent<BoxCollider>();
            box.size = max - min;
            go.isStatic = true;
        }

        /// <summary>
        /// Zorunlu yerleşim (çakışma kontrolü yok): oda, kapısı konak kapısına bakacak şekilde 90°'nin katlarıyla döndürülür; iki
        /// kapının eşik orta noktaları ve dış duvar yüzleri çakıştırılır. Odanın hacmine düşen konak bahçe/ağaç objeleri gizlenir.
        /// </summary>
        private static void PlaceWing(Transform wing, Bounds core, DoorCandidate md, DoorCandidate wd, List<GameObject> cleared)
        {
            Vector3 stagedPos = wing.position;
            Quaternion stagedRot = wing.rotation;
            Vector3 target = new Vector3(md.Center.x, md.FloorY, md.Center.z) + md.Outward * (md.OuterOffset + WingSillGap);
            Vector3 sill = new Vector3(wd.Center.x, wd.FloorY, wd.Center.z) + wd.Outward * wd.OuterOffset;
            float yaw = Mathf.Round(Vector3.SignedAngle(wd.Outward, -md.Outward, Vector3.up) / 90f) * 90f;
            Quaternion r = Quaternion.Euler(0f, yaw, 0f);
            Vector3 newPos = target - r * (sill - stagedPos);

            wing.gameObject.SetActive(false);
            Physics.SyncTransforms();
            Bounds placed = TransformBounds(core, stagedPos, r, newPos);
            foreach (Collider c in Physics.OverlapBox(placed.center, placed.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            {
                if (!IsOutdoorClutter(c, out GameObject clutter, out bool ignoreOnly) || ignoreOnly || cleared.Contains(clutter)) continue;
                Undo.RecordObject(clutter, "Clear Garden Clutter");
                clutter.SetActive(false);
                cleared.Add(clutter);
            }

            wing.SetPositionAndRotation(newPos, r * stagedRot);
            wing.gameObject.SetActive(true);
        }

        /// <summary>
        /// Arkası boş olduğu doğrulanamayan kapıları da ekler: kökün merkezinden en uzak (en dış cephedeki) kapı boyutlu "door"
        /// objeleri, dış yönü merkezden uzağa bakacak şekilde, uzaklık sırasıyla listeye eklenir.
        /// </summary>
        private static void AddFacadeDoors(Transform root, List<DoorCandidate> list)
        {
            if (!TryGetCoreBounds(root, out Bounds core)) return;
            var known = new HashSet<Transform>();
            foreach (DoorCandidate d in list)
            {
                if (d.Door != null) known.Add(d.Door);
            }

            var extra = new List<DoorCandidate>();
            var distance = new List<float>();
            var accepted = new HashSet<Transform>();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(false))
            {
                if (HasAcceptedAncestor(t, accepted)) continue;
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("door") || ContainsAny(n, DoorExcludeWords) || !TryGetMeshBounds(t, out Bounds b)) continue;
                float thin = Mathf.Min(b.size.x, b.size.z), wide = Mathf.Max(b.size.x, b.size.z);
                if (b.size.y < 12f || b.size.y > 45f || wide < 6f || wide > 35f || thin > 8f) continue;
                accepted.Add(t);
                if (known.Contains(t)) continue;

                Vector3 normal = b.size.x < b.size.z ? Vector3.right : Vector3.forward;
                Vector3 tangent = normal == Vector3.right ? Vector3.forward : Vector3.right;
                Vector3 outward = Vector3.Dot(b.center - core.center, normal) >= 0f ? normal : -normal;
                Vector3 inside = new Vector3(b.center.x, b.min.y + 10f, b.center.z) - outward * (thin * 0.5f + 10f);
                float floorY = RaycastSolid(inside, Vector3.down, 16f, out RaycastHit floor) ? floor.point.y : b.min.y;
                float headroom = RaycastSolid(inside, Vector3.up, 400f, out RaycastHit ceiling) ? ceiling.point.y - floorY : b.size.y + 10f;

                extra.Add(new DoorCandidate
                {
                    Door = t,
                    Center = b.center,
                    Outward = outward,
                    Width = wide,
                    Height = b.max.y - floorY,
                    FloorY = floorY,
                    Headroom = headroom,
                    OuterOffset = MeasureOuterOffset(b, outward, tangent, wide, thin)
                });
                distance.Add(FlatDistance(b.center, core.center));
            }

            var order = new List<int>(extra.Count);
            for (int i = 0; i < extra.Count; i++) order.Add(i);
            order.Sort((a, c) => distance[c].CompareTo(distance[a]));
            foreach (int i in order) list.Add(extra[i]);
        }

        /// <summary>Kapı bulunamazsa son çare: sınır kutusunun outward yüzünün ortası (zemin hizasında, geniş geçiş).</summary>
        private static DoorCandidate FaceCandidate(Bounds b, Vector3 outward)
        {
            Vector3 face = b.center + Vector3.Scale(b.extents, outward);
            return new DoorCandidate
            {
                Door = null,
                Center = new Vector3(face.x, b.min.y + 10f, face.z),
                Outward = outward,
                Width = 40f,
                Height = b.size.y,
                FloorY = b.min.y,
                Headroom = b.size.y,
                OuterOffset = 0f
            };
        }

        private static readonly string[] OutdoorClutterWords =
        {
            "tree", "bush", "shrub", "hedge", "grass", "garden", "terrain", "lawn", "fence", "foliage", "flower", "rock",
            "landscape", "leaves", "pine", "palm", "vegetation", "ivy", "weed"
        };

        /// <summary>
        /// Dış mekân dolgusu mu (bahçe, arazi, ağaç, çit…)? clutter: gizlenecek obje (adı eşleşen en yakın ata, en fazla 4 seviye).
        /// ignoreOnly: Terrain ya da 30 m'den büyük zemin düzlemi — gizlenmez, yalnızca engel ve zemin/tavan sayılmaz.
        /// </summary>
        private static bool IsOutdoorClutter(Collider c, out GameObject clutter, out bool ignoreOnly)
        {
            clutter = null;
            ignoreOnly = false;
            if (c is TerrainCollider)
            {
                ignoreOnly = true;
                return true;
            }

            Transform t = c.transform;
            for (int depth = 0; t != null && depth < 4; depth++, t = t.parent)
            {
                if (t.name == MansionRootName || t.name == WingsRootName) break;
                if (!ContainsAny(t.name.ToLowerInvariant(), OutdoorClutterWords)) continue;
                clutter = t.gameObject;
                break;
            }
            if (clutter == null) return false;

            Vector3 size = c.bounds.size;
            ignoreOnly = Mathf.Max(size.x, size.z) > MaxCoreExtent;
            return true;
        }

        /// <summary>Bahçe/arazi/ağaç collider'larını yok sayan ışın: kapı yanlarını ve iç/dış ayrımını yalnızca yapıya göre ölçer.</summary>
        private static bool RaycastSolid(Vector3 origin, Vector3 dir, float distance, out RaycastHit hit)
        {
            hit = default;
            bool any = false;
            foreach (RaycastHit h in Physics.RaycastAll(origin, dir, distance, ~0, QueryTriggerInteraction.Ignore))
            {
                if ((any && h.distance >= hit.distance) || IsOutdoorClutter(h.collider, out _, out _)) continue;
                hit = h;
                any = true;
            }
            return any;
        }

        private static Bounds TransformBounds(Bounds b, Vector3 pivot, Quaternion r, Vector3 newPivot)
        {
            var result = new Bounds(newPivot + r * (b.center - pivot), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                result.Encapsulate(newPivot + r * (corner - pivot));
            }
            return result;
        }

        /// <summary>Odanın en geniş uçuş boşluğuna, o odayla sınırlı devriye kutusuyla 1 düşman uçak.</summary>
        private static int BuildWingEnemy(Materials m, Survey ws, Transform parent, string name, AircraftController player)
        {
            var ranked = new List<FloorSample>(ws.Floors);
            ranked.Sort((a, b) => b.AirOpen.CompareTo(a.AirOpen));
            foreach (FloorSample s in ranked)
            {
                if (s.Headroom < 20f) continue;
                Vector3 pos = s.Point + Vector3.up * Mathf.Min(s.Headroom * 0.55f, 18f);
                if (Physics.CheckSphere(pos, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;

                float horizontal = Mathf.Clamp(s.AirOpen * 0.8f, 8f, 40f);
                Vector3 center = s.Point + Vector3.up * (s.Headroom * 0.5f);
                Vector3 extents = new Vector3(horizontal, Mathf.Max(2f, s.Headroom * 0.5f - 6f), horizontal);
                CreateEnemyPlane(m, parent, name, pos, s.AirYaw, center, extents, player);
                return 1;
            }
            return 0;
        }

        /// <summary>Daha önce açılmış (Renderer'ları gizlenmiş) konak kapılarını geri kapatır.</summary>
        private const string HiddenPanelSuffix = " [AirfixHidden]";
        private const float MaxPanelExtent = 45f;   // 4.5 m'den büyük parçalar (tüm cephe duvarı) gizlenmez: konakta büyük delik açılmasın

        /// <summary>
        /// Konak içinden geçişe doğru 3×3 ışın atar; kapı düzleminin 0.6 m içinden odaya kadar olan aralıkta ışını kesen konak
        /// parçalarını (duvar paneli, kapı paneli, kapalı kapı kanadı vb.) Renderer + Collider'larıyla gizler ve adına işaret ekler.
        /// Zemin/tavan (yatay yüzeyler) ve 4.5 m'den büyük duvar parçaları gizlenmez; bunlar bigBlockers olarak sayılır.
        /// </summary>
        private static int ClearMansionPassage(Transform mansion, DoorCandidate md, float holeWidth, float holeHeight, out int bigBlockers)
        {
            bigBlockers = 0;
            Vector3 tangent = Mathf.Abs(md.Outward.x) > 0.5f ? Vector3.forward : Vector3.right;
            Vector3 sill = new Vector3(md.Center.x, md.FloorY, md.Center.z);
            const float back = 20f;                       // ışınlar kapının 2 m içinden başlar
            float minDistance = back - 6f;                // kapı düzleminin 0.6 m içinden itibaren
            float length = back + md.OuterOffset + 8f;    // odanın eşiğinin biraz ötesine kadar
            var hidden = new HashSet<Transform>();
            var big = new HashSet<Transform>();

            for (int i = -1; i <= 1; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    Vector3 origin = sill - md.Outward * back + tangent * (i * holeWidth * 0.35f) + Vector3.up * (3f + j * (holeHeight - 6f) * 0.5f);
                    foreach (RaycastHit hit in Physics.RaycastAll(origin, md.Outward, length, ~0, QueryTriggerInteraction.Ignore))
                    {
                        Transform t = hit.collider.transform;
                        if (hit.distance < minDistance || !t.IsChildOf(mansion) || Mathf.Abs(hit.normal.y) > 0.5f) continue;
                        if (hidden.Contains(t) || big.Contains(t)) continue;
                        Bounds b = TryGetMeshBounds(t, out Bounds mb) ? mb : hit.collider.bounds;
                        if (Mathf.Max(b.size.x, b.size.z) > MaxPanelExtent || b.size.y > MaxPanelExtent)
                        {
                            big.Add(t);
                            continue;
                        }
                        OpenDoor(t);
                        Undo.RecordObject(t.gameObject, "Mark Hidden Panel");
                        if (!t.name.EndsWith(HiddenPanelSuffix, System.StringComparison.Ordinal)) t.name += HiddenPanelSuffix;
                        hidden.Add(t);
                    }
                }
            }
            bigBlockers = big.Count;
            return hidden.Count;
        }

        /// <summary>Önceki çalıştırmada geçiş için gizlenen konak panellerini (adında işaret olanlar) geri açar.</summary>
        private static int RestoreHiddenPanels(Transform mansion)
        {
            int restored = 0;
            foreach (Transform t in mansion.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.EndsWith(HiddenPanelSuffix, System.StringComparison.Ordinal)) continue;
                Undo.RecordObject(t.gameObject, "Restore Hidden Panel");
                t.name = t.name.Substring(0, t.name.Length - HiddenPanelSuffix.Length);
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                {
                    Undo.RecordObject(r, "Restore Hidden Panel");
                    r.enabled = true;
                }
                foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
                {
                    Undo.RecordObject(c, "Restore Hidden Panel");
                    c.enabled = true;
                }
                restored++;
            }
            return restored;
        }

        private static int RestoreOpenedDoors(Transform mansion)
        {
            int restored = 0;
            var accepted = new HashSet<Transform>();
            foreach (Transform t in mansion.GetComponentsInChildren<Transform>(false))
            {
                if (HasAcceptedAncestor(t, accepted)) continue;
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("door") || ContainsAny(n, DoorExcludeWords) || !TryGetMeshBounds(t, out Bounds b)) continue;
                float thin = Mathf.Min(b.size.x, b.size.z), wide = Mathf.Max(b.size.x, b.size.z);
                if (b.size.y < 15f || b.size.y > 40f || wide < MinPassageWidth || wide > 30f || thin > 6f) continue;
                accepted.Add(t);

                Renderer[] renderers = t.GetComponentsInChildren<Renderer>(true);
                bool allHidden = renderers.Length > 0;
                foreach (Renderer r in renderers)
                {
                    if (r.enabled) allHidden = false;
                }
                if (!allHidden) continue;

                foreach (Renderer r in renderers)
                {
                    Undo.RecordObject(r, "Close Door");
                    r.enabled = true;
                }
                foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
                {
                    Undo.RecordObject(c, "Close Door");
                    c.enabled = true;
                }
                restored++;
            }
            return restored;
        }

        // ---------------------------------------------------------------- Kapı bulma / açma

        /// <summary>
        /// Adında "door" geçen, kapı boyutlu (1.5–4 m yüksek, ≥ 0.8 m geniş, ince) objeler. Bir yanı iç mekân (zemin + tavan),
        /// öbür yanı dış/boş (tavan ya da zemin yok) olanlar adaydır; kapının hemen arkasında duvar varsa (sahte kapı) atlanır.
        /// </summary>
        private static List<DoorCandidate> FindExteriorDoors(Transform mansion, out int blocked)
        {
            blocked = 0;
            var list = new List<DoorCandidate>();
            var accepted = new HashSet<Transform>();
            foreach (Transform t in mansion.GetComponentsInChildren<Transform>(false))
            {
                if (HasAcceptedAncestor(t, accepted)) continue;
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("door") || ContainsAny(n, DoorExcludeWords)) continue;
                if (!TryGetMeshBounds(t, out Bounds b)) continue;

                float thin = Mathf.Min(b.size.x, b.size.z), wide = Mathf.Max(b.size.x, b.size.z);
                if (b.size.y < 15f || b.size.y > 40f || wide < MinPassageWidth || wide > 30f || thin > 6f) continue;
                accepted.Add(t);

                Vector3 normal = b.size.x < b.size.z ? Vector3.right : Vector3.forward;
                Vector3 tangent = normal == Vector3.right ? Vector3.forward : Vector3.right;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 outward = normal * sign;
                    if (!ProbeInterior(b, -outward, thin, out float floorY, out float headroom)) continue;
                    if (ProbeInterior(b, outward, thin, out _, out _)) continue;   // iki yanı da iç mekân: iç kapı, dokunma
                    if (IsBlockedBehind(t, b, outward, thin, floorY))
                    {
                        blocked++;
                        break;
                    }
                    list.Add(new DoorCandidate
                    {
                        Door = t,
                        Center = b.center,
                        Outward = outward,
                        Width = wide,
                        Height = b.max.y - floorY,
                        FloorY = floorY,
                        Headroom = headroom,
                        OuterOffset = MeasureOuterOffset(b, outward, tangent, wide, thin)
                    });
                    break;
                }
            }
            list.Sort((a, c) => a.FloorY != c.FloorY ? a.FloorY.CompareTo(c.FloorY)
                : a.Center.x != c.Center.x ? a.Center.x.CompareTo(c.Center.x) : a.Center.z.CompareTo(c.Center.z));
            return list;
        }

        /// <summary>Kapının dir yönündeki 1 m ötesinde zemin (1.6 m içinde) ve tavan var mı?</summary>
        private static bool ProbeInterior(Bounds door, Vector3 dir, float thin, out float floorY, out float headroom)
        {
            floorY = door.min.y;
            headroom = 0f;
            Vector3 p = new Vector3(door.center.x, door.min.y + 10f, door.center.z) + dir * (thin * 0.5f + 10f);
            if (!RaycastSolid(p, Vector3.down, 16f, out RaycastHit floor)) return false;
            if (!RaycastSolid(p, Vector3.up, 400f, out RaycastHit ceiling)) return false;
            floorY = floor.point.y;
            headroom = ceiling.point.y - floorY;
            return true;
        }

        /// <summary>Kapı kanadının hemen arkasında (1.5 m içinde) duvar/obje varsa kapı sahte ya da kapalıdır.</summary>
        private static bool IsBlockedBehind(Transform door, Bounds b, Vector3 outward, float thin, float floorY)
        {
            Vector3 origin = new Vector3(b.center.x, floorY + Mathf.Min(10f, b.size.y * 0.5f), b.center.z) - outward * (thin * 0.5f + 10f);
            float doorPlane = thin * 0.5f + 10f;
            RaycastHit[] hits = Physics.RaycastAll(origin, outward, doorPlane + 15f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider.transform.IsChildOf(door) || IsOutdoorClutter(hits[i].collider, out _, out _)) continue;   // ağaç/çit kapıyı kapatmış sayılmaz
                if (hits[i].distance > doorPlane - thin) return true;
            }
            return false;
        }

        /// <summary>Kapının yanındaki dış duvar yüzünün kapı merkezine uzaklığı (kabuk buraya yaslanır).</summary>
        private static float MeasureOuterOffset(Bounds b, Vector3 outward, Vector3 tangent, float wide, float thin)
        {
            Vector3 start = b.center + outward * 60f + tangent * (wide * 0.5f + 4f);
            if (RaycastSolid(start, -outward, 70f, out RaycastHit hit))
            {
                return Mathf.Clamp(Vector3.Dot(hit.point - b.center, outward), 0f, 15f);
            }
            return thin * 0.5f + 1f;
        }

        /// <summary>Kapı kanadını görünmez ve geçilebilir yapar (obje silinmez; Undo ile geri alınabilir).</summary>
        private static void OpenDoor(Transform door)
        {
            if (door == null) return;   // kapısız açık kenar / cephe: gizlenecek kanat yok
            foreach (Renderer r in door.GetComponentsInChildren<Renderer>(true))
            {
                Undo.RecordObject(r, "Open Door");
                r.enabled = false;
            }
            foreach (Collider c in door.GetComponentsInChildren<Collider>(true))
            {
                Undo.RecordObject(c, "Open Door");
                c.enabled = false;
            }
        }

        private static string FindScenePath(string sceneName)
        {
            string fallback = null;
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(path) != sceneName) continue;
                if (!path.StartsWith("Assets/_Game/", System.StringComparison.Ordinal)) return path;
                fallback = path;
            }
            return fallback;
        }

        private static bool TryGetMeshBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds mb = filter.sharedMesh.bounds;
                Matrix4x4 m = filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = m.MultiplyPoint3x4(new Vector3(
                        (i & 1) == 0 ? mb.min.x : mb.max.x,
                        (i & 2) == 0 ? mb.min.y : mb.max.y,
                        (i & 4) == 0 ? mb.min.z : mb.max.z));
                    if (!any)
                    {
                        bounds = new Bounds(corner, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        bounds.Encapsulate(corner);
                    }
                }
            }
            return any;
        }

        private static bool HasAcceptedAncestor(Transform t, HashSet<Transform> accepted)
        {
            for (Transform p = t.parent; p != null; p = p.parent)
            {
                if (accepted.Contains(p)) return true;
            }
            return false;
        }

        private static bool ContainsAny(string text, string[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                if (text.Contains(words[i])) return true;
            }
            return false;
        }

        // ================================================================ Sis

        /// <summary>
        /// Projedeki tüm "VictorianAirfixBattle" ve "Test Scene…" / "TestScene…" sahnelerini sırayla açar, RenderSettings.fog = false
        /// yapıp kaydeder; yalnızca sis ayarı değişir (ışık, obje, ölçek aynı kalır). Sonunda editördeki sahne düzeni geri yüklenir.
        /// </summary>
        public static void DisableFogInGameScenes()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var paths = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string name = System.IO.Path.GetFileNameWithoutExtension(path);
                if (name == "VictorianAirfixBattle" ||
                    name.StartsWith("Test Scene", System.StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("TestScene", System.StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(path);
                }
            }
            if (paths.Count == 0)
            {
                Debug.LogWarning("[Airfix] VictorianAirfixBattle / Test Scene adlı sahne bulunamadı.");
                return;
            }

            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            var changed = new System.Text.StringBuilder();
            int count = 0;
            try
            {
                for (int i = 0; i < paths.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("Airfix — Sisi Kapat", paths[i], (float)i / paths.Count);
                    Scene scene = EditorSceneManager.OpenScene(paths[i], OpenSceneMode.Single);
                    if (!RenderSettings.fog) continue;
                    RenderSettings.fog = false;
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (EditorSceneManager.SaveScene(scene))
                    {
                        changed.Append("\n  ").Append(paths[i]);
                        count++;
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (previous.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(previous);
            }

            Debug.Log("[Airfix] Sis kapatıldı: " + count + "/" + paths.Count + " sahne güncellendi (diğerlerinde zaten kapalıydı)." + changed);
        }

        // ================================================================ Aydınlatma

        private const string LightingRootName = "Airfix_Lighting";
        // Sinematik denge: düşük, sıcak taban (ambient) + zayıf dolgu; vurgu konağın kendi sıcak avize/aplik/lamba ışıklarında.
        // Aydınlık sıcak taban (eski 0.14/0.12/0.10 → 0.22/0.19/0.15 → 0.38/0.34/0.28 → şimdi): uzak köşeler ve tavanlar karanlıkta kalmaz.
        // Not: ambientIntensity yalnızca Skybox kaynağında etkilidir; Flat modda parlaklığı doğrudan bu renk belirler.
        private static readonly Color AmbientColor = new Color(0.58f, 0.52f, 0.44f);
        private const float PostExposure = 0.35f;   // Global Volume ColorAdjustments: mobilde de ferah genel parlaklık
        private const float AmbientIntensity = 1.2f;
        // Nokta/spot ışıklar için alt sınırlar (yalnızca yükseltir; oyuncak ölçeğinde bundan güçlü ışıklar olduğu gibi kalır)
        private const float MinLocalLightIntensity = 3.5f;
        private const float MinLocalLightRange = 22f;      // istenen 18–25 aralığı içinde
        private static readonly Color FillColor = new Color(1f, 0.86f, 0.66f);         // avize / akkor ampul tonu
        private static readonly Color SunColor = new Color(1f, 0.93f, 0.76f);          // hafif sıcak sarı güneş
        private const float SunIntensity = 1.3f;
        private const float FillCellSize = 45f;        // ≈ 4.5 m'lik ızgara hücresi başına bir dolgu ışığı
        private const float FillIntensity = 22f;       // önceki 110'un %20'si (−%80): düz beyaz dolgu yerine yalnızca zifiri köşeleri hafifçe açar
        private const float FillBelowCeiling = 3f;     // tavanın 30 cm altı
        private const int MaxFillLights = 48;          // mobil sınır: fazlası olursa hücreler büyütülür
        private const float ExistingRangeBoost = 1.5f;
        // Uzak köşe aydınlatması: nokta/spot menzili ×1.4 (v1), ardından menzil ×1.2 + şiddet ×1.5 (v2) → toplam menzil ×1.68.
        // Dolgu ışıkları tüm çarpanlarla kurulur ("FillLightV2_" öneki); konağın kendi ışıklarına "2. Savaş Sahnesini Güncelle"
        // her artışı bir kez uygular (işaret objeleri). Eski dolgular adlarındaki önekten tanınıp yükseltilir.
        private const float LightRangeBoost = 1.4f;
        private const float BrightRangeBoost = 1.2f;
        private const float BrightIntensityBoost = 1.5f;
        private const string FillLightPrefix = "FillLightV2_";
        private const string PartialFillLightPrefix = "FillLightR_";   // yalnızca ×1.4 menzil almış
        private const string OldFillLightPrefix = "FillLight_";        // hiç artış almamış
        private const string LightRangeMarkerName = "Airfix_LightRange_x1.4";
        private const string LightBoostMarkerName = "Airfix_LightBoost_v2";
        private const float ExistingIntensityBoost = 2f;

        // Konağın kendi ışıklarına tek seferlik sıcak turuncu/altın vurgu (işaret objesiyle ikinci kez uygulanmaz)
        private const string AccentMarkerName = "Airfix_LightAccent";
        private static readonly Color WarmGold = new Color(1f, 0.68f, 0.36f);
        private const float AccentColorBlend = 0.5f;
        private const float AccentRangeBoost = 1.4f;
        private const float AccentIntensityBoost = 1.5f;

        // Asset Store sinematik dengesi: kehribar/altın konak ışıkları, yalnızca ana avize + şöminede yumuşak gölge
        private const string AmberMarkerName = "Airfix_LightAccent_v2";
        private static readonly Color AmberColor = new Color(1.0f, 0.72f, 0.42f);
        private const float AmberIntensityBoost = 1.2f;   // "hafifçe güçlendir" (sahne başına bir kez)
        private static readonly string[] ChandelierWords = { "chandelier", "avize", "pendant", "ceilinglamp", "ceiling_lamp", "ceiling lamp" };
        private static readonly string[] FireplaceWords = { "fireplace", "fire", "hearth", "flame", "somine", "şömine" };

        /// <summary>
        /// Konağın directional olmayan tüm ışıklarını kehribar/altın tona getirir; gölgeyi yalnızca en güçlü avize ve en güçlü
        /// şömine ışığında Soft açar, diğerlerinde kapatır (mobil). boost: şiddeti bir kez %20 artırır.
        /// </summary>
        private static string ApplyAmberLights(Transform root, bool boost)
        {
            Light chandelier = null, fire = null;
            float chandelierScore = -1f, fireScore = -1f;
            int count = 0;
            foreach (Light light in root.GetComponentsInChildren<Light>(true))
            {
                if (light.type == LightType.Directional) continue;
                Undo.RecordObject(light, "Amber Light");
                light.color = AmberColor;
                if (boost) light.intensity *= AmberIntensityBoost;
                light.shadows = LightShadows.None;
                count++;

                float score = light.intensity * light.range;
                if (NameHas(light.transform, ChandelierWords))
                {
                    if (score > chandelierScore)
                    {
                        chandelierScore = score;
                        chandelier = light;
                    }
                }
                else if (NameHas(light.transform, FireplaceWords) && score > fireScore)
                {
                    fireScore = score;
                    fire = light;
                }
            }
            if (chandelier != null) chandelier.shadows = LightShadows.None;   // mobil: yalnızca ana (yönlü) ışık gölge üretir
            if (fire != null) fire.shadows = LightShadows.None;
            return count + " konak ışığı kehribar tona alındı" + (boost ? " (+%20)" : "") + "; gölgesiz (mobil): " +
                   (chandelier != null ? "avize '" + chandelier.name + "'" : "avize bulunamadı") + ", " +
                   (fire != null ? "şömine '" + fire.name + "'" : "şömine ışığı bulunamadı") + ", diğerleri gölgesiz";
        }

        private const string GlobalVolumeName = "Airfix_GlobalVolume";
        private const string VolumeProfilePath = SceneFolder + "/VictorianAirfixBattle_VolumeProfile.asset";

        /// <summary>
        /// URP Global Volume: hafif Bloom (eşik 1.1, şiddet 0.35, düşük kalite filtre — mobil), ACES Tonemapping, hafif sıcak
        /// kontrastlı Color Adjustments ve yumuşak Vignette (0.22). Profil bir asset olarak kaydedilir; ana kamerada post-processing açılır.
        /// </summary>
        private static string SetupGlobalVolume()
        {
            EnsureFolder(SceneFolder);
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }

            Bloom bloom = GetOrAddOverride<Bloom>(profile);
            bloom.active = true;
            bloom.threshold.Override(1.1f);
            bloom.intensity.Override(0.35f);
            bloom.scatter.Override(0.6f);
            bloom.highQualityFiltering.Override(false);
            bloom.tint.Override(new Color(1f, 0.9f, 0.75f));

            Tonemapping tonemapping = GetOrAddOverride<Tonemapping>(profile);
            tonemapping.active = true;
            tonemapping.mode.Override(TonemappingMode.ACES);

            ColorAdjustments color = GetOrAddOverride<ColorAdjustments>(profile);
            color.active = true;
            color.postExposure.Override(PostExposure);                  // ACES'in kararmasını dengeler + ferah genel parlaklık
            color.contrast.Override(12f);
            color.saturation.Override(6f);
            color.colorFilter.Override(new Color(1f, 0.95f, 0.87f));    // sıcak, kehribar yönünde

            Vignette vignette = GetOrAddOverride<Vignette>(profile);
            vignette.active = true;
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.45f);
            vignette.color.Override(new Color(0.08f, 0.05f, 0.03f));

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            RemoveExisting(GlobalVolumeName);
            var go = new GameObject(GlobalVolumeName);
            Undo.RegisterCreatedObjectUndo(go, "Create Global Volume");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;   // paketten gelen global Volume'lerin üstünde
            volume.weight = 1f;
            volume.sharedProfile = profile;

            string cameraInfo = "ana kamera bulunamadı (post-processing'i elle açın)";
            Camera main = Camera.main;
            if (main != null)
            {
                UniversalAdditionalCameraData data = main.GetUniversalAdditionalCameraData();
                Undo.RecordObject(data, "Enable Post Processing");
                data.renderPostProcessing = true;
                cameraInfo = "ana kamerada post-processing açık";
            }
            return "Global Volume: Bloom 1.1/0.35, ACES, sıcak Color Adjustments, Vignette 0.22 (" + VolumeProfilePath + "), " + cameraInfo + ".";
        }

        /// <summary>Directional olmayan ışıkları sıcak altın tona çeker, menzil ve şiddetini artırır.</summary>
        private static int AccentLights(Transform root)
        {
            int count = 0;
            foreach (Light light in root.GetComponentsInChildren<Light>(true))
            {
                if (light.type == LightType.Directional) continue;
                Undo.RecordObject(light, "Warm Accent Light");
                light.color = Color.Lerp(light.color, WarmGold, AccentColorBlend);
                if (light.type == LightType.Point || light.type == LightType.Spot) light.range *= AccentRangeBoost;
                light.intensity *= AccentIntensityBoost;
                count++;
            }
            return count;
        }

        /// <summary>
        /// Yalnızca aydınlatmayı yeniden kurar ve sahneyi kaydeder; konak, mobilya, uçak ve düşman konumlarına dokunmaz.
        /// "Açık Sahneye Oyunu Kur" ile kurulmuş (VictorianMansion_Root içeren) sahnede çalışır.
        /// </summary>
        public static void UpdateLightingOnly()
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform mansion = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == MansionRootName) mansion = go.transform;
            }
            if (mansion == null || !TryGetRendererBounds(mansion, out _))
            {
                Debug.LogWarning("[Airfix] Açık sahnede " + MansionRootName + " yok; önce 'Airfix/Açık Sahneye Oyunu Kur' çalıştırın.");
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Konak Aydınlatması");
            int undoGroup = Undo.GetCurrentGroup();
            string lighting = RebuildLighting(scene, mansion);
            Undo.CollapseUndoOperations(undoGroup);

            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);
            Debug.Log("[Airfix] " + lighting + " " + (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        /// <summary>Konak üzerinde (oyun birimleri gizlenerek) tarama yapıp aydınlatmayı yeniden kurar; bağlı hazır odaların kendi dolgu ışıkları vardır.</summary>
        private static string RebuildLighting(Scene scene, Transform mansion)
        {
            TryGetRendererBounds(mansion, out Bounds bounds);
            var hidden = new List<GameObject>();
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                // Oyun birimleri tavan/zemin taramasını yanıltmasın: tarama süresince gizlenir, sonra eski haline döner.
                bool isUnit = go.name == PlayerName || go.name == EnemiesName || go.name == GroundUnitsName || go.name == WingUnitsName;
                if (!isUnit || !go.activeSelf) continue;
                go.SetActive(false);
                hidden.Add(go);
            }
            Physics.SyncTransforms();
            Survey survey = Survey.Run(bounds);
            foreach (GameObject go in hidden) go.SetActive(true);
            return ApplyLighting(mansion, survey);
        }

        /// <summary>
        /// Ortam ışığı (Flat, sıcak krem), sıcak güneş (Directional, 1.3), her oda/zemin bölgesinin tavanına gölgesiz
        /// dolgu Point Light'lar; konağın kendi avize/lambalarının range ve şiddeti ilk çalıştırmada artırılır.
        /// Tekrar çalıştırıldığında eski Airfix_Lighting silinip yeniden kurulur (mevcut ışıklar ikinci kez büyütülmez).
        /// </summary>
        private static string ApplyLighting(Transform mansion, Survey survey)
        {
            bool firstTime = true;
            foreach (GameObject go in mansion.gameObject.scene.GetRootGameObjects())
            {
                if (go.name != LightingRootName) continue;
                firstTime = false;
                Undo.DestroyObjectImmediate(go);
            }

            // 0. Sis kapalı (paket sahnesinin yeşilimsi sisi odaları bulandırıyordu)
            RenderSettings.fog = false;

            // 1. Ortam ışığı: hiçbir köşe zifiri siyah kalmasın
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = AmbientColor;
            RenderSettings.ambientIntensity = AmbientIntensity;

            // 2. Konağın kendi avize/lambaları (yalnızca ilk kez) ve eski güneşler
            int boosted = 0, disabledSuns = 0;
            foreach (Light light in mansion.GetComponentsInChildren<Light>(true))
            {
                if (light.type == LightType.Directional)
                {
                    if (!light.enabled) continue;
                    Undo.RecordObject(light, "Disable Old Sun");
                    light.enabled = false;   // yeni sıcak güneş tek directional olsun (çift güneş = aşırı parlak + iki gölge)
                    disabledSuns++;
                    continue;
                }
                if (!firstTime) continue;
                Undo.RecordObject(light, "Boost Mansion Light");
                if (light.type == LightType.Point || light.type == LightType.Spot) light.range *= ExistingRangeBoost;
                light.intensity *= ExistingIntensityBoost;
                boosted++;
            }

            // 2b. Sıcak altın vurgu: avize, şömine, aplik, gaz lambası (sahne başına bir kez)
            bool accentDone = false;
            foreach (GameObject go in mansion.gameObject.scene.GetRootGameObjects())
            {
                if (go.name == AccentMarkerName) accentDone = true;
            }
            int accented = 0;
            if (!accentDone)
            {
                accented = AccentLights(mansion);
                var marker = new GameObject(AccentMarkerName) { tag = "EditorOnly" };
                Undo.RegisterCreatedObjectUndo(marker, "Accent Marker");
            }

            // 2c. Kehribar/altın ton + gölge seçimi (her çalıştırmada), hafif güçlendirme (sahne başına bir kez)
            bool amberDone = false;
            foreach (GameObject go in mansion.gameObject.scene.GetRootGameObjects())
            {
                if (go.name == AmberMarkerName) amberDone = true;
            }
            string amber = ApplyAmberLights(mansion, !amberDone);
            if (!amberDone)
            {
                var amberMarker = new GameObject(AmberMarkerName) { tag = "EditorOnly" };
                Undo.RegisterCreatedObjectUndo(amberMarker, "Amber Marker");
            }

            var root = new GameObject(LightingRootName);
            Undo.RegisterCreatedObjectUndo(root, "Create Lighting");

            // 3. Pencerelerden süzülen sıcak güneş (tek gölge kaynağı: sert gölge mobilde en ucuz seçenek)
            var sunGo = new GameObject("Sun_Warm");
            sunGo.transform.SetParent(root.transform, false);
            sunGo.transform.rotation = Quaternion.Euler(38f, -35f, 0f);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = SunColor;
            sun.intensity = SunIntensity;
            sun.shadows = LightShadows.Hard;
            sun.shadowStrength = 0.75f;
            RenderSettings.sun = sun;

            // 4. Tavan dolgu ışıkları
            int fills = BuildFillLights(root.transform, survey, out float usedCell);

            return "Aydınlatma: ortam Flat " + AmbientColor + ", güneş " + SunIntensity + " (eski " + disabledSuns + " directional kapatıldı), " +
                   fills + " gölgesiz dolgu ışığı (hücre " + usedCell.ToString("0") + " birim), " +
                   (firstTime ? boosted + " konak ışığı güçlendirildi" : "konak ışıkları daha önce güçlendirilmişti") +
                   (accentDone ? ", sıcak vurgu daha önce uygulanmıştı. " : ", " + accented + " konak ışığına sıcak altın vurgu verildi. ") +
                   amber + ". " + SetupGlobalVolume();
        }

        private struct FillCell
        {
            public Vector3 Sum;
            public int Count;
            public float MinCeiling;   // hücredeki en alçak tavan (kiriş/avize altında kalmak için)
        }

        /// <summary>Zemin örneklerini kat + ızgara hücrelerine böler; her hücrenin ortasına, tavanın hemen altına bir Point Light.</summary>
        private static int BuildFillLights(Transform parent, Survey survey, out float cellSize)
        {
            cellSize = FillCellSize;
            Dictionary<Vector3Int, FillCell> cells;
            while (true)
            {
                cells = new Dictionary<Vector3Int, FillCell>();
                foreach (FloorSample s in survey.Floors)
                {
                    var key = new Vector3Int(Mathf.FloorToInt(s.Point.x / cellSize), Mathf.RoundToInt(s.Point.y / 20f), Mathf.FloorToInt(s.Point.z / cellSize));
                    cells.TryGetValue(key, out FillCell c);
                    float ceiling = s.Point.y + s.Headroom;
                    c.MinCeiling = c.Count == 0 ? ceiling : Mathf.Min(c.MinCeiling, ceiling);
                    c.Sum += s.Point;
                    c.Count++;
                    cells[key] = c;
                }
                if (cells.Count <= MaxFillLights || cellSize > 400f) break;
                cellSize *= 1.25f;
            }

            int placed = 0;
            foreach (KeyValuePair<Vector3Int, FillCell> pair in cells)
            {
                FillCell c = pair.Value;
                if (c.Count < 2) continue;   // tek örneklik cepler (dolap arkası vb.)
                if (placed >= MaxFillLights) break;

                Vector3 floor = c.Sum / c.Count;
                Vector3 pos = new Vector3(floor.x, c.MinCeiling - FillBelowCeiling, floor.z);
                for (int i = 0; i < 4 && Physics.CheckSphere(pos, 1f, ~0, QueryTriggerInteraction.Ignore); i++)
                {
                    pos.y -= 2f;   // avize/kiriş gövdesinin içinde kalmasın
                }
                float headroom = c.MinCeiling - floor.y;

                var go = new GameObject(FillLightPrefix + placed);
                go.transform.SetParent(parent, false);
                go.transform.position = pos;
                var light = go.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = FillColor;
                light.intensity = FillIntensity * BrightIntensityBoost;
                light.range = Mathf.Max(cellSize * 1.3f, headroom * 1.4f) * LightRangeBoost * BrightRangeBoost;
                light.shadows = LightShadows.None;   // mobil 60 FPS: dolgu ışıkları gölge hesaplamaz
                light.lightmapBakeType = LightmapBakeType.Realtime;
                placed++;
            }
            return placed;
        }

        // ================================================================ 1. Konak: grupla, ölçekle, temizle

        private static Transform GroupAndScaleMansion(Scene scene, out bool newlyScaled)
        {
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name != MansionRootName) continue;
                newlyScaled = false;
                return go.transform;
            }

            var root = new GameObject(MansionRootName);
            Undo.RegisterCreatedObjectUndo(root, "Create Mansion Root");
            SceneManager.MoveGameObjectToScene(root, scene);

            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go == root || StaysAtSceneRoot(go)) continue;
                Undo.SetTransformParent(go.transform, root.transform, "Group Mansion");
            }

            Undo.RecordObject(root.transform, "Scale Mansion");
            root.transform.localScale = Vector3.one * ToyScale;
            newlyScaled = true;
            return root.transform;
        }

        private static bool StaysAtSceneRoot(GameObject go)
        {
            return go.GetComponent<Camera>() != null
                || go.GetComponent<Canvas>() != null
                || go.GetComponent<EventSystem>() != null;
        }

        /// <summary>Nokta/spot: range 10×, şiddet 100×. Alan ışıkları: boyut 10×, şiddet 100×. Reflection probe kutuları ölçeği yok saydığı için 10×.</summary>
        private static int ScaleLightsAndProbes(Transform mansion)
        {
            int count = 0;
            foreach (Light light in mansion.GetComponentsInChildren<Light>(true))
            {
                if (light.type == LightType.Directional) continue;
                Undo.RecordObject(light, "Scale Light");
                if (light.type == LightType.Point || light.type == LightType.Spot)
                {
                    light.range *= ToyScale;
                }
                else
                {
                    light.areaSize *= ToyScale;
                }
                light.intensity *= LightIntensityScale;
                count++;
            }

            foreach (ReflectionProbe probe in mansion.GetComponentsInChildren<ReflectionProbe>(true))
            {
                Undo.RecordObject(probe, "Scale Reflection Probe");
                probe.size *= ToyScale;
                probe.center *= ToyScale;
                count++;
            }
            return count;
        }

        /// <summary>Adında "FPSController" / "FirstPersonController" geçen (çoğu zaman eksik scriptli) objeleri siler.</summary>
        private static int RemoveFpsControllers(Scene scene)
        {
            var doomed = new List<GameObject>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    string n = t.name.ToLowerInvariant();
                    if (!n.Contains("fpscontroller") && !n.Contains("firstpersoncontroller")) continue;

                    bool ancestorDoomed = false;
                    for (int i = 0; i < doomed.Count; i++)
                    {
                        if (t.IsChildOf(doomed[i].transform)) ancestorDoomed = true;
                    }
                    if (!ancestorDoomed) doomed.Add(t.gameObject);
                }
            }

            foreach (GameObject go in doomed) Undo.DestroyObjectImmediate(go);
            return doomed.Count;
        }

        /// <summary>Kökte "MainCamera" etiketli (ya da herhangi bir kök) kamera; yoksa yenisi. Kamerayı kökte tutar.</summary>
        private static Camera FindOrCreateMainCamera(Scene scene)
        {
            Camera camera = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                var c = root.GetComponent<Camera>();
                if (c == null) continue;
                if (root.CompareTag("MainCamera")) return Configure(c);
                if (camera == null) camera = c;
            }
            if (camera != null) return Configure(camera);

            Camera main = Camera.main;
            if (main != null)
            {
                Undo.SetTransformParent(main.transform, null, "Unparent Main Camera");
                return Configure(main);
            }

            var go = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            Undo.RegisterCreatedObjectUndo(go, "Create Main Camera");
            SceneManager.MoveGameObjectToScene(go, scene);
            return Configure(go.GetComponent<Camera>());

            Camera Configure(Camera c)
            {
                Undo.RecordObject(c.gameObject, "Tag Main Camera");
                c.gameObject.tag = "MainCamera";
                c.enabled = true;
                c.gameObject.SetActive(true);
                if (c.GetComponent<AudioListener>() == null) Undo.AddComponent<AudioListener>(c.gameObject);
                return c;
            }
        }

        /// <summary>Collider'sız görünür mesh'lere (LOD0, ≥ 30 cm) statik MeshCollider ekler.</summary>
        private static int EnsureColliders(Transform mansion)
        {
            var lowerLods = new HashSet<Renderer>();
            foreach (LODGroup group in mansion.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] lods = group.GetLODs();
                for (int i = 1; i < lods.Length; i++)
                {
                    foreach (Renderer r in lods[i].renderers)
                    {
                        if (r != null) lowerLods.Add(r);
                    }
                }
            }

            int added = 0;
            foreach (MeshFilter filter in mansion.GetComponentsInChildren<MeshFilter>(false))
            {
                if (filter.sharedMesh == null || filter.GetComponent<Collider>() != null) continue;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (renderer == null || !renderer.enabled || lowerLods.Contains(renderer)) continue;

                Vector3 size = renderer.bounds.size;
                if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < MinColliderExtent) continue;

                var collider = Undo.AddComponent<MeshCollider>(filter.gameObject);
                collider.sharedMesh = filter.sharedMesh;
                added++;
            }
            return added;
        }

        private static bool TryGetRendererBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                if (!any)
                {
                    bounds = r.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return any;
        }

        // ================================================================ 2. Konak analizi (ışın taraması)

        private struct FloorSample
        {
            public Vector3 Point;
            public float Headroom;     // tavana kadar boşluk
            public float AirOpen;      // uçuş yüksekliğinde 8 yöndeki en kısa serbest mesafe
            public float AirYaw;       // en uzun serbest yön
            public float GroundOpen;   // zemine yakın (tank) en kısa serbest mesafe
            public bool LivingRoom;
            public bool Rug;
            public Collider Collider;
        }

        private struct TopSample
        {
            public Vector3 Point;
            public float Rise;         // altındaki zeminden yükseklik
            public float Headroom;     // üstteki ilk engele (raf, tavan) kadar boşluk
            public Collider Collider;
            public bool Named;         // masa/sehpa/dolap gibi adlandırılmış
        }

        private sealed class Survey
        {
            public readonly List<FloorSample> Floors = new List<FloorSample>();
            public readonly List<TopSample> Tops = new List<TopSample>();

            /// <summary>Yalnızca verilen kökün (ör. bir ek kanat) collider'larına düşen örnekler.</summary>
            public Survey Within(Transform root)
            {
                var s = new Survey();
                foreach (FloorSample f in Floors)
                {
                    if (f.Collider != null && f.Collider.transform.IsChildOf(root)) s.Floors.Add(f);
                }
                foreach (TopSample t in Tops)
                {
                    if (t.Collider != null && t.Collider.transform.IsChildOf(root)) s.Tops.Add(t);
                }
                return s;
            }

            /// <summary>
            /// Konak üstünden ızgara halinde aşağı ışın atar. Yukarı bakan her yüzey için tavan boşluğu ölçülür
            /// (tavanı olmayan = çatı/dış alan, atlanır). Altındaki yüzeye göre: ≈ 0 ya da kat yüksekliği → zemin;
            /// 0.35–2.2 m → mobilya üstü.
            /// </summary>
            public static Survey Run(Bounds b)
            {
                var survey = new Survey();
                float step = Mathf.Clamp(Mathf.Sqrt(b.size.x * b.size.z / 9000f), 2.5f, 12f);
                float top = b.max.y + 5f;
                float length = b.size.y + 10f;
                var ups = new List<RaycastHit>(16);

                for (float x = b.min.x + step * 0.5f; x < b.max.x; x += step)
                {
                    for (float z = b.min.z + step * 0.5f; z < b.max.z; z += step)
                    {
                        RaycastHit[] hits = Physics.RaycastAll(new Vector3(x, top, z), Vector3.down, length, ~0, QueryTriggerInteraction.Ignore);
                        ups.Clear();
                        for (int i = 0; i < hits.Length; i++)
                        {
                            if (hits[i].normal.y >= 0.85f) ups.Add(hits[i]);
                        }
                        ups.Sort((a, c) => c.point.y.CompareTo(a.point.y));

                        for (int i = 0; i < ups.Count; i++)
                        {
                            RaycastHit hit = ups[i];
                            if (!Physics.Raycast(hit.point + Vector3.up * 0.05f, Vector3.up, out RaycastHit ceiling, 400f, ~0, QueryTriggerInteraction.Ignore))
                            {
                                continue;   // üstü açık: çatı ya da dış alan
                            }
                            float headroom = ceiling.distance;

                            float rise = 0f;
                            for (int j = i + 1; j < ups.Count; j++)
                            {
                                if (ups[j].point.y < hit.point.y - 0.5f)
                                {
                                    rise = hit.point.y - ups[j].point.y;
                                    break;
                                }
                            }

                            bool isFloor = rise < 1f || rise > 25f;
                            if (isFloor && headroom >= 22f)
                            {
                                survey.Floors.Add(MeasureFloor(hit, headroom));
                            }
                            else if (!isFloor && rise >= 3.5f && rise <= 22f && headroom >= 4f && IsFlatTop(hit, 0.9f))
                            {
                                survey.Tops.Add(new TopSample
                                {
                                    Point = hit.point,
                                    Rise = rise,
                                    Headroom = headroom,
                                    Collider = hit.collider,
                                    Named = NameHas(hit.collider.transform, FurnitureTopWords)
                                });
                            }
                        }
                    }
                }
                return survey;
            }

            private static FloorSample MeasureFloor(RaycastHit hit, float headroom)
            {
                float airHeight = Mathf.Min(PlayerFloorClearance, headroom * 0.5f);
                float airOpen = OpenDistance(hit.point + Vector3.up * airHeight, 200f, out float airYaw);
                float groundOpen = OpenDistance(hit.point + Vector3.up * 1.2f, 80f, out _);
                return new FloorSample
                {
                    Point = hit.point,
                    Headroom = headroom,
                    AirOpen = airOpen,
                    AirYaw = airYaw,
                    GroundOpen = groundOpen,
                    Collider = hit.collider,
                    LivingRoom = NameHas(hit.collider.transform, LivingRoomWords),
                    Rug = NameHas(hit.collider.transform, RugWords)
                };
            }
        }

        /// <summary>8 yatay yönde en kısa serbest mesafe; bestYaw en uzun serbest yönün açısı.</summary>
        private static float OpenDistance(Vector3 origin, float cap, out float bestYaw)
        {
            float min = cap, best = -1f;
            bestYaw = 0f;
            for (int i = 0; i < 8; i++)
            {
                float yaw = i * 45f;
                Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                float d = Physics.Raycast(origin, dir, out RaycastHit hit, cap, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : cap;
                if (d < min) min = d;
                if (d > best)
                {
                    best = d;
                    bestYaw = yaw;
                }
            }
            return min;
        }

        /// <summary>Asker için düzlük testi: 4 komşu nokta aynı collider'a, aynı yükseklikte isabet etmeli.</summary>
        private static bool IsFlatTop(RaycastHit center, float radius)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector3 offset = Quaternion.Euler(0f, i * 90f, 0f) * new Vector3(radius, 0f, 0f);
                if (!Physics.Raycast(center.point + offset + Vector3.up * 2f, Vector3.down, out RaycastHit h, 4f, ~0, QueryTriggerInteraction.Ignore)) return false;
                if (h.collider != center.collider || Mathf.Abs(h.point.y - center.point.y) > 0.2f) return false;
            }
            return true;
        }

        private static bool NameHas(Transform t, string[] words)
        {
            for (int depth = 0; t != null && depth < 4; depth++, t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                for (int i = 0; i < words.Length; i++)
                {
                    if (n.Contains(words[i])) return true;
                }
            }
            return false;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static bool FarFromAll(Vector3 p, List<Vector3> others, float minDistance)
        {
            for (int i = 0; i < others.Count; i++)
            {
                if (FlatDistance(p, others[i]) < minDistance) return false;
            }
            return true;
        }

        private static float YawTowards(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        // ================================================================ 3. Oyun objeleri

        private sealed class Materials
        {
            public Material TankOlive, TankSand, Soldier;
            public Material Tracer, EnemyTracer, RocketBody, RocketTrail, FxParticle, FxDebris, Smoke;
            public AircraftPalette PlayerPlane, EnemyPlane;
        }

        private static Material Mat(string name, Color color, float smoothness = 0.25f)
        {
            return GetOrCreateMaterial(MaterialFolder, name, color, LitShader, smoothness);
        }

        private static Materials CreateMaterials()
        {
            var m = new Materials
            {
                TankOlive = Mat("Unit_TankOlive", new Color(0.38f, 0.42f, 0.25f), 0.4f),
                TankSand = Mat("Unit_TankSand", new Color(0.75f, 0.65f, 0.45f), 0.4f),
                Soldier = Mat("Unit_SoldierGreen", new Color(0.25f, 0.5f, 0.18f), 0.55f),
                Tracer = GetOrCreateMaterial(MaterialFolder, "Fx_Tracer", new Color(1f, 0.78f, 0.25f), UnlitShader),
                EnemyTracer = GetOrCreateMaterial(MaterialFolder, "Fx_EnemyTracer", new Color(1f, 0.3f, 0.2f), UnlitShader),
                RocketBody = Mat("Fx_RocketBody", new Color(0.85f, 0.85f, 0.8f)),
                RocketTrail = GetOrCreateMaterial(MaterialFolder, "Fx_RocketTrail", Color.white, ParticleUnlitShader),
                FxParticle = GetOrCreateMaterial(MaterialFolder, "Fx_Particle", Color.white, ParticleUnlitShader),
                FxDebris = GetOrCreateMaterial(MaterialFolder, "Fx_Debris", Color.white, ParticleLitShader),
                Smoke = GetOrCreateTransparentParticleMaterial(MaterialFolder, "Fx_Smoke")
            };

            Material glass = Mat("Plane_Glass", new Color(0.55f, 0.7f, 0.8f), 0.9f);
            Material planeDark = Mat("Plane_Dark", new Color(0.1f, 0.1f, 0.1f), 0.3f);
            Material prop = Mat("Plane_Propeller", new Color(0.08f, 0.08f, 0.08f), 0.3f);
            Material white = Mat("Plane_White", new Color(0.95f, 0.95f, 0.95f), 0.3f);

            m.PlayerPlane = new AircraftPalette
            {
                Body = Mat("Plane_PlayerBody", new Color(0.42f, 0.48f, 0.3f), 0.35f),
                Wing = Mat("Plane_PlayerWing", new Color(0.36f, 0.42f, 0.26f), 0.35f),
                ControlSurface = Mat("Plane_PlayerControl", new Color(0.3f, 0.35f, 0.22f), 0.3f),
                Accent = Mat("Plane_PlayerAccent", new Color(0.78f, 0.82f, 0.7f), 0.4f),
                Glass = glass,
                Dark = planeDark,
                Propeller = prop,
                CrossInsignia = false,
                InsigniaOuter = Mat("Plane_RoundelBlue", new Color(0.12f, 0.2f, 0.45f), 0.3f),
                InsigniaMid = white,
                InsigniaInner = Mat("Plane_RoundelRed", new Color(0.75f, 0.1f, 0.1f), 0.3f)
            };

            m.EnemyPlane = new AircraftPalette
            {
                Body = Mat("Plane_EnemyBlack", new Color(0.08f, 0.08f, 0.09f), 0.45f),
                Wing = Mat("Plane_EnemyWing", new Color(0.12f, 0.12f, 0.13f), 0.45f),
                ControlSurface = Mat("Plane_EnemyControl", new Color(0.2f, 0.2f, 0.2f), 0.4f),
                Accent = Mat("Plane_EnemyRed", new Color(0.75f, 0.08f, 0.06f), 0.45f),
                Glass = glass,
                Dark = planeDark,
                Propeller = prop,
                CrossInsignia = true,
                InsigniaOuter = white,
                InsigniaInner = planeDark
            };
            return m;
        }

        private static void BuildCombatFx(Materials m)
        {
            var fxGo = new GameObject(FxName);
            Undo.RegisterCreatedObjectUndo(fxGo, "Create Combat FX");
            var fx = fxGo.AddComponent<CombatFx>();
            var so = new SerializedObject(fx);
            SetObject(so, "_debrisMaterial", m.FxDebris);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static GameObject CreatePlaneBody(string name, Vector3 position, float yaw, bool kinematic)
        {
            var plane = new GameObject(name);
            plane.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));

            var rb = plane.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = kinematic;
            rb.mass = 1f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            if (!kinematic)
            {
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.constraints = RigidbodyConstraints.FreezeRotation;
            }

            var collider = plane.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, -0.15f, 0f);
            collider.size = new Vector3(3.4f, 0.9f, 3.1f);
            return plane;
        }

        /// <summary>Oyuncu: en geniş uçuş boşluğu (salon adlı zeminler öncelikli), zeminden ≈ 12 birim yukarıda, en uzun serbest yöne bakar.</summary>
        private static AircraftController BuildPlayer(Materials m, Survey survey, Bounds bounds, out Vector3 position)
        {
            float bestScore = float.NegativeInfinity;
            float yaw = 0f, groundY = bounds.min.y;
            position = bounds.center;
            foreach (FloorSample s in survey.Floors)
            {
                if (s.Headroom < PlayerFloorClearance * 2f) continue;
                Vector3 spawn = s.Point + Vector3.up * PlayerFloorClearance;
                if (Physics.CheckSphere(spawn, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;

                float score = s.AirOpen + s.Headroom * 0.1f + (s.LivingRoom ? 30f : 0f);
                if (score <= bestScore) continue;
                bestScore = score;
                position = spawn;
                yaw = s.AirYaw;
                groundY = s.Point.y;
            }
            if (float.IsNegativeInfinity(bestScore))
            {
                Debug.LogWarning("[Airfix] Uygun uçuş boşluğu bulunamadı (konakta collider yok mu?); oyuncu konak merkezine konuldu.");
            }

            GameObject plane = CreatePlaneBody(PlayerName, position, yaw, false);
            Undo.RegisterCreatedObjectUndo(plane, "Create Player Plane");
            AircraftModelParts parts = AircraftModelBuilder.Build(plane.transform, m.PlayerPlane);

            var aircraft = plane.AddComponent<AircraftController>();
            var so = new SerializedObject(aircraft);
            SetObject(so, "_propeller", parts.Propeller);
            SetFloat(so, "_groundHeight", groundY);
            SetFloat(so, "_maxHealth", PlayerMaxHealth);
            SetFloat(so, "_respawnDelay", 3f);
            so.ApplyModifiedPropertiesWithoutUndo();

            var weapon = plane.AddComponent<WeaponSystem>();
            var weaponSo = new SerializedObject(weapon);
            SetObjectArray(weaponSo, "_muzzles", new Object[] { parts.MuzzleLeft, parts.MuzzleRight });
            SetObject(weaponSo, "_rocketLauncher", parts.RocketLauncher);
            SetObject(weaponSo, "_tracerMaterial", m.Tracer);
            SetObject(weaponSo, "_rocketBodyMaterial", m.RocketBody);
            SetObject(weaponSo, "_rocketTrailMaterial", m.RocketTrail);
            weaponSo.ApplyModifiedPropertiesWithoutUndo();

            return aircraft;
        }

        /// <summary>3 düşman uçak: oyuncudan ve birbirinden uzak, en geniş diğer uçuş boşluklarında; devriye kutusu odanın boşluğu kadar.</summary>
        private static int BuildEnemyPlanes(Materials m, Survey survey, AircraftController player, Vector3 playerPos)
        {
            var root = new GameObject(EnemiesName);
            Undo.RegisterCreatedObjectUndo(root, "Create Enemy Planes");

            var ranked = new List<FloorSample>(survey.Floors);
            ranked.Sort((a, b) => b.AirOpen.CompareTo(a.AirOpen));

            var taken = new List<Vector3> { playerPos };
            int placed = 0;
            float[] spacing = { 60f, 35f, 15f };
            for (int pass = 0; pass < spacing.Length && placed < 3; pass++)
            {
                foreach (FloorSample s in ranked)
                {
                    if (placed >= 3) break;
                    if (s.Headroom < 20f || !FarFromAll(s.Point, taken, spacing[pass])) continue;

                    float flyHeight = Mathf.Min(s.Headroom * 0.55f, 18f);
                    Vector3 pos = s.Point + Vector3.up * flyHeight;
                    if (Physics.CheckSphere(pos, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;

                    float horizontal = Mathf.Clamp(s.AirOpen * 0.8f, 12f, 60f);
                    Vector3 center = s.Point + Vector3.up * (s.Headroom * 0.5f);
                    Vector3 extents = new Vector3(horizontal, Mathf.Max(2f, s.Headroom * 0.5f - 6f), horizontal);
                    CreateEnemyPlane(m, root.transform, "Enemy_" + (placed + 1), pos, s.AirYaw, center, extents, player);
                    taken.Add(s.Point);
                    placed++;
                }
            }
            return placed;
        }

        private static EnemyFighterAI CreateEnemyPlane(Materials m, Transform parent, string name, Vector3 position, float yaw, Vector3 patrolCenter, Vector3 patrolExtents,
            AircraftController player, AircraftPalette? palette = null)
        {
            GameObject plane = CreatePlaneBody(name, position, yaw, true);
            plane.transform.SetParent(parent, true);

            AircraftModelParts parts = AircraftModelBuilder.Build(plane.transform, palette ?? m.EnemyPlane);

            var ai = plane.AddComponent<EnemyFighterAI>();
            var so = new SerializedObject(ai);
            SetObject(so, "_player", player);
            SetObject(so, "_propeller", parts.Propeller);
            SetObject(so, "_tracerMaterial", m.EnemyTracer);
            SetObject(so, "_smokeMaterial", m.Smoke);
            SetObjectArray(so, "_muzzles", new Object[] { parts.MuzzleLeft, parts.MuzzleRight });
            SetVector3(so, "_patrolCenter", patrolCenter);
            SetVector3(so, "_patrolExtents", patrolExtents);
            so.ApplyModifiedPropertiesWithoutUndo();
            return ai;
        }

        /// <summary>4 tank: zemine yakın en açık alanlar (halılar öncelikli), birbirinden uzak; devriye alanı açıklık kadar.</summary>
        private static int BuildTanks(Materials m, Survey survey, AircraftController player, Vector3 playerPos,
            int count = 4, Transform parent = null, string prefix = "Tank_")
        {
            Transform root = parent != null ? parent : GetOrCreateGroundRoot();
            var ranked = new List<FloorSample>(survey.Floors);
            ranked.Sort((a, b) => (b.GroundOpen + (b.Rug ? 15f : 0f)).CompareTo(a.GroundOpen + (a.Rug ? 15f : 0f)));

            var taken = new List<Vector3>();
            int placed = 0;
            float[] spacing = { 45f, 25f, 12f };
            for (int pass = 0; pass < spacing.Length && placed < count; pass++)
            {
                foreach (FloorSample s in ranked)
                {
                    if (placed >= count) break;
                    if (s.GroundOpen < 6f || !FarFromAll(s.Point, taken, spacing[pass])) continue;
                    if (Physics.CheckSphere(s.Point + Vector3.up * 1.6f, 1.4f, ~0, QueryTriggerInteraction.Ignore)) continue;

                    float extent = Mathf.Clamp(s.GroundOpen * 0.6f, 5f, 30f);
                    Material hull = (placed & 1) == 0 ? m.TankOlive : m.TankSand;
                    CreateTank(m, root, prefix + (placed + 1), s.Point, YawTowards(s.Point, playerPos), s.Point, new Vector2(extent, extent), hull, player);
                    taken.Add(s.Point);
                    placed++;
                }
            }
            return placed;
        }

        /// <summary>8 asker: düz mobilya üstleri (masa/sehpa/dolap adlıları ve 0.6–1.2 m yükseklikler öncelikli), her mobilyada en fazla bir.</summary>
        private static int BuildSoldiers(Materials m, Survey survey, AircraftController player, Vector3 playerPos,
            int count = 8, Transform parent = null, string prefix = "Soldier_")
        {
            Transform root = parent != null ? parent : GetOrCreateGroundRoot();
            var ranked = new List<TopSample>(survey.Tops);
            ranked.Sort((a, b) => SoldierScore(b).CompareTo(SoldierScore(a)));

            var taken = new List<Vector3>();
            var usedColliders = new HashSet<Collider>();
            int placed = 0;
            float[] spacing = { 25f, 12f, 5f };
            for (int pass = 0; pass < spacing.Length && placed < count; pass++)
            {
                foreach (TopSample s in ranked)
                {
                    if (placed >= count) break;
                    if (usedColliders.Contains(s.Collider) || !FarFromAll(s.Point, taken, spacing[pass])) continue;
                    if (Physics.CheckSphere(s.Point + Vector3.up * 1.2f, 0.6f, ~0, QueryTriggerInteraction.Ignore)) continue;

                    CreateSoldier(m, root, prefix + (placed + 1) + "_" + s.Collider.name, s.Point, YawTowards(s.Point, playerPos), player);
                    taken.Add(s.Point);
                    usedColliders.Add(s.Collider);
                    placed++;
                }
            }
            return placed;
        }

        private static float SoldierScore(TopSample s)
        {
            float heightScore = s.Rise >= 6f && s.Rise <= 12f ? 10f : 0f;   // 0.6–1.2 m: masa, sehpa, komodin
            return (s.Named ? 20f : 0f) + heightScore - Mathf.Abs(s.Rise - 8f) * 0.2f;
        }

        private static Transform GetOrCreateGroundRoot()
        {
            GameObject existing = GameObject.Find(GroundUnitsName);
            if (existing != null) return existing.transform;
            var root = new GameObject(GroundUnitsName);
            Undo.RegisterCreatedObjectUndo(root, "Create Ground Units");
            return root.transform;
        }

        private static void CreateTank(Materials m, Transform parent, string name, Vector3 position, float yaw, Vector3 patrolCenter, Vector2 patrolExtents, Material hull, AircraftController player)
        {
            // 3D model prefab'ı (Airfix/4) varsa onu kullan
            GameObject model = GroundModelUnits.TryInstantiate(GroundModelKind.Tank, parent, name, position, yaw, player);
            if (model != null)
            {
                var modelSo = new SerializedObject(model.GetComponent<ToyTankAI>());
                SetVector3(modelSo, "_patrolCenter", patrolCenter);
                SetVector2(modelSo, "_patrolExtents", patrolExtents);
                modelSo.ApplyModifiedPropertiesWithoutUndo();
                return;
            }

            var tank = new GameObject(name);
            tank.transform.SetParent(parent, false);
            tank.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            tank.transform.localScale = Vector3.one * TankScale;

            var rb = tank.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var collider = tank.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, 1.9f, 0f);
            collider.size = new Vector3(7f, 3.8f, 9f);

            Transform t = tank.transform;
            Part(t, PrimitiveType.Cube, "Hull", new Vector3(0f, 1.6f, 0f), Vector3.zero, new Vector3(5.6f, 1.6f, 8f), hull);
            Part(t, PrimitiveType.Cube, "Glacis", new Vector3(0f, 2.1f, 3.7f), new Vector3(-30f, 0f, 0f), new Vector3(5.4f, 0.4f, 1.6f), hull);
            Material dark = Mat("Villa_Dark", new Color(0.12f, 0.12f, 0.12f), 0.3f);
            Material metal = Mat("Villa_Metal", new Color(0.6f, 0.6f, 0.62f), 0.65f);
            for (int side = -1; side <= 1; side += 2)
            {
                string s = side < 0 ? "_L" : "_R";
                Part(t, PrimitiveType.Cube, "Track" + s, new Vector3(3.2f * side, 1f, 0f), Vector3.zero, new Vector3(1.4f, 2f, 8.6f), dark);
                for (int w = 0; w < 4; w++)
                {
                    Part(t, PrimitiveType.Cylinder, "Wheel" + s + w, new Vector3(3.95f * side, 0.95f, -3f + w * 2f), new Vector3(0f, 0f, 90f), new Vector3(1.3f, 0.08f, 1.3f), metal);
                }
            }

            Transform turret = Empty(t, "Turret", new Vector3(0f, 2.4f, -0.4f));
            Part(turret, PrimitiveType.Cube, "TurretBody", new Vector3(0f, 0.8f, 0f), Vector3.zero, new Vector3(3.8f, 1.6f, 4.2f), hull);
            Part(turret, PrimitiveType.Cylinder, "Hatch", new Vector3(0.6f, 1.68f, -0.6f), Vector3.zero, new Vector3(1.2f, 0.12f, 1.2f), dark);
            Transform barrel = Empty(turret, "Barrel", new Vector3(0f, 0.8f, 2f));
            Part(barrel, PrimitiveType.Cylinder, "Gun", new Vector3(0f, 0f, 2.2f), new Vector3(90f, 0f, 0f), new Vector3(0.45f, 2.2f, 0.45f), dark);
            Part(barrel, PrimitiveType.Cylinder, "MuzzleBrake", new Vector3(0f, 0f, 4.4f), new Vector3(90f, 0f, 0f), new Vector3(0.65f, 0.25f, 0.65f), dark);
            Transform muzzle = Empty(barrel, "Muzzle", new Vector3(0f, 0f, 4.8f));

            var ai = tank.AddComponent<ToyTankAI>();
            var so = new SerializedObject(ai);
            SetObject(so, "_player", player);
            SetObject(so, "_turret", turret);
            SetObject(so, "_barrel", barrel);
            SetObject(so, "_muzzle", muzzle);
            SetVector3(so, "_patrolCenter", patrolCenter);
            SetVector2(so, "_patrolExtents", patrolExtents);
            SetObject(so, "_tracerMaterial", m.EnemyTracer);
            SetFloat(so, "_maxHealth", 90f);
            SetInt(so, "_scoreValue", 150);
            SetColor(so, "_debrisColor", GetMaterialColor(hull));
            SetInt(so, "_debrisCount", 10);
            SetFloat(so, "_explosionScale", 0.6f);
            SetFloat(so, "_respawnDelay", 15f);
            SetFloat(so, "_fireRange", 55f);
            SetFloat(so, "_bulletSpeed", 85f);
            SetFloat(so, "_bulletDamage", 2.5f);
            SetFloat(so, "_spreadAngle", 3f);
            SetFloat(so, "_tracerLength", 1.1f);
            SetFloat(so, "_tracerWidth", 0.11f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Yeşil plastik maket asker; kök pivotu tabanda.</summary>
        private static void CreateSoldier(Materials m, Transform parent, string name, Vector3 position, float yaw, AircraftController player)
        {
            if (GroundModelUnits.TryInstantiate(GroundModelKind.Soldier, parent, name, position, yaw, player) != null) return;   // 3D model (Airfix/4)

            var soldier = new GameObject(name);
            soldier.transform.SetParent(parent, false);
            soldier.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            soldier.transform.localScale = Vector3.one * SoldierScale;

            var rb = soldier.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var collider = soldier.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, 1.9f, 0.2f);
            collider.size = new Vector3(1.6f, 3.8f, 1.8f);

            Transform t = soldier.transform;
            Material g = m.Soldier;
            Part(t, PrimitiveType.Cylinder, "Base", new Vector3(0f, 0.12f, 0f), Vector3.zero, new Vector3(2f, 0.12f, 2f), g);
            Part(t, PrimitiveType.Cube, "LegL", new Vector3(-0.3f, 1f, -0.1f), new Vector3(8f, 0f, 0f), new Vector3(0.45f, 1.55f, 0.5f), g);
            Part(t, PrimitiveType.Cube, "LegR", new Vector3(0.3f, 1f, 0.15f), new Vector3(-10f, 0f, 0f), new Vector3(0.45f, 1.55f, 0.5f), g);
            Part(t, PrimitiveType.Cube, "Torso", new Vector3(0f, 2.25f, 0f), Vector3.zero, new Vector3(1.1f, 1.1f, 0.65f), g);
            Part(t, PrimitiveType.Cube, "Belt", new Vector3(0f, 1.75f, 0f), Vector3.zero, new Vector3(1.15f, 0.15f, 0.7f), g);
            Part(t, PrimitiveType.Cube, "Backpack", new Vector3(0f, 2.3f, -0.45f), Vector3.zero, new Vector3(0.8f, 0.8f, 0.3f), g);
            Part(t, PrimitiveType.Sphere, "Head", new Vector3(0f, 3.1f, 0f), Vector3.zero, new Vector3(0.6f, 0.65f, 0.6f), g);
            Part(t, PrimitiveType.Sphere, "Helmet", new Vector3(0f, 3.3f, 0f), Vector3.zero, new Vector3(0.85f, 0.45f, 0.85f), g);
            Part(t, PrimitiveType.Cylinder, "HelmetBrim", new Vector3(0f, 3.2f, 0f), Vector3.zero, new Vector3(0.95f, 0.03f, 0.95f), g);
            Part(t, PrimitiveType.Cube, "ArmR", new Vector3(0.55f, 2.4f, 0.35f), new Vector3(-70f, 0f, 0f), new Vector3(0.3f, 0.9f, 0.3f), g);
            Part(t, PrimitiveType.Cube, "ArmL", new Vector3(-0.35f, 2.45f, 0.55f), new Vector3(-80f, 20f, 0f), new Vector3(0.3f, 0.9f, 0.3f), g);
            Part(t, PrimitiveType.Cube, "Rifle", new Vector3(0.25f, 2.55f, 0.8f), Vector3.zero, new Vector3(0.15f, 0.18f, 1.9f), g);
            Part(t, PrimitiveType.Cube, "RifleStock", new Vector3(0.25f, 2.45f, -0.05f), Vector3.zero, new Vector3(0.2f, 0.3f, 0.4f), g);
            Transform muzzle = Empty(t, "RifleMuzzle", new Vector3(0.25f, 2.55f, 1.8f));

            var ai = soldier.AddComponent<ToySoldierAI>();
            var so = new SerializedObject(ai);
            SetObject(so, "_player", player);
            SetObject(so, "_rifleMuzzle", muzzle);
            SetObject(so, "_tracerMaterial", m.EnemyTracer);
            SetFloat(so, "_maxHealth", 15f);
            SetInt(so, "_scoreValue", 75);
            SetColor(so, "_debrisColor", GetMaterialColor(g));
            SetInt(so, "_debrisCount", 4);
            SetFloat(so, "_explosionScale", 0.25f);
            SetFloat(so, "_respawnDelay", 10f);
            SetFloat(so, "_fireRange", 50f);
            SetFloat(so, "_bulletSpeed", 80f);
            SetFloat(so, "_bulletDamage", 2f);
            SetFloat(so, "_spreadAngle", 3.5f);
            SetInt(so, "_bulletPoolSize", 6);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================ Kamera & HUD

        private static void SetupCamera(Camera camera, AircraftController aircraft, Bounds mansionBounds)
        {
            Undo.RecordObject(camera, "Setup Chase Camera");
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = Mathf.Max(camera.farClipPlane, mansionBounds.size.magnitude * 1.2f);

            var chase = camera.GetComponent<ChaseCameraController>();
            if (chase == null) chase = Undo.AddComponent<ChaseCameraController>(camera.gameObject);
            var so = new SerializedObject(chase);
            SetObject(so, "_target", aircraft);
            so.ApplyModifiedProperties();

            Undo.RecordObject(camera.transform, "Position Chase Camera");
            Transform t = aircraft.transform;
            camera.transform.position = t.TransformPoint(new Vector3(0f, 2.2f, -7.5f));
            camera.transform.LookAt(t.position + t.forward * 6f);
        }

        private static void BuildHud(AircraftController aircraft)
        {
            var hudGo = new GameObject(HudName);
            Undo.RegisterCreatedObjectUndo(hudGo, "Create Game HUD");
            var hud = hudGo.AddComponent<MobileFlightHUD>();
            var so = new SerializedObject(hud);
            SetObject(so, "_aircraft", aircraft);
            SetObject(so, "_weapon", aircraft.GetComponent<WeaponSystem>());
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================ Banyo görünürlüğü (lavabo)

        private static readonly string[] SinkWords = { "sink", "basin", "lavabo", "washbasin", "vanity", "lavatory" };

        /// <summary>
        /// Wing_Bathroom'daki lavabo ve tüm banyo objeleri hangi mesafeden/açıdan bakılırsa bakılsın görünsün:
        ///  • LODGroup'lar devre dışı; üst üste çizim olmasın diye yalnızca en detaylı seviye (LOD0) Renderer'ları açık kalır,
        ///    alt seviyeler kapatılır (tekrar çalıştırmak güvenli).
        ///  • Occludee/Occluder Static bayrakları temizlenir, Renderer'lar dinamik occlusion culling'den çıkarılır.
        ///  • Bounds: özel (script ile atanmış) sınırlar sıfırlanır, SkinnedMeshRenderer'lar ekran dışında da güncellenir.
        ///  • Kapalı kalmış lavabo Renderer'ları açılır. Sahnede ölçek öncesinden kalan baked occlusion verisi varsa temizlenir
        ///    (konak 10× ölçeklendiği için geçersizdi ve banyo objelerini yanlışlıkla gizliyordu).
        /// </summary>
        private static string FixBathroomVisibility(Scene scene)
        {
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform wing = wingsGo != null ? wingsGo.transform.Find(BathroomWing) : null;
            if (wing == null) return BathroomWing + " yok — atlandı";

            int groups = 0, lowerHidden = 0, lod0Shown = 0;
            var hiddenLower = new HashSet<Renderer>();
            foreach (LODGroup g in wing.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] lods = g.GetLODs();
                int keepLevel = -1;
                for (int i = 0; i < lods.Length && keepLevel < 0; i++)
                {
                    foreach (Renderer r in lods[i].renderers)
                    {
                        if (r != null) { keepLevel = i; break; }
                    }
                }

                if (keepLevel >= 0)
                {
                    var keep = new HashSet<Renderer>();
                    foreach (Renderer r in lods[keepLevel].renderers)
                    {
                        if (r != null) keep.Add(r);
                    }
                    for (int i = keepLevel + 1; i < lods.Length; i++)
                    {
                        foreach (Renderer r in lods[i].renderers)
                        {
                            if (r == null || keep.Contains(r)) continue;
                            hiddenLower.Add(r);
                            if (!r.enabled) continue;
                            Undo.RecordObject(r, "Hide Lower LOD");
                            r.enabled = false;
                            lowerHidden++;
                        }
                    }
                    foreach (Renderer r in keep)
                    {
                        if (r.enabled) continue;
                        Undo.RecordObject(r, "Show LOD0");
                        r.enabled = true;
                        lod0Shown++;
                    }
                }

                if (!g.enabled) continue;
                Undo.RecordObject(g, "Disable Bathroom LODGroup");
                g.enabled = false;
                groups++;
            }

            const StaticEditorFlags occlusionFlags = StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic;
            int flagged = 0;
            foreach (Transform t in wing.GetComponentsInChildren<Transform>(true))
            {
                StaticEditorFlags f = GameObjectUtility.GetStaticEditorFlags(t.gameObject);
                if ((f & occlusionFlags) == 0) continue;
                Undo.RecordObject(t.gameObject, "Clear Occlusion Static");
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, f & ~occlusionFlags);
                flagged++;
            }

            int dynamicOcclusion = 0, sinks = 0, sinksShown = 0;
            foreach (Renderer r in wing.GetComponentsInChildren<Renderer>(true))
            {
                if (r.allowOcclusionWhenDynamic)
                {
                    Undo.RecordObject(r, "Disable Dynamic Occlusion");
                    r.allowOcclusionWhenDynamic = false;
                    dynamicOcclusion++;
                }
                if (r is SkinnedMeshRenderer skinned && !skinned.updateWhenOffscreen)
                {
                    Undo.RecordObject(skinned, "Skinned Bounds");
                    skinned.updateWhenOffscreen = true;
                }
                else if (r is MeshRenderer)
                {
                    r.ResetBounds();
                    r.ResetLocalBounds();
                }

                if (!IsUnder(r.transform, wing, SinkWords) || hiddenLower.Contains(r)) continue;
                sinks++;
                if (r.enabled) continue;
                Undo.RecordObject(r, "Show Sink");
                r.enabled = true;
                sinksShown++;
            }

            string occlusionData = "";
            if (StaticOcclusionCulling.umbraDataSize > 0)
            {
                StaticOcclusionCulling.Clear();
                occlusionData = "; ölçek öncesinden kalan baked occlusion verisi temizlendi";
            }

            return groups + " LODGroup kapatıldı (" + lowerHidden + " alt LOD gizlendi, " + lod0Shown + " LOD0 açıldı), " +
                   flagged + " objede Occludee/Occluder Static temizlendi, " + dynamicOcclusion + " Renderer dinamik occlusion dışı; lavabo Renderer: " +
                   sinks + (sinksShown > 0 ? " (" + sinksShown + " kapalıydı → açıldı)" : "") + occlusionData;
        }

        /// <summary>t ya da root'a kadarki üst objelerinden birinin adı words'ten birini içeriyor mu?</summary>
        private static bool IsUnder(Transform t, Transform root, string[] words)
        {
            for (Transform p = t; p != null && p != root; p = p.parent)
            {
                if (ContainsAny(p.name.ToLowerInvariant(), words)) return true;
            }
            return false;
        }

        // ================================================================ Çalışma odası: minyatür maket pistinden kalkış

        private const string LibraryWing = "Wing_Library";
        private const string RunwayName = "Airfix_LibraryRunway";
        private const float RunwayMaxLength = 20f;
        private const float RunwayMinLength = 11f;      // 0 → 27 km/h, 5 m/s² ile ≈ 5.6 birim + gövde boyu + pay
        private const float RunwayWidth = 5f;
        private const float RunwayThickness = 0.12f;
        private const float PlaneBottomOffset = 0.6f;   // CreatePlaneBody collider'ı: merkez −0.15, yükseklik 0.9 → alt yüz −0.6
        private const float PlaneHalfSpan = 1.8f;
        private const float RunwayTakeoffSpeed = 7.5f;  // m/s ≈ 27 km/h
        private const float RunwayGroundAcceleration = 5f;

        private struct RunwayPlan
        {
            public Vector3 Start;   // pistin başlangıç kenarı ortası (yüzey kotunda)
            public Vector3 Dir;     // kalkış yönü (yatay, kapıya doğru)
            public float Length, Width, Score;
            public string Where;
        }

        /// <summary>
        /// Wing_Library'de (çalışma odası) minyatür maket pisti kurar ve oyuncuyu üzerine taşır:
        ///  • Yer: yalnızca odanın açık zemini (2.5 birimlik ızgara). Pist açık kapıya (ana salona çıkış) doğru uzanır; pistin
        ///    iki yanı ve arkasındaki takip kamerası alanı saksı, mobilya, kitaplık ve duvarlardan ≥ 4.5 birim (sığmazsa 4) uzak
        ///    olmalı — collider'lı objeler fizik kutusuyla, collider'sız saksı/bitki görsel sınırla denetlenir; kameradan uçağa
        ///    görüş açık, pist sonu açık (≥ 8 birim) olmalı; kapı pist sonundan görünüyorsa büyük öncelik.
        ///  • Görsel: karton taban (BoxCollider = tekerlek yüzeyi), koyu boyalı şerit, kesikli orta çizgi, eşik çizgileri,
        ///    kenar çizgileri, yan kenarlarda sıcak beyaz, başta yeşil, sonda kırmızı ışıklı (emissive, gerçek ışık yok) lambalar.
        ///  • Oyuncu: pist başında tekerlekleri üzerinde, kapıya bakar; _startOnGround = true (hız 0), kalkış hızı ≈ 27 km/h,
        ///    yerde hızlanma 5 m/s². Yeniden doğuş da pistte olur. Kamera uçağın arkasına alınır.
        /// Tekrar çalıştırmak eski pisti silip yeniden kurar.
        /// </summary>
        private static string BuildLibraryRunway(Scene scene)
        {
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform library = wingsGo != null ? wingsGo.transform.Find(LibraryWing) : null;
            if (library == null || !TryGetCoreBounds(library, out Bounds core)) return LibraryWing + " yok — pist atlandı";
            GameObject playerGo = FindSceneRoot(scene, PlayerName);
            AircraftController aircraft = playerGo != null ? playerGo.GetComponent<AircraftController>() : null;
            if (aircraft == null) return PlayerName + " yok — pist atlandı";

            Transform old = library.Find(RunwayName);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

            // Tarama sırasında oyuncu gövdesi (önceki çalıştırmadan pistte duruyor olabilir) ışınlara takılmasın
            Collider[] playerColliders = playerGo.GetComponentsInChildren<Collider>(false);
            var wasEnabled = new bool[playerColliders.Length];
            for (int i = 0; i < playerColliders.Length; i++)
            {
                wasEnabled[i] = playerColliders[i].enabled;
                playerColliders[i].enabled = false;
            }
            Physics.SyncTransforms();
            try
            {
                return BuildLibraryRunway(scene, library, wingsGo.transform, core, playerGo, aircraft);
            }
            finally
            {
                for (int i = 0; i < playerColliders.Length; i++) playerColliders[i].enabled = wasEnabled[i];
            }
        }

        private static string BuildLibraryRunway(Scene scene, Transform library, Transform wingsRoot, Bounds core, GameObject playerGo, AircraftController aircraft)
        {

            // Kapı ağzı (zemin kotunda): pist buna doğru uzanır, kalkınca doğrudan kapıdan çıkılır
            Vector3 door;
            float floorY;
            if (TryGetEntrance(library, wingsRoot.Find(LibraryWing + "_ExitSeal"), out Entrance e))
            {
                door = EntrancePoint(e, e.WingFace, e.Pass, e.Floor);
                floorY = e.Floor;
            }
            else
            {
                GameObject hinge = FindDeepNamed(scene, LibraryWing + "_DoorHinge");
                if (hinge != null && TryGetRendererBounds(hinge.transform, out Bounds hb))
                {
                    door = new Vector3(hb.center.x, hb.min.y, hb.center.z);
                    floorY = hb.min.y;
                }
                else
                {
                    door = new Vector3(core.center.x, core.min.y, core.center.z);
                    floorY = core.min.y;
                }
            }

            bool found = false;
            RunwayPlan best = default;

            // Yalnızca odanın açık ZEMİNİ (masa üstü yok): pist + iki yanı + arkadaki kamera alanı mobilya, kitaplık, saksı ve
            // duvarlardan ≥ 4.5 birim uzak olmalı. Collider'ı olmayan küçük eşyalar (saksı, vazo) için görsel sınırlar da denetlenir.
            List<Bounds> obstacles = CollectRunwayObstacles(scene, core, floorY, playerGo);
            float[] lengths = { RunwayMaxLength, 16f, 13f, RunwayMinLength };
            float[] clearances = { RunwayClearance, RunwayMinClearance };   // önce 4.5, olmazsa 4 birim
            const float step = 2.5f;
            float usedClearance = 0f;
            for (int pass = 0; pass < clearances.Length && !found; pass++)
            {
                usedClearance = clearances[pass];
                for (float x = core.min.x + 3f; x <= core.max.x - 3f; x += step)
                {
                    for (float z = core.min.z + 3f; z <= core.max.z - 3f; z += step)
                    {
                        if (!RaycastSolid(new Vector3(x, floorY + 6f, z), Vector3.down, 12f, out RaycastHit hit)) continue;
                        if (Mathf.Abs(hit.point.y - floorY) > 1.5f || hit.normal.y < 0.95f) continue;
                        Vector3 dir = Vector3.ProjectOnPlane(door - hit.point, Vector3.up);
                        if (dir.sqrMagnitude < 1f) continue;
                        dir.Normalize();
                        foreach (float length in lengths)
                        {
                            if (TryRunway(hit.point, dir, length, RunwayWidth, usedClearance, "açık zemin", door, obstacles, floorY, ref best, ref found)) break;
                        }
                    }
                }
            }

            if (!found) return "çalışma odasında pist için yeterince uzun, düz ve çevresi (≥ " + RunwayMinClearance + " birim) boş zemin bulunamadı — oyuncu yerinde bırakıldı";
            best.Where += ", çevre boşluğu ≥ " + usedClearance.ToString("0.#") + " birim";

            Transform runway = BuildRunwayVisual(library, best);

            // Oyuncu: pist başında, tekerlekleri üzerinde, hız 0
            Quaternion facing = Quaternion.LookRotation(best.Dir, Vector3.up);
            float surfaceTop = runway.Find(AirfieldChildName) != null ? AirfieldSurface + 0.01f : RunwayThickness;
            Vector3 planePos = best.Start + best.Dir * RunwayPlaneOffset + Vector3.up * (surfaceTop + PlaneBottomOffset + 0.02f);
            Undo.RecordObject(playerGo.transform, "Move Player To Runway");
            playerGo.transform.SetPositionAndRotation(planePos, facing);

            var so = new SerializedObject(aircraft);
            SetBool(so, "_startOnGround", true);
            SetFloat(so, "_takeoffSpeed", RunwayTakeoffSpeed);
            SetFloat(so, "_groundAcceleration", RunwayGroundAcceleration);
            so.ApplyModifiedProperties();

            int cameras = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (ChaseCameraController chase in root.GetComponentsInChildren<ChaseCameraController>(true))
                {
                    Undo.RecordObject(chase.transform, "Position Chase Camera");
                    chase.transform.position = playerGo.transform.TransformPoint(new Vector3(0f, RunwayCameraUp, -RunwayCameraBack));
                    chase.transform.LookAt(planePos + best.Dir * 6f);
                    cameras++;
                }
            }

            return "pist " + best.Where + ", " + best.Length.ToString("0") + "×" + best.Width.ToString("0.#") + " birim ('" + runway.name +
                   "'); oyuncu pist başında (hız 0, kalkış ≈ " + (RunwayTakeoffSpeed * 3.6f).ToString("0") + " km/h)" +
                   (cameras > 0 ? ", kamera arkasına alındı" : "");
        }

        private const float RunwayClearance = 4.5f;      // pist kenarları / kamera alanı ile saksı, mobilya, duvar arası mesafe
        private const float RunwayMinClearance = 4f;     // 4.5 sığmazsa (küçük oda) en az bu kadar
        private const float RunwayPlaneOffset = 2.6f;    // uçak pist başından bu kadar ileride durur
        private const float RunwayCameraBack = 7.5f;     // ChaseCameraController._offset.z (uçağın arkası)
        private const float RunwayCameraUp = 2.2f;
        private const float RunwayClearHeight = 7f;      // zemin üstünde denetlenen yükseklik (uçak + kamera)
        private const float RunwayMinFloorClear = 0.35f; // bunun altı (halı, kilim, süpürgelik payı) engel sayılmaz

        /// <summary>
        /// Çalışma odası çevresindeki görünür mesh sınırları (collider'ı olmayan saksı, vazo, bitki dahil). Zemin/tavan, oda
        /// kabuğu (odanın çoğunu kaplayan tek mesh), oyuncu ve Rigidbody'li birimler hariç.
        /// </summary>
        private static List<Bounds> CollectRunwayObstacles(Scene scene, Bounds core, float floorY, GameObject playerGo)
        {
            var list = new List<Bounds>();
            Bounds area = core;
            area.Expand(new Vector3(20f, 0f, 20f));
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root == playerGo) continue;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                    if (r.GetComponentInParent<Rigidbody>() != null) continue;
                    // Collider'lı mesh'ler (duvar, kitaplık, masa) fizik kutusu testiyle üçgen hassasiyetinde denetlenir; burada
                    // yalnızca collider'ı olmayanlar (saksı, bitki yaprakları, küçük süs) görsel sınırla eklenir
                    if (r.GetComponent<Collider>() != null || r.GetComponentInChildren<Collider>() != null) continue;
                    Bounds b = r.bounds;
                    if (!b.Intersects(area)) continue;
                    if (b.max.y < floorY + RunwayMinFloorClear || b.min.y > floorY + RunwayClearHeight) continue;
                    if (b.size.x > core.size.x * 0.7f && b.size.z > core.size.z * 0.7f) continue;   // oda kabuğu / zemin / tavan
                    list.Add(b);
                }
            }
            return list;
        }

        /// <summary>
        /// Aday pisti doğrular ve en iyi plandan iyiyse kaydeder: düzlük; pistin üstü ve RunwayClearance kadar iki yanı ile
        /// arkasındaki kamera alanı hem collider (duvar, mobilya) hem görsel sınır (collider'sız saksı) açısından boş; kamera
        /// noktasından uçağa görüş açık; pist sonu açık. Kapı pist sonundan görünüyorsa büyük öncelik.
        /// </summary>
        private static bool TryRunway(Vector3 start, Vector3 dir, float length, float width, float clearance, string where, Vector3 door,
            List<Bounds> obstacles, float floorY, ref RunwayPlan best, ref bool found)
        {
            float surfaceY = start.y;
            Vector3 right = Vector3.Cross(Vector3.up, dir);

            // Düz ve aynı kotta: boyuna 6 × enine 3 örnek
            for (int i = 0; i <= 5; i++)
            {
                for (int j = -1; j <= 1; j++)
                {
                    Vector3 p = start + dir * (length * i / 5f) + right * (j * PlaneHalfSpan);
                    if (!RaycastSolid(new Vector3(p.x, surfaceY + 1.5f, p.z), Vector3.down, 3f, out RaycastHit h)) return false;
                    if (Mathf.Abs(h.point.y - surfaceY) > 0.3f || h.normal.y < 0.9f) return false;
                }
            }

            // Boşluk bölgesi (pist yerel ekseni): boyuna [−arka, L], enine ±(W/2 + pay); arka = kamera + pay
            float back = RunwayCameraBack - RunwayPlaneOffset + clearance;
            float half = width * 0.5f + clearance;
            float bottom = floorY + RunwayMinFloorClear;
            Vector3 zoneCenter = start + dir * ((length - back) * 0.5f);
            zoneCenter.y = (bottom + floorY + RunwayClearHeight) * 0.5f;
            Vector3 zoneHalf = new Vector3(half, (RunwayClearHeight - RunwayMinFloorClear) * 0.5f, (length + back) * 0.5f);
            foreach (Collider c in Physics.OverlapBox(zoneCenter, zoneHalf, Quaternion.LookRotation(dir), ~0, QueryTriggerInteraction.Ignore))
            {
                if (c.attachedRigidbody == null) return false;   // duvar, mobilya, saksı (birimler/oyuncu yok sayılır)
            }
            for (int k = 0; k < obstacles.Count; k++)
            {
                if (OverlapsZone(obstacles[k], start, dir, right, -back, length, half)) return false;
            }

            // Kameranın başlangıç noktasından uçağa görüş açık
            Vector3 planePos = start + dir * RunwayPlaneOffset + Vector3.up * 1f;
            Vector3 cameraPos = planePos - dir * RunwayCameraBack + Vector3.up * RunwayCameraUp;
            if (Physics.Linecast(cameraPos, planePos, ~0, QueryTriggerInteraction.Ignore)) return false;

            // Pist sonu açık olmalı; kapı (ana salona çıkış) görünüyorsa büyük öncelik
            Vector3 end = start + dir * length + Vector3.up * 2.5f;
            float ahead = RaycastSolid(end, dir, 80f, out RaycastHit wall) ? wall.distance : 80f;
            if (ahead < 8f) return false;
            Vector3 doorAim = door + Vector3.up * 8f;
            float doorDistance = Vector3.Distance(end, doorAim);
            bool doorVisible = doorDistance < 3f || !RaycastSolid(end, (doorAim - end) / doorDistance, doorDistance - 3f, out _);

            float score = Mathf.Min(ahead, 60f) + length * 2f + (doorVisible ? 200f : 0f);
            if (!found || score > best.Score)
            {
                best = new RunwayPlan { Start = start, Dir = dir, Length = length, Width = width, Score = score, Where = where };
                found = true;
            }
            return true;
        }

        /// <summary>Dünya AABB'sinin 8 köşesi pist yerel eksenlerine izdüşürülür; boşluk dikdörtgeniyle kesişiyor mu.</summary>
        private static bool OverlapsZone(Bounds b, Vector3 start, Vector3 dir, Vector3 right, float aMin, float aMax, float half)
        {
            float minA = float.MaxValue, maxA = float.MinValue, minL = float.MaxValue, maxL = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, start.y, (i & 2) == 0 ? b.min.z : b.max.z) - start;
                float a = Vector3.Dot(corner, dir), l = Vector3.Dot(corner, right);
                if (a < minA) minA = a;
                if (a > maxA) maxA = a;
                if (l < minL) minL = l;
                if (l > maxL) maxL = l;
            }
            return maxA > aMin && minA < aMax && maxL > -half && minL < half;
        }

        /// <summary>Pist görseli (yerel: z = pist boyunca 0…L, x = enine, y = yüzeyden yukarı). Yalnızca taban collider'lıdır.</summary>
        private static Transform BuildRunwayVisual(Transform library, RunwayPlan plan)
        {
            Material board = GetOrCreateMaterial(MaterialFolder, "Runway_Cardboard", new Color(0.62f, 0.47f, 0.3f), LitShader, 0.1f);
            Material strip = GetOrCreateMaterial(MaterialFolder, "Runway_Strip", new Color(0.2f, 0.21f, 0.22f), LitShader, 0.15f);
            Material paint = GetOrCreateMaterial(MaterialFolder, "Runway_Paint", new Color(0.95f, 0.94f, 0.88f), LitShader, 0.2f);
            Material lampBase = GetOrCreateMaterial(MaterialFolder, "Runway_LampBase", new Color(0.12f, 0.12f, 0.12f), LitShader, 0.4f);
            Material lampWhite = GetOrCreateEmissiveMaterial(MaterialFolder, "Runway_LampWhite", new Color(1f, 0.9f, 0.65f), 3f);
            Material lampGreen = GetOrCreateEmissiveMaterial(MaterialFolder, "Runway_LampGreen", new Color(0.2f, 1f, 0.35f), 3f);
            Material lampRed = GetOrCreateEmissiveMaterial(MaterialFolder, "Runway_LampRed", new Color(1f, 0.15f, 0.1f), 3f);

            var rootGo = new GameObject(RunwayName);
            Undo.RegisterCreatedObjectUndo(rootGo, "Create Library Runway");
            Transform root = rootGo.transform;
            root.SetParent(library, false);
            root.SetPositionAndRotation(plan.Start, Quaternion.LookRotation(plan.Dir, Vector3.up));
            Vector3 ls = library.lossyScale;
            root.localScale = new Vector3(1f / Mathf.Abs(ls.x), 1f / Mathf.Abs(ls.y), 1f / Mathf.Abs(ls.z));   // dünya ölçeği 1

            // Blender maket hava üssü (pist + hangar + kule + rüzgâr tulumu) varsa ve pist 20 birimse onu kullan
            if (plan.Length >= AirfieldLength - 0.01f && PopulateAirfield(root)) return root;

            float L = plan.Length, W = plan.Width, T = RunwayThickness;
            float paintY = T + 0.026f;

            Transform boardPart = Part(root, PrimitiveType.Cube, "Board", new Vector3(0f, T * 0.5f, L * 0.5f), Vector3.zero, new Vector3(W + 0.8f, T, L + 0.8f), board, false);
            boardPart.gameObject.AddComponent<BoxCollider>();   // tekerlek yüzeyi
            Part(root, PrimitiveType.Cube, "Strip", new Vector3(0f, T + 0.01f, L * 0.5f), Vector3.zero, new Vector3(W, 0.02f, L), strip, false);

            // Kesikli orta çizgi + kenar çizgileri
            for (float z = 2.6f; z <= L - 2.6f; z += 2f)
            {
                Part(root, PrimitiveType.Cube, "CenterDash", new Vector3(0f, paintY, z), Vector3.zero, new Vector3(0.16f, 0.012f, 1f), paint, false);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                Part(root, PrimitiveType.Cube, "EdgeLine", new Vector3(s * (W * 0.5f - 0.15f), paintY, L * 0.5f), Vector3.zero, new Vector3(0.08f, 0.012f, L), paint, false);
            }

            // Eşik çizgileri (iki uçta, "piyano tuşları")
            for (int k = 0; k < 6; k++)
            {
                float x = -W * 0.5f + 0.5f + k * (W - 1f) / 5f;
                Part(root, PrimitiveType.Cube, "Threshold", new Vector3(x, paintY, 0.9f), Vector3.zero, new Vector3(0.3f, 0.012f, 1.2f), paint, false);
                Part(root, PrimitiveType.Cube, "Threshold", new Vector3(x, paintY, L - 0.9f), Vector3.zero, new Vector3(0.3f, 0.012f, 1.2f), paint, false);
            }

            // Kenar ışıkları: yanlarda sıcak beyaz, başta yeşil, sonda kırmızı
            int rows = Mathf.Max(2, Mathf.RoundToInt(L / 2f) + 1);
            for (int i = 0; i < rows; i++)
            {
                float z = L * i / (rows - 1);
                Material lamp = i == 0 ? lampGreen : i == rows - 1 ? lampRed : lampWhite;
                for (int s = -1; s <= 1; s += 2) RunwayLamp(root, new Vector3(s * (W * 0.5f + 0.25f), T, z), lamp, lampBase);
            }
            for (int k = 1; k <= 3; k++)
            {
                float x = -W * 0.5f + k * W / 4f;
                RunwayLamp(root, new Vector3(x, T, -0.25f), lampGreen, lampBase);
                RunwayLamp(root, new Vector3(x, T, L + 0.25f), lampRed, lampBase);
            }

            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
            }
            return root;
        }

        private static void RunwayLamp(Transform root, Vector3 local, Material bulb, Material lampBase)
        {
            Part(root, PrimitiveType.Cylinder, "LampBase", local + new Vector3(0f, 0.04f, 0f), Vector3.zero, new Vector3(0.22f, 0.04f, 0.22f), lampBase, false);
            Part(root, PrimitiveType.Sphere, "Lamp", local + new Vector3(0f, 0.16f, 0f), Vector3.zero, new Vector3(0.2f, 0.2f, 0.2f), bulb, false);
        }

        private const string LibraryInnerSwitchSuffix = "_Switch_Inner";
        private const float SwitchAimHeight = 12f;     // zeminden: pistten kalkan uçağın uçuş yüksekliği (≈ 1.2 m)

        /// <summary>
        /// Çalışma odası kapısı ve anahtarları:
        ///  • Kapı oyun başında KAPALI (_startOpen = false): oyuncu pistten kalkınca içerideki anahtarı vurup çıkar.
        ///  • Dış (konak tarafı) anahtar onarılır: katman Default, alt objelerdeki fazladan collider'lar silinir, duvar yüzeyine
        ///    yeniden oturtulur (duvarın içine gömülüyse mermi önce duvara çarpıyordu). Katı BoxCollider'ı çalışma anında kurulur.
        ///  • Birebir kopyası odanın İÇ duvarına, kapının yanına (menteşeden uzak tarafa), zeminden ≈ 12 birim yükseğe, odaya
        ///    bakacak şekilde konur; _master = dış anahtar. Hangisi vurulursa kapı açılır/kapanır, iki ışık birlikte güncellenir.
        /// Tekrar çalıştırmak iç kopyayı silip yeniden kurar.
        /// </summary>
        private static string SetupLibrarySwitches(Scene scene)
        {
            GameObject switchesGo = FindSceneRoot(scene, SwitchesRootName);
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform switchesRoot = switchesGo != null ? switchesGo.transform : null;
            Transform library = wingsGo != null ? wingsGo.transform.Find(LibraryWing) : null;
            if (switchesRoot == null || library == null) return SwitchesRootName + " / " + LibraryWing + " yok — önce oyun sistemlerini kurun";

            DoorSwitchTarget outer = null;
            Transform oldInner = switchesRoot.Find(LibraryWing + LibraryInnerSwitchSuffix);
            if (oldInner != null) Undo.DestroyObjectImmediate(oldInner.gameObject);
            foreach (DoorSwitchTarget sw in switchesRoot.GetComponentsInChildren<DoorSwitchTarget>(true))
            {
                var so = new SerializedObject(sw);
                var door = so.FindProperty("_door").objectReferenceValue as Transform;
                if (sw.name.Contains(LibraryWing) || (door != null && door.name.Contains(LibraryWing))) { outer = sw; break; }
            }
            if (outer == null) return "çalışma odası kapı anahtarı bulunamadı — önce oyun sistemlerini kurun";

            // Dış anahtar: kapalı başlat + onar
            var outerSo = new SerializedObject(outer);
            SetBool(outerSo, "_startOpen", false);
            SetObject(outerSo, "_master", null);
            outerSo.ApplyModifiedProperties();
            string repair = RepairSwitch(outer.gameObject, library);
            Physics.SyncTransforms();

            // İç kopya: kapı ağzının oda tarafındaki duvar
            if (!TryGetEntrance(library, wingsGo.transform.Find(LibraryWing + "_ExitSeal"), out Entrance e))
            {
                return "kapı başlangıçta kapalı, dış anahtar " + repair + "; giriş bulunamadı — iç anahtar konamadı";
            }
            Transform hinge = outerSo.FindProperty("_door").objectReferenceValue as Transform;
            if (!TryFindInnerSwitchSpot(library, e, hinge, out Vector3 pos, out Vector3 facing, out string where))
            {
                return "kapı başlangıçta kapalı, dış anahtar " + repair + "; iç duvarda uygun yer bulunamadı — iç anahtar konamadı";
            }

            var innerGo = new GameObject(LibraryWing + LibraryInnerSwitchSuffix);
            Undo.RegisterCreatedObjectUndo(innerGo, "Create Inner Library Switch");
            innerGo.transform.SetParent(switchesRoot, false);
            innerGo.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(facing, Vector3.up));
            innerGo.layer = 0;
            var inner = innerGo.AddComponent<DoorSwitchTarget>();
            EditorUtility.CopySerialized(outer, inner);   // birebir aynı görünüm / mesajlar
            var innerSo = new SerializedObject(inner);
            SetObject(innerSo, "_door", null);            // kapıyı yalnızca dış (ana) anahtar sürer
            SetObject(innerSo, "_master", outer);
            SetBool(innerSo, "_hasClosedPose", false);
            SetBool(innerSo, "_startOpen", false);
            innerSo.ApplyModifiedPropertiesWithoutUndo();

            return "kapı başlangıçta KAPALI; dış anahtar " + repair + "; iç anahtar " + where + " (iki anahtar senkron aç/kapa)";
        }

        /// <summary>Anahtar objesi: Default katman, çocuklarda collider yok, duvar yüzeyinin 5 cm önünde.</summary>
        private static string RepairSwitch(GameObject go, Transform library)
        {
            Undo.RecordObject(go, "Repair Switch");
            go.layer = 0;
            go.tag = "Untagged";
            int removed = 0;
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            {
                if (c.gameObject == go) continue;
                Undo.DestroyObjectImmediate(c);
                removed++;
            }
            BoxCollider own = go.GetComponent<BoxCollider>();
            if (own != null) Undo.DestroyObjectImmediate(own);   // çalışma anında doğru boyutta yeniden kurulur

            Transform t = go.transform;
            Vector3 facing = t.forward;
            string seat = "duvar yüzeyi bulunamadı (yerinde)";
            if (RaycastSolid(t.position + facing * 8f, -facing, 12f, out RaycastHit wall) && !wall.collider.transform.IsChildOf(library) &&
                Vector3.Dot(wall.normal, facing) > 0.6f)
            {
                Undo.RecordObject(t, "Seat Switch On Wall");
                t.position = wall.point + facing * 0.05f;
                seat = "duvar yüzeyine oturtuldu";
            }
            return "onarıldı (Default katman, " + removed + " fazla collider silindi, " + seat + ")";
        }

        /// <summary>
        /// Odanın içinden kapı duvarına doğru ışın: kapı ağzının iki yanında (önce menteşeden uzak taraf), 4–12 birim yana,
        /// zeminden ≈ 12 birim yükseklikte, odaya ait düz bir duvar yüzü arar. Önünde 6 birim boşluk olmalı (nişan alınabilsin).
        /// </summary>
        private static bool TryFindInnerSwitchSpot(Transform library, Entrance e, Transform hinge, out Vector3 pos, out Vector3 facing, out string where)
        {
            pos = default;
            where = null;
            facing = (e.AlongX ? Vector3.right : Vector3.forward) * e.Sign;   // konaktan odaya = odanın içine bakar
            float hw = e.HalfWidth;

            float hingeSide = 1f;
            if (hinge != null)
            {
                Vector3 lateral = e.AlongX ? Vector3.forward : Vector3.right;
                Vector3 doorCenter = EntrancePoint(e, e.WingFace, e.Pass, e.Floor);
                hingeSide = Vector3.Dot(hinge.position - doorCenter, lateral) >= 0f ? 1f : -1f;
            }

            float[] offsets = { 4f, 6f, 8f, 12f };
            float[] heights = { SwitchAimHeight, SwitchAimHeight + 4f, SwitchAimHeight - 3f };
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -hingeSide : hingeSide;   // önce menteşeden uzak taraf (açık kanat anahtarı örtmesin)
                foreach (float h in heights)
                {
                    foreach (float off in offsets)
                    {
                        Vector3 origin = EntrancePoint(e, e.WingFace + e.Sign * 30f, e.Pass + s * (hw + off), e.Floor + h);
                        if (!RaycastSolid(origin, -facing, 40f, out RaycastHit hit)) continue;
                        if (!hit.collider.transform.IsChildOf(library) || Vector3.Dot(hit.normal, facing) < 0.8f) continue;
                        float fromDoorPlane = Mathf.Abs(Vector3.Dot(hit.point - EntrancePoint(e, e.WingFace, e.Pass, e.Floor), facing));
                        if (fromDoorPlane > 6f) continue;   // kapı duvarı değil (önündeki mobilya)
                        Vector3 p = hit.point + facing * 0.05f;
                        if (Physics.CheckBox(p + facing * 3.5f, new Vector3(2f, 2f, 3f), Quaternion.LookRotation(facing), ~0, QueryTriggerInteraction.Ignore)) continue;
                        pos = p;
                        where = "iç duvarda, kapının " + (s == -hingeSide ? "kol (serbest kenar)" : "menteşe") + " tarafında, " + off.ToString("0") +
                                " birim yanda, zeminden " + h.ToString("0") + " birim";
                        return true;
                    }
                }
            }
            return false;
        }

        // ================================================================ Sabit ganimet kutuları kaldırılır

        /// <summary>
        /// Sahnede kendiliğinden duran (zemin, masa, avize altı, merdiven, küvet, kitaplık önü, yakıt) ve periyodik yeniden
        /// doğan TÜM AirfixPickup objelerini ve Airfix_Pickups kökünü siler: ganimet yalnızca kırılan eşyalardan çıkar.
        /// (Çalışma anında da sahneye gömülü kutu kendini yok eder; bkz. AirfixPickup.)
        /// </summary>
        private static string RemoveScenePickups(Scene scene)
        {
            int removed = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (AirfixPickup p in root.GetComponentsInChildren<AirfixPickup>(true))
                {
                    if (p == null) continue;
                    Undo.DestroyObjectImmediate(p.gameObject);
                    removed++;
                }
            }
            GameObject pickupsRoot = FindSceneRoot(scene, PickupsRootName);
            if (pickupsRoot != null) Undo.DestroyObjectImmediate(pickupsRoot);
            return removed + " sabit kutu silindi (ganimet yalnızca kırılan eşyalardan)";
        }

        // ================================================================ Kırılabilir seramikler (Ancient Pots + Mugs, Bowls and Plates)

        private const string CeramicsRootName = "Airfix_Ceramics";
        private const string AncientPotsFolder = "Assets/Ancient Pots";
        private const string MugsPackFolder = "Assets/Mugs, Bowls and Plates";
        private const int TablewareMansionGroups = 12;      // konak: masa/sehpa başına bir grup (2–4 parça)
        private const int TablewareWingGroups = 3;
        private const int TablewarePerGroupMax = 4;
        private const int PotsMansionCount = 18;            // zemin kat + üst kat koridorları
        private const int PotsPerWing = 4;
        private const float TableMinRise = 3.5f;            // 35 cm (sehpa) … 1.1 m (yemek masası / çalışma masası)
        private const float TableMaxRise = 11f;
        private const float TableMinHeadroom = 12f;         // üstünde raf/kitaplık katı varsa (iç raf) yüzey reddedilir
        private const float TableGroupSpacing = 10f;
        private const float PotSpacing = 10f;
        private const float PotWallReach = 16f;             // zemin örneğinden en yakın duvara bu mesafeye kadar kaydırılır
        private const float PotWallGap = 0.35f;
        private const float PotFrontClear = 14f;            // önü açık olmalı (kapı aralığına/dar geçide konmaz)
        private const float CeramicPlayerClearance = 18f;
        private const float CeramicRunwayClearance = 10f;
        private const float SeatTolerance = 0.15f;          // taban ile yüzey arası izin verilen en büyük fark (boşluk yok)

        private enum CeramicKind { Pot, Plate, Bowl, Mug }

        // Hedef en büyük boyut (birim; 1 m = 10) — maket ölçeği: konağın gerçek ölçüsüne göre (tabak ≈ 27 cm, kupa ≈ 12 cm,
        // yer vazosu 50–75 cm). İnce parçaların collider'ı FitSolidBox'ta en az 0.8 birim (mermi ıskalamaz).
        private static readonly Vector2[] CeramicSize = { new Vector2(5f, 7.5f), new Vector2(2.5f, 3f), new Vector2(1.7f, 2.2f), new Vector2(1.15f, 1.45f) };
        private static readonly float[] CeramicHealth = { 16f, 8f, 8f, 6f };
        private static readonly Color[] CeramicShardColor =
        {
            new Color(0.66f, 0.4f, 0.24f),    // pişmiş toprak çömlek
            new Color(0.93f, 0.92f, 0.88f),   // porselen tabak
            new Color(0.9f, 0.88f, 0.82f),    // kase
            new Color(0.88f, 0.86f, 0.8f)     // kupa
        };

        // Tabak/kase/kupa yalnızca bu adları taşıyan mobilyanın üstüne (masa, yemek masası, sehpa, çalışma masası)
        private static readonly string[] TableWords = { "table", "desk", "masa", "sehpa", "coffee", "teapoy" };
        // Kitaplık, raf, dolap, tırabzan, merdiven, pencere eşiği vb. asla (adı "table" içerse bile: "bookcase_table").
        // NameHas 4 üst kademeye bakar: "floor", "wall", "bed" gibi oda/klasör adlarında geçen kelimeler bilinçli olarak yok.
        private static readonly string[] TableExcludeWords =
        {
            "book", "shelf", "case", "cabinet", "cupboard", "wardrobe", "rail", "banister", "baluster", "balust", "newel", "stair",
            "window", "sill", "chair", "sofa", "couch", "lamp", "piano", "mantel", "fireplace", "bedframe", "headboard",
            "kitap", "raf", "dolap", "korkuluk", "merdiven", "pencere", "plane", "runway", "pickup", "soldier", "tank"
        };
        private static readonly string[] PotFloorExcludeWords = { "stair", "step", "rug_runner", "runway", "bath", "tub", "shower", "merdiven" };
        private static readonly string[] HearthWords = { "fireplace", "hearth", "mantel", "chimney", "somine", "şömine" };
        private static readonly string[] DoorWords = { "door", "kapi", "kapı", "gate" };

        private struct CeramicSource
        {
            public GameObject Prefab;
            public CeramicKind Kind;
        }

        private struct PotSpot
        {
            public Vector3 Point;
            public float Yaw;
            public float Score;
        }

        /// <summary>
        /// 1) Ancient Pots ve Mugs, Bowls and Plates paketlerindeki materyalleri URP Lit'e çevirir.
        /// 2) Airfix_Ceramics'i tamamen silip yeniden kurar: eski sürümün havada asılı kalan, tırabzan üstüne veya kitaplık
        ///    içine sıkışan tüm parçaları temizlenir.
        /// 3) Tabak, kase, kupa: YALNIZCA adı masa/sehpa olan, görünür mesh'i yüzeyle aynı kotta biten, üstü açık (iç raf değil)
        ///    yüzeylere; ışınla bulunan tam yüzey yüksekliğine oturtulur, masa başına 2–4 parçalık doğal gruplar (tabak + kase +
        ///    kupa) halinde. Her parçanın tabanı 5 noktadan ışınla doğrulanır (yüzeyle arasında boşluk yok, kenardan taşmıyor).
        /// 4) Vazo/antik testi: YALNIZCA zeminde (zemin kat, üst kat koridorları, ek odalar); en yakın duvarın dibine kaydırılır,
        ///    oda köşeleri ve şömine yanları öncelikli; önü açık olmayan (kapı aralığı, dar geçit), merdiven ve pist yakını reddedilir.
        ///    Taban ışınla tam zemine oturtulur.
        /// Her eşya: katı BoxCollider + BreakableProp (_preplaced). Sabit tohum: aynı yerleşim.
        /// </summary>
        private static string PlaceCeramics(Scene scene)
        {
            var notes = new List<string>();
            int converted = ThirdPartyMaterialConverter.ConvertFolders(new[] { AncientPotsFolder, MugsPackFolder }, notes);
            string matInfo = converted + " materyal URP Lit'e çevrildi";

            List<CeramicSource>[] sources = LoadCeramicSources();
            int kinds = 0;
            for (int i = 0; i < sources.Length; i++) if (sources[i].Count > 0) kinds++;
            if (kinds == 0) return matInfo + "; paket prefab/modeli bulunamadı — yerleştirme atlandı";

            GameObject old = FindSceneRoot(scene, CeramicsRootName);
            if (old != null) Undo.DestroyObjectImmediate(old);
            Physics.SyncTransforms();

            GameObject mansionGo = FindSceneRoot(scene, MansionRootName);
            if (mansionGo == null || !TryGetRendererBounds(mansionGo.transform, out Bounds mansionBounds)) return matInfo + "; " + MansionRootName + " yok — yerleştirme atlandı";

            var root = new GameObject(CeramicsRootName);
            Undo.RegisterCreatedObjectUndo(root, "Create Ceramics");
            SceneManager.MoveGameObjectToScene(root, scene);

            GameObject playerGo = FindSceneRoot(scene, PlayerName);
            var avoid = new List<Bounds>();
            if (playerGo != null) avoid.Add(new Bounds(playerGo.transform.position, Vector3.one * CeramicPlayerClearance * 2f));

            var rng = new System.Random(1578);
            var counts = new int[4];
            var takenTables = new List<Vector3>();
            var takenPots = new List<Vector3>();
            var usedSurfaces = new HashSet<Collider>();
            List<Bounds> hearths = CollectHearthBounds(scene);

            var report = new List<string>();
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            var wingRoots = new List<Transform>();
            if (wingsGo != null)
            {
                foreach (Transform wing in wingsGo.transform)
                {
                    if (!wing.name.StartsWith("Wing_", System.StringComparison.Ordinal) || IsWingAux(wing.name)) continue;
                    wingRoots.Add(wing);
                    Transform runway = wing.Find(RunwayName);
                    if (runway != null && TryGetRendererBounds(runway, out Bounds rb))
                    {
                        rb.Expand(new Vector3(CeramicRunwayClearance * 2f, 40f, CeramicRunwayClearance * 2f));
                        avoid.Add(rb);
                    }
                }
                foreach (Transform wing in wingRoots)
                {
                    if (!TryGetCoreBounds(wing, out Bounds core)) continue;
                    Survey ws = Survey.Run(core).Within(wing);
                    bool study = wing.name == LibraryWing;   // Hikaye Görev 1: tekno seviyesi için bolca kırılabilir
                    int t = PlaceTableware(ws.Tops, study ? TablewareWingGroups * 2 : TablewareWingGroups, root.transform, sources, rng, takenTables, usedSurfaces, counts, avoid, null);
                    int p = PlacePots(ws.Floors, study ? PotsPerWing * 2 : PotsPerWing, root.transform, sources, rng, takenPots, counts, avoid, hearths, null);
                    report.Add(wing.name + " " + t + "+" + p);
                }
            }

            Survey survey = Survey.Run(mansionBounds);
            int mt = PlaceTableware(survey.Tops, TablewareMansionGroups, root.transform, sources, rng, takenTables, usedSurfaces, counts, avoid, wingRoots);
            int mp = PlacePots(survey.Floors, PotsMansionCount, root.transform, sources, rng, takenPots, counts, avoid, hearths, wingRoots);
            report.Insert(0, "konak " + mt + "+" + mp);

            int total = counts[0] + counts[1] + counts[2] + counts[3];
            return matInfo + "; eski seramikler temizlendi; " + total + " kırılabilir eşya (" + counts[0] + " vazo/testi zeminde, " + counts[1] + " tabak, " +
                   counts[2] + " kase, " + counts[3] + " kupa masa/sehpa üstünde) → " + string.Join(", ", report) + " (masa parçası+vazo)";
        }

        /// <summary>Paketlerdeki prefab'lar (yoksa modeller) türe göre: pot_* → çömlek, plate* / bowl* / mug* → ilgili tür.</summary>
        private static List<CeramicSource>[] LoadCeramicSources()
        {
            var lists = new List<CeramicSource>[4];
            for (int i = 0; i < lists.Length; i++) lists[i] = new List<CeramicSource>();

            AddCeramicSources(AncientPotsFolder, "t:Prefab", "/URP/", lists);
            if (lists[(int)CeramicKind.Pot].Count == 0) AddCeramicSources(AncientPotsFolder, "t:Prefab", null, lists);
            if (lists[(int)CeramicKind.Pot].Count == 0) AddCeramicSources(AncientPotsFolder, "t:Model", null, lists);

            AddCeramicSources(MugsPackFolder, "t:Prefab", null, lists);
            if (lists[(int)CeramicKind.Mug].Count + lists[(int)CeramicKind.Bowl].Count + lists[(int)CeramicKind.Plate].Count == 0)
            {
                AddCeramicSources(MugsPackFolder, "t:Model", null, lists);
            }
            return lists;
        }

        private static void AddCeramicSources(string folder, string filter, string pathMustContain, List<CeramicSource>[] lists)
        {
            if (!AssetDatabase.IsValidFolder(folder)) return;
            var seen = new HashSet<string>();
            foreach (string guid in AssetDatabase.FindAssets(filter, new[] { folder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (pathMustContain != null && path.IndexOf(pathMustContain, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (filter == "t:Prefab" && path.IndexOf("/HDRP/", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null || go.GetComponentInChildren<Renderer>(true) == null) continue;
                string n = go.name.ToLowerInvariant();
                CeramicKind kind;
                if (n.Contains("plate")) kind = CeramicKind.Plate;
                else if (n.Contains("bowl")) kind = CeramicKind.Bowl;
                else if (n.Contains("mug") || n.Contains("cup")) kind = CeramicKind.Mug;
                else if (n.Contains("pot") || n.Contains("vase") || n.Contains("jar")) kind = CeramicKind.Pot;
                else continue;
                if (!seen.Add(n)) continue;   // aynı adlı prefab'ın ikinci kopyası (Built-In/URP) eklenmez
                lists[(int)kind].Add(new CeramicSource { Prefab = go, Kind = kind });
            }
        }

        private static bool InAvoid(Vector3 p, List<Bounds> avoid)
        {
            for (int i = 0; i < avoid.Count; i++)
            {
                Bounds b = avoid[i];
                if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z && p.y >= b.min.y - 5f && p.y <= b.max.y) return true;
            }
            return false;
        }

        private static bool UnderAny(Transform t, List<Transform> roots)
        {
            for (int i = 0; i < roots.Count; i++) if (t.IsChildOf(roots[i])) return true;
            return false;
        }

        // ---------------------------------------------------------------- Tabak / kase / kupa: masa ve sehpa üstleri

        /// <summary>
        /// Uygun masa yüzeyi: adı masa/sehpa (kitaplık, raf, tırabzan vb. değil), altındaki zeminden 35 cm–1.1 m, üstü açık
        /// (iç raf değil) ve yüzey kotunda biten GÖRÜNÜR bir mesh'i var (görünmez/şişkin collider'a konan eşya havada kalıyordu).
        /// </summary>
        private static bool IsTableSurface(TopSample s)
        {
            if (s.Collider == null) return false;
            Transform t = s.Collider.transform;
            if (!NameHas(t, TableWords) || NameHas(t, TableExcludeWords)) return false;
            if (s.Rise < TableMinRise || s.Rise > TableMaxRise || s.Headroom < TableMinHeadroom) return false;
            if (s.Collider.GetComponentInParent<BreakableProp>() != null || s.Collider.attachedRigidbody != null) return false;
            return HasVisibleTopAt(s.Collider, s.Point);
        }

        /// <summary>Collider'ın kendi/üst (en çok 2 kademe) objelerindeki bir renderer'ın üst yüzü bu noktada mı bitiyor?</summary>
        private static bool HasVisibleTopAt(Collider collider, Vector3 point)
        {
            Transform t = collider.transform;
            for (int depth = 0; t != null && depth < 3; depth++, t = t.parent)
            {
                foreach (Renderer r in t.GetComponents<Renderer>())
                {
                    if (!r.enabled || r is ParticleSystemRenderer) continue;
                    Bounds b = r.bounds;
                    if (point.x < b.min.x - 0.3f || point.x > b.max.x + 0.3f || point.z < b.min.z - 0.3f || point.z > b.max.z + 0.3f) continue;
                    if (Mathf.Abs(b.max.y - point.y) <= 1.2f) return true;
                }
                if (depth == 0)
                {
                    // Masa modeli alt parçalardan oluşuyorsa (üst tabla ayrı mesh) collider objesinin çocuklarına da bakılır
                    foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!r.enabled || r is ParticleSystemRenderer) continue;
                        Bounds b = r.bounds;
                        if (point.x < b.min.x - 0.3f || point.x > b.max.x + 0.3f || point.z < b.min.z - 0.3f || point.z > b.max.z + 0.3f) continue;
                        if (Mathf.Abs(b.max.y - point.y) <= 1.2f) return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Masa başına bir grup: merkezde tabak (ya da kase), çevresinde 2.6–4.2 birim aralıkla kase/kupa/ikinci tabak.
        /// Her parça aynı masa collider'ının düz kısmına oturmalı (kenardan taşmaz); masa başına en çok 4 parça.
        /// </summary>
        private static int PlaceTableware(List<TopSample> tops, int groupQuota, Transform root, List<CeramicSource>[] sources, System.Random rng,
            List<Vector3> taken, HashSet<Collider> usedSurfaces, int[] counts, List<Bounds> avoid, List<Transform> excludeRoots)
        {
            if (sources[(int)CeramicKind.Plate].Count + sources[(int)CeramicKind.Bowl].Count + sources[(int)CeramicKind.Mug].Count == 0) return 0;

            var candidates = new List<TopSample>();
            var keys = new List<float>();
            foreach (TopSample s in tops)
            {
                if (s.Collider == null || (excludeRoots != null && UnderAny(s.Collider.transform, excludeRoots))) continue;
                if (!IsTableSurface(s) || InAvoid(s.Point, avoid)) continue;
                candidates.Add(s);
                // Yemek masası / sehpa önce, sonra karışık
                keys.Add((NameHas(s.Collider.transform, KitchenDiningWords) ? 6f : 0f) + (float)rng.NextDouble() * 10f);
            }
            var order = new List<int>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++) order.Add(i);
            order.Sort((a, b) => keys[b].CompareTo(keys[a]));

            int groups = 0, pieces = 0;
            foreach (int idx in order)
            {
                if (groups >= groupQuota) break;
                TopSample s = candidates[idx];
                if (usedSurfaces.Contains(s.Collider) || !FarFromAll(s.Point, taken, TableGroupSpacing)) continue;

                CeramicKind first = PickKind(sources, rng.NextDouble() < 0.65 ? CeramicKind.Plate : CeramicKind.Bowl);
                if (!TryPlaceCeramic(root, s.Point, s.Collider, first, sources, rng, counts, out _)) continue;
                int inGroup = 1;

                int want = 2 + rng.Next(TablewarePerGroupMax - 1);   // 2–4 parça
                float baseYaw = (float)rng.NextDouble() * 360f;
                for (int k = 0; k < 6 && inGroup < want; k++)
                {
                    float yaw = baseYaw + k * 67f + (float)rng.NextDouble() * 25f;
                    float dist = 2.6f + (float)rng.NextDouble() * 1.6f;
                    Vector3 probe = s.Point + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * dist;
                    if (!Physics.Raycast(probe + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (hit.collider != s.Collider || hit.normal.y < 0.95f || Mathf.Abs(hit.point.y - s.Point.y) > SeatTolerance) continue;
                    CeramicKind kind = PickKind(sources, k == 0 ? CeramicKind.Mug : rng.NextDouble() < 0.5 ? CeramicKind.Mug : rng.NextDouble() < 0.5 ? CeramicKind.Bowl : CeramicKind.Plate);
                    if (TryPlaceCeramic(root, hit.point, s.Collider, kind, sources, rng, counts, out _)) inGroup++;
                }

                usedSurfaces.Add(s.Collider);
                taken.Add(s.Point);
                groups++;
                pieces += inGroup;
            }
            return pieces;
        }

        private static readonly string[] KitchenDiningWords = { "dining", "kitchen", "coffee", "sehpa", "yemek", "mutfak", "tea" };

        /// <summary>İstenen türün kaynağı yoksa var olan bir masa türüne düşer (masa üstüne asla çömlek gelmez).</summary>
        private static CeramicKind PickKind(List<CeramicSource>[] sources, CeramicKind wanted)
        {
            CeramicKind kind = wanted;
            for (int i = 0; i < 3 && sources[(int)kind].Count == 0; i++)
            {
                kind = kind == CeramicKind.Plate ? CeramicKind.Bowl : kind == CeramicKind.Bowl ? CeramicKind.Mug : CeramicKind.Plate;
            }
            return kind;
        }

        // ---------------------------------------------------------------- Vazo / antik testi: zemin, duvar dipleri, köşeler, şömine yanları

        private static List<Bounds> CollectHearthBounds(Scene scene)
        {
            var list = new List<Bounds>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
                {
                    if (r is ParticleSystemRenderer || !NameHas(r.transform, HearthWords)) continue;
                    Bounds b = r.bounds;
                    if (b.size.x > 60f || b.size.z > 60f) continue;   // tüm salon mesh'i değil, şöminenin kendisi
                    list.Add(b);
                }
            }
            return list;
        }

        private static float FlatDistanceToBounds(Vector3 p, Bounds b)
        {
            float dx = Mathf.Max(0f, Mathf.Max(b.min.x - p.x, p.x - b.max.x));
            float dz = Mathf.Max(0f, Mathf.Max(b.min.z - p.z, p.z - b.max.z));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// Zemin örneğinden 8 yönde (30 cm yükseklikte) en yakın dikey duvarı bulur, noktayı duvarın dibine kaydırır.
        /// Önü (duvarın tersi) en az PotFrontClear açık olmalı: kapı aralığı ve dar geçitler elenir. Duvar boyunca iki yandan
        /// biri de yakınsa oda köşesi (+10), şömineye yakınsa (+8), düz duvar dibi (+4).
        /// </summary>
        private static bool TryFindPotSpot(FloorSample f, List<Bounds> hearths, System.Random rng, out PotSpot spot)
        {
            spot = default;
            Vector3 origin = f.Point + Vector3.up * 3f;
            float best = PotWallReach;
            Vector3 wallDir = Vector3.zero;
            for (int i = 0; i < 8; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
                if (!Physics.Raycast(origin, dir, out RaycastHit h, PotWallReach, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(h.normal.y) > 0.3f || h.collider.attachedRigidbody != null || NameHas(h.collider.transform, DoorWords)) continue;
                if (h.distance < best)
                {
                    best = h.distance;
                    wallDir = -new Vector3(h.normal.x, 0f, h.normal.z).normalized;   // duvara dik
                }
            }
            if (wallDir == Vector3.zero) return false;

            // Duvara dik ışınla gerçek mesafe
            if (!Physics.Raycast(origin, wallDir, out RaycastHit perp, PotWallReach + 4f, ~0, QueryTriggerInteraction.Ignore)) return false;
            Vector3 atWall = perp.point - wallDir * PotWallGap;   // yarıçap TryPlaceCeramic öncesi eklenir
            atWall.y = f.Point.y;

            // Önü açık mı (kapı aralığı / dar koridor eşiği değil)
            if (Physics.Raycast(atWall + Vector3.up * 3f, -wallDir, PotFrontClear, ~0, QueryTriggerInteraction.Ignore)) return false;

            Vector3 along = new Vector3(-wallDir.z, 0f, wallDir.x);
            float score = 4f;
            bool left = Physics.Raycast(atWall + Vector3.up * 3f, along, 9f, ~0, QueryTriggerInteraction.Ignore);
            bool right = Physics.Raycast(atWall + Vector3.up * 3f, -along, 9f, ~0, QueryTriggerInteraction.Ignore);
            if (left ^ right) score += 10f;            // tek yanda duvar: oda köşesi
            else if (left) score -= 3f;                // iki yan da kapalı: niş/dar aralık (yine de olabilir)
            for (int i = 0; i < hearths.Count; i++)
            {
                if (Mathf.Abs(hearths[i].min.y - f.Point.y) < 10f && FlatDistanceToBounds(atWall, hearths[i]) < 9f)
                {
                    score += 8f;
                    break;
                }
            }

            spot = new PotSpot { Point = atWall, Yaw = Mathf.Atan2(wallDir.x, wallDir.z) * Mathf.Rad2Deg, Score = score + (float)rng.NextDouble() * 5f };
            return true;
        }

        private static int PlacePots(List<FloorSample> floors, int quota, Transform root, List<CeramicSource>[] sources, System.Random rng,
            List<Vector3> taken, int[] counts, List<Bounds> avoid, List<Bounds> hearths, List<Transform> excludeRoots)
        {
            if (sources[(int)CeramicKind.Pot].Count == 0) return 0;

            var spots = new List<PotSpot>();
            foreach (FloorSample f in floors)
            {
                if (f.Collider == null || f.Rug) continue;
                if (excludeRoots != null && UnderAny(f.Collider.transform, excludeRoots)) continue;
                if (NameHas(f.Collider.transform, PotFloorExcludeWords) || InAvoid(f.Point, avoid)) continue;
                if (TryFindPotSpot(f, hearths, rng, out PotSpot spot) && !InAvoid(spot.Point, avoid)) spots.Add(spot);
            }
            spots.Sort((a, b) => b.Score.CompareTo(a.Score));

            int placed = 0;
            foreach (PotSpot spot in spots)
            {
                if (placed >= quota) break;
                if (!FarFromAll(spot.Point, taken, PotSpacing)) continue;

                // Duvara yaslanır: TryPlaceCeramic yarıçap kadar geri çekip tam zemin kotunu ışınla bulur
                Vector3 wallDir = Quaternion.Euler(0f, spot.Yaw, 0f) * Vector3.forward;
                if (!TryPlaceCeramic(root, spot.Point, null, CeramicKind.Pot, sources, rng, counts, out GameObject go, wallDir)) continue;
                taken.Add(go.transform.position);
                placed++;
            }
            return placed;
        }

        // ---------------------------------------------------------------- Ortak yerleştirme ve oturma doğrulaması

        /// <summary>
        /// Paketi örnekler, ölçekler (türün maket boyu), tabanı tam yüzey kotuna oturtur. Kabul koşulları: tabanın merkezi ve
        /// 4 kenar noktası altında yüzey (surface verilmişse yalnızca o collider) ±SeatTolerance içinde — havada boşluk ya da
        /// kenardan taşma yok; gövde başka bir şeyle (raf, tırabzan, duvar) çakışmıyor; üstü yüksekliği kadar açık.
        /// </summary>
        private static bool TryPlaceCeramic(Transform root, Vector3 point, Collider surface, CeramicKind kind, List<CeramicSource>[] sources,
            System.Random rng, int[] counts, out GameObject placedGo, Vector3 wallDir = default)
        {
            placedGo = null;
            List<CeramicSource> list = sources[(int)kind];
            if (list.Count == 0) return false;
            CeramicSource src = list[rng.Next(list.Count)];

            var go = (GameObject)PrefabUtility.InstantiatePrefab(src.Prefab, root.gameObject.scene);
            if (go == null) return false;
            Undo.RegisterCreatedObjectUndo(go, "Place Ceramic");
            Transform t = go.transform;
            t.SetParent(root, false);
            t.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
            t.localScale = Vector3.one;
            // Paket collider'ları yerine tek kutu kullanılır; yer testlerini de bozmasınlar
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) Undo.DestroyObjectImmediate(c);

            if (!TryGetRendererBounds(t, out Bounds raw) || raw.size.sqrMagnitude < 1e-8f)
            {
                Undo.DestroyObjectImmediate(go);
                return false;
            }
            Vector2 range = CeramicSize[(int)kind];
            float target = Mathf.Lerp(range.x, range.y, (float)rng.NextDouble());
            float maxDim = Mathf.Max(raw.size.x, Mathf.Max(raw.size.y, raw.size.z));
            t.localScale = Vector3.one * (target / maxDim);

            // Taban = yüzey kotu (renderer alt sınırı tam noktaya; yatayda görsel merkez noktaya)
            TryGetRendererBounds(t, out Bounds b);
            if (wallDir != Vector3.zero)
            {
                // Duvar dibi: gövde yarıçapı kadar duvardan geri, zemin kotu bu noktada yeniden ölçülür
                point -= wallDir * Mathf.Max(b.extents.x, b.extents.z);
                if (!Physics.Raycast(point + Vector3.up * 3f, Vector3.down, out RaycastHit floor, 6f, ~0, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.9f)
                {
                    Undo.DestroyObjectImmediate(go);
                    return false;
                }
                point = floor.point;
            }
            t.position = new Vector3(point.x + (t.position.x - b.center.x), point.y + (t.position.y - b.min.y) + 0.005f, point.z + (t.position.z - b.center.z));
            Physics.SyncTransforms();

            if (!IsSeated(t, surface) || OverlapsScenery(t))
            {
                Undo.DestroyObjectImmediate(go);
                return false;
            }

            counts[(int)kind]++;
            go.name = "Ceramic_" + kind + "_" + counts[(int)kind];   // runtime anahtar kelimeleriyle de eşleşir (pot/plate/bowl/mug)
            TryGetRendererBounds(t, out Bounds finalBounds);
            ConfigureCeramic(go, kind, finalBounds);
            Physics.SyncTransforms();   // sonraki çakışma testleri bu eşyayı görsün
            placedGo = go;
            return true;
        }

        /// <summary>Taban merkezi + 4 kenar noktası (ayak izinin %70'i) altında yukarı bakan yüzey tabana ±SeatTolerance mesafede.</summary>
        private static bool IsSeated(Transform t, Collider surface)
        {
            if (!TryGetRendererBounds(t, out Bounds b)) return false;
            float rx = b.extents.x * 0.7f, rz = b.extents.z * 0.7f;
            for (int i = 0; i < 5; i++)
            {
                Vector3 offset = i == 0 ? Vector3.zero : i == 1 ? new Vector3(rx, 0f, 0f) : i == 2 ? new Vector3(-rx, 0f, 0f) : i == 3 ? new Vector3(0f, 0f, rz) : new Vector3(0f, 0f, -rz);
                Vector3 from = new Vector3(b.center.x, b.min.y + 0.6f, b.center.z) + offset;
                if (!Physics.Raycast(from, Vector3.down, out RaycastHit h, 0.6f + SeatTolerance + 0.5f, ~0, QueryTriggerInteraction.Ignore)) return false;
                if (h.normal.y < 0.85f || Mathf.Abs(h.point.y - b.min.y) > SeatTolerance) return false;
                if (surface != null && h.collider != surface) return false;
                if (h.collider.GetComponentInParent<BreakableProp>() != null) return false;   // başka seramiğin üstüne değil
            }
            return true;
        }

        /// <summary>Gövde (tabanın biraz üstünden tepeye) sahne geometrisi ya da başka bir eşyayla çakışıyor mu? Üstü de açık olmalı.</summary>
        private static bool OverlapsScenery(Transform t)
        {
            if (!TryGetRendererBounds(t, out Bounds b)) return true;
            Vector3 half = new Vector3(b.extents.x * 0.92f, b.extents.y * 0.5f - 0.06f, b.extents.z * 0.92f);
            if (half.y <= 0.01f) half.y = 0.01f;
            Vector3 center = new Vector3(b.center.x, b.min.y + 0.08f + half.y, b.center.z);
            if (Physics.CheckBox(center, half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) return true;
            // Üstünde raf / tırabzan / masa altı yok (kitaplık içine ya da masanın altına sıkışma)
            return Physics.Raycast(new Vector3(b.center.x, b.max.y + 0.05f, b.center.z), Vector3.up, Mathf.Max(3f, b.size.y), ~0, QueryTriggerInteraction.Ignore);
        }

        private const float MinBreakableBoxSize = 0.8f;   // dünya birimi: ince tabaklar ıskalanmasın / içinden geçilmesin

        /// <summary>
        /// Objenin kökünde, alt mesh'lerin yerel uzaydaki sınırlarına tam oturan katı (isTrigger = false) BoxCollider kurar
        /// (varsa mevcut kök kutusu yeniden boyutlanır). En ince kenar dünya biriminde ≥ 0.8.
        /// </summary>
        private static bool FitSolidBox(GameObject go)
        {
            Transform t = go.transform;
            bool any = false;
            Bounds local = default;
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(false))
            {
                Mesh mesh = mf.sharedMesh;
                var r = mf.GetComponent<Renderer>();
                if (mesh == null || r == null || !r.enabled) continue;
                Bounds mb = mesh.bounds;
                Matrix4x4 toRoot = t.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 p = toRoot.MultiplyPoint3x4(corner);
                    if (!any) { local = new Bounds(p, Vector3.zero); any = true; }
                    else local.Encapsulate(p);
                }
            }
            if (!any) return false;

            var box = go.GetComponent<BoxCollider>();
            if (box == null) box = Undo.AddComponent<BoxCollider>(go);
            else Undo.RecordObject(box, "Fit Breakable Collider");
            Vector3 s = t.lossyScale;
            Vector3 min = new Vector3(MinBreakableBoxSize / Mathf.Max(1e-4f, Mathf.Abs(s.x)), MinBreakableBoxSize / Mathf.Max(1e-4f, Mathf.Abs(s.y)),
                MinBreakableBoxSize / Mathf.Max(1e-4f, Mathf.Abs(s.z)));
            box.isTrigger = false;
            box.enabled = true;
            box.center = local.center;
            box.size = Vector3.Max(local.size, min);
            return true;
        }

        /// <summary>
        /// Sahnedeki TÜM BreakableProp'ları tarar (seramikler + eski sürümlerden kalanlar): görselle örtüşen, açık, katı bir
        /// collider'ı yoksa (hiç yok / trigger / kapalı / görselden uzakta) kökte tam oturan katı BoxCollider kurar; katman
        /// Ignore Raycast ise Default yapar. Ödül ve kırılma davranışı BreakableProp'ta (mermi, roket, uçak çarpması).
        /// </summary>
        private static string FixBreakableColliders(Scene scene)
        {
            int total = 0, fixedCount = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (BreakableProp prop in root.GetComponentsInChildren<BreakableProp>(true))
                {
                    total++;
                    GameObject go = prop.gameObject;
                    if (!TryGetRendererBounds(go.transform, out Bounds visual)) continue;
                    visual.Expand(0.5f);

                    bool solid = false;
                    foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
                    {
                        if (c.enabled && !c.isTrigger && c.gameObject.activeInHierarchy && c.bounds.Intersects(visual) &&
                            !(c is MeshCollider mc && mc.sharedMesh == null))
                        {
                            solid = true;
                            break;
                        }
                    }

                    bool changed = false;
                    if (!solid)
                    {
                        // Yanlış yerdeki/trigger kök kutusu yeniden oturtulur; alt objelerdeki bozuk collider'lar kapatılır
                        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
                        {
                            if (c.gameObject == go && c is BoxCollider) continue;
                            Undo.RecordObject(c, "Disable Broken Collider");
                            c.enabled = false;
                        }
                        changed = FitSolidBox(go);
                    }
                    foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.gameObject.layer != 2) continue;   // Ignore Raycast
                        Undo.RecordObject(t.gameObject, "Breakable Layer");
                        t.gameObject.layer = 0;
                        changed = true;
                    }
                    if (changed) fixedCount++;
                }
            }
            return total + " kırılabilir eşya tarandı, " + fixedCount + " tanesinin collider/katmanı düzeltildi";
        }

        private static void ConfigureCeramic(GameObject go, CeramicKind kind, Bounds worldBounds)
        {
            // Statik bayraklar / LOD kapanır: kırılınca gizlenebilsin, uzak/occlusion kırpması yapılmasın
            foreach (Transform c in go.GetComponentsInChildren<Transform>(true))
            {
                GameObjectUtility.SetStaticEditorFlags(c.gameObject, (StaticEditorFlags)0);
            }
            foreach (LODGroup lod in go.GetComponentsInChildren<LODGroup>(true)) lod.enabled = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.allowOcclusionWhenDynamic = false;
            }

            // Eski sürüm kutuyu yüzeye taşınmadan ÖNCEKİ sınırlardan kuruyordu (collider görselden uzakta kalıyordu);
            // artık son konumdaki mesh'lerden yerel uzayda tam oturan katı kutu kurulur.
            FitSolidBox(go);

            var prop = Undo.AddComponent<BreakableProp>(go);
            var so = new SerializedObject(prop);
            SetFloat(so, "_health", CeramicHealth[(int)kind]);
            SetColor(so, "_shardColor", CeramicShardColor[(int)kind]);
            SetBool(so, "_preplaced", true);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================ Hikaye görev birimleri (MissionUnits)

        private const string MissionUnitsName = "MissionUnits";
        private const float HqScale = 0.45f;
        private const float AaScale = 0.4f;
        private const float DestroyerScale = 0.4f;
        private const float GunboatScale = 0.3f;
        private const float BossScale = 1.6f;
        private const int HqCount = 3;
        private const int SquadSize = 3;
        private const int AaCount = 3;
        private static readonly string[] TubWords = { "bathtub", "tub", "küvet", "kuvet", "bath" };

        /// <summary>
        /// "Airfix/2. Savaş Sahnesini Güncelle" adımı: MissionUnits kökünü silip yeniden kurar. Birim adları görev önekini taşır;
        /// MissionManager bu önekle gruplar ve Hikaye modunda yalnızca aktif görevin birimlerini açar:
        ///  M1 Çalışma odası: 3 kolay devriye uçağı (odanın kendi uçağıyla birlikte 4).
        ///  M2 Alt kat salonu: 3 karargah noktası (kum torbalı sığınak, makineli tüfek yuvası, bayrak) ve her birinin çevresinde
        ///     3 kişilik piyade mangası; 2 orta zorlukta avcı (konağın mevcut tank / asker / uçaklarına ek).
        ///  M3 Banyo: küvete su + yüzen, ateş eden Destroyer ve Gunboat; lavabo/dolap üstlerinde 3 uçaksavar kulesi; 2 avcı.
        ///  M4 Üst kat: Boss uçak (1.6× boy, 600 can, çift makineli tüfek salvo) + 5 seçkin avcı.
        /// </summary>
        private static string BuildStoryUnits(Scene scene)
        {
            GameObject old = FindSceneRoot(scene, MissionUnitsName);
            if (old != null) Undo.DestroyObjectImmediate(old);
            GameObject mansionGo = FindSceneRoot(scene, MansionRootName);
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            AircraftController player = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                player = go.GetComponentInChildren<AircraftController>(true);
                if (player != null) break;
            }
            if (mansionGo == null || player == null) return MansionRootName + " / oyuncu uçağı yok — önce sahneyi kurun";
            Physics.SyncTransforms();

            var root = new GameObject(MissionUnitsName);
            Undo.RegisterCreatedObjectUndo(root, "Create Mission Units");
            Transform units = root.transform;
            Materials m = CreateMaterials();
            var taken = new List<Vector3> { player.transform.position };
            var report = new System.Text.StringBuilder();

            AircraftPalette elite = m.EnemyPlane;
            elite.Body = Mat("Plane_EliteGrey", new Color(0.24f, 0.26f, 0.29f), 0.45f);
            elite.Accent = Mat("Plane_EliteYellow", new Color(0.95f, 0.75f, 0.1f), 0.45f);
            AircraftPalette boss = m.EnemyPlane;
            boss.Body = Mat("Plane_BossCrimson", new Color(0.42f, 0.04f, 0.04f), 0.55f);
            boss.Wing = Mat("Plane_BossWing", new Color(0.1f, 0.1f, 0.11f), 0.5f);
            boss.Accent = Mat("Plane_BossGold", new Color(0.9f, 0.7f, 0.2f), 0.7f);

            // ---- M1: çalışma odası
            Transform library = wingsGo != null ? wingsGo.transform.Find(LibraryWing) : null;
            if (library != null && TryGetCoreBounds(library, out Bounds libCore))
            {
                Survey ls = Survey.Run(libCore).Within(library);
                List<EnemyFighterAI> easy = PlaceStoryFighters(m, ls, units, "M1_Fighter_", 3, player, taken, 30f);
                foreach (EnemyFighterAI ai in easy) TuneFighter(ai, 35f, 9f, 12.5f, 50f, 2.5f, 2.8f, 1.2f, 6f, 55f, 150);
                report.Append("M1 çalışma odası: ").Append(easy.Count).Append(" kolay devriye uçağı");
            }
            else report.Append("M1: ").Append(LibraryWing).Append(" yok");

            // ---- Konak: alt kat / üst kat zeminleri
            TryGetCoreBounds(mansionGo.transform, out Bounds mansionCore);
            Survey ms = Survey.Run(mansionCore).Within(mansionGo.transform);
            float groundY = float.MaxValue;
            foreach (FloorSample f in ms.Floors) groundY = Mathf.Min(groundY, f.Point.y);
            var lower = new Survey();
            var upper = new Survey();
            foreach (FloorSample f in ms.Floors) (f.Point.y < groundY + UpperFloorRise ? lower : upper).Floors.Add(f);

            // ---- M2: alt kat salonu
            int hqs = 0, squad = 0;
            var ranked = new List<FloorSample>(lower.Floors);
            ranked.Sort((a, b) => (b.GroundOpen + (b.LivingRoom ? 20f : 0f)).CompareTo(a.GroundOpen + (a.LivingRoom ? 20f : 0f)));
            float[] hqSpacing = { 60f, 35f, 18f };
            for (int pass = 0; pass < hqSpacing.Length && hqs < HqCount; pass++)
            {
                foreach (FloorSample s in ranked)
                {
                    if (hqs >= HqCount) break;
                    if (s.GroundOpen < 10f || !FarFromAll(s.Point, taken, hqSpacing[pass])) continue;
                    if (Physics.CheckSphere(s.Point + Vector3.up * 2.4f, 2.6f, ~0, QueryTriggerInteraction.Ignore)) continue;

                    hqs++;
                    float yaw = YawTowards(s.Point, mansionCore.center);
                    CreateHeadquarters(m, units, "M2_HQ_" + hqs, s.Point, yaw, player);
                    taken.Add(s.Point);
                    Physics.SyncTransforms();
                    squad += BuildSquad(m, units, "M2_HQ" + hqs + "_Soldier_", s.Point, yaw, player);
                }
            }
            List<EnemyFighterAI> medium = PlaceStoryFighters(m, lower, units, "M2_Fighter_", 2, player, taken, 55f);
            foreach (EnemyFighterAI ai in medium) TuneFighter(ai, 60f, 10.5f, 16f, 65f, 4f, 1.8f, 2f, 3f, 70f, 200);
            report.Append("\n    M2 salon: ").Append(hqs).Append(" karargah, ").Append(squad).Append(" piyade (manga), ")
                  .Append(medium.Count).Append(" avcı (+ konağın mevcut tank/asker/uçakları)");

            // ---- M3: banyo
            Transform bathroom = wingsGo != null ? wingsGo.transform.Find(BathroomWing) : null;
            if (bathroom != null && TryGetCoreBounds(bathroom, out Bounds bathCore))
            {
                Survey bs = Survey.Run(bathCore).Within(bathroom);
                string ships = BuildBathFleet(m, units, bathroom, bs, player, out Bounds tub);
                int aa = BuildAaTurrets(m, units, bs, tub, player, taken);
                List<EnemyFighterAI> bathFighters = PlaceStoryFighters(m, bs, units, "M3_Fighter_", 2, player, taken, 35f);
                foreach (EnemyFighterAI ai in bathFighters) TuneFighter(ai, 70f, 11f, 17f, 70f, 4.5f, 1.6f, 2f, 2.5f, 85f, 250);
                report.Append("\n    M3 banyo: ").Append(ships).Append(", ").Append(aa).Append(" uçaksavar kulesi, ").Append(bathFighters.Count).Append(" avcı");
            }
            else report.Append("\n    M3: ").Append(BathroomWing).Append(" yok");

            // ---- M4: üst kat (yoksa tüm konak hava sahası)
            Survey finalSurvey = upper.Floors.Count > 0 ? upper : ms;
            List<EnemyFighterAI> bossList = PlaceStoryFighters(m, finalSurvey, units, "M4_Boss_", 1, player, taken, 70f, boss);
            foreach (EnemyFighterAI ai in bossList)
            {
                ai.gameObject.name = "M4_Boss";
                ai.transform.localScale = Vector3.one * BossScale;
                TuneFighter(ai, 600f, 10f, 17f, 55f, 7f, 1.0f, 3f, 1.5f, 160f, 2000);
                var so = new SerializedObject(ai);
                SetBool(so, "_salvoFire", true);
                SetFloat(so, "_burstTime", 1.4f);
                SetInt(so, "_bulletPoolSize", 48);
                SetFloat(so, "_bodyRadius", 1.3f * BossScale);
                SetFloat(so, "_avoidRadius", 1.6f * BossScale);
                SetFloat(so, "_respawnDelay", 30f);
                SetColor(so, "_debrisColor", new Color(0.35f, 0.05f, 0.04f));
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            List<EnemyFighterAI> elites = PlaceStoryFighters(m, finalSurvey, units, "M4_Elite_", 5, player, taken, 60f, elite);
            foreach (EnemyFighterAI ai in elites) TuneFighter(ai, 95f, 12f, 19.5f, 80f, 5.5f, 1.0f, 2.4f, 1.5f, 130f, 350);
            report.Append("\n    M4 ").Append(upper.Floors.Count > 0 ? "üst kat" : "(üst kat zemini bulunamadı → konak hava sahası)").Append(": ")
                  .Append(bossList.Count > 0 ? "BOSS + " : "BOSS YERLEŞTİRİLEMEDİ + ").Append(elites.Count).Append(" seçkin avcı");

            return report.ToString();
        }

        /// <summary>En geniş uçuş boşluklarına (birbirinden ve öncekilerden uzak) count uçak; devriye kutusu boşluk kadar.</summary>
        private static List<EnemyFighterAI> PlaceStoryFighters(Materials m, Survey survey, Transform parent, string prefix, int count, AircraftController player,
            List<Vector3> taken, float maxPatrol, AircraftPalette? palette = null)
        {
            var result = new List<EnemyFighterAI>();
            var ranked = new List<FloorSample>(survey.Floors);
            ranked.Sort((a, b) => b.AirOpen.CompareTo(a.AirOpen));
            float[] spacing = { 40f, 22f, 10f, 5f };
            for (int pass = 0; pass < spacing.Length && result.Count < count; pass++)
            {
                foreach (FloorSample s in ranked)
                {
                    if (result.Count >= count) break;
                    if (s.Headroom < 20f || !FarFromAll(s.Point, taken, spacing[pass])) continue;
                    Vector3 pos = s.Point + Vector3.up * Mathf.Min(s.Headroom * 0.55f, 18f);
                    if (Physics.CheckSphere(pos, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;

                    float horizontal = Mathf.Clamp(s.AirOpen * 0.8f, 8f, maxPatrol);
                    Vector3 center = s.Point + Vector3.up * (s.Headroom * 0.5f);
                    Vector3 extents = new Vector3(horizontal, Mathf.Max(2f, s.Headroom * 0.5f - 6f), horizontal);
                    result.Add(CreateEnemyPlane(m, parent, prefix + (result.Count + 1), pos, s.AirYaw, center, extents, player, palette));
                    taken.Add(s.Point);
                    Physics.SyncTransforms();
                }
            }
            return result;
        }

        /// <summary>Zorluk: can, devriye/saldırı hızı, dönüş, atış hızı, seri arası, mermi hasarı, nişan hatası, algılama, skor.</summary>
        private static void TuneFighter(EnemyFighterAI ai, float health, float patrol, float attack, float turn, float fireRate, float burstPause,
            float damage, float inaccuracy, float detect, int score)
        {
            var so = new SerializedObject(ai);
            SetFloat(so, "_maxHealth", health);
            SetFloat(so, "_patrolSpeed", patrol);
            SetFloat(so, "_attackSpeed", attack);
            SetFloat(so, "_turnRate", turn);
            SetFloat(so, "_fireRate", fireRate);
            SetFloat(so, "_burstPause", burstPause);
            SetFloat(so, "_bulletDamage", damage);
            SetFloat(so, "_aimInaccuracy", inaccuracy);
            SetFloat(so, "_detectRange", detect);
            SetFloat(so, "_loseRange", detect * 1.5f);
            SetInt(so, "_killScore", score);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Taret/namlu/namlu ağzı + EnemyUnitBase can, skor, enkaz ve silah ayarları (karargah, gemi, uçaksavar ortak).</summary>
        private static SerializedObject ConfigureGunUnit(ToyTankAI ai, Materials m, AircraftController player, Transform turret, Transform barrel, Transform muzzle,
            float health, int score, Color debris, int debrisCount, float explosion, float range, float bulletSpeed, float damage, float spread)
        {
            var so = new SerializedObject(ai);
            SetObject(so, "_player", player);
            SetObject(so, "_turret", turret);
            SetObject(so, "_barrel", barrel);
            SetObject(so, "_muzzle", muzzle);
            SetObject(so, "_tracerMaterial", m.EnemyTracer);
            SetFloat(so, "_maxHealth", health);
            SetInt(so, "_scoreValue", score);
            SetColor(so, "_debrisColor", debris);
            SetInt(so, "_debrisCount", debrisCount);
            SetFloat(so, "_explosionScale", explosion);
            SetFloat(so, "_respawnDelay", 15f);
            SetFloat(so, "_fireRange", range);
            SetFloat(so, "_bulletSpeed", bulletSpeed);
            SetFloat(so, "_bulletDamage", damage);
            SetFloat(so, "_spreadAngle", spread);
            return so;
        }

        private static GameObject CreateUnitRoot(Transform parent, string name, Vector3 position, float yaw, float scale, Vector3 colliderCenter, Vector3 colliderSize)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * scale;
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var box = go.AddComponent<BoxCollider>();
            box.center = colliderCenter;
            box.size = colliderSize;
            return go;
        }

        /// <summary>Minyatür karargah: kum torbası çemberi, sığınak, bayrak, anten ve dönen makineli tüfek yuvası (sabit ToyTankAI).</summary>
        private static void CreateHeadquarters(Materials m, Transform parent, string name, Vector3 position, float yaw, AircraftController player)
        {
            GameObject hq = CreateUnitRoot(parent, name, position, yaw, HqScale, new Vector3(0f, 2f, 0f), new Vector3(10f, 4f, 10f));
            Transform t = hq.transform;
            Material sand = Mat("Unit_Sandbag", new Color(0.72f, 0.64f, 0.46f), 0.15f);
            Material dark = Mat("Villa_Dark", new Color(0.12f, 0.12f, 0.12f), 0.3f);
            Material wood = Mat("Unit_FlagPole", new Color(0.45f, 0.3f, 0.16f), 0.3f);
            Material flag = Mat("Unit_FlagRed", new Color(0.75f, 0.1f, 0.08f), 0.3f);

            for (int i = 0; i < 14; i++)
            {
                float a = i * Mathf.PI * 2f / 14f;
                if (Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, 0f)) < 14f) continue;   // ön tarafta giriş boşluğu
                var p = new Vector3(Mathf.Sin(a) * 4.4f, 0f, Mathf.Cos(a) * 4.4f);
                float ry = a * Mathf.Rad2Deg + 90f;
                Part(t, PrimitiveType.Cube, "Sandbag_" + i, p + Vector3.up * 0.45f, new Vector3(0f, ry, 0f), new Vector3(2.1f, 0.9f, 1.1f), sand);
                Part(t, PrimitiveType.Cube, "SandbagTop_" + i, p + Vector3.up * 1.3f, new Vector3(0f, ry + 8f, 0f), new Vector3(1.9f, 0.8f, 1f), sand);
            }
            Part(t, PrimitiveType.Cube, "Bunker", new Vector3(0f, 1.4f, -1f), Vector3.zero, new Vector3(5f, 2.8f, 4f), m.TankOlive);
            Part(t, PrimitiveType.Cube, "BunkerRoof", new Vector3(0f, 2.95f, -1f), Vector3.zero, new Vector3(5.6f, 0.3f, 4.6f), dark);
            Part(t, PrimitiveType.Cube, "BunkerSlit", new Vector3(0f, 2.1f, 1.02f), Vector3.zero, new Vector3(3.2f, 0.35f, 0.05f), dark);
            Part(t, PrimitiveType.Cylinder, "FlagPole", new Vector3(3.4f, 3.5f, -3.4f), Vector3.zero, new Vector3(0.15f, 3.5f, 0.15f), wood);
            Part(t, PrimitiveType.Cube, "Flag", new Vector3(4.2f, 6.3f, -3.4f), Vector3.zero, new Vector3(1.6f, 1f, 0.06f), flag);
            Part(t, PrimitiveType.Cylinder, "Antenna", new Vector3(-2.1f, 4.4f, -2.4f), Vector3.zero, new Vector3(0.06f, 1.5f, 0.06f), dark);

            Transform turret = Empty(t, "Turret", new Vector3(0f, 3.1f, 0.2f));
            Part(turret, PrimitiveType.Cylinder, "TurretBase", new Vector3(0f, 0.15f, 0f), Vector3.zero, new Vector3(1.6f, 0.15f, 1.6f), dark);
            Part(turret, PrimitiveType.Cube, "Shield", new Vector3(0f, 0.9f, 0.7f), Vector3.zero, new Vector3(2.2f, 1.2f, 0.2f), m.TankOlive);
            Transform barrel = Empty(turret, "Barrel", new Vector3(0f, 0.9f, 0.4f));
            Part(barrel, PrimitiveType.Cylinder, "Gun", new Vector3(0f, 0f, 1.3f), new Vector3(90f, 0f, 0f), new Vector3(0.22f, 1.3f, 0.22f), dark);
            Transform muzzle = Empty(barrel, "Muzzle", new Vector3(0f, 0f, 2.7f));

            var ai = hq.AddComponent<ToyTankAI>();
            SerializedObject so = ConfigureGunUnit(ai, m, player, turret, barrel, muzzle, 140f, 300, GetMaterialColor(sand), 14, 0.8f, 65f, 95f, 2f, 2.5f);
            SetFloat(so, "_moveSpeed", 0f);
            SetFloat(so, "_turretTurnRate", 120f);
            SetFloat(so, "_barrelTurnRate", 90f);
            SetFloat(so, "_maxBarrelPitch", 70f);
            SetFloat(so, "_aimTolerance", 5f);
            SetFloat(so, "_fireInterval", 1.1f);
            SetInt(so, "_burstCount", 3);
            SetFloat(so, "_burstInterval", 0.14f);
            SetFloat(so, "_tracerLength", 1.2f);
            SetFloat(so, "_tracerWidth", 0.1f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Karargahın çevresine (giriş tarafı hariç) zemini doğrulanmış SquadSize asker; dışarı bakarlar.</summary>
        private static int BuildSquad(Materials m, Transform parent, string prefix, Vector3 hqPoint, float hqYaw, AircraftController player)
        {
            int placed = 0;
            for (int i = 0; i < 8 && placed < SquadSize; i++)
            {
                float yaw = hqYaw + 45f + i * 45f;
                Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                Vector3 probe = hqPoint + dir * 4.6f + Vector3.up * 5f;
                if (!Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(hit.point.y - hqPoint.y) > 1f || hit.normal.y < 0.85f) continue;
                if (Physics.CheckSphere(hit.point + Vector3.up * 1.2f, 0.6f, ~0, QueryTriggerInteraction.Ignore)) continue;
                placed++;
                CreateSoldier(m, parent, prefix + placed, hit.point, yaw, player);
                Physics.SyncTransforms();
            }
            return placed;
        }

        /// <summary>
        /// Banyodaki küveti (ad: bathtub/tub/küvet, ≈ 1–3.2 m boy, 0.25–1.4 m yükseklik) bulur, içini suyla doldurur ve suya
        /// Destroyer + Gunboat koyar. Küvet yoksa banyo zemininin en açık yerinde sığ bir su birikintisi kullanılır.
        /// </summary>
        private static string BuildBathFleet(Materials m, Transform parent, Transform bathroom, Survey bs, AircraftController player, out Bounds tub)
        {
            bool found = TryFindTub(bathroom, out tub);
            float waterY;
            if (found)
            {
                float bottom = tub.min.y + tub.size.y * 0.15f;
                foreach (RaycastHit h in Physics.RaycastAll(new Vector3(tub.center.x, tub.max.y + 1f, tub.center.z), Vector3.down, tub.size.y + 2f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (h.point.y < tub.max.y - 0.5f && h.point.y > tub.min.y - 0.5f && h.normal.y > 0.7f) bottom = Mathf.Max(bottom, h.point.y);
                }
                waterY = bottom + (tub.max.y - bottom) * 0.6f;
            }
            else
            {
                FloorSample best = default;
                float bestOpen = -1f;
                foreach (FloorSample f in bs.Floors)
                {
                    if (f.GroundOpen > bestOpen) { bestOpen = f.GroundOpen; best = f; }
                }
                if (bestOpen < 0f) return "küvet ve açık zemin bulunamadı — gemi yok";
                float r = Mathf.Clamp(bestOpen * 0.6f, 6f, 12f);
                tub = new Bounds(best.Point + Vector3.up * 0.2f, new Vector3(r * 2f, 0.4f, r * 2f));
                waterY = best.Point.y + 0.15f;
            }

            Material waterMat = GetOrCreateMaterial(MaterialFolder, "Fx_BathWater", new Color(0.32f, 0.55f, 0.68f), LitShader, 0.95f);
            Transform water = Empty(parent, "M3_BathWater", Vector3.zero);
            water.position = new Vector3(tub.center.x, waterY, tub.center.z);
            Part(water, PrimitiveType.Cube, "Water", Vector3.zero, Vector3.zero, new Vector3(tub.size.x * 0.86f, 0.05f, tub.size.z * 0.86f), waterMat, false);

            bool alongX = tub.size.x >= tub.size.z;
            Vector3 axis = alongX ? Vector3.right : Vector3.forward;
            float length = alongX ? tub.size.x : tub.size.z;
            float yaw = alongX ? 90f : 0f;
            Vector3 center = new Vector3(tub.center.x, waterY, tub.center.z);
            var extents = new Vector2(Mathf.Max(0.8f, tub.extents.x * 0.5f), Mathf.Max(0.8f, tub.extents.z * 0.5f));

            CreateWarship(m, parent, "M3_Destroyer", center - axis * (length * 0.2f), yaw, DestroyerScale, true, center, extents, player);
            CreateWarship(m, parent, "M3_Gunboat", center + axis * (length * 0.22f), yaw + 180f, GunboatScale, false, center, extents, player);
            return (found ? "küvet suyla dolduruldu" : "küvet bulunamadı → zeminde su birikintisi") + " + Destroyer + Gunboat";
        }

        private static bool TryFindTub(Transform bathroom, out Bounds tub)
        {
            tub = default;
            float bestArea = 0f;
            foreach (Renderer r in bathroom.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || !IsTubName(r.transform, bathroom)) continue;
                Bounds b = r.bounds;
                float longSide = Mathf.Max(b.size.x, b.size.z), shortSide = Mathf.Min(b.size.x, b.size.z);
                if (longSide < 10f || longSide > 32f || shortSide < 4f || shortSide > 16f || b.size.y < 2.5f || b.size.y > 14f) continue;
                if (longSide * shortSide <= bestArea) continue;
                bestArea = longSide * shortSide;
                tub = b;
            }
            return bestArea > 0f;
        }

        /// <summary>Objenin ya da ebeveyninin adında küvet kelimesi ("bathroom" hariç; odanın kökü sayılmaz).</summary>
        private static bool IsTubName(Transform t, Transform bathroom)
        {
            for (int depth = 0; t != null && t != bathroom && depth < 2; depth++, t = t.parent)
            {
                string n = t.name.ToLowerInvariant().Replace("bathroom", "");
                for (int i = 0; i < TubWords.Length; i++)
                {
                    if (n.Contains(TubWords[i])) return true;
                }
            }
            return false;
        }

        /// <summary>Minyatür savaş gemisi (yüzen ToyTankAI): gövde, pruva, köprü, baca, direk, döner top kulesi; ölünce batar.</summary>
        private static void CreateWarship(Materials m, Transform parent, string name, Vector3 waterPoint, float yaw, float scale, bool destroyer,
            Vector3 patrolCenter, Vector2 patrolExtents, AircraftController player)
        {
            // Blender ToyWarship prefab'ı (Airfix/6) varsa: ön taret ana silah, arka taret ek taret; kutu gemi kurulmaz
            GameObject modelShip = TryInstantiateWarship(parent, name, waterPoint, yaw, destroyer, out Transform mTurret, out Transform mBarrel, out Transform mMuzzle);
            if (modelShip != null)
            {
                ConfigureWarshipAi(modelShip.GetComponent<ToyTankAI>(), m, player, mTurret, mBarrel, mMuzzle, destroyer,
                    new Color(0.46f, 0.5f, 0.54f), patrolCenter, patrolExtents);
                return;
            }

            Vector3 position = waterPoint + Vector3.down * (0.55f * scale);   // gövdenin yarısı su altında
            GameObject ship = CreateUnitRoot(parent, name, position, yaw, scale, new Vector3(0f, 1.4f, 0f), new Vector3(2.6f, 2.8f, destroyer ? 11.2f : 8.4f));
            Transform t = ship.transform;
            Material grey = Mat("Unit_ShipGrey", new Color(0.46f, 0.5f, 0.54f), 0.5f);
            Material light = Mat("Unit_ShipLight", new Color(0.68f, 0.7f, 0.72f), 0.5f);
            Material deck = Mat("Unit_ShipDeck", new Color(0.5f, 0.38f, 0.25f), 0.3f);
            Material dark = Mat("Villa_Dark", new Color(0.12f, 0.12f, 0.12f), 0.3f);
            float len = destroyer ? 10f : 7.4f;

            Part(t, PrimitiveType.Cube, "Hull", new Vector3(0f, 0.5f, 0f), Vector3.zero, new Vector3(2.4f, 1.2f, len), grey);
            Part(t, PrimitiveType.Cube, "Bow", new Vector3(0f, 0.6f, len * 0.5f), new Vector3(0f, 45f, 0f), new Vector3(1.7f, 1.1f, 1.7f), grey);
            Part(t, PrimitiveType.Cube, "Deck", new Vector3(0f, 1.15f, 0f), Vector3.zero, new Vector3(2.2f, 0.1f, len), deck);
            Part(t, PrimitiveType.Cube, "Superstructure", new Vector3(0f, 1.9f, -0.5f), Vector3.zero, new Vector3(1.6f, 1.4f, destroyer ? 2.6f : 2f), light);
            Part(t, PrimitiveType.Cube, "Bridge", new Vector3(0f, 2.9f, 0.1f), Vector3.zero, new Vector3(1.2f, 0.7f, 1.1f), light);
            Part(t, PrimitiveType.Cylinder, "Funnel", new Vector3(0f, 2.7f, -1.9f), Vector3.zero, new Vector3(0.8f, 0.9f, 0.8f), dark);
            Part(t, PrimitiveType.Cylinder, "Mast", new Vector3(0f, 4f, 0.2f), Vector3.zero, new Vector3(0.12f, 1.4f, 0.12f), dark);
            if (destroyer)
            {
                Part(t, PrimitiveType.Cylinder, "AftTurret", new Vector3(0f, 1.45f, -3.8f), Vector3.zero, new Vector3(1.3f, 0.25f, 1.3f), grey);
                Part(t, PrimitiveType.Cylinder, "AftGun", new Vector3(0f, 1.6f, -4.9f), new Vector3(90f, 0f, 0f), new Vector3(0.2f, 0.8f, 0.2f), dark);
            }

            Transform turret = Empty(t, "Turret", new Vector3(0f, 1.25f, len * 0.3f));
            Part(turret, PrimitiveType.Cylinder, "TurretBody", new Vector3(0f, 0.25f, 0f), Vector3.zero, new Vector3(1.4f, 0.25f, 1.4f), grey);
            Transform barrel = Empty(turret, "Barrel", new Vector3(0f, 0.45f, 0.4f));
            Part(barrel, PrimitiveType.Cylinder, "Gun", new Vector3(0f, 0f, 1f), new Vector3(90f, 0f, 0f), new Vector3(0.22f, 1f, 0.22f), dark);
            Transform muzzle = Empty(barrel, "Muzzle", new Vector3(0f, 0f, 2.1f));

            ConfigureWarshipAi(ship.AddComponent<ToyTankAI>(), m, player, turret, barrel, muzzle, destroyer, GetMaterialColor(grey), patrolCenter, patrolExtents);
        }

        private static void ConfigureWarshipAi(ToyTankAI ai, Materials m, AircraftController player, Transform turret, Transform barrel, Transform muzzle,
            bool destroyer, Color debris, Vector3 patrolCenter, Vector2 patrolExtents)
        {
            SerializedObject so = ConfigureGunUnit(ai, m, player, turret, barrel, muzzle, destroyer ? 160f : 100f, destroyer ? 400 : 250,
                debris, 12, destroyer ? 0.7f : 0.5f, 80f, 90f, 2.5f, 2.5f);
            SetFloat(so, "_moveSpeed", destroyer ? 2.2f : 3f);
            SetFloat(so, "_hullTurnRate", 35f);
            SetVector3(so, "_patrolCenter", patrolCenter);
            SetVector2(so, "_patrolExtents", patrolExtents);
            SetFloat(so, "_waypointReachDistance", 1.2f);
            SetFloat(so, "_obstacleCheckDistance", 1.5f);
            SetFloat(so, "_turretTurnRate", 70f);
            SetFloat(so, "_barrelTurnRate", 50f);
            SetFloat(so, "_maxBarrelPitch", 65f);
            SetFloat(so, "_aimTolerance", 5f);
            SetFloat(so, "_fireInterval", destroyer ? 1.8f : 1.2f);
            SetInt(so, "_burstCount", destroyer ? 2 : 3);
            SetFloat(so, "_burstInterval", 0.15f);
            SetFloat(so, "_bobAmplitude", 0.12f);
            SetFloat(so, "_bobSpeed", 1.8f);
            SetFloat(so, "_sinkSpeed", 1.2f);
            SetFloat(so, "_turretLaunchSpeed", 6f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Lavabo / dolap / raf üstlerine (adlandırılmış, 0.6–1.2 m öncelikli; küvet hariç) AaCount uçaksavar; yetmezse zemine.</summary>
        private static int BuildAaTurrets(Materials m, Transform parent, Survey bs, Bounds tub, AircraftController player, List<Vector3> taken)
        {
            Bounds tubZone = tub;
            tubZone.Expand(new Vector3(4f, 20f, 4f));
            var tops = new List<TopSample>(bs.Tops);
            tops.Sort((a, b) => SoldierScore(b).CompareTo(SoldierScore(a)));
            var used = new HashSet<Collider>();
            var spots = new List<Vector3>();
            float[] spacing = { 20f, 10f, 5f };
            for (int pass = 0; pass < spacing.Length && spots.Count < AaCount; pass++)
            {
                foreach (TopSample s in tops)
                {
                    if (spots.Count >= AaCount) break;
                    if (used.Contains(s.Collider) || tubZone.Contains(s.Point) || !FarFromAll(s.Point, spots, spacing[pass])) continue;
                    if (Physics.CheckSphere(s.Point + Vector3.up * 1.4f, 1f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    used.Add(s.Collider);
                    spots.Add(s.Point);
                }
            }
            if (spots.Count < AaCount)
            {
                foreach (FloorSample f in bs.Floors)
                {
                    if (spots.Count >= AaCount) break;
                    if (f.GroundOpen < 4f || tubZone.Contains(f.Point) || !FarFromAll(f.Point, spots, 8f)) continue;
                    if (Physics.CheckSphere(f.Point + Vector3.up * 1.4f, 1f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    spots.Add(f.Point);
                }
            }
            for (int i = 0; i < spots.Count; i++)
            {
                CreateAaTurret(m, parent, "M3_AA_" + (i + 1), spots[i], YawTowards(spots[i], tub.center), player);
                taken.Add(spots[i]);
            }
            Physics.SyncTransforms();
            return spots.Count;
        }

        /// <summary>Çift namlulu uçaksavar kulesi (sabit ToyTankAI): gökyüzüne dik açıyla seri izli mermi atar.</summary>
        private static void CreateAaTurret(Materials m, Transform parent, string name, Vector3 position, float yaw, AircraftController player)
        {
            if (GroundModelUnits.TryInstantiate(GroundModelKind.AaTurret, parent, name, position, yaw, player) != null) return;   // 3D model (Airfix/4)

            GameObject aa = CreateUnitRoot(parent, name, position, yaw, AaScale, new Vector3(0f, 1.6f, 0f), new Vector3(3.4f, 3.2f, 3.4f));
            Transform t = aa.transform;
            Material dark = Mat("Villa_Dark", new Color(0.12f, 0.12f, 0.12f), 0.3f);
            Part(t, PrimitiveType.Cylinder, "Base", new Vector3(0f, 0.3f, 0f), Vector3.zero, new Vector3(3.2f, 0.3f, 3.2f), dark);
            Part(t, PrimitiveType.Cylinder, "Pedestal", new Vector3(0f, 1f, 0f), Vector3.zero, new Vector3(1.2f, 0.7f, 1.2f), m.TankOlive);

            Transform turret = Empty(t, "Turret", new Vector3(0f, 1.7f, 0f));
            Part(turret, PrimitiveType.Cube, "Cradle", new Vector3(0f, 0.5f, 0f), Vector3.zero, new Vector3(2.2f, 1f, 1.6f), m.TankOlive);
            Part(turret, PrimitiveType.Cube, "Shield", new Vector3(0f, 0.9f, 0.95f), Vector3.zero, new Vector3(2.6f, 1.1f, 0.12f), m.TankOlive);
            Transform barrel = Empty(turret, "Barrel", new Vector3(0f, 0.75f, 0.2f));
            Part(barrel, PrimitiveType.Cylinder, "GunL", new Vector3(-0.4f, 0f, 1.4f), new Vector3(90f, 0f, 0f), new Vector3(0.18f, 1.4f, 0.18f), dark);
            Part(barrel, PrimitiveType.Cylinder, "GunR", new Vector3(0.4f, 0f, 1.4f), new Vector3(90f, 0f, 0f), new Vector3(0.18f, 1.4f, 0.18f), dark);
            Part(barrel, PrimitiveType.Cylinder, "Magazine", new Vector3(0f, 0.25f, 0.2f), Vector3.zero, new Vector3(0.6f, 0.3f, 0.6f), dark);
            Transform muzzle = Empty(barrel, "Muzzle", new Vector3(0f, 0f, 2.9f));

            var ai = aa.AddComponent<ToyTankAI>();
            SerializedObject so = ConfigureGunUnit(ai, m, player, turret, barrel, muzzle, 70f, 220, GetMaterialColor(m.TankOlive), 10, 0.45f, 95f, 125f, 1.5f, 2f);
            SetFloat(so, "_moveSpeed", 0f);
            SetFloat(so, "_turretTurnRate", 140f);
            SetFloat(so, "_barrelTurnRate", 110f);
            SetFloat(so, "_minBarrelPitch", 0f);
            SetFloat(so, "_maxBarrelPitch", 88f);
            SetFloat(so, "_aimTolerance", 6f);
            SetFloat(so, "_fireInterval", 1.3f);
            SetInt(so, "_burstCount", 5);
            SetFloat(so, "_burstInterval", 0.09f);
            SetFloat(so, "_aimError", 3f);
            SetInt(so, "_bulletPoolSize", 16);
            SetFloat(so, "_tracerLength", 2f);
            SetFloat(so, "_tracerWidth", 0.12f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Wing_Library perdeleri (adında curtain/perde/drape geçen objeler): bağlı LODGroup'lar kapatılır, ilk dolu LOD seviyesi
        /// görünür bırakılır, alt LOD kopyaları gizlenir (üst üste çizilmesin); occlusion işaretleri ve dinamik occlusion kaldırılır —
        /// perdeler mesafeden bağımsız her zaman çizilir.
        /// </summary>
        private static string ForceLibraryCurtainsVisible(Scene scene)
        {
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform library = wingsGo != null ? wingsGo.transform.Find(LibraryWing) : null;
            if (library == null) return LibraryWing + " yok — atlandı";

            var curtainRenderers = new HashSet<Renderer>();
            foreach (Transform t in library.GetComponentsInChildren<Transform>(true))
            {
                if (!ContainsAny(t.name.ToLowerInvariant(), CurtainWords)) continue;
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true)) curtainRenderers.Add(r);
            }
            if (curtainRenderers.Count == 0) return "çalışma odasında perde objesi bulunamadı";

            int groups = 0, lowerHidden = 0, shown = 0, occlusion = 0;
            var hiddenLower = new HashSet<Renderer>();
            foreach (LODGroup g in library.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] lods = g.GetLODs();
                bool isCurtain = ContainsAny(g.name.ToLowerInvariant(), CurtainWords);
                for (int i = 0; i < lods.Length && !isCurtain; i++)
                {
                    foreach (Renderer r in lods[i].renderers)
                    {
                        if (r != null && curtainRenderers.Contains(r)) { isCurtain = true; break; }
                    }
                }
                if (!isCurtain) continue;

                int keepLevel = -1;
                for (int i = 0; i < lods.Length && keepLevel < 0; i++)
                {
                    foreach (Renderer r in lods[i].renderers)
                    {
                        if (r != null) { keepLevel = i; break; }
                    }
                }
                if (keepLevel >= 0)
                {
                    var keep = new HashSet<Renderer>();
                    foreach (Renderer r in lods[keepLevel].renderers)
                    {
                        if (r != null) keep.Add(r);
                    }
                    for (int i = keepLevel + 1; i < lods.Length; i++)
                    {
                        foreach (Renderer r in lods[i].renderers)
                        {
                            if (r == null || keep.Contains(r)) continue;
                            hiddenLower.Add(r);
                            if (!r.enabled) continue;
                            Undo.RecordObject(r, "Hide Curtain Lower LOD");
                            r.enabled = false;
                            lowerHidden++;
                        }
                    }
                    foreach (Renderer r in keep) curtainRenderers.Add(r);
                }

                if (!g.enabled) continue;
                Undo.RecordObject(g, "Disable Curtain LODGroup");
                g.enabled = false;
                groups++;
            }

            const StaticEditorFlags occlusionFlags = StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic;
            foreach (Renderer r in curtainRenderers)
            {
                if (r == null || hiddenLower.Contains(r)) continue;
                if (!r.enabled)
                {
                    Undo.RecordObject(r, "Show Curtain");
                    r.enabled = true;
                    shown++;
                }
                if (r.allowOcclusionWhenDynamic)
                {
                    Undo.RecordObject(r, "Curtain Dynamic Occlusion");
                    r.allowOcclusionWhenDynamic = false;
                }
                if (r is SkinnedMeshRenderer skinned && !skinned.updateWhenOffscreen)
                {
                    Undo.RecordObject(skinned, "Curtain Skinned Bounds");
                    skinned.updateWhenOffscreen = true;
                }
                StaticEditorFlags f = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                if ((f & occlusionFlags) == 0) continue;
                Undo.RecordObject(r.gameObject, "Curtain Occlusion Static");
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, f & ~occlusionFlags);
                occlusion++;
            }
            return curtainRenderers.Count + " perde Renderer'ı; kapatılan LODGroup " + groups + ", gizlenen alt LOD " + lowerHidden +
                   ", açılan Renderer " + shown + ", occlusion işareti kaldırılan " + occlusion;
        }

        // ================================================================ Hiyerarşi tabanlı düzeltmeler: çalışma odası duvarı, banyo kapısı, üst kat alt plakası

        private const string LibraryGapPanelsName = "Wing_Library_GapPanels";   // önceki (ışın taramalı) sürümün panelleri: silinir
        private const string FloorSealsName = "Airfix_FloorSeals";             // önceki (ışın taramalı) sürümün dolguları: silinir
        private const string SubfloorName = "Airfix_UpperSubfloor";
        private const float WallZoneMargin = 30f;      // oda sınırından 3 m içindeki duvarlar "sınırda" sayılır
        private const float WallMaxThickness = 8f;     // duvar/panel: yatayda en ince ekseni ≤ 0.8 m
        private const float WallMinHeight = 10f;       // ve en az 1 m yüksek
        private const float SubfloorMargin = 2f;       // alt plaka, zemin objesinin kenarlarından 20 cm taşar (birleşim yarıkları)
        private static readonly string[] HierarchyWallWords = { "wall", "panel", "room", "library", "duvar", "wainscot", "partition", "plank", "boards" };
        private static readonly string[] HierarchyWallExcludeWords = { "exitseal", "door", "gate", "window", "frame", "kapı", "kapi" };
        private static readonly string[] BathDoorWords = { "door", "gate", "frame", "kapı", "kapi" };
        private static readonly string[] BathFrameWords = { "frame", "casing", "jamb", "architrave", "trim", "lintel", "molding", "moulding" };
        private static readonly string[] FloorObjectWords = { "upperfloor", "secondfloor", "upper_floor", "second_floor", "floor", "zemin", "parquet", "floorboard" };
        private static readonly string[] FloorObjectExcludeWords = { "ceiling", "rug", "carpet", "skirting", "lamp", "tavan", "halı" };
        private static readonly string[] StairObjectWords = { "stair", "step", "merdiven", "banister" };

        /// <summary>
        /// Çalışma odası siyah boşluğu (hiyerarşiden): Wing_Library altındaki pasif objeler raporlanır; sonra TÜM sahnede (birim kökleri
        /// ve ExitSeal hariç) adı duvar/panel/room/library içeren, pasif (activeSelf == false), duvar biçimli (ince, ≥ 1 m yüksek) ve
        /// çalışma odası sınırına 3 m'den yakın objeler etkinleştirilir. Önceki adımların " [AirfixHidden]" işaretiyle gizlediği aynı bölgedeki
        /// paneller de geri açılır. Bağlantı geçişini kesen objelere dokunulmaz (geçiş kapanmasın).
        /// </summary>
        private static string RepairLibraryWalls(Scene scene)
        {
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform library = wingsGo != null ? wingsGo.transform.Find(LibraryWing) : null;
            if (library == null) return LibraryWing + " yok — atlandı";

            Transform oldPanels = library.Find(LibraryGapPanelsName);
            if (oldPanels != null) Undo.DestroyObjectImmediate(oldPanels.gameObject);
            if (!TryGetCoreBounds(library, out Bounds core)) return "oda sınırı ölçülemedi — atlandı";

            // Wing_Library altındaki pasif objeler (rapor)
            var inactiveInLibrary = new List<string>();
            foreach (Transform t in library.GetComponentsInChildren<Transform>(true))
            {
                if (t != library && !t.gameObject.activeSelf) inactiveInLibrary.Add(t.name);
            }

            Bounds zone = core;
            zone.Expand(new Vector3(WallZoneMargin * 2f, 10f, WallZoneMargin * 2f));
            bool hasPassage = TryGetEntrance(library, wingsGo.transform.Find(LibraryWing + "_ExitSeal"), out Entrance e);
            Bounds passage = default;
            if (hasPassage)
            {
                int axis = e.AlongX ? 0 : 2, tan = e.AlongX ? 2 : 0;
                Vector3 c = Vector3.zero, s = Vector3.zero;
                c[axis] = e.WingFace;
                s[axis] = 20f;
                c[tan] = e.Pass;
                s[tan] = Mathf.Max(1f, e.HalfWidth * 1.8f);
                c.y = (e.Floor + e.Top) * 0.5f;
                s.y = Mathf.Max(1f, e.Top - e.Floor - 2f);
                passage = new Bounds(c, s);
            }

            var activated = new List<string>();
            var restored = new List<string>();
            int blockedByPassage = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (IsGameplayRoot(root.name)) continue;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    string n = t.name.ToLowerInvariant();
                    bool hiddenPanel = t.name.EndsWith(HiddenPanelSuffix, System.StringComparison.Ordinal);
                    if (!hiddenPanel && (t.gameObject.activeSelf || !ContainsAny(n, HierarchyWallWords))) continue;
                    if (ContainsAny(n, HierarchyWallExcludeWords) && !hiddenPanel) continue;
                    if (!TryGetAnyMeshBounds(t, out Bounds b) || !zone.Intersects(b)) continue;
                    if (!hiddenPanel && (Mathf.Min(b.size.x, b.size.z) > WallMaxThickness || b.size.y < WallMinHeight)) continue;
                    if (hasPassage && passage.Intersects(b))
                    {
                        blockedByPassage++;
                        continue;
                    }

                    if (hiddenPanel)
                    {
                        foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                        {
                            Undo.RecordObject(r, "Restore Library Wall");
                            r.enabled = true;
                        }
                        foreach (Collider col in t.GetComponentsInChildren<Collider>(true))
                        {
                            Undo.RecordObject(col, "Restore Library Wall");
                            col.enabled = true;
                        }
                        Undo.RecordObject(t.gameObject, "Restore Library Wall");
                        t.name = t.name.Substring(0, t.name.Length - HiddenPanelSuffix.Length);
                        restored.Add(t.name);
                    }
                    if (!t.gameObject.activeSelf)
                    {
                        Undo.RecordObject(t.gameObject, "Activate Library Wall");
                        t.gameObject.SetActive(true);
                        activated.Add(root.name + "/" + t.name);
                    }
                }
            }
            Physics.SyncTransforms();

            var sb = new System.Text.StringBuilder();
            sb.Append("Wing_Library altında pasif obje: ").Append(inactiveInLibrary.Count);
            AppendNames(sb, inactiveInLibrary, 15);
            sb.Append("; sınırda etkinleştirilen duvar/panel: ").Append(activated.Count);
            AppendNames(sb, activated, 12);
            sb.Append("; geri açılan gizli panel: ").Append(restored.Count);
            AppendNames(sb, restored, 8);
            if (blockedByPassage > 0) sb.Append("; bağlantı geçişini kapatacağı için açılmayan: ").Append(blockedByPassage);
            if (!hasPassage) sb.Append(" (UYARI: giriş okunamadı — geçiş koruması yok)");
            return sb.ToString();
        }

        private static bool IsGameplayRoot(string rootName)
        {
            return rootName == PlayerName || rootName == EnemiesName || rootName == GroundUnitsName || rootName == WingUnitsName ||
                   rootName == MissionUnitsName || rootName == CeramicsRootName || rootName == SwitchesRootName ||
                   rootName == SubfloorName || rootName == FloorSealsName;
        }

        private static void AppendNames(System.Text.StringBuilder sb, List<string> names, int max)
        {
            for (int i = 0; i < names.Count && i < max; i++) sb.Append(i == 0 ? " (" : ", ").Append(names[i]);
            if (names.Count > 0) sb.Append(names.Count > max ? ", …)" : ")");
        }

        /// <summary>
        /// Banyo girişi (hiyerarşiden): konak ve Wing_Bathroom altında adı Door / Gate / Frame içeren objeler listelenir. Kasalar
        /// (frame/casing/jamb …) yerinde kalır; geçiş kesitini kesen kapı / kanat mesh'leri kaldırılır (prefab içindeyse pasif yapılır,
        /// değilse silinir). Ardından geçişi kesen görünmez collider'lar kapatılır — banyo tamamen açık geçiş olur.
        /// </summary>
        private static string RemoveBathroomEntranceDoor(Scene scene)
        {
            if (!TryGetBathroomThreshold(scene, out BathroomThreshold th, out string info)) return info;
            int axis = th.AlongX ? 0 : 2, tan = th.AlongX ? 2 : 0;
            Vector3 c = th.Center, s = Vector3.zero;
            s[axis] = ThresholdRadius * 2f;
            s[tan] = Mathf.Max(1f, (th.HalfWidth - 0.3f) * 2f);
            c.y = (th.Floor + 1f + th.Top - 0.5f) * 0.5f;
            s.y = Mathf.Max(1f, th.Top - th.Floor - 1.5f);
            var passage = new Bounds(c, s);

            GameObject mansionGo = FindSceneRoot(scene, MansionRootName);
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            var searchRoots = new List<Transform>();
            if (mansionGo != null) searchRoots.Add(mansionGo.transform);
            if (wingsGo != null)
            {
                Transform bath = wingsGo.transform.Find(BathroomWing);
                if (bath != null) searchRoots.Add(bath);
            }

            var found = new List<string>();
            var removed = new List<string>();
            var accepted = new HashSet<Transform>();
            foreach (Transform root in searchRoots)
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(false))
                {
                    if (t == null) continue;   // önceki adımda silinen kapının alt objesi
                    string n = t.name.ToLowerInvariant();
                    if (!ContainsAny(n, BathDoorWords) || HasAcceptedAncestor(t, accepted)) continue;
                    if (!TryGetMeshBounds(t, out Bounds b) || !passage.Intersects(b)) continue;
                    found.Add(t.name);
                    if (ContainsAny(n, BathFrameWords)) continue;              // kasa geçişi kapatmaz
                    if (Mathf.Max(b.size.x, b.size.z) > th.HalfWidth * 2f + 15f) continue;   // duvar boyutunda parça değil
                    accepted.Add(t);
                    removed.Add(t.name);
                    if (PrefabUtility.IsPartOfPrefabInstance(t.gameObject) && !PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject))
                    {
                        Undo.RecordObject(t.gameObject, "Hide Bathroom Door");
                        t.gameObject.SetActive(false);
                    }
                    else
                    {
                        Undo.DestroyObjectImmediate(t.gameObject);
                    }
                }
            }
            Physics.SyncTransforms();
            string blockers = DisableBathroomThresholdBlockers(scene, th);

            var sb = new System.Text.StringBuilder(info);
            sb.Append("; girişteki Door/Gate/Frame objeleri: ").Append(found.Count);
            AppendNames(sb, found, 10);
            sb.Append("; kaldırılan kapı/kanat: ").Append(removed.Count);
            AppendNames(sb, removed, 10);
            sb.Append("; ").Append(blockers);
            return sb.ToString();
        }

        /// <summary>
        /// 2. kat alt plakası (hiyerarşiden): konak altında adı UpperFloor / SecondFloor / Floor / Zemin içeren, yatay (≤ 0.6 m kalın,
        /// ≥ 4 m²) zemin objelerinden alt kattan ≥ 1.5 m yukarıdakiler seçilir (alan ağırlıklı en kalabalık kot = 2. kat). Her birinin hemen
        /// altına, kenarlarından 20 cm taşan, zemin yüzeyinin 3 mm altında kalan ve zeminin kendi ahşap materyalini kullanan alt plaka konur;
        /// duvar/merdiven birleşimlerindeki yarıklar kapanır. Merdiven objelerinin (stair/step/merdiven) alanı plakadan kesilir —
        /// merdiven boşluğu açık kalır. Airfix_UpperSubfloor altında; tekrar çalıştırmak silip yeniden kurar.
        /// </summary>
        private static string BuildUpperSubfloor(Scene scene)
        {
            GameObject oldSeals = FindSceneRoot(scene, FloorSealsName);
            if (oldSeals != null) Undo.DestroyObjectImmediate(oldSeals);
            GameObject oldSub = FindSceneRoot(scene, SubfloorName);
            if (oldSub != null) Undo.DestroyObjectImmediate(oldSub);
            GameObject mansionGo = FindSceneRoot(scene, MansionRootName);
            if (mansionGo == null) return MansionRootName + " yok — atlandı";

            var floors = new List<Renderer>();
            var stairs = new List<Bounds>();
            float groundY = float.MaxValue;
            foreach (Renderer r in mansionGo.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || !(r is MeshRenderer)) continue;
                string n = r.name.ToLowerInvariant();
                string parent = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : "";
                Bounds b = r.bounds;
                if (ContainsAny(n, StairObjectWords) || ContainsAny(parent, StairObjectWords))
                {
                    stairs.Add(b);
                    continue;
                }
                if (!(ContainsAny(n, FloorObjectWords) || ContainsAny(parent, FloorObjectWords)) || ContainsAny(n, FloorObjectExcludeWords)) continue;
                if (b.size.y > 6f || b.size.x * b.size.z < 400f) continue;
                floors.Add(r);
                groundY = Mathf.Min(groundY, b.max.y);
            }
            if (floors.Count == 0) return "konakta zemin adlı obje bulunamadı — atlandı";

            // 2. kat kotu: alan ağırlıklı en kalabalık üst yüzey kotu
            var weights = new Dictionary<int, float>();
            foreach (Renderer r in floors)
            {
                Bounds b = r.bounds;
                if (b.max.y < groundY + UpperFloorRise) continue;
                int key = Mathf.RoundToInt(b.max.y);
                weights.TryGetValue(key, out float w);
                weights[key] = w + b.size.x * b.size.z;
            }
            if (weights.Count == 0) return "2. kat zemin objesi bulunamadı (tüm zeminler alt katta) — atlandı";
            int level = 0;
            float bestWeight = -1f;
            foreach (KeyValuePair<int, float> kv in weights)
            {
                if (kv.Value > bestWeight) { bestWeight = kv.Value; level = kv.Key; }
            }

            var root = new GameObject(SubfloorName);
            Undo.RegisterCreatedObjectUndo(root, "Create Upper Subfloor");
            var used = new List<string>();
            var pieces = new List<Rect>();
            int plates = 0, stairCuts = 0;
            for (int f = 0; f < floors.Count; f++)
            {
                Renderer r = floors[f];
                Bounds b = r.bounds;
                if (Mathf.Abs(b.max.y - level) > 3f) continue;
                used.Add(r.name);

                float top = b.max.y - 0.03f - (f % 4) * 0.004f;   // çakışan plakalar titremesin
                float bottom = b.size.y > 0.3f ? Mathf.Max(b.min.y, top - 3f) : top - 0.3f;
                pieces.Clear();
                pieces.Add(Rect.MinMaxRect(b.min.x - SubfloorMargin, b.min.z - SubfloorMargin, b.max.x + SubfloorMargin, b.max.z + SubfloorMargin));
                foreach (Bounds sb in stairs)
                {
                    if (sb.max.y < top - 2f || sb.min.y > top + 2f) continue;   // bu kata ulaşmayan merdiven
                    var cut = Rect.MinMaxRect(sb.min.x, sb.min.z, sb.max.x, sb.max.z);
                    if (SubtractRect(pieces, cut)) stairCuts++;
                }

                Material mat = r.sharedMaterial != null ? r.sharedMaterial : Mat("Airfix_ThresholdWood", new Color(0.16f, 0.09f, 0.05f), 0.35f);
                foreach (Rect p in pieces)
                {
                    if (p.width < 0.5f || p.height < 0.5f) continue;
                    BoxMinMax(root.transform, "Subfloor_" + r.name + "_" + plates, new Vector3(p.xMin, bottom, p.yMin), new Vector3(p.xMax, top, p.yMax), mat, false);
                    plates++;
                }
            }
            // Plakaları örttükleri zeminlerin gerçek yüzeyinin altına indir + çakışanları katmanla (Z-fighting yok; bkz. Airfix/7)
            string layering = LayerSubfloorPlates(root.transform, floors, false);

            var sbOut = new System.Text.StringBuilder();
            sbOut.Append("[").Append(layering).Append("] ");
            sbOut.Append("2. kat kotu ").Append((level / ToyScale).ToString("0.00")).Append(" m; zemin objesi ").Append(used.Count);
            AppendNames(sbOut, used, 10);
            sbOut.Append(" → ").Append(plates).Append(" alt plaka (kenarlardan 20 cm taşar, zemin materyali)");
            sbOut.Append("; merdiven alanı kesilen: ").Append(stairCuts).Append(" (merdiven objesi: ").Append(stairs.Count).Append(")");
            return sbOut.ToString();
        }

        /// <summary>Dikdörtgen listesinden cut alanını çıkarır (her parça en fazla 4 parçaya bölünür). Bir kesim olduysa true.</summary>
        private static bool SubtractRect(List<Rect> pieces, Rect cut)
        {
            bool any = false;
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                Rect p = pieces[i];
                if (!p.Overlaps(cut)) continue;
                any = true;
                pieces.RemoveAt(i);
                float x0 = Mathf.Max(p.xMin, cut.xMin), x1 = Mathf.Min(p.xMax, cut.xMax);
                if (cut.yMin > p.yMin) pieces.Add(Rect.MinMaxRect(p.xMin, p.yMin, p.xMax, cut.yMin));   // alt şerit
                if (cut.yMax < p.yMax) pieces.Add(Rect.MinMaxRect(p.xMin, cut.yMax, p.xMax, p.yMax));   // üst şerit
                float y0 = Mathf.Max(p.yMin, cut.yMin), y1 = Mathf.Min(p.yMax, cut.yMax);
                if (cut.xMin > p.xMin) pieces.Add(Rect.MinMaxRect(p.xMin, y0, x0, y1));                   // sol
                if (cut.xMax < p.xMax) pieces.Add(Rect.MinMaxRect(x1, y0, p.xMax, y1));                   // sağ
            }
            return any;
        }

        /// <summary>Pasif objeler için de çalışır: MeshFilter mesh sınırlarını dünya uzayına çevirip birleştirir.</summary>
        private static bool TryGetAnyMeshBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds lb = mf.sharedMesh.bounds;
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3((i & 1) == 0 ? lb.min.x : lb.max.x, (i & 2) == 0 ? lb.min.y : lb.max.y, (i & 4) == 0 ? lb.min.z : lb.max.z);
                    Vector3 w = m.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        bounds = new Bounds(w, Vector3.zero);
                        any = true;
                    }
                    else bounds.Encapsulate(w);
                }
            }
            return any;
        }
    }
}
