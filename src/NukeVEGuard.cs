using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// Keeps other explosion mods (Volumetric Explosions in particular, which swaps the game's FXMonger explosion
    /// prefabs for its own) away from nuclear detonations. BDNukes draws its own fireball, so when a warhead part dies
    /// the stock/replacement part explosion is skipped, and so is any part explosion inside a fresh nuclear fireball,
    /// where a small fuel-tank blast would only show up as a puff drawn over the nuke's own effect.
    /// Only active when such a mod is installed; without one the game's own behaviour is left exactly as it was.
    /// </summary>
    [HarmonyPatch]
    internal static class NukeVEGuard
    {
        static bool? present;

        static bool OtherFXPresent
        {
            get
            {
                if (present == null)
                    present = AssemblyLoader.loadedAssemblies.Any(a => a.name == "VolumetricExplosions");
                return present.Value;
            }
        }

        static FieldInfo nukeSwitch;
        static bool nukesClaimed;

        /// <summary>
        /// Turns off VolumetricExplosions' own "nukes" switch (Settings.ArmoryNukes) so VE leaves BDArmory's nuclear
        /// FX to BDNukes while it keeps drawing every other explosion. Returns false when VE has no such switch.
        /// </summary>
        internal static bool ClaimNukes()
        {
            try
            {
                FieldInfo f = NukeSwitch();
                if (f == null) return false;
                if ((bool)f.GetValue(null)) { f.SetValue(null, false); nukesClaimed = true; }
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BDNukes]: could not switch off VolumetricExplosions' nukes: " + e.Message);
                return false;
            }
        }

        /// <summary>Gives the nukes back to VE, but only if BDNukes was the one that turned them off.</summary>
        internal static void ReleaseNukes()
        {
            try
            {
                if (!nukesClaimed) return;
                nukesClaimed = false;
                FieldInfo f = NukeSwitch();
                if (f != null) f.SetValue(null, true);
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: could not restore VolumetricExplosions' nukes: " + e.Message); }
        }

        static FieldInfo NukeSwitch()
        {
            if (nukeSwitch != null) return nukeSwitch;
            foreach (var asm in AssemblyLoader.loadedAssemblies)
            {
                if (asm == null || asm.assembly == null || asm.name != "VolumetricExplosions") continue;
                Type t = asm.assembly.GetType("VolumetricExplosions.Settings", false);
                FieldInfo f = t?.GetField("ArmoryNukes", BindingFlags.Public | BindingFlags.Static);
                if (f != null && f.FieldType == typeof(bool)) nukeSwitch = f;
            }
            return nukeSwitch;
        }

        static IEnumerable<MethodBase> TargetMethods() =>
            typeof(FXMonger).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == "Explode");

        static bool Prefix(object[] __args)
        {
            try
            {
                if (!OtherFXPresent || __args == null) return true;
                Part part = null;
                Vector3d? pos = null;
                foreach (object a in __args)
                {
                    if (a is Part p) part = p;
                    else if (a is Vector3d v) pos = v;
                    else if (a is Vector3 v3) pos = v3;
                }
                if (part != null && IsNukePart(part)) return false;
                if (pos == null && part != null && part.transform != null) pos = part.transform.position;
                if (pos != null && InsideFreshFireball(pos.Value)) return false;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BDNukes]: explosion guard: " + e.Message);
            }
            return true;
        }

        internal static bool IsNukePart(Part p)
        {
            if (p.partInfo != null && p.partInfo.name.StartsWith("bdnukes", StringComparison.OrdinalIgnoreCase)) return true;
            for (int m = 0; m < p.Modules.Count; m++)
                if (p.Modules[m] != null && p.Modules[m].moduleName == "BDModuleNuke") return true;
            return false;
        }

        static bool InsideFreshFireball(Vector3d world)
        {
            if (Planetarium.fetch == null || FlightGlobals.Bodies == null) return false;
            double now = Planetarium.GetUniversalTime();
            var recs = NukeAlert.Records;
            for (int i = recs.Count - 1; i >= 0; i--)
            {
                var r = recs[i];
                double age = now - r.ut;
                if (age < -1d || age > 15d) continue;
                CelestialBody b = FlightGlobals.GetBodyByName(r.body);
                if (b == null) continue;
                Vector3d at = r.space && !r.NearGround ? r.WorldPos(b) : b.GetWorldSurfacePosition(r.lat, r.lon, r.alt);
                // a little beyond the fireball's full size (about 70 m * kt^0.4)
                double reach = 1.5d * 70d * Math.Pow(Math.Max(r.W, 0.001f), 0.4d) + 20d;
                if ((at - world).sqrMagnitude < reach * reach) return true;
            }
            return false;
        }
    }
}
