using UnityEngine;

namespace BDNukes
{
    /// <summary>What the cinematic camera needs to know about a running detonation.</summary>
    internal partial class NukeCinematic
    {
        internal CelestialBody Body => body;

        /// <summary>Seconds since the flash (negative during a fuze delay).</summary>
        internal float Age => (float)(NukeFXManager.FxTime - spawnTime - delay);

        internal float Life => life;
        internal float RiseTime => riseTime;
        internal float FireballRadius => R;
        internal bool OverWater => waterFx;

        /// <summary>The burst point now (safe across floating-origin shifts: worked out from lat/lon/alt).</summary>
        internal Vector3 BurstWorld => body.GetWorldSurfacePosition(lat, lon, alt);

        /// <summary>
        /// How big the whole thing gets (m): the larger of the final cap radius and half the final cloud height for
        /// a mushroom, the risen fireball for high-altitude bursts, the water column at sea, the debris shell in vacuum.
        /// </summary>
        internal float CameraFrameSize
        {
            get
            {
                float size = 3f * R;
                if (airFx) size = Mathf.Max(size, capRadius, 0.5f * (hb + riseDelta + 0.5f * capRadius));
                if (hiFx) size = Mathf.Max(size, 2.5f * Rh);
                if (waterFx) size = Mathf.Max(size, 0.5f * colH, 2.5f * colR);
                if (vacFx) size = Mathf.Max(size, 0.4f * ShellRadius(0.5f * lifeVac));
                return size;
            }
        }

        /// <summary>
        /// Where to aim: roughly the centre of mass of what's visible. For a mushroom it follows the rising cap
        /// (pulled down toward the ground by the stem when there is one), drifting with the wind.
        /// </summary>
        internal Vector3 CameraFocus()
        {
            Vector3 basePos = BurstWorld;
            float tt = Mathf.Max(0f, Age);
            Vector3 up = (basePos - (Vector3)body.position).normalized;
            float h;
            Vector3 drift = Vector3.zero;
            if (airFx)
            {
                float capH = CapHeight(tt);
                h = stemFx ? Mathf.Lerp(groundY, capH, 0.72f) : capH;
                drift = transform.rotation * capDrift;
            }
            else if (hiFx) h = HiRise(tt);
            else if (underwater) h = groundY + 0.4f * ColTop(tt);
            else h = 0f;
            return basePos + up * h + drift;
        }
    }

    /// <summary>
    /// Optional automatic camera (setting cinematicCamera, toggled with Alt+F6): when a detonation goes off within
    /// visual range of the active vessel, the flight camera's target is moved to a helper transform at the cloud's
    /// centre, pulled back to a few cloud sizes (so the whole cloud stays framed while it rises) and slowly orbited.
    /// The existing camera shake still applies (it works on the rendered camera, not the controller).
    ///
    /// Any camera input (right/middle mouse, scroll, camera keys, Escape or the hotkey) hands control back and
    /// restores the camera's previous target, mode, distance, pitch and heading. A vessel switch, map view, IVA,
    /// the cloud ending or a scene change also end it.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal class NukeCinematicCamera : MonoBehaviour
    {
        static NukeCinematicCamera instance;

        NukeCinematic target;
        GameObject pivot;
        bool active;
        float desiredDist, endTime, graceUntil;
        float startDist;            // the camera's distance now: eased from easeFrom to desiredDist, not snapped
        float easeFrom, easeT;      // where the ease began, and how long it has run
        const float DistEaseTime = 2.5f;

        // the camera as it was
        FlightCamera.Modes savedMode;
        FlightCamera.TargetMode savedTargetMode;
        Transform savedTarget;
        Vessel savedVessel;
        Part savedPart;
        float savedDist, savedPitch, savedHdg, savedMaxDist, slowStart;

        public static bool Active => instance != null && instance.active;

        /// <summary>Called by every new detonation (and replay) once it's set up.</summary>
        public static void OnDetonation(NukeCinematic c)
        {
            if (instance == null) return;
            try { instance.Consider(c); }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BDNukes]: Cinematic camera couldn't start: " + e.Message);
                instance.End(true);
            }
        }

        void Awake()
        {
            instance = this;
            GameEvents.onVesselChange.Add(OnVesselChange);
            GameEvents.onVesselWillDestroy.Add(OnVesselWillDestroy);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoad);
        }

        void OnDestroy()
        {
            GameEvents.onVesselChange.Remove(OnVesselChange);
            GameEvents.onVesselWillDestroy.Remove(OnVesselWillDestroy);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoad);
            End(true);
            if (instance == this) instance = null;
        }

        // A vessel that is being destroyed (the aircraft the blast just killed) must never be handed the camera: the game drops it on the
        // next frames and the view was left hanging on a transform that vanished (it flew off into space).
        readonly System.Collections.Generic.HashSet<Vessel> dying = new System.Collections.Generic.HashSet<Vessel>();
        bool Alive(Vessel v) => v != null && !dying.Contains(v);
        void OnVesselWillDestroy(Vessel v) { if (v != null) dying.Add(v); }

        void OnVesselChange(Vessel v) { End(false); }   // the game targets the new vessel itself
        void OnSceneLoad(GameScenes s) { End(true); dying.Clear(); }

        static bool CameraIsFlight()
        {
            if (MapView.MapIsEnabled) return false;
            var cm = CameraManager.Instance;
            return cm == null || cm.currentCameraMode == CameraManager.CameraMode.Flight;
        }

        void Consider(NukeCinematic c)
        {
            var s = NukeSettings.Current;
            if (!s.cinematicCamera || active || c == null || c.Body == null) return;
            var fc = FlightCamera.fetch;
            var v = FlightGlobals.ActiveVessel;
            if (fc == null || v == null || !CameraIsFlight() || c.Body != v.mainBody) return;
            if (!s.cinematicCameraCrewed && (v.isEVA || v.GetCrewCount() > 0)) return;      // a manned vehicle keeps its own camera (#7)
            float size = c.CameraFrameSize;
            float range = Mathf.Max(s.cinematicCameraRange, 25f * size);
            if ((c.BurstWorld - v.CoM).magnitude > range) return;
            Begin(c, size, fc);
        }

        void Begin(NukeCinematic c, float size, FlightCamera fc)
        {
            var s = NukeSettings.Current;
            savedMode = fc.mode;
            savedTargetMode = fc.targetMode;
            savedTarget = fc.Target;
            savedVessel = fc.vesselTarget;
            savedPart = fc.partTarget;
            savedDist = fc.Distance;
            savedPitch = fc.camPitch;
            savedHdg = fc.camHdg;
            savedMaxDist = fc.maxDistance;

            target = c;
            slowStart = Time.unscaledTime;
            pivot = new GameObject("BDNukes_CinematicCameraPivot");
            pivot.transform.position = c.CameraFocus();
            // a safe distance that frames the whole risen cloud; never inside a few fireball radii
            desiredDist = Mathf.Max(s.cinematicCameraDistance * size, 6f * c.FireballRadius, 250f);
            fc.maxDistance = Mathf.Max(savedMaxDist, desiredDist * 1.25f);
            fc.SetTargetTransform(pivot.transform);
            fc.setModeImmediate(FlightCamera.Modes.FREE);
            // ease out from wherever the camera is instead of snapping: a hard SetDistance here is what
            // flung the view across the map when a big cloud appeared
            startDist = easeFrom = Mathf.Max(fc.Distance, fc.minDistance);
            easeT = 0f;
            active = true;
            Debug.Log("[BDNukes]: Cinematic camera on: cloud size " + size.ToString("F0") + " m, from " + startDist.ToString("F0") + " m out to " + desiredDist.ToString("F0") + " m (max " + fc.maxDistance.ToString("F0") + "), vessel " + (FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.vesselName : "none"));
            graceUntil = Time.unscaledTime + 0.4f;
            // follow the rise and a while after; never longer than the cloud
            endTime = Time.unscaledTime + Mathf.Max(0f, -c.Age) + Mathf.Min(c.Life, c.RiseTime * 1.3f + 45f);
            ScreenMessages.PostScreenMessage("BDNukes cinematic camera (move the camera or press Esc to take over)", 3f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>Hands the camera back. restoreTarget = false when the game is retargeting it anyway (vessel switch).</summary>
        void End(bool restoreTarget)
        {
            if (!active) return;
            active = false;
            Debug.Log("[BDNukes]: Cinematic camera off (restore target " + restoreTarget + "), active vessel " + (FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.vesselName : "none") + ", distance " + (FlightCamera.fetch != null ? FlightCamera.fetch.Distance.ToString("F0") : "?") + " m, saved " + savedDist.ToString("F0") + " m");
            NukeFXManager.CinematicRate = 1f;
            var fc = FlightCamera.fetch;
            if (fc != null)
            {
                try
                {
                    fc.maxDistance = savedMaxDist;
                    if (restoreTarget)
                    {
                        var av = Alive(FlightGlobals.ActiveVessel) ? FlightGlobals.ActiveVessel : null;
                        if (savedTargetMode == FlightCamera.TargetMode.Part && savedPart != null && savedPart.vessel == av) fc.SetTargetPart(savedPart);
                        else if (savedTargetMode == FlightCamera.TargetMode.Vessel && savedVessel != null && savedVessel == av) fc.SetTargetVessel(savedVessel);
                        else if (savedTargetMode == FlightCamera.TargetMode.Transform && savedTarget != null) fc.SetTargetTransform(savedTarget);
                        else if (av != null) fc.SetTargetVessel(av);
                        else keepPivot = true;   // no active vessel right now (the one we were filming died): keep the pivot alive
                        fc.SetDistance(Mathf.Clamp(savedDist, fc.minDistance, fc.maxDistance));
                        fc.camPitch = savedPitch;
                        fc.camHdg = savedHdg;
                    }
                    else if (fc.Target == (pivot != null ? pivot.transform : null))
                    {
                        // nothing retargeted it: don't leave the camera on a transform that's about to go
                        var av = Alive(FlightGlobals.ActiveVessel) ? FlightGlobals.ActiveVessel : null;
                        if (av != null) fc.SetTargetVessel(av);
                        else keepPivot = true;   // the active vessel is gone (it died in the blast): hold the view until the game picks one
                    }
                    if (!restoreTarget)
                    {
                        // the framing distance of a big cloud is tens of km: never leave it on whatever vessel comes next
                        fc.SetDistance(Mathf.Clamp(savedDist, fc.minDistance, fc.maxDistance));
                        fc.camPitch = savedPitch;
                    }
                    // the orbit runs in free mode: hand back the player's camera mode either way (also when the
                    // vessel it was following has died and the camera fell back to the active one)
                    fc.setModeImmediate(savedMode);
                }
                catch (System.Exception e) { Debug.LogWarning("[BDNukes]: Cinematic camera couldn't restore the camera: " + e.Message); }
            }
            target = null;
            if (keepPivot && pivot != null && fc != null && fc.Target == pivot.transform)
            {
                // the camera still hangs on this transform and there is no vessel to hand it to yet: destroying it would
                // leave the view on nothing (it flew off into the distance). Held until a vessel exists.
                orphanPivot = pivot;
                orphanBody = target != null ? target.Body : FlightGlobals.currentMainBody;
                if (orphanBody != null) { orphanLat = orphanBody.GetLatitude(pivot.transform.position); orphanLon = orphanBody.GetLongitude(pivot.transform.position); orphanAlt = orphanBody.GetAltitude(pivot.transform.position); }
                pivot = null;
                keepPivot = false;
                return;
            }
            keepPivot = false;
            if (pivot != null) Destroy(pivot);
            pivot = null;
        }

        GameObject orphanPivot;
        CelestialBody orphanBody;
        double orphanLat, orphanLon, orphanAlt;
        bool keepPivot;

        /// <summary>Gives a held pivot's camera to the active vessel as soon as there is one.</summary>
        void ReleaseOrphan()
        {
            if (orphanPivot == null) return;
            var fc = FlightCamera.fetch;
            var av = FlightGlobals.ActiveVessel;
            if (fc == null) { Destroy(orphanPivot); orphanPivot = null; return; }
            if (fc.Target != orphanPivot.transform) { Destroy(orphanPivot); orphanPivot = null; return; }   // someone else already took it
            // keep the held view where it was on the planet: the floating origin moves when the game picks a new vessel, and a plain
            // world position would then point somewhere far away
            if (orphanBody != null) orphanPivot.transform.position = (Vector3)orphanBody.GetWorldSurfacePosition(orphanLat, orphanLon, orphanAlt);
            if (!Alive(av)) return;
            try
            {
                fc.SetTargetVessel(av);
                fc.maxDistance = savedMaxDist > 0f ? savedMaxDist : fc.maxDistance;
                fc.SetDistance(Mathf.Clamp(savedDist, fc.minDistance, fc.maxDistance));
                fc.camPitch = savedPitch;
                fc.setModeImmediate(savedMode);
            }
            catch (System.Exception e) { Debug.LogWarning("[BDNukes]: Cinematic camera couldn't hand the view to the new vessel: " + e.Message); }
            Destroy(orphanPivot);
            orphanPivot = null;
        }

        bool PlayerTookControl()
        {
            if (Time.unscaledTime < graceUntil) return false;
            if (Input.GetKeyDown(KeyCode.Escape)) return true;
            if (Input.GetMouseButton(1) || Input.GetMouseButton(2)) return true;
            if (Mathf.Abs(Input.GetAxis("Mouse ScrollWheel")) > 1e-4f) return true;
            return GameSettings.CAMERA_ORBIT_UP.GetKey() || GameSettings.CAMERA_ORBIT_DOWN.GetKey()
                || GameSettings.CAMERA_ORBIT_LEFT.GetKey() || GameSettings.CAMERA_ORBIT_RIGHT.GetKey()
                || GameSettings.ZOOM_IN.GetKey() || GameSettings.ZOOM_OUT.GetKey()
                || GameSettings.CAMERA_MODE.GetKeyDown() || GameSettings.CAMERA_RESET.GetKeyDown();
        }

        void Update()
        {
            var s = NukeSettings.Current;
            if (NukeSettings.AltKeyDown(s.cinematicCameraKey))
            {
                if (active) End(true);
                else
                {
                    s.cinematicCamera = !s.cinematicCamera;
                    ScreenMessages.PostScreenMessage("BDNukes cinematic camera: " + (s.cinematicCamera ? "on" : "off"), 2f, ScreenMessageStyle.UPPER_CENTER);
                }
                return;
            }
            ReleaseOrphan();
            if (!active) return;

            var fc = FlightCamera.fetch;
            if (target == null || target.Body == null || fc == null || pivot == null || !Alive(FlightGlobals.ActiveVessel)
                || !CameraIsFlight() || Time.unscaledTime > endTime || !s.cinematicCamera)
            {
                End(true);
                return;
            }
            if (PlayerTookControl())
            {
                End(true);
                return;
            }
            if (fc.targetMode != FlightCamera.TargetMode.Transform || (fc.Target != null && fc.Target != pivot.transform))
            {
                // something else (another mod, a part focus) took the camera: let it have it
                End(false);
                return;
            }

            pivot.transform.position = target.CameraFocus();
            {
                var sm = NukeSettings.Current;
                float su = Mathf.Clamp01((Time.unscaledTime - slowStart) / sm.cinematicSlowMoTime);
                NukeFXManager.CinematicRate = sm.cinematicSlowMo ? Mathf.Lerp(sm.cinematicSlowMoRate, 1f, su * su * (3f - 2f * su)) : 1f;
            }
            // ease the distance out to the framing distance over a couple of seconds
            // (smoothstep in log distance: it starts and ends gently however far there is to go, so the view never lurches)
            easeT += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(easeT / DistEaseTime), k = u * u * (3f - 2f * u);
            startDist = Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(1f, easeFrom)), Mathf.Log(Mathf.Max(1f, desiredDist)), k));
            fc.SetDistance(startDist);
            fc.camHdg += Time.unscaledDeltaTime * 2f * Mathf.PI / Mathf.Max(20f, s.cinematicCameraOrbitPeriod);
            // ease to a low, slightly raised view of the cloud
            // a low start, drifting up as the cloud climbs; over the sea a higher view so the surface and the wave front show
            float pitchGoal = (target.OverWater ? 0.3f : 0.12f) + 0.1f * Mathf.Clamp01(Mathf.Max(0f, target.Age) / 90f);
            fc.camPitch = Mathf.Lerp(fc.camPitch, Mathf.Clamp(pitchGoal, fc.minPitch, fc.maxPitch), 1f - Mathf.Exp(-Time.unscaledDeltaTime));
        }
    }
}
