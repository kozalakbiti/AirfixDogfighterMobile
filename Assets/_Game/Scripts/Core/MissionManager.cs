using System;
using AirfixDogfighter.AI;
using AirfixDogfighter.Combat;
using AirfixDogfighter.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.Core
{
    /// <summary>
    /// Oyun modu ana menüden gelir (GameSettings.Mode, PlayerPrefs "Airfix_GameMode").
    /// HİKAYE GÖREVİ — 4 görev sırayla; her görevin birimleri yalnızca o görev başlayınca etkinleşir:
    ///   1) Çalışma Odasını Temizle — oyuncu çalışma odası pistinden kalkar, oda kapısı KİLİTLİ; kolay devriye uçakları.
    ///      Bitince "GÖREV 1 TAMAMLANDI! Çalışma Odası Kapısı Açıldı" + kapı açılır.
    ///   2) Alt Kat Salonu — karargah noktaları, tanklar, piyade mangaları, orta zorlukta avcılar.
    ///   3) Banyo (kapısız, açık geçiş) — küvette yüzen savaş gemileri, lavabo/dolap üstü uçaksavar kuleleri, avcılar.
    ///   4) FİNAL: Üst Kat — Boss uçak ve seçkin avcılar. → Zafer ekranı (skor, yok edilen hedef, Tekrar Oyna / Ana Menü).
    ///   Birim grubu adından çıkarılır: "M1_"/"Library" → 1, "M3_"/"Bathroom" → 3, "M4_"/"Upper"/"Boss" → 4, diğerleri → 2.
    ///   Görevde yok edilen düşman bir daha doğmaz: ölümünden _deactivateDelay sn sonra GameObject'i kapatılır.
    ///   Birimi olmayan görev kendiliğinden geçilir.
    /// SERBEST UÇUŞ (barış ortamı: EnemyRules.Peaceful) — tüm birimler etkin ama saldırmaz; tüm oda kapıları başta açılır, görev/zafer/süre yok; düşmanlar normal
    ///   şekilde yeniden doğar (pratik), HUD yalnızca düşürülen düşman sayısını gösterir. Uçaklar üst kat hava üssünde bekler;
    ///   oyuncu düşmana ateş edince WantedSystem (GTA tarzı 1–5 yıldız) devreye girer.
    /// Update'te allocation yoktur; HUD yalnızca Changed olayında güncellenir.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MissionManager : MonoBehaviour
    {
        public enum Stage { ClearStudy, ClearSalon, ClearBathroom, ClearUpper, Victory, FreeFlight }

        private const string ClearStudyTitle = "GÖREV 1/4: Çalışma Odasını Temizle";
        private const string ClearSalonTitle = "GÖREV 2/4: Alt Kat Salonunu Temizle";
        private const string ClearBathroomTitle = "GÖREV 3/4: Banyoyu Temizle";
        private const string ClearUpperTitle = "GÖREV 4/4 (FİNAL): Üst Katı Temizle";
        private const string VictoryTitle = "TEBRİKLER! TÜM HİKAYE GÖREVLERİ TAMAMLANDI!";
        private const string FreeFlightTitle = "SERBEST UÇUŞ";
        private const string FreeFlightIntro = "SERBEST UÇUŞ: Barış ortamı — ama bir düşmana ateş edersen ARANIRSIN!";

        private const string Mission1Done = "GÖREV 1 TAMAMLANDI! Çalışma Odası Kapısı Açıldı";
        private const string Mission2Done = "GÖREV 2 TAMAMLANDI! Banyoya İlerle";
        private const string Mission3Done = "GÖREV 3 TAMAMLANDI! Üst Kat Finaline Çık";
        private const string LockedMessage = "Kapı kilitli! Önce çalışma odasındaki düşmanları temizle.";

        // Görev grupları (Stage sırasıyla aynı)
        private const int GroupStudy = 0, GroupSalon = 1, GroupBathroom = 2, GroupUpper = 3;

        [Tooltip("Görev 1 (çalışma odası) birim / kapı anahtarı adında geçen kelime.")]
        [SerializeField] private string _studyKeyword = "Library";
        [Tooltip("Görev 3 (banyo) birim / kapı anahtarı adında geçen kelime.")]
        [SerializeField] private string _bathroomKeyword = "Bathroom";
        [Tooltip("Görev 4 (üst kat) birim adında geçen kelime.")]
        [SerializeField] private string _upperKeyword = "Upper";
        [SerializeField] private float _deactivateDelay = 4f;
        [Tooltip("Zafer ekranından bu kadar (gerçek) sn sonra oyun durdurulur.")]
        [SerializeField] private float _victoryPauseDelay = 1.5f;

        private struct Tracked
        {
            public ITargetable Target;
            public GameObject GameObject;
            public int Group;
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

        public Stage CurrentStage { get; private set; } = Stage.ClearStudy;
        public int Remaining { get; private set; } = -1;
        public int StageTotal { get; private set; }
        /// <summary>Serbest Uçuş modunda (görev yok, kapılar açık).</summary>
        public bool IsFreeFlight { get; private set; }
        /// <summary>Düşürülen / yok edilen düşman sayısı (Hikaye: zafer ekranı, Serbest Uçuş: HUD).</summary>
        public int Kills { get; private set; }
        public string Title => TitleOf(CurrentStage);
        public string CounterLabel => "Kalan düşman";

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
            _enemies = new Tracked[fighters.Length + units.Length];
            int n = 0;
            for (int i = 0; i < fighters.Length; i++) _enemies[n++] = Track(fighters[i], fighters[i].gameObject);
            for (int i = 0; i < units.Length; i++) _enemies[n++] = Track(units[i], units[i].gameObject);

            _switches = FindObjectsByType<DoorSwitchTarget>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            if (GameSettings.Mode == GameMode.FreeFlight) StartFreeFlight();
            else StartStory();

            CacheVenueLights();
        }

        /// <summary>Hikaye: yalnızca Görev 1 birimleri etkin; çalışma odası kapısı kapalı ve kilitli.</summary>
        private void StartStory()
        {
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].GameObject != null) _enemies[i].GameObject.SetActive(_enemies[i].Group == GroupStudy);
            }
            SetSwitchesLocked(_studyKeyword, true);

            CurrentStage = Stage.ClearStudy;
            StageTotal = CountLeft(GroupStudy);
            Evaluate(true);
            Notify(Title);
        }

        /// <summary>Serbest Uçuş: tüm birimler etkin, tüm oda kapıları bildirimsiz açılır; görev aşamaları ve zafer devre dışı.</summary>
        private void StartFreeFlight()
        {
            IsFreeFlight = true;
            CurrentStage = Stage.FreeFlight;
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
                bool alive = e.Target.IsAlive;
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

        private Tracked Track(ITargetable target, GameObject go)
        {
            return new Tracked { Target = target, GameObject = go, Group = GroupOf(go.name) };
        }

        private int GroupOf(string unitName)
        {
            // Görev birimleri (editör kurucusu): "M1_" … "M4_" öneki
            if (unitName.Length > 3 && unitName[0] == 'M' && unitName[2] == '_' && unitName[1] >= '1' && unitName[1] <= '4') return unitName[1] - '1';
            // Oda birimleri: "Wing_<Oda>_…" (konak birimlerinin adındaki mobilya adı yanlış eşleşmesin diye yalnızca Wing_ önekli adlar)
            if (unitName.StartsWith("Wing_", StringComparison.Ordinal))
            {
                if (Has(unitName, _studyKeyword)) return GroupStudy;
                if (Has(unitName, _bathroomKeyword)) return GroupBathroom;
                if (Has(unitName, _upperKeyword)) return GroupUpper;
            }
            return GroupSalon;
        }

        private static bool Has(string text, string word)
        {
            return !string.IsNullOrEmpty(word) && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        }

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
                    if (!e.GameObject.activeInHierarchy || e.Target.IsAlive) continue;   // henüz başlamamış görevin birimi
                    e.Killed = true;
                    e.DeactivateAt = now + _deactivateDelay;
                    Kills++;
                    continue;
                }

                // Görevde ölen düşman tekrar doğmaz
                if (e.GameObject.activeSelf && (now >= e.DeactivateAt || e.Target.IsAlive)) e.GameObject.SetActive(false);
            }

            Evaluate(false);
        }

        private void Evaluate(bool force)
        {
            int remaining = RemainingFor(CurrentStage);
            while (remaining == 0 && CurrentStage != Stage.Victory)
            {
                CompleteStage(CurrentStage);
                EnterStage(CurrentStage + 1);
                remaining = RemainingFor(CurrentStage);
                force = true;
            }

            if (!force && remaining == Remaining) return;
            Remaining = remaining;
            Changed?.Invoke();
        }

        /// <summary>Biten görevin ödülü: kapı açılır + "GÖREV n TAMAMLANDI!" bildirimi.</summary>
        private void CompleteStage(Stage stage)
        {
            switch (stage)
            {
                case Stage.ClearStudy:
                    SetSwitchesLocked(_studyKeyword, false);
                    OpenSwitches(_studyKeyword);
                    Notify(Mission1Done);
                    break;
                case Stage.ClearSalon:
                    Notify(Mission2Done);
                    break;
                case Stage.ClearBathroom:
                    Notify(Mission3Done);
                    break;
            }
        }

        private void EnterStage(Stage stage)
        {
            CurrentStage = stage;
            if (stage == Stage.Victory)
            {
                StageTotal = 0;
                _victoryTime = Time.unscaledTime;
                Notify(VictoryTitle);
                return;
            }

            int group = (int)stage;
            for (int i = 0; i < _enemies.Length; i++)
            {
                ref Tracked e = ref _enemies[i];
                if (e.Group == group && !e.Killed && e.GameObject != null && !e.GameObject.activeSelf) e.GameObject.SetActive(true);
            }
            StageTotal = CountLeft(group);
        }

        private int RemainingFor(Stage stage)
        {
            return stage <= Stage.ClearUpper ? CountLeft((int)stage) : 0;
        }

        private int CountLeft(int group)
        {
            int count = 0;
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].Group == group && !_enemies[i].Killed && _enemies[i].GameObject != null) count++;
            }
            return count;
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
            switch (stage)
            {
                case Stage.ClearStudy: return ClearStudyTitle;
                case Stage.ClearSalon: return ClearSalonTitle;
                case Stage.ClearBathroom: return ClearBathroomTitle;
                case Stage.ClearUpper: return ClearUpperTitle;
                case Stage.FreeFlight: return FreeFlightTitle;
                default: return VictoryTitle;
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
