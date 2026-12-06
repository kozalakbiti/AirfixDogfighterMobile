using System;
using AirfixDogfighter.Combat;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AirfixDogfighter.Flight
{
    /// <summary>
    /// Arcade maket uçak uçuş kontrolcüsü.
    /// Girişler: Klavye (WASD / Ok tuşları, Shift = Turbo, Space = Fren), Gamepad ve mobil UI (SetMobileInput).
    /// Tüm kaynaklar aynı karede birleştirilir; Update/FixedUpdate içinde allocation yapılmaz.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class AircraftController : MonoBehaviour
    {
        [Header("Hız")]
        // Seyir ≈ 52 km/h (eski 22 m/s ≈ 79 km/h'nin −%34'ü); turbo / fren / alt sınır aynı oranla (×0.66).
        // Savaş sahnesindeki kayıtlı değerler "Airfix/2. Savaş Sahnesini Güncelle" ile bu değerlere çekilir.
        [SerializeField] private float _cruiseSpeed = 14.5f;
        [SerializeField] private float _boostSpeed = 25f;
        [SerializeField] private float _brakeSpeed = 7.3f;
        [SerializeField] private float _minSpeed = 5.3f;
        [SerializeField] private float _acceleration = 16f;
        [SerializeField] private float _deceleration = 26f;
        [Tooltip("Tırmanışta yavaşlama / dalışta hızlanma miktarı (m/s).")]
        [SerializeField] private float _gravityInfluence = 6f;

        [Header("Turbo Enerjisi")]
        [Tooltip("Dolu depoyla kesintisiz turbo süresi (sn).")]
        [SerializeField] private float _boostDuration = 3.5f;
        [Tooltip("Saniyede dolan oran (0-1).")]
        [SerializeField] private float _boostRechargeRate = 0.25f;
        [SerializeField] private float _boostRechargeDelay = 0.75f;
        [Tooltip("Enerji tükendikten sonra turbonun tekrar açılması için gereken minimum enerji.")]
        [SerializeField, Range(0f, 1f)] private float _boostRestartThreshold = 0.2f;

        [Header("Manevra")]
        [SerializeField] private float _pitchRate = 95f;
        [Tooltip("Maksimum yatış açısı (derece). Uçak bu açıyı geçip kendi etrafında dönmez.")]
        [SerializeField, Range(10f, 89f)] private float _maxBankAngle = 65f;
        [Tooltip("Yatış açısının değişebileceği en yüksek hız (derece/sn).")]
        [SerializeField] private float _maxRollRate = 220f;
        [Tooltip("Hedef yatış açısına yaklaşma keskinliği (giriş varken).")]
        [SerializeField] private float _bankResponse = 7f;
        [Tooltip("Giriş bırakılınca kanatları düzeltme keskinliği (auto-level).")]
        [SerializeField] private float _autoLevelResponse = 3.5f;
        [Tooltip("Maksimum yatışta dünya Y ekseni etrafında yatay dönüş hızı (derece/sn).")]
        [SerializeField] private float _turnRate = 115f;
        [Tooltip("Yatış oluşmadan önce dönüşü başlatan doğrudan dümen desteği (derece/sn).")]
        [SerializeField] private float _inputYawAssist = 20f;
        [Tooltip("Giriş yumuşatma keskinliği (yüksek = daha sert tepki).")]
        [SerializeField] private float _inputResponse = 9f;
        [Tooltip("Hava freni basılıyken dönüş hızına eklenen oran (0.35 = %35 daha keskin).")]
        [SerializeField] private float _brakeTurnBonus = 0.35f;
        [SerializeField] private float _boostTurnMultiplier = 0.85f;
        [Tooltip("false (varsayılan, arcade): W / Yukarı / joystick yukarı = tırman, S / Aşağı = dal.\ntrue: uçak simülasyonu tarzı ters yunuslama.")]
        [SerializeField] private bool _invertPitch;

        [Header("Pervane")]
        [SerializeField] private Transform _propeller;
        [SerializeField] private Vector3 _propellerAxis = Vector3.forward;
        [SerializeField] private float _propellerIdleRpm = 600f;
        [SerializeField] private float _propellerRpmPerSpeed = 90f;

        [Header("Çarpışma & Hasar")]
        [SerializeField] private float _maxHealth = 250f;
        [Tooltip("Bu darbe hızının altındaki çarpmalar hasar vermez (sadece seker).")]
        [SerializeField] private float _damageThresholdSpeed = 6f;
        [SerializeField] private float _damagePerImpactSpeed = 2.5f;
        [SerializeField] private float _maxDamagePerHit = 35f;
        [SerializeField] private float _invulnerabilityTime = 0.6f;
        [SerializeField] private float _bounceStrength = 9f;
        [SerializeField] private float _bounceDecay = 4f;
        [Tooltip("Çarpmada burnun yüzeyden uzağa ne kadar çevrileceği.")]
        [SerializeField, Range(0f, 1f)] private float _deflectAmount = 0.55f;
        [Tooltip("Kafa kafaya çarpmada korunan hız oranı.")]
        [SerializeField, Range(0f, 1f)] private float _speedKeptOnHit = 0.6f;
        [SerializeField] private float _scrapeDamagePerSecond = 4f;
        [SerializeField] private float _scrapePushStrength = 25f;

        [Header("Kıvılcım Efekti (opsiyonel)")]
        [Tooltip("Simulation Space = World olmalı.")]
        [SerializeField] private ParticleSystem _sparkEffect;
        [SerializeField] private int _sparksPerHit = 24;
        [SerializeField] private int _sparksPerScrape = 4;
        [SerializeField] private float _scrapeSparkInterval = 0.08f;

        [Header("Yere İniş & Kalkış")]
        [Tooltip("Yüzey normalinin Y bileşeni bundan büyükse zemin sayılır (0.7 ≈ 45° eğim).")]
        [SerializeField, Range(0f, 1f)] private float _groundNormalMinY = 0.7f;
        [Tooltip("Bu dikey darbe hızının altındaki yere temaslar hasarsız iniş sayılır.")]
        [SerializeField] private float _maxLandingImpact = 9f;
        [Tooltip("Yerdeyken hedef hız oranı (seyir hızına göre).")]
        [SerializeField, Range(0f, 1f)] private float _groundSpeedFactor = 0.6f;
        [Tooltip("Kalkış yardımı: dönüş (rotation) süresince yumuşak (sinüs) eklenen dikey hızın tepe değeri bunun %20'si (m/s).")]
        [SerializeField] private float _takeoffLift = 9f;
        [Tooltip("Kalkışta burnun _takeoffRotateTime boyunca kademeli kalkacağı açı (derece).")]
        [SerializeField] private float _takeoffPitch = 14f;
        [Tooltip("Kalkış dönüşü: burun bu sürede yumuşakça kalkar (anlık sıçrama yok).")]
        [SerializeField] private float _takeoffRotateTime = 1.1f;
        [Tooltip("Kalkış sonrası tırmanış: bu süre boyunca hızlanma ve burun kaldırma sınırlı.")]
        [SerializeField] private float _climbOutTime = 2.5f;
        [SerializeField] private float _climbOutAcceleration = 5f;
        [SerializeField] private float _climbOutMaxPitch = 16f;
        [SerializeField, Range(0f, 1f)] private float _climbOutPitchInput = 0.2f;
        [Tooltip("Otomatik pist inişinde yerde frenleme (m/s²).")]
        [SerializeField] private float _autoLandBrake = 3f;
        [SerializeField] private float _autoLandMaxTime = 12f;
        [Tooltip("Kalkış için gereken yer hızı (m/s; ×3.6 = km/h). 7.5 ≈ 27 km/h. Altında burun kaldırılamaz.")]
        [SerializeField] private float _takeoffSpeed = 7.5f;
        [Tooltip("Yerde (pistte) gaz itildikçe hızlanma (m/s²): havadakinden yumuşak, pist boyunca kademeli.")]
        [SerializeField] private float _groundAcceleration = 5f;
        [Tooltip("İşaretliyse uçak başlangıçta ve yeniden doğunca pistte tekerlekleri üzerinde, hız 0 ile başlar.")]
        [SerializeField] private bool _startOnGround;

        [Header("Yakıt")]
        [Tooltip("Dolu depoyla tam gazda (kol en üstte) uçuş süresi (sn).")]
        [SerializeField] private float _fuelDurationFullThrottle = 240f;
        [Tooltip("Dolu depoyla rölantide (kol en altta) süre (sn).")]
        [SerializeField] private float _fuelDurationIdle = 900f;

        [Header("Sıkışma Kurtarma (H / DÜZELT)")]
        [SerializeField] private float _recoverHeight = 2f;
        [SerializeField] private float _recoverCooldown = 1f;

        [Header("Yeniden Doğma")]
        [Tooltip("Can bitince patlama sonrası otomatik olarak başlangıç noktasında yeniden doğ.")]
        [SerializeField] private bool _autoRespawn = true;
        [SerializeField] private float _respawnDelay = 3f;
        [Tooltip("Yeniden doğduktan sonra hasar almama süresi (sn).")]
        [SerializeField] private float _spawnProtectionTime = 2f;
        [SerializeField] private Color _deathDebrisColor = new Color(0.35f, 0.4f, 0.25f);

        [Header("İrtifa")]
        [Tooltip("İrtifa hesabı için zemin yüksekliği (dünya Y).")]
        [SerializeField] private float _groundHeight;

        /// <summary>(mevcut, maksimum)</summary>
        public event Action<float, float> HealthChanged;
        /// <summary>(temas noktası, 0-1 darbe şiddeti)</summary>
        public event Action<Vector3, float> Impacted;
        public event Action Destroyed;
        public event Action Respawned;

        private Rigidbody _rb;
        private Transform _transform;

        private Vector2 _mobileStick;
        private bool _mobileBoost;
        private bool _mobileBrake;
        private bool _playerInvertY;

        private Vector2 _rawInput;
        private Vector2 _smoothedInput;
        private bool _boostHeld;
        private bool _brakeHeld;

        // Mobil gaz kolu (0 = min/fren, 0.5 = seyir, 1 = turbo). HUD bir kez bildirince etkinleşir; klavye/gamepad
        // turbo/fren tuşu basılıyken onlar önceliklidir.
        private float _mobileThrottle = 0.5f;
        private bool _hasThrottle;
        private bool _throttleActive;
        private const float ThrottleBoostThreshold = 0.6f;   // görsel/dönüş etkileri için "turbo" sayılır (FOV, ses…)
        private const float ThrottleBrakeThreshold = 0.4f;

        private float _currentSpeed;
        private float _boostEnergy = 1f;
        private float _boostRechargeTimer;
        private bool _boostDepleted;
        private Vector3 _bounceVelocity;

        private float _health;
        private float _invulnerableTimer;
        private float _scrapeSparkTimer;
        private bool _isDestroyed;

        private const float GroundedGraceTime = 0.15f;
        private const float StartGroundedTime = 0.5f;   // pistte başlarken ilk temas gelene kadar yerde sayılır
        private const float TakeoffLockTime = 0.6f;
        private float _fuel = 1f;
        private float _groundedTimer;
        private Vector3 _groundNormal = Vector3.up;
        private float _takeoffLockTimer;
        private bool _recoverRequested;
        private float _recoverCooldownTimer;

        // Yumuşak kalkış / otomatik iniş / park
        private float _takeoffTimer;
        private float _climbOutTimer;
        private bool _autoLanding;
        private bool _parked;
        private float _landTimer;
        private Vector3 _landAxis;
        private Vector3 _landCenter;

        private Vector3 _spawnPosition;
        private Quaternion _spawnRotation;
        private float _respawnTimer;
        private float _spawnProtectionTimer;

        public float CurrentSpeed => _currentSpeed;
        public float CruiseSpeed => _cruiseSpeed;
        public float BoostSpeed => _boostSpeed;
        /// <summary>0 = seyir hızı veya altı, 1 = tam turbo hızı.</summary>
        public float BoostBlend => Mathf.Clamp01(Mathf.InverseLerp(_cruiseSpeed, _boostSpeed, _currentSpeed));
        public float BoostEnergy01 => _boostEnergy;
        public bool IsBoosting { get; private set; }
        public bool IsBraking { get; private set; }
        public float Altitude => _transform.position.y - _groundHeight;
        public float Health => _health;
        public float MaxHealth => _maxHealth;
        public bool IsDestroyed => _isDestroyed;
        /// <summary>Zemin, masa üstü gibi yatay bir yüzeye inmiş mi?</summary>
        public bool IsGrounded => _groundedTimer > 0f;
        public bool CanRecover => !_isDestroyed && _recoverCooldownTimer <= 0f;
        /// <summary>0 = boş, 1 = dolu depo.</summary>
        public float Fuel01 => _fuel;
        /// <summary>Yakıt bitti: motor çalışır ama hız _minSpeed'e sabitlenir (limp mode), turbo yok.</summary>
        public bool IsOutOfFuel => _fuel <= 0f;
        /// <summary>Pistte (hız 0) başlıyor mu? Serileştirilmiş alan: Awake'ten önce de okunabilir (HUD gaz kolunu MIN'de başlatır).</summary>
        public bool StartsOnGround => _startOnGround;
        /// <summary>Kalkış için gereken yer hızı (yakıt bitince _minSpeed'e iner, pistte mahsur kalınmaz).</summary>
        public float TakeoffSpeed => IsOutOfFuel ? Mathf.Min(_takeoffSpeed, _minSpeed) : _takeoffSpeed;
        /// <summary>"En düşük hızda" sayılan uçuş hızı: fren ya da gaz kolu en altta (otomatik pist inişi koşulu).</summary>
        public float SlowFlightSpeed => Mathf.Max(_brakeSpeed, _minSpeed) + 0.5f;
        /// <summary>Otomatik pist inişi sürüyor (giriş yok sayılır).</summary>
        public bool IsAutoLanding => _autoLanding;
        /// <summary>Kalkış dönüşü / tırmanış sürüyor (bu sırada otomatik iniş tetiklenmez).</summary>
        public bool IsClimbingOut => _climbOutTimer > 0f;
        /// <summary>Gövdenin dikey hızı (m/s; + yukarı).</summary>
        public float VerticalSpeed => _rb != null ? _rb.linearVelocity.y : 0f;

        /// <summary>
        /// Otomatik pist inişini başlatır (RunwayResupply yaklaşma koşulunu görünce çağırır): uçak pist eksenine döner, kanatları
        /// düzeltir, merkez çizgisine kayar, hafif burun kaldırarak (flare) süzülüp teker koyar ve durana kadar frenler; sonra
        /// gaz/turbo ya da yukarı girişi gelene kadar park halinde kalır.
        /// </summary>
        public bool BeginAutoLand(Vector3 runwayDirection, Vector3 centerlinePoint)
        {
            if (_isDestroyed || _autoLanding || IsGrounded) return false;
            runwayDirection.y = 0f;
            if (runwayDirection.sqrMagnitude < 0.0001f) return false;
            _landAxis = runwayDirection.normalized;
            _landCenter = centerlinePoint;
            _landTimer = 0f;
            _autoLanding = true;
            _takeoffTimer = 0f;
            _climbOutTimer = 0f;
            _takeoffLockTimer = 0f;
            return true;
        }

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _transform = transform;

            _rb.useGravity = false;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.constraints = RigidbodyConstraints.FreezeRotation;
            _rb.linearDamping = 0f;
            _rb.angularDamping = 0f;

            _health = _maxHealth;
            _currentSpeed = _cruiseSpeed;
            if (_startOnGround) BeginOnGround();

            _spawnPosition = _transform.position;
            _spawnRotation = _transform.rotation;
        }

        /// <summary>Pistte, tekerlekleri üzerinde durur halde başla: hız 0, yerde sayılır (ilk temas gelene kadar).</summary>
        private void BeginOnGround()
        {
            _currentSpeed = 0f;
            _groundedTimer = StartGroundedTime;
            _groundNormal = Vector3.up;
        }

        // ApplyPlaneStats için sahnedeki (Inspector) taban değerler; ilk çağrıda bir kez saklanır
        private bool _baseCached;
        private float _baseCruise, _baseBoost, _baseBrake, _baseMin, _basePitch, _baseRoll, _baseTurn, _baseYawAssist;
        private float _baseFuelFull, _baseFuelIdle, _baseHealth;

        /// <summary>
        /// Seçili uçağın 4 kademeli özelliklerini uygular (PlaneModelSelector açılışta bir kez çağırır): sahnedeki taban
        /// değerler × kademe çarpanı. Tekrar çağrılabilir (çarpanlar birikmez). Can ve hız yeni değerlerle sıfırlanır;
        /// yakıt oranı (dolu depo = 1) korunur, depo süresi değişir.
        /// </summary>
        public void ApplyPlaneStats(PlaneStats stats)
        {
            if (!_baseCached)
            {
                _baseCruise = _cruiseSpeed; _baseBoost = _boostSpeed; _baseBrake = _brakeSpeed; _baseMin = _minSpeed;
                _basePitch = _pitchRate; _baseRoll = _maxRollRate; _baseTurn = _turnRate; _baseYawAssist = _inputYawAssist;
                _baseFuelFull = _fuelDurationFullThrottle; _baseFuelIdle = _fuelDurationIdle; _baseHealth = _maxHealth;
                _baseCached = true;
            }

            float speed = stats.SpeedMultiplier, control = stats.ControlMultiplier, fuel = stats.FuelMultiplier;
            _cruiseSpeed = _baseCruise * speed;
            _boostSpeed = _baseBoost * speed;
            _brakeSpeed = _baseBrake * speed;
            _minSpeed = _baseMin * speed;
            _pitchRate = _basePitch * control;
            _maxRollRate = _baseRoll * control;
            _turnRate = _baseTurn * control;
            _inputYawAssist = _baseYawAssist * control;
            _fuelDurationFullThrottle = _baseFuelFull * fuel;
            _fuelDurationIdle = _baseFuelIdle * fuel;
            _maxHealth = _baseHealth * stats.ArmorMultiplier;

            _health = _maxHealth;
            if (_currentSpeed > 0f) _currentSpeed = _cruiseSpeed;   // pistte (hız 0) başlıyorsa dokunulmaz
            HealthChanged?.Invoke(_health, _maxHealth);
        }

        /// <summary>Yakıt paketi: depoyu en fazla %100'e doldurur (amount01 = 1 → tam depo). Normal hız geri gelir.</summary>
        public void Refuel(float amount01)
        {
            if (amount01 <= 0f) return;
            _fuel = Mathf.Min(1f, _fuel + amount01);
        }

        /// <summary>Mobil UI'dan her kare çağrılır. Klavye/gamepad ile toplanır.</summary>
        public void SetMobileInput(Vector2 stick, bool boost, bool brake)
        {
            _mobileStick = stick;
            _mobileBoost = boost;
            _mobileBrake = brake;
        }

        /// <summary>
        /// Mobil dikey gaz kolu değeri (0–1), her kare. 0 → _minSpeed, 0.5 → _cruiseSpeed, 1 → _boostSpeed (aralar doğrusal).
        /// Gaz koluyla turbo enerji harcamaz: hız doğrudan kol konumundan gelir.
        /// </summary>
        public void SetMobileThrottle(float throttle)
        {
            _mobileThrottle = Mathf.Clamp01(throttle);
            _hasThrottle = true;
        }

        /// <summary>Gaz kolu konumuna karşılık gelen hedef hız (havada).</summary>
        private float ThrottleSpeed(float cruise)
        {
            float t = _mobileThrottle;
            return t <= 0.5f
                ? Mathf.Lerp(_minSpeed, cruise, t * 2f)
                : Mathf.Lerp(cruise, _boostSpeed, (t - 0.5f) * 2f);
        }

        /// <summary>Oyuncu ayarı: yukarı/aşağı ters (uçak kumandası gibi). UI ayar değişince çağırır; her kare değil.</summary>
        public void SetPlayerInvertY(bool invert)
        {
            _playerInvertY = invert;
        }

        /// <summary>Sıkışma kurtarma: uçağı bulunduğu yerin biraz yukarısına, yatay konuma alır (H tuşu / DÜZELT).</summary>
        public void Recover()
        {
            if (CanRecover) _recoverRequested = true;
        }

        /// <summary>Hava akımı (updraft) gibi dış kaynaklardan yukarı itiş. Fizik adımında çağrılmalıdır.</summary>
        public void AddLift(float deltaVelocity, float maxUpwardSpeed)
        {
            if (_isDestroyed) return;

            if (_bounceVelocity.y < maxUpwardSpeed)
            {
                _bounceVelocity.y = Mathf.Min(maxUpwardSpeed, _bounceVelocity.y + deltaVelocity);
            }
            _groundedTimer = 0f;
        }

        public void ApplyDamage(float amount)
        {
            if (_isDestroyed || amount <= 0f || _spawnProtectionTimer > 0f) return;

            _health = Mathf.Max(0f, _health - amount);
            HealthChanged?.Invoke(_health, _maxHealth);

            if (_health <= 0f) Die();
        }

        /// <summary>Canı en fazla MaxHealth'e kadar yeniler (tamir kutusu). Uçuş durumunu etkilemez.</summary>
        public void Heal(float amount)
        {
            if (_isDestroyed || amount <= 0f) return;

            _health = Mathf.Min(_maxHealth, _health + amount);
            HealthChanged?.Invoke(_health, _maxHealth);
        }

        public void ResetAircraft(Vector3 position, Quaternion rotation)
        {
            _isDestroyed = false;
            _health = _maxHealth;
            _boostEnergy = 1f;
            _boostDepleted = false;
            _currentSpeed = _cruiseSpeed;
            _bounceVelocity = Vector3.zero;
            _smoothedInput = Vector2.zero;

            _groundedTimer = 0f;
            _takeoffLockTimer = 0f;
            _takeoffTimer = 0f;
            _climbOutTimer = 0f;
            _autoLanding = false;
            _parked = false;
            _recoverRequested = false;
            _respawnTimer = 0f;
            _fuel = 1f;
            if (_startOnGround) BeginOnGround();

            _rb.useGravity = false;
            _rb.constraints = RigidbodyConstraints.FreezeRotation;
            _rb.position = position;
            _rb.rotation = rotation;
            _transform.SetPositionAndRotation(position, rotation); // interpolasyon eski konumdan kaymasın
            _rb.linearVelocity = rotation * Vector3.forward * _currentSpeed;
            _rb.angularVelocity = Vector3.zero;

            HealthChanged?.Invoke(_health, _maxHealth);
        }

        /// <summary>Başlangıç noktasında tam canla yeniden doğ (kısa hasar koruması ile).</summary>
        public void Respawn()
        {
            ResetAircraft(_spawnPosition, _spawnRotation);
            _spawnProtectionTimer = _spawnProtectionTime;
            _invulnerableTimer = _spawnProtectionTime;
            Respawned?.Invoke();
        }

        private void Update()
        {
            if (_spawnProtectionTimer > 0f) _spawnProtectionTimer -= Time.deltaTime;

            if (_isDestroyed && _autoRespawn)
            {
                _respawnTimer -= Time.deltaTime;
                if (_respawnTimer <= 0f) Respawn();
            }

            ReadInput();
            SpinPropeller(Time.deltaTime);

            if (_invulnerableTimer > 0f) _invulnerableTimer -= Time.deltaTime;
            if (_scrapeSparkTimer > 0f) _scrapeSparkTimer -= Time.deltaTime;
            if (_recoverCooldownTimer > 0f) _recoverCooldownTimer -= Time.deltaTime;
        }

        private void FixedUpdate()
        {
            if (_isDestroyed) return;

            float dt = Time.fixedDeltaTime;
            if (_groundedTimer > 0f) _groundedTimer -= dt;
            if (_takeoffLockTimer > 0f) _takeoffLockTimer -= dt;
            if (_takeoffTimer > 0f) _takeoffTimer -= dt;
            if (_climbOutTimer > 0f) _climbOutTimer -= dt;

            if (_recoverRequested)
            {
                _recoverRequested = false;
                _autoLanding = false;
                PerformRecover();
            }

            UpdateBoost(dt);
            UpdateFuel(dt);
            if (_autoLanding)
            {
                _smoothedInput = Vector2.zero;
                UpdateAutoLand(dt);
                return;
            }

            _smoothedInput = Vector2.Lerp(_smoothedInput, _rawInput, 1f - Mathf.Exp(-_inputResponse * dt));

            // Park (otomatik iniş sonrası): gaz / turbo / yukarı girişi gelene kadar pistte durur
            if (_parked && (!IsGrounded || IsBoosting || _rawInput.y > 0.3f || (_throttleActive && _mobileThrottle > 0.55f))) _parked = false;
            if (IsGrounded) TryTakeoff();
            UpdateSpeed(dt);
            Quaternion rotation = UpdateRotation(dt);
            UpdateVelocity(rotation, dt);
        }

        private void ReadInput()
        {
            Vector2 stick = _mobileStick;
            bool boost = _mobileBoost;
            bool brake = _mobileBrake;

#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) stick.x -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) stick.x += 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) stick.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) stick.y -= 1f;
                // Shift / Ctrl: HUD gaz kolu varsa kolu artırır / azaltır (MobileFlightHUD); yoksa doğrudan turbo / fren.
                // Space makineli tüfektir (WeaponSystem).
                if (!_hasThrottle)
                {
                    boost |= kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                    brake |= kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                }
                if (kb.hKey.wasPressedThisFrame) Recover();
            }

            Gamepad pad = Gamepad.current;
            if (pad != null)
            {
                stick += pad.leftStick.ReadValue();
                boost |= pad.rightTrigger.isPressed || pad.buttonSouth.isPressed;
                brake |= pad.leftTrigger.isPressed || pad.buttonEast.isPressed;
            }
#endif

            stick.x = Mathf.Clamp(stick.x, -1f, 1f);
            stick.y = Mathf.Clamp(stick.y, -1f, 1f);
            // Inspector ters ayarı XOR oyuncu ayarı (AYARLAR → Yukarı/Aşağı Ters): joystick, klavye ve gamepad için tek nokta
            if (_invertPitch != _playerInvertY) stick.y = -stick.y;

            _rawInput = stick;

            // Turbo/fren tuşu basılı değilse gaz kolu hız kaynağıdır; turbo/fren bayrakları kol konumundan (görsel etkiler için)
            _throttleActive = _hasThrottle && !boost && !brake;
            if (_throttleActive)
            {
                boost = _mobileThrottle > ThrottleBoostThreshold;
                brake = _mobileThrottle < ThrottleBrakeThreshold;
            }
            _boostHeld = boost;
            _brakeHeld = brake;
        }

        private void UpdateBoost(float dt)
        {
            if (_boostDepleted && _boostEnergy >= _boostRestartThreshold) _boostDepleted = false;

            IsBraking = _brakeHeld;
            // Gaz kolunda turbo enerji harcamaz (kol konumu = hız); enerji yalnızca tuşla turboda azalır
            IsBoosting = _throttleActive
                ? _boostHeld
                : _boostHeld && !_brakeHeld && !_boostDepleted && _boostEnergy > 0f;
            if (_fuel <= 0f) IsBoosting = false;   // yakıtsız turbo yok
            bool drainsEnergy = IsBoosting && !_throttleActive;

            if (drainsEnergy)
            {
                _boostEnergy -= dt / Mathf.Max(0.01f, _boostDuration);
                _boostRechargeTimer = _boostRechargeDelay;
                if (_boostEnergy <= 0f)
                {
                    _boostEnergy = 0f;
                    _boostDepleted = true;
                }
            }
            else if (_boostRechargeTimer > 0f)
            {
                _boostRechargeTimer -= dt;
            }
            else
            {
                _boostEnergy = Mathf.Min(1f, _boostEnergy + _boostRechargeRate * dt);
            }
        }

        private void UpdateSpeed(float dt)
        {
            float target;
            if (IsGrounded)
            {
                // Yerde: taksi hızı, frenle tamamen durabilir.
                if (_throttleActive)
                {
                    float taxi = _cruiseSpeed * _groundSpeedFactor;   // kol tam altta: dur; ortada: taksi; üstte: kalkış gücü
                    target = _mobileThrottle <= 0.5f
                        ? Mathf.Lerp(0f, taxi, _mobileThrottle * 2f)
                        : Mathf.Lerp(taxi, _boostSpeed, (_mobileThrottle - 0.5f) * 2f);
                }
                else target = IsBoosting ? _boostSpeed : (IsBraking ? 0f : _cruiseSpeed * _groundSpeedFactor);
                if (_fuel <= 0f) target = Mathf.Min(target, _minSpeed);
                if (_parked) target = 0f;
            }
            else if (_fuel <= 0f)
            {
                // Limp mode: motor durmaz, uçak düşmez; hız en düşük seyir hızına sabitlenir (dalışta da artmaz)
                target = _minSpeed;
            }
            else
            {
                target = _throttleActive ? ThrottleSpeed(_cruiseSpeed) : IsBoosting ? _boostSpeed : (IsBraking ? _brakeSpeed : _cruiseSpeed);
                target -= _transform.forward.y * _gravityInfluence;
                target = Mathf.Max(_minSpeed, target);
            }

            float rate = target > _currentSpeed ? (IsGrounded ? _groundAcceleration : _acceleration) : _deceleration;
            // Kalkış sonrası tırmanış: gaz kolu yukarıda olsa bile uçak bir anda fırlamaz, kademeli hızlanır
            if (!IsGrounded && _climbOutTimer > 0f && target > _currentSpeed) rate = Mathf.Min(rate, _climbOutAcceleration);
            _currentSpeed = Mathf.MoveTowards(_currentSpeed, target, rate * dt);
        }

        /// <summary>Gaz koluna orantılı yakıt tüketimi: kol en altta _fuelDurationIdle, en üstte _fuelDurationFullThrottle sn'de biter.</summary>
        private void UpdateFuel(float dt)
        {
            if (_fuel <= 0f) return;
            float level = _throttleActive ? _mobileThrottle : (_boostHeld ? 1f : (_brakeHeld ? 0f : 0.5f));
            float duration = Mathf.Lerp(_fuelDurationIdle, _fuelDurationFullThrottle, level);
            _fuel = Mathf.Max(0f, _fuel - dt / Mathf.Max(1f, duration));
        }

        private Quaternion UpdateRotation(float dt)
        {
            Quaternion rotation = _rb.rotation;
            Vector3 forward = rotation * Vector3.forward;
            Vector3 up = rotation * Vector3.up;

            float turnMul = IsBraking ? 1f + _brakeTurnBonus : (IsBoosting ? _boostTurnMultiplier : 1f);

            // Ufka göre yatış açısı: + = sola yatık, - = sağa yatık (Unity'de +Z dönüşü sola yatırır).
            Vector3 horizonUp = Vector3.ProjectOnPlane(Vector3.up, forward);
            float horizonMagnitude = horizonUp.magnitude;
            // Dikey uçuşta (looping) ufuk tanımsızlaşır; yatış kontrolü zayıflar.
            float horizonWeight = Mathf.Clamp01(horizonMagnitude * 2f);
            float bankAngle = horizonMagnitude > 0.001f ? Vector3.SignedAngle(horizonUp, up, forward) : 0f;

            // Hedef yatış: giriş varsa ±maxBank, yoksa 0 (auto-level). Asla 360° fırıldak yok.
            bool hasRollInput = Mathf.Abs(_rawInput.x) > 0.1f;
            float targetBank = -_smoothedInput.x * _maxBankAngle;
            float response = hasRollInput ? _bankResponse : _autoLevelResponse;
            float rollSpeed = Mathf.Clamp(Mathf.DeltaAngle(bankAngle, targetBank) * response, -_maxRollRate, _maxRollRate);
            float rollDelta = rollSpeed * horizonWeight * dt;

            // Unity: +X dönüşü burnu aşağı indirir.
            float pitchDelta = -_smoothedInput.y * _pitchRate * turnMul * dt;
            // Yerde kalkış hızına ulaşmadan burun kalkmaz: uçak tekerlekleri üzerinde kalır
            if (IsGrounded && pitchDelta < 0f && _currentSpeed < TakeoffSpeed) pitchDelta = 0f;

            if (_climbOutTimer > 0f)
            {
                // Kalkış dönüşü: burun süre boyunca kademeli kalkar; tırmanışta yunuslama girişi kısılır ve burun açısı sınırlı
                pitchDelta *= _climbOutPitchInput;
                if (_takeoffTimer > 0f) pitchDelta -= _takeoffPitch / Mathf.Max(0.1f, _takeoffRotateTime) * dt;
                float noseUp = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                if (pitchDelta < 0f && noseUp - pitchDelta > _climbOutMaxPitch)
                {
                    pitchDelta = Mathf.Min(noseUp - _climbOutMaxPitch, 30f * dt);
                }
            }

            // Yatay dönüş (banking turn): yatışla orantılı, dünya Y ekseni etrafında.
            float bankRatio = Mathf.Clamp(Mathf.Sin(bankAngle * Mathf.Deg2Rad) / Mathf.Sin(_maxBankAngle * Mathf.Deg2Rad), -1f, 1f);
            float yawSpeed = (-bankRatio * _turnRate + _smoothedInput.x * _inputYawAssist) * turnMul * horizonWeight;
            float yawDelta = yawSpeed * dt;

            rotation = Quaternion.AngleAxis(yawDelta, Vector3.up) * rotation * Quaternion.Euler(pitchDelta, 0f, rollDelta);

            // Yerdeyken burun zemine gömülmesin.
            if (IsGrounded)
            {
                Vector3 newForward = rotation * Vector3.forward;
                if (Vector3.Dot(newForward, _groundNormal) < 0f)
                {
                    Vector3 alongGround = Vector3.ProjectOnPlane(newForward, _groundNormal);
                    if (alongGround.sqrMagnitude > 0.0001f)
                    {
                        rotation = Quaternion.FromToRotation(newForward, alongGround.normalized) * rotation;
                    }
                }
            }

            _rb.MoveRotation(rotation);
            return rotation;
        }

        private void UpdateVelocity(Quaternion rotation, float dt)
        {
            _bounceVelocity = Vector3.Lerp(_bounceVelocity, Vector3.zero, 1f - Mathf.Exp(-_bounceDecay * dt));
            Vector3 velocity = rotation * Vector3.forward * _currentSpeed;

            if (IsGrounded)
            {
                // Yüzey boyunca kay ve temasını korumak için hafifçe bastır.
                velocity = Vector3.ProjectOnPlane(velocity, _groundNormal) - _groundNormal * 0.5f;
            }
            else if (_takeoffTimer > 0f)
            {
                // Kalkış yardımı: anlık itme yerine dönüş süresince yükselip sönen yumuşak dikey hız
                float t = 1f - _takeoffTimer / Mathf.Max(0.1f, _takeoffRotateTime);
                velocity.y += _takeoffLift * 0.2f * Mathf.Sin(t * Mathf.PI);
            }

            _rb.linearVelocity = velocity + _bounceVelocity;
            _rb.angularVelocity = Vector3.zero;
        }

        /// <summary>
        /// Yerdeyken: kalkış hızına (≈27 km/h) ulaşılmışsa yukarı girişi ile havalan. Eskiden burun tek karede 14° kalkıp
        /// +9 m/s dikey itme verildiği için uçak "fırlıyordu"; artık burun _takeoffRotateTime boyunca kademeli kalkar, dikey
        /// yardım sinüs eğrisiyle gelip söner ve _climbOutTime boyunca hızlanma / burun açısı sınırlıdır.
        /// </summary>
        private void TryTakeoff()
        {
            bool pullUp = _rawInput.y > 0.3f;
            float takeoffSpeed = TakeoffSpeed;
            if (!pullUp || _currentSpeed < takeoffSpeed) return;

            _groundedTimer = 0f;
            _takeoffLockTimer = Mathf.Max(TakeoffLockTime, _takeoffRotateTime);
            _takeoffTimer = _takeoffRotateTime;
            _climbOutTimer = _climbOutTime;
            _parked = false;
            _currentSpeed = Mathf.Max(_currentSpeed, takeoffSpeed);   // sonrasında gaz koluna göre havada kademeli hızlanır
        }

        /// <summary>
        /// Otomatik pist inişi (girişler yok sayılır): pist eksenine dön + kanatları düzelt, merkez çizgisine kay, havadayken
        /// hafif burun yukarı süzülerek alçal (dikey 0.8–3 m/s, yumuşak temas = hasarsız iniş), yerde durana kadar frenle → park.
        /// </summary>
        private void UpdateAutoLand(float dt)
        {
            _landTimer += dt;
            bool grounded = IsGrounded;
            float targetSpeed = grounded ? 0f : _minSpeed * 0.8f;
            _currentSpeed = Mathf.MoveTowards(_currentSpeed, targetSpeed, (grounded ? _autoLandBrake : 3f) * dt);

            Vector3 forward = _landAxis;
            if (!grounded) forward = Quaternion.AngleAxis(-4f, Vector3.Cross(Vector3.up, _landAxis)) * forward;   // flare
            Quaternion targetRotation = Quaternion.LookRotation(forward, Vector3.up);
            _rb.MoveRotation(Quaternion.Slerp(_rb.rotation, targetRotation, 1f - Mathf.Exp(-3f * dt)));

            Vector3 position = _rb.position;
            Vector3 lateral = Vector3.ProjectOnPlane(position - _landCenter, _landAxis);
            lateral.y = 0f;
            Vector3 velocity = _landAxis * _currentSpeed - Vector3.ClampMagnitude(lateral * 1.5f, 2.5f);
            if (grounded)
            {
                velocity = Vector3.ProjectOnPlane(velocity, _groundNormal) - _groundNormal * 0.5f;
            }
            else
            {
                float height = position.y - _landCenter.y;
                velocity.y = -Mathf.Clamp(height * 0.9f, 0.8f, 3f);
            }

            _bounceVelocity = Vector3.zero;
            _rb.linearVelocity = velocity;
            _rb.angularVelocity = Vector3.zero;

            if (grounded && _currentSpeed <= 0.01f)
            {
                _autoLanding = false;
                _parked = true;
            }
            else if (_landTimer > _autoLandMaxTime)
            {
                _autoLanding = false;
            }
        }

        private void PerformRecover()
        {
            _recoverCooldownTimer = _recoverCooldown;

            Vector3 position = _rb.position + Vector3.up * _recoverHeight;
            Vector3 forward = Vector3.ProjectOnPlane(_rb.rotation * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            forward.Normalize();

            // Burnun hemen önü duvarsa ters yöne çevir.
            if (Physics.Raycast(position, forward, 8f, ~0, QueryTriggerInteraction.Ignore)) forward = -forward;

            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            _rb.position = position;
            _rb.rotation = rotation;
            _transform.SetPositionAndRotation(position, rotation);

            _currentSpeed = Mathf.Max(_currentSpeed, _cruiseSpeed * 0.7f);
            _bounceVelocity = Vector3.zero;
            _smoothedInput = Vector2.zero;
            _groundedTimer = 0f;
            _takeoffLockTimer = TakeoffLockTime;
            _invulnerableTimer = 1f;
            _rb.linearVelocity = forward * _currentSpeed;
            _rb.angularVelocity = Vector3.zero;
        }

        private bool IsGroundContact(Vector3 normal)
        {
            return _takeoffLockTimer <= 0f &&
                   normal.y >= _groundNormalMinY &&
                   (_rb.rotation * Vector3.up).y > 0.5f;
        }

        private void Land(Vector3 normal)
        {
            _groundedTimer = GroundedGraceTime;
            _groundNormal = normal;

            // Yere doğru olan sekme bileşenini sil.
            float into = Vector3.Dot(_bounceVelocity, normal);
            if (into < 0f) _bounceVelocity -= normal * into;
        }

        private void SpinPropeller(float dt)
        {
            if (_propeller == null) return;

            float rpm = _propellerIdleRpm + _currentSpeed * _propellerRpmPerSpeed;
            _propeller.Rotate(_propellerAxis, rpm * 6f * dt, Space.Self); // rpm * 360 / 60
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (_isDestroyed || collision.contactCount == 0) return;

            ContactPoint contact = collision.GetContact(0);
            Vector3 normal = GetNormalTowardsSelf(contact);
            if (TryShatterBreakable(collision.collider, contact.point, normal)) return;
            float impactSpeed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, normal));

            // Yumuşak yere temas = hasarsız iniş (zemin, masa üstü, raf).
            if (IsGroundContact(normal) && impactSpeed <= _maxLandingImpact)
            {
                Land(normal);
                return;
            }

            Quaternion rotation = _rb.rotation;
            Vector3 forward = rotation * Vector3.forward;
            float headOn = Mathf.Clamp01(-Vector3.Dot(forward, normal));

            // Burnu yüzeyden uzaklaştır (sekme).
            Vector3 reflected = Vector3.Reflect(forward, normal);
            Vector3 newForward = Vector3.Slerp(forward, reflected, _deflectAmount * headOn);
            if (newForward.sqrMagnitude > 0.0001f)
            {
                _rb.rotation = Quaternion.LookRotation(newForward, rotation * Vector3.up);
            }

            _bounceVelocity = normal * (_bounceStrength + impactSpeed * 0.3f);
            _currentSpeed *= Mathf.Lerp(1f, _speedKeptOnHit, headOn);

            EmitSparks(contact.point, normal, _sparksPerHit);
            Impacted?.Invoke(contact.point, Mathf.Clamp01(impactSpeed / _boostSpeed));

            if (_invulnerableTimer <= 0f && impactSpeed > _damageThresholdSpeed)
            {
                _invulnerableTimer = _invulnerabilityTime;
                float damage = Mathf.Min(_maxDamagePerHit, (impactSpeed - _damageThresholdSpeed) * _damagePerImpactSpeed);
                ApplyDamage(damage);
            }
        }

        private void OnCollisionStay(Collision collision)
        {
            if (_isDestroyed || collision.contactCount == 0) return;

            ContactPoint contact = collision.GetContact(0);
            Vector3 normal = GetNormalTowardsSelf(contact);
            if (TryShatterBreakable(collision.collider, contact.point, normal)) return;

            // Yerde duruyor/taksi yapıyorsa sürtünme hasarı yok.
            if (IsGroundContact(normal))
            {
                Land(normal);
                return;
            }

            // Sürtünme: yüzeyden yavaşça it, küçük hasar ve seyrek kıvılcım.
            _bounceVelocity += normal * (_scrapePushStrength * Time.fixedDeltaTime);
            ApplyDamage(_scrapeDamagePerSecond * Time.fixedDeltaTime);

            if (_scrapeSparkTimer <= 0f)
            {
                _scrapeSparkTimer = _scrapeSparkInterval;
                EmitSparks(contact.point, normal, _sparksPerScrape);
            }
        }

        /// <summary>
        /// Gövde kırılabilir bir eşyaya (vazo, tabak, kase, kupa…) çarptı: eşya kırılır, ödül fırlar; uçak sekmez ve hasar almaz.
        /// Sözlük araması (DamageableRegistry), GetComponent/GC yok.
        /// </summary>
        private bool TryShatterBreakable(Collider other, Vector3 point, Vector3 normal)
        {
            if (!DamageableRegistry.TryGet(other, out IDamageable damageable) || !(damageable is BreakableProp prop)) return false;
            prop.Shatter(point, -normal);
            Impacted?.Invoke(point, 0.15f);   // hafif kamera sarsıntısı
            return true;
        }

        private Vector3 GetNormalTowardsSelf(in ContactPoint contact)
        {
            Vector3 normal = contact.normal;
            if (Vector3.Dot(normal, _rb.position - contact.point) < 0f) normal = -normal;
            return normal;
        }

        private void EmitSparks(Vector3 point, Vector3 normal, int count)
        {
            if (_sparkEffect == null || count <= 0) return;

            _sparkEffect.transform.SetPositionAndRotation(point, Quaternion.LookRotation(normal));
            _sparkEffect.Emit(count);
        }

        private void Die()
        {
            if (_isDestroyed) return;

            _isDestroyed = true;
            IsBoosting = false;
            IsBraking = false;
            _rb.constraints = RigidbodyConstraints.None;
            _rb.useGravity = true;
            _respawnTimer = _respawnDelay;

            CombatFx.PlayExplosion(_rb.position, 1.4f, _deathDebrisColor, 16);
            Destroyed?.Invoke();
        }
    }
}
