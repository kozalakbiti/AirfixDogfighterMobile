# Airfix Dogfighter Mobile — Claude Kuralları

Unity 6.6 (URP) mobil oyun projesi.

## Çalışma Şekli
- **Tek ajan çalış.** Paralel alt ajan (Task / subagent / Agent) başlatma.
- Görevleri hedefe odaklı, küçük ve doğrulanabilir adımlarla yap; istenmeyen kapsam genişletme yapma.

## Okuma / Tarama Yasakları
- Şu klasörleri **asla** okuma, listeleme veya tarama: `Library/`, `Temp/`, `Obj/`, `Logs/` (ayrıca `UserSettings/`, `Build/`, `Builds/`).
- `.meta` dosyalarını **asla** okuma, tarama veya elle düzenleme (Unity yönetir).
- Glob/Grep kullanırken aramayı `Assets/_Game/Scripts/` ile sınırla; proje kökünde geniş özyinelemeli arama yapma.

## Düzenleme Kapsamı
- Yalnızca `Assets/_Game/Scripts/` altındaki **ilgili** C# dosyalarını oku ve düzenle.
- Diğer varlıklara (sahneler, prefablar, materyaller, ProjectSettings, Packages) dokunmak gerekiyorsa önce kullanıcıya sor.

## Klasör Yapısı
```
Assets/_Game/
  Scripts/
    Flight/   Uçuş fiziği ve kontrol
    Camera/   Kamera takibi
    Combat/   Silahlar, mermi, hasar
    AI/       Düşman yapay zekâsı (uçak, tank, asker) + skor
    UI/       HUD ve menüler
    Level/    Seviye mekanikleri (hava akımı, dönen dekor)
    Editor/   Sahne kurucular (Airfix menüsü) — yalnızca editörde derlenir
  Prefabs/
  Materials/
  Scenes/
```

## Mobil Performans Kuralları (hedef: sabit 60 FPS)
- `Update`/`FixedUpdate`/`LateUpdate` içinde **`GetComponent`, `Find`, `FindObjectOfType`, `GameObject.Find`, `Camera.main`** kullanma; referansları `Awake`/`Start`'ta cache'le veya `[SerializeField]` ile ata.
- Sıcak yollarda **GC allocation yapma**: `new` ile koleksiyon/dizi oluşturma, string birleştirme, LINQ, boxing, closure/lambda yakalama, `foreach` ile allocation yapan koleksiyonlar yok.
- Mermi, efekt ve düşmanlar için **object pooling** kullan (`UnityEngine.Pool.ObjectPool<T>` tercih edilir); runtime'da `Instantiate`/`Destroy` döngüsünden kaçın.
- Fizik sorgularında `NonAlloc` / `Span` tabanlı API'leri kullan (ör. `Physics.RaycastNonAlloc`, `OverlapSphereNonAlloc`).
- Animator/Shader parametreleri için `Animator.StringToHash` / `Shader.PropertyToID` değerlerini static readonly olarak cache'le.
- UI metinlerini her karede güncelleme; yalnızca değer değiştiğinde güncelle.
- Boş `Update` metodları bırakma; `Debug.Log`'u sıcak yollarda kullanma.

## URP Uyumluluğu
- Yalnızca URP uyumlu shader/materyal kullan (`Universal Render Pipeline/*`, Shader Graph). Built-in pipeline API'lerine (`OnRenderImage`, `Camera.OnPreRender` vb.) bağımlı kod yazma.
- Post-processing için URP Volume sistemini kullan; mobilde pahalı efektlerden (SSAO, yüksek kaliteli bloom, gerçek zamanlı gölge sayısı) kaçın.
- Render ayarları `Assets/Settings/` altındaki URP Asset'lerinden yönetilir; değiştirmeden önce sor.

## Kod Stili
- Namespace: `AirfixDogfighter.<Modül>` (ör. `AirfixDogfighter.Flight`). İstisna: kamera scriptleri `AirfixDogfighter.Cameras` kullanır (`AirfixDogfighter.Camera` adı `UnityEngine.Camera` tipiyle çakışır).
- Private alanlar `_camelCase`, Inspector alanları `[SerializeField] private`.
- Input için yeni Input System (`InputSystem_Actions.inputactions`) kullanılır.
