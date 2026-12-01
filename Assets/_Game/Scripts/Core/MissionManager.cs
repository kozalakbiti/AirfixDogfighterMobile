using System;
using AirfixDogfighter.AI;
using AirfixDogfighter.Combat;
using AirfixDogfighter.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.Core
{
    /// <summary>
    /// Sıralı görev akışı:
    ///   1) Ana Salonu Temizle — konaktaki (WingUnits dışındaki) tüm düşman uçak, tank ve askerler.
    ///   2) Banyo & Kütüphane kapı anahtarlarını vurarak odaları aç — anahtarlar vurgulanır.
    ///   3) Odalardaki düşmanları yok et — WingUnits altındaki (adı "Wing_" ile başlayan) birimler.
    ///   → "GÖREV TAMAMLANDI! ZAFER!" (Tekrar Oyna).
    /// Görev sırasında yok edilen düşman bir daha doğmaz: ölümünden _deactivateDelay sn sonra (ya da yeniden doğmaya
    /// kalkarsa hemen) GameObject'i kapatılır. AI kodu değiştirilmez; durum yalnızca IsAlive ile izlenir.
    /// Update'te allocation yoktur; HUD yalnızca Changed olayında güncellenir.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MissionManager : MonoBehaviour
    {
        public enum Stage { ClearSalon, OpenDoors, ClearRooms, Victory }

        private const string ClearSalonTitle = "GÖREV 1: Ana Salonu Temizle";
        private const string OpenDoorsTitle = "GÖREV 2: Banyo & Kütüphane Kapı Anahtarlarını Vurarak Odaları Aç!";
        private const string ClearRoomsTitle = "GÖREV 3: Odalardaki Düşmanları Yok Et";
        private const string VictoryTitle = "GÖREV TAMAMLANDI! ZAFER!";

        [Tooltip("Oda birimlerinin kök objesi (editör kurucusu bu adla oluşturur).")]
        [SerializeField] private string _wingUnitsRootName = "WingUnits";
        [Tooltip("Oda birimlerinin ad öneki.")]
        [SerializeField] private string _wingUnitPrefix = "Wing_";
        [SerializeField] private float _deactivateDelay = 4f;
        [Tooltip("Zafer ekranından bu kadar (gerçek) sn sonra oyun durdurulur.")]
        [SerializeField] private float _victoryPauseDelay = 1.5f;

        private struct Tracked
        {
            public ITargetable Target;
            public GameObject GameObject;
            public bool InRoom;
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

        public Stage CurrentStage { get; private set; } = Stage.ClearSalon;
        public int Remaining { get; private set; } = -1;
        public int StageTotal { get; private set; }
        public string Title => TitleOf(CurrentStage);
        /// <summary>Kalan sayacın etiketi ("Kalan düşman" / "Kapalı kapı").</summary>
        public string CounterLabel => CurrentStage == Stage.OpenDoors ? "Kapalı kapı" : "Kalan düşman";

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
        }

        private void OnEnable()
        {
            DoorSwitchTarget.Activated += OnSwitchActivated;
            AirfixPickup.Collected += OnPickupCollected;
        }

        private void OnDisable()
        {
            DoorSwitchTarget.Activated -= OnSwitchActivated;
            AirfixPickup.Collected -= OnPickupCollected;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            EnemyFighterAI[] fighters = FindObjectsByType<EnemyFighterAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            EnemyUnitBase[] units = FindObjectsByType<EnemyUnitBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            _enemies = new Tracked[fighters.Length + units.Length];
            int n = 0;
            for (int i = 0; i < fighters.Length; i++) _enemies[n++] = Track(fighters[i], fighters[i].gameObject);
            for (int i = 0; i < units.Length; i++) _enemies[n++] = Track(units[i], units[i].gameObject);

            _switches = FindObjectsByType<DoorSwitchTarget>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            CurrentStage = Stage.ClearSalon;
            StageTotal = CountLeft(false);
            Evaluate(true);
            Notify(Title);

            CacheVenueLights();
        }

        // ---------------------------------------------------------------- Mekân ışığı koruması
        // (Yeni dosya açmamak için savaş sahnesinde her zaman bulunan bu yöneticide.) Başlangıçta etkin olan mekân nokta/spot
        // ışıklarının şiddet ve menzili kaydedilir; LateUpdate'te herhangi bir paket script'i onları kapatsa ya da kıssa bile
        // enabled = true ve kayıtlı değerlerin altına düşmeme garanti edilir. Allocation yok (diziler Start'ta bir kez).

        [Header("Mekân ışığı koruması")]
        [Tooltip("Malikane lambaları uzaklaşınca sönmesin: kapatılsa / kısılsa bile her karede geri getirilir.")]
        [SerializeField] private bool _lockVenueLights = true;
        [SerializeField] private string[] _unitRootNames = { "PlayerPlane", "Enemies", "GroundUnits", "WingUnits" };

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
            Transform root = go.transform.root;
            bool inRoom = go.name.StartsWith(_wingUnitPrefix, StringComparison.Ordinal) ||
                          (root != null && root.name == _wingUnitsRootName);
            return new Tracked { Target = target, GameObject = go, InRoom = inRoom };
        }

        private void Update()
        {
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
                    if (e.Target.IsAlive) continue;
                    e.Killed = true;
                    e.DeactivateAt = now + _deactivateDelay;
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
                EnterStage(CurrentStage + 1);
                remaining = RemainingFor(CurrentStage);
                force = true;
            }

            if (!force && remaining == Remaining) return;
            Remaining = remaining;
            Changed?.Invoke();
        }

        private void EnterStage(Stage stage)
        {
            CurrentStage = stage;
            switch (stage)
            {
                case Stage.OpenDoors:
                    for (int i = 0; i < _switches.Length; i++)
                    {
                        if (_switches[i] != null) _switches[i].SetHighlighted(true);
                    }
                    StageTotal = _switches.Length;
                    Notify("Ana Salon Temizlendi! Kapı anahtarlarını vurun!");
                    break;
                case Stage.ClearRooms:
                    StageTotal = CountLeft(true);
                    Notify(ClearRoomsTitle);
                    break;
                case Stage.Victory:
                    StageTotal = 0;
                    _victoryTime = Time.unscaledTime;
                    Notify(VictoryTitle);
                    break;
            }
        }

        private int RemainingFor(Stage stage)
        {
            switch (stage)
            {
                case Stage.ClearSalon: return CountLeft(false);
                case Stage.OpenDoors: return ClosedSwitches();
                case Stage.ClearRooms: return CountLeft(true);
                default: return 0;
            }
        }

        private int CountLeft(bool inRoom)
        {
            int count = 0;
            for (int i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].InRoom == inRoom && !_enemies[i].Killed && _enemies[i].GameObject != null) count++;
            }
            return count;
        }

        private int ClosedSwitches()
        {
            int count = 0;
            for (int i = 0; i < _switches.Length; i++)
            {
                if (_switches[i] != null && !_switches[i].IsOpen) count++;
            }
            return count;
        }

        private static string TitleOf(Stage stage)
        {
            switch (stage)
            {
                case Stage.ClearSalon: return ClearSalonTitle;
                case Stage.OpenDoors: return OpenDoorsTitle;
                case Stage.ClearRooms: return ClearRoomsTitle;
                default: return VictoryTitle;
            }
        }

        private void OnSwitchActivated(DoorSwitchTarget sw)
        {
            Notify(sw.OpenMessage);
        }

        private static void OnPickupCollected(AirfixPickupKind kind, Vector3 position, string message)
        {
            Notify(message);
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
