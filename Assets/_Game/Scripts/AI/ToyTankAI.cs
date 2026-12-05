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
        [Tooltip("Doluysa rastgele nokta yerine bu sabit rotada (WaypointRoute) ileri-geri devriye gezer.")]
        [SerializeField] private WaypointRoute _route;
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

        [Header("Ek taretler (savaş gemisi: arka taret)")]
        [Tooltip("Ana taret gibi oyuncuya döner; dinlenme yönü kendi başlangıç dönüşüdür (ör. kıça bakan arka taret). " +
                 "Ana taret ateş ettiğinde nişanı tutuyorsa o da ateş eder.")]
        [SerializeField] private Transform[] _extraTurrets;
        [SerializeField] private Transform[] _extraBarrels;
        [SerializeField] private Transform[] _extraMuzzles;

        [Header("Seri atış (uçaksavar / gemi)")]
        [Tooltip("Nişan tutunca art arda atılan mermi sayısı (1 = tek atış, tank).")]
        [SerializeField] private int _burstCount = 1;
        [SerializeField] private float _burstInterval = 0.12f;

        [Header("Yüzme (küvetteki savaş gemisi)")]
        [Tooltip("> 0: su üstünde yukarı-aşağı salınım ve hafif yalpa (birim).")]
        [SerializeField] private float _bobAmplitude;
        [SerializeField] private float _bobSpeed = 1.6f;

        [Header("Ölüm")]
        [SerializeField] private float _turretLaunchSpeed = 10f;
        [SerializeField] private float _deathAnimTime = 1.6f;
        [Tooltip("Gemi: ölünce suya batar (enkaz aşağı iner).")]
        [SerializeField] private float _sinkSpeed;

        private Vector3 _waypoint;
        private int _routeIndex;
        private int _routeDirection = 1;
        private bool _routeBlocked;
        private float _baseY;
        private float _bobPhase;
        private int _shotsInBurst;
        private float _turretYaw;
        private float _barrelPitch;
        private float _fireTimer;
        private bool _moving;

        // Engel sondası: tank ölçeğinden (BoxCollider × scale) hesaplanır.
        private float _probeHeight = 1.2f;
        private float _probeForward = 4.6f;

        private Vector3 _turretLocalPosition;
        private Quaternion _turretLocalRotation;
        private int _extraCount;
        private Quaternion[] _extraTurretRest;
        private Quaternion[] _extraBarrelRest;
        private float[] _extraYaw;
        private float[] _extraPitch;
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

            // Ek taretler: diziler bir kez (Awake) ayrılır; Update'te allocation yok
            _extraCount = _extraTurrets != null && _extraBarrels != null ? Mathf.Min(_extraTurrets.Length, _extraBarrels.Length) : 0;
            _extraTurretRest = new Quaternion[_extraCount];
            _extraBarrelRest = new Quaternion[_extraCount];
            _extraYaw = new float[_extraCount];
            _extraPitch = new float[_extraCount];
            for (int i = 0; i < _extraCount; i++)
            {
                _extraTurretRest[i] = _extraTurrets[i] != null ? _extraTurrets[i].localRotation : Quaternion.identity;
                _extraBarrelRest[i] = _extraBarrels[i] != null ? _extraBarrels[i].localRotation : Quaternion.identity;
            }

            if (_patrolCenter == Vector3.zero) _patrolCenter = CachedTransform.position;
            _baseY = CachedTransform.position.y;
            if (_route != null) _routeIndex = _route.Nearest(CachedTransform.position);
            _bobPhase = Random.value * 6.28f;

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
            if (_moveSpeed > 0f) Drive(dt);   // uçaksavar kulesi: sabit
            if (_bobAmplitude > 0f) Bob(dt);
            AimAndFire(dt);
        }

        /// <summary>Gemi: su yüzeyinde salınım + hafif yalpa (yaw korunur).</summary>
        private void Bob(float dt)
        {
            _bobPhase += _bobSpeed * dt;
            if (_bobPhase > 1000f) _bobPhase -= 1000f;
            Vector3 position = CachedTransform.position;
            position.y = _baseY + Mathf.Sin(_bobPhase) * _bobAmplitude;
            float yaw = CachedTransform.eulerAngles.y;
            Quaternion rotation = Quaternion.Euler(Mathf.Sin(_bobPhase * 0.7f) * 2f, yaw, Mathf.Sin(_bobPhase * 0.9f + 1f) * 3f);
            CachedTransform.SetPositionAndRotation(position, rotation);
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

            if (blocked && _route != null)
            {
                // Sabit rotada önü kapalıysa (başka birim / engel) bir kez geri dönüp rotanın öbür ucuna yönel
                if (!_routeBlocked)
                {
                    _routeDirection = -_routeDirection;
                    PickWaypoint();
                }
            }
            else if (blocked)
            {
                PickWaypoint();
            }
            _routeBlocked = blocked;

            Quaternion targetRotation = Quaternion.LookRotation(toWaypoint.normalized, Vector3.up);
            Quaternion current = Quaternion.Euler(0f, CachedTransform.eulerAngles.y, 0f);   // gemi yalpası yön hesabını bozmasın
            Quaternion rotation = Quaternion.RotateTowards(current, targetRotation, _hullTurnRate * dt);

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
            Vector3 lead = hasTarget ? GetLeadPoint(_barrel.position) : Vector3.zero;
            if (_extraCount > 0) AimExtras(dt, hasTarget, lead);

            if (hasTarget)
            {
                // Hedef yönünü gövde uzayına çevir → taret yaw; taret uzayına çevir → namlu pitch.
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

            if (!hasTarget) return;
            // Menzildeyken her kare: atış sırası alınır / yenilenir; sıra başkasındaysa taret izler ama ateş etmez
            if (!HasFireSlot() || _fireTimer > 0f) return;

            bool aimed = Mathf.Abs(Mathf.DeltaAngle(_turretYaw, targetYaw)) < _aimTolerance &&
                         Mathf.Abs(_barrelPitch - targetPitch) < _aimTolerance;
            if (!aimed) return;

            // Seri: _burstCount mermi _burstInterval arayla, ardından _fireInterval bekleme
            _shotsInBurst++;
            if (_shotsInBurst >= Mathf.Max(1, _burstCount))
            {
                _shotsInBurst = 0;
                _fireTimer = ScaleFireInterval(_fireInterval);
            }
            else
            {
                _fireTimer = _burstInterval;
            }
            Transform muzzle = _muzzle != null ? _muzzle : _barrel;
            Fire(muzzle.position, ApplyAimError(muzzle.forward, _aimError));
            if (_extraCount > 0) FireExtras(lead);
        }

        /// <summary>Ek taretler: her biri kendi dinlenme yönüne göre yaw / pitch hesaplar (kıça bakan taret de oyuncuya döner).</summary>
        private void AimExtras(float dt, bool hasTarget, Vector3 lead)
        {
            for (int i = 0; i < _extraCount; i++)
            {
                Transform turret = _extraTurrets[i];
                Transform barrel = _extraBarrels[i];
                if (turret == null || barrel == null) continue;

                float yaw = 0f, pitch = 0f;
                if (hasTarget)
                {
                    Quaternion frame = (turret.parent != null ? turret.parent.rotation : Quaternion.identity) * _extraTurretRest[i];
                    Vector3 local = Quaternion.Inverse(frame) * (lead - turret.position);
                    yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                    pitch = Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
                }

                _extraYaw[i] = Mathf.MoveTowardsAngle(_extraYaw[i], yaw, _turretTurnRate * dt);
                _extraPitch[i] = Mathf.MoveTowards(_extraPitch[i], Mathf.Clamp(pitch, _minBarrelPitch, _maxBarrelPitch), _barrelTurnRate * dt);
                turret.localRotation = _extraTurretRest[i] * Quaternion.Euler(0f, _extraYaw[i], 0f);
                barrel.localRotation = _extraBarrelRest[i] * Quaternion.Euler(-_extraPitch[i], 0f, 0f);
            }
        }

        /// <summary>Ana taretle birlikte: nişanı tutan ek taretler de birer mermi atar.</summary>
        private void FireExtras(Vector3 lead)
        {
            for (int i = 0; i < _extraCount; i++)
            {
                Transform turret = _extraTurrets[i];
                Transform barrel = _extraBarrels[i];
                if (turret == null || barrel == null) continue;
                Transform muzzle = _extraMuzzles != null && i < _extraMuzzles.Length && _extraMuzzles[i] != null ? _extraMuzzles[i] : barrel;
                Vector3 toLead = lead - muzzle.position;
                if (toLead.sqrMagnitude < 0.0001f || Vector3.Angle(muzzle.forward, toLead) > _aimTolerance * 1.5f) continue;
                Fire(muzzle.position, ApplyAimError(muzzle.forward, _aimError));
            }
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
            if (_route != null && _route.Count > 0)
            {
                _routeIndex = _route.Next(_routeIndex, ref _routeDirection);
                Vector3 point = _route.GetPoint(_routeIndex);
                _waypoint = new Vector3(point.x, CachedTransform.position.y, point.z);
                return;
            }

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
            if (_sinkSpeed > 0f) CachedTransform.position += Vector3.down * (_sinkSpeed * dt);   // gemi batar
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
            _shotsInBurst = 0;
            _deathTimer = 0f;

            if (_turret != null)
            {
                _turret.localPosition = _turretLocalPosition;
                _turret.localRotation = _turretLocalRotation;
            }
            if (_barrel != null) _barrel.localRotation = Quaternion.identity;
            if (_route != null)
            {
                _routeIndex = _route.Nearest(CachedTransform.position);
                _routeDirection = 1;
            }
            for (int i = 0; i < _extraCount; i++)
            {
                _extraYaw[i] = 0f;
                _extraPitch[i] = 0f;
                if (_extraTurrets[i] != null) _extraTurrets[i].localRotation = _extraTurretRest[i];
                if (_extraBarrels[i] != null) _extraBarrels[i].localRotation = _extraBarrelRest[i];
            }

            PickWaypoint();
        }
    }
}
