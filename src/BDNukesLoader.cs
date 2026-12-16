using System;
using System.Reflection;
using BDArmory.Extensions;
using BDArmory.FX;
using HarmonyLib;
using UnityEngine;

namespace BDNukes
{
    /// <summary>Applies the Harmony patches once at game start.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class BDNukesLoader : MonoBehaviour
    {
        void Awake()
        {
            // Patch class by class: PatchAll stops at the first failure, so one BDArmory method that changed
            // name in an update would also take every later patch (the cinematic itself included) with it.
            var harmony = new Harmony("BDNukes");
            int applied = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(BDNukesLoader).Assembly))
            {
                try
                {
                    var patched = harmony.CreateClassProcessor(type).Patch();
                    if (patched != null && patched.Count > 0) applied++;
                }
                catch (Exception e)
                {
                    failed++;
                    Debug.LogError("[BDNukes]: Failed to apply Harmony patch " + type.Name + ": " + e);
                }
            }
            if (failed == 0) Debug.Log($"[BDNukes]: Harmony patches applied ({applied}).");
            else Debug.LogError($"[BDNukes]: {failed} Harmony patch(es) failed, {applied} applied. Is this the BDArmory version BDNukes was built for?");
        }
    }

    /// <summary>
    /// Every BDArmory nuclear detonation (missiles, warheads, nuclear shells, reactor cores) goes through
    /// NukeFX.CreateExplosion. BDArmory's damage model is kept as-is; we only add the cinematic effect
    /// and blank the stock visual/sound paths so the old emitters don't draw on top of it.
    /// A ModuleNukeCloudProfile on the detonating part shapes the cloud; a ModuleMIRVBus adds more warheads.
    /// </summary>
    [HarmonyPatch(typeof(NukeFX), nameof(NukeFX.CreateExplosion))]
    internal static class Patch_NukeFX_CreateExplosion
    {
        // set while a MIRV bus is adding its extra explosions, so those don't release buses of their own
        static bool inMirv;

        static void Prefix(Vector3 position, ExplosionSourceType explosionSourceType, string sourceVesselName,
            string sourceWeaponName, float delay, float blastRadius, float Yield, float thermalShock, bool emp,
            ref string blastSound, ref string flashModel, ref string shockModel,
            ref string blastModel, ref string plumeModel, ref string debrisModel,
            string ModelPath, string soundPath, Part nukePart, Vector3 sourceVelocity, bool bulletHitRegistered)
        {
            try
            {
                if (!HighLogic.LoadedSceneIsFlight) return;
                NukeBulletExpiry.NoteExplosion(position);
                var settings = NukeSettings.Current;

                // MIRV first, while the model and sound paths are still the originals.
                if (!inMirv && settings.mirvBus && nukePart != null)
                {
                    var bus = nukePart.FindModuleImplementing<ModuleMIRVBus>();
                    if (bus != null && bus.warheads > 1)
                    {
                        inMirv = true;
                        try
                        {
                            SpawnMirv(bus, position, explosionSourceType, sourceVesselName, sourceWeaponName, delay, blastRadius, Yield,
                                thermalShock, emp, blastSound, flashModel, shockModel, blastModel, plumeModel, debrisModel,
                                ModelPath, soundPath, nukePart, sourceVelocity, bulletHitRegistered);
                        }
                        finally { inMirv = false; }
                    }
                }

                NukeRadiationBelt.OnDetonation(FlightGlobals.currentMainBody, position, Yield, delay); // radiation belt, HEMP
                NukeRadiationWave.OnDetonation(FlightGlobals.currentMainBody, position, Yield, delay); // radiation front across the system
                NukeAlert.OnDetonation(FlightGlobals.currentMainBody, position, Yield, delay); // alarm, warning window and map markers

                if (!settings.enabled) return;

                if (VolumetricExplosionsPresent(settings))
                {
                    // VE owns the cloud (volumetric mode, or an older VE with no nuke switch). It does not run the cinematic terrain pass.
                    var body = FlightGlobals.currentMainBody;
                    if (NukeAftermath.Enabled && NukeAftermath.Options.scars && body?.pqsController != null && Yield > 0)
                    {
                        double lat = body.GetLatitude(position), lon = body.GetLongitude(position);
                        double ground = body.TerrainAltitude(lat, lon, true);
                        if (!body.ocean || ground >= 0)
                        {
                            var crater = NukeCraters.Plan(body, lat, lon, Yield, 70 * Mathf.Pow(Yield, .4f) * settings.sizeScale,
                                Mathf.Max(0, (float)(body.GetAltitude(position) - ground)));
                            if (crater != null) NukeCraters.Add(crater, delay + .15f);
                        }
                    }
                    return;
                }

                NukeCinematic.Spawn(position, Yield, delay, ModuleNukeCloudProfile.FromPart(nukePart));

                if (settings.replaceStockVisuals)
                {
                    blastSound = flashModel = shockModel = blastModel = plumeModel = debrisModel = "";
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[BDNukes]: Error spawning nuke cinematic: " + e);
            }
        }

        /// <summary>
        /// True when the VolumetricExplosions mod should draw the nuclear detonation instead of BDNukes.
        /// auto (the default): BDNukes draws every nuke and VolumetricExplosions keeps all other explosions.
        /// VE's own "nukes" switch is turned off so it leaves the nuclear FX alone; only a VE build without
        /// that switch falls back to the old behaviour (VE owns the nuke when it catches BDArmory explosions,
        /// since it would otherwise draw over the BDNukes cloud). volumetric: VE draws the nukes. bdnukes: as auto,
        /// without the fallback.
        /// </summary>
        static bool VolumetricExplosionsPresent(NukeSettings settings)
        {
            string mode = (settings.volumetricExplosionsCompat ?? "auto").Trim().ToLowerInvariant();
            if (mode == "volumetric") { NukeVEGuard.ReleaseNukes(); return true; }
            if (mode == "bdnukes") { NukeVEGuard.ClaimNukes(); return false; }
            foreach (var asm in AssemblyLoader.loadedAssemblies)
            {
                if (asm == null || asm.assembly == null || asm.name == null ||
                    asm.name.IndexOf("VolumetricExplosions", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (NukeVEGuard.ClaimNukes()) return false;
                // An older VE with no nuke switch: only VE 0.10.0 and later catch BDArmory explosions and lay them
                // out as their own. 0.9.x only replaces the stock ExplosionManager prefabs, which BDArmory never
                // uses, so suppressing the cinematic there would leave the nuke with no cloud at all.
                return VolumetricExplosionsCatchesBdArmory(asm);
            }
            return false;
        }

        /// <summary>
        /// True when the loaded VolumetricExplosions build catches BDArmory explosions and that catch is
        /// switched on. VE 0.10.0+ carries a static bool CatchBDArmory (or BDArmory on the earliest 0.10
        /// builds); 0.9.x has neither and leaves BDArmory's explosions to whoever else will draw them.
        /// Anything unexpected reads as "not caught", so the BDNukes cinematic stays.
        /// </summary>
        static bool VolumetricExplosionsCatchesBdArmory(AssemblyLoader.LoadedAssembly ve)
        {
            try
            {
                Type settingsType = ve.assembly.GetType("VolumetricExplosions.Settings", false);
                if (settingsType == null) return false;
                foreach (string name in new[] { "CatchBDArmory", "BDArmory" })
                {
                    PropertyInfo prop = settingsType.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                    if (prop != null && prop.PropertyType == typeof(bool)) return (bool)prop.GetValue(null, null);
                    FieldInfo field = settingsType.GetField(name, BindingFlags.Public | BindingFlags.Static);
                    if (field != null && field.FieldType == typeof(bool)) return (bool)field.GetValue(null);
                }
                return false;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BDNukes]: could not read VolumetricExplosions' BDArmory switch: " + e.Message + "; keeping the BDNukes cinematic.");
                return false;
            }
        }

        /// <summary>
        /// Adds (warheads - 1) BDArmory explosions across the footprint, each at the original height above the
        /// terrain (or sea), with delays staggered by the bus interval. Every other argument is passed through.
        /// </summary>
        static void SpawnMirv(ModuleMIRVBus bus, Vector3 position, ExplosionSourceType type, string vesselName, string weaponName,
            float delay, float blastRadius, float yield, float thermalShock, bool emp, string blastSound, string flashModel,
            string shockModel, string blastModel, string plumeModel, string debrisModel, string modelPath, string soundPath,
            Part nukePart, Vector3 sourceVelocity, bool bulletHitRegistered)
        {
            var body = FlightGlobals.currentMainBody;
            if (body == null) return;
            double lat = body.GetLatitude(position), lon = body.GetLongitude(position), alt = body.GetAltitude(position);
            double hAbove = alt - GroundAlt(body, lat, lon);
            double radius = body.Radius + Math.Max(0d, alt);
            double cosLat = Math.Max(0.01d, Math.Cos(lat * Math.PI / 180d));

            // warheads the bus released in flight burst where they are; only any still aboard are scattered
            int aboard = bus.warheads - 1, flown = 0;
            var salvo = NukeMirvSalvo.For(nukePart);
            if (salvo != null)
            {
                aboard = salvo.StillAboard;
                foreach (var kv in salvo.Detonate(body, position, Math.Max(0d, hAbove), bus.interval))
                {
                    try
                    {
                        NukeFX.CreateExplosion(kv.Key, type, vesselName, weaponName, delay + kv.Value, blastRadius, yield, thermalShock, emp,
                            blastSound, flashModel, shockModel, blastModel, plumeModel, debrisModel, modelPath, soundPath,
                            nukePart, null, sourceVelocity, bulletHitRegistered);
                        flown++;
                    }
                    catch (Exception e) { Debug.LogError("[BDNukes]: MIRV warhead failed: " + e); }
                }
            }

            var offsets = bus.FootprintOffsets(aboard);
            float d = delay;
            for (int i = 0; i < offsets.Length; i++)
            {
                d += Mathf.Max(0f, bus.interval) * UnityEngine.Random.Range(0.5f, 1.5f);
                double lat2 = Math.Max(-89.9d, Math.Min(89.9d, lat + offsets[i].y / radius * 180d / Math.PI));
                double lon2 = lon + offsets[i].x / (radius * cosLat) * 180d / Math.PI;
                double alt2 = GroundAlt(body, lat2, lon2) + hAbove;
                Vector3 pos2 = body.GetWorldSurfacePosition(lat2, lon2, alt2);
                // the hit part belongs to the first warhead only; one failing RV must not stop the others
                // (or the first warhead's own cinematic, which is spawned after this returns)
                try
                {
                    NukeFX.CreateExplosion(pos2, type, vesselName, weaponName, d, blastRadius, yield, thermalShock, emp,
                        blastSound, flashModel, shockModel, blastModel, plumeModel, debrisModel, modelPath, soundPath,
                        nukePart, null, sourceVelocity, bulletHitRegistered);
                }
                catch (Exception e)
                {
                    Debug.LogError("[BDNukes]: MIRV warhead " + (i + 2) + " failed: " + e);
                }
            }
            Debug.Log($"[BDNukes]: MIRV bus: {flown} released warheads burst where they came down, {offsets.Length} still aboard burst round the impact point, plus the bus's own ({bus.spread:0} m footprint).");
        }

        static double GroundAlt(CelestialBody body, double lat, double lon)
        {
            double g = body.pqsController != null ? body.TerrainAltitude(lat, lon, true) : 0d;
            if (body.ocean && g < 0d) g = 0d;
            return g;
        }
    }

    /// <summary>
    /// Blanking the model paths isn't enough: BDArmory's pooled NukeFX object is itself a model (ModelPath, or
    /// BDArmory/Models/shell/model when that's empty) placed at the burst and pointed up, which showed as a thin
    /// bright vertical streak at ground zero. When we replace the stock visuals, hide its renderers and stop its
    /// emitters; the NukeFX component keeps running, so damage is untouched. Pooled objects are reused, so the
    /// renderers are switched back on when the stock visuals are wanted again.
    /// </summary>
    [HarmonyPatch(typeof(NukeFX), "OnEnable")]
    internal static class Patch_NukeFX_OnEnable_HideStockModel
    {
        static void Postfix(NukeFX __instance)
        {
            try
            {
                if (!HighLogic.LoadedSceneIsFlight || __instance == null) return;
                var s = NukeSettings.Current;
                bool hide = s.enabled && s.replaceStockVisuals;
                foreach (var r in __instance.GetComponentsInChildren<Renderer>(true)) r.enabled = !hide;
                // BDArmory's own point light would double up with the cinematic's
                foreach (var l in __instance.GetComponentsInChildren<Light>(true)) l.enabled = !hide;
                if (!hide) return;
                foreach (var e in __instance.GetComponentsInChildren<KSPParticleEmitter>(true))
                {
                    e.emit = false;
                    var em = e.ps.emission;
                    em.enabled = false;
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[BDNukes]: Error hiding stock nuke model: " + e);
            }
        }
    }
}
