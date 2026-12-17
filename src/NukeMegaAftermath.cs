using System;
using System.Collections.Generic;
using UnityEngine;
using Burst = BDNukes.NukeMega.Burst;
using Pass = BDNukes.NukeMega.Pass;

namespace BDNukes
{
    /// <summary>
    /// What a gigaton-class burst does to a whole world, after the cloud has had its say (setting megaAftermath):
    ///  - the ground shock: the quake arrives through the rock (~4.5 km/s) long before the air blast, shakes a craft
    ///    that is on the ground, and keeps coming round the planet as the waves circle it (on a small airless body
    ///    it rings for many minutes);
    ///  - pressure-wave echoes: in an atmosphere the blast wave circles the planet (Kerbin is 3770 km round, three
    ///    hours at the speed of sound) and returns from the other side, strongest where the waves converge at the
    ///    antipode: a thump and a shudder each time;
    ///  - ejecta rain: material thrown out of the crater falls back across the surrounding country for many
    ///    minutes. In air it comes back as glowing streaks that burn in and flash and raise dust where they land; on
    ///    an airless world it is a slow rain of rock on long drag-free arcs that kicks up ballistic dust.
    /// Strength scales smoothly with yield (none below ~30 Mt on a planet, ~1 Mt on an airless moon, full at about
    /// 1 Gt). It lives in the flight scene only (a reload forgets the echoes and the rain; the crater, fallout and
    /// cloud are saved by their own systems).
    /// </summary>
    internal static class NukeMega
    {
        internal sealed class Burst
        {
            public CelestialBody body;
            public double lat, lon, ut0;
            public float W, mag, extreme;
            public bool airless;
            public double rainStart, rainEnd;
            public float rainAcc;
            public readonly List<Pass> passes = new List<Pass>();
        }

        internal struct Pass
        {
            public double ut;        // when it reaches the burst's antipode-side path length at the vessel (set per vessel on the fly)
            public float path;       // m travelled
            public bool seismic;     // through the rock (else the air blast)
            public bool done;
        }

        internal static readonly List<Burst> bursts = new List<Burst>();

        public static float Magnitude(float W, bool airless)
        {
            float w0 = airless ? 1000f : 20000f;   // kt where it begins to matter
            return Mathf.Clamp(Mathf.Log10(Mathf.Max(W, 1f) / w0) / (airless ? 2.0f : 1.7f), 0f, 1.4f);
        }

        /// <summary>Called once for every new (not restored, not merged) detonation.</summary>
        public static void OnDetonation(CelestialBody body, double lat, double lon, float W, float delay, bool airless)
        {
            var s = NukeSettings.Current;
            if (!s.megaAftermath || body == null) return;
            float mag = Magnitude(W, airless || !body.atmosphere);
            if (mag < 0.08f) return;
            var b = new Burst
            {
                body = body, lat = lat, lon = lon, W = W, mag = mag, extreme = NukeExtreme.Weight(W), airless = airless || !body.atmosphere,
                ut0 = Planetarium.GetUniversalTime() + delay,
            };
            b.rainStart = b.ut0 + (b.airless ? 4d : 20d);
            b.rainEnd = b.ut0 + (b.airless ? 240d + 600d * mag : 300d + 900d * mag);
            bursts.Add(b);
            while (bursts.Count > 6) bursts.RemoveAt(0);
            Debug.Log("[BDNukes]: Mega aftermath armed on " + body.bodyName + ": " + W.ToString("0") + " kt, strength " + mag.ToString("0.00") +
                      (b.airless ? " (airless: ground shock rings, ejecta rain)" : " (ground shock, pressure-wave echoes, ejecta rain)"));
        }

        internal static void Clear() { bursts.Clear(); }
    }

    /// <summary>Drives the mega aftermath in a flight scene.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class NukeMegaRunner : MonoBehaviour
    {
        const float SeismicSpeed = 4500f;
        AudioSource audio;
        AudioLowPassFilter lowPass;
        readonly List<Fall> falls = new List<Fall>();
        readonly List<Puff> puffs = new List<Puff>();
        static Mesh quad;
        static Material streakAir, streakRock, flashMat, dustMat;

        void Awake()
        {
            NukeAssets.Init();
            var go = new GameObject("BDNukes_MegaAudio");
            go.transform.SetParent(transform, false);
            audio = go.AddComponent<AudioSource>();
            audio.spatialBlend = 0f; audio.playOnAwake = false; audio.loop = false;
            lowPass = go.AddComponent<AudioLowPassFilter>();
            lowPass.cutoffFrequency = 500f;
        }

        void OnDestroy()
        {
            foreach (var f in falls) f.Destroy();
            foreach (var p in puffs) p.Destroy();
            falls.Clear(); puffs.Clear();
            NukeMega.Clear();
        }

        static Material Instance(Material m, Color tint)
        {
            var c = new Material(m);
            if (c.HasProperty("_TintColor")) c.SetColor("_TintColor", tint);
            c.color = tint;
            return c;
        }

        void EnsureMaterials()
        {
            if (quad != null) return;
            quad = new Mesh();
            quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) };
            quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            quad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            quad.RecalculateBounds();
            streakAir = NukeAssets.Bolt;
            streakRock = NukeAssets.Mist;
            flashMat = NukeAssets.Glow;
            dustMat = NukeAssets.Mist;
        }

        void Update()
        {
            var av = FlightGlobals.ActiveVessel;
            if (!FlightGlobals.ready || av == null) return;
            double now = Planetarium.GetUniversalTime();
            var s = NukeSettings.Current;

            for (int i = NukeMega.bursts.Count - 1; i >= 0; i--)
            {
                var b = NukeMega.bursts[i];
                if (now > b.ut0 + 8d * 3600d) { NukeMega.bursts.RemoveAt(i); continue; }
                if (b.body != av.mainBody || now < b.ut0) continue;
                Waves(b, av, now, s);
                Rain(b, av, now, s);
            }
            UpdateObjects();
        }

        // ------------------------------------------------------------------------------------------------------
        // Quake and pressure-wave echoes
        // ------------------------------------------------------------------------------------------------------

        static double DistanceTo(Burst b, Vessel av)
        {
            Vector3d a = b.body.GetRelSurfaceNVector(b.lat, b.lon), v = b.body.GetRelSurfaceNVector(av.latitude, av.longitude);
            return b.body.Radius * Math.Acos(Math.Max(-1d, Math.Min(1d, Vector3d.Dot(a, v))));
        }

        void Waves(Burst b, Vessel av, double now, NukeSettings s)
        {
            double d = DistanceTo(b, av);
            double C = 2d * Math.PI * b.body.Radius;
            if (b.passes.Count == 0)
            {
                // seismic: direct, the long way round, then each lap; the air blast's returns (atmosphere only)
                for (int k = 0; k < (b.airless ? 8 : 4); k++)
                    b.passes.Add(new Pass { seismic = true, path = (float)((k % 2 == 0) ? (k / 2) * C + d : ((k + 1) / 2) * C - d) });
                if (!b.airless)
                    for (int k = 1; k < 5; k++)
                        b.passes.Add(new Pass { seismic = false, path = (float)((k % 2 == 1) ? ((k + 1) / 2) * C - d : (k / 2) * C + d) });
            }
            // the vessel can move between passes: the path lengths are re-derived from the current distance each time
            float c = Mathf.Max(100f, s.speedOfSound);
            for (int k = 0; k < b.passes.Count; k++)
            {
                var p = b.passes[k];
                if (p.done) continue;
                double due = b.ut0 + p.path / (p.seismic ? SeismicSpeed : c);
                // Local quakes wait for the flash. Distant ones still arrive by path length.
                if (p.seismic) due = Math.Max(due, b.ut0 + 2.5d * b.extreme);
                if (now < due) continue;
                p.done = true; b.passes[k] = p;
                if (p.seismic && k == 0 && !b.airless && p.path <= 0f) continue;
                if (now - due > 90d) continue;   // slept through it (time warp)
                Arrive(b, av, p, d, C);
            }
        }

        void Arrive(Burst b, Vessel av, Pass p, double d, double C)
        {
            var s = NukeSettings.Current;
            double Rb = b.body.Radius;
            // the waves converge towards the far side: 1/sqrt(sin) spreading, clamped
            double theta = (p.path / Rb) % (2d * Math.PI);
            float geom = Mathf.Clamp((float)(1d / Math.Sqrt(Math.Max(0.12d, Math.Abs(Math.Sin(theta))))), 0.6f, 2.2f);
            float a;
            if (p.seismic)
            {
                float rs = (b.airless ? 80000f : 120000f) * b.mag;
                a = Mathf.Clamp01(Mathf.Pow(rs / (p.path + 0.2f * rs), 1.5f)) * b.mag;
                if (b.airless) a = Mathf.Clamp01(b.mag * 0.9f * Mathf.Exp(-p.path / (6f * (float)C))) * Mathf.Clamp(geom, 0.8f, 1.5f);
                else a = Mathf.Clamp01(a * geom);
                float grounded = av.LandedOrSplashed ? 1f : (av.situation == Vessel.Situations.FLYING ? 0.12f : 0f);
                a *= grounded;
                if (a < 0.03f) return;
                NukeFXManager.Instance?.AddQuake((.5f + .9f * a) * (1f - .45f * b.extreme),
                    Mathf.Lerp(8f + 26f * a, 6f, b.extreme));
                if (av.LandedOrSplashed) QuakeDust(av, a * (1f - .6f * b.extreme), b.extreme);
                Say(p.path <= d + 1f ? "Ground shock: the quake from the " + KtText(b.W) + " burst arrives" : "The ground shakes again: seismic waves circle the world");
                Boom(0.35f * a, false);
                return;
            }
            // an air-blast echo: only in the lower air
            float alt = (float)av.altitude;
            float air = 1f - Mathf.Clamp01((alt - 15000f) / 40000f);
            if (air <= 0.02f || !b.body.atmosphere) return;
            float rref = 12f * 70f * Mathf.Pow(b.W, 0.4f) * s.sizeScale;
            a = Mathf.Clamp01(Mathf.Pow(rref / (p.path + rref), 0.7f) * geom * 0.9f) * air;
            if (a < 0.04f) return;
            NukeFXManager.Instance?.AddShake(0.45f * a, 2f + 5f * a);
            Boom(a, true);
            int pass = Mathf.Max(2, Mathf.RoundToInt((float)(p.path / C * 2f)) + 1);
            Say("Pressure wave from the " + KtText(b.W) + " burst passes again (" + (p.path > C ? "second lap" : "from the far side") + ")");
        }

        /// <summary>The ground kicks up dust in sheets round the craft, rising and drifting for a while.</summary>
        void QuakeDust(Vessel av, float a, float extreme)
        {
            if (av == null || av.mainBody == null || dustMat == null || puffs.Count > 140) return;
            var body = av.mainBody;
            int n = 8 + (int)(26f * a);
            for (int i = 0; i < n; i++)
            {
                double ang = UnityEngine.Random.value * 2d * Math.PI, dist = 12d + 160d * Math.Pow(UnityEngine.Random.value, 0.7);
                double dlat = dist * Math.Cos(ang) / body.Radius * 180d / Math.PI;
                double dlon = dist * Math.Sin(ang) / (body.Radius * Math.Max(0.1, Math.Cos(av.latitude * Math.PI / 180d))) * 180d / Math.PI;
                double la = av.latitude + dlat, lo = av.longitude + dlon;
                var f = new Fall { body = body, lat = la, lon = lo, extreme = extreme, ground = Math.Max(body.TerrainAltitude(la, lo, true), body.ocean ? 0d : -1e9), airless = !body.atmosphere };
                puffs.Add(Puff.Dust(f, dustMat, (14f + 40f * a) * UnityEngine.Random.Range(0.6f, 1.5f), 6f + 10f * a, !body.atmosphere));
            }
        }

        void Boom(float vol, bool crack)
        {
            var s = NukeSettings.Current;
            if (audio == null) return;
            vol = Mathf.Clamp01(vol) * s.volume * s.volumeAftermath * GameSettings.SHIP_VOLUME;
            if (vol < 0.01f) return;
            lowPass.cutoffFrequency = crack ? 900f : 350f;
            if (NukeAssets.Rumble != null) audio.PlayOneShot(NukeAssets.Rumble, vol);
            if (crack && NukeAssets.Crack != null) audio.PlayOneShot(NukeAssets.Crack, vol * 0.5f);
        }

        static void Say(string text) { ScreenMessages.PostScreenMessage(text, 5f, ScreenMessageStyle.UPPER_CENTER); }

        static string KtText(float kt)
        {
            if (kt >= 1e6f) return (kt / 1e6f).ToString("0.#") + " Gt";
            if (kt >= 1e3f) return (kt / 1e3f).ToString("0.#") + " Mt";
            return kt.ToString("0.#") + " kt";
        }

        // ------------------------------------------------------------------------------------------------------
        // Ejecta rain
        // ------------------------------------------------------------------------------------------------------

        void Rain(Burst b, Vessel av, double now, NukeSettings s)
        {
            if (now < b.rainStart || now > b.rainEnd) return;
            if (TimeWarp.CurrentRate > 3.5f || NukeFXManager.FxRate <= 0f) return;
            if (MapView.MapIsEnabled) return;
            double d = DistanceTo(b, av);
            double reach = b.airless ? Math.PI * b.body.Radius : 250000d * Mathf.Max(0.3f, b.mag);
            if (d > reach) return;
            double agl = av.heightFromTerrain >= 0 ? av.heightFromTerrain : av.altitude;
            if (agl > (b.airless ? 60000d : 70000d)) return;
            float progress = Mathf.Clamp01((float)((now - b.rainStart) / (b.rainEnd - b.rainStart)));
            float falloff = Mathf.Clamp01(1f - (float)(d / reach));
            float rate = (b.airless ? 0.9f + 3.2f * b.mag : 0.6f + 2.6f * b.mag) * (1f - progress * progress) * Mathf.Lerp(0.5f, 1f, falloff);
            rate *= Mathf.Clamp(s.particleDensity, 0.3f, 2f) * NukeFXManager.FxRate;
            // Rain used to start at full rate, as early as four seconds for
            // the underwater column. Bring it in over the next half minute.
            float aftermath = NukeExtreme.Aftermath(b.extreme, (float)(now - b.ut0));
            rate *= aftermath * (1f - .55f * b.extreme);
            b.rainAcc += rate * Time.deltaTime;
            int cap = Mathf.RoundToInt((b.airless ? 36 : 26) * Mathf.Clamp(s.particleDensity, 0.4f, 1.6f));
            cap = Mathf.RoundToInt(cap * (1f - .5f * b.extreme));
            while (b.rainAcc >= 1f)
            {
                b.rainAcc -= 1f;
                if (falls.Count >= cap) { b.rainAcc = 0f; break; }
                SpawnFall(b, av);
            }
        }

        void SpawnFall(Burst b, Vessel av)
        {
            EnsureMaterials();
            var body = b.body;
            Vector3d vpos = av.CoMD;
            Vector3d up = (vpos - body.position).normalized;
            Vector3d axis = body.bodyTransform != null ? (Vector3d)body.bodyTransform.up : Vector3d.up;
            Vector3d east = Vector3d.Cross(axis, up);
            if (east.sqrMagnitude < 1e-6) east = Vector3d.Cross(Vector3d.forward, up);
            east.Normalize();
            Vector3d north = Vector3d.Cross(up, east);
            double az = UnityEngine.Random.value * 2d * Math.PI;
            Vector3d h = east * Math.Cos(az) + north * Math.Sin(az);
            double maxD = b.airless ? 26000d : 20000d;
            double dist = 1200d + Math.Sqrt(UnityEngine.Random.value) * (maxD - 1200d);
            Vector3d p = vpos + h * dist;
            double lat = body.GetLatitude(p), lon = body.GetLongitude(p);
            double ground = body.pqsController != null ? body.TerrainAltitude(lat, lon, true) : 0d;
            if (body.ocean && ground < 0d) ground = 0d;
            var f = new Fall
            {
                body = body, lat = lat, lon = lon, ground = ground, airless = b.airless, mag = b.mag, extreme = b.extreme,
                heading = UnityEngine.Random.value * 2f * Mathf.PI, dir = UnityEngine.Random.value < 0.5f ? 0 : 1,
            };
            float g = (float)(body.GeeASL * 9.80665);
            if (b.airless)
            {
                // an apex-start ballistic descent: falls for T seconds from rest in height, carrying a sideways speed
                float T = Mathf.Lerp(10f, 55f, Mathf.Pow(UnityEngine.Random.value, 0.8f));
                f.T = T;
                f.height = 0.5f * g * T * T;
                f.side = Mathf.Lerp(40f, 220f, UnityEngine.Random.value);
            }
            else
            {
                float descent = Mathf.Lerp(35f, 75f, UnityEngine.Random.value) * Mathf.Deg2Rad;
                float H0 = Mathf.Lerp(12000f, 60000f, Mathf.Pow(UnityEngine.Random.value, 1.3f));
                f.descent = descent; f.height = H0; f.T = 0f;
                f.speedK = Mathf.Lerp(0.8f, 1.25f, UnityEngine.Random.value);
            }
            f.Make(streakAir, streakRock);
            falls.Add(f);
        }

        // ------------------------------------------------------------------------------------------------------
        // Objects
        // ------------------------------------------------------------------------------------------------------

        void UpdateObjects()
        {
            float dt = Time.deltaTime * NukeFXManager.FxRate;
            var cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            for (int i = falls.Count - 1; i >= 0; i--)
            {
                var f = falls[i];
                if (!f.Step(dt, cam))
                {
                    if (f.landed) Impact(f);
                    f.Destroy();
                    falls.RemoveAt(i);
                }
            }
            for (int i = puffs.Count - 1; i >= 0; i--)
            {
                var p = puffs[i];
                if (!p.Step(dt, cam)) { p.Destroy(); puffs.RemoveAt(i); }
            }
        }

        void Impact(Fall f)
        {
            var av = FlightGlobals.ActiveVessel;
            var s = NukeSettings.Current;
            double world_d = av != null ? (f.World(0f) - av.CoMD).magnitude : 1e9;
            float size = Mathf.Lerp(35f, 170f, f.mag) * Mathf.Lerp(0.5f, 1.4f, UnityEngine.Random.value);
            if (!f.airless)
            {
                puffs.Add(Puff.Flash(f, flashMat, size * 2.2f, 1.1f));
                if (puffs.Count < 120) puffs.Add(Puff.Dust(f, dustMat, size * 1.6f, 22f, false));
            }
            else puffs.Add(Puff.Dust(f, dustMat, size * 1.3f, 10f, true));
            if (world_d < 6000d)
            {
                float k = 1f - (float)(world_d / 6000d);
                NukeFXManager.Instance?.AddShake(0.3f * k * k * f.mag, 0.8f);
                if (!f.airless && audio != null && NukeAssets.Rumble != null)
                {
                    lowPass.cutoffFrequency = 700f;
                    audio.PlayOneShot(NukeAssets.Rumble, 0.18f * k * s.volume * s.volumeAftermath * GameSettings.SHIP_VOLUME);
                }
            }
        }

        // ---- a falling piece of ejecta ----
        internal sealed class Fall
        {
            public CelestialBody body;
            public double lat, lon, ground;
            public bool airless, landed;
            public float mag, extreme, heading, descent, height, T, side, speedK;
            public int dir;
            float t, s;                      // time since start; path covered (air)
            GameObject go;
            LineRenderer lr;
            readonly Vector3[] trail = new Vector3[14];
            int trailN;
            float sample;

            public void Make(Material air, Material rock)
            {
                go = new GameObject("BDNukes_EjectaFall");
                lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                var mat = airless ? Instance(rock, new Color(0.62f, 0.6f, 0.57f, 0.55f)) : Instance(air, new Color(1f, 0.62f, 0.3f, 0.9f));
                lr.material = mat;
                lr.numCapVertices = 2;
                var g = new Gradient();
                if (airless)
                    g.SetKeys(new[] { new GradientColorKey(new Color(0.7f, 0.68f, 0.64f), 0f), new GradientColorKey(new Color(0.55f, 0.53f, 0.5f), 1f) },
                              new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
                else
                    g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.93f, 0.75f), 0f), new GradientColorKey(new Color(1f, 0.45f, 0.12f), 1f) },
                              new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
                lr.colorGradient = g;
                lr.positionCount = 0;
            }

            public Vector3 World(float lift) => body.GetWorldSurfacePosition(lat, lon, ground + lift);

            Vector3 Frame(Vector3 impact, out Vector3 up, out Vector3 hor)
            {
                up = (impact - (Vector3)body.position).normalized;
                Vector3 axis = body.bodyTransform != null ? body.bodyTransform.up : Vector3.up;
                Vector3 east = Vector3.Cross(axis, up);
                if (east.sqrMagnitude < 1e-6f) east = Vector3.Cross(Vector3.forward, up);
                east.Normalize();
                Vector3 north = Vector3.Cross(up, east);
                hor = east * Mathf.Cos(heading) + north * Mathf.Sin(heading);
                return impact;
            }

            /// <returns>false when it has landed (landed = true) or is no longer worth drawing.</returns>
            public bool Step(float dt, Camera cam)
            {
                if (go == null || body == null) return false;
                Vector3 impact = World(0f);
                Vector3 up, hor;
                Frame(impact, out up, out hor);
                Vector3 head;
                float width;
                if (airless)
                {
                    t += dt;
                    float g = (float)(body.GeeASL * 9.80665);
                    float remaining = Mathf.Max(0f, T - t);
                    float hgt = 0.5f * g * remaining * remaining;               // falls from rest at the apex
                    float back = side * remaining;                               // still to cover sideways
                    head = up * hgt - hor * back;
                    if (t >= T) { landed = true; return false; }
                    width = 1.6f;
                }
                else
                {
                    float h0 = height;
                    float climb = height - s * Mathf.Sin(descent);              // current height above ground
                    if (climb <= 0f) { landed = true; return false; }
                    float v = Mathf.Lerp(260f, 2300f, Mathf.SmoothStep(0f, 1f, climb / 50000f)) * speedK;
                    s += v * dt;
                    climb = Mathf.Max(0f, height - s * Mathf.Sin(descent));
                    float along = climb / Mathf.Sin(descent);
                    head = up * climb - hor * (along * Mathf.Cos(descent));
                    width = 2.2f;
                }
                // Keep history relative to the impact so an origin shift cannot
                // connect old and new world coordinates with a giant ribbon.
                go.transform.position = impact;
                sample -= dt;
                if (sample <= 0f)
                {
                    sample = airless ? 0.5f : 0.08f;
                    if (trailN < trail.Length) trail[trailN++] = head;
                    else { Array.Copy(trail, 1, trail, 0, trail.Length - 1); trail[trail.Length - 1] = head; }
                }
                else if (trailN > 0) trail[trailN - 1] = head;
                if (trailN < 2) return true;
                float dist = cam != null ? (impact + head - cam.transform.position).magnitude : 2000f;
                float w = Mathf.Clamp(dist * 0.0035f, 1f, 90f) * width * (airless ? 0.7f : 1f);
                w = Mathf.Lerp(w, Mathf.Min(w, .002f * dist), extreme);
                lr.startWidth = w; lr.endWidth = w * 0.25f;
                lr.positionCount = trailN;
                // newest first so the gradient runs head -> tail
                for (int i = 0; i < trailN; i++) lr.SetPosition(i, trail[trailN - 1 - i]);
                return true;
            }

            public void Destroy() { if (go != null) UnityEngine.Object.Destroy(go); go = null; }
        }

        // ---- a billboard that flashes or billows ----
        internal sealed class Puff
        {
            GameObject go;
            MeshRenderer mr;
            Material mat;
            CelestialBody body;
            double lat, lon, ground;
            float age, life, size, size0, rise, extreme;
            bool additive, ballistic;
            Color color;

            public static Puff Flash(Fall f, Material m, float size, float life)
                => Make(f, m, size, life, new Color(1f, 0.62f, 0.28f, 1f), true, false);

            public static Puff Dust(Fall f, Material m, float size, float life, bool airless)
                => Make(f, m, size, life, airless ? new Color(0.55f, 0.53f, 0.5f, 0.5f) : new Color(0.46f, 0.38f, 0.3f, 0.55f), false, airless);

            static Puff Make(Fall f, Material m, float size, float life, Color col, bool additive, bool ballistic)
            {
                var p = new Puff { body = f.body, extreme = f.extreme, lat = f.lat, lon = f.lon, ground = f.ground, life = life, size = size, size0 = size * 0.15f, color = col, additive = additive, ballistic = ballistic };
                p.go = new GameObject("BDNukes_EjectaPuff");
                p.go.AddComponent<MeshFilter>().sharedMesh = quad;
                p.mr = p.go.AddComponent<MeshRenderer>();
                p.mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                p.mr.receiveShadows = false;
                p.mat = Instance(m, col);
                p.mr.material = p.mat;
                p.rise = ballistic ? 0f : size * 0.9f;
                return p;
            }

            public bool Step(float dt, Camera cam)
            {
                if (go == null || body == null) return false;
                age += dt;
                if (age >= life) return false;
                float u = age / life;
                float grow = additive ? Mathf.Sin(Mathf.Min(1f, u * 2.2f) * Mathf.PI * 0.5f) : 1f - Mathf.Pow(1f - u, 2.2f);
                float sz = Mathf.Lerp(size0, size, grow);
                float a = additive ? (1f - u) * (1f - u) : Mathf.Sin(Mathf.Clamp01(u * 8f) * Mathf.PI * 0.5f) * Mathf.Pow(1f - u, 1.4f);
                float lift = ballistic ? (float)(40f * u * (1f - u)) : rise * (1f - Mathf.Pow(1f - u, 1.6f)) + 0.3f * sz;
                go.transform.position = body.GetWorldSurfacePosition(lat, lon, ground + lift + 0.4f * sz * (ballistic ? 0.3f : 0.2f));
                if (cam != null && extreme > 0f)
                {
                    float limit = .3f * (go.transform.position - cam.transform.position).magnitude;
                    sz = Mathf.Lerp(sz, Mathf.Min(sz, limit), extreme);
                    a *= 1f - .4f * extreme;
                }
                go.transform.localScale = new Vector3(sz, sz, 1f);
                if (cam != null) go.transform.rotation = cam.transform.rotation;
                var c = color; c.a = color.a * a;
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", new Color(c.r * 0.5f * (additive ? 2f : 1f), c.g * 0.5f * (additive ? 2f : 1f), c.b * 0.5f * (additive ? 2f : 1f), c.a));
                mat.color = c;
                return true;
            }

            public void Destroy() { if (go != null) UnityEngine.Object.Destroy(go); go = null; if (mat != null) UnityEngine.Object.Destroy(mat); }
        }
    }
}
