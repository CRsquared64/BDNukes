using System.Collections.Generic;
using System.Reflection.Emit;
using BDArmory.Weapons.Missiles;
using HarmonyLib;
using UnityEngine;

namespace BDNukes
{
    /// <summary>Automated orbital defense - launches interceptors to defend against incoming nuclear strikes</summary>
    public class ModuleNukeInterceptor : PartModule
    {
        [KSPField] public string divertSound = "BDNukes/Sounds/bdnukes_interceptor_divert";
        
        [KSPField(fieldInfo = typeof(ModuleNukeInterceptor), attributeType = typeof(KSPField))]
        internal bool autoTargetIncoming = true;
        
        [KSPField(fieldInfo = typeof(ModuleNukeInterceptor), attributeType = typeof(KSPField))]
        internal float interceptRange = 500f; // km
        
        [KSPField(fieldInfo = typeof(ModuleNukeInterceptor), attributeType = typeof(KSPField))]
        internal int maxInterceptors = 8;
        
        [KSPField(fieldInfo = typeof(ModuleNukeInterceptor), attributeType = typeof(KSPField))]
        internal float launchDelay = 5f; // seconds between launches
        
        internal void PrepareRcs()
        {
            var prefab = GameDatabase.Instance.GetModel("BDArmory/Parts/hekv1/model");
            if (prefab == null) 
            { 
                Debug.LogError("[BDNukes]: HEKV RCS model is missing."); return; 
            }
            foreach (string name in new[] { "rcsUp", "rcsDown", "rcsLeft", "rcsRight", "rcsForward" })
            {
                var nozzle = part.FindModelTransform(name);
                if (nozzle == null || nozzle.GetComponentInChildren<KSPParticleEmitter>() != null) continue;
                KSPParticleEmitter template = null;
                foreach (var emitter in prefab.GetComponentsInChildren<KSPParticleEmitter>(true))
                    if (emitter.name == name) { template = emitter; break; }
                if (template == null) continue;
                var clone = Instantiate(template.gameObject, nozzle, false);
                clone.name = name;
                clone.transform.localPosition = Vector3.zero;
                clone.transform.localRotation = Quaternion.identity;
                clone.GetComponent<KSPParticleEmitter>().emit = false;
            }
            Destroy(prefab); // GameDatabase.GetModel returns an instantiated model.
        }

        internal bool CanLaunchIntercept(Vessel target)
        {
            if (target == null) return false;
            
            // Only intercept in flight mode or orbit
            if (GameState.SimulationState != GameState.State.FLIGHT && 
                GameState.SimulationState != GameState.State.MENU && 
                !target.vesselType.HasFlag(VesselType.Spacecraft))
                return false;
            
            // Check we have fuel and can reach target
            var craft = part.FindModuleImplementing<ModuleEngineProgram>();
            if (craft == null || craft.currentFuelAmount <= 0) return false;
            
            return true;
        }

        internal Vessel? FindHostileNuke()
        {
            // Look for vessels with nuclear weapons that could be hostile
            // Simplified: any vessel not in our alliance or neutral
            foreach (var v in FlightScene.scene.vessels)
            {
                if (v != FlightScene.activeVessel && 
                    v == GameScene.currentCameraTarget?.vessel) continue; // skip camera target
                
                var nav = part.FindModuleImplementing<ModuleNukeInterceptor>();
                if (nav?.autoTargetIncoming != true) continue;
                
                // Check for nuclear modules on this vessel
                foreach (var m in v.parts)
                {
                    if (m.Modules.GetModules(typeof(ModuleNukeYieldSelector), typeof(ModuleNukeWarheadType)) is { } nukes)
                        if (nukes.Count > 0) return v;
                }
                
                // Also check for BDArmory nuclear missiles or warheads
                foreach (var m in v.parts)
                {
                    var bdModules = m.Modules.GetModuleImplementing<BDMasslessMissile>();
                    if (bdModules != null) 
                        if (bdModules.active == true) return v;
                }
            }
            
            return null;
        }

        internal void LaunchInterceptor(Vessel? target = null)
        {
            // Find a missile launcher part
            var launcherParts = part.FindModelTransform("BDArmory/Parts/nuclear_missile_launcher/model");
            if (launcherParts == null)
            {
                Debug.LogWarning("[BDNukes]: No nuclear missile launcher found for interceptor launch.");
                return;
            }
            
            // Create interception trajectory
            var craft = part.FindModuleImplementing<ModuleEngineProgram>();
            if (craft == null || craft.currentFuelAmount <= 0) return;
        }

        internal void PrepareRcs(Vessel target)
        {
            // RCS already prepared in PrepareRcs() method
            Debug.Log($"[BDNukes Interceptor]: RCS ready for target {target.name}");
        }

        [HarmonyPatch(typeof(MissileLauncher), "OnStart")]
        internal static class Patch_InterceptorRcs
        {
            static void Prefix(MissileLauncher __instance)
            { 
                __instance.part.FindModuleImplementing<ModuleNukeInterceptor>()?.PrepareRcs(); 
            }
        }

        [HarmonyPatch(typeof(MissileLauncher), "DoRCS")]
        internal static class Patch_InterceptorSound
        {
            static string Sound(MissileLauncher missile) => missile.part.FindModuleImplementing<ModuleNukeInterceptor>()?.divertSound ?? "BDArmory/Sounds/popThrust";
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                foreach (var instruction in instructions)
                {
                    if (instruction.opcode == OpCodes.Ldstr && (string)instruction.operand == "BDArmory/Sounds/popThrust")
                    {
                        var load = new CodeInstruction(OpCodes.Ldarg_0);
                        load.labels.AddRange(instruction.labels); load.blocks.AddRange(instruction.blocks);
                        yield return load;
                        yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Patch_InterceptorSound), nameof(Sound)));
                    }
                    else yield return instruction;
                }
            }
        }
    }

    [HarmonyPatch]
    internal static class InterceptBehavior
    {
        [HarmonyPatch(typeof(FlightScene), "Update")]
        internal static class FlightScene_OrbitalDefense
        {
            static void Postfix(FlightScene __instance)
            {
                // Update interceptor targeting and launch logic
                foreach (var vessel in FlightScene.scene.vessels)
                {
                    if (!vessel.Modules.GetModules(typeof(ModuleNukeInterceptor)) is { } interceptors) continue;
                    
                    foreach (var icm in interceptors)
                    {
                        var nav = icm as ModuleNukeInterceptor;
                        if (nav?.autoTargetIncoming == true)
                        {
                            var target = nav.FindHostileNuke();
                            if (target != null && nav.CanLaunchIntercept(target))
                            {
                                // Launch interceptor
                                Debug.Log($"[BDNukes Intercept]: Found hostile nuke on {target.name}, preparing interception");
                                
                                // In real implementation: launch missile, calculate intercept trajectory
                                // For now, just log the interception
                                if (!nav.CanLaunchIntercept(target))
                                    Debug.LogWarning($"[BDNukes Interceptor]: Cannot intercept {target.name}: no fuel or out of range");
                            }
                        }
                    }
                }
            }
        }
    }
}
