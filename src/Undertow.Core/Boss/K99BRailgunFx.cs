using System;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Content;

namespace Undertow.Boss
{
    // Local effects. All distances are local to a floating-origin anchor.
    internal sealed class K99BRailgunFx : MonoBehaviour
    {
        internal const int Pellets=38;
        internal const float Jet=60,Column=78,FlashDiameter=45;
        internal static readonly Color Gold=new Color(1,.52f,.085f),Ice=new Color(.28f,.93f,1);
        static readonly Color Hot=new Color(1,.96f,.78f);
        static Material ribbon,flare;
        static Mesh sphere;
        internal float Age;
        bool flak;
        Light flash;
        Transform shock,core;
        readonly List<Stroke> strokes=new List<Stroke>();
        sealed class Stroke
        {
            internal LineRenderer Line;
            internal Vector3 End;
            internal float Life,Travel,Width;
        }
        internal static Color Wake(Round kind)
        {
            return kind==Round.AP?Gold:kind==Round.NUC?new Color(1,.105f,.018f):Ice;
        }
        static Material Glow()
        {
            if(ribbon) return ribbon;
            var tex=new Texture2D(1,64,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            for(int y=0;y<64;y++)
            {
                float r=Mathf.Abs((y+.5f)/32-1);
                tex.SetPixel(0,y,new Color(1,1,1,Mathf.Exp(-5*r*r)));
            }
            tex.Apply(false,true);
            return ribbon=new Material(Shader.Find("Sprites/Default")){mainTexture=tex,name="K99B plasma"};
        }
        internal static LineRenderer Line(Transform parent,string name,Vector3 from,Vector3 to,float w,float tail,Color a,Color b)
        {
            var line=new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(parent,false);
            line.sharedMaterial=Glow();
            line.useWorldSpace=false;line.positionCount=2;
            line.SetPosition(0,from);line.SetPosition(1,to);
            line.startWidth=w;line.endWidth=tail;line.startColor=a;line.endColor=b;
            line.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows=false;
            return line;
        }
        static Color Alpha(Color c,float a) {c.a=a;return c;}
        static Vector3 Polar(float azimuth,float radius,float z)
        {
            return new Vector3(radius*Mathf.Cos(azimuth),radius*Mathf.Sin(azimuth),z);
        }
        internal static void Slipstream(Transform t,Round kind)
        {
            if(Application.isBatchMode) return;
            var hue=Wake(kind);
            var fringe=kind==Round.AP?new Color(.08f,.43f,1):hue;
            Line(t,"Wake",Vector3.back*1.65f,Vector3.back*130,2.5f,.05f,fringe,Alpha(fringe,0));
            Line(t,"Ion core",Vector3.back*1.62f,Vector3.back*37,.68f,.02f,Hot,hue);
            Line(t,"Plasma",Vector3.back*1.62f,Vector3.back*10,1.3f,.2f,hue,Alpha(hue,0));
            for(int i=0;i<24;i++)
            {
                float a=i*Mathf.PI/12;
                Line(t,"Sheath",Polar(a,.12f,1.48f),Polar(a,.4f,-2.6f),.05f,.15f,
                    Alpha(hue,.25f),Alpha(hue,0));
                Line(t,"Mach cone",Polar(a,.07f,1.69f),Polar(a,1.36f,-5.4f),.055f,.32f,
                    Alpha(fringe,.34f),Alpha(fringe,0));
                if(i%3==0) Line(t,"Filament",Polar(a,.29f,-1.53f),Polar(a,.52f,-6-i*.29f),
                    .056f,.005f,Hot,Alpha(hue,0));
            }
        }
        // A true 3D expanding shell, independent of the camera-facing streaks.
        static Transform Ball(Transform parent,string label,Color hue)
        {
            if(!sphere)
            {
                const int n=48;
                var verts=new List<Vector3>();var tris=new List<int>();var uv=new List<Vector2>();
                for(int i=0;i<=n/2;i++)
                {
                    float phi=i*Mathf.PI*2/n;
                    for(int j=0;j<=n;j++)
                    {
                        verts.Add(Polar(j*Mathf.PI*2/n,Mathf.Sin(phi),Mathf.Cos(phi)));
                        uv.Add(new Vector2(.5f,.5f));
                        int v=verts.Count-1,h=v-n-1;
                        if(i*j>0) tris.AddRange(new[]{h-1,v-1,v,h-1,v,h});
                    }
                }
                sphere=new Mesh{name="K99B pressure sphere"};
                sphere.SetVertices(verts);sphere.SetUVs(0,uv);sphere.SetTriangles(tris,0);
            }
            var go=new GameObject(label);
            go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=sphere;
            var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=Glow();
            r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            var props=new MaterialPropertyBlock();props.SetColor("_Color",hue);r.SetPropertyBlock(props);
            return go.transform;
        }
        internal static Vector3 Streak(int i,bool air)
        {
            float u=((i*17)%Pellets+.5f)/Pellets;
            float angle=2.399963f*i;
            float length=(air?185:Jet)*(.58f+.42f*((i*13)%31)/30f);
            float z=air?1-1.45f*u:1-.035f*u;
            return Polar(angle,Mathf.Sqrt(1-z*z),z)*length;
        }
        void StrokeTo(string label,Vector3 end,float width,float life,float travel,Color a,Color b)
        {
            var line=Line(transform,label,Vector3.zero,end,width,width*.24f,a,b);
            strokes.Add(new Stroke{Line=line,End=end,Life=life,Travel=travel,Width=width});
        }
        void Ring(Vector3 normal,float size,Color tint)
        {
            var ring=Line(transform,"Pressure front",Vector3.zero,Vector3.zero,2,2,tint,tint);
            ring.positionCount=96;ring.loop=true;
            for(int i=0;i<96;i++) ring.SetPosition(i,Polar(i*Mathf.PI/48,size,0));
            ring.transform.rotation=Quaternion.FromToRotation(Vector3.forward,normal);
            strokes.Add(new Stroke{Line=ring,Life=.72f,Width=size*.043f});
        }
        // Render the emissive core after translucent smoke but retain opaque depth testing.
        // Particle billboards face each rendering camera independently.
        static void Flash(Transform parent,bool air)
        {
            if(!flare)
            {
                const int n=128;
                var tex=new Texture2D(n,n,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
                for(int y=0;y<n;y++) for(int x=0;x<n;x++)
                {
                    float u=(x+.5f)*2/n-1,v=(y+.5f)*2/n-1,d=u*u+v*v;
                    float halo=Mathf.Exp(-6*d),core=Mathf.Exp(-47*d);
                    float streak=Mathf.Exp(-Mathf.Abs(v)*135-u*u*4);
                    tex.SetPixel(x,y,new Color(1,1,1,Mathf.Min(1,.62f*halo+core+.85f*streak)));
                }
                tex.Apply(false,true);
                flare=new Material(Shader.Find("Sprites/Default")){name="K99B flash",mainTexture=tex,renderQueue=3020};
            }
            var go=new GameObject("Radiance");
            go.SetActive(false);go.transform.SetParent(parent,false);
            var ps=go.AddComponent<ParticleSystem>();
            var main=ps.main;main.loop=false;main.playOnAwake=false;main.startSpeed=0;
            main.maxParticles=2;main.startLifetime=.42f;
            var shape=ps.shape;shape.enabled=false;
            var emission=ps.emission;emission.enabled=false;
            var fade=ps.colorOverLifetime;fade.enabled=true;
            var gradient=new Gradient();
            gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(.9f,.36f),new GradientAlphaKey(0,1)});
            fade.color=gradient;
            var renderer=go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial=flare;renderer.maxParticleSize=1;
            go.SetActive(true);ps.Play();
            float diameter=air?FlashDiameter:14;
            ps.Emit(new ParticleSystem.EmitParams{startSize=diameter*1.85f,startColor=air?Ice:Gold},1);
            ps.Emit(new ParticleSystem.EmitParams{startSize=diameter,startColor=Hot},1);
        }
        static void Smoke(Transform t,float size,int count,float seconds,Color shade,float spread)
        {
            var p=OrdnanceEffects.Burst(t,"missile_smoke",-1,count,0,size*.54f,size,seconds*.7f,seconds,
                size*.3f,size,68,spread,-.12f,1.7f,1);
            if(p) {var m=p.main;m.startColor=shade;}
        }
        static Transform Anchor(string label,Vector3 at,Vector3 axis,float life)
        {
            var t=new GameObject(label).transform;
            if(Datum.origin) t.SetParent(Datum.origin,false);
            t.SetPositionAndRotation(at,Quaternion.LookRotation(axis,Mathf.Abs(axis.y)>.95f?Vector3.forward:Vector3.up));
            Destroy(t.gameObject,life);
            return t;
        }
        internal static void Shred(Vector3 at,Vector3 velocity,Aircraft target)
        {
            if(Application.isBatchMode) return;
            var t=Anchor("K99B airframe hits",at,velocity.sqrMagnitude>1?-velocity.normalized:Vector3.up,2.5f);
            K99BAudio.PlayShred(target,t);
            OrdnanceEffects.Burst(t,"boost",-1,58,0,.4f,2,.13f,.62f,14,65,120,1,1,1,1);
            Smoke(t,5,28,2,new Color(.18f,.16f,.14f),2);
            for(int i=1;i<=4;i++) Smoke(Anchor("Debris",at+t.forward*i*4,t.forward,2),3,8,1.5f,Color.gray,1);
        }
        static void Geyser(Vector3 at)
        {
            at.y=Datum.LocalSeaY;
            var t=Anchor("K99B sea column",at,Vector3.up,4);
            OrdnanceEffects.MegaPlume(at,2.9f);
            OrdnanceEffects.ShockRing(at,Vector3.up,85);
            // Break up the crown and stagger the spray rather than repeating one atlas column.
            for(int i=0;i<17;i++)
            {
                float y=i/17f;
                float width=2+5*y*y;
                var center=Polar(i*2.4f,width*.55f,y*(Column-7));
                var p=OrdnanceEffects.Burst(t,"water_splash",0,8,0,5,13,1.1f,2,7,16,17,width,2,1.6f,1,true);
                if(p) p.transform.localPosition=center;
                var mist=OrdnanceEffects.Burst(t,"water_splash",3,6,0,7,17,.8f,2.2f,6,21,54,width,1,1.6f,.86f);
                if(mist) mist.transform.localPosition=center;
            }
        }
        internal static K99BRailgunFx Impact(Vector3 at,Vector3 direction,bool air,float waterDistance,Unit target=null)
        {
            if(Application.isBatchMode) return null;
            var t=Anchor(air?"K99B airburst":"K99B penetration",at,direction,air?5:3);
            var fx=t.gameObject.AddComponent<K99BRailgunFx>();
            fx.flak=air;
            Color hue=air?Ice:Gold;
            fx.flash=t.gameObject.AddComponent<Light>();
            fx.flash.color=Color.Lerp(hue,Color.white,.52f);fx.flash.range=air?135:90;
            fx.shock=Ball(t,"Shock",Alpha(hue,.043f));
            fx.core=Ball(t,"Flash",Alpha(air?new Color(.85f,1,1):Hot,.74f));
            fx.Ring(direction,air?105:44,Alpha(hue,.74f));
            for(int i=0;i<Pellets;i++)
            {
                Color c=i%4==0?Gold:hue;
                fx.StrokeTo(air?"Tungsten":"Slag",Streak(i,air),air?1.85f:.78f,.52f+i%9*.046f,.36f,
                    Alpha(c,.15f),Hot);
            }
            if(air)
            {
                Smoke(t,30,32,3.6f,Color.white,23);
                Smoke(t,22,78,4.6f,new Color(.086f,.092f,.098f),18);
                OrdnanceEffects.Burst(t,"boost",-1,48,0,1,4,.15f,.7f,55,120,100,7,0,1,1);
            }
            else
            {
                fx.StrokeTo("Molten mantle",Vector3.forward*Jet,7.5f,1.2f,0,Gold,Alpha(new Color(1,.15f,.01f),.4f));
                fx.StrokeTo("Incandescent spear",Vector3.forward*Jet,3.4f,.95f,0,Color.white,Hot);
                for(int i=0;i<15;i++)
                    fx.StrokeTo("Spall",Polar(i*2.4f,2+i*.23f,Jet-i),1.1f,1.05f,0,Hot,Alpha(Gold,.12f));
                for(int i=0;i<8;i++)
                    Smoke(Anchor("Metal vapor",at+direction*i*7,direction,2.5f),5,8,2.3f,new Color(.23f,.2f,.18f),1);
                OrdnanceEffects.Burst(t,"boost",-1,68,0,.8f,4,.25f,1.1f,4,27,115,2,.5f,1.8f,1);
                if(waterDistance>=0) Geyser(at+direction*waterDistance);
            }
            Flash(t,air);
            if(air) K99BAudio.PlayAirburst(t);
            else K99BAudio.PlayApPenetrateAtTarget(target,t);
            fx.Animate(0);
            return fx;
        }
        void Update() {Animate(Age+Time.deltaTime);}
        void Animate(float age)
        {
            Age=age;
            flash.intensity=(flak?49000:12500)*Mathf.Pow(Mathf.Clamp01(1-age/.43f),3);
            core.localScale=Vector3.one*(flak?FlashDiameter*.5f:6)*Mathf.Pow(Mathf.Clamp01(1-age/.4f),2);
            shock.localScale=Vector3.one*(flak?110:38)*Mathf.Clamp01(.1f+age*1.8f);
            if(age>.55f && shock.gameObject.activeSelf) shock.gameObject.SetActive(false);
            foreach(var s in strokes)
            {
                float u=Mathf.Clamp01(age/s.Life);
                if(u>=1) {s.Line.enabled=false;continue;}
                if(s.Line.loop) s.Line.transform.localScale=Vector3.one*(.12f+u);
                else if(s.Travel>0)
                {
                    float travel=Mathf.Clamp01(.06f+age/s.Travel);
                    s.Line.SetPosition(0,s.End*Mathf.Max(0,travel-.33f*(1-u)));
                    s.Line.SetPosition(1,s.End*travel);
                }
                s.Line.startWidth=s.Width*(1-u);
                s.Line.endWidth=s.Line.startWidth*(s.Line.loop?1:s.Travel>0?.72f:.18f);
            }
            if(age>1.21f) enabled=false;
        }
    }

    internal sealed class K99BCoolingFx
    {
        static Material distortion;
        internal static Material Distortion
        {
            get
            {
                if(distortion || !GameEncyclopedia.Current || GameEncyclopedia.Current.aircraft==null) return distortion;
                foreach(var d in GameEncyclopedia.Current.aircraft)
                {
                    if(!d || !d.unitPrefab || d.jsonKey!="UT_Skua") continue;
                    foreach(var r in d.unitPrefab.GetComponentsInChildren<ParticleSystemRenderer>(true))
                        if(r.name.StartsWith("heat_haze_",StringComparison.Ordinal) && r.sharedMaterial)
                            return distortion=r.sharedMaterial;
                }
                return null;
            }
        }
        readonly List<ParticleSystem> jets=new List<ParticleSystem>(88);
        bool on;
        // Stretch only the radiator animation. Preserve recoil, loader and door timings.
        internal static float CoolingFrame(float f)
        {
            if(f<10) return 1+(f-1)*21/9;
            if(f<70) return 22+(f-10)*48/60;
            if(f<170) return 70+(f-70)*87/100;
            return 157+(f-170)*23/10;
        }
        internal static bool Active(float frame,float heat,bool healthy)
        {return healthy && frame>1 && heat>.25f;}
        internal const float JetSpeed=4.2f, Turn=.45f, Lifetime=2.6f, Rise=7.2f, Tilt=.35f;
        internal static readonly string[] Walls={"Port","Stbd","Fwd","Aft"};
        internal static readonly Vector3[] Normals={Vector3.right,Vector3.left,Vector3.back,Vector3.forward};
        internal static Vector3 Outlet(Vector3 pivot,Vector3 normal)
        {
            var p=pivot+normal*.88f;
            p.x=Math.Max(-5.4f,Math.Min(5.4f,p.x));
            return p;
        }
        internal static string Bank(int wall,int i)
        {
            return "DEF_Rad_Wall_"+Walls[wall]+"_V"+i.ToString(wall<2?"00":"0");
        }
        internal K99BCoolingFx(K99BBossController b) { BuildWellEmitters(b); }
        void BuildWellEmitters(K99BBossController b)
        {
            for(int wall=0;wall<4;wall++)
                for(int i=1;i<=(wall<2?14:8);i++)
                {
                    var normal=Normals[wall];
                    var pivot=b.Model.InverseTransformPoint(b.Rig[Bank(wall,i)].position);
                    var at=Outlet(pivot,normal);
                    Add(b.Model,at,normal,false);
                    Add(b.Model,at,normal,true);
                }
        }
        void Add(Transform parent,Vector3 at,Vector3 normal,bool haze)
        {
            var vent=new GameObject(haze?"Convection":"Steam").transform;
            vent.SetParent(parent,false);vent.localPosition=at;
            int rate=haze?5:13;
            var ps=OrdnanceEffects.Burst(vent,"missile_smoke",-1,Mathf.CeilToInt(rate*Lifetime),0,.55f,.95f,Lifetime,Lifetime,0,0,0,.06f,0,1,haze?.08f:.56f,haze);
            if(!ps) return;
            ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            if(haze && Distortion)
            {
                ps.GetComponent<ParticleSystemRenderer>().sharedMaterial=Distortion;
                var sheet=ps.textureSheetAnimation;sheet.enabled=false;
            }
            // Burst defaults to the sea frame. Keep rising particles with the moving well.
            var m=ps.main;m.simulationSpace=ParticleSystemSimulationSpace.Local;
            m.loop=true;m.startColor=haze?new Color(1,.77f,.57f):Color.white;
            var e=ps.emission;e.SetBursts(new ParticleSystem.Burst[0]);e.rateOverTime=rate;
            // Ship axes. The smooth horizontal ease integrates to 2.46 m before vertical rise.
            var v=ps.velocityOverLifetime;v.enabled=true;v.space=ParticleSystemSimulationSpace.Local;
            var drag=AnimationCurve.EaseInOut(0,JetSpeed,Turn,0);
            v.x=new ParticleSystem.MinMaxCurve(normal.x,drag);
            v.z=new ParticleSystem.MinMaxCurve(normal.z,drag);
            v.y=new ParticleSystem.MinMaxCurve(1,AnimationCurve.EaseInOut(0,Tilt,.78f,Rise));
            var size=ps.sizeOverLifetime;size.enabled=true;
            size.size=new ParticleSystem.MinMaxCurve(1,AnimationCurve.EaseInOut(0,1,1,2.8f));
            jets.Add(ps);
        }
        internal void Tick(bool active)
        {
            if(active==on) return;
            on=active;
            foreach(var jet in jets) if(jet)
            {
                if(on) jet.Play();else jet.Stop(true,ParticleSystemStopBehavior.StopEmitting);
            }
        }
    }
}
