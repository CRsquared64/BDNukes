using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    internal static partial class NukeMoonDebris
    {
        // All geometry here is in moon radii. Both owners of an edge use the very
        // same displaced samples, including the light drawn on the intact moon.
        const int EdgeSteps = 16, CrustSteps = 5;
        const float CrackWidth = 0.019f, SurfaceLift = 1.025f;
        const float ShockSeconds = 2.4f, FlashSeconds = 0.38f;

        sealed class Plate
        {
            public Vector3 site;
            public readonly List<Face> faces = new List<Face>();
            public readonly List<Vector3[]> edges = new List<Vector3[]>();
        }

        struct Face
        {
            public Vector3 a, b, c, normal;
            public float shade;
            public bool wall;

            public Face(Vector3 a, Vector3 b, Vector3 c, bool wall, float shade)
            {
                this.a = a; this.b = b; this.c = c;
                this.wall = wall; this.shade = shade;
                normal = wall ? Vector3.Cross(b - a, c - a).normalized : (a + b + c).normalized;
            }
        }

        // Spherical Voronoi vertices are outward normals of the convex hull
        // triangles. With only twenty sites it is cheap to test every triple once.
        static Plate[] MakePlates(int seed)
        {
            var rng = new System.Random(seed ^ 0x581dab);
            var plates = new Plate[Chunks];
            var ends = new Vector3[Chunks, Chunks];
            for (int i = 0; i < Chunks; i++)
            {
                float y = 1f - (2f * i + 1f) / Chunks, r = Mathf.Sqrt(1f - y * y);
                float a = i * 2.399963f;
                var p = new Vector3(r * Mathf.Cos(a), y, r * Mathf.Sin(a));
                plates[i] = new Plate { site = (p + (Vector3)RandUnit(rng) * 0.24f).normalized };
            }
            for (int i = 0; i < Chunks; i++)
            for (int j = i + 1; j < Chunks; j++)
            for (int k = j + 1; k < Chunks; k++)
            {
                Vector3 p = plates[i].site;
                Vector3 n = Vector3.Cross(plates[j].site - p, plates[k].site - p).normalized;
                if (Vector3.Dot(n, p) < 0f) n = -n;
                bool hull = true;
                for (int m = 0; m < Chunks; m++)
                    if (m != i && m != j && m != k && Vector3.Dot(n, plates[m].site - p) > 0f) { hull = false; break; }
                if (!hull) continue;
                Join(plates, ends, i, j, n, rng);
                Join(plates, ends, j, k, n, rng);
                Join(plates, ends, i, k, n, rng);
            }
            return plates;
        }

        static Vector3[] Fault(Vector3 a, Vector3 b, System.Random rng)
        {
            var path = new Vector3[EdgeSteps + 1];
            path[0] = a; path[EdgeSteps] = b;
            for (int step = EdgeSteps / 2; step > 0; step /= 2)
            for (int j = step; j < EdgeSteps; j += 2 * step)
            {
                Vector3 l = path[j - step], r = path[j + step];
                float shift = ((float)rng.NextDouble() - 0.5f) * 0.32f;
                path[j] = ((l + r).normalized + Vector3.Cross(l, r) * shift).normalized;
            }
            return path;
        }

        static void Join(Plate[] plates, Vector3[,] ends, int i, int j, Vector3 n, System.Random rng)
        {
            Vector3 start = ends[i, j];
            if (start.sqrMagnitude < 0.5f) { ends[i, j] = n; return; }
            Vector3[] edge = Fault(start, n, rng);
            AddEdge(plates[i], edge, rng);
            AddEdge(plates[j], edge, rng);
        }

        static void AddEdge(Plate plate, Vector3[] edge, System.Random rng)
        {
            plate.edges.Add(edge);
            Vector3 apex = plate.site * 0.22f;
            for (int j = 1; j < edge.Length; j++)
            {
                Vector3 a = edge[j - 1], b = edge[j];
                // A torn cross section, tapering into the core. The outer shell
                // stays curved, with the same radius right up to the fault.
                plate.faces.Add(new Face(a, b, apex, true, 0.55f + 0.45f * (float)rng.NextDouble()));
                Vector3 l = plate.site, r = l;
                for (int s = 1; s <= CrustSteps; s++)
                {
                    float t = s / (float)CrustSteps;
                    Vector3 u = Vector3.Lerp(plate.site, a, t).normalized, v = Vector3.Lerp(plate.site, b, t).normalized;
                    float shade = 0.72f + 0.28f * (float)rng.NextDouble();
                    plate.faces.Add(new Face(l, u, v, false, shade));
                    if (s > 1) plate.faces.Add(new Face(l, v, r, false, shade * 0.97f));
                    l = u; r = v;
                }
            }
        }

        // Sample the centre column of the existing additive Gaussian. A separate
        // broad, low-intensity strip keeps the thin core legible when downsampled.
        static void Strip(Vector3 a, Vector3 b, Vector3 side, Color col)
        {
            int i = gv.Count;
            gv.Add(a - side); gv.Add(a + side); gv.Add(b + side); gv.Add(b - side);
            guv.Add(new Vector2(0.5f, 0f)); guv.Add(new Vector2(0.5f, 1f));
            guv.Add(new Vector2(0.5f, 1f)); guv.Add(new Vector2(0.5f, 0f));
            for (int k = 0; k < 4; k++) gc.Add(col);
            gt.Add(i); gt.Add(i + 2); gt.Add(i + 1); gt.Add(i); gt.Add(i + 3); gt.Add(i + 2);
        }

        static void Seam(Vector3[] path, Vector3 centre, Quaternion q, float radius, Vector3 eye,
                         Vector3 hit, float reach, float heat, float width)
        {
            for (int j = 1; j < path.Length; j++)
            {
                Vector3 a = q * path[j - 1], b = q * path[j];
                Vector3 mid = (a + b) * 0.5f, view = eye - centre - mid * radius;
                if (Vector3.Dot(view, mid) <= 0f) continue;
                float power = heat * Mathf.Clamp01((reach - (mid - hit).magnitude) * 12f);
                if (power <= 0f) continue;
                Vector3 side = Vector3.Cross(b - a, view).normalized * (width * radius);
                // Overlap the ends a little at sharp bends.
                Vector3 pad = (b - a) * 0.09f;
                a = centre + (a - pad) * radius; b = centre + (b + pad) * radius;
                Strip(a, b, side * 4.5f, new Color(1f, 0.21f, 0.025f, 0.38f * power));
                Strip(a, b, side, new Color(1f, 0.78f, 0.38f, power));
            }
        }

        static void FuseLight(Field f, Vector3 centre, Quaternion frame, float radius, Camera cam, float u)
        {
            Vector3 eye = cam.transform.position, hit = frame * f.hit;
            float reach = 0.08f + 2.35f * u, power = 0.72f + 0.28f * u;
            foreach (var edge in f.faults)
                Seam(edge, centre, frame, radius * SurfaceLift, eye, hit, reach, power, CrackWidth);
            Vector3 spot = centre + hit * (radius * SurfaceLift);
            if (Vector3.Dot(hit, eye - spot) <= 0f) return;
            float pulse = Mathf.Exp(-u * 9f) + u * u * u;
            GlowQuad(spot, radius * (0.36f + 0.65f * pulse), new Color(1f, 0.42f, 0.1f, 0.55f + 0.4f * pulse), cam.transform.right, cam.transform.up);
            GlowQuad(spot, radius * (0.16f + 0.28f * pulse), new Color(1f, 0.96f, 0.85f, 1f), cam.transform.right, cam.transform.up);
        }

        static void Rupture(Vector3 centre, float radius, Camera cam, float t)
        {
            Vector3 eye = cam.transform.position, toward = eye - centre;
            float dist = toward.magnitude;
            if (dist < radius) return;
            Vector3 right = Vector3.Cross(cam.transform.up, toward.normalized).normalized;
            Vector3 up = Vector3.Cross(toward.normalized, right);
            // Put the flash on the near face so the opaque crust cannot bury it.
            float flash = Mathf.Clamp01(1f - t / FlashSeconds);
            if (flash > 0f)
            {
                Vector3 near = centre + toward.normalized * (1.08f * radius);
                float size = radius * 3.8f * Mathf.Max(0f, 1f - 1.08f * radius / dist);
                GlowQuad(near, size, new Color(1f, 0.97f, 0.89f, flash * flash), right, up);
                GlowQuad(near, size * 0.8f, new Color(1f, 0.91f, 0.78f, flash * flash), right, up);
            }
            float core = Mathf.Exp(-t / 3.2f);
            GlowQuad(centre, radius * 1.65f, new Color(1f, 0.45f, 0.12f, core), right, up);
            GlowQuad(centre, radius * 0.85f, new Color(1f, 0.92f, 0.7f, core), right, up);
            float x = t / ShockSeconds;
            if (x >= 1f) return;
            float r = radius * (1.04f + 2.1f * x * (1.25f - 0.25f * x));
            Vector3 last = right;
            for (int j = 1; j <= 160; j++)
            {
                float angle = j * (2f * Mathf.PI / 160f);
                Vector3 next = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                Vector3 side = (last + next) * (radius * 0.023f);
                Vector3 a = centre + last * r, b = centre + next * r;
                Strip(a, b, side * 5f, new Color(1f, 0.48f, 0.16f, 0.28f * (1f - x)));
                Strip(a, b, side, new Color(1f, 0.9f, 0.72f, 0.95f * (1f - x)));
                last = next;
            }
        }

        // A little fast ejecta from the fault lips gives the heavy plates a
        // reference speed. Reuse seeded fragment attributes, never frame noise.
        static void Ejecta(Field f, Vector3 centre, Quaternion frame, float radius, Camera cam, float t)
        {
            const float lifetime = 5f;
            if (t >= lifetime) return;
            float fade = 1f - t / lifetime;
            int i = 0;
            foreach (var edge in f.faults)
            for (int j = 2; j < EdgeSteps; j += 4, i++)
            {
                float h = f.hot[i], travel = (0.21f + 0.42f * h) * t;
                Vector3 pos = edge[j] * (1f + travel) + f.bx[i].normalized * (0.16f * travel);
                GlowQuad(centre + frame * pos * radius, radius * (0.012f + 0.023f * h),
                    new Color(1f, 0.54f + 0.35f * h, 0.26f, fade * (0.35f + 0.6f * h)), cam.transform.right, cam.transform.up);
            }
        }

        static void DrawPlates(Field f, Vector3 centre, Quaternion frame, float radius, Vector3 light,
                               Camera cam, float t, double drift)
        {
            int vi = 0;
            float hot = Mathf.Exp(-t / 5.5f);
            for (int i = 0; i < Chunks; i++)
            {
                if (t >= f.cTf[i]) continue;
                var plate = f.plates[i];
                Quaternion q = frame * Quaternion.AngleAxis(f.cSpin[i] * t, f.cAxis[i]);
                Vector3 pivot = (Vector3)(f.cq[i] / f.moonR);
                Vector3 origin = centre + (frame * (pivot + (Vector3)(f.cv[i] * (drift / f.moonR))) - q * pivot) * radius;
                foreach (var face in plate.faces)
                {
                    float lambert = Vector3.Dot(q * face.normal, light);
                    float k = face.shade * (face.wall ? 0.11f + 0.32f * Mathf.Abs(lambert) : 0.24f + 0.86f * Mathf.Max(0f, lambert));
                    Color rock = f.baseColor * k; rock.a = 1f;
                    int start = vi;
                    f.chunkV[vi++] = origin + q * face.a * radius;
                    f.chunkV[vi++] = origin + q * face.b * radius;
                    f.chunkV[vi++] = origin + q * face.c * radius;
                    if (face.wall)
                    {
                        float h = hot * face.shade;
                        f.chunkC[start] = f.chunkC[start + 1] = rock + new Color(1f, 0.21f, 0.04f) * h;
                        f.chunkC[start + 2] = rock + new Color(1.7f, 0.95f, 0.36f) * h;
                    }
                    else f.chunkC[start] = f.chunkC[start + 1] = f.chunkC[start + 2] = rock;
                }
                if (t < 3f)
                    foreach (var edge in plate.edges)
                        Seam(edge, origin, q, radius * 1.005f, cam.transform.position, Vector3.zero, 2f, 0.7f * (1f - t / 3f), CrackWidth);
            }
            if (vi == 0) return;
            Array.Clear(f.chunkV, vi, f.chunkV.Length - vi);
            f.chunkMesh.vertices = f.chunkV; f.chunkMesh.colors32 = f.chunkC;
            f.chunkMesh.bounds = new Bounds(centre, Vector3.one * (radius * 20f));
            Graphics.DrawMesh(f.chunkMesh, Matrix4x4.identity, solid, 10, cam, 0, null, false, false);
        }
    }
}
