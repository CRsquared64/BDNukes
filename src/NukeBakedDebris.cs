using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// Plays back a pre-simulated N-body breakup of a moon (made offline by RUNA-KSP, a .bnbake file) as one object: the whole
    /// bake sits in two GPU buffers, and a vertex shader (BDNukes/Debris, in bdnukes-debris.shaders) reads the two snapshots
    /// either side of the current time, advances each fragment along its orbit, colours it from the body's own map and billboards
    /// it. The CPU only sets a handful of uniforms per frame, so a hundred thousand fragments cost no more than a few. Without
    /// the file, the shader, or compute-buffer support, NukeMoonDebris keeps using its analytic rocks.
    /// File layout: see ksp/exporter.py in RUNA-KSP (header JSON, snapshot times and scales, int16 positions, status, int8 origin).
    /// </summary>
    internal static class NukeBakedDebris
    {
        sealed class Bake
        {
            public string body;
            public int k, n;                    // snapshots, fragments
            public float[] times, scales;
            public uint[] snap, local;          // packed for the GPU
            public volatile bool ready, failed;
            public ComputeBuffer bSnap, bScale, bLocal;
            public string error;
        }

        static readonly Dictionary<string, Bake> bakes = new Dictionary<string, Bake>();
        static Material mat;
        static Shader shader;
        static bool shaderTried;
        static AssetBundle bundle;
        static readonly Dictionary<string, Texture> bodyTex = new Dictionary<string, Texture>();

        // measured by the probe and shown in the log
        internal static double LastDrawMs, WorstDrawMs, TotalDrawMs; internal static int Draws;
        internal static int ActiveFragments;
        internal static string LastStatus = "";

        static string Dir { get { return Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "BDNukes", "Debris"); } }

        public static bool Wanted { get { return NukeSettings.Current.bakedDebris && SystemInfo.supportsComputeShaders; } }

        /// <summary>True when a bake for this body exists on disk (so the caller can skip building the analytic rocks' look).</summary>
        public static bool Exists(string bodyName) { return File.Exists(Path.Combine(Dir, bodyName + ".bnbake")); }

        /// <summary>Starts reading the bake on a worker thread (call while the fuse burns). Cheap if it is already loading or loaded.</summary>
        public static void Preload(CelestialBody body)
        {
            if (body == null || !Wanted || bakes.ContainsKey(body.bodyName) || !Exists(body.bodyName)) return;
            var b = new Bake { body = body.bodyName };
            bakes[body.bodyName] = b;
            string path = Path.Combine(Dir, body.bodyName + ".bnbake");
            var th = new Thread(() => Read(b, path)) { IsBackground = true, Name = "BDNukes bake loader" };
            th.Start();
        }

        static void Read(Bake b, string path)
        {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var f = new BinaryReader(new BufferedStream(File.OpenRead(path), 1 << 20)))
                {
                    if (new string(f.ReadChars(4)) != "BNBK") throw new InvalidDataException("not a .bnbake file");
                    int ver = (int)f.ReadUInt32(); int hl = (int)f.ReadUInt32();
                    string head = System.Text.Encoding.UTF8.GetString(f.ReadBytes(hl));
                    int k = Int(head, "snapshots"), n = Int(head, "fragments");
                    bool hasLocal = head.Contains("\"has_local\":true");
                    if (ver < 2 || k < 2 || n < 1 || !hasLocal) throw new InvalidDataException("unsupported bake (format " + ver + ")");
                    b.k = k; b.n = n;
                    b.times = new float[k]; b.scales = new float[k];
                    for (int i = 0; i < k; i++) b.times[i] = f.ReadSingle();
                    for (int i = 0; i < k; i++) b.scales[i] = f.ReadSingle();
                    var q = f.ReadBytes(k * n * 6);
                    var st = f.ReadBytes(k * n);
                    var loc = f.ReadBytes(n * 3);
                    var snap = new uint[(long)k * n * 2];
                    for (int s = 0; s < k; s++)
                    {
                        long qo = (long)s * n * 6, so = (long)s * n;
                        for (int i = 0; i < n; i++)
                        {
                            long o = qo + i * 6L;
                            uint x = (uint)(q[o] | (q[o + 1] << 8)), y = (uint)(q[o + 2] | (q[o + 3] << 8)), z = (uint)(q[o + 4] | (q[o + 5] << 8));
                            long d = (so + i) * 2;
                            snap[d] = x | (y << 16);
                            snap[d + 1] = z | ((uint)st[so + i] << 16);
                        }
                    }
                    var local = new uint[n];
                    for (int i = 0; i < n; i++)
                        local[i] = (uint)(loc[i * 3] | (loc[i * 3 + 1] << 8) | (loc[i * 3 + 2] << 16));
                    b.snap = snap; b.local = local;
                    Debug.Log("[BDNukes]: Loaded the baked debris of " + b.body + ": " + n.ToString("N0") + " fragments x " + k + " snapshots in " + (int)sw.ElapsedMilliseconds + " ms (worker thread)");
                }
                b.ready = true;
            }
            catch (Exception e) { b.error = e.Message; b.failed = true; }
        }

        static int Int(string head, string key)
        {
            var m = Regex.Match(head, "\"" + key + "\":(\\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        }

        static bool EnsureShader()
        {
            if (shaderTried) return mat != null;
            shaderTried = true;
            try
            {
                string path = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "BDNukes", "Shaders", "bdnukes-debris.shaders");
                if (!File.Exists(path)) { LastStatus = "no debris shader bundle"; return false; }
                foreach (var ab in AssetBundle.GetAllLoadedAssetBundles()) if (ab != null && ab.name == "bdnukes-debris.shaders") bundle = ab;
                if (bundle == null) bundle = AssetBundle.LoadFromFile(path);
                if (bundle == null) { LastStatus = "debris bundle failed to load"; return false; }
                foreach (var sh in bundle.LoadAllAssets<Shader>()) if (sh.name == "BDNukes/Debris") shader = sh;
                if (shader == null || !shader.isSupported) { LastStatus = "debris shader unsupported"; shader = null; return false; }
                mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3002 };
                return true;
            }
            catch (Exception e) { LastStatus = "debris shader: " + e.Message; Debug.LogWarning("[BDNukes]: " + LastStatus); return false; }
        }

        static Texture BodyTexture(CelestialBody body)
        {
            Texture t;
            if (bodyTex.TryGetValue(body.bodyName, out t)) return t;
            try
            {
                // the body's colour map: the biggest 2D texture on its scaled-space materials that is not a normal/height/spec map
                // (a Parallax or Kopernicus material keeps it under a different name than the stock one)
                long bestPx = 64 * 64; var seen = new System.Text.StringBuilder();
                foreach (var r in body.scaledBody.GetComponentsInChildren<Renderer>(true))
                {
                    var m = r.sharedMaterial; if (m == null) continue;
                    foreach (var p in m.GetTexturePropertyNames())
                    {
                        var tx = m.GetTexture(p); if (tx == null) continue;
                        seen.Append(' ').Append(p).Append('=').Append(tx.width).Append('x').Append(tx.height);
                        string lp = p.ToLowerInvariant();
                        if (lp.Contains("normal") || lp.Contains("bump") || lp.Contains("height") || lp.Contains("spec") || lp.Contains("emis")
                            || lp.Contains("detail") || lp.Contains("cube") || lp.Contains("gloss") || lp.Contains("metal") || lp.Contains("occlusion")) continue;
                        if (tx.dimension != UnityEngine.Rendering.TextureDimension.Tex2D) continue;
                        long px = (long)tx.width * tx.height;
                        if (px > bestPx) { bestPx = px; t = tx; }
                    }
                }
                Debug.Log("[BDNukes]: " + body.bodyName + " scaled-space textures:" + seen + " -> debris uses " + (t != null ? t.name + " (" + t.width + "x" + t.height + ")" : "a flat tint"));
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Couldn't read the " + body.bodyName + " map: " + e.Message); }
            bodyTex[body.bodyName] = t;
            return t;
        }

        /// <summary>
        /// Draws the baked debris for this frame. Returns false when it cannot (no bake, still loading, no shader), and the caller
        /// draws its analytic rocks instead. simSeconds = seconds since the break on the bake's clock.
        /// </summary>
        public static bool Draw(CelestialBody body, double utBreak, double simSeconds, float heat, Quaternion frame, Vector3 parentS,
                                Vector3 sunDir, float shadowRadius, float inv)
        {
            if (!Wanted) return false;
            Bake b;
            if (!bakes.TryGetValue(body.bodyName, out b)) { Preload(body); return false; }
            if (b.failed) { LastStatus = "bake failed: " + b.error; return false; }
            if (!b.ready) { LastStatus = "loading"; return false; }
            if (!EnsureShader()) return false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (b.bSnap == null)
                {
                    b.bSnap = new ComputeBuffer(b.snap.Length, 4); b.bSnap.SetData(b.snap);
                    b.bScale = new ComputeBuffer(b.k, 4); b.bScale.SetData(b.scales);
                    b.bLocal = new ComputeBuffer(b.n, 4); b.bLocal.SetData(b.local);
                    b.snap = null; b.local = null;      // the GPU has them now
                }
                var parent = body.referenceBody; var orb = body.orbit;
                double a = orb.semiMajorAxis, t0 = Math.Sqrt(a * a * a / parent.gravParameter);
                float tn = (float)(simSeconds / t0);

                // snapshot pair around tn; past the last one every fragment just keeps orbiting from it
                int sa = 0;
                while (sa < b.k - 1 && b.times[sa + 1] <= tn) sa++;
                int sb = Math.Min(sa + 1, b.k - 1);
                float blend = sb == sa ? 0f : Mathf.Clamp01((tn - b.times[sa]) / Mathf.Max(1e-9f, b.times[sb] - b.times[sa]));
                if (tn >= b.times[b.k - 1]) { sa = sb = b.k - 1; blend = 0f; }

                // bake frame: x = the moon's direction at the break, y = along its orbit, z = the orbit normal (orbit space is right handed)
                Vector3d r0 = orb.getRelativePositionAtUT(utBreak), v0 = orb.getOrbitalVelocityAtUT(utBreak);
                Vector3d ex = r0.normalized, ez = Vector3d.Cross(r0, v0).normalized, ey = Vector3d.Cross(ez, ex);
                Vector3 bx = (Vector3)ex.xzy, by = (Vector3)ey.xzy, bz = (Vector3)ez.xzy;
                var basis = Matrix4x4.identity;
                basis.SetColumn(0, new Vector4(bx.x, bx.y, bx.z, 0)); basis.SetColumn(1, new Vector4(by.x, by.y, by.z, 0)); basis.SetColumn(2, new Vector4(bz.x, bz.y, bz.z, 0));
                float unit = (float)(a * inv);
                var toWorld = Matrix4x4.TRS(parentS, frame, Vector3.one) * basis * Matrix4x4.Scale(Vector3.one * unit);
                var rot = Matrix4x4.Rotate(frame) * basis;
                var inBody = Matrix4x4.Rotate(Quaternion.Inverse(body.scaledBody.transform.rotation)) * rot;

                var tex = BodyTexture(body);
                var tint = NukeMoonDebris.BodyColor(body.bodyName);
                mat.SetBuffer("_Snap", b.bSnap); mat.SetBuffer("_Scale", b.bScale); mat.SetBuffer("_Local", b.bLocal);
                mat.SetMatrix("_ToWorld", toWorld); mat.SetMatrix("_BakeToBody", inBody);
                mat.SetVector("_Sun", new Vector4(sunDir.x, sunDir.y, sunDir.z, shadowRadius));
                mat.SetVector("_Planet", parentS);
                mat.SetFloat("_N", b.n); mat.SetFloat("_SA", sa); mat.SetFloat("_SB", sb);
                mat.SetFloat("_TA", b.times[sa]); mat.SetFloat("_TB", b.times[sb]); mat.SetFloat("_TNow", tn); mat.SetFloat("_Blend", blend);
                float moonRs = (float)(body.Radius * inv);
                mat.SetFloat("_Size", moonRs * 0.035f);
                mat.SetFloat("_MinPx", 1.45f);
                mat.SetFloat("_Heat", heat);
                mat.SetFloat("_Alpha", 0.95f);
                mat.SetFloat("_Gain", 1.35f);
                mat.SetColor("_Tint", tint);
                mat.SetFloat("_HasTex", tex != null ? 1f : 0f);
                if (tex != null) mat.SetTexture("_BodyTex", tex);
                Graphics.DrawProcedural(mat, new Bounds(parentS, Vector3.one * 4e5f), MeshTopology.Triangles, b.n * 6, 1, null, null,
                                        UnityEngine.Rendering.ShadowCastingMode.Off, false, 10);
                ActiveFragments = b.n;
                LastStatus = "playing t=" + tn.ToString("0.00", CultureInfo.InvariantCulture) + " snap " + sa + "-" + sb;
            }
            catch (Exception e)
            {
                LastStatus = "draw failed: " + e.Message; b.failed = true; b.error = e.Message;
                Debug.LogWarning("[BDNukes]: Baked debris failed, using the analytic rocks: " + e);
                return false;
            }
            double ms = sw.Elapsed.TotalMilliseconds;
            LastDrawMs = ms; TotalDrawMs += ms; Draws++; if (ms > WorstDrawMs && Draws > 3) WorstDrawMs = ms;
            return true;
        }

        public static void Forget(string bodyName)
        {
            Bake b;
            if (bakes.TryGetValue(bodyName, out b) && b.bSnap != null) { b.bSnap.Release(); b.bScale.Release(); b.bLocal.Release(); }
            bakes.Remove(bodyName);
        }
    }
}
