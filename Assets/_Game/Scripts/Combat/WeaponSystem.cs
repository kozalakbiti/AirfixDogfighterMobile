using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Uçak silah sistemi.
    /// Birincil: izli mermili makineli tüfek (raycast tabanlı, havuzlanmış görseller, GC yok).
    /// İkincil: cooldown'lu, hafif güdümlü, alan hasarlı mini roket.
    /// Girişler: Sol tık / F / Sol Ctrl = ateş, Sağ tık / R = roket, Gamepad RB / LB, mobil UI (SetMobileFire / RequestRocket).
    /// Auto-aim ve roket kilidi TargetRegistry'deki tüm hedeflerde çalışır (balon, kule, düşman uçağı, tank, asker).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class WeaponSystem : MonoBehaviour
    {
        private const int RaycastBufferSize = 8;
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

        [Header("Mobil Soft Auto-Aim")]
        [Tooltip("Nişangah ekseninden bu açı içindeki hedeflere mermiler hafifçe yönelir.")]
        [SerializeField, Range(0f, 15f)] private float _aimAssistAngle = 7f;
        [SerializeField] private float _aimAssistRange = 120f;

        [Header("Roket")]
        [SerializeField] private float _rocketCooldown = 4f;
        [SerializeField] private float _rocketSpeed = 55f;
        [SerializeField] private float _rocketLifetime = 4f;
        [SerializeField] private float _rocketDamage = 60f;
        [SerializeField] private float _rocketBlastRadius = 7f;
        [Tooltip("Kilitlenen hedefe güdüm dönüş hızı (derece/sn).")]
        [SerializeField] private float _rocketTurnRate = 70f;
        [SerializeField, Range(0f, 30f)] private float _rocketLockAngle = 15f;
        [SerializeField] private int _rocketPoolSize = 4;
        [SerializeField] private Material _rocketBodyMaterial;
        [SerializeField] private Material _rocketTrailMaterial;
        [SerializeField] private Color _rocketExplosionColor = new Color(0.25f, 0.25f, 0.25f);

        [Header("Power-Up")]
        [Tooltip("Süper makineli tüfek etkinken ateş hızı ve mermi hasarı çarpanı.")]
        [SerializeField] private float _superGunMultiplier = 2f;
        [Tooltip("Hızlı roket paketi etkinken roket bekleme süresi (sn).")]
        [SerializeField] private float _rapidRocketCooldown = 0.3f;

        [Header("Çarpışma")]
        [SerializeField] private LayerMask _hitMask = ~0;

        private struct Bullet
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Life;
            public Transform Visual;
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
        private bool _mouseFireLatched;
        private bool _fireHeld;
        private bool _rocketRequested;

        private float _fireTimer;
        private float _rocketCooldownTimer;
        private int _muzzleIndex;
        private float _superGunTimer;
        private float _rapidRocketTimer;

        /// <summary>Her makineli tüfek mermisi çıktığında (ses için).</summary>
        public event System.Action BulletFired;
        /// <summary>Her roket fırlatıldığında (ses için).</summary>
        public event System.Action RocketFired;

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

        /// <summary>Auto-aim'in o an yöneldiği hedef (balon, kule, uçak, tank, asker) — yoksa null.</summary>
        public ITargetable AimTarget { get; private set; }
        public bool HasAimTarget => AimTarget != null;
        public bool IsFiring => _fireHeld;
        public bool IsRocketReady => _rocketCooldownTimer <= 0f;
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

        // ---------------------------------------------------------------- Döngü

        private void Update()
        {
            float dt = Time.deltaTime;
            bool canFire = _aircraft == null || !_aircraft.IsDestroyed;

            ReadInput();
            AimTarget = FindTarget(_transform.position, _transform.forward, _aimAssistAngle, _aimAssistRange);

            if (_rocketCooldownTimer > 0f) _rocketCooldownTimer -= dt;
            if (_superGunTimer > 0f) _superGunTimer -= dt;
            if (_rapidRocketTimer > 0f) _rapidRocketTimer -= dt;

            if (_fireHeld && canFire)
            {
                _fireTimer -= dt;
                int shots = 0;
                float rate = _superGunTimer > 0f ? _fireRate * _superGunMultiplier : _fireRate;
                float interval = 1f / Mathf.Max(0.1f, rate);
                while (_fireTimer <= 0f && shots < MaxShotsPerFrame)
                {
                    FireBullet();
                    _fireTimer += interval;
                    shots++;
                }
                if (_fireTimer < 0f) _fireTimer = 0f;
            }
            else
            {
                // Bırakılmışken bekleme birikmesin; ilk basışta anında ateş et.
                _fireTimer = Mathf.Max(0f, _fireTimer - dt);
            }

            if (_rocketRequested && canFire && IsRocketReady) FireRocket();
            _rocketRequested = false;

            SimulateBullets(dt);
            SimulateRockets(dt);
        }

        private void ReadInput()
        {
            bool fire = _mobileFire;
            bool rocket = _mobileRocketRequested;
            _mobileRocketRequested = false;

#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                fire |= kb.fKey.isPressed || kb.leftCtrlKey.isPressed;
                rocket |= kb.rKey.wasPressedThisFrame;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                // UI butonlarına/joystick'e tıklamak ateş etmesin.
                if (mouse.leftButton.wasPressedThisFrame) _mouseFireLatched = !IsPointerOverUI();
                if (!mouse.leftButton.isPressed) _mouseFireLatched = false;
                fire |= _mouseFireLatched;

                if (mouse.rightButton.wasPressedThisFrame && !IsPointerOverUI()) rocket = true;
            }

            Gamepad pad = Gamepad.current;
            if (pad != null)
            {
                fire |= pad.rightShoulder.isPressed;
                rocket |= pad.leftShoulder.wasPressedThisFrame;
            }
#endif

            _fireHeld = fire;
            _rocketRequested |= rocket;
        }

        private static bool IsPointerOverUI()
        {
            EventSystem eventSystem = EventSystem.current;
            return eventSystem != null && eventSystem.IsPointerOverGameObject();
        }

        // ---------------------------------------------------------------- Makineli tüfek

        private void FireBullet()
        {
            if (_activeBullets >= _bullets.Length) return;

            Transform muzzle = _muzzles[_muzzleIndex];
            _muzzleIndex = (_muzzleIndex + 1) % _muzzles.Length;

            Vector3 origin = muzzle.position;
            Vector3 direction = _transform.forward;

            // Soft auto-aim: en fazla _aimAssistAngle kadar hedefe doğru bük.
            if (AimTarget != null)
            {
                Vector3 toTarget = GetLeadPoint(AimTarget, origin, _bulletSpeed) - origin;
                if (toTarget.sqrMagnitude > 0.01f)
                {
                    direction = Vector3.RotateTowards(direction, toTarget.normalized, _aimAssistAngle * Mathf.Deg2Rad, 0f);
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

                Vector3 step = bullet.Velocity * dt;
                float distance = step.magnitude;
                if (distance <= 0f) continue;
                Vector3 direction = step / distance;

                if (TryRaycast(bullet.Position, direction, distance, out RaycastHit hit))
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
                float damage = _superGunTimer > 0f ? _bulletDamage * _superGunMultiplier : _bulletDamage;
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

            Vector3 origin = _rocketLauncher != null ? _rocketLauncher.position : _transform.TransformPoint(0f, -0.35f, 0.8f);
            Vector3 direction = _transform.forward;

            ref Rocket rocket = ref _rockets[_activeRockets];
            rocket.Position = origin;
            rocket.Direction = direction;
            rocket.Life = _rocketLifetime;
            rocket.Target = FindTarget(origin, direction, _rocketLockAngle, _aimAssistRange * 1.5f);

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
                if (TryRaycast(rocket.Position, rocket.Direction, distance, out RaycastHit hit))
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
            CombatFx.PlayExplosion(point, 1.3f, _rocketExplosionColor, 6);

            int count = Physics.OverlapSphereNonAlloc(point, _rocketBlastRadius, _overlapHits, _hitMask, QueryTriggerInteraction.Ignore);
            int damagedCount = 0;

            for (int i = 0; i < count; i++)
            {
                Collider collider = _overlapHits[i];
                if (collider.attachedRigidbody == _rb) continue;
                if (!DamageableRegistry.TryGet(collider, out IDamageable damageable) || !damageable.IsAlive) continue;
                if (AlreadyDamaged(damageable, damagedCount)) continue;

                _damagedThisBlast[damagedCount++] = damageable;

                Vector3 closest = collider.bounds.ClosestPoint(point);
                float falloff = Mathf.Lerp(1f, 0.4f, Mathf.Clamp01(Vector3.Distance(point, closest) / _rocketBlastRadius));
                Vector3 hitNormal = closest - point;
                damageable.TakeDamage(_rocketDamage * falloff, closest, hitNormal.sqrMagnitude > 0.0001f ? -hitNormal.normalized : normal);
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

        private bool TryRaycast(Vector3 origin, Vector3 direction, float distance, out RaycastHit closestHit)
        {
            int count = Physics.RaycastNonAlloc(origin, direction, _raycastHits, distance, _hitMask, QueryTriggerInteraction.Ignore);

            closestHit = default;
            float closestDistance = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _raycastHits[i];
                if (hit.collider.attachedRigidbody == _rb) continue; // kendi uçağını vurma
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
        private static ITargetable FindTarget(Vector3 origin, Vector3 forward, float maxAngle, float range)
        {
            if (maxAngle <= 0f) return null;

            var targets = TargetRegistry.Targets;
            ITargetable best = null;
            float bestAngle = maxAngle;
            float rangeSqr = range * range;

            for (int i = 0; i < targets.Count; i++)
            {
                ITargetable target = targets[i];
                if (!target.IsAlive) continue;
                Vector3 toTarget = target.AimPoint - origin;
                float distanceSqr = toTarget.sqrMagnitude;
                if (distanceSqr > rangeSqr || distanceSqr < 0.01f) continue;

                float angle = Vector3.Angle(forward, toTarget);
                if (angle < bestAngle)
                {
                    bestAngle = angle;
                    best = target;
                }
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
            _bullets = new Bullet[Mathf.Max(1, _bulletPoolSize)];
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
