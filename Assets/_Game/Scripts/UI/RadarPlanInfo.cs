using System;

namespace AirfixDogfighter.UI
{
    /// <summary>
    /// Radar kat planı dokularının (Resources/Radar/RadarPlan_F1, _F2) dünya eşlemesi; "Airfix/14" pişirir,
    /// MobileFlightHUD Resources/Radar/RadarPlan.json'dan okur. Doku pikseli (x, z) ↔ dünya (MinX + x·Cell, MinZ + z·Cell).
    /// </summary>
    [Serializable]
    public sealed class RadarPlanInfo
    {
        public float MinX;
        public float MinZ;
        public float Cell;
        public int Width;
        public int Height;
        /// <summary>Uçak bu yüksekliğin altındaysa 1. kat planı, üstündeyse 2. kat planı.</summary>
        public float FloorSplit;
    }
}
