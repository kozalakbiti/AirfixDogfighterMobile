using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Kodla kurulan menüler için küçük uGUI fabrikası (yalnızca kurulumda, Awake'te çağrılır; sıcak yolda değil).
    /// Referans çözünürlük 1920×1080 (Scale With Screen Size, Match 0.5), metinler TextMeshPro SDF.
    /// </summary>
    public static class UiFactory
    {
        public const float ReferenceWidth = 1920f;
        public const float ReferenceHeight = 1080f;

        private static Font _font;
        private static Sprite _solid;

        public static Font Font => _font != null ? _font : (_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

        public static Sprite Solid
        {
            get
            {
                if (_solid != null) return _solid;
                var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                tex.SetPixel(0, 0, Color.white);
                tex.Apply();
                _solid = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f));
                return _solid;
            }
        }

        public static RectTransform MakeCanvas(Transform parent, string name, int sortingOrder)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            return (RectTransform)go.transform;
        }

        /// <summary>Çentikli ekranlar için Screen.safeArea'ya oturan tam ekran alt alan.</summary>
        public static RectTransform SafeArea(RectTransform canvas)
        {
            RectTransform r = MakeRect(canvas, "SafeArea", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Rect safe = Screen.safeArea;
            if (Screen.width > 0 && Screen.height > 0)
            {
                r.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
                r.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
            }
            return r;
        }

        public static RectTransform MakeRect(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = anchorMin;
            r.anchorMax = anchorMax;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = position;
            r.sizeDelta = size;
            return r;
        }

        public static Image MakeImage(Transform parent, string name, Vector2 anchor, Vector2 position, Vector2 size, Color color)
        {
            RectTransform r = MakeRect(parent, name, anchor, anchor, position, size);
            var img = r.gameObject.AddComponent<Image>();
            img.sprite = Solid;
            img.color = color;
            return img;
        }

        /// <summary>Ebeveyni tamamen kaplayan görsel (ör. karartma perdesi).</summary>
        public static Image MakeFill(Transform parent, string name, Color color)
        {
            RectTransform r = MakeRect(parent, name, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var img = r.gameObject.AddComponent<Image>();
            img.sprite = Solid;
            img.color = color;
            return img;
        }

        /// <summary>
        /// Keskin TextMeshPro (SDF) metin. Font: TMP Settings'teki varsayılan font (TMP Essential Resources → LiberationSans SDF;
        /// Türkçe karakterler dinamik fallback ile). Satır kaydırma açık, taşma görünür.
        /// </summary>
        public static TextMeshProUGUI MakeText(Transform parent, string name, string value, int size, Color color, TextAnchor align,
            Vector2 anchor, Vector2 position, Vector2 rectSize, bool bold = true)
        {
            RectTransform r = MakeRect(parent, name, anchor, anchor, position, rectSize);
            var t = r.gameObject.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset font = DefaultFont;
            if (font != null) t.font = font;
            t.text = value;
            t.fontSize = size;
            t.color = color;
            t.alignment = ToTmp(align);
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static bool _warnedFont;

        /// <summary>TMP varsayılan fontu; TMP Essential Resources içe aktarılmamışsa bir kez uyarır.</summary>
        public static TMP_FontAsset DefaultFont
        {
            get
            {
                TMP_FontAsset f = TMP_Settings.instance != null ? TMP_Settings.defaultFontAsset : null;
                if (f == null && !_warnedFont)
                {
                    _warnedFont = true;
                    Debug.LogWarning("[Airfix] TextMeshPro varsayılan fontu yok: Window → TextMeshPro → Import TMP Essential Resources çalıştırın.");
                }
                return f;
            }
        }

        public static TextAlignmentOptions ToTmp(TextAnchor a)
        {
            switch (a)
            {
                case TextAnchor.UpperLeft: return TextAlignmentOptions.TopLeft;
                case TextAnchor.UpperCenter: return TextAlignmentOptions.Top;
                case TextAnchor.UpperRight: return TextAlignmentOptions.TopRight;
                case TextAnchor.MiddleLeft: return TextAlignmentOptions.Left;
                case TextAnchor.MiddleRight: return TextAlignmentOptions.Right;
                case TextAnchor.LowerLeft: return TextAlignmentOptions.BottomLeft;
                case TextAnchor.LowerCenter: return TextAlignmentOptions.Bottom;
                case TextAnchor.LowerRight: return TextAlignmentOptions.BottomRight;
                default: return TextAlignmentOptions.Center;
            }
        }

        // ---------------------------------------------------------------- Tema: yarı saydam koyu cam + amber/altın vurgu

        /// <summary>Panel zemini: koyu füme/lacivert cam (RGBA 18, 22, 30, 215).</summary>
        public static readonly Color Glass = new Color(18f / 255f, 22f / 255f, 30f / 255f, 215f / 255f);
        /// <summary>İnce kenarlık, başlık ve seçim vurgusu: sıcak amber/altın.</summary>
        public static readonly Color Gold = new Color(0.93f, 0.7f, 0.3f, 1f);
        /// <summary>Koyu modern buton zemini.</summary>
        public static readonly Color ButtonDark = new Color(0.15f, 0.18f, 0.24f, 0.96f);
        /// <summary>Yüksek kontrastlı açık krem metin.</summary>
        public static readonly Color Cream = new Color(0.97f, 0.94f, 0.86f, 1f);
        /// <summary>İkincil (soluk) metin.</summary>
        public static readonly Color Muted = new Color(0.72f, 0.76f, 0.83f, 1f);
        public static readonly Color SliderTrack = new Color(0.27f, 0.31f, 0.39f, 1f);
        public static readonly Color SliderFill = new Color(0.82f, 0.6f, 0.24f, 1f);

        /// <summary>Panellere ince sıcak altın kenarlık + yumuşak alt gölge. Kurulumda bir kez eklenir.</summary>
        public static void AddFrame(Graphic g)
        {
            var outline = g.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(Gold.r, Gold.g, Gold.b, 0.85f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);
            var shadow = g.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.5f);
            shadow.effectDistance = new Vector2(5f, -7f);
        }

        /// <summary>
        /// Kaydırıcının üstüne başlık (sol üst) ve değer (sağ üst) yazısı ekler; ikisi de kaydırıcının çocuğu ve
        /// kök dikdörtgenin ÜSTÜNDE durur, tutamak (kök yüksekliği içinde kalır) hiçbir değerde yazıya binmez.
        /// </summary>
        public static TextMeshProUGUI MakeSliderCaption(Slider slider, string caption, int fontSize, Color captionColor, Color valueColor)
        {
            var root = (RectTransform)slider.transform;
            float w = root.sizeDelta.x;
            float h = fontSize + 12f;
            TextMeshProUGUI label = MakeText(root, "Caption", caption, fontSize, captionColor, TextAnchor.LowerLeft,
                new Vector2(0f, 1f), Vector2.zero, new Vector2(w * 0.7f, h));
            label.rectTransform.pivot = new Vector2(0f, 0f);
            label.rectTransform.anchoredPosition = new Vector2(0f, 6f);

            TextMeshProUGUI value = MakeText(root, "Value", "", fontSize, valueColor, TextAnchor.LowerRight,
                new Vector2(1f, 1f), Vector2.zero, new Vector2(w * 0.3f, h));
            value.rectTransform.pivot = new Vector2(1f, 0f);
            value.rectTransform.anchoredPosition = new Vector2(0f, 6f);
            value.textWrappingMode = TextWrappingModes.NoWrap;
            return value;
        }

        public static Button MakeButton(Transform parent, string name, string label, Vector2 anchor, Vector2 position, Vector2 size,
            Color background, Color textColor, int fontSize, UnityAction onClick)
        {
            Image img = MakeImage(parent, name, anchor, position, size, background);
            var button = img.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1f, 1f, 1f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            var edge = img.gameObject.AddComponent<Outline>();     // ince, soluk altın kenar (modern koyu buton)
            edge.effectColor = new Color(Gold.r, Gold.g, Gold.b, 0.35f);
            edge.effectDistance = new Vector2(1f, -1f);
            var shadow = img.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
            shadow.effectDistance = new Vector2(2f, -3f);
            if (onClick != null) button.onClick.AddListener(onClick);
            if (!string.IsNullOrEmpty(label))
            {
                TextMeshProUGUI t = MakeText(img.transform, "Label", label, fontSize, textColor, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, size);
                t.textWrappingMode = TextWrappingModes.NoWrap;
            }
            return button;
        }

        public static Slider MakeSlider(Transform parent, string name, Vector2 anchor, Vector2 position, Vector2 size,
            float min, float max, float value, Color track, Color fill, Color handle, UnityAction<float> onChanged)
        {
            RectTransform root = MakeRect(parent, name, anchor, anchor, position, size);
            Image bg = MakeFill(root, "Background", track);
            bg.rectTransform.offsetMin = new Vector2(0f, size.y * 0.3f);
            bg.rectTransform.offsetMax = new Vector2(0f, -size.y * 0.3f);

            RectTransform fillArea = MakeRect(root, "FillArea", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            fillArea.offsetMin = new Vector2(0f, size.y * 0.3f);
            fillArea.offsetMax = new Vector2(0f, -size.y * 0.3f);
            Image fillImg = MakeFill(fillArea, "Fill", fill);

            RectTransform handleArea = MakeRect(root, "HandleArea", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            handleArea.offsetMin = new Vector2(size.y * 0.5f, 0f);
            handleArea.offsetMax = new Vector2(-size.y * 0.5f, 0f);
            Image handleImg = MakeImage(handleArea, "Handle", new Vector2(0f, 0.5f), Vector2.zero, new Vector2(size.y, size.y), handle);

            var slider = root.gameObject.AddComponent<Slider>();
            slider.fillRect = fillImg.rectTransform;
            slider.handleRect = handleImg.rectTransform;
            slider.targetGraphic = handleImg;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(value);
            if (onChanged != null) slider.onValueChanged.AddListener(onChanged);
            return slider;
        }

        public static Toggle MakeToggle(Transform parent, string name, Vector2 anchor, Vector2 position, float boxSize,
            bool value, Color box, Color check, UnityAction<bool> onChanged)
        {
            Image bg = MakeImage(parent, name, anchor, position, new Vector2(boxSize, boxSize), box);
            Image mark = MakeImage(bg.transform, "Checkmark", new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(boxSize * 0.6f, boxSize * 0.6f), check);
            var toggle = bg.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = bg;
            toggle.graphic = mark;
            toggle.SetIsOnWithoutNotify(value);
            if (onChanged != null) toggle.onValueChanged.AddListener(onChanged);
            return toggle;
        }

        /// <summary>
        /// Etiketli toggle: etiket toggle'ın çocuğudur ve raycast alır, böylece yazıya dokunmak da tiki değiştirir
        /// (yalnızca küçük kutuya isabet etmek gerekmez).
        /// </summary>
        public static Toggle MakeLabeledToggle(Transform parent, string name, Vector2 anchor, Vector2 position, float boxSize,
            bool value, Color box, Color check, string label, int fontSize, Color labelColor, float labelWidth, UnityAction<bool> onChanged)
        {
            Toggle toggle = MakeToggle(parent, name, anchor, position, boxSize, value, box, check, onChanged);
            float gap = boxSize * 0.3f;
            TextMeshProUGUI t = MakeText(toggle.transform, "Label", label, fontSize, labelColor, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f),
                new Vector2(boxSize * 0.5f + gap + labelWidth * 0.5f, 0f), new Vector2(labelWidth, boxSize));
            t.raycastTarget = true;
            return toggle;
        }
    }
}
