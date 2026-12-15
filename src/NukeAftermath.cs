using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// One permanent consequence of a detonation, kept in the save for as long as the save lives. Unlike the
    /// cloud records in NukePersistence (which expire with their cloud), these do not: a crater stays dug, a
    /// winter stays until its endUT, a debris ring stays in orbit until it decays or is cleared.
    /// </summary>
    internal class AftermathRecord
    {
        public string kind;             // "crater", "winter" or "ring"
        public string body;
        public double lat, lon, alt;
        public double ut;
        public float W;
        public double endUT;            // winter only: when the winter ends
        public Guid vesselID;           // ring only: the spawned debris vessel, Guid.Empty until it exists

        static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        public ConfigNode Save()
        {
            var n = new ConfigNode("AFTERMATH");
            n.AddValue("kind", kind);
            n.AddValue("body", body);
            n.AddValue("lat", F(lat)); n.AddValue("lon", F(lon)); n.AddValue("alt", F(alt));
            n.AddValue("ut", F(ut)); n.AddValue("W", F(W));
            if (kind == "winter") n.AddValue("endUT", F(endUT));
            if (kind == "ring" && vesselID != Guid.Empty) n.AddValue("vesselID", vesselID.ToString());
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
            string vid = n.GetValue("vesselID");
            if (!string.IsNullOrEmpty(vid)) Guid.TryParse(vid, out r.vesselID);
            return r;
        }
    }

    /// <summary>
    /// The aftermath: what a detonation leaves behind permanently, when the aftermath setting is on. Saved with
    /// the rest of the game state (NukeCraterScenario), so it survives reloads and scene changes. On load the
    /// records are re-applied: winters resume, debris rings are re-spawned as vessels, craters are already
    /// kept by NukeCraters itself. Nothing here re-runs the blast — only its consequences.
    /// </summary>
    internal static class NukeAftermath
    {
        static readonly List<AftermathRecord> records = new List<AftermathRecord>();
        static float nextSpawnCheck;

        public static double Now => Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0d;

        public static bool Enabled => NukeSettings.Current != null && NukeSettings.Current.aftermath;

        /// <summary>
        /// Called for every detonation while the aftermath setting is on: records the permanent consequences.
        /// A ground burst leaves its crater (NukeCraters keeps the terrain change; the record marks it
        /// permanent), a big burst on a body with an atmosphere starts a winter there, and a burst on an
        /// airless body throws chunks into orbit as a debris ring.
        /// </summary>
        public static void Record(CelestialBody body, Vector3 pos, float W, float delay)
        {
            if (!Enabled || body == null || W <= 0f) return;
            try
            {
                double lat = body.GetLatitude(pos), lon = body.GetLongitude(pos);
                double alt = body.GetAltitude(pos);
                double ut = Now + Mathf.Max(0f, delay);
                bool airless = !body.atmosphere;
                bool ground = alt < 1000d;

                if (ground && !airless)
                {
                    records.Add(new AftermathRecord { kind = "crater", body = body.bodyName, lat = lat, lon = lon, alt = alt, ut = ut, W = W });
                }

                // winter: only on bodies with an atmosphere, and only for the big ones. Length grows with
                // yield but slowly — a 20 Mt winter lasts a few hundred days, not a thousand years.
                if (!airless && W >= 1f)
                {
                    double days = 30d + 90d * System.Math.Log10((double)W + 1d);
                    var w = new AftermathRecord { kind = "winter", body = body.bodyName, lat = lat, lon = lon, alt = alt, ut = ut, W = W, endUT = ut + days * 21600d };
                    // a bigger burst supersedes a smaller winter on the same body rather than adding to it
                    for (int i = records.Count - 1; i >= 0; i--)
                        if (records[i].kind == "winter" && records[i].body == body.bodyName && records[i].W < W) records.RemoveAt(i);
                    records.Add(w);
                }

                // debris ring: chunks thrown into orbit on airless bodies (railgun strikes especially, but any
                // big burst on the Mun or Minmus throws something). One vessel per ring for now; a full ring of
                // chunks is a follow-up.
                if (airless)
                {
                    records.Add(new AftermathRecord { kind = "ring", body = body.bodyName, lat = lat, lon = lon, alt = alt, ut = ut, W = W });
                }

                while (records.Count > 64) records.RemoveAt(0);
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "[BDNukes]: Aftermath recorded on {0}: {1} Mt burst at {2:F1}, {3:F1}.", body.bodyName, W, lat, lon));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BDNukes]: Couldn't record the aftermath: " + e.Message);
            }
        }

        /// <summary>True while a winter is running on the body (the visual hooks read this).</summary>
        public static bool WinterActive(CelestialBody body)
        {
            if (body == null) return false;
            double now = Now;
            foreach (var r in records)
                if (r.kind == "winter" && r.body == body.bodyName && r.endUT > now) return true;
            return false;
        }

        /// <summary>0..1: how far into the winter this is — 1 at the start, fading to 0 as it ends.</summary>
        public static float WinterStrength(CelestialBody body)
        {
            if (body == null) return 0f;
            double now = Now;
            foreach (var r in records)
            {
                if (r.kind != "winter" || r.body != body.bodyName || r.endUT <= now) continue;
                double total = r.endUT - r.ut;
                if (total <= 0d) return 0f;
                return Mathf.Clamp01((float)((r.endUT - now) / total));
            }
            return 0f;
        }

        public static void Load(ConfigNode node)
        {
            records.Clear();
            double now = Now;
            foreach (var cn in node.GetNodes("AFTERMATH"))
            {
                var r = AftermathRecord.Load(cn);
                if (r == null) continue;
                if (r.kind == "winter" && r.endUT <= now) continue;   // the winter has blown over
                records.Add(r);
            }
        }

        public static void Save(ConfigNode node)
        {
            foreach (var r in records) node.AddNode(r.Save());
        }

        /// <summary>Called a few times a second in flight: spawns the debris vessels for rings that don't have one yet.</summary>
        public static void Tick()
        {
            if (Time.unscaledTime < nextSpawnCheck) return;
            nextSpawnCheck = Time.unscaledTime + 2f;
            if (!Enabled) return;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || !FlightGlobals.ready || HighLogic.CurrentGame == null) return;
            foreach (var r in records)
            {
                if (r.kind != "ring" || r.vesselID != Guid.Empty) continue;
                try { SpawnRing(r); }
                catch (System.Exception e) { Debug.LogWarning("[BDNukes]: Couldn't spawn a debris ring: " + e.Message); }
            }
        }

        /// <summary>
        /// Spawns the debris vessel for a ring record: the mod's small RV part in a low circular orbit over the
        /// impact point, at the impact point's latitude. The orbit is worked out from the impact position, so
        /// the chunk starts where the burst threw it from.
        /// </summary>
        static void SpawnRing(AftermathRecord r)
        {
            var body = FlightGlobals.Bodies.Find(b => b != null && b.bodyName == r.body);
            var ap = FindDebrisPart();
            if (body == null || ap == null) return;

            Vector3d surf = body.GetWorldSurfacePosition(r.lat, r.lon, (float)(r.alt + 20000d));
            double radius = (surf - body.position).magnitude;
            // a low, slightly eccentric orbit over the impact latitude
            double inc = r.lat * System.Math.PI / 180d;
            double lan = r.lon + 180d;
            var orbit = new Orbit(inc, 0.05d, radius, lan, 0d, UnityEngine.Random.value * 360d, Now, body);

            uint fid = ShipConstruction.GetUniqueFlightID(HighLogic.CurrentGame.flightState);
            ConfigNode partNode = ProtoVessel.CreatePartNode(ap.name, fid);
            ConfigNode disc = ProtoVessel.CreateDiscoveryNode(DiscoveryLevels.Owned, UntrackedObjectClass.A, double.PositiveInfinity, double.PositiveInfinity);
            ConfigNode vn = ProtoVessel.CreateVesselNode($"BDNukes debris ({r.body})", VesselType.Debris, orbit, 0, new[] { partNode }, disc);
            var pv = HighLogic.CurrentGame.AddVessel(vn);
            r.vesselID = pv.vesselID;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "[BDNukes]: Spawned a debris ring vessel over {0}.", r.body));
        }

        /// <summary>The part used as a debris chunk: the mod's small RV, or any small stock part.</summary>
        static AvailablePart FindDebrisPart()
        {
            foreach (string name in new[] { "bdnukesStarlanceRV", "solidBooster", "landingLeg1" })
            {
                var ap = PartLoader.getPartInfoByName(name);
                if (ap != null) return ap;
            }
            return null;
        }
    }
}