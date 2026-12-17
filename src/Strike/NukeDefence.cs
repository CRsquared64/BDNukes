using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// O.D.I.N. orbital defence: finding the asteroids a station can see, working out which of them threaten a world,
    /// and removing one. Used by the strike planner's asteroid list, by the defence controller part (loaded stations)
    /// and by the background tick below (stations that are out of physics range).
    /// </summary>
    internal static class NukeDefence
    {
        internal sealed class Rock
        {
            public Vessel vessel;
            public Vector3d world;
            public double distance;
            public double massT;
            public bool clear;                  // nothing (a planet, the Sun) between the muzzle and the rock
            public CelestialBody threatens;     // the world it is on course to hit, if any
            public double impactIn = double.NaN;
            public string Name => vessel != null ? vessel.vesselName : "?";
            public string Size => massT < 8d ? "small" : massT < 80d ? "medium" : massT < 800d ? "large" : massT < 8000d ? "huge" : "giant";
        }

        /// <summary>A lone asteroid or comet nucleus: a single-part SpaceObject (a rock with a ship attached is a ship).</summary>
        public static bool IsRock(Vessel v)
        {
            if (v == null || v.vesselType != VesselType.SpaceObject || v.state == Vessel.State.DEAD) return false;
            if (v.loaded) return v.parts != null && v.parts.Count <= 1;
            return v.protoVessel != null && v.protoVessel.protoPartSnapshots != null && v.protoVessel.protoPartSnapshots.Count <= 1;
        }

        public static Vector3d PositionOf(Vessel v)
        {
            if (v.loaded) return v.CoMD;
            return v.mainBody.position + v.orbit.getRelativePositionAtUT(Planetarium.GetUniversalTime()).xzy;
        }

        public static double MassTonnes(Vessel v)
        {
            try
            {
                if (v.loaded) return v.GetTotalMass();
                double m = 0d;
                foreach (var p in v.protoVessel.protoPartSnapshots) m += p.mass;
                return m;
            }
            catch { return 0d; }
        }

        /// <summary>True when no body lies across the straight line between the two points.</summary>
        public static bool Clear(Vector3d a, Vector3d b)
        {
            Vector3d d = b - a;
            double len = d.magnitude;
            if (len < 1d) return true;
            d /= len;
            var bodies = FlightGlobals.Bodies;
            if (bodies == null) return true;
            foreach (var body in bodies)
            {
                if (body == null || body.Radius <= 0d) continue;
                Vector3d ap = body.position - a;
                if (ap.magnitude < body.Radius + 1d) continue;          // the muzzle is on or in this body: ignore it
                double t = Math.Max(0d, Math.Min(len, Vector3d.Dot(ap, d)));
                if ((ap - d * t).magnitude < body.Radius * 0.999d) return false;
            }
            return true;
        }

        /// <summary>The world this rock will hit (periapsis inside the surface or atmosphere on its path), and when.</summary>
        public static bool Threat(Vessel v, out CelestialBody body, out double eta)
        {
            body = null; eta = double.NaN;
            try
            {
                var sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
                double now = Planetarium.GetUniversalTime();
                var o = v.orbit;
                for (int i = 0; i < 6 && o != null; i++, o = o.nextPatch)
                {
                    var rb = o.referenceBody;
                    if (rb == null || rb == sun || rb.Radius <= 0d) continue;
                    double floor = rb.Radius + (rb.atmosphere ? rb.atmosphereDepth : 0d);
                    if (o.PeR < floor && (i > 0 || o.eccentricity < 1d || o.timeToPe > 0d))
                    {
                        body = rb;
                        double from = i == 0 ? now : o.StartUT;
                        double fallback = i == 0 ? Math.Max(0d, o.timeToPe) : Math.Max(0d, o.StartUT - now);
                        double hit = ContactUT(o, floor, from);
                        eta = double.IsNaN(hit) ? fallback : Math.Max(0d, hit - now);
                        return true;
                    }
                    if (o.patchEndTransition != Orbit.PatchTransitionType.ENCOUNTER) break;
                }
            }
            catch { }
            return false;
        }

        /// <summary>The UT at which the orbit first comes down to <paramref name="radius"/> (NaN when it does not within the patch).</summary>
        internal static double ContactUT(Orbit o, double radius, double fromUT, bool useEnd = true)
        {
            try
            {
                double end = !useEnd || double.IsInfinity(o.EndUT) || double.IsNaN(o.EndUT) ? fromUT + 3d * 86400d : Math.Min(o.EndUT, fromUT + 3d * 86400d);
                if (end <= fromUT) return double.NaN;
                const int steps = 600;
                double dt = (end - fromUT) / steps, a = fromUT;
                if (o.getRelativePositionAtUT(a).magnitude <= radius) return a;
                for (int k = 1; k <= steps; k++)
                {
                    double b = fromUT + dt * k;
                    if (o.getRelativePositionAtUT(b).magnitude <= radius)
                    {
                        for (int it = 0; it < 30; it++) { double m = 0.5d * (a + b); if (o.getRelativePositionAtUT(m).magnitude <= radius) b = m; else a = m; }
                        return b;
                    }
                    a = b;
                }
            }
            catch { }
            return double.NaN;
        }

        /// <summary>Rocks already shot at and waiting for their beam to land: another station must not spend a round on them too.</summary>
        internal static readonly HashSet<Guid> Reserved = new HashSet<Guid>();

        /// <summary>The rocks the muzzle can see (line clear), nearest first; threats are flagged.</summary>
        public static List<Rock> Scan(Vector3d muzzle, double maxRange, bool includeBlocked = false)
        {
            var list = new List<Rock>();
            if (FlightGlobals.Vessels == null) return list;
            foreach (var v in FlightGlobals.Vessels)
            {
                if (!IsRock(v)) continue;
                Vector3d p = PositionOf(v);
                double dist = (p - muzzle).magnitude;
                if (dist > maxRange || dist < 1d) continue;
                bool clear = Clear(muzzle, p);
                if (!clear && !includeBlocked) continue;
                var r = new Rock { vessel = v, world = p, distance = dist, massT = MassTonnes(v), clear = clear };
                if (Threat(v, out var b, out double eta)) { r.threatens = b; r.impactIn = eta; }
                list.Add(r);
            }
            list.Sort((x, y) =>
            {
                if ((x.threatens != null) != (y.threatens != null)) return x.threatens != null ? -1 : 1;
                return x.distance.CompareTo(y.distance);
            });
            return list;
        }

        public static string Describe(Rock r)
        {
            string s = $"{r.Name}  {NukeStrikeMath.Distance(r.distance)}  {r.Size} ({r.massT:0.#} t)";
            if (r.threatens != null) s += "  THREAT: hits " + r.threatens.bodyName + (double.IsNaN(r.impactIn) ? "" : " in " + NukeStrikeMath.Duration(r.impactIn));
            return s;
        }

        // ---------------------------------------------------------------------------------------------------

        /// <summary>The rock is blown apart: the effect plays where it was, then the vessel is removed.</summary>
        public static void Obliterate(Vessel rock, float kt = 100f, float effectDelay = 0f)
        {
            if (rock == null || rock.state == Vessel.State.DEAD) return;
            Vector3d pos = PositionOf(rock);
            var body = rock.mainBody;
            string name = rock.vesselName;
            double massT = MassTonnes(rock);
            Vector3d rel = pos - body.position;
            Action burst = () => { try { NukeSpaceFx.Burst(body, rel, kt, massT); } catch (Exception e) { Debug.LogWarning("[BDNukes]: Rock burst effect failed: " + e.Message); } };
            if (effectDelay > 0f) NukeSpaceFx.Later(effectDelay, burst); else burst();
            try
            {
                if (FlightGlobals.fetch != null && FlightGlobals.fetch.VesselTarget != null && ReferenceEquals(FlightGlobals.fetch.VesselTarget.GetVessel(), rock))
                    FlightGlobals.fetch.SetVesselTarget(null);
            }
            catch { }
            try
            {
                rock.Die();
                if (rock.state != Vessel.State.DEAD)
                {
                    rock.state = Vessel.State.DEAD;
                }
                if (FlightGlobals.Vessels != null && FlightGlobals.Vessels.Contains(rock))
                {
                    if (rock.protoVessel != null && HighLogic.CurrentGame != null && HighLogic.CurrentGame.flightState != null)
                        HighLogic.CurrentGame.flightState.protoVessels.Remove(rock.protoVessel);
                    FlightGlobals.Vessels.Remove(rock);
                }
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't remove " + name + ": " + e.Message); }
            Reserved.Remove(rock.id);
            NukeDefenceDrill.Destroyed(rock);
            NukeDefenceAuth.Forget(rock);
            Debug.Log("[BDNukes]: Orbital defence destroyed " + name + " (" + kt.ToString("0.#", CultureInfo.InvariantCulture) + " kt).");
        }
    }

    /// <summary>
    /// Stations that are out of physics range cannot run their own part modules, so a slow tick walks every unloaded
    /// vessel carrying an armed controller and lets it shoot whatever threatens a world, writing the recharge back into
    /// the saved module so the shot spacing survives a scene change.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    internal class NukeDefenceBackground : MonoBehaviour
    {
        float next;

        void Update()
        {
            if (HighLogic.LoadedScene == GameScenes.MAINMENU || HighLogic.LoadedScene == GameScenes.LOADING) return;
            if (Time.realtimeSinceStartup < next || FlightGlobals.Vessels == null) return;
            next = Time.realtimeSinceStartup + 2f;
            if (!NukeSettings.Current.enabled) return;
            double now = Planetarium.GetUniversalTime();
            foreach (var v in new List<Vessel>(FlightGlobals.Vessels))
            {
                if (v == null || v.state == Vessel.State.DEAD) continue;
                if (v.loaded)
                {
                    // a loaded station runs its own module, except while it is packed (on-rails warp): then the live module is driven from here
                    if (!v.packed) continue;
                    foreach (var p in v.parts)
                        foreach (var m in p.Modules.GetModules<ModuleNukeDefenceController>())
                        {
                            try { Tick(v, new LiveFields(m), HasLiveGun(v), now); } catch (Exception e) { Debug.LogWarning("[BDNukes]: Background defence failed: " + e.Message); }
                        }
                    continue;
                }
                if (v.protoVessel == null) continue;
                foreach (var ps in v.protoVessel.protoPartSnapshots)
                    foreach (var pm in ps.modules)
                    {
                        if (pm.moduleName != "ModuleNukeDefenceController") continue;
                        try { Tick(v, new ProtoFields(pm.moduleValues), HasSavedGun(v), now); } catch (Exception e) { Debug.LogWarning("[BDNukes]: Background defence failed: " + e.Message); }
                    }
            }
        }

        /// <summary>The module values of a station, whether they live in a saved snapshot or in a loaded (packed) part.</summary>
        interface IFields { string Get(string name); void Set(string name, string value); }
        sealed class ProtoFields : IFields
        {
            readonly ConfigNode n; public ProtoFields(ConfigNode node) { n = node; }
            public string Get(string name) => n.GetValue(name);
            public void Set(string name, string value) { n.SetValue(name, value, true); }
        }
        sealed class LiveFields : IFields
        {
            readonly PartModule m; public LiveFields(PartModule module) { m = module; }
            public string Get(string name) { var f = m.GetType().GetField(name); return f == null ? null : Convert.ToString(f.GetValue(m), CultureInfo.InvariantCulture); }
            public void Set(string name, string value)
            {
                var f = m.GetType().GetField(name); if (f == null) return;
                f.SetValue(m, Convert.ChangeType(value, f.FieldType, CultureInfo.InvariantCulture));
            }
        }

        static bool HasLiveGun(Vessel v)
        {
            double now = Planetarium.GetUniversalTime();
            foreach (var p in v.parts) foreach (var g in p.Modules.GetModules<ModuleNukeRailgun>()) if (now >= g.readyAtUT) return true;
            return false;
        }

        static bool HasSavedGun(Vessel v)
        {
            double now = Planetarium.GetUniversalTime();
            foreach (var ps in v.protoVessel.protoPartSnapshots)
                foreach (var pm in ps.modules)
                {
                    if (pm.moduleName != "ModuleNukeRailgun") continue;
                    double ready = double.TryParse(pm.moduleValues.GetValue("readyAtUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : -1d;
                    if (now >= ready) return true;
                }
            return false;
        }

        /// <summary>The gun that fires from the background: its recharge is written back so a loaded gun does not fire twice.</summary>
        static void SpendGun(Vessel v, double until)
        {
            if (v.loaded) { foreach (var p in v.parts) foreach (var g in p.Modules.GetModules<ModuleNukeRailgun>()) if (Planetarium.GetUniversalTime() >= g.readyAtUT) { g.readyAtUT = until; return; } return; }
            foreach (var ps in v.protoVessel.protoPartSnapshots)
                foreach (var pm in ps.modules)
                {
                    if (pm.moduleName != "ModuleNukeRailgun") continue;
                    double ready = double.TryParse(pm.moduleValues.GetValue("readyAtUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : -1d;
                    if (Planetarium.GetUniversalTime() >= ready) { pm.moduleValues.SetValue("readyAtUT", until.ToString("R", CultureInfo.InvariantCulture), true); return; }
                }
        }

        static void Tick(Vessel station, IFields n, bool hasGun, double now)
        {
            if (!hasGun) return;                         // no railgun that can fire: nothing to shoot with
            if (!(bool.TryParse(n.Get("armed"), out bool armed) && armed)) return;
            if (!(station.situation == Vessel.Situations.ORBITING || station.situation == Vessel.Situations.SUB_ORBITAL || station.situation == Vessel.Situations.ESCAPING)) return;
            double.TryParse(n.Get("nextShotUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double nextShot);
            if (now < nextShot) return;
            double cap = double.TryParse(n.Get("magazine"), NumberStyles.Float, CultureInfo.InvariantCulture, out double mg) ? mg : 6d;
            double refill = double.TryParse(n.Get("shotRefill"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sr) ? sr : 3600d;
            double left0 = double.TryParse(n.Get("shotsLeft"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sl) ? sl : -1d;
            double lastBudget = double.TryParse(n.Get("budgetUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bu0) ? bu0 : 0d;
            double left = NukeDefenceBudget.Refilled(left0, lastBudget, now, cap, refill);
            if (left < 1d) return;
            bool ask = bool.TryParse(n.Get("authorise"), out bool au) && au;
            double autoSec = double.TryParse(n.Get("authoriseAuto"), NumberStyles.Float, CultureInfo.InvariantCulture, out double asx) ? asx : 120d;
            bool threatsOnly = !bool.TryParse(n.Get("threatsOnly"), out bool t) || t;
            double range = double.TryParse(n.Get("rangeKm"), NumberStyles.Float, CultureInfo.InvariantCulture, out double km) ? km * 1000d : 2e9;
            float yield = float.TryParse(n.Get("yieldKt"), NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ? y : 100f;
            float recharge = float.TryParse(n.Get("rechargeTime"), NumberStyles.Float, CultureInfo.InvariantCulture, out float rt) ? rt : 20f;
            if (station.mainBody == null || station.orbit == null) return;
            Vector3d muzzle = NukeDefence.PositionOf(station);
            foreach (var rock in NukeDefence.Scan(muzzle, range))
            {
                if (threatsOnly && rock.threatens == null) continue;
                if (ask && NukeDefenceAuth.Ask(station, rock, autoSec) != NukeDefenceAuth.Verdict.Go) continue;
                if (NukeDefence.Reserved.Contains(rock.vessel.id)) continue;      // another station's beam is already on its way to it
                NukeDefence.Reserved.Add(rock.vessel.id);
                n.Set("shotsLeft", (left - 1d).ToString("R", CultureInfo.InvariantCulture));
                n.Set("budgetUT", now.ToString("R", CultureInfo.InvariantCulture));
                n.Set("nextShotUT", (now + recharge).ToString("R", CultureInfo.InvariantCulture));
                SpendGun(station, now + recharge);
                NukeSpaceFx.BeamShot(station.mainBody, muzzle - station.mainBody.position, rock.world - station.mainBody.position, 2.5);
                string msg = $"O.D.I.N. {station.vesselName}: destroyed {rock.Name} ({NukeStrikeMath.Distance(rock.distance)} away)" +
                             (rock.threatens != null ? $", which was heading for {rock.threatens.bodyName}" : "");
                var victim = rock.vessel;
                NukeDefence.Obliterate(victim, yield, 2.5f);   // the rock is gone now (a save or scene change cannot lose the kill); only the flash waits for the beam
                ScreenMessages.PostScreenMessage(msg, 8f, ScreenMessageStyle.UPPER_CENTER);
                break;
            }
        }
    }
}
