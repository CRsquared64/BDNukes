using System;

namespace BDNukes
{
    // Gameplay thresholds in the same kiloton units as the detonation event.
    internal static class AftermathClimate
    {
        public static bool Winter(bool atmosphere, bool oceanBurst, double agl, double atmosphereDepth, float kt) =>
            atmosphere && !oceanBurst && kt >= 1000 && agl <= Math.Min(10000, atmosphereDepth * 0.25);

        public static float Strength(double age, float kt)
        {
            if (age <= 0) return 0;
            double severity = Math.Min(1, 0.38 + 0.36 * Math.Log10(Math.Max(1, kt / 1000d)));
            return (float)(severity * (1 - Math.Exp(-age / 180)));
        }

        public static bool Snow(bool ocean, bool oxygen, double temperature) =>
            ocean && oxygen && temperature < 325;
    }
}
