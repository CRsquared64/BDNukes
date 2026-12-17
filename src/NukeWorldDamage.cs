using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BDNukes
{
    /// <summary>One ground zero on a world.</summary>
    internal sealed class NukeScar
    {
        public double lat, lon;
        public float kt;
    }

    /// <summary>What a world has been through: every ground burst adds up.</summary>
    internal sealed class NukeWorldRecord
    {
        public string body;
        public double kt;                 // total yield that has hit it
        public double lastUT, shatterUT, healUT;
        public bool shattered;
        public float stripped;            // 0..1 of the atmosphere gone
        public int seed;
        public int paidStage;             // worst stage already charged against the player's reputation (career consequences)
        public readonly List<NukeScar> scars = new List<NukeScar>();
    }

    /// <summary>
    /// World-scale consequences (setting worldDamage). Blasts on a world add up in a ledger kept in the save, and the
    /// world passes through stages as its total reaches a share of the yield it takes to wreck it (a gameplay
    /// figure scaled from its mass, not the true unbinding energy, which no weapon in the game comes near):
    ///   1 scarred   (2%)   char and ejecta blankets round every ground zero, visible from space
    ///   2 fractured (10%)  magma cracks run out of every ground zero, glowing, across the surface
    ///   3 molten    (35%)  a world-wide crack network and magma pools; the atmosphere is stripped as it goes on
    ///   4 shattered (100%) a moon only: it is gone, and its debris spreads into a ring round its planet
    /// Planets stop at stage 3.
    /// </summary>
    internal static class NukeWorldDamage
    {
        public const double ReferenceKt = 2e8;        // kt (200 Gt) to shatter the Mun
        const double RefBinding = 4.76e36;            // M^2/R of the Mun, kg^2/m: the scale the thresholds hang on
        static readonly double[] StageAt = { 0.0, 0.02, 0.10, 0.35, 1.0 };

        static readonly Dictionary<string, NukeWorldRecord> records = new Dictionary<string, NukeWorldRecord>();
        static readonly Dictionary<string, FloatCurve> originalPressure = new Dictionary<string, FloatCurve>();

        public static IEnumerable<NukeWorldRecord> All => records.Values;
        public static bool TryGet(string body, out NukeWorldRecord r) => records.TryGetValue(body, out r);

        /// <summary>Yield (kt) that wrecks the body; 0 for one that can't be damaged (the sun, gas giants).</summary>
        public static double Threshold(CelestialBody b)
        {
            if (b == null || b.Radius <= 0d || b.pqsController == null || b.referenceBody == null || b == b.referenceBody) return 0d;
            double bind = b.Mass * b.Mass / b.Radius;
            double ratio = bind / RefBinding;
            return ReferenceKt * Math.Sqrt(ratio) * NukeSettings.Current.worldKillScale;
        }

        /// <summary>Only moons shatter: the parent must be a planet, not the star (the Sun's own parent is itself, not null).</summary>
        public static bool CanShatter(CelestialBody b)
        {
            if (b == null || b.referenceBody == null || b.referenceBody == b) return false;
            var star = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            return b.referenceBody != star && b.referenceBody.referenceBody != null && b.referenceBody.referenceBody != b.referenceBody;
        }

        public static int Stage(CelestialBody b)
        {
            if (b == null || !records.TryGetValue(b.bodyName, out var r)) return 0;
            return StageOf(b, r);
        }

        static int StageOf(CelestialBody b, NukeWorldRecord r)
        {
            double t = Threshold(b);
            if (t <= 0d) return 0;
            if (r.shattered && CanShatter(b)) return 4;
            double f = r.kt / t;
            int st = 0;
            for (int i = 1; i < StageAt.Length; i++) if (f >= StageAt[i]) st = i;
            if (st == 4 && !CanShatter(b)) st = 3;
            return st;
        }

        /// <summary>
        /// A world slowly recovers: the recorded damage halves every worldHealDays, so a single enormous blast, or a great
        /// many in a short time, wrecks a world, but a long war of small ones does not. Returns true if the stage dropped.
        /// </summary>
        public static bool Heal(CelestialBody body, NukeWorldRecord r)
        {
            if (r == null || r.shattered) return false;
            double now = Planetarium.GetUniversalTime();
            if (r.healUT <= 0d) { r.healUT = now; return false; }
            double dt = now - r.healUT;
            if (dt < 600d) return false;                                   // work in ten-minute steps
            r.healUT = now;
            double days = Math.Max(0.5d, NukeSettings.Current.worldHealDays);
            double k = Math.Pow(0.5d, dt / (days * 21600d));
            int before = body != null ? StageOf(body, r) : 0;
            r.kt *= k;
            double th = body != null ? Threshold(body) : 0d;
            for (int i = r.scars.Count - 1; i >= 0; i--)
            {
                r.scars[i].kt = (float)(r.scars[i].kt * k);
                if (th > 0d && r.scars[i].kt < 0.002d * th) r.scars.RemoveAt(i);
            }
            if (r.kt < 1e-3d * Math.Max(th, 1d)) { r.kt = 0d; r.scars.Clear(); }
            return body != null && StageOf(body, r) != before;
        }

        public static double Fraction(CelestialBody b) =>
            b != null && records.TryGetValue(b.bodyName, out var r) && Threshold(b) > 0d ? r.kt / Threshold(b) : 0d;

        /// <summary>A burst of W kt at lat/lon on the body. `ground` is false for a high airburst (it only counts a little).</summary>
        public static void Add(CelestialBody body, double lat, double lon, float W, bool ground = true)
        {
            var s = NukeSettings.Current;
            if (!s.worldDamage || body == null || W <= 0f) return;
            double th = Threshold(body);
            if (th <= 0d) return;
            if (W >= 1e5f) NukeFrameBudget.Mark($"world damage {body.bodyName} {W:0} kt");
            if (!records.TryGetValue(body.bodyName, out var r))
                records[body.bodyName] = r = new NukeWorldRecord { body = body.bodyName, seed = UnityEngine.Random.Range(1, int.MaxValue) };
            if (r.shattered) return;
            Heal(body, r);
            int before = StageOf(body, r);
            double add = ground ? W : 0.15 * W;
            r.kt += add;
            r.lastUT = Planetarium.GetUniversalTime();
            r.healUT = r.lastUT;
            // blasts within a few degrees of an earlier one merge into one ground zero
            NukeScar near = null;
            foreach (var sc in r.scars)
            {
                double dl = Math.Abs(sc.lat - lat), dn = Math.Abs(sc.lon - lon);
                if (dn > 180d) dn = 360d - dn;
                if (dl < 1.5d && dn < 1.5d / Math.Max(0.2d, Math.Cos(lat * Math.PI / 180d))) { near = sc; break; }
            }
            if (near != null) near.kt += (float)add;
            else r.scars.Add(new NukeScar { lat = lat, lon = lon, kt = (float)add });
            while (r.scars.Count > 24)
            {
                int weakest = 0;
                for (int i = 1; i < r.scars.Count; i++) if (r.scars[i].kt < r.scars[weakest].kt) weakest = i;
                r.scars.RemoveAt(weakest);
            }
            int after = StageOf(body, r);
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "[BDNukes]: {0}: world damage {1:0.##}% of the {2:0.#} Gt it takes (stage {3}).",
                body.bodyName, 100d * r.kt / th, th / 1e6, after));
            NukeWorldVisuals.Invalidate(body.bodyName);
            if (after > before) OnStage(body, r, after);
            SyncRuins(body, r);
            ApplyAtmosphere(body, r);
        }

        // ------------------------------------------------------------------------------------------------------
        // The ground: voxel-style quarrying round every ground zero
        // ------------------------------------------------------------------------------------------------------

        static int RuinSeed(NukeWorldRecord r, int a, int b)
        {
            unchecked { return Math.Abs(r.seed * 31 + a * 7919 + b * 104729 + 1) | 1; }
        }

        /// <summary>Plans the world's ruin zones from its scars and stage, and hands them to the terrain (craters) system.</summary>
        public static void SyncRuins(CelestialBody body, NukeWorldRecord r)
        {
            if (body == null || body.pqsController == null) return;
            int stage = StageOf(body, r);
            var want = new List<NukeCrater>();
            double th = Threshold(body);
            if (stage >= 1 && th > 0d && !r.shattered)
            {
                float cell = (float)Math.Max(120d, Math.Min(1800d, 2.8d * NukeCraters.VertexSpacing(body.pqsController)));
                var scars = new List<NukeScar>(r.scars);
                scars.Sort((a, b) => b.kt.CompareTo(a.kt));
                var rng = new System.Random(r.seed ^ 0x5bd1e995);
                int woundBudget = 40;
                for (int i = 0; i < scars.Count && i < 16; i++)
                {
                    var sc = scars[i];
                    double fr = Math.Min(1d, sc.kt / th);
                    double ag = Math.Min(0.55d, 0.05d + 0.45d * Math.Sqrt(fr) * (stage >= 3 ? 1.4d : 1d));
                    float radius = (float)(ag * body.Radius);
                    if (radius < 3f * cell) continue;
                    float depth = (float)Math.Min(radius * (stage >= 3 ? 0.02d : stage == 2 ? 0.01d : 0.005d), stage >= 3 ? 1800d : stage == 2 ? 900d : 400d);
                    want.Add(new NukeCrater
                    {
                        lat = sc.lat, lon = sc.lon, radius = radius, depth = depth, rim = 0.25f * depth, yield = sc.kt, ruin = true, cell = cell,
                        seed = RuinSeed(r, i, (int)(sc.lat * 10d) * 3600 + (int)(sc.lon * 10d)),
                    });
                    if (stage >= 3)
                        for (int k = 0; k < 3 && woundBudget > 0; k++, woundBudget--)
                        {
                            double az = rng.NextDouble() * 2d * Math.PI, dist = (0.25d + 0.9d * rng.NextDouble()) * radius / body.Radius;
                            double la = sc.lat + dist * Math.Cos(az) * 180d / Math.PI;
                            double lo = sc.lon + dist * Math.Sin(az) * 180d / Math.PI / Math.Max(0.2d, Math.Cos(sc.lat * Math.PI / 180d));
                            la = Math.Max(-89d, Math.Min(89d, la));
                            float wr = radius * (0.12f + 0.18f * (float)rng.NextDouble());
                            if (wr < 3f * cell) continue;
                            want.Add(new NukeCrater
                            {
                                lat = la, lon = lo, radius = wr, depth = Math.Min(wr * 0.12f, 1200f), rim = 0.1f * wr, yield = sc.kt * 0.1f, ruin = true, cell = cell,
                                seed = RuinSeed(r, 100 + i * 3 + k, (int)(la * 10d) * 3600 + (int)(lo * 10d)),
                            });
                        }
                }
            }
            NukeCraters.SyncRuins(body, want, 0.4f);
        }

        static void OnStage(CelestialBody body, NukeWorldRecord r, int stage)
        {
            string name = body.bodyName.ToUpperInvariant();
            switch (stage)
            {
                case 1: Say(name + ": the crust is scarred, ejecta blankets from the blasts are visible from space"); break;
                case 2: Say(name + ": the crust is fractured, magma wells up through the cracks"); break;
                case 3:
                    Say(name + ": the world is molten" + (body.atmosphere ? "; its atmosphere is being blown away" : ""));
                    break;
                case 4: Shatter(body, r); break;
            }
        }

        static void Say(string t) { ScreenMessages.PostScreenMessage(t, 8f, ScreenMessageStyle.UPPER_CENTER); }

        // ------------------------------------------------------------------------------------------------------
        // Atmosphere
        // ------------------------------------------------------------------------------------------------------

        /// <summary>From the molten stage on, the atmosphere thins with the damage: all gone at the shattering point.</summary>
        public static void ApplyAtmosphere(CelestialBody body, NukeWorldRecord r)
        {
            if (body == null || !body.atmosphere && r.stripped <= 0f) return;
            double th = Threshold(body);
            if (th <= 0d) return;
            double f = r.kt / th;
            float strip = Mathf.Clamp01((float)((f - StageAt[3]) / (1d - StageAt[3])));
            if (r.shattered) strip = 1f;
            if (Mathf.Abs(strip - r.stripped) < 0.005f && strip < 1f && !(strip > 0f && !originalPressure.ContainsKey(body.bodyName))) return;
            r.stripped = Mathf.Max(r.stripped, strip);
            SetStripped(body, r.stripped);
        }

        static void SetStripped(CelestialBody body, float strip)
        {
            try
            {
                if (!originalPressure.ContainsKey(body.bodyName) && body.atmospherePressureCurve != null)
                    originalPressure[body.bodyName] = body.atmospherePressureCurve;
                float keep = Mathf.Clamp01(1f - strip);
                if (originalPressure.TryGetValue(body.bodyName, out var orig) && orig != null)
                {
                    var nc = new FloatCurve();
                    foreach (var k in orig.Curve.keys)
                        nc.Add(k.time, k.value * keep, k.inTangent * keep, k.outTangent * keep);
                    body.atmospherePressureCurve = nc;
                }
                if (keep < 0.02f)
                {
                    body.atmosphere = false;
                    body.atmosphereContainsOxygen = false;
                    if (body.afg != null) body.afg.gameObject.SetActive(false);
                }
                Debug.Log("[BDNukes]: " + body.bodyName + ": atmosphere " + (keep * 100f).ToString("0") + "% left.");
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't strip " + body.bodyName + "'s atmosphere: " + e.Message); }
        }

        // ------------------------------------------------------------------------------------------------------
        // Shattering
        // ------------------------------------------------------------------------------------------------------

        static void Shatter(CelestialBody body, NukeWorldRecord r)
        {
            r.shattered = true;
            r.shatterUT = Planetarium.GetUniversalTime();
            Say(body.bodyName.ToUpperInvariant() + " HAS BEEN DESTROYED. Watch it come apart; its debris will settle into a ring round " + body.referenceBody.bodyName + ".");
            Debug.Log("[BDNukes]: " + body.bodyName + " shattered; ring forming round " + body.referenceBody.bodyName + ".");
            ApplyShattered(body, r, true);
        }

        /// <summary>The world is gone: no surface, no sphere of influence, no vessels on it; a ring in its place. Re-applied on every load.</summary>
        sealed class BodyBackup { public double soi, hill; public bool solid, atmo; }
        static readonly Dictionary<string, BodyBackup> originalBody = new Dictionary<string, BodyBackup>();

        public static void ApplyShattered(CelestialBody body, NukeWorldRecord r, bool kill)
        {
            try
            {
                if (kill && HighLogic.LoadedSceneIsFlight)
                {
                    foreach (var v in new List<Vessel>(FlightGlobals.Vessels))
                        if (v != null && v.mainBody == body && (v.LandedOrSplashed || v.altitude < body.Radius))
                            try { if (v.loaded) v.Die(); else v.state = Vessel.State.DEAD; } catch { }
                }
                if (!kill) NukeMoonDebris.SetBodyVisible(body, false);     // a fresh breakup hides it itself, after the fuse
                if (body.pqsController != null && body.pqsController.gameObject != null) body.pqsController.gameObject.SetActive(false);
                if (body.afg != null) body.afg.gameObject.SetActive(false);
                if (!originalBody.ContainsKey(body.bodyName))
                    originalBody[body.bodyName] = new BodyBackup { soi = body.sphereOfInfluence, hill = body.hillSphere, solid = body.hasSolidSurface, atmo = body.atmosphere };
                body.hasSolidSurface = false;
                body.atmosphere = false;
                body.sphereOfInfluence = Math.Min(body.sphereOfInfluence, body.Radius * 0.05);
                body.hillSphere = Math.Min(body.hillSphere, body.Radius * 0.05);
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't remove " + body.bodyName + ": " + e.Message); }
        }

        // ------------------------------------------------------------------------------------------------------
        // Window and test tools
        // ------------------------------------------------------------------------------------------------------

        static readonly string[] StageNames = { "intact", "scarred", "fractured", "molten", "shattered" };

        public static string Status(CelestialBody b)
        {
            if (b == null) return "No world in this scene.";
            double th = Threshold(b);
            if (th <= 0d) return b.bodyName + " can't be damaged.";
            NukeWorldRecord r;
            records.TryGetValue(b.bodyName, out r);
            double kt = r != null ? r.kt : 0d;
            int st = r != null ? StageOf(b, r) : 0;
            return string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.##}% of the {2:0.#} Gt it takes - {3}{4}", b.bodyName, 100d * kt / th, th / 1e6,
                StageNames[st], r != null && r.stripped > 0f ? ", " + (100f * r.stripped).ToString("0") + "% of the air gone" : "");
        }

        /// <summary>Adds a share of the yield that wrecks the world (as a blast at the active vessel's spot, or the equator).</summary>
        public static void TestAdd(CelestialBody b, double fraction)
        {
            if (b == null || Threshold(b) <= 0d) return;
            var av = FlightGlobals.ActiveVessel;
            double lat = av != null && av.mainBody == b ? av.latitude : 0d, lon = av != null && av.mainBody == b ? av.longitude : 0d;
            Add(b, lat, lon, (float)(fraction * Threshold(b)), true);
        }

        /// <summary>Shatters a moon now (a share of 101% of what it takes), from the player's spot or the equator.</summary>
        public static void TestShatter(CelestialBody b)
        {
            if (b == null || !CanShatter(b)) return;
            NukeMoonDebris.Forget(b.bodyName);
            TestAdd(b, 1.01d);
            NukeMoonDebris.Watch(b);
        }

        /// <summary>Forgets the damage (the ruins go, the air comes back). A shattered moon needs a reload.</summary>
        public static void Reset(CelestialBody b)
        {
            if (b == null || !records.TryGetValue(b.bodyName, out var r)) return;
            bool was = r.shattered;
            records.Remove(b.bodyName);
            NukeCraters.SyncRuins(b, new List<NukeCrater>(), 0.2f);
            if (originalPressure.TryGetValue(b.bodyName, out var orig) && orig != null)
            {
                b.atmospherePressureCurve = orig; b.atmosphere = true;
                if (b.afg != null) b.afg.gameObject.SetActive(true);
            }
            NukeWorldVisuals.Invalidate(b.bodyName);
            NukeMoonDebris.Forget(b.bodyName);
            bool restored = false;
            if (was && originalBody.TryGetValue(b.bodyName, out var bk))
            {
                try
                {
                    NukeMoonDebris.SetBodyVisible(b, true);
                    if (b.pqsController != null && b.pqsController.gameObject != null) b.pqsController.gameObject.SetActive(true);
                    b.sphereOfInfluence = bk.soi; b.hillSphere = bk.hill; b.hasSolidSurface = bk.solid; b.atmosphere = bk.atmo;
                    if (bk.atmo && b.afg != null) b.afg.gameObject.SetActive(true);
                    originalBody.Remove(b.bodyName);
                    restored = true;
                }
                catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't restore " + b.bodyName + ": " + e.Message); }
            }
            Say(was && !restored ? b.bodyName + ": reload the save to bring it back" : b.bodyName + (was ? " is whole again" : ": damage cleared"));
        }

        /// <summary>Restores every damaged, wrecked or shattered world and moon in one go. Returns how many were restored.</summary>
        public static int RestoreAll()
        {
            var names = new List<string>();
            foreach (var r in records.Values) names.Add(r.body);
            int n = 0;
            foreach (var name in names)
            {
                var b = FlightGlobals.GetBodyByName(name);
                if (b == null) { records.Remove(name); continue; }
                Reset(b); n++;
            }
            if (n == 0) Say("Every world is already whole");
            return n;
        }

        // ------------------------------------------------------------------------------------------------------
        // Save
        // ------------------------------------------------------------------------------------------------------

        public static void Save(ConfigNode parent)
        {
            var root = parent.AddNode("BDNUKES_WORLD");
            foreach (var r in records.Values)
            {
                var n = root.AddNode("WORLD");
                n.AddValue("body", r.body);
                n.AddValue("kt", r.kt.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("lastUT", r.lastUT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("healUT", r.healUT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("shatterUT", r.shatterUT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("shattered", r.shattered);
                n.AddValue("stripped", r.stripped.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("seed", r.seed);
                if (r.paidStage > 0) n.AddValue("paidStage", r.paidStage);
                foreach (var sc in r.scars)
                    n.AddValue("scar", sc.lat.ToString("R", CultureInfo.InvariantCulture) + "," + sc.lon.ToString("R", CultureInfo.InvariantCulture) + "," + sc.kt.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        public static void Load(ConfigNode parent)
        {
            records.Clear();
            var root = parent.GetNode("BDNUKES_WORLD");
            if (root == null) return;
            foreach (ConfigNode n in root.GetNodes("WORLD"))
            {
                var r = new NukeWorldRecord { body = n.GetValue("body") };
                if (string.IsNullOrEmpty(r.body)) continue;
                double.TryParse(n.GetValue("kt"), NumberStyles.Float, CultureInfo.InvariantCulture, out r.kt);
                double.TryParse(n.GetValue("lastUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out r.lastUT);
                double.TryParse(n.GetValue("healUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out r.healUT);
                double.TryParse(n.GetValue("shatterUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out r.shatterUT);
                bool.TryParse(n.GetValue("shattered"), out r.shattered);
                float.TryParse(n.GetValue("stripped"), NumberStyles.Float, CultureInfo.InvariantCulture, out r.stripped);
                int.TryParse(n.GetValue("seed"), out r.seed);
                int.TryParse(n.GetValue("paidStage"), out r.paidStage);
                foreach (string sv in n.GetValues("scar"))
                {
                    var p = sv.Split(',');
                    if (p.Length < 3) continue;
                    double la, lo; float kt;
                    if (double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out la) && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out lo) &&
                        float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out kt))
                        r.scars.Add(new NukeScar { lat = la, lon = lo, kt = kt });
                }
                if (r.seed == 0) r.seed = 1234567;
                records[r.body] = r;
            }
            pendingReapply = true;
        }

        static bool pendingReapply;

        /// <summary>After a load: puts shattered worlds and stripped atmospheres back (the game rebuilt them from its configs).</summary>
        public static void Reapply()
        {
            if (!pendingReapply || FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0) return;
            pendingReapply = false;
            originalPressure.Clear();
            foreach (var r in records.Values)
            {
                var body = FlightGlobals.GetBodyByName(r.body);
                if (body == null) continue;
                if (r.stripped > 0f) SetStripped(body, r.stripped);
                try { SyncRuins(body, r); } catch (Exception e) { Debug.LogWarning("[BDNukes]: Ruin sync failed: " + e.Message); }
                if (r.shattered && !CanShatter(body)) r.shattered = false;      // a planet wrongly shattered by an early build heals
                if (r.shattered) ApplyShattered(body, r, false);
            }
        }
    }

    /// <summary>Keeps the ledger in the save.</summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
    public class NukeWorldDamageScenario : ScenarioModule
    {
        public override void OnLoad(ConfigNode node) { NukeWorldDamage.Load(node); }
        public override void OnSave(ConfigNode node) { NukeWorldDamage.Save(node); }
    }
}
