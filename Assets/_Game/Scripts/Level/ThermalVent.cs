using AirfixDogfighter.Flight;
using UnityEngine;
using UnityEngine.Rendering;

namespace AirfixDogfighter.Level
{
    /// <summary>
    /// Yer ızgarasından yükselen sıcak hava akımı (updraft). Trigger hacmine giren oyuncu uçağını yukarı iter.
    /// Görsel olarak yukarı akan hava çizgileri (particle) üretir.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    [DisallowMultipleComponent]
    public sealed class ThermalVent : MonoBehaviour
    {
        [SerializeField] private float _liftAcceleration = 45f;
        [SerializeField] private float _maxUpwardSpeed = 14f;

        [Header("Görsel")]
        [Tooltip("Saydam parçacık materyali (URP Particles/Unlit, Transparent).")]
        [SerializeField] private Material _streakMaterial;
        [SerializeField] private Color _streakColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] private float _streakRate = 30f;

        private Rigidbody _cachedBody;
        private AircraftController _cachedAircraft;

        private void Awake()
        {
            var box = GetComponent<BoxCollider>();
            box.isTrigger = true;

            if (_streakMaterial != null) BuildStreaks(box);
        }

        private void OnTriggerStay(Collider other)
        {
            Rigidbody body = other.attachedRigidbody;
            if (body == null) return;

            // GetComponent yalnızca farklı bir gövde girdiğinde çağrılır.
            if (body != _cachedBody)
            {
                _cachedBody = body;
                _cachedAircraft = body.GetComponent<AircraftController>();
            }

            if (_cachedAircraft != null)
            {
                _cachedAircraft.AddLift(_liftAcceleration * Time.fixedDeltaTime, _maxUpwardSpeed);
            }
        }

        private void BuildStreaks(BoxCollider box)
        {
            var go = new GameObject("UpdraftStreaks");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = box.center - new Vector3(0f, box.size.y * 0.5f, 0f);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // emisyon yukarı

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            float height = box.size.y * transform.lossyScale.y;
            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(20, Mathf.RoundToInt(150 * AirfixDogfighter.UI.GraphicsQualityApplier.ParticleBudget));   // mobil bütçe
            main.startSpeed = new ParticleSystem.MinMaxCurve(10f, 16f);
            main.startLifetime = height / 13f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
            main.startColor = _streakColor;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = _streakRate;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Rectangle;
            shape.scale = new Vector3(box.size.x * 0.9f, box.size.z * 0.9f, 1f);

            ParticleSystem.ColorOverLifetimeModule color = ps.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
            color.color = new ParticleSystem.MinMaxGradient(gradient);

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = _streakMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.15f;
            renderer.lengthScale = 2f;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            ps.Play();
        }
    }
}
