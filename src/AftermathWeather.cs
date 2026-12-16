using System;
using UnityEngine;
using Layer = BDNukes.NukeCinematic.Layer;

namespace BDNukes
{
    // One camera-relative renderer per scene. Particle buffers are shared across all
    // sites. Positions derive from UT so a reload never starts a storm from scratch.
    [DefaultExecutionOrder(31000)]
    internal sealed class AftermathWeather : MonoBehaviour
    {
        GameObject root;
        Layer flakes, clouds, mist, rocks;
        SnowCover cover;
        LineRenderer bolt;
        Mesh shard;
        Material rockMaterial;
        CelestialBody body;
        float nextFrame;
        Vector3 eye, up, east, north;
        float daylight;

        void OnDestroy()
        {
            if (root != null) Destroy(root);
            if (shard != null) Destroy(shard);
            if (rockMaterial != null) Destroy(rockMaterial);
        }

        void Hide()
        {
            if (root != null && root.activeSelf) root.SetActive(false);
        }

        void LateUpdate()
        {
            bool spaceCenter = HighLogic.LoadedScene == GameScenes.SPACECENTER;
            if (!NukeAftermath.Enabled || NukeAftermath.Records.Count == 0 ||
                (!spaceCenter && (!HighLogic.LoadedSceneIsFlight || !FlightGlobals.ready || MapView.MapIsEnabled)))
            { Hide(); return; }
            var cam = spaceCenter ? Camera.main : FlightCamera.fetch?.mainCamera;
            body = spaceCenter ? Planetarium.fetch?.Home : FlightGlobals.currentMainBody;
            if (body == null || cam == null) { Hide(); return; }
            eye = cam.transform.position;
            double alt = body.GetAltitude(eye);
            if (alt > 100000 || alt < -50) { Hide(); return; }
            if (root != null) root.transform.position = eye;
            if (Time.unscaledTime < nextFrame) return;
            nextFrame = Time.unscaledTime + 1f / 30;
            double now = NukeAftermath.Now;
            float winter = NukeAftermath.WinterStrength(body);
            AftermathRecord ring = null;
            AftermathRecord site = null;
            float nearest = 90000 * 90000f;
            foreach (var r in NukeAftermath.Records)
            {
                if (r.body != body.bodyName || now < r.ut || (r.endUT > 0 && now >= r.endUT)) continue;
                if (r.kind == "ring" && NukeAftermath.Options.ejecta) ring = r;
                if (!(r.kind == "sea" && NukeAftermath.Options.waves || r.kind == "residue" && NukeAftermath.Options.weather)) continue;
                float d = ((Vector3)body.GetWorldSurfacePosition(r.lat, r.lon, r.alt) - eye).sqrMagnitude;
                if (d < nearest || (d == nearest && r.kind == "sea")) { nearest = d; site = r; }
            }
            if (site == null && ring == null && winter <= 0) { Hide(); return; }
            if (root == null)
            {
                flakes = rocks = null;
                NukeAssets.Init();
                root = new GameObject("BDNukes_Aftermath");
                root.transform.position = eye;
                clouds = new Layer(root.transform, "Storm", NukeAssets.Smoke, 100, 739, false);
                mist = new Layer(root.transform, "Haze", NukeAssets.Mist, 48, 278, false);
                cover = root.AddComponent<SnowCover>();
            }
            root.SetActive(true);
            up = ((Vector3d)eye - body.position).normalized;
            east = Vector3.Cross(body.transform.up, up);
            if (east.sqrMagnitude < 1e-6f) east = Vector3.Cross(Vector3.right, up);
            east.Normalize();
            north = Vector3.Cross(up, east);
            daylight = .16f + .84f * Mathf.Clamp01((Vector3.Dot(up, (Vector3)(Planetarium.fetch.Sun.position - body.position).normalized) + .08f) * 4);
            float clock = (float)(now % 65536);
            bool snow = winter > .01f && alt < 6500 && NukeAftermath.Options.snow &&
                AftermathClimate.Snow(body.ocean, body.atmosphereContainsOxygen, body.GetTemperature(0));
            Snow(clock, snow ? winter : 0);
            cover.Draw(body, eye, snow ? winter : 0, daylight);
            Sky(clock, winter, site, site == null ? 0 : (float)(now - site.ut), (float)alt);
            Ring(ring, now);
        }

        void Snow(float t, float strength)
        {
            if (strength == 0) { flakes?.SetVisible(false); return; }
            if (flakes == null) flakes = new Layer(root.transform, "Snow", NukeAssets.Mist, 1200, 479, false);
            flakes.SetVisible(true);
            flakes.Begin();
            int n = (int)(flakes.Count * strength * (NukeSettings.Current.quality == NukeQuality.Low ? .45f : 1));
            float gust = 1.3f * Mathf.Sin(t * .52f);
            for (int i = 0; i < n; ++i)
            {
                float p = flakes.r3[i], phase = p * 6.28f;
                float x = Mathf.Repeat(flakes.r0[i]*32 + t*(2+p) + gust + .34f*Mathf.Sin(1.8f*t+phase), 32)-16;
                float y = Mathf.Repeat(flakes.r1[i]*24 - t*(1.4f+1.7f*p), 24)-12;
                float z = Mathf.Repeat(flakes.r2[i]*32 + .6f*t + .4f*Mathf.Cos(t+phase), 32)-16;
                Vector3 delta = east*x + up*y + north*z;
                float edge = Mathf.Clamp01((15 - delta.magnitude)*.3f) * Mathf.Clamp01(delta.sqrMagnitude - .3f);
                flakes.Set(i, delta, .038f + .09f*p, new Color(.87f*daylight, .94f*daylight, daylight, edge*.94f), phase*60);
            }
            flakes.End(n);
        }

        void Sky(float t, float winter, AftermathRecord site, float age, float alt)
        {
            clouds.Begin();
            mist.Begin();
            int c = 0, m = 0;
            float pulse = t % 14.7f;
            bool flash = winter > .33f && (pulse < .09f || pulse > .17f && pulse < .28f);
            if (bolt != null) bolt.enabled = flash;
            if (winter > 0)
            {
                float baseHeight = Mathf.Min(2800, (float)body.atmosphereDepth * .18f) - alt;
                bool dusty = !body.atmosphereContainsOxygen;
                var shade = dusty ? new Color(.49f,.31f,.21f) : new Color(.23f,.29f,.37f);
                for (int i = 0; i < 58; i++)
                {
                    float a = 2.4f*i + .003f*t, r = Mathf.Sqrt(clouds.r0[i])*13500;
                    Vector3 v = (east*Mathf.Cos(a)+north*Mathf.Sin(a))*r + up*(baseHeight+clouds.r1[i]*1700);
                    var color = shade * (daylight*(.66f+.7f*clouds.r2[i]) + (flash ? 1.1f : 0));
                    color.a = winter*.58f;
                    clouds.Set(c++, v, 4800+4300*clouds.r3[i], color, a*57);
                }
                for (int i = 0; i < 18; ++i)
                {
                    float a = i*2.4f;
                    Vector3 v = (east*Mathf.Cos(a)+north*Mathf.Sin(a))*4200 + up*(baseHeight-1900);
                    var fog = Color.Lerp(shade, Color.white, .52f)*daylight;
                    fog.a = .3f*winter;
                    mist.Set(m++, v, 8200, fog, 0);
                }
                if (flash) Lightning(baseHeight, Mathf.Floor(t/14.7f));
            }
            if (site != null)
            {
                bool sea = site.kind == "sea";
                Vector3 center = (Vector3)body.GetWorldSurfacePosition(site.lat, site.lon, sea ? 0 : site.alt) - eye;
                float scale = Mathf.Clamp(Mathf.Pow(site.W / 1000, .28f), .35f, 3);
                float fade = Mathf.Clamp01(age/(sea ? 3 : 75)) * Mathf.Clamp01(1-age/(float)(site.endUT-site.ut));
                float spread = scale*(sea ? 250+Mathf.Min(age,120)*12 : 750+Mathf.Min(age,2400)*3);
                for (int i = 0; i < 42; i++)
                {
                    float a = i*2.4f + age*.001f, h = clouds.r1[i];
                    float drift = sea ? 0 : Mathf.Min(age,3600)*(1+3*h);
                    Vector3 v = center + (east*Mathf.Cos(a)+north*Mathf.Sin(a))*spread*clouds.r0[i] +
                        up*spread*(.12f+h*(sea ? .75f : .42f)) + east*drift;
                    var col = (sea ? new Color(.8f,.89f,.94f) : Color.Lerp(new Color(.38f,.29f,.22f),new Color(.16f,.16f,.18f),h))*daylight;
                    col.a = fade*(sea ? .27f : .22f);
                    clouds.Set(c++, v, spread*(.55f+clouds.r2[i]), col, a*57);
                }
            }
            clouds.End(c);
            mist.End(m);
        }

        void Lightning(float height, float seed)
        {
            if (bolt == null)
            {
                bolt = new GameObject("Sheet lightning").AddComponent<LineRenderer>();
                bolt.transform.SetParent(root.transform, false);
                bolt.useWorldSpace = false;
                bolt.sharedMaterial = NukeAssets.Bolt;
                bolt.positionCount = 21;
                bolt.startWidth = 16; bolt.endWidth = 3;
                bolt.startColor = bolt.endColor = new Color(.67f,.81f,1);
            }
            Vector3 origin = (north*Mathf.Sin(seed)+east*Mathf.Cos(seed))*3300;
            for (int i = 0; i <= 20; i++)
                bolt.SetPosition(i, origin + up*(height-i*120) + east*(i*23 + 125*Mathf.Sin(seed+i*4.2f)));
        }

        void Ring(AftermathRecord ring, double now)
        {
            if (ring == null) { rocks?.SetVisible(false); return; }
            if (rocks == null)
            {
                rocks = new Layer(root.transform, "Orbital ejecta", NukeAssets.Mist, 384, 982, false);
                rocks.rend.renderMode = ParticleSystemRenderMode.Mesh;
                // Eight irregular faces keep the whole orbital band below 3,100 triangles.
                shard = new Mesh { name = "Regolith fragment" };
                shard.vertices = new[] { new Vector3(.1f,.5f,0), new Vector3(0,-.38f,.1f),
                    new Vector3(.6f,0,0), new Vector3(.1f,.1f,.37f), new Vector3(-.54f,0,0), new Vector3(0,0,-.28f) };
                shard.triangles = new[] { 0,3,2, 0,4,3, 0,5,4, 0,2,5, 1,2,3, 1,3,4, 1,4,5, 1,5,2 };
                shard.RecalculateNormals();
                rocks.rend.mesh = shard;
                rockMaterial = new Material(Shader.Find("KSP/Diffuse") ?? Shader.Find("Standard"))
                    { color = new Color(.38f,.35f,.31f) };
                rocks.rend.sharedMaterial = rockMaterial;
            }
            rocks.SetVisible(true);
            rocks.Begin();
            Vector3 a = (body.GetWorldSurfacePosition(ring.lat, ring.lon, 0) - body.position).normalized;
            Vector3 b = Vector3.Cross(body.transform.up, a).normalized;
            if (b.sqrMagnitude < .01f) b = Vector3.forward;
            Vector3 normal = Vector3.Cross(a, b);
            int n = 0;
            double age = now - ring.ut;
            float dispersal = (float)(1 - Math.Exp(-age / 8));
            float plume = dispersal * (float)Math.Exp(-age / 90);
            for (int i = 0; i < rocks.Count; i++)
            {
                double radius = body.Radius + 16000 + rocks.r0[i]*5000;
                double angle = age*Math.Sqrt(body.gravParameter/(radius*radius*radius)) +
                    (rocks.r1[i]-.5)*6.283*Math.Min(1, age/2400);
                radius -= (radius-body.Radius-ring.alt)*Math.Exp(-age/(18+85*rocks.r3[i]));
                Vector3 pos = (Vector3)(body.position - eye) + (a*(float)Math.Cos(angle)+b*(float)Math.Sin(angle))*(float)radius
                    + normal*(rocks.r2[i]-.5f)*2100*Mathf.Clamp01((float)age/30);
                // A widening fan of ejecta settles into the orbital band. Vary
                // spin and size independently of the orbital positions.
                float az = rocks.r2[i]*6.283f;
                pos += (b*Mathf.Cos(az)+normal*Mathf.Sin(az)) * (plume*(600+6100*rocks.r0[i]));
                if (pos.sqrMagnitude > 60000f*60000) continue;
                float scale = 9 + 92 * Mathf.Pow(rocks.r1[i], 3);
                rocks.Set(n++, pos, scale*dispersal, Color.gray, (float)(age*(4+rocks.r0[i]*24)%360)+az*57);
            }
            rocks.End(n);
        }
    }
}
