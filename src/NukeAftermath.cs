using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BDNukes
{
    // endUT == 0 denotes a permanent record. Legacy timed winters still expire.
    internal class AftermathRecord
    {
        public string kind;
        public bool started; // scene-local wave instance
        public string body;
        public double lat, lon, alt;
        public double ut;
        public float W;
        public double endUT;

        static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        public ConfigNode Save()
        {
            var n = new ConfigNode("AFTERMATH");
            n.AddValue("kind", kind);
            n.AddValue("body", body);
            n.AddValue("lat", F(lat)); n.AddValue("lon", F(lon)); n.AddValue("alt", F(alt));
            n.AddValue("ut", F(ut)); n.AddValue("W", F(W));
            if (endUT > 0) n.AddValue("endUT", F(endUT));
            return n;
        }

        public static AftermathRecord Load(ConfigNode n)
        {
            var r = new AftermathRecord();
            r.kind = n.GetValue("kind");
            r.body = n.GetValue("body");
            if (string.IsNullOrEmpty(r.kind) || string.IsNullOrEmpty(r.body)) return null;
            n.TryGetValue("lat", ref r.lat); n.TryGetValue("lon", ref r.lon); n.TryGetValue("alt", ref r.alt);
            n.TryGetValue("ut", ref r.ut); n.TryGetValue("W", ref r.W);
            n.TryGetValue("endUT", ref r.endUT);
            return r;
        }
    }

    internal static class NukeAftermath
    {
        internal static AftermathOptions Options = new AftermathOptions();
        internal static readonly List<AftermathRecord> Records = new List<AftermathRecord>();
        public static bool Enabled => Options.chosen && Options.enabled;
        public static double Now => Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0d;
        static float nextTick;

        public static void Record(CelestialBody body, Vector3 pos, float W, float delay)
        {
            if (!Enabled || body == null || !(W > 0) || float.IsInfinity(W)) return;
            try
            {
                double lat = body.GetLatitude(pos), lon = body.GetLongitude(pos), alt = body.GetAltitude(pos);
                double ut = Now + Mathf.Max(0, delay);
                AftermathRecord Event(string kind, double duration = 0) => new AftermathRecord
                {
                    kind = kind, body = body.bodyName, lat = lat, lon = lon, alt = alt, W = W,
                    ut = ut, endUT = duration > 0 ? ut + duration : 0
                };
                if (Options.asteroids && W >= 1000)
                {
                    var impact = Event("asteroid", 5);
                    if (delay <= 0 && HighLogic.LoadedSceneIsFlight && FlightGlobals.ready) BreakAsteroids(impact);
                    else Records.Add(impact);
                }
                if (body.pqsController == null || alt > Math.Max(body.atmosphereDepth, 30000)) return;
                double ground = body.TerrainAltitude(lat, lon, true);
                bool sea = body.ocean && ground < 0;
                double agl = Math.Max(0, alt - (sea ? 0 : ground));
                if (sea && Options.waves && agl < 12 * 70 * Mathf.Pow(W, .4f) * NukeSettings.Current.sizeScale) Records.Add(Event("sea", 900));
                if (body.atmosphere && alt < body.atmosphereDepth && Options.weather)
                {
                    if (AftermathClimate.Winter(true, sea, agl, body.atmosphereDepth, W))
                        Records.Add(Event("winter"));
                    if (!sea && W >= 10 && agl < 12000) Records.Add(Event("residue", 21600));
                }
                if (!body.atmosphere && Options.ejecta && W >= 1000 && agl < 2000)
                    Records.Add(Event("ring"));
                LimitTransients();
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Aftermath event failed: " + e); }
        }

        static void LimitTransients()
        {
            int count = 0;
            for (int i = Records.Count - 1; i >= 0; --i)
                if ((Records[i].kind == "residue" || Records[i].kind == "sea") && ++count > 32)
                    Records.RemoveAt(i);
        }

        public static bool WinterActive(CelestialBody body) => WinterStrength(body) > 0;
        public static float WinterStrength(CelestialBody body)
        {
            if (!Enabled || !Options.weather || body == null) return 0;
            double now = Now;
            double soot = 0;
            foreach (var r in Records)
                if (r.kind == "winter" && r.body == body.bodyName && (r.endUT == 0 || now < r.endUT))
                    soot += AftermathClimate.Soot(r.W) * AftermathClimate.Onset(now - r.ut);
            return AftermathClimate.Severity(soot);
        }

        public static void Load(ConfigNode node)
        {
            Options = new AftermathOptions();
            Options.Load(node.GetNode("AFTERMATH_OPTIONS"));
            Records.Clear();
            nextTick = 0;
            foreach (var cn in node.GetNodes("AFTERMATH"))
            {
                var r = AftermathRecord.Load(cn);
                if (r == null || !(r.W > 0) || r.kind == "crater") continue;
                Records.Add(r);
            }
            LimitTransients();
        }

        public static void Save(ConfigNode node)
        {
            Options.Save(node);
            foreach (var r in Records) node.AddNode(r.Save());
        }

        public static void Tick()
        {
            if (Time.unscaledTime < nextTick || !HighLogic.LoadedSceneIsFlight || !FlightGlobals.ready) return;
            nextTick = Time.unscaledTime + 0.25f;
            double now = Now;
            for (int i = Records.Count - 1; i >= 0; --i)
            {
                var r = Records[i];
                if (r.kind == "sea" && (!Enabled || !Options.waves)) r.started = false;
                if (now < r.ut) continue;
                if (r.endUT > 0 && now >= r.endUT) { Records.RemoveAt(i); continue; }
                if (r.kind == "asteroid")
                {
                    Records.RemoveAt(i);
                    if (Enabled && Options.asteroids) BreakAsteroids(r);
                }
                else if (r.kind == "sea" && Enabled && Options.waves && FlightGlobals.currentMainBody?.bodyName == r.body && !r.started)
                {
                    if (NukeWaterWaves.AtCapacity) continue;
                    r.started = true;
                    NukeWaterWaves.Spawn(FlightGlobals.currentMainBody, r.lat, r.lon, r.alt, r.W,
                        70 * Mathf.Pow(r.W, .4f) * NukeSettings.Current.sizeScale, 340, r.ut, 0, true);
                }
                else if ((r.kind == "ring" || r.kind == "winter") && r.endUT == 0)
                {
                    // One established ring per body (the largest), and one established winter per body whose soot is the
                    // sum of every settled burst. Bursts still building their storm stay separate so their onset is kept.
                    if (now - r.ut < AftermathClimate.Settled) continue;
                    for (int j = 0; j < i; ++j)
                    {
                        var old = Records[j];
                        if (old.body != r.body || old.kind != r.kind || old.endUT != 0 || now - old.ut < AftermathClimate.Settled) continue;
                        old.W = r.kind == "winter"
                            ? AftermathClimate.SootToKt(AftermathClimate.Soot(old.W) + AftermathClimate.Soot(r.W))
                            : Mathf.Max(old.W, r.W);
                        old.ut = Math.Min(old.ut, r.ut);
                        Records.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        static void BreakAsteroids(AftermathRecord r)
        {
            var body = FlightGlobals.GetBodyByName(r.body);
            if (body == null) return;
            Vector3d center = body.GetWorldSurfacePosition(r.lat, r.lon, r.alt);
            double range = Math.Min(2500, 250 * Math.Sqrt(r.W / 1000d));
            var vessels = FlightGlobals.Vessels;
            for (int i = vessels.Count - 1; i >= 0; --i)
            {
                var v = vessels[i];
                if (v == null || v == FlightGlobals.ActiveVessel || v.mainBody != body ||
                    v.vesselType != VesselType.SpaceObject || (v.GetWorldPos3D() - center).sqrMagnitude > range * range) continue;
                // Never remove a captured rock with attached parts, a comet or a renamed ship.
                if (v.loaded)
                {
                    if (v.parts.Count != 1 || v.parts[0].partInfo.name != "PotatoRoid" || v.parts[0].FindModuleImplementing<ModuleAsteroid>() == null) continue;
                }
                else
                {
                    var parts = v.protoVessel?.protoPartSnapshots;
                    if (parts == null || parts.Count != 1 || parts[0].partName != "PotatoRoid") continue;
                }
                if (v.GetVesselCrew().Count != 0) continue;
                Debug.Log("[BDNukes]: Asteroid fragmented " + v.id);
                v.Die();
            }
        }
    }
}
