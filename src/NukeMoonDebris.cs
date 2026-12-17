using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// The breakup of a shattered moon and the ring it becomes, drawn in scaled space.
    ///
    /// Timeline (seconds since the shatter): the moon glows for a short fuse, then goes up in a fireball; 44 great chunks tear
    /// away at a good fraction of the moon's escape speed (the first ~40 s play at an eased, compressed pace so the eye can follow
    /// the breakup), each chunk fractures into about 150 rocks, and from then on every rock moves on a real Keplerian orbit round
    /// the planet in real time. Over a few weeks of game time collisions are modelled by damping each rock's eccentricity and
    /// inclination while keeping its energy, and the orbits gather into a banded, thin ring with gaps, lit by the Sun and cut by
    /// the planet's shadow. A soft dust disc with the same radial profile fills the gaps between the rocks at a distance.
    /// Everything is a pure function of the shatter time and the saved seed, so reloading a save gives the same ring.
    /// </summary>
    internal static class NukeMoonDebris
    {
        const double Fuse = 2.5;            // s of glow before the moon goes
        const double Tc = 40.0;             // s the compressed breakup lasts
        const double SimEnd = 2000.0;       // s of drift the breakup stands for
        const double Day = 21600.0;
        const double T1 = 2.0 * Day, T2 = 45.0 * Day;     // collisions start to settle the ring / have settled it
        const int Chunks = 44, PerChunk = 150;
        const float RingHalf = 0.13f;       // ring half-width as a fraction of the moon's orbit radius

        sealed class Field
        {
            public int seed, n;
            public double utB, mu, sqrtMu, parentR, moonR, aMoon;
            public Vector3d nRing;
            public Vector3d[] cq, cv;
            public float[] cSize, cTf, cSpin;
            public double[] cSf;
            public Vector3[] cAxis, cShape;
            public Quaternion[] cRot;
            public int[] chunk;
            public Vector3d[] off, kick;
            public Vector3[] bx, by, bz;
            public float[] shade, hot;
            public bool[] alive;
            public double[] aRaw, eRaw, aFin, eFin, M0;
            public Vector3[] P, Q;
            public Quaternion[] qFin;
            public float[] profile;             // radial density, 0..1, 256 samples across the ring
            public Texture2D dustTex;
            public Mesh[] meshes = new Mesh[2];
            public Vector3[][] mv = new Vector3[2][];
            public Color32[][] mc = new Color32[2][];
            public Mesh chunkMesh; public Vector3[] chunkV; public Color32[] chunkC;
            public Mesh dust; public Vector3[] dustLocal; public Color[] dustCol;
            public int bound, lost;
            public Color baseColor;
        }

        static readonly Dictionary<string, Field> fields = new Dictionary<string, Field>();
        static Material solid, dustMat;
        static Mesh glowMesh;
        static readonly List<Vector3> gv = new List<Vector3>();
        static readonly List<Vector2> guv = new List<Vector2>();
        static readonly List<Color> gc = new List<Color>();
        static readonly List<int> gt = new List<int>();
        static int ringTick; static int frameParity;

        // ------------------------------------------------------------------------------------------------ time

        /// <summary>Sim-seconds of drift at tb real seconds after the break: starts at ~150x and eases to real time at Tc.</summary>
        static double Sim(double tb)
        {
            if (tb <= 0d) return 0d;
            if (tb >= Tc) return SimEnd + (tb - Tc);
            double u = tb / Tc, c = 3d * (SimEnd - Tc) / Tc;
            return tb + c * (Tc / 3d) * (1d - Math.Pow(1d - u, 3d));
        }

        static double Smooth(double x) { x = x < 0d ? 0d : x > 1d ? 1d : x; return x * x * (3d - 2d * x); }

        // ------------------------------------------------------------------------------------------------ build

        static Vector3d RandUnit(System.Random r)
        {
            double u = r.NextDouble() * 2d - 1d, a = r.NextDouble() * 2d * Math.PI, s = Math.Sqrt(Math.Max(0d, 1d - u * u));
            return new Vector3d(s * Math.Cos(a), u, s * Math.Sin(a));
        }

        static Color BodyColor(string name)
        {
            switch (name)
            {
                case "Mun": return new Color(0.56f, 0.55f, 0.53f);
                case "Minmus": return new Color(0.62f, 0.82f, 0.76f);
                case "Ike": return new Color(0.5f, 0.46f, 0.43f);
                case "Gilly": return new Color(0.45f, 0.4f, 0.36f);
                case "Tylo": return new Color(0.6f, 0.58f, 0.55f);
                case "Vall": return new Color(0.7f, 0.75f, 0.8f);
                case "Bop": return new Color(0.45f, 0.41f, 0.38f);
                default: return new Color(0.52f, 0.5f, 0.47f);
            }
        }

        static Field Get(CelestialBody body, NukeWorldRecord r)
        {
            double utB = r.shatterUT + Fuse;
            if (fields.TryGetValue(body.bodyName, out var f) && f.seed == r.seed && Math.Abs(f.utB - utB) < 1e-6) return f;
            try { f = Build(body, r, utB); }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't build the breakup of " + body.bodyName + ": " + e); f = null; }
            if (f != null) fields[body.bodyName] = f;
            return f;
        }

        static Field Build(CelestialBody body, NukeWorldRecord r, double utB)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var parent = body.referenceBody;
            var orb = body.orbit;
            var f = new Field { seed = r.seed, utB = utB, mu = parent.gravParameter, parentR = parent.Radius, moonR = body.Radius, baseColor = BodyColor(body.bodyName) };
            f.sqrtMu = Math.Sqrt(f.mu);
            var rng = new System.Random(r.seed ^ 0x2f3a1c5);
            double vEsc = Math.Sqrt(2d * body.gravParameter / body.Radius);
            double inv = ScaledSpace.InverseScaleFactor;

            Vector3d c0 = orb.getRelativePositionAtUT(utB).xzy, v0 = orb.getOrbitalVelocityAtUT(utB).xzy;
            f.nRing = Vector3d.Cross(c0, v0).normalized;
            f.aMoon = 1d / (2d / c0.magnitude - v0.sqrMagnitude / f.mu);
            Vector3d cEnd = orb.getRelativePositionAtUT(utB + SimEnd).xzy, vEnd = orb.getOrbitalVelocityAtUT(utB + SimEnd).xzy;

            // the great chunks
            f.cq = new Vector3d[Chunks]; f.cv = new Vector3d[Chunks]; f.cSize = new float[Chunks]; f.cTf = new float[Chunks]; f.cSf = new double[Chunks];
            f.cSpin = new float[Chunks]; f.cAxis = new Vector3[Chunks]; f.cShape = new Vector3[Chunks * 12]; f.cRot = new Quaternion[Chunks];
            for (int c = 0; c < Chunks; c++)
            {
                Vector3d dir = RandUnit(rng);
                f.cq[c] = dir * (f.moonR * (0.3d + 0.6d * Math.Sqrt(rng.NextDouble())));   // the great chunks start packed into the moon's own outline, so it reads as the moon cracking apart
                Vector3d vd = (dir + RandUnit(rng) * 0.35).normalized;
                f.cv[c] = vd * (vEsc * (0.06d + 0.4d * Math.Pow(rng.NextDouble(), 1.6)));
                f.cSize[c] = (float)(f.moonR * (0.2d + 0.16d * rng.NextDouble()));
                f.cTf[c] = (float)(5d + 23d * rng.NextDouble());
                f.cSf[c] = Sim(f.cTf[c]);
                f.cSpin[c] = (float)(10d + 50d * rng.NextDouble());
                f.cAxis[c] = (Vector3)RandUnit(rng);
                f.cRot[c] = UnityEngine.Random.rotationUniform;
                for (int k = 0; k < 12; k++) f.cShape[c * 12 + k] = Vector3.one * (float)(0.72d + 0.56d * rng.NextDouble());
            }

            // their fragments
            int total = Chunks * PerChunk;
            f.n = total;
            f.chunk = new int[total]; f.off = new Vector3d[total]; f.kick = new Vector3d[total];
            f.bx = new Vector3[total]; f.by = new Vector3[total]; f.bz = new Vector3[total];
            f.shade = new float[total]; f.hot = new float[total]; f.alive = new bool[total];
            f.aRaw = new double[total]; f.eRaw = new double[total]; f.aFin = new double[total]; f.eFin = new double[total]; f.M0 = new double[total];
            f.P = new Vector3[total]; f.Q = new Vector3[total]; f.qFin = new Quaternion[total];
            var keys = new List<double>(); var ids = new List<int>();
            for (int i = 0; i < total; i++)
            {
                int c = i / PerChunk; f.chunk[i] = c;
                double u = rng.NextDouble();
                f.off[i] = RandUnit(rng) * (f.cSize[c] * 0.9d * Math.Pow(rng.NextDouble(), 1d / 3d));
                f.kick[i] = RandUnit(rng) * (vEsc * (0.02d + 0.14d * Math.Pow(rng.NextDouble(), 1.5)));
                double size = f.moonR * (0.010d + 0.030d * Math.Pow(u, 2.6)) * inv;
                var rot = UnityEngine.Random.rotationUniform;
                f.bx[i] = rot * Vector3.right * (float)(size * (0.55 + 0.95 * rng.NextDouble()));
                f.by[i] = rot * Vector3.up * (float)(size * (0.55 + 0.95 * rng.NextDouble()));
                f.bz[i] = rot * Vector3.forward * (float)(size * (0.55 + 0.95 * rng.NextDouble()));
                f.shade[i] = (float)(0.7 + 0.55 * rng.NextDouble());
                f.hot[i] = (float)rng.NextDouble();

                // the orbit it ends up on after the compressed breakup
                Vector3d pos = cEnd + f.cq[c] + f.cv[c] * SimEnd + f.off[i] + f.kick[i] * (SimEnd - f.cSf[c]);
                Vector3d vel = vEnd + f.cv[c] + f.kick[i];
                double rm = pos.magnitude, energy = vel.sqrMagnitude * 0.5 - f.mu / rm;
                if (energy >= -1e-9 * f.mu / rm) { f.lost++; continue; }
                double a = -f.mu / (2d * energy);
                Vector3d h = Vector3d.Cross(pos, vel);
                double hm = h.magnitude;
                if (hm < 1d) { f.lost++; continue; }
                Vector3d ev = Vector3d.Cross(vel, h) / f.mu - pos / rm;
                double e = ev.magnitude;
                if (e >= 0.97 || a * (1d - e) < f.parentR * 1.04) { f.lost++; continue; }   // leaves, or comes down on the planet
                Vector3d N = h / hm, Pd = e > 1e-7 ? ev / e : pos / rm, Qd = Vector3d.Cross(N, Pd);
                double nu = Math.Atan2(Vector3d.Dot(Qd, pos) / rm, Vector3d.Dot(Pd, pos) / rm);
                double E0 = 2d * Math.Atan2(Math.Sqrt(1d - e) * Math.Sin(nu * 0.5), Math.Sqrt(1d + e) * Math.Cos(nu * 0.5));
                f.aRaw[i] = a; f.eRaw[i] = e; f.M0[i] = E0 - e * Math.Sin(E0);
                f.P[i] = (Vector3)Pd; f.Q[i] = (Vector3)Qd;
                Vector3d nFin = (f.nRing + RandUnit(rng) * 0.004).normalized;
                f.qFin[i] = Quaternion.FromToRotation((Vector3)N, (Vector3)nFin);
                f.eFin[i] = 0.002 + 0.006 * rng.NextDouble();
                f.alive[i] = true; f.bound++;
                keys.Add(a); ids.Add(i);
            }

            // the ring's radial structure: a few dense bands, a gap, diffuse haze
            const int G = 1024;
            var pdf = new double[G + 1]; var cdf = new double[G + 1];
            int bands = 3 + rng.Next(3);
            var bc = new double[bands]; var bs = new double[bands]; var bw = new double[bands];
            for (int k = 0; k < bands; k++) { bc[k] = -0.75 + 1.5 * (k + rng.NextDouble() * 0.8) / bands; bs[k] = 0.04 + 0.08 * rng.NextDouble(); bw[k] = 0.5 + rng.NextDouble(); }
            double gap = -0.2 + 0.6 * rng.NextDouble();
            for (int g = 0; g <= G; g++)
            {
                double z = -1d + 2d * g / G, d = 0.1;
                for (int k = 0; k < bands; k++) d += bw[k] * Math.Exp(-0.5 * (z - bc[k]) * (z - bc[k]) / (bs[k] * bs[k]));
                d *= 1d - 0.93 * Math.Exp(-0.5 * (z - gap) * (z - gap) / (0.035 * 0.035));
                d *= 1d - Smooth((Math.Abs(z) - 0.9) / 0.1);
                pdf[g] = Math.Max(0d, d);
                cdf[g] = (g > 0 ? cdf[g - 1] : 0d) + pdf[g];
            }
            for (int g = 0; g <= G; g++) cdf[g] /= cdf[G];
            double pmax = 0d; foreach (var d in pdf) pmax = Math.Max(pmax, d);
            f.profile = new float[256];
            for (int k = 0; k < 256; k++) f.profile[k] = (float)(pdf[(int)((k / 255d) * G)] / pmax);

            // rank the surviving rocks by semi-major axis so neighbours stay neighbours as the ring gathers
            var karr = keys.ToArray(); var iarr = ids.ToArray();
            Array.Sort(karr, iarr);
            for (int k = 0; k < iarr.Length; k++)
            {
                double q = (k + rng.NextDouble()) / iarr.Length;
                int lo = 0, hi = G;
                while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (cdf[mid] < q) lo = mid; else hi = mid; }
                double span = cdf[hi] - cdf[lo], t = span > 1e-12 ? (q - cdf[lo]) / span : 0d;
                double z = -1d + 2d * (lo + t) / G;
                f.aFin[iarr[k]] = f.aMoon * (1d + RingHalf * z);
            }

            // meshes
            for (int m = 0; m < 2; m++)
            {
                int pieces = (total + 1 - m) / 2, nv = pieces * 12;
                f.mv[m] = new Vector3[nv]; f.mc[m] = new Color32[nv];
                var idx = new int[nv];
                for (int k = 0; k < nv; k++) idx[k] = k;
                f.meshes[m] = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                f.meshes[m].MarkDynamic();
                f.meshes[m].vertices = f.mv[m]; f.meshes[m].colors32 = f.mc[m]; f.meshes[m].SetIndices(idx, MeshTopology.Triangles, 0);
                f.meshes[m].bounds = new Bounds(Vector3.zero, Vector3.one * 1e8f);
            }
            f.chunkV = new Vector3[Chunks * 240]; f.chunkC = new Color32[Chunks * 240];
            var cidx = new int[Chunks * 240]; for (int k = 0; k < cidx.Length; k++) cidx[k] = k;
            f.chunkMesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            f.chunkMesh.MarkDynamic();
            f.chunkMesh.vertices = f.chunkV; f.chunkMesh.colors32 = f.chunkC; f.chunkMesh.SetIndices(cidx, MeshTopology.Triangles, 0);
            f.chunkMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e8f);

            f.dustTex = MakeDust(f);
            BuildDust(f);
            Debug.Log("[BDNukes]: " + body.bodyName + " breakup built: " + f.bound + " rocks on orbits round " + parent.bodyName + ", " + f.lost + " lost to escape or impact, in " + sw.ElapsedMilliseconds + " ms.");
            return f;
        }

        static Texture2D MakeDust(Field f)
        {
            const int w = 512, h = 128;
            var px = new Color32[w * h];
            var rng = new System.Random(f.seed ^ 0x77);
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1), d = f.profile[Mathf.Clamp((int)(v * 255f), 0, 255)];
                for (int x = 0; x < w; x++)
                {
                    float grain = 0.55f + 0.45f * (float)rng.NextDouble();
                    float stripe = 0.8f + 0.2f * Mathf.Sin(y * 1.7f + x * 0.013f);
                    byte a = (byte)Mathf.Clamp(d * grain * stripe * 255f, 0f, 255f);
                    Color c = f.baseColor * (0.8f + 0.4f * grain);
                    px[y * w + x] = new Color32((byte)Mathf.Min(255f, c.r * 255f * 1.4f), (byte)Mathf.Min(255f, c.g * 255f * 1.4f), (byte)Mathf.Min(255f, c.b * 255f * 1.4f), a);
                }
            }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            t.SetPixels32(px); t.Apply(false);
            return t;
        }

        static void BuildDust(Field f)
        {
            const int seg = 360, rad = 24;
            float hw = RingHalf * 1.08f;
            f.dustLocal = new Vector3[(seg + 1) * (rad + 1)];
            f.dustCol = new Color[f.dustLocal.Length];
            var uvs = new Vector2[f.dustLocal.Length];
            var tris = new int[seg * rad * 6];
            for (int i = 0; i <= seg; i++)
                for (int j = 0; j <= rad; j++)
                {
                    float a = 2f * Mathf.PI * i / seg, rr = 1f + hw * (2f * j / rad - 1f);
                    int k = i * (rad + 1) + j;
                    f.dustLocal[k] = new Vector3(Mathf.Cos(a) * rr, 0f, Mathf.Sin(a) * rr);
                    uvs[k] = new Vector2(i / (float)seg * 10f, j / (float)rad);
                    f.dustCol[k] = Color.white;
                }
            int t = 0;
            for (int i = 0; i < seg; i++)
                for (int j = 0; j < rad; j++)
                {
                    int a = i * (rad + 1) + j, b = a + 1, c = a + rad + 1, d = c + 1;
                    tris[t++] = a; tris[t++] = b; tris[t++] = c; tris[t++] = b; tris[t++] = d; tris[t++] = c;
                }
            f.dust = new Mesh { vertices = f.dustLocal, uv = uvs, triangles = tris };
            f.dust.MarkDynamic();
            f.dust.bounds = new Bounds(Vector3.zero, new Vector3(4f, 1f, 4f));
        }

        // ------------------------------------------------------------------------------------------------ orbits

        static Vector3d Kepler(Field f, int i, double t)
        {
            double aR = f.aRaw[i], aF = f.aFin[i];
            double s = Smooth((t - T1) / (T2 - T1));
            double a = aR + (aF - aR) * s, e = f.eRaw[i] + (f.eFin[i] - f.eRaw[i]) * s;
            double nRaw = f.sqrtMu / (aR * Math.Sqrt(aR)), M;
            if (t <= T1) M = f.M0[i] + nRaw * t;
            else
            {
                double te = Math.Min(t, T2), tm = 0.5 * (T1 + te);
                double am = aR + (aF - aR) * Smooth((tm - T1) / (T2 - T1)), ae = aR + (aF - aR) * Smooth((te - T1) / (T2 - T1));
                double n1 = nRaw, nm = f.sqrtMu / (am * Math.Sqrt(am)), ne = f.sqrtMu / (ae * Math.Sqrt(ae));
                M = f.M0[i] + nRaw * T1 + (te - T1) / 6d * (n1 + 4d * nm + ne);
                if (t > T2) M += f.sqrtMu / (aF * Math.Sqrt(aF)) * (t - T2);
            }
            M %= 2d * Math.PI;
            double E = M + e * Math.Sin(M);
            for (int k = 0; k < 5; k++) E -= (E - e * Math.Sin(E) - M) / (1d - e * Math.Cos(E));
            double x = a * (Math.Cos(E) - e), y = a * Math.Sqrt(1d - e * e) * Math.Sin(E);
            Vector3 P = f.P[i], Q = f.Q[i];
            if (s > 0d)
            {
                var q = s >= 1d ? f.qFin[i] : Quaternion.Slerp(Quaternion.identity, f.qFin[i], (float)s);
                P = q * P; Q = q * Q;
            }
            return new Vector3d(P.x * x + Q.x * y, P.y * x + Q.y * y, P.z * x + Q.z * y);
        }

        // ------------------------------------------------------------------------------------------------ drawing

        static Shader FindShader(params string[] names)
        {
            foreach (var n in names) { var s = Shader.Find(n); if (s != null) return s; }
            return null;
        }

        static void EnsureMaterials()
        {
            if (solid == null)
            {
                var sh = FindShader("Hidden/Internal-Colored", "Sprites/Default");
                solid = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 2001 };
                if (solid.HasProperty("_Cull")) solid.SetInt("_Cull", 0);
                if (solid.HasProperty("_ZWrite")) solid.SetInt("_ZWrite", 1);
                if (solid.HasProperty("_ZTest")) solid.SetInt("_ZTest", 4);
                if (solid.HasProperty("_SrcBlend")) solid.SetInt("_SrcBlend", 1);
                if (solid.HasProperty("_DstBlend")) solid.SetInt("_DstBlend", 0);
            }
            if (dustMat == null)
            {
                var sh = FindShader("KSP/Particles/Alpha Blended", "Legacy Shaders/Particles/Alpha Blended", "Sprites/Default");
                dustMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3000 };
                if (dustMat.HasProperty("_TintColor")) dustMat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            }
            if (glowMesh == null) { glowMesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; glowMesh.MarkDynamic(); }
        }

        static readonly Vector3[] Tet = { new Vector3(1, 1, 1) * 0.62f, new Vector3(1, -1, -1) * 0.62f, new Vector3(-1, 1, -1) * 0.62f, new Vector3(-1, -1, 1) * 0.62f };
        static readonly int[] TetF = { 0, 1, 2, 0, 3, 1, 0, 2, 3, 1, 3, 2 };

        static Color32 ToC32(float r, float g, float b)
        {
            return new Color32((byte)Mathf.Clamp(r * 255f, 0f, 255f), (byte)Mathf.Clamp(g * 255f, 0f, 255f), (byte)Mathf.Clamp(b * 255f, 0f, 255f), 255);
        }

        static readonly Vector3[] tp = new Vector3[4];
        static void Rock(Vector3[] V, Color32[] C, int vi, Vector3 c, Vector3 bx, Vector3 by, Vector3 bz, Vector3 L, float shade, Color baseCol, float heat)
        {
            for (int k = 0; k < 4; k++) tp[k] = c + bx * Tet[k].x + by * Tet[k].y + bz * Tet[k].z;
            for (int fc = 0; fc < 4; fc++)
            {
                Vector3 a = tp[TetF[fc * 3]], b = tp[TetF[fc * 3 + 1]], d = tp[TetF[fc * 3 + 2]];
                Vector3 n = Vector3.Cross(b - a, d - a).normalized;
                if (Vector3.Dot(n, (a + b + d) * (1f / 3f) - c) < 0f) n = -n;
                float lit = 0.14f + 0.86f * Mathf.Max(0f, Vector3.Dot(n, L));
                float k = lit * shade * (0.82f + 0.09f * fc + 0.12f * ((vi * 7919) % 5) / 5f);
                Color32 col = ToC32(baseCol.r * k + heat * 1.5f, baseCol.g * k + heat * 0.55f, baseCol.b * k + heat * 0.1f);
                V[vi] = a; V[vi + 1] = b; V[vi + 2] = d;
                C[vi] = col; C[vi + 1] = col; C[vi + 2] = col;
                vi += 3;
            }
        }

        static float Hash01(int x) { float h = Mathf.Sin(x * 12.9898f) * 43758.5453f; return h - Mathf.Floor(h); }

        /// <summary>The middle of an edge of a chunk, pushed out or in by a fixed amount for that edge.</summary>
        static Vector3 RockMid(Vector3 cc, Vector3 p, Vector3 q2, int chunk, int ia, int ib)
        {
            int lo = Mathf.Min(ia, ib), hi = Mathf.Max(ia, ib);
            float n = Hash01(chunk * 977 + lo * 31 + hi) * 2f - 1f;
            Vector3 mid = (p + q2) * 0.5f - cc;
            float r = 0.5f * ((p - cc).magnitude + (q2 - cc).magnitude);
            return cc + mid.normalized * r * (1f + 0.16f * n);
        }

        /// <summary>One lit triangle of a chunk: each corner is shaded with a mostly round normal.</summary>
        static void RockTri(Field f, ref int vi, Vector3 cc, Vector3 a, Vector3 b, Vector3 d, Vector3 L, Color rock, float heat, float jitter)
        {
            Vector3 n = Vector3.Cross(b - a, d - a).normalized;
            if (Vector3.Dot(n, (a + b + d) * (1f / 3f) - cc) < 0f) n = -n;
            f.chunkV[vi] = a; f.chunkV[vi + 1] = b; f.chunkV[vi + 2] = d;
            for (int vv = 0; vv < 3; vv++)
            {
                Vector3 pv = vv == 0 ? a : vv == 1 ? b : d;
                Vector3 nv = ((pv - cc).normalized * 0.7f + n * 0.3f).normalized;
                float k = (0.1f + 0.9f * Mathf.Max(0f, Vector3.Dot(nv, L))) * jitter;
                f.chunkC[vi + vv] = ToC32(rock.r * k + heat * 1.2f, rock.g * k + heat * 0.45f, rock.b * k + heat * 0.1f);
            }
            vi += 3;
        }

        static readonly Vector3[] ico;
        static readonly int[] icoF = { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
        static NukeMoonDebris()
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new[] { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0), new Vector3(0, -1, t), new Vector3(0, 1, t),
                            new Vector3(0, -1, -t), new Vector3(0, 1, -t), new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) };
            for (int i = 0; i < v.Length; i++) v[i] = v[i].normalized;
            ico = v;
        }

        static void GlowQuad(Vector3 c, float r, Color col, Vector3 right, Vector3 up)
        {
            int i = gv.Count;
            gv.Add(c - right * r - up * r); gv.Add(c + right * r - up * r); gv.Add(c + right * r + up * r); gv.Add(c - right * r + up * r);
            guv.Add(new Vector2(0, 0)); guv.Add(new Vector2(1, 0)); guv.Add(new Vector2(1, 1)); guv.Add(new Vector2(0, 1));
            for (int k = 0; k < 4; k++) gc.Add(col);
            gt.Add(i); gt.Add(i + 2); gt.Add(i + 1); gt.Add(i); gt.Add(i + 3); gt.Add(i + 2);
        }

        /// <summary>Called every frame for a shattered moon, from the world visuals.</summary>
        static CelestialBody focusBody; static Vector3 focusPos;

        /// <summary>Where the breakup is, in scaled space (the debris flies ahead of the moon along its orbit while time is compressed): for a camera that follows it.</summary>
        public static bool TryFocus(CelestialBody body, out Vector3 scaled)
        {
            scaled = focusPos;
            return focusBody == body;
        }

        public static void Draw(CelestialBody body, NukeWorldRecord r)
        {
            var parent = body.referenceBody;
            if (parent == null || body.orbit == null) return;
            if (!(HighLogic.LoadedSceneIsFlight || HighLogic.LoadedScene == GameScenes.TRACKSTATION)) return;
            double ut = Planetarium.GetUniversalTime();
            double tb = ut - (r.shatterUT + Fuse);            // negative while the fuse burns
            if (tb >= 0d) SetBodyVisible(body, false);
            var cam = NukeSpaceFx.ViewCamera();
            if (cam == null) return;
            NukeAssets.Init();
            EnsureMaterials();
            var f = Get(body, r);
            if (f == null) return;

            float inv = (float)ScaledSpace.InverseScaleFactor;
            Vector3 parentS = ScaledSpace.LocalToScaledSpace(parent.position);
            Vector3d relO = body.orbit.getRelativePositionAtUT(ut).xzy, relW = body.position - parent.position;
            Quaternion frame = Quaternion.identity;
            if (relO.magnitude > 1d && relW.magnitude > 1d && Vector3.Angle((Vector3)relO, (Vector3)relW) > 0.05f)
                frame = Quaternion.FromToRotation((Vector3)relO, (Vector3)relW);
            Vector3 sunS = ScaledSpace.LocalToScaledSpace(Planetarium.fetch.Sun.position);
            Vector3 L = (sunS - parentS).normalized;
            Vector3 right = cam.transform.right, up = cam.transform.up;
            float shadowR = (float)f.parentR * inv;

            gv.Clear(); guv.Clear(); gc.Clear(); gt.Clear();
            float moonRs = (float)f.moonR * inv;

            if (tb < 0d)
            {
                // the fuse: the moon swells with light
                Vector3 mc = ScaledSpace.LocalToScaledSpace(body.position);
                focusBody = body; focusPos = mc;
                float u = (float)((tb + Fuse) / Fuse);
                GlowQuad(mc, moonRs * (1.1f + 0.9f * u * u), new Color(1f, 0.6f, 0.25f, 0.15f + 0.6f * u), right, up);
                GlowQuad(mc, moonRs * (0.5f + 0.7f * u), new Color(1f, 0.95f, 0.8f, 0.8f * u * u), right, up);
            }
            else
            {
                double S = Sim(tb);
                bool compressed = tb < Tc;
                Vector3d centre = compressed ? body.orbit.getRelativePositionAtUT(f.utB + S).xzy : default(Vector3d);

                // fireball and shock halo
                Vector3 fc = parentS + frame * (Vector3)(centre * inv);
                // the centre of the breakup: the compressed fireball while it plays, then the moon's old place on its orbit (the debris spreads out from there)
                focusBody = body;
                focusPos = compressed ? fc : parentS + frame * (Vector3)(body.orbit.getRelativePositionAtUT(Planetarium.GetUniversalTime()).xzy * inv);
                if (compressed)
                {
                    float fa = Mathf.Clamp01(1f - (float)tb / 9f), ft = (float)tb;
                    float rad = moonRs * (1.1f + 1.6f * (1f - Mathf.Exp(-ft / 4f)));
                    GlowQuad(fc, rad * 1.4f, Color.Lerp(new Color(1f, 0.45f, 0.15f), new Color(1f, 0.9f, 0.7f), fa * fa) * new Color(1f, 1f, 1f, fa * fa * 0.35f), right, up);   // not so bright that it hides the chunks inside it
                    float sa = Mathf.Clamp01(1f - ft / 30f);
                    GlowQuad(fc, moonRs * (1.5f + 10f * (1f - Mathf.Exp(-ft / 14f))), new Color(1f, 0.7f, 0.4f, 0.12f * sa), right, up);
                    for (int c = 0; c < Chunks; c++)       // a flash where each chunk breaks up
                    {
                        float since = ft - f.cTf[c];
                        if (since < 0f || since > 0.9f) continue;
                        Vector3 cp = parentS + frame * (Vector3)((centre + f.cq[c] + f.cv[c] * S) * inv);
                        GlowQuad(cp, f.cSize[c] * inv * (2.5f + 3f * since), new Color(1f, 0.8f, 0.5f, 0.7f * (1f - since / 0.9f)), right, up);
                    }
                }

                // the great chunks, until each fractures
                if (compressed)
                {
                    int vi = 0;
                    for (int c = 0; c < Chunks; c++)
                    {
                        if (tb >= f.cTf[c]) { for (int k = 0; k < 240; k++) { f.chunkV[vi + k] = Vector3.zero; } vi += 240; continue; }
                        Vector3 cc = parentS + frame * (Vector3)((centre + f.cq[c] + f.cv[c] * S) * inv);
                        Quaternion q = Quaternion.AngleAxis(f.cSpin[c] * (float)tb / 40f, f.cAxis[c]) * f.cRot[c];
                        float sz = f.cSize[c] * inv;
                        float heat = Mathf.Exp(-(float)tb / 7f) * 0.1f;
                        Color rock = Color.Lerp(f.baseColor, Color.white * ((f.baseColor.r + f.baseColor.g + f.baseColor.b) / 3f), 0.6f);   // grey rock, not a tinted one
                        for (int fi = 0; fi < 20; fi++)
                        {
                            int i0 = icoF[fi * 3], i1 = icoF[fi * 3 + 1], i2 = icoF[fi * 3 + 2];
                            Vector3 a = cc + q * Vector3.Scale(ico[i0], f.cShape[c * 12 + i0]) * sz, b = cc + q * Vector3.Scale(ico[i1], f.cShape[c * 12 + i1]) * sz, d = cc + q * Vector3.Scale(ico[i2], f.cShape[c * 12 + i2]) * sz;
                            // each face is split in four with the new corners pushed out or in a little (the same push for both faces on an edge), so the lumps are rough rock rather than cut gems
                            Vector3 mab = RockMid(cc, a, b, c, i0, i1), mbd = RockMid(cc, b, d, c, i1, i2), mda = RockMid(cc, d, a, c, i2, i0);
                            float jitter = (0.9f + 0.1f * ((fi * 37 + c * 11) % 7) / 7f) * (0.7f + 0.04f * (c % 8));
                            RockTri(f, ref vi, cc, a, mab, mda, L, rock, heat, jitter);
                            RockTri(f, ref vi, cc, mab, b, mbd, L, rock, heat, jitter * 0.96f);
                            RockTri(f, ref vi, cc, mda, mbd, d, L, rock, heat, jitter * 1.04f);
                            RockTri(f, ref vi, cc, mab, mbd, mda, L, rock, heat, jitter);
                        }
                    }
                    f.chunkMesh.vertices = f.chunkV; f.chunkMesh.colors32 = f.chunkC;
                    f.chunkMesh.bounds = new Bounds(parentS, Vector3.one * 1e8f);
                    Graphics.DrawMesh(f.chunkMesh, Matrix4x4.identity, solid, 10, null, 0, null, false, false);
                }

                // the rocks: all of them every frame while the breakup plays, half each frame afterwards
                ringTick = (ringTick + 1) & 7;
                frameParity = ringTick & 1;
                for (int m = 0; m < 2; m++)
                {
                    // once the ring has formed the rocks barely move on screen: each half is re-solved every 8th frame
                    if (!compressed && (m != frameParity || (ringTick & 6) != 0)) { DrawMesh(f, m, parentS); continue; }
                    var V = f.mv[m]; var C = f.mc[m];
                    int vi = 0;
                    float heatBase = Mathf.Exp(-(float)tb / 13f);
                    for (int i = m; i < f.n; i += 2, vi += 12)
                    {
                        Vector3d rel;
                        bool show = f.alive[i];
                        if (show)
                        {
                            if (compressed)
                            {
                                int c = f.chunk[i];
                                if (tb < f.cTf[c]) show = false;
                                rel = centre + f.cq[c] + f.cv[c] * S + f.off[i] + f.kick[i] * (S - f.cSf[c]);
                            }
                            else rel = Kepler(f, i, tb - Tc);
                        }
                        else rel = default(Vector3d);
                        if (!show) { for (int k = 0; k < 12; k++) V[vi + k] = Vector3.zero; continue; }
                        Vector3 rs = frame * (Vector3)(rel * inv);                 // relative to the planet, scaled units
                        float along = Vector3.Dot(rs, L), sh = 1f;
                        if (along < 0f) sh = Mathf.Lerp(0.07f, 1f, (float)Smooth(((rs - L * along).magnitude / shadowR - 0.97f) / 0.08f));
                        Rock(V, C, vi, parentS + rs, f.bx[i], f.by[i], f.bz[i], L, f.shade[i] * sh, f.baseColor, heatBase * f.hot[i] * sh);
                    }
                    DrawMesh(f, m, parentS);
                }

                // the dust disc fills the ring in as the rocks spread
                float dust = (float)Smooth((tb / Day - 3d) / 35d) * 0.9f;
                if (dust > 0.01f)
                {
                    Vector3 nW = (frame * (Vector3)f.nRing).normalized;
                    var M = Matrix4x4.TRS(parentS, Quaternion.FromToRotation(Vector3.up, nW), Vector3.one * ((float)f.aMoon * inv));
                    for (int k = 0; k < f.dustLocal.Length; k++)
                    {
                        Vector3 rs = M.MultiplyPoint3x4(f.dustLocal[k]) - parentS;
                        float along = Vector3.Dot(rs, L), sh = 1f;
                        if (along < 0f) sh = Mathf.Lerp(0.05f, 1f, (float)Smooth(((rs - L * along).magnitude / shadowR - 0.97f) / 0.08f));
                        f.dustCol[k] = new Color(sh, sh, sh, dust);
                    }
                    f.dust.colors = f.dustCol;
                    if (dustMat.HasProperty("_TintColor")) dustMat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
                    dustMat.mainTexture = f.dustTex;
                    Graphics.DrawMesh(f.dust, M, dustMat, 10, null, 0, null, false, false);
                }
            }

            if (gv.Count > 0 && NukeAssets.Glow != null)
            {
                glowMesh.Clear();
                glowMesh.SetVertices(gv); glowMesh.SetUVs(0, guv); glowMesh.SetColors(gc); glowMesh.SetTriangles(gt, 0);
                glowMesh.bounds = new Bounds(parentS, Vector3.one * 1e8f);
                Graphics.DrawMesh(glowMesh, Matrix4x4.identity, NukeAssets.Glow, 10, null, 0, null, false, false);
            }
        }

        static void DrawMesh(Field f, int m, Vector3 parentS)
        {
            var mesh = f.meshes[m];
            mesh.vertices = f.mv[m]; mesh.colors32 = f.mc[m];
            mesh.bounds = new Bounds(parentS, Vector3.one * 1e8f);
            Graphics.DrawMesh(mesh, Matrix4x4.identity, solid, 10, null, 0, null, false, false);
        }

        /// <summary>
        /// Shows or hides the moon's scaled-space model. Only the renderers are switched: the object stays active so the map and
        /// tracking-station cameras that are focused on it keep a valid target (deactivating it blanks the view).
        /// </summary>
        public static void SetBodyVisible(CelestialBody body, bool visible)
        {
            if (body == null || body.scaledBody == null) return;
            if (!body.scaledBody.activeSelf) body.scaledBody.SetActive(true);
            foreach (var r in body.scaledBody.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.enabled != visible) r.enabled = visible;
        }

        public static void Forget(string bodyName) { fields.Remove(bodyName); }

        /// <summary>Takes the map camera to the broken moon so the breakup can be watched.</summary>
        public static void Watch(CelestialBody body)
        {
            if (body == null) return;
            try
            {
                if (!MapView.MapIsEnabled && HighLogic.LoadedSceneIsFlight) MapView.EnterMapView();
                var pc = PlanetariumCamera.fetch;
                if (pc != null && body.MapObject != null)
                {
                    pc.SetTarget(body.MapObject);
                    pc.SetDistance(Mathf.Clamp((float)(body.Radius * ScaledSpace.InverseScaleFactor * 5d), pc.minDistance, pc.maxDistance));
                }
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't frame the breakup: " + e.Message); }
        }
    }
}
