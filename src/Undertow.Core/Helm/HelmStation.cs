using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using BepInEx.Configuration;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    /// <summary>Mouse (or a test script) for the helm camera.</summary>
    public interface IHelmLook
    {
        /// <summary>Look movement this frame: x to the right, y up.</summary>
        Vector2 Look();
        /// <summary>Wheel this frame, positive = closer.</summary>
        float Zoom();
    }

    internal sealed class MouseLook : IHelmLook
    {
        public Vector2 Look()
        {
            // the right button turns the view, so that the pointer stays free for the rest of the screen
            if (!Input.GetMouseButton(1)) return Vector2.zero;
            return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
        }

        public float Zoom()
        {
            return Mathf.Clamp(Input.mouseScrollDelta.y, -3f, 3f);
        }
    }

    /// <summary>
    /// The helm station (design 14.7 level 2 "manual control", 14.9): one player takes one boat by hand. Engine order
    /// telegraph, rudder, depth presets, masts, crash dive and emergency blow, an outside view and the periscope, and a
    /// display of what the boat is doing. Depth keeping, trim, the seabed and crush-depth limits stay with the boat.
    ///
    /// A client requests the seat from the host and sends navigation orders while the host simulates the ship.
    /// </summary>
    public class HelmStation : MonoBehaviour
    {
        public static HelmStation Instance { get; private set; }
        public static bool AtHelm { get { return Instance && Instance.Active && Instance.Boat; } }
        /// <summary>Where the camera takes its look and zoom input from; tests replace it.</summary>
        public static IHelmLook LookInput = new MouseLook();

        public SubmarinePlatform Boat { get; private set; }
        public HelmCameraState Camera { get; private set; }
        public bool Active
        {
            get { return !ReferenceEquals(Boat, null); }
        }
        /// <summary>Index into DepthPresets of the last preset ordered, -1 after a fine step.</summary>
        public int PresetIndex { get; private set; }
        public float[] DepthPresets = new float[0];

        private readonly bool[] injectedDown = new bool[(int)HelmAction.Count];
        private readonly bool[] injectedHeld = new bool[(int)HelmAction.Count];
        /// <summary>Tests: treat the Shift key as held.</summary>
        public bool ScriptedShift;

        private readonly List<Rewired.ActionElementMap> silenced = new List<Rewired.ActionElementMap>();
        internal readonly HelmMapKeys MapKeys = new HelmMapKeys();
        private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
        private CameraBaseState stateBefore;
        private Unit followedBefore;
        private bool localSeat;
        private float rudder;
        private float blowHeld;
        private string notice = "";
        private float noticeUntil;
        internal HelmNetwork Network { get; private set; }
        /// <summary>The client has requested a seat and is waiting for the host's reply.</summary>
        public bool RequestPending { get { return Network != null && Network.Pending; } }
        private HelmHud hud;
        private bool hudErrorReported;
        private HelmSonar sonar;
        private HelmChooser chooser;
        public bool PickerOpen { get { return chooser!=null && chooser.Open; } }
        public int PickerCount { get { return PickerOpen ? chooser.Count : 0; } }
        public float SonarRange { get { return sonar.Chart.Range; } }
        public Vector2 SonarCenterOffset { get { return new Vector2((float)sonar.Chart.OffsetX,(float)sonar.Chart.OffsetZ); } }
        public bool SonarTrackScreen(int id,out Vector2 point){return sonar.ScreenPoint(id,out point);}
        internal bool SonarOwnsWheel {get{return sonar!=null && sonar.OwnsWheel(Input.mousePosition);}}
        private static bool PanelAtPointer()
        {
            // Core 0.0.31: the pilot's ASW bar on the M-map is a panel too (its buttons never reach the stock map)
            if (Display.TacticalMapSonarLayer.OverAswBar()) return true;
            var h=Instance;
            if (!h) return false;
            return (h.MapAim && MapStorePoint.OverBar()) ||
                   (h.chooser!=null && ((h.PickerOpen && h.chooser.OverPanel) ||
                       (Time.frameCount>0 && h.chooser.ClosedAt==Time.frameCount))) ||
                   (h.sonar!=null && h.sonar.OwnsPointer(Input.mousePosition));
        }

        // MapControls also updates the map transform, keyboard pan, icons and camera. Only
        // replace its pointer input reads. Panel clicks never suspend those other updates.
        private static IEnumerable<CodeInstruction> MapPointerInputs(IEnumerable<CodeInstruction> code)
        {
            var axis=AccessTools.Method(typeof(Rewired.Player),"GetAxis",new[]{typeof(string)});
            var button=AccessTools.Method(typeof(Rewired.Player),"GetButtonDown",new[]{typeof(string)});
            var mouse=AccessTools.Method(typeof(Input),"GetMouseButton",new[]{typeof(int)});
            var mouseDown=AccessTools.Method(typeof(Input),"GetMouseButtonDown",new[]{typeof(int)});
            foreach (var op in code)
            {
                string replacement=op.Calls(axis) ? "MapAxis" : op.Calls(button) ? "MapButton" : op.Calls(mouse) ? "MapMouse" :
                    op.Calls(mouseDown) ? "MapMouseDown" : null;
                if (replacement!=null) { op.opcode=OpCodes.Call; op.operand=AccessTools.Method(typeof(HelmStation),replacement); }
                yield return op;
            }
        }
        private static float MapAxis(Rewired.Player player,string action)
        {
            return action=="Zoom View" && Input.mouseScrollDelta.y!=0 && PanelAtPointer() ? 0 : player.GetAxis(action);
        }
        private static bool MapMouse(int button)
        {
            return Input.GetMouseButton(button) && !PanelAtPointer();
        }
        private static bool MapButton(Rewired.Player player,string action)
        {
            if (!player.GetButtonDown(action)) return false;
            return !(Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) || !PanelAtPointer();
        }
        // The map's own right-click drops a waypoint for the unit selected on it. While the captain aims with a
        // weapon selected that click locks a target instead; nothing else of the map's mouse is touched, and the
        // left button (select, drag to pan) is the game's alone.
        private static bool MapMouseDown(int button)
        {
            if (!Input.GetMouseButtonDown(button)) return false;
            // Core 0.0.31: a press on the pilot's ASW bar ("投浮标" / "吊放" / "清锁") never selects a stock unit under it
            if (Display.TacticalMapSonarLayer.OverAswBar()) return false;
            var h=Instance;
            return !MapStorePoint.SuppressNativeClick(button,h && h.MapAim,
                h && (TrackStoreCard.For(h.SelectedStore)!=null || h.SelectedWireRun!=null ||
                    (Boss.K99BConsole.Current!=null && Boss.K99BConsole.Current.Picking)));
        }
        internal string CrashKeyLabel
        {
            get {var k=HelmSettings.KeyOf(HelmAction.CrashDive);
                return (ChartEnabled && sonar.Visible && k==HelmSettings.KeyOf(HelmAction.ClearTrack)?"Shift+":"")+k;}
        }
        // Native flags (menu, map, chat and others) are shared. Release only the bit owned by this panel.
        private const CursorFlags PanelCursorFlag = (CursorFlags)(1 << 20);
        public bool PanelPointerActive { get; private set; }

        private void SetPanelPointer(bool visible)
        {
            if (PanelPointerActive == visible) return;
            CursorManager.SetFlag(PanelCursorFlag, visible);
            PanelPointerActive = visible;
        }

        private void LateUpdate()
        {
            if (Active) Display.SubmarineMapFog.Tick();
            // MouseLook already reserves right-drag for the outside and periscope cameras.
            if(sonar!=null)sonar.PlacePointer();
            bool clickable = PickerOpen || (Active && Boat && !DynamicMap.mapMaximized && (Boat.Fortress || StoresOpen || (sonar!=null && sonar.Visible)));
            SetPanelPointer(clickable && !Input.GetMouseButton(1));
        }

        private void OnDisable()
        {
            Display.SubmarineMapFog.Reset();
            if (chooser!=null) chooser.Close();
            SetPanelPointer(false);
            if (sonar!=null) sonar.HidePointer();
            var cabin=Boat ? Boat.GetComponent<Content.SubmarineAudio>() : null;
            if (cabin) cabin.StopCabin();
        }

        /// <summary>The sonar page of the station (tests switch it and count its pictures).</summary>
        public bool SonarOn
        {
            get { return sonar != null && sonar.On; }
            set { if (sonar != null) sonar.On = value; }
        }

        public int SonarDraws
        {
            get { return sonar != null ? sonar.Draws : 0; }
        }
        public int TowPanelDraws { get { return sonar != null ? sonar.TowDraws : 0; } }

        public bool StoresOpen { get; private set; }
        public string SelectedStore
        {
            get
            {
                if (!Active || hud == null) return null;
                if (hud.Inventory.PayloadPage && VisiblePayloadBay != null) return VisiblePayloadBay.Model;
                return hud.Inventory.SelectedModel;
            }
        }
        internal Undertow.Tracks.Track SelectedTrack { get { return sonar.PlayerSelection; } }
        internal void SelectMapTrack(Undertow.Tracks.Track track) { sonar.Select(track); }
        internal void CycleMapWeapon() { if(VisibleStores!=null) hud.Inventory.NextMapWeapon(VisibleStores, VisiblePayloadBay); }
        internal bool RemoteChartEnabled {get{return Network.Remote && Network.FleetSupported();}}
        internal bool ChartEnabled {get{return !Network.Remote || RemoteChartEnabled;}}
        internal Undertow.Acoustics.AcousticCarrier ChartCarrier {get{return sonar.Carrier();}}
        /// <summary>Core 0.0.31: the boat's active sonar pings (the M-map bar's switch and the HUD summary read it).</summary>
        internal bool ActiveSonarOn
        {
            get
            {
                var d=Undertow.Acoustics.AcousticDriver.Instance;
                var c=ChartCarrier;
                return d!=null && c!=null && d.ActiveSonar(c);
            }
        }
        /// <summary>Core 0.0.31: the active sonar switched from the M-map fire-control bar.</summary>
        internal void ToggleMapActiveSonar() { sonar.ToggleActive(); }
        /// <summary>Core 0.0.31: the towed array deployed / recovered from the M-map fire-control bar (the mini page may be closed).</summary>
        internal void ToggleMapTowArray() { sonar.ToggleTow(); }
        internal bool MapAim { get { return Active && Boat && !PickerOpen && ChartEnabled && !Typing() &&
            DynamicMap.mapMaximized; } }

        /// <summary>This boat's SLB-36 aims (docs/SPEC.md 9.4); null without a boat.</summary>
        internal MirvTargetQueue MirvQueue { get { return Boat && Boat.Ship ? MirvTargetQueue.For(Boat.Ship) : null; } }

        /// <summary>The SLB-36 fire-control line: how many of the three aims are held, and how to add one.</summary>
        internal string MirvSummary(bool zh)
        {
            var queue=MirvQueue;
            int count=queue!=null ? queue.Count : 0;
            string line=zh ? "SLB-36 · 目标 "+count+"/"+MirvTargetQueue.MaxTargets+" (右键追加)"
                : "SLB-36 · targets "+count+"/"+MirvTargetQueue.MaxTargets+" (right-click to add)";
            if (count>0 && Boat && Boat.Ship)
            {
                var card=TrackStoreCard.For("SLB-36");
                var own=Boat.Ship.GlobalPosition();
                for (int i=0;i<count;i++)
                {
                    GlobalPosition at=MapStorePoint.VisibleAim(Boat, queue[i]);
                    double distance=TrackStoreCard.Distance((double)at.x-own.x,(double)at.z-own.z);
                    line+=" · M"+(i+1)+" "+TrackStoreCard.FormatDistance(distance)+(card!=null && !card.WithinDistance(distance) ? (zh ? " 超射程" : " OUT") : "");
                }
            }
            if (Boat != null && !StrategicTrajectory.CanLaunchSlb36(Boat.Depth)) line += zh ? " · 需 ≤35 m" : " · need <=35 m";
            return line;
        }

        internal string AimSummary(bool zh)
        {
            if (SelectedStore=="SLB-36" && MirvQueue!=null &&
                (MirvQueue.Count>0 || (!MapStorePoint.Active(Boat.Ship,SelectedStore) && SelectedTrack==null))) return MirvSummary(zh);
            var card=TrackStoreCard.For(SelectedStore);
            string label=card==null ? "" : SelectedStore+" · "+(zh ? card.GuidanceZh : card.GuidanceEn);
            var pin=MapStorePoint.Active(Boat.Ship,SelectedStore);
            var track=SelectedTrack;
            double distance=0;
            bool bearing=false;
            bool located=pin || TryGetStoreTrackDistance(out distance,out bearing);
            if(pin) distance=pin.DistanceFrom(Boat.Ship);
            if(track!=null) label+=" · "+track.Label+" "+Content.UndertowCampaignMissions.TrackName(track)+" "+track.Iff+" "+track.SolutionPct.ToString("0")+"%"+
                (track.Coasting ? (zh ? " 外推" : " COAST") : "");
            if(located) label+=bearing ? (zh ? " · 仅方位" : " · bearing only") : " · "+TrackStoreCard.FormatDistance(distance);
            if (located && (pin || track!=null))
            {
                var own=Boat.Ship.GlobalPosition();
                float direction=Undertow.Acoustics.AcousticModel.Bearing(own.x,own.z,pin ? pin.Point.x : track.X,pin ? pin.Point.z : track.Z);
                label+=" · "+direction.ToString("000")+"°";
            }
            if(card!=null) label+=" / "+TrackStoreCard.FormatDistance(card.RangeMetres);
            if (track!=null && !pin && !bearing && !Tracks.TrackDesignator.CanFireTrack(track)) label+=zh ? " · 解算不足" : " · insufficient solution";
            else if(located && !bearing && card!=null) label+=card.WithinDistance(distance) ? (zh ? " 射程内" : " IN RANGE") : (zh ? " 超射程" : " OUT OF RANGE");
            if (SelectedStore == "SLB-36" && Boat != null && !StrategicTrajectory.CanLaunchSlb36(Boat.Depth)) label += zh ? " · 需 ≤35 m" : " · need <=35 m";
            return label;
        }
        public int SelectedTrackId { get { var t = sonar != null ? sonar.PlayerSelection : null; return t != null ? t.Id : 0; } }
        internal string SelectedTrackLabel { get { var t = sonar.PlayerSelection; return t != null ? t.Label : null; } }
        internal bool TryGetStoreTrackDistance(out double metres, out bool bearingOnly)
        {
            var track=sonar.PlayerSelection;
            metres=0;
            bearingOnly=false;
            if(track==null || !Boat || !Boat.Ship || !Datum.origin) return false;
            var at=Boat.Ship.transform.position.ToGlobalPosition();
            metres=TrackStoreCard.Distance((double)(float)track.X-at.x,(double)(float)track.Z-at.z);
            bearingOnly=!Undertow.Tracks.TrackDesignator.HasRangeEstimate(track);
            return !double.IsNaN(metres) && !double.IsInfinity(metres);
        }
        private string storeReply;
        private float storeReplyUntil;
        private int submitFrame = -1;

        private TorpedoRun selectedWireRun;
        /// <summary>
        /// The wire-guided torpedo the captain is steering (Pass 3A-2): one of this boat's own HT-533s with its wire intact,
        /// else null (a run that ended, a parted wire or another boat clears it).
        /// </summary>
        internal TorpedoRun SelectedWireRun
        {
            get
            {
                if (!selectedWireRun || selectedWireRun.Resolved || !selectedWireRun.WireIntact || !Boat || selectedWireRun.OwnerShip != Boat.Ship)
                    selectedWireRun = null;
                return selectedWireRun;
            }
            set { selectedWireRun = value; }
        }

        /// <summary>
        /// The depth keys with Shift step the selected wire-guided torpedo's ordered depth instead of the boat's fine depth
        /// (Pass 3A-2). False: no wire torpedo selected, Shift not held, or neither key pressed.
        /// </summary>
        private bool WireDepthKeys(bool up, bool down)
        {
            TorpedoRun run = SelectedWireRun;
            if (run == null || (!up && !down) || !Shift()) return false;
            float depth = run.StepWireDepth(up ? -1 : 1);
            Say("线导深度: " + (depth > 0f ? depth.ToString("0") + " m" : "自动"),
                "Wire depth: " + (depth > 0f ? depth.ToString("0") + " m" : "AUTO"), 2.5f);
            return true;
        }

        internal TorpedoRun VisibleRun { get { return Active && !Network.Remote ? TorpedoRun.Latest(Boat) : null; } }
        internal bool ShowingStoreReply { get { return Time.unscaledTime < storeReplyUntil && !string.IsNullOrEmpty(storeReply); } }

        public string LatestStoreResult
        {
            get
            {
                TorpedoRun run = VisibleRun;
                return run == null ? null : (HelmSettings.Chinese() ? run.StatusZh : run.StatusEn);
            }
        }

        internal string StoreStatus { get { return ShowingStoreReply ? storeReply : LatestStoreResult; } }

        internal void ReportStoreNotice(string zh, string en, float seconds)
        {
            Say(zh, en, seconds);
            storeReply = notice;
            storeReplyUntil = noticeUntil;
        }

        internal void ClearStoreNotice() { storeReply = null; }

        internal void ClearStoreTrack()
        {
            if(!Active || Typing()) return;
            sonar.ClearSelection();
            if (MirvQueue!=null) MirvQueue.Clear();
            ClearStoreNotice();
        }

        internal void OnStorePinPlaced() { if(sonar!=null) sonar.ClearSelection(); ClearStoreNotice(); }

        internal void SubmitStore(bool practice = false)
        {
            if (!Active || (!StoresOpen && TrackStoreCard.For(SelectedStore)==null) || Typing() || submitFrame == Time.frameCount) return;
            // the dedicated payload page launches its own model, and only where this helm can see the bay
            if (hud.Inventory.PayloadPage && (VisiblePayloadBay == null || !StrategicTrajectory.IsStrategicLaunch(SelectedStore))) return;
            submitFrame = Time.frameCount;
            string zh, en;
            string model = SelectedStore;
            int track = SelectedTrackId;
            bool accepted = false;
            if (RemoteChartEnabled && !practice && TorpedoRun.Conventional(model))
            {
                var pin=MapStorePoint.Active(Boat.Ship,model);
                if (pin || Tracks.TrackDesignator.CanFireTrack(SelectedTrack))
                {
                    Network.ChartCommand(new ChartOrder {Action=ChartAction.Launch,Model=model,Track=pin ? 0 : track,
                        X=pin ? pin.Point.x : 0f,Z=pin ? pin.Point.z : 0f});
                    zh="已提交火控请求"; en="Fire order sent";
                }
                else if (track>0) {zh="航迹解算不足，库存已保留"; en="Insufficient firing solution. Stock retained";}
                else {zh="未选择航迹或地图落点，库存已保留"; en="Select a track or a map pin. Stock retained";}
            }
            else if (Network.Remote) { zh = "发射仅对主机艇长台开放"; en = "Launch is available at the host's helm only"; }
            else if (model == null) { zh = "请在库存中选择型号"; en = "Select a model in the inventory"; }
            else if (StrategicTrajectory.IsStrategicLaunch(model) && practice)
            {
                zh = "专用载荷不支持演练"; en = "No practice mode for dedicated payloads";
            }
            else if (StrategicTrajectory.IsStrategicLaunch(model)) accepted = LaunchStrategic(model, out zh, out en);
            else if (TorpedoRun.Conventional(model) && !practice)
            {
                if(MapStorePoint.Active(Boat.Ship,model)) accepted=TorpedoRun.TryLaunchPin(Boat,model,out zh,out en);
                else if(track>0) accepted=TorpedoRun.TryLaunch(Boat,model,track,out zh,out en);
                else { zh="未选择航迹或地图落点，库存已保留"; en="Select a track or a map pin. Stock retained"; }
            }
            else if (practice && (track>0 || MapStorePoint.Active(Boat.Ship,model)))
            { zh="请先清除所选航迹或落点，再进行无目标练习"; en="Clear the selected track or pin before practicing"; }
            else if (!TorpedoRun.UsesTrack(model,track) && StoreDrill.Supports(model)) {
                var drill = StoreDrill.Boat(Boat,model);
                ReportStoreNotice(StoreDrill.Message(drill,model,true,Boat.Ship),StoreDrill.Message(drill,model,false,Boat.Ship),4f);
                return;
            }
            else if (!TorpedoRun.UsesTrack(model,track)) { zh = model + " 暂不支持发射"; en = model + " is unavailable for launch"; }
            else if (hud.Inventory.SelectedLine.Count == 0) { zh = model + " 库存已耗尽"; en = model + " is out of stock"; }
            else if (track == 0) { zh = "请用 " + HelmSettings.KeyOf(HelmAction.NextTrack) + " 选定航迹"; en = "Select a track with " + HelmSettings.KeyOf(HelmAction.NextTrack); }
            else { accepted = TorpedoRun.TryLaunch(Boat, model, track, out zh, out en); }
            if (accepted) { ClearStoreNotice(); Say(zh, en, 3f); }
            else ReportStoreNotice(zh, en, 3f);
        }

        /// <summary>The live launch of the boat's Poseidon or SLB-36 at a map pin or the selected track (host helm only).</summary>
        internal void LaunchPayload() { SubmitStore(false); }

        private bool LaunchStrategic(string model, out string zh, out string en)
        {
            StrategicPayloadBay bay = VisiblePayloadBay;
            zh = "发射仅对主机艇长台开放"; en = "Launch is available at the host's helm only";
            if (Network.Remote || bay == null || !Boat || !Boat.Ship) return false;
            zh = "本艇没有此专用载荷"; en = "This boat carries no such payload";
            if (bay.Model != model) return false;
            int slot = PayloadPageOpen ? SelectedPayloadSlot : bay.FirstLoadedSlot();
            zh = "没有已装填的专用载荷槽位"; en = "No loaded payload slot";
            if (slot < 0) return false;
            // an SLB-36 with aims locked on the map: one warhead to each (up to three)
            var queue = MirvQueue;
            if (model == "SLB-36" && queue != null && queue.Count > 0)
            {
                MirvAimEntry[] aims = queue.Snapshot();
                for (int i = 0; i < aims.Length; i++)
                {
                    if (!Display.SubmarineMapFog.CanFollowContact(Boat, aims[i].TargetUnit)) aims[i].TargetUnit = null;
                    if (aims[i].IsUnit) { aims[i].Point = aims[i].CurrentPoint(); continue; }
                    // a track's aim goes where the track is now
                    Undertow.Tracks.Track held = aims[i].TrackId > 0 ? FindOwnTrack(aims[i].TrackId) : null;
                    if (held != null && !held.Empty && !held.Dropped)
                        aims[i].Point = new GlobalPosition((float)held.X, aims[i].Point.y, (float)held.Z);
                }
                bool launched = bay.TryLaunch(slot, aims, out zh, out en);
                if (launched) queue.Clear();
                return launched;
            }
            MapStorePoint pin = MapStorePoint.Active(Boat.Ship, model);
            Undertow.Tracks.Track track = SelectedTrack;
            GlobalPosition goal;
            string label;
            int trackId = 0;
            Unit targetUnit = null;
            if (pin)
            {
                goal = pin.Point;
                label = string.Format("{0} ({1:0.0}, {2:0.0})", model, goal.x / 1000f, goal.z / 1000f);
            }
            else if (track != null && !track.Empty && !track.Dropped)
            {
                if (!Tracks.TrackDesignator.CanFireTrack(track))
                {
                    zh = "此航迹解算不足。请设置地图落点"; en = "Insufficient firing solution. Set a map pin to specify a position";
                    return false;
                }
                GlobalPosition here = Boat.Ship.transform.position.ToGlobalPosition();
                goal = new GlobalPosition((float)track.X, here.y, (float)track.Z);
                label = track.Label;
                trackId = track.Id;
                targetUnit = ResolveTrackUnit(track);
            }
            else
            {
                zh = "未选择航迹或地图落点，载荷已保留"; en = "Select a track or a map pin. Payload retained";
                return false;
            }
            return bay.TryLaunch(slot, goal, targetUnit, trackId, label, out zh, out en);
        }

        /// <summary>This boat's own track with the given id, or null.</summary>
        internal Undertow.Tracks.Track FindOwnTrack(int id)
        {
            var carrier = sonar != null ? sonar.Carrier() : null;
            return carrier != null && carrier.Own != null ? carrier.Own.Find(id) : null;
        }

        /// <summary>A truth ID identifies a candidate. Only a current HQ observation permits live tracking.</summary>
        internal Unit ResolveTrackUnit(Undertow.Tracks.Track track)
        {
            if (track == null || track.TruthId == 0 || !Boat || !Boat.Ship ||
                !Display.SubmarineMapFog.AllowsLiveFactionIntel(Boat)) return null;
            FactionHQ hq = Boat.Ship.NetworkHQ;
            if (!hq || hq.trackingDatabase == null) return null;
            if (track.TruthId > 0)
            {
                Undertow.Acoustics.AcousticDriver driver = Undertow.Acoustics.AcousticDriver.Instance;
                if (!driver) return null;
                for (int i = 0; i < driver.Carriers.Count; i++)
                {
                    Undertow.Acoustics.AcousticCarrier c = driver.Carriers[i];
                    if (c != null && c.Source != null && c.Source.Id == track.TruthId)
                        return Display.SubmarineMapFog.CanFollowContact(Boat, c.Unit) ? c.Unit : null;
                }
            }
            else
            {
                foreach (TrackingInfo observed in hq.trackingDatabase.Values)
                {
                    Unit u;
                    if (observed != null && observed.Observed() && observed.TryGetUnit(out u) && u &&
                        -Math.Abs((long)u.GetInstanceID()) == track.TruthId &&
                        Display.SubmarineMapFog.CanFollowContact(Boat, u)) return u;
                }
            }
            return null;
        }
        public bool ShowingStoreIllustration { get { return StoresOpen && hud != null && hud.Inventory.ShowingIllustration; } }
        internal void CloseInventory() { StoresOpen = false; }
        public int StorePageDraws { get { return hud != null ? hud.StorePageDraws : 0; } }
        internal TubeRack VisibleTubes { get { return Boat != null && Boat.Ship != null && !Network.Remote && Boat.Ship.LocalSim ? Boat.Tubes : null; } }
        /// <summary>The 650 mm WH-650 rack as the local helm sees it (docs/SPEC.md 8.4); null on a boat without one.</summary>
        internal TubeRack VisibleHeavyTubes { get { return Boat != null && Boat.Ship != null && !Network.Remote && Boat.Ship.LocalSim ? Boat.HeavyTubes : null; } }
        public int ReadyTubeCount { get { return CountTubes(TubeState.Ready); } }
        public int LoadingTubeCount { get { return CountTubes(TubeState.Reloading); } }
        public int ReloadRingDraws { get { return hud != null ? hud.Inventory.ReloadRingDraws : 0; } }
        public bool PayloadPageOpen { get { return StoresOpen && hud != null && hud.Inventory.PayloadPage; } }
        public int SelectedPayloadSlot { get { return PayloadPageOpen && VisiblePayloadBay != null && VisiblePayloadBay.Count > 0 ? hud.Inventory.PayloadSlot : -1; } }
        public int PayloadPageDraws { get { return hud != null ? hud.Inventory.PayloadDraws : 0; } }
        internal bool HasPayloadPage { get { return Boat != null && Boat.Spec != null && (Boat.Spec.Key == "UT_Warden" || Boat.Spec.Key == "UT_Maelstrom"); } }
        internal StrategicPayloadBay VisiblePayloadBay { get { return HasPayloadPage && !Network.Remote && Boat.Ship != null && Boat.Ship.LocalSim ? Boat.PayloadBay : null; } }

        private int CountTubes(TubeState state)
        {
            TubeRack rack = VisibleTubes;
            if (rack == null) return -1;
            int matches = 0;
            for (int i = 0; i < rack.Count; i++) if (rack.State(i) == state) matches++;
            return matches;
        }
        private BoatStores remoteStores;
        private ushort[] lastStoreCounts;

        /// <summary>Inventory available to the current captain. A remote helm reads only acknowledged host counts.</summary>
        public BoatStores VisibleStores
        {
            get
            {
                if (Boat == null || Boat.Spec == null) return null;
                if (!Network.Remote) return Boat.Stores;
                StoreSnapshot snapshot = Network.State.Inventory;
                if (!ReferenceEquals(lastStoreCounts, snapshot.Counts))
                {
                    lastStoreCounts = snapshot.Counts;
                    if (remoteStores == null || !remoteStores.UpdateMirror(snapshot))
                        remoteStores = BoatStores.MirrorForClass(Boat.Spec.Key, snapshot);
                }
                return remoteStores;
            }
        }

        internal static void Install(ConfigFile config)
        {
            HelmSettings.Bind(config);
            GameObject go = new GameObject("Undertow.HelmStation");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            Instance = go.AddComponent<HelmStation>();
            // MapControls polls the Rewired Select/Zoom actions even when a uGUI graphic wins the raycast.
            var mapControls=HarmonyLib.AccessTools.Method(typeof(DynamicMap),"MapControls");
            if(mapControls!=null)new HarmonyLib.Harmony("undertow.helm.panelinput").Patch(mapControls,
                transpiler:new HarmonyLib.HarmonyMethod(typeof(HelmStation),"MapPointerInputs"));
            go.AddComponent<HarborStation>();
            go.AddComponent<HarborFleetMenu>();
            Display.SurfaceInspector.Install(go, config);
        }

        private void Awake()
        {
            Network = new HelmNetwork(this);
            hud = new HelmHud(this);
            sonar = new HelmSonar(this);
            chooser = new HelmChooser(this);
        }

        // ---------------------------------------------------------------- input

        /// <summary>Tests: one press of a helm key.</summary>
        public void Inject(HelmAction action)
        {
            injectedDown[(int)action] = true;
        }

        /// <summary>Tests: hold or release a helm key.</summary>
        public void Hold(HelmAction action, bool held)
        {
            injectedHeld[(int)action] = held;
        }

        private bool Down(HelmAction a)
        {
            if (injectedDown[(int)a])
            {
                injectedDown[(int)a] = false;
                return true;
            }
            KeyCode k = HelmSettings.KeyOf(a);
            if (k == KeyCode.E && HarborStation.ShortcutHeld()) return false;
            return k != KeyCode.None && !Typing() && Input.GetKeyDown(k) && !MapKeys.NativePress(k);
        }

        private bool Held(HelmAction a)
        {
            if (injectedHeld[(int)a]) return true;
            KeyCode k = HelmSettings.KeyOf(a);
            return k != KeyCode.None && !Typing() && Input.GetKey(k) && !MapKeys.NativePress(k);
        }

        private bool Shift()
        {
            return ScriptedShift || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        }

        /// <summary>A text field (chat) has the keyboard.</summary>
        internal static bool Typing()
        {
            if (NuclearOption.MissionEditorScripts.InputFieldChecker.InsideInputField) return true;
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            GameObject sel = es != null ? es.currentSelectedGameObject : null;
            if (!sel || !sel.activeInHierarchy) return false;
            var text = sel.GetComponent<TMPro.TMP_InputField>();
            if (text && text.isActiveAndEnabled && text.isFocused) return true;
            var input = sel.GetComponent<UnityEngine.UI.InputField>();
            return input && input.isActiveAndEnabled && input.isFocused;
        }

        // ---------------------------------------------------------------- taking and leaving the helm

        public void Say(string zh, string en, float seconds)
        {
            notice = HelmSettings.Chinese() ? zh : en;
            noticeUntil = Time.unscaledTime + seconds;
        }

        internal string Notice
        {
            get { return Time.unscaledTime < noticeUntil ? notice : ""; }
        }

        /// <summary>The nearest boat this player may steer: of the player's side, alive, with local control or a compatible host.</summary>
        public SubmarinePlatform FindBoat(out string whyNot)
        {
            whyNot = null;
            minimumRank = int.MaxValue;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm == null) return null;
            FactionHQ hq;
            bool sided = GameManager.GetLocalHQ(out hq) && hq != null;
            Vector3 from = csm.transform.position;
            SubmarinePlatform best = null;
            float bestDist = float.PositiveInfinity;
            bool anyRemote = false, anyOther = false, anyBusy = false;
            NuclearOption.Networking.Player captain;
            GameManager.GetLocalPlayer(out captain);
            bool remoteAllowed = sided && Network.Supported();
            foreach (SubmarinePlatform p in SubmarineRegistry.All)
            {
                if (p == null || p.Ship == null || p.Ship.disabled || p.Spec == null) continue;
                if ((sided && p.Ship.NetworkHQ != hq) || (captain && (!captain.HQ || captain.HQ != p.Ship.NetworkHQ)))
                {
                    anyOther = true;
                    continue;
                }
                if (p.Ship.LocalSim && !p.Ready) continue;
                var access = Access(p, captain);
                if (access == HelmReplyKind.RankRequired)
                {
                    minimumRank = Math.Min(minimumRank, HelmAccess.RequiredRank(p.Spec));
                    continue;
                }
                if (access != HelmReplyKind.Granted)
                {
                    anyBusy = true;
                    continue;
                }
                if (!p.Ship.LocalSim && p.Ship.NetId == 0) continue;
                if (!p.Ship.LocalSim && !remoteAllowed)
                {
                    anyRemote = true;
                    continue;
                }
                float d = (p.Ship.transform.position - from).sqrMagnitude;
                if (csm.followingUnit == p.Ship) d = -1f;      // the boat being looked at wins
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            if (best == null)
                whyNot = minimumRank != int.MaxValue ? "rank" : anyBusy ? "busy" : anyRemote ? "remote" : anyOther ? "other side" : "none";
            return best;
        }

        public bool TakeNearest()
        {
            Aircraft flying;
            if (GameManager.GetLocalAircraft(out flying) && flying != null)
            {
                Say("驾驶飞机时不能上艇长台", "You cannot take the helm while flying", 4f);
                return false;
            }
            string why;
            SubmarinePlatform boat = FindBoat(out why);
            if (boat == null)
            {
                if (why == "rank") RankNotice(minimumRank);
                else if (why == "busy") Say("艇长台已有人接管", "The helm is occupied", 4f);
                else if (why == "remote") Say("主机未开放远程艇长台", "Remote helm is unavailable on this host", 5f);
                else if (why == "other side") Say("没有本方潜艇可以接管", "No submarine of your side to take", 4f);
                else Say("没有可接管的潜艇", "No submarine to take", 4f);
                return false;
            }
            return Take(boat);
        }

        private int minimumRank;
        internal HelmReplyKind Access(SubmarinePlatform boat, NuclearOption.Networking.Player player)
        {
            if (!player && GameManager.gameState == GameState.Multiplayer) return HelmReplyKind.Unavailable;
            if (player && (!player.HQ || boat.Ship.NetworkHQ != player.HQ)) return HelmReplyKind.Unavailable;
            string name;
            bool self;
            if (Network.TryGetOccupant(boat,out name,out self)) return self ? HelmReplyKind.Granted : HelmReplyKind.Busy;
            if (boat.Ship.LocalSim && !HelmNetwork.MayBoard(player,boat)) return HelmReplyKind.Unavailable;
            return HelmAccess.Decide(boat.Spec, player ? (int?)player.PlayerRank : null, false);
        }

        internal void RankNotice(int required)
        {
            NuclearOption.Networking.Player player;
            int rank = GameManager.GetLocalPlayer(out player) && player ? player.PlayerRank : 0;
            Say("军衔不足：该艇需要军衔 " + required + "（当前 " + rank + "）",
                "Rank " + required + " required for this submarine (current: " + rank + ")", 4f);
        }

        internal void BusyNotice(SubmarinePlatform boat)
        {
            string name;
            bool self;
            if (Network.TryGetOccupant(boat,out name,out self) && !self)
                Say("该潜艇已由 " + name + " 操控", "Already manned by " + name, 4f);
            else Say("艇长台已有人接管", "The helm is occupied", 4f);
        }

        internal bool CanTake(SubmarinePlatform boat)
        {
            NuclearOption.Networking.Player captain;
            GameManager.GetLocalPlayer(out captain);
            var result = Access(boat, captain);
            if (result == HelmReplyKind.Granted) return true;
            if (result == HelmReplyKind.RankRequired) RankNotice(HelmAccess.RequiredRank(boat.Spec));
            else if (result == HelmReplyKind.Busy) BusyNotice(boat);
            else Say("无权接管该潜艇", "You cannot board this submarine", 4f);
            return false;
        }

        public bool Take(SubmarinePlatform boat)
        {
            if (boat == null || boat.Ship == null || boat.Spec == null || boat.Ship.disabled) return false;
            NuclearOption.Networking.Player captain;
            if (!CanTake(boat)) return false;
            if (Active && Boat == boat) return true;
            if (SceneSingleton<CameraStateManager>.i == null || Network.Pending) return false;
            if (boat.Ship.LocalSim && !boat.Ready) return false;
            if (Active) Leave(true);
            if (!boat.Ship.LocalSim) return Network.Request(boat);
            if (!Enter(boat, boat.Spec.PeriscopeDepth, boat.Spec.WorkingDepth)) return false;
            if (GameManager.GetLocalPlayer(out captain)) DisconnectRecovery.NotifyManned(boat, FleetRegistry.OwnerKey(captain));
            return true;
        }

        internal static void StartManual(SubmarinePlatform boat)
        {
            Telegraph now = Telegraph.Stop;
            float bestDiff = float.PositiveInfinity;
            for (int i = 0; i <= (int)Telegraph.AheadFlank; i++)
            {
                float diff = Mathf.Abs(PowerPlant.OrderedKnots(boat.Spec, (Telegraph)i) - boat.SpeedKnots);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    now = (Telegraph)i;
                }
            }
            boat.EngineOrder = now;
            boat.RudderOrder = 0f;
            boat.SetManualHelm(true);
        }

        private bool packNoticeShown;
        internal static bool CanRestoreFollow(bool active, bool disabled, bool destroyed)
        {
            return active && !disabled && !destroyed;
        }

        private static bool Available(Unit unit)
        {
            return unit && CanRestoreFollow(unit.isActiveAndEnabled, unit.disabled || unit.Networkdisabled,
                unit.NetworkunitState == Unit.UnitState.Destroyed);
        }

        internal bool Enter(SubmarinePlatform boat, float periscope, float working)
        {
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm == null) return false;
            if (Active || !CanTake(boat)) return false;
            stateBefore = csm.currentState;
            followedBefore = csm.followingUnit;
            // Detach the stock disable subscription before the helm's follow guard takes effect.
            if (followedBefore) csm.SetFollowingUnit(null);
            Boat = boat;
            StoresOpen = false;
            hud.Inventory.Reset();
            sonar.NewSeat();
            storeReply = null;
            submitFrame = -1;
            hudErrorReported = false;
            remoteStores = null;
            lastStoreCounts = null;
            DepthPresets = new float[] { 0f, periscope, 40f, 100f, Mathf.Round(0.6f * working), working };
            PresetIndex = NearestPreset(boat.OrderedDepth);
            localSeat = boat.Ship.LocalSim;
            if (localSeat) { StartManual(boat); Network.OccupancyChanged(); }
            rudder = boat.RudderOrder;
            blowHeld = 0f;

            if (Camera == null) Camera = new HelmCameraState();
            Camera.Boat = boat;
            Camera.PeriscopeView = false;
            csm.SwitchState(Camera);
            SilenceStockKeys();
            HideMenus();
            if (!packNoticeShown && !Content.UnitFactory.ContentReady)
            {
                packNoticeShown = true;
                Say(Content.UnitFactory.MissingZh, Content.UnitFactory.MissingEn, 8f);
            }
            else Say("已接管 " + boat.Ship.unitName, "You have the helm of " + boat.Ship.unitName, 4f);
            UndertowPlugin.Log.LogInfo("Undertow: helm station manned on " + boat.Ship.name + ".");
            return true;
        }

        /// <summary>Hands the boat back to its own AI. <paramref name="restoreCamera"/>: go back to the view from before.</summary>
        public void Leave(bool restoreCamera)
        {
            ExitStation(restoreCamera, true);
        }

        private void ExitStation(bool restoreCamera, bool voluntary)
        {
            SetPanelPointer(false);
            if (!Active)
            {
                if (Network.Pending) Network.CloseClient(voluntary);
                return;
            }
            // the boat goes back to its own crew, and that never pings
            try
            {
                sonar.Silence();
            }
            catch (Exception)
            {
            }
            SubmarinePlatform boat = Boat;
            if (boat)
            {
                var cabin=boat.GetComponent<Content.SubmarineAudio>();
                if (cabin) cabin.StopCabin();
            }
            MapStorePoint.CancelPress();
            selectedWireRun = null;
            Boat = null;
            Display.SubmarineMapFog.Reset();
            StoresOpen = false;
            hud.Inventory.Reset();
            sonar.ClearSelection();
            storeReply = null;
            remoteStores = null;
            lastStoreCounts = null;
            try
            {
                if (Network.Remote) Network.CloseClient(voluntary);
                if (localSeat && boat != null && boat.Ship != null) { boat.SetManualHelm(false); Network.OccupancyChanged(); }
            }
            catch (Exception)
            {
            }
            RestoreStockKeys();
            RestoreMenus();
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (restoreCamera && csm != null && csm.currentState == Camera)
            {
                if (Available(followedBefore)) csm.SetFollowingUnit(followedBefore);
                CameraBaseState back = stateBefore != null && stateBefore != Camera ? stateBefore : csm.freeState;
                // a state that followed a unit needs that unit: fall back to the free camera
                if (back != csm.freeState && csm.followingUnit == null) back = csm.freeState;
                csm.SwitchState(back);
            }
            followedBefore = null;
            stateBefore = null;
            UndertowPlugin.Log.LogInfo("Undertow: helm station left.");
        }

        /// <summary>
        /// The station's keys are only live while it is manned (design 14.9). The stock game uses most of them for flying
        /// and for its cameras (W/S/A/D, R, F, M, Space ...), so the stock bindings on exactly those keys are switched
        /// off for the time and switched back on when the station is left. Pause, chat and the rest keep working.
        /// </summary>
        private void SilenceStockKeys()
        {
            // Never forget a binding switched off before (a second Enter without a Leave): the stock C (Cancel /
            // Deselect), which shares a key with CrashDive / ClearTrack, would stay dead in every aircraft afterwards.
            if (silenced.Count > 0) RestoreStockKeys();
            silenced.Clear();
            Rewired.Player player = GameManager.playerInput;
            if (player == null) return;
            MapKeys.Read(player);
            HashSet<KeyCode> mine = new HashSet<KeyCode>();
            for (int i = 0; i < (int)HelmAction.Count; i++)
            {
                KeyCode k = HelmSettings.KeyOf((HelmAction)i);
                if (k != KeyCode.None) mine.Add(k);
            }
            foreach (Rewired.ControllerMap map in player.controllers.maps.GetAllMaps(Rewired.ControllerType.Keyboard))
            {
                foreach (Rewired.ActionElementMap m in map.AllMaps)
                {
                    if (!m.enabled || MapKeys.IsMap(m) || !mine.Contains(m.keyCode)) continue;
                    m.enabled = false;
                    silenced.Add(m);
                }
            }
        }

        private void RestoreStockKeys()
        {
            for (int i = 0; i < silenced.Count; i++)
            {
                try
                {
                    silenced[i].enabled = true;
                }
                catch (Exception)
                {
                }
            }
            silenced.Clear();
            MapKeys.Clear();
        }

        /// <summary>The faction / spawn menu would lie across the view.</summary>
        private void HideMenus()
        {
            hiddenCanvases.Clear();
            Canvas[] all = UnityEngine.Object.FindObjectsByType<Canvas>(UnityEngine.FindObjectsSortMode.InstanceID);
            for (int i = 0; i < all.Length; i++)
            {
                Canvas c = all[i];
                if (c == null || !c.enabled || !c.isRootCanvas || c.name != "MenuCanvas") continue;
                c.enabled = false;
                hiddenCanvases.Add(c);
            }
        }

        private void RestoreMenus()
        {
            for (int i = 0; i < hiddenCanvases.Count; i++)
                if (hiddenCanvases[i] != null) hiddenCanvases[i].enabled = true;
            hiddenCanvases.Clear();
        }

        private void OnDestroy()
        {
            if (Active) ExitStation(false, false);
            RestoreStockKeys();
            RestoreMenus();
            if (Network != null) Network.Dispose();
            if (hud != null) hud.Inventory.Release();
            if (sonar != null) sonar.Release();
        }

        // ---------------------------------------------------------------- each frame

        internal enum SeatAction { Lost, Picker, Continue }

        internal static SeatAction CheckSeat(bool active, bool valid, bool picker)
        {
            if (active && !valid) return SeatAction.Lost;
            return picker ? SeatAction.Picker : SeatAction.Continue;
        }

        private void Update()
        {
            try
            {
                Network.Tick();
                bool valid = Boat && Boat.isActiveAndEnabled && Available(Boat.Ship) && (!localSeat || Boat.Ship.LocalSim);
                if (valid && GameManager.gameState == GameState.Multiplayer)
                {
                    NuclearOption.Networking.Player captain;
                    valid = GameManager.GetLocalPlayer(out captain) && captain && captain.HQ && captain.HQ == Boat.Ship.NetworkHQ;
                }
                SeatAction action = CheckSeat(Active, valid, PickerOpen);
                if (action == SeatAction.Lost)
                {
                    if (PickerOpen) chooser.Close();
                    ExitStation(true, false);
                    Say("本艇已损失", "The boat is lost", 6f);
                    return;
                }
                // Seat heartbeats also request the next authoritative communications update.
                if (Active && Network.Remote) Network.Flush();
                // Always revalidate queued live unit targets independently of map focus, picker, or chat typing.
                if (Active && Boat && Boat.Ship)
                {
                    if (Boat.Fortress && Boat.Fortress.Console!=null && Input.GetKeyDown(KeyCode.C))
                        Boat.Fortress.Console.Send(Boss.K99BConsole.Action.Clear);
                    MirvTargetQueue activeQueue = MirvTargetQueue.Peek(Boat.Ship);
                    if (activeQueue != null) activeQueue.DowngradeUnobservedEntries(Boat);
                }
                if(action == SeatAction.Picker){MapStorePoint.CancelPress();chooser.Tick();return;}
                if(!Typing() && InMission() && !Network.Pending && HelmSettings.TakeHelm.Value.MainKey!=KeyCode.None &&
                    HelmSettings.TakeHelm.Value.IsDown()){chooser.Show();return;}
                if(Active && Boat && ChartEnabled) MapStorePoint.Poll(Boat.Ship);
                if (!Active)
                {
                    if (Network.Pending)
                    {
                        if (Down(HelmAction.Leave)) Network.Cancel();
                        return;
                    }
                    return;
                }
                CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
                // somebody else took the camera (the player switched view, or got into an aircraft): the station is left
                Aircraft flying;
                if (csm == null || csm.currentState != Camera || (GameManager.GetLocalAircraft(out flying) && flying != null))
                {
                    ExitStation(false, false);
                    return;
                }
                if (Typing())
                {
                    // Refresh cached sonar texture even during chat so comms loss hides faction contacts immediately.
                    if (Active && ChartEnabled) sonar.Update();
                    return;
                }
                if(Boat.Fortress && Boat.Fortress.Console!=null)
                {
                    var boss=Boat.Fortress;
                    if(!MapAim) boss.Console.ReleasePointer();
                    else if(!Held(HelmAction.RudderPort) && !Held(HelmAction.RudderStarboard))
                        Boat.RudderOrder=rudder=0;
                    if((boss.Rail.FireRequested || Network.Remote && (Down(HelmAction.RudderPort) || Down(HelmAction.RudderStarboard))) &&
                       (Held(HelmAction.RudderPort) || Held(HelmAction.RudderStarboard) || Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.D)))
                    {
                        boss.Console.Send(Boss.K99BConsole.Action.Steer);
                        if(Network.Remote && boss.Rail.FireRequested) boss.Console.Notify(Boss.K99BConsole.SteerNotice);
                    }
                }
                if(DynamicMap.mapMaximized)
                {
                    if(Down(HelmAction.Leave)) Leave(true);
                    else if(MapAim && Down(HelmAction.LaunchStore)) SubmitStore();
                    else if(SelectedWireRun!=null) WireDepthKeys(Down(HelmAction.Shallower),Down(HelmAction.Deeper));
                    return;
                }
                if (Boat.Elytra != null && Down(HelmAction.DeckCovers))
                {
                    Boat.Elytra.Toggle();
                    Say(Boat.Elytra.Open ? "舱盖预览：打开" : "舱盖预览：闭合",
                        Boat.Elytra.Open ? "Cover preview: opening" : "Cover preview: closing", 2f);
                }
                if (Down(HelmAction.StoresPage) && VisibleStores != null)
                {
                    if (StoresOpen) CloseInventory();
                    else { StoresOpen = true; hud.Inventory.Open(VisibleStores); }
                }
                bool changePayloadPage = Down(HelmAction.PayloadPage);
                if (StoresOpen)
                {
                    if (HasPayloadPage && changePayloadPage) hud.Inventory.TogglePayload(this);
                    if (Down(HelmAction.PreviousStore)) hud.Inventory.MoveSelection(-1, this);
                    if (Down(HelmAction.NextStore)) hud.Inventory.MoveSelection(1, this);
                }
                Steer(Time.unscaledDeltaTime);
                if (Active && Down(HelmAction.LaunchStore)) SubmitStore(Shift());
                if (Active && ChartEnabled) { sonar.WireRightClick(); sonar.Update(); }
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogError("Undertow: helm station error: " + ex);
                try
                {
                    ExitStation(true, false);
                }
                catch (Exception)
                {
                }
            }
        }

        private static bool InMission()
        {
            GameState gs = GameManager.gameState;
            return gs == GameState.SinglePlayer || gs == GameState.Multiplayer;
        }

        private int NearestPreset(float depth)
        {
            int best = 0;
            for (int i = 1; i < DepthPresets.Length; i++)
                if (Mathf.Abs(DepthPresets[i] - depth) < Mathf.Abs(DepthPresets[best] - depth)) best = i;
            return best;
        }

        private void OrderDepth(float depth)
        {
            Boat.EmergencyBlow = false;      // a new depth order ends an emergency blow
            Boat.OrderedDepth = Mathf.Clamp(depth, 0f, Network.Remote ? Network.State.Crush : Boat.Spec.CrushDepth);
        }

        private void Steer(float dt)
        {
            SubmarinePlatform b = Boat;
            // ---- engine order
            if (Down(HelmAction.TelegraphUp) && b.EngineOrder < Telegraph.AheadFlank) b.EngineOrder = b.EngineOrder + 1;
            if (Down(HelmAction.TelegraphDown) && b.EngineOrder > Telegraph.BackFull) b.EngineOrder = b.EngineOrder - 1;

            // ---- rudder: over while the key is held, back amidships when it is let go
            float want = (Held(HelmAction.RudderStarboard) ? 1f : 0f) - (Held(HelmAction.RudderPort) ? 1f : 0f);
            rudder = Mathf.MoveTowards(rudder, want, dt / 1.2f);
            b.RudderOrder = rudder;

            // ---- depth
            bool up = Down(HelmAction.Shallower), down = Down(HelmAction.Deeper);
            // Shift + depth keys steer a selected wire-guided torpedo's depth (Pass 3A-2), not the boat's fine step
            if (WireDepthKeys(up, down)) { up = false; down = false; }
            if (up || down)
            {
                if (Shift())
                {
                    float step = Mathf.Max(1f, HelmSettings.FineDepthStep.Value);
                    float draft = Network.Remote ? Network.State.Draft : b.SurfacedDraft;
                    float from = Mathf.Max(b.OrderedDepth, draft);
                    float to = from + (down ? step : -step);
                    if (!down && to <= draft + 0.5f) to = 0f;
                    OrderDepth(Mathf.Round(to));
                    PresetIndex = -1;
                }
                else
                {
                    int i = PresetIndex >= 0 ? PresetIndex : NearestPreset(b.OrderedDepth);
                    if (PresetIndex < 0)
                    {
                        // from a fine depth: to the next preset in that direction
                        i = -1;
                        if (down)
                        {
                            for (int k = 0; k < DepthPresets.Length; k++)
                                if (DepthPresets[k] > b.OrderedDepth + 0.5f) { i = k; break; }
                            if (i < 0) i = DepthPresets.Length - 1;
                        }
                        else
                        {
                            for (int k = DepthPresets.Length - 1; k >= 0; k--)
                                if (DepthPresets[k] < b.OrderedDepth - 0.5f) { i = k; break; }
                            if (i < 0) i = 0;
                        }
                    }
                    else i = Mathf.Clamp(i + (down ? 1 : -1), 0, DepthPresets.Length - 1);
                    PresetIndex = i;
                    OrderDepth(DepthPresets[i]);
                }
            }
            bool same=HelmSettings.KeyOf(HelmAction.CrashDive)==HelmSettings.KeyOf(HelmAction.ClearTrack);
            bool clearMode=sonar.Visible && ChartEnabled;
            bool scriptedCrash=injectedDown[(int)HelmAction.CrashDive];
            if ((!b.Fortress || !Input.GetKeyDown(KeyCode.C) || Shift()) && (!same || !clearMode || Shift() || scriptedCrash) && Down(HelmAction.CrashDive)) b.CrashDive = !b.CrashDive;
            if (clearMode && (!same || !Shift()) && Down(HelmAction.ClearTrack)) {
                MapStorePoint.Clear(b.Ship);sonar.ClearSelection();if(MirvQueue!=null) MirvQueue.Clear();ClearStoreNotice();Say("航迹选择已清除","Track selection cleared",2f);
            }
            if (b.EmergencyBlow)
            {
                blowHeld = 0f;
                if (Down(HelmAction.EmergencyBlow))
                {
                    b.EmergencyBlow = false;
                    b.OrderedDepth = 0f;
                    PresetIndex = 0;
                }
            }
            else if (Held(HelmAction.EmergencyBlow))
            {
                blowHeld += dt;
                if (blowHeld >= 1f && !Network.Remote && b.Flooding != null && b.Flooding.BlowAirFraction <= SubmarineFlooding.BlowEmptyFraction)
                {
                    // nothing left in the HPA bank: no blow to order (0.0.26)
                    blowHeld = 0f;
                    Say("高压气瓶已耗尽！请上浮或通气管充气", "HPA air bank empty! Surface or snorkel to recharge", 4f);
                }
                else if (blowHeld >= 1f)
                {
                    b.EmergencyBlow = true;
                    b.CrashDive = false;
                    PresetIndex = 0;
                    blowHeld = 0f;
                    Say("紧急吹除！", "Emergency blow!", 4f);
                }
            }
            else blowHeld = 0f;

            if ((!Network.Remote || b.Fortress) && Down(HelmAction.SilentRunning))
            {
                b.SilentRunning = !b.SilentRunning;
                Say(b.SilentRunning ? "静默航行：限速 " + b.Spec.SilentMaxKnots.ToString("0") + " 节" : "解除静默航行",
                    b.SilentRunning ? "Silent running: no faster than " + b.Spec.SilentMaxKnots.ToString("0") + " knots" : "Silent running ended", 3f);
            }

            // ---- views: the periscope only shows something while its head is out of the water
            bool scopeUp = b.Masts.Exposed(MastKind.Periscope, b.Depth);
            if (Down(HelmAction.SwitchView))
            {
                if (Camera.PeriscopeView) Camera.PeriscopeView = false;
                else if (scopeUp) Camera.PeriscopeView = true;
                else Say("潜望镜没有升出水面", "The periscope is not up and out of the water", 3f);
            }
            if (Camera.PeriscopeView && !scopeUp) Camera.PeriscopeView = false;

            if (Network.Remote)
            {
                if (RemoteChartEnabled)
                {
                    if (Down(HelmAction.SonarPage)) sonar.On=!sonar.On;
                    if (Down(HelmAction.PlotRange)) sonar.NextRange();
                    if (Down(HelmAction.NextTrack) && !PayloadPageOpen) sonar.NextTrack();
                    if (Down(HelmAction.ActiveSonar)) sonar.ToggleActive();
                    if (Down(HelmAction.Esm)) Network.ChartCommand(new ChartOrder {Action=ChartAction.Esm});
                    if (Down(HelmAction.Comms)) Network.ChartCommand(new ChartOrder {Action=ChartAction.Comms});
                    if (Down(HelmAction.HouseMasts)) Network.ChartCommand(new ChartOrder {Action=ChartAction.HouseMasts});
                    if (Down(HelmAction.Radar)) Network.ChartCommand(new ChartOrder {Action=ChartAction.Radar});
                    if (Down(HelmAction.Periscope)) Network.ChartCommand(new ChartOrder {Action=ChartAction.Periscope});
                }
                if (Down(HelmAction.Leave)) Leave(true);
                return;
            }

            // ---- masts
            if (Down(HelmAction.Periscope)) ToggleMast(MastKind.Periscope);
            if (Down(HelmAction.Esm)) ToggleMast(MastKind.Esm);
            if (Down(HelmAction.Comms)) ToggleMast(MastKind.Comms);
            if (Down(HelmAction.Snorkel)) ToggleMast(MastKind.Snorkel);
            if (Down(HelmAction.Radar)) ToggleMast(MastKind.Radar);
            if (Down(HelmAction.HouseMasts)) b.Masts.LowerAll();
            if (Down(HelmAction.Aip) && b.Spec.AipMinutes > 0f) b.Power.AipAllowed = !b.Power.AipAllowed;

            // ---- running orders: they cap the speed, the telegraph itself stays where it is
            if (Down(HelmAction.AvoidCavitation))
            {
                b.AvoidCavitation = !b.AvoidCavitation;
                Say(b.AvoidCavitation ? "避免空化：航速不超过当前深度的空化航速" : "解除避免空化",
                    b.AvoidCavitation ? "Avoiding cavitation: speed held under the cavitation speed for this depth" : "Cavitation limit lifted", 3f);
            }

            // ---- damage control (0.0.26): the bilge pumps' mode and where the repair party works
            if (b.Flooding != null && Down(HelmAction.DamageControlPump))
            {
                b.Flooding.CyclePumpMode();
                DamageControlPumpMode mode = b.Flooding.PumpMode;
                Say(mode == DamageControlPumpMode.Boost ? "损管排水：全力（+14 dB，耗电）" : mode == DamageControlPumpMode.Auto ? "损管排水：常规（+6 dB）" : "损管排水：静默（0 dB，不排水）",
                    mode == DamageControlPumpMode.Boost ? "Bilge pumps: Boost (+14 dB, battery)" : mode == DamageControlPumpMode.Auto ? "Bilge pumps: Auto (+6 dB)" : "Bilge pumps: Silent (0 dB, not pumping)", 3f);
            }
            if (b.Flooding != null && Down(HelmAction.DamageControlFocus))
            {
                b.Flooding.CycleFocusCompartment();
                int focus = b.Flooding.FocusCompartment;
                Say("损管重点：" + (focus == 0 ? "艏舱" : focus == 1 ? "中舱" : focus == 2 ? "艉舱" : "自动"),
                    "Damage-control focus: " + (focus == 0 ? "Bow" : focus == 1 ? "Midships" : focus == 2 ? "Stern" : "Auto"), 3f);
            }

            // ---- torpedo countermeasures (0.0.27): a soft decoy from real stock, and the ATT-16 hard-kill mode / shot
            if (b.Defense != null && Down(HelmAction.DeployDecoy))
            {
                string zh, en;
                b.Defense.DeploySoftDecoy(Shift(), out zh, out en);
                Say(zh, en, 3f);
            }
            if (b.Defense != null && Down(HelmAction.CountermeasureMode))
            {
                bool fitted = b.Stores != null && b.Stores.Find(StoreBay.Equipment, "ATT-16") != null;
                if (!fitted) Say("本艇未配备 ATT-16 反鱼雷拦截弹", "This boat does not carry ATT-16 interceptors", 3f);
                else if (Shift())
                {
                    string zh, en;
                    b.Defense.DeployHardKill(out zh, out en);
                    Say(zh, en, 3f);
                }
                else
                {
                    b.Defense.AutoHardKill = !b.Defense.AutoHardKill;
                    Say(b.Defense.AutoHardKill ? "ATT-16 自动反鱼雷拦截：开启 (2.5 km)" : "ATT-16 自动反鱼雷拦截：手动",
                        b.Defense.AutoHardKill ? "ATT-16 auto hard-kill: ON (2.5 km)" : "ATT-16 auto hard-kill: MANUAL", 3f);
                }
            }



            // ---- sonar: the page, the track selected, the active sonar (only a hand at the station ever switches that on)
            if (Down(HelmAction.SonarPage)) sonar.On = !sonar.On;
            // Core 0.0.31: L works whenever the helm is manned, the mini sonar page open or not
            if (HelmSonar.ShouldToggleTowFromHotkey(Down(HelmAction.TowArray), Active && Boat, StoresOpen)) sonar.ToggleTow();
            if (Down(HelmAction.PlotRange)) sonar.NextRange();
            if (Down(HelmAction.NextTrack) && !PayloadPageOpen) sonar.NextTrack();
            if (Down(HelmAction.ActiveSonar)) sonar.ToggleActive();

            if (Down(HelmAction.Leave)) Leave(true);
        }

        internal float BlowHeld
        {
            get { return blowHeld; }
        }

        private void ToggleMast(MastKind mast)
        {
            SubmarinePlatform b = Boat;
            if (!b.Masts.Fitted(mast))
            {
                Say("本艇没有这根桅杆", "This boat does not have that mast", 3f);
                return;
            }
            if (b.Masts.Damaged(mast))
            {
                Say("桅杆已损坏", "That mast is damaged", 3f);
                return;
            }
            bool raise = !b.Masts.Ordered(mast);
            if (raise && b.Depth > b.Spec.PeriscopeDepth + 5f)
            {
                Say("太深，升桅无用：先回到潜望深度", "Too deep for masts: come to periscope depth first", 4f);
                return;
            }
            b.Masts.Order(mast, raise);
            if (raise && Mathf.Abs(b.SpeedKnots) > b.Spec.MastMaxKnots)
                Say("航速超过 " + b.Spec.MastMaxKnots.ToString("0") + " 节，桅杆会损坏！", "Faster than " + b.Spec.MastMaxKnots.ToString("0") + " knots: the mast will be damaged!", 4f);
        }

        private void OnGUI()
        {
            if (hud == null) return;
            try
            {
                if(PickerOpen)return;
                if(DynamicMap.mapMaximized)
                {
                    if(Active && Boat && ChartEnabled && !Typing()) MapStorePoint.DrawHelmMap(this);
                    return;
                }
                hud.Draw();
                if (Active && !StoresOpen && sonar != null)
                {
                    float scale = Screen.height / 1080f * Mathf.Clamp(HelmSettings.HudScale != null ? HelmSettings.HudScale.Value : 1f, 0.6f, 2f);
                    bool zh = HelmSettings.Chinese();
                    if (Event.current.type == EventType.Repaint) sonar.Draw(scale, zh);
                    sonar.DrawTow(scale, zh);
                }
            }
            catch (Exception ex)
            {
                if (!hudErrorReported)
                {
                    hudErrorReported = true;
                    UndertowPlugin.Log.LogError("Undertow: helm display could not be drawn: " + ex);
                }
            }
        }
    }
}
