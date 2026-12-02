using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/7. Üst Kat Z-Fighting ve Gölge Titremesi Düzeltmesi" (savaş sahnesi, yerinde ve tekrar çalıştırılabilir):
    ///  • 2. kat alt plakaları (Airfix_UpperSubfloor): her plaka, örttüğü konak zeminlerinin gerçek yürüme yüzeyinin (mesh'teki
    ///    yukarı bakan en alçak üst düzlem) en az 3 cm altına iner; üst üste binen plakalar grafik boyamayla farklı katmanlara
    ///    ayrılır (katman başına 1 cm) — eş düzlemli titreşen yüzey kalmaz. Plakalar silinip yeniden kurulmaz, yalnızca y'de kayar.
    ///  • Işıklar: yalnızca en güçlü Directional ışık gölge üretir (diğer tüm ışıklarda LightShadows.None); ana ışığın URP
    ///    bias'ı iç mekân için ışık başına ayarlanır (pipeline varsayılanı 0.1 derinlik bias'ı iç duvar/zeminlerde gölge
    ///    "acne" titremesine yol açıyordu). URP Asset'lerine dokunulmaz.
    /// Konak duvarlarına, banyoya, kapılara dokunulmaz.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const float SubfloorClearance = 0.03f;   // plaka üstü, zemin yüzeyinin en az 3 cm (oyun ölçeğinde 3 mm) altında
        private const float SubfloorLayerStep = 0.01f;   // üst üste binen plakalar arası kot farkı
        // Airfix/8 (pencereli oda) ile güncellendi: derinlik bias'ı düşük, normal bias yüksek; cascade = 1 ile birlikte kullanılır
        private const float SunDepthBias = 0.15f;
        private const float SunNormalBias = 1.2f;

        [MenuItem("Airfix/7. Üst Kat Z-Fighting ve Gölge Titremesi Düzeltmesi", false, 7)]
        public static void FixUpperFloorFlicker()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Scene scene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();

            string sub = RelayerUpperSubfloor(scene);
            string props = SeparateCoplanarProps(scene);
            string lights = FixShadowLights(scene);

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            Debug.Log("[Airfix/7] Alt plakalar: " + sub);
            Debug.Log("[Airfix/7] Eş düzlem dekor: " + props);
            Debug.Log("[Airfix/7] Işıklar: " + lights);
            Debug.Log("[Airfix/7] " + (saved ? "Kaydedildi: " : "KAYDEDİLEMEDİ: ") + scene.path);
        }

        // ================================================================ Alt plakalar

        private static string RelayerUpperSubfloor(Scene scene)
        {
            GameObject sub = FindSceneRoot(scene, SubfloorName);
            if (sub == null) return SubfloorName + " yok — atlandı";
            GameObject mansion = FindSceneRoot(scene, MansionRootName);
            if (mansion == null) return MansionRootName + " yok — atlandı";

            var floors = new List<Renderer>();
            foreach (Renderer r in mansion.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || !(r is MeshRenderer)) continue;
                string n = r.name.ToLowerInvariant();
                string parent = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : "";
                if (!(ContainsAny(n, FloorObjectWords) || ContainsAny(parent, FloorObjectWords)) || ContainsAny(n, FloorObjectExcludeWords)) continue;
                floors.Add(r);
            }
            return LayerSubfloorPlates(sub.transform, floors, true);
        }

        /// <summary>
        /// Plakaları örttükleri zeminlerin gerçek yüzeyinin altına indirir ve çakışanları katmanlar. BuildUpperSubfloor da kurulumdan
        /// sonra bunu çağırır (yeniden kurulumda da titreme olmaz).
        /// </summary>
        private static string LayerSubfloorPlates(Transform root, List<Renderer> floors, bool undo)
        {
            var surfaceCache = new Dictionary<Renderer, float>();
            var plates = new List<Transform>();
            var rects = new List<Rect>();
            for (int i = 0; i < root.childCount; i++)
            {
                Transform t = root.GetChild(i);
                Renderer r = t.GetComponent<Renderer>();
                if (r == null) continue;
                Bounds b = r.bounds;
                plates.Add(t);
                rects.Add(Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z));
            }

            // Greedy grafik boyama: alanı örtüşen plakalar aynı katmana düşmez
            var layer = new int[plates.Count];
            int maxLayer = 0;
            for (int i = 0; i < plates.Count; i++)
            {
                int l = 0;
                bool clash = true;
                while (clash)
                {
                    clash = false;
                    for (int j = 0; j < i; j++)
                    {
                        if (layer[j] == l && Overlaps(rects[i], rects[j])) { clash = true; l++; break; }
                    }
                }
                layer[i] = l;
                maxLayer = Mathf.Max(maxLayer, l);
            }

            int moved = 0;
            float maxShift = 0f;
            for (int i = 0; i < plates.Count; i++)
            {
                Transform t = plates[i];
                Bounds b = t.GetComponent<Renderer>().bounds;
                float surface = float.MaxValue;
                foreach (Renderer f in floors)
                {
                    Bounds fb = f.bounds;
                    if (fb.max.y < b.max.y - 1.5f || fb.min.y > b.max.y + 1.5f) continue;
                    if (!Overlaps(rects[i], Rect.MinMaxRect(fb.min.x, fb.min.z, fb.max.x, fb.max.z))) continue;
                    if (!surfaceCache.TryGetValue(f, out float s)) surfaceCache[f] = s = WalkSurfaceY(f, b.max.y);
                    surface = Mathf.Min(surface, s);
                }
                if (surface == float.MaxValue) continue;

                float targetTop = surface - SubfloorClearance - layer[i] * SubfloorLayerStep;
                float delta = targetTop - b.max.y;
                if (Mathf.Abs(delta) < 0.0005f) continue;
                if (undo) Undo.RecordObject(t, "Relayer Subfloor");
                t.position += new Vector3(0f, delta, 0f);
                moved++;
                maxShift = Mathf.Max(maxShift, Mathf.Abs(delta));
            }
            Physics.SyncTransforms();
            return plates.Count + " plaka, " + (maxLayer + 1) + " katman; kaydırılan " + moved + " (en fazla " + (maxShift * 100f).ToString("0.0") + " cm)";
        }

        private static bool Overlaps(Rect a, Rect b)
        {
            return Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin) > 0.01f && Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin) > 0.01f;
        }

        /// <summary>
        /// Zemin objesinin gerçek yürüme yüzeyi: mesh'teki yukarı bakan, ≥ 1 m² üçgen düzlemlerinden plakanın kotuna (±1.5)
        /// en yakın olanların en alçağı. Mesh okunamazsa bounds üstü.
        /// </summary>
        private static float WalkSurfaceY(Renderer floor, float nearY)
        {
            var mf = floor.GetComponent<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null || !mesh.isReadable) return floor.bounds.max.y;
            Vector3[] v = mesh.vertices;
            int[] tri = mesh.triangles;
            Transform tr = floor.transform;
            var area = new Dictionary<int, float>();
            for (int i = 0; i < tri.Length; i += 3)
            {
                Vector3 a = tr.TransformPoint(v[tri[i]]), b = tr.TransformPoint(v[tri[i + 1]]), c = tr.TransformPoint(v[tri[i + 2]]);
                Vector3 n = Vector3.Cross(b - a, c - a);
                float ar = n.magnitude * 0.5f;
                if (ar < 1e-4f || n.y / (ar * 2f) < 0.98f) continue;
                float y = (a.y + b.y + c.y) / 3f;
                if (Mathf.Abs(y - nearY) > 1.5f) continue;
                int key = Mathf.RoundToInt(y * 500f);
                area.TryGetValue(key, out float s);
                area[key] = s + ar;
            }
            float best = float.MaxValue;
            foreach (KeyValuePair<int, float> kv in area)
            {
                if (kv.Value >= 1f) best = Mathf.Min(best, kv.Key / 500f);
            }
            return best == float.MaxValue ? floor.bounds.max.y : best;
        }

        // ================================================================ Eş düzlem dekor objeleri (üst kat)

        private static readonly string[] StructureWords = { "wall", "ceiling", "floor", "door", "window", "bath", "duvar", "tavan", "kapı", "skirting" };
        private const float UpperFloorMinY = 34.5f;
        private const float CoplanarTolerance = 0.004f;

        private struct UpPlane
        {
            public Transform Mover;
            public float Y, Area;
            public Rect Rect;
        }

        /// <summary>
        /// Üst kattaki konak dekor objelerinden (duvar/tavan/zemin/kapı/pencere/banyo hariç) yukarı bakan yüzeyleri aynı kotta
        /// (≤ 4 mm) ve örtüşen çiftleri bulur; küçük olanı 1 cm yukarı kaldırır (ör. üst üste kâğıtlar, korkuluk tabanları).
        /// LOD grubunun kökü taşınır. Tekrar çalıştırıldığında fark 1 cm olduğundan yeniden taşımaz.
        /// </summary>
        private static string SeparateCoplanarProps(Scene scene)
        {
            GameObject mansion = FindSceneRoot(scene, MansionRootName);
            if (mansion == null) return MansionRootName + " yok — atlandı";

            var planes = new List<UpPlane>();
            foreach (MeshFilter mf in mansion.GetComponentsInChildren<MeshFilter>(false))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                Mesh mesh = mf.sharedMesh;
                if (mr == null || !mr.enabled || mesh == null || !mesh.isReadable || mr.bounds.max.y < UpperFloorMinY) continue;
                LODGroup lod = mf.GetComponentInParent<LODGroup>();
                Transform mover = lod != null ? lod.transform : mf.transform;
                if (mover == mansion.transform || ContainsAny(mover.name.ToLowerInvariant(), StructureWords)) continue;
                if (lod != null && !IsLod0(lod, mr)) continue;   // aynı objenin düşük LOD'u ayrıca sayılmasın

                Vector3[] v = mesh.vertices;
                int[] tri = mesh.triangles;
                Transform tr = mf.transform;
                var byY = new Dictionary<int, UpPlane>();
                for (int i = 0; i < tri.Length; i += 3)
                {
                    Vector3 a = tr.TransformPoint(v[tri[i]]), b = tr.TransformPoint(v[tri[i + 1]]), c = tr.TransformPoint(v[tri[i + 2]]);
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    float ar = n.magnitude * 0.5f;
                    if (ar < 1e-4f || n.y / (ar * 2f) < 0.98f) continue;
                    float y = (a.y + b.y + c.y) / 3f;
                    if (y < UpperFloorMinY) continue;
                    int key = Mathf.RoundToInt(y / 0.002f);
                    Rect r = Rect.MinMaxRect(Mathf.Min(a.x, Mathf.Min(b.x, c.x)), Mathf.Min(a.z, Mathf.Min(b.z, c.z)), Mathf.Max(a.x, Mathf.Max(b.x, c.x)), Mathf.Max(a.z, Mathf.Max(b.z, c.z)));
                    if (byY.TryGetValue(key, out UpPlane p))
                    {
                        p.Area += ar;
                        p.Rect = Rect.MinMaxRect(Mathf.Min(p.Rect.xMin, r.xMin), Mathf.Min(p.Rect.yMin, r.yMin), Mathf.Max(p.Rect.xMax, r.xMax), Mathf.Max(p.Rect.yMax, r.yMax));
                        byY[key] = p;
                    }
                    else byY[key] = new UpPlane { Mover = mover, Y = y, Area = ar, Rect = r };
                }
                foreach (UpPlane p in byY.Values) if (p.Area >= 0.05f) planes.Add(p);
            }

            var raised = new HashSet<Transform>();
            var names = new List<string>();
            for (int i = 0; i < planes.Count; i++)
            {
                for (int j = i + 1; j < planes.Count; j++)
                {
                    UpPlane a = planes[i], b = planes[j];
                    if (a.Mover == b.Mover || Mathf.Abs(a.Y - b.Y) > CoplanarTolerance) continue;
                    float ou = Mathf.Min(a.Rect.xMax, b.Rect.xMax) - Mathf.Max(a.Rect.xMin, b.Rect.xMin);
                    float ow = Mathf.Min(a.Rect.yMax, b.Rect.yMax) - Mathf.Max(a.Rect.yMin, b.Rect.yMin);
                    if (ou < 0.05f || ow < 0.05f || ou * ow < 0.02f) continue;
                    Transform mover = a.Area <= b.Area ? a.Mover : b.Mover;
                    if (raised.Contains(a.Mover) || raised.Contains(b.Mover)) continue;
                    Undo.RecordObject(mover, "Separate Coplanar Prop");
                    mover.position += new Vector3(0f, SubfloorLayerStep, 0f);
                    raised.Add(mover);
                    names.Add(mover.name);
                }
            }
            return raised.Count == 0 ? "çakışan dekor yok" : raised.Count + " obje 1 cm kaldırıldı: " + string.Join(", ", names.ToArray());
        }

        private static bool IsLod0(LODGroup group, Renderer r)
        {
            LOD[] lods = group.GetLODs();
            if (lods.Length == 0) return true;
            foreach (Renderer x in lods[0].renderers) if (x == r) return true;
            return false;
        }

        // ================================================================ Işıklar

        private static string FixShadowLights(Scene scene)
        {
            Light sun = null;
            var all = new List<Light>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Light l in root.GetComponentsInChildren<Light>(true))
                {
                    all.Add(l);
                    if (l.type == LightType.Directional && l.isActiveAndEnabled && (sun == null || l.intensity > sun.intensity)) sun = l;
                }
            }
            if (sun == null) return "Directional ışık yok";

            int disabled = 0;
            foreach (Light l in all)
            {
                if (l == sun || l.shadows == LightShadows.None) continue;
                Undo.RecordObject(l, "Disable Shadows");
                l.shadows = LightShadows.None;
                disabled++;
            }

            Undo.RecordObject(sun, "Sun Shadow Bias");
            if (sun.shadows == LightShadows.None) sun.shadows = LightShadows.Hard;
            sun.shadowBias = SunDepthBias;
            sun.shadowNormalBias = SunNormalBias;
            sun.shadowNearPlane = Mathf.Max(sun.shadowNearPlane, 0.2f);
            var data = sun.GetComponent<UniversalAdditionalLightData>();
            if (data == null) data = Undo.AddComponent<UniversalAdditionalLightData>(sun.gameObject);
            Undo.RecordObject(data, "Sun Shadow Bias");
            data.usePipelineSettings = false;   // ışık başına bias (URP Asset'lerine dokunmadan)
            EditorUtility.SetDirty(sun);
            EditorUtility.SetDirty(data);

            return all.Count + " ışık; gölge üreten yalnızca " + sun.name + " (" + sun.shadows + "), ek kapatılan " + disabled +
                   "; bias derinlik " + SunDepthBias + " / normal " + SunNormalBias + " (ışık başına)";
        }
    }
}
