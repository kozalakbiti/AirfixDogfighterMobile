using AirfixDogfighter.Combat;
using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.Rendering;

namespace AirfixDogfighter.AI
{
    /// <summary>
    /// Düşman birlikleri için havuzlanmış, raycast tabanlı izli mermi silahı (MonoBehaviour değil; sahibi Tick eder).
    /// Yalnızca oyuncu uçağına hasar verir; diğer yüzeylerde kıvılcım çıkarır. Çalışma anında allocation yapmaz.
    /// </summary>
    public sealed class EnemyGun
    {
        private struct Bullet
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Life;
            public Transform Visual;
        }

        private static readonly RaycastHit[] Hits = new RaycastHit[8];

        private readonly Bullet[] _bullets;
        private readonly Transform _root;
        private readonly Collider[] _ignore;
        private readonly float _tracerLength;
        private int _active;

        public EnemyGun(string ownerName, int poolSize, Material tracerMaterial, float tracerLength, float tracerWidth, Collider[] ignoreColliders)
        {
            _tracerLength = tracerLength;
            _ignore = ignoreColliders ?? new Collider[0];
            _root = new GameObject(ownerName + "_GunPool").transform;

            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            _bullets = new Bullet[Mathf.Max(1, poolSize)];

            for (int i = 0; i < _bullets.Length; i++)
            {
                var go = new GameObject("Tracer");
                go.transform.SetParent(_root, false);
                go.transform.localScale = new Vector3(tracerWidth, tracerWidth, tracerLength);
                go.AddComponent<MeshFilter>().sharedMesh = cube;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = tracerMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                go.SetActive(false);
                _bullets[i].Visual = go.transform;
            }
        }

        public void Fire(Vector3 origin, Vector3 direction, float speed, float lifetime)
        {
            if (_active >= _bullets.Length) return;

            ref Bullet bullet = ref _bullets[_active];
            bullet.Position = origin;
            bullet.Velocity = direction * speed;
            bullet.Life = lifetime;
            Place(bullet.Visual, origin, direction);
            bullet.Visual.gameObject.SetActive(true);
            _active++;
        }

        public void Tick(float dt, LayerMask mask, AircraftController player, Rigidbody playerBody, float damage)
        {
            for (int i = _active - 1; i >= 0; i--)
            {
                ref Bullet bullet = ref _bullets[i];
                bullet.Life -= dt;

                Vector3 step = bullet.Velocity * dt;
                float distance = step.magnitude;
                if (distance <= 0f) continue;
                Vector3 direction = step / distance;

                if (TryRaycast(bullet.Position, direction, distance, mask, out RaycastHit hit))
                {
                    if (player != null && playerBody != null && hit.collider.attachedRigidbody == playerBody)
                    {
                        if (!EnemyRules.Peaceful) player.ApplyDamage(damage);   // Serbest Uçuş: düşman hasar vermez
                        CombatFx.PlaySparks(hit.point, hit.normal, 8);
                    }
                    else
                    {
                        CombatFx.PlaySparks(hit.point, hit.normal, 3);
                    }

                    Deactivate(i);
                    continue;
                }

                bullet.Position += step;
                if (bullet.Life <= 0f)
                {
                    Deactivate(i);
                    continue;
                }

                Place(bullet.Visual, bullet.Position, direction);
            }
        }

        public void Dispose()
        {
            if (_root != null) Object.Destroy(_root.gameObject);
        }

        private void Deactivate(int index)
        {
            int last = _active - 1;
            _bullets[index].Visual.gameObject.SetActive(false);
            if (index != last)
            {
                Bullet temp = _bullets[index];
                _bullets[index] = _bullets[last];
                _bullets[last] = temp;
            }
            _active--;
        }

        private void Place(Transform visual, Vector3 head, Vector3 direction)
        {
            visual.SetPositionAndRotation(head - direction * (_tracerLength * 0.5f), Quaternion.LookRotation(direction));
        }

        private bool TryRaycast(Vector3 origin, Vector3 direction, float distance, LayerMask mask, out RaycastHit closestHit)
        {
            int count = Physics.RaycastNonAlloc(origin, direction, Hits, distance, mask, QueryTriggerInteraction.Ignore);
            closestHit = default;
            float closest = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = Hits[i];
                if (IsIgnored(hit.collider)) continue;
                if (hit.distance < closest)
                {
                    closest = hit.distance;
                    closestHit = hit;
                    found = true;
                }
            }
            return found;
        }

        private bool IsIgnored(Collider collider)
        {
            for (int i = 0; i < _ignore.Length; i++)
            {
                if (_ignore[i] == collider) return true;
            }
            return false;
        }
    }
}
