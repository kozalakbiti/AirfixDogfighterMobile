using AirfixDogfighter.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Savaş sahnesi duraklatma: HUD'un sağ üstünde "||" butonu (hız panelinin solunda, DÜZELT butonundan uzakta).
    /// Basınca zaman ve ses durur; "Devam Et", "Ayarlar" (ses + kontrol hassasiyeti), "Yeniden Başlat", "Ana Menüye Dön". Android geri tuşu / Esc de açar-kapatır,
    /// uygulama arka plana atılınca otomatik duraklar. Açılışta kayıtlı ses seviyesini uygular.
    /// </summary>
    public sealed class PauseMenu : MonoBehaviour
    {
        [SerializeField] private Vector2 _buttonPosition = new Vector2(-430f, -80f);
        [SerializeField] private float _buttonSize = 100f;
        // Renkler UiFactory temasından (koyu yarı saydam cam + amber); sahnede kayıtlı eski sarı renkler artık kullanılmaz.

        private GameObject _pauseButton, _overlay, _mainView, _settingsView;
        private Slider _volumeSlider, _sensitivitySlider;
        private TMP_Text _volumeValue, _sensitivityValue;
        private Toggle _invertToggle, _gyroToggle, _touchToggle;
        private Image[] _qualityButtons;
        private Image[] _languageButtons;
        private float _previousTimeScale = 1f;

        public bool IsPaused { get; private set; }

        private void Awake()
        {
            GameSettings.ApplyAudio();
            Build();
        }

#if ENABLE_INPUT_SYSTEM
        private void Update()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                if (IsPaused) Resume();
                else Pause();
            }
        }
#endif

        private void OnApplicationPause(bool paused)
        {
            if (paused && !IsPaused) Pause();
        }

        public void Pause()
        {
            if (IsPaused) return;
            // Zafer ekranı vb. zamanı zaten durdurduysa duraklatma menüsü açılmaz
            if (Time.timeScale <= 0f) return;
            IsPaused = true;
            _previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            ShowSettings(false);
            _overlay.SetActive(true);
            _pauseButton.SetActive(false);
        }

        public void Resume()
        {
            if (!IsPaused) return;
            IsPaused = false;
            if (_settingsView.activeSelf) GameSettings.Save();
            ShowSettings(false);
            Time.timeScale = _previousTimeScale > 0f ? _previousTimeScale : 1f;
            AudioListener.pause = false;
            _overlay.SetActive(false);
            _pauseButton.SetActive(true);
            // Fareyle tıklanan buton seçili kalmasın: Space (makineli tüfek) UI "Submit" olarak onu tetiklemesin
            if (UnityEngine.EventSystems.EventSystem.current != null) UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
            // Oyuncu telefonu duraklatmadayken farklı açıda tutmuş olabilir: mevcut eğim yeni "düz uçuş" referansı
            GameSettings.RequestGyroCalibration();
        }

        private void Restart()
        {
            IsPaused = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (MissionManager.Instance != null)
            {
                MissionManager.Instance.Restart();
                return;
            }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            GameSettings.LoadScene(scene.name, scene.path);
        }

        private void ToMainMenu()
        {
            IsPaused = false;
            GameSettings.Save();
            GameSettings.LoadScene(GameSettings.MainMenuSceneName, GameSettings.MainMenuScenePath);
        }

        private void OnDestroy()
        {
            if (!IsPaused) return;
            Time.timeScale = 1f;
            AudioListener.pause = false;
        }

        // ---------------------------------------------------------------- Arayüz (Awake'te bir kez)

        private void Build()
        {
            RectTransform canvas = UiFactory.MakeCanvas(transform, "PauseMenu_Canvas", 30);
            RectTransform safe = UiFactory.SafeArea(canvas);
            var center = new Vector2(0.5f, 0.5f);

            Button pause = UiFactory.MakeButton(safe, "PauseButton", "||", Vector2.one, _buttonPosition,
                new Vector2(_buttonSize, _buttonSize), UiFactory.Glass, UiFactory.Cream, 46, Pause);
            _pauseButton = pause.gameObject;

            Image dim = UiFactory.MakeFill(canvas, "PauseOverlay", new Color(0f, 0f, 0f, 0.5f));
            Image panel = UiFactory.MakeImage(dim.transform, "Panel", center, Vector2.zero, new Vector2(640f, 880f), UiFactory.Glass);
            UiFactory.AddFrame(panel);
            var top = new Vector2(0.5f, 1f);
            var size = new Vector2(480f, 100f);

            // Ana görünüm: Devam Et -> Ayarlar -> Yeniden Başlat -> Ana Menüye Dön (koyu cam + amber vurgu)
            RectTransform main = UiFactory.MakeRect(panel.transform, "MainView", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiFactory.MakeText(main, "Title", "DURAKLATILDI", 54, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -110f), new Vector2(600f, 80f));
            UiFactory.MakeButton(main, "Resume", "Devam Et", top, new Vector2(0f, -250f), size, UiFactory.ButtonDark, UiFactory.Cream, 38, Resume);
            UiFactory.MakeButton(main, "Settings", "Ayarlar", top, new Vector2(0f, -370f), size, UiFactory.ButtonDark, UiFactory.Cream, 38, OpenSettings);
            UiFactory.MakeButton(main, "Restart", "Yeniden Başlat", top, new Vector2(0f, -490f), size, UiFactory.ButtonDark, UiFactory.Cream, 38, Restart);
            UiFactory.MakeButton(main, "MainMenu", "Ana Menüye Dön", top, new Vector2(0f, -610f), size, UiFactory.ButtonDark, UiFactory.Cream, 38, ToMainMenu);
            _mainView = main.gameObject;

            BuildSettingsView(panel.transform, top, size);

            _overlay = dim.gameObject;
            _overlay.SetActive(false);
        }

        /// <summary>Aynı koyu cam panel içinde Ayarlar alt görünümü (ana menüdeki AYARLAR ile aynı PlayerPrefs anahtarları — GameSettings).</summary>
        private void BuildSettingsView(Transform panel, Vector2 top, Vector2 buttonSize)
        {
            var sliderSize = new Vector2(540f, 56f);

            RectTransform s = UiFactory.MakeRect(panel, "SettingsView", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiFactory.MakeText(s, "Title", "AYARLAR", 54, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -70f), new Vector2(600f, 80f));

            // Başlık sol üstte, değer (%100 / 1,0x) kaydırıcının sağ üstünde: tutamak hiçbir değerde yazıya binmez
            _volumeSlider = UiFactory.MakeSlider(s, "VolumeSlider", top, new Vector2(0f, -225f), sliderSize, 0f, 1f, GameSettings.MasterVolume,
                UiFactory.SliderTrack, UiFactory.SliderFill, UiFactory.Cream, OnVolumeChanged);
            _volumeValue = UiFactory.MakeSliderCaption(_volumeSlider, "Ses Seviyesi", 32, UiFactory.Cream, UiFactory.Gold);

            _sensitivitySlider = UiFactory.MakeSlider(s, "SensSlider", top, new Vector2(0f, -350f), sliderSize,
                GameSettings.MinSensitivity, GameSettings.MaxSensitivity, GameSettings.JoystickSensitivity,
                UiFactory.SliderTrack, UiFactory.SliderFill, UiFactory.Cream, OnSensitivityChanged);
            _sensitivityValue = UiFactory.MakeSliderCaption(_sensitivitySlider, "Kontrol Hassasiyeti", 32, UiFactory.Cream, UiFactory.Gold);

            _invertToggle = UiFactory.MakeLabeledToggle(s, "InvertY", top, new Vector2(-240f, -430f), 56f, GameSettings.InvertY,
                UiFactory.ButtonDark, UiFactory.Gold, "Yukarı/Aşağı Ters", 32, UiFactory.Cream, 420f, OnInvertChanged);

            // Telefonda: Jiroskop. Bilgisayarda aynı satırda: Ekran Kontrolleri (dokunmatik joystick / butonlar aç-kapa)
            if (GameSettings.CanToggleTouchControls)
            {
                _touchToggle = UiFactory.MakeLabeledToggle(s, "TouchControls", top, new Vector2(-240f, -505f), 56f, GameSettings.TouchControls,
                    UiFactory.ButtonDark, UiFactory.Gold, "Ekran Kontrolleri (Dokunmatik)", 28, UiFactory.Cream, 480f, OnTouchControlsChanged);
            }
            else
            {
                _gyroToggle = UiFactory.MakeLabeledToggle(s, "Gyro", top, new Vector2(-240f, -505f), 56f, GameSettings.GyroEnabled,
                    UiFactory.ButtonDark, UiFactory.Gold, "Jiroskop Kontrolü (Telefon Eğimi)", 28, UiFactory.Cream, 480f, OnGyroChanged);
            }

            // Grafik Kalitesi: [Düşük] [Orta] [Yüksek] — oyun duraklıyken de anında uygulanır
            _qualityButtons = UiFactory.MakeChoiceGroup(s, "GraphicsQuality", "Grafik Kalitesi", GameSettings.GraphicsQualityNames, top,
                new Vector2(0f, -612f), 540f, 60f, 30, 30, OnQualitySelected);
            UiFactory.SetChoice(_qualityButtons, GameSettings.GraphicsQuality);

            // Dil / Language: [Türkçe] [English] — tüm HUD ve bildirimler oyun duraklıyken anında değişir
            _languageButtons = UiFactory.MakeLanguageChoice(s, top, new Vector2(0f, -722f), 540f, 60f, 30, 30);

            Button back = UiFactory.MakeButton(s, "Back", "< Geri", top, new Vector2(0f, -815f), buttonSize, UiFactory.ButtonDark, UiFactory.Cream, 38, CloseSettings);
            TMP_Text backLabel = back.GetComponentInChildren<TMP_Text>();
            if (backLabel != null) backLabel.richText = false;   // "<" zengin metin etiketi sayılmasın

            _settingsView = s.gameObject;
            _settingsView.SetActive(false);
        }

        private void OpenSettings()
        {
            // Değerleri kayıttan tazele (bildirim tetiklemeden), etiketleri bir kez yaz
            float volume = GameSettings.MasterVolume;
            float sens = GameSettings.JoystickSensitivity;
            _volumeSlider.SetValueWithoutNotify(volume);
            _sensitivitySlider.SetValueWithoutNotify(sens);
            _invertToggle.SetIsOnWithoutNotify(GameSettings.InvertY);
            if (_gyroToggle != null) _gyroToggle.SetIsOnWithoutNotify(GameSettings.GyroEnabled);
            if (_touchToggle != null) _touchToggle.SetIsOnWithoutNotify(GameSettings.TouchControls);
            UiFactory.SetChoice(_qualityButtons, GameSettings.GraphicsQuality);
            UiFactory.SetChoice(_languageButtons, (int)GameSettings.Language);
            SetVolumeLabel(volume);
            SetSensitivityLabel(sens);
            ShowSettings(true);
        }

        private void OnQualitySelected(int quality)
        {
            GameSettings.GraphicsQuality = quality;
            GameSettings.Save();
            UiFactory.SetChoice(_qualityButtons, quality);
        }

        private void CloseSettings()
        {
            GameSettings.Save();
            ShowSettings(false);
        }

        private void ShowSettings(bool show)
        {
            _settingsView.SetActive(show);
            _mainView.SetActive(!show);
        }

        // Slider geri çağrıları yalnızca değer değişince çalışır (her kare değil); Time.timeScale'den bağımsızdır.
        private void OnVolumeChanged(float v)
        {
            GameSettings.MasterVolume = v;
            SetVolumeLabel(v);
        }

        private void OnSensitivityChanged(float v)
        {
            GameSettings.JoystickSensitivity = v;
            SetSensitivityLabel(v);
        }

        private static void OnInvertChanged(bool on)
        {
            GameSettings.InvertY = on; // ControlsChanged → MobileFlightHUD uçağa anında iletir
            GameSettings.Save();
        }

        private static void OnGyroChanged(bool on)
        {
            GameSettings.GyroEnabled = on; // ControlsChanged → MobileFlightHUD sensörü açar/kapatır (açılınca kalibre eder)
            GameSettings.Save();
        }

        private static void OnTouchControlsChanged(bool on)
        {
            GameSettings.TouchControls = on; // ControlsChanged → MobileFlightHUD joystick / gaz kolu / butonları gösterir-gizler
            GameSettings.Save();
        }

        // TR "%100" / "1,0x", EN "100%" / "1.0x"
        private void SetVolumeLabel(float v) => _volumeValue.text = LocalizationManager.F("%{0}", Mathf.RoundToInt(v * 100f));

        private void SetSensitivityLabel(float v) => _sensitivityValue.text = LocalizationManager.Number(v, "0.0") + "x";

        /// <summary>Dil Ayarlar açıkken değişti: değer etiketleri yeni biçimle yazılır (sabit etiketler LocalizedText ile).</summary>
        private void OnLanguageChanged()
        {
            SetVolumeLabel(_volumeSlider.value);
            SetSensitivityLabel(_sensitivitySlider.value);
            UiFactory.SetChoice(_languageButtons, (int)GameSettings.Language);
        }

        private void OnEnable()
        {
            if (_onLanguageChanged == null) _onLanguageChanged = OnLanguageChanged;
            LocalizationManager.OnLanguageChanged += _onLanguageChanged;
        }

        private void OnDisable()
        {
            LocalizationManager.OnLanguageChanged -= _onLanguageChanged;
        }

        private System.Action _onLanguageChanged;
    }
}
