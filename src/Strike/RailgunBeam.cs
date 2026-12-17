using UnityEngine;

namespace BDNukes
{
    /// <summary>
    /// The railgun's beam: a bright core thread with a soft additive halo, both flickering, drawn from the
    /// muzzle to the tip while the shot is in flight. Before the shot there is a charge phase — a glow that
    /// builds at the muzzle with no beam yet — and when the beam lands an impact flare blooms at the target.
    /// Replaces the plain <see cref="RodStreak"/> line the orbital rod uses with something that reads as a
    /// weapon rather than a wire.
    /// </summary>
    internal class RailgunBeam : MonoBehaviour
    {
        CelestialBody body;
        Transform liveMuzzle;
        Vector3 liveMuzzleOffset;
        Vector3d muzzleRel, tipRel;
        LineRenderer core, halo;
        GameObject muzzleGlow, impactFlare;
        float endedAt = -1f, life = 1.5f;
        internal bool charging;
        float charge;          // 0..1 while charging
        double length;
        float flickerSeed;

        /// <summary>Starts a beam at the muzzle (relative to <paramref name="body"/>), already firing.</summary>
        public static RailgunBeam Begin(CelestialBody body, Vector3d muzzleRel)
        {
            var rb = Create(body, muzzleRel);
            rb.charging = false;
            return rb;
        }

        /// <summary>Starts the charge phase: glow builds at the muzzle, no beam drawn yet.</summary>
        public static RailgunBeam Charge(CelestialBody body, Vector3d muzzleRel)
        {
            var rb = Create(body, muzzleRel);
            rb.charging = true;
            return rb;
        }

        public void AttachMuzzle(Transform muzzle, Vector3 offset) { liveMuzzle = muzzle; liveMuzzleOffset = offset; }

        static RailgunBeam Create(CelestialBody body, Vector3d muzzleRel)
        {
            var go = new GameObject("BDNukes railgun beam");
            var rb = go.AddComponent<RailgunBeam>();
            rb.body = body;
            rb.muzzleRel = rb.tipRel = muzzleRel;
            rb.flickerSeed = Time.captureFramerate > 0 ? -Time.time * 40f : Random.value * 100f;

            rb.core = MakeLine(go, "core", BeamMaterial());
            rb.halo = MakeLine(go, "halo", BeamMaterial());
            rb.core.startColor = rb.core.endColor = new Color(0.85f, 0.95f, 1f, 1f);
            rb.halo.startColor = rb.halo.endColor = new Color(0.45f, 0.7f, 1f, 0.5f);

            rb.muzzleGlow = MakeSprite(go, "muzzle glow", new Color(0.6f, 0.85f, 1f, 0f));
            rb.impactFlare = MakeSprite(go, "impact flare", new Color(1f, 0.85f, 0.6f, 0f));
            return rb;
        }

        static LineRenderer MakeLine(GameObject go, string name, Material mat)
        {
            var line = new GameObject(name);
            line.transform.SetParent(go.transform, false);
            var lr = line.AddComponent<LineRenderer>();
            lr.sharedMaterial = mat;
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.startWidth = lr.endWidth = 1f;
            return lr;
        }

        static Material beamMat;

        /// <summary>
        /// The material for the beam lines: the BDNukes/Beam shader from the bundle when it is available (a soft
        /// round filament with energy running along it), and the plain additive bolt line when it is not, so the
        /// beam still draws on a machine without the shader bundle. Shared by the core and the halo — they are
        /// told apart by their vertex colours, not their materials.
        /// </summary>
        static Material BeamMaterial()
        {
            if (beamMat != null) return beamMat;
            var sh = NukeAssets.BeamShader;
            if (sh == null) return NukeAssets.Bolt;   // no bundle: fall back to the plain additive line
            beamMat = new Material(sh) { name = "BDNukesBeam", renderQueue = 3200 };
            return beamMat;
        }

        static GameObject MakeSprite(GameObject go, string name, Color col)
        {
            // a camera-facing unit quad with the glow texture, same pattern as the deck-flash discs;
            // its own material instance so the tint can be animated per glow
            var so = new GameObject(name);
            so.transform.SetParent(go.transform, false);
            var mesh = new Mesh { name = "BDNukesBeamGlow" };
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one);
            so.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = so.AddComponent<MeshRenderer>();
            mr.sharedMaterial = new Material(NukeAssets.Glow) { name = "BDNukesBeamGlow" };
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            SetGlow(so, col);
            so.SetActive(false);
            return so;
        }

        static void SetGlow(GameObject go, Color col)
        {
            var mr = go != null ? go.GetComponent<MeshRenderer>() : null;
            if (mr == null || mr.sharedMaterial == null) return;
            if (mr.sharedMaterial.HasProperty("_TintColor")) mr.sharedMaterial.SetColor("_TintColor", col);
        }

        /// <summary>Orients a glow quad so it always faces the camera.</summary>
        static void FaceCamera(GameObject go)
        {
            var cam = Camera.main;
            if (cam != null) go.transform.rotation = cam.transform.rotation;
        }

        /// <summary>Advances the charge phase; <paramref name="t01"/> is 0 at start, 1 at full charge.</summary>
        public void SetCharge(float t01)
        {
            charge = Mathf.Clamp01(t01);
        }

        /// <summary>Reuses the charge effect when the shot fires.</summary>
        public void StartFiring() { charging = false; }

        /// <summary>Keeps the charge glow on an orbiting launcher.</summary>
        public void MoveMuzzle(Vector3d rel) { muzzleRel = rel; if (charging) tipRel = rel; }

        /// <summary>The beam tip is here (relative to the body it is flying over).</summary>
        public void Follow(CelestialBody over, Vector3d rel) { tipRel = rel; }

        /// <summary>The beam hit: it ends at the aim point, the impact flare blooms, and everything fades over `seconds`.</summary>
        public void Impact(CelestialBody hit, Vector3d rel, float yieldMt, float seconds)
        {
            body = hit; tipRel = rel;
            life = Mathf.Max(0.2f, seconds);
            endedAt = Time.time;
            charging = false;
            if (impactFlare != null)
            {
                impactFlare.transform.position = (Vector3)(hit.position + rel);
                impactFlare.SetActive(true);
                float s = 40f * Mathf.Pow(Mathf.Max(yieldMt, 0.001f), 0.33f);
                impactFlare.transform.localScale = Vector3.one * s;
            }
        }

        void LateUpdate()
        {
            if (body == null) { Destroy(gameObject); return; }
            Vector3 a = liveMuzzle != null ? liveMuzzle.TransformPoint(liveMuzzleOffset) : (Vector3)(body.position + muzzleRel);

            // fade once the shot has landed
            float k = 1f;
            if (endedAt >= 0f)
            {
                k = 1f - (Time.time - endedAt) / life;
                if (k <= 0f) { Destroy(gameObject); return; }
            }

            // flicker: two out-of-phase sines plus a little noise, so the beam shimmers rather than sits still
            float t = Time.time * 40f + flickerSeed;
            float flick = 0.82f + 0.13f * Mathf.Sin(t) + 0.05f * Mathf.Sin(t * 2.7f + 1.3f);

            if (charging)
            {
                // no beam yet; the muzzle glow builds with the charge
                core.enabled = halo.enabled = false;
                if (muzzleGlow != null)
                {
                    muzzleGlow.SetActive(true);
                    muzzleGlow.transform.position = a;
                    float s = (2f + 10f * charge) * (0.8f + 0.2f * Mathf.Sin(t * 1.7f));
                    muzzleGlow.transform.localScale = Vector3.one * s;
                    FaceCamera(muzzleGlow);
                    SetGlow(muzzleGlow, new Color(0.6f, 0.85f, 1f, 0.25f + 0.6f * charge));
                }
                return;
            }

            core.enabled = halo.enabled = true;
            Vector3 b = (Vector3)(body.position + tipRel);
            length = (b - a).magnitude;
            // a line hundreds of megametres long runs past the camera's far plane and floats' precision, and renders as a
            // huge flat wedge; draw only the first 120 km here (the scaled-space beam carries the rest of it)
            const float localMax = 120000f;
            if (length > localMax) b = a + (b - a) * (float)(localMax / length);
            core.SetPosition(0, a); core.SetPosition(1, b);
            halo.SetPosition(0, a); halo.SetPosition(1, b);

            // the core is a thin bright thread; the halo is several times wider and fainter. Both thicken
            // with length so the beam still reads from orbit, and both flicker.
            float baseW = (float)Mathf.Min(60f, Mathf.Max(1.5f, (float)length * 0.0004f));
            // thin at the muzzle (the camera sits tens of metres away, so a wide start fills the screen with a slab) and
            // widening with distance so the far end still reads from orbit
            core.startWidth = Mathf.Min(0.35f, baseW * 0.6f) * flick * k;
            core.endWidth = baseW * 0.5f * flick * k;
            halo.startWidth = Mathf.Min(1.4f, baseW * 2.6f) * flick * k;
            halo.endWidth = baseW * 2.2f * flick * k;

            var cc = core.startColor; cc.a = k * (0.75f + 0.25f * flick); core.startColor = core.endColor = cc;
            var hc = halo.startColor; hc.a = 0.4f * k * flick; halo.startColor = halo.endColor = hc;

            // muzzle glow stays lit at the breech end while firing
            if (muzzleGlow != null)
            {
                muzzleGlow.SetActive(true);
                muzzleGlow.transform.position = a;
                muzzleGlow.transform.localScale = Vector3.one * (6f * flick);
                FaceCamera(muzzleGlow);
                SetGlow(muzzleGlow, new Color(0.6f, 0.85f, 1f, 0.5f * k));
            }

            // the impact flare fades with the beam once it has landed
            if (impactFlare != null && impactFlare.activeSelf && endedAt >= 0f)
            {
                FaceCamera(impactFlare);
                SetGlow(impactFlare, new Color(1f, 0.85f, 0.6f, k));
            }
        }
        void OnDestroy()
        {
            // the glow quads own their material instances
            foreach (var go in new[] { muzzleGlow, impactFlare })
            {
                var mr = go != null ? go.GetComponent<MeshRenderer>() : null;
                if (mr != null && mr.sharedMaterial != null) Destroy(mr.sharedMaterial);
            }
        }
    }
}