using System;
using System.Collections.Generic;
using AirfixDogfighter.AI;
using AirfixDogfighter.Core;
using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Vurulunca kırılan ev eşyası (vazo, şişe, fincan, sürahi, kavanoz, lamba, tabak, çömlek). Sahne yüklenince
    /// BreakableRewardSystem adlarına göre otomatik ekler; sahneye elle eklenmesi gerekmez.
    /// Kırılınca: Renderer/Collider kapanır, havuzlanmış seramik parçaları + kıvılcım saçılır, Broken olayı (ses) tetiklenir ve
    /// kırılan yerden zıplayarak dönen bir ödül fırlar: %50 Altın Yıldız (+250), %25 Yeşil Tamir, %25 Sarı Roket / Kırmızı Süper Tüfek.
    /// Update'i yoktur; yalnızca TakeDamage ile çalışır.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BreakableProp : MonoBehaviour, IDamageable
    {
        [SerializeField] private float _health = 10f;

        /// <summary>Bir eşya kırıldığında (kırılma sesi).</summary>
        public static event Action<Vector3> Broken;
        /// <summary>Altın yıldız toplandığında (ses).</summary>
        public static event Action<Vector3> StarCollected;

        private Renderer[] _renderers;
        private Collider[] _colliders;
        private Bounds _bounds;
        private Color _color;
        private bool _broken;

        public bool IsAlive => !_broken;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Broken = null;
            StarCollected = null;
        }

        internal static void RaiseStarCollected(Vector3 position) => StarCollected?.Invoke(position);

        /// <summary>Otomatik dönüştürmede bir kez çağrılır (collider yoksa sınırlara BoxCollider eklenir).</summary>
        internal void Initialize(Renderer[] renderers, Bounds bounds)
        {
            _renderers = renderers;
            _bounds = bounds;
            _color = ReadColor(renderers);

            _colliders = GetComponentsInChildren<Collider>(false);
            if (_colliders.Length == 0)
            {
                var box = gameObject.AddComponent<BoxCollider>();
                box.center = transform.InverseTransformPoint(bounds.center);
                Vector3 scale = transform.lossyScale;
                box.size = new Vector3(SafeDiv(bounds.size.x, scale.x), SafeDiv(bounds.size.y, scale.y), SafeDiv(bounds.size.z, scale.z));
                _colliders = new Collider[] { box };
            }
            for (int i = 0; i < _colliders.Length; i++) DamageableRegistry.Register(_colliders[i], this);
        }

        private void OnDestroy()
        {
            if (_colliders == null) return;
            for (int i = 0; i < _colliders.Length; i++) DamageableRegistry.Unregister(_colliders[i]);
        }

        public void TakeDamage(float amount, Vector3 point, Vector3 normal)
        {
            if (_broken || amount <= 0f) return;

            _health -= amount;
            CombatFx.PlaySparks(point, normal, 4);
            if (_health <= 0f) Break(point, normal);
        }

        private void Break(Vector3 point, Vector3 normal)
        {
            _broken = true;
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null) _renderers[i].enabled = false;
            }
            for (int i = 0; i < _colliders.Length; i++)
            {
                DamageableRegistry.Unregister(_colliders[i]);
                if (_colliders[i] != null) _colliders[i].enabled = false;
            }

            CombatFx.PlaySparks(point, normal, 14);
            BreakableRewardSystem system = BreakableRewardSystem.Instance;
            if (system != null)
            {
                system.SpawnShards(_bounds, _color);
                system.SpawnReward(new Vector3(_bounds.center.x, _bounds.max.y, _bounds.center.z));
            }
            Broken?.Invoke(_bounds.center);
        }

        private static float SafeDiv(float a, float b) => Mathf.Abs(b) > 0.0001f ? a / Mathf.Abs(b) : a;

        private static Color ReadColor(Renderer[] renderers)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                Material m = renderers[i].sharedMaterial;
                if (m == null) continue;
                if (m.HasProperty("_BaseColor")) return m.GetColor("_BaseColor");
                if (m.HasProperty("_Color")) return m.GetColor("_Color");
            }
            return new Color(0.9f, 0.88f, 0.82f);
        }
    }

    /// <summary>
    /// Kırılabilir eşya sistemi (sahne başına bir tane, kendiliğinden kurulur):
    ///  • Sahne yüklenince adında Vase/Bottle/Cup/Pitcher/Jar/Lamp/Plate/Pot geçen küçük eşyaları BreakableProp'a çevirir
    ///    (Işık içeren lambalar sinematik aydınlatma bozulmasın diye atlanır).
    ///  • Havuzlanmış seramik parçaları ve zıplayan ödül taşıyıcılarını tek Update'te simüle eder (GC yok).
    ///  • Altın yıldızı kendisi yönetir; tamir/roket/süper tüfek ödülleri iniş noktasında AirfixPickup olarak doğar
    ///    (tek seferlik: yeniden doğma süresi çok uzun).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BreakableRewardSystem : MonoBehaviour
    {
        private static readonly string[] Keywords = { "vase", "bottle", "cup", "pitcher", "jar", "lamp", "plate", "pot" };
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private const int ShardCount = 48;
        private const int ShardsPerBreak = 10;
        private const int CarrierCount = 8;
        private const float MaxPropExtent = 25f;     // 2.5 m'den büyük "Lamp/Pot" vb. (avize, saksı ağacı) kırılmaz
        private const float MinPropExtent = 0.2f;
        private const float Gravity = 40f;
        private const float StarScore = 250;
        private const float StarRadius = 7f;
        private const float StarLifetime = 25f;
        private const string StarMessage = "ALTIN YILDIZ! +250 Bonus Skor";

        // AirfixPickup'ın özel alanları ana kurulum öncesi (pasif GameObject'te) JsonUtility ile doldurulur
        private static readonly string[] PickupJson =
        {
            "{\"_kind\":0,\"_respawnTime\":1000000.0,\"_size\":2.4}",
            "{\"_kind\":1,\"_respawnTime\":1000000.0,\"_size\":2.4}",
            "{\"_kind\":2,\"_respawnTime\":1000000.0,\"_size\":2.4}",
        };

        private enum RewardKind { Star, Repair, Rockets, SuperGun }
        private enum CarrierState { Idle, Hopping, Waiting }

        private struct Shard
        {
            public Transform Transform;
            public Renderer Renderer;
            public Vector3 Velocity;
            public Vector3 Spin;
            public float Life;
        }

        private struct Carrier
        {
            public Transform Transform;
            public GameObject Star;
            public GameObject Box;
            public Renderer BoxRenderer;
            public CarrierState State;
            public RewardKind Kind;
            public Vector3 Velocity;
            public float StartY;
            public float Timer;
        }

        public static BreakableRewardSystem Instance { get; private set; }

        private Shard[] _shards;
        private int _nextShard;
        private Carrier[] _carriers;
        private MaterialPropertyBlock _block;
        private AircraftController _player;
        private Transform _playerTransform;

        // ---------------------------------------------------------------- Otomatik kurulum

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Hook()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Instance != null) return;
            var player = FindAnyObjectByType<AircraftController>();
            if (player == null) return;   // oyun sahnesi değil

            var go = new GameObject("BreakableRewardSystem");
            SceneManager.MoveGameObjectToScene(go, scene);
            var system = go.AddComponent<BreakableRewardSystem>();
            system._player = player;
            system._playerTransform = player.transform;
            int converted = system.ConvertProps(scene);
            Debug.Log("[Airfix] Kırılabilir eşya: " + converted);
        }

        private int ConvertProps(Scene scene)
        {
            var done = new HashSet<Transform>();
            int count = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    Transform target = FindPropRoot(r.transform);
                    if (target == null || done.Contains(target) || IsUnderConverted(target, done)) continue;
                    done.Add(target);

                    if (target.GetComponentInChildren<Light>(true) != null || target.GetComponentInParent<Light>(true) != null) continue;
                    if (target.GetComponentInParent<Rigidbody>(true) != null) continue;   // uçak, düşman, fizik objesi değil

                    Renderer[] renderers = target.GetComponentsInChildren<Renderer>(false);
                    if (!TryGetBounds(renderers, out Bounds bounds)) continue;
                    float extent = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                    if (extent > MaxPropExtent || extent < MinPropExtent) continue;

                    target.gameObject.AddComponent<BreakableProp>().Initialize(renderers, bounds);
                    count++;
                }
            }
            return count;
        }

        /// <summary>Renderer'dan 3 üst seviyeye kadar adı anahtar kelime içeren en üstteki obje.</summary>
        private static Transform FindPropRoot(Transform t)
        {
            Transform found = null;
            for (int depth = 0; t != null && depth < 4; depth++, t = t.parent)
            {
                if (NameMatches(t.name)) found = t;
            }
            return found;
        }

        private static bool IsUnderConverted(Transform t, HashSet<Transform> done)
        {
            for (Transform p = t.parent; p != null; p = p.parent)
            {
                if (done.Contains(p)) return true;
            }
            return false;
        }

        /// <summary>
        /// Kelime sınırlı eşleşme: "TeaPot", "Vase_01", "plates" eşleşir; "Spotlight", "Cupboard", "Pottery", "Lampshade" eşleşmez.
        /// </summary>
        private static bool NameMatches(string name)
        {
            for (int k = 0; k < Keywords.Length; k++)
            {
                string word = Keywords[k];
                int index = 0;
                while ((index = name.IndexOf(word, index, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    bool startOk = index == 0 || !char.IsLetter(name[index - 1]) || char.IsUpper(name[index]);
                    int end = index + word.Length;
                    if (end < name.Length && (name[end] == 's' || name[end] == 'S')) end++;   // çoğul
                    bool endOk = end >= name.Length || !char.IsLower(name[end]);
                    if (startOk && endOk) return true;
                    index++;
                }
            }
            return false;
        }

        private static bool TryGetBounds(Renderer[] renderers, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!renderers[i].enabled) continue;
                if (!any) { bounds = renderers[i].bounds; any = true; }
                else bounds.Encapsulate(renderers[i].bounds);
            }
            return any;
        }

        // ---------------------------------------------------------------- Havuzlar (Awake'te bir kez)

        private void Awake()
        {
            Instance = this;
            _block = new MaterialPropertyBlock();

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var shardMaterial = new Material(lit) { name = "Breakable_Shard" };
            shardMaterial.SetFloat("_Smoothness", 0.75f);

            var starMaterial = new Material(lit) { name = "Reward_Star" };
            starMaterial.EnableKeyword("_EMISSION");
            starMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            starMaterial.SetColor(BaseColorId, new Color(1f, 0.8f, 0.2f));
            starMaterial.SetColor(EmissionColorId, new Color(1f, 0.72f, 0.15f) * 2.2f);

            var boxMaterial = new Material(lit) { name = "Reward_Box" };
            boxMaterial.EnableKeyword("_EMISSION");
            boxMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;

            var shardRoot = new GameObject("Shards").transform;
            shardRoot.SetParent(transform, false);
            _shards = new Shard[ShardCount];
            for (int i = 0; i < ShardCount; i++)
            {
                Transform t = CreatePart("Shard", cube, shardMaterial, shardRoot, Vector3.zero, Vector3.one * 0.5f);
                t.gameObject.SetActive(false);
                _shards[i].Transform = t;
                _shards[i].Renderer = t.GetComponent<Renderer>();
            }

            _carriers = new Carrier[CarrierCount];
            for (int i = 0; i < CarrierCount; i++)
            {
                var carrier = new GameObject("RewardCarrier").transform;
                carrier.SetParent(transform, false);

                // 5 kollu yıldız: merkezden çıkan 5 ince kutu (XY düzleminde)
                var star = new GameObject("Star").transform;
                star.SetParent(carrier, false);
                for (int a = 0; a < 5; a++)
                {
                    Transform arm = CreatePart("Arm", cube, starMaterial, star, Vector3.zero, new Vector3(0.9f, 3.2f, 0.5f));
                    arm.localRotation = Quaternion.Euler(0f, 0f, a * 72f);
                    arm.localPosition = arm.localRotation * new Vector3(0f, 1.1f, 0f);
                }
                CreatePart("Core", cube, starMaterial, star, Vector3.zero, new Vector3(1.6f, 1.6f, 0.7f)).localRotation = Quaternion.Euler(0f, 0f, 45f);

                Transform box = CreatePart("Box", cube, boxMaterial, carrier, Vector3.zero, new Vector3(2.4f, 1.7f, 1.9f));
                carrier.gameObject.SetActive(false);

                _carriers[i].Transform = carrier;
                _carriers[i].Star = star.gameObject;
                _carriers[i].Box = box.gameObject;
                _carriers[i].BoxRenderer = box.GetComponent<Renderer>();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- Kırılma

        internal void SpawnShards(Bounds bounds, Color color)
        {
            float size = Mathf.Clamp(Mathf.Max(bounds.size.x, bounds.size.z) * 0.22f, 0.25f, 1.4f);
            for (int n = 0; n < ShardsPerBreak; n++)
            {
                ref Shard s = ref _shards[_nextShard];
                _nextShard = (_nextShard + 1) % ShardCount;

                Vector3 offset = new Vector3(UnityEngine.Random.Range(-0.5f, 0.5f) * bounds.size.x,
                                             UnityEngine.Random.Range(-0.3f, 0.5f) * bounds.size.y,
                                             UnityEngine.Random.Range(-0.5f, 0.5f) * bounds.size.z);
                Vector3 outward = offset.sqrMagnitude > 0.0001f ? offset.normalized : Vector3.up;
                s.Velocity = outward * UnityEngine.Random.Range(6f, 14f) + Vector3.up * UnityEngine.Random.Range(8f, 16f);
                s.Spin = UnityEngine.Random.insideUnitSphere * 720f;
                s.Life = UnityEngine.Random.Range(0.9f, 1.4f);
                s.Transform.SetPositionAndRotation(bounds.center + offset, UnityEngine.Random.rotationUniform);
                s.Transform.localScale = new Vector3(size, size * UnityEngine.Random.Range(0.3f, 0.8f), size * UnityEngine.Random.Range(0.5f, 1f));

                _block.Clear();
                _block.SetColor(BaseColorId, color * UnityEngine.Random.Range(0.85f, 1.1f));
                s.Renderer.SetPropertyBlock(_block);
                s.Transform.gameObject.SetActive(true);
            }
        }

        /// <summary>%50 yıldız, %25 tamir, %25 roket ya da süper tüfek (yarı yarıya).</summary>
        internal void SpawnReward(Vector3 origin)
        {
            float roll = UnityEngine.Random.value;
            RewardKind kind = roll < 0.5f ? RewardKind.Star
                : roll < 0.75f ? RewardKind.Repair
                : UnityEngine.Random.value < 0.5f ? RewardKind.Rockets : RewardKind.SuperGun;

            int index = -1;
            for (int i = 0; i < _carriers.Length; i++)
            {
                if (_carriers[i].State == CarrierState.Idle) { index = i; break; }
            }
            if (index < 0) return;   // aynı anda 8'den fazla ödül havada değil

            ref Carrier c = ref _carriers[index];
            c.Kind = kind;
            c.State = CarrierState.Hopping;
            c.StartY = origin.y;
            c.Timer = 0f;
            Vector2 lateral = UnityEngine.Random.insideUnitCircle * 5f;
            c.Velocity = new Vector3(lateral.x, 26f, lateral.y);
            c.Transform.position = origin;
            c.Star.SetActive(kind == RewardKind.Star);
            c.Box.SetActive(kind != RewardKind.Star);
            if (kind != RewardKind.Star)
            {
                Color color = AirfixPickup.KindColor(ToPickupKind(kind));
                _block.Clear();
                _block.SetColor(BaseColorId, color);
                _block.SetColor(EmissionColorId, color * 1.6f);
                c.BoxRenderer.SetPropertyBlock(_block);
            }
            c.Transform.gameObject.SetActive(true);
        }

        // ---------------------------------------------------------------- Simülasyon

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            for (int i = 0; i < _shards.Length; i++)
            {
                ref Shard s = ref _shards[i];
                if (s.Life <= 0f) continue;
                s.Life -= dt;
                if (s.Life <= 0f)
                {
                    s.Transform.gameObject.SetActive(false);
                    continue;
                }
                s.Velocity.y -= Gravity * dt;
                s.Transform.position += s.Velocity * dt;
                s.Transform.Rotate(s.Spin * dt, Space.Self);
            }

            for (int i = 0; i < _carriers.Length; i++)
            {
                ref Carrier c = ref _carriers[i];
                if (c.State == CarrierState.Idle) continue;
                c.Timer += dt;

                if (c.State == CarrierState.Hopping)
                {
                    // Yukarı zıplar, dönerek iner; kırılan yerin ~7 birim üstünde (uçağın alabileceği yükseklik) durur
                    c.Velocity.y -= Gravity * dt;
                    c.Transform.position += c.Velocity * dt;
                    c.Transform.Rotate(0f, 540f * dt, 0f, Space.World);
                    if (c.Velocity.y < 0f && c.Transform.position.y <= c.StartY + 7f) Land(ref c);
                    continue;
                }

                // Bekleyen yıldız: döner, süzülür, oyuncu yakınsa toplanır
                c.Transform.Rotate(0f, 180f * dt, 0f, Space.World);
                c.Transform.position += new Vector3(0f, Mathf.Sin(c.Timer * 2.5f) * 0.8f * dt, 0f);
                bool collect = _player != null && !_player.IsDestroyed &&
                               (_playerTransform.position - c.Transform.position).sqrMagnitude <= StarRadius * StarRadius;
                if (collect)
                {
                    DogfightScore.AddScore((int)StarScore);
                    MissionManager.Notify(StarMessage);
                    BreakableProp.RaiseStarCollected(c.Transform.position);
                }
                if (collect || c.Timer >= StarLifetime) Release(ref c);
            }
        }

        private void Land(ref Carrier c)
        {
            if (c.Kind == RewardKind.Star)
            {
                c.State = CarrierState.Waiting;
                c.Timer = 0f;
                return;
            }

            SpawnPickup(ToPickupKind(c.Kind), c.Transform.position);
            Release(ref c);
        }

        private static void Release(ref Carrier c)
        {
            c.State = CarrierState.Idle;
            c.Transform.gameObject.SetActive(false);
        }

        /// <summary>Mevcut AirfixPickup sistemiyle tek seferlik kutu (nadir: yalnızca eşya kırıldığında).</summary>
        private static void SpawnPickup(AirfixPickupKind kind, Vector3 position)
        {
            var go = new GameObject("Reward_" + kind);
            go.SetActive(false);   // Awake, alanlar doldurulana kadar beklesin
            go.transform.position = position;
            var pickup = go.AddComponent<AirfixPickup>();
            JsonUtility.FromJsonOverwrite(PickupJson[(int)kind], pickup);
            go.SetActive(true);
        }

        private static AirfixPickupKind ToPickupKind(RewardKind kind)
        {
            switch (kind)
            {
                case RewardKind.Rockets: return AirfixPickupKind.Rockets;
                case RewardKind.SuperGun: return AirfixPickupKind.SuperGun;
                default: return AirfixPickupKind.Repair;
            }
        }

        private static Transform CreatePart(string partName, Mesh mesh, Material material, Transform parent, Vector3 localPosition, Vector3 localScale)
        {
            var go = new GameObject(partName);
            Transform t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = localPosition;
            t.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return t;
        }
    }
}
