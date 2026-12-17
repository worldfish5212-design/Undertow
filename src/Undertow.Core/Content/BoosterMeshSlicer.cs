using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>One exported mesh level in the model root's space (+Z nose): positions, triangles, a normal and UV per corner.</summary>
    internal sealed class BoosterMeshData
    {
        internal Vector3[] Verts;
        internal int[] Tris;
        internal Vector3[] CornerNormals;
        internal Vector2[] CornerUv;
        /// <summary>The first triangle of the interstage bulkhead cap (a separate sub-mesh), or -1 when none.</summary>
        internal int CapTriangleStart = -1;
        internal float CapZ, CapRadius;

        internal int TriangleCount { get { return Tris == null ? 0 : Tris.Length / 3; } }
    }

    /// <summary>
    /// The spent rocket motor of a rocket-assisted torpedo (Core 0.0.30): RDT-22 and AShM-300T drop their boosters at
    /// separation, and the merged st_rdt22 / st_ashm300t model also carries the white LT-324 payload on its nose. The
    /// booster-only mesh keeps the triangles aft of the measured interstage (<see cref="SliceBoosterOnly"/>: the motor,
    /// nozzle, tail fins and on AShM-300T the wings) and closes the open front with a flat dark bulkhead.
    ///
    /// Interstage stations, measured on art/stores/models/build (Unity model-root z, +Z nose):
    ///   st_rdt22    z -3.15 .. 3.15: white payload fairing z &gt; 0.60 (r 0.200), its 0.208 m aft lip 0.53 .. 0.60, the
    ///               grey adapter cone 0.53 .. 0.20 (r 0.208 -> 0.2665), booster body to the nozzle -3.15: split 0.53.
    ///   st_ashm300t z -3.06 .. 3.06: round torpedo head (r 0.162) z &gt; 2.26, the square shoulder of the carrier body at
    ///               2.26 (r 0.162 -> 0.27), wings z -0.76 .. 0.51, booster section and nozzle to -3.06: split 2.26.
    /// The pure part is checked offline against the embedded exports.
    /// </summary>
    internal static class BoosterMeshSlicer
    {
        internal const float Rdt22SplitZ = 0.53f;
        internal const float Ashm300tSplitZ = 2.26f;
        /// <summary>Triangles whose centroid is within this of the split still belong to the booster (export rounding).</summary>
        internal const float SplitTolerance = 1e-3f;
        internal const int CapSegments = 24;

        /// <summary>The interstage z of a booster model id, or NaN for a model without a separable booster.</summary>
        internal static float SplitZFor(string id)
        {
            if (id == "st_rdt22") return Rdt22SplitZ;
            if (id == "st_ashm300t") return Ashm300tSplitZ;
            return float.NaN;
        }

        internal static bool Supports(string id) { return !float.IsNaN(SplitZFor(id)); }

        /// <summary>
        /// The booster-only mesh: the triangles with centroid z &lt;= <paramref name="splitZ"/> (compacted), plus a flat
        /// disc facing +Z at the front rim (its own corner normals +Z and UV 0, from <see cref="BoosterMeshData.CapTriangleStart"/>)
        /// fanned onto the rim's own innermost ring of vertices, so it closes the opening exactly at every level of detail.
        /// Null when nothing lies aft of the split.
        /// </summary>
        internal static BoosterMeshData SliceBoosterOnly(BoosterMeshData mesh, float splitZ)
        {
            if (mesh == null || mesh.Verts == null || mesh.Tris == null || mesh.Tris.Length < 3 || float.IsNaN(splitZ)) return null;
            bool hasNormals = mesh.CornerNormals != null && mesh.CornerNormals.Length == mesh.Tris.Length;
            bool hasUv = mesh.CornerUv != null && mesh.CornerUv.Length == mesh.Tris.Length;
            var remap = new int[mesh.Verts.Length];
            for (int i = 0; i < remap.Length; i++) remap[i] = -1;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            for (int t = 0; t + 2 < mesh.Tris.Length; t += 3)
            {
                int a = mesh.Tris[t], b = mesh.Tris[t + 1], c = mesh.Tris[t + 2];
                if (a < 0 || b < 0 || c < 0 || a >= mesh.Verts.Length || b >= mesh.Verts.Length || c >= mesh.Verts.Length) return null;
                float centroidZ = (mesh.Verts[a].z + mesh.Verts[b].z + mesh.Verts[c].z) / 3f;
                if (centroidZ > splitZ + SplitTolerance) continue;
                for (int k = 0; k < 3; k++)
                {
                    int v = mesh.Tris[t + k];
                    if (remap[v] < 0) { remap[v] = verts.Count; verts.Add(mesh.Verts[v]); }
                    tris.Add(remap[v]);
                    normals.Add(hasNormals ? mesh.CornerNormals[t + k] : Vector3.zero);
                    uvs.Add(hasUv ? mesh.CornerUv[t + k] : Vector2.zero);
                }
            }
            if (tris.Count == 0) return null;

            // the front rim: the foremost kept station, and its innermost ring (the opening the payload left)
            float rimZ = float.NegativeInfinity;
            for (int i = 0; i < verts.Count; i++) if (verts[i].z > rimZ) rimZ = verts[i].z;
            float inner = float.PositiveInfinity;
            for (int i = 0; i < verts.Count; i++)
            {
                if (verts[i].z < rimZ - .005f) continue;
                float r = Radial(verts[i]);
                if (r > 1e-3f && r < inner) inner = r;
            }
            var result = new BoosterMeshData();
            result.CapZ = Math.Min(splitZ, rimZ);
            if (float.IsInfinity(inner)) inner = 0f;
            result.CapRadius = inner;
            if (inner > 1e-3f)
            {
                var ring = new List<Vector3>();
                for (int i = 0; i < verts.Count; i++)
                {
                    if (verts[i].z < rimZ - .005f) continue;
                    float r = Radial(verts[i]);
                    if (r < 1e-3f || r > inner * 1.04f) continue;
                    ring.Add(verts[i]);
                }
                ring = SortedRing(ring);
                if (ring.Count < 3)
                {
                    ring.Clear();
                    for (int k = 0; k < CapSegments; k++)
                    {
                        float angle = 2f * Mathf.PI * k / CapSegments;
                        ring.Add(new Vector3(Mathf.Cos(angle) * inner, Mathf.Sin(angle) * inner, result.CapZ));
                    }
                }
                result.CapTriangleStart = tris.Count / 3;
                var centre = new Vector3(0f, 0f, result.CapZ);
                int centreIndex = verts.Count;
                verts.Add(centre);
                int first = verts.Count;
                for (int k = 0; k < ring.Count; k++) verts.Add(new Vector3(ring[k].x, ring[k].y, result.CapZ));
                for (int k = 0; k < ring.Count; k++)
                {
                    int p = first + k, q = first + (k + 1) % ring.Count;
                    // front face towards +Z: (b - a) x (c - a) points along +Z
                    Vector3 n = Vector3.Cross(verts[p] - centre, verts[q] - centre);
                    if (n.z >= 0f) { tris.Add(centreIndex); tris.Add(p); tris.Add(q); }
                    else { tris.Add(centreIndex); tris.Add(q); tris.Add(p); }
                    for (int j = 0; j < 3; j++) { normals.Add(Vector3.forward); uvs.Add(Vector2.zero); }
                }
            }
            result.Verts = verts.ToArray();
            result.Tris = tris.ToArray();
            result.CornerNormals = normals.ToArray();
            result.CornerUv = uvs.ToArray();
            return result;
        }

        private static float Radial(Vector3 v) { return (float)Math.Sqrt(v.x * v.x + v.y * v.y); }

        /// <summary>The ring's points in angle order round the axis, near-duplicates (split normals, seams) dropped.</summary>
        private static List<Vector3> SortedRing(List<Vector3> points)
        {
            var angles = new List<double>();
            var sorted = new List<Vector3>();
            for (int i = 0; i < points.Count; i++)
            {
                double a = Math.Atan2(points[i].y, points[i].x);
                int at = 0;
                while (at < angles.Count && angles[at] < a) at++;
                angles.Insert(at, a);
                sorted.Insert(at, points[i]);
            }
            var unique = new List<Vector3>();
            for (int i = 0; i < sorted.Count; i++)
            {
                if (unique.Count > 0)
                {
                    Vector3 last = unique[unique.Count - 1];
                    if (Math.Abs(last.x - sorted[i].x) < 1e-4f && Math.Abs(last.y - sorted[i].y) < 1e-4f) continue;
                }
                unique.Add(sorted[i]);
            }
            if (unique.Count > 1)
            {
                Vector3 a = unique[0], b = unique[unique.Count - 1];
                if (Math.Abs(a.x - b.x) < 1e-4f && Math.Abs(a.y - b.y) < 1e-4f) unique.RemoveAt(unique.Count - 1);
            }
            return unique;
        }

        /// <summary>One level of an embedded export (<see cref="TorpedoRotorExtractor.ReadExport"/>) as slicer input; null when it does not read.</summary>
        internal static BoosterMeshData ReadLevel(string json, int lod)
        {
            Vector3[] verts; int[] tris; Vector3[] normals; Vector2[] uv;
            if (!TorpedoRotorExtractor.ReadExport(json, lod, out verts, out tris, out normals, out uv)) return null;
            return new BoosterMeshData { Verts = verts, Tris = tris, CornerNormals = normals, CornerUv = uv };
        }

        // ---------------------------------------------------------------- in the game

        private sealed class Sliced
        {
            internal Mesh Mesh;
            internal Matrix4x4 ToRoot;
        }

        private static readonly Dictionary<Mesh, Sliced> cache = new Dictionary<Mesh, Sliced>();
        private static readonly Dictionary<string, string> exports = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<Material, Material> bulkheads = new Dictionary<Material, Material>();
        private static bool warned;

        /// <summary>
        /// Turns a separated carrier visual (st_rdt22 / st_ashm300t) into its booster only: every LOD mesh of the model is
        /// replaced by its sliced twin (built once per source mesh from the embedded export, in the booster's own atlas),
        /// with the dark interstage bulkhead as a second sub-mesh. Returns how many meshes were replaced.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int ApplyBoosterOnly(GameObject carrierVisual)
        {
            if (!carrierVisual) return 0;
            int replaced = 0;
            try
            {
                Transform root = carrierVisual.transform;
                foreach (var filter in carrierVisual.GetComponentsInChildren<MeshFilter>(true))
                {
                    Mesh source = filter.sharedMesh;
                    if (!source) continue;
                    string id = TorpedoRotorExtractor.ExportIdOf(source.name);
                    if (id == null || !Supports(id)) continue;
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (!renderer) continue;
                    int lod = source.name.IndexOf("_LOD1", StringComparison.Ordinal) >= 0 ? 1 : 0;
                    Matrix4x4 toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                    Mesh sliced = SlicedMesh(source, id, lod, toRoot);
                    if (!sliced) continue;
                    filter.sharedMesh = sliced;
                    Material[] own = renderer.sharedMaterials;
                    Material body = own != null && own.Length > 0 ? own[0] : null;
                    renderer.sharedMaterials = new[] { body, Bulkhead(body) };
                    replaced++;
                }
            }
            catch (Exception ex)
            {
                if (!warned && UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow booster slice: " + ex.Message);
                warned = true;
            }
            return replaced;
        }

        private static Mesh SlicedMesh(Mesh source, string id, int lod, Matrix4x4 toRoot)
        {
            Sliced known;
            if (cache.TryGetValue(source, out known) && (known == null || known.ToRoot == toRoot)) return known != null ? known.Mesh : null;
            Mesh made = null;
            string json = Export(id);
            BoosterMeshData level = json != null ? ReadLevel(json, lod) : null;
            if (level != null && Matches(source, level, toRoot))
            {
                BoosterMeshData cut = SliceBoosterOnly(level, SplitZFor(id));
                if (cut != null) made = Build(source.name + "_UT_Booster", cut, toRoot.inverse);
            }
            cache[source] = made ? new Sliced { Mesh = made, ToRoot = toRoot } : null;
            return made;
        }

        /// <summary>The live mesh is this export level: same bounds in the root's space and about the same triangle count.</summary>
        private static bool Matches(Mesh source, BoosterMeshData level, Matrix4x4 toRoot)
        {
            Bounds export = new Bounds(level.Verts[0], Vector3.zero);
            for (int i = 1; i < level.Verts.Length; i++) export.Encapsulate(level.Verts[i]);
            Bounds local = source.bounds;
            Bounds live = new Bounds(toRoot.MultiplyPoint3x4(local.min), Vector3.zero);
            for (int k = 0; k < 8; k++)
                live.Encapsulate(toRoot.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? local.min.x : local.max.x,
                    (k & 2) == 0 ? local.min.y : local.max.y, (k & 4) == 0 ? local.min.z : local.max.z)));
            float tolerance = 0.01f + 0.005f * export.size.z;
            if ((live.min - export.min).magnitude > tolerance || (live.max - export.max).magnitude > tolerance) return false;
            long indices = 0;
            for (int s = 0; s < source.subMeshCount; s++) indices += source.GetIndexCount(s);
            return indices == 0 || Math.Abs(indices / 3 - level.TriangleCount) <= Math.Max(2, level.TriangleCount / 150);
        }

        private static Mesh Build(string name, BoosterMeshData cut, Matrix4x4 space)
        {
            int count = cut.Tris.Length;
            var p = new Vector3[count];
            var n = new Vector3[count];
            var u = new Vector2[count];
            var body = new List<int>();
            var cap = new List<int>();
            int capStart = cut.CapTriangleStart >= 0 ? cut.CapTriangleStart * 3 : count;
            for (int i = 0; i < count; i++)
            {
                p[i] = space.MultiplyPoint3x4(cut.Verts[cut.Tris[i]]);
                n[i] = space.MultiplyVector(cut.CornerNormals[i]).normalized;
                u[i] = cut.CornerUv[i];
                (i < capStart ? body : cap).Add(i);
            }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = p;
            mesh.normals = n;
            mesh.uv = u;
            mesh.subMeshCount = 2;
            mesh.SetTriangles(body, 0);
            mesh.SetTriangles(cap, 1);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            return mesh;
        }

        /// <summary>A dark, matt copy of the booster's own material for the bulkhead.</summary>
        private static Material Bulkhead(Material like)
        {
            Material made;
            if (like && bulkheads.TryGetValue(like, out made) && made) return made;
            Shader shader = like ? like.shader : null;
            if (!shader) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) return like;
            made = like ? new Material(like) : new Material(shader);
            made.name = "UT_BoosterBulkhead";
            made.hideFlags = HideFlags.HideAndDontSave;
            var dark = new Color(.07f, .072f, .078f, 1f);
            if (made.HasProperty("_BaseMap")) made.SetTexture("_BaseMap", null);
            if (made.HasProperty("_MainTex")) made.SetTexture("_MainTex", null);
            if (made.HasProperty("_MetallicGlossMap")) made.SetTexture("_MetallicGlossMap", null);
            made.DisableKeyword("_METALLICSPECGLOSSMAP");
            if (made.HasProperty("_BaseColor")) made.SetColor("_BaseColor", dark);
            if (made.HasProperty("_Color")) made.SetColor("_Color", dark);
            if (made.HasProperty("_Metallic")) made.SetFloat("_Metallic", .35f);
            if (made.HasProperty("_Smoothness")) made.SetFloat("_Smoothness", .2f);
            if (like) bulkheads[like] = made;
            return made;
        }

        private static string Export(string id)
        {
            string json;
            if (exports.TryGetValue(id, out json)) return json;
            json = null;
            using (Stream stream = MeshResource.Open(TorpedoRotorExtractor.ResourcePrefix + id + ".json"))
            {
                if (stream != null)
                    using (var reader = new StreamReader(stream)) json = reader.ReadToEnd();
            }
            exports[id] = json;
            return json;
        }
    }
}
