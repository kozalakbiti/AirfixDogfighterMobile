using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using UnityEngine;

// Not: Namespace "AirfixDogfighter.Camera" yerine "Cameras" kullanılır;
// aksi halde diğer AirfixDogfighter.* namespace'lerinde "Camera" adı UnityEngine.Camera ile çakışır.
namespace AirfixDogfighter.Cameras
{
    /// <summary>
    /// Uçağı arkadan yay-sönümlü (spring-damped) takip eden, yatışa kısmen uyum sağlayan
    /// ve turbo sırasında FOV'u genişleten takip kamerası.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class ChaseCameraController : MonoBehaviour
    {
        [Header("Hedef")]
        [SerializeField] private AircraftController _target;

        [Header("Konum")]
        [SerializeField] private Vector3 _offset = new Vector3(0f, 2.2f, -7.5f);
        [SerializeField] private float _lookAhead = 6f;
        [Tooltip("Yay sönümleme süresi; küçük = daha sıkı takip.")]
        [SerializeField] private float _positionSmoothTime = 0.12f;
        [SerializeField] private float _rotationSharpness = 12f;
        [Tooltip("Turbo sırasında ek geri çekilme mesafesi.")]
        [SerializeField] private float _boostPullBack = 1.5f;

        [Header("Yatış Uyumu")]
        [Tooltip("0 = ufuk sabit, 1 = uçakla tamamen yatar.")]
        [SerializeField, Range(0f, 1f)] private float _bankFollow = 0.2f;
        [Tooltip("Kameranın ufka göre yatabileceği en büyük açı (derece).")]
        [SerializeField, Range(0f, 45f)] private float _maxCameraRoll = 12f;
        [SerializeField] private float _bankSharpness = 4f;

        [Header("Görüş Açısı (FOV)")]
        [SerializeField] private float _baseFov = 60f;
        [SerializeField] private float _boostFovBonus = 12f;
        [SerializeField] private float _brakeFovPenalty = 4f;
        [SerializeField] private float _fovSharpness = 5f;

        [Header("Çarpma Sarsıntısı")]
        [SerializeField] private float _shakeAmplitude = 0.35f;
        [SerializeField] private float _shakeFrequency = 25f;
        [SerializeField] private float _shakeDecay = 5f;

        [Header("Patlama Sarsıntısı")]
        [Tooltip("Ölçek 1 patlama için etki yarıçapı (m); uçak bundan uzaksa sarsıntı yok.")]
        [SerializeField] private float _explosionShakeRadius = 22f;
        [Tooltip("En yakın patlamadaki sarsıntı gücü (çarpma sarsıntısından hafif, zarif).")]
        [SerializeField] private float _explosionShakeStrength = 0.55f;

        [Header("Engel Koruması")]
        [Tooltip("Kamera ile uçak arasına duvar, mobilya, kitaplık, saksı girerse kamera engelin önüne çekilir.")]
        [SerializeField] private LayerMask _collisionMask = Physics.DefaultRaycastLayers;
        [SerializeField] private float _collisionRadius = 0.35f;
        [Tooltip("Engelden sonra kameranın eski mesafesine dönüş hızı (birim/sn); yaklaşma anında olur.")]
        [SerializeField] private float _collisionRecoverSpeed = 6f;
        [SerializeField] private float _minCameraDistance = 1.2f;

        private const int CollisionBufferSize = 8;
        private readonly RaycastHit[] _collisionHits = new RaycastHit[CollisionBufferSize];
        private float _collisionDistance = float.MaxValue;

        private System.Action<Vector3, float> _onExplosion;
        private Camera _camera;
        private Transform _transform;
        private Transform _targetTransform;

        private Vector3 _position;
        private Vector3 _velocity;
        private Quaternion _rotation;
        private Vector3 _smoothedUp = Vector3.up;
        private float _shake;

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            _transform = transform;

            if (_target == null) _target = FindAnyObjectByType<AircraftController>();
            _onExplosion = OnExplosion;
        }

        private void OnEnable()
        {
            SetTarget(_target);
            CombatFx.ExplosionPlayed += _onExplosion;
        }

        private void OnDisable()
        {
            if (_target != null) _target.Impacted -= OnImpacted;
            CombatFx.ExplosionPlayed -= _onExplosion;
        }

        // Oyuncu uçağı patlamaya yakınsa kısa, mesafeyle sönümlenen sarsıntı (Perlin tabanlı mevcut sarsıntı kullanılır).
        private void OnExplosion(Vector3 point, float scale)
        {
            if (_targetTransform == null) return;
            float radius = _explosionShakeRadius * Mathf.Max(0.5f, scale);
            float distance = Vector3.Distance(point, _targetTransform.position);
            if (distance >= radius) return;
            float falloff = 1f - distance / radius;
            _shake = Mathf.Max(_shake, _explosionShakeStrength * Mathf.Min(scale, 1.5f) * falloff * falloff);
        }

        public void SetTarget(AircraftController target)
        {
            if (_target != null) _target.Impacted -= OnImpacted;

            _target = target;
            _targetTransform = target != null ? target.transform : null;

            if (_target != null)
            {
                _target.Impacted += OnImpacted;
                SnapToTarget();
            }
        }

        public void SnapToTarget()
        {
            if (_targetTransform == null) return;

            _smoothedUp = ComputeDesiredUp(_targetTransform);
            Quaternion basis = Quaternion.LookRotation(_targetTransform.forward, _smoothedUp);
            _position = _targetTransform.position + basis * _offset;
            _velocity = Vector3.zero;
            _collisionDistance = float.MaxValue;
            Vector3 safe = ResolveCollision(_position, 0f);
            _rotation = Quaternion.LookRotation(LookPoint() - safe, _smoothedUp);
            _camera.fieldOfView = _baseFov;
            _transform.SetPositionAndRotation(safe, _rotation);
        }

        /// <summary>
        /// Uçaktan (pivot) istenen kamera noktasına küre süpürmesi (NonAlloc, GC yok). Uçağın kendisi ve hareketli birimler
        /// (Rigidbody'li) yok sayılır. Engel varsa kamera engelin hemen önüne ANINDA çekilir (içine hiç girmez), engel
        /// kalkınca yumuşakça eski mesafesine döner.
        /// </summary>
        private Vector3 ResolveCollision(Vector3 desired, float dt)
        {
            Vector3 pivot = _targetTransform.position + _smoothedUp * 0.6f;
            Vector3 toCamera = desired - pivot;
            float wanted = toCamera.magnitude;
            if (wanted < 0.001f) return desired;
            Vector3 dir = toCamera / wanted;

            float allowed = wanted;
            int count = Physics.SphereCastNonAlloc(pivot, _collisionRadius, dir, _collisionHits, wanted, _collisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _collisionHits[i];
                if (hit.collider.attachedRigidbody != null) continue;   // uçağın kendisi, düşmanlar, tanklar
                if (hit.distance <= 0f) continue;                      // pivot zaten içinde (uçak gövdesi temas halinde)
                if (hit.distance < allowed) allowed = hit.distance;
            }
            allowed = Mathf.Max(_minCameraDistance, allowed - 0.05f);

            if (allowed < _collisionDistance || dt <= 0f) _collisionDistance = allowed;   // yaklaşma: anında
            else _collisionDistance = Mathf.Min(allowed, _collisionDistance + _collisionRecoverSpeed * dt);

            return _collisionDistance >= wanted ? desired : pivot + dir * _collisionDistance;
        }

        private void LateUpdate()
        {
            if (_targetTransform == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // Yatış uyumu
            Vector3 desiredUp = ComputeDesiredUp(_targetTransform);
            _smoothedUp = Vector3.Slerp(_smoothedUp, desiredUp, 1f - Mathf.Exp(-_bankSharpness * dt));

            // Konum (kritik sönümlü yay)
            float boost = _target.BoostBlend;
            Vector3 offset = _offset;
            offset.z -= boost * _boostPullBack;

            Quaternion basis = Quaternion.LookRotation(_targetTransform.forward, _smoothedUp);
            Vector3 desiredPosition = _targetTransform.position + basis * offset;
            _position = Vector3.SmoothDamp(_position, desiredPosition, ref _velocity, _positionSmoothTime, Mathf.Infinity, dt);

            // Engel koruması: yay durumu (_position) bozulmaz, yalnızca görüntülenen konum engelin önüne çekilir
            Vector3 cameraPosition = ResolveCollision(_position, dt);

            // Dönüş
            Vector3 lookDir = LookPoint() - cameraPosition;
            if (lookDir.sqrMagnitude > 0.0001f)
            {
                Quaternion desiredRotation = Quaternion.LookRotation(lookDir, _smoothedUp);
                _rotation = Quaternion.Slerp(_rotation, desiredRotation, 1f - Mathf.Exp(-_rotationSharpness * dt));
            }

            // FOV
            float targetFov = _baseFov + boost * _boostFovBonus - (_target.IsBraking ? _brakeFovPenalty : 0f);
            _camera.fieldOfView = Mathf.Lerp(_camera.fieldOfView, targetFov, 1f - Mathf.Exp(-_fovSharpness * dt));

            // Sarsıntı
            Vector3 shakeOffset = Vector3.zero;
            if (_shake > 0.001f)
            {
                float t = Time.time * _shakeFrequency;
                shakeOffset.x = (Mathf.PerlinNoise(t, 0.37f) - 0.5f) * 2f;
                shakeOffset.y = (Mathf.PerlinNoise(0.71f, t) - 0.5f) * 2f;
                shakeOffset *= _shake * _shakeAmplitude;
                _shake = Mathf.Lerp(_shake, 0f, 1f - Mathf.Exp(-_shakeDecay * dt));
            }

            _transform.SetPositionAndRotation(cameraPosition + _rotation * shakeOffset, _rotation);
        }

        private Vector3 LookPoint()
        {
            return _targetTransform.position + _targetTransform.forward * _lookAhead;
        }

        private Vector3 ComputeDesiredUp(Transform target)
        {
            Vector3 forward = target.forward;
            Vector3 planeUp = target.up;

            // Dünya yukarısının uçak burnuna dik izdüşümü = "ufuk yukarısı".
            Vector3 horizonUp = Vector3.ProjectOnPlane(Vector3.up, forward);
            float horizonStrength = Mathf.Clamp01(horizonUp.magnitude * 3f);
            if (horizonStrength < 0.001f) return planeUp;

            horizonUp /= horizonUp.magnitude;
            // Dikey uçuşta (looping) ufuk tanımsızlaşır; uçağın yukarısına geç.
            horizonUp = Vector3.Slerp(planeUp, horizonUp, horizonStrength);

            // Uçağın yatışının yalnızca küçük, sınırlı bir kısmını kameraya aktar: ufuk sabit kalır.
            float bank = Vector3.SignedAngle(horizonUp, planeUp, forward);
            float cameraRoll = Mathf.Clamp(bank * _bankFollow, -_maxCameraRoll, _maxCameraRoll);
            return Quaternion.AngleAxis(cameraRoll, forward) * horizonUp;
        }

        private void OnImpacted(Vector3 point, float intensity)
        {
            _shake = Mathf.Max(_shake, 0.35f + intensity);
        }
    }
}
