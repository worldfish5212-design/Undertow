using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Visuals
{
    // Shared by the editor bake and the readable loose-model fallback.
    internal static partial class SectionGeometry
    {
        internal struct Boundary
        {
            internal string Neighbour;
            internal Vector3 Normal;
            internal float Offset;
            internal float Distance(Vector3 p) { return Vector3.Dot(p, Normal) - Offset; }
        }
        internal sealed class Cell
        {
            internal string Name;
            internal List<Boundary> Borders = new List<Boundary>();
        }
        internal struct Vertex
        {
            internal Vector3 P, N, Q;
            internal Vector2 UV;
            internal Color Tint;
            internal Vector4 T;
            internal static Vertex Mix(Vertex a, Vertex b, float t)
            {
                return new Vertex { P=Vector3.LerpUnclamped(a.P,b.P,t), Q=Vector3.LerpUnclamped(a.Q,b.Q,t), N=Vector3.LerpUnclamped(a.N,b.N,t).normalized,
                    UV=Vector2.LerpUnclamped(a.UV,b.UV,t), Tint=Color.LerpUnclamped(a.Tint,b.Tint,t), T=Vector4.LerpUnclamped(a.T,b.T,t) };
            }
        }
        internal sealed class Geometry
        {
            internal readonly List<Vector3> positions=new List<Vector3>(), normals=new List<Vector3>();
            readonly List<Vector4> tangents=new List<Vector4>();
            readonly List<Color> colors=new List<Color>();
            readonly List<Vector2> uvs=new List<Vector2>();
            internal readonly List<List<int>> faces=new List<List<int>>();
            internal bool HasFaces { get { return positions.Count>0; } }
            internal void Polygon(List<Vertex> poly, int material)
            {
                if (poly.Count<3) return;
                while (faces.Count<=material) faces.Add(new List<int>());
                int first=positions.Count;
                var valid=new List<int>();
                for(int k=1;k+1<poly.Count;k++)
                {
                    if(Vector3.Cross(poly[k].P-poly[0].P,poly[k+1].P-poly[0].P).sqrMagnitude<1e-15f) continue;
                    valid.Add(first);valid.Add(first+k);valid.Add(first+k+1);
                }
                if(valid.Count==0) return;
                foreach(var v in poly) { positions.Add(v.P); normals.Add(v.N); tangents.Add(v.T); colors.Add(v.Tint); uvs.Add(v.UV); }
                faces[material].AddRange(valid);
            }
            internal Mesh Bake(string name, int slots)
            {
                var m=new Mesh {name=name, hideFlags=HideFlags.HideAndDontSave, indexFormat=positions.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
                m.SetVertices(positions);m.SetNormals(normals);m.SetUVs(0,uvs);m.SetColors(colors);m.SetTangents(tangents);
                m.subMeshCount=slots;
                for(int i=0;i<faces.Count;i++) m.SetTriangles(faces[i],i,false);
                m.RecalculateBounds();
                return m;
            }
        }

        internal static Cell[] Slabs(string[] names,float[] cuts,Vector3 axis)
        {
            if(names.Length!=cuts.Length+1) throw new ArgumentException("Invalid number of section seams");
            var cells=names.Select(n=>new Cell{Name=n}).ToArray();
            for(int i=0;i<cuts.Length;i++)
            {
                if(i>0 && cuts[i]<=cuts[i-1]) throw new ArgumentException("Section planes must be ordered");
                cells[i].Borders.Add(new Boundary{Neighbour=names[i+1], Normal=axis, Offset=cuts[i]});
                cells[i+1].Borders.Add(new Boundary{Neighbour=names[i], Normal=-axis, Offset=-cuts[i]});
            }
            return cells;
        }
        internal static Cell[] Sites(string[] names, Vector3[] samples)
        {
            var cells=names.Select(n=>new Cell{Name=n}).ToArray();
            for(int i=0;i<cells.Length;i++)
                for(int j=0;j<cells.Length;j++) if(i!=j)
                {
                    var delta=samples[j]-samples[i];
                    var normal=Vector3.Scale(delta,new Vector3(1f,1f,0.55f)).normalized;
                    if(normal.sqrMagnitude<0.5f) throw new ArgumentException("Coincident visual sections "+names[i]+", "+names[j]);
                    cells[i].Borders.Add(new Boundary{Neighbour=names[j],Normal=normal,Offset=Vector3.Dot(normal,(samples[i]+samples[j])*0.5f)});
                }
            return cells;
        }

        [Serializable] internal sealed class Catalogue { public Family[] families; }
        [Serializable] internal sealed class Family
        {
            public string id;
            public float amplitude,wavelength,grid,edgeThickness,tile;
            public int layers;
            public Style[] styles;
        }
        [Serializable] internal sealed class Style
        {
            public string id;
            public float depth,lip;
            public float[] profile;
            public Tab[] tabs;
            public Rib[] ribs;
            public Mate mate;
        }
        [Serializable] internal sealed class Mate { public float shift,tabScale; public bool invert; }
        [Serializable] internal sealed class Tab { public float at,width,length,bend; }
        [Serializable] internal sealed class Rib { public float u,v,length,width,tilt; }
        internal static Family ReadFamily(string json,string id)
        {
            #if UNITY_EDITOR
            var catalogue=JsonUtility.FromJson<Catalogue>(json);
#else
            var catalogue=Newtonsoft.Json.JsonConvert.DeserializeObject<Catalogue>(json);
#endif
            if(catalogue==null || catalogue.families==null) throw new ArgumentException("Missing breakup families");
            var family=catalogue.families.Single(f=>f.id==id);
            if(family.grid<=0 || family.wavelength<=0 || family.amplitude<=0 || family.styles.Length!=3 ||
                family.styles.Any(s=>s.profile.Length<12||s.tabs.Length==0||s.ribs.Length==0))
                throw new ArgumentException("Incomplete breakup art for "+id);
            return family;
        }

        static int Hash(string text)
        {
            uint h=2166136261;
            foreach(char c in text) h=unchecked((h^c)*16777619);
            return (int)(h&0x7fffffff);
        }
        static float Sample(float[] profile,float turn)
        {
            float x=Mathf.Repeat(turn,1f)*profile.Length;
            int i=Mathf.FloorToInt(x)%profile.Length;
            return Mathf.Lerp(profile[i],profile[(i+1)%profile.Length],x-Mathf.Floor(x));
        }

        // Both unbroken halves use the same continuous piecewise-affine cutting field.
        // Its knots split the original triangles, so even a long low-poly hull edge meets
        // its neighbour at exactly the same point. Only the dividing surface is warped.
        sealed class Field
        {
            static readonly Vector3 A=new Vector3(.79f,.58f,.34f).normalized;
            static readonly Vector3 B=new Vector3(-.34f,.86f,.57f).normalized;
            readonly Family family;
            readonly int seed;
            readonly float step;
            internal readonly float margin;
            internal Field(Family f,string unit)
            {
                family=f;seed=Hash(unit.ToLowerInvariant())%1021;
                step=Mathf.Max(f.grid,f.wavelength/12f);margin=f.amplitude*2.9f+.003f;
            }
            internal float Knot(Vector3 p,int axis)
            {
                return Vector3.Dot(p,axis==0?A:B)/step+(axis==0?.27f:.63f);
            }
            Vector3 Wave(float t,int d)
            {
                int i=Mathf.FloorToInt(t);float mix=t-i;
                return Vector3.LerpUnclamped(Value(i,d),Value(i+1,d),mix);
            }
            Vector3 Value(int i,int d)
            {
                float index=i+seed+d*47f;
                var shape=family.styles[(seed+d)%3].profile;
                float freq=step/family.wavelength;
                return new Vector3(2f*Sample(shape,index*freq+.11f)-1f,2f*Sample(shape,index*freq*.793f+.41f)-1f,
                    2f*Sample(shape,index*freq*1.137f+.71f)-1f);
            }
            internal Vector3 Map(Vector3 p)
            {
                return p+family.amplitude*(Wave(Knot(p,0),0)+.62f*Wave(Knot(p,1),1));
            }
        }
        internal sealed class Piece
        {
            internal readonly Geometry Outside=new Geometry();
            internal readonly Dictionary<string,Geometry> Caps=new Dictionary<string,Geometry>();
        }
        sealed class SectionWork
        {
            internal Cell cell;
            internal Piece piece=new Piece();
            internal List<Vector3>[] edges;
        }
        sealed class Cutter
        {
            internal Field field;
            internal SectionWork[] parts;
            internal bool seal;
            readonly List<Vertex> a=new List<Vertex>(16), b=new List<Vertex>(16);
            static void Clip(List<Vertex> input,List<Vertex> output,Boundary plane)
            {
                output.Clear();var last=input[input.Count-1];float previous=plane.Distance(last.Q);
                foreach(var current in input)
                {
                    float distance=plane.Distance(current.Q);
                    if((previous<0)!=(distance<0)) output.Add(Vertex.Mix(last,current,previous/(previous-distance)));
                    if(distance<=0) output.Add(current);
                    last=current;previous=distance;
                }
            }
            internal void Polygon(List<Vertex> poly,int slot)
            {
                // Fast path outside the band: preserve source triangle count and UVs.
                var candidates=new List<SectionWork>();
                foreach(var w in parts)
                {
                    bool contained=true,excluded=false;
                    foreach(var border in w.cell.Borders)
                    {
                        float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
                        foreach(var v in poly){float d=border.Distance(v.P);lo=Mathf.Min(lo,d);hi=Mathf.Max(hi,d);}
                        if(lo>field.margin){excluded=true;break;}
                        if(hi>=-field.margin) contained=false;
                    }
                    if(contained && !excluded){w.piece.Outside.Polygon(poly,slot);return;}
                    if(!excluded)candidates.Add(w);
                }
                if(candidates.Count==1){candidates[0].piece.Outside.Polygon(poly,slot);return;}
                Refine(poly,slot,candidates);
            }
            void Refine(List<Vertex> poly,int slot,List<SectionWork> candidates)
            {
                int axis=-1,knot=0;float widest=0;
                for(int d=0;d<2;d++)
                {
                    float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
                    foreach(var v in poly){float t=field.Knot(v.P,d);lo=Mathf.Min(lo,t);hi=Mathf.Max(hi,t);}
                    int first=Mathf.CeilToInt(lo+.00012f),last=Mathf.FloorToInt(hi-.00012f);
                    if(first<=last && hi-lo>widest){widest=hi-lo;axis=d;knot=first+(last-first)/2;}
                }
                if(axis>=0)
                {
                    var low=new List<Vertex>(8);var high=new List<Vertex>(8);
                    var prev=poly[poly.Count-1];float pd=field.Knot(prev.P,axis)-knot;
                    foreach(var cur in poly)
                    {
                        float cd=field.Knot(cur.P,axis)-knot;
                        if((pd<0 && cd>0)||(pd>0 && cd<0))
                        {
                            var joint=Vertex.Mix(prev,cur,pd/(pd-cd));joint.Q=field.Map(joint.P);
                            low.Add(joint);high.Add(joint);
                        }
                        if(cd<=0)low.Add(cur);if(cd>=0)high.Add(cur);
                        prev=cur;pd=cd;
                    }
                    if(low.Count>=3)Refine(low,slot,candidates);
                    if(high.Count>=3)Refine(high,slot,candidates);
                    return;
                }
                foreach(var w in candidates)
                {
                    var input=a;var output=b;input.Clear();input.AddRange(poly);
                    foreach(var border in w.cell.Borders)
                    {
                        Clip(input,output,border);var swap=input;input=output;output=swap;
                        if(input.Count<3)break;
                    }
                    if(input.Count<3)continue;
                    w.piece.Outside.Polygon(input,slot);
                    if(!seal)continue;
                    for(int j=0;j<w.cell.Borders.Count;j++)
                    {
                        var plane=w.cell.Borders[j];
                        for(int k=0;k<input.Count;k++)
                        {
                            var x=input[k];var y=input[(k+1)%input.Count];
                            if(Mathf.Abs(plane.Distance(x.Q))<.00008f && Mathf.Abs(plane.Distance(y.Q))<.00008f &&
                                (x.P-y.P).sqrMagnitude>1e-12f){w.edges[j].Add(x.P);w.edges[j].Add(y.P);}
                        }
                    }
                }
            }
        }
        internal static Dictionary<string,Piece> Split(Mesh mesh,Matrix4x4 transform,Cell[] cells,bool seal,Family family,string unit,int lod)
        {
            var cutter=new Cutter{field=new Field(family,unit),seal=seal,parts=cells.Select(c=>new SectionWork{
                cell=c,edges=c.Borders.Select(b=>new List<Vector3>()).ToArray()}).ToArray()};
            var p=mesh.vertices;var n=mesh.normals;var uv=mesh.uv;var t=mesh.tangents;var colors=mesh.colors;
            var nm=transform.inverse.transpose;bool reverse=transform.determinant<0;
            var vv=new Vertex[p.Length];
            for(int i=0;i<p.Length;i++)
            {
                var tangent=i<t.Length?t[i]:new Vector4(1,0,0,1);
                var direction=transform.MultiplyVector((Vector3)tangent).normalized;var pos=transform.MultiplyPoint3x4(p[i]);
                vv[i]=new Vertex{P=pos,Q=cutter.field.Map(pos),N=nm.MultiplyVector(i<n.Length?n[i]:Vector3.up).normalized,
                    UV=i<uv.Length?uv[i]:Vector2.zero,T=new Vector4(direction.x,direction.y,direction.z,reverse?-tangent.w:tangent.w),
                    Tint=i<colors.Length?colors[i]:Color.white};
            }
            var tri=new List<Vertex>(3);
            for(int slot=0;slot<mesh.subMeshCount;slot++)
            {
                var indices=mesh.GetTriangles(slot);
                for(int i=0;i<indices.Length;i+=3){tri.Clear();tri.Add(vv[indices[i]]);tri.Add(vv[indices[i+(reverse?2:1)]]);tri.Add(vv[indices[i+(reverse?1:2)]]);cutter.Polygon(tri,slot);}
            }
            var result=new Dictionary<string,Piece>();
            foreach(var w in cutter.parts)
            {
                if(!w.piece.Outside.HasFaces)continue;
                if(seal)for(int j=0;j<w.edges.Length;j++)
                {
                    if(w.edges[j].Count<4)continue;
                    var border=w.cell.Borders[j];string a=w.cell.Name,b=border.Neighbour;
                    string key=unit.ToLowerInvariant()+"/"+(String.CompareOrdinal(a,b)<0?a+"/"+b:b+"/"+a);
                    var cap=new Geometry();
                    foreach(var ring in Outlines(w.edges[j],border.Normal,family.grid))
                        AddEnd(cap,ring,border.Normal,family,key,lod);
                    if(cap.HasFaces)w.piece.Caps.Add(b,cap);
                }
                result.Add(w.cell.Name,w.piece);
            }
            return result;
        }
    }
}