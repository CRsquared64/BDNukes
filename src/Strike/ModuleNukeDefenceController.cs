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

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Firing", groupName = "odin")]
        [UI_Toggle(enabledText = "Ask first", disabledText = "At will", scene = UI_Scene.All)]
        public bool authorise = false;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Fire if unanswered (s)", guiFormat = "N0", groupName = "odin")]
        [UI_FloatRange(minValue = 0f, maxValue = 900f, stepIncrement = 30f, scene = UI_Scene.All)]
        public float authoriseAuto = 120f;

        [KSPField(isPersistant = true)] public double nextShotUT;
        [KSPField(isPersistant = true)] public double shotsLeft = -1d;     // -1: a full magazine
        [KSPField(isPersistant = true)] public double budgetUT;
        // persistent so that an unloaded station is driven by the same values as the part config (a patched magazine or refill time)
        [KSPField(isPersistant = true)] public float rechargeTime = 20f;
        [KSPField(isPersistant = true)] public float magazine = 6f;                              // shots it holds
        [KSPField(isPersistant = true)] public float shotRefill = 3600f;                         // game seconds to make one more shot

        [KSPField(guiActive = true, guiName = "Status", groupName = "odin")] public string status = "";

        Vessel target;
        bool targetApproved;          // the go-ahead for the current target (given by the player, or not needed in at-will mode)
        float nextScan;
        ModuleNukeRailgun gun;

        public override string GetInfo() => "Watches for asteroids heading for a world and shoots them with the station's nuclear railguns, even when the station is far from the player. " +
            $"Holds {magazine:0} shots and makes another every {NukeStrikeMath.Duration(shotRefill)}. Can ask for your go-ahead before each shot.";

        [KSPEvent(guiActive = true, guiName = "Defence drill: small rock (20 min)", groupName = "odin", active = true)]
        public void DrillSmall() { StartDrill(0); }
        [KSPEvent(guiActive = true, guiName = "Defence drill: medium rock (20 min)", groupName = "odin", active = true)]
        public void DrillMedium() { StartDrill(1); }
        [KSPEvent(guiActive = true, guiName = "Defence drill: large rock (20 min)", groupName = "odin", active = true)]
        public void DrillLarge() { StartDrill(2); }

        void StartDrill(int size)
        {
            if (NukeDefenceDrill.Spawn(vessel.mainBody, 1200d, size) == null)
                ScreenMessages.PostScreenMessage("Could not start a defence drill here.", 5f, ScreenMessageStyle.UPPER_CENTER);
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            // the loaded module and the background tick read the same saved values; keep the shot spacing the part is built for
            if (rechargeTime < 1f) rechargeTime = 20f;
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null || vessel.packed || !FlightGlobals.ready) return;
            if (!armed) { StandDown(); status = "Standing down"; return; }
            if (!NukeSettings.Current.enabled) return;
            double now = Planetarium.GetUniversalTime();
            double left = NukeDefenceBudget.Refilled(shotsLeft, budgetUT, now, magazine, shotRefill);
            if (left < 1d) { status = $"Magazine empty (next shot in {NukeStrikeMath.Duration((1d - left) * shotRefill)})"; return; }
            if (now < nextShotUT) { status = $"Recharging ({nextShotUT - now:0} s)"; return; }

            if (target != null && authorise && !targetApproved) StandDown(false);   // switched to "ask first" while a shot was already lined up
            if (gun == null || gun.vessel != vessel) gun = FindGun();
            if (gun == null) { status = "No ready railgun on this craft"; return; }

            // keep slewing at the chosen rock until it fires or the rock is gone
            if (target != null && (target.state == Vessel.State.DEAD || !NukeDefence.IsRock(target))) { ((IStrikeAimer)gun).StopAiming(); target = null; }
            if (target == null)
            {
                if (Time.time < nextScan) return;
                nextScan = Time.time + 1.5f;
                Vector3d muzzle = gun.MuzzlePos;
                string pending = null;
                foreach (var rock in NukeDefence.Scan(muzzle, rangeKm * 1000d))
                {
                    if (threatsOnly && rock.threatens == null) continue;
                    if (authorise)
                    {
                        var v = NukeDefenceAuth.Ask(vessel, rock, authoriseAuto);
                        if (v != NukeDefenceAuth.Verdict.Go) { if (pending == null || v == NukeDefenceAuth.Verdict.Wait) pending = v == NukeDefenceAuth.Verdict.Hold ? "Held: " + rock.Name : "Awaiting authorisation: " + rock.Name; continue; }
                    }
                    target = rock.vessel; targetApproved = true;
                    break;
                }
                if (target == null) { status = pending ?? (threatsOnly ? "Watching: no threats" : "Watching: nothing in range"); return; }
            }

            var t = new StrikeTarget { body = target.mainBody, vessel = target, name = target.vesselName, lat = 0, lon = 0 };
            if (!gun.IsReady) { status = "Railgun busy"; return; }
            ((IStrikeAimer)gun).AimAt(t);
            if (!((IStrikeAimer)gun).Aiming) { status = "Slewing onto " + target.vesselName; return; }

            string why;
            if (!((IStrikeWeapon)gun).CanReach(t, out why, out _)) { status = why; return; }
            gun.yieldOverrideKt = yieldKt;
            ((IStrikeWeapon)gun).Launch(t, out why);
            status = $"Firing at {target.vesselName} ({left - 1d:0.#} shots left)";
            nextShotUT = now + rechargeTime;
            shotsLeft = left - 1d; budgetUT = now;
            target = null;
        }

        /// <summary>Stop everything the controller started: the slew, the chosen rock, any open request.</summary>
        void StandDown(bool forgetRequests = true)
        {
            if (target != null) { try { if (gun != null) ((IStrikeAimer)gun).StopAiming(); } catch { } target = null; }
            targetApproved = false;
            if (forgetRequests) NukeDefenceAuth.ForgetStation(vessel);
        }

        void OnDestroy() { try { if (vessel != null && !vessel.loaded) return; NukeDefenceAuth.ForgetStation(vessel); } catch { } }

        ModuleNukeRailgun FindGun()
        {
            foreach (var p in vessel.parts)
                foreach (var m in p.Modules.GetModules<ModuleNukeRailgun>())
                    if (m.IsReady) return m;
            return null;
        }
    }
}
