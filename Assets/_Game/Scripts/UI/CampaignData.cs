using UnityEngine;

namespace AirfixDogfighter.UI
{
    /// <summary>Hikaye seferinde oyuncunun tarafı (ana menü görev defteri → TARAF SEÇİMİ).</summary>
    public enum CampaignSide { Allies = 0, Axis = 1 }

    /// <summary>
    /// Hikaye seferinin ortak verisi: 8 görevin adı, yeri, brifing hikâyesi ve hedefleri (ana menü görev defteri ile
    /// MissionManager aynı diziyi kullanır) + PlayerPrefs ile kalıcı ilerleme:
    ///  • "Airfix_CampaignDone"  — tamamlanan görevlerin bit maskesi (bit i = Görev i+1),
    ///  • "Airfix_CampaignStart" — ana menüde seçilen başlangıç görevi (0–7),
    ///  • "Airfix_CampaignSide"  — Müttefikler / Mihver.
    /// Görev 1 her zaman açıktır; Görev n, Görev n-1 tamamlanınca açılır.
    /// </summary>
    public static class CampaignData
    {
        public const int MissionCount = 8;

        private const string DoneKey = "Airfix_CampaignDone";
        private const string StartKey = "Airfix_CampaignStart";
        private const string SideKey = "Airfix_CampaignSide";

        public static readonly string[] MissionNames =
        {
            "Avcı Okulu", "İlk Keşif ve Devriye", "Tank Konvoyu Pususu", "Karargah Telsiz Sabotajı",
            "Küvet Donanması", "Mutfak Baskını", "Düşman Hava Üssü Kuşatması", "Büyük Final: Göklerin Hakimi"
        };

        public static readonly string[] MissionPlaces =
        {
            "Çalışma Odası", "Alt Kat Salon", "Alt Kat Salon", "Alt Kat Kara Üssü",
            "Banyo", "Üst Kat Amerikan Mutfak", "Üst Kat Hava Üssü", "Tüm Konak"
        };

        public static readonly string[] SideNames = { "MÜTTEFİKLER", "MİHVER" };

        /// <summary>Brifing kağıdındaki kısa hikâye (daktilo metni).</summary>
        public static readonly string[] Briefings =
        {
            "Yeni pilot, çalışma odasındaki pist senin okulun. Kapı kilitli kalacak: önce atış hedeflerini vur, " +
            "devriye uçaklarını indir ve komutanlığa hazır olduğunu kanıtla.",
            "Çalışma odasının kapısı açıldı. Alt kat salonda düşman ileri karakol kurmuş. Masa üstündeki askerleri " +
            "temizle ve bölgeyi gözetleyen keşif uçaklarını düşür.",
            "Keşif raporu doğrulandı: salon halısında bir tank konvoyu ilerliyor. Konvoyu pusuya düşür, " +
            "onu koruyan uçaksavar mevzilerini sustur.",
            "Düşman alt kattaki kara üssünden emir alıyor. Savunma hattını kır, komuta çadırını ve telsiz antenini " +
            "havaya uçur. Karşı saldırıya hazır ol.",
            "Banyo kıyısında küvet donanması demirli. Savaş gemilerini batır, lavabo kenarındaki bataryaları sustur " +
            "ve gökyüzünü koruyan avcıları temizle.",
            "Üst kat Amerikan mutfağı düşman mevzisine dönüştü. Ada tezgahındaki savunmayı dağıt, porselen siperleri " +
            "kır ve mutfak semalarındaki devriyeyi düşür.",
            "Düşmanın son kalesi üst kattaki hava üssü. Savunma hattını yok et, kontrol kulesi ile hangarı yık " +
            "ve pistten havalanan filoyu yakala.",
            "Düşman komutanı seçkin filosuyla havalandı. Tüm konak savaş alanı. Seçkin pilotları yen, ardından " +
            "ağır zırhlı komutan uçağını düşürerek göklerin hakimi ol."
        };

        /// <summary>Brifing kağıdındaki net hedefler (aşama sırasıyla; sayılar sahnedeki birimlere göre oyunda gösterilir).</summary>
        public static readonly string[][] Objectives =
        {
            new[] { "Eğitim hedeflerini (vazoları) vur", "Devriye uçaklarını düşür", "Teknoloji Seviyesi 2'ye ulaş" },
            new[] { "İleri karakol askerlerini temizle", "Keşif uçaklarını düşür" },
            new[] { "Konvoydaki tankları imha et", "Konvoyu koruyan uçaksavarları sustur" },
            new[] { "Karargah savunma hattını yok et", "Komuta çadırını ve telsiz antenini havaya uçur", "Karşı saldırı uçaklarını düşür" },
            new[] { "Küvetteki savaş gemilerini batır", "Lavabo ve kıyı bataryalarını sustur", "Hava koruması avcılarını düşür" },
            new[] { "Mutfak adası mevzisini temizle", "Porselen siperleri kır", "Devriye uçaklarını düşür" },
            new[] { "Üs savunma hattını yok et", "Kontrol kulesini ve hangarı yık", "Pistten kalkan filoyu düşür" },
            new[] { "Seçkin hava filosunu yen", "BOSS: Ağır zırhlı komutan uçağını düşür" }
        };

        private static int DoneMask => PlayerPrefs.GetInt(DoneKey, 0);

        public static bool IsCompleted(int mission)
        {
            return mission >= 0 && mission < MissionCount && (DoneMask & (1 << mission)) != 0;
        }

        /// <summary>Görev 1 her zaman; diğerleri bir önceki görev tamamlandıysa açık.</summary>
        public static bool IsUnlocked(int mission)
        {
            if (mission <= 0) return mission == 0;
            return mission < MissionCount && (IsCompleted(mission - 1) || IsCompleted(mission));
        }

        public static void MarkCompleted(int mission)
        {
            if (mission < 0 || mission >= MissionCount) return;
            PlayerPrefs.SetInt(DoneKey, DoneMask | (1 << mission));
            PlayerPrefs.Save();
        }

        /// <summary>İlk açık ama tamamlanmamış görev (hepsi bittiyse son görev) — defter açılınca varsayılan seçim.</summary>
        public static int NextMission()
        {
            for (int i = 0; i < MissionCount; i++)
            {
                if (!IsCompleted(i)) return IsUnlocked(i) ? i : 0;
            }
            return MissionCount - 1;
        }

        /// <summary>Savaş sahnesinde Hikaye modunun başlayacağı görev (kilitliyse Görev 1).</summary>
        public static int StartMission
        {
            get
            {
                int m = Mathf.Clamp(PlayerPrefs.GetInt(StartKey, 0), 0, MissionCount - 1);
                return IsUnlocked(m) ? m : 0;
            }
            set => PlayerPrefs.SetInt(StartKey, Mathf.Clamp(value, 0, MissionCount - 1));
        }

        public static CampaignSide Side
        {
            get => PlayerPrefs.GetInt(SideKey, 0) == 1 ? CampaignSide.Axis : CampaignSide.Allies;
            set => PlayerPrefs.SetInt(SideKey, (int)value);
        }
    }
}
