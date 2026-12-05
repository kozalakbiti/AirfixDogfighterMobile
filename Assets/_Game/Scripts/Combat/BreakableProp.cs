using System;
using System.Collections.Generic;
using AirfixDogfighter.AI;
using AirfixDogfighter.Core;
using AirfixDogfighter.Flight;
using AirfixDogfighter.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Vurulunca kırılan ev eşyası (vazo, şişe, fincan, kupa, kase, sürahi, kavanoz, lamba, tabak, çömlek). Sahne yüklenince
    /// BreakableRewardSystem adlarına göre otomatik ekler; editör kurucusunun yerleştirdiği seramikler (Ancient Pots / Mugs,
    /// Bowls and Plates) bileşeni hazır getirir ve Awake'te kendini kurar.
    /// Kırılınca: Renderer/Collider kapanır, havuzlanmış seramik parçaları + kıvılcım saçılır, Broken olayı (porselen kırılma
    /// sesi) tetiklenir ve kırılan yerden zıplayarak dönen bir ödül fırlar (bkz. BreakableRewardSystem.SpawnReward).
    /// Update'i yoktur; yalnızca TakeDamage ile çalışır.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BreakableProp : MonoBehaviour, IDamageable
    {
        [SerializeField] private float _health = 10f;
        [Tooltip("Kırık parça rengi (alfa 0 = materyalin ana renginden okunur). Dokulu seramiklerde editör kurucusu atar.")]
        [SerializeField] private Color _shardColor = Color.clear;
        [Tooltip("Editör kurucusu yerleştirdi: Awake'te kendi Renderer/Collider'larıyla kurulur (çalışma anı dönüştürmesi atlar).")]
        [SerializeField] private bool _preplaced;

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

        /// <summary>Kırılabilir eşya collider'larının katmanları (WeaponSystem isabet maskesine eklenir: LayerMask engeli olmaz).</summary>
        public static int HitLayers { get; private set; }

        private const float MinHitBoxSize = 0.8f;   // ince tabaklar: hızlı mermi/uçak ıskalamasın
        private const string HitBoxName = "BreakableHitBox";
        private static int s_playerLayer = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Broken = null;
            StarCollected = null;
            HitLayers = 0;
            s_playerLayer = -1;
        }

        internal static void RaiseStarCollected(Vector3 position) => StarCollected?.Invoke(position);

        private void Awake()
        {
            if (!_preplaced) return;   // otomatik dönüştürmede Initialize'ı sistem çağırır
            Renderer[] renderers = GetComponentsInChildren<Renderer>(false);
            bool any = false;
            Bounds bounds = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!renderers[i].enabled) continue;
                if (!any) { bounds = renderers[i].bounds; any = true; }
                else bounds.Encapsulate(renderers[i].bounds);
            }
            if (!any) bounds = new Bounds(transform.position, Vector3.one);
            Initialize(renderers, bounds);
        }

        /// <summary>
        /// Kurulumda bir kez çağrılır (yükleme anı; sıcak yol değil). Eşyanın kendisinde/alt objelerinde görselle örtüşen, açık,
        /// katı (trigger olmayan) ve uçakla çarpışabilen bir collider yoksa görsel sınırlara tam oturan katı bir BoxCollider
        /// (dünya eksenli alt obje, Default katman, en ince kenar ≥ 0.8 birim) eklenir. Böylece mermi/roket ışınları ve uçak
        /// gövdesi eşyadan geçmez; collider'ı yanlış yerde kalmış eski sahneler de çalışma anında düzelir.
        /// </summary>
        internal void Initialize(Renderer[] renderers, Bounds bounds)
        {
            _renderers = renderers;
            _bounds = bounds;
            _color = _shardColor.a > 0f ? _shardColor : ReadColor(renderers);

            Bounds probe = bounds;
            probe.Expand(0.5f);
            int playerLayer = PlayerLayer();
            Collider[] found = GetComponentsInChildren<Collider>(false);
            int usable = 0;
            for (int i = 0; i < found.Length; i++)
            {
                Collider c = found[i];
                bool ok = c.enabled && !c.isTrigger && c.bounds.Intersects(probe) && c.gameObject.name != HitBoxName &&
                          c.gameObject.layer != AirfixPickup.IgnoreRaycastLayer &&   // silah ışınları bu katmanı görmez
                          !(c is MeshCollider mc && mc.sharedMesh == null) &&
                          (playerLayer < 0 || !Physics.GetIgnoreLayerCollision(c.gameObject.layer, playerLayer));
                if (ok) found[usable++] = c;
                else if (c.gameObject.name == HitBoxName) c.enabled = false;   // önceki kurulumdan kalan, yeniden kurulur
            }

            if (usable == 0)
            {
                _colliders = new Collider[] { CreateHitBox(bounds) };
            }
            else
            {
                _colliders = new Collider[usable];
                Array.Copy(found, _colliders, usable);
            }

            for (int i = 0; i < _colliders.Length; i++)
            {
                DamageableRegistry.Register(_colliders[i], this);
                HitLayers |= 1 << _colliders[i].gameObject.layer;
            }
        }

        private BoxCollider CreateHitBox(Bounds bounds)
        {
            var go = new GameObject(HitBoxName);
            go.layer = 0;   // Default: tüm silah maskeleri ve uçak çarpışması bu katmanı görür
            Transform t = go.transform;
            t.SetParent(transform, false);
            t.SetPositionAndRotation(bounds.center, Quaternion.identity);
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = false;
            Vector3 scale = t.lossyScale;
            Vector3 size = new Vector3(Mathf.Max(MinHitBoxSize, bounds.size.x), Mathf.Max(MinHitBoxSize, bounds.size.y), Mathf.Max(MinHitBoxSize, bounds.size.z));
            box.size = new Vector3(SafeDiv(size.x, scale.x), SafeDiv(size.y, scale.y), SafeDiv(size.z, scale.z));
            box.center = Vector3.zero;
            return box;
        }

        /// <summary>Oyuncu uçağının katmanı (sahne başına bir kez aranır; katman çarpışma matrisi kontrolü için).</summary>
        private static int PlayerLayer()
        {
            if (s_playerLayer < 0)
            {
                AircraftController player = FindAnyObjectByType<AircraftController>();
                if (player != null) s_playerLayer = player.gameObject.layer;
            }
            return s_playerLayer;
        }

        /// <summary>Uçak gövdesi çarptı: eşya anında kırılır (uçak sekmez, hasar almaz) ve ödül fırlar.</summary>
        public void Shatter(Vector3 point, Vector3 normal)
        {
            if (_broken) return;
            _health = 0f;
            Break(point, normal);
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
            // Sistem her kırılmada garanti: sahne yüklenirken kurulmamışsa burada kurulur (ödül mutlaka fırlar)
            BreakableRewardSystem system = BreakableRewardSystem.EnsureInstance(gameObject.scene);
            system.SpawnShards(_bounds, _color);
            system.SpawnReward(new Vector3(_bounds.center.x, _bounds.max.y, _bounds.center.z));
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
    ///  • Sahne yüklenince adında Vase/Bottle/Cup/Mug/Bowl/Pitcher/Jar/Lamp/Plate/Pot geçen küçük eşyaları BreakableProp'a
    ///    çevirir (Işık içeren lambalar sinematik aydınlatma bozulmasın diye atlanır; editörde yerleştirilenler zaten hazırdır).
    ///  • Ganimet YALNIZCA buradan çıkar (sahnede sabit/periyodik kutu yok). Her kırılmada gerçek rastgele tohumlu seçim:
    ///    %52 Teknoloji Yıldızı (Müttefik uçakta altın yıldız, Japon Zero'da kırmızı-altın amblem; 1–3 adet etrafa saçılır;
    ///    her biri TechLevelManager'a +1 ve +250 skor), %16 Tamir Kutusu, %16 Yakıt Bidonu (+%35), %16 Cephane / Roket (1 adet).
    ///  • Ödüller Rigidbody + sekmeli PhysicsMaterial (0.65) ile yukarı/yana fırlar, birkaç kez sekip zemine/masaya düşer,
    ///    durunca kinematik olup kendi ekseninde döner. Yıldız taşıyıcıları ve kutular havuzlanır (Instantiate/Destroy döngüsü yok).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BreakableRewardSystem : MonoBehaviour
    {
        private static readonly string[] Keywords = { "vase", "bottle", "cup", "mug", "bowl", "pitcher", "jar", "lamp", "plate", "pot" };
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private const int ZeroModelIndex = 1;        // GameSettings.PlaneModelNames: Spitfire, Zero, P-38 Lightning
        private const float StarWeight = 0.52f;
        private const float RepairWeight = 0.16f;
        private const float FuelWeight = 0.16f;      // kalan %16: cephane / roket paketi

        private const int ShardCount = 64;
        private const int ShardsPerBreak = 10;
        private const int CarrierCount = 32;         // aynı anda yerde/havada en çok 32 yıldız (dolarsa en eskisi geri alınır)
        private const int MinStars = 1;
        private const int MaxStarsExclusive = 4;     // Random.Range(1, 4): 1–3 yıldız
        private const float MaxPropExtent = 25f;     // 2.5 m'den büyük "Lamp/Pot" vb. (avize, saksı ağacı) kırılmaz
        private const float MinPropExtent = 0.2f;
        private const float Gravity = 40f;
        private const float StarScore = 250;
        private const float StarRadius = 7f;
        private const float StarPickupHeight = 16f;  // yerdeki yıldız: üstünden bu yükseklikte geçen uçak da toplar
        private const float StarColliderRadius = 2f;
        private const float StarModelSize = 4.6f;    // 3D yıldızın en uzun kenarı (eski kutu yıldız ≈ 4.4–5)
        private const float EmblemModelSize = 4.4f;
        private const float StarSpin = 70f;
        private const float StarAirSpin = 480f;
        private const float RewardBounciness = 0.65f;
        private const float SettleSpeed = 0.6f;
        private const float SettleTime = 0.35f;
        private const float MaxFlightTime = 6f;
        private const string StarMessage = "TEKNOLOJİ YILDIZI! +1";
        private const string EmblemMessage = "TEKNOLOJİ AMBLEMİ! +1";

        // AirfixPickup'ın özel alanları ana kurulum öncesi (pasif GameObject'te) JsonUtility ile doldurulur
        // (dizin = AirfixPickupKind: Repair, Rockets, SuperGun, Fuel). _fromBreakable: yalnızca bu kutular yaşar.
        private static readonly string[] PickupJson =
        {
            "{\"_kind\":0,\"_fromBreakable\":true,\"_size\":2.4}",
            "{\"_kind\":1,\"_fromBreakable\":true,\"_size\":2.4}",
            "{\"_kind\":2,\"_fromBreakable\":true,\"_size\":2.4}",
            "{\"_kind\":3,\"_fromBreakable\":true,\"_size\":2.4,\"_fuelAmount\":0.35}",
        };

        private enum RewardKind { Star, Repair, Fuel, Rockets }
        private enum CarrierState { Idle, Flying, Resting }

        private struct Shard
        {
            public Transform Transform;
            public Renderer Renderer;
            public Vector3 Velocity;
            public Vector3 Spin;
            public float Life;
        }

        /// <summary>Fizikli yıldız/amblem: Rigidbody + SphereCollider (sekmeli) + dönen görsel.</summary>
        private struct Carrier
        {
            public Transform Transform;
            public Transform Visual;
            public Rigidbody Body;
            public Collider Collider;
            public CarrierState State;
            public Vector3 LaunchPoint;
            public float Timer;        // fırlatıldığından beri (en eskiyi geri almak için)
            public float SlowTime;
        }

        public static BreakableRewardSystem Instance { get; private set; }

        /// <summary>
        /// Radar için: sahnedeki toplanmamış ödüllerin konumlarını verilen dizilere yazar (allocation yok).
        /// isStar[i] = true → yıldız/amblem, false → güç kutusu (onarım, yakıt, cephane). Yazılan adet döner.
        /// </summary>
        public int CopyRewardPositions(Vector3[] positions, bool[] isStar)
        {
            int count = 0, max = Mathf.Min(positions.Length, isStar.Length);
            if (_carriers != null)
            {
                for (int i = 0; i < _carriers.Length && count < max; i++)
                {
                    if (_carriers[i].State == CarrierState.Idle) continue;
                    positions[count] = _carriers[i].Transform.position;
                    isStar[count++] = true;
                }
            }
            for (int i = 0; i < _pickupPool.Count && count < max; i++)
            {
                AirfixPickup p = _pickupPool[i];
                if (p == null || !p.gameObject.activeSelf) continue;
                positions[count] = p.transform.position;
                isStar[count++] = false;
            }
            return count;
        }

        private Shard[] _shards;
        private int _nextShard;
        private Carrier[] _carriers;
        private MaterialPropertyBlock _block;
        private AircraftController _player;
        private Transform _playerTransform;
        private bool _axisEmblem;     // seçili uçak Japon Zero: yıldız yerine kırmızı-altın amblem
        private System.Random _rng;   // gerçek rastgele tohum: her oyunda/kırılmada farklı ödül
        private readonly List<AirfixPickup> _pickupPool = new List<AirfixPickup>(16);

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

            BreakableRewardSystem system = Create(scene, player);
            int converted = system.ConvertProps(scene);
            Debug.Log("[Airfix] Kırılabilir eşya: " + converted + " dönüştürüldü, " + FindObjectsByType<BreakableProp>(FindObjectsSortMode.None).Length + " toplam");
        }

        /// <summary>Kırılma anında sistem yoksa (ör. sahne olayı kaçırıldıysa) kurar; nadir, yalnızca ilk kırılmada.</summary>
        internal static BreakableRewardSystem EnsureInstance(Scene scene)
        {
            if (Instance != null) return Instance;
            return Create(scene, FindAnyObjectByType<AircraftController>());
        }

        private static BreakableRewardSystem Create(Scene scene, AircraftController player)
        {
            var go = new GameObject("BreakableRewardSystem");
            if (scene.IsValid() && scene.isLoaded) SceneManager.MoveGameObjectToScene(go, scene);
            var system = go.AddComponent<BreakableRewardSystem>();
            system._player = player;
            system._playerTransform = player != null ? player.transform : null;
            system.EnsurePools();   // Awake yarıda kaldıysa / çalışmadıysa havuzlar burada kurulur (null _carriers → NRE olmaz)
            // Yıldızlar uçak gövdesine çarpmasın (uçağı sektirmesin); kurulumda bir kez
            if (system._carriers != null)
            {
                for (int i = 0; i < system._carriers.Length; i++) AirfixPickup.IgnorePlayer(system._carriers[i].Collider, player);
            }
            return system;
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
                    if (target.GetComponentInParent<BreakableProp>(true) != null) continue;   // editörde yerleştirilmiş, kendini kurar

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

        /// <summary>Bu ad oyun başında kırılabilir eşyaya dönüştürülür mü? (Editör: static batching'den hariç tutmak için.)</summary>
        public static bool IsBreakableName(string name) => NameMatches(name);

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
            EnsurePools();
        }

        /// <summary>
        /// Havuzları bir kez kurar (idempotent). Eskiden Awake'teki kurulum bir istisnayla yarıda kalırsa (ör. derlemede
        /// Shader.Find null → new Material(null)) _carriers null kalıyor ve FixedUpdate her karede NullReferenceException
        /// atıyordu. Artık shader için yedek var, diziler en sonda atanır ve kırılma / simülasyon girişleri bunu çağırır.
        /// </summary>
        private void EnsurePools()
        {
            if (_carriers != null && _shards != null) return;
            if (_block == null) _block = new MaterialPropertyBlock();

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) lit = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (lit == null) lit = Shader.Find("Universal Render Pipeline/Unlit");
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var shardMaterial = new Material(lit) { name = "Breakable_Shard" };
            shardMaterial.SetFloat("_Smoothness", 0.75f);

            var starMaterial = new Material(lit) { name = "Reward_Star" };
            starMaterial.EnableKeyword("_EMISSION");
            starMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            starMaterial.SetColor(BaseColorId, new Color(1f, 0.8f, 0.2f));
            starMaterial.SetColor(EmissionColorId, new Color(1f, 0.72f, 0.15f) * 2.2f);

            // Gerçek rastgele tohum (saat + GUID): her oyun ve her kırılma farklı ödül dizisi üretir
            _rng = new System.Random(Environment.TickCount ^ Guid.NewGuid().GetHashCode());

            // Japon Zero seçiliyse teknoloji ödülü kırmızı disk + altın çerçeveli amblem (Müttefik uçaklarda altın yıldız)
            _axisEmblem = GameSettings.PlaneModel == ZeroModelIndex;
            Material emblemRed = null;
            Mesh cylinder = null;
            if (_axisEmblem)
            {
                cylinder = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
                emblemRed = new Material(lit) { name = "Reward_EmblemRed" };
                emblemRed.EnableKeyword("_EMISSION");
                emblemRed.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                emblemRed.SetColor(BaseColorId, new Color(0.85f, 0.06f, 0.05f));
                emblemRed.SetColor(EmissionColorId, new Color(1f, 0.08f, 0.04f) * 1.8f);
            }

            // Blender modelleri: altın havacılık yıldızı / kırmızı-altın çerçeveli Mihver haçı (yoksa eski kutu-yıldız)
            RewardModelLibrary library = RewardModelLibrary.Load();
            RewardModelLibrary.Entry model = default;
            bool useModel = library != null && (model = _axisEmblem ? library.AxisCross : library.Star).IsValid;

            var shardRoot = new GameObject("Shards").transform;
            shardRoot.SetParent(transform, false);
            var shards = new Shard[ShardCount];
            for (int i = 0; i < ShardCount; i++)
            {
                Transform t = CreatePart("Shard", cube, shardMaterial, shardRoot, Vector3.zero, Vector3.one * 0.5f);
                t.gameObject.SetActive(false);
                shards[i].Transform = t;
                shards[i].Renderer = t.GetComponent<Renderer>();
            }

            var carriers = new Carrier[CarrierCount];
            for (int i = 0; i < CarrierCount; i++)
            {
                var carrier = new GameObject("RewardCarrier").transform;
                carrier.SetParent(transform, false);

                var star = new GameObject(_axisEmblem ? "Emblem" : "Star").transform;
                star.SetParent(carrier, false);
                if (useModel)
                {
                    RewardModelLibrary.Spawn(model, star, _axisEmblem ? EmblemModelSize : StarModelSize, AirfixPickup.IgnoreRaycastLayer, out _);
                }
                else if (_axisEmblem)
                {
                    // Amblem: altın çerçeve diski + önünde/arkasında taşan kırmızı disk + 4 altın kısa kol (XY düzleminde)
                    Quaternion face = Quaternion.Euler(90f, 0f, 0f);
                    CreatePart("Rim", cylinder, starMaterial, star, Vector3.zero, new Vector3(4.4f, 0.25f, 4.4f)).localRotation = face;
                    CreatePart("Disc", cylinder, emblemRed, star, Vector3.zero, new Vector3(3.3f, 0.4f, 3.3f)).localRotation = face;
                    for (int a = 0; a < 4; a++)
                    {
                        Transform arm = CreatePart("Ray", cube, starMaterial, star, Vector3.zero, new Vector3(0.55f, 1.3f, 0.45f));
                        arm.localRotation = Quaternion.Euler(0f, 0f, a * 90f + 45f);
                        arm.localPosition = arm.localRotation * new Vector3(0f, 2.6f, 0f);
                    }
                }
                else
                {
                    // 5 kollu yıldız: merkezden çıkan 5 ince kutu (XY düzleminde)
                    for (int a = 0; a < 5; a++)
                    {
                        Transform arm = CreatePart("Arm", cube, starMaterial, star, Vector3.zero, new Vector3(0.9f, 3.2f, 0.5f));
                        arm.localRotation = Quaternion.Euler(0f, 0f, a * 72f);
                        arm.localPosition = arm.localRotation * new Vector3(0f, 1.1f, 0f);
                    }
                    CreatePart("Core", cube, starMaterial, star, Vector3.zero, new Vector3(1.6f, 1.6f, 0.7f)).localRotation = Quaternion.Euler(0f, 0f, 45f);
                }

                // Fizik: sekmeli küre (yıldızın dış yarıçapı), dönüşü kilitli; Ignore Raycast katmanı (mermi/kamera görmez)
                SetLayerRecursive(carrier, AirfixPickup.IgnoreRaycastLayer);
                var sphere = carrier.gameObject.AddComponent<SphereCollider>();
                sphere.radius = StarColliderRadius;
                sphere.sharedMaterial = AirfixPickup.BouncyMaterial(RewardBounciness);
                var body = carrier.gameObject.AddComponent<Rigidbody>();
                body.useGravity = true;
                body.mass = 0.3f;
                body.linearDamping = 0.05f;
                body.freezeRotation = true;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                body.isKinematic = true;
                carrier.gameObject.SetActive(false);

                carriers[i].Transform = carrier;
                carriers[i].Visual = star;
                carriers[i].Body = body;
                carriers[i].Collider = sphere;
            }

            _shards = shards;
            _carriers = carriers;
        }

        private static void SetLayerRecursive(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayerRecursive(t.GetChild(i), layer);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- Kırılma

        internal void SpawnShards(Bounds bounds, Color color)
        {
            EnsurePools();
            if (_shards == null) return;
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

        /// <summary>
        /// Her kırılmada gerçek rastgele tohumlu ağırlıklı seçim: %52 Teknoloji Yıldızı/Amblemi → 1–3 adet (Random.Range(1, 4)
        /// eşdeğeri) etrafa saçılır; %16 Tamir, %16 Yakıt Bidonu, %16 Cephane/Roket → yalnızca 1 adet. Hepsi fizikle fırlar.
        /// </summary>
        internal void SpawnReward(Vector3 origin)
        {
            EnsurePools();
            if (_carriers == null || _rng == null) return;
            double roll = _rng.NextDouble();
            RewardKind kind = roll < StarWeight ? RewardKind.Star
                : roll < StarWeight + RepairWeight ? RewardKind.Repair
                : roll < StarWeight + RepairWeight + FuelWeight ? RewardKind.Fuel
                : RewardKind.Rockets;

            Vector3 spawn = origin + Vector3.up * 1.2f;
            if (kind != RewardKind.Star)
            {
                AirfixPickup pickup = GetPickup(ToPickupKind(kind), spawn);
                pickup.Launch(spawn, RandomLaunchVelocity((float)_rng.NextDouble() * 360f));
                return;
            }

            int count = _rng.Next(MinStars, MaxStarsExclusive);
            float baseYaw = (float)_rng.NextDouble() * 360f;
            for (int n = 0; n < count; n++)
            {
                // Yıldızlar birbirinden ayrı yönlere saçılsın: eşit açı aralığı + rastgele sapma
                LaunchStar(spawn, RandomLaunchVelocity(baseYaw + n * (360f / count)));
            }
        }

        /// <summary>Yukarı 16–24 ve yana 5–11 birim/sn (VelocityChange; kütleden bağımsız). yaw: yana fırlama yönü.</summary>
        private Vector3 RandomLaunchVelocity(float yaw)
        {
            float a = (yaw + ((float)_rng.NextDouble() - 0.5f) * 70f) * Mathf.Deg2Rad;
            float side = Mathf.Lerp(5f, 11f, (float)_rng.NextDouble());
            float up = Mathf.Lerp(16f, 24f, (float)_rng.NextDouble());
            return new Vector3(Mathf.Sin(a) * side, up, Mathf.Cos(a) * side);
        }

        private void LaunchStar(Vector3 position, Vector3 velocity)
        {
            // Boş taşıyıcı yoksa en uzun süredir yerde bekleyen yıldız geri alınır: her kırılma MUTLAKA ödül fırlatır
            int index = -1, oldest = -1;
            for (int i = 0; i < _carriers.Length; i++)
            {
                if (_carriers[i].State == CarrierState.Idle) { index = i; break; }
                if (oldest < 0 || _carriers[i].Timer > _carriers[oldest].Timer) oldest = i;
            }
            if (index < 0)
            {
                index = oldest;
                Release(ref _carriers[index]);
            }

            ref Carrier c = ref _carriers[index];
            c.State = CarrierState.Flying;
            c.LaunchPoint = position;
            c.Timer = 0f;
            c.SlowTime = 0f;
            c.Transform.position = position;
            c.Transform.gameObject.SetActive(true);
            c.Collider.enabled = true;
            c.Body.isKinematic = false;
            c.Body.position = position;
            c.Body.linearVelocity = Vector3.zero;
            c.Body.AddForce(velocity, ForceMode.VelocityChange);
            c.Body.WakeUp();
        }

        // ---------------------------------------------------------------- Simülasyon

        private void FixedUpdate()
        {
            // useGravity'ye ek: 10× ölçekli dünyada düşüş temposu (kırık parçalarla aynı)
            if (_carriers == null) return;
            float extra = AirfixPickup.TargetGravity + Physics.gravity.y;
            if (extra <= 0f) return;
            Vector3 force = Vector3.down * extra;
            for (int i = 0; i < _carriers.Length; i++)
            {
                if (_carriers[i].State != CarrierState.Flying) continue;
                Rigidbody body = _carriers[i].Body;
                if (body != null) body.AddForce(force, ForceMode.Acceleration);
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || _shards == null || _carriers == null) return;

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

            bool playerReady = _player != null && !_player.IsDestroyed;
            Vector3 playerPos = playerReady ? _playerTransform.position : Vector3.zero;
            for (int i = 0; i < _carriers.Length; i++)
            {
                ref Carrier c = ref _carriers[i];
                if (c.State == CarrierState.Idle) continue;
                c.Timer += dt;

                if (c.State == CarrierState.Flying)
                {
                    // Havada hızlı döner; zemine/masaya sekerek iner, yavaşlayınca durur
                    c.Visual.Rotate(0f, StarAirSpin * dt, 0f, Space.World);
                    bool slow = c.Body.linearVelocity.sqrMagnitude < SettleSpeed * SettleSpeed;
                    c.SlowTime = slow ? c.SlowTime + dt : 0f;
                    if (c.Transform.position.y < c.LaunchPoint.y - 200f)
                    {
                        c.Body.linearVelocity = Vector3.zero;
                        c.Body.position = c.LaunchPoint;
                        c.Transform.position = c.LaunchPoint;
                        Rest(ref c);
                    }
                    else if ((c.SlowTime >= SettleTime && c.Timer > 0.5f) || c.Timer >= MaxFlightTime)
                    {
                        Rest(ref c);
                    }
                }
                else
                {
                    c.Visual.Rotate(0f, StarSpin * dt, 0f, Space.World);   // yerde kendi ekseninde yavaşça döner
                }

                if (!playerReady) continue;
                Vector3 d = playerPos - c.Transform.position;
                if (d.x * d.x + d.z * d.z > StarRadius * StarRadius || d.y < -StarRadius || d.y > StarPickupHeight) continue;

                DogfightScore.AddScore((int)StarScore);
                MissionManager.Notify(_axisEmblem ? EmblemMessage : StarMessage);
                BreakableProp.RaiseStarCollected(c.Transform.position);
                TechLevelManager.AddStar();   // seviye atlarsa LevelUp → HUD bandı + özel ses
                Release(ref c);
            }
        }

        /// <summary>Durdu: kinematik + collider kapalı (fizik maliyeti biter), görsel dönmeye devam eder.</summary>
        private static void Rest(ref Carrier c)
        {
            c.State = CarrierState.Resting;
            c.Body.isKinematic = true;
            c.Collider.enabled = false;
        }

        private static void Release(ref Carrier c)
        {
            c.State = CarrierState.Idle;
            c.Body.isKinematic = true;
            c.Collider.enabled = false;
            c.Transform.gameObject.SetActive(false);
        }

        /// <summary>
        /// Havuzdan (toplanıp pasifleşmiş, aynı türde) kutu; yoksa bir kez oluşturulur. Instantiate/Destroy döngüsü yok:
        /// toplanan kutu SetActive(false) ile havuza döner.
        /// </summary>
        private AirfixPickup GetPickup(AirfixPickupKind kind, Vector3 position)
        {
            for (int i = 0; i < _pickupPool.Count; i++)
            {
                AirfixPickup p = _pickupPool[i];
                if (p == null || p.Kind != kind || p.gameObject.activeSelf) continue;
                p.transform.position = position;
                p.gameObject.SetActive(true);
                return p;
            }

            var go = new GameObject("Reward_" + kind);
            go.SetActive(false);   // Awake, alanlar doldurulana kadar beklesin
            go.transform.SetParent(transform, false);
            go.transform.position = position;
            var pickup = go.AddComponent<AirfixPickup>();
            JsonUtility.FromJsonOverwrite(PickupJson[(int)kind], pickup);
            pickup.Preset(_player);
            go.SetActive(true);
            _pickupPool.Add(pickup);
            return pickup;
        }

        private static AirfixPickupKind ToPickupKind(RewardKind kind)
        {
            switch (kind)
            {
                case RewardKind.Rockets: return AirfixPickupKind.Rockets;
                case RewardKind.Fuel: return AirfixPickupKind.Fuel;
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
