using AirfixDogfighter.Combat;
using AirfixDogfighter.Core;
using UnityEngine;
using UnityEngine.UI;
using Loc = AirfixDogfighter.UI.LocalizationManager;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Görev arayüzü: sol üstte aktif görev + kalan hedef sayacı, altında teknoloji seviyesi paneli (seviye, yıldız ilerlemesi;
    /// seviye atlayınca ekran ortasında bant), ekranın üst ortasında kısa bildirimler ve
    /// "GÖREV TAMAMLANDI! ZAFER!" ekranı (Tekrar Oyna). Kendi Canvas'ını çalışma anında kurar.
    /// Metinler yalnızca MissionManager.Changed / Notification olaylarında değişir; her karede yalnızca bildirim
    /// görünürken saydamlık güncellenir.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MissionHUD : MonoBehaviour
    {
        private const float ReferenceWidth = 1920f;
        private const float ReferenceHeight = 1080f;
        private const float MissionPanelHeight = 160f;
        private const string FreeFlightHint = "Konakta serbestçe uç  •  Çalışma odası pistine in: tamir & ikmal";

        [SerializeField] private MissionManager _mission;
        [SerializeField] private float _notificationDuration = 2.8f;
        [SerializeField] private Color _panelColor = new Color(0.08f, 0.05f, 0.03f, 0.62f);
        [SerializeField] private Color _accentColor = new Color(1f, 0.78f, 0.35f);

        private Font _font;
        private Sprite _solidSprite;
        private Text _titleText;
        private Text _objectiveText;
        private Text _counterText;

        // Pist ikmal bandı (RunwayResupply.StateChanged ile açılır/kapanır; görünürken yalnızca yüzde değişince metin yazılır)
        private GameObject _resupplyBand;
        private Text _resupplyText;
        private Text _resupplyPercent;
        private Image _resupplyFill;
        private GameObject _resupplyBar;

        // Görev kartı büyük harfi dile uygun: Türkçe'de "Avcı Okulu" → "AVCI OKULU" (LocalizationManager.Upper, tr-TR)
        [SerializeField] private float _missionCardDuration = 5f;
        private string _toastKey;
        private bool _cardLanguageStale;
        private System.Action _onLanguageChanged;
        private CanvasGroup _cardGroup;
        private RectTransform _cardRect;
        private Text _cardNumber;
        private Text _cardTitle;
        private Text _cardGoal;
        private float _cardTimer;
        private AirfixDogfighter.Flight.RunwayResupply _resupply;
        private System.Action<AirfixDogfighter.Flight.RunwayResupply> _onResupply;
        private int _shownPercent = -1;
        private static readonly Color ResupplyColor = new Color(0.55f, 1f, 0.55f);
        private Image _progressFill;
        private CanvasGroup _toastGroup;
        private Text _toastText;
        private RectTransform _rootRect;
        private RectTransform _toastRect;
        private float _toastLayoutWidth = -1f;

        // Bildirim şeridi yerleşimi (1920×1080 referans): soldaki görev/teknoloji panelleri x = 30…670, sağ üstte Duraklat +
        // radar sütunu sağ kenardan 550 px; üstte ortada SKOR satırı (≈ -24…-70). Şerit ikisinin arasında, skorun altında.
        private const float LeftPanelsRight = 670f;
        private const float RightColumnWidth = 550f;
        private const float ToastGap = 22f;
        private const float ToastMinWidth = 420f;
        private const float ToastMaxWidth = 900f;
        private const float ToastHeight = 60f;
        private const float ToastY = -112f;
        private GameObject _victoryPanel;
        private Text _victoryScoreText;
        private Text _victoryKillsText;
        private float _toastTimer;

        [Header("Teknoloji seviyesi")]
        [SerializeField] private Color _techColor = new Color(0.45f, 0.85f, 1f);
        [SerializeField] private float _levelUpDuration = 3.2f;

        private static readonly string[] LevelUpDetails =
        {
            "", "SEVİYE 2 — Tüfek hasarı ve atış hızı arttı", "SEVİYE 3 — Çift namlu ateşi!",
            "SEVİYE 4 — Daha güçlü roketler", "SEVİYE 5 (MAKS) — Üçlü namlu ateşi!"
        };

        private Text _techTitle;
        private Text _techStars;
        private Image _techFill;
        private Image[] _techPips;
        private CanvasGroup _levelUpGroup;
        private RectTransform _levelUpRect;
        private Text _levelUpDetail;
        private float _levelUpTimer;
        private System.Action _onTechChanged;
        private System.Action<int> _onLevelUp;

        [Header("Aranma yıldızları (yalnızca Serbest Uçuş)")]
        [Tooltip("Sağ üst köşeye göre yıldız satırının merkezi: radarın (merkez -430, -262; 240 px) hemen altı.")]
        [SerializeField] private Vector2 _wantedPosition = new Vector2(-430f, -418f);
        [SerializeField] private float _wantedStarSize = 44f;
        [SerializeField] private float _wantedStarSpacing = 50f;
        [SerializeField] private Color _wantedOffColor = new Color(0.2f, 0.2f, 0.22f, 0.85f);
        [SerializeField] private Color _wantedOnColor = new Color(1f, 0.8f, 0.22f, 1f);
        [SerializeField] private Color _wantedBlinkColor = new Color(0.95f, 0.18f, 0.14f, 1f);

        private RectTransform _wantedRoot;
        private Image[] _wantedStars;
        private Image _wantedBarFill;
        private GameObject _wantedBar;
        private System.Action _onWantedChanged;
        private int _shownStars = -1;
        private bool _blinkPhase;
        private float _wantedPulse;

        private void Awake()
        {
            if (_mission == null) _mission = GetComponent<MissionManager>();
            if (_mission == null) _mission = FindAnyObjectByType<MissionManager>();
            _onTechChanged = RefreshTech;
            _onLevelUp = ShowLevelUp;
            _onWantedChanged = RefreshWanted;
            _onResupply = OnResupplyChanged;
            _onLanguageChanged = OnLanguageChanged;
            Build();
        }

        /// <summary>
        /// Dil değişti: panel (Changed ile MissionManager tetikler; burada da tazelenir), teknoloji paneli, görünür kart /
        /// ikmal bandı / bildirim ve zafer istatistikleri yeniden yazılır. Sabit etiketler LocalizedText ile güncellenir.
        /// </summary>
        private void OnLanguageChanged()
        {
            Refresh();
            RefreshTech();
            if (_victoryPanel.activeSelf) WriteVictoryStats();
            if (_cardTimer > 0f) WriteMissionCard();
            _cardLanguageStale = true;   // olay sırası: MissionManager sonra güncellerse Refresh kartı yeniden yazar
            if (_resupplyBand.activeSelf) OnResupplyChanged(_resupply);
            if (_toastKey != null) _toastText.text = Loc.T(_toastKey);
        }

        private void OnEnable()
        {
            Loc.OnLanguageChanged += _onLanguageChanged;
            MissionManager.Notification += ShowNotification;
            if (_mission != null) _mission.Changed += Refresh;
            if (_mission != null) _mission.MissionStarted += ShowMissionCard;
            TechLevelManager.Changed += _onTechChanged;
            TechLevelManager.LevelUp += _onLevelUp;
            AirfixDogfighter.AI.WantedSystem.Changed += _onWantedChanged;
            AirfixDogfighter.Flight.RunwayResupply.StateChanged += _onResupply;
        }

        private void OnDisable()
        {
            Loc.OnLanguageChanged -= _onLanguageChanged;
            MissionManager.Notification -= ShowNotification;
            if (_mission != null) _mission.Changed -= Refresh;
            if (_mission != null) _mission.MissionStarted -= ShowMissionCard;
            TechLevelManager.Changed -= _onTechChanged;
            TechLevelManager.LevelUp -= _onLevelUp;
            AirfixDogfighter.AI.WantedSystem.Changed -= _onWantedChanged;
            AirfixDogfighter.Flight.RunwayResupply.StateChanged -= _onResupply;
        }

        // ---------------------------------------------------------------- Görev kartı (her görev başında)

        private void ShowMissionCard()
        {
            // Yalnızca Hikaye modunda ve görev gerçekten başladıysa (hedef metni kurulduysa). HUD.Start, MissionManager.Start'tan
            // önce çalışırsa aşama henüz varsayılan Görev 1'dir — Serbest Uçuş'ta bile kart çıkıyordu; o durumda kartı
            // MissionStarted olayı gösterir.
            if (_mission == null || GameSettings.Mode != GameMode.Story || _mission.IsFreeFlight || !_mission.IsStoryMission ||
                string.IsNullOrEmpty(_mission.Goal)) return;
            WriteMissionCard();
            _cardTimer = _missionCardDuration;
            if (_levelUpTimer > 0f) _levelUpRect.anchoredPosition = new Vector2(0f, -45f);   // aynı anda seviye bandı varsa kartın altına
            _cardGroup.alpha = 0f;
        }

        /// <summary>Kart metinleri seçili dilde: "GÖREV 1/8 • ÇALIŞMA ODASI" / "AVCI OKULU" / "HEDEF: …" (kart açılınca ya da dil değişince).</summary>
        private void WriteMissionCard()
        {
            if (_mission == null || !_mission.IsStoryMission) return;
            _cardNumber.text = Loc.F("GÖREV {0}/{1}  •  {2}", _mission.MissionIndex + 1, _mission.TotalMissions, Loc.Upper(_mission.MissionPlace));
            _cardTitle.text = Loc.Upper(_mission.MissionName);
            _cardGoal.text = Loc.F("HEDEF: {0}", _mission.Goal);
        }

        /// <summary>Kart: hızla belirir, hafifçe oturur, süre sonunda yumuşakça söner (yalnızca görünürken çalışır).</summary>
        private void UpdateMissionCard()
        {
            _cardTimer -= Time.unscaledDeltaTime;
            float t = 1f - Mathf.Clamp01(_cardTimer / _missionCardDuration);
            _cardGroup.alpha = Mathf.Clamp01(Mathf.Min(t * 10f, (1f - t) * 6f));
            float s = 1f + 0.12f * Mathf.Exp(-t * 12f);
            _cardRect.localScale = new Vector3(s, s, 1f);
            if (_cardTimer <= 0f) _cardGroup.alpha = 0f;
        }

        private void BuildMissionCard(RectTransform root)
        {
            Vector2 center = new Vector2(0.5f, 0.5f);
            Image card = CreateImage("MissionCard", root, center, new Vector2(0f, 215f), new Vector2(1320f, 200f), new Color(0.06f, 0.04f, 0.02f, 0.86f));
            _cardRect = card.rectTransform;
            CreateImage("BorderTop", _cardRect, new Vector2(0.5f, 1f), new Vector2(0f, -3f), new Vector2(1320f, 6f), _accentColor);
            CreateImage("BorderBottom", _cardRect, new Vector2(0.5f, 0f), new Vector2(0f, 3f), new Vector2(1320f, 6f), _accentColor);

            _cardNumber = CreateText("Number", _cardRect, center, new Vector2(0f, 64f), new Vector2(1280f, 40f), 30, TextAnchor.MiddleCenter, _accentColor);
            _cardTitle = CreateText("Title", _cardRect, center, new Vector2(0f, 8f), new Vector2(1280f, 76f), 62, TextAnchor.MiddleCenter, Color.white);
            var shadow = _cardTitle.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(3f, -3f);
            _cardGoal = CreateText("Goal", _cardRect, center, new Vector2(0f, -56f), new Vector2(1280f, 44f), 32, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.88f));
            _cardGoal.horizontalOverflow = HorizontalWrapMode.Wrap;
            _cardGoal.resizeTextForBestFit = true;
            _cardGoal.resizeTextMinSize = 20;
            _cardGoal.resizeTextMaxSize = 32;

            _cardGroup = card.gameObject.AddComponent<CanvasGroup>();
            _cardGroup.alpha = 0f;
            _cardGroup.blocksRaycasts = false;
            _cardGroup.interactable = false;
        }

        // ---------------------------------------------------------------- Pist ikmal bandı

        private void OnResupplyChanged(AirfixDogfighter.Flight.RunwayResupply resupply)
        {
            _resupply = resupply;
            bool servicing = resupply != null && resupply.IsServicing;
            bool landing = resupply != null && resupply.IsLanding && !servicing;
            bool show = servicing || landing;
            if (_resupplyBand.activeSelf != show) _resupplyBand.SetActive(show);
            if (!show) return;

            // İniş animasyonu: yalnızca metin (dolum çubuğu yok); ikmal: metin + çubuk + yüzde
            _resupplyBar.SetActive(servicing);
            _resupplyPercent.gameObject.SetActive(servicing);
            if (landing)
            {
                _resupplyText.text = Loc.T(AirfixDogfighter.Flight.RunwayResupply.LandingMessage);
                _resupplyText.color = Color.white;
                return;
            }
            _resupplyText.text = Loc.T(resupply.IsComplete ? AirfixDogfighter.Flight.RunwayResupply.DoneMessage : AirfixDogfighter.Flight.RunwayResupply.ServiceMessage);
            _resupplyText.color = resupply.IsComplete ? _accentColor : ResupplyColor;
            _shownPercent = -1;
            UpdateResupply();
        }

        /// <summary>Bant görünürken: dolum çubuğu her kare, yüzde metni yalnızca değer değişince.</summary>
        private void UpdateResupply()
        {
            float progress = _resupply.Progress01;
            _resupplyFill.rectTransform.anchorMax = new Vector2(progress, 1f);
            int percent = Mathf.RoundToInt(progress * 100f);
            if (percent == _shownPercent) return;
            _shownPercent = percent;
            _resupplyPercent.text = Loc.F("%{0}", percent);   // TR "%40", EN "40%" (yalnızca yüzde değişince)
        }

        /// <summary>Ekran ortasının altında: koyu cam bant, yeşil ikmal metni, dolum çubuğu ve yüzde.</summary>
        private void BuildResupplyBand(RectTransform root)
        {
            Vector2 center = new Vector2(0.5f, 0.5f);
            Image band = CreateImage("ResupplyBand", root, center, new Vector2(0f, -170f), new Vector2(900f, 110f), new Color(0.02f, 0.06f, 0.03f, 0.8f));
            RectTransform rect = band.rectTransform;
            CreateImage("BorderTop", rect, new Vector2(0.5f, 1f), new Vector2(0f, -2f), new Vector2(900f, 4f), ResupplyColor);
            CreateImage("BorderBottom", rect, new Vector2(0.5f, 0f), new Vector2(0f, 2f), new Vector2(900f, 4f), ResupplyColor);

            _resupplyText = CreateText("ResupplyText", rect, center, new Vector2(0f, 18f), new Vector2(880f, 50f), 36, TextAnchor.MiddleCenter, ResupplyColor);
            var shadow = _resupplyText.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(2f, -2f);

            Image barBg = CreateImage("ResupplyBarBg", rect, center, new Vector2(-50f, -28f), new Vector2(700f, 14f), new Color(1f, 1f, 1f, 0.15f));
            _resupplyBar = barBg.gameObject;
            _resupplyFill = CreateImage("ResupplyBarFill", barBg.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero, ResupplyColor);
            RectTransform fill = _resupplyFill.rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0f, 1f);
            fill.pivot = Vector2.zero;
            fill.sizeDelta = Vector2.zero;
            _resupplyPercent = CreateText("ResupplyPercent", rect, center, new Vector2(370f, -28f), new Vector2(120f, 36f), 28, TextAnchor.MiddleCenter, Color.white);

            _resupplyBand = band.gameObject;
            _resupplyBand.SetActive(false);
        }

        // ---------------------------------------------------------------- Aranma yıldızları

        /// <summary>Yıldız sayısı / soğuma değişince (olay güdümlü): aktif yıldızlar altın, pasifler koyu gri; artışta nabız.</summary>
        private void RefreshWanted()
        {
            if (_wantedRoot == null) return;
            var wanted = AirfixDogfighter.AI.WantedSystem.Instance;
            int stars = wanted != null ? wanted.Stars : 0;
            if (stars > _shownStars && _shownStars >= 0) _wantedPulse = 0.45f;
            _shownStars = stars;
            _blinkPhase = false;
            SetWantedColors(stars, _wantedOnColor);
            bool cooling = wanted != null && wanted.IsCoolingDown && stars > 0;
            if (_wantedBar.activeSelf != cooling) _wantedBar.SetActive(cooling);
        }

        private void SetWantedColors(int stars, Color on)
        {
            for (int i = 0; i < _wantedStars.Length; i++) _wantedStars[i].color = i < stars ? on : _wantedOffColor;
        }

        /// <summary>Yalnızca nabız ya da soğuma sırasında iş yapar: yanıp sönme (altın ↔ kırmızı) yalnızca faz değişince renk yazar.</summary>
        private void UpdateWanted()
        {
            if (_wantedPulse > 0f)
            {
                _wantedPulse -= Time.unscaledDeltaTime;
                float s = 1f + 0.3f * Mathf.Sin(Mathf.Clamp01(_wantedPulse / 0.45f) * Mathf.PI);
                _wantedRoot.localScale = new Vector3(s, s, 1f);
                if (_wantedPulse <= 0f) _wantedRoot.localScale = Vector3.one;
            }

            var wanted = AirfixDogfighter.AI.WantedSystem.Instance;
            if (wanted == null || !wanted.IsCoolingDown || _shownStars <= 0) return;

            bool phase = Mathf.Repeat(Time.unscaledTime * 2.5f, 1f) >= 0.5f;
            if (phase != _blinkPhase)
            {
                _blinkPhase = phase;
                SetWantedColors(_shownStars, phase ? _wantedBlinkColor : _wantedOnColor);
            }
            _wantedBarFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(wanted.CooldownRemaining / Mathf.Max(0.01f, wanted.CooldownTime)), 1f);
        }

        /// <summary>Sağ üstte, radarın altında 5 havacılık yıldızı (koyu cam zemin, altın kenar) + soğuma çubuğu.</summary>
        private void BuildWantedPanel(RectTransform root)
        {
            Vector2 topRight = Vector2.one;
            float width = _wantedStarSpacing * 5f + 22f;
            Image back = CreateImage("WantedPanel", root, topRight, _wantedPosition, new Vector2(width, _wantedStarSize + 22f), new Color(0.05f, 0.03f, 0.02f, 0.55f));
            _wantedRoot = back.rectTransform;
            Color line = _accentColor;
            line.a = 0.7f;
            StretchX(CreateImage("LineTop", _wantedRoot, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 2f), line).rectTransform, 1f);

            Sprite starSprite = CreateStarSprite();
            Vector2 center = new Vector2(0.5f, 0.5f);
            _wantedStars = new Image[AirfixDogfighter.AI.WantedSystem.MaxStars];
            for (int i = 0; i < _wantedStars.Length; i++)
            {
                Image star = CreateImage("WantedStar" + (i + 1), _wantedRoot, center,
                    new Vector2((i - 2) * _wantedStarSpacing, 2f), new Vector2(_wantedStarSize, _wantedStarSize), _wantedOffColor);
                star.sprite = starSprite;
                star.preserveAspect = true;
                var shadow = star.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.6f);
                shadow.effectDistance = new Vector2(1.5f, -1.5f);
                _wantedStars[i] = star;
            }

            // Soğuma çubuğu (gizlenme süresi): yalnızca yıldızlar yanıp sönerken görünür
            Image barBg = CreateImage("WantedCooldownBg", _wantedRoot, new Vector2(0.5f, 0f), new Vector2(0f, 5f), new Vector2(width - 30f, 4f), new Color(1f, 1f, 1f, 0.15f));
            _wantedBar = barBg.gameObject;
            _wantedBarFill = CreateImage("WantedCooldownFill", barBg.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero, _wantedBlinkColor);
            RectTransform fill = _wantedBarFill.rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.pivot = Vector2.zero;
            fill.sizeDelta = Vector2.zero;
            _wantedBar.SetActive(false);
            _shownStars = 0;
        }

        /// <summary>
        /// Beş köşeli havacılık yıldızı: 4×4 süper örneklemeli keskin kenar, ince koyu kontur (renk çarpımıyla aynı tonun koyusu)
        /// ve üstten hafif parlama. Beyaz üretilir, Image.color ile boyanır. Yalnızca kurulumda bir kez.
        /// </summary>
        private Sprite CreateStarSprite()
        {
            const int size = 96;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "WantedStar",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };

            var points = new Vector2[10];
            for (int k = 0; k < 10; k++)
            {
                float angle = Mathf.PI * 0.5f + k * Mathf.PI / 5f;
                float radius = (k & 1) == 0 ? 0.95f : 0.4f;
                points[k] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius + new Vector2(0f, -0.05f);
            }

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float cover = 0f, inner = 0f;
                    for (int sy = 0; sy < 4; sy++)
                    {
                        for (int sx = 0; sx < 4; sx++)
                        {
                            var p = new Vector2((x + (sx + 0.5f) / 4f) / size * 2f - 1f, (y + (sy + 0.5f) / 4f) / size * 2f - 1f);
                            if (InPolygon(p, points, 1f)) cover += 1f / 16f;
                            if (InPolygon(p, points, 0.84f)) inner += 1f / 16f;
                        }
                    }
                    // Kontur koyu (0.45), iç kısım parlak; üst yarıda hafif ışık
                    float v = Mathf.Lerp(0.45f, 1f, cover > 0f ? inner / cover : 0f);
                    v = Mathf.Min(1f, v + Mathf.Max(0f, (y / (float)size) - 0.55f) * 0.25f);
                    byte c = (byte)(v * 255f);
                    pixels[y * size + x] = new Color32(c, c, c, (byte)(cover * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        /// <summary>Merkeze göre ölçeklenmiş çokgenin (yıldız) içinde mi — çift-tek kuralı.</summary>
        private static bool InPolygon(Vector2 p, Vector2[] polygon, float scale)
        {
            bool inside = false;
            var offset = new Vector2(0f, -0.05f);
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                Vector2 a = (polygon[i] - offset) * scale + offset;
                Vector2 b = (polygon[j] - offset) * scale + offset;
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        private void Start()
        {
            Refresh();
            RefreshTech();
            ShowMissionCard();   // Görev 1 kartı (MissionManager.Start, HUD aboneliğinden önce çalışmış olabilir)
        }

        private void Update()
        {
            if (_wantedRoot != null) UpdateWanted();
            if (_resupply != null && _resupply.IsServicing && _resupplyBand.activeSelf) UpdateResupply();
            if (_cardTimer > 0f) UpdateMissionCard();

            if (_levelUpTimer > 0f)
            {
                // Seviye atlama bandı: büyükten oturarak gelir, 3 sn görünür, yumuşakça söner
                _levelUpTimer -= Time.unscaledDeltaTime;
                float t = 1f - Mathf.Clamp01(_levelUpTimer / _levelUpDuration);   // 0 → 1
                _levelUpGroup.alpha = Mathf.Clamp01(Mathf.Min(t * 8f, (1f - t) * 5f));
                float s = 1f + 0.35f * Mathf.Exp(-t * 14f) + 0.03f * Mathf.Sin(t * 30f) * (1f - t);
                _levelUpRect.localScale = new Vector3(s, s, 1f);
                if (_levelUpTimer <= 0f) _levelUpGroup.alpha = 0f;
            }

            if (_toastTimer <= 0f) return;

            LayoutToast();
            _toastTimer -= Time.unscaledDeltaTime;
            float tt = _toastTimer / _notificationDuration;
            _toastGroup.alpha = Mathf.Clamp01(Mathf.Min(tt * 4f, (1f - tt) * 8f));   // hızlı giriş, yumuşak çıkış
            if (_toastTimer <= 0f) _toastGroup.alpha = 0f;
        }

        /// <summary>Teknoloji paneli: yalnızca TechLevelManager.Changed olayında (yıldız toplanınca) güncellenir.</summary>
        private void RefreshTech()
        {
            int level = TechLevelManager.Level;
            _techTitle.text = Loc.F("TEKNOLOJİ SEVİYESİ: {0}/{1}", Mathf.Clamp(level, 1, TechLevelManager.MaxLevel), TechLevelManager.MaxLevel);
            _techStars.text = TechLevelManager.IsMax
                ? Loc.T("MAKSİMUM")
                : Loc.F("{0} / {1} Yıldız", TechLevelManager.Stars, TechLevelManager.StarsRequired);
            _techFill.rectTransform.anchorMax = new Vector2(TechLevelManager.Progress01, 1f);
            for (int i = 0; i < _techPips.Length; i++)
            {
                _techPips[i].color = i < level ? _techColor : new Color(1f, 1f, 1f, 0.15f);
            }
        }

        private void ShowLevelUp(int level)
        {
            _levelUpDetail.text = Loc.T(LevelUpDetails[Mathf.Clamp(level, 1, TechLevelManager.MaxLevel) - 1]);
            _levelUpTimer = _levelUpDuration;
            // Görev kartı görünürken bant kartın altına iner (üst üste binmesin)
            _levelUpRect.anchoredPosition = new Vector2(0f, _cardTimer > 0f ? -45f : 90f);
            _levelUpGroup.alpha = 0f;
        }

        private void Refresh()
        {
            if (_mission == null) return;

            bool victory = _mission.CurrentStage == MissionManager.Stage.Victory;
            // Zafer istatistikleri yalnızca ekran açılırken (ya da dil değişince) yazılır
            if (victory && !_victoryPanel.activeSelf) WriteVictoryStats();
            _victoryPanel.SetActive(victory);
            _titleText.text = _mission.Title;
            _objectiveText.text = _mission.IsFreeFlight ? Loc.T(FreeFlightHint) : _mission.Objective;
            // Dil değişimi: MissionManager hedef metnini yeniden kurup Changed'i tetikledikten sonra kart da güncellenir
            if (_cardLanguageStale)
            {
                _cardLanguageStale = false;
                if (_cardTimer > 0f) WriteMissionCard();
            }

            if (_mission.IsFreeFlight)
            {
                // Serbest Uçuş: görev sayacı yok, yalnızca düşürülen düşman (olay güdümlü, her kare değil)
                _counterText.text = Loc.F("Zamansız keşif  •  Düşürülen düşman: {0}", _mission.Kills);
                _progressFill.rectTransform.anchorMax = new Vector2(0f, 1f);
                return;
            }

            int remaining = Mathf.Max(0, _mission.Remaining);
            int total = Mathf.Max(remaining, _mission.StageTotal);
            _counterText.text = victory ? Loc.T("Tüm hedefler yok edildi") : Loc.F("{0}: {1} / {2}", _mission.CounterLabel, remaining, total);
            _progressFill.rectTransform.anchorMax = new Vector2(total > 0 ? 1f - (float)remaining / total : 1f, 1f);
        }

        private void WriteVictoryStats()
        {
            _victoryScoreText.text = Loc.F("TOPLAM SKOR: {0}", AirfixDogfighter.AI.DogfightScore.Score);
            _victoryKillsText.text = Loc.F("YOK EDİLEN HEDEF: {0}", _mission.Kills);
        }

        /// <summary>
        /// Bildirimler Türkçe kaynak metin olarak gelir (kapı, ödül, aranma, görev geçişi): şeritte seçili dile çevrilir.
        /// Kaynak saklanır; şerit görünürken dil değişirse yeniden çevrilir.
        /// </summary>
        private void ShowNotification(string message)
        {
            _toastKey = message;
            _toastText.text = Loc.T(message);
            _toastTimer = _notificationDuration;
            LayoutToast();
        }

        /// <summary>
        /// Şeridi ekran ortasına hizalı, sol paneller ve sağ radar sütunuyla simetrik boşluk bırakacak genişlikte yerleştirir
        /// (skor satırının altında). Dar ekranda (4:3) boşluk yetmezse panellerin altına, ortaya iner. Yalnızca kanvas genişliği
        /// değişince hesaplanır; metin bestFit ile sığar.
        /// </summary>
        private void LayoutToast()
        {
            float w = _rootRect.rect.width;
            if (w <= 0f || Mathf.Approximately(w, _toastLayoutWidth)) return;
            _toastLayoutWidth = w;

            float halfFree = Mathf.Min(w * 0.5f - LeftPanelsRight, w * 0.5f - RightColumnWidth) - ToastGap;
            if (halfFree * 2f >= ToastMinWidth)
            {
                _toastRect.anchoredPosition = new Vector2(0f, ToastY);
                _toastRect.sizeDelta = new Vector2(Mathf.Min(halfFree * 2f, ToastMaxWidth), ToastHeight);
            }
            else
            {
                _toastRect.anchoredPosition = new Vector2(0f, -300f);
                _toastRect.sizeDelta = new Vector2(Mathf.Min(w - 60f, ToastMaxWidth), ToastHeight);
            }
        }

        // ---------------------------------------------------------------- Kurulum (Awake'te bir kez)

        private void Build()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            _solidSprite = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f));

            var canvasGo = new GameObject("MissionHUD_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            var root = (RectTransform)canvasGo.transform;

            // Sol üst: görev paneli
            Vector2 topLeft = new Vector2(0f, 1f);
            // Görev adı (1 satır) + aktif aşama hedefi (en fazla 2 satır) + sayaç + ilerleme çubuğu
            RectTransform panel = CreateImage("MissionPanel", root, topLeft, new Vector2(30f, -30f), new Vector2(640f, MissionPanelHeight), _panelColor).rectTransform;
            panel.pivot = topLeft;
            CreateImage("Accent", panel, topLeft, Vector2.zero, new Vector2(8f, MissionPanelHeight), _accentColor).rectTransform.pivot = topLeft;
            _titleText = CreateText("Title", panel, topLeft, new Vector2(24f, -12f), new Vector2(600f, 34f), 26, TextAnchor.UpperLeft, Color.white);
            _titleText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _titleText.resizeTextForBestFit = true;
            _titleText.resizeTextMinSize = 18;
            _titleText.resizeTextMaxSize = 26;
            _objectiveText = CreateText("Objective", panel, topLeft, new Vector2(24f, -50f), new Vector2(600f, 56f), 22, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.85f));
            _objectiveText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _objectiveText.verticalOverflow = VerticalWrapMode.Truncate;
            _objectiveText.fontStyle = FontStyle.Normal;
            _counterText = CreateText("Counter", panel, topLeft, new Vector2(24f, -112f), new Vector2(600f, 30f), 24, TextAnchor.UpperLeft, _accentColor);

            Image barBg = CreateImage("ProgressBg", panel, Vector2.zero, new Vector2(24f, 10f), new Vector2(592f, 6f), new Color(1f, 1f, 1f, 0.15f));
            barBg.rectTransform.pivot = Vector2.zero;
            _progressFill = CreateImage("ProgressFill", barBg.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero, _accentColor);
            RectTransform fill = _progressFill.rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0f, 1f);
            fill.pivot = Vector2.zero;
            fill.sizeDelta = Vector2.zero;

            BuildTechPanel(root, topLeft);
            BuildResupplyBand(root);
            BuildMissionCard(root);
            if (GameSettings.Mode == GameMode.FreeFlight) BuildWantedPanel(root);   // Hikaye modunda yok

            // Üst orta: bildirim şeridi (koyu cam + ince altın kenar çizgileri; konum/genişlik LayoutToast'ta)
            _rootRect = root;
            Vector2 topCenter = new Vector2(0.5f, 1f);
            Image toastBg = CreateImage("Toast", root, topCenter, new Vector2(0f, ToastY), new Vector2(ToastMinWidth, ToastHeight), new Color(0.05f, 0.03f, 0.02f, 0.72f));
            _toastRect = toastBg.rectTransform;
            _toastGroup = toastBg.gameObject.AddComponent<CanvasGroup>();
            _toastGroup.alpha = 0f;
            _toastGroup.blocksRaycasts = false;
            _toastGroup.interactable = false;
            Color line = _accentColor;
            line.a = 0.85f;
            StretchX(CreateImage("LineTop", _toastRect, topCenter, Vector2.zero, new Vector2(0f, 2f), line).rectTransform, 1f);
            StretchX(CreateImage("LineBottom", _toastRect, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 2f), line).rectTransform, 0f);
            _toastText = CreateText("ToastText", _toastRect, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, 30, TextAnchor.MiddleCenter, _accentColor);
            RectTransform toastTextRect = _toastText.rectTransform;
            toastTextRect.anchorMin = Vector2.zero;
            toastTextRect.anchorMax = Vector2.one;
            toastTextRect.sizeDelta = new Vector2(-28f, -8f);
            _toastText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _toastText.verticalOverflow = VerticalWrapMode.Truncate;
            _toastText.resizeTextForBestFit = true;
            _toastText.resizeTextMinSize = 18;
            _toastText.resizeTextMaxSize = 30;
            var toastShadow = _toastText.gameObject.AddComponent<Shadow>();
            toastShadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            toastShadow.effectDistance = new Vector2(1.5f, -1.5f);

            // Zafer ekranı
            Image overlay = CreateImage("VictoryPanel", root, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, new Color(0.03f, 0.02f, 0.01f, 0.78f));
            RectTransform overlayRect = overlay.rectTransform;
            overlayRect.anchorMin = Vector2.zero;
            overlayRect.anchorMax = Vector2.one;
            overlayRect.sizeDelta = Vector2.zero;
            overlay.raycastTarget = true;
            _victoryPanel = overlay.gameObject;

            Vector2 center = new Vector2(0.5f, 0.5f);
            RectTransform card = CreateImage("VictoryCard", overlayRect, center, new Vector2(0f, 10f), new Vector2(1500f, 640f), new Color(0.07f, 0.05f, 0.03f, 0.92f)).rectTransform;
            CreateImage("BorderTop", card, new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(1500f, 8f), _accentColor);
            CreateImage("BorderBottom", card, new Vector2(0.5f, 0f), new Vector2(0f, 4f), new Vector2(1500f, 8f), _accentColor);

            Text title = CreateText("VictoryTitle", card, center, new Vector2(0f, 205f), new Vector2(1460f, 110f), 66, TextAnchor.MiddleCenter, _accentColor);
            LocalizedText.Bind(title, "TEBRİKLER!\nTÜM HİKAYE GÖREVLERİ TAMAMLANDI!");
            title.lineSpacing = 0.95f;
            var titleShadow = title.gameObject.AddComponent<Shadow>();
            titleShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            titleShadow.effectDistance = new Vector2(3f, -3f);
            LocalizedText.Bind(CreateText("VictorySubtitle", card, center, new Vector2(0f, 90f), new Vector2(1400f, 40f), 28, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.7f)),
                "8 görev • Çalışma Odası • Alt Kat Salon • Kara Üssü • Banyo • Amerikan Mutfak • Hava Üssü — konak ele geçirildi");

            _victoryScoreText = CreateText("VictoryScore", card, center, new Vector2(-330f, 0f), new Vector2(640f, 70f), 46, TextAnchor.MiddleCenter, Color.white);
            _victoryKillsText = CreateText("VictoryKills", card, center, new Vector2(330f, 0f), new Vector2(640f, 70f), 46, TextAnchor.MiddleCenter, Color.white);

            CreateVictoryButton(card, "ReplayButton", "TEKRAR OYNA", new Vector2(-260f, -180f), _accentColor, new Color(0.12f, 0.07f, 0.03f),
                _mission != null ? new UnityEngine.Events.UnityAction(_mission.Restart) : null);
            CreateVictoryButton(card, "MenuButton", "ANA MENÜ", new Vector2(260f, -180f), new Color(0.22f, 0.16f, 0.1f), _accentColor,
                _mission != null ? new UnityEngine.Events.UnityAction(_mission.ReturnToMenu) : null);

            _victoryPanel.SetActive(false);
        }

        private void CreateVictoryButton(RectTransform parent, string objectName, string label, Vector2 position, Color background, Color textColor,
            UnityEngine.Events.UnityAction onClick)
        {
            Vector2 center = new Vector2(0.5f, 0.5f);
            Image image = CreateImage(objectName, parent, center, position, new Vector2(440f, 110f), background);
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            if (onClick != null) button.onClick.AddListener(onClick);
            LocalizedText.Bind(CreateText(objectName + "Text", image.rectTransform, center, Vector2.zero, new Vector2(420f, 100f), 42, TextAnchor.MiddleCenter, textColor), label);
        }

        /// <summary>
        /// Görev panelinin altında teknoloji paneli: "TEKNOLOJİ SEVİYESİ: n/5", sağda "x / y Yıldız", 5 seviye göstergesi ve
        /// ilerleme çubuğu. Ekran ortasında (bildirimin altında) "TEKNOLOJİ SEVİYESİ YÜKSELDİ!" bandı.
        /// </summary>
        private void BuildTechPanel(RectTransform root, Vector2 topLeft)
        {
            const float top = -30f - MissionPanelHeight - 10f, height = 96f;
            RectTransform panel = CreateImage("TechPanel", root, topLeft, new Vector2(30f, top), new Vector2(640f, height), _panelColor).rectTransform;
            panel.pivot = topLeft;
            CreateImage("Accent", panel, topLeft, Vector2.zero, new Vector2(8f, height), _techColor).rectTransform.pivot = topLeft;

            _techTitle = CreateText("TechTitle", panel, topLeft, new Vector2(24f, -12f), new Vector2(380f, 32f), 26, TextAnchor.UpperLeft, Color.white);
            _techStars = CreateText("TechStars", panel, Vector2.one, new Vector2(-120f, -28f), new Vector2(220f, 32f), 24, TextAnchor.UpperRight, _techColor);

            // 5 seviye göstergesi (ulaşılan seviyeler dolu)
            _techPips = new Image[TechLevelManager.MaxLevel];
            for (int i = 0; i < _techPips.Length; i++)
            {
                Image pip = CreateImage("LevelPip", panel, topLeft, new Vector2(24f + i * 46f, -52f), new Vector2(38f, 10f), new Color(1f, 1f, 1f, 0.15f));
                pip.rectTransform.pivot = topLeft;
                _techPips[i] = pip;
            }

            Image barBg = CreateImage("TechBarBg", panel, Vector2.zero, new Vector2(24f, 12f), new Vector2(592f, 10f), new Color(1f, 1f, 1f, 0.15f));
            barBg.rectTransform.pivot = Vector2.zero;
            _techFill = CreateImage("TechBarFill", barBg.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero, _techColor);
            RectTransform fill = _techFill.rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0f, 1f);
            fill.pivot = Vector2.zero;
            fill.sizeDelta = Vector2.zero;

            // Seviye atlama bandı
            Image band = CreateImage("TechLevelUp", root, new Vector2(0.5f, 0.5f), new Vector2(0f, 90f), new Vector2(1160f, 170f), new Color(0.03f, 0.06f, 0.1f, 0.85f));
            CreateImage("BorderTop", band.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -3f), new Vector2(1160f, 6f), _accentColor);
            CreateImage("BorderBottom", band.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 3f), new Vector2(1160f, 6f), _accentColor);
            Text title = CreateText("Title", band.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 24f), new Vector2(1140f, 90f), 64, TextAnchor.MiddleCenter, _accentColor);
            LocalizedText.Bind(title, "TEKNOLOJİ SEVİYESİ YÜKSELDİ!");
            var shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(3f, -3f);
            _levelUpDetail = CreateText("Detail", band.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -44f), new Vector2(1140f, 44f), 32, TextAnchor.MiddleCenter, _techColor);
            _levelUpGroup = band.gameObject.AddComponent<CanvasGroup>();
            _levelUpGroup.alpha = 0f;
            _levelUpGroup.blocksRaycasts = false;
            _levelUpGroup.interactable = false;
            _levelUpRect = band.rectTransform;
        }

        private Image CreateImage(string objectName, Transform parent, Vector2 anchor, Vector2 position, Vector2 size, Color color)
        {
            RectTransform rect = CreateRect(objectName, parent, anchor, position, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = _solidSprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private Text CreateText(string objectName, Transform parent, Vector2 anchor, Vector2 position, Vector2 size, int fontSize, TextAnchor alignment, Color color)
        {
            RectTransform rect = CreateRect(objectName, parent, anchor, position, size);
            if (alignment == TextAnchor.UpperLeft) rect.pivot = new Vector2(0f, 1f);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = _font;
            text.fontSize = fontSize;
            text.fontStyle = FontStyle.Bold;
            text.alignment = alignment;
            text.color = color;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        private static RectTransform CreateRect(string objectName, Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        /// <summary>Yatayda ebeveyne yayılan ince çizgi; y = 1 üst kenar, 0 alt kenar.</summary>
        private static void StretchX(RectTransform rect, float y)
        {
            rect.anchorMin = new Vector2(0f, y);
            rect.anchorMax = new Vector2(1f, y);
            rect.pivot = new Vector2(0.5f, y);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(0f, rect.sizeDelta.y);
        }
    }
}
