using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/Konak Ölçülerini JSON'a Aktar (salt okunur)": açık savaş sahnesindeki konağın mimari ölçülerini
    /// (kritik bölgeler, büyük renderer'lar, iki kat için raycast doluluk ızgarası) Blender kat planı için JSON'a yazar.
    /// Sahnede hiçbir şeyi değiştirmez, kaydetmez, Undo kaydı açmaz. Birim: Unity dünya birimi (10 birim = 1 m).
    /// VictorianAirfixBattle açıkken ve çıktı dosyası yoksa derlemeden sonra bir kez kendiliğinden de çalışır.
    /// </summary>
    [InitializeOnLoad]
    public static class MansionLayoutExporter
    {
        private const string TargetScene = "VictorianAirfixBattle";
        private const string OutputPath = "C:/Users/Onur/Desktop/blender-mcp/mansion_layout.json";
        private const float UpperFloorY = 34.95f;
        private const float GridStep = 2f;           // 20 cm hücre
        private const float ProbeHeight = 25f;       // zeminden 2.5 m yukarıdan aşağı ışın
        private const float MinRendererExtent = 8f;  // 0.8 m altı renderer'lar listelenmez (anahtar kelime eşleşmesi hariç)
        private const float MaxSaneDistance = 1500f; // hazırlık ofsetindeki (20000) / gökyüzü objeleri dışarıda kalır

        private static readonly string[] ZoneNames =
        {
            "Airfix_LibraryRunway", "Wing_Library", "Wing_Bathroom", "EnemyAirbase", "RunwayThreshold",
            "GroundBase_Upstairs", "GroundBase_Downstairs", "Airfix_ArmyBases", "Airfix_Wings", "Player"
        };

        private static readonly string[] KeyWords =
        {
            "wall", "floor", "stair", "step", "door", "window", "ceiling", "roof", "column", "pillar", "bed", "sofa", "couch",
            "table", "desk", "piano", "wardrobe", "cabinet", "shelf", "bookcase", "fireplace", "bath", "tub", "sink", "chair",
            "rug", "carpet", "runway", "airbase", "groundbase", "rail", "banister", "landing"
        };

        static MansionLayoutExporter()
        {
            EditorApplication.delayCall += AutoExportOnce;
        }

        private static void AutoExportOnce()
        {
            if (File.Exists(OutputPath) || SceneManager.GetActiveScene().name != TargetScene) return;
            Export();
        }

        [MenuItem("Airfix/Konak Ölçülerini JSON'a Aktar (salt okunur)", false, 50)]
        private static void Export()
        {
            Scene scene = SceneManager.GetActiveScene();
            Physics.SyncTransforms();
            var sb = new StringBuilder(1 << 20);
            sb.Append("{\"scene\":\"").Append(Esc(scene.name)).Append("\",\"unitsPerMeter\":10,\"upperFloorY\":").Append(F(UpperFloorY));

            // 1) Kritik bölgeler
            sb.Append(",\"zones\":[");
            bool first = true;
            foreach (string zone in ZoneNames)
            {
                foreach (GameObject go in FindAllByName(scene, zone))
                {
                    if (!first) sb.Append(',');
                    first = false;
                    AppendZone(sb, go);
                }
            }
            sb.Append(']');

            // 2) Kök objeler
            sb.Append(",\"roots\":[");
            first = true;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (!TryRendererBounds(root, out Bounds b)) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"name\":\"").Append(Esc(root.name)).Append("\",\"active\":").Append(root.activeInHierarchy ? "true" : "false");
                AppendBounds(sb, "r", b);
                sb.Append('}');
            }
            sb.Append(']');

            // 3) Büyük / mimari renderer'lar
            sb.Append(",\"renderers\":[");
            first = true;
            Bounds world = new Bounds();
            bool hasWorld = false;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled) continue;
                    Bounds b = r.bounds;
                    if (b.center.magnitude > MaxSaneDistance || b.size.magnitude > 2000f) continue;
                    string lname = r.name.ToLowerInvariant();
                    string key = MatchKey(lname, PathOf(r.transform).ToLowerInvariant());
                    float ext = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                    if (ext < MinRendererExtent && key == null) continue;
                    if (b.size.magnitude < 400f)
                    {
                        if (!hasWorld) { world = b; hasWorld = true; }
                        else world.Encapsulate(b);
                    }
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"n\":\"").Append(Esc(r.name)).Append("\",\"p\":\"").Append(Esc(PathOf(r.transform))).Append('"');
                    if (key != null) sb.Append(",\"k\":\"").Append(key).Append('"');
                    sb.Append(",\"ry\":").Append(F(r.transform.eulerAngles.y));
                    AppendBounds(sb, "b", b);
                    sb.Append('}');
                }
            }
            sb.Append(']');

            // 4) Doluluk ızgarası (iki kat)
            if (hasWorld)
            {
                float x0 = Mathf.Floor(world.min.x / GridStep) * GridStep, z0 = Mathf.Floor(world.min.z / GridStep) * GridStep;
                int nx = Mathf.Min(400, Mathf.CeilToInt(world.size.x / GridStep) + 1);
                int nz = Mathf.Min(400, Mathf.CeilToInt(world.size.z / GridStep) + 1);
                sb.Append(",\"grid\":{\"x0\":").Append(F(x0)).Append(",\"z0\":").Append(F(z0)).Append(",\"step\":").Append(F(GridStep))
                  .Append(",\"nx\":").Append(nx).Append(",\"nz\":").Append(nz).Append(",\"floors\":[");
                var names = new List<string>();
                var nameIndex = new Dictionary<string, int>();
                AppendFloorGrid(sb, 0f, x0, z0, nx, nz, names, nameIndex);
                sb.Append(',');
                AppendFloorGrid(sb, UpperFloorY, x0, z0, nx, nz, names, nameIndex);
                sb.Append("],\"names\":[");
                for (int i = 0; i < names.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('"').Append(Esc(names[i])).Append('"');
                }
                sb.Append("]}");
            }
            sb.Append('}');

            File.WriteAllText(OutputPath, sb.ToString(), new UTF8Encoding(false));
            Debug.Log("[MansionLayoutExporter] " + OutputPath + " yazıldı (" + sb.Length / 1024 + " KB). Sahne değiştirilmedi.");
        }

        /// <summary>Her hücre: "floorY|topY|solid|nameIdx" — floorY = en alttaki zemin vuruşu (yoksa boş), topY = en üst vuruş.</summary>
        private static void AppendFloorGrid(StringBuilder sb, float floorY, float x0, float z0, int nx, int nz,
            List<string> names, Dictionary<string, int> nameIndex)
        {
            sb.Append("{\"y\":").Append(F(floorY)).Append(",\"cells\":[");
            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    if (ix > 0 || iz > 0) sb.Append(',');
                    float x = x0 + ix * GridStep, z = z0 + iz * GridStep;
                    var origin = new Vector3(x, floorY + ProbeHeight, z);
                    RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, ProbeHeight + 6f, ~0, QueryTriggerInteraction.Ignore);
                    bool solid = Physics.CheckSphere(new Vector3(x, floorY + 15f, z), 0.4f, ~0, QueryTriggerInteraction.Ignore);
                    if (hits.Length == 0)
                    {
                        sb.Append(solid ? "\"S\"" : "0");
                        continue;
                    }
                    float lo = float.MaxValue, hi = float.MinValue;
                    Collider top = null;
                    foreach (RaycastHit h in hits)
                    {
                        if (h.point.y < lo) lo = h.point.y;
                        if (h.point.y > hi) { hi = h.point.y; top = h.collider; }
                    }
                    string n = top != null ? top.name : "";
                    if (!nameIndex.TryGetValue(n, out int idx))
                    {
                        idx = names.Count;
                        names.Add(n);
                        nameIndex[n] = idx;
                    }
                    sb.Append('"').Append(F(lo)).Append('|').Append(F(hi)).Append('|').Append(solid ? '1' : '0').Append('|').Append(idx).Append('"');
                }
            }
            sb.Append("]}");
        }

        private static void AppendZone(StringBuilder sb, GameObject go)
        {
            sb.Append("{\"name\":\"").Append(Esc(go.name)).Append("\",\"path\":\"").Append(Esc(PathOf(go.transform)))
              .Append("\",\"active\":").Append(go.activeInHierarchy ? "true" : "false");
            Vector3 p = go.transform.position;
            sb.Append(",\"pos\":[").Append(F(p.x)).Append(',').Append(F(p.y)).Append(',').Append(F(p.z)).Append(']');
            sb.Append(",\"rotY\":").Append(F(go.transform.eulerAngles.y));
            if (TryRendererBounds(go, out Bounds rb)) AppendBounds(sb, "r", rb);
            Collider[] cols = go.GetComponentsInChildren<Collider>(false);
            bool any = false;
            Bounds cb = new Bounds();
            foreach (Collider c in cols)
            {
                if (!c.enabled || c.bounds.center.magnitude > MaxSaneDistance) continue;
                if (!any) { cb = c.bounds; any = true; }
                else cb.Encapsulate(c.bounds);
            }
            if (any) AppendBounds(sb, "c", cb);
            sb.Append(",\"children\":[");
            for (int i = 0; i < go.transform.childCount && i < 60; i++)
            {
                Transform ch = go.transform.GetChild(i);
                if (i > 0) sb.Append(',');
                sb.Append("{\"n\":\"").Append(Esc(ch.name)).Append('"');
                if (TryRendererBounds(ch.gameObject, out Bounds chb)) AppendBounds(sb, "r", chb);
                sb.Append('}');
            }
            sb.Append("]}");
        }

        private static bool TryRendererBounds(GameObject go, out Bounds b)
        {
            b = new Bounds();
            bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || r is ParticleSystemRenderer || r.bounds.center.magnitude > MaxSaneDistance || r.bounds.size.magnitude > 2000f) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return any;
        }

        private static IEnumerable<GameObject> FindAllByName(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) yield return t.gameObject;
        }

        private static string MatchKey(string name, string path)
        {
            foreach (string k in KeyWords)
                if (name.Contains(k)) return k;
            foreach (string k in KeyWords)
                if (path.Contains(k)) return k;
            return null;
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (Transform c = t; c != null && parts.Count < 6; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static void AppendBounds(StringBuilder sb, string key, Bounds b)
        {
            sb.Append(",\"").Append(key).Append("\":[").Append(F(b.min.x)).Append(',').Append(F(b.min.y)).Append(',').Append(F(b.min.z))
              .Append(',').Append(F(b.max.x)).Append(',').Append(F(b.max.y)).Append(',').Append(F(b.max.z)).Append(']');
        }

        private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
