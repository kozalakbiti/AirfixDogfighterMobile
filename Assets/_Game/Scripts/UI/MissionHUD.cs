using AirfixDogfighter.Core;
using UnityEngine;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Görev arayüzü: sol üstte aktif görev + kalan hedef sayacı, ekranın üst ortasında kısa bildirimler ve
    /// "GÖREV TAMAMLANDI! ZAFER!" ekranı (Tekrar Oyna). Kendi Canvas'ını çalışma anında kurar.
    /// Metinler yalnızca MissionManager.Changed / Notification olaylarında değişir; her karede yalnızca bildirim
    /// görünürken saydamlık güncellenir.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MissionHUD : MonoBehaviour
    {
        private const float ReferenceWidth = 1920f;
        private const float ReferenceHeight = 1080f;

        [SerializeField] private MissionManager _mission;
        [SerializeField] private float _notificationDuration = 2.8f;
        [SerializeField] private Color _panelColor = new Color(0.08f, 0.05f, 0.03f, 0.62f);
        [SerializeField] private Color _accentColor = new Color(1f, 0.78f, 0.35f);

        private Font _font;
        private Sprite _solidSprite;
        private Text _titleText;
        private Text _counterText;
        private Image _progressFill;
        private CanvasGroup _toastGroup;
        private Text _toastText;
        private GameObject _victoryPanel;
        private float _toastTimer;

        private void Awake()
        {
            if (_mission == null) _mission = GetComponent<MissionManager>();
            if (_mission == null) _mission = FindAnyObjectByType<MissionManager>();
            Build();
        }

        private void OnEnable()
        {
            MissionManager.Notification += ShowNotification;
            if (_mission != null) _mission.Changed += Refresh;
        }

        private void OnDisable()
        {
            MissionManager.Notification -= ShowNotification;
            if (_mission != null) _mission.Changed -= Refresh;
        }

        private void Start()
        {
            Refresh();
        }

        private void Update()
        {
            if (_toastTimer <= 0f) return;

            _toastTimer -= Time.unscaledDeltaTime;
            float t = _toastTimer / _notificationDuration;
            _toastGroup.alpha = Mathf.Clamp01(Mathf.Min(t * 4f, (1f - t) * 8f));   // hızlı giriş, yumuşak çıkış
            if (_toastTimer <= 0f) _toastGroup.alpha = 0f;
        }

        private void Refresh()
        {
            if (_mission == null) return;

            bool victory = _mission.CurrentStage == MissionManager.Stage.Victory;
            _victoryPanel.SetActive(victory);
            _titleText.text = _mission.Title;

            int remaining = Mathf.Max(0, _mission.Remaining);
            int total = Mathf.Max(remaining, _mission.StageTotal);
            _counterText.text = victory ? "Tüm hedefler yok edildi" : _mission.CounterLabel + ": " + remaining + " / " + total;
            _progressFill.rectTransform.anchorMax = new Vector2(total > 0 ? 1f - (float)remaining / total : 1f, 1f);
        }

        private void ShowNotification(string message)
        {
            _toastText.text = message;
            _toastTimer = _notificationDuration;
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
            RectTransform panel = CreateImage("MissionPanel", root, topLeft, new Vector2(30f, -30f), new Vector2(640f, 132f), _panelColor).rectTransform;
            panel.pivot = topLeft;
            CreateImage("Accent", panel, topLeft, Vector2.zero, new Vector2(8f, 132f), _accentColor).rectTransform.pivot = topLeft;
            _titleText = CreateText("Title", panel, topLeft, new Vector2(24f, -14f), new Vector2(600f, 64f), 26, TextAnchor.UpperLeft, Color.white);
            _titleText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _counterText = CreateText("Counter", panel, topLeft, new Vector2(24f, -80f), new Vector2(600f, 30f), 24, TextAnchor.UpperLeft, _accentColor);

            Image barBg = CreateImage("ProgressBg", panel, Vector2.zero, new Vector2(24f, 10f), new Vector2(592f, 6f), new Color(1f, 1f, 1f, 0.15f));
            barBg.rectTransform.pivot = Vector2.zero;
            _progressFill = CreateImage("ProgressFill", barBg.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero, _accentColor);
            RectTransform fill = _progressFill.rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0f, 1f);
            fill.pivot = Vector2.zero;
            fill.sizeDelta = Vector2.zero;

            // Üst orta: bildirim
            Vector2 topCenter = new Vector2(0.5f, 1f);
            Image toastBg = CreateImage("Toast", root, topCenter, new Vector2(0f, -190f), new Vector2(980f, 76f), new Color(0.05f, 0.03f, 0.02f, 0.7f));
            _toastGroup = toastBg.gameObject.AddComponent<CanvasGroup>();
            _toastGroup.alpha = 0f;
            _toastGroup.blocksRaycasts = false;
            _toastText = CreateText("ToastText", toastBg.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(960f, 70f), 34, TextAnchor.MiddleCenter, _accentColor);

            // Zafer ekranı
            Image overlay = CreateImage("VictoryPanel", root, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, new Color(0.03f, 0.02f, 0.01f, 0.78f));
            RectTransform overlayRect = overlay.rectTransform;
            overlayRect.anchorMin = Vector2.zero;
            overlayRect.anchorMax = Vector2.one;
            overlayRect.sizeDelta = Vector2.zero;
            overlay.raycastTarget = true;
            _victoryPanel = overlay.gameObject;

            Vector2 center = new Vector2(0.5f, 0.5f);
            CreateText("VictoryTitle", overlayRect, center, new Vector2(0f, 90f), new Vector2(1600f, 120f), 84, TextAnchor.MiddleCenter, _accentColor).text = "GÖREV TAMAMLANDI! ZAFER!";

            Image buttonImage = CreateImage("ReplayButton", overlayRect, center, new Vector2(0f, -70f), new Vector2(420f, 110f), _accentColor);
            buttonImage.raycastTarget = true;
            var button = buttonImage.gameObject.AddComponent<Button>();
            button.targetGraphic = buttonImage;
            if (_mission != null) button.onClick.AddListener(_mission.Restart);
            CreateText("ReplayText", buttonImage.rectTransform, center, Vector2.zero, new Vector2(400f, 100f), 44, TextAnchor.MiddleCenter, new Color(0.12f, 0.07f, 0.03f)).text = "TEKRAR OYNA";

            _victoryPanel.SetActive(false);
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
    }
}
