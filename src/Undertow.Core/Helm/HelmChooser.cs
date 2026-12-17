using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Label = UnityEngine.UI.Text;

namespace Undertow.Helm
{
    using Undertow.Platform;

    // A list owned by the local player. The authoritative seat request still goes through Take().
    internal sealed class HelmChooser
    {
        private const int Rows=6;
        private readonly HelmStation station;
        private readonly List<SubmarinePlatform> choices=new List<SubmarinePlatform>();
        private readonly List<Rewired.ActionElementMap> ignored=new List<Rewired.ActionElementMap>();
        private readonly Button[] buttons=new Button[Rows];
        private readonly SubmarinePlatform[] visible=new SubmarinePlatform[Rows];
        private GameObject canvas;
        private Label title,hint,pageLabel;
        private Button prev,next,close;
        private static Font font;
        private FactionHQ side;
        private SubmarinePlatform highlighted;
        private float nextRefresh,explainUntil;
        private int page;
        internal bool Open { get; private set; }
        private RectTransform panel;
        internal bool OverPanel { get { return panel && RectTransformUtility.RectangleContainsScreenPoint(panel,Input.mousePosition); } }
        internal int ClosedAt {get;private set;}
        internal int Count { get { return choices.Count; } }
        internal HelmChooser(HelmStation station) { this.station=station; }
        private static string T(string zh,string en){return HelmSettings.Chinese()?zh:en;}

        private static RectTransform Box(Transform parent,string name,float x,float y,float w,float h)
        {
            var r=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
            r.SetParent(parent,false);r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);
            r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);return r;
        }
        private static Label Text(Transform t,string name,float x,float y,float w,float h,int size)
        {
            if(!font)font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","Noto Sans CJK SC","PingFang SC","Arial"},18);
            var l=Box(t,name,x,y,w,h).gameObject.AddComponent<Label>();
            l.font=font;l.fontSize=size;l.alignment=TextAnchor.MiddleLeft;l.color=Color.white;l.raycastTarget=false;
            return l;
        }
        private static Button Button(Transform parent,string name,float x,float y,float w,float h,UnityEngine.Events.UnityAction action)
        {
            var r=Box(parent,name,x,y,w,h);var bg=r.gameObject.AddComponent<Image>();
            var b=r.gameObject.AddComponent<Button>();b.targetGraphic=bg;bg.color=new Color(.15f,.24f,.27f);
            var nav=b.navigation;nav.mode=Navigation.Mode.None;b.navigation=nav;b.onClick.AddListener(action);
            Text(r,"Text",9,0,w-18,h,16);return b;
        }
        private static void Caption(Button b,string text){b.GetComponentInChildren<Label>(true).text=text;}
        private void Build()
        {
            canvas=new GameObject("UT_HelmChooser",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster),typeof(CanvasScaler));
            canvas.transform.SetParent(station.transform,false);
            var cv=canvas.GetComponent<Canvas>();cv.renderMode=RenderMode.ScreenSpaceOverlay;cv.sortingOrder=short.MaxValue;
            var scaler=canvas.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1280,720);scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
            var veil=Box(canvas.transform,"Modal",0,0,0,0);veil.anchorMin=Vector2.zero;veil.anchorMax=Vector2.one;veil.offsetMin=veil.offsetMax=Vector2.zero;
            var shade=veil.gameObject.AddComponent<Image>(); shade.raycastTarget=false; shade.color=new Color(0,0,0,.38f);
            panel=Box(veil,"Fleet",0,0,510,362);panel.anchorMin=panel.anchorMax=panel.pivot=new Vector2(.5f,.5f);
            panel.gameObject.AddComponent<Image>().color=new Color(.045f,.085f,.10f,.99f);
            title=Text(panel,"Title",16,7,360,37,23);hint=Text(panel,"Hint",16,46,478,30,15);
            close=Button(panel,"Cancel",388,12,108,30,Close);
            for(int i=0;i<Rows;i++) {
                int row=i;buttons[i]=Button(panel,"Boat_"+i,16,81+i*37,478,33,delegate{Confirm(visible[row]);});
            }
            prev=Button(panel,"Previous",16,315,115,32,delegate{Turn(-1);});
            next=Button(panel,"Next",379,315,115,32,delegate{Turn(1);});
            pageLabel=Text(panel,"Page",221,315,85,32,15);
        }
        private static bool HasSide(out FactionHQ hq)
        {
            Aircraft plane;hq=null;
            return (GameManager.gameState==GameState.SinglePlayer || GameManager.gameState==GameState.Multiplayer) &&
                GameManager.GetLocalHQ(out hq) && hq && !(GameManager.GetLocalAircraft(out plane) && plane);
        }
        private bool Eligible(SubmarinePlatform p)
        {
            return p && p.Ship && p.Spec!=null && p.Ship.NetworkHQ==side && !p.Ship.disabled && !p.Ship.Networkdisabled;
        }
        internal void Show()
        {
            if(!HasSide(out side)) {station.Say("请先选择阵营并离开飞行席位","Join a faction and leave the flight seat first",3f);return;}
            if(station.RequestPending || (HarborFleetMenu.Instance && HarborFleetMenu.Instance.PanelOpen) ||
                (HarborStation.Instance && HarborStation.Instance.PanelOpen))return;
            if(!canvas)Build();
            Open=true;page=0;canvas.SetActive(true);highlighted=station.Boat;
            HoldNativeKeys();Refresh();
        }
        private void HoldNativeKeys()
        {
            RestoreKeys();
            if(GameManager.playerInput==null)return;
            foreach(var map in GameManager.playerInput.controllers.maps.GetAllMaps(Rewired.ControllerType.Keyboard))
                foreach(var b in map.AllMaps)
                    if(b.enabled && (b.keyCode==KeyCode.Return || b.keyCode==KeyCode.KeypadEnter || b.keyCode==KeyCode.Escape ||
                        b.keyCode==KeyCode.UpArrow || b.keyCode==KeyCode.DownArrow)) {b.enabled=false;ignored.Add(b);}
        }
        private void RestoreKeys(){foreach(var binding in ignored)binding.enabled=true;ignored.Clear();}
        internal void Close()
        {
            if(Open && OverPanel)ClosedAt=Time.frameCount;
            Open=false;choices.Clear();highlighted=null;side=null;
            if(canvas)canvas.SetActive(false);RestoreKeys();
        }
        internal void Tick()
        {
            FactionHQ current;
            if(!HasSide(out current) || current!=side){Close();return;}
            if(HelmStation.Typing())return;
            if(Input.GetKeyDown(KeyCode.Escape) || HelmSettings.TakeHelm.Value.IsDown()){Close();return;}
            if(Time.unscaledTime>=nextRefresh && !Input.GetMouseButton(0))Refresh();
            if(Input.GetKeyDown(KeyCode.UpArrow))Move(-1);
            if(Input.GetKeyDown(KeyCode.DownArrow))Move(1);
            if(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter))Confirm(highlighted);
        }
        private void Refresh()
        {
            nextRefresh=Time.unscaledTime+.4f;
            choices.Clear();choices.AddRange(SubmarineRegistry.All.Where(Eligible).OrderBy(p=>p.Ship.unitName,StringComparer.Ordinal)
                .ThenBy(p=>p.Ship.NetId).ThenBy(p=>p.GetInstanceID()));
            if(!highlighted || !choices.Contains(highlighted))
                highlighted=choices.Count==0?null:choices[Mathf.Clamp(page*Rows,0,choices.Count-1)];
            if(highlighted)page=choices.IndexOf(highlighted)/Rows;
            page=Mathf.Clamp(page,0,Mathf.Max(0,(choices.Count-1)/Rows));Paint();
        }
        private void Paint()
        {
            title.text=T("选择己方潜艇","Choose a friendly submarine");
            hint.text=Time.unscaledTime<explainUntil?station.Notice:choices.Count==0?T("目前没有可接管的己方潜艇。","No friendly submarine is available."):
                T("点击艇名接管，或用 ↑ ↓ 选择后按 Enter。","Click a boat, or use ↑ ↓ and Enter.");
            for(int i=0;i<Rows;i++){
                int n=page*Rows+i;var p=visible[i]=n<choices.Count?choices[n]:null;buttons[i].gameObject.SetActive(p!=null);
                if(!p)continue;
                string actual=string.IsNullOrEmpty(p.Ship.NetworkUniqueName)?p.Ship.unitName:p.Ship.NetworkUniqueName;
                NuclearOption.Networking.Player player;
                GameManager.GetLocalPlayer(out player);
                int rank=HelmAccess.RequiredRank(p.Spec);
                var access=station.Access(p,player);
                string status=T("军衔 ","Rank ")+rank+"+";
                Color tint=highlighted==p?new Color(.12f,.40f,.44f):new Color(.12f,.26f,.29f);
                if(p==station.Boat) {
                    status=T("当前席位","Current helm");
                    tint=new Color(.02f,.46f,.45f);
                } else if(access==HelmReplyKind.Busy) {
                    string name; bool self;
                    station.Network.TryGetOccupant(p,out name,out self);
                    status=T("已由 "+name+" 操控","Manned by "+name);
                    tint=new Color(.34f,.26f,.16f);
                } else if(access==HelmReplyKind.RankRequired) {
                    status=T("需军衔 "+rank,"Rank "+rank+" req.");
                    tint=new Color(.32f,.19f,.21f);
                } else if(access!=HelmReplyKind.Granted) {
                    status=T("私人潜艇","Private vessel");
                    tint=new Color(.19f,.22f,.25f);
                }
                var label=buttons[i].GetComponentInChildren<Label>(true);
                label.supportRichText=false;
                label.resizeTextForBestFit=true;
                label.resizeTextMinSize=10;
                label.resizeTextMaxSize=16;
                label.color=access==HelmReplyKind.Granted?Color.white:new Color(.9f,.84f,.79f);
                Caption(buttons[i],(highlighted==p?"›  ":"    ")+actual+"   ·   "+p.Spec.Key.Replace("UT_","")+"   ·   "+status);
                buttons[i].image.color=tint;
            }
            int pages=Mathf.Max(1,(choices.Count+Rows-1)/Rows);
            prev.interactable=page>0;next.interactable=page+1<pages;
            pageLabel.text=(page+1)+" / "+pages;Caption(close,T("取消","Cancel"));Caption(prev,T("上一页","Previous"));Caption(next,T("下一页","Next"));
        }
        private void Turn(int delta){page=Mathf.Clamp(page+delta,0,Mathf.Max(0,(choices.Count-1)/Rows));if(choices.Count>0)highlighted=choices[page*Rows];Paint();}
        private void Move(int delta){if(choices.Count==0)return;int i=Mathf.Clamp(choices.IndexOf(highlighted)+delta,0,choices.Count-1);
            highlighted=choices[i];page=i/Rows;Paint();}
        private void Confirm(SubmarinePlatform choice)
        {
            FactionHQ actual;if(!Open || HelmStation.Typing() || !HasSide(out actual) || actual!=side || !Eligible(choice)){if(Open)Refresh();return;}
            if(!station.CanTake(choice)) {explainUntil=Time.unscaledTime+3;Refresh();return;}
            Close();station.Take(choice);
        }
    }
}
