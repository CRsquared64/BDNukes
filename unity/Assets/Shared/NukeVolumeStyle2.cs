// Cloud style 2 ("v2"): shapes and colours the volumetric cloud like the real test photographs instead of the classic look.
// Applied to a finished NukeVolumeState just before it is drawn, so the classic code path is untouched. Shared by the
// plugin (NukeCinematic) and the Unity test renders. UnityEngine only.
using UnityEngine;

namespace BDNukes
{
    public static class NukeVolumeStyle2
    {
        static float SS(float a, float b, float x)
        {
            float k = Mathf.Clamp01((x - a) / (b - a));
            return k * k * (3f - 2f * k);
        }

        /// <summary>
        /// W yield (kt), R fireball radius (m), t seconds since the burst, riseTime the cap's climb time, overOcean, and
        /// groundBurst: a burst low enough to raise dust. Only reshapes a finished state; never changes the simulation.
        /// </summary>
        public static void Adjust(ref NukeVolumeState v, float W, float R, float t, float riseTime, bool overOcean, bool groundBurst)
        {
            float capR = Mathf.Max(1f, (v.ringR + v.tube) * v.xzSpread * v.capScale);
            float lgW = Mathf.Log10(Mathf.Max(W, 0.01f));
            float big = SS(2f, 3.7f, lgW);                       // 100 kt .. 5 Mt: flattened, wide, ice-capped head
            float age = t / Mathf.Max(riseTime, 1f);

            // ---- dust: a pedestal round the foot of the stem, not a pancake as wide as the cap ----
            if (groundBurst && !overOcean)
            {
                float grow = SS(0f, 30f, t);
                float pedR = R * (1.3f + Mathf.Lerp(2.0f, 1.2f, big) * grow);                       // a couple of fireball radii, growing
                pedR = Mathf.Min(pedR, 0.75f * capR);
                if (v.skirtDensity > 0.001f)
                {
                    v.skirtR = Mathf.Min(v.skirtR, pedR);
                    v.skirtH = Mathf.Min(Mathf.Max(Mathf.Min(v.skirtH, 0.9f * v.skirtR), 0.42f * v.skirtR), Mathf.Lerp(1.6f, 0.5f, big) * R);   // a heap, not a sheet and not a tower
                    // the dust is drawn up into the stem and settles: thin by the time the cap tops out
                    v.skirtDensity = Mathf.Min(v.skirtDensity, Mathf.Lerp(0.8f, 0.5f, big)) * (1f - 0.75f * SS(0.15f, 0.9f, age));
                }
                if (v.surgeDensity > 0.001f)
                {
                    v.surgeR = Mathf.Min(v.surgeR, Mathf.Max(pedR * 1.6f, 3f * R));
                    v.surgeH = Mathf.Min(v.surgeH, Mathf.Lerp(0.55f, 0.2f, big) * R);
                    v.surgeDensity *= 0.45f;
                }
                v.precursorDensity *= 0.5f;
                // soil: tan to brown, darker than the old near-white, and shaded by the heap itself
                v.dustAlbedo = new Color(0.34f, 0.27f, 0.20f);
                // the stem is dirt up to where the dust ends: dark brown, lighter as it climbs into condensation
                v.stemAlbedo = Color.Lerp(v.stemAlbedo, new Color(0.25f, 0.20f, 0.16f), 0.8f - 0.3f * SS(0.3f, 1.2f, age));
                v.plumeDensity *= 0.35f;   // the fallout curtain: faint streaks, not a slab
            }

            // ---- stem narrows with height (the updraft contracts) and flares at the foot ----
            if (v.stemDensity > 0.001f)
            {
                v.stemTopR *= Mathf.Lerp(0.85f, 0.65f, big);
                v.stemBaseR *= 1.05f;
                v.stemFlare *= 1.25f;
            }

            // ---- big heads: a wide, flattened lens at the tropopause, with the ice cap on top ----
            if (big > 0.01f)
            {
                float settled = SS(0.25f, 0.7f, age);
                v.squash *= Mathf.Lerp(1f, 0.78f, big * settled);
                v.xzSpread *= Mathf.Lerp(1f, 1.22f, big * settled);
                v.overhang *= Mathf.Lerp(1f, 1.4f, big);
            }
        }
    }
}
