using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace BDNukes
{
    // Back-to-front volume slicing, using the stock alpha shader. The density is
    // shared by the moving storm deck and local plumes. No editor bundle required.
    internal sealed class WinterVolume : MonoBehaviour
    {
        const int Count = WinterDensity.Depth;
        static Task<byte[][]> bake;
        readonly Texture2D[] slices = new Texture2D[Count];
        readonly Material[] sky = new Material[Count], column = new Material[Count];
        int uploaded;
        Mesh deck, plume, veil;
        Material fog;
        CelestialBody anchorBody;
        Vector3d anchor;
        Vector3 tangent, across, axis;
        float span;

        public AftermathRecord Site { get; set; }

        bool Ready()
        {
            if (uploaded == Count) return true;
            if (bake == null) bake = Task.Run(WinterDensity.Bake);
            if (!bake.IsCompleted) return false;
            if (bake.IsFaulted) { Debug.LogError("[BDNukes]: Winter volume failed: " + bake.Exception); enabled = false; return false; }
            int end = Mathf.Min(uploaded+3, Count);
            for (; uploaded < end; ++uploaded)
            {
                var tex = new Texture2D(WinterDensity.Size, WinterDensity.Size, TextureFormat.RGBA32, true, true)
                    { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 2 };
                tex.SetPixelData(bake.Result[uploaded], 0);
                tex.Apply(true,true);
                slices[uploaded] = tex;
                sky[uploaded] = new Material(NukeAssets.Mist) { mainTexture = tex };
                column[uploaded] = new Material(NukeAssets.Mist) { mainTexture = tex };
            }
            return uploaded == Count;
        }

        void OnDestroy()
        {
            for (int i = 0; i < uploaded; ++i)
            {
                Destroy(sky[i]); Destroy(column[i]); Destroy(slices[i]);
            }
            if (deck != null) Destroy(deck);
            if (plume != null) Destroy(plume);
            if (veil != null) Destroy(veil);
            if (fog != null) Destroy(fog);
        }

        // A curved grid with a feathered outer boundary. The weather deck follows
        // the body's curvature. The local plume has a narrower, ragged footprint.
        static Mesh Grid(float bend, bool local)
        {
            const int N = 48, S = N+1;
            var verts = new Vector3[S*S];
            var uv = new Vector2[S*S];
            var colors = new Color[S*S];
            var tri = new int[N*N*6];
            int n = 0;
            for (int i = 0; i < verts.Length; i++)
            {
                float x = (i%S)*2f/N-1, z = (i/S)*2f/N-1;
                float r2 = x*x+z*z;
                float edge = local ? Mathf.Clamp01((1-r2)*1.4f) : Mathf.Clamp01((1-r2)*2);
                float billow = local ? 0 : 420*(Mathf.PerlinNoise(8+x*6,8+z*6)-.5f) +
                    180*(Mathf.PerlinNoise(17+x*15,17+z*15)-.5f);
                verts[i] = new Vector3(x, -bend*r2+billow, z);
                uv[i] = new Vector2(x,z);
                colors[i] = new Color(1,1,1,edge*edge*(3-2*edge));
                if (i%S == N || i/S == N) continue;
                tri[n++] = i; tri[n++] = i+S; tri[n++] = i+1;
                tri[n++] = i+1; tri[n++] = i+S; tri[n++] = i+S+1;
            }
            var mesh = new Mesh { name = "BDNukes density section", vertices = verts, uv = uv, colors = colors, triangles = tri };
            mesh.UploadMeshData(true);
            return mesh;
        }

        // At grazing angles, integrate a short horizontal path through the
        // suspension. This also softens the horizon when flying inside the deck.
        void Haze(Vector3 eye, Quaternion rotation, float inside, float opacity, Color tint)
        {
            if (veil == null)
            {
                const int N = 64;
                var vertices = new Vector3[(N+1)*7];
                var colors = new Color[vertices.Length];
                var faces = new int[N*6*6];
                int n = 0;
                for (int i = 0; i <= N; ++i)
                {
                    float a = i*2*Mathf.PI/N;
                    for (int j = 0; j < 7; ++j)
                    {
                        int p = i*7+j;
                        float y = (j-3)/3f;
                        vertices[p] = new Vector3(Mathf.Cos(a),y*Mathf.Abs(y),Mathf.Sin(a));
                        colors[p] = new Color(1,1,1,Mathf.Exp(-5*y*y));
                        if (i == N || j == 6) continue;
                        faces[n++] = p; faces[n++] = p+7; faces[n++] = p+1;
                        faces[n++] = p+7; faces[n++] = p+8; faces[n++] = p+1;
                    }
                }
                veil = new Mesh { name = "Suspended ash", vertices = vertices, colors = colors, triangles = faces };
                fog = new Material(NukeAssets.Mist) { mainTexture = Texture2D.whiteTexture, renderQueue = 2980 };
            }
            float radius = Mathf.Lerp(6000,450,inside);
            fog.SetColor("_TintColor",new Color(tint.r*.5f,tint.g*.5f,tint.b*.5f,opacity*.5f));
            Graphics.DrawMesh(veil,Matrix4x4.TRS(eye,rotation,new Vector3(radius,radius*(.85f+inside),radius)),
                fog,0,null,0,null,ShadowCastingMode.Off,false);
        }

        void LateUpdate()
        {
            if (!NukeAftermath.Enabled) return;
            var cam = HighLogic.LoadedSceneIsFlight ? FlightCamera.fetch?.mainCamera : Camera.main;
            var body = HighLogic.LoadedSceneIsFlight ? FlightGlobals.currentMainBody : Planetarium.fetch?.Home;
            if (cam == null || body == null || !body.atmosphere || !Ready()) return;
            Vector3 eye = cam.transform.position;
            Vector3d radial = (Vector3d)eye - body.position;
            Vector3 up = radial.normalized;
            float altitude = (float)(radial.magnitude - body.Radius);
            float strength = NukeAftermath.WinterStrength(body);
            if (anchorBody != body || Vector3.Dot(axis,up) < .97f)
            {
                anchorBody = body;
                axis = up;
                anchor = radial.normalized * body.Radius;
                tangent = Vector3.Cross(Mathf.Abs(axis.y) < .96f ? Vector3.up : Vector3.right, axis).normalized;
                across = Vector3.Cross(tangent,axis);
                span = Mathf.Min(42000, (float)body.Radius*.17f);
                if (deck != null) Destroy(deck);
                deck = Grid(span*span/(2*(float)body.Radius), false);
                if (plume == null) plume = Grid(0,true);
            }
            Vector3 x = Vector3.ProjectOnPlane(tangent,up).normalized, z = Vector3.Cross(x,up);
            var rotation = Quaternion.LookRotation(z,up);
            float day = .14f+.86f*Mathf.Clamp01((Vector3.Dot(up,(Vector3)(Planetarium.fetch.Sun.position-body.position).normalized)+.12f)*3.5f);
            double now = NukeAftermath.Now;
            float pulse = (float)(now%14.7);
            if (strength > .33f && (pulse < .09f || pulse > .17f && pulse < .28f)) day += .85f;
            int step = NukeSettings.Current.quality == NukeQuality.Low ? 2 : 1;
            if (strength > 0)
            {
                float depth = Mathf.Min(3900,(float)body.atmosphereDepth*.12f);
                float floor = Mathf.Min(1700,depth*.7f);
                float highFade = 1-Mathf.InverseLerp(18000,65000,altitude);
                Vector3d offset = radial.normalized * body.Radius - anchor;
                var uv = new Vector2((float)Vector3d.Dot(offset,tangent), (float)Vector3d.Dot(offset,across))/13800;
                Color shade = body.atmosphereContainsOxygen ? new Color(.78f,.84f,.95f) : new Color(.94f,.66f,.44f);
                float inDeck = Mathf.Clamp01(1.65f-Mathf.Abs((altitude-floor)/depth-.5f)*3);
                Haze(eye,rotation,inDeck,strength*highFade*(.42f+.57f*inDeck),shade*(day*.62f));
                // Keep the shear bounded even after years of time warp. Every
                // level shares the same prevailing wind and a small height offset.
                float shear = .047f * (float)System.Math.Sin(now*.0028);
                var prevailing = new Vector2((float)(now*.00062%1), (float)(now*.00017%1));
                for (int k = 0; k < Count; k += step)
                {
                    float h = (k+.5f)/Count, y = floor+depth*h-altitude;
                    var wind = prevailing + new Vector2(shear*h, .022f*h);
                    Draw(deck, sky[k], eye+up*y, rotation, span, span/13800, uv-wind,
                         shade*day, strength*highFade*.27f*step, Mathf.Abs(y)/depth);
                }
            }
            var closest = Site;
            if (closest == null || closest.body != body.bodyName || closest.ut > now || closest.endUT <= now) return;
            bool sea = closest.kind == "sea";
            float age = (float)(now-closest.ut);
            float fade = Mathf.Clamp01(age/(sea ? 4 : 90)) * Mathf.Clamp01(1-age/(float)(closest.endUT-closest.ut));
            float radius = Mathf.Clamp(Mathf.Pow(closest.W/1000,.28f),.35f,3) *
                (sea ? 320+Mathf.Min(age,120)*11 : 900+Mathf.Min(age,2400)*3);
            Vector3 origin = body.GetWorldSurfacePosition(closest.lat,closest.lon,sea ? 0 : closest.alt);
            for (int k = 0; k < Count; k += step)
            {
                float h = (k+.5f)/Count;
                float width = radius*(sea ? 1.15f-.48f*h : .74f+.8f*h);
                var center = origin + up*radius*h*(sea ? 1.17f : .77f) + x*Mathf.Min(age,3000)*(.45f+1.3f*h);
                var color = sea ? new Color(.85f,.93f,1) : new Color(.69f,.6f,.54f);
                Draw(plume,column[k],center,rotation,width,.41f,new Vector2(.5f-age*.0006f,.5f),
                     color*day, fade*step*(sea ? .2f : .052f), Mathf.Abs(Vector3.Dot(center-eye,up))/radius);
            }
        }

        static void Draw(Mesh mesh, Material m, Vector3 center, Quaternion rotation, float radius,
            float scale, Vector2 offset, Color color, float opacity, float distance)
        {
            if (opacity < .001f) return;
            m.renderQueue = 2960 - Mathf.Min(48, (int)(distance*Count));
            m.mainTextureScale = new Vector2(scale,scale);
            m.mainTextureOffset = offset;
            m.SetColor("_TintColor",new Color(color.r*.5f,color.g*.5f,color.b*.5f,opacity*.5f));
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(center,rotation,new Vector3(radius,1,radius)),
                m, 0, null, 0, null, ShadowCastingMode.Off, false);
        }
    }
}
