using UnityEngine;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Maketçi çalışma masası ana menüsü. 3D istasyonlar (MainMenuStation) tıklanınca:
    ///  • OYNA / GÖREVLER → savaş sahnesini yükler,
    ///  • UÇAK &amp; BOYA → kamera maket uçağa yakınlaşır; 3 uçak modelinden (Spitfire / Zero / P-38) ve 3 boya deseninden
    ///    biri seçilir (ikisi de PlayerPrefs'e kaydedilir),
    ///  • AYARLAR → ses seviyesi ve kontrol ayarları penceresi.
    /// Arayüz Awake'te bir kez kodla kurulur; Update yalnızca kamera geçişi sürerken çalışır.
    /// </summary>
    public sealed class MainMenuController : MonoBehaviour
    {
        private enum MenuState { Idle, Paint, Settings, Loading }

        [Header("Kamera")]
        [SerializeField] private Camera _camera;
        [SerializeField] private Transform _overviewPose;
        [SerializeField] private Transform _paintPose;
        [SerializeField] private float _moveDuration = 0.9f;

        [Header("Maket uçak")]
        [SerializeField] private PlanePaint _modelPlane;
        [SerializeField] private Transform _modelPlaneSpin;
        [Tooltip("Standdaki maket uçağın modelini (Spitfire / Zero / P-38) değiştirir.")]
        [SerializeField] private PlaneModelSelector _modelSelector;
        [SerializeField] private float _spinSpeed = 25f;

        [Header("Renkler")]
        [SerializeField] private Color _panelColor = new Color(0.12f, 0.08f, 0.05f, 0.92f);
        [SerializeField] private Color _paperColor = new Color(1f, 0.89f, 0.35f, 1f);
        [SerializeField] private Color _inkColor = new Color(0.16f, 0.1f, 0.05f, 1f);
        [SerializeField] private Color _selectedColor = new Color(0.98f, 0.78f, 0.2f, 1f);

        private MenuState _state = MenuState.Idle;
        private Transform _cameraTransform;
        private Vector3 _fromPos, _toPos;
        private Quaternion _fromRot, _toRot;
        private float _moveTime = -1f;
        private Quaternion _planeStartRotation;

        private GameObject _hint, _paintPanel, _settingsPanel, _loading;
        private readonly Image[] _schemeFrames = new Image[3];
        private readonly Image[] _modelFrames = new Image[3];
        private Text _schemeLabel, _volumeValue, _sensitivityValue;
        private Toggle _invertToggle;

        private void Awake()
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            GameSettings.ApplyAudio();
            if (_camera == null) _camera = GetComponentInChildren<Camera>();
            _cameraTransform = _camera != null ? _camera.transform : null;
            if (_cameraTransform != null && _overviewPose != null)
            {
                _cameraTransform.SetPositionAndRotation(_overviewPose.position, _overviewPose.rotation);
            }
            if (_modelPlaneSpin != null) _planeStartRotation = _modelPlaneSpin.localRotation;
            BuildUi();
        }

        private void Start()
        {
            if (_modelSelector != null) _modelSelector.Show(GameSettings.PlaneModel);
            if (_modelPlane != null) _modelPlane.Apply(GameSettings.PlanePaint);
            RefreshScheme(GameSettings.PlanePaint);
        }

        private void Update()
        {
            if (_state == MenuState.Paint && _modelPlaneSpin != null)
            {
                _modelPlaneSpin.Rotate(0f, _spinSpeed * Time.unscaledDeltaTime, 0f, Space.Self);
            }
            if (_moveTime < 0f || _cameraTransform == null) return;

            _moveTime += Time.unscaledDeltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_moveTime / Mathf.Max(0.01f, _moveDuration)));
            _cameraTransform.SetPositionAndRotation(Vector3.Lerp(_fromPos, _toPos, t), Quaternion.Slerp(_fromRot, _toRot, t));
            if (t >= 1f) _moveTime = -1f;
        }

        // ---------------------------------------------------------------- İstasyonlar

        public void OnStationClicked(MainMenuStationKind kind)
        {
            if (_state != MenuState.Idle) return;
            switch (kind)
            {
                case MainMenuStationKind.Play:
                    _state = MenuState.Loading;
                    _hint.SetActive(false);
                    _loading.SetActive(true);
                    GameSettings.Save();
                    GameSettings.LoadScene(GameSettings.BattleSceneName, GameSettings.BattleScenePath);
                    break;
                case MainMenuStationKind.Paint:
                    _state = MenuState.Paint;
                    _hint.SetActive(false);
                    _paintPanel.SetActive(true);
                    MoveCamera(_paintPose);
                    break;
                case MainMenuStationKind.Settings:
                    _state = MenuState.Settings;
                    _hint.SetActive(false);
                    _invertToggle.SetIsOnWithoutNotify(GameSettings.InvertY); // kayıtla senkron tik
                    _settingsPanel.SetActive(true);
                    break;
            }
        }

        private void Back()
        {
            if (_state == MenuState.Paint)
            {
                MoveCamera(_overviewPose);
                if (_modelPlaneSpin != null) _modelPlaneSpin.localRotation = _planeStartRotation;
            }
            GameSettings.Save();
            _state = MenuState.Idle;
            _paintPanel.SetActive(false);
            _settingsPanel.SetActive(false);
            _hint.SetActive(true);
        }

        private void MoveCamera(Transform pose)
        {
            if (_cameraTransform == null || pose == null) return;
            _fromPos = _cameraTransform.position;
            _fromRot = _cameraTransform.rotation;
            _toPos = pose.position;
            _toRot = pose.rotation;
            _moveTime = 0f;
        }

        private void SelectScheme(int index)
        {
            GameSettings.PlanePaint = index;
            GameSettings.Save();
            if (_modelPlane != null) _modelPlane.Apply(index);
            RefreshScheme(index);
        }

        private void SelectModel(int index)
        {
            GameSettings.PlaneModel = index;
            GameSettings.Save();
            if (_modelSelector != null) _modelSelector.Show(index);
            RefreshScheme(GameSettings.PlanePaint);
        }

        /// <summary>Seçim çerçevelerini ve "Seçili: uçak • desen" etiketini günceller (yalnızca seçim değişince).</summary>
        private void RefreshScheme(int index)
        {
            int model = GameSettings.PlaneModel;
            for (int i = 0; i < _schemeFrames.Length; i++)
            {
                if (_schemeFrames[i] != null) _schemeFrames[i].color = i == index ? _selectedColor : _panelColor;
            }
            for (int i = 0; i < _modelFrames.Length; i++)
            {
                if (_modelFrames[i] != null) _modelFrames[i].color = i == model ? _selectedColor : _panelColor;
            }
            if (_schemeLabel != null)
            {
                _schemeLabel.text = "Seçili: " + GameSettings.PlaneModelNames[model] + "  •  " + GameSettings.PaintSchemes[index].Name;
            }
        }

        // ---------------------------------------------------------------- Arayüz (Awake'te bir kez)

        private void BuildUi()
        {
            RectTransform canvas = UiFactory.MakeCanvas(transform, "MainMenu_Canvas", 10);
            RectTransform safe = UiFactory.SafeArea(canvas);
            var center = new Vector2(0.5f, 0.5f);

            // Alt ipucu
            Image hint = UiFactory.MakeImage(safe, "Hint", new Vector2(0.5f, 0f), new Vector2(0f, 70f), new Vector2(1100f, 84f), _panelColor);
            UiFactory.MakeText(hint.transform, "Text", "Bir sarı nota dokun:  OYNA  •  UÇAK & BOYA  •  AYARLAR", 34, _paperColor,
                TextAnchor.MiddleCenter, center, Vector2.zero, new Vector2(1080f, 84f));
            _hint = hint.gameObject;

            BuildPaintPanel(safe);
            BuildSettingsPanel(canvas);

            Image loading = UiFactory.MakeFill(canvas, "Loading", new Color(0.05f, 0.03f, 0.02f, 0.85f));
            UiFactory.MakeText(loading.transform, "Text", "Görev yükleniyor...", 56, _paperColor, TextAnchor.MiddleCenter,
                center, Vector2.zero, new Vector2(900f, 120f));
            _loading = loading.gameObject;
            _loading.SetActive(false);
        }

        private void BuildPaintPanel(RectTransform safe)
        {
            var right = new Vector2(1f, 0.5f);
            Image panel = UiFactory.MakeImage(safe, "PaintPanel", right, new Vector2(-300f, 0f), new Vector2(520f, 900f), _panelColor);
            Transform p = panel.transform;
            var top = new Vector2(0.5f, 1f);

            // --- Uçak modeli (Spitfire / Zero / P-38)
            UiFactory.MakeText(p, "ModelTitle", "UÇAK SEÇ", 40, _paperColor, TextAnchor.MiddleCenter, top, new Vector2(0f, -50f), new Vector2(480f, 60f));
            string[] modelLabels = { "Spitfire", "Zero", "P-38\nLightning" };
            for (int i = 0; i < GameSettings.PlaneModelNames.Length && i < _modelFrames.Length; i++)
            {
                int index = i;
                Vector2 pos = new Vector2(-155f + i * 155f, -135f);
                _modelFrames[i] = UiFactory.MakeImage(p, "ModelFrame_" + i, top, pos, new Vector2(150f, 104f), _panelColor);
                UiFactory.MakeButton(p, "Model_" + i, modelLabels[i], top, pos, new Vector2(138f, 92f), _paperColor, _inkColor, 26, () => SelectModel(index));
            }

            // --- Boya / kaplama
            UiFactory.MakeText(p, "Title", "BOYA DESENİ SEÇ", 40, _paperColor, TextAnchor.MiddleCenter, top, new Vector2(0f, -232f), new Vector2(480f, 60f));
            for (int i = 0; i < GameSettings.PaintSchemes.Length && i < _schemeFrames.Length; i++)
            {
                int index = i;
                PlanePaintScheme s = GameSettings.PaintSchemes[i];
                Vector2 pos = new Vector2(0f, -325f - i * 118f);

                // Seçim çerçevesi (seçili olan sarı yanar) + buton
                _schemeFrames[i] = UiFactory.MakeImage(p, "Frame_" + i, top, pos, new Vector2(460f, 110f), _panelColor);
                Button b = UiFactory.MakeButton(p, "Scheme_" + i, null, top, pos, new Vector2(444f, 96f), _paperColor, _inkColor, 30, () => SelectScheme(index));
                Transform bt = b.transform;
                UiFactory.MakeText(bt, "Name", (i + 1) + ". " + s.Name, 32, _inkColor, TextAnchor.MiddleLeft,
                    new Vector2(0f, 0.5f), new Vector2(170f, 0f), new Vector2(300f, 90f));
                UiFactory.MakeImage(bt, "Swatch_Body", new Vector2(0f, 0.5f), new Vector2(40f, 0f), new Vector2(44f, 74f), s.Body);
                UiFactory.MakeImage(bt, "Swatch_Wing", new Vector2(0f, 0.5f), new Vector2(82f, 0f), new Vector2(36f, 74f), s.Wing);
                UiFactory.MakeImage(bt, "Swatch_Accent", new Vector2(0f, 0.5f), new Vector2(116f, 0f), new Vector2(28f, 74f), s.Accent);
            }

            _schemeLabel = UiFactory.MakeText(p, "Selected", "", 28, _paperColor, TextAnchor.MiddleCenter, top, new Vector2(0f, -700f), new Vector2(480f, 50f), false);
            UiFactory.MakeButton(p, "Back", "◀  Masaya Dön", new Vector2(0.5f, 0f), new Vector2(0f, 60f), new Vector2(360f, 84f),
                _selectedColor, _inkColor, 32, Back);
            _paintPanel = panel.gameObject;
            _paintPanel.SetActive(false);
        }

        private void BuildSettingsPanel(RectTransform canvas)
        {
            var center = new Vector2(0.5f, 0.5f);
            Image dim = UiFactory.MakeFill(canvas, "SettingsDim", new Color(0f, 0f, 0f, 0.45f));
            Image panel = UiFactory.MakeImage(dim.transform, "SettingsPanel", center, Vector2.zero, new Vector2(860f, 640f), _paperColor);
            Transform p = panel.transform;
            var top = new Vector2(0.5f, 1f);
            var trackColor = new Color(0.55f, 0.45f, 0.25f, 1f);
            var fillColor = new Color(0.35f, 0.42f, 0.22f, 1f);

            UiFactory.MakeText(p, "Title", "AYARLAR", 54, _inkColor, TextAnchor.MiddleCenter, top, new Vector2(0f, -60f), new Vector2(800f, 80f));

            // Ses seviyesi
            UiFactory.MakeText(p, "VolumeLabel", "Ses Seviyesi", 34, _inkColor, TextAnchor.MiddleLeft, top, new Vector2(-150f, -160f), new Vector2(500f, 50f));
            _volumeValue = UiFactory.MakeText(p, "VolumeValue", "", 34, _inkColor, TextAnchor.MiddleRight, top, new Vector2(230f, -160f), new Vector2(260f, 50f));
            UiFactory.MakeSlider(p, "VolumeSlider", top, new Vector2(0f, -220f), new Vector2(700f, 56f), 0f, 1f, GameSettings.MasterVolume,
                trackColor, fillColor, _inkColor, OnVolumeChanged);

            // Kontroller: joystick hassasiyeti + Y ekseni
            UiFactory.MakeText(p, "SensLabel", "Joystick Hassasiyeti", 34, _inkColor, TextAnchor.MiddleLeft, top, new Vector2(-150f, -300f), new Vector2(500f, 50f));
            _sensitivityValue = UiFactory.MakeText(p, "SensValue", "", 34, _inkColor, TextAnchor.MiddleRight, top, new Vector2(230f, -300f), new Vector2(260f, 50f));
            UiFactory.MakeSlider(p, "SensSlider", top, new Vector2(0f, -360f), new Vector2(700f, 56f), GameSettings.MinSensitivity, GameSettings.MaxSensitivity,
                GameSettings.JoystickSensitivity, trackColor, fillColor, _inkColor, OnSensitivityChanged);

            _invertToggle = UiFactory.MakeLabeledToggle(p, "InvertY", top, new Vector2(-320f, -450f), 56f, GameSettings.InvertY, _inkColor, _selectedColor,
                "Yukarı/Aşağı Ters (uçak kumandası gibi)", 32, _inkColor, 650f, OnInvertChanged);

            UiFactory.MakeButton(p, "Close", "Kaydet ve Kapat", new Vector2(0.5f, 0f), new Vector2(0f, 70f), new Vector2(400f, 88f),
                _inkColor, _paperColor, 34, Back);

            OnVolumeLabel(GameSettings.MasterVolume);
            OnSensitivityLabel(GameSettings.JoystickSensitivity);
            _settingsPanel = dim.gameObject;
            _settingsPanel.SetActive(false);
        }

        private void OnVolumeChanged(float v)
        {
            GameSettings.MasterVolume = v;
            OnVolumeLabel(v);
        }

        private void OnSensitivityChanged(float v)
        {
            GameSettings.JoystickSensitivity = v;
            OnSensitivityLabel(v);
        }

        private static void OnInvertChanged(bool on)
        {
            GameSettings.InvertY = on;
            GameSettings.Save(); // anında kalıcı
        }

        private void OnVolumeLabel(float v) => _volumeValue.text = "%" + Mathf.RoundToInt(v * 100f);

        private void OnSensitivityLabel(float v) => _sensitivityValue.text = v.ToString("0.0") + "×";
    }
}
