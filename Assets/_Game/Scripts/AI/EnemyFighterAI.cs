using System;
using System.Collections.Generic;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Random = UnityEngine.Random;

namespace AirfixDogfighter.AI
{
    /// <summary>Skor ve düşürülen uçak sayacı (hedef balon/kule = 50, düşman uçağı = killScore).</summary>
    public static class DogfightScore
    {
        public const int TargetScore = 50;

        public static int Score { get; private set; }
        public static int Kills { get; private set; }
        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Score = 0;
            Kills = 0;
            Changed = null;
            DestructibleTarget.AnyDestroyed -= OnTargetDestroyed;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Hook()
        {
            DestructibleTarget.AnyDestroyed -= OnTargetDestroyed;
            DestructibleTarget.AnyDestroyed += OnTargetDestroyed;
        }

        private static void OnTargetDestroyed(DestructibleTarget target)
        {
            AddScore(TargetScore);
        }

        public static void AddScore(int points)
        {
            Score += points;
            Changed?.Invoke();
        }

        public static void AddKill(int points)
        {
            Kills++;
            AddScore(points);
        }
    }

    /// <summary>
    /// Düşman maket uçağı: devriye → oyuncuyu görünce it dalaşı (öngörülü takip), SphereCast ile engelden kaçınma,
    /// nişan tutunca kısa seri atış. Vurulunca duman çıkarır, canı bitince patlayıp düşer ve yeniden doğar.
    /// Ayrıca ilk kayıtlı düşman, ekran dışı düşman oklarını ve skor sayacını içeren hafif bir HUD katmanını yönetir.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class EnemyFighterAI : MonoBehaviour, ITargetable
    {
        // Parked … Climbout: yalnızca hava üssüne bağlı uçaklar (_airbase) — park, taksi, kalkış koşusu, yaklaşma/iniş, tırmanış
        // TaxiIn / Hangar: yalnızca Serbest Uçuş filosu (JoinFleet) — inişten sonra park yerine / hangara taksi, hangarda gizli bekleme
        private enum State { Patrol, Attack, Falling, Dead, Parked, Taxi, TakeoffRoll, Approach, Landing, Climbout, TaxiIn, Hangar }

        private const int MaxTaxiPoints = 3;

        private const int RaycastBufferSize = 8;

        [Header("Hedef")]
        [Tooltip("Boşsa sahnedeki AircraftController bulunur.")]
        [SerializeField] private AircraftController _player;

        [Header("Uçuş")]
        // Oyuncu seyir hızıyla aynı oranda düşürüldü (×0.66): devriye ≈ 38 km/h, saldırı ≈ 57 km/h (oyuncu 52, turbo 90).
        [SerializeField] private float _patrolSpeed = 10.5f;
        [SerializeField] private float _attackSpeed = 16f;
        [SerializeField] private float _acceleration = 8f;
        [Tooltip("Takip dönüş hızı (°/sn). 85 → 65: arkada sürekli kilitli kalmaz, oyuncu manevrayla kurtulup karşı saldırı yapabilir.")]
        [SerializeField] private float _turnRate = 65f;

        [Header("Mesafe & Kopma Manevrası")]
        [Tooltip("Oyuncuya bundan fazla yaklaşmaz (m). Kapanma hızına göre biraz daha erken kopar.")]
        [SerializeField] private float _minEngageDistance = 15f;
        [Tooltip("Kapanma hızı (m/s) başına kopma mesafesine eklenen pay (sn): kafa kafaya gelişte erken kırar.")]
        [SerializeField] private float _closingLookAhead = 0.4f;
        [Tooltip("Kopma manevrasının en kısa süresi (sn).")]
        [SerializeField] private float _breakOffTime = 1.6f;
        [Tooltip("Kopmadan sonra oyuncu bu mesafeden uzaklaşınca (ya da süre ×2 dolunca) yeniden açı alıp saldırır.")]
        [SerializeField] private float _reengageDistance = 30f;
        [Tooltip("Kopma sırasındaki keskin dönüş çarpanı.")]
        [SerializeField] private float _breakOffTurnMultiplier = 1.7f;
        [Tooltip("Kopmanın yana değil yukarı tırmanış olma olasılığı.")]
        [SerializeField, Range(0f, 1f)] private float _breakOffClimbChance = 0.35f;
        [SerializeField] private float _maxBankAngle = 60f;
        [SerializeField] private float _bankResponse = 4f;
        [SerializeField, Range(10f, 80f)] private float _maxClimbAngle = 40f;

        [Header("Devriye Alanı")]
        [SerializeField] private Vector3 _patrolCenter = new Vector3(0f, 28f, 0f);
        [SerializeField] private Vector3 _patrolExtents = new Vector3(62f, 22f, 62f);
        [SerializeField] private float _waypointReachDistance = 10f;
        [SerializeField] private float _waypointTimeout = 12f;

        [Header("Hava Üssü (kalkış / iniş)")]
        [Tooltip("Doluysa uçak havada doğmaz: park yerinden pist başına taksi yapar, sırayla hızlanarak kalkar ve belirli aralıklarla " +
                 "piste yaklaşıp teker koyup kalkar (touch-and-go). Yeniden doğuş da park yerindedir.")]
        [SerializeField] private EnemyAirbase _airbase;
        [Tooltip("Doluysa devriye rastgele noktalar yerine bu rotayı (sırayla) izler.")]
        [SerializeField] private WaypointRoute _patrolRoute;
        [Tooltip("Devriyede geçen bu süreden sonra piste yaklaşma / touch-and-go yapar (sn).")]
        [SerializeField] private float _circuitInterval = 40f;
        [SerializeField] private float _taxiSpeed = 3f;
        [Tooltip("Pist uzunluğunun bu oranından sonra (ve hız yeterliyse) burun kalkar.")]
        [SerializeField, Range(0.2f, 1f)] private float _rotateFraction = 0.55f;
        [SerializeField] private float _climbOutAngle = 14f;
        [Tooltip("Kalkıştan sonra pist yüzeyinin bu kadar üstüne çıkınca devriyeye geçer.")]
        [SerializeField] private float _climbOutHeight = 7f;
        [Tooltip("Teker koyduktan sonra pistte yuvarlanma süresi (sn), ardından yeniden kalkar.")]
        [SerializeField] private float _touchRollTime = 1.2f;

        [Header("Algılama")]
        [SerializeField] private float _detectRange = 70f;
        [SerializeField] private float _loseRange = 100f;

        [Header("Engelden Kaçınma")]
        [Tooltip("İleriye bakış süresi (sn); mesafe = hız × süre.")]
        [SerializeField] private float _avoidLookAhead = 1.4f;
        [SerializeField] private float _avoidRadius = 1.6f;
        [SerializeField] private float _avoidTurnMultiplier = 1.8f;
        [SerializeField] private LayerMask _obstacleMask = ~0;
        [Tooltip("Duvar koruması: gövde yarıçapı (m). Kinematik uçak bu küreyle her adımda süpürülür, duvarın içine asla girmez.")]
        [SerializeField] private float _bodyRadius = 1.3f;
        [Tooltip("Duvara bu mesafeden fazla yaklaşmaz (m).")]
        [SerializeField] private float _wallSkin = 0.4f;
        [Tooltip("Duvara değince yapılan kaçış manevrasının süresi (sn).")]
        [SerializeField] private float _wallEscapeTime = 1.1f;
        [Tooltip("Kaçış manevrasında dönüş hızı çarpanı.")]
        [SerializeField] private float _wallEscapeTurnMultiplier = 2.6f;

        [Header("Makineli Tüfek")]
        [SerializeField] private Transform[] _muzzles;
        [SerializeField] private float _fireRange = 55f;
        [SerializeField] private float _fireAngle = 7f;
        [SerializeField] private float _fireRate = 4f;
        [SerializeField] private float _burstTime = 0.8f;
        [SerializeField] private float _burstPause = 1.8f;
        [SerializeField] private float _bulletSpeed = 120f;
        [SerializeField] private float _bulletDamage = 2f;
        [SerializeField] private float _bulletLifetime = 0.9f;
        [Tooltip("Mermi başına rastgele sapma (derece).")]
        [SerializeField] private float _spreadAngle = 2.5f;
        [Tooltip("Her seri için ortak nişan hatası (derece): manevra yapan oyuncu seriden kaçabilir.")]
        [SerializeField] private float _aimInaccuracy = 3f;
        [SerializeField] private int _bulletPoolSize = 24;
        [Tooltip("Açıkken her atışta tüm namlular birlikte ateşler (Boss: çift makineli tüfek); kapalıyken sırayla.")]
        [SerializeField] private bool _salvoFire;
        [SerializeField] private float _tracerLength = 1.8f;
        [SerializeField] private float _tracerWidth = 0.1f;
        [SerializeField] private Material _tracerMaterial;

        [Header("Can & Yeniden Doğma")]
        [SerializeField] private float _maxHealth = 60f;
        [SerializeField] private float _respawnDelay = 10f;
        [SerializeField] private int _killScore = 200;
        [SerializeField] private float _fallGravity = 20f;
        [SerializeField] private float _fallSpin = 300f;

        [Header("Görsel")]
        [SerializeField] private Transform _propeller;
        [SerializeField] private float _propellerRpm = 2400f;
        [SerializeField] private Material _smokeMaterial;
        [Tooltip("Can bu oranın altına düşünce duman başlar.")]
        [SerializeField, Range(0f, 1f)] private float _smokeThreshold = 0.7f;
        [SerializeField] private Color _debrisColor = new Color(0.12f, 0.12f, 0.12f);
        [SerializeField] private Color _hitFlashColor = Color.white;

        private struct Bullet
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Life;
            public Transform Visual;
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly RaycastHit[] RaycastHits = new RaycastHit[RaycastBufferSize];

        private Rigidbody _rb;
        private Transform _transform;
        private Rigidbody _playerRb;
        private Transform _playerTransform;
        private Renderer[] _renderers;
        private Collider[] _colliders;
        private MaterialPropertyBlock _flashBlock;
        private Transform _bulletRoot;
        private Bullet[] _bullets;
        private int _activeBullets;
        private ParticleSystem _smoke;

        private State _state = State.Patrol;
        private Vector3 _spawnPosition;
        private Quaternion _spawnRotation;
        private Vector3 _forward;
        private float _speed;
        private float _bank;
        private Vector3 _waypoint;
        private float _waypointTimer;
        private Vector3 _fallVelocity;
        private float _fallTimer;
        private bool _breakingOff;
        private float _breakOffTimer;
        private Vector3 _breakOffDir;
        private float _playerDistance = float.MaxValue;
        private float _escapeTimer;
        private Vector3 _escapeDir;

        // Hava üssü
        private float _groundOffset;     // pivot ile tekerlek arası (park konumundan)
        private float _circuitTimer;
        private float _phaseTimer;
        private bool _touched;
        private Vector3 _approachStage;
        private int _routeIndex = -1;
        private int _routeDirection = 1;

        // Serbest Uçuş filosu (WantedSystem): yerde emir bekler, aranma seviyesinde kalkıp avlar, arama bitince iner
        private bool _fleetMode;
        private bool _launchOrdered;
        private bool _hunting;
        private bool _returning;
        private int _slot = -1;
        private readonly Vector3[] _taxiPath = new Vector3[MaxTaxiPoints];
        private int _taxiCount;
        private int _taxiLeg;
        private bool _crossingFloors;

        private float _health;
        private float _respawnTimer;
        private float _flashTimer;
        private float _fireTimer;
        private float _burstTimer;
        private int _slotId;
        private bool _burstActive;
        private Vector2 _burstAimOffset;
        private int _muzzleIndex;
        private bool _registered;
        private bool _partsVisible = true;
        private float _lastSmokeRate = -1f;

        public bool IsAlive => _state != State.Falling && _state != State.Dead;
        public bool IsAttacking => _state == State.Attack;
        public float Health => _health;
        public Vector3 AimPoint => _transform.position;
        public Vector3 Velocity => IsAlive ? _forward * _speed : Vector3.zero;

        /// <summary>Filo: aranma için kalkış emri almış / avlayan (canlı) uçak.</summary>
        public bool IsHunting => _hunting && IsAlive;
        /// <summary>Filo: havada avlayan uçak (devriye / saldırı evresinde).</summary>
        public bool IsAirborneHunter => _hunting && (_state == State.Patrol || _state == State.Attack);
        /// <summary>Filo: yerde (park yerinde ya da hangarda) emir bekleyen uçak.</summary>
        public bool IsGroundReady => _fleetMode && !_hunting && (_state == State.Parked || _state == State.Hangar);
        public bool IsParked => _state == State.Parked;
        public Vector3 Position => _rb.position;
        public bool HasAirbase => _airbase != null;
        public bool IsFleet => _fleetMode;

        // ---------------------------------------------------------------- Yaşam döngüsü

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _transform = transform;

            _rb.isKinematic = true;
            _rb.useGravity = false;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;

            if (_player == null) _player = FindAnyObjectByType<AircraftController>();
            if (_player != null)
            {
                _playerRb = _player.GetComponent<Rigidbody>();
                _playerTransform = _player.transform;
            }

            _renderers = GetComponentsInChildren<Renderer>(true);
            _colliders = GetComponentsInChildren<Collider>(true);
            _flashBlock = new MaterialPropertyBlock();
            PreventCulling();

            _spawnPosition = _transform.position;
            _spawnRotation = _transform.rotation;
            _forward = _transform.forward;
            _speed = _patrolSpeed;
            _health = _maxHealth;

            EnsureMuzzles();
            if (_tracerMaterial == null) _tracerMaterial = CreateFallbackMaterial("Universal Render Pipeline/Unlit", new Color(1f, 0.3f, 0.2f));
            if (_smokeMaterial == null) _smokeMaterial = CreateFallbackMaterial("Universal Render Pipeline/Particles/Unlit", Color.white);
            BuildBulletPool();
            _smoke = BuildSmoke();

            if (_airbase != null)
            {
                _groundOffset = Mathf.Max(0.2f, _spawnPosition.y - _airbase.SurfaceY);
                EnterParked();
            }
            else
            {
                PickWaypoint();
            }
        }

        /// <summary>
        /// Uçak hiçbir mesafede/açıda kendiliğinden kaybolmasın: varsa LODGroup'lar LOD0'a kilitlenir (son seviyenin culling
        /// eşiği devre dışı) ve Renderer'lar dinamik occlusion culling'den çıkarılır (konak 10× ölçeklendiği için eski
        /// occlusion verisi hareketli uçağı duvar arkasında sanıp gizleyebiliyordu). Yalnızca Awake'te bir kez.
        /// </summary>
        private void PreventCulling()
        {
            LODGroup[] lodGroups = GetComponentsInChildren<LODGroup>(true);
            for (int i = 0; i < lodGroups.Length; i++) lodGroups[i].ForceLOD(0);
            for (int i = 0; i < _renderers.Length; i++) _renderers[i].allowOcclusionWhenDynamic = false;
        }

        private void OnEnable()
        {
            Enemies.Add(this);
            if (IsAlive && _state != State.Hangar) Register();
        }

        private void OnDisable()
        {
            Enemies.Remove(this);
            Unregister();
            if (_airbase != null)
            {
                _airbase.Release(this);
                ReleaseSlot();
            }
        }

        private void OnDestroy()
        {
            if (_bulletRoot != null) Destroy(_bulletRoot.gameObject);
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;

            switch (_state)
            {
                case State.Patrol:
                case State.Attack:
                    UpdateState();
                    if (_state == State.Patrol) TickCircuitTimer(dt);
                    Fly(dt);
                    break;
                case State.Approach:
                    Fly(dt);
                    if ((_approachStage - _rb.position).sqrMagnitude < _waypointReachDistance * _waypointReachDistance) BeginFinal();
                    break;
                case State.Parked:
                case State.Taxi:
                case State.TakeoffRoll:
                case State.Landing:
                case State.Climbout:
                case State.TaxiIn:
                case State.Hangar:
                    TickAirfield(dt);
                    break;
                case State.Falling:
                    Fall(dt);
                    break;
            }
        }

        // ---------------------------------------------------------------- Hava üssü: park, taksi, kalkış, yaklaşma, touch-and-go

        private void EnterParked()
        {
            _state = State.Parked;
            _speed = 0f;
            _bank = 0f;
            _forward = _spawnRotation * Vector3.forward;
            _phaseTimer = Random.Range(0.5f, 2f);   // aynı karede hepsi kilit istemesin
        }

        // ---------------------------------------------------------------- Serbest Uçuş filosu (WantedSystem)

        /// <summary>
        /// Serbest Uçuş filosuna katılır: hava üssüne bağlı değilse (oda uçakları) üsse bağlanır ve hangarda gizli başlar;
        /// üssün kendi uçakları park yerlerini kaydeder. Kalkış yalnızca OrderLaunch ile; devriye kutusu / rota şablondan.
        /// Yalnızca kurulumda bir kez çağrılır.
        /// </summary>
        public void JoinFleet(EnemyAirbase airbase, EnemyFighterAI template)
        {
            if (airbase == null || _fleetMode) return;
            bool native = _airbase == airbase;
            _fleetMode = true;
            _hunting = false;
            _returning = false;
            _launchOrdered = false;

            if (template != null && template != this)
            {
                _patrolRoute = template._patrolRoute;
                _patrolCenter = template._patrolCenter;
                _patrolExtents = template._patrolExtents;
            }
            _routeIndex = -1;

            if (native)
            {
                _slot = airbase.RegisterSlot(_spawnPosition, _spawnRotation, this);
                if (_slot >= 0)
                {
                    if (_state != State.Parked)
                    {
                        _airbase.Release(this);
                        PlaceOnGround(_spawnPosition, _spawnRotation * Vector3.forward);
                    }
                    EnterParked();
                    return;
                }
            }
            else
            {
                _airbase = airbase;
                _groundOffset = ComputeGroundOffset();
            }
            EnterHangar();
        }

        /// <summary>Aranma: yerdeyse sırası gelince kalkar (park yerinden ya da hangardan), havadaysa avlamaya döner.</summary>
        public void OrderLaunch()
        {
            if (!_fleetMode || !IsAlive) return;
            _hunting = true;
            _returning = false;
            switch (_state)
            {
                case State.Parked:
                case State.Hangar:
                case State.TaxiIn:   // park yerine / hangara varınca kalkar
                    _launchOrdered = true;
                    _phaseTimer = Random.Range(0.1f, 0.6f);
                    break;
                case State.Approach:
                    _state = State.Patrol;
                    PickWaypoint();
                    break;
            }
        }

        /// <summary>Arama bitti: havadakiler saldırıyı bırakıp üsse iner, pist başındakiler park yerine / hangara döner.</summary>
        public void Recall()
        {
            if (!_fleetMode) return;
            _hunting = false;
            _launchOrdered = false;
            switch (_state)
            {
                case State.Patrol:
                case State.Attack:
                    _state = State.Patrol;
                    _breakingOff = false;
                    _burstActive = false;
                    _returning = true;
                    _circuitTimer = Random.Range(0.5f, 6f);   // hepsi aynı anda piste yönelmesin
                    PickWaypoint();
                    break;
                case State.Approach:
                case State.Landing:
                case State.TakeoffRoll:
                case State.Climbout:
                    _returning = true;
                    break;
                case State.Taxi:
                    StartTaxiIn(_rb.position);
                    break;
            }
        }

        private float ComputeGroundOffset()
        {
            float bottom = float.MaxValue;
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] is ParticleSystemRenderer || !_renderers[i].enabled) continue;
                bottom = Mathf.Min(bottom, _renderers[i].bounds.min.y);
            }
            return bottom < float.MaxValue ? Mathf.Max(0.2f, _transform.position.y - bottom + 0.02f) : 0.6f;
        }

        private void PlaceOnGround(Vector3 position, Vector3 forward)
        {
            position.y = _airbase.SurfaceY + _groundOffset;
            _forward = Flatten(forward).sqrMagnitude > 0.0001f ? Flatten(forward).normalized : _airbase.Direction;
            Quaternion rotation = Quaternion.LookRotation(_forward, Vector3.up);
            _rb.position = position;
            _rb.rotation = rotation;
            _transform.SetPositionAndRotation(position, rotation);
        }

        /// <summary>Hangarın içinde gizli bekleme: görünmez, vurulamaz, radarda / hedef listesinde yok.</summary>
        private void EnterHangar()
        {
            ReleaseSlot();
            _airbase.Release(this);
            _state = State.Hangar;
            _speed = 0f;
            _bank = 0f;
            _breakingOff = false;
            _burstActive = false;
            _returning = false;
            PlaceOnGround(_airbase.HangarInside, _airbase.HangarDoor - _airbase.HangarInside);
            _smoke.Clear();
            SetPartsVisible(false);
            Unregister();
        }

        private void ReleaseSlot()
        {
            if (_slot < 0 || _airbase == null) return;
            _airbase.ReleaseSlot(_slot, this);
            _slot = -1;
        }

        /// <summary>İnişten sonra (ya da kalkıştan vazgeçince): boş park yeri varsa oraya, yoksa hangara taksi.</summary>
        private void StartTaxiIn(Vector3 position)
        {
            _state = State.TaxiIn;
            _returning = false;
            _taxiLeg = 0;
            if (_airbase.TryClaimSlot(this, out _slot))
            {
                _airbase.GetSlot(_slot, out Vector3 slotPosition, out _);
                _taxiPath[0] = _airbase.ProjectOnAxis(slotPosition);
                _taxiPath[1] = slotPosition;
                _taxiCount = 2;
            }
            else
            {
                Vector3 door = _airbase.HangarDoor;
                _taxiPath[0] = _airbase.ProjectOnAxis(door);
                _taxiPath[1] = door;
                _taxiPath[2] = _airbase.HangarInside;
                _taxiCount = 3;
            }
            if (Vector3.Distance(Flatten(position), Flatten(_taxiPath[0])) < 0.3f) _taxiLeg = 1;
        }

        /// <summary>Taksi yolunu izler (önce o yöne dön, sonra yuvarlan); son noktaya varınca true.</summary>
        private bool TaxiStep(ref Vector3 position, float dt)
        {
            float taxiSpeed = _hunting ? _taxiSpeed * 1.6f : _taxiSpeed;
            while (_taxiLeg < _taxiCount)
            {
                Vector3 to = _taxiPath[_taxiLeg] - position;
                to.y = 0f;
                if (to.sqrMagnitude > 0.09f)
                {
                    Vector3 heading = to.normalized;
                    _forward = Vector3.RotateTowards(Flatten(_forward).normalized, heading, 120f * Mathf.Deg2Rad * dt, 0f);
                    bool facing = Vector3.Angle(_forward, heading) < 25f;
                    _speed = Mathf.MoveTowards(_speed, facing ? taxiSpeed : 0.5f, _acceleration * dt);
                    position += _forward * Mathf.Min(_speed * dt, to.magnitude);
                    return false;
                }
                _taxiLeg++;
            }
            return true;
        }

        private void TickCircuitTimer(float dt)
        {
            if (_airbase == null || _hunting) return;   // avcı uçak tur atmaz
            _circuitTimer -= dt;
            if (_circuitTimer > 0f) return;

            // Yaklaşma: önce pist ekseninin gerisindeki ara noktaya (dönüş payı), oradan son yaklaşmaya
            _state = State.Approach;
            _approachStage = _airbase.ApproachPoint - _airbase.Direction * 8f;
            _escapeTimer = 0f;
        }

        /// <summary>Son yaklaşma: pist kilidi alınırsa süzülüp teker koyar; pist doluysa pas geçer (devriyeye döner, sonra yeniden dener).</summary>
        private void BeginFinal()
        {
            if (_airbase.TryAcquire(this))
            {
                _state = State.Landing;
                _touched = false;
                return;
            }
            _state = State.Patrol;
            _circuitTimer = _returning ? Random.Range(3f, 5f) : 10f;
            PickWaypoint();
        }

        private void TickAirfield(float dt)
        {
            Vector3 position = _rb.position;
            Vector3 runwayDir = _airbase.Direction;
            float groundY = _airbase.SurfaceY + _groundOffset;

            switch (_state)
            {
                case State.Parked:
                    if (_fleetMode && !_launchOrdered) break;   // Serbest Uçuş: aranma emri gelene kadar park halinde
                    _phaseTimer -= dt;
                    if (_phaseTimer <= 0f && _airbase.TryAcquire(this))
                    {
                        _state = State.Taxi;
                        if (_fleetMode)
                        {
                            // Pist eksenine dik çık (komşu park yerlerinin içinden geçmez), oradan doğrudan kalkış koşusu
                            _launchOrdered = false;
                            ReleaseSlot();
                            _taxiPath[0] = _airbase.ProjectOnAxis(position);
                            _taxiCount = 1;
                            _taxiLeg = 0;
                        }
                    }
                    else if (_phaseTimer <= 0f) _phaseTimer = 0.5f;
                    break;

                case State.Hangar:
                    // Gizli: hareket yok. Park yerindekiler gibi 0.5 sn'de bir kilit ister (pisti her karede kapmasın)
                    if (!_launchOrdered) return;
                    _phaseTimer -= dt;
                    if (_phaseTimer > 0f) return;
                    if (!_airbase.TryAcquire(this))
                    {
                        _phaseTimer = 0.5f;
                        return;
                    }
                    // Hangar kapısından çıkıp pist eksenine, oradan doğrudan kalkış koşusu
                    _launchOrdered = false;
                    SetPartsVisible(true);
                    Register();
                    _taxiPath[0] = _airbase.HangarDoor;
                    _taxiPath[1] = _airbase.ProjectOnAxis(_taxiPath[0]);
                    _taxiCount = 2;
                    _taxiLeg = 0;
                    _state = State.Taxi;
                    break;

                case State.TaxiIn:
                {
                    if (_taxiLeg >= 1) _airbase.Release(this);   // pist ekseninden çıktı: pist boş
                    if (!TaxiStep(ref position, dt))
                    {
                        position.y = groundY;
                        break;
                    }
                    _speed = 0f;
                    _airbase.Release(this);
                    if (_slot < 0)
                    {
                        EnterHangar();   // hangara girdi: gizlenir (konumu kendisi yerleştirir)
                        return;
                    }
                    _airbase.GetSlot(_slot, out _, out Quaternion slotRotation);
                    Vector3 slotForward = slotRotation * Vector3.forward;
                    _forward = Vector3.RotateTowards(Flatten(_forward).normalized, slotForward, 120f * Mathf.Deg2Rad * dt, 0f);
                    if (Vector3.Angle(_forward, slotForward) < 1f)
                    {
                        _forward = slotForward;
                        _state = State.Parked;
                        _phaseTimer = Random.Range(0.2f, 0.8f);
                    }
                    position.y = groundY;
                    break;
                }

                case State.Taxi:
                {
                    Vector3 hold = _airbase.Threshold;
                    hold.y = groundY;
                    Vector3 to = hold - position;
                    to.y = 0f;
                    bool rolling = _fleetMode ? !TaxiStep(ref position, dt) : to.sqrMagnitude > 0.09f;
                    if (_fleetMode && !rolling && !_hunting)
                    {
                        // Pist başına varmadan arama bitti: geri dön
                        StartTaxiIn(position);
                    }
                    else if (rolling)
                    {
                        if (!_fleetMode)
                        {
                            // Pist başına yuvarlan (önce o yöne dön, sonra ilerle)
                            Vector3 heading = to.normalized;
                            _forward = Vector3.RotateTowards(Flatten(_forward).normalized, heading, 120f * Mathf.Deg2Rad * dt, 0f);
                            bool facing = Vector3.Angle(_forward, heading) < 25f;
                            _speed = Mathf.MoveTowards(_speed, facing ? _taxiSpeed : 0.5f, _acceleration * dt);
                            position += _forward * Mathf.Min(_speed * dt, to.magnitude);
                        }
                    }
                    else
                    {
                        // Pist başında kalkış yönüne hizalan
                        _speed = 0f;
                        _forward = Vector3.RotateTowards(Flatten(_forward).normalized, runwayDir, 120f * Mathf.Deg2Rad * dt, 0f);
                        if (Vector3.Angle(_forward, runwayDir) < 1f)
                        {
                            _forward = runwayDir;
                            _state = State.TakeoffRoll;
                        }
                    }
                    position.y = groundY;
                    break;
                }

                case State.TakeoffRoll:
                {
                    _forward = runwayDir;
                    _speed = Mathf.MoveTowards(_speed, _patrolSpeed, _acceleration * dt);
                    position += _forward * (_speed * dt);
                    position.y = groundY;
                    float along = Vector3.Dot(position - _airbase.Threshold, runwayDir);
                    if ((along >= _airbase.RunwayLength * _rotateFraction && _speed >= _patrolSpeed * 0.85f) || along >= _airbase.RunwayLength)
                    {
                        StartClimbout();
                    }
                    break;
                }

                case State.Climbout:
                {
                    _speed = Mathf.MoveTowards(_speed, _patrolSpeed, _acceleration * dt);
                    Vector3 climb = Quaternion.AngleAxis(-_climbOutAngle, Vector3.Cross(Vector3.up, runwayDir)) * runwayDir;
                    _forward = Vector3.RotateTowards(_forward, climb, 25f * Mathf.Deg2Rad * dt, 0f);
                    position += _forward * (_speed * dt);
                    if (position.y >= groundY + _climbOutHeight)
                    {
                        _state = State.Patrol;
                        _circuitTimer = _returning ? Random.Range(1f, 3f) : _circuitInterval;   // arama bittiyse hemen iniş turuna
                        PickWaypoint();
                    }
                    break;
                }

                case State.Landing:
                    TickLanding(ref position, runwayDir, groundY, dt);
                    break;
            }

            _bank = Mathf.Lerp(_bank, 0f, 1f - Mathf.Exp(-_bankResponse * dt));
            Quaternion rotation = Quaternion.LookRotation(_forward, Vector3.up) * Quaternion.Euler(0f, 0f, _bank);
            _rb.MoveRotation(rotation);
            _rb.MovePosition(position);
        }

        private void StartClimbout()
        {
            _state = State.Climbout;
            _airbase.Release(this);   // pist boşaldı: sıradaki uçak _spacing sonra kalkabilir
        }

        /// <summary>
        /// Süzülüş: yaklaşma noktasından teker koyma noktasına uzanan doğru üzerinde ileriye bakan hedefi izler (eksene oturur),
        /// yüzeye değince _touchRollTime kadar pistte yuvarlanır, sonra tam güçle yeniden kalkar (touch-and-go).
        /// </summary>
        private void TickLanding(ref Vector3 position, Vector3 runwayDir, float groundY, float dt)
        {
            Vector3 touchdown = _airbase.Threshold + runwayDir * 4f;
            touchdown.y = groundY;

            if (_touched && _fleetMode && _returning)
            {
                // Tam duruşlu iniş (arama bitti): yavaşla, taksi hızına inince park yerine / hangara
                _forward = runwayDir;
                _speed = Mathf.MoveTowards(_speed, 0f, _acceleration * 0.8f * dt);
                position += _forward * (_speed * dt);
                position.y = groundY;
                float rolled = Vector3.Dot(position - _airbase.Threshold, runwayDir);
                if (_speed <= _taxiSpeed || rolled >= _airbase.RunwayLength * 0.85f) StartTaxiIn(position);
                return;
            }

            if (_touched)
            {
                _forward = runwayDir;
                _speed = Mathf.MoveTowards(_speed, _patrolSpeed * 0.7f, _acceleration * dt);
                position += _forward * (_speed * dt);
                position.y = groundY;
                _phaseTimer -= dt;
                float along = Vector3.Dot(position - _airbase.Threshold, runwayDir);
                if (_phaseTimer <= 0f || along >= _airbase.RunwayLength * 0.6f) _state = State.TakeoffRoll;   // gaz ver, yeniden kalk
                return;
            }

            Vector3 start = _airbase.ApproachPoint;
            Vector3 line = touchdown - start;
            float length = line.magnitude;
            float s = Mathf.Clamp01(Vector3.Dot(position - start, line) / (length * length));
            Vector3 aim = s >= 0.999f ? touchdown + runwayDir * 6f : Vector3.Lerp(start, touchdown, Mathf.Min(1f, s + 8f / length));
            Vector3 desired = aim - position;
            if (desired.sqrMagnitude > 0.0001f)
            {
                _forward = Vector3.RotateTowards(_forward, desired.normalized, _turnRate * 1.5f * Mathf.Deg2Rad * dt, 0f);
            }
            _speed = Mathf.MoveTowards(_speed, _patrolSpeed * 0.75f, _acceleration * dt);
            position += _forward * (_speed * dt);

            if (position.y <= groundY + 0.02f || (s >= 0.999f && Vector3.Dot(position - touchdown, runwayDir) >= 0f))
            {
                position.y = groundY;
                _forward = runwayDir;
                _touched = true;
                _phaseTimer = _touchRollTime;
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (_state == State.Falling || _state == State.Dead)
            {
                _respawnTimer -= dt;
                if (_respawnTimer <= 0f)
                {
                    if (_state == State.Falling) Crash(_rb.position);
                    Respawn();
                }
            }

            if (_flashTimer > 0f)
            {
                _flashTimer -= dt;
                if (_flashTimer <= 0f) SetFlash(false);
            }

            if (_propeller != null && _state != State.Dead)
            {
                _propeller.Rotate(Vector3.forward, _propellerRpm * 6f * dt, Space.Self);
            }

            UpdateGun(dt);
            SimulateBullets(dt);
            UpdateSmoke();
        }

        private void LateUpdate()
        {
            // HUD katmanını yalnızca listedeki ilk düşman günceller.
            if (Enemies.Count > 0 && Enemies[0] == this) UpdateHud();
        }

        // ---------------------------------------------------------------- Karar

        private bool PlayerAvailable => _player != null && !_player.IsDestroyed;

        private void UpdateState()
        {
            // Serbest Uçuş: barışta / üsse dönerken yalnızca sakin devriye, takip / saldırı yok
            if (!PlayerAvailable || EnemyRules.Peaceful || _returning || (_fleetMode && !_hunting))
            {
                _state = State.Patrol;
                return;
            }

            float distanceSqr = (_playerTransform.position - _rb.position).sqrMagnitude;
            // Avcı: başka kattaki oyuncuya döşemenin içinden dalmaz, merdiven boşluğundan dolaşır (PickWaypoint)
            bool reachable = !_hunting || EnemyRules.SameFloor(_rb.position, _playerTransform.position);
            if (_state == State.Patrol && reachable && distanceSqr < _detectRange * _detectRange)
            {
                _state = State.Attack;
            }
            else if (_state == State.Attack && (distanceSqr > _loseRange * _loseRange || !reachable))
            {
                _state = State.Patrol;
                _breakingOff = false;
                PickWaypoint();
            }
        }

        /// <summary>Devriye kutusu (WantedSystem: avcıların uçabileceği konak hacmi bunların birleşimidir).</summary>
        public Bounds PatrolBounds => new Bounds(_patrolCenter, _patrolExtents * 2f);

        private Vector3 GetGoal(Vector3 position, float dt)
        {
            if (_state == State.Attack && PlayerAvailable)
            {
                Vector3 toPlayer = _playerTransform.position - position;
                float distance = toPlayer.magnitude;
                _playerDistance = distance;

                if (_breakingOff)
                {
                    _breakOffTimer -= dt;
                    bool done = _breakOffTimer <= 0f && (distance > _reengageDistance || _breakOffTimer <= -_breakOffTime);
                    if (!done) return position + _breakOffDir * 50f;
                    _breakingOff = false;   // yeterince açıldı: yeniden açı alıp saldır
                }

                // Kapanma hızı (pozitif = yaklaşıyor): kafa kafaya gelişte daha erken kır, oyuncuya hiç 15 m'den fazla sokulma
                Vector3 playerVelocity = _playerRb != null ? _playerRb.linearVelocity : Vector3.zero;
                float closing = distance > 0.01f ? Vector3.Dot(_forward * _speed - playerVelocity, toPlayer / distance) : 0f;
                if (distance < _minEngageDistance + Mathf.Max(0f, closing) * _closingLookAhead)
                {
                    StartBreakOff(toPlayer);
                    return position + _breakOffDir * 50f;
                }
                return GetLeadPoint(position);
            }
            _playerDistance = float.MaxValue;
            if (_state == State.Approach) return FloorRoute(position, _approachStage);

            _waypointTimer -= dt;
            if (_waypointTimer <= 0f || (_waypoint - position).sqrMagnitude < _waypointReachDistance * _waypointReachDistance)
            {
                PickWaypoint();
            }
            return FloorRoute(position, _waypoint);
        }

        /// <summary>
        /// Filo uçağı (avlarken / üsse dönerken) hedefle farklı kattaysa döşemenin içinden dalmaz: önce kendi katındaki merdiven
        /// kapısına, kapıya varınca öbür katın kapısına uçar; hedefin katına geçince doğrudan hedefe. Diğer uçaklarda hedef aynen döner.
        /// </summary>
        private Vector3 FloorRoute(Vector3 position, Vector3 goal)
        {
            if (!_fleetMode || EnemyRules.SameFloor(position, goal))
            {
                _crossingFloors = false;
                return goal;
            }

            bool upper = position.y > EnemyRules.FloorSplitY;
            Vector3 ownGate = upper ? EnemyRules.StairGateUpper : EnemyRules.StairGateLower;
            Vector3 otherGate = upper ? EnemyRules.StairGateLower : EnemyRules.StairGateUpper;
            float reach = _waypointReachDistance * 1.2f;
            if (!_crossingFloors && (ownGate - position).sqrMagnitude < reach * reach) _crossingFloors = true;
            return _crossingFloors ? otherGate : ownGate;
        }

        /// <summary>
        /// Kopma (break-off): oyuncunun ters tarafına keskin yan dönüş (hafif tırmanışlı) ya da yukarı tırmanış.
        /// Kuyruğa yapışıp çarpmak yerine açılır; _reengageDistance'tan uzaklaşınca yeniden saldırır.
        /// </summary>
        private void StartBreakOff(Vector3 toPlayer)
        {
            Vector3 flatForward = Flatten(_forward);
            if (flatForward.sqrMagnitude < 0.0001f) flatForward = Vector3.forward;
            flatForward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, flatForward).normalized;
            float side = Vector3.Dot(toPlayer, right) >= 0f ? -1f : 1f;   // oyuncu sağdaysa sola kır

            Vector3 dir = Random.value < _breakOffClimbChance
                ? flatForward * 0.4f + right * (side * 0.4f) + Vector3.up * 0.85f   // tırmanarak kop
                : right * side + Vector3.up * 0.25f + flatForward * 0.15f;           // keskin yan dönüş
            _breakOffDir = dir.normalized;
            _breakOffTimer = _breakOffTime;
            _breakingOff = true;
            _burstActive = false;   // kopma sırasında seri kesilir
        }

        private Vector3 GetLeadPoint(Vector3 from)
        {
            Vector3 playerPosition = _playerTransform.position;
            Vector3 playerVelocity = _playerRb != null ? _playerRb.linearVelocity : Vector3.zero;
            float time = Mathf.Min(1f, Vector3.Distance(from, playerPosition) / Mathf.Max(1f, _bulletSpeed));
            return playerPosition + playerVelocity * time;
        }

        private void PickWaypoint()
        {
            if (_hunting)
            {
                PickHuntWaypoint();
                return;
            }

            if (_patrolRoute != null && _patrolRoute.Count > 0)
            {
                // Sabit devriye rotası: ilk seçimde en yakın noktadan katıl, sonra sırayla
                _routeIndex = _routeIndex < 0 ? _patrolRoute.Nearest(_transform.position) : _patrolRoute.Next(_routeIndex, ref _routeDirection);
                _waypoint = _patrolRoute.GetPoint(_routeIndex);
                _waypointTimer = _waypointTimeout;
                return;
            }

            _waypoint = _patrolCenter + new Vector3(
                Random.Range(-_patrolExtents.x, _patrolExtents.x),
                Random.Range(-_patrolExtents.y, _patrolExtents.y),
                Random.Range(-_patrolExtents.z, _patrolExtents.z));
            _waypointTimer = _waypointTimeout;
        }

        /// <summary>
        /// Avcı arama noktası: oyuncunun son bilinen konumu çevresi (WantedSystem günceller). Hedef başka kattaysa önce kendi
        /// katındaki merdiven kapısına, kapıya varınca öbür katın kapısına uçar (döşemenin içinden dalmaz).
        /// </summary>
        private void PickHuntWaypoint()
        {
            Vector2 jitter = Random.insideUnitCircle * 10f;
            _waypoint = EnemyRules.HuntPoint + new Vector3(jitter.x, Random.Range(3f, 9f), jitter.y);
            _waypointTimer = 4f;   // kat değişimi FloorRoute'ta (merdiven kapıları)
        }

        // ---------------------------------------------------------------- Uçuş

        private void Fly(float dt)
        {
            Vector3 position = _rb.position;

            Vector3 desired = GetGoal(position, dt) - position;
            desired = desired.sqrMagnitude > 0.01f ? desired.normalized : _forward;
            desired = ApplyBounds(position, desired);

            bool avoiding = AvoidObstacles(position, ref desired);
            bool escaping = _escapeTimer > 0f;
            if (escaping)
            {
                // Duvar kaçışı: hedef/takip geçici olarak bırakılır, yüzeyden uzağa keskin dönüş
                _escapeTimer -= dt;
                desired = _escapeDir;
            }
            desired = ClampClimb(desired);

            float turnRate = _turnRate * (escaping ? _wallEscapeTurnMultiplier
                : avoiding ? _avoidTurnMultiplier : (_breakingOff ? _breakOffTurnMultiplier : 1f));
            Vector3 newForward = ClampClimb(Vector3.RotateTowards(_forward, desired, turnRate * Mathf.Deg2Rad * dt, 0f));

            // Yatış: yatay dönüş hızına orantılı (sağa dönüş = sağa yatış = -Z).
            float yawDelta = Vector3.SignedAngle(Flatten(_forward), Flatten(newForward), Vector3.up);
            float targetBank = Mathf.Clamp(-yawDelta / (_turnRate * dt), -1f, 1f) * _maxBankAngle;
            _bank = Mathf.Lerp(_bank, targetBank, 1f - Mathf.Exp(-_bankResponse * dt));
            _forward = newForward;

            float targetSpeed = _state == State.Attack ? _attackSpeed : _patrolSpeed;
            // Arkada yakın takipte oyuncudan biraz yavaş uç: mesafe kendiliğinden açılır, kuyruğa bindirme olmaz
            if (_state == State.Attack && !_breakingOff && PlayerAvailable && _playerDistance < _minEngageDistance * 2f)
            {
                targetSpeed = Mathf.Max(_patrolSpeed * 0.8f, Mathf.Min(targetSpeed, _player.CurrentSpeed * 0.95f));
            }
            _speed = Mathf.MoveTowards(_speed, targetSpeed, _acceleration * dt);

            // Duvar koruması: kinematik gövde fizikten itilmez, bu yüzden adım gövde küresiyle süpürülür; duvara değecekse
            // yüzeyde durur ve kaçış manevrası başlar (içinden geçip oda dışına çıkma / "kaybolma" yok).
            float stepLength = _speed * dt;
            if (TrySweep(position, _forward, stepLength + _wallSkin, out RaycastHit wall, out bool overlapping))
            {
                stepLength = Mathf.Max(0f, wall.distance - _wallSkin);
                StartWallEscape(position, wall.normal);
            }
            else if (overlapping && _escapeTimer <= 0f)
            {
                // Zaten temas halinde (doğma anı / başka gövde): hareketi kesmeden geldiği yöne dön
                StartWallEscape(position, -_forward);
            }

            Quaternion rotation = Quaternion.LookRotation(_forward, Vector3.up) * Quaternion.Euler(0f, 0f, _bank);
            _rb.MoveRotation(rotation);
            _rb.MovePosition(position + _forward * stepLength);
        }

        /// <summary>
        /// Gövde küresini ileri süpürür (allocation yok); kendisi ve oyuncu hariç en yakın engeli döndürür. Başlangıçta zaten
        /// temas eden collider'lar (distance 0, normal tanımsız) engel sayılmaz — yalnızca overlapping bayrağıyla bildirilir,
        /// böylece temastan çıkış hareketi kilitlenmez.
        /// </summary>
        private bool TrySweep(Vector3 origin, Vector3 direction, float distance, out RaycastHit closestHit, out bool overlapping)
        {
            int count = Physics.SphereCastNonAlloc(origin, _bodyRadius, direction, RaycastHits, distance, _obstacleMask, QueryTriggerInteraction.Ignore);
            closestHit = default;
            overlapping = false;
            float closest = float.MaxValue;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = RaycastHits[i];
                Rigidbody body = hit.collider.attachedRigidbody;
                if (body == _rb || (body != null && body == _playerRb)) continue;
                if (hit.distance <= 0f)
                {
                    overlapping = true;
                    continue;
                }
                if (hit.distance < closest)
                {
                    closest = hit.distance;
                    closestHit = hit;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>
        /// Kaçış: burun yüzeyden yansıtılıp normal yönüne (ve biraz yukarı) çevrilir; _wallEscapeTime boyunca takip yerine bu yön
        /// izlenir. Kopma ve seri kesilir.
        /// </summary>
        private void StartWallEscape(Vector3 position, Vector3 normal)
        {
            Vector3 escape = Vector3.Reflect(_forward, normal) + normal * 0.8f + Vector3.up * 0.15f;
            if (Flatten(escape).sqrMagnitude < 0.01f) escape = (_patrolCenter - position) + normal;   // dikey yüzey: oda merkezine
            _escapeDir = ClampClimb(escape.normalized);
            _escapeTimer = _wallEscapeTime;
            _breakingOff = false;
            _burstActive = false;
            if (_state == State.Patrol) PickWaypoint();

            // Aynı adımda yüzeyden belirgin şekilde uzaklaşmaya başla (bir sonraki süpürme yine duvara takılmasın)
            _forward = ClampClimb(Vector3.RotateTowards(_forward, _escapeDir, 35f * Mathf.Deg2Rad, 0f));
        }

        private bool AvoidObstacles(Vector3 position, ref Vector3 desired)
        {
            float lookDistance = Mathf.Max(8f, _speed * _avoidLookAhead);
            if (!Physics.SphereCast(position, _avoidRadius, _forward, out RaycastHit hit, lookDistance, _obstacleMask, QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            Rigidbody hitBody = hit.rigidbody;
            if (hitBody == _rb || (hitBody != null && hitBody == _playerRb)) return false;

            float urgency = 1f - hit.distance / lookDistance;
            Vector3 normal = hit.normal;

            // Yüzey boyunca kay; tam dik çarpışmada oda merkezine, o da olmazsa yukarı yönel.
            Vector3 slide = Vector3.ProjectOnPlane(_forward, normal);
            if (slide.sqrMagnitude < 0.05f) slide = Vector3.ProjectOnPlane(_patrolCenter - position, normal);
            if (slide.sqrMagnitude < 0.05f) slide = Vector3.ProjectOnPlane(Vector3.up, normal);

            Vector3 escape = (slide.normalized + normal * (0.4f + urgency)).normalized;
            desired = Vector3.Slerp(desired, escape, Mathf.Clamp01(0.5f + urgency)).normalized;

            if (_state == State.Patrol && urgency > 0.5f) PickWaypoint();
            return true;
        }

        private Vector3 ApplyBounds(Vector3 position, Vector3 desired)
        {
            // Avcı: tüm konak hacmi (oda kutularının birleşimi); diğerleri kendi devriye kutusu
            Vector3 center = _patrolCenter, extents = _patrolExtents;
            if ((_hunting || _returning) && EnemyRules.HuntBounds.size.sqrMagnitude > 0f)   // dönüşte de alt kattan çıkabilsin
            {
                center = EnemyRules.HuntBounds.center;
                extents = EnemyRules.HuntBounds.extents;
            }

            Vector3 local = position - center;
            bool outside = Mathf.Abs(local.x) > extents.x || Mathf.Abs(local.z) > extents.z;
            if (outside)
            {
                Vector3 toCenter = (center - position).normalized;
                desired = Vector3.Slerp(desired, toCenter, 0.6f).normalized;
            }

            float minY = center.y - extents.y;
            float maxY = center.y + extents.y;
            if (position.y < minY) desired.y = Mathf.Max(desired.y, 0.6f);
            else if (position.y > maxY) desired.y = Mathf.Min(desired.y, -0.6f);

            return desired.normalized;
        }

        private Vector3 ClampClimb(Vector3 direction)
        {
            float maxY = Mathf.Sin(_maxClimbAngle * Mathf.Deg2Rad);
            Vector3 horizontal = Flatten(direction);
            if (horizontal.sqrMagnitude < 0.0001f) horizontal = Flatten(_forward);
            if (horizontal.sqrMagnitude < 0.0001f) horizontal = Vector3.forward;

            float y = Mathf.Clamp(direction.y, -maxY, maxY);
            return horizontal.normalized * Mathf.Sqrt(1f - y * y) + Vector3.up * y;
        }

        private static Vector3 Flatten(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        private void Fall(float dt)
        {
            _fallTimer += dt;
            _fallVelocity += Vector3.down * (_fallGravity * dt);

            Vector3 position = _rb.position;
            Vector3 step = _fallVelocity * dt;
            float distance = step.magnitude;

            if (_fallTimer > 6f || (distance > 0f && TryRaycast(position, step / distance, distance + 0.5f, out RaycastHit hit)))
            {
                Crash(position);
                return;
            }

            _forward = Vector3.RotateTowards(_forward, _fallVelocity.normalized, 1.5f * dt, 0f);
            _bank += _fallSpin * dt;

            Quaternion rotation = Quaternion.LookRotation(_forward, Vector3.up) * Quaternion.Euler(0f, 0f, _bank);
            _rb.MoveRotation(rotation);
            _rb.MovePosition(position + step);
        }

        // ---------------------------------------------------------------- Hasar

        public void TakeDamage(float amount, Vector3 point, Vector3 normal)
        {
            if (!IsAlive || amount <= 0f) return;

            _health -= amount;
            CombatFx.PlaySparks(point, normal, 6);

            // Vurulunca saldırıya geç (oyuncu dışında kimse ateş etmiyor). Pistteki / kalkış-iniş evresindeki uçak evresini bozmaz.
            if (PlayerAvailable && (_state == State.Patrol || _state == State.Attack || _state == State.Approach)) _state = State.Attack;

            if (_health <= 0f)
            {
                StartFalling();
                EnemyRules.ReportPlayerHit(true, true);
                return;
            }

            EnemyRules.ReportPlayerHit(false, true);
            _flashTimer = 0.07f;
            SetFlash(true);
        }

        private void StartFalling()
        {
            _health = 0f;
            _state = State.Falling;
            _fallVelocity = _forward * _speed;
            _fallTimer = 0f;
            _respawnTimer = _respawnDelay;
            _burstActive = false;
            SetFlash(false);
            Unregister();
            if (_airbase != null) _airbase.Release(this);   // pistte vurulursa pist kilitli kalmasın
            if (_fleetMode) ReleaseSlot();                   // park yerinde vurulursa yer boşalır (inen uçak kullanır)

            CombatFx.PlayExplosion(_rb.position, 1.1f, _debrisColor, 10);
            DogfightScore.AddKill(_killScore);
        }

        private void Crash(Vector3 position)
        {
            _state = State.Dead;
            CombatFx.PlayExplosion(position, 1.8f, _debrisColor, 22);
            SetPartsVisible(false);
        }

        private void Respawn()
        {
            _state = State.Patrol;
            _breakingOff = false;
            _escapeTimer = 0f;
            _playerDistance = float.MaxValue;
            _health = _maxHealth;
            _forward = _spawnRotation * Vector3.forward;
            _bank = 0f;
            _speed = _patrolSpeed;

            _rb.position = _spawnPosition;
            _rb.rotation = _spawnRotation;
            _transform.SetPositionAndRotation(_spawnPosition, _spawnRotation);

            _smoke.Clear();
            SetPartsVisible(true);
            Register();
            if (_fleetMode)
            {
                // Serbest Uçuş filosu: hangarda yeniden doğar; aranma sürüyorsa WantedSystem yeniden kaldırır
                _hunting = false;
                _returning = false;
                _launchOrdered = false;
                EnterHangar();
                return;
            }
            if (_airbase != null)
            {
                EnterParked();   // havada değil, park yerinde doğar; sırası gelince yeniden kalkar
                return;
            }
            PickWaypoint();
        }

        private void Register()
        {
            if (_registered) return;
            _registered = true;
            for (int i = 0; i < _colliders.Length; i++) DamageableRegistry.Register(_colliders[i], this);
            TargetRegistry.Register(this);
        }

        private void Unregister()
        {
            if (!_registered) return;
            _registered = false;
            for (int i = 0; i < _colliders.Length; i++) DamageableRegistry.Unregister(_colliders[i]);
            TargetRegistry.Unregister(this);
        }

        private void SetPartsVisible(bool visible)
        {
            if (_partsVisible == visible) return;
            _partsVisible = visible;
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] is ParticleSystemRenderer) continue; // duman kendi kendine söner
                _renderers[i].enabled = visible;
            }
            for (int i = 0; i < _colliders.Length; i++) _colliders[i].enabled = visible;
        }

        private void SetFlash(bool on)
        {
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer renderer = _renderers[i];
                if (renderer is ParticleSystemRenderer) continue;

                if (on)
                {
                    renderer.GetPropertyBlock(_flashBlock);
                    _flashBlock.SetColor(BaseColorId, _hitFlashColor);
                    _flashBlock.SetColor(ColorId, _hitFlashColor);
                    renderer.SetPropertyBlock(_flashBlock);
                }
                else
                {
                    renderer.SetPropertyBlock(null);
                }
            }
        }

        private void UpdateSmoke()
        {
            float rate = 0f;
            if (_state == State.Falling)
            {
                rate = 60f;
            }
            else if (IsAlive)
            {
                float health01 = _health / _maxHealth;
                if (health01 < _smokeThreshold) rate = Mathf.Lerp(30f, 6f, health01 / _smokeThreshold);
            }

            if (Mathf.Approximately(rate, _lastSmokeRate)) return;
            _lastSmokeRate = rate;

            ParticleSystem.EmissionModule emission = _smoke.emission;
            emission.rateOverTime = rate;

            ParticleSystem.MainModule main = _smoke.main;
            main.startColor = _state == State.Falling
                ? new ParticleSystem.MinMaxGradient(new Color(0.1f, 0.1f, 0.1f, 0.85f), new Color(0.25f, 0.22f, 0.2f, 0.85f))
                : new ParticleSystem.MinMaxGradient(new Color(0.35f, 0.35f, 0.35f, 0.7f), new Color(0.6f, 0.6f, 0.6f, 0.7f));

            if (rate > 0f && !_smoke.isPlaying) _smoke.Play();
        }

        // ---------------------------------------------------------------- Silah

        private void UpdateGun(float dt)
        {
            if (_fireTimer > 0f) _fireTimer -= dt;
            if (_state != State.Attack || !PlayerAvailable) return;

            Vector3 position = _transform.position;
            Vector3 toLead = GetLeadPoint(position) - position;
            float distance = toLead.magnitude;
            if (distance > _fireRange || distance < 0.5f) return;

            // Aynı anda en fazla 2-3 düşman ateş eder: sıra başkasındaysa uçak saldırı manevrasına devam eder, ateş etmez
            if (_slotId == 0) _slotId = EnemyRules.NextShooterId();
            if (!EnemyRules.TryAcquireFireSlot(_slotId))
            {
                _burstActive = false;
                return;
            }

            _burstTimer -= dt;
            if (_burstTimer <= 0f)
            {
                _burstActive = !_burstActive;
                _burstTimer = _burstActive ? _burstTime : _burstPause;
                if (_burstActive) _burstAimOffset = Random.insideUnitCircle * _aimInaccuracy;
            }
            if (!_burstActive) return;

            if (Vector3.Angle(_transform.forward, toLead) > _fireAngle) return;

            if (_fireTimer <= 0f)
            {
                _fireTimer = 1f / Mathf.Max(0.1f, _fireRate);
                FireBullet(toLead / distance);
            }
        }

        private void FireBullet(Vector3 aimDirection)
        {
            if (_salvoFire)
            {
                // Boss: tüm namlulardan aynı anda (çift makineli tüfek)
                int count = _muzzles.Length;
                for (int i = 0; i < count; i++) FireFromMuzzle(_muzzles[i], aimDirection);
                return;
            }

            Transform muzzle = _muzzles[_muzzleIndex];
            _muzzleIndex = (_muzzleIndex + 1) % _muzzles.Length;
            FireFromMuzzle(muzzle, aimDirection);
        }

        private void FireFromMuzzle(Transform muzzle, Vector3 aimDirection)
        {
            if (_activeBullets >= _bullets.Length) return;

            Vector2 spread = Random.insideUnitCircle * _spreadAngle + _burstAimOffset;
            Vector3 direction = Quaternion.AngleAxis(spread.x, _transform.up) * Quaternion.AngleAxis(spread.y, _transform.right) * aimDirection;

            ref Bullet bullet = ref _bullets[_activeBullets];
            bullet.Position = muzzle.position;
            bullet.Velocity = direction * (_bulletSpeed + _speed);
            bullet.Life = _bulletLifetime;
            PlaceTracer(bullet.Visual, bullet.Position, direction);
            bullet.Visual.gameObject.SetActive(true);
            _activeBullets++;
        }

        private void SimulateBullets(float dt)
        {
            for (int i = _activeBullets - 1; i >= 0; i--)
            {
                ref Bullet bullet = ref _bullets[i];
                bullet.Life -= dt;

                Vector3 step = bullet.Velocity * dt;
                float distance = step.magnitude;
                if (distance <= 0f) continue;
                Vector3 direction = step / distance;

                if (TryRaycast(bullet.Position, direction, distance, out RaycastHit hit))
                {
                    if (_playerRb != null && hit.collider.attachedRigidbody == _playerRb)
                    {
                        if (!EnemyRules.Peaceful) _player.ApplyDamage(_bulletDamage);   // Serbest Uçuş: düşman hasar vermez
                        CombatFx.PlaySparks(hit.point, hit.normal, 8);
                    }
                    else
                    {
                        CombatFx.PlaySparks(hit.point, hit.normal, 4);
                    }

                    DeactivateBullet(i);
                    continue;
                }

                bullet.Position += step;
                if (bullet.Life <= 0f)
                {
                    DeactivateBullet(i);
                    continue;
                }

                PlaceTracer(bullet.Visual, bullet.Position, direction);
            }
        }

        private void DeactivateBullet(int index)
        {
            int last = _activeBullets - 1;
            _bullets[index].Visual.gameObject.SetActive(false);
            if (index != last)
            {
                Bullet temp = _bullets[index];
                _bullets[index] = _bullets[last];
                _bullets[last] = temp;
            }
            _activeBullets--;
        }

        private void PlaceTracer(Transform visual, Vector3 head, Vector3 direction)
        {
            visual.SetPositionAndRotation(head - direction * (_tracerLength * 0.5f), Quaternion.LookRotation(direction));
        }

        private bool TryRaycast(Vector3 origin, Vector3 direction, float distance, out RaycastHit closestHit)
        {
            int count = Physics.RaycastNonAlloc(origin, direction, RaycastHits, distance, _obstacleMask, QueryTriggerInteraction.Ignore);
            closestHit = default;
            float closest = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = RaycastHits[i];
                if (hit.collider.attachedRigidbody == _rb) continue;
                if (hit.distance < closest)
                {
                    closest = hit.distance;
                    closestHit = hit;
                    found = true;
                }
            }
            return found;
        }

        // ---------------------------------------------------------------- Kurulum

        private void EnsureMuzzles()
        {
            if (_muzzles != null && _muzzles.Length > 0)
            {
                bool valid = true;
                for (int i = 0; i < _muzzles.Length; i++) valid &= _muzzles[i] != null;
                if (valid) return;
            }

            _muzzles = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                var muzzle = new GameObject(i == 0 ? "Muzzle_L" : "Muzzle_R").transform;
                muzzle.SetParent(_transform, false);
                muzzle.localPosition = new Vector3(i == 0 ? -1f : 1f, -0.05f, 0.8f);
                _muzzles[i] = muzzle;
            }
        }

        private void BuildBulletPool()
        {
            _bulletRoot = new GameObject(name + "_BulletPool").transform;
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

            _bullets = new Bullet[Mathf.Max(1, _bulletPoolSize)];
            for (int i = 0; i < _bullets.Length; i++)
            {
                var go = new GameObject("EnemyTracer");
                go.transform.SetParent(_bulletRoot, false);
                go.transform.localScale = new Vector3(_tracerWidth, _tracerWidth, _tracerLength);
                go.AddComponent<MeshFilter>().sharedMesh = cube;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = _tracerMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                go.SetActive(false);
                _bullets[i].Visual = go.transform;
            }
        }

        private ParticleSystem BuildSmoke()
        {
            var go = new GameObject("Smoke");
            go.transform.SetParent(_transform, false);
            go.transform.localPosition = new Vector3(0f, 0.1f, -0.6f);
            go.transform.localRotation = Quaternion.LookRotation(Vector3.back);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(30, Mathf.RoundToInt(200 * AirfixDogfighter.UI.GraphicsQualityApplier.ParticleBudget));   // mobil bütçe
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = -0.05f;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.15f;

            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.2f));

            ParticleSystem.ColorOverLifetimeModule color = ps.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.5f), new GradientAlphaKey(0f, 1f) });
            color.color = new ParticleSystem.MinMaxGradient(gradient);

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = _smokeMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        private static Material CreateFallbackMaterial(string shaderName, Color color)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var material = new Material(shader) { name = "Enemy_Fallback" };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            return material;
        }

        // ================================================================ Paylaşılan HUD katmanı
        // Ekran dışı düşman okları + üst orta skor sayacı. Ayrı bir Canvas'ta, MobileFlightHUD'dan bağımsız.

        private static readonly List<EnemyFighterAI> Enemies = new List<EnemyFighterAI>(8);
        private static readonly List<RectTransform> HudArrows = new List<RectTransform>(8);
        private static Canvas _hudCanvas;
        private static RectTransform _hudRect;
        private static Text _scoreText;
        private static Sprite _arrowSprite;
        private static Camera _hudCamera;
        private static int _shownScore = -1;
        private static int _shownKills = -1;
        private static int _shownLanguage = -1;

        private const float ArrowSize = 28f;
        private const float ArrowMargin = 40f;
        private static readonly Color ArrowColor = new Color(1f, 0.3f, 0.24f, 0.55f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Enemies.Clear();
            HudArrows.Clear();
            _hudCanvas = null;
            _hudRect = null;
            _scoreText = null;
            _arrowSprite = null;
            _hudCamera = null;
            _shownScore = -1;
            _shownKills = -1;
            _shownLanguage = -1;
        }

        private static void UpdateHud()
        {
            if (_hudCanvas == null) BuildHud();
            if (_hudCamera == null) _hudCamera = Camera.main;

            int language = AirfixDogfighter.UI.LocalizationManager.Version;
            if (DogfightScore.Score != _shownScore || DogfightScore.Kills != _shownKills || language != _shownLanguage)
            {
                _shownScore = DogfightScore.Score;
                _shownKills = DogfightScore.Kills;
                _shownLanguage = language;
                // yalnızca skor / dil değişince
                _scoreText.text = AirfixDogfighter.UI.LocalizationManager.F("SKOR {0}     DÜŞÜRÜLEN {1}", _shownScore, _shownKills);
            }

            while (HudArrows.Count < Enemies.Count) HudArrows.Add(CreateArrow());

            Vector2 halfSize = _hudRect.rect.size * 0.5f;
            for (int i = 0; i < HudArrows.Count; i++)
            {
                RectTransform arrow = HudArrows[i];
                bool show = false;

                // Serbest Uçuş filosu: yalnızca avlayan uçaklar (park / hangardakiler ok göstermez)
                if (i < Enemies.Count && _hudCamera != null && Enemies[i].IsAlive && Enemies[i]._partsVisible &&
                    (!Enemies[i]._fleetMode || Enemies[i]._hunting) &&
                    TryGetIndicator(Enemies[i]._transform.position, halfSize, out Vector2 position, out float angle))
                {
                    show = true;
                    arrow.anchoredPosition = position;
                    arrow.localRotation = Quaternion.Euler(0f, 0f, angle);
                }

                if (arrow.gameObject.activeSelf != show) arrow.gameObject.SetActive(show);
            }
        }

        private static bool TryGetIndicator(Vector3 worldPosition, Vector2 halfSize, out Vector2 position, out float angle)
        {
            Vector3 viewport = _hudCamera.WorldToViewportPoint(worldPosition);
            bool behind = viewport.z < 0f;

            position = default;
            angle = 0f;

            if (!behind && viewport.x > 0.02f && viewport.x < 0.98f && viewport.y > 0.02f && viewport.y < 0.98f)
            {
                return false; // ekranda görünüyor
            }

            Vector2 direction = new Vector2((viewport.x - 0.5f) * halfSize.x * 2f, (viewport.y - 0.5f) * halfSize.y * 2f);
            if (behind) direction = -direction;
            if (direction.sqrMagnitude < 0.0001f) direction = Vector2.down;

            Vector2 limit = new Vector2(Mathf.Max(1f, halfSize.x - ArrowMargin), Mathf.Max(1f, halfSize.y - ArrowMargin));
            float scale = Mathf.Min(
                Mathf.Abs(direction.x) > 0.0001f ? limit.x / Mathf.Abs(direction.x) : float.MaxValue,
                Mathf.Abs(direction.y) > 0.0001f ? limit.y / Mathf.Abs(direction.y) : float.MaxValue);

            position = direction * scale;
            angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f; // ok sprite'ı yukarı bakar
            return true;
        }

        private static void BuildHud()
        {
            var canvasGo = new GameObject("EnemyHUD_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            _hudCanvas = canvasGo.GetComponent<Canvas>();
            _hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _hudCanvas.sortingOrder = 11;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            _hudRect = (RectTransform)canvasGo.transform;
            _arrowSprite = CreateArrowSprite();
            HudArrows.Clear();

            var textGo = new GameObject("ScoreText", typeof(RectTransform));
            var textRect = (RectTransform)textGo.transform;
            textRect.SetParent(_hudRect, false);
            textRect.anchorMin = textRect.anchorMax = new Vector2(0.5f, 1f);
            textRect.pivot = new Vector2(0.5f, 1f);
            textRect.anchoredPosition = new Vector2(0f, -24f);
            textRect.sizeDelta = new Vector2(900f, 60f);

            _scoreText = textGo.AddComponent<Text>();
            _scoreText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _scoreText.fontSize = 36;
            _scoreText.fontStyle = FontStyle.Bold;
            _scoreText.alignment = TextAnchor.UpperCenter;
            _scoreText.color = Color.white;
            _scoreText.raycastTarget = false;
            _scoreText.horizontalOverflow = HorizontalWrapMode.Overflow;

            var shadow = textGo.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.6f);
            shadow.effectDistance = new Vector2(2f, -2f);

            _shownScore = -1;
            _shownKills = -1;
        }

        private static RectTransform CreateArrow()
        {
            var go = new GameObject("EnemyArrow", typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(_hudRect, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(ArrowSize, ArrowSize);

            var image = go.AddComponent<Image>();
            image.sprite = _arrowSprite;
            image.color = ArrowColor;
            image.raycastTarget = false;

            go.SetActive(false);
            return rect;
        }

        /// <summary>
        /// Yukarı bakan zarif "dart" ok ucu (tabanı içe çentikli, 4×4 süper örneklemeli keskin kenar) + çok hafif yumuşak hale;
        /// ortası kenarlarından biraz saydam (ince, hafif görünüm). Yalnızca kurulumda bir kez üretilir.
        /// </summary>
        private static Sprite CreateArrowSprite()
        {
            const int size = 96;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "EnemyArrow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };

            // Normalize koordinatlar (-1…1): uç (0, 0.86), kanat uçları (±0.62, -0.62), çentik (0, -0.2)
            var tip = new Vector2(0f, 0.86f);
            var left = new Vector2(-0.62f, -0.62f);
            var right = new Vector2(0.62f, -0.62f);
            var notch = new Vector2(0f, -0.2f);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float cover = 0f, edge = 0f;
                    for (int sy = 0; sy < 4; sy++)
                    {
                        for (int sx = 0; sx < 4; sx++)
                        {
                            var p = new Vector2((x + (sx + 0.5f) / 4f) / size * 2f - 1f, (y + (sy + 0.5f) / 4f) / size * 2f - 1f);
                            if (InTriangle(p, tip, left, notch) || InTriangle(p, tip, notch, right)) cover += 1f / 16f;
                        }
                    }
                    var c = new Vector2((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                    // Kenar şeridi: şekil ≈ %22 küçültülünce dışında kalan pikseller (tam opak); iç kısım daha saydam
                    Vector2 shrunk = (c - new Vector2(0f, 0.12f)) * 1.28f + new Vector2(0f, 0.12f);
                    if (!(InTriangle(shrunk, tip, left, notch) || InTriangle(shrunk, tip, notch, right))) edge = 1f;
                    float halo = Mathf.Exp(-((c.x * c.x) + (c.y - 0.05f) * (c.y - 0.05f)) / 0.28f) * 0.22f;
                    float alpha = Mathf.Max(cover * (edge > 0f ? 1f : 0.62f), halo);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha) * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool neg = d1 < 0f || d2 < 0f || d3 < 0f;
            bool pos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(neg && pos);
        }
    }
}
