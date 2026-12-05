using AirfixDogfighter.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/1b. Ana Menü: Hikaye Seferi + Serbest Uçuş İstasyonları" (MainMenuWorkbench; tekrar çalıştırılabilir, sahneyi
    /// yeniden kurmaz — sonradan yapılan uçak/boya yapılandırması korunur):
    ///  • Hangar istasyonunun kartı "HİKAYE SEFERİ" olur (tıklayınca görev defteri açılır),
    ///  • Mantar panodaki görev haritası (CorkPins/MissionMap) SERBEST UÇUŞ istasyonu olur: collider + MainMenuStation(FreeFlight)
    ///    + harita üstünde sarı etiket şeridi ve "SERBEST UÇUŞ" yazısı; üzerine gelince harita hafifçe büyür.
    /// "Airfix/1. Ana Menü Sahnesini Kur" da aynı adımı uygular.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string FreeFlightLabelName = "FreeFlightLabel";

        [MenuItem("Airfix/1b. Ana Menü: Hikaye Seferi + Serbest Uçuş İstasyonları", false, 2)]
        public static void SetupMenuStations()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != MainMenuScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
            }

            var controller = Object.FindAnyObjectByType<MainMenuController>(FindObjectsInactive.Include);
            GameObject root = FindSceneRoot(scene, "Workbench");
            if (controller == null || root == null)
            {
                Debug.LogError("[Airfix/1b] MainMenuController ya da Workbench yok — önce Airfix/1 ile ana menüyü kurun.");
                return;
            }

            string report = ApplyMenuStationExtras(root.transform, controller);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            Debug.Log("[Airfix/1b] " + report + "\n  " + (saved ? "Kaydedildi: " : "KAYDEDİLEMEDİ: ") + scene.path);
        }

        /// <summary>Hangar kartı etiketi + panodaki harita = Serbest Uçuş istasyonu. Rapor satırı döner.</summary>
        private static string ApplyMenuStationExtras(Transform root, MainMenuController controller)
        {
            var report = new System.Text.StringBuilder();

            Transform playLabel = root.Find("Station_Play_Hangar/StickyNote/Label");
            if (playLabel != null && playLabel.TryGetComponent(out TextMeshPro playText))
            {
                Undo.RecordObject(playText, "Hikaye Seferi etiketi");
                playText.text = "HİKAYE\nSEFERİ";
                EditorUtility.SetDirty(playText);
                report.Append("Hangar kartı: HİKAYE SEFERİ");
            }
            else
            {
                report.Append("Hangar kartı etiketi bulunamadı");
            }

            Transform map = root.Find("CorkPins/MissionMap");
            if (map == null) return report.Append(" | CorkPins/MissionMap yok — Serbest Uçuş istasyonu kurulamadı").ToString();

            if (!map.TryGetComponent(out BoxCollider box)) box = Undo.AddComponent<BoxCollider>(map.gameObject);
            box.center = Vector3.zero;
            box.size = new Vector3(0.4f, 0.29f, 0.02f);

            if (!map.TryGetComponent(out MainMenuStation station)) station = Undo.AddComponent<MainMenuStation>(map.gameObject);
            var so = new SerializedObject(station);
            so.FindProperty("_kind").intValue = (int)MainMenuStationKind.FreeFlight;
            SetObject(so, "_controller", controller);
            SetObject(so, "_stickyNote", map);   // hover'da harita büyür
            so.FindProperty("_hoverScale").floatValue = 1.08f;
            so.ApplyModifiedPropertiesWithoutUndo();

            Transform oldLabel = map.Find(FreeFlightLabelName);
            if (oldLabel != null) Undo.DestroyObjectImmediate(oldLabel.gameObject);
            var label = new GameObject(FreeFlightLabelName).transform;
            Undo.RegisterCreatedObjectUndo(label.gameObject, "Serbest Uçuş etiketi");
            label.SetParent(map, false);
            label.localPosition = new Vector3(0f, -0.045f, 0f);
            label.localRotation = Quaternion.identity;
            // Pano lamba ışığının dışında kalıyor: etiket hafif kendinden aydınlatmalı sarı kağıt, büyük koyu yazı
            Part(label, PrimitiveType.Cube, "Strip", new Vector3(0f, 0f, -0.003f), Vector3.zero, new Vector3(0.37f, 0.11f, 0.001f),
                GetOrCreateEmissiveMaterial(MenuMaterialFolder, "Menu_FreeFlightNote", new Color(1f, 0.86f, 0.32f), 0.45f), false);
            Part(label, PrimitiveType.Cube, "Tape", new Vector3(-0.165f, 0.045f, -0.0036f), new Vector3(0f, 0f, 35f), new Vector3(0.08f, 0.026f, 0.0005f),
                MenuMat("Menu_Tape", new Color(0.95f, 0.92f, 0.78f), 0.3f), false);
            WorldText(label, "Text", "SERBEST\nUÇUŞ", new Vector3(0f, 0f, -0.0042f), new Vector2(350f, 105f), 46, new Color(0.13f, 0.12f, 0.15f));

            report.Append(" | Panodaki harita: SERBEST UÇUŞ istasyonu (collider + etiket)");
            return report.ToString();
        }
    }
}
