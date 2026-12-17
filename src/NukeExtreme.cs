using System;

namespace BDNukes
{
    /// <summary>Presentation limits only. Yield is in kt, distances in metres and ages in seconds.</summary>
    internal static class NukeExtreme
    {
        static float Smooth(float start, float end, float x)
        {
            float u = Math.Max(0f, Math.Min(1f, (x - start) / (end - start)));
            return u * u * (3f - 2f * u);
        }

        // Ease in over the decade up to a gigaton. Keep the original radius through
        // 1 Gt on Kerbin, then approach 28 km with a continuous slope.
        public static float Weight(float kt) => kt <= 1e5f ? 0f : Smooth(5f, 6f, (float)Math.Log10(kt));

        public static float Radius(float radius, float bodyRadius, float weight)
        {
            float limit = Math.Min(28000f, bodyRadius * .05f);
            float knee = limit * .63f;
            if (weight <= 0f || radius <= knee) return radius;
            float extra = radius - knee;
            float bounded = knee + extra * (limit - knee) / (extra + limit - knee);
            return weight >= 1f ? bounded : radius + weight * (bounded - radius);
        }

        // Exposure follows real time (including cinematic slow motion), the
        // moving front and dust use the effects clock, rain uses elapsed UT.
        public static float Exposure(float weight, float seconds) =>
            1f - weight * Smooth(.3f, 1.6f, seconds);

        public static float Front(float weight, float age) =>
            1f - weight + weight * Smooth(.8f, 2.5f, age) * (1f - Smooth(3f, 9f, age));

        public static float Dust(float weight, float age) =>
            1f - weight + weight * Smooth(1.5f, 5f, age) * (1f - .8f * Smooth(15f, 60f, age));

        public static float Aftermath(float weight, float age) =>
            1f - weight + weight * Smooth(25f, 60f, age);

        public static float ShockRadius(float radius, float speed, float age, float weight) =>
            radius * (1f - weight + weight * Smooth(.8f, 3f, age)) + speed * Math.Max(0f, age);

        // The classic stem has a one-radius minimum height. Keep its flat end
        // buried until the rising head can cover it, even on a slow effects clock.
        public static float Stem(float weight, float height, float radius) =>
            1f - weight + weight * Smooth(1f, 1.5f, height / Math.Max(1f, radius));

        // The ground bake replaces the entire procedural dome while it owns
        // the volume. Hand it back as the ball starts to lift.
        public static float GroundBake(float weight, float age, float liftTime) =>
            1f - weight * Smooth(.4f * liftTime, Math.Max(.01f, liftTime), age);

        // Classic estimates the visible sky from ONE sample half a cap scale
        // overhead. At high optical depth its exponential is practically a
        // switch. Move diffuse light to the continuous height term instead.
        public static float DiffuseTransfer(float weight, float stemDensity, float opticalDepth) =>
            .88f * weight * Smooth(0f, .8f, stemDensity) * Smooth(4f, 20f, opticalDepth);

        public const float ShellScale = 1.004f;
        public const int ShellRows = 48;

        // Along a ray tangent to the planet, subtract the angle from the
        // tangent point back to the near side of the raised shell. Leave
        // one cell diagonal for the interpolated alpha of the last triangle.
        public static float ShellEdge(float eyeInShellRadii)
        {
            double horizon = Math.Acos(1d / (ShellScale * Math.Max(1f, eyeInShellRadii)));
            double edge = horizon - Math.Acos(1d / ShellScale) - Math.Sqrt(2d) * Math.PI / ShellRows;
            return (float)Math.Cos(Math.Max(0d, edge));
        }

        // A 2048-wide texel spans kilometres. Crossfade to terrain ribbons
        // at close range and feather the last few degrees before the limb.
        public static float ShellDetail(float edge, float alignment, float rangeInShellRadii) =>
            Smooth(edge, edge + .04f, alignment) * Smooth(.04f, .32f, rangeInShellRadii);

        public static float LavaGlow(float age, float flashClock, float facing) =>
            .18f * Smooth(1.6f, 4f, Math.Min(age, flashClock)) * (1f - Smooth(60f, 150f, age))
            * Smooth(0f, .15f, facing);

        // A flat shadow receiver with a 200 m allowance below the tangent plane
        // already loses the sea at sqrt(2 * 600000 * 200) = 15.5 km on Kerbin.
        public static float Shadow(float weight, float age) =>
            (1f - weight) * (1f - weight * (1f - Smooth(4f, 12f, age)));
    }
}
