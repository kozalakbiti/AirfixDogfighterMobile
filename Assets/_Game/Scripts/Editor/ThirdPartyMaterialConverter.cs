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
                        if (m.shader != null && m.shader.name == UrpLitName)
                        {
                            if (RepairRsgMaterial(m, notes)) converted++;   // önceki dönüşümden kalan beyaz P-38 vb.
                            continue;
                        }

                        string path = AssetDatabase.GetAssetPath(m);
                        if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                        {
                            notes.Add("FBX'e gömülü materyal (salt okunur) atlandı: " + m.name + " — " + path);
                            continue;
                        }
                        string old = m.shader != null ? m.shader.name : "<null>";
                        Convert(m, lit);
                        RepairRsgMaterial(m, notes);
                        converted++;
                        notes.Add(prefab.name + ": " + m.name + " → URP Lit (eski: " + old + ")");
                    }
                }
            }

            // Prefab'ta kullanılmayan diğer P-38 kaplamaları (Skin02–04) da aynı şekilde onarılır
            foreach (string guid in AssetDatabase.FindAssets("M_RSG_ t:Material", new[] { "Assets" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null || !seen.Add(m) || m.shader == null) continue;
                if (m.shader.name != UrpLitName)
                {
                    if (!AssetDatabase.GetAssetPath(m).Contains("/RetroStyleGames/WW2Assets/Airplanes/")) continue;
                    Convert(m, lit);
                }
                if (RepairRsgMaterial(m, notes)) converted++;
            }
            if (converted > 0) AssetDatabase.SaveAssets();
            return converted;
        }

        /// <summary>
        /// Verilen paket klasörlerindeki URP Lit olmayan TÜM .mat dosyalarını (built-in Standard / Standard (Specular setup),
        /// HDRP, eksik shader) URP Lit'e zorla çevirir; ana doku _BaseMap'e (ve _MainTex'e), normal/AO/specular haritaları
        /// ilgili URP slotlarına bağlanır. Zaten URP Lit olanlara dokunulmaz (tekrar çalıştırmak güvenli).
        /// </summary>
        public static int ConvertFolders(string[] folders, List<string> notes)
        {
            Shader lit = Shader.Find(UrpLitName);
            if (lit == null)
            {
                notes.Add("'" + UrpLitName + "' bulunamadı; dönüşüm atlandı");
                return 0;
            }

            var existing = new List<string>();
            foreach (string f in folders)
            {
                if (AssetDatabase.IsValidFolder(f)) existing.Add(f);
                else notes.Add("klasör yok: " + f);
            }
            if (existing.Count == 0) return 0;

            int converted = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Material", existing.ToArray()))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) continue;
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null || (m.shader != null && m.shader.name == UrpLitName)) continue;

                string old = m.shader != null ? m.shader.name : "<null>";
                Convert(m, lit);
                converted++;
                notes.Add(m.name + " → URP Lit (eski: " + old + ")");
            }
            if (converted > 0) AssetDatabase.SaveAssets();
            return converted;
        }

        private static void DisableEmission(Material material)
        {
            material.DisableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        }

        /// <summary>
        /// RetroStyleGames (P-38) materyalleri: paketin Textures klasöründen adla eşleşen dokuları URP Lit'e açıkça bağlar —
        /// M_RSG_X_SkinNN → T_RSG_X_SkinNN_BC (_BaseMap), T_RSG_X_N (_BumpMap, normal map olarak içe aktarılır),
        /// T_RSG_X_SkinNN_SS (_MetallicGlossMap; boya için koyu R = düşük metalik, alfa = pürüzsüzlük). Metalik iş akışı,
        /// BaseColor beyaz (1,1,1,1), emisyon kapalı. Cam materyali saydam kalır, yalnızca emisyonu kapanır.
        /// </summary>
        private static bool RepairRsgMaterial(Material m, List<string> notes)
        {
            string path = AssetDatabase.GetAssetPath(m);
            if (!path.Contains("/RetroStyleGames/WW2Assets/Airplanes/") || !m.name.StartsWith("M_RSG_", StringComparison.Ordinal)) return false;

            Undo.RecordObject(m, "Repair RSG Material");
            DisableEmission(m);

            if (m.name.EndsWith("_Glass", StringComparison.Ordinal))
            {
                m.SetFloat("_WorkflowMode", 1f);
                m.DisableKeyword("_SPECULAR_SETUP");
                m.DisableKeyword("_METALLICSPECGLOSSMAP");
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_Smoothness", 0.95f);
                EditorUtility.SetDirty(m);
                notes.Add(m.name + ": cam — emisyon kapatıldı");
                return true;
            }

            // Klasör: .../P38_Lightning/Materials/M_RSG_Plane_P38_Lightning_Skin01.mat → .../P38_Lightning/Textures/
            string materialsDir = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string texDir = System.IO.Path.GetDirectoryName(materialsDir).Replace('\\', '/') + "/Textures";
            string baseName = "T_" + m.name.Substring(2);                     // T_RSG_Plane_P38_Lightning_Skin01
            int skinCut = baseName.LastIndexOf("_Skin", StringComparison.Ordinal);
            string modelName = skinCut > 0 ? baseName.Substring(0, skinCut) : baseName;   // T_RSG_Plane_P38_Lightning

            Texture2D albedo = LoadTex(texDir, baseName + "_BC");
            Texture2D normal = LoadTex(texDir, modelName + "_N");
            Texture2D ss = LoadTex(texDir, baseName + "_SS");
            if (albedo == null)
            {
                notes.Add(m.name + ": " + texDir + "/" + baseName + "_BC bulunamadı — dokular bağlanamadı");
                EditorUtility.SetDirty(m);
                return true;
            }
            if (normal != null) EnsureNormalMapImport(normal);

            // Metalik iş akışı (specular kurulum + beyaz _SpecColor modeli soluk/beyaz gösteriyordu)
            m.SetFloat("_WorkflowMode", 1f);
            m.DisableKeyword("_SPECULAR_SETUP");
            m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_BaseMap", albedo);
            m.SetTexture("_MainTex", albedo);
            m.SetTextureScale("_BaseMap", Vector2.one);
            m.SetTextureOffset("_BaseMap", Vector2.zero);

            m.SetTexture("_BumpMap", normal);
            m.SetFloat("_BumpScale", 1f);
            if (normal != null) m.EnableKeyword("_NORMALMAP"); else m.DisableKeyword("_NORMALMAP");

            m.SetTexture("_MetallicGlossMap", ss);
            m.SetTexture("_SpecGlossMap", null);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_SmoothnessTextureChannel", 0f);   // pürüzsüzlük = haritanın alfa kanalı
            m.SetFloat("_Smoothness", 0.8f);                // haritadaki pürüzsüzlüğü biraz yumuşat (mobilde parlama yok)
            if (ss != null) m.EnableKeyword("_METALLICSPECGLOSSMAP"); else m.DisableKeyword("_METALLICSPECGLOSSMAP");

            EditorUtility.SetDirty(m);
            notes.Add(m.name + ": _BaseMap=" + albedo.name + ", _BumpMap=" + (normal != null ? normal.name : "-") +
                      ", _MetallicGlossMap=" + (ss != null ? ss.name : "-") + ", BaseColor beyaz, emisyon kapalı");
            return true;
        }

        private static Texture2D LoadTex(string dir, string name)
        {
            foreach (string ext in new[] { ".png", ".tga", ".tif", ".psd", ".jpg" })
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/" + name + ext);
                if (t != null) return t;
            }
            return null;
        }

        private static void EnsureNormalMapImport(Texture2D tex)
        {
            if (!(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) is TextureImporter ti)) return;
            if (ti.textureType == TextureImporterType.NormalMap) return;
            ti.textureType = TextureImporterType.NormalMap;
            ti.SaveAndReimport();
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
            Texture occlusionMap = FindTexture(so, out _, out _, "_OcclusionMap");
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
            if (occlusionMap != null)
            {
                material.SetTexture("_OcclusionMap", occlusionMap);
                material.EnableKeyword("_OCCLUSIONMAP");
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
            else
            {
                DisableEmission(material);   // eski shader'dan kalan _EMISSION + beyaz renk modeli bembeyaz parlatır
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
