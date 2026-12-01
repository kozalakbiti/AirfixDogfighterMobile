using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/Paket Materyallerini URP'ye Dönüştür": Assets/ altında, _Game dışındaki tüm .mat dosyalarını tarar.
    /// Shader'ı null / hata (pembe) / desteklenmeyen, "HDRP/" ile başlayan ya da built-in "Standard" olan materyalleri
    /// "Universal Render Pipeline/Lit"e çevirir. Ana doku (_BaseColorMap / _BaseMap / _MainTex), renk, normal haritası,
    /// metalik/pürüzsüzlük, alpha-clip ve emisyon dokusu materyalin kayıtlı özelliklerinden okunup korunur.
    /// FBX içine gömülü (salt okunur) materyallere dokunmaz.
    /// </summary>
    public static class ThirdPartyMaterialConverter
    {
        private const string GameFolder = "Assets/_Game/";
        private const string UrpLitName = "Universal Render Pipeline/Lit";

        [MenuItem("Airfix/3. Paket Materyallerini URP'ye Dönüştür", false, 3)]
        public static void ConvertFromMenu()
        {
            int count = ConvertAll();
            Debug.Log("[Airfix] URP dönüşümü tamamlandı: " + count + " materyal Universal Render Pipeline/Lit'e çevrildi.");
        }

        /// <summary>Dönüştürülen materyal sayısını döndürür.</summary>
        public static int ConvertAll()
        {
            Shader lit = Shader.Find(UrpLitName);
            if (lit == null)
            {
                Debug.LogWarning("[Airfix] '" + UrpLitName + "' shader'ı bulunamadı; materyal dönüşümü atlandı.");
                return 0;
            }

            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            int converted = 0;
            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (path.StartsWith(GameFolder, StringComparison.Ordinal)) continue;
                    if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) continue;

                    if ((i & 31) == 0)
                    {
                        EditorUtility.DisplayProgressBar("Airfix URP Dönüşümü", path, (float)i / guids.Length);
                    }

                    var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (material == null || !NeedsConversion(material)) continue;

                    string oldShader = material.shader != null ? material.shader.name : "<null>";
                    Convert(material, lit);
                    converted++;
                    Debug.Log("[Airfix] URP Lit'e çevrildi: " + path + " (eski shader: " + oldShader + ")");
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (converted > 0) AssetDatabase.SaveAssets();
            return converted;
        }

        /// <summary>
        /// Uçak modelleri için zorunlu dönüşüm: prefab'ların renderer'larındaki URP Lit olmayan TÜM .mat dosyalarını
        /// (built-in Standard, paket Shader Graph'ları dahil) URP Lit'e çevirir. FBX'e gömülü materyaller uyarıyla atlanır.
        /// </summary>
        public static int ConvertPrefabMaterials(GameObject[] prefabs, List<string> notes)
        {
            Shader lit = Shader.Find(UrpLitName);
            if (lit == null)
            {
                notes.Add("'" + UrpLitName + "' bulunamadı; dönüşüm atlandı");
                return 0;
            }

            var seen = new HashSet<Material>();
            int converted = 0;
            foreach (GameObject prefab in prefabs)
            {
                if (prefab == null) continue;
                foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null || !seen.Add(m)) continue;
                        if (m.shader != null && m.shader.name == UrpLitName) continue;

                        string path = AssetDatabase.GetAssetPath(m);
                        if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                        {
                            notes.Add("FBX'e gömülü materyal (salt okunur) atlandı: " + m.name + " — " + path);
                            continue;
                        }
                        string old = m.shader != null ? m.shader.name : "<null>";
                        Convert(m, lit);
                        converted++;
                        notes.Add(prefab.name + ": " + m.name + " → URP Lit (eski: " + old + ")");
                    }
                }
            }
            if (converted > 0) AssetDatabase.SaveAssets();
            return converted;
        }

        private static bool NeedsConversion(Material material)
        {
            Shader shader = material.shader;
            if (shader == null) return true;

            string name = shader.name;
            if (name == "Hidden/InternalErrorShader") return true;
            if (name.StartsWith("HDRP/", StringComparison.Ordinal) || name.StartsWith("HDRenderPipeline/", StringComparison.Ordinal)) return true;
            if (name == "Standard" || name == "Standard (Specular setup)") return true;   // built-in: URP'de pembe görünür
            return !shader.isSupported;
        }

        private static void Convert(Material material, Shader lit)
        {
            // Shader değişmeden önce eski (HDRP / built-in) kayıtlı özellikleri oku.
            var so = new SerializedObject(material);
            // HDRP / built-in / RSG Shader Graph (WW2 paketi) özellik adları
            Texture baseMap = FindTexture(so, out Vector2 scale, out Vector2 offset, "_BaseColorMap", "_BaseMap", "_MainTex", "_Base_Color_Map", "_AlbedoMap", "_Albedo", "_DiffuseMap");
            Texture normalMap = FindTexture(so, out _, out _, "_NormalMap", "_BumpMap", "_Normal_Map");
            Texture emissionMap = FindTexture(so, out _, out _, "_EmissiveColorMap", "_EmissionMap", "_Emmision_Map", "_Emission_Map");
            Texture specMap = FindTexture(so, out _, out _, "_SpecGlossMap", "_Specular_Smoothness_Map", "_SpecularColorMap");
            bool hasColor = FindColor(so, out Color baseColor, "_BaseColor", "_Color", "_Base_Color_Tint");
            bool hasSpecColor = FindColor(so, out Color specColor, "_SpecColor", "_Specular_Tint", "_SpecularColor");
            bool hasMetallic = FindFloat(so, out float metallic, "_Metallic");
            bool hasSmoothness = FindFloat(so, out float smoothness, "_Smoothness", "_Glossiness");
            if (specMap != null && FindFloat(so, out float glossScale, "_GlossMapScale")) { smoothness = glossScale; hasSmoothness = true; }
            bool alphaClip = (FindFloat(so, out float hdrpClip, "_AlphaCutoffEnable") && hdrpClip > 0.5f) ||
                             (FindFloat(so, out float builtinMode, "_Mode") && Mathf.Approximately(builtinMode, 1f));
            float cutoff = FindFloat(so, out float c, "_AlphaCutoff", "_Cutoff", "_Alpha_Clip_Treshold") ? c : 0.5f;
            bool specularWorkflow = specMap != null || (material.shader != null && material.shader.name.Contains("Specular"));
            bool transparent = (FindFloat(so, out float mode, "_Mode") && mode >= 2f) ||
                               (FindFloat(so, out float surf, "_BUILTIN_Surface", "_Surface", "_SurfaceType") && surf > 0.5f) ||
                               material.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent;

            Undo.RecordObject(material, "Convert Material To URP");
            material.shader = lit;

            if (specularWorkflow)
            {
                material.SetFloat("_WorkflowMode", 0f);
                material.EnableKeyword("_SPECULAR_SETUP");
                if (specMap != null)
                {
                    material.SetTexture("_SpecGlossMap", specMap);
                    material.SetFloat("_SmoothnessTextureChannel", 0f);   // pürüzsüzlük = specular haritası alfa kanalı
                    material.EnableKeyword("_METALLICSPECGLOSSMAP");
                    if (!hasSmoothness) { smoothness = 1f; hasSmoothness = true; }
                }
                material.SetColor("_SpecColor", hasSpecColor ? specColor : new Color(0.2f, 0.2f, 0.2f));
            }
            if (transparent)
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }

            if (baseMap != null)
            {
                material.SetTexture("_BaseMap", baseMap);
                material.SetTextureScale("_BaseMap", scale);
                material.SetTextureOffset("_BaseMap", offset);
                material.SetTexture("_MainTex", baseMap);
            }
            if (hasColor) material.SetColor("_BaseColor", baseColor);
            if (normalMap != null)
            {
                material.SetTexture("_BumpMap", normalMap);
                material.EnableKeyword("_NORMALMAP");
            }
            if (hasMetallic) material.SetFloat("_Metallic", metallic);
            if (hasSmoothness) material.SetFloat("_Smoothness", smoothness);
            if (alphaClip)
            {
                material.SetFloat("_AlphaClip", 1f);
                material.SetFloat("_Cutoff", cutoff);
                material.EnableKeyword("_ALPHATEST_ON");
            }
            if (emissionMap != null)
            {
                material.SetTexture("_EmissionMap", emissionMap);
                material.SetColor("_EmissionColor", Color.white);
                material.EnableKeyword("_EMISSION");
            }

            EditorUtility.SetDirty(material);
        }

        // ---- Kayıtlı materyal özelliklerini (shader'dan bağımsız) okuma

        private static Texture FindTexture(SerializedObject so, out Vector2 scale, out Vector2 offset, params string[] names)
        {
            scale = Vector2.one;
            offset = Vector2.zero;
            SerializedProperty entries = so.FindProperty("m_SavedProperties.m_TexEnvs");
            if (entries == null || !entries.isArray) return null;

            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < entries.arraySize; i++)
                {
                    SerializedProperty entry = entries.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("first").stringValue != names[n]) continue;

                    SerializedProperty env = entry.FindPropertyRelative("second");
                    var texture = env.FindPropertyRelative("m_Texture").objectReferenceValue as Texture;
                    if (texture == null) break;

                    scale = env.FindPropertyRelative("m_Scale").vector2Value;
                    offset = env.FindPropertyRelative("m_Offset").vector2Value;
                    return texture;
                }
            }
            return null;
        }

        private static bool FindColor(SerializedObject so, out Color color, params string[] names)
        {
            color = Color.white;
            SerializedProperty entries = so.FindProperty("m_SavedProperties.m_Colors");
            if (entries == null || !entries.isArray) return false;

            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < entries.arraySize; i++)
                {
                    SerializedProperty entry = entries.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("first").stringValue != names[n]) continue;
                    color = entry.FindPropertyRelative("second").colorValue;
                    return true;
                }
            }
            return false;
        }

        private static bool FindFloat(SerializedObject so, out float value, params string[] names)
        {
            value = 0f;
            SerializedProperty entries = so.FindProperty("m_SavedProperties.m_Floats");
            if (entries == null || !entries.isArray) return false;

            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < entries.arraySize; i++)
                {
                    SerializedProperty entry = entries.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("first").stringValue != names[n]) continue;
                    value = entry.FindPropertyRelative("second").floatValue;
                    return true;
                }
            }
            return false;
        }
    }
}
