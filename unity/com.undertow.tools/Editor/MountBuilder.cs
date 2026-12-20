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
    /// Mounts of our own for stock aircraft (design 12.1: the VL-49 Tarantula's rack of 20 sonobuoys, a pallet that
    /// stands in the rear bay with its launch tubes to the tail ramp).
    ///
    ///   -executeMethod Undertow.Tools.MountBuilder.Probe -utAircraft QuadVTOL1 -utSet 2 -utOut &lt;file.txt&gt;
    ///       writes down, for our own reference only, where a hardpoint set of a stock aircraft sits and how big the
    ///       stock mounts are that go there (names, places and sizes; nothing of the game's is copied)
    ///   -executeMethod Undertow.Tools.MountBuilder.Build [-utMod Undertow]
    ///       writes Assets/Blueprinter/Mods/&lt;mod&gt;/BuoyRack anew: the rack's mesh and materials, its prefab, its
    ///       WeaponMount and the OpAddWeaponToHardpoint that offers it in the Tarantula's rear bay
    ///
    /// The rack is a thing carried, not a weapon: its mount has no weapon info, and what it does (the buoys) is the
    /// plugin's business, which knows the aircraft by the mount's key.
    /// </summary>
    public static class MountBuilder
    {
        public const string RackKey = "UT_BuoyRack20";
        private const string Aircraft = "QuadVTOL1";
        private const int RearBay = 2;
        private const int Tiers = 2, Columns = 10;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static string F(float v)
        {
            return v.ToString("0.###", Inv);
        }

        private static string V(Vector3 v)
        {
            return "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")";
        }

        private static string PathOf(Transform t, Transform root)
        {
            string p = t.name;
            for (Transform u = t.parent; u != null && u != root; u = u.parent) p = u.name + "/" + p;
            return p;
        }

        /// <summary>The box of everything a prefab draws, in the space of its root.</summary>
        private static bool Box(GameObject prefab, out Bounds box)
        {
            box = new Bounds();
            bool any = false;
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 p = m.MultiplyPoint3x4(c);
                    if (!any) { box = new Bounds(p, Vector3.zero); any = true; }
                    else box.Encapsulate(p);
                }
            }
            return any;
        }

        /// <summary>The box of what one object draws (its children with it or not), in the space of another.</summary>
        private static bool BoxIn(GameObject what, Transform space, bool children, out Bounds box)
        {
            box = new Bounds();
            bool any = false;
            Matrix4x4 toSpace = space.worldToLocalMatrix;
            MeshFilter[] all = children ? what.GetComponentsInChildren<MeshFilter>(true) : what.GetComponents<MeshFilter>();
            foreach (MeshFilter mf in all)
            {
                if (mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                Matrix4x4 m = toSpace * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 p = m.MultiplyPoint3x4(c);
                    if (!any) { box = new Bounds(p, Vector3.zero); any = true; }
                    else box.Encapsulate(p);
                }
            }
            return any;
        }

        // ---------------------------------------------------------------- the rack of 20 buoys

        /// <summary>Triangles with flat faces, in three groups: frame, tubes, caps.</summary>
        private sealed class Shape
        {
            public readonly List<Vector3> Points = new List<Vector3>(), Normals = new List<Vector3>();
            public readonly List<int>[] Groups = { new List<int>(), new List<int>(), new List<int>() };

            /// <summary>One triangle, turned so that it faces the way "outward" points.</summary>
            public void Tri(int group, Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(n, outward) < 0f)
                {
                    Vector3 t = b; b = c; c = t;
                    n = -n;
                }
                n.Normalize();
                int at = Points.Count;
                Points.Add(a); Points.Add(b); Points.Add(c);
                Normals.Add(n); Normals.Add(n); Normals.Add(n);
                Groups[group].Add(at); Groups[group].Add(at + 1); Groups[group].Add(at + 2);
            }

            public void Box(int group, Vector3 centre, Vector3 size)
            {
                Vector3 h = size * 0.5f;
                Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
                for (int i = 0; i < 3; i++)
                {
                    Vector3 n = axes[i], u = axes[(i + 1) % 3], v = axes[(i + 2) % 3];
                    float hn = Vector3.Dot(h, n), hu = Vector3.Dot(h, u), hv = Vector3.Dot(h, v);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector3 c = centre + n * (hn * side), o = n * side;
                        Vector3 p0 = c - u * hu - v * hv, p1 = c - u * hu + v * hv, p2 = c + u * hu + v * hv, p3 = c + u * hu - v * hv;
                        Tri(group, p0, p1, p2, o);
                        Tri(group, p0, p2, p3, o);
                    }
                }
            }

            /// <summary>A tube from one point to another, both ends closed.</summary>
            public void Tube(int group, Vector3 from, Vector3 to, float radius, int sides)
            {
                Vector3 axis = (to - from).normalized;
                Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized, v = Vector3.Cross(axis, u);
                for (int i = 0; i < sides; i++)
                {
                    float a0 = 2f * Mathf.PI * i / sides, a1 = 2f * Mathf.PI * (i + 1) / sides, am = 0.5f * (a0 + a1);
                    Vector3 r0 = (u * Mathf.Cos(a0) + v * Mathf.Sin(a0)) * radius, r1 = (u * Mathf.Cos(a1) + v * Mathf.Sin(a1)) * radius;
                    Vector3 o = u * Mathf.Cos(am) + v * Mathf.Sin(am);
                    Tri(group, from + r0, to + r0, to + r1, o);
                    Tri(group, from + r0, to + r1, from + r1, o);
                    Tri(group, from, from + r0, from + r1, -axis);
                    Tri(group, to, to + r0, to + r1, axis);
                }
            }

            public Mesh ToMesh(string name)
            {
                Mesh m = new Mesh { name = name };
                m.SetVertices(Points);
                m.SetNormals(Normals);
                m.SetUVs(0, new List<Vector2>(new Vector2[Points.Count]));
                m.subMeshCount = Groups.Length;
                for (int g = 0; g < Groups.Length; g++) m.SetTriangles(Groups[g], g);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>
        /// The rack in the space of the mount (x right, y up, z forward). The bay's mounting point is on its floor,
        /// 3.3 m ahead of the hinge of the tail ramp, which is the way out of this bay (both measured by Probe): so y 0
        /// is the floor and the buoys leave towards -z. A pallet on the floor; at its ramp end a bank of two tiers of
        /// ten launch tubes, ten degrees down, their capped mouths to the ramp; ahead of the bank the cabinet that
        /// fires them and the air bottles.
        /// </summary>
        private static Mesh RackMesh()
        {
            Shape s = new Shape();
            const float tube = 0.075f, pitchX = 0.20f, pitchY = 0.24f, tubeLong = 1.00f, tilt = 10f, mouthZ = -2.45f, firstY = 0.32f, midZ = -1.40f;
            // the pallet and its two rails
            s.Box(0, new Vector3(0f, 0.04f, midZ), new Vector3(2.30f, 0.08f, 2.50f));
            for (int side = -1; side <= 1; side += 2) s.Box(0, new Vector3(side * 1.10f, 0.11f, midZ), new Vector3(0.10f, 0.06f, 2.50f));
            // what holds the bank: a beam under each end of the tubes, a plate on either side, a roof
            float half = 0.5f * (Columns - 1) * pitchX + 0.13f;
            s.Box(0, new Vector3(0f, 0.14f, mouthZ + 0.06f), new Vector3(2f * half, 0.12f, 0.10f));
            s.Box(0, new Vector3(0f, 0.20f, mouthZ + 0.94f), new Vector3(2f * half, 0.24f, 0.10f));
            for (int side = -1; side <= 1; side += 2) s.Box(0, new Vector3(side * half, 0.52f, mouthZ + 0.52f), new Vector3(0.04f, 0.84f, 1.12f));
            s.Box(0, new Vector3(0f, 0.95f, mouthZ + 0.52f), new Vector3(2f * half + 0.04f, 0.04f, 1.12f));
            // the tubes, and the caps on their mouths
            Vector3 along = new Vector3(0f, Mathf.Sin(tilt * Mathf.Deg2Rad), Mathf.Cos(tilt * Mathf.Deg2Rad));
            for (int t = 0; t < Tiers; t++)
                for (int c = 0; c < Columns; c++)
                {
                    Vector3 mouth = new Vector3((c - 0.5f * (Columns - 1)) * pitchX, firstY + t * pitchY, mouthZ);
                    s.Tube(1, mouth, mouth + along * tubeLong, tube, 10);
                    s.Tube(2, mouth - along * 0.03f, mouth + along * 0.004f, tube + 0.008f, 10);
                }
            // ahead of the bank: the firing cabinet, a lower locker, two air bottles across the pallet
            s.Box(0, new Vector3(-0.55f, 0.44f, -0.88f), new Vector3(0.80f, 0.72f, 0.46f));
            s.Box(1, new Vector3(0.52f, 0.31f, -0.88f), new Vector3(0.90f, 0.46f, 0.46f));
            s.Box(2, new Vector3(-0.55f, 0.62f, -1.115f), new Vector3(0.50f, 0.10f, 0.012f));
            for (int side = -1; side <= 1; side += 2)
                s.Tube(1, new Vector3(side * 0.12f, 0.20f, -0.36f), new Vector3(side * 0.98f, 0.20f, -0.36f), 0.11f, 12);
            return s.ToMesh("BuoyRack");
        }

        /// <summary>The game's standard lit material, taken from the aircraft itself (its displays use it).</summary>
        private static Material LitOf(GameObject aircraft)
        {
            Material lit = null;
            foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    if (m.name.ToLowerInvariant().Contains("tacscreen")) return m;
                    if (lit == null && m.shader.name == "Universal Render Pipeline/Lit") lit = m;
                }
            return lit;
        }

        private static Material Paint(Material lit, string name, string hex, float smoothness, float metallic, string folder)
        {
            Color c;
            if (!ColorUtility.TryParseHtmlString(hex, out c)) throw new InvalidDataException("not a colour: " + hex);
            Material mat = new Material(lit) { name = name };
            foreach (string p in new[] { "_BaseMap", "_MainTex", "_EmissionMap", "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_ParallaxMap", "_DetailMask", "_DetailAlbedoMap", "_DetailNormalMap" })
                if (mat.HasProperty(p)) mat.SetTexture(p, null);
            // (as the interiors of our aircraft: the colour a little darker than the swatch, and a little light of its own, for the bay is dark)
            foreach (string p in new[] { "_BaseColor", "_Color" })
                if (mat.HasProperty(p)) mat.SetColor(p, new Color(c.r / 1.5f, c.g / 1.5f, c.b / 1.5f, 1f));
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", new Color(c.linear.r * 0.2f, c.linear.g * 0.2f, c.linear.b * 0.2f, 1f));
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            AssetDatabase.CreateAsset(mat, folder + "/" + name + ".mat");
            return mat;
        }

        private static void Set(SerializedObject so, string name, bool value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p == null) throw new InvalidDataException("the game's mount has no field '" + name + "'");
            p.boolValue = value;
        }

        private static void Set(SerializedObject so, string name, float value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p == null) throw new InvalidDataException("the game's mount has no field '" + name + "'");
            p.floatValue = value;
        }

        public static void Build()
        {
            try
            {
                string mod = Arg("-utMod") ?? "Undertow";
                string modRoot = BlueprinterSettings.ModRootFolder + "/" + mod, root = modRoot + "/BuoyRack";
                if (AssetDatabase.IsValidFolder(root)) AssetDatabase.DeleteAsset(root);
                foreach (string f in new[] { modRoot, root }) BlueprinterAssets.EnsureFolder(f);

                string game = BlueprinterSettings.GameAssetRootFolder, suffix = BlueprinterSettings.PlaceholderSuffix;
                GameObject aircraft = AssetDatabase.LoadAssetAtPath<GameObject>(game + "/GameObject/" + Aircraft + suffix + ".prefab");
                if (aircraft == null) throw new FileNotFoundException("the aircraft '" + Aircraft + "' is not among the imported game assets");
                Material lit = LitOf(aircraft);
                if (lit == null) throw new InvalidDataException("no lit material found on " + Aircraft);
                // any mount of the game tells us the type a mount is
                string[] mounts = AssetDatabase.FindAssets("TailHook", new[] { game + "/MonoBehaviour" });
                ScriptableObject like = null;
                foreach (string guid in mounts)
                {
                    ScriptableObject o = AssetDatabase.LoadAssetAtPath<ScriptableObject>(AssetDatabase.GUIDToAssetPath(guid));
                    if (o != null && o.GetType().Name == "WeaponMount") { like = o; break; }
                }
                if (like == null) throw new FileNotFoundException("no mount of the game found to take the type from");

                Mesh mesh = RackMesh();
                AssetDatabase.CreateAsset(mesh, root + "/BuoyRack_Mesh.asset");
                Material frame = Paint(lit, "BuoyRack_Frame", "#3b4046", 0.35f, 0.6f, root);
                Material tubes = Paint(lit, "BuoyRack_Tube", "#8f9a96", 0.3f, 0.2f, root);
                Material caps = Paint(lit, "BuoyRack_Cap", "#d8a31c", 0.25f, 0f, root);

                GameObject go = new GameObject(RackKey);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = new[] { frame, tubes, caps };
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, root + "/" + RackKey + ".prefab");
                UnityEngine.Object.DestroyImmediate(go);

                ScriptableObject mount = ScriptableObject.CreateInstance(like.GetType());
                mount.name = RackKey;
                SerializedObject so = new SerializedObject(mount);
                so.FindProperty("prefab").objectReferenceValue = prefab;
                so.FindProperty("jsonKey").stringValue = RackKey;
                so.FindProperty("info").objectReferenceValue = null;
                so.FindProperty("mountName").stringValue = "Sonobuoy Rack x20";
                so.FindProperty("ammo").intValue = 0;
                foreach (string flag in new[] { "turret", "missileBay", "radar", "tailHook", "slingloadHook", "countermeasure", "colorable", "Cargo", "Troops", "GunAmmo" }) Set(so, flag, false);
                foreach (string flag in new[] { "sortWeapons", "GearSafety", "GroundSafety" }) Set(so, flag, true);
                // The rack with its twenty buoys: 180 kg of pallet and tubes, 14 kg a buoy. A mount without rounds weighs
                // its "empty" mass in the game (measured: 180 kg was all the game counted), so that is the whole of it;
                // the buoys themselves are counted by the plugin (12.2).
                Set(so, "emptyCost", 0.1f);
                Set(so, "emptyMass", 460f);
                Set(so, "mass", 460f);
                foreach (string zero in new[] { "drag", "emptyDrag", "RCS", "emptyRCS" }) Set(so, zero, 0f);
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(mount, root + "/" + RackKey + ".asset");

                OpAddWeaponToHardpoint op = ScriptableObject.CreateInstance<OpAddWeaponToHardpoint>();
                op.weaponJsonKey = RackKey;
                op.aircraft.Add(new OpAddWeaponToHardpoint.AircraftTarget { aircraftJsonKey = Aircraft, hardpointIndices = new List<int> { RearBay } });
                AssetDatabase.CreateAsset(op, root + "/OpAddWeaponToHardpoint_BuoyRack.asset");
                AssetDatabase.SaveAssets();
                Bounds b = mesh.bounds;
                Debug.Log("[Undertow] BUILD STEP DONE: mount " + RackKey + " for " + Aircraft + " hardpoint set " + RearBay + ": " + (mesh.triangles.Length / 3) + " triangles, box centre " + V(b.center) +
                          " size " + V(b.size) + ", lit material from '" + lit.name + "' (" + lit.shader.name + "), mount type " + like.GetType().Name);
            }
            catch (Exception e)
            {
                Debug.LogError("[Undertow] BUILD FAILED: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(2);
            }
        }

        public static void Probe()
        {
            try
            {
                string aircraft = Arg("-utAircraft") ?? Aircraft, output = Arg("-utOut");
                int set = int.Parse(Arg("-utSet") ?? RearBay.ToString(Inv), Inv);
                if (string.IsNullOrEmpty(output)) throw new ArgumentException("no -utOut");
                string prefabPath = BlueprinterSettings.GameAssetRootFolder + "/GameObject/" + aircraft + BlueprinterSettings.PlaceholderSuffix + ".prefab";
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) throw new FileNotFoundException("no prefab " + prefabPath);
                StringBuilder sb = new StringBuilder();
                sb.Append("aircraft ").Append(aircraft).Append('\n');
                Component manager = null;
                foreach (Component c in prefab.GetComponentsInChildren<Component>(true))
                    if (c != null && c.GetType().Name == "WeaponManager") { manager = c; break; }
                if (manager == null) throw new InvalidDataException("no WeaponManager on " + aircraft);
                SerializedObject so = new SerializedObject(manager);
                SerializedProperty sets = so.FindProperty("hardpointSets");
                for (int i = 0; i < sets.arraySize; i++)
                {
                    SerializedProperty hs = sets.GetArrayElementAtIndex(i);
                    SerializedProperty options = hs.FindPropertyRelative("weaponOptions"), points = hs.FindPropertyRelative("hardpoints");
                    sb.Append("set ").Append(i).Append(" '").Append(hs.FindPropertyRelative("name").stringValue).Append("': ").Append(options.arraySize).Append(" options, ")
                      .Append(points.arraySize).Append(" hardpoints\n");
                    for (int h = 0; h < points.arraySize; h++)
                    {
                        SerializedProperty hp = points.GetArrayElementAtIndex(h);
                        Transform t = hp.FindPropertyRelative("transform").objectReferenceValue as Transform;
                        SerializedProperty doors = hp.FindPropertyRelative("bayDoors");
                        if (t == null) { sb.Append("    hardpoint ").Append(h).Append(": no transform\n"); continue; }
                        Vector3 at = prefab.transform.InverseTransformPoint(t.position);
                        Quaternion q = Quaternion.Inverse(prefab.transform.rotation) * t.rotation;
                        sb.Append("    hardpoint ").Append(h).Append(": ").Append(PathOf(t, prefab.transform)).Append(" at ").Append(V(at)).Append(", forward ").Append(V(q * Vector3.forward))
                          .Append(", up ").Append(V(q * Vector3.up)).Append(", scale ").Append(V(t.lossyScale)).Append(", bay doors ").Append(doors != null ? doors.arraySize : 0).Append('\n');
                        if (i != set) continue;
                        // where the doors of this bay are and how they swing, and what the mounting point stands on
                        SerializedProperty lasts = hp.FindPropertyRelative("doorOpenDuration");
                        if (lasts != null) sb.Append("        doors stay open ").Append(F(lasts.floatValue)).Append(" s\n");
                        for (int d = 0; doors != null && d < doors.arraySize; d++)
                        {
                            Component door = doors.GetArrayElementAtIndex(d).objectReferenceValue as Component;
                            if (door == null) continue;
                            SerializedObject ds = new SerializedObject(door);
                            Quaternion dq = Quaternion.Inverse(prefab.transform.rotation) * door.transform.rotation;
                            sb.Append("        door ").Append(d).Append(": ").Append(PathOf(door.transform, prefab.transform)).Append(" (").Append(door.GetType().Name).Append(") at ")
                              .Append(V(prefab.transform.InverseTransformPoint(door.transform.position))).Append(", right ").Append(V(dq * Vector3.right)).Append(", up ").Append(V(dq * Vector3.up))
                              .Append(", forward ").Append(V(dq * Vector3.forward));
                            foreach (string field in new[] { "hingeAngle", "openSpeed", "closeSpeed" })
                            {
                                SerializedProperty fp = ds.FindProperty(field);
                                if (fp != null && fp.propertyType == SerializedPropertyType.Float) sb.Append(", ").Append(field).Append(' ').Append(F(fp.floatValue));
                            }
                            Bounds db;
                            if (BoxIn(door.gameObject, prefab.transform, true, out db)) sb.Append(", box centre ").Append(V(db.center)).Append(" size ").Append(V(db.size));
                            sb.Append('\n');
                        }
                        for (Transform up = t.parent; up != null && up != prefab.transform; up = up.parent)
                        {
                            Bounds fb;
                            if (!BoxIn(up.gameObject, prefab.transform, false, out fb)) continue;
                            sb.Append("        stands in '").Append(PathOf(up, prefab.transform)).Append("': own mesh box centre ").Append(V(fb.center)).Append(" size ").Append(V(fb.size)).Append('\n');
                        }
                    }
                    if (i != set) continue;
                    for (int o = 0; o < options.arraySize; o++)
                    {
                        ScriptableObject mount = options.GetArrayElementAtIndex(o).objectReferenceValue as ScriptableObject;
                        if (mount == null) continue;
                        SerializedObject ms = new SerializedObject(mount);
                        GameObject mp = ms.FindProperty("prefab").objectReferenceValue as GameObject;
                        sb.Append("    option '").Append(ms.FindProperty("mountName").stringValue).Append("' key ").Append(ms.FindProperty("jsonKey").stringValue)
                          .Append(", info ").Append(ms.FindProperty("info").objectReferenceValue != null ? "yes" : "none")
                          .Append(", ammo ").Append(ms.FindProperty("ammo").intValue).Append(", mass ").Append(F(ms.FindProperty("mass").floatValue))
                          .Append(" / empty ").Append(F(ms.FindProperty("emptyMass").floatValue)).Append(", cost empty ").Append(F(ms.FindProperty("emptyCost").floatValue));
                        Bounds box;
                        if (mp != null && Box(mp, out box)) sb.Append(", box centre ").Append(V(box.center)).Append(" size ").Append(V(box.size));
                        if (mp != null)
                        {
                            List<string> kinds = new List<string>();
                            foreach (Component c in mp.GetComponents<Component>())
                                if (c != null && !(c is Transform)) kinds.Add(c.GetType().Name);
                            sb.Append(", root '").Append(mp.name).Append("' layer ").Append(mp.layer).Append(" components [").Append(string.Join(", ", kinds.ToArray())).Append("], ")
                              .Append(mp.GetComponentsInChildren<Transform>(true).Length).Append(" objects");
                        }
                        sb.Append('\n');
                    }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
                File.WriteAllText(output, sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[Undertow] BUILD STEP DONE: hardpoints of " + aircraft + " written to " + output);
            }
            catch (Exception e)
            {
                Debug.LogError("[Undertow] BUILD FAILED: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(2);
            }
        }
    }
}
