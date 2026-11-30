using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>Sahne kurucu editör scriptleri için ortak yardımcılar (materyal, blok, serileştirilmiş alan).</summary>
    public static class SceneBuildUtility
    {
        public const string LitShader = "Universal Render Pipeline/Lit";
        public const string UnlitShader = "Universal Render Pipeline/Unlit";
        public const string ParticleUnlitShader = "Universal Render Pipeline/Particles/Unlit";
        public const string ParticleLitShader = "Universal Render Pipeline/Particles/Lit";

        // ---------------------------------------------------------------- Materyaller

        public static Material GetOrCreateMaterial(string folder, string name, Color color, string shaderName = LitShader, float smoothness = 0.25f)
        {
            string path = folder + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;

            EnsureFolder(folder);

            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning("[Airfix] Shader bulunamadı: " + shaderName + "; Standard kullanılıyor.");
                shader = Shader.Find("Standard");
            }

            material = new Material(shader) { name = name };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);

            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        /// <summary>Kendinden ışıklı (emission) Lit materyal — lamba ampulü, şömine ateşi.</summary>
        public static Material GetOrCreateEmissiveMaterial(string folder, string name, Color color, float intensity)
        {
            string path = folder + "/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            Material material = GetOrCreateMaterial(folder, name, color);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            if (material.HasProperty("_EmissionColor")) material.SetColor("_EmissionColor", color * intensity);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>URP Particles/Unlit, saydam (alpha blend) — duman ve hava akımı çizgileri için.</summary>
        public static Material GetOrCreateTransparentParticleMaterial(string folder, string name)
        {
            string path = folder + "/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            Material material = GetOrCreateMaterial(folder, name, Color.white, ParticleUnlitShader);
            if (material.HasProperty("_Surface"))
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
                EditorUtility.SetDirty(material);
            }
            return material;
        }

        public static Color GetMaterialColor(Material material)
        {
            if (material.HasProperty("_BaseColor")) return material.GetColor("_BaseColor");
            if (material.HasProperty("_Color")) return material.GetColor("_Color");
            return Color.white;
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;

            int slash = path.LastIndexOf('/');
            string parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }

        // ---------------------------------------------------------------- Geometri

        /// <summary>Dünya koordinatında min/max köşelerle kutu (mimari için pratik).</summary>
        public static GameObject BoxMinMax(Transform parent, string name, Vector3 min, Vector3 max, Material material, bool castShadows = true, bool isStatic = true)
        {
            Vector3 center = (min + max) * 0.5f;
            Vector3 size = max - min;
            return Box(parent, name, center, new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)), material, 0f, castShadows, true, isStatic);
        }

        /// <summary>Dünya merkezli, Y ekseninde döndürülmüş kutu.</summary>
        public static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material material, float yaw = 0f,
            bool castShadows = true, bool collider = true, bool isStatic = true)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            if (!collider) Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(parent, false);
            box.transform.SetPositionAndRotation(center, Quaternion.Euler(0f, yaw, 0f));
            box.transform.localScale = size;
            box.isStatic = isStatic;

            var renderer = box.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return box;
        }

        /// <summary>Yerel koordinatlı, collider'sız görsel parça (model detayları için).</summary>
        public static Transform Part(Transform parent, PrimitiveType type, string name, Vector3 localPosition, Vector3 localEuler, Vector3 localScale, Material material, bool castShadows = true)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = name;
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localRotation = Quaternion.Euler(localEuler);
            part.transform.localScale = localScale;

            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return part.transform;
        }

        public static Transform Empty(Transform parent, string name, Vector3 localPosition, Vector3 localEuler = default)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPosition;
            t.localRotation = Quaternion.Euler(localEuler);
            return t;
        }

        // ---------------------------------------------------------------- Sahne & alanlar

        public static void RemoveExisting(string name)
        {
            GameObject existing = GameObject.Find(name);
            if (existing != null) Undo.DestroyObjectImmediate(existing);
        }

        public static void SetObject(SerializedObject so, string field, Object value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.objectReferenceValue = value;
            else WarnMissing(so, field);
        }

        public static void SetFloat(SerializedObject so, string field, float value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.floatValue = value;
            else WarnMissing(so, field);
        }

        public static void SetInt(SerializedObject so, string field, int value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.intValue = value;
            else WarnMissing(so, field);
        }

        public static void SetBool(SerializedObject so, string field, bool value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.boolValue = value;
            else WarnMissing(so, field);
        }

        public static void SetColor(SerializedObject so, string field, Color value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.colorValue = value;
            else WarnMissing(so, field);
        }

        public static void SetVector3(SerializedObject so, string field, Vector3 value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.vector3Value = value;
            else WarnMissing(so, field);
        }

        public static void SetVector2(SerializedObject so, string field, Vector2 value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null) property.vector2Value = value;
            else WarnMissing(so, field);
        }

        public static void SetObjectArray(SerializedObject so, string field, Object[] values)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                WarnMissing(so, field);
                return;
            }

            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void WarnMissing(SerializedObject so, string field)
        {
            Debug.LogWarning("[Airfix] Alan bulunamadı: " + so.targetObject.GetType().Name + "." + field);
        }
    }
}
