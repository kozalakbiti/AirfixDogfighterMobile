using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Vurularak açılan kapı anahtarı. Duvara monte, kırmızı/sarı yanıp sönen ışıklı buton; oyuncu mermisi ya da roketi
    /// isabet edince yeşile döner ve bağlı kapı kanadı menteşesi etrafında yumuşakça odaya doğru açılır (en fazla 85°).
    /// Kapalıyken TargetRegistry'de olduğu için auto-aim ve roket kilidi anahtarı hedefleyebilir.
    /// Görseli (ahşap plaka + yanan buton) çalışma anında kendisi kurar; sahnede yalnızca bu bileşen + kapı referansı gerekir.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DoorSwitchTarget : MonoBehaviour, ITargetable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private const float MaxOpenAngle = 85f;

        [Header("Kapı")]
        [Tooltip("Açılınca menteşesi etrafında odaya doğru dönen kapı kanadı.")]
        [SerializeField] private Transform _door;
        [Tooltip("En fazla açılma açısı; kanat duvardan dışarı taşmasın diye 85° ile sınırlıdır.")]
        [SerializeField, Range(10f, MaxOpenAngle)] private float _openAngle = MaxOpenAngle;
        [SerializeField] private float _openDuration = 1.6f;
        [SerializeField] private string _openMessage = "Kapı Açıldı!";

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

        /// <summary>Herhangi bir anahtar açıldığında (görev sistemi ve ses dinler).</summary>
        public static event Action<DoorSwitchTarget> Activated;

        private Transform _transform;
        private Renderer _buttonRenderer;
        private Collider _collider;
        private MaterialPropertyBlock _block;
        private Vector3 _doorClosedPosition;
        private Quaternion _doorClosedRotation;
        private Vector3 _hinge;            // menteşe ekseninin dünya noktası (kanadın anahtara yakın dikey kenarı)
        private float _swingSign = 1f;     // serbest kenar odaya (anahtarın arkasına) doğru dönsün
        private bool _open;
        private bool _highlighted;
        private bool _registered;
        private float _doorProgress = -1f;   // <0: animasyon yok
        private float _pulseTime;

        public bool IsOpen => _open;
        public string OpenMessage => _openMessage;
        public bool IsAlive => !_open;
        public Vector3 AimPoint => _transform.position;
        public Vector3 Velocity => Vector3.zero;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Activated = null;
        }

        private void Awake()
        {
            _transform = transform;
            _block = new MaterialPropertyBlock();
            BuildVisual();

            if (_door != null)
            {
                LockClosed();
                SetupHinge();
            }
        }

        /// <summary>
        /// Kanat oyun başında tam kapalı başlar ve yalnızca bu bileşen tarafından açılır: kayıtlı kapalı duruş uygulanır;
        /// kapı paketinden gelebilecek Animator/Animation ve paket script'leri kapatılır, Rigidbody'ler kinematik yapılır
        /// (açılmadan önce kendi kendine kapanma/sallanma hareketi olmasın).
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
        /// arkasına (konaktan odaya, yani anahtarın baktığı yönün tersine) gideceği şekilde seçilir.
        /// </summary>
        private void SetupHinge()
        {
            _doorClosedPosition = _door.position;
            _doorClosedRotation = _door.rotation;
            float invert = _invertSwing ? -1f : 1f;

            if (_hingeIsPivot)
            {
                // DoorHinge: pivot = menteşe ekseni; yön editörde odanın gerçek merkezine göre hesaplandı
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

            Vector3 free = -tangent * side;                                 // menteşeden serbest kenara
            Vector3 intoRoom = Vector3.ProjectOnPlane(-_transform.forward, Vector3.up);
            Vector3 swung = Quaternion.AngleAxis(MaxOpenAngle, Vector3.up) * free;
            _swingSign = (Vector3.Dot(swung, intoRoom) >= 0f ? 1f : -1f) * invert;
        }

        private void OnEnable()
        {
            if (!_open) Register();
        }

        private void OnDisable()
        {
            Unregister();
        }

        /// <summary>Görev sistemi: anahtarı daha hızlı ve parlak yanıp söndürür.</summary>
        public void SetHighlighted(bool highlighted)
        {
            _highlighted = highlighted;
        }

        public void TakeDamage(float amount, Vector3 point, Vector3 normal)
        {
            if (_open) return;
            CombatFx.PlaySparks(point, normal, 10);
            Activate();
        }

        private void Activate()
        {
            _open = true;
            Unregister();
            ApplyButtonColor(_openColor, _emissionIntensity);
            if (_door != null) _doorProgress = 0f;
            Activated?.Invoke(this);
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (!_open)
            {
                _pulseTime += dt * (_highlighted ? 7f : 3f);
                float pulse = 0.5f + 0.5f * Mathf.Sin(_pulseTime);
                Color color = Color.Lerp(_idleColorA, _idleColorB, pulse);
                ApplyButtonColor(color, _emissionIntensity * (_highlighted ? 1.2f + pulse : 0.7f + 0.5f * pulse));
                return;
            }

            if (_doorProgress < 0f)
            {
                enabled = false;   // açık ve animasyon bitti: Update durur
                return;
            }

            _doorProgress = Mathf.Min(1f, _doorProgress + dt / Mathf.Max(0.05f, _openDuration));
            float angle = Mathf.Min(_openAngle, MaxOpenAngle) * Mathf.SmoothStep(0f, 1f, _doorProgress) * _swingSign;
            Quaternion swing = Quaternion.AngleAxis(angle, Vector3.up);
            _door.SetPositionAndRotation(_hinge + swing * (_doorClosedPosition - _hinge), swing * _doorClosedRotation);

            if (_doorProgress >= 1f) _doorProgress = -1f;   // kanat açık kalır (collider'ı ile birlikte)
        }

        private void ApplyButtonColor(Color color, float intensity)
        {
            if (_buttonRenderer == null) return;
            _buttonRenderer.GetPropertyBlock(_block);
            _block.SetColor(BaseColorId, color);
            _block.SetColor(EmissionColorId, color * intensity);
            _buttonRenderer.SetPropertyBlock(_block);
        }

        private void Register()
        {
            if (_registered || _collider == null) return;
            _registered = true;
            DamageableRegistry.Register(_collider, this);
            TargetRegistry.Register(this);
        }

        private void Unregister()
        {
            if (!_registered) return;
            _registered = false;
            DamageableRegistry.Unregister(_collider);
            TargetRegistry.Unregister(this);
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

            var box = GetComponent<BoxCollider>();
            if (box == null) box = gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0f, 0.4f);
            box.size = new Vector3(_plateSize.x, _plateSize.y, 0.8f);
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
