using UnityEngine;

namespace BDNukes
{
    internal partial class NukeCinematic
    {
        Layer arrival;
        float arrivalTime, arrivalStrength, arrivalScale, arrivalGravity;
        Vector3 arrivalOrigin, travel, across, arrivalUp;

        internal void CheckArrival(Camera cam)
        {
            if (!airFx || (soundPlayed && arrivalStrength <= 0f) || body == null || t < 0f || t > life || NukeFXManager.FxTime < spawnTime + delay) return;
            if (!soundPlayed)
            {
                camDist = (cam.transform.position - transform.position).magnitude;
                UpdateAudioAndShake(cam);
            }
            if (arrivalStrength > 0f) UpdateArrival();
        }

        // Sample the ground once, below the listener. Keep the patch in the burst's
        // north-locked local frame so moving the camera cannot tow it along.
        void StartArrival(Camera cam, float airSound)
        {
            if (body.pqsController == null) return;
            Vector3d eye = cam.transform.position;
            double la = body.GetLatitude(eye), lo = body.GetLongitude(eye);
            double height = body.TerrainAltitude(la, lo, true);
            if (body.ocean && height < 0d) return;
            float agl = Mathf.Max(0f, (float)(body.GetAltitude(eye) - height));
            float strength = airSound * Mathf.Sqrt(Mathf.Clamp01(18f * R / (camDist + R))) * (1f - SS(400f, 1800f, agl));
            if (strength < .05f) return;

            Vector3d floor = body.GetWorldSurfacePosition(la, lo, height);
            arrivalOrigin = transform.InverseTransformPoint(floor);
            arrivalUp = transform.InverseTransformDirection((floor - body.position).normalized);
            travel = Vector3.ProjectOnPlane(arrivalOrigin, arrivalUp).normalized;
            if (travel.sqrMagnitude < .5f) travel = Vector3.ProjectOnPlane(Vector3.forward, arrivalUp).normalized;
            across = Vector3.Cross(arrivalUp, travel);
            arrivalGravity = (float)(body.GeeASL * 9.80665);
            arrivalScale = 1f + Mathf.Min(4f, agl / 85f);
            arrivalStrength = strength;
            arrivalTime = t;
            NukeFXManager.AddDustVeil(.42f * strength * (1f - SS(15f, 180f, agl)), Color.Lerp(DustDark, DustLight, .5f));
        }

        void UpdateArrival()
        {
            float age = t - arrivalTime;
            if (age > 4f || !s.precursorDust)
            {
                arrival.SetVisible(false);
                arrivalStrength = 0f;
                return;
            }
            // This layer is at the listener, outside the distant cloud's haze and deck.
            arrival.sizeMul = arrival.alphaMul = 1f;
            int n = arrival.Begin();
            int puffs = (n * 3 + 4) / 5;
            float light = Mathf.Lerp(.32f, 1f, daylight * sunVisCam);
            for (int i = 0; i < n; i++)
            {
                float a = arrival.r0[i], b = arrival.r1[i], d = arrival.r2[i], e = arrival.r3[i];
                bool grit = i >= puffs;
                float angle = grit ? a * 2f * Mathf.PI : (i + .6f * a) * (2f * Mathf.PI / puffs);
                float distance = grit ? 6f + b * 26f : (24f + 55f * b) * arrivalScale;
                float along = distance * Mathf.Cos(angle);
                // The near side (toward the source) lifts first. The delay across
                // the patch follows the same speed as the arriving crack.
                float dt = Mathf.Max(0f, age - along / c);
                float lift, size, alpha;
                Color col;
                if (grit)
                {
                    lift = dt * (5f + 9f * d - .5f * arrivalGravity * dt);
                    size = .12f + .34f * e;
                    alpha = s.debrisTrails ? SS(0f, .45f, lift) * (1f - SS(1.2f, 2.5f, dt)) * (1f - SS(1f, 1.6f, arrivalScale)) : 0f;
                    col = Color.Lerp(new Color(.26f, .18f, .12f), DustDark, b);
                }
                else
                {
                    lift = (1f + dt * (3f + 6f * e)) * arrivalScale;
                    size = (13f + d * 13f + 10f * dt) * arrivalScale;
                    alpha = .62f * SS(0f, .12f, dt) * (1f - SS(.45f, 2.4f + e, dt));
                    col = Color.Lerp(skirtDark, skirtLight, .38f + .55f * e);
                }
                Vector3 offset = travel * (along + dt * (5f + 9f * a)) + across * (distance * Mathf.Sin(angle));
                arrival.Set(i, arrivalOrigin + offset + arrivalUp * lift, size,
                    WithAlpha(col * light, alpha * arrivalStrength * (1f - SS(3.5f, 4f, age))), 360f * e + dt * (grit ? 280f : 23f));
            }
            arrival.End(n);
        }
    }
}
