using System;
using Undertow.Acoustics;
using Undertow.Display;
using Undertow.Platform;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Helm
{
    /// <summary>
    /// The sonar side of the helm station (design 14.9): the page with the bearings, the plot and the contacts of the
    /// boat's own picture, the choice of a track, and the active sonar switch. The plot also shows a layer of
    /// contacts already known to this faction in the game's own shared map.
    /// </summary>
    internal sealed class HelmSonar
    {
        internal bool On = false;
        internal int RangeStep = 1;
        internal int Draws;
        internal int TowDraws;

        private readonly HelmStation station;
        private readonly Painter painter = new Painter(SonarPage.W, SonarPage.H);
        private RenderTexture page;
        private float nextDraw;
        private bool lastLive;
        private GUIStyle small;
        private int builtFor;
        private Track playerSelection;
        private bool suggest=true;
        internal readonly SonarChart Chart=new SonarChart();
        private SonarPointer pointer;
        internal bool Visible {get{return station.Active && station.Boat && station.ChartEnabled && On && page && Draws>0 &&
            !station.StoresOpen && !station.PickerOpen && !DynamicMap.mapMaximized && Carrier()!=null;}}
        internal bool Interactive {get{return Visible && !HelmStation.Typing() && !Input.GetMouseButton(1);}}
        private static float Scale {get{return Screen.height/1080f*Mathf.Clamp(HelmSettings.HudScale.Value,.6f,2f);}}
        internal void PlacePointer()
        {
            if(!pointer && Visible)pointer=SonarPointer.Create(station,this);
            if(pointer)pointer.Place(PageRect(Scale),Interactive);
        }
        internal void HidePointer(){if(pointer)pointer.gameObject.SetActive(false);}
        private Vector2 PagePoint(Vector2 screen)
        {
            float k=Scale;var rect=PageRect(k);
            return new Vector2((screen.x-rect.x)/k,(Screen.height-screen.y-rect.y)/k);
        }
        internal bool OwnsWheel(Vector2 screen){return Interactive && SonarChart.Plot.Contains(PagePoint(screen));}
        internal bool OwnsPointer(Vector2 screen){return Interactive && new Rect(0,0,SonarPage.W,SonarPage.H).Contains(PagePoint(screen));}
        internal bool ScreenPoint(int id,out Vector2 screen)
        {
            Vector2 point;screen=Vector2.zero;if(!Visible || !Chart.Position(id,out point))return false;
            var r=PageRect(Scale);screen=new Vector2(r.x+point.x*Scale,Screen.height-r.y-point.y*Scale);return true;
        }
        internal void Pointer(Vector2 screen,float wheel,bool click)
        {
            if(!Interactive)return;
            var point=PagePoint(screen);
            if(!click){if(Chart.Zoom(point,wheel))nextDraw=0;return;}
            if (SonarPage.ModeButton.Contains(point))
            {
                ToggleActive();
                return;
            }
            if (SonarPage.DepthButton.Contains(point)) { TacPlot.DepthZones=!TacPlot.DepthZones; nextDraw=0; return; }
            // Pass 3A-2: a click on one of this boat's live wire-guided torpedoes takes it for steering
            if (SonarChart.Plot.Contains(point) && WireGuideHud.TrySelectSonarWire(station,point,WirePlot())) { nextDraw=0; return; }
            var own=OwnDesignator();if(own==null)return;
            var mark=Chart.Pick(point,Scale);
            var pick=mark!=null && mark.Id>0 ? own.Picture.Find(mark.Id) : null;
            if(pick==null && SonarChart.Plot.Contains(point))
            {
                if (mark!=null && mark.Info!=null && SubmarineMapFog.AllowsLiveFactionIntel(station.Boat))
                {
                    var unit=mark.Unit;
                    var info=mark.Info;
                    if (!unit || unit.disabled || !info.Observed() || unit.NetworkHQ==station.Boat.Ship.NetworkHQ) return;
                    if (station.Network.Remote)
                        station.Network.ChartCommand(new ChartOrder {Action=ChartAction.Observe,Observed=unit.NetId});
                    else Select(Stores.MapStorePoint.Observe(AcousticDriver.Instance,Carrier(),info,unit));
                    return;
                }
                // open water while a wire torpedo is steered: its new course, not a launch pin
                if (WireGuideHud.TryHandleSonarWireClick(station,WorldAt(point))) { nextDraw=0; return; }
                if (!Stores.TorpedoRun.Conventional(station.SelectedStore)) return;
                var at=WorldAt(point);
                Undertow.Stores.MapStorePoint.Set(station.Boat.Ship,at);
                nextDraw=0;
                return;
            }
            Select(pick);
        }

        /// <summary>The sea under a point of the page's plot (page pixels).</summary>
        private GlobalPosition WorldAt(Vector2 point)
        {
            var source=Carrier().Source;
            var delta=(point-SonarChart.Plot.center)*(2f*Chart.Range/SonarChart.Plot.width);
            return new GlobalPosition((float)(source.X+Chart.OffsetX+delta.x),Datum.SeaLevel.y,
                (float)(source.Z+Chart.OffsetZ-delta.y));
        }

        /// <summary>The plot's geometry as the page draws it, for picking what is on it; null without a carrier.</summary>
        private TacPlot WirePlot()
        {
            var c=Carrier();
            if (c==null) return null;
            var plot=new TacPlot();
            Rect bounds=SonarChart.Plot;
            plot.Set(bounds.x,bounds.y,bounds.width,c.Source.X+Chart.OffsetX,c.Source.Z+Chart.OffsetZ,Chart.Range,0);
            return plot;
        }

        private float wireRightAt=-1f;
        private Vector2 wireRightFrom;

        /// <summary>
        /// Pass 3A-2: a short right-click on the sonar plot while a wire torpedo is steered orders its new course there (the
        /// pointer graphic stands down while the right button turns the view, so this reads the mouse itself).
        /// </summary>
        internal void WireRightClick()
        {
            if (station.SelectedWireRun==null || station.Network.Remote || !Visible || HelmStation.Typing() || Carrier()==null)
            {
                wireRightAt=-1f;
                return;
            }
            if (Input.GetMouseButtonDown(1))
            {
                wireRightFrom=Input.mousePosition;
                wireRightAt=SonarChart.Plot.Contains(PagePoint(wireRightFrom)) ? Time.unscaledTime : -1f;
            }
            if (!Input.GetMouseButtonUp(1) || wireRightAt<0f) return;
            bool click=Time.unscaledTime-wireRightAt<=.45f && ((Vector2)Input.mousePosition-wireRightFrom).magnitude<=12f;
            wireRightAt=-1f;
            var point=PagePoint(wireRightFrom);
            if (click && SonarChart.Plot.Contains(point) && WireGuideHud.TryHandleSonarWireClick(station,WorldAt(point))) nextDraw=0;
        }

        internal void Select(Track pick)
        {
            var own=OwnDesignator();
            if(own==null || pick==null || pick.Dropped || pick.Empty)return;
            own.Select(pick);playerSelection=pick;nextDraw=0;station.ClearStoreNotice();
            Undertow.Stores.MapStorePoint.Clear(station.Boat.Ship);
            station.Say("选定航迹 "+pick.Label,"Track "+pick.Label+" selected",2f);
        }

        internal HelmSonar(HelmStation station)
        {
            this.station = station;
        }

        /// <summary>The boat in the acoustic model; null while that does not run (a client, or switched off).</summary>
        internal AcousticCarrier Carrier()
        {
            AcousticDriver d = AcousticDriver.Instance;
            if (station.Network.Remote) return station.Network.Chart;
            return d != null && d.World != null && station.Boat != null ? d.CarrierOf(station.Boat.Ship) : null;
        }

        internal void ToggleActive()
        {
            AcousticDriver d = AcousticDriver.Instance;
            AcousticCarrier c = Carrier();
            if (c == null)
            {
                station.Say("声学模型没有运行", "The acoustic model is not running", 3f);
                return;
            }
            if (station.Network.Remote) { station.Network.ChartCommand(new ChartOrder {Action=ChartAction.Active}); return; }
            bool on = !d.ActiveSonar(c);
            if (!d.SetActiveSonar(c, on))
            {
                station.Say("本艇没有主动声呐", "This boat has no active sonar", 3f);
                return;
            }
            nextDraw = 0;
            if (on) station.Say("主动声呐已开启", "Active sonar enabled", 3f);
            else station.Say("已切回被动声呐", "Passive sonar enabled", 3f);
        }

        /// <summary>
        /// Pure (Core 0.0.31): the towed-array key (L) deploys / recovers the array whenever the helm is manned and the stores
        /// panel does not hold the keys - the mini sonar page need not be open (the M-map is the sonar chart now).
        /// </summary>
        internal static bool ShouldToggleTowFromHotkey(bool pressed, bool helmManned, bool storesOpen)
        {
            return pressed && helmManned && !storesOpen;
        }

        internal void ToggleTow()
        {
            var boat = station.Boat;
            if (!station.Active || station.Network.Remote || boat == null || Carrier() == null) return;
            var tow = boat.TowArray;
            if (tow == null) station.Say("本艇未装拖曳阵", "No towed array fitted", 2f);
            else if (!tow.Toggle()) station.Say("艉部设备不可用", "Stern equipment unavailable", 2f);
        }

        internal bool HasTowControls
        {
            get { return On && page != null && !station.Network.Remote && station.Boat && station.Boat.TowArray != null && Carrier() != null; }
        }

        internal void DrawTow(float k, bool zh)
        {
            var boat = station.Boat;
            if (!HasTowControls) return;
            var tow = boat.TowArray;
            var state = tow.State;
            string status;
            switch (state)
            {
                case TowArrayState.Deploying: status = zh ? "放出中" : "Deploying"; break;
                case TowArrayState.Deployed: status = zh ? "已放出 · 接通" : "Deployed · online"; break;
                case TowArrayState.Retracting: status = zh ? "收回中" : "Retracting"; break;
                case TowArrayState.Unavailable: status = zh ? "艉段失效" : "Stern unavailable"; break;
                default: status = zh ? "已收起" : "Stowed"; break;
            }
            Rect map = PageRect(k);
            Rect row = new Rect(map.x, map.y - 42f*k, map.width, 40f*k);
            GUI.Box(row, GUIContent.none);
            bool extend = state == TowArrayState.Stowed || state == TowArrayState.Retracting;
            string action = extend ? (zh ? "放出" : "Deploy") : (zh ? "收回" : "Recover");
            GUI.Label(new Rect(row.x+8f*k,row.y+6f*k,row.width-146f*k,26f*k),
                (zh ? "拖曳阵   " : "Towed array   ") + status + "  " + Mathf.RoundToInt(tow.Progress*100f) + "%");
            bool previous = GUI.enabled;
            try
            {
                GUI.enabled = previous && state != TowArrayState.Unavailable;
                if (GUI.Button(new Rect(row.xMax-113f*k,row.y+5f*k,106f*k,28f*k), Name(HelmAction.TowArray) + "  " + action))
                    ToggleTow();
            }
            finally { GUI.enabled = previous; }
            if (Event.current.type == EventType.Repaint) TowDraws++;
        }

        internal void Silence()
        {
            AcousticDriver d = AcousticDriver.Instance;
            AcousticCarrier c = Carrier();
            if (d && c!=null && !station.Network.Remote) d.SetActiveSonar(c,false);
            if (station.Boat)
            {
                var ping=station.Boat.GetComponent<Content.BoatPingSound>();
                if (ping) ping.Silence();
            }
        }

        private TrackDesignator OwnDesignator()
        {
            AcousticCarrier c = Carrier();
            return c != null && c.Own != null && c.Fire != null && ReferenceEquals(c.Fire.Picture, c.Own) ? c.Fire : null;
        }

        internal void NextTrack()
        {
            TrackDesignator own = OwnDesignator();
            Track t = own != null ? own.Next() : null;
            playerSelection = t;
            if (t == null) station.ReportStoreNotice("本艇当前没有航迹", "This boat has no current tracks", 2f);
            else
            {
                Undertow.Stores.MapStorePoint.Clear(station.Boat.Ship);
                station.ClearStoreNotice();
                station.Say("选定航迹 " + t.Label, "Track " + t.Label + " selected", 2f);
            }
        }

        // The plot may highlight a suggested contact. A player action only uses a contact they selected at this helm.
        internal Track PlayerSelection
        {
            get
            {
                if (playerSelection == null) return null;
                TrackDesignator own = OwnDesignator();
                if (station.Network.Remote && own!=null && own.TrackId==playerSelection.Id) playerSelection=own.Current;
                else if (own == null || !ReferenceEquals(playerSelection, own.Current)) playerSelection = null;
                return playerSelection;
            }
        }

        internal void ClearSelection() {
            playerSelection=null;suggest=false;nextDraw=0;
            var own=OwnDesignator();if(own!=null)own.Select(null);
        }
        internal void NewSeat(){ClearSelection();suggest=true;Draws=0;RangeStep=1;Chart.Begin();Chart.Reset(SonarPage.Ranges[1]);}

        internal void NextRange()
        {
            RangeStep = (RangeStep + 1) % SonarPage.Ranges.Length;
            Chart.Reset(SonarPage.Ranges[RangeStep]);nextDraw=0;
            station.Say("声呐图量程 " + (SonarPage.Ranges[RangeStep] / 1000f).ToString("0") + " km", "Sonar plot range " + (SonarPage.Ranges[RangeStep] / 1000f).ToString("0") + " km", 2f);
        }

        /// <summary>Each frame while the station is manned: the selection is kept, the page drawn five times a second.</summary>
        internal void Update()
        {
            AcousticCarrier c = Carrier();
            if (c == null || c.Own == null) return;
            if (suggest && c.Fire != null && c.Fire.Current == null) c.Fire.Select(c.Fire.Best());
            if (!On) return;
            bool live = SubmarineMapFog.AllowsLiveFactionIntel(station.Boat);
            if (lastLive == live && Time.unscaledTime < nextDraw) return;
            lastLive = live;
            nextDraw = Time.unscaledTime + 0.2f;
            if (page == null) page = Painter.Sheet("UT_Sonar_Page", SonarPage.W, SonarPage.H);
            RenderTexture before = RenderTexture.active;
            try
            {
                SonarPage.Draw(painter, page, c, AcousticDriver.Instance, Chart, Name(HelmAction.ActiveSonar));
                Draws++;
            }
            finally
            {
                RenderTexture.active = before;
            }
        }

        internal Rect PageRect(float k)
        {
            float w = SonarPage.W * k, h = SonarPage.H * k;
            return new Rect(Screen.width - w - 22f * k, Screen.height - h - 50f * k, w, h);
        }

        internal void Draw(float k, bool zh)
        {
            if (!On || page == null || Draws == 0 || Carrier() == null) return;
            Rect r = PageRect(k);
            GUI.DrawTexture(r, page, ScaleMode.StretchToFill, false);
            int size = Mathf.RoundToInt(13f * k);
            if (small == null || builtFor != size)
            {
                builtFor = size;
                small = new GUIStyle(GUI.skin.label);
                small.fontSize = size;
                small.normal.textColor = new Color(0.6f, 0.72f, 0.75f, 1f);
                small.alignment = TextAnchor.MiddleLeft;
                small.wordWrap = false;
            }
            Color old = GUI.color;
            GUI.color = new Color(0.04f, 0.07f, 0.09f, 0.78f);
            GUI.DrawTexture(new Rect(r.x, r.yMax + 2f * k, r.width, 24f * k), Texture2D.whiteTexture);
            GUI.color = old;
            string help=station.SelectedWireRun!=null ? (zh?"线导 #"+station.SelectedWireRun.WireNumber+" · 点击海面/右键改向 · Shift+"+Name(HelmAction.Shallower)+"/"+Name(HelmAction.Deeper)+" 深度":
                "Wire #"+station.SelectedWireRun.WireNumber+" · click sea / right-click to steer · Shift+"+Name(HelmAction.Shallower)+"/"+Name(HelmAction.Deeper)+" depth") :
                (zh?"滚轮缩放 · 点击航迹或海面 · 重点击轮换  ":"Wheel zoom · Click track/sea · Repeat to cycle  ")+
                Name(HelmAction.ClearTrack)+(zh?" 清锁  ":" clear  ")+Name(HelmAction.NextTrack)+(zh?" 下个  ":" next  ")+Name(HelmAction.PlotRange)+(zh?" 居中":" center");
            if (station.SelectedWireRun==null && (station.SelectedStore!=null || PlayerSelection!=null || Undertow.Stores.MapStorePoint.Active(station.Boat.Ship,null))) help=station.AimSummary(zh);
            GUI.Label(new Rect(r.x + 8f * k, r.yMax + 2f * k, r.width - 16f * k, 24f * k), help, small);
        }

        private static string Name(HelmAction a)
        {
            string s = HelmSettings.KeyOf(a).ToString();
            if (s.StartsWith("Alpha")) s = s.Substring(5);
            return s;
        }

        internal void Release()
        {
            if (page == null) return;
            page.Release();
            UnityEngine.Object.Destroy(page);
            page = null;
        }
    }
}
