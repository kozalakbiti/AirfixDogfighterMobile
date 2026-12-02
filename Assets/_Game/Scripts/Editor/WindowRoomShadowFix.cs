using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/8. Pencereli Oda Gölge Titremesi Düzeltmesi" (savaş sahnesi, yerinde ve tekrar çalıştırılabilir; Airfix/7'den sonra):
    ///  • Ana Directional ışık: derinlik bias 0.15 / normal bias 1.2 (ışık başına, Airfix/7 ile aynı sabitler).
    ///  • Kalite seviyelerindeki tüm URP Asset'lerinde Shadow Cascade Count = 1 (kamera hareket ederken cascade geçişi
    ///    pencere çerçevesi gölgelerini parke üzerinde titretiyordu).
    ///  • 2. kat merdiven çıkışının karşısındaki iki pencereli odanın (zemin merkezi ≈ (-29.5, -14.2)) parkesinin altındaki
    ///    alt plaka, parke yüzeyine 8 cm'den yakınsa 4 cm daha aşağı indirilir.
    /// Konak duvarlarına, banyoya, kapılara dokunulmaz; hiçbir şey silinip yeniden kurulmaz.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private static readonly Vector2 WindowRoomCenterXZ = new Vector2(-29.52f, -14.19f);
        private const float WindowRoomPlateDrop = 0.04f;
        private const float WindowRoomMinGap = 0.075f;

        [MenuItem("Airfix/8. Pencereli Oda Gölge Titremesi Düzeltmesi", false, 8)]
        public static void FixWindowRoomShadowFlicker()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Scene scene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();

            string lights = FixShadowLights(scene);
            string plate = DropWindowRoomPlate(scene);

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            string cascades = SetSingleShadowCascade();

            Debug.Log("[Airfix/8] Işık: " + lights);
            Debug.Log("[Airfix/8] Alt plaka: " + plate);
            Debug.Log("[Airfix/8] URP cascade: " + cascades);
            Debug.Log("[Airfix/8] " + (saved ? "Kaydedildi: " : "KAYDEDİLEMEDİ: ") + scene.path);
        }

        private static string DropWindowRoomPlate(Scene scene)
        {
            GameObject mansion = FindSceneRoot(scene, MansionRootName);
            GameObject sub = FindSceneRoot(scene, SubfloorName);
            if (mansion == null || sub == null) return "konak veya " + SubfloorName + " yok — atlandı";

            // Odanın parke zemini: üst kattaki, oda merkezini örten en geniş düz zemin
            Renderer floor = null;
            foreach (Renderer r in mansion.GetComponentsInChildren<Renderer>(false))
            {
                Bounds b = r.bounds;
                if (!(r is MeshRenderer) || b.size.y > 0.05f || b.max.y < UpperFloorMinY || !ContainsXZ(b, WindowRoomCenterXZ)) continue;
                if (floor == null || b.size.x * b.size.z > floor.bounds.size.x * floor.bounds.size.z) floor = r;
            }
            if (floor == null) return "pencereli oda zemini bulunamadı";
            float surface = floor.bounds.max.y;

            int dropped = 0;
            string report = "";
            for (int i = 0; i < sub.transform.childCount; i++)
            {
                Transform t = sub.transform.GetChild(i);
                Renderer r = t.GetComponent<Renderer>();
                if (r == null || !ContainsXZ(r.bounds, WindowRoomCenterXZ)) continue;
                float gap = surface - r.bounds.max.y;
                if (gap >= WindowRoomMinGap)
                {
                    report += t.name + " zaten " + (gap * 100f).ToString("0.0") + " cm altta; ";
                    continue;
                }
                Undo.RecordObject(t, "Drop Window Room Plate");
                t.position += new Vector3(0f, -WindowRoomPlateDrop, 0f);
                dropped++;
                report += t.name + " " + (gap * 100f).ToString("0.0") + " → " + ((gap + WindowRoomPlateDrop) * 100f).ToString("0.0") + " cm; ";
            }
            Physics.SyncTransforms();
            return floor.name + " (y=" + surface.ToString("0.000") + "): " + (report.Length == 0 ? "altında plaka yok" : report) + "indirilen " + dropped;
        }

        private static bool ContainsXZ(Bounds b, Vector2 p)
        {
            return p.x > b.min.x && p.x < b.max.x && p.y > b.min.z && p.y < b.max.z;
        }

        private static string SetSingleShadowCascade()
        {
            string report = "";
            for (int i = 0; i < QualitySettings.count; i++)
            {
                var rp = QualitySettings.GetRenderPipelineAssetAt(i) as UniversalRenderPipelineAsset;
                if (rp == null) continue;
                string path = AssetDatabase.GetAssetPath(rp);
                if (rp.shadowCascadeCount != 1)
                {
                    Undo.RecordObject(rp, "Single Shadow Cascade");
                    rp.shadowCascadeCount = 1;
                    EditorUtility.SetDirty(rp);
                }
                report += path + "=1; ";
            }
            AssetDatabase.SaveAssets();
            return report.Length == 0 ? "URP Asset yok" : report;
        }
    }
}
