using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Sabit bir etiketi (buton yazısı, başlık, 3D masa notu) seçili dilde tutar: LocalizationManager.OnLanguageChanged
    /// olayında metni yeniden yazar (Update yok). Kod etiketi daha sonra kendisi değiştirirse (dinamik metin) bileşen
    /// bunu fark eder ve kendini kaldırır — o metni kuran denetleyici dil değişimini kendisi işler.
    /// UiFactory.MakeText ve HUD metin fabrikaları sözlükte karşılığı olan metinlere bunu otomatik ekler.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LocalizedText : MonoBehaviour
    {
        private string _key;
        private string _prefix;
        private string _applied;
        private TMP_Text _tmp;
        private Text _legacy;
        private System.Action _onChanged;

        /// <summary>TMP metnine bağlar ve hemen seçili dilde yazar. prefix çevrilmeden başa eklenir (ör. daktilo etiketi).</summary>
        public static LocalizedText Bind(TMP_Text text, string key, string prefix = null)
        {
            if (text == null || string.IsNullOrEmpty(key)) return null;
            LocalizedText l = Get(text.gameObject);
            l._tmp = text;
            l.Setup(key, prefix);
            return l;
        }

        /// <summary>Eski uGUI Text'e bağlar (savaş HUD'u).</summary>
        public static LocalizedText Bind(Text text, string key, string prefix = null)
        {
            if (text == null || string.IsNullOrEmpty(key)) return null;
            LocalizedText l = Get(text.gameObject);
            l._legacy = text;
            l.Setup(key, prefix);
            return l;
        }

        private static LocalizedText Get(GameObject go)
        {
            return go.TryGetComponent(out LocalizedText existing) ? existing : go.AddComponent<LocalizedText>();
        }

        private void Setup(string key, string prefix)
        {
            _key = key;
            _prefix = prefix;
            _applied = null;
            Apply();
        }

        private void Awake()
        {
            _onChanged = Apply;
        }

        private void OnEnable()
        {
            if (_onChanged == null) _onChanged = Apply;
            LocalizationManager.OnLanguageChanged += _onChanged;
            Apply();   // kapalıyken dil değiştiyse
        }

        private void OnDisable()
        {
            LocalizationManager.OnLanguageChanged -= _onChanged;
        }

        private void Apply()
        {
            if (_key == null) return;
            string current = _tmp != null ? _tmp.text : _legacy != null ? _legacy.text : null;
            if (_applied != null && current != _applied)
            {
                // Metin kodla değiştirildi: artık bu etiket dinamik, bağlantıyı bırak
                _key = null;
                Destroy(this);
                return;
            }

            string value = _prefix != null ? _prefix + LocalizationManager.T(_key) : LocalizationManager.T(_key);
            if (value == current)
            {
                _applied = value;
                return;
            }
            if (_tmp != null) _tmp.text = value;
            else if (_legacy != null) _legacy.text = value;
            _applied = value;
        }
    }
}
