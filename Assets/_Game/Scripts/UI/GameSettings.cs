using UnityEngine;

namespace AirfixDogfighter.UI
{
    /// <summary>Bir maket uçak boya deseni (gövde, kanat, kumanda yüzeyleri, motor kaputu/vurgu).</summary>
    public readonly struct PlanePaintScheme
    {
        public readonly string Name;
        public readonly Color Body, Wing, Control, Accent;

        public PlanePaintScheme(string name, Color body, Color wing, Color control, Color accent)
        {
            Name = name;
            Body = body;
            Wing = wing;
            Control = control;
            Accent = accent;
        }
    }

    /// <summary>
    /// Ana menüde seçilen ve sahneler arasında PlayerPrefs ile taşınan ayarlar:
    /// ana ses seviyesi, joystick hassasiyeti, Y ekseni ters çevirme ve uçak boya deseni.
    /// </summary>
    public static class GameSettings
    {
        public const string MainMenuSceneName = "MainMenuWorkbench";
        public const string BattleSceneName = "VictorianAirfixBattle";
        public const string MainMenuScenePath = "Assets/_Game/Scenes/" + MainMenuSceneName + ".unity";
        public const string BattleScenePath = "Assets/_Game/Scenes/" + BattleSceneName + ".unity";

        private const string VolumeKey = "Airfix_MasterVolume";
        private const string SensitivityKey = "Airfix_JoystickSensitivity";
        private const string InvertYKey = "Airfix_InvertY";
        private const string PaintKey = "Airfix_PlanePaint";
        private const string PlaneModelKey = "Airfix_PlaneModel";

        /// <summary>UÇAK &amp; BOYA istasyonundaki uçak modelleri (PlaneModelSelector girişleriyle aynı sıra).</summary>
        public static readonly string[] PlaneModelNames = { "Spitfire", "Zero", "P-38 Lightning" };

        public const float MinSensitivity = 0.5f;
        public const float MaxSensitivity = 1.5f;

        public static readonly PlanePaintScheme[] PaintSchemes =
        {
            new PlanePaintScheme("Zeytin Yeşili RAF",
                new Color(0.42f, 0.48f, 0.30f), new Color(0.36f, 0.42f, 0.26f), new Color(0.30f, 0.35f, 0.22f), new Color(0.78f, 0.82f, 0.70f)),
            new PlanePaintScheme("Kırmızı Baron",
                new Color(0.70f, 0.08f, 0.06f), new Color(0.62f, 0.07f, 0.05f), new Color(0.45f, 0.05f, 0.04f), new Color(0.92f, 0.88f, 0.78f)),
            new PlanePaintScheme("Çöl Sarısı",
                new Color(0.82f, 0.69f, 0.43f), new Color(0.75f, 0.62f, 0.38f), new Color(0.62f, 0.50f, 0.30f), new Color(0.45f, 0.34f, 0.22f))
        };

        public static float MasterVolume
        {
            get => Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 1f));
            set
            {
                PlayerPrefs.SetFloat(VolumeKey, Mathf.Clamp01(value));
                AudioListener.volume = Mathf.Clamp01(value);
            }
        }

        /// <summary>Kontrol ayarları (hassasiyet / Y ters) değişince tetiklenir; oyun içi Ayarlar'dan canlı güncelleme için.</summary>
        public static event System.Action ControlsChanged;

        public static float JoystickSensitivity
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityKey, 1f), MinSensitivity, MaxSensitivity);
            set
            {
                PlayerPrefs.SetFloat(SensitivityKey, Mathf.Clamp(value, MinSensitivity, MaxSensitivity));
                ControlsChanged?.Invoke();
            }
        }

        public static bool InvertY
        {
            get => PlayerPrefs.GetInt(InvertYKey, 0) != 0;
            set
            {
                PlayerPrefs.SetInt(InvertYKey, value ? 1 : 0);
                ControlsChanged?.Invoke();
            }
        }

        public static int PlanePaint
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(PaintKey, 0), 0, PaintSchemes.Length - 1);
            set => PlayerPrefs.SetInt(PaintKey, Mathf.Clamp(value, 0, PaintSchemes.Length - 1));
        }

        /// <summary>Seçili uçak modeli indeksi (0 = Spitfire, 1 = Zero, 2 = P-38 Lightning).</summary>
        public static int PlaneModel
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(PlaneModelKey, 0), 0, PlaneModelNames.Length - 1);
            set => PlayerPrefs.SetInt(PlaneModelKey, Mathf.Clamp(value, 0, PlaneModelNames.Length - 1));
        }

        /// <summary>Kayıtlı ses seviyesini AudioListener'a uygular (sahne açılışında bir kez).</summary>
        public static void ApplyAudio()
        {
            AudioListener.volume = MasterVolume;
        }

        public static void Save()
        {
            PlayerPrefs.Save();
        }

        /// <summary>Sahneyi adıyla yükler; Build Settings'te değilse editörde yolundan yükler.</summary>
        public static void LoadScene(string sceneName, string scenePath)
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (Application.CanStreamedLevelBeLoaded(sceneName))
            {
                UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(sceneName);
                return;
            }
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(scenePath,
                new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
#else
            Debug.LogWarning("[Airfix] Sahne Build Settings'te yok: " + sceneName);
#endif
        }
    }
}
