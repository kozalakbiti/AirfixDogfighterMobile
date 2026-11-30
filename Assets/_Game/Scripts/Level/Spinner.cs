using UnityEngine;

namespace AirfixDogfighter.Level
{
    /// <summary>
    /// Sabit hızla dönen dekor (tavan vantilatörü vb.). Kinematik Rigidbody varsa fizik adımında
    /// MoveRotation ile döner (çarpışmalar doğru çalışır), yoksa transform döndürülür.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Spinner : MonoBehaviour
    {
        [SerializeField] private Vector3 _localAxis = Vector3.up;
        [SerializeField] private float _degreesPerSecond = 90f;

        private Rigidbody _rb;
        private Transform _transform;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _transform = transform;
            if (_rb != null) _rb.isKinematic = true;
        }

        private void Update()
        {
            if (_rb == null) _transform.Rotate(_localAxis, _degreesPerSecond * Time.deltaTime, Space.Self);
        }

        private void FixedUpdate()
        {
            if (_rb != null)
            {
                _rb.MoveRotation(_rb.rotation * Quaternion.AngleAxis(_degreesPerSecond * Time.fixedDeltaTime, _localAxis));
            }
        }
    }
}
