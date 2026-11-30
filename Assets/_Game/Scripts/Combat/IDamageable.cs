using UnityEngine;

namespace AirfixDogfighter.Combat
{
    /// <summary>Hasar alabilen her şey (hedefler, ileride düşman uçakları).</summary>
    public interface IDamageable
    {
        bool IsAlive { get; }
        void TakeDamage(float amount, Vector3 point, Vector3 normal);
    }
}
