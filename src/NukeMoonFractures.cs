using System;
using System.Collections.Generic;
using UnityEngine;

namespace BDNukes
{
    internal static partial class NukeMoonDebris
    {
        // All geometry here is in moon radii. Both owners of an edge use the very
        // same displaced samples, including the light drawn on the intact moon.
        const int EdgeSteps = 16, WallSteps = 14;
        const float CrackWidth = 0.019f, SurfaceLift = 1.025f;
        const float ShockSeconds = 2.4f, FlashSeconds = 0.24f;

        sealed class Plate
        {
            public Vector3 site;
            public readonly List<Sample> samples = new List<Sample>();
            public readonly List<int> indices = new List<int>();
            public readonly List<Vector3[]> edges = new List<Vector3[]>();
        }

        struct Sample
        {
            public Vector3 point;
            public float albedo, melt;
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
            AddEdge(plates[i], edge);
            AddEdge(plates[j], edge);
            // Keep the fault paths of existing seeds. The old mesh consumed
            // six random shades per segment for each of the two owners.
            for (int k = 0; k < 12 * EdgeSteps; k++) rng.NextDouble();
        }

        // Sample material in the unbroken moon's coordinates. Adjacent
        // triangles share a continuous vein, even across a three-way joint.
        static float Stone(Vector3 p, float frequency)
        {
            p *= frequency;
            return Mathf.PerlinNoise(83f + p.x + 0.63f * p.z, 43f + p.y - 0.78f * p.z)
                 + Mathf.PerlinNoise(37f + p.z - 0.54f * p.y, 91f + p.x + 0.87f * p.y) - 1f;
        }

        static Sample Slab(Vector3 dir, float depth)
        {
            float broad = Stone(dir, 5f);
            if (depth == 0f)
            {
                float grain = Stone(dir, 27f);
                return new Sample { point = dir, albedo = Mathf.Clamp(0.74f + 0.36f * broad + 0.5f * grain, 0.36f, 1.04f) };
            }
            // A rumpled inner shell closes the base. Deflect the section
            // between the two skins, leaving the shared fault lip exact.
            Vector3 p = dir * (1f - depth * (0.38f + 0.17f * broad + 0.075f * Stone(dir, 14f)));
            float grainRock = Stone(p, 19f);
            Vector3 offset = new Vector3(grainRock, Stone(p, 11f), Stone(p, 7f));
            p += offset * (0.10f * depth * (1f - depth));
            float vein = Mathf.Abs(Stone(p, 8f) + 0.38f * grainRock);
            float melt = Mathf.Clamp01(1.13f - 2.9f * vein + 0.28f * broad);
            return new Sample { point = p, albedo = 0.26f + 0.18f * grainRock, melt = 0.13f + 0.87f * melt };
        }

        static void Triangle(Plate plate, int a, int b, int c)
        {
            plate.indices.Add(a); plate.indices.Add(b); plate.indices.Add(c);
        }

        // Triangular grids on both skins. The last row follows every bend
        // of the fault. Short, roughly isotropic cells replace long spokes.
        static void Skin(Plate plate, Vector3[] edge, float depth)
        {
            for (int row = 0; row <= EdgeSteps; row++)
            {
                float t = row / (float)EdgeSteps;
                for (int col = 0; col <= row; col++)
                {
                    float u = row == 0 ? 0f : col / (float)row;
                    Vector3 span = Vector3.Lerp(edge[0], edge[EdgeSteps], u);
                    float x = u * EdgeSteps;
                    int j = Math.Min((int)x, EdgeSteps - 1);
                    Vector3 lip = Vector3.Lerp(edge[j], edge[j + 1], x - j);
                    Vector3 dir = row == EdgeSteps ? edge[col] :
                        Vector3.Lerp(plate.site, Vector3.Lerp(span, lip, t * t), t).normalized;
                    int k = plate.samples.Count;
                    plate.samples.Add(Slab(dir, depth));
                    if (col > 0) Triangle(plate, k - 1, k, k - row - 1);
                    if (col > 0 && col < row) Triangle(plate, k, k - row, k - row - 1);
                }
            }
        }

        static void AddEdge(Plate plate, Vector3[] edge)
        {
            plate.edges.Add(edge);
            Skin(plate, edge, 0f);
            Skin(plate, edge, 1f);
            int stride = EdgeSteps + 1;
            for (int row = 0; row <= WallSteps; row++)
            for (int j = 0; j <= EdgeSteps; j++)
            {
                int k = plate.samples.Count;
                var sample = Slab(edge[j], row / (float)WallSteps);
                if (row == 0) { sample.melt = 0.72f; sample.albedo = 0.22f; }
                plate.samples.Add(sample);
                if (row == 0 || j == 0) continue;
                Triangle(plate, k - stride - 1, k - stride, k);
                Triangle(plate, k - stride - 1, k, k - 1);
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

        // A billboard through an off-axis scar cuts through the near cap of
        // the moon. Move both layers along the eye rays, preserving their
        // projected footprint. Keep the original scar for the visibility test.
        static bool ProjectImpact(Vector3 centre, Vector3 hit, float radius, Camera cam, Vector3 towardEye,
                                  out Vector3 spot, out float size)
        {
            Vector3 eye = cam.transform.position;
            spot = centre + hit * (SurfaceLift * radius);
            size = radius;
            if (Vector3.Dot(hit, eye - spot) <= 0f) return false;

            // The Mun's plates can travel 0.067 radii and swing another
            // 0.021 about their pivots during the 0.24 s flash.
            const float clearance = 1.12f;
            float front = Vector3.Dot(eye - centre, towardEye) - clearance * radius;
            float depth = Vector3.Dot(eye - spot, towardEye);
            if (front > cam.nearClipPlane && front < depth)
            {
                float scale = front / depth;
                spot = eye + (spot - eye) * scale;
                size *= scale;
            }
            return true;
        }

        static void FuseLight(Field f, Vector3 centre, Quaternion frame, float radius, Camera cam, float u)
        {
            Vector3 eye = cam.transform.position, hit = frame * f.hit;
            float reach = 0.08f + 2.35f * u, power = 0.72f + 0.28f * u;
            foreach (var edge in f.faults)
                Seam(edge, centre, frame, radius * SurfaceLift, eye, hit, reach, power, CrackWidth);
            if (!ProjectImpact(centre, hit, radius, cam, -cam.transform.forward, out var spot, out float size)) return;
            float pulse = Mathf.Exp(-u * 9f) + u * u * u;
            GlowQuad(spot, size * (0.36f + 0.65f * pulse), new Color(1f, 0.42f, 0.1f, 0.55f + 0.4f * pulse), cam.transform.right, cam.transform.up);
            GlowQuad(spot, size * (0.16f + 0.28f * pulse), new Color(1f, 0.96f, 0.85f, 1f), cam.transform.right, cam.transform.up);
        }

        static void Rupture(Vector3 centre, Vector3 hit, float radius, Camera cam, float t)
        {
            Vector3 eye = cam.transform.position, toward = eye - centre;
            float dist = toward.magnitude;
            if (dist < radius) return;
            Vector3 right = Vector3.Cross(cam.transform.up, toward.normalized).normalized;
            Vector3 up = Vector3.Cross(toward.normalized, right);
            // Keep the white pulse on the scar. A faint, wider bounce
            // leaves the night side and the branching faults readable.
            float flash = Mathf.Clamp01(1f - t / FlashSeconds);
            if (flash > 0f && ProjectImpact(centre, hit, radius, cam, toward.normalized, out var spot, out float size))
            {
                GlowQuad(spot, size * 0.46f, new Color(1f, 0.95f, 0.81f, flash), right, up);
                GlowQuad(spot, size * 1.32f, new Color(1f, 0.58f, 0.29f, 0.42f * flash), right, up);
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
            if (t >= f.lastSplit) return;
            int vi = 0;
            float hot = Mathf.Exp(-t / 7.8f);
            for (int i = 0; i < Chunks; i++)
            {
                var plate = f.plates[i];
                if (t >= f.cTf[i])
                {
                    // Keep the shared index buffer valid after a secondary split.
                    Array.Clear(f.chunkV, vi, plate.samples.Count);
                    vi += plate.samples.Count;
                    continue;
                }
                Quaternion q = frame * Quaternion.AngleAxis(f.cSpin[i] * t, f.cAxis[i]);
                Vector3 pivot = (Vector3)(f.cq[i] / f.moonR);
                Vector3 origin = centre + (frame * (pivot + (Vector3)(f.cv[i] * (drift / f.moonR))) - q * pivot) * radius;
                Vector3 sun = Quaternion.Inverse(q) * light;
                foreach (var sample in plate.samples)
                {
                    float lit = Mathf.Max(0f, Vector3.Dot(sample.point, sun));
                    Color rock = f.baseColor * (sample.albedo * (0.19f + 0.81f * lit));
                    if (sample.melt > 0f)
                    {
                        // Dark slag, dull red fissures and small yellow-hot pools.
                        float h = hot * sample.melt;
                        rock.r += 1.48f * h;
                        rock.g += 0.8f * h * h;
                        rock.b += 0.31f * h * h * h;
                    }
                    rock.a = 1f;
                    f.chunkV[vi] = origin + q * sample.point * radius;
                    f.chunkC[vi++] = rock;
                }
                if (t < 3f)
                    foreach (var edge in plate.edges)
                        Seam(edge, origin, q, radius * 1.005f, cam.transform.position, Vector3.zero, 2f, 0.7f * (1f - t / 3f), CrackWidth);
            }

            f.chunkMesh.vertices = f.chunkV; f.chunkMesh.colors32 = f.chunkC;
            f.chunkMesh.bounds = new Bounds(centre, Vector3.one * (radius * 20f));
            Graphics.DrawMesh(f.chunkMesh, Matrix4x4.identity, solid, 10, cam, 0, null, false, false);
        }
    }
}
