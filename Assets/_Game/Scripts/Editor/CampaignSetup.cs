using System.Collections.Generic;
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
    /// "Airfix/12. Hikaye Görev Hedeflerini Kur" (savaş sahnesi; tekrar çalıştırılabilir). Oda yerleşimine, duvarlara, şömineye
    /// ve mutfağa DOKUNMAZ; yalnızca görev hedefi ekler:
    ///  • Yapı hedefleri (DestructibleTarget): mevcut parçalar aynı konumda yeni bir sarmalayıcı altına alınır (görüntü değişmez).
    ///    M2_Radar_Tower = alt kat karargah telsiz/radar kulesi, M4_Base_Radio = üst kat üs telsizi,
    ///    M2_Command_Tent = alt kat karargah komuta çadırı, M4_Airbase_Tower = düşman hava üssü kontrol kulesi (+ kum torbaları),
    ///    M4_Airbase_Hangar = hava üssü hangar kabuğu (zemin kalır).
    ///  • Mevziler (Airfix_BaseDefense/Campaign_Posts): Amerikan mutfak adası tezgahında M4_Kitchen_ savunma mevzisi
    ///    (2 uçaksavar, sabit tank, 3 asker), banyo lavabosu kenarında M3_SinkAA_ uçaksavar bataryası ve salon zemininde
    ///    tank konvoyunu koruyan M2_Convoy_AA_ uçaksavarları.
    ///    Yerler tezgah/lavabo üstünde düz, üstü boş noktalar taranarak bulunur.
    ///  "Airfix/9" Airfix_ArmyBases ve Airfix_BaseDefense köklerini yeniden kurar: ondan sonra bu adım tekrar çalıştırılmalıdır.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string CampaignPostsName = "Campaign_Posts";

        private static readonly Bounds KitchenIslandTop = new Bounds(new Vector3(18.6f, 46f, 5.9f), new Vector3(12f, 1.5f, 27f));
        private static readonly Bounds BathroomSinkTop = new Bounds(new Vector3(51.45f, 13f, -91.65f), new Vector3(7.9f, 1.5f, 7.7f));

        [MenuItem("Airfix/12. Hikaye Görev Hedeflerini Kur (Kule, Telsiz, Mutfak & Lavabo Mevzileri)", false, 12)]
        public static void SetupCampaignTargets()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != BattleScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Hikaye Görev Hedefleri");
            int group = Undo.GetCurrentGroup();
            var report = new System.Text.StringBuilder();

            Transform bases = FindSceneRoot(scene, ArmyBasesRootName)?.transform;
            if (bases == null) report.Append("\n").Append(ArmyBasesRootName).Append(" yok — yapı hedefleri atlandı (önce Airfix/9)");
            else
            {
                report.Append("\n").Append(WrapStructure(bases, "GroundBase_Downstairs", "M2_Radar_Tower", IsRadio, 160f, new Color(0.35f, 0.38f, 0.3f), 1.2f));
                report.Append("\n").Append(WrapStructure(bases, "GroundBase_Upstairs", "M4_Base_Radio", IsRadio, 160f, new Color(0.35f, 0.38f, 0.3f), 1.2f));
                report.Append("\n").Append(WrapStructure(bases, "EnemyAirbase", "M4_Airbase_Tower", IsControlTower, 320f, new Color(0.75f, 0.72f, 0.62f), 1.8f));
                report.Append("\n").Append(WrapStructure(bases, "GroundBase_Downstairs", "M2_Command_Tent", IsCommandTent, 180f, new Color(0.3f, 0.36f, 0.22f), 1.4f));
                report.Append("\n").Append(WrapStructure(bases, "EnemyAirbase", "M4_Airbase_Hangar", IsHangar, 300f, new Color(0.45f, 0.42f, 0.36f), 1.8f));
            }

            Transform defense = FindSceneRoot(scene, BaseDefenseRootName)?.transform;
            AircraftController player = Object.FindAnyObjectByType<AircraftController>(FindObjectsInactive.Include);
            if (defense == null) report.Append("\n").Append(BaseDefenseRootName).Append(" yok — mevziler atlandı (önce Airfix/9)");
            else
            {
                Transform oldPosts = defense.Find(CampaignPostsName);
                if (oldPosts != null) Undo.DestroyObjectImmediate(oldPosts.gameObject);
                Physics.SyncTransforms();
                var posts = new GameObject(CampaignPostsName).transform;
                Undo.RegisterCreatedObjectUndo(posts.gameObject, "Campaign Posts");
                posts.SetParent(defense, false);

                report.Append("\n").Append(BuildKitchenPost(posts, player));
                report.Append("\n").Append(BuildSinkBattery(posts, player));
                report.Append("\n").Append(BuildConvoyEscort(posts, player));
            }

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            foreach (string line in report.ToString().Split('\n'))
            {
                if (line.Length > 0) Debug.Log("[Airfix/12] " + line);
            }
            Debug.Log("[Airfix/12] " + (saved ? "Kaydedildi: " : "KAYDEDİLEMEDİ: ") + scene.path);
        }

        // ================================================================ Yapı hedefleri

        private static bool IsRadio(Transform t) => t.name == "Radio_Antenna";

        private static bool IsControlTower(Transform t) =>
            t.parent != null && t.parent.name == "MiniatureAirfield" && (t.name.StartsWith("Tower_") || t.name == "Sandbags_Tower");

        private static bool IsCommandTent(Transform t) => t.name == "Command_Tent";

        // Hangar kabuğu (zemin yerinde kalır); yalnızca hava üssünün MiniatureAirfield kopyasında aranır
        private static bool IsHangar(Transform t) =>
            t.parent != null && t.parent.name == "MiniatureAirfield" && (t.name == "Hangar_Shell" || t.name == "Hangar_Ribs" || t.name == "Hangar_BackWall");

        /// <summary>baseName altında seçilen parçaları, aynı ebeveyn altında yeni sarmalayıcıya taşır (dünya konumu korunur).</summary>
        private static string WrapStructure(Transform bases, string baseName, string wrapperName, System.Func<Transform, bool> select, float health,
            Color debris, float explosionScale)
        {
            Transform baseRoot = FindChildRecursive(bases, baseName);
            if (baseRoot == null) return wrapperName + ": " + baseName + " yok";
            if (FindChildRecursive(baseRoot, wrapperName) != null) return wrapperName + ": zaten kurulu";

            var parts = new List<Transform>();
            foreach (Transform t in baseRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t != baseRoot && select(t)) parts.Add(t);
            }
            if (parts.Count == 0) return wrapperName + ": parça bulunamadı";

            var go = new GameObject(wrapperName);
            Undo.RegisterCreatedObjectUndo(go, "Create " + wrapperName);
            Transform wrapper = go.transform;
            wrapper.SetParent(parts[0].parent, false);
            wrapper.position = parts[0].position;
            int colliders = 0;
            foreach (Transform part in parts)
            {
                Undo.SetTransformParent(part, wrapper, "Wrap " + wrapperName);
                colliders += part.GetComponentsInChildren<Collider>(true).Length;
            }

            var target = Undo.AddComponent<DestructibleTarget>(go);
            var so = new SerializedObject(target);
            SetFloat(so, "_maxHealth", health);
            SetFloat(so, "_respawnDelay", 0f);
            SetColor(so, "_debrisColor", debris);
            SetInt(so, "_debrisCount", 28);
            SetFloat(so, "_explosionScale", explosionScale);
            SetInt(so, "_hitSparkCount", 8);
            so.ApplyModifiedPropertiesWithoutUndo();
            return wrapperName + ": " + parts.Count + " parça, " + colliders + " collider, can " + health;
        }

        private static Transform FindChildRecursive(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name) return t;
            }
            return null;
        }

        // ================================================================ Mevziler

        private struct PostSlot
        {
            public GroundModelKind Kind;
            public string Name;
            public Vector3 Guess;
            public float Radius;
            public float Height;
            public float Yaw;

            public PostSlot(GroundModelKind kind, string name, float x, float z, float radius, float height, float yaw)
            {
                Kind = kind;
                Name = name;
                Guess = new Vector3(x, 0f, z);
                Radius = radius;
                Height = height;
                Yaw = yaw;
            }
        }

        /// <summary>Mutfak adası tezgahı: iki uçta uçaksavar, ortada sabit tank, aralarda kum torbası yerine 3 asker.</summary>
        private static string BuildKitchenPost(Transform posts, AircraftController player)
        {
            var slots = new[]
            {
                new PostSlot(GroundModelKind.AaTurret, "M4_Kitchen_AA_1", 15.5f, -4.5f, 1.35f, 2.2f, 0f),
                new PostSlot(GroundModelKind.AaTurret, "M4_Kitchen_AA_2", 21.5f, 16.5f, 1.35f, 2.2f, 0f),
                new PostSlot(GroundModelKind.Tank, "M4_Kitchen_Tank", 18.6f, 6f, 1.9f, 2f, 0f),
                new PostSlot(GroundModelKind.Soldier, "M4_Kitchen_Soldier_1", 14.5f, 1.5f, 0.6f, 1.6f, 0f),
                new PostSlot(GroundModelKind.Soldier, "M4_Kitchen_Soldier_2", 22.8f, 0f, 0.6f, 1.6f, 180f),
                new PostSlot(GroundModelKind.Soldier, "M4_Kitchen_Soldier_3", 14.5f, 11.5f, 0.6f, 1.6f, 0f),
            };
            return "Mutfak tezgahı mevzisi: " + PlaceSlots(posts, "Kitchen_Post", KitchenIslandTop, slots, player, 6f);
        }

        /// <summary>Banyo lavabosu kenarı: iki uçaksavar (lavabo tezgahının iki köşesi).</summary>
        private static string BuildSinkBattery(Transform posts, AircraftController player)
        {
            var slots = new[]
            {
                new PostSlot(GroundModelKind.AaTurret, "M3_SinkAA_1", 48.6f, -94.4f, 1.35f, 2.2f, 0f),
                new PostSlot(GroundModelKind.AaTurret, "M3_SinkAA_2", 54.3f, -88.9f, 1.35f, 2.2f, 0f),
            };
            return "Lavabo kenarı bataryası: " + PlaceSlots(posts, "Sink_Battery", BathroomSinkTop, slots, player, 4f);
        }

        /// <summary>Görev 3 (Tank Konvoyu Pususu): salon zemininde devriye tanklarının rotası yakınında iki koruma uçaksavarı.</summary>
        private static string BuildConvoyEscort(Transform posts, AircraftController player)
        {
            var notes = new System.Text.StringBuilder("Konvoy koruma uçaksavarları:");
            notes.Append(" ").Append(PlaceSlots(posts, "Convoy_Escort_A", new Bounds(new Vector3(16f, 0.25f, 6f), new Vector3(16f, 1.5f, 16f)),
                new[] { new PostSlot(GroundModelKind.AaTurret, "M2_Convoy_AA_1", 16f, 6f, 1.35f, 2.2f, 0f) }, player, 7f));
            notes.Append(" ").Append(PlaceSlots(posts, "Convoy_Escort_B", new Bounds(new Vector3(18f, 0.25f, 58f), new Vector3(16f, 1.5f, 16f)),
                new[] { new PostSlot(GroundModelKind.AaTurret, "M2_Convoy_AA_2", 18f, 58f, 1.35f, 2.2f, 0f) }, player, 7f));
            return notes.ToString();
        }

        private static string PlaceSlots(Transform posts, string folderName, Bounds area, PostSlot[] slots, AircraftController player, float maxShift)
        {
            var folder = new GameObject(folderName).transform;
            Undo.RegisterCreatedObjectUndo(folder.gameObject, folderName);
            folder.SetParent(posts, false);

            var taken = new List<Vector3>();
            var notes = new System.Text.StringBuilder();
            int placed = 0;
            foreach (PostSlot slot in slots)
            {
                if (!TryFindTopSpot(area, slot, maxShift, taken, out Vector3 spot))
                {
                    notes.Append(" [yer yok: ").Append(slot.Name).Append("]");
                    continue;
                }
                GameObject go = GroundModelUnits.TryInstantiate(slot.Kind, folder, slot.Name, spot, slot.Yaw, player);
                if (go == null)
                {
                    notes.Append(" [prefab yok: ").Append(slot.Kind).Append("]");
                    continue;
                }
                if (slot.Kind == GroundModelKind.Tank)
                {
                    // Tezgah dar: tank sığınak gibi sabit durur, yalnızca taret döner
                    var ai = go.GetComponent<ToyTankAI>();
                    if (ai != null)
                    {
                        var so = new SerializedObject(ai);
                        SetFloat(so, "_moveSpeed", 0f);
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
                taken.Add(spot);
                Physics.SyncTransforms();
                placed++;
                notes.Append(" ").Append(slot.Name).Append(" @").Append(spot.ToString("F1"));
            }
            return placed + "/" + slots.Length + notes;
        }

        /// <summary>
        /// Alan içinde tahmine en yakın; yüzeyi düz (dört kenar örneği aynı yükseklikte), üstünde birim boyunca boşluk olan ve
        /// diğer yerleşimlerden uzak nokta. Tarama adımı 0.25.
        /// </summary>
        private static bool TryFindTopSpot(Bounds area, PostSlot slot, float maxShift, List<Vector3> taken, out Vector3 best)
        {
            best = default;
            float bestDist = float.MaxValue;
            const float step = 0.25f;
            for (float x = area.min.x + slot.Radius; x <= area.max.x - slot.Radius; x += step)
            {
                for (float z = area.min.z + slot.Radius; z <= area.max.z - slot.Radius; z += step)
                {
                    float d = new Vector2(x - slot.Guess.x, z - slot.Guess.z).magnitude;
                    if (d > maxShift || d >= bestDist) continue;
                    if (!SampleTop(x, z, area, out float y)) continue;

                    bool flat = true;
                    for (int k = 0; k < 4 && flat; k++)
                    {
                        float a = k * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                        flat = SampleTop(x + Mathf.Cos(a) * slot.Radius, z + Mathf.Sin(a) * slot.Radius, area, out float ky) && Mathf.Abs(ky - y) < 0.12f;
                    }
                    if (!flat) continue;

                    var p = new Vector3(x, y, z);
                    bool far = true;
                    foreach (Vector3 t in taken)
                    {
                        if ((t - p).sqrMagnitude < (slot.Radius + 1.4f) * (slot.Radius + 1.4f)) { far = false; break; }
                    }
                    if (!far) continue;

                    Vector3 half = new Vector3(slot.Radius * 0.9f, slot.Height * 0.5f, slot.Radius * 0.9f);
                    if (Physics.CheckBox(p + Vector3.up * (slot.Height * 0.5f + 0.08f), half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) continue;

                    best = p;
                    bestDist = d;
                }
            }
            return bestDist < float.MaxValue;
        }

        /// <summary>Alanın tepesinden aşağı ışın: alan yükseklik aralığındaki ilk yatay (normal.y > 0.9) yüzey.</summary>
        private static bool SampleTop(float x, float z, Bounds area, out float y)
        {
            y = 0f;
            var origin = new Vector3(x, area.max.y + 0.5f, z);
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, area.size.y + 1f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (hit.normal.y < 0.9f || hit.collider.GetComponentInParent<Rigidbody>() != null) return false;
            y = hit.point.y;
            return y >= area.min.y;
        }
    }
}
