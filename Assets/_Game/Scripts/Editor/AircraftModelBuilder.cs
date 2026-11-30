using UnityEngine;
using static AirfixDogfighter.EditorTools.SceneBuildUtility;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>Maket uçak renk/işaret paleti.</summary>
    public struct AircraftPalette
    {
        public Material Body;
        public Material Wing;
        public Material ControlSurface;
        public Material Accent;
        public Material Glass;
        public Material Dark;
        public Material Propeller;

        /// <summary>true: siyah haç (düşman); false: halka rondel (oyuncu).</summary>
        public bool CrossInsignia;
        public Material InsigniaOuter;
        public Material InsigniaMid;
        public Material InsigniaInner;
    }

    public struct AircraftModelParts
    {
        public Transform Propeller;
        public Transform MuzzleLeft;
        public Transform MuzzleRight;
        public Transform RocketLauncher;
    }

    /// <summary>
    /// Çok parçalı maket uçak modeli (primitive'lerden): gövde + kuyruk konisi, motor kaputu, egzozlar,
    /// kokpit camı ve çerçevesi, dihedral açılı kanatlar, kanatçık/flap, yatay & dikey stabilize + dümenler,
    /// iniş takımı, 3 kanatlı pervane ve kanat/gövde işaretleri. Tüm parçalar collider'sızdır.
    /// Uçak +Z yönüne bakar; kanat açıklığı ≈ 3.4 m, boy ≈ 3 m.
    /// </summary>
    public static class AircraftModelBuilder
    {
        private const float Dihedral = 4f;

        public static AircraftModelParts Build(Transform root, AircraftPalette p)
        {
            Transform visual = Empty(root, "Visual", Vector3.zero);

            // --- Gövde
            Part(visual, PrimitiveType.Cylinder, "Fuselage", new Vector3(0f, 0f, 0.1f), new Vector3(90f, 0f, 0f), new Vector3(0.42f, 0.9f, 0.46f), p.Body);
            Part(visual, PrimitiveType.Cylinder, "TailCone", new Vector3(0f, 0.03f, -1.15f), new Vector3(90f, 0f, 0f), new Vector3(0.28f, 0.45f, 0.32f), p.Body);
            Part(visual, PrimitiveType.Cube, "Spine", new Vector3(0f, 0.2f, -0.45f), Vector3.zero, new Vector3(0.14f, 0.12f, 0.8f), p.Body);
            Part(visual, PrimitiveType.Cylinder, "Cowling", new Vector3(0f, 0f, 1.05f), new Vector3(90f, 0f, 0f), new Vector3(0.47f, 0.13f, 0.49f), p.Accent);
            Part(visual, PrimitiveType.Cube, "Exhaust_L", new Vector3(-0.23f, 0.05f, 0.78f), Vector3.zero, new Vector3(0.06f, 0.06f, 0.3f), p.Dark);
            Part(visual, PrimitiveType.Cube, "Exhaust_R", new Vector3(0.23f, 0.05f, 0.78f), Vector3.zero, new Vector3(0.06f, 0.06f, 0.3f), p.Dark);
            Part(visual, PrimitiveType.Cube, "Radiator", new Vector3(0f, -0.25f, 0.1f), Vector3.zero, new Vector3(0.22f, 0.1f, 0.4f), p.Dark);

            // --- Kokpit
            Part(visual, PrimitiveType.Sphere, "Canopy", new Vector3(0f, 0.22f, 0.22f), Vector3.zero, new Vector3(0.26f, 0.24f, 0.62f), p.Glass);
            Part(visual, PrimitiveType.Cube, "CanopyFrame", new Vector3(0f, 0.335f, 0.22f), Vector3.zero, new Vector3(0.03f, 0.02f, 0.5f), p.Dark);
            Part(visual, PrimitiveType.Cube, "CanopyBow", new Vector3(0f, 0.28f, 0.42f), new Vector3(-35f, 0f, 0f), new Vector3(0.24f, 0.02f, 0.03f), p.Dark);

            // --- Kanatlar (dihedral)
            Part(visual, PrimitiveType.Cube, "WingRoot", new Vector3(0f, -0.14f, 0.25f), Vector3.zero, new Vector3(0.5f, 0.08f, 0.72f), p.Wing);
            BuildWing(visual, p, -1f);
            BuildWing(visual, p, 1f);

            // --- Kuyruk
            for (int side = -1; side <= 1; side += 2)
            {
                string s = side < 0 ? "_L" : "_R";
                Part(visual, PrimitiveType.Cube, "Tailplane" + s, new Vector3(0.36f * side, 0.06f, -1.4f), Vector3.zero, new Vector3(0.6f, 0.04f, 0.3f), p.Wing);
                Part(visual, PrimitiveType.Cube, "Elevator" + s, new Vector3(0.36f * side, 0.06f, -1.6f), Vector3.zero, new Vector3(0.58f, 0.035f, 0.12f), p.ControlSurface);
            }
            Part(visual, PrimitiveType.Cube, "Fin", new Vector3(0f, 0.32f, -1.4f), Vector3.zero, new Vector3(0.05f, 0.48f, 0.34f), p.Wing);
            Part(visual, PrimitiveType.Cube, "Rudder", new Vector3(0f, 0.32f, -1.62f), Vector3.zero, new Vector3(0.045f, 0.46f, 0.12f), p.Accent);

            // --- İniş takımı
            for (int side = -1; side <= 1; side += 2)
            {
                string s = side < 0 ? "_L" : "_R";
                Part(visual, PrimitiveType.Cube, "GearStrut" + s, new Vector3(0.55f * side, -0.38f, 0.48f), new Vector3(0f, 0f, -8f * side), new Vector3(0.05f, 0.45f, 0.05f), p.Dark);
                Part(visual, PrimitiveType.Cylinder, "Wheel" + s, new Vector3(0.58f * side, -0.6f, 0.48f), new Vector3(0f, 0f, 90f), new Vector3(0.24f, 0.05f, 0.24f), p.Dark);
            }
            Part(visual, PrimitiveType.Cylinder, "TailWheel", new Vector3(0f, -0.2f, -1.45f), new Vector3(0f, 0f, 90f), new Vector3(0.1f, 0.03f, 0.1f), p.Dark);

            // --- Gövde işaretleri (yanlarda)
            for (int side = -1; side <= 1; side += 2)
            {
                Transform mount = Empty(visual, side < 0 ? "FuselageMark_L" : "FuselageMark_R", new Vector3(0.235f * side, 0.02f, -0.45f), new Vector3(0f, 0f, -90f * side)); // +Y dışarı baksın
                BuildInsignia(mount, p, 0.26f);
            }

            // --- Pervane (3 kanat + spinner)
            Transform propeller = Empty(root, "Propeller", new Vector3(0f, 0f, 1.24f));
            Part(propeller, PrimitiveType.Sphere, "Spinner", new Vector3(0f, 0f, 0.06f), Vector3.zero, new Vector3(0.22f, 0.22f, 0.34f), p.Accent);
            for (int i = 0; i < 3; i++)
            {
                Transform bladePivot = Empty(propeller, "BladePivot_" + i, Vector3.zero, new Vector3(0f, 0f, i * 120f));
                Part(bladePivot, PrimitiveType.Cube, "Blade", new Vector3(0f, 0.3f, 0f), new Vector3(0f, 12f, 0f), new Vector3(0.1f, 0.58f, 0.025f), p.Propeller);
                Part(bladePivot, PrimitiveType.Cube, "BladeTip", new Vector3(0f, 0.56f, 0f), new Vector3(0f, 12f, 0f), new Vector3(0.1f, 0.06f, 0.027f), p.Accent);
            }

            return new AircraftModelParts
            {
                Propeller = propeller,
                MuzzleLeft = Empty(root, "Muzzle_L", new Vector3(-1f, -0.1f, 0.65f)),
                MuzzleRight = Empty(root, "Muzzle_R", new Vector3(1f, -0.1f, 0.65f)),
                RocketLauncher = Empty(root, "RocketLauncher", new Vector3(0f, -0.38f, 0.6f))
            };
        }

        private static void BuildWing(Transform visual, AircraftPalette p, float side)
        {
            string s = side < 0f ? "_L" : "_R";
            // Dihedral: kanat ucu yukarı (sol kanat -Z, sağ kanat +Z dönüşü).
            Transform pivot = Empty(visual, "WingPivot" + s, new Vector3(0.2f * side, -0.14f, 0.25f), new Vector3(0f, 0f, Dihedral * side));

            Part(pivot, PrimitiveType.Cube, "Wing", new Vector3(0.72f * side, 0f, 0f), Vector3.zero, new Vector3(1.45f, 0.07f, 0.62f), p.Wing);
            Part(pivot, PrimitiveType.Cube, "WingTip", new Vector3(1.55f * side, 0.005f, -0.02f), Vector3.zero, new Vector3(0.3f, 0.06f, 0.46f), p.Wing);
            Part(pivot, PrimitiveType.Cube, "Aileron", new Vector3(1.0f * side, 0f, -0.33f), Vector3.zero, new Vector3(0.75f, 0.05f, 0.13f), p.ControlSurface);
            Part(pivot, PrimitiveType.Cube, "Flap", new Vector3(0.32f * side, -0.005f, -0.33f), Vector3.zero, new Vector3(0.5f, 0.05f, 0.12f), p.ControlSurface);
            Part(pivot, PrimitiveType.Cube, "GunPort", new Vector3(0.8f * side, -0.01f, 0.36f), Vector3.zero, new Vector3(0.04f, 0.04f, 0.14f), p.Dark);

            Transform mark = Empty(pivot, "WingMark", new Vector3(1.05f * side, 0.04f, 0f));
            BuildInsignia(mark, p, 0.42f);
        }

        /// <summary>Yerel +Y yönüne bakan yassı işaret (rondel veya haç).</summary>
        private static void BuildInsignia(Transform mount, AircraftPalette p, float size)
        {
            if (p.CrossInsignia)
            {
                Part(mount, PrimitiveType.Cube, "CrossBase", Vector3.zero, Vector3.zero, new Vector3(size * 0.9f, 0.004f, size * 0.9f), p.InsigniaOuter, false);
                Part(mount, PrimitiveType.Cube, "CrossA", new Vector3(0f, 0.002f, 0f), Vector3.zero, new Vector3(size * 0.75f, 0.005f, size * 0.2f), p.InsigniaInner, false);
                Part(mount, PrimitiveType.Cube, "CrossB", new Vector3(0f, 0.002f, 0f), Vector3.zero, new Vector3(size * 0.2f, 0.005f, size * 0.75f), p.InsigniaInner, false);
            }
            else
            {
                Part(mount, PrimitiveType.Cylinder, "RoundelOuter", Vector3.zero, Vector3.zero, new Vector3(size, 0.002f, size), p.InsigniaOuter, false);
                Part(mount, PrimitiveType.Cylinder, "RoundelMid", new Vector3(0f, 0.002f, 0f), Vector3.zero, new Vector3(size * 0.66f, 0.002f, size * 0.66f), p.InsigniaMid, false);
                Part(mount, PrimitiveType.Cylinder, "RoundelInner", new Vector3(0f, 0.004f, 0f), Vector3.zero, new Vector3(size * 0.33f, 0.002f, size * 0.33f), p.InsigniaInner, false);
            }
        }
    }
}
