using UnityEngine;

namespace BDNukes
{
    /// <summary>Overlapping wisps along a surface front. All distances are local metres.
    /// Stretch along the circumference and turn the short axis towards the eye so the
    /// edge still has depth at a grazing angle. The mist texture fades on all four sides.</summary>
    internal sealed class NukeSurfaceFront
    {
        public readonly Vector2[] bearings;
        readonly Mesh mesh;
        readonly Vector3[] vertices;
        readonly Color32[] colors;

        public NukeSurfaceFront(int count)
        {
            bearings = new Vector2[count];
            vertices = new Vector3[count * 4];
            colors = new Color32[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[count * 6];
            for (int i = 0; i < count; i++)
            {
                float a = i * (2f * Mathf.PI / count);
                bearings[i] = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                int j = i * 4, k = i * 6;
                uv[j] = Vector2.zero; uv[j+1] = Vector2.right;
                uv[j+2] = Vector2.one; uv[j+3] = Vector2.up;
                triangles[k] = j; triangles[k+1] = j+2; triangles[k+2] = j+1;
                triangles[k+3] = j; triangles[k+4] = j+3; triangles[k+5] = j+2;
            }
            mesh = new Mesh { name = "BDNukesSurfaceFront" };
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
        }

        public static bool FlightView(Camera cam)
        {
            if (cam == null || !HighLogic.LoadedSceneIsFlight || MapView.MapIsEnabled || FlightCamera.fetch == null) return false;
            var target = cam.targetTexture;
            if (target != null && (target.format == RenderTextureFormat.Depth || target.format == RenderTextureFormat.Shadowmap)) return false;
            if (cam == FlightCamera.fetch.mainCamera) return true;
            var cameras = FlightCamera.fetch.cameras;
            if (cameras != null)
                for (int i = 0; i < cameras.Length; i++)
                    if (cam == cameras[i]) return true;
            return false;
        }

        public void Set(int i, Vector3 p, Vector3 eye, float halfLength, float halfWidth, Color color, float extreme)
        {
            Vector2 b = bearings[i];
            Vector3 tangent = new Vector3(b.y, 0f, -b.x);
            Vector3 facing = Vector3.Cross(tangent, eye - p).normalized;
            if (extreme > 0f)
            {
                // Fade the nearest wisps instead of letting the camera cut
                // through kilometre-wide quads as the front passes.
                float limit = .25f * (eye - p).magnitude;
                float k = Mathf.Lerp(1f, Mathf.Clamp01(limit / Mathf.Max(1f, Mathf.Max(halfLength, halfWidth))), extreme);
                halfLength *= k;
                halfWidth *= k;
                color.a *= k;
            }
            Vector3 x = tangent * halfLength, y = facing * halfWidth;
            int j = 4 * i;
            vertices[j] = p - x - y; vertices[j+1] = p + x - y;
            vertices[j+2] = p + x + y; vertices[j+3] = p - x + y;
            colors[j] = colors[j+1] = colors[j+2] = colors[j+3] = color;
        }

        public void Draw(Camera camera, Transform anchor)
        {
            mesh.vertices = vertices;
            mesh.colors32 = colors;
            mesh.RecalculateBounds();
            Graphics.DrawMesh(mesh, anchor.localToWorldMatrix, NukeAssets.Mist, 15, camera, 0, null, false, false);
        }

        public void Destroy() { Object.Destroy(mesh); }
    }
}
