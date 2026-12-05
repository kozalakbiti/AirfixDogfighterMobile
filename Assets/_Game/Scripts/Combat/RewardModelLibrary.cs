using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Kırılan eşyalardan fırlayan ödüllerin 3D modelleri (Blender: Assets/_Game/Models/Pickup_*.fbx, URP Lit materyaller).
    /// Editör menüsü "Airfix/5. Maket Hava Üssü ve 3D Ödülleri Kur" Resources/AirfixRewardModels.asset olarak doldurur.
    /// Ödül sistemi havuz kurulumunda (oyun başında bir kez) Load + Spawn eder; asset yoksa eski kutu/yıldız görselleri kullanılır.
    /// </summary>
    public sealed class RewardModelLibrary : ScriptableObject
    {
        public const string ResourceName = "AirfixRewardModels";

        /// <summary>Tek mesh'li (çok materyalli) model; Rotation/Center/Size FBX kök dönüşünden (Blender Z-yukarı → Unity Y-yukarı).</summary>
        [Serializable]
        public struct Entry
        {
            public Mesh Mesh;
            public Material[] Materials;
            public Quaternion Rotation;   // mesh → görsel ekseni
            public Vector3 Center;        // mesh yerel sınır merkezi
            public Vector3 Size;          // döndürülmüş sınır boyutu (görsel ekseninde)

            public bool IsValid => Mesh != null && Materials != null && Materials.Length > 0 && Size.sqrMagnitude > 0f;
        }

        [SerializeField] private Entry _star;
        [SerializeField] private Entry _axisCross;
        [SerializeField] private Entry _fuel;
        [SerializeField] private Entry _repair;
        [SerializeField] private Entry _ammo;

        public Entry Star => _star;
        public Entry AxisCross => _axisCross;

        private static RewardModelLibrary s_cached;
        private static bool s_loaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_cached = null;
            s_loaded = false;
        }

        /// <summary>Kurulumda bir kez yüklenir (sıcak yolda çağrılmaz).</summary>
        public static RewardModelLibrary Load()
        {
            if (!s_loaded)
            {
                s_cached = Resources.Load<RewardModelLibrary>(ResourceName);
                s_loaded = true;
            }
            return s_cached;
        }

        /// <summary>
        /// Kutu türünün modeli (Tamir → tamir çantası, Yakıt → bidon, Cephane → yeşil askeri cephane sandığı).
        /// Süper silah modeli yok → false (eski Airfix kutusu).
        /// </summary>
        public bool TryGet(AirfixPickupKind kind, out Entry entry)
        {
            switch (kind)
            {
                case AirfixPickupKind.Repair: entry = _repair; break;
                case AirfixPickupKind.Fuel: entry = _fuel; break;
                case AirfixPickupKind.Rockets: entry = _ammo; break;
                default: entry = default; break;
            }
            return entry.IsValid;
        }

        /// <summary>
        /// Modeli parent altına, en uzun kenarı 'longest' olacak, sınır merkezi parent pivotunda kalacak şekilde kurar.
        /// Kurulan Transform döner; scaledSize = görsel eksenindeki ölçekli boyut (collider için).
        /// </summary>
        public static Transform Spawn(Entry entry, Transform parent, float longest, int layer, out Vector3 scaledSize)
        {
            float max = Mathf.Max(entry.Size.x, Mathf.Max(entry.Size.y, entry.Size.z));
            float scale = max > 0f ? longest / max : 1f;
            scaledSize = entry.Size * scale;

            var go = new GameObject("Model") { layer = layer };
            Transform t = go.transform;
            t.SetParent(parent, false);
            t.localRotation = entry.Rotation;
            t.localScale = Vector3.one * scale;
            t.localPosition = -(entry.Rotation * entry.Center) * scale;

            go.AddComponent<MeshFilter>().sharedMesh = entry.Mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = entry.Materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return t;
        }
    }
}
