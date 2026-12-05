using System;
using AirfixDogfighter.Combat;
using UnityEngine;

namespace AirfixDogfighter.Flight
{
    /// <summary>
    /// Pistte tamir ve ikmal. Oyuncu Çalışma Odası'ndaki kendi hava üssüne (Airfix_LibraryRunway: pist, apron, hangar) inip
    /// tekerlekleri yerdeyken hızını _maxServiceSpeed altına düşürürse kısa bir oturma süresinden sonra zırh (can), yakıt,
    /// mermi ve roketler kademeli olarak dolar. HUD (MissionHUD) StateChanged olayıyla "ÜSSE İNİLDİ: TAMİR & İKMAL YAPILIYOR..."
    /// bandını açar / kapatır, bant görünürken Progress01'i okur.
    /// MissionManager oyuncu uçağına çalışma anında ekler (sahneye kaydedilmez). Update'te allocation yoktur.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RunwayResupply : MonoBehaviour
    {
        public const string ServiceMessage = "ÜSSE İNİLDİ: TAMİR & İKMAL YAPILIYOR...";
        public const string DoneMessage = "İKMAL TAMAMLANDI — KALKIŞA HAZIR!";

        [SerializeField] private AircraftController _aircraft;
        [SerializeField] private WeaponSystem _weapons;

        [Header("Pist bölgesi")]
        [SerializeField] private string _runwayName = "Airfix_LibraryRunway";
        [Tooltip("Bu adlı pist parçalarının sınırları birleşerek ikmal bölgesini oluşturur.")]
        [SerializeField] private string[] _surfaceNames = { "Runway_Base", "Apron_Slab", "Hangar_Floor" };
        [Tooltip("Pist bulunamazsa kullanılan bölge (Çalışma Odası pisti).")]
        [SerializeField] private Bounds _fallbackZone = new Bounds(new Vector3(84.4f, 1.5f, 158f), new Vector3(23f, 5f, 18f));
        [SerializeField] private float _zoneMargin = 1f;

        [Header("İkmal")]
        [Tooltip("Yerde bu hızın altına inince ikmal başlar (taksi hızı ≈ 8.7, kalkış ≈ 7.5).")]
        [SerializeField] private float _maxServiceSpeed = 3.5f;
        [SerializeField] private float _settleTime = 0.6f;
        [Tooltip("Boş zırhın tamamen dolma süresi (sn).")]
        [SerializeField] private float _fullRepairTime = 6f;
        [SerializeField] private float _fullRefuelTime = 5f;
        [SerializeField] private float _fullAmmoTime = 5f;

        /// <summary>İkmal başladı / bitti / tamamlandı (HUD). Her kare değil, yalnızca durum değişince.</summary>
        public static event Action<RunwayResupply> StateChanged;

        public static RunwayResupply Instance { get; private set; }

        public bool IsServicing { get; private set; }
        public bool IsComplete { get; private set; }
        /// <summary>Zırh, yakıt, mermi ve roket doluluğunun ortalaması (0–1).</summary>
        public float Progress01 { get; private set; }

        private Transform _transform;
        private Bounds _zone;
        private float _settle;
        private float _ammoCarry;
        private float _rocketCarry;
        private bool _hasFlown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            StateChanged = null;
            Instance = null;
        }

        private void Awake()
        {
            Instance = this;
            _transform = transform;
            if (_aircraft == null) _aircraft = GetComponent<AircraftController>();
            if (_weapons == null) _weapons = GetComponent<WeaponSystem>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            _zone = _fallbackZone;
            GameObject runway = GameObject.Find(_runwayName);
            if (runway == null) return;

            Renderer[] renderers = runway.GetComponentsInChildren<Renderer>(true);
            bool any = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (Array.IndexOf(_surfaceNames, renderers[i].name) < 0) continue;
                if (!any) _zone = renderers[i].bounds;
                else _zone.Encapsulate(renderers[i].bounds);
                any = true;
            }
            if (!any) return;

            // Tekerlekler yüzeyin biraz üstünde: dikeyde pay bırak
            Vector3 min = _zone.min - new Vector3(_zoneMargin, 1f, _zoneMargin);
            Vector3 max = _zone.max + new Vector3(_zoneMargin, 3f, _zoneMargin);
            _zone.SetMinMax(min, max);
        }

        private void Update()
        {
            if (_aircraft == null) return;
            // Yalnızca bir uçuştan sonra piste inince (açılıştaki pist başlangıcı ikmal sayılmaz)
            if (!_hasFlown)
            {
                if (_aircraft.IsGrounded || _aircraft.IsDestroyed) return;
                _hasFlown = true;
            }

            bool onPad = !_aircraft.IsDestroyed && _aircraft.IsGrounded && _aircraft.CurrentSpeed <= _maxServiceSpeed &&
                         _zone.Contains(_transform.position);
            if (!onPad)
            {
                _settle = 0f;
                if (IsServicing) SetState(false, false);
                return;
            }

            _settle += Time.deltaTime;
            if (_settle < _settleTime) return;
            if (!IsServicing)
            {
                // Her şey doluyken (ör. pistte kalkışa hazır başlangıç) bant açılmaz
                if (IsFull()) return;
                SetState(true, false);
            }

            float dt = Time.deltaTime;
            float maxHealth = _aircraft.MaxHealth;
            if (_aircraft.Health < maxHealth) _aircraft.Heal(maxHealth * dt / Mathf.Max(0.1f, _fullRepairTime));
            if (_aircraft.Fuel01 < 1f) _aircraft.Refuel(dt / Mathf.Max(0.1f, _fullRefuelTime));

            float ammo01 = 1f, rockets01 = 1f;
            if (_weapons != null)
            {
                float rate = dt / Mathf.Max(0.1f, _fullAmmoTime);
                int bullets = 0, rockets = 0;
                if (_weapons.Ammo < _weapons.MaxAmmo)
                {
                    _ammoCarry += _weapons.MaxAmmo * rate;
                    bullets = (int)_ammoCarry;
                    _ammoCarry -= bullets;
                }
                if (_weapons.Rockets < _weapons.MaxRockets)
                {
                    _rocketCarry += _weapons.MaxRockets * rate;
                    rockets = (int)_rocketCarry;
                    _rocketCarry -= rockets;
                }
                if (bullets > 0 || rockets > 0) _weapons.AddAmmo(bullets, rockets);
                ammo01 = (float)_weapons.Ammo / Mathf.Max(1, _weapons.MaxAmmo);
                rockets01 = (float)_weapons.Rockets / Mathf.Max(1, _weapons.MaxRockets);
            }

            float health01 = maxHealth > 0f ? _aircraft.Health / maxHealth : 1f;
            Progress01 = Mathf.Clamp01((health01 + _aircraft.Fuel01 + ammo01 + rockets01) * 0.25f);

            bool complete = health01 >= 0.999f && _aircraft.Fuel01 >= 0.999f && ammo01 >= 0.999f && rockets01 >= 0.999f;
            if (complete && !IsComplete) SetState(true, true);
        }

        private bool IsFull()
        {
            if (_aircraft.Health < _aircraft.MaxHealth || _aircraft.Fuel01 < 0.999f) return false;
            return _weapons == null || (_weapons.Ammo >= _weapons.MaxAmmo && _weapons.Rockets >= _weapons.MaxRockets);
        }

        private void SetState(bool servicing, bool complete)
        {
            IsServicing = servicing;
            IsComplete = complete;
            if (!servicing)
            {
                _ammoCarry = 0f;
                _rocketCarry = 0f;
            }
            StateChanged?.Invoke(this);
        }
    }
}
