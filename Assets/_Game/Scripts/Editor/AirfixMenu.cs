using System.Collections.Generic;
using AirfixDogfighter.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// Sade Airfix menüsü (3 komut):
    ///  1. Ana Menü Sahnesini Kur      → MainMenuWorkbench.unity'yi sıfırdan üretir (maketçi çalışma masası).
    ///  2. Savaş Sahnesini Güncelle    → banyo kapısı kasaya oturur, kütüphane kulpu, duraklat menüsü, uçak boyası.
    ///  3. Paket Materyallerini URP'ye Dönüştür (ThirdPartyMaterialConverter).
    /// Her iki sahne komutu Build Settings'i de günceller: 0 = MainMenuWorkbench, 1 = VictorianAirfixBattle.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private const string MainMenuScenePath = SceneFolder + "/MainMenuWorkbench.unity";
        private const string MenuMaterialFolder = "Assets/_Game/Materials/MainMenu";
        private const string PauseMenuRootName = "Airfix_PauseMenu";

        // Masa ölçüsü (metre ölçeğinde küçük sahne): masa üstü y = 0.9
        private const float DeskTop = 0.9f;
        private static readonly Vector3 CamOverviewPos = new Vector3(0f, 1.75f, -1.75f);
        private static readonly Vector3 CamOverviewTarget = new Vector3(0f, 1.35f, 0.3f);

        // ================================================================ 1. Ana menü

        [MenuItem("Airfix/1. Ana Menü Sahnesini Kur", false, 1)]
        public static void BuildMainMenuScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Material wood = MenuMat("Menu_DeskWood", new Color(0.42f, 0.27f, 0.15f), 0.35f);
            Material darkWood = MenuMat("Menu_DarkWood", new Color(0.26f, 0.15f, 0.08f), 0.3f);
            Material floor = MenuMat("Menu_Floor", new Color(0.2f, 0.13f, 0.08f), 0.2f);
            Material wallpaper = MenuMat("Menu_Wallpaper", new Color(0.19f, 0.27f, 0.22f), 0.1f);
            Material cork = MenuMat("Menu_Cork", new Color(0.7f, 0.52f, 0.32f), 0.05f);
            Material paper = MenuMat("Menu_StickyNote", new Color(1f, 0.88f, 0.3f), 0.1f);
            Material pinRed = MenuMat("Menu_PinRed", new Color(0.8f, 0.1f, 0.08f), 0.6f);
            Material metal = MenuMat("Menu_Metal", new Color(0.72f, 0.72f, 0.7f), 0.65f);

            var root = new GameObject("Workbench").transform;

            // --- Oda: zemin, duvar, masa
            Box(root, "Floor", new Vector3(0f, -0.01f, 0f), new Vector3(10f, 0.02f, 8f), floor, 0f, false, false);
            Box(root, "Wall", new Vector3(0f, 1.75f, 0.8f), new Vector3(8f, 3.5f, 0.1f), wallpaper, 0f, false, false);
            Box(root, "DeskTop", new Vector3(0f, DeskTop - 0.03f, 0f), new Vector3(2.7f, 0.06f, 1.3f), wood, 0f, true, true);
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -1.25f : 1.25f, z = i < 2 ? -0.55f : 0.55f;
                Box(root, "DeskLeg_" + i, new Vector3(x, (DeskTop - 0.06f) * 0.5f, z), new Vector3(0.08f, DeskTop - 0.06f, 0.08f), darkWood, 0f, true, false);
            }
            Box(root, "DeskApron", new Vector3(0f, DeskTop - 0.1f, -0.6f), new Vector3(2.5f, 0.08f, 0.03f), darkWood, 0f, false, false);

            // --- Mantar pano + iğneli kâğıtlar
            BuildCorkBoard(root, cork, darkWood, pinRed);
            // --- Kanatlı başlık
            BuildTitle(root);

            // --- Kamera, ışık, olay sistemi
            Camera cam = BuildMenuCamera(out Transform overviewPose);
            BuildMenuLights(root, metal, darkWood);
            BuildEventSystem();

            // --- Denetleyici
            var controllerGo = new GameObject("MainMenu");
            var controller = controllerGo.AddComponent<MainMenuController>();

            // --- İstasyonlar
            Transform play = BuildPlayStation(root, controller, paper, pinRed, darkWood);
            Transform paint = BuildPaintStation(root, controller, paper, pinRed, darkWood, metal, out PlanePaint modelPlane, out Transform paintPose);
            Transform books = BuildBookStation(root, controller, paper, pinRed, darkWood);
            BuildDeskClutter(root, metal);

            var so = new SerializedObject(controller);
            SetObject(so, "_camera", cam);
            SetObject(so, "_overviewPose", overviewPose);
            SetObject(so, "_paintPose", paintPose);
            SetObject(so, "_modelPlane", modelPlane);
            SetObject(so, "_modelPlaneSpin", modelPlane.transform);
            so.ApplyModifiedPropertiesWithoutUndo();

            // Işık / ortam
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.34f, 0.29f, 0.24f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;

            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, MainMenuScenePath);
            string build = RegisterBuildScenes();
            Debug.Log("[Airfix] Ana menü sahnesi " + (saved ? "kuruldu: " + MainMenuScenePath : "KAYDEDİLEMEDİ") +
                      "\n  İstasyonlar: " + play.name + ", " + paint.name + ", " + books.name + "\n  " + build);
        }

        private static Material MenuMat(string name, Color color, float smoothness = 0.25f)
        {
            return GetOrCreateMaterial(MenuMaterialFolder, name, color, LitShader, smoothness);
        }

        private static Camera BuildMenuCamera(out Transform overviewPose)
        {
            var poses = new GameObject("CameraPoses").transform;
            overviewPose = Empty(poses, "CameraPose_Overview", CamOverviewPos);
            overviewPose.rotation = Quaternion.LookRotation(CamOverviewTarget - CamOverviewPos);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.06f, 0.05f);
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 30f;
            camGo.transform.SetPositionAndRotation(overviewPose.position, overviewPose.rotation);
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<PhysicsRaycaster>();   // 3D istasyonlara dokunma / tıklama
            return cam;
        }

        private static void BuildMenuLights(Transform root, Material metal, Material darkWood)
        {
            var sunGo = new GameObject("Window Light");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.92f, 0.8f);
            sun.intensity = 0.9f;
            sun.shadows = LightShadows.Soft;
            sunGo.transform.rotation = Quaternion.Euler(52f, -35f, 0f);

            // Masa lambası (gölgesiz spot; mobil)
            Transform lamp = Empty(root, "DeskLamp", new Vector3(1.08f, DeskTop, 0.45f));
            Part(lamp, PrimitiveType.Cylinder, "Base", new Vector3(0f, 0.01f, 0f), Vector3.zero, new Vector3(0.16f, 0.01f, 0.16f), darkWood);
            Part(lamp, PrimitiveType.Cylinder, "Arm1", new Vector3(0f, 0.2f, -0.04f), new Vector3(-12f, 0f, 0f), new Vector3(0.018f, 0.2f, 0.018f), metal);
            Part(lamp, PrimitiveType.Cylinder, "Arm2", new Vector3(-0.08f, 0.44f, -0.14f), new Vector3(-50f, 40f, 0f), new Vector3(0.016f, 0.13f, 0.016f), metal);
            Part(lamp, PrimitiveType.Sphere, "Shade", new Vector3(-0.17f, 0.5f, -0.24f), new Vector3(30f, 0f, 0f), new Vector3(0.14f, 0.1f, 0.14f), darkWood);

            var spotGo = new GameObject("Lamp Light");
            spotGo.transform.SetParent(lamp, false);
            spotGo.transform.localPosition = new Vector3(-0.17f, 0.46f, -0.24f);
            spotGo.transform.rotation = Quaternion.LookRotation(new Vector3(-0.2f, DeskTop, -0.05f) - spotGo.transform.position);
            var spot = spotGo.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = new Color(1f, 0.82f, 0.55f);
            spot.intensity = 2.2f;
            spot.range = 3.5f;
            spot.spotAngle = 95f;
            spot.shadows = LightShadows.None;
        }

        private static void BuildEventSystem()
        {
            var es = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            var module = es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            module.AssignDefaultActions();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
        }

        private static void BuildCorkBoard(Transform root, Material cork, Material frame, Material pin)
        {
            const float cy = 1.5f, z = 0.745f, w = 2.0f, h = 0.8f;
            Box(root, "CorkBoard", new Vector3(0f, cy, z), new Vector3(w, h, 0.03f), cork, 0f, false, false);
            Box(root, "CorkFrame_Top", new Vector3(0f, cy + h * 0.5f + 0.02f, z - 0.005f), new Vector3(w + 0.08f, 0.04f, 0.045f), frame, 0f, false, false);
            Box(root, "CorkFrame_Bottom", new Vector3(0f, cy - h * 0.5f - 0.02f, z - 0.005f), new Vector3(w + 0.08f, 0.04f, 0.045f), frame, 0f, false, false);
            Box(root, "CorkFrame_Left", new Vector3(-w * 0.5f - 0.02f, cy, z - 0.005f), new Vector3(0.04f, h, 0.045f), frame, 0f, false, false);
            Box(root, "CorkFrame_Right", new Vector3(w * 0.5f + 0.02f, cy, z - 0.005f), new Vector3(0.04f, h, 0.045f), frame, 0f, false, false);

            Transform board = Empty(root, "CorkPins", new Vector3(0f, cy, z - 0.017f));
            PinnedSheet(board, "Blueprint", new Vector2(-0.58f, 0.03f), new Vector2(0.46f, 0.32f), 4f,
                MenuMat("Menu_Blueprint", new Color(0.14f, 0.28f, 0.52f), 0.1f), pin);
            PinnedSheet(board, "MissionMap", new Vector2(0.02f, -0.05f), new Vector2(0.38f, 0.27f), -2f,
                MenuMat("Menu_MapPaper", new Color(0.82f, 0.74f, 0.55f), 0.1f), pin);
            PinnedSheet(board, "Photo", new Vector2(0.6f, 0.06f), new Vector2(0.26f, 0.19f), -7f,
                MenuMat("Menu_PhotoPaper", new Color(0.9f, 0.88f, 0.82f), 0.2f), pin);
            Material line = MenuMat("Menu_BlueprintLine", new Color(0.85f, 0.9f, 0.95f), 0.1f);
            Transform bp = board.Find("Blueprint");
            Part(bp, PrimitiveType.Cube, "Fuselage", new Vector3(0f, 0f, -0.002f), Vector3.zero, new Vector3(0.3f, 0.012f, 0.001f), line, false);
            Part(bp, PrimitiveType.Cube, "Wing", new Vector3(0.03f, 0f, -0.002f), Vector3.zero, new Vector3(0.05f, 0.24f, 0.001f), line, false);
            Part(bp, PrimitiveType.Cube, "Tail", new Vector3(-0.13f, 0f, -0.002f), Vector3.zero, new Vector3(0.025f, 0.1f, 0.001f), line, false);
        }

        private static void PinnedSheet(Transform board, string name, Vector2 pos, Vector2 size, float roll, Material m, Material pin)
        {
            Transform sheet = Empty(board, name, new Vector3(pos.x, pos.y, 0f), new Vector3(0f, 0f, roll));
            Part(sheet, PrimitiveType.Cube, "Sheet", Vector3.zero, Vector3.zero, new Vector3(size.x, size.y, 0.002f), m, false);
            Part(sheet, PrimitiveType.Sphere, "Pin", new Vector3(0f, size.y * 0.42f, -0.008f), Vector3.zero, Vector3.one * 0.02f, pin);
        }

        private static void BuildTitle(Transform root)
        {
            Material plate = MenuMat("Menu_TitlePlate", new Color(0.58f, 0.08f, 0.06f), 0.45f);
            Material gold = MenuMat("Menu_TitleWing", new Color(0.86f, 0.68f, 0.3f), 0.55f);
            Material blue = MenuMat("Menu_RoundelBlue", new Color(0.12f, 0.2f, 0.45f), 0.3f);
            Material white = MenuMat("Menu_RoundelWhite", new Color(0.95f, 0.95f, 0.92f), 0.3f);
            Material red = MenuMat("Menu_RoundelRed", new Color(0.75f, 0.1f, 0.1f), 0.3f);

            Transform title = Empty(root, "Title_AirfixDogfighter", new Vector3(0f, 2.02f, 0.72f));
            Part(title, PrimitiveType.Cube, "Plate", Vector3.zero, Vector3.zero, new Vector3(1.2f, 0.22f, 0.025f), plate, false);
            Part(title, PrimitiveType.Cube, "PlateTrim", new Vector3(0f, 0f, 0.004f), Vector3.zero, new Vector3(1.24f, 0.26f, 0.02f), gold, false);

            // Kanatlar: her yanda üç kademeli "tüy"
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 3; i++)
                {
                    float len = 0.62f - i * 0.16f;
                    float y = 0.07f - i * 0.065f;
                    var pos = new Vector3(side * (0.6f + len * 0.5f - 0.04f), y, 0.006f);
                    Part(title, PrimitiveType.Cube, (side < 0 ? "WingL_" : "WingR_") + i, pos, new Vector3(0f, 0f, side * (9f + i * 4f)),
                        new Vector3(len, 0.05f, 0.018f), gold, false);
                }
            }

            // Ortada küçük rondel (başlığın üstünde)
            Part(title, PrimitiveType.Cylinder, "Roundel_Blue", new Vector3(0f, 0.2f, -0.004f), new Vector3(90f, 0f, 0f), new Vector3(0.14f, 0.004f, 0.14f), blue, false);
            Part(title, PrimitiveType.Cylinder, "Roundel_White", new Vector3(0f, 0.2f, -0.009f), new Vector3(90f, 0f, 0f), new Vector3(0.095f, 0.004f, 0.095f), white, false);
            Part(title, PrimitiveType.Cylinder, "Roundel_Red", new Vector3(0f, 0.2f, -0.014f), new Vector3(90f, 0f, 0f), new Vector3(0.05f, 0.004f, 0.05f), red, false);

            Text t = WorldText(title, "TitleText", "AIRFIX DOGFIGHTER", new Vector3(0f, 0f, -0.016f), new Vector2(1150f, 200f), 104,
                new Color(0.98f, 0.93f, 0.78f));
            var shadow = t.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0.15f, 0.03f, 0.02f, 0.9f);
            shadow.effectDistance = new Vector2(4f, -4f);
        }

        /// <summary>Dünya uzayında tek bir Text (canvas ölçeği 1 px = 1 mm). Raycast'i kapalı; tıklamayı engellemez.</summary>
        private static Text WorldText(Transform parent, string name, string value, Vector3 localPos, Vector2 size, int fontSize, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = size;
            rt.localPosition = localPos;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one * 0.001f;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            go.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;

            var textGo = new GameObject("Text", typeof(RectTransform));
            textGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)textGo.transform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero;
            tr.offsetMax = Vector2.zero;
            var text = textGo.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.text = value;
            text.fontSize = fontSize;
            text.fontStyle = FontStyle.Bold;
            text.color = color;
            text.alignment = TextAnchor.MiddleCenter;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 10;
            text.resizeTextMaxSize = fontSize;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>Sarı not etiketi: masadan yükselen çubuğa iğnelenmiş, kameraya dönük kâğıt + yazı. Hover'da büyüyen kök döner.</summary>
        private static Transform StickyNote(Transform station, string label, Vector3 worldPos, float roll, Material paper, Material pin, Material stick)
        {
            Transform note = new GameObject("StickyNote").transform;
            note.SetParent(station, false);
            note.position = worldPos;
            note.rotation = Quaternion.LookRotation(worldPos - CamOverviewPos) * Quaternion.Euler(0f, 0f, roll);
            Part(note, PrimitiveType.Cube, "Paper", Vector3.zero, Vector3.zero, new Vector3(0.2f, 0.2f, 0.004f), paper, false);
            Part(note, PrimitiveType.Cube, "PaperCurl", new Vector3(0f, -0.085f, -0.003f), new Vector3(-12f, 0f, 0f), new Vector3(0.2f, 0.03f, 0.003f), paper, false);
            Part(note, PrimitiveType.Sphere, "Pin", new Vector3(0f, 0.08f, -0.006f), Vector3.zero, Vector3.one * 0.016f, pin);
            WorldText(note, "Label", label, new Vector3(0f, -0.006f, -0.004f), new Vector2(180f, 150f), 34, new Color(0.16f, 0.1f, 0.05f));
            var noteCollider = note.gameObject.AddComponent<BoxCollider>();   // nota dokunmak da istasyonu açar (olay ebeveyne çıkar)
            noteCollider.size = new Vector3(0.2f, 0.2f, 0.02f);

            Vector3 bottom = worldPos - note.up * 0.1f;
            float h = Mathf.Max(0.02f, bottom.y - DeskTop);
            Part(station, PrimitiveType.Cylinder, "NoteStick", station.InverseTransformPoint(new Vector3(bottom.x, DeskTop + h * 0.5f, bottom.z + 0.004f)),
                Vector3.zero, new Vector3(0.008f, h * 0.5f, 0.008f), stick);
            return note;
        }

        private static MainMenuStation AddStation(Transform station, MainMenuStationKind kind, MainMenuController controller, Transform note,
            Vector3 colliderCenter, Vector3 colliderSize)
        {
            var box = station.gameObject.AddComponent<BoxCollider>();
            box.center = colliderCenter;
            box.size = colliderSize;
            var s = station.gameObject.AddComponent<MainMenuStation>();
            var so = new SerializedObject(s);
            so.FindProperty("_kind").intValue = (int)kind;
            SetObject(so, "_controller", controller);
            SetObject(so, "_stickyNote", note);
            so.ApplyModifiedPropertiesWithoutUndo();
            return s;
        }

        // ---------------------------------------------------------------- İstasyon 1: yeşil hangar + mini pist (OYNA)

        private static Transform BuildPlayStation(Transform root, MainMenuController controller, Material paper, Material pin, Material stick)
        {
            Material grass = MenuMat("Menu_Grass", new Color(0.33f, 0.5f, 0.25f), 0.15f);
            Material hangar = MenuMat("Menu_HangarGreen", new Color(0.24f, 0.36f, 0.2f), 0.35f);
            Material dark = MenuMat("Menu_HangarDark", new Color(0.06f, 0.06f, 0.05f), 0.1f);
            Material asphalt = MenuMat("Menu_Runway", new Color(0.17f, 0.17f, 0.17f), 0.2f);
            Material white = MenuMat("Menu_RunwayMark", new Color(0.95f, 0.95f, 0.9f), 0.2f);
            Material cream = MenuMat("Menu_Tower", new Color(0.88f, 0.84f, 0.72f), 0.25f);

            Transform s = Empty(root, "Station_Play_Hangar", new Vector3(-0.8f, DeskTop, 0.14f));
            Part(s, PrimitiveType.Cube, "GrassBase", new Vector3(0f, 0.01f, 0f), Vector3.zero, new Vector3(0.74f, 0.02f, 0.52f), grass);
            // Yarım silindir hangar (alt yarısı masaya gömülü), önü açık
            Part(s, PrimitiveType.Cylinder, "Hangar", new Vector3(0.06f, 0.02f, 0.08f), new Vector3(90f, 0f, 0f), new Vector3(0.34f, 0.2f, 0.34f), hangar);
            Part(s, PrimitiveType.Cylinder, "HangarDoor", new Vector3(0.06f, 0.02f, -0.121f), new Vector3(90f, 0f, 0f), new Vector3(0.28f, 0.002f, 0.28f), dark, false);
            for (int i = 0; i < 3; i++)
            {
                Part(s, PrimitiveType.Cylinder, "Rib_" + i, new Vector3(0.06f, 0.02f, -0.06f + i * 0.13f), new Vector3(90f, 0f, 0f), new Vector3(0.35f, 0.006f, 0.35f), stick);
            }
            // Mini pist + şerit
            Part(s, PrimitiveType.Cube, "Runway", new Vector3(0f, 0.022f, -0.19f), Vector3.zero, new Vector3(0.68f, 0.004f, 0.1f), asphalt);
            for (int i = 0; i < 5; i++)
            {
                Part(s, PrimitiveType.Cube, "RunwayDash_" + i, new Vector3(-0.26f + i * 0.13f, 0.025f, -0.19f), Vector3.zero, new Vector3(0.06f, 0.002f, 0.008f), white, false);
            }
            // Kule
            Part(s, PrimitiveType.Cube, "Tower", new Vector3(-0.27f, 0.08f, 0.14f), Vector3.zero, new Vector3(0.07f, 0.12f, 0.07f), cream);
            Part(s, PrimitiveType.Cube, "TowerCab", new Vector3(-0.27f, 0.155f, 0.14f), Vector3.zero, new Vector3(0.09f, 0.03f, 0.09f),
                MenuMat("Menu_TowerGlass", new Color(0.55f, 0.7f, 0.8f), 0.85f));

            // Pistte sarı eğitim uçağı
            Transform trainer = Empty(s, "TrainerPlane", new Vector3(0.14f, 0.058f, -0.19f), new Vector3(0f, -90f, 0f));
            trainer.localScale = Vector3.one * 0.05f;
            AircraftModelBuilder.Build(trainer, MenuPalette("Menu_Trainer", new Color(0.92f, 0.72f, 0.12f), new Color(0.85f, 0.65f, 0.1f),
                new Color(0.7f, 0.52f, 0.08f), new Color(0.12f, 0.12f, 0.12f)));

            Transform note = StickyNote(s, "OYNA /\nGÖREVLER", new Vector3(-1.08f, 1.13f, -0.02f), -5f, paper, pin, stick);
            AddStation(s, MainMenuStationKind.Play, controller, note, new Vector3(0f, 0.12f, 0f), new Vector3(0.76f, 0.3f, 0.54f));
            return s;
        }

        // ---------------------------------------------------------------- İstasyon 2: boya kutuları + fırçalar + maket uçak (UÇAK & BOYA)

        private static Transform BuildPaintStation(Transform root, MainMenuController controller, Material paper, Material pin, Material stick,
            Material metal, out PlanePaint modelPlane, out Transform paintPose)
        {
            Material mat = MenuMat("Menu_CuttingMat", new Color(0.16f, 0.22f, 0.28f), 0.15f);
            Material tin = MenuMat("Menu_PaintTin", new Color(0.78f, 0.77f, 0.72f), 0.6f);
            Material handle = MenuMat("Menu_BrushHandle", new Color(0.62f, 0.12f, 0.08f), 0.5f);
            Material bristle = MenuMat("Menu_Bristle", new Color(0.12f, 0.08f, 0.05f), 0.1f);
            Material jar = MenuMat("Menu_Jar", new Color(0.6f, 0.72f, 0.75f), 0.85f);

            Transform s = Empty(root, "Station_Paint", new Vector3(0.1f, DeskTop, 0.1f));
            Part(s, PrimitiveType.Cube, "CuttingMat", new Vector3(0f, 0.003f, -0.04f), Vector3.zero, new Vector3(0.66f, 0.006f, 0.54f), mat);

            // Boya kutuları: kapak renkleri = 3 desen + mavi + beyaz
            PlanePaintScheme[] schemes = GameSettings.PaintSchemes;
            Color[] lids =
            {
                schemes[0].Body, schemes[1].Body, schemes[2].Body, new Color(0.15f, 0.25f, 0.5f), new Color(0.92f, 0.92f, 0.9f)
            };
            Vector3[] pots =
            {
                new Vector3(-0.22f, 0f, 0.14f), new Vector3(-0.13f, 0f, 0.18f), new Vector3(-0.04f, 0f, 0.15f),
                new Vector3(-0.18f, 0f, 0.05f), new Vector3(-0.08f, 0f, 0.06f)
            };
            for (int i = 0; i < pots.Length; i++)
            {
                Material lid = MenuMat("Menu_Paint_" + i, lids[i], 0.55f);
                Part(s, PrimitiveType.Cylinder, "PaintTin_" + i, pots[i] + new Vector3(0f, 0.036f, 0f), Vector3.zero, new Vector3(0.065f, 0.03f, 0.065f), tin);
                // İlk kutu açık: kapak yanda, boya yüzeyi görünür
                if (i == 0)
                {
                    Part(s, PrimitiveType.Cylinder, "PaintSurface_" + i, pots[i] + new Vector3(0f, 0.066f, 0f), Vector3.zero, new Vector3(0.058f, 0.001f, 0.058f), lid, false);
                    Part(s, PrimitiveType.Cylinder, "Lid_" + i, pots[i] + new Vector3(-0.07f, 0.009f, -0.04f), new Vector3(0f, 0f, 8f), new Vector3(0.068f, 0.003f, 0.068f), lid);
                }
                else
                {
                    Part(s, PrimitiveType.Cylinder, "Lid_" + i, pots[i] + new Vector3(0f, 0.068f, 0f), Vector3.zero, new Vector3(0.068f, 0.003f, 0.068f), lid);
                }
            }

            // Fırça kavanozu + fırçalar
            Vector3 jarPos = new Vector3(0.06f, 0f, 0.17f);
            Part(s, PrimitiveType.Cylinder, "BrushJar", jarPos + new Vector3(0f, 0.05f, 0f), Vector3.zero, new Vector3(0.075f, 0.05f, 0.075f), jar);
            for (int i = 0; i < 3; i++)
            {
                float a = (i - 1) * 12f;
                Vector3 p = jarPos + new Vector3((i - 1) * 0.015f, 0.13f, (i % 2) * 0.01f);
                Transform brush = Empty(s, "Brush_" + i, p, new Vector3(i % 2 == 0 ? 6f : -6f, 0f, a));
                Part(brush, PrimitiveType.Cylinder, "Handle", Vector3.zero, Vector3.zero, new Vector3(0.008f, 0.07f, 0.008f), handle);
                Part(brush, PrimitiveType.Cylinder, "Ferrule", new Vector3(0f, -0.075f, 0f), Vector3.zero, new Vector3(0.009f, 0.012f, 0.009f), metal);
            }
            Transform lying = Empty(s, "Brush_Lying", new Vector3(-0.02f, 0.012f, -0.06f), new Vector3(0f, 25f, 90f));
            Part(lying, PrimitiveType.Cylinder, "Handle", Vector3.zero, Vector3.zero, new Vector3(0.008f, 0.07f, 0.008f), handle);
            Part(lying, PrimitiveType.Cylinder, "Ferrule", new Vector3(0f, -0.077f, 0f), Vector3.zero, new Vector3(0.009f, 0.012f, 0.009f), metal);
            Part(lying, PrimitiveType.Sphere, "Bristle", new Vector3(0f, -0.097f, 0f), Vector3.zero, new Vector3(0.011f, 0.022f, 0.011f), bristle);

            // Standda maket uçak (boya seçiminde döner)
            Vector3 standPos = new Vector3(0.18f, 0f, -0.2f);
            Part(s, PrimitiveType.Cylinder, "StandBase", standPos + new Vector3(0f, 0.008f, 0f), Vector3.zero, new Vector3(0.09f, 0.004f, 0.09f), stick);
            Part(s, PrimitiveType.Cylinder, "StandPole", standPos + new Vector3(0f, 0.06f, 0f), Vector3.zero, new Vector3(0.008f, 0.05f, 0.008f), metal);
            Transform plane = Empty(s, "ModelPlane", standPos + new Vector3(0f, 0.13f, 0f), new Vector3(0f, 215f, 0f));
            plane.localScale = Vector3.one * 0.1f;
            AircraftModelBuilder.Build(plane, MenuPalette("Menu_Plane", schemes[0].Body, schemes[0].Wing, schemes[0].Control, schemes[0].Accent));
            modelPlane = plane.gameObject.AddComponent<PlanePaint>();
            var pso = new SerializedObject(modelPlane);
            pso.FindProperty("_materialPrefix").stringValue = "Menu_Plane";
            pso.FindProperty("_applySavedOnStart").boolValue = false;   // MainMenuController uygular
            pso.ApplyModifiedPropertiesWithoutUndo();

            // Yakın çekim kamera duruşu: uçak ekranın solunda, sağda boya paneli
            Vector3 planeWorld = plane.position;
            Vector3 camPos = planeWorld + new Vector3(0.2f, 0.15f, -0.42f);
            paintPose = Empty(GameObject.Find("CameraPoses").transform, "CameraPose_Paint", camPos);
            paintPose.rotation = Quaternion.LookRotation(planeWorld + new Vector3(0.13f, 0f, 0f) - camPos);

            Transform note = StickyNote(s, "UÇAK &\nBOYA", new Vector3(-0.06f, 1.14f, 0.02f), 4f, paper, pin, stick);
            AddStation(s, MainMenuStationKind.Paint, controller, note, new Vector3(0f, 0.11f, -0.03f), new Vector3(0.68f, 0.26f, 0.58f));
            return s;
        }

        // ---------------------------------------------------------------- İstasyon 3: kitap yığını (AYARLAR)

        private static Transform BuildBookStation(Transform root, MainMenuController controller, Material paper, Material pin, Material stick)
        {
            Material pages = MenuMat("Menu_BookPages", new Color(0.93f, 0.89f, 0.78f), 0.1f);
            Color[] covers =
            {
                new Color(0.5f, 0.1f, 0.08f), new Color(0.12f, 0.3f, 0.18f), new Color(0.12f, 0.15f, 0.35f), new Color(0.45f, 0.3f, 0.15f)
            };
            Vector3[] sizes =
            {
                new Vector3(0.32f, 0.055f, 0.23f), new Vector3(0.3f, 0.05f, 0.22f), new Vector3(0.28f, 0.045f, 0.2f), new Vector3(0.25f, 0.04f, 0.18f)
            };
            float[] yaws = { -6f, 8f, -3f, 13f };

            Transform s = Empty(root, "Station_Settings_Books", new Vector3(0.8f, DeskTop, 0.12f));
            float y = 0f;
            for (int i = 0; i < covers.Length; i++)
            {
                Vector3 size = sizes[i];
                Transform book = Empty(s, "Book_" + i, new Vector3(0f, y + size.y * 0.5f, 0f), new Vector3(0f, yaws[i], 0f));
                Part(book, PrimitiveType.Cube, "Cover", new Vector3(-0.006f, 0f, 0f), Vector3.zero, new Vector3(size.x - 0.012f, size.y, size.z), MenuMat("Menu_BookCover_" + i, covers[i], 0.3f));
                Part(book, PrimitiveType.Cube, "Pages", new Vector3(0.002f, 0f, 0f), Vector3.zero, new Vector3(size.x - 0.006f, size.y - 0.008f, size.z - 0.01f), pages);
                y += size.y;
            }
            // Üstte büyüteç
            Transform glass = Empty(s, "MagnifyingGlass", new Vector3(0.02f, y + 0.008f, -0.02f), new Vector3(0f, 35f, 0f));
            Part(glass, PrimitiveType.Cylinder, "Rim", Vector3.zero, Vector3.zero, new Vector3(0.1f, 0.006f, 0.1f), MenuMat("Menu_Brass", new Color(0.78f, 0.6f, 0.25f), 0.7f));
            Part(glass, PrimitiveType.Cylinder, "Lens", new Vector3(0f, 0.002f, 0f), Vector3.zero, new Vector3(0.085f, 0.006f, 0.085f), MenuMat("Menu_Lens", new Color(0.7f, 0.82f, 0.88f), 0.95f));
            Part(glass, PrimitiveType.Cylinder, "Handle", new Vector3(0.11f, 0f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.016f, 0.06f, 0.016f), stick);

            Transform note = StickyNote(s, "AYARLAR", new Vector3(1.06f, 1.12f, 0f), 6f, paper, pin, stick);
            AddStation(s, MainMenuStationKind.Settings, controller, note, new Vector3(0f, 0.12f, 0f), new Vector3(0.4f, 0.26f, 0.32f));
            return s;
        }

        /// <summary>Masa süsleri (tıklanmaz): döküm çerçevesi (sprue), yapıştırıcı tüpü, kurşun kalem.</summary>
        private static void BuildDeskClutter(Transform root, Material metal)
        {
            Material grey = MenuMat("Menu_SprueGrey", new Color(0.55f, 0.57f, 0.55f), 0.35f);
            Transform sprue = Empty(root, "SprueFrame", new Vector3(-0.5f, DeskTop + 0.004f, -0.38f), new Vector3(0f, 12f, 0f));
            const float w = 0.34f, d = 0.2f, t = 0.008f;
            Part(sprue, PrimitiveType.Cube, "Top", new Vector3(0f, 0f, d * 0.5f), Vector3.zero, new Vector3(w, t, t), grey);
            Part(sprue, PrimitiveType.Cube, "Bottom", new Vector3(0f, 0f, -d * 0.5f), Vector3.zero, new Vector3(w, t, t), grey);
            Part(sprue, PrimitiveType.Cube, "Left", new Vector3(-w * 0.5f, 0f, 0f), Vector3.zero, new Vector3(t, t, d), grey);
            Part(sprue, PrimitiveType.Cube, "Right", new Vector3(w * 0.5f, 0f, 0f), Vector3.zero, new Vector3(t, t, d), grey);
            Part(sprue, PrimitiveType.Cube, "Bar", Vector3.zero, Vector3.zero, new Vector3(w, t * 0.7f, t * 0.7f), grey);
            for (int i = 0; i < 6; i++)
            {
                float x = -0.12f + (i % 3) * 0.12f, z = i < 3 ? 0.05f : -0.05f;
                Part(sprue, PrimitiveType.Cube, "Part_" + i, new Vector3(x, 0f, z), new Vector3(0f, i * 17f, 0f), new Vector3(0.06f, t, 0.025f), grey);
            }

            Transform glue = Empty(root, "GlueTube", new Vector3(0.48f, DeskTop + 0.015f, -0.36f), new Vector3(0f, -20f, 90f));
            Part(glue, PrimitiveType.Cylinder, "Tube", Vector3.zero, Vector3.zero, new Vector3(0.03f, 0.06f, 0.03f), MenuMat("Menu_GlueTube", new Color(0.92f, 0.92f, 0.95f), 0.5f));
            Part(glue, PrimitiveType.Cylinder, "Cap", new Vector3(0f, 0.07f, 0f), Vector3.zero, new Vector3(0.015f, 0.012f, 0.015f), MenuMat("Menu_GlueCap", new Color(0.8f, 0.15f, 0.1f), 0.5f));

            Transform pencil = Empty(root, "Pencil", new Vector3(0.05f, DeskTop + 0.005f, -0.42f), new Vector3(0f, 70f, 90f));
            Part(pencil, PrimitiveType.Cylinder, "Body", Vector3.zero, Vector3.zero, new Vector3(0.009f, 0.08f, 0.009f), MenuMat("Menu_Pencil", new Color(0.95f, 0.75f, 0.15f), 0.4f));
            Part(pencil, PrimitiveType.Cylinder, "Ferrule", new Vector3(0f, 0.085f, 0f), Vector3.zero, new Vector3(0.0095f, 0.006f, 0.0095f), metal);
        }

        private static AircraftPalette MenuPalette(string prefix, Color body, Color wing, Color control, Color accent)
        {
            return new AircraftPalette
            {
                Body = MenuMat(prefix + "Body", body, 0.4f),
                Wing = MenuMat(prefix + "Wing", wing, 0.4f),
                ControlSurface = MenuMat(prefix + "Control", control, 0.35f),
                Accent = MenuMat(prefix + "Accent", accent, 0.45f),
                Glass = MenuMat("Menu_PlaneGlass", new Color(0.55f, 0.7f, 0.8f), 0.9f),
                Dark = MenuMat("Menu_PlaneDark", new Color(0.1f, 0.1f, 0.1f), 0.3f),
                Propeller = MenuMat("Menu_PlanePropeller", new Color(0.08f, 0.08f, 0.08f), 0.3f),
                CrossInsignia = false,
                InsigniaOuter = MenuMat("Menu_RoundelBlue", new Color(0.12f, 0.2f, 0.45f), 0.3f),
                InsigniaMid = MenuMat("Menu_RoundelWhite", new Color(0.95f, 0.95f, 0.92f), 0.3f),
                InsigniaInner = MenuMat("Menu_RoundelRed", new Color(0.75f, 0.1f, 0.1f), 0.3f)
            };
        }

        // ================================================================ 2. Savaş sahnesi

        [MenuItem("Airfix/2. Savaş Sahnesini Güncelle", false, 2)]
        public static void UpdateBattleScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != TargetScenePath)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TargetScenePath) == null)
                {
                    Debug.LogWarning("[Airfix] Savaş sahnesi bulunamadı: " + TargetScenePath);
                    return;
                }
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Savaş Sahnesini Güncelle");
            int undoGroup = Undo.GetCurrentGroup();

            string doors = FixBattleDoors(scene);
            string pause = EnsurePauseMenu(scene);
            string paint = EnsurePlayerPaint(scene);

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);
            string build = RegisterBuildScenes();
            Debug.Log("[Airfix] Savaş sahnesi güncellendi:" + doors + "\n  Duraklat: " + pause + "\n  Uçak boyası: " + paint + "\n  " + build +
                      "\n" + (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        private static GameObject FindSceneRoot(Scene scene, string name)
        {
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == name) return go;
            }
            return null;
        }

        private static string EnsurePauseMenu(Scene scene)
        {
            GameObject go = FindSceneRoot(scene, PauseMenuRootName);
            bool created = go == null;
            if (created)
            {
                go = new GameObject(PauseMenuRootName);
                Undo.RegisterCreatedObjectUndo(go, "Create Pause Menu");
                SceneManager.MoveGameObjectToScene(go, scene);
            }
            if (go.GetComponent<PauseMenu>() == null) Undo.AddComponent<PauseMenu>(go);
            return created ? "sağ üstte || butonu eklendi" : "zaten var";
        }

        private static string EnsurePlayerPaint(Scene scene)
        {
            GameObject player = FindSceneRoot(scene, PlayerName);
            if (player == null) return PlayerName + " bulunamadı — atlandı";
            var paint = player.GetComponent<PlanePaint>();
            if (paint == null) paint = Undo.AddComponent<PlanePaint>(player);
            var so = new SerializedObject(paint);
            so.FindProperty("_materialPrefix").stringValue = "Plane_Player";
            so.FindProperty("_applySavedOnStart").boolValue = true;
            so.ApplyModifiedProperties();
            return "PlanePaint eklendi (ana menüde seçilen desen açılışta uygulanır)";
        }

        /// <summary>Build Settings: 0 = MainMenuWorkbench, 1 = VictorianAirfixBattle; diğer sahneler arkada korunur.</summary>
        private static string RegisterBuildScenes()
        {
            var list = new List<EditorBuildSettingsScene>();
            bool hasMenu = AssetDatabase.LoadAssetAtPath<SceneAsset>(MainMenuScenePath) != null;
            bool hasBattle = AssetDatabase.LoadAssetAtPath<SceneAsset>(TargetScenePath) != null;
            if (hasMenu) list.Add(new EditorBuildSettingsScene(MainMenuScenePath, true));
            if (hasBattle) list.Add(new EditorBuildSettingsScene(TargetScenePath, true));
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
            {
                if (s.path != MainMenuScenePath && s.path != TargetScenePath) list.Add(s);
            }
            EditorBuildSettings.scenes = list.ToArray();
            return "Build Settings: " + (hasMenu ? "0 = MainMenuWorkbench" : "ana menü sahnesi henüz yok") + ", " +
                   (hasBattle ? (hasMenu ? "1" : "0") + " = VictorianAirfixBattle" : "savaş sahnesi yok");
        }
    }
}
