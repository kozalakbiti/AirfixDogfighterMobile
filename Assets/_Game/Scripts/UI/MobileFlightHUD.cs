using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Mobil uçuş kontrolleri ve HUD. Tüm UI'yı çalışma anında kendisi kurar (sahnede ekstra kurulum gerekmez):
    /// sol alt sanal joystick, sağ alt Turbo/Fren butonları, merkezde nişangah, sağ üstte hız/irtifa paneli.
    /// Bilgisayarda fareyle sürüklenerek de çalışır; klavye girişi AircraftController'da toplanır.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]   // LateUpdate'te nişangah, kameradan (varsayılan 0) sonra konumlansın
    public sealed class MobileFlightHUD : MonoBehaviour
    {
        private const float ReferenceWidth = 1920f;
        private const float ReferenceHeight = 1080f;

        [Header("Referanslar")]
        [SerializeField] private AircraftController _aircraft;
        [Tooltip("Boşsa uçağın üzerindeki WeaponSystem kullanılır.")]
        [SerializeField] private WeaponSystem _weapon;
        [Tooltip("Nişangah nişan noktasını takip ederse gerekir. Boşsa Camera.main kullanılır.")]
        [SerializeField] private Camera _camera;

        [Header("Davranış")]
        [Tooltip("Kapalıyken dokunmatik kontroller masaüstünde de görünür (fareyle test).")]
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
        [Tooltip("Sağ üst köşeye göre (hız panelinin altında).")]
        [SerializeField] private float _recoverButtonSize = 110f;
        [SerializeField] private Vector2 _recoverButtonPosition = new Vector2(-95f, -250f);

        [Header("Renkler")]
        [SerializeField] private Color _accentColor = new Color(0.55f, 1f, 0.75f, 0.9f);
        [Tooltip("Auto-aim bir hedefe yöneldiğinde nişangah rengi.")]
        [SerializeField] private Color _lockColor = new Color(1f, 0.3f, 0.25f, 0.95f);
        [SerializeField] private Color _fireColor = new Color(1f, 0.25f, 0.2f, 1f);
        [SerializeField] private Color _rocketColor = new Color(1f, 0.85f, 0.2f, 1f);
        [SerializeField] private Color _recoverColor = new Color(0.75f, 0.75f, 0.8f, 1f);
        [SerializeField] private Color _boostColor = new Color(1f, 0.6f, 0.15f, 1f);
        [Tooltip("Gaz kolu gösterge ışığı / kademe renkleri: MIN (fren) → 50% (seyir) → MAX (turbo).")]
        [SerializeField] private Color _throttleMinColor = new Color(0.28f, 0.62f, 1f, 1f);
        [SerializeField] private Color _throttleMidColor = new Color(0.96f, 0.96f, 0.94f, 1f);
        [SerializeField] private Color _throttleMaxColor = new Color(1f, 0.36f, 0.12f, 1f);
        [SerializeField] private Color _panelColor = new Color(0f, 0f, 0f, 0.4f);

        [Header("Jiroskop (telefon eğimi) — Ayarlar'da açılır")]
        [Tooltip("Kalibre edilen nötr açıya göre tam sağ/sol dönüş için gereken yan yatırma (derece).")]
        [SerializeField] private float _gyroRollRange = 30f;
        [Tooltip("Tam burun yukarı/aşağı için gereken öne/arkaya eğim (derece).")]
        [SerializeField] private float _gyroPitchRange = 25f;
        [Tooltip("El titremesi ölü bölgesi (normalize eksen değeri).")]
        [SerializeField] private float _gyroDeadZone = 0.04f;
        [Tooltip("Sensör yumuşatma (1/sn). Yüksek = daha hızlı tepki, daha çok titreme.")]
        [SerializeField] private float _gyroSmoothing = 12f;

        private VirtualJoystick _joystick;
        private System.Action _onControlsChanged;
        private System.Action _onGyroCalibrate;

        private bool _gyroActive;
        private bool _gyroLegacy;              // eski Input Manager yolu (Input.gyro / Input.acceleration)
        private bool _gyroHasSample;
        private bool _gyroCalibratePending;
        private float _gyroGain = 1f;          // Joystick Hassasiyeti × Jiroskop çarpanı
        private Vector3 _gyroGravity;          // filtrelenmiş yerçekimi yönü, ekran uzayında (birim)
        private Quaternion _gyroCalibration = Quaternion.identity;
        private Slider _throttle;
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
        private Text _altitudeText;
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
        private int _lastAltitude = int.MinValue;
        private bool _lastBoosting;
        private bool _lastLocked;
        private bool _lastRocketPressed;
        private bool _lastRecoverPressed;
        private bool _lastRocketReady = true;
        private Rect _lastSafeArea;

        private static readonly string[] NumberCache = new string[1000];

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
        }

        private void OnEnable()
        {
            ApplyControlSettings();
            GameSettings.ControlsChanged += _onControlsChanged;
            GameSettings.GyroCalibrationRequested += _onGyroCalibrate;
        }

        private void OnDisable()
        {
            GameSettings.ControlsChanged -= _onControlsChanged;
            GameSettings.GyroCalibrationRequested -= _onGyroCalibrate;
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
        }

        // ---------------------------------------------------------------- Jiroskop / ivmeölçer (telefon eğimi)

        private void RequestGyroCalibration()
        {
            if (_gyroActive) _gyroCalibratePending = true;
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
        /// Telefon eğimini sanal çubuk değerine çevirir (allocation yok). Kalibrasyonda kaydedilen nötr eğim (0,-1,0)'a döndürülür;
        /// sağa/sola yatırma → x (yatış/dönüş), öne eğme → y negatif (burun aşağı), arkaya → burun yukarı.
        /// Ölü bölge 0.04, kazanç = Joystick Hassasiyeti × jiroskop çarpanı. Ters Y uçakta toplam girdiye uygulanır.
        /// </summary>
        private Vector2 ReadGyroStick(float dt)
        {
            if (!TryReadGravity(out Vector3 raw)) return Vector2.zero;
            raw.Normalize();

            if (!_gyroHasSample)
            {
                _gyroGravity = raw;
                _gyroHasSample = true;
            }
            else
            {
                _gyroGravity = Vector3.Lerp(_gyroGravity, raw, 1f - Mathf.Exp(-_gyroSmoothing * dt)).normalized;
            }

            if (_gyroCalibratePending)
            {
                // Telefon hangi açıda tutuluyorsa o an "düz uçuş"
                _gyroCalibration = Quaternion.FromToRotation(_gyroGravity, Vector3.down);
                _gyroCalibratePending = false;
            }

            Vector3 g = _gyroCalibration * _gyroGravity;
            float roll = Mathf.Asin(Mathf.Clamp(g.x, -1f, 1f)) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(g.z, -1f, 1f)) * Mathf.Rad2Deg;

            float x = ApplyGyroDeadZone(roll / _gyroRollRange) * _gyroGain;
            float y = ApplyGyroDeadZone(pitch / _gyroPitchRange) * _gyroGain;
            return new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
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
            DestroySafe(_discTexture);
            DestroySafe(_ringTexture);
            DestroySafe(_solidTexture);
        }

        private void Update()
        {
            ApplySafeArea();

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
                Color color = locked ? _lockColor : _accentColor;
                for (int i = 0; i < _crosshairImages.Length; i++) _crosshairImages[i].color = color;
                _crosshair.localScale = locked ? new Vector3(0.85f, 0.85f, 1f) : Vector3.one;
            }
        }

        // ---------------------------------------------------------------- Runtime güncelleme

        private void UpdateReadouts()
        {
            int speed = Mathf.RoundToInt(_aircraft.CurrentSpeed * _speedDisplayMultiplier);
            if (speed != _lastSpeed)
            {
                _lastSpeed = speed;
                _speedText.text = NumberToString(speed);
            }

            int altitude = Mathf.RoundToInt(_aircraft.Altitude);
            if (altitude != _lastAltitude)
            {
                _lastAltitude = altitude;
                _altitudeText.text = NumberToString(altitude);
            }

            _boostFill.fillAmount = _aircraft.BoostEnergy01;

            bool boosting = _aircraft.IsBoosting;
            if (boosting != _lastBoosting)
            {
                _lastBoosting = boosting;
                _boostFill.color = boosting ? Color.white : _boostColor;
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

        private static string NumberToString(int value)
        {
            if (value < 0 || value >= NumberCache.Length) return value.ToString();
            return NumberCache[value] ??= value.ToString();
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

            BuildCrosshair();
            BuildSpeedPanel();

            bool showTouch = Application.isMobilePlatform || !_hideTouchControlsOnDesktop;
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
            _throttle.SetValueWithoutNotify(0.5f);   // standart seyir hızı

            root.gameObject.SetActive(visible);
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
        }

        private void BuildSpeedPanel()
        {
            Vector2 topRight = Vector2.one;
            RectTransform panel = CreateImage("SpeedPanel", _safeArea, topRight, new Vector2(-30f, -30f), new Vector2(330f, 160f), _solidSprite, _panelColor).rectTransform;
            panel.pivot = topRight;

            Vector2 topLeft = new Vector2(0f, 1f);
            CreateText("SpeedLabel", panel, topLeft, new Vector2(20f, -14f), new Vector2(120f, 30f), "HIZ", 22, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.6f));
            _speedText = CreateText("SpeedValue", panel, topLeft, new Vector2(20f, -40f), new Vector2(170f, 56f), "0", 48, TextAnchor.UpperLeft, Color.white);
            CreateText("SpeedUnit", panel, topLeft, new Vector2(190f, -62f), new Vector2(120f, 30f), "km/h", 22, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.6f));

            CreateText("AltLabel", panel, topLeft, new Vector2(20f, -104f), new Vector2(120f, 30f), "İRTİFA", 22, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.6f));
            _altitudeText = CreateText("AltValue", panel, topLeft, new Vector2(140f, -98f), new Vector2(120f, 40f), "0", 32, TextAnchor.UpperLeft, Color.white);
            CreateText("AltUnit", panel, topLeft, new Vector2(262f, -104f), new Vector2(60f, 30f), "m", 22, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.6f));

            // Turbo enerji barı (panelin alt kenarı)
            Vector2 bottomLeft = Vector2.zero;
            Image barBg = CreateImage("BoostBarBg", panel, bottomLeft, new Vector2(20f, 12f), new Vector2(290f, 8f), _solidSprite, new Color(1f, 1f, 1f, 0.15f));
            barBg.rectTransform.pivot = bottomLeft;

            _boostFill = CreateImage("BoostBarFill", barBg.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero, _solidSprite, _boostColor);
            RectTransform fillRect = _boostFill.rectTransform;
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.sizeDelta = Vector2.zero;
            _boostFill.type = Image.Type.Filled;
            _boostFill.fillMethod = Image.FillMethod.Horizontal;
            _boostFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _boostFill.fillAmount = 1f;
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
