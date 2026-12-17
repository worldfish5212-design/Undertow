using System;
using System.Collections.Generic;
using Undertow.Content;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    public enum DrillResult { Shown, WrongCarrier, NotLocal, NoStock, RackBusy, ArtUnavailable, AlreadyShown, BayClosed, FriendlyCard, EmptyCard, OutsideChart, Grounded }

    /// <summary>A short, target-free display of one signed store. It consumes one item if its model was shown.</summary>
    public static class StoreDrill
    {
        private static readonly Dictionary<string,string> Ids = new Dictionary<string,string>(StringComparer.Ordinal) {
            {"LT-324","st_lt324"}, {"LT-324G","st_lt324g"}, {"HT-533","st_ht533"}, {"WH-650","st_wh650"},
            {"ST-533","st_riptide"}, {"ST-533G","st_sailfish"}, {"RDT-22","st_rdt22"}, {"AShM-300T","st_ashm300t"},
            {"DCB-200","st_dcb200"}, {"ATT-16","st_att16"}, {"ATR-10","st_atr10"}, {"IRM-S2U","st_irms2u"},
            {"SD-5","st_sd5"}, {"NM-2","st_nm2"}, {"TD-1","st_td1"}, {"MD-6","st_md6"},
            {"DCB-500","st_dcb500"}, {"DCB-1500","st_dcb1500"}, {"DCB-C6","st_dcbc6"}, {"DCB-N15","st_dcbn15"}
        };
        private static readonly Dictionary<string,GameObject> Models = new Dictionary<string,GameObject>();
        public static bool Supports(string model) { return model != null && (Ids.ContainsKey(model) || StockDeckVisual.Supports(model)); }
        internal static bool SharesTubes(string model) { return model=="ST-533" || model=="ST-533G" || model=="IRM-S2U" || model == "RDT-22" || model == "AShM-300T"; }
        internal static bool BoatWake(string model)
        {
            return model=="ST-533" || model=="ST-533G" || model=="WH-650" || model=="ATT-16" || model=="SD-5";
        }

        public static string GuardLabel(string model, bool chinese)
        {
            switch (model) {
                case "NM-2": return chinese ? "喧声替身" : "Clamor double";
                case "SD-5": return chinese ? "幻影替身" : "Phantom double";
                case "TD-1": return chinese ? "拖曳替身" : "Siren double";
                case "MD-6": return chinese ? "模仿替身" : "Mimic double";
                case "ATT-16": return chinese ? "哨兵护卫" : "Picket guard";
                case "ATR-10": return chinese ? "栅栏护卫" : "Palisade guard";
                default: return null;
            }
        }

        internal static void AfterDebit(Unit unit, string model)
        {
            var history=unit.GetComponent<StoreDrillHistory>();
            if (!history || history.LastModel!=model || !history.LastVisual) return;
            if (!history.Commit(model)) return;
            if (MapStorePoint.Accept(unit,model,history.LastVisual)) return;
            if(!PracticeBoard.Accepted(unit,model,history.Uses))
                StorePractice.Accepted(unit,model,history.LastVisual.transform.position);
        }

        /// <summary>The countermeasures the Stores page launches for real through the vessel's torpedo defence (Core 0.0.27).</summary>
        internal static bool RoutesToDefense(string model) { return model=="NM-2" || model=="SD-5" || model=="ATT-16"; }

        // The last real countermeasure deployment's own words, shown by Message() for that model and result.
        private static string defenseReplyModel, defenseReplyZh, defenseReplyEn;
        private static DrillResult defenseReplyResult;

        internal static string GuardStatus(Unit unit,bool chinese)
        {
            if (!unit) return null;
            var defense=unit.GetComponent<TorpedoDefenseController>();
            if (defense && defense.HasActivity) return defense.Status(chinese);
            var history=unit.GetComponent<StoreDrillHistory>();
            return history ? history.GuardStatus(chinese) : null;
        }

        public static string Message(DrillResult result, string model, bool chinese,Unit carrier=null)
        {
            if(defenseReplyModel!=null && defenseReplyModel==model && defenseReplyResult==result)
                return chinese ? defenseReplyZh : defenseReplyEn;
            if(result==DrillResult.Shown && MapStorePoint.Active(carrier,model))
                return model+(chinese ? " · 已向地图落点投放，库存 −1" : " · released to pin, stock −1");
            switch(result) {
                case DrillResult.OutsideChart:
                    var pin=MapStorePoint.Active(carrier,model);
                    var card=TrackStoreCard.For(model);
                    return pin && card!=null
                        ? TorpedoRun.RangeMessage(pin.DistanceFrom(carrier),card,chinese)
                        : chinese ? "落点超出射程，保留库存" : "Pin beyond range. Stock retained";
                case DrillResult.Grounded: return chinese ? "起飞后才可向地图落点投放，保留库存" : "Take off to use a map pin; stock retained";
                case DrillResult.Shown:
                    string guard=GuardLabel(model,chinese);
                    return model + (guard==null ? (chinese ? " · 已投放练习标记，库存 −1" : " · practice marker placed, stock −1") : " · " + guard +
                        (chinese ? "已启用，库存 −1" : " active, stock −1"));
                case DrillResult.NotLocal: return chinese ? "请在本机操作本方载具" : "Use a locally controlled allied unit";
                case DrillResult.NoStock: return chinese ? "未携带此挂载或库存已空" : "Store is not mounted or is out of stock";
                case DrillResult.RackBusy: return chinese ? "共用管位正在装填" : "Shared tube is reloading";
                case DrillResult.ArtUnavailable: return chinese ? "演示模型尚未就绪" : "Display model is not ready";
                case DrillResult.AlreadyShown: return chinese ? "本帧已演示" : "Already displayed this frame";
                case DrillResult.BayClosed: return chinese ? "当前不能打开机腹舱门，挂载已保留" : "The bay cannot open here; the fitted item is retained";
                case DrillResult.FriendlyCard: return chinese ? "己方练习靶卡，保留库存" : "Friendly practice card; stock retained";
                case DrillResult.EmptyCard: return chinese ? "此靶卡已完成，保留库存" : "This card is complete; stock retained";
                default: return chinese ? "此载具未编配该型号" : "This store is not in this unit's allocation";
            }
        }

        private static bool Duplicate(Unit unit)
        {
            var log = unit.GetComponent<StoreDrillHistory>();
            return log && log.LastFrame == Time.frameCount;
        }

        /// <summary>The strategic bodies' own art (docs/SPEC.md 9.4), packed with the strategic visuals.</summary>
        internal static string StrategicArt(string model)
        {
            switch (model)
            {
                case "Poseidon": return "st_poseidon";
                case "SLB-36": return "st_slb36";
                case "SLB-36/M": return "st_slb36_marker";
                case "SLB-36/E": return "st_slb36_echo";
                default: return null;
            }
        }

        internal static GameObject VisualPrefab(string model)
        {
            string art = StrategicArt(model);
            if (art != null) return StrategicPayloadBay.VisualPrefab(art) ?? Fallback(model);
            if (StockDeckVisual.Supports(model)) return StockDeckVisual.Find(model) ?? Fallback(model);
            string id;
            if (model==null || !Ids.TryGetValue(model,out id)) return null;
            GameObject prefab;
            if (!Models.TryGetValue(id,out prefab) || !prefab) {
                string path = "assets/blueprinter/mods/undertow/storevisuals/" + id + "/" + id + ".prefab";
                prefab = null;
                foreach (var pack in AssetBundle.GetAllLoadedAssetBundles()) {
                    if (!pack.Contains(path)) continue;
                    prefab = pack.LoadAsset<GameObject>(path);
                    // WH-650 and MD-6 already support rebaked packs. All other
                    // 0.10.12 visuals are superseded by the two-level exports.
                    bool current = prefab && (id == "st_wh650" || id == "st_md6") &&
                        StrategicRuntimeMeshBuilder.PackIsCurrent(id, prefab);
                    if (prefab && !current && StrategicRuntimeMeshBuilder.Supports(id))
                        prefab = StrategicRuntimeMeshBuilder.GetOrBuild(id, prefab) ?? prefab;
                    if (prefab) { Models[id] = prefab; }
                    break;
                }
                // Pass 3A-1: DCB-500 / DCB-1500 / DCB-C6 have no pack prefab; they are built from their embedded exports,
                // with DCB-200's pack prefab (when loaded) giving the shader and the layer
                if (!prefab && Content.StrategicRuntimeMeshBuilder.Supports(id)) {
                    GameObject template = null;
                    if (id != "st_dcb200") {
                        VisualPrefab("DCB-200"); // loads and caches DCB-200's pack prefab; its procedural fallback is never a template
                        if (!Models.TryGetValue("st_dcb200", out template) || !template) template = null;
                    }
                    prefab = Content.StrategicRuntimeMeshBuilder.GetOrBuild(id, template);
                    if (prefab) { Models[id] = prefab; }
                }
                if (!prefab && id == "st_dcbn15") prefab = VisualPrefab("DCB-1500");
            }
            return prefab ? prefab : Fallback(model);
        }

        private static GameObject fallbackRoot;
        private static GameObject Fallback(string model)
        {
            if (!fallbackRoot)
            {
                var template = new GameObject("UT_StoreTemplate");
                template.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(template);
                fallbackRoot = new GameObject("UT_GenericStore");
                fallbackRoot.transform.SetParent(template.transform, false);
                var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                body.transform.SetParent(fallbackRoot.transform, false);
                body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                body.transform.localScale = new Vector3(.45f, 2.3f, .45f);
                var collider = body.GetComponent<Collider>();
                collider.enabled = false;
                UnityEngine.Object.Destroy(collider);
                UndertowPlugin.Log.LogWarning("Undertow: missing store visual for " + model + ". Using a procedural display.");
            }
            return fallbackRoot;
        }

        internal static bool Show(Unit unit, string model, Vector3 world, Vector3 displayOffset, bool underwater,
            Transform aircraftMount=null, bool internalBay=false)
        {
            if (!unit || Duplicate(unit)) return false;
            var prefab=VisualPrefab(model);
            if (!prefab) return false;
            GameObject display = null;
            try {
                display = UnityEngine.Object.Instantiate(prefab, world, unit.transform.rotation);
                display.name = "UT_Drill_" + (StockDeckVisual.Supports(model) ? model : Ids[model]);
                // This is the graphics-only prefab. Its travel is a short presentation cue in the carrier's frame.
                display.transform.SetParent(unit.transform,true);
                if (underwater) StoreWake.Attach(display, model=="ST-533" || model=="ST-533G");
                if (aircraftMount) AirPracticeCue.Create((Aircraft)unit,display,aircraftMount,internalBay);
                else display.AddComponent<StoreDrillCue>().Begin(displayOffset);
                var log = unit.GetComponent<StoreDrillHistory>() ?? unit.gameObject.AddComponent<StoreDrillHistory>();
                log.Record(model,display);
                return true;
            }
            catch (Exception ex) {
                if (display) UnityEngine.Object.Destroy(display);
                UndertowPlugin.Log.LogWarning("Undertow store display: " + ex.Message);
                return false;
            }
        }

        public static DrillResult Boat(SubmarinePlatform boat, string model)
        {
            defenseReplyModel=null;
            if (!boat || !boat.Ship || !boat.Ready || boat.Ship.disabled || !boat.Ship.IsServer || !boat.Ship.LocalSim)
                return DrillResult.NotLocal;
            var helm=Undertow.Helm.HelmStation.Instance;
            if(!helm || !helm.Active || helm.Boat!=boat) return DrillResult.NotLocal;
            var check=MapStorePoint.Validate(boat.Ship,model);
            if(check!=DrillResult.Shown) return check;
            if (!Supports(model) || model=="HT-533" || boat.Stores==null) return DrillResult.WrongCarrier;
            StoreStack line = null;
            foreach (var entry in boat.Stores.Lines) if (entry.Model==model) { line=entry; break; }
            if (line==null) return DrillResult.WrongCarrier;
            if (line.Count<1) return DrillResult.NoStock;
            if (Duplicate(boat.Ship)) return DrillResult.AlreadyShown;
            if (RoutesToDefense(model) && boat.Defense) return DeployCountermeasure(boat,model);
            Func<int,bool> show = delegate(int slot) {
                var root = boat.Ship.transform;
                var fittings = boat.Fittings;
                string group = line.Bay==StoreBay.Vertical ? "VLS" : line.Bay==StoreBay.Magazine ? "Tube" : null;
                Vector3 start = root.TransformPoint(Vector3.right * (boat.Spec.BeamM * .55f));
                int count = fittings!=null && group!=null ? fittings.SlotCount(group) : 0;
                if (model=="WH-650" && (count!=boat.Spec.TorpedoTubes+boat.Spec.HeavyTubes || boat.Spec.HeavyTubes<1)) count=0;
                bool atFitting = false;
                if (slot>=0 && slot<count) { Vector3 at; atFitting=fittings.Pivot(group,slot,out at); if(atFitting) start=at; }
                Vector3 offset = group=="VLS" ? Vector3.up*7f : group=="Tube" ? Vector3.forward*7f : Vector3.right*5f;
                Vector3 outside=Vector3.zero;
                // Along the tube's bore: level and ahead, never the shutter's hull-skin normal.
                bool sidePort=atFitting && group=="Tube" && fittings.TryGetTubeLaunchDirection(slot,out outside);
                if(sidePort) offset=boat.transform.InverseTransformDirection(outside)*7f;
                if(group!=null && fittings!=null && fittings.SlotCount("Tube")>0 && !atFitting) return false;
                Vector3 muzzle=start;
                // the weapon starts with its length inside the tube and slides out of the muzzle (docs/SPEC.md 8.7)
                if(atFitting && group=="Tube")
                    start=TorpedoRun.ComputeTubeSpawnPoint(start,sidePort ? outside : root.forward,TorpedoUnitFactory.LengthFor(model));
                if (!Show(boat.Ship,model,start,offset,false)) return false;
                var visual=boat.Ship.GetComponent<StoreDrillHistory>().LastVisual;
                if(sidePort) visual.transform.localRotation=Quaternion.LookRotation(offset);
                var cue=visual.GetComponent<StoreDrillCue>();
                if(group=="VLS") visual.transform.localRotation=Quaternion.Euler(-90f,0f,0f);
                if (atFitting) fittings.Pulse(group,slot);
                if (group=="Tube") RefitMedia.PlayLaunch(muzzle,true);
                cue.Equip(model,atFitting ? fittings : null,group,slot);
                return true;
            };
            if (TorpedoRun.RequiresHeavyTube(model)) {
                if (boat.HeavyTubes==null || boat.Spec.HeavyTubes<1) return DrillResult.WrongCarrier;
                var heavy = boat.HeavyTubes.TryUse(line,delegate(int heavySlot) { return show(boat.Spec.TorpedoTubes+heavySlot); });
                if(heavy==TubeUseResult.Applied) AfterDebit(boat.Ship,model);
                return heavy==TubeUseResult.Applied ? DrillResult.Shown : heavy==TubeUseResult.Reloading ? DrillResult.RackBusy :
                    heavy==TubeUseResult.Unavailable ? DrillResult.NoStock : DrillResult.ArtUnavailable;
            }
            if (SharesTubes(model)) {
                if (boat.Tubes==null) return DrillResult.RackBusy;
                var action = boat.Tubes.TryUse(line,show);
                if(action==TubeUseResult.Applied) AfterDebit(boat.Ship,model);
                return action==TubeUseResult.Applied ? DrillResult.Shown : action==TubeUseResult.Reloading ? DrillResult.RackBusy :
                    action==TubeUseResult.Unavailable ? DrillResult.NoStock : DrillResult.ArtUnavailable;
            }
            int sequence=NextDisplaySlot(boat,line);
            var debit = boat.Stores.TryCommit(boat.Stores.NewDebit(line.Bay,model,1),delegate { return show(sequence); });
            if(debit==StoreDebitResult.Applied) AfterDebit(boat.Ship,model);
            return debit==StoreDebitResult.Applied ? DrillResult.Shown :
                debit==StoreDebitResult.Unavailable ? DrillResult.NoStock : DrillResult.ArtUnavailable;
        }

        /// <summary>
        /// The Stores page's NM-2 / SD-5 / ATT-16 (Core 0.0.27): the real countermeasure goes into the water from the
        /// boat's real stock. The use is still recorded in the boat's StoreDrillHistory for the status lines.
        /// </summary>
        private static DrillResult DeployCountermeasure(SubmarinePlatform boat, string model)
        {
            string zh, en;
            bool deployed = boat.Defense.DeployModel(model, out zh, out en);
            DrillResult result = deployed ? DrillResult.Shown : DrillResult.NoStock;
            defenseReplyModel = model; defenseReplyResult = result; defenseReplyZh = zh; defenseReplyEn = en;
            if (!deployed) return result;
            var log = boat.Ship.GetComponent<StoreDrillHistory>() ?? boat.Ship.gameObject.AddComponent<StoreDrillHistory>();
            var made = boat.Defense.LastDeployed;
            log.Record(model, made ? made.gameObject : null);
            log.Commit(model);
            return result;
        }

        internal static int NextDisplaySlot(SubmarinePlatform boat, StoreStack line)
        {
            int slot=line.Model=="WH-650" || line.Bay==StoreBay.Vertical ? TorpedoRun.FixedSlot(boat,line) : 0;
            // A Warden conversion takes the first six-cell bank. Its saved allocation describes
            // the correct offset even on a fleet boat without a new presentation controller.
            if(line.Model=="AGM-99" && boat.Spec.Key=="UT_Warden") slot+=Math.Max(0,12-line.Capacity);
            return slot;
        }

        public static DrillResult Surface(SurfaceEscort escort, string model)
        {
            defenseReplyModel=null;
            if (!escort || !Supports(model)) return DrillResult.WrongCarrier;
            var ship = escort.GetComponent<Ship>();
            FactionHQ local;
            if (!ship || ship.disabled || !ship.IsServer || !ship.LocalSim || !GameManager.GetLocalHQ(out local) ||
                !local || ship.NetworkHQ!=local) return DrillResult.NotLocal;
            SurfaceStore row = null;
            foreach (var item in escort.Equipment) if (item.Model==model) { row=item; break; }
            if (row==null) return DrillResult.WrongCarrier;
            if (Duplicate(ship)) return DrillResult.AlreadyShown;
            return PracticeBoard.Submit(ship,model,delegate {
                var result=escort.ShowAllocated(row,delegate {
                    int left;
                    SurfaceDisplayPose pose;
                    if (!escort.TryGetRemaining(row,out left) || !SurfaceDisplayMount.Find(escort,row,row.Count-left,out pose)) return false;
                    if (!Show(ship,model,pose.World,Vector3.zero,false)) return false;
                    // 0.0.28: the 324 mm bay shutters / launcher covers / tow hatch open for it
                    escort.AnimateLaunch(model,ref pose,false);
                    var display=ship.GetComponent<StoreDrillHistory>().LastVisual;
                    display.GetComponent<StoreDrillCue>().enabled=false;
                    display.AddComponent<SurfaceStoreCue>().Begin(ship.transform,pose,row.Bay);
                    escort.LastNativeDisplayMount=pose.NativeName;
                    return true;
                });
                if(result==DrillResult.Shown) AfterDebit(ship,model);
                return result;
            });
        }
    }

    public sealed class StoreDrillHistory : MonoBehaviour
    {
        public int Uses { get; private set; }
        public string LastModel { get; private set; }
        public GameObject LastVisual { get; private set; }
        internal int LastFrame = -1;
        private string guardModel, usedGuard;
        private float expires;
        public float GuardSeconds { get { return Mathf.Clamp(expires-Time.time,0f,30f); } }
        public string ActiveGuard { get { return GuardSeconds>0f ? guardModel : null; } }
        public int Cancelled { get; private set; }
        internal void Record(string model, GameObject display)
        { LastFrame=Time.frameCount; LastModel=model; LastVisual=display; }

        private int committedFrame = -1;
        internal bool Commit(string model)
        {
            if (committedFrame==LastFrame) return false;
            committedFrame=LastFrame;
            Uses++;
            if(StoreDrill.GuardLabel(model,false)!=null) {
                guardModel=model; usedGuard=null; expires=Time.time+30f;
            }
            return true;
        }

        internal bool CancelOne(out string model)
        {
            model=ActiveGuard;
            if (model==null) return false;
            usedGuard=model; guardModel=null; expires=0f; Cancelled++; return true;
        }

        internal string GuardStatus(bool chinese)
        {
            string active=ActiveGuard;
            if(active!=null) return StoreDrill.GuardLabel(active,chinese)+" · "+active+" · "+Mathf.CeilToInt(GuardSeconds)+" s";
            if(usedGuard!=null) return usedGuard+(chinese?" 已抵消一次游戏命中":" cancelled one game hit");
            return guardModel!=null ? guardModel+(chinese?" 标记已到期":" marker expired") : null;
        }
    }

    public sealed class StoreDrillCue : MonoBehaviour
    {
        private Vector3 from, offset;
        private float began;
        private BoatFittings fittings;
        private Renderer[] hidden;
        private string model;
        public string FittingGroup {get;private set;}
        public int FittingSlot {get;private set;}
        public bool Released {get;private set;}
        internal void Begin(Vector3 direction) { from=transform.localPosition; offset=direction; began=Time.time; }
        internal void Equip(string item,BoatFittings fixture,string group,int slot)
        {
            model=item; fittings=fixture; FittingGroup=fixture==null?null:group; FittingSlot=slot;
            if(fittings!=null)
            {
                hidden=GetComponentsInChildren<Renderer>(true);
                foreach(var r in hidden) r.forceRenderingOff=true;
            }
            else Release();
        }
        private void Release()
        {
            if(hidden!=null) foreach(var r in hidden) if(r) r.forceRenderingOff=false;
            if(StoreDrill.BoatWake(model)) StoreWake.Attach(gameObject,model=="ST-533" || model=="ST-533G");
            Released=true; began=Time.time;
        }
        private void Update()
        {
            if(fittings!=null && !Released)
            {
                if(fittings.Fraction(FittingGroup,FittingSlot)<.995f || Time.time-began<.38f)
                {
                    if(Time.time-began>4f) Destroy(gameObject);
                    return;
                }
                Release();
            }
            float age = Time.time - began;
            transform.localPosition = from + offset * Mathf.SmoothStep(0,1,Mathf.Clamp01(age/.9f));
            if (age>=.6f && MapStoreTicket.Depart(gameObject)) {enabled=false;return;}
            if (age>=3f) Destroy(gameObject);
        }
    }
}
