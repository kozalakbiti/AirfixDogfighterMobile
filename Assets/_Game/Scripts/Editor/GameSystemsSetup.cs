using System.Collections.Generic;
using AirfixDogfighter.Audio;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Core;
using AirfixDogfighter.Flight;
using AirfixDogfighter.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// 5. Aşama oyun sistemleri kurucusu (VictorianSceneSetup'ın oda/giriş yardımcılarını kullanır).
    /// Işıklara, Volume'e, uçuş fiziğine ve kameraya dokunmaz.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string SwitchesRootName = "Airfix_DoorSwitches";
        private const string PickupsRootName = "Airfix_Pickups";
        private const string MissionObjectName = "MissionSystem";
        private const string AudioObjectName = "AirfixAudio";
        private const float PanelPlaneTolerance = 0.04f;   // aynı düzlem sayılan yüz farkı (0.4 cm)

        private struct GatedRoom
        {
            public string Wing;
            public string Message;
        }

        private static readonly GatedRoom[] GatedRooms =
        {
            new GatedRoom { Wing = "Wing_Bathroom", Message = "Banyo Kapısı Açıldı!" },
            new GatedRoom { Wing = "Wing_Library", Message = "Kütüphane Kapısı Açıldı!" },
        };

        private static readonly string[] StairWords = { "stair", "merdiven", "staircase", "steps" };
        private static readonly string[] StairExcludeWords = { "rail", "banister", "baluster", "spindle", "carpet", "rod" };
        private static readonly string[] TubWords = { "bathtub", "bath_tub", "bath tub", "tub", "kuvet", "küvet" };
        private static readonly string[] BathWords = { "bath" };
        private static readonly string[] BathExcludeWords = { "bathroom", "mat", "towel", "tile", "room", "robe", "sink" };
        private static readonly string[] ShelfWords = { "bookshelf", "bookcase", "shelf", "shelves", "kitaplik", "kitaplık" };
        private static readonly string[] NoWords = new string[0];

        public static void SetupGameSystems()
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform mansion = null, wingsRoot = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == MansionRootName) mansion = go.transform;
                else if (go.name == WingsRootName) wingsRoot = go.transform;
            }
            GameObject playerGo = GameObject.Find(PlayerName);
            if (mansion == null || wingsRoot == null || playerGo == null)
            {
                Debug.LogWarning("[Airfix] Açık sahnede " + MansionRootName + " / " + WingsRootName + " / " + PlayerName +
                                 " yok; önce oyunu kurup odaları bağlayın.");
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix 5. Aşama Oyun Sistemleri");
            int undoGroup = Undo.GetCurrentGroup();
            var report = new System.Text.StringBuilder();

            // 1. Banyo (ve kütüphane) giriş çevresindeki çift/çakışan duvar panelleri
            foreach (GatedRoom room in GatedRooms)
            {
                Transform wing = wingsRoot.Find(room.Wing);
                if (wing == null) continue;
                var names = new List<string>();
                int hidden = HideDuplicatePanels(wing, wingsRoot, names);
                report.Append("\n  ").Append(room.Wing).Append(": gizlenen çift/çakışan panel ").Append(hidden);
                for (int i = 0; i < names.Count && i < 8; i++) report.Append(i == 0 ? " (" : ", ").Append(names[i]);
                if (names.Count > 0) report.Append(names.Count > 8 ? ", …)" : ")");
            }
            Physics.SyncTransforms();

            // 2. Kapılar + vurularak açılan anahtarlar
            RemoveExisting(SwitchesRootName);
            var switchesRoot = new GameObject(SwitchesRootName);
            Undo.RegisterCreatedObjectUndo(switchesRoot, "Create Door Switches");
            Material gateWood = AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + "/Airfix_DoorTunnelWood.mat");
            if (gateWood == null) gateWood = Mat("Airfix_ThresholdWood", new Color(0.16f, 0.09f, 0.05f), 0.35f);
            int switches = 0;
            foreach (GatedRoom room in GatedRooms)
            {
                Transform wing = wingsRoot.Find(room.Wing);
                if (wing == null)
                {
                    report.Append("\n  ").Append(room.Wing).Append(": oda yok — kapı/anahtar atlandı");
                    continue;
                }
                Transform seal = wingsRoot.Find(room.Wing + "_ExitSeal");
                if (!TryGetEntrance(wing, seal, out Entrance e))
                {
                    report.Append("\n  ").Append(room.Wing).Append(": giriş (ExitSeal) bulunamadı — kapı/anahtar atlandı");
                    continue;
                }
                string side = BuildGateAndSwitch(switchesRoot.transform, mansion, wing, e, room, gateWood);
                report.Append("\n  ").Append(room.Wing).Append(": kapalı kapı + anahtar (").Append(side).Append(")");
                switches++;
            }

            // 3. Airfix power-up kutuları
            RemoveExisting(PickupsRootName);
            var pickupsRoot = new GameObject(PickupsRootName);
            Undo.RegisterCreatedObjectUndo(pickupsRoot, "Create Pickups");
            Vector3 playerPos = playerGo.transform.position;
            Transform bathroom = wingsRoot.Find("Wing_Bathroom"), library = wingsRoot.Find("Wing_Library");
            report.Append("\n  Kutular: ")
                  .Append(PlaceChandelierPickup(pickupsRoot.transform, mansion, playerGo.transform)).Append("; ")
                  .Append(PlaceStairPickup(pickupsRoot.transform, mansion)).Append("; ")
                  .Append(PlaceTubPickup(pickupsRoot.transform, bathroom)).Append("; ")
                  .Append(PlaceShelfPickup(pickupsRoot.transform, library));

            // 4. Görev sistemi + HUD, prosedürel ses
            RemoveExisting(MissionObjectName);
            var missionGo = new GameObject(MissionObjectName);
            Undo.RegisterCreatedObjectUndo(missionGo, "Create Mission System");
            var mission = missionGo.AddComponent<MissionManager>();
            var hud = missionGo.AddComponent<MissionHUD>();
            var hudSo = new SerializedObject(hud);
            SetObject(hudSo, "_mission", mission);
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            RemoveExisting(AudioObjectName);
            var audioGo = new GameObject(AudioObjectName);
            Undo.RegisterCreatedObjectUndo(audioGo, "Create Audio");
            var audio = audioGo.AddComponent<AirfixAudioManager>();
            var audioSo = new SerializedObject(audio);
            SetObject(audioSo, "_player", playerGo.GetComponent<AircraftController>());
            audioSo.ApplyModifiedPropertiesWithoutUndo();
            bool hasListener = Object.FindAnyObjectByType<AudioListener>() != null;

            Undo.CollapseUndoOperations(undoGroup);
            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);
            Debug.Log("[Airfix] 5. Aşama kuruldu: " + switches + " kapı anahtarı, " + pickupsRoot.transform.childCount + " Airfix kutusu, " +
                      MissionObjectName + " (görev + HUD), " + AudioObjectName + " (prosedürel ses)." + report +
                      (hasListener ? "" : "\n  UYARI: sahnede AudioListener yok; sesler duyulmaz (ana kameraya eklenmeli).") + "\n" +
                      (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        // ---------------------------------------------------------------- 1. Çift / çakışan paneller

        /// <summary>
        /// Odanın giriş çevresinde (girişten 4 m içeri, kenarlardan 4 m) z-fighting yapan yüzeyleri bulur ve çakışan kopyanın
        /// Renderer'ını kapatır:
        ///  • Aynı sınırlara sahip çift mesh (merkez ve boyut 0.6 cm içinde) → hacmi büyük olan (dıştaki) kapanır.
        ///  • Aynı yöne bakan dikey yüzleri aynı düzlemde (0.4 cm) olup en az %50 örtüşen iki parça → küçük olan kapanır.
        /// Zıt yöne bakan (sırt sırta) yüzler ve zemin/halı gibi yatay yüzeyler dikkate alınmaz.
        /// </summary>
        private static int HideDuplicatePanels(Transform wing, Transform wingsRoot, List<string> names)
        {
            Bounds region;
            Transform seal = wingsRoot.Find(wing.name + "_ExitSeal");
            if (TryGetEntrance(wing, seal, out Entrance e))
            {
                Vector3 center = EntrancePoint(e, e.WingFace + e.Sign * 20f, e.Pass, (e.Floor + e.Top) * 0.5f);
                Vector3 size = EntrancePoint(e, 44f, e.HalfWidth * 2f + 80f, e.Top - e.Floor + 40f);
                region = new Bounds(center, size);
            }
            else if (!TryGetCoreBounds(wing, out region))
            {
                return 0;
            }

            var renderers = new List<Renderer>();
            var bounds = new List<Bounds>();
            foreach (MeshRenderer r in wing.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!r.enabled) continue;
                Bounds b = r.bounds;
                if (b.size.y < 1f || Mathf.Max(b.size.x, b.size.z) > MaxCoreExtent || !region.Intersects(b)) continue;
                renderers.Add(r);
                bounds.Add(b);
            }

            var hide = new HashSet<Renderer>();
            int n = renderers.Count;

            // Çift mesh'ler
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if ((bounds[i].center - bounds[j].center).sqrMagnitude > 0.06f * 0.06f) continue;
                    Vector3 ds = bounds[i].size - bounds[j].size;
                    if (Mathf.Abs(ds.x) > 0.06f || Mathf.Abs(ds.y) > 0.06f || Mathf.Abs(ds.z) > 0.06f) continue;
                    if (hide.Contains(renderers[i]) || hide.Contains(renderers[j])) continue;
                    hide.Add(Volume(bounds[j]) >= Volume(bounds[i]) ? renderers[j] : renderers[i]);
                }
            }

            // Aynı düzlemde, aynı yöne bakan, örtüşen dikey yüzler
            for (int axis = 0; axis <= 2; axis += 2)
            {
                int other = axis == 0 ? 2 : 0;
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (hide.Contains(renderers[i])) continue;
                        float fi = sideSign > 0 ? bounds[i].max[axis] : bounds[i].min[axis];
                        for (int j = i + 1; j < n; j++)
                        {
                            if (hide.Contains(renderers[j])) continue;
                            float fj = sideSign > 0 ? bounds[j].max[axis] : bounds[j].min[axis];
                            if (Mathf.Abs(fi - fj) > PanelPlaneTolerance) continue;

                            float ow = Overlap(bounds[i].min[other], bounds[i].max[other], bounds[j].min[other], bounds[j].max[other]);
                            float oh = Overlap(bounds[i].min.y, bounds[i].max.y, bounds[j].min.y, bounds[j].max.y);
                            if (ow <= 0.5f || oh <= 0.5f) continue;
                            float ai = bounds[i].size[other] * bounds[i].size.y, aj = bounds[j].size[other] * bounds[j].size.y;
                            if (ow * oh < 0.5f * Mathf.Min(ai, aj)) continue;
                            hide.Add(aj <= ai ? renderers[j] : renderers[i]);
                            if (hide.Contains(renderers[i])) break;
                        }
                    }
                }
            }

            foreach (Renderer r in hide)
            {
                Undo.RecordObject(r, "Hide Duplicate Panel");
                r.enabled = false;
                names.Add(r.name);
            }
            return hide.Count;
        }

        private static float Volume(Bounds b) => b.size.x * b.size.y * b.size.z;

        private static float Overlap(float a0, float a1, float b0, float b1) => Mathf.Min(a1, b1) - Mathf.Max(a0, b0);

        // ---------------------------------------------------------------- 2. Kapı + anahtar

        /// <summary>
        /// Giriş tünelinin ortasına kapalı kapı (varsa "Free Wood Door Pack" prefab'ı, yoksa düz ahşap kanat) ve konak tarafındaki
        /// duvara, geçişin yanına DoorSwitchTarget koyar. Anahtar duvarı ışınla bulunur; bulunamazsa konak yüzünün 2 birim içine konur.
        /// </summary>
        private static string BuildGateAndSwitch(Transform root, Transform mansion, Transform wing, Entrance e, GatedRoom room, Material wood)
        {
            float gap = WingSillGap + ReadEntranceGap(wing, out _);
            float mansionFace = e.WingFace - e.Sign * gap;
            float hw = e.HalfWidth;
            var notes = new List<string>();
            Transform gateLeaf = CreateGateLeaf(root, room.Wing, e, FitToMansionFrame(mansion, e, gap), RoomCenter(wing), wood, notes, out float openSign);

            // Konaktan odaya yön; anahtar konak içinde, duvara yaslı, odaya (oyuncuya) bakar
            Vector3 outward = (e.AlongX ? Vector3.right : Vector3.forward) * e.Sign;
            Vector3 position = default;
            string side = "duvar bulunamadı, kapı önüne";
            bool found = false;
            for (int s = 1; s >= -1 && !found; s -= 2)
            {
                Vector3 origin = EntrancePoint(e, mansionFace - e.Sign * 25f, e.Pass + s * (hw + 4f), e.Floor + 13f);
                if (!RaycastSolid(origin, outward, 30f, out RaycastHit hit) || !hit.collider.transform.IsChildOf(mansion) || hit.distance < 5f) continue;
                position = hit.point - outward * 0.05f;
                side = (s > 0 ? "sağ" : "sol") + " duvarda";
                found = true;
            }
            if (!found) position = EntrancePoint(e, mansionFace - e.Sign * 2f, e.Pass + hw + 4f, e.Floor + 13f);

            var switchGo = new GameObject(room.Wing + "_Switch");
            Undo.RegisterCreatedObjectUndo(switchGo, "Create Door Switch");
            switchGo.transform.SetParent(root, false);
            switchGo.transform.SetPositionAndRotation(position, Quaternion.LookRotation(-outward, Vector3.up));
            var sw = switchGo.AddComponent<DoorSwitchTarget>();
            var so = new SerializedObject(sw);
            so.FindProperty("_openMessage").stringValue = room.Message;
            so.ApplyModifiedPropertiesWithoutUndo();
            AssignDoor(sw, gateLeaf, openSign);
            return side + "; " + string.Join(", ", notes);
        }

        // ---------------------------------------------------------------- Hazır ahşap kapı prefab'ı

        private static readonly string[] DoorPackFolderWords = { "free wood door pack", "freewooddoorpack" };
        private static readonly string[] DoorPrefabExcludeWords = { "frame", "handle", "knob", "hinge", "lock", "trim", "casing" };
        private static readonly string[] DoorFrameWords = { "frame", "casing", "jamb", "architrave", "trim", "doorway", "kasa" };

        /// <summary>
        /// "Airfix/Kapıları Ahşap Kapı Prefab'ıyla Değiştir": Banyo ve Kütüphane geçişlerindeki düz (UV'si bozuk) kapı kanatlarını
        /// siler, yerine Free Wood Door Pack prefab'ını geçişe tam oturtur ve kapı anahtarının kapı referansını yeni kanada bağlar.
        /// Anahtarlara, vazolara, ödüllere, ışıklara ve uçuşa dokunmaz.
        /// </summary>
        public static void ReplaceGatesWithDoorPrefab()
        {
            if (FindDoorPrefab(out _) == null)
            {
                Debug.LogWarning("[Airfix] Assets/ altında 'Free Wood Door Pack' klasöründe adında 'door' geçen prefab bulunamadı; kapılar değiştirilmedi.");
                return;
            }
            RunSceneFix("Airfix Kapıları Prefab'la Değiştir", "Kapılar değiştirildi", false);
        }

        /// <summary>
        /// "Airfix/Kütüphane Tavanını Kapat + Kapıları Kasaya Hizala": Wing_Library'nin açık tavanına konak tavanı dokusunda,
        /// collider'lı tavan paneli koyar; Banyo/Kütüphane kapı kanatlarını konağın kapı kasasına hizalayarak yeniden kurar ve
        /// anahtarlara kapalı duruşu kaydeder. Motor sesine, ışıklara, uçuşa ve silahlara dokunmaz.
        /// </summary>
        public static void FixLibraryCeilingAndDoors()
        {
            RunSceneFix("Airfix Kütüphane Tavanı + Kapı Hizası", "Kütüphane tavanı ve kapılar", true);
        }

        private static void RunSceneFix(string undoName, string title, bool closeCeiling)
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform wingsRoot = null, switchesRoot = null, mansion = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == WingsRootName) wingsRoot = go.transform;
                else if (go.name == SwitchesRootName) switchesRoot = go.transform;
                else if (go.name == MansionRootName) mansion = go.transform;
            }
            if (wingsRoot == null || switchesRoot == null)
            {
                Debug.LogWarning("[Airfix] Açık sahnede " + WingsRootName + " / " + SwitchesRootName + " yok; önce '5. Aşama: Oyun Sistemlerini Kur' çalıştırın.");
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            int undoGroup = Undo.GetCurrentGroup();
            var report = new System.Text.StringBuilder();

            if (closeCeiling) report.Append("\n  Wing_Library tavanı: ").Append(CloseLibraryCeiling(wingsRoot, mansion));
            Physics.SyncTransforms();
            RebuildGates(wingsRoot, switchesRoot, mansion, report);

            Physics.SyncTransforms();
            Undo.CollapseUndoOperations(undoGroup);
            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);
            Debug.Log("[Airfix] " + title + ":" + report + "\n" + (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        private static void RebuildGates(Transform wingsRoot, Transform switchesRoot, Transform mansion, System.Text.StringBuilder report)
        {
            Material fallbackWood = Mat("Airfix_ThresholdWood", new Color(0.16f, 0.09f, 0.05f), 0.35f);
            foreach (GatedRoom room in GatedRooms)
            {
                report.Append("\n  ").Append(room.Wing).Append(" kapısı: ");
                Transform wing = wingsRoot.Find(room.Wing);
                Transform seal = wingsRoot.Find(room.Wing + "_ExitSeal");
                Transform switchT = switchesRoot.Find(room.Wing + "_Switch");
                if (wing == null || switchT == null || !TryGetEntrance(wing, seal, out Entrance e))
                {
                    report.Append("oda / anahtar / giriş bulunamadı — atlandı");
                    continue;
                }

                RemoveGate(switchesRoot, room.Wing);
                var notes = new List<string>();
                float gap = WingSillGap + ReadEntranceGap(wing, out _);
                Transform leaf = CreateGateLeaf(switchesRoot, room.Wing, e, FitToMansionFrame(mansion, e, gap), RoomCenter(wing), fallbackWood, notes, out float openSign);

                var sw = switchT.GetComponent<DoorSwitchTarget>();
                if (sw != null) AssignDoor(sw, leaf, openSign);
                report.Append(string.Join(", ", notes));
            }
        }

        // ---------------------------------------------------------------- Kütüphane tavanı

        private const string LibraryCeilingName = "Wing_Library_Ceiling";
        private const float CeilingTileSize = 20f;   // doku tekrarı: 2 m'de bir (dev tek karo/bozuk UV olmasın)
        private static readonly string[] CeilingMaterialWords = { "ceiling", "tavan", "wood", "oak", "walnut", "mahogany", "timber" };

        /// <summary>
        /// Wing_Library'nin sınırının üst hizasına, odayı 0.5 birim taşarak tamamen örten 1.5 birim kalın tavan paneli koyar
        /// (BoxCollider'lı: uçak tavandan çıkamaz). Materyal: konakta adı tavan/ceiling olan yüzeylerde en geniş alanı kaplayan
        /// materyalin kopyası (Airfix_LibraryCeiling.mat), dokusu panel boyutuna göre döşenir.
        /// </summary>
        private static string CloseLibraryCeiling(Transform wingsRoot, Transform mansion)
        {
            Transform library = wingsRoot.Find("Wing_Library");
            if (library == null || !TryGetCoreBounds(library, out Bounds b)) return "Wing_Library bulunamadı — atlandı";

            Transform old;
            while ((old = wingsRoot.Find(LibraryCeilingName)) != null) Undo.DestroyObjectImmediate(old.gameObject);

            Vector3 min = new Vector3(b.min.x - 0.5f, b.max.y, b.min.z - 0.5f);
            Vector3 max = new Vector3(b.max.x + 0.5f, b.max.y + 1.5f, b.max.z + 0.5f);
            Material material = CeilingMaterial(mansion, new Vector2(max.x - min.x, max.z - min.z), out string source);
            GameObject panel = BoxMinMax(wingsRoot, LibraryCeilingName, min, max, material, false, true);
            Undo.RegisterCreatedObjectUndo(panel, "Create Library Ceiling");
            return "tavan paneli + BoxCollider (" + ((max.x - min.x) / ToyScale).ToString("0.0") + "×" + ((max.z - min.z) / ToyScale).ToString("0.0") +
                   " m, y=" + b.max.y.ToString("0.0") + ", materyal: " + source + ")";
        }

        private static Material CeilingMaterial(Transform mansion, Vector2 panelSize, out string source)
        {
            Material best = null;
            if (mansion != null)
            {
                var area = new Dictionary<Material, float>();
                foreach (MeshRenderer r in mansion.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled || !NameHas(r.transform, CeilingWords)) continue;
                    float a = r.bounds.size.x * r.bounds.size.z;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        area.TryGetValue(m, out float s);
                        area[m] = s + a;
                    }
                }
                float bestArea = 0f;
                foreach (KeyValuePair<Material, float> kv in area)
                {
                    if (kv.Value <= bestArea) continue;
                    best = kv.Key;
                    bestArea = kv.Value;
                }
                if (best == null) best = MostUsedMaterial(mansion, CeilingMaterialWords, false);
            }
            if (best == null)
            {
                source = "konak tavanı bulunamadı → düz koyu ahşap";
                return Mat("Airfix_ThresholdWood", new Color(0.16f, 0.09f, 0.05f), 0.35f);
            }

            string path = MaterialFolder + "/Airfix_LibraryCeiling.mat";
            var copy = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (copy == null)
            {
                EnsureFolder(MaterialFolder);
                copy = new Material(best) { name = "Airfix_LibraryCeiling" };
                AssetDatabase.CreateAsset(copy, path);
            }
            else
            {
                Undo.RecordObject(copy, "Library Ceiling Material");
                copy.shader = best.shader;
                copy.CopyPropertiesFromMaterial(best);
            }
            if (copy.HasProperty("_BaseMap"))
            {
                copy.SetTextureScale("_BaseMap", new Vector2(Mathf.Max(1f, panelSize.x / CeilingTileSize), Mathf.Max(1f, panelSize.y / CeilingTileSize)));
                copy.SetTextureOffset("_BaseMap", Vector2.zero);
            }
            EditorUtility.SetDirty(copy);
            AssetDatabase.SaveAssets();
            source = "'" + best.name + "' (döşenmiş kopya)";
            return copy;
        }

        private static void RemoveGate(Transform switchesRoot, string wing)
        {
            string[] names = { wing + "_DoorHinge", wing + "_Gate", wing + "_GateLeaf" };
            foreach (string n in names)
            {
                Transform t;
                while ((t = switchesRoot.Find(n)) != null) Undo.DestroyObjectImmediate(t.gameObject);
            }
        }

        /// <summary>Assets/ altında yolu "Free Wood Door Pack" içeren, adında "door" geçen (kasa/kol vb. olmayan) ilk prefab.</summary>
        private static GameObject FindDoorPrefab(out string path)
        {
            path = null;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                string lower = p.ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');
                if (!ContainsAny(lower, DoorPackFolderWords) && !ContainsAny(lower.Replace(" ", ""), DoorPackFolderWords)) continue;
                string file = System.IO.Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
                if (!file.Contains("door") || ContainsAny(file, DoorPrefabExcludeWords)) continue;
                if (path == null || string.CompareOrdinal(p, path) < 0) path = p;
            }
            return path != null ? AssetDatabase.LoadAssetAtPath<GameObject>(path) : null;
        }

        /// <summary>Kapı kanadının oturacağı hedef: merkez (dünya), genişlik (teğet), yükseklik, en fazla kalınlık (giriş normali).</summary>
        private struct GateFit
        {
            public Vector3 Center;
            public float Width, Height, MaxThick;
            public string Source;
        }

        /// <summary>Eski yerleşim: tünelin ortası, geçiş genişliği × eşik–lento.</summary>
        private static GateFit FitInTunnel(Entrance e, float gap)
        {
            float mansionFace = e.WingFace - e.Sign * gap;
            float bottom = e.Floor + 0.06f, top = e.Top + 0.04f;
            return new GateFit
            {
                Center = EntrancePoint(e, (mansionFace + e.WingFace) * 0.5f, e.Pass, (bottom + top) * 0.5f),
                Width = e.HalfWidth * 2f + 0.08f,
                Height = top - bottom,
                MaxThick = Mathf.Max(0.3f, gap - 0.3f),
                Source = "tünel ortası"
            };
        }

        /// <summary>
        /// Kanadı konağın kapı kasasına hizalar. Girişin konak tarafında (dış yüzden 2 m içeriye kadar) arar:
        ///  • Konağın gizlenmiş (Renderer'ları kapalı) asıl kapı kanadı → yeni kanat onun ölçüsüne ve yerine oturur
        ///    (kasanın açıklığını tam örter).
        ///  • Kapı kasası (DoorFrame / casing / jamb…) → kanadın merkez düzlemi = kasanın merkez düzlemi, genişlik/yükseklik kasanın içinde,
        ///    kalınlık kasa derinliğini geçmez (öne/yana taşmaz).
        /// Hiçbiri yoksa tünel ortası kullanılır.
        /// </summary>
        private static GateFit FitToMansionFrame(Transform mansion, Entrance e, float gap)
        {
            GateFit fit = FitInTunnel(e, gap);
            if (mansion == null) return fit;

            int axis = e.AlongX ? 0 : 2, tan = e.AlongX ? 2 : 0;
            float mansionFace = e.WingFace - e.Sign * gap;
            var region = new Bounds(EntrancePoint(e, mansionFace - e.Sign * 9f, e.Pass, (e.Floor + e.Top) * 0.5f),
                                    EntrancePoint(e, 22f, e.HalfWidth * 2f + 14f, e.Top - e.Floor + 12f));

            Bounds leafB = default, frameB = default;
            bool hasLeaf = false, hasFrame = false;
            float bestLeaf = float.MaxValue, bestFrame = float.MaxValue;
            foreach (Transform t in mansion.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                bool frameName = (n.Contains("door") || n.Contains("kasa")) && ContainsAny(n, DoorFrameWords) && !ContainsAny(n, FrameExcludeWords);
                bool leafName = !frameName && n.Contains("door") && !ContainsAny(n, DoorExcludeWords) && !ContainsAny(n, FrameWords);
                if (!frameName && !leafName) continue;
                if (!TryGetMeshBounds(t, out Bounds b) || !region.Intersects(b)) continue;
                float d = Mathf.Abs(b.center[tan] - e.Pass);

                if (frameName)
                {
                    if (b.size[tan] < e.HalfWidth * 1.6f || b.size[tan] > e.HalfWidth * 2f + 24f || d >= bestFrame) continue;
                    frameB = b;
                    bestFrame = d;
                    hasFrame = true;
                    continue;
                }

                // Asıl kapı kanadı: konağa bağlanırken gizlendi (tüm Renderer'ları kapalı), ince ve geçiş kadar geniş
                if (!AllRenderersDisabled(t) || b.size[axis] > 4f || b.size[tan] < e.HalfWidth || d >= bestLeaf) continue;
                leafB = b;
                bestLeaf = d;
                hasLeaf = true;
            }

            if (!hasLeaf && !hasFrame) return fit;

            Vector3 c = fit.Center;
            float bottom = c.y - fit.Height * 0.5f, top = c.y + fit.Height * 0.5f;
            if (hasLeaf)
            {
                c[tan] = leafB.center[tan];
                c[axis] = leafB.center[axis];
                fit.Width = leafB.size[tan];
                bottom = Mathf.Max(e.Floor + 0.06f, leafB.min.y);
                top = leafB.max.y;
                fit.MaxThick = Mathf.Max(0.3f, leafB.size[axis]);
                fit.Source = "konağın asıl kapı kanadı yerinde";
            }
            if (hasFrame)
            {
                c[axis] = frameB.center[axis];                                         // kasanın merkez düzlemi
                if (!hasLeaf)
                {
                    c[tan] = frameB.center[tan];
                    fit.Width = Mathf.Min(fit.Width, frameB.size[tan] - 0.6f);
                    top = Mathf.Min(top, frameB.max.y - 0.3f);
                }
                fit.MaxThick = Mathf.Min(fit.MaxThick, Mathf.Max(0.3f, frameB.size[axis] * 0.8f));   // kasa derinliğini geçmesin
                fit.Source = hasLeaf ? "konağın asıl kapı kanadı yerinde, kasa merkez düzleminde" : "konak kapı kasasının merkez düzleminde";
            }
            c.y = (bottom + top) * 0.5f;
            fit.Height = top - bottom;
            fit.Center = c;
            return fit;
        }

        private static bool AllRenderersDisabled(Transform t)
        {
            Renderer[] renderers = t.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return false;
            foreach (Renderer r in renderers)
            {
                if (r.enabled) return false;
            }
            return true;
        }

        /// <summary>
        /// Anahtara menteşeyi (DoorHinge), açılma işaretini ve kapalı dünya duruşunu yazar. DoorSwitchTarget doğrudan bu objeyi
        /// kendi pivotu (menteşe ekseni) etrafında döndürür; oyun başında bu duruşa zorlar.
        /// </summary>
        private static void AssignDoor(DoorSwitchTarget sw, Transform hinge, float openSign)
        {
            var so = new SerializedObject(sw);
            SetObject(so, "_door", hinge);
            so.FindProperty("_hingeIsPivot").boolValue = true;
            so.FindProperty("_openSign").floatValue = openSign;
            so.FindProperty("_hasClosedPose").boolValue = true;
            so.FindProperty("_closedPosition").vector3Value = hinge.position;
            so.FindProperty("_closedRotation").quaternionValue = hinge.rotation;
            so.ApplyModifiedProperties();
        }

        /// <summary>
        /// Kapıyı kurar ve menteşe objesini döndürür:
        ///  1. Kanat (Free Wood Door Pack prefab'ı; yoksa düz ahşap) "<oda>_Gate" sarmalayıcısında, Renderer sınırları ölçülerek
        ///     hedefe (GateFit: kasa açıklığı) milimetrik ölçeklenir ve ortalanır; paketin kendi kasası silinir.
        ///  2. "<oda>_DoorHinge" (dönüşsüz, ölçeksiz) oluşturulur: konaktan odaya bakan biri için kasanın SOL iç pervazında,
        ///     kanadın oda tarafı yüzünde, eşik hizasında. Kanat bunun altına alınır.
        ///  3. Açılma işareti, serbest kenarın odanın gerçek merkezine doğru (salona değil) gideceği şekilde hesaplanır.
        /// </summary>
        private static Transform CreateGateLeaf(Transform root, string wing, Entrance e, GateFit fit, Vector3 roomCenter,
            Material fallbackWood, List<string> notes, out float openSign)
        {
            notes.Add(fit.Source);
            Transform leaf = BuildLeaf(root, wing, e, fit, fallbackWood, notes);
            return WrapInHinge(root, wing, leaf, e, fit, roomCenter, notes, out openSign);
        }

        private static Transform BuildLeaf(Transform root, string wing, Entrance e, GateFit fit, Material fallbackWood, List<string> notes)
        {
            GameObject prefab = FindDoorPrefab(out string prefabPath);
            if (prefab == null)
            {
                Vector3 half = EntrancePoint(e, Mathf.Min(0.5f, fit.MaxThick) * 0.5f, fit.Width * 0.5f, fit.Height * 0.5f);
                GameObject plain = BoxMinMax(root, wing + "_Gate", fit.Center - half, fit.Center + half, fallbackWood, false, false);
                Undo.RegisterCreatedObjectUndo(plain, "Create Gate");
                notes.Add("Free Wood Door Pack bulunamadı → düz ahşap kanat");
                return plain.transform;
            }

            var wrapper = new GameObject(wing + "_Gate");
            Undo.RegisterCreatedObjectUndo(wrapper, "Create Gate");
            wrapper.transform.SetParent(root, false);

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Undo.RegisterCreatedObjectUndo(inst, "Create Door Prefab");
            inst.transform.SetParent(wrapper.transform, false);
            inst.transform.localPosition = Vector3.zero;
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            EnsureUrpMaterials(inst, notes);

            // Paket kasası varsa: kanadı sarmalayıcıya al, kasayı sil (konağın kasası var; çift kasa öne/yana taşar)
            Transform separate = FindSeparateLeaf(inst.transform);
            if (separate != null)
            {
                separate.SetParent(wrapper.transform, true);
                Undo.DestroyObjectImmediate(inst);
                notes.Add("paketin kasası kaldırıldı (konak kasası kullanılıyor)");
            }

            // Renderer sınırları (sarmalayıcı uzayı = dünya eksenleri): ince yatay eksen kalınlık, geniş eksen kanat genişliği
            if (!TryGetRendererBounds(wrapper.transform, out Bounds b0))
            {
                notes.Add("prefab'da görünür mesh yok");
                b0 = new Bounds(Vector3.zero, Vector3.one);
            }
            bool thinIsX = b0.size.x < b0.size.z;
            float localWidth = Mathf.Max(0.01f, thinIsX ? b0.size.z : b0.size.x);
            float localThick = Mathf.Max(0.01f, thinIsX ? b0.size.x : b0.size.z);
            float fw = fit.Width / localWidth, fh = fit.Height / Mathf.Max(0.01f, b0.size.y);
            float thick = Mathf.Min(localThick * (fw + fh) * 0.5f, fit.MaxThick);
            float ft = thick / localThick;
            wrapper.transform.localScale = thinIsX ? new Vector3(ft, fh, fw) : new Vector3(fw, fh, ft);
            wrapper.transform.rotation = Quaternion.Euler(0f, thinIsX == e.AlongX ? 0f : 90f, 0f);

            // Ölçekten sonra sınır merkezi hedef merkeze (kasa açıklığının ortası) taşınır
            TryGetRendererBounds(wrapper.transform, out Bounds b1);
            wrapper.transform.position += fit.Center - b1.center;

            foreach (Transform t in wrapper.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            EnsureLeafCollider(wrapper.transform);
            notes.Add("prefab '" + System.IO.Path.GetFileNameWithoutExtension(prefabPath) + "' " +
                      (fit.Width / ToyScale).ToString("0.00") + "×" + (fit.Height / ToyScale).ToString("0.00") + " m");
            return wrapper.transform;
        }

        // ---------------------------------------------------------------- Kulp yönü + banyo kasa oturtma

        private const string HandleFlipMarker = "Airfix_HandleFlipped";
        private static readonly string[] HandleWords = { "handle", "knob", "kulp", "lever", "pull", "grip" };

        /// <summary>
        /// Savaş sahnesi kapı düzeltmeleri ("Airfix/2. Savaş Sahnesini Güncelle" çağırır; kaydetmez):
        ///  1. Wing_Library: menteşe yerinde kalır; kulp menteşe tarafındaysa yalnızca kanat mesh'i Y'de 180° çevrilir (bir kez).
        ///  2. Sahnedeki TÜM DoorSwitchTarget'lar taranır; Wing_Library'ye ait olmayan her anahtarın kapısı (banyo) adına/giriş verisine
        ///     bakılmaksızın, kapının/anahtarın hemen önündeki konak kapı kasasının (DoorFrame) iç açıklığına milimetrik oturtulur.
        /// Her adım ayrı try/catch'te: bir hata olsa da rapor satırı her kapı için yazılır.
        /// </summary>
        private static string FixBattleDoors(Scene scene)
        {
            Transform wingsRoot = null, switchesRoot = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == WingsRootName) wingsRoot = go.transform;
                else if (go.name == SwitchesRootName) switchesRoot = go.transform;
            }
            var report = new System.Text.StringBuilder();

            // Tüm anahtarlar: kütüphane / diğerleri
            var others = new List<DoorSwitchTarget>();
            DoorSwitchTarget library = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                foreach (DoorSwitchTarget sw in go.GetComponentsInChildren<DoorSwitchTarget>(true))
                {
                    Transform door = DoorOf(sw);
                    bool isLibrary = sw.name.Contains("Wing_Library") || (door != null && door.name.Contains("Wing_Library"));
                    if (isLibrary && library == null) library = sw;
                    else if (!isLibrary) others.Add(sw);
                }
            }

            // 1. Kütüphane kulpu
            report.Append("\n  Wing_Library: ");
            try
            {
                Transform libHinge = library != null ? DoorOf(library) : null;
                report.Append(libHinge != null && libHinge.name.EndsWith("_DoorHinge")
                    ? FlipLeafIfHandleAtHinge(libHinge, true)
                    : "DoorHinge yok — kulp adımı atlandı");
            }
            catch (System.Exception ex)
            {
                report.Append("HATA: ").Append(ex.Message);
            }

            // 2. Kütüphane dışındaki kapılar (banyo)
            Vector3? libraryDoor = null;
            if (library != null && DoorOf(library) != null && TryGetRendererBounds(DoorOf(library), out Bounds lb)) libraryDoor = lb.center;
            if (others.Count == 0) report.Append("\n  Banyo: sahnede Wing_Library dışında DoorSwitchTarget yok — önce oyun sistemlerini kurun");
            foreach (DoorSwitchTarget sw in others)
            {
                report.Append("\n  ").Append(sw.name).Append(": ");
                try
                {
                    report.Append(SeatDoorInFrontFrame(scene, sw, wingsRoot, switchesRoot, libraryDoor));
                }
                catch (System.Exception ex)
                {
                    report.Append("HATA: ").Append(ex.Message);
                    Debug.LogException(ex);
                }
            }
            Physics.SyncTransforms();
            return report.ToString();
        }

        private static Transform DoorOf(DoorSwitchTarget sw)
        {
            var so = new SerializedObject(sw);
            SerializedProperty p = so.FindProperty("_door");
            return p != null ? p.objectReferenceValue as Transform : null;
        }

        /// <summary>
        /// Menteşenin altındaki kanadı (sarmalayıcı) sınır merkezi etrafında 180° çevirir ve aynı sınır merkezine geri oturtur.
        /// Kulp adından bulunursa yalnızca menteşe tarafındaysa çevrilir; bulunamazsa flipIfUnknown'a göre. İşaret objesiyle bir kez.
        /// </summary>
        private static string FlipLeafIfHandleAtHinge(Transform hinge, bool flipIfUnknown)
        {
            if (hinge.childCount == 0) return "kanat yok";
            Transform leaf = hinge.GetChild(0);
            if (leaf.Find(HandleFlipMarker) != null) return "kanat zaten çevrilmiş (kulp serbest kenarda)";
            if (!TryGetRendererBounds(leaf, out Bounds b)) return "kanatta görünür mesh yok";

            int tan = b.size.x >= b.size.z ? 0 : 2;
            bool flip = flipIfUnknown;
            string why = "kulp parçası adından bulunamadı → istenen 180° çevirme uygulandı";
            if (TryGetHandleBounds(leaf, out Bounds handle))
            {
                bool atHinge = Mathf.Abs(handle.center[tan] - hinge.position[tan]) < b.extents[tan];
                flip = atHinge;
                why = atHinge ? "kulp menteşe tarafındaydı" : "kulp zaten serbest kenarda";
            }
            if (!flip) return why + " — çevrilmedi";

            Undo.RecordObject(leaf, "Flip Door Leaf");
            leaf.RotateAround(b.center, Vector3.up, 180f);
            TryGetRendererBounds(leaf, out Bounds after);
            leaf.position += b.center - after.center;   // aynı menteşe hizasına / kasaya geri oturt

            var marker = new GameObject(HandleFlipMarker) { tag = "EditorOnly" };
            Undo.RegisterCreatedObjectUndo(marker, "Handle Flip Marker");
            marker.transform.SetParent(leaf, false);
            return why + " → kanat kendi Y ekseninde 180° çevrildi, menteşe yerinde";
        }

        private static bool TryGetHandleBounds(Transform leaf, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (Renderer r in leaf.GetComponentsInChildren<Renderer>(false))
            {
                if (!ContainsAny(r.name.ToLowerInvariant(), HandleWords)) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return any;
        }

        /// <summary>
        /// Anahtarın kapısını, kapının (yoksa anahtarın) hemen önündeki konak kapı kasasına oturtur: kasa iç açıklığı mesh
        /// köşelerinden ölçülür, kanat bu açıklığa ölçeklenir, menteşeli (kulpsuz) kenarı sol iç pervaza dayanır, kulp serbest kenarda.
        /// Açılma yönü oda merkezine doğru (oda bulunamazsa anahtarın karşı tarafına). Eski kapı (DoorHinge/Gate) silinir.
        /// </summary>
        private static string SeatDoorInFrontFrame(Scene scene, DoorSwitchTarget sw, Transform wingsRoot, Transform switchesRoot, Vector3? libraryDoor)
        {
            string wingName = sw.name.EndsWith("_Switch") ? sw.name.Substring(0, sw.name.Length - "_Switch".Length) : sw.name;
            Transform oldDoor = DoorOf(sw);
            Vector3 switchPos = sw.transform.position;
            Vector3 doorPos = oldDoor != null && TryGetRendererBounds(oldDoor, out Bounds ob) ? ob.center : switchPos;
            Transform parent = switchesRoot != null ? switchesRoot : sw.transform.parent;

            Transform frame = FindFrontDoorFrame(scene, parent, doorPos, switchPos, libraryDoor, out float distance);
            if (frame == null) return "kapının/anahtarın 15 m çevresinde görünür DoorFrame yok — kapıya dokunulmadı";
            string path = frame.parent != null ? frame.parent.name + "/" + frame.name : frame.name;
            if (!TryMeasureFrameOpening(frame, out GateFit fit, out bool alongX, out string measureInfo))
            {
                return "kasa '" + path + "': " + measureInfo + " — kapıya dokunulmadı";
            }

            int axis = alongX ? 0 : 2, tan = alongX ? 2 : 0;
            var e = new Entrance
            {
                AlongX = alongX,
                Sign = Mathf.Sign(fit.Center[axis] - switchPos[axis]),   // anahtar konak duvarında → konaktan odaya
                WingFace = fit.Center[axis],
                Pass = fit.Center[tan],
                HalfWidth = fit.Width * 0.5f,
                Floor = fit.Center.y - fit.Height * 0.5f,
                Top = fit.Center.y + fit.Height * 0.5f
            };

            // Odanın içi: oda bulunursa gerçek merkezi; yoksa anahtarın (konak duvarında) karşı tarafı
            Transform wing = wingsRoot != null ? wingsRoot.Find(wingName) : null;
            Vector3 roomCenter = wing != null ? RoomCenter(wing) : fit.Center;
            if (wing == null)
            {
                roomCenter[axis] += e.Sign * 20f;
            }

            // Eski kapıyı kaldır (yalnızca bizim kurduğumuz objeler)
            if (parent != null) RemoveGate(parent, wingName);
            if (oldDoor != null && (oldDoor.name.EndsWith("_DoorHinge") || oldDoor.name.EndsWith("_Gate") || oldDoor.name.EndsWith("_GateLeaf")))
            {
                Undo.DestroyObjectImmediate(oldDoor.gameObject);
            }

            var notes = new List<string> { "kasa '" + path + "' (" + (distance / ToyScale).ToString("0.00") + " m)" };
            Material fallbackWood = Mat("Airfix_ThresholdWood", new Color(0.16f, 0.09f, 0.05f), 0.35f);
            Transform hinge = CreateGateLeaf(parent, wingName, e, fit, roomCenter, fallbackWood, notes, out float openSign);
            AssignDoor(sw, hinge, openSign);
            notes.Add("kulp: " + FlipLeafIfHandleAtHinge(hinge, false));
            notes.Add(MeasureSeatError(hinge, fit, alongX));
            return string.Join(", ", notes);
        }

        /// <summary>Kurulan kanadın kasa açıklığından sapması (mm, oyuncak ölçeğinde 1 birim = 10 cm).</summary>
        private static string MeasureSeatError(Transform hinge, GateFit fit, bool alongX)
        {
            if (!TryGetRendererBounds(hinge, out Bounds b)) return "doğrulama: kanatta mesh yok";
            int axis = alongX ? 0 : 2, tan = alongX ? 2 : 0;
            const float mm = 100f / ToyScale * 10f;   // birim → mm
            float left = (b.min[tan] - (fit.Center[tan] - fit.Width * 0.5f)) * mm;
            float right = (b.max[tan] - (fit.Center[tan] + fit.Width * 0.5f)) * mm;
            float top = (b.max.y - (fit.Center.y + fit.Height * 0.5f)) * mm;
            float plane = (b.center[axis] - fit.Center[axis]) * mm;
            return "doğrulama (mm): sol pervaz " + left.ToString("0.0") + ", sağ pervaz " + right.ToString("0.0") +
                   ", lento " + top.ToString("0.0") + ", kasa düzlemi " + plane.ToString("0.0");
        }

        /// <summary>
        /// Kapının hemen önündeki kasa: görünür Renderer'ı olan, adı "DoorFrame" içeren (yoksa door + kasa kelimesi) objelerden
        /// kapıya ya da anahtara en yakını. Kütüphane kapısına daha yakın kasalar atlanır. Kendi kapılarımızın kökü taranmaz.
        /// </summary>
        private static Transform FindFrontDoorFrame(Scene scene, Transform skipRoot, Vector3 doorPos, Vector3 switchPos, Vector3? libraryDoor, out float distance)
        {
            Transform best = null;
            distance = 150f;
            for (int pass = 0; pass < 2 && best == null; pass++)
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (skipRoot != null && root.transform == skipRoot.root) continue;
                    foreach (Transform t in root.GetComponentsInChildren<Transform>(false))
                    {
                        string n = t.name.ToLowerInvariant();
                        bool match = pass == 0
                            ? n.Contains("doorframe") || n.Contains("door_frame")
                            : n.Contains("door") && ContainsAny(n, DoorFrameWords) && !ContainsAny(n, FrameExcludeWords);
                        if (!match) continue;
                        if (!HasVisibleRenderer(t) || !TryGetMeshBounds(t, out Bounds b)) continue;
                        float d = Mathf.Min(Vector3.Distance(b.center, doorPos), Vector3.Distance(b.center, switchPos));
                        if (libraryDoor.HasValue && Vector3.Distance(b.center, libraryDoor.Value) < d) continue;
                        if (d >= distance) continue;
                        best = t;
                        distance = d;
                    }
                }
            }

            // Bulunan tek bir parçaysa (ör. bir pervaz) kasanın tamamına çık; çok kasalı kapsayıcıya çıkma
            while (best != null && best.parent != null && best.parent.name.ToLowerInvariant().Contains("doorframe") &&
                   TryGetMeshBounds(best, out Bounds part) && TryGetMeshBounds(best.parent, out Bounds whole) &&
                   whole.size.y < part.size.y * 2.5f && Mathf.Max(whole.size.x, whole.size.z) < 60f)
            {
                best = best.parent;
            }
            return best;
        }

        /// <summary>
        /// Kasanın iç açıklığını görünür mesh köşelerinden ölçer. Kasa düzlemi = kasanın ince yatay ekseni. İç açıklık: lento altındaki
        /// köşelerin teğet koordinatları sıralanır; kasanın ortasındaki en büyük boşluk = iki pervazın iç yüzleri arası; lento alt yüzü =
        /// açıklığın üstündeki en alçak köşe. Geniş pervaz/süslü kasa olsa da doğru ölçer.
        /// </summary>
        private static bool TryMeasureFrameOpening(Transform frame, out GateFit fit, out bool alongX, out string info)
        {
            fit = default;
            alongX = true;
            var points = new List<Vector3>();
            foreach (MeshFilter mf in frame.GetComponentsInChildren<MeshFilter>(false))
            {
                if (mf.sharedMesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;   // gizlenmiş kapı kanadı vb. açıklığı doldurmasın
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                foreach (Vector3 v in mf.sharedMesh.vertices) points.Add(m.MultiplyPoint3x4(v));
            }
            if (points.Count == 0)
            {
                info = "görünür mesh köşesi yok";
                return false;
            }

            var fb = new Bounds(points[0], Vector3.zero);
            foreach (Vector3 p in points) fb.Encapsulate(p);
            alongX = fb.size.x < fb.size.z;   // ince yatay eksen = kanat normali
            int axis = alongX ? 0 : 2, tan = alongX ? 2 : 0;
            float h = fb.size.y, c = fb.center[tan];

            var ts = new List<float>();
            foreach (Vector3 p in points)
            {
                if (p.y < fb.min.y + h * 0.7f) ts.Add(p[tan]);
            }
            ts.Sort();
            float left = fb.min[tan], right = fb.max[tan], bestGap = 0f;
            for (int i = 1; i < ts.Count; i++)
            {
                float g = ts[i] - ts[i - 1];
                if (g <= bestGap) continue;
                if (Mathf.Abs((ts[i] + ts[i - 1]) * 0.5f - c) > fb.extents[tan] * 0.5f) continue;   // açıklık kasanın ortasında
                bestGap = g;
                left = ts[i - 1];
                right = ts[i];
            }

            float top = fb.max.y;
            foreach (Vector3 p in points)
            {
                if (p[tan] > left + 0.01f && p[tan] < right - 0.01f && p.y > fb.min.y + h * 0.4f) top = Mathf.Min(top, p.y);
            }
            float bottom = fb.min.y + 0.05f;

            if (right - left < 2f || top - bottom < 5f)
            {
                info = "iç açıklık ölçülemedi (" + ((right - left) / ToyScale).ToString("0.00") + "×" + ((top - bottom) / ToyScale).ToString("0.00") + " m)";
                return false;
            }

            Vector3 center = default;
            center[axis] = fb.center[axis];
            center[tan] = (left + right) * 0.5f;
            center.y = (bottom + top) * 0.5f;
            fit = new GateFit
            {
                Center = center,
                Width = right - left,
                Height = top - bottom,
                MaxThick = Mathf.Max(0.3f, fb.size[axis] * 0.8f),
                Source = "kasa iç açıklığı " + ((right - left) / ToyScale).ToString("0.000") + "×" + ((top - bottom) / ToyScale).ToString("0.000") + " m"
            };
            info = fit.Source;
            return true;
        }

        private static bool HasVisibleRenderer(Transform t)
        {
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(false))
            {
                if (r.enabled) return true;
            }
            return false;
        }

        private static Vector3 RoomCenter(Transform wing)
        {
            return TryGetCoreBounds(wing, out Bounds core) ? core.center : wing.position;
        }

        private static Transform WrapInHinge(Transform root, string wing, Transform leaf, Entrance e, GateFit fit, Vector3 roomCenter,
            List<string> notes, out float openSign)
        {
            int axis = e.AlongX ? 0 : 2, tan = e.AlongX ? 2 : 0;
            if (!TryGetRendererBounds(leaf, out Bounds b)) b = new Bounds(fit.Center, new Vector3(1f, fit.Height, 1f));

            // Odanın içi: kapı düzleminden odanın gerçek merkezine doğru (e.Sign'a güvenilmez; aynalı/ters kurulumda da doğru)
            Vector3 normal = e.AlongX ? Vector3.right : Vector3.forward;
            float diff = roomCenter[axis] - b.center[axis];
            float into = Mathf.Abs(diff) > 0.01f ? Mathf.Sign(diff) : e.Sign;
            Vector3 forward = normal * into;                       // konaktan odaya bakış
            Vector3 right = Vector3.Cross(Vector3.up, forward);     // bakan kişinin sağı

            // Menteşe: sol iç pervaz (kanadın sol kenarı), oda tarafı yüzü, eşik
            Vector3 hingePos = b.center - right * b.extents[tan] + forward * b.extents[axis];
            hingePos.y = b.min.y;

            var hinge = new GameObject(wing + "_DoorHinge");
            Undo.RegisterCreatedObjectUndo(hinge, "Create Door Hinge");
            hinge.transform.SetParent(root, false);
            hinge.transform.SetPositionAndRotation(hingePos, Quaternion.identity);
            Undo.SetTransformParent(leaf, hinge.transform, "Parent Door To Hinge");

            // Serbest kenar (sağ) odaya doğru dönsün
            Vector3 swung = Quaternion.AngleAxis(85f, Vector3.up) * right;
            openSign = Vector3.Dot(swung, forward) >= 0f ? 1f : -1f;
            notes.Add("menteşe sol iç pervazda, odanın içine " + (openSign > 0f ? "+" : "−") + "85°");
            return hinge.transform;
        }

        /// <summary>Prefab'da kasa parçası varsa: kasa olmayan, mesh içeren en büyük alt obje (kanat). Kasa yoksa null.</summary>
        private static Transform FindSeparateLeaf(Transform inst)
        {
            bool hasFrame = false;
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                if (r.transform != inst && ContainsAny(r.name.ToLowerInvariant(), DoorFrameWords)) hasFrame = true;
            }
            if (!hasFrame) return null;

            Transform best = null;
            float bestVolume = 0f;
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
            {
                if (t == inst || ContainsAny(t.name.ToLowerInvariant(), DoorFrameWords)) continue;
                bool containsFrame = false;
                foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
                {
                    if (c != t && ContainsAny(c.name.ToLowerInvariant(), DoorFrameWords)) containsFrame = true;
                }
                if (containsFrame || !TryGetRendererBounds(t, out Bounds b)) continue;
                float v = Volume(b);
                if (v <= bestVolume) continue;
                best = t;
                bestVolume = v;
            }
            return best;
        }

        private static void EnsureLeafCollider(Transform leaf)
        {
            if (leaf.GetComponentsInChildren<Collider>(true).Length > 0 || !TryGetRendererBounds(leaf, out Bounds b)) return;
            var box = Undo.AddComponent<BoxCollider>(leaf.gameObject);
            box.center = leaf.InverseTransformPoint(b.center);
            Vector3 size = leaf.InverseTransformVector(b.size);
            box.size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
        }

        /// <summary>
        /// Kapı materyallerini URP'ye uyumlu tutar: shader'ı yok / hatalı / built-in Standard / HDRP / desteklenmeyen .mat dosyaları
        /// "Universal Render Pipeline/Lit"e çevrilir; ana doku, renk ve normal haritası kayıtlı özelliklerden korunur.
        /// FBX içine gömülü (salt okunur) materyaller değiştirilemez; raporda belirtilir.
        /// </summary>
        private static void EnsureUrpMaterials(GameObject inst, List<string> notes)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) return;
            int converted = 0, readOnly = 0;
            var seen = new HashSet<Material>();
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || !seen.Add(m) || !NeedsUrp(m)) continue;
                    string path = AssetDatabase.GetAssetPath(m);
                    if (!path.EndsWith(".mat", System.StringComparison.OrdinalIgnoreCase))
                    {
                        readOnly++;
                        continue;
                    }

                    var so = new SerializedObject(m);
                    Texture baseMap = SavedTexture(so, out Vector2 scale, out Vector2 offset, "_BaseMap", "_MainTex", "_BaseColorMap", "_AlbedoMap");
                    Texture normal = SavedTexture(so, out _, out _, "_BumpMap", "_NormalMap");
                    bool hasColor = SavedColor(so, out Color color, "_BaseColor", "_Color");

                    Undo.RecordObject(m, "Door Material To URP");
                    m.shader = lit;
                    if (baseMap != null)
                    {
                        m.SetTexture("_BaseMap", baseMap);
                        m.SetTextureScale("_BaseMap", scale);
                        m.SetTextureOffset("_BaseMap", offset);
                    }
                    if (hasColor) m.SetColor("_BaseColor", color);
                    if (normal != null)
                    {
                        m.SetTexture("_BumpMap", normal);
                        m.EnableKeyword("_NORMALMAP");
                    }
                    EditorUtility.SetDirty(m);
                    converted++;
                }
            }
            if (converted > 0)
            {
                AssetDatabase.SaveAssets();
                notes.Add(converted + " materyal URP Lit'e çevrildi");
            }
            if (readOnly > 0) notes.Add("UYARI: " + readOnly + " materyal FBX'e gömülü (salt okunur), URP'ye çevrilemedi");
        }

        private static bool NeedsUrp(Material m)
        {
            Shader shader = m.shader;
            if (shader == null) return true;
            string name = shader.name;
            return name == "Hidden/InternalErrorShader" || name == "Standard" || name == "Standard (Specular setup)" ||
                   name.StartsWith("HDRP/", System.StringComparison.Ordinal) || !shader.isSupported;
        }

        private static Texture SavedTexture(SerializedObject so, out Vector2 scale, out Vector2 offset, params string[] names)
        {
            scale = Vector2.one;
            offset = Vector2.zero;
            SerializedProperty entries = so.FindProperty("m_SavedProperties.m_TexEnvs");
            if (entries == null || !entries.isArray) return null;
            foreach (string n in names)
            {
                for (int i = 0; i < entries.arraySize; i++)
                {
                    SerializedProperty entry = entries.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("first").stringValue != n) continue;
                    SerializedProperty env = entry.FindPropertyRelative("second");
                    var texture = env.FindPropertyRelative("m_Texture").objectReferenceValue as Texture;
                    if (texture == null) break;
                    scale = env.FindPropertyRelative("m_Scale").vector2Value;
                    offset = env.FindPropertyRelative("m_Offset").vector2Value;
                    return texture;
                }
            }
            return null;
        }

        private static bool SavedColor(SerializedObject so, out Color color, params string[] names)
        {
            color = Color.white;
            SerializedProperty entries = so.FindProperty("m_SavedProperties.m_Colors");
            if (entries == null || !entries.isArray) return false;
            foreach (string n in names)
            {
                for (int i = 0; i < entries.arraySize; i++)
                {
                    SerializedProperty entry = entries.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("first").stringValue != n) continue;
                    color = entry.FindPropertyRelative("second").colorValue;
                    return true;
                }
            }
            return false;
        }

        // ---------------------------------------------------------------- 3. Kutular

        private static string PlaceChandelierPickup(Transform root, Transform mansion, Transform player)
        {
            Transform best = null;
            Bounds bestBounds = default;
            float bestDistance = float.MaxValue;
            foreach (Transform t in mansion.GetComponentsInChildren<Transform>(false))
            {
                if (!ContainsAny(t.name.ToLowerInvariant(), ChandelierWords) || !TryGetMeshBounds(t, out Bounds b)) continue;
                float d = (b.center - player.position).sqrMagnitude;
                if (d >= bestDistance) continue;
                best = t;
                bestBounds = b;
                bestDistance = d;
            }

            Vector3 pos;
            string where;
            if (best != null)
            {
                float floor = RaycastSolid(new Vector3(bestBounds.center.x, bestBounds.min.y - 0.5f, bestBounds.center.z), Vector3.down, 400f, out RaycastHit hit)
                    ? hit.point.y : bestBounds.min.y - 30f;
                float y = bestBounds.min.y - 8f;
                if (y < floor + 10f) y = (floor + bestBounds.min.y) * 0.5f;
                pos = new Vector3(bestBounds.center.x, y, bestBounds.center.z);
                where = "avize altı ('" + best.name + "')";
            }
            else
            {
                pos = player.position + Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized * 30f;
                where = "avize bulunamadı → oyuncunun önü";
            }
            CreatePickup(root, "Pickup_Repair_Chandelier", pos, AirfixPickupKind.Repair);
            return "Yeşil tamir: " + where;
        }

        private static string PlaceStairPickup(Transform root, Transform mansion)
        {
            if (!TryFindLargest(mansion, StairWords, StairExcludeWords, out Transform stairs, out Bounds b))
            {
                return "Sarı roket: merdiven bulunamadı — atlandı";
            }
            Vector3 pos = AboveSurface(new Vector3(b.center.x, b.max.y + 5f, b.center.z), 12f);
            CreatePickup(root, "Pickup_Rockets_Stairwell", pos, AirfixPickupKind.Rockets);
            return "Sarı roket: merdiven boşluğu ('" + stairs.name + "')";
        }

        private static string PlaceTubPickup(Transform root, Transform bathroom)
        {
            if (bathroom == null) return "Kırmızı süper tüfek: Wing_Bathroom yok — atlandı";
            Vector3 pos;
            string where;
            if (TryFindLargest(bathroom, TubWords, NoWords, out Transform tub, out Bounds b) ||
                TryFindLargest(bathroom, BathWords, BathExcludeWords, out tub, out b))
            {
                pos = AboveSurface(new Vector3(b.center.x, b.max.y + 5f, b.center.z), 10f);
                where = "küvet üstü ('" + tub.name + "')";
            }
            else if (TryGetCoreBounds(bathroom, out Bounds core))
            {
                pos = AboveSurface(new Vector3(core.center.x, core.center.y, core.center.z), 12f);
                where = "küvet bulunamadı → banyonun ortası";
            }
            else
            {
                return "Kırmızı süper tüfek: banyo sınırı yok — atlandı";
            }
            CreatePickup(root, "Pickup_SuperGun_Bathtub", pos, AirfixPickupKind.SuperGun);
            return "Kırmızı süper tüfek: " + where;
        }

        private static string PlaceShelfPickup(Transform root, Transform library)
        {
            if (library == null || !TryGetCoreBounds(library, out Bounds core)) return "Yeşil tamir (kütüphane): Wing_Library yok — atlandı";
            Vector3 pos;
            string where;
            if (TryFindLargest(library, ShelfWords, NoWords, out Transform shelf, out Bounds b))
            {
                bool thinX = b.size.x < b.size.z;
                float dir = Mathf.Sign(thinX ? core.center.x - b.center.x : core.center.z - b.center.z);
                float reach = (thinX ? b.size.x : b.size.z) * 0.5f + 9f;
                Vector3 front = b.center + (thinX ? Vector3.right : Vector3.forward) * (dir * reach);
                pos = AboveSurface(new Vector3(front.x, b.center.y, front.z), 12f);
                where = "kitaplık önü ('" + shelf.name + "')";
            }
            else
            {
                pos = AboveSurface(core.center, 12f);
                where = "kitaplık bulunamadı → kütüphanenin ortası";
            }
            CreatePickup(root, "Pickup_Repair_Bookshelf", pos, AirfixPickupKind.Repair);
            return "Yeşil tamir: " + where;
        }

        /// <summary>Noktanın altındaki yüzeyin clearance kadar üstü; tavana yakınsa zemin–tavan ortası; geometri içindeyse yukarı itilir.</summary>
        private static Vector3 AboveSurface(Vector3 from, float clearance)
        {
            float surface = RaycastSolid(from, Vector3.down, 400f, out RaycastHit floor) ? floor.point.y : from.y - clearance;
            float y = surface + clearance;
            if (RaycastSolid(new Vector3(from.x, surface + 1f, from.z), Vector3.up, 400f, out RaycastHit ceiling) &&
                ceiling.point.y - surface < clearance * 2f + 2f)
            {
                y = (surface + ceiling.point.y) * 0.5f;
            }
            var pos = new Vector3(from.x, y, from.z);
            for (int i = 0; i < 5 && Physics.CheckSphere(pos, 2.5f, ~0, QueryTriggerInteraction.Ignore); i++) pos.y += 3f;
            return pos;
        }

        private static bool TryFindLargest(Transform root, string[] words, string[] exclude, out Transform best, out Bounds bestBounds)
        {
            best = null;
            bestBounds = default;
            float bestVolume = 0f;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(false))
            {
                string n = t.name.ToLowerInvariant();
                if (!ContainsAny(n, words) || ContainsAny(n, exclude) || !TryGetMeshBounds(t, out Bounds b)) continue;
                if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) > MaxCoreExtent) continue;
                float v = Volume(b);
                if (v <= bestVolume) continue;
                best = t;
                bestBounds = b;
                bestVolume = v;
            }
            return best != null;
        }

        private static void CreatePickup(Transform root, string name, Vector3 position, AirfixPickupKind kind)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create Pickup");
            go.transform.SetParent(root, false);
            go.transform.position = position;
            var pickup = go.AddComponent<AirfixPickup>();
            var so = new SerializedObject(pickup);
            so.FindProperty("_kind").enumValueIndex = (int)kind;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
