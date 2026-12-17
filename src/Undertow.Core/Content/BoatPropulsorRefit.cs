using System;
using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>One watertight solid of a generated propulsor mesh (the shroud, the boss, one vane, the hub, one blade).</summary>
    internal sealed class PropulsorPart
    {
        public string Name;
        /// <summary>Vertex indices, three per triangle, over every sub-mesh the solid has faces in.</summary>
        public int[] Indices;
    }

    /// <summary>Plain geometry: what a Unity mesh is made from, and what the offline checks measure.</summary>
    internal sealed class PropulsorMesh
    {
        public Vector3[] Vertices, Normals;
        /// <summary>Triangle indices per sub-mesh (material slot).</summary>
        public int[][] Triangles;
        public readonly List<PropulsorPart> Parts = new List<PropulsorPart>();
        public Bounds Bounds;
        public int Segments, Blades;
        /// <summary>The shroud's bore where the rotor turns (duct), or the blades' tip radius (rotor), in the mesh's units.</summary>
        public float Radius;

        public int TriangleCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Triangles.Length; i++) n += Triangles[i].Length / 3;
                return n;
            }
        }
    }

    /// <summary>
    /// The Warden's pump-jet (docs/SPEC.md 7.2). Her model carries an eight-sided ring for a duct and a six-sided hub
    /// with flat paddles for a rotor; both are replaced when the model is taken over by a shroud of aerofoil section
    /// with eleven stator vanes on a boss, and a spinner with nine skewed, twisted blades. The new meshes are built in
    /// the old meshes' own space from the old meshes' own bounds, so they sit where the old ones sat whether the model
    /// came from the content pack or from the mesh pack, and the material slots stay as they were.
    ///
    /// The builders are plain arithmetic: the offline checks build the same geometry and measure it.
    /// </summary>
    internal static class BoatPropulsorRefit
    {
        internal const int ShroudSegments = 32, StatorVanes = 11, BossSegments = 24, HubSegments = 24, RotorBlades = 9;
        /// <summary>The blades' tips against the bore they turn in.</summary>
        internal const float TipClearance = .94f;
        // The shroud's section, as shares of its greatest outer radius.
        internal const float LipRadius = .962f, ThroatRadius = .9308f, ExitRadius = .862f, TrailingRadius = .888f;
        // Along the chord, 0 at the lip and 1 at the trailing edge.
        private const float OuterCrest = .30f, InnerNose = .22f, ThroatEnd = .58f;
        internal const float StripeFrom = .60f, StripeTo = .70f;
        private const float BossFrom = .55f, BossTo = .93f, BossRadius = .24f, VaneFrom = .58f, VaneTo = .86f;
        private const float HubRadius = .34f, HubCylinder = .62f;

        // ---------------------------------------------------------------- the solid being put together

        private sealed class Solid
        {
            internal readonly List<Vector3> Points = new List<Vector3>();
            internal readonly List<int>[] Faces;
            private List<int> part;
            private readonly PropulsorMesh mesh;

            internal Solid(PropulsorMesh result, int subMeshes)
            {
                mesh = result;
                Faces = new List<int>[subMeshes];
                for (int i = 0; i < subMeshes; i++) Faces[i] = new List<int>();
            }

            internal int Add(Vector3 p) { Points.Add(p); return Points.Count - 1; }

            internal void Begin() { part = new List<int>(); }

            internal void End(string name)
            {
                mesh.Parts.Add(new PropulsorPart { Name = name, Indices = part.ToArray() });
                part = null;
            }

            internal void Tri(int sub, int a, int b, int c)
            {
                if (a == b || b == c || a == c) return;
                Faces[sub].Add(a); Faces[sub].Add(b); Faces[sub].Add(c);
                if (part != null) { part.Add(a); part.Add(b); part.Add(c); }
            }

            internal void Quad(int sub, int a, int b, int c, int d)
            {
                Tri(sub, a, b, c);
                Tri(sub, a, c, d);
            }

            /// <summary>
            /// Turns a profile about the axis. The profile is given in (z, r) and walked counter-clockwise round the
            /// material (z to the right, r up): then every face looks out of the solid. A point with r = 0 at either end is
            /// a single vertex on the axis. <paramref name="subOf"/> gives each profile segment its sub-mesh.
            /// </summary>
            internal void Revolve(float[] z, float[] r, int segments, int[] subOf)
            {
                int n = z.Length;
                int[][] ring = new int[n][];
                for (int i = 0; i < n; i++)
                {
                    bool pole = (i == 0 || i == n - 1) && r[i] <= 0f;
                    ring[i] = new int[pole ? 1 : segments];
                    if (pole) { ring[i][0] = Add(new Vector3(0f, 0f, z[i])); continue; }
                    for (int j = 0; j < segments; j++)
                    {
                        float a = 2f * Mathf.PI * j / segments;
                        ring[i][j] = Add(new Vector3(r[i] * Mathf.Cos(a), r[i] * Mathf.Sin(a), z[i]));
                    }
                }
                for (int i = 0; i + 1 < n; i++)
                {
                    int sub = subOf != null ? subOf[i] : 0;
                    for (int j = 0; j < segments; j++)
                    {
                        int k = (j + 1) % segments;
                        int a = ring[i][ring[i].Length == 1 ? 0 : j], d = ring[i][ring[i].Length == 1 ? 0 : k];
                        int b = ring[i + 1][ring[i + 1].Length == 1 ? 0 : j], c = ring[i + 1][ring[i + 1].Length == 1 ? 0 : k];
                        Quad(sub, a, b, c, d);
                    }
                }
            }

            /// <summary>
            /// Skins closed rings, the first to the last, and closes both ends with a fan about the ring's middle. The rings
            /// must run clockwise seen from the last ring towards the first: then every face looks out of the solid.
            /// </summary>
            internal void Loft(Vector3[][] rings)
            {
                int n = rings.Length, m = rings[0].Length;
                int[][] index = new int[n][];
                for (int k = 0; k < n; k++)
                {
                    index[k] = new int[m];
                    for (int j = 0; j < m; j++) index[k][j] = Add(rings[k][j]);
                }
                for (int k = 0; k + 1 < n; k++)
                    for (int j = 0; j < m; j++)
                    {
                        int next = (j + 1) % m;
                        Quad(0, index[k][j], index[k + 1][j], index[k + 1][next], index[k][next]);
                    }
                Cap(rings[0], false);
                Cap(rings[n - 1], true);
            }

            /// <summary>An end face of its own (a hard edge against the skin).</summary>
            private void Cap(Vector3[] ring, bool last)
            {
                int m = ring.Length;
                Vector3 middle = Vector3.zero;
                for (int j = 0; j < m; j++) middle += ring[j];
                int centre = Add(middle / m);
                int[] rim = new int[m];
                for (int j = 0; j < m; j++) rim[j] = Add(ring[j]);
                for (int j = 0; j < m; j++)
                {
                    int next = (j + 1) % m;
                    if (last) Tri(0, centre, rim[next], rim[j]);
                    else Tri(0, centre, rim[j], rim[next]);
                }
            }

            /// <summary>
            /// Smooth normals (every face's own, weighted by its area, summed at the vertices it shares), then everything
            /// into the mesh's own space: <paramref name="centre"/> and three unit axes with right = up x forward.
            /// </summary>
            internal void Finish(Vector3 centre, Vector3 right, Vector3 up, Vector3 forward)
            {
                int count = Points.Count;
                Vector3[] normals = new Vector3[count];
                for (int s = 0; s < Faces.Length; s++)
                {
                    List<int> f = Faces[s];
                    for (int i = 0; i < f.Count; i += 3)
                    {
                        Vector3 a = Points[f[i]], b = Points[f[i + 1]], c = Points[f[i + 2]];
                        Vector3 face = Vector3.Cross(b - a, c - a);
                        normals[f[i]] += face; normals[f[i + 1]] += face; normals[f[i + 2]] += face;
                    }
                }
                mesh.Vertices = new Vector3[count];
                mesh.Normals = new Vector3[count];
                Vector3 low = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                Vector3 high = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                for (int i = 0; i < count; i++)
                {
                    Vector3 p = Points[i], n = normals[i];
                    float length = Mathf.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
                    n = length > 1e-12f ? n / length : new Vector3(0f, 0f, 1f);
                    Vector3 v = centre + right * p.x + up * p.y + forward * p.z;
                    mesh.Vertices[i] = v;
                    mesh.Normals[i] = right * n.x + up * n.y + forward * n.z;
                    low = Vector3.Min(low, v);
                    high = Vector3.Max(high, v);
                }
                mesh.Triangles = new int[Faces.Length][];
                for (int s = 0; s < Faces.Length; s++) mesh.Triangles[s] = Faces[s].ToArray();
                mesh.Bounds = new Bounds((low + high) * .5f, high - low);
            }
        }

        // ---------------------------------------------------------------- the shroud's section

        private static float Nose(float s)
        {
            // a quarter of an ellipse: upright at the lip, level where it runs into the wall
            s = Mathf.Clamp01(s);
            return Mathf.Sqrt(Mathf.Max(0f, 1f - (1f - s) * (1f - s)));
        }

        /// <summary>The shroud's outer radius at a share of its chord (0 lip .. 1 trailing edge), for an outer radius of 1.</summary>
        internal static float OuterProfile(float t)
        {
            if (t < OuterCrest) return LipRadius + (1f - LipRadius) * Nose(t / OuterCrest);
            float u = (t - OuterCrest) / (1f - OuterCrest);
            return 1f - (1f - TrailingRadius) * u * u;
        }

        /// <summary>The bore: a bell mouth, the straight tunnel the rotor turns in, then the nozzle drawing in to the exit.</summary>
        internal static float InnerProfile(float t)
        {
            if (t < InnerNose) return LipRadius - (LipRadius - ThroatRadius) * Nose(t / InnerNose);
            if (t <= ThroatEnd) return ThroatRadius;
            float u = (t - ThroatEnd) / (1f - ThroatEnd);
            return ThroatRadius - (ThroatRadius - ExitRadius) * u * u * (3f - 2f * u);
        }

        /// <summary>The bore of the upgraded shroud where the rotor turns, for a duct whose mesh has this outer radius.</summary>
        internal static float BoreRadius(float outerRadius) { return ThroatRadius * outerRadius; }

        /// <summary>The largest rotor that turns clear inside a shroud of this outer radius.</summary>
        internal static float RotorTipRadius(float ductOuterRadius) { return TipClearance * BoreRadius(ductOuterRadius); }

        private static float BossProfile(float u)
        {
            if (u <= 0f || u >= 1f) return 0f;
            if (u < .30f) return Nose(u / .30f);
            if (u <= .55f) return 1f;
            float v = (u - .55f) / .45f;
            return 1f - v * v;
        }

        // ---------------------------------------------------------------- the builders

        private static float Along(Vector3 extents, Vector3 axis)
        {
            return Mathf.Abs(extents.x * axis.x) + Mathf.Abs(extents.y * axis.y) + Mathf.Abs(extents.z * axis.z);
        }

        /// <summary>The shroud and its stators for a duct whose axis is the mesh's own z.</summary>
        internal static PropulsorMesh BuildPumpjetDuct(Bounds bounds, bool hazardSubmesh)
        {
            return BuildPumpjetDuct(bounds, hazardSubmesh, new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f));
        }

        /// <summary>
        /// A ring nozzle of aerofoil section that fills <paramref name="bounds"/> exactly: its lip on the forward face,
        /// its trailing edge on the after face, its crest on the sides. Sub-mesh 0 is the shroud, the eleven vanes and the
        /// boss they stand on; sub-mesh 1 the warning band round the outside (in sub-mesh 0 when there is no second slot).
        /// The axes are unit vectors of the mesh's own space, right = up x forward, forward towards the bow.
        /// </summary>
        internal static PropulsorMesh BuildPumpjetDuct(Bounds bounds, bool hazardSubmesh, Vector3 right, Vector3 up, Vector3 forward)
        {
            float half = Along(bounds.extents, forward);
            float R = Mathf.Min(Along(bounds.extents, right), Along(bounds.extents, up));
            var mesh = new PropulsorMesh { Segments = ShroudSegments, Blades = StatorVanes, Radius = BoreRadius(R) };
            var solid = new Solid(mesh, hazardSubmesh ? 2 : 1);
            float chord = 2f * half;

            // The section, counter-clockwise round the material: up the bore from the exit to the lip, back over the outside.
            float[] inner = { 1f, .93f, .86f, .79f, .72f, .65f, ThroatEnd, .46f, .34f, InnerNose, .16f, .10f, .05f, .015f, 0f };
            float[] outer = { .012f, .04f, .09f, .16f, .23f, OuterCrest, .40f, .50f, StripeFrom, StripeTo, .80f, .90f, 1f };
            int points = inner.Length + outer.Length;
            float[] z = new float[points], r = new float[points];
            int[] sub = new int[points - 1];
            for (int i = 0; i < inner.Length; i++) { z[i] = half - chord * inner[i]; r[i] = R * InnerProfile(inner[i]); }
            for (int i = 0; i < outer.Length; i++)
            {
                int at = inner.Length + i;
                z[at] = half - chord * outer[i];
                r[at] = R * OuterProfile(outer[i]);
                // the segment that ends here lies in the warning band
                if (hazardSubmesh && outer[i] > StripeFrom + 1e-4f && outer[i] <= StripeTo + 1e-4f) sub[at - 1] = 1;
            }
            solid.Begin();
            solid.Revolve(z, r, ShroudSegments, sub);
            // the blunt trailing edge, a face of its own
            solid.Revolve(new[] { -half, -half }, new[] { R * TrailingRadius, R * ExitRadius }, ShroudSegments, null);
            solid.End("Shroud");

            // The boss the vanes stand on, astern of the rotor: round nose, parallel middle, fine tail.
            float bossFront = half - chord * BossFrom, bossLength = chord * (BossTo - BossFrom), bossR = R * BossRadius;
            float[] station = { 0f, .04f, .12f, .22f, .30f, .55f, .68f, .80f, .90f, .96f, 1f };
            float[] bz = new float[station.Length], br = new float[station.Length];
            for (int i = 0; i < station.Length; i++) { bz[i] = bossFront - bossLength * station[i]; br[i] = bossR * BossProfile(station[i]); }
            solid.Begin();
            solid.Revolve(bz, br, BossSegments, null);
            solid.End("Boss");

            // Eleven vanes from inside the boss to inside the wall: curved into the rotor's swirl at the nose, straight aft.
            float vaneFront = half - chord * VaneFrom, vaneChord = chord * (VaneTo - VaneFrom);
            float[] across = { 0f, .08f, .25f, .50f, .75f, 1f };
            int loop = 2 * across.Length - 2;
            float[] spans = { 0f, .5f, 1f };
            for (int v = 0; v < StatorVanes; v++)
            {
                float angle = 2f * Mathf.PI * (v + .5f) / StatorVanes;
                Vector3 radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f), tangent = new Vector3(-Mathf.Sin(angle), Mathf.Cos(angle), 0f);
                Vector3[][] rings = new Vector3[spans.Length][];
                for (int k = 0; k < spans.Length; k++)
                {
                    rings[k] = new Vector3[loop];
                    float thick = vaneChord * Mathf.Lerp(.085f, .06f, spans[k]);
                    for (int j = 0; j < loop; j++)
                    {
                        // round the section: the trailing edge, along one face to the nose, back along the other
                        bool back = j >= across.Length;
                        float u = back ? across[j - across.Length + 1] : across[across.Length - 1 - j];
                        float camber = .12f * vaneChord * (1f - u) * (1f - u);
                        float body = .5f * thick * Mathf.Sqrt(u) * (1f - u) / .3849f;
                        float s = camber + (back ? -body : body);
                        float zAt = vaneFront - vaneChord * u;
                        float t = VaneFrom + (VaneTo - VaneFrom) * u;
                        float root = .55f * bossR, tip = R * (InnerProfile(t) + .012f);
                        float radius = Mathf.Lerp(root, tip, spans[k]);
                        rings[k][j] = radial * radius + tangent * s + new Vector3(0f, 0f, zAt);
                    }
                }
                Clockwise(rings, radial, tangent);
                solid.Begin();
                solid.Loft(rings);
                solid.End("Vane");
            }
            solid.Finish(bounds.center, right, up, forward);
            return mesh;
        }

        /// <summary>The spinner and its blades for a rotor whose shaft is the mesh's own z.</summary>
        internal static PropulsorMesh BuildPumpjetRotor(Bounds bounds, float tipRadius)
        {
            return BuildPumpjetRotor(bounds, tipRadius, new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f));
        }

        /// <summary>
        /// A spinner (flat against the hull forward, a parabolic cone aft) that runs the whole length of
        /// <paramref name="bounds"/>, and nine blades whose tips turn at <paramref name="tipRadius"/> (never outside the
        /// bounds): chord and pitch change from root to tip, the tips are swept back, the sections are cambered.
        /// </summary>
        internal static PropulsorMesh BuildPumpjetRotor(Bounds bounds, float tipRadius, Vector3 right, Vector3 up, Vector3 forward)
        {
            float half = Along(bounds.extents, forward), length = 2f * half;
            float limit = Mathf.Min(Along(bounds.extents, right), Along(bounds.extents, up));
            float tip = tipRadius > 0f ? Mathf.Min(tipRadius, limit) : limit;
            var mesh = new PropulsorMesh { Segments = HubSegments, Blades = RotorBlades, Radius = tip };
            var solid = new Solid(mesh, 1);
            float hub = HubRadius * tip;

            // From the forward pole over the face and the cylinder, down the cone to the after pole.
            float coneFrom = half - HubCylinder * length, cone = length * (1f - HubCylinder);
            float[] taper = { .15f, .30f, .45f, .60f, .75f, .88f, .96f };
            int n = 4 + taper.Length + 1;
            float[] z = new float[n], r = new float[n];
            z[0] = half; r[0] = 0f;
            z[1] = half; r[1] = .82f * hub;
            z[2] = half - .04f * length; r[2] = hub;
            z[3] = coneFrom; r[3] = hub;
            for (int i = 0; i < taper.Length; i++) { z[4 + i] = coneFrom - cone * taper[i]; r[4 + i] = hub * (1f - taper[i] * taper[i]); }
            z[n - 1] = -half; r[n - 1] = 0f;
            solid.Begin();
            solid.Revolve(z, r, HubSegments, null);
            solid.End("Hub");

            float root = .90f * hub, middle = half - .33f * length;
            float[] spans = { 0f, .18f, .38f, .58f, .76f, .90f, 1f };
            float[] across = { 0f, .07f, .22f, .45f, .70f, .88f, 1f };
            int loop = 2 * across.Length - 2;
            for (int b = 0; b < RotorBlades; b++)
            {
                float angle = 2f * Mathf.PI * b / RotorBlades;
                Vector3[][] rings = new Vector3[spans.Length][];
                for (int k = 0; k < spans.Length; k++)
                {
                    float rho = spans[k], radius = Mathf.Lerp(root, tip, rho);
                    // twist: steep at the root, flat at the tip; the chord grows outward and the tip is swept back
                    float pitch = Mathf.Lerp(64f, 30f, Mathf.Pow(rho, .8f)) * Mathf.Deg2Rad;
                    float chord = length * (.50f - .10f * rho) / Mathf.Sin(pitch) * (1f - .30f * Mathf.Pow(rho, 6f));
                    float thick = chord * Mathf.Lerp(.11f, .05f, rho), skew = -26f * Mathf.Deg2Rad * rho * rho;
                    rings[k] = new Vector3[loop];
                    for (int j = 0; j < loop; j++)
                    {
                        bool back = j >= across.Length;
                        float u = back ? across[j - across.Length + 1] : across[across.Length - 1 - j];
                        float xi = chord * (.5f - u);
                        float eta = .035f * chord * 4f * u * (1f - u) + (back ? -1f : 1f) * .5f * thick * Mathf.Sqrt(u) * (1f - u) / .3849f;
                        float s = xi * Mathf.Cos(pitch) - eta * Mathf.Sin(pitch);
                        float zAt = middle + xi * Mathf.Sin(pitch) + eta * Mathf.Cos(pitch);
                        // wrapped on the cylinder of its radius: no point of a section lies outside it
                        float theta = angle + skew + s / radius;
                        rings[k][j] = new Vector3(radius * Mathf.Cos(theta), radius * Mathf.Sin(theta), zAt);
                    }
                }
                float at = angle;
                Clockwise(rings, new Vector3(Mathf.Cos(at), Mathf.Sin(at), 0f), new Vector3(-Mathf.Sin(at), Mathf.Cos(at), 0f));
                solid.Begin();
                solid.Loft(rings);
                solid.End("Blade");
            }
            solid.Finish(bounds.center, right, up, forward);
            return mesh;
        }

        /// <summary>
        /// Lofted rings must run clockwise in the plane (tangent to the right, z up) seen along the radius from outside:
        /// the first ring's turning sense is measured and all are reversed if it is the other way.
        /// </summary>
        private static void Clockwise(Vector3[][] rings, Vector3 radial, Vector3 tangent)
        {
            Vector3[] first = rings[0];
            float area = 0f;
            for (int j = 0; j < first.Length; j++)
            {
                Vector3 a = first[j], b = first[(j + 1) % first.Length];
                float ax = Vector3.Dot(a, tangent), bx = Vector3.Dot(b, tangent);
                area += ax * b.z - bx * a.z;
            }
            if (area <= 0f) return;
            for (int k = 0; k < rings.Length; k++)
            {
                Vector3[] ring = rings[k];
                for (int a = 0, b = ring.Length - 1; a < b; a++, b--)
                {
                    Vector3 tmp = ring[a];
                    ring[a] = ring[b];
                    ring[b] = tmp;
                }
            }
        }

        // ---------------------------------------------------------------- the game

        private static readonly Dictionary<int, Mesh> upgraded = new Dictionary<int, Mesh>();
        private static readonly HashSet<int> ours = new HashSet<int>();
        /// <summary>Meshes replaced so far, for the log and the in-game checks.</summary>
        internal static int Replaced { get; private set; }

        internal static bool Upgrades(string specKey) { return specKey == "UT_Warden"; }

        private static bool Is(string name, string part)
        {
            return name == part || name.StartsWith(part + "_LOD", StringComparison.Ordinal);
        }

        private static Vector3 Snap(Vector3 v)
        {
            float x = Mathf.Abs(v.x), y = Mathf.Abs(v.y), z = Mathf.Abs(v.z);
            if (x >= y && x >= z) return new Vector3(Mathf.Sign(v.x), 0f, 0f);
            return y >= z ? new Vector3(0f, Mathf.Sign(v.y), 0f) : new Vector3(0f, 0f, Mathf.Sign(v.z));
        }

        /// <summary>
        /// Replaces the duct and the rotor under a model's root (the prefab's, so every boat spawned from it has them).
        /// Returns how many meshes were replaced; a model that has neither part, or another class, is left alone.
        /// </summary>
        internal static int Apply(Transform model, string specKey)
        {
            if (!model || !Upgrades(specKey)) return 0;
            int done = 0;
            try
            {
                MeshFilter[] filters = model.GetComponentsInChildren<MeshFilter>(true);
                // the duct first: the rotor is cut to the bore of the shroud it turns in
                float bore = 0f;
                foreach (MeshFilter filter in filters)
                {
                    if (!filter || !filter.sharedMesh || !Is(filter.gameObject.name, "Duct")) continue;
                    Vector3 right, up, forward;
                    Axes(model, filter.transform, out right, out up, out forward);
                    Bounds bounds = Original(filter.sharedMesh).bounds;
                    float outer = Mathf.Min(Along(bounds.extents, right), Along(bounds.extents, up));
                    bore = Mathf.Max(bore, BoreRadius(outer) * Scale(model, filter.transform, right));
                    var renderer = filter.GetComponent<MeshRenderer>();
                    int slots = renderer ? renderer.sharedMaterials.Length : 1;
                    if (Replace(filter, delegate(Mesh old) { return BuildPumpjetDuct(old.bounds, slots >= 2 && old.subMeshCount >= 2, right, up, forward); })) done++;
                }
                foreach (MeshFilter filter in filters)
                {
                    if (!filter || !filter.sharedMesh || !Is(filter.gameObject.name, "Propeller")) continue;
                    Vector3 right, up, forward;
                    Axes(model, filter.transform, out right, out up, out forward);
                    float scale = Scale(model, filter.transform, right);
                    float tip = bore > 0f && scale > 0f ? TipClearance * bore / scale : 0f;
                    if (Replace(filter, delegate(Mesh old) { return BuildPumpjetRotor(old.bounds, tip, right, up, forward); })) done++;
                }
                if (done > 0) UndertowPlugin.Log.LogInfo("Undertow: " + specKey + " pump-jet refitted (" + done + " meshes: " + ShroudSegments +
                    "-sided shroud, " + StatorVanes + " stators, " + RotorBlades + "-bladed rotor).");
            }
            catch (Exception ex)
            {
                // the old duct and rotor are still there: a boat with a plain pump-jet, not a broken one
                UndertowPlugin.Log.LogWarning("Undertow: " + specKey + " keeps its original pump-jet: " + ex.Message);
            }
            Replaced += done;
            return done;
        }

        private static readonly Dictionary<int, Mesh> originals = new Dictionary<int, Mesh>();
        private static Mesh Original(Mesh mesh)
        {
            Mesh before;
            return originals.TryGetValue(mesh.GetInstanceID(), out before) && before ? before : mesh;
        }

        /// <summary>The model's bow, top and starboard side in a part's own space, each on the nearest of its axes.</summary>
        private static void Axes(Transform model, Transform part, out Vector3 right, out Vector3 up, out Vector3 forward)
        {
            forward = Snap(part.InverseTransformDirection(model.forward));
            up = Snap(part.InverseTransformDirection(model.up));
            if (Mathf.Abs(Vector3.Dot(forward, up)) > .5f) { forward = new Vector3(0f, 0f, 1f); up = new Vector3(0f, 1f, 0f); }
            right = Vector3.Cross(up, forward);
        }

        /// <summary>Metres of the model per unit of the part's mesh, across the shaft.</summary>
        private static float Scale(Transform model, Transform part, Vector3 right)
        {
            return model.InverseTransformVector(part.TransformVector(right)).magnitude;
        }

        private static bool Replace(MeshFilter filter, Func<Mesh, PropulsorMesh> build)
        {
            Mesh old = filter.sharedMesh;
            int id = old.GetInstanceID();
            if (ours.Contains(id)) return false;
            Mesh made;
            if (!upgraded.TryGetValue(id, out made) || !made)
            {
                PropulsorMesh shape = build(old);
                made = new Mesh();
                made.name = old.name + "_Refit";
                made.hideFlags = HideFlags.HideAndDontSave;
                made.vertices = shape.Vertices;
                made.normals = shape.Normals;
                made.uv = new Vector2[shape.Vertices.Length];
                // the renderer keeps its materials: as many sub-meshes as the old mesh had, the spare ones empty
                made.subMeshCount = Mathf.Max(old.subMeshCount, shape.Triangles.Length);
                for (int s = 0; s < shape.Triangles.Length; s++) made.SetTriangles(shape.Triangles[s], s);
                made.RecalculateBounds();
                made.UploadMeshData(false);
                upgraded[id] = made;
                ours.Add(made.GetInstanceID());
                originals[made.GetInstanceID()] = old;
            }
            filter.sharedMesh = made;
            return true;
        }
    }
}
