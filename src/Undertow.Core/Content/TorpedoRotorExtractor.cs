using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>What <see cref="TorpedoRotorExtractor.SplitRotorGeometry"/> found: triangle numbers per part.</summary>
    internal sealed class RotorSplit
    {
        /// <summary>Everything that stays still: body, shroud, fins, hub, nozzle.</summary>
        internal int[] HullTriangles = new int[0];
        /// <summary>The forward rotor's blades (the only rotor on a single-rotor torpedo).</summary>
        internal int[] ForeTriangles = new int[0];
        /// <summary>The aft rotor of a contra-rotating pair; empty otherwise.</summary>
        internal int[] AftTriangles = new int[0];
        internal int ForeBlades, AftBlades, Components;
        /// <summary>Axial centre of each rotor, in the space the vertices were given in (+Z = nose).</summary>
        internal float ForeZ, AftZ;

        internal int BladeCount { get { return ForeBlades + AftBlades; } }
        internal int RotorCount { get { return (ForeBlades > 0 ? 1 : 0) + (AftBlades > 0 ? 1 : 0); } }
    }

    /// <summary>The meshes made from one source mesh: the still hull and the turning rotors.</summary>
    internal sealed class RotorMeshes
    {
        /// <summary>Replaces the source mesh, in the source mesh's own space.</summary>
        internal Mesh Hull;
        /// <summary>Blades re-centred on their rotor's axis point (0, 0, z) in the model root's space.</summary>
        internal Mesh Fore, Aft;
        internal float ForeZ, AftZ;
        internal int ForeBlades, AftBlades;
        internal Matrix4x4 ToRoot;
    }

    /// <summary>
    /// Splits a torpedo model's own tail blades out of its static mesh so they can turn (docs/SPEC.md 8.1).
    /// The art pipeline (art/stores/models/tools/build_models.js) writes every blade as a separate thin plate of
    /// variable tessellation; the hull, the shroud, the fins and the hub are separate pieces too. Vertices are welded by
    /// position only, so a hard-edged FBX import (split normals) still gives one piece per blade, and the pieces
    /// that are blades are told from fins and strakes by where and how big they are: short along the axis, in the
    /// aft part of the body, rooted near the hub and inside the radius of the body or its shroud.
    ///
    /// <see cref="SplitRotorGeometry"/> is plain arithmetic and is checked offline against the exported meshes.
    /// </summary>
    internal static class TorpedoRotorExtractor
    {
        /// <summary>Position weld grid, m (grown for very large models).</summary>
        internal const float WeldMetres = 0.0005f;
        internal const int MinBladeTris = 4, MaxBladeTris = 80;
        /// <summary>Fewer blades than this at one station are not a rotor.</summary>
        internal const int MinBladesPerRotor = 2;
        /// <summary>Two blade stations at least this far apart along the axis are two rotors, m.</summary>
        internal const float RotorSeparationMetres = 0.05f;
        internal const string ResourcePrefix = "Undertow.StoreMesh.";

        private struct Cell : IEquatable<Cell>
        {
            private readonly int x, y, z;
            internal Cell(int x, int y, int z) { this.x = x; this.y = y; this.z = z; }
            public bool Equals(Cell o) { return x == o.x && y == o.y && z == o.z; }
            public override bool Equals(object obj) { return obj is Cell && Equals((Cell)obj); }
            public override int GetHashCode() { unchecked { return (x * 73856093) ^ (y * 19349663) ^ (z * 83492791); } }
        }

        private sealed class Piece
        {
            internal int Tris;
            internal float MinZ = float.PositiveInfinity, MaxZ = float.NegativeInfinity;
            internal float MinR = float.PositiveInfinity, MaxR = float.NegativeInfinity;
            internal double SumX, SumY;
            internal int Corners;
            internal int Rotor; // 0 hull, 1 fore, 2 aft
            internal float CentreZ { get { return 0.5f * (MinZ + MaxZ); } }
        }

        private static int Find(int[] parent, int a)
        {
            while (parent[a] != a)
            {
                parent[a] = parent[parent[a]];
                a = parent[a];
            }
            return a;
        }

        private static int Quantize(float v, float cell)
        {
            return (int)Math.Round((double)v / cell);
        }

        /// <summary>
        /// Splits a triangle list (vertices in the model root's space: +Z nose, -Z tail, the body's axis on X = Y = 0)
        /// into still hull triangles and the blades of up to two rotors. A model without blades gives everything back
        /// as hull and no rotor.
        /// </summary>
        internal static RotorSplit SplitRotorGeometry(Vector3[] verts, int[] tris)
        {
            var result = new RotorSplit();
            if (verts == null || tris == null || verts.Length == 0 || tris.Length < 3) return result;
            int triCount = tris.Length / 3;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            for (int i = 0; i < verts.Length; i++)
            {
                if (verts[i].z < minZ) minZ = verts[i].z;
                if (verts[i].z > maxZ) maxZ = verts[i].z;
            }
            float length = maxZ - minZ;
            var hullAll = new int[triCount];
            for (int t = 0; t < triCount; t++) hullAll[t] = t;
            result.HullTriangles = hullAll;
            if (!(length > 0f) || float.IsInfinity(length)) return result;

            // 1. weld by position alone
            float cell = WeldMetres * Mathf.Max(1f, length / 10f);
            var cells = new Dictionary<Cell, int>();
            var rep = new int[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                var key = new Cell(Quantize(verts[i].x, cell), Quantize(verts[i].y, cell), Quantize(verts[i].z, cell));
                int r;
                if (!cells.TryGetValue(key, out r)) { r = i; cells.Add(key, i); }
                rep[i] = r;
            }

            // 2. connected pieces
            var parent = new int[verts.Length];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            for (int t = 0; t < triCount; t++)
            {
                int a = tris[3 * t], b = tris[3 * t + 1], c = tris[3 * t + 2];
                if (a < 0 || b < 0 || c < 0 || a >= verts.Length || b >= verts.Length || c >= verts.Length) return result;
                int ra = Find(parent, rep[a]), rb = Find(parent, rep[b]), rc = Find(parent, rep[c]);
                if (rb != ra) parent[rb] = ra;
                rc = Find(parent, rc);
                if (rc != ra) parent[rc] = ra;
            }
            var pieceOf = new int[triCount];
            var index = new Dictionary<int, int>();
            var pieces = new List<Piece>();
            for (int t = 0; t < triCount; t++)
            {
                int root = Find(parent, rep[tris[3 * t]]);
                int p;
                if (!index.TryGetValue(root, out p))
                {
                    p = pieces.Count;
                    index.Add(root, p);
                    pieces.Add(new Piece());
                }
                pieceOf[t] = p;
                Piece piece = pieces[p];
                piece.Tris++;
                for (int k = 0; k < 3; k++)
                {
                    Vector3 v = verts[tris[3 * t + k]];
                    float r = Mathf.Sqrt(v.x * v.x + v.y * v.y);
                    if (v.z < piece.MinZ) piece.MinZ = v.z;
                    if (v.z > piece.MaxZ) piece.MaxZ = v.z;
                    if (r < piece.MinR) piece.MinR = r;
                    if (r > piece.MaxR) piece.MaxR = r;
                    piece.SumX += v.x;
                    piece.SumY += v.y;
                    piece.Corners++;
                }
            }
            result.Components = pieces.Count;

            // 3. the radius blades must stay inside: the body's or its shroud's (the large pieces)
            float reference = 0f, anyRadius = 0f;
            for (int p = 0; p < pieces.Count; p++)
            {
                anyRadius = Mathf.Max(anyRadius, pieces[p].MaxR);
                if (pieces[p].Tris > MaxBladeTris) reference = Mathf.Max(reference, pieces[p].MaxR);
            }
            if (!(reference > 0f)) reference = anyRadius;
            if (!(reference > 0f)) return result;

            float thickness = Mathf.Max(0.12f, 0.02f * length);
            float aftZone = Mathf.Max(0.6f, 0.15f * length);
            var candidates = new List<int>();
            for (int p = 0; p < pieces.Count; p++)
            {
                Piece piece = pieces[p];
                if (piece.Tris < MinBladeTris || piece.Tris > MaxBladeTris) continue;
                if (piece.MaxZ - piece.MinZ > thickness) continue;                  // fins and strakes run along the body
                if (piece.CentreZ - minZ > aftZone) continue;                        // only the tail turns
                if (piece.MaxR > reference * 1.02f) continue;                        // fins stand out past the body/shroud
                if (piece.MaxR - piece.MinR < 0.25f * reference) continue;           // a blade reaches out radially
                if (piece.MinR > 0.6f * reference) continue;                         // ... from the hub
                double cx = piece.SumX / Math.Max(1, piece.Corners), cy = piece.SumY / Math.Max(1, piece.Corners);
                // Reject axis-centred hubs, caps and continuous shrouds even at low tessellation.
                double offset = Math.Sqrt(cx * cx + cy * cy);
                if (offset < .2 * piece.MaxR || offset > reference) continue;
                candidates.Add(p);
            }

            // 4. stations along the axis: nose-most first
            for (int i = 1; i < candidates.Count; i++)
            {
                int c = candidates[i];
                int j = i - 1;
                while (j >= 0 && pieces[candidates[j]].CentreZ < pieces[c].CentreZ)
                {
                    candidates[j + 1] = candidates[j];
                    j--;
                }
                candidates[j + 1] = c;
            }
            float gap = Mathf.Max(RotorSeparationMetres, 0.006f * length);
            var stations = new List<List<int>>();
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i == 0 || pieces[candidates[i - 1]].CentreZ - pieces[candidates[i]].CentreZ >= gap)
                    stations.Add(new List<int>());
                stations[stations.Count - 1].Add(candidates[i]);
            }
            var rotors = new List<List<int>>();
            for (int s = 0; s < stations.Count; s++)
                if (stations[s].Count >= MinBladesPerRotor) rotors.Add(stations[s]);
            if (rotors.Count == 0) return result;

            double foreZ = 0.0, aftZ = 0.0;
            for (int r = 0; r < rotors.Count; r++)
            {
                int which = r == 0 ? 1 : 2;
                for (int k = 0; k < rotors[r].Count; k++)
                {
                    Piece piece = pieces[rotors[r][k]];
                    piece.Rotor = which;
                    if (which == 1) { result.ForeBlades++; foreZ += piece.CentreZ; }
                    else { result.AftBlades++; aftZ += piece.CentreZ; }
                }
            }
            result.ForeZ = (float)(foreZ / Math.Max(1, result.ForeBlades));
            result.AftZ = result.AftBlades > 0 ? (float)(aftZ / result.AftBlades) : 0f;

            var hull = new List<int>(triCount);
            var fore = new List<int>();
            var aft = new List<int>();
            for (int t = 0; t < triCount; t++)
            {
                int which = pieces[pieceOf[t]].Rotor;
                if (which == 1) fore.Add(t);
                else if (which == 2) aft.Add(t);
                else hull.Add(t);
            }
            result.HullTriangles = hull.ToArray();
            result.ForeTriangles = fore.ToArray();
            result.AftTriangles = aft.ToArray();
            return result;
        }

        // ---------------------------------------------------------------- the exported meshes (art/stores/models/build)

        /// <summary>
        /// One level of an exported store mesh (build_models.js) in Unity's model-root space: positions are written in
        /// Blender's axes and become (-x, z, -y) here, the same conversion the FBX import makes (+Z nose, +Y up).
        /// Normals and UVs are per triangle corner. The conversion mirrors, so each triangle's corners are given back
        /// in the order (0, 2, 1) that faces the way its normals do.
        /// </summary>
        internal static bool ReadExport(string json, int lod, out Vector3[] verts, out int[] tris, out Vector3[] cornerNormals, out Vector2[] cornerUv)
        {
            verts = null; tris = null; cornerNormals = null; cornerUv = null;
            if (string.IsNullOrEmpty(json)) return false;
            // a plain scan of the export's flat number arrays: no JSON library (keeps it pure managed and offline-testable)
            int level, levelEnd;
            if (!FindLevel(json, lod, out level, out levelEnd)) return false;
            return ConvertExport(Numbers(json, level, levelEnd, "verts"), Numbers(json, level, levelEnd, "normals"),
                Numbers(json, level, levelEnd, "uv"), Numbers(json, level, levelEnd, "tris"), out verts, out tris, out cornerNormals, out cornerUv);
        }

        /// <summary>
        /// The conversion <see cref="ReadExport"/> makes, on the flat arrays of one exported mesh: positions (-x, z, -y),
        /// corners (0, 2, 1), corner normals (-nx, nz, -ny), corner UVs as given. Also used by StrategicRuntimeMeshBuilder
        /// for each part of a multi-part level.
        /// </summary>
        internal static bool ConvertExport(float[] v, float[] n, float[] uv, float[] tf, out Vector3[] verts, out int[] tris,
            out Vector3[] cornerNormals, out Vector2[] cornerUv)
        {
            verts = null; tris = null; cornerNormals = null; cornerUv = null;
            if (tf == null) return false;
            int[] t = new int[tf.Length];
            for (int i = 0; i < tf.Length; i++)
            {
                t[i] = (int)tf[i];
                if (t[i] != tf[i] || t[i] < 0) return false;
            }
            if (v == null || t == null || n == null || uv == null || v.Length % 3 != 0 || t.Length % 3 != 0 ||
                n.Length != t.Length * 3 || uv.Length != t.Length * 2) return false;
            int vertexCount = v.Length / 3;
            for (int i = 0; i < t.Length; i++)
                if (t[i] >= vertexCount) return false;
            verts = new Vector3[vertexCount];
            for (int i = 0; i < verts.Length; i++) verts[i] = new Vector3(-v[3 * i], v[3 * i + 2], -v[3 * i + 1]);
            tris = new int[t.Length];
            cornerNormals = new Vector3[t.Length];
            cornerUv = new Vector2[t.Length];
            for (int f = 0; f < t.Length / 3; f++)
            {
                for (int k = 0; k < 3; k++)
                {
                    int from = 3 * f + (k == 0 ? 0 : k == 1 ? 2 : 1);
                    int to = 3 * f + k;
                    tris[to] = t[from];
                    cornerNormals[to] = new Vector3(-n[3 * from], n[3 * from + 2], -n[3 * from + 1]);
                    cornerUv[to] = new Vector2(uv[2 * from], uv[2 * from + 1]);
                }
            }
            return true;
        }

        // The span of the lod-th object of the top-level "lods" array, braces included.
        internal static bool FindLevel(string json, int lod, out int start, out int end)
        {
            start = end = -1;
            if (lod < 0) return false;
            int key = json.IndexOf("\"lods\"", StringComparison.Ordinal);
            if (key < 0) return false;
            int i = json.IndexOf('[', key);
            if (i < 0) return false;
            int depth = 0, index = -1;
            bool quoted = false;
            for (i = i + 1; i < json.Length; i++)
            {
                char c = json[i];
                if (quoted)
                {
                    if (c == '\\') i++;
                    else if (c == '"') quoted = false;
                    continue;
                }
                if (c == '"') { quoted = true; continue; }
                if (c == '{' || c == '[')
                {
                    if (depth == 0 && c == '{' && ++index == lod) start = i;
                    depth++;
                }
                else if (c == '}' || c == ']')
                {
                    if (depth == 0) return false;
                    depth--;
                    if (depth == 0 && start >= 0) { end = i; return true; }
                }
            }
            return false;
        }

        // The flat number array under a key inside [start, end], or null.
        internal static float[] Numbers(string json, int start, int end, string name)
        {
            string key = "\"" + name + "\"";
            int at = json.IndexOf(key, start, end - start, StringComparison.Ordinal);
            if (at < 0) return null;
            int i = at + key.Length;
            while (i < end && json[i] != ':') i++;
            while (i < end && json[i] != '[') i++;
            if (i >= end) return null;
            var values = new List<float>();
            int from = i + 1;
            for (i = from; i <= end; i++)
            {
                char c = json[i];
                if (c != ',' && c != ']') continue;
                int a = from, b = i;
                while (a < b && char.IsWhiteSpace(json[a])) a++;
                while (b > a && char.IsWhiteSpace(json[b - 1])) b--;
                if (b > a)
                {
                    double value;
                    if (!double.TryParse(json.Substring(a, b - a), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return null;
                    values.Add((float)value);
                }
                else if (c == ',') return null;
                if (c == ']') return values.ToArray();
                from = i + 1;
            }
            return null;
        }

        /// <summary>The export id of a store mesh: "st_ht533_LOD0" (or "st_ht533_LOD0 Instance") gives "st_ht533".</summary>
        internal static string ExportIdOf(string meshName)
        {
            if (string.IsNullOrEmpty(meshName)) return null;
            int at = meshName.IndexOf("_LOD", StringComparison.Ordinal);
            if (at <= 0) return null;
            return meshName.Substring(0, at).Trim();
        }

        internal static bool IsLevelZero(string name)
        {
            return name != null && name.IndexOf("_LOD0", StringComparison.Ordinal) >= 0;
        }

        // ---------------------------------------------------------------- in the game

        private static readonly Dictionary<Mesh, RotorMeshes> cache = new Dictionary<Mesh, RotorMeshes>();
        private static readonly Dictionary<string, string> exports = new Dictionary<string, string>(StringComparer.Ordinal);
        private static bool warned;

        internal static RotorMeshes Extract(Mesh sourceMesh)
        {
            return Extract(sourceMesh, Matrix4x4.identity);
        }

        /// <summary>
        /// The turning rotors and the still hull of one source mesh, made once per mesh (and per placement in the
        /// model) and kept for the session. <paramref name="toRoot"/> takes the mesh's own space to the model root's.
        /// Null when the mesh has no blades: then nothing is to be added to the model.
        /// </summary>
        internal static RotorMeshes Extract(Mesh sourceMesh, Matrix4x4 toRoot)
        {
            if (!sourceMesh) return null;
            RotorMeshes known;
            if (cache.TryGetValue(sourceMesh, out known) && (known == null || known.ToRoot == toRoot)) return known;
            RotorMeshes made = null;
            try
            {
                made = FromExport(sourceMesh, toRoot);
                if (made == null && sourceMesh.isReadable) made = FromReadable(sourceMesh, toRoot);
            }
            catch (Exception ex)
            {
                made = null;
                if (!warned) { warned = true; UndertowPlugin.Log.LogWarning("Undertow torpedo rotor: " + ex.Message); }
            }
            cache[sourceMesh] = made;
            return made;
        }

        private static string ExportJson(string id)
        {
            string json;
            if (exports.TryGetValue(id, out json)) return json;
            json = null;
            using (var stream = MeshResource.Open(ResourcePrefix + id + ".json"))
            {
                if (stream != null)
                    using (var reader = new System.IO.StreamReader(stream)) json = reader.ReadToEnd();
            }
            exports[id] = json;
            return json;
        }

        private static Bounds RootBounds(Bounds local, Matrix4x4 toRoot)
        {
            Vector3 first = toRoot.MultiplyPoint3x4(local.min);
            var b = new Bounds(first, Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y,
                    (i & 4) == 0 ? local.min.z : local.max.z);
                b.Encapsulate(toRoot.MultiplyPoint3x4(corner));
            }
            return b;
        }

        /// <summary>The mesh in the content pack is not readable on the CPU: its exported twin is embedded in this plugin.</summary>
        private static RotorMeshes FromExport(Mesh source, Matrix4x4 toRoot)
        {
            string id = ExportIdOf(source.name);
            if (id == null || !IsLevelZero(source.name)) return null;
            string json = ExportJson(id);
            if (json == null) return null;
            Vector3[] verts; int[] tris; Vector3[] normals; Vector2[] uv;
            if (!ReadExport(json, 0, out verts, out tris, out normals, out uv)) return null;
            // the same model: its bounds in the root's space and its triangle count
            Bounds export = new Bounds(verts[0], Vector3.zero);
            for (int i = 1; i < verts.Length; i++) export.Encapsulate(verts[i]);
            Bounds live = RootBounds(source.bounds, toRoot);
            float tolerance = 0.01f + 0.005f * export.size.z;
            if ((live.min - export.min).magnitude > tolerance || (live.max - export.max).magnitude > tolerance) return null;
            long indices = 0;
            for (int s = 0; s < source.subMeshCount; s++) indices += source.GetIndexCount(s);
            if (indices > 0 && Math.Abs(indices / 3 - tris.Length / 3) > Math.Max(2, tris.Length / 150)) return null;

            RotorSplit split = SplitRotorGeometry(verts, tris);
            if (split.ForeBlades == 0) return null;
            Matrix4x4 fromRoot = toRoot.inverse;
            var made = new RotorMeshes { ToRoot = toRoot, ForeZ = split.ForeZ, AftZ = split.AftZ, ForeBlades = split.ForeBlades, AftBlades = split.AftBlades };
            made.Hull = Corners(source.name + "_UT_Hull", split.HullTriangles, verts, tris, normals, uv, fromRoot, Vector3.zero);
            made.Fore = Corners(source.name + "_UT_RotorFore", split.ForeTriangles, verts, tris, normals, uv, Matrix4x4.identity, new Vector3(0f, 0f, split.ForeZ));
            if (split.AftBlades > 0)
                made.Aft = Corners(source.name + "_UT_RotorAft", split.AftTriangles, verts, tris, normals, uv, Matrix4x4.identity, new Vector3(0f, 0f, split.AftZ));
            return made;
        }

        private static Mesh Corners(string name, int[] triangles, Vector3[] verts, int[] tris, Vector3[] normals, Vector2[] uv,
            Matrix4x4 space, Vector3 centre)
        {
            int count = triangles.Length * 3;
            var p = new Vector3[count];
            var n = new Vector3[count];
            var u = new Vector2[count];
            var index = new int[count];
            for (int i = 0; i < triangles.Length; i++)
            {
                int t = triangles[i];
                for (int k = 0; k < 3; k++)
                {
                    int corner = 3 * t + k, at = 3 * i + k;
                    p[at] = space.MultiplyPoint3x4(verts[tris[corner]] - centre);
                    n[at] = space.MultiplyVector(normals[corner]).normalized;
                    u[at] = uv[corner];
                    index[at] = at;
                }
            }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = p;
            mesh.normals = n;
            mesh.uv = u;
            mesh.triangles = index;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Any other readable mesh: split it as it is, keeping its own vertex data and sub-meshes.</summary>
        private static RotorMeshes FromReadable(Mesh source, Matrix4x4 toRoot)
        {
            Vector3[] local = source.vertices;
            if (local == null || local.Length == 0) return null;
            var verts = new Vector3[local.Length];
            for (int i = 0; i < local.Length; i++) verts[i] = toRoot.MultiplyPoint3x4(local[i]);
            var all = new List<int>();
            var subOf = new List<int>();
            for (int s = 0; s < source.subMeshCount; s++)
            {
                int[] sub = source.GetTriangles(s);
                all.AddRange(sub);
                for (int t = 0; t < sub.Length / 3; t++) subOf.Add(s);
            }
            int[] tris = all.ToArray();
            RotorSplit split = SplitRotorGeometry(verts, tris);
            if (split.ForeBlades == 0) return null;

            var blade = new bool[tris.Length / 3];
            for (int i = 0; i < split.ForeTriangles.Length; i++) blade[split.ForeTriangles[i]] = true;
            for (int i = 0; i < split.AftTriangles.Length; i++) blade[split.AftTriangles[i]] = true;
            Mesh hull = UnityEngine.Object.Instantiate(source);
            hull.name = source.name + "_UT_Hull";
            hull.hideFlags = HideFlags.HideAndDontSave;
            var kept = new List<int>[source.subMeshCount];
            for (int s = 0; s < kept.Length; s++) kept[s] = new List<int>();
            for (int t = 0; t < blade.Length; t++)
            {
                if (blade[t]) continue;
                List<int> into = kept[subOf[t]];
                into.Add(tris[3 * t]); into.Add(tris[3 * t + 1]); into.Add(tris[3 * t + 2]);
            }
            for (int s = 0; s < kept.Length; s++) hull.SetTriangles(kept[s], s);

            Vector3[] srcNormals = source.normals;
            Vector2[] srcUv = source.uv;
            var normals = new Vector3[tris.Length];
            var uv = new Vector2[tris.Length];
            for (int c = 0; c < tris.Length; c++)
            {
                int v = tris[c];
                normals[c] = srcNormals != null && v < srcNormals.Length ? toRoot.MultiplyVector(srcNormals[v]) : Vector3.up;
                uv[c] = srcUv != null && v < srcUv.Length ? srcUv[v] : Vector2.zero;
            }
            var made = new RotorMeshes { Hull = hull, ToRoot = toRoot, ForeZ = split.ForeZ, AftZ = split.AftZ, ForeBlades = split.ForeBlades, AftBlades = split.AftBlades };
            made.Fore = Corners(source.name + "_UT_RotorFore", split.ForeTriangles, verts, tris, normals, uv, Matrix4x4.identity, new Vector3(0f, 0f, split.ForeZ));
            if (split.AftBlades > 0)
                made.Aft = Corners(source.name + "_UT_RotorAft", split.AftTriangles, verts, tris, normals, uv, Matrix4x4.identity, new Vector3(0f, 0f, split.AftZ));
            return made;
        }
    }
}
