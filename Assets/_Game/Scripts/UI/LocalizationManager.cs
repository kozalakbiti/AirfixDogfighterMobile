using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace AirfixDogfighter.UI
{
    /// <summary>Oyun dili (PlayerPrefs "Airfix_Language": 0 = Türkçe, 1 = English).</summary>
    public enum Language { Turkish = 0, English = 1 }

    /// <summary>
    /// Merkezi TR / EN dil yöneticisi. Kaynak dil Türkçe: koddaki Türkçe metin aynı zamanda anahtardır;
    /// <see cref="T"/> İngilizce seçiliyken sözlükteki karşılığı döndürür (yoksa metnin kendisini). Biçimli metinler
    /// "{0}" şablonlarıyla <see cref="F(string, object)"/> üzerinden kurulur.
    ///  • Elle seçim yoksa: cihaz dili Türkçe ya da Android ülke ayarı "TR" ise TR, değilse EN (kaydedilmez);
    ///    Ayarlar'dan yapılan seçim PlayerPrefs'e kalıcı yazılır (GameSettings.Language).
    ///  • Dil değişince <see cref="OnLanguageChanged"/> tetiklenir: LocalizedText etiketleri ve dinamik metin kuran
    ///    denetleyiciler (HUD, görev defteri, bildirimler) sahne yeniden yüklenmeden anında güncellenir.
    /// T() yalnızca sözlük araması yapar (allocation yok); F() yalnızca metin değişince çağrılır.
    /// </summary>
    public static class LocalizationManager
    {
        private const string LanguageKey = "Airfix_Language";
        private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

        private static bool _loaded;
        private static Language _current;

        /// <summary>Dil değişti: tüm aktif yazılar yeniden kurulmalı.</summary>
        public static event Action OnLanguageChanged;

        /// <summary>Her dil değişiminde artar; statik / önbellekli metinler "değişti mi" kontrolünde kullanır.</summary>
        public static int Version { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _loaded = false;
            OnLanguageChanged = null;
        }

        public static Language Current
        {
            get
            {
                if (!_loaded) Load();
                return _current;
            }
            set
            {
                // Ayarlar'dan elle seçim: aynı dil seçilse bile kalıcı kaydedilir (otomatik algılama artık devreye girmez)
                if (!_loaded) Load();
                PlayerPrefs.SetInt(LanguageKey, (int)value);
                PlayerPrefs.Save();
                if (value == _current) return;
                _current = value;
                Version++;
                OnLanguageChanged?.Invoke();
            }
        }

        public static bool IsEnglish => Current == Language.English;

        /// <summary>Kullanıcı dili Ayarlar'dan elle seçti mi?</summary>
        public static bool HasManualLanguage => PlayerPrefs.HasKey(LanguageKey);

        private static void Load()
        {
            _loaded = true;
            if (PlayerPrefs.HasKey(LanguageKey))
            {
                _current = PlayerPrefs.GetInt(LanguageKey, 0) == (int)Language.English ? Language.English : Language.Turkish;
                return;
            }
            // Elle seçim yok: cihaz dili / ülkesi. Sonuç kaydedilmez — yalnızca kullanıcının Ayarlar'daki seçimi kalıcıdır.
            _current = DetectLanguage();
        }

        /// <summary>
        /// Cihaz dili Türkçe VEYA Android bölge/ülke ayarı "TR" ise Türkçe; diğer tüm ülke ve dillerde English.
        /// (Örn. telefon dili İngilizce ama ülke Türkiye → Türkçe.) Oyun başına bir kez.
        /// </summary>
        public static Language DetectLanguage()
        {
            if (Application.systemLanguage == SystemLanguage.Turkish) return Language.Turkish;
            return string.Equals(DeviceCountry(), "TR", StringComparison.OrdinalIgnoreCase) ? Language.Turkish : Language.English;
        }

        /// <summary>Android: java.util.Locale.getDefault().getCountry() ("TR", "US"…); diğer platformlarda boş.</summary>
        public static string DeviceCountry()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var localeClass = new AndroidJavaClass("java.util.Locale"))
                using (AndroidJavaObject locale = localeClass.CallStatic<AndroidJavaObject>("getDefault"))
                {
                    return locale != null ? locale.Call<string>("getCountry") ?? string.Empty : string.Empty;
                }
            }
            catch (Exception)
            {
                return string.Empty;   // JNI hatası: yalnızca cihaz diline göre karar verilir
            }
#else
            return string.Empty;
#endif
        }

        /// <summary>Türkçe kaynak metnin seçili dildeki karşılığı (sözlükte yoksa metnin kendisi).</summary>
        public static string T(string turkish)
        {
            if (string.IsNullOrEmpty(turkish) || Current == Language.Turkish) return turkish;
            return English.TryGetValue(turkish, out string en) ? en : turkish;
        }

        /// <summary>Sözlükte çevirisi olan bir kaynak metin mi (otomatik LocalizedText eklemek için).</summary>
        public static bool Has(string turkish) => !string.IsNullOrEmpty(turkish) && English.ContainsKey(turkish);

        public static string F(string format, object a) => string.Format(CultureInfo.InvariantCulture, T(format), a);
        public static string F(string format, object a, object b) => string.Format(CultureInfo.InvariantCulture, T(format), a, b);
        public static string F(string format, object a, object b, object c) => string.Format(CultureInfo.InvariantCulture, T(format), a, b, c);

        /// <summary>Dile uygun ondalık sayı: TR "1,0", EN "1.0" (yalnızca değer değişince çağrılır).</summary>
        public static string Number(float value, string format)
        {
            return value.ToString(format, Current == Language.Turkish ? TurkishCulture : CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Dile uygun büyük harf: Türkçe'de i → İ, ı → I (kültür verisi eksik cihazlar için elle de çevrilir), İngilizce'de değişmez kültür.
        /// </summary>
        public static string Upper(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return Current == Language.Turkish ? s.Replace('i', 'İ').Replace('ı', 'I').ToUpper(TurkishCulture) : s.ToUpperInvariant();
        }

        // ---------------------------------------------------------------- TR → EN sözlüğü

        private static readonly Dictionary<string, string> English = new Dictionary<string, string>(400, StringComparer.Ordinal)
        {
            // --- Oyun adı (ana menü 3D başlık plakası)
            { "TOY WINGS: ODA SAVAŞI", "TOY WINGS: ROOM DOGFIGHTER" },
            { "Toy Wings: Oda Savaşı", "Toy Wings: Room Dogfighter" },

            // --- Ana menü: masa, ipucu, istasyon etiketleri (3D)
            { "HİKAYE\nSEFERİ", "STORY\nCAMPAIGN" },
            { "SERBEST\nUÇUŞ", "FREE\nFLIGHT" },
            { "UÇAK &\nBOYA", "PLANE &\nPAINT" },
            { "Masaya dokun:  HİKAYE SEFERİ (hangar)  •  SERBEST UÇUŞ (pano haritası)  •  UÇAK & BOYA  •  AYARLAR (kitaplar)",
              "Tap the desk:  STORY CAMPAIGN (hangar)  •  FREE FLIGHT (board map)  •  PLANE & PAINT  •  SETTINGS (books)" },
            { "ÇIKIŞ", "QUIT" },
            { "Görev yükleniyor...", "Loading mission..." },

            // --- Görev defteri
            { "HİKAYE SEFERİ", "STORY CAMPAIGN" },
            { "TARAF SEÇİMİ", "CHOOSE SIDE" },
            { "GÖREV SEÇİMİ", "MISSION SELECT" },
            { "GÖREV BRİFİNGİ", "MISSION BRIEFING" },
            { "GİZLİ", "SECRET" },
            { "HEDEFLER:", "OBJECTIVES:" },
            { "< GERİ", "< BACK" },
            { "BAŞLA >", "START >" },
            { "AÇIK", "OPEN" },
            { "KİLİTLİ", "LOCKED" },
            { "Görev {0}: {1}", "Mission {0}: {1}" },
            { "GÖREV {0}/{1}", "MISSION {0}/{1}" },
            { "Bölge: {0}   Taraf: {1}", "Area: {0}   Side: {1}" },
            { "DURUM: TAMAMLANDI - tekrar oynanabilir", "STATUS: COMPLETED - can be replayed" },
            { "DURUM: HAZIR - BAŞLA'ya dokun", "STATUS: READY - tap START" },
            { "DURUM: KİLİTLİ", "STATUS: LOCKED" },
            { "MÜTTEFİKLER", "ALLIES" },
            { "MİHVER", "AXIS" },

            // Görev adları
            { "Avcı Okulu", "Fighter School" },
            { "İlk Keşif ve Devriye", "First Recon and Patrol" },
            { "Tank Konvoyu Pususu", "Tank Convoy Ambush" },
            { "Karargah Telsiz Sabotajı", "HQ Radio Sabotage" },
            { "Küvet Donanması", "Bathtub Navy" },
            { "Mutfak Baskını", "Kitchen Raid" },
            { "Düşman Hava Üssü Kuşatması", "Siege of the Enemy Airbase" },
            { "Büyük Final: Göklerin Hakimi", "Grand Final: Master of the Skies" },

            // Görev yerleri
            { "Çalışma Odası", "Study" },
            { "Alt Kat Salon", "Downstairs Lounge" },
            { "Alt Kat Kara Üssü", "Downstairs Ground Base" },
            { "Banyo", "Bathroom" },
            { "Üst Kat Amerikan Mutfak", "Upstairs Open Kitchen" },
            { "Üst Kat Hava Üssü", "Upstairs Airbase" },
            { "Tüm Konak", "Whole Mansion" },

            // Brifingler
            { "Yeni pilot, çalışma odasındaki pist senin okulun. Kapı kilitli kalacak: önce atış hedeflerini vur, " +
              "devriye uçaklarını indir ve komutanlığa hazır olduğunu kanıtla.",
              "Rookie pilot, the runway in the study is your school. The door stays locked: hit the target practice first, " +
              "bring down the patrol planes and prove to command that you are ready." },
            { "Çalışma odasının kapısı açıldı. Alt kat salonda düşman ileri karakol kurmuş. Masa üstündeki askerleri " +
              "temizle ve bölgeyi gözetleyen keşif uçaklarını düşür.",
              "The study door is open. The enemy has set up a forward outpost in the downstairs lounge. Clear the soldiers " +
              "on the tables and shoot down the recon planes watching the area." },
            { "Keşif raporu doğrulandı: salon halısında bir tank konvoyu ilerliyor. Konvoyu pusuya düşür, " +
              "onu koruyan uçaksavar mevzilerini sustur.",
              "Recon report confirmed: a tank convoy is rolling across the lounge rug. Ambush the convoy " +
              "and silence the anti-aircraft positions guarding it." },
            { "Düşman alt kattaki kara üssünden emir alıyor. Savunma hattını kır, komuta çadırını ve telsiz antenini " +
              "havaya uçur. Karşı saldırıya hazır ol.",
              "The enemy takes its orders from the downstairs ground base. Break the defence line, blow up the command tent " +
              "and the radio mast. Be ready for a counter-attack." },
            { "Banyo kıyısında küvet donanması demirli. Savaş gemilerini batır, lavabo kenarındaki bataryaları sustur " +
              "ve gökyüzünü koruyan avcıları temizle.",
              "The bathtub navy lies at anchor off the bathroom shore. Sink the warships, silence the batteries by the sink " +
              "and clear the fighters guarding the sky." },
            { "Üst kat Amerikan mutfağı düşman mevzisine dönüştü. Ada tezgahındaki savunmayı dağıt, porselen siperleri " +
              "kır ve mutfak semalarındaki devriyeyi düşür.",
              "The upstairs open kitchen has become an enemy stronghold. Break the defence on the kitchen island, smash the porcelain " +
              "bunkers and shoot down the patrol over the kitchen." },
            { "Düşmanın son kalesi üst kattaki hava üssü. Savunma hattını yok et, kontrol kulesi ile hangarı yık " +
              "ve pistten havalanan filoyu yakala.",
              "The enemy's last fortress is the upstairs airbase. Destroy the defence line, bring down the control tower and the hangar " +
              "and catch the squadron taking off from the runway." },
            { "Düşman komutanı seçkin filosuyla havalandı. Tüm konak savaş alanı. Seçkin pilotları yen, ardından " +
              "ağır zırhlı komutan uçağını düşürerek göklerin hakimi ol.",
              "The enemy commander has taken off with his elite squadron. The whole mansion is a battlefield. Defeat the elite pilots, then " +
              "shoot down the heavily armoured command plane and become master of the skies." },

            // Brifing hedefleri
            { "Eğitim hedeflerini (vazoları) vur", "Hit the training targets (vases)" },
            { "Devriye uçaklarını düşür", "Shoot down the patrol planes" },
            { "Teknoloji Seviyesi 2'ye ulaş", "Reach Tech Level 2" },
            { "İleri karakol askerlerini temizle", "Clear the outpost soldiers" },
            { "Keşif uçaklarını düşür", "Shoot down the recon planes" },
            { "Konvoydaki tankları imha et", "Destroy the convoy tanks" },
            { "Konvoyu koruyan uçaksavarları sustur", "Silence the AA guns guarding the convoy" },
            { "Karargah savunma hattını yok et", "Destroy the HQ defence line" },
            { "Komuta çadırını ve telsiz antenini havaya uçur", "Blow up the command tent and the radio mast" },
            { "Karşı saldırı uçaklarını düşür", "Shoot down the counter-attack planes" },
            { "Küvetteki savaş gemilerini batır", "Sink the warships in the bathtub" },
            { "Lavabo ve kıyı bataryalarını sustur", "Silence the sink and shore batteries" },
            { "Hava koruması avcılarını düşür", "Shoot down the air cover fighters" },
            { "Mutfak adası mevzisini temizle", "Clear the kitchen island position" },
            { "Porselen siperleri kır", "Smash the porcelain bunkers" },
            { "Üs savunma hattını yok et", "Destroy the base defence line" },
            { "Kontrol kulesini ve hangarı yık", "Bring down the control tower and the hangar" },
            { "Pistten kalkan filoyu düşür", "Shoot down the squadron taking off" },
            { "Seçkin hava filosunu yen", "Defeat the elite squadron" },
            { "BOSS: Ağır zırhlı komutan uçağını düşür", "BOSS: Shoot down the heavily armoured command plane" },

            // --- UÇAK & BOYA
            { "UÇAK SEÇ", "SELECT PLANE" },
            { "BOYA DESENİ SEÇ", "SELECT PAINT SCHEME" },
            { "Zeytin Yeşili RAF", "RAF Olive Green" },
            { "Kırmızı Baron", "Red Baron" },
            { "Çöl Sarısı", "Desert Sand" },
            { "Seçili: {0}  •  {1}", "Selected: {0}  •  {1}" },
            { "< Masaya Dön", "< Back to Desk" },
            { "UÇAK ÖZELLİKLERİ", "PLANE STATS" },
            { "HIZ", "SPEED" },
            { "KONTROL", "CONTROL" },
            { "YAKIT", "FUEL" },
            { "ZIRH", "ARMOR" },
            { "Çok çevik av uçağı, kısa menzil", "Very agile fighter, short range" },
            { "Keskin dönüş, uzun menzil, ince gövde", "Sharp turns, long range, thin hull" },
            { "Çift motorlu ve dengeli, geniş dönüş", "Twin-engined and stable, wide turns" },
            { "En hızlı avcı, uzun menzil, hafif zırh", "Fastest fighter, long range, light armor" },
            { "Hızlı ve sağlam, ağır dönüşlü", "Fast and tough, slow to turn" },
            { "Yavaş ama zırhlı, büyük yakıt deposu", "Slow but armored, big fuel tank" },

            // --- Ayarlar (ana menü + duraklat)
            { "AYARLAR", "SETTINGS" },
            { "Ses Seviyesi", "Volume" },
            { "Joystick Hassasiyeti", "Joystick Sensitivity" },
            { "Kontrol Hassasiyeti", "Control Sensitivity" },
            { "Yukarı/Aşağı Ters (uçak kumandası gibi)", "Invert Up/Down (like a flight stick)" },
            { "Yukarı/Aşağı Ters", "Invert Up/Down" },
            { "Jiroskop Kontrolü (Telefon Eğimi)", "Gyro Control (Phone Tilt)" },
            { "Grafik Kalitesi", "Graphics Quality" },
            { "Düşük", "Low" },
            { "Orta", "Medium" },
            { "Yüksek", "High" },
            { "Kaydet ve Kapat", "Save & Close" },
            { "Ekran Kontrolleri (Dokunmatik)", "On-Screen Controls (Touch)" },

            // --- Emeği Geçenler
            { "Emeği Geçenler", "Credits" },
            { "EMEĞİ GEÇENLER", "CREDITS" },
            { "Oyun Tasarımı", "Game Design" },
            { "3D Sanat & Kodlama Araçları", "3D Art & Coding Tools" },
            { "Varlıklar & Lisanslar", "Assets & Licenses" },
            { "Yazı Tipi", "Font" },
            { "Unity 6 (URP)  •  Blender  •  Claude Code (yapay zekâ kodlama yardımcısı)",
              "Unity 6 (URP)  •  Blender  •  Claude Code (AI coding assistant)" },
            { "Unity Asset Store paketleri Standart Unity Asset Store EULA ile kullanılmıştır. CC-BY lisanslı modeller yazarlarına atıfla kullanılmıştır; tam liste oyunun itch.io sayfasındadır.",
              "Unity Asset Store packages are used under the Standard Unity Asset Store EULA. CC-BY licensed models are used with attribution to their authors; the full list is on the game's itch.io page." },
            { "Bağımsız bir yapımdır; herhangi bir maket ya da oyuncak markasıyla bağlantılı değildir.",
              "An independent production; not affiliated with any scale-model or toy brand." },
            { "DURAKLATILDI", "PAUSED" },
            { "Devam Et", "Resume" },
            { "Ayarlar", "Settings" },
            { "Yeniden Başlat", "Restart" },
            { "Ana Menüye Dön", "Main Menu" },
            { "< Geri", "< Back" },

            // --- Savaş HUD'u
            { "KİLİTLENDİ", "LOCKED" },
            { "GAZ", "THR" },
            { "YAKIT %", "FUEL %" },
            { "BİRİNCİL", "PRIMARY" },
            { "TEKNO", "TECH" },
            { "İKİNCİL", "SECONDARY" },
            { "HIZ km/h", "SPEED km/h" },
            { "SV {0}/{1}", "LV {0}/{1}" },
            { "MAKS", "MAX" },
            { "YAKIT BİTTİ - YAKIT TOPLA", "OUT OF FUEL - GRAB A FUEL CAN" },
            { "K", "N" },
            { "ATEŞ", "FIRE" },
            { "ROKET", "ROCKET" },
            { "DÜZELT", "LEVEL" },
            { "SKOR {0}     DÜŞÜRÜLEN {1}", "SCORE {0}     KILLS {1}" },

            // --- Görev paneli, kart, teknoloji, zafer
            { "Konakta serbestçe uç  •  Çalışma odası pistine in: tamir & ikmal", "Fly freely around the mansion  •  Land on the study runway: repair & rearm" },
            { "Zamansız keşif  •  Düşürülen düşman: {0}", "Untimed exploration  •  Enemies downed: {0}" },
            { "Tüm hedefler yok edildi", "All targets destroyed" },
            { "{0}: {1} / {2}", "{0}: {1} / {2}" },
            { "GÖREV {0}/{1}  •  {2}", "MISSION {0}/{1}  •  {2}" },
            { "HEDEF: {0}", "OBJECTIVE: {0}" },
            { "TEKNOLOJİ SEVİYESİ: {0}/{1}", "TECH LEVEL: {0}/{1}" },
            { "MAKSİMUM", "MAXIMUM" },
            { "{0} / {1} Yıldız", "{0} / {1} Stars" },
            { "TEKNOLOJİ SEVİYESİ YÜKSELDİ!", "TECH LEVEL UP!" },
            { "SEVİYE 2 — Tüfek hasarı ve atış hızı arttı", "LEVEL 2 — Gun damage and fire rate increased" },
            { "SEVİYE 3 — Çift namlu ateşi!", "LEVEL 3 — Twin-barrel fire!" },
            { "SEVİYE 4 — Daha güçlü roketler", "LEVEL 4 — Stronger rockets" },
            { "SEVİYE 5 (MAKS) — Üçlü namlu ateşi!", "LEVEL 5 (MAX) — Triple-barrel fire!" },
            { "%{0}", "{0}%" },
            { "TEBRİKLER!\nTÜM HİKAYE GÖREVLERİ TAMAMLANDI!", "CONGRATULATIONS!\nALL STORY MISSIONS COMPLETE!" },
            { "8 görev • Çalışma Odası • Alt Kat Salon • Kara Üssü • Banyo • Amerikan Mutfak • Hava Üssü — konak ele geçirildi",
              "8 missions • Study • Lounge • Ground Base • Bathroom • Open Kitchen • Airbase — the mansion is yours" },
            { "TOPLAM SKOR: {0}", "TOTAL SCORE: {0}" },
            { "YOK EDİLEN HEDEF: {0}", "TARGETS DESTROYED: {0}" },
            { "TEKRAR OYNA", "PLAY AGAIN" },
            { "ANA MENÜ", "MAIN MENU" },

            // --- Görev akışı (MissionManager)
            { "TEBRİKLER! TÜM HİKAYE GÖREVLERİ TAMAMLANDI!", "CONGRATULATIONS! ALL STORY MISSIONS COMPLETE!" },
            { "SERBEST UÇUŞ", "FREE FLIGHT" },
            { "SERBEST UÇUŞ: Barış ortamı — ama bir düşmana ateş edersen ARANIRSIN!", "FREE FLIGHT: Peaceful skies — but fire on an enemy and you'll be WANTED!" },
            { "Kapı kilitli! Önce Avcı Okulu eğitimini tamamla.", "Door locked! Finish Fighter School training first." },
            { "KOMUTANLIK TAKVİYESİ: Teknoloji Seviyesi 2 onaylandı!", "COMMAND REINFORCEMENT: Tech Level 2 approved!" },
            { "GÖREV {0}/{1}: {2}", "MISSION {0}/{1}: {2}" },
            { "AŞAMA {0}/{1}  •  {2}", "STAGE {0}/{1}  •  {2}" },
            { "GÖREV 1 TAMAMLANDI! Çalışma Odası Kapısı Açıldı — Alt kat salona in", "MISSION 1 COMPLETE! Study door open — head down to the lounge" },
            { "GÖREV 2 TAMAMLANDI! Keşif tamam — salonda tank konvoyu görüldü", "MISSION 2 COMPLETE! Recon done — tank convoy spotted in the lounge" },
            { "GÖREV 3 TAMAMLANDI! Konvoy dağıtıldı — sıra karargahta", "MISSION 3 COMPLETE! Convoy scattered — the HQ is next" },
            { "GÖREV 4 TAMAMLANDI! Düşman telsizi sustu — banyo kıyısına ilerle", "MISSION 4 COMPLETE! Enemy radio silenced — advance to the bathroom shore" },
            { "GÖREV 5 TAMAMLANDI! Küvet donanması battı — üst kat mutfağına çık", "MISSION 5 COMPLETE! Bathtub navy sunk — climb to the upstairs kitchen" },
            { "GÖREV 6 TAMAMLANDI! Mutfak ele geçirildi — düşman hava üssünü kuşat", "MISSION 6 COMPLETE! Kitchen captured — besiege the enemy airbase" },
            { "GÖREV 7 TAMAMLANDI! Hava üssü düştü — Boss havalandı!", "MISSION 7 COMPLETE! Airbase fallen — the Boss has taken off!" },

            // Aşama hedefleri ({0} = sayı)
            { "{0} eğitim hedefini (vazo) vur", "Hit {0} training targets (vases)" },
            { "{0} devriye uçağını düşür", "Shoot down {0} patrol planes" },
            { "Teknoloji Seviyesi 2'ye ulaş: {0} yıldız topla", "Reach Tech Level 2: collect {0} stars" },
            { "{0} ileri karakol askerini temizle", "Clear {0} outpost soldiers" },
            { "{0} keşif uçağını düşür", "Shoot down {0} recon planes" },
            { "{0} tankı imha et", "Destroy {0} tanks" },
            { "Konvoyu koruyan {0} uçaksavarı sustur", "Silence {0} AA guns guarding the convoy" },
            { "Karargah savunma hattını yok et ({0} birim)", "Destroy the HQ defence line ({0} units)" },
            { "Komuta çadırını ve telsiz antenini havaya uçur ({0} hedef)", "Blow up the command tent and radio mast ({0} targets)" },
            { "Karşı saldırıya geçen {0} uçağı düşür", "Shoot down {0} counter-attacking planes" },
            { "Küvetteki {0} savaş gemisini batır", "Sink {0} warships in the bathtub" },
            { "Lavabo üstü ve kıyı bataryalarını sustur ({0} birim)", "Silence the sink and shore batteries ({0} units)" },
            { "{0} hava koruması avcısını düşür", "Shoot down {0} air cover fighters" },
            { "Mutfak adası savunma mevzisini temizle ({0} birim)", "Clear the kitchen island position ({0} units)" },
            { "{0} porselen siperi kır", "Smash {0} porcelain bunkers" },
            { "Üs savunma hattını yok et ({0} birim)", "Destroy the base defence line ({0} units)" },
            { "Kontrol kulesini ve hangarı yık ({0} hedef)", "Bring down the control tower and hangar ({0} targets)" },
            { "Pistten kalkan {0} uçaklık filoyu düşür", "Shoot down the {0}-plane squadron taking off" },
            { "Seçkin hava filosunu yen ({0} uçak)", "Defeat the elite squadron ({0} planes)" },

            // Sayaç etiketleri
            { "Kırılacak hedef", "Targets to break" },
            { "Kalan uçak", "Planes left" },
            { "Gereken yıldız", "Stars needed" },
            { "Kalan asker", "Soldiers left" },
            { "Kalan tank", "Tanks left" },
            { "Kalan uçaksavar", "AA guns left" },
            { "Kalan savunma birimi", "Defenders left" },
            { "Kalan hedef", "Targets left" },
            { "Kalan gemi", "Ships left" },
            { "Kalan batarya", "Batteries left" },
            { "Kalan mevzi birimi", "Position units left" },
            { "Kırılacak siper", "Bunkers to break" },
            { "Kalan yapı", "Structures left" },
            { "Kalan düşman", "Enemies left" },

            // --- Bildirimler: pist ikmal, ödüller, kapılar, aranma
            { "ÜSSE İNİLDİ: TAMİR & İKMAL YAPILIYOR...", "LANDED AT BASE: REPAIRING & REARMING..." },
            { "İKMAL TAMAMLANDI — KALKIŞA HAZIR!", "REARM COMPLETE — READY FOR TAKEOFF!" },
            { "PİST YAKALANDI — OTOMATİK İNİŞ...", "RUNWAY CAPTURED — AUTO LANDING..." },
            { "TAMİR KUTUSU! +75 Can", "REPAIR KIT! +75 Health" },
            { "CEPHANE PAKETİ! +80 Mermi, +3 Roket", "AMMO PACK! +80 Rounds, +3 Rockets" },
            { "YAKIT BİDONU! +%35 Yakıt", "FUEL CAN! +35% Fuel" },
            { "SÜPER MAKİNELİ! 12 sn 2× ateş ve hasar", "SUPER GUN! 12 s of 2× fire rate and damage" },
            { "YAKIT PAKETİ! Depo %100", "FUEL PACK! Tank 100%" },
            { "TEKNOLOJİ YILDIZI! +1", "TECH STAR! +1" },
            { "TEKNOLOJİ AMBLEMİ! +1", "TECH EMBLEM! +1" },
            { "Kapı Açıldı!", "Door Opened!" },
            { "Kapı Kapandı!", "Door Closed!" },
            { "Kütüphane Kapısı Açıldı!", "Library Door Opened!" },
            { "ARANIYORSUN! Düşman hava üssü alarmda — uçaklar kalkıyor!", "YOU'RE WANTED! Enemy airbase on alert — planes are scrambling!" },
            { "ARAMA SONA ERDİ — düşman uçakları üsse dönüyor", "SEARCH CALLED OFF — enemy planes returning to base" },
            { "ARANMA SEVİYESİ 2 — yeni dalga havalanıyor!", "WANTED LEVEL 2 — a new wave is taking off!" },
            { "ARANMA SEVİYESİ 3 — üs tüm filoyu hazırlıyor!", "WANTED LEVEL 3 — the base is readying the whole squadron!" },
            { "ARANMA SEVİYESİ 4 — gökyüzü düşman dolu!", "WANTED LEVEL 4 — the sky is full of enemies!" },
            { "ARANMA SEVİYESİ 5 — TÜM FİLO PEŞİNDE!", "WANTED LEVEL 5 — THE WHOLE SQUADRON IS AFTER YOU!" },
        };
    }
}
