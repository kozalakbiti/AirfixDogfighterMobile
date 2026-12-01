using AirfixDogfighter.Core;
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
        [SerializeField] private Color _panelColor = new Color(0.12f, 0.08f, 0.05f, 0.94f);
        [SerializeField] private Color _paperColor = new Color(1f, 0.89f, 0.35f, 1f);
        [SerializeField] private Color _inkColor = new Color(0.16f, 0.1f, 0.05f, 1f);

        private GameObject _pauseButton, _overlay, _mainView, _settingsView;
        private Slider _volumeSlider, _sensitivitySlider;
        private Text _volumeValue, _sensitivityValue;
        private Toggle _invertToggle;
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
                new Vector2(_buttonSize, _buttonSize), _panelColor, _paperColor, 46, Pause);
            _pauseButton = pause.gameObject;

            Image dim = UiFactory.MakeFill(canvas, "PauseOverlay", new Color(0f, 0f, 0f, 0.55f));
            Image panel = UiFactory.MakeImage(dim.transform, "Panel", center, Vector2.zero, new Vector2(640f, 700f), _paperColor);
            var top = new Vector2(0.5f, 1f);
            var size = new Vector2(480f, 100f);

            // Ana görünüm: Devam Et -> Ayarlar -> Yeniden Başlat -> Ana Menüye Dön
            RectTransform main = UiFactory.MakeRect(panel.transform, "MainView", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiFactory.MakeText(main, "Title", "DURAKLATILDI", 54, _inkColor, TextAnchor.MiddleCenter, top, new Vector2(0f, -70f), new Vector2(600f, 80f));
            UiFactory.MakeButton(main, "Resume", "Devam Et", top, new Vector2(0f, -190f), size, _inkColor, _paperColor, 38, Resume);
            UiFactory.MakeButton(main, "Settings", "Ayarlar", top, new Vector2(0f, -310f), size, _inkColor, _paperColor, 38, OpenSettings);
            UiFactory.MakeButton(main, "Restart", "Yeniden Başlat", top, new Vector2(0f, -430f), size, _inkColor, _paperColor, 38, Restart);
            UiFactory.MakeButton(main, "MainMenu", "Ana Menüye Dön", top, new Vector2(0f, -550f), size, _inkColor, _paperColor, 38, ToMainMenu);
            _mainView = main.gameObject;

            BuildSettingsView(panel.transform, top, size);

            _overlay = dim.gameObject;
            _overlay.SetActive(false);
        }

        /// <summary>Aynı sarı panel içinde Ayarlar alt görünümü (ana menüdeki AYARLAR ile aynı PlayerPrefs anahtarları — GameSettings).</summary>
        private void BuildSettingsView(Transform panel, Vector2 top, Vector2 buttonSize)
        {
            var trackColor = new Color(0.55f, 0.45f, 0.25f, 1f);
            var fillColor = new Color(0.35f, 0.42f, 0.22f, 1f);
            var sliderSize = new Vector2(540f, 56f);

            RectTransform s = UiFactory.MakeRect(panel, "SettingsView", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiFactory.MakeText(s, "Title", "AYARLAR", 54, _inkColor, TextAnchor.MiddleCenter, top, new Vector2(0f, -70f), new Vector2(600f, 80f));

            UiFactory.MakeText(s, "VolumeLabel", "Ses Seviyesi", 34, _inkColor, TextAnchor.MiddleLeft, top, new Vector2(-90f, -170f), new Vector2(360f, 50f));
            _volumeValue = UiFactory.MakeText(s, "VolumeValue", "", 34, _inkColor, TextAnchor.MiddleRight, top, new Vector2(170f, -170f), new Vector2(200f, 50f));
            _volumeSlider = UiFactory.MakeSlider(s, "VolumeSlider", top, new Vector2(0f, -230f), sliderSize, 0f, 1f, GameSettings.MasterVolume,
                trackColor, fillColor, _inkColor, OnVolumeChanged);

            UiFactory.MakeText(s, "SensLabel", "Kontrol Hassasiyeti", 34, _inkColor, TextAnchor.MiddleLeft, top, new Vector2(-90f, -320f), new Vector2(360f, 50f));
            _sensitivityValue = UiFactory.MakeText(s, "SensValue", "", 34, _inkColor, TextAnchor.MiddleRight, top, new Vector2(170f, -320f), new Vector2(200f, 50f));
            _sensitivitySlider = UiFactory.MakeSlider(s, "SensSlider", top, new Vector2(0f, -380f), sliderSize,
                GameSettings.MinSensitivity, GameSettings.MaxSensitivity, GameSettings.JoystickSensitivity,
                trackColor, fillColor, _inkColor, OnSensitivityChanged);

            _invertToggle = UiFactory.MakeLabeledToggle(s, "InvertY", top, new Vector2(-240f, -460f), 56f, GameSettings.InvertY,
                _inkColor, _paperColor, "Yukarı/Aşağı Ters", 32, _inkColor, 420f, OnInvertChanged);

            UiFactory.MakeButton(s, "Back", "Geri", top, new Vector2(0f, -575f), buttonSize, _inkColor, _paperColor, 38, CloseSettings);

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
            SetVolumeLabel(volume);
            SetSensitivityLabel(sens);
            ShowSettings(true);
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

        private void SetVolumeLabel(float v) => _volumeValue.text = "%" + Mathf.RoundToInt(v * 100f);

        private void SetSensitivityLabel(float v) => _sensitivityValue.text = v.ToString("0.0") + "×";
    }
}
