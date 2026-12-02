using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using UnityEngine;

namespace AirfixDogfighter.AI
{
    /// <summary>
    /// Düşman davranış kuralları. Peaceful (Serbest Uçuş): uçaklar yalnızca devriye uçar (takip / saldırı yok), yer birimleri
    /// (tank, asker, karargah, uçaksavar, gemi) yerinde sabit durur ve nişan almaz, hiçbir düşman mermisi oyuncuya hasar vermez;
    /// oyuncu yine de hepsini vurabilir (hedef talimi). MissionManager oyun moduna göre ayarlar; Hikaye modunda false.
    /// </summary>
    public static class EnemyRules
    {
        public static bool Peaceful { get; set; }

        /// <summary>
        /// Oyuncu bir düşman birimini vurdu (yalnızca oyuncu düşmana ateş eder). killed = bu vuruşla yok edildi, aircraft = uçak.
        /// Serbest Uçuş aranma seviyesi (WantedSystem) dinler.
        /// </summary>
        public static event System.Action<bool, bool> PlayerHitEnemy;

        /// <summary>Aranma: avcı uçakların (EnemyFighterAI hunting) oyuncuyu göremezken aradığı son bilinen konum.</summary>
        public static Vector3 HuntPoint { get; set; }
        /// <summary>Aranma: avcı uçakların uçabileceği tüm konak hacmi (oda devriye kutularının birleşimi).</summary>
        public static Bounds HuntBounds { get; set; }

        /// <summary>Katlar arası geçiş (merdiven boşluğu): avcı uçak hedefle farklı kattaysa önce kendi katındaki kapıya uçar.</summary>
        public static bool HasStairGate { get; private set; }
        public static Vector3 StairGateUpper { get; private set; }
        public static Vector3 StairGateLower { get; private set; }
        public static float FloorSplitY { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Peaceful = false;
            PlayerHitEnemy = null;
            HuntPoint = Vector3.zero;
            HuntBounds = default;
            HasStairGate = false;
        }

        public static void SetStairGate(Vector3 upper, Vector3 lower, float floorSplitY)
        {
            HasStairGate = true;
            StairGateUpper = upper;
            StairGateLower = lower;
            FloorSplitY = floorSplitY;
        }

        /// <summary>İki nokta aynı katta mı (merdiven kapısı tanımlı değilse hep true).</summary>
        public static bool SameFloor(Vector3 a, Vector3 b)
        {
            return !HasStairGate || (a.y > FloorSplitY) == (b.y > FloorSplitY);
        }

        public static void ReportPlayerHit(bool killed, bool aircraft)
        {
            PlayerHitEnemy?.Invoke(killed, aircraft);
        }
    }

    /// <summary>
    /// Yer birlikleri (tank, asker) için ortak temel: can, hasar, beyaz parlama, kayıt (Damageable/Target registry),
    /// skor, yeniden doğma, oyuncu referansları ve havuzlanmış silah.
    /// </summary>
    public abstract class EnemyUnitBase : MonoBehaviour, ITargetable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [Header("Hedef")]
        [Tooltip("Boşsa sahnedeki AircraftController bulunur.")]
        [SerializeField] private AircraftController _player;

        [Header("Can")]
        [SerializeField] private float _maxHealth = 40f;
        [SerializeField] private float _respawnDelay = 12f;
        [SerializeField] private int _scoreValue = 100;
        [SerializeField] private Color _debrisColor = new Color(0.3f, 0.35f, 0.2f);
        [SerializeField] private int _debrisCount = 12;
        [SerializeField] private float _explosionScale = 1f;
        [SerializeField] private Color _hitFlashColor = Color.white;

        [Header("Silah")]
        [SerializeField] protected float _fireRange = 55f;
        [SerializeField] protected float _bulletSpeed = 90f;
        [SerializeField] protected float _bulletDamage = 3f;
        [SerializeField] protected float _bulletLifetime = 1.2f;
        [SerializeField] protected float _spreadAngle = 2f;
        [SerializeField] private int _bulletPoolSize = 12;
        [SerializeField] private float _tracerLength = 1.6f;
        [SerializeField] private float _tracerWidth = 0.14f;
        [SerializeField] private Material _tracerMaterial;
        [SerializeField] private LayerMask _hitMask = ~0;

        protected Transform CachedTransform { get; private set; }
        protected AircraftController Player => _player;
        protected Transform PlayerTransform { get; private set; }
        protected Rigidbody PlayerBody { get; private set; }
        protected float Health { get; private set; }
        protected float MaxHealth => _maxHealth;

        private Renderer[] _renderers;
        private Collider[] _colliders;
        private MaterialPropertyBlock _flashBlock;
        private EnemyGun _gun;
        private Vector3 _localAimOffset;
        private Vector3 _spawnPosition;
        private Quaternion _spawnRotation;
        private float _flashTimer;
        private float _respawnTimer;
        private bool _alive = true;
        private bool _registered;

        public bool IsAlive => _alive;
        public Vector3 AimPoint => CachedTransform.TransformPoint(_localAimOffset);
        public virtual Vector3 Velocity => Vector3.zero;

        protected bool PlayerAvailable => _player != null && !_player.IsDestroyed;

        // ---------------------------------------------------------------- Yaşam döngüsü

        protected virtual void Awake()
        {
            CachedTransform = transform;
            _spawnPosition = CachedTransform.position;
            _spawnRotation = CachedTransform.rotation;

            if (_player == null) _player = FindAnyObjectByType<AircraftController>();
            if (_player != null)
            {
                PlayerTransform = _player.transform;
                PlayerBody = _player.GetComponent<Rigidbody>();
            }

            _renderers = GetComponentsInChildren<Renderer>(true);
            _colliders = GetComponentsInChildren<Collider>(true);
            _flashBlock = new MaterialPropertyBlock();
            Health = _maxHealth;
            _localAimOffset = CachedTransform.InverseTransformPoint(ComputeBoundsCenter());

            if (_tracerMaterial == null) _tracerMaterial = CreateFallbackMaterial();
            _gun = new EnemyGun(name, _bulletPoolSize, _tracerMaterial, _tracerLength, _tracerWidth, _colliders);
        }

        protected virtual void OnEnable()
        {
            if (_alive) Register();
        }

        protected virtual void OnDisable()
        {
            Unregister();
        }

        protected virtual void OnDestroy()
        {
            _gun?.Dispose();
        }

        protected virtual void Update()
        {
            float dt = Time.deltaTime;

            if (_flashTimer > 0f)
            {
                _flashTimer -= dt;
                if (_flashTimer <= 0f) SetFlash(false);
            }

            if (_alive)
            {
                if (!EnemyRules.Peaceful) TickAlive(dt);   // Serbest Uçuş: yerinde sabit, nişan / ateş yok
            }
            else
            {
                TickDead(dt);
                _respawnTimer -= dt;
                if (_respawnTimer <= 0f) Respawn();
            }

            _gun.Tick(dt, _hitMask, _player, PlayerBody, _bulletDamage);
        }

        protected abstract void TickAlive(float dt);
        protected virtual void TickDead(float dt) { }
        protected virtual void OnKilled() { }
        protected virtual void OnRespawned() { }

        // ---------------------------------------------------------------- Hasar

        public void TakeDamage(float amount, Vector3 point, Vector3 normal)
        {
            if (!_alive || amount <= 0f) return;

            Health -= amount;
            CombatFx.PlaySparks(point, normal, 6);

            if (Health <= 0f)
            {
                Kill();
                EnemyRules.ReportPlayerHit(true, false);
                return;
            }

            EnemyRules.ReportPlayerHit(false, false);
            _flashTimer = 0.07f;
            SetFlash(true);
        }

        private void Kill()
        {
            _alive = false;
            Health = 0f;
            _respawnTimer = _respawnDelay;
            SetFlash(false);
            Unregister();
            SetCollidersEnabled(false);

            CombatFx.PlayExplosion(AimPoint, _explosionScale, _debrisColor, _debrisCount);
            DogfightScore.AddScore(_scoreValue);
            OnKilled();
        }

        private void Respawn()
        {
            _alive = true;
            Health = _maxHealth;
            CachedTransform.SetPositionAndRotation(_spawnPosition, _spawnRotation);
            SetRenderersVisible(true);
            SetCollidersEnabled(true);
            Register();
            OnRespawned();
        }

        // ---------------------------------------------------------------- Alt sınıflar için yardımcılar

        /// <summary>Oyuncu menzilde ve uçuyorsa true; yön ve mesafe döner.</summary>
        protected bool TryGetPlayer(Vector3 from, float range, out Vector3 toPlayer, out float distance)
        {
            toPlayer = default;
            distance = 0f;
            if (!PlayerAvailable) return false;

            toPlayer = PlayerTransform.position - from;
            distance = toPlayer.magnitude;
            return distance <= range && distance > 0.01f;
        }

        /// <summary>Oyuncunun mermi uçuş süresi kadar ilerideki tahmini konumu.</summary>
        protected Vector3 GetLeadPoint(Vector3 from)
        {
            Vector3 position = PlayerTransform.position;
            Vector3 velocity = PlayerBody != null ? PlayerBody.linearVelocity : Vector3.zero;
            float time = Mathf.Min(1.2f, Vector3.Distance(from, position) / Mathf.Max(1f, _bulletSpeed));
            return position + velocity * time;
        }

        protected void Fire(Vector3 origin, Vector3 direction)
        {
            if (_spreadAngle > 0f)
            {
                Vector2 spread = Random.insideUnitCircle * _spreadAngle;
                Vector3 side = Vector3.Cross(direction, Vector3.up);
                if (side.sqrMagnitude < 0.0001f) side = Vector3.right;
                Vector3 up = Vector3.Cross(side, direction);
                direction = Quaternion.AngleAxis(spread.x, up) * Quaternion.AngleAxis(spread.y, side) * direction;
            }

            _gun.Fire(origin, direction, _bulletSpeed, _bulletLifetime);
        }

        protected void SetRenderersVisible(bool visible)
        {
            for (int i = 0; i < _renderers.Length; i++) _renderers[i].enabled = visible;
        }

        private void SetCollidersEnabled(bool enabled)
        {
            for (int i = 0; i < _colliders.Length; i++) _colliders[i].enabled = enabled;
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

        private void SetFlash(bool on)
        {
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer renderer = _renderers[i];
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

        private Vector3 ComputeBoundsCenter()
        {
            if (_colliders.Length == 0) return CachedTransform.position + Vector3.up;

            Bounds bounds = _colliders[0].bounds;
            for (int i = 1; i < _colliders.Length; i++) bounds.Encapsulate(_colliders[i].bounds);
            return bounds.center;
        }

        private static Material CreateFallbackMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var material = new Material(shader) { name = "EnemyUnit_Tracer_Fallback" };
            Color color = new Color(1f, 0.35f, 0.2f);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            return material;
        }
    }
}
