using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Undertow.Visuals
{
    internal static partial class SectionGeometry
    {
        struct PointKey : IEquatable<PointKey>
        {
            int x,y,z;
            internal PointKey(Vector3 p){x=Mathf.RoundToInt(p.x*2500);y=Mathf.RoundToInt(p.y*2500);z=Mathf.RoundToInt(p.z*2500);}
            public bool Equals(PointKey k){return x==k.x&&y==k.y&&z==k.z;}
            public override bool Equals(object obj){return obj is PointKey&&Equals((PointKey)obj);}
            public override int GetHashCode(){return unchecked((x*397^y)*397^z);}
        }
        static Vector3 Across(Vector3 normal)
        {
            return Vector3.Cross(Mathf.Abs(normal.y)<.85f?Vector3.up:Vector3.forward,normal).normalized;
        }
        // Follow the actual skinned edge where it closes. Junctions of three or more
        // cells leave open chains; close those in their cut plane in angular order.
        static IEnumerable<List<Vector3>> Outlines(List<Vector3> edges,Vector3 normal,float step)
        {
            var points=new List<Vector3>();var links=new List<HashSet<int>>();var lookup=new Dictionary<PointKey,int>();
            Func<Vector3,int> index=p=>{var key=new PointKey(p);int i;if(!lookup.TryGetValue(key,out i))
                {i=points.Count;lookup.Add(key,i);points.Add(p);links.Add(new HashSet<int>());}return i;};
            for(int i=0;i+1<edges.Count;i+=2)
            {
                int a=index(edges[i]),b=index(edges[i+1]);if(a==b)continue;
                links[a].Add(b);links[b].Add(a);
            }
            var seen=new bool[points.Count];var open=new List<Vector3>();
            for(int i=0;i<points.Count;i++)
            {
                if(seen[i]||links[i].Count==0)continue;
                var group=new List<int>{i};seen[i]=true;
                for(int j=0;j<group.Count;j++)foreach(int next in links[group[j]])
                    if(!seen[next]){seen[next]=true;group.Add(next);}
                if(group.Count>2 && group.All(j=>links[j].Count==2))
                {
                    var ring=new List<Vector3>();int last=-1,cur=i;
                    do{ring.Add(points[cur]);int next=links[cur].First(k=>k!=last);last=cur;cur=next;}while(cur!=i && ring.Count<=group.Count);
                    if(ring.Count>=3)yield return ring;
                }
                else foreach(int j in group)open.Add(points[j]);
            }
            if(open.Count<3)yield break;
            var u=Across(normal);var v=Vector3.Cross(normal,u);var c=open.Aggregate(Vector3.zero,(sum,p)=>sum+p)/open.Count;
            // The end silhouette can include straight intervals. Keep the real axial
            // displacement along each edge, including vertices between its corners.
            var outer=new SortedDictionary<int,Vector3>();
            foreach(var p in open)
            {
                var delta=p-c;float x=Vector3.Dot(delta,u),y=Vector3.Dot(delta,v);
                int bin=Mathf.RoundToInt(Mathf.Atan2(y,x)*1000);
                Vector3 old;
                if(!outer.TryGetValue(bin,out old)||Vector3.ProjectOnPlane(old-c,normal).sqrMagnitude<x*x+y*y)outer[bin]=p;
            }
            if(outer.Count>=3)yield return outer.Values.ToList();
        }

        internal static Mesh MakeEnd(List<Vector3> orderedOutline,Vector3 outwardNormal,Family family,string jointKey)
        {
            var geo = new Geometry();
            MakeEnd(geo, orderedOutline, outwardNormal, family, jointKey, 0);
            return geo.Bake("Undertow_Fracture_"+jointKey,2);
        }

        // Managed construction shared by the preview, live LODs and offline topology tests.
        internal static void MakeEnd(Geometry geo, List<Vector3> orderedOutline, Vector3 outwardNormal,
            Family family, string jointKey, int lod)
        {
            var n=outwardNormal.normalized;
            if(orderedOutline.Count<3) throw new ArgumentException("Joint outline needs three vertices");
            var center=orderedOutline.Aggregate(Vector3.zero,(sum,p)=>sum+p)/orderedOutline.Count;
            var u=Across(n);var v=Vector3.Cross(n,u);
            if (family.id == "surface" && Vector3.Dot(n, Vector3.Cross(orderedOutline[1]-orderedOutline[0], center-orderedOutline[0])) < 0f)
                orderedOutline = orderedOutline.AsEnumerable().Reverse().ToList();
            var frame=new EndFrame{center=center,n=n,u=u,v=v,geo=geo,tile=Mathf.Max(.08f,family.tile)};
            float spanU=orderedOutline.Max(p=>Vector3.Dot(p-center,u))-orderedOutline.Min(p=>Vector3.Dot(p-center,u));
            float spanV=orderedOutline.Max(p=>Vector3.Dot(p-center,v))-orderedOutline.Min(p=>Vector3.Dot(p-center,v));
            float depth=Mathf.Min(family.amplitude,Mathf.Min(spanU,spanV)*.43f);
            var style=family.styles[Hash(jointKey)%family.styles.Length];
            var stock=new List<Vector3>();var torn=new List<Vector3>();
            for(int i=0;i<orderedOutline.Count;i++)
            {
                var a=orderedOutline[i];var b=orderedOutline[(i+1)%orderedOutline.Count];
                int steps=Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(a,b)/Mathf.Max(.025f,family.grid*1.6f)),1,48);
                for(int k=0;k<steps;k++)
                {
                    var p=Vector3.Lerp(a,b,k/(float)steps);float h=Sample(style.profile,frame.Turn(p));
                    stock.Add(p);
                    // The native renderer owns the socket. A fitted skirt starts on its
                    // true boundary and covers its smooth cut with the asymmetric rim.
                    torn.Add(p+n*depth*(.08f+1.34f*h)+Vector3.ProjectOnPlane(p-center,n).normalized*depth*.10f*h);
                }
            }
            for(int i=0;i<stock.Count;i++)
            {
                int j=(i+1)%stock.Count;
                frame.Strip(1,stock[i],stock[j],torn[j],torn[i]);
                if (family.id == "surface") frame.Face(0,stock[j],stock[i],center - n * depth);
                else frame.Strip(0,stock[j],stock[i],torn[i],torn[j]);
            }
            AddEnd(geo,torn,n,family,jointKey,lod);
        }

        sealed class EndFrame
        {
            internal Vector3 center,n,u,v;
            internal float tile;
            internal Geometry geo;
            internal void Face(int slot,params Vector3[] points)
            {
                var normal=Vector3.Cross(points[1]-points[0],points[2]-points[0]).normalized;
                if(normal.sqrMagnitude<.5f)return;
                var tangent=Vector3.ProjectOnPlane(u,normal).normalized;
                if(tangent.sqrMagnitude<.4f)tangent=Vector3.ProjectOnPlane(v,normal).normalized;
                var vertices=new List<Vertex>(points.Length);
                foreach(var p in points)
                {
                    var d=p-center;
                    vertices.Add(new Vertex{P=p,N=normal,Tint=Color.white,T=new Vector4(tangent.x,tangent.y,tangent.z,1),
                        UV=new Vector2(Vector3.Dot(d,u)+Vector3.Dot(d,n)*.32f,Vector3.Dot(d,v)+Vector3.Dot(d,n)*.42f)/tile});
                }
                geo.Polygon(vertices,slot);
            }
            internal void Strip(int slot,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
            {Face(slot,a,b,c);Face(slot,a,c,d);}
            internal float Turn(Vector3 p)
            {
                var r=p-center;return Mathf.Repeat(Mathf.Atan2(Vector3.Dot(r,u),Vector3.Dot(r,v))/(2*Mathf.PI),1);
            }
        }
        static void AddEnd(Geometry geo,List<Vector3> ring,Vector3 n,Family f,string key,int lod)
        {
            if(ring.Count<3)return;
            var u=Across(n);var v=Vector3.Cross(n,u);var p0=ring[0];
            float ax=0,ay=0,bx=0,by=0;
            Vector3 sum=Vector3.zero;
            for(int i=0;i<ring.Count;i++)
            {
                var d=ring[i]-p0;
                ax=Mathf.Min(ax,Vector3.Dot(d,u));bx=Mathf.Max(bx,Vector3.Dot(d,u));
                ay=Mathf.Min(ay,Vector3.Dot(d,v));by=Mathf.Max(by,Vector3.Dot(d,v));
                sum+=Vector3.Cross(d,ring[(i+1)%ring.Count]-p0);
            }
            if(Mathf.Abs(Vector3.Dot(sum,n))<1e-7f)return;
            if(Vector3.Dot(sum,n)<0)ring.Reverse();
            float ru=(bx-ax)*.5f,rv=(by-ay)*.5f;
            float radius=Mathf.Max(.001f,Mathf.Min(ru,rv));
            var center=p0+u*(ax+bx)*.5f+v*(ay+by)*.5f+
                n*(ring.Sum(p=>Vector3.Dot(n,p-p0))/ring.Count);
            var frame=new EndFrame{center=center,n=n,u=u,v=v,tile=Mathf.Max(.08f,f.tile),geo=geo};
            int seed=Hash(key);var style=f.styles[seed%f.styles.Length];
            // Thin airfoils use Fable's chord-based art scale for the broken ribbons.
            // The actual wing thickness still limits the sheet metal edge below.
            float artRadius=radius;
            if(f.id=="aircraft" && Mathf.Max(ru,rv)>3f*radius)
                artRadius=Mathf.Max(radius,2f*Mathf.Max(ru,rv)/3.4f);
            float scale=Mathf.Min(artRadius,2.1f*f.amplitude);
            float thickness=Mathf.Min(radius*.09f,Mathf.Max(scale*.018f,radius*f.edgeThickness));
            float direction=Mathf.Abs(n.z)>=Mathf.Max(Mathf.Abs(n.x),Mathf.Abs(n.y))?n.z:(Mathf.Abs(n.x)>Mathf.Abs(n.y)?n.x:n.y);
            var mate=direction<0?style.mate:null;
            float shift=mate==null?0:mate.shift;
            Func<float,float> pattern=at=>{float h=Sample(style.profile,at+shift);return mate!=null&&mate.invert?1f-h:h;};
            var shoulder=new Vector3[ring.Count];var recess=new Vector3[ring.Count];
            var innerCenter=center-n*scale*(style.depth+.16f);
            for(int i=0;i<ring.Count;i++)
            {
                var p=ring[i];var d=Vector3.ProjectOnPlane(p-center,n);float sample=pattern(frame.Turn(p));
                shoulder[i]=p-d*(.07f+style.lip*(1-sample))-n*scale*(.045f+style.lip*(1.15f-sample));
                recess[i]=center+d*(.55f+.18f*sample)+n*(Vector3.Dot(p-center,n)*.32f-scale*(style.depth+.14f*(1-sample)));
            }
            for(int i=0;i<ring.Count;i++)
            {
                int j=(i+1)%ring.Count;
                frame.Strip(1,ring[i],ring[j],shoulder[j],shoulder[i]);
                int layers=lod>=2?1:Mathf.Clamp(f.layers,1,4);
                Vector3 left=shoulder[i],right=shoulder[j];
                for(int layer=1;layer<=layers;layer++)
                {
                    float alpha=(float)layer/layers;
                    Vector3 nextLeft=layer==layers ? recess[i] : Vector3.Lerp(shoulder[i],recess[i],alpha);
                    Vector3 nextRight=layer==layers ? recess[j] : Vector3.Lerp(shoulder[j],recess[j],alpha);
                    var ledge=n*thickness*(layer==layers?0f:.78f)*(style.id=="buckle"?1.5f:1f);
                    frame.Strip(0,left,right,nextRight+ledge,nextLeft+ledge);
                    if(layer<layers)frame.Strip(1,nextLeft+ledge,nextRight+ledge,nextRight,nextLeft);
                    left=nextLeft;right=nextRight;
                }
                frame.Face(0,recess[i],recess[j],innerCenter);
            }
            // Artist-placed curled skin tongues and broken ribs have thickness. They
            // remain visible from both sides as the stock rigidbodies turn and sink.
            if(radius<f.grid*.20f)return;
            foreach(var tab in style.tabs)
            {
                var a=OnRing(frame,ring,tab.at+shift-tab.width*.45f);
                var b=OnRing(frame,ring,tab.at+shift+tab.width*.45f);
                var m=(a+b)*.5f;var radial=Vector3.ProjectOnPlane(m-center,n).normalized;
                float length=tab.length*(mate==null?1:mate.tabScale);
                float bend=mate==null?tab.bend:-tab.bend;
                var h=n*scale*(length+.08f);
                var curl=radial*(scale*bend*length*.86f);
                var x=Vector3.Lerp(a,m,.16f)+h*.56f+curl*.13f;
                var y=Vector3.Lerp(b,m,.16f)+h*.56f+curl*.13f;
                var tip=Vector3.Lerp(a,b,.39f)+h*(1.03f-.36f*Mathf.Abs(tab.bend))+curl;
                var back=-radial*thickness;
                if (f.id == "surface") frame.Strip(0,b,a,a+back,b+back);
                frame.Strip(1,a,b,y,x);frame.Face(1,x,y,tip);
                frame.Strip(0,b+back,a+back,x+back,y+back);frame.Face(0,y+back,x+back,tip+back);
                frame.Strip(1,a,x,x+back,a+back);frame.Strip(1,x,tip,tip+back,x+back);
                frame.Strip(1,tip,y,y+back,tip+back);frame.Strip(1,y,b,b+back,y+back);
            }
            foreach(var rib in style.ribs)
            {
                var basePoint=innerCenter+u*ru*rib.u*.80f+v*rv*rib.v*.80f;
                var side=(u*(Mathf.Abs(rib.u)+.2f)+v*rib.v).normalized;
                var thin=Vector3.Cross(n,side)*Mathf.Max(thickness*.7f,scale*.014f);
                var width=side*(Mathf.Max(.025f,rib.width)*scale);
                var head=basePoint+n*scale*(style.depth+rib.length)+Vector3.Cross(n,side)*scale*rib.length*rib.tilt*.7f;
                var trim=n*scale*.08f;
                if (f.id == "surface") frame.Strip(0,basePoint+width,basePoint-width,basePoint-width+thin,basePoint+width+thin);
                frame.Strip(0,basePoint-width,basePoint+width,head+width,head-width-trim);
                frame.Strip(0,basePoint+width+thin,basePoint-width+thin,head-width+thin-trim,head+width+thin);
                frame.Strip(1,head-width-trim,head+width,head+width+thin,head-width+thin-trim);
                frame.Strip(1,basePoint-width+thin,basePoint-width,head-width-trim,head-width+thin-trim);
                frame.Strip(1,basePoint+width,basePoint+width+thin,head+width+thin,head+width);
            }
        }
        static Vector3 OnRing(EndFrame frame,List<Vector3> ring,float turn)
        {
            float a=turn*(Mathf.PI*2);
            var ray=frame.u*Mathf.Sin(a)+frame.v*Mathf.Cos(a);
            var side=Vector3.Cross(frame.n,ray);
            float far=float.NegativeInfinity,bestAngle=float.PositiveInfinity;var hit=ring[0];var fallback=hit;
            for(int i=0;i<ring.Count;i++)
            {
                var x=ring[i];var y=ring[(i+1)%ring.Count];
                float da=Vector3.Dot(x-frame.center,side),db=Vector3.Dot(y-frame.center,side);
                float delta=Mathf.Abs(Mathf.DeltaAngle(frame.Turn(x)*360,turn*360));
                if(delta<bestAngle){bestAngle=delta;fallback=x;}
                if((da<0)==(db<0) || Mathf.Abs(da-db)<1e-8f)continue;
                var p=Vector3.LerpUnclamped(x,y,da/(da-db));float r=Vector3.Dot(p-frame.center,ray);
                if(r>far && r>=0){far=r;hit=p;}
            }
            return float.IsNegativeInfinity(far)?fallback:hit;
        }
    }
}