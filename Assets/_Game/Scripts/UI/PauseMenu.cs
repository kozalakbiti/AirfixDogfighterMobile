using AirfixDogfighter.Core;
using UnityEngine;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Savaş sahnesi duraklatma: HUD'un sağ üstünde "||" butonu (hız panelinin solunda, DÜZELT butonundan uzakta).
    /// Basınca zaman ve ses durur; "Devam Et", "Yeniden Başlat", "Ana Menüye Dön". Android geri tuşu / Esc de açar-kapatır,
    /// uygulama arka plana atılınca otomatik duraklar. Açılışta kayıtlı ses seviyesini uygular.
    /// </summary>
    public sealed class PauseMenu : MonoBehaviour
    {
        [SerializeField] private Vector2 _buttonPosition = new Vector2(-430f, -80f);
        [SerializeField] private float _buttonSize = 100f;
        [SerializeField] private Color _panelColor = new Color(0.12f, 0.08f, 0.05f, 0.94f);
        [SerializeField] private Color _paperColor = new Color(1f, 0.89f, 0.35f, 1f);
        [SerializeField] private Color _inkColor = new Color(0.16f, 0.1f, 0.05f, 1f);

        private GameObject _pauseButton, _overlay;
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
            _overlay.SetActive(true);
            _pauseButton.SetActive(false);
        }

        public void Resume()
        {
            if (!IsPaused) return;
            IsPaused = false;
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
            Image panel = UiFactory.MakeImage(dim.transform, "Panel", center, Vector2.zero, new Vector2(640f, 600f), _paperColor);
            Transform p = panel.transform;
            var top = new Vector2(0.5f, 1f);
            UiFactory.MakeText(p, "Title", "DURAKLATILDI", 54, _inkColor, TextAnchor.MiddleCenter, top, new Vector2(0f, -70f), new Vector2(600f, 80f));
            var size = new Vector2(480f, 100f);
            UiFactory.MakeButton(p, "Resume", "Devam Et", top, new Vector2(0f, -200f), size, _inkColor, _paperColor, 38, Resume);
            UiFactory.MakeButton(p, "Restart", "Yeniden Başlat", top, new Vector2(0f, -330f), size, _inkColor, _paperColor, 38, Restart);
            UiFactory.MakeButton(p, "MainMenu", "Ana Menüye Dön", top, new Vector2(0f, -460f), size, _inkColor, _paperColor, 38, ToMainMenu);
            _overlay = dim.gameObject;
            _overlay.SetActive(false);
        }
    }
}
