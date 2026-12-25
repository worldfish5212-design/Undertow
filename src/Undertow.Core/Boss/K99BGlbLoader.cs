using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Undertow.Boss
{
    // Rev 15 is a single embedded buffer, one skin, indexed triangles and TRS nodes.
    // No URI resolution, external codecs, native plugins or UnityEditor dependencies.
    internal sealed class K99BGlbLoader
    {
        internal readonly JObject G;
        internal readonly K99BManifest M;
        internal byte[] Bytes;
        readonly int start, end;
        internal readonly string[] Names;
        readonly Dictionary<Tuple<int,bool,bool,float,float>,Texture2D> textures = new Dictionary<Tuple<int,bool,bool,float,float>,Texture2D>();
        internal readonly Dictionary<int,List<K99BAnimator.Channel>> Tracks = new Dictionary<int,List<K99BAnimator.Channel>>();
        internal readonly List<UnityEngine.Object> Assets = new List<UnityEngine.Object>();
        internal readonly Dictionary<int,float[]> Times = new Dictionary<int,float[]>();
        internal static void Check(bool ok,string name) { K99BManifest.Require(ok,name); }
        internal struct Buffer
        {
            internal byte[] Data;
            internal int Offset,Stride,Size,Count,Width,Format;
            internal float F(int i,int k=0) { return BitConverter.ToSingle(Data,Offset+i*Stride+k*Size); }
            internal int I(int i,int k=0)
            {
                int o=Offset+i*Stride+k*Size;
                return Size==1 ? Data[o] : Size==2 ? BitConverter.ToUInt16(Data,o) : BitConverter.ToInt32(Data,o);
            }
            internal Vector3 V(int i) { return new Vector3(F(i),F(i,1),F(i,2)); }
        }

        int View(JToken view)
        {
            int o=checked(start+((int?)view["byteOffset"]??0)), len=(int)view["byteLength"];
            Check((int)view["buffer"]==0 && o>=start && len>0 && o<=end-len,"buffer view");
            return o;
        }
        internal Buffer Read(int id)
        {
            var a=G["accessors"][id];
            var v=G["bufferViews"][(int)a["bufferView"]];
            int format=(int)a["componentType"], n=(int)a["count"], offset=(int?)a["byteOffset"]??0;
            int size=format==5121?1:format==5123?2:format==5125 || format==5126?4:0;
            string type=(string)a["type"];
            int width=type=="VEC3"?3:type=="VEC2"?2:type=="VEC4"?4:type=="SCALAR"?1:type=="MAT4"?16:0;
            int stride=(int?)v["byteStride"]??width*size;
            Check(size>0 && width>0 && n>0 && offset>=0 && stride>=size*width && a["sparse"]==null &&
                offset+(n-1L)*stride+size*width<=(int)v["byteLength"],"accessor "+id);
            return new Buffer {Data=Bytes,Offset=View(v)+offset,Count=n,Stride=stride,Size=size,Width=width,Format=format};
        }

        internal K99BGlbLoader(string folder,bool wreck=false) : this(folder,wreck,null) {}
        readonly bool damagePack;
        internal K99BGlbLoader(string folder,bool wreck,string file)
        {
            damagePack=file!=null;
            if(!wreck) M=new K99BManifest(folder);
            Bytes=File.ReadAllBytes(Path.Combine(folder,file??(wreck?"K99B_Railgun_Destroyed.glb":K99BManifest.Glb)));
            using (var r=new BinaryReader(new MemoryStream(Bytes)))
            {
                Check(r.ReadInt32()==0x46546c67 && r.ReadInt32()==2 && r.ReadInt32()==Bytes.Length,"GLB header");
                int len=r.ReadInt32();
                Check(len>0 && len<=Bytes.Length-28 && r.ReadInt32()==0x4e4f534a,"JSON chunk");
                G=JObject.Parse(System.Text.Encoding.UTF8.GetString(r.ReadBytes(len)));
                int bin=r.ReadInt32();
                Check(r.ReadInt32()==0x004e4942 && (int)G["buffers"][0]["byteLength"]<=bin,"binary chunk");
                start=(int)r.BaseStream.Position;
                end=checked(start+bin);
                Check(end==Bytes.Length && (string)G["asset"]["version"]=="2.0","GLB length");
            }
            Names=G["nodes"].Select(n=>(string)n["name"]).ToArray();
            if(damagePack)
            {
                Check(wreck && Names.Distinct().Count()==Names.Length && G["materials"]!=null &&
                    G["nodes"].All(x=>x["mesh"]!=null && x["matrix"]==null && x["translation"]==null &&
                    x["rotation"]==null && x["scale"]==null),"damage layout");
                return;
            }
            if(wreck)
            {
                Check(Names.Length==6 && G["materials"].Count()==4 && G["images"].Count()==12,"Scheme B layout");
                return;
            }
            Check(Names.Length==Names.Distinct().Count() && G["skins"][0]["joints"].Count()==M.Zones.Count &&
                Names.Length==536 && G["materials"].Count()==17 && G["meshes"].Count()==17 &&
                new HashSet<string>(G["skins"][0]["joints"].Select(i=>Names[(int)i])).SetEquals(M.Zones.Keys) &&
                new[]{"hardpoints","sockets"}.All(k=>((JObject)M.Data[k]).Properties().All(p=>Names.Contains(p.Name))),"scene layout");
            foreach (var clip in G["animations"])
            {
                int id=M.Clips[(string)clip["name"]];
                var list=new List<K99BAnimator.Channel>();
                foreach (var c in clip["channels"])
                    list.Add(new K99BAnimator.Channel(this,c["target"],clip["samplers"][(int)c["sampler"]]));
                Check(list.All(c=>M.Zones.ContainsKey(c.Name)) && list.Max(c=>c.LastFrame)==(int)M.Data["clips"][(string)clip["name"]][1],
                    "bone or duration "+id);
                Tracks.Add(id,list);
            }
            Check(Tracks.Count==M.Clips.Count,"clip count");
            foreach(string bone in new[]{"DEF_Breech_Act_Mid","DEF_Breech_Block"})
                Check(Tracks[4].Count(c=>c.Name==bone && c.Path=="translation")==1,"reload channel "+bone);
        }

        byte[][] images;
        Matrix4x4[] bind;
        internal Geometry[] geometry;
        Geometry stage;
        int[] slots;
        readonly Dictionary<Round,Geometry> rounds=new Dictionary<Round,Geometry>();
        readonly Dictionary<Round,int[]> roundSlots=new Dictionary<Round,int[]>();

        byte[] ImageBytes(JToken img)
        {
            var v=G["bufferViews"][(int)img["bufferView"]];
            var bytes=new byte[(int)v["byteLength"]];
            System.Buffer.BlockCopy(Bytes,View(v),bytes,0,bytes.Length);
            return bytes;
        }

        internal static K99BGlbLoader Parse(string folder)
        {
            var loader=new K99BGlbLoader(folder);
            loader.Prepare();
            return loader;
        }

        void Prepare()
        {
            var ibm=Read((int)G["skins"][0]["inverseBindMatrices"]);
            bind=new Matrix4x4[ibm.Count];
            Check(bind.Length==M.Zones.Count,"bind count");
            for(int i=0;i<bind.Length;i++) for(int k=0;k<16;k++) bind[i][k]=ibm.F(i,k);
            geometry=G["meshes"].Select(Decode).ToArray();
            foreach(var n in G["nodes"].Where(x=>x["mesh"]!=null))
            {
                var d=geometry[(int)n["mesh"]];
                string name=(string)n["name"];
                if(name=="SK_K99B_Lance_Assembly")
                    stage=ExtractBone(d,"DEF_Barbette_Stage1",false,out slots);
                if(name.EndsWith("Autoloader"))
                    foreach(Round kind in Enum.GetValues(typeof(Round)))
                    {
                        int[] indices;
                        var shell=Extract(d,kind,out indices);
                        if(shell==null) indices=null;
                        rounds.Add(kind,shell??TurnedShell(kind));
                        roundSlots.Add(kind,indices);
                    }
            }
            Check(stage!=null && rounds.Count==3,"lift and shells");
            images=G["images"].Select(ImageBytes).ToArray();
            Bytes=null;
        }

        // Only accessed by the Unity upload thread. Match float arithmetic before rounding.
        static readonly byte[] red=new byte[256],alpha=new byte[256];
        internal static void SetFactors(float metal,float rough)
        {
            for(int i=0;i<256;i++)
            {
                red[i]=(byte)Math.Round(i*metal);
                alpha[i]=(byte)Math.Round(255-i*rough);
            }
        }
        internal static Color32 Swizzle(byte g,byte b) {return new Color32(red[b],0,0,alpha[g]);}
        internal static Color32 MetallicGloss(Color32 pixel,float metal,float rough)
        {
            return new Color32((byte)Math.Round(pixel.b*metal),0,0,(byte)Math.Round(255-pixel.g*rough));
        }
        internal static void SwizzleMask(Texture2D texture)
        {
            // Color32 provides four consecutive bytes. ARGB PNGs store G and B at offsets 2 and 3.
            int count=texture.width*texture.height;
            var pixels=texture.GetRawTextureData<Color32>();
            if(texture.format==TextureFormat.ARGB32)
            {
                for(int i=0;i<count;i++)
                {
                    var p=pixels[i];
                    pixels[i]=new Color32(alpha[p.b],red[p.a],0,0);
                }
            }
            else for(int i=0;i<count;i++)
            {
                var p=pixels[i];
                pixels[i]=Swizzle(p.g,p.b);
            }
        }

        Texture2D Texture(JToken slot,bool linear,bool mask=false,float metal=1,float rough=1)
        {
            int i=(int)G["textures"][(int)slot["index"]]["source"];
            Texture2D t;
            var key=Tuple.Create(i,linear,mask,metal,rough);
            if(textures.TryGetValue(key,out t)) return t;
            var img=G["images"][i];
            t=new Texture2D(2,2,TextureFormat.RGBA32,true,linear);
            Assets.Add(t);
            t.name=(string)img["name"];
            Check(ImageConversion.LoadImage(t,images==null?ImageBytes(img):images[i],false) &&
                (damagePack || (t.width==2048 && t.height==2048)),t.name);
            if(mask)
            {
                SetFactors(metal,rough);
                int count=t.width*t.height;
                if(t.format==TextureFormat.RGBA32 || t.format==TextureFormat.ARGB32)
                    SwizzleMask(t);
                else
                {
                    Check(t.format==TextureFormat.RGB24,"mask format "+t.format);
                    var rgb=t.GetRawTextureData<byte>();
                    var rgba=new Texture2D(t.width,t.height,TextureFormat.RGBA32,true,linear){name=t.name};
                    Assets.Add(rgba);
                    var pixels=rgba.GetRawTextureData<Color32>();
                    for(int j=0;j<count;j++) pixels[j]=Swizzle(rgb[j*3+1],rgb[j*3+2]);
                    Assets.Remove(t);
                    UnityEngine.Object.Destroy(t);
                    t=rgba;
                }
            }
            t.anisoLevel=4;
            t.Apply(true,true);
            textures.Add(key,t);
            return t;
        }

        Material MaterialFor(JToken spec,Shader shader)
        {
            var m=new Material(shader) {name=(string)spec["name"]};
            Assets.Add(m);
            var p=spec["pbrMetallicRoughness"]??new JObject();
            var c=p["baseColorFactor"];
            if(c!=null) m.SetColor("_BaseColor",new Color((float)c[0],(float)c[1],(float)c[2],(float)c[3]));
            if(p["baseColorTexture"]!=null) m.SetTexture("_BaseMap",Texture(p["baseColorTexture"],false));
            if(spec["normalTexture"]!=null)
            {
                m.SetTexture("_BumpMap",Texture(spec["normalTexture"],true));
                m.SetFloat("_BumpScale",(float?)spec["normalTexture"]["scale"]??1);
                m.EnableKeyword("_NORMALMAP");
            }
            m.SetFloat("_Metallic",(float?)p["metallicFactor"]??1);
            m.SetFloat("_Smoothness",1-((float?)p["roughnessFactor"]??1));
            if(p["metallicRoughnessTexture"]!=null)
            {
                m.SetTexture("_MetallicGlossMap",Texture(p["metallicRoughnessTexture"],true,true,
                    (float?)p["metallicFactor"]??1,(float?)p["roughnessFactor"]??1));
                m.SetFloat("_Smoothness",1);
                m.SetFloat("_Metallic",1);
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            m.SetColor("_EmissionColor",Color.black);
            if((!damagePack && m.name=="M_K99B_Wreck_Embers") || m.name.EndsWith("RadiatorCore") || m.name.EndsWith("LockGlow")) m.EnableKeyword("_EMISSION");
            if((bool?)spec["doubleSided"]==true) m.SetFloat("_Cull",0);
            if((string)spec["alphaMode"]=="MASK" || m.name=="M_K99B_VLS_Stencil")
            {
                m.SetFloat("_AlphaClip",1); m.SetFloat("_Cutoff",.5f); m.EnableKeyword("_ALPHATEST_ON");
                m.SetOverrideTag("RenderType","TransparentCutout"); m.renderQueue=2450;
            }
            return m;
        }

        internal sealed class Geometry
        {
            internal readonly List<Vector3> Positions=new List<Vector3>(), Normals=new List<Vector3>();
            internal readonly List<Vector2> UV=new List<Vector2>();
            internal readonly List<Vector4> Tangents=new List<Vector4>();
            internal readonly List<BoneWeight> Weights=new List<BoneWeight>();
            internal readonly List<int[]> Faces=new List<int[]>();
        }
        internal Geometry Decode(JToken mesh)
        {
            var d=new Geometry();
            string[] joints=M==null?null:G["skins"][0]["joints"].Select(x=>Names[(int)x]).ToArray();
            foreach(var p in mesh["primitives"])
            {
                var a=p["attributes"];
                var pos=Read((int)a["POSITION"]); var norm=Read((int)a["NORMAL"]);
                var uv=Read((int)a["TEXCOORD_0"]); var tan=damagePack && a["TANGENT"]==null?default(Buffer):Read((int)a["TANGENT"]);
                var j=M==null?default(Buffer):Read((int)a["JOINTS_0"]);
                var w=M==null?default(Buffer):Read((int)a["WEIGHTS_0"]);
                var idx=Read((int)p["indices"]);
                Check(idx.Count%3==0 && ((int?)p["mode"]??4)==4 && norm.Count==pos.Count && uv.Count==pos.Count && ((damagePack && a["TANGENT"]==null) || tan.Count==pos.Count) &&
                    (M==null || j.Count==pos.Count && w.Count==pos.Count),"triangle streams");
                int first=d.Positions.Count;
                // Both bow panels need U reflected. Reverse the tangent and its handedness together.
                bool number=(string)G["materials"][(int)p["material"]]["name"]=="M_K99B_Stencilled_99";
                // This export already has bow +Z, starboard +X and up +Y. Its
                // cross(edge1,edge2) matches NORMAL. Reflecting Z or reversing
                // indices here would invert the manifest. Flip UV origin and tangent parity together.
                for(int i=0;i<pos.Count;i++)
                {
                    int a0=M==null?0:j.I(i), a1=M==null?0:j.I(i,1);
                    float w0=M==null?0:w.F(i),w1=M==null?0:w.F(i,1);
                    // The exporter bakes lift_ext into exactly two joints on the telescoping struts.
                    if(M!=null && (a0>=joints.Length || a1>=joints.Length || Math.Abs(w0+w1-1)>.00001f || w.F(i,2)!=0 || w.F(i,3)!=0 ||
                       (w1!=0 && !((joints[a0]=="DEF_Root" && joints[a1].StartsWith("DEF_DroneLift_")) ||
                          (joints[a1]=="DEF_Root" && joints[a0].StartsWith("DEF_DroneLift_"))))))
                        throw new InvalidDataException("Unexpected weights "+mesh["name"]);
                    d.Positions.Add(pos.V(i)); d.Normals.Add(norm.V(i));
                    d.UV.Add(new Vector2(number?1f-uv.F(i):uv.F(i),1-uv.F(i,1)));
                    if(tan.Count==0) continue;
                    var tangent=new Vector4(tan.F(i),tan.F(i,1),tan.F(i,2),-tan.F(i,3));
                    d.Tangents.Add(number?-tangent:tangent);
                    if(M!=null) d.Weights.Add(new BoneWeight {boneIndex0=a0,weight0=w0,boneIndex1=a1,weight1=w1});
                }
                int[] indices=new int[idx.Count];
                for(int i=0;i<indices.Length;i++)
                {
                    int index=idx.I(i);
                    Check(index>=0 && index<pos.Count,"index");
                    indices[i]=first+index;
                }
                d.Faces.Add(indices);
            }
            if(M==null) return d;
            var info=M.Data["meshes"][(string)mesh["name"]];
            Check(d.Faces.Sum(t=>t.Length)==3*(int)info["triangles"],"triangle count");
            var bounds=new Bounds(d.Positions[0],Vector3.zero);
            foreach(var v in d.Positions) bounds.Encapsulate(v);
            var expected=new Bounds(K99BManifest.FromArt(info["bounds"][0]),Vector3.zero);
            expected.Encapsulate(K99BManifest.FromArt(info["bounds"][1]));
            Check((bounds.min-expected.min).magnitude<.001f && (bounds.max-expected.max).magnitude<.001f,"bounds "+mesh["name"]);
            return d;
        }

        internal sealed class Prototype
        {
            internal Mesh Mesh;
            internal Material[] Materials;
        }
        static readonly Dictionary<Round,Prototype> shells=new Dictionary<Round,Prototype>();
        static Prototype interceptor;
        internal static Prototype AttachInterceptorDrone(GameObject target)
        {
            if(!Ready) {Begin();Advance(true);}
            return Attach(target,interceptor);
        }
        internal static Prototype AttachShell(GameObject flight,Round kind)
        {
            if(!Ready) {Begin();Advance(true);}
            return Attach(flight,shells[kind]);
        }
        static Prototype Attach(GameObject flight,Prototype p)
        {
            flight.AddComponent<MeshFilter>().sharedMesh=p.Mesh;
            flight.AddComponent<MeshRenderer>().sharedMaterials=p.Materials;
            users++; // A shell can outlive the firing ship.
            return p;
        }
        internal static void ReleaseShell() {users--;}
        internal static void ReleaseInterceptorDrone() {users--;}

        // Sample the wings and optic once on the inactive template. Leave the
        // fuselage in Rev15 bind space (+Z forward, +Y up), excluding the lift.
        void BuildDrone(Geometry skin, SkinnedMeshRenderer renderer)
        {
            var bones=renderer.bones;
            var craft=bones.Single(t=>t.name=="DEF_InterceptorDrone_L");
            var parts=bones.Where(t=>t.IsChildOf(craft) && t!=craft).ToDictionary(t=>t.name);
            foreach(var channel in Tracks[6])
                if(parts.ContainsKey(channel.Name)) channel.Apply(parts[channel.Name],112);
            var rotations=new Dictionary<int,Matrix4x4>();
            for(int i=0;i<bones.Length;i++)
                if(bones[i]==craft || parts.ContainsKey(bones[i].name))
                    rotations.Add(i,renderer.transform.worldToLocalMatrix*bones[i].localToWorldMatrix*bind[i]);
            int[] materialSlots;
            var drone=ExtractRigid(skin,rotations.ContainsKey,out materialSlots);
            Check(drone!=null && drone.Positions.Count>50,"interceptor geometry");
            var bounds=new Bounds();
            for(int i=0;i<drone.Positions.Count;i++)
            {
                var m=rotations[drone.Weights[i].boneIndex0];
                var v=m.MultiplyPoint3x4(drone.Positions[i]);
                drone.Positions[i]=v;
                if(i==0) bounds=new Bounds(v,Vector3.zero); else bounds.Encapsulate(v);
                drone.Normals[i]=m.MultiplyVector(drone.Normals[i]).normalized;
                var t=drone.Tangents[i];
                Vector3 axis=m.MultiplyVector(t).normalized;
                drone.Tangents[i]=new Vector4(axis.x,axis.y,axis.z,t.w);
            }
            foreach(var channel in Tracks[6])
                if(parts.ContainsKey(channel.Name)) channel.Apply(parts[channel.Name],1);
            Check(Math.Abs(bounds.size.z-6.2f)<.1f && bounds.size.x>1 && bounds.size.y>0,"interceptor bounds");
            for(int i=0;i<drone.Positions.Count;i++) drone.Positions[i]-=bounds.center;
            var materials=renderer.sharedMaterials;
            interceptor=new Prototype {Mesh=SharedMesh(craft.name,drone),Materials=materialSlots.Select(i=>materials[i]).ToArray()};
        }

        // Rev 15 is rigid here. One joint spans multiple materials within one skin.
        // Bind space already points nose-first along +Z. Recenter, preserving UVs and tangent parity.
        internal Geometry Extract(Geometry skin,Round kind,out int[] slots)
        {
            return ExtractBone(skin,K99BAnimator.ShellName(kind),true,out slots);
        }
        internal Geometry ExtractBone(Geometry skin,string bone,bool recenter,out int[] slots)
        {
            int joint=Array.IndexOf(G["skins"][0]["joints"].Select(x=>Names[(int)x]).ToArray(),bone);
            var d=ExtractRigid(skin,id=>id==joint,out slots);
            if(d==null || !recenter) return d;
            var bounds=new Bounds(d.Positions[0],Vector3.zero);
            foreach(var v in d.Positions) bounds.Encapsulate(v);
            if(!(Math.Abs(bounds.size.z-3.4f)<.01f && bounds.size.x>.5f && bounds.size.y>.5f &&
                bounds.size.x<.7f && bounds.size.y<.7f && d.Normals.All(v=>Math.Abs(v.sqrMagnitude-1)<.01f))) return null;
            for(int i=0;i<d.Positions.Count;i++) d.Positions[i]-=bounds.center;
            return d;
        }
        static Geometry ExtractRigid(Geometry skin,Predicate<int> take,out int[] slots)
        {
            var d=new Geometry();
            var used=new List<int>();
            var map=new Dictionary<int,int>();
            for(int k=0;k<skin.Faces.Count;k++)
            {
                var src=skin.Faces[k];
                var indices=new List<int>();
                for(int i=0;i<src.Length;i+=3)
                {
                    if(!take(skin.Weights[src[i]].boneIndex0) || !take(skin.Weights[src[i+1]].boneIndex0) ||
                        !take(skin.Weights[src[i+2]].boneIndex0)) continue;
                    for(int j=i;j<i+3;j++)
                    {
                        int old=src[j],index;
                        if(!map.TryGetValue(old,out index))
                        {
                            map.Add(old,index=d.Positions.Count);
                            d.Positions.Add(skin.Positions[old]);
                            d.Normals.Add(skin.Normals[old]);
                            d.Weights.Add(skin.Weights[old]);
                            d.UV.Add(skin.UV[old]);
                            d.Tangents.Add(skin.Tangents[old]);
                        }
                        indices.Add(index);
                    }
                }
                if(indices.Count>0) {used.Add(k);d.Faces.Add(indices.ToArray());}
            }
            slots=used.ToArray();
            return d.Positions.Count==0 ? null : d;
        }
        internal static Geometry TurnedShell(Round kind)
        {
            var d=new Geometry();
            float[] z={-1.7f,-1.68f,-1.64f,-1.59f,-1.54f,-1.51f,-1.42f,-1.39f,-.9f,-.88f,-.78f,-.76f,.48f,.5f,.59f,.61f,.92f,1.21f,1.49f,1.67f,1.7f};
            float[] r={.001f,.26f,.3f,.3f,.27f,.29f,.29f,.27f,.27f,.28f,.28f,.27f,.27f,.28f,.28f,.27f,.25f,.21f,.14f,.045f,.001f};
            var faces=new[]{new List<int>(),new List<int>(),new List<int>()};
            const int sides=48;
            for(int i=0;i<z.Length;i++) for(int j=0;j<=sides;j++)
            {
                float angle=j*2*Mathf.PI/sides,x=Mathf.Cos(angle),y=Mathf.Sin(angle);
                float radius=i>=16 && kind==Round.AP?r[i]*.8f:r[i];
                int v=d.Positions.Count;
                d.Positions.Add(new Vector3(x*radius,y*radius,z[i]));
                d.UV.Add(new Vector2((float)j/sides,(z[i]+1.7f)/3.4f));
                if(i==0 || j==0) continue;
                int h=v-sides-1;
                faces[i==10 || i==14?2:i<8 || i>=16?1:0].AddRange(new[]{h-1,h,v,v,v-1,h-1});
            }
            foreach(var f in faces) d.Faces.Add(f.ToArray());
            return d;
        }
        IEnumerable<bool> BuildShells(Material[] materials,Material[] palette)
        {
            foreach(Round kind in Enum.GetValues(typeof(Round)))
            {
                var slots=roundSlots[kind];
                var d=rounds[kind];
                Material[] chosen;
                if(slots==null)
                {
                    UndertowPlugin.Log.LogWarning("K99B procedural shell "+kind);
                    
                    string accent=kind==Round.NUC?"Tactical_Crimson":kind==Round.AP?"Ochre":"Ceramic";
                    chosen=new[]{"Armor_Heavy","Rail_Alloy",accent}.Select(n=>palette.First(m=>m.name.EndsWith(n))).ToArray();
                }
                else chosen=slots.Select(i=>materials[i]).ToArray();
                var mesh=new Mesh{name=K99BAnimator.ShellName(kind)};
                Assets.Add(mesh);
                mesh.SetVertices(d.Positions);mesh.SetUVs(0,d.UV);mesh.subMeshCount=d.Faces.Count;
                for(int k=0;k<d.Faces.Count;k++) mesh.SetTriangles(d.Faces[k],k,false);
                if(d.Normals.Count==0) {mesh.RecalculateNormals();mesh.RecalculateTangents();}
                else {mesh.SetNormals(d.Normals);mesh.SetTangents(d.Tangents);}
                mesh.RecalculateBounds();
                Check(mesh.triangles.Length>0 && mesh.bounds.size.z>3.39f && mesh.normals.All(n=>n.sqrMagnitude>.99f),mesh.name);
                shells.Add(kind,new Prototype{Mesh=mesh,Materials=chosen});
                yield return false;
            }
        }

        // Share the immutable geometry, textures and curve tables across instances.
        static GameObject template;
        static K99BAnimator source;
        static List<UnityEngine.Object> shared;
        static int users;
        static readonly Dictionary<string,Material> exterior=new Dictionary<string,Material>(StringComparer.Ordinal);
        static System.Threading.Tasks.Task<K99BGlbLoader> pending;
        static IEnumerator<bool> upload;
        static System.Diagnostics.Stopwatch timer;
        internal static bool Ready {get{return source!=null;}}
        internal static void Begin()
        {
            if(Ready || pending!=null || upload!=null) return;
            timer=System.Diagnostics.Stopwatch.StartNew();
            string folder=K99BManifest.Folder;
            pending=System.Threading.Tasks.Task.Run(()=>Parse(folder));
        }
        internal static void Tick()
        {
            if(upload==null && (pending==null || !pending.IsCompleted)) return;
            try {Advance(false);}
            catch(Exception e) {UndertowPlugin.Log.LogError(e);}
        }
        static void Advance(bool finish)
        {
            try
            {
                var frame=System.Diagnostics.Stopwatch.StartNew();
                if(upload==null)
                {
                    var loader=pending.GetAwaiter().GetResult();
                    pending=null;
                    shared=loader.Assets;
                    template=new GameObject("K99B source");
                    template.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(template);
                    upload=loader.Build(template.transform,0).GetEnumerator();
                }
                int steps=0;
                while(upload.MoveNext())
                    if(!finish && (upload.Current || ++steps>=2 || frame.ElapsedMilliseconds>=6)) return;
                upload.Dispose();
                upload=null;
                shared.AddRange(source.Lights.Values);
                UndertowPlugin.Log.LogInfo("K99B prewarm ms="+timer.Elapsed.TotalMilliseconds);
            }
            catch {Clear();throw;}
        }
        internal static K99BAnimator Acquire(Transform parent,int layer)
        {
            if(!Ready) {Begin();Advance(true);}
            var copy=UnityEngine.Object.Instantiate(template,parent,false);
            var nodes=copy.GetComponentsInChildren<Transform>(true).Where(t=>t!=copy.transform).ToDictionary(t=>t.name);
            foreach(var node in nodes.Values) node.gameObject.layer=layer;
            var rig=new K99BAnimator(source.Manifest,nodes,source.Clips);
            users++;
            copy.SetActive(true);
            return rig;
        }
        internal static void Clear()
        {
            pending=null;
            if(upload!=null) upload.Dispose();
            upload=null; wreckTemplate=null;
            if(shared==null) return;
            UnityEngine.Object.Destroy(template);
            foreach(var asset in shared) UnityEngine.Object.Destroy(asset);
            exterior.Clear();
            shells.Clear();
            interceptor=null;
            shared=null;source=null;template=null;
        }
        internal static void Release(K99BAnimator rig)
        {
            foreach(var mat in rig.Lights.Values) UnityEngine.Object.Destroy(mat);
            users--;
        }
        Mesh SharedMesh(string name,Geometry d)
        {
            var mesh=new Mesh{name=name,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            Assets.Add(mesh);
            mesh.SetVertices(d.Positions);mesh.SetNormals(d.Normals);mesh.SetUVs(0,d.UV);if(d.Tangents.Count==d.Positions.Count) mesh.SetTangents(d.Tangents);
            mesh.subMeshCount=d.Faces.Count;
            for(int i=0;i<d.Faces.Count;i++) mesh.SetTriangles(d.Faces[i],i,false);
            if(d.Tangents.Count!=d.Positions.Count)mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
        // Static damage packs use the same +Z convention, UV parity and native shader as Rev15.
        internal sealed class DamagePack : IDisposable
        {
            static readonly Dictionary<string,DamagePack> cache=new Dictionary<string,DamagePack>();
            readonly Dictionary<string,Prototype> meshes=new Dictionary<string,Prototype>();
            readonly List<UnityEngine.Object> assets;
            readonly string name;
            int refs;
            bool borrowed;
            // A cached pack holds one reference to the Rev15 pool, regardless of
            // how many wrecks share it. Borrowed assets never enter loader.Assets.
            Material Resolve(K99BGlbLoader loader,JToken spec,Shader shader)
            {
                Material m;
                var key=(string)spec["name"];
                if(key!=null && exterior.TryGetValue(key,out m)){
                    if(!borrowed){users++;borrowed=true;}
                    return m;
                }
                return loader.MaterialFor(spec,shader);
            }
            void Free()
            {
                foreach(var asset in assets) UnityEngine.Object.Destroy(asset);
                if(borrowed) users--;
            }
            DamagePack(string file)
            {
                name=file;
                var loader=new K99BGlbLoader(Path.GetDirectoryName(file),true,Path.GetFileName(file));
                assets=loader.Assets;
                try {
                    var lit=Shader.Find("Universal Render Pipeline/Lit");
                    Check(lit && lit.isSupported,"damage shader");
                    var materials=loader.G["materials"].Select(x=>Resolve(loader,x,lit)).ToArray();
                    foreach(var node in loader.G["nodes"]){
                        string key=(string)node["name"];
                        var src=loader.G["meshes"][(int)node["mesh"]];
                        meshes.Add(key,new Prototype{Mesh=loader.SharedMesh(key,loader.Decode(src)),
                            Materials=src["primitives"].Select(p=>materials[(int)p["material"]]).ToArray()});
                    }
                } catch {Free();throw;}
            }
            internal static DamagePack Open(string file)
            {
                string next=file.Replace("_v057.glb","_v058.glb");
                if(next!=file && File.Exists(next)) file=next;
                DamagePack pack;
                if(!cache.TryGetValue(file,out pack)) cache.Add(file,pack=new DamagePack(file));
                pack.refs++;
                return pack;
            }
            internal GameObject Place(string key,Transform parent,int layer)
            {
                var proto=meshes[key];
                var go=new GameObject("UT57_"+key){layer=layer};
                go.SetActive(false);
                go.transform.SetParent(parent,false);
                go.AddComponent<MeshFilter>().sharedMesh=proto.Mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials=proto.Materials;
                Content.Pack035.BindFog(go);
                return go;
            }
            public void Dispose()
            {
                if(--refs!=0) return;
                cache.Remove(name);
                Free();
            }
        }

        static Dictionary<string,Transform> wreckTemplate;
        internal static bool WreckLoaded {get{return wreckTemplate!=null;}}
        internal static void EnsureWreck(K99BAnimator rig)
        {
            if(rig.Nodes.ContainsKey("Wreck_Railgun_Lance")) return;
            if(wreckTemplate==null)
            {
                var clock=System.Diagnostics.Stopwatch.StartNew();
                var loader=new K99BGlbLoader(K99BManifest.Folder,true);
                var root=new GameObject("Wreck source");
                root.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(root);
                var nodes=new Dictionary<string,Transform>{{"DEF_Gantry_Lift",root.transform},{"DEF_Gun_Cradle",root.transform}};
                try
                {
                    loader.AttachWreck(nodes,Shader.Find("Universal Render Pipeline/Lit"),0);
                    shared.Add(root);
                    shared.AddRange(loader.Assets);
                    wreckTemplate=nodes;
                    UndertowPlugin.Log.LogInfo("K99B lazy wreck ms="+clock.Elapsed.TotalMilliseconds);
                }
                catch
                {
                    UnityEngine.Object.Destroy(root);
                    foreach(var asset in loader.Assets) UnityEngine.Object.Destroy(asset);
                    throw;
                }
            }
            foreach(string name in new[]{"Wreck_Barbette_Gantry","Wreck_Railgun_Lance"})
            {
                var parent=rig[name=="Wreck_Barbette_Gantry"?"DEF_Gantry_Lift":"DEF_Gun_Cradle"];
                var copy=UnityEngine.Object.Instantiate(wreckTemplate[name],parent,false);
                copy.name=name;
                foreach(var child in copy.GetComponentsInChildren<Transform>(true))
                {
                    child.gameObject.layer=parent.gameObject.layer;
                    rig.Nodes.Add(child.name,child);
                }
            }
        }
        void AttachWreck(Dictionary<string,Transform> nodes,Shader shader,int layer)
        {
            var mats=G["materials"].Select(x=>MaterialFor(x,shader)).ToArray();
            foreach(var n in G["nodes"].OrderByDescending(x=>x["mesh"]!=null))
            {
                string name=(string)n["name"];
                var go=new GameObject(name){layer=layer};
                nodes.Add(name,go.transform);
                if(n["mesh"]==null)
                {
                    go.transform.SetParent(nodes["Wreck_Railgun_Lance"],false);
                    go.transform.localPosition=K99BManifest.XYZ(n["translation"]);
                    continue;
                }
                go.transform.SetParent(nodes[name=="Wreck_Barbette_Gantry"?"DEF_Gantry_Lift":"DEF_Gun_Cradle"],false);
                go.transform.localRotation=Quaternion.Euler(90,0,0);
                var src=G["meshes"][(int)n["mesh"]];
                go.AddComponent<MeshFilter>().sharedMesh=SharedMesh(name,Decode(src));
                go.AddComponent<MeshRenderer>().sharedMaterials=src["primitives"].Select(p=>mats[(int)p["material"]]).ToArray();
                go.SetActive(false);
            }
        }
        IEnumerable<bool> Build(Transform parent,int layer)
        {
            var t=Names.Select(name=>new GameObject(name){layer=layer}.transform).ToArray();
            for(int i=0;i<t.Length;i++)
            {
                var n=G["nodes"][i];
                t[i].SetParent(parent,false);
                if(n["translation"]!=null) t[i].localPosition=K99BManifest.XYZ(n["translation"]);
                if(n["scale"]!=null) t[i].localScale=K99BManifest.XYZ(n["scale"]);
                var q=n["rotation"];
                if(q!=null) t[i].localRotation=new Quaternion((float)q[0],(float)q[1],(float)q[2],(float)q[3]);
            }
            for(int i=0;i<t.Length;i++)
                if(G["nodes"][i]["children"]!=null)
                    foreach(int child in G["nodes"][i]["children"]) t[child].SetParent(t[i],false);
            var named=t.ToDictionary(x=>x.name);
            foreach(string key in new[]{"hardpoints","sockets","bones"})
                foreach(var p in ((JObject)M.Data[key]).Properties())
                {
                    var node=named[p.Name];
                    string bone=(string)(p.Value["parent_bone"]??p.Value["parent"]);
                    var xyz=K99BManifest.FromArt(p.Value["bind_pos"]??p.Value["pivot"]);
                    Check((bone==null || node.parent.name==bone) &&
                        (parent.InverseTransformPoint(node.position)-xyz).magnitude<.02f,"bind "+p.Name+" "+node.parent.name);
                }
            var skin=G["skins"][0];
            var joints=skin["joints"].Select(i=>t[(int)i]).ToArray();
            yield return true;
            foreach(var spec in G["materials"])
            {
                var p=spec["pbrMetallicRoughness"]??new JObject();
                if(p["baseColorTexture"]!=null) {Texture(p["baseColorTexture"],false);yield return true;}
                if(spec["normalTexture"]!=null) {Texture(spec["normalTexture"],true);yield return true;}
                if(p["metallicRoughnessTexture"]!=null)
                {
                    Texture(p["metallicRoughnessTexture"],true,true,(float?)p["metallicFactor"]??1,(float?)p["roughnessFactor"]??1);
                    yield return true;
                }
            }
            images=null;
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            Check(shader!=null,"URP/Lit");
            var mats=G["materials"].Select(x=>MaterialFor(x,shader)).ToArray();
            foreach(var m in mats) exterior.Add(m.name,m);
            var anim=M.Data["animated_bounds"];
            var box=new Bounds();
            box.SetMinMax(K99BManifest.XYZ(anim["unity_min"]),K99BManifest.XYZ(anim["unity_max"]));
            foreach(var n in G["nodes"].Where(x=>x["mesh"]!=null))
            {
                var src=G["meshes"][(int)n["mesh"]];
                var d=geometry[(int)n["mesh"]];
                var mesh=SharedMesh((string)src["name"],d);
                mesh.bindposes=bind;mesh.boneWeights=d.Weights.ToArray();
                var r=named[(string)n["name"]].gameObject.AddComponent<SkinnedMeshRenderer>();
                r.sharedMesh=mesh; r.rootBone=named[(string)M.Data["armature"]]; r.bones=joints;
                r.sharedMaterials=src["primitives"].Select(p=>mats[(int)p["material"]]).ToArray();
                if(r.name=="SK_K99B_Lance_Assembly")
                {
                    yield return false;
                    var go=new GameObject("SK_K99B_Barbette_Stage1_Only"){layer=layer};
                    go.transform.SetParent(r.transform.parent,false);
                    go.transform.localPosition=r.transform.localPosition;go.transform.localRotation=r.transform.localRotation;
                    go.transform.localScale=r.transform.localScale;
                    var sm=SharedMesh(go.name,stage);
                    sm.bindposes=bind;sm.boneWeights=stage.Weights.ToArray();
                    var lift=go.AddComponent<SkinnedMeshRenderer>();
                    lift.sharedMesh=sm;lift.rootBone=r.rootBone;lift.bones=joints;
                    lift.sharedMaterials=slots.Select(i=>r.sharedMaterials[i]).ToArray();
                    lift.localBounds=box;lift.updateWhenOffscreen=true;
                    named.Add(go.name,go.transform);go.SetActive(false);
                }
                if(r.name=="SK_K99B_DroneCatapult") BuildDrone(d,r);
                if(r.name.EndsWith("Autoloader")) foreach(var step in BuildShells(r.sharedMaterials,mats)) yield return step;
                r.localBounds=box; r.quality=SkinQuality.Bone2; r.updateWhenOffscreen=true;
                yield return false;
            }
            Check(shells.Count==3,"flight prototypes");
            source=new K99BAnimator(M,named,Tracks);
        }
    }
}
