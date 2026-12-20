using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Blueprinter;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    /// <summary>
    /// Writes the outer shape of stock units to files for LOOKING AT: the art stage draws its own aircraft in the
    /// style of the game's, and draws what an anti-submarine variant adds over the outline of the stock airframe it
    /// is a variant of.
    ///
    ///   -executeMethod Undertow.Tools.StockReference.Export -utPrefabs EW1,UtilityHelo1 -utOut &lt;folder&gt;
    ///
    /// Per prefab: &lt;name&gt;.json (the visible meshes of the first level of detail, in the prefab's own space:
    /// x right, y up, z forward, metres) and &lt;name&gt;_parts.txt (what was written and what was left out).
    ///
    /// These files hold the game's own meshes. They belong next to the other local copies of game assets
    /// (UndertowContent, outside the mod's folder) and must never be shipped or committed: Undertow's variants take
    /// the stock airframe from the game at run time (Blueprinter), never from files of ours.
    /// </summary>
    public static class StockReference
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        /// <summary>Not part of the outer shape: insides, collision shapes, spinning-rotor discs, crew, screens.</summary>
        private static readonly string[] Skip = { "interior", "colmesh", "collider", "blur", "pilot", "hud", "screen", "display", "seat", "joystick", "throttle", "shadow" };

        private static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        public static void Export()
        {
            try
            {
                string names = Arg("-utPrefabs"), output = Arg("-utOut");
                if (string.IsNullOrEmpty(names) || string.IsNullOrEmpty(output)) throw new ArgumentException("-utPrefabs <a,b,...> and -utOut <folder> are needed");
                Directory.CreateDirectory(output);
                int done = 0;
                foreach (string raw in names.Split(','))
                {
                    string name = raw.Trim();
                    if (name.Length == 0) continue;
                    string path = BlueprinterSettings.GameAssetRootFolder + "/GameObject/" + name + BlueprinterSettings.PlaceholderSuffix + ".prefab";
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null)
                    {
                        Debug.LogWarning("[Undertow] stock reference: no prefab " + path);
                        continue;
                    }
                    One(prefab, name, output);
                    done++;
                }
                if (done == 0) throw new FileNotFoundException("none of the prefabs was found");
                Debug.Log("[Undertow] BUILD STEP DONE: the outer shape of " + done + " stock unit(s) written to " + output + " (local reference only, never to be shipped)");
            }
            catch (Exception e)
            {
                Debug.LogError("[Undertow] BUILD FAILED: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(2);
            }
        }

        private static bool Shown(Transform t, Transform root)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                if (!p.gameObject.activeSelf) return false;
                if (p == root) break;
            }
            return true;
        }

        private static string PathOf(Transform t, Transform root)
        {
            if (t == root) return root.name;
            string s = t.name;
            while (t.parent != null && t.parent != root)
            {
                t = t.parent;
                s = t.name + "/" + s;
            }
            return s;
        }

        /// <summary>A mesh's points and triangles, also when it is not marked readable (the editor still holds its data).</summary>
        private static bool Read(Mesh mesh, out Vector3[] vertices, out int[] triangles)
        {
            vertices = null;
            triangles = null;
            Mesh from = mesh;
            Mesh copy = null;
            if (!mesh.isReadable)
            {
                copy = UnityEngine.Object.Instantiate(mesh);
                SerializedObject so = new SerializedObject(copy);
                SerializedProperty readable = so.FindProperty("m_IsReadable");
                if (readable != null)
                {
                    readable.boolValue = true;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                from = copy;
            }
            try
            {
                vertices = from.vertices;
                triangles = from.triangles;
            }
            catch (Exception)
            {
                vertices = null;
            }
            if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
            return vertices != null && triangles != null && vertices.Length > 0 && triangles.Length > 0;
        }

        private static void One(GameObject prefab, string name, string output)
        {
            Transform root = prefab.transform;
            // the coarser levels of detail are left out
            HashSet<Renderer> coarse = new HashSet<Renderer>();
            HashSet<Renderer> fine = new HashSet<Renderer>();
            foreach (LODGroup g in prefab.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] lods = g.GetLODs();
                for (int i = 0; i < lods.Length; i++)
                    foreach (Renderer r in lods[i].renderers)
                        if (r != null) (i == 0 ? fine : coarse).Add(r);
            }
            StringBuilder json = new StringBuilder(1 << 20);
            StringBuilder list = new StringBuilder();
            json.Append("{\"name\":\"").Append(name).Append("\",\"note\":\"The game's own meshes: a local reference for looking at only, never to be shipped or committed. x right, y up, z forward, metres.\",\"parts\":[");
            int parts = 0, tris = 0, left = 0;
            Bounds all = new Bounds();
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                Mesh mesh = mf.sharedMesh;
                string path = PathOf(mf.transform, root);
                if (mr == null || mesh == null) continue;
                string why = null;
                string lower = (path + " " + mesh.name).ToLowerInvariant();
                if (!mr.enabled || !Shown(mf.transform, root)) why = "switched off";
                else if (coarse.Contains(mr) && !fine.Contains(mr)) why = "a coarser level of detail";
                else
                    for (int i = 0; i < Skip.Length && why == null; i++)
                        if (lower.Contains(Skip[i])) why = "'" + Skip[i] + "'";
                Vector3[] v = null;
                int[] t = null;
                if (why == null && !Read(mesh, out v, out t)) why = "its data could not be read";
                if (why != null)
                {
                    left++;
                    list.Append("  left out (").Append(why).Append("): ").Append(path).Append("  [").Append(mesh.name).Append("]\n");
                    continue;
                }
                if (parts > 0) json.Append(',');
                json.Append("{\"path\":\"").Append(path.Replace("\\", "/").Replace("\"", "'")).Append("\",\"mesh\":\"").Append(mesh.name.Replace("\"", "'")).Append("\",\"v\":[");
                Bounds b = new Bounds();
                for (int i = 0; i < v.Length; i++)
                {
                    Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(v[i]));
                    if (i == 0) b = new Bounds(p, Vector3.zero);
                    else b.Encapsulate(p);
                    if (i > 0) json.Append(',');
                    json.Append(p.x.ToString("0.###", Inv)).Append(',').Append(p.y.ToString("0.###", Inv)).Append(',').Append(p.z.ToString("0.###", Inv));
                }
                json.Append("],\"t\":[");
                for (int i = 0; i < t.Length; i++)
                {
                    if (i > 0) json.Append(',');
                    json.Append(t[i]);
                }
                json.Append("]}");
                if (parts == 0) all = b;
                else all.Encapsulate(b);
                parts++;
                tris += t.Length / 3;
                list.Append("  ").Append(path).Append("  [").Append(mesh.name).Append("]  ").Append(t.Length / 3).Append(" triangles, middle ").Append(b.center.ToString("0.00")).Append(" size ").Append(b.size.ToString("0.00")).Append('\n');
            }
            json.Append("],\"min\":[").Append(all.min.x.ToString("0.###", Inv)).Append(',').Append(all.min.y.ToString("0.###", Inv)).Append(',').Append(all.min.z.ToString("0.###", Inv))
                .Append("],\"max\":[").Append(all.max.x.ToString("0.###", Inv)).Append(',').Append(all.max.y.ToString("0.###", Inv)).Append(',').Append(all.max.z.ToString("0.###", Inv)).Append("]}");
            File.WriteAllText(Path.Combine(output, name + ".json"), json.ToString(), new UTF8Encoding(false));
            string head = name + ": " + parts + " parts, " + tris + " triangles, " + left + " left out; box min " + all.min.ToString("0.00") + " max " + all.max.ToString("0.00") + " (x right, y up, z forward)\n" +
                          "The game's own meshes: a local reference for looking at only, never to be shipped or committed.\n";
            File.WriteAllText(Path.Combine(output, name + "_parts.txt"), head + list, new UTF8Encoding(false));
            // where stores and loads are hung: the places only (names of empty objects), for drawing a variant's load-out
            StringBuilder mounts = new StringBuilder(name + ": places for stores and loads, in the prefab's own space (x right, y up, z forward)").Append('\n');
            foreach (Transform t2 in prefab.GetComponentsInChildren<Transform>(true))
            {
                string ln = t2.name.ToLowerInvariant();
                if (!(ln.Contains("pylon") || ln.Contains("hardpoint") || ln.Contains("mount") || ln.Contains("bay"))) continue;
                Vector3 p = root.InverseTransformPoint(t2.position), fwd = root.InverseTransformDirection(t2.forward), upv = root.InverseTransformDirection(t2.up);
                mounts.Append("  ").Append(PathOf(t2, root)).Append("  at ").Append(p.ToString("0.00")).Append(" forward ").Append(fwd.ToString("0.00")).Append(" up ").Append(upv.ToString("0.00")).Append(t2.gameObject.activeSelf ? "" : " (inactive)").Append('\n');
            }
            File.WriteAllText(Path.Combine(output, name + "_mounts.txt"), mounts.ToString(), new UTF8Encoding(false));
            Debug.Log("[Undertow] stock reference " + name + ": " + parts + " parts, " + tris + " triangles, box " + all.size.ToString("0.0") + " m");
        }
    }
}
