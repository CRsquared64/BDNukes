using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// O.D.I.N. defence controller. Put it on an orbital station with one or more nuclear railguns and leave it armed:
    /// it watches for asteroids on a collision course with a world, slews a ready railgun onto the nearest one with a
    /// clear line, and fires. While the station is out of physics range the background tick in NukeDefence does the same
    /// (these fields are what it reads from the saved vessel).
    /// </summary>
    public class ModuleNukeDefenceController : PartModule
    {
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = false, guiName = "O.D.I.N.", groupName = "odin", groupDisplayName = "O.D.I.N. defence")]
        [UI_Toggle(affectSymCounterparts = UI_Scene.None, controlEnabled = true, enabledText = "Armed", disabledText = "Standing down", scene = UI_Scene.All)]
        public bool armed = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Only real threats", groupName = "odin")]
        [UI_Toggle(enabledText = "Threats only", disabledText = "Every asteroid", scene = UI_Scene.All)]
        public bool threatsOnly = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Range (km)", guiFormat = "N0", groupName = "odin")]
        [UI_FloatRange(minValue = 1000f, maxValue = 5000000f, stepIncrement = 1000f, scene = UI_Scene.All)]
        public float rangeKm = 2000000f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Charge (kt)", guiFormat = "N0", groupName = "odin")]
        [UI_FloatRange(minValue = 1f, maxValue = 10000f, stepIncrement = 1f, scene = UI_Scene.All)]
        public float yieldKt = 100f;

        [KSPField(isPersistant = true)] public double nextShotUT;
        [KSPField] public float rechargeTime = 20f;

        [KSPField(guiActive = true, guiName = "Status", groupName = "odin")] public string status = "";

        Vessel target;
        float nextScan;
        ModuleNukeRailgun gun;

        public override string GetInfo() => "Watches for asteroids heading for a world and shoots them with the station's nuclear railguns, even when the station is far from the player.";

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            // the loaded module and the background tick read the same saved values; keep the shot spacing the part is built for
            if (rechargeTime < 1f) rechargeTime = 20f;
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null || vessel.packed || !FlightGlobals.ready) return;
            if (!armed) { status = "Standing down"; return; }
            if (!NukeSettings.Current.enabled) return;
            double now = Planetarium.GetUniversalTime();
            if (now < nextShotUT) { status = $"Recharging ({nextShotUT - now:0} s)"; return; }

            if (gun == null || gun.vessel != vessel) gun = FindGun();
            if (gun == null) { status = "No ready railgun on this craft"; return; }

            // keep slewing at the chosen rock until it fires or the rock is gone
            if (target != null && (target.state == Vessel.State.DEAD || !NukeDefence.IsRock(target))) { ((IStrikeAimer)gun).StopAiming(); target = null; }
            if (target == null)
            {
                if (Time.time < nextScan) return;
                nextScan = Time.time + 1.5f;
                Vector3d muzzle = gun.MuzzlePos;
                foreach (var rock in NukeDefence.Scan(muzzle, rangeKm * 1000d))
                {
                    if (threatsOnly && rock.threatens == null) continue;
                    target = rock.vessel;
                    break;
                }
                if (target == null) { status = threatsOnly ? "Watching: no threats" : "Watching: nothing in range"; return; }
            }

            var t = new StrikeTarget { body = target.mainBody, vessel = target, name = target.vesselName, lat = 0, lon = 0 };
            if (!gun.IsReady) { status = "Railgun busy"; return; }
            ((IStrikeAimer)gun).AimAt(t);
            if (!((IStrikeAimer)gun).Aiming) { status = "Slewing onto " + target.vesselName; return; }

            string why;
            if (!((IStrikeWeapon)gun).CanReach(t, out why, out _)) { status = why; return; }
            gun.yieldOverrideKt = yieldKt;
            ((IStrikeWeapon)gun).Launch(t, out why);
            status = "Firing at " + target.vesselName;
            nextShotUT = now + rechargeTime;
            target = null;
        }

        ModuleNukeRailgun FindGun()
        {
            foreach (var p in vessel.parts)
                foreach (var m in p.Modules.GetModules<ModuleNukeRailgun>())
                    if (m.IsReady) return m;
            return null;
        }
    }
}
