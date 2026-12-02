using System;
using AirfixDogfighter.Core;
using AirfixDogfighter.Flight;
using UnityEngine;

namespace AirfixDogfighter.AI
{
    /// <summary>
    /// Serbest Uçuş: GTA tarzı 5 yıldızlı aranma seviyesi. Yalnızca Serbest Uçuş'ta MissionManager çalışma anında ekler.
    /// • 0 yıldız (barış, EnemyRules.Peaceful): tüm düşman uçakları üst kattaki hava üssünde (park yerinde ya da hangarda) bekler,
    ///   yer birimleri saldırmaz.
    /// • Oyuncu bir düşman birimini vurunca 1 yıldız; vurmaya / yok etmeye devam ettikçe "ısı" birikir ve 2…5 yıldıza çıkar.
    ///   Her yıldızda üsten yeni dalga kalkar (havadaki avcı sayısı _fleetForStar), yer birimleri savunmaya geçer.
    /// • Kaçış: avcı uçaklar _pursuitRange (ya da yer birimleri _groundAlertRange) içinde oyuncuyu görüş hattında tutamazsa
    ///   _cooldownTime sn'lik soğuma başlar (HUD yıldızları yanıp söner). Görülür ya da yeniden vurursa sayaç sıfırlanır;
    ///   dolarsa arama biter (0 yıldız), havadakiler üsse iner, barışa dönülür. Oyuncu düşerse arama hemen biter.
    /// Update'te allocation yok: diziler Awake'te bir kez, görüş testi NonAlloc ışın ile _sightInterval aralığında.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WantedSystem : MonoBehaviour
    {
        public const int MaxStars = 5;
        private const int RaycastBufferSize = 8;
        private const int MaxSightRays = 4;

        private const string FirstStarMessage = "ARANIYORSUN! Düşman hava üssü alarmda — uçaklar kalkıyor!";
        private const string ClearedMessage = "ARAMA SONA ERDİ — düşman uçakları üsse dönüyor";
        private static readonly string[] StarUpMessages =
        {
            "", "", "ARANMA SEVİYESİ 2 — yeni dalga havalanıyor!", "ARANMA SEVİYESİ 3 — üs tüm filoyu hazırlıyor!",
            "ARANMA SEVİYESİ 4 — gökyüzü düşman dolu!", "ARANMA SEVİYESİ 5 — TÜM FİLO PEŞİNDE!"
        };

        [Header("Yıldız (ısı)")]
        [Tooltip("1…5 yıldız için gereken ısı. Vuruş = 1 (en sık _hitHeatInterval'da bir), yer birimi yok etme / uçak düşürme ayrıca.")]
        [SerializeField] private int[] _heatForStar = { 1, 15, 35, 60, 90 };
        [SerializeField] private float _hitHeatInterval = 0.5f;
        [SerializeField] private int _groundKillHeat = 5;
        [SerializeField] private int _aircraftKillHeat = 8;

        [Header("Filo dalgaları")]
        [Tooltip("Yıldız başına havadaki avcı uçak hedefi (0…5 yıldız). Düşenlerin yerine hangardan yenisi kalkar.")]
        [SerializeField] private int[] _fleetForStar = { 0, 3, 4, 6, 8, 12 };
        [Tooltip("Aranma sırasında ardışık kalkışlar arası süre (sn).")]
        [SerializeField] private float _launchSpacing = 1.5f;
        [SerializeField] private float _fleetCheckInterval = 0.5f;

        [Header("Kaçış / soğuma")]
        [SerializeField] private float _cooldownTime = 30f;
        [Tooltip("Takip mesafesi: avcı uçak bu mesafede ve görüş hattındaysa oyuncu 'görülüyor' (soğuma sıfırlanır).")]
        [SerializeField] private float _pursuitRange = 60f;
        [Tooltip("Yer birimleri (tank, uçaksavar, asker, gemi) için görme mesafesi.")]
        [SerializeField] private float _groundAlertRange = 35f;
        [SerializeField] private float _sightInterval = 0.25f;
        [SerializeField] private LayerMask _sightMask = ~0;

        [Header("Katlar arası geçiş (merdiven boşluğu)")]
        [SerializeField] private Vector3 _stairGateUpper = new Vector3(-30f, 46f, 61f);
        [SerializeField] private Vector3 _stairGateLower = new Vector3(-30f, 12f, 110f);
        [SerializeField] private float _floorSplitY = 35f;

        private static readonly RaycastHit[] Hits = new RaycastHit[RaycastBufferSize];

        public static WantedSystem Instance { get; private set; }

        /// <summary>Yıldız sayısı ya da soğuma (yanıp sönme) durumu değişti.</summary>
        public static event Action Changed;

        public int Stars { get; private set; }
        public bool IsCoolingDown { get; private set; }
        public float CooldownRemaining => _cooldownTimer;
        public float CooldownTime => _cooldownTime;

        private AircraftController _player;
        private Transform _playerTransform;
        private Rigidbody _playerRb;
        private EnemyAirbase _airbase;
        private EnemyFighterAI[] _fleet = Array.Empty<EnemyFighterAI>();
        private EnemyUnitBase[] _units = Array.Empty<EnemyUnitBase>();
        private Action<bool, bool> _onHit;
        private Action _onPlayerDestroyed;

        private int _heat;
        private float _lastHitHeatTime = -10f;
        private float _cooldownTimer;
        private float _sightTimer;
        private float _fleetTimer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            Changed = null;
        }

        // ---------------------------------------------------------------- Kurulum

        private void Awake()
        {
            Instance = this;
            _onHit = OnPlayerHitEnemy;
            _onPlayerDestroyed = ClearWanted;

            _player = FindAnyObjectByType<AircraftController>();
            if (_player != null)
            {
                _playerTransform = _player.transform;
                _playerRb = _player.GetComponent<Rigidbody>();
            }

            EnemyRules.SetStairGate(_stairGateUpper, _stairGateLower, _floorSplitY);
            _units = FindObjectsByType<EnemyUnitBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            BuildFleet();

            Stars = 0;
            _cooldownTimer = _cooldownTime;
            EnemyRules.Peaceful = true;
        }

        /// <summary>
        /// Tüm düşman uçakları hava üssü filosuna katılır: üssün kendi uçakları park yerlerinde, diğerleri hangarda gizli.
        /// Kalkış sırası: önce park yerindekiler, sonra hangardakiler, Boss en sonda. Avcı uçuş hacmi = tüm devriye kutuları.
        /// </summary>
        private void BuildFleet()
        {
            _airbase = FindAnyObjectByType<EnemyAirbase>();
            EnemyFighterAI[] all = FindObjectsByType<EnemyFighterAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID);
            if (all.Length == 0) return;

            Bounds hunt = all[0].PatrolBounds;
            for (int i = 1; i < all.Length; i++) hunt.Encapsulate(all[i].PatrolBounds);
            EnemyRules.HuntBounds = hunt;

            if (_airbase == null) return;   // üs yoksa uçaklar eski devriyesinde kalır (yıldızda doğrudan saldırır)

            _fleet = new EnemyFighterAI[all.Length];
            int n = 0;
            EnemyFighterAI template = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (!all[i].HasAirbase) continue;
                if (template == null) template = all[i];
                _fleet[n++] = all[i];
            }
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].HasAirbase) continue;
                    bool boss = all[i].name.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (boss == (pass == 1)) _fleet[n++] = all[i];
                }
            }

            for (int i = 0; i < _fleet.Length; i++) _fleet[i].JoinFleet(_airbase, template);
        }

        private void OnEnable()
        {
            EnemyRules.PlayerHitEnemy += _onHit;
            if (_player != null) _player.Destroyed += _onPlayerDestroyed;
        }

        private void OnDisable()
        {
            EnemyRules.PlayerHitEnemy -= _onHit;
            if (_player != null) _player.Destroyed -= _onPlayerDestroyed;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- Isı / yıldız

        private void OnPlayerHitEnemy(bool killed, bool aircraft)
        {
            if (_player == null || _player.IsDestroyed) return;

            float now = Time.time;
            if (killed)
            {
                _heat += aircraft ? _aircraftKillHeat : _groundKillHeat;
            }
            else if (now - _lastHitHeatTime >= _hitHeatInterval)
            {
                _heat += 1;
                _lastHitHeatTime = now;
            }

            EnemyRules.HuntPoint = _playerTransform.position;
            MarkSeen();

            int stars = Mathf.Max(1, StarsForHeat(_heat));
            if (stars > Stars) SetStars(stars);
        }

        private int StarsForHeat(int heat)
        {
            int stars = 0;
            for (int i = 0; i < _heatForStar.Length && i < MaxStars; i++)
            {
                if (heat >= _heatForStar[i]) stars = i + 1;
            }
            return stars;
        }

        private void SetStars(int stars)
        {
            int previous = Stars;
            Stars = Mathf.Clamp(stars, 0, MaxStars);
            EnemyRules.Peaceful = Stars == 0;   // 1+ yıldız: yer birimleri savunmaya geçer, düşman ateşi hasar verir
            if (_airbase != null) _airbase.SetSpacingOverride(Stars > 0 ? _launchSpacing : -1f);

            if (Stars == 0)
            {
                _heat = 0;
                IsCoolingDown = false;
                for (int i = 0; i < _fleet.Length; i++)
                {
                    if (_fleet[i] != null) _fleet[i].Recall();
                }
                if (previous > 0) MissionManager.Notify(ClearedMessage);
            }
            else
            {
                // Bir sonraki yıldız en az o seviyenin ısısından başlasın (yalnızca kalkış dalgası tetiklenir)
                _heat = Mathf.Max(_heat, _heatForStar[Mathf.Min(Stars, _heatForStar.Length) - 1]);
                _fleetTimer = 0f;
                MissionManager.Notify(previous == 0 ? FirstStarMessage : StarUpMessages[Stars]);
            }
            Changed?.Invoke();
        }

        private void ClearWanted()
        {
            if (Stars > 0) SetStars(0);
        }

        private void MarkSeen()
        {
            _cooldownTimer = _cooldownTime;
            if (!IsCoolingDown) return;
            IsCoolingDown = false;
            Changed?.Invoke();
        }

        // ---------------------------------------------------------------- Takip / soğuma / dalgalar

        private void Update()
        {
            if (Stars == 0 || _player == null) return;
            if (_player.IsDestroyed)
            {
                ClearWanted();
                return;
            }

            float dt = Time.deltaTime;
            _sightTimer -= dt;
            if (_sightTimer <= 0f)
            {
                _sightTimer = _sightInterval;
                if (IsPlayerSeen())
                {
                    EnemyRules.HuntPoint = _playerTransform.position;
                    MarkSeen();
                }
                else if (!IsCoolingDown)
                {
                    IsCoolingDown = true;   // gözden kayboldu: soğuma başlar, yıldızlar yanıp söner
                    _cooldownTimer = _cooldownTime;
                    Changed?.Invoke();
                }
            }

            if (IsCoolingDown)
            {
                _cooldownTimer -= dt;
                if (_cooldownTimer <= 0f)
                {
                    ClearWanted();
                    return;
                }
            }

            _fleetTimer -= dt;
            if (_fleetTimer <= 0f)
            {
                _fleetTimer = _fleetCheckInterval;
                MaintainFleet();
            }
        }

        /// <summary>Havadaki avcı sayısı yıldız hedefinin altındaysa üsten yenisini kaldırır (önce park yerindekiler).</summary>
        private void MaintainFleet()
        {
            int target = _fleetForStar[Mathf.Clamp(Stars, 0, _fleetForStar.Length - 1)];
            int hunting = 0;
            int parkedWaiting = 0;
            for (int i = 0; i < _fleet.Length; i++)
            {
                EnemyFighterAI fighter = _fleet[i];
                if (fighter == null || !fighter.isActiveAndEnabled || !fighter.IsHunting) continue;
                hunting++;
                if (fighter.IsParked) parkedWaiting++;
            }

            // Önce park yerindekiler; hangardakiler ancak park yerinde kalkış sırası bekleyen kalmayınca (pist kilidini kapmasınlar)
            for (int pass = 0; pass < 2 && hunting < target; pass++)
            {
                for (int i = 0; i < _fleet.Length && hunting < target; i++)
                {
                    EnemyFighterAI fighter = _fleet[i];
                    if (fighter == null || !fighter.isActiveAndEnabled || !fighter.IsGroundReady) continue;
                    if (pass == 0 && !fighter.IsParked) continue;
                    if (pass == 1 && parkedWaiting > 0) return;
                    fighter.OrderLaunch();
                    hunting++;
                    if (pass == 0) parkedWaiting++;
                }
            }
        }

        /// <summary>Takip menzilindeki bir avcı uçak ya da yer birimi oyuncuyu görüş hattında tutuyor mu (en çok MaxSightRays ışın)?</summary>
        private bool IsPlayerSeen()
        {
            Vector3 player = _playerTransform.position;
            int rays = 0;
            float pursuitSqr = _pursuitRange * _pursuitRange;
            for (int i = 0; i < _fleet.Length && rays < MaxSightRays; i++)
            {
                EnemyFighterAI fighter = _fleet[i];
                if (fighter == null || !fighter.isActiveAndEnabled || !fighter.IsAirborneHunter) continue;
                Vector3 position = fighter.Position;
                if ((position - player).sqrMagnitude > pursuitSqr) continue;
                rays++;
                if (HasLineOfSight(player, position, fighter.transform)) return true;
            }

            float groundSqr = _groundAlertRange * _groundAlertRange;
            for (int i = 0; i < _units.Length && rays < MaxSightRays; i++)
            {
                EnemyUnitBase unit = _units[i];
                if (unit == null || !unit.isActiveAndEnabled || !unit.IsAlive) continue;
                Vector3 position = unit.AimPoint;
                if ((position - player).sqrMagnitude > groundSqr) continue;
                rays++;
                if (HasLineOfSight(player, position, unit.transform)) return true;
            }
            return false;
        }

        private bool HasLineOfSight(Vector3 from, Vector3 to, Transform target)
        {
            Vector3 delta = to - from;
            float distance = delta.magnitude;
            if (distance < 0.01f) return true;
            int count = Physics.RaycastNonAlloc(from, delta / distance, Hits, distance, _sightMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider collider = Hits[i].collider;
                if (_playerRb != null && collider.attachedRigidbody == _playerRb) continue;
                if (collider.transform.IsChildOf(target)) continue;
                return false;   // duvar / döşeme / mobilya araya giriyor
            }
            return true;
        }
    }
}
