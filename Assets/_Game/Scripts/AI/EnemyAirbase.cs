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

        [Header("Hangar (Serbest Uçuş filosu)")]
        [Tooltip("Hangar kapısı, pist eşiğine göre yerel konum (pist yan şeridi → kapı → içeri).")]
        [SerializeField] private Vector3 _hangarDoorLocal = new Vector3(-4.5f, 0f, 4f);
        [Tooltip("Hangarın içi (uçak burada gizlenir / buradan çıkar), pist eşiğine göre yerel konum.")]
        [SerializeField] private Vector3 _hangarInsideLocal = new Vector3(-8.1f, 0f, 4f);

        private const int MaxSlots = 8;

        private Object _owner;
        private float _freeAt;
        private float _spacingOverride = -1f;

        // Park yerleri (Serbest Uçuş filosu): çalışma anında kaydedilir, allocation yok
        private readonly Vector3[] _slotPositions = new Vector3[MaxSlots];
        private readonly Quaternion[] _slotRotations = new Quaternion[MaxSlots];
        private readonly Object[] _slotOwners = new Object[MaxSlots];
        private int _slotCount;

        public float RunwayLength => _runwayLength;
        public Vector3 Threshold => transform.position;
        public Vector3 Direction => transform.forward;
        public float SurfaceY => transform.position.y;
        public Vector3 ApproachPoint => transform.position - transform.forward * _approachDistance + Vector3.up * _approachHeight;
        public Vector3 HangarDoor => transform.TransformPoint(_hangarDoorLocal);
        public Vector3 HangarInside => transform.TransformPoint(_hangarInsideLocal);

        /// <summary>Ardışık kalkışlar arası süreyi geçici olarak değiştirir (aranma: daha sık kalkış). &lt; 0 = Inspector değeri.</summary>
        public void SetSpacingOverride(float seconds)
        {
            _spacingOverride = seconds;
        }

        // ---------------------------------------------------------------- Park yerleri

        /// <summary>Park yeri kaydeder (sahibi verilirse dolu başlar). Dizin döner; kapasite doluysa -1.</summary>
        public int RegisterSlot(Vector3 position, Quaternion rotation, Object owner)
        {
            if (_slotCount >= MaxSlots) return -1;
            _slotPositions[_slotCount] = position;
            _slotRotations[_slotCount] = rotation;
            _slotOwners[_slotCount] = owner;
            return _slotCount++;
        }

        /// <summary>Boş park yeri varsa ayırır.</summary>
        public bool TryClaimSlot(Object user, out int index)
        {
            for (int i = 0; i < _slotCount; i++)
            {
                if (_slotOwners[i] == user || _slotOwners[i] == null)
                {
                    _slotOwners[i] = user;
                    index = i;
                    return true;
                }
            }
            index = -1;
            return false;
        }

        public void ReleaseSlot(int index, Object user)
        {
            if (index >= 0 && index < _slotCount && _slotOwners[index] == user) _slotOwners[index] = null;
        }

        public void GetSlot(int index, out Vector3 position, out Quaternion rotation)
        {
            position = _slotPositions[index];
            rotation = _slotRotations[index];
        }

        /// <summary>Pist ekseni üzerinde, verilen noktanın dik izdüşümü (taksi: önce eksene, sonra eksen boyunca).</summary>
        public Vector3 ProjectOnAxis(Vector3 point)
        {
            Vector3 a = transform.position;
            Vector3 d = transform.forward;
            float along = Mathf.Clamp(Vector3.Dot(point - a, d), 0f, _runwayLength);
            return a + d * along;
        }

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
            _freeAt = Time.time + (_spacingOverride >= 0f ? _spacingOverride : _spacing);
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
