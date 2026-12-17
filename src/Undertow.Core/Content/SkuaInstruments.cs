using System;
using System.Collections.Generic;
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
            h.Patch(AccessTools.Method(typeof(NozzleGauge),"Refresh"),
                prefix:new HarmonyMethod(typeof(SkuaInstruments),"AllowGauge"));
            h.Patch(AccessTools.Method(typeof(StatusDisplay),"Initialize"),
                postfix:new HarmonyMethod(typeof(SkuaInstruments),"DamagePanel"));
        }
        internal static void HideGauge(Component gauge)
        {
            if(gauge) {gauge.gameObject.AddComponent<RetiredSkuaGauge>();gauge.gameObject.SetActive(false);}
        }
        static bool AllowGauge(NozzleGauge __instance) {return !__instance.GetComponent<RetiredSkuaGauge>();}
        static void DamagePanel(Aircraft __0,Image ___aircraftBackground,List<PartStatusDisplay> ___statusDisplays)
        {
            if(!__0 || !__0.definition || !Matches(__0.definition.jsonKey) || !___aircraftBackground) return;
            var bg=___aircraftBackground;
            bg.enabled=false;
            foreach(var part in ___statusDisplays) if(part.partImage) part.partImage.enabled=false;
            if(bg.GetComponentInChildren<SkuaOutline>(true)) return;
            var box=Box(bg.transform,"Skua-7 airframe",Vector2.zero,new Vector2(174,174));
            var outline=box.gameObject.AddComponent<SkuaOutline>();
            outline.Bind(__0,bg);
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

    internal sealed class RetiredSkuaGauge : MonoBehaviour {}

    internal sealed class SkuaOutline : MaskableGraphic
    {
        struct Panel {internal UnitPart Part;internal int Zone;internal float Full;}
        readonly List<Panel> panels=new List<Panel>();
        readonly float[] hp=new float[7];
        Image background;
        float due;
        internal static int Zone(string name)
        {
            if(name=="nose") return 0;
            if(name=="fuselage_RL" || name=="fuselage_RR") return name=="fuselage_RL"?4:5;
            if(name.StartsWith("wing") || name.StartsWith("flap") || name.StartsWith("aileron"))
                return name.EndsWith("_L")?2:3;
            if(name=="tail" || name.Contains("stab") || name.StartsWith("elevator") || name.StartsWith("rudder")) return 6;
            return 1;
        }
        internal void Bind(Aircraft a,Image bg)
        {
            raycastTarget=false;background=bg;
            foreach(var p in a.partLookup) if(p)
                panels.Add(new Panel{Part=p,Zone=Zone(p.name),Full=Mathf.Max(1,p.hitPoints)});
            Refresh();
        }
        void Refresh()
        {
            for(int i=0;i<hp.Length;i++) hp[i]=1;
            foreach(var p in panels)
                hp[p.Zone]=Mathf.Min(hp[p.Zone],!p.Part || p.Part.IsDetached()?0:p.Part.hitPoints/p.Full);
            SetVerticesDirty();
        }
        void LateUpdate()
        {
            if(!background) return;
            // Keep the stock damage timer and warnings. Place only the schematic in
            // the upper right HUD quadrant, clear of the physical instrument tiles.
            var canvas=background.canvas;
            if(canvas)
            {
                RectTransform root=canvas.rootCanvas.transform as RectTransform;
                // Leave room below both the stores strip and the taxi message.
                if(root) rectTransform.position=root.TransformPoint(new Vector3(root.rect.xMax-126,root.rect.yMax-306,0));
            }
            canvasRenderer.SetAlpha(background.color.a);
            if(Time.unscaledTime>=due){due=Time.unscaledTime+.2f;Refresh();}
        }
        static readonly int[][] paths={
            new[]{-8,53,-6,68,0,78,6,68,8,53,-8,53},
            new[]{-8,53,-9,18,-7,-28,-3,-66,3,-66,7,-28,9,18,8,53,0,58,-8,53},
            new[]{-9,28,-82,4,-82,-5,-9,3,-9,28,-9,12,-75,-1},
            new[]{9,28,82,4,82,-5,9,3,9,28,9,12,75,-1},
            new[]{-37,25,-35,30,-26,30,-24,25,-25,-4,-35,-4,-37,25,-24,25},
            new[]{37,25,35,30,26,30,24,25,25,-4,35,-4,37,25,24,25},
            new[]{0,-42,-4,-55,-32,-64,-32,-70,-3,-66,0,-78,3,-66,32,-70,32,-64,4,-55,0,-42}
        };
        protected override void OnPopulateMesh(VertexHelper v)
        {
            v.Clear();
            // Preserve contrast over sky, runway and the instrument panel.
            Color backing=new Color(.012f,.042f,.063f,.78f);
            v.AddVert(new Vector3(-92,-88),backing,Vector2.zero);
            v.AddVert(new Vector3(-92,88),backing,Vector2.zero);
            v.AddVert(new Vector3(92,88),backing,Vector2.zero);
            v.AddVert(new Vector3(92,-88),backing,Vector2.zero);
            v.AddTriangle(0,1,2);v.AddTriangle(0,2,3);
            for(int i=0;i<paths.Length;i++)
            {
                Color c=hp[i]<.25f?new Color(1,.22f,.15f):hp[i]<.85f?new Color(1,.69f,.12f):new Color(.65f,.94f,1);
                var p=paths[i];
                for(int k=2;k<p.Length;k+=2)
                {
                    var a=new Vector2(p[k-2],p[k-1]);var b=new Vector2(p[k],p[k+1]);
                    var d=new Vector2(b.y-a.y,a.x-b.x).normalized*1.25f;
                    int j=v.currentVertCount;
                    v.AddVert(a-d,c,Vector2.zero);v.AddVert(a+d,c,Vector2.zero);
                    v.AddVert(b+d,c,Vector2.zero);v.AddVert(b-d,c,Vector2.zero);
                    v.AddTriangle(j,j+1,j+2);v.AddTriangle(j,j+2,j+3);
                }
            }
        }
    }
}
