using System;
using System.Globalization;

namespace BDNukes
{
    // Read the same ledger as the terrain and map effects. Only the simulation advances healing.
    internal static class NukeWorldHealth
    {
        // Next-stage boundaries mirror NukeWorldDamage.StageAt (private). Stage itself comes from the ledger.
        static readonly double[] At = { 0, .02, .10, .35, 1 };
        static readonly string[] Names = { "Intact", "Scarred", "Fractured", "Molten", "Shattered" };

        public static string Readout(CelestialBody body)
        {
            if (body == null) return "No world selected.";
            double threshold = NukeWorldDamage.Threshold(body);
            if (threshold <= 0) return body.bodyName + " cannot take world damage.";
            int stage = NukeWorldDamage.Stage(body);
            double fraction = NukeWorldDamage.Fraction(body);
            bool moon = NukeWorldDamage.CanShatter(body);
            var s = NukeSettings.Current;
            NukeWorldDamage.TryGet(body.bodyName, out var record);
            return Format(body.bodyName, threshold, stage, fraction, moon, record?.stripped ?? 0f, s);
        }

        internal static string Format(string body, double threshold, int stage, double fraction, bool moon, float stripped, NukeSettings s)
        {
            // Do not round a nearly reached boundary up to the next stage.
            double percent = Math.Round(fraction * 100, 2);
            if (stage < 4 && percent >= At[stage + 1] * 100 && fraction < At[stage + 1]) percent -= .01;
            string text = FormattableString.Invariant($"{body}  ·  {Names[stage]}  ·  {percent:0.##}% damage");
            if (stage < (moon ? 4 : 3))
            {
                double next = At[stage + 1];
                text += FormattableString.Invariant($"\n{Names[stage + 1]} at {100 * next:0}%  ·  about {Yield((next - fraction) * threshold)} more on the surface");
            }
            text += "\nYield to wreck a world  ·  " + Yield(threshold);
            text += moon ? "\nOnly moons can shatter." : "\nPlanets stop at Molten.";
            if (stripped > 0)
                text += FormattableString.Invariant($"  {100 * stripped:0}% of air lost.");
            text += stage == 4 ? "\nShattered moons do not heal."
                : FormattableString.Invariant($"\nDamage halves in {s.worldHealDays:0.##} Kerbin days.");
            if (!s.worldDamage) text += "\nWorld damage is off. Healing updates when re-enabled.";
            return text;
        }

        static string Yield(double kt)
        {
            if (kt < .01d) return kt.ToString("G2", CultureInfo.InvariantCulture) + " kt";
            return NukeAlert.Yield((float)kt);
        }
    }
}
