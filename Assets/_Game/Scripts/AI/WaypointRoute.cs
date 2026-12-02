using UnityEngine;

namespace AirfixDogfighter.AI
{
    /// <summary>
    /// Sabit devriye rotası: çocuk transform'ların sırası rota noktalarıdır (editör kurucusu "WP_0", "WP_1" … diye oluşturur).
    /// Noktalar Awake'te bir kez diziye alınır; tanklar ve düşman uçakları index ile okur (allocation yok).
    /// PingPong: uçtan uca gidip geri döner (ileri-geri devriye); kapalıysa döngü (son noktadan ilkine).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WaypointRoute : MonoBehaviour
    {
        [SerializeField] private bool _pingPong = true;

        private Vector3[] _points;

        public bool PingPong => _pingPong;
        public int Count => Points.Length;

        private Vector3[] Points
        {
            get
            {
                if (_points == null) Cache();
                return _points;
            }
        }

        private void Awake()
        {
            Cache();
        }

        private void Cache()
        {
            Transform t = transform;
            _points = new Vector3[t.childCount];
            for (int i = 0; i < _points.Length; i++) _points[i] = t.GetChild(i).position;
        }

        public Vector3 GetPoint(int index)
        {
            Vector3[] p = Points;
            return p.Length == 0 ? transform.position : p[Mathf.Clamp(index, 0, p.Length - 1)];
        }

        /// <summary>Sıradaki nokta: PingPong'da uçlarda yön (direction = ±1) tersine döner; döngüde başa sarar.</summary>
        public int Next(int index, ref int direction)
        {
            int count = Points.Length;
            if (count <= 1) return 0;
            if (direction == 0) direction = 1;

            if (!_pingPong) return (index + direction + count) % count;

            int next = index + direction;
            if (next >= count || next < 0)
            {
                direction = -direction;
                next = index + direction;
            }
            return next;
        }

        /// <summary>Yatay düzlemde en yakın nokta (yeniden doğuşta rotaya katılım).</summary>
        public int Nearest(Vector3 position)
        {
            Vector3[] p = Points;
            int best = 0;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < p.Length; i++)
            {
                float dx = p[i].x - position.x, dz = p[i].z - position.z;
                float sqr = dx * dx + dz * dz;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = i;
                }
            }
            return best;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Transform t = transform;
            Gizmos.color = new Color(1f, 0.6f, 0.1f);
            for (int i = 0; i < t.childCount; i++)
            {
                Vector3 a = t.GetChild(i).position;
                Gizmos.DrawWireSphere(a, 0.6f);
                if (i + 1 < t.childCount) Gizmos.DrawLine(a, t.GetChild(i + 1).position);
                else if (!_pingPong && t.childCount > 2) Gizmos.DrawLine(a, t.GetChild(0).position);
            }
        }
#endif
    }
}
