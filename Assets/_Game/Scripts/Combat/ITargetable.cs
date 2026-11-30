using System.Collections.Generic;
using UnityEngine;

namespace AirfixDogfighter.Combat
{
    /// <summary>Oyuncu auto-aim ve roket kilidinin hedefleyebildiği her şey (balon, kule, uçak, tank, asker).</summary>
    public interface ITargetable : IDamageable
    {
        /// <summary>Nişan alınacak dünya noktası (genelde gövde merkezi).</summary>
        Vector3 AimPoint { get; }

        /// <summary>Öngörülü nişan (lead) için dünya hızı.</summary>
        Vector3 Velocity { get; }
    }

    /// <summary>Hayatta olan tüm hedeflerin listesi. foreach yerine indeksle gezin (GC yok).</summary>
    public static class TargetRegistry
    {
        private static readonly List<ITargetable> List = new List<ITargetable>(64);

        public static IReadOnlyList<ITargetable> Targets => List;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            List.Clear();
        }

        public static void Register(ITargetable target)
        {
            if (target != null && !List.Contains(target)) List.Add(target);
        }

        public static void Unregister(ITargetable target)
        {
            if (target != null) List.Remove(target);
        }

        /// <summary>Referans geçerli (yok edilmemiş Unity nesnesi) ve hedef hayatta mı?</summary>
        public static bool IsValid(ITargetable target)
        {
            if (target == null) return false;
            if (target is Object unityObject && unityObject == null) return false;
            return target.IsAlive;
        }
    }
}
