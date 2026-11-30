using UnityEngine;

namespace AirfixDogfighter.AI
{
    /// <summary>
    /// Oyuncak tank: zemin/halı üzerinde devriye gezer, oyuncu menzile girince taretini ve namlusunu çevirip
    /// izli mermi ateşler. Vurulunca patlar, taret havaya fırlar; yeniden doğar.
    /// Hareket yatay düzlemdedir (Y sabit); kinematik Rigidbody ile transform üzerinden sürülür.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ToyTankAI : EnemyUnitBase
    {
        [Header("Parçalar")]
        [SerializeField] private Transform _turret;
        [SerializeField] private Transform _barrel;
        [SerializeField] private Transform _muzzle;

        [Header("Devriye")]
        [SerializeField] private float _moveSpeed = 5f;
        [SerializeField] private float _hullTurnRate = 55f;
        [Tooltip("Devriye alanı merkezi (Y yok sayılır; tank kendi yüksekliğinde kalır).")]
        [SerializeField] private Vector3 _patrolCenter;
        [Tooltip("Devriye alanı yarı boyutları (X, Z).")]
        [SerializeField] private Vector2 _patrolExtents = new Vector2(15f, 15f);
        [SerializeField] private float _waypointReachDistance = 2.5f;
        [SerializeField] private float _obstacleCheckDistance = 4f;
        [SerializeField] private LayerMask _obstacleMask = ~0;

        [Header("Taret")]
        [SerializeField] private float _turretTurnRate = 90f;
        [SerializeField] private float _barrelTurnRate = 60f;
        [SerializeField] private float _minBarrelPitch = -5f;
        [SerializeField] private float _maxBarrelPitch = 75f;
        [SerializeField] private float _aimTolerance = 4f;
        [SerializeField] private float _fireInterval = 1.4f;
        [Tooltip("Atış başına ek nişan hatası (derece); temel spread'e eklenir.")]
        [SerializeField] private float _aimError = 2.5f;

        [Header("Ölüm")]
        [SerializeField] private float _turretLaunchSpeed = 10f;
        [SerializeField] private float _deathAnimTime = 1.6f;

        private Vector3 _waypoint;
        private float _turretYaw;
        private float _barrelPitch;
        private float _fireTimer;
        private bool _moving;

        // Engel sondası: tank ölçeğinden (BoxCollider × scale) hesaplanır.
        private float _probeHeight = 1.2f;
        private float _probeForward = 4.6f;

        private Vector3 _turretLocalPosition;
        private Quaternion _turretLocalRotation;
        private Vector3 _turretVelocity;
        private Vector3 _turretSpinAxis;
        private float _deathTimer;

        public override Vector3 Velocity => IsAlive && _moving ? CachedTransform.forward * _moveSpeed : Vector3.zero;

        protected override void Awake()
        {
            base.Awake();

            if (_turret != null)
            {
                _turretLocalPosition = _turret.localPosition;
                _turretLocalRotation = _turret.localRotation;
            }

            if (_patrolCenter == Vector3.zero) _patrolCenter = CachedTransform.position;

            // Ölçeklenmiş tankta (ör. 0.5) sonda gövdenin hemen önünden, gövde yüksekliğinin ortasından başlasın.
            var box = GetComponent<BoxCollider>();
            if (box != null)
            {
                Vector3 scale = CachedTransform.lossyScale;
                _probeHeight = box.center.y * scale.y;
                _probeForward = (box.center.z + box.size.z * 0.5f) * scale.z + 0.1f;
            }

            PickWaypoint();
        }

        // ---------------------------------------------------------------- Canlı

        protected override void TickAlive(float dt)
        {
            Drive(dt);
            AimAndFire(dt);
        }

        private void Drive(float dt)
        {
            Vector3 position = CachedTransform.position;
            Vector3 toWaypoint = _waypoint - position;
            toWaypoint.y = 0f;

            if (toWaypoint.sqrMagnitude < _waypointReachDistance * _waypointReachDistance)
            {
                PickWaypoint();
                return;
            }

            // Önü kapalıysa yerinde dönüp yeni rota seç.
            Vector3 forward = CachedTransform.forward;
            bool blocked = Physics.Raycast(position + Vector3.up * _probeHeight + forward * _probeForward, forward, out RaycastHit hit,
                _obstacleCheckDistance, _obstacleMask, QueryTriggerInteraction.Ignore) && !IsPlayer(hit.collider);

            if (blocked) PickWaypoint();

            Quaternion targetRotation = Quaternion.LookRotation(toWaypoint.normalized, Vector3.up);
            Quaternion rotation = Quaternion.RotateTowards(CachedTransform.rotation, targetRotation, _hullTurnRate * dt);

            // Hedefe dönük değilken yerinde dön (paletli tank gibi).
            float facing = Vector3.Angle(rotation * Vector3.forward, toWaypoint);
            _moving = !blocked && facing < 35f;
            if (_moving) position += rotation * Vector3.forward * (_moveSpeed * dt);

            CachedTransform.SetPositionAndRotation(position, rotation);
        }

        private void AimAndFire(float dt)
        {
            if (_turret == null || _barrel == null) return;
            if (_fireTimer > 0f) _fireTimer -= dt;

            float targetYaw = 0f;
            float targetPitch = 0f;
            bool hasTarget = TryGetPlayer(_barrel.position, _fireRange, out _, out _);

            if (hasTarget)
            {
                // Hedef yönünü gövde uzayına çevir → taret yaw; taret uzayına çevir → namlu pitch.
                Vector3 lead = GetLeadPoint(_barrel.position);
                Vector3 localToHull = CachedTransform.InverseTransformDirection(lead - _turret.position);
                targetYaw = Mathf.Atan2(localToHull.x, localToHull.z) * Mathf.Rad2Deg;

                float horizontal = new Vector2(localToHull.x, localToHull.z).magnitude;
                targetPitch = Mathf.Atan2(localToHull.y, horizontal) * Mathf.Rad2Deg;
            }

            float clampedPitch = Mathf.Clamp(targetPitch, _minBarrelPitch, _maxBarrelPitch);
            _turretYaw = Mathf.MoveTowardsAngle(_turretYaw, targetYaw, _turretTurnRate * dt);
            _barrelPitch = Mathf.MoveTowards(_barrelPitch, clampedPitch, _barrelTurnRate * dt);

            _turret.localRotation = _turretLocalRotation * Quaternion.Euler(0f, _turretYaw, 0f);
            _barrel.localRotation = Quaternion.Euler(-_barrelPitch, 0f, 0f);

            if (!hasTarget || _fireTimer > 0f) return;

            bool aimed = Mathf.Abs(Mathf.DeltaAngle(_turretYaw, targetYaw)) < _aimTolerance &&
                         Mathf.Abs(_barrelPitch - targetPitch) < _aimTolerance;
            if (!aimed) return;

            _fireTimer = _fireInterval;
            Transform muzzle = _muzzle != null ? _muzzle : _barrel;
            Fire(muzzle.position, ApplyAimError(muzzle.forward, _aimError));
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

        private void PickWaypoint()
        {
            _waypoint = new Vector3(
                _patrolCenter.x + Random.Range(-_patrolExtents.x, _patrolExtents.x),
                CachedTransform.position.y,
                _patrolCenter.z + Random.Range(-_patrolExtents.y, _patrolExtents.y));
        }

        private bool IsPlayer(Collider collider)
        {
            return PlayerBody != null && collider.attachedRigidbody == PlayerBody;
        }

        // ---------------------------------------------------------------- Ölüm

        protected override void OnKilled()
        {
            _moving = false;
            _deathTimer = _deathAnimTime;
            _turretVelocity = Vector3.up * _turretLaunchSpeed + Random.insideUnitSphere * 4f;
            _turretSpinAxis = Random.onUnitSphere;
        }

        protected override void TickDead(float dt)
        {
            if (_deathTimer <= 0f) return;

            _deathTimer -= dt;
            if (_turret != null)
            {
                _turretVelocity += Physics.gravity * dt;
                _turret.position += _turretVelocity * dt;
                _turret.Rotate(_turretSpinAxis, 540f * dt, Space.World);
            }

            if (_deathTimer <= 0f)
            {
                // Enkaz kaybolur; yeniden doğana kadar görünmez.
                SetRenderersVisible(false);
            }
        }

        protected override void OnRespawned()
        {
            _turretYaw = 0f;
            _barrelPitch = 0f;
            _fireTimer = 0f;
            _deathTimer = 0f;

            if (_turret != null)
            {
                _turret.localPosition = _turretLocalPosition;
                _turret.localRotation = _turretLocalRotation;
            }
            if (_barrel != null) _barrel.localRotation = Quaternion.identity;

            PickWaypoint();
        }
    }
}
