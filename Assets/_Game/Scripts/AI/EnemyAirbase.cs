using UnityEngine;

namespace AirfixDogfighter.AI
{
    /// <summary>
    /// Düşman hava üssü pisti: kalkış/iniş için tek kullanımlık pist kilidi ve pist geometrisi.
    /// Kök transform pist başı (eşik) ortasındadır, ileri (+Z) kalkış yönüdür; Y = asfalt üst yüzeyi.
    /// EnemyFighterAI (_airbase atanmışsa) park yerinden pist başına taksi yapar, kilidi alınca hızlanarak kalkar,
    /// devriye sırasında belirli aralıklarla yaklaşma → teker koyup kalkma (touch-and-go) yapar. Kilit, ardışık
    /// kalkışlar arasında _spacing kadar bekletir (sırayla kalkış). Allocation yok.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyAirbase : MonoBehaviour
    {
        [Tooltip("Asfalt pist uzunluğu (birim).")]
        [SerializeField] private float _runwayLength = 20f;
        [Tooltip("Ardışık kalkış / inişler arasındaki en kısa süre (sn).")]
        [SerializeField] private float _spacing = 4f;
        [Tooltip("Yaklaşma noktasının pist başından geriye uzaklığı (birim).")]
        [SerializeField] private float _approachDistance = 22f;
        [Tooltip("Yaklaşma noktasının pist yüzeyinden yüksekliği (birim).")]
        [SerializeField] private float _approachHeight = 7f;

        private Object _owner;
        private float _freeAt;

        public float RunwayLength => _runwayLength;
        public Vector3 Threshold => transform.position;
        public Vector3 Direction => transform.forward;
        public float SurfaceY => transform.position.y;
        public Vector3 ApproachPoint => transform.position - transform.forward * _approachDistance + Vector3.up * _approachHeight;

        /// <summary>Pist boşsa ve son kullanımdan bu yana _spacing geçtiyse kilidi verir.</summary>
        public bool TryAcquire(Object user)
        {
            if (_owner == user) return true;
            if (_owner != null || Time.time < _freeAt) return false;
            _owner = user;
            return true;
        }

        public void Release(Object user)
        {
            if (_owner != user) return;
            _owner = null;
            _freeAt = Time.time + _spacing;
        }

        public bool IsOwner(Object user) => _owner == user;

        private void OnDisable()
        {
            _owner = null;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Vector3 a = transform.position, d = transform.forward;
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(a, a + d * _runwayLength);
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(ApproachPoint, a);
            Gizmos.DrawWireSphere(ApproachPoint, 1f);
        }
#endif
    }
}
