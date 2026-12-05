using AirfixDogfighter.Flight;
using UnityEngine;

namespace AirfixDogfighter.UI
{
    /// <summary>Bir ithal uçak modelinin yerleşim verisi (editörde "Airfix" komutları ölçüp doldurur; Inspector'dan ince ayar yapılabilir).</summary>
    [System.Serializable]
    public sealed class PlaneModelEntry
    {
        public string Name;
        public GameObject Prefab;
        [Tooltip("Modeli uçak köküne göre +Z ileri, +Y yukarı olacak şekilde döndürür.")]
        public Vector3 Euler;
        [Tooltip("Kanat açıklığını mevcut oynanışa (≈3.4 m) eşitleyen ölçek.")]
        public float Scale = 1f;
        [Tooltip("Döndürme + ölçek sonrası model merkezinin uçak köküne ofseti.")]
        public Vector3 Offset;
        [Tooltip("Model içindeki pervane transform yolları (Transform.Find ile).")]
        public string[] PropellerPaths;
        [Tooltip("Makineli tüfek çıkışları (uçak kökü uzayında; kanat / burun).")]
        public Vector3[] Muzzles;
        public Vector3 RocketLauncher;
    }

    /// <summary>
    /// Seçili uçak modelini (Spitfire / Zero / P-38) yükler. Prosedürel maket modeli gizlenir, model ölçeklenip hizalanır,
    /// animator / script / collider'ları sökülür (uçuş fiziği kökteki collider ve AircraftController'da kalır),
    /// pervaneler döndürülür ve silah çıkışları (muzzle) modele göre taşınır.
    /// Savaş sahnesinde açılışta GameSettings.PlaneModel uygulanır ve uçağın PlaneStats kademeleri AircraftController'a
    /// aktarılır (hız, manevra, yakıt deposu, zırh); ana menüde MainMenuController Show() çağırır.
    /// </summary>
    public sealed class PlaneModelSelector : MonoBehaviour
    {
        [SerializeField] private PlaneModelEntry[] _models;
        [Tooltip("İthal model yüklenince gizlenecek prosedürel parçalar (Visual, Propeller).")]
        [SerializeField] private GameObject[] _proceduralParts;
        [Tooltip("Savaş sahnesi: WeaponSystem'in kullandığı muzzle transform'ları (yerleri modele göre taşınır).")]
        [SerializeField] private Transform[] _muzzles;
        [SerializeField] private Transform _rocketLauncher;
        [SerializeField] private AircraftController _aircraft;
        [SerializeField] private PlanePaint _paint;
        [SerializeField] private bool _applySavedOnAwake = true;
        [Header("Pervane (AircraftController yoksa sabit devir)")]
        [SerializeField] private float _idleRpm = 600f;
        [SerializeField] private float _rpmPerSpeed = 90f;
        [SerializeField] private float _menuRpm = 120f;

        private GameObject[] _instances;
        private Transform[][] _propellers;
        private Vector3[][] _propellerAxes;
        private int _current = -1;

        public int Count => _models != null ? _models.Length : 0;

        private void Awake()
        {
            _instances = new GameObject[Count];
            _propellers = new Transform[Count][];
            _propellerAxes = new Vector3[Count][];
            if (_applySavedOnAwake) Show(GameSettings.PlaneModel);
        }

        /// <summary>Modeli gösterir (ilk seferde bir kez oluşturur, sonra yalnızca aç/kapa). Prefab yoksa prosedürel model kalır.</summary>
        public void Show(int index)
        {
            if (Count == 0) return;
            index = Mathf.Clamp(index, 0, Count - 1);
            if (index == _current) return;
            // Savaş sahnesi: seçili uçağın hız / kontrol / yakıt / zırh kademeleri uçuşa uygulanır (ana menüde _aircraft yok)
            if (_aircraft != null) _aircraft.ApplyPlaneStats(PlaneStats.ForModel(index));

            if (_current >= 0 && _instances[_current] != null) _instances[_current].SetActive(false);
            _current = index;

            PlaneModelEntry e = _models[index];
            if (e.Prefab == null)
            {
                SetProcedural(true);
                return;
            }
            if (_instances[index] == null) Build(index, e);
            _instances[index].SetActive(true);
            CacheAxes(index);
            SetProcedural(false);
            PlaceWeapons(e);
        }

        private void Build(int index, PlaneModelEntry e)
        {
            var holder = new GameObject("Model_" + e.Name).transform;
            holder.SetParent(transform, false);
            holder.localPosition = e.Offset;
            holder.localRotation = Quaternion.Euler(e.Euler);
            holder.localScale = Vector3.one * e.Scale;
            // Pasif ebeveyn altında oluştur: paket scriptlerinin Awake/Start'ı hiç çalışmadan sökülür
            holder.gameObject.SetActive(false);

            GameObject model = Instantiate(e.Prefab, holder, false);
            model.name = e.Prefab.name;
            Strip(model);

            int layer = gameObject.layer;
            Transform[] all = model.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++) all[i].gameObject.layer = layer;

            // Pervaneler: dönüş ekseni = uçağın ileri yönü, her pervanenin kendi yerel uzayında (bir kez hesaplanır)
            int n = e.PropellerPaths != null ? e.PropellerPaths.Length : 0;
            var props = new System.Collections.Generic.List<Transform>(n);
            for (int i = 0; i < n; i++)
            {
                Transform p = FindDeep(model.transform, e.PropellerPaths[i]);
                if (p != null) props.Add(p);
            }
            _propellers[index] = props.ToArray();

            if (_paint != null) _paint.AddImportedRenderers(model.GetComponentsInChildren<Renderer>(true));
            _instances[index] = holder.gameObject;
        }

        /// <summary>Pervane dönüş ekseni = uçağın burun yönü, her pervanenin kendi yerel uzayında (model ilk gösterilince bir kez).</summary>
        private void CacheAxes(int index)
        {
            if (_propellerAxes[index] != null) return;
            Transform[] props = _propellers[index];
            var axes = new Vector3[props.Length];
            for (int i = 0; i < props.Length; i++) axes[i] = props[i].InverseTransformDirection(transform.forward).normalized;
            _propellerAxes[index] = axes;
        }

        /// <summary>
        /// Paket scriptleri, animator, collider ve rigidbody'ler kaldırılır (oynanış kökteki bileşenlerde).
        /// Yalnızca yüklemede bir kez çalışır; nesne henüz pasif olduğu için anında silinir.
        /// </summary>
        private static void Strip(GameObject model)
        {
            Component[] comps = model.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                Component c = comps[i];
                if (c is MonoBehaviour || c is Animator || c is Animation || c is Collider || c is AudioSource)
                {
                    DestroyImmediate(c);
                }
            }
            // Rigidbody'ler collider'lardan sonra kaldırılmalı
            Rigidbody[] bodies = model.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < bodies.Length; i++) DestroyImmediate(bodies[i]);
        }

        private static Transform FindDeep(Transform root, string pathOrName)
        {
            if (string.IsNullOrEmpty(pathOrName)) return null;
            Transform t = root.Find(pathOrName);
            if (t != null) return t;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name == pathOrName) return all[i];
            }
            return null;
        }

        private void SetProcedural(bool visible)
        {
            if (_proceduralParts == null) return;
            for (int i = 0; i < _proceduralParts.Length; i++)
            {
                if (_proceduralParts[i] != null) _proceduralParts[i].SetActive(visible);
            }
        }

        private void PlaceWeapons(PlaneModelEntry e)
        {
            if (_muzzles != null && e.Muzzles != null)
            {
                int count = Mathf.Min(_muzzles.Length, e.Muzzles.Length);
                for (int i = 0; i < count; i++)
                {
                    if (_muzzles[i] != null) _muzzles[i].localPosition = e.Muzzles[i];
                }
            }
            if (_rocketLauncher != null) _rocketLauncher.localPosition = e.RocketLauncher;
        }

        private void Update()
        {
            if (_current < 0 || _propellers == null) return;
            Transform[] props = _propellers[_current];
            if (props == null || props.Length == 0) return;

            float rpm, dt;
            if (_aircraft != null)
            {
                if (_aircraft.IsDestroyed) return;
                rpm = _idleRpm + _aircraft.CurrentSpeed * _rpmPerSpeed;
                dt = Time.deltaTime;
            }
            else
            {
                rpm = _menuRpm;
                dt = Time.unscaledDeltaTime;
            }

            float angle = rpm * 6f * dt; // rpm * 360 / 60
            Vector3[] axes = _propellerAxes[_current];
            for (int i = 0; i < props.Length; i++) props[i].Rotate(axes[i], angle, Space.Self);
        }
    }
}
