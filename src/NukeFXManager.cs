using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// One per flight scene. Draws the screen flash / warm tint overlay and drives camera shake
    /// for all active detonations.
    /// </summary>
    [DefaultExecutionOrder(32000)]
    internal class NukeFXManager : MonoBehaviour
    {
        static NukeFXManager instance;

        public static NukeFXManager Instance
        {
            get
            {
                if (instance == null) instance = new GameObject("BDNukes_Manager").AddComponent<NukeFXManager>();
                return instance;
            }
        }

        /// <summary>The manager if one exists, without creating it (safe during scene teardown).</summary>
        public static NukeFXManager Existing => instance;

        readonly List<NukeCinematic> active = new List<NukeCinematic>();

        struct Shake { public float amplitude, duration, start; }
        readonly List<Shake> shakes = new List<Shake>();
        // the shake is applied to each flight camera only while it renders (onPreCull -> onPostRender) and its
        // exact rotation put back afterwards: the camera controller never sees it, so nothing can accumulate
        Quaternion shake = Quaternion.identity;
        readonly Dictionary<Camera, Quaternion> savedRotation = new Dictionary<Camera, Quaternion>();
        float noiseSeed;
        Texture2D white;

        float lastBlastSound = -1000f;

        // ---- adaptive performance: a runtime quality level for the volumetric cloud ----
        // Each level first trims raymarch steps, then coarsens the resolution divisor. The level drops when the
        // smoothed (unscaled) frame time stays over the target for a second while a cloud is drawn, and rises
        // again after a few seconds of clear headroom. A drop soon after a rise doubles the wait before the next
        // rise (up to 30 s), so a scene sitting right at the target settles instead of flip-flopping.
        static readonly float[] LevelSteps = { 1f, 0.8f, 0.65f, 0.5f, 0.5f, 0.5f };
        static readonly int[] LevelDivisor = { 0, 0, 0, 0, 1, 2 };
        const float DropAfter = 1f, RaiseAfter = 4f, MaxRaiseWait = 30f, ResetAfter = 10f;
        static int adaptLevel;
        static float smoothedFrame = 1f / 60f;
        float overTime, underTime, idleTime, raiseWait = RaiseAfter, lastRaise = -1000f;

        /// <summary>Multiplier on the per-cloud raymarch step count from adaptive performance (1 = none).</summary>
        public static float StepScale => LevelSteps[adaptLevel];

        /// <summary>Added to the configured resolution divisor by adaptive performance (0 = none).</summary>
        public static int ExtraDivisor => LevelDivisor[adaptLevel];

        /// <summary>The smoothed, unscaled frame rate the adaptive quality is watching.</summary>
        public static float SmoothedFPS => 1f / Mathf.Max(1e-4f, smoothedFrame);

        /// <summary>A one-line readout of the runtime quality scale for the settings window.</summary>
        public static string AdaptiveStatus()
        {
            var s = NukeSettings.Current;
            if (!s.adaptivePerformance) return "Adaptive quality: off";
            int div = Mathf.Clamp(s.volumetricResolution + ExtraDivisor, 1, 3);
            return $"Adaptive quality: steps x{StepScale:0.00}, resolution {(div == 1 ? "full" : "1/" + div)} ({SmoothedFPS:0} fps)";
        }

        /// <summary>Highest level that still changes something: no point raising the divisor past a third.</summary>
        static int MaxLevel()
        {
            int baseDiv = Mathf.Clamp(NukeSettings.Current.volumetricResolution, 1, 3);
            int max = LevelSteps.Length - 1;
            while (max > 0 && LevelDivisor[max] > 0 && baseDiv + LevelDivisor[max - 1] >= 3) max--;
            return max;
        }

        void UpdateAdaptive(bool cloudDrawn)
        {
            // clamp hitches (scene loads, the pause menu) so one long frame can't drag the average for seconds
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.25f);
            smoothedFrame += (dt - smoothedFrame) * (1f - Mathf.Exp(-dt / 0.3f));
            var s = NukeSettings.Current;
            if (!s.adaptivePerformance || !s.volumetricClouds)
            {
                adaptLevel = 0;
                overTime = underTime = idleTime = 0f;
                return;
            }
            float now = Time.unscaledTime;
            if (!cloudDrawn)
            {
                // nothing to measure: hold the level for a while, then start the next cloud fresh
                overTime = underTime = 0f;
                idleTime += dt;
                if (idleTime > ResetAfter) { adaptLevel = 0; raiseWait = RaiseAfter; }
                return;
            }
            idleTime = 0f;
            adaptLevel = Mathf.Min(adaptLevel, MaxLevel());
            float target = 1f / s.targetFrameRate;
            // dead band between 80 % and 105 % of the target frame time: nothing moves inside it
            if (smoothedFrame > target * 1.05f) { overTime += dt; underTime = 0f; }
            else if (smoothedFrame < target * 0.8f) { underTime += dt; overTime = 0f; }
            else { overTime = 0f; underTime = 0f; }

            if (overTime >= DropAfter && adaptLevel < MaxLevel())
            {
                adaptLevel++;
                overTime = 0f;
                // dropping straight back after a rise: that rise was too eager, wait longer next time
                if (now - lastRaise < raiseWait + DropAfter + 1f) raiseWait = Mathf.Min(raiseWait * 2f, MaxRaiseWait);
            }
            else if (underTime >= raiseWait && adaptLevel > 0)
            {
                adaptLevel--;
                underTime = 0f;
                lastRaise = now;
            }
            else if (underTime >= MaxRaiseWait)
            {
                // a long stable stretch at full quality: forgive earlier oscillation
                raiseWait = Mathf.Max(RaiseAfter, raiseWait * 0.5f);
                underTime = 0f;
            }
        }
        // --- photo mode: an effects clock that can run slow or stop while the game keeps going ---
        enum PhotoMode { Normal, Slow, Frozen }
        static PhotoMode photoMode = PhotoMode.Normal;

        /// <summary>
        /// Effects clock (seconds). Advances with game time scaled by FxRate, so detonation ages measured
        /// against it slow down or freeze in photo mode. Use it instead of Time.time for effect ages only.
        /// </summary>
        public static double FxTime { get; private set; }

        /// <summary>Effects speed: 1 normally, photoModeSlowRate in slow motion, 0 when frozen.</summary>
        public static float FxRate =>
            photoMode == PhotoMode.Frozen ? 0f :
            photoMode == PhotoMode.Slow ? NukeSettings.Current.photoModeSlowRate : CinematicRate;

        /// <summary>Set by the cinematic camera: a slow-motion start to a framed blast, easing back to 1.</summary>
        public static float CinematicRate = 1f;

        public void Register(NukeCinematic c) { if (!active.Contains(c)) active.Add(c); }

        /// <summary>The live burst whose young cloud a new one at pos goes off inside (a MIRV, a salvo), or null.</summary>
        public NukeCinematic MergeLeader(CelestialBody body, Vector3 pos, float W)
        {
            for (int i = 0; i < active.Count; i++)
                if (active[i] != null && active[i].CanLead(body, pos, W)) return active[i];
            return null;
        }
        public void Unregister(NukeCinematic c) { active.Remove(c); }

        /// <summary>
        /// Particle-count scale for a new detonation: with N detonations alive (including the new one),
        /// each new one gets N^-lodStrength of the particles (1/sqrt(N) on High) so a salvo or MIRV stays playable.
        /// </summary>
        public static float LODScale()
        {
            var s = NukeSettings.Current;
            if (!s.burstLOD || instance == null) return 1f;
            int n = 1;
            for (int i = 0; i < instance.active.Count; i++) if (instance.active[i] != null) n++;
            return Mathf.Clamp(Mathf.Pow(n, -s.lodStrength), s.minLODScale, 1f);
        }

        /// <summary>A cloud (live, or restored after a scene change) drawn in this scene for a burst at world position pos.</summary>
        public static bool HasCloudNear(CelestialBody body, Vector3d pos, double within)
        {
            if (instance == null) return false;
            for (int i = 0; i < instance.active.Count; i++)
            {
                var c = instance.active[i];
                if (c != null && c.Body == body && (c.BurstWorldPos - pos).sqrMagnitude < within * within) return true;
            }
            return false;
        }

        /// <summary>Number of detonations still drawing their cloud.</summary>
        public int ActiveCount => active.Count;

        /// <summary>
        /// The scene's prevailing wind heading (degrees from north), picked once per flight scene so every cloud,
        /// plume and smoke column in a salvo drifts the same way. Each detonation adds its own small veer.
        /// </summary>
        public float WindHeading { get; private set; }

        /// <summary>
        /// Claims the crack/rumble for a shock arriving now. Returns false if another detonation's
        /// started within soundMergeWindow, so a salvo doesn't stack dozens of identical cracks.
        /// </summary>
        public bool TryClaimBlastSound()
        {
            if (Time.time - lastBlastSound < NukeSettings.Current.soundMergeWindow) return false;
            lastBlastSound = Time.time;
            return true;
        }

        struct Quake { public float amplitude, duration, start; }
        readonly List<Quake> quakes = new List<Quake>();
        Vector3 shakePos;
        readonly Dictionary<Camera, Vector3> savedPosition = new Dictionary<Camera, Vector3>();

        /// <summary>
        /// A real earthquake: a sharp, high-frequency P-wave jolt, then the S-wave arriving about 1.6 s later as a heavy rolling
        /// sway that builds over a second or so, then a long, slow surface-wave tail. Shakes the camera in position as well as angle.
        /// </summary>
        public void AddQuake(float amplitude, float seconds)
        {
            if (amplitude <= 0.01f || seconds <= 0f) return;
            quakes.Add(new Quake { amplitude = Mathf.Min(1.5f, amplitude), duration = Mathf.Max(4f, seconds), start = Time.time });
        }

        public void AddShake(float amplitude, float duration)
        {
            if (amplitude <= 0.001f || duration <= 0f) return;
            shakes.Add(new Shake { amplitude = amplitude, duration = duration, start = Time.time });
        }

        void Awake()
        {
            photoMode = PhotoMode.Normal; // a new flight scene never starts frozen
            lastUT = -1d;
            noiseSeed = Random.value * 100f;
            WindHeading = Random.Range(0f, 360f);
            white = Texture2D.whiteTexture;
        }

        void OnEnable()
        {
            Camera.onPreCull += ShakeCamera;
            Camera.onPreCull += DrawFronts;
            Camera.onPostRender += UnshakeCamera;
        }

        void OnDisable()
        {
            Camera.onPreCull -= ShakeCamera;
            Camera.onPreCull -= DrawFronts;
            Camera.onPostRender -= UnshakeCamera;
            RestoreAllCameras();
        }

        void OnDestroy()
        {
            RestoreAllCameras();
            NukeCloudClearing.RestoreAll();
            NukeVolumetric.ReleaseCompositor();
            adaptLevel = 0;
            if (instance == this) instance = null;
        }

        static bool IsShakeable(Camera cam)
        {
            if (cam == null || FlightCamera.fetch == null) return false;
            var cams = FlightCamera.fetch.cameras;
            if (cams != null) for (int i = 0; i < cams.Length; i++) if (cams[i] == cam) return true;
            return ScaledCamera.Instance != null && ScaledCamera.Instance.cam == cam;
        }

        void DrawFronts(Camera cam)
        {
            if (active.Count == 0 || !NukeSurfaceFront.FlightView(cam)) return;
            for (int i = 0; i < active.Count; i++)
            {
                var burst = active[i];
                if (burst == null) continue;
                burst.DrawShockFoot(cam);
                if (cam == FlightCamera.fetch.mainCamera) burst.CheckArrival(cam);
            }
        }

        void ShakeCamera(Camera cam)
        {
            if ((shake == Quaternion.identity && shakePos == Vector3.zero) || savedRotation.ContainsKey(cam) || !IsShakeable(cam)) return;
            var tr = cam.transform;
            savedRotation[cam] = tr.rotation;
            tr.rotation = tr.rotation * shake;
            if (shakePos != Vector3.zero && (ScaledCamera.Instance == null || ScaledCamera.Instance.cam != cam))
            {
                savedPosition[cam] = tr.position;
                tr.position += tr.right * shakePos.x + tr.up * shakePos.y + tr.forward * shakePos.z;
            }
        }

        void UnshakeCamera(Camera cam)
        {
            if (cam == null || !savedRotation.TryGetValue(cam, out var rot)) return;
            cam.transform.rotation = rot;
            savedRotation.Remove(cam);
            if (savedPosition.TryGetValue(cam, out var pos)) { cam.transform.position = pos; savedPosition.Remove(cam); }
        }

        void RestoreAllCameras()
        {
            foreach (var kv in savedRotation) if (kv.Key != null) kv.Key.transform.rotation = kv.Value;
            savedRotation.Clear();
            foreach (var kv in savedPosition) if (kv.Key != null) kv.Key.transform.position = kv.Value;
            savedPosition.Clear();
            shakePos = Vector3.zero;
            shake = Quaternion.identity;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F7) && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
                CyclePhotoMode();
            FxTime += GameDeltaTime() * FxRate;
            veil *= Mathf.Exp(-Time.unscaledDeltaTime / 1.8f);
        }

        // the shock front reaching the camera kicks up a wave of dust: a brown veil that clears over a couple of seconds
        static float veil;
        static Color veilCol = new Color(0.55f, 0.46f, 0.36f);
        public static void AddDustVeil(float strength, Color col)
        {
            veil = Mathf.Min(0.6f, Mathf.Max(veil, strength));
            veilCol = col;
        }

        static double lastUT = -1d;

        /// <summary>How much faster than Unity's own clock the game is running (on-rails warp); 1 otherwise.</summary>
        public static float WarpFactor { get; private set; } = 1f;

        /// <summary>Speed for Unity particle systems tied to the effects clock: photo mode and on-rails warp.</summary>
        public static float ParticleRate => FxRate * Mathf.Min(WarpFactor, 100f);

        /// <summary>
        /// Game seconds since last frame, following time warp of both kinds: physics warp scales Time.deltaTime,
        /// but on-rails warp doesn't, so use the universal-time step instead. Clamped so a jump (load, warp-to)
        /// can't skip a whole cloud in one frame by accident; long warps still age clouds out quickly.
        /// </summary>
        static float GameDeltaTime()
        {
            float dt = Time.deltaTime;
            if (Planetarium.fetch != null)
            {
                double ut = Planetarium.GetUniversalTime();
                if (lastUT >= 0d && ut >= lastUT)
                {
                    double d = ut - lastUT;
                    if (TimeWarp.fetch != null && TimeWarp.CurrentRate > 1f && d > dt) dt = (float)System.Math.Min(d, 600d);
                }
                lastUT = ut;
            }
            WarpFactor = Time.deltaTime > 1e-5f ? Mathf.Clamp(dt / Time.deltaTime, 1f, 100000f) : 1f;
            return dt;
        }

        static void CyclePhotoMode()
        {
            photoMode = photoMode == PhotoMode.Normal ? PhotoMode.Slow
                : photoMode == PhotoMode.Slow ? PhotoMode.Frozen : PhotoMode.Normal;
            string msg = photoMode == PhotoMode.Slow ? "BDNukes photo mode: slow motion"
                : photoMode == PhotoMode.Frozen ? "BDNukes photo mode: frozen"
                : "BDNukes photo mode: off";
            ScreenMessages.PostScreenMessage(msg, 2f, ScreenMessageStyle.UPPER_CENTER);
        }

        void LateUpdate()
        {
            long pf = NukePerf.Begin();
            NukeCloudClearing.Update();
            NukePerf.End("Mgr.CloudClearing", pf); pf = NukePerf.Begin();
            UpdateAdaptive(NukeVolumetric.QueuedClouds > 0);
            if (!NukePerf.SkipCompositor) NukeVolumetric.UpdateCompositor();
            else NukeVolumetric.DiscardQueued();
            NukePerf.End("Mgr.Compositor", pf); pf = NukePerf.Begin();
            NukeLightBudget.Apply();   // after every effect has set its lights this frame
            NukePerf.End("Mgr.LightBudget", pf);
            float amp = 0f;
            for (int i = shakes.Count - 1; i >= 0; i--)
            {
                float age = (Time.time - shakes[i].start) / shakes[i].duration;
                if (age >= 1f) { shakes.RemoveAt(i); continue; }
                float k = 1f - age;
                amp += shakes[i].amplitude * k * k;
            }
            amp = Mathf.Min(amp, 1.5f) * NukeSettings.Current.cameraShake;
            Vector3 qEuler = Vector3.zero, qPos = Vector3.zero;
            bool quaking = false;
            for (int i = quakes.Count - 1; i >= 0; i--)
            {
                var q = quakes[i];
                float tq = Time.time - q.start;
                if (tq > q.duration + 3f) { quakes.RemoveAt(i); continue; }
                quaking = true;
                float p = tq < 1.5f ? Mathf.Sin(Mathf.PI * tq / 1.5f) * 0.35f : 0f;                          // P wave
                float u = tq - 1.6f;
                float rise = Mathf.SmoothStep(0f, 1f, u / 1.3f);
                float s = u > 0f ? rise * Mathf.Exp(-Mathf.Max(0f, u - 1.5f) / (q.duration / 3.2f)) : 0f;     // S wave
                float tail = tq > 2.5f ? 0.45f * Mathf.Exp(-(tq - 2.5f) / (q.duration / 2f)) * Mathf.Clamp01((tq - 2.5f) / 1.5f) : 0f;   // surface waves
                float a = q.amplitude * NukeSettings.Current.cameraShake;
                float hf = Mathf.Sin(tq * 98f) * p + Mathf.Sin(tq * 61f + 1.3f) * s * 0.35f;                // sharp
                float roll = Mathf.Sin(tq * 19f + 0.4f) * s * 0.6f + Mathf.Sin(tq * 7.3f) * s * 0.5f;       // heavy
                float wallow = Mathf.Sin(tq * 5.4f + 2f) * tail;
                qEuler += new Vector3(hf * 1.2f + wallow * 1.4f, roll * 1.6f, (roll * 0.8f + wallow) * 2.2f) * (a * 1.8f);
                qPos += new Vector3(roll * 0.55f + wallow * 0.5f, hf * 0.45f + wallow * 0.3f, roll * 0.2f) * (a * 0.55f);
            }
            shakePos = qPos;
            if ((amp < 0.002f && !quaking) || FlightCamera.fetch == null)
            {
                shake = Quaternion.identity;
                shakePos = Vector3.zero;
                return;
            }

            float t = Time.time * 22f;
            float deg = amp * 2.5f;
            var euler = new Vector3(
                (Mathf.PerlinNoise(t, noiseSeed) - 0.5f) * 2f * deg,
                (Mathf.PerlinNoise(noiseSeed, t) - 0.5f) * 2f * deg,
                (Mathf.PerlinNoise(t * 0.7f, noiseSeed + 7f) - 0.5f) * deg);
            shake = Quaternion.Euler(euler + qEuler);
        }

        Texture2D skyGrad;
        // opaque at the top of the screen, fading out toward the horizon so the ground keeps its colour
        static Texture2D MakeSkyGradient()
        {
            const int n = 64;
            var t = new Texture2D(1, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < n; y++)
            {
                float v = 1f - (float)y / (n - 1);   // texture row 0 is the bottom of the screen
                float a = Mathf.Clamp01((v - 0.12f) / 0.55f);
                t.SetPixel(0, y, new Color(1f, 1f, 1f, a * a * (3f - 2f * a)));
            }
            t.Apply();
            return t;
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || active.Count == 0) return;
            // Overlapping flashes combine like stacked translucent layers (1 - product of (1 - f)), and the
            // total is capped so a salvo can't white the screen out for seconds on end.
            float clear = 1f, tint = 0f, skyRed = 0f;
            float extreme = 0f, ashFade = 1f;
            for (int i = 0; i < active.Count; i++)
            {
                if (active[i] == null) continue;
                active[i].GetScreenContribution(out float f, out float w);
                float k = active[i].ExtremeWeight;
                extreme = Mathf.Max(extreme, k);
                if (k > 0f) ashFade = Mathf.Min(ashFade, NukeExtreme.Aftermath(k, active[i].Age));
                clear *= 1f - Mathf.Clamp01(f);
                tint = Mathf.Max(tint, w);
                skyRed = Mathf.Max(skyRed, active[i].lastSkyRed);
            }
            var s = NukeSettings.Current;
            // The configured ceiling applies even when looking directly into the flash.
            float flash = Mathf.Min(Mathf.Clamp01((1f - clear) * s.screenFlash), s.maxScreenFlash);
            skyRed = Mathf.Clamp01(skyRed * s.screenTint);
            tint = Mathf.Clamp01(tint * s.screenTint);
            // Ash is a property of the low sky. Feeding it into the transient
            // impact veil every frame kept that full-screen layer alive indefinitely.
            float ash = 0f;
            var vessel = FlightGlobals.ActiveVessel;
            if (extreme <= 0f && vessel != null)
            {
                float lowAsh = NukeWorldConsequences.AshSky(s, vessel.mainBody, (float)vessel.altitude);
                if (lowAsh > .001f) AddDustVeil(lowAsh, new Color(.30f, .26f, .23f));
            }
            else if (extreme > 0f && !MapView.MapIsEnabled && FlightCamera.fetch != null)
            {
                var cam = FlightCamera.fetch.mainCamera;
                var body = FlightGlobals.currentMainBody;
                if (cam != null && body != null)
                    ash = NukeWorldConsequences.AshSky(s, body, (float)body.GetAltitude(cam.transform.position))
                        * ashFade * (1f - .7f * extreme);
            }
            float dust = veil * (1f - extreme);
            if (flash < 0.003f && tint < 0.003f && dust < 0.003f && skyRed < 0.003f && ash < .003f) return;

            GUI.depth = 1000;
            var rect = new Rect(0, 0, Screen.width, Screen.height);
            var old = GUI.color;
            if (ash > .003f)
            {
                if (skyGrad == null) skyGrad = MakeSkyGradient();
                GUI.color = new Color(.30f, .26f, .23f, ash);
                GUI.DrawTexture(rect, skyGrad);
            }
            if (dust > 0.003f)
            {
                GUI.color = new Color(veilCol.r, veilCol.g, veilCol.b, dust);
                GUI.DrawTexture(rect, white);
            }
            if (skyRed > 0.003f)
            {
                if (skyGrad == null) skyGrad = MakeSkyGradient();
                GUI.color = new Color(0.9f, 0.14f, 0.06f, skyRed);
                GUI.DrawTexture(rect, skyGrad);
            }
            if (tint > 0.003f)
            {
                GUI.color = new Color(1f, 0.52f, 0.18f, tint);
                GUI.DrawTexture(rect, white);
            }
            if (flash > 0.003f)
            {
                GUI.color = new Color(1f, 0.98f, 0.94f, flash);
                GUI.DrawTexture(rect, white);
            }
            GUI.color = old;
        }
    }
}
