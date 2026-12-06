using AirfixDogfighter.Flight;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Loc = AirfixDogfighter.UI.LocalizationManager;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Maketçi çalışma masası ana menüsü. 3D istasyonlar (MainMenuStation) tıklanınca:
    ///  • HİKAYE SEFERİ (maket hangar / pist) → görev defteri: sol üstte TARAF SEÇİMİ, sol altta 8 görevlik GÖREV SEÇİMİ
    ///    (tamamlanan ✓, kilitli / açık durumu), sağda daktilo yazılı GÖREV BRİFİNGİ, altta sarı bantlı GERİ / BAŞLA notları.
    ///    BAŞLA: GameSettings.Mode = Story + CampaignData.StartMission ile savaş sahnesi yüklenir,
    ///  • SERBEST UÇUŞ (mantar panodaki harita) → doğrudan Serbest Uçuş modunda savaş sahnesi,
    ///  • Sağ alttaki sarı bantlı ÇIKIŞ notu → Application.Quit (editörde Play modu durur),
    ///  • UÇAK &amp; BOYA → kamera maket uçağa yakınlaşır; 6 uçak modelinden ve 3 boya deseninden biri seçilir (ikisi de
    ///    PlayerPrefs'e kaydedilir). Sol alttaki stat kartı seçili uçağın HIZ / KONTROL / YAKIT / ZIRH kademelerini (1–4,
    ///    PlaneStats) gösterir; aynı kademeler savaş sahnesinde uçuşa uygulanır,
    ///  • AYARLAR → ses seviyesi ve kontrol ayarları penceresi.
    /// Arayüz Awake'te bir kez kodla kurulur; Update yalnızca kamera geçişi sürerken çalışır.
    /// </summary>
    public sealed class MainMenuController : MonoBehaviour
    {
        private enum MenuState { Idle, Campaign, Paint, Settings, Loading }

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

        // Renkler UiFactory temasından gelir (koyu yarı saydam cam + amber/altın); eski sarı kâğıt renkleri kaldırıldı.

        private MenuState _state = MenuState.Idle;
        private Transform _cameraTransform;
        private Vector3 _fromPos, _toPos;
        private Quaternion _fromRot, _toRot;
        private float _moveTime = -1f;
        private Quaternion _planeStartRotation;

        private GameObject _hint, _quit, _campaignPanel, _paintPanel, _statsPanel, _settingsPanel, _loading;

        // Görev defteri (kağıt / mürekkep teması)
        private static readonly Color PaperColor = new Color(0.96f, 0.93f, 0.84f, 1f);
        private static readonly Color AgedPaper = new Color(0.9f, 0.84f, 0.69f, 1f);
        private static readonly Color Ink = new Color(0.13f, 0.13f, 0.17f, 1f);
        private static readonly Color FadedInk = new Color(0.45f, 0.44f, 0.42f, 1f);
        private static readonly Color RedInk = new Color(0.74f, 0.1f, 0.08f, 1f);
        private static readonly Color BlueInk = new Color(0.12f, 0.27f, 0.55f, 1f);
        private static readonly Color RuleBlue = new Color(0.45f, 0.62f, 0.82f, 0.45f);
        private static readonly Color MarginRed = new Color(0.85f, 0.3f, 0.3f, 0.55f);
        private static readonly Color NoteYellow = new Color(1f, 0.87f, 0.36f, 1f);
        private static readonly Color Tape = new Color(0.97f, 0.9f, 0.62f, 0.78f);
        private static readonly Color Highlighter = new Color(1f, 0.92f, 0.25f, 0.6f);
        private const string Typewriter = "<mspace=0.6em>";   // daktilo hissi: eşit aralıklı karakterler (TMP zengin metin)

        private int _selectedMission;
        private readonly Image[] _missionHighlights = new Image[CampaignData.MissionCount];
        private readonly TMP_Text[] _missionLabels = new TMP_Text[CampaignData.MissionCount];
        private readonly TMP_Text[] _missionStatus = new TMP_Text[CampaignData.MissionCount];
        private readonly GameObject[] _missionChecks = new GameObject[CampaignData.MissionCount];
        private readonly Button[] _missionButtons = new Button[CampaignData.MissionCount];
        private readonly Image[] _sideFrames = new Image[2];
        private readonly TMP_Text[] _sideLabels = new TMP_Text[2];
        private TMP_Text _briefNumber, _briefTitle, _briefPlace, _briefStory, _briefGoals, _briefStatus;
        private Button _startButton;
        private TMP_Text _startLabel;
        private RectTransform _campaignContent;
        private readonly Image[] _schemeFrames = new Image[3];
        private readonly Image[] _modelFrames = new Image[6];

        // UÇAK & BOYA stat paneli: 4 özellik × 4 kademe (Airfix Dogfighter tarzı dolu/boş bloklar)
        private const int StatCount = 4;
        private static readonly string[] StatLabels = { "HIZ", "KONTROL", "YAKIT", "ZIRH" };
        private static readonly Color[] StatColors =
        {
            new Color(0.95f, 0.45f, 0.18f), new Color(0.35f, 0.72f, 1f), new Color(0.42f, 0.86f, 0.34f), new Color(0.93f, 0.7f, 0.3f)
        };
        private static readonly Color StatEmpty = new Color(0.2f, 0.24f, 0.31f, 0.9f);
        private static readonly string[] PlaneNotes =
        {
            "Çok çevik av uçağı, kısa menzil",
            "Keskin dönüş, uzun menzil, ince gövde",
            "Çift motorlu ve dengeli, geniş dönüş",
            "En hızlı avcı, uzun menzil, hafif zırh",
            "Hızlı ve sağlam, ağır dönüşlü",
            "Yavaş ama zırhlı, büyük yakıt deposu"
        };
        private readonly Image[] _statPips = new Image[StatCount * PlaneStats.MaxLevel];
        private TMP_Text _statName, _statNote;
        private TMP_Text _schemeLabel, _volumeValue, _sensitivityValue;
        private Toggle _invertToggle, _gyroToggle, _touchToggle;
        private GameObject _creditsPanel;
        private Image[] _qualityButtons;
        private Image[] _languageButtons;
        private System.Action _onLanguageChanged;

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
            LocalizeDeskLabels();
            _onLanguageChanged = OnLanguageChanged;
        }

        private void OnEnable()
        {
            if (_onLanguageChanged != null) Loc.OnLanguageChanged += _onLanguageChanged;
        }

        private void OnDisable()
        {
            if (_onLanguageChanged != null) Loc.OnLanguageChanged -= _onLanguageChanged;
        }

        /// <summary>
        /// Masadaki 3D not etiketleri (HİKAYE SEFERİ, SERBEST UÇUŞ, UÇAK &amp; BOYA, AYARLAR) sahnede Türkçe kayıtlı: çalışma
        /// anında LocalizedText bağlanır (sahne dosyası değişmez). Awake'te bir kez.
        /// </summary>
        private static void LocalizeDeskLabels()
        {
            TextMeshPro[] labels = FindObjectsByType<TextMeshPro>(FindObjectsInactive.Include);
            for (int i = 0; i < labels.Length; i++)
            {
                if (Loc.Has(labels[i].text)) LocalizedText.Bind(labels[i], labels[i].text);
            }
        }

        /// <summary>Dil değişti: kodla kurulan (seçime bağlı) metinler yeniden yazılır; sabit etiketler LocalizedText ile güncellenir.</summary>
        private void OnLanguageChanged()
        {
            RefreshCampaign();
            RefreshScheme(GameSettings.PlanePaint);
            RefreshStats(GameSettings.PlaneModel);
            OnVolumeLabel(GameSettings.MasterVolume);
            OnSensitivityLabel(GameSettings.JoystickSensitivity);
            if (_languageButtons != null) UiFactory.SetChoice(_languageButtons, (int)GameSettings.Language);
        }

        private void Start()
        {
            if (_modelSelector != null) _modelSelector.Show(GameSettings.PlaneModel);
            if (_modelPlane != null) _modelPlane.Apply(GameSettings.PlanePaint);
            RefreshScheme(GameSettings.PlanePaint);
            RefreshStats(GameSettings.PlaneModel);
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
                    _state = MenuState.Campaign;
                    SetIdleUi(false);
                    _selectedMission = CampaignData.NextMission();
                    RefreshCampaign();
                    _campaignPanel.SetActive(true);
                    FitCampaign();
                    break;
                case MainMenuStationKind.FreeFlight:
                    StartGame(GameMode.FreeFlight);
                    break;
                case MainMenuStationKind.Paint:
                    _state = MenuState.Paint;
                    SetIdleUi(false);
                    _paintPanel.SetActive(true);
                    _statsPanel.SetActive(true);
                    MoveCamera(_paintPose);
                    break;
                case MainMenuStationKind.Settings:
                    _state = MenuState.Settings;
                    SetIdleUi(false);
                    _invertToggle.SetIsOnWithoutNotify(GameSettings.InvertY); // kayıtla senkron tik
                    if (_gyroToggle != null) _gyroToggle.SetIsOnWithoutNotify(GameSettings.GyroEnabled);
                    if (_touchToggle != null) _touchToggle.SetIsOnWithoutNotify(GameSettings.TouchControls);
                    UiFactory.SetChoice(_qualityButtons, GameSettings.GraphicsQuality);
                    UiFactory.SetChoice(_languageButtons, (int)GameSettings.Language);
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
            _campaignPanel.SetActive(false);
            _paintPanel.SetActive(false);
            _statsPanel.SetActive(false);
            _settingsPanel.SetActive(false);
            if (_creditsPanel != null) _creditsPanel.SetActive(false);
            SetIdleUi(true);
        }

        /// <summary>Masa görünümünün ipucu şeridi ve ÇIKIŞ notu (yalnızca boşta görünür).</summary>
        private void SetIdleUi(bool on)
        {
            _hint.SetActive(on);
            _quit.SetActive(on);
        }

        /// <summary>
        /// Mod seçildi: GameSettings.Mode (PlayerPrefs "Airfix_GameMode") kaydedilir, savaş sahnesi yüklenir. Serbest Uçuş masadan
        /// (boşta), Hikaye görev defterinin BAŞLA notundan gelir.
        /// </summary>
        private void StartGame(GameMode mode)
        {
            bool allowed = mode == GameMode.FreeFlight ? _state == MenuState.Idle : _state == MenuState.Campaign;
            if (!allowed) return;   // çift dokunma / yanlış ekran
            _state = MenuState.Loading;
            GameSettings.Mode = mode;
            GameSettings.Save();
            _campaignPanel.SetActive(false);
            SetIdleUi(false);
            _loading.SetActive(true);
            GameSettings.LoadScene(GameSettings.BattleSceneName, GameSettings.BattleScenePath);
        }

        private void StartCampaign()
        {
            if (!CampaignData.IsUnlocked(_selectedMission)) return;
            CampaignData.StartMission = _selectedMission;
            StartGame(GameMode.Story);
        }

        private void SelectMission(int index)
        {
            if (!CampaignData.IsUnlocked(index) || index == _selectedMission) return;
            _selectedMission = index;
            RefreshCampaign();
        }

        private void SelectSide(int side)
        {
            CampaignData.Side = side == 1 ? CampaignSide.Axis : CampaignSide.Allies;
            GameSettings.Save();
            RefreshCampaign();
        }

        private static void QuitGame()
        {
            GameSettings.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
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
            RefreshStats(index);
        }

        /// <summary>Stat kartı: uçak adı, kısa not ve 4 × 4 kademe bloğu (yalnızca seçim değişince).</summary>
        private void RefreshStats(int model)
        {
            if (_statName == null) return;
            PlaneStats s = PlaneStats.ForModel(model);
            _statName.text = GameSettings.PlaneModelNames[Mathf.Clamp(model, 0, GameSettings.PlaneModelNames.Length - 1)];
            _statNote.text = Loc.T(PlaneNotes[Mathf.Clamp(model, 0, PlaneNotes.Length - 1)]);
            int[] levels = { s.Speed, s.Control, s.Fuel, s.Armor };
            for (int row = 0; row < StatCount; row++)
            {
                for (int pip = 0; pip < PlaneStats.MaxLevel; pip++)
                {
                    Image img = _statPips[row * PlaneStats.MaxLevel + pip];
                    if (img != null) img.color = pip < levels[row] ? StatColors[row] : StatEmpty;
                }
            }
        }

        /// <summary>Seçim çerçevelerini ve "Seçili: uçak • desen" etiketini günceller (yalnızca seçim değişince).</summary>
        private void RefreshScheme(int index)
        {
            int model = GameSettings.PlaneModel;
            for (int i = 0; i < _schemeFrames.Length; i++)
            {
                if (_schemeFrames[i] != null) _schemeFrames[i].color = i == index ? UiFactory.Gold : Color.clear;
            }
            for (int i = 0; i < _modelFrames.Length; i++)
            {
                if (_modelFrames[i] != null) _modelFrames[i].color = i == model ? UiFactory.Gold : Color.clear;
            }
            if (_schemeLabel != null)
            {
                _schemeLabel.text = Loc.F("Seçili: {0}  •  {1}", GameSettings.PlaneModelNames[model], Loc.T(GameSettings.PaintSchemes[index].Name));
            }
        }

        // ---------------------------------------------------------------- Arayüz (Awake'te bir kez)

        private void BuildUi()
        {
            RectTransform canvas = UiFactory.MakeCanvas(transform, "MainMenu_Canvas", 10);
            RectTransform safe = UiFactory.SafeArea(canvas);
            var center = new Vector2(0.5f, 0.5f);

            // Alt ipucu
            Image hint = UiFactory.MakeImage(safe, "Hint", new Vector2(0.5f, 0f), new Vector2(0f, 70f), new Vector2(1180f, 84f), UiFactory.Glass);
            UiFactory.AddFrame(hint);
            TMP_Text hintText = UiFactory.MakeText(hint.transform, "Text",
                "Masaya dokun:  HİKAYE SEFERİ (hangar)  •  SERBEST UÇUŞ (pano haritası)  •  UÇAK & BOYA  •  AYARLAR (kitaplar)",
                30, UiFactory.Cream, TextAnchor.MiddleCenter, center, Vector2.zero, new Vector2(1140f, 84f));
            hintText.enableAutoSizing = true;
            hintText.fontSizeMin = 20f;
            hintText.fontSizeMax = 30f;
            hintText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            _hint = hint.gameObject;

            // Sağ alt: sarı bantlı kağıt not ÇIKIŞ butonu (ipucu şeridiyle çakışmaz: şerit ortada ±590 px)
            _quit = NoteButton(safe, "Quit", "ÇIKIŞ", new Vector2(1f, 0f), new Vector2(-180f, 80f), new Vector2(250f, 96f), 4f, QuitGame, out _).gameObject;

            BuildCampaignPanel(canvas);
            BuildPaintPanel(safe);
            BuildStatsPanel(safe);
            BuildSettingsPanel(canvas);

            Image loading = UiFactory.MakeFill(canvas, "Loading", new Color(0.04f, 0.05f, 0.07f, 0.88f));
            UiFactory.MakeText(loading.transform, "Text", "Görev yükleniyor...", 56, UiFactory.Cream, TextAnchor.MiddleCenter,
                center, Vector2.zero, new Vector2(900f, 120f));
            _loading = loading.gameObject;
            _loading.SetActive(false);
        }

        // ---------------------------------------------------------------- HİKAYE SEFERİ görev defteri

        /// <summary>
        /// Görev defteri ekranı (1920×1080 referans, ortadan konumlu):
        ///  • sol: spiralli defter kapağı üstünde iki sayfa — üstte TARAF SEÇİMİ (Müttefikler / Mihver, kırmızı mürekkeple daire),
        ///    altta GÖREV SEÇİMİ (8 satır: fosforlu kalemle seçili satır, kırmızı ✓ tamamlandı, AÇIK / KİLİTLİ),
        ///  • sağ: hafif eğik, eskimiş daktilo kağıdı GÖREV BRİFİNGİ (görev no, başlık, bölge + taraf, hikâye, hedefler, durum),
        ///  • alt köşeler: sarı bantlı GERİ (sol) ve BAŞLA (sağ) notları.
        /// Hepsi Awake'te bir kez kurulur; metinler yalnızca seçim değişince RefreshCampaign ile yazılır.
        /// Yerleşim: defter -905…-135 (x), brifing -30…+880 (x); dikeyde -385…+455; notlar -507…-423 → çakışma yok.
        /// </summary>
        private void BuildCampaignPanel(RectTransform canvas)
        {
            var center = new Vector2(0.5f, 0.5f);
            Image dim = UiFactory.MakeFill(canvas, "CampaignDim", new Color(0.03f, 0.025f, 0.02f, 0.72f));
            // 1920×1080 içerik kutusu: geniş (20:9) ekranlarda tuval 1080'den kısa kalır → açılışta FitCampaign ile sığacak kadar küçülür
            _campaignContent = UiFactory.MakeRect(dim.transform, "Content", center, center, Vector2.zero,
                new Vector2(UiFactory.ReferenceWidth, UiFactory.ReferenceHeight));
            Transform root = _campaignContent;

            // --- Sol: defter kapağı + spiral
            const float bookX = -520f;
            Paper(root, "NotebookCover", center, new Vector2(bookX, 35f), new Vector2(800f, 880f), new Color(0.36f, 0.14f, 0.1f, 1f), 0f);
            for (int i = 0; i < 15; i++)
            {
                UiFactory.MakeImage(root, "Ring_" + i, center, new Vector2(bookX - 392f, 420f - i * 58f), new Vector2(34f, 12f), new Color(0.72f, 0.72f, 0.7f, 1f))
                    .raycastTarget = false;
            }

            // --- Sol üst sayfa: TARAF SEÇİMİ
            Image sidePage = Paper(root, "SidePage", center, new Vector2(bookX, 345f), new Vector2(760f, 220f), PaperColor, 0f);
            Transform sp = sidePage.transform;
            var top = new Vector2(0.5f, 1f);
            UiFactory.MakeImage(sp, "Margin", new Vector2(0f, 0.5f), new Vector2(56f, 0f), new Vector2(2f, 220f), MarginRed).raycastTarget = false;
            InkText(sp, "Title", Typewriter + "TARAF SEÇİMİ", 34, Ink, TextAnchor.MiddleLeft, top, new Vector2(30f, -40f), new Vector2(600f, 50f));
            UiFactory.MakeImage(sp, "Underline", top, new Vector2(-140f, -66f), new Vector2(260f, 3f), RedInk).raycastTarget = false;
            for (int i = 0; i < 2; i++)
            {
                int side = i;
                Vector2 pos = new Vector2(i == 0 ? -165f : 205f, -142f);
                Button b = UiFactory.MakeButton(sp, "Side_" + i, null, top, pos, new Vector2(320f, 96f), new Color(1f, 1f, 1f, 0f), Ink, 30, () => SelectSide(side));
                _sideLabels[i] = InkText(b.transform, "Label", CampaignData.SideNames[i], 36, Ink, TextAnchor.MiddleCenter, center, Vector2.zero, new Vector2(300f, 80f));
                // Seçili taraf: kırmızı mürekkeple çizilmiş çerçeve (hafif eğik, elle çizilmiş gibi)
                Image ring = UiFactory.MakeImage(b.transform, "InkRing", center, Vector2.zero, new Vector2(300f, 84f), RedInk);
                ring.sprite = UiFactory.Border;
                ring.type = Image.Type.Sliced;
                ring.fillCenter = false;
                ring.pixelsPerUnitMultiplier = 0.45f;
                ring.raycastTarget = false;
                ring.rectTransform.localRotation = Quaternion.Euler(0f, 0f, i == 0 ? -2f : 2f);
                _sideFrames[i] = ring;
            }

            // --- Sol alt sayfa: GÖREV SEÇİMİ (8 satır)
            const float rowStep = 56f, firstRow = -112f, rowW = 690f;
            Image missionPage = Paper(root, "MissionPage", center, new Vector2(bookX, -95f), new Vector2(760f, 580f), PaperColor, 0f);
            Transform mp = missionPage.transform;
            UiFactory.MakeImage(mp, "Margin", new Vector2(0f, 0.5f), new Vector2(56f, 0f), new Vector2(2f, 580f), MarginRed).raycastTarget = false;
            InkText(mp, "Title", Typewriter + "GÖREV SEÇİMİ", 34, Ink, TextAnchor.MiddleLeft, top, new Vector2(30f, -40f), new Vector2(600f, 50f));
            UiFactory.MakeImage(mp, "Underline", top, new Vector2(-140f, -66f), new Vector2(260f, 3f), RedInk).raycastTarget = false;
            for (int i = 0; i < CampaignData.MissionCount; i++)
            {
                int index = i;
                float y = firstRow - i * rowStep;
                UiFactory.MakeImage(mp, "Rule_" + i, top, new Vector2(0f, y - rowStep * 0.5f), new Vector2(760f, 2f), RuleBlue).raycastTarget = false;
                Button row = UiFactory.MakeButton(mp, "Mission_" + i, null, top, new Vector2(20f, y), new Vector2(rowW, rowStep - 4f),
                    new Color(1f, 1f, 1f, 0f), Ink, 28, () => SelectMission(index));
                Transform r = row.transform;
                Image marker = UiFactory.MakeImage(r, "Highlighter", new Vector2(0f, 0.5f), new Vector2(300f, -2f), new Vector2(590f, 40f), Highlighter);
                marker.raycastTarget = false;
                marker.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 0.6f);
                marker.transform.SetAsFirstSibling();
                _missionHighlights[i] = marker;
                // Etiket 20…540 px, durum yazısı 573…683 px: uzun adlar (Görev 7) otomatik küçülür, KİLİTLİ'ye binmez
                _missionLabels[i] = InkText(r, "Label", "Görev " + (i + 1) + ": " + ShortName(i), 28, Ink, TextAnchor.MiddleLeft,
                    new Vector2(0f, 0.5f), new Vector2(280f, 0f), new Vector2(520f, rowStep - 6f));
                _missionLabels[i].enableAutoSizing = true;
                _missionLabels[i].fontSizeMin = 20f;
                _missionLabels[i].fontSizeMax = 28f;
                _missionStatus[i] = InkText(r, "Status", "", 22, FadedInk, TextAnchor.MiddleRight,
                    new Vector2(1f, 0.5f), new Vector2(-62f, 0f), new Vector2(110f, rowStep - 6f));
                _missionChecks[i] = CheckMark(r, new Vector2(1f, 0.5f), new Vector2(-30f, 2f));
                _missionButtons[i] = row;
            }

            // --- Sağ: GÖREV BRİFİNGİ (eskimiş daktilo kağıdı, hafif eğik)
            Image brief = Paper(root, "BriefingPaper", center, new Vector2(425f, 35f), new Vector2(880f, 840f), AgedPaper, -1.2f);
            Transform bp = brief.transform;
            UiFactory.MakeBorder(bp, "Edge", new Color(0.55f, 0.45f, 0.3f, 0.6f), 0.6f);
            Image clip = UiFactory.MakeImage(bp, "Tape_Top", top, new Vector2(0f, 6f), new Vector2(200f, 46f), Tape);
            clip.raycastTarget = false;
            clip.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 3f);
            InkText(bp, "Header", Typewriter + "GÖREV BRİFİNGİ", 40, RedInk, TextAnchor.MiddleLeft, top, new Vector2(-45f, -64f), new Vector2(700f, 56f));
            Image stamp = UiFactory.MakeImage(bp, "Stamp", new Vector2(1f, 1f), new Vector2(-120f, -66f), new Vector2(170f, 58f), RedInk);
            stamp.sprite = UiFactory.Border;
            stamp.type = Image.Type.Sliced;
            stamp.fillCenter = false;
            stamp.pixelsPerUnitMultiplier = 0.4f;
            stamp.raycastTarget = false;
            stamp.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 8f);
            InkText(stamp.transform, "Text", "GİZLİ", 32, RedInk, TextAnchor.MiddleCenter, center, Vector2.zero, new Vector2(160f, 54f));
            UiFactory.MakeImage(bp, "Rule_Top", top, new Vector2(0f, -104f), new Vector2(800f, 2f), new Color(0.3f, 0.25f, 0.2f, 0.6f)).raycastTarget = false;

            const float textW = 790f;
            _briefNumber = InkText(bp, "Number", "", 28, FadedInk, TextAnchor.MiddleLeft, top, new Vector2(0f, -136f), new Vector2(textW, 40f));
            _briefTitle = InkText(bp, "Title", "", 44, Ink, TextAnchor.MiddleLeft, top, new Vector2(0f, -186f), new Vector2(textW, 60f));
            _briefTitle.enableAutoSizing = true;
            _briefTitle.fontSizeMin = 28f;
            _briefTitle.fontSizeMax = 44f;
            _briefTitle.textWrappingMode = TextWrappingModes.NoWrap;
            _briefPlace = InkText(bp, "Place", "", 25, Ink, TextAnchor.MiddleLeft, top, new Vector2(0f, -236f), new Vector2(textW, 40f), false);
            _briefPlace.enableAutoSizing = true;
            _briefPlace.fontSizeMin = 18f;
            _briefPlace.fontSizeMax = 25f;
            UiFactory.MakeImage(bp, "Rule_Mid", top, new Vector2(0f, -266f), new Vector2(800f, 2f), new Color(0.3f, 0.25f, 0.2f, 0.6f)).raycastTarget = false;

            _briefStory = InkText(bp, "Story", "", 27, Ink, TextAnchor.UpperLeft, top, new Vector2(0f, -410f), new Vector2(textW, 260f), false);
            _briefStory.enableAutoSizing = true;
            _briefStory.fontSizeMin = 18f;
            _briefStory.fontSizeMax = 27f;
            _briefStory.lineSpacing = 8f;
            _briefStory.overflowMode = TextOverflowModes.Truncate;

            InkText(bp, "GoalsHeader", Typewriter + "HEDEFLER:", 30, RedInk, TextAnchor.MiddleLeft, top, new Vector2(0f, -568f), new Vector2(textW, 44f));
            _briefGoals = InkText(bp, "Goals", "", 26, Ink, TextAnchor.UpperLeft, top, new Vector2(0f, -676f), new Vector2(textW, 160f), false);
            _briefGoals.enableAutoSizing = true;
            _briefGoals.fontSizeMin = 18f;
            _briefGoals.fontSizeMax = 26f;
            _briefGoals.lineSpacing = 10f;
            _briefGoals.overflowMode = TextOverflowModes.Truncate;
            _briefStatus = InkText(bp, "Status", "", 26, BlueInk, TextAnchor.MiddleLeft, new Vector2(0.5f, 0f), new Vector2(0f, 40f), new Vector2(textW, 44f));

            // --- Alt köşeler: GERİ / BAŞLA notları; üst başlık
            InkText(root, "Heading", "HİKAYE SEFERİ", 40, UiFactory.Gold, TextAnchor.MiddleCenter, center, new Vector2(-520f, 510f), new Vector2(760f, 56f));
            NoteButton(root, "Back", "< GERİ", center, new Vector2(-760f, -465f), new Vector2(280f, 88f), -3f, Back, out _);
            _startButton = NoteButton(root, "Start", "BAŞLA >", center, new Vector2(740f, -465f), new Vector2(300f, 88f), 2.5f, StartCampaign, out _startLabel);

            _campaignPanel = dim.gameObject;
            _campaignPanel.SetActive(false);
        }

        /// <summary>Defter içeriğini tuvale sığdırır (yalnızca küçültür; defter açılınca bir kez).</summary>
        private void FitCampaign()
        {
            var area = (RectTransform)_campaignContent.parent;
            Rect r = area.rect;
            if (r.width <= 0f || r.height <= 0f) return;
            float s = Mathf.Min(1f, Mathf.Min(r.width / UiFactory.ReferenceWidth, r.height / UiFactory.ReferenceHeight));
            _campaignContent.localScale = new Vector3(s, s, 1f);
        }

        /// <summary>Seçili taraf / görev, satır durumları ve brifing metni (yalnızca defter açılınca ya da seçim değişince).</summary>
        private void RefreshCampaign()
        {
            int side = (int)CampaignData.Side;
            for (int i = 0; i < _sideFrames.Length; i++)
            {
                bool on = i == side;
                _sideFrames[i].enabled = on;
                _sideLabels[i].color = on ? RedInk : FadedInk;
            }

            for (int i = 0; i < CampaignData.MissionCount; i++)
            {
                bool done = CampaignData.IsCompleted(i);
                bool open = CampaignData.IsUnlocked(i);
                _missionHighlights[i].enabled = i == _selectedMission;
                _missionLabels[i].text = Loc.F("Görev {0}: {1}", i + 1, ShortName(i));
                _missionLabels[i].color = open ? Ink : FadedInk;
                _missionChecks[i].SetActive(done);
                _missionStatus[i].text = done ? string.Empty : Loc.T(open ? "AÇIK" : "KİLİTLİ");
                _missionStatus[i].color = open ? BlueInk : FadedInk;
                _missionButtons[i].interactable = open;
            }

            int m = _selectedMission;
            bool unlocked = CampaignData.IsUnlocked(m);
            _briefNumber.text = Typewriter + Loc.F("GÖREV {0}/{1}", m + 1, CampaignData.MissionCount);
            _briefTitle.text = Typewriter + Loc.Upper(Loc.T(CampaignData.MissionNames[m]));
            _briefPlace.text = Typewriter + Loc.F("Bölge: {0}   Taraf: {1}", Loc.T(CampaignData.MissionPlaces[m]), Loc.T(CampaignData.SideNames[side]));
            _briefStory.text = Typewriter + Loc.T(CampaignData.Briefings[m]);
            string[] goals = CampaignData.Objectives[m];
            var sb = new System.Text.StringBuilder(Typewriter);   // yalnızca seçim / dil değişince
            for (int i = 0; i < goals.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(i + 1).Append(". ").Append(Loc.T(goals[i]));
            }
            _briefGoals.text = sb.ToString();
            _briefStatus.text = Typewriter + Loc.T(CampaignData.IsCompleted(m) ? "DURUM: TAMAMLANDI - tekrar oynanabilir"
                : unlocked ? "DURUM: HAZIR - BAŞLA'ya dokun" : "DURUM: KİLİTLİ");
            _startButton.interactable = unlocked;
            _startLabel.color = unlocked ? Ink : FadedInk;
        }

        /// <summary>Defter satırı için kısa ad ("Büyük Final: Göklerin Hakimi" → "Göklerin Hakimi"), seçili dilde.</summary>
        private static string ShortName(int mission)
        {
            string n = Loc.T(CampaignData.MissionNames[mission]);
            int colon = n.IndexOf(':');
            return colon >= 0 ? n.Substring(colon + 1).Trim() : n;
        }

        /// <summary>Gölgeli kağıt yaprağı (arkasında hafif koyu temas gölgesi).</summary>
        private static Image Paper(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, Color color, float roll)
        {
            Image shadow = UiFactory.MakeImage(parent, name + "_Shadow", anchor, pos + new Vector2(8f, -10f), size, new Color(0f, 0f, 0f, 0.45f));
            shadow.raycastTarget = false;
            shadow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, roll);
            Image img = UiFactory.MakeImage(parent, name, anchor, pos, size, color);
            img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, roll);
            return img;
        }

        /// <summary>Mürekkep metni: zengin metin açık (daktilo &lt;mspace&gt; için), satır kaydırma kapalı.</summary>
        private static TMP_Text InkText(Transform parent, string name, string value, int size, Color color, TextAnchor align,
            Vector2 anchor, Vector2 pos, Vector2 rect, bool bold = true)
        {
            TMP_Text t = UiFactory.MakeText(parent, name, value, size, color, align, anchor, pos, rect, bold);
            t.textWrappingMode = align == TextAnchor.UpperLeft ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            // Daktilo başlıkları ("<mspace>TARAF SEÇİMİ"): önek korunur, başlık seçili dilde
            if (value != null && value.StartsWith(Typewriter, System.StringComparison.Ordinal))
            {
                string key = value.Substring(Typewriter.Length);
                if (Loc.Has(key)) LocalizedText.Bind(t, key, Typewriter);
            }
            return t;
        }

        /// <summary>Kırmızı mürekkep onay işareti (✓ fontta olmayabilir: iki eğik çizgiden çizilir).</summary>
        private static GameObject CheckMark(Transform parent, Vector2 anchor, Vector2 pos)
        {
            RectTransform c = UiFactory.MakeRect(parent, "Check", anchor, anchor, pos, new Vector2(40f, 40f));
            Image shortStroke = UiFactory.MakeImage(c, "Short", new Vector2(0.5f, 0.5f), new Vector2(-9f, -4f), new Vector2(14f, 6f), RedInk);
            shortStroke.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -45f);
            shortStroke.raycastTarget = false;
            Image longStroke = UiFactory.MakeImage(c, "Long", new Vector2(0.5f, 0.5f), new Vector2(4f, 2f), new Vector2(28f, 6f), RedInk);
            longStroke.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 52f);
            longStroke.raycastTarget = false;
            return c.gameObject;
        }

        /// <summary>Sarı kağıt not butonu: üstünde yarı saydam bant şeridi, koyu mürekkep etiket, hafif eğik.</summary>
        private static Button NoteButton(Transform parent, string name, string label, Vector2 anchor, Vector2 pos, Vector2 size, float roll,
            UnityEngine.Events.UnityAction onClick, out TMP_Text text)
        {
            Image shadow = UiFactory.MakeImage(parent, name + "_Shadow", anchor, pos + new Vector2(6f, -8f), size, new Color(0f, 0f, 0f, 0.45f));
            shadow.raycastTarget = false;
            shadow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, roll);
            Button b = UiFactory.MakeButton(parent, name, null, anchor, pos, size, NoteYellow, Ink, 34, onClick);
            b.transform.localRotation = Quaternion.Euler(0f, 0f, roll);
            Image tape = UiFactory.MakeImage(b.transform, "Tape", new Vector2(0.5f, 1f), new Vector2(0f, 2f), new Vector2(size.x * 0.55f, 30f), Tape);
            tape.raycastTarget = false;
            tape.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -roll * 1.5f);
            text = InkText(b.transform, "Label", label, 36, Ink, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0f, -4f), size);
            text.richText = false;   // "<" bir etiket başlangıcı sayılmasın
            // Hover / basılı: koyu kenar çerçevesi (altın çerçeve sarı kağıtta görünmez)
            if (b.targetGraphic != null) b.targetGraphic.color = Ink;
            return b;
        }

        private void BuildPaintPanel(RectTransform safe)
        {
            // Panel: sağa yaslı, 600 genişlik; dikeyde güvenli alanın tamamına 24 px kenar boşluğuyla yayılır
            // (sabit 900 yükseklik geniş telefonlarda ekran yüksekliğini aşıp başlığı kesiyordu). İçerik ≈ 820 px.
            const float panelWidth = 600f, pad = 30f;
            Image panel = UiFactory.MakeImage(safe, "PaintPanel", new Vector2(1f, 0.5f), Vector2.zero, new Vector2(panelWidth, 0f), UiFactory.Glass);
            RectTransform pr = panel.rectTransform;
            pr.anchorMin = new Vector2(1f, 0f);
            pr.anchorMax = new Vector2(1f, 1f);
            pr.sizeDelta = new Vector2(panelWidth, -48f);
            pr.anchoredPosition = new Vector2(-panelWidth * 0.5f - 24f, 0f);
            UiFactory.AddFrame(panel);
            Transform p = panel.transform;
            var top = new Vector2(0.5f, 1f);
            float inner = panelWidth - pad * 2f;   // 540

            // --- Uçak modeli: 3 sütun × 2 satır (Spitfire / Zero / P-38 | Mustang / Corsair / Stuka)
            UiFactory.MakeText(p, "ModelTitle", "UÇAK SEÇ", 40, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -(pad + 32f)), new Vector2(inner, 60f));
            string[] modelLabels = { "Spitfire", "Zero", "P-38\nLightning", "P-51\nMustang", "F4U\nCorsair", "Ju-87\nStuka" };
            const float modelW = 170f, modelH = 80f, modelGap = 15f, modelRowGap = 10f;
            for (int i = 0; i < GameSettings.PlaneModelNames.Length && i < _modelFrames.Length && i < modelLabels.Length; i++)
            {
                int index = i;
                int column = i % 3, row = i / 3;
                Vector2 pos = new Vector2((column - 1) * (modelW + modelGap), -140f - row * (modelH + modelRowGap));
                _modelFrames[i] = SelectionFrame(p, "ModelFrame_" + i, top, pos, new Vector2(modelW + 8f, modelH + 8f));
                UiFactory.MakeButton(p, "Model_" + i, modelLabels[i], top, pos, new Vector2(modelW, modelH), UiFactory.ButtonDark, UiFactory.Cream, 24, () => SelectModel(index));
            }

            // --- Boya / kaplama (aynı 3 desen tüm uçaklarda çalışır)
            UiFactory.MakeText(p, "Title", "BOYA DESENİ SEÇ", 40, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -318f), new Vector2(inner, 60f));
            const float swatchArea = 150f, textPad = 16f;
            for (int i = 0; i < GameSettings.PaintSchemes.Length && i < _schemeFrames.Length; i++)
            {
                int index = i;
                PlanePaintScheme s = GameSettings.PaintSchemes[i];
                Vector2 pos = new Vector2(0f, -402f - i * 105f);

                // Seçim çerçevesi (seçili olan sarı yanar) + buton
                _schemeFrames[i] = SelectionFrame(p, "Frame_" + i, top, pos, new Vector2(inner + 8f, 96f));
                Button b = UiFactory.MakeButton(p, "Scheme_" + i, null, top, pos, new Vector2(inner, 88f), UiFactory.ButtonDark, UiFactory.Cream, 30, () => SelectScheme(index));
                Transform bt = b.transform;
                // Önce renk kutucukları (sol 150 px), sonra metin: metin kutucukların sağından 16 px boşlukla başlar, üst üste binmez
                UiFactory.MakeImage(bt, "Swatch_Body", new Vector2(0f, 0.5f), new Vector2(40f, 0f), new Vector2(44f, 70f), s.Body);
                UiFactory.MakeImage(bt, "Swatch_Wing", new Vector2(0f, 0.5f), new Vector2(84f, 0f), new Vector2(36f, 70f), s.Wing);
                UiFactory.MakeImage(bt, "Swatch_Accent", new Vector2(0f, 0.5f), new Vector2(120f, 0f), new Vector2(28f, 70f), s.Accent);
                float textW = inner - swatchArea - textPad * 2f;   // 358
                TMP_Text name = UiFactory.MakeText(bt, "Name", (i + 1) + ". " + s.Name, 30, UiFactory.Cream, TextAnchor.MiddleLeft,
                    new Vector2(0f, 0.5f), new Vector2(swatchArea + textPad + textW * 0.5f, 0f), new Vector2(textW, 90f));
                LocalizedText.Bind(name, s.Name, (i + 1) + ". ");   // desen adı seçili dilde, numara sabit
                name.enableAutoSizing = true;   // uzun adlar tek satıra sığsın, soldan kesilmesin
                name.fontSizeMin = 22f;
                name.fontSizeMax = 30f;
            }

            // "Seçili" etiketi alttaki geri butonuna göre konumlanır (üstten -706 sabit konum, kısa/geniş ekranlarda
            // panel ~810 px'e düşünce butonun altında kalıyordu). Buton üstü 102 px; etiket 108–148 aralığında.
            _schemeLabel = UiFactory.MakeText(p, "Selected", "", 28, UiFactory.Muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0f, 128f), new Vector2(inner, 40f), false);
            // Standart ASCII ok: özel ◀/◄ sembolü fontta yoktu (□ çıkıyordu)
            // Zemin neredeyse opak: yarı saydam buton arkadaki 3D masadaki yuvarlak objeyi (boya paleti vb.) butonun ortasında gösteriyordu.
            // "<" bir TMP zengin metin etiketi başlangıcı sayılmasın diye etikette rich text kapalı.
            Button back = UiFactory.MakeButton(p, "Back", "< Masaya Dön", new Vector2(0.5f, 0f), new Vector2(0f, 60f), new Vector2(360f, 84f),
                new Color32(28, 36, 50, 250), UiFactory.Gold, 32, Back);
            TMP_Text backLabel = back.GetComponentInChildren<TMP_Text>();
            if (backLabel != null) backLabel.richText = false;
            _paintPanel = panel.gameObject;
            _paintPanel.SetActive(false);
        }

        /// <summary>
        /// UÇAK &amp; BOYA stat kartı (sol alt, boya panelinin karşısı; ortadaki maket uçağı kapatmaz): başlık, uçak adı, kısa not
        /// ve HIZ / KONTROL / YAKIT / ZIRH satırlarında 4'er kademe bloğu. Renkleri RefreshStats verir.
        /// </summary>
        private void BuildStatsPanel(RectTransform safe)
        {
            const float w = 560f, h = 420f, pad = 28f;
            var bottomLeft = new Vector2(0f, 0f);
            Image panel = UiFactory.MakeImage(safe, "StatsPanel", bottomLeft, new Vector2(24f + w * 0.5f, 24f + h * 0.5f), new Vector2(w, h), UiFactory.Glass);
            UiFactory.AddFrame(panel);
            Transform p = panel.transform;
            var top = new Vector2(0.5f, 1f);
            float inner = w - pad * 2f;

            UiFactory.MakeText(p, "Title", "UÇAK ÖZELLİKLERİ", 30, UiFactory.Muted, TextAnchor.MiddleLeft, top, new Vector2(0f, -(pad + 16f)), new Vector2(inner, 36f));
            _statName = UiFactory.MakeText(p, "Name", "", 40, UiFactory.Gold, TextAnchor.MiddleLeft, top, new Vector2(0f, -(pad + 60f)), new Vector2(inner, 52f));
            _statNote = UiFactory.MakeText(p, "Note", "", 24, UiFactory.Cream, TextAnchor.MiddleLeft, top, new Vector2(0f, -(pad + 102f)), new Vector2(inner, 34f), false);
            UiFactory.MakeImage(p, "Rule", top, new Vector2(0f, -(pad + 128f)), new Vector2(inner, 2f), UiFactory.FrameGold);

            const float labelW = 190f, pipW = 70f, pipH = 34f, pipGap = 10f, rowH = 56f;
            float pipsLeft = -inner * 0.5f + labelW;   // panel merkezine göre
            for (int row = 0; row < StatCount; row++)
            {
                float y = -(pad + 172f) - row * rowH;
                UiFactory.MakeText(p, "Label_" + StatLabels[row], StatLabels[row], 30, UiFactory.Cream, TextAnchor.MiddleLeft, top,
                    new Vector2(-inner * 0.5f + labelW * 0.5f, y), new Vector2(labelW, pipH + 8f));
                for (int pip = 0; pip < PlaneStats.MaxLevel; pip++)
                {
                    float x = pipsLeft + pipW * 0.5f + pip * (pipW + pipGap);
                    Image img = UiFactory.MakeImage(p, "Pip_" + row + "_" + pip, top, new Vector2(x, y), new Vector2(pipW, pipH), StatEmpty);
                    img.raycastTarget = false;
                    _statPips[row * PlaneStats.MaxLevel + pip] = img;
                }
            }
            panel.raycastTarget = false;
            _statsPanel = panel.gameObject;
            _statsPanel.SetActive(false);
        }

        /// <summary>
        /// Seçim çerçevesi: yalnızca kenarı çizilen (içi boş) altın çerçeve. Dolu bir altın kare yarı saydam butonun
        /// arkasından görünüp onu sarı/kahverengiye boyuyordu. Rengi RefreshScheme verir (seçili = altın, değil = saydam).
        /// </summary>
        private static Image SelectionFrame(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            Image img = UiFactory.MakeImage(parent, name, anchor, pos, size, Color.clear);
            img.sprite = UiFactory.Border;
            img.type = Image.Type.Sliced;
            img.fillCenter = false;
            img.pixelsPerUnitMultiplier = 0.6f;   // ≈ 3 px kalınlık
            img.raycastTarget = false;
            return img;
        }

        private void BuildSettingsPanel(RectTransform canvas)
        {
            var center = new Vector2(0.5f, 0.5f);
            Image dim = UiFactory.MakeFill(canvas, "SettingsDim", new Color(0f, 0f, 0f, 0.45f));
            Image panel = UiFactory.MakeImage(dim.transform, "SettingsPanel", center, Vector2.zero, new Vector2(860f, 880f), UiFactory.Glass);
            UiFactory.AddFrame(panel);
            Transform p = panel.transform;
            var top = new Vector2(0.5f, 1f);

            UiFactory.MakeText(p, "Title", "AYARLAR", 54, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -48f), new Vector2(800f, 80f));

            // Ses seviyesi: başlık sol üstte, değer (%100) kaydırıcının sağ üstünde — tutamak yazıya binmez
            Slider volume = UiFactory.MakeSlider(p, "VolumeSlider", top, new Vector2(0f, -190f), new Vector2(700f, 56f), 0f, 1f, GameSettings.MasterVolume,
                UiFactory.SliderTrack, UiFactory.SliderFill, UiFactory.Cream, OnVolumeChanged);
            _volumeValue = UiFactory.MakeSliderCaption(volume, "Ses Seviyesi", 32, UiFactory.Cream, UiFactory.Gold);

            // Kontroller: joystick hassasiyeti + Y ekseni
            Slider sens = UiFactory.MakeSlider(p, "SensSlider", top, new Vector2(0f, -320f), new Vector2(700f, 56f), GameSettings.MinSensitivity, GameSettings.MaxSensitivity,
                GameSettings.JoystickSensitivity, UiFactory.SliderTrack, UiFactory.SliderFill, UiFactory.Cream, OnSensitivityChanged);
            _sensitivityValue = UiFactory.MakeSliderCaption(sens, "Joystick Hassasiyeti", 32, UiFactory.Cream, UiFactory.Gold);

            _invertToggle = UiFactory.MakeLabeledToggle(p, "InvertY", top, new Vector2(-320f, -400f), 56f, GameSettings.InvertY, UiFactory.ButtonDark, UiFactory.Gold,
                "Yukarı/Aşağı Ters (uçak kumandası gibi)", 32, UiFactory.Cream, 650f, OnInvertChanged);

            // Telefonda: Jiroskop. Bilgisayarda aynı satırda: Ekran Kontrolleri (dokunmatik joystick / butonlar; varsayılan kapalı)
            if (GameSettings.CanToggleTouchControls)
            {
                _touchToggle = UiFactory.MakeLabeledToggle(p, "TouchControls", top, new Vector2(-320f, -472f), 56f, GameSettings.TouchControls,
                    UiFactory.ButtonDark, UiFactory.Gold, "Ekran Kontrolleri (Dokunmatik)", 32, UiFactory.Cream, 650f, OnTouchControlsChanged);
            }
            else
            {
                _gyroToggle = UiFactory.MakeLabeledToggle(p, "Gyro", top, new Vector2(-320f, -472f), 56f, GameSettings.GyroEnabled, UiFactory.ButtonDark, UiFactory.Gold,
                    "Jiroskop Kontrolü (Telefon Eğimi)", 32, UiFactory.Cream, 650f, OnGyroChanged);
            }

            // Grafik Kalitesi: [Düşük] [Orta] [Yüksek] — anında uygulanır (aynı Airfix_GraphicsQuality anahtarı, Duraklat → Ayarlar ile ortak)
            _qualityButtons = UiFactory.MakeChoiceGroup(p, "GraphicsQuality", "Grafik Kalitesi", GameSettings.GraphicsQualityNames, top,
                new Vector2(0f, -588f), 700f, 72f, 30, 32, OnQualitySelected);
            UiFactory.SetChoice(_qualityButtons, GameSettings.GraphicsQuality);

            // Dil / Language: [Türkçe] [English] — menü, görev defteri ve masa etiketleri anında değişir
            _languageButtons = UiFactory.MakeLanguageChoice(p, top, new Vector2(0f, -708f), 700f, 64f, 30, 32);

            // Alt sıra: [Emeği Geçenler] [Kaydet ve Kapat]
            var bottom = new Vector2(0.5f, 0f);
            UiFactory.MakeButton(p, "Credits", "Emeği Geçenler", bottom, new Vector2(-205f, 70f), new Vector2(370f, 88f),
                UiFactory.ButtonDark, UiFactory.Cream, 34, OpenCredits);
            UiFactory.MakeButton(p, "Close", "Kaydet ve Kapat", bottom, new Vector2(205f, 70f), new Vector2(370f, 88f),
                UiFactory.ButtonDark, UiFactory.Cream, 34, Back);

            OnVolumeLabel(GameSettings.MasterVolume);
            OnSensitivityLabel(GameSettings.JoystickSensitivity);
            _settingsPanel = dim.gameObject;
            _settingsPanel.SetActive(false);

            BuildCreditsPanel(canvas);
        }

        // ---------------------------------------------------------------- EMEĞİ GEÇENLER (Ayarlar → Emeği Geçenler)

        // Başlık + içerik satırları (Türkçe kaynak; İngilizcesi LocalizationManager sözlüğünde, dil değişince kendiliğinden güncellenir)
        private static readonly string[] CreditHeadings =
        {
            "Oyun Tasarımı",
            "3D Sanat & Kodlama Araçları",
            "Varlıklar & Lisanslar",
            "Yazı Tipi",
        };

        private static readonly string[] CreditLines =
        {
            "Onur",
            "Unity 6 (URP)  •  Blender  •  Claude Code (yapay zekâ kodlama yardımcısı)",
            "Unity Asset Store paketleri Standart Unity Asset Store EULA ile kullanılmıştır. CC-BY lisanslı modeller yazarlarına atıfla kullanılmıştır; tam liste oyunun itch.io sayfasındadır.",
            "Liberation Sans — SIL Open Font License 1.1",
        };

        /// <summary>
        /// Kısa, şık Emeği Geçenler paneli (koyu cam + altın çerçeve; Ayarlar'ın üstünde açılır). Awake'te bir kez kurulur;
        /// metinler sabit ve sözlükte olduğundan dil değişince LocalizedText ile anında güncellenir.
        /// </summary>
        private void BuildCreditsPanel(RectTransform canvas)
        {
            var center = new Vector2(0.5f, 0.5f);
            var top = new Vector2(0.5f, 1f);
            Image dim = UiFactory.MakeFill(canvas, "CreditsDim", new Color(0f, 0f, 0f, 0.55f));
            Image panel = UiFactory.MakeImage(dim.transform, "CreditsPanel", center, Vector2.zero, new Vector2(1000f, 860f), UiFactory.Glass);
            UiFactory.AddFrame(panel);
            Transform p = panel.transform;

            UiFactory.MakeText(p, "Title", "EMEĞİ GEÇENLER", 54, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -56f), new Vector2(940f, 80f));
            UiFactory.MakeText(p, "Game", "Toy Wings: Oda Savaşı", 34, UiFactory.Cream, TextAnchor.MiddleCenter, top, new Vector2(0f, -116f), new Vector2(940f, 50f), false);

            float y = -190f;
            for (int i = 0; i < CreditHeadings.Length; i++)
            {
                bool longLine = CreditLines[i].Length > 90;
                float bodyHeight = longLine ? 112f : 44f;
                UiFactory.MakeText(p, "Heading_" + i, CreditHeadings[i], 30, UiFactory.Gold, TextAnchor.MiddleLeft, top, new Vector2(0f, y), new Vector2(880f, 40f));
                y -= 22f + bodyHeight * 0.5f;
                TMP_Text body = UiFactory.MakeText(p, "Line_" + i, CreditLines[i], 26, UiFactory.Cream, TextAnchor.UpperLeft, top,
                    new Vector2(0f, y), new Vector2(880f, bodyHeight), false);
                body.enableAutoSizing = true;
                body.fontSizeMin = 18f;
                body.fontSizeMax = 26f;
                body.overflowMode = TMPro.TextOverflowModes.Ellipsis;
                y -= bodyHeight * 0.5f + 34f;
            }

            UiFactory.MakeText(p, "Disclaimer",
                "Bağımsız bir yapımdır; herhangi bir maket ya da oyuncak markasıyla bağlantılı değildir.",
                22, UiFactory.Muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0f, 150f), new Vector2(920f, 60f), false);

            Button back = UiFactory.MakeButton(p, "Back", "< Geri", new Vector2(0.5f, 0f), new Vector2(0f, 70f), new Vector2(360f, 88f),
                UiFactory.ButtonDark, UiFactory.Cream, 34, CloseCredits);
            TMP_Text backLabel = back.GetComponentInChildren<TMP_Text>();
            if (backLabel != null) backLabel.richText = false;   // "<" zengin metin etiketi sayılmasın

            _creditsPanel = dim.gameObject;
            _creditsPanel.SetActive(false);
        }

        private void OpenCredits()
        {
            if (_creditsPanel != null) _creditsPanel.SetActive(true);
        }

        private void CloseCredits()
        {
            if (_creditsPanel != null) _creditsPanel.SetActive(false);
        }

        private static void OnTouchControlsChanged(bool on)
        {
            GameSettings.TouchControls = on;
            GameSettings.Save();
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

        private void OnQualitySelected(int quality)
        {
            GameSettings.GraphicsQuality = quality;
            GameSettings.Save();
            UiFactory.SetChoice(_qualityButtons, quality);
        }

        private static void OnGyroChanged(bool on)
        {
            GameSettings.GyroEnabled = on;   // aynı Airfix_GyroEnabled anahtarı: Duraklat → Ayarlar açılışta buradan okur
            GameSettings.Save();
        }

        private static void OnInvertChanged(bool on)
        {
            GameSettings.InvertY = on;
            GameSettings.Save(); // anında kalıcı
        }

        // TR "%100" / "1,0x", EN "100%" / "1.0x"
        private void OnVolumeLabel(float v) => _volumeValue.text = Loc.F("%{0}", Mathf.RoundToInt(v * 100f));

        private void OnSensitivityLabel(float v) => _sensitivityValue.text = Loc.Number(v, "0.0") + "x";
    }
}
