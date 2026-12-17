using System;
using System.IO;
using Undertow.Visuals;
using UnityEngine;

namespace Undertow.Platform
{
    // The bundle and the readable loose model use the same cuts and the same authored seam treatment.
    internal static class SubmarineLooseSections
    {
        private static readonly string[] Regions={"stern","Root","bow"};
        private static readonly int[] Owners={0,1,1,2}, Neighbours={1,0,2,1};
        private static SectionGeometry.Family family;
        private static Material[] caps;

        internal static void CheckStyle()
        {
            if(caps!=null) return;
            var assembly=typeof(SubmarineLooseSections).Assembly;
            using(var stream=assembly.GetManifestResourceStream("Undertow.Breakup.json"))
            {
                if(stream==null) throw new InvalidDataException("Missing submarine breakup appearance definition");
                using(var json=new StreamReader(stream)) family=SectionGeometry.ReadFamily(json.ReadToEnd(),"submarine");
            }
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader) shader=Shader.Find("Standard");
            if(!shader) throw new InvalidOperationException("Missing lit surface shader for the loose submarine");
            string[] layers={"inside","rim"};
            var materials=new Material[2];
            for(int i=0;i<layers.Length;i++)
            {
                string key="Undertow.Breakup.submarine."+layers[i]+".png";
                using(var stream=assembly.GetManifestResourceStream(key))
                {
                    if(stream==null) throw new InvalidDataException("Missing "+key);
                    using(var bytes=new MemoryStream())
                    {
                        stream.CopyTo(bytes);
                        var texture=new Texture2D(2,2,TextureFormat.RGBA32,true,false);
                        if(!ImageConversion.LoadImage(texture,bytes.ToArray(),true))
                        {
                            UnityEngine.Object.Destroy(texture);
                            throw new InvalidDataException("Unreadable "+key);
                        }
                        texture.name="ut_fracture_submarine_"+layers[i];
                        texture.wrapMode=TextureWrapMode.Repeat; texture.filterMode=FilterMode.Trilinear;
                        var material=new Material(shader){name=texture.name};
                        string map=material.HasProperty("_BaseMap")?"_BaseMap":"_MainTex";
                        material.SetTexture(map,texture);
                        if(material.HasProperty("_Metallic")) material.SetFloat("_Metallic",0f);
                        if(material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness",0.12f);
                        materials[i]=material;
                    }
                }
            }
            caps=materials;
        }

        internal static MeshRenderer[] Cut(MeshRenderer source,Transform frame,float stern,float bow,Transform[] parents,
                                           string unit,int lod,out MeshRenderer[] faces)
        {
            CheckStyle();
            var mesh=source.GetComponent<MeshFilter>().sharedMesh;
            bool body=source.name=="Hull" || source.name.StartsWith("Hull_LOD",StringComparison.Ordinal);
            var cells=SectionGeometry.Slabs(Regions,new[]{stern,bow},Vector3.forward);
            var matrix=frame.worldToLocalMatrix*source.transform.localToWorldMatrix;
            var result=SectionGeometry.Split(mesh,matrix,cells,body,family,unit,lod);
            var renderers=new MeshRenderer[3];
            faces=new MeshRenderer[4];
            for(int i=0;i<Regions.Length;i++)
            {
                SectionGeometry.Piece piece;
                if(!result.TryGetValue(Regions[i],out piece)) continue;
                string name="UT_Loose_"+source.name+"_"+Regions[i];
                renderers[i]=Render(parents[i],name,piece.Outside.Bake(name,mesh.subMeshCount),source,source.sharedMaterials);
                if(!body) continue;
                for(int j=0;j<Owners.Length;j++)
                {
                    if(Owners[j]!=i) continue;
                    string neighbour=Regions[Neighbours[j]];
                    SectionGeometry.Geometry cut;
                    if(!piece.Caps.TryGetValue(neighbour,out cut)) continue;
                    name="Cap_"+neighbour;
                    faces[j]=Render(parents[i],name,cut.Bake(name,2),source,caps);
                    faces[j].forceRenderingOff=true;
                }
            }
            return renderers;
        }

        private static MeshRenderer Render(Transform parent,string name,Mesh mesh,MeshRenderer source,Material[] materials)
        {
            var go=new GameObject(name); go.layer=source.gameObject.layer; go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.AddComponent<SubmarineGeneratedMesh>().geometry=mesh;
            var renderer=go.AddComponent<MeshRenderer>(); renderer.sharedMaterials=materials;
            renderer.shadowCastingMode=source.shadowCastingMode; renderer.receiveShadows=source.receiveShadows;
            return renderer;
        }
    }

    internal sealed class SubmarineGeneratedMesh : MonoBehaviour
    {
        internal Mesh geometry;
        private void OnDestroy() { if(geometry) Destroy(geometry); }
    }
}
