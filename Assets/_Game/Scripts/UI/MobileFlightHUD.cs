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
        [SerializeField] private float _boostButtonSize = 150f;
        [SerializeField] private Vector2 _boostButtonPosition = new Vector2(-180f, 460f);
        [SerializeField] private float _brakeButtonSize = 130f;
        [SerializeField] private Vector2 _brakeButtonPosition = new Vector2(-400f, 360f);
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
        [SerializeField] private Color _brakeColor = new Color(0.35f, 0.7f, 1f, 1f);
        [SerializeField] private Color _panelColor = new Color(0f, 0f, 0f, 0.4f);

        private VirtualJoystick _joystick;
        private System.Action _onControlsChanged;
        private HoldButton _boostButton;
        private HoldButton _brakeButton;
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
        }

        private void OnEnable()
        {
            ApplyControlSettings();
            GameSettings.ControlsChanged += _onControlsChanged;
        }

        private void OnDisable()
        {
            GameSettings.ControlsChanged -= _onControlsChanged;
        }

        // Yukarı/Aşağı Ters ayarını uçağa ilet (açılışta + ana menü / duraklat Ayarlar'da değişince).
        private void ApplyControlSettings()
        {
            if (_aircraft != null) _aircraft.SetPlayerInvertY(GameSettings.InvertY);
        }

        private void OnDestroy()
        {
            DestroySafe(_discSprite);
            DestroySafe(_ringSprite);
            DestroySafe(_thinRingSprite);
            DestroySafe(_thinRingTexture);
            DestroySafe(_solidSprite);
            DestroySafe(_discTexture);
            DestroySafe(_ringTexture);
            DestroySafe(_solidTexture);
        }

        private void Update()
        {
            ApplySafeArea();

            if (_aircraft == null) return;

            _aircraft.SetMobileInput(_joystick.Value, _boostButton.IsPressed, _brakeButton.IsPressed);

            // DÜZELT: basıldığı ilk karede sıkışma kurtarma.
            bool recoverPressed = _recoverButton.IsPressed;
            if (recoverPressed && !_lastRecoverPressed) _aircraft.Recover();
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
            BuildButtons(showTouch);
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
            _boostButton = CreateHoldButton("BoostButton", _boostButtonPosition, _boostButtonSize, "TURBO", _boostColor);
            _brakeButton = CreateHoldButton("BrakeButton", _brakeButtonPosition, _brakeButtonSize, "FREN", _brakeColor);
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

            _boostButton.gameObject.SetActive(visible);
            _brakeButton.gameObject.SetActive(visible);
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
