using System.Collections.Generic;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Undertow.Helm;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>A player's explicit pin on the original game map. It remains at the submitted map location.</summary>
    public sealed class MapStorePoint : MonoBehaviour
    {
        public bool Marked {get; private set;}
        public GlobalPosition Point {get;private set;}
        public TorpedoRun Latest {get;private set;}
        public int Submissions {get;private set;}
        internal static int ShortcutFrame {get;private set;}

        internal static bool CanMarkAircraft(bool isServer, bool localPilot, bool fleetSupported)
        {
            return localPilot && (isServer || fleetSupported);
        }

        private static bool CanMark(Unit unit)
        {
            if(!unit || unit.disabled || !Datum.origin) return false;
            var boat=unit.GetComponent<SubmarinePlatform>();
            if (!boat)
            {
                var plane = unit as Aircraft;
                Aircraft local;
                if (plane)
                {
                    bool server = plane.IsServer;
                    bool pilot = server ? PracticeBoard.Local(unit) : GameManager.GetLocalAircraft(out local) && local == plane;
                    return CanMarkAircraft(server, pilot, !server && HelmStation.Instance && HelmStation.Instance.Network.FleetSupported());
                }
                return unit.IsServer && PracticeBoard.Local(unit);
            }
            var helm=HelmStation.Instance;
            return helm && helm.Active && helm.Boat==boat && (unit.IsServer || helm.RemoteChartEnabled);
        }
        public static bool Set(Unit unit,GlobalPosition point)
        {
            if(!CanMark(unit) || !Finite(point.x) || !Finite(point.y) || !Finite(point.z)) return false;
            var state=unit.GetComponent<MapStorePoint>() ?? unit.gameObject.AddComponent<MapStorePoint>();
            if(PracticeBoard.Selection(unit)!=PracticeTarget.None && !PracticeBoard.Select(unit,PracticeTarget.None)) return false;
            state.Point=point;
            state.Marked=true;
            if(unit.GetComponent<SubmarinePlatform>()) HelmStation.Instance.OnStorePinPlaced();
            return true;
        }
        private static bool Finite(float x) { return !float.IsNaN(x) && !float.IsInfinity(x); }
        public static void Clear(Unit unit)
        {
            var state=unit ? unit.GetComponent<MapStorePoint>() : null;
            if(state) state.Marked=false;
        }
        /// <summary>The mouse button that locks a target or sea point on the original map once a weapon is selected.</summary>
        internal const int AimButton = 1;
        internal const string NeedWeaponZh = "请先点击上方【选武器】再右键锁定目标或海面";
        internal const string NeedWeaponEn = "Select a weapon in the bar above first, then right-click a target or the sea";
        internal const string GuideZh = "选武器后右键点目标/海面定距锁定";
        internal const string GuideEn = "Select weapon, then right-click a target or the sea to lock";
        private static readonly MapAimGesture gesture = new MapAimGesture();
        private static Unit pressedUnit;
        private static readonly List<RaycastResult> hits = new List<RaycastResult>();
        private static readonly System.Reflection.FieldInfo airbaseLayerField = HarmonyLib.AccessTools.Field(typeof(DynamicMap),"airbaseLayer");

        /// <summary>
        /// The pointer is over something that is not the map: our own bar, or any panel drawn on top of it. The map
        /// itself, the unit and airbase icons on it and its information layer are all the map: a right-click on an
        /// enemy's icon locks that enemy.
        /// </summary>
        internal static bool OverControl(DynamicMap map)
        {
            if (OverBar() || Boss.K99BConsole.OverBar()) return true;
            var events = EventSystem.current;
            if (!events) return false;
            hits.Clear();
            events.RaycastAll(new PointerEventData(events) { position = Input.mousePosition }, hits);
            foreach (var hit in hits)
            {
                if (!(hit.module is GraphicRaycaster)) continue;
                return BlocksMap(hit.gameObject,map.mapImage ? map.mapImage.gameObject : null,delegate(GameObject top) { return OnMapLayer(map,top); });
            }
            return false;
        }

        private static bool OnMapLayer(DynamicMap map,GameObject top)
        {
            if (!top) return false;
            if (top.GetComponentInParent<MapIcon>()) return true;
            var airbases=airbaseLayerField!=null ? airbaseLayerField.GetValue(map) as GameObject : null;
            return Under(top,map.mapImage ? map.mapImage.gameObject : null) || Under(top,map.iconLayer) || Under(top,map.infoLayer) || Under(top,airbases);
        }

        private static bool Under(GameObject top,GameObject layer)
        {
            return layer && top.transform.IsChildOf(layer.transform);
        }

        internal static bool BlocksMap(GameObject top,GameObject mapImage)
        {
            return !ReferenceEquals(top,mapImage);
        }

        /// <summary>The topmost graphic under the pointer blocks the map unless it is the map's picture or lies on one of its layers.</summary>
        internal static bool BlocksMap(GameObject top,GameObject mapImage,System.Predicate<GameObject> onMapLayer)
        {
            if (!BlocksMap(top,mapImage)) return false;
            return onMapLayer==null || !onMapLayer(top);
        }

        internal static float DragExtent(float previous,Vector2 start,Vector2 at)
        {
            return Mathf.Max(previous,(at-start).sqrMagnitude);
        }

        internal static bool IsClick(float extent,float seconds,bool validPress,bool validRelease)
        {
            return validPress && validRelease && extent<=36f && seconds<=.45f;
        }

        /// <summary>
        /// The original map's own right-click (a white waypoint for the selected unit) is held back only while the
        /// captain is aiming with a weapon selected; every other button and every other moment is the game's.
        /// </summary>
        internal static bool SuppressNativeClick(int button,bool mapAim,bool weaponSelected)
        {
            return button==AimButton && mapAim && weaponSelected;
        }

        internal static void CancelPress() { pressedUnit = null; gesture.Cancel(); }

        internal static void Poll(Unit unit)
        {
            var station=HelmStation.Instance;
            var chart=SceneSingleton<DynamicMap>.i;
            if (station && station.Boat && station.Boat.Ship==unit && (!station.MapAim || !chart)) CancelPress();
            if (station && station.Boat && station.Boat.Ship==unit && station.MapAim && chart)
            {
                // Left click and left drag are the original map's alone. Aiming is a short right-click.
                bool down=Input.GetMouseButtonDown(AimButton), up=Input.GetMouseButtonUp(AimButton);
                bool onMap=(down || up) && chart.IsCursorInMapRectangle() && !OverControl(chart);
                if (down) pressedUnit=unit;
                // a live friendly HT-533 picked on the stock map is taken for wire steering (Pass 3A-2)
                Display.WireGuideHud.SyncMapIconSelection(station,chart);
                var boss=Boss.K99BConsole.Current;
                bool wire=station.SelectedWireRun!=null || station.Network.SelectedRemoteWire!=0;
                if(boss!=null)
                {
                    boss.Poll(chart,wire);
                    if(boss.Picking && !wire) {CancelPress();return;}
                }
                bool weapon=TrackStoreCard.For(station.SelectedStore)!=null;
                var outcome=gesture.Step(down,up,pressedUnit==unit,Input.mousePosition,Time.unscaledTime,onMap,weapon || station.SelectedWireRun!=null || station.Network.SelectedRemoteWire != 0);
                if (up) pressedUnit=null;
                GlobalPosition point;
                if (outcome==MapAimOutcome.Lock && chart.TryGetCursorCoordinates(out point))
                {
                    // while a wire-guided torpedo is selected the right-click steers it, it does not move the launch aim
                    if (!Display.WireGuideHud.TryHandleMapRightClick(station,point)) SelectAt(station,chart,point);
                }
                else if (outcome==MapAimOutcome.NeedWeapon) station.ReportStoreNotice(NeedWeaponZh,NeedWeaponEn,4f);
                if (station.SelectedStore=="SLB-36" && !station.Network.Remote) SyncNativeSelection(station,chart,false);
                else nativeHostiles.Clear();
            }
            if (!DynamicMap.mapMaximized || !Input.GetKeyDown(KeyCode.F9) ||
                (!Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt)) || HelmStation.Typing() || !CanMark(unit)) return;
            ShortcutFrame=Time.frameCount;
            if(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) {Clear(unit);return;}
            var map=SceneSingleton<DynamicMap>.i;
            GlobalPosition at;
            if (map && map.TryGetCursorCoordinates(out at) && Set(unit,at)) return;
            Clear(unit);
            var helm=HelmStation.Instance;
            if (helm && helm.Boat && helm.Boat.Ship==unit)
                helm.ReportStoreNotice("鼠标未指向可标记的地图区域", "Point the mouse inside the map to set a pin", 4f);
        }

        /// <summary>
        /// The fire-control bar on the original map: top centre, clear of the game's own prompts and gauges along the
        /// foot of the screen (where it used to lie across "select an airbase").
        /// </summary>
        internal static Rect BarRect(float screenWidth)
        {
            float width=Mathf.Max(320f,Mathf.Min(760f,screenWidth-260f));
            return new Rect((screenWidth-width)/2f,10f,width,64f);
        }
        private static Rect Bar { get { return BarRect(Screen.width); } }
        internal static bool OverBar()
        {
            return Display.TacticalMapSonarLayer.OverSearchButton() || Bar.Contains(new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y)) ||
                   Display.WireGuideHud.OverStrip(HelmStation.Instance);
        }
        private static float Scale(DynamicMap map)
        {
            return map.mapImage && map.mapDimension>0f ? 900f*map.mapImage.transform.lossyScale.x/map.mapDimension : 0f;
        }
        private static Vector2 ScreenPoint(DynamicMap map,double x,double z,float scale)
        {
            Vector3 origin=map.mapImage.transform.position;
            return new Vector2(origin.x+(float)x*scale,Screen.height-origin.y-(float)z*scale);
        }
        private static void SelectAt(HelmStation station,DynamicMap map,GlobalPosition at)
        {
            var ship=station.Boat.Ship;
            var driver=Acoustics.AcousticDriver.Instance;
            var carrier=station.ChartCarrier;
            float scale=Scale(map);
            if (scale <= 0f) return;
            if (carrier == null || carrier.Own == null)
            {
                // The first remote chart may still be in flight. A map point needs no contact data.
                if (station.SelectedStore == "SLB-36") LockMirvAim(station, ship, at, null, null, scale);
                else if (TorpedoRun.Conventional(station.SelectedStore) || StrategicTrajectory.IsStrategicLaunch(station.SelectedStore))
                    Set(ship, at);
                return;
            }
            double nearest=12f/scale;
            Tracks.Track pick=null;
            foreach(var track in carrier.Own.Tracks)
            {
                if(track.Dropped || track.Empty || track.Iff==Tracks.TrackIff.Friendly) continue;
                double d=TrackStoreCard.Distance(track.X-at.x,track.Z-at.z);
                if(d<=nearest) {nearest=d;pick=track;}
            }
            TrackingInfo native=null;
            Unit observed=null;
            if(Display.SubmarineMapFog.AllowsLiveFactionIntel(station.Boat) && ship.NetworkHQ && ship.NetworkHQ.trackingDatabase != null)
                foreach(var entry in ship.NetworkHQ.trackingDatabase.Values)
                {
                    Unit target;
                    if(entry==null || !entry.Observed() || !entry.TryGetUnit(out target) || !target ||
                        target.disabled || target.NetworkHQ==ship.NetworkHQ) continue;
                    var pos=entry.lastKnownPosition;
                    double d=TrackStoreCard.Distance(pos.x-at.x,pos.z-at.z);
                    if(d>=nearest) continue;
                    nearest=d;native=entry;observed=target;
                }
            if(native!=null)
            {
                if (station.Network.Remote)
                {
                    station.Network.ChartCommand(new ChartOrder {Action=ChartAction.Observe,Observed=observed.NetId});
                    return;
                }
                pick=Observe(driver,carrier,native,observed);
            }
            // the SLB-36 takes up to three aims: each right-click adds one (or takes it off again)
            if (station.SelectedStore=="SLB-36") { LockMirvAim(station,ship,at,pick,observed,scale); return; }
            if(pick!=null) station.SelectMapTrack(pick);
            else if (TorpedoRun.Conventional(station.SelectedStore) || StrategicTrajectory.IsStrategicLaunch(station.SelectedStore)) Set(ship,at);
        }

        /// <summary>A right-click with the SLB-36 selected: the unit, the track or the sea there becomes (or stops being) one of its aims.</summary>
        private static void LockMirvAim(HelmStation station,Unit ship,GlobalPosition at,Tracks.Track pick,Unit observed,float scale)
        {
            var queue=MirvTargetQueue.For(ship);
            if (queue==null) return;
            MirvAimEntry entry;
            if (observed)
            {
                entry=MirvTargetQueue.EntryFor(observed);
                if (pick!=null) entry.TrackId=pick.Id;
            }
            else if (pick!=null)
            {
                Unit behind=station.ResolveTrackUnit(pick);
                entry=new MirvAimEntry {Point=new GlobalPosition((float)pick.X,at.y,(float)pick.Z),TargetUnit=behind,TrackId=pick.Id,Label=pick.Label};
            }
            else entry=new MirvAimEntry {Point=at,Label=string.Format("({0:0.0}, {1:0.0})",at.x/1000f,at.z/1000f)};
            // a second click within 14 px (150 m at least) of a sea aim takes it off again
            MirvQueueChange change=queue.AddOrToggle(entry,Mathf.Max(MirvToggleRadiusM,14f/Mathf.Max(1e-6f,scale)));
            // the old single pin would only confuse the aims
            Clear(ship);
            int n=queue.Count;
            string name=string.IsNullOrEmpty(entry.Label) ? "" : " "+Content.UndertowCampaignMissions.ContactLabel(entry.Label);
            if (change==MirvQueueChange.Removed) station.ReportStoreNotice("已移除目标"+name+" · 目标 "+n+"/3","Target removed"+name+" · "+n+"/3",3f);
            else if (change==MirvQueueChange.Replaced) station.ReportStoreNotice("目标已满，替换最早目标 · M3"+name,"Queue full: oldest replaced · M3"+name,3f);
            else if (change==MirvQueueChange.Added) station.ReportStoreNotice("M"+n+" 已锁定"+name+" · 目标 "+n+"/3","M"+n+" locked"+name+" · "+n+"/3",3f);
        }

        /// <summary>A sea aim within this of another is the same aim (a second click takes it off), m.</summary>
        internal const float MirvToggleRadiusM = 150f;

        /// <summary>The hostile units the game's own map and HUD have selected now (at most what the SLB-36 can take is synced).</summary>
        static readonly List<Unit> selectedUnits=new List<Unit>(16);
        private static readonly List<Unit> nativeHostiles = new List<Unit>();
        internal static int NativeHostileCount { get { return nativeHostiles.Count; } }

        /// <summary>
        /// Reads the game's own multi-target selection (the selected unit icons on the map, and the combat HUD's target
        /// list) and, when it has changed and holds hostile units, takes up to three of them as the SLB-36's aims.
        /// <paramref name="force"/> syncs whatever is selected now (the bar's Sync button).
        /// </summary>
        private static void SyncNativeSelection(HelmStation station,DynamicMap chart,bool force)
        {
            nativeHostiles.Clear();
            var ship=station.Boat ? station.Boat.Ship : null;
            var queue=MirvTargetQueue.For(ship);
            if (queue==null) return;
            queue.DowngradeUnobservedEntries(station.Boat);
            if (!Display.SubmarineMapFog.AllowsLiveFactionIntel(station.Boat)) return;
            var selected=selectedUnits;selected.Clear();
            try
            {
                if (chart && chart.selectedIcons!=null)
                    foreach (MapIcon icon in chart.selectedIcons)
                    {
                        var unitIcon=icon as UnitMapIcon;
                        if (unitIcon && unitIcon.unit) selected.Add(unitIcon.unit);
                    }
                CombatHUD hud=SceneSingleton<CombatHUD>.i;
                if (hud)
                {
                    List<Unit> targets=hud.GetTargetList();
                    if (targets!=null) selected.AddRange(targets);
                }
            }
            catch (System.Exception) { }
            var candidates = MirvTargetQueue.HostileOnly(ship, selected);
            for (int i = 0; i < candidates.Count; i++)
            {
                MirvAimEntry aim;
                if (Display.SubmarineMapFog.TryAuthorizedAimForUnit(station.Boat, candidates[i], out aim))
                    nativeHostiles.Add(candidates[i]);
            }
            bool changed=queue.NativeSelectionChanged(nativeHostiles);
            if ((!changed && !force) || nativeHostiles.Count==0) return;
            if (queue.SyncFromNativeTargets(ship,nativeHostiles) || force)
            {
                Clear(ship);
                int n=Mathf.Min(nativeHostiles.Count,MirvTargetQueue.MaxTargets);
                station.ReportStoreNotice("已同步原版锁定目标 "+n+" 个 · 目标 "+queue.Count+"/3","Synced "+n+" native target(s) · "+queue.Count+"/3",3f);
            }
        }

        internal static Tracks.Track Observe(Acoustics.AcousticDriver driver,Acoustics.AcousticCarrier carrier,TrackingInfo native,Unit observed)
        {
            if (carrier == null || !Display.SubmarineMapFog.AllowsLiveFactionIntel(carrier.Boat)) return null;
            var pos=native.lastKnownPosition;
            var target=driver.CarrierOf(observed);
            int id=target!=null ? target.Source.Id : -System.Math.Abs(observed.GetInstanceID());
            var r=new Tracks.ContactReport { Kind=Tracks.ReportKind.Visual, SensorTag="LINK", Time=driver.World.Now,
                ContactSerial=id, SensorId=carrier.Source.Id, Fingerprint=id, TruthId=id, X=pos.x, Z=pos.z,
                SensorX=carrier.Source.X,SensorZ=carrier.Source.Z,AlongSigma=50f,AcrossSigma=50f,SolutionPct=92f,
                Iff=Tracks.TrackIff.Hostile, IdentifiedName=observed.definition ? observed.definition.unitName : observed.unitName };
            driver.World.Submit(r,carrier.Own);
            return carrier.Own.TrackOf(r.SensorId,id);
        }

        private static void Line(Vector2 a,Vector2 b)
        {
            var before=GUI.matrix;
            Vector2 delta=b-a;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,a);
            GUI.DrawTexture(new Rect(a.x,a.y,delta.magnitude,1.5f),Texture2D.whiteTexture);
            GUI.matrix=before;
        }
        internal static void DrawHelmMap(HelmStation station)
        {
            if(Event.current.type!=EventType.Repaint) return;
            var map=SceneSingleton<DynamicMap>.i;
            if(!map)return;
            bool zh=HelmSettings.Chinese();
            var card=TrackStoreCard.For(station.SelectedStore);
            float scale=Scale(map);
            if(card!=null && scale>0 && Event.current.type==EventType.Repaint)
            {
                var own=station.Boat.Ship.GlobalPosition();
                Vector2 centre=ScreenPoint(map,own.x,own.z,scale);
                float radius=card.RangeMetres*scale;
                var color=GUI.color;
                GUI.color=new Color(.3f,.85f,.78f,.8f);
                Vector2 last=centre+Vector2.right*radius;
                for(int i=1;i<=64;i++)
                {
                    float a=i*Mathf.PI/32;
                    Vector2 next=centre+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius;
                    Line(last,next);last=next;
                }
                var track=station.SelectedTrack;
                var pin=Active(station.Boat.Ship,station.SelectedStore);
                var queue=station.SelectedStore=="SLB-36" ? MirvTargetQueue.Existing(station.Boat.Ship) : null;
                if (queue!=null && queue.Count>0) DrawMirvAims(station.Boat,map,queue,centre,scale);
                else if(pin || track!=null) Line(centre,pin ? ScreenPoint(map,pin.Point.x,pin.Point.z,scale) : ScreenPoint(map,track.X,track.Z,scale));
                GUI.color=color;
            }
            DrawBar(station,card,zh);
        }

        internal static GlobalPosition VisibleAim(SubmarinePlatform boat, MirvAimEntry aim)
        {
            return Display.SubmarineMapFog.CanFollowContact(boat, aim.TargetUnit) ? aim.CurrentPoint() : aim.Point;
        }

        private static readonly Color[] mirvColours = { new Color(1f,.42f,.3f,.95f), new Color(1f,.78f,.25f,.95f), new Color(.95f,.45f,.95f,.95f) };
        private static GUIStyle badge;

        /// <summary>The SLB-36's aims on the map: a numbered line to each, its badge (M1-M3), a ring on it and a dashed ring of its warhead's lethal radius.</summary>
        private static void DrawMirvAims(SubmarinePlatform boat,DynamicMap map,MirvTargetQueue queue,Vector2 centre,float scale)
        {
            if (badge==null)
            {
                badge=new GUIStyle(GUI.skin.box) {fontSize=12,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,padding=new RectOffset(2,2,1,1)};
                badge.normal.textColor=Color.white;
            }
            float lethal=Content.NuclearEffects.LethalRadiusMetres(StrategicTrajectory.Slb36RvYieldKt)*scale;
            for (int i=0;i<queue.Count;i++)
            {
                MirvAimEntry aim=queue[i];
                GlobalPosition at = Display.SubmarineMapFog.CanFollowContact(boat, aim.TargetUnit) ? aim.CurrentPoint() : aim.Point;
                Vector2 p=ScreenPoint(map,at.x,at.z,scale);
                GUI.color=mirvColours[i%mirvColours.Length];
                Line(centre,p);
                Ring(p,7f,16,false);
                if (lethal>9f) Ring(p,lethal,48,true);
                if (Bar.Contains(p)) continue;
                GUI.Label(new Rect(p.x+8f,p.y-22f,30f,18f),"M"+(i+1),badge);
                if (!string.IsNullOrEmpty(aim.Label)) GUI.Label(new Rect(p.x+40f,p.y-22f,180f,20f),Content.UndertowCampaignMissions.ContactLabel(aim.Label));
            }
        }

        private static void Ring(Vector2 centre,float radius,int segments,bool dashed)
        {
            Vector2 last=centre+Vector2.right*radius;
            for (int k=1;k<=segments;k++)
            {
                float a=k*Mathf.PI*2f/segments;
                Vector2 next=centre+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius;
                if (!dashed || (k&1)==0) Line(last,next);
                last=next;
            }
        }

        private static GUIStyle barTitle, barHint, barButton;
        private static Texture2D barPlate, barEdge;
        private static Texture2D Flat(Color colour)
        {
            var t=new Texture2D(1,1,TextureFormat.RGBA32,false) {hideFlags=HideFlags.HideAndDontSave};
            t.SetPixel(0,0,colour);
            t.Apply();
            return t;
        }

        private static void DrawBar(HelmStation station,TrackStoreCard card,bool zh)
        {
            if (barTitle==null || !barPlate)
            {
                barPlate=Flat(new Color(.02f,.09f,.14f,.88f));
                barEdge=Flat(new Color(.35f,.86f,.92f,.9f));
                barTitle=new GUIStyle(GUI.skin.label) {fontSize=15,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip,wordWrap=false};
                barTitle.normal.textColor=new Color(.93f,.98f,1f);
                barHint=new GUIStyle(barTitle) {fontSize=13,fontStyle=FontStyle.Normal};
                barHint.normal.textColor=new Color(1f,.86f,.42f);
                barButton=new GUIStyle(GUI.skin.button) {fontSize=14,fontStyle=FontStyle.Bold};
            }
            var bar=Bar;
            GUI.DrawTexture(bar,barPlate);
            GUI.DrawTexture(new Rect(bar.x,bar.yMax-2f,bar.width,2f),barEdge);
            if (Display.WireGuideHud.ActiveOnMap(station)) Display.WireGuideHud.DrawMapStrip(station,zh);
            float pad=10f, row=26f;
            string title=card==null ? (zh ? "潜艇火控 · 请选武器" : "Submarine fire control · Select weapon") : station.AimSummary(zh);
            GUI.Label(new Rect(bar.x+pad,bar.y+4f,bar.width-2f*pad,row),title,barTitle);
            float y=bar.y+4f+row+2f, w=96f, x=bar.x+pad;
            if(Display.MapInput.Button(new Rect(x,y,w,row),zh ? "选武器" : "Weapon",barButton))
            {
                if(Boss.K99BConsole.Current!=null) Boss.K99BConsole.Current.UseStores();
                station.CycleMapWeapon();
            }
            x+=w+6f;
            if(Display.MapInput.Button(new Rect(x,y,w,row),zh ? "发射" : "Launch",barButton) && card!=null) station.SubmitStore();
            x+=w+6f;
            if(Display.MapInput.Button(new Rect(x,y,w,row),zh ? "清除" : "Clear",barButton))
            {
                Clear(station.Boat.Ship);
                station.ClearStoreTrack();
                var aims=MirvTargetQueue.Existing(station.Boat.Ship);
                if (aims!=null) aims.Clear();
            }
            x+=w+10f;
            // the game's own hostile selection can be taken as the SLB-36's aims at any time
            if (station.SelectedStore=="SLB-36" && NativeHostileCount>0 && !station.Network.Remote)
            {
                if(Display.MapInput.Button(new Rect(x-4f,y,w,row),zh ? "同步锁定" : "Sync",barButton)) SyncNativeSelection(station,SceneSingleton<DynamicMap>.i,true);
                x+=w+6f;
            }
            // Core 0.0.31: the boat's sonar is worked from the M-map too (the mini sonar page starts closed)
            float sw=88f;
            if (!station.Network.Remote && x+sw<=bar.xMax-pad)
            {
                bool pinging=station.ActiveSonarOn;
                if(Display.MapInput.Button(new Rect(x,y,sw,row),zh ? (pinging ? "主动声呐 开" : "主动声呐 关") : (pinging ? "Active ON" : "Active OFF"),barButton)) station.ToggleMapActiveSonar();
                x+=sw+6f;
                var tow=station.Boat.TowArray;
                if (tow!=null && x+sw<=bar.xMax-pad)
                {
                    bool towOut=tow.State==TowArrayState.Deployed || tow.State==TowArrayState.Deploying;
                    if(Display.MapInput.Button(new Rect(x,y,sw,row),zh ? (towOut ? "拖曳阵 收" : "拖曳阵 放") : (towOut ? "Tow: in" : "Tow: out"),barButton)) station.ToggleMapTowArray();
                    x+=sw+6f;
                }
            }
            // what happened last while it is fresh, the way to aim otherwise
            string hint=station.ShowingStoreReply ? station.StoreStatus : (zh ? GuideZh : GuideEn);
            GUI.Label(new Rect(x,y,bar.xMax-pad-x,row),hint,barHint);
        }

        internal double DistanceFrom(Unit unit)
        {
            var here=unit.transform.position.ToGlobalPosition();
            return TrackStoreCard.Distance((double)Point.x-here.x,(double)Point.z-here.z);
        }
        public static MapStorePoint Active(Unit unit,string model)
        {
            if(!unit) return null;
            if(unit.GetComponent<SubmarinePlatform>())
            {
                if(model!=null && model!="IRM-S2U" && !TorpedoRun.Conventional(model) && !StrategicTrajectory.IsStrategicLaunch(model)) return null;
            }
            else if(!PracticeBoard.Supported(model) && model!="IRM-S2U") return null;
            var state=unit.GetComponent<MapStorePoint>();
            return state && state.Marked ? state : null;
        }
        internal static DrillResult Validate(Unit unit,string model)
        {
            var state=Active(unit,model);
            if(!state) return DrillResult.Shown;
            if(!CanMark(unit)) return DrillResult.NotLocal;
            var aircraft=unit as Aircraft;
            if(aircraft && aircraft.IsLanded()) return DrillResult.Grounded;
            var card=TrackStoreCard.For(model);
            return card!=null && card.WithinDistance(state.DistanceFrom(unit)) ? DrillResult.Shown : DrillResult.OutsideChart;
        }
        internal static bool Accept(Unit carrier,string model,GameObject visual)
        {
            var state=Active(carrier,model);
            if(!state) return false;
            var ticket=visual.AddComponent<MapStoreTicket>();
            ticket.Prep(state,carrier,model,state.Point);
            state.Submissions++;
            return true;
        }
        internal void Depart(Unit carrier,string model,GlobalPosition goal,GameObject visual)
        {
            if(Latest && Latest.Resolved) Destroy(Latest.gameObject);
            Latest=TorpedoRun.BeginAtPoint(this,carrier,model,goal,visual);
        }
        internal void RecordBoatRun(TorpedoRun run)
        {
            if(Latest && Latest!=run && Latest.Resolved) Destroy(Latest.gameObject);
            Latest=run;
            Submissions++;
        }
        public static string Status(Unit unit,bool chinese)
        {
            var state=unit ? unit.GetComponent<MapStorePoint>() : null;
            if(!state || !state.Marked) return chinese ? "地图指针：左 Alt+F9 设落点" : "Map cursor: Left Alt+F9 sets a pin";
            string status=state.Latest ? (chinese?state.Latest.StatusZh:state.Latest.StatusEn) : null;
            return string.Format("{0}  {1}{2}",chinese?"落点":"Pin",TrackStoreCard.FormatDistance(state.DistanceFrom(unit)),
                status==null ? "" : " · "+status);
        }
        internal static void Draw(Unit unit,Rect area,bool chinese,GUIStyle label)
        {
            var state=unit ? unit.GetComponent<MapStorePoint>() : null;
            float clearWidth=state && state.Marked ? Mathf.Min(area.width*.18f,area.height*2.6f) : 0f;
            GUI.Label(new Rect(area.x,area.y,area.width-clearWidth,area.height),Status(unit,chinese),label);
            if(clearWidth==0f) return;
            Rect button=new Rect(area.xMax-clearWidth,area.y,clearWidth,area.height);
            if(GUI.Button(button,GUIContent.none)) Clear(unit);
            GUI.Label(new Rect(button.x+4,button.y,button.width-4,button.height),chinese?"清除":"Clear",label);
        }
    }

    internal enum MapAimOutcome
    {
        None,
        /// <summary>A short right-click on the map with a weapon selected: lock what is there.</summary>
        Lock,
        /// <summary>The same click with no weapon selected: say so, do nothing.</summary>
        NeedWeapon
    }

    /// <summary>
    /// The aiming click on the original map as a small machine, so that it can be checked without a mouse: pressed on
    /// the map, never moved more than six pixels, let go on the map within 0.45 s. Anything else is the player
    /// turning the view or changing their mind.
    /// </summary>
    internal sealed class MapAimGesture
    {
        private bool pressed, valid;
        private Vector2 start;
        private float downTime, extent;

        internal bool Pressed { get { return pressed; } }
        internal void Cancel() { pressed=false; }

        /// <summary>
        /// One frame. <paramref name="down"/> and <paramref name="up"/> are the aim button's edges (the right button's:
        /// the left button never reaches this), <paramref name="owner"/> whether the press belongs to this boat.
        /// </summary>
        internal MapAimOutcome Step(bool down,bool up,bool owner,Vector2 pointer,float time,bool overMap,bool weaponSelected)
        {
            if (down)
            {
                pressed=true;
                valid=overMap;
                start=pointer;
                downTime=time;
                extent=0f;
            }
            if (pressed && owner) extent=MapStorePoint.DragExtent(extent,start,pointer);
            if (!up) return MapAimOutcome.None;
            bool clicked=pressed && owner && MapStorePoint.IsClick(extent,time-downTime,valid,overMap);
            pressed=false;
            if (!clicked) return MapAimOutcome.None;
            return weaponSelected ? MapAimOutcome.Lock : MapAimOutcome.NeedWeapon;
        }
    }

    internal sealed class MapStoreTicket : MonoBehaviour
    {
        private MapStorePoint state;
        private Unit carrier;
        private string model;
        private GlobalPosition goal;
        internal void Prep(MapStorePoint map,Unit unit,string id,GlobalPosition point)
        { state=map;carrier=unit;model=id;goal=point; }
        internal static bool Depart(GameObject visual)
        {
            var ticket=visual.GetComponent<MapStoreTicket>();
            if(!ticket || !ticket.state || !ticket.carrier) return false;
            ticket.state.Depart(ticket.carrier,ticket.model,ticket.goal,visual);
            Destroy(ticket);
            return true;
        }
    }
}
