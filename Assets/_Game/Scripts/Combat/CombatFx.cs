using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using AirfixDogfighter.UI;

namespace AirfixDogfighter.Combat
{
    /// <summary>
    /// Paylaşılan sinematik savaş efektleri (URP Particles/Unlit, kodla kurulur — sahnede ek varlık gerekmez):
    ///  • Büyük patlama (düşman/yer hedefi imhası, roket): 4 katman aynı anda —
    ///    1) HDR ateş topu (sarı → turuncu → kırmızı, hızla büyüyüp söner), 2) yukarı süzülen, büyüyüp şeffaflaşan koyu duman,
    ///    3) yerçekimli Stretched Billboard kıvılcımlar, 4) hızla genişleyip kaybolan ince şok halkası;
    ///    + 0.25 sn'de sönen sıcak turuncu anlık nokta ışığı (havuzlu) + maket parçaları.
    ///  • Mermi isabeti: aynı yüksek çözünürlüklü kıvılcım dokusuyla kısa kıvılcım + küçük parlama.
    /// Dokular açılışta bir kez 256×256 üretilir (Perlin destekli yumuşak radyal ateş/duman, sıcak çekirdekli kıvılcım, ince halka;
    /// mipmap + bilinear → piksel/kare köşe görünmez). Her efekt tek sistemden Emit edilir; Instantiate/Destroy ve sıcak yolda
    /// allocation yoktur. Sahnede bir tane olmalı; yoksa efektler sessizce atlanır. Kamera sarsıntısı ExplosionPlayed olayıyla
    /// ChaseCameraController'da yapılır.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatFx : MonoBehaviour
    {
        private const int TextureSize = 256;
        private const int LightPoolSize = 4;

        [Tooltip("Maket parçaları için (URP Particles/Lit önerilir). Boşsa kodla oluşturulur.")]
        [SerializeField] private Material _debrisMaterial;

        [Header("Ateş topu (HDR)")]
        [SerializeField] private Color _fireHot = new Color(1f, 0.92f, 0.55f);
        [SerializeField] private Color _fireMid = new Color(1f, 0.55f, 0.12f);
        [SerializeField] private Color _fireEnd = new Color(0.75f, 0.16f, 0.04f);
        [Tooltip("Ateş/kıvılcım malzemesinin HDR çarpanı (Bloom ile parlar).")]
        [SerializeField] private float _hdrBoost = 2.6f;

        [Header("Duman")]
        [SerializeField] private Color _smokeColor = new Color(0.16f, 0.14f, 0.13f, 0.85f);

        [Header("Kıvılcım")]
        [SerializeField] private Color _sparkColorA = new Color(1f, 0.92f, 0.6f);
        [SerializeField] private Color _sparkColorB = new Color(1f, 0.55f, 0.12f);

        [Header("Patlama ışığı")]
        [SerializeField] private Color _flashColor = new Color(1f, 0.6f, 0.25f);
        [SerializeField] private float _flashIntensity = 8f;
        [SerializeField] private float _flashDuration = 0.25f;
        [SerializeField] private float _flashRange = 14f;

        public static CombatFx Instance { get; private set; }

        /// <summary>Her patlamada (roket, düşman ölümü) çağrılır: nokta + ölçek. Ses sistemi ve kamera sarsıntısı dinler.</summary>
        public static event System.Action<Vector3, float> ExplosionPlayed;

        private ParticleSystem _fire, _smoke, _sparks, _shock, _hitSparks, _hitFlash, _debris;
        private Transform _fireT, _smokeT, _sparksT, _shockT, _hitSparksT, _hitFlashT, _debrisT;

        private Texture2D _puffTex, _sparkTex, _ringTex;
        private Material _fireMat, _smokeMat, _sparkMat, _ringMat;
        private bool _ownsDebrisMaterial;

        private Light[] _flashLights;
        private float[] _flashTimers;
        private int _nextFlash;
        private bool _anyFlash;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ExplosionPlayed = null;
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            BuildTextures();
            bool soft = SoftParticlesAvailable();
            _fireMat = CreateParticleMaterial("CombatFx_Fire", _puffTex, true, soft, _hdrBoost);
            _smokeMat = CreateParticleMaterial("CombatFx_Smoke", _puffTex, false, soft, 1f);
            _sparkMat = CreateParticleMaterial("CombatFx_Spark", _sparkTex, true, false, _hdrBoost * 1.2f);
            _ringMat = CreateParticleMaterial("CombatFx_Shock", _ringTex, true, false, 1.6f);
            if (_debrisMaterial == null)
            {
                _debrisMaterial = new Material(FindShader("Universal Render Pipeline/Particles/Lit")) { name = "CombatFx_Debris" };
                _ownsDebrisMaterial = true;
            }

            _smoke = BuildSmoke(out _smokeT);          // önce duman: ateşin arkasında kalsın (sıralama)
            _fire = BuildFire(out _fireT);
            _shock = BuildShock(out _shockT);
            _sparks = BuildSparks(out _sparksT);
            _hitSparks = BuildHitSparks(out _hitSparksT);
            _hitFlash = BuildHitFlash(out _hitFlashT);
            _debris = BuildDebris(out _debrisT);
            BuildFlashLights();
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            DestroySafe(_fireMat);
            DestroySafe(_smokeMat);
            DestroySafe(_sparkMat);
            DestroySafe(_ringMat);
            if (_ownsDebrisMaterial) DestroySafe(_debrisMaterial);
            DestroySafe(_puffTex);
            DestroySafe(_sparkTex);
            DestroySafe(_ringTex);
        }

        // Yalnızca patlama ışığı yanarken iş yapar (havuzdaki 4 ışık).
        private void Update()
        {
            if (!_anyFlash) return;
            bool any = false;
            float dt = Time.deltaTime;
            for (int i = 0; i < _flashLights.Length; i++)
            {
                if (_flashTimers[i] <= 0f) continue;
                _flashTimers[i] -= dt;
                Light l = _flashLights[i];
                if (_flashTimers[i] <= 0f)
                {
                    l.enabled = false;
                    continue;
                }
                float k = _flashTimers[i] / _flashDuration;          // 1 → 0
                l.intensity = _flashIntensity * k * k;               // hızlı, yumuşak sönüş
                any = true;
            }
            _anyFlash = any;
        }

        // ---------------------------------------------------------------- API

        public static void PlaySparks(Vector3 point, Vector3 normal, int count)
        {
            CombatFx fx = Instance;
            if (fx == null || count <= 0) return;
            count = Budget(count);

            Quaternion rotation = LookRotationSafe(normal);
            fx._hitSparksT.SetPositionAndRotation(point, rotation);
            fx._hitSparks.Emit(count);
            fx._hitFlashT.position = point + normal * 0.05f;
            fx._hitFlash.Emit(1);
        }

        public static void PlayExplosion(Vector3 point, float scale, Color debrisColor, int debrisCount)
        {
            ExplosionPlayed?.Invoke(point, scale);
            CombatFx fx = Instance;
            if (fx == null) return;

            scale = Mathf.Max(0.1f, scale);

            // Katman 2: duman (ateşin arkasında, daha uzun yaşar)
            fx._smokeT.position = point;
            SetShapeRadius(fx._smoke, 0.5f * scale);
            EmitSized(fx._smoke, Budget(Mathf.RoundToInt(10f * scale)), 1.4f * scale, 2.6f * scale);

            // Katman 1: ateş topu
            fx._fireT.position = point;
            SetShapeRadius(fx._fire, 0.35f * scale);
            EmitSized(fx._fire, Budget(Mathf.RoundToInt(14f * scale)), 1.1f * scale, 2.2f * scale);

            // Katman 4: şok halkası (tek parçacık, hızla genişler)
            fx._shockT.position = point;
            EmitSized(fx._shock, 1, 6.5f * scale, 6.5f * scale);

            // Katman 3: yerçekimli kıvılcımlar (her yöne)
            fx._sparksT.position = point;
            fx._sparks.Emit(Budget(Mathf.RoundToInt(28f * scale)));

            if (debrisCount > 0)
            {
                fx._debrisT.position = point;
                SetShapeRadius(fx._debris, 0.5f * scale);
                var emitParams = new ParticleSystem.EmitParams { startColor = debrisColor };
                fx._debris.Emit(emitParams, Budget(debrisCount));
            }

            if (GraphicsQualityApplier.ExplosionLights) fx.FlashLight(point, scale);   // Düşük: anlık nokta ışığı yok
        }

        // ---------------------------------------------------------------- Yardımcılar (allocation yok)

        /// <summary>Parçacık sayısını grafik kalitesi bütçesiyle ölçekler (en az 1).</summary>
        private static int Budget(int count)
        {
            return count <= 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(count * GraphicsQualityApplier.ParticleBudget));
        }

        private static void SetShapeRadius(ParticleSystem ps, float radius)
        {
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.radius = radius;
        }

        /// <summary>Ölçekli boyutla Emit: her parçacık rastgele boyutla tek tek (EmitParams struct, allocation yok).</summary>
        private static void EmitSized(ParticleSystem ps, int count, float minSize, float maxSize)
        {
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = true };
            for (int i = 0; i < count; i++)
            {
                p.startSize = Random.Range(minSize, maxSize);
                p.rotation = Random.Range(0f, 360f);
                ps.Emit(p, 1);
            }
        }

        private void FlashLight(Vector3 point, float scale)
        {
            if (_flashLights == null) return;
            int i = _nextFlash;
            _nextFlash = (_nextFlash + 1) % _flashLights.Length;
            Light l = _flashLights[i];
            l.transform.position = point;
            l.range = _flashRange * Mathf.Clamp(scale, 0.6f, 2f);
            l.intensity = _flashIntensity;
            l.enabled = true;
            _flashTimers[i] = _flashDuration;
            _anyFlash = true;
        }

        // ---------------------------------------------------------------- Kurulum: katmanlar

        private ParticleSystem BuildFire(out Transform t)
        {
            ParticleSystem ps = CreateSystem("L1_Fireball", _fireMat, 240, out t);
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 5f);
            main.startColor = Color.white;
            main.gravityModifier = -0.15f;

            SetShape(ps, ParticleSystemShapeType.Sphere, 0.35f);

            // Hızla büyüyüp söner: 0.45 → 1.25 → 0.9
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.45f, 0f, 6f), new Keyframe(0.35f, 1.15f), new Keyframe(1f, 1.25f)));

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = MakeGradient(
                new[] { new GradientColorKey(_fireHot, 0f), new GradientColorKey(_fireMid, 0.3f), new GradientColorKey(_fireEnd, 0.7f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.45f), new GradientAlphaKey(0f, 1f) });

            SpinOverLifetime(ps, 60f);
            return ps;
        }

        private ParticleSystem BuildSmoke(out Transform t)
        {
            ParticleSystem ps = CreateSystem("L2_Smoke", _smokeMat, 200, out t);
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.2f);
            main.startColor = _smokeColor;
            main.gravityModifier = -0.12f;                       // yukarı süzülür

            SetShape(ps, ParticleSystemShapeType.Sphere, 0.5f);

            ParticleSystem.VelocityOverLifetimeModule vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            ParticleSystem.LimitVelocityOverLifetimeModule drag = ps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 1.5f;
            drag.limit = 100f;

            // Zamanla büyür
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f), new Keyframe(0.4f, 1.3f), new Keyframe(1f, 2.1f)));

            // Ateşten sonra koyulaşır, yumuşakça şeffaflaşır
            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = MakeGradient(
                new[] { new GradientColorKey(new Color(0.55f, 0.32f, 0.18f), 0f), new GradientColorKey(Color.white, 0.25f), new GradientColorKey(new Color(0.8f, 0.8f, 0.8f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.12f), new GradientAlphaKey(0.5f, 0.55f), new GradientAlphaKey(0f, 1f) });

            SpinOverLifetime(ps, 25f);
            return ps;
        }

        private ParticleSystem BuildSparks(out Transform t)
        {
            ParticleSystem ps = CreateSystem("L3_Sparks", _sparkMat, 500, out t);
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7f, 18f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.07f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(_sparkColorA, _sparkColorB);
            main.gravityModifier = 1.4f;

            SetShape(ps, ParticleSystemShapeType.Sphere, 0.25f);
            SparkFade(ps);
            Stretch(ps, 0.05f, 2f);
            return ps;
        }

        private ParticleSystem BuildShock(out Transform t)
        {
            ParticleSystem ps = CreateSystem("L4_Shockwave", _ringMat, 16, out t);
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = 0.4f;
            main.startSpeed = 0f;
            main.startColor = new Color(1f, 0.82f, 0.55f, 0.9f);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = false;

            // Hızla genişler (ease-out), incelir ve kaybolur
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.08f, 0f, 5f), new Keyframe(0.5f, 0.85f), new Keyframe(1f, 1f)));

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = MakeGradient(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.6f, 0.3f), 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.5f, 0.4f), new GradientAlphaKey(0f, 1f) });

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;   // kameraya dönük: her açıdan halka olarak okunur
            return ps;
        }

        private ParticleSystem BuildHitSparks(out Transform t)
        {
            ParticleSystem ps = CreateSystem("Hit_Sparks", _sparkMat, 400, out t);
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 16f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.11f);
            main.startColor = new ParticleSystem.MinMaxGradient(_sparkColorA, _sparkColorB);
            main.gravityModifier = 1.5f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 40f;
            shape.radius = 0.04f;

            SparkFade(ps);
            Stretch(ps, 0.045f, 1.6f);
            return ps;
        }

        private ParticleSystem BuildHitFlash(out Transform t)
        {
            ParticleSystem ps = CreateSystem("Hit_Flash", _fireMat, 64, out t);
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = 0.09f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.55f);
            main.startColor = _fireHot;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = false;

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = MakeGradient(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(_fireMid, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            return ps;
        }

        private ParticleSystem BuildDebris(out Transform t)
        {
            ParticleSystem ps = CreateSystem("Debris", _debrisMaterial, 300, out t);
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 14f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.8f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 2.5f;

            SetShape(ps, ParticleSystemShapeType.Sphere, 0.5f);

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
            return ps;
        }

        private void BuildFlashLights()
        {
            _flashLights = new Light[LightPoolSize];
            _flashTimers = new float[LightPoolSize];
            for (int i = 0; i < LightPoolSize; i++)
            {
                var go = new GameObject("ExplosionLight_" + i);
                go.transform.SetParent(transform, false);
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = _flashColor;
                l.intensity = 0f;
                l.range = _flashRange;
                l.shadows = LightShadows.None;           // mobil: anlık ışık gölge hesaplamaz
                l.renderMode = LightRenderMode.ForcePixel;
                l.enabled = false;
                _flashLights[i] = l;
            }
        }

        private ParticleSystem CreateSystem(string name, Material material, int maxParticles, out Transform t)
        {
            var go = new GameObject(name);
            t = go.transform;
            t.SetParent(transform, false);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Budget(maxParticles);   // mobil bütçe (Düşük %40, Orta %65)
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.maxParticleSize = 1f;                // yakın çekimde ekranı kaplamasın (mobil fill-rate)
            return ps;
        }

        private static void SetShape(ParticleSystem ps, ParticleSystemShapeType type, float radius)
        {
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = type;
            shape.radius = radius;
        }

        private static void SpinOverLifetime(ParticleSystem ps, float degreesPerSecond)
        {
            ParticleSystem.RotationOverLifetimeModule rot = ps.rotationOverLifetime;
            rot.enabled = true;
            float r = degreesPerSecond * Mathf.Deg2Rad;
            rot.z = new ParticleSystem.MinMaxCurve(-r, r);
        }

        private static void SparkFade(ParticleSystem ps)
        {
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = MakeGradient(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.5f, 0.15f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
        }

        private static void Stretch(ParticleSystem ps, float velocityScale, float lengthScale)
        {
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = velocityScale;
            r.lengthScale = lengthScale;
        }

        private static ParticleSystem.MinMaxGradient MakeGradient(GradientColorKey[] colors, GradientAlphaKey[] alphas)
        {
            var g = new Gradient();
            g.SetKeys(colors, alphas);
            return new ParticleSystem.MinMaxGradient(g);
        }

        // ---------------------------------------------------------------- Kurulum: 256² prosedürel dokular

        private void BuildTextures()
        {
            var px = new Color32[TextureSize * TextureSize];
            float inv = 1f / (TextureSize - 1);
            const float seedX = 17.3f, seedY = 41.7f;

            // Ateş/duman: yumuşak radyal düşüş × Perlin fBm (bulutsu, kenarı tamamen saydam — kare köşe yok)
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    float u = x * inv * 2f - 1f, v = y * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float fall = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 1f, r));   // GLSL smoothstep(0.25, 1, r)
                    float n = Fbm(x * inv * 4f + seedX, y * inv * 4f + seedY);
                    float a = Mathf.Clamp01(fall * (0.55f + 0.75f * n) * 1.15f);
                    a *= Mathf.Clamp01((1f - r) * 6f);   // en dış halka kesin 0
                    byte g = (byte)(205 + 50 * n);
                    px[y * TextureSize + x] = new Color32(255, g, g, (byte)(a * 255f));
                }
            }
            _puffTex = MakeTexture("CombatFx_Puff", px);

            // Kıvılcım: çok parlak dar çekirdek + yumuşak hale (Stretched Billboard bunu ince uzun ize çeker)
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    float u = x * inv * 2f - 1f, v = y * inv * 2f - 1f;
                    float r2 = u * u + v * v;
                    float core = Mathf.Exp(-r2 * 28f);
                    float halo = Mathf.Exp(-r2 * 5f) * 0.45f;
                    float a = Mathf.Clamp01(core + halo) * Mathf.Clamp01((1f - Mathf.Sqrt(r2)) * 5f);
                    px[y * TextureSize + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            _sparkTex = MakeTexture("CombatFx_Spark", px);

            // Şok halkası: r ≈ 0.82'de ince Gauss halka, içi/dışı saydam
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    float u = x * inv * 2f - 1f, v = y * inv * 2f - 1f;
                    float d = Mathf.Sqrt(u * u + v * v) - 0.82f;
                    float a = Mathf.Exp(-d * d * 900f) + Mathf.Exp(-d * d * 120f) * 0.25f;
                    a = Mathf.Clamp01(a) * Mathf.Clamp01((1f - Mathf.Sqrt(u * u + v * v)) * 20f);
                    px[y * TextureSize + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            _ringTex = MakeTexture("CombatFx_Ring", px);
        }

        private static float Fbm(float x, float y)
        {
            float sum = 0f, amp = 0.5f, freq = 1f;
            for (int o = 0; o < 4; o++)
            {
                sum += Mathf.PerlinNoise(x * freq, y * freq) * amp;
                freq *= 2.03f;
                amp *= 0.5f;
            }
            return Mathf.Clamp01(sum / 0.9375f);
        }

        private static Texture2D MakeTexture(string name, Color32[] pixels)
        {
            var tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 1
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);   // mipmap üret, CPU kopyasını bırak (bellek)
            return tex;
        }

        // ---------------------------------------------------------------- Kurulum: URP Particles/Unlit malzemeleri

        /// <summary>
        /// URP Particles/Unlit, Transparent. additive = true → Additive (ateş, kıvılcım, halka), false → Alpha Blend (duman).
        /// Soft Particles yalnızca URP Depth Texture açıksa (yoksa parçacıklar görünmez olurdu). HDR çarpanı _BaseColor'da.
        /// </summary>
        private static Material CreateParticleMaterial(string name, Texture2D tex, bool additive, bool soft, float hdr)
        {
            var m = new Material(FindShader("Universal Render Pipeline/Particles/Unlit")) { name = name };
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", new Color(hdr, hdr, hdr, 1f));
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", additive ? 2f : 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.DisableKeyword("_ALPHAMODULATE_ON");
            m.renderQueue = (int)RenderQueue.Transparent;
            if (soft)
            {
                m.SetFloat("_SoftParticlesEnabled", 1f);
                m.SetFloat("_SoftParticlesNearFadeDistance", 0f);
                m.SetFloat("_SoftParticlesFarFadeDistance", 0.6f);
                m.SetVector("_SoftParticleFadeParams", new Vector4(0f, 1f / 0.6f, 0f, 0f));
                m.EnableKeyword("_SOFTPARTICLES_ON");
            }
            return m;
        }

        private static bool SoftParticlesAvailable()
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            return urp != null && urp.supportsCameraDepthTexture;
        }

        private static Shader FindShader(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            return shader != null ? shader : Shader.Find("Sprites/Default");
        }

        private static void DestroySafe(Object o)
        {
            if (o != null) Destroy(o);
        }

        private static Quaternion LookRotationSafe(Vector3 direction)
        {
            return direction.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(direction) : Quaternion.identity;
        }
    }
}
