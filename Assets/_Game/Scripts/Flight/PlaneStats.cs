using UnityEngine;

namespace AirfixDogfighter.Flight
{
    /// <summary>
    /// Airfix Dogfighter tarzı 4 kademeli uçak özellikleri (1 = zayıf … 4 = en iyi). Ana menüdeki UÇAK &amp; BOYA stat panelinde
    /// gösterilir ve savaş sahnesinde seçili uçağın AircraftController değerlerine çarpan olarak uygulanır:
    ///  • Hız     → seyir / turbo / fren / alt hız
    ///  • Kontrol → yunuslama, yatış, yatay dönüş hızı ve dümen desteği
    ///  • Yakıt   → depo büyüklüğü (tam gaz ve rölanti uçuş süresi)
    ///  • Zırh    → maksimum can
    /// Her uçağın puanları toplamı 11'dir (denge: birinde güçlü olan başka yerde zayıf).
    /// </summary>
    public readonly struct PlaneStats
    {
        public const int MaxLevel = 4;

        public readonly int Speed, Control, Fuel, Armor;

        public PlaneStats(int speed, int control, int fuel, int armor)
        {
            Speed = speed;
            Control = control;
            Fuel = fuel;
            Armor = armor;
        }

        // GameSettings.PlaneModelNames ile aynı sıra: Spitfire, Zero, P-38 Lightning, P-51 Mustang, F4U Corsair, Ju-87 Stuka
        private static readonly PlaneStats[] Table =
        {
            new PlaneStats(3, 4, 2, 2),   // Spitfire: çok çevik, kısa menzilli
            new PlaneStats(2, 4, 4, 1),   // Zero: çevik, uzun menzil, zırhsız
            new PlaneStats(3, 2, 3, 3),   // P-38 Lightning: çift motor, dengeli, ağır dönüşlü
            new PlaneStats(4, 3, 3, 1),   // P-51 Mustang: en hızlı, uzun menzil, hafif gövde
            new PlaneStats(4, 2, 2, 3),   // F4U Corsair: hızlı ve sağlam, geniş dönüş
            new PlaneStats(1, 2, 4, 4),   // Ju-87 Stuka: yavaş, zırhlı, büyük depo
        };

        // Kademe çarpanları (indeks = kademe − 1); kademe 2–3 arası ≈ eski tek uçak dengesi
        private static readonly float[] SpeedScale = { 0.86f, 0.95f, 1.04f, 1.13f };
        private static readonly float[] ControlScale = { 0.80f, 0.92f, 1.05f, 1.18f };
        private static readonly float[] FuelScale = { 0.75f, 0.92f, 1.12f, 1.35f };
        private static readonly float[] ArmorScale = { 0.80f, 0.95f, 1.10f, 1.28f };

        public static PlaneStats ForModel(int modelIndex)
        {
            return Table[Mathf.Clamp(modelIndex, 0, Table.Length - 1)];
        }

        public float SpeedMultiplier => SpeedScale[Level(Speed)];
        public float ControlMultiplier => ControlScale[Level(Control)];
        public float FuelMultiplier => FuelScale[Level(Fuel)];
        public float ArmorMultiplier => ArmorScale[Level(Armor)];

        private static int Level(int value) => Mathf.Clamp(value, 1, MaxLevel) - 1;
    }
}
