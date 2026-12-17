using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Runtime.CompilerServices;
using Undertow.Platform;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    // UTRF v1. Positions are pivot-local, pivots are in the model frame.
    // Parsing uses only managed value types and never calls Unity's native API.
    internal sealed class RuntimeMeshRefit
    {
        internal sealed class Swatch
        {
            internal Color Srgb;
            internal float Smoothness, Metallic;
            internal byte Flags;
        }

        internal sealed class Entry
        {
            internal string Part;
            internal byte Lod;
            internal Vector3 Pivot;
            internal Vector3[] Positions, Normals;
            internal Vector2[] Uv;
            internal string[] Materials;
            internal int[][] Triangles;
            internal string Name { get { return Part + (Lod == 0 ? "" : "_LOD" + Lod); } }
        }

        internal string UnitKey;
        internal bool Aircraft;
        internal readonly Dictionary<string, Swatch> Palette = new Dictionary<string, Swatch>();
        internal readonly List<Entry> Entries = new List<Entry>();
        private const int Limit = 32 * 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static RuntimeMeshRefit Load(string path)
        {
            using (var file = File.OpenRead(path)) return Parse(file);
        }

        private static MemoryStream Buffer(Stream source)
        {
            var result = new MemoryStream();
            byte[] block = new byte[32768];
            int n;
            while ((n = source.Read(block, 0, block.Length)) > 0)
            {
                if (result.Length + n > Limit) throw new InvalidDataException("Oversized UTRF");
                result.Write(block, 0, n);
            }
            result.Position = 0;
            return result;
        }

        internal static RuntimeMeshRefit Parse(Stream stream)
        {
            try
            {
                using (var input = Buffer(stream))
                {
                    if (!MeshResource.IsGzip(input)) return Read(input);
                    using (var gzip = new GZipStream(input, CompressionMode.Decompress, true))
                    using (var raw = Buffer(gzip))
                    {
                        // Some Mono inflaters accept EOF before the gzip footer.
                        if (input.Length < 18 || BitConverter.ToUInt32(input.GetBuffer(), (int)input.Length - 4) != raw.Length)
                            throw new InvalidDataException("Incomplete UTRF gzip");
                        return Read(raw);
                    }
                }
            }
            catch (EndOfStreamException e) { throw new InvalidDataException("Truncated UTRF", e); }
            catch (DecoderFallbackException e) { throw new InvalidDataException("Invalid UTRF UTF-8", e); }
        }

        private static int Count(BinaryReader r, int max)
        {
            int n = r.ReadInt32();
            if (n <= 0 || n > max) throw new InvalidDataException("Invalid UTRF count " + n);
            return n;
        }

        private static string Text(BinaryReader r)
        {
            int n = Count(r, 256);
            byte[] b = r.ReadBytes(n);
            if (b.Length != n) throw new EndOfStreamException();
            string s = Utf8.GetString(b);
            if (String.IsNullOrWhiteSpace(s) || s.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
                throw new InvalidDataException("Invalid UTRF name");
            return s;
        }

        private static float Number(BinaryReader r)
        {
            float x = r.ReadSingle();
            if (float.IsNaN(x) || float.IsInfinity(x)) throw new InvalidDataException("Nonfinite UTRF value");
            return x;
        }

        private static Vector3 Point(BinaryReader r)
        {
            return new Vector3(Number(r), Number(r), Number(r));
        }

        private static RuntimeMeshRefit Read(Stream stream)
        {
            var result = new RuntimeMeshRefit();
            var names = new HashSet<string>();
            using (var r = new BinaryReader(stream))
            {
                if (r.ReadUInt32() != 0x46525455 || r.ReadInt32() != 1) throw new InvalidDataException("Unknown UTRF format");
                byte kind = r.ReadByte();
                if (kind > 1) throw new InvalidDataException("Unknown UTRF kind");
                result.Aircraft = kind == 1;
                result.UnitKey = Text(r);
                int materials = Count(r, 512);
                for (int i = 0; i < materials; ++i)
                {
                    string name = Text(r);
                    var m = new Swatch {
                        Srgb = new Color(Number(r), Number(r), Number(r), Number(r)),
                        Smoothness = Number(r), Metallic = Number(r), Flags = r.ReadByte()
                    };
                    if (m.Flags > 31 || result.Palette.ContainsKey(name)) throw new InvalidDataException("Invalid material " + name);
                    result.Palette.Add(name, m);
                }
                int entries = Count(r, 2048);
                for (int i = 0; i < entries; ++i)
                {
                    var e = new Entry { Part = Text(r), Lod = r.ReadByte(), Pivot = Point(r) };
                    if (e.Lod > 2 || !names.Add(e.Name)) throw new InvalidDataException("Invalid UTRF entry " + e.Name);
                    int n = Count(r, 500000);
                    if (n < 3 || stream.Length - stream.Position < n * 32) throw new InvalidDataException("Invalid vertex buffer");
                    e.Positions = new Vector3[n];
                    e.Normals = new Vector3[n];
                    e.Uv = new Vector2[n];
                    for (int j = 0; j < n; ++j) e.Positions[j] = Point(r);
                    for (int j = 0; j < n; ++j) e.Normals[j] = Point(r);
                    for (int j = 0; j < n; ++j) e.Uv[j] = new Vector2(Number(r), Number(r));
                    int slots = Count(r, 512);
                    e.Materials = new string[slots];
                    e.Triangles = new int[slots][];
                    for (int j = 0; j < slots; ++j)
                    {
                        string material = e.Materials[j] = Text(r);
                        if (!result.Palette.ContainsKey(material)) throw new InvalidDataException("Unknown material " + material);
                        int size = Count(r, 3000000);
                        if (size % 3 != 0 || stream.Length - stream.Position < size * 4) throw new InvalidDataException("Invalid triangle buffer");
                        var indices = e.Triangles[j] = new int[size];
                        for (int k = 0; k < size; ++k)
                        {
                            int v = r.ReadInt32();
                            if (v < 0 || v >= n) throw new InvalidDataException("Invalid UTRF index");
                            indices[k] = v;
                        }
                    }
                    result.Entries.Add(e);
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing UTRF data");
            }
            return result;
        }

        internal static bool ApplyBoat(GameObject prefab, SubmarineSpec spec)
        {
            return Apply(prefab, spec.Key, false);
        }

        internal static bool ApplyAircraft(GameObject prefab, string unitKey)
        {
            return (unitKey == "UT_Angler" || unitKey == "UT_Skua") && Apply(prefab, unitKey, true);
        }

        // Unity installs on the main thread. Weak keys do not pin old scenes or
        // confuse a recycled instance ID with a previously upgraded prefab.
        private static readonly ConditionalWeakTable<GameObject, string> installed =
            new ConditionalWeakTable<GameObject, string>();

        private static bool Apply(GameObject prefab, string key, bool aircraft)
        {
            if (!prefab) return false;
            string previous;
            if (installed.TryGetValue(prefab, out previous)) return previous == key;
            try
            {
                string dir = Path.GetDirectoryName(typeof(RuntimeMeshRefit).Assembly.Location);
                var pack = Load(Path.Combine(dir, "models", key.Substring(3) + ".utrefit"));
                if (pack.UnitKey != key || pack.Aircraft != aircraft) throw new InvalidDataException("Wrong refit for " + key);
                pack.Install(prefab);
                installed.Add(prefab, key);
                UndertowPlugin.Log.LogInfo("Undertow: " + key + " upgraded " + pack.Entries.Count + " meshes from UTRF");
                return true;
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: " + key + " retaining pack model. " + ex.Message);
                return false;
            }
        }

        // Only builder-owned exterior objects are candidates. A file must never
        // redirect a mesh assignment into the donor hierarchy or cockpit rig.
        private static readonly HashSet<string> Exterior = new HashSet<string> {
            "Badge_Port", "Badge_Stbd", "BayDoor_L", "BayDoor_R", "CabinDoor", "CrewDoor", "DipEye", "DipHatch",
            "DipProbe", "EngineFan_L", "EngineFan_R", "Engine_L", "Engine_R", "Fin", "Fin_RudderLower",
            "Fin_RudderUpper", "Fuselage", "GearBrace_Main_Lower_L", "GearBrace_Main_Lower_R",
            "GearBrace_Main_Upper_L", "GearBrace_Main_Upper_R", "GearBrace_Nose_Lower", "GearBrace_Nose_Upper",
            "GearDoor_MainInner_L", "GearDoor_MainInner_R", "GearDoor_Main_L", "GearDoor_Main_R",
            "GearDoor_Nose_L", "GearDoor_Nose_R", "Gear_Main_L", "Gear_Main_R", "Gear_Main_Wheel1_L",
            "Gear_Main_Wheel1_R", "Gear_Main_Wheel2_L", "Gear_Main_Wheel2_R", "Gear_Main_Wheel_L",
            "Gear_Main_Wheel_R", "Gear_Nose", "Gear_Nose_Wheel1", "Gear_Nose_Wheel2", "MadBoom", "MainRotor",
            "MainRotor_Blade1", "MainRotor_Blade2", "MainRotor_Blade3", "MainRotor_Blade4", "MainRotor_Blade5",
            "Radome", "Sponson_L", "Sponson_R", "Stabilator_L", "Stabilator_R", "StubWing_L", "StubWing_R",
            "TailBoom", "TailFan", "Tailplane_Elevator_L", "Tailplane_Elevator_R", "Tailplane_L", "Tailplane_R",
            "Turret", "Wing_Aileron_L", "Wing_Aileron_R", "Wing_Flap_L", "Wing_Flap_R", "Wing_L", "Wing_R"
        };

        private static Mesh Build(Entry e, List<UnityEngine.Object> allocated)
        {
            var mesh = new Mesh { name = e.Name, hideFlags = HideFlags.HideAndDontSave };
            allocated.Add(mesh);
            if (e.Positions.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = e.Positions;
            mesh.normals = e.Normals;
            mesh.uv = e.Uv;
            mesh.subMeshCount = e.Triangles.Length;
            for (int i = 0; i < e.Triangles.Length; ++i) mesh.SetTriangles(e.Triangles[i], i, false);
            mesh.RecalculateBounds();
            if (Array.Exists(e.Uv, p => p.x != 0 || p.y != 0)) mesh.RecalculateTangents();
            return mesh;
        }

        private sealed class Binding
        {
            internal MeshFilter Filter;
            internal MeshRenderer Renderer;
            internal Mesh OldMesh, Replacement;
            internal Material[] Original, Materials;
        }

        private Dictionary<string, Material> Resolve(Transform root, List<UnityEngine.Object> allocated)
        {
            var found = new Dictionary<string, Material>();
            string prefix = UnitKey.Substring(3) + "_";
            Material template = null;
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                foreach (var m in renderer.sharedMaterials)
                {
                    if (!m) continue;
                    string name = m.name.Replace(" (Instance)", "");
                    // Clear slots on fuselage and doors use the same donor glass
                    // as the untouched canopy. Never clone or recolour this shader.
                    if (Aircraft && renderer.name == "UT_Canopy" && name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0)
                        found[prefix + "Clear"] = m;
                    if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    found[name] = m;
                    if (name == prefix + (Aircraft ? "Metal" : "Mast")) template = m;
                }
            }
            foreach (var pair in Palette)
            {
                Swatch m = pair.Value;
                if (Aircraft && !AircraftUnits.AtlasDetail(pair.Key) && AircraftUnits.BodyTone(pair.Key) != ((m.Flags & 16) != 0))
                    throw new InvalidDataException("Mismatched livery slot " + pair.Key);
                if (found.ContainsKey(pair.Key)) continue;
                if ((m.Flags & 3) != 0) throw new InvalidDataException("Missing protected material " + pair.Key);
                // ShipHullShader and AircraftSkin store colour and gloss in maps.
                // Reuse ModelPack's small flat maps and its URP/Lit scalar fallback.
                found.Add(pair.Key, ModelPack.MakeMaterial(new ModelPack.Mat {
                    Name = pair.Key, Color = m.Srgb.linear, Smoothness = m.Smoothness, Metallic = m.Metallic
                }, template, allocated));
            }
            return found;
        }

        internal static bool SolidSkin(string part, string material)
        {
            bool skin=part=="Fuselage" || part=="CabinDoor" || part=="CrewDoor" ||
                part=="BayDoor_L" || part=="BayDoor_R";
            return skin && !material.EndsWith("_Clear",StringComparison.Ordinal)
                && !material.EndsWith("_Glass",StringComparison.Ordinal);
        }

        internal const string AtlasPrefix="UT_LiveryAtlas_";
        internal static bool AtlasSlot(string part,string material)
        {
            return Exterior.Contains(part) && !Badge(part) && AircraftUnits.BodyTone(material);
        }
        internal static bool Badge(string part)
        {
            return part=="Badge_Port" || part=="Badge_Stbd";
        }
        internal static string LiveryResource(string unitKey,string map)
        {
            if(unitKey!="UT_Skua" && unitKey!="UT_Angler") return null;
            return "Undertow.AircraftLivery."+unitKey.ToLowerInvariant()+"_"+map+".png";
        }
        private static Texture2D LiveryMap(string key,string map,List<UnityEngine.Object> allocated)
        {
            using(var source=MeshResource.Open(LiveryResource(key,map)))
            {
                if(source==null) return null;
                var texture=new Texture2D(2,2,TextureFormat.RGBA32,true,map!="albedo");
                allocated.Add(texture);
                using(var reader=new BinaryReader(source))
                    if(!ImageConversion.LoadImage(texture,reader.ReadBytes(checked((int)source.Length)),true) ||
                        texture.width!=2048 || texture.height!=2048)
                        throw new InvalidDataException("Invalid 2K "+key+" "+map);
                texture.name=AtlasPrefix+key+"_"+map;
                texture.hideFlags=HideFlags.HideAndDontSave;
                texture.filterMode=FilterMode.Trilinear;texture.anisoLevel=8;
                texture.wrapMode=TextureWrapMode.Clamp;
                return texture;
            }
        }
        private static Material TryLoadAircraftLivery(string unitKey,List<UnityEngine.Object> allocated)
        {
            if(LiveryResource(unitKey,"albedo")==null) return null;
            int start=allocated.Count;
            bool complete=false;
            try
            {
                var albedo=LiveryMap(unitKey,"albedo",allocated);
                if(!albedo) return null;
                var mask=LiveryMap(unitKey,"mask",allocated);
                var normal=LiveryMap(unitKey,"normal",allocated);
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if(!mask || !normal || !shader || !shader.isSupported) return null;
                var mat=new Material(shader);
                allocated.Add(mat);
                mat.name=AtlasPrefix+unitKey;
                mat.hideFlags=HideFlags.HideAndDontSave;
                mat.SetTexture("_BaseMap",albedo);mat.SetColor("_BaseColor",Color.white);
                mat.SetTexture("_MetallicGlossMap",mask);
                mat.SetFloat("_Metallic",1);mat.SetFloat("_Smoothness",1);
                mat.SetFloat("_GlossMapScale",1);mat.SetFloat("_SmoothnessTextureChannel",0);
                mat.SetFloat("_WorkflowMode",1);mat.DisableKeyword("_SPECULAR_SETUP");
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");mat.EnableKeyword("_METALLICGLOSSMAP");
                mat.SetTexture("_BumpMap",normal);mat.SetFloat("_BumpScale",.85f);
                mat.EnableKeyword("_NORMALMAP");
                mat.SetFloat("_Surface",0);mat.SetFloat("_ZWrite",1);
                mat.SetOverrideTag("RenderType","Opaque");mat.renderQueue=(int)RenderQueue.Geometry;
                complete=true;
                return mat;
            }
            catch(Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: "+unitKey+" using flat paint. "+ex.Message);
                return null;
            }
            finally
            {
                if(!complete)
                {
                    for(int i=start;i<allocated.Count;i++) if(allocated[i]) UnityEngine.Object.Destroy(allocated[i]);
                    allocated.RemoveRange(start,allocated.Count-start);
                }
            }
        }

        // The donor AircraftSkin shader may discard fragments independently of URP's
        // surface flag. Use a dedicated opaque shader on the skin, never on windows.
        private static Material Skin(Material donor, Swatch color, List<UnityEngine.Object> allocated)
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            var m=shader && shader.isSupported ? new Material(shader) : new Material(donor);
            allocated.Add(m);
            m.name=donor.name;
            m.hideFlags=HideFlags.HideAndDontSave;
            var tint=color.Srgb.linear;
            tint.a=1;
            foreach(var key in new[]{"_BaseColor","_Color"}) if(m.HasProperty(key)) m.SetColor(key,tint);
            foreach(var key in new[]{"_Surface","_AlphaClip","_Cull","_DstBlend","_DstBlendAlpha","_Cutoff"})
                if(m.HasProperty(key)) m.SetFloat(key,0);
            foreach(var key in new[]{"_ZWrite","_SrcBlend","_SrcBlendAlpha"}) if(m.HasProperty(key)) m.SetFloat(key,1);
            if(m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness",color.Smoothness);
            if(m.HasProperty("_Metallic")) m.SetFloat("_Metallic",color.Metallic);
            foreach(var keyword in new[]{"_SURFACE_TYPE_TRANSPARENT","_ALPHATEST_ON","_ALPHABLEND_ON","_ALPHAPREMULTIPLY_ON"})
                m.DisableKeyword(keyword);
            m.SetOverrideTag("RenderType","Opaque");
            m.renderQueue=(int)RenderQueue.Geometry;
            return m;
        }

        private void Install(GameObject prefab)
        {
            Transform root = Aircraft ? prefab.transform : prefab.transform.Find("UT_Model");
            if (!root) throw new InvalidDataException("Missing UT_Model");
            var filters = new Dictionary<string, MeshFilter>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                string name = mf.name;
                if (Aircraft && name.StartsWith("UT_", StringComparison.Ordinal)) name = name.Substring(3);
                else if (Aircraft && !name.StartsWith("Badge_", StringComparison.Ordinal)) continue;
                filters[name] = mf;
            }
            if (UnitKey == "UT_Warden" && (!Entries.Exists(e => e.Name == "Duct") || !Entries.Exists(e => e.Name == "Propeller")))
                throw new InvalidDataException("Incomplete Warden pump-jet");
            var allocated = new List<UnityEngine.Object>();
            var changes = new List<Binding>();
            var additions = new List<Renderer>();
            var group = prefab.GetComponent<LODGroup>();
            LOD[] original = null;
            try
            {
                var materials = Resolve(root, allocated);
                // An older flat UTRF has no exterior UVs, even if the DLL has maps.
                bool unwrapped=Aircraft && Entries.Exists(e=>e.Part=="Fuselage" && e.Lod==0 &&
                    Array.Exists(e.Uv,uv=>uv.x!=0 || uv.y!=0));
                var atlas=unwrapped?TryLoadAircraftLivery(UnitKey,allocated):null;
                var skins = new Dictionary<string,Material>();
                foreach (Entry e in Entries)
                {
                    // Only the Skua cabin shell is replaced. Controls and display objects stay in the pack.
                    bool cabin = UnitKey == "UT_Skua" && e.Part == "Interior" && e.Lod == 0;
                    if (Aircraft && !cabin && !Exterior.Contains(e.Part)) throw new InvalidDataException("Protected aircraft part " + e.Part);
                    MeshFilter mf;
                    if (!filters.TryGetValue(e.Name, out mf))
                    {
                        if (Aircraft || e.Lod != 0 || !e.Part.StartsWith("UTD_", StringComparison.Ordinal))
                            throw new InvalidDataException("Missing mesh " + e.Name);
                        // The five new detail batches have no nodes in 0.10.12.
                        var go = new GameObject(e.Name);
                        allocated.Add(go);
                        go.layer = filters["Hull"].gameObject.layer;
                        go.transform.SetParent(root, false);
                        go.transform.localPosition = e.Pivot;
                        mf = go.AddComponent<MeshFilter>();
                        additions.Add(go.AddComponent<MeshRenderer>());
                    }
                    if (Aircraft && e.Lod > 0 && mf.transform.parent != filters[e.Part].transform)
                        throw new InvalidDataException("Wrong aircraft LOD parent " + e.Name);
                    if (!Aircraft && (mf.transform.localPosition - e.Pivot).sqrMagnitude > 0.000001f)
                        throw new InvalidDataException("Unexpected pivot " + e.Name);
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (!mr) throw new InvalidDataException("Missing renderer " + e.Name);
                    var slots = Array.ConvertAll(e.Materials, n => materials[n]);
                    if (Aircraft)
                        for(int j=0;j<slots.Length;j++)
                        {
                            string key=e.Materials[j];
                            if(atlas && (Palette[key].Flags&16)!=0 && AtlasSlot(e.Part,key)) {slots[j]=atlas;continue;}
                            if(!SolidSkin(e.Part,key)) continue;
                            if(!skins.ContainsKey(key)) skins.Add(key,Skin(slots[j],Palette[key],allocated));
                            slots[j]=skins[key];
                        }
                    if (cabin)
                    {
                        if (mf.transform.parent != root || mf.name != "UT_Interior")
                            throw new InvalidDataException("Unexpected cabin hierarchy");
                        var old = mr.sharedMaterials;
                        for (int j = 0; j < slots.Length; j++)
                        {
                            string key = e.Materials[j];
                            slots[j] = Array.Find(old, m => m && m.name.Replace(" (Instance)", "") == key);
                            if (!slots[j]) throw new InvalidDataException("Missing cabin binding " + key);
                        }
                    }
                    changes.Add(new Binding {
                        Filter = mf, Renderer = mr, OldMesh = mf.sharedMesh, Original = mr.sharedMaterials,
                        // The insignia is painted in the atlas. Leave the old nodes in the
                        // LOD hierarchy, without geometry, so a failed install can roll back.
                        Replacement = atlas && Badge(e.Part)?null:Build(e, allocated), Materials = slots
                    });
                }
                foreach (Binding b in changes)
                {
                    b.Filter.sharedMesh = b.Replacement;
                    b.Renderer.sharedMaterials = b.Materials;
                }
                if (additions.Count > 0)
                {
                    original = group.GetLODs();
                    var levels = (LOD[])original.Clone();
                    additions.AddRange(levels[0].renderers);
                    levels[0].renderers = additions.ToArray();
                    group.SetLODs(levels);
                }
                if (group) group.RecalculateBounds();
            }
            catch
            {
                foreach (Binding b in changes)
                {
                    b.Filter.sharedMesh = b.OldMesh;
                    b.Renderer.sharedMaterials = b.Original;
                }
                if (original != null) group.SetLODs(original);
                foreach (var item in allocated) if (item) UnityEngine.Object.Destroy(item);
                throw;
            }
        }
    }
}
