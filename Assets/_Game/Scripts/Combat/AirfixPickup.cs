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
        /// <summary>Sarı: roket beklemesi sıfırlanır, 10 sn hızlı roket.</summary>
        Rockets,
        /// <summary>Kırmızı: 12 sn ateş hızı ve hasar ×2.</summary>
        SuperGun
    }

    /// <summary>
    /// Havada dönerek süzülen, parlayan Airfix parça kutusu. Oyuncu uçağı yarıçapa girince etkisini uygular, gizlenir ve
    /// _respawnTime saniye sonra yeniden belirir. Algılama mesafe karesiyle yapılır (fizik/trigger yok, GC yok).
    /// Görseli (kutu + kapak bandı + parlayan çekirdek) çalışma anında kendisi kurar.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AirfixPickup : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private const string RepairMessage = "TAMİR KUTUSU! +75 Can";
        private const string RocketsMessage = "ROKET PAKETİ! 10 sn hızlı roket";
        private const string SuperGunMessage = "SÜPER MAKİNELİ! 12 sn 2× ateş ve hasar";

        [SerializeField] private AirfixPickupKind _kind = AirfixPickupKind.Repair;
        [Tooltip("Boşsa sahnedeki AircraftController bulunur.")]
        [SerializeField] private AircraftController _player;

        [Header("Etki")]
        [SerializeField] private float _repairAmount = 75f;
        [SerializeField] private float _rocketDuration = 10f;
        [SerializeField] private float _superGunDuration = 12f;

        [Header("Davranış")]
        [SerializeField] private float _pickupRadius = 6f;
        [SerializeField] private float _respawnTime = 30f;
        [SerializeField] private float _size = 3f;
        [SerializeField] private float _spinSpeed = 90f;
        [SerializeField] private float _bobHeight = 0.8f;
        [SerializeField] private float _bobSpeed = 2f;
        [SerializeField] private float _emissionIntensity = 1.8f;

        /// <summary>Herhangi bir kutu toplandığında: tür, konum, ekran mesajı (görev HUD'u ve ses dinler).</summary>
        public static event Action<AirfixPickupKind, Vector3, string> Collected;

        private Transform _transform;
        private Transform _visual;
        private Transform _playerTransform;
        private WeaponSystem _weapons;
        private Renderer _coreRenderer;
        private MaterialPropertyBlock _block;
        private Vector3 _basePosition;
        private Color _color;
        private float _respawnTimer;
        private float _phase;

        public AirfixPickupKind Kind => _kind;
        public bool IsAvailable => _respawnTimer <= 0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Collected = null;
        }

        private void Awake()
        {
            _transform = transform;
            _basePosition = _transform.position;
            _block = new MaterialPropertyBlock();
            _phase = UnityEngine.Random.value * 10f;

            if (_player == null) _player = FindAnyObjectByType<AircraftController>();
            if (_player != null)
            {
                _playerTransform = _player.transform;
                _weapons = _player.GetComponent<WeaponSystem>();
            }

            _color = KindColor(_kind);
            BuildVisual();
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (_respawnTimer > 0f)
            {
                _respawnTimer -= dt;
                if (_respawnTimer <= 0f) _visual.gameObject.SetActive(true);
                return;
            }

            _phase += dt;
            float bob = Mathf.Sin(_phase * _bobSpeed) * _bobHeight;
            _transform.position = _basePosition + new Vector3(0f, bob, 0f);
            _visual.Rotate(0f, _spinSpeed * dt, 0f, Space.World);

            float glow = _emissionIntensity * (0.75f + 0.35f * Mathf.Sin(_phase * 4f));
            _coreRenderer.GetPropertyBlock(_block);
            _block.SetColor(EmissionColorId, _color * glow);
            _coreRenderer.SetPropertyBlock(_block);

            if (_player == null || _player.IsDestroyed) return;
            float radius = _pickupRadius + _size * 0.5f;
            if ((_playerTransform.position - _transform.position).sqrMagnitude > radius * radius) return;

            Collect();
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
                    if (_weapons != null) _weapons.ApplyRapidRockets(_rocketDuration);
                    message = RocketsMessage;
                    break;
                default:
                    if (_weapons != null) _weapons.ApplySuperGun(_superGunDuration);
                    message = SuperGunMessage;
                    break;
            }

            _respawnTimer = _respawnTime;
            _visual.gameObject.SetActive(false);
            Collected?.Invoke(_kind, _transform.position, message);
        }

        public static Color KindColor(AirfixPickupKind kind)
        {
            switch (kind)
            {
                case AirfixPickupKind.Repair: return new Color(0.2f, 0.95f, 0.3f);
                case AirfixPickupKind.Rockets: return new Color(1f, 0.82f, 0.12f);
                default: return new Color(1f, 0.18f, 0.12f);
            }
        }

        // ---------------------------------------------------------------- Görsel (Awake'te bir kez)

        private void BuildVisual()
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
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

            _visual = new GameObject("Visual").transform;
            _visual.SetParent(_transform, false);
            _visual.localRotation = Quaternion.Euler(18f, 0f, 12f);   // eğik duran maket kutusu

            float s = _size;
            CreatePart("Box", cube, boxMaterial, Vector3.zero, new Vector3(s, s * 0.7f, s * 0.8f));
            CreatePart("Band", cube, bandMaterial, Vector3.zero, new Vector3(s * 1.02f, s * 0.16f, s * 0.82f));   // Airfix bandı
            _coreRenderer = CreatePart("Core", cube, coreMaterial, Vector3.zero, new Vector3(s * 0.4f, s * 0.95f, s * 0.4f)).GetComponent<Renderer>();
            CreatePart("Glow", cube, coreMaterial, Vector3.zero, new Vector3(s * 1.04f, s * 0.06f, s * 0.84f));
        }

        private Transform CreatePart(string partName, Mesh mesh, Material material, Vector3 localPosition, Vector3 localScale)
        {
            var go = new GameObject(partName);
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
