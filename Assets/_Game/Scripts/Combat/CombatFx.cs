using UnityEngine;
using UnityEngine.Rendering;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Paylaşılan savaş efektleri: kıvılcım, patlama ateşi ve maket parçaları (debris).
    /// Particle System'leri çalışma anında kodla kurar; her efekt tek bir sistemden Emit edilir (instantiate yok).
    /// Sahnede bir tane olmalı; yoksa efektler sessizce atlanır.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatFx : MonoBehaviour
    {
        [Tooltip("Kıvılcım ve patlama için (URP Particles/Unlit önerilir).")]
        [SerializeField] private Material _particleMaterial;
        [Tooltip("Maket parçaları için (URP Particles/Lit önerilir).")]
        [SerializeField] private Material _debrisMaterial;

        [SerializeField] private Color _sparkColorA = new Color(1f, 0.95f, 0.5f);
        [SerializeField] private Color _sparkColorB = new Color(1f, 0.55f, 0.1f);
        [SerializeField] private Color _fireColorA = new Color(1f, 0.85f, 0.3f);
        [SerializeField] private Color _fireColorB = new Color(0.95f, 0.3f, 0.08f);

        public static CombatFx Instance { get; private set; }

        private ParticleSystem _sparks;
        private ParticleSystem _fire;
        private ParticleSystem _debris;
        private Transform _sparksTransform;
        private Transform _fireTransform;
        private Transform _debrisTransform;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (_particleMaterial == null) _particleMaterial = CreateFallbackMaterial("Universal Render Pipeline/Particles/Unlit");
            if (_debrisMaterial == null) _debrisMaterial = CreateFallbackMaterial("Universal Render Pipeline/Particles/Lit");

            _sparks = BuildSparks();
            _fire = BuildFire();
            _debris = BuildDebris();
            _sparksTransform = _sparks.transform;
            _fireTransform = _fire.transform;
            _debrisTransform = _debris.transform;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- API

        public static void PlaySparks(Vector3 point, Vector3 normal, int count)
        {
            CombatFx fx = Instance;
            if (fx == null || count <= 0) return;

            fx._sparksTransform.SetPositionAndRotation(point, LookRotationSafe(normal));
            fx._sparks.Emit(count);
        }

        /// <summary>Her patlamada (roket, düşman ölümü) çağrılır: nokta + ölçek. Ses sistemi dinler.</summary>
        public static event System.Action<Vector3, float> ExplosionPlayed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ExplosionPlayed = null;
        }

        public static void PlayExplosion(Vector3 point, float scale, Color debrisColor, int debrisCount)
        {
            ExplosionPlayed?.Invoke(point, scale);
            CombatFx fx = Instance;
            if (fx == null) return;

            scale = Mathf.Max(0.1f, scale);

            fx._fireTransform.position = point;
            ParticleSystem.ShapeModule fireShape = fx._fire.shape;
            fireShape.radius = 0.6f * scale;
            fx._fire.Emit(Mathf.RoundToInt(22f * scale));

            fx._sparksTransform.SetPositionAndRotation(point, Quaternion.LookRotation(Vector3.up));
            fx._sparks.Emit(Mathf.RoundToInt(20f * scale));

            if (debrisCount > 0)
            {
                fx._debrisTransform.position = point;
                ParticleSystem.ShapeModule debrisShape = fx._debris.shape;
                debrisShape.radius = 0.5f * scale;

                var emitParams = new ParticleSystem.EmitParams { startColor = debrisColor };
                fx._debris.Emit(emitParams, debrisCount);
            }
        }

        // ---------------------------------------------------------------- Kurulum

        private ParticleSystem BuildSparks()
        {
            ParticleSystem ps = CreateSystem("Sparks", _particleMaterial, 400);

            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(8f, 20f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(_sparkColorA, _sparkColorB);
            main.gravityModifier = 1.5f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 40f;
            shape.radius = 0.05f;

            SetShrinkOverLifetime(ps);

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.04f;
            renderer.lengthScale = 1.5f;
            return ps;
        }

        private ParticleSystem BuildFire()
        {
            ParticleSystem ps = CreateSystem("ExplosionFire", _particleMaterial, 300);

            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
            main.startColor = new ParticleSystem.MinMaxGradient(_fireColorA, _fireColorB);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = -0.2f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.6f;

            SetShrinkOverLifetime(ps);
            return ps;
        }

        private ParticleSystem BuildDebris()
        {
            ParticleSystem ps = CreateSystem("Debris", _debrisMaterial, 300);

            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 14f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.8f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 2.5f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.5f;

            ParticleSystem.RotationOverLifetimeModule rotation = ps.rotationOverLifetime;
            rotation.enabled = true;
            rotation.separateAxes = true;
            rotation.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rotation.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rotation.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

            // Parçalar zemine/mobilyaya çarpıp seksin.
            ParticleSystem.CollisionModule collision = ps.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.mode = ParticleSystemCollisionMode.Collision3D;
            collision.quality = ParticleSystemCollisionQuality.Medium;
            collision.bounce = 0.35f;
            collision.dampen = 0.25f;
            collision.lifetimeLoss = 0f;

            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0f)));

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        private ParticleSystem CreateSystem(string name, Material material, int maxParticles)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        private static void SetShrinkOverLifetime(ParticleSystem ps)
        {
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
        }

        private static Material CreateFallbackMaterial(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            return new Material(shader) { name = "CombatFx_Fallback" };
        }

        private static Quaternion LookRotationSafe(Vector3 direction)
        {
            return direction.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(direction) : Quaternion.identity;
        }
    }
}
