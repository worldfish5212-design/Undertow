using System;
using System.Globalization;
using NuclearOption.Networking;
using Undertow.Content;
using Undertow.Ocean;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    public sealed class HarborStation : MonoBehaviour
    {
        public const float RadiusMetres=1000f, LimitKnots=5f;
        public static HarborStation Instance { get; private set; }
        public bool PanelOpen { get; private set; }
        public HarborOrder Draft { get; private set; }
        public HarborResult LastResult { get; private set; }
        public Airbase CurrentBerth { get { return CurrentFacility as Airbase; } }
        public Component CurrentFacility { get; private set; }
        public int CurrentSlot { get; private set; }
        public string FacilityLabel { get; private set; }
        public float DistanceMetres { get; private set; }
        private SubmarinePlatform viewed;
        private HarborResult eligibility;
        private float nextScan;
        private Vector2 scroll;
        private string strategicNotice;
        private static bool strategicBilling;
        private GUIStyle heading, column, stepperHeading;
        private Rect modalArea;
        public const string NativeHarborName="Vigil Cay Naval Airbase";
        private static Airbase cachedHarbor;
        private static Vector3 berthOffset;

        private void Awake() { Instance=this; }
        private void OnDestroy() { if(Instance==this) {Instance=null;cachedHarbor=null;} }

        // This named, land-based stock installation owns the service. Merchant scenery
        // and spawn points have no authoritative faction or disabled state.
        public static bool IsNativeHarbor(Airbase site)
        {
            if(!site || site.AttachedAirbase || site.SavedAirbase==null) return false;
            return string.Equals(site.SavedAirbase.UniqueName,NativeHarborName,StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(site.name,NativeHarborName,StringComparison.OrdinalIgnoreCase);
        }

        // Locate the nearest navigable water to the certified site's native center.
        // Retain an offset, so the berth follows the game's floating world origin.
        public static bool TryGetBerth(Airbase site,out Vector3 point)
        {
            point=Vector3.zero;
            if(!IsNativeHarbor(site) || !site.center || !WaterColumn.Ready) return false;
            Vector3 center=site.center.position;
            if(cachedHarbor!=site)
            {
                bool found=false;
                for(int radius=0;radius<=1800 && !found;radius+=100)
                {
                    int bearings=radius==0?1:24;
                    for(int i=0;i<bearings;i++)
                    {
                        float angle=i*Mathf.PI*2f/bearings;
                        var offset=new Vector3(Mathf.Sin(angle),0f,Mathf.Cos(angle))*radius;
                        if(WaterColumn.ShallowestAtLocal(center+offset)<10f) continue;
                        berthOffset=offset;cachedHarbor=site;found=true;break;
                    }
                }
                if(!found) return false;
            }
            point=center+berthOffset;point.y=Datum.LocalSeaY;
            return true;
        }
        public static bool ShortcutHeld()
        {
            return (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                   (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        }

        private void Update()
        {
            var helm=HelmStation.Instance;
            var boat=helm && helm.Active?helm.Boat:null;
            if(!boat || viewed!=boat) {Close();viewed=boat;nextScan=0f;}
            if(!boat) return;
            if(PanelOpen && Time.unscaledTime>=nextScan)
            {
                nextScan=Time.unscaledTime+1f;
                Player payer;
                eligibility=PanelEligibility(boat,out payer);
                if(PanelOpen && !helm.Network.Remote && eligibility==HarborResult.Ready && (Draft==null || Draft.Facility!=CurrentFacility || Draft.Slot!=CurrentSlot))
                    Draft=new HarborOrder(boat,CurrentFacility,CurrentSlot,payer);
                if(eligibility!=HarborResult.Ready) Draft=null;
            }
            if(!HelmStation.Typing() && ShortcutHeld() && Input.GetKeyDown(KeyCode.E))
            {
                if(PanelOpen) Close();else Open();
            }
        }

        public HarborResult Open()
        {
            var helm=HelmStation.Instance;
            viewed=helm && helm.Active?helm.Boat:null;
            PanelOpen=viewed;
            scroll=Vector2.zero;
            return RefreshDraft();
        }

        public void Close() { PanelOpen=false;Draft=null;strategicNotice=null;CurrentFacility=null;CurrentSlot=-1;FacilityLabel=null;LastResult=HarborResult.NoChange; }

        public HarborResult RefreshDraft()
        {
            Player payer;
            eligibility=PanelEligibility(viewed,out payer);
            Draft=eligibility==HarborResult.Ready && !HelmStation.Instance.Network.Remote?new HarborOrder(viewed,CurrentFacility,CurrentSlot,payer):null;
            return LastResult=eligibility;
        }

        public HarborResult Submit(HarborOrder order)
        {
            Player payer;
            var status=Evaluate(order!=null?order.Boat:viewed,out payer);
            eligibility=status;
            if(status!=HarborResult.Ready) return LastResult=status;
            if(order==null || !PanelOpen || order.Facility!=CurrentFacility || order.Slot!=CurrentSlot || order.Payer!=payer) return LastResult=HarborResult.Changed;
            if(order.Applied) return LastResult=HarborResult.AlreadyApplied;
            if(order!=Draft) return LastResult=HarborResult.Changed;
            return LastResult=order.Boat.Stores.Refit(order);
        }

        private HarborResult Evaluate(SubmarinePlatform boat,out Player player)
        {
            CurrentFacility=null;CurrentSlot=-1;FacilityLabel=null;DistanceMetres=float.PositiveInfinity;player=null;
            var helm=HelmStation.Instance;
            if(!boat || !boat.Ready || boat.Stores==null || !boat.Ship || boat.Ship.disabled || !boat.Ship.IsServer || !boat.Ship.LocalSim ||
                !helm || !helm.Active || helm.Network.Remote || helm.Boat!=boat || !boat.ManualHelm ||
                !GameManager.GetLocalPlayer(out player) || !player || !player.IsServer) return HarborResult.NoHelm;
            return ScanBerth(boat, player);
        }

        private HarborResult PanelEligibility(SubmarinePlatform boat, out Player payer)
        {
            var helm = HelmStation.Instance;
            if (boat && boat.Ship && boat.Ship.rb && helm && helm.Active && helm.Boat == boat &&
                helm.Network.Remote && helm.Network.FleetSupported() && GameManager.GetLocalPlayer(out payer) && payer)
                return ScanBerth(boat, payer);
            return Evaluate(boat, out payer);
        }

        private HarborResult ScanBerth(SubmarinePlatform boat, Player player)
        {
            var info = new BerthInfo();
            HarborResult result = EvaluateBerth(boat, player, info);
            CurrentFacility = info.Facility;
            CurrentSlot = info.Slot;
            DistanceMetres = info.Distance;
            FacilityLabel = info.Label;
            return result;
        }

        internal sealed class BerthInfo
        {
            internal Component Facility;
            internal int Slot = -1;
            internal string Label;
            internal float Distance = float.PositiveInfinity;
        }

        private static HarborResult EvaluateBerth(SubmarinePlatform boat, Player player, BerthInfo info)
        {
            if(!player.HQ || player.HQ!=boat.Ship.NetworkHQ) return HarborResult.WrongFaction;
            var result=ResolveBerth(boat.Ship.rb.position,player.HQ,info);
            if(result!=HarborResult.Ready) return result;
            if(!boat.HasDepth || !boat.Surfaced) return HarborResult.Submerged;
            return HorizontalKnots(boat)>LimitKnots?HarborResult.TooFast:HarborResult.Ready;
        }

        internal static HarborResult ResolveBerth(Vector3 position,FactionHQ side,BerthInfo info)
        {
            FactionHQ owner=null;
            bool open=false;
            foreach(var port in FindObjectsByType<Airbase>(UnityEngine.FindObjectsSortMode.InstanceID))
            {
                Vector3 point;
                if(!port || !TryGetBerth(port,out point) || !Nearest(info,position,point,port,-1)) continue;
                owner=port.CurrentHQ;open=port.isActiveAndEnabled && !port.disabled;
                info.Label=T("Vigil Cay 海军基地","Vigil Cay Naval Airbase");
            }
            foreach(var shore in FindObjectsByType<GreycapeBase>(UnityEngine.FindObjectsSortMode.InstanceID))
            {
                if(!shore || !shore.Native) continue;
                for(int i=0;i<3;i++)
                {
                    Vector3 point;
                    if(!shore.TryGetBerth(i,out point) || !Nearest(info,position,point,shore,i)) continue;
                    owner=shore.Native.NetworkHQ;open=shore.Operational;
                    string named=shore.Native.NetworkUniqueName;
                    info.Label=T("灰岬","Greycape")+
                        (string.IsNullOrEmpty(named) || named==GreycapeBase.Key?"":" ("+named+")")+
                        T(" · 泊位 "," · Berth ")+(char)('A'+i);
                }
            }
            if(!info.Facility || info.Distance>RadiusMetres) return HarborResult.NoPort;
            if(!open) return HarborResult.StationClosed;
            return side && owner==side?HarborResult.Ready:HarborResult.EnemyPort;
        }

        private static bool Nearest(BerthInfo info, Vector3 position,Vector3 berth,Component facility,int slot)
        {
            Vector3 offset=berth-position;offset.y=0f;
            float distance=offset.magnitude;
            if(float.IsNaN(distance) || float.IsInfinity(distance)) return false;
            if(distance>info.Distance || (distance==info.Distance && info.Facility &&
                (facility.GetInstanceID()>info.Facility.GetInstanceID() || (facility==info.Facility && slot>=info.Slot)))) return false;
            info.Facility=facility;info.Slot=slot;info.Distance=distance;
            return true;
        }

        internal static float HorizontalKnots(SubmarinePlatform boat)
        {
            Vector3 velocity = boat.Ship.rb.linearVelocity;
            velocity.y = 0f;
            return velocity.magnitude / SubmarineSpecs.KnotsToMps;
        }

        internal static HarborResult SettleStrategic(SubmarinePlatform boat, Player payer, int count, out int reloaded, out float charged)
        {
            reloaded = 0;
            charged = 0;
            if (!boat || !boat.Ready || !boat.Ship || !boat.Ship.IsServer || !boat.Ship.rb || boat.Ship.disabled ||
                !boat.ManualHelm || !payer || !payer.IsServer) return HarborResult.NoHelm;
            var berth = EvaluateBerth(boat, payer, new BerthInfo());
            if (berth != HarborResult.Ready) return berth;
            float speed = HorizontalKnots(boat);
            if (!(speed >= 0f && speed <= StrategicPayloadBay.HarborReloadLimitKnots)) return HarborResult.TooFast;
            var bay = boat.PayloadBay;
            string zh, en;
            if (bay == null || !bay.Enabled) return HarborResult.NoChange;
            if (!bay.CanReloadAtHarbor(boat.Surfaced, speed, out zh, out en))
                return bay.MissingCount == 0 ? HarborResult.NoChange : HarborResult.Busy;
            int want = Math.Min(count, bay.MissingCount);
            if (want <= 0) return HarborResult.NoChange;
            float due = (float)((decimal)want * (decimal)HarborOrder.Price(bay.Model));
            float before = payer.Allocation;
            if (float.IsNaN(before) || float.IsInfinity(before)) return HarborResult.LedgerError;
            if (before < due) return HarborResult.Insufficient;
            float after = before - due;
            if (!(after < before)) return HarborResult.LedgerError;
            if (strategicBilling) return HarborResult.Busy;
            int mask, reserve;
            bay.CaptureStrategicState(out mask, out reserve);
            strategicBilling = true;
            bool committed = false;
            try
            {
                if (!FleetDock.SetAllocation(payer, after)) return HarborResult.LedgerError;
                reloaded = bay.ReloadAtHarbor(want);
                if (reloaded != want) return HarborResult.LedgerError;
                charged = due;
                committed = true;
                return HarborResult.Applied;
            }
            finally
            {
                try
                {
                    if (!committed)
                    {
                        if (reloaded != 0) bay.RestoreStrategicState(mask, reserve);
                        reloaded = 0;
                        if (payer.Allocation != before && !FleetDock.SetAllocation(payer, before))
                            UndertowPlugin.Log.LogError("Undertow strategic reload: allocation rollback failed");
                    }
                }
                finally { strategicBilling = false; }
            }
        }

        public HarborResult ReloadStrategic(int count, out int reloaded, out float charged)
        {
            reloaded = 0;
            charged = 0;
            var helm = HelmStation.Instance;
            if (viewed && helm && helm.Active && helm.Boat == viewed && helm.Network.Remote)
                return LastResult = helm.Network.RequestStrategicReload(count) ? HarborResult.Ready : HarborResult.Busy;
            Player payer;
            var eligible = Evaluate(viewed, out payer);
            if (eligible != HarborResult.Ready) return LastResult = eligible;
            LastResult = SettleStrategic(viewed, payer, count, out reloaded, out charged);
            strategicNotice = Receipt(LastResult, reloaded, charged);
            return LastResult;
        }

        internal void StrategicResult(StrategicReloadReply reply)
        {
            if (!viewed || !viewed.Ship || reply.Boat != viewed.Ship.NetId) return;
            LastResult = reply.Result;
            strategicNotice = Receipt(reply.Result, reply.Reloaded, reply.Cost);
        }

        private static string Receipt(HarborResult result, int count, float charged)
        {
            if (result == HarborResult.TooFast) return T("战略补给须减速至 3 节", "Slow to 3 kt for strategic reload");
            return result == HarborResult.Applied ? T("已装填 ", "Reloaded ") + count + "   " + Money(charged) : Describe(result);
        }

        private void DrawStrategic()
        {
            var network = HelmStation.Instance.Network;
            bool remote = network.Remote && network.FleetSupported();
            var bay = viewed.PayloadBay;
            int capacity = remote ? network.State.StrategicCapacity : bay == null ? 0 : bay.ConfiguredCapacity;
            if (capacity <= 0) return;
            int total = remote ? network.State.StrategicTotal : bay.CurrentTotalCount;
            string model = viewed.Spec.Key == "UT_Warden" ? "SLB-36" : "Poseidon";
            float speed = remote ? network.State.StrategicSpeed : HorizontalKnots(viewed);
            bool unlocked = remote ? network.State.StrategicReady : bay.Unlocked;
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(T("战略载荷再装填", "Strategic payload reload") + "    " + model + "    " +
                Money(HarborOrder.Price(model)) + "    " + total + " / " + capacity, column);
            GUILayout.BeginHorizontal();
            GUILayout.Label((unlocked ? T("已解锁", "Unlocked") : T("战略核门槛未达成", "Strategic escalation required")) +
                "    " + speed.ToString("0.0") + " / 3 kt");
            bool enabled = GUI.enabled;
            bool busy = remote ? network.State.StrategicBusy : bay.AnySlotReloading;
            if (busy) GUILayout.Label(T("装填中", "Busy"));
            GUI.enabled = enabled && eligibility == HarborResult.Ready && StrategicPayloadBay.CanReloadAtHarborRules(
                true, unlocked, capacity - total, viewed.Surfaced, speed, false, busy);
            int count = 0;
            if (GUILayout.Button("+1")) count = 1;
            if (GUILayout.Button(T("补满", "Fill"))) count = capacity - total;
            GUI.enabled = enabled;
            if (count > 0) { int added; float cost; ReloadStrategic(count, out added, out cost); }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private static string T(string zh,string en){return HelmSettings.Chinese()?zh:en;}
        private static string Money(float millions){return "$"+millions.ToString("0.###",CultureInfo.InvariantCulture)+"m";}
        private static string Describe(HarborResult result)
        {
            switch(result)
            {
                case HarborResult.Ready:return T("增加的物品逐件收费，卸下的物品不退款。","Added items are billed individually. Unloaded items have no refund.");
                case HarborResult.Applied:return T("换装完成，库存和余额已更新。","Refit complete. Inventory and balance updated.");
                case HarborResult.AlreadyApplied:return T("这份订单已经结算。","This order has already been settled.");
                case HarborResult.NoHelm:return T("需要主机本机艇长接管一艘可用潜艇。","Take a serviceable boat at the local host helm.");
                case HarborResult.WrongFaction:return T("本艇与付款玩家不属同一阵营。","The boat and payer belong to different factions.");
                case HarborResult.EnemyPort:return T("附近港口不属本方。","Nearby harbor facilities are outside your faction.");
                case HarborResult.NoPort:return T("驶至本方可用泊位 1 km 内：灰岬 A/B/C，或 Vigil Cay 海军基地。","Come within 1 km of a working allied berth at Greycape or Vigil Cay Naval Airbase.");
                case HarborResult.TooFast:return T("请减速至 5 节或以下。","Slow to 5 knots or less.");
                case HarborResult.Submerged:return T("请浮至水面后靠泊。","Surface the boat before berthing.");
                case HarborResult.StationClosed:return T("该基地已失能，泊位暂停补给。","This facility is disabled. Berth services are closed.");
                case HarborResult.NoChange:return T("库存数量与订单一致，无需结算。","Inventory already matches this order.");
                case HarborResult.Unpriced:return T("有新增型号缺少可用的游戏单价。","An added model has no available game price.");
                case HarborResult.Insufficient:return T("个人资金不足。","Insufficient personal funds.");
                case HarborResult.Busy:return T("库存正在办理其他事务，请稍后重试。","Inventory is busy. Try again shortly.");
                case HarborResult.Changed:return T("泊位或库存已改变，请刷新订单。","Berth or inventory changed. Refresh the order.");
                default:return T("游戏账本未能结算。","The game ledger could not settle this order.");
            }
        }

        private void OnGUI()
        {
            var helm=HelmStation.Instance;
            if(!viewed || !helm || !helm.Active || helm.Boat!=viewed) return;
            int depth=GUI.depth;GUI.depth=-1000;
            try
            {
                if(!PanelOpen)
                {
                    var button=new Rect(Mathf.Max(4f,Screen.width-218f),Mathf.Min(Screen.height-40f,92f),206f,35f);
                    if(GUI.Button(button,T("港口服务","Harbor services")+"   Ctrl+Shift+E")) Open();
                    return;
                }
                float w=Mathf.Min(558f,Screen.width-12f),h=Mathf.Min(565f,Screen.height-12f);
                modalArea=new Rect((Screen.width-w)/2f,(Screen.height-h)/2f,w,h);
                GUI.ModalWindow(GetInstanceID(),modalArea,DrawWindow,GUIContent.none,GUIStyle.none);
            }
            finally {GUI.depth=depth;}
        }

        private void DrawWindow(int id)
        {
                if(heading==null)
                {
                    heading=new GUIStyle(GUI.skin.label){fontSize=19,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleLeft};
                    column=new GUIStyle(GUI.skin.label){fontStyle=FontStyle.Bold};
                    column.normal.textColor=new Color(.64f,.84f,.84f);
                    stepperHeading=new GUIStyle(column){alignment=TextAnchor.MiddleCenter};
                }
                var outer=new Rect(0f,0f,modalArea.width,modalArea.height);
                var tint=GUI.color;
                GUI.color=new Color(.18f,.38f,.40f,1f);GUI.DrawTexture(outer,Texture2D.whiteTexture);
                GUI.color=new Color(.035f,.075f,.095f,1f);GUI.DrawTexture(new Rect(1,1,outer.width-2,outer.height-2),Texture2D.whiteTexture);
                GUI.color=tint;
                GUILayout.BeginArea(new Rect(13,9,outer.width-26,outer.height-18));
                GUILayout.BeginHorizontal();
                if(Display.ServiceArt.Harbor) GUILayout.Label(Display.ServiceArt.Harbor,GUILayout.Width(39),GUILayout.Height(39));
                GUILayout.Label(T("港口补给与换装","Harbor stores and refit"),heading,GUILayout.Height(39));
                GUILayout.FlexibleSpace();
                if(Draft!=null && CurrentFacility is GreycapeBase && GameManager.gameState==GameState.SinglePlayer &&
                    HarborFleetMenu.Instance && GUILayout.Button(T("船坞","Fleet")))
                { if(HarborFleetMenu.Instance.Open()) GUIUtility.ExitGUI(); }
                if(GUILayout.Button(T("关闭","Close"),GUILayout.Width(62))) Close();
                GUILayout.EndHorizontal();
                if(!string.IsNullOrEmpty(FacilityLabel)) GUILayout.Label(FacilityLabel+"    "+Mathf.RoundToInt(DistanceMetres)+" m");
                if(Draft!=null && eligibility==HarborResult.Ready)
                {
                    GUILayout.Label(T("个人余额 ","Personal balance ")+Money(Draft.Payer.Allocation)+"       "+T("订单金额 ","Order total ")+Money(Draft.Cost));
                    scroll=GUILayout.BeginScrollView(scroll);
                    GUILayout.BeginHorizontal(GUI.skin.box);
                    GUILayout.Label(T("型号","Model"),column,GUILayout.Width(83));
                    GUILayout.Label(T("单价","Unit price"),column,GUILayout.Width(71));
                    GUILayout.Label(T("艇存 / 上限","Aboard / capacity"),column);
                    GUILayout.FlexibleSpace();
                    GUILayout.Label(T("目标数量","Desired"),stepperHeading,GUILayout.Width(99));
                    GUILayout.EndHorizontal();
                    for(int i=0;i<Draft.Rows;i++) DrawRow(i);
                    GUILayout.EndScrollView();
                    GUILayout.BeginHorizontal();
                    if(GUILayout.Button(T("补满可购项目","Fill priced stores")))
                        for(int i=0;i<Draft.Rows;i++) if(Draft.UnitPrice(i)>=0) Draft.SetTarget(i,viewed.Stores.Lines[i].Capacity);
                    if(GUILayout.Button(T("刷新订单","Refresh"))) RefreshDraft();
                    if(GUILayout.Button(T("确认结算","Confirm order")))
                    {
                        var result=Submit(Draft);
                        if(result==HarborResult.Applied) {RefreshDraft();LastResult=result;}
                    }
                    GUILayout.EndHorizontal();
                }
                if (viewed) DrawStrategic();
                bool full=Draft!=null && LastResult==HarborResult.NoChange;
                if(full) foreach(var line in viewed.Stores.Lines) if(line.Count!=line.Capacity) {full=false;break;}
                if (!string.IsNullOrEmpty(strategicNotice)) GUILayout.Label(strategicNotice);
                else if (!HelmStation.Instance.Network.Remote || eligibility != HarborResult.Ready) GUILayout.Label(full?T("所有常规库存均已满额。","All conventional stores are full."):Describe(eligibility!=HarborResult.Ready?eligibility:LastResult));
                GUILayout.EndArea();
        }

        private void DrawRow(int i)
        {
            var line=viewed.Stores.Lines[i];
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label(line.Model,GUILayout.Width(83));
            GUILayout.Label(Draft.UnitPrice(i)>=0?Money(Draft.UnitPrice(i)):T("价格未知","No price"),GUILayout.Width(71));
            GUILayout.Label(line.Count+"/"+line.Capacity);
            GUILayout.FlexibleSpace();
            bool enabled=GUI.enabled;
            GUI.enabled=enabled && Draft.Target(i)>0;
            if(GUILayout.Button("−",GUILayout.Width(34))) Draft.SetTarget(i,Draft.Target(i)-1);
            GUI.enabled=enabled;GUILayout.Label(Draft.Target(i).ToString(),GUILayout.Width(22));
            GUI.enabled=enabled && Draft.Target(i)<line.Capacity && (Draft.UnitPrice(i)>=0 || Draft.Target(i)<Draft.Original[i]);
            if(GUILayout.Button("+",GUILayout.Width(34))) Draft.SetTarget(i,Draft.Target(i)+1);
            GUI.enabled=enabled;GUILayout.EndHorizontal();
        }
    }
}
