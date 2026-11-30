using System;
using System.Collections.Generic;
using UnityEngine;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Vurulabilir hedef (balon, maket kule vb.). İsabette kıvılcım + beyaz parlama verir,
    /// canı bitince patlama ve maket parçalarına dağılır. İsteğe bağlı süzülme/dönme ve yeniden doğma.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DestructibleTarget : MonoBehaviour, ITargetable
    {
        private static readonly List<DestructibleTarget> ActiveTargets = new List<DestructibleTarget>(32);
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        /// <summary>Hayatta olan tüm hedefler (auto-aim için). foreach yerine indeksle gezin.</summary>
        public static IReadOnlyList<DestructibleTarget> Active => ActiveTargets;

        /// <summary>Herhangi bir hedef yok edildiğinde (skor sistemi vb. için).</summary>
        public static event Action<DestructibleTarget> AnyDestroyed;

        [Header("Can")]
        [SerializeField] private float _maxHealth = 30f;
        [Tooltip("0 = yeniden doğmaz. >0 ise bu kadar saniye sonra yeniden belirir.")]
        [SerializeField] private float _respawnDelay;

        [Header("Efektler")]
        [SerializeField] private Color _debrisColor = new Color(0.9f, 0.2f, 0.15f);
        [SerializeField] private int _debrisCount = 16;
        [SerializeField] private float _explosionScale = 1f;
        [SerializeField] private int _hitSparkCount = 6;
        [SerializeField] private float _hitFlashTime = 0.07f;
        [SerializeField] private Color _hitFlashColor = Color.white;

        [Header("Hareket (opsiyonel)")]
        [SerializeField] private float _bobAmplitude;
        [SerializeField] private float _bobSpeed = 1f;
        [SerializeField] private float _spinSpeed;

        public event Action<DestructibleTarget> Destroyed;

        private Transform _transform;
        private Renderer[] _renderers;
        private Collider[] _colliders;
        private MaterialPropertyBlock _flashBlock;
        private Vector3 _basePosition;
        private Vector3 _aimOffset;
        private float _bobPhase;
        private float _health;
        private float _flashTimer;
        private float _respawnTimer;
        private bool _alive = true;
        private bool _registered;

        public bool IsAlive => _alive;
        public float Health => _health;
        public float MaxHealth => _maxHealth;
        public Vector3 AimPoint => _transform.position + _aimOffset;
        public Vector3 Velocity => Vector3.zero;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ActiveTargets.Clear();
            AnyDestroyed = null;
        }

        private void Awake()
        {
            _transform = transform;
            _renderers = GetComponentsInChildren<Renderer>(true);
            _colliders = GetComponentsInChildren<Collider>(true);
            _flashBlock = new MaterialPropertyBlock();
            _basePosition = _transform.position;
            _bobPhase = UnityEngine.Random.value * Mathf.PI * 2f;
            _health = _maxHealth;
            _aimOffset = ComputeBoundsCenter() - _transform.position;
        }

        private void OnEnable()
        {
            if (_alive) Register();
        }

        private void OnDisable()
        {
            Unregister();
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (!_alive)
            {
                if (_respawnDelay > 0f)
                {
                    _respawnTimer -= dt;
                    if (_respawnTimer <= 0f) Respawn();
                }
                return;
            }

            if (_flashTimer > 0f)
            {
                _flashTimer -= dt;
                if (_flashTimer <= 0f) SetFlash(false);
            }

            if (_bobAmplitude > 0f || _spinSpeed != 0f)
            {
                Vector3 position = _basePosition;
                position.y += Mathf.Sin(Time.time * _bobSpeed + _bobPhase) * _bobAmplitude;
                Quaternion rotation = _transform.rotation;
                if (_spinSpeed != 0f) rotation = Quaternion.AngleAxis(_spinSpeed * dt, Vector3.up) * rotation;
                _transform.SetPositionAndRotation(position, rotation);
            }
        }

        public void TakeDamage(float amount, Vector3 point, Vector3 normal)
        {
            if (!_alive || amount <= 0f) return;

            _health -= amount;
            CombatFx.PlaySparks(point, normal, _hitSparkCount);

            if (_health <= 0f)
            {
                Die();
                return;
            }

            _flashTimer = _hitFlashTime;
            SetFlash(true);
        }

        private void Die()
        {
            _alive = false;
            _health = 0f;
            SetFlash(false);
            Unregister();
            SetPartsEnabled(false);

            CombatFx.PlayExplosion(AimPoint, _explosionScale, _debrisColor, _debrisCount);

            _respawnTimer = _respawnDelay;
            Destroyed?.Invoke(this);
            AnyDestroyed?.Invoke(this);
        }

        private void Respawn()
        {
            _alive = true;
            _health = _maxHealth;
            SetPartsEnabled(true);
            Register();
        }

        private void Register()
        {
            if (_registered) return;
            _registered = true;
            ActiveTargets.Add(this);
            TargetRegistry.Register(this);
            for (int i = 0; i < _colliders.Length; i++) DamageableRegistry.Register(_colliders[i], this);
        }

        private void Unregister()
        {
            if (!_registered) return;
            _registered = false;
            ActiveTargets.Remove(this);
            TargetRegistry.Unregister(this);
            for (int i = 0; i < _colliders.Length; i++) DamageableRegistry.Unregister(_colliders[i]);
        }

        private void SetPartsEnabled(bool enabled)
        {
            for (int i = 0; i < _renderers.Length; i++) _renderers[i].enabled = enabled;
            for (int i = 0; i < _colliders.Length; i++) _colliders[i].enabled = enabled;
        }

        private void SetFlash(bool on)
        {
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (on)
                {
                    _renderers[i].GetPropertyBlock(_flashBlock);
                    _flashBlock.SetColor(BaseColorId, _hitFlashColor);
                    _flashBlock.SetColor(ColorId, _hitFlashColor);
                    _renderers[i].SetPropertyBlock(_flashBlock);
                }
                else
                {
                    // Bloğu kaldır: SRP Batcher uyumluluğu geri gelir.
                    _renderers[i].SetPropertyBlock(null);
                }
            }
        }

        private Vector3 ComputeBoundsCenter()
        {
            if (_colliders.Length == 0) return _transform.position;

            Bounds bounds = _colliders[0].bounds;
            for (int i = 1; i < _colliders.Length; i++) bounds.Encapsulate(_colliders[i].bounds);
            return bounds.center;
        }
    }
}
