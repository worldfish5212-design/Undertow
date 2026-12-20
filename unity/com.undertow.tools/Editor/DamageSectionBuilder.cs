using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using Undertow.Visuals;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Undertow.Tools
{
    public static class DamageSectionBuilder
    {
        const string Root="Assets/Blueprinter/Mods/Undertow";
        static readonly string[] Submarines={"Murmur","Scylla","Warden","Maelstrom"};
        [Serializable] class Plan {public Unit[] ships;}
        [Serializable] class Unit {public string id; public Site[] sections; public Group[] groups;}
        [Serializable] class Site {public string slug; public float[] center,visualCenter;}
        [Serializable] class Group {public bool open; public string renderer,axis; public string[] sections; public float[] cuts;}
        class Source {public MeshRenderer renderer;public int level;public bool seal;public SectionGeometry.Cell[] cells;}

        static string Arg(string key) {var a=Environment.GetCommandLineArgs();return a[Array.IndexOf(a,key)+1];}
        static string Folder(string path)
        {
            if(!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(Folder(Path.GetDirectoryName(path).Replace('\\','/')),Path.GetFileName(path));
            return path;
        }
        static Material EndMaterial(string art,string kind,string layer)
        {
            var dir=Folder(Root+"/DamageVisuals");
            string key="ut_fracture_"+kind+"_"+layer, tex=dir+"/"+key+".png", material=dir+"/"+key+".mat";
            File.Copy(Path.Combine(art,"breakup","out",kind+"_"+layer+".png"),tex,true);
            AssetDatabase.ImportAsset(tex,ImportAssetOptions.ForceSynchronousImport);
            var mat=AssetDatabase.LoadAssetAtPath<Material>(material);
            if(!mat) {mat=new Material(Shader.Find("Universal Render Pipeline/Lit"));AssetDatabase.CreateAsset(mat,material);}
            mat.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(tex));mat.SetColor("_BaseColor",Color.white);
            mat.SetFloat("_Metallic",0f);mat.SetFloat("_Smoothness",0.12f);
            mat.SetTextureScale("_BaseMap",kind=="aircraft"?Vector2.one*2.45f:Vector2.one);
            EditorUtility.SetDirty(mat);return mat;
        }
        static Vector3 Point(float[] v) {return new Vector3(v[0],v[1],v[2]);}
        static int Detail(string name) {return name.EndsWith("_LOD2")?2:name.EndsWith("_LOD1")?1:0;}
        static Bounds LocalBounds(Transform root,MeshCollider part)
        {
            var mesh=part.sharedMesh.bounds;var m=root.worldToLocalMatrix*part.transform.localToWorldMatrix;
            var b=new Bounds(m.MultiplyPoint3x4(mesh.center),Vector3.zero);
            for(int i=0;i<8;i++) b.Encapsulate(m.MultiplyPoint3x4(mesh.center+Vector3.Scale(mesh.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1))));
            return b;
        }
        static IEnumerable<Source> Sources(GameObject root,Unit unit,string kind)
        {
            if(kind=="surface")
            {
                var cells=SectionGeometry.Sites(unit.sections.Select(s=>s.slug).ToArray(),unit.sections.Select(s=>Point(s.visualCenter??s.center)).ToArray());
                var levels=root.GetComponentInChildren<LODGroup>(true).GetLODs();
                for(int i=0;i<levels.Length;i++) foreach(var r in levels[i].renderers.OfType<MeshRenderer>())
                    yield return new Source{level=i,renderer=r,cells=cells,seal=r.name.Contains("_hull")||r.name.Contains("_superstructure")||r.name.EndsWith("_ship")};
                yield break;
            }
            var filters=root.GetComponentsInChildren<MeshRenderer>(true);
            if(kind=="aircraft")
            {
                foreach(var g in unit.groups)
                {
                    var cells=SectionGeometry.Slabs(g.sections,g.cuts,g.axis=="x"?Vector3.right:Vector3.forward);
                    foreach(var r in filters.Where(r=>r.name==g.renderer||r.name==g.renderer+"_LOD1"||r.name==g.renderer+"_LOD2"))
                        yield return new Source{level=Detail(r.name),renderer=r,cells=cells,seal=!g.open};
                }
                yield break;
            }
            var colliders=root.GetComponentsInChildren<MeshCollider>(true);
            Func<string,Bounds> ext=name=>LocalBounds(root.transform,colliders.Single(c=>c.sharedMesh && (c.sharedMesh.name==name || c.sharedMesh.name.EndsWith(name,StringComparison.OrdinalIgnoreCase))));
            var mid=ext("Col_Mid");
            var cellsSub=SectionGeometry.Slabs(new[]{"stern","Root","bow"},new[]{(ext("Col_Stern").max.z+mid.min.z)/2f,(ext("Col_Bow").min.z+mid.max.z)/2f},Vector3.forward);
            foreach(var r in filters.Where(r=>r.name=="Hull"||r.name=="Hull_LOD1"||r.name=="Hull_LOD2"||r.name=="Marks_Hull"||r.name.StartsWith("Marks_Hull_LOD")||r.name.StartsWith("FlankArray_")))
                yield return new Source{level=Detail(r.name),renderer=r,cells=cellsSub,seal=r.name.StartsWith("Hull")};
        }
        static Transform Node(Transform parent,string name)
        {
            var child=parent.Find(name);
            if(!child){child=new GameObject(name).transform;child.SetParent(parent,false);}
            return child;
        }
        static Mesh SaveMesh(Mesh mesh,string path)
        {
            // Unity 6 mesh copies can inherit HideAndDontSave from the temporary source.
            // A section referenced by a saved prefab must survive the player build.
            mesh.hideFlags=HideFlags.None;
            var saved=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(!saved) {AssetDatabase.CreateAsset(mesh,path);return mesh;}
            EditorUtility.CopySerialized(mesh,saved);saved.hideFlags=HideFlags.None;
            Object.DestroyImmediate(mesh);EditorUtility.SetDirty(saved);return saved;
        }
        static MeshRenderer Attach(Transform where,string name,Mesh mesh,Material[] mats)
        {
            var obj=new GameObject(name);obj.transform.SetParent(where,false);obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterials=mats;return renderer;
        }
        static void Make(Unit unit,string kind,string dir,string sourcePath,Material[] end,SectionGeometry.Family family)
        {
            var original=AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if(!original)throw new InvalidDataException("Missing "+sourcePath);
            string id=unit.id.ToLowerInvariant();var folder=Folder(dir+"/SectionMeshes");
            var result=new GameObject(id+"_sections");
            var caps=new Dictionary<Transform,List<Mesh>>();
            try
            {
                var src=Sources(original,unit,kind).ToList();
                if(src.Count==0)throw new InvalidDataException("No damage visuals in "+id);
                int max=src.Max(e=>e.level);
                var srcIndex=0;
                foreach(var s in src)
                {
                    var r=s.renderer;var mesh=r.GetComponent<MeshFilter>().sharedMesh;
                    var pieces=SectionGeometry.Split(mesh,original.transform.worldToLocalMatrix*r.transform.localToWorldMatrix,s.cells,s.seal,family,id,s.level);
                    foreach(var entry in pieces)
                    {
                        string section=entry.Key;
                        var lvl=Node(Node(result.transform,"Section_"+section),"LOD"+s.level);
                        var piece=entry.Value;var name=section+"_"+s.level+"_"+srcIndex;
                        var outside=SaveMesh(piece.Outside.Bake(name,mesh.subMeshCount),folder+"/"+name+".asset");
                        Attach(Node(lvl,"Exterior"),r.name,outside,r.sharedMaterials);
                        foreach(var cap in piece.Caps)
                        {
                            var target=Node(lvl,"Cap_"+cap.Key);
                            if(!caps.ContainsKey(target)) caps[target]=new List<Mesh>();
                            caps[target].Add(cap.Value.Bake("cap",2));
                        }
                    }
                    srcIndex++;
                }
                foreach(var cap in caps)
                {
                    var t=cap.Key;
                    var combined=new Mesh{name=t.parent.parent.name+"_"+t.parent.name+"_"+t.name};
                    var layers=new Mesh[end.Length];
                    for(int slot=0;slot<layers.Length;slot++)
                    {
                        var list=cap.Value.Where(m=>m.GetIndexCount(slot)>0).Select(m=>new CombineInstance{mesh=m,subMeshIndex=slot}).ToArray();
                        layers[slot]=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
                        if(list.Length>0) layers[slot].CombineMeshes(list,true,false);
                    }
                    combined.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
                    combined.CombineMeshes(layers.Select(m=>new CombineInstance{mesh=m}).ToArray(),false,false);
                    foreach(var layer in layers) Object.DestroyImmediate(layer);
                    foreach(var m in cap.Value) Object.DestroyImmediate(m);
                    t.gameObject.AddComponent<MeshFilter>().sharedMesh=SaveMesh(combined,folder+"/"+combined.name+".asset");
                    t.gameObject.AddComponent<MeshRenderer>().sharedMaterials=end;
                }
                foreach(Transform s in result.transform)
                {
                    var levels=new LOD[max+1];
                    var group=s.gameObject.AddComponent<LODGroup>();
                    for(int i=0;i<=max;i++)
                    {
                        var level=Node(s,"LOD"+i);var rr=level.GetComponentsInChildren<Renderer>(true);
                        levels[i]=new LOD(i==max?0.0001f:(i==0?0.09f:0.027f),rr);
                    }
                    group.SetLODs(levels);group.RecalculateBounds();
                    // Every section transitions at whole-vehicle distances. Its transform remains on the original model origin.
                    group.localReferencePoint=Vector3.zero;
                    var sourceBounds=src[0].renderer.bounds;
                    foreach(var s0 in src.Where(e=>e.level==0)) sourceBounds.Encapsulate(s0.renderer.bounds);
                    group.size=Mathf.Max(sourceBounds.size.x,Mathf.Max(sourceBounds.size.y,sourceBounds.size.z));
                }
                var required=new HashSet<string>(src.SelectMany(s=>s.cells).Select(c=>c.Name));
                foreach(var slug in required) if(!result.transform.Find("Section_"+slug)) throw new InvalidDataException(id+": no exterior for section "+slug);
                var prefab=dir+"/"+id+"_sections.prefab";
                if(!PrefabUtility.SaveAsPrefabAsset(result,prefab)) throw new IOException("Cannot save "+prefab);
                Debug.Log("[Undertow] Section mesh "+id+": "+required.Count+" sections, "+caps.Count+" seam renderers");
            }
            finally {Object.DestroyImmediate(result);}
        }
        public static void Build()
        {
            string art=Arg("-utArt");
            var surface=JsonUtility.FromJson<Plan>(File.ReadAllText(Path.Combine(art,"surface","damage_sections.json")));
            var aircraft=JsonUtility.FromJson<Plan>(File.ReadAllText(Path.Combine(art,"damage","aircraft_sections.json")));
            string spec=File.ReadAllText(Path.Combine(art,"breakup","out","profiles.json"));
            foreach(string kind in new[]{"surface","submarine","aircraft"})
            {
                var family=SectionGeometry.ReadFamily(spec,kind);
                var materials=new[]{EndMaterial(art,kind,"inside"),EndMaterial(art,kind,"rim")};
                if(kind=="surface") foreach(var u in surface.ships) {string dir=Root+"/SurfaceVisuals/"+u.id;Make(u,kind,dir,dir+"/"+u.id+".prefab",materials,family);}
                if(kind=="submarine") foreach(string type in Submarines) {string dir=Root+"/"+type;Make(new Unit{id="ut_"+type.ToLowerInvariant()},kind,dir,dir+"/UT_"+type+".prefab",materials,family);}
                if(kind=="aircraft") foreach(var u in aircraft.ships) {string type=u.id=="ut_skua"?"Skua":"Angler";string dir=Root+"/"+type;Make(u,kind,dir,dir+"/UT_"+type+".prefab",materials,family);}
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[Undertow] BUILD STEP DONE: authored damage sections rebuilt");
        }
        public static void Verify()
        {
            var bundle=AssetBundle.LoadFromFile(Arg("-utPack"));
            if(!bundle) throw new InvalidDataException("Cannot open damage content pack");
            try
            {
                foreach(string id in new[]{"fathom","dynamos","murmur","scylla","warden","maelstrom","angler","skua"})
                {
                    bool surface=id=="fathom"||id=="dynamos", air=id=="angler"||id=="skua";
                    string key="ut_"+id;
                    string folder=surface?"surfacevisuals/"+key:id;
                    var prefab=bundle.LoadAsset<GameObject>("assets/blueprinter/mods/undertow/"+folder+"/"+key+"_sections.prefab");
                    if(!prefab) throw new InvalidDataException("Missing section prefab "+key);
                    var parts=prefab.GetComponentsInChildren<LODGroup>(true);
                    int expectedLevels=3;
                    if(air){
                        var aircraft=bundle.LoadAsset<GameObject>("assets/blueprinter/mods/undertow/"+folder+"/"+key+".prefab");
                        var parentLod=aircraft?aircraft.GetComponent<LODGroup>():null;
                        if(!parentLod || parentLod.lodCount<2 || parentLod.lodCount>3)
                            throw new InvalidDataException(key+" missing two- or three-stage aircraft render group");
                        expectedLevels=parentLod.lodCount;
                    }
                    int expected=surface?(id=="fathom"?16:19):(id=="skua"?11:3);
                    if(parts.Length!=expected) throw new InvalidDataException(key+" unexpected section count "+parts.Length);
                    int visible=0, caps=0;
                    foreach(var part in parts)
                    {
                        var levels=part.GetLODs();
                        if(levels.Length!=expectedLevels)
                            throw new InvalidDataException(key+"/"+part.name+" expected "+expectedLevels+" detail stages, found "+levels.Length);
                        if(!levels[0].renderers.Any(r=>r && r.transform.parent.name=="Exterior"))
                            throw new InvalidDataException("Missing near-LOD geometry "+key+"/"+part.name);
                        foreach(var level in levels) foreach(var r in level.renderers)
                        {
                            var filter=r?r.GetComponent<MeshFilter>():null;
                            if(!filter||!filter.sharedMesh||filter.sharedMesh.vertexCount==0) throw new InvalidDataException("Missing geometry "+part.name);
                            if(r.name.StartsWith("Cap_"))
                            {
                                string other="Section_"+r.name.Substring(4);
                                var mat=r.sharedMaterial;
                                if(!prefab.transform.Find(other)||r.sharedMaterials.Length!=2||r.sharedMaterials.Any(m=>!m||!m.GetTexture("_BaseMap"))) throw new InvalidDataException("Invalid fracture material or neighbour: "+part.name+"/"+other);
                                caps++;
                            }
                            else visible++;
                        }
                    }
                    if(caps==0)throw new InvalidDataException(key+" has no exposed cross-section meshes");
                    Debug.Log("[Undertow] Bundle damage "+key+": "+parts.Length+" sections, "+visible+" exteriors, "+caps+" caps");
                }
            }
            finally {bundle.Unload(true);}
            Debug.Log("[Undertow] BUILD STEP DONE: packaged damage visuals verified");
        }
    }
}
