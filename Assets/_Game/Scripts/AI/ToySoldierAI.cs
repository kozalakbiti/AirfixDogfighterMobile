using UnityEngine;

namespace AirfixDogfighter.AI
{
    /// <summary>
    /// Plastik oyuncak asker: masa, raf ve balkon kenarlarında mevzilenir; oyuncu menzile girince
    /// gövdesini çevirip tüfekle tek tek ateş eder. Vurulunca arkaya devrilir, sonra yeniden kalkar.
    /// Pivot (kök) figürün tabanında olmalıdır.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ToySoldierAI : EnemyUnitBase
    {
        [Header("Asker")]
        [SerializeField] private Transform _rifleMuzzle;
        [SerializeField] private float _turnRate = 140f;
        [Tooltip("Gövde yönü ile hedef arasındaki yatay açı bunun altındaysa ateş eder.")]
        [SerializeField] private float _aimTolerance = 8f;
        [SerializeField] private float _fireInterval = 2.2f;
        [SerializeField] private float _fireIntervalJitter = 0.6f;
        [Tooltip("Atış başına ek nişan hatası (derece); temel spread'e eklenir.")]
        [SerializeField] private float _aimError = 3.5f;

        [Header("Devrilme")]
        [SerializeField] private float _toppleTime = 0.35f;

        private float _fireTimer;
        private float _toppleProgress;
        private Quaternion _standingRotation;
        private Vector3 _toppleAxis;

        protected override void Awake()
        {
            base.Awake();
            _fireTimer = Random.Range(0f, _fireInterval);
        }

        protected override void TickAlive(float dt)
        {
            if (_fireTimer > 0f) _fireTimer -= dt;

            Vector3 origin = _rifleMuzzle != null ? _rifleMuzzle.position : AimPoint;
            if (!TryGetPlayer(origin, _fireRange, out _, out _)) return;

            Vector3 lead = GetLeadPoint(origin);
            Vector3 flat = lead - CachedTransform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.01f) return;

            Quaternion target = Quaternion.LookRotation(flat.normalized, Vector3.up);
            CachedTransform.rotation = Quaternion.RotateTowards(CachedTransform.rotation, target, _turnRate * dt);

            if (!HasFireSlot() || _fireTimer > 0f) return;
            if (Vector3.Angle(CachedTransform.forward, flat) > _aimTolerance) return;

            _fireTimer = ScaleFireInterval(_fireInterval) + Random.Range(-_fireIntervalJitter, _fireIntervalJitter);
            Fire(origin, ApplyAimError((lead - origin).normalized, _aimError));
        }

        /// <summary>Yönü rastgele en fazla maxAngle derece saptırır (manevra yapan oyuncu kaçabilsin).</summary>
        private static Vector3 ApplyAimError(Vector3 direction, float maxAngle)
        {
            if (maxAngle <= 0f) return direction;

            Vector3 side = Vector3.Cross(direction, Vector3.up);
            if (side.sqrMagnitude < 0.0001f) side = Vector3.right;
            side.Normalize();
            Vector3 up = Vector3.Cross(side, direction);

            Vector2 error = Random.insideUnitCircle * maxAngle;
            return Quaternion.AngleAxis(error.x, up) * Quaternion.AngleAxis(error.y, side) * direction;
        }

        protected override void OnKilled()
        {
            _standingRotation = CachedTransform.rotation;
            _toppleAxis = -CachedTransform.right; // sırt üstü devril
            _toppleProgress = 0f;
        }

        protected override void TickDead(float dt)
        {
            if (_toppleProgress >= 1f) return;

            _toppleProgress = Mathf.Min(1f, _toppleProgress + dt / Mathf.Max(0.01f, _toppleTime));
            float eased = _toppleProgress * _toppleProgress; // hızlanarak düşer
            CachedTransform.rotation = Quaternion.AngleAxis(88f * eased, _toppleAxis) * _standingRotation;
        }

        protected override void OnRespawned()
        {
            _toppleProgress = 0f;
            _fireTimer = _fireInterval;
        }
    }
}
