using UnityEngine;
using UnityEngine.EventSystems;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Sürüklemeli sanal joystick. Dokunmatik ve fare (EventSystem) ile çalışır; Update kullanmaz.
    /// Bu bileşen dokunma alanına (görünmez Image) eklenir; tutamak bu alanın merkezine göre hareket eder.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class VirtualJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [SerializeField] private RectTransform _handle;
        [SerializeField] private float _radius = 120f;
        [SerializeField, Range(0f, 0.5f)] private float _deadZone = 0.08f;

        private RectTransform _rectTransform;
        private int _pointerId = int.MinValue;
        private float _sensitivity = 1f;   // ana menü AYARLAR: joystick hassasiyeti
        private System.Action _onControlsChanged; // tek seferlik delegate (abone ol/çık allocation yapmasın)

        public Vector2 Value { get; private set; }
        public bool IsHeld => _pointerId != int.MinValue;

        private void Awake()
        {
            _rectTransform = (RectTransform)transform;
            _onControlsChanged = ReadSettings;
        }

        private void OnEnable()
        {
            ReadSettings();
            GameSettings.ControlsChanged += _onControlsChanged;
        }

        // Duraklat menüsündeki Ayarlar'dan değişince canlı uygula (yalnızca değer değişince çağrılır).
        private void ReadSettings()
        {
            _sensitivity = GameSettings.JoystickSensitivity;
        }

        public void Configure(RectTransform handle, float radius)
        {
            _handle = handle;
            _radius = radius;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (IsHeld) return;
            _pointerId = eventData.pointerId;
            UpdateValue(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _pointerId) return;
            UpdateValue(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId != _pointerId) return;
            Release();
        }

        private void OnDisable()
        {
            GameSettings.ControlsChanged -= _onControlsChanged;
            Release();
        }

        private void UpdateValue(PointerEventData eventData)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _rectTransform, eventData.position, eventData.pressEventCamera, out Vector2 local))
            {
                return;
            }

            // Pivot'tan bağımsız olarak dikdörtgen merkezine göre hesapla.
            local -= _rectTransform.rect.center;
            Vector2 clamped = Vector2.ClampMagnitude(local, _radius);
            if (_handle != null) _handle.anchoredPosition = clamped;

            Vector2 value = clamped / _radius;
            float magnitude = value.magnitude;
            if (magnitude < _deadZone)
            {
                Value = Vector2.zero;
            }
            else
            {
                // Ölü bölge sonrası 0-1 aralığına yeniden ölçekle.
                Vector2 v = value / magnitude * (Mathf.InverseLerp(_deadZone, 1f, magnitude) * _sensitivity);
                if (v.sqrMagnitude > 1f) v.Normalize();
                Value = v;
            }
        }

        private void Release()
        {
            _pointerId = int.MinValue;
            Value = Vector2.zero;
            if (_handle != null) _handle.anchoredPosition = Vector2.zero;
        }
    }
}
