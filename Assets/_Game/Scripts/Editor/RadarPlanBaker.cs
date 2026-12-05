using System.IO;
using AirfixDogfighter.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AirfixDogfighter.EditorTools
{
    /// <summary>
    /// "Airfix/14. Radar Kat Planlarını Pişir" — savaş sahnesinin iki katının mimari planını (blueprint) dokuya pişirir.
    /// Sahneyi DEĞİŞTİRMEZ ve kaydetmez; yalnızca fizik sorgusu yapar. Her kat için yukarıdan ızgara örneklemesi:
    ///  • duvar dilimi (kat zemininden +12…+18): taşıyıcı duvarlar, kapı kasaları, şömine, yüksek dolaplar → parlak çizgi,
    ///  • alçak dilim (+2.5…+10): küvet, lavabo, mutfak tezgahı / adası, mobilya → soluk çizgi.
    /// Dolu hücrelerin yalnızca kenarları çizilir (ince fosfor çizgi), duvar içleri çok hafif doldurulur. Oyun birimleri,
    /// hedefler, kapı anahtarları, ödüller (script'li objeler), fizik gövdeleri ve tetikleyiciler sayılmaz.
    /// Çıktı (Resources — sahneye başvuru gerekmez): Radar/RadarPlan_F1.png, Radar/RadarPlan_F2.png (beyaz + alfa,
    /// HUD renklendirir) ve Radar/RadarPlan.json (RadarPlanInfo: dünya kökeni, hücre boyu, boyutlar, kat sınırı).
    /// </summary>
    public static class RadarPlanBaker
    {
        private const string BattleScene = "Assets/_Game/Scenes/VictorianAirfixBattle.unity";
        private const string OutFolder = "Assets/_Game/Resources/Radar";
        private const float Cell = 0.5f;
        private const float FloorSplit = 32f;   // HUD: uçak y < 32 → 1. kat
        private static readonly float[] FloorY = { 0f, 35f };

        private static readonly Collider[] Buffer = new Collider[32];

        [MenuItem("Airfix/14. Radar Kat Planlarını Pişir (Blueprint)", false, 14)]
        public static void Bake()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != BattleScene)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(BattleScene, OpenSceneMode.Single);
            }
            Physics.SyncTransforms();

            Bounds house = HouseBounds();
            int w = Mathf.CeilToInt(house.size.x / Cell), h = Mathf.CeilToInt(house.size.z / Cell);
            var info = new RadarPlanInfo
            {
                MinX = house.min.x, MinZ = house.min.z, Cell = Cell, Width = w, Height = h, FloorSplit = FloorSplit
            };

            if (!AssetDatabase.IsValidFolder("Assets/_Game/Resources")) AssetDatabase.CreateFolder("Assets/_Game", "Resources");
            if (!AssetDatabase.IsValidFolder(OutFolder)) AssetDatabase.CreateFolder("Assets/_Game/Resources", "Radar");

            var report = new System.Text.StringBuilder();
            try
            {
                for (int floor = 0; floor < FloorY.Length; floor++)
                {
                    float y0 = FloorY[floor];
                    bool[] walls = Sample(info, y0 + 12f, y0 + 18f, floor, 0);
                    bool[] low = Sample(info, y0 + 2.5f, y0 + 10f, floor, 1);
                    Color32[] px = Compose(walls, low, w, h, out int wallPx, out int lowPx);
                    string path = OutFolder + "/RadarPlan_F" + (floor + 1) + ".png";
                    WritePng(path, px, w, h);
                    report.Append("\n  Kat ").Append(floor + 1).Append(": ").Append(wallPx).Append(" duvar, ").Append(lowPx).Append(" alçak çizgi pikseli → ").Append(path);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            File.WriteAllText(OutFolder + "/RadarPlan.json", JsonUtility.ToJson(info, true));
            AssetDatabase.ImportAsset(OutFolder + "/RadarPlan.json");
            Debug.Log("[Airfix/14] Radar planı " + w + "×" + h + " (hücre " + Cell + ", köken " + house.min.x.ToString("F1") + ", " +
                      house.min.z.ToString("F1") + ")" + report + "\n  Sahne değiştirilmedi.");
        }

        /// <summary>Konak sınırları: tetikleyici olmayan, gövdesiz statik collider'ların birleşimi (+4 birim pay).</summary>
        private static Bounds HouseBounds()
        {
            Bounds b = default;
            bool init = false;
            foreach (Collider c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude))
            {
                if (!IsArchitecture(c)) continue;
                Bounds cb = c.bounds;
                if (cb.size.x > 1500f || cb.size.z > 1500f) continue;   // dış zemin / gökyüzü
                if (!init) { b = cb; init = true; }
                else b.Encapsulate(cb);
            }
            b.Expand(new Vector3(8f, 0f, 8f));
            return b;
        }

        /// <summary>Mimari / mobilya collider'ı mı? Birim, hedef, anahtar, ödül (projenin script'leri), fizik gövdesi, tetikleyici değil.</summary>
        private static bool IsArchitecture(Collider c)
        {
            if (c == null || c.isTrigger || c.attachedRigidbody != null || c.gameObject.layer == 2) return false;
            foreach (MonoBehaviour mb in c.GetComponentsInParent<MonoBehaviour>(true))
            {
                string ns = mb != null ? mb.GetType().Namespace : null;
                if (ns != null && ns.StartsWith("AirfixDogfighter")) return false;
            }
            return true;
        }

        private static bool[] Sample(RadarPlanInfo info, float yMin, float yMax, int floor, int layer)
        {
            int w = info.Width, h = info.Height;
            var occupied = new bool[w * h];
            var half = new Vector3(Cell * 0.5f, (yMax - yMin) * 0.5f, Cell * 0.5f);
            float cy = (yMin + yMax) * 0.5f;
            for (int z = 0; z < h; z++)
            {
                if ((z & 15) == 0 && EditorUtility.DisplayCancelableProgressBar("Radar planı",
                        "Kat " + (floor + 1) + (layer == 0 ? " duvarlar" : " mobilya") + " (" + z + "/" + h + ")", (float)z / h))
                {
                    throw new System.OperationCanceledException("Radar planı pişirme iptal edildi");
                }
                float wz = info.MinZ + (z + 0.5f) * Cell;
                for (int x = 0; x < w; x++)
                {
                    var center = new Vector3(info.MinX + (x + 0.5f) * Cell, cy, wz);
                    int n = Physics.OverlapBoxNonAlloc(center, half, Buffer, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < n; i++)
                    {
                        if (IsArchitectureCached(Buffer[i])) { occupied[z * w + x] = true; break; }
                    }
                }
            }
            return occupied;
        }

        private static readonly System.Collections.Generic.Dictionary<Collider, bool> Cache = new System.Collections.Generic.Dictionary<Collider, bool>();

        private static bool IsArchitectureCached(Collider c)
        {
            if (!Cache.TryGetValue(c, out bool ok))
            {
                ok = IsArchitecture(c);
                Cache[c] = ok;
            }
            return ok;
        }

        /// <summary>
        /// Kenar çıkarma: dolu hücrenin 4 komşusundan biri boşsa çizgi. Alfa: duvar kenarı 255, duvar içi 60,
        /// alçak (mobilya / küvet / tezgah) kenarı 120. Duvar her zaman alçak katmanın üstünde.
        /// </summary>
        private static Color32[] Compose(bool[] walls, bool[] low, int w, int h, out int wallPx, out int lowPx)
        {
            var px = new Color32[w * h];
            wallPx = lowPx = 0;
            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = z * w + x;
                    byte a = 0;
                    if (walls[i])
                    {
                        bool edge = IsEdge(walls, w, h, x, z);
                        a = edge ? (byte)255 : (byte)60;
                        if (edge) wallPx++;
                    }
                    else if (low[i] && IsEdge(low, w, h, x, z))
                    {
                        a = 120;
                        lowPx++;
                    }
                    px[i] = new Color32(255, 255, 255, a);
                }
            }
            return px;
        }

        private static bool IsEdge(bool[] grid, int w, int h, int x, int z)
        {
            return x == 0 || z == 0 || x == w - 1 || z == h - 1 ||
                   !grid[z * w + x - 1] || !grid[z * w + x + 1] || !grid[(z - 1) * w + x] || !grid[(z + 1) * w + x];
        }

        private static void WritePng(string path, Color32[] px, int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);

            if (AssetImporter.GetAtPath(path) is TextureImporter ti)
            {
                ti.textureType = TextureImporterType.Default;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = true;
                ti.sRGBTexture = false;
                ti.mipmapEnabled = true;       // küçültülmüş çizgiler titremesin
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.filterMode = FilterMode.Bilinear;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.isReadable = false;
                TextureImporterPlatformSettings s = ti.GetDefaultPlatformTextureSettings();
                s.maxTextureSize = 1024;
                // Otomatik yüksek kaliteli sıkıştırma (Android'de ASTC): beyaz + alfa çizgiler net kalır, bellek düşük.
                // (Alpha8 UI gölgelendiricisinde bazı platformlarda rgb = 0 → siyah çizgi verir.)
                s.format = TextureImporterFormat.Automatic;
                s.textureCompression = TextureImporterCompression.CompressedHQ;
                ti.SetPlatformTextureSettings(s);
                ti.SaveAndReimport();
            }
        }
    }
}
