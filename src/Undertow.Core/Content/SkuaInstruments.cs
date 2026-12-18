using NuclearOption.PhysicalHUD;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Undertow.Acoustics;

namespace Undertow.Content
{
    // Medusa has two independent displays. The lower-left TacScreen UV tile is
    // separate from StatusDisplay, which Initialize reparents to FlightHud.
    internal sealed class SkuaInstruments : MonoBehaviour
    {
        internal static bool Matches(string key) {return key=="UT_Skua";}
        internal static void Install(Harmony h)
        {
            // MFDAppManager calls Refresh directly even on inactive components.
            h.Patch(AccessTools.Method(typeof(NozzleGauge),"Refresh"),
                prefix:new HarmonyMethod(typeof(SkuaInstruments),"AllowGauge"));
            h.Patch(AccessTools.Method(typeof(HUDAppManager),"EvaluateGranularFallback"),
                postfix:new HarmonyMethod(typeof(SkuaInstruments),"Legacy"));
            h.Patch(AccessTools.Method(typeof(PhysicalHUDAppManager),"Initialize"),
                postfix:new HarmonyMethod(typeof(SkuaInstruments),"Physical"));
            h.Patch(AccessTools.Method(typeof(StatusDisplay),"Initialize"),
                prefix:new HarmonyMethod(typeof(AircraftStatusBlueprint),"Bind"));
        }
        static bool AllowGauge(NozzleGauge __instance)
        {
            return !__instance.GetComponent<RetiredSkuaGauge>();
        }
        internal static void HideGauge(Component gauge)
        {
            if(!gauge)return;
            var behaviour=gauge as Behaviour;
            if(behaviour)behaviour.enabled=false;
            if(!gauge.GetComponent<RetiredSkuaGauge>())gauge.gameObject.AddComponent<RetiredSkuaGauge>();
            gauge.gameObject.SetActive(false);
        }
        // Granular fallback re-enables every app lacking a physical counterpart.
        // Keep the owning manager and its siblings running, even on F5 re-entry.
        static void Legacy(HUDAppManager __instance,Aircraft ___aircraft,HUDApp[] ___apps)
        {
            if(!___aircraft || !___aircraft.definition || !Matches(___aircraft.definition.jsonKey))return;
            var root=__instance.transform as RectTransform;
            if(root && root.parent && root.parent.name=="HUDCenter"){
                root.anchorMin=root.anchorMax=root.pivot=new Vector2(.5f,.5f);
                root.anchoredPosition3D=Vector3.zero;
            }
            if(___apps!=null)foreach(var app in ___apps)if(app is NozzleGauge)HideGauge(app);
        }
        static void Physical(Aircraft __0,PhysicalHUDApp[] ___apps)
        {
            if(!__0 || !__0.definition || ___apps==null)return;
            bool skua=Matches(__0.definition.jsonKey);
            if(!skua && __0.definition.jsonKey!="UT_Angler")return;
            foreach(var app in ___apps){
                if(skua && app is PhysicalNozzleGauge)HideGauge(app);
                // Preserve BootHandler's loading coroutine, including ladder unfolding.
                if(app is PhysicalLoadingScreen){
                    var label=app.transform.Find("AppName");
                    var text=label?label.GetComponent<TMPro.TMP_Text>():null;
                    if(text && text.text!=null && text.text.Contains("VeryLongAndVeryCoolAppName")){
                        text.text=string.Empty;
                        app.gameObject.SetActive(false);
                    }
                }
            }
        }
        static RectTransform Box(Transform parent,string name,Vector2 pos,Vector2 size)
        {
            var r=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
            r.SetParent(parent,false);r.gameObject.layer=parent.gameObject.layer;
            r.anchorMin=r.anchorMax=r.pivot=new Vector2(.5f,.5f);
            r.anchoredPosition=pos;r.sizeDelta=size;
            return r;
        }
        internal static void Tile(RectTransform root,Aircraft plane,Rect rect)
        {
            if(root.Find("Skua-7 ASW")) return;
            var tile=Box(root,"Skua-7 ASW",rect.center-root.rect.size*.5f,rect.size);
            var plate=tile.gameObject.AddComponent<Image>();
            plate.color=Color.black;plate.raycastTarget=false;
            tile.SetAsLastSibling();
            var panel=tile.gameObject.AddComponent<SkuaInstruments>();
            panel.plane=plane;
            panel.title=panel.Line(47,14,new Color(.34f,.92f,1));
            panel.title.text="SKUA-7    /    N1";
            panel.rpm=panel.Line(24,14,Color.white);
            panel.buoys=panel.Line(-18,15,new Color(.49f,1,.74f));
            panel.radar=panel.Line(-43,14,new Color(.34f,.92f,1));
            for(int i=0;i<2;i++)
            {
                var bar=Box(tile,"Fan",new Vector2(i==0?-68:6,6),new Vector2(62,4));
                bar.pivot=new Vector2(0,.5f);
                var img=bar.gameObject.AddComponent<Image>();img.color=new Color(.28f,.95f,.82f);img.raycastTarget=false;
                panel.bars[i]=bar;
            }
        }
        Aircraft plane;
        Text title,rpm,buoys,radar;
        readonly RectTransform[] bars=new RectTransform[2];
        float next;
        Text Line(float y,int size,Color ink)
        {
            var text=Box(transform,"Readout",new Vector2(0,y),new Vector2(155,20)).gameObject.AddComponent<Text>();
            text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize=size;text.alignment=TextAnchor.MiddleCenter;text.raycastTarget=false;text.color=ink;
            return text;
        }
        void Update()
        {
            if(!plane || Time.unscaledTime<next) return;
            next=Time.unscaledTime+.2f;
            float l=0,r=0;
            var engines=plane.engineStates;
            if(engines==null || engines.Count==0) engines=plane.engines;
            if(engines!=null) foreach(var engine in engines)
            {
                var c=engine as Component;
                if(!c) continue;
                if(plane.transform.InverseTransformPoint(c.transform.position).x<0) l=Mathf.Max(l,engine.GetRPMRatio());
                else r=Mathf.Max(r,engine.GetRPMRatio());
            }
            rpm.text="L "+(100*l).ToString("00")+"%     R "+(100*r).ToString("00")+"%";
            bars[0].localScale=new Vector3(Mathf.Clamp01(l),1,1);
            bars[1].localScale=new Vector3(Mathf.Clamp01(r),1,1);
            var driver=AcousticDriver.Instance;
            var kit=driver?driver.KitOf(plane):null;
            var station=Display.AswStation.Instance;
            int left=kit!=null?kit.BuoysLeft:station && station.RemoteAircraft==plane?station.RemoteBuoysRemaining:-1;
            buoys.text="BUOYS    "+(left<0?"--":left.ToString("00"));
            bool active=kit!=null && kit.Maritime?kit.Maritime.Emitting:plane.radar && plane.radar.activated;
            radar.text=active?"SEA RADAR   ON":"SEA RADAR  STBY";
        }
    }

    // Startup and mode changes can both re-enable an individual gauge.
    internal sealed class RetiredSkuaGauge : MonoBehaviour
    {
        void LateUpdate(){gameObject.SetActive(false);}
    }
}
