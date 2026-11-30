using AirfixDogfighter.AI;
using AirfixDogfighter.Cameras;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using AirfixDogfighter.Level;
using AirfixDogfighter.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/Villa Sahnesini Kur": 2 katlı, 8 odalı malikâne haritası.
    ///
    /// Alt kat (y 0..36), batıdan doğuya, odalar geniş kapılarla bağlı:
    ///   Sinema Odası (x -150..-90) | Salon (x -90..20) | Mutfak + merdiven holü (x 20..90) | Kiler (x 90..130)
    /// Üst kat (y 38..72):
    ///   Kütüphane (x -150..-60) | Çocuk Odası (x -60..20) | Koridor/galeri + merdiven boşluğu (x 20..60) |
    ///   Çalışma Odası (x 60..130, kuzey) ve Banyo (x 60..130, güney)
    /// Kilerdeki havalandırma ızgarası (Thermal Vent) döşemedeki şafttan çalışma odasına yükselir.
    /// Tüm oda geçişleri ≥ 20 m genişliktedir (uçak kanat açıklığı 3.4 m → ≥ 3×).
    ///
    /// Mimari kabuk (duvar/döşeme/çatı) gölge düşürmez ki güneş içeriyi aydınlatsın; mobilyalar yumuşak gölge düşürür.
    /// Tekrar çalıştırıldığında öncekini silip yeniden kurar (Ctrl+Z ile geri alınır).
    /// </summary>
    public static class VillaSceneBuilder
    {
        private const string Folder = "Assets/_Game/Materials/Villa";

        private const string VillaName = "Villa";
        private const string PlayerName = "PlayerPlane";
        private const string HudName = "GameHUD";
        private const string FxName = "CombatFX";
        private const string EnemiesName = "Enemies";
        private const string GroundUnitsName = "GroundUnits";

        // Ev sınırları (iç yüzler)
        private const float MinX = -150f;
        private const float MaxX = 130f;
        private const float HalfZ = 60f;

        // Kat yükseklikleri (dengeli orta seviye): alt kat 36 m, üst kat 34 m net.
        private const float GroundCeiling = 36f;
        private const float UpperFloor = 38f;
        private const float RoofY = 72f;
        private const float ArchTop = 26f;                       // salon-mutfak kemer açıklığı üst kotu
        private const float GroundDoorTop = 24f;                 // alt kat kapı yüksekliği
        private const float UpperDoorTop = UpperFloor + 26f;     // üst kat kapı üst kotu

        // Oda sınır duvarları (x eksenine dik duvarların merkez çizgileri)
        private const float CinemaWallX = -90f;
        private const float PantryWallX = 90f;
        private const float LibraryWallX = -60f;
        private const float HallWestWallX = 20f;
        private const float HallEastWallX = 61f;
        private const float StudyBathWallZ = -14f;

        // Merdiven boşluğu (üst kat döşemesindeki açıklık): batıda kemer duvarına, kuzeyde dış duvara dayanır.
        private const float StairX0 = 21f;
        private const float StairX1 = 60f;
        private const float StairZ0 = 10f;
        private const float StairZ1 = HalfZ;

        // Kiler havalandırma şaftı (zemin ızgarası + üst kat döşemesindeki açıklık)
        private const float VentX = 110f;
        private const float VentZ = 40f;
        private const float VentHalf = 8f;

        /// <summary>Oyuncak tank ölçeği: ≈ 2.3 × 2.9 m taban, ≈ 1.3 m yükseklik (uçak kanat açıklığı 3.4 m).</summary>
        private const float TankScale = 0.325f;

        /// <summary>Plastik asker ölçeği: ≈ 1.5 m — masa üstünde minyatür figür.</summary>
        private const float SoldierScale = 0.4f;

        /// <summary>Kanepe ve berjerler (≈ %40 küçültülmüş).</summary>
        private const float SeatingScale = 0.6f;
        private const float PlayerMaxHealth = 250f;

        private sealed class Palette
        {
            public Material Wall, Ceiling, Parquet, UpperFloor, Tile, Window;
            public Material CarpetBorder, CarpetField, CarpetMedallion, CarpetCenter;
            public Material Sofa, Cushion, WoodDark, WoodLight, Brick, Stone, Fire, Metal, Dark, Steel, Oak;
            public Material Counter, Cabinet, Fridge;
            public Material Bunk, Mattress, BlanketRed, BlanketBlue, ToyRed, ToyBlue, ToyYellow, LampShade, Bulb, Rail;
            public Material BookRed, BookNavy, BookGreen, BookGold;
            public Material CinemaCarpet, CinemaRiser, CinemaSeat, Screen, JarGlass;
            public Material BathTile, BathTileDark, Porcelain, Mirror, Water;
            public Material TankOlive, TankSand, Soldier;
            public Material Tracer, EnemyTracer, RocketBody, RocketTrail, FxParticle, FxDebris, Smoke;
            public AircraftPalette PlayerPlane, EnemyPlane;
        }

        private static Palette _m;

        [MenuItem("Airfix/Villa Sahnesini Kur")]
        public static void BuildVilla()
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Villa Sahnesini Kur");
            int undoGroup = Undo.GetCurrentGroup();

            RemoveExisting(VillaName);
            RemoveExisting(PlayerName);
            RemoveExisting(HudName);
            RemoveExisting(FxName);
            RemoveExisting(EnemiesName);
            RemoveExisting(GroundUnitsName);
            RemoveExisting("TestRoom");     // eski test sahnesiyle çakışmasın
            RemoveExisting("TestTargets");

            _m = CreatePalette();

            var villa = new GameObject(VillaName);
            Undo.RegisterCreatedObjectUndo(villa, "Create Villa");
            Transform root = villa.transform;

            BuildShell(root);
            // Alt kat
            BuildCinema(root);
            BuildSalon(root);
            BuildKitchen(root);
            BuildPantry(root);
            BuildStairs(root);
            // Üst kat
            BuildLibrary(root);
            BuildChildRoom(root);
            BuildUpperHall(root);
            BuildStudy(root);
            BuildBathroom(root);

            BuildCombatFx();
            AircraftController player = BuildPlayer();
            BuildEnemyPlanes(player);
            BuildGroundUnits(player);
            SetupCamera(player);
            BuildHud(player);

            SetupLighting();
            ConfigureUrpShadows();

            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Selection.activeGameObject = player.gameObject;

            Debug.Log("[Airfix] Malikâne kuruldu (8 oda). WASD = uçuş, Shift = Turbo, Space = Fren, F/Sol Ctrl/Sol Tık = Ateş, R/Sağ Tık = Roket, H = Düzelt. " +
                      "Üst kata: mutfaktaki merdiven boşluğundan uç ya da kilerdeki havalandırma ızgarasının hava akımına gir.");
        }


        // ================================================================ Materyaller

        private static Material M(string name, Color color, float smoothness = 0.25f)
        {
            return GetOrCreateMaterial(Folder, name, color, LitShader, smoothness);
        }

        private static Palette CreatePalette()
        {
            var p = new Palette
            {
                Wall = M("Villa_Wall", new Color(0.86f, 0.82f, 0.74f), 0.1f),
                Ceiling = M("Villa_Ceiling", new Color(0.95f, 0.94f, 0.9f), 0.05f),
                Parquet = M("Villa_Parquet", new Color(0.62f, 0.43f, 0.26f), 0.45f),
                UpperFloor = M("Villa_UpperFloor", new Color(0.7f, 0.55f, 0.38f), 0.4f),
                Tile = M("Villa_KitchenTile", new Color(0.85f, 0.85f, 0.82f), 0.6f),
                Window = GetOrCreateEmissiveMaterial(Folder, "Villa_Window", new Color(0.7f, 0.85f, 1f), 1.2f),

                CarpetBorder = M("Villa_CarpetBorder", new Color(0.55f, 0.12f, 0.1f), 0.05f),
                CarpetField = M("Villa_CarpetField", new Color(0.88f, 0.8f, 0.62f), 0.05f),
                CarpetMedallion = M("Villa_CarpetMedallion", new Color(0.15f, 0.22f, 0.45f), 0.05f),
                CarpetCenter = M("Villa_CarpetCenter", new Color(0.85f, 0.65f, 0.2f), 0.05f),

                Sofa = M("Villa_Sofa", new Color(0.3f, 0.42f, 0.55f), 0.1f),
                Cushion = M("Villa_Cushion", new Color(0.85f, 0.75f, 0.55f), 0.1f),
                WoodDark = M("Villa_WoodDark", new Color(0.35f, 0.22f, 0.12f), 0.35f),
                WoodLight = M("Villa_WoodLight", new Color(0.72f, 0.54f, 0.34f), 0.35f),
                Steel = M("Villa_SteelDark", new Color(0.13f, 0.14f, 0.15f), 0.6f),
                Oak = M("Villa_StairOak", new Color(0.62f, 0.42f, 0.24f), 0.5f),
                Brick = M("Villa_Brick", new Color(0.6f, 0.28f, 0.2f), 0.1f),
                Stone = M("Villa_Stone", new Color(0.55f, 0.55f, 0.52f), 0.2f),
                Fire = GetOrCreateEmissiveMaterial(Folder, "Villa_FireGlow", new Color(1f, 0.45f, 0.1f), 3f),
                Metal = M("Villa_Metal", new Color(0.6f, 0.6f, 0.62f), 0.65f),
                Dark = M("Villa_Dark", new Color(0.12f, 0.12f, 0.12f), 0.3f),

                Counter = M("Villa_Counter", new Color(0.92f, 0.92f, 0.9f), 0.7f),
                Cabinet = M("Villa_Cabinet", new Color(0.45f, 0.55f, 0.4f), 0.3f),
                Fridge = M("Villa_Fridge", new Color(0.92f, 0.93f, 0.95f), 0.75f),

                Bunk = M("Villa_Bunk", new Color(0.85f, 0.55f, 0.3f), 0.3f),
                Mattress = M("Villa_Mattress", new Color(0.92f, 0.92f, 0.96f), 0.05f),
                BlanketRed = M("Villa_BlanketRed", new Color(0.8f, 0.2f, 0.2f), 0.05f),
                BlanketBlue = M("Villa_BlanketBlue", new Color(0.2f, 0.4f, 0.8f), 0.05f),
                ToyRed = M("Villa_ToyRed", new Color(0.9f, 0.15f, 0.12f), 0.5f),
                ToyBlue = M("Villa_ToyBlue", new Color(0.15f, 0.35f, 0.9f), 0.5f),
                ToyYellow = M("Villa_ToyYellow", new Color(0.98f, 0.8f, 0.1f), 0.5f),
                LampShade = M("Villa_LampShade", new Color(0.15f, 0.4f, 0.3f), 0.5f),
                Bulb = GetOrCreateEmissiveMaterial(Folder, "Villa_Bulb", new Color(1f, 0.9f, 0.6f), 4f),
                Rail = M("Villa_Rail", new Color(0.95f, 0.95f, 0.95f), 0.4f),

                BookRed = M("Villa_BookRed", new Color(0.55f, 0.1f, 0.1f), 0.3f),
                BookNavy = M("Villa_BookNavy", new Color(0.1f, 0.15f, 0.35f), 0.3f),
                BookGreen = M("Villa_BookGreen", new Color(0.1f, 0.35f, 0.2f), 0.3f),
                BookGold = M("Villa_BookGold", new Color(0.8f, 0.65f, 0.25f), 0.6f),

                CinemaCarpet = M("Villa_CinemaCarpet", new Color(0.22f, 0.07f, 0.09f), 0.05f),
                CinemaRiser = M("Villa_CinemaRiser", new Color(0.16f, 0.06f, 0.07f), 0.05f),
                CinemaSeat = M("Villa_CinemaSeat", new Color(0.62f, 0.08f, 0.1f), 0.2f),
                Screen = GetOrCreateEmissiveMaterial(Folder, "Villa_CinemaScreen", new Color(0.82f, 0.88f, 1f), 1.6f),
                JarGlass = M("Villa_JarGlass", new Color(0.72f, 0.85f, 0.8f), 0.9f),
                BathTile = M("Villa_BathTile", new Color(0.84f, 0.91f, 0.94f), 0.75f),
                BathTileDark = M("Villa_BathTileDark", new Color(0.52f, 0.68f, 0.76f), 0.75f),
                Porcelain = M("Villa_Porcelain", new Color(0.96f, 0.96f, 0.95f), 0.85f),
                Mirror = GetOrCreateEmissiveMaterial(Folder, "Villa_Mirror", new Color(0.72f, 0.82f, 0.88f), 0.6f),
                Water = M("Villa_Water", new Color(0.35f, 0.62f, 0.85f), 0.95f),

                TankOlive = M("Unit_TankOlive", new Color(0.38f, 0.42f, 0.25f), 0.4f),
                TankSand = M("Unit_TankSand", new Color(0.75f, 0.65f, 0.45f), 0.4f),
                Soldier = M("Unit_SoldierGreen", new Color(0.25f, 0.5f, 0.18f), 0.55f),

                Tracer = GetOrCreateMaterial(Folder, "Fx_Tracer", new Color(1f, 0.78f, 0.25f), UnlitShader),
                EnemyTracer = GetOrCreateMaterial(Folder, "Fx_EnemyTracer", new Color(1f, 0.3f, 0.2f), UnlitShader),
                RocketBody = M("Fx_RocketBody", new Color(0.85f, 0.85f, 0.8f)),
                RocketTrail = GetOrCreateMaterial(Folder, "Fx_RocketTrail", Color.white, ParticleUnlitShader),
                FxParticle = GetOrCreateMaterial(Folder, "Fx_Particle", Color.white, ParticleUnlitShader),
                FxDebris = GetOrCreateMaterial(Folder, "Fx_Debris", Color.white, ParticleLitShader),
                Smoke = GetOrCreateTransparentParticleMaterial(Folder, "Fx_Smoke")
            };

            Material glass = M("Plane_Glass", new Color(0.55f, 0.7f, 0.8f), 0.9f);
            Material planeDark = M("Plane_Dark", new Color(0.1f, 0.1f, 0.1f), 0.3f);
            Material prop = M("Plane_Propeller", new Color(0.08f, 0.08f, 0.08f), 0.3f);
            Material white = M("Plane_White", new Color(0.95f, 0.95f, 0.95f), 0.3f);

            p.PlayerPlane = new AircraftPalette
            {
                Body = M("Plane_PlayerBody", new Color(0.42f, 0.48f, 0.3f), 0.35f),
                Wing = M("Plane_PlayerWing", new Color(0.36f, 0.42f, 0.26f), 0.35f),
                ControlSurface = M("Plane_PlayerControl", new Color(0.3f, 0.35f, 0.22f), 0.3f),
                Accent = M("Plane_PlayerAccent", new Color(0.78f, 0.82f, 0.7f), 0.4f),
                Glass = glass,
                Dark = planeDark,
                Propeller = prop,
                CrossInsignia = false,
                InsigniaOuter = M("Plane_RoundelBlue", new Color(0.12f, 0.2f, 0.45f), 0.3f),
                InsigniaMid = white,
                InsigniaInner = M("Plane_RoundelRed", new Color(0.75f, 0.1f, 0.1f), 0.3f)
            };

            p.EnemyPlane = new AircraftPalette
            {
                Body = M("Plane_EnemyBlack", new Color(0.08f, 0.08f, 0.09f), 0.45f),
                Wing = M("Plane_EnemyWing", new Color(0.12f, 0.12f, 0.13f), 0.45f),
                ControlSurface = M("Plane_EnemyControl", new Color(0.2f, 0.2f, 0.2f), 0.4f),
                Accent = M("Plane_EnemyRed", new Color(0.75f, 0.08f, 0.06f), 0.45f),
                Glass = glass,
                Dark = planeDark,
                Propeller = prop,
                CrossInsignia = true,
                InsigniaOuter = white,
                InsigniaInner = planeDark
            };

            return p;
        }

        // ================================================================ Mimari kabuk

        private static void BuildShell(Transform root)
        {
            Transform shell = Empty(root, "Shell", Vector3.zero);

            // Zemin + oda kaplamaları
            BoxMinMax(shell, "GroundSlab", new Vector3(MinX - 2f, -2f, -HalfZ - 2f), new Vector3(MaxX + 2f, 0f, HalfZ + 2f), _m.Parquet, false);
            BoxMinMax(shell, "CinemaCarpet", new Vector3(MinX, 0f, -HalfZ), new Vector3(CinemaWallX - 1f, 0.1f, HalfZ), _m.CinemaCarpet, false);
            BoxMinMax(shell, "KitchenTiles", new Vector3(21f, 0f, -HalfZ), new Vector3(PantryWallX - 1f, 0.1f, HalfZ), _m.Tile, false);
            BoxMinMax(shell, "PantryTiles", new Vector3(PantryWallX + 1f, 0f, -HalfZ), new Vector3(MaxX, 0.1f, HalfZ), _m.Stone, false);

            // Dış duvarlar + çatı (gölgesiz)
            BoxMinMax(shell, "Wall_North", new Vector3(MinX - 2f, 0f, HalfZ), new Vector3(MaxX + 2f, RoofY + 2f, HalfZ + 2f), _m.Wall, false);
            BoxMinMax(shell, "Wall_South", new Vector3(MinX - 2f, 0f, -HalfZ - 2f), new Vector3(MaxX + 2f, RoofY + 2f, -HalfZ), _m.Wall, false);
            BoxMinMax(shell, "Wall_East", new Vector3(MaxX, 0f, -HalfZ), new Vector3(MaxX + 2f, RoofY + 2f, HalfZ), _m.Wall, false);
            BoxMinMax(shell, "Wall_West", new Vector3(MinX - 2f, 0f, -HalfZ), new Vector3(MinX, RoofY + 2f, HalfZ), _m.Wall, false);
            BoxMinMax(shell, "Roof", new Vector3(MinX - 2f, RoofY, -HalfZ - 2f), new Vector3(MaxX + 2f, RoofY + 2f, HalfZ + 2f), _m.Ceiling, false);

            // Üst kat döşemesi: merdiven boşluğu ve kiler havalandırma şaftı çevresinde parçalar
            float vx0 = VentX - VentHalf, vx1 = VentX + VentHalf, vz0 = VentZ - VentHalf, vz1 = VentZ + VentHalf;
            BoxMinMax(shell, "UpperSlab_West", new Vector3(MinX, GroundCeiling, -HalfZ), new Vector3(StairX0, UpperFloor, HalfZ), _m.UpperFloor, false);
            BoxMinMax(shell, "UpperSlab_Hall", new Vector3(StairX0, GroundCeiling, -HalfZ), new Vector3(StairX1, UpperFloor, StairZ0), _m.UpperFloor, false);
            BoxMinMax(shell, "UpperSlab_East1", new Vector3(StairX1, GroundCeiling, -HalfZ), new Vector3(vx0, UpperFloor, HalfZ), _m.UpperFloor, false);
            BoxMinMax(shell, "UpperSlab_East2", new Vector3(vx1, GroundCeiling, -HalfZ), new Vector3(MaxX, UpperFloor, HalfZ), _m.UpperFloor, false);
            BoxMinMax(shell, "UpperSlab_VentS", new Vector3(vx0, GroundCeiling, -HalfZ), new Vector3(vx1, UpperFloor, vz0), _m.UpperFloor, false);
            BoxMinMax(shell, "UpperSlab_VentN", new Vector3(vx0, GroundCeiling, vz1), new Vector3(vx1, UpperFloor, HalfZ), _m.UpperFloor, false);

            // ---- Alt kat iç duvarları
            WallAlongZ(shell, "Wall_Cinema", CinemaWallX, -HalfZ, HalfZ, 0f, GroundCeiling, new Vector3(-20f, 20f, GroundDoorTop));
            WallAlongZ(shell, "Wall_Pantry", PantryWallX, -HalfZ, HalfZ, 0f, GroundCeiling, new Vector3(6f, 36f, GroundDoorTop));

            // Salon | Mutfak arası açık kemer (x = 20), 44 m geniş
            BoxMinMax(shell, "ArchWall_South", new Vector3(19f, 0f, -HalfZ), new Vector3(21f, GroundCeiling, -22f), _m.Wall, false);
            BoxMinMax(shell, "ArchWall_North", new Vector3(19f, 0f, 22f), new Vector3(21f, GroundCeiling, HalfZ), _m.Wall, false);
            BoxMinMax(shell, "ArchLintel", new Vector3(19f, ArchTop, -22f), new Vector3(21f, GroundCeiling, 22f), _m.Wall, false);
            BoxMinMax(shell, "ArchStep_S1", new Vector3(19f, ArchTop - 3.5f, -22f), new Vector3(21f, ArchTop, -18f), _m.Wall, false);
            BoxMinMax(shell, "ArchStep_S2", new Vector3(19f, ArchTop - 1.5f, -18f), new Vector3(21f, ArchTop, -14.5f), _m.Wall, false);
            BoxMinMax(shell, "ArchStep_N1", new Vector3(19f, ArchTop - 3.5f, 18f), new Vector3(21f, ArchTop, 22f), _m.Wall, false);
            BoxMinMax(shell, "ArchStep_N2", new Vector3(19f, ArchTop - 1.5f, 14.5f), new Vector3(21f, ArchTop, 18f), _m.Wall, false);

            // ---- Üst kat iç duvarları
            WallAlongZ(shell, "Wall_Library", LibraryWallX, -HalfZ, HalfZ, UpperFloor, RoofY, new Vector3(-15f, 15f, UpperDoorTop));
            WallAlongZ(shell, "Wall_HallWest", HallWestWallX, -HalfZ, HalfZ, UpperFloor, RoofY, new Vector3(-50f, -20f, UpperDoorTop));
            WallAlongZ(shell, "Wall_HallEast", HallEastWallX, -HalfZ, HalfZ, UpperFloor, RoofY,
                new Vector3(-50f, -26f, UpperDoorTop), new Vector3(-12f, 8f, UpperDoorTop));
            WallAlongX(shell, "Wall_StudyBath", StudyBathWallZ, HallEastWallX + 1f, MaxX, UpperFloor, RoofY, new Vector3(100f, 124f, UpperDoorTop));

            // Pencereler (ışıklı cam paneller)
            WindowSouth(shell, "Window_Salon1", -60f, 20f, 20f, 16f);
            WindowSouth(shell, "Window_Salon2", -25f, 20f, 20f, 16f);
            WindowNorth(shell, "Window_Kitchen", 75f, 20f, 10f, 12f);
            WindowNorth(shell, "Window_Library", -105f, UpperFloor + 17f, 24f, 16f);
            WindowSouth(shell, "Window_Child", -20f, UpperFloor + 17f, 22f, 16f);
            WindowSouth(shell, "Window_Bath", 116f, UpperFloor + 20f, 14f, 10f);
            Box(shell, "Window_Study", new Vector3(MaxX - 0.15f, UpperFloor + 17f, 30f), new Vector3(0.2f, 14f, 16f), _m.Window, 0f, false, false);
        }

        private static void WindowSouth(Transform parent, string name, float x, float y, float width, float height)
        {
            Box(parent, name, new Vector3(x, y, -HalfZ + 0.15f), new Vector3(width, height, 0.2f), _m.Window, 0f, false, false);
        }

        private static void WindowNorth(Transform parent, string name, float x, float y, float width, float height)
        {
            Box(parent, name, new Vector3(x, y, HalfZ - 0.15f), new Vector3(width, height, 0.2f), _m.Window, 0f, false, false);
        }

        /// <summary>
        /// x = sabit düzleminde, z0..z1 boyunca duvar. doors: (zBaşlangıç, zBitiş, kapı üst kotu), z'ye göre sıralı.
        /// Kapı açıklıklarına koyu ahşap kasa eklenir.
        /// </summary>
        private static void WallAlongZ(Transform parent, string name, float x, float z0, float z1, float y0, float y1, params Vector3[] doors)
        {
            float cursor = z0;
            for (int i = 0; i < doors.Length; i++)
            {
                Vector3 d = doors[i];
                if (d.x > cursor) BoxMinMax(parent, name + "_Seg" + i, new Vector3(x - 1f, y0, cursor), new Vector3(x + 1f, y1, d.x), _m.Wall, false);
                if (d.z < y1) BoxMinMax(parent, name + "_Lintel" + i, new Vector3(x - 1f, d.z, d.x), new Vector3(x + 1f, y1, d.y), _m.Wall, false);

                // Kapı kasası
                BoxMinMax(parent, name + "_JambA" + i, new Vector3(x - 1.3f, y0, d.x - 0.8f), new Vector3(x + 1.3f, d.z, d.x), _m.WoodDark, false);
                BoxMinMax(parent, name + "_JambB" + i, new Vector3(x - 1.3f, y0, d.y), new Vector3(x + 1.3f, d.z, d.y + 0.8f), _m.WoodDark, false);
                BoxMinMax(parent, name + "_Head" + i, new Vector3(x - 1.3f, d.z, d.x - 0.8f), new Vector3(x + 1.3f, d.z + 0.8f, d.y + 0.8f), _m.WoodDark, false);
                cursor = d.y;
            }
            if (z1 > cursor) BoxMinMax(parent, name + "_SegEnd", new Vector3(x - 1f, y0, cursor), new Vector3(x + 1f, y1, z1), _m.Wall, false);
        }

        /// <summary>z = sabit düzleminde, x0..x1 boyunca duvar. doors: (xBaşlangıç, xBitiş, kapı üst kotu).</summary>
        private static void WallAlongX(Transform parent, string name, float z, float x0, float x1, float y0, float y1, params Vector3[] doors)
        {
            float cursor = x0;
            for (int i = 0; i < doors.Length; i++)
            {
                Vector3 d = doors[i];
                if (d.x > cursor) BoxMinMax(parent, name + "_Seg" + i, new Vector3(cursor, y0, z - 1f), new Vector3(d.x, y1, z + 1f), _m.Wall, false);
                if (d.z < y1) BoxMinMax(parent, name + "_Lintel" + i, new Vector3(d.x, d.z, z - 1f), new Vector3(d.y, y1, z + 1f), _m.Wall, false);

                BoxMinMax(parent, name + "_JambA" + i, new Vector3(d.x - 0.8f, y0, z - 1.3f), new Vector3(d.x, d.z, z + 1.3f), _m.WoodDark, false);
                BoxMinMax(parent, name + "_JambB" + i, new Vector3(d.y, y0, z - 1.3f), new Vector3(d.y + 0.8f, d.z, z + 1.3f), _m.WoodDark, false);
                BoxMinMax(parent, name + "_Head" + i, new Vector3(d.x - 0.8f, d.z, z - 1.3f), new Vector3(d.y + 0.8f, d.z + 0.8f, z + 1.3f), _m.WoodDark, false);
                cursor = d.y;
            }
            if (x1 > cursor) BoxMinMax(parent, name + "_SegEnd", new Vector3(cursor, y0, z - 1f), new Vector3(x1, y1, z + 1f), _m.Wall, false);
        }

        // ================================================================ Alt kat: Sinema Odası

        private const float CinemaRowStartX = -122f;
        private const float CinemaRowSpacing = 8f;
        private const float CinemaTierRise = 2f;
        private const int CinemaRows = 4;
        private const float CinemaBackTierTop = (CinemaRows - 1) * CinemaTierRise;
        private const float CinemaBackRowX = CinemaRowStartX + (CinemaRows - 1) * CinemaRowSpacing;

        private static void BuildCinema(Transform root)
        {
            Transform cinema = Empty(root, "CinemaRoom", Vector3.zero);

            // Sahne + dev perde (batı duvarı) + hoparlörler
            BoxMinMax(cinema, "Stage", new Vector3(MinX, 0f, -40f), new Vector3(MinX + 6f, 2f, 40f), _m.WoodDark);
            BoxMinMax(cinema, "Screen_Frame", new Vector3(MinX, 4f, -38f), new Vector3(MinX + 0.8f, 32f, 38f), _m.Dark);
            Box(cinema, "Screen", new Vector3(MinX + 0.95f, 18f, 0f), new Vector3(0.2f, 24f, 70f), _m.Screen, 0f, false, false);
            Box(cinema, "Speaker_S", new Vector3(MinX + 3f, 12f, -46f), new Vector3(5f, 20f, 7f), _m.Dark);
            Box(cinema, "Speaker_N", new Vector3(MinX + 3f, 12f, 46f), new Vector3(5f, 20f, 7f), _m.Dark);

            // Kademeli koltuk sıraları (perdeye bakar: sırt doğuda). Orta koridor z -4..4 boş.
            for (int r = 0; r < CinemaRows; r++)
            {
                float rowX = CinemaRowStartX + r * CinemaRowSpacing;
                float h = r * CinemaTierRise;
                if (r > 0)
                {
                    BoxMinMax(cinema, "Tier_" + r, new Vector3(rowX - CinemaRowSpacing * 0.5f, 0f, -42f),
                        new Vector3(rowX + CinemaRowSpacing * 0.5f, h, 42f), _m.CinemaRiser);
                }

                for (int side = -1; side <= 1; side += 2)
                {
                    for (int j = 0; j < 5; j++)
                    {
                        float z = side * (7f + j * 6.5f);
                        string id = r + "_" + (side < 0 ? "S" : "N") + j;
                        Box(cinema, "Seat_" + id, new Vector3(rowX - 0.5f, h + 2f, z), new Vector3(5f, 4f, 5.4f), _m.CinemaSeat);
                        Box(cinema, "SeatBack_" + id, new Vector3(rowX + 2.4f, h + 5f, z), new Vector3(1.2f, 10f, 5.4f), _m.CinemaSeat);
                    }
                }
            }

            // Duvar aplikleri (ışıklı) + iki sıcak dolgu ışığı
            for (int side = -1; side <= 1; side += 2)
            {
                float z = side * (HalfZ - 0.3f);
                for (int j = 0; j < 3; j++)
                {
                    float x = -140f + j * 20f;
                    string id = (side < 0 ? "S" : "N") + j;
                    Box(cinema, "Sconce_Plate_" + id, new Vector3(x, 22f, z), new Vector3(3f, 4f, 0.4f), _m.WoodDark, 0f, false, false);
                    Box(cinema, "Sconce_Glow_" + id, new Vector3(x, 22.5f, z - side * 0.5f), new Vector3(1.6f, 2.4f, 0.6f), _m.Bulb, 0f, false, false);
                }
                CreatePointLight(cinema, side < 0 ? "CinemaLight_S" : "CinemaLight_N", new Vector3(-120f, 22f, side * (HalfZ - 5f)), new Color(1f, 0.72f, 0.45f), 35f, 3f);
            }
        }

        // ================================================================ Alt kat: Salon

        // Kanepe minderinin üst yüzü ≈ 6.0 m (SeatingScale 0.6); sehpa tablası biraz altında.
        private const float CoffeeTableTop = 5.5f;
        private const float CoffeeTableScale = 0.7f;
        private const float MantelTop = 26f;

        private static void BuildSalon(Transform root)
        {
            Transform salon = Empty(root, "Salon", Vector3.zero);

            // Desenli halı (katmanlı)
            Box(salon, "Carpet_Border", new Vector3(-35f, 0.1f, 0f), new Vector3(60f, 0.2f, 44f), _m.CarpetBorder);
            Box(salon, "Carpet_Field", new Vector3(-35f, 0.125f, 0f), new Vector3(54f, 0.25f, 38f), _m.CarpetField);
            Box(salon, "Carpet_Medallion", new Vector3(-35f, 0.15f, 0f), new Vector3(18f, 0.3f, 18f), _m.CarpetMedallion, 45f);
            Box(salon, "Carpet_Center", new Vector3(-35f, 0.175f, 0f), new Vector3(7f, 0.35f, 7f), _m.CarpetCenter, 45f);
            for (int i = 0; i < 4; i++)
            {
                float x = -35f + (i < 2 ? -20f : 20f);
                float z = (i % 2 == 0) ? -13f : 13f;
                Box(salon, "Carpet_Corner_" + i, new Vector3(x, 0.15f, z), new Vector3(5f, 0.3f, 5f), _m.CarpetMedallion, 45f);
            }

            // Koltuk takımı (güney duvarı)
            float s = SeatingScale;
            Vector3 sofa = new Vector3(-35f, 0f, -52f);
            Box(salon, "Sofa_Base", sofa + new Vector3(0f, 4f, 0f) * s, new Vector3(60f, 8f, 14f) * s, _m.Sofa);
            Box(salon, "Sofa_Back", sofa + new Vector3(0f, 16f, -5f) * s, new Vector3(60f, 16f, 4f) * s, _m.Sofa);
            Box(salon, "Sofa_ArmL", sofa + new Vector3(-32f, 6f, 0f) * s, new Vector3(4f, 12f, 14f) * s, _m.Sofa);
            Box(salon, "Sofa_ArmR", sofa + new Vector3(32f, 6f, 0f) * s, new Vector3(4f, 12f, 14f) * s, _m.Sofa);
            for (int i = 0; i < 3; i++)
            {
                Box(salon, "Sofa_Cushion_" + i, sofa + new Vector3(-20f + i * 20f, 9f, 1.5f) * s, new Vector3(19f, 2f, 10f) * s, _m.Cushion);
            }

            // Berjerler (batı) — sinema kapısının (z -20..20) önünü kapatmasın diye köşelerde
            BuildArmchair(salon, "Armchair_A", new Vector3(-78f, 0f, -38f));
            BuildArmchair(salon, "Armchair_B", new Vector3(-78f, 0f, 38f));

            // Alçak orta sehpa: tabla 18.2 × 9.8 m, yüzey minder hizasının biraz altında.
            const float tableThickness = 1.2f;
            float ct = CoffeeTableScale;
            Box(salon, "CoffeeTable_Top", new Vector3(-35f, CoffeeTableTop - tableThickness * 0.5f, -18f), new Vector3(26f * ct, tableThickness, 14f * ct), _m.WoodDark);
            for (int i = 0; i < 4; i++)
            {
                float x = -35f + ((i & 1) == 0 ? -12f : 12f) * ct;
                float z = -18f + ((i & 2) == 0 ? -6f : 6f) * ct;
                float legHeight = CoffeeTableTop - tableThickness;
                Box(salon, "CoffeeTable_Leg_" + i, new Vector3(x, legHeight * 0.5f, z), new Vector3(1f, legHeight, 1f), _m.WoodDark);
            }

            // Şömine (kuzey duvarı)
            Box(salon, "Fireplace_PillarL", new Vector3(-49f, 9f, 56f), new Vector3(8f, 18f, 8f), _m.Brick);
            Box(salon, "Fireplace_PillarR", new Vector3(-21f, 9f, 56f), new Vector3(8f, 18f, 8f), _m.Brick);
            Box(salon, "Fireplace_Lintel", new Vector3(-35f, 21f, 56f), new Vector3(36f, 6f, 8f), _m.Brick);
            Box(salon, "Fireplace_Mantel", new Vector3(-35f, MantelTop - 1f, 55.5f), new Vector3(42f, 2f, 11f), _m.WoodDark);
            Box(salon, "Fireplace_Chimney", new Vector3(-35f, (MantelTop + GroundCeiling) * 0.5f, 57f), new Vector3(30f, GroundCeiling - MantelTop, 6f), _m.Brick);
            Box(salon, "Fireplace_Back", new Vector3(-35f, 9f, 59.5f), new Vector3(20f, 18f, 1f), _m.Dark);
            Box(salon, "Fireplace_Hearth", new Vector3(-35f, 0.4f, 49f), new Vector3(44f, 0.8f, 6f), _m.Stone);
            Box(salon, "Fireplace_Log1", new Vector3(-37f, 1.2f, 57f), new Vector3(10f, 1.4f, 1.4f), _m.WoodDark, 12f);
            Box(salon, "Fireplace_Log2", new Vector3(-33f, 1.2f, 56.5f), new Vector3(10f, 1.4f, 1.4f), _m.WoodDark, -10f);
            Box(salon, "Fireplace_Fire", new Vector3(-35f, 3f, 57f), new Vector3(12f, 3f, 2.5f), _m.Fire, 0f, false, false);
            CreatePointLight(salon, "FireLight", new Vector3(-35f, 6f, 53f), new Color(1f, 0.55f, 0.2f), 35f, 6f);

            // Dönen tavan vantilatörü (tavandan 5.5 m sarkar)
            Box(salon, "Fan_Rod", new Vector3(-35f, GroundCeiling - 2.75f, 0f), new Vector3(0.8f, 5.5f, 0.8f), _m.Metal);
            var fan = new GameObject("CeilingFan");
            fan.transform.SetParent(salon, false);
            fan.transform.position = new Vector3(-35f, GroundCeiling - 5.5f, 0f);
            var fanBody = fan.AddComponent<Rigidbody>();
            fanBody.isKinematic = true;
            fanBody.useGravity = false;
            var spinner = fan.AddComponent<Spinner>();
            var spinnerSo = new SerializedObject(spinner);
            SetFloat(spinnerSo, "_degreesPerSecond", 70f);
            spinnerSo.ApplyModifiedPropertiesWithoutUndo();

            Box(fan.transform, "Fan_Hub", fan.transform.position, new Vector3(3f, 1.2f, 3f), _m.Metal, 0f, true, true, false);
            for (int i = 0; i < 4; i++)
            {
                float yaw = i * 90f;
                Vector3 offset = Quaternion.Euler(0f, yaw, 0f) * new Vector3(7.5f, -0.2f, 0f);
                Box(fan.transform, "Fan_Blade_" + i, fan.transform.position + offset, new Vector3(11f, 0.3f, 2.6f), _m.WoodLight, yaw, true, true, false);
            }
        }

        private static void BuildArmchair(Transform parent, string name, Vector3 basePosition)
        {
            float s = SeatingScale;
            Box(parent, name + "_Base", basePosition + new Vector3(0f, 4f, 0f) * s, new Vector3(16f, 8f, 16f) * s, _m.Sofa);
            Box(parent, name + "_Back", basePosition + new Vector3(-8f, 10f, 0f) * s, new Vector3(4f, 20f, 16f) * s, _m.Sofa);
            Box(parent, name + "_ArmA", basePosition + new Vector3(0f, 6.5f, -9f) * s, new Vector3(16f, 13f, 3f) * s, _m.Sofa);
            Box(parent, name + "_ArmB", basePosition + new Vector3(0f, 6.5f, 9f) * s, new Vector3(16f, 13f, 3f) * s, _m.Sofa);
            Box(parent, name + "_Cushion", basePosition + new Vector3(1f, 9f, 0f) * s, new Vector3(12f, 2f, 14f) * s, _m.Cushion);
        }

        // ================================================================ Alt kat: Mutfak

        /// <summary>Mutfak adası, yemek masası ve sandalyeler: ilk boyutun %75'i.</summary>
        private const float KitchenFurnitureScale = 0.75f;
        private const float IslandTop = 12.2f * KitchenFurnitureScale;   // ≈ 9.15 m
        private const float DiningTop = 12.6f * KitchenFurnitureScale;   // ≈ 9.45 m

        private static void BuildKitchen(Transform root)
        {
            Transform kitchen = Empty(root, "Kitchen", Vector3.zero);

            // Tezgah + üst dolaplar (kiler duvarı boyunca, kiler kapısının güneyinde)
            Box(kitchen, "Counter_Base", new Vector3(83f, 6f, -26.5f), new Vector3(12f, 12f, 63f), _m.Cabinet);
            Box(kitchen, "Counter_Top", new Vector3(82.5f, 12.5f, -26.5f), new Vector3(13f, 1f, 64f), _m.Counter);
            Box(kitchen, "Counter_Sink", new Vector3(82f, 12.6f, -40f), new Vector3(8f, 1f, 10f), _m.Metal);
            Box(kitchen, "Counter_Stove", new Vector3(82f, 12.6f, -12f), new Vector3(8f, 1f, 12f), _m.Dark);
            Box(kitchen, "UpperCabinets", new Vector3(85f, 22f, -26.5f), new Vector3(6f, 10f, 63f), _m.Cabinet);

            // Dev buzdolabı (kiler kapısının kuzeyinde)
            Box(kitchen, "Fridge", new Vector3(82f, 14f, 46f), new Vector3(14f, 28f, 14f), _m.Fridge);
            Box(kitchen, "Fridge_Seam", new Vector3(74.9f, 19f, 46f), new Vector3(0.3f, 0.4f, 13.6f), _m.Metal, 0f, true, false);
            Box(kitchen, "Fridge_Handle", new Vector3(74.6f, 14f, 41f), new Vector3(0.6f, 8f, 0.8f), _m.Metal, 0f, true, false);

            // Mutfak adası
            float k = KitchenFurnitureScale;
            float islandTopThickness = 1.2f * k;
            Box(kitchen, "Island_Base", new Vector3(62f, (IslandTop - islandTopThickness) * 0.5f, -8f), new Vector3(24f * k, IslandTop - islandTopThickness, 12f * k), _m.Cabinet);
            Box(kitchen, "Island_Top", new Vector3(62f, IslandTop - islandTopThickness * 0.5f, -8f), new Vector3(28f * k, islandTopThickness, 15f * k), _m.Counter);

            // Yemek masası + sandalyeler (altlarından uçuş tünelleri)
            float diningThickness = 1.2f * k;
            Box(kitchen, "Dining_Top", new Vector3(40f, DiningTop - diningThickness * 0.5f, -46f), new Vector3(26f * k, diningThickness, 16f * k), _m.WoodLight);
            for (int i = 0; i < 4; i++)
            {
                float x = 40f + ((i & 1) == 0 ? -11.5f : 11.5f) * k;
                float z = -46f + ((i & 2) == 0 ? -6.5f : 6.5f) * k;
                float legHeight = DiningTop - diningThickness;
                Box(kitchen, "Dining_Leg_" + i, new Vector3(x, legHeight * 0.5f, z), new Vector3(1f * k, legHeight, 1f * k), _m.WoodLight);
            }

            BuildChair(kitchen, "Chair_SW", new Vector3(34f, 0f, -56f), 0f);
            BuildChair(kitchen, "Chair_SE", new Vector3(46f, 0f, -56f), 0f);
            BuildChair(kitchen, "Chair_NW", new Vector3(34f, 0f, -36f), 180f);
            BuildChair(kitchen, "Chair_NE", new Vector3(46f, 0f, -36f), 180f);
        }

        /// <summary>Sandalye (KitchenFurnitureScale ile): oturak ≈ 5.25 m, bacaklar arası ≈ 5.1 m — uçak altından geçebilir.</summary>
        private static void BuildChair(Transform parent, string name, Vector3 basePosition, float yaw)
        {
            var chair = new GameObject(name).transform;
            chair.SetParent(parent, false);
            chair.SetPositionAndRotation(basePosition, Quaternion.Euler(0f, yaw, 0f));
            chair.localScale = Vector3.one * KitchenFurnitureScale;

            LocalBox(chair, "Seat", new Vector3(0f, 7f, 0f), new Vector3(8f, 1f, 8f), _m.WoodLight);
            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? -3.4f : 3.4f;
                float z = (i & 2) == 0 ? -3.4f : 3.4f;
                LocalBox(chair, "Leg_" + i, new Vector3(x, 3.25f, z), new Vector3(0.8f, 6.5f, 0.8f), _m.WoodLight);
            }
            LocalBox(chair, "Back", new Vector3(0f, 12.5f, -3.6f), new Vector3(8f, 10f, 0.8f), _m.WoodLight);
        }

        // ================================================================ Alt kat: Kiler

        private static void BuildPantry(Transform root)
        {
            Transform pantry = Empty(root, "Pantry", Vector3.zero);

            // Çok katlı erzak rafları (duvarlar boyunca; kapı z 6..36 ve şaft önü boş)
            PantryRack(pantry, "Rack_EastA", new Vector3(MaxX - 3.5f, 0f, -35f), 42f, 7f, 30f, 4, true, 0);
            PantryRack(pantry, "Rack_EastB", new Vector3(MaxX - 3.5f, 0f, 8f), 30f, 7f, 30f, 4, true, 1);
            PantryRack(pantry, "Rack_South", new Vector3(107f, 0f, -HalfZ + 3.5f), 26f, 7f, 30f, 4, false, 2);
            PantryRack(pantry, "Rack_North", new Vector3(107f, 0f, HalfZ - 3.5f), 26f, 7f, 30f, 4, false, 0);

            // Dev erzak prop'ları (çarpışmalı)
            Prop(pantry, PrimitiveType.Cylinder, "GiantJar", new Vector3(102f, 8f, -30f), new Vector3(12f, 8f, 12f), _m.JarGlass, true);
            Prop(pantry, PrimitiveType.Cylinder, "GiantJar_Lid", new Vector3(102f, 16.5f, -30f), new Vector3(12.6f, 0.5f, 12.6f), _m.ToyRed, true);
            Prop(pantry, PrimitiveType.Cylinder, "GiantCan", new Vector3(115f, 6.5f, -31f), new Vector3(9f, 6.5f, 9f), _m.Metal, true);
            Prop(pantry, PrimitiveType.Cylinder, "GiantCan_Label", new Vector3(115f, 6.5f, -31f), new Vector3(9.15f, 3f, 9.15f), _m.ToyBlue, false);
            Box(pantry, "GiantCerealBox", new Vector3(108f, 10f, -45f), new Vector3(12f, 20f, 4.5f), _m.ToyYellow, 12f);
            Box(pantry, "GiantCerealBox_Band", new Vector3(108f, 13f, -45f), new Vector3(12.1f, 4f, 4.6f), _m.ToyRed, 12f, false, false);

            // Havalandırma ızgarası
            Vector3 ventCenter = new Vector3(VentX, 0f, VentZ);
            float size = VentHalf * 2f;
            Box(pantry, "Vent_Plate", ventCenter + new Vector3(0f, 0.2f, 0f), new Vector3(size, 0.2f, size), _m.Dark);
            for (int i = 0; i < 7; i++)
            {
                Box(pantry, "Vent_Bar_" + i, ventCenter + new Vector3(-7f + i * (14f / 6f), 0.5f, 0f), new Vector3(0.6f, 0.5f, size), _m.Metal, 0f, true, false);
            }
            Box(pantry, "Vent_FrameA", ventCenter + new Vector3(0f, 0.5f, -VentHalf), new Vector3(size + 0.6f, 0.6f, 0.6f), _m.Metal, 0f, true, false);
            Box(pantry, "Vent_FrameB", ventCenter + new Vector3(0f, 0.5f, VentHalf), new Vector3(size + 0.6f, 0.6f, 0.6f), _m.Metal, 0f, true, false);

            // Hava akımı: zeminden, döşemedeki şaftı geçip üst kat döşemesinin 12 m üzerine kadar
            float updraftHeight = UpperFloor + 12f;
            var updraft = new GameObject("Updraft");
            updraft.transform.SetParent(pantry, false);
            updraft.transform.position = ventCenter + new Vector3(0f, updraftHeight * 0.5f, 0f);
            var trigger = updraft.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(size, updraftHeight, size);
            var vent = updraft.AddComponent<ThermalVent>();
            var ventSo = new SerializedObject(vent);
            SetObject(ventSo, "_streakMaterial", _m.Smoke);
            ventSo.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Çelik dikmeli, ahşap tablalı erzak rafı; her katta kavanoz / konserve / kutu prop'ları.
        /// baseCenter tabanın ortası; alongZ ise uzun kenar z ekseni boyuncadır.
        /// </summary>
        private static void PantryRack(Transform parent, string name, Vector3 baseCenter, float length, float depth, float height, int levels, bool alongZ, int seed)
        {
            Transform rack = Empty(parent, name, Vector3.zero);
            Vector3 along = alongZ ? Vector3.forward : Vector3.right;
            Vector3 across = alongZ ? Vector3.right : Vector3.forward;
            Vector3 boardSize = alongZ ? new Vector3(depth, 0.6f, length) : new Vector3(length, 0.6f, depth);

            for (int i = 0; i < 4; i++)
            {
                float a = (i & 1) == 0 ? -1f : 1f;
                float b = (i & 2) == 0 ? -1f : 1f;
                Vector3 p = baseCenter + along * (a * (length * 0.5f - 0.4f)) + across * (b * (depth * 0.5f - 0.4f)) + Vector3.up * (height * 0.5f);
                Box(rack, "Post_" + i, p, new Vector3(0.6f, height, 0.6f), _m.Steel);
            }

            Material[] labels = { _m.ToyRed, _m.ToyBlue, _m.ToyYellow };
            float spacing = height / levels;
            int count = Mathf.FloorToInt(length / 7f);
            for (int i = 0; i <= levels; i++)
            {
                float boardY = Mathf.Min(i * spacing + 0.3f, height - 0.3f);
                Box(rack, "Board_" + i, baseCenter + Vector3.up * boardY, boardSize, _m.WoodLight);
                if (i == levels) continue;

                float h = spacing * 0.62f;
                for (int j = 0; j < count; j++)
                {
                    float t = -length * 0.5f + 3.5f + j * 7f;
                    Vector3 p = baseCenter + along * t + Vector3.up * (boardY + 0.3f);
                    string id = i + "_" + j;
                    Material label = labels[(i + j + seed) % labels.Length];
                    switch ((i * 2 + j + seed) % 3)
                    {
                        case 0: // kavanoz + kapak
                            Prop(rack, PrimitiveType.Cylinder, "Jar_" + id, p + Vector3.up * (h * 0.5f), new Vector3(3.6f, h * 0.5f, 3.6f), _m.JarGlass, false);
                            Prop(rack, PrimitiveType.Cylinder, "JarLid_" + id, p + Vector3.up * (h + 0.3f), new Vector3(3.8f, 0.3f, 3.8f), label, false);
                            break;
                        case 1: // konserve + etiket
                            Prop(rack, PrimitiveType.Cylinder, "Can_" + id, p + Vector3.up * (h * 0.4f), new Vector3(3f, h * 0.4f, 3f), _m.Metal, false);
                            Prop(rack, PrimitiveType.Cylinder, "CanLabel_" + id, p + Vector3.up * (h * 0.4f), new Vector3(3.05f, h * 0.2f, 3.05f), label, false);
                            break;
                        default: // erzak kutusu
                            Box(rack, "Pack_" + id, p + Vector3.up * (h * 0.45f), alongZ ? new Vector3(2.2f, h * 0.9f, 4.5f) : new Vector3(4.5f, h * 0.9f, 2.2f), label, 0f, true, false);
                            break;
                    }
                }
            }
        }

        /// <summary>Dünya konumunda statik primitive; collider isteğe bağlı (silindir → CapsuleCollider).</summary>
        private static GameObject Prop(Transform parent, PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material, bool collider)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.transform.localScale = scale;
            go.isStatic = true;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        // ================================================================ Merdiven (mutfak holü → üst kat koridoru)

        private static void BuildStairs(Transform root)
        {
            Transform stairs = Empty(root, "Stairwell", Vector3.zero);
            BuildOpenStaircase(stairs);
        }

        // L tipi villa merdiveni — iki kenarı duvara yaslı:
        //  1. kol kuzey dış duvarı boyunca (z 51.5..60) doğudan (x=60, y=0) batıya köşe sahanlığına çıkar;
        //  köşe sahanlığı kuzey duvarı + kemer duvarına (x=21) oturur (dikme yok);
        //  2. kol kemer duvarı boyunca (x 21..29.5) güneye, üst kat döşemesinin kenarına (z=10, y=UpperFloor) varır.
        private const float StairWidth = 8.5f;
        private const float FlightAInnerZ = HalfZ - StairWidth;       // 51.5 — 1. kolun açık (iç) kenarı
        private const float FlightBInnerX = StairX0 + StairWidth;     // 29.5 — 2. kolun açık (iç) kenarı
        private const int FlightASteps = 13;
        private const int FlightBSteps = 17;
        private const float StairRise = UpperFloor / (FlightASteps + FlightBSteps);
        private const float LandingY = StairRise * FlightASteps;       // ≈ 16.5 m

        private const float TreadThickness = 1f;      // kalın masif ahşap basamak
        private const float StringerWidth = 0.6f;
        private const float StringerDepth = 1.4f;
        private const float StringerInset = 1.8f;     // kirişler basamağın altından, kenardan içeride geçer
        private const float HandrailHeight = 3.6f;

        /// <summary>
        /// Modern villa merdiveni: kalın masif ahşap basamaklar (rıhtsız, aralar açık), basamakların altından geçen
        /// koyu çelik çift taşıyıcı kiriş, her basamakta ince çelik dikme ve üstte kesintisiz kalın ahşap küpeşte.
        /// Sahanlık duvarlara yaslıdır; altında destek dikmesi yoktur.
        /// </summary>
        private static void BuildOpenStaircase(Transform parent)
        {
            Transform stair = Empty(parent, "ModernStaircase", Vector3.zero);
            float zMid = (FlightAInnerZ + HalfZ) * 0.5f;
            float xMid = (StairX0 + FlightBInnerX) * 0.5f;
            float hr = StairRise * 0.5f + HandrailHeight;   // küpeşte: basamak ortası üst yüzünden yükseklik

            // ---- 1. kol: x=60 → x=29.5 (batıya), kuzey duvarına yaslı
            float runA = (StairX1 - FlightBInnerX) / FlightASteps;
            Transform flightA = Empty(stair, "FlightA", Vector3.zero);
            for (int i = 0; i < FlightASteps; i++)
            {
                float top = StairRise * (i + 1);
                float x = StairX1 - runA * (i + 0.5f);
                Box(flightA, "Tread_" + i, new Vector3(x, top - TreadThickness * 0.5f, zMid),
                    new Vector3(runA + 0.25f, TreadThickness, StairWidth - 0.1f), _m.Oak);
                // Dikme: açık kenarda her basamakta bir
                Box(flightA, "Baluster_" + i, new Vector3(x, top + HandrailHeight * 0.5f, FlightAInnerZ + 0.3f),
                    new Vector3(0.15f, HandrailHeight, 0.15f), _m.Steel, 0f, true, false);
            }
            float stringerDrop = -TreadThickness - StringerDepth * 0.5f;
            for (int side = 0; side < 2; side++)
            {
                float z = side == 0 ? FlightAInnerZ + StringerInset : HalfZ - StringerInset;
                Beam(flightA, "Stringer_" + side,
                    new Vector3(StairX1, StairRise * 0.5f + stringerDrop, z),
                    new Vector3(FlightBInnerX, LandingY + StairRise * 0.5f + stringerDrop, z),
                    StringerWidth, StringerDepth, _m.Steel);
            }

            // ---- Köşe sahanlığı: kuzey duvarı + kemer duvarına yaslı, dikmesiz
            const float landingThickness = 1.2f;
            BoxMinMax(stair, "Landing", new Vector3(StairX0, LandingY - landingThickness, FlightAInnerZ),
                new Vector3(FlightBInnerX, LandingY, HalfZ - 0.05f), _m.Oak);
            BoxMinMax(stair, "Landing_SteelFascia", new Vector3(StairX0, LandingY - landingThickness - 0.6f, FlightAInnerZ - 0.3f),
                new Vector3(FlightBInnerX + 0.3f, LandingY - landingThickness + 0.2f, FlightAInnerZ), _m.Steel);

            // ---- 2. kol: z=51.5 → z=10 (güneye), kemer duvarına yaslı
            float runB = (FlightAInnerZ - StairZ0) / FlightBSteps;
            Transform flightB = Empty(stair, "FlightB", Vector3.zero);
            for (int i = 0; i < FlightBSteps; i++)
            {
                float top = LandingY + StairRise * (i + 1);
                float z = FlightAInnerZ - runB * (i + 0.5f);
                Box(flightB, "Tread_" + i, new Vector3(xMid, top - TreadThickness * 0.5f, z),
                    new Vector3(StairWidth - 0.1f, TreadThickness, runB + 0.25f), _m.Oak);
                Box(flightB, "Baluster_" + i, new Vector3(FlightBInnerX - 0.3f, top + HandrailHeight * 0.5f, z),
                    new Vector3(0.15f, HandrailHeight, 0.15f), _m.Steel, 0f, true, false);
            }
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? StairX0 + StringerInset : FlightBInnerX - StringerInset;
                Beam(flightB, "Stringer_" + side,
                    new Vector3(x, LandingY + StairRise * 0.5f + stringerDrop, FlightAInnerZ),
                    new Vector3(x, UpperFloor + StairRise * 0.5f + stringerDrop, StairZ0),
                    StringerWidth, StringerDepth, _m.Steel);
            }

            // ---- Kesintisiz kalın ahşap küpeşte: dip → köşe → üst kat
            Vector3 railBottom = new Vector3(StairX1, hr, FlightAInnerZ + 0.3f);
            Vector3 railCorner = new Vector3(FlightBInnerX - 0.3f, LandingY + hr, FlightAInnerZ + 0.3f);
            Vector3 railTop = new Vector3(FlightBInnerX - 0.3f, UpperFloor + hr, StairZ0);
            Beam(stair, "Handrail_A", railBottom, railCorner, 0.6f, 0.45f, _m.WoodDark);
            Beam(stair, "Handrail_B", railCorner, railTop, 0.6f, 0.45f, _m.WoodDark);

            // Başlangıç, köşe ve varış babaları (newel post)
            Box(stair, "Newel_Bottom", new Vector3(railBottom.x, railBottom.y * 0.5f, railBottom.z), new Vector3(0.7f, railBottom.y, 0.7f), _m.WoodDark);
            Box(stair, "Newel_Corner", new Vector3(railCorner.x, (LandingY + railCorner.y) * 0.5f, railCorner.z),
                new Vector3(0.7f, railCorner.y - LandingY, 0.7f), _m.WoodDark);
            Box(stair, "Newel_Top", new Vector3(railTop.x, (UpperFloor + railTop.y) * 0.5f, railTop.z + 0.35f),
                new Vector3(0.7f, railTop.y - UpperFloor, 0.7f), _m.WoodDark);
        }

        /// <summary>İki nokta arasında eğimli kiriş (kutu): genişlik X, yükseklik Y, boy Z.</summary>
        private static void Beam(Transform parent, string name, Vector3 from, Vector3 to, float width, float height, Material material)
        {
            Vector3 delta = to - from;
            GameObject beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
            beam.name = name;
            beam.transform.SetParent(parent, false);
            beam.transform.SetPositionAndRotation((from + to) * 0.5f, Quaternion.LookRotation(delta.normalized, Vector3.up));
            beam.transform.localScale = new Vector3(width, height, delta.magnitude);
            beam.isStatic = true;
            beam.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        // ================================================================ Üst kat: Kütüphane

        private const float StackHeight = 26f;
        private const float StackTop = UpperFloor + StackHeight + 0.6f;   // kitaplık bloğu kapak üst yüzü
        private const float ReadingTableTop = UpperFloor + 10f;

        /// <summary>Serbest duran çift yüzlü kitaplık blokları; aralarındaki koridorlar ≥ 14 m (uçuşa açık).</summary>
        private static readonly float[] LibraryStackX = { -128f, -104f };

        private static void BuildLibrary(Transform root)
        {
            Transform library = Empty(root, "Library", Vector3.zero);
            float f = UpperFloor;

            // Dev kitaplık blokları: her sütunda kuzey ve güney blok, ortada z -15..15 ana koridor
            for (int c = 0; c < LibraryStackX.Length; c++)
            {
                float cx = LibraryStackX[c];
                for (int seg = -1; seg <= 1; seg += 2)
                {
                    float zc = seg * 35f;
                    string name = "Stack_" + c + (seg < 0 ? "S" : "N");
                    Bookshelf(library, name + "_W", new Vector3(cx - 1.5f, f, zc), 90f, 40f, StackHeight, 3f, 5);
                    Bookshelf(library, name + "_E", new Vector3(cx + 1.5f, f, zc), -90f, 40f, StackHeight, 3f, 5);
                    Box(library, name + "_Cap", new Vector3(cx, f + StackHeight + 0.3f, zc), new Vector3(6.6f, 0.6f, 40.6f), _m.WoodDark);
                }
            }

            // Batı duvarı kitaplıkları
            Bookshelf(library, "WallShelf_N", new Vector3(MinX + 2.5f, f, 30f), -90f, 36f, StackHeight, 5f, 5);
            Bookshelf(library, "WallShelf_S", new Vector3(MinX + 2.5f, f, -30f), -90f, 36f, StackHeight, 5f, 5);

            // Orta okuma alanı: halı, okuma masası, iki sandalye, okuma lambası
            Box(library, "ReadingRug", new Vector3(-82f, f + 0.05f, 30f), new Vector3(34f, 0.1f, 26f), _m.CarpetMedallion);
            Box(library, "ReadingTable_Top", new Vector3(-82f, ReadingTableTop - 0.75f, 30f), new Vector3(24f, 1.5f, 14f), _m.WoodDark);
            for (int i = 0; i < 4; i++)
            {
                float x = -82f + ((i & 1) == 0 ? -10.5f : 10.5f);
                float z = 30f + ((i & 2) == 0 ? -5.5f : 5.5f);
                float legHeight = ReadingTableTop - f - 1.5f;
                Box(library, "ReadingTable_Leg_" + i, new Vector3(x, f + legHeight * 0.5f, z), new Vector3(1.2f, legHeight, 1.2f), _m.WoodDark);
            }
            BuildChair(library, "ReadingChair_S", new Vector3(-82f, f, 19f), 0f);
            BuildChair(library, "ReadingChair_N", new Vector3(-82f, f, 41f), 180f);

            Box(library, "ReadingLamp_Base", new Vector3(-74f, ReadingTableTop + 0.25f, 33f), new Vector3(2.4f, 0.5f, 2.4f), _m.Dark);
            Box(library, "ReadingLamp_Stem", new Vector3(-74f, ReadingTableTop + 3f, 33f), new Vector3(0.4f, 5f, 0.4f), _m.Metal, 0f, true, false);
            Box(library, "ReadingLamp_Shade", new Vector3(-74f, ReadingTableTop + 5.6f, 33f), new Vector3(3.6f, 1.6f, 3.6f), _m.LampShade, 0f, true, false);
            Box(library, "ReadingLamp_Bulb", new Vector3(-74f, ReadingTableTop + 4.6f, 33f), new Vector3(1f, 1f, 1f), _m.Bulb, 0f, false, false);
            Box(library, "OpenBook", new Vector3(-86f, ReadingTableTop + 0.2f, 29f), new Vector3(5f, 0.4f, 3.5f), _m.Mattress, 8f);
            Box(library, "BookPile_1", new Vector3(-90f, ReadingTableTop + 0.6f, 33f), new Vector3(4f, 1.2f, 3f), _m.BookRed, -6f);
            Box(library, "BookPile_2", new Vector3(-90f, ReadingTableTop + 1.8f, 33f), new Vector3(3.6f, 1.2f, 2.8f), _m.BookNavy, 10f);
        }

        // ================================================================ Üst kat: Çocuk Odası

        private static void BuildChildRoom(Transform root)
        {
            Transform room = Empty(root, "ChildRoom", Vector3.zero);
            float f = UpperFloor;

            // Ranza (kuzey duvarı) — katlar arası 7 m tünel
            Vector3 bunkCenter = new Vector3(-30f, f, 50f);
            for (int i = 0; i < 4; i++)
            {
                float x = bunkCenter.x + ((i & 1) == 0 ? -17.5f : 17.5f);
                float z = bunkCenter.z + ((i & 2) == 0 ? -7.5f : 7.5f);
                Box(room, "Bunk_Post_" + i, new Vector3(x, f + 13f, z), new Vector3(1.5f, 26f, 1.5f), _m.Bunk);
            }
            Box(room, "Bunk_LowerFrame", bunkCenter + new Vector3(0f, 6f, 0f), new Vector3(36f, 2f, 16f), _m.Bunk);
            Box(room, "Bunk_LowerMattress", bunkCenter + new Vector3(0f, 8.5f, 0f), new Vector3(34f, 3f, 14f), _m.Mattress);
            Box(room, "Bunk_LowerBlanket", bunkCenter + new Vector3(4f, 10.1f, 0f), new Vector3(24f, 0.4f, 14.2f), _m.BlanketBlue);
            Box(room, "Bunk_UpperFrame", bunkCenter + new Vector3(0f, 17f, 0f), new Vector3(36f, 2f, 16f), _m.Bunk);
            Box(room, "Bunk_UpperMattress", bunkCenter + new Vector3(0f, 19.5f, 0f), new Vector3(34f, 3f, 14f), _m.Mattress);
            Box(room, "Bunk_UpperBlanket", bunkCenter + new Vector3(4f, 21.1f, 0f), new Vector3(24f, 0.4f, 14.2f), _m.BlanketRed);
            Box(room, "Bunk_SafetyRail", bunkCenter + new Vector3(0f, 23f, -7.5f), new Vector3(36f, 2f, 0.8f), _m.Bunk);
            for (int i = 0; i < 2; i++)
            {
                Box(room, "Bunk_LadderRail_" + i, new Vector3(bunkCenter.x + 14f + i * 4f, f + 11f, 41.8f), new Vector3(0.6f, 22f, 0.6f), _m.Bunk);
            }
            for (int i = 0; i < 5; i++)
            {
                Box(room, "Bunk_Rung_" + i, new Vector3(bunkCenter.x + 16f, f + 3f + i * 4f, 41.8f), new Vector3(4f, 0.5f, 0.5f), _m.Bunk, 0f, true, false);
            }

            // Oyuncak kutuları (güney duvarı)
            Box(room, "ToyBox_Red", new Vector3(-8f, f + 4.5f, -50f), new Vector3(12f, 9f, 10f), _m.ToyRed, 10f);
            Box(room, "ToyBox_Blue", new Vector3(-28f, f + 4f, -52f), new Vector3(10f, 8f, 10f), _m.ToyBlue, -8f);
            Box(room, "ToyBox_Yellow", new Vector3(-48f, f + 5f, -45f), new Vector3(14f, 10f, 12f), _m.ToyYellow, 20f);

            // Oyun alanı: renkli oyun matı, yapı bloğu kuleleri, top
            Vector3 mat = new Vector3(-25f, f, -12f);
            Box(room, "PlayMat", mat + new Vector3(0f, 0.05f, 0f), new Vector3(32f, 0.1f, 26f), _m.ToyBlue);
            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? -8f : 8f;
                float z = (i & 2) == 0 ? -6.5f : 6.5f;
                Box(room, "PlayMat_Square_" + i, mat + new Vector3(x, 0.13f, z), new Vector3(14f, 0.06f, 11f), (i == 0 || i == 3) ? _m.ToyYellow : _m.ToyRed, 0f, false, false);
            }
            Material[] blocks = { _m.ToyRed, _m.ToyBlue, _m.ToyYellow };
            for (int i = 0; i < 4; i++)
            {
                Box(room, "BlockTowerA_" + i, mat + new Vector3(7f, 1.6f + i * 3f, 4f), new Vector3(3f, 3f, 3f), blocks[i % 3], i * 17f);
            }
            for (int i = 0; i < 2; i++)
            {
                Box(room, "BlockTowerB_" + i, mat + new Vector3(-8f, 1.6f + i * 3f, -5f), new Vector3(3f, 3f, 3f), blocks[(i + 1) % 3], i * -25f);
            }
            Prop(room, PrimitiveType.Sphere, "ToyBall", mat + new Vector3(-10f, 3f, 8f), new Vector3(6f, 6f, 6f), _m.ToyRed, true);

            // Kitaplık (kütüphane duvarının doğu yüzü, kapının kuzeyinde)
            Bookshelf(room, "ChildShelf", new Vector3(LibraryWallX + 3.5f, f, 30f), -90f, 20f, 24f, 5f, 4);
        }

        // ================================================================ Üst kat: Koridor / galeri

        private static readonly Vector3 SoldierRailSouth = new Vector3(40f, UpperFloor, 8.5f);

        private static void BuildUpperHall(Transform root)
        {
            Transform hall = Empty(root, "UpperHall", Vector3.zero);
            float f = UpperFloor;

            // Koridor halısı
            BoxMinMax(hall, "Hall_Runner", new Vector3(32f, f, -56f), new Vector3(50f, f + 0.08f, 2f), _m.CarpetBorder);
            BoxMinMax(hall, "Hall_RunnerField", new Vector3(33.5f, f + 0.08f, -54.5f), new Vector3(48.5f, f + 0.12f, 0.5f), _m.CarpetField, false);

            // Merdiven boşluğu korkuluğu: askerin durduğu yerde ve merdivenin varış ağzında boşluk
            Railing(hall, "Rail_Stairwell", new Vector3(StairX0, 0f, StairZ0 - 0.4f), new Vector3(StairX1, 0f, StairZ0 - 0.4f),
                new[] { new Vector2(SoldierRailSouth.x - StairX0, 2.5f), new Vector2(StairWidth * 0.5f, StairWidth * 0.5f + 0.5f) });
        }

        // ================================================================ Üst kat: Çalışma Odası

        private const float DeskTop = UpperFloor + 12.75f;

        private static void BuildStudy(Transform root)
        {
            Transform study = Empty(root, "Study", Vector3.zero);
            float f = UpperFloor;

            // Çalışma masası
            Vector3 desk = new Vector3(85f, f, 22f);
            Box(study, "Desk_Top", new Vector3(desk.x, DeskTop - 0.75f, desk.z), new Vector3(28f, 1.5f, 16f), _m.WoodDark);
            for (int i = 0; i < 4; i++)
            {
                float x = desk.x + ((i & 1) == 0 ? -12.5f : 12.5f);
                float z = desk.z + ((i & 2) == 0 ? -6.5f : 6.5f);
                Box(study, "Desk_Leg_" + i, new Vector3(x, f + (DeskTop - f - 1.5f) * 0.5f, z), new Vector3(1.2f, DeskTop - f - 1.5f, 1.2f), _m.WoodDark);
            }
            BuildChair(study, "DeskChair", new Vector3(85f, f, 8f), 0f);

            // Işıklı masa lambası
            Vector3 lampBase = new Vector3(95f, DeskTop, 17f);
            Box(study, "Lamp_Base", lampBase + new Vector3(0f, 0.25f, 0f), new Vector3(3f, 0.5f, 3f), _m.Dark);
            Transform arm = Box(study, "Lamp_Arm", lampBase + new Vector3(-1f, 4f, 1.5f), new Vector3(0.5f, 8f, 0.5f), _m.Metal, 0f, true, false).transform;
            arm.rotation = Quaternion.Euler(20f, 0f, 15f);
            Transform shade = Box(study, "Lamp_Shade", lampBase + new Vector3(-2.5f, 8f, 3.5f), new Vector3(4f, 2f, 4f), _m.LampShade, 0f, true, false).transform;
            shade.rotation = Quaternion.Euler(25f, 0f, 20f);
            Box(study, "Lamp_Bulb", lampBase + new Vector3(-2.7f, 6.9f, 3.8f), new Vector3(1.2f, 1.2f, 1.2f), _m.Bulb, 0f, false, false);
            CreatePointLight(study, "DeskLampLight", lampBase + new Vector3(-3f, 5.5f, 4f), new Color(1f, 0.85f, 0.6f), 30f, 5f);

            // Masadaki kitap / ansiklopedi seti (arka kenar)
            Material[] books = { _m.BookRed, _m.BookNavy, _m.BookGreen };
            for (int i = 0; i < 9; i++)
            {
                Box(study, "Encyclopedia_" + i, new Vector3(73.5f + i * 1.7f, DeskTop + 3f, 27.5f), new Vector3(1.5f, 6f, 4.5f), books[i % 3]);
                Box(study, "Encyclopedia_Band_" + i, new Vector3(73.5f + i * 1.7f, DeskTop + 4.5f, 25.2f), new Vector3(1.52f, 0.5f, 0.1f), _m.BookGold, 0f, false, false);
            }

            // Kitaplıklar (kuzey ve doğu duvarları)
            Bookshelf(study, "StudyShelf_N", new Vector3(85f, f, HalfZ - 2.5f), 0f, 30f, 24f, 5f, 4);
            Bookshelf(study, "StudyShelf_E", new Vector3(MaxX - 2.5f, f, 2f), 90f, 24f, 24f, 5f, 4);

            // Kilerden gelen havalandırma şaftının çıkış çerçevesi
            float y = f + 0.3f;
            float span = VentHalf * 2f + 1.6f;
            Box(study, "VentOutlet_S", new Vector3(VentX, y, VentZ - VentHalf - 0.4f), new Vector3(span, 0.6f, 0.8f), _m.Metal);
            Box(study, "VentOutlet_N", new Vector3(VentX, y, VentZ + VentHalf + 0.4f), new Vector3(span, 0.6f, 0.8f), _m.Metal);
            Box(study, "VentOutlet_W", new Vector3(VentX - VentHalf - 0.4f, y, VentZ), new Vector3(0.8f, 0.6f, VentHalf * 2f), _m.Metal);
            Box(study, "VentOutlet_E", new Vector3(VentX + VentHalf + 0.4f, y, VentZ), new Vector3(0.8f, 0.6f, VentHalf * 2f), _m.Metal);
        }

        // ================================================================ Üst kat: Banyo

        private const float VanityTop = UpperFloor + 12f;
        private const float TubRimTop = UpperFloor + 9f;

        private static void BuildBathroom(Transform root)
        {
            Transform bath = Empty(root, "Bathroom", Vector3.zero);
            float f = UpperFloor;
            float x0 = HallEastWallX + 1f;
            float zMax = StudyBathWallZ - 1f;

            // Fayans zemin (dama deseni) + duvar fayansı (lambri)
            BoxMinMax(bath, "BathFloor", new Vector3(x0, f, -HalfZ), new Vector3(MaxX, f + 0.05f, zMax), _m.BathTile, false);
            for (int ix = 0; ix < 13; ix++)
            {
                for (int iz = 0; iz < 9; iz++)
                {
                    if (((ix + iz) & 1) != 0) continue;
                    Box(bath, "FloorTile_" + ix + "_" + iz, new Vector3(x0 + 3.5f + ix * 5f, f + 0.08f, -HalfZ + 2.5f + iz * 5f),
                        new Vector3(4.9f, 0.06f, 4.9f), _m.BathTileDark, 0f, false, false);
                }
            }
            BoxMinMax(bath, "Wainscot_S", new Vector3(x0, f, -HalfZ), new Vector3(MaxX, f + 12f, -HalfZ + 0.3f), _m.BathTile, false);
            BoxMinMax(bath, "Wainscot_E", new Vector3(MaxX - 0.3f, f, -HalfZ), new Vector3(MaxX, f + 12f, zMax), _m.BathTile, false);

            // Küvet (doğu ucu): taban + 4 kenar + su
            BoxMinMax(bath, "Tub_Bottom", new Vector3(104f, f, -58f), new Vector3(128f, f + 2f, -40f), _m.Porcelain);
            BoxMinMax(bath, "Tub_SideW", new Vector3(104f, f, -58f), new Vector3(105.5f, TubRimTop, -40f), _m.Porcelain);
            BoxMinMax(bath, "Tub_SideE", new Vector3(126.5f, f, -58f), new Vector3(128f, TubRimTop, -40f), _m.Porcelain);
            BoxMinMax(bath, "Tub_SideS", new Vector3(105.5f, f, -58f), new Vector3(126.5f, TubRimTop, -56.5f), _m.Porcelain);
            BoxMinMax(bath, "Tub_SideN", new Vector3(105.5f, f, -41.5f), new Vector3(126.5f, TubRimTop, -40f), _m.Porcelain);
            Box(bath, "Tub_Water", new Vector3(116f, f + 4.5f, -49f), new Vector3(21f, 5f, 15f), _m.Water, 0f, false, false);
            Box(bath, "Tub_Faucet", new Vector3(127.2f, TubRimTop + 1.5f, -49f), new Vector3(1f, 3f, 1f), _m.Metal, 0f, true, false);
            Box(bath, "Tub_Spout", new Vector3(126f, TubRimTop + 2.7f, -49f), new Vector3(2.6f, 0.6f, 0.6f), _m.Metal, 0f, true, false);

            // Lavabo ünitesi + duvar aynası (güney duvarı)
            BoxMinMax(bath, "Vanity_Cabinet", new Vector3(66f, f, -HalfZ), new Vector3(90f, VanityTop - 1f, -52f), _m.Cabinet);
            BoxMinMax(bath, "Vanity_Top", new Vector3(65.5f, VanityTop - 1f, -HalfZ), new Vector3(90.5f, VanityTop, -51.5f), _m.Porcelain);
            Box(bath, "Vanity_Basin", new Vector3(80f, VanityTop + 0.8f, -55.5f), new Vector3(9f, 1.6f, 5.5f), _m.Porcelain);
            Box(bath, "Vanity_Faucet", new Vector3(80f, VanityTop + 2f, -58.5f), new Vector3(0.8f, 2.4f, 0.8f), _m.Metal, 0f, true, false);
            Box(bath, "Mirror_Frame", new Vector3(78f, f + 23f, -HalfZ + 0.2f), new Vector3(24f, 15f, 0.3f), _m.Metal, 0f, false, true);
            Box(bath, "Mirror", new Vector3(78f, f + 23f, -HalfZ + 0.4f), new Vector3(22f, 13f, 0.1f), _m.Mirror, 0f, false, false);

            // Klozet
            Box(bath, "Toilet_Base", new Vector3(96f, f + 3f, -54f), new Vector3(5f, 6f, 7f), _m.Porcelain);
            Box(bath, "Toilet_Tank", new Vector3(96f, f + 9f, -58.4f), new Vector3(6f, 7f, 2.6f), _m.Porcelain);
            Box(bath, "Toilet_Lid", new Vector3(96f, f + 6.2f, -53.6f), new Vector3(5.2f, 0.4f, 6.6f), _m.Porcelain, 0f, true, false);

            // Havluluk + paspas
            Box(bath, "TowelRail", new Vector3(80f, f + 14f, zMax - 0.4f), new Vector3(12f, 0.5f, 0.5f), _m.Metal, 0f, true, false);
            Box(bath, "Towel", new Vector3(80f, f + 11f, zMax - 0.7f), new Vector3(8f, 6f, 0.4f), _m.BlanketBlue, 0f, true, false);
            Box(bath, "BathMat", new Vector3(100f, f + 0.15f, -36f), new Vector3(14f, 0.1f, 8f), _m.CarpetField, 0f, false, false);
        }

        // ================================================================ Korkuluk yardımcıları

        private static void Railing(Transform parent, string name, Vector3 a, Vector3 b, Vector2[] gaps)
        {
            const float postSpacing = 4f;
            const float height = 4.5f;

            Vector3 direction = b - a;
            float length = direction.magnitude;
            direction /= length;
            float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;

            int segments = Mathf.Max(1, Mathf.CeilToInt(length / postSpacing));
            float step = length / segments;

            for (int i = 0; i <= segments; i++)
            {
                float t = i * step;
                if (InGap(t, t, gaps)) continue;
                Vector3 p = a + direction * t;
                Box(parent, name + "_Post_" + i, new Vector3(p.x, UpperFloor + height * 0.5f, p.z), new Vector3(0.6f, height, 0.6f), _m.Rail);
            }

            for (int i = 0; i < segments; i++)
            {
                float t0 = i * step;
                float t1 = t0 + step;
                if (InGap(t0, t1, gaps)) continue;
                Vector3 mid = a + direction * ((t0 + t1) * 0.5f);
                Box(parent, name + "_TopRail_" + i, new Vector3(mid.x, UpperFloor + height, mid.z), new Vector3(0.7f, 0.6f, step), _m.Rail, yaw);
            }
        }

        private static bool InGap(float t0, float t1, Vector2[] gaps)
        {
            for (int i = 0; i < gaps.Length; i++)
            {
                if (gaps[i].x + gaps[i].y > t0 && gaps[i].x - gaps[i].y < t1) return true;
                if (Mathf.Abs(t0 - gaps[i].x) <= gaps[i].y) return true;
            }
            return false;
        }

        // ================================================================ Mobilya yardımcıları

        private static void Bookshelf(Transform parent, string name, Vector3 basePosition, float yaw, float width, float height, float depth, int shelves)
        {
            var shelf = new GameObject(name).transform;
            shelf.SetParent(parent, false);
            shelf.SetPositionAndRotation(basePosition, Quaternion.Euler(0f, yaw, 0f));

            LocalBox(shelf, "Back", new Vector3(0f, height * 0.5f, depth * 0.5f - 0.25f), new Vector3(width, height, 0.5f), _m.WoodDark);
            LocalBox(shelf, "SideL", new Vector3(-width * 0.5f + 0.5f, height * 0.5f, 0f), new Vector3(1f, height, depth), _m.WoodDark);
            LocalBox(shelf, "SideR", new Vector3(width * 0.5f - 0.5f, height * 0.5f, 0f), new Vector3(1f, height, depth), _m.WoodDark);

            Material[] books = { _m.BookRed, _m.BookNavy, _m.BookGreen, _m.ToyYellow };
            float spacing = height / shelves;
            for (int i = 0; i <= shelves; i++)
            {
                float y = Mathf.Min(i * spacing + 0.4f, height - 0.4f);
                LocalBox(shelf, "Board_" + i, new Vector3(0f, y, 0f), new Vector3(width, 0.8f, depth), _m.WoodDark);
                if (i == shelves) continue;

                float bookHeight = spacing * 0.7f;
                LocalBox(shelf, "Books_" + i + "_A", new Vector3(-width * 0.22f, y + 0.4f + bookHeight * 0.5f, 0.3f), new Vector3(width * 0.35f, bookHeight, depth * 0.7f), books[i % books.Length]);
                LocalBox(shelf, "Books_" + i + "_B", new Vector3(width * 0.24f, y + 0.4f + bookHeight * 0.4f, 0.3f), new Vector3(width * 0.25f, bookHeight * 0.8f, depth * 0.7f), books[(i + 2) % books.Length]);
            }
        }

        private static void LocalBox(Transform parent, string name, Vector3 localPosition, Vector3 size, Material material)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = localPosition;
            box.transform.localScale = size;
            box.isStatic = true;
            box.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static void CreatePointLight(Transform parent, string name, Vector3 position, Color color, float range, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.None; // mobil: ek ışıkta gölge yok
        }

        // ================================================================ Oyuncu & düşmanlar

        private static void BuildCombatFx()
        {
            var fxGo = new GameObject(FxName);
            Undo.RegisterCreatedObjectUndo(fxGo, "Create Combat FX");
            var fx = fxGo.AddComponent<CombatFx>();
            var so = new SerializedObject(fx);
            SetObject(so, "_particleMaterial", _m.FxParticle);
            SetObject(so, "_debrisMaterial", _m.FxDebris);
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

            // İniş takımını da kapsar: tekerler zemine değsin.
            var collider = plane.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, -0.15f, 0f);
            collider.size = new Vector3(3.4f, 0.9f, 3.1f);
            return plane;
        }

        private static AircraftController BuildPlayer()
        {
            GameObject plane = CreatePlaneBody(PlayerName, new Vector3(-62f, 6f, 30f), 90f, false);
            Undo.RegisterCreatedObjectUndo(plane, "Create Player Plane");

            AircraftModelParts parts = AircraftModelBuilder.Build(plane.transform, _m.PlayerPlane);

            var aircraft = plane.AddComponent<AircraftController>();
            var so = new SerializedObject(aircraft);
            SetObject(so, "_propeller", parts.Propeller);
            SetFloat(so, "_groundHeight", 0f);
            SetFloat(so, "_maxHealth", PlayerMaxHealth);
            SetFloat(so, "_respawnDelay", 3f);
            so.ApplyModifiedPropertiesWithoutUndo();

            var weapon = plane.AddComponent<WeaponSystem>();
            var weaponSo = new SerializedObject(weapon);
            SetObjectArray(weaponSo, "_muzzles", new Object[] { parts.MuzzleLeft, parts.MuzzleRight });
            SetObject(weaponSo, "_rocketLauncher", parts.RocketLauncher);
            SetObject(weaponSo, "_tracerMaterial", _m.Tracer);
            SetObject(weaponSo, "_rocketBodyMaterial", _m.RocketBody);
            SetObject(weaponSo, "_rocketTrailMaterial", _m.RocketTrail);
            weaponSo.ApplyModifiedPropertiesWithoutUndo();

            return aircraft;
        }

        private static void BuildEnemyPlanes(AircraftController player)
        {
            var root = new GameObject(EnemiesName);
            Undo.RegisterCreatedObjectUndo(root, "Create Enemy Planes");

            // Devriye hacimleri katları boydan boya kapsar (zemin/tavan ve duvarlardan pay bırakılır).
            float centerX = (MinX + MaxX) * 0.5f;
            float extentX = (MaxX - MinX) * 0.5f - 12f;
            float upperHeight = RoofY - UpperFloor;
            Vector3 lowerCenter = new Vector3(centerX, GroundCeiling * 0.5f, 0f);
            Vector3 lowerExtents = new Vector3(extentX, GroundCeiling * 0.5f - 7f, HalfZ - 12f);
            Vector3 upperCenter = new Vector3(centerX, UpperFloor + upperHeight * 0.5f, 0f);
            Vector3 upperExtents = new Vector3(extentX, upperHeight * 0.5f - 6f, HalfZ - 12f);

            // Alt kat: sinema (batı) + mutfak (doğu); üst kat: kütüphane okuma alanı
            CreateEnemyPlane(root.transform, "Enemy_Cinema", new Vector3(-120f, 22f, 0f), 90f, lowerCenter, lowerExtents, player);
            CreateEnemyPlane(root.transform, "Enemy_Kitchen", new Vector3(55f, 22f, -30f), -90f, lowerCenter, lowerExtents, player);
            CreateEnemyPlane(root.transform, "Enemy_Library", new Vector3(-85f, UpperFloor + 18f, -10f), 90f, upperCenter, upperExtents, player);
        }

        private static void CreateEnemyPlane(Transform parent, string name, Vector3 position, float yaw, Vector3 patrolCenter, Vector3 patrolExtents, AircraftController player)
        {
            GameObject plane = CreatePlaneBody(name, position, yaw, true);
            plane.transform.SetParent(parent, true);

            AircraftModelParts parts = AircraftModelBuilder.Build(plane.transform, _m.EnemyPlane);

            var ai = plane.AddComponent<EnemyFighterAI>();
            var so = new SerializedObject(ai);
            SetObject(so, "_player", player);
            SetObject(so, "_propeller", parts.Propeller);
            SetObject(so, "_tracerMaterial", _m.EnemyTracer);
            SetObject(so, "_smokeMaterial", _m.Smoke);
            SetObjectArray(so, "_muzzles", new Object[] { parts.MuzzleLeft, parts.MuzzleRight });
            SetVector3(so, "_patrolCenter", patrolCenter);
            SetVector3(so, "_patrolExtents", patrolExtents);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildGroundUnits(AircraftController player)
        {
            var root = new GameObject(GroundUnitsName);
            Undo.RegisterCreatedObjectUndo(root, "Create Ground Units");
            Transform parent = root.transform;

            // 4 tank: salon halısı, mutfak zemini, sinema ön alanı, kütüphane (üst kat) zemini
            CreateTank(parent, "Tank_Salon", new Vector3(-48f, 0.3f, -4f), 30f,
                new Vector3(-35f, 0.3f, 0f), new Vector2(22f, 16f), _m.TankOlive, player);
            CreateTank(parent, "Tank_Kitchen", new Vector3(30f, 0.1f, -15f), 0f,
                new Vector3(37f, 0.1f, -8f), new Vector2(10f, 13f), _m.TankSand, player);
            CreateTank(parent, "Tank_Cinema", new Vector3(-137f, 0.1f, -20f), 0f,
                new Vector3(-137f, 0.1f, 0f), new Vector2(6f, 34f), _m.TankOlive, player);
            CreateTank(parent, "Tank_Library", new Vector3(-82f, UpperFloor, -25f), 90f,
                new Vector3(-82f, UpperFloor, -25f), new Vector2(10f, 18f), _m.TankSand, player);

            // 8 asker: her odada mobilya üstlerinde / korkuluk boşluğunda
            CreateSoldier(parent, "Soldier_Salon_CoffeeTable", new Vector3(-38f, CoffeeTableTop, -18f), 0f, player);
            CreateSoldier(parent, "Soldier_Kitchen_Island", new Vector3(62f, IslandTop, -8f), -90f, player);
            CreateSoldier(parent, "Soldier_Cinema_BackRow", new Vector3(CinemaBackRowX, CinemaBackTierTop, 0f), -90f, player);
            CreateSoldier(parent, "Soldier_Library_Stack", new Vector3(LibraryStackX[1], StackTop, 35f), 90f, player);
            CreateSoldier(parent, "Soldier_Study_Desk", new Vector3(78f, DeskTop, 19f), -90f, player);
            CreateSoldier(parent, "Soldier_Bath_Vanity", new Vector3(70f, VanityTop, -54f), 0f, player);
            CreateSoldier(parent, "Soldier_Bath_TubRim", new Vector3(116f, TubRimTop, -40.75f), 180f, player);
            CreateSoldier(parent, "Soldier_Hall_Rail", SoldierRailSouth, 0f, player);
        }

        private static void CreateTank(Transform parent, string name, Vector3 position, float yaw, Vector3 patrolCenter, Vector2 patrolExtents, Material hull, AircraftController player)
        {
            var tank = new GameObject(name);
            tank.transform.SetParent(parent, false);
            tank.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            // Model ve collider aşağıda tam boyutta tanımlanır; kök ölçeğiyle maket oranına küçültülür.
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
            for (int side = -1; side <= 1; side += 2)
            {
                string s = side < 0 ? "_L" : "_R";
                Part(t, PrimitiveType.Cube, "Track" + s, new Vector3(3.2f * side, 1f, 0f), Vector3.zero, new Vector3(1.4f, 2f, 8.6f), _m.Dark);
                for (int w = 0; w < 4; w++)
                {
                    Part(t, PrimitiveType.Cylinder, "Wheel" + s + w, new Vector3(3.95f * side, 0.95f, -3f + w * 2f), new Vector3(0f, 0f, 90f), new Vector3(1.3f, 0.08f, 1.3f), _m.Metal);
                }
            }

            Transform turret = Empty(t, "Turret", new Vector3(0f, 2.4f, -0.4f));
            Part(turret, PrimitiveType.Cube, "TurretBody", new Vector3(0f, 0.8f, 0f), Vector3.zero, new Vector3(3.8f, 1.6f, 4.2f), hull);
            Part(turret, PrimitiveType.Cylinder, "Hatch", new Vector3(0.6f, 1.68f, -0.6f), Vector3.zero, new Vector3(1.2f, 0.12f, 1.2f), _m.Dark);
            Transform barrel = Empty(turret, "Barrel", new Vector3(0f, 0.8f, 2f));
            Part(barrel, PrimitiveType.Cylinder, "Gun", new Vector3(0f, 0f, 2.2f), new Vector3(90f, 0f, 0f), new Vector3(0.45f, 2.2f, 0.45f), _m.Dark);
            Part(barrel, PrimitiveType.Cylinder, "MuzzleBrake", new Vector3(0f, 0f, 4.4f), new Vector3(90f, 0f, 0f), new Vector3(0.65f, 0.25f, 0.65f), _m.Dark);
            Transform muzzle = Empty(barrel, "Muzzle", new Vector3(0f, 0f, 4.8f));

            var ai = tank.AddComponent<ToyTankAI>();
            var so = new SerializedObject(ai);
            SetObject(so, "_player", player);
            SetObject(so, "_turret", turret);
            SetObject(so, "_barrel", barrel);
            SetObject(so, "_muzzle", muzzle);
            SetVector3(so, "_patrolCenter", patrolCenter);
            SetVector2(so, "_patrolExtents", patrolExtents);
            SetObject(so, "_tracerMaterial", _m.EnemyTracer);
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
        private static void CreateSoldier(Transform parent, string name, Vector3 position, float yaw, AircraftController player)
        {
            var soldier = new GameObject(name);
            soldier.transform.SetParent(parent, false);
            soldier.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            // Model tam boyutta tanımlanır; kök ölçeğiyle minyatür boyuta küçültülür (pivot tabanda kalır).
            soldier.transform.localScale = Vector3.one * SoldierScale;

            var rb = soldier.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var collider = soldier.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, 1.9f, 0.2f);
            collider.size = new Vector3(1.6f, 3.8f, 1.8f);

            Transform t = soldier.transform;
            Material g = _m.Soldier;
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
            SetObject(so, "_tracerMaterial", _m.EnemyTracer);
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

        // ================================================================ Kamera, HUD, ışık

        private static void SetupCamera(AircraftController aircraft)
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                var cameraGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                cameraGo.tag = "MainCamera";
                Undo.RegisterCreatedObjectUndo(cameraGo, "Create Main Camera");
                camera = cameraGo.GetComponent<Camera>();
            }

            Undo.RecordObject(camera, "Setup Chase Camera");
            camera.farClipPlane = Mathf.Max(camera.farClipPlane, 600f);
            camera.nearClipPlane = 0.1f;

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

        private static void SetupLighting()
        {
            Light sun = RenderSettings.sun;
            if (sun == null)
            {
                GameObject existing = GameObject.Find("Directional Light");
                if (existing != null) sun = existing.GetComponent<Light>();
            }
            if (sun == null)
            {
                var sunGo = new GameObject("Directional Light");
                Undo.RegisterCreatedObjectUndo(sunGo, "Create Sun");
                sun = sunGo.AddComponent<Light>();
            }

            Undo.RecordObject(sun, "Setup Sun");
            Undo.RecordObject(sun.transform, "Rotate Sun");
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.95f, 0.86f);
            sun.intensity = 1.3f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.75f;
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
            RenderSettings.sun = sun;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.58f, 0.6f, 0.66f);
            RenderSettings.ambientEquatorColor = new Color(0.48f, 0.45f, 0.4f);
            RenderSettings.ambientGroundColor = new Color(0.26f, 0.23f, 0.2f);
        }

        /// <summary>Etkin URP Asset'inde yumuşak gölgeleri açar (mobil dostu ayarlarla).</summary>
        private static void ConfigureUrpShadows()
        {
            RenderPipelineAsset asset = QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline : GraphicsSettings.defaultRenderPipeline;
            if (asset == null)
            {
                Debug.LogWarning("[Airfix] Etkin bir Render Pipeline Asset bulunamadı; gölge ayarları atlandı.");
                return;
            }

            var so = new SerializedObject(asset);
            TrySetBool(so, "m_MainLightShadowsSupported", true);
            TrySetBool(so, "m_SoftShadowsSupported", true);
            TrySetInt(so, "m_SoftShadowQuality", 2);              // Medium
            TrySetInt(so, "m_MainLightShadowmapResolution", 2048);
            TrySetFloat(so, "m_ShadowDistance", 90f);
            TrySetInt(so, "m_ShadowCascadeCount", 2);
            so.ApplyModifiedProperties();

            Debug.Log("[Airfix] URP yumuşak gölgeler açıldı: " + asset.name + " (gölge mesafesi 90, 2 kaskad, 2048 shadowmap).");
        }

        private static void TrySetBool(SerializedObject so, string field, bool value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.boolValue = value;
        }

        private static void TrySetInt(SerializedObject so, string field, int value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.intValue = value;
        }

        private static void TrySetFloat(SerializedObject so, string field, float value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.floatValue = value;
        }
    }
}
