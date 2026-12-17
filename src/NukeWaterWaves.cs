using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// What a burst at or over the sea does to the water itself.
    ///
    /// Waves: an underwater or surface burst digs a cavity in the sea, and its collapse sends out a train of waves
    /// (Crossroads Baker, 23 kt at 27 m deep: a first wave 28 m high at 300 m, still 2 m at 6 km). Height falls off as
    /// 1/r, scaled as W^0.54 (Glasstone); the waves are deep-water ones, as long as the cavity is wide (~600 m for 23 kt,
    /// ~ W^0.3), so they run at sqrt(g wavelength / 2 pi): ~30 m/s for Baker, faster for megatons. A low air burst
    /// makes much smaller ones. Where the sea shoals they steepen and break white on the shore; islands shadow them.
    /// The wave is drawn as a band of mesh over the ocean, following the planet's curve, and it moves what floats:
    /// each part is carried with the water's orbital motion and lifted on the crests (tipping boats as it passes).
    ///
    /// Shock ring: where an air burst's blast wave meets the sea it roughens the surface, and a dark ring sweeps out
    /// across the water at the shock's speed (seen in film of air bursts over the Pacific), slowly calming behind.
    /// </summary>
    internal class NukeWaterWaves : MonoBehaviour
    {
        const int NA = 192;           // segments around
        const int NRW = 96;          // rows across the wave band
        const int NRS = 24;           // rows across the shock ring band
        const int GA = 128, GR = 96; // sea-depth grid (around x out)
        static readonly Vector2[] bearings = Bearings();
        static Vector2[] Bearings()
        {
            var directions = new Vector2[NA+1];
            for (int i = 0; i < NA; ++i)
            {
                float a = i * 2f * Mathf.PI / NA;
                directions[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }
            directions[NA] = directions[0];
            return directions;
        }

        const float MaxLife = 900f;

        CelestialBody body;
        double lat, lon;
        double spawnTime;
        bool universalTime;
        float nextMesh;
        float delay;
        float t;
        float W, R, hb, cSound, extreme, ringRadius;
        bool waves, shockRing;
        float lambda, cFront, k0, kMin, kMax, f, rMax, life, A0;
        float bodyR, gee, boreGain;
        const float SmallYield = 23f; // kt, Baker scale: ordinary waves only
        const float FullBore = 250f;

        // sea depth around the burst (m, negative over land), filled a few rows a frame; then "open": 1 where the
        // wave can reach from the burst along that bearing, falling to 0 behind land
        float[] depthGrid, openGrid;
        int gridFilled;
        readonly bool[] blocked = new bool[GA];
        bool gridDone;
        float gridStep;

        Mesh waveMesh, shockMesh;
        Vector3[] wv, wn, sv, sn;
        readonly List<Vector4> wf = new List<Vector4>(), sf = new List<Vector4>();   // the flat sea's normals and the height above it (uv2)
        Color[] wc, sc;
        Material mat;
        bool simpleWater;
        float sunlight;
        MeshRenderer waveRenderer, shockRenderer;
        NukeSurfaceFront breakers;
        const int CrestRow = NRW - 12;
        float crestRadius, crestWidth, crestTime;
        float waveFade;

        internal static bool AtCapacity => active.Count >= 3;
        static readonly List<NukeWaterWaves> active = new List<NukeWaterWaves>();

        /// <param name="alt">burst altitude above sea level (negative underwater)</param>
        public static void Spawn(CelestialBody body, double lat, double lon, double alt, float W, float R, float c,
            double spawnTime, float delay, bool useUT = false)
        {
            var s = NukeSettings.Current;
            if (AtCapacity || !(useUT ? NukeAftermath.Options.waves : s.waterWaves) || body == null || !body.ocean || W <= 0f) return;
            double terrain = body.pqsController != null ? body.TerrainAltitude(lat, lon, true) : 0d;
            if (terrain >= 0d) return;   // over land
            float hb = Mathf.Max(0f, (float)alt);
            float depth = (float)Math.Max(0d, -alt);
            float seaDepth = (float)-terrain;

            float lambda = Mathf.Clamp(420f * Mathf.Pow(W / 23f, 0.3f), 50f, 3000f);   // shorter than the open-ocean figure, so the wave reads as a steep wall rather than a long low swell
            // how much of Baker's wave this burst makes: all of it under water, less at the surface, little from the air
            float f;
            if (depth > 0f) f = Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(depth / Mathf.Max(5f, 0.6f * R)));
            else if (hb < R) f = Mathf.Lerp(0.45f, 0.2f, hb / R);
            else f = 0.2f * Mathf.Exp(-(hb - R) / (0.7f * R));
            // a burst in a shallow sea can't throw much water: it digs the bottom instead
            f *= Mathf.Clamp(Mathf.Sqrt(seaDepth / (0.25f * lambda)), 0.25f, 1f);
            // Suppress both the cinematic gain and the leading wall for small shots.
            // A very small splash retains the fast, cosmetic surface shock only.
            float gain = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(SmallYield, FullBore, W));
            f *= Mathf.Lerp(1f / Dramatic, 1f, gain);
            float a0 = Dramatic * f * 1550f * Mathf.Pow(W, 0.54f) / lambda;   // height a wavelength out
            bool waves = W >= 10f && a0 >= 0.4f;
            // an underwater burst sends its shock up to the surface at the speed of sound in water: a pale, roughened ring racing out
            bool ring = (depth <= 0f && hb > 0.25f * R && hb < 12f * R && body.atmosphere) || (depth > 0f && depth < 3f * R);
            if (!waves && !ring) return;

            var go = new GameObject("BDNukes_WaterWaves");
            var wave = go.AddComponent<NukeWaterWaves>();
            wave.universalTime = useUT;
            wave.boreGain = gain * Mathf.Clamp01(1f - hb / R);
            wave.Setup(body, lat, lon, W, R, hb, depth > 0f ? 1500f : c, lambda, f, waves, ring, spawnTime, delay);
        }

        void Setup(CelestialBody b, double la, double lo, float w, float r, float h, float c, float lam, float ff,
            bool wav, bool ring, double sTime, float d)
        {
            body = b; lat = la; lon = lo; W = w; R = r; hb = h; cSound = Mathf.Max(50f, c);
            lambda = lam; f = ff; waves = wav; shockRing = ring; spawnTime = sTime; delay = d;
            extreme = NukeExtreme.Weight(w);
            bodyR = (float)body.Radius;
            // Only the cosmetic slick follows the cloud. Keep R for the
            // gravity waves, their reach and the forces on floating parts.
            ringRadius = NukeExtreme.Radius(R, bodyR, extreme);
            gee = (float)(body.GeeASL * 9.80665) * WaveSpeedUp;
            // the cavity makes waves around its own size; longer ones lead, shorter ones follow (see Wave)
            k0 = 2f * Mathf.PI / lambda;
            kMin = k0 * Mathf.Exp(-2.2f * Spread);
            kMax = k0 * Mathf.Exp(2.2f * Spread);
            cFront = Mathf.Sqrt(gee / (4f * kMin));                 // the leading edge's speed (the longest waves' group speed)
            A0 = Dramatic * f * 1550f * Mathf.Pow(W, 0.54f);
            float rFade = A0 / 0.25f;                               // where the waves are down to a quarter metre
            life = waves ? Mathf.Min(MaxLife, rFade / cFront) : 0f;
            float ringEnd = shockRing ? RingEnd() : 0f;
            if (shockRing) life = Mathf.Max(life, 17f * R / cSound);
            rMax = Mathf.Max(waves ? Mathf.Min(rFade, cFront * life) + lambda + 1.4f * R : 0f, ringEnd + 2f * R);
            rMax = Mathf.Min(rMax, 0.4f * bodyR);
            gridStep = rMax / GR;
            depthGrid = new float[GA * GR];
            openGrid = new float[GA * GR];
            for (int i = 0; i < openGrid.Length; i++) { depthGrid[i] = 1000f; openGrid[i] = 1f; }

            mat = NukeVolumetric.MakeWaterWaveMaterial();
            if (mat == null)
            {
                // The optional Windows shader bundle may be absent. Keep the moving
                // surface and whitecaps visible using the stock particle shader.
                simpleWater = true;
                NukeAssets.Init();
                mat = new Material(NukeAssets.Mist) { mainTexture = Texture2D.whiteTexture };
            }
            if (waves) waveMesh = MakeMesh("Waves", NRW, out waveRenderer, out wv, out wn, out wc);
            if (waves && boreGain > 0f)
            {
                NukeAssets.Init();
                breakers = new NukeSurfaceFront(NukeSettings.Current.particleDensity < .8f ? NA / 2 : NA);
            }
            if (shockRing) shockMesh = MakeMesh("ShockRing", NRS, out shockRenderer, out sv, out sn, out sc);
            Anchor();
            active.Add(this);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneChange);
            if (waves && boreGain > 0f) Debug.Log($"[BDNukes]: Breaking crest starts at {1.4f * R:F0} m, speed {BoreSpeed:F1} m/s.");
            Debug.Log($"[BDNukes]: Sea {(waves ? $"waves: {A0 / lambda:F1} m high a wavelength ({lambda:F0} m) out, leading edge at {cFront:F0} m/s" : "")}{(waves && shockRing ? "; " : "")}{(shockRing ? "shock ring on the water" : "")}.");
        }

        /// <summary>How far out the shock still visibly marks the water.</summary>
        float RingEnd()
        {
            float rs = 18f * R;
            return Mathf.Sqrt(Mathf.Max(0f, rs * rs - hb * hb));
        }

        Mesh MakeMesh(string name, int rows, out MeshRenderer renderer, out Vector3[] v, out Vector3[] n, out Color[] c)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.layer = 15;   // local scenery, like the ocean
            var m = new Mesh { name = "BDNukes" + name };
            m.MarkDynamic();
            int nv = (rows + 1) * (NA + 1);
            if (nv > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            v = new Vector3[nv]; n = new Vector3[nv]; c = new Color[nv];
            var flats = rows == NRW ? wf : sf;
            flats.Clear();
            for (int i = 0; i < nv; i++) flats.Add(new Vector4(0f, 1f, 0f, 0f));
            var tri = new int[rows * NA * 6];
            int k = 0;
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < NA; i++)
                {
                    int a = j * (NA + 1) + i, b = a + NA + 1;
                    tri[k++] = a; tri[k++] = b; tri[k++] = a + 1;
                    tri[k++] = a + 1; tri[k++] = b; tri[k++] = b + 1;
                }
            m.vertices = v; m.normals = n; m.colors = c;
            m.SetUVs(1, flats);
            m.triangles = tri;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f * rMax);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = renderer = go.AddComponent<MeshRenderer>();
            mr.enabled = false;
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return m;
        }

        void OnSceneChange(GameScenes scene) { Destroy(gameObject); }

        void OnDestroy()
        {
            active.Remove(this);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneChange);
            breakers?.Destroy();
            if (waveMesh != null) Destroy(waveMesh);
            if (shockMesh != null) Destroy(shockMesh);
            if (mat != null) Destroy(mat);
        }

        void Anchor()
        {
            Vector3 p = body.GetWorldSurfacePosition(lat, lon, 0d);
            transform.position = p;
            Vector3 up = (p - (Vector3)body.position).normalized;
            Vector3 north = Vector3.ProjectOnPlane(((Vector3)(body.GetWorldSurfacePosition(90d, 0d, 0d) - body.position)).normalized, up);
            if (north.sqrMagnitude < 1e-6f) north = Vector3.ProjectOnPlane(Vector3.forward, up);
            transform.rotation = Quaternion.LookRotation(north.normalized, up);
        }

        // ---------------------------------------------------------------- the sea around the burst

        void FillGrid()
        {
            if (gridDone || body.pqsController == null) { gridDone = true; return; }
            // Survey near to far. Finish land shadowing one radius at a time so
            // the near field is ready first and no final full-grid pass is needed.
            int ir = gridFilled / GA;
            int budget = waves ? GA : GA / 4;
            for (int i = 0; i < budget; i++)
            {
                int ia = gridFilled++ % GA;
                float th = ia * 2f * Mathf.PI / GA, r = (ir + .5f) * gridStep;
                Vector3 w = transform.TransformPoint(SpherePoint(r, Mathf.Cos(th), Mathf.Sin(th), 0f, out _));
                float depth = (float)-body.TerrainAltitude(body.GetLatitude(w), body.GetLongitude(w), true);
                depthGrid[ia * GR + ir] = depth;
                if (depth <= 0f) blocked[ia] = true;
            }
            if (gridFilled % GA != 0) return;
            if (waves)
            {
                for (int ia = 0; ia < GA; ia++)
                {
                    if (!blocked[ia]) continue;
                    int clear = 0;
                    for (int da = -2; da <= 2; da++)
                        if (!blocked[(ia + da + GA) % GA]) clear++;
                    int index = ia * GR + ir;
                    openGrid[index] = depthGrid[index] > 0f ? .6f * clear / 5f : 0f;
                }
            }
            if (gridFilled < GA * GR) return;
            gridDone = true;
        }

        void SampleSea(float r, float cosT, float sinT, out float depth, out float open)
        {
            float th = Mathf.Atan2(sinT, cosT);
            if (th < 0f) th += 2f * Mathf.PI;
            SampleGrid(r, th / (2f * Mathf.PI) * GA, out depth, out open);
        }

        void SampleGrid(float r, float fa, out float depth, out float open)
        {
            float fr = r / gridStep - 0.5f;
            fr = Mathf.Min(fr, GR - 1f);
            int a0 = (int)fa % GA, a1 = (a0 + 1) % GA;
            fr = Mathf.Max(0f, fr);
            int r0 = Mathf.Min((int)fr, GR - 1), r1 = Mathf.Min(r0 + 1, GR - 1);
            float ta = fa - Mathf.Floor(fa), tr = fr - r0;
            depth = Mathf.Lerp(Mathf.Lerp(depthGrid[a0 * GR + r0], depthGrid[a0 * GR + r1], tr), Mathf.Lerp(depthGrid[a1 * GR + r0], depthGrid[a1 * GR + r1], tr), ta);
            open = Mathf.Lerp(Mathf.Lerp(openGrid[a0 * GR + r0], openGrid[a0 * GR + r1], tr), Mathf.Lerp(openGrid[a1 * GR + r0], openGrid[a1 * GR + r1], tr), ta);
        }

        /// <summary>A point h above the sea, r along the surface from the burst on bearing (cos, sin), in the anchor frame.</summary>
        Vector3 SpherePoint(float r, float c, float s, float h, out Vector3 normal)
        {
            float phi = r / bodyR;
            float sp = Mathf.Sin(phi), half = Mathf.Sin(0.5f * phi);
            normal = new Vector3(sp * s, Mathf.Cos(phi), sp * c);
            return new Vector3(sp * bodyR * s, -2f * half * half * bodyR, sp * bodyR * c) + normal * h;
        }

        // ---------------------------------------------------------------- the wave train

        // The waves of a sudden disturbance in deep water (Cauchy-Poisson): at distance r and time t the sea there
        // carries waves of wavenumber k = g t^2 / (4 r^2), with phase g t^2 / (4 r). The longest waves run out first;
        // behind them come shorter, steeper and slower ones, so the rings multiply and tighten toward the middle as they
        // spread. Which of them are strong depends on the cavity that made them: a band of wavenumbers around k0.
        const float Spread = 0.9f;    // width of that band (in ln k): wide, so tall long waves lead well ahead of the plume that hides the middle
        // Glasstone's scaling is for the open ocean and is a modest swell by KSP's sizes; it is played up so a big water
        // burst sends a tsunami that is really seen, not only measured
        const float Dramatic = 3.5f;
        // the train travels faster than real deep-water waves would (c ~ sqrt(g)): at the real ~50 m/s a tsunami takes minutes to
        // cross even a few km, longer than a blast is watched. Real tsunamis run 200 m/s in the deep sea; this keeps them in that spirit
        const float WaveSpeedUp = 5f;

        float RIn => Mathf.Max(5f, t * Mathf.Sqrt(gee / (4f * kMax)));
        float ROut => Mathf.Max(10f, t * cFront);

        /// <summary>Sea surface height (m), its rate of rise (m/s), its slope outward, and the outward speed of the
        /// water at the surface (m/s), r from the burst. "open"/"depth" from SampleSea.</summary>
        // The tsunami bore: a steep-fronted wall that rides the leading edge of the train. The dispersive train alone keeps its
        // strong waves close in, behind the burst's plume, and the long waves that outrun it are low swells; the bore is the
        // wave you actually see coming, tall at range, a steep face with a long back and a white, breaking crest.
        // Start the lip just outside the column, where the cavity displaces water.
        // Its radius, unlike the expanding air shock, is an arc length along the sea.
        float BoreSpeed => .9f * cFront;
        float BoreR => 1.4f * R + BoreSpeed * t;
        float BoreW => Mathf.Max(80f, .03f * BoreR + .25f * lambda);
        float BoreH => Mathf.Min(1.15f * A0 / Mathf.Max(BoreR, 2.5f * R), 220f)
            * boreGain * Mathf.SmoothStep(0f, 1f, t / 5f);
        bool BoreOn => waves && boreGain > 0f && t > .5f;
        float OuterEdge => BoreOn ? BoreR + .85f * BoreW : ROut;

        // All bearings on a mesh row share the same wave phase and bore profile.
        // Evaluate the transcendental functions once per row, or once per floating part.
        struct Profile
        {
            public float k, amplitude, cos, sin, omega;
            public float bore, derivative, white;
        }

        Profile ProfileAt(float r)
        {
            Profile q = default;
            if (!waves || t <= .5f || r <= 1f) return q;
            if (BoreOn)
            {
                float sd = r - BoreR, wb = BoreW;
                float a = (sd >= 0f ? .24f : 1.6f) * wb;
                float p = Mathf.Exp(-(sd * sd) / (a * a));
                q.bore = p;
                q.derivative = -2f * sd * p / (a * a);
                // A continuous crest with a short tongue of froth washing down its face.
                float width = (sd >= 0f ? .27f : .48f) * wb;
                q.white = Mathf.Exp(-(sd * sd) / (width * width));
            }
            float k = gee * t * t / (4f * r * r);
            float x = Mathf.Log(k / k0) / Spread;
            if (x * x > 4.84f * 1.3f) return q;
            q.k = k;
            q.amplitude = Mathf.Min(.11f * lambda * f, A0 / Mathf.Max(r, .5f * lambda)) * Mathf.Exp(-.5f * x * x)
                * Mathf.Clamp01(t / (.5f * lambda / Mathf.Sqrt(gee / k0)));
            q.cos = Mathf.Cos(k * r);
            q.sin = Mathf.Sin(k * r);
            q.omega = Mathf.Sqrt(gee * k);
            return q;
        }

        void Wave(ref Profile q, float height, float depth, float open, out float eta, out float etaT, out float slope, out float u, out float foam)
        {
            WaveTrain(ref q, depth, open, out eta, out etaT, out slope, out u, out foam);
            if (q.bore < .001f || open <= 0f || depth <= 0f) return;
            float h = Mathf.Min(height * open, .8f * depth + 3f);
            float e = h * q.bore;
            eta += e;
            slope += h * q.derivative;
            etaT -= BoreSpeed * h * q.derivative;
            u += .5f * BoreSpeed * e / Mathf.Max(depth, e + 10f);
            foam = Mathf.Max(foam, q.white * Mathf.Clamp01(h / 5f));
        }

        static void WaveTrain(ref Profile q, float depth, float open, out float eta, out float etaT, out float slope, out float u, out float foam)
        {
            eta = etaT = slope = u = foam = 0f;
            if (q.amplitude <= 0f || open <= 0f || depth <= 0f) return;
            float k = q.k, A = q.amplitude * open;
            // shoaling: once the sea is shallower than half a wavelength the wave slows, bunches up and grows
            float dpt = Mathf.Max(depth, 0.5f);
            float half = Mathf.PI / k;
            float shoal = dpt < half ? Mathf.Min(Mathf.Pow(half / dpt, 0.25f), 2.5f) : 1f;
            A *= shoal;
            // water can't stand steeper than this: the rest breaks (whitecaps)
            float steep = A * k;
            if (steep > 0.34f) { A = 0.34f / k; }
            float c = q.cos, sn = q.sin, omega = q.omega;
            eta = A * c;
            etaT = -A * omega * sn;
            slope = A * k * sn;
            u = A * omega * c;   // orbital velocity at the surface (deep water)
            // whitecaps on steep crests; surf where the wave breaks on a shelving shore (a crest higher than ~0.78 x depth)
            foam = Mathf.Clamp01((steep - 0.07f) * 8f) * Mathf.Clamp01(c * 1.5f);
            if (eta > 0.78f * dpt) { foam = 1f; eta = 0.78f * dpt + 0.3f * (eta - 0.78f * dpt); }
            foam = Mathf.Max(foam, Mathf.Clamp01(1f - dpt / 6f) * Mathf.Clamp01(Mathf.Abs(eta) / 0.5f));
            // a big crest runs white along its top: the face of a tsunami, not a smooth swell
            foam = Mathf.Max(foam, Mathf.Clamp01((eta - 4f) / 9f) * Mathf.Clamp01(c * 2f));
        }

        // ---------------------------------------------------------------- the shock ring (air bursts)

        void Ring(float r, float rs, float rg, float w, out float slick, out float foam)
        {
            slick = foam = 0f;
            if (rg <= 0f) return;
            float d = rg - r;                      // > 0 behind the front
            if (d < -2.5f * w) return;
            // the strength of the shock where it meets the sea: falls with the slant distance
            float strength = Mathf.Pow(Mathf.Clamp01(3.5f * ringRadius / rs), 0.7f) * Mathf.Clamp01(1f - rs / (18f * ringRadius));
            float front = Mathf.Exp(-(d * d) / (w * w));
            float behind = d > 0f ? Mathf.Exp(-d / Mathf.Max(ringRadius, 3f * w)) * Mathf.Exp(-t / 60f) * .55f * Mathf.Clamp01(d / w) : 0f;
            slick = Mathf.Clamp01(strength * (front + behind) * 1.6f);
            // close in, the front tears spray off the crests: a white edge
            foam = Mathf.Clamp01(strength * front * 1.5f - 0.1f);
        }

        // ---------------------------------------------------------------- per frame

        void OnEnable() { Camera.onPreCull += DrawFor; }
        void OnDisable() { Camera.onPreCull -= DrawFor; }

        void Update() { long pf = NukePerf.Begin(); UpdateCore(); NukePerf.End("WaterWaves.Update", pf); }

        void UpdateCore()
        {
            if (body == null || !HighLogic.LoadedSceneIsFlight) { Destroy(gameObject); return; }
            if (!FlightGlobals.ready) return;
            t = (float)((universalTime ? NukeAftermath.Now : NukeFXManager.FxTime) - spawnTime - delay);
            bool enabledNow = universalTime ? NukeAftermath.Enabled && NukeAftermath.Options.waves : NukeSettings.Current.waterWaves;
            if (t > life || !enabledNow) { Destroy(gameObject); return; }
            // Keep physics and the bounded terrain survey running even off camera.
            if (FlightGlobals.currentMainBody == body) { Anchor(); if (!gridDone) FillGrid(); }
        }

        void DrawFor(Camera cam)
        {
            bool visible = t > 0f && t <= life && mat != null && body != null && FlightGlobals.ready
                && body == FlightGlobals.currentMainBody && NukeSurfaceFront.FlightView(cam);
            if (visible)
            {
                Anchor();
                float reach = rMax + Mathf.Min(cam.farClipPlane, 160000f);
                visible = (cam.transform.position - transform.position).sqrMagnitude < reach * reach;
            }
            float rs = NukeExtreme.ShockRadius(ringRadius, cSound, t, extreme);
            bool ring = visible && shockRing && rs > hb && rs < 18f * ringRadius && NukeExtreme.Front(extreme, t) > 0f;
            bool train = visible && waves && t > .5f;
            // Keep the scene renderers for water depth, culling and probe diagnostics.
            if (waveRenderer != null && waveRenderer.enabled != train) waveRenderer.enabled = train;
            if (shockRenderer != null && shockRenderer.enabled != ring) shockRenderer.enabled = ring;
            if (!ring && !train) return;
            if (Time.unscaledTime >= nextMesh)
            {
                nextMesh = Time.unscaledTime + (NukeSettings.Current.particleDensity < .5f ? 1f / 15f : 1f / 24f);
                SetLighting();
                if (train) BuildWave();
                if (ring) BuildRing(rs);
            }
            if (train && breakers != null && crestRadius > 0f && BoreH > .5f) DrawBreakers(cam);
        }

        // Use the exact crest vertices from the last surface update, including
        // shoaling, curvature and land occlusion. Only the spray faces the eye.
        void DrawBreakers(Camera cam)
        {
            Vector3 eye = transform.InverseTransformPoint(cam.transform.position);
            float distance = eye.magnitude;
            if (distance - crestRadius > cam.farClipPlane || distance > 160000f + crestRadius) return;
            int count = breakers.bearings.Length;
            float span = 1.65f * 2f * Mathf.PI * crestRadius / count;
            float metresPerPixel = 2f * Mathf.Tan(.5f * Mathf.Deg2Rad * cam.fieldOfView) / Mathf.Max(1, cam.pixelHeight);
            Color foam = new Color(.96f, .99f, 1f) * sunlight;
            for (int i = 0; i < count; i++)
            {
                int j = CrestRow * (NA + 1) + i * (NA / count);
                Vector3 p = wv[j];
                float height = Mathf.Max(0f, wf[j].w);
                float range = (eye - p).magnitude;
                float froth = .5f + .5f * Mathf.Sin(i * 7.3f + crestTime * 1.8f);
                float width = Mathf.Min(.36f * crestWidth, Mathf.Max(.7f * height, 2.5f * metresPerPixel * range));
                foam.a = (.58f + .32f * froth) * Mathf.Clamp01((height - 1f) / 6f)
                    * Mathf.Clamp01((160000f - range) / 70000f) * waveFade;
                // Spray stays on the lip, with feathering into the sky and down the face.
                Vector3 up = wf[j];
                breakers.Set(i, p + up * (.22f * height * froth), eye, span, width * (.8f + .4f * froth), foam, extreme);
            }
            breakers.Draw(cam, transform);
        }

        void SetLighting()
        {
            Vector3 up = transform.up;
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            Vector3 toSun = sun != null ? ((Vector3)(sun.position - (Vector3d)transform.position)).normalized : up;
            float elev = Vector3.Dot(toSun, up);
            float day = Mathf.Clamp01((elev + 0.08f) / 0.25f);
            sunlight = .16f + .84f * day;
            if (simpleWater) return;
            // the low sun reddens through more air
            Color sunCol = Color.Lerp(new Color(1f, 0.55f, 0.3f), new Color(1f, 0.97f, 0.9f), Mathf.Clamp01(elev * 3f)) * 1.1f * day;
            Color sky = Color.Lerp(new Color(0.85f, 0.6f, 0.5f), new Color(0.55f, 0.68f, 0.85f), Mathf.Clamp01(elev * 2.5f)) * Mathf.Lerp(0.04f, 1f, day);
            mat.SetVector("_WSunDir", toSun);
            mat.SetVector("_WUp", up);
            mat.SetColor("_WSunColor", sunCol);
            mat.SetColor("_WSkyColor", sky);
            mat.SetColor("_WDeepColor", new Color(0.03f, 0.09f, 0.13f));
            mat.SetColor("_WAmbient", sky * 0.35f + new Color(0.01f, 0.012f, 0.015f));
            mat.SetVector("_WFade", new Vector4(110000f, 160000f, 0f, 0f));
        }

        void BuildWave()
        {
            // rows evenly spaced in the waves' phase, so every crest gets the same number of rows however tight
            float rOut = OuterEdge, rIn = RIn;
            float g4 = gee * t * t / 4f;
            float phOut = g4 / rOut, phIn = g4 / rIn;
            float boreHeight = BoreH;
            // Reserve rows on both sides of the crest, including its exact peak.
            int nPh = BoreOn ? NRW - 40 : NRW;
            crestRadius = BoreOn ? BoreR : 0f;
            crestWidth = BoreW;
            crestTime = t;
            waveFade = Mathf.Clamp01(t / 2f) * Mathf.Clamp01((life - t) / 8f);
            float rLin = Mathf.Max(rIn * 1.5f, BoreR - 4f * BoreW);
            float phLin = BoreOn ? g4 / rLin : phOut;
            int idx = 0;
            for (int j = 0; j <= NRW; j++)
            {
                float fj = j / (float)NRW;
                float r = j <= nPh ? g4 / Mathf.Lerp(phIn, phLin, j / (float)nPh)
                    : j <= CrestRow ? Mathf.Lerp(rLin, BoreR, (j - nPh) / (float)(CrestRow - nPh))
                    : Mathf.Lerp(BoreR, rOut, (j - CrestRow) / (float)(NRW - CrestRow));
                Profile profile = ProfileAt(r);
                float kk = Mathf.Max(1e-5f, g4 / (r * r));
                // Each vertex on a row has the same phase, spherical radius and
                // dispersion. Only depth and land shadow vary with bearing.
                float phi = r / bodyR, sp = Mathf.Sin(phi), cp = Mathf.Cos(phi), half = Mathf.Sin(phi*.5f);
                float drop = -2 * half * half * bodyR;
                float edge = Mathf.Clamp01(fj * 6f) * Mathf.Clamp01((1f - fj) * 12f);
                for (int i = 0; i <= NA; i++, idx++)
                {
                    float c = bearings[i].x, s = bearings[i].y;
                    SampleGrid(r, i * (GA / (float)NA), out float depth, out float open);
                    Wave(ref profile, boreHeight, depth, open, out float eta, out _, out float slope, out _, out float foam);
                    // drawn just above the sea so the ocean doesn't swallow the troughs: their depth shows in the light
                    float h = 0.35f + Mathf.Max(eta, 0.12f * eta);
                    Vector3 nUp = new Vector3(sp*s, cp, sp*c);
                    Vector3 p = new Vector3(nUp.x*bodyR, drop, nUp.z*bodyR) + nUp*h;
                    Vector3 outward = new Vector3(cp*s, -sp, cp*c);
                    wv[idx] = p;
                    wn[idx] = (nUp - outward * slope).normalized;
                    wf[idx] = new Vector4(nUp.x, nUp.y, nUp.z, eta);
                    // the wave's local height (its envelope, not the height at this phase): how strongly it shades
                    float amp = Mathf.Sqrt(eta * eta + slope * slope / (kk * kk));
                    float shade = Mathf.Clamp01(amp / 0.5f);
                    float sea = Mathf.Clamp01(depth);
                    float alpha = edge * sea * waveFade;
                    wc[idx] = simpleWater ? SurfaceColor(foam, alpha * shade, slope) : new Color(foam, alpha, 0f, shade);
                }
            }
            waveMesh.vertices = wv; waveMesh.normals = wn; waveMesh.colors = wc; waveMesh.SetUVs(1, wf);
        }

        Color SurfaceColor(float foam, float opacity, float slope)
        {
            Color water = Color.Lerp(new Color(.035f, .17f, .24f), new Color(.24f, .52f, .62f),
                .5f - slope * 3);
            Color c = Color.Lerp(water, Color.white, foam) * sunlight;
            c.a = opacity * (.68f + .32f * foam);
            return c;
        }

        void BuildRing(float rs)
        {
            float g = rs * rs - hb * hb;
            float rg = g > 0f ? Mathf.Sqrt(g) : 0f;
            float w = Mathf.Max(0.08f * ringRadius, 15f) * (1f + rg / (6f * ringRadius));
            float rOut = rg + 2.5f * w;
            float ringFade = NukeExtreme.Front(extreme, t) * (1f - .65f * extreme);
            float rIn = Mathf.Max(0f, rg - Mathf.Max(3f * ringRadius, 12f * w));
            int idx = 0;
            for (int j = 0; j <= NRS; j++)
            {
                float fj = j / (float)NRS;
                // more rows near the front
                float r = Mathf.Lerp(rIn, rOut, 1f - (1f - fj) * (1f - fj));
                Ring(r, rs, rg, w, out float slick, out float foam);
                float phi = r / bodyR, sp = Mathf.Sin(phi), cp = Mathf.Cos(phi), half = Mathf.Sin(.5f * phi);
                float drop = -2f * half * half * bodyR;
                for (int i = 0; i <= NA; i++, idx++)
                {
                    float c = bearings[i].x, s = bearings[i].y;
                    SampleGrid(r, i * (GA / (float)NA), out float depth, out _);
                    Vector3 nUp = new Vector3(sp*s, cp, sp*c);
                    sv[idx] = new Vector3(nUp.x*bodyR, drop, nUp.z*bodyR) + .3f*nUp;
                    sn[idx] = nUp;
                    sf[idx] = new Vector4(nUp.x, nUp.y, nUp.z, 0f);
                    float sea = ringFade * Mathf.Clamp01(depth) * Mathf.Clamp01(fj * 8f) * Mathf.Clamp01((1f - fj) * 8f);
                    sc[idx] = simpleWater ? SurfaceColor(foam, sea * slick, 0) : new Color(foam, sea, slick, slick);
                }
            }
            shockMesh.vertices = sv; shockMesh.normals = sn; shockMesh.colors = sc; shockMesh.SetUVs(1, sf);
        }

        // ---------------------------------------------------------------- what floats

        void FixedUpdate()
        {
            if (!waves || body == null || FlightGlobals.currentMainBody != body || !FlightGlobals.ready || t <= .5f) return;
            if (FlightGlobals.VesselsLoaded == null) return;
            Vector3d center = body.position;
            Vector3 up0 = transform.up, north0 = transform.forward, east0 = transform.right;
            float rOutP = OuterEdge, rInP = RIn, boreHeight = BoreH;
            for (int vi = 0; vi < FlightGlobals.VesselsLoaded.Count; vi++)
            {
                Vessel v = FlightGlobals.VesselsLoaded[vi];
                if (v == null || v.packed || v.mainBody != body) continue;
                if (v.altitude > 0.1f * lambda + 50f) continue;
                for (int pi = 0; pi < v.parts.Count; pi++)
                {
                    Part p = v.parts[pi];
                    if (p == null || p.rb == null || p.physicalSignificance != Part.PhysicalSignificance.FULL) continue;
                    Vector3 rel = (Vector3)((Vector3d)p.rb.worldCenterOfMass - center);
                    float alt = rel.magnitude - bodyR;
                    Vector3 pUp = rel.normalized;
                    // A float dot product rounds to one over short distances on Kerbin.
                    float ang = 2f * Mathf.Asin(Mathf.Clamp01(.5f * (pUp - up0).magnitude));
                    float r = ang * bodyR;
                    if (r > rOutP || r < rInP) continue;
                    Vector3 flat = Vector3.ProjectOnPlane(pUp, up0);
                    float c = Vector3.Dot(flat, north0), s = Vector3.Dot(flat, east0);
                    float m = Mathf.Sqrt(c * c + s * s);
                    if (m < 1e-6f) { c = 1f; s = 0f; } else { c /= m; s /= m; }
                    SampleSea(r, c, s, out float depth, out float open);
                    if (depth <= 0f) continue;
                    Profile profile = ProfileAt(r);
                    if (profile.amplitude <= 0f && profile.bore < .001f) continue;
                    Wave(ref profile, boreHeight, depth, open, out float eta, out float etaT, out _, out float u, out _);
                    float size = Mathf.Clamp(p.prefabSize.magnitude * 0.5f, 0.5f, 6f);
                    float sub = eta - alt;                         // how far under the raised surface
                    if (sub < -size) continue;
                    float decay = Mathf.Exp(-Mathf.Max(0f, -alt) * 2f * Mathf.PI / lambda);
                    // the water's own motion at this point: out along the surface and up/down with it
                    Vector3 outward = Vector3.ProjectOnPlane(-up0, pUp).normalized;
                    Vector3 vWater = (outward * u + pUp * etaT) * decay;
                    Vector3 vPart = (Vector3)(p.rb.velocity + Krakensbane.GetFrameVelocity()) - (Vector3)v.mainBody.getRFrmVel(p.rb.worldCenterOfMass);
                    Vector3 acc = (vWater - vPart) * 0.9f * Mathf.Clamp01(sub / size + 0.5f);
                    // the sea is raised (or lowered) under the part: hold it up on the crest as the stock sea would at 0
                    float wet = Mathf.Clamp01((sub + 0.5f * size) / size);
                    float stockWet = Mathf.Clamp01((-alt + 0.5f * size) / size);
                    // The wave clock is accelerated. Buoyancy still uses the body's actual gravity.
                    float lift = (wet - stockWet) * (gee / WaveSpeedUp) * 1.6f * Mathf.Clamp((float)p.buoyancy, 0.3f, 2f);
                    acc += pUp * lift;
                    p.rb.AddForce(acc * open, ForceMode.Acceleration);
                }
            }
        }
    }
}
