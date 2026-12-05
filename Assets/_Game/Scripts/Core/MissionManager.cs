using System;
using AirfixDogfighter.AI;
using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using AirfixDogfighter.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.Core
{
    /// <summary>
    /// Oyun modu ana menüden gelir (GameSettings.Mode, PlayerPrefs "Airfix_GameMode").
    /// HİKAYE GÖREVİ — 4 görev, her biri sıralı taktik aşamalardan oluşur (HUD: görev adı, aktif aşama hedefi, sayaç):
    ///   1) AVCI OKULU (Çalışma Odası, kapı KİLİTLİ):
    ///      a) Atış poligonu — odadaki hedef vazo/seramiklerden _rangeTargetQuota tanesini kır,
    ///      b) Eğitim mevzileri — Wing_Library tank / asker / talim uçağı,
    ///      c) Devriye kolu — 3 avcı (M1_) aşama başlayınca kalkar,
    ///      d) Teknoloji Seviyesi 2 — yıldız topla (oda yıldızı bitmişse _techGrantDelay sn sonra komutanlık takviyesi).
    ///      Bitince "GÖREV 1 TAMAMLANDI" + çalışma odası kapısı açılır.
    ///   2) KARARGAH BASKINI (Alt Kat Salonu): a) telsiz/radar kulesi (M2_Radar_Tower) + karargah muhafızları,
    ///      b) savunma hattı: tanklar + uçaksavarlar + mangalar, c) karşı saldırıya geçen devriye uçakları.
    ///   3) KIYI ÇIKARMASI (Banyo): a) küvetteki savaş gemileri, b) lavabo kenarı uçaksavar bataryaları ve kıyı mevzileri,
    ///      c) hava koruması avcıları.
    ///   4) SON HESAPLAŞMA (Üst Kat): a) kara üssü (telsiz dahil), b) Amerikan mutfak tezgahı savunma mevzisi (M4_Kitchen_),
    ///      c) düşman hava üssü kulesi + üs filosu, d) ağır zırhlı Boss ve seçkin eskortları → Zafer ekranı.
    ///   Yer birimleri / kuleler görev başında etkinleşir (öndeki aşamada da vurulabilir, sayılır); avcı uçaklar yalnızca kendi
    ///   aşamaları başlayınca kalkar. Hedefi kalmamış aşama kendiliğinden geçilir.
    ///   Grup adından çıkarılır: "M1_".."M4_" öneki; "Wing_" + oda kelimesi; önek yoksa y > _upperFloorHeight → üst kat, değilse salon.
    ///   Görevde yok edilen düşman bir daha doğmaz: ölümünden _deactivateDelay sn sonra GameObject'i kapatılır.
    /// SERBEST UÇUŞ (barış ortamı: EnemyRules.Peaceful) — tüm birimler etkin ama saldırmaz; tüm oda kapıları başta açılır, görev/zafer/süre yok; düşmanlar normal
    ///   şekilde yeniden doğar (pratik), HUD yalnızca düşürülen düşman sayısını gösterir.
    /// Her iki modda oyuncu uçağına RunwayResupply eklenir (çalışma odası pistine iniş → tamir & ikmal).
    /// Update'te allocation yoktur; HUD yalnızca Changed olayında güncellenir.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MissionManager : MonoBehaviour
    {
        public enum Stage { ClearStudy, ClearSalon, ClearBathroom, ClearUpper, Victory, FreeFlight }

        private const int MissionCount = 4;
        private const string VictoryTitle = "TEBRİKLER! TÜM HİKAYE GÖREVLERİ TAMAMLANDI!";
        private const string FreeFlightTitle = "SERBEST UÇUŞ";
        private const string FreeFlightIntro = "SERBEST UÇUŞ: Barış ortamı — ama bir düşmana ateş edersen ARANIRSIN!";
        private const string LockedMessage = "Kapı kilitli! Önce Avcı Okulu eğitimini tamamla.";
        private const string TechGrantMessage = "KOMUTANLIK TAKVİYESİ: Teknoloji Seviyesi 2 onaylandı!";

        private static readonly string[] MissionTitles =
        {
            "GÖREV 1/4: AVCI OKULU — Çalışma Odası",
            "GÖREV 2/4: KARARGAH BASKINI — Alt Kat Salonu",
            "GÖREV 3/4: KIYI ÇIKARMASI — Banyo",
            "GÖREV 4/4 (FİNAL): SON HESAPLAŞMA — Üst Kat"
        };

        private static readonly string[] MissionDone =
        {
            "GÖREV 1 TAMAMLANDI! Çalışma Odası Kapısı Açıldı — Alt kat karargahına in",
            "GÖREV 2 TAMAMLANDI! Karargah düştü — Banyo kıyısına ilerle",
            "GÖREV 3 TAMAMLANDI! Kıyı temizlendi — Üst kata, son hesaplaşmaya çık",
            VictoryTitle
        };

        // Aşama hedefleri (HUD 2. satırı) ve sayaç etiketleri — [görev][aşama]
        private static readonly string[][] PhaseObjectives =
        {
            new[]
            {
                "Atış poligonu: odadaki hedef vazoları kır",
                "Eğitim mevzilerini sustur: tank, piyade ve talim uçağı",
                "Devriye kolu geliyor: 3 düşman avcıyı düşür",
                "Teknoloji Seviyesi 2'ye ulaş: yıldızları topla"
            },
            new[]
            {
                "Karargahı vur: telsiz/radar kulesini ve muhafızları yok et",
                "Savunma hattını kır: tanklar, uçaksavarlar ve mangalar",
                "Karşı saldırı! Devriye uçaklarını düşür"
            },
            new[]
            {
                "Çıkarma filosu: küvetteki savaş gemilerini batır",
                "Kıyı bataryaları: lavabo kenarı uçaksavarlarını sustur",
                "Hava koruması kalktı: banyo avcılarını düşür"
            },
            new[]
            {
                "Üst kat kara üssünü yok et (telsiz, tank, uçaksavar)",
                "Amerikan mutfak tezgahındaki savunma mevzisini temizle",
                "Düşman hava üssü kulesini ve üs filosunu yok et",
                "BOSS: Ağır zırhlı komutan uçağını ve eskortlarını düşür"
            }
        };

        private static readonly string[][] PhaseCounters =
        {
            new[] { "Kırılacak hedef", "Kalan mevzi", "Kalan avcı", "Gereken yıldız" },
            new[] { "Kalan karargah hedefi", "Kalan savunma birimi", "Kalan uçak" },
            new[] { "Kalan gemi", "Kalan batarya", "Kalan uçak" },
            new[] { "Kalan üs hedefi", "Kalan mevzi birimi", "Kalan üs hedefi", "Kalan uçak" }
        };

        // Görev grupları (Stage sırasıyla aynı)
        private const int GroupStudy = 0, GroupSalon = 1, GroupBathroom = 2, GroupUpper = 3;
        private const int TechPhase = 3;   // Görev 1'in son aşaması: Teknoloji Seviyesi koşulu
        private const int RequiredTechLevel = 2;

        [Tooltip("Görev 1 (çalışma odası) birim / kapı anahtarı adında geçen kelime.")]
        [SerializeField] private string _studyKeyword = "Library";
        [Tooltip("Görev 3 (banyo) birim / kapı anahtarı adında geçen kelime.")]
        [SerializeField] private string _bathroomKeyword = "Bathroom";
        [Tooltip("Görev 4 (üst kat) birim adında geçen kelime.")]
        [SerializeField] private string _upperKeyword = "Upper";
        [SerializeField] private float _deactivateDelay = 4f;
        [Tooltip("Zafer ekranından bu kadar (gerçek) sn sonra oyun durdurulur.")]
        [SerializeField] private float _victoryPauseDelay = 1.5f;

        [Header("Taktik aşamalar")]
        [Tooltip("Öneksiz birimler: bu yüksekliğin üstü üst kat (Görev 4) sayılır.")]
        [SerializeField] private float _upperFloorHeight = 30f;
        [Tooltip("Avcı Okulu atış poligonu: çalışma odası hacmi (hedef vazolar bu kutudaki kırılabilir eşyalardır).")]
        [SerializeField] private Bounds _studyVolume = new Bounds(new Vector3(94.5f, 17f, 149f), new Vector3(96f, 36f, 68f));
        [SerializeField] private int _rangeTargetQuota = 6;
        [Tooltip("Odada kırılacak eşya kalmadıysa Teknoloji Seviyesi 2 bu kadar sn sonra komutanlıkça verilir (kilitlenme olmaz).")]
        [SerializeField] private float _techGrantDelay = 12f;

        private struct Tracked
        {
            public ITargetable Target;
            public BreakableProp Prop;   // atış poligonu hedefi (Target yerine)
            public GameObject GameObject;
            public int Group;
            public int Phase;
            public bool IsFighter;
            public bool IsStructure;   // kule / telsiz: sahnenin parçası, görev başlamadan da görünür kalır
            public bool Killed;
            public float DeactivateAt;
        }

        public static MissionManager Instance { get; private set; }

        /// <summary>Ekranda kısa süre gösterilecek bildirim (kapı açıldı, kutu toplandı, görev geçişi).</summary>
        public static event Action<string> Notification;

        /// <summary>Görev aşaması ya da kalan hedef sayısı değiştiğinde.</summary>
        public event Action Changed;

        private Tracked[] _enemies = Array.Empty<Tracked>();
        private DoorSwitchTarget[] _switches = Array.Empty<DoorSwitchTarget>();
        private float _victoryTime = -1f;
        private float _techGrantAt = -1f;

        public Stage CurrentStage { get; private set; } = Stage.ClearStudy;
        /// <summary>Aktif görevin aşaması (0'dan) ve aşama sayısı.</summary>
        public int Phase { get; private set; }
        public int PhaseCount => CurrentStage <= Stage.ClearUpper ? PhaseObjectives[(int)CurrentStage].Length : 0;
        public int Remaining { get; private set; } = -1;
        public int StageTotal { get; private set; }
        /// <summary>Serbest Uçuş modunda (görev yok, kapılar açık).</summary>
        public bool IsFreeFlight { get; private set; }
        /// <summary>Düşürülen / yok edilen düşman sayısı (Hikaye: zafer ekranı, Serbest Uçuş: HUD).</summary>
        public int Kills { get; private set; }
        public string Title => TitleOf(CurrentStage);
        /// <summary>Aktif aşamanın hedefi ("AŞAMA 2/4 • ..."); Zafer / Serbest Uçuş'ta boş.</summary>
        public string Objective { get; private set; } = string.Empty;
        public string CounterLabel => CurrentStage <= Stage.ClearUpper ? PhaseCounters[(int)CurrentStage][Phase] : "Kalan düşman";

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
        }

        private void OnDisable()
        {
            DoorSwitchTarget.Activated -= OnSwitchActivated;
            DoorSwitchTarget.LockedHit -= OnSwitchLocked;
            AirfixPickup.Collected -= OnPickupCollected;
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

            _enemies = new Tracked[fighters.Length + units.Length + structures.Length + props.Length];
            int n = 0;
            for (int i = 0; i < fighters.Length; i++) _enemies[n++] = Track(fighters[i], null, fighters[i].gameObject, true);
            for (int i = 0; i < units.Length; i++) _enemies[n++] = Track(units[i], null, units[i].gameObject, false);
            // Görev yapıları (kule, telsiz): yalnızca görev önekli olanlar (serbest balon hedefleri görev dışı)
            for (int i = 0; i < structures.Length; i++)
            {
                if (HasMissionPrefix(structures[i].name)) _enemies[n++] = Track(structures[i], null, structures[i].gameObject, false);
            }
            if (GameSettings.Mode != GameMode.FreeFlight)
            {
                // Avcı Okulu atış poligonu: çalışma odasındaki kırılabilir eşyalar
                for (int i = 0; i < props.Length; i++)
                {
                    if (_studyVolume.Contains(props[i].transform.position)) _enemies[n++] = Track(null, props[i], props[i].gameObject, false);
                }
            }
            if (n < _enemies.Length) Array.Resize(ref _enemies, n);   // Start'ta bir kez

            _switches = FindObjectsByType<DoorSwitchTarget>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            AttachRunwayResupply();

            if (GameSettings.Mode == GameMode.FreeFlight) StartFreeFlight();
            else StartStory();

            CacheVenueLights();
        }

        /// <summary>Oyuncu uçağına pist ikmal bileşeni (sahneye kaydedilmez; her iki modda).</summary>
        private static void AttachRunwayResupply()
        {
            AircraftController player = FindAnyObjectByType<AircraftController>();
            if (player != null && player.GetComponent<RunwayResupply>() == null) player.gameObject.AddComponent<RunwayResupply>();
        }

        /// <summary>Hikaye: yalnızca Görev 1'in yer hedefleri etkin; çalışma odası kapısı kapalı ve kilitli.</summary>
        private void StartStory()
        {
            for (int i = 0; i < _enemies.Length; i++)
            {
                // Kule / telsiz / vazo sahnede kalır (önceden vurulursa kendi aşamasında sayılmış olur)
                if (_enemies[i].Prop == null && !_enemies[i].IsStructure && _enemies[i].GameObject != null) _enemies[i].GameObject.SetActive(false);
            }
            SetSwitchesLocked(_studyKeyword, true);

            CurrentStage = Stage.ClearStudy;
            ActivateMission(GroupStudy);
            Notify(Title);
            EnterPhase(0, false);
            Evaluate(true);
        }

        /// <summary>Serbest Uçuş: tüm birimler etkin, tüm oda kapıları bildirimsiz açılır; görev aşamaları ve zafer devre dışı.</summary>
        private void StartFreeFlight()
        {
            IsFreeFlight = true;
            CurrentStage = Stage.FreeFlight;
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

        private Tracked Track(ITargetable target, BreakableProp prop, GameObject go, bool isFighter)
        {
            int group = prop != null ? GroupStudy : GroupOf(go.name, go.transform.position.y);
            return new Tracked
            {
                Target = target,
                Prop = prop,
                GameObject = go,
                Group = group,
                Phase = prop != null ? 0 : PhaseOf(group, go.name, isFighter),
                IsFighter = isFighter,
                IsStructure = target is DestructibleTarget
            };
        }

        private static bool HasMissionPrefix(string unitName)
        {
            return unitName.Length > 3 && unitName[0] == 'M' && unitName[2] == '_' && unitName[1] >= '1' && unitName[1] <= '4';
        }

        private int GroupOf(string unitName, float height)
        {
            // Görev birimleri (editör kurucusu): "M1_" … "M4_" öneki
            if (HasMissionPrefix(unitName)) return unitName[1] - '1';
            // Oda birimleri: "Wing_<Oda>_…" (konak birimlerinin adındaki mobilya adı yanlış eşleşmesin diye yalnızca Wing_ önekli adlar)
            if (unitName.StartsWith("Wing_", StringComparison.Ordinal))
            {
                if (Has(unitName, _studyKeyword)) return GroupStudy;
                if (Has(unitName, _bathroomKeyword)) return GroupBathroom;
                if (Has(unitName, _upperKeyword)) return GroupUpper;
            }
            // Öneksiz konak birimleri: üst kattakiler (masa / kitaplık üstü dahil) son göreve
            return height > _upperFloorHeight ? GroupUpper : GroupSalon;
        }

        /// <summary>Taktik aşama: görev içinde hangi hedefin hangi aşamada sayıldığı (sınıf yorumu: aşama listesi).</summary>
        private static int PhaseOf(int group, string unitName, bool isFighter)
        {
            switch (group)
            {
                case GroupStudy:
                    // 0: vazolar (Prop), 1: eğitim mevzileri (Wing_Library), 2: M1_ devriye avcıları
                    return HasMissionPrefix(unitName) && isFighter ? 2 : 1;
                case GroupSalon:
                    if (Has(unitName, "Radar") || Has(unitName, "Base_Soldier")) return 0;
                    return isFighter ? 2 : 1;
                case GroupBathroom:
                    if (Has(unitName, "Destroyer") || Has(unitName, "Gunboat") || Has(unitName, "Bathtub")) return 0;
                    return isFighter ? 2 : 1;
                default:
                    if (Has(unitName, "Kitchen")) return 1;
                    if (Has(unitName, "Airbase")) return 2;
                    return isFighter ? 3 : 0;
            }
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
                if (e.GameObject == null) continue;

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
            if (CurrentStage != Stage.ClearStudy || Phase != TechPhase || TechLevelManager.Level >= RequiredTechLevel) return;

            if (_techGrantAt < 0f)
            {
                if (CountAliveProps() == 0) _techGrantAt = Time.time + _techGrantDelay;
                return;
            }
            if (Time.time < _techGrantAt) return;

            _techGrantAt = -1f;
            while (TechLevelManager.Level < RequiredTechLevel) TechLevelManager.AddStar();
            Notify(TechGrantMessage);
        }

        private int CountAliveProps()
        {
            int count = 0;
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].Prop != null && _enemies[i].Prop.IsAlive) count++;
            }
            return count;
        }

        private void Evaluate(bool force)
        {
            int remaining = RemainingForPhase();
            while (remaining == 0 && CurrentStage != Stage.Victory)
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

        /// <summary>Aşamaya geçiş: avcıları kalkar, hedef metni ve sayaç toplamı yenilenir, bildirim gösterilir.</summary>
        private void EnterPhase(int phase, bool announce)
        {
            Phase = phase;
            _techGrantAt = -1f;
            int group = (int)CurrentStage;
            for (int i = 0; i < _enemies.Length; i++)
            {
                ref Tracked e = ref _enemies[i];
                if (e.Group == group && e.Phase == phase && e.IsFighter && !e.Killed && e.GameObject != null && !e.GameObject.activeSelf)
                {
                    e.GameObject.SetActive(true);
                }
            }

            Objective = "AŞAMA " + (phase + 1) + "/" + PhaseCount + "  •  " + PhaseObjectives[group][phase];
            StageTotal = TotalForPhase();
            if (announce) Notify(Objective);
        }

        /// <summary>Biten görevin ödülü: kapı açılır + "GÖREV n TAMAMLANDI!" bildirimi.</summary>
        private void CompleteStage(Stage stage)
        {
            if (stage == Stage.ClearStudy)
            {
                SetSwitchesLocked(_studyKeyword, false);
                OpenSwitches(_studyKeyword);
            }
            if (stage < Stage.ClearUpper) Notify(MissionDone[(int)stage]);
        }

        private void EnterStage(Stage stage)
        {
            CurrentStage = stage;
            if (stage == Stage.Victory)
            {
                Phase = 0;
                StageTotal = 0;
                Objective = string.Empty;
                _victoryTime = Time.unscaledTime;
                Notify(VictoryTitle);
                return;
            }

            ActivateMission((int)stage);
            EnterPhase(0, false);
        }

        /// <summary>Görev başı: o görevin tüm yer birimleri ve yapıları etkinleşir (avcılar kendi aşamalarında).</summary>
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

        private int RemainingForPhase()
        {
            if (CurrentStage > Stage.ClearUpper) return 0;
            int group = (int)CurrentStage;

            if (group == GroupStudy && Phase == TechPhase)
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

            if (group == GroupStudy && Phase == 0)
            {
                // Atış poligonu: kotaya ulaşmak yeter (tüm eşyaları kırmak gerekmez)
                int quota = Mathf.Min(_rangeTargetQuota, alive + killed);
                return Mathf.Max(0, quota - killed);
            }
            return alive;
        }

        private int TotalForPhase()
        {
            int group = (int)CurrentStage;
            if (group == GroupStudy && Phase == TechPhase) return TechLevelManager.Level >= RequiredTechLevel ? 0 : TechLevelManager.StarsRequired;

            int count = 0;
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].Group == group && _enemies[i].Phase == Phase && _enemies[i].GameObject != null) count++;
            }
            return group == GroupStudy && Phase == 0 ? Mathf.Min(_rangeTargetQuota, count) : count;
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

        private static string TitleOf(Stage stage)
        {
            if (stage <= Stage.ClearUpper) return MissionTitles[(int)stage];
            return stage == Stage.FreeFlight ? FreeFlightTitle : VictoryTitle;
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
