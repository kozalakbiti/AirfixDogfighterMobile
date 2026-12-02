using UnityEngine;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Maket uçağa boya deseni uygular. Adı "<önek>Body / Wing / Control / Accent" olan materyaller ilk kullanımda bir kez
    /// kopyalanır (paylaşılan asset'ler değişmez) ve renkleri GameSettings.PaintSchemes'ten ayarlanır.
    /// Savaş sahnesinde önek "Plane_Player", ana menüdeki maket uçakta "Menu_Plane".
    /// </summary>
    public sealed class PlanePaint : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly string[] SlotSuffixes = { "Body", "Wing", "Control", "Accent" };

        [SerializeField] private string _materialPrefix = "Plane_Player";
        [Tooltip("Açılışta PlayerPrefs'teki seçili deseni uygula.")]
        [SerializeField] private bool _applySavedOnStart = true;

        [Tooltip("İthal (dokulu) uçak modellerinde desen rengi dokunun üstüne bu oranda ton olarak karışır (0 = orijinal kaplama).")]
        [SerializeField, Range(0f, 1f)] private float _importedTintStrength = 0.5f;

        private readonly Material[] _clones = new Material[4];
        private bool _prepared;

        // İthal modeller (Spitfire / Zero / P-38): materyal kopyaları + orijinal renkleri
        private readonly System.Collections.Generic.List<Material> _tintClones = new System.Collections.Generic.List<Material>();
        private readonly System.Collections.Generic.List<Color> _tintBase = new System.Collections.Generic.List<Color>();
        private int _scheme = -1;

        private void Start()
        {
            if (_applySavedOnStart) Apply(GameSettings.PlanePaint);
        }

        public void Apply(int schemeIndex)
        {
            Prepare();
            _scheme = Mathf.Clamp(schemeIndex, 0, GameSettings.PaintSchemes.Length - 1);
            PlanePaintScheme s = GameSettings.PaintSchemes[_scheme];
            SetColor(0, s.Body);
            SetColor(1, s.Wing);
            SetColor(2, s.Control);
            SetColor(3, s.Accent);
            ApplyTint(s.Body);
        }

        /// <summary>
        /// İthal bir uçak modelinin renderer'larını boyanabilir yapar (PlaneModelSelector model yükleyince bir kez çağırır).
        /// Cam / lastik / saydam materyaller atlanır; diğerlerinin kopyası alınır ve desen rengi ton olarak uygulanır.
        /// </summary>
        public void AddImportedRenderers(Renderer[] renderers)
        {
            var map = new System.Collections.Generic.Dictionary<Material, Material>();
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] mats = renderers[r].sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || !IsPaintable(m)) continue;
                    if (!map.TryGetValue(m, out Material clone))
                    {
                        clone = new Material(m) { name = m.name + "_Paint" };
                        map.Add(m, clone);
                        _tintClones.Add(clone);
                        _tintBase.Add(clone.HasProperty(BaseColorId) ? clone.GetColor(BaseColorId) : Color.white);
                    }
                    mats[i] = clone;
                    changed = true;
                }
                if (changed) renderers[r].sharedMaterials = mats;
            }
            if (_scheme >= 0) ApplyTint(GameSettings.PaintSchemes[_scheme].Body);
        }

        private static bool IsPaintable(Material m)
        {
            if (m.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent) return false;
            string n = m.name.ToLowerInvariant();
            // Nişan / işaretler (rondel, yıldız, haç) desenle boyanmaz: ulusal renkleri korunur
            return !(n.Contains("glass") || n.Contains("window") || n.Contains("rubber") || n.Contains("tire") || n.Contains("tyre") ||
                     n.Contains("insignia"));
        }

        private void ApplyTint(Color body)
        {
            if (_tintClones.Count == 0) return;
            // Desen rengini parlaklığından arındır (yalnızca renk tonu) → dokuyu karartmadan boyar
            float max = Mathf.Max(0.001f, Mathf.Max(body.r, Mathf.Max(body.g, body.b)));
            Color hue = new Color(body.r / max, body.g / max, body.b / max, 1f);
            Color tint = Color.Lerp(Color.white, hue, _importedTintStrength);
            for (int i = 0; i < _tintClones.Count; i++)
            {
                Color c = _tintBase[i] * tint;
                c.a = _tintBase[i].a;
                if (_tintClones[i].HasProperty(BaseColorId)) _tintClones[i].SetColor(BaseColorId, c);
            }
        }

        private void Prepare()
        {
            if (_prepared) return;
            _prepared = true;
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    int slot = SlotOf(mats[i]);
                    if (slot < 0) continue;
                    if (_clones[slot] == null) _clones[slot] = new Material(mats[i]) { name = mats[i].name + "_Paint" };
                    mats[i] = _clones[slot];
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        private int SlotOf(Material m)
        {
            if (m == null || string.IsNullOrEmpty(_materialPrefix)) return -1;
            string n = m.name;
            if (!n.StartsWith(_materialPrefix, System.StringComparison.Ordinal)) return -1;
            for (int i = 0; i < SlotSuffixes.Length; i++)
            {
                if (n.Length == _materialPrefix.Length + SlotSuffixes[i].Length &&
                    n.EndsWith(SlotSuffixes[i], System.StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return -1;
        }

        private void SetColor(int slot, Color c)
        {
            Material m = _clones[slot];
            if (m == null) return;
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, c);
            if (m.HasProperty(ColorId)) m.SetColor(ColorId, c);
        }

        private void OnDestroy()
        {
            for (int i = 0; i < _clones.Length; i++)
            {
                if (_clones[i] != null) Destroy(_clones[i]);
            }
            for (int i = 0; i < _tintClones.Count; i++)
            {
                if (_tintClones[i] != null) Destroy(_tintClones[i]);
            }
        }
    }
}
