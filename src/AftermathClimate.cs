using System;

namespace BDNukes
{
    // Gameplay thresholds in the same kiloton units as the detonation event.
    internal static class AftermathClimate
    {
        // Soot model. A burst that reaches the ground lofts soot in proportion to the area it burns, which grows
        // slower than yield (area ~ yield^(2/3)). Soot is counted in "megaton equivalents" so a 1 Mt burst is 1,
        // 100 kt is 0.21, 10 kt is 0.046 and a 100 Mt Tsar is 22. Winter severity follows the total soot on the body
        // (1 - e^(-soot/SootScale)): one megaton barely dims the sky, a hundred 10 kt bursts add up to a real
        // overcast, and a multi-hundred-megaton exchange is a full storm. Severities under Floor are not drawn.
        public const double SootScale = 8, Floor = 0.08, StormTime = 180, Settled = 1800;

        public static double Soot(double kt) => Math.Pow(Math.Max(0, kt) / 1000d, 0.67);
        public static float SootToKt(double soot) => (float)(1000d * Math.Pow(Math.Max(0, soot), 1d / 0.67));

        // Only bursts whose fireball reaches the ground (or low enough that it engulfs the surface) loft soot.
        public static bool Winter(bool atmosphere, bool oceanBurst, double agl, double atmosphereDepth, float kt) =>
            atmosphere && !oceanBurst && kt >= 1 && agl <= Math.Min(Math.Min(10000, atmosphereDepth * 0.25), 100 * Math.Pow(kt, 0.4));

        // Storms build over a few game minutes after each burst.
        public static double Onset(double age) => age <= 0 ? 0 : 1 - Math.Exp(-age / StormTime);

        public static float Severity(double soot)
        {
            double s = 1 - Math.Exp(-soot / SootScale);
            return (float)Math.Max(0, (s - Floor) / (1 - Floor));
        }

        public static bool Snow(bool ocean, bool oxygen, double temperature) =>
            ocean && oxygen && temperature < 325;
    }
}
