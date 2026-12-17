using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BDNukes
{
    /// <summary>The shot budget of a station: a magazine that refills slowly, so where you put the station and when you fire matter.</summary>
    internal static class NukeDefenceBudget
    {
        /// <summary>Shots in the magazine now: a full magazine at first, then +1 every <paramref name="refillSeconds"/> of game time.</summary>
        public static double Refilled(double shots, double lastUT, double now, double capacity, double refillSeconds)
        {
            if (shots < 0d || lastUT <= 0d) return capacity;
            if (now <= lastUT) return Math.Min(shots, capacity);
            return Math.Min(capacity, shots + (now - lastUT) / Math.Max(60d, refillSeconds));
        }
    }

    /// <summary>
    /// Authorisation prompt. A station set to "ask before firing" does not shoot; it raises a request, drops time warp and waits
    /// for Fire or Hold here. A request that is ignored can fire by itself in the last seconds before impact (deadman).
    /// </summary>
    internal static class NukeDefenceAuth
    {
        internal enum Verdict { Wait, Go, Hold }

        internal sealed class Req
        {
            public string key, station, rockName, world;
            public Guid stationId;
            public Vessel rock;
            public double impactUT, askedUT, heldUT;
            public Verdict verdict = Verdict.Wait;
        }

        internal static readonly Dictionary<string, Req> Open = new Dictionary<string, Req>();

        /// <summary>
        /// Ask for (or collect) the go-ahead to shoot <paramref name="rock"/>. Returns Go exactly once per approval, Wait while the
        /// prompt is open and Hold while it was refused (it asks again after ten game minutes).
        /// </summary>
        public static Verdict Ask(Vessel station, NukeDefence.Rock rock, double autoSeconds)
        {
            string key = station.id + ":" + rock.vessel.id;
            double now = Planetarium.GetUniversalTime();
            if (!Open.TryGetValue(key, out var r))
            {
                r = new Req
                {
                    key = key, station = station.vesselName, stationId = station.id, rock = rock.vessel, rockName = rock.Name,
                    world = rock.threatens != null ? rock.threatens.bodyName : null,
                    impactUT = double.IsNaN(rock.impactIn) ? 0d : now + rock.impactIn, askedUT = now,
                };
                Open[key] = r;
                try { if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true); } catch { }
                ScreenMessages.PostScreenMessage($"O.D.I.N. {station.vesselName} requests authority to fire at {rock.Name}.", 8f, ScreenMessageStyle.UPPER_CENTER);
                Debug.Log($"[BDNukes]: O.D.I.N. {station.vesselName} requests authority to fire at {rock.Name}");
                return Verdict.Wait;
            }
            r.impactUT = double.IsNaN(rock.impactIn) ? 0d : now + rock.impactIn;   // a rock that only became dangerous later gets its real deadline
            r.world = rock.threatens != null ? rock.threatens.bodyName : null;
            if (r.verdict == Verdict.Go) { Open.Remove(key); return Verdict.Go; }
            if (r.verdict == Verdict.Hold)
            {
                if (now - r.heldUT < 600d) return Verdict.Hold;
                // the hold has run out: ask again, properly, and give the player this scan to answer
                r.verdict = Verdict.Wait; r.askedUT = now;
                try { if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true); } catch { }
                ScreenMessages.PostScreenMessage($"O.D.I.N. {station.vesselName} asks again for authority to fire at {rock.Name}.", 8f, ScreenMessageStyle.UPPER_CENTER);
                return Verdict.Wait;
            }
            // deadman: out of time, the station fires on its own authority
            if (autoSeconds > 0d && r.impactUT > 0d && r.impactUT - now <= autoSeconds)
            {
                Open.Remove(key);
                ScreenMessages.PostScreenMessage($"No answer: O.D.I.N. {station.vesselName} fires on {rock.Name} on its own authority.", 8f, ScreenMessageStyle.UPPER_CENTER);
                return Verdict.Go;
            }
            return Verdict.Wait;
        }

        /// <summary>Drop every open request of a station (it stood down, was destroyed or lost its gun).</summary>
        public static void ForgetStation(Vessel station)
        {
            if (station == null) return;
            var gone = new List<string>();
            foreach (var kv in Open) if (kv.Value.stationId == station.id) gone.Add(kv.Key);
            foreach (var k in gone) Open.Remove(k);
        }

        public static void Forget(Vessel rockVessel)
        {
            if (rockVessel == null) return;
            var gone = new List<string>();
            foreach (var kv in Open) if (kv.Value.rock == rockVessel) gone.Add(kv.Key);
            foreach (var k in gone) Open.Remove(k);
        }
    }

    /// <summary>The prompt itself: one small window per open request, top centre.</summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    internal class NukeDefenceAuthWindow : MonoBehaviour
    {
        const int WindowId = 0x4F44494E; // "ODIN"
        Rect rect = new Rect(0f, 80f, 460f, 10f);
        bool placed;
        GUIStyle head, body;

        void Update()
        {
            if (NukeDefenceAuth.Open.Count == 0) return;
            var dead = new List<string>();
            foreach (var kv in NukeDefenceAuth.Open)
            {
                var v = kv.Value.rock;
                if (v == null || v.state == Vessel.State.DEAD || !NukeDefence.IsRock(v) || !StationAlive(kv.Value.stationId)) dead.Add(kv.Key);
            }
            foreach (var k in dead) NukeDefenceAuth.Open.Remove(k);
        }

        static bool StationAlive(Guid id)
        {
            if (FlightGlobals.Vessels == null) return false;
            foreach (var v in FlightGlobals.Vessels) if (v != null && v.id == id) return v.state != Vessel.State.DEAD;
            return false;
        }

        bool AnyVisible()
        {
            double now = Planetarium.GetUniversalTime();
            foreach (var r in NukeDefenceAuth.Open.Values) if (!(r.verdict == NukeDefenceAuth.Verdict.Hold && now - r.heldUT < 600d)) return true;
            return false;
        }

        void OnGUI()
        {
            if (NukeDefenceAuth.Open.Count == 0 || !AnyVisible()) return;
            if (!placed) { rect.x = (Screen.width - rect.width) * 0.5f; placed = true; }
            if (head == null)
            {
                head = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 15, wordWrap = true };
                body = new GUIStyle(GUI.skin.label) { wordWrap = true };
            }
            rect.height = 10f;
            rect = GUILayout.Window(WindowId, rect, DrawWindow, "O.D.I.N. authorisation");
        }

        void DrawWindow(int id)
        {
            double now = Planetarium.GetUniversalTime();
            Vessel decided = null;
            foreach (var r in new List<NukeDefenceAuth.Req>(NukeDefenceAuth.Open.Values))
            {
                if (r.verdict == NukeDefenceAuth.Verdict.Hold && now - r.heldUT < 600d) continue;
                GUILayout.Label($"{r.station} requests authority to destroy {r.rockName}", head);
                string line = r.world != null ? $"On course for {r.world}" : "Not on a collision course";
                if (r.impactUT > 0d) line += $"; impact in {NukeStrikeMath.Duration(Math.Max(0d, r.impactUT - now))}";
                GUILayout.Label(line, body);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Fire")) { r.verdict = NukeDefenceAuth.Verdict.Go; decided = r.rock; }
                if (GUILayout.Button("Hold")) { r.verdict = NukeDefenceAuth.Verdict.Hold; r.heldUT = now; }
                GUILayout.EndHorizontal();
            }
            GUI.DragWindow();
        }
    }

    /// <summary>
    /// Defence drills: a rock on a collision course with a world, with a deadline. Stop it and the Kerbals pay (career); miss it and the
    /// world is hit (it counts into the world-damage ledger). Drills are kept in the save so they survive scene changes.
    /// </summary>
    internal static class NukeDefenceDrill
    {
        internal sealed class Drill
        {
            public Guid rock; public string rockName, body; public double impactUT; public float damageFraction;
            public int size; public bool resolved;
            public bool hasImpact; public double lat, lon;      // where it lands, worked out when it was made (the rock can be gone from the game before that)
        }

        public static readonly List<Drill> Active = new List<Drill>();
        static readonly string[] SizeName = { "small", "medium", "large" };
        static readonly float[] DamageShare = { 0.05f, 0.2f, 0.6f };      // of the yield that wrecks the world
        static readonly double[] Reward = { 20000d, 60000d, 150000d };

        /// <summary>Puts a rock on a straight run at the world, arriving in <paramref name="seconds"/>; returns it (null on failure).</summary>
        public static Vessel Spawn(CelestialBody body, double seconds, int size)
        {
            try
            {
                if (body == null || body.Radius <= 0d || body.referenceBody == null || body == body.referenceBody) return null;
                size = Mathf.Clamp(size, 0, 2);
                double now = Planetarium.GetUniversalTime();
                double R = body.Radius;
                double vinf = 4000d;
                var rng = new System.Random((int)(now * 13d) ^ body.flightGlobalsIndex);
                double lon = rng.NextDouble() * Math.PI * 2d, lat = (rng.NextDouble() - 0.5d) * 1.2d;
                Vector3d u = new Vector3d(Math.Cos(lat) * Math.Cos(lon), Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon));
                Vector3d side = Vector3d.Cross(u, Vector3d.up); if (side.sqrMagnitude < 1e-6) side = Vector3d.right; side.Normalize();
                // the start distance that makes the rock reach the surface in `seconds` (bisection on the real orbit, not an estimate)
                double lo = R * 1.5d, hi = Math.Max(lo * 2d, body.sphereOfInfluence * 0.9d);
                Func<double, Orbit> make = r0 =>
                {
                    double v0 = Math.Sqrt(vinf * vinf + 2d * body.gravParameter / r0);
                    Vector3d dir0 = (-u + side * (0.25d * R / r0)).normalized;       // aimed a quarter radius off the centre: it lands, it does not plunge radially
                    var o = new Orbit(); o.UpdateFromStateVectors((u * r0).xzy, (dir0 * v0).xzy, body, now); return o;
                };
                double r0m = hi;
                for (int it = 0; it < 40; it++)
                {
                    double mid = 0.5d * (lo + hi);
                    double hit = NukeDefence.ContactUT(make(mid), R, now, false);
                    if (double.IsNaN(hit) || hit - now > seconds) hi = mid; else lo = mid;
                    r0m = mid;
                }
                Orbit orb = make(r0m);
                double contact = NukeDefence.ContactUT(orb, R, now, false);
                if (double.IsNaN(contact)) { Debug.LogWarning("[BDNukes]: Drill orbit never reaches the surface."); return null; }
                Vector3d vel0 = Vector3d.zero, pos0 = Vector3d.zero;
                pos0 = orb.getRelativePositionAtUT(now).xzy; vel0 = orb.getOrbitalVelocityAtUT(now).xzy;
                // where it lands: the surface point under the contact position, turned back by the planet's spin until then
                Vector3d hitRel = orb.getRelativePositionAtUT(contact).xzy;
                double impLat = body.GetLatitude(body.position + hitRel), impLon = body.GetLongitude(body.position + hitRel);
                if (body.rotates && body.rotationPeriod > 0d) impLon -= 360d * (contact - now) / body.rotationPeriod;
                impLon = ((impLon + 540d) % 360d) - 180d;
                string name = $"Drill rock {SizeName[size]} {rng.Next(100, 999)}";
                Vessel rock = SpawnRock(name, body, pos0, vel0, now, size);
                if (rock == null) return null;
                double impact = contact;
                Active.Add(new Drill { rock = rock.id, rockName = name, body = body.bodyName, impactUT = impact, damageFraction = DamageShare[size], size = size, hasImpact = true, lat = impLat, lon = impLon });
                ScreenMessages.PostScreenMessage($"Defence drill: {name} is on course for {body.bodyName}, impact in {NukeStrikeMath.Duration(impact - now)}.", 10f, ScreenMessageStyle.UPPER_CENTER);
                Debug.Log($"[BDNukes]: Drill rock {name} on course for {body.bodyName}, impact in {impact - now:0} s");
                return rock;
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't start a defence drill: " + e); return null; }
        }

        /// <summary>The game's own asteroid spawner, with the orbit we want (right part, modules and discovery record).</summary>
        static Vessel SpawnRock(string name, CelestialBody body, Vector3d pos, Vector3d vel, double now, int size)
        {
            var orbit = new Orbit();
            orbit.UpdateFromStateVectors(pos, vel, body, now);
            var cls = size == 0 ? UntrackedObjectClass.A : size == 1 ? UntrackedObjectClass.C : UntrackedObjectClass.E;
            const double lifetime = 30d * 21600d;
            var proto = DiscoverableObjectsUtil.SpawnAsteroid(name, orbit, (uint)UnityEngine.Random.Range(1, int.MaxValue), cls, lifetime, lifetime);
            if (proto == null) { Debug.LogWarning("[BDNukes]: The game did not spawn an asteroid."); return null; }
            Vessel rock = proto.vesselRef ?? FlightGlobals.Vessels.Find(x => x.id == proto.vesselID);
            if (rock == null) Debug.LogWarning("[BDNukes]: The asteroid was created but has no vessel yet.");
            return rock;
        }

        /// <summary>The defence shot it down (called by NukeDefence.Obliterate).</summary>
        public static void Destroyed(Vessel rock)
        {
            if (rock == null) return;
            var d = Active.Find(x => x.rock == rock.id && !x.resolved);
            if (d == null) return;
            d.resolved = true;
            string msg = $"Drill passed: {d.rockName} was stopped before it reached {d.body}.";
            if (HighLogic.CurrentGame != null && HighLogic.CurrentGame.Mode == Game.Modes.CAREER)
            {
                if (Funding.Instance != null) Funding.Instance.AddFunds(Reward[d.size], TransactionReasons.ContractReward);
                if (Reputation.Instance != null) Reputation.Instance.AddReputation(5f * (d.size + 1), TransactionReasons.ContractReward);
                msg += $" Reward: {Reward[d.size]:N0} funds.";
            }
            ScreenMessages.PostScreenMessage(msg, 10f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>Called a few times a second: a rock that reached its time without being shot hits the world.</summary>
        public static void Tick()
        {
            if (Active.Count == 0 || FlightGlobals.Vessels == null) return;
            double now = Planetarium.GetUniversalTime();
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                var d = Active[i];
                Vessel v = FlightGlobals.Vessels.Find(x => x.id == d.rock);
                if (d.resolved) { if (now > d.impactUT + 3600d) Active.RemoveAt(i); continue; }
                bool gone = v == null || v.state == Vessel.State.DEAD;
                if (gone && d.impactUT - now > 90d)
                {
                    // gone well before it arrived, by some other means (a shot from another mod, the player ramming it): counts as stopped
                    d.resolved = true;
                    ScreenMessages.PostScreenMessage($"Drill over: {d.rockName} is gone.", 6f, ScreenMessageStyle.UPPER_CENTER);
                    continue;
                }
                // a rock still on its way, or one that vanished in the last moments (the game removes a packed rock when it meets the air)
                if (!gone && now < d.impactUT) continue;
                d.resolved = true;
                var body = FlightGlobals.Bodies.Find(b => b.bodyName == d.body);
                if (body != null)
                {
                    double th = NukeWorldDamage.Threshold(body);
                    double kt = th > 0d ? th * d.damageFraction : 1000d;
                    double lat, lon; Vector3d relWorld;
                    if (d.hasImpact) { lat = d.lat; lon = d.lon; relWorld = body.GetWorldSurfacePosition(lat, lon, 0d) - body.position; }
                    else
                    {
                        var rel = v.orbit.getRelativePositionAtUT(d.impactUT).xzy; relWorld = rel;
                        lat = body.GetLatitude(body.position + rel); lon = body.GetLongitude(body.position + rel);
                    }
                    try { NukeSpaceFx.Burst(body, relWorld, (float)Math.Min(kt, 1e7), v != null ? NukeDefence.MassTonnes(v) : 50d); } catch { }
                    NukeWorldDamage.Add(body, lat, lon, (float)kt, true);
                    ScreenMessages.PostScreenMessage($"IMPACT: {d.rockName} hit {body.bodyName}. The drill failed, and the world paid for it.", 12f, ScreenMessageStyle.UPPER_CENTER);
                }
                if (v != null) { NukeDefenceAuth.Forget(v); try { v.Die(); } catch { } }
            }
        }
    }

    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    internal class NukeDefenceDrillRunner : MonoBehaviour
    {
        float next;
        void Update()
        {
            if (Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.5f;
            if (HighLogic.LoadedScene == GameScenes.MAINMENU || HighLogic.LoadedScene == GameScenes.LOADING) return;
            try { NukeDefenceDrill.Tick(); } catch (Exception e) { Debug.LogWarning("[BDNukes]: Drill tick failed: " + e.Message); }
        }
    }

    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
    public class NukeDefenceDrillScenario : ScenarioModule
    {
        public override void OnSave(ConfigNode node)
        {
            foreach (var d in NukeDefenceDrill.Active)
            {
                if (d.resolved) continue;
                var n = node.AddNode("DRILL");
                n.AddValue("rock", d.rock.ToString()); n.AddValue("name", d.rockName); n.AddValue("body", d.body);
                n.AddValue("impactUT", d.impactUT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("size", d.size);
                if (d.hasImpact) { n.AddValue("lat", d.lat.ToString("R", CultureInfo.InvariantCulture)); n.AddValue("lon", d.lon.ToString("R", CultureInfo.InvariantCulture)); }
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            NukeDefenceDrill.Active.Clear();
            foreach (ConfigNode n in node.GetNodes("DRILL"))
            {
                try
                {
                    int size = 0; int.TryParse(n.GetValue("size"), out size);
                    size = Mathf.Clamp(size, 0, 2);
                    bool hasLL = double.TryParse(n.GetValue("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out double dlat) & double.TryParse(n.GetValue("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out double dlon);
                    NukeDefenceDrill.Active.Add(new NukeDefenceDrill.Drill
                    {
                        hasImpact = hasLL, lat = dlat, lon = hasLL ? dlon : 0d,
                        rock = new Guid(n.GetValue("rock")), rockName = n.GetValue("name"), body = n.GetValue("body"), size = size,
                        impactUT = double.Parse(n.GetValue("impactUT"), CultureInfo.InvariantCulture),
                        damageFraction = new[] { 0.05f, 0.2f, 0.6f }[size],
                    });
                }
                catch (Exception e) { Debug.LogWarning("[BDNukes]: Bad drill record: " + e.Message); }
            }
        }
    }
}
