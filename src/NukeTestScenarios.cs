using System;
using BDArmory.Extensions;
using BDArmory.FX;
using UnityEngine;

namespace BDNukes
{
    // Use the same BDArmory and strike interfaces as the in-game probe. No synthetic effects or inventory edits.
    internal static class NukeTestScenarios
    {
        internal enum Burst { Air, Land, Water }

        // Great-circle offset along the projected nose. A vertical rocket uses its surface track or north.
        static Vector3d Heading(Vessel vessel, Vector3d up)
        {
            Vector3d forward = vessel.ReferenceTransform != null ? (Vector3d)vessel.ReferenceTransform.up : vessel.north;
            Vector3d tangent = forward - up * Vector3d.Dot(forward, up);
            if (tangent.sqrMagnitude < 0.001)
            {
                tangent = vessel.srf_velocity - up * Vector3d.Dot(vessel.srf_velocity, up);
                if (tangent.sqrMagnitude < 1) tangent = vessel.north;
            }
            if (tangent.sqrMagnitude < 1e-8)
                tangent = Vector3d.Cross(up, Math.Abs(up.y) < 0.9 ? Vector3d.up : Vector3d.right);
            return tangent.normalized;
        }

        internal static string BurstPoint(Vessel vessel, Burst kind, double distance, float kt, out Vector3d point)
        {
            point = default;
            var body = vessel.mainBody;
            if (!NukeSettings.Current.enabled) return "Enable cinematic effects in Burst effects first.";
            if (!body.hasSolidSurface || body.pqsController == null) return "This body has no terrain.";
            if (kind == Burst.Air && !body.atmosphere) return "An air burst needs an atmosphere.";
            if (kind == Burst.Water && !body.ocean) return "This body has no ocean.";
            if (kind == Burst.Water && !NukeSettings.Current.waterBursts) return "Enable waterBursts in Settings.cfg first.";
            Vector3d up = (vessel.CoMD - body.position).normalized;
            double angle = distance / body.Radius;
            if (angle >= Math.PI / 2) return "Reduce the distance for this small world.";
            Vector3d ahead = body.position + body.Radius * (up * Math.Cos(angle) + Heading(vessel, up) * Math.Sin(angle));
            double lat = body.GetLatitude(ahead), lon = body.GetLongitude(ahead);
            double terrain = body.TerrainAltitude(lat, lon, true);
            bool ocean = body.ocean && terrain < 0;
            if (kind == Burst.Water && !ocean) return "Land ahead. Change heading or distance to reach water.";
            if (kind == Burst.Land && ocean) return "Ocean ahead. Change heading or distance to reach land.";
            double altitude = ocean ? 0 : terrain;
            if (kind == Burst.Air)
            {
                // Stay above the cinematic water-surface regime even at high yields.
                altitude += Math.Max(1500, 1.2 * 70 * Math.Pow(kt, .4) * NukeSettings.Current.sizeScale);
                if (altitude >= body.atmosphereDepth) return "Choose a smaller yield to fit in the atmosphere.";
            }
            else altitude += 1;
            point = body.GetWorldSurfacePosition(lat, lon, altitude);
            return null;
        }

        internal static void Detonate(Vector3d point, float kt)
        {
            NukeFX.CreateExplosion((Vector3)point, ExplosionSourceType.Missile, "BDNukes", "Test burst", 0f,
                3000f, kt, 1f, false, "", "", "", "", "", "", "", "", null, null, Vector3.zero, false);
        }

        internal static string RailgunTarget(Vessel vessel, CelestialBody body, out ModuleNukeRailgun gun, out StrikeTarget target)
        {
            gun = null;
            target = default;
            if (body == null || !body.hasSolidSurface || body.pqsController == null) return "Choose a body with a surface.";
            foreach (var part in vessel.parts)
            {
                var candidate = part.FindModuleImplementing<ModuleNukeRailgun>();
                if (candidate == null) continue;
                gun = candidate;
                if (gun.IsReady) break;
            }
            if (gun == null) return "Fit a nuclear railgun to the active vessel.";
            // The sub-vessel point on the chosen body faces the launcher.
            target = new StrikeTarget { body = body, lat = body.GetLatitude(vessel.CoMD), lon = body.GetLongitude(vessel.CoMD), name = body.bodyName };
            return ((IStrikeWeapon)gun).CanReach(target, out string why, out _) ? null : why;
        }

        internal static string AsteroidCheck(Vessel vessel, out double radius)
        {
            radius = 0;
            var body = vessel.mainBody;
            if (body == Planetarium.fetch.Sun || !body.hasSolidSurface) return "Choose a solid world for the asteroid test.";
            radius = body.Radius + Math.Max(vessel.altitude + 50000, body.atmosphereDepth + 50000);
            if (radius >= body.sphereOfInfluence) return "Move closer to this world to leave room for the orbit.";
            return null;
        }

        internal static string SpawnAsteroid(Vessel vessel, bool threat)
        {
            string reason = AsteroidCheck(vessel, out double radius);
            if (reason != null) return reason;
            var body = vessel.mainBody;
            Vector3d up = (vessel.CoMD - body.position).normalized;
            // Start at apoapsis above the observer. A low periapsis registers as a threat with O.D.I.N.
            double periapsis = threat ? 0.95 * body.Radius : radius;
            double speed = Math.Sqrt(body.gravParameter * (2 / radius - 2 / (radius + periapsis)));
            var orbit = new Orbit();
            orbit.UpdateFromStateVectors((up * radius).xzy, (Heading(vessel, up) * speed).xzy, body, Planetarium.GetUniversalTime());
            string name = DiscoverableObjectsUtil.GenerateAsteroidName();
            const double lifetime = 30 * 21600;
            var rock = DiscoverableObjectsUtil.SpawnAsteroid(name, orbit, (uint)UnityEngine.Random.Range(1, int.MaxValue),
                UntrackedObjectClass.C, lifetime, lifetime);
            return rock == null ? "KSP could not spawn the asteroid." : "Spawned " + name + " (class C).";
        }
    }
}
