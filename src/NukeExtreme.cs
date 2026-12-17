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
            return radius + weight * (bounded - radius);
        }

        // A flat shadow receiver with a 200 m allowance below the tangent plane
        // already loses the sea at sqrt(2 * 600000 * 200) = 15.5 km on Kerbin.
        public static float Shadow(float weight, float age) =>
            (1f - weight) * (1f - weight * (1f - Smooth(4f, 12f, age)));
    }
}
