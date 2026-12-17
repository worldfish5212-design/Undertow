using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Undertow.Helm;

namespace Undertow.Display
{
    internal struct UnderwaterState
    {
        internal Color Fog,Zenith,Nadir,SunTint,Snow;
        internal float Density,Sun,Shadow,Ambient,Reflection,Fill,SnowAlpha;
    }

    // All colours in the reference table are sRGB. Keep evaluation independent
    // of native Mathf colour conversions so the same curves run on the desktop CLR.
    [DefaultExecutionOrder(32000)]
    internal sealed class UnderwaterAtmosphere : MonoBehaviour
    {
        static readonly float[] AnchorDepth={.5f,15,40,100,200,300,400};
        static readonly float[] Density={.0095f,.0105f,.012f,.0145f,.0165f,.018f,.019f};
        static readonly int[] FogHex={0x2C7A96,0x22688A,0x1A5574,0x123C55,0x0C2636,0x0A1A25,0x070F16};
        static readonly int[] ZenithHex={0x6FC3D8,0x4FA6C2,0x367F9D,0x1E5470,0x0F2D3F,0x0A1A25,0x070F16};
        static readonly int[] NadirHex={0x174C66,0x123F58,0x0E3249,0x0A2333,0x071821,0x050F16,0x03090E};
        static Color RGB(int n) {return new Color((n>>16)/255f,((n>>8)&255)/255f,(n&255)/255f);}
        static float Linear(float x) {return x<=.04045f?x/12.92f:(float)Math.Pow((x+.055)/1.055,2.4);}
        static float Gamma(float x) {return x<=.0031308f?12.92f*x:(float)(1.055*Math.Pow(x,1/2.4)-.055);}
        static Color Linear(Color c) {return new Color(Linear(c.r),Linear(c.g),Linear(c.b),c.a);}
        static Color Gamma(Color c) {return new Color(Gamma(c.r),Gamma(c.g),Gamma(c.b),c.a);}
        static float Smooth(float a,float b,float d)
        {
            float t=Math.Max(0,Math.Min(1,(d-a)/(b-a)));
            // Quintic smootherstep, evaluated in double to keep the tails monotone.
            double u=t;
            return (float)(u*u*u*(10+u*(6*u-15)));
        }
        static float SoftMin(float a,float b,float width)
        {
            float h=Math.Max(0,width-Math.Abs(a-b));
            return Math.Min(a,b)-h*h/(4*width);
        }
        internal static float Veil(float depth)
        {
            return .32f*(1-(float)Math.Exp(-Math.Max(0,depth)/64))+.14f*Smooth(0,300,depth);
        }
        internal static float SurfaceAlpha(float depth)
        {
            return .91f*Smooth(0,1.5f,depth)*(1-Smooth(0,145,depth));
        }
        internal static float DomeRadius(float density,float farClip)
        {
            return SoftMin(2.6f/density,.9f*farClip,.08f*farClip);
        }
        // Concentrate samples near the eye where each change in contrast is most visible.
        internal const int LayerCount=18;
        internal static float LayerRadius(int i)
        {
            return .12f+.84f*(float)((Math.Exp(.95*i/(LayerCount-1))-1)/(Math.Exp(.95)-1));
        }
        internal static float LayerOpacity(int i)
        {
            // Integrate an increasing extinction coefficient. The clear near
            // field eases into the same squared-distance law as legacy fog.
            double r=LayerRadius(i),previous=i==0?.08:LayerRadius(i-1);
            return 1-(float)Math.Exp(-4.1*(r*r-previous*previous));
        }
        internal static bool MaskEffect(float relativeY,float distanceSquared,float radius)
        {
            return relativeY> -1.8f || distanceSquared>radius*radius;
        }
        static Color Blend(Color a,Color b,float t)
        {
            return t<=0?a:t>=1?b:Gamma(Color.Lerp(Linear(a),Linear(b),t));
        }
        static Color Sample(int[] table,int i,float t) {return Blend(RGB(table[i]),RGB(table[i+1]),t);}
        internal static UnderwaterState Evaluate(float cameraDepthM,float orbitDistanceM)
        {
            float d=Math.Max(0,cameraDepthM);
            int i=0;
            while(i<AnchorDepth.Length-2 && d>=AnchorDepth[i+1]) i++;
            float t=Smooth(AnchorDepth[i],AnchorDepth[i+1],d);
            // Cubic interpolation keeps the maximum density slope below .00012/m.
            float u=Math.Max(0,Math.Min(1,(d-AnchorDepth[i])/(AnchorDepth[i+1]-AnchorDepth[i])));
            float rho=Density[i]+(Density[i+1]-Density[i])*(u*u*(3-2*u));
            float deep=Smooth(0,300,d);
            var fog=Sample(FogHex,i,t);
            return new UnderwaterState {
                Fog=fog,Zenith=Blend(Sample(ZenithHex,i,t),fog,Smooth(180,250,d)),Nadir=Sample(NadirHex,i,t),
                Density=orbitDistanceM>0?-SoftMin(-.004f,-SoftMin(rho,1.6f/orbitDistanceM,.0006f),.0004f):rho,
                Sun=BlendSun(d),
                SunTint=Color.Lerp(Linear(RGB(0xD2ECF4)),Linear(RGB(0x4F7E98)),deep),
                Shadow=1-.75f*Smooth(0,120,d),Reflection=1-.85f*Smooth(0,150,d),
                Ambient=1.25f+.35f*Smooth(0,100,d)+.2f*Smooth(100,300,d),Fill=.12f*Smooth(60,250,d),
                Snow=Blend(RGB(0xBFE3EE),RGB(0x6E95A8),deep),SnowAlpha=.2f-.08f*deep
            };
        }
        static float BlendSun(float depth)
        {
            float light=-SoftMin(-.06f,-.62f*(float)Math.Exp((1-depth)/146),.01f);
            return light+(1-light)*(1-Smooth(0,1,depth));
        }
        internal static UnderwaterState SmoothState(UnderwaterState a,UnderwaterState b,float dt)
        {
            float t=1-(float)Math.Exp(-dt/.25f);
            a.Fog=Blend(a.Fog,b.Fog,t);a.Zenith=Blend(a.Zenith,b.Zenith,t);a.Nadir=Blend(a.Nadir,b.Nadir,t);
            a.SunTint=Color.Lerp(a.SunTint,b.SunTint,t);a.Snow=Blend(a.Snow,b.Snow,t);
            a.Density+=(b.Density-a.Density)*t;a.Sun+=(b.Sun-a.Sun)*t;a.Shadow+=(b.Shadow-a.Shadow)*t;
            a.Ambient+=(b.Ambient-a.Ambient)*t;a.Reflection+=(b.Reflection-a.Reflection)*t;
            a.Fill+=(b.Fill-a.Fill)*t;a.SnowAlpha+=(b.SnowAlpha-a.SnowAlpha)*t;
            return a;
        }
        internal static Color DomeColor(UnderwaterState s,float y)
        {
            return Blend(s.Fog,y>=0?s.Zenith:s.Nadir,Smooth(0,1,Math.Abs(y)));
        }
        internal static bool Wet(bool submerged,float depth,bool scope)
        {
            return !scope && (submerged?depth>-.05f:depth>.05f);
        }

        // One dispatch path for application and exact restoration. Tests use a
        // recording sink in place of the native camera, light and RenderSettings.
        internal interface IView
        {
            void Fog(bool enabled,FogMode mode,Color color,float density,float start,float end);
            void Ambient(AmbientMode mode,Color light,Color sky,Color equator,Color ground,float intensity,float reflection);
            void Clear(CameraClearFlags flags,Color background);
            void Sun(float intensity,Color color,float strength);
        }
        internal struct VanillaState
        {
            internal bool Fog;
            internal FogMode Mode;
            internal Color FogColor,Light,Sky,Equator,Ground,Background,SunColor;
            internal float Density,Start,End,Intensity,Reflection,SunIntensity,Strength;
            internal AmbientMode Ambient;
            internal CameraClearFlags Flags;
            internal Camera Camera;
            internal Light Sun;
            internal Material Skybox;

            internal static VanillaState Capture(Camera cam,Light sun)
            {
                var v=new VanillaState {
                    Camera=cam,Sun=sun,Skybox=RenderSettings.skybox,
                    Fog=RenderSettings.fog,Mode=RenderSettings.fogMode,FogColor=RenderSettings.fogColor,
                    Density=RenderSettings.fogDensity,Start=RenderSettings.fogStartDistance,End=RenderSettings.fogEndDistance,
                    Ambient=RenderSettings.ambientMode,Light=RenderSettings.ambientLight,Sky=RenderSettings.ambientSkyColor,
                    Equator=RenderSettings.ambientEquatorColor,Ground=RenderSettings.ambientGroundColor,
                    Intensity=RenderSettings.ambientIntensity,Reflection=RenderSettings.reflectionIntensity,
                    Flags=cam.clearFlags,Background=cam.backgroundColor
                };
                if(sun) {v.SunIntensity=sun.intensity;v.SunColor=sun.color;v.Strength=sun.shadowStrength;}
                return v;
            }
            internal void Restore(IView view)
            {
                view.Fog(Fog,Mode,FogColor,Density,Start,End);
                view.Ambient(Ambient,Light,Sky,Equator,Ground,Intensity,Reflection);
                view.Clear(Flags,Background);
                view.Sun(SunIntensity,SunColor,Strength);
            }
            internal void Apply(IView view,UnderwaterState s,float entry)
            {
                Color fog=Blend(FogColor,s.Fog,entry);
                view.Fog(true,FogMode.ExponentialSquared,fog,Density+(s.Density-Density)*entry,Start,End);
                var ambient=Linear(s.Fog)*s.Ambient;
                ambient.a=1;
                view.Ambient(AmbientMode.Flat,ambient,ambient,Equator,Ground,1,Reflection*s.Reflection);
                view.Clear(CameraClearFlags.SolidColor,fog);
                view.Sun(SunIntensity*s.Sun,Gamma(Linear(SunColor)*s.SunTint),Strength*s.Shadow);
            }
        }

        sealed class SceneView : IView
        {
            internal Camera Camera;
            internal Light MainSun;
            public void Fog(bool enabled,FogMode mode,Color color,float density,float start,float end)
            {
                RenderSettings.fog=enabled;RenderSettings.fogMode=mode;RenderSettings.fogColor=color;
                RenderSettings.fogDensity=density;RenderSettings.fogStartDistance=start;RenderSettings.fogEndDistance=end;
            }
            public void Ambient(AmbientMode mode,Color light,Color sky,Color equator,Color ground,float intensity,float reflection)
            {
                RenderSettings.ambientMode=mode;
                RenderSettings.ambientLight=light;RenderSettings.ambientSkyColor=sky;
                RenderSettings.ambientEquatorColor=equator;RenderSettings.ambientGroundColor=ground;
                RenderSettings.ambientIntensity=intensity;RenderSettings.reflectionIntensity=reflection;
            }
            public void Clear(CameraClearFlags flags,Color background)
            {
                if(Camera) {Camera.clearFlags=flags;Camera.backgroundColor=background;}
            }
            public void Sun(float intensity,Color color,float strength)
            {
                if(MainSun) {MainSun.intensity=intensity;MainSun.color=color;MainSun.shadowStrength=strength;}
            }
        }

        internal static bool Submerged {get;private set;}
        internal static float OrbitHint;
        static UnderwaterAtmosphere instance;
        readonly SceneView view=new SceneView();
        VanillaState vanilla;
        UnderwaterState current;
        float elapsed;
        int lastFrame=-1,scene;
        Camera airCamera,auxiliary;
        bool resumeMain;
        Color airColor;
        float airDensity;
        Material airSky;

        // Aliases are common (the same particle renderer may also be a child).
        // Only the first observation owns the restore bit, including an existing true.
        internal sealed class SkyMask<T>
        {
            readonly Dictionary<T,bool> saved=new Dictionary<T,bool>();
            readonly Func<T,bool> read;
            readonly Action<T,bool> write;
            internal SkyMask(Func<T,bool> get,Action<T,bool> set) {read=get;write=set;}
            internal void Hide(T item)
            {
                if(!saved.ContainsKey(item)) saved.Add(item,read(item));
                write(item,true);
            }
            internal bool Owns(T item) { return saved.ContainsKey(item); }
            internal void Release(T item)
            {
                bool value;
                if(saved.TryGetValue(item,out value)) { write(item,value); saved.Remove(item); }
            }
            internal void Restore()
            {
                foreach(var pair in saved) write(pair.Key,pair.Value);
                saved.Clear();
            }
        }
        readonly SkyMask<Renderer> sky=new SkyMask<Renderer>(r=>r.forceRenderingOff,
            (r,value)=>{if(r && r.forceRenderingOff!=value) r.forceRenderingOff=value;});
        readonly List<Renderer> skyParts=new List<Renderer>();
        LevelInfo skyLevel;
        CloudLayer fallback;
        float nextLookup;
        static class SkyFields
        {
            internal static readonly System.Reflection.FieldInfo Layer=AccessTools.Field(typeof(LevelInfo),"cloudLayer");
            internal static readonly System.Reflection.FieldInfo[] Parts=Array.ConvertAll(
                new[]{"cloudRenderer","cloudSystem","distantCloudSystem","flyThroughSystem"},
                name=>AccessTools.Field(typeof(CloudLayer),name));
        }
        void HideSky(GameObject root)
        {
            if(!root) return;
            root.GetComponentsInChildren(true,skyParts);
            foreach(var r in skyParts) if(r) sky.Hide(r);
            skyParts.Clear();
        }
        void SuppressSky()
        {
            var level=NetworkSceneSingleton<LevelInfo>.i;
            if(!ReferenceEquals(level,skyLevel))
            {
                sky.Restore();
                skyLevel=level;fallback=null;nextLookup=0;
            }
            var layer=level && SkyFields.Layer!=null?SkyFields.Layer.GetValue(level) as CloudLayer:null;
            if(!layer)
            {
                if(!fallback && Time.unscaledTime>=nextLookup)
                {
                    fallback=FindFirstObjectByType<CloudLayer>();
                    nextLookup=Time.unscaledTime+.25f;
                }
                layer=fallback;
            }
            if(layer)
            {
                HideSky(layer.gameObject);
                foreach(var field in SkyFields.Parts)
                {
                    var part=field!=null?field.GetValue(layer) as Component:null;
                    if(part && !part.transform.IsChildOf(layer.transform)) HideSky(part.gameObject);
                }
            }
            if(level) {HideSky(level.starfield);HideSky(level.sunObject);HideSky(level.moonObject);}
        }

        readonly SkyMask<Renderer> particles=new SkyMask<Renderer>(r=>r.forceRenderingOff,
            (r,off)=>{if(r && r.forceRenderingOff!=off) r.forceRenderingOff=off;});
        readonly SkyMask<Behaviour> emitters=new SkyMask<Behaviour>(b=>!b.enabled,
            (b,off)=>{if(b && b.enabled==off) b.enabled=!off;});
        static readonly Type flareType=Type.GetType("UnityEngine.Rendering.LensFlareComponentSRP, Unity.RenderPipelines.Core.Runtime");
        readonly List<Renderer> particleList=new List<Renderer>();
        readonly List<Behaviour> emitterList=new List<Behaviour>();
        float nextScan;
        // Only refresh membership periodically. Avoid toggling lights/flare registrations
        // on each scan and recover pooled components even when they become inactive.
        readonly HashSet<Renderer> surfaceParts=new HashSet<Renderer>();
        void Collect<T>() where T:Renderer
        {
            foreach(var r in FindObjectsByType<T>(UnityEngine.FindObjectsSortMode.InstanceID))
            {
                if(sky.Owns(r) || r.transform.IsChildOf(effects.transform)) continue;
                particleList.Add(r);
                if(r.transform.position.y>=Datum.LocalSeaY-1.8f) continue;
                var owner=r.GetComponentInParent<Unit>();
                if(owner && (owner is Aircraft || owner is Missile ||
                    (owner is Ship && !owner.GetComponent<Platform.SubmarinePlatform>())) &&
                    owner.transform.position.y>Datum.LocalSeaY-1.8f) surfaceParts.Add(r);
            }
        }
        void ScanEffects()
        {
            foreach(var r in particleList) if(!r || !r.gameObject.activeInHierarchy || sky.Owns(r)) particles.Release(r);
            foreach(var b in emitterList) if(!b || !b.gameObject.activeInHierarchy) emitters.Release(b);
            particleList.Clear();emitterList.Clear();surfaceParts.Clear();
            Collect<ParticleSystemRenderer>();Collect<TrailRenderer>();Collect<LineRenderer>();
            foreach(var l in FindObjectsByType<Light>(UnityEngine.FindObjectsSortMode.InstanceID))
                if(l!=fill && l!=vanilla.Sun && l.type!=LightType.Directional) emitterList.Add(l);
            if(flareType!=null) foreach(Behaviour b in FindObjectsByType(flareType,FindObjectsSortMode.InstanceID)) emitterList.Add(b);
            nextScan=Time.unscaledTime+.15f;
        }
        static bool Hidden(Transform t,Vector3 eye,float radius)
        {
            var p=t.position;
            return MaskEffect(p.y-Datum.LocalSeaY,(p-eye).sqrMagnitude,radius);
        }
        void SuppressEffects(Vector3 eye,float radius)
        {
            if(Time.unscaledTime>=nextScan) ScanEffects();
            foreach(var r in particleList) if(r)
            {
                if(Hidden(r.transform,eye,radius) || surfaceParts.Contains(r)) particles.Hide(r);
                else particles.Release(r);
            }
            foreach(var b in emitterList) if(b)
            {
                if(Hidden(b.transform,eye,radius)) emitters.Hide(b);
                else emitters.Release(b);
            }
        }

        internal static void Install(GameObject host,Harmony harmony)
        {
            if(Application.isBatchMode) return;
            harmony.Patch(AccessTools.Method(typeof(MushroomCloud),"Start"),
                prefix:new HarmonyMethod(typeof(UnderwaterAtmosphere),"RegisterBlast"));
            harmony.Patch(AccessTools.Method(typeof(CameraStateManager),"LateUpdate"),
                new HarmonyMethod(typeof(UnderwaterAtmosphere),"BeforeCamera"),
                new HarmonyMethod(typeof(UnderwaterAtmosphere),"AfterCamera"));
            host.AddComponent<UnderwaterAtmosphere>();
        }

        // Stock and Undertow warheads share these three effects. Their emissive meshes
        // (including the shock disc) composite after fog, independently of particles.
        static void RegisterBlast(MushroomCloud __instance)
        {
            if(!instance || !NuclearView.Matches(__instance.name)) return;
            instance.blasts.Add(new NuclearView(__instance));
        }
        readonly List<NuclearView> blasts=new List<NuclearView>();
        Camera blastCamera;
        void RestoreBlasts()
        {
            blastCamera=null;
            for(int i=blasts.Count-1;i>=0;i--){
                blasts[i].Restore();
                if(!blasts[i].Cloud){blasts[i].Dispose();blasts.RemoveAt(i);}
            }
        }
        // The stock LateUpdate runs the active camera state, then on crossing
        // zero overwrites just these three values (including density = .05).
        // Preserve them before the switch, including a slow crossing of the deadband.
        static void BeforeCamera(CameraStateManager __instance,bool ___underwater)
        {
            if(!instance || Submerged || ___underwater || __instance!=SceneSingleton<CameraStateManager>.i) return;
            instance.airCamera=__instance.mainCamera;
            instance.airColor=RenderSettings.fogColor;
            instance.airDensity=RenderSettings.fogDensity;
            instance.airSky=RenderSettings.skybox;
        }
        // A wave can cross the stock zero threshold and recede without ever
        // crossing our 5 cm threshold. Do not leave the stock .05 fog in air.
        static void AfterCamera(CameraStateManager __instance,bool ___underwater)
        {
            if(!instance || Submerged || !___underwater || !instance.airCamera ||
                instance.airCamera!=__instance.mainCamera || !Datum.origin ||
                Datum.LocalSeaY-instance.airCamera.transform.position.y>.05f) return;
            RenderSettings.fogColor=instance.airColor;
            RenderSettings.fogDensity=instance.airDensity;
            if(RenderSettings.skybox!=instance.airSky) RenderSettings.skybox=instance.airSky;
        }
        void OnEnable()
        {
            instance=this;
            Camera.onPreCull+=Render;
            Camera.onPostRender+=FinishCamera;
            RenderPipelineManager.endCameraRendering+=EndCamera;
            RenderPipelineManager.beginCameraRendering+=BeginCamera;
            SceneManager.sceneUnloaded+=Unloaded;
            SceneManager.activeSceneChanged+=Changed;
        }
        void OnDisable()
        {
            Camera.onPreCull-=Render;
            Camera.onPostRender-=FinishCamera;
            RenderPipelineManager.endCameraRendering-=EndCamera;
            auxiliary=null;resumeMain=false;
            RenderPipelineManager.beginCameraRendering-=BeginCamera;
            SceneManager.sceneUnloaded-=Unloaded;
            SceneManager.activeSceneChanged-=Changed;
            Exit(true);
            airCamera=null;instance=null;OrbitHint=0;
        }
        void OnDestroy()
        {
            Exit(true);DisposeEffects();
            foreach(var blast in blasts) blast.Dispose();
            blasts.Clear();
        }
        void Changed(Scene oldScene,Scene newScene)
        {
            // RenderSettings already belong to the new scene.
            auxiliary=null;resumeMain=false;
            Exit(false);airCamera=null;OrbitHint=0;
        }
        void Unloaded(Scene oldScene)
        {
            if(Submerged && oldScene.handle==scene) Exit(SceneManager.GetActiveScene().handle==scene);
        }
        void LateUpdate()
        {
            var manager=SceneSingleton<CameraStateManager>.i;
            if(!Submerged) return;
            if(!manager || !manager.mainCamera || !manager.mainCamera.isActiveAndEnabled ||
                manager.mainCamera!=vanilla.Camera || !Datum.origin) Exit(true);
        }
        Light Sun(CameraStateManager manager)
        {
            var sun=RenderSettings.sun;
            if(sun && sun!=fill) return sun;
            if(manager.sunLight && manager.sunLight.type==LightType.Directional) return manager.sunLight;
            if(Submerged && vanilla.Sun && vanilla.Sun.isActiveAndEnabled) return vanilla.Sun;
            Light best=null;
            if(Submerged && ReferenceEquals(vanilla.Sun,null)) return null;
            foreach(var l in FindObjectsByType<Light>(UnityEngine.FindObjectsSortMode.InstanceID))
                if(l!=fill && l.isActiveAndEnabled && l.type==LightType.Directional && (!best || l.intensity>best.intensity)) best=l;
            return best;
        }
        void BeginCamera(ScriptableRenderContext context,Camera camera) {Render(camera);}
        void EndCamera(ScriptableRenderContext context,Camera camera) {FinishCamera(camera);}
        void FinishCamera(Camera camera)
        {
            if(camera==blastCamera) RestoreBlasts();
            if(!auxiliary || camera!=auxiliary) return;
            auxiliary=null;
            if(Submerged) Exit(true);
            var manager=SceneSingleton<CameraStateManager>.i;
            bool resume=resumeMain;
            resumeMain=false;
            if(resume && manager && manager.mainCamera) Render(manager.mainCamera);
        }
        void Render(Camera camera)
        {
            var manager=SceneSingleton<CameraStateManager>.i;
            if(!manager || !camera || !Datum.origin) return;
            bool main=camera==manager.mainCamera;
            float depth=Datum.LocalSeaY-camera.transform.position.y;
            if(!main)
            {
                // Scope secondary world views to their render pass. UI, maps,
                // reflection probes and co-located copies need no state switch.
                if(camera.cameraType!=CameraType.Game || camera.orthographic ||
                    (camera.cullingMask & (1<<6))==0 || auxiliary) return;
                if(!Submerged && depth<=0) return;
                if(Submerged && vanilla.Camera && camera.transform.position==vanilla.Camera.transform.position) return;
                auxiliary=camera;
                resumeMain=Submerged;
                if(Submerged) Exit(true);
                if(depth<=0) return;
            }
            var helm=main?manager.currentState as HelmCameraState:null;
            if(main && !Wet(Submerged,depth,helm!=null && helm.PeriscopeView)) {
                Exit(true);
                if(depth>0 && blasts.Count!=0){
                    blastCamera=camera;
                    foreach(var blast in blasts) blast.Draw(camera,depth);
                }
                return;
            }
            Light sun=Sun(manager);
            if(Submerged && (camera!=vanilla.Camera || !ReferenceEquals(sun,vanilla.Sun))) Exit(true);
            var target=Evaluate(depth,main?OrbitHint:0);
            if(!Submerged)
            {
                scene=SceneManager.GetActiveScene().handle;
                vanilla=VanillaState.Capture(camera,sun);
                if(airCamera==camera)
                {
                    vanilla.FogColor=airColor;vanilla.Density=airDensity;vanilla.Skybox=airSky;
                }
                view.Camera=camera;view.MainSun=sun;
                // A cut straight to depth has no surface crossing to blend through.
                current=target;
                elapsed=(!main || depth>=2f) ? .15f : 0;
                Submerged=true;lastFrame=-1;
            }
            if(lastFrame!=Time.frameCount)
            {
                lastFrame=Time.frameCount;
                float dt=Time.unscaledDeltaTime;
                elapsed+=dt;
                current=SmoothState(current,target,dt);
            }
            SuppressSky();
            float entry=Smooth(0,.15f,elapsed);
            vanilla.Apply(view,current,entry);
            var domeState=current;
            domeState.Fog=Blend(vanilla.FogColor,current.Fog,entry);
            Effects(camera,domeState);
            if(depth>0 && blasts.Count!=0){
                blastCamera=camera;
                foreach(var blast in blasts) blast.Draw(camera,depth);
            }
        }
        void Exit(bool globals)
        {
            RestoreBlasts();
            particles.Restore();emitters.Restore();
            particleList.Clear();emitterList.Clear();surfaceParts.Clear();nextScan=0;
            sky.Restore();skyLevel=null;fallback=null;nextLookup=0;
            if(!Submerged) return;
            Submerged=false;
            if(snow) snow.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            if(effects) effects.SetActive(false);
            if(globals && SceneManager.GetActiveScene().handle==scene)
            {
                vanilla.Restore(view);
                if(RenderSettings.skybox!=vanilla.Skybox) RenderSettings.skybox=vanilla.Skybox;
            }
            else
            {
                view.Clear(vanilla.Flags,vanilla.Background);
                view.Sun(vanilla.SunIntensity,vanilla.SunColor,vanilla.Strength);
            }
            view.Camera=null;view.MainSun=null;
            vanilla=default(VanillaState);
        }

        const int Columns=48,Rows=48;
        GameObject effects;
        readonly Transform[] layers=new Transform[LayerCount];
        readonly Material[] veils=new Material[LayerCount];
        Transform dome;
        Mesh sphere;
        Material water,dust,rippleMaterial,scatter;
        Transform haze;
        Texture2D mote,ripples;
        Transform ceiling;
        Mesh disk;
        Vector3[] surfaceGrid,surfacePoints;
        Vector2[] surfaceUV;
        Color[] surfaceTint;
        ParticleSystem snow;
        Light fill;
        Color[] colors;
        float[] heights;
        UnderwaterState last;
        bool painted;

        Transform Child(string label)
        {
            var t=new GameObject(label).transform;
            t.SetParent(effects.transform,false);
            return t;
        }
        static Shader Supported(string name)
        {
            var shader=Shader.Find(name);
            return shader && shader.isSupported?shader:null;
        }
        void BuildDome()
        {
            var shader=Supported("Sprites/Default");
            if(!shader)
            {
                UndertowPlugin.Log.LogWarning("Underwater dome unavailable, using solid fog background");
                return;
            }
            dome=Child("Water column");
            // Some terrain passes ignore fog. Depth-test the opaque limit of
            // the water column after terrain but before transparent particles.
            water=new Material(shader){renderQueue=2501,mainTexture=Texture2D.whiteTexture};
            int size=(Rows+1)*(Columns+1);
            var verts=new Vector3[size];
            var normals=new Vector3[size];
            var indices=new int[Rows*Columns*6];
            heights=new float[size];colors=new Color[size];
            int at=0;
            for(int j=0;j<=Rows;j++)
            {
                float latitude=(j/(float)Rows-.5f)*Mathf.PI;
                float y=Mathf.Sin(latitude),r=Mathf.Cos(latitude);
                for(int i=0;i<=Columns;i++)
                {
                    int k=j*(Columns+1)+i;
                    float angle=(i%Columns)*(2*Mathf.PI/Columns);
                    heights[k]=y;
                    verts[k]=new Vector3(r*Mathf.Cos(angle),y,r*Mathf.Sin(angle));
                    normals[k]=-verts[k];
                    if(i==Columns || j==Rows) continue;
                    int next=k+Columns+1;
                    indices[at++]=k; indices[at++]=k+1; indices[at++]=next;
                    indices[at++]=next; indices[at++]=k+1; indices[at++]=next+1;
                }
            }
            sphere=new Mesh{name="Undertow water",vertices=verts,normals=normals,triangles=indices};
            dome.gameObject.AddComponent<MeshFilter>().sharedMesh=sphere;
            var renderer=dome.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=water;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            // Sprites/Default premultiplies its vertex gradient with tint alpha,
            // uses LEqual, ZWrite Off and One / OneMinusSrcAlpha. Draw far to near.
            for(int i=0;i<LayerCount;i++)
            {
                var layer=layers[i]=Child("Water layer "+i);
                layer.gameObject.AddComponent<MeshFilter>().sharedMesh=sphere;
                var r=layer.gameObject.AddComponent<MeshRenderer>();
                r.sharedMaterial=veils[i]=new Material(water){renderQueue=2502+LayerCount-1-i,
                    color=new Color(1,1,1,LayerOpacity(i))};
                r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
            }
            // Unfogged URP materials need the same blue cast as the water.
            // Reuse the dome's angular gradient for the near scattering pass.
            haze=Child("Water scatter");
            scatter=new Material(water){renderQueue=2503+LayerCount};
            haze.gameObject.AddComponent<MeshFilter>().sharedMesh=sphere;
            var veil=haze.gameObject.AddComponent<MeshRenderer>();
            veil.sharedMaterial=scatter;
            veil.shadowCastingMode=ShadowCastingMode.Off;veil.receiveShadows=false;
            painted=false;
        }
        // A world-aligned underside, fading into the column at grazing angles.
        // Periodic domain warping keeps the small wavelets continuous across tiles.
        void BuildCeiling()
        {
            const int size=512,segments=96,rings=36;
            ripples=new Texture2D(size,size,TextureFormat.RGBA32,true,true);
            ripples.wrapMode=TextureWrapMode.Repeat;
            ripples.filterMode=FilterMode.Trilinear;
            ripples.anisoLevel=4;
            var pixels=new Color32[size*size];
            for(int y=0;y<size;y++) for(int x=0;x<size;x++){
                float u=x*2*Mathf.PI/size,v=y*2*Mathf.PI/size;
                float a=u+.12f*Mathf.Sin(3*v+u)+.05f*Mathf.Cos(7*u-4*v);
                float b=v+.09f*Mathf.Sin(4*u-2*v)+.04f*Mathf.Sin(9*u+7*v);
                float n=.38f*Mathf.Sin(13*b+4*a)+.27f*Mathf.Sin(24*b-7*a)+
                    .19f*Mathf.Sin(37*b+12*a)+.16f*Mathf.Cos(64*b-21*a);
                float crest=Smooth(.46f,.89f,n);
                var c=Color.Lerp(new Color(.003f,.044f,.084f),new Color(.16f,.55f,.72f),.5f+.5f*n);
                pixels[y*size+x]=Color.Lerp(c,new Color(.82f,.99f,1),crest);
            }
            ripples.SetPixels32(pixels);ripples.Apply(true,true);
            ceiling=Child("Surface refraction");
            rippleMaterial=new Material(water){mainTexture=ripples,renderQueue=2502+LayerCount};
            int count=1+rings*segments;
            surfaceGrid=new Vector3[count];surfacePoints=new Vector3[count];
            surfaceUV=new Vector2[count];surfaceTint=new Color[count];
            var tris=new int[3*(2*rings-1)*segments];int at=0;
            for(int j=1;j<=rings;j++) for(int i=0;i<segments;i++){
                int start=1+(j-1)*segments,k=start+i,next=start+(i+1)%segments;
                float angle=i*(Mathf.PI*2/segments),r=j/(float)rings;
                // Concentrate samples near the eye where parallax is strongest.
                float radius=180*r*r;
                surfaceGrid[k]=new Vector3(Mathf.Cos(angle)*radius,radius,Mathf.Sin(angle)*radius);
                tris[at++]=j==1?0:k-segments;tris[at++]=k;tris[at++]=next;
                if(j==1) continue;
                tris[at++]=k-segments;tris[at++]=next;tris[at++]=next-segments;
            }
            disk=new Mesh{name="Undertow underside"};
            disk.MarkDynamic();
            disk.vertices=surfacePoints;disk.triangles=tris;
            ceiling.gameObject.AddComponent<MeshFilter>().sharedMesh=disk;
            var renderer=ceiling.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=rippleMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
        }
        internal static float Swell(double x,double z,double time)
        {
            // World-space deep-water swells with different headings and phase speeds.
            return (float)(.64*Math.Sin(.103*x+.077*z-1.124*time)
                +.33*Math.Sin(-.162*x+.203*z-1.597*time)
                +.13*Math.Sin(.41*x-.26*z-2.182*time));
        }
        internal static float Window(float radius,float depth)
        {
            // tan(asin(1/1.333)) ~ 1.13. Soften the rim of Snell's window.
            return 1-Smooth(.82f,1.44f,radius/Math.Max(.2f,depth));
        }
        void AnimateSurface(Vector3 eye,float depth,float alpha)
        {
            ceiling.SetPositionAndRotation(new Vector3(eye.x,Datum.LocalSeaY,eye.z),Quaternion.identity);
            var p=eye.ToGlobalPosition();
            double time=Time.time;
            float amplitude=Smooth(0,2,depth);
            float daylight=vanilla.Sun?Smooth(0,1,vanilla.SunIntensity):.55f;
            Color light=Color.Lerp(new Color(.24f,.38f,.56f),Color.Lerp(Color.white,vanilla.SunColor,.25f),daylight);
            float u=(float)((p.z+time*.46)%86),v=(float)((p.x-time*.71)%86);
            for(int i=0;i<surfaceGrid.Length;i++)
            {
                var g=surfaceGrid[i];
                float h=Swell(p.x+g.x,p.z+g.z,time)*amplitude;
                surfacePoints[i]=new Vector3(g.x,h,g.z);
                // Sprites/Default can ignore _MainTex_ST. Warp and scroll actual UVs.
                surfaceUV[i]=new Vector2((g.z+u+.78f*h)/86,(g.x+v-.64f*h)/86);
                float window=Window(g.y,depth+h);
                Color c=light*((.33f+.67f*window)*(.86f+.25f*h));
                c.a=alpha*(.44f+.56f*window)*(1-Smooth(110,180,g.y))*Smooth(0,.42f,(depth+h)/(g.y+.01f));
                surfaceTint[i]=c;
            }
            disk.vertices=surfacePoints;disk.uv=surfaceUV;disk.colors=surfaceTint;
            disk.bounds=new Bounds(Vector3.zero,new Vector3(362,4,362));
        }
        void BuildSnow()
        {
            var shader=Supported("Legacy Shaders/Particles/Alpha Blended") ??
                Supported("Particles/Standard Unlit") ?? Supported("Sprites/Default");
            if(!shader) return;
            snow=Child("Marine snow").gameObject.AddComponent<ParticleSystem>();
            snow.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=snow.main;
            main.playOnAwake=false;main.loop=true;main.prewarm=true;
            main.duration=10;main.simulationSpace=ParticleSystemSimulationSpace.World;
            main.maxParticles=500;main.startLifetime=new ParticleSystem.MinMaxCurve(6,10);
            main.startSize=new ParticleSystem.MinMaxCurve(.025f,.06f);main.startSpeed=0;
            var emission=snow.emission;emission.enabled=true;emission.rateOverTime=90;
            var shape=snow.shape;shape.enabled=true;shape.shapeType=ParticleSystemShapeType.Box;
            shape.scale=new Vector3(36,24,36);shape.position=new Vector3(0,0,10);
            var fall=snow.velocityOverLifetime;fall.enabled=true;fall.space=ParticleSystemSimulationSpace.World;
            fall.x=fall.z=new ParticleSystem.MinMaxCurve(0,0);
            fall.y=new ParticleSystem.MinMaxCurve(-.04f,-.01f);
            var noise=snow.noise;noise.enabled=true;noise.strength=.12f;noise.frequency=.2f;noise.scrollSpeed=.05f;
            var fade=snow.colorOverLifetime;fade.enabled=true;
            var gradient=new Gradient();
            gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(0,0),new GradientAlphaKey(1,.15f),new GradientAlphaKey(1,.85f),new GradientAlphaKey(0,1)});
            fade.color=gradient;
            var renderer=snow.GetComponent<ParticleSystemRenderer>();
            renderer.sortMode=ParticleSystemSortMode.None;renderer.renderMode=ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            // Standalone player builds need not include the editor's Default-Particle material.
            mote=new Texture2D(32,32,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Clamp};
            for(int y=0;y<32;y++) for(int x=0;x<32;x++)
            {
                float u=(x-15.5f)/16,v=(y-15.5f)/16;
                mote.SetPixel(x,y,new Color(1,1,1,1-Smooth(0,1,u*u+v*v)));
            }
            mote.Apply(true,true);
            dust=new Material(shader){mainTexture=mote,renderQueue=3000};
            if(dust.HasProperty("_ZWrite")) dust.SetInt("_ZWrite",0);
            if(dust.HasProperty("_SrcBlend"))
            {
                dust.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);
                dust.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);
                dust.EnableKeyword("_ALPHABLEND_ON");
            }
            renderer.sharedMaterial=dust;
        }
        void Effects(Camera cam,UnderwaterState state)
        {
            if(effects && effects.transform.parent!=cam.transform)
                effects.transform.SetParent(cam.transform,false);
            if(!effects)
            {
                DisposeEffects();
                effects=new GameObject("Undertow underwater");
                effects.SetActive(false);
                effects.transform.SetParent(cam.transform,false);
                BuildDome();
                fill=Child("Pelagic fill").gameObject.AddComponent<Light>();
                fill.type=LightType.Directional;fill.renderMode=LightRenderMode.ForceVertex;
                fill.color=RGB(0x3E6A85);fill.shadows=LightShadows.None;
                fill.transform.localRotation=Quaternion.Euler(35,20,0);
                BuildSnow();
            }
            fill.intensity=state.Fill;fill.enabled=state.Fill>0;
            float radius=DomeRadius(state.Density,cam.farClipPlane);
            SuppressEffects(cam.transform.position,radius);
            if(dome)
            {
                dome.rotation=Quaternion.identity;
                dome.localScale=Vector3.one*radius;
                for(int i=0;i<LayerCount;i++)
                {
                    layers[i].rotation=Quaternion.identity;
                    layers[i].localScale=Vector3.one*(radius*LayerRadius(i));
                }
                var eye=cam.transform.position;
                float depth=Datum.LocalSeaY-eye.y;
                haze.rotation=Quaternion.identity;
                haze.localScale=Vector3.one*Math.Max(1.5f,cam.nearClipPlane*2);
                scatter.color=new Color(1,1,1,Veil(depth));
                float alpha=SurfaceAlpha(depth);
                bool visible=alpha>0;
                if(visible && !ceiling) BuildCeiling();
                if(ceiling) ceiling.gameObject.SetActive(visible);
                if(visible) AnimateSurface(eye,depth,alpha);
                if(!painted || !last.Fog.Equals(state.Fog) || !last.Zenith.Equals(state.Zenith) || !last.Nadir.Equals(state.Nadir))
                {
                    bool linear=QualitySettings.activeColorSpace==ColorSpace.Linear;
                    for(int j=0;j<=Rows;j++)
                    {
                        int start=j*(Columns+1);
                        Color c=DomeColor(state,heights[start]);
                        if(linear) c=Linear(c);
                        for(int i=0;i<=Columns;i++) colors[start+i]=c;
                    }
                    sphere.colors=colors;last=state;painted=true;
                }
            }
            if(snow)
            {
                Color lo=state.Snow,hi=state.Snow;
                lo.a=state.SnowAlpha*.5f;hi.a=state.SnowAlpha;
                var main=snow.main;
                main.startColor=new ParticleSystem.MinMaxGradient(lo,hi);
            }
            if(!effects.activeSelf) effects.SetActive(true);
            if(snow && !snow.isPlaying) snow.Play();
        }
        void DisposeEffects()
        {
            if(effects) {effects.SetActive(false);Destroy(effects);}
            for(int i=0;i<LayerCount;i++)
            {
                if(veils[i]) Destroy(veils[i]);
                veils[i]=null;layers[i]=null;
            }
            if(sphere) Destroy(sphere);
            if(scatter) Destroy(scatter);
            if(water) Destroy(water);
            if(dust) Destroy(dust);
            if(mote) Destroy(mote);
            if(rippleMaterial) Destroy(rippleMaterial);
            if(ripples) Destroy(ripples);
            if(disk) Destroy(disk);
            effects=null;dome=null;haze=null;ceiling=null;fill=null;snow=null;
            sphere=null;water=null;scatter=null;dust=null;mote=null;
            rippleMaterial=null;ripples=null;disk=null;painted=false;
            surfaceGrid=surfacePoints=null;surfaceUV=null;surfaceTint=null;
        }
    }
}
