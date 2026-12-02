using System.Collections.Generic;
using AirfixDogfighter.UI;
using UnityEditor;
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

        // ================================================================ İthal uçak modelleri (Spitfire / Zero / P-38)

        /// <summary>Prosedürel modelle aynı kanat açıklığı (oynanış, collider ve kamera buna göre ayarlı).</summary>
        private const float TargetSpan = 3.4f;

        private enum GunLayout { Wings, Nose }

        private struct ImportedSpec
        {
            public string Name, Path, Search;
            public string[] Propellers;
            public GunLayout Guns;
            public float GunSpan; // kanat silahları: yarı açıklığın oranı
        }

        // Sıra GameSettings.PlaneModelNames ile aynı: 0 Spitfire, 1 Zero, 2 P-38
        private static readonly ImportedSpec[] Specs =
        {
            new ImportedSpec { Name = "Spitfire", Path = "Assets/Super Spitfire/Prefab/Super_Spitfire.prefab", Search = "Super_Spitfire t:Prefab",
                Propellers = new[] { "proppeler", "propeller" }, Guns = GunLayout.Wings, GunSpan = 0.42f },
            new ImportedSpec { Name = "Zero", Path = "Assets/Klareh Games/Zero/zero.prefab", Search = "zero t:Prefab",
                Propellers = new[] { "Propeller" }, Guns = GunLayout.Wings, GunSpan = 0.36f },
            new ImportedSpec { Name = "P-38 Lightning", Path = "Assets/RetroStyleGames/WW2Assets/Airplanes/P38_Lightning/Prefabs/P_RSG_Plane_P38_Lightning_Skin01.prefab",
                Search = "P_RSG_Plane_P38_Lightning t:Prefab", Propellers = new[] { "propeller_l", "propeller_r" }, Guns = GunLayout.Nose, GunSpan = 0.04f },
            // Blender maketleri (Assets/_Game/Models): gövde "Body", iniş takımı "LandingGear", ayrı dönen "Propeller"
            new ImportedSpec { Name = "P-51 Mustang", Path = "Assets/_Game/Models/Plane_Mustang.fbx", Search = "Plane_Mustang t:Model",
                Propellers = new[] { "Propeller" }, Guns = GunLayout.Wings, GunSpan = 0.42f },
            new ImportedSpec { Name = "F4U Corsair", Path = "Assets/_Game/Models/Plane_Corsair.fbx", Search = "Plane_Corsair t:Model",
                Propellers = new[] { "Propeller" }, Guns = GunLayout.Wings, GunSpan = 0.55f },
            new ImportedSpec { Name = "Ju-87 Stuka", Path = "Assets/_Game/Models/Plane_Stuka.fbx", Search = "Plane_Stuka t:Model",
                Propellers = new[] { "Propeller" }, Guns = GunLayout.Wings, GunSpan = 0.4f },
        };

        /// <summary>Blender maket uçaklarının FBX yolları (düşman filosu çeşitliliği için de kullanılır).</summary>
        public static readonly string[] BlenderPlanePaths =
        {
            "Assets/_Game/Models/Plane_Mustang.fbx", "Assets/_Game/Models/Plane_Corsair.fbx", "Assets/_Game/Models/Plane_Stuka.fbx"
        };

        private static readonly string[] WheelWords = { "tire", "tyre", "wheel", "gear" };

        /// <summary>
        /// Selector'ı 3 ithal uçakla doldurur: prefab'ları bulur, materyallerini URP Lit'e çevirir, her modeli ölçerek
        /// yön (+Z burun, +Y üst), ölçek (kanat açıklığı = 3.4 m), merkez ofseti, pervane yolları ve silah çıkışlarını hesaplar.
        /// </summary>
        public static string ConfigureImportedModels(PlaneModelSelector selector, GameObject[] proceduralParts, Transform[] muzzles,
            Transform rocketLauncher, Object aircraft, PlanePaint paint, bool applySavedOnAwake)
        {
            var notes = new List<string>();
            var prefabs = new GameObject[Specs.Length];
            for (int i = 0; i < Specs.Length; i++) prefabs[i] = FindPrefab(Specs[i], notes);

            int converted = ThirdPartyMaterialConverter.ConvertPrefabMaterials(prefabs, notes);

            var so = new SerializedObject(selector);
            SerializedProperty models = so.FindProperty("_models");
            models.arraySize = Specs.Length;
            for (int i = 0; i < Specs.Length; i++)
            {
                SerializedProperty e = models.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("Name").stringValue = Specs[i].Name;
                e.FindPropertyRelative("Prefab").objectReferenceValue = prefabs[i];
                if (prefabs[i] == null) continue;

                Measure(prefabs[i], Specs[i], out Quaternion rot, out float scale, out Vector3 offset, out Vector3 size,
                    out List<string> props, notes);
                e.FindPropertyRelative("Euler").vector3Value = rot.eulerAngles;
                e.FindPropertyRelative("Scale").floatValue = scale;
                e.FindPropertyRelative("Offset").vector3Value = offset;

                SerializedProperty propPaths = e.FindPropertyRelative("PropellerPaths");
                propPaths.arraySize = props.Count;
                for (int p = 0; p < props.Count; p++) propPaths.GetArrayElementAtIndex(p).stringValue = props[p];

                // Silah çıkışları (uçak kökü uzayında): kanat → hücum kenarı önü, burun → burnun ucu
                float hs = size.x * 0.5f, hh = size.y * 0.5f, hl = size.z * 0.5f;
                Vector3 l, r;
                if (Specs[i].Guns == GunLayout.Nose)
                {
                    l = new Vector3(-Specs[i].GunSpan * hs, 0f, 0.92f * hl);
                    r = new Vector3(Specs[i].GunSpan * hs, 0f, 0.92f * hl);
                }
                else
                {
                    l = new Vector3(-Specs[i].GunSpan * hs, -0.15f * hh, 0.3f * hl);
                    r = new Vector3(Specs[i].GunSpan * hs, -0.15f * hh, 0.3f * hl);
                }
                SerializedProperty mz = e.FindPropertyRelative("Muzzles");
                mz.arraySize = 2;
                mz.GetArrayElementAtIndex(0).vector3Value = l;
                mz.GetArrayElementAtIndex(1).vector3Value = r;
                e.FindPropertyRelative("RocketLauncher").vector3Value = new Vector3(0f, -0.7f * hh, 0.15f * hl);

                notes.Add(Specs[i].Name + ": ölçek " + scale.ToString("0.###") + ", yön " + rot.eulerAngles + ", pervane " + props.Count +
                          ", boy " + size.z.ToString("0.00") + " m");
            }

            SetObjectArray(so, "_proceduralParts", proceduralParts);
            SetObjectArray(so, "_muzzles", muzzles);
            SetObject(so, "_rocketLauncher", rocketLauncher);
            SetObject(so, "_aircraft", aircraft);
            SetObject(so, "_paint", paint);
            so.FindProperty("_applySavedOnAwake").boolValue = applySavedOnAwake;
            so.ApplyModifiedPropertiesWithoutUndo();

            return converted + " materyal URP Lit'e çevrildi\n    " + string.Join("\n    ", notes);
        }

        private static GameObject FindPrefab(ImportedSpec spec, List<string> notes)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(spec.Path);
            if (prefab != null) return prefab;
            foreach (string guid in AssetDatabase.FindAssets(spec.Search, new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.StartsWith("Assets/_Game/")) continue;
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab != null) return prefab;
            }
            notes.Add(spec.Name + " prefab'ı bulunamadı → bu seçenekte prosedürel maket kalır");
            return null;
        }

        /// <summary>
        /// Prefab'ı geçici olarak sahneye koyup ölçer. 24 eksen hizalı dönüşten, kanat açıklığı X'te en büyük ve yükseklik Y'de
        /// en küçük olanlar aday olur; pervaneler +Z'de (burun), tekerlekler −Y'de (alt) olacak şekilde seçilir.
        /// </summary>
        private static void Measure(GameObject prefab, ImportedSpec spec, out Quaternion bestRot, out float scale, out Vector3 offset,
            out Vector3 size, out List<string> propPaths, List<string> notes)
        {
            var inst = (GameObject)Object.Instantiate(prefab);
            inst.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                // Kök dönüşümüne dokunulmaz: çalışma anında Instantiate(prefab, holder, false) da prefab'ın yerel
                // konum/dönüş/ölçeğini korur, ölçüm ile yerleşim aynı uzayda kalır.
                bool has = false;
                var b = new Bounds();
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                    if (!has) { b = r.bounds; has = true; }
                    else b.Encapsulate(r.bounds);
                }
                if (!has) b = new Bounds(Vector3.zero, Vector3.one);

                propPaths = new List<string>();
                Vector3 propSum = Vector3.zero, wheelSum = Vector3.zero;
                int propCount = 0, wheelCount = 0;
                foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
                {
                    string n = t.name.ToLowerInvariant();
                    for (int i = 0; i < spec.Propellers.Length; i++)
                    {
                        if (n != spec.Propellers[i].ToLowerInvariant()) continue;
                        propPaths.Add(RelativePath(inst.transform, t));
                        propSum += t.position;
                        propCount++;
                        break;
                    }
                    for (int i = 0; i < WheelWords.Length; i++)
                    {
                        if (!n.Contains(WheelWords[i])) continue;
                        wheelSum += t.position;
                        wheelCount++;
                        break;
                    }
                }
                if (propCount == 0) notes.Add(spec.Name + ": pervane transform'u bulunamadı (" + string.Join(", ", spec.Propellers) + ")");

                Vector3 propDir = propCount > 0 ? propSum / propCount - b.center : Vector3.zero;
                Vector3 wheelDir = wheelCount > 0 ? wheelSum / wheelCount - b.center : Vector3.zero;

                bestRot = Quaternion.identity;
                float bestScore = float.MinValue;
                foreach (Quaternion q in AxisRotations())
                {
                    Vector3 s = Abs(q * b.size);
                    if (s.x + 1e-4f < s.z || s.x + 1e-4f < s.y || s.y > s.z + 1e-4f) continue; // X açıklık ≥ Z boy ≥ Y yükseklik
                    float score = 0f;
                    if (propCount > 0) score += (q * propDir).z > 0f ? 4f : -4f;
                    if (wheelCount > 0) score += (q * wheelDir).y < 0f ? 2f : -2f;
                    score -= Quaternion.Angle(Quaternion.identity, q) * 0.001f;               // eşitlikte en az dönüş
                    if (score > bestScore) { bestScore = score; bestRot = q; }
                }

                Vector3 rotated = Abs(bestRot * b.size);
                scale = TargetSpan / Mathf.Max(0.001f, rotated.x);
                offset = -(bestRot * b.center) * scale;
                size = rotated * scale;
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        private static IEnumerable<Quaternion> AxisRotations()
        {
            var seen = new List<Quaternion>();
            for (int x = 0; x < 4; x++)
            for (int y = 0; y < 4; y++)
            for (int z = 0; z < 4; z++)
            {
                Quaternion q = Quaternion.Euler(x * 90f, y * 90f, z * 90f);
                bool dup = false;
                for (int i = 0; i < seen.Count && !dup; i++) dup = Quaternion.Angle(seen[i], q) < 1f;
                if (dup) continue;
                seen.Add(q);
                yield return q;
            }
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private static string RelativePath(Transform root, Transform t)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null && p != root; p = p.parent) path = p.name + "/" + path;
            return path;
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
