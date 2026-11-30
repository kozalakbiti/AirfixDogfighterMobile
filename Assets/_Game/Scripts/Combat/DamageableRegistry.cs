using System.Collections.Generic;
using UnityEngine;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Collider -> IDamageable eşlemesi. Mermi/roket isabetinde GetComponent çağırmadan,
    /// allocation yapmadan hasar alıcıyı bulmak için kullanılır.
    /// </summary>
    public static class DamageableRegistry
    {
        private static readonly Dictionary<Collider, IDamageable> Map = new Dictionary<Collider, IDamageable>(64);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Map.Clear();
        }

        public static void Register(Collider collider, IDamageable damageable)
        {
            if (collider != null) Map[collider] = damageable;
        }

        public static void Unregister(Collider collider)
        {
            if (collider != null) Map.Remove(collider);
        }

        public static bool TryGet(Collider collider, out IDamageable damageable)
        {
            if (collider != null && Map.TryGetValue(collider, out damageable)) return true;
            damageable = null;
            return false;
        }
    }
}
