using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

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

    /// <summary>Oyun modu: 4 bölümlük hikâye görevi ya da serbest uçuş (tüm kapılar açık, zamansız).</summary>
    public enum GameMode { Story = 0, FreeFlight = 1 }

    /// <summary>
    /// Ana menüde seçilen ve sahneler arasında PlayerPrefs ile taşınan ayarlar:
    /// ana ses seviyesi, joystick hassasiyeti, Y ekseni ters çevirme, uçak boya deseni ve oyun modu.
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
        private const string GyroEnabledKey = "Airfix_GyroEnabled";
        private const string GyroSensitivityKey = "Airfix_GyroSensitivity";
        private const string TouchControlsKey = "Airfix_TouchControls";

        /// <summary>UÇAK &amp; BOYA istasyonundaki uçak modelleri (PlaneModelSelector girişleriyle aynı sıra).</summary>
        public static readonly string[] PlaneModelNames = { "Spitfire", "Zero", "P-38 Lightning", "P-51 Mustang", "F4U Corsair", "Ju-87 Stuka" };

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

        /// <summary>Jiroskop (telefon eğimi) uçuş kontrolü. PlayerPrefs int: 0 = Kapalı (varsayılan), 1 = Açık.</summary>
        public static bool GyroEnabled
        {
            get => PlayerPrefs.GetInt(GyroEnabledKey, 0) != 0;
            set
            {
                PlayerPrefs.SetInt(GyroEnabledKey, value ? 1 : 0);
                ControlsChanged?.Invoke();
            }
        }

        /// <summary>
        /// Ekran üstü dokunmatik kontroller (joystick, gaz kolu, ATEŞ / ROKET / DÜZELT). Varsayılan: telefonda açık, bilgisayarda
        /// kapalı (klavye + fare). Bilgisayarda Ayarlar'dan açılabilir; değişince HUD anında gösterir / gizler.
        /// </summary>
        public static bool TouchControls
        {
            get => PlayerPrefs.GetInt(TouchControlsKey, Application.isMobilePlatform ? 1 : 0) != 0;
            set
            {
                PlayerPrefs.SetInt(TouchControlsKey, value ? 1 : 0);
                ControlsChanged?.Invoke();
            }
        }

        /// <summary>Ayarlar'da "Ekran Kontrolleri" seçeneği gösterilsin mi (yalnızca bilgisayar; telefonda kontroller hep açık).</summary>
        public static bool CanToggleTouchControls => !Application.isMobilePlatform;

        public const float MinGyroSensitivity = 0.5f;
        public const float MaxGyroSensitivity = 2f;

        /// <summary>Jiroskop hassasiyet çarpanı (Joystick Hassasiyeti ile çarpılır). Varsayılan 1.</summary>
        public static float GyroSensitivity
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat(GyroSensitivityKey, 1f), MinGyroSensitivity, MaxGyroSensitivity);
            set
            {
                PlayerPrefs.SetFloat(GyroSensitivityKey, Mathf.Clamp(value, MinGyroSensitivity, MaxGyroSensitivity));
                ControlsChanged?.Invoke();
            }
        }

        /// <summary>Telefonun o anki eğimini nötr (düz uçuş) kabul et isteği — ör. duraklatmadan çıkınca.</summary>
        public static event System.Action GyroCalibrationRequested;

        public static void RequestGyroCalibration()
        {
            GyroCalibrationRequested?.Invoke();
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

        // ---------------------------------------------------------------- Oyun modu (ana menü → savaş sahnesi)

        private const string GameModeKey = "Airfix_GameMode";

        /// <summary>
        /// Ana menüdeki OYNA / GÖREVLER penceresinde seçilen mod; PlayerPrefs ile VictorianAirfixBattle sahnesine aktarılır
        /// (MissionManager okur). Story = 4 bölümlük hikâye görevi, FreeFlight = tüm kapılar açık, zamansız serbest uçuş.
        /// </summary>
        public static GameMode Mode
        {
            get => PlayerPrefs.GetInt(GameModeKey, (int)GameMode.Story) == (int)GameMode.FreeFlight ? GameMode.FreeFlight : GameMode.Story;
            set => PlayerPrefs.SetInt(GameModeKey, (int)value);
        }


        // ---------------------------------------------------------------- Grafik kalitesi

        private const string GraphicsQualityKey = "Airfix_GraphicsQuality";

        // ---------------------------------------------------------------- Dil

        /// <summary>
        /// Oyun dili (PlayerPrefs "Airfix_Language"). Elle seçim yoksa cihaz dili / Android ülkesi TR ise TR, değilse EN. Atanınca (elle seçim, kalıcı)
        /// LocalizationManager.OnLanguageChanged tetiklenir; sahne yeniden yüklenmeden tüm yazılar güncellenir.
        /// </summary>
        public static Language Language
        {
            get => LocalizationManager.Current;
            set => LocalizationManager.Current = value;
        }

        /// <summary>Ayarlar'daki buton grubu etiketleri (0 = Düşük, 1 = Orta, 2 = Yüksek).</summary>
        public static readonly string[] GraphicsQualityNames = { "Düşük", "Orta", "Yüksek" };

        /// <summary>
        /// Grafik kalitesi: 0 = Düşük, 1 = Orta, 2 = Yüksek. Kullanıcı Ayarlar'dan seçtiyse o kayıt (PlayerPrefs) kullanılır;
        /// seçmediyse cihaz donanımına göre otomatik ön ayar (DetectedGraphicsQuality). Otomatik değer kaydedilmez, böylece
        /// kullanıcının elle seçimini asla ezmez. Atandığında aktif URP Asset'e ve açık sahneye anında uygulanır.
        /// </summary>
        public static int GraphicsQuality
        {
            get => Mathf.Clamp(PlayerPrefs.HasKey(GraphicsQualityKey) ? PlayerPrefs.GetInt(GraphicsQualityKey) : DetectedGraphicsQuality,
                0, GraphicsQualityNames.Length - 1);
            set
            {
                PlayerPrefs.SetInt(GraphicsQualityKey, Mathf.Clamp(value, 0, GraphicsQualityNames.Length - 1));
                PlayerPrefs.Save();
                GraphicsQualityApplier.Apply();
            }
        }

        /// <summary>Kullanıcı grafik profilini Ayarlar'dan elle seçti mi?</summary>
        public static bool HasManualGraphicsQuality => PlayerPrefs.HasKey(GraphicsQualityKey);

        // Giriş seviyesi GPU'lar (normalize: küçük harf, boşluk / tire / "(tm)" yok → "Adreno (TM) 610" = "adreno610")
        private static readonly string[] LowEndGpus =
        {
            "malig52", "malig57", "malig51", "malig31", "malit", "powervr",
            "adreno5", "adreno610", "adreno612", "adreno613", "adreno618", "adreno619"
        };

        // Güçlü GPU'lar
        private static readonly string[] HighEndGpus =
        {
            "malig615", "malig710", "malig715", "malig720", "malig925", "immortalis",
            "adreno730", "adreno735", "adreno740", "adreno750", "adreno830"
        };

        private static int _detectedQuality = -1;

        /// <summary>
        /// Donanıma göre önerilen profil (bir kez hesaplanır, cache'lenir):
        ///  • Düşük: giriş seviyesi GPU (Mali-G52/G57, Adreno 610/618, PowerVR…) VEYA RAM ≤ 6200 MB.
        ///  • Yüksek: güçlü GPU (Mali-G615/G710/G715, Immortalis, Adreno 730/740/750…) VE RAM ≥ 7500 MB.
        ///  • Diğer tüm cihazlar: Orta. Masaüstü / Editör (mobil olmayan): Yüksek (önceki varsayılan).
        /// </summary>
        public static int DetectedGraphicsQuality
        {
            get
            {
                if (_detectedQuality < 0) _detectedQuality = DetectGraphicsQuality(SystemInfo.graphicsDeviceName, SystemInfo.systemMemorySize, Application.isMobilePlatform);
                return _detectedQuality;
            }
        }

        /// <summary>Saf sınıflandırma (test edilebilir): GPU adı + RAM (MB) → 0 / 1 / 2.</summary>
        public static int DetectGraphicsQuality(string gpuName, int ramMb, bool mobile)
        {
            if (!mobile) return 2;
            string gpu = NormalizeGpu(gpuName);
            if (ramMb <= 6200 || ContainsAny(gpu, LowEndGpus)) return 0;
            if (ramMb >= 7500 && ContainsAny(gpu, HighEndGpus)) return 2;
            return 1;
        }

        private static string NormalizeGpu(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            return name.ToLowerInvariant().Replace("(tm)", string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
        }

        private static bool ContainsAny(string value, string[] patterns)
        {
            for (int i = 0; i < patterns.Length; i++)
            {
                if (value.IndexOf(patterns[i], System.StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetDetectionCache()
        {
            _detectedQuality = -1;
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

    /// <summary>
    /// GameSettings.GraphicsQuality'yi uygular (GameSettings.cs içinde; ayrı dosya gerektirmez). Hedef: Redmi 13 (Mali-G52)
    /// sınıfı telefonlarda Düşük'te sabit 50–60 FPS.
    ///  • Oyun açılışında bir kez: Application.targetFrameRate = 60, QualitySettings.vSyncCount = 0.
    ///  • Aktif URP Asset:
    ///      0 Düşük : Render Scale 0.60, MSAA kapalı, HDR kapalı, ana + ek ışık gölgeleri kapalı, yumuşak gölge kapalı
    ///      1 Orta  : Render Scale 0.78, MSAA 2x, yalnızca ana (yönlü) ışık gölgesi, 1024 gölge haritası, ek ışık gölgesi kapalı
    ///      2 Yüksek: Render Scale 0.95, MSAA 4x, asset'in özgün gölge ayarları (tam kalite)
    ///  • Her sahne açılışında / ayar değişince:
    ///      Düşük : tüm ışıklarda (yönlü dahil) LightShadows.None, tüm kameralarda post-processing (Bloom/Vignette) kapalı,
    ///              en güçlü 8 mekân ışığı açık (küçük ikincil ışıklar kapalı), ortam ışığı ×1.2 (oda kararmasın)
    ///      Orta  : yönlü ışık özgün gölgesinde, nokta/spot ışık gölgeleri kapalı; post-processing açık
    ///      Yüksek: tüm özgün değerler
    /// URP Asset bir proje varlığıdır: editörde Play'den çıkarken özgün değerlerine geri yüklenir (asset kalıcı değişmez).
    /// Yalnızca açılışta / sahne yüklenince / ayar değişince çalışır — her kare değil.
    /// </summary>
    public static class GraphicsQualityApplier
    {
        private static UniversalRenderPipelineAsset _asset;
        private static float _origScale, _origShadowDistance;
        private static int _origMsaa, _origShadowRes;
        private static bool _origMainShadows, _origSoftShadows, _origAdditionalShadows, _origHdr;

        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo MainShadowsField = typeof(UniversalRenderPipelineAsset).GetField("m_MainLightShadowsSupported", Private);
        private static readonly FieldInfo SoftShadowsField = typeof(UniversalRenderPipelineAsset).GetField("m_SoftShadowsSupported", Private);
        private static readonly FieldInfo AdditionalShadowsField = typeof(UniversalRenderPipelineAsset).GetField("m_AdditionalLightShadowsSupported", Private);

        private static readonly Dictionary<Light, LightShadows> LightShadowOriginals = new Dictionary<Light, LightShadows>();
        private static readonly Dictionary<UniversalAdditionalCameraData, bool> PostOriginals = new Dictionary<UniversalAdditionalCameraData, bool>();

        // Düşük: en güçlü N mekân ışığı açık kalır, gerisi geçici kapanır; ortam ışığı +%20 (oda kararmasın)
        private const int LowKeepLights = 8;
        private const float LowAmbientBoost = 1.2f;
        private static readonly string[] UnitRootNames = { "PlayerPlane", "Enemies", "GroundUnits", "WingUnits" };
        private static readonly HashSet<Light> SuppressedLights = new HashSet<Light>();
        private static readonly List<Light> CandidateBuffer = new List<Light>(64);
        private static bool _ambientBoosted;
        private static Color _origAmbientSky, _origAmbientEquator, _origAmbientGround;
        private static float _origAmbientIntensity;

        /// <summary>
        /// Düşük kalitede geçici olarak kapatılmış ikincil ışık mı? MissionManager'ın mekân ışığı kilidi bunları
        /// zorla geri açmaz. HashSet araması: allocation yok.
        /// </summary>
        public static bool IsLightSuppressed(Light light)
        {
            return SuppressedLights.Count > 0 && SuppressedLights.Contains(light);
        }

        /// <summary>Efekt bütçesi: patlama / kıvılcım / duman parçacık sayıları ve havuz kapasitesi bu oranla çarpılır.</summary>
        public static float ParticleBudget
        {
            get
            {
                switch (GameSettings.GraphicsQuality)
                {
                    case 0: return 0.4f;
                    case 1: return 0.65f;
                    default: return 1f;
                }
            }
        }

        /// <summary>Patlama anlık nokta ışıkları (Düşük'te kapalı: her biri ek bir ışık geçişi demek).</summary>
        public static bool ExplosionLights => GameSettings.GraphicsQuality > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            LightShadowOriginals.Clear();
            PostOriginals.Clear();
            SuppressedLights.Clear();
            _ambientBoosted = false;
            _asset = null;

            ForceFrameRate();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.quitting -= RestoreAsset;
            Application.quitting += RestoreAsset;
            ApplyAsset(GameSettings.GraphicsQuality);
        }

        /// <summary>Ayar değişince: asset + açık sahne anında güncellenir.</summary>
        public static void Apply()
        {
            ForceFrameRate();
            int q = GameSettings.GraphicsQuality;
            ApplyAsset(q);
            ApplyScene(q);
        }

        private static void ForceFrameRate()
        {
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                LightShadowOriginals.Clear();
                PostOriginals.Clear();
                SuppressedLights.Clear();   // yeni sahnenin ışıkları + RenderSettings
                _ambientBoosted = false;
            }
            ForceFrameRate();   // başka bir eklenti değiştirdiyse kesinleştir
            int q = GameSettings.GraphicsQuality;
            ApplyAsset(q);
            ApplyScene(q);
        }

        private static void ApplyAsset(int q)
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null) return;
            if (urp != _asset)
            {
                RestoreAsset();
                _asset = urp;
                _origScale = urp.renderScale;
                _origMsaa = urp.msaaSampleCount;
                _origShadowDistance = urp.shadowDistance;
                _origShadowRes = urp.mainLightShadowmapResolution;
                _origMainShadows = urp.supportsMainLightShadows;
                _origSoftShadows = urp.supportsSoftShadows;
                _origAdditionalShadows = urp.supportsAdditionalLightShadows;
                _origHdr = urp.supportsHDR;
            }

            switch (q)
            {
                case 0:
                    urp.renderScale = 0.6f;
                    urp.msaaSampleCount = 1;
                    SetShadowFlags(urp, false, false, false);
                    urp.supportsHDR = false;          // Düşük: HDR kapalı (mobil bant genişliği)
                    break;
                case 1:
                    urp.renderScale = 0.78f;
                    urp.msaaSampleCount = 2;
                    urp.shadowDistance = Mathf.Min(_origShadowDistance, 60f);
                    urp.mainLightShadowmapResolution = 1024;
                    SetShadowFlags(urp, true, false, false);   // yalnızca ana yönlü ışık gölgesi
                    urp.supportsHDR = _origHdr;
                    break;
                default:
                    urp.renderScale = 0.95f;
                    urp.msaaSampleCount = Mathf.Max(_origMsaa, 4);
                    urp.shadowDistance = Mathf.Max(_origShadowDistance, 100f);
                    urp.mainLightShadowmapResolution = _origShadowRes;
                    SetShadowFlags(urp, _origMainShadows, _origSoftShadows, _origAdditionalShadows);
                    urp.supportsHDR = _origHdr;
                    break;
            }
        }

        private static void SetShadowFlags(UniversalRenderPipelineAsset urp, bool main, bool soft, bool additional)
        {
            // URP'de bu özelliklerin setter'ı yok; serileştirilmiş alanlar yansımayla yazılır (yalnızca ayar değişince).
            if (MainShadowsField != null) MainShadowsField.SetValue(urp, main);
            if (SoftShadowsField != null) SoftShadowsField.SetValue(urp, soft);
            if (AdditionalShadowsField != null) AdditionalShadowsField.SetValue(urp, additional);
        }

        private static void RestoreAsset()
        {
            if (_asset == null) return;
            _asset.renderScale = _origScale;
            _asset.msaaSampleCount = _origMsaa;
            _asset.shadowDistance = _origShadowDistance;
            _asset.mainLightShadowmapResolution = _origShadowRes;
            SetShadowFlags(_asset, _origMainShadows, _origSoftShadows, _origAdditionalShadows);
            _asset.supportsHDR = _origHdr;
            _asset = null;
        }

        /// <summary>
        /// Düşük: etkin mekân nokta/spot ışıkları (oyuncu/düşman/birim/efekt ışıkları hariç) menzil × şiddet puanına göre
        /// sıralanır; en güçlü LowKeepLights tanesi açık kalır, kalan küçük ikincil/dekoratif ışıklar geçici kapanır.
        /// Orta/Yüksek: kapatılanların hepsi geri açılır. Parlaklık/menzil değerlerine dokunulmaz.
        /// </summary>
        private static void ApplySecondaryLights(bool low, Light[] lights)
        {
            // Önce önceki seçimi geri al (seviye değişimi / tekrar uygulama tutarlı olsun)
            foreach (Light l in SuppressedLights)
            {
                if (l != null) l.enabled = true;
            }
            SuppressedLights.Clear();
            if (!low) return;

            CandidateBuffer.Clear();
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (IsVenueCandidate(l)) CandidateBuffer.Add(l);
            }
            if (CandidateBuffer.Count <= LowKeepLights) return;

            CandidateBuffer.Sort(StrengthComparison);   // güçlüden zayıfa (yalnızca seviye değişince)
            for (int i = LowKeepLights; i < CandidateBuffer.Count; i++)
            {
                Light l = CandidateBuffer[i];
                l.enabled = false;
                SuppressedLights.Add(l);
            }
            CandidateBuffer.Clear();
        }

        private static bool IsVenueCandidate(Light l)
        {
            if (l == null || !l.isActiveAndEnabled) return false;
            if (l.type != LightType.Point && l.type != LightType.Spot) return false;
            if (l.name.StartsWith("ExplosionLight_", System.StringComparison.Ordinal)) return false;   // CombatFx anlık ışıkları
            if (l.GetComponentInParent<Rigidbody>(true) != null) return false;                        // uçak/mermi/birim
            string rootName = l.transform.root.name;
            for (int i = 0; i < UnitRootNames.Length; i++)
            {
                if (rootName == UnitRootNames[i]) return false;
            }
            return true;
        }

        private static readonly System.Comparison<Light> StrengthComparison = CompareLightStrength;

        private static int CompareLightStrength(Light a, Light b)
        {
            return (b.range * b.intensity).CompareTo(a.range * a.intensity);
        }

        /// <summary>Düşük: ortam ışığı (Flat/Trilight renkleri ve Skybox şiddeti) ×1.2; diğer seviyelerde özgün değer.</summary>
        private static void ApplyAmbient(bool low)
        {
            if (low == _ambientBoosted) return;
            if (low)
            {
                _origAmbientSky = RenderSettings.ambientSkyColor;     // ambientLight ile aynı (Flat)
                _origAmbientEquator = RenderSettings.ambientEquatorColor;
                _origAmbientGround = RenderSettings.ambientGroundColor;
                _origAmbientIntensity = RenderSettings.ambientIntensity;
                RenderSettings.ambientSkyColor = Boost(_origAmbientSky);
                RenderSettings.ambientEquatorColor = Boost(_origAmbientEquator);
                RenderSettings.ambientGroundColor = Boost(_origAmbientGround);
                RenderSettings.ambientIntensity = _origAmbientIntensity * LowAmbientBoost;
            }
            else
            {
                RenderSettings.ambientSkyColor = _origAmbientSky;
                RenderSettings.ambientEquatorColor = _origAmbientEquator;
                RenderSettings.ambientGroundColor = _origAmbientGround;
                RenderSettings.ambientIntensity = _origAmbientIntensity;
            }
            _ambientBoosted = low;
            DynamicGI.UpdateEnvironment();
        }

        private static Color Boost(Color c)
        {
            return new Color(c.r * LowAmbientBoost, c.g * LowAmbientBoost, c.b * LowAmbientBoost, c.a);
        }

        /// <summary>Işık gölgeleri (seviyeye göre), ikincil ışık bütçesi, ortam ışığı ve kamera post-processing'i.</summary>
        private static void ApplyScene(int q)
        {
            bool low = q == 0;

            Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (!LightShadowOriginals.TryGetValue(l, out LightShadows original))
                {
                    original = l.shadows;
                    LightShadowOriginals[l] = original;
                }
                bool keep = q >= 2 || (q == 1 && l.type == LightType.Directional);   // Orta: yalnızca yönlü ışık gölgesi
                l.shadows = keep ? original : LightShadows.None;
            }

            ApplySecondaryLights(low, lights);
            ApplyAmbient(low);

            // Düşük: post-processing (Bloom / Vignette / tonemapping) geçişi tamamen kapalı — yalnızca yoğunluğu kısmaktan ucuz
            Camera[] cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
            for (int i = 0; i < cameras.Length; i++)
            {
                if (!cameras[i].TryGetComponent(out UniversalAdditionalCameraData data)) continue;
                if (!PostOriginals.TryGetValue(data, out bool originalPost))
                {
                    originalPost = data.renderPostProcessing;
                    PostOriginals[data] = originalPost;
                }
                data.renderPostProcessing = !low && originalPost;
            }
        }
    }
}
