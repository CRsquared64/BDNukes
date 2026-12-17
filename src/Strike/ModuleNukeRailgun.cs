using System;
using System.Collections.Generic;
using System.Globalization;
using BDArmory.Extensions;
using BDArmory.FX;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// Space-grade nuclear railgun: a fixed emplacement that fires a near-light-speed beam at a
    /// line-of-sight GPS point picked in the strike planner, detonating an adjustable 1 kt - 1 Tt
    /// charge where the beam lands. It does not move the part; it draws the orbital rod's beam
    /// (<see cref="RodStreak"/>) from the muzzle to the aim point and then detonates there, loud and
    /// local when a vessel is near, or as a remote crater-and-cloud when nobody is.
    ///
    /// Reuses the strike planner's GPS targeting (implements <see cref="IStrikeWeapon"/>, so it is
    /// listed and launched like the orbital rod and the Starlance) and BDArmory's NukeFX.CreateExplosion.
    /// </summary>
    public class ModuleNukeRailgun : PartModule, IStrikeWeapon, IStrikeAimer
    {
        /// <summary>Selectable yields in kilotons, comma separated. Defaults span 1 kt to 1 Tt (a world-breaker: see NukeWorldDamage).</summary>
        [KSPField] public string yields = "1, 10, 100, 1000, 10000, 100000, 1000000, 3000000, 10000000, 100000000, 1000000000";
        [KSPField] public int defaultIndex = 2;                 // 100 kt
        /// <summary>Beam speed as a fraction of the mod's light-drive speed (NukeSettings.waveSpeed).</summary>
        [KSPField] public float beamSpeedFraction = 1f;
        /// <summary>Seconds the beam stays drawn after the shot lands.</summary>
        [KSPField] public float streakTime = 2.5f;
        /// <summary>Model transform the beam leaves from; falls back to the part nose if absent.</summary>
        [KSPField] public string muzzleTransform = "muzzle";
        /// <summary>Metres ahead of the part origin to start the beam when there is no muzzle transform.</summary>
        [KSPField] public float muzzleOffset = 4f;
        /// <summary>Seconds the capacitor bank takes to recharge between shots.</summary>
        [KSPField] public float rechargeTime = 20f;
        /// <summary>Degrees per second the craft slews while the planner is aiming the railgun.</summary>
        [KSPField] public float slewRate = 24f;
        [KSPField] public bool orientAwayFromMount = true;
        [KSPField] public string fireSound = "BDArmory/Sounds/launch";

        [KSPField(guiActive = true, guiActiveEditor = true, guiName = "Yield")]
        [UI_ChooseOption(scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public string selectedYield = "";

        [KSPField(isPersistant = true)] public int yieldIndex = -1;
        [KSPField(isPersistant = true)] public double readyAtUT = -1d;   // UT the gun can fire again
        [KSPField(guiActive = true, guiName = "Railgun")] public string statusLine = "Ready";

        float[] values = new float[0];
        string[] labels = new string[0];
        AudioSource sfx;

        // --- firing state (not persisted: a shot resolves within a frame or two) ---
        bool firing;
        StrikeTarget shot;
        Vessel launcher;
        Vector3d muzzleWorld, aimWorld, beamDir;
        double beamDistance, travelled;
        RailgunBeam beam;
        AudioSource chargeSfx;
        double chargeStartUT;

        // --- aiming state (the planner keeps calling AimAt while the launch button is armed) ---
        bool aiming;
        StrikeTarget aimTarget;
        Vessel aimVessel;
        bool restoreSas;
        /// <summary>How close the barrel must be to the aim line before the shot is considered aligned.</summary>
        [KSPField] public float aimTolerance = 2f;

        Part IStrikeWeapon.StrikePart => part;
        string IStrikeWeapon.StrikeDescription =>
            "Nuclear railgun: light-speed beam to a line-of-sight GPS point, " + YieldLabel() + ". " + statusLine;

        float BeamSpeed => Math.Max(1000f, Mathf.Clamp(beamSpeedFraction, 0.001f, 1f) * (float)NukeScale.WaveSpeed);
        float Yield => yieldOverrideKt > 0f ? yieldOverrideKt : values.Length == 0 ? 1f : values[Mathf.Clamp(yieldIndex, 0, values.Length - 1)];

        /// <summary>The defence controller picks the charge for its own shots (0 = the selected yield).</summary>
        internal float yieldOverrideKt;
        string YieldLabel() => ModuleNukeYieldSelector.FormatYield(Yield);

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            // Legacy surface-mounted craft can have their old barrel axis facing
            // into the mounting vessel. Rotate the model and its muzzle together.
            if (orientAwayFromMount && part.parent != null)
            {
                Vector3 outward = part.transform.position - part.parent.transform.position;
                var model = part.FindModelTransform(ModuleProceduralModel.RootName);
                if (model != null && outward.sqrMagnitude > 0.01f && Vector3.Dot(MuzzleForward(), outward.normalized) < -0.5f)
                    model.localRotation *= Quaternion.Euler(0f, 180f, 0f);
            }
            ParseYields();
            if (values.Length == 0)
            {
                Fields["selectedYield"].guiActive = Fields["selectedYield"].guiActiveEditor = false;
                Debug.LogWarning("[BDNukes]: " + part.partInfo?.title + " has ModuleNukeRailgun with no valid yields ('" + yields + "').");
                return;
            }
            if (yieldIndex < 0 || yieldIndex >= values.Length)
                yieldIndex = defaultIndex >= 0 && defaultIndex < values.Length ? defaultIndex : values.Length - 1;
            selectedYield = labels[yieldIndex];

            foreach (var ctrl in new[] { Fields["selectedYield"].uiControlEditor, Fields["selectedYield"].uiControlFlight })
                if (ctrl is UI_ChooseOption choose)
                {
                    choose.options = labels;
                    choose.display = labels;
                    choose.onFieldChanged = choose.onSymmetryFieldChanged = OnYieldChanged;
                }

            if (HighLogic.LoadedSceneIsFlight)
            {
                sfx = gameObject.AddComponent<AudioSource>();
                sfx.clip = GameDatabase.Instance.GetAudioClip(fireSound);
                sfx.loop = false; sfx.spatialBlend = 1f; sfx.minDistance = 20f; sfx.maxDistance = 4000f;
            }
        }

        void ParseYields()
        {
            var list = new List<float>();
            foreach (var s in (yields ?? "").Split(new[] { ',', ' ', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries))
                if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float y) && y > 0f) list.Add(y);
            values = list.ToArray();
            labels = new string[values.Length];
            for (int i = 0; i < values.Length; i++) labels[i] = ModuleNukeYieldSelector.FormatYield(values[i]);
        }

        void OnYieldChanged(BaseField field, object oldValue)
        {
            int i = Array.IndexOf(labels, selectedYield);
            if (i >= 0) yieldIndex = i;
        }

        public void Update()
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            if (firing) { statusLine = "Firing"; return; }
            if (((IStrikeAimer)this).Aiming == false && aiming) { statusLine = "Aligning"; return; }
            double now = Planetarium.GetUniversalTime();
            statusLine = now < readyAtUT ? $"Charging ({readyAtUT - now:0} s)" : ((IStrikeAimer)this).Aiming ? "Aligned" : "Ready";
        }

        // ---------------------------------------------------------------- IStrikeWeapon

        bool IStrikeWeapon.CanReach(StrikeTarget t, out string why, out double flightTime)
        {
            flightTime = double.NaN;
            if (firing) { why = "Firing."; return false; }
            double now = Planetarium.GetUniversalTime();
            if (now < readyAtUT) { why = $"Capacitors recharging: {readyAtUT - now:0} s."; return false; }
            if (vessel == null || vessel.LandedOrSplashed ||
                (vessel.mainBody.atmosphere && vessel.altitude <= vessel.mainBody.atmosphereDepth))
            { why = "Fire from space (the beam needs a clear line above the atmosphere)."; return false; }
            if (!t.IsSpace && t.body != vessel.mainBody && (t.body?.orbit == null || t.body.orbit.referenceBody != vessel.mainBody))
            { why = "Only the current body and its direct moons are in reach."; return false; }
            if (!LineClear(vessel, t, out why)) return false;
            double distance = (t.World - MuzzleWorld()).magnitude;
            flightTime = distance / BeamSpeed;
            why = $"Clear line, {NukeStrikeMath.Distance(distance)} at {BeamSpeed / 1000d:0} km/s: beam lands in {Math.Max(0.1, flightTime):0.0} s, then {rechargeTime:0} s to recharge.";
            return true;
        }

        Vessel IStrikeWeapon.Launch(StrikeTarget t, out string status)
        {
            if (!((IStrikeWeapon)this).CanReach(t, out status, out _)) return null;
            launcher = vessel;
            shot = t;
            muzzleWorld = MuzzleWorld();
            aimWorld = t.World;
            beamDir = (aimWorld - muzzleWorld);
            beamDistance = beamDir.magnitude;
            beamDir = beamDistance > 1e-6 ? beamDir / beamDistance : (Vector3d)vessel.transform.forward;
            travelled = 0d;
            firing = true;
            StopAiming();
            // capacitor charge first: the muzzle glow builds and the hum rises, then the beam fires
            NukeAssets.Init();
            beam = RailgunBeam.Charge(vessel.mainBody, muzzleWorld - vessel.mainBody.position);
            var muzzle = string.IsNullOrEmpty(muzzleTransform) ? null : part.FindModelTransform(muzzleTransform);
            beam.AttachMuzzle(muzzle != null ? muzzle : part.transform, muzzle != null ? Vector3.zero : Vector3.forward * muzzleOffset);
            chargeStartUT = Planetarium.GetUniversalTime();
            if (chargeSfx == null) chargeSfx = gameObject.AddComponent<AudioSource>();
            chargeSfx.clip = NukeAssets.ChargeHum;
            chargeSfx.loop = false; chargeSfx.spatialBlend = 1f; chargeSfx.minDistance = 20f; chargeSfx.maxDistance = 4000f;
            chargeSfx.volume = Mathf.Clamp01(NukeSettings.Current.volumeRailgun) * GameSettings.SHIP_VOLUME;
            chargeSfx.Play();
            TimeWarp.SetRate(0, true);
            NukeDirector.OnShot(this, t, beamDistance);
            status = $"Railgun charging: {YieldLabel()} at {t.name}.";
            ScreenMessages.PostScreenMessage(status, 4f, ScreenMessageStyle.UPPER_CENTER);
            return null;   // nothing to follow; the beam and detonation play where aimed
        }

        /// <summary>Seconds the capacitor takes to charge before the beam fires.</summary>
        const float ChargeTime = 2f;
        /// <summary>Seconds a watched shot at a distant rock takes to cross, however far it is.</summary>
        const double WatchSeconds = 6d;

        // ---------------------------------------------------------------- IStrikeAimer

        /// <summary>True once the barrel is within tolerance of the aim line.</summary>
        bool IStrikeAimer.Aiming
        {
            get
            {
                if (!aiming || firing || vessel == null || vessel.packed || !aimTarget.Valid) return false;
                return Vector3.Angle(MuzzleForward(), (Vector3)(aimTarget.World - MuzzleWorld())) <= Mathf.Clamp(aimTolerance, 0.1f, 10f);
            }
        }

        /// <summary>Why the beam cannot reach this target (null when the line is clear).</summary>
        string IStrikeAimer.Obstruction(StrikeTarget target)
        {
            if (vessel == null || !target.Valid) return null;
            return LineClear(vessel, target, out string why) ? null : why;
        }

        /// <summary>Starts (or redirects) the slew toward the target. Called every frame while the launch is armed.</summary>
        void IStrikeAimer.AimAt(StrikeTarget target)
        {
            if (firing || vessel == null || !target.Valid) return;
            if (!aiming || aimVessel != vessel)
            {
                RestoreAimControl();
                aimVessel = vessel;
                restoreSas = vessel.ActionGroups[KSPActionGroup.SAS];
                vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                TimeWarp.SetRate(0, true);
            }
            aimTarget = target;
            aiming = true;
        }

        /// <summary>Stops slewing (the shot fired, was cancelled, or the target changed).</summary>
        public void StopAiming()
        {
            aiming = false;
            aimTarget = default;
            RestoreAimControl();
        }

        void RestoreAimControl()
        {
            if (aimVessel != null && restoreSas)
                aimVessel.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            aimVessel = null;
            restoreSas = false;
        }

        /// <summary>How far along its path the beam head is (0 at the muzzle, 1 at the target); for the director's camera.</summary>
        internal float BeamProgress01 => !firing ? 1f : beamDistance > 0d ? (float)Math.Max(0d, Math.Min(1d, travelled / beamDistance)) : 0f;

        Vector3 MuzzleForward()
        {
            var muzzle = string.IsNullOrEmpty(muzzleTransform) ? null : part.FindModelTransform(muzzleTransform);
            return muzzle != null ? muzzle.forward : part.transform.forward;
        }

        void SlewTowardTarget()
        {
            if (!aiming || firing || vessel == null || vessel.packed || !aimTarget.Valid) return;
            vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
            Vector3 forward = MuzzleForward();
            Vector3 wanted = ((Vector3)(aimTarget.World - MuzzleWorld())).normalized;
            float angle = Vector3.Angle(forward, wanted);
            Vector3 axis = Vector3.Cross(forward, wanted);
            // An exactly backwards barrel still needs a definite turn axis.
            if (axis.sqrMagnitude < 1e-10f && Vector3.Dot(forward, wanted) < 0f)
                axis = Vector3.Cross(forward, part.transform.up);
            Vector3 angularVelocity = axis.normalized * Mathf.Min(Mathf.Max(0.1f, slewRate), angle * 2f) * Mathf.Deg2Rad;
            // Rotate the physical craft rather than teleporting its transforms, which the
            // rigidbodies/SAS can undo on the next physics tick.
            foreach (var p in vessel.parts)
                if (p.rb != null) p.rb.angularVelocity = angularVelocity;
        }

        public void FixedUpdate()
        {
            SlewTowardTarget();
            if (!firing) return;
            if (shot.body == null || launcher == null) { Abort(); return; }
            if (shot.IsSpace && shot.vessel == null) { Abort(); return; }   // the rock is already gone (another station, a drill): do not let the shot fall back to the ground at 0,0

            // the charge phase: the muzzle glow builds and the hum rises, no beam yet
            double chargeAge = Planetarium.GetUniversalTime() - chargeStartUT;
            if (chargeAge < ChargeTime)
            {
                muzzleWorld = MuzzleWorld();
                if (beam != null)
                {
                    beam.MoveMuzzle(muzzleWorld - vessel.mainBody.position);
                    beam.SetCharge((float)(chargeAge / ChargeTime));
                }
                return;
            }

            // the beam fires: switch from the charging glow to the beam itself
            if (beam != null && beam.charging)
            {
                // Both launcher and target move during the two-second charge.
                muzzleWorld = MuzzleWorld();
                aimWorld = shot.World;
                beamDir = aimWorld - muzzleWorld;
                beamDistance = beamDir.magnitude;
                beamDir = beamDistance > 1e-6 ? beamDir / beamDistance : (Vector3d)part.transform.forward;
                beam.MoveMuzzle(muzzleWorld - vessel.mainBody.position);
                beam.StartFiring();
                if (sfx != null) { sfx.volume = Mathf.Clamp01(NukeSettings.Current.volumeRailgun) * GameSettings.SHIP_VOLUME; sfx.Play(); }
            }

            // a shot at a far rock that the player is watching is paced so it can be followed across space
            float speed = BeamSpeed;
            if (beamDistance > 100000d && ((shot.IsSpace && NukeSpaceFx.Watching) || NukeSettings.Current.paceFarShots || NukeDirector.Active)) speed = Mathf.Min(speed, (float)(beamDistance / WatchSeconds));
            travelled += speed * TimeWarp.fixedDeltaTime;
            if (travelled >= beamDistance)
            {
                if (beam != null) { var hitBody = shot.IsSpace ? vessel.mainBody : shot.body; beam.Impact(hitBody, aimWorld - hitBody.position, Yield, streakTime); beam = null; }
                Detonate();
                yieldOverrideKt = 0f;
                if (shot.IsSpace) NukeSpaceFx.EndWatch(4f);
                firing = false;
                readyAtUT = Planetarium.GetUniversalTime() + rechargeTime;
                return;
            }
            Vector3d tip = muzzleWorld + beamDir * travelled;
            if (beam != null) beam.Follow(shot.IsSpace ? vessel.mainBody : shot.body, tip - vessel.mainBody.position);
            if (beamDistance > 100000d || (shot.IsSpace && beamDistance > 20000d)) NukeSpaceFx.BeamLive(vessel.mainBody, muzzleWorld - vessel.mainBody.position, tip - vessel.mainBody.position);
        }

        void Abort()
        {
            firing = false;
            yieldOverrideKt = 0f;
            NukeSpaceFx.EndWatch(0.5f);
            if (beam != null) { beam.Impact(vessel != null ? vessel.mainBody : shot.body, Vector3d.zero, 0.001f, 0.3f); beam = null; }
        }

        Vector3d MuzzleWorld()
        {
            Transform m = string.IsNullOrEmpty(muzzleTransform) ? null : part.FindModelTransform(muzzleTransform);
            if (m != null) return m.position;
            // fall back to a point ahead of the part along its nose (the barrel length)
            return part.transform.position + part.transform.forward * muzzleOffset;
        }

        // ---------------------------------------------------------------- detonation

        void Detonate()
        {
            float W = Yield;
            if (shot.IsSpace) { SpaceDetonation(shot.vessel, aimWorld, W); return; }
            float thermal = 650f * Mathf.Pow(W, 1f / 3f);
            float fluence = W;
            CelestialBody body = shot.body;
            double ground = body.pqsController != null ? body.TerrainAltitude(shot.lat, shot.lon, true) : 0d;
            double alt = Math.Max(ground, shot.GroundAltitude) + Math.Max(0d, shot.height);
            Vector3d world = body.GetWorldSurfacePosition(shot.lat, shot.lon, alt);

            bool near = HighLogic.LoadedSceneIsFlight && FlightGlobals.ready &&
                        FlightGlobals.ActiveVessel != null && FlightGlobals.currentMainBody == body &&
                        (world - FlightGlobals.ActiveVessel.CoMD).magnitude < 60000d;

            if (near)
            {
                try
                {
                    NukeFX.CreateExplosion((Vector3)world, ExplosionSourceType.Missile,
                        launcher != null ? launcher.vesselName : "Nuclear railgun", "Railgun beam", 0f,
                        thermal, W, fluence, true,
                        "BDArmory/Models/explosion/nuke/nukeBoom", "BDArmory/Models/explosion/nuke/nukeFlash",
                        "BDArmory/Models/explosion/nuke/nukeShock", "BDArmory/Models/explosion/nuke/nukeBlast",
                        "BDArmory/Models/explosion/nuke/nukePlume", "BDArmory/Models/explosion/nuke/nukeScatter",
                        "", "", part, null, Vector3.zero, true);
                }
                catch (Exception e) { Debug.LogError("[BDNukes]: Railgun detonation failed: " + e); }
            }
            else RemoteDetonation(body, shot.lat, shot.lon, ground, alt, W);
        }

        /// <summary>The shot hit something in space (an asteroid): the burst goes off where the beam ended and the rock is destroyed.</summary>
        void SpaceDetonation(Vessel target, Vector3d world, float W)
        {
            if (target == null) return;
            float thermal = 650f * Mathf.Pow(W, 1f / 3f);
            bool near = HighLogic.LoadedSceneIsFlight && FlightGlobals.ready && FlightGlobals.ActiveVessel != null &&
                        (world - FlightGlobals.ActiveVessel.CoMD).magnitude < 60000d;
            try
            {
                if (near)
                    NukeFX.CreateExplosion((Vector3)world, ExplosionSourceType.Missile,
                        launcher != null ? launcher.vesselName : "Nuclear railgun", "Railgun beam", 0f,
                        thermal, W, W, true,
                        "BDArmory/Models/explosion/nuke/nukeBoom", "BDArmory/Models/explosion/nuke/nukeFlash",
                        "BDArmory/Models/explosion/nuke/nukeShock", "BDArmory/Models/explosion/nuke/nukeBlast",
                        "BDArmory/Models/explosion/nuke/nukePlume", "BDArmory/Models/explosion/nuke/nukeScatter",
                        "", "", part, null, Vector3.zero, true);
                else
                    NukeCinematic.Spawn((Vector3)world, W, 0f);   // far away: the visual burst alone
            }
            catch (Exception e) { Debug.LogError("[BDNukes]: Railgun space detonation failed: " + e); }
            try { NukeDefence.Obliterate(target, W); }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Railgun couldn't remove the target: " + e.Message); }
            ScreenMessages.PostScreenMessage("Target destroyed: " + target.vesselName, 5f, ScreenMessageStyle.UPPER_CENTER);
        }

        // ---------------------------------------------------------------- hooks for the orbital defence controller

        internal bool IsFiring => firing;
        internal bool IsReady => !firing && Planetarium.GetUniversalTime() >= readyAtUT;
        internal Vector3d MuzzlePos => MuzzleWorld();
        internal float BeamSpeedMps => BeamSpeed;
        internal string YieldText => YieldLabel();
        /// <summary>Degrees between the barrel and the line to the target.</summary>
        internal float AimError(StrikeTarget t) => Vector3.Angle(MuzzleForward(), (Vector3)(t.World - MuzzleWorld()));
        internal float AimTolerance => Mathf.Clamp(aimTolerance, 0.1f, 10f);

        /// <summary>A hit nobody is near: leaves a crater, a persistent cloud and the system alert, like the Starlance's.</summary>
        internal static void RemoteDetonation(CelestialBody body, double lat, double lon, double ground, double alt, float W)
        {
            var s = NukeSettings.Current;
            float R = 70f * Mathf.Pow(W, 0.4f) * s.sizeScale;
            float hb = (float)(alt - ground);
            bool overOcean = body.ocean && body.pqsController != null && body.TerrainAltitude(lat, lon, true) < 0d;
            double now = Planetarium.GetUniversalTime();
            try { if (!overOcean) NukeWorldDamage.Add(body, lat, lon, W, hb < 3f * R); }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: World damage failed: " + e.Message); }
            try
            {
                if (!overOcean)
                {
                    var crater = NukeCraters.Plan(body, lat, lon, W, R, hb);
                    if (crater != null) NukeCraters.Add(crater, 0.15f);
                }
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Railgun remote crater failed: " + e.Message); }
            try
            {
                if (s.enabled && s.persistentClouds)
                {
                    float yts = Mathf.Max(1f, Mathf.Pow(W / 20f, 0.12f));
                    NukePersistence.Add(new NukeRecord
                    {
                        body = body.bodyName, lat = lat, lon = lon, alt = alt,
                        ut = now, endUT = now + s.cloudLifetime * yts,
                        W = W, bulb = UnityEngine.Random.Range(0.35f, 0.85f), windHeading = UnityEngine.Random.Range(0f, 360f),
                        windSeed = UnityEngine.Random.Range(0, 100000),
                        hasGround = true, groundAlt = ground, overOcean = overOcean,
                    });
                }
            }
            catch (Exception e) { Debug.LogWarning("[BDNukes]: Railgun remote cloud record failed: " + e.Message); }
            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ready)
            {
                try
                {
                    Vector3 pos = body.GetWorldSurfacePosition(lat, lon, alt);
                    NukeRadiationWave.OnDetonation(body, pos, W, 0f);
                    NukeAlert.OnDetonation(body, pos, W, 0f);
                }
                catch (Exception e) { Debug.LogWarning("[BDNukes]: Railgun remote alert failed: " + e.Message); }
            }
        }

        // ---------------------------------------------------------------- line of sight (as the orbital rod)

        static bool LineClear(Vessel v, StrikeTarget t, out string why)
        {
            Vector3d from = v.CoMD, to = t.World;
            if (Crosses(from, to, v.mainBody.position, v.mainBody.Radius - 50d, t.body == v.mainBody && !t.IsSpace))
            { why = "No clear line to the target: the planet is in the way."; return false; }
            if (!t.IsSpace && t.body != v.mainBody && Crosses(from, to, t.body.position, t.body.Radius, true))
            { why = "No clear line to the target: the target is on the far side of its body."; return false; }
            why = null;
            return true;
        }

        static bool Crosses(Vector3d a, Vector3d b, Vector3d centre, double radius, bool endOnSurface)
        {
            Vector3d d = b - a, f = a - centre;
            double aa = Vector3d.Dot(d, d);
            if (aa < 1d) return false;
            double bb = 2d * Vector3d.Dot(f, d), cc = Vector3d.Dot(f, f) - radius * radius;
            double disc = bb * bb - 4d * aa * cc;
            if (disc <= 0d) return false;
            double t1 = (-bb - Math.Sqrt(disc)) / (2d * aa);
            return t1 > 1e-6 && t1 < (endOnSurface ? 1d - 1e-5 : 1d);
        }

        void OnDestroy() { RestoreAimControl(); if (sfx != null) Destroy(sfx); if (chargeSfx != null) Destroy(chargeSfx); }
    }
}
