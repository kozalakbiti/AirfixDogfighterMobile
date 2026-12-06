using System;
using AirfixDogfighter.AI;
using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// 5 seviyeli teknoloji sistemi (yeni dosya açmamak için silah sistemiyle aynı dosyada; MonoBehaviour değil).
    /// Görev Seviye 1 ile başlar (MissionManager.Awake → ResetForMission). Kırılan eşyalardan çıkan Teknoloji Yıldızı /
    /// Amblem'ler toplanır: 1→2: 10, 2→3: 10, 3→4: 10, 4→5: 11 yıldız. Seviye; makineli tüfek hasarı ve atış hızını,
    /// namlu sayısını (Seviye 3–4 çift, 5 üçlü iz) ve roket hasarı / patlama yarıçapını kademeli artırır.
    /// Olaylar yalnızca yıldız toplanınca tetiklenir (her kare değil).
    /// </summary>
    public static class TechLevelManager
    {
        public const int MaxLevel = 5;

        private static readonly int[] StarsToNext = { 10, 10, 10, 11 };
        private static readonly float[] GunDamage = { 1f, 1.25f, 1.5f, 1.8f, 2.2f };
        private static readonly float[] GunRate = { 1f, 1.1f, 1.2f, 1.3f, 1.4f };
        private static readonly int[] GunBarrels = { 1, 1, 2, 2, 3 };
        private static readonly float[] RocketDamage = { 1f, 1.2f, 1.45f, 1.7f, 2f };
        private static readonly float[] RocketRadius = { 1f, 1.1f, 1.2f, 1.35f, 1.5f };

        /// <summary>Seviye veya yıldız sayısı değiştiğinde (HUD).</summary>
        public static event Action Changed;
        /// <summary>Seviye atlandığında: yeni seviye (bildirim + ses).</summary>
        public static event Action<int> LevelUp;

        public static int Level { get; private set; } = 1;
        /// <summary>Mevcut seviyede toplanan yıldız (sonraki seviyeye ilerleme).</summary>
        public static int Stars { get; private set; }
        public static bool IsMax => Level >= MaxLevel;
        /// <summary>Sonraki seviye için gereken yıldız (son seviyede 0).</summary>
        public static int StarsRequired => IsMax ? 0 : StarsToNext[Level - 1];
        public static float Progress01 => IsMax ? 1f : (float)Stars / StarsRequired;

        public static float GunDamageMultiplier => GunDamage[Level - 1];
        public static float GunRateMultiplier => GunRate[Level - 1];
        public static int Barrels => GunBarrels[Level - 1];
        public static float RocketDamageMultiplier => RocketDamage[Level - 1];
        public static float RocketRadiusMultiplier => RocketRadius[Level - 1];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Level = 1;
            Stars = 0;
            Changed = null;
            LevelUp = null;
        }

        /// <summary>Görev başında (ve Tekrar Oyna'da) Seviye 1, 0 yıldız.</summary>
        public static void ResetForMission()
        {
            Level = 1;
            Stars = 0;
            Changed?.Invoke();
        }

        /// <summary>Bir Teknoloji Yıldızı / Amblem toplandı. Gereken sayıya ulaşılınca seviye atlanır.</summary>
        public static void AddStar()
        {
            if (IsMax) return;
            Stars++;
            if (Stars >= StarsRequired)
            {
                Stars -= StarsRequired;
                Level++;
                if (IsMax) Stars = 0;
                LevelUp?.Invoke(Level);
            }
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Uçak silah sistemi.
    /// Birincil: izli mermili makineli tüfek (raycast tabanlı, havuzlanmış görseller, GC yok). Sınırlı cephane: en fazla 300,
    /// başlangıç 250; her atış (seviye 3+ çoklu namlu dahil tek tetik) 1 mermi harcar, 0'da ateş etmez ve boş tetik tıklar.
    /// İkincil: cooldown'lu, hafif güdümlü, alan hasarlı mini roket. Sınırlı: en fazla 8, başlangıç 6.
    /// Cephane Paketi (kırılan eşyadan): +80 mermi, +3 roket.
    /// Girişler: Sol tık / F / Sol Ctrl = ateş, Sağ tık / R = roket, Gamepad RB / LB, mobil UI (SetMobileFire / RequestRocket).
    /// Auto-aim ve roket kilidi TargetRegistry'deki tüm hedeflerde çalışır (balon, kule, düşman uçağı, tank, asker).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class WeaponSystem : MonoBehaviour
    {
        private const int RaycastBufferSize = 8;
        private const int IgnoreRaycastMask = 1 << 2;   // ödül kutuları/yıldızlar: mermi ve roketleri durdurmaz
        private const int OverlapBufferSize = 32;
        private const int MaxShotsPerFrame = 3;

        [Header("Namlular")]
        [Tooltip("Boşsa kanat uçlarında otomatik iki namlu oluşturulur.")]
        [SerializeField] private Transform[] _muzzles;
        [SerializeField] private Transform _rocketLauncher;

        [Header("Makineli Tüfek")]
        [SerializeField] private float _fireRate = 14f;
        [SerializeField] private float _bulletSpeed = 160f;
        [SerializeField] private float _bulletLifetime = 1.1f;
        [SerializeField] private float _bulletDamage = 6f;
        [SerializeField] private float _spreadAngle = 0.6f;
        [SerializeField] private int _bulletPoolSize = 64;
        [SerializeField] private float _tracerLength = 2.2f;
        [SerializeField] private float _tracerWidth = 0.12f;
        [SerializeField] private Material _tracerMaterial;

        // Alan adları bilerek yeni (eski _assistConeAngle = 12 / _assistRange = 150 / _bulletMagnetism = 75 sahnede kayıtlıydı):
        // sadeleştirilmiş değerler geçerli olur.
        [Header("Tetikte Kilit (yalnızca ATEŞ / ROKET basılıyken)")]
        [Tooltip("Tetik basılıyken nişangah ekseninden bu açı içindeki en yakın hedefe kilitlenilir (uçak, tank, uçaksavar, gemi öncelikli).")]
        [SerializeField, Range(0f, 20f)] private float _lockConeAngle = 6f;
        [SerializeField] private float _lockRange = 110f;
        [Tooltip("Kilit korunurken koni bu oranla genişler (kenarda titreşmesin).")]
        [SerializeField, Range(1f, 2f)] private float _lockKeepFactor = 1.25f;
        [Tooltip("Ateşte namlu yönü kilitli hedefe doğru koni açısının bu oranı kadar bükülür (0–1).")]
        [SerializeField, Range(0f, 1f)] private float _assistBendStrength = 0.9f;
        [Tooltip("Soft Bullet Magnetism: mermi uçarken kilitli hedefe en fazla bu hızla (derece/sn) yumuşakça döner.")]
        [SerializeField] private float _bulletMagnetTurnRate = 35f;
        [Tooltip("Mermi çarpışma yarıçapı (SphereCast): hedefe çok yakın geçen atışlar da isabet sayılır.")]
        [SerializeField] private float _bulletHitRadius = 0.45f;
        [Tooltip("Roket çarpışma yarıçapı (SphereCast).")]
        [SerializeField] private float _rocketHitRadius = 0.8f;

        [Header("Roket")]
        [SerializeField] private float _rocketCooldown = 4f;
        [SerializeField] private float _rocketSpeed = 55f;
        [SerializeField] private float _rocketLifetime = 4f;
        [SerializeField] private float _rocketDamage = 60f;
        [SerializeField] private float _rocketBlastRadius = 7f;
        [Tooltip("Kilitlenen hedefe güdüm dönüş hızı (derece/sn).")]
        [SerializeField] private float _rocketTurnRate = 70f;
        [SerializeField] private int _rocketPoolSize = 4;
        [SerializeField] private Material _rocketBodyMaterial;
        [SerializeField] private Material _rocketTrailMaterial;
        [SerializeField] private Color _rocketExplosionColor = new Color(0.25f, 0.25f, 0.25f);

        [Header("Power-Up")]
        [Tooltip("Süper makineli tüfek etkinken ateş hızı ve mermi hasarı çarpanı.")]
        [SerializeField] private float _superGunMultiplier = 2f;
        [Tooltip("Hızlı roket paketi etkinken roket bekleme süresi (sn).")]
        [SerializeField] private float _rapidRocketCooldown = 0.3f;

        [Header("Cephane")]
        [SerializeField] private int _maxAmmo = 300;
        [SerializeField] private int _startAmmo = 250;
        [SerializeField] private int _maxRockets = 8;
        [SerializeField] private int _startRockets = 6;
        [Tooltip("Mermi bitmişken tetik basılı tutulursa boş tetik sesinin aralığı (sn).")]
        [SerializeField] private float _dryFireInterval = 0.28f;

        [Header("Çarpışma")]
        [SerializeField] private LayerMask _hitMask = ~0;

        private struct Bullet
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Life;
            public Transform Visual;
            public ITargetable Target;   // ateş anındaki kilit (mıknatıslanma)
        }

        private struct Rocket
        {
            public Vector3 Position;
            public Vector3 Direction;
            public float Life;
            public ITargetable Target;
            public Transform Visual;
            public TrailRenderer Trail;
        }

        private Rigidbody _rb;
        private AircraftController _aircraft;
        private Transform _transform;
        private Transform _poolRoot;

        private Bullet[] _bullets;
        private int _activeBullets;
        private Rocket[] _rockets;
        private int _activeRockets;

        private readonly RaycastHit[] _raycastHits = new RaycastHit[RaycastBufferSize];
        private readonly Collider[] _overlapHits = new Collider[OverlapBufferSize];
        private readonly IDamageable[] _damagedThisBlast = new IDamageable[OverlapBufferSize];

        private bool _mobileFire;
        private bool _mobileRocketRequested;
        private bool _mobileRocketHeld;
        private bool _mouseFireLatched;
        private bool _fireHeld;
        private bool _rocketHeld;
        private bool _rocketRequested;

        private float _fireTimer;
        private float _rocketCooldownTimer;
        private int _muzzleIndex;
        private float _superGunTimer;
        private float _rapidRocketTimer;
        private int _ammo;
        private int _rocketsLeft;
        private float _dryFireTimer;
        private System.Action _onRespawned;

        /// <summary>Her makineli tüfek mermisi çıktığında (ses için).</summary>
        public event System.Action BulletFired;
        /// <summary>Her roket fırlatıldığında (ses için).</summary>
        public event System.Action RocketFired;
        /// <summary>Mermi/roket bitmişken tetiğe basıldı (boş tetik "tık" sesi).</summary>
        public event System.Action DryFired;

        public int Ammo => _ammo;
        public int MaxAmmo => _maxAmmo;
        public int Rockets => _rocketsLeft;
        public int MaxRockets => _maxRockets;

        /// <summary>Cephane Paketi: makineli tüfeğe mermi, rampaya roket ekler (kapasiteyle sınırlı).</summary>
        public void AddAmmo(int bullets, int rockets)
        {
            _ammo = Mathf.Clamp(_ammo + bullets, 0, _maxAmmo);
            _rocketsLeft = Mathf.Clamp(_rocketsLeft + rockets, 0, _maxRockets);
        }

        public float SuperGunRemaining => _superGunTimer;
        public float RapidRocketRemaining => _rapidRocketTimer;

        /// <summary>Kırmızı kutu: süre boyunca ateş hızı ve hasar ×_superGunMultiplier.</summary>
        public void ApplySuperGun(float duration)
        {
            _superGunTimer = Mathf.Max(_superGunTimer, duration);
        }

        /// <summary>Sarı kutu: roket beklemesini sıfırlar, süre boyunca hızlı (neredeyse beklemesiz) roket.</summary>
        public void ApplyRapidRockets(float duration)
        {
            _rapidRocketTimer = Mathf.Max(_rapidRocketTimer, duration);
            _rocketCooldownTimer = 0f;
        }

        /// <summary>Tetik (ATEŞ / ROKET) basılıyken kilitlenilen tek hedef — tetik bırakılınca veya hedef yokken null.</summary>
        public ITargetable AimTarget { get; private set; }
        public bool HasAimTarget => AimTarget != null;
        public bool IsFiring => _fireHeld;
        public bool IsRocketReady => _rocketCooldownTimer <= 0f && _rocketsLeft > 0;
        /// <summary>1 = roket yeni atıldı, 0 = hazır.</summary>
        public float RocketCooldown01 => _rocketCooldown > 0f ? Mathf.Clamp01(_rocketCooldownTimer / _rocketCooldown) : 0f;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _aircraft = GetComponent<AircraftController>();
            _transform = transform;

            EnsureMuzzles();

            _poolRoot = new GameObject(name + "_WeaponPool").transform;
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

            if (_tracerMaterial == null) _tracerMaterial = CreateFallbackMaterial("Universal Render Pipeline/Unlit", new Color(1f, 0.75f, 0.2f));
            if (_rocketBodyMaterial == null) _rocketBodyMaterial = CreateFallbackMaterial("Universal Render Pipeline/Lit", new Color(0.85f, 0.85f, 0.8f));
            if (_rocketTrailMaterial == null) _rocketTrailMaterial = CreateFallbackMaterial("Universal Render Pipeline/Particles/Unlit", new Color(1f, 0.85f, 0.6f));

            BuildBulletPool(cube);
            BuildRocketPool(cube);

            _maxAmmo = Mathf.Max(1, _maxAmmo);
            _ammo = Mathf.Clamp(_startAmmo, 0, _maxAmmo);
            _maxRockets = Mathf.Max(1, _maxRockets);
            _rocketsLeft = Mathf.Clamp(_startRockets, 0, _maxRockets);
            _onRespawned = OnRespawned;
        }

        private void OnEnable()
        {
            if (_aircraft != null) _aircraft.Respawned += _onRespawned;
        }

        private void OnDisable()
        {
            if (_aircraft != null) _aircraft.Respawned -= _onRespawned;
        }

        /// <summary>Yeniden doğuşta en az başlangıç cephanesi (fazlası korunur).</summary>
        private void OnRespawned()
        {
            _ammo = Mathf.Max(_ammo, Mathf.Min(_startAmmo, _maxAmmo));
            _rocketsLeft = Mathf.Max(_rocketsLeft, Mathf.Min(_startRockets, _maxRockets));
        }

        private void OnDestroy()
        {
            if (_poolRoot != null) Destroy(_poolRoot.gameObject);
        }

        // ---------------------------------------------------------------- Dış API (mobil UI)

        public void SetMobileFire(bool firing)
        {
            _mobileFire = firing;
        }

        public void RequestRocket()
        {
            _mobileRocketRequested = true;
        }

        /// <summary>Mobil ROKET butonu basılı mı (kilit yalnızca basılıyken tutulur).</summary>
        public void SetMobileRocketHeld(bool held)
        {
            _mobileRocketHeld = held;
        }

        // ---------------------------------------------------------------- Döngü

        private void Update()
        {
            float dt = Time.deltaTime;
            bool canFire = _aircraft == null || !_aircraft.IsDestroyed;

            ReadInput();
            // Kilit yalnızca tetik basılıyken: bırakıldığı karede düşer, ekran temiz kalır
            AimTarget = (_fireHeld || _rocketHeld || _rocketRequested) && canFire ? UpdateLock() : null;

            if (_rocketCooldownTimer > 0f) _rocketCooldownTimer -= dt;
            if (_superGunTimer > 0f) _superGunTimer -= dt;
            if (_rapidRocketTimer > 0f) _rapidRocketTimer -= dt;

            if (_dryFireTimer > 0f) _dryFireTimer -= dt;

            if (_fireHeld && canFire && _ammo > 0)
            {
                _fireTimer -= dt;
                int shots = 0;
                float rate = (_superGunTimer > 0f ? _fireRate * _superGunMultiplier : _fireRate) * TechLevelManager.GunRateMultiplier;
                float interval = 1f / Mathf.Max(0.1f, rate);
                while (_fireTimer <= 0f && shots < MaxShotsPerFrame && _ammo > 0)
                {
                    FireVolley();
                    _ammo--;   // tek tetik = 1 mermi (seviye 3+ çoklu namlu cezalandırılmaz)
                    _fireTimer += interval;
                    shots++;
                }
                if (_fireTimer < 0f) _fireTimer = 0f;
            }
            else
            {
                // Bırakılmışken bekleme birikmesin; ilk basışta anında ateş et.
                _fireTimer = Mathf.Max(0f, _fireTimer - dt);
                if (_fireHeld && canFire && _ammo <= 0) DryFire();
            }

            if (_rocketRequested && canFire)
            {
                if (IsRocketReady) FireRocket();
                else if (_rocketsLeft <= 0) DryFire();
            }
            _rocketRequested = false;

            SimulateBullets(dt);
            SimulateRockets(dt);
        }

        private void ReadInput()
        {
            bool fire = _mobileFire;
            bool rocket = _mobileRocketRequested;
            bool rocketHeld = _mobileRocketHeld;
            _mobileRocketRequested = false;

#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                // Makineli tüfek: Space (F yedek); Roket: E (R yedek). Ctrl gaz azaltmadır (MobileFlightHUD).
                fire |= kb.spaceKey.isPressed || kb.fKey.isPressed;
                rocket |= kb.eKey.wasPressedThisFrame || kb.rKey.wasPressedThisFrame;
                rocketHeld |= kb.eKey.isPressed || kb.rKey.isPressed;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                // UI butonlarına/joystick'e tıklamak ateş etmesin.
                if (mouse.leftButton.wasPressedThisFrame) _mouseFireLatched = !IsPointerOverUI();
                if (!mouse.leftButton.isPressed) _mouseFireLatched = false;
                fire |= _mouseFireLatched;

                if (mouse.rightButton.wasPressedThisFrame && !IsPointerOverUI()) rocket = true;
                rocketHeld |= mouse.rightButton.isPressed && !IsPointerOverUI();
            }

            Gamepad pad = Gamepad.current;
            if (pad != null)
            {
                fire |= pad.rightShoulder.isPressed;
                rocket |= pad.leftShoulder.wasPressedThisFrame;
                rocketHeld |= pad.leftShoulder.isPressed;
            }
#endif

            _fireHeld = fire;
            _rocketHeld = rocketHeld;
            _rocketRequested |= rocket;
        }

        /// <summary>Boş tetik: basılı tutulursa _dryFireInterval aralıkla "tık".</summary>
        private void DryFire()
        {
            if (_dryFireTimer > 0f) return;
            _dryFireTimer = _dryFireInterval;
            DryFired?.Invoke();
        }

        private static bool IsPointerOverUI()
        {
            EventSystem eventSystem = EventSystem.current;
            return eventSystem != null && eventSystem.IsPointerOverGameObject();
        }

        // ---------------------------------------------------------------- Makineli tüfek

        /// <summary>
        /// Teknoloji seviyesine göre bir atış: Seviye 1–2 tek namlu (sırayla sol/sağ), 3–4 iki namludan aynı anda (çift iz),
        /// 5'te ek olarak burun hattından üçüncü iz.
        /// </summary>
        private void FireVolley()
        {
            int barrels = TechLevelManager.Barrels;
            if (barrels <= 1 || _muzzles.Length < 2)
            {
                Transform muzzle = _muzzles[_muzzleIndex];
                _muzzleIndex = (_muzzleIndex + 1) % _muzzles.Length;
                FireBullet(muzzle.position);
                return;
            }

            Vector3 left = _muzzles[0].position, right = _muzzles[1].position;
            FireBullet(left);
            FireBullet(right);
            if (barrels >= 3) FireBullet((left + right) * 0.5f + _transform.forward * 0.4f);
        }

        private void FireBullet(Vector3 origin)
        {
            if (_activeBullets >= _bullets.Length) return;

            Vector3 direction = _transform.forward;

            // Soft auto-aim: en fazla koni açısı × güç kadar hedefin önleme noktasına doğru bük.
            if (AimTarget != null)
            {
                Vector3 toTarget = GetLeadPoint(AimTarget, origin, _bulletSpeed) - origin;
                if (toTarget.sqrMagnitude > 0.01f)
                {
                    direction = Vector3.RotateTowards(direction, toTarget.normalized, _lockConeAngle * _assistBendStrength * Mathf.Deg2Rad, 0f);
                }
            }

            if (_spreadAngle > 0f)
            {
                Vector2 spread = Random.insideUnitCircle * _spreadAngle;
                direction = Quaternion.AngleAxis(spread.x, _transform.up) * Quaternion.AngleAxis(spread.y, _transform.right) * direction;
            }

            float inheritedSpeed = _aircraft != null ? _aircraft.CurrentSpeed : 0f;

            ref Bullet bullet = ref _bullets[_activeBullets];
            bullet.Position = origin;
            bullet.Velocity = direction * (_bulletSpeed + inheritedSpeed);
            bullet.Life = _bulletLifetime;
            bullet.Target = AimTarget;
            UpdateTracer(bullet.Visual, origin, direction);
            bullet.Visual.gameObject.SetActive(true);
            _activeBullets++;
            BulletFired?.Invoke();
        }

        private void SimulateBullets(float dt)
        {
            for (int i = _activeBullets - 1; i >= 0; i--)
            {
                ref Bullet bullet = ref _bullets[i];
                bullet.Life -= dt;

                // Soft Bullet Magnetism: kilitli hedef hâlâ önündeyse (arkada kalmadıysa) hız yönü yumuşakça ona döner
                if (bullet.Target != null)
                {
                    if (!TargetRegistry.IsValid(bullet.Target)) bullet.Target = null;
                    else
                    {
                        Vector3 toTarget = bullet.Target.AimPoint - bullet.Position;
                        float speed = bullet.Velocity.magnitude;
                        if (speed > 0.01f && Vector3.Dot(toTarget, bullet.Velocity) > 0f)
                        {
                            Vector3 dir = Vector3.RotateTowards(bullet.Velocity / speed, toTarget.normalized, _bulletMagnetTurnRate * Mathf.Deg2Rad * dt, 0f);
                            bullet.Velocity = dir * speed;
                        }
                        else bullet.Target = null;   // hedefi geçti: düz devam
                    }
                }

                Vector3 step = bullet.Velocity * dt;
                float distance = step.magnitude;
                if (distance <= 0f) continue;
                Vector3 direction = step / distance;

                if (TryCast(bullet.Position, direction, distance, _bulletHitRadius, out RaycastHit hit))
                {
                    OnBulletHit(hit);
                    DeactivateBullet(i);
                    continue;
                }

                bullet.Position += step;
                if (bullet.Life <= 0f)
                {
                    DeactivateBullet(i);
                    continue;
                }

                UpdateTracer(bullet.Visual, bullet.Position, direction);
            }
        }

        private void OnBulletHit(in RaycastHit hit)
        {
            if (DamageableRegistry.TryGet(hit.collider, out IDamageable damageable))
            {
                float damage = (_superGunTimer > 0f ? _bulletDamage * _superGunMultiplier : _bulletDamage) * TechLevelManager.GunDamageMultiplier;
                damageable.TakeDamage(damage, hit.point, hit.normal);
            }
            else
            {
                CombatFx.PlaySparks(hit.point, hit.normal, 5);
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

        private void UpdateTracer(Transform visual, Vector3 headPosition, Vector3 direction)
        {
            // İz, merminin arkasına doğru uzanır.
            visual.SetPositionAndRotation(headPosition - direction * (_tracerLength * 0.5f), Quaternion.LookRotation(direction));
        }

        // ---------------------------------------------------------------- Roket

        private void FireRocket()
        {
            if (_activeRockets >= _rockets.Length) return;

            _rocketCooldownTimer = _rapidRocketTimer > 0f ? Mathf.Min(_rapidRocketCooldown, _rocketCooldown) : _rocketCooldown;
            _rocketsLeft--;

            Vector3 origin = _rocketLauncher != null ? _rocketLauncher.position : _transform.TransformPoint(0f, -0.35f, 0.8f);
            Vector3 direction = _transform.forward;

            ref Rocket rocket = ref _rockets[_activeRockets];
            rocket.Position = origin;
            rocket.Direction = direction;
            rocket.Life = _rocketLifetime;
            rocket.Target = AimTarget;   // roket tuşuna basıldığı andaki kilit (dar koni); kilit yoksa düz uçar

            rocket.Visual.SetPositionAndRotation(origin, Quaternion.LookRotation(direction));
            rocket.Visual.gameObject.SetActive(true);
            rocket.Trail.Clear();
            rocket.Trail.emitting = true;
            _activeRockets++;
            RocketFired?.Invoke();
        }

        private void SimulateRockets(float dt)
        {
            float speedBonus = _aircraft != null ? _aircraft.CurrentSpeed : 0f;

            for (int i = _activeRockets - 1; i >= 0; i--)
            {
                ref Rocket rocket = ref _rockets[i];
                rocket.Life -= dt;

                if (rocket.Target != null && !TargetRegistry.IsValid(rocket.Target)) rocket.Target = null;

                if (rocket.Target != null)
                {
                    Vector3 toTarget = GetLeadPoint(rocket.Target, rocket.Position, _rocketSpeed + speedBonus) - rocket.Position;
                    if (toTarget.sqrMagnitude > 0.01f)
                    {
                        rocket.Direction = Vector3.RotateTowards(rocket.Direction, toTarget.normalized, _rocketTurnRate * Mathf.Deg2Rad * dt, 0f);
                    }
                }

                float distance = (_rocketSpeed + speedBonus) * dt;
                if (TryCast(rocket.Position, rocket.Direction, distance, _rocketHitRadius, out RaycastHit hit))
                {
                    Explode(hit.point, hit.normal);
                    DeactivateRocket(i);
                    continue;
                }

                rocket.Position += rocket.Direction * distance;
                if (rocket.Life <= 0f)
                {
                    Explode(rocket.Position, -rocket.Direction);
                    DeactivateRocket(i);
                    continue;
                }

                rocket.Visual.SetPositionAndRotation(rocket.Position, Quaternion.LookRotation(rocket.Direction));
            }
        }

        private void Explode(Vector3 point, Vector3 normal)
        {
            // Teknoloji seviyesi: hasar ve patlama yarıçapı (görsel boyut da yarıçapla büyür)
            float radiusMul = TechLevelManager.RocketRadiusMultiplier;
            float blastRadius = _rocketBlastRadius * radiusMul;
            float rocketDamage = _rocketDamage * TechLevelManager.RocketDamageMultiplier;
            CombatFx.PlayExplosion(point, 1.3f * radiusMul, _rocketExplosionColor, 6);

            int count = Physics.OverlapSphereNonAlloc(point, blastRadius, _overlapHits, (_hitMask | BreakableProp.HitLayers) & ~IgnoreRaycastMask, QueryTriggerInteraction.Ignore);
            int damagedCount = 0;

            for (int i = 0; i < count; i++)
            {
                Collider collider = _overlapHits[i];
                if (collider.attachedRigidbody == _rb) continue;
                if (!DamageableRegistry.TryGet(collider, out IDamageable damageable) || !damageable.IsAlive) continue;
                if (AlreadyDamaged(damageable, damagedCount)) continue;

                _damagedThisBlast[damagedCount++] = damageable;

                Vector3 closest = collider.bounds.ClosestPoint(point);
                float falloff = Mathf.Lerp(1f, 0.4f, Mathf.Clamp01(Vector3.Distance(point, closest) / blastRadius));
                Vector3 hitNormal = closest - point;
                damageable.TakeDamage(rocketDamage * falloff, closest, hitNormal.sqrMagnitude > 0.0001f ? -hitNormal.normalized : normal);
            }

            for (int i = 0; i < damagedCount; i++) _damagedThisBlast[i] = null;
            for (int i = 0; i < count; i++) _overlapHits[i] = null;
        }

        private bool AlreadyDamaged(IDamageable damageable, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (ReferenceEquals(_damagedThisBlast[i], damageable)) return true;
            }
            return false;
        }

        private void DeactivateRocket(int index)
        {
            int last = _activeRockets - 1;
            _rockets[index].Trail.emitting = false;
            _rockets[index].Visual.gameObject.SetActive(false);
            _rockets[index].Target = null;

            if (index != last)
            {
                Rocket temp = _rockets[index];
                _rockets[index] = _rockets[last];
                _rockets[last] = temp;
            }

            _activeRockets--;
        }

        // ---------------------------------------------------------------- Ortak

        /// <summary>
        /// Mermi / roket adımı: yarıçaplı SphereCastNonAlloc (yakın geçen atışlar da isabet sayılır). Başlangıçta zaten
        /// çakışan collider'lar (distance 0, point 0) — ör. kendi uçağı ya da duvara yapışık adım — sayılmaz; bunlar için
        /// ince ışın da denenir ki duvarın içinden geçme olmasın.
        /// </summary>
        private bool TryCast(Vector3 origin, Vector3 direction, float distance, float radius, out RaycastHit closestHit)
        {
            int mask = (_hitMask | BreakableProp.HitLayers) & ~IgnoreRaycastMask;
            int count = radius > 0f
                ? Physics.SphereCastNonAlloc(origin, radius, direction, _raycastHits, distance, mask, QueryTriggerInteraction.Ignore)
                : 0;
            if (Closest(count, true, out closestHit)) return true;

            count = Physics.RaycastNonAlloc(origin, direction, _raycastHits, distance, mask, QueryTriggerInteraction.Ignore);
            return Closest(count, false, out closestHit);
        }

        private bool Closest(int count, bool skipInitialOverlaps, out RaycastHit closestHit)
        {
            closestHit = default;
            float closestDistance = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _raycastHits[i];
                if (hit.collider.attachedRigidbody == _rb) continue; // kendi uçağını vurma
                if (skipInitialOverlaps && hit.distance <= 0f && hit.point == Vector3.zero) continue;
                if (hit.distance < closestDistance)
                {
                    closestDistance = hit.distance;
                    closestHit = hit;
                    found = true;
                }
            }

            return found;
        }

        /// <summary>Hedefin mermi uçuş süresi kadar ilerideki tahmini konumu (en fazla 1 sn).</summary>
        private static Vector3 GetLeadPoint(ITargetable target, Vector3 from, float projectileSpeed)
        {
            Vector3 aimPoint = target.AimPoint;
            float time = Mathf.Min(1f, Vector3.Distance(from, aimPoint) / Mathf.Max(1f, projectileSpeed));
            return aimPoint + target.Velocity * time;
        }

        /// <summary>Tüm hedef türleri (TargetRegistry) arasında nişan konisine en yakın olanı bulur.</summary>
        /// <summary>
        /// Tetik basılıyken çağrılır: mevcut kilit hâlâ geçerli ve (biraz genişletilmiş) koni + menzil içindeyse korunur,
        /// değilse yeniden aranır. Tek hedef; allocation yok.
        /// </summary>
        private ITargetable UpdateLock()
        {
            Vector3 origin = _transform.position, forward = _transform.forward;
            ITargetable current = AimTarget;
            if (current != null && TargetRegistry.IsValid(current) &&
                InCone(current, origin, forward, _lockConeAngle * _lockKeepFactor, _lockRange))
            {
                return current;
            }
            return FindLockTarget(origin, forward, _lockConeAngle, _lockRange);
        }

        private static bool InCone(ITargetable target, Vector3 origin, Vector3 forward, float maxAngle, float range)
        {
            Vector3 toTarget = target.AimPoint - origin;
            float distanceSqr = toTarget.sqrMagnitude;
            return distanceSqr <= range * range && distanceSqr >= 0.01f && Vector3.Angle(forward, toTarget) <= maxAngle;
        }

        /// <summary>
        /// Dar koni içindeki EN YAKIN hedef. Öncelik: düşman uçağı ve araçlar (tank, uçaksavar, gemi — ToyTankAI); bunlardan biri
        /// konideyse asker / yapı / kapı anahtarı seçilmez.
        /// </summary>
        private static ITargetable FindLockTarget(Vector3 origin, Vector3 forward, float maxAngle, float range)
        {
            if (maxAngle <= 0f) return null;

            var targets = TargetRegistry.Targets;
            ITargetable best = null;
            bool bestPriority = false;
            float bestDistanceSqr = float.MaxValue;
            float rangeSqr = range * range;

            for (int i = 0; i < targets.Count; i++)
            {
                ITargetable target = targets[i];
                if (!target.IsAlive) continue;
                Vector3 toTarget = target.AimPoint - origin;
                float distanceSqr = toTarget.sqrMagnitude;
                if (distanceSqr > rangeSqr || distanceSqr < 0.01f) continue;
                if (Vector3.Angle(forward, toTarget) > maxAngle) continue;

                bool priority = target is EnemyFighterAI || target is ToyTankAI;
                if (bestPriority && !priority) continue;
                if (priority == bestPriority && distanceSqr >= bestDistanceSqr) continue;

                best = target;
                bestPriority = priority;
                bestDistanceSqr = distanceSqr;
            }

            return best;
        }

        // ---------------------------------------------------------------- Kurulum

        private void EnsureMuzzles()
        {
            if (_muzzles != null && _muzzles.Length > 0)
            {
                bool allValid = true;
                for (int i = 0; i < _muzzles.Length; i++) allValid &= _muzzles[i] != null;
                if (allValid) return;
            }

            _muzzles = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                var muzzle = new GameObject(i == 0 ? "Muzzle_L" : "Muzzle_R").transform;
                muzzle.SetParent(_transform, false);
                muzzle.localPosition = new Vector3(i == 0 ? -1.2f : 1.2f, -0.05f, 0.7f);
                _muzzles[i] = muzzle;
            }
        }

        private void BuildBulletPool(Mesh cube)
        {
            // Seviye 5: üçlü namlu × 1.4 atış hızı (+ süper tüfek ×2) → havada ~130 iz olabilir
            _bullets = new Bullet[Mathf.Max(140, _bulletPoolSize)];
            for (int i = 0; i < _bullets.Length; i++)
            {
                Transform visual = CreateMeshObject("Tracer", cube, _tracerMaterial, _poolRoot);
                visual.localScale = new Vector3(_tracerWidth, _tracerWidth, _tracerLength);
                visual.gameObject.SetActive(false);
                _bullets[i].Visual = visual;
            }
        }

        private void BuildRocketPool(Mesh cube)
        {
            _rockets = new Rocket[Mathf.Max(1, _rocketPoolSize)];
            for (int i = 0; i < _rockets.Length; i++)
            {
                var root = new GameObject("Rocket").transform;
                root.SetParent(_poolRoot, false);

                Transform body = CreateMeshObject("Body", cube, _rocketBodyMaterial, root);
                body.localScale = new Vector3(0.2f, 0.2f, 0.9f);

                var trail = root.gameObject.AddComponent<TrailRenderer>();
                trail.sharedMaterial = _rocketTrailMaterial;
                trail.time = 0.45f;
                trail.minVertexDistance = 0.4f;
                trail.widthCurve = AnimationCurve.Linear(0f, 0.35f, 1f, 0f);
                trail.startColor = new Color(1f, 0.85f, 0.5f);
                trail.endColor = new Color(0.6f, 0.6f, 0.6f);
                trail.shadowCastingMode = ShadowCastingMode.Off;
                trail.receiveShadows = false;
                trail.emitting = false;

                root.gameObject.SetActive(false);
                _rockets[i].Visual = root;
                _rockets[i].Trail = trail;
            }
        }

        private static Transform CreateMeshObject(string objectName, Mesh mesh, Material material, Transform parent)
        {
            var go = new GameObject(objectName);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go.transform;
        }

        private static Material CreateFallbackMaterial(string shaderName, Color color)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) shader = Shader.Find("Sprites/Default");

            var material = new Material(shader) { name = "Weapon_Fallback" };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            return material;
        }
    }
}
