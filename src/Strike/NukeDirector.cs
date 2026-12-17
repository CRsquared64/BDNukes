using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// Director mode (setting directorMode): when a railgun on the active vessel fires, the shot is filmed automatically.
    ///   full:  the station on its lit side while the capacitors charge, over the barrel as the beam leaves, a fly-along behind
    ///          the beam head in map view when the target is far (a moon), then back at the station for a long-lens view of the
    ///          target as it dies;
    ///   quick: over the barrel, then the long-lens view of the target.
    /// Every cut is placed from the camera's own pre-cull (so nothing lags), time warp is left alone, and any camera input
    /// (right or middle mouse, scroll, Escape), a vessel switch or a scene change gives the camera straight back. A crewed
    /// vessel is only filmed when "include crewed vessels" is on.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal class NukeDirector : MonoBehaviour
    {
        enum Phase { Idle, Charge, Leave, Fly, Target }

        static NukeDirector instance;
        public static bool Active => instance != null && instance.phase != Phase.Idle;

        Phase phase = Phase.Idle;
        float phaseStart, flyDuration;
        Vessel station;
        ModuleNukeRailgun gun;
        float arrivedAt = -1f;
        Transform muzzle;
        StrikeTarget target;
        double distance;
        bool full, enteredMap, wasMap;
        float stationR = 12f;
        int rig;                                   // which side the lens sits on (alternates between shots)
        float savedFov = 60f, savedScaledFov = 60f;
        int savedMask = -1;
        readonly Dictionary<Vessel, OrbitRendererBase.DrawIcons> savedVesselIcons = new Dictionary<Vessel, OrbitRendererBase.DrawIcons>();
        readonly Dictionary<Vessel, OrbitRenderer.DrawMode> savedVesselModes = new Dictionary<Vessel, OrbitRenderer.DrawMode>();
        float savedDistance; int poseFrame = -1; Vector3 poseP; Quaternion poseR;
        readonly Dictionary<CelestialBody, OrbitRenderer.DrawMode> savedBodyModes = new Dictionary<CelestialBody, OrbitRenderer.DrawMode>();

        const float ChargeSeconds = 2.2f, LeaveSeconds = 3.4f, TargetSeconds = 9f, FarTargetSeconds = 15f, WatchSeconds = 6f;

        void Awake()
        {
            instance = this;
            GameEvents.onVesselChange.Add(OnVesselChange);
            GameEvents.onGameSceneLoadRequested.Add(OnScene);
            Camera.onPreCull += OnPreCull;
        }

        void OnDestroy()
        {
            Camera.onPreCull -= OnPreCull;
            GameEvents.onVesselChange.Remove(OnVesselChange);
            GameEvents.onGameSceneLoadRequested.Remove(OnScene);
            End();
            if (instance == this) instance = null;
        }

        void OnVesselChange(Vessel v) { if (phase != Phase.Idle && v != station) End(); }
        void OnScene(GameScenes s) { End(); }

        /// <summary>The railgun has begun its charge. Called by ModuleNukeRailgun.Launch.</summary>
        public static void OnShot(ModuleNukeRailgun gun, StrikeTarget t, double beamDistance)
        {
            if (instance == null) return;
            try { instance.Begin(gun, t, beamDistance); }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Director couldn't start: " + e.Message); instance.End(); }
        }

        void Begin(ModuleNukeRailgun gun, StrikeTarget t, double beamDistance)
        {
            var s = NukeSettings.Current;
            if (!s.directorMode || !s.enabled) return;
            var v = gun.vessel;
            if (v == null || v != FlightGlobals.ActiveVessel) return;
            if (!s.cinematicCameraCrewed && (v.isEVA || v.GetCrewCount() > 0)) return;
            if (t.IsSpace && NukeSpaceFx.Watching) return;   // the strike planner's Watch already owns the camera for this shot
            if (phase != Phase.Idle) End();
            station = v; this.gun = gun; arrivedAt = -1f; target = t; distance = beamDistance; full = s.directorFull;
            muzzle = string.IsNullOrEmpty(gun.muzzleTransform) ? null : gun.part.FindModelTransform(gun.muzzleTransform);
            if (muzzle == null) muzzle = gun.part.transform;
            stationR = Mathf.Clamp(v.vesselSize.magnitude * 0.5f, 4f, 60f);
            wasMap = MapView.MapIsEnabled;
            if (wasMap) { try { MapView.ExitMapView(); } catch { } }
            var fc = FlightCamera.fetch;
            if (fc == null) return;
            savedFov = fc.mainCamera.fieldOfView; savedDistance = fc.Distance;
            savedScaledFov = ScaledCamera.Instance != null ? ScaledCamera.Instance.cam.fieldOfView : savedFov;
            rig ^= 1;
            flyDuration = distance > 1e6 ? 20f : 0f;           // an upper limit: the fly-along ends when the beam lands
            Enter(full ? Phase.Charge : Phase.Leave);
            Debug.Log($"[BDNukes]: Director: filming a shot at {t.name} ({(full ? "full" : "quick")}, {distance / 1000d:0} km)");
        }

        void Enter(Phase p)
        {
            if (phase == Phase.Fly && p != Phase.Fly) LeaveMap();
            phase = p; phaseStart = Time.unscaledTime;
            if (p == Phase.Fly) EnterMap();
            if (p == Phase.Target) SetFov(TargetFov());
            if (p == Phase.Charge || p == Phase.Leave) SetFov(savedFov);
        }

        float T => Time.unscaledTime - phaseStart;

        void Update()
        {
            if (phase == Phase.Idle) return;
            if (station == null || station.state == Vessel.State.DEAD || muzzle == null) { End(); return; }
            // any camera input hands the camera back
            if (Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2) || Mathf.Abs(Input.mouseScrollDelta.y) > 0.01f || Input.GetKeyDown(KeyCode.Escape)) { End(); return; }
            switch (phase)
            {
                case Phase.Charge: if (T > ChargeSeconds) Enter(Phase.Leave); break;
                case Phase.Leave:
                    if (T > LeaveSeconds) Enter(full && flyDuration > 0f && gun != null && gun.BeamProgress01 < 0.97f ? Phase.Fly : Phase.Target);
                    break;
                case Phase.Fly:
                    if (!MapView.MapIsEnabled) { enteredMap = false; Enter(Phase.Target); break; }   // the player left the map
                    if (gun == null || gun.BeamProgress01 >= 0.999f) { if (arrivedAt < 0f) arrivedAt = Time.unscaledTime; }
                    if ((arrivedAt >= 0f && Time.unscaledTime - arrivedAt > 1.3f) || T > flyDuration) Enter(Phase.Target);
                    break;
                case Phase.Target: if (T > (distance > 1e6 ? FarTargetSeconds : TargetSeconds)) End(); break;
            }
        }

        // ------------------------------------------------------------------------------------------ camera

        void OnPreCull(Camera cam)
        {
            if (phase == Phase.Idle || station == null) return;
            var fc = FlightCamera.fetch;
            if (fc == null) return;
            try
            {
                if (phase == Phase.Fly)
                {
                    if (PlanetariumCamera.fetch != null && cam == PlanetariumCamera.Camera) { HideMapLines(); MapRig(cam); }
                    return;
                }
                bool isScaled = ScaledCamera.Instance != null && cam == ScaledCamera.Instance.cam;
                if (cam != fc.mainCamera && !isScaled) return;
                // KSP culls the scaled-space camera before the main one: both get the same pose in the same frame
                if (poseFrame != Time.frameCount) { FlightRig(out poseP, out poseR); poseFrame = Time.frameCount; }
                if (isScaled) { ScaledCamera.Instance.transform.rotation = poseR; return; }
                fc.transform.SetPositionAndRotation(poseP, poseR);
                fc.mainCamera.transform.SetPositionAndRotation(poseP, poseR);
                if (ScaledCamera.Instance != null) ScaledCamera.Instance.transform.rotation = poseR;
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Director camera failed: " + e.Message); End(); }
        }

        Vector3d lastTarget; bool haveLast;
        /// <summary>The target's world position; a rock destroyed on the way keeps its last position (and stays a rock, not the ground at 0,0).</summary>
        Vector3d TW()
        {
            if (!target.IsSpace || target.vessel != null) { lastTarget = target.World; haveLast = true; }
            return haveLast ? lastTarget : target.World;
        }

        Vector3 Up() => ((Vector3)station.GetWorldPos3D() - (Vector3)station.mainBody.position).normalized;
        Vector3 Toward() { Vector3d d = TW() - (Vector3d)muzzle.position; return ((Vector3)d).normalized; }

        void FlightRig(out Vector3 pos, out Quaternion rot)
        {
            Vector3 up = Up(), c = (Vector3)station.GetWorldPos3D(), m = muzzle.position, d = Toward();
            float k = stationR / 12f;
            float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(T / (phase == Phase.Charge ? ChargeSeconds : phase == Phase.Leave ? LeaveSeconds : 9f)));
            float side = rig == 0 ? 1f : -1f;
            if (phase == Phase.Charge)
            {
                // the lit side of the station, drifting round it
                Vector3 sd = ((Vector3)(Planetarium.fetch.Sun.position - (Vector3d)c)).normalized;
                Vector3 sdir = Vector3.Cross(up, sd).normalized;
                float a = Mathf.Lerp(-1f, 1f, e) * side;
                pos = c + (sd * Mathf.Cos(a) + sdir * Mathf.Sin(a)) * Mathf.Lerp(46f, 30f, e) * k + up * Mathf.Lerp(8f, 18f, e) * k;
                rot = Quaternion.LookRotation(c - pos + up * 2f * k, up);
            }
            else if (phase == Phase.Leave)
            {
                Vector3 sdir = Vector3.Cross(up, d).normalized * side;
                pos = m - d * Mathf.Lerp(48f, 24f, e) * k + up * Mathf.Lerp(14f, 7f, e) * k + sdir * Mathf.Lerp(16f, 9f, e) * k;
                rot = Quaternion.LookRotation(m + d * 700f - pos, up);
            }
            else
            {
                // the station in the foreground, a long lens on the target
                Vector3 sdir = Vector3.Cross(up, d).normalized * side;
                pos = m - d * Mathf.Lerp(24f, 14f, e) * k + up * Mathf.Lerp(9f, 4f, e) * k + sdir * Mathf.Lerp(11f, 6f, e) * k;
                rot = Quaternion.LookRotation(TargetDirFrom(pos), up);
                float fov = Mathf.Lerp(TargetFov(), TargetFov() * 0.6f, e);
                SetFov(fov);
            }
        }

        /// <summary>Direction from the camera to the target; a shattered moon is followed by its breakup centre.</summary>
        Vector3 TargetDirFrom(Vector3 pos)
        {
            if (target.body != null && !target.IsSpace && NukeMoonDebris.TryFocus(target.body, out Vector3 fs))
            {
                Vector3 sp = ScaledSpace.LocalToScaledSpace((Vector3d)pos);
                if ((fs - sp).sqrMagnitude > 1e-12f) return (fs - sp).normalized;
            }
            return ((Vector3)(TW() - (Vector3d)pos)).normalized;
        }

        float TargetFov()
        {
            double dist = Math.Max(1000d, (TW() - (Vector3d)muzzle.position).magnitude);
            double frame = target.IsSpace ? 3000d
                : target.body != null && target.body != station.mainBody ? target.body.Radius * 1.7d
                : 250000d;                                           // a point on the world below: a blast-sized patch of it
            return Mathf.Clamp((float)(2d * Math.Atan(frame / dist) * Mathf.Rad2Deg), 5f, 55f);
        }

        void SetFov(float fov)
        {
            var fc = FlightCamera.fetch; if (fc == null) return;
            fc.mainCamera.fieldOfView = fov;
            if (ScaledCamera.Instance != null) ScaledCamera.Instance.cam.fieldOfView = fov;
        }

        // ------------------------------------------------------------------------------------------ map fly-along

        void EnterMap()
        {
            try
            {
                MapView.EnterMapView();
                if (!MapView.MapIsEnabled) { phase = Phase.Target; phaseStart = Time.unscaledTime; SetFov(TargetFov()); return; }   // missions can forbid the map
                enteredMap = true;
                if (PlanetariumCamera.Camera != null) { savedMask = PlanetariumCamera.Camera.cullingMask; PlanetariumCamera.Camera.cullingMask = 1 << 10; }
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Director couldn't enter map view: " + e.Message); phase = Phase.Target; phaseStart = Time.unscaledTime; }
        }

        void LeaveMap()
        {
            if (!enteredMap) return;
            enteredMap = false;
            try { if (PlanetariumCamera.Camera != null && savedMask != -1) PlanetariumCamera.Camera.cullingMask = savedMask; } catch { }
            savedMask = -1;
            foreach (var kv in savedVesselModes) try { if (kv.Key != null) kv.Key.orbitRenderer.drawMode = kv.Value; } catch { }
            foreach (var kv in savedVesselIcons) try { if (kv.Key != null) kv.Key.orbitRenderer.drawIcons = kv.Value; } catch { }
            foreach (var kv in savedBodyModes) try { if (kv.Key != null) kv.Key.orbitDriver.Renderer.drawMode = kv.Value; } catch { }
            savedVesselModes.Clear(); savedVesselIcons.Clear(); savedBodyModes.Clear();
            try { if (MapView.MapIsEnabled) MapView.ExitMapView(); } catch { }
        }

        void HideMapLines()
        {
            foreach (var v in FlightGlobals.Vessels)
                try
                {
                    if (!savedVesselModes.ContainsKey(v)) { savedVesselModes[v] = v.orbitRenderer.drawMode; savedVesselIcons[v] = v.orbitRenderer.drawIcons; }
                    v.orbitRenderer.drawMode = OrbitRenderer.DrawMode.OFF;
                    v.orbitRenderer.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                }
                catch { }
            foreach (var b in FlightGlobals.Bodies)
                try
                {
                    if (!savedBodyModes.ContainsKey(b)) savedBodyModes[b] = b.orbitDriver.Renderer.drawMode;
                    b.orbitDriver.Renderer.drawMode = OrbitRenderer.DrawMode.OFF;
                }
                catch { }
        }

        /// <summary>Behind the beam head as it crosses to the target, the sunlit side of the target coming into view.</summary>
        void MapRig(Camera cam)
        {
            Vector3 m0 = ScaledSpace.LocalToScaledSpace((Vector3d)muzzle.position);
            Vector3 m1 = ScaledSpace.LocalToScaledSpace(TW());
            Vector3 dd = (m1 - m0).normalized;
            float dist = (m1 - m0).magnitude;
            double bodyR = target.body != null && !target.IsSpace ? target.body.Radius : 5000d;
            float R = (float)(bodyR * ScaledSpace.InverseScaleFactor);
            float s = gun != null ? gun.BeamProgress01 : Mathf.Clamp01(T / 6f);
            float ss = Mathf.SmoothStep(0f, 1f, s);
            Vector3 tip = m0 + dd * dist * s;
            Vector3 up = Vector3.Cross(Vector3.Cross(dd, Vector3.up).normalized, dd).normalized;
            if (up.sqrMagnitude < 0.5f) up = Vector3.up;
            Vector3 sunS = ScaledSpace.LocalToScaledSpace(Planetarium.fetch.Sun.position);
            Vector3 lat = Vector3.ProjectOnPlane((sunS - m1).normalized, dd).normalized;
            float back = Mathf.Lerp(R * 3f, R * 6.5f, ss);
            Vector3 pos = tip - dd * back + up * R * 0.6f + lat * R * Mathf.Lerp(2.2f, 5.5f, ss);
            Vector3 look = Vector3.Lerp(tip + dd * R * 6f, m1, Mathf.SmoothStep(0.55f, 1f, s));
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, up));
        }

        // ------------------------------------------------------------------------------------------ end

        public static void Stop() { if (instance != null) instance.End(); }

        void End()
        {
            if (phase == Phase.Idle && !enteredMap) return;
            LeaveMap();
            phase = Phase.Idle;
            try { SetFov(savedFov); if (ScaledCamera.Instance != null) ScaledCamera.Instance.cam.fieldOfView = savedScaledFov; } catch { }
            if (wasMap) { try { if (!MapView.MapIsEnabled) MapView.EnterMapView(); } catch { } wasMap = false; }
            try { var fc2 = FlightCamera.fetch; if (fc2 != null && savedDistance > 0f && !MapView.MapIsEnabled) fc2.SetDistance(savedDistance); } catch { }
            station = null; muzzle = null; gun = null; haveLast = false;
        }
    }
}
