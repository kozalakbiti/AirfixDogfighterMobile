using System.Collections.Generic;
using AirfixDogfighter.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/13. Mobil Performans: Static Batching + GPU Instancing" (savaş sahnesi; tekrar çalıştırılabilir).
    /// Hiçbir objeyi taşımaz, silmez, ölçeklemez; yalnızca bayrak ekler:
    ///  • Statik malikane mesh'lerine (duvar, zemin, mobilya, şömine, mutfak dahil) StaticEditorFlags.BatchingStatic EKLENİR —
    ///    diğer bayraklar (ör. bilerek kaldırılmış Occluder/Occludee) korunur.
    ///    Hariç: oyun sırasında hareket edebilen / değişen her şey —
    ///      – kendisinde ya da bir üstünde Rigidbody, Animator, Animation ya da herhangi bir script (MonoBehaviour) olanlar
    ///        (uçaklar, birimler, görev yapıları, kapı anahtarları, dönen dekor, ödüller),
    ///      – herhangi bir script'in serileştirilmiş alanında başvurulan objeler ve alt ağaçları (kapı kanatları vb.),
    ///      – oyun başında kırılabilir eşyaya dönüşen adlar (vazo, şişe, fincan, tabak… — BreakableRewardSystem ile aynı kural),
    ///      – oyuncu / düşman / birim kökleri.
    ///  • Sahnede kullanılan "Universal Render Pipeline/Lit" ve "Simple Lit" materyallerinde Enable GPU Instancing açılır
    ///    (Packages/ altındaki salt-okunur materyaller atlanır). Not: SRP Batcher açıkken URP Lit'te Unity SRP Batcher'ı
    ///    tercih eder; asıl draw call düşüşü static batching'den gelir.
    /// </summary>
    public static partial class VictorianSceneSetup
    {
        private static readonly string[] DynamicRootNames = { "PlayerPlane", "Enemies", "GroundUnits", "WingUnits", "MissionUnits" };

        [MenuItem("Airfix/13. Mobil Performans: Static Batching + GPU Instancing", false, 13)]
        public static void SetupMobilePerformance()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != BattleScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Airfix Mobil Performans");
            int group = Undo.GetCurrentGroup();

            HashSet<Transform> dynamicRoots = CollectDynamicRoots(scene);

            int candidates = 0, flagged = 0, already = 0, skippedDynamic = 0, skippedBreakable = 0;
            var materials = new HashSet<Material>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m != null) materials.Add(m);
                    }

                    if (r.GetComponent<MeshFilter>() == null || r.GetComponent<MeshFilter>().sharedMesh == null) continue;
                    candidates++;
                    Transform t = r.transform;
                    if (IsDynamic(t, dynamicRoots)) { skippedDynamic++; continue; }
                    if (IsBreakableCandidate(t)) { skippedBreakable++; continue; }

                    StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
                    if ((flags & StaticEditorFlags.BatchingStatic) != 0) { already++; continue; }
                    Undo.RecordObject(r.gameObject, "Batching Static");
                    GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags | StaticEditorFlags.BatchingStatic);
                    flagged++;
                }
            }

            int instanced = 0, instancedAlready = 0, readOnly = 0;
            foreach (Material m in materials)
            {
                if (m.shader == null) continue;
                string shader = m.shader.name;
                if (shader != "Universal Render Pipeline/Lit" && shader != "Universal Render Pipeline/Simple Lit") continue;
                string path = AssetDatabase.GetAssetPath(m);
                if (string.IsNullOrEmpty(path) || path.StartsWith("Packages/")) { readOnly++; continue; }
                if (m.enableInstancing) { instancedAlready++; continue; }
                Undo.RecordObject(m, "GPU Instancing");
                m.enableInstancing = true;
                EditorUtility.SetDirty(m);
                instanced++;
            }
            AssetDatabase.SaveAssets();

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            Debug.Log("[Airfix/13] Static batching: " + flagged + " yeni, " + already + " zaten statik, " + skippedDynamic +
                      " hareketli/script'li hariç, " + skippedBreakable + " kırılabilir eşya hariç (toplam " + candidates + " mesh)\n" +
                      "  GPU Instancing: " + instanced + " materyal açıldı, " + instancedAlready + " zaten açık, " + readOnly + " salt-okunur atlandı\n  " +
                      (saved ? "Kaydedildi: " : "KAYDEDİLEMEDİ: ") + scene.path);
        }

        /// <summary>
        /// Hareket edebilecek alt ağaçların kökleri: script / Rigidbody / Animator / Animation taşıyan objeler, script'lerin
        /// serileştirilmiş alanlarında başvurulan objeler ve oyuncu/düşman kökleri.
        /// </summary>
        private static HashSet<Transform> CollectDynamicRoots(Scene scene)
        {
            var set = new HashSet<Transform>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (string n in DynamicRootNames)
                {
                    if (root.name == n) set.Add(root.transform);
                }
                foreach (Rigidbody b in root.GetComponentsInChildren<Rigidbody>(true)) set.Add(b.transform);
                foreach (Animator a in root.GetComponentsInChildren<Animator>(true)) set.Add(a.transform);
                foreach (Animation a in root.GetComponentsInChildren<Animation>(true)) set.Add(a.transform);
                foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;   // eksik script
                    set.Add(mb.transform);
                    var so = new SerializedObject(mb);
                    SerializedProperty p = so.GetIterator();
                    while (p.Next(true))
                    {
                        if (p.propertyType != SerializedPropertyType.ObjectReference || p.objectReferenceValue == null) continue;
                        Object o = p.objectReferenceValue;
                        if (o is GameObject go && go.scene == scene) set.Add(go.transform);
                        else if (o is Component c && c.gameObject.scene == scene) set.Add(c.transform);
                    }
                }
            }
            return set;
        }

        private static bool IsDynamic(Transform t, HashSet<Transform> dynamicRoots)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                if (dynamicRoots.Contains(p)) return true;
            }
            return false;
        }

        /// <summary>BreakableRewardSystem.FindPropRoot ile aynı: renderer'dan 3 üst seviyeye kadar kırılabilir eşya adı.</summary>
        private static bool IsBreakableCandidate(Transform t)
        {
            for (int depth = 0; t != null && depth < 4; depth++, t = t.parent)
            {
                if (BreakableRewardSystem.IsBreakableName(t.name)) return true;
            }
            return false;
        }
    }
}
