using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>One mesh of an exported level, already in Unity's model-root space (see TorpedoRotorExtractor.ReadExport).</summary>
    internal sealed class StrategicMeshPart
    {
        internal string Name;
        internal Vector3[] Verts;
        internal int[] Tris;
        internal Vector3[] CornerNormals;
        internal Vector2[] CornerUv;
    }

    /// <summary>
    /// Rebuilds all 24 store visuals from their complete embedded exports and atlas pairs.
    ///
    /// The hierarchy is the one the FBX export has: a root &lt;id&gt; with a LODGroup and the children &lt;id&gt;_LOD0 and
    /// &lt;id&gt;_LOD1. On a multi-part model (st_slb36) &lt;id&gt;_LOD0 is an empty parent of the separable parts
    /// (SLB_Stage1, SLB_Stage2, SLB_PBV, SLB_Fairing_L, SLB_Fairing_R). The LOD0 mesh keeps the name &lt;id&gt;_LOD0 so
    /// TorpedoRotorExtractor recognises it and turns Poseidon's rotor.
    ///
    /// <see cref="ReadParts"/> is plain arithmetic and can be checked offline against the exports.
    /// </summary>
    internal static class StrategicRuntimeMeshBuilder
    {
        internal const string MeshPrefix = "Undertow.StoreMesh.";
        internal const string ArtPrefix = "Undertow.StoreArt.";
        internal const float Lod0ScreenHeight = 0.12f;
        internal const float Lod1ScreenHeight = 0.015f;
        internal static readonly string[] Ids = { "st_poseidon", "st_slb36", "st_slb36_marker", "st_slb36_echo", "st_wh650", "st_md6",
            "st_dcb500", "st_dcb1500", "st_dcbc6", "st_dcbn15", "st_lt324", "st_lt324g", "st_ht533", "st_riptide",
            "st_sailfish", "st_rdt22", "st_ashm300t", "st_dcb200", "st_att16", "st_atr10", "st_irms2u",
            "st_sd5", "st_nm2", "st_td1" };
        internal static readonly string[] Slb36Parts = { "SLB_Stage1", "SLB_Stage2", "SLB_PBV", "SLB_Fairing_L", "SLB_Fairing_R" };

        // ---------------------------------------------------------------- the export (pure managed)

        /// <summary>
        /// The meshes of one level of an export: one for a single-mesh level (named after the level), or one per entry
        /// of its "parts" array. Null when the level is missing or any of its meshes does not read.
        /// </summary>
        internal static List<StrategicMeshPart> ReadParts(string json, int lod)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int level, levelEnd;
            if (!TorpedoRotorExtractor.FindLevel(json, lod, out level, out levelEnd)) return null;
            var result = new List<StrategicMeshPart>();
            int partsKey = FindKey(json, level, levelEnd, "parts");
            if (partsKey >= 0)
            {
                List<int[]> spans = ObjectsOfArray(json, partsKey, levelEnd);
                if (spans == null || spans.Count == 0) return null;
                for (int i = 0; i < spans.Count; i++)
                {
                    StrategicMeshPart part = ReadMesh(json, spans[i][0], spans[i][1]);
                    if (part == null) return null;
                    if (string.IsNullOrEmpty(part.Name)) part.Name = "Part" + i;
                    result.Add(part);
                }
                return result;
            }
            StrategicMeshPart single = ReadMesh(json, level, levelEnd);
            if (single == null) return null;
            result.Add(single);
            return result;
        }

        private static StrategicMeshPart ReadMesh(string json, int start, int end)
        {
            int v = FindKey(json, start, end, "verts"), n = FindKey(json, start, end, "normals");
            int u = FindKey(json, start, end, "uv"), t = FindKey(json, start, end, "tris");
            if (v < 0 || n < 0 || u < 0 || t < 0) return null;
            var part = new StrategicMeshPart { Name = StringValue(json, start, end, "name") };
            if (!TorpedoRotorExtractor.ConvertExport(TorpedoRotorExtractor.Numbers(json, v, end, "verts"),
                TorpedoRotorExtractor.Numbers(json, n, end, "normals"), TorpedoRotorExtractor.Numbers(json, u, end, "uv"),
                TorpedoRotorExtractor.Numbers(json, t, end, "tris"), out part.Verts, out part.Tris, out part.CornerNormals, out part.CornerUv))
                return null;
            return part;
        }

        // The position of the opening quote of a key directly inside the object spanning [start, end] (not in a nested one), or -1.
        internal static int FindKey(string json, int start, int end, string name)
        {
            if (start < 0 || end > json.Length - 1 || json[start] != '{') return -1;
            int depth = 0;
            for (int i = start + 1; i < end; i++)
            {
                char c = json[i];
                if (c == '"')
                {
                    int close = CloseQuote(json, i, end);
                    if (close < 0) return -1;
                    if (depth == 0 && close - i - 1 == name.Length && string.CompareOrdinal(json, i + 1, name, 0, name.Length) == 0)
                    {
                        int k = close + 1;
                        while (k < end && char.IsWhiteSpace(json[k])) k++;
                        if (k < end && json[k] == ':') return i;
                    }
                    i = close;
                    continue;
                }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
            }
            return -1;
        }

        internal static int CloseQuote(string json, int open, int end)
        {
            for (int i = open + 1; i <= end; i++)
            {
                if (json[i] == '\\') { i++; continue; }
                if (json[i] == '"') return i;
            }
            return -1;
        }

        internal static string StringValue(string json, int start, int end, string name)
        {
            int key = FindKey(json, start, end, name);
            if (key < 0) return null;
            int close = CloseQuote(json, key, end);
            int i = close + 1;
            while (i < end && json[i] != ':') i++;
            i++;
            while (i < end && char.IsWhiteSpace(json[i])) i++;
            if (i >= end || json[i] != '"') return null;
            int last = CloseQuote(json, i, end);
            return last < 0 ? null : json.Substring(i + 1, last - i - 1);
        }

        // The [start, end] spans of the objects in the array that is the value of the key at keyAt.
        internal static List<int[]> ObjectsOfArray(string json, int keyAt, int end)
        {
            int close = CloseQuote(json, keyAt, end);
            if (close < 0) return null;
            int i = close + 1;
            while (i < end && json[i] != '[') i++;
            if (i >= end) return null;
            var spans = new List<int[]>();
            int depth = 0, from = -1;
            for (i = i + 1; i < end; i++)
            {
                char c = json[i];
                if (c == '"')
                {
                    int q = CloseQuote(json, i, end);
                    if (q < 0) return null;
                    i = q;
                    continue;
                }
                if (c == '{' || c == '[')
                {
                    if (depth == 0 && c == '{') from = i;
                    depth++;
                }
                else if (c == '}' || c == ']')
                {
                    if (depth == 0) return spans; // the array's own ']'
                    depth--;
                    if (depth == 0 && c == '}' && from >= 0) { spans.Add(new[] { from, i }); from = -1; }
                }
            }
            return null;
        }

        // ---------------------------------------------------------------- in the game

        private static readonly Dictionary<string, GameObject> built = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private static readonly HashSet<string> failed = new HashSet<string>(StringComparer.Ordinal);
        private static GameObject container;

        internal static bool Supports(string id) { return Array.IndexOf(Ids, id) >= 0; }

        /// <summary>
        /// The run-time prefab of <paramref name="id"/>, built once per session (kept under an inactive DontDestroyOnLoad
        /// container, so it never runs or renders itself; its copies are active). Null when the embedded export is
        /// missing or does not read: the caller keeps the content pack's prefab then.
        /// <paramref name="template"/> (the pack's prefab, may be null) gives the shader and the layer.
        /// </summary>
        internal static GameObject GetOrBuild(string id, GameObject template)
        {
            if (!Supports(id)) return null;
            GameObject made;
            if (built.TryGetValue(id, out made) && made) return made;
            if (failed.Contains(id)) return null;
            try
            {
                made = Build(id, template);
            }
            catch (Exception ex)
            {
                made = null;
                UndertowPlugin.Log.LogWarning("Undertow strategic model " + id + ": " + ex.Message);
            }
            if (made) built[id] = made;
            else failed.Add(id);
            return made;
        }

        /// <summary>
        /// Whether the pack's own prefab already is the rebuilt model: a
        /// single-mesh model's LOD0 has the export's triangle count and bounds.
        /// </summary>
        internal static bool PackIsCurrent(string id, GameObject packPrefab)
        {
            if (!packPrefab) return false;
            string json = ReadText(MeshPrefix + id + ".json");
            List<StrategicMeshPart> lod0 = json != null ? ReadParts(json, 0) : null;
            if (lod0 == null || lod0.Count != 1) return true; // nothing to upgrade to
            StrategicMeshPart want = lod0[0];
            Bounds export = BoundsOf(want.Verts);
            foreach (var filter in packPrefab.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (!mesh || !TorpedoRotorExtractor.IsLevelZero(mesh.name)) continue;
                long indices = 0;
                for (int s = 0; s < mesh.subMeshCount; s++) indices += mesh.GetIndexCount(s);
                if (indices != want.Tris.Length) return false;
                Matrix4x4 toRoot = packPrefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Bounds live = mesh.bounds;
                var b = new Bounds(toRoot.MultiplyPoint3x4(live.min), Vector3.zero);
                for (int k = 0; k < 8; k++)
                    b.Encapsulate(toRoot.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? live.min.x : live.max.x,
                        (k & 2) == 0 ? live.min.y : live.max.y, (k & 4) == 0 ? live.min.z : live.max.z)));
                float tolerance = 0.01f + 0.005f * export.size.z;
                return (b.min - export.min).magnitude <= tolerance && (b.max - export.max).magnitude <= tolerance;
            }
            return false;
        }

        private static Bounds BoundsOf(Vector3[] verts)
        {
            var b = new Bounds(verts.Length > 0 ? verts[0] : Vector3.zero, Vector3.zero);
            for (int i = 1; i < verts.Length; i++) b.Encapsulate(verts[i]);
            return b;
        }

        private static GameObject Build(string id, GameObject template)
        {
            string json = ReadText(MeshPrefix + id + ".json");
            if (json == null) return null;
            List<StrategicMeshPart> lod0 = ReadParts(json, 0);
            List<StrategicMeshPart> lod1 = ReadParts(json, 1);
            if (lod0 == null || lod0.Count == 0 || lod1 == null || lod1.Count != 1)
                throw new InvalidDataException("export levels unreadable");
            bool multi = id == "st_slb36";
            if (multi)
            {
                if (lod0.Count != Slb36Parts.Length) throw new InvalidDataException("expected " + Slb36Parts.Length + " parts, found " + lod0.Count);
                for (int i = 0; i < Slb36Parts.Length; i++)
                    if (lod0[i].Name != Slb36Parts[i]) throw new InvalidDataException("part " + i + " is " + lod0[i].Name + ", expected " + Slb36Parts[i]);
            }
            else if (lod0.Count != 1) throw new InvalidDataException("expected a single LOD0 mesh");

            Material material = MakeMaterial(id, template);
            int layer = template ? template.layer : 0;

            if (!container)
            {
                container = new GameObject("Undertow.StrategicModels");
                container.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(container);
            }
            var root = new GameObject(id);
            root.layer = layer;
            root.transform.SetParent(container.transform, false);

            var level0 = new List<Renderer>();
            if (multi)
            {
                var parent = new GameObject(id + "_LOD0");
                parent.layer = layer;
                parent.transform.SetParent(root.transform, false);
                for (int i = 0; i < lod0.Count; i++)
                    level0.Add(Node(parent.transform, lod0[i].Name, MakeMesh(lod0[i].Name, lod0[i]), material, layer));
            }
            else level0.Add(Node(root.transform, id + "_LOD0", MakeMesh(id + "_LOD0", lod0[0]), material, layer));
            Renderer level1 = Node(root.transform, id + "_LOD1", MakeMesh(id + "_LOD1", lod1[0]), material, layer);

            var group = root.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(Lod0ScreenHeight, level0.ToArray()), new LOD(Lod1ScreenHeight, new[] { level1 }) });
            group.RecalculateBounds();
            return root;
        }

        private static Renderer Node(Transform parent, string name, Mesh mesh, Material material, int layer)
        {
            var go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            return renderer;
        }

        /// <summary>One vertex per triangle corner, so each corner keeps the export's own normal and UV.</summary>
        private static Mesh MakeMesh(string name, StrategicMeshPart part)
        {
            int count = part.Tris.Length;
            var p = new Vector3[count];
            var n = new Vector3[count];
            var u = new Vector2[count];
            var index = new int[count];
            for (int i = 0; i < count; i++)
            {
                p[i] = part.Verts[part.Tris[i]];
                n[i] = part.CornerNormals[i].normalized;
                u[i] = part.CornerUv[i];
                index[i] = i;
            }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = p;
            mesh.normals = n;
            mesh.uv = u;
            mesh.triangles = index;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            return mesh;
        }

        private static Material MakeMaterial(string id, GameObject template)
        {
            Shader shader = null;
            if (template)
            {
                var renderer = template.GetComponentInChildren<MeshRenderer>(true);
                Material like = renderer ? renderer.sharedMaterial : null;
                if (like && like.shader && like.HasProperty("_BaseMap")) shader = like.shader;
            }
            if (!shader) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) throw new InvalidOperationException("URP Lit shader unavailable");
            Texture2D albedo = LoadTexture(ArtPrefix + id + "_albedo.png", false);
            Texture2D mask = LoadTexture(ArtPrefix + id + "_mask.png", true);
            var mat = new Material(shader) { name = id + "_mat", hideFlags = HideFlags.HideAndDontSave };
            if (albedo) mat.SetTexture("_BaseMap", albedo);
            mat.SetColor("_BaseColor", Color.white);
            if (mask)
            {
                mat.SetTexture("_MetallicGlossMap", mask);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            mat.SetFloat("_WorkflowMode", 1f);
            mat.SetFloat("_Metallic", 1f);
            mat.SetFloat("_Smoothness", 1f);
            return mat;
        }

        private static Texture2D LoadTexture(string resource, bool linear)
        {
            byte[] bytes = ReadBytes(resource);
            if (bytes == null) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            if (!ImageConversion.LoadImage(tex, bytes, true))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            tex.name = resource.Substring(ArtPrefix.Length);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            return tex;
        }

        private static byte[] ReadBytes(string resource)
        {
            using (Stream stream = MeshResource.Open(resource))
            {
                if (stream == null) return null;
                var bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int got = stream.Read(bytes, read, bytes.Length - read);
                    if (got <= 0) break;
                    read += got;
                }
                return read == bytes.Length ? bytes : null;
            }
        }

        private static string ReadText(string resource)
        {
            byte[] bytes = ReadBytes(resource);
            return bytes == null ? null : System.Text.Encoding.UTF8.GetString(bytes);
        }
    }
}
