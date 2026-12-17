using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// Effects drawn in scaled space (map view, tracking station and the far view from flight): the railgun beam crossing
    /// open space, a rock breaking up, and the camera hand-off that lets the player watch a long shot.
    /// Sizes are fractions of the camera distance so a rock a few metres wide still shows as a flash across millions of km.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    internal class NukeSpaceFx : MonoBehaviour
    {
        sealed class Frag { public Vector3 dir; public float speed, size, heat; }
        sealed class BurstFx
        {
            public CelestialBody body; public Vector3d rel; public float t0; public float kt; public Frag[] frags; public float life = 6f;
        }
        sealed class BeamFx
        {
            public CelestialBody body; public Vector3d from, to; public float t0, seconds; public bool live; public float lastLive;
        }

        static readonly List<BurstFx> bursts = new List<BurstFx>();
        static readonly List<BeamFx> beams = new List<BeamFx>();
        static BeamFx liveBeam;
        static readonly List<KeyValuePair<float, Action>> later = new List<KeyValuePair<float, Action>>();

        static NukeSpaceFx instance;
        Mesh mesh;
        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly List<Color> cols = new List<Color>();
        readonly List<int> tris = new List<int>();

        void Awake() { instance = this; }
        void OnDestroy() { if (instance == this) instance = null; }

        // -------------------------------------------------------------------------------------------- api

        /// <summary>Runs the action after real seconds (it is dropped on a scene change).</summary>
        public static void Later(float seconds, Action a) { later.Add(new KeyValuePair<float, Action>(Time.realtimeSinceStartup + seconds, a)); }

        public static void Burst(CelestialBody body, Vector3d rel, float kt, double massT)
        {
            if (body == null) return;
            var rng = new System.Random(unchecked((int)(rel.x * 13.0 + rel.y * 7.0 + rel.z * 3.0)));
            var b = new BurstFx { body = body, rel = rel, t0 = Time.realtimeSinceStartup, kt = kt, frags = new Frag[Mathf.Clamp(40 + (int)(Mathf.Log10(1f + (float)massT) * 25f), 40, 140)] };
            for (int i = 0; i < b.frags.Length; i++)
            {
                double u = rng.NextDouble() * 2d - 1d, a = rng.NextDouble() * Math.PI * 2d, s = Math.Sqrt(1d - u * u);
                b.frags[i] = new Frag
                {
                    dir = new Vector3((float)(s * Math.Cos(a)), (float)u, (float)(s * Math.Sin(a))),
                    speed = 0.01f + 0.05f * (float)Math.Pow(rng.NextDouble(), 1.4),
                    size = 0.0016f + 0.004f * (float)rng.NextDouble(),
                    heat = (float)rng.NextDouble(),
                };
            }
            bursts.Add(b);
        }

        /// <summary>A beam that crosses from one point to the other over a fixed time (for shots nobody is flying).</summary>
        public static void BeamShot(CelestialBody body, Vector3d fromRel, Vector3d toRel, double seconds)
        {
            if (body == null) return;
            beams.Add(new BeamFx { body = body, from = fromRel, to = toRel, t0 = Time.realtimeSinceStartup, seconds = (float)Math.Max(0.3d, seconds) });
        }

        // During offline capture the real time between physics steps includes
        // JPEG encoding and disk I/O. Use the capture clock for the live tail.
        static float LiveClock => Time.captureFramerate > 0 ? Time.time : Time.realtimeSinceStartup;

        /// <summary>The railgun reports where the beam head is each physics step.</summary>
        public static void BeamLive(CelestialBody body, Vector3d fromRel, Vector3d tipRel)
        {
            if (body == null) return;
            if (liveBeam == null || liveBeam.body != body) { liveBeam = new BeamFx { body = body, live = true }; beams.Add(liveBeam); }
            liveBeam.from = fromRel; liveBeam.to = tipRel; liveBeam.lastLive = LiveClock;
        }

        // ---- the watch camera

        static bool weEnteredMap;
        static Vessel watching;

        public static bool Watching => watching != null;

        /// <summary>Takes the map camera to the rock so a long shot can be watched crossing space.</summary>
        public static void Watch(Vessel rock, double distance)
        {
            if (rock == null || distance < 50000d) return;
            if (!MapView.MapIsEnabled) weEnteredMap = true;
            watching = rock;
            FocusMap(rock, distance);
        }

        /// <summary>Shows the rock in map view (entering it if needed) and centres the camera on it.</summary>
        public static void FocusMap(Vessel rock, double distance)
        {
            if (rock == null) return;
            try
            {
                if (!MapView.MapIsEnabled) MapView.EnterMapView();
                var pc = PlanetariumCamera.fetch;
                if (pc != null && rock.mapObject != null)
                {
                    pc.SetTarget(rock.mapObject);
                    if (distance > 0d) pc.SetDistance(Mathf.Clamp((float)(distance * ScaledSpace.InverseScaleFactor * 0.8d), pc.minDistance, pc.maxDistance));
                }
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't take the map camera to the rock: " + e.Message); }
        }

        /// <summary>The shot has landed: give the player a moment on the aftermath, then hand the view back.</summary>
        public static void EndWatch(float after)
        {
            if (watching == null) return;
            watching = null;
            bool leave = weEnteredMap;
            weEnteredMap = false;
            Later(after, () => { try { if (leave && MapView.MapIsEnabled) MapView.ExitMapView(); } catch { } });
        }

        // -------------------------------------------------------------------------------------------- drawing

        internal static Camera ViewCamera()
        {
            bool map = HighLogic.LoadedScene == GameScenes.TRACKSTATION || (HighLogic.LoadedSceneIsFlight && MapView.MapIsEnabled);
            return map ? PlanetariumCamera.Camera : (ScaledCamera.Instance != null ? ScaledCamera.Instance.cam : null);
        }

        void LateUpdate()
        {
            float now = Time.realtimeSinceStartup;
            for (int i = later.Count - 1; i >= 0; i--)
                if (now >= later[i].Key) { var a = later[i].Value; later.RemoveAt(i); try { a(); } catch (Exception e) { Debug.LogWarning("[BDNukes]: Scheduled effect failed: " + e.Message); } }
            for (int i = bursts.Count - 1; i >= 0; i--) if (now - bursts[i].t0 > bursts[i].life) bursts.RemoveAt(i);
            for (int i = beams.Count - 1; i >= 0; i--)
            {
                var b = beams[i];
                bool dead = b.live ? LiveClock - b.lastLive > 0.6f : now - b.t0 > b.seconds + 1.2f;
                if (dead) { if (ReferenceEquals(b, liveBeam)) liveBeam = null; beams.RemoveAt(i); }
            }
        }

        void OnEnable() { Camera.onPreCull += DrawFor; }
        void OnDisable() { Camera.onPreCull -= DrawFor; }

        /// <summary>Drawn from the view camera's own pre-cull, after the camera and the floating origin have settled for the frame, so billboards and beam ends never lag or slide.</summary>
        void DrawFor(Camera cam)
        {
            if (cam == null || bursts.Count == 0 && beams.Count == 0) return;
            if (!(HighLogic.LoadedSceneIsFlight || HighLogic.LoadedScene == GameScenes.TRACKSTATION)) return;
            if (!ReferenceEquals(cam, ViewCamera())) return;
            float now = Time.realtimeSinceStartup;
            NukeAssets.Init();
            if (NukeAssets.Glow == null) return;

            verts.Clear(); uvs.Clear(); cols.Clear(); tris.Clear();
            Vector3 cp = cam.transform.position, right = cam.transform.right, up = cam.transform.up, fwd = cam.transform.forward;

            foreach (var b in beams)
            {
                Vector3 a = ScaledSpace.LocalToScaledSpace(b.body.position + b.from), z = ScaledSpace.LocalToScaledSpace(b.body.position + b.to);
                float p, fade = 1f;
                Vector3 tail, tip;
                if (b.live) { tip = z; tail = Vector3.Lerp(a, z, 0.82f); p = 1f; fade = Mathf.Clamp01(1f - (LiveClock - b.lastLive) / 0.6f); }
                else
                {
                    float t = (now - b.t0) / b.seconds;
                    p = Mathf.Clamp01(t);
                    tip = Vector3.Lerp(a, z, p);
                    tail = Vector3.Lerp(a, z, Mathf.Max(0f, p - 0.14f));
                    if (t > 1f) { tail = Vector3.Lerp(a, z, 1f - 0.14f + (t - 1f) * 0.14f); fade = Mathf.Clamp01(1f - (t - 1f) / 1.2f); }
                }
                float cd = Mathf.Max(1f, ((tip + tail) * 0.5f - cp).magnitude);
                Ribbon(tail, tip, cd * 0.004f, new Color(0.55f, 0.8f, 1f, 0.9f * fade), cp, fwd);
                Quad(tip, cd * 0.03f, new Color(0.7f, 0.9f, 1f, 0.8f * fade), right, up);
            }

            foreach (var bu in bursts)
            {
                float t = now - bu.t0;
                Vector3 c = ScaledSpace.LocalToScaledSpace(bu.body.position + bu.rel);
                float cd = Mathf.Max(1f, (c - cp).magnitude);
                float flash = Mathf.Clamp01(1f - t / 1.4f), grow = 0.02f + 0.07f * (1f - Mathf.Exp(-t * 3.5f));
                Quad(c, cd * grow * (1.5f + Mathf.Log10(1f + bu.kt) * 0.25f), new Color(1f, 0.85f, 0.55f, flash), right, up);
                if (t < 0.4f) Quad(c, cd * 0.12f * t / 0.4f, new Color(1f, 1f, 1f, (1f - t / 0.4f) * 0.8f), right, up);
                float life = Mathf.Clamp01(1f - t / bu.life);
                foreach (var f in bu.frags)
                {
                    Vector3 fp = c + f.dir * (cd * f.speed * t * (1f - 0.5f * t / bu.life));
                    Color col = Color.Lerp(new Color(1f, 0.45f, 0.15f), new Color(1f, 0.9f, 0.7f), f.heat);
                    col.a = life * life * (0.4f + 0.6f * f.heat) * Mathf.Clamp01(t * 6f);
                    Quad(fp, cd * f.size, col, right, up);
                }
            }

            if (verts.Count == 0) return;
            if (mesh == null) { mesh = new Mesh(); mesh.MarkDynamic(); mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; }
            mesh.Clear();
            mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetColors(cols); mesh.SetTriangles(tris, 0);
            mesh.bounds = new Bounds(cp, Vector3.one * 1e7f);
            Graphics.DrawMesh(mesh, Matrix4x4.identity, NukeAssets.Glow, 10, cam, 0, null, false, false);
        }

        void Quad(Vector3 c, float r, Color col, Vector3 right, Vector3 up)
        {
            int i = verts.Count;
            verts.Add(c - right * r - up * r); verts.Add(c + right * r - up * r); verts.Add(c + right * r + up * r); verts.Add(c - right * r + up * r);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(0, 1));
            for (int k = 0; k < 4; k++) cols.Add(col);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 1); tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
        }

        void Ribbon(Vector3 a, Vector3 b, float w, Color col, Vector3 camPos, Vector3 camFwd)
        {
            Vector3 d = b - a;
            if (d.sqrMagnitude < 1e-12f) return;
            Vector3 side = Vector3.Cross(d, ((a + b) * 0.5f - camPos)).normalized * w;
            int i = verts.Count;
            verts.Add(a - side); verts.Add(a + side); verts.Add(b + side); verts.Add(b - side);
            uvs.Add(new Vector2(0.5f, 0.02f)); uvs.Add(new Vector2(0.5f, 0.98f)); uvs.Add(new Vector2(0.5f, 0.98f)); uvs.Add(new Vector2(0.5f, 0.02f));
            for (int k = 0; k < 4; k++) cols.Add(col);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 1); tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
        }
    }
}
