using System;
using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.Rendering;

namespace AirfixDogfighter.Combat
{
    public enum AirfixPickupKind
    {
        /// <summary>Yeşil: +75 can.</summary>
        Repair,
        /// <summary>Sarı Cephane Paketi: +80 makineli tüfek mermisi, +3 roket.</summary>
        Rockets,
        /// <summary>Kırmızı: 12 sn ateş hızı ve hasar ×2.</summary>
        SuperGun,
        /// <summary>Mavi: depoya yakıt ekler, normal hız geri gelir. (Sona eklendi: kayıtlı enum değerleri değişmez.)</summary>
        Fuel
    }

    /// <summary>
    /// Kırılan eşyadan fırlayan Airfix parça kutusu (tamir / yakıt bidonu / cephane-roket). YALNIZCA BreakableRewardSystem
    /// üretir: sahneye gömülü (eski kurulumlardan kalan, kendiliğinden duran / periyodik doğan) kutular Awake'te kendini yok eder.
    ///
    /// Fizik: Rigidbody (useGravity, dönüşü kilitli) + BoxCollider + sekmeli PhysicsMaterial (bounciness 0.65). Launch ile
    /// yukarı ve yanlara rastgele itilir, zemine/masaya birkaç kez sekerek düşer; durunca kinematik olur (fizik maliyeti biter)
    /// ve kendi ekseninde yavaşça dönerek bekler. Oyuncu yatayda yarıçap içine (dikeyde geniş tolerans) girince toplanır ve
    /// havuza döner (SetActive false; Destroy yok). Oyuncu gövdesiyle çarpışmaz; Ignore Raycast katmanında olduğu için
    /// mermi/roket ışınlarını ve kamerayı engellemez. Update'te GC yok.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AirfixPickup : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private const string RepairMessage = "TAMİR KUTUSU! +75 Can";
        private const string RocketsMessage = "CEPHANE PAKETİ! +80 Mermi, +3 Roket";
        private const string FuelCanMessage = "YAKIT BİDONU! +%35 Yakıt";
        private const string SuperGunMessage = "SÜPER MAKİNELİ! 12 sn 2× ateş ve hasar";
        private const string FuelMessage = "YAKIT PAKETİ! Depo %100";

        internal const int IgnoreRaycastLayer = 2;
        internal const float TargetGravity = 40f;      // 10× maket dünyası: düşüş, kırık parçalarla aynı tempoda
        private const float SettleSpeed = 0.6f;
        private const float SettleTime = 0.35f;
        private const float MaxFlightTime = 6f;
        private const float FallLimit = 200f;          // dünyadan düşerse fırladığı yere geri konur
        private const float ModelLength = 1.1f;        // 3D model (bidon, tamir çantası) en uzun kenarı = _size × bu
        private const float MinColliderDepth = 0.9f;

        [SerializeField] private AirfixPickupKind _kind = AirfixPickupKind.Repair;
        [Tooltip("Boşsa sahnedeki AircraftController bulunur.")]
        [SerializeField] private AircraftController _player;

        [Header("Etki")]
        [SerializeField] private float _repairAmount = 75f;
        [Tooltip("Cephane Paketi: makineli tüfeğe eklenen mermi.")]
        [SerializeField] private int _ammoBullets = 80;
        [Tooltip("Cephane Paketi: eklenen roket.")]
        [SerializeField] private int _ammoRockets = 3;
        [SerializeField] private float _superGunDuration = 12f;
        [Tooltip("Yakıt kutusu: depoya eklenen oran (1 = tam depo; kırılan eşyadan çıkan bidon 0.35).")]
        [SerializeField, Range(0.05f, 1f)] private float _fuelAmount = 1f;

        [Header("Davranış")]
        [Tooltip("Yalnızca ödül sisteminin ürettiği kutularda işaretlidir; sahneye elle konmuş kutu oyunda kendini siler.")]
        [SerializeField] private bool _fromBreakable;
        [SerializeField] private float _pickupRadius = 6f;
        [Tooltip("Yerdeki kutu: oyuncu bu kadar yukarıdan geçse de toplanır (uçak zemine inmek zorunda kalmasın).")]
        [SerializeField] private float _pickupHeight = 16f;
        [SerializeField] private float _size = 3f;
        [SerializeField] private float _spinSpeed = 60f;
        [SerializeField] private float _airSpinSpeed = 420f;
        [SerializeField, Range(0f, 1f)] private float _bounciness = 0.65f;
        [SerializeField] private float _emissionIntensity = 1.8f;

        /// <summary>Herhangi bir kutu toplandığında: tür, konum, ekran mesajı (görev HUD'u ve ses dinler).</summary>
        public static event Action<AirfixPickupKind, Vector3, string> Collected;

        private static PhysicsMaterial s_bouncy;

        private Transform _transform;
        private Transform _visual;
        private Transform _playerTransform;
        private WeaponSystem _weapons;
        private Renderer _coreRenderer;
        private Rigidbody _rb;
        private BoxCollider _collider;
        private MaterialPropertyBlock _block;
        private Vector3 _launchPoint;
        private Vector3 _colliderSize;
        private Color _color;
        private Color _pulseColor;
        private bool _flying;
        private bool _initialized;
        private float _flightTime;
        private float _slowTime;
        private float _phase;

        public AirfixPickupKind Kind => _kind;
        public bool IsAvailable => gameObject.activeInHierarchy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Collected = null;
            s_bouncy = null;
        }

        /// <summary>Ödül sistemi: Awake'ten önce (pasif objede) oyuncuyu verir; sahne araması yapılmaz.</summary>
        internal void Preset(AircraftController player)
        {
            _player = player;
        }

        private void Awake()
        {
            if (!_fromBreakable)
            {
                // Sabit / periyodik doğan kutu yok: ganimet yalnızca kırılan eşyalardan çıkar
                enabled = false;
                Destroy(gameObject);
                return;
            }

            _transform = transform;
            _block = new MaterialPropertyBlock();
            _phase = UnityEngine.Random.value * 10f;
            gameObject.layer = IgnoreRaycastLayer;

            if (_player == null) _player = FindAnyObjectByType<AircraftController>();
            if (_player != null)
            {
                _playerTransform = _player.transform;
                _weapons = _player.GetComponent<WeaponSystem>();
            }

            _color = KindColor(_kind);
            BuildVisual();
            BuildPhysics();
            _initialized = true;
        }

        /// <summary>Kırılma anı: verilen noktadan, verilen hızla (yukarı + yana) fırlar.</summary>
        internal void Launch(Vector3 position, Vector3 velocity)
        {
            if (!_initialized) return;
            _launchPoint = position;
            _rb.isKinematic = false;
            _collider.enabled = true;
            _rb.position = position;
            _transform.position = position;
            _rb.linearVelocity = Vector3.zero;
            _rb.AddForce(velocity, ForceMode.VelocityChange);
            _rb.WakeUp();
            _flying = true;
            _flightTime = 0f;
            _slowTime = 0f;
        }

        private void FixedUpdate()
        {
            if (!_flying || _rb.isKinematic) return;
            // useGravity'ye ek: 10× ölçekli dünyada düşüş temposu (kütleden bağımsız ivme)
            float extra = TargetGravity + Physics.gravity.y;
            if (extra > 0f) _rb.AddForce(Vector3.down * extra, ForceMode.Acceleration);
        }

        private void Update()
        {
            if (!_initialized) return;
            float dt = Time.deltaTime;
            _phase += dt;

            if (_flying)
            {
                _visual.Rotate(0f, _airSpinSpeed * dt, 0f, Space.World);
                _flightTime += dt;
                bool slow = _rb.linearVelocity.sqrMagnitude < SettleSpeed * SettleSpeed;
                _slowTime = slow ? _slowTime + dt : 0f;
                if (_transform.position.y < _launchPoint.y - FallLimit)
                {
                    _rb.linearVelocity = Vector3.zero;
                    _rb.position = _launchPoint;
                    _transform.position = _launchPoint;
                    Settle();
                }
                else if ((_slowTime >= SettleTime && _flightTime > 0.5f) || _flightTime >= MaxFlightTime)
                {
                    Settle();
                }
            }
            else
            {
                _visual.Rotate(0f, _spinSpeed * dt, 0f, Space.World);   // yerde kendi ekseninde yavaşça döner
            }

            float glow = _emissionIntensity * (0.75f + 0.35f * Mathf.Sin(_phase * 4f));
            _coreRenderer.GetPropertyBlock(_block);
            _block.SetColor(EmissionColorId, _pulseColor * glow);
            _coreRenderer.SetPropertyBlock(_block);

            if (_player == null || _player.IsDestroyed) return;
            Vector3 d = _playerTransform.position - _transform.position;
            float radius = _pickupRadius + _size * 0.5f;
            if (d.x * d.x + d.z * d.z > radius * radius || d.y < -radius || d.y > _pickupHeight) return;

            Collect();
        }

        /// <summary>Durdu: kinematik + collider kapalı (fizik maliyeti yok), yalnızca görsel döner.</summary>
        private void Settle()
        {
            _flying = false;
            _rb.isKinematic = true;
            _collider.enabled = false;
        }

        private void Collect()
        {
            string message;
            switch (_kind)
            {
                case AirfixPickupKind.Repair:
                    _player.Heal(_repairAmount);
                    message = RepairMessage;
                    break;
                case AirfixPickupKind.Rockets:
                    // Cephane Paketi: makineli tüfek + roket birlikte yenilenir
                    if (_weapons != null) _weapons.AddAmmo(_ammoBullets, _ammoRockets);
                    message = RocketsMessage;
                    break;
                case AirfixPickupKind.Fuel:
                    _player.Refuel(_fuelAmount);
                    message = _fuelAmount >= 0.99f ? FuelMessage : FuelCanMessage;
                    break;
                default:
                    if (_weapons != null) _weapons.ApplySuperGun(_superGunDuration);
                    message = SuperGunMessage;
                    break;
            }

            Vector3 at = _transform.position;
            _flying = false;
            gameObject.SetActive(false);   // havuza döner (yeniden doğma yok)
            Collected?.Invoke(_kind, at, message);
        }

        public static Color KindColor(AirfixPickupKind kind)
        {
            switch (kind)
            {
                case AirfixPickupKind.Repair: return new Color(0.2f, 0.95f, 0.3f);
                case AirfixPickupKind.Rockets: return new Color(1f, 0.82f, 0.12f);
                case AirfixPickupKind.Fuel: return new Color(0.2f, 0.62f, 1f);
                default: return new Color(1f, 0.18f, 0.12f);
            }
        }

        /// <summary>Ödüller için ortak sekmeli fizik materyali (bounciness 0.65, sekme birleşimi Maximum: halı/ahşap söndürmesin).</summary>
        internal static PhysicsMaterial BouncyMaterial(float bounciness)
        {
            if (s_bouncy != null) return s_bouncy;
            s_bouncy = new PhysicsMaterial("Airfix_RewardBounce")
            {
                bounciness = bounciness,
                bounceCombine = PhysicsMaterialCombine.Maximum,
                dynamicFriction = 0.35f,
                staticFriction = 0.45f,
                frictionCombine = PhysicsMaterialCombine.Average
            };
            return s_bouncy;
        }

        /// <summary>Oyuncu uçağıyla çarpışmayı kapatır (kutu gövdeye çarpıp uçağı sektirmesin/hasar vermesin).</summary>
        internal static void IgnorePlayer(Collider own, AircraftController player)
        {
            if (own == null || player == null) return;
            Collider[] playerColliders = player.GetComponentsInChildren<Collider>(true);   // havuzda bir kez (oluşturmada)
            for (int i = 0; i < playerColliders.Length; i++) Physics.IgnoreCollision(own, playerColliders[i], true);
        }

        // ---------------------------------------------------------------- Kurulum (Awake'te bir kez)

        private void BuildPhysics()
        {
            float s = _size;
            _collider = gameObject.AddComponent<BoxCollider>();
            _collider.size = _colliderSize.sqrMagnitude > 0f ? _colliderSize : new Vector3(s, s * 0.7f, s * 0.8f);
            _collider.sharedMaterial = BouncyMaterial(_bounciness);

            _rb = gameObject.AddComponent<Rigidbody>();
            _rb.useGravity = true;
            _rb.mass = 0.4f;
            _rb.linearDamping = 0.05f;
            _rb.angularDamping = 0.5f;
            _rb.freezeRotation = true;   // gövde devrilmez; görsel kendi ekseninde döner
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.isKinematic = true;      // Launch'a kadar beklemede

            IgnorePlayer(_collider, _player);
        }

        private void BuildVisual()
        {
            _visual = new GameObject("Visual").transform;
            _visual.SetParent(_transform, false);
            _visual.gameObject.layer = IgnoreRaycastLayer;
            _pulseColor = _color;

            // Blender modeli (Tamir: kızıl haçlı tamir çantası, Yakıt: kırmızı askeri bidon, Cephane: pirinç kilitli, mermi şeritli
            // yeşil cephane sandığı); yoksa / Süper silahta Airfix kutusu
            RewardModelLibrary library = RewardModelLibrary.Load();
            if (library != null && library.TryGet(_kind, out RewardModelLibrary.Entry entry))
            {
                Transform model = RewardModelLibrary.Spawn(entry, _visual, _size * ModelLength, IgnoreRaycastLayer, out Vector3 size);
                _coreRenderer = model.GetComponent<Renderer>();
                // Görsel Y ekseninde döner, gövde dönmez: yatay kesit kare alınır (dönen model duvara/zemine gömülmesin)
                float horizontal = Mathf.Max(MinColliderDepth, Mathf.Max(size.x, size.z));
                _colliderSize = new Vector3(horizontal, size.y, horizontal);
                _pulseColor = new Color(1f, 0.85f, 0.6f) * 0.18f;   // modelin kendi renkleri üstünde hafif sıcak parıltı
                return;
            }

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Universal Render Pipeline/Simple Lit");
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

            var boxMaterial = new Material(lit) { name = "Pickup_Box" };
            boxMaterial.SetColor(BaseColorId, Color.Lerp(_color, Color.white, 0.15f));
            boxMaterial.SetFloat("_Smoothness", 0.6f);

            var bandMaterial = new Material(lit) { name = "Pickup_Band" };
            bandMaterial.SetColor(BaseColorId, new Color(0.95f, 0.93f, 0.88f));

            var coreMaterial = new Material(lit) { name = "Pickup_Core" };
            coreMaterial.EnableKeyword("_EMISSION");
            coreMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            coreMaterial.SetColor(BaseColorId, _color);
            coreMaterial.SetColor(EmissionColorId, _color * _emissionIntensity);

            float s = _size;
            CreatePart("Box", cube, boxMaterial, Vector3.zero, new Vector3(s, s * 0.7f, s * 0.8f));
            CreatePart("Band", cube, bandMaterial, Vector3.zero, new Vector3(s * 1.02f, s * 0.16f, s * 0.82f));   // Airfix bandı
            _coreRenderer = CreatePart("Core", cube, coreMaterial, Vector3.zero, new Vector3(s * 0.4f, s * 0.95f, s * 0.4f)).GetComponent<Renderer>();
            CreatePart("Glow", cube, coreMaterial, Vector3.zero, new Vector3(s * 1.04f, s * 0.06f, s * 0.84f));
        }

        private Transform CreatePart(string partName, Mesh mesh, Material material, Vector3 localPosition, Vector3 localScale)
        {
            var go = new GameObject(partName);
            go.layer = IgnoreRaycastLayer;
            Transform t = go.transform;
            t.SetParent(_visual, false);
            t.localPosition = localPosition;
            t.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return t;
        }
    }
}
