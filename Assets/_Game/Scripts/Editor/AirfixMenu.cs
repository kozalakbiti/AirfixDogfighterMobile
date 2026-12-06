using System.Collections.Generic;
using AirfixDogfighter.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// Sade Airfix menüsü (3 komut):
    ///  1. Ana Menü Sahnesini Kur      → MainMenuWorkbench.unity'yi sıfırdan üretir (maketçi çalışma masası).
    ///  2. Savaş Sahnesini Güncelle    → perde collider'ları kapanır, çalışma odası kapı kulpu serbest kenara, banyo LOD/occlusion
    ///     görünürlüğü (lavabo), çalışma odasında minyatür pist + açık kapı (oyuncu pistten kalkar), yakıt kutuları, duraklat menüsü, uçak boyası.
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

            // Victorian malikane dokuları (ahşap parke / duvar kâğıdı / kumaş); yoksa prosedürel pürüzlü doku + normal haritası
            Material wood = TexturedMenuMat("Menu_DeskWood", "Floor", new Color(0.95f, 0.82f, 0.68f), new Vector2(1.6f, 0.8f), 0.4f, ProcKind.Wood);
            Material darkWood = TexturedMenuMat("Menu_DarkWood", "Floor", new Color(0.5f, 0.36f, 0.26f), new Vector2(0.5f, 0.5f), 0.3f, ProcKind.Wood);
            Material floor = TexturedMenuMat("Menu_Floor", "Floor", new Color(0.6f, 0.5f, 0.42f), new Vector2(5f, 4f), 0.25f, ProcKind.Wood);
            Material wallpaper = TexturedMenuMat("Menu_Wallpaper", "Wall_1", new Color(0.85f, 0.85f, 0.85f), new Vector2(4f, 2f), 0.1f, ProcKind.Plaster);
            Material cork = TexturedMenuMat("Menu_Cork", null, new Color(0.8f, 0.6f, 0.38f), Vector2.one, 0.05f, ProcKind.Cork);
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
            BuildMenuVolume();
            BuildEventSystem();

            // --- Denetleyici
            var controllerGo = new GameObject("MainMenu");
            var controller = controllerGo.AddComponent<MainMenuController>();

            // --- İstasyonlar
            Transform play = BuildPlayStation(root, controller, paper, pinRed, darkWood);
            Transform paint = BuildPaintStation(root, controller, paper, pinRed, darkWood, metal, out PlanePaint modelPlane,
                out PlaneModelSelector modelSelector, out string modelInfo, out Transform paintPose);
            Transform books = BuildBookStation(root, controller, paper, pinRed, darkWood);
            BuildDeskClutter(root, metal);
            BuildModelingDetails(root, metal);
            ApplyMenuStationExtras(root, controller);   // hangar = HİKAYE SEFERİ, panodaki harita = SERBEST UÇUŞ (Airfix/1b)

            var so = new SerializedObject(controller);
            SetObject(so, "_camera", cam);
            SetObject(so, "_overviewPose", overviewPose);
            SetObject(so, "_paintPose", paintPose);
            SetObject(so, "_modelPlane", modelPlane);
            SetObject(so, "_modelPlaneSpin", modelPlane.transform);
            SetObject(so, "_modelSelector", modelSelector);
            so.ApplyModifiedPropertiesWithoutUndo();

            // Işık / ortam
            // Daha karanlık, sıcak ortam: lamba ışığı belirgin, köşeler vignette ile kararır
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.3f, 0.32f, 0.36f);
            RenderSettings.ambientEquatorColor = new Color(0.26f, 0.21f, 0.17f);
            RenderSettings.ambientGroundColor = new Color(0.12f, 0.09f, 0.07f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;

            EnsureFolder(SceneFolder);
            bool saved = EditorSceneManager.SaveScene(scene, MainMenuScenePath);
            string build = RegisterBuildScenes();
            Debug.Log("[Airfix] Ana menü sahnesi " + (saved ? "kuruldu: " + MainMenuScenePath : "KAYDEDİLEMEDİ") +
                      "\n  İstasyonlar: " + play.name + ", " + paint.name + ", " + books.name + "\n  " + build +
                      "\n  Uçak modelleri: " + modelInfo);
        }

        private static Material MenuMat(string name, Color color, float smoothness = 0.25f)
        {
            return GetOrCreateMaterial(MenuMaterialFolder, name, color, LitShader, smoothness);
        }

        // ---------------------------------------------------------------- Dokulu materyaller (düz plastik görünümü yerine)

        private const string VictorianFolder = "Assets/Victorian Interiors";
        private enum ProcKind { Wood, Plaster, Cork }

        /// <summary>
        /// URP Lit menü materyali: Victorian Interiors paketindeki <paramref name="victorianSource"/> materyalinin albedo, normal,
        /// metalik/pürüzlülük ve AO dokularını kopyalar (tint + tiling ile). Kaynak yoksa prosedürel albedo + yükseklikten normal üretir.
        /// Her kurulumda yeniden uygulanır (eski düz renkli Menu_* materyalleri de güncellenir).
        /// </summary>
        private static Material TexturedMenuMat(string name, string victorianSource, Color tint, Vector2 tiling, float smoothness, ProcKind fallback)
        {
            Material m = MenuMat(name, tint, smoothness);
            Material src = string.IsNullOrEmpty(victorianSource) ? null : FindVictorianMaterial(victorianSource);
            Texture albedo = null, normal = null, mask = null, ao = null;
            if (src != null)
            {
                albedo = TexOf(src, "_BaseMap", "_MainTex");
                normal = TexOf(src, "_BumpMap");
                mask = TexOf(src, "_MetallicGlossMap");
                ao = TexOf(src, "_OcclusionMap");
            }
            if (albedo == null) ProceduralTextures(name, fallback, out albedo, out normal);

            m.SetColor("_BaseColor", tint);
            m.SetTexture("_BaseMap", albedo);
            m.SetTexture("_MainTex", albedo);
            m.SetTextureScale("_BaseMap", tiling);
            SetMap(m, "_BumpMap", normal, "_NORMALMAP");
            SetMap(m, "_MetallicGlossMap", mask, "_METALLICSPECGLOSSMAP");
            SetMap(m, "_OcclusionMap", ao, "_OCCLUSIONMAP");
            if (normal != null) m.SetFloat("_BumpScale", 1f);
            if (mask != null && src != null)
            {
                m.SetFloat("_Smoothness", src.HasProperty("_Smoothness") ? src.GetFloat("_Smoothness") : smoothness);
                if (src.HasProperty("_SmoothnessTextureChannel")) m.SetFloat("_SmoothnessTextureChannel", src.GetFloat("_SmoothnessTextureChannel"));
                m.SetFloat("_Metallic", 0f);
            }
            else
            {
                m.SetFloat("_Smoothness", smoothness);
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        private static void SetMap(Material m, string prop, Texture tex, string keyword)
        {
            m.SetTexture(prop, tex);
            if (tex != null) m.EnableKeyword(keyword);
            else m.DisableKeyword(keyword);
        }

        private static Texture TexOf(Material m, params string[] props)
        {
            for (int i = 0; i < props.Length; i++)
            {
                if (m.HasProperty(props[i]) && m.GetTexture(props[i]) != null) return m.GetTexture(props[i]);
            }
            return null;
        }

        private static Material FindVictorianMaterial(string name)
        {
            if (!AssetDatabase.IsValidFolder(VictorianFolder)) return null;
            foreach (string guid in AssetDatabase.FindAssets(name + " t:Material", new[] { VictorianFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(path) == name) return AssetDatabase.LoadAssetAtPath<Material>(path);
            }
            return null;
        }

        /// <summary>256² prosedürel gri tonlu albedo + aynı desenden "grayscale → normal" içe aktarılan yükseklik haritası (mobil için küçük).</summary>
        private static void ProceduralTextures(string name, ProcKind kind, out Texture albedo, out Texture normal)
        {
            const int size = 256;
            string albedoPath = MenuMaterialFolder + "/" + name + "_Albedo.png";
            string heightPath = MenuMaterialFolder + "/" + name + "_Height.png";
            EnsureFolder(MenuMaterialFolder);

            var rng = new System.Random(name.GetHashCode());
            var height = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size, h;
                    switch (kind)
                    {
                        case ProcKind.Wood:
                            float grain = Mathf.PerlinNoise(u * 3f, v * 40f) * 0.6f + Mathf.PerlinNoise(u * 12f, v * 120f) * 0.4f;
                            h = 0.5f + 0.5f * Mathf.Sin((v * 18f + grain * 4f) * Mathf.PI);
                            break;
                        case ProcKind.Cork:
                            h = Mathf.PerlinNoise(u * 24f, v * 24f) * 0.5f + Mathf.PerlinNoise(u * 70f, v * 70f) * 0.5f;
                            break;
                        default:
                            h = Mathf.PerlinNoise(u * 8f, v * 8f) * 0.5f + Mathf.PerlinNoise(u * 40f, v * 40f) * 0.5f;
                            break;
                    }
                    height[y * size + x] = h;
                }
            }
            if (kind == ProcKind.Cork)
            {
                // Mantar granülleri: koyu benekler (çukur)
                for (int i = 0; i < 2600; i++)
                {
                    int cx = rng.Next(size), cy = rng.Next(size), r = 1 + rng.Next(3);
                    for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (dx * dx + dy * dy > r * r) continue;
                        int idx = ((cy + dy + size) % size) * size + (cx + dx + size) % size;
                        height[idx] *= 0.35f;
                    }
                }
            }

            var a = new Texture2D(size, size, TextureFormat.RGB24, false);
            var hTex = new Texture2D(size, size, TextureFormat.RGB24, false);
            var px = new Color[size * size];
            for (int i = 0; i < px.Length; i++) { float l = Mathf.Lerp(0.55f, 1f, height[i]); px[i] = new Color(l, l, l); }
            a.SetPixels(px);
            for (int i = 0; i < px.Length; i++) px[i] = new Color(height[i], height[i], height[i]);
            hTex.SetPixels(px);
            System.IO.File.WriteAllBytes(albedoPath, a.EncodeToPNG());
            System.IO.File.WriteAllBytes(heightPath, hTex.EncodeToPNG());
            Object.DestroyImmediate(a);
            Object.DestroyImmediate(hTex);

            AssetDatabase.ImportAsset(albedoPath);
            AssetDatabase.ImportAsset(heightPath);
            if (AssetImporter.GetAtPath(heightPath) is TextureImporter ti)
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.convertToNormalmap = true;
                ti.heightmapScale = kind == ProcKind.Cork ? 0.12f : 0.06f;
                ti.SaveAndReimport();
            }
            albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
            normal = AssetDatabase.LoadAssetAtPath<Texture2D>(heightPath);
        }

        /// <summary>Mobil dostu global URP Volume: hafif Bloom, Vignette, ACES tonemapping (profil Materials/MainMenu altında).</summary>
        private static void BuildMenuVolume()
        {
            string path = MenuMaterialFolder + "/Menu_PostProcess.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null)
            {
                EnsureFolder(MenuMaterialFolder);
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }

            Bloom bloom = GetOrAddOverride<Bloom>(profile);
            bloom.threshold.Override(1.05f);
            bloom.intensity.Override(0.35f);
            bloom.scatter.Override(0.6f);
            bloom.highQualityFiltering.Override(false);   // mobil: düşük kaliteli filtre

            Vignette vignette = GetOrAddOverride<Vignette>(profile);
            vignette.color.Override(Color.black);
            vignette.intensity.Override(0.32f);
            vignette.smoothness.Override(0.45f);

            Tonemapping tone = GetOrAddOverride<Tonemapping>(profile);
            tone.mode.Override(TonemappingMode.ACES);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            var go = new GameObject("PostProcess Volume");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1f;
            volume.sharedProfile = profile;
        }

        private static T GetOrAddOverride<T>(VolumeProfile profile) where T : VolumeComponent
        {
            if (profile.TryGet(out T existing)) return existing;
            T c = profile.Add<T>(true);
            c.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(c, profile);   // alt nesne olarak profile asset'ine kaydedilir
            return c;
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
            cam.allowHDR = true;                       // bloom + ACES için
            UniversalAdditionalCameraData urp = cam.GetUniversalAdditionalCameraData();
            urp.renderPostProcessing = true;
            urp.antialiasing = AntialiasingMode.None;  // mobil: post AA kapalı
            return cam;
        }

        /// <summary>
        /// Işık kurgusu: sıcak masa lambası (anahtar ışık, yumuşak gölgeli spot) + pencereden soğuk, hafif dolgu ışığı
        /// (yönlü, yumuşak gölgeli ana ışık). Pencere duvarda soğuk ışık saçan bir cam olarak görünür.
        /// </summary>
        private static void BuildMenuLights(Transform root, Material metal, Material darkWood)
        {
            // --- Pencere (sol arka duvar): çerçeve + soğuk ışıklı cam + kayıtlar
            var windowPos = new Vector3(-2.05f, 1.7f, 0.74f);
            Material glass = GetOrCreateEmissiveMaterial(MenuMaterialFolder, "Menu_WindowGlass", new Color(0.62f, 0.76f, 0.95f), 1.6f);
            Transform window = Empty(root, "Window", windowPos);
            Part(window, PrimitiveType.Cube, "Glass", Vector3.zero, Vector3.zero, new Vector3(0.8f, 1.0f, 0.01f), glass, false);
            Part(window, PrimitiveType.Cube, "Frame_Top", new Vector3(0f, 0.52f, -0.01f), Vector3.zero, new Vector3(0.9f, 0.06f, 0.05f), darkWood);
            Part(window, PrimitiveType.Cube, "Frame_Bottom", new Vector3(0f, -0.52f, -0.02f), Vector3.zero, new Vector3(0.96f, 0.06f, 0.08f), darkWood);
            Part(window, PrimitiveType.Cube, "Frame_Left", new Vector3(-0.43f, 0f, -0.01f), Vector3.zero, new Vector3(0.05f, 1.0f, 0.05f), darkWood);
            Part(window, PrimitiveType.Cube, "Frame_Right", new Vector3(0.43f, 0f, -0.01f), Vector3.zero, new Vector3(0.05f, 1.0f, 0.05f), darkWood);
            Part(window, PrimitiveType.Cube, "Mullion_V", new Vector3(0f, 0f, -0.01f), Vector3.zero, new Vector3(0.025f, 1.0f, 0.03f), darkWood, false);
            Part(window, PrimitiveType.Cube, "Mullion_H", new Vector3(0f, 0.1f, -0.01f), Vector3.zero, new Vector3(0.8f, 0.025f, 0.03f), darkWood, false);

            // --- Pencereden soğuk dolgu (ana yönlü ışık, yumuşak gölge)
            var fillGo = new GameObject("Window Fill Light");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(0.68f, 0.8f, 1f);
            fill.intensity = 0.45f;
            fill.shadows = LightShadows.Soft;
            fill.shadowStrength = 0.45f;
            fillGo.transform.rotation = Quaternion.LookRotation(new Vector3(2f, -1.1f, -0.9f));

            // --- Masa lambası
            Transform lamp = Empty(root, "DeskLamp", new Vector3(1.08f, DeskTop, 0.45f));
            Part(lamp, PrimitiveType.Cylinder, "Base", new Vector3(0f, 0.01f, 0f), Vector3.zero, new Vector3(0.16f, 0.01f, 0.16f), darkWood);
            Part(lamp, PrimitiveType.Cylinder, "Arm1", new Vector3(0f, 0.2f, -0.04f), new Vector3(-12f, 0f, 0f), new Vector3(0.018f, 0.2f, 0.018f), metal);
            Part(lamp, PrimitiveType.Cylinder, "Arm2", new Vector3(-0.08f, 0.44f, -0.14f), new Vector3(-50f, 40f, 0f), new Vector3(0.016f, 0.13f, 0.016f), metal);
            Part(lamp, PrimitiveType.Sphere, "Shade", new Vector3(-0.17f, 0.5f, -0.24f), new Vector3(30f, 0f, 0f), new Vector3(0.14f, 0.1f, 0.14f), darkWood);
            Material bulb = GetOrCreateEmissiveMaterial(MenuMaterialFolder, "Menu_LampBulb", new Color(1f, 0.85f, 0.6f), 3f);
            Part(lamp, PrimitiveType.Sphere, "Bulb", new Vector3(-0.17f, 0.465f, -0.24f), Vector3.zero, Vector3.one * 0.05f, bulb, false);

            // --- Sıcak anahtar ışık: çalışma alanına vuran yumuşak gölgeli spot
            var spotGo = new GameObject("Lamp Light");
            spotGo.transform.SetParent(lamp, false);
            spotGo.transform.localPosition = new Vector3(-0.17f, 0.44f, -0.24f);
            spotGo.transform.rotation = Quaternion.LookRotation(new Vector3(-0.15f, DeskTop, 0f) - spotGo.transform.position);
            var spot = spotGo.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = new Color(1f, 0.78f, 0.5f);
            spot.intensity = 3.2f;
            spot.range = 3.5f;
            spot.spotAngle = 100f;
            spot.innerSpotAngle = 45f;
            spot.shadows = LightShadows.Soft;
            spot.shadowStrength = 0.85f;
            spot.shadowNearPlane = 0.05f;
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

            // Gölge: aynı yazının koyu kopyası, biraz sağ-altta ve arkada (paylaşılan SDF materyaline dokunmadan)
            // Tek satır: otomatik boyut uzun adı (TR "TOY WINGS: ODA SAVAŞI" / EN "... ROOM DOGFIGHTER") plakaya sığdırır
            WorldText(title, "TitleTextShadow", "TOY WINGS: ODA SAVAŞI", new Vector3(0.004f, -0.004f, -0.0155f), new Vector2(1150f, 200f), 104,
                new Color(0.15f, 0.03f, 0.02f, 0.9f)).textWrappingMode = TextWrappingModes.NoWrap;
            WorldText(title, "TitleText", "TOY WINGS: ODA SAVAŞI", new Vector3(0f, 0f, -0.016f), new Vector2(1150f, 200f), 104,
                new Color(0.98f, 0.93f, 0.78f)).textWrappingMode = TextWrappingModes.NoWrap;
        }

        /// <summary>Koyu füme/lacivert yarı saydam cam (RGBA 18, 22, 30, 215), URP Lit Transparent, hafif parlak.</summary>
        private static Material GlassCardMaterial()
        {
            Material m = MenuMat("Menu_CardGlass", new Color(18f / 255f, 22f / 255f, 30f / 255f, 215f / 255f), 0.75f);
            m.SetColor("_BaseColor", new Color(18f / 255f, 22f / 255f, 30f / 255f, 215f / 255f));
            m.SetFloat("_Smoothness", 0.75f);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent - 10;   // yazıdan (TMP, 3000) önce çizilsin
            EditorUtility.SetDirty(m);
            return m;
        }

        // 3D yazı ölçeği: 0.005 → 1 fontSize birimi = 0.5 mm; mm cinsinden verilen boyutlar 2× fontSize / 0.2× rect olur
        private const float WorldTextScale = 0.005f;

        /// <summary>
        /// Dünya uzayında keskin TextMeshPro (SDF) yazı — Canvas yok. <paramref name="size"/> ve <paramref name="fontSize"/>
        /// milimetre cinsindendir; küçük ölçek (0.005) + büyük fontSize/RectTransform ile çizilir (3D TMP'de fontSize 10 ≈ 1 birim).
        /// SDF olduğu için uzaktan da yakından da (UÇAK &amp; BOYA yakın çekimi) pikselsiz/bulanıksız kalır.
        /// </summary>
        private static TextMeshPro WorldText(Transform parent, string name, string value, Vector3 localPos, Vector2 size, int fontSize, Color color)
        {
            float k = 0.001f / WorldTextScale;   // mm → yerel birim (fontSize) çarpanı = 0.2 → ×10 = 2
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.localPosition = localPos;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one * WorldTextScale;
            rt.sizeDelta = size * k;

            var text = go.AddComponent<TextMeshPro>();
            TMP_FontAsset font = UiFactory.DefaultFont;
            if (font != null) text.font = font;
            text.text = value;
            float pts = fontSize * k * 10f;      // 34 mm → 68
            text.fontSize = pts;
            text.enableAutoSizing = true;
            text.fontSizeMin = pts * 0.4f;
            text.fontSizeMax = pts;
            text.extraPadding = true;            // SDF kenarlarında kırpılma olmasın
            text.fontStyle = FontStyles.Bold;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.Normal;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return text;
        }

        /// <summary>Yönlendirme kartı (koyu cam taktik kart): masadan yükselen çubukta, kameraya dönük kart + yazı. Hover'da büyüyen kök döner.</summary>
        private static Transform StickyNote(Transform station, string label, Vector3 worldPos, float roll, Material paper, Material pin, Material stick)
        {
            Transform note = new GameObject("StickyNote").transform;
            note.SetParent(station, false);
            note.position = worldPos;
            note.rotation = Quaternion.LookRotation(worldPos - CamOverviewPos) * Quaternion.Euler(0f, 0f, roll);
            // Modern koyu cam taktik kart (eski sarı post-it yerine): yarı saydam füme/lacivert levha, ince amber çerçeve,
            // üstte amber şerit + köşe işaretleri, krem SDF yazı. Arkada hafif koyu "temas gölgesi" derinlik verir.
            Material glass = GlassCardMaterial();
            Material gold = GetOrCreateEmissiveMaterial(MenuMaterialFolder, "Menu_CardGold", new Color(0.93f, 0.7f, 0.3f), 0.6f);
            Material shadowMat = MenuMat("Menu_CardShadow", new Color(0.02f, 0.02f, 0.03f), 0f);
            const float w = 0.2f, h = 0.2f, edge = 0.0035f;
            Part(note, PrimitiveType.Cube, "ContactShadow", new Vector3(0.006f, -0.008f, 0.004f), Vector3.zero, new Vector3(w, h, 0.001f), shadowMat, false);
            Part(note, PrimitiveType.Cube, "Card", Vector3.zero, Vector3.zero, new Vector3(w, h, 0.004f), glass, false);
            Part(note, PrimitiveType.Cube, "Frame_Top", new Vector3(0f, h * 0.5f - edge * 0.5f, -0.0025f), Vector3.zero, new Vector3(w, edge, 0.001f), gold, false);
            Part(note, PrimitiveType.Cube, "Frame_Bottom", new Vector3(0f, -h * 0.5f + edge * 0.5f, -0.0025f), Vector3.zero, new Vector3(w, edge, 0.001f), gold, false);
            Part(note, PrimitiveType.Cube, "Frame_Left", new Vector3(-w * 0.5f + edge * 0.5f, 0f, -0.0025f), Vector3.zero, new Vector3(edge, h, 0.001f), gold, false);
            Part(note, PrimitiveType.Cube, "Frame_Right", new Vector3(w * 0.5f - edge * 0.5f, 0f, -0.0025f), Vector3.zero, new Vector3(edge, h, 0.001f), gold, false);
            Part(note, PrimitiveType.Cube, "HeaderBar", new Vector3(0f, h * 0.5f - 0.022f, -0.0025f), Vector3.zero, new Vector3(w * 0.72f, 0.006f, 0.001f), gold, false);
            for (int c = 0; c < 4; c++)   // köşe işaretleri (taktik ekran hissi)
            {
                float sx = c % 2 == 0 ? -1f : 1f, sy = c < 2 ? 1f : -1f;
                Part(note, PrimitiveType.Cube, "Corner_" + c, new Vector3(sx * (w * 0.5f - 0.014f), sy * (h * 0.5f - 0.014f), -0.0028f), Vector3.zero,
                    new Vector3(0.012f, 0.012f, 0.0006f), gold, false);
            }
            Part(note, PrimitiveType.Cylinder, "Clip", new Vector3(0f, h * 0.5f + 0.004f, -0.002f), new Vector3(90f, 0f, 0f), new Vector3(0.02f, 0.003f, 0.02f), gold, false);
            WorldText(note, "Label", label, new Vector3(0f, -0.01f, -0.0035f), new Vector2(170f, 130f), 32, new Color(0.97f, 0.94f, 0.86f));
            var noteCollider = note.gameObject.AddComponent<BoxCollider>();   // nota dokunmak da istasyonu açar (olay ebeveyne çıkar)
            noteCollider.size = new Vector3(0.2f, 0.2f, 0.02f);

            Vector3 bottom = worldPos - note.up * 0.1f;
            float stickHeight = Mathf.Max(0.02f, bottom.y - DeskTop);   // kart yüksekliği sabiti 'h' ile çakışmasın
            Part(station, PrimitiveType.Cylinder, "NoteStick", station.InverseTransformPoint(new Vector3(bottom.x, DeskTop + stickHeight * 0.5f, bottom.z + 0.004f)),
                Vector3.zero, new Vector3(0.008f, stickHeight * 0.5f, 0.008f), stick);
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
            Material metal, out PlanePaint modelPlane, out PlaneModelSelector modelSelector, out string modelInfo, out Transform paintPose)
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

            // Uçak modeli seçimi (Spitfire / Zero / P-38): prosedürel maket yalnızca prefab bulunamazsa görünür
            modelSelector = plane.gameObject.AddComponent<PlaneModelSelector>();
            modelInfo = AircraftModelBuilder.ConfigureImportedModels(modelSelector,
                new[] { plane.Find("Visual").gameObject, plane.Find("Propeller").gameObject },
                new Transform[0], null, null, modelPlane, false);   // MainMenuController.Start seçili modeli gösterir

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

        /// <summary>
        /// Maket yapım atmosferi (tıklanmaz, collider'sız): çelik cetvel, maket bıçağı, döküm çerçevesinden kopmuş parçalar
        /// (kanat, gövde yarısı, pervane), boya paleti, kumaş bez (Victorian perde kumaşı) ve çıkartma (decal) kâğıdı.
        /// </summary>
        private static void BuildModelingDetails(Transform root, Material metal)
        {
            Material ink = MenuMat("Menu_RulerInk", new Color(0.08f, 0.07f, 0.06f), 0.2f);
            Material grey = MenuMat("Menu_SprueGrey", new Color(0.55f, 0.57f, 0.55f), 0.35f);
            Material white = MenuMat("Menu_PaletteWhite", new Color(0.93f, 0.92f, 0.88f), 0.55f);
            Material blade = MenuMat("Menu_Blade", new Color(0.82f, 0.83f, 0.85f), 0.85f);
            Material knifeGrip = MenuMat("Menu_KnifeGrip", new Color(0.12f, 0.2f, 0.42f), 0.45f);

            // --- Çelik cetvel + mm/cm çizgileri
            Transform ruler = Empty(root, "SteelRuler", new Vector3(-0.17f, DeskTop + 0.001f, -0.5f), new Vector3(0f, 4f, 0f));
            Part(ruler, PrimitiveType.Cube, "Blade", Vector3.zero, Vector3.zero, new Vector3(0.32f, 0.0015f, 0.03f), metal);
            for (int i = 0; i <= 30; i++)
            {
                float len = i % 10 == 0 ? 0.012f : (i % 5 == 0 ? 0.009f : 0.005f);
                Part(ruler, PrimitiveType.Cube, "Tick_" + i, new Vector3(-0.15f + i * 0.01f, 0.0009f, 0.015f - len * 0.5f), Vector3.zero,
                    new Vector3(0.0012f, 0.0004f, len), ink, false);
            }

            // --- Maket bıçağı (kalem tipi)
            Transform knife = Empty(root, "HobbyKnife", new Vector3(0.3f, DeskTop + 0.006f, -0.52f), new Vector3(0f, -28f, 90f));
            Part(knife, PrimitiveType.Cylinder, "Grip", Vector3.zero, Vector3.zero, new Vector3(0.011f, 0.05f, 0.011f), knifeGrip);
            Part(knife, PrimitiveType.Cylinder, "Collet", new Vector3(0f, 0.058f, 0f), Vector3.zero, new Vector3(0.012f, 0.01f, 0.012f), metal);
            Part(knife, PrimitiveType.Cube, "Blade", new Vector3(0f, 0.075f, 0f), new Vector3(0f, 0f, 8f), new Vector3(0.006f, 0.022f, 0.0008f), blade);

            // --- Çerçeveden kopmuş maket parçaları
            Transform parts = Empty(root, "LooseKitParts", new Vector3(-0.82f, DeskTop + 0.004f, -0.45f), new Vector3(0f, -15f, 0f));
            Part(parts, PrimitiveType.Cube, "Wing", new Vector3(0f, 0f, 0f), new Vector3(0f, 10f, 0f), new Vector3(0.14f, 0.005f, 0.04f), grey);
            Part(parts, PrimitiveType.Cube, "WingTip", new Vector3(0.075f, 0f, -0.003f), new Vector3(0f, 10f, 0f), new Vector3(0.02f, 0.0045f, 0.03f), grey);
            Part(parts, PrimitiveType.Capsule, "FuselageHalf", new Vector3(0.02f, 0.006f, 0.07f), new Vector3(0f, 75f, 90f), new Vector3(0.025f, 0.06f, 0.012f), grey);
            Transform prop = Empty(parts, "Propeller", new Vector3(-0.08f, 0.002f, 0.06f), new Vector3(0f, 30f, 0f));
            for (int i = 0; i < 3; i++)
            {
                Part(prop, PrimitiveType.Cube, "Blade_" + i, Quaternion.Euler(0f, i * 120f, 0f) * new Vector3(0f, 0f, 0.016f),
                    new Vector3(0f, i * 120f, 0f), new Vector3(0.006f, 0.002f, 0.03f), grey);
            }
            Part(prop, PrimitiveType.Cylinder, "Hub", Vector3.zero, Vector3.zero, new Vector3(0.01f, 0.003f, 0.01f), grey);

            // --- Boya paleti + boya damlaları (3 desen rengi + beyaz)
            Transform palette = Empty(root, "PaintPalette", new Vector3(0.66f, DeskTop + 0.002f, -0.44f), new Vector3(0f, 20f, 0f));
            Part(palette, PrimitiveType.Cylinder, "Dish", Vector3.zero, Vector3.zero, new Vector3(0.14f, 0.002f, 0.1f), white);
            PlanePaintScheme[] schemes = GameSettings.PaintSchemes;
            for (int i = 0; i < schemes.Length; i++)
            {
                Material blob = MenuMat("Menu_Paint_" + i, schemes[i].Body, 0.55f);
                Part(palette, PrimitiveType.Sphere, "Blob_" + i, new Vector3(-0.04f + i * 0.035f, 0.003f, 0.02f - (i % 2) * 0.03f), Vector3.zero,
                    new Vector3(0.022f, 0.004f, 0.018f), blob, false);
            }

            // --- Kumaş bez (Victorian perde kumaşı; yoksa düz bez)
            Material cloth = TexturedMenuMat("Menu_Cloth", "Curtains", new Color(0.9f, 0.85f, 0.8f), new Vector2(0.35f, 0.35f), 0.05f, ProcKind.Plaster);
            Transform rag = Empty(root, "Rag", new Vector3(1.02f, DeskTop + 0.008f, -0.25f), new Vector3(0f, 25f, 0f));
            Part(rag, PrimitiveType.Cube, "Fold_0", Vector3.zero, new Vector3(2f, 0f, 3f), new Vector3(0.16f, 0.008f, 0.12f), cloth);
            Part(rag, PrimitiveType.Cube, "Fold_1", new Vector3(0.03f, 0.007f, 0.02f), new Vector3(-4f, 18f, -6f), new Vector3(0.11f, 0.007f, 0.08f), cloth);
            Part(rag, PrimitiveType.Capsule, "Bunch", new Vector3(-0.05f, 0.01f, -0.03f), new Vector3(0f, 40f, 90f), new Vector3(0.03f, 0.05f, 0.022f), cloth);

            // --- Çıkartma (decal) kâğıdı: rondeller
            Transform decal = Empty(root, "DecalSheet", new Vector3(-0.42f, DeskTop + 0.001f, -0.2f), new Vector3(0f, -8f, 0f));
            Part(decal, PrimitiveType.Cube, "Sheet", Vector3.zero, Vector3.zero, new Vector3(0.12f, 0.001f, 0.085f), MenuMat("Menu_DecalPaper", new Color(0.92f, 0.9f, 0.82f), 0.3f));
            Material rBlue = MenuMat("Menu_RoundelBlue", new Color(0.12f, 0.2f, 0.45f), 0.3f);
            Material rRed = MenuMat("Menu_RoundelRed", new Color(0.75f, 0.1f, 0.1f), 0.3f);
            for (int i = 0; i < 3; i++)
            {
                var p = new Vector3(-0.035f + i * 0.035f, 0.0008f, 0.01f);
                Part(decal, PrimitiveType.Cylinder, "Roundel_" + i, p, Vector3.zero, new Vector3(0.026f, 0.0004f, 0.026f), rBlue, false);
                Part(decal, PrimitiveType.Cylinder, "RoundelDot_" + i, p + new Vector3(0f, 0.0004f, 0f), Vector3.zero, new Vector3(0.01f, 0.0004f, 0.01f), rRed, false);
            }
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

            // Banyo tavanına (Airfix_BathroomCeiling), açık banyo geçişine ve duvarlara dokunulmaz (eski FixBattleDoors ve banyo
            // geometri adımları çağrılmaz); banyoda yalnızca LOD/occlusion görünürlük ayarları yapılır.
            string doors = "\n  Perde çarpışma kutuları: " + DisableCurtainColliders(scene);
            doors += "\n  Çalışma odası kapı kulpu: " + FlipLibraryHandleToFreeEdge(scene);
            doors += "\n  Kayıp şişe prefab'ları: " + ReplaceMissingBottlePrefabs(scene);
            doors += "\n  Banyo görünürlüğü (lavabo): " + FixBathroomVisibility(scene);
            doors += "\n  Banyo giriş kapısı (açık geçiş): " + RemoveBathroomDoorAndSwitch(scene);
            doors += "\n  Banyo girişindeki kapı objeleri: " + RemoveBathroomEntranceDoor(scene);
            doors += "\n  Sabit ganimet kutuları: " + RemoveScenePickups(scene);
            doors += "\n  Çalışma odası pisti: " + BuildLibraryRunway(scene);
            doors += "\n  Çalışma odası kapısı ve anahtarları: " + SetupLibrarySwitches(scene);
            doors += "\n  Seramikler (Ancient Pots + Mugs/Bowls/Plates): " + PlaceCeramics(scene);
            doors += "\n  Kırılabilir eşya collider'ları: " + FixBreakableColliders(scene);
            // Eşya yerleşiminden SONRA: yeni duvar/zemin parçaları seramik taramasını etkilemesin
            doors += "\n  Çalışma odası duvarları: " + RepairLibraryWalls(scene);
            doors += "\n  Çalışma odası perdeleri (LOD): " + ForceLibraryCurtainsVisible(scene);
            doors += "\n  2. kat alt plakası (Subfloor): " + BuildUpperSubfloor(scene);
            string pause = EnsurePauseMenu(scene);
            string paint = EnsurePlayerPaint(scene);
            string lights = DisableFog() + " " + RebuildCeilingFills(scene) + " " + BrightenFarCorners(scene) + " " + RaisePostExposure(scene) + "\n  " + DisableThirdPartyLightScripts(scene) +
                            "\n  " + StopLightPopping(scene) + "\n  " + ConsolidateLights(scene);
            string story = BuildStoryUnits(scene);   // hız ayarı görev uçaklarının zorluk ayarlarını ezmez (MissionUnits atlanır)
            string speeds = ApplyFlightSpeeds(scene);
            string shadows = LimitShadowCasters(scene);   // aydınlatma adımlarından SONRA: yeni kurulan ışıklar da kapsanır

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, TargetScenePath, false);
            string build = RegisterBuildScenes();
            string urp = ConfigureUrpLightLimits();
            string instancing = EnableGpuInstancing();
            Debug.Log("[Airfix] Savaş sahnesi güncellendi:" + doors + "\n  Duraklat: " + pause + "\n  Uçak boyası: " + paint +
                      "\n  Aydınlatma: " + lights + "\n  Gölge: " + shadows + "\n  URP: " + urp + "\n  GPU Instancing: " + instancing +
                      "\n  Hız: " + speeds + "\n  Hikaye görev birimleri:\n    " + story + "\n  " + build +
                      "\n" + (saved ? "Kaydedildi: " + TargetScenePath : "KAYDEDİLEMEDİ: " + TargetScenePath));
        }

        // ---------------------------------------------------------------- Uzak köşe aydınlatması + mobil ışık limitleri

        /// <summary>
        /// Ortam ışığını aydınlık sıcak tona çeker (her çalıştırmada aynı değer; eskisinden açık, asla koyu değil) ve nokta/spot
        /// ışıkları güçlendirir. Her artış tam olarak bir kez uygulanır, komutu tekrar çalıştırmak çarpmaz:
        ///  • Konak/oda ışıkları: menzil ×1.4 (işaret: LightRangeMarkerName) + menzil ×1.2, şiddet ×1.5 (işaret: LightBoostMarkerName).
        ///  • Dolgu ışıkları (Airfix_Lighting): durum adlarında tutulur — FillLight_ (hiç) → FillLightR_ (×1.4) → FillLightV2_ (tamamı);
        ///    yeni kurulan dolgular doğrudan FillLightV2_ olarak tüm artışlarla oluşur.
        /// Uçak/düşman/kara birimlerindeki ışıklara dokunulmaz.
        /// </summary>
        /// <summary>
        /// Tavan dolgu ışıklarını (sıcak, gölgesiz, katların tümünde ~4.5 m ızgara) konak taramasıyla yeniden kurar; yeni dolgular
        /// tüm artışlarla oluşur. Konağın kendi ışıklarına yapılan tek seferlik artışlar işaret objeleriyle korunduğu için katlanmaz.
        /// </summary>
        private static string RebuildCeilingFills(Scene scene)
        {
            GameObject mansionGo = FindSceneRoot(scene, MansionRootName);
            if (mansionGo == null || !TryGetRendererBounds(mansionGo.transform, out _))
                return "(tavan dolgu ışıkları: " + MansionRootName + " yok, atlandı)";
            return RebuildLighting(scene, mansionGo.transform);
        }

        /// <summary>Sis açıksa (paket sahnesinin koyu/yeşilimsi sisi uzak odaları karartır) kapatır; aydınlatma kurulumundan ÖNCE çağrılır.</summary>
        private static string DisableFog()
        {
            string info = RenderSettings.fog
                ? "Sis AÇIKTI (renk " + RenderSettings.fogColor + ", mod " + RenderSettings.fogMode + ") → kapatıldı."
                : "Sis zaten kapalıydı.";
            RenderSettings.fog = false;
            return info;
        }

        /// <summary>
        /// Sahnedeki tüm Volume profillerinde ColorAdjustments varsa Post Exposure'ı en az +0.35 yapar (yalnızca yükseltir).
        /// Konak aydınlatması yeniden kurulduğunda kendi Global Volume'umuz zaten PostExposure ile oluşur; bu adım diğer profilleri de kapsar.
        /// </summary>
        private static string RaisePostExposure(Scene scene)
        {
            var profiles = new HashSet<VolumeProfile>();
            var changed = new List<string>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Volume v in root.GetComponentsInChildren<Volume>(true))
                {
                    VolumeProfile p = v.sharedProfile;
                    if (p == null || !profiles.Add(p)) continue;
                    if (!p.TryGet(out ColorAdjustments color)) continue;
                    if (color.postExposure.overrideState && color.postExposure.value >= PostExposure) continue;
                    Undo.RecordObject(color, "Post Exposure");
                    color.active = true;
                    color.postExposure.Override(PostExposure);
                    EditorUtility.SetDirty(color);
                    EditorUtility.SetDirty(p);
                    changed.Add(p.name);
                }
            }
            return "Post Exposure +" + PostExposure + ": " + (changed.Count > 0 ? string.Join(", ", changed) : "değişiklik gerekmedi") +
                   " (" + profiles.Count + " profil tarandı).";
        }

        private static string BrightenFarCorners(Scene scene)
        {
            RenderSettings.fog = false;

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = AmbientColor;
            RenderSettings.ambientIntensity = AmbientIntensity;

            bool rangeDone = FindSceneRoot(scene, LightRangeMarkerName) != null;
            bool boostDone = FindSceneRoot(scene, LightBoostMarkerName) != null;
            int mansion = 0, fills = 0, raised = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                string n = root.name;
                if (n == PlayerName || n == EnemiesName || n == GroundUnitsName || n == WingUnitsName) continue;
                bool lightingRoot = n == LightingRootName;
                foreach (Light light in root.GetComponentsInChildren<Light>(true))
                {
                    if (light.type != LightType.Point && light.type != LightType.Spot) continue;

                    // Alt sınır (her çalıştırmada, yalnızca yükseltir): şiddet ≥ 3, menzil ≥ 22
                    if (light.intensity < MinLocalLightIntensity || light.range < MinLocalLightRange)
                    {
                        Undo.RecordObject(light, "Light Minimums");
                        light.intensity = Mathf.Max(light.intensity, MinLocalLightIntensity);
                        light.range = Mathf.Max(light.range, MinLocalLightRange);
                        raised++;
                    }

                    if (lightingRoot)
                    {
                        string ln = light.name;
                        float range;
                        string suffix;
                        if (ln.StartsWith(FillLightPrefix)) continue;   // FillLightV2_: zaten tüm artışlarla
                        if (ln.StartsWith(PartialFillLightPrefix))
                        {
                            range = BrightRangeBoost;
                            suffix = ln.Substring(PartialFillLightPrefix.Length);
                        }
                        else if (ln.StartsWith(OldFillLightPrefix))
                        {
                            range = LightRangeBoost * BrightRangeBoost;
                            suffix = ln.Substring(OldFillLightPrefix.Length);
                        }
                        else continue;
                        Undo.RecordObject(light, "Fill Light Boost");
                        light.range *= range;
                        light.intensity *= BrightIntensityBoost;
                        Undo.RecordObject(light.gameObject, "Fill Light Rename");
                        light.gameObject.name = FillLightPrefix + suffix;
                        fills++;
                        continue;
                    }

                    if (rangeDone && boostDone) continue;
                    Undo.RecordObject(light, "Mansion Light Boost");
                    if (!rangeDone) light.range *= LightRangeBoost;
                    if (!boostDone)
                    {
                        light.range *= BrightRangeBoost;
                        light.intensity *= BrightIntensityBoost;
                    }
                    mansion++;
                }
            }
            if (!rangeDone) CreateMarker(scene, LightRangeMarkerName);
            if (!boostDone) CreateMarker(scene, LightBoostMarkerName);

            string mansionInfo = rangeDone && boostDone
                ? "konak/oda ışıkları daha önce güçlendirilmişti"
                : mansion + " konak/oda ışığı" + (rangeDone ? "" : " menzil ×1.4,") + " menzil ×1.2 + şiddet ×1.5";
            return "Ortam Flat " + AmbientColor + " ×" + AmbientIntensity + "; " + mansionInfo + "; " + fills + " eski dolgu yükseltildi; " +
                   raised + " ışık alt sınıra (şiddet " + MinLocalLightIntensity + ", menzil " + MinLocalLightRange + ") çekildi.";
        }

        // Işığı mesafeye göre kapatıp açan üçüncü parti script'lerin tür adında geçen sözcükler
        private static readonly string[] LightToggleScriptWords = { "fade", "cull", "distance", "proximity", "lightlod", "lodlight" };

        /// <summary>
        /// Uzaktaki lambaların "yaklaşınca yanıp uzaklaşınca sönmesini" önler. Mekân nokta/spot ışıkları ve tüm üst objeleri için:
        ///  • LODGroup: kapatılmaz (kapatmak tüm LOD seviyelerini üst üste çizer) — son seviyenin culling eşiği 0 yapılır, lamba
        ///    gövdesi/ampulü hiçbir mesafede kaybolmaz. (LODGroup yalnızca Renderer'ları gizler; Light bileşenini kendisi kapatmaz.)
        ///  • Tür adında fade / cull / distance / proximity geçen paket script'leri devre dışı (AirfixDogfighter hariç).
        ///  • Light.enabled = true; Render Mode = Auto, avize/sarkıt lambalarda ForcePixel (Important) — sıralamada ilk onlar.
        /// Uçak/düşman/kara birimlerindeki ışıklara dokunulmaz.
        /// </summary>
        private static string StopLightPopping(Scene scene)
        {
            var lodGroups = new HashSet<LODGroup>();
            var scripts = new HashSet<MonoBehaviour>();
            var scriptNames = new List<string>();
            int enabled = 0, activated = 0, pixel = 0, auto = 0, lodFixed = 0;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                string n = root.name;
                if (n == PlayerName || n == EnemiesName || n == GroundUnitsName || n == WingUnitsName) continue;
                foreach (Light light in root.GetComponentsInChildren<Light>(true))
                {
                    if (light.type != LightType.Point && light.type != LightType.Spot) continue;

                    // Işık objesi + tüm üst objeler: LODGroup ve mesafe script'leri
                    for (Transform t = light.transform; t != null; t = t.parent)
                    {
                        foreach (LODGroup g in t.GetComponents<LODGroup>()) lodGroups.Add(g);
                        foreach (MonoBehaviour mb in t.GetComponents<MonoBehaviour>())
                        {
                            if (mb == null || !mb.enabled || scripts.Contains(mb)) continue;
                            System.Type type = mb.GetType();
                            if (type.Namespace != null && type.Namespace.StartsWith("AirfixDogfighter")) continue;
                            string tn = type.Name.ToLowerInvariant();
                            bool match = false;
                            foreach (string w in LightToggleScriptWords) match |= tn.Contains(w);
                            if (!match) continue;
                            scripts.Add(mb);
                            Undo.RecordObject(mb, "Disable Light Toggle Script");
                            mb.enabled = false;
                            scriptNames.Add(t.name + "/" + type.Name);
                        }
                    }

                    if (light.name.EndsWith(MergedOffSuffix)) continue;   // birleştirmede bilerek kapatılan fazlalık ampul

                    // Lamba objesi kapalıysa aç (üst objeleri açılmaz: gizlenmiş kopya oda/mobilya geri gelmesin)
                    Transform parent = light.transform.parent;
                    if (!light.gameObject.activeSelf && (parent == null || parent.gameObject.activeInHierarchy))
                    {
                        Undo.RecordObject(light.gameObject, "Activate Lamp");
                        light.gameObject.SetActive(true);
                        activated++;
                    }

                    Undo.RecordObject(light, "Light Always On");
                    if (!light.enabled)
                    {
                        light.enabled = true;
                        enabled++;
                    }
                    if (NameHas(light.transform, ChandelierWords))
                    {
                        light.renderMode = LightRenderMode.ForcePixel;
                        pixel++;
                    }
                    else
                    {
                        light.renderMode = LightRenderMode.Auto;
                        auto++;
                    }
                }
            }

            foreach (LODGroup g in lodGroups)
            {
                LOD[] lods = g.GetLODs();
                if (lods.Length == 0) continue;
                int last = lods.Length - 1;
                if (lods[last].screenRelativeTransitionHeight <= 0f) continue;
                Undo.RecordObject(g, "LOD Never Cull");
                lods[last].screenRelativeTransitionHeight = 0f;   // culling %0: en düşük ayrıntı seviyesi hiç kaybolmaz
                g.SetLODs(lods);
                lodFixed++;
            }

            return "Işık sönmesi: " + activated + " kapalı lamba objesi aktif, " + enabled + " kapalı Light açıldı; Render Mode Auto " + auto + ", ForcePixel (avize) " + pixel + "; " +
                   lodGroups.Count + " LODGroup bulundu, " + lodFixed + " tanesinde culling %0 yapıldı; " +
                   (scriptNames.Count > 0 ? "kapatılan script'ler: " + string.Join(", ", scriptNames) : "mesafe/fade script'i bulunmadı") + ".";
        }

        // ---------------------------------------------------------------- Üçüncü parti ışık script'leri

        private static readonly System.Text.RegularExpressions.Regex LightUseRegex =
            new System.Text.RegularExpressions.Regex(@"\bLight\b|\.intensity\b");
        private static readonly System.Text.RegularExpressions.Regex LightControlRegex =
            new System.Text.RegularExpressions.Regex(@"intensity|\.range\b|\.enabled\b|SetActive|[Cc]ull|[Dd]istance");

        /// <summary>
        /// Sahnedeki, kaynağı Assets/_Game DIŞINDA olan (malikane vb. paketlerden gelen) tüm MonoBehaviour'ları tarar; kaynak kodunda
        /// Light bileşenini kullanıp (Light / .intensity) onu değiştiren (intensity, range, enabled, SetActive, cull, distance) olanları
        /// devre dışı bırakır. Unity paketleri (Packages/: TMP, URP, UI…) ve kendi script'lerimiz taranmaz. Kaynak her tür için bir kez okunur.
        /// Not: Light'a hiç dokunmayan paket script'leri (ör. Random.Range kullanan kapı/dekor script'i) bilerek kapatılmaz.
        /// </summary>
        private static string DisableThirdPartyLightScripts(Scene scene)
        {
            var verdict = new Dictionary<MonoScript, bool>();
            var types = new List<string>();
            int disabled = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null || !mb.enabled) continue;   // null = eksik script
                    MonoScript ms = MonoScript.FromMonoBehaviour(mb);
                    if (ms == null) continue;
                    if (!verdict.TryGetValue(ms, out bool kill))
                    {
                        string path = AssetDatabase.GetAssetPath(ms);
                        string src = ms.text;
                        kill = path.StartsWith("Assets/") && !path.StartsWith("Assets/_Game/") && !string.IsNullOrEmpty(src) &&
                               LightUseRegex.IsMatch(src) && LightControlRegex.IsMatch(src);
                        verdict[ms] = kill;
                        if (kill) types.Add(ms.name + " (" + path + ")");
                    }
                    if (!kill) continue;
                    Undo.RecordObject(mb, "Disable Third-Party Light Script");
                    mb.enabled = false;
                    disabled++;
                }
            }
            return "Üçüncü parti ışık script'leri: " + (disabled > 0
                ? disabled + " bileşen kapatıldı → " + string.Join(", ", types)
                : "Light'ı değiştiren paket script'i bulunmadı") + ".";
        }

        // ---------------------------------------------------------------- Mobil ışık bütçesi (≤ 23 etkin nokta/spot)

        private const int MaxActiveLocalLights = 23;    // URP mobil görünür ek ışık sınırı 32; güneş + pay bırakılır
        private const int MinFillLights = 6;
        private const float LampMergeRadius = 40f;      // ≈ 4 m (oyuncak ölçeği ×10): aynı avizenin ampulleri / aynı köşenin lambaları
        private const string MergedOffSuffix = " [birlesti]";
        private const string MergeHostSuffix = " [birlesik]";

        /// <summary>
        /// Etkin mekân ışığı sayısını ≤ 23'e indirir: önce en yakın tavan dolgularını (en az 6 kalana dek) ağırlıklı orta noktada
        /// birleştirir (menzil + şiddet büyür, fazlası silinir), sonra 4 m içindeki yakın lambaları (ör. avize ampulleri) en güçlüsünde
        /// toplar (diğerleri kapatılıp " [birlesti]" ile işaretlenir; StopLightPopping bunları tekrar açmaz). Gerekirse kalan dolgular da
        /// birleştirilir. Dolgular her çalıştırmada taze kurulduğu için tekrar çalıştırmak güvenlidir.
        /// </summary>
        private static string ConsolidateLights(Scene scene)
        {
            var lamps = new List<Light>();
            var fills = new List<Light>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                string n = root.name;
                if (n == PlayerName || n == EnemiesName || n == GroundUnitsName || n == WingUnitsName) continue;
                bool lightingRoot = n == LightingRootName;
                foreach (Light l in root.GetComponentsInChildren<Light>(true))
                {
                    if (l.type != LightType.Point && l.type != LightType.Spot) continue;
                    if (!l.enabled || !l.gameObject.activeInHierarchy) continue;
                    if (lightingRoot && l.name.StartsWith(FillLightPrefix)) fills.Add(l);
                    else lamps.Add(l);
                }
            }

            int before = lamps.Count + fills.Count;
            int fillMerges = 0, lampMerges = 0;
            while (lamps.Count + fills.Count > MaxActiveLocalLights && fills.Count > MinFillLights)
            {
                MergeClosestFills(fills);
                fillMerges++;
            }
            while (lamps.Count + fills.Count > MaxActiveLocalLights && MergeClosestLamps(lamps, LampMergeRadius)) lampMerges++;
            while (lamps.Count + fills.Count > MaxActiveLocalLights && fills.Count > 0)
            {
                if (fills.Count == 1)
                {
                    Undo.DestroyObjectImmediate(fills[0].gameObject);
                    fills.Clear();
                }
                else MergeClosestFills(fills);
                fillMerges++;
            }

            int after = lamps.Count + fills.Count;
            return "Işık bütçesi: " + before + " → " + after + " etkin nokta/spot (" + lamps.Count + " lamba, " + fills.Count + " dolgu); " +
                   fillMerges + " dolgu + " + lampMerges + " yakın lamba birleştirildi" +
                   (after > MaxActiveLocalLights ? " — UYARI: hâlâ " + MaxActiveLocalLights + " üstü (birbirinden 4 m'den uzak lambalar birleştirilmedi)." : ".");
        }

        private static bool FindClosestPair(List<Light> lights, out int a, out int b, out float distance)
        {
            a = b = -1;
            distance = float.MaxValue;
            for (int i = 0; i < lights.Count; i++)
            {
                for (int j = i + 1; j < lights.Count; j++)
                {
                    float d = Vector3.Distance(lights[i].transform.position, lights[j].transform.position);
                    if (d >= distance) continue;
                    distance = d;
                    a = i;
                    b = j;
                }
            }
            return a >= 0;
        }

        private static void MergeClosestFills(List<Light> fills)
        {
            if (!FindClosestPair(fills, out int i, out int j, out float d)) return;
            Light keep = fills[i], drop = fills[j];
            float wk = Mathf.Max(0.01f, keep.intensity), wd = Mathf.Max(0.01f, drop.intensity);
            Vector3 pos = (keep.transform.position * wk + drop.transform.position * wd) / (wk + wd);
            Undo.RecordObject(keep.transform, "Merge Fill Light");
            Undo.RecordObject(keep, "Merge Fill Light");
            keep.transform.position = pos;
            keep.range = Mathf.Max(keep.range, drop.range) + d * 0.5f;     // iki eski alanı da kapsasın
            keep.intensity = Mathf.Max(keep.intensity, drop.intensity) * 1.2f;
            Undo.DestroyObjectImmediate(drop.gameObject);
            fills.RemoveAt(j);
        }

        private static bool MergeClosestLamps(List<Light> lamps, float maxDistance)
        {
            if (!FindClosestPair(lamps, out int i, out int j, out float d) || d > maxDistance) return false;
            Light host = lamps[i].intensity >= lamps[j].intensity ? lamps[i] : lamps[j];
            Light other = host == lamps[i] ? lamps[j] : lamps[i];
            Undo.RecordObject(host, "Merge Lamp Light");
            host.range = Mathf.Max(host.range, other.range + d);
            host.intensity = Mathf.Max(host.intensity, other.intensity) + 0.5f * Mathf.Min(host.intensity, other.intensity);
            if (!host.name.EndsWith(MergeHostSuffix))
            {
                Undo.RecordObject(host.gameObject, "Merge Lamp Rename");
                host.gameObject.name += MergeHostSuffix;
            }
            Undo.RecordObject(other, "Merge Lamp Light");
            other.enabled = false;   // lamba gövdesi/ampul mesh'i görünür kalır, yalnızca fazla Light kapanır
            Undo.RecordObject(other.gameObject, "Merge Lamp Rename");
            other.gameObject.name += MergedOffSuffix;
            lamps.Remove(other);
            return true;
        }

        private static void CreateMarker(Scene scene, string name)
        {
            var marker = new GameObject(name) { tag = "EditorOnly" };
            SceneManager.MoveGameObjectToScene(marker, scene);
            Undo.RegisterCreatedObjectUndo(marker, "Airfix Marker");
        }

        private static readonly string[] KnownUrpAssetPaths = { "Assets/Settings/Mobile_RPAsset.asset", "Assets/Settings/PC_RPAsset.asset" };

        /// <summary>
        /// Mobile_RPAsset, PC_RPAsset ve etkin tüm URP asset'leri (Graphics varsayılanı + her kalite seviyesi):
        /// HDR açık, Render Scale ≥ 1.0, ana ışık gölgesi açık, Shadow Distance ≥ 100, Additional Lights Per Pixel ve
        /// Per Object Limit = 8. Yalnızca YUKARI çeker — hiçbir değer düşürülmez (ör. PC'nin gölge çözünürlüğü, MSAA vb. olduğu gibi kalır).
        /// Asset değişikliği kullanıcı isteğiyle bu komuttan yapılır.
        /// </summary>
        private static string ConfigureUrpLightLimits()
        {
            var assets = new List<UniversalRenderPipelineAsset>();
            foreach (string path in KnownUrpAssetPaths) AddUrp(assets, AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path));
            // Projedeki (Assets altındaki) diğer tüm URP asset'leri
            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset", new[] { "Assets" }))
            {
                AddUrp(assets, AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid)));
            }
            AddUrp(assets, GraphicsSettings.defaultRenderPipeline);
            AddUrp(assets, QualitySettings.renderPipeline);
            for (int i = 0; i < QualitySettings.names.Length; i++) AddUrp(assets, QualitySettings.GetRenderPipelineAssetAt(i));
            if (assets.Count == 0) return "URP asset bulunamadı.";

            var report = new List<string>();
            foreach (UniversalRenderPipelineAsset urp in assets)
            {
                // SerializedObject: URP sürümüne göre bazı özelliklerin (ör. supportsMainLightShadows) setter'ı internal
                var so = new SerializedObject(urp);
                var changes = new List<string>();
                RaiseBool(so, "m_SupportsHDR", "HDR", changes);
                RaiseFloat(so, "m_RenderScale", 1f, "Render Scale", changes);
                RaiseBool(so, "m_MainLightShadowsSupported", "Gölge", changes);
                RaiseFloat(so, "m_ShadowDistance", 100f, "Shadow Distance", changes);
                RaiseInt(so, "m_AdditionalLightsPerObjectLimit", 8, "Per Object Limit", changes);
                RaiseInt(so, "m_MSAA", 4, "MSAA", changes);   // 1 = kapalı, 2/4/8 = örnek sayısı
                SetBoolProp(so, "m_AdditionalLightShadowsSupported", false, "Ek ışık gölgesi kapalı", changes);   // mobil: nokta/spot gölgesi yok
                SerializedProperty mode = so.FindProperty("m_AdditionalLightsRenderingMode");
                if (mode != null && mode.intValue != (int)LightRenderingMode.PerPixel)
                {
                    mode.intValue = (int)LightRenderingMode.PerPixel;   // kapalı / vertex → piksel başına
                    changes.Add("Additional Lights Per Pixel");
                }
                if (so.ApplyModifiedProperties()) EditorUtility.SetDirty(urp);
                report.Add(urp.name + ": " + (changes.Count > 0 ? string.Join(", ", changes) : "zaten uygun"));
            }
            report.Add(SetRenderersForwardPlus(assets));
            AssetDatabase.SaveAssets();
            return "HDR, Render Scale 1.0, MSAA 4x, ana gölge (100), ek ışıklar Per Pixel/8 gölgesiz → " + string.Join(" | ", report);
        }

        private static readonly string[] KnownRendererPaths = { "Assets/Settings/Mobile_Renderer.asset", "Assets/Settings/PC_Renderer.asset" };

        /// <summary>
        /// Mobile_Renderer, PC_Renderer ve URP asset'lerinin kullandığı tüm Universal Renderer'lar: Rendering Path = Forward+.
        /// Asıl "uzaklaşınca sönen ışık" nedeni: Forward'da her mesh yalnızca en önemli N (≤ 8) ışığı alır; büyük zemin/duvar
        /// mesh'lerinde uzaktaki ışıklar listeden düşer ve yaklaşınca geri gelir. Forward+ nesne başına sınır olmadan küme
        /// (cluster) bazlı çizer. (Editörde PC_RPAsset/PC_Renderer kullanıldığı için ikisi de ayarlanır.)
        /// </summary>
        private static string SetRenderersForwardPlus(List<UniversalRenderPipelineAsset> assets)
        {
            var renderers = new List<UniversalRendererData>();
            foreach (string path in KnownRendererPaths)
            {
                var direct = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (direct != null && !renderers.Contains(direct)) renderers.Add(direct);
            }
            foreach (UniversalRenderPipelineAsset urp in assets)
            {
                SerializedProperty list = new SerializedObject(urp).FindProperty("m_RendererDataList");
                for (int i = 0; list != null && i < list.arraySize; i++)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue is UniversalRendererData r && !renderers.Contains(r)) renderers.Add(r);
                }
            }
            if (renderers.Count == 0) return "Universal Renderer bulunamadı";

            var names = new List<string>();
            foreach (UniversalRendererData r in renderers)
            {
                if (r.renderingMode == UnityEngine.Rendering.Universal.RenderingMode.ForwardPlus)
                {
                    names.Add(r.name + ": zaten Forward+");
                    continue;
                }
                Undo.RecordObject(r, "Forward+");
                string old = r.renderingMode.ToString();
                r.renderingMode = UnityEngine.Rendering.Universal.RenderingMode.ForwardPlus;
                EditorUtility.SetDirty(r);
                names.Add(r.name + ": " + old + " → Forward+");
            }
            return string.Join(", ", names);
        }

        // ---------------------------------------------------------------- Mobil 60 FPS: gölge + GPU instancing

        /// <summary>
        /// Mekân nokta/spot ışıklarının parlaklık ve menziline DOKUNMADAN yalnızca gölgelerini kapatır (LightShadows.None);
        /// gölge üreten tek ışık = en güçlü aktif yönlü ışık (ana ışık). Diğer yönlü ışıklar da gölgesiz olur.
        /// Ana ışığın gölgesi oyunda Grafik Kalitesi'ne göre açılıp kapanır (Düşük = kapalı). Tekrar çalıştırmak güvenlidir.
        /// </summary>
        private static string LimitShadowCasters(Scene scene)
        {
            var lights = new List<Light>();
            foreach (GameObject root in scene.GetRootGameObjects()) lights.AddRange(root.GetComponentsInChildren<Light>(true));

            Light main = RenderSettings.sun;
            if (main == null || main.type != LightType.Directional || !main.gameObject.scene.Equals(scene))
            {
                main = null;
                foreach (Light l in lights)
                {
                    if (l.type != LightType.Directional || !l.isActiveAndEnabled) continue;
                    if (main == null || l.intensity > main.intensity) main = l;
                }
            }

            int local = 0, directional = 0;
            foreach (Light l in lights)
            {
                if (l == main || l.shadows == LightShadows.None) continue;
                Undo.RecordObject(l, "Işık gölgesi kapat");
                l.shadows = LightShadows.None;
                EditorUtility.SetDirty(l);
                if (l.type == LightType.Directional) directional++;
                else local++;
            }
            return local + " nokta/spot ışığın gölgesi kapatıldı (parlaklık/menzil aynı), " + directional + " ek yönlü ışık gölgesiz; " +
                   (main != null ? "tek gölgeli ışık: '" + main.name + "' (" + main.shadows + ")" : "yönlü ana ışık yok");
        }

        /// <summary>
        /// Assets altındaki tüm URP Lit / Simple Lit / Complex Lit materyallerde GPU Instancing'i açar (tekrar eden malikane
        /// objeleri tek çağrıda çizilebilsin). Not: SRP Batcher açıkken uyumlu shader'larda öncelik SRP Batcher'dadır;
        /// instancing, SRP Batcher dışı kalan (ör. MaterialPropertyBlock kullanan) çizimlerde devreye girer.
        /// </summary>
        private static string EnableGpuInstancing()
        {
            int changed = 0, total = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null || mat.shader == null) continue;
                string shader = mat.shader.name;
                if (shader != "Universal Render Pipeline/Lit" && shader != "Universal Render Pipeline/Simple Lit" &&
                    shader != "Universal Render Pipeline/Complex Lit") continue;
                total++;
                if (mat.enableInstancing) continue;
                mat.enableInstancing = true;
                EditorUtility.SetDirty(mat);
                changed++;
            }
            if (changed > 0) AssetDatabase.SaveAssets();
            return changed + " / " + total + " URP Lit materyalde açıldı" + (changed == 0 && total > 0 ? " (zaten açık)" : "");
        }

        private static void SetBoolProp(SerializedObject so, string prop, bool value, string label, List<string> changes)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p == null || p.boolValue == value) return;
            p.boolValue = value;
            changes.Add(label);
        }

        private static void RaiseBool(SerializedObject so, string prop, string label, List<string> changes)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p == null || p.boolValue) return;
            p.boolValue = true;
            changes.Add(label + " açıldı");
        }

        private static void RaiseFloat(SerializedObject so, string prop, float min, string label, List<string> changes)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p == null || p.floatValue >= min) return;
            changes.Add(label + " " + p.floatValue + " → " + min);
            p.floatValue = min;
        }

        private static void RaiseInt(SerializedObject so, string prop, int min, string label, List<string> changes)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p == null || p.intValue >= min) return;
            changes.Add(label + " " + p.intValue + " → " + min);
            p.intValue = min;
        }

        private static void AddUrp(List<UniversalRenderPipelineAsset> list, RenderPipelineAsset asset)
        {
            if (asset is UniversalRenderPipelineAsset urp && !list.Contains(urp)) list.Add(urp);
        }

        /// <summary>
        /// Sahnedeki kayıtlı hızları yeni dengeye çeker (mutlak değer → tekrar çalıştırmak güvenli): oyuncu seyir ≈ 52 km/h
        /// (14.5 m/s), turbo 25, fren 7.3, alt sınır 5.3; düşman devriye 10.5, saldırı 16 (hepsi eskinin ×0.66'sı).
        /// </summary>
        private static string ApplyFlightSpeeds(Scene scene)
        {
            int players = 0, enemies = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == MissionUnitsName) continue;   // görev uçaklarının hız/dönüş değerleri zorluğa göre kurulur
                foreach (AirfixDogfighter.Flight.AircraftController a in root.GetComponentsInChildren<AirfixDogfighter.Flight.AircraftController>(true))
                {
                    var so = new SerializedObject(a);
                    so.FindProperty("_cruiseSpeed").floatValue = 14.5f;
                    so.FindProperty("_boostSpeed").floatValue = 25f;
                    so.FindProperty("_brakeSpeed").floatValue = 7.3f;
                    so.FindProperty("_minSpeed").floatValue = 5.3f;
                    so.ApplyModifiedProperties();
                    players++;
                }
                foreach (AirfixDogfighter.AI.EnemyFighterAI e in root.GetComponentsInChildren<AirfixDogfighter.AI.EnemyFighterAI>(true))
                {
                    var so = new SerializedObject(e);
                    so.FindProperty("_patrolSpeed").floatValue = 10.5f;
                    so.FindProperty("_attackSpeed").floatValue = 16f;
                    so.FindProperty("_turnRate").floatValue = 65f;   // 85 → 65: daha yumuşak takip, oyuncuya karşı saldırı fırsatı
                    so.ApplyModifiedProperties();
                    enemies++;
                }
            }
            return "oyuncu seyir 14.5 m/s (≈52 km/h), turbo 25, fren 7.3 → " + players + " uçak; düşman devriye 10.5 / saldırı 16 / dönüş 65°/sn → " + enemies + " uçak.";
        }

        // ---------------------------------------------------------------- Banyo: kapısız giriş + sabit boyutlu tavan

        private const string BathroomWing = "Wing_Bathroom";
        private const string BathroomCeilingName = "Airfix_BathroomCeiling";
        private const string BathroomCeilingLightName = "Airfix_BathroomCeilingLight";
        private const float ThresholdRadius = 8f;

        /// <summary>Banyo giriş eşiği: merkez (eşik ortası, zemin kotunda), geçiş ekseni, teğet yarı genişlik, zemin/lento, banyo yönü.</summary>
        private struct BathroomThreshold
        {
            public Vector3 Center;
            public bool AlongX;        // geçiş ekseni X mi (değilse Z)
            public float IntoRoom;     // salondan banyoya geçiş ekseninde işaret (+1 / −1)
            public float RoomFace;     // banyonun salona bakan yüzünün eksen koordinatı (tavan bunu aşmaz)
            public float HalfWidth, Floor, Top;
        }

        /// <summary>
        /// Eşik önce Wing_Bathroom_ExitSeal'den (giriş boşluğu) okunur; okunamazsa silinmeden önceki Wing_Bathroom_DoorHinge kanadının
        /// sınırından (kanat = kapı boşluğu) çıkarılır. İkisi de yoksa false.
        /// </summary>
        private static bool TryGetBathroomThreshold(Scene scene, out BathroomThreshold th, out string info)
        {
            th = default;
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform wing = wingsGo != null ? wingsGo.transform.Find(BathroomWing) : null;
            if (wing == null)
            {
                info = BathroomWing + " yok — giriş adımı atlandı";
                return false;
            }

            if (TryGetEntrance(wing, wingsGo.transform.Find(BathroomWing + "_ExitSeal"), out Entrance e))
            {
                float mansionFace = e.WingFace - e.Sign * (WingSillGap + ReadEntranceGap(wing, out _));
                th = new BathroomThreshold
                {
                    Center = EntrancePoint(e, (mansionFace + e.WingFace) * 0.5f, e.Pass, e.Floor),
                    AlongX = e.AlongX,
                    IntoRoom = e.Sign,
                    RoomFace = e.WingFace,
                    HalfWidth = e.HalfWidth,
                    Floor = e.Floor,
                    Top = e.Top
                };
                info = "eşik ExitSeal'den";
                return true;
            }

            GameObject hinge = FindDeepNamed(scene, BathroomWing + "_DoorHinge");
            if (hinge != null && TryGetRendererBounds(hinge.transform, out Bounds hb))
            {
                bool alongX = hb.size.x < hb.size.z;   // kanadın ince ekseni = geçiş ekseni
                int axis = alongX ? 0 : 2, tan = alongX ? 2 : 0;
                Vector3 roomCenter = TryGetCoreBounds(wing, out Bounds core) ? core.center : wing.position;
                float into = roomCenter[axis] - hb.center[axis] >= 0f ? 1f : -1f;
                th = new BathroomThreshold
                {
                    Center = new Vector3(hb.center.x, hb.min.y, hb.center.z),
                    AlongX = alongX,
                    IntoRoom = into,
                    RoomFace = hb.center[axis] + into * hb.extents[axis],
                    HalfWidth = hb.extents[tan],
                    Floor = hb.min.y,
                    Top = hb.max.y
                };
                info = "eşik kapı kanadından (ExitSeal okunamadı)";
                return true;
            }
            info = "giriş eşiği bulunamadı (ExitSeal ve DoorHinge yok) — giriş adımı atlandı";
            return false;
        }

        private static GameObject FindDeepNamed(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == name) return t.gameObject;
                }
            }
            return null;
        }

        /// <summary>Sahnenin her yerindeki (pasifler dahil) banyo kapısı objelerini (DoorHinge, Gate, GateLeaf) ve anahtarını siler: banyo girişi açık geçiştir.</summary>
        private static string RemoveBathroomDoorAndSwitch(Scene scene)
        {
            string[] names = { BathroomWing + "_DoorHinge", BathroomWing + "_Switch", BathroomWing + "_Gate", BathroomWing + "_GateLeaf" };
            var doomed = new List<GameObject>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (System.Array.IndexOf(names, t.name) < 0) continue;
                    bool inside = false;
                    for (int i = 0; i < doomed.Count && !inside; i++) inside = t.IsChildOf(doomed[i].transform);
                    if (!inside) doomed.Add(t.gameObject);
                }
            }
            if (doomed.Count == 0) return "sahnede yok (zaten silinmiş)";
            var removed = new List<string>();
            foreach (GameObject go in doomed)
            {
                removed.Add(go.name);
                Undo.DestroyObjectImmediate(go);
            }
            return "silindi: " + string.Join(", ", removed);
        }

        /// <summary>
        /// Eşik merkezi etrafında 8 birim yarıçaptaki aktif collider'ları tarar; şu koşulların hepsini sağlayan BoxCollider/MeshCollider'ları
        /// kapatır (enabled = false): görünmez (kendisinde ve alt objelerinde açık Renderer yok), trigger/Rigidbody değil, zeminden yüksek
        /// (üstü zemin + 0.5'ten yukarıda) ve kapı boşluğunu yatayda kesiyor (geçiş hattını, yani boşluğun genişliği × zemin+0.5..lento
        /// kesitini salon–banyo ekseninde 8 birim içinde kesiyor). Wing_Library atlanır; hiçbir obje gizlenmez/silinmez/taşınmaz.
        /// </summary>
        private static string DisableBathroomThresholdBlockers(Scene scene, BathroomThreshold th)
        {
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform library = wingsGo != null ? wingsGo.transform.Find("Wing_Library") : null;
            int axis = th.AlongX ? 0 : 2, tan = th.AlongX ? 2 : 0;

            // Geçiş kesiti: boşluğun genişliği (pervazlardan 0.3 içeride) × zemin+0.5..lento−0.3, eksende ±8
            Vector3 lo = th.Center, hi = th.Center;
            lo[axis] -= ThresholdRadius; hi[axis] += ThresholdRadius;
            lo[tan] -= Mathf.Max(0.5f, th.HalfWidth - 0.3f); hi[tan] += Mathf.Max(0.5f, th.HalfWidth - 0.3f);
            lo.y = th.Floor + 0.5f;
            hi.y = Mathf.Max(lo.y + 1f, th.Top - 0.3f);
            var passage = new Bounds((lo + hi) * 0.5f, hi - lo);
            Vector3 sphereCenter = th.Center + Vector3.up * Mathf.Min(ThresholdRadius * 0.5f, (th.Top - th.Floor) * 0.5f);

            var disabled = new List<string>();
            int visible = 0;
            foreach (Collider c in Physics.OverlapSphere(sphereCenter, ThresholdRadius, ~0, QueryTriggerInteraction.Ignore))
            {
                if (!c.enabled || c.isTrigger || c.attachedRigidbody != null) continue;
                if (!(c is BoxCollider) && !(c is MeshCollider)) continue;
                Transform t = c.transform;
                if ((library != null && t.IsChildOf(library)) || t.name.StartsWith("Wing_Library", System.StringComparison.Ordinal)) continue;

                Bounds b = c.bounds;
                if (b.max.y <= th.Floor + 0.5f) continue;   // zemin / eşik basamağı
                if (!passage.Intersects(b)) continue;       // geçiş hattını kesmiyor (yan duvar, lento üstü vb.)
                if (HasVisibleRenderer(t))
                {
                    visible++;                               // görünür parça: dokunulmaz
                    continue;
                }
                Undo.RecordObject(c, "Disable Bathroom Threshold Blocker");
                c.enabled = false;
                disabled.Add((t.parent != null ? t.parent.name + "/" : "") + t.name + " (" + c.GetType().Name + ")");
            }

            var sb = new System.Text.StringBuilder();
            sb.Append("kapatılan görünmez engel: ").Append(disabled.Count);
            for (int i = 0; i < disabled.Count && i < 10; i++) sb.Append(i == 0 ? " (" : ", ").Append(disabled[i]);
            if (disabled.Count > 0) sb.Append(disabled.Count > 10 ? ", …)" : ")");
            if (visible > 0) sb.Append("; geçişi kesen görünür parça (dokunulmadı): ").Append(visible);
            return sb.ToString();
        }

        private static readonly string[] WallpaperWords = { "wallpaper", "wall_paper", "wall paper", "duvarkagidi", "duvar kağıdı", "paper" };
        private static readonly string[] WallWords = { "wall", "duvar" };

        /// <summary>
        /// Banyo tavanı: Wing_Bathroom içindeki duvar kağıdı mesh'lerinin (adı ya da materyal/doku adı "wallpaper/paper" içeren
        /// dikey parçalar; yoksa adı "wall" içeren dikey parçalar; o da yoksa yüksek-ince-geniş dikey parçalar) en üst Y kotu bulunur.
        /// Alt yüzü tam bu kotta, Wing_Bathroom'un X-Z sınırını örten 0.5 kalın koyu ahşap Cube (Airfix_BathroomCeiling, BoxCollider'lı)
        /// konur. Salona taşmaz: eşik biliniyorsa salona bakan kenar banyonun giriş yüzünde kesilir. Altına (0.3 m) yumuşak, sıcak,
        /// gölgesiz Point Light. Önceki tavan/ışık önce silinir (ölçüme katılmasın); oda taşınmaz, duvar gizlenmez.
        /// </summary>
        private static string PlaceBathroomCeiling(Scene scene, BathroomThreshold? th)
        {
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform wing = wingsGo != null ? wingsGo.transform.Find(BathroomWing) : null;
            if (wing == null) return BathroomWing + " yok — atlandı";

            Transform old;
            while ((old = wing.Find(BathroomCeilingName)) != null) Undo.DestroyObjectImmediate(old.gameObject);
            while ((old = wing.Find(BathroomCeilingLightName)) != null) Undo.DestroyObjectImmediate(old.gameObject);
            if (!TryGetCoreBounds(wing, out Bounds core)) return BathroomWing + " altında görünür mesh yok — atlandı";

            // Y: duvar kağıdı → "wall" adlı dikey parçalar → yüksek-ince-geniş dikey parçalar
            float wallTop = 0f;
            int count = 0;
            string source = null;
            for (int pass = 0; pass < 3 && count == 0; pass++)
            {
                foreach (MeshRenderer r in wing.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled) continue;
                    Bounds rb = r.bounds;
                    float thin = Mathf.Min(rb.size.x, rb.size.z), wide = Mathf.Max(rb.size.x, rb.size.z);
                    if (rb.size.y < 5f || rb.size.y < thin * 2f || wide > MaxCoreExtent) continue;   // dikey parça
                    bool match = pass == 0 ? IsWallpaper(r)
                               : pass == 1 ? NameHas(r.transform, WallWords) && !NameHas(r.transform, FrameExcludeWords)
                               : rb.size.y >= Mathf.Max(15f, core.size.y * 0.4f) && thin <= 3f && wide >= 5f;
                    if (!match) continue;
                    wallTop = count++ == 0 ? rb.max.y : Mathf.Max(wallTop, rb.max.y);
                }
                if (count > 0) source = pass == 0 ? "duvar kağıdı mesh'i" : pass == 1 ? "'wall' adlı dikey parça" : "yüksek dikey parça";
            }
            if (count == 0)
            {
                wallTop = core.max.y;
                source = "duvar bulunamadı → oda sınırının üstü";
            }

            // X-Z: Wing_Bathroom sınırı; salona bakan kenar giriş yüzünde kesilir
            Vector3 min = new Vector3(core.min.x, wallTop, core.min.z);
            Vector3 max = new Vector3(core.max.x, wallTop + 0.5f, core.max.z);
            string clamp = "";
            if (th.HasValue)
            {
                BathroomThreshold t = th.Value;
                int axis = t.AlongX ? 0 : 2;
                if (t.IntoRoom > 0f && min[axis] < t.RoomFace)
                {
                    clamp = "; salon tarafı " + ((t.RoomFace - min[axis]) / ToyScale).ToString("0.00") + " m kırpıldı";
                    min[axis] = t.RoomFace;
                }
                else if (t.IntoRoom < 0f && max[axis] > t.RoomFace)
                {
                    clamp = "; salon tarafı " + ((max[axis] - t.RoomFace) / ToyScale).ToString("0.00") + " m kırpıldı";
                    max[axis] = t.RoomFace;
                }
            }
            if (max.x - min.x < 1f || max.z - min.z < 1f) return "kırpma sonrası tavan alanı kalmadı — konmadı";

            Material wood = Mat("Airfix_ThresholdWood", new Color(0.16f, 0.09f, 0.05f), 0.35f);
            GameObject ceiling = BoxMinMax(wing, BathroomCeilingName, min, max, wood, false, false);   // statik değil: gerçek zamanlı ışıkla aydınlanır
            Undo.RegisterCreatedObjectUndo(ceiling, "Create Bathroom Ceiling");

            var lightGo = new GameObject(BathroomCeilingLightName);
            Undo.RegisterCreatedObjectUndo(lightGo, "Create Bathroom Ceiling Light");
            lightGo.transform.SetParent(wing, true);
            lightGo.transform.position = new Vector3((min.x + max.x) * 0.5f, wallTop - 3f, (min.z + max.z) * 0.5f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.86f, 0.68f);
            light.intensity = 12f;
            light.range = Mathf.Max(40f, Mathf.Max(max.x - min.x, max.z - min.z) * 0.75f);
            light.shadows = LightShadows.None;   // mobil: gölge hesaplamaz
            light.lightmapBakeType = LightmapBakeType.Realtime;

            return ((max.x - min.x) / ToyScale).ToString("0.00") + "×" + ((max.z - min.z) / ToyScale).ToString("0.00") +
                   " m, 0.5 kalın koyu ahşap Cube (BoxCollider), alt yüzü y=" + wallTop.ToString("0.00") + " (" + count + " " + source + " üst kotu)" +
                   clamp + "; altında sıcak Point Light";
        }

        private static bool IsWallpaper(Renderer r)
        {
            if (NameHas(r.transform, WallpaperWords)) return true;
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null) continue;
                if (ContainsAny(m.name.ToLowerInvariant(), WallpaperWords)) return true;
                Texture tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.mainTexture;
                if (tex != null && ContainsAny(tex.name.ToLowerInvariant(), WallpaperWords)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- Perdelerin görünmez çarpışma kutuları

        private static readonly string[] CurtainWords = { "curtain", "perde", "drape" };

        /// <summary>
        /// Sahnedeki perde objelerinin (adında curtain/perde/drape geçen objeler ve alt objeleri) BoxCollider/MeshCollider'larını
        /// kapatır: perdenin görünen kumaşından geniş çarpışma kutusu masaların üstünden geçen uçağı durdurmasın. Perdeler görünür
        /// kalır; Wing_Library içindekiler atlanır. Trigger'lara dokunulmaz.
        /// </summary>
        private static string DisableCurtainColliders(Scene scene)
        {
            GameObject wingsGo = FindSceneRoot(scene, WingsRootName);
            Transform library = wingsGo != null ? wingsGo.transform.Find("Wing_Library") : null;
            var done = new HashSet<Collider>();
            var curtains = new List<string>();
            int skippedLibrary = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!ContainsAny(t.name.ToLowerInvariant(), CurtainWords)) continue;
                    if (library != null && t.IsChildOf(library))
                    {
                        skippedLibrary++;
                        continue;
                    }
                    bool any = false;
                    foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
                    {
                        if (done.Contains(c) || !c.enabled || c.isTrigger || !(c is BoxCollider || c is MeshCollider)) continue;
                        Undo.RecordObject(c, "Disable Curtain Collider");
                        c.enabled = false;
                        done.Add(c);
                        any = true;
                    }
                    if (any) curtains.Add(t.name);
                }
            }
            var sb = new System.Text.StringBuilder();
            sb.Append(done.Count).Append(" collider kapatıldı, ").Append(curtains.Count).Append(" perde objesi");
            for (int i = 0; i < curtains.Count && i < 10; i++) sb.Append(i == 0 ? " (" : ", ").Append(curtains[i]);
            if (curtains.Count > 0) sb.Append(curtains.Count > 10 ? ", …)" : ")");
            if (skippedLibrary > 0) sb.Append("; Wing_Library'deki ").Append(skippedLibrary).Append(" perde objesi atlandı");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- Çalışma odası kapı kulpu

        /// <summary>
        /// Wing_Library_DoorHinge altındaki kapı kanadı mesh objesini (adında "door" geçen, kasa olmayan, en büyük görünür mesh'li
        /// obje; yoksa menteşenin ilk çocuğu) kendi yerel Y ekseninde 180° çevirir (localEulerAngles.y += 180) ve Renderer sınır
        /// merkezini çevirmeden önceki merkeze geri taşır (aynı kasa açıklığında kalır). Menteşe objesi, anahtarın kayıtlı kapalı
        /// duruşu, banyo, duvarlar ve diğer her şey değişmez.
        /// Tekrar çalıştırınca kulp geri dönmesin diye:
        ///  • Kulp parçası adından bulunursa (handle/knob/kulp…) yalnızca menteşe tarafındaysa çevrilir.
        ///  • Bulunamazsa kanat altındaki "Airfix_HandleFlipped" işaretine bakılır; işaret yoksa bir kez çevrilir ve işaret eklenir.
        /// </summary>
        private static string FlipLibraryHandleToFreeEdge(Scene scene)
        {
            Transform hinge = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Wing_Library_DoorHinge") { hinge = t; break; }
                }
                if (hinge != null) break;
            }
            if (hinge == null) return "Wing_Library_DoorHinge yok — atlandı";
            if (hinge.childCount == 0) return "menteşe altında kapı kanadı yok — atlandı";

            // Kanat mesh objesi
            Transform leaf = null;
            float bestVolume = -1f;
            foreach (Transform t in hinge.GetComponentsInChildren<Transform>(false))
            {
                string n = t.name.ToLowerInvariant();
                if (t == hinge || !n.Contains("door") || ContainsAny(n, DoorFrameWords) || ContainsAny(n, HandleWords)) continue;
                if (!TryGetRendererBounds(t, out Bounds tb)) continue;
                float v = tb.size.x * tb.size.y * tb.size.z;
                if (v <= bestVolume) continue;
                bestVolume = v;
                leaf = t;
            }
            if (leaf == null) leaf = hinge.GetChild(0);
            if (!TryGetRendererBounds(leaf, out Bounds before)) return "'" + leaf.name + "' görünür mesh içermiyor — atlandı";

            // Gerekli mi?
            int tan = before.size.x >= before.size.z ? 0 : 2;   // kanadın geniş yatay ekseni
            string why;
            if (TryGetHandleBounds(hinge, out Bounds handle))
            {
                bool atHinge = Mathf.Abs(handle.center[tan] - hinge.position[tan]) < before.extents[tan];
                if (!atHinge) return "kulp ('" + leaf.name + "') zaten serbest kenarda — çevrilmedi";
                why = "kulp menteşe tarafındaydı";
            }
            else
            {
                foreach (Transform t in hinge.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == HandleFlipMarker) return "kulp parçası adından bulunamadı; kanat daha önce çevrilmiş (işaret var) — tekrar çevrilmedi";
                }
                why = "kulp parçası adından bulunamadı, işaret yok → bir kez çevrildi";
            }

            Undo.RecordObject(leaf, "Flip Library Door Leaf");
            Vector3 euler = leaf.localEulerAngles;
            euler.y += 180f;
            leaf.localEulerAngles = euler;
            TryGetRendererBounds(leaf, out Bounds after);
            leaf.position += before.center - after.center;   // aynı kasa merkezine geri oturt

            var marker = new GameObject(HandleFlipMarker) { tag = "EditorOnly" };
            Undo.RegisterCreatedObjectUndo(marker, "Handle Flip Marker");
            marker.transform.SetParent(leaf, false);

            string result = "'" + leaf.name + "' yerel Y'de 180° çevrildi, kasa merkezine geri oturtuldu (" + why + ")";
            if (TryGetHandleBounds(hinge, out Bounds h2))
            {
                bool stillAtHinge = Mathf.Abs(h2.center[tan] - hinge.position[tan]) < before.extents[tan];
                result += stillAtHinge ? "; UYARI: kulp hâlâ menteşe tarafında görünüyor" : "; kulp artık serbest kenarda";
            }
            return result;
        }

        private static GameObject FindSceneRoot(Scene scene, string name)
        {
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == name) return go;
            }
            return null;
        }

        private const string VictorianPrefabFolder = "Assets/Victorian Interiors/Victorian Interiors/Prefabs";

        /// <summary>
        /// Kaynağı silinmiş (Missing Prefab) şişeler — Bottle_7 / Bottle_8 — Console'da hata üretir. Her biri aynı yerel konum /
        /// dönüş / ölçekle, paketteki sağlam bir şişe prefab'ıyla (Bottle_1…6, sırayla) değiştirilir ve kayıp örnek silinir.
        /// Adı "Bottle" içerdiği için BreakableProp açılışta onu yine kırılabilir yapar. Sağlam prefab yoksa yalnızca silinir.
        /// </summary>
        private static string ReplaceMissingBottlePrefabs(Scene scene)
        {
            var missing = new List<GameObject>();
            foreach (GameObject rootGo in scene.GetRootGameObjects())
            {
                foreach (Transform t in rootGo.GetComponentsInChildren<Transform>(true))
                {
                    GameObject go = t.gameObject;
                    if (!PrefabUtility.IsPrefabAssetMissing(go)) continue;
                    if (!PrefabUtility.IsOutermostPrefabInstanceRoot(go) && PrefabUtility.GetPrefabInstanceStatus(go) != PrefabInstanceStatus.MissingAsset) continue;
                    if (go.name.ToLowerInvariant().Contains("bottle")) missing.Add(go);
                }
            }
            if (missing.Count == 0) return "yok";

            var sources = new List<GameObject>();
            if (AssetDatabase.IsValidFolder(VictorianPrefabFolder))
            {
                foreach (string guid in AssetDatabase.FindAssets("Bottle t:Prefab", new[] { VictorianPrefabFolder }))
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                    if (prefab != null) sources.Add(prefab);
                }
            }
            sources.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            var notes = new List<string>();
            for (int i = 0; i < missing.Count; i++)
            {
                GameObject old = missing[i];
                string cleanName = old.name;
                int cut = cleanName.IndexOf(" (Missing", System.StringComparison.Ordinal);
                if (cut > 0) cleanName = cleanName.Substring(0, cut);

                if (sources.Count > 0)
                {
                    GameObject src = sources[i % sources.Count];
                    var fresh = (GameObject)PrefabUtility.InstantiatePrefab(src, scene);
                    Undo.RegisterCreatedObjectUndo(fresh, "Replace Missing Bottle");
                    Transform ft = fresh.transform, ot = old.transform;
                    ft.SetParent(ot.parent, false);
                    ft.localPosition = ot.localPosition;
                    ft.localRotation = ot.localRotation;
                    ft.localScale = ot.localScale;
                    ft.SetSiblingIndex(ot.GetSiblingIndex());
                    fresh.name = cleanName;
                    fresh.isStatic = old.isStatic;
                    notes.Add(cleanName + " → " + src.name);
                }
                else
                {
                    notes.Add(cleanName + " silindi (sağlam şişe prefab'ı bulunamadı)");
                }
                Undo.DestroyObjectImmediate(old);
            }
            return string.Join(", ", notes);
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
            return "PlanePaint eklendi (ana menüde seçilen desen açılışta uygulanır)\n  Uçak modeli: " + EnsurePlayerModel(player, paint);
        }

        /// <summary>
        /// Oyuncu uçağına PlaneModelSelector: açılışta ana menüde seçilen uçağı (Spitfire / Zero / P-38) yükler, prosedürel
        /// maketi gizler, pervaneleri döndürür ve WeaponSystem'in muzzle / roket noktalarını yeni modele taşır.
        /// </summary>
        private static string EnsurePlayerModel(GameObject player, PlanePaint paint)
        {
            var aircraft = player.GetComponent<AirfixDogfighter.Flight.AircraftController>();
            var weapon = player.GetComponent<AirfixDogfighter.Combat.WeaponSystem>();

            var muzzles = new List<Transform>();
            Transform launcher = null;
            if (weapon != null)
            {
                var wso = new SerializedObject(weapon);
                SerializedProperty arr = wso.FindProperty("_muzzles");
                for (int i = 0; arr != null && i < arr.arraySize; i++)
                {
                    if (arr.GetArrayElementAtIndex(i).objectReferenceValue is Transform t) muzzles.Add(t);
                }
                launcher = wso.FindProperty("_rocketLauncher").objectReferenceValue as Transform;
            }

            var hidden = new List<GameObject>();
            Transform visual = player.transform.Find("Visual");
            if (visual != null) hidden.Add(visual.gameObject);
            if (aircraft != null && new SerializedObject(aircraft).FindProperty("_propeller").objectReferenceValue is Transform prop)
            {
                hidden.Add(prop.gameObject);
            }

            var selector = player.GetComponent<PlaneModelSelector>();
            if (selector == null) selector = Undo.AddComponent<PlaneModelSelector>(player);
            else Undo.RecordObject(selector, "Configure Plane Models");
            string info = AircraftModelBuilder.ConfigureImportedModels(selector, hidden.ToArray(), muzzles.ToArray(), launcher, aircraft, paint, true);
            return "PlaneModelSelector (" + muzzles.Count + " muzzle, roket " + (launcher != null ? "var" : "yok") + ") — " + info;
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
