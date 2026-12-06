#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Yalnızca Editor Play modunda: F12 ile oyun ekranının (UI dahil) görüntüsünü
    /// Masaüstüne "ToyWingsShot_yyyyMMdd_HHmmss.png" olarak kaydeder.
    /// Sahneye eklemeye gerek yok; oyun başlarken kendini gizli bir objeye kurar.
    /// #if UNITY_EDITOR ile sarılı olduğu için mobil/oyuncu derlemelerine girmez.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class ScreenshotCapture : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // HideAndDontSave KULLANILMAZ: o bayrakla oluşan objeler Play modundan çıkınca yok edilmez (editörde sızıntı).
            var go = new GameObject("[ScreenshotCapture]") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<ScreenshotCapture>();
        }

        private void Update()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.f12Key.wasPressedThisFrame) return;

            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string fileName = "ToyWingsShot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
            string path = Path.Combine(desktop, fileName);

            // Kare sonunda Game görünümünü (Screen Space Overlay UI dahil) yakalar.
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log("[Airfix] Ekran görüntüsü kaydediliyor: " + path);
#endif
        }
    }
}
#endif
