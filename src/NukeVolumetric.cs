using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// The raymarched nuclear cloud: fireball, cap, stem, dust skirt, base surge, Wilson cloud, condensation rings
    /// and stem collars, drawn on a box around the cloud with the BDNukes/VolumetricCloud shader from
    /// GameData/BDNukes/Shaders. The uniforms are set by NukeVolumeShader (unity/Assets/Shared), the same code the
    /// Unity test renders use. Without the bundle (or on a platform it wasn't built for) Available is false and
    /// the sprite cloud is used instead.
    /// </summary>
    internal class NukeVolumetric
    {
        static bool loadTried;
        static Shader shader, shaderV2, holeShader, compositeShader, shadowShader, shockShader, waterShader;
        // ---- fireball lighting ----
        static Shader fireLightShader;
        // ---- end fireball lighting ----
        static Texture3D noise;
        static Mesh cube;
        /// <summary>The baked ground-burst fireball (null without it in the bundle).</summary>
        public static NukeSimData SimGround;
        /// <summary>The baked free-air fireball (null without it).</summary>
        public static NukeSimData SimAir;
        /// <summary>The baked whole surface-burst mushroom (null without it).</summary>
        public static NukeSimData SimMushroom;

        public static bool Available
        {
            get
            {
                if (!loadTried) Load();
                return shader != null && noise != null;
            }
        }

        static void Load()
        {
            loadTried = true;
            if (Application.platform != RuntimePlatform.WindowsPlayer) return; // the bundle is built for Windows / DirectX 11
            try
            {
                string plugins = Path.GetDirectoryName(typeof(NukeVolumetric).Assembly.Location) ?? ".";
                string path = Path.Combine(Path.Combine(Path.GetDirectoryName(plugins) ?? plugins, "Shaders"), "bdnukes-windows.shaders");
                if (!File.Exists(path)) return;
                var bundle = AssetBundle.LoadFromFile(path);
                if (bundle == null) return;
                foreach (var sh in bundle.LoadAllAssets<Shader>())
                {
                    if (sh.name == "BDNukes/VolumetricCloud") shader = sh;
                    else if (sh.name == "BDNukes/VolumetricCloudV2") shaderV2 = sh;
                    else if (sh.name == "BDNukes/CoverageHole") holeShader = sh;
                    else if (sh.name == "BDNukes/VolumeComposite") compositeShader = sh;
                    else if (sh.name == "BDNukes/CloudShadow") shadowShader = sh;
                    else if (sh.name == "BDNukes/ShockDistortion") shockShader = sh;
                    else if (sh.name == "BDNukes/WaterWave") waterShader = sh;
                    // ---- fireball lighting ----
                    else if (sh.name == "BDNukes/FireLight") fireLightShader = sh;
                    else if (sh.name == "BDNukes/PartDepth") partDepthShader = sh;
                    // ---- end fireball lighting ----
                }
                var simFrames = new System.Collections.Generic.Dictionary<string, Texture>();
                foreach (var tx in bundle.LoadAllAssets<Texture3D>())
                {
                    if (tx.name == "BDNukesBillows") noise = tx;
                    else simFrames[tx.name] = tx;
                }
                foreach (var ta in bundle.LoadAllAssets<TextAsset>())
                {
                    if (!ta.name.EndsWith("_meta")) continue;
                    var meta = JsonUtility.FromJson<NukeSimMeta>(ta.text);
                    if (meta == null || meta.times == null) continue;
                    var d = new NukeSimData { meta = meta, frames = new Texture[meta.times.Length] };
                    for (int i = 0; i < d.frames.Length; i++)
                    {
                        // Unity names each saved frame after its file (f00, f01...), the same in every variant, so
                        // load it by its asset path; the name lookup is for bundles built with unique names
                        string fname = "f" + i.ToString("00");
                        d.frames[i] = bundle.LoadAsset<Texture3D>("assets/sim/" + meta.variant + "/" + fname + ".asset");
                        if (d.frames[i] == null) simFrames.TryGetValue(meta.variant + "_" + i.ToString("00"), out d.frames[i]);
                    }
                    if (!d.Valid)
                        Debug.LogWarning("[BDNukes]: Fireball simulation '" + meta.variant + "' is incomplete in the shader bundle ("
                            + System.Array.FindAll(d.frames, f => f != null).Length + " of " + d.frames.Length + " frames).");
                    if (d.Valid && meta.variant == "ground") SimGround = d;
                    if (d.Valid && meta.variant == "air") SimAir = d;
                    if (d.Valid && meta.variant == "mushroom") SimMushroom = d;
                }
                if (noise == null) foreach (var tx in bundle.LoadAllAssets<Texture3D>()) { noise = tx; break; }
                Debug.Log("[BDNukes]: Fireball simulations: ground " + (SimGround != null ? SimGround.frames.Length + " frames" : "none")
                    + ", air " + (SimAir != null ? SimAir.frames.Length + " frames" : "none")
                    + ", mushroom " + (SimMushroom != null ? SimMushroom.frames.Length + " frames" : "none") + ".");
                if (shader != null && !shader.isSupported)
                {
                    Debug.LogWarning("[BDNukes]: Volumetric cloud shader isn't supported on this GPU; using the sprite cloud.");
                    shader = null;
                }
                if (shaderV2 != null && !shaderV2.isSupported) shaderV2 = null;   // cloud style 2 falls back to the classic cloud
                Debug.Log("[BDNukes]: Volumetric clouds " + (shader != null && noise != null ? "loaded." : "not available (bundle incomplete)."));
            }
            catch (System.Exception e)
            {
                shader = null;
                Debug.LogWarning("[BDNukes]: Couldn't load the volumetric cloud shader: " + e.Message);
            }
        }

        /// <summary>The blit material that cuts blast holes into EVE's cloud coverage maps (null without the bundle).</summary>
        public static Material MakeHoleMaterial()
        {
            if (!loadTried) Load();
            return holeShader != null && holeShader.isSupported ? new Material(holeShader) : null;
        }

        // ---- reduced-resolution rendering: one command buffer, run by each flight camera ----
        static readonly System.Collections.Generic.List<NukeVolumeCompositor.Item> lowResItems = new System.Collections.Generic.List<NukeVolumeCompositor.Item>();
        static readonly System.Collections.Generic.List<Camera> lowResCams = new System.Collections.Generic.List<Camera>();
        static readonly System.Collections.Generic.List<Camera> pausedCams = new System.Collections.Generic.List<Camera>();
        static bool camHooks;

        /// <summary>
        /// Other mods sometimes render a flight camera into a depth or shadow-map texture (Unity logs "Depth|ShadowMap
        /// RenderTexture requested without a depth buffer"). The buffer's frame copy (for the shock shells) and its
        /// draws can't run on a target with no colour: Unity then logs "Invalid surface for grabbing pixels" every frame,
        /// which preceded a crash. So the buffer is taken off a camera for any render into such a target, and put back
        /// after it.
        /// </summary>
        static void OnAnyPreCull(Camera c)
        {
            if (c == null || lowResBuffer == null) return;
            // a telescope's copy of the flight camera (Tarsier Space Technology): it renders the same scene into its own
            // view, so the cloud has to be drawn there too. Its settings are re-copied from the flight camera every frame,
            // command buffers aren't, so the buffer goes on once.
            if (!lowResCams.Contains(c))
            {
                if (!IsTelescopeCamera(c)) return;
                if ((c.depthTextureMode & DepthTextureMode.Depth) == 0) c.depthTextureMode |= DepthTextureMode.Depth;
                c.AddCommandBuffer(UnityEngine.Rendering.CameraEvent.AfterForwardAlpha, lowResBuffer);
                lowResCams.Add(c);
            }
            var t = c.targetTexture;
            if (t == null) return;
            var f = t.format;
            if (f == RenderTextureFormat.Depth || f == RenderTextureFormat.Shadowmap)
            {
                c.RemoveCommandBuffer(UnityEngine.Rendering.CameraEvent.AfterForwardAlpha, lowResBuffer);
                pausedCams.Add(c);
            }
        }

        /// <summary>Tarsier Space Technology's telescope and ChemCam copies of the flight cameras (TST_Camera 00/01).</summary>
        internal static bool IsTelescopeCamera(Camera c)
            => HighLogic.LoadedSceneIsFlight && c.name.StartsWith("TST_Camera 0", System.StringComparison.Ordinal);

        static void OnAnyPostRender(Camera c)
        {
            if (c == null || !pausedCams.Remove(c)) return;
            if (lowResBuffer != null && lowResCams.Contains(c)) c.AddCommandBuffer(UnityEngine.Rendering.CameraEvent.AfterForwardAlpha, lowResBuffer);
        }
        static readonly System.Collections.Generic.List<NukeVolumeCompositor.Shock> shockItems = new System.Collections.Generic.List<NukeVolumeCompositor.Shock>();

        /// <summary>Queues a refracting shock shell for this frame (drawn by the flight cameras only).</summary>
        public static void AddShock(Matrix4x4 matrix, Material material)
        {
            if (material != null && !NukePerf.NoShock) shockItems.Add(new NukeVolumeCompositor.Shock { mesh = Sphere(), matrix = matrix, material = material });
        }
        static UnityEngine.Rendering.CommandBuffer lowResBuffer;
        static Material compositeMat;

        // ---- fireball lighting ----
        static readonly System.Collections.Generic.List<NukeVolumeCompositor.FireLight> fireLights = new System.Collections.Generic.List<NukeVolumeCompositor.FireLight>();
        static Material fireLightMat;

        /// <summary>The full-screen fireball light pass can run (the bundle has a supported BDNukes/FireLight).</summary>
        public static bool FireLightAvailable
        {
            get
            {
                if (!loadTried) Load();
                return fireLightShader != null && fireLightShader.isSupported;
            }
        }

        /// <summary>Queues a fireball lighting the scene this frame (world space; drawn by the flight cameras only).</summary>
        public static void AddFireLight(Vector3 worldPos, float core, float range, Color colorTimesStrength)
        {
            if (!FireLightAvailable || NukePerf.NoFireLight) return;
            if (colorTimesStrength.maxColorComponent < 1e-3f || range <= 0f) return;
            fireLights.Add(new NukeVolumeCompositor.FireLight { position = worldPos, core = core, range = range, color = colorTimesStrength });
        }
        // ---- end fireball lighting ----

        static int Divisor => compositeShader != null && compositeShader.isSupported ? Mathf.Clamp(Mathf.Max(NukeSettings.Current.volumetricResolution + NukeFXManager.ExtraDivisor, coverDivisor), 1, 4) : 1;

        // cloud style 2: the march costs per covered low-res pixel, so a cloud that fills the screen is rendered coarser
        // than a distant one (it is soft and low-frequency up close anyway; the composite keeps depth edges sharp)
        static int coverDivisor = 1, coverDivisorNext = 1;
        static float coverRelax;
        const float MarchPixelBudget = 0.15e6f;   // low-res pixels a frame's cloud march may cover at the default quality. Measured on the test GPU: dense cloud costs about 60 ms per low-res Mpixel at 96 steps, so 0.15 Mpixel is about 9 ms
        static readonly Vector3[] corners = new Vector3[8];

        static int CoverageDivisor(Transform boxT)
        {
            var cam = Camera.main;
            if (cam == null) return 1;
            float sw = cam.pixelWidth, sh = cam.pixelHeight;
            float x0 = 1e9f, y0 = 1e9f, x1 = -1e9f, y1 = -1e9f;
            for (int i = 0; i < 8; i++)
            {
                var wp = boxT.TransformPoint(new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f));
                var sp = cam.WorldToScreenPoint(wp);
                if (sp.z < 0.1f) return Mathf.Max(1, coverDivisor);   // a corner is behind the camera: box is big, keep what we had
                x0 = Mathf.Min(x0, sp.x); x1 = Mathf.Max(x1, sp.x); y0 = Mathf.Min(y0, sp.y); y1 = Mathf.Max(y1, sp.y);
            }
            float w = Mathf.Max(0f, Mathf.Min(x1, sw) - Mathf.Max(x0, 0f)), h = Mathf.Max(0f, Mathf.Min(y1, sh) - Mathf.Max(y0, 0f));
            float px = w * h;   // full-resolution pixels the box covers
            // quality setting scales the budget: Low 0.5x .. Ultra 1.4x of the default
            float budget = MarchPixelBudget * Mathf.Lerp(0.6f, 1.4f, Mathf.Clamp01(NukeSettings.Current.volumetricSteps / 128f));
            int d = 1;
            while (d < 4 && px / (d * d) > budget) d++;
            return d;
        }

        /// <summary>Volumetric clouds queued to draw this frame (read by the adaptive quality before the compositor runs).</summary>
        public static int QueuedClouds => lowResItems.Count;

        /// <summary>Test only (NukePerf.SkipCompositor): drops what was queued this frame without drawing it.</summary>
        public static void DiscardQueued()
        {
            lowResItems.Clear(); shockItems.Clear(); fireLights.Clear();
            if (lowResBuffer != null) lowResBuffer.Clear();   // the cameras would otherwise replay the last frame's draws
        }

        /// <summary>Per frame, after every detonation has updated (NukeFXManager.LateUpdate): rebuilds the low-res pass.</summary>
        public static void UpdateCompositor()
        {
            if (lowResBuffer == null && lowResItems.Count == 0 && shockItems.Count == 0 && fireLights.Count == 0) return;
            if (lowResBuffer == null) lowResBuffer = new UnityEngine.Rendering.CommandBuffer { name = "BDNukes volumetric cloud" };
            if (compositeMat == null && compositeShader != null) compositeMat = new Material(compositeShader);
            // ---- fireball lighting ----
            if (fireLights.Count > 0)
            {
                if (fireLightMat == null && FireLightAvailable) fireLightMat = new Material(fireLightShader);
                EnableDepth();   // the pass rebuilds world positions from the depth, even with the sprite cloud
            }
            // ---- end fireball lighting ----
            if (!camHooks)
            {
                camHooks = true;
                Camera.onPreCull += OnAnyPreCull;
                Camera.onPostRender += OnAnyPostRender;
            }
            var cams = FlightCamera.fetch != null ? FlightCamera.fetch.cameras : null;
            lowResCams.RemoveAll(c => c == null);
            if (cams != null)
                foreach (var c in cams)
                    if (c != null && !lowResCams.Contains(c))
                    {
                        c.AddCommandBuffer(UnityEngine.Rendering.CameraEvent.AfterForwardAlpha, lowResBuffer);
                        lowResCams.Add(c);
                    }
            if (lowResItems.Count > 1) SortFarToNear();
            if (lowResItems.Count > 0) GatherOccluders();
            else occluders.Clear();
            // style 2's coverage divisor: coarsen at once, refine only after a second of fitting with room to spare
            if (coverDivisorNext >= coverDivisor) { coverDivisor = coverDivisorNext; coverRelax = 0f; }
            else if ((coverRelax += Time.unscaledDeltaTime) > 1f) { coverDivisor--; coverRelax = 0f; }
            coverDivisorNext = 1;
            NukeVolumeCompositor.Build(lowResBuffer, lowResItems, compositeMat, Divisor, shockItems, fireLights, fireLightMat, occluders, partDepthMat);
            lowResItems.Clear();
            shockItems.Clear();
            fireLights.Clear();   // fireball lighting
        }

        /// <summary>
        /// Each cloud is raymarched on its own and blended over what's drawn, so several clouds have to be drawn from
        /// the farthest in: drawn in the order they went off, a later burst's cloud covered an earlier one in front of
        /// it, pasting its cap over the nearer cloud's stem. (Where two clouds really interpenetrate, the nearer centre
        /// wins the overlap.)
        /// </summary>
        static void SortFarToNear()
        {
            var cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            lowResItems.Sort((a, b) =>
                ((Vector3)b.matrix.GetColumn(3) - eye).sqrMagnitude.CompareTo(((Vector3)a.matrix.GetColumn(3) - eye).sqrMagnitude));
        }

        static Shader partDepthShader;
        static Material partDepthMat;
        static readonly System.Collections.Generic.List<Renderer> occluders = new System.Collections.Generic.List<Renderer>();
        static readonly HashSet<Renderer> extraOccluders = new HashSet<Renderer>();

        // Scripted aircraft and other scene models do not have a Vessel or a Part.
        // Let their owner opt those meshes into the same cloud depth pass.
        public static void RegisterDepthOccluder(Renderer renderer)
        {
            if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                extraOccluders.Add(renderer);
        }

        public static void UnregisterDepthOccluder(Renderer renderer) => extraOccluders.Remove(renderer);

        /// <summary>The loaded vessels' visible part renderers, drawn into BDNukes' own depth so the cloud stops at them.</summary>
        static void GatherOccluders()
        {
            occluders.Clear();
            if (partDepthShader == null || !partDepthShader.isSupported) return;
            if (partDepthMat == null) partDepthMat = new Material(partDepthShader);
            extraOccluders.RemoveWhere(r => r == null);
            foreach (var r in extraOccluders)
                if (r.enabled && r.gameObject.activeInHierarchy)
                    occluders.Add(r);
            var vessels = FlightGlobals.VesselsLoaded;
            if (vessels == null) return;
            foreach (var v in vessels)
            {
                if (v == null || v.parts == null) continue;
                foreach (var p in v.parts)
                {
                    if (p == null) continue;
                    var rs = p.FindModelRenderersCached();
                    if (rs == null) continue;
                    for (int i = 0; i < rs.Count; i++)
                    {
                        var r = rs[i];
                        if (r != null && r.enabled && r.isVisible && r.gameObject.activeInHierarchy && (r is MeshRenderer || r is SkinnedMeshRenderer))
                            occluders.Add(r);
                    }
                }
            }
        }

        /// <summary>Takes the low-res pass off the cameras (scene teardown).</summary>
        public static void ReleaseCompositor()
        {
            foreach (var c in lowResCams) if (c != null && lowResBuffer != null) c.RemoveCommandBuffer(UnityEngine.Rendering.CameraEvent.AfterForwardAlpha, lowResBuffer);
            lowResCams.Clear();
            pausedCams.Clear();
            lowResItems.Clear();
            shockItems.Clear();
            fireLights.Clear();   // fireball lighting
            if (lowResBuffer != null) { lowResBuffer.Release(); lowResBuffer = null; }
        }

        /// <summary>The refracting shock shell material (null without the bundle).</summary>
        public static Material MakeShockMaterial()
        {
            if (!loadTried) Load();
            return shockShader != null && shockShader.isSupported ? new Material(shockShader) : null;
        }

        /// <summary>The raised-sea material for nuclear water waves (null without the bundle).</summary>
        public static Material MakeWaterWaveMaterial()
        {
            if (!loadTried) Load();
            return waterShader != null && waterShader.isSupported ? new Material(waterShader) : null;
        }

        static Mesh sphere;
        public static Mesh Sphere()
        {
            if (sphere != null) return sphere;
            // a fine UV sphere (radius 0.5, like Unity's primitive): the shock front spans the whole view up close,
            // and the primitive's 20 segments show as facets along its silhouette
            const int seg = 128, rings = 64;
            var verts = new Vector3[(seg + 1) * (rings + 1)];
            var norms = new Vector3[verts.Length];
            for (int r = 0; r <= rings; r++)
            {
                float th = Mathf.PI * r / rings;
                for (int g = 0; g <= seg; g++)
                {
                    float ph = 2f * Mathf.PI * g / seg;
                    var n = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                    verts[r * (seg + 1) + g] = 0.5f * n;
                    norms[r * (seg + 1) + g] = n;
                }
            }
            var tris = new int[seg * rings * 6];
            int k = 0;
            for (int r = 0; r < rings; r++)
                for (int g = 0; g < seg; g++)
                {
                    int a = r * (seg + 1) + g, b = a + seg + 1;
                    tris[k++] = a; tris[k++] = a + 1; tris[k++] = b;
                    tris[k++] = b; tris[k++] = a + 1; tris[k++] = b + 1;
                }
            sphere = new Mesh { name = "BDNukesSphere", vertices = verts, normals = norms, triangles = tris };
            sphere.RecalculateBounds();
            return sphere;
        }

        static Mesh Cube()
        {
            if (cube != null) return cube;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube = go.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(go);
            return cube;
        }

        /// <summary>Scene depth lets terrain and craft in front of the cloud hide it.</summary>
        static void EnableDepth()
        {
            if (FlightCamera.fetch == null || FlightCamera.fetch.cameras == null) return;
            foreach (var cam in FlightCamera.fetch.cameras)
                if (cam != null && (cam.depthTextureMode & DepthTextureMode.Depth) == 0)
                    cam.depthTextureMode |= DepthTextureMode.Depth;
        }

        readonly Transform owner;
        readonly GameObject box, shadowBox;
        readonly Material mat, shadowMat;
        Material matV2;   // cloud style 2 (BDNukes/VolumetricCloudV2), made the first time it is drawn

        /// <summary>The cloud style in use: 1 only when the setting asks for it and the bundle has the v2 shader.</summary>
        public static bool StyleV2 => NukeSettings.Current.cloudStyle == 1 && shaderV2 != null;


        public NukeVolumetric(Transform detonation)
        {
            owner = detonation;
            box = new GameObject("VolumetricCloud");
            box.transform.SetParent(detonation, false);
            // a transform only: the cloud is drawn by the flight cameras' command buffer, never as a scene renderer
            mat = new Material(shader);
            mat.SetTexture("_Noise", noise);
            if (shadowShader != null && shadowShader.isSupported)
            {
                shadowBox = new GameObject("VolumetricCloudShadow");
                shadowBox.transform.SetParent(detonation, false);
                shadowMat = new Material(shadowShader);
                shadowMat.SetTexture("_Noise", noise);
            }
            EnableDepth();
        }

        public void Destroy()
        {
            if (mat != null) Object.Destroy(mat);
            if (box != null) Object.Destroy(box);
            if (matV2 != null) Object.Destroy(matV2);
            if (shadowMat != null) Object.Destroy(shadowMat);
            if (shadowBox != null) Object.Destroy(shadowBox);
        }

        public void Update(ref NukeVolumeState v, int steps) => Update(ref v, steps, 0f, 0f, 0f, 90f, false, false);

        /// <summary>
        /// Queues the cloud for this frame. W (kt), t (s since the burst), riseTime, overOcean and groundBurst only matter
        /// for cloud style 2, which reshapes a copy of the state (the caller's state is never changed).
        /// </summary>
        public void Update(ref NukeVolumeState v0, int steps, float W, float R, float t, float riseTime, bool overOcean, bool groundBurst, float shadowScale = 1f)
        {
            bool v2 = StyleV2 && W > 0f;
            NukeVolumeState v = v0;
            if (v2) NukeVolumeStyle2.Adjust(ref v, W, R, t, riseTime, overOcean, groundBurst);
            var mat = this.mat;
            if (v2)
            {
                if (matV2 == null) { matV2 = new Material(shaderV2); matV2.SetTexture("_Noise", noise); }
                mat = matV2;
            }
            bool on = NukeVolumeShader.Visible(ref v);
            bool shadow = on && shadowScale > .001f && shadowMat != null && !NukePerf.NoShadow && NukeSettings.Current.cloudShadows && v.daylight > 0.02f;
            if (!on) return;
            NukeVolumeShader.Bounds(ref v, out var min, out var max);
            box.transform.localPosition = 0.5f * (min + max);
            box.transform.localRotation = Quaternion.identity;
            box.transform.localScale = max - min;
            int cd = v2 ? CoverageDivisor(box.transform) : 1;
            if (v2) coverDivisorNext = Mathf.Max(coverDivisorNext, cd);
            // a cloud big enough to need a coarse buffer is also seen close up through its own thick interior: fewer samples there
            NukeVolumeShader.Apply(mat, ref v, owner.worldToLocalMatrix, min, max, cd >= 3 ? Mathf.Max(16, Mathf.RoundToInt(steps * 0.7f)) : steps);
            if (shadow)
            {
                NukeVolumeShader.ShadowBounds(ref v, min, max, out var smin, out var smax);
                shadowBox.transform.localPosition = 0.5f * (smin + smax);
                shadowBox.transform.localRotation = Quaternion.identity;
                shadowBox.transform.localScale = smax - smin;
                NukeVolumeShader.Apply(shadowMat, ref v, owner.worldToLocalMatrix, min, max, steps);
                shadowMat.SetVector("_ShadowMin", smin);
                shadowMat.SetVector("_ShadowMax", smax);
                shadowMat.SetVector("_ShadowParams", new Vector4(NukeSettings.Current.cloudShadowStrength * shadowScale, 6f * Mathf.Max(1f, max.y - v.groundY), 0f, 0f));
            }
            lowResItems.Add(new NukeVolumeCompositor.Item
                {
                    mesh = Cube(), matrix = box.transform.localToWorldMatrix, material = mat,
                    shadowMatrix = shadow ? shadowBox.transform.localToWorldMatrix : Matrix4x4.identity,
                    shadowMaterial = shadow ? shadowMat : null,
                });
        }
    }
}
