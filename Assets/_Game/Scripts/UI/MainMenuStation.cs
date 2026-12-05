using UnityEngine;
using UnityEngine.EventSystems;

namespace AirfixDogfighter.UI
{
    /// <summary>Masadaki istasyonlar. Değerler sahnede serileştirilir: sıra değişmez (Play = hangar = HİKAYE SEFERİ).</summary>
    public enum MainMenuStationKind
    {
        Play = 0,
        Paint = 1,
        Settings = 2,
        FreeFlight = 3
    }

    /// <summary>
    /// Çalışma masasındaki tıklanabilir 3D istasyon (collider + kameradaki PhysicsRaycaster ile; dokunmatik ve fare).
    /// Üzerine gelince sarı not etiketi hafifçe büyür. Update kullanmaz.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class MainMenuStation : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private MainMenuStationKind _kind;
        [SerializeField] private MainMenuController _controller;
        [SerializeField] private Transform _stickyNote;
        [SerializeField] private float _hoverScale = 1.12f;

        private Vector3 _noteScale = Vector3.one;

        public MainMenuStationKind Kind => _kind;

        private void Awake()
        {
            if (_stickyNote != null) _noteScale = _stickyNote.localScale;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            SetHover(false);
            if (_controller != null) _controller.OnStationClicked(_kind);
        }

        public void OnPointerEnter(PointerEventData eventData) => SetHover(true);

        public void OnPointerExit(PointerEventData eventData) => SetHover(false);

        private void SetHover(bool on)
        {
            if (_stickyNote != null) _stickyNote.localScale = on ? _noteScale * _hoverScale : _noteScale;
        }
    }
}
