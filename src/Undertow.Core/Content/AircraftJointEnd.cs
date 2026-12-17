using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Undertow.Visuals;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Undertow.Content
{
    // Measured aircraft-local openings. End shape, torn lip, ribs and materials come from the aircraft art family.
    public sealed class AircraftJointEnd : MonoBehaviour
    {
        private sealed class Library { public Opening[] joints = null; }
        private sealed class Opening
        {
            public string model = null, part = null;
            public int axis = 0, sign = 0;
            public float bodyPlane = 0f, partPlane = 0f;
            public float[][] uv = null;
            internal Mesh Body, Piece;
        }

        private static Opening[] openings;
        private static Material[] materials;
        private static SectionGeometry.Family family;
        private AirframePartLook bodyLook, pieceLook;
        public MeshRenderer Face { get; private set; }
        public string PartName { get; private set; }
        public bool BodySide { get; private set; }
        public Vector3 Outward { get; private set; }
        public bool Visible { get { return Face && Face.enabled; } }

        internal static IEnumerable<AircraftJointEnd> Install(Aircraft aircraft, string model, IDictionary<string,AirframePartLook> owners)
        {
            EnsureResources();
            var template=aircraft.definition.unitPrefab;
            var templateParts=template.GetComponentsInChildren<UnitPart>(true);
            foreach(var opening in openings.Where(o=>o.model==model))
            {
                AirframePartLook body, piece;
                if(!owners.TryGetValue("Root",out body) || !owners.TryGetValue(opening.part,out piece)) continue;
                var bind=templateParts.FirstOrDefault(p=>p.name==opening.part);
                if(!bind) continue;
                foreach(bool bodySide in new[] {true,false})
                {
                    var local=bodySide ? template.transform : bind.transform;
                    var go=new GameObject("UT_JointEnd_"+opening.part+(bodySide?"_body":"_piece"));
                    go.layer=(bodySide?body:piece).gameObject.layer;
                    var trx=go.transform;
                    trx.SetParent((bodySide?body:piece).transform,false);
                    trx.localPosition=local.InverseTransformPoint(template.transform.position);
                    trx.localRotation=Quaternion.Inverse(local.rotation)*template.transform.rotation;
                    var end=go.AddComponent<AircraftJointEnd>();
                    end.bodyLook=body; end.pieceLook=piece; end.PartName=opening.part;end.BodySide=bodySide;
                    Vector3 n=Vector3.zero; n[opening.axis]=opening.sign*(bodySide?1:-1);
                    end.Outward=n;
                    var mesh=bodySide?opening.Body:opening.Piece;
                    if(!mesh || mesh.vertexCount==0)
                    {
                        var outline=new List<Vector3>(opening.uv.Length);
                        foreach(var q in opening.uv)
                        {
                            Vector3 pos=Vector3.zero;int j=0;
                            for(int k=0;k<3;k++) pos[k]=k==opening.axis?(bodySide?opening.bodyPlane:opening.partPlane):q[j++];
                            outline.Add(pos);
                        }
                        mesh=SectionGeometry.MakeEnd(outline,n,family,model+"_"+opening.part);
                        mesh.hideFlags=HideFlags.HideAndDontSave;
                        if(bodySide) opening.Body=mesh; else opening.Piece=mesh;
                    }
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;
                    end.Face=go.AddComponent<MeshRenderer>();
                    end.Face.sharedMaterials=materials;
                    end.Face.enabled=false;
                    yield return end;
                }
            }
        }

        internal void Refresh()
        {
            // The surviving side keeps its opening after the other native body is cleaned up.
            if(Face && !Face.enabled && bodyLook && pieceLook && bodyLook.Chunk!=pieceLook.Chunk)
                Face.enabled=true;
        }

        private static byte[] ReadResource(string key)
        {
            using(var src=typeof(AircraftJointEnd).Assembly.GetManifestResourceStream(key))
            {
                if(src==null) throw new InvalidDataException("Missing aircraft appearance "+key);
                using(var dst=new MemoryStream()) { src.CopyTo(dst);return dst.ToArray(); }
            }
        }

        private static void EnsureResources()
        {
            if(openings!=null) return;
            var utf8=System.Text.Encoding.UTF8;
            var catalogue=JsonConvert.DeserializeObject<Library>(utf8.GetString(ReadResource("Undertow.AircraftJointEnds.json")));
            family=SectionGeometry.ReadFamily(utf8.GetString(ReadResource("Undertow.Breakup.json")),"aircraft");
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader) shader=Shader.Find("Standard");
            if(!shader) throw new InvalidOperationException("Aircraft fracture shader unavailable");
            var result=new Material[2];
            for(int i=0;i<result.Length;i++)
            {
                string key=i==0?"inside":"rim";
                var bitmap=ReadResource("Undertow.Breakup.aircraft."+key+".png");
                var tex=new Texture2D(2,2,TextureFormat.RGBA32,true,false);
                if(!ImageConversion.LoadImage(tex,bitmap,true)) {Object.Destroy(tex);throw new InvalidDataException("Aircraft "+key+" texture unreadable");}
                tex.name="ut_fracture_aircraft_"+key; tex.wrapMode=TextureWrapMode.Repeat;tex.filterMode=FilterMode.Trilinear;
                var mat=new Material(shader){name=tex.name};
                mat.SetTexture(mat.HasProperty("_BaseMap")?"_BaseMap":"_MainTex",tex);
                if(mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness",.25f);
                result[i]=mat;
            }
            materials=result; openings=catalogue.joints;
        }
    }
}
