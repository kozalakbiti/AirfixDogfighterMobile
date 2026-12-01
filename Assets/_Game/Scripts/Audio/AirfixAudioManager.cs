using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using UnityEngine;

namespace AirfixDogfighter.Audio
{
    /// <summary>
    /// Dış ses dosyası gerektirmeyen prosedürel ses efektleri. Tüm klipler Awake'te AudioClip.Create ile bir kez sentezlenir
    /// (22.05 kHz mono, toplam ~0.2 MB); oyun sırasında allocation yapılmaz.
    ///   • Pervane motoru: döngüsel klip, perdesi ve sesi uçak hızına göre değişir.
    ///   • Makineli tüfek (hız sınırlı), roket fırlatma, patlama (3D, havuzlanmış kaynaklar),
    ///     power-up toplama ve kapı anahtarı açılma sesi.
    /// Olaylar: WeaponSystem.BulletFired / RocketFired, CombatFx.ExplosionPlayed, AirfixPickup.Collected, DoorSwitchTarget.Activated.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AirfixAudioManager : MonoBehaviour
    {
        private const int SampleRate = 22050;
        private const int PoolSize = 8;

        [Tooltip("Boşsa sahnedeki AircraftController bulunur.")]
        [SerializeField] private AircraftController _player;

        [Header("Ses düzeyleri")]
        [SerializeField, Range(0f, 1f)] private float _masterVolume = 0.8f;
        [SerializeField, Range(0f, 1f)] private float _gunVolume = 0.35f;
        [SerializeField, Range(0f, 1f)] private float _rocketVolume = 0.6f;
        [SerializeField, Range(0f, 1f)] private float _explosionVolume = 0.9f;
        [SerializeField, Range(0f, 1f)] private float _uiVolume = 0.7f;

        [Header("Motor (pervane hava darbeleri + rüzgar)")]
        [Tooltip("Rölantide / tam turboda saniyedeki hava darbesi sayısı (pıt-pıt hızı).")]
        [SerializeField, Range(24f, 38f)] private float _pulseRateMin = 24f;
        [SerializeField, Range(24f, 38f)] private float _pulseRateMax = 38f;
        [Tooltip("Motorun toplam (darbe + rüzgar) en yüksek ses düzeyi; 0.14'ü asla geçmez, ana ses çarpanı uygulanmaz.")]
        [SerializeField, Range(0f, MaxEngineVolume)] private float _engineVolumeMax = MaxEngineVolume;
        [Tooltip("Rölantide toplam düzeyin oranı.")]
        [SerializeField, Range(0.3f, 1f)] private float _idleVolumeFactor = 0.6f;
        [Tooltip("Toplam düzey içinde rüzgarın payı (hızla artar).")]
        [SerializeField, Range(0f, 0.5f)] private float _windShare = 0.3f;
        [Tooltip("Toy ölçeğinde (1 m = 10 birim) 3D seslerin duyulma mesafeleri.")]
        [SerializeField] private float _minDistance = 25f;
        [SerializeField] private float _maxDistance = 600f;
        [SerializeField] private float _gunInterval = 0.055f;

        private const float PulseBaseRate = 24f;     // klip 24 darbe/sn ile sentezlenir; hız perdeyle ölçeklenir
        private const float MaxEngineVolume = 0.14f;

        private AudioClip _windClip;
        private AudioSource _windSource;

        private System.Action _onDryFired;
        private AudioClip _engineClip, _gunClip, _rocketClip, _explosionClip, _pickupClip, _switchClip, _shatterClip, _techUpClip, _dryFireClip;
        private System.Action<int> _onTechLevelUp;
        private AudioSource _engineSource;
        private AudioSource _playerSource;     // 2D: makineli tüfek
        private AudioSource _uiSource;         // 2D: roket, power-up, kapı anahtarı
        private AudioSource[] _pool;           // 3D: patlamalar, dünya sesleri
        private int _poolIndex;
        private WeaponSystem _weapons;
        private float _lastGunTime = -1f;
        private float _engineLevel;

        private void Awake()
        {
            if (_player == null) _player = FindAnyObjectByType<AircraftController>();
            if (_player != null) _weapons = _player.GetComponent<WeaponSystem>();

            var random = new System.Random(1578);
            _engineClip = SynthesizeAirPulses();
            _windClip = SynthesizeWind(random);
            _gunClip = Synthesize("Sfx_Gun", 0.11f, random, GunSample);
            _rocketClip = Synthesize("Sfx_Rocket", 0.75f, random, RocketSample);
            _explosionClip = Synthesize("Sfx_Explosion", 1.4f, random, ExplosionSample);
            _pickupClip = Synthesize("Sfx_Pickup", 0.5f, random, PickupSample);
            _switchClip = Synthesize("Sfx_Switch", 0.6f, random, SwitchSample);
            _shatterClip = Synthesize("Sfx_Shatter", 0.7f, random, ShatterSample);
            _techUpClip = Synthesize("Sfx_TechLevelUp", 1.5f, random, TechLevelUpSample);
            _dryFireClip = Synthesize("Sfx_DryFire", 0.09f, random, DryFireSample);
            _onDryFired = OnDryFired;
            _onTechLevelUp = OnTechLevelUp;

            _engineSource = CreateSource("Engine", 0f);
            _engineSource.clip = _engineClip;
            _engineSource.loop = true;
            _engineSource.volume = 0f;
            _windSource = CreateSource("Wind", 0f);
            _windSource.clip = _windClip;
            _windSource.loop = true;
            _windSource.volume = 0f;
            _playerSource = CreateSource("Gun2D", 0f);
            _uiSource = CreateSource("Ui2D", 0f);

            _pool = new AudioSource[PoolSize];
            for (int i = 0; i < PoolSize; i++) _pool[i] = CreateSource("World3D_" + i, 0.85f);
        }

        private void OnEnable()
        {
            if (_weapons != null)
            {
                _weapons.BulletFired += OnBulletFired;
                _weapons.RocketFired += OnRocketFired;
                _weapons.DryFired += _onDryFired;
            }
            CombatFx.ExplosionPlayed += OnExplosion;
            AirfixPickup.Collected += OnPickup;
            DoorSwitchTarget.Activated += OnSwitch;
            BreakableProp.Broken += OnPropBroken;
            BreakableProp.StarCollected += OnStarCollected;
            TechLevelManager.LevelUp += _onTechLevelUp;
        }

        private void OnDisable()
        {
            if (_weapons != null)
            {
                _weapons.BulletFired -= OnBulletFired;
                _weapons.RocketFired -= OnRocketFired;
                _weapons.DryFired -= _onDryFired;
            }
            CombatFx.ExplosionPlayed -= OnExplosion;
            AirfixPickup.Collected -= OnPickup;
            DoorSwitchTarget.Activated -= OnSwitch;
            BreakableProp.Broken -= OnPropBroken;
            BreakableProp.StarCollected -= OnStarCollected;
            TechLevelManager.LevelUp -= _onTechLevelUp;
        }

        private void Start()
        {
            if (_player == null) return;
            _engineSource.Play();
            _windSource.Play();
        }

        private void Update()
        {
            if (_player == null) return;

            // Motor: hız → 55–95 Hz uğultu ve 0.12–0.18 ses düzeyi. Uçak düşerken söner.
            float speed01 = Mathf.InverseLerp(0f, Mathf.Max(1f, _player.BoostSpeed), _player.CurrentSpeed);
            // Toplam (darbe + rüzgar) hiçbir zaman 0.14'ü geçmez
            float maxVolume = Mathf.Min(_engineVolumeMax, MaxEngineVolume);
            float target = _player.IsDestroyed ? 0f : maxVolume * Mathf.Lerp(_idleVolumeFactor, 1f, speed01);
            _engineLevel = Mathf.MoveTowards(_engineLevel, target, Time.unscaledDeltaTime * 0.4f);
            float wind = Mathf.Clamp01(_windShare * (0.4f + 0.6f * speed01));
            _engineSource.volume = _engineLevel * (1f - wind);
            _windSource.volume = _engineLevel * wind;

            float paused = Time.timeScale > 0f ? 1f : 0.85f;
            float rate = Mathf.Lerp(_pulseRateMin, Mathf.Max(_pulseRateMin, _pulseRateMax), speed01);   // 24–38 darbe/sn
            _engineSource.pitch = rate / PulseBaseRate * paused;
            _windSource.pitch = Mathf.Lerp(0.85f, 1.2f, speed01) * paused;
        }

        // ---------------------------------------------------------------- Olaylar

        private void OnBulletFired()
        {
            float now = Time.time;
            if (now - _lastGunTime < _gunInterval) return;   // 28 atış/sn'de ses yığılmasın
            _lastGunTime = now;
            _playerSource.pitch = 0.92f + Random.value * 0.16f;
            _playerSource.PlayOneShot(_gunClip, _gunVolume * _masterVolume);
        }

        /// <summary>Boş tetik: metalik kuru "tık" (mermi/roket bitti).</summary>
        private void OnDryFired()
        {
            _uiSource.pitch = 0.95f + Random.value * 0.1f;
            _uiSource.PlayOneShot(_dryFireClip, _uiVolume * 0.8f * _masterVolume);
        }

        private void OnRocketFired()
        {
            _uiSource.pitch = 1f;
            _uiSource.PlayOneShot(_rocketClip, _rocketVolume * _masterVolume);
        }

        private void OnExplosion(Vector3 point, float scale)
        {
            PlayAt(_explosionClip, point, _explosionVolume * Mathf.Clamp(scale, 0.5f, 1.3f), 0.85f + Random.value * 0.2f);
        }

        private void OnPickup(AirfixPickupKind kind, Vector3 position, string message)
        {
            _uiSource.pitch = kind == AirfixPickupKind.Repair ? 1f : kind == AirfixPickupKind.Rockets ? 1.12f : 0.9f;
            _uiSource.PlayOneShot(_pickupClip, _uiVolume * _masterVolume);
        }

        private void OnSwitch(DoorSwitchTarget sw)
        {
            _uiSource.pitch = 1f;
            _uiSource.PlayOneShot(_switchClip, _uiVolume * _masterVolume);
            PlayAt(_switchClip, sw.transform.position, _uiVolume * 0.6f, 0.7f);   // kapı mekanizması (alçak)
        }

        private void OnPropBroken(Vector3 position)
        {
            PlayAt(_shatterClip, position, _explosionVolume * 0.7f, 0.9f + Random.value * 0.25f);
        }

        private void OnStarCollected(Vector3 position)
        {
            _uiSource.pitch = 1.3f;
            _uiSource.PlayOneShot(_pickupClip, _uiVolume * _masterVolume);
        }

        private void OnTechLevelUp(int level)
        {
            _uiSource.pitch = 1f + (level - 2) * 0.04f;   // her seviyede biraz daha parlak
            _uiSource.PlayOneShot(_techUpClip, _uiVolume * _masterVolume);
        }

        private void PlayAt(AudioClip clip, Vector3 position, float volume, float pitch)
        {
            AudioSource source = _pool[_poolIndex];
            _poolIndex = (_poolIndex + 1) % _pool.Length;
            source.transform.position = position;
            source.pitch = pitch;
            source.clip = clip;
            source.volume = volume * _masterVolume;
            source.Play();
        }

        private AudioSource CreateSource(string sourceName, float spatialBlend)
        {
            var go = new GameObject(sourceName);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = spatialBlend;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = _minDistance;
            source.maxDistance = _maxDistance;
            source.dopplerLevel = 0f;
            return source;
        }

        // ---------------------------------------------------------------- Sentez (yalnızca Awake)

        private delegate float SampleFunc(float t, float duration, System.Random random, ref float state);

        private static AudioClip Synthesize(string clipName, float duration, System.Random random, SampleFunc func)
        {
            int length = Mathf.CeilToInt(duration * SampleRate);
            var data = new float[length];
            float state = 0f;
            for (int i = 0; i < length; i++)
            {
                data[i] = Mathf.Clamp(func((float)i / SampleRate, duration, random, ref state), -1f, 1f);
            }

            // Tık sesi olmasın: son 5 ms sönümlenir (döngüsel motor uğultusu ayrı sentezlenir)
            {
                int fade = Mathf.Min(length, SampleRate / 200);
                for (int i = 0; i < fade; i++) data[length - 1 - i] *= (float)i / fade;
            }

            AudioClip clip = AudioClip.Create(clipName, length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static float Noise(System.Random random) => (float)(random.NextDouble() * 2.0 - 1.0);
        private static float Sine(float hz, float t) => Mathf.Sin(2f * Mathf.PI * hz * t);
        /// <summary>
        /// Pervane/piston "pıt-pıt-pıt": sürekli ton yok; saniyede 24 yumuşak hava basıncı darbesi (yükseltilmiş kosinüs tepesi,
        /// aralarda sessizlik), ~220 Hz'de iki kademe low-pass, DC çıkarılmış. Hız arttıkça perde ile 38 darbe/sn'ye çıkar.
        /// Kusursuz döngü: 1 sn'de tam 24 darbe; filtre 2 sn çalıştırılıp oturmuş son 1 sn alınır.
        /// </summary>
        private static AudioClip SynthesizeAirPulses()
        {
            const int pulses = (int)PulseBaseRate;          // 1 sn'de 24 darbe → kusursuz döngü
            const float width = 0.45f;                      // darbe, periyodun %45'i kadar sürer; arası sessiz
            int length = SampleRate;
            var data = new float[length];

            // Darbe başına hafif düzensizlik (her döngüde aynı; iki kanatlı pervane gibi güçlü/zayıf sırası)
            var amps = new float[pulses];
            var random = new System.Random(24);
            for (int k = 0; k < pulses; k++) amps[k] = (k % 2 == 0 ? 1f : 0.82f) * (0.9f + 0.1f * (float)random.NextDouble());

            float alpha = 1f - Mathf.Exp(-2f * Mathf.PI * 220f / SampleRate);
            float lp1 = 0f, lp2 = 0f;
            for (int i = 0; i < length * 2; i++)               // ilk saniye filtreyi oturtur
            {
                float cycles = (float)(i % length) / SampleRate * PulseBaseRate;
                int k = (int)cycles % pulses;
                float phase = cycles - Mathf.Floor(cycles);
                float bump = phase < width ? 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * phase / width) : 0f;   // yumuşak basınç tepesi
                lp1 += (bump * amps[k] - lp1) * alpha;
                lp2 += (lp1 - lp2) * alpha;
                if (i >= length) data[i - length] = lp2;
            }

            // DC (sürekli basınç) çıkarılır, tepe 0.9'a normalize edilir
            float mean = 0f;
            for (int i = 0; i < length; i++) mean += data[i];
            mean /= length;
            float peak = 0.0001f;
            for (int i = 0; i < length; i++)
            {
                data[i] -= mean;
                peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            }
            float gain = 0.9f / peak;
            for (int i = 0; i < length; i++) data[i] *= gain;

            AudioClip clip = AudioClip.Create("Sfx_EnginePulses", length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>
        /// Çok hafif hava akımı: band sınırlı gürültü (~70–600 Hz), 0.5 Hz yavaş dalgalanma. 2 sn'lik döngü, uçları
        /// 0.5 sn çapraz geçişle birleştirilir (tık yok).
        /// </summary>
        private static AudioClip SynthesizeWind(System.Random random)
        {
            int length = SampleRate * 2;
            int fade = SampleRate / 2;
            var raw = new float[length + fade];
            float lowA = 1f - Mathf.Exp(-2f * Mathf.PI * 600f / SampleRate);
            float rumbleA = 1f - Mathf.Exp(-2f * Mathf.PI * 70f / SampleRate);
            float lp1 = 0f, lp2 = 0f, rumble = 0f;
            for (int i = 0; i < raw.Length; i++)
            {
                lp1 += (Noise(random) - lp1) * lowA;
                lp2 += (lp1 - lp2) * lowA;
                rumble += (lp2 - rumble) * rumbleA;
                float gust = 0.75f + 0.25f * Sine(0.5f, (float)i / SampleRate);
                raw[i] = (lp2 - rumble) * gust;
            }

            var data = new float[length];
            float peak = 0.0001f;
            for (int i = 0; i < length; i++)
            {
                float v = raw[i];
                if (i < fade)
                {
                    float w = (float)i / fade;
                    v = raw[i] * w + raw[length + i] * (1f - w);
                }
                data[i] = v;
                peak = Mathf.Max(peak, Mathf.Abs(v));
            }
            float gain = 0.8f / peak;
            for (int i = 0; i < length; i++) data[i] *= gain;

            AudioClip clip = AudioClip.Create("Sfx_Wind", length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Porselen/cam kırılması: kısa parlak gürültü + rastgele frekanslı çınlamalar.</summary>
        private static float ShatterSample(float t, float d, System.Random r, ref float hp)
        {
            float n = Noise(r);
            float bright = (n - hp) * Mathf.Exp(-t * 22f);   // yüksek geçiren gürültü (şangırtı)
            hp = n;
            float clinks = Sine(2350f, t) * Mathf.Exp(-t * 9f) * 0.25f +
                           Sine(3120f, t + 0.03f) * Mathf.Exp(-Mathf.Max(0f, t - 0.05f) * 11f) * (t > 0.05f ? 0.2f : 0f) +
                           Sine(1780f, t) * Mathf.Exp(-Mathf.Max(0f, t - 0.12f) * 8f) * (t > 0.12f ? 0.18f : 0f);
            return (bright * 0.55f + clinks) * Mathf.Min(1f, t * 400f);
        }

        private static float GunSample(float t, float d, System.Random r, ref float lowpass)
        {
            lowpass += (Noise(r) - lowpass) * 0.55f;
            float crack = lowpass * Mathf.Exp(-t * 55f);
            float thump = Sine(110f - t * 400f, t) * Mathf.Exp(-t * 32f);
            return (crack * 0.9f + thump * 0.7f);
        }

        private static float RocketSample(float t, float d, System.Random r, ref float lowpass)
        {
            float cutoff = Mathf.Lerp(0.08f, 0.45f, t / d);                 // açılan "fşşş"
            lowpass += (Noise(r) - lowpass) * cutoff;
            float env = Mathf.Min(1f, t * 30f) * Mathf.Exp(-t * 2.6f);
            float whistle = Sine(Mathf.Lerp(260f, 720f, t / d), t) * 0.25f;
            return (lowpass * 1.3f + whistle) * env;
        }

        private static float ExplosionSample(float t, float d, System.Random r, ref float brown)
        {
            brown = Mathf.Clamp(brown + Noise(r) * 0.12f, -1f, 1f) * 0.985f;   // kahverengi gürültü (gürleme)
            float crack = Noise(r) * Mathf.Exp(-t * 18f) * 0.5f;
            float boom = Sine(48f, t) * Mathf.Exp(-t * 5f) * 0.6f;
            return (brown * 2.2f * Mathf.Exp(-t * 2.4f) + crack + boom) * Mathf.Min(1f, t * 200f);
        }

        /// <summary>Yükselen üç nota (La majör arpej) + parıltı.</summary>
        private static float PickupSample(float t, float d, System.Random r, ref float s)
        {
            float step = 0.12f;
            int note = Mathf.Min(2, (int)(t / step));
            float hz = note == 0 ? 880f : note == 1 ? 1108.73f : 1318.51f;
            float local = t - note * step;
            float env = Mathf.Min(1f, local * 300f) * Mathf.Exp(-local * (note == 2 ? 7f : 14f));
            return (Sine(hz, t) * 0.6f + Sine(hz * 2f, t) * 0.15f) * env;
        }

        /// <summary>
        /// Teknoloji seviyesi fanfarı: pirinç tınılı (testere benzeri harmonikler) Do–Mi–Sol–Do' yükselen arpej, son nota uzun
        /// ve titreşimli (vibrato), üstte hafif parıltı (yüksek oktav). ~1.5 sn.
        /// </summary>
        private static float TechLevelUpSample(float t, float d, System.Random r, ref float s)
        {
            const float step = 0.13f;
            int note = Mathf.Min(3, (int)(t / step));
            float hz = note == 0 ? 523.25f : note == 1 ? 659.25f : note == 2 ? 783.99f : 1046.5f;
            float local = t - note * step;
            if (note == 3) hz *= 1f + 0.006f * Sine(6f, t);                       // son notada vibrato
            float brass = Sine(hz, t) * 0.55f + Sine(hz * 2f, t) * 0.25f + Sine(hz * 3f, t) * 0.12f + Sine(hz * 4f, t) * 0.06f;
            float env = Mathf.Min(1f, local * 120f) * (note == 3 ? Mathf.Exp(-local * 2.2f) : Mathf.Exp(-local * 9f) * 0.8f + 0.2f);
            float sparkle = Sine(hz * 4f, t) * Mathf.Exp(-local * 18f) * 0.15f;
            return (brass + sparkle) * env * 0.85f;
        }

        /// <summary>Mekanik tık + iki tonlu yükselen onay sesi.</summary>
        private static float SwitchSample(float t, float d, System.Random r, ref float s)
        {
            float click = t < 0.015f ? Noise(r) * (1f - t / 0.015f) : 0f;
            float hz = t < 0.18f ? 523.25f : 783.99f;
            float local = t < 0.18f ? t : t - 0.18f;
            float tone = Mathf.Clamp(Sine(hz, t) * 1.6f, -1f, 1f) * 0.35f;   // yumuşak kare
            float env = Mathf.Min(1f, local * 200f) * Mathf.Exp(-local * 6f);
            return click * 0.8f + tone * env;
        }

        /// <summary>Kuru tetik: kısa gürültü vuruşu + 2.4 kHz metal "tink" (hızlı sönüm), 20 ms sonra küçük geri tepme.</summary>
        private static float DryFireSample(float t, float d, System.Random r, ref float s)
        {
            float hit = Noise(r) * Mathf.Exp(-t * 900f);
            float tink = Sine(2400f, t) * Mathf.Exp(-t * 140f) * 0.45f;
            float t2 = t - 0.022f;
            float back = t2 > 0f ? (Noise(r) * Mathf.Exp(-t2 * 1200f) * 0.5f + Sine(1700f, t2) * Mathf.Exp(-t2 * 180f) * 0.25f) : 0f;
            return Mathf.Clamp(hit * 0.7f + tink + back, -1f, 1f);
        }
    }
}
