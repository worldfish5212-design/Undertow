using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>
    /// The moving parts of a boat's visible model, kept on the model's root so that every instance finds them again.
    /// </summary>
    public class ModelParts : MonoBehaviour
    {
        /// <summary>In the order of Undertow.Platform.MastKind; an entry may be null.</summary>
        public Transform[] Masts = new Transform[0];
        public float[] HousedY = new float[0];
        public float[] Travel = new float[0];
        public Transform Propeller;
        /// <summary>Further rotors ("Propeller_2", ...: a boat with two pump-jets); every second one turns the other way.</summary>
        public Transform[] MorePropellers = new Transform[0];

        private float propAngle;
        private bool badgeSettled;
        private float badgeCheckAt;

        /// <summary>
        /// The paint's badge places wait for the unit to have a side, then take that faction's badge (FactionBadge).
        /// </summary>
        private void Update()
        {
            if (badgeSettled || Time.unscaledTime < badgeCheckAt) return;
            badgeCheckAt = Time.unscaledTime + 1f;
            badgeSettled = FactionBadge.Apply(transform);
        }

        /// <param name="mastPosition">0 = housed .. 1 = raised, per mast; null leaves the masts alone</param>
        internal Transform[] Port, Stbd;
        internal Material WellFinish, LeafFinish;

        private void OnDestroy()
        {
            if (WellFinish) Destroy(WellFinish);
            if (LeafFinish) Destroy(LeafFinish);
        }

        public void Apply(Platform.MastSet masts, float knots, float dt)
        {
            if (masts != null)
            {
                for (int i = 0; i < Masts.Length && i < masts.Hatches.Length; i++)
                {
                    Transform m = Masts[i];
                    if (m == null) continue;
                    Vector3 p = m.localPosition;
                    var state = masts.Hatches[i];
                    float rise = state.MastRise;
                    if (Port != null && Port[i] && Stbd[i])
                    {
                        Port[i].localRotation = Quaternion.AngleAxis(95f * state.DoorAngle, Vector3.forward);
                        Stbd[i].localRotation = Quaternion.AngleAxis(-95f * state.DoorAngle, Vector3.forward);
                        // The drive takes up slack inside the well. Keep the visible mast housed
                        // through the door swing, including the last 2% of retraction.
                        rise = state.DoorAngle < 1f ? 0f : Mathf.InverseLerp(.02f, 1f, rise);
                    }
                    p.y = HousedY[i] + Travel[i] * rise;
                    m.localPosition = p;
                }
            }
            if (Propeller != null)
            {
                // about 150 turns per minute at 20 knots
                propAngle = Mathf.Repeat(propAngle + knots * 45f * dt, 360f);
                Propeller.localRotation = Quaternion.Euler(0f, 0f, propAngle);
                for (int i = 0; i < MorePropellers.Length; i++)
                    if (MorePropellers[i] != null) MorePropellers[i].localRotation = Quaternion.Euler(0f, 0f, i % 2 == 0 ? -propAngle : propAngle);
            }
        }
    }

    /// <summary>
    /// A boat's visible model read from a mesh pack (*.utmesh, written by art/tools/build_boat.py from Blender) and
    /// built into Unity meshes at load time. This is how a new hull gets into the game without the Unity editor; the
    /// same model also exists as FBX for the content-pack pipeline.
    /// File layout (little endian): "UTMS", version, materials (name, r g b, smoothness, metallic), then per mesh:
    /// name, pivot, mast travel, vertices (position, normal), sub-meshes (material name, triangle indices).
    /// </summary>
    internal sealed class ModelPack
    {
        internal sealed class Mat
        {
            public string Name;
            public Color Color;
            public float Smoothness, Metallic;
        }

        internal sealed class Part
        {
            public string Name;
            public Vector3 Pivot;
            public float MastTravel;
            public Vector3[] Vertices, Normals;
            public string[] SubMaterials;
            public int[][] Triangles;
        }

        private readonly List<Mat> materials = new List<Mat>();
        internal readonly List<Part> parts = new List<Part>();

        internal int Triangles { get; private set; }
        internal int PartCount
        {
            get { return parts.Count; }
        }

        private static string ReadString(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 4096) throw new InvalidDataException("bad string length " + n);
            var bytes=r.ReadBytes(n);
            if (bytes.Length!=n) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(bytes);
        }

        // UTMS v1 stores pivot translations. UVs are zero-filled and rotations are identity.
        private static float ReadFinite(BinaryReader reader)
        {
            float value=reader.ReadSingle();
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new InvalidDataException("nonfinite UTMS value");
            return value;
        }

        internal static ModelPack Load(string path)
        {
            ModelPack pack = new ModelPack();
            using (BinaryReader r = new BinaryReader(File.OpenRead(path)))
            {
                if (r.ReadByte() != 'U' || r.ReadByte() != 'T' || r.ReadByte() != 'M' || r.ReadByte() != 'S') throw new InvalidDataException("not a mesh pack");
                int version = r.ReadInt32();
                if (version != 1) throw new InvalidDataException("mesh pack version " + version);
                int nm = r.ReadInt32();
                if (nm<0 || nm>4096) throw new InvalidDataException("bad material count");
                for (int i = 0; i < nm; i++)
                {
                    Mat m = new Mat();
                    m.Name = ReadString(r);
                    m.Color = new Color(ReadFinite(r), ReadFinite(r), ReadFinite(r), 1f);
                    m.Smoothness = ReadFinite(r);
                    m.Metallic = ReadFinite(r);
                    pack.materials.Add(m);
                }
                int np = r.ReadInt32();
                if (np<=0 || np>65535) throw new InvalidDataException("bad part count");
                for (int i = 0; i < np; i++)
                {
                    Part p = new Part();
                    p.Name = ReadString(r);
                    p.Pivot = new Vector3(ReadFinite(r), ReadFinite(r), ReadFinite(r));
                    p.MastTravel = ReadFinite(r);
                    int nv = r.ReadInt32();
                    if (nv < 0 || nv > 2000000 || 24L*nv>r.BaseStream.Length-r.BaseStream.Position) throw new InvalidDataException("bad vertex count");
                    p.Vertices = new Vector3[nv];
                    p.Normals = new Vector3[nv];
                    for (int k = 0; k < nv; k++)
                    {
                        p.Vertices[k] = new Vector3(ReadFinite(r), ReadFinite(r), ReadFinite(r));
                        p.Normals[k] = new Vector3(ReadFinite(r), ReadFinite(r), ReadFinite(r));
                    }
                    int ns = r.ReadInt32();
                    if (ns<0 || ns>4096) throw new InvalidDataException("bad submesh count");
                    p.SubMaterials = new string[ns];
                    p.Triangles = new int[ns][];
                    for (int s = 0; s < ns; s++)
                    {
                        p.SubMaterials[s] = ReadString(r);
                        int ni = r.ReadInt32();
                        if (ni < 0 || ni > 6000000 || ni%3!=0 || 4L*ni>r.BaseStream.Length-r.BaseStream.Position) throw new InvalidDataException("bad index count");
                        int[] tri = new int[ni];
                        for (int k = 0; k < ni; k++)
                        {
                            tri[k] = r.ReadInt32();
                            if ((uint)tri[k]>=(uint)nv) throw new InvalidDataException("triangle index outside "+p.Name);
                        }
                        p.Triangles[s] = tri;
                        pack.Triangles += ni / 3;
                    }
                    pack.parts.Add(p);
                }
            }
            return pack;
        }

        /// <summary>
        /// A material for one of the pack's colours, made from a material of the hull the unit is built on: the game's own
        /// shader and settings, without that hull's textures.
        /// </summary>
        private static Texture2D Flat(List<UnityEngine.Object> allocated,string name, Color c, bool linear)
        {
            Texture2D t = new Texture2D(4, 4, TextureFormat.RGBA32, false, linear);
            allocated.Add(t);
            t.name = name;
            t.hideFlags = HideFlags.HideAndDontSave;
            t.wrapMode = TextureWrapMode.Repeat;
            t.filterMode = FilterMode.Point;
            Color[] px = new Color[16];
            for (int i = 0; i < px.Length; i++) px[i] = c;
            t.SetPixels(px);
            t.Apply(false, true);
            return t;
        }

        /// <summary>
        /// The game's hull shader (Shader Graphs/ShipHullShader) has no colour or gloss numbers: everything comes from
        /// maps. Read off the stock corvette's maps on 2026-12-01: _BaseColor albedo (sRGB), _BaseColor_Damage the
        /// burnt look with a low alpha, _Metallic metal in RGB and smoothness in alpha, _Normal / _Normal_Damage in the
        /// DXT5nm layout (x in alpha, y in green), _AO occlusion. So each of the pack's plain colours becomes a set of
        /// tiny one-colour maps.
        /// </summary>
        private static void FillMaps(Material mat, Mat m,List<UnityEngine.Object> allocated)
        {
            Shader sh = mat.shader;
            int n = sh.GetPropertyCount();
            Color albedo = m.Color.gamma;                  // the pack's colours are linear, an sRGB map stores gamma values
            albedo.a = 1f;
            for (int i = 0; i < n; i++)
            {
                if (sh.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                string prop = sh.GetPropertyName(i);
                if (prop.StartsWith("unity_")) continue;
                string lower = prop.ToLowerInvariant();
                Texture2D map;
                if (lower.Contains("normal")) map = Flat(allocated,m.Name + prop, new Color(1f, 0.5f, 0.5f, 0.5f), true);
                else if (lower.Contains("damage"))
                {
                    Color burnt = (m.Color * 0.45f).gamma;
                    burnt.a = 0.1f;
                    map = Flat(allocated,m.Name + prop, burnt, false);
                }
                else if (lower.Contains("metal")) map = Flat(allocated,m.Name + prop, new Color(m.Metallic, m.Metallic, m.Metallic, m.Smoothness), true);
                else if (lower.Contains("ao") || lower.Contains("occlusion")) map = Flat(allocated,m.Name + prop, Color.white, true);
                else if (lower.Contains("basecolor") || lower.Contains("basemap") || lower.Contains("maintex") || lower.Contains("albedo") || lower.Contains("livery")) map = Flat(allocated,m.Name + prop, albedo, false);
                else map = null;
                mat.SetTexture(sh.GetPropertyNameId(i), map);
            }
        }

        internal static Material MakeMaterial(Mat m, Material template,List<UnityEngine.Object> allocated)
        {
            Material mat = template != null ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            allocated.Add(mat);
            mat.name = m.Name;
            mat.hideFlags = HideFlags.HideAndDontSave;
            FillMaps(mat,m,allocated);
            // a shader with plain numbers (not the game's hull shader, but any other the unit may be built on)
            Shader sh = mat.shader;
            int n = sh.GetPropertyCount();
            for (int i = 0; i < n; i++)
            {
                ShaderPropertyType t = sh.GetPropertyType(i);
                string prop = sh.GetPropertyName(i);
                if (t == ShaderPropertyType.Color && (prop == "_BaseColor" || prop == "_Color")) mat.SetColor(prop, m.Color);
                else if (t == ShaderPropertyType.Color && prop == "_EmissionColor") mat.SetColor(prop, Color.black);
                else if ((t == ShaderPropertyType.Float || t == ShaderPropertyType.Range) && (prop == "_Smoothness" || prop == "_Glossiness")) mat.SetFloat(prop, m.Smoothness);
                else if ((t == ShaderPropertyType.Float || t == ShaderPropertyType.Range) && prop == "_Metallic") mat.SetFloat(prop, m.Metallic);
            }
            return mat;
        }

        /// <summary>The rotors after the first under a model's root: "Propeller_2", "Propeller_3", ...</summary>
        internal static Transform[] FurtherPropellers(Transform model)
        {
            List<Transform> list = new List<Transform>();
            for (int k = 2; k < 10; k++)
            {
                Transform t = model.Find("Propeller_" + k);
                if (t == null) break;
                list.Add(t);
            }
            return list.ToArray();
        }

        /// <summary>Builds the model as a child "UT_Model" of <paramref name="parent"/>.</summary>
        public static void NormalizeWinding(Vector3[] vertices, Vector3[] normals, int[] triangles)
        {
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i+1], c = triangles[i+2];
                Vector3 face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (Vector3.Dot(face, normals[a] + normals[b] + normals[c]) >= 0f) continue;
                triangles[i+1] = c;
                triangles[i+2] = b;
            }
        }

        /// <summary>Builds the model and gives a class that has one its refitted propulsor (the Warden's pump-jet).</summary>
        internal GameObject Build(Transform parent, Material template, int layer, string[] mastNames,Vector3 offset,string specKey)
        {
            GameObject model=Build(parent,template,layer,mastNames,offset);
            if (model) BoatPropulsorRefit.Apply(model.transform,specKey);
            return model;
        }

        internal GameObject Build(Transform parent, Material template, int layer, string[] mastNames,Vector3 offset)
        {
            foreach (var part in parts)
                if (part.Normals==null || part.Normals.Length!=part.Vertices.Length) throw new InvalidDataException("bad normals");
            GameObject root=null;
            var allocated=new List<UnityEngine.Object>();
            try
            {
                Dictionary<string, Material> mats = new Dictionary<string, Material>();
                for (int i = 0; i < materials.Count; i++) mats[materials[i].Name] = MakeMaterial(materials[i], template,allocated);
                Material fallback = materials.Count > 0 ? mats[materials[0].Name] : null;

                root = new GameObject("UT_Model");
                root.transform.SetParent(parent, false);
                root.transform.localPosition=offset;
                root.layer = layer;
                ModelParts mp = root.AddComponent<ModelParts>();
                mp.Masts = new Transform[mastNames.Length];
                mp.HousedY = new float[mastNames.Length];
                mp.Travel = new float[mastNames.Length];
                for (int i = 0; i < parts.Count; i++)
                {
                    Part p = parts[i];
                    Mesh mesh = new Mesh();
                    allocated.Add(mesh);
                    mesh.name = "UT_" + p.Name;
                    mesh.hideFlags = HideFlags.HideAndDontSave;
                    if (p.Vertices.Length > 65000) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.vertices = p.Vertices;
                    mesh.normals = p.Normals;
                    mesh.uv = new Vector2[p.Vertices.Length];
                    mesh.subMeshCount = p.Triangles.Length;
                    Material[] used = new Material[p.Triangles.Length];
                    for (int s = 0; s < p.Triangles.Length; s++)
                    {
                        NormalizeWinding(p.Vertices, p.Normals, p.Triangles[s]);
                        mesh.SetTriangles(p.Triangles[s], s);
                        Material m;
                        used[s] = mats.TryGetValue(p.SubMaterials[s], out m) ? m : fallback;
                    }
                    mesh.RecalculateBounds();
                    mesh.UploadMeshData(false);

                    GameObject go = new GameObject(p.Name);
                    go.transform.SetParent(root.transform, false);
                    go.transform.localPosition = p.Pivot;
                    go.layer = layer;
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    MeshRenderer mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = used;
                    mr.shadowCastingMode = ShadowCastingMode.On;

                    for (int k = 0; k < mastNames.Length; k++)
                    {
                        if (p.Name != mastNames[k]) continue;
                        mp.Masts[k] = go.transform;
                        mp.HousedY[k] = p.Pivot.y;
                        mp.Travel[k] = p.MastTravel;
                    }
                    if (p.Name == "Propeller") mp.Propeller = go.transform;
                }
                mp.MorePropellers = FurtherPropellers(root.transform);
                return root;
            }
            catch
            {
                if (root) { root.SetActive(false); root.transform.SetParent(null,false); UnityEngine.Object.Destroy(root); }
                foreach (var item in allocated) UnityEngine.Object.Destroy(item);
                throw;
            }
        }
    }
}
