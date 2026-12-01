using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Kodla kurulan menüler için küçük uGUI fabrikası (yalnızca kurulumda, Awake'te çağrılır; sıcak yolda değil).
    /// Referans çözünürlük 1920×1080, LegacyRuntime fontu.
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

        public static Text MakeText(Transform parent, string name, string value, int size, Color color, TextAnchor align,
            Vector2 anchor, Vector2 position, Vector2 rectSize, bool bold = true)
        {
            RectTransform r = MakeRect(parent, name, anchor, anchor, position, rectSize);
            var t = r.gameObject.AddComponent<Text>();
            t.font = Font;
            t.text = value;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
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
            if (onClick != null) button.onClick.AddListener(onClick);
            if (!string.IsNullOrEmpty(label))
            {
                Text t = MakeText(img.transform, "Label", label, fontSize, textColor, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, size);
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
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
            Text t = MakeText(toggle.transform, "Label", label, fontSize, labelColor, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f),
                new Vector2(boxSize * 0.5f + gap + labelWidth * 0.5f, 0f), new Vector2(labelWidth, boxSize));
            t.raycastTarget = true;
            return toggle;
        }
    }
}
