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

        /// <summary>Ayarlar'daki buton grubu etiketleri (0 = Düşük, 1 = Orta, 2 = Yüksek).</summary>
        public static readonly string[] GraphicsQualityNames = { "Düşük", "Orta", "Yüksek" };

        /// <summary>
        /// Grafik kalitesi: 0 = Düşük (giriş seviyesi telefonlar / yüksek FPS), 1 = Orta (mobilde varsayılan), 2 = Yüksek
        /// (masaüstünde varsayılan). Atandığında aktif URP Asset'e ve açık sahneye anında uygulanır.
        /// </summary>
        public static int GraphicsQuality
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(GraphicsQualityKey, Application.isMobilePlatform ? 1 : 2), 0, GraphicsQualityNames.Length - 1);
            set
            {
                PlayerPrefs.SetInt(GraphicsQualityKey, Mathf.Clamp(value, 0, GraphicsQualityNames.Length - 1));
                GraphicsQualityApplier.Apply();
            }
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
    /// GameSettings.GraphicsQuality'yi uygular (GameSettings.cs içinde; ayrı dosya gerektirmez):
    ///  • Oyun açılışında bir kez: Application.targetFrameRate = 60, QualitySettings.vSyncCount = 0.
    ///  • Aktif URP Asset: Render Scale, MSAA, ana ışık gölgesi, yumuşak gölge, gölge mesafesi.
    ///      0 Düşük : 0.72, MSAA kapalı, ana gölge kapalı, yumuşak gölge kapalı, Bloom/Vignette hafif
    ///      1 Orta  : 0.85, MSAA 2x, ana gölge açık, gölge mesafesi 60
    ///      2 Yüksek: 1.0,  MSAA 4x, ana gölge açık, gölge mesafesi 100
    ///  • Her sahne açılışında: Düşük'te yönlü ışığın gölgesi kapatılır ve Bloom/Vignette yumuşatılır; Orta/Yüksek'te özgün değerler.
    /// URP Asset bir proje varlığıdır: editörde Play'den çıkarken özgün değerlerine geri yüklenir (asset kalıcı değişmez).
    /// Yalnızca açılışta / sahne yüklenince / ayar değişince çalışır — her kare değil.
    /// </summary>
    public static class GraphicsQualityApplier
    {
        private static UniversalRenderPipelineAsset _asset;
        private static float _origScale, _origShadowDistance;
        private static int _origMsaa;
        private static bool _origMainShadows, _origSoftShadows, _origHdr;

        private static readonly FieldInfo MainShadowsField =
            typeof(UniversalRenderPipelineAsset).GetField("m_MainLightShadowsSupported", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SoftShadowsField =
            typeof(UniversalRenderPipelineAsset).GetField("m_SoftShadowsSupported", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly Dictionary<Light, LightShadows> LightShadowOriginals = new Dictionary<Light, LightShadows>();
        private static readonly Dictionary<Bloom, float> BloomOriginals = new Dictionary<Bloom, float>();
        private static readonly Dictionary<Bloom, bool> BloomHqOriginals = new Dictionary<Bloom, bool>();
        private static readonly Dictionary<Vignette, float> VignetteOriginals = new Dictionary<Vignette, float>();

        // Düşük: en güçlü N mekân ışığı açık kalır, gerisi geçici kapanır; ortam ışığı +%15 (oda kararmasın)
        private const int LowKeepLights = 10;
        private const float LowAmbientBoost = 1.15f;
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

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            LightShadowOriginals.Clear();
            BloomOriginals.Clear();
            BloomHqOriginals.Clear();
            VignetteOriginals.Clear();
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
                BloomOriginals.Clear();
                BloomHqOriginals.Clear();
                VignetteOriginals.Clear();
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
                _origMainShadows = urp.supportsMainLightShadows;
                _origSoftShadows = urp.supportsSoftShadows;
                _origHdr = urp.supportsHDR;
            }

            switch (q)
            {
                case 0:
                    urp.renderScale = 0.72f;
                    urp.msaaSampleCount = 1;
                    SetShadowFlags(urp, false, false);
                    urp.supportsHDR = false;          // Düşük: HDR kapalı (mobil bant genişliği)
                    break;
                case 1:
                    urp.renderScale = 0.85f;
                    urp.msaaSampleCount = 2;
                    urp.shadowDistance = 60f;
                    SetShadowFlags(urp, true, _origSoftShadows);
                    urp.supportsHDR = true;
                    break;
                default:
                    urp.renderScale = 1f;
                    urp.msaaSampleCount = 4;
                    urp.shadowDistance = 100f;
                    SetShadowFlags(urp, true, _origSoftShadows);
                    urp.supportsHDR = true;
                    break;
            }
        }

        private static void SetShadowFlags(UniversalRenderPipelineAsset urp, bool main, bool soft)
        {
            // URP'de bu özelliklerin setter'ı internal; serileştirilmiş alanlar yansımayla yazılır (yalnızca ayar değişince).
            if (MainShadowsField != null) MainShadowsField.SetValue(urp, main);
            if (SoftShadowsField != null) SoftShadowsField.SetValue(urp, soft);
        }

        private static void RestoreAsset()
        {
            if (_asset == null) return;
            _asset.renderScale = _origScale;
            _asset.msaaSampleCount = _origMsaa;
            _asset.shadowDistance = _origShadowDistance;
            SetShadowFlags(_asset, _origMainShadows, _origSoftShadows);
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

        /// <summary>Düşük: ortam ışığı (Flat/Trilight renkleri ve Skybox şiddeti) ×1.15; diğer seviyelerde özgün değer.</summary>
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

        /// <summary>Düşük'te: yönlü ışık gölgesi kapalı (asset alanı yazılamasa da garanti), Bloom ×0.5 (düşük kalite filtre), Vignette ×0.6.</summary>
        private static void ApplyScene(int q)
        {
            bool low = q == 0;

            Light[] lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l.type != LightType.Directional) continue;
                if (!LightShadowOriginals.TryGetValue(l, out LightShadows original))
                {
                    original = l.shadows;
                    LightShadowOriginals[l] = original;
                }
                l.shadows = low ? LightShadows.None : original;
            }

            ApplySecondaryLights(low, lights);
            ApplyAmbient(low);

            if (!low && BloomOriginals.Count == 0 && VignetteOriginals.Count == 0) return;   // yumuşatılmış bir şey yok

            Volume[] volumes = Object.FindObjectsByType<Volume>(FindObjectsSortMode.None);
            for (int i = 0; i < volumes.Length; i++)
            {
                Volume v = volumes[i];
                if (v.sharedProfile == null) continue;
                VolumeProfile profile = v.profile;   // çalışma anı kopyası: profil asset'i değişmez

                if (profile.TryGet(out Bloom bloom))
                {
                    if (!BloomOriginals.TryGetValue(bloom, out float bloomIntensity))
                    {
                        bloomIntensity = bloom.intensity.value;
                        BloomOriginals[bloom] = bloomIntensity;
                        BloomHqOriginals[bloom] = bloom.highQualityFiltering.value;
                    }
                    bloom.intensity.value = low ? bloomIntensity * 0.5f : bloomIntensity;
                    bloom.highQualityFiltering.overrideState = true;
                    bloom.highQualityFiltering.value = !low && BloomHqOriginals[bloom];
                }

                if (profile.TryGet(out Vignette vignette))
                {
                    if (!VignetteOriginals.TryGetValue(vignette, out float vignetteIntensity))
                    {
                        vignetteIntensity = vignette.intensity.value;
                        VignetteOriginals[vignette] = vignetteIntensity;
                    }
                    vignette.intensity.value = low ? vignetteIntensity * 0.6f : vignetteIntensity;
                }
            }
        }
    }
}
