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

        private readonly Material[] _clones = new Material[4];
        private bool _prepared;

        private void Start()
        {
            if (_applySavedOnStart) Apply(GameSettings.PlanePaint);
        }

        public void Apply(int schemeIndex)
        {
            Prepare();
            PlanePaintScheme s = GameSettings.PaintSchemes[Mathf.Clamp(schemeIndex, 0, GameSettings.PaintSchemes.Length - 1)];
            SetColor(0, s.Body);
            SetColor(1, s.Wing);
            SetColor(2, s.Control);
            SetColor(3, s.Accent);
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
        }
    }
}
