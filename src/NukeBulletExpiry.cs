using System;
using System.Collections.Generic;
using BDArmory.Bullets;
using BDArmory.Extensions;
using BDArmory.FX;
using HarmonyLib;
using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// A nuclear round that BDArmory removes in flight still has to land somewhere.
    ///
    /// BDArmory kills a bullet silently once its time to live runs out (the weapon's targeting range over the
    /// muzzle speed: ~12 s for the Davy Crockett, less than a lob at long range takes) and the ground far from
    /// the vessel has no colliders to hit anyway. The round simply vanished with no blast. When a nuclear bullet
    /// that has not detonated is killed, its fall is flown out here (gravity only) down to the terrain, and the
    /// burst goes off there when the round would have arrived.
    /// </summary>
    internal static class NukeBulletExpiry
    {
        struct Pending
        {
            public double ut;
            public CelestialBody body;
            public double lat, lon, alt, ground;
            public float yield;
            public string vessel, weapon;
            public Part part;
        }

        static readonly List<Pending> pending = new List<Pending>();
        static float lastBurstTime = -100f;
        static Vector3 lastBurstPos;

        /// <summary>Called for every nuclear explosion: a bullet killed right after one of its own is a normal hit.</summary>
        internal static void NoteExplosion(Vector3 position)
        {
            lastBurstTime = Time.time;
            lastBurstPos = position;
        }

        internal static bool BurstJustHappenedNear(Vector3 pos)
            => Time.time - lastBurstTime < 3f && (pos - lastBurstPos).sqrMagnitude < 300f * 300f;

        /// <summary>Flies a gravity-only fall from pos/vel down to the terrain; false if it never lands in ten minutes.</summary>
        internal static bool PredictImpact(CelestialBody body, Vector3d pos, Vector3d vel, out double lat, out double lon,
            out double ground, out double tof)
        {
            lat = lon = ground = tof = 0d;
            const double dt = 0.5d;
            Vector3d p = pos, v = vel;
            for (double t = 0d; t < 600d; t += dt)
            {
                Vector3d g = FlightGlobals.getGeeForceAtPosition(p);
                Vector3d p2 = p + v * dt + 0.5d * g * dt * dt;
                v += g * dt;
                double la = body.GetLatitude(p2), lo = body.GetLongitude(p2);
                double terrain = body.pqsController != null ? body.TerrainAltitude(la, lo, true) : 0d;
                double surface = body.ocean ? Math.Max(0d, terrain) : terrain;
                if (body.GetAltitude(p2) <= surface)
                {
                    // the crossing is somewhere in this step: bisect for the point
                    Vector3d a = p, b = p2;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3d m = 0.5d * (a + b);
                        double tm = body.pqsController != null ? body.TerrainAltitude(body.GetLatitude(m), body.GetLongitude(m), true) : 0d;
                        if (body.GetAltitude(m) <= (body.ocean ? Math.Max(0d, tm) : tm)) b = m; else a = m;
                    }
                    lat = body.GetLatitude(b);
                    lon = body.GetLongitude(b);
                    double tt = body.pqsController != null ? body.TerrainAltitude(lat, lon, true) : 0d;
                    ground = body.ocean ? Math.Max(0d, tt) : tt;
                    tof = t + dt * (0.5d);
                    return true;
                }
                p = p2;
            }
            return false;
        }

        internal static void Schedule(PooledBullet b)
        {
            var body = FlightGlobals.currentMainBody;
            if (body == null) return;
            double lat, lon, ground, tof;
            if (!PredictImpact(body, (Vector3d)b.currentPosition, (Vector3d)b.currentVelocity, out lat, out lon, out ground, out tof))
            {
                Debug.LogWarning("[BDNukes]: A nuclear round was removed in flight and never comes down within ten minutes; no burst.");
                return;
            }
            object src = AccessTools.Field(typeof(PooledBullet), "sourceWeapon")?.GetValue(b);
            Part part = src as Part ?? (src as PartModule)?.part;
            pending.Add(new Pending
            {
                ut = Planetarium.GetUniversalTime() + tof, body = body, lat = lat, lon = lon, ground = ground, alt = ground,
                yield = Mathf.Max(0.001f, b.tntMass), vessel = b.sourceVesselName ?? "", weapon = part != null ? part.partInfo.title : "Nuclear round", part = part,
            });
            Debug.Log("[BDNukes]: Nuclear round removed in flight (" + b.tntMass.ToString("0.###") + " kt); it lands at " +
                      lat.ToString("F3") + ", " + lon.ToString("F3") + " in " + tof.ToString("F1") + " s and goes off there.");
        }

        internal static void Tick()
        {
            if (pending.Count == 0) return;
            double now = Planetarium.GetUniversalTime();
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (now < p.ut) continue;
                pending.RemoveAt(i);
                try { Detonate(p); }
                catch (Exception e) { Debug.LogError("[BDNukes]: Expired round's burst failed: " + e); }
            }
        }

        static void Detonate(Pending p)
        {
            Vector3d world = p.body.GetWorldSurfacePosition(p.lat, p.lon, p.alt);
            bool near = FlightGlobals.ready && FlightGlobals.ActiveVessel != null && FlightGlobals.currentMainBody == p.body &&
                        (world - FlightGlobals.ActiveVessel.CoMD).magnitude < 60000d;
            if (near)
            {
                float thermal = 650f * Mathf.Pow(p.yield, 1f / 3f);
                NukeFX.CreateExplosion((Vector3)world, ExplosionSourceType.Bullet, p.vessel, p.weapon, 0f, thermal, p.yield, p.yield, true,
                    "BDArmory/Models/explosion/nuke/nukeBoom", "BDArmory/Models/explosion/nuke/nukeFlash",
                    "BDArmory/Models/explosion/nuke/nukeShock", "BDArmory/Models/explosion/nuke/nukeBlast",
                    "BDArmory/Models/explosion/nuke/nukePlume", "BDArmory/Models/explosion/nuke/nukeScatter",
                    "", "", p.part, null, Vector3.zero, true);
            }
            else ModuleNukeRailgun.RemoteDetonation(p.body, p.lat, p.lon, p.ground, p.alt, p.yield);
        }
    }

    /// <summary>Drives the pending bursts of expired rounds while a flight scene is up.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class NukeBulletExpiryRunner : MonoBehaviour
    {
        void Update() { NukeBulletExpiry.Tick(); }
    }

    [HarmonyPatch(typeof(PooledBullet), nameof(PooledBullet.KillBullet))]
    internal static class Patch_PooledBullet_KillBullet
    {
        static void Prefix(PooledBullet __instance)
        {
            try
            {
                var b = __instance;
                if (b == null || !b.nuclear || b.hasDetonated || !HighLogic.LoadedSceneIsFlight || !FlightGlobals.ready) return;
                if (NukeBulletExpiry.BurstJustHappenedNear(b.currentPosition)) return;   // it went off: an ordinary hit
                b.hasDetonated = true;                                                    // handled once, whatever calls KillBullet again
                NukeBulletExpiry.Schedule(b);
            }
            catch (Exception e) { Debug.LogError("[BDNukes]: KillBullet patch failed: " + e); }
        }
    }
}
