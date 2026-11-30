using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Basılı tutulduğu sürece aktif olan dokunmatik/fare butonu (Turbo, Fren vb.).
    /// Parmak buton dışına kaysa bile bırakılana kadar basılı kalır.
    /// </summary>
    [RequireComponent(typeof(Image))]
    public sealed class HoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        [SerializeField] private Color _normalColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] private Color _pressedColor = new Color(1f, 1f, 1f, 0.75f);
        [SerializeField] private float _pressedScale = 0.92f;

        private Image _image;
        private Transform _transform;
        private int _pointerId = int.MinValue;

        public bool IsPressed => _pointerId != int.MinValue;

        private void Awake()
        {
            _image = GetComponent<Image>();
            _transform = transform;
            ApplyVisual();
        }

        public void SetColors(Color normal, Color pressed)
        {
            _normalColor = normal;
            _pressedColor = pressed;
            if (_image != null) ApplyVisual();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (IsPressed) return;
            _pointerId = eventData.pointerId;
            ApplyVisual();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId != _pointerId) return;
            _pointerId = int.MinValue;
            ApplyVisual();
        }

        private void OnDisable()
        {
            _pointerId = int.MinValue;
            if (_image != null) ApplyVisual();
        }

        private void ApplyVisual()
        {
            bool pressed = IsPressed;
            _image.color = pressed ? _pressedColor : _normalColor;
            float scale = pressed ? _pressedScale : 1f;
            _transform.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
