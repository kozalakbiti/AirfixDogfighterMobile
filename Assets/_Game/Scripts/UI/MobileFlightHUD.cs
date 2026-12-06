using System.Collections.Generic;
using AirfixDogfighter.AI;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Mobil uçuş kontrolleri ve HUD. Tüm UI'yı çalışma anında kendisi kurar (sahnede ekstra kurulum gerekmez):
    /// sol alt sanal joystick + gaz kolu, sağ alt ATEŞ/ROKET, merkezde nişangah, alt-ortada Airfix kokpit gösterge paneli
    /// (ZIRH, YAKIT, BİRİNCİL, TEKNO, İKİNCİL, HIZ), sağ üstte Duraklat butonunun altında canlı mini radar.
    /// Bilgisayarda fareyle sürüklenerek de çalışır; klavye girişi AircraftController'da toplanır.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]   // LateUpdate'te nişangah, kameradan (varsayılan 0) sonra konumlansın
    public sealed class MobileFlightHUD : MonoBehaviour
    {
        private const float ReferenceWidth = 1920f;
        private const float ReferenceHeight = 1080f;
        private const float KeyboardThrottleRate = 0.6f;   // Shift / Ctrl: MIN → MAX ≈ 1,7 sn

        [Header("Referanslar")]
        [SerializeField] private AircraftController _aircraft;
        [Tooltip("Boşsa uçağın üzerindeki WeaponSystem kullanılır.")]
        [SerializeField] private WeaponSystem _weapon;
        [Tooltip("Nişangah nişan noktasını takip ederse gerekir. Boşsa Camera.main kullanılır.")]
        [SerializeField] private Camera _camera;

        [Header("Davranış")]
        [Tooltip("İşaretliyse masaüstünde dokunmatik kontroller Ayarlar'dan açılsa bile gizlenir. Kapalıyken masaüstünde Ayarlar → Ekran Kontrolleri belirler.")]
        [SerializeField] private bool _hideTouchControlsOnDesktop;
        // Not: alan adları bilinçli olarak yenilendi — sahnede kayıtlı eski değerler (takip kapalı / 60 m) geçersiz kalsın,
        // yeni varsayılanlar (nişan hattında, 140 m ileride) uygulansın.
        [Tooltip("Açıkken nişangah uçağın burnunun ilerisindeki nişan noktasını takip eder (gövdeyle üst üste binmez); kapalıyken ekran merkezinde sabit.")]
        [SerializeField] private bool _crosshairOnAimLine = true;
        [Tooltip("Nişan noktasının uçağın önündeki mesafesi (m).")]
        [SerializeField] private float _crosshairAimDistance = 140f;
        [Tooltip("Nişangah halkası çapı (1920x1080 referans px). Eskisi 96.")]
        [SerializeField] private float _crosshairSize = 52f;
        [Tooltip("m/s -> gösterim birimi (3.6 = km/h).")]
        [SerializeField] private float _speedDisplayMultiplier = 3.6f;

        [Header("Yerleşim (1920x1080 referans)")]
        [SerializeField] private float _joystickSize = 300f;
        [SerializeField] private Vector2 _joystickPosition = new Vector2(270f, 270f);
        [SerializeField] private float _fireButtonSize = 230f;
        [SerializeField] private Vector2 _fireButtonPosition = new Vector2(-200f, 210f);
        [SerializeField] private float _rocketButtonSize = 150f;
        [SerializeField] private Vector2 _rocketButtonPosition = new Vector2(-430f, 150f);
        [Tooltip("Gaz kolu (kokpit throttle quadrant) merkezi, sol alt köşeye göre: joystick halkasından ayrık.")]
        [SerializeField] private Vector2 _throttleCenter = new Vector2(588f, 270f);
        [Tooltip("Gaz kolu çerçevesi boyutu (genişlik, yükseklik); doku oranı 1:4.")]
        [SerializeField] private Vector2 _throttleFrameSize = new Vector2(104f, 416f);
        [Tooltip("DÜZELT butonu, sağ üst köşeye göre.")]
        [SerializeField] private float _recoverButtonSize = 110f;
        [SerializeField] private Vector2 _recoverButtonPosition = new Vector2(-95f, -250f);

        [Header("Renkler")]
        [SerializeField] private Color _accentColor = new Color(0.55f, 1f, 0.75f, 0.9f);
        [Tooltip("Hedefe kilitlenince nişangah rengi (parlak kırmızı/turuncu). Eski _lockColor sahnede kayıtlıydı: yeni ad = yeni varsayılan.")]
        [SerializeField] private Color _lockedColor = new Color(1f, 0.36f, 0.06f, 1f);
        [SerializeField] private Color _fireColor = new Color(1f, 0.25f, 0.2f, 1f);
        [SerializeField] private Color _rocketColor = new Color(1f, 0.85f, 0.2f, 1f);
        [SerializeField] private Color _recoverColor = new Color(0.75f, 0.75f, 0.8f, 1f);
        [SerializeField] private Color _boostColor = new Color(1f, 0.6f, 0.15f, 1f);
        [Tooltip("Gaz kolu gösterge ışığı / kademe renkleri: MIN (fren) → 50% (seyir) → MAX (turbo).")]
        [SerializeField] private Color _throttleMinColor = new Color(0.28f, 0.62f, 1f, 1f);
        [SerializeField] private Color _throttleMidColor = new Color(0.96f, 0.96f, 0.94f, 1f);
        [SerializeField] private Color _throttleMaxColor = new Color(1f, 0.36f, 0.12f, 1f);

        [Header("Jiroskop (telefon eğimi) — Ayarlar'da açılır")]
        [Tooltip("Kalibre edilen nötr açıya göre tam sağ/sol dönüş için gereken yan yatırma (derece).")]
        [SerializeField] private float _gyroRollRange = 30f;
        [Tooltip("Tam burun yukarı/aşağı için gereken öne/arkaya eğim (derece).")]
        [SerializeField] private float _gyroPitchRange = 25f;
        [Tooltip("El titremesi ölü bölgesi (normalize eksen değeri).")]
        [SerializeField] private float _gyroDeadZone = 0.04f;
        [Tooltip("Sensör yumuşatma (1/sn). Yüksek = daha hızlı tepki, daha çok titreme.")]
        [SerializeField] private float _gyroSmoothing = 12f;
        [Tooltip("Kalibrasyonda nötr açının ortalandığı süre (sn): tek/eski sensör örneği referans olmasın, eksen kaymasın.")]
        [SerializeField] private float _gyroSettleTime = 0.25f;
        [Tooltip("Çıkış (sanal çubuk) yumuşatma (1/sn): kalibrasyon ve küçük titremelerde ani sıçrama olmaz.")]
        [SerializeField] private float _gyroOutputSmoothing = 10f;

        [Header("Yakıt göstergesi")]
        [SerializeField] private Color _fuelColor = new Color(0.35f, 0.9f, 0.5f, 1f);
        [SerializeField] private Color _fuelLowColor = new Color(1f, 0.72f, 0.18f, 1f);
        [SerializeField] private Color _fuelCriticalColor = new Color(1f, 0.25f, 0.2f, 1f);

        [Header("Kokpit paneli (alt-orta)")]
        [SerializeField] private Color _cockpitGold = new Color(0.86f, 0.68f, 0.3f, 1f);
        [Tooltip("Dijital sayaç (LCD) rakam rengi.")]
        [SerializeField] private Color _lcdColor = new Color(1f, 0.74f, 0.26f, 1f);
        [SerializeField] private Color _armorColor = new Color(0.4f, 0.92f, 0.45f, 1f);

        [Header("Mini radar (sağ üst, Duraklat altında)")]
        [SerializeField] private float _radarSize = 240f;
        [Tooltip("Sağ üst köşeye göre radar merkezi. Duraklat butonu (-430, -80), 100 px.")]
        [SerializeField] private Vector2 _radarPosition = new Vector2(-430f, -262f);
        // Yeni ad (eski _radarRange = 450 sahnede kayıtlıydı): yakınlaştırılmış çevre radarı varsayılanı geçerli olur.
        [Tooltip("Yakınlaştırılmış radar: ekran kenarına karşılık gelen dünya mesafesi (birim). ~55 = oda + kapı + koridor.")]
        [SerializeField] private float _radarZoomRange = 55f;
        [Tooltip("Blip konum güncellemesi (Hz). Kat planı her kare kayar / döner.")]
        [SerializeField] private float _radarRefreshRate = 20f;
        [SerializeField] private Color _radarColor = new Color(0.35f, 1f, 0.45f, 1f);
        [Tooltip("Kat planı çizgilerinin opaklığı (fosfor yeşili, _radarColor tonunda).")]
        [SerializeField, Range(0f, 1f)] private float _radarPlanAlpha = 0.9f;
        [Tooltip("1. ↔ 2. kat planı geçiş süresi (sn).")]
        [SerializeField] private float _radarFloorFade = 0.35f;

        private VirtualJoystick _joystick;
        private System.Action _onControlsChanged;
        private System.Action _onGyroCalibrate;
        private System.Action _onRespawned;

        private bool _gyroActive;
        private bool _gyroLegacy;              // eski Input Manager yolu (Input.gyro / Input.acceleration)
        private bool _gyroHasSample;
        private bool _gyroCalibratePending;
        private float _gyroGain = 1f;          // Joystick Hassasiyeti × Jiroskop çarpanı
        private Vector3 _gyroGravity;          // filtrelenmiş yerçekimi yönü, ekran uzayında (birim)
        private Quaternion _gyroCalibration = Quaternion.identity;
        private float _gyroSettleTimer;        // >0: nötr açı ortalanıyor (çıkış 0'a yumuşar)
        private Vector3 _gyroSettleSum;
        private Vector2 _gyroStick;            // yumuşatılmış çıkış
        private Slider _throttle;

        private const float FuelLowThreshold = 0.3f;
        private const float FuelCriticalThreshold = 0.12f;
        private Text _fuelText;
        private GameObject _fuelWarning;

        // ---- Kokpit alt paneli (1920x1080 referans px)
        private const float CockpitWidth = 784f;
        private const float CockpitHeight = 184f;
        private const float CockpitCell = 122f;
        private const float CockpitBottom = 10f;
        private const float DialHalfSweep = 120f;   // analog kadran: -120° (boş/0) … +120° (dolu/maks)
        private const float AmmoLowFraction = 0.15f;
        private RectTransform _cockpit;
        private float _lastCockpitWidth = -1f;
        private bool _touchVisible;
        private Image _armorNeedleImage;
        private Text _armorText;
        private int _lastArmor = int.MinValue;
        private int _lastArmorBand = -1;
        private Image _fuelNeedleImage;
        private Image _ammoNeedleImage;
        private Text _ammoText;
        private int _lastAmmo = int.MinValue;
        private int _lastAmmoBand = -1;
        private Text _techLevelText;
        private Text _techStarsText;
        private bool _techDirty = true;
        private System.Action _onTechChanged;
        private Image[] _rocketPips;
        private Text _rocketText;
        private int _lastRockets = int.MinValue;
        private float _speedDialMax = 1f;

        // ---- Analog ibreler: yaylı-sönümlü (hafif aşmalı) gerçek gösterge hareketi; durgunken transform'a dokunulmaz
        private const int NeedleArmor = 0, NeedleFuel = 1, NeedleAmmo = 2, NeedleSpeed = 3;
        private struct NeedleState
        {
            public RectTransform Rect, Shadow;
            public float Angle, Velocity, Target, Written;
        }
        private readonly NeedleState[] _needles = new NeedleState[4];
        private const float NeedleStiffness = 170f;   // ω² (1/sn²)
        private const float NeedleDamping = 18f;      // ζ ≈ 0.7 → ≈ %4 aşma, sonra oturur

        // ---- Kokpit camında ara sıra kayan ışık yansıması (kendi alt Canvas'ında; yalnızca kayarken yeniden çizilir)
        private RectTransform _glint;
        private float _glintTimer = 2.5f;
        private float _glintTravel;
        private const float GlintInterval = 7f, GlintDuration = 1.1f;
        private Texture2D _starTexture;
        private Sprite _starSprite;
        private readonly List<Object> _artAssets = new List<Object>(32);   // prosedürel kokpit/radar doku ve sprite kayıtları

        private static readonly string[] Pad2Cache = new string[100];
        private static readonly string[] Pad3Cache = new string[1000];
        private static readonly string[] Pad4Cache = new string[10000];

        // ---- Mini radar
        private const int RadarEnemyBlips = 16;
        private const int RadarGroundBlips = 24;
        private const int RadarStarBlips = 32;
        private const int RadarPickupBlips = 16;
        private RectTransform _radarRoot;
        private RectTransform _radarSweep;
        private RectTransform _radarNorth;
        private RectTransform _radarNorthLabel;
        private Image[] _enemyBlips, _groundBlips, _starBlips, _pickupBlips;
        private int _enemyBlipCount, _groundBlipCount, _starBlipCount, _pickupBlipCount;
        private readonly Vector3[] _rewardPositions = new Vector3[RadarStarBlips + RadarPickupBlips];
        private readonly bool[] _rewardIsStar = new bool[RadarStarBlips + RadarPickupBlips];
        private Vector3 _radarHeading = Vector3.forward;
        private float _radarTimer;

        // Kat planı (Resources/Radar, "Airfix/14" pişirir): dairesel maske içinde döner pivot + kayan ofset, iki kat dokusu
        private RadarPlanInfo _planInfo;
        private RectTransform _planPivot;
        private RectTransform _planOffset;
        private readonly RawImage[] _planFloors = new RawImage[2];
        private float _planBlend = -1f;         // 0 = 1. kat, 1 = 2. kat (geçişte arada)
        private float _planScale;               // piksel / dünya birimi
        private Vector2 _planLastOffset = new Vector2(float.NaN, float.NaN);
        private float _planLastYaw = float.NaN;
        private int _lastFuelPercent = -1;
        private int _lastFuelBand = -1;
        private bool _lastFuelWarning;
        private Texture2D _throttleFrameTex, _throttleFillTex, _throttleHandleTex;
        private Sprite _throttleFrameSprite, _throttleFillSprite, _throttleHandleSprite;

        // Gaz kolu çerçeve dokusundaki yerleşim (0–1, doku ve UI aynı oranları kullanır)
        private const float ThrottleSlotBottom = 0.09f;
        private const float ThrottleSlotTop = 0.83f;
        private const float ThrottleSlotHalfWidth = 0.05f;
        private const float ThrottleHeaderBottom = 0.885f;
        private const float ThrottleHeaderTop = 0.965f;
        private HoldButton _fireButton;
        private HoldButton _rocketButton;
        private HoldButton _recoverButton;
        private Image _rocketCooldownFill;
        private Image[] _crosshairImages;
        private RectTransform _canvasRect;
        private RectTransform _safeArea;
        private RectTransform _crosshair;
        private Text _speedText;
        private Image _boostFill;

        private Texture2D _discTexture;
        private Texture2D _ringTexture;
        private Texture2D _thinRingTexture;
        private Sprite _thinRingSprite;
        private Texture2D _solidTexture;
        private Sprite _discSprite;
        private Sprite _ringSprite;
        private Sprite _solidSprite;
        private Font _font;

        private int _lastSpeed = int.MinValue;
        private bool _lastBoosting;
        private bool _lastLocked;
        private Image _lockGlow;
        private TMPro.TMP_Text _lockLabel;
        private bool _lastRocketPressed;
        private bool _lastRecoverPressed;
        private bool _lastRocketReady = true;
        private Rect _lastSafeArea;

        private void Awake()
        {
            if (_aircraft == null) _aircraft = FindAnyObjectByType<AircraftController>();
            if (_camera == null) _camera = Camera.main;
            if (_weapon == null && _aircraft != null) _weapon = _aircraft.GetComponent<WeaponSystem>();

            EnsureEventSystem();
            CreateSprites();
            BuildHud();
            _onControlsChanged = ApplyControlSettings;
            _onGyroCalibrate = RequestGyroCalibration;
            _onRespawned = OnAircraftRespawned;
            _onTechChanged = MarkTechDirty;
        }

        private void OnEnable()
        {
            ApplyControlSettings();
            GameSettings.ControlsChanged += _onControlsChanged;
            GameSettings.GyroCalibrationRequested += _onGyroCalibrate;
            if (_aircraft != null) _aircraft.Respawned += _onRespawned;
            TechLevelManager.Changed += _onTechChanged;
            TechLevelManager.LevelUp += OnTechLevelUp;
            LocalizationManager.OnLanguageChanged += _onTechChanged;   // "SV 1/5" ↔ "LV 1/5", "MAKS" ↔ "MAX"
            _techDirty = true;
        }

        private void MarkTechDirty() => _techDirty = true;
        private void OnTechLevelUp(int level) => _techDirty = true;

        private void OnDisable()
        {
            TechLevelManager.Changed -= _onTechChanged;
            TechLevelManager.LevelUp -= OnTechLevelUp;
            LocalizationManager.OnLanguageChanged -= _onTechChanged;
            GameSettings.ControlsChanged -= _onControlsChanged;
            GameSettings.GyroCalibrationRequested -= _onGyroCalibrate;
            if (_aircraft != null) _aircraft.Respawned -= _onRespawned;
            SetGyroActive(false);   // pil: HUD kapalıyken sensör çalışmasın
        }

        // Kontrol ayarlarını uygula (açılışta + ana menü / duraklat Ayarlar'da değişince; her kare değil).
        private void ApplyControlSettings()
        {
            // Yukarı/Aşağı Ters uçakta joystick + klavye + gamepad + jiroskop toplamına uygulanır
            if (_aircraft != null) _aircraft.SetPlayerInvertY(GameSettings.InvertY);
            _gyroGain = GameSettings.JoystickSensitivity * GameSettings.GyroSensitivity;
            bool gyro = GameSettings.GyroEnabled;
            if (gyro != _gyroActive) SetGyroActive(gyro);
            SetTouchControlsVisible(WantsTouchControls());
        }

        /// <summary>
        /// Telefonda dokunmatik kontroller her zaman görünür. Bilgisayarda Ayarlar → "Ekran Kontrolleri" (varsayılan kapalı:
        /// klavye + fare yeterli, ekran kalabalık olmaz). Inspector'daki _hideTouchControlsOnDesktop masaüstünde zorla gizler.
        /// </summary>
        private bool WantsTouchControls()
        {
            if (Application.isMobilePlatform) return true;
            return GameSettings.TouchControls && !_hideTouchControlsOnDesktop;
        }

        /// <summary>Joystick, gaz kolu ve ATEŞ / ROKET / DÜZELT görünürlüğü (ayar değişince; her kare değil). Gaz kolu gizliyken de değeri kullanılır.</summary>
        private void SetTouchControlsVisible(bool visible)
        {
            if (_joystick == null || visible == _touchVisible) return;
            _touchVisible = visible;
            _joystick.gameObject.SetActive(visible);
            _throttle.gameObject.SetActive(visible);
            _fireButton.gameObject.SetActive(visible);
            _rocketButton.gameObject.SetActive(visible);
            _recoverButton.gameObject.SetActive(visible);
            _lastCockpitWidth = -1f;   // kokpit paneli yeni boşluğa göre yeniden sığdırılsın
        }

        /// <summary>
        /// Klavye gaz kolu (bilgisayar): Shift basılıyken gaz artar, Ctrl basılıyken azalır; bırakılınca kol yerinde kalır.
        /// Gaz kolu gizli olsa da aynı Slider değeri uçağa iletilir (pistte MIN başlar → Shift ile kalkış).
        /// </summary>
        private void ReadKeyboardThrottle(float dt)
        {
#if ENABLE_INPUT_SYSTEM
            UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            float dir = 0f;
            if (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed) dir += 1f;
            if (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) dir -= 1f;
            if (dir != 0f) _throttle.SetValueWithoutNotify(Mathf.Clamp01(_throttle.value + dir * KeyboardThrottleRate * dt));
#endif
        }

        // ---------------------------------------------------------------- Jiroskop / ivmeölçer (telefon eğimi)

        private void RequestGyroCalibration()
        {
            if (_gyroActive) _gyroCalibratePending = true;
        }

        // Uygulama arka plandan dönünce telefon farklı açıda tutuluyor olabilir: mevcut duruş yeni nötr
        private void OnApplicationFocus(bool focus)
        {
            if (focus) RequestGyroCalibration();
        }

        /// <summary>
        /// Sensörü aç/kapat. Öncelik: eski Input Manager etkinse Input.gyro (SystemInfo.supportsGyroscope), yoksa Input.acceleration;
        /// proje yalnızca yeni Input System kullanıyorsa (Input.gyro orada istisna fırlatır) GravitySensor, yoksa Accelerometer.
        /// Açılınca ilk geçerli örnekte kalibre edilir (sahne başı / ayar açıldığı an).
        /// </summary>
        private void SetGyroActive(bool on)
        {
            _gyroActive = on;
            _gyroHasSample = false;
            _gyroCalibratePending = on;
            _gyroSettleTimer = 0f;
            _gyroStick = Vector2.zero;
            _gyroLegacy = false;

#if ENABLE_LEGACY_INPUT_MANAGER
            if (SystemInfo.supportsGyroscope)
            {
                Input.gyro.enabled = on;
                _gyroLegacy = on;
            }
            else if (SystemInfo.supportsAccelerometer)
            {
                _gyroLegacy = on;
            }
#endif
#if ENABLE_INPUT_SYSTEM
            if (!_gyroLegacy)
            {
                SetSensorEnabled(UnityEngine.InputSystem.GravitySensor.current, on);
                SetSensorEnabled(UnityEngine.InputSystem.Accelerometer.current, on);
            }
#endif
        }

#if ENABLE_INPUT_SYSTEM
        private static void SetSensorEnabled(UnityEngine.InputSystem.InputDevice device, bool on)
        {
            if (device == null || device.enabled == on) return;
            if (on) UnityEngine.InputSystem.InputSystem.EnableDevice(device);
            else UnityEngine.InputSystem.InputSystem.DisableDevice(device);
        }
#endif

        /// <summary>Yerçekimi vektörünü ekran uzayında okur (x sağ, y yukarı, z ekrandan oyuncuya). Veri yoksa false.</summary>
        private bool TryReadGravity(out Vector3 g)
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            if (_gyroLegacy)
            {
                g = DeviceToScreen(SystemInfo.supportsGyroscope ? Input.gyro.gravity : Input.acceleration);
                return g.sqrMagnitude > 0.01f;
            }
#endif
#if ENABLE_INPUT_SYSTEM
            var gravity = UnityEngine.InputSystem.GravitySensor.current;
            if (gravity != null && gravity.enabled)
            {
                g = gravity.gravity.ReadValue();
            }
            else
            {
                var acc = UnityEngine.InputSystem.Accelerometer.current;
                if (acc == null || !acc.enabled)
                {
                    g = Vector3.zero;
                    return false;
                }
                g = acc.acceleration.ReadValue();
            }
            // Input System ekran yönünü kendisi telafi edebilir; etmiyorsa cihaz → ekran dönüşümü burada
            if (!UnityEngine.InputSystem.InputSystem.settings.compensateForScreenOrientation) g = DeviceToScreen(g);
            return g.sqrMagnitude > 0.01f;
#else
            g = Vector3.zero;
            return false;
#endif
        }

        /// <summary>Cihazın doğal (dikey) eksenlerini mevcut ekran yönüne çevirir (yatay oyun: LandscapeLeft/Right).</summary>
        private static Vector3 DeviceToScreen(Vector3 g)
        {
            switch (Screen.orientation)
            {
                case ScreenOrientation.LandscapeLeft: return new Vector3(-g.y, g.x, g.z);
                case ScreenOrientation.LandscapeRight: return new Vector3(g.y, -g.x, g.z);
                case ScreenOrientation.PortraitUpsideDown: return new Vector3(-g.x, -g.y, g.z);
                default: return g;
            }
        }

        /// <summary>
        /// Telefon eğimini sanal çubuk değerine çevirir (allocation yok).
        /// Otomatik kalibrasyon (jiroskop açılınca / sahne açılınca / Duraklat'tan dönünce / uygulamaya geri gelince / DÜZELT):
        /// filtre sıfırdan başlar, telefonun o anki duruşu _gyroSettleTime boyunca ortalanır ve nötr (0,0) referans ofseti
        /// (Quaternion) olarak kaydedilir; bu sürede çıkış yumuşakça 0'a iner. Sonrasında her örnek bu ofsetle döndürülüp yalnızca
        /// başlangıç açısına göre FARK (delta) kullanılır: sağa/sola yatırma → x (yatış/dönüş), öne eğme → y negatif (burun aşağı).
        /// Sensör ve çıkış ayrı ayrı Lerp ile yumuşatılır. Ölü bölge, kazanç = Joystick Hassasiyeti × jiroskop çarpanı.
        /// </summary>
        private Vector2 ReadGyroStick(float dt)
        {
            if (!TryReadGravity(out Vector3 raw)) return _gyroStick = Vector2.zero;
            raw.Normalize();

            if (_gyroCalibratePending)
            {
                _gyroCalibratePending = false;
                _gyroHasSample = false;               // eski (duraklatma öncesi) filtre değeri referansı bozmasın
                _gyroSettleTimer = Mathf.Max(0.02f, _gyroSettleTime);
                _gyroSettleSum = Vector3.zero;
            }

            if (!_gyroHasSample)
            {
                _gyroGravity = raw;
                _gyroHasSample = true;
            }
            else
            {
                _gyroGravity = Vector3.Lerp(_gyroGravity, raw, 1f - Mathf.Exp(-_gyroSmoothing * dt)).normalized;
            }

            float outputBlend = 1f - Mathf.Exp(-_gyroOutputSmoothing * dt);
            if (_gyroSettleTimer > 0f)
            {
                _gyroSettleSum += raw;
                _gyroSettleTimer -= Mathf.Min(dt, 0.05f);   // arka plandan dönüşteki dev dt pencereyi tek örneğe indirmesin
                if (_gyroSettleTimer <= 0f)
                {
                    // Telefon hangi açıda tutuluyorsa o an "düz uçuş" (nötr ofset)
                    Vector3 neutral = _gyroSettleSum.sqrMagnitude > 0.0001f ? _gyroSettleSum.normalized : _gyroGravity;
                    _gyroCalibration = Quaternion.FromToRotation(neutral, Vector3.down);
                    _gyroGravity = neutral;
                }
                _gyroStick = Vector2.Lerp(_gyroStick, Vector2.zero, outputBlend);
                return _gyroStick;
            }

            Vector3 g = _gyroCalibration * _gyroGravity;   // nötre göre fark
            float roll = Mathf.Asin(Mathf.Clamp(g.x, -1f, 1f)) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(g.z, -1f, 1f)) * Mathf.Rad2Deg;

            float x = ApplyGyroDeadZone(roll / _gyroRollRange) * _gyroGain;
            float y = ApplyGyroDeadZone(pitch / _gyroPitchRange) * _gyroGain;
            var target = new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
            _gyroStick = Vector2.Lerp(_gyroStick, target, outputBlend);
            return _gyroStick;
        }

        private float ApplyGyroDeadZone(float v)
        {
            float a = Mathf.Abs(v);
            if (a <= _gyroDeadZone) return 0f;
            return Mathf.Sign(v) * Mathf.InverseLerp(_gyroDeadZone, 1f, Mathf.Min(a, 1f));
        }

        private void OnDestroy()
        {
            DestroySafe(_discSprite);
            DestroySafe(_ringSprite);
            DestroySafe(_thinRingSprite);
            DestroySafe(_thinRingTexture);
            DestroySafe(_throttleFrameSprite);
            DestroySafe(_throttleFillSprite);
            DestroySafe(_throttleHandleSprite);
            DestroySafe(_throttleFrameTex);
            DestroySafe(_throttleFillTex);
            DestroySafe(_throttleHandleTex);
            DestroySafe(_solidSprite);
            DestroySafe(_starSprite);
            DestroySafe(_starTexture);
            for (int i = 0; i < _artAssets.Count; i++) DestroySafe(_artAssets[i]);
            _artAssets.Clear();
            DestroySafe(_discTexture);
            DestroySafe(_ringTexture);
            DestroySafe(_solidTexture);
        }

        private void Update()
        {
            ApplySafeArea();
            FitCockpit();

            if (_aircraft == null) return;

            // Jiroskop kapalıyken birebir eski davranış (yalnızca joystick). Açıkken joystick dokunulunca ek kontrol olarak toplanır.
            Vector2 stick = _joystick.Value;
            if (_gyroActive)
            {
                Vector2 tilt = ReadGyroStick(Time.unscaledDeltaTime);
                stick.x = Mathf.Clamp(stick.x + tilt.x, -1f, 1f);
                stick.y = Mathf.Clamp(stick.y + tilt.y, -1f, 1f);
            }
            // Turbo/fren butonları yok: hız dikey gaz kolundan (0 fren … 0.5 seyir … 1 turbo); kol bırakıldığı yerde kalır.
            _aircraft.SetMobileInput(stick, false, false);
            ReadKeyboardThrottle(Time.deltaTime);
            _aircraft.SetMobileThrottle(_throttle.value);

            // DÜZELT: basıldığı ilk karede sıkışma kurtarma + telefonun mevcut eğimi yeni nötr (kalibrasyon).
            bool recoverPressed = _recoverButton.IsPressed;
            if (recoverPressed && !_lastRecoverPressed)
            {
                _aircraft.Recover();
                RequestGyroCalibration();
            }
            _lastRecoverPressed = recoverPressed;

            UpdateWeapons();
            UpdateReadouts();
            UpdateRadar();
        }

        // Kamera (ChaseCameraController.LateUpdate) hareket ettikten sonra: nişangah titremesin
        private void LateUpdate()
        {
            if (_aircraft != null) UpdateCrosshair();
        }

        private void UpdateWeapons()
        {
            if (_weapon == null) return;

            _weapon.SetMobileFire(_fireButton.IsPressed);

            // Roket: basıldığı ilk karede tek atış isteği.
            bool rocketPressed = _rocketButton.IsPressed;
            if (rocketPressed && !_lastRocketPressed) _weapon.RequestRocket();
            _weapon.SetMobileRocketHeld(rocketPressed);   // kilit yalnızca ATEŞ / ROKET basılıyken
            _lastRocketPressed = rocketPressed;

            // Cooldown göstergesi (Image yalnızca değer değişince yeniden çizilir).
            _rocketCooldownFill.fillAmount = _weapon.RocketCooldown01;

            bool ready = _weapon.IsRocketReady;
            if (ready != _lastRocketReady)
            {
                _lastRocketReady = ready;
                Color normal = _rocketColor;
                normal.a = ready ? 0.45f : 0.2f;
                Color pressed = _rocketColor;
                pressed.a = 0.85f;
                _rocketButton.SetColors(normal, pressed);
            }

            bool locked = _weapon.HasAimTarget;
            if (locked != _lastLocked)
            {
                _lastLocked = locked;
                Color color = locked ? _lockedColor : _accentColor;
                for (int i = 0; i < _crosshairImages.Length; i++) _crosshairImages[i].color = color;
                _crosshair.localScale = locked ? new Vector3(0.85f, 0.85f, 1f) : Vector3.one;
                // "Kilitlendi" geri bildirimi: dış parıltı halkası + KİLİTLENDİ yazısı (yalnızca durum değişince)
                _lockGlow.enabled = locked;
                _lockLabel.enabled = locked;
            }
        }

        // ---------------------------------------------------------------- Runtime güncelleme

        /// <summary>Kokpit göstergeleri: metin/dolum yalnızca değer değişince, ibreler yalnızca açı 0.5°'den fazla değişince.</summary>
        private void UpdateReadouts()
        {
            // HIZ: analog ibre + dijital km/h
            float speedValue = _aircraft.CurrentSpeed * _speedDisplayMultiplier;
            int speed = Mathf.RoundToInt(speedValue);
            if (speed != _lastSpeed)
            {
                _lastSpeed = speed;
                _speedText.text = Padded(speed, 4);
            }
            SetNeedleTarget(NeedleSpeed, Mathf.Clamp01(speedValue / _speedDialMax));

            _boostFill.fillAmount = _aircraft.BoostEnergy01;
            bool boosting = _aircraft.IsBoosting;
            if (boosting != _lastBoosting)
            {
                _lastBoosting = boosting;
                _boostFill.color = boosting ? Color.white : _boostColor;
            }

            // ZIRH: analog ibre (yeşil/amber/kırmızı bölgeli kadran) + dijital sayaç
            float maxHealth = Mathf.Max(1f, _aircraft.MaxHealth);
            int armor = Mathf.CeilToInt(Mathf.Max(0f, _aircraft.Health));
            if (armor != _lastArmor)
            {
                _lastArmor = armor;
                float h01 = Mathf.Clamp01(armor / maxHealth);
                _armorText.text = Padded(armor, 4);
                SetNeedleTarget(NeedleArmor, h01);
                int band = h01 <= 0.25f ? 0 : h01 <= 0.5f ? 1 : 2;
                if (band != _lastArmorBand)
                {
                    _lastArmorBand = band;
                    Color c = band == 0 ? _fuelCriticalColor : band == 1 ? _fuelLowColor : _armorColor;
                    _armorNeedleImage.color = band == 2 ? NeedleCream : c;
                    _armorText.color = band == 2 ? _lcdColor : c;
                }
            }

            UpdateWeaponGauges();
            if (_techDirty) RefreshTechGauge();
            UpdateFuelReadout();

            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            for (int i = 0; i < _needles.Length; i++) TickNeedle(ref _needles[i], dt);
            UpdateGlint(Time.unscaledDeltaTime);
        }

        /// <summary>Hedef açı: t (0–1) → +120° (boş) … -120° (dolu), saat yönünde artış.</summary>
        private void SetNeedleTarget(int index, float t)
        {
            _needles[index].Target = Mathf.Lerp(DialHalfSweep, -DialHalfSweep, Mathf.Clamp01(t));
        }

        /// <summary>
        /// Yaylı-sönümlü ibre (yarı örtük Euler): değer değişince hafif aşarak oturur. Durgunken (hedefte, hızsız) hiçbir şey
        /// yapılmaz; dönüş yalnızca 0.1°'den fazla değişince yazılır (Canvas gereksiz yeniden çizilmez).
        /// </summary>
        private static void TickNeedle(ref NeedleState n, float dt)
        {
            if (n.Rect == null) return;
            float error = n.Target - n.Angle;
            if (Mathf.Abs(error) < 0.05f && Mathf.Abs(n.Velocity) < 0.5f)
            {
                if (n.Velocity == 0f) return;
                n.Angle = n.Target;
                n.Velocity = 0f;
            }
            else
            {
                n.Velocity += (error * NeedleStiffness - n.Velocity * NeedleDamping) * dt;
                n.Angle += n.Velocity * dt;
                n.Angle = Mathf.Clamp(n.Angle, -DialHalfSweep - 4f, DialHalfSweep + 4f);   // mekanik dayanak pimleri
            }
            if (Mathf.Abs(n.Angle - n.Written) < 0.1f) return;
            n.Written = n.Angle;
            var euler = new Vector3(0f, 0f, n.Angle);
            n.Rect.localEulerAngles = euler;
            if (n.Shadow != null) n.Shadow.localEulerAngles = euler;
        }

        /// <summary>Kokpit camı: her GlintInterval saniyede bir, ince çapraz ışık yansıması panelin üstünden kayar.</summary>
        private void UpdateGlint(float dt)
        {
            if (_glint == null) return;
            if (_glintTimer > 0f)
            {
                _glintTimer -= dt;
                if (_glintTimer > 0f) return;
                _glintTravel = 0f;
                _glint.gameObject.SetActive(true);
            }
            _glintTravel += dt / GlintDuration;
            float span = CockpitWidth * 0.5f + 140f;
            float e = _glintTravel * _glintTravel * (3f - 2f * _glintTravel);   // yumuşak giriş/çıkış
            _glint.anchoredPosition = new Vector2(Mathf.Lerp(-span, span, e), 0f);
            if (_glintTravel >= 1f)
            {
                _glint.gameObject.SetActive(false);
                _glintTimer = GlintInterval;
            }
        }

        private void UpdateWeaponGauges()
        {
            if (_weapon == null) return;

            int ammo = _weapon.Ammo;
            if (ammo != _lastAmmo)
            {
                _lastAmmo = ammo;
                float a01 = Mathf.Clamp01((float)ammo / Mathf.Max(1, _weapon.MaxAmmo));
                _ammoText.text = Padded(ammo, 4);
                SetNeedleTarget(NeedleAmmo, a01);
                int band = ammo <= 0 ? 0 : a01 <= AmmoLowFraction ? 1 : 2;
                if (band != _lastAmmoBand)
                {
                    _lastAmmoBand = band;
                    Color c = band == 0 ? _fuelCriticalColor : band == 1 ? _fuelLowColor : _lcdColor;
                    _ammoNeedleImage.color = band == 2 ? NeedleCream : c;
                    _ammoText.color = c;
                }
            }

            int rockets = _weapon.Rockets;
            if (rockets != _lastRockets)
            {
                _lastRockets = rockets;
                _rocketText.text = Padded(rockets, 2);
                _rocketText.color = rockets <= 0 ? _fuelCriticalColor : _lcdColor;
                Color full = _rocketColor;
                Color empty = new Color(1f, 1f, 1f, 0.12f);
                for (int i = 0; i < _rocketPips.Length; i++) _rocketPips[i].color = i < rockets ? full : empty;
            }
        }

        /// <summary>TEKNO: yalnızca TechLevelManager olayı gelince (yıldız toplandı / seviye atladı).</summary>
        private void RefreshTechGauge()
        {
            _techDirty = false;
            if (_techLevelText == null) return;
            int level = Mathf.Clamp(TechLevelManager.Level, 1, TechLevelManager.MaxLevel);
            // Olay güdümlü (seviye / yıldız / dil değişince; her kare değil): küçük birleştirme kabul edilebilir
            _techLevelText.text = LocalizationManager.F("SV {0}/{1}", level, TechLevelManager.MaxLevel);
            _techStarsText.text = TechLevelManager.IsMax
                ? LocalizationManager.T("MAKS")
                : Padded(TechLevelManager.Stars, 2) + "/" + Padded(TechLevelManager.StarsRequired, 2);
        }

        /// <summary>Yakıt: ibre hedefi, dijital yüzde ve renk yalnızca değişince; uyarı yanıp sönmesi SetActive ile.</summary>
        private void UpdateFuelReadout()
        {
            float fuel = _aircraft.Fuel01;
            SetNeedleTarget(NeedleFuel, fuel);
            int percent = Mathf.CeilToInt(fuel * 100f);
            if (percent != _lastFuelPercent)
            {
                _lastFuelPercent = percent;
                _fuelText.text = Padded(percent, 3);

                int band = fuel <= FuelCriticalThreshold ? 0 : fuel <= FuelLowThreshold ? 1 : 2;
                if (band != _lastFuelBand)
                {
                    _lastFuelBand = band;
                    Color c = band == 0 ? _fuelCriticalColor : band == 1 ? _fuelLowColor : _fuelColor;
                    _fuelNeedleImage.color = band == 2 ? NeedleCream : c;
                    _fuelText.color = band == 2 ? _lcdColor : c;
                }
            }

            bool warning = _aircraft.IsOutOfFuel && Mathf.Repeat(Time.unscaledTime, 1f) < 0.7f;
            if (warning != _lastFuelWarning)
            {
                _lastFuelWarning = warning;
                _fuelWarning.SetActive(warning);
            }
        }

        private void UpdateCrosshair()
        {
            if (!_crosshairOnAimLine || _camera == null) return;

            Transform aircraftTransform = _aircraft.transform;
            Vector3 aimPoint = aircraftTransform.position + aircraftTransform.forward * _crosshairAimDistance;
            Vector3 screen = _camera.WorldToScreenPoint(aimPoint);
            if (screen.z <= 0f) return;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, null, out Vector2 local))
            {
                _crosshair.anchoredPosition = local;
            }
        }

        private void ApplySafeArea()
        {
            Rect safe = Screen.safeArea;
            if (safe == _lastSafeArea || Screen.width <= 0 || Screen.height <= 0) return;

            _lastSafeArea = safe;
            _safeArea.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
            _safeArea.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        }

        /// <summary>Sıfır dolgulu dijital sayaç metni ("0250"); önbellekli, ilk kullanımdan sonra allocation yok.</summary>
        private static string Padded(int value, int digits)
        {
            string[] cache = digits <= 2 ? Pad2Cache : digits == 3 ? Pad3Cache : Pad4Cache;
            value = Mathf.Clamp(value, 0, cache.Length - 1);
            return cache[value] ??= value.ToString(digits <= 2 ? "00" : digits == 3 ? "000" : "0000");
        }

        /// <summary>
        /// Kokpit panelini joystick/gaz kolu (sol) ile ROKET/ATEŞ butonları (sağ) arasındaki boşluğa ortalar; boşluk dar
        /// ekranlarda (4:3 tablet) panel küçülür, hiçbir kontrolle çakışmaz. Yalnızca güvenli alan genişliği değişince çalışır.
        /// </summary>
        private void FitCockpit()
        {
            if (_cockpit == null) return;
            float width = _safeArea.rect.width;
            if (width <= 0f || Mathf.Approximately(width, _lastCockpitWidth)) return;
            _lastCockpitWidth = width;

            float left = 24f, right = 24f;
            if (_touchVisible)
            {
                left = Mathf.Max(_joystickPosition.x + _joystickSize * 0.5f, _throttleCenter.x + _throttleFrameSize.x * 0.5f) + 18f;
                right = Mathf.Max(-_rocketButtonPosition.x + _rocketButtonSize * 0.5f, -_fireButtonPosition.x + _fireButtonSize * 0.5f) + 18f;
            }
            float available = Mathf.Max(160f, width - left - right);
            float scale = Mathf.Min(1f, available / CockpitWidth);
            _cockpit.localScale = new Vector3(scale, scale, 1f);
            _cockpit.anchoredPosition = new Vector2(left + available * 0.5f, CockpitBottom);
        }

        // ---------------------------------------------------------------- Mini radar

        /// <summary>
        /// Yakınlaştırılmış, burun-yukarı çevre radarı: oyuncu ikonu ve öndeki tarama konisi merkezde sabit; ~_radarZoomRange
        /// birim yarıçaplı yakın çevrenin mimari kat planı (duvar, kapı açıklığı, merdiven, küvet / mutfak sınırları) uçağın
        /// konumuna ve yönüne (yaw) göre HER KARE kayar ve döner — yalnızca iki RectTransform (ofset + pivot) değişir, doku
        /// yeniden çizilmez. Kat: uçak y &lt; FloorSplit (32) → 1. kat planı, üstü → 2. kat planı (yumuşak geçiş).
        /// Blipler _radarRefreshRate Hz'de ve aynı ölçekte: kırmızı üçgen düşman uçağı (menzil dışıysa kenarda soluk), turuncu
        /// elmas yer hedefi, altın nokta yıldız / güçlendirme (bu ikisi yalnızca menzil içinde ve aynı katta).
        /// Havuzlanmış Image'lar, indeksli döngü — allocation yok.
        /// </summary>
        private void UpdateRadar()
        {
            if (_radarRoot == null) return;

            Transform t = _aircraft.transform;
            Vector3 origin = t.position;
            Vector3 fwd = t.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 0.0025f) _radarHeading = fwd.normalized;   // dik tırmanışta son yön korunur
            fwd = _radarHeading;
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

            UpdateRadarPlan(origin, yaw);

            _radarTimer -= Time.unscaledDeltaTime;
            if (_radarTimer > 0f) return;
            _radarTimer = 1f / Mathf.Max(1f, _radarRefreshRate);

            var right = new Vector3(fwd.z, 0f, -fwd.x);
            _radarNorth.localEulerAngles = new Vector3(0f, 0f, yaw);
            _radarNorthLabel.localEulerAngles = new Vector3(0f, 0f, -yaw);

            float radius = RadarRadius;
            float scale = radius / Mathf.Max(1f, _radarZoomRange);
            bool upper = IsUpperFloor(origin.y);

            int enemy = 0, ground = 0;
            var targets = TargetRegistry.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                ITargetable target = targets[i];
                if (!TargetRegistry.IsValid(target) || target is DoorSwitchTarget) continue;

                Vector3 aim = target.AimPoint;
                Vector3 d = aim - origin;
                var p = new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, fwd)) * scale;
                float m = p.magnitude;
                bool edge = m > radius;

                if (target is EnemyFighterAI)
                {
                    if (edge) p *= radius / m;   // uzaktaki düşman uçağı: kenarda soluk yön göstergesi
                    if (enemy < _enemyBlips.Length)
                    {
                        Image blip = _enemyBlips[enemy++];
                        PlaceBlip(blip, p, edge);
                        Vector3 v = target.Velocity;
                        float vx = Vector3.Dot(v, right), vy = Vector3.Dot(v, fwd);
                        if (vx * vx + vy * vy > 0.01f) blip.rectTransform.localEulerAngles = new Vector3(0f, 0f, -Mathf.Atan2(vx, vy) * Mathf.Rad2Deg);
                    }
                }
                else if (!edge && IsUpperFloor(aim.y) == upper && ground < _groundBlips.Length)
                {
                    PlaceBlip(_groundBlips[ground++], p, false);   // yer hedefi: yalnızca yakın çevrede ve aynı katta
                }
            }
            HideBlips(_enemyBlips, enemy, ref _enemyBlipCount);
            HideBlips(_groundBlips, ground, ref _groundBlipCount);

            int stars = 0, pickups = 0;
            BreakableRewardSystem rewards = BreakableRewardSystem.Instance;
            int count = rewards != null ? rewards.CopyRewardPositions(_rewardPositions, _rewardIsStar) : 0;
            for (int i = 0; i < count; i++)
            {
                Vector3 d = _rewardPositions[i] - origin;
                var p = new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, fwd)) * scale;
                if (p.sqrMagnitude > radius * radius) continue;   // ödüller yalnızca menzil içinde
                if (IsUpperFloor(_rewardPositions[i].y) != upper) continue;   // ve aynı katta
                if (_rewardIsStar[i])
                {
                    if (stars < _starBlips.Length) PlaceBlip(_starBlips[stars++], p, false);
                }
                else if (pickups < _pickupBlips.Length)
                {
                    PlaceBlip(_pickupBlips[pickups++], p, false);
                }
            }
            HideBlips(_starBlips, stars, ref _starBlipCount);
            HideBlips(_pickupBlips, pickups, ref _pickupBlipCount);
        }

        /// <summary>CRT ekran yarıçapı (bezelin içi, piksel).</summary>
        private float RadarRadius => _radarSize * 0.5f * RadarScreenFrac - 6f;

        private bool IsUpperFloor(float y) => y >= (_planInfo != null ? _planInfo.FloorSplit : 32f);

        /// <summary>
        /// Kat planını her kare konumlar: ofset = -(oyuncunun plan içindeki konumu) × ölçek, pivot açısı = yaw (burun yukarı).
        /// Yalnızca değer gerçekten değişince yazılır; kat geçişinde iki dokunun alfası _radarFloorFade sürede karışır.
        /// </summary>
        private void UpdateRadarPlan(Vector3 position, float yaw)
        {
            if (_planInfo == null || _planOffset == null) return;

            float halfW = _planInfo.Width * _planInfo.Cell * 0.5f, halfH = _planInfo.Height * _planInfo.Cell * 0.5f;
            var offset = new Vector2(-(position.x - _planInfo.MinX - halfW) * _planScale, -(position.z - _planInfo.MinZ - halfH) * _planScale);
            if (float.IsNaN(_planLastOffset.x) || (offset - _planLastOffset).sqrMagnitude > 0.0025f)
            {
                _planOffset.anchoredPosition = offset;
                _planLastOffset = offset;
            }
            if (float.IsNaN(_planLastYaw) || Mathf.Abs(Mathf.DeltaAngle(yaw, _planLastYaw)) > 0.05f)
            {
                _planPivot.localEulerAngles = new Vector3(0f, 0f, yaw);
                _planLastYaw = yaw;
            }

            float target = IsUpperFloor(position.y) ? 1f : 0f;
            if (Mathf.Approximately(_planBlend, target)) return;
            _planBlend = _planBlend < 0f ? target : Mathf.MoveTowards(_planBlend, target, Time.unscaledDeltaTime / Mathf.Max(0.01f, _radarFloorFade));
            SetPlanAlpha(_planFloors[0], 1f - _planBlend);
            SetPlanAlpha(_planFloors[1], _planBlend);
        }

        private void SetPlanAlpha(RawImage image, float k)
        {
            if (image == null) return;
            Color c = _radarColor;
            c.a = _radarPlanAlpha * k;
            image.color = c;
            bool on = k > 0.001f;
            if (image.enabled != on) image.enabled = on;
        }

        private static void PlaceBlip(Image blip, Vector2 position, bool edge)
        {
            blip.rectTransform.anchoredPosition = position;
            if (!blip.enabled) blip.enabled = true;
            float alpha = edge ? 0.4f : 1f;
            Color c = blip.color;
            if (!Mathf.Approximately(c.a, alpha))
            {
                c.a = alpha;
                blip.color = c;
            }
        }

        private static void HideBlips(Image[] blips, int used, ref int previous)
        {
            for (int i = used; i < previous; i++) blips[i].enabled = false;
            previous = used;
        }

        // ---------------------------------------------------------------- UI kurulumu

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;

            var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            var module = go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            module.AssignDefaultActions();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }

        private void BuildHud()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var canvasGo = new GameObject("FlightHUD_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);

            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            canvas.pixelPerfect = false;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            _canvasRect = (RectTransform)canvasGo.transform;

            _safeArea = CreateRect("SafeArea", _canvasRect, Vector2.zero, Vector2.zero, Vector2.zero);
            _safeArea.anchorMin = Vector2.zero;
            _safeArea.anchorMax = Vector2.one;
            _safeArea.sizeDelta = Vector2.zero;

            bool showTouch = WantsTouchControls();
            _touchVisible = showTouch;

            BuildCrosshair();
            BuildCockpit();
            BuildFuelWarning();
            BuildRadar();

            BuildJoystick(showTouch);
            BuildThrottle(showTouch);
            BuildButtons(showTouch);
        }

        /// <summary>
        /// Joystick'in sağında kokpit tipi gaz kolu (uGUI Slider, BottomToTop — mekanik değişmedi). Görseller kodla üretilir:
        /// fırçalanmış antrasit çelik çerçeve + derin sürgü yarığı + iki yanda MIN/50%/MAX kademe çizgileri, yarıkta
        /// maviden beyaza ve turuncu-kırmızıya geçen ince gösterge ışığı, metalik T-kol tutamak (pirinç kavrama şeridi,
        /// dikey tırtıklar, alt gölge). Değer 0.5'te başlar, bırakılınca yerinde kalır; çoklu dokunma ile uyumludur.
        /// </summary>
        private void BuildThrottle(bool visible)
        {
            Vector2 center = new Vector2(0.5f, 0.5f);
            float w = _throttleFrameSize.x, h = _throttleFrameSize.y;

            // Görünmez, biraz daha geniş dokunma alanı = Slider kökü
            Image root = CreateImage("Throttle", _safeArea, Vector2.zero, _throttleCenter, new Vector2(w + 40f, h + 30f), _solidSprite, new Color(0f, 0f, 0f, 0f));
            root.raycastTarget = true;

            // Çerçeve (gölge dokuda; kenar dışı saydam)
            Image frame = CreateImage("Frame", root.rectTransform, center, Vector2.zero, new Vector2(w, h), _throttleFrameSprite, Color.white);

            // Sürgü yarığı = ray. Dolgu yarıkta parlayan ince gösterge ışığı (yarıktan biraz geniş → hafif hale)
            float slotH = (ThrottleSlotTop - ThrottleSlotBottom) * h;
            float slotY = ((ThrottleSlotTop + ThrottleSlotBottom) * 0.5f - 0.5f) * h;
            float slotW = ThrottleSlotHalfWidth * 2f * w;
            RectTransform slot = CreateRect("Slot", frame.rectTransform, center, new Vector2(0f, slotY), new Vector2(slotW, slotH));

            Image fill = CreateImage("Fill", slot, center, Vector2.zero, Vector2.zero, _throttleFillSprite, Color.white);
            RectTransform fillRect = fill.rectTransform;
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.sizeDelta = new Vector2(8f, 0f);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Vertical;
            fill.fillOrigin = (int)Image.OriginVertical.Bottom;

            // Kademe yazıları (çerçevenin sağında, küçük ve keskin TMP)
            float labelX = w * 0.5f + 26f;
            CockpitLabel(frame.rectTransform, "MaxLabel", "MAX", _throttleMaxColor, new Vector2(labelX, (ThrottleSlotTop - 0.5f) * h));
            CockpitLabel(frame.rectTransform, "MidLabel", "50%", _throttleMidColor, new Vector2(labelX, slotY));
            CockpitLabel(frame.rectTransform, "MinLabel", "MIN", _throttleMinColor, new Vector2(labelX, (ThrottleSlotBottom - 0.5f) * h));

            // Başlık plakası: "GAZ" (küçük, geniş harf aralıklı)
            float headerY = -(1f - (ThrottleHeaderBottom + ThrottleHeaderTop) * 0.5f) * h;
            var title = UiFactory.MakeText(frame.rectTransform, "Label", "GAZ", 16, new Color(0.93f, 0.86f, 0.7f, 0.95f), TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0f, headerY), new Vector2(w, 22f));
            title.characterSpacing = 22f;

            // Tutamak alanı = yarık; T-kol tutamak (yarığın ortasına oturur)
            RectTransform handleArea = CreateRect("HandleArea", slot, center, Vector2.zero, Vector2.zero);
            handleArea.anchorMin = Vector2.zero;
            handleArea.anchorMax = Vector2.one;
            handleArea.sizeDelta = Vector2.zero;
            float hw = w * 1.45f;
            Image handle = CreateImage("Handle", handleArea, center, Vector2.zero, new Vector2(hw, hw * 0.5f), _throttleHandleSprite, Color.white);

            _throttle = root.gameObject.AddComponent<Slider>();
            _throttle.transition = Selectable.Transition.None;
            _throttle.navigation = new Navigation { mode = Navigation.Mode.None };
            _throttle.direction = Slider.Direction.BottomToTop;
            _throttle.minValue = 0f;
            _throttle.maxValue = 1f;
            _throttle.wholeNumbers = false;
            _throttle.fillRect = fillRect;
            _throttle.handleRect = handle.rectTransform;
            _throttle.targetGraphic = handle;
            // Pistte başlarken MIN (uçak durur, oyuncu kolu iterek hızlanır); havada başlarken standart seyir hızı
            _throttle.SetValueWithoutNotify(StartThrottle());

            root.gameObject.SetActive(visible);
        }

        private float StartThrottle()
        {
            return _aircraft != null && _aircraft.StartsOnGround ? 0f : 0.5f;
        }

        // Yeniden doğuş pistteyse gaz kolu MIN'e döner (uçak pistte kendiliğinden kalkışa geçmesin)
        private void OnAircraftRespawned()
        {
            if (_throttle != null) _throttle.SetValueWithoutNotify(StartThrottle());
        }

        private static void CockpitLabel(Transform parent, string name, string text, Color color, Vector2 position)
        {
            var t = UiFactory.MakeText(parent, name, text, 13, color, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), position, new Vector2(44f, 18f));
            t.characterSpacing = 6f;
        }

        private void BuildCrosshair()
        {
            Vector2 center = new Vector2(0.5f, 0.5f);
            float s = _crosshairSize;                 // 52 ≈ eski 96'nın %54'ü
            _crosshair = CreateRect("Crosshair", _canvasRect, center, center, new Vector2(s, s));

            // Oranlar eski tasarımla aynı (96'ya göre), çizgiler ince: halka ≈ 2 px, çentikler 2 px
            float k = s / 96f;
            float tickOffset = 34f * k + 12f * k;
            Vector2 horizontalTick = new Vector2(18f * k, 2f);
            Vector2 verticalTick = new Vector2(2f, 18f * k);

            _crosshairImages = new[]
            {
                CreateImage("Ring", _crosshair, center, Vector2.zero, new Vector2(s, s), _thinRingSprite, _accentColor),
                CreateImage("Dot", _crosshair, center, Vector2.zero, new Vector2(5f, 5f), _discSprite, _accentColor),
                CreateImage("TickL", _crosshair, center, new Vector2(-tickOffset, 0f), horizontalTick, _solidSprite, _accentColor),
                CreateImage("TickR", _crosshair, center, new Vector2(tickOffset, 0f), horizontalTick, _solidSprite, _accentColor),
                CreateImage("TickT", _crosshair, center, new Vector2(0f, tickOffset), verticalTick, _solidSprite, _accentColor),
                CreateImage("TickB", _crosshair, center, new Vector2(0f, -tickOffset), verticalTick, _solidSprite, _accentColor)
            };

            // Kilit parıltısı (nişangah renginden bağımsız, yarı saydam turuncu, daha büyük halka) + "KİLİTLENDİ" etiketi
            _lockGlow = CreateImage("LockGlow", _crosshair, center, Vector2.zero, new Vector2(s * 1.55f, s * 1.55f), _thinRingSprite,
                new Color(_lockedColor.r, _lockedColor.g, _lockedColor.b, 0.55f));
            _lockGlow.enabled = false;
            _lockLabel = UiFactory.MakeText(_crosshair, "LockLabel", "KİLİTLENDİ", 18, _lockedColor, TextAnchor.MiddleCenter, center,
                new Vector2(0f, -(s * 0.78f + 14f)), new Vector2(180f, 26f));
            _lockLabel.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            _lockLabel.enabled = false;
        }

        // ---------------------------------------------------------------- Kokpit alt paneli (kurulumda bir kez)

        private const float CellHeight = CockpitHeight - 30f;          // gövde perçin/çerçeve payı içinde yuva yüksekliği
        private const float GaugeY = 6f;                               // yuva merkezine göre gösterge merkezi
        private const float LcdY = -CellHeight * 0.5f + 22f;           // dijital sayaç yuvası merkezi
        private const float DialSize = 88f;
        private static readonly Color NeedleCream = new Color(0.98f, 0.95f, 0.86f, 1f);

        /// <summary>
        /// 3D derinlikli uçak gösterge paneli: yüksek çözünürlüklü (1024×384) fırçalanmış çelik gövde — yuvarlatılmış pah
        /// (sol üst ışıkta speküler kenar), anizotropik parlama bandı, pirinç kakma çizgi + oyuk, yıldız başlı köşe vidaları,
        /// derin alt gölge. Her bölme kabarık çelik çerçeveli çukur yuva (çerçeve yuvanın içine gölge düşürür). Analog
        /// göstergeler: alt gölgeli, tırtıklı/parlatılmış bezelli kadran → renkli bölge yayları → taksimat → yaylı-sönümlü
        /// mızrak ibre (ayrı yumuşak gölgesiyle) → pirinç göbek → bezel iç gölgesi → cam (Fresnel kenar, pencere yansıması,
        /// çapraz parlama, sıcak nokta). Panel camında ara sıra kayan ışık yansıması. Sıra: ZIRH, YAKIT %, BİRİNCİL, TEKNO,
        /// İKİNCİL, HIZ km/h. Kendi alt Canvas'ında; konum/ölçek FitCockpit'te (kontrollerle çakışmaz).
        /// </summary>
        private void BuildCockpit()
        {
            var center = new Vector2(0.5f, 0.5f);
            Image body = CreateImage("CockpitPanel", _safeArea, Vector2.zero, new Vector2(ReferenceWidth * 0.5f, CockpitBottom),
                new Vector2(CockpitWidth, CockpitHeight), _panelSprite, Color.white);
            body.type = Image.Type.Sliced;
            body.pixelsPerUnitMultiplier = PanelBorder / 30f;   // doku kenarı ≈ 30 UI px
            _cockpit = body.rectTransform;
            _cockpit.pivot = new Vector2(0.5f, 0f);
            body.gameObject.AddComponent<Canvas>();

            string[] labels = { "ZIRH", "YAKIT %", "BİRİNCİL", "TEKNO", "İKİNCİL", "HIZ km/h" };
            var cells = new RectTransform[labels.Length];
            float startX = -CockpitCell * labels.Length * 0.5f;
            for (int i = 0; i < labels.Length; i++)
            {
                float x = startX + CockpitCell * (i + 0.5f);
                Image well = CreateImage("Gauge_" + labels[i], _cockpit, center, new Vector2(x, -1f), new Vector2(CockpitCell - 6f, CellHeight), _wellSprite, Color.white);
                well.type = Image.Type.Sliced;
                well.pixelsPerUnitMultiplier = WellBorder / 22f;
                cells[i] = well.rectTransform;
                Text label = CreateText("Label", cells[i], new Vector2(0.5f, 1f), new Vector2(0f, -15f), new Vector2(CockpitCell, 20f),
                    labels[i], 15, TextAnchor.MiddleCenter, _cockpitGold);
                var engrave = label.gameObject.AddComponent<Shadow>();
                engrave.effectColor = new Color(0f, 0f, 0f, 0.9f);
                engrave.effectDistance = new Vector2(1f, -1f);
            }

            BuildArmorGauge(cells[0]);
            BuildFuelGauge(cells[1]);
            BuildAmmoGauge(cells[2]);
            BuildTechGauge(cells[3]);
            BuildRocketGauge(cells[4]);
            BuildSpeedGauge(cells[5]);
            BuildGlint();
        }

        private void BuildArmorGauge(RectTransform cell)
        {
            RectTransform dial = BuildDialFace(cell, true, out float faceR);
            AddZone(dial, faceR, 0f, 0.25f, _fuelCriticalColor);
            AddZone(dial, faceR, 0.25f, 0.5f, _fuelLowColor);
            AddZone(dial, faceR, 0.5f, 1f, _armorColor);
            AddMajorTicks(dial, faceR, 5, false);
            Color sil = _cockpitGold;
            sil.a = 0.7f;
            BuildPlaneSilhouette(dial, new Vector2(0f, -faceR * 0.42f), 0.42f, sil);
            _armorNeedleImage = FinishDial(dial, faceR, NeedleArmor, NeedleCream);
            _armorText = CreateLcd(cell, "0100", "8888");
        }

        private void BuildFuelGauge(RectTransform cell)
        {
            RectTransform dial = BuildDialFace(cell, true, out float faceR);
            AddZone(dial, faceR, 0f, FuelCriticalThreshold, _fuelCriticalColor);
            AddZone(dial, faceR, FuelCriticalThreshold, FuelLowThreshold, _fuelLowColor);
            AddMajorTicks(dial, faceR, 5, true);
            float lr = faceR * 0.52f;
            float rad = DialHalfSweep * Mathf.Deg2Rad;
            CreateText("E", dial, new Vector2(0.5f, 0.5f), new Vector2(-Mathf.Sin(rad), Mathf.Cos(rad)) * lr, new Vector2(14f, 14f), "E", 12, TextAnchor.MiddleCenter, _fuelCriticalColor);
            CreateText("F", dial, new Vector2(0.5f, 0.5f), new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * lr, new Vector2(14f, 14f), "F", 12, TextAnchor.MiddleCenter, NeedleCream);
            _fuelNeedleImage = FinishDial(dial, faceR, NeedleFuel, NeedleCream);
            _fuelText = CreateLcd(cell, "100", "888");
        }

        private void BuildAmmoGauge(RectTransform cell)
        {
            var center = new Vector2(0.5f, 0.5f);
            RectTransform dial = BuildDialFace(cell, true, out float faceR);
            AddZone(dial, faceR, 0f, AmmoLowFraction, _fuelCriticalColor);
            AddZone(dial, faceR, AmmoLowFraction, 1f, new Color(_lcdColor.r, _lcdColor.g, _lcdColor.b, 0.55f));
            AddMajorTicks(dial, faceR, 5, true);
            // Kadran üstünde basılı üç pirinç fişek (gösterge kimliği)
            var brass = new Color(0.9f, 0.68f, 0.3f, 0.9f);
            for (int i = -1; i <= 1; i++)
            {
                Image round = CreateImage("Round", dial, center, new Vector2(i * 7f, -faceR * 0.44f), new Vector2(12f, 4.5f), _barSprite, brass);
                round.rectTransform.localEulerAngles = new Vector3(0f, 0f, 90f);
                CreateImage("Tip", round.rectTransform, new Vector2(1f, 0.5f), new Vector2(1.5f, 0f), new Vector2(4f, 4.5f), _domeSprite, new Color(0.78f, 0.46f, 0.26f, 0.9f));
            }
            _ammoNeedleImage = FinishDial(dial, faceR, NeedleAmmo, NeedleCream);
            _ammoText = CreateLcd(cell, "0250", "8888");
        }

        private void BuildTechGauge(RectTransform cell)
        {
            var center = new Vector2(0.5f, 0.5f);
            RectTransform dial = BuildDialFace(cell, false, out float faceR);
            Vector2 starPos = new Vector2(0f, 6f);
            Color glow = _cockpitGold;
            glow.a = 0.35f;
            CreateImage("StarGlow", dial, center, starPos, new Vector2(64f, 64f), _glowSprite, glow);
            CreateImage("StarShadow", dial, center, starPos + new Vector2(1.5f, -2.5f), new Vector2(40f, 40f), _starSprite, new Color(0f, 0f, 0f, 0.65f));
            CreateImage("Star", dial, center, starPos, new Vector2(40f, 40f), _starSprite, _cockpitGold);
            CreateImage("StarCore", dial, center, starPos + new Vector2(-2f, 2f), new Vector2(19f, 19f), _starSprite, new Color(1f, 0.94f, 0.7f, 0.55f));
            _techLevelText = CreateText("Level", dial, center, new Vector2(0f, -faceR * 0.55f), new Vector2(60f, 16f), string.Empty, 13, TextAnchor.MiddleCenter, NeedleCream);
            var shadow = _techLevelText.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(1f, -1f);
            CreateImage("Shade", dial, center, Vector2.zero, new Vector2(faceR * 2f, faceR * 2f), _dialShadeSprite, Color.white);
            CreateImage("Glass", dial, center, Vector2.zero, new Vector2(faceR * 2f, faceR * 2f), _glassSprite, Color.white);
            _techStarsText = CreateLcd(cell, "00/10", "88/88");
            _techDirty = true;
        }

        private void BuildRocketGauge(RectTransform cell)
        {
            var center = new Vector2(0.5f, 0.5f);
            int count = Mathf.Clamp(_weapon != null ? _weapon.MaxRockets : 8, 1, 12);
            _rocketPips = new Image[count];
            float spacing = 92f / count;
            float width = Mathf.Min(8f, spacing * 0.6f);
            // Kabarık çerçeveli, alt gölgeli fırlatma rafı yuvası
            CreateImage("RackShadow", cell, center, new Vector2(2f, GaugeY - 4f), new Vector2(112f, 70f), _softShadowSprite, new Color(0f, 0f, 0f, 0.55f));
            Image rack = CreateImage("Rack", cell, center, new Vector2(0f, GaugeY), new Vector2(104f, 66f), _lcdSprite, Color.white);
            rack.type = Image.Type.Sliced;
            rack.pixelsPerUnitMultiplier = LcdBorder / 9f;
            for (int i = 0; i < count; i++)
            {
                float x = -46f + spacing * (i + 0.5f);
                // Dikey roket: silindirik gövde (bar dokusu 90° döndürülmüş) + kubbe burun + kanatçık gölgesi
                CreateImage("PipShadow", cell, center, new Vector2(x + 1.5f, GaugeY - 6f), new Vector2(34f, width), _barSprite, new Color(0f, 0f, 0f, 0.5f))
                    .rectTransform.localEulerAngles = new Vector3(0f, 0f, 90f);
                Image pip = CreateImage("RocketPip", cell, center, new Vector2(x, GaugeY - 4f), new Vector2(34f, width), _barSprite, _rocketColor);
                pip.rectTransform.localEulerAngles = new Vector3(0f, 0f, 90f);
                _rocketPips[i] = pip;
                CreateImage("Nose", cell, center, new Vector2(x, GaugeY + 15f), new Vector2(width, width * 1.15f), _domeSprite, new Color(0.78f, 0.78f, 0.8f, 1f));
            }
            Image sheen = CreateImage("Sheen", cell, center, new Vector2(0f, GaugeY), new Vector2(98f, 60f), _rectGlassSprite, Color.white);
            sheen.type = Image.Type.Sliced;
            sheen.pixelsPerUnitMultiplier = 2f;
            _rocketText = CreateLcd(cell, "00", "88");
        }

        private void BuildSpeedGauge(RectTransform cell)
        {
            var center = new Vector2(0.5f, 0.5f);
            _speedDialMax = _aircraft != null ? Mathf.Max(1f, _aircraft.BoostSpeed * _speedDisplayMultiplier * 1.1f) : 400f;
            RectTransform dial = BuildDialFace(cell, true, out float faceR);
            AddZone(dial, faceR, 0.08f, 0.62f, new Color(0.4f, 0.85f, 0.45f, 0.8f));
            AddZone(dial, faceR, 0.62f, 0.9f, _fuelLowColor);
            AddZone(dial, faceR, 0.9f, 1f, _fuelCriticalColor);
            AddMajorTicks(dial, faceR, 7, false);

            // Turbo enerjisi: kadranın alt boşluğunda küçük çukur yuvada ince dolum
            Image slot = CreateImage("BoostSlot", dial, center, new Vector2(0f, -faceR * 0.5f), new Vector2(30f, 9f), _lcdSprite, Color.white);
            slot.type = Image.Type.Sliced;
            slot.pixelsPerUnitMultiplier = LcdBorder / 3f;
            _boostFill = CreateImage("BoostBarFill", slot.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero, _barSprite, _boostColor);
            RectTransform fillRect = _boostFill.rectTransform;
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.sizeDelta = new Vector2(-4f, -4f);
            _boostFill.type = Image.Type.Filled;
            _boostFill.fillMethod = Image.FillMethod.Horizontal;
            _boostFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _boostFill.fillAmount = 1f;

            FinishDial(dial, faceR, NeedleSpeed, NeedleCream);
            _speedText = CreateLcd(cell, "0000", "8888");
        }

        /// <summary>Kadran gövdesi: yuvaya düşen yumuşak alt gölge + bezelli yüz (taksimatlı veya düz). faceR = cam yüz yarıçapı.</summary>
        private RectTransform BuildDialFace(RectTransform cell, bool ticks, out float faceR)
        {
            var center = new Vector2(0.5f, 0.5f);
            var pos = new Vector2(0f, GaugeY);
            CreateImage("DialShadow", cell, center, pos + new Vector2(2.5f, -4f), new Vector2(DialSize * 1.16f, DialSize * 1.16f), _softShadowSprite, new Color(0f, 0f, 0f, 0.75f));
            Image face = CreateImage("Dial", cell, center, pos, new Vector2(DialSize, DialSize), ticks ? _dialSprite : _dialPlainSprite, Color.white);
            faceR = DialSize * 0.5f * DialFaceFrac;
            return face.rectTransform;
        }

        /// <summary>
        /// Kadran yüzüne basılı renkli bölge yayı (t0…t1, 0 = boş/sol alt, 1 = dolu/sağ alt): Radial360 dolum, üst orijinden
        /// saat yönünde; görüntü +120° − t0·240° döndürülerek yay başlangıcı ibre açısına hizalanır.
        /// </summary>
        private void AddZone(RectTransform dial, float faceR, float t0, float t1, Color color)
        {
            float d = faceR * 2f * 0.8f;
            Image arc = CreateImage("Zone", dial, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(d, d), _zoneRingSprite, color);
            arc.type = Image.Type.Filled;
            arc.fillMethod = Image.FillMethod.Radial360;
            arc.fillOrigin = (int)Image.Origin360.Top;
            arc.fillClockwise = true;
            arc.fillAmount = (t1 - t0) * DialHalfSweep * 2f / 360f;
            arc.rectTransform.localEulerAngles = new Vector3(0f, 0f, DialHalfSweep - t0 * DialHalfSweep * 2f);
        }

        /// <summary>Büyük taksimatlar (ince ara çizgiler dokuda, her 10°): -120°…+120° arası eşit; yakıtta ilki kırmızı.</summary>
        private void AddMajorTicks(RectTransform dial, float faceR, int ticks, bool firstRed)
        {
            var center = new Vector2(0.5f, 0.5f);
            float r = faceR - 6.5f;
            for (int i = 0; i < ticks; i++)
            {
                float t = ticks > 1 ? (float)i / (ticks - 1) : 0f;
                float a = Mathf.Lerp(DialHalfSweep, -DialHalfSweep, t);
                var dir = new Vector2(-Mathf.Sin(a * Mathf.Deg2Rad), Mathf.Cos(a * Mathf.Deg2Rad));
                Color tc = firstRed && i == 0 ? _fuelCriticalColor : NeedleCream;
                Image tick = CreateImage("Tick", dial, center, dir * r, new Vector2(2.2f, 8.5f), _solidSprite, tc);
                tick.rectTransform.localEulerAngles = new Vector3(0f, 0f, a);
            }
        }

        /// <summary>
        /// Kadranı tamamlar (üstten sırayla): ibre gölgesi (ayrı pivot, sabit sağ-alt ofset — ibreyle birlikte döner ama
        /// ofseti ekran uzayında kalır) → mızrak ibre (dokuda sırt ışığı, karşı ağırlıklı kuyruk) → pirinç halka + çelik göbek
        /// kapağı → bezel iç gölgesi → cam. İbre durumu _needles[index]'e kaydedilir; açılışta 0'dan değerine "uyanır".
        /// </summary>
        private Image FinishDial(RectTransform dial, float faceR, int index, Color needleColor)
        {
            var center = new Vector2(0.5f, 0.5f);
            float len = faceR * 0.9f;                                   // göbekten uca
            float h = len * NeedleTexH / (NeedleTexH - 2f - NeedlePivotPx);
            float w = h * 0.25f;
            var pivot = new Vector2(0.5f, NeedlePivotPx / NeedleTexH);

            RectTransform shadowPivot = CreateRect("NeedleShadowPivot", dial, center, new Vector2(1.8f, -2.6f), new Vector2(w, h));
            shadowPivot.pivot = pivot;
            shadowPivot.anchoredPosition = new Vector2(1.8f, -2.6f);
            CreateImage("NeedleShadow", shadowPivot, center, Vector2.zero, new Vector2(w, h), _needleShadowSprite, new Color(0f, 0f, 0f, 0.6f));

            RectTransform needle = CreateRect("NeedlePivot", dial, center, Vector2.zero, new Vector2(w, h));
            needle.pivot = pivot;
            needle.anchoredPosition = Vector2.zero;
            Image image = CreateImage("Needle", needle, center, Vector2.zero, new Vector2(w, h), _needleSprite, needleColor);

            CreateImage("HubRing", dial, center, Vector2.zero, new Vector2(15f, 15f), _domeSprite, _cockpitGold);
            CreateImage("HubCap", dial, center, Vector2.zero, new Vector2(8f, 8f), _domeSprite, new Color(0.32f, 0.33f, 0.35f, 1f));
            CreateImage("Shade", dial, center, Vector2.zero, new Vector2(faceR * 2f, faceR * 2f), _dialShadeSprite, Color.white);
            CreateImage("Glass", dial, center, Vector2.zero, new Vector2(faceR * 2f, faceR * 2f), _glassSprite, Color.white);

            // Gölge pivotu ibreyle aynı açıda döner: NeedleState iki dönüşü birlikte yazar (Rect = ibre, gölge alt öğe değil)
            needle.localEulerAngles = shadowPivot.localEulerAngles = new Vector3(0f, 0f, DialHalfSweep);
            _needles[index] = new NeedleState { Rect = needle, Shadow = shadowPivot, Angle = DialHalfSweep, Target = DialHalfSweep, Written = DialHalfSweep };
            return image;
        }

        /// <summary>Kokpit camında kayan çapraz ışık yansıması: kırpılmış (RectMask2D) kendi alt Canvas'ı; başlangıçta gizli.</summary>
        private void BuildGlint()
        {
            var center = new Vector2(0.5f, 0.5f);
            RectTransform clip = CreateRect("GlassGlint", _cockpit, center, new Vector2(0f, -1f), new Vector2(CockpitWidth - 44f, CellHeight));
            clip.gameObject.AddComponent<Canvas>();
            clip.gameObject.AddComponent<RectMask2D>();
            _glint = CreateImage("Streak", clip, center, Vector2.zero, new Vector2(120f, CockpitHeight * 1.7f), _glintSprite, new Color(1f, 0.97f, 0.9f, 0.2f)).rectTransform;
            _glint.localEulerAngles = new Vector3(0f, 0f, -26f);
            _glint.gameObject.SetActive(false);
        }

        /// <summary>Hücrenin altında pirinç pah çerçeveli çukur LCD yuvası: sönük segment izi ("8888") + amber rakamlar.</summary>
        private Text CreateLcd(RectTransform cell, string initial, string ghost)
        {
            const float w = 100f, h = 28f;
            var center = new Vector2(0.5f, 0.5f);
            Image box = CreateImage("Lcd", cell, center, new Vector2(0f, LcdY), new Vector2(w, h), _lcdSprite, Color.white);
            box.type = Image.Type.Sliced;
            box.pixelsPerUnitMultiplier = LcdBorder / 9f;
            Color ghostColor = _lcdColor;
            ghostColor.a = 0.08f;
            CreateText("Ghost", box.rectTransform, center, Vector2.zero, new Vector2(w, h), ghost, 23, TextAnchor.MiddleCenter, ghostColor);
            Text digits = CreateText("Digits", box.rectTransform, center, Vector2.zero, new Vector2(w, h), initial, 23, TextAnchor.MiddleCenter, _lcdColor);
            var glow = digits.gameObject.AddComponent<Shadow>();
            glow.effectColor = new Color(_lcdColor.r, _lcdColor.g * 0.6f, 0f, 0.25f);
            glow.effectDistance = new Vector2(0f, -1f);
            return digits;
        }

        /// <summary>Üstten görünüş uçak silueti (burun yukarı): gövde, kanat, kuyruk, burun.</summary>
        private void BuildPlaneSilhouette(RectTransform parent, Vector2 position, float scale, Color color)
        {
            var center = new Vector2(0.5f, 0.5f);
            RectTransform root = CreateRect("Silhouette", parent, center, position, new Vector2(40f, 40f) * scale);
            CreateImage("Fuselage", root, center, Vector2.zero, new Vector2(6f, 30f) * scale, _solidSprite, color);
            CreateImage("Wing", root, center, new Vector2(0f, 4f) * scale, new Vector2(36f, 6f) * scale, _solidSprite, color);
            CreateImage("Tail", root, center, new Vector2(0f, -13f) * scale, new Vector2(15f, 4f) * scale, _solidSprite, color);
            CreateImage("Nose", root, center, new Vector2(0f, 15f) * scale, new Vector2(8f, 8f) * scale, _discSprite, color);
        }

        /// <summary>Üst-ortada (görev bildirim şeridinin altında) yanıp sönen "YAKIT BİTTİ - YAKIT TOPLA" uyarısı.</summary>
        private void BuildFuelWarning()
        {
            Image warnBg = CreateImage("FuelWarning", _safeArea, new Vector2(0.5f, 1f), new Vector2(0f, -290f), new Vector2(820f, 70f), _solidSprite, new Color(0.12f, 0.02f, 0.02f, 0.75f));
            Text warn = CreateText("Text", warnBg.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(800f, 64f), "YAKIT BİTTİ - YAKIT TOPLA", 40, TextAnchor.MiddleCenter, _fuelCriticalColor);
            var shadow = warn.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.7f);
            shadow.effectDistance = new Vector2(2f, -2f);
            _fuelWarning = warnBg.gameObject;
            _fuelWarning.SetActive(false);
        }

        // ---------------------------------------------------------------- Mini radar kurulumu

        /// <summary>
        /// Gerçekçi kokpit radarı (sağ üst, Duraklat butonunun altında), alttan üste: zümrüt/siyah CRT ekran dokusu (derece
        /// çizgileri, mesafe halkaları, tarama satırları) → yumuşak geçişli dönen tarama konisi → blipler (kırmızı üçgen
        /// düşman uçağı yönüne döner, turuncu elmas yer hedefi, altın parıltılı nokta yıldız/güçlendirme) → merkezde oyuncu →
        /// cam parlaması → fırçalanmış çelik + pirinç vidalı bezel → bezelde dönen "K" (kuzey). Blip havuzları kurulumda bir
        /// kez (Image.enabled ile açılıp kapanır). Kendi alt Canvas'ında.
        /// </summary>
        private void BuildRadar()
        {
            var center = new Vector2(0.5f, 0.5f);
            float s = _radarSize;
            float screen = s * RadarScreenFrac;
            _radarRoot = CreateRect("Radar", _safeArea, Vector2.one, _radarPosition, new Vector2(s, s));
            _radarRoot.gameObject.AddComponent<Canvas>();

            CreateImage("Screen", _radarRoot, center, Vector2.zero, new Vector2(s, s), _radarScreenSprite, Color.white);
            BuildRadarPlan(center);

            // Sabit öne bakan tarama konisi (burun yukarı = uçağın önü); dönmez
            _radarSweep = CreateRect("Sweep", _radarRoot, center, Vector2.zero, new Vector2(s, s));
            CreateImage("Cone", _radarSweep, center, Vector2.zero, new Vector2(s, s), _radarSweepSprite, _radarColor);
            _radarSweep.localEulerAngles = new Vector3(0f, 0f, -12f);   // ~24° iz sola uzanır → koni burnun tam önünde ortalı

            RectTransform layer = CreateRect("Blips", _radarRoot, center, Vector2.zero, new Vector2(s, s));
            _pickupBlips = CreateBlips(layer, RadarPickupBlips, _glowSprite, 10f, new Color(1f, 0.93f, 0.55f, 1f));
            _starBlips = CreateBlips(layer, RadarStarBlips, _glowSprite, 12f, new Color(1f, 0.78f, 0.18f, 1f));
            _groundBlips = CreateBlips(layer, RadarGroundBlips, _diamondSprite, 15f, new Color(1f, 0.55f, 0.1f, 1f));
            _enemyBlips = CreateBlips(layer, RadarEnemyBlips, _triangleSprite, 17f, new Color(1f, 0.16f, 0.12f, 1f));

            BuildPlaneSilhouette(_radarRoot, Vector2.zero, 0.42f, new Color(0.85f, 1f, 0.9f, 1f));
            CreateImage("Shade", _radarRoot, center, Vector2.zero, new Vector2(screen, screen), _dialShadeSprite, Color.white);
            CreateImage("Glass", _radarRoot, center, Vector2.zero, new Vector2(screen, screen), _glassSprite, Color.white);
            CreateImage("Bezel", _radarRoot, center, Vector2.zero, new Vector2(s, s), _radarBezelSprite, Color.white);

            _radarNorth = CreateRect("North", _radarRoot, center, Vector2.zero, new Vector2(s, s));
            Text north = CreateText("K", _radarNorth, center, new Vector2(0f, (screen * 0.5f + s * 0.5f) * 0.5f - 1f), new Vector2(20f, 20f), "K", 14, TextAnchor.MiddleCenter, _cockpitGold);
            var shadow = north.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(1f, -1f);
            _radarNorthLabel = north.rectTransform;

            // Pirinç pah çerçeveli küçük isim plakası
            Image plate = CreateImage("LabelPlate", _radarRoot, new Vector2(0.5f, 0f), new Vector2(0f, -8f), new Vector2(76f, 22f), _lcdSprite, Color.white);
            plate.type = Image.Type.Sliced;
            plate.pixelsPerUnitMultiplier = LcdBorder / 7f;
            Text label = CreateText("Label", _radarRoot, new Vector2(0.5f, 0f), new Vector2(0f, -8f), new Vector2(120f, 18f), "RADAR", 13, TextAnchor.MiddleCenter, _cockpitGold);
            var labelShadow = label.gameObject.AddComponent<Shadow>();
            labelShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            labelShadow.effectDistance = new Vector2(1f, -1f);

            _radarRoot.gameObject.SetActive(_aircraft != null);
        }

        /// <summary>
        /// Kat planı katmanı: dairesel maske (CRT ekranı) → döner pivot (yaw) → kayan ofset → iki kat RawImage'ı
        /// (Resources/Radar/RadarPlan_F1/_F2, beyaz + alfa → _radarColor). Plan yoksa (Airfix/14 çalıştırılmamış) radar eskisi gibi
        /// yalnızca bliplerle çalışır.
        /// </summary>
        private void BuildRadarPlan(Vector2 center)
        {
            var json = Resources.Load<TextAsset>("Radar/RadarPlan");
            Texture2D f1 = Resources.Load<Texture2D>("Radar/RadarPlan_F1");
            Texture2D f2 = Resources.Load<Texture2D>("Radar/RadarPlan_F2");
            if (json == null || f1 == null || f2 == null) return;
            _planInfo = JsonUtility.FromJson<RadarPlanInfo>(json.text);
            if (_planInfo == null || _planInfo.Width <= 0 || _planInfo.Cell <= 0f) { _planInfo = null; return; }

            float radius = RadarRadius;
            _planScale = radius / Mathf.Max(1f, _radarZoomRange);
            Image mask = CreateImage("PlanMask", _radarRoot, center, Vector2.zero, new Vector2(radius * 2f, radius * 2f), _discSprite, Color.white);
            mask.raycastTarget = false;
            mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;

            _planPivot = CreateRect("PlanPivot", mask.rectTransform, center, Vector2.zero, Vector2.zero);
            Vector2 size = new Vector2(_planInfo.Width, _planInfo.Height) * (_planInfo.Cell * _planScale);
            _planOffset = CreateRect("PlanOffset", _planPivot, center, Vector2.zero, size);
            Texture2D[] textures = { f1, f2 };
            for (int i = 0; i < 2; i++)
            {
                var go = new GameObject(i == 0 ? "Floor1" : "Floor2", typeof(RectTransform));
                var rt = (RectTransform)go.transform;
                rt.SetParent(_planOffset, false);
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
                RawImage img = go.AddComponent<RawImage>();
                img.texture = textures[i];
                img.raycastTarget = false;
                _planFloors[i] = img;
                SetPlanAlpha(img, 0f);
            }
            _planBlend = -1f;   // ilk karede geçişsiz doğru kat
        }

        private static Image[] CreateBlips(RectTransform layer, int count, Sprite sprite, float size, Color color)
        {
            var center = new Vector2(0.5f, 0.5f);
            var blips = new Image[count];
            for (int i = 0; i < count; i++)
            {
                blips[i] = CreateImage("Blip", layer, center, Vector2.zero, new Vector2(size, size), sprite, color);
                blips[i].enabled = false;
            }
            return blips;
        }

        private void BuildJoystick(bool visible)
        {
            Vector2 bottomLeft = Vector2.zero;
            float zoneSize = _joystickSize * 1.4f;

            // Görünmez, büyük dokunma alanı
            Image zone = CreateImage("JoystickZone", _safeArea, bottomLeft, _joystickPosition, new Vector2(zoneSize, zoneSize), _discSprite, new Color(1f, 1f, 1f, 0f));
            zone.raycastTarget = true;

            Vector2 center = new Vector2(0.5f, 0.5f);
            CreateImage("Base", zone.rectTransform, center, Vector2.zero, new Vector2(_joystickSize, _joystickSize), _discSprite, new Color(1f, 1f, 1f, 0.08f));
            CreateImage("BaseRing", zone.rectTransform, center, Vector2.zero, new Vector2(_joystickSize, _joystickSize), _ringSprite, new Color(1f, 1f, 1f, 0.35f));
            Image handle = CreateImage("Handle", zone.rectTransform, center, Vector2.zero, new Vector2(_joystickSize * 0.42f, _joystickSize * 0.42f), _discSprite, new Color(1f, 1f, 1f, 0.6f));

            _joystick = zone.gameObject.AddComponent<VirtualJoystick>();
            _joystick.Configure(handle.rectTransform, _joystickSize * 0.5f);

            zone.gameObject.SetActive(visible);
        }

        private void BuildButtons(bool visible)
        {
            // TURBO / FREN butonları kaldırıldı (yerine sol taraftaki dikey gaz kolu); sağda yalnızca ATEŞ, ROKET, DÜZELT.
            _fireButton = CreateHoldButton("FireButton", _fireButtonPosition, _fireButtonSize, "ATEŞ", _fireColor);
            _rocketButton = CreateHoldButton("RocketButton", _rocketButtonPosition, _rocketButtonSize, "ROKET", _rocketColor);

            // Roket cooldown göstergesi: buton üzerinde saat yönünün tersine açılan koyu dilim.
            _rocketCooldownFill = CreateImage("Cooldown", _rocketButton.transform, new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(_rocketButtonSize, _rocketButtonSize), _discSprite, new Color(0f, 0f, 0f, 0.6f));
            _rocketCooldownFill.type = Image.Type.Filled;
            _rocketCooldownFill.fillMethod = Image.FillMethod.Radial360;
            _rocketCooldownFill.fillOrigin = (int)Image.Origin360.Top;
            _rocketCooldownFill.fillClockwise = false;
            _rocketCooldownFill.fillAmount = 0f;
            _rocketCooldownFill.transform.SetSiblingIndex(0); // halka ve yazının altında kalsın

            // DÜZELT: küçük, sağ üstte (yanlışlıkla basılmasın diye ateş bölgesinden uzak).
            _recoverButton = CreateHoldButton("RecoverButton", _recoverButtonPosition, _recoverButtonSize, "DÜZELT", _recoverColor);
            var recoverRect = (RectTransform)_recoverButton.transform;
            recoverRect.anchorMin = Vector2.one;
            recoverRect.anchorMax = Vector2.one;
            // Sağ üst köşe (eski hız/yakıt panelleri kokpite taşındı; radar Duraklat butonunun altında, solda)
            recoverRect.anchoredPosition = _recoverButtonPosition;

            _recoverButton.gameObject.SetActive(visible);
            _fireButton.gameObject.SetActive(visible);
            _rocketButton.gameObject.SetActive(visible);
        }

        private HoldButton CreateHoldButton(string name, Vector2 position, float size, string label, Color color)
        {
            Image image = CreateImage(name, _safeArea, new Vector2(1f, 0f), position, new Vector2(size, size), _discSprite, color);
            image.raycastTarget = true;

            Vector2 center = new Vector2(0.5f, 0.5f);
            CreateImage("Ring", image.rectTransform, center, Vector2.zero, new Vector2(size, size), _ringSprite, new Color(1f, 1f, 1f, 0.7f));
            CreateText("Label", image.rectTransform, center, Vector2.zero, new Vector2(size, 40f), label, Mathf.RoundToInt(size * 0.16f), TextAnchor.MiddleCenter, Color.white);

            HoldButton button = image.gameObject.AddComponent<HoldButton>();
            Color normal = color;
            normal.a = 0.35f;
            Color pressed = color;
            pressed.a = 0.85f;
            button.SetColors(normal, pressed);
            return button;
        }

        // ---------------------------------------------------------------- Yardımcılar

        private static RectTransform CreateRect(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        private static Image CreateImage(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size, Sprite sprite, Color color)
        {
            RectTransform rect = CreateRect(name, parent, anchor, position, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private Text CreateText(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size, string content, int fontSize, TextAnchor alignment, Color color)
        {
            RectTransform rect = CreateRect(name, parent, anchor, position, size);
            if (alignment == TextAnchor.UpperLeft) rect.pivot = new Vector2(0f, 1f);

            var text = rect.gameObject.AddComponent<Text>();
            text.font = _font;
            text.text = content;
            text.fontSize = fontSize;
            text.fontStyle = FontStyle.Bold;
            text.alignment = alignment;
            text.color = color;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            // Sabit kokpit etiketleri (ZIRH, ATEŞ, RADAR, YAKIT BİTTİ…) seçili dilde; dil değişince kendiliğinden güncellenir
            if (LocalizationManager.Has(content)) LocalizedText.Bind(text, content);
            return text;
        }

        private void CreateSprites()
        {
            _discTexture = CreateCircleTexture(128, 0f);
            _ringTexture = CreateCircleTexture(128, 0.86f);
            // Nişangaha özel ince halka: 52 px'te ≈ 2 px çizgi (joystick/buton halkaları kalın kalır)
            _thinRingTexture = CreateCircleTexture(128, 0.93f);
            _thinRingSprite = Sprite.Create(_thinRingTexture, new Rect(0f, 0f, 128f, 128f), new Vector2(0.5f, 0.5f), 100f);
            _solidTexture = CreateSolidTexture();

            _discSprite = Sprite.Create(_discTexture, new Rect(0f, 0f, 128f, 128f), new Vector2(0.5f, 0.5f), 100f);
            _ringSprite = Sprite.Create(_ringTexture, new Rect(0f, 0f, 128f, 128f), new Vector2(0.5f, 0.5f), 100f);
            _solidSprite = Sprite.Create(_solidTexture, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 100f);
            _starTexture = CreateStarTexture(64);
            _starSprite = Sprite.Create(_starTexture, new Rect(0f, 0f, 64f, 64f), new Vector2(0.5f, 0.5f), 100f);
            CreateCockpitArt();

            // Kokpit gaz kolu dokuları (yalnızca kurulumda, bir kez)
            _throttleFrameTex = BuildThrottleFrameTexture();
            _throttleFillTex = BuildThrottleFillTexture();
            _throttleHandleTex = BuildThrottleHandleTexture();
            _throttleFrameSprite = Sprite.Create(_throttleFrameTex, new Rect(0f, 0f, 128f, 512f), new Vector2(0.5f, 0.5f), 100f);
            _throttleFillSprite = Sprite.Create(_throttleFillTex, new Rect(0f, 0f, 32f, 256f), new Vector2(0.5f, 0.5f), 100f);
            _throttleHandleSprite = Sprite.Create(_throttleHandleTex, new Rect(0f, 0f, 256f, 128f), new Vector2(0.5f, 0.5f), 100f);
        }

        // ---------------------------------------------------------------- Kokpit gaz kolu dokuları

        private Color ThrottleGradient(float t)
        {
            return t < 0.5f
                ? Color.Lerp(_throttleMinColor, _throttleMidColor, t * 2f)
                : Color.Lerp(_throttleMidColor, _throttleMaxColor, (t - 0.5f) * 2f);
        }

        /// <summary>128×512: fırçalanmış antrasit çelik gövde, yumuşak alt gölge, eğim (bevel), başlık plakası, vidalar,
        /// derin sürgü yarığı ve iki yanda MIN(mavi)/50%(beyaz)/MAX(turuncu-kırmızı) kademe çizgileri.</summary>
        private Texture2D BuildThrottleFrameTexture()
        {
            const int W = 128, H = 512;
            const float margin = 7f, radius = 16f;
            var px = new Color32[W * H];
            float cx = W * 0.5f;
            float slotHalf = ThrottleSlotHalfWidth * W;
            float slotY0 = ThrottleSlotBottom * H, slotY1 = ThrottleSlotTop * H;
            float headerY0 = ThrottleHeaderBottom * H, headerY1 = ThrottleHeaderTop * H;

            for (int y = 0; y < H; y++)
            {
                float fy = y + 0.5f;
                for (int x = 0; x < W; x++)
                {
                    float fx = x + 0.5f;
                    float d = RoundedRectSdf(fx, fy, margin, margin, W - margin, H - margin, radius);
                    float shadowD = RoundedRectSdf(fx, fy + 4f, margin, margin, W - margin, H - margin, radius);
                    float bodyA = 1f - Sstep(-0.75f, 0.75f, d);
                    float shadowA = (1f - Sstep(-2f, 6f, shadowD)) * 0.6f;

                    // Fırçalanmış çelik: yatay ince çizgiler (y'de hızlı, x'te yavaş değişen gürültü)
                    float v = fy / H;
                    float brushed = Mathf.PerlinNoise(fx * 0.015f + 3.1f, fy * 0.85f) * 0.6f
                                  + Mathf.PerlinNoise(fx * 0.06f + 11f, fy * 2.4f + 7f) * 0.4f;
                    float l = 0.12f + 0.05f * v + (brushed - 0.5f) * 0.07f;

                    // Eğim: kenar bandında üst-sol ışık, alt-sağ gölge (SDF gradyanından yaklaşık normal)
                    float edge = Sstep(-4.5f, -0.5f, d);
                    if (edge > 0f)
                    {
                        float nx = RoundedRectSdf(fx + 1f, fy, margin, margin, W - margin, H - margin, radius) - RoundedRectSdf(fx - 1f, fy, margin, margin, W - margin, H - margin, radius);
                        float ny = RoundedRectSdf(fx, fy + 1f, margin, margin, W - margin, H - margin, radius) - RoundedRectSdf(fx, fy - 1f, margin, margin, W - margin, H - margin, radius);
                        float light = (-0.45f * nx + 0.9f * ny) * 0.5f;            // ışık sol-üstten
                        l += edge * light * 0.16f;
                    }

                    // Başlık plakası (biraz koyu) + altında oyuk çizgi
                    if (fy > headerY0 && fy < headerY1 && d < -6f) l *= 0.72f;
                    float dyHeader = fy - headerY0;
                    if (d < -3f)
                    {
                        if (Mathf.Abs(dyHeader) < 0.9f) l = 0.04f;
                        else if (dyHeader < -0.9f && dyHeader > -2.2f) l += 0.07f;
                    }

                    Color c = new Color(l * 0.97f, l, l * 1.08f, 1f);

                    // Vidalar: başlık plakası ve alt köşeler
                    c = Screw(c, fx, fy, margin + 11f, (headerY0 + headerY1) * 0.5f);
                    c = Screw(c, fx, fy, W - margin - 11f, (headerY0 + headerY1) * 0.5f);
                    c = Screw(c, fx, fy, margin + 11f, margin + 12f);
                    c = Screw(c, fx, fy, W - margin - 11f, margin + 12f);

                    // Kademe çizgileri: yarığın iki yanında, 11 adım (0, 5, 10 büyük)
                    float ax = Mathf.Abs(fx - cx);
                    float tickStart = slotHalf + 7f;
                    for (int k = 0; k <= 10; k++)
                    {
                        bool major = k == 0 || k == 5 || k == 10;
                        float len = major ? 23f : 12f;
                        float half = major ? 1.6f : 1f;
                        float ty = slotY0 + k * 0.1f * (slotY1 - slotY0);
                        float cov = Mathf.Clamp01(half + 0.5f - Mathf.Abs(fy - ty))
                                  * Mathf.Clamp01(ax - tickStart + 0.5f) * Mathf.Clamp01(tickStart + len - ax + 0.5f);
                        if (cov <= 0f) continue;
                        Color tc = k >= 8 ? _throttleMaxColor : k == 5 ? _throttleMidColor : k <= 2 ? _throttleMinColor : new Color(0.55f, 0.56f, 0.6f, 1f);
                        if (!major) tc = Color.Lerp(tc, new Color(0.5f, 0.5f, 0.55f, 1f), 0.35f);
                        c = Color.Lerp(c, tc, cov);
                    }

                    // Derin sürgü yarığı: ortası çok koyu, kenarları daha da koyu; alt-sağ ağızda ince parıltı
                    float sd = RoundedRectSdf(fx, fy, cx - slotHalf, slotY0 - slotHalf, cx + slotHalf, slotY1 + slotHalf, slotHalf);
                    float slotT = 1f - Sstep(-0.7f, 0.7f, sd);
                    if (slotT > 0f)
                    {
                        float inner = 0.012f + 0.035f * Sstep(0f, -slotHalf, sd);   // derinde hafif açık, ağızda koyu
                        c = Color.Lerp(c, new Color(inner, inner, inner * 1.15f, 1f), slotT);
                    }
                    else if (sd < 2.2f && (fx > cx || fy < slotY0))
                    {
                        float lip = 1f - Sstep(0.5f, 2.2f, sd);
                        c += new Color(0.09f, 0.09f, 0.1f, 0f) * lip;
                    }

                    // Gövde + gölge birleşimi (gölge siyah)
                    float a = bodyA + shadowA * (1f - bodyA);
                    float k01 = a > 0.0001f ? bodyA / a : 0f;
                    px[y * W + x] = new Color(c.r * k01, c.g * k01, c.b * k01, a);
                }
            }
            return MakeUiTexture("Throttle_Frame", W, H, px);
        }

        /// <summary>32×256: yarıkta parlayan ince gösterge ışığı; alttan üste mavi → beyaz → turuncu-kırmızı, yatayda yumuşak hale.</summary>
        private Texture2D BuildThrottleFillTexture()
        {
            const int W = 32, H = 256;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                Color g = ThrottleGradient(y / (H - 1f));
                for (int x = 0; x < W; x++)
                {
                    float u = (x + 0.5f) / W * 2f - 1f;
                    float core = Mathf.Exp(-u * u * 40f);
                    float glow = Mathf.Exp(-u * u * 5f) * 0.55f;
                    Color c = Color.Lerp(g, Color.white, core * 0.45f);
                    c.a = Mathf.Clamp01(core + glow);
                    px[y * W + x] = c;
                }
            }
            return MakeUiTexture("Throttle_Fill", W, H, px);
        }

        /// <summary>256×128: kokpit T-kolu — koyu metalik kavrama gövdesi (silindirik ışık + üst parlama), ortada pirinç kavrama
        /// şeridi, iki yanında ince dikey tırtıklar, yarığa inen mil ve yumuşak alt gölge.</summary>
        private static Texture2D BuildThrottleHandleTexture()
        {
            const int W = 256, H = 128;
            const float gx0 = 14f, gx1 = 242f, gy0 = 32f, gy1 = 98f, gr = 24f;
            const float bandY = 65f, bandHalf = 9f, bandX0 = 46f, bandX1 = 210f;
            var px = new Color32[W * H];

            for (int y = 0; y < H; y++)
            {
                float fy = y + 0.5f;
                for (int x = 0; x < W; x++)
                {
                    float fx = x + 0.5f;

                    float gd = RoundedRectSdf(fx, fy, gx0, gy0, gx1, gy1, gr);
                    float gripA = 1f - Sstep(-0.75f, 0.75f, gd);
                    float shadowD = RoundedRectSdf(fx, fy + 10f, gx0 + 4f, gy0, gx1 - 4f, gy1, gr);
                    float shadowA = (1f - Sstep(-3f, 10f, shadowD)) * 0.55f;

                    // Mil (yarığa inen), alta doğru kaybolur
                    float stemHalf = 9f;
                    float sx = Mathf.Abs(fx - 128f);
                    float stemA = Mathf.Clamp01(stemHalf + 0.5f - sx) * (fy < gy0 + 2f ? Sstep(0f, 14f, fy) : 0f);
                    float stemL = 0.1f + 0.16f * (1f - (sx / stemHalf) * (sx / stemHalf));
                    Color stemC = new Color(stemL, stemL, stemL * 1.08f, 1f);

                    // Kavrama gövdesi: dikey silindirik ışık, üstte parlama çizgisi, uçlar koyu
                    float t = Mathf.Clamp01((fy - gy0) / (gy1 - gy0));
                    float l = Mathf.Lerp(0.07f, 0.33f, Mathf.Pow(t, 0.8f));
                    l += 0.28f * Mathf.Exp(-((t - 0.84f) / 0.06f) * ((t - 0.84f) / 0.06f));
                    l += 0.06f * Mathf.Exp(-((t - 0.07f) / 0.05f) * ((t - 0.07f) / 0.05f));
                    float hx = Mathf.Abs(fx - 128f) / 114f;
                    l *= 1f - 0.3f * hx * hx * hx * hx;

                    // Dikey tırtıklar (pirinç şeridin dışında)
                    bool inBand = Mathf.Abs(fy - bandY) < bandHalf + 1f && fx > bandX0 - 1f && fx < bandX1 + 1f;
                    if (!inBand && fx > 34f && fx < 222f && gd < -3f)
                    {
                        int m = (int)fx % 6;
                        if (m < 2) l *= 0.7f;
                        else if (m == 2) l += 0.03f;
                    }
                    if (gd > -1.8f) l *= 0.6f;   // kenar hattı
                    Color gc = new Color(l * 0.96f, l, l * 1.06f, 1f);

                    // Pirinç / altın kavrama şeridi
                    float bd = RoundedRectSdf(fx, fy, bandX0, bandY - bandHalf, bandX1, bandY + bandHalf, 3f);
                    float bandA = 1f - Sstep(-0.6f, 0.6f, bd);
                    if (bandA > 0f)
                    {
                        float tb = Mathf.Clamp01((fy - (bandY - bandHalf)) / (bandHalf * 2f));
                        float bl = 0.7f + 0.45f * tb + 0.35f * Mathf.Exp(-((tb - 0.72f) / 0.12f) * ((tb - 0.72f) / 0.12f));
                        if (bd > -1.2f) bl *= 0.65f;
                        Color brass = new Color(0.8f * bl, 0.6f * bl, 0.27f * bl, 1f);
                        gc = Color.Lerp(gc, brass, bandA);
                    }

                    // Katmanlar: gölge < mil < kavrama
                    Color c = Color.Lerp(stemC, gc, gripA);
                    float solidA = gripA + stemA * (1f - gripA);
                    float a = solidA + shadowA * (1f - solidA);
                    float k01 = a > 0.0001f ? solidA / a : 0f;
                    px[y * W + x] = new Color(c.r * k01, c.g * k01, c.b * k01, a);
                }
            }
            return MakeUiTexture("Throttle_Handle", W, H, px);
        }

        private static Color Screw(Color c, float fx, float fy, float sx, float sy)
        {
            float dx = fx - sx, dy = fy - sy;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            const float R = 4.2f;
            if (r > R + 1f) return c;
            float l = 0.36f - r * 0.045f + dy * 0.02f;
            if (Mathf.Abs(dx - dy) < 0.8f && r < R - 0.8f) l = 0.08f;    // çapraz yuva
            if (r > R - 0.8f) l = 0.06f;                                  // dış kenar
            return Color.Lerp(c, new Color(l, l, l * 1.05f, 1f), Mathf.Clamp01(R + 0.5f - r));
        }

        /// <summary>GLSL smoothstep: x, e0→e1 arasında 0→1 yumuşak geçiş (e0 > e1 de olabilir).</summary>
        private static float Sstep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static float RoundedRectSdf(float x, float y, float x0, float y0, float x1, float y1, float r)
        {
            float qx = Mathf.Abs(x - (x0 + x1) * 0.5f) - ((x1 - x0) * 0.5f - r);
            float qy = Mathf.Abs(y - (y0 + y1) * 0.5f) - ((y1 - y0) * 0.5f - r);
            float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        private static Texture2D MakeUiTexture(string name, int w, int h, Color32[] px)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        // ---------------------------------------------------------------- Kokpit / radar prosedürel dokuları (yalnızca kurulumda, bir kez)

        private const float RadarScreenFrac = 0.83f;   // radar dokularında CRT ekran yarıçapı / doku yarı boyu
        private const float DialFaceFrac = 0.8f;       // kadran dokusunda cam yüz yarıçapı / doku yarı boyu

        private static readonly Vector3 ArtLight = new Vector3(-0.42f, 0.62f, 0.66f).normalized;   // sol üstten ışık

        private const float PanelBorder = 104f;    // panel dokusu 9-dilim kenarı (px)
        private const float WellBorder = 44f;
        private const float LcdBorder = 26f;
        private const float NeedleTexH = 256f;
        private const float NeedlePivotPx = 52f;   // ibre dokusunda göbek (dönme ekseni) yüksekliği

        private Sprite _panelSprite, _wellSprite, _dialSprite, _dialPlainSprite, _glassSprite, _lcdSprite, _barSprite;
        private Sprite _needleSprite, _needleShadowSprite, _domeSprite, _radarBezelSprite, _radarScreenSprite, _radarSweepSprite;
        private Sprite _glowSprite, _triangleSprite, _diamondSprite;
        private Sprite _dialShadeSprite, _softShadowSprite, _zoneRingSprite, _glintSprite, _rectGlassSprite;

        private Sprite ArtSprite(Texture2D tex, Vector4 border)
        {
            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
            _artAssets.Add(tex);
            _artAssets.Add(sprite);
            return sprite;
        }

        private void CreateCockpitArt()
        {
            _panelSprite = ArtSprite(BuildPanelTexture(), Vector4.one * PanelBorder);
            _wellSprite = ArtSprite(BuildWellTexture(), Vector4.one * WellBorder);
            _dialSprite = ArtSprite(BuildDialTexture(true), Vector4.zero);
            _dialPlainSprite = ArtSprite(BuildDialTexture(false), Vector4.zero);
            _glassSprite = ArtSprite(BuildGlassTexture(), Vector4.zero);
            _dialShadeSprite = ArtSprite(BuildDialShadeTexture(), Vector4.zero);
            _softShadowSprite = ArtSprite(BuildSoftShadowTexture(), Vector4.zero);
            _zoneRingSprite = ArtSprite(BuildZoneRingTexture(), Vector4.zero);
            _glintSprite = ArtSprite(BuildGlintTexture(), Vector4.zero);
            _rectGlassSprite = ArtSprite(BuildRectGlassTexture(), new Vector4(20f, 20f, 20f, 20f));
            _lcdSprite = ArtSprite(BuildLcdTexture(), Vector4.one * LcdBorder);
            _barSprite = ArtSprite(BuildBarTexture(), new Vector4(3f, 3f, 3f, 3f));
            _needleSprite = ArtSprite(BuildNeedleTexture(false), Vector4.zero);
            _needleShadowSprite = ArtSprite(BuildNeedleTexture(true), Vector4.zero);
            _domeSprite = ArtSprite(BuildDomeTexture(), Vector4.zero);
            _radarBezelSprite = ArtSprite(BuildRadarBezelTexture(), Vector4.zero);
            _radarScreenSprite = ArtSprite(BuildRadarScreenTexture(), Vector4.zero);
            _radarSweepSprite = ArtSprite(BuildRadarSweepTexture(), Vector4.zero);
            _glowSprite = ArtSprite(BuildBlipTexture(0), Vector4.zero);
            _triangleSprite = ArtSprite(BuildBlipTexture(1), Vector4.zero);
            _diamondSprite = ArtSprite(BuildBlipTexture(2), Vector4.zero);
        }

        private static float Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }

        private static Color32 Px(float r, float g, float b, float a)
        {
            return new Color32((byte)(Mathf.Clamp01(r) * 255f), (byte)(Mathf.Clamp01(g) * 255f), (byte)(Mathf.Clamp01(b) * 255f), (byte)(Mathf.Clamp01(a) * 255f));
        }

        /// <summary>Ön çarpımsız "üstüne koy" (src over dst), straight alpha.</summary>
        private static Color Over(Color dst, Color src)
        {
            float a = src.a + dst.a * (1f - src.a);
            if (a <= 1e-5f) return new Color(0f, 0f, 0f, 0f);
            float k = dst.a * (1f - src.a);
            return new Color((src.r * src.a + dst.r * k) / a, (src.g * src.a + dst.g * k) / a, (src.b * src.a + dst.b * k) / a, a);
        }

        /// <summary>Kubbe (perçin/vida) gölgelemesi: merkezden normalize uzaklık q (0–1) ve yön → parlaklık.</summary>
        private static float DomeLight(float dx, float dy, float radius, out float coverage)
        {
            float q = Mathf.Sqrt(dx * dx + dy * dy) / radius;
            coverage = 1f - Sstep(0.88f, 1.05f, q);
            if (q >= 1f) return 0f;
            var n = new Vector3(dx / radius, dy / radius, Mathf.Sqrt(Mathf.Max(0f, 1f - q * q)));
            float diff = Mathf.Max(0f, Vector3.Dot(n, ArtLight));
            float spec = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(Vector3.Reflect(-ArtLight, n), Vector3.forward)), 20f);
            return 0.28f + 0.72f * diff + spec * 0.8f;
        }

        /// <summary>Pah / profil gölgelemesi: normal → (yaygın 0–1, speküler).</summary>
        private static float Shade(Vector3 n, float specPower, out float spec)
        {
            n.Normalize();
            spec = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(Vector3.Reflect(-ArtLight, n), Vector3.forward)), specPower);
            return Mathf.Max(0f, Vector3.Dot(n, ArtLight));
        }

        /// <summary>Yıldız (Phillips) başlı vida: havşa halkası (çukur: ışığa bakan iç kenar gölgede) + kubbe baş + çapraz yarık.</summary>
        private static Color Screw(Color body, float dx, float dy, float radius, Color metal)
        {
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            if (r > radius + 4.5f) return body;
            float ring = (1f - Sstep(radius + 1.5f, radius + 4.5f, r)) * Sstep(radius - 1.5f, radius + 0.5f, r);
            float side = r > 0.01f ? (dx * ArtLight.x + dy * ArtLight.y) / r : 0f;
            float ringL = 0.45f - side * 0.3f;
            body = Color.Lerp(body, new Color(body.r * ringL, body.g * ringL, body.b * ringL, body.a), ring);
            float lum = DomeLight(dx, dy, radius, out float cov);
            if (cov <= 0f) return body;
            float slot = Mathf.Min(Mathf.Abs(dx), Mathf.Abs(dy));
            float cross = (1f - Sstep(radius * 0.08f, radius * 0.16f, slot)) * (1f - Sstep(radius * 0.55f, radius * 0.7f, r));
            lum *= 1f - cross * 0.75f;
            return Color.Lerp(body, new Color(metal.r * lum, metal.g * lum, metal.b * lum, body.a), cov);
        }

        private static readonly Color SteelScrew = new Color(0.68f, 0.69f, 0.72f, 1f);
        private static readonly Color BrassScrew = new Color(0.84f, 0.64f, 0.36f, 1f);

        /// <summary>
        /// 1024×384 kokpit gövdesi (9-dilim, kenar 104): geniş yumuşak alt gölge; yatay fırçalanmış antrasit çelik + anizotropik
        /// parlama bandı; yuvarlatılmış pah (SDF gradyanından normal, kenara doğru dikleşir; sol üst ışıkta speküler kenar
        /// çizgisi, sağ altta gölge); içte pirinç kakma + koyu oyuk (ışık alan alt dudaklı); yıldız başlı çelik köşe vidaları.
        /// </summary>
        private static Texture2D BuildPanelTexture()
        {
            const int W = 1024, H = 384;
            const float m = 26f, rad = 60f, bevelW = 22f;
            const float x0 = m, y0 = m, x1 = W - m, y1 = H - m;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float fy = y + 0.5f, v = fy / H;
                float streak = Hash(7, y) * 0.5f + Hash(11, y / 3) * 0.3f + Hash(13, y / 11) * 0.2f;
                for (int x = 0; x < W; x++)
                {
                    float fx = x + 0.5f;
                    float d = RoundedRectSdf(fx, fy, x0, y0, x1, y1, rad);
                    float sd = RoundedRectSdf(fx - 3f, fy + 10f, x0, y0, x1, y1, rad);
                    var shadow = new Color(0f, 0f, 0f, (1f - Sstep(-14f, 24f, sd)) * 0.72f);
                    float bodyA = 1f - Sstep(-0.8f, 0.8f, d);
                    if (bodyA <= 0f) { px[y * W + x] = shadow; continue; }
                    float inside = -d;

                    float l = 0.115f + (streak - 0.5f) * 0.04f + (Hash(x / 6, y) - 0.5f) * 0.016f + (v - 0.5f) * 0.04f;
                    float u = fx / W;
                    float band = Mathf.Exp(-((v - 0.72f) * (v - 0.72f)) / 0.006f) * (0.65f + 0.35f * Mathf.Sin(u * 5.5f + 0.8f));
                    l += band * 0.055f * (0.7f + 0.6f * streak);

                    float spec = 0f;
                    if (inside < bevelW)
                    {
                        float gx = (RoundedRectSdf(fx + 1f, fy, x0, y0, x1, y1, rad) - RoundedRectSdf(fx - 1f, fy, x0, y0, x1, y1, rad)) * 0.5f;
                        float gy = (RoundedRectSdf(fx, fy + 1f, x0, y0, x1, y1, rad) - RoundedRectSdf(fx, fy - 1f, x0, y0, x1, y1, rad)) * 0.5f;
                        float s = 1f - inside / bevelW;
                        float slope = s * s * 2.2f;
                        float diff = Shade(new Vector3(gx * slope, gy * slope, 1f), 28f, out spec);
                        l *= (0.35f + 0.95f * diff) / (0.35f + 0.95f * ArtLight.z);
                        spec *= 1f - s * 0.3f;
                    }

                    float groove = 1f - Sstep(0.6f, 2f, Mathf.Abs(inside - 34f));
                    l *= 1f - groove * 0.65f;
                    l += (1f - Sstep(0.3f, 1.2f, Mathf.Abs(inside - 36.5f))) * 0.05f;
                    var body = new Color(l * 0.95f + spec * 0.75f, l + spec * 0.75f, l * 1.07f + spec * 0.7f, 0.97f * bodyA);
                    float brass = (1f - Sstep(0.5f, 1.4f, Mathf.Abs(inside - 28f))) * 0.95f;
                    float bl = 0.7f + 0.5f * band + spec;
                    body = Color.Lerp(body, new Color(0.82f * bl, 0.62f * bl, 0.3f * bl, body.a), brass);

                    float rx = fx < W * 0.5f ? x0 + 56f : x1 - 56f;
                    float ry = fy < H * 0.5f ? y0 + 56f : y1 - 56f;
                    body = Screw(body, fx - rx, fy - ry, 12f, SteelScrew);
                    px[y * W + x] = Over(shadow, body);
                }
            }
            return MakeUiTexture("HUD_CockpitPanel", W, H, px);
        }

        /// <summary>
        /// 256×256 gösterge yuvası (9-dilim, kenar 44): kabarık çelik çerçeve (torus profili: dış yarı dışa, iç yarı içe eğik;
        /// speküler) + iç kenarda pirinç boncuk; derin koyu çukur, merkezde sıcak arka aydınlatma. Çerçeve çukura gerçek
        /// gölge düşürür (nokta ışığa doğru kaydırılıp çerçeveye çarpıyor mu), kenarda temas kararması (AO).
        /// </summary>
        private static Texture2D BuildWellTexture()
        {
            const int S = 256;
            const float m = 4f, rad = 26f, frame = 11f;
            const float x0 = m, x1 = S - m;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float fy = y + 0.5f;
                for (int x = 0; x < S; x++)
                {
                    float fx = x + 0.5f;
                    float d = RoundedRectSdf(fx, fy, x0, x0, x1, x1, rad);
                    float a = 1f - Sstep(-0.8f, 0.8f, d);
                    if (a <= 0f) { px[y * S + x] = default; continue; }
                    float inside = -d;
                    Color c;
                    if (inside < frame)
                    {
                        float gx = (RoundedRectSdf(fx + 1f, fy, x0, x0, x1, x1, rad) - RoundedRectSdf(fx - 1f, fy, x0, x0, x1, x1, rad)) * 0.5f;
                        float gy = (RoundedRectSdf(fx, fy + 1f, x0, x0, x1, x1, rad) - RoundedRectSdf(fx, fy - 1f, x0, x0, x1, x1, rad)) * 0.5f;
                        float t = inside / frame;
                        float nr = Mathf.Cos(t * Mathf.PI) * 1.1f;
                        float diff = Shade(new Vector3(gx * nr, gy * nr, 0.6f + Mathf.Sin(t * Mathf.PI) * 0.6f), 24f, out float spec);
                        float l = 0.06f + 0.32f * diff + (Hash(x, y / 2) - 0.5f) * 0.02f;
                        c = new Color(l * 0.95f + spec * 0.6f, l + spec * 0.6f, l * 1.06f + spec * 0.55f, a);
                        float bead = (1f - Sstep(0.3f, 1.1f, Mathf.Abs(inside - (frame - 1.4f)))) * 0.9f;
                        float bl = 0.45f + 0.9f * diff + spec;
                        c = Color.Lerp(c, new Color(0.8f * bl, 0.6f * bl, 0.3f * bl, a), bead);
                    }
                    else
                    {
                        float u = fx / S - 0.5f, v = fy / S - 0.5f;
                        float glow = Mathf.Exp(-(u * u * 5f + v * v * 4f) * 4f);
                        float r = 0.026f + glow * 0.075f, g = 0.025f + glow * 0.058f, b = 0.024f + glow * 0.036f;
                        float qInside = -RoundedRectSdf(fx + ArtLight.x * 14f, fy + ArtLight.y * 14f, x0, x0, x1, x1, rad);
                        float shadow = 1f - Sstep(frame - 2f, frame + 6f, qInside);
                        float ao = 1f - Sstep(frame, frame + 10f, inside);
                        float k = Mathf.Clamp01(1f - shadow * 0.78f - ao * 0.3f);
                        float sheen = Sstep(0.08f, 0.45f, v) * 0.03f;
                        c = new Color(r * k + sheen, g * k + sheen, b * k + sheen, 0.95f * a);
                    }
                    px[y * S + x] = c;
                }
            }
            return MakeUiTexture("HUD_GaugeWell", S, S, px);
        }

        /// <summary>
        /// 384×384 analog kadran. Bezel profili: iç basamak (koyu, içe dik) → parlatılmış eşmerkezli fırçalı pah → tırtıklı
        /// yuvarlak dış sırt (teğetsel normal salınımı); yüksek speküler; 4 pirinç yıldız başlı vida. Yüz: mat siyah, kenardan
        /// sıcak arka aydınlatma; ticks: -120°…+120° arası her 10°'de ince krem taksimat + ince taban yayı.
        /// </summary>
        private static Texture2D BuildDialTexture(bool ticks)
        {
            const int S = 384;
            float half = S * 0.5f, R = half - 2f, Ri = half * DialFaceFrac;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float outerA = 1f - Sstep(R - 1f, R + 0.6f, r);
                    if (outerA <= 0f) { px[y * S + x] = default; continue; }
                    float dirx = r > 0.001f ? dx / r : 0f, diry = r > 0.001f ? dy / r : 1f;
                    Color c;
                    if (r >= Ri)
                    {
                        float t = Mathf.Clamp01((r - Ri) / (R - Ri));
                        float ang = Mathf.Atan2(dy, dx);
                        float nr, knurl = 0f;
                        if (t < 0.14f) nr = -1.2f;
                        else if (t < 0.62f) nr = Mathf.Lerp(-0.55f, 0.1f, (t - 0.14f) / 0.48f);
                        else
                        {
                            float k = (t - 0.62f) / 0.38f;
                            nr = Mathf.Sin(k * Mathf.PI * 0.5f) * 1.3f;
                            knurl = Mathf.Sin(ang * 72f) * 0.45f * Mathf.Sin(k * Mathf.PI);
                        }
                        float diff = Shade(new Vector3(dirx * nr - diry * knurl, diry * nr + dirx * knurl, 1f), 36f, out float spec);
                        float brushed = (Hash(3, (int)(r * 1.3f)) - 0.5f) * 0.06f + (Hash((int)((ang + 4f) * 40f), (int)(r * 1.3f)) - 0.5f) * 0.02f;
                        float l = 0.1f + 0.46f * diff + brushed;
                        if (t < 0.14f) l *= 0.4f;
                        c = new Color(l * 0.95f + spec * 0.85f, l * 0.97f + spec * 0.85f, l * 1.04f + spec * 0.8f, outerA);
                        float mid = Ri + (R - Ri) * 0.38f, km = mid * 0.70710678f;
                        float sx = dx < 0f ? -km : km, sy = dy < 0f ? -km : km;
                        c = Screw(c, dx - sx, dy - sy, (R - Ri) * 0.17f, BrassScrew);
                    }
                    else
                    {
                        float rn = r / Ri;
                        float back = Sstep(0.45f, 0.98f, rn) * 0.1f + (1f - rn) * 0.022f;
                        float grain = (Hash(x, y) - 0.5f) * 0.006f;
                        c = new Color(0.016f + back + grain, 0.018f + back * 0.82f + grain, 0.02f + back * 0.5f + grain, 1f);
                        if (ticks)
                        {
                            float a = Mathf.Atan2(-dx, dy) * Mathf.Rad2Deg;   // CCW, 0 = yukarı
                            if (Mathf.Abs(a) <= DialHalfSweep + 1f)
                            {
                                if (rn > 0.86f && rn < 0.935f)
                                {
                                    float nearest = Mathf.Round(a / 10f) * 10f;
                                    float dist = Mathf.Abs(a - nearest) * Mathf.Deg2Rad * r;
                                    c = Color.Lerp(c, new Color(0.88f, 0.84f, 0.72f, 1f), (1f - Sstep(0.6f, 1.5f, dist)) * 0.85f);
                                }
                                float baseLine = 1f - Sstep(0.5f, 1.4f, Mathf.Abs(r - Ri * 0.94f));
                                c = Color.Lerp(c, new Color(0.8f, 0.76f, 0.64f, 1f), baseLine * 0.6f);
                            }
                        }
                        c = Color.Lerp(c, new Color(0f, 0f, 0f, 1f), 1f - Sstep(0f, 3f, Ri - r));
                    }
                    px[y * S + x] = c;
                }
            }
            return MakeUiTexture(ticks ? "HUD_Dial" : "HUD_DialPlain", S, S, px);
        }

        /// <summary>
        /// 384×384 gösterge camı (ibre ve blip'lerin üstünde, beyaz/saydam): Fresnel kenar (sol üstte güçlü), pencere kayıtlı
        /// sol üst hilal yansıması, iki çapraz parlama şeridi, keskin sıcak nokta + halesi, sağ altta ince ikincil yansıma.
        /// </summary>
        private static Texture2D BuildGlassTexture()
        {
            const int S = 384;
            float half = S * 0.5f, R = half - 1f;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float inside = 1f - Sstep(R - 1.5f, R, r);
                    if (inside <= 0f) { px[y * S + x] = default; continue; }
                    float u = dx / R, v = dy / R, rn = r / R;

                    float facing = Mathf.Clamp01((-u * 0.6f + v * 0.8f) * 0.5f + 0.5f);
                    float edgeT = Sstep(0.7f, 1f, rn);
                    float fres = edgeT * edgeT * (0.06f + 0.2f * facing);

                    float ox = dx - R * 0.16f, oy = dy + R * 0.22f;
                    float off = Mathf.Sqrt(ox * ox + oy * oy);
                    float crescent = Sstep(R * 0.9f, R * 1.02f, off) * Mathf.Clamp01(0.35f + v) * (1f - Sstep(0.96f, 1f, rn));
                    float ang = Mathf.Atan2(v, u) * Mathf.Rad2Deg;
                    crescent *= 1f - (1f - Sstep(1.2f, 3.5f, Mathf.Abs(ang - 128f))) * 0.8f;   // pencere kayıtı

                    float dd = (u - v) * 0.70710678f;
                    float s1 = (dd + 0.34f) / 0.075f, s2 = (dd + 0.13f) / 0.025f;
                    float streak = (Mathf.Exp(-s1 * s1) * 0.085f + Mathf.Exp(-s2 * s2) * 0.06f) * (1f - Sstep(0.55f, 1f, rn) * 0.6f);

                    float hx = u + 0.42f, hy = v - 0.5f, h2 = hx * hx + hy * hy;
                    float hot = Mathf.Exp(-h2 / 0.005f) * 0.6f + Mathf.Exp(-h2 / 0.04f) * 0.1f;

                    float low = (1f - Sstep(0f, 0.06f, 1f - rn)) * Mathf.Clamp01((u - v) / 1.4f) * 0.22f;
                    float a = Mathf.Clamp01(crescent * 0.2f + fres + streak + hot + low + 0.018f) * inside;
                    px[y * S + x] = Px(1f, 1f, 1f, a);
                }
            }
            return MakeUiTexture("HUD_Glass", S, S, px);
        }

        /// <summary>256×256 bezel iç gölgesi (siyah/saydam): bezel ışığı keser → yüzün sol üst kenarında hilal gölge + hafif vinyet.</summary>
        private static Texture2D BuildDialShadeTexture()
        {
            const int S = 256;
            float half = S * 0.5f, R = half - 1f;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float inside = 1f - Sstep(R - 1.5f, R, r);
                    if (inside <= 0f) { px[y * S + x] = default; continue; }
                    float qx = dx + ArtLight.x * R * 0.12f, qy = dy + ArtLight.y * R * 0.12f;
                    float shadow = Sstep(R * 0.93f, R * 1.04f, Mathf.Sqrt(qx * qx + qy * qy));
                    float rn = r / R;
                    float a = (shadow * 0.6f + rn * rn * rn * rn * 0.18f) * inside;
                    px[y * S + x] = Px(0f, 0f, 0f, a);
                }
            }
            return MakeUiTexture("HUD_DialShade", S, S, px);
        }

        /// <summary>64×64 yumuşak gölge diski (beyaz; renk/alfa Image.color ile): kadran/raf altı temas gölgesi.</summary>
        private static Texture2D BuildSoftShadowTexture()
        {
            const int S = 64;
            float half = S * 0.5f;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float k = 1f - Sstep(0.45f, 1f, Mathf.Sqrt(dx * dx + dy * dy) / (half - 1f));
                    px[y * S + x] = Px(1f, 1f, 1f, k * k);
                }
            }
            return MakeUiTexture("HUD_SoftShadow", S, S, px);
        }

        /// <summary>256×256 ince bölge yayı halkası (beyaz, silindirik gölgeli; renk Image.color, dolum Radial360).</summary>
        private static Texture2D BuildZoneRingTexture()
        {
            const int S = 256;
            float half = S * 0.5f, R = half - 1f, Ri = R * 0.86f;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = (1f - Sstep(R - 1.5f, R, r)) * Sstep(Ri, Ri + 1.5f, r);
                    if (a <= 0f) { px[y * S + x] = default; continue; }
                    float l = 0.72f + 0.28f * Mathf.Sin(Mathf.Clamp01((r - Ri) / (R - Ri)) * Mathf.PI);
                    px[y * S + x] = Px(l, l, l, a);
                }
            }
            return MakeUiTexture("HUD_ZoneRing", S, S, px);
        }

        /// <summary>64×256 cam ışık yansıması şeridi (beyaz): geniş yumuşak ana bant + ince keskin ikincil çizgi, uçlarda söner.</summary>
        private static Texture2D BuildGlintTexture()
        {
            const int W = 64, H = 256;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H;
                float fade = Sstep(0f, 0.25f, v) * (1f - Sstep(0.75f, 1f, v));
                for (int x = 0; x < W; x++)
                {
                    float u = (x + 0.5f) / W;
                    float a = (u - 0.4f) / 0.16f, b = (u - 0.8f) / 0.05f;
                    px[y * W + x] = Px(1f, 1f, 1f, (Mathf.Exp(-a * a) * 0.85f + Mathf.Exp(-b * b) * 0.6f) * fade);
                }
            }
            return MakeUiTexture("HUD_Glint", W, H, px);
        }

        /// <summary>128×96 dikdörtgen cam kapak (9-dilim, kenar 20): Fresnel kenar parlaması + üstte yansıma bandı.</summary>
        private static Texture2D BuildRectGlassTexture()
        {
            const int W = 128, H = 96;
            const float m = 1f, rad = 12f;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float fy = y + 0.5f, v = fy / H;
                for (int x = 0; x < W; x++)
                {
                    float fx = x + 0.5f;
                    float d = RoundedRectSdf(fx, fy, m, m, W - m, H - m, rad);
                    float inside = 1f - Sstep(-0.8f, 0.8f, d);
                    if (inside <= 0f) { px[y * W + x] = default; continue; }
                    float rim = (1f - Sstep(0f, 4f, -d)) * (0.1f + 0.12f * v);
                    float top = Sstep(0.55f, 0.9f, v) * (1f - Sstep(0.9f, 0.97f, v)) * 0.09f;
                    px[y * W + x] = Px(1f, 1f, 1f, (rim + top + 0.015f) * inside);
                }
            }
            return MakeUiTexture("HUD_RectGlass", W, H, px);
        }

        /// <summary>
        /// 256×96 LCD/mekanik sayaç yuvası (9-dilim, kenar 26): pahlı pirinç çerçeve (torus profili, speküler), çukur siyah
        /// cam; çerçeve cama ışık yönünden gölge düşürür, üstte ince yansıma bandı.
        /// </summary>
        private static Texture2D BuildLcdTexture()
        {
            const int W = 256, H = 96;
            const float m = 3f, rad = 18f, frame = 7f;
            const float x0 = m, y0 = m, x1 = W - m, y1 = H - m;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float fy = y + 0.5f, v = fy / H;
                for (int x = 0; x < W; x++)
                {
                    float fx = x + 0.5f;
                    float d = RoundedRectSdf(fx, fy, x0, y0, x1, y1, rad);
                    float a = 1f - Sstep(-0.7f, 0.7f, d);
                    if (a <= 0f) { px[y * W + x] = default; continue; }
                    float inside = -d;
                    Color c;
                    if (inside < frame)
                    {
                        float gx = (RoundedRectSdf(fx + 1f, fy, x0, y0, x1, y1, rad) - RoundedRectSdf(fx - 1f, fy, x0, y0, x1, y1, rad)) * 0.5f;
                        float gy = (RoundedRectSdf(fx, fy + 1f, x0, y0, x1, y1, rad) - RoundedRectSdf(fx, fy - 1f, x0, y0, x1, y1, rad)) * 0.5f;
                        float t = inside / frame;
                        float nr = Mathf.Cos(t * Mathf.PI) * 1.2f;
                        float diff = Shade(new Vector3(gx * nr, gy * nr, 0.5f + Mathf.Sin(t * Mathf.PI) * 0.7f), 22f, out float spec);
                        float bl = 0.3f + 0.85f * diff;
                        c = new Color(0.85f * bl + spec * 0.7f, 0.64f * bl + spec * 0.65f, 0.32f * bl + spec * 0.5f, a);
                    }
                    else
                    {
                        float qInside = -RoundedRectSdf(fx + ArtLight.x * 8f, fy + ArtLight.y * 8f, x0, y0, x1, y1, rad);
                        float shadow = 1f - Sstep(frame - 1f, frame + 5f, qInside);
                        float glass = 0.032f * (1f - shadow * 0.8f) + Sstep(0.58f, 0.86f, v) * (1f - Sstep(0.86f, 0.95f, v)) * 0.035f;
                        c = new Color(glass * 1.1f, glass, glass * 0.8f, 0.96f * a);
                    }
                    px[y * W + x] = c;
                }
            }
            return MakeUiTexture("HUD_Lcd", W, H, px);
        }

        /// <summary>32×16 beyaz silindirik dolum (renk Image.color ile): üstte parlak şerit, altta koyulaşma.</summary>
        private static Texture2D BuildBarTexture()
        {
            const int W = 32, H = 16;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H;
                float l = 0.62f + 0.38f * Mathf.Sin(v * Mathf.PI) + Sstep(0.62f, 0.8f, v) * (1f - Sstep(0.8f, 0.95f, v)) * 0.35f;
                for (int x = 0; x < W; x++) px[y * W + x] = Px(l, l, l, 1f);
            }
            return MakeUiTexture("HUD_Bar", W, H, px);
        }

        /// <summary>
        /// 64×256 mızrak ibre (beyaz; renk Image.color ile), göbek y = 52: karşı ağırlık diskli koyu kuyruk, incelen gövde,
        /// sivri mızrak ucu; ortada sırt (sol yüz aydınlık, sağ yüz gölgede). shadow: aynı biçim, 2.5 px yumuşak kenarlı.
        /// </summary>
        private static Texture2D BuildNeedleTexture(bool shadow)
        {
            const int W = 64, H = 256;
            const float P = NeedlePivotPx, tipStart = H - 46f;
            float f = shadow ? 2.5f : 0.7f;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float fy = y + 0.5f;
                float halfW = fy < P ? Mathf.Lerp(3.5f, 5.5f, fy / P)
                    : fy < tipStart ? Mathf.Lerp(5.5f, 3f, (fy - P) / (tipStart - P))
                    : Mathf.Lerp(3f, 0.15f, (fy - tipStart) / (H - 2f - tipStart));
                float vertical = Sstep(2f, 4f, fy) * (1f - Sstep(H - 2.5f, H - 1f, fy));
                for (int x = 0; x < W; x++)
                {
                    float dxs = x + 0.5f - W * 0.5f;
                    float shaft = (1f - Sstep(halfW - f, halfW + f, Mathf.Abs(dxs))) * vertical;
                    float cdy = fy - 20f;
                    float disc = 1f - Sstep(10f - f, 10f + f, Mathf.Sqrt(dxs * dxs + cdy * cdy));
                    float a = Mathf.Max(shaft, disc);
                    if (a <= 0f) { px[y * W + x] = default; continue; }
                    if (shadow) { px[y * W + x] = Px(1f, 1f, 1f, a * 0.9f); continue; }
                    float l = Mathf.Lerp(1f, 0.66f, Sstep(-0.8f, 0.8f, dxs));
                    if (fy < P - 4f) l *= disc > shaft ? 0.42f + 0.18f * Mathf.Clamp01(-dxs / 10f + cdy / 10f) : 0.5f;
                    px[y * W + x] = Px(l, l, l, a);
                }
            }
            return MakeUiTexture(shadow ? "HUD_NeedleShadow" : "HUD_Needle", W, H, px);
        }

        /// <summary>64×64 kubbe (ibre göbeği, perçin): beyaz gölgeli küre + alt gölge halkası, renk Image.color ile.</summary>
        private static Texture2D BuildDomeTexture()
        {
            const int S = 64;
            float half = S * 0.5f;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float lum = DomeLight(dx, dy, half - 5f, out float cov);
                    float r = Mathf.Sqrt(dx * dx + (dy + 2f) * (dy + 2f));
                    var c = new Color(0f, 0f, 0f, (1f - Sstep(half - 6f, half - 1f, r)) * 0.55f);
                    c = Over(c, new Color(lum, lum, lum, cov));
                    px[y * S + x] = c;
                }
            }
            return MakeUiTexture("HUD_Dome", S, S, px);
        }

        /// <summary>
        /// 512×512 radar çerçevesi: yumuşak alt gölge, fırçalanmış koyu çelik halka (torus gölgelemesi, eşmerkezli fırça
        /// izleri, sol üst parlaması), 4 pirinç vida + 4 küçük perçin, kazınmış 10° çentikleri, ekrana inen derin iç dudak.
        /// Ekran (iç daire) saydam.
        /// </summary>
        private static Texture2D BuildRadarBezelTexture()
        {
            const int S = 512;
            float half = S * 0.5f, R = half - 10f, Ri = half * RadarScreenFrac;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float rs = Mathf.Sqrt(dx * dx + (dy + 6f) * (dy + 6f));
                    var c = new Color(0f, 0f, 0f, (1f - Sstep(R - 8f, R + 9f, rs)) * 0.6f);
                    if (r < Ri - 1f) { px[y * S + x] = default; continue; }   // ekran saydam (altında CRT dokusu)
                    float bodyA = (1f - Sstep(R - 1f, R + 0.6f, r)) * Sstep(Ri - 0.8f, Ri + 0.4f, r);
                    if (bodyA > 0f)
                    {
                        float dirx = dx / r, diry = dy / r;
                        float t = Mathf.Clamp01((r - Ri) / (R - Ri));
                        // Profil: iç dudak (dik, koyu) → yassı yüz → yuvarlak dış kenar
                        float nr = t < 0.12f ? -0.9f : t > 0.8f ? Mathf.Sin((t - 0.8f) / 0.2f * Mathf.PI * 0.5f) * 1.2f : -0.15f + t * 0.2f;
                        float ang = Mathf.Atan2(dy, dx);
                        // Tırtıklı dış sırt: teğetsel normal salınımı (her biri ışığı ayrı yakalayan ince dişler)
                        float knurl = t > 0.8f ? Mathf.Sin(ang * 110f) * 0.4f * Mathf.Sin((t - 0.8f) / 0.2f * Mathf.PI) : 0f;
                        var n = new Vector3(dirx * nr - diry * knurl, diry * nr + dirx * knurl, 1f - Mathf.Abs(nr) * 0.5f).normalized;
                        float diff = Mathf.Max(0f, Vector3.Dot(n, ArtLight));
                        float spec = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(Vector3.Reflect(-ArtLight, n), Vector3.forward)), 30f);
                        float brushed = (Hash((int)((ang + 4f) * 400f), (int)(r * 0.7f)) - 0.5f) * 0.045f + (Hash(3, (int)r) - 0.5f) * 0.03f;
                        float l = 0.1f + 0.36f * diff + brushed;
                        if (t < 0.12f) l *= 0.45f;   // derin iç dudak
                        var body = new Color(l * 0.95f + spec * 0.6f, l * 0.98f + spec * 0.6f, l * 1.05f + spec * 0.55f, bodyA);

                        // Kazınmış 10° çentikleri (yassı yüzde), 90°'de uzun
                        float deg = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                        float near = Mathf.Round(deg / 10f) * 10f;
                        float arc = Mathf.Abs(deg - near) * Mathf.Deg2Rad * r;
                        bool major = Mathf.Abs(Mathf.Repeat(near, 90f)) < 0.5f;
                        float tick = (1f - Sstep(0.6f, 1.5f, arc)) * (t > 0.16f && t < (major ? 0.5f : 0.34f) ? 1f : 0f);
                        body.r *= 1f - tick * 0.6f; body.g *= 1f - tick * 0.6f; body.b *= 1f - tick * 0.6f;

                        // Vidalar (45° köşegenler, pirinç, yarık) ve perçinler (0/90/180/270, çelik)
                        float mid = Ri + (R - Ri) * 0.62f;
                        float k = mid * 0.70710678f;
                        float sx = dx < 0f ? -k : k, sy = dy < 0f ? -k : k;
                        float lum = DomeLight(dx - sx, dy - sy, 11f, out float cov);
                        if (cov > 0f)
                        {
                            float slot = 1f - Sstep(0.8f, 1.8f, Mathf.Abs((dx - sx) * 0.7071f + (dy - sy) * 0.7071f));
                            lum *= 1f - slot * 0.7f;
                            body = Color.Lerp(body, new Color(0.84f * lum, 0.64f * lum, 0.36f * lum, bodyA), cov);
                        }
                        float px0 = Mathf.Abs(dx) > Mathf.Abs(dy) ? Mathf.Sign(dx) * mid : 0f, py0 = Mathf.Abs(dx) > Mathf.Abs(dy) ? 0f : Mathf.Sign(dy) * mid;
                        float rl = DomeLight(dx - px0, dy - py0, 6f, out float rc);
                        if (rc > 0f) body = Color.Lerp(body, new Color(0.62f * rl, 0.63f * rl, 0.66f * rl, bodyA), rc);
                        c = Over(c, body);
                    }
                    px[y * S + x] = c;
                }
            }
            return MakeUiTexture("HUD_RadarBezel", S, S, px);
        }

        /// <summary>
        /// 512×512 CRT ekran: zümrüt merkezden siyaha derinlikli geçiş + vinyet, tarama satırları ve fosfor tanesi,
        /// 3 mesafe halkası, eksen çizgileri, kenarda her 5°'de ince / 30°'de uzun derece çizgileri (hafif fosfor parıltısı).
        /// </summary>
        private static Texture2D BuildRadarScreenTexture()
        {
            const int S = 512;
            float half = S * 0.5f, Ri = half * RadarScreenFrac + 3f;
            var px = new Color32[S * S];
            var phosphor = new Color(0.3f, 1f, 0.5f, 1f);
            for (int y = 0; y < S; y++)
            {
                float scan = (y % 3 == 0) ? 0.82f : 1f;
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = 1f - Sstep(Ri - 1f, Ri + 0.5f, r);
                    if (a <= 0f) { px[y * S + x] = default; continue; }
                    float rn = r / (half * RadarScreenFrac);
                    float depth = Mathf.Pow(Mathf.Clamp01(rn), 1.5f);
                    float cr = Mathf.Lerp(0.02f, 0.0f, depth), cg = Mathf.Lerp(0.13f, 0.018f, depth), cb = Mathf.Lerp(0.075f, 0.012f, depth);
                    float grain = (Hash(x, y) - 0.5f) * 0.012f;
                    var c = new Color((cr + grain) * scan, (cg + grain) * scan, (cb + grain) * scan, a);

                    float line = 0f;
                    for (int i = 1; i <= 3; i++)
                    {
                        float ringD = Mathf.Abs(r - i * 0.25f * half * RadarScreenFrac);
                        line = Mathf.Max(line, (1f - Sstep(0.4f, 1.3f, ringD)) * 0.4f + Mathf.Exp(-ringD * ringD * 0.18f) * 0.08f);
                    }
                    float axis = Mathf.Min(Mathf.Abs(dx), Mathf.Abs(dy));
                    line = Mathf.Max(line, (1f - Sstep(0.35f, 1.1f, axis)) * 0.26f * (rn < 0.97f ? 1f : 0f));

                    if (rn > 0.86f && rn < 0.985f)
                    {
                        float deg = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                        float near5 = Mathf.Round(deg / 5f) * 5f;
                        float arc = Mathf.Abs(deg - near5) * Mathf.Deg2Rad * r;
                        bool major = Mathf.Abs(Mathf.Repeat(near5 + 0.01f, 30f)) < 0.1f;
                        bool minorBand = rn > 0.935f;
                        if (major || minorBand) line = Mathf.Max(line, (1f - Sstep(0.45f, 1.2f, arc)) * (major ? 0.75f : 0.45f));
                    }
                    float edge = Sstep(0.9f, 1.02f, rn) * 0.6f;   // ekran kenarında koyu vinyet
                    c.r = c.r * (1f - edge) + phosphor.r * line;
                    c.g = c.g * (1f - edge) + phosphor.g * line;
                    c.b = c.b * (1f - edge) + phosphor.b * line;
                    px[y * S + x] = c;
                }
            }
            return MakeUiTexture("HUD_RadarScreen", S, S, px);
        }

        /// <summary>256×256 tarama konisi (beyaz, renk Image.color ile): yukarıdaki parlak öncü çizgi, saat yönünün tersine
        /// ≈ 70° boyunca üstel sönen yumuşak iz; dışa doğru hafif güçlenir.</summary>
        private static Texture2D BuildRadarSweepTexture()
        {
            const int S = 256;
            float half = S * 0.5f, Ri = half * RadarScreenFrac;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r >= Ri) { px[y * S + x] = default; continue; }
                    float ang = Mathf.Atan2(-dx, dy);   // CCW, 0 = yukarı (öncü kenar)
                    float rn = r / Ri;
                    float radial = Sstep(0f, 0.08f, rn) * (1f - Sstep(0.97f, 1f, rn)) * (0.45f + 0.55f * rn);
                    float trail = ang >= 0f ? Mathf.Exp(-ang / 0.42f) * 0.62f : 0f;
                    float lead = 1f - Sstep(0.6f, 1.6f, Mathf.Abs(ang) * r);
                    float a = Mathf.Max(trail, lead * 0.95f) * radial;
                    px[y * S + x] = Px(1f, 1f, 1f, a);
                }
            }
            return MakeUiTexture("HUD_RadarSweep", S, S, px);
        }

        /// <summary>64×64 radar ikonları (beyaz, renk Image.color ile; 4×4 süper örnekleme + parıltı halesi):
        /// 0 = parlak nokta, 1 = burnu yukarı üçgen (düşman uçağı, yönüne döner), 2 = elmas (yer hedefi).</summary>
        private static Texture2D BuildBlipTexture(int shape)
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float cover = 0f;
                    for (int sy = 0; sy < 4; sy++)
                    {
                        for (int sx = 0; sx < 4; sx++)
                        {
                            float u = (x + (sx + 0.5f) / 4f) / S * 2f - 1f, v = (y + (sy + 0.5f) / 4f) / S * 2f - 1f;
                            bool inside = shape == 0 ? u * u + v * v < 0.2f
                                : shape == 1 ? v > -0.5f && v < 0.62f && Mathf.Abs(u) < (0.62f - v) * 0.52f
                                : Mathf.Abs(u) + Mathf.Abs(v) < 0.58f;
                            if (inside) cover += 1f / 16f;
                        }
                    }
                    float cu = (x + 0.5f) / S * 2f - 1f, cv = (y + 0.5f) / S * 2f - 1f;
                    float halo = Mathf.Exp(-(cu * cu + cv * cv) / 0.32f) * 0.45f;
                    float core = shape == 0 ? Mathf.Exp(-(cu * cu + cv * cv) / 0.05f) : 0f;   // nokta: beyaz-sıcak merkez
                    float a = Mathf.Max(cover, halo);
                    float l = 0.85f + 0.15f * Mathf.Max(core, cover);
                    px[y * S + x] = Px(l, l, l, a);
                }
            }
            return MakeUiTexture(shape == 0 ? "HUD_BlipDot" : shape == 1 ? "HUD_BlipTriangle" : "HUD_BlipDiamond", S, S, px);
        }

        /// <summary>Beş köşeli yıldız (TEKNO göstergesi), yumuşak kenarlı beyaz doku. Yalnızca kurulumda.</summary>
        private static Texture2D CreateStarTexture(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "HUD_Star"
            };

            var pixels = new Color32[size * size];
            float half = size * 0.5f;
            float outer = half - 1.5f;
            float inner = outer * 0.42f;
            const float segment = Mathf.PI * 2f / 5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half + size * 0.03f;   // görsel merkez
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    float angle = Mathf.Atan2(dx, dy);           // 0 = yukarı (uç)
                    float k = Mathf.Repeat(angle, segment);
                    float f = Mathf.Abs(k - segment * 0.5f) / (segment * 0.5f);   // 1 uçta, 0 iç köşede
                    float edge = Mathf.Lerp(inner, outer, f * f);
                    float alpha = Mathf.Clamp01((edge - distance) / 1.5f + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>Yumuşak kenarlı daire (innerRadius 0) veya halka dokusu üretir. Yalnızca kurulumda çağrılır.</summary>
        private static Texture2D CreateCircleTexture(int size, float innerRadius01)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = innerRadius01 > 0f ? "HUD_Ring" : "HUD_Disc"
            };

            var pixels = new Color32[size * size];
            float half = size * 0.5f;
            float outer = half - 1f;
            float inner = outer * innerRadius01;
            const float feather = 1.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);

                    float alpha = Mathf.Clamp01((outer - distance) / feather);
                    if (inner > 0f) alpha *= Mathf.Clamp01((distance - inner) / feather);

                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static Texture2D CreateSolidTexture()
        {
            var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "HUD_Solid" };
            var pixels = new Color32[16];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 255);
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static void DestroySafe(Object obj)
        {
            if (obj != null) Destroy(obj);
        }
    }
}
