using AirfixDogfighter.Flight;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Maketçi çalışma masası ana menüsü. 3D istasyonlar (MainMenuStation) tıklanınca:
    ///  • OYNA / GÖREVLER → koyu cam mod seçim penceresi: HİKAYE GÖREVİ (4 bölüm) ya da SERBEST UÇUŞ (tüm kapılar açık,
    ///    zamansız); seçilen mod GameSettings.Mode (PlayerPrefs) ile savaş sahnesine aktarılır ve sahne yüklenir,
    ///  • UÇAK &amp; BOYA → kamera maket uçağa yakınlaşır; 6 uçak modelinden ve 3 boya deseninden biri seçilir (ikisi de
    ///    PlayerPrefs'e kaydedilir). Sol alttaki stat kartı seçili uçağın HIZ / KONTROL / YAKIT / ZIRH kademelerini (1–4,
    ///    PlaneStats) gösterir; aynı kademeler savaş sahnesinde uçuşa uygulanır,
    ///  • AYARLAR → ses seviyesi ve kontrol ayarları penceresi.
    /// Arayüz Awake'te bir kez kodla kurulur; Update yalnızca kamera geçişi sürerken çalışır.
    /// </summary>
    public sealed class MainMenuController : MonoBehaviour
    {
        private enum MenuState { Idle, ModeSelect, Paint, Settings, Loading }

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

        private GameObject _hint, _modePanel, _paintPanel, _statsPanel, _settingsPanel, _loading;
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
        private Toggle _invertToggle, _gyroToggle;
        private Image[] _qualityButtons;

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
                    _state = MenuState.ModeSelect;
                    _hint.SetActive(false);
                    _modePanel.SetActive(true);
                    break;
                case MainMenuStationKind.Paint:
                    _state = MenuState.Paint;
                    _hint.SetActive(false);
                    _paintPanel.SetActive(true);
                    _statsPanel.SetActive(true);
                    MoveCamera(_paintPose);
                    break;
                case MainMenuStationKind.Settings:
                    _state = MenuState.Settings;
                    _hint.SetActive(false);
                    _invertToggle.SetIsOnWithoutNotify(GameSettings.InvertY); // kayıtla senkron tik
                    _gyroToggle.SetIsOnWithoutNotify(GameSettings.GyroEnabled);
                    UiFactory.SetChoice(_qualityButtons, GameSettings.GraphicsQuality);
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
            _modePanel.SetActive(false);
            _paintPanel.SetActive(false);
            _statsPanel.SetActive(false);
            _settingsPanel.SetActive(false);
            _hint.SetActive(true);
        }

        /// <summary>Mod seçildi: GameSettings.Mode (PlayerPrefs "Airfix_GameMode") kaydedilir, savaş sahnesi yüklenir.</summary>
        private void StartGame(GameMode mode)
        {
            if (_state != MenuState.ModeSelect) return;   // çift dokunma
            _state = MenuState.Loading;
            GameSettings.Mode = mode;
            GameSettings.Save();
            _modePanel.SetActive(false);
            _loading.SetActive(true);
            GameSettings.LoadScene(GameSettings.BattleSceneName, GameSettings.BattleScenePath);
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
            _statNote.text = PlaneNotes[Mathf.Clamp(model, 0, PlaneNotes.Length - 1)];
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
            Image hint = UiFactory.MakeImage(safe, "Hint", new Vector2(0.5f, 0f), new Vector2(0f, 70f), new Vector2(1100f, 84f), UiFactory.Glass);
            UiFactory.AddFrame(hint);
            UiFactory.MakeText(hint.transform, "Text", "Masadaki bir karta dokun:  OYNA  •  UÇAK & BOYA  •  AYARLAR", 32, UiFactory.Cream,
                TextAnchor.MiddleCenter, center, Vector2.zero, new Vector2(1080f, 84f));
            _hint = hint.gameObject;

            BuildModePanel(canvas);
            BuildPaintPanel(safe);
            BuildStatsPanel(safe);
            BuildSettingsPanel(canvas);

            Image loading = UiFactory.MakeFill(canvas, "Loading", new Color(0.04f, 0.05f, 0.07f, 0.88f));
            UiFactory.MakeText(loading.transform, "Text", "Görev yükleniyor...", 56, UiFactory.Cream, TextAnchor.MiddleCenter,
                center, Vector2.zero, new Vector2(900f, 120f));
            _loading = loading.gameObject;
            _loading.SetActive(false);
        }

        /// <summary>
        /// OYNA / GÖREVLER mod seçim penceresi: ekranı karartan perde + ortada koyu yarı saydam cam panel (altın çerçeve),
        /// yan yana iki büyük mod kartı (başlık, açıklama, son seçilen mod altın çerçeveyle işaretli) ve "&lt; Masaya Dön".
        /// </summary>
        private void BuildModePanel(RectTransform canvas)
        {
            var center = new Vector2(0.5f, 0.5f);
            var top = new Vector2(0.5f, 1f);
            Image dim = UiFactory.MakeFill(canvas, "ModeDim", new Color(0f, 0f, 0f, 0.5f));
            Image panel = UiFactory.MakeImage(dim.transform, "ModePanel", center, Vector2.zero, new Vector2(1180f, 680f), UiFactory.Glass);
            UiFactory.AddFrame(panel);
            Transform p = panel.transform;

            UiFactory.MakeText(p, "Title", "OYUN MODU SEÇ", 54, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -62f), new Vector2(1100f, 80f));

            string[] titles = { "HİKAYE GÖREVİ", "SERBEST UÇUŞ" };
            string[] badges = { "4 BÖLÜM", "PRATİK / KEŞİF" };
            string[] details =
            {
                "Bölüm 1: Ana Salonu temizle\nBölüm 2: Kapı anahtarlarını vur\nBölüm 3: Çalışma Odasını temizle\nBölüm 4: Banyo ve odaları temizle",
                "Tüm oda kapıları açık\nGörev ve süre sınırı yok\nDüşmanlar yeniden doğar\nKonakta özgürce uç ve pratik yap"
            };
            GameMode[] modes = { GameMode.Story, GameMode.FreeFlight };
            GameMode last = GameSettings.Mode;
            const float cardW = 520f, cardH = 420f;
            for (int i = 0; i < 2; i++)
            {
                GameMode mode = modes[i];
                Vector2 pos = new Vector2((i == 0 ? -1f : 1f) * (cardW * 0.5f + 20f), 15f);
                Image frame = SelectionFrame(p, "Frame_" + mode, center, pos, new Vector2(cardW + 10f, cardH + 10f));
                frame.color = mode == last ? UiFactory.Gold : Color.clear;
                Button card = UiFactory.MakeButton(p, "Mode_" + mode, null, center, pos, new Vector2(cardW, cardH),
                    new Color32(24, 31, 44, 235), UiFactory.Cream, 30, () => StartGame(mode));
                Transform c = card.transform;
                UiFactory.MakeText(c, "Title", titles[i], 44, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -62f), new Vector2(cardW - 40f, 64f));
                UiFactory.MakeText(c, "Badge", badges[i], 26, UiFactory.Muted, TextAnchor.MiddleCenter, top, new Vector2(0f, -112f), new Vector2(cardW - 40f, 40f));
                UiFactory.MakeImage(c, "Rule", top, new Vector2(0f, -142f), new Vector2(cardW - 120f, 2f), UiFactory.FrameGold);
                TMP_Text body = UiFactory.MakeText(c, "Details", details[i], 28, UiFactory.Cream, TextAnchor.UpperCenter, top,
                    new Vector2(0f, -265f), new Vector2(cardW - 60f, 210f), false);
                body.lineSpacing = 12f;
                UiFactory.MakeText(c, "Start", "BAŞLA  >", 30, UiFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0f, 38f), new Vector2(cardW - 40f, 44f))
                    .richText = false;
            }

            Button back = UiFactory.MakeButton(p, "Back", "< Masaya Dön", new Vector2(0.5f, 0f), new Vector2(0f, 58f), new Vector2(360f, 80f),
                new Color32(28, 36, 50, 250), UiFactory.Gold, 32, Back);
            TMP_Text backLabel = back.GetComponentInChildren<TMP_Text>();
            if (backLabel != null) backLabel.richText = false;

            _modePanel = dim.gameObject;
            _modePanel.SetActive(false);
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

            UiFactory.MakeText(p, "Title", "AYARLAR", 54, UiFactory.Gold, TextAnchor.MiddleCenter, top, new Vector2(0f, -60f), new Vector2(800f, 80f));

            // Ses seviyesi: başlık sol üstte, değer (%100) kaydırıcının sağ üstünde — tutamak yazıya binmez
            Slider volume = UiFactory.MakeSlider(p, "VolumeSlider", top, new Vector2(0f, -215f), new Vector2(700f, 56f), 0f, 1f, GameSettings.MasterVolume,
                UiFactory.SliderTrack, UiFactory.SliderFill, UiFactory.Cream, OnVolumeChanged);
            _volumeValue = UiFactory.MakeSliderCaption(volume, "Ses Seviyesi", 32, UiFactory.Cream, UiFactory.Gold);

            // Kontroller: joystick hassasiyeti + Y ekseni
            Slider sens = UiFactory.MakeSlider(p, "SensSlider", top, new Vector2(0f, -360f), new Vector2(700f, 56f), GameSettings.MinSensitivity, GameSettings.MaxSensitivity,
                GameSettings.JoystickSensitivity, UiFactory.SliderTrack, UiFactory.SliderFill, UiFactory.Cream, OnSensitivityChanged);
            _sensitivityValue = UiFactory.MakeSliderCaption(sens, "Joystick Hassasiyeti", 32, UiFactory.Cream, UiFactory.Gold);

            _invertToggle = UiFactory.MakeLabeledToggle(p, "InvertY", top, new Vector2(-320f, -455f), 56f, GameSettings.InvertY, UiFactory.ButtonDark, UiFactory.Gold,
                "Yukarı/Aşağı Ters (uçak kumandası gibi)", 32, UiFactory.Cream, 650f, OnInvertChanged);

            _gyroToggle = UiFactory.MakeLabeledToggle(p, "Gyro", top, new Vector2(-320f, -540f), 56f, GameSettings.GyroEnabled, UiFactory.ButtonDark, UiFactory.Gold,
                "Jiroskop Kontrolü (Telefon Eğimi)", 32, UiFactory.Cream, 650f, OnGyroChanged);

            // Grafik Kalitesi: [Düşük] [Orta] [Yüksek] — anında uygulanır (aynı Airfix_GraphicsQuality anahtarı, Duraklat → Ayarlar ile ortak)
            _qualityButtons = UiFactory.MakeChoiceGroup(p, "GraphicsQuality", "Grafik Kalitesi", GameSettings.GraphicsQualityNames, top,
                new Vector2(0f, -665f), 700f, 72f, 30, 32, OnQualitySelected);
            UiFactory.SetChoice(_qualityButtons, GameSettings.GraphicsQuality);

            UiFactory.MakeButton(p, "Close", "Kaydet ve Kapat", new Vector2(0.5f, 0f), new Vector2(0f, 70f), new Vector2(400f, 88f),
                UiFactory.ButtonDark, UiFactory.Cream, 34, Back);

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

        private void OnVolumeLabel(float v) => _volumeValue.text = "%" + Mathf.RoundToInt(v * 100f);

        private void OnSensitivityLabel(float v) => _sensitivityValue.text = v.ToString("0.0") + "x";
    }
}
