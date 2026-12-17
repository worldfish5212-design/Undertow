using System;
using UnityEngine;
using UnityEngine.Rendering;
using Undertow.Content;

namespace Undertow.Boss
{
    // All propagation is visual, in metres relative to the floating origin.
    [DefaultExecutionOrder(31500)]
    internal sealed class K99BShockPulseFx : MonoBehaviour
    {
        const float Travel=2.2f, Lifetime=3.2f, Delay=.22f;
        const HideFlags Private=HideFlags.HideAndDontSave;
        static Material water,foam,film,bubble;
        static Mesh disc,sphere;
        static Vector3[] directions;
        static readonly Color Lip=new Color32(226,242,248,255),Tail=new Color32(111,180,200,255);
        static readonly Color Silver=new Color(.78f,.90f,.96f);
        readonly System.Random random=new System.Random(99048);
        readonly MaterialPropertyBlock tint=new MaterialPropertyBlock();
        MeshRenderer front,echo,refraction,slick,cutoff;
        Mesh primary,secondary;
        Color32[] colors;
        ParticleSystem bubbles,spray;
        Renderer[] boil;
        Light scatter;
        float age,depth,nextEmission;
        bool breached;
        internal float Age {get{return age;}}

        internal static float ShockRadius(float ageSec)
        {
            if(!(ageSec>0)) return 26;
            return 26+514*(float)Math.Pow(Math.Min(1,ageSec/Travel),.60);
        }
        internal static float SurfaceRingRadius(float sphereRadiusM,float sourceDepthM)
        {
            float d=Math.Max(0,sourceDepthM);
            if(!(sphereRadiusM>d) || float.IsInfinity(sphereRadiusM)) return 0;
            return (float)Math.Sqrt((double)sphereRadiusM*sphereRadiusM-(double)d*d);
        }
        internal static float SurfaceSprayScale(float sourceDepthM)
        {
            if(!(sourceDepthM<130)) return 0;
            float t=Math.Max(0,sourceDepthM)/130;
            return (1-t)*(1-t)*(1+2*t);
        }
        internal static float FrontOpacity(float normalizedAge)
        {
            if(!(normalizedAge>0 && normalizedAge<1)) return 0;
            float t=Math.Min(1,normalizedAge*16),u=1-normalizedAge;
            return t*t*(3-2*t)*u*u;
        }

        // Sprites/Default has Cull Off, ZWrite Off and premultiplied alpha.
        // Hold a fixed set of immutable materials and textures across pulses.
        static Material Pattern(string name,int size,int queue,Func<float,float,Color> sample)
        {
            var tex=new Texture2D(size,size,TextureFormat.RGBA32,true){
                name=name,hideFlags=Private,wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color32[size*size];
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
                pixels[y*size+x]=sample((x+.5f)*2/size-1,(y+.5f)*2/size-1);
            tex.SetPixels32(pixels);tex.Apply(true,true);
            return new Material(Shader.Find("Sprites/Default")){
                name=name,hideFlags=Private,mainTexture=tex,renderQueue=queue};
        }
        static float Bell(float x){return Mathf.Exp(-x*x);}
        static void Materials()
        {
            if(!water)
                water=Pattern("Acoustic density",256,3010,(x,y)=>{
                    float n=Mathf.PerlinNoise(x*15+23,y*22+30);
                    float ripple=Mathf.Sin(91*y+7*n+2*Mathf.Cos(19*x));
                    return new Color(1,1,1,.48f+.49f*n+.15f*ripple);
                });
            if(!bubble)
                bubble=Pattern("Cavitation",32,3011,(x,y)=>{
                    float r=Mathf.Sqrt(x*x+y*y);
                    return new Color(1,1,1,.38f*Bell(r*1.8f)+(.46f+.34f*y)*Bell((r-.61f)*5));
                });
            if(!film)
                film=Pattern("Sea slick",256,3012,(x,y)=>{
                    float r=Mathf.Sqrt(x*x+y*y);
                    float glint=Mathf.PerlinNoise(8*x+17,36*y+40);
                    return new Color(.08f+.12f*glint,.17f+.15f*glint,.22f+.17f*glint,
                        (.3f+.52f*r)*(1-Mathf.SmoothStep(0,1,(r-.89f)*10)));
                });
            if(!foam)
                foam=Pattern("Aerated cutoff",512,3013,(x,y)=>{
                    float r=Mathf.Sqrt(x*x+y*y);
                    if(r<.66f || r>1) return Color.clear;
                    float n=Mathf.PerlinNoise(14*x+19,14*y+19);
                    float f=Mathf.PerlinNoise(75*x+80,75*y+80);
                    float d=r-.921f+.048f*(n-.5f)+.024f*(f-.5f);
                    float a=.85f*Bell(d/.024f)+.48f*Bell((d+.053f)/.068f);
                    return new Color(.91f,.97f,1,a*(.18f+.83f*f+.35f*n)*Mathf.Clamp01((1-r)*30));
                });
        }

        static Mesh Sphere()
        {
            if(sphere) return sphere;
            const int cols=128,rows=64;
            directions=new Vector3[(cols+1)*(rows+1)];
            var uv=new Vector2[directions.Length];
            var indices=new int[cols*rows*6];
            int k=0;
            for(int j=0;j<=rows;j++) for(int i=0;i<=cols;i++)
            {
                float v=j/(float)rows,lat=(v-.5f)*Mathf.PI,lon=(i%cols)*2*Mathf.PI/cols;
                int a=j*(cols+1)+i,b=a+cols+1;
                directions[a]=new Vector3(Mathf.Cos(lon)*Mathf.Cos(lat),Mathf.Sin(lat),Mathf.Sin(lon)*Mathf.Cos(lat));
                uv[a]=new Vector2(i/(float)cols,v);
                if(i==cols || j==rows) continue;
                indices[k++]=a;indices[k++]=b;indices[k++]=a+1;
                indices[k++]=b;indices[k++]=b+1;indices[k++]=a+1;
            }
            sphere=new Mesh{name="Acoustic sphere",hideFlags=Private,vertices=directions,
                normals=directions,uv=uv,triangles=indices};
            sphere.RecalculateTangents();
            return sphere;
        }
        static Mesh SurfaceDisc()
        {
            // Unit radius in XZ. The two soft radial masks define the visible edges.
            if(!disc) disc=new Mesh{name="Acoustic waterline",hideFlags=Private,
                vertices=new[]{new Vector3(-1,0,-1),new Vector3(-1,0,1),new Vector3(1,0,1),new Vector3(1,0,-1)},
                uv=new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right},triangles=new[]{0,1,2,0,2,3}};
            return disc;
        }
        MeshRenderer Layer(string label,Mesh mesh,Material material)
        {
            var go=new GameObject(label);
            go.transform.SetParent(transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();
            r.sharedMaterial=material;r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
            return r;
        }
        void Build(bool charge)
        {
            Materials();
            primary=Instantiate(Sphere());primary.hideFlags=Private;primary.MarkDynamic();
            colors=new Color32[directions.Length];
            front=Layer(charge?"Transducer sheath":"Compression lip",primary,water);
            if(K99BCoolingFx.Distortion)
                refraction=Layer("Optical displacement",primary,K99BCoolingFx.Distortion);
            bubbles=Particles("Microcavitation",bubble,false);
        }
        void OnDestroy()
        {
            if(primary) Destroy(primary);
            if(secondary) Destroy(secondary);
        }
        // Recompute the grazing angle in world space, including inverse scale
        // for the ellipsoid. Both faces use the same optical profile.
        void Shade(MeshRenderer layer,Mesh mesh,Vector3 eye,float alpha,bool charge)
        {
            layer.enabled=alpha>0;
            if(!layer.enabled) return;
            var world=layer.transform.localToWorldMatrix;
            var normal=world.inverse.transpose;
            float sea=Datum.LocalSeaY;
            for(int i=0;i<directions.Length;i++)
            {
                var p=world.MultiplyPoint3x4(directions[i]);
                if(p.y>=sea){colors[i]=Color.clear;continue;}
                var n=normal.MultiplyVector(directions[i]).normalized;
                float mu=Mathf.Abs(Vector3.Dot(n,(eye-p).normalized));
                float lip=Bell(mu*6.8f);
                var c=charge?Silver:Color.Lerp(Tail,Lip,lip);
                c.a=alpha*(.009f+.20f*Bell(mu*2.9f)+.68f*lip)*Mathf.Clamp01((sea-p.y)*.15f);
                colors[i]=c;
            }
            mesh.colors32=colors;
        }

        ParticleSystem Particles(string label,Material mat,bool surface)
        {
            var go=new GameObject(label);go.SetActive(false);go.transform.SetParent(transform,false);
            var ps=go.AddComponent<ParticleSystem>();
            var m=ps.main;m.playOnAwake=false;m.maxParticles=surface?1500:6500;
            m.simulationSpace=ParticleSystemSimulationSpace.Local;
            m.gravityModifier=surface?.85f:0;
            var shape=ps.shape;shape.enabled=false;
            var emission=ps.emission;emission.enabled=false;
            if(surface && mat!=bubble)
            {
                var sheet=ps.textureSheetAnimation;sheet.enabled=true;
                sheet.numTilesX=2;sheet.numTilesY=2;sheet.startFrame=.755f;sheet.frameOverTime=0;
            }
            if(!surface)
            {
                var drag=ps.limitVelocityOverLifetime;drag.enabled=true;drag.drag=5;
                var rise=ps.forceOverLifetime;rise.enabled=true;rise.y=3.6f;
            }
            var fade=ps.colorOverLifetime;fade.enabled=true;
            var g=new Gradient();
            g.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(.74f,.34f),new GradientAlphaKey(0,1)});
            fade.color=g;
            var renderer=go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial=mat;renderer.maxParticleSize=.08f;
            go.SetActive(true);ps.Play();
            return ps;
        }
        float Rand(){return (float)random.NextDouble();}
        void Nucleate(float t)
        {
            float a=Rand()*Mathf.PI*1.18f-.09f;
            var n=new Vector3(Mathf.Cos(a),-Mathf.Sin(a),0);
            var p=n*(12+4*Rand())+Vector3.forward*((Rand()-.5f)*86);
            var v=n*(1+Rand()*6*t)+Vector3.forward*((Rand()-.5f)*7*t);
            bubbles.Emit(new ParticleSystem.EmitParams{position=p,velocity=v,startLifetime=.45f+Rand()*.7f,
                startSize=.13f+Rand()*.45f,startColor=new Color(.87f,.95f,1,.32f+.36f*t)},1);
        }
        internal static K99BShockPulseFx Charge(Transform model,float elapsed)
        {
            var fx=new GameObject("K99B acoustic charge").AddComponent<K99BShockPulseFx>();
            fx.transform.SetParent(model,false);
            fx.age=fx.nextEmission=elapsed;
            fx.Build(true);
            fx.scatter=fx.gameObject.AddComponent<Light>();
            fx.scatter.type=LightType.Point;fx.scatter.range=44;fx.scatter.color=Silver;fx.scatter.intensity=0;
            fx.Animate();
            Destroy(fx.gameObject,Mathf.Max(.001f,K99BScreen.ChargeDuration-elapsed));
            return fx;
        }
        internal static void Play(Vector3 at)
        {
            var wave=new GameObject("K99B pressure front").AddComponent<K99BShockPulseFx>();
            if(Datum.origin) wave.transform.SetParent(Datum.origin,false);
            wave.transform.position=at;
            wave.depth=Mathf.Max(0,Datum.LocalSeaY-at.y);
            wave.Build(false);
            wave.secondary=Instantiate(Sphere());wave.secondary.hideFlags=Private;wave.secondary.MarkDynamic();
            wave.echo=wave.Layer("Rarefaction",wave.secondary,water);
            // A virtual source above the plane sends the visible cap downwards.
            wave.echo.transform.localPosition=Vector3.up*(2*wave.depth);
            wave.slick=wave.Layer("Capillary slick",SurfaceDisc(),film);
            wave.cutoff=wave.Layer("Foam cutoff",SurfaceDisc(),foam);
            wave.spray=wave.Particles("Surface aeration",StoreWake.Surface("water_splash")??bubble,true);
            wave.spray.transform.localPosition=Vector3.up*(Datum.LocalSeaY-at.y+.28f);
            wave.Animate();
            Destroy(wave.gameObject,Lifetime);
        }

        void Wake(float t)
        {
            float r=ShockRadius(t),s=SurfaceRingRadius(r,depth);
            // Stratify by emission time so long frames leave no empty bands.
            for(int i=0;i<76;i++)
            {
                float y=2*Rand()-1,a=Rand()*2*Mathf.PI,h=Mathf.Sqrt(1-y*y);
                var n=new Vector3(h*Mathf.Cos(a),y,h*Mathf.Sin(a));
                var p=n*(r*(.87f+.127f*Rand()));
                if(p.y>depth-2) continue;
                bubbles.Emit(new ParticleSystem.EmitParams{position=p,velocity=n*(5+Rand()*10),
                    startSize=.18f+Rand()*.89f,startLifetime=.38f+.61f*Rand(),
                    startColor=new Color(.85f,.94f,1,.7f*(1-t/Travel))},1);
            }
            if(s<=0) return;
            float strength=SurfaceSprayScale(depth);
            if(!breached && strength>0)
            {
                breached=true;
                var dome=new GameObject("Surface boil").transform;
                dome.SetParent(transform,false);dome.localPosition=spray.transform.localPosition;
                dome.localRotation=Quaternion.LookRotation(Vector3.up,Vector3.forward);
                OrdnanceEffects.Burst(dome,"water_splash",3,96,0,9,23,.95f,2.2f,
                    8*strength,34*strength,68,34,.8f,1.6f,.42f*strength);
                OrdnanceEffects.Burst(dome,"water_splash",0,54,0,5,14,.8f,1.5f,
                    4*strength,17*strength,55,46,1,1.4f,.53f*strength,true);
                boil=dome.GetComponentsInChildren<Renderer>();
            }
            for(int i=0;i<25;i++)
            {
                float a=Rand()*2*Mathf.PI;
                var dir=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                spray.Emit(new ParticleSystem.EmitParams{position=dir*(s*(.96f+.04f*Rand())),
                    velocity=dir*(4+Rand()*6)+Vector3.up*(2+Rand()*9*strength),
                    startSize=3+8*Rand(),startLifetime=.09f+.17f*Rand(),
                    startColor=new Color(.94f,.98f,1,(.11f+.35f*strength)*(1-t/Travel))},1);
            }
        }
        void Waterline(MeshRenderer r,float size,float lift,float opacity)
        {
            r.enabled=size>0 && opacity>0;
            if(!r.enabled) return;
            r.transform.localPosition=Vector3.up*(Datum.LocalSeaY-transform.position.y+lift);
            r.transform.localScale=new Vector3(size,1,size);
            tint.SetColor("_Color",new Color(1,1,1,opacity));r.SetPropertyBlock(tint);
        }
        void LateUpdate(){age+=Time.deltaTime;Animate();}
        void Animate()
        {
            var manager=SceneSingleton<CameraStateManager>.i;
            if(!manager || !manager.mainCamera) return;
            var eye=manager.mainCamera.transform.position;
            bool wet=eye.y<Datum.LocalSeaY;
            float opacity;
            if(scatter)
            {
                float t=Mathf.Clamp01(age/K99BScreen.ChargeDuration);
                float pulse=.5f+.5f*Mathf.Sin(2*Mathf.PI*(1.5f*age+2*age*age));
                float contract=Mathf.SmoothStep(0,1,(age-K99BScreen.ChargeDuration+.18f)/.18f);
                front.transform.localScale=new Vector3(20,18,45)*(1+.04f*pulse-.23f*contract);
                opacity=t*(.21f+.21f*pulse);
                scatter.intensity=6*t*t*(.85f+.15f*pulse);
                while(nextEmission<=age){Nucleate(t);nextEmission+=1/(110+1280*t*t);}
            }
            else
            {
                while(nextEmission<=age && nextEmission<Travel){Wake(nextEmission);nextEmission+=.0125f;}
                float radius=ShockRadius(age),s=SurfaceRingRadius(radius,depth);
                front.transform.localScale=Vector3.one*radius;
                opacity=.69f*FrontOpacity(age/Travel);
                echo.transform.localScale=Vector3.one*ShockRadius(age-Delay);
                Shade(echo,secondary,eye,wet?.16f*FrontOpacity((age-Delay)/Travel):0,false);
                float surface=wet?0:FrontOpacity(age/Lifetime);
                Waterline(slick,s,.16f,.85f*surface);
                Waterline(cutoff,s/.921f,.28f,(.31f+.69f*SurfaceSprayScale(depth))*surface);
                spray.GetComponent<ParticleSystemRenderer>().enabled=!wet;
                if(boil!=null) foreach(var r in boil) if(r) r.enabled=!wet;
            }
            Shade(front,primary,eye,wet?opacity:0,scatter);
            if(refraction)
            {
                refraction.enabled=front.enabled;
                refraction.transform.localScale=front.transform.localScale*.998f;
            }
            bubbles.GetComponent<ParticleSystemRenderer>().enabled=wet;
        }
    }
}
