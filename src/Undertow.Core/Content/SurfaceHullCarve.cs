using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>
    /// The open hangar bay of a signed hull (Core 0.0.30, 0.0.32). The aircraft preview and spawn camera looks into the
    /// native hangar from the flight deck; faces of the signed hull that lie inside the bay volume cut straight across the
    /// view. Core 0.0.32 first rebuilds every LOD mesh of the installed hull from the embedded, current export
    /// (Undertow.SurfaceMesh.&lt;id&gt;.json, with its own atlas Undertow.SurfaceArt.&lt;id&gt;_albedo/_mask.png) - the
    /// pack's 0.10.12 meshes are not CPU-readable and predate the spacious bays - and then <see cref="CarveHangarOpening"/>
    /// clips the bay box out of all of them. The box and triangle arithmetic is pure and checked offline.
    /// </summary>
    internal sealed partial class SurfaceHullSkin
    {
        internal const string SurfaceMeshPrefix = "Undertow.SurfaceMesh.";
        /// <summary>The current hull atlases that go with the embedded exports (Core 0.0.32).</summary>
        internal const string SurfaceArtPrefix = "Undertow.SurfaceArt.";

        // ---------------------------------------------------------------- the bay (pure)

        /// <summary>
        /// The clear hangar bay of a class in ship metres: half width, height above the sill and depth forward of the door.
        /// Matches the signed hull export in art/surface/models/tools/ship_geometry.js, NATIVE[id].bay.
        /// </summary>
        internal static void HangarBayDimensions(bool frigate, out float halfWidth, out float height, out float depth)
        {
            halfWidth = frigate ? 5.1f : 6.6f;
            height = frigate ? 6.0f : 6.8f;
            depth = frigate ? 22.5f : 23.0f;
        }

        /// <summary>Clearance of the bay's floor above the sill: the deck itself is never carved, m.</summary>
        internal const float HangarFloorClearance = 0.1f;

        /// <summary>
        /// The carved bay in ship space from the hangar door sill and the landing spot (pure): it runs forward from the door
        /// away from the flight deck (+Z on both classes), centred on the ship's centre line.
        /// </summary>
        internal static void ComputeHangarBay(Vector3 doorShip, Vector3 landingShip, bool frigate, out Vector3 min, out Vector3 max)
        {
            float half, height, depth;
            HangarBayDimensions(frigate, out half, out height, out depth);
            bool forward = doorShip.z >= landingShip.z;
            float z0 = forward ? doorShip.z : doorShip.z - depth;
            float z1 = forward ? doorShip.z + depth : doorShip.z;
            min = new Vector3(-half, doorShip.y + HangarFloorClearance, z0);
            max = new Vector3(half, doorShip.y + height, z1);
        }

        private static bool HangarBayBox(bool frigate, Transform ship, Transform door, Transform landing, out Bounds bay)
        {
            bay = new Bounds();
            if (!ship || !door || !landing) return false;
            Vector3 min, max;
            ComputeHangarBay(ship.InverseTransformPoint(door.position), ship.InverseTransformPoint(landing.position), frigate, out min, out max);
            bay.SetMinMax(min, max);
            return true;
        }

        private static bool Inside(Vector3 p, Vector3 min, Vector3 max)
        {
            return p.x >= min.x && p.x <= max.x && p.y >= min.y && p.y <= max.y && p.z >= min.z && p.z <= max.z;
        }

        /// <summary>The whole triangle lies inside the open hangar volume (pure): it is removed outright.</summary>
        internal static bool TriangleInsideHangarOpening(Vector3 a, Vector3 b, Vector3 c, Vector3 min, Vector3 max)
        {
            return Inside(a, min, max) && Inside(b, min, max) && Inside(c, min, max);
        }

        /// <summary>The triangle's bounding box meets the volume (pure).</summary>
        internal static bool TriangleTouchesHangarOpening(Vector3 a, Vector3 b, Vector3 c, Vector3 min, Vector3 max)
        {
            for (int k = 0; k < 3; k++)
            {
                float lo = Math.Min(a[k], Math.Min(b[k], c[k])), hi = Math.Max(a[k], Math.Max(b[k], c[k]));
                if (hi < min[k] || lo > max[k]) return false;
            }
            return true;
        }

        /// <summary>
        /// The part of a triangle outside the box (pure): -1 when the triangle does not reach into it (keep it as it is),
        /// 0 when it lies wholly inside (drop it), else the number of triangles added to <paramref name="outBary"/> (three
        /// barycentric corners each, weights of a, b, c) that cover exactly what lies outside. Exact half-space clipping
        /// against the six faces in turn; every piece keeps the source winding.
        /// </summary>
        internal static int ClipTriangleOutsideBox(Vector3 a, Vector3 b, Vector3 c, Vector3 min, Vector3 max, List<Vector3> outBary)
        {
            if (!TriangleTouchesHangarOpening(a, b, c, min, max)) return -1;
            if (TriangleInsideHangarOpening(a, b, c, min, max)) return 0;
            var pos = new List<Vector3> { a, b, c };
            var bar = new List<Vector3> { new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f) };
            var outsidePieces = new List<Vector3>();
            for (int plane = 0; plane < 6 && pos.Count >= 3; plane++)
            {
                int axis = plane >> 1;
                bool low = (plane & 1) == 0;
                float limit = low ? min[axis] : max[axis];
                var inPos = new List<Vector3>(); var inBar = new List<Vector3>();
                var outPos = new List<Vector3>(); var outBar = new List<Vector3>();
                for (int i = 0; i < pos.Count; i++)
                {
                    int j = (i + 1) % pos.Count;
                    float di = low ? pos[i][axis] - limit : limit - pos[i][axis];
                    float dj = low ? pos[j][axis] - limit : limit - pos[j][axis];
                    if (di >= 0f) { inPos.Add(pos[i]); inBar.Add(bar[i]); }
                    if (di <= 0f) { outPos.Add(pos[i]); outBar.Add(bar[i]); }
                    if ((di > 0f && dj < 0f) || (di < 0f && dj > 0f))
                    {
                        float t = di / (di - dj);
                        Vector3 p = pos[i] + (pos[j] - pos[i]) * t, w = bar[i] + (bar[j] - bar[i]) * t;
                        inPos.Add(p); inBar.Add(w);
                        outPos.Add(p); outBar.Add(w);
                    }
                }
                if (outPos.Count >= 3 && Area(outPos) > 1e-9f) Fan(outBar, outsidePieces);
                pos = inPos;
                bar = inBar;
            }
            // what is left lies inside the box; a sliver of no area means the triangle only grazed it
            if (pos.Count < 3 || Area(pos) <= 1e-8f) return -1;
            outBary.AddRange(outsidePieces);
            return outsidePieces.Count / 3;
        }

        private static float Area(List<Vector3> polygon)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 1; i + 1 < polygon.Count; i++) sum += Vector3.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]);
            return sum.magnitude * .5f;
        }

        private static void Fan(List<Vector3> polygon, List<Vector3> into)
        {
            for (int i = 1; i + 1 < polygon.Count; i++) { into.Add(polygon[0]); into.Add(polygon[i]); into.Add(polygon[i + 1]); }
        }

        // ---------------------------------------------------------------- the meshes

        private sealed class MeshArrays
        {
            internal readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
            internal readonly List<Vector4> T = new List<Vector4>();
            internal readonly List<Vector2> U = new List<Vector2>(), U2 = new List<Vector2>();
            internal readonly List<Color> C = new List<Color>();
            internal List<int>[] Sub;
            internal bool HasN, HasT, HasU, HasU2, HasC;
        }

        private static readonly Dictionary<string, Mesh> carvedMeshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> carvedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> surfaceExports = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// Clips every readable hull mesh under <paramref name="hull"/> to leave the bay (ship-space box) hollow; returns the
        /// number of source triangles removed or cut (the same count on every ship of a class: a cached cut reports the
        /// triangles of its first cut, not 1). <paramref name="carvedMeshCount"/> is the number of meshes that lost faces and
        /// <paramref name="skipped"/> the meshes that met the box but could not be read (left as they are).
        /// </summary>
        internal static int CarveHangarOpening(Transform ship, Transform hull, Bounds bayInShip, string artId, out int carvedMeshCount, out int skipped)
        {
            int total = 0;
            carvedMeshCount = skipped = 0;
            if (!ship || !hull) return 0;
            Vector3 min = bayInShip.min, max = bayInShip.max;
            foreach (var filter in hull.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh source = filter ? filter.sharedMesh : null;
                if (!source) continue;
                try
                {
                    Matrix4x4 toShip = ship.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                    if (!BoundsMeet(source.bounds, toShip, min, max)) continue;
                    if (!source.isReadable) { skipped++; continue; }
                    string key = source.GetInstanceID() + "|" + Key(min) + "|" + Key(max) + "|" + Key(toShip.MultiplyPoint3x4(Vector3.zero));
                    Mesh carved;
                    int removed;
                    if (!carvedMeshes.TryGetValue(key, out carved) || !carved || carved.vertexCount == 0)
                    {
                        carved = null;
                        MeshArrays arrays = FromReadable(source);
                        removed = Clip(arrays, toShip, min, max);
                        if (removed > 0) carved = Bake(arrays, source.name + "_UT_HangarCut");
                        carvedMeshes[key] = carved;
                        carvedCounts[key] = removed;
                    }
                    else carvedCounts.TryGetValue(key, out removed);
                    if (!carved) continue;
                    filter.sharedMesh = carved;
                    total += removed;
                    carvedMeshCount++;
                }
                catch (Exception ex)
                {
                    if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow hangar carve " + filter.name + ": " + ex.Message);
                }
            }
            return total;
        }

        private static string Key(Vector3 v) { return v.x.ToString("F2") + "," + v.y.ToString("F2") + "," + v.z.ToString("F2"); }

        private static bool BoundsMeet(Bounds local, Matrix4x4 toShip, Vector3 min, Vector3 max)
        {
            Vector3 lo = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), hi = -lo;
            for (int k = 0; k < 8; k++)
            {
                Vector3 p = toShip.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? local.min.x : local.max.x,
                    (k & 2) == 0 ? local.min.y : local.max.y, (k & 4) == 0 ? local.min.z : local.max.z));
                lo = Vector3.Min(lo, p);
                hi = Vector3.Max(hi, p);
            }
            return !(hi.x < min.x || lo.x > max.x || hi.y < min.y || lo.y > max.y || hi.z < min.z || lo.z > max.z);
        }

        private static MeshArrays FromReadable(Mesh mesh)
        {
            var a = new MeshArrays();
            a.V.AddRange(mesh.vertices);
            Vector3[] n = mesh.normals; Vector4[] t = mesh.tangents; Vector2[] u = mesh.uv, u2 = mesh.uv2; Color[] c = mesh.colors;
            a.HasN = n != null && n.Length == a.V.Count; if (a.HasN) a.N.AddRange(n);
            a.HasT = t != null && t.Length == a.V.Count; if (a.HasT) a.T.AddRange(t);
            a.HasU = u != null && u.Length == a.V.Count; if (a.HasU) a.U.AddRange(u);
            a.HasU2 = u2 != null && u2.Length == a.V.Count; if (a.HasU2) a.U2.AddRange(u2);
            a.HasC = c != null && c.Length == a.V.Count; if (a.HasC) a.C.AddRange(c);
            a.Sub = new List<int>[mesh.subMeshCount];
            for (int s = 0; s < a.Sub.Length; s++) a.Sub[s] = new List<int>(mesh.GetTriangles(s));
            return a;
        }

        /// <summary>Cuts the bay out of the arrays in place; returns how many source triangles were removed or cut.</summary>
        private static int Clip(MeshArrays a, Matrix4x4 toShip, Vector3 min, Vector3 max)
        {
            int removed = 0;
            var pieces = new List<Vector3>();
            for (int s = 0; s < a.Sub.Length; s++)
            {
                List<int> src = a.Sub[s];
                var kept = new List<int>(src.Count);
                for (int t = 0; t + 2 < src.Count; t += 3)
                {
                    int i0 = src[t], i1 = src[t + 1], i2 = src[t + 2];
                    pieces.Clear();
                    int made = ClipTriangleOutsideBox(toShip.MultiplyPoint3x4(a.V[i0]), toShip.MultiplyPoint3x4(a.V[i1]),
                        toShip.MultiplyPoint3x4(a.V[i2]), min, max, pieces);
                    if (made < 0) { kept.Add(i0); kept.Add(i1); kept.Add(i2); continue; }
                    removed++;
                    for (int p = 0; p < pieces.Count; p++) kept.Add(Interpolate(a, i0, i1, i2, pieces[p]));
                }
                a.Sub[s] = kept;
            }
            return removed;
        }

        private static int Interpolate(MeshArrays a, int i0, int i1, int i2, Vector3 w)
        {
            a.V.Add(a.V[i0] * w.x + a.V[i1] * w.y + a.V[i2] * w.z);
            if (a.HasN) a.N.Add((a.N[i0] * w.x + a.N[i1] * w.y + a.N[i2] * w.z).normalized);
            if (a.HasT) a.T.Add(a.T[i0] * w.x + a.T[i1] * w.y + a.T[i2] * w.z);
            if (a.HasU) a.U.Add(a.U[i0] * w.x + a.U[i1] * w.y + a.U[i2] * w.z);
            if (a.HasU2) a.U2.Add(a.U2[i0] * w.x + a.U2[i1] * w.y + a.U2[i2] * w.z);
            if (a.HasC) a.C.Add(a.C[i0] * w.x + a.C[i1] * w.y + a.C[i2] * w.z);
            return a.V.Count - 1;
        }

        private static Mesh Bake(MeshArrays a, string name)
        {
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (a.V.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(a.V);
            if (a.HasN) mesh.SetNormals(a.N);
            if (a.HasT) mesh.SetTangents(a.T);
            if (a.HasU) mesh.SetUVs(0, a.U);
            if (a.HasU2) mesh.SetUVs(1, a.U2);
            if (a.HasC) mesh.SetColors(a.C);
            mesh.subMeshCount = a.Sub.Length;
            for (int s = 0; s < a.Sub.Length; s++) mesh.SetTriangles(a.Sub[s], s);
            if (!a.HasN) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            return mesh;
        }

        // ---------------------------------------------------------------- the current export (art/surface/models/build)

        private static readonly Dictionary<string, Mesh> rebuiltMeshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<string>> rebuiltSlots = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Material> rebuiltAtlases = new Dictionary<string, Material>(StringComparer.Ordinal);
        private static readonly HashSet<string> missingAtlases = new HashSet<string>(StringComparer.Ordinal);

        internal static Dictionary<string, Vector3> ReadExportAnchors(string json)
        {
            var result = new Dictionary<string, Vector3>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(json)) return result;
            int start = json.IndexOf('{'), end = json.LastIndexOf('}');
            if (start < 0 || end <= start) return result;
            int key = StrategicRuntimeMeshBuilder.FindKey(json, start, end, "anchors");
            if (key < 0) return result;
            var spans = StrategicRuntimeMeshBuilder.ObjectsOfArray(json, key, end);
            if (spans == null) return result;
            foreach (int[] span in spans)
            {
                string name = StrategicRuntimeMeshBuilder.StringValue(json, span[0], span[1], "name");
                if (name == null || !name.StartsWith("Anchor_", StringComparison.Ordinal)) continue;
                float[] p = TorpedoRotorExtractor.Numbers(json, span[0], span[1], "position");
                if (p == null || p.Length != 3 || Array.Exists(p, float.IsNaN) || Array.Exists(p, float.IsInfinity)) continue;
                // Same FBX reflection as ReadExport, in model space before FitToShip.
                result[name] = new Vector3(-p[0], p[1], p[2]);
            }
            return result;
        }

        internal static int SyncAnchorsFromExport(Transform hull, string artId)
        {
            if (!hull || string.IsNullOrEmpty(artId)) return 0;
            var positions = ReadExportAnchors(SurfaceExport(artId));
            if (positions.Count == 0) return 0;
            var existing = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (Transform node in hull.GetComponentsInChildren<Transform>(true))
                if (positions.ContainsKey(node.name)) existing[node.name] = node;

            // Keep the pack's four registration points together. They align the native
            // landing pad and doorway and must never move with a revised deck fitting.
            int count = 0;
            foreach (var pair in positions)
            {
                if (pair.Key != "Anchor_RadarSpin" && Array.IndexOf(Sockets, pair.Key) < 0) continue;
                Transform anchor;
                if (!existing.TryGetValue(pair.Key, out anchor))
                {
                    anchor = new GameObject(pair.Key).transform;
                    anchor.SetParent(hull, false);
                }
                anchor.localPosition = anchor.parent == hull ? pair.Value :
                    anchor.parent.InverseTransformPoint(hull.TransformPoint(pair.Value));
                count++;
            }
            return count;
        }

        /// <summary>
        /// Core 0.0.32: replaces the mesh of every hull MeshFilter that has a namesake in the embedded export (LOD0 / LOD1
        /// parts, LOD2 ship) with one rebuilt from that export - unconditionally: the export is the current model (the
        /// spacious bays, the raised Dynamo-S shoulder line), so it is meant to differ from the frozen 0.10.12 pack mesh, and
        /// only the export's own sanity (index ranges, uv / slot counts) is checked. Sub-meshes follow the export's material
        /// slots; each slot takes the hull's material of that name, the atlas slot a copy carrying the embedded current atlas
        /// (the layout moved with the geometry). Returns the number of meshes replaced; 0 (and nothing touched) without the
        /// export or its atlas.
        /// </summary>
        internal static int RebuildHullFromExport(Transform hull, string artId, out int filters)
        {
            filters = 0;
            if (!hull || string.IsNullOrEmpty(artId)) return 0;
            MeshFilter[] all = hull.GetComponentsInChildren<MeshFilter>(true);
            filters = all.Length;
            string json = SurfaceExport(artId);
            if (json == null) return 0;
            var byName = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (var renderer in hull.GetComponentsInChildren<MeshRenderer>(true))
                foreach (var material in renderer.sharedMaterials)
                    if (material && !byName.ContainsKey(Plain(material.name))) byName.Add(Plain(material.name), material);
            Material atlas = CurrentAtlas(artId, byName);
            if (!atlas) return 0;
            int replaced = 0;
            foreach (var filter in all)
            {
                if (!filter) continue;
                try
                {
                    string name = filter.gameObject.name;
                    Mesh mesh;
                    List<string> slots;
                    if (!RebuiltMesh(json, artId, name, out mesh, out slots) &&
                        !(filter.sharedMesh && RebuiltMesh(json, artId, filter.sharedMesh.name.Replace(" Instance", "").Trim(), out mesh, out slots))) continue;
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (!renderer) continue;
                    var materials = new Material[slots.Count];
                    for (int i = 0; i < slots.Count; i++)
                    {
                        Material m;
                        if (slots[i] == artId + "_atlas") m = atlas;
                        else if (!byName.TryGetValue(slots[i], out m) || !m) m = atlas;
                        materials[i] = m;
                    }
                    filter.sharedMesh = mesh;
                    renderer.sharedMaterials = materials;
                    replaced++;
                }
                catch (Exception ex)
                {
                    if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow hull rebuild " + filter.name + ": " + ex.Message);
                }
            }
            if (replaced > 0)
            {
                var lod = hull.GetComponentInChildren<LODGroup>(true);
                if (lod) lod.RecalculateBounds();
            }
            return replaced;
        }

        /// <summary>One export mesh (cached per class and name), readable so the bay can be carved out of it.</summary>
        private static bool RebuiltMesh(string json, string artId, string name, out Mesh mesh, out List<string> slots)
        {
            string key = artId + "|" + name;
            if (rebuiltMeshes.TryGetValue(key, out mesh) && (ReferenceEquals(mesh, null) || (mesh && mesh.vertexCount > 0)))
            {
                rebuiltSlots.TryGetValue(key, out slots);
                return mesh && slots != null;
            }
            mesh = null;
            slots = null;
            int start, end;
            if (FindExportMesh(json, name, out start, out end))
            {
                MeshArrays arrays = ReadExport(json, start, end, out slots);
                if (arrays != null)
                {
                    mesh = Bake(arrays, name + "_UT_Current");
                    mesh.name = name;
                }
            }
            rebuiltMeshes[key] = mesh;
            rebuiltSlots[key] = mesh ? slots : null;
            return mesh;
        }

        /// <summary>
        /// The export arrays of one mesh in Unity space (pure apart from the JSON): the build JSON stores FBX space (x to
        /// port, y up, z to the bow), Unity's FBX import mirrors x and so turns each face's corners round; faces are flat
        /// shaded, so every corner gets its face's normal. One sub-mesh per material slot, in slot order. Null when the
        /// export is not self-consistent (index, uv or slot counts).
        /// </summary>
        private static MeshArrays ReadExport(string json, int start, int end, out List<string> slots)
        {
            float[] v = TorpedoRotorExtractor.Numbers(json, start, end, "verts"), t = TorpedoRotorExtractor.Numbers(json, start, end, "tris");
            float[] uv = TorpedoRotorExtractor.Numbers(json, start, end, "uv"), mat = TorpedoRotorExtractor.Numbers(json, start, end, "mat");
            slots = StringArray(json, start, end, "slots");
            if (v == null || t == null || uv == null || mat == null || slots == null || slots.Count == 0 || t.Length == 0 || t.Length % 3 != 0 ||
                mat.Length != t.Length / 3 || uv.Length != t.Length * 2 || v.Length % 3 != 0) return null;
            var a = new MeshArrays { HasN = true, HasU = true };
            a.Sub = new List<int>[slots.Count];
            for (int s = 0; s < slots.Count; s++) a.Sub[s] = new List<int>();
            int vertexCount = v.Length / 3;
            var p = new Vector3[3];
            for (int f = 0; f < t.Length / 3; f++)
            {
                int slot = (int)mat[f];
                if (slot < 0 || slot >= slots.Count) return null;
                int c0 = 3 * f, c1 = 3 * f + 2, c2 = 3 * f + 1;
                for (int k = 0; k < 3; k++)
                {
                    int corner = k == 0 ? c0 : k == 1 ? c1 : c2;
                    int vi = (int)t[corner];
                    if (vi < 0 || vi >= vertexCount) return null;
                    p[k] = new Vector3(-v[3 * vi], v[3 * vi + 1], v[3 * vi + 2]);
                }
                Vector3 normal = Vector3.Cross(p[1] - p[0], p[2] - p[0]).normalized;
                List<int> into = a.Sub[slot];
                for (int k = 0; k < 3; k++)
                {
                    int corner = k == 0 ? c0 : k == 1 ? c1 : c2;
                    into.Add(a.V.Count);
                    a.V.Add(p[k]);
                    a.N.Add(normal);
                    a.U.Add(new Vector2(uv[2 * corner], uv[2 * corner + 1]));
                }
            }
            return a;
        }

        /// <summary>The hull's atlas material with the current embedded atlas (one copy per class), or null without it.</summary>
        private static Material CurrentAtlas(string artId, Dictionary<string, Material> byName)
        {
            Material atlas;
            if (rebuiltAtlases.TryGetValue(artId, out atlas) && atlas) return atlas;
            Material pack;
            if (!byName.TryGetValue(artId + "_atlas", out pack) || !pack) return null;
            Texture2D albedo = SurfaceTexture(SurfaceArtPrefix + artId + "_albedo.png", false);
            Texture2D mask = SurfaceTexture(SurfaceArtPrefix + artId + "_mask.png", true);
            if (!albedo)
            {
                if (missingAtlases.Add(artId) && UndertowPlugin.Log != null)
                    UndertowPlugin.Log.LogWarning("Undertow: " + SurfaceArtPrefix + artId + "_albedo.png is not embedded; the " + artId + " hull keeps the pack meshes");
                return null;
            }
            atlas = new Material(pack) { name = pack.name, hideFlags = HideFlags.HideAndDontSave };
            if (atlas.HasProperty("_BaseMap")) atlas.SetTexture("_BaseMap", albedo);
            if (atlas.HasProperty("_MainTex")) atlas.SetTexture("_MainTex", albedo);
            if (mask && atlas.HasProperty("_MetallicGlossMap") && atlas.GetTexture("_MetallicGlossMap")) atlas.SetTexture("_MetallicGlossMap", mask);
            rebuiltAtlases[artId] = atlas;
            return atlas;
        }

        private static Texture2D SurfaceTexture(string resource, bool linear)
        {
            byte[] bytes;
            using (Stream stream = typeof(SurfaceHullSkin).Assembly.GetManifestResourceStream(resource))
            {
                if (stream == null) return null;
                bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int got = stream.Read(bytes, read, bytes.Length - read);
                    if (got <= 0) break;
                    read += got;
                }
                if (read != bytes.Length) return null;
            }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            if (!ImageConversion.LoadImage(tex, bytes, true))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            tex.name = resource.Substring(SurfaceArtPrefix.Length);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            return tex;
        }

        private static string Plain(string materialName)
        {
            if (materialName == null) return null;
            int at = materialName.IndexOf(" (Instance)", StringComparison.Ordinal);
            return (at >= 0 ? materialName.Substring(0, at) : materialName).Trim();
        }

        /// <summary>The object span of the export mesh named <paramref name="name"/> in any level's "meshes" array.</summary>
        private static bool FindExportMesh(string json, string name, out int start, out int end)
        {
            start = end = -1;
            if (string.IsNullOrEmpty(name)) return false;
            for (int lod = 0; lod < 4; lod++)
            {
                int level, levelEnd;
                if (!TorpedoRotorExtractor.FindLevel(json, lod, out level, out levelEnd)) return false;
                int key = StrategicRuntimeMeshBuilder.FindKey(json, level, levelEnd, "meshes");
                if (key < 0) continue;
                List<int[]> spans = StrategicRuntimeMeshBuilder.ObjectsOfArray(json, key, levelEnd);
                if (spans == null) continue;
                foreach (int[] span in spans)
                {
                    if (StrategicRuntimeMeshBuilder.StringValue(json, span[0], span[1], "name") != name) continue;
                    start = span[0];
                    end = span[1];
                    return true;
                }
            }
            return false;
        }

        private static List<string> StringArray(string json, int start, int end, string name)
        {
            int key = StrategicRuntimeMeshBuilder.FindKey(json, start, end, name);
            if (key < 0) return null;
            int close = StrategicRuntimeMeshBuilder.CloseQuote(json, key, end);
            int i = close + 1;
            while (i < end && json[i] != '[') i++;
            var result = new List<string>();
            for (i = i + 1; i < end; i++)
            {
                char c = json[i];
                if (c == ']') return result;
                if (c != '"') continue;
                int q = StrategicRuntimeMeshBuilder.CloseQuote(json, i, end);
                if (q < 0) return null;
                result.Add(json.Substring(i + 1, q - i - 1));
                i = q;
            }
            return null;
        }

        private static string SurfaceExport(string artId)
        {
            string json;
            if (surfaceExports.TryGetValue(artId, out json)) return json;
            json = null;
            using (Stream stream = MeshResource.Open(SurfaceMeshPrefix + artId + ".json"))
            {
                if (stream != null)
                    using (var reader = new StreamReader(stream)) json = reader.ReadToEnd();
            }
            surfaceExports[artId] = json;
            return json;
        }
    }
}
