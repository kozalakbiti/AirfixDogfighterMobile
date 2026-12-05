using System;
using AirfixDogfighter.AI;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using AirfixDogfighter.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using Loc = AirfixDogfighter.UI.LocalizationManager;

namespace AirfixDogfighter.Core
{
    /// <summary>
    /// Oyun modu ana menüden gelir (GameSettings.Mode, PlayerPrefs "Airfix_GameMode").
    /// HİKAYE SEFERİ — 8 görev, her biri sıralı taktik aşamalardan oluşur. Görev başında HUD'da büyük görev kartı
    /// ("GÖREV 3/8 • Tank Konvoyu Pususu • 4 tankı imha et"), sol üstte görev adı, aşama hedefi ve sayaç:
    ///   1) Avcı Okulu (Çalışma Odası, kapı KİLİTLİ): hedef vazolar (kota) → 2 devriye uçağı → Teknoloji Seviyesi 2 → kapı açılır.
    ///   2) İlk Keşif ve Devriye (Alt Kat Salon): masa üstü ileri karakol askerleri → 3 keşif uçağı.
    ///   3) Tank Konvoyu Pususu (Alt Kat Salon): devriye tankları → konvoyu koruyan uçaksavarlar.
    ///   4) Karargah Telsiz Sabotajı (Alt Kat Kara Üssü): savunma hattı → komuta çadırı + telsiz anteni → karşı saldırı uçağı.
    ///   5) Küvet Donanması (Banyo): savaş gemileri → lavabo üstü / kıyı bataryaları → hava koruması avcıları.
    ///   6) Mutfak Baskını (Üst Kat Amerikan Mutfak): ada tezgahı mevzisi → porselen siperler (kota) → devriye uçakları.
    ///   7) Düşman Hava Üssü Kuşatması (Üst Kat): üs savunma hattı → kontrol kulesi + hangar → pistten kalkan filo.
    ///   8) Büyük Final (Tüm Konak): seçkin hava filosu → ağır zırhlı Boss → Zafer ekranı.
    ///   Yer birimleri görev başında etkinleşir (öndeki aşamada da vurulabilir, sayılır); avcılar kendi aşamalarında kalkar.
    ///   Kule / çadır / telsiz ve vazo / porselen hep sahnede kalır. Hedefi kalmamış aşama kendiliğinden geçilir.
    ///   Sınıflandırma (Classify) ad önekleri + birim türü + yükseklikle yapılır; hiçbir göreve girmeyen birim Hikaye'de kapalıdır.
    ///   Görevde yok edilen düşman bir daha doğmaz: ölümünden _deactivateDelay sn sonra GameObject'i kapatılır.
    /// SERBEST UÇUŞ (barış ortamı: EnemyRules.Peaceful) — tüm birimler etkin ama saldırmaz; tüm oda kapıları başta açılır, görev/zafer/süre yok; düşmanlar normal
    ///   şekilde yeniden doğar (pratik), HUD yalnızca düşürülen düşman sayısını gösterir.
    /// Her iki modda oyuncu uçağına RunwayResupply eklenir (çalışma odası pistine otomatik iniş → tamir & ikmal).
    /// Update'te allocation yoktur; metinler yalnızca aşama değişince kurulur, HUD Changed / MissionStarted olaylarında güncellenir.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MissionManager : MonoBehaviour
    {
        public enum Stage { Mission1, Mission2, Mission3, Mission4, Mission5, Mission6, Mission7, Mission8, Victory, FreeFlight }

        private const int MissionCount = 8;
        private const int Excluded = -1;
        private const string VictoryTitle = "TEBRİKLER! TÜM HİKAYE GÖREVLERİ TAMAMLANDI!";
        private const string FreeFlightTitle = "SERBEST UÇUŞ";
        private const string FreeFlightIntro = "SERBEST UÇUŞ: Barış ortamı — ama bir düşmana ateş edersen ARANIRSIN!";
        private const string LockedMessage = "Kapı kilitli! Önce Avcı Okulu eğitimini tamamla.";
        private const string TechGrantMessage = "KOMUTANLIK TAKVİYESİ: Teknoloji Seviyesi 2 onaylandı!";

        // Görev adları / yerleri ana menü görev defteriyle ortak (CampaignData)
        private static readonly string[] MissionNames = CampaignData.MissionNames;
        private static readonly string[] MissionPlaces = CampaignData.MissionPlaces;

        private static readonly string[] MissionDone =
        {
            "GÖREV 1 TAMAMLANDI! Çalışma Odası Kapısı Açıldı — Alt kat salona in",
            "GÖREV 2 TAMAMLANDI! Keşif tamam — salonda tank konvoyu görüldü",
            "GÖREV 3 TAMAMLANDI! Konvoy dağıtıldı — sıra karargahta",
            "GÖREV 4 TAMAMLANDI! Düşman telsizi sustu — banyo kıyısına ilerle",
            "GÖREV 5 TAMAMLANDI! Küvet donanması battı — üst kat mutfağına çık",
            "GÖREV 6 TAMAMLANDI! Mutfak ele geçirildi — düşman hava üssünü kuşat",
            "GÖREV 7 TAMAMLANDI! Hava üssü düştü — Boss havalandı!",
            VictoryTitle
        };

        // Aşama hedefleri ({0} = aşamanın hedef sayısı; aşama başında bir kez biçimlenir) ve sayaç etiketleri — [görev][aşama]
        private static readonly string[][] PhaseGoals =
        {
            new[] { "{0} eğitim hedefini (vazo) vur", "{0} devriye uçağını düşür", "Teknoloji Seviyesi 2'ye ulaş: {0} yıldız topla" },
            new[] { "{0} ileri karakol askerini temizle", "{0} keşif uçağını düşür" },
            new[] { "{0} tankı imha et", "Konvoyu koruyan {0} uçaksavarı sustur" },
            new[] { "Karargah savunma hattını yok et ({0} birim)", "Komuta çadırını ve telsiz antenini havaya uçur ({0} hedef)", "Karşı saldırıya geçen {0} uçağı düşür" },
            new[] { "Küvetteki {0} savaş gemisini batır", "Lavabo üstü ve kıyı bataryalarını sustur ({0} birim)", "{0} hava koruması avcısını düşür" },
            new[] { "Mutfak adası savunma mevzisini temizle ({0} birim)", "{0} porselen siperi kır", "{0} devriye uçağını düşür" },
            new[] { "Üs savunma hattını yok et ({0} birim)", "Kontrol kulesini ve hangarı yık ({0} hedef)", "Pistten kalkan {0} uçaklık filoyu düşür" },
            new[] { "Seçkin hava filosunu yen ({0} uçak)", "BOSS: Ağır zırhlı komutan uçağını düşür" }
        };

        private static readonly string[][] PhaseCounters =
        {
            new[] { "Kırılacak hedef", "Kalan uçak", "Gereken yıldız" },
            new[] { "Kalan asker", "Kalan uçak" },
            new[] { "Kalan tank", "Kalan uçaksavar" },
            new[] { "Kalan savunma birimi", "Kalan hedef", "Kalan uçak" },
            new[] { "Kalan gemi", "Kalan batarya", "Kalan uçak" },
            new[] { "Kalan mevzi birimi", "Kırılacak siper", "Kalan uçak" },
            new[] { "Kalan savunma birimi", "Kalan yapı", "Kalan uçak" },
            new[] { "Kalan uçak", "Boss" }
        };

        private const int StudyMission = 0, KitchenMission = 5;
        private const int TechPhase = 2;            // Görev 1'in son aşaması: Teknoloji Seviyesi koşulu
        private const int RequiredTechLevel = 2;

        [Tooltip("Çalışma odası birim / kapı anahtarı adında geçen kelime.")]
        [SerializeField] private string _studyKeyword = "Library";
        [Tooltip("Banyo birim adında geçen kelime.")]
        [SerializeField] private string _bathroomKeyword = "Bathroom";
        [Tooltip("Üst kat birim adında geçen kelime.")]
        [SerializeField] private string _upperKeyword = "Upper";
        [SerializeField] private float _deactivateDelay = 4f;
        [Tooltip("Zafer ekranından bu kadar (gerçek) sn sonra oyun durdurulur.")]
        [SerializeField] private float _victoryPauseDelay = 1.5f;

        [Header("Taktik aşamalar")]
        [Tooltip("Öneksiz birimler: bu yüksekliğin üstü üst kat sayılır.")]
        [SerializeField] private float _upperFloorHeight = 30f;
        [Tooltip("Avcı Okulu: çalışma odası hacmi (hedef vazolar bu kutudaki kırılabilir eşyalardır).")]
        [SerializeField] private Bounds _studyVolume = new Bounds(new Vector3(94.5f, 17f, 149f), new Vector3(96f, 36f, 68f));
        [Tooltip("Mutfak Baskını: Amerikan mutfak hacmi (porselen siperler bu kutudaki kırılabilir eşyalardır).")]
        [SerializeField] private Bounds _kitchenVolume = new Bounds(new Vector3(25.5f, 51.4f, -3.7f), new Vector3(38.4f, 33f, 49.2f));
        [SerializeField] private int _rangeTargetQuota = 6;
        [SerializeField] private int _porcelainQuota = 5;
        [Tooltip("Odada kırılacak eşya kalmadıysa Teknoloji Seviyesi 2 bu kadar sn sonra komutanlıkça verilir (kilitlenme olmaz).")]
        [SerializeField] private float _techGrantDelay = 12f;

        private struct Tracked
        {
            public ITargetable Target;
            public BreakableProp Prop;   // vazo / porselen hedefi (Target yerine)
            public GameObject GameObject;
            public int Group;            // görev indeksi (0–7) ya da Excluded
            public int Phase;
            public bool IsFighter;
            public bool IsStructure;     // kule / çadır / telsiz: sahnenin parçası, görev başlamadan da görünür kalır
            public bool Killed;
            public float DeactivateAt;
        }

        public static MissionManager Instance { get; private set; }

        /// <summary>Ekranda kısa süre gösterilecek bildirim (kapı açıldı, kutu toplandı, görev geçişi).</summary>
        public static event Action<string> Notification;

        /// <summary>Görev aşaması ya da kalan hedef sayısı değiştiğinde.</summary>
        public event Action Changed;
        /// <summary>Yeni görev başladığında (HUD görev kartı).</summary>
        public event Action MissionStarted;

        private Tracked[] _enemies = Array.Empty<Tracked>();
        private DoorSwitchTarget[] _switches = Array.Empty<DoorSwitchTarget>();
        private float _victoryTime = -1f;
        private float _techGrantAt = -1f;

        public Stage CurrentStage { get; private set; } = Stage.Mission1;
        public bool IsStoryMission => CurrentStage < Stage.Victory;
        public int MissionIndex => (int)CurrentStage;
        public int TotalMissions => MissionCount;
        /// <summary>Görev adı / yeri seçili dilde (sözlük araması, allocation yok).</summary>
        public string MissionName => IsStoryMission ? Loc.T(MissionNames[MissionIndex]) : string.Empty;
        public string MissionPlace => IsStoryMission ? Loc.T(MissionPlaces[MissionIndex]) : string.Empty;
        /// <summary>Aktif görevin aşaması (0'dan) ve aşama sayısı.</summary>
        public int Phase { get; private set; }
        public int PhaseCount => IsStoryMission ? PhaseGoals[MissionIndex].Length : 0;
        public int Remaining { get; private set; } = -1;
        public int StageTotal { get; private set; }
        /// <summary>Serbest Uçuş modunda (görev yok, kapılar açık).</summary>
        public bool IsFreeFlight { get; private set; }
        /// <summary>Düşürülen / yok edilen düşman sayısı (Hikaye: zafer ekranı, Serbest Uçuş: HUD).</summary>
        public int Kills { get; private set; }
        /// <summary>"GÖREV 3/8: Tank Konvoyu Pususu"</summary>
        public string Title { get; private set; } = string.Empty;
        /// <summary>Aktif aşamanın net hedefi ("4 tankı imha et").</summary>
        public string Goal { get; private set; } = string.Empty;
        /// <summary>HUD satırı: "AŞAMA 1/2  •  4 tankı imha et"; Zafer / Serbest Uçuş'ta boş.</summary>
        public string Objective { get; private set; } = string.Empty;
        public string CounterLabel => Loc.T(IsStoryMission ? PhaseCounters[MissionIndex][Phase] : "Kalan düşman");

        private bool _started;
        private Action _onLanguageChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            Notification = null;
        }

        public static void Notify(string message)
        {
            if (!string.IsNullOrEmpty(message)) Notification?.Invoke(message);
        }

        private void Awake()
        {
            Instance = this;
            Time.timeScale = 1f;
            TechLevelManager.ResetForMission();   // görev Teknoloji Seviyesi 1 ile başlar
            // Serbest Uçuş = barış ortamı (düşmanlar saldırmaz, ateş etmez, hasar vermez); Hikaye modunda tam yapay zekâ
            EnemyRules.Peaceful = GameSettings.Mode == GameMode.FreeFlight;
        }

        private void OnEnable()
        {
            DoorSwitchTarget.Activated += OnSwitchActivated;
            DoorSwitchTarget.LockedHit += OnSwitchLocked;
            AirfixPickup.Collected += OnPickupCollected;
            if (_onLanguageChanged == null) _onLanguageChanged = OnLanguageChanged;
            Loc.OnLanguageChanged += _onLanguageChanged;
        }

        private void OnDisable()
        {
            DoorSwitchTarget.Activated -= OnSwitchActivated;
            DoorSwitchTarget.LockedHit -= OnSwitchLocked;
            AirfixPickup.Collected -= OnPickupCollected;
            Loc.OnLanguageChanged -= _onLanguageChanged;
        }

        /// <summary>Dil değişti (Duraklat → Ayarlar): başlık / hedef / aşama metinleri yeniden kurulur, HUD Changed ile tazelenir.</summary>
        private void OnLanguageChanged()
        {
            if (!_started) return;
            RebuildTexts();
            Changed?.Invoke();
        }

        /// <summary>Title / Goal / Objective seçili dilde (aşama ya da dil değişince; her kare değil).</summary>
        private void RebuildTexts()
        {
            if (IsFreeFlight)
            {
                Title = Loc.T(FreeFlightTitle);
                return;
            }
            if (!IsStoryMission)
            {
                Title = Loc.T(VictoryTitle);
                return;
            }
            int group = MissionIndex;
            Title = Loc.F("GÖREV {0}/{1}: {2}", group + 1, MissionCount, MissionName);
            Goal = Loc.F(PhaseGoals[group][Phase], StageTotal);
            Objective = Loc.F("AŞAMA {0}/{1}  •  {2}", Phase + 1, PhaseCount, Goal);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            // Pasif birimler de bulunur (görev birimleri sahnede kapalı kaydedilmiş olabilir)
            EnemyFighterAI[] fighters = FindObjectsByType<EnemyFighterAI>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            EnemyUnitBase[] units = FindObjectsByType<EnemyUnitBase>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            DestructibleTarget[] structures = FindObjectsByType<DestructibleTarget>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            // Kırılabilir eşyalar sahne yüklenince (Start'tan önce) BreakableRewardSystem tarafından eklenir
            BreakableProp[] props = FindObjectsByType<BreakableProp>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            bool story = GameSettings.Mode != GameMode.FreeFlight;

            _enemies = new Tracked[fighters.Length + units.Length + structures.Length + props.Length];
            int n = 0;
            for (int i = 0; i < fighters.Length; i++) _enemies[n++] = Track(fighters[i], fighters[i].gameObject, true, false);
            for (int i = 0; i < units.Length; i++) _enemies[n++] = Track(units[i], units[i].gameObject, false, units[i] is ToyTankAI);
            // Görev yapıları (kule, çadır, telsiz): yalnızca görev önekli olanlar (serbest balon hedefleri görev dışı)
            for (int i = 0; i < structures.Length; i++)
            {
                if (HasMissionPrefix(structures[i].name)) _enemies[n++] = Track(structures[i], structures[i].gameObject, false, false);
            }
            if (story)
            {
                // Vazo hedefleri (çalışma odası) ve porselen siperler (mutfak): yalnızca Hikaye'de izlenir
                for (int i = 0; i < props.Length; i++)
                {
                    Vector3 p = props[i].transform.position;
                    if (_studyVolume.Contains(p)) _enemies[n++] = TrackProp(props[i], StudyMission, 0);
                    else if (_kitchenVolume.Contains(p)) _enemies[n++] = TrackProp(props[i], KitchenMission, 1);
                }
            }
            if (n < _enemies.Length) Array.Resize(ref _enemies, n);   // Start'ta bir kez

            _switches = FindObjectsByType<DoorSwitchTarget>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            AttachRunwayResupply();

            _started = true;
            if (story) StartStory();
            else StartFreeFlight();

            CacheVenueLights();
        }

        /// <summary>Oyuncu uçağına pist ikmal / otomatik iniş bileşeni (sahneye kaydedilmez; her iki modda).</summary>
        private static void AttachRunwayResupply()
        {
            AircraftController player = FindAnyObjectByType<AircraftController>();
            if (player != null && player.GetComponent<RunwayResupply>() == null) player.gameObject.AddComponent<RunwayResupply>();
        }

        /// <summary>
        /// Hikaye: ana menü görev defterinde seçilen görevden başlar (CampaignData.StartMission). Görev 1: çalışma odası kapısı
        /// kapalı ve kilitli. Sonraki bir görevden başlanırsa kapı açılır ve Avcı Okulu ödülü (Teknoloji Seviyesi 2) verilir.
        /// </summary>
        private void StartStory()
        {
            for (int i = 0; i < _enemies.Length; i++)
            {
                // Kule / telsiz / vazo sahnede kalır (önceden vurulursa kendi aşamasında sayılmış olur)
                if (_enemies[i].Prop == null && !_enemies[i].IsStructure && _enemies[i].GameObject != null) _enemies[i].GameObject.SetActive(false);
            }

            int start = CampaignData.StartMission;
            if (start == StudyMission)
            {
                SetSwitchesLocked(_studyKeyword, true);
            }
            else
            {
                SetSwitchesLocked(_studyKeyword, false);
                OpenSwitches(_studyKeyword);
                while (TechLevelManager.Level < RequiredTechLevel) TechLevelManager.AddStar();
            }
            EnterStage((Stage)start);
            Evaluate(true);
        }

        /// <summary>Serbest Uçuş: tüm birimler etkin, tüm oda kapıları bildirimsiz açılır; görev aşamaları ve zafer devre dışı.</summary>
        private void StartFreeFlight()
        {
            IsFreeFlight = true;
            CurrentStage = Stage.FreeFlight;
            Title = Loc.T(FreeFlightTitle);
            Objective = string.Empty;
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].GameObject != null && !_enemies[i].GameObject.activeSelf) _enemies[i].GameObject.SetActive(true);
            }
            for (int i = 0; i < _switches.Length; i++)
            {
                if (_switches[i] != null && !_switches[i].IsLinkedCopy) _switches[i].ForceOpen();
            }
            Kills = 0;
            Remaining = 0;
            StageTotal = 0;
            // GTA tarzı aranma seviyesi: uçaklar üste park halinde bekler, düşmana ateş edilince yıldız yükselir
            if (GetComponent<WantedSystem>() == null) gameObject.AddComponent<WantedSystem>();
            Changed?.Invoke();
            Notify(FreeFlightIntro);
        }


        /// <summary>Serbest Uçuş: düşen düşmanı say; yeniden doğanı tekrar izle (devre dışı bırakma yok).</summary>
        private void UpdateFreeFlight()
        {
            bool changed = false;
            for (int i = 0; i < _enemies.Length; i++)
            {
                ref Tracked e = ref _enemies[i];
                if (e.GameObject == null) continue;
                bool alive = IsAlive(ref e);
                if (!e.Killed && !alive)
                {
                    e.Killed = true;
                    Kills++;
                    changed = true;
                }
                else if (e.Killed && alive)
                {
                    e.Killed = false;
                }
            }
            if (changed) Changed?.Invoke();
        }

        // ---------------------------------------------------------------- Mekân ışığı koruması
        // (Yeni dosya açmamak için savaş sahnesinde her zaman bulunan bu yöneticide.) Başlangıçta etkin olan mekân nokta/spot
        // ışıklarının şiddet ve menzili kaydedilir; LateUpdate'te herhangi bir paket script'i onları kapatsa ya da kıssa bile
        // enabled = true ve kayıtlı değerlerin altına düşmeme garanti edilir. Allocation yok (diziler Start'ta bir kez).

        [Header("Mekân ışığı koruması")]
        [Tooltip("Malikane lambaları uzaklaşınca sönmesin: kapatılsa / kısılsa bile her karede geri getirilir.")]
        [SerializeField] private bool _lockVenueLights = true;
        [SerializeField] private string[] _unitRootNames = { "PlayerPlane", "Enemies", "GroundUnits", "WingUnits", "MissionUnits" };

        private Light[] _venueLights = Array.Empty<Light>();
        private float[] _venueIntensity = Array.Empty<float>();
        private float[] _venueRange = Array.Empty<float>();

        private void CacheVenueLights()
        {
            if (!_lockVenueLights) return;
            Light[] all = FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            int count = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (IsVenueLight(all[i])) all[count++] = all[i];   // yerinde süz
            }
            _venueLights = new Light[count];
            _venueIntensity = new float[count];
            _venueRange = new float[count];
            for (int i = 0; i < count; i++)
            {
                _venueLights[i] = all[i];
                _venueIntensity[i] = all[i].intensity;
                _venueRange[i] = all[i].range;
            }
        }

        // Oyuncu / düşman / mermi / efekt ışıkları hariç: yalnızca etkin, fizik gövdesi olmayan, birim kökü altında olmayan nokta/spot
        private bool IsVenueLight(Light light)
        {
            // Düşük grafik kalitesinde geçici kapatılan ikincil ışıklar da mekân ışığıdır (Orta/Yüksek'e geçince korunur)
            if (light == null || (!light.enabled && !GraphicsQualityApplier.IsLightSuppressed(light))) return false;
            if (light.type != LightType.Point && light.type != LightType.Spot) return false;
            if (light.GetComponentInParent<Rigidbody>(true) != null) return false;
            string rootName = light.transform.root.name;
            for (int i = 0; i < _unitRootNames.Length; i++)
            {
                if (rootName == _unitRootNames[i]) return false;
            }
            return true;
        }

        private void LateUpdate()
        {
            for (int i = 0; i < _venueLights.Length; i++)
            {
                Light light = _venueLights[i];
                if (light == null) continue;
                if (!light.enabled)
                {
                    if (GraphicsQualityApplier.IsLightSuppressed(light)) continue;   // Düşük kalite: bilerek kapalı
                    light.enabled = true;
                }
                if (light.intensity < _venueIntensity[i]) light.intensity = _venueIntensity[i];
                if (light.range < _venueRange[i]) light.range = _venueRange[i];
            }
        }

        // ---------------------------------------------------------------- Hedef sınıflandırma (Start'ta bir kez)

        private Tracked Track(ITargetable target, GameObject go, bool isFighter, bool isTank)
        {
            int code = Classify(go.name, go.transform.position.y, isFighter, isTank);
            return new Tracked
            {
                Target = target,
                GameObject = go,
                Group = code < 0 ? Excluded : code / 10,
                Phase = code < 0 ? 0 : code % 10,
                IsFighter = isFighter,
                IsStructure = target is DestructibleTarget
            };
        }

        private static Tracked TrackProp(BreakableProp prop, int mission, int phase)
        {
            return new Tracked { Prop = prop, GameObject = prop.gameObject, Group = mission, Phase = phase };
        }

        private static int Code(int mission, int phase) => mission * 10 + phase;

        private static bool HasMissionPrefix(string unitName)
        {
            return unitName.Length > 3 && unitName[0] == 'M' && unitName[2] == '_' && unitName[1] >= '1' && unitName[1] <= '4';
        }

        /// <summary>
        /// Birimin seferdeki yeri (görev*10 + aşama) ya da Excluded. Önekler: M1_ çalışma odası, M2_ alt kat salon / kara üssü,
        /// M3_ banyo, M4_ üst kat (mutfak, kara üssü, hava üssü, final); "Wing_&lt;Oda&gt;_" oda birimleri; önek yoksa yükseklik
        /// (üst kat / salon) ve tür (avcı / tank / asker).
        /// </summary>
        private int Classify(string n, float height, bool fighter, bool tank)
        {
            if (n.StartsWith("Wing_", StringComparison.Ordinal))
            {
                if (Has(n, _studyKeyword)) return Excluded;   // Avcı Okulu yalnızca vazolar + 2 devriye uçağı
                if (Has(n, _bathroomKeyword)) return fighter ? Code(4, 2) : Code(4, 1);   // küvet askeri dahil kıyı mevzisi (gemi sayılmaz)
                if (Has(n, _upperKeyword)) return fighter ? Code(7, 0) : Code(6, 0);
            }

            if (HasMissionPrefix(n))
            {
                switch (n[1])
                {
                    case '1':
                        return fighter && (Has(n, "Fighter_1") || Has(n, "Fighter_2")) ? Code(0, 1) : Excluded;
                    case '2':
                        if (Has(n, "Radar") || Has(n, "Command")) return Code(3, 1);
                        if (Has(n, "Base_Tank_1")) return Code(2, 0);
                        if (Has(n, "StairFoot_AA") || Has(n, "Convoy")) return Code(2, 1);
                        if (fighter) return Has(n, "Fighter_1") ? Code(1, 1) : Code(3, 2);
                        return Code(3, 0);
                    case '3':
                        if (Has(n, "Destroyer") || Has(n, "Gunboat")) return Code(4, 0);
                        return fighter ? Code(4, 2) : Code(4, 1);
                    default:
                        if (Has(n, "Kitchen")) return Code(5, 0);
                        if (Has(n, "Elite_4") || Has(n, "Elite_5")) return Code(5, 2);
                        if (Has(n, "Airbase_Tower") || Has(n, "Airbase_Hangar")) return Code(6, 1);
                        if (Has(n, "Airbase")) return Code(6, 2);
                        if (Has(n, "Boss")) return Code(7, 1);
                        if (fighter) return Code(7, 0);
                        return Code(6, 0);
                }
            }

            // Öneksiz konak birimleri
            if (height > _upperFloorHeight) return fighter ? Code(7, 0) : Code(6, 0);
            if (fighter) return Code(1, 1);
            return tank ? Code(2, 0) : Code(1, 0);
        }

        private static bool Has(string text, string word)
        {
            return !string.IsNullOrEmpty(word) && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsAlive(ref Tracked e)
        {
            return e.Target != null ? e.Target.IsAlive : e.Prop != null && e.Prop.IsAlive;
        }

        // ---------------------------------------------------------------- Hikaye akışı

        private void Update()
        {
            if (IsFreeFlight)
            {
                UpdateFreeFlight();
                return;
            }

            if (CurrentStage == Stage.Victory)
            {
                if (_victoryTime >= 0f && Time.unscaledTime - _victoryTime >= _victoryPauseDelay)
                {
                    Time.timeScale = 0f;
                    _victoryTime = -1f;
                }
                return;
            }

            float now = Time.time;
            for (int i = 0; i < _enemies.Length; i++)
            {
                ref Tracked e = ref _enemies[i];
                if (e.GameObject == null || e.Group == Excluded) continue;

                if (!e.Killed)
                {
                    if (!e.GameObject.activeInHierarchy || IsAlive(ref e)) continue;   // henüz başlamamış görevin / aşamanın birimi
                    e.Killed = true;
                    e.DeactivateAt = now + _deactivateDelay;
                    Kills++;
                    continue;
                }

                // Görevde ölen düşman tekrar doğmaz (kırılan eşya kendi kendine kırık kalır)
                if (e.Prop == null && e.GameObject.activeSelf && (now >= e.DeactivateAt || IsAlive(ref e))) e.GameObject.SetActive(false);
            }

            UpdateTechGrant();
            Evaluate(false);
        }

        /// <summary>
        /// Avcı Okulu son aşaması: odada kırılacak eşya kalmadıysa ve seviye hâlâ 1 ise (yıldız şansı kötü gittiyse) kısa bir
        /// beklemeden sonra eksik yıldızlar komutanlıkça verilir — görev hiçbir koşulda kilitlenmez.
        /// </summary>
        private void UpdateTechGrant()
        {
            if (CurrentStage != Stage.Mission1 || Phase != TechPhase || TechLevelManager.Level >= RequiredTechLevel) return;

            if (_techGrantAt < 0f)
            {
                if (CountAliveProps(StudyMission) == 0) _techGrantAt = Time.time + _techGrantDelay;
                return;
            }
            if (Time.time < _techGrantAt) return;

            _techGrantAt = -1f;
            while (TechLevelManager.Level < RequiredTechLevel) TechLevelManager.AddStar();
            Notify(TechGrantMessage);
        }

        private int CountAliveProps(int mission)
        {
            int count = 0;
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].Group == mission && _enemies[i].Prop != null && _enemies[i].Prop.IsAlive) count++;
            }
            return count;
        }

        private void Evaluate(bool force)
        {
            int remaining = RemainingForPhase();
            while (remaining == 0 && IsStoryMission)
            {
                if (Phase + 1 < PhaseCount)
                {
                    EnterPhase(Phase + 1, true);
                }
                else
                {
                    CompleteStage(CurrentStage);
                    EnterStage(CurrentStage + 1);
                }
                remaining = RemainingForPhase();
                force = true;
            }

            if (!force && remaining == Remaining) return;
            Remaining = remaining;
            Changed?.Invoke();
        }

        /// <summary>Aşamaya geçiş: avcıları kalkar, hedef metni ve sayaç toplamı kurulur (yalnızca burada string), bildirim gösterilir.</summary>
        private void EnterPhase(int phase, bool announce)
        {
            Phase = phase;
            _techGrantAt = -1f;
            int group = MissionIndex;
            for (int i = 0; i < _enemies.Length; i++)
            {
                ref Tracked e = ref _enemies[i];
                if (e.Group == group && e.Phase == phase && e.IsFighter && !e.Killed && e.GameObject != null && !e.GameObject.activeSelf)
                {
                    e.GameObject.SetActive(true);
                }
            }

            StageTotal = TotalForPhase();
            RebuildTexts();   // Title + Goal + Objective seçili dilde
            if (announce) Notify(Objective);
        }

        /// <summary>Biten görevin ödülü: (Görev 1) kapı açılır + "GÖREV n TAMAMLANDI!" bildirimi.</summary>
        private void CompleteStage(Stage stage)
        {
            CampaignData.MarkCompleted((int)stage);   // görev defterinde ✓ + sonraki görev açılır (görev başına bir kez)
            if (stage == Stage.Mission1)
            {
                SetSwitchesLocked(_studyKeyword, false);
                OpenSwitches(_studyKeyword);
            }
            if (stage < Stage.Mission8) Notify(MissionDone[(int)stage]);
        }

        private void EnterStage(Stage stage)
        {
            CurrentStage = stage;
            if (stage == Stage.Victory)
            {
                Phase = 0;
                StageTotal = 0;
                Title = Loc.T(VictoryTitle);
                Goal = string.Empty;
                Objective = string.Empty;
                _victoryTime = Time.unscaledTime;
                Notify(VictoryTitle);
                return;
            }

            ActivateMission(MissionIndex);
            EnterPhase(0, false);
            // Görev adı + hedef HUD görev kartında gösterilir; bildirim şeridinde "GÖREV n TAMAMLANDI" mesajı kalır
            MissionStarted?.Invoke();
        }

        /// <summary>Görev başı: o görevin tüm yer birimleri etkinleşir (avcılar kendi aşamalarında).</summary>
        private void ActivateMission(int group)
        {
            for (int i = 0; i < _enemies.Length; i++)
            {
                ref Tracked e = ref _enemies[i];
                if (e.Group == group && !e.IsFighter && e.Prop == null && !e.Killed && e.GameObject != null && !e.GameObject.activeSelf)
                {
                    e.GameObject.SetActive(true);
                }
            }
        }

        /// <summary>Kotalı (vazo / porselen) aşama: tüm eşyaları kırmak gerekmez; -1 = kota yok.</summary>
        private int QuotaFor(int group, int phase)
        {
            if (group == StudyMission && phase == 0) return _rangeTargetQuota;
            if (group == KitchenMission && phase == 1) return _porcelainQuota;
            return -1;
        }

        private int RemainingForPhase()
        {
            if (!IsStoryMission) return 0;
            int group = MissionIndex;

            if (group == StudyMission && Phase == TechPhase)
            {
                return TechLevelManager.Level >= RequiredTechLevel ? 0 : Mathf.Max(1, TechLevelManager.StarsRequired - TechLevelManager.Stars);
            }

            int alive = 0, killed = 0;
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].Group != group || _enemies[i].Phase != Phase || _enemies[i].GameObject == null) continue;
                if (_enemies[i].Killed) killed++;
                else alive++;
            }

            int quota = QuotaFor(group, Phase);
            return quota < 0 ? alive : Mathf.Max(0, Mathf.Min(quota, alive + killed) - killed);
        }

        private int TotalForPhase()
        {
            int group = MissionIndex;
            if (group == StudyMission && Phase == TechPhase) return TechLevelManager.Level >= RequiredTechLevel ? 0 : TechLevelManager.StarsRequired;

            int count = 0;
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].Group == group && _enemies[i].Phase == Phase && _enemies[i].GameObject != null) count++;
            }
            int quota = QuotaFor(group, Phase);
            return quota < 0 ? count : Mathf.Min(quota, count);
        }

        private void SetSwitchesLocked(string keyword, bool locked)
        {
            for (int i = 0; i < _switches.Length; i++)
            {
                DoorSwitchTarget sw = _switches[i];
                if (sw != null && !sw.IsLinkedCopy && Has(sw.name, keyword)) sw.Locked = locked;
            }
        }

        private void OpenSwitches(string keyword)
        {
            for (int i = 0; i < _switches.Length; i++)
            {
                DoorSwitchTarget sw = _switches[i];
                if (sw != null && !sw.IsLinkedCopy && Has(sw.name, keyword)) sw.ForceOpen();
            }
        }

        private void OnSwitchActivated(DoorSwitchTarget sw)
        {
            Notify(sw.StateMessage);   // açıldı / kapandı
        }

        private static void OnSwitchLocked(DoorSwitchTarget sw)
        {
            Notify(LockedMessage);
        }

        private static void OnPickupCollected(AirfixPickupKind kind, Vector3 position, string message)
        {
            Notify(message);
        }

        /// <summary>Zafer ekranındaki "Ana Menü": zamanı geri açar ve ana menü sahnesini yükler.</summary>
        public void ReturnToMenu()
        {
            Time.timeScale = 1f;
            GameSettings.LoadScene(GameSettings.MainMenuSceneName, GameSettings.MainMenuScenePath);
        }

        /// <summary>Zafer ekranındaki "Tekrar Oyna": zamanı geri açar ve sahneyi yeniden yükler.</summary>
        public void Restart()
        {
            Time.timeScale = 1f;
            Scene scene = SceneManager.GetActiveScene();
            if (scene.buildIndex >= 0)
            {
                SceneManager.LoadScene(scene.buildIndex);
                return;
            }
#if UNITY_EDITOR
            // Sahne Build Settings'te değilse (editörde oynatma) yoldan yükle
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(scene.name);
#endif
        }
    }
}
