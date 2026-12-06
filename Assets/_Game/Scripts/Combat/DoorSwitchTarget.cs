using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Vurularak kapıyı açıp kapatan anahtar. Duvara monte, ışıklı buton: kapı kapalıyken kırmızı/sarı yanıp söner, açıkken
    /// yeşil yanar. Oyuncu mermisi ya da roketi isabet edince kapı kanadı menteşesi etrafında yumuşakça açılır; açıkken tekrar
    /// vurulursa kapanır (art arda mermilerle titremesin diye kısa bekleme süresi vardır; animasyon yarıdayken de geri döner).
    ///
    /// Bağlı anahtarlar: _master atanmış anahtar (ör. çalışma odasının İÇ tarafındaki kopya) kapıyı kendisi sürmez; vurulunca
    /// isteği ana anahtara iletir. Ana anahtar kapıyı açıp kapatır ve bütün bağlı anahtarların ışığını (kırmızı/yeşil) aynı
    /// anda günceller. Görev sistemi kopyaları ayrıca saymaz.
    ///
    /// Kapalıyken TargetRegistry'de olduğu için auto-aim ve roket kilidi anahtarı hedefleyebilir; DamageableRegistry kaydı
    /// her zaman açıktır (açık kapı da vurularak kapatılabilir). Görseli (ahşap plaka + yanan buton) ve katı BoxCollider'ı
    /// çalışma anında kendisi kurar; sahnede yalnızca bu bileşen + kapı (ya da ana anahtar) referansı gerekir.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DoorSwitchTarget : MonoBehaviour, ITargetable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private const float MaxOpenAngle = 90f;
        private const int MaxFollowers = 4;
        private const int IgnoreRaycastLayer = 2;

        [Header("Kapı")]
        [Tooltip("Açılınca menteşesi etrafında odaya doğru dönen kapı kanadı (bağlı kopya anahtarda boş bırakılır).")]
        [SerializeField] private Transform _door;
        [Tooltip("En fazla açılma açısı (90°): pivot kanadın oda tarafı menteşe köşesinde olduğundan kanat kasaya/duvara girmez.")]
        [SerializeField, Range(10f, MaxOpenAngle)] private float _openAngle = MaxOpenAngle;
        [SerializeField] private float _openDuration = 1.6f;
        [SerializeField] private string _openMessage = "Kapı Açıldı!";
        [SerializeField] private string _closeMessage = "Kapı Kapandı!";
        [Tooltip("İşaretliyse kapı oyun başında tam açık başlar; anahtar yeşil yanar (vurulunca kapanır).")]
        [SerializeField] private bool _startOpen;
        [Tooltip("Aynı kapıyı süren ana anahtar. Atanırsa bu anahtar bir kopyadır: vurulunca ana anahtarı tetikler, ışığı senkron yanar.")]
        [SerializeField] private DoorSwitchTarget _master;
        [Tooltip("Art arda isabetlerde kapı aç-kapa titremesin: bir geçişten sonra bu süre yeni isabet yok sayılır.")]
        [SerializeField] private float _toggleCooldown = 0.9f;

        [Header("Menteşe (editör kurucusu kaydeder)")]
        [Tooltip("İşaretliyse _door bir DoorHinge objesidir: pivotu menteşe eksenidir ve doğrudan kendi etrafında döndürülür.")]
        [SerializeField] private bool _hingeIsPivot;
        [Tooltip("Açılma yönü (+1 / −1): serbest kenar odanın içine gidecek şekilde editörde hesaplanır.")]
        [SerializeField] private float _openSign = 1f;
        [Tooltip("Gerekirse açılma yönünü elle ters çevirir.")]
        [SerializeField] private bool _invertSwing;

        [Header("Kapalı duruş (editör kurucusu kaydeder)")]
        [Tooltip("İşaretliyse oyun başında kanat bu dünya konum/dönüşüne (kasayı tam örten kapalı hal) zorlanır.")]
        [SerializeField] private bool _hasClosedPose;
        [SerializeField] private Vector3 _closedPosition;
        [SerializeField] private Quaternion _closedRotation = Quaternion.identity;

        [Header("Görsel")]
        [SerializeField] private Vector2 _plateSize = new Vector2(3.2f, 3.2f);
        [SerializeField] private Color _plateColor = new Color(0.22f, 0.13f, 0.07f);
        [SerializeField] private Color _idleColorA = new Color(1f, 0.12f, 0.05f);
        [SerializeField] private Color _idleColorB = new Color(1f, 0.82f, 0.1f);
        [SerializeField] private Color _openColor = new Color(0.15f, 1f, 0.3f);
        [SerializeField] private float _emissionIntensity = 2.2f;
        [Tooltip("İsabet kutusunun duvar yüzeyinden öne taşma derinliği. Görsel duvara sıfır yaslıyken duvarın BoxCollider'ı " +
                 "görselden kalınsa, kutu o collider yüzünün önüne çıkacak kadar derin olmalı (yoksa mermi önce duvara çarpar).")]
        [SerializeField, Min(0.3f)] private float _hitboxDepth = 1.3f;

        /// <summary>Bir kapı açıldığında ya da kapandığında (görev bildirimi ve ses dinler). Yalnızca ana anahtar tetikler.</summary>
        public static event Action<DoorSwitchTarget> Activated;

        /// <summary>Kilitli anahtar vurulduğunda (Hikaye Görev 1: çalışma odası kapısı). Ana anahtar tetikler.</summary>
        public static event Action<DoorSwitchTarget> LockedHit;

        private bool _locked;

        /// <summary>Kilitliyken vurulan anahtar kapıyı açıp kapatmaz (görev sistemi kilitler / açar); kopya ana anahtara iletir.</summary>
        public bool Locked
        {
            get => _master != null ? _master.Locked : _locked;
            set
            {
                if (_master != null) { _master.Locked = value; return; }
                _locked = value;
                RefreshRegistration();
                for (int i = 0; i < _followerCount; i++)
                {
                    if (_followers[i] != null) _followers[i].RefreshRegistration();
                }
            }
        }

        private readonly DoorSwitchTarget[] _followers = new DoorSwitchTarget[MaxFollowers];
        private int _followerCount;

        private Transform _transform;
        private Renderer _buttonRenderer;
        private Collider _collider;
        private MaterialPropertyBlock _block;
        private Vector3 _doorClosedPosition;
        private Quaternion _doorClosedRotation;
        private Vector3 _hinge;            // menteşe ekseninin dünya noktası
        private float _swingSign = 1f;     // serbest kenar odaya doğru dönsün
        private bool _open;
        private bool _highlighted;
        private bool _damageRegistered;
        private bool _targetRegistered;
        private float _door01;             // kanadın açıklığı: 0 kapalı … 1 tam açık
        private float _cooldown;
        private float _pulseTime;

        public bool IsOpen => _open;
        /// <summary>Kopya anahtar (ana anahtara bağlı): görev sayacında ayrıca sayılmaz.</summary>
        public bool IsLinkedCopy => _master != null;
        public string OpenMessage => _openMessage;
        /// <summary>Son geçişe göre ekran mesajı (açıldı / kapandı).</summary>
        public string StateMessage => _open ? _openMessage : _closeMessage;
        public bool IsAlive => !_open;
        public Vector3 AimPoint => _transform.position;
        public Vector3 Velocity => Vector3.zero;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Activated = null;
            LockedHit = null;
        }

        private void Awake()
        {
            _transform = transform;
            _block = new MaterialPropertyBlock();
            if (_master == this) _master = null;
            BuildVisual();

            if (_master != null)
            {
                _master.AddFollower(this);
                return;   // kopya: kapıya dokunmaz
            }

            if (_door != null)
            {
                LockClosed();
                SetupHinge();
            }
            if (_startOpen)
            {
                _open = true;
                _door01 = 1f;
                PoseDoor();
            }
        }

        private void Start()
        {
            // Kopya, ana anahtarın başlangıç durumunu alır (ana anahtarın Awake'i bu noktada çalışmış olur)
            if (_master != null) SyncState(_master._open);
            else ApplyLight();
        }

        private void AddFollower(DoorSwitchTarget follower)
        {
            for (int i = 0; i < _followerCount; i++)
            {
                if (_followers[i] == follower) return;
            }
            if (_followerCount < MaxFollowers) _followers[_followerCount++] = follower;
        }

        /// <summary>
        /// Kanat oyun başında tam kapalı başlar ve yalnızca bu bileşen tarafından açılır: kayıtlı kapalı duruş uygulanır;
        /// kapı paketinden gelebilecek Animator/Animation ve paket script'leri kapatılır, Rigidbody'ler kinematik yapılır.
        /// </summary>
        private void LockClosed()
        {
            if (_hasClosedPose) _door.SetPositionAndRotation(_closedPosition, _closedRotation);

            Behaviour[] behaviours = _door.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                Behaviour b = behaviours[i];
                if (b is Animator || b is Animation)
                {
                    b.enabled = false;
                    continue;
                }
                if (b is MonoBehaviour && !IsOwnType(b.GetType())) b.enabled = false;
            }

            Rigidbody[] bodies = _door.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < bodies.Length; i++) bodies[i].isKinematic = true;
        }

        private static bool IsOwnType(Type type)
        {
            string ns = type.Namespace;
            return ns != null && (ns.StartsWith("AirfixDogfighter", StringComparison.Ordinal) || ns.StartsWith("UnityEngine", StringComparison.Ordinal));
        }

        /// <summary>
        /// Menteşe: kanadın yatayda geniş ekseni boyunca, anahtara yakın uç kenarı. Dönüş yönü, serbest kenarın anahtarın
        /// arkasına (konaktan odaya) gideceği şekilde seçilir. DoorHinge'de editörün hesapladığı yön kullanılır.
        /// </summary>
        private void SetupHinge()
        {
            _doorClosedPosition = _door.position;
            _doorClosedRotation = _door.rotation;
            float invert = _invertSwing ? -1f : 1f;

            if (_hingeIsPivot)
            {
                _hinge = _door.position;
                _swingSign = (_openSign >= 0f ? 1f : -1f) * invert;
                return;
            }

            Bounds b = default;
            bool any = false;
            Renderer[] renderers = _door.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!any) { b = renderers[i].bounds; any = true; }
                else b.Encapsulate(renderers[i].bounds);
            }
            if (!any) b = new Bounds(_door.position, Vector3.one);

            Vector3 tangent = b.size.x >= b.size.z ? Vector3.right : Vector3.forward;
            float halfWidth = (b.size.x >= b.size.z ? b.size.x : b.size.z) * 0.5f;
            float side = Vector3.Dot(_transform.position - b.center, tangent) >= 0f ? 1f : -1f;
            _hinge = b.center + tangent * (side * halfWidth);

            Vector3 free = -tangent * side;
            Vector3 intoRoom = Vector3.ProjectOnPlane(-_transform.forward, Vector3.up);
            Vector3 swung = Quaternion.AngleAxis(MaxOpenAngle, Vector3.up) * free;
            _swingSign = (Vector3.Dot(swung, intoRoom) >= 0f ? 1f : -1f) * invert;
        }

        private void OnEnable()
        {
            RefreshRegistration();
        }

        private void OnDisable()
        {
            if (_damageRegistered)
            {
                _damageRegistered = false;
                DamageableRegistry.Unregister(_collider);
            }
            if (_targetRegistered)
            {
                _targetRegistered = false;
                TargetRegistry.Unregister(this);
            }
        }

        /// <summary>Görev sistemi: anahtarı daha hızlı ve parlak yanıp söndürür.</summary>
        public void SetHighlighted(bool highlighted)
        {
            _highlighted = highlighted;
        }

        public void TakeDamage(float amount, Vector3 point, Vector3 normal)
        {
            CombatFx.PlaySparks(point, normal, 10);
            if (_master != null) _master.RequestToggle();
            else RequestToggle();
        }

        /// <summary>Ana anahtar: kapıyı aç/kapa, tüm bağlı anahtarların ışığını eşitle, olayı bir kez tetikle.</summary>
        private void RequestToggle()
        {
            if (_cooldown > 0f) return;
            _cooldown = _toggleCooldown;
            if (_locked)
            {
                LockedHit?.Invoke(this);   // görev: "kapı kilitli" bildirimi
                return;
            }

            _open = !_open;
            RefreshRegistration();
            ApplyLight();
            for (int i = 0; i < _followerCount; i++)
            {
                if (_followers[i] != null) _followers[i].SyncState(_open);
            }
            Activated?.Invoke(this);
        }

        /// <summary>Serbest Uçuş: kapıyı olay tetiklemeden açar (bildirim yok); kopya ana anahtara iletir. Vurularak yine kapatılabilir.</summary>
        public void ForceOpen()
        {
            if (_master != null)
            {
                _master.ForceOpen();
                return;
            }
            if (_open) return;
            _open = true;
            RefreshRegistration();
            ApplyLight();
            for (int i = 0; i < _followerCount; i++)
            {
                if (_followers[i] != null) _followers[i].SyncState(true);
            }
        }

        private void SyncState(bool open)
        {
            _open = open;
            RefreshRegistration();
            ApplyLight();
        }

        /// <summary>Hasar kaydı her zaman (açık kapı da vurularak kapanır); hedef (auto-aim/roket kilidi) yalnızca kapalıyken.</summary>
        private void RefreshRegistration()
        {
            if (_collider == null || !isActiveAndEnabled) return;
            if (!_damageRegistered)
            {
                _damageRegistered = true;
                DamageableRegistry.Register(_collider, this);
            }
            bool wantTarget = !_open && !Locked;   // kilitli kapı auto-aim / roket hedefi olmaz
            if (wantTarget == _targetRegistered) return;
            _targetRegistered = wantTarget;
            if (wantTarget) TargetRegistry.Register(this);
            else TargetRegistry.Unregister(this);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (_cooldown > 0f) _cooldown -= dt;

            if (!_open)
            {
                _pulseTime += dt * (_highlighted ? 7f : 3f);
                float pulse = 0.5f + 0.5f * Mathf.Sin(_pulseTime);
                Color color = Color.Lerp(_idleColorA, _idleColorB, pulse);
                ApplyButtonColor(color, _emissionIntensity * (_highlighted ? 1.2f + pulse : 0.7f + 0.5f * pulse));
            }

            // Kanat (yalnızca ana anahtar): hedef açıklığa doğru ilerler; yarıdayken ters vurulursa oradan geri döner
            if (_door == null || _master != null) return;
            float target = _open ? 1f : 0f;
            if (Mathf.Approximately(_door01, target)) return;
            _door01 = Mathf.MoveTowards(_door01, target, dt / Mathf.Max(0.05f, _openDuration));
            PoseDoor();
        }

        private void PoseDoor()
        {
            if (_door == null) return;
            float angle = Mathf.Min(_openAngle, MaxOpenAngle) * Mathf.SmoothStep(0f, 1f, _door01) * _swingSign;
            Quaternion swing = Quaternion.AngleAxis(angle, Vector3.up);
            _door.SetPositionAndRotation(_hinge + swing * (_doorClosedPosition - _hinge), swing * _doorClosedRotation);
        }

        private void ApplyLight()
        {
            if (_open) ApplyButtonColor(_openColor, _emissionIntensity);
            else ApplyButtonColor(_idleColorA, _emissionIntensity);
        }

        private void ApplyButtonColor(Color color, float intensity)
        {
            if (_buttonRenderer == null) return;
            _buttonRenderer.GetPropertyBlock(_block);
            _block.SetColor(BaseColorId, color);
            _block.SetColor(EmissionColorId, color * intensity);
            _buttonRenderer.SetPropertyBlock(_block);
        }

        // ---------------------------------------------------------------- Görsel (Awake'te bir kez)

        private void BuildVisual()
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

            var plateMaterial = new Material(lit) { name = "DoorSwitch_Plate" };
            plateMaterial.SetColor(BaseColorId, _plateColor);

            var buttonMaterial = new Material(lit) { name = "DoorSwitch_Button" };
            buttonMaterial.EnableKeyword("_EMISSION");
            buttonMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            buttonMaterial.SetColor(BaseColorId, _idleColorA);
            buttonMaterial.SetColor(EmissionColorId, _idleColorA * _emissionIntensity);

            // Yerel +Z odaya (oyuncuya) bakar; plaka duvara yaslanır, buton plakadan dışarı taşar.
            CreatePart("Plate", cube, plateMaterial, new Vector3(0f, 0f, 0.15f), new Vector3(_plateSize.x, _plateSize.y, 0.3f));
            CreatePart("Bezel", cube, plateMaterial, new Vector3(0f, 0f, 0.35f), new Vector3(_plateSize.x * 0.72f, _plateSize.y * 0.72f, 0.2f));
            _buttonRenderer = CreatePart("Button", cube, buttonMaterial, new Vector3(0f, 0f, 0.6f),
                new Vector3(_plateSize.x * 0.5f, _plateSize.y * 0.5f, 0.35f)).GetComponent<Renderer>();

            // Katı, açık, Default katmanda isabet kutusu: plakadan biraz büyük ve duvardan _hitboxDepth birim öne taşar
            // (mermi/roket ışını duvara çarpmadan önce anahtara değer; sığ açılı atışlar da algılanır).
            if (gameObject.layer == IgnoreRaycastLayer) gameObject.layer = 0;
            var box = GetComponent<BoxCollider>();
            if (box == null) box = gameObject.AddComponent<BoxCollider>();
            box.isTrigger = false;
            box.enabled = true;
            box.center = new Vector3(0f, 0f, _hitboxDepth * 0.5f);
            box.size = new Vector3(_plateSize.x * 1.15f, _plateSize.y * 1.15f, _hitboxDepth);
            _collider = box;
        }

        private Transform CreatePart(string partName, Mesh mesh, Material material, Vector3 localPosition, Vector3 localScale)
        {
            var go = new GameObject(partName);
            Transform t = go.transform;
            t.SetParent(_transform, false);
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
