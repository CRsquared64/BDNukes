using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// Draws what NukeWorldDamage records:
    ///  - seen from space, a glowing magma crack network and char blotches on a shell just above the world (in scaled space);
    ///  - near the ground, the same cracks as glowing lava ribbons draped on the terrain around the active vessel;
    ///  - for a shattered moon, a ring of debris round its planet in the moon's old orbit plane, spreading over the weeks.
    /// Cracks run out of every ground zero as random walks over the sphere (drawn from the world's save seed, so they
    /// are the same every time), more and longer as the damage mounts, and a world-wide network from the molten stage.
    /// </summary>
    internal static class NukeWorldVisuals
    {
        internal sealed class Crack
        {
            public readonly List<Vector3d> pts = new List<Vector3d>();   // unit vectors in the body frame (lat/lon convention of CelestialBody)
            public float widthM = 120f;                                   // at its root
        }

        internal sealed class Vis
        {
            public string body;
            public int stage;
            public double builtKt;
            public List<Crack> cracks;
            public Texture2D lava, charTex;
            internal object texJob;
            public Material lavaMat, charMat;
            public Mesh ring;
            public float ringWidth;
        }

        static readonly Dictionary<string, Vis> vis = new Dictionary<string, Vis>();
        static readonly HashSet<string> dirty = new HashSet<string>();
        static Mesh sphere, flightShell;
        static Vector3[] shellNormals;
        static Color32[] shellColors;
        static Texture2D ribbonTex;

        public static void Invalidate(string body) { dirty.Add(body); }

        internal static Vis Get(string body) { vis.TryGetValue(body, out var v); return v; }

        // ------------------------------------------------------------------------------------------------------
        // Maths on the sphere
        // ------------------------------------------------------------------------------------------------------

        public static Vector3d Unit(double lat, double lon)
        {
            double la = lat * Math.PI / 180d, lo = lon * Math.PI / 180d;
            return new Vector3d(Math.Cos(la) * Math.Cos(lo), Math.Sin(la), Math.Cos(la) * Math.Sin(lo));
        }

        public static void LatLon(Vector3d u, out double lat, out double lon)
        {
            lat = Math.Asin(Math.Max(-1d, Math.Min(1d, u.y))) * 180d / Math.PI;
            lon = Math.Atan2(u.z, u.x) * 180d / Math.PI;
        }

        static Vector3d Rotate(Vector3d v, Vector3d axis, double ang)
        {
            double c = Math.Cos(ang), s = Math.Sin(ang);
            return v * c + Vector3d.Cross(axis, v) * s + axis * (Vector3d.Dot(axis, v) * (1d - c));
        }

        static Vector3d RandomTangent(Vector3d p, System.Random rng)
        {
            Vector3d r = new Vector3d(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5);
            Vector3d t = r - p * Vector3d.Dot(r, p);
            if (t.sqrMagnitude < 1e-9) t = Vector3d.Cross(p, new Vector3d(0, 1, 0));
            return t.normalized;
        }

        static void Walk(List<Crack> into, Vector3d start, Vector3d dir, double length, double step, float widthM, System.Random rng, int depth, ref int budget)
        {
            var c = new Crack { widthM = widthM };
            Vector3d p = start, t = dir;
            c.pts.Add(p);
            int n = Math.Max(2, (int)(length / step));
            for (int i = 0; i < n && budget > 0; i++)
            {
                t = Rotate(t, p, (rng.NextDouble() - 0.5) * 0.55);
                Vector3d np = (p * Math.Cos(step) + t * Math.Sin(step)).normalized;
                t = (t * Math.Cos(step) - p * Math.Sin(step));
                t = (t - np * Vector3d.Dot(t, np)).normalized;
                p = np;
                c.pts.Add(p);
                budget--;
                if (depth < 2 && rng.NextDouble() < 0.035)
                {
                    Vector3d bt = Rotate(t, p, (rng.NextDouble() < 0.5 ? -1 : 1) * (0.5 + rng.NextDouble() * 0.7));
                    Walk(into, p, bt, length * (0.25 + 0.35 * rng.NextDouble()) * (1d - (double)i / n), step, widthM * 0.6f, rng, depth + 1, ref budget);
                }
            }
            into.Add(c);
        }

        static List<Crack> BuildCracks(CelestialBody body, NukeWorldRecord r, int stage, double threshold)
        {
            var list = new List<Crack>();
            if (stage < 2) return list;
            var rng = new System.Random(r.seed);
            int budget = 30000;
            var scars = new List<NukeScar>(r.scars);
            scars.Sort((a, b) => b.kt.CompareTo(a.kt));
            int perScar = Math.Max(2000, budget / Math.Max(1, scars.Count));
            foreach (var sc in scars)
            {
                double fr = Math.Min(1d, sc.kt / Math.Max(1d, threshold));
                int n = Mathf.Clamp(Mathf.RoundToInt((float)(4d + 42d * Math.Sqrt(fr)) + 3 * (stage - 2)), 4, 28);
                double len = Math.Min(2.2d, (0.05d + 1.6d * Math.Pow(Math.Max(fr, 1e-4), 0.4d)) * (stage >= 3 ? 1.5d : 1d));
                Vector3d g = Unit(sc.lat, sc.lon);
                int b2 = perScar;
                for (int i = 0; i < n && b2 > 0; i++)
                {
                    double ang = 2d * Math.PI * (i + rng.NextDouble() * 0.8) / n;
                    Vector3d east = Vector3d.Cross(new Vector3d(0, 1, 0), g);
                    if (east.sqrMagnitude < 1e-9) east = new Vector3d(1, 0, 0);
                    east.Normalize();
                    Vector3d north = Vector3d.Cross(g, east);
                    Vector3d dir = (east * Math.Cos(ang) + north * Math.Sin(ang)).normalized;
                    float w = (float)(120d * (0.6d + Math.Pow(Math.Max(fr, 0.01d), 0.3d)) * (1d + 0.4d * (stage - 2)));
                    Walk(list, g, dir, len * (0.45d + 0.55d * rng.NextDouble()), 0.012d, w, rng, 0, ref b2);
                }
            }
            if (stage >= 3)
            {
                // the whole crust has gone: a network across the globe, not just out of the ground zeros
                int globals = stage == 4 ? 60 : 34;
                int gb = 9000;
                for (int i = 0; i < globals && gb > 0; i++)
                {
                    Vector3d p = new Vector3d(rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1);
                    if (p.sqrMagnitude < 1e-6) continue;
                    p.Normalize();
                    Walk(list, p, RandomTangent(p, rng), 0.6d + 0.9d * rng.NextDouble(), 0.015d, 160f + 220f * (float)rng.NextDouble(), rng, 0, ref gb);
                }
            }
            return list;
        }

        // ------------------------------------------------------------------------------------------------------
        // Shell textures
        // ------------------------------------------------------------------------------------------------------

        const int TexW = 2048, TexH = 1024;

        static void Stamp(Color32[] buf, int cx, int cy, float r, Color32 c, float a, float xStretch)
        {
            int ry = Mathf.CeilToInt(r), rx = Mathf.CeilToInt(r * xStretch);
            for (int dy = -ry; dy <= ry; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= TexH) continue;
                for (int dx = -rx; dx <= rx; dx++)
                {
                    float d = Mathf.Sqrt((dx / xStretch) * (dx / xStretch) + dy * dy);
                    if (d > r) continue;
                    int x = ((cx + dx) % TexW + TexW) % TexW;
                    float k = a * (1f - 0.55f * d / r);
                    int i = y * TexW + x;
                    byte al = (byte)Mathf.Clamp(k * 255f, 0f, 255f);
                    if (al > buf[i].a) buf[i] = new Color32(c.r, c.g, c.b, al);
                }
            }
        }

        static void Pixel(Vector3d u, out int x, out int y)
        {
            double lat, lon;
            LatLon(u, out lat, out lon);
            x = (int)((lon + 180d) / 360d * TexW);
            y = (int)((lat + 90d) / 180d * TexH);
        }

        sealed class TexJob { public Vis v; public Color32[] lava, chr; public volatile bool done; }
        static readonly List<TexJob> texJobs = new List<TexJob>();

        /// <summary>
        /// Paints the lava and char textures on a worker thread (it was a 1-2 s freeze on the main thread for a big
        /// damage event) and uploads them from the frame loop once they are ready.
        /// </summary>
        static void BuildTextures(CelestialBody body, NukeWorldRecord r, Vis v, double threshold)
        {
            if (v.lava == null) v.lava = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            if (v.charTex == null) v.charTex = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            double radius = body.Radius; int stage = v.stage; var cracks = v.cracks; var scars = new List<NukeScar>(r.scars);
            var job = new TexJob { v = v };
            v.texJob = job;
            texJobs.Add(job);
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { ComputeTextures(radius, scars, cracks, stage, threshold, out job.lava, out job.chr); }
                catch (Exception e) { Debug.LogWarning("[BDNukes]: Crack texture failed: " + e.Message); }
                job.done = true;
            });
        }

        static void UploadTextures()
        {
            for (int i = texJobs.Count - 1; i >= 0; i--)
            {
                var j = texJobs[i];
                if (!j.done) continue;
                texJobs.RemoveAt(i);
                if (j.lava == null || j.v.texJob != j || j.v.lava == null) continue;     // failed, or a newer job replaced it
                j.v.lava.SetPixels32(j.lava); j.v.lava.Apply(false);
                j.v.charTex.SetPixels32(j.chr); j.v.charTex.Apply(false);
            }
        }

        static void ComputeTextures(double bodyRadius, List<NukeScar> scarList, List<Crack> cracks, int stage, double threshold, out Color32[] lavaOut, out Color32[] chrOut)
        {
            var lava = new Color32[TexW * TexH];
            var chr = new Color32[TexW * TexH];
            double circ = 2d * Math.PI * bodyRadius;
            double mPerPx = circ / TexW;
            Color32 hot = new Color32(255, 235, 150, 255), mid = new Color32(255, 120, 30, 255), dark = new Color32(14, 9, 7, 255);

            // char and ejecta blankets round each ground zero
            foreach (var sc in scarList)
            {
                double fr = Math.Min(1d, sc.kt / Math.Max(1d, threshold));
                double ag = Math.Min(0.9d, 0.05d + 0.55d * Math.Sqrt(fr) * (stage >= 3 ? 1.4d : 1d));
                Vector3d g = Unit(sc.lat, sc.lon);
                int cx, cy; Pixel(g, out cx, out cy);
                int ry = (int)(ag / Math.PI * TexH) + 2;
                double stretch = 1d / Math.Max(0.15d, Math.Cos(sc.lat * Math.PI / 180d));
                int rx = Math.Min(TexW / 2, (int)(ag / (2d * Math.PI) * TexW * stretch) + 2);
                double gLa = sc.lat * Math.PI / 180d, gSin = Math.Sin(gLa), gCos = Math.Cos(gLa), cosAg = Math.Cos(ag);
                var colCos = new double[2 * rx + 1];
                for (int dx = -rx; dx <= rx; dx++)
                {
                    int x = ((cx + dx) % TexW + TexW) % TexW;
                    colCos[dx + rx] = Math.Cos(((x + 0.5) / TexW * 360d - 180d - sc.lon) * Math.PI / 180d);
                }
                for (int dy = -ry; dy <= ry; dy++)
                {
                    int y = cy + dy; if (y < 0 || y >= TexH) continue;
                    double la = ((y + 0.5) / TexH * 180d - 90d) * Math.PI / 180d;
                    double rSin = Math.Sin(la) * gSin, rCos = Math.Cos(la) * gCos;
                    for (int dx = -rx; dx <= rx; dx++)
                    {
                        int x = ((cx + dx) % TexW + TexW) % TexW;
                        double dot = rSin + rCos * colCos[dx + rx];
                        if (dot < cosAg) continue;
                        double ang = Math.Acos(Math.Min(1d, dot));
                        if (ang > ag) continue;
                        float k = (float)(1d - ang / ag);
                        int i = y * TexW + x;
                        byte al = (byte)Mathf.Clamp(255f * 0.8f * Mathf.Pow(k, 0.7f), 0f, 255f);
                        if (al > chr[i].a) chr[i] = new Color32(dark.r, dark.g, dark.b, al);
                        // a magma pool in the middle once the crust has cracked
                        if (stage >= 2 && ang < ag * (stage >= 3 ? 0.5d : 0.28d))
                        {
                            float pk = (float)(1d - ang / (ag * (stage >= 3 ? 0.5d : 0.28d)));
                            byte la2 = (byte)Mathf.Clamp(255f * Mathf.Pow(pk, 0.5f), 0f, 255f);
                            Color32 col = Color32.Lerp(mid, hot, pk);
                            if (la2 > lava[i].a) lava[i] = new Color32(col.r, col.g, col.b, la2);
                        }
                    }
                }
            }

            // the cracks, dark halo first then the glowing core
            if (cracks != null)
                foreach (var c in cracks)
                {
                    for (int pass = 0; pass < 2; pass++)
                    {
                        for (int i = 0; i < c.pts.Count; i++)
                        {
                            // walk the segment to the next point in sub-pixel steps so the stroke is continuous
                            Vector3d p0 = c.pts[i], p1 = i + 1 < c.pts.Count ? c.pts[i + 1] : c.pts[i];
                            double seg = Math.Acos(Math.Max(-1d, Math.Min(1d, Vector3d.Dot(p0, p1)))) * bodyRadius / mPerPx;
                            float t0 = (float)i / Mathf.Max(1, c.pts.Count - 1);
                            float rBase = Mathf.Max(2.1f, (float)(c.widthM / mPerPx) * 0.5f);
                            int steps = Mathf.Max(1, Mathf.CeilToInt((float)seg / Mathf.Max(1.1f, rBase * 0.55f)));
                            for (int st = 0; st < steps; st++)
                            {
                                double f = (double)st / steps;
                                Vector3d p = (p0 * (1d - f) + p1 * f).normalized;
                                int x, y; Pixel(p, out x, out y);
                                double lat, lon; LatLon(p, out lat, out lon);
                                float taper = 1f - 0.6f * (t0 + (float)f / Mathf.Max(1, c.pts.Count - 1));
                                float rpx = rBase * taper;
                                float stretch = 1f / Mathf.Max(0.2f, Mathf.Cos((float)lat * Mathf.Deg2Rad));
                                if (pass == 0) Stamp(chr, x, y, rpx * 3.2f + 1f, dark, 0.75f, stretch);
                                else
                                {
                                    Stamp(lava, x, y, rpx * 3.4f, new Color32(190, 60, 15, 255), 0.35f, stretch);   // soft outer glow
                                    Stamp(lava, x, y, rpx * 1.6f, mid, 0.95f, stretch);
                                    Stamp(lava, x, y, rpx * 0.7f, hot, 1f, stretch);
                                }
                            }
                        }
                    }
                }

            lavaOut = lava; chrOut = chr;
        }

        static Shader Find(params string[] names)
        {
            foreach (var n in names) { var s = Shader.Find(n); if (s != null) return s; }
            return Shader.Find("Sprites/Default");
        }

        static void EnsureShared()
        {
            if (sphere != null) return;
            const int rows = NukeExtreme.ShellRows, cols = 2 * rows;
            var verts = new Vector3[(rows + 1) * (cols + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[rows * cols * 6];
            for (int j = 0; j <= rows; j++)
                for (int i = 0; i <= cols; i++)
                {
                    double lat = -90d + 180d * j / rows, lon = -180d + 360d * i / cols;
                    Vector3d u = Unit(lat, lon);
                    verts[j * (cols + 1) + i] = new Vector3((float)u.x, (float)u.y, (float)u.z);
                    uvs[j * (cols + 1) + i] = new Vector2((float)i / cols, (float)j / rows);
                }
            int t = 0;
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < cols; i++)
                {
                    int a = j * (cols + 1) + i, b = a + 1, c = a + cols + 1, d = c + 1;
                    tris[t++] = a; tris[t++] = c; tris[t++] = b; tris[t++] = b; tris[t++] = c; tris[t++] = d;
                }
            sphere = new Mesh { vertices = verts, uv = uvs, triangles = tris };
            sphere.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
            shellNormals = verts;
        }

        // ------------------------------------------------------------------------------------------------------
        // Per-frame
        // ------------------------------------------------------------------------------------------------------

        public static void Rebuild(CelestialBody body)
        {
            if (!NukeWorldDamage.TryGet(body.bodyName, out var r)) return;
            int stage = NukeWorldDamage.Stage(body);
            double th = NukeWorldDamage.Threshold(body);
            if (!vis.TryGetValue(body.bodyName, out var v)) vis[body.bodyName] = v = new Vis { body = body.bodyName };
            v.stage = stage; v.builtKt = r.kt;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            v.cracks = BuildCracks(body, r, stage, th);
            if (stage >= 1 && !r.shattered) BuildTextures(body, r, v, th);
            EnsureShared();
            if (v.lavaMat == null)
            {
                v.lavaMat = new Material(Find("KSP/Particles/Additive", "Legacy Shaders/Particles/Additive", "Sprites/Default")) { renderQueue = 3001 };
                v.charMat = new Material(Find("KSP/Particles/Alpha Blended", "Legacy Shaders/Particles/Alpha Blended", "Sprites/Default")) { renderQueue = 3000 };
            }
            v.lavaMat.mainTexture = v.lava; v.charMat.mainTexture = v.charTex;
            if (v.lavaMat.HasProperty("_TintColor")) v.lavaMat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            if (v.charMat.HasProperty("_TintColor")) v.charMat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            localDirty = true; localHotUntil = Time.time + 90f; fissureOpenStart = Time.time;      // the ground is rebuilt a moment after the damage: re-drape the lava on it
            Debug.Log("[BDNukes]: " + body.bodyName + ": " + v.cracks.Count + " cracks, stage " + stage + " drawn in " + sw.ElapsedMilliseconds + " ms.");
        }

        static bool localDirty;
        static float nextLocalRefresh, localHotUntil, fissureOpenStart = -100f;

        /// <summary>Called every frame (all scenes with scaled space).</summary>
        public static void Draw()
        {
            BeginFrame();
            if (!NukeSettings.Current.worldDamage) return;
            NukeWorldDamage.Reapply();
            UploadTextures();
            foreach (var r in new List<NukeWorldRecord>(NukeWorldDamage.All))
            {
                var body = FlightGlobals.GetBodyByName(r.body);
                if (body == null) continue;
                if (dirty.Remove(r.body) || !vis.ContainsKey(r.body)) Rebuild(body);
                var v = Get(r.body);
                if (v == null) continue;
                if (!r.shattered && NukeWorldDamage.Heal(body, r)) { dirty.Add(r.body); NukeWorldDamage.SyncRuins(body, r); NukeWorldDamage.ApplyAtmosphere(body, r); }
                if (r.shattered) { debrisJobs.Add(new Job { body = body, r = r, v = v }); continue; }
                if (v.stage >= 1) shellJobs.Add(new Job { body = body, r = r, v = v });
                if (v.stage >= 2 && PrepareLocal(body, r, v)) localJobs.Add(new Job { body = body, r = r, v = v });
            }
        }

        // The drawing itself happens in each camera's pre-cull, from that camera's own final pose: positions worked out
        // earlier in the frame (LateUpdate) lag KSP's floating origin and camera by a frame, so the cracks and lava
        // appeared to jump about whenever the camera moved.
        sealed class Job { public CelestialBody body; public NukeWorldRecord r; public Vis v; }
        static readonly List<Job> shellJobs = new List<Job>(), localJobs = new List<Job>(), debrisJobs = new List<Job>();

        internal static void BeginFrame() { shellJobs.Clear(); localJobs.Clear(); debrisJobs.Clear(); }

        internal static void PreCull(Camera cam)
        {
            if (cam == null || (shellJobs.Count == 0 && localJobs.Count == 0 && debrisJobs.Count == 0)) return;
            bool scaled = (ScaledCamera.Instance != null && cam == ScaledCamera.Instance.cam) || (PlanetariumCamera.fetch != null && cam == PlanetariumCamera.Camera);
            if (scaled) foreach (var j in shellJobs) RenderShell(cam, j.body, j.r, j.v);
            if (HighLogic.LoadedSceneIsFlight && FlightCamera.fetch != null && (cam == FlightCamera.fetch.mainCamera || cam.name == "Camera 00" || cam.name == "Camera 01"))
                foreach (var j in localJobs) RenderLocal(cam, j.body, j.r, j.v);
            if (debrisJobs.Count > 0 && cam == NukeSpaceFx.ViewCamera())
                foreach (var j in debrisJobs) NukeMoonDebris.Draw(j.body, j.r);
        }

        static void RenderShell(Camera cam, CelestialBody body, NukeWorldRecord r, Vis v)
        {
            if (v.lava == null || sphere == null) return;
            Vector3 c = ScaledSpace.LocalToScaledSpace(body.position);
            Vector3 ex = ScaledSpace.LocalToScaledSpace(body.GetWorldSurfacePosition(0, 0, 0)) - c;
            Vector3 ey = ScaledSpace.LocalToScaledSpace(body.GetWorldSurfacePosition(90, 0, 0)) - c;
            Vector3 ez = ScaledSpace.LocalToScaledSpace(body.GetWorldSurfacePosition(0, 90, 0)) - c;
            // A free flight view can move hundreds of km while the scaled
            // camera only follows its rotation. Project the shell from the
            // same eye as the terrain and cloud, without moving either camera.
            float weight = 0f;
            if (v.stage >= 2 && HighLogic.LoadedSceneIsFlight && !MapView.MapIsEnabled &&
                body == FlightGlobals.currentMainBody && FlightCamera.fetch != null && FlightCamera.fetch.mainCamera != null)
            {
                weight = NukeExtreme.Weight((float)v.builtKt);
                if (weight > 0f)
                {
                    var eye = FlightCamera.fetch.mainCamera.transform;
                    Vector3 offset = cam.transform.position - ScaledSpace.LocalToScaledSpace(eye.position);
                    c += offset * weight;
                }
            }
            const float k = NukeExtreme.ShellScale;
            var m = new Matrix4x4();
            m.SetColumn(0, new Vector4(ex.x * k, ex.y * k, ex.z * k, 0f));
            m.SetColumn(1, new Vector4(ey.x * k, ey.y * k, ey.z * k, 0f));
            m.SetColumn(2, new Vector4(ez.x * k, ez.y * k, ez.z * k, 0f));
            m.SetColumn(3, new Vector4(c.x, c.y, c.z, 1f));
            Mesh shell = sphere;
            if (weight > 0f)
            {
                // Both particle materials draw two-sided. Fade their vertex
                // alpha together so neither the hot core nor its dark halo
                // wraps over the limb. Only the local body's flight draw uses
                // this mesh, leaving map views and other planets untouched.
                Vector3 view = m.inverse.MultiplyPoint3x4(cam.transform.position);
                float distance = view.magnitude;
                float edge = NukeExtreme.ShellEdge(distance);
                if (weight >= 1f && edge >= 1f) return;
                Vector3 direction = view / Mathf.Max(.001f, distance);
                if (flightShell == null)
                {
                    flightShell = UnityEngine.Object.Instantiate(sphere);
                    flightShell.MarkDynamic();
                    shellColors = new Color32[shellNormals.Length];
                }
                for (int i = 0; i < shellNormals.Length; i++)
                {
                    Vector3 normal = shellNormals[i];
                    float alignment = Vector3.Dot(direction, normal);
                    float detail = alignment <= edge ? 0f : NukeExtreme.ShellDetail(edge, alignment, (view - normal).magnitude);
                    float alpha = Mathf.Lerp(1f, detail, weight);
                    shellColors[i] = new Color32(255, 255, 255, (byte)(255f * alpha));
                }
                flightShell.colors32 = shellColors;
                shell = flightShell;
            }
            double daysSince = (Planetarium.GetUniversalTime() - r.lastUT) / 21600d;
            float heat = Mathf.Lerp(1f, 0.3f, Mathf.SmoothStep(0f, 1f, (float)(daysSince / 40d)));
            float pulse = 0.78f + 0.22f * Mathf.Sin(Time.time * 0.9f + (float)(r.seed % 100));
            if (v.lavaMat.HasProperty("_TintColor")) v.lavaMat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f * heat * pulse));
            Graphics.DrawMesh(shell, m, v.charMat, 10, cam, 0, null, false, false);
            if (v.stage >= 2) Graphics.DrawMesh(shell, m, v.lavaMat, 10, cam, 0, null, false, false);
        }

        // ------------------------------------------------------------------------------------------------------
        // Lava on the ground round the active vessel
        // ------------------------------------------------------------------------------------------------------

        struct RP { public double lat, lon, alt; public float w; }
        static readonly List<List<RP>> ribbons = new List<List<RP>>();
        static Mesh lavaRibbon, charRibbon;
        static Vector3d builtAround;
        static string builtBody;
        static int vertCount;

        static bool PrepareLocal(CelestialBody body, NukeWorldRecord r, Vis v)
        {
            var av = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || av == null || av.mainBody != body || v.cracks == null || v.cracks.Count == 0) return false;
            if (av.altitude > 120000d + body.Radius * 0.2d && !body.atmosphere) return false;
            Vector3d here = body.GetRelSurfaceNVector(av.latitude, av.longitude);
            if (Time.time > nextLocalRefresh) { nextLocalRefresh = Time.time + 15f; if (Time.time < localHotUntil) localDirty = true; }
            if (localDirty || builtBody != body.bodyName || Vector3d.Dot(here, builtAround) < Math.Cos(2500d / body.Radius))
            {
                BuildLocal(body, v, here);
                localDirty = false; builtBody = body.bodyName; builtAround = here;
            }
            return lavaRibbon != null && ribbons.Count > 0;
        }

        static void RenderLocal(Camera cam, CelestialBody body, NukeWorldRecord r, Vis v)
        {
            if (lavaRibbon == null || ribbons.Count == 0) return;
            if (vertsFrame != Time.frameCount) { vertsFrame = Time.frameCount; UpdateRibbonVerts(body); }      // near and far cameras share one update
            if (ribbonMatLava == null)
            {
                ribbonMatLava = new Material(Find("KSP/Particles/Additive", "Legacy Shaders/Particles/Additive", "Sprites/Default")) { renderQueue = 2999 };
                ribbonMatChar = new Material(Find("KSP/Particles/Alpha Blended", "Legacy Shaders/Particles/Alpha Blended", "Sprites/Default")) { renderQueue = 2998 };
                ribbonTex = ribbonTex ?? MakeRibbonTexture();
                ribbonMatLava.mainTexture = ribbonTex; ribbonMatChar.mainTexture = ribbonTex;
            }
            double daysSince = (Planetarium.GetUniversalTime() - r.lastUT) / 21600d;
            float heat = Mathf.Lerp(1f, 0.3f, Mathf.SmoothStep(0f, 1f, (float)(daysSince / 40d)));
            float pulse = 0.8f + 0.2f * Mathf.Sin(Time.time * 1.3f);
            if (ribbonMatLava.HasProperty("_TintColor")) ribbonMatLava.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f * heat * pulse));
            if (ribbonMatChar.HasProperty("_TintColor")) ribbonMatChar.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.4f));
            Graphics.DrawMesh(charRibbon, Matrix4x4.identity, ribbonMatChar, 0, cam, 0, null, false, false);
            Graphics.DrawMesh(lavaRibbon, Matrix4x4.identity, ribbonMatLava, 0, cam, 0, null, false, false);
        }

        static int vertsFrame = -1;
        static Material ribbonMatLava, ribbonMatChar;

        static Texture2D MakeRibbonTexture()
        {
            const int w = 64;
            var px = new Color32[w];
            for (int x = 0; x < w; x++)
            {
                float u = Mathf.Abs(x / (float)(w - 1) * 2f - 1f);            // 0 centre .. 1 edge
                float core = Mathf.Pow(1f - u, 1.6f);
                Color hot = new Color(1f, 0.93f, 0.6f), mid = new Color(1f, 0.38f, 0.07f);
                Color c = Color.Lerp(mid, hot, Mathf.Clamp01(core * 1.4f));
                px[x] = new Color32((byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), (byte)(255 * Mathf.Clamp01(core * 1.15f)));
            }
            var t = new Texture2D(w, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.SetPixels32(px); t.Apply(false);
            return t;
        }

        static void BuildLocal(CelestialBody body, Vis v, Vector3d here)
        {
            ribbons.Clear();
            double reach = 45000d / body.Radius;                    // rad
            double cosReach = Math.Cos(Math.Min(reach, 1.2d));
            var rng = new System.Random(v.stage * 7919 + 17);
            int points = 0;
            foreach (var c in v.cracks)
            {
                List<RP> cur = null;
                for (int i = 0; i < c.pts.Count && points < 2400; i++)
                {
                    if (Vector3d.Dot(c.pts[i], here) < cosReach) { cur = null; continue; }
                    Vector3d a = c.pts[i], b = i + 1 < c.pts.Count ? c.pts[i + 1] : a;
                    double segM = Math.Acos(Math.Max(-1d, Math.Min(1d, Vector3d.Dot(a, b)))) * body.Radius;
                    int sub = Mathf.Clamp(Mathf.CeilToInt((float)(segM / 140d)), 1, 60);
                    float taper = 1f - 0.65f * i / Mathf.Max(1, c.pts.Count - 1);
                    Vector3d side = Vector3d.Cross(a, b);
                    if (side.sqrMagnitude > 1e-18) side.Normalize();
                    if (cur == null) { cur = new List<RP>(); ribbons.Add(cur); }
                    for (int s = 0; s < sub && points < 3600; s++)
                    {
                        double f = (double)s / sub;
                        Vector3d p = (a * (1d - f) + b * f).normalized;
                        // a little wander between the walk's own points
                        double wob = (rng.NextDouble() - 0.5) * 2d * Math.Min(60d, segM / sub * 0.35d) / body.Radius;
                        p = (p + side * wob).normalized;
                        double lat, lon; LatLon(p, out lat, out lon);
                        double ground = body.pqsController != null ? body.TerrainAltitude(lat, lon, true) : 0d;
                        if (body.ocean && ground < 0d) ground = 0d;
                        if (cur.Count > 0) ground = cur[cur.Count - 1].alt + Math.Max(-90d, Math.Min(90d, ground - cur[cur.Count - 1].alt));   // never a wall between two points
                        cur.Add(new RP { lat = lat, lon = lon, alt = ground, w = Mathf.Clamp(c.widthM * taper * 0.5f, 10f, 650f) });
                        points++;
                    }
                }
            }
            // geometry: two vertices per point, rebuilt positions each frame
            vertCount = 0;
            foreach (var rb in ribbons) if (rb.Count >= 2) vertCount += rb.Count * 2;
            var uv = new Vector2[vertCount];
            var tris = new List<int>();
            int vi = 0;
            foreach (var rb in ribbons)
            {
                if (rb.Count < 2) continue;
                for (int k = 0; k < rb.Count; k++)
                {
                    uv[vi + 2 * k] = new Vector2(0f, k * 0.1f);
                    uv[vi + 2 * k + 1] = new Vector2(1f, k * 0.1f);
                    if (k + 1 < rb.Count)
                    {
                        int a = vi + 2 * k, b = a + 1, c2 = a + 2, d = a + 3;
                        tris.Add(a); tris.Add(c2); tris.Add(b); tris.Add(b); tris.Add(c2); tris.Add(d);
                        tris.Add(a); tris.Add(b); tris.Add(c2); tris.Add(b); tris.Add(d); tris.Add(c2);
                    }
                }
                vi += rb.Count * 2;
            }
            lavaRibbon = new Mesh { indexFormat = vertCount > 60000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            charRibbon = new Mesh { indexFormat = lavaRibbon.indexFormat };
            lavaRibbon.vertices = new Vector3[vertCount]; charRibbon.vertices = new Vector3[vertCount];
            lavaRibbon.uv = uv; charRibbon.uv = uv;
            lavaRibbon.triangles = tris.ToArray(); charRibbon.triangles = tris.ToArray();
            lavaRibbon.bounds = charRibbon.bounds = new Bounds(Vector3.zero, Vector3.one * 2e7f);
            lavaVerts = new Vector3[vertCount]; charVerts = new Vector3[vertCount];
        }

        static Vector3[] lavaVerts, charVerts;

        static Vector3[] wpos = new Vector3[256];

        static void UpdateRibbonVerts(CelestialBody body)
        {
            if (lavaVerts == null) return;
            int vi = 0;
            float open = Mathf.SmoothStep(0.06f, 1f, (Time.time - fissureOpenStart) / 9f);        // the crust splits open over a few seconds
            foreach (var rb in ribbons)
            {
                if (rb.Count < 2) continue;
                if (wpos.Length < rb.Count) wpos = new Vector3[rb.Count + 64];
                for (int k = 0; k < rb.Count; k++) wpos[k] = body.GetWorldSurfacePosition(rb[k].lat, rb[k].lon, rb[k].alt + 2.5d);
                for (int k = 0; k < rb.Count; k++)
                {
                    var p = rb[k];
                    Vector3 w0 = wpos[k];
                    Vector3 up = (w0 - (Vector3)body.position).normalized;
                    Vector3 wa = k > 0 ? wpos[k - 1] : w0;
                    Vector3 wb = k + 1 < rb.Count ? wpos[k + 1] : w0;
                    Vector3 tan = (wb - wa);
                    if (tan.sqrMagnitude < 1e-6f) tan = Vector3.Cross(up, Vector3.forward);
                    Vector3 lat = Vector3.Cross(up, tan).normalized;
                    lavaVerts[vi + 2 * k] = w0 - lat * p.w * open; lavaVerts[vi + 2 * k + 1] = w0 + lat * p.w * open;
                    charVerts[vi + 2 * k] = w0 - lat * p.w * 2.3f * open - up * 0.5f; charVerts[vi + 2 * k + 1] = w0 + lat * p.w * 2.3f * open - up * 0.5f;
                }
                vi += rb.Count * 2;
            }
            lavaRibbon.vertices = lavaVerts; charRibbon.vertices = charVerts;
        }
    }

    /// <summary>Draws the world damage every frame in the scenes that show planets.</summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    public class NukeWorldVisualsRunner : MonoBehaviour
    {
        void OnEnable() { Camera.onPreCull += NukeWorldVisuals.PreCull; }
        void OnDisable() { Camera.onPreCull -= NukeWorldVisuals.PreCull; }

        void LateUpdate()
        {
            if (!(HighLogic.LoadedSceneIsFlight || HighLogic.LoadedScene == GameScenes.TRACKSTATION || HighLogic.LoadedScene == GameScenes.SPACECENTER)) return;
            try { NukeWorldVisuals.Draw(); }
            catch (Exception e)
            {
                if (!failed) { failed = true; Debug.LogError("[BDNukes]: World damage drawing failed: " + e); }
            }
        }

        static bool failed;
    }
}
