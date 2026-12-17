using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// A spent booster after separation (docs/SPEC.md 9.2): burnout smoke for its first two seconds, a splash where it
    /// meets the sea, and then it sinks away (its root is destroyed after 12 s by whoever made it).
    /// </summary>
    public sealed class RocketStageDebris : MonoBehaviour
    {
        private ParticleSystem smoke;
        private Rigidbody body;
        private float age;
        private bool splashed;

        internal void Bind(ParticleSystem burnout)
        {
            smoke = burnout;
            body = GetComponent<Rigidbody>();
        }

        private void FixedUpdate()
        {
            age += Time.fixedDeltaTime;
            if (smoke && age > 2f)
            {
                smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                smoke = null;
            }
            if (splashed || !Datum.origin) return;
            float sea = Datum.LocalSeaY;
            Vector3 p = transform.position;
            if (p.y > sea) return;
            splashed = true;
            OrdnanceEffects.Splash(new Vector3(p.x, sea, p.z), .75f);
            if (smoke) { smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting); smoke = null; }
            if (body)
            {
                // the water takes it: it slows at once and goes down slowly
                body.linearDamping = 3.5f;
                body.angularDamping = 2f;
                body.linearVelocity = new Vector3(body.linearVelocity.x * .2f, Mathf.Max(-4f, body.linearVelocity.y * .15f), body.linearVelocity.z * .2f);
            }
        }
    }

    /// <summary>
    /// A rocket torpedo payload's drogue (docs/SPEC.md 9.2): a hemispherical canopy of alternating international orange
    /// and off-white gores (double-sided), a tapered riser strap and eight solid shroud ribbons, all anchored at the
    /// torpedo's tail hub and streaming away from it. It opens over 0.45 s (width from 0.05, length from 0.18) with a
    /// little breathing and a gentle sway pivoting on the tail, so the tether base never leaves the tail. Cut at the
    /// water, it lies on the sea crown up, collapses and is gone after 3.5 s.
    /// </summary>
    public sealed class TorpedoParachute : MonoBehaviour
    {
        internal const float CanopyRadius = 1.30f;
        internal const float RiserStart = 1.15f;
        internal const float Riser = 4.6f;
        internal const float InflateSeconds = .45f;
        internal const float DetachedSeconds = 3.5f;
        internal const int Gores = 8;
        internal const float RiserHalfWidthBase = .032f;
        internal const float RiserHalfWidthTop = .022f;
        internal const float ShroudHalfWidth = .015f;
        internal static readonly Color32 Orange = new Color32(0xE8, 0x5B, 0x1C, 0xFF);
        internal static readonly Color32 OffWhite = new Color32(0xEF, 0xEC, 0xE4, 0xFF);
        internal static readonly Color32 Shroud = new Color32(0x26, 0x26, 0x24, 0xFF);

        private static Mesh canopyMesh, linesMesh;
        private static Material material;

        private Transform torpedo, root, chuteBody, canopy, lines;
        private float tailZ, age;
        private bool cut;
        private Vector3 lastTail, streamDir = Vector3.up;
        private bool hasLast;

        public bool Inflated { get { return age >= InflateSeconds; } }
        public bool Cut { get { return cut; } }
        public float Inflation { get { return InflationAt(age); } }

        /// <summary>The canopy's width over its first moments (pure): 0.05 to 1 in 0.45 s, a damped breath after.</summary>
        internal static float InflationAt(float t)
        {
            if (t <= 0f) return .05f;
            float u = Mathf.Clamp01(t / InflateSeconds);
            float s = u * u * (3f - 2f * u);
            float breath = t > InflateSeconds ? .05f * Mathf.Sin((t - InflateSeconds) * 13f) * Mathf.Exp(-3f * (t - InflateSeconds)) : 0f;
            return Mathf.Lerp(.05f, 1f, s) + breath;
        }

        /// <summary>The chute's length along the stream over its first moments (pure): 0.18 to 1 in 0.45 s.</summary>
        internal static float LengthScaleAt(float t)
        {
            if (t <= 0f) return .18f;
            float u = Mathf.Clamp01(t / InflateSeconds);
            float s = u * u * (3f - 2f * u);
            return Mathf.Lerp(.18f, 1f, s);
        }

        /// <summary>The colour of gore <paramref name="gore"/>: orange and off-white in turn.</summary>
        internal static Color32 GoreColour(int gore) { return (gore & 1) == 0 ? Orange : OffWhite; }

        /// <summary>Where the chute streams (pure): mostly back along the torpedo, partly against its motion.</summary>
        internal static Vector3 StreamDirection(Vector3 torpedoForward, Vector3 velocity)
        {
            Vector3 back = torpedoForward.sqrMagnitude > 1e-6f ? -torpedoForward.normalized : Vector3.up;
            if (velocity.sqrMagnitude > 1f) return (0.45f * (-velocity.normalized) + 0.55f * back).normalized;
            return back;
        }

        /// <summary>A reference up that is never parallel to the stream (pure).</summary>
        internal static Vector3 UpReference(Vector3 streamDir, Vector3 torpedoUp)
        {
            if (Mathf.Abs(Vector3.Dot(streamDir, torpedoUp)) < 0.95f && torpedoUp.sqrMagnitude > 1e-6f) return torpedoUp.normalized;
            return Mathf.Abs(Vector3.Dot(streamDir, Vector3.up)) < 0.95f ? Vector3.up : Vector3.right;
        }

        /// <summary>The anchor's rotation (pure, managed math): +Z along the stream, a gentle sway pivoting on the tail.</summary>
        internal static Quaternion PoseRotation(Vector3 streamDir, Vector3 torpedoUp, float age)
        {
            Vector3 upRef = UpReference(streamDir, torpedoUp);
            float sway = 2.2f * Mathf.Sin(age * 1.9f), swing = 1.8f * Mathf.Cos(age * 1.4f);
            return ManagedLookRotation(streamDir, upRef) * ManagedEuler(sway, swing, 0f);
        }

        /// <summary>
        /// The whole pose (pure): the anchor sits exactly on the tail hub, its +Z streams away from the tail, and the
        /// chute body is scaled by the opening width and length.
        /// </summary>
        internal static void ComputePose(Vector3 tail, Vector3 torpedoForward, Vector3 torpedoUp, Vector3 velocity, float age,
            out Vector3 anchorPos, out Quaternion anchorRot, out Vector3 scale)
        {
            anchorPos = tail;
            Vector3 stream = StreamDirection(torpedoForward, velocity);
            anchorRot = PoseRotation(stream, torpedoUp, age);
            float w = InflationAt(age);
            float l = LengthScaleAt(age);
            scale = new Vector3(w, w, l);
        }

        /// <summary>Managed orthonormal LookRotation (same result as Quaternion.LookRotation, no native calls).</summary>
        internal static Quaternion ManagedLookRotation(Vector3 forward, Vector3 up)
        {
            Vector3 f = forward.normalized;
            Vector3 r = Vector3.Cross(up, f).normalized;
            Vector3 u = Vector3.Cross(f, r);
            float m00 = r.x, m01 = u.x, m02 = f.x;
            float m10 = r.y, m11 = u.y, m12 = f.y;
            float m20 = r.z, m21 = u.z, m22 = f.z;
            float tr = m00 + m11 + m22;
            float x, y, z, w;
            if (tr > 0f)
            {
                float s = Mathf.Sqrt(tr + 1f) * 2f;
                w = 0.25f * s; x = (m21 - m12) / s; y = (m02 - m20) / s; z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = Mathf.Sqrt(1f + m00 - m11 - m22) * 2f;
                w = (m21 - m12) / s; x = 0.25f * s; y = (m01 + m10) / s; z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = Mathf.Sqrt(1f + m11 - m00 - m22) * 2f;
                w = (m02 - m20) / s; x = (m01 + m10) / s; y = 0.25f * s; z = (m12 + m21) / s;
            }
            else
            {
                float s = Mathf.Sqrt(1f + m22 - m00 - m11) * 2f;
                w = (m10 - m01) / s; x = (m02 + m20) / s; y = (m12 + m21) / s; z = 0.25f * s;
            }
            return new Quaternion(x, y, z, w);
        }

        /// <summary>Managed Quaternion.Euler (degrees; Unity's Z, then X, then Y order), no native calls.</summary>
        internal static Quaternion ManagedEuler(float xDeg, float yDeg, float zDeg)
        {
            float hx = xDeg * Mathf.Deg2Rad * .5f, hy = yDeg * Mathf.Deg2Rad * .5f, hz = zDeg * Mathf.Deg2Rad * .5f;
            var qx = new Quaternion(Mathf.Sin(hx), 0f, 0f, Mathf.Cos(hx));
            var qy = new Quaternion(0f, Mathf.Sin(hy), 0f, Mathf.Cos(hy));
            var qz = new Quaternion(0f, 0f, Mathf.Sin(hz), Mathf.Cos(hz));
            return qy * qx * qz;
        }

        internal void Build(Transform visual, float tail)
        {
            torpedo = visual;
            tailZ = tail;
            age = 0f;
            cut = false;
            if (root) Destroy(root.gameObject);
            EnsureShared();
            // the anchor rides on the tail hub; parented to the torpedo so it goes with it, posed in world space each frame
            root = new GameObject("UT_Parachute").transform;
            root.SetParent(visual, false);
            root.localPosition = new Vector3(0f, 0f, tailZ);
            root.localRotation = Quaternion.Euler(0f, 180f, 0f);
            chuteBody = new GameObject("UT_Parachute_Body").transform;
            chuteBody.SetParent(root, false);
            chuteBody.localPosition = Vector3.zero;
            chuteBody.localRotation = Quaternion.identity;
            canopy = new GameObject("UT_Parachute_Canopy").transform;
            canopy.SetParent(chuteBody, false);
            canopy.localPosition = Vector3.zero;
            canopy.localRotation = Quaternion.identity;
            canopy.gameObject.AddComponent<MeshFilter>().sharedMesh = canopyMesh;
            var r = canopy.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            lines = new GameObject("UT_Parachute_Lines").transform;
            lines.SetParent(chuteBody, false);
            lines.localPosition = Vector3.zero;
            lines.localRotation = Quaternion.identity;
            lines.gameObject.AddComponent<MeshFilter>().sharedMesh = linesMesh;
            lines.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            chuteBody.localScale = new Vector3(InflationAt(0f), InflationAt(0f), LengthScaleAt(0f));
            hasLast = false;
        }

        private static void EnsureShared()
        {
            if (!material)
            {
                Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                material = new Material(shader) { name = "UT_Parachute", hideFlags = HideFlags.HideAndDontSave };
            }
            if (!canopyMesh) canopyMesh = BuildCanopy();
            if (!linesMesh) linesMesh = BuildLines();
        }

        /// <summary>Adds the back faces: a reversed copy of every triangle on its own vertices.</summary>
        private static void AddBackFaces(List<Vector3> verts, List<Color32> colours, List<int> tris)
        {
            int n = verts.Count, t = tris.Count;
            for (int i = 0; i < n; i++) { verts.Add(verts[i]); colours.Add(colours[i]); }
            for (int i = 0; i < t; i += 3)
            {
                tris.Add(tris[i] + n); tris.Add(tris[i + 2] + n); tris.Add(tris[i + 1] + n);
            }
        }

        /// <summary>
        /// The canopy in the anchor's space: the rim on z = <see cref="Riser"/>, the crown further out along +Z;
        /// flat-coloured gores, both faces.
        /// </summary>
        private static Mesh BuildCanopy()
        {
            const int slices = 3, rings = 6;
            var verts = new List<Vector3>();
            var colours = new List<Color32>();
            var tris = new List<int>();
            for (int g = 0; g < Gores; g++)
            {
                Color32 colour = GoreColour(g);
                int start = verts.Count;
                for (int ring = 0; ring <= rings; ring++)
                {
                    float theta = ring / (float)rings * Mathf.PI * .5f;  // 0 crown .. pi/2 rim
                    for (int k = 0; k <= slices; k++)
                    {
                        float phi = (g + k / (float)slices) / Gores * Mathf.PI * 2f;
                        // a little scallop between the lines at the rim, like a real canopy
                        float billow = 1f + .05f * Mathf.Sin(k / (float)slices * Mathf.PI) * (ring / (float)rings);
                        float rr = CanopyRadius * Mathf.Sin(theta) * billow;
                        verts.Add(new Vector3(Mathf.Cos(phi) * rr, Mathf.Sin(phi) * rr, Riser + CanopyRadius * .78f * Mathf.Cos(theta)));
                        colours.Add(colour);
                    }
                }
                int row = slices + 1;
                for (int ring = 0; ring < rings; ring++)
                    for (int k = 0; k < slices; k++)
                    {
                        int a = start + ring * row + k, b = a + 1, c = a + row, d = c + 1;
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(b); tris.Add(c); tris.Add(d);
                    }
            }
            AddBackFaces(verts, colours, tris);
            var mesh = new Mesh { name = "UT_ParachuteCanopy", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetColors(colours);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>One solid ribbon from a to b: two crossed, orthogonal quads (front faces only; back faces added later).</summary>
        private static void AddRibbon(List<Vector3> verts, List<Color32> colours, List<int> tris, Vector3 a, Vector3 b,
            float halfA, float halfB, Color32 colour)
        {
            Vector3 d = (b - a).normalized;
            Vector3 p1 = Vector3.Cross(d, Vector3.forward);
            if (p1.sqrMagnitude < 1e-6f) p1 = Vector3.right;
            p1 = p1.normalized;
            Vector3 p2 = Vector3.Cross(d, p1).normalized;
            for (int q = 0; q < 2; q++)
            {
                Vector3 p = q == 0 ? p1 : p2;
                int s = verts.Count;
                verts.Add(a - p * halfA); verts.Add(a + p * halfA);
                verts.Add(b - p * halfB); verts.Add(b + p * halfB);
                colours.Add(colour); colours.Add(colour); colours.Add(colour); colours.Add(colour);
                tris.Add(s); tris.Add(s + 2); tris.Add(s + 1);
                tris.Add(s + 1); tris.Add(s + 2); tris.Add(s + 3);
            }
        }

        /// <summary>
        /// The rigging in the anchor's space, as solid triangle ribbons: a tapered riser strap from the tail (origin) to
        /// the confluence at <see cref="RiserStart"/>, then eight shroud lines out to the gore seams on the rim.
        /// </summary>
        private static Mesh BuildLines()
        {
            var verts = new List<Vector3>();
            var colours = new List<Color32>();
            var tris = new List<int>();
            Vector3 confluence = new Vector3(0f, 0f, RiserStart);
            AddRibbon(verts, colours, tris, Vector3.zero, confluence, RiserHalfWidthBase, RiserHalfWidthTop, Shroud);
            for (int g = 0; g < Gores; g++)
            {
                float phi = g / (float)Gores * Mathf.PI * 2f;
                Vector3 seam = new Vector3(Mathf.Cos(phi) * CanopyRadius, Mathf.Sin(phi) * CanopyRadius, Riser);
                AddRibbon(verts, colours, tris, confluence, seam, ShroudHalfWidth, ShroudHalfWidth, Shroud);
            }
            AddBackFaces(verts, colours, tris);
            var mesh = new Mesh { name = "UT_ParachuteLines", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetColors(colours);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void LateUpdate()
        {
            if (!root || cut) return;
            if (!torpedo) { Destroy(root.gameObject); return; }
            float dt = Time.deltaTime;
            age += dt;
            Vector3 tail = torpedo.TransformPoint(new Vector3(0f, 0f, tailZ));
            Vector3 velocity = hasLast && dt > 1e-4f ? (tail - lastTail) / dt : Vector3.zero;
            Vector3 want = StreamDirection(torpedo.forward, velocity);
            if (hasLast) streamDir = Vector3.Lerp(streamDir, want, 1f - Mathf.Exp(-6f * dt)).normalized;
            else streamDir = want;
            if (streamDir.sqrMagnitude < 1e-6f) streamDir = want;
            lastTail = tail;
            hasLast = true;
            // keep the chute at true size whatever the torpedo model's own scale
            Vector3 ls = torpedo.lossyScale;
            float mean = (Mathf.Abs(ls.x) + Mathf.Abs(ls.y) + Mathf.Abs(ls.z)) / 3f;
            root.localScale = Vector3.one * (mean > 1e-4f ? 1f / mean : 1f);
            root.position = tail;
            root.rotation = PoseRotation(streamDir, torpedo.up, age);
            float w = InflationAt(age), l = LengthScaleAt(age);
            if (chuteBody) chuteBody.localScale = new Vector3(w, w, l * (1f + .03f * Mathf.Sin(age * 5.3f)));
        }

        /// <summary>The torpedo is in the water: the chute is let go on the surface, where it settles and collapses.</summary>
        internal void CutAndDetach(Vector3 surfacePos)
        {
            if (cut || !root) return;
            cut = true;
            root.SetParent(null, true);
            root.localScale = Vector3.one;
            if (lines) lines.gameObject.SetActive(false);
            if (chuteBody) chuteBody.localScale = Vector3.one;
            // the rim at the anchor, crown out along +Z
            if (canopy) canopy.localPosition = new Vector3(0f, 0f, -Riser);
            root.position = surfacePos + Vector3.up * .12f;
            // the collapse is driven from the chute itself, so it carries on if the torpedo's model is swapped or gone
            var drift = root.gameObject.AddComponent<DetachedParachute>();
            drift.Bind(chuteBody, surfacePos);
            Destroy(root.gameObject, DetachedSeconds);
        }

        private void OnDestroy()
        {
            if (root && !cut) Destroy(root.gameObject);
        }
    }

    /// <summary>A cut drogue on the sea: it lies down crown up, spreads a little and empties flat (docs/SPEC.md 9.2).</summary>
    public sealed class DetachedParachute : MonoBehaviour
    {
        private Transform body;
        private Vector3 surface;
        private float age;

        internal void Bind(Transform chuteBody, Vector3 surfacePos)
        {
            body = chuteBody;
            surface = surfacePos;
            age = 0f;
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            age += dt;
            float u = Mathf.Clamp01(age / 1.4f);
            float flat = Mathf.Lerp(1f, .12f, u * u * (3f - 2f * u));
            // crown (+Z) up
            Quaternion lie = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            transform.rotation = Quaternion.Slerp(transform.rotation, lie, 1f - Mathf.Exp(-3f * dt));
            transform.position = Vector3.Lerp(transform.position, surface + Vector3.up * .05f, 1f - Mathf.Exp(-2f * dt));
            if (body) body.localScale = new Vector3(1f + .25f * u, 1f + .25f * u, flat);
        }
    }
}
