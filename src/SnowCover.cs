using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    // Reuse the visible PQS geometry so the blanket follows hills, LOD transitions
    // and crater rims without a second terrain sampler or a planet-wide rebuild.
    internal sealed class SnowCover : MonoBehaviour
    {
        const int MaxTiles = 96;
        readonly List<PQ> nearby = new List<PQ>();
        readonly Stack<PQ> stack = new Stack<PQ>();
        sealed class Tile { public Mesh mesh; public string stamp; }
        readonly Dictionary<PQ,Tile> tiles = new Dictionary<PQ,Tile>();
        readonly List<PQ> stale = new List<PQ>();
        readonly HashSet<PQ> keep = new HashSet<PQ>();
        // test hooks: the old behaviour (drop every tile on any terrain rebuild, hard edge at the tile limit, no depth lift)
        internal static bool Legacy;
        internal static int StatDrawn, StatBuilt, StatDropped;
        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<int> indices = new List<int>();
        readonly List<Color> colors = new List<Color>();
        readonly List<Vector2> uv = new List<Vector2>();
        Material material;
        float nextScan;
        string terrain;
        Vector3 eye, anchorUp, east, north;
        CelestialBody body;
        bool active;

        void OnDestroy()
        {
            foreach (var t in tiles.Values) Destroy(t.mesh);
            if (material != null) Destroy(material);
        }

        float Distance(PQ q) => (q.gameObject.transform.TransformPoint(q.mesh.bounds.center)-eye).sqrMagnitude;
        static bool Visible(PQ q) => q != null && q.isBuilt && q.isVisible && !q.isSubdivided &&
            q.gameObject.activeInHierarchy && q.mesh != null;

        void Scan()
        {
            // Project onto a local tangent plane. A fixed world-space projection
            // collapses to stripes at some longitudes, including the Space Center.
            Vector3 up = ((Vector3d)eye - body.position).normalized;
            if (Vector3.Dot(up, anchorUp) < .98f)
            {
                anchorUp = up;
                east = Vector3.Cross(Mathf.Abs(up.y) < .97f ? Vector3.up : Vector3.right, up).normalized;
                north = Vector3.Cross(up, east);
                terrain = null;
            }
            nearby.Clear();
            foreach (var q in body.pqsController.quads) if (q != null) stack.Push(q);
            while (stack.Count > 0)
            {
                var q = stack.Pop();
                if (q.isSubdivided && q.subNodes != null)
                {
                    foreach (var child in q.subNodes) if (child != null) stack.Push(child);
                }
                else if (Visible(q) && Distance(q) < 18000f*18000) nearby.Add(q);
            }
            nearby.Sort((a,b) => Distance(a).CompareTo(Distance(b)));
            // Tiles that fall just outside the limit stay until they are well outside it, so the edge of the blanket does not
            // flicker as the ranking changes while the camera moves.
            keep.Clear();
            for (int i = 0; i < nearby.Count && i < (Legacy ? MaxTiles : MaxTiles + MaxTiles / 2); i++) keep.Add(nearby[i]);
            if (nearby.Count > MaxTiles) nearby.RemoveRange(MaxTiles, nearby.Count-MaxTiles);
            stale.Clear();
            foreach (var item in tiles)
                if (item.Key == null || (Legacy && terrain != NukeCraters.lastRebuild) || !keep.Contains(item.Key)) stale.Add(item.Key);
            foreach (var q in stale) { if (tiles.TryGetValue(q, out var t)) { Destroy(t.mesh); StatDropped++; } tiles.Remove(q); }
            terrain = NukeCraters.lastRebuild;
        }

        Mesh Blanket(PQ q)
        {
            var source = q.mesh;
            source.GetVertices(verts);
            source.GetTriangles(indices, 0);
            colors.Clear();
            uv.Clear();
            var matrix = q.gameObject.transform.localToWorldMatrix;
            var inverse = matrix.inverse;
            float lift = Mathf.Clamp(source.bounds.size.magnitude*.00012f, .045f, 1.5f);
            for (int i = 0; i < verts.Count; ++i)
            {
                Vector3 world = matrix.MultiplyPoint3x4(verts[i]);
                Vector3d radial = (Vector3d)world - body.position;
                double h = radial.magnitude - body.Radius;
                Vector3 up = radial.normalized;
                verts[i] += inverse.MultiplyVector(up*lift);
                var p = new Vector2((float)Vector3d.Dot(radial, east), (float)Vector3d.Dot(radial, north)) * .0025f;
                float noise = Mathf.PerlinNoise(p.x, p.y);
                float alpha = Mathf.Clamp01((float)h*.25f)*(.7f+.3f*noise);
                colors.Add(new Color(.82f,.91f,1,alpha));
                uv.Add(p);
            }
            var mesh = new Mesh { name = "BDNukes snow" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0,uv);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            return mesh;
        }

        public void Draw(CelestialBody b, Vector3 camera, float snow, float light)
        {
            active = snow > .04f && b.pqsController != null && b.pqsController.quads != null;
            if (!active) return;
            if (material == null) material = NukeAssets.MakeDecalMaterial(false);
            eye = camera;
            if (Time.unscaledTime >= nextScan || body != b || terrain != NukeCraters.lastRebuild)
            {
                body = b;
                Scan();
                nextScan = Time.unscaledTime + .5f;
            }
            int budget = 4;
            foreach (var q in nearby)
            {
                if (!Visible(q)) continue;
                if (tiles.TryGetValue(q, out var have))
                {
                    // a changed terrain rebuilds the tile in place: the old blanket keeps showing until the new one is ready
                    if (Legacy || have.stamp == terrain) continue;
                    Destroy(have.mesh); have.mesh = Blanket(q); have.stamp = terrain; StatBuilt++;
                }
                else { tiles.Add(q, new Tile { mesh = Blanket(q), stamp = terrain }); StatBuilt++; }
                if (--budget == 0) break;
            }
            material.SetColor("_TintColor", new Color(light*.67f,light*.67f,light*.67f,.7f*snow));
        }

        void LateUpdate()
        {
            StatDrawn = 0;
            if (!active) return;
            foreach (var item in tiles)
            {
                var q = item.Key;
                if (!Visible(q)) continue;
                var m = q.gameObject.transform.localToWorldMatrix;
                if (!Legacy && body != null)
                {
                    // Depth precision falls with the square of the distance, so a fixed 5 cm blanket z-fights with the ground
                    // (a flashing pattern) from a few hundred metres. Lift each tile in proportion to that.
                    Vector3 centre = q.gameObject.transform.TransformPoint(q.mesh.bounds.center);
                    float d2 = (centre - eye).sqrMagnitude;
                    float extra = Mathf.Clamp(d2 * 5e-8f - .04f, 0f, 2.5f);
                    if (extra > 0f) m = Matrix4x4.Translate(((Vector3d)centre - body.position).normalized * extra) * m;
                }
                Graphics.DrawMesh(item.Value.mesh, m, material, 15, null, 0, null, false, false);
                StatDrawn++;
            }
        }
    }
}
