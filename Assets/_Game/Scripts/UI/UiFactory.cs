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
            // Sözlükte karşılığı olan sabit etiket: seçili dilde yazılır ve dil değişince kendiliğinden güncellenir
            if (LocalizationManager.Has(value)) LocalizedText.Bind(t, value);
            return t;
        }

        /// <summary>
        /// "Dil / Language: [Türkçe] [English]" seçici (koyu cam seçenek grubu). Seçim LocalizationManager.Current'a yazılır
        /// (PlayerPrefs "Airfix_Language") ve OnLanguageChanged ile tüm aktif yazılar anında güncellenir.
        /// </summary>
        public static Image[] MakeLanguageChoice(Transform parent, Vector2 anchor, Vector2 position, float width, float height, int fontSize, int captionSize)
        {
            Image[] buttons = null;
            buttons = MakeChoiceGroup(parent, "Language", "Dil / Language", LanguageNames, anchor, position, width, height, fontSize, captionSize,
                index =>
                {
                    GameSettings.Language = index == 1 ? Language.English : Language.Turkish;
                    SetChoice(buttons, index);
                });
            SetChoice(buttons, (int)GameSettings.Language);
            return buttons;
        }

        private static readonly string[] LanguageNames = { "Türkçe", "English" };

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

        /// <summary>Panel zemini: şeffaf koyu antrasit/lacivert cam (14, 18, 26, 175) — arkadaki 3D masa net görünür.</summary>
        public static readonly Color Glass = new Color32(14, 18, 26, 175);
        /// <summary>Başlık ve seçim vurgusu: sıcak amber/altın.</summary>
        public static readonly Color Gold = new Color(0.93f, 0.7f, 0.3f, 1f);
        /// <summary>Panel kenarlığı: ince altın/amber (235, 185, 75, 190).</summary>
        public static readonly Color FrameGold = new Color32(235, 185, 75, 190);
        /// <summary>Buton zemini: yarı saydam koyu gri-mavi (28, 36, 50, 210).</summary>
        public static readonly Color ButtonDark = new Color32(28, 36, 50, 210);
        /// <summary>Yüksek kontrastlı açık krem metin.</summary>
        public static readonly Color Cream = new Color(0.97f, 0.94f, 0.86f, 1f);
        /// <summary>İkincil (soluk) metin.</summary>
        public static readonly Color Muted = new Color(0.72f, 0.76f, 0.83f, 1f);
        public static readonly Color SliderTrack = new Color(0.27f, 0.31f, 0.39f, 1f);
        public static readonly Color SliderFill = new Color(0.82f, 0.6f, 0.24f, 1f);

        private static Sprite _border;

        /// <summary>
        /// 9-dilim çerçeve sprite'ı (2 px opak kenar, içi boş). Yarı saydam panellerde Outline/Shadow yerine kullanılır:
        /// uGUI Outline/Shadow panelin TAMAMININ kaydırılmış kopyalarını altına çizer; saydam camın arkasından altın+siyah
        /// kopyalar görünüp paneli opak kahverengiye çeviriyordu. Bu çerçeve yalnızca kenarı boyar.
        /// </summary>
        public static Sprite Border
        {
            get
            {
                if (_border != null) return _border;
                const int n = 16, edge = 2;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        bool onEdge = x < edge || y < edge || x >= n - edge || y >= n - edge;
                        px[y * n + x] = onEdge ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
                    }
                }
                tex.SetPixels32(px);
                tex.Apply();
                _border = Sprite.Create(tex, new Rect(0f, 0f, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                    new Vector4(4f, 4f, 4f, 4f));
                return _border;
            }
        }

        /// <summary>Ebeveyni kaplayan, yalnızca kenarı çizilen ince çerçeve (içi tamamen saydam, tıklamayı yutmaz).</summary>
        public static Image MakeBorder(Transform parent, string name, Color color, float pixelsPerUnitMultiplier = 1f)
        {
            Image img = MakeFill(parent, name, color);
            img.sprite = Border;
            img.type = Image.Type.Sliced;
            img.fillCenter = false;
            img.pixelsPerUnitMultiplier = pixelsPerUnitMultiplier;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>Yarı saydam panele ince altın/amber kenarlık (ilk çocuk; içerik üstünde çizilir). Kurulumda bir kez eklenir.</summary>
        public static void AddFrame(Graphic g)
        {
            Image frame = MakeBorder(g.transform, "Frame", FrameGold);
            frame.transform.SetAsFirstSibling();
        }

        /// <summary>
        /// Kaydırıcının üstüne başlık (sol üst) ve değer (sağ üst) yazısı ekler; ikisi de kaydırıcının çocuğu ve
        /// kök dikdörtgenin ÜSTÜNDE durur, tutamak (kök yüksekliği içinde kalır) hiçbir değerde yazıya binmez.
        /// </summary>
        public static TextMeshProUGUI MakeSliderCaption(Slider slider, string caption, int fontSize, Color captionColor, Color valueColor)
        {
            const float lift = 28f;          // kaydırıcının üst kenarından +28 px yukarıda (tutamak kök yüksekliğinin içinde kalır)
            const float valueWidth = 150f;   // "%100" / "1,0x"
            var root = (RectTransform)slider.transform;
            float w = root.sizeDelta.x;
            float h = fontSize + 12f;
            float labelWidth = Mathf.Max(360f, w - valueWidth);   // "Joystick Hassasiyeti" sonundaki "i" kesilmesin

            TextMeshProUGUI label = MakeText(root, "Caption", caption, fontSize, captionColor, TextAnchor.LowerLeft,
                new Vector2(0f, 1f), Vector2.zero, new Vector2(labelWidth, h));
            label.rectTransform.pivot = new Vector2(0f, 0f);
            label.rectTransform.anchoredPosition = new Vector2(0f, lift);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;

            TextMeshProUGUI value = MakeText(root, "Value", "", fontSize, valueColor, TextAnchor.LowerRight,
                new Vector2(1f, 1f), Vector2.zero, new Vector2(valueWidth, h));
            value.rectTransform.pivot = new Vector2(1f, 0f);
            value.rectTransform.anchoredPosition = new Vector2(0f, lift);
            value.textWrappingMode = TextWrappingModes.NoWrap;
            value.overflowMode = TextOverflowModes.Overflow;
            return value;
        }

        public static Button MakeButton(Transform parent, string name, string label, Vector2 anchor, Vector2 position, Vector2 size,
            Color background, Color textColor, int fontSize, UnityAction onClick)
        {
            Image img = MakeImage(parent, name, anchor, position, size, background);
            var button = img.gameObject.AddComponent<Button>();
            // Hover / basılı / seçili: altın çerçeve belirir (normalde gizli). ColorTint, çerçevenin rengini çarpar:
            // normal = alfa 0 → görünmez, diğerleri = beyaz → FrameGold'un tamamı. Saydam zemin rengi değişmez.
            Image hover = MakeBorder(img.transform, "HoverFrame", new Color(Gold.r, Gold.g, Gold.b, 1f), 0.75f);
            button.targetGraphic = hover;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(1f, 1f, 1f, 0f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            if (onClick != null) button.onClick.AddListener(onClick);
            if (!string.IsNullOrEmpty(label))
            {
                TextMeshProUGUI t = MakeText(img.transform, "Label", label, fontSize, textColor, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, size);
                t.textWrappingMode = TextWrappingModes.NoWrap;
            }
            return button;
        }

        /// <summary>Seçili seçenek zemini (amber cam).</summary>
        public static readonly Color ChoiceSelected = new Color32(150, 104, 36, 235);

        /// <summary>
        /// Başlıklı yatay seçenek grubu (ör. "Grafik Kalitesi: [Düşük] [Orta] [Yüksek]"), koyu cam butonlarla. position grubun
        /// merkezidir; başlık grubun sol üstünde durur. Döndürülen zeminler SetChoice ile seçili gösterilir (kurulum/tıklama anında).
        /// </summary>
        public static Image[] MakeChoiceGroup(Transform parent, string name, string caption, string[] options, Vector2 anchor, Vector2 position,
            float width, float height, int fontSize, int captionSize, UnityAction<int> onSelect)
        {
            RectTransform root = MakeRect(parent, name, anchor, anchor, position, new Vector2(width, height));
            TextMeshProUGUI cap = MakeText(root, "Caption", caption, captionSize, Cream, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(width * 0.5f, captionSize * 0.5f + 12f), new Vector2(width, captionSize + 8f));
            cap.textWrappingMode = TextWrappingModes.NoWrap;

            const float gap = 14f;
            float w = (width - gap * (options.Length - 1)) / options.Length;
            var backgrounds = new Image[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                int index = i;
                var pos = new Vector2(w * 0.5f + i * (w + gap), -height * 0.5f);
                Button b = MakeButton(root, "Option_" + i, options[i], new Vector2(0f, 1f), pos, new Vector2(w, height), ButtonDark, Cream, fontSize,
                    () => onSelect(index));
                Image bg = b.GetComponent<Image>();
                backgrounds[i] = bg;
            }
            return backgrounds;
        }

        /// <summary>Seçili seçeneği amber zemin + altın yazıyla, diğerlerini koyu camla gösterir.</summary>
        public static void SetChoice(Image[] backgrounds, int selected)
        {
            for (int i = 0; i < backgrounds.Length; i++)
            {
                bool on = i == selected;
                backgrounds[i].color = on ? ChoiceSelected : ButtonDark;
                TMP_Text label = backgrounds[i].GetComponentInChildren<TMP_Text>();
                if (label != null) label.color = on ? Color.white : Cream;
            }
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
