using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    /// <summary>
    /// Writes down how a prefab is put together: the hierarchy, the components on every object and their serialized
    /// fields, with references shown as paths inside the prefab or as asset names. Used to see what a hull is made of
    /// before building a boat's own prefab on the same parts.
    ///
    ///   -executeMethod Undertow.Tools.PrefabDump.Run -utPrefab Assets/.../X.prefab -utOut &lt;file.txt&gt; [-utShape 1]
    ///
    /// Weapons and sensors are listed by name only (a submarine's prefab does not carry the donor's), and so are
    /// particle systems (hundreds of fields each).
    /// </summary>
    public static class PrefabDump
    {
        private static readonly HashSet<string> NameOnly = new HashSet<string>
        {
            "Turret", "Gun", "MissileLauncher", "Radar", "TargetDetector", "ParticleSystem", "ParticleSystemRenderer", "UniversalAdditionalLightData"
        };

        private static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        /// <summary>-utShape 1: the hierarchy with the names of the components only, no fields (the skeleton of a unit).</summary>
        private static bool shapeOnly;

        public static void Run()
        {
            string path = Arg("-utPrefab");
            string output = Arg("-utOut");
            shapeOnly = Arg("-utShape") == "1";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null || string.IsNullOrEmpty(output))
            {
                Debug.LogError("[Undertow] BUILD FAILED: no prefab at " + path + " or no -utOut");
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append("prefab ").Append(path).Append('\n');
            int objects = 0, components = 0;
            Walk(prefab.transform, prefab.transform, 0, sb, ref objects, ref components);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            File.WriteAllText(output, sb.ToString(), new UTF8Encoding(false));
            Debug.Log("[Undertow] BUILD STEP DONE: " + objects + " objects, " + components + " components of " + path + " written to " + output);
        }

        private static void Walk(Transform t, Transform root, int depth, StringBuilder sb, ref int objects, ref int components)
        {
            objects++;
            string pad = new string(' ', depth * 2);
            sb.Append(pad).Append("# ").Append(t.name).Append("  pos ").Append(V(t.localPosition)).Append(" rot ").Append(V(t.localEulerAngles)).Append(" scale ").Append(V(t.localScale))
              .Append(" layer ").Append(t.gameObject.layer).Append(t.gameObject.activeSelf ? "" : " INACTIVE").Append(t.gameObject.tag != "Untagged" ? " tag " + t.gameObject.tag : "").Append('\n');
            foreach (Component c in t.GetComponents<Component>())
            {
                if (c == null) { sb.Append(pad).Append("  - (missing script)\n"); continue; }
                if (c is Transform) continue;
                components++;
                string type = c.GetType().Name;
                sb.Append(pad).Append("  - ").Append(type);
                Behaviour b = c as Behaviour;
                if (b != null && !b.enabled) sb.Append(" (disabled)");
                sb.Append('\n');
                if (shapeOnly || NameOnly.Contains(type)) continue;
                SerializedObject so = new SerializedObject(c);
                SerializedProperty it = so.GetIterator();
                bool enter = true;
                int lines = 0;
                while (it.NextVisible(enter))
                {
                    enter = false;
                    if (it.name == "m_Script" || it.name == "m_ObjectHideFlags") continue;
                    Field(it.Copy(), root, pad + "      ", sb, 0, ref lines);
                    if (lines > 400) { sb.Append(pad).Append("      ...\n"); break; }
                }
            }
            for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), root, depth + 1, sb, ref objects, ref components);
        }

        private static void Field(SerializedProperty p, Transform root, string pad, StringBuilder sb, int depth, ref int lines)
        {
            lines++;
            if (p.isArray && p.propertyType != SerializedPropertyType.String)
            {
                sb.Append(pad).Append(p.name).Append(" [").Append(p.arraySize).Append("]\n");
                int show = Math.Min(p.arraySize, 12);
                for (int i = 0; i < show; i++) Field(p.GetArrayElementAtIndex(i), root, pad + "  ", sb, depth + 1, ref lines);
                if (p.arraySize > show) sb.Append(pad).Append("  ... ").Append(p.arraySize - show).Append(" more\n");
                return;
            }
            if (p.propertyType == SerializedPropertyType.Generic)
            {
                sb.Append(pad).Append(p.name).Append(":\n");
                if (depth >= 3) return;
                SerializedProperty child = p.Copy();
                SerializedProperty end = p.GetEndProperty();
                bool enter = true;
                while (child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end))
                {
                    enter = false;
                    Field(child.Copy(), root, pad + "  ", sb, depth + 1, ref lines);
                }
                return;
            }
            sb.Append(pad).Append(p.name).Append(" = ").Append(Value(p, root)).Append('\n');
        }

        private static string Value(SerializedProperty p, Transform root)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: return p.longValue.ToString();
                case SerializedPropertyType.Boolean: return p.boolValue ? "true" : "false";
                case SerializedPropertyType.Float: return p.doubleValue.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
                case SerializedPropertyType.String: return "\"" + (p.stringValue.Length > 80 ? p.stringValue.Substring(0, 80) + "..." : p.stringValue) + "\"";
                case SerializedPropertyType.Enum: return p.enumValueIndex >= 0 && p.enumValueIndex < p.enumDisplayNames.Length ? p.enumDisplayNames[p.enumValueIndex] + " (" + p.intValue + ")" : p.intValue.ToString();
                case SerializedPropertyType.Vector2: return V(p.vector2Value);
                case SerializedPropertyType.Vector3: return V(p.vector3Value);
                case SerializedPropertyType.Vector4: return p.vector4Value.ToString("0.###");
                case SerializedPropertyType.Quaternion: return V(p.quaternionValue.eulerAngles) + " (euler)";
                case SerializedPropertyType.Color: return p.colorValue.ToString("0.##");
                case SerializedPropertyType.Bounds: return p.boundsValue.center.ToString("0.##") + " size " + p.boundsValue.size.ToString("0.##");
                case SerializedPropertyType.LayerMask: return "mask " + p.intValue;
                case SerializedPropertyType.AnimationCurve: return "curve with " + (p.animationCurveValue != null ? p.animationCurveValue.length : 0) + " keys";
                case SerializedPropertyType.ObjectReference: return Ref(p.objectReferenceValue, root);
                default: return "(" + p.propertyType + ")";
            }
        }

        private static string Ref(UnityEngine.Object o, Transform root)
        {
            if (o == null) return "null";
            Transform t = o is GameObject ? ((GameObject)o).transform : o is Component ? ((Component)o).transform : null;
            if (t != null && (t == root || t.IsChildOf(root)))
                return "-> " + PathOf(t, root) + (o is Component && !(o is Transform) ? " <" + o.GetType().Name + ">" : "");
            string asset = AssetDatabase.GetAssetPath(o);
            return "asset " + o.GetType().Name + " '" + o.name + "'" + (string.IsNullOrEmpty(asset) ? "" : " (" + Path.GetFileName(asset) + ")");
        }

        private static string PathOf(Transform t, Transform root)
        {
            if (t == root) return "/";
            string s = t.name;
            while (t.parent != null && t.parent != root)
            {
                t = t.parent;
                s = t.name + "/" + s;
            }
            return "/" + s;
        }

        private static string V(Vector3 v)
        {
            return "(" + v.x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " + v.y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " +
                   v.z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ")";
        }

        private static string V(Vector2 v)
        {
            return "(" + v.x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " + v.y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ")";
        }
    }
}
