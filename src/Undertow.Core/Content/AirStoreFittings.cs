using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using NuclearOption.MissionEditorScripts;
using NuclearOption.MissionEditorScripts.MultiSelect;

namespace Undertow.Content
{
    /// <summary>Where a store released from the native weapon wheel goes (Core 0.0.30), in priority order.</summary>
    public enum AirReleaseAim
    {
        /// <summary>Refused: nothing valid to aim at.</summary>
        None,
        /// <summary>The track locked on the ASW sonar chart (fire-quality, or confirmed by a fresh MAD mark), in reach.</summary>
        SonarTrack,
        /// <summary>The pilot's pin on the M map.</summary>
        MapPin,
        /// <summary>No lock and no pin, over water: straight ahead (600 m for a torpedo, 250 m for a depth charge).</summary>
        Blind
    }

    // Each enabled UT_Item child belongs to a genuine, currently installed native mount.
    // A replacement/refit supplies a new native instance and therefore a fresh manifest.
    public sealed class AirStoreFittings : MonoBehaviour
    {
        private const string DonorCabinLauncher = "AGM1_rotaryLauncher_UtilityHelo1";
        internal static readonly FieldInfo Spawned=AccessTools.Field(typeof(Hardpoint),"spawnedPrefab");
        private static readonly FieldInfo OpenAmount=AccessTools.Field(typeof(BayDoor),"openAmount");
        private static readonly Dictionary<BayDoor,AirStoreFittings> Doors=new Dictionary<BayDoor,AirStoreFittings>();
        private Aircraft owner;
        private string key;
        private readonly Dictionary<string,Transform> anchors=new Dictionary<string,Transform>();
        private readonly List<Fitting> fittings=new List<Fitting>();
        private Transform leftHinge,rightHinge;
        private Quaternion leftClosed,rightClosed;
        private Hardpoint bay;
        private float refreshAt, doorUntil;
        private bool usingItem,bound,preview;
        public float BayFraction { get; private set; }
        public bool BayCarrying {get{return bay!=null && bay.GetMount().WeaponMount;}}
        public bool BayMayOpen {get{return bay!=null && MayShowBay();}}
        public bool VisualsBound {get{return bound;}}
        private sealed class Fitting
        {
            internal Hardpoint Point;
            internal Transform Anchor;
            internal bool Bay;
            internal GameObject Instance;
            internal Transform Artwork;
            internal StockStoreAppearance Stock;
            internal float Height;
            internal GameObject[] Items;
            internal string Model;
        }
        /// <summary>The stores an aircraft can release from the native weapon wheel.</summary>
        public static bool IsAirWeapon(string model)
        {
            return model == "LT-324" || model == "LT-324G" || IsDepthCharge(model);
        }

        /// <summary>
        /// The airborne depth charges (Core 0.0.32): released under the native CCIP / CCRP bomb sight. DCB-200 now;
        /// DCB-500, DCB-1500 and DCB-C6 are named ahead of their bodies.
        /// </summary>
        public static bool IsDepthCharge(string model)
        {
            return model == "DCB-200" || model == "DCB-500" || model == "DCB-1500" || model == "DCB-C6" || model == "DCB-N15";
        }

        /// <summary>
        /// Pure (Core 0.0.30): the store model of a native mount or weapon - from the key the store builder gives the
        /// mounts ("UT_Air_Skua_lt324g_x1": lt324 / lt324g / dcb200) or else from the first word of the weapon's name
        /// ("LT-324 ×6"). Null for anything that is not an airborne LT-324, LT-324G or DCB-200.
        /// </summary>
        public static string ResolveAirWeaponModel(string mountKey, string weaponName)
        {
            if (!string.IsNullOrEmpty(mountKey) && mountKey.StartsWith("UT_Air_", StringComparison.Ordinal))
            {
                string[] parts = mountKey.Split(new char[] { '_' });
                string id = parts.Length >= 5 ? parts[parts.Length - 2].ToLowerInvariant() : null;
                if (id == "lt324") return "LT-324";
                if (id == "lt324g") return "LT-324G";
                if (id == "dcb200") return "DCB-200";
                if (id == "dcb500") return "DCB-500";
                if (id == "dcb1500") return "DCB-1500";
                if (id == "dcbc6") return "DCB-C6";
                if (id == "dcbn15") return "DCB-N15";
            }
            if (string.IsNullOrEmpty(weaponName)) return null;
            string[] words = weaponName.Trim().Split(new char[] { ' ' });
            string first = words.Length > 0 ? words[0] : null;
            return IsAirWeapon(first) ? first : null;
        }

        /// <summary>How far ahead a blind release over water is aimed, m: 600 for a torpedo, 250 for a depth charge.</summary>
        public static float BlindAheadMetres(string model)
        {
            return IsDepthCharge(model) ? 250f : model == "LT-324" || model == "LT-324G" ? 600f : 0f;
        }

        /// <summary>
        /// Pure (Core 0.0.30): where a release from the native weapon wheel goes. a) the sonar chart's locked track when
        /// it may be fired on (fire quality, or a fresh MAD mark) and is within the store's reach; b) else the pilot's M
        /// map pin; c) else, over water, straight ahead (a depth charge's ballistic drop, a torpedo's blind search).
        /// A locked, fireable track out of reach with no pin refuses ("OUT OF RANGE") rather than dropping blind.
        /// </summary>
        public static AirReleaseAim EvaluateAirRelease(string model, bool trackLocked, bool trackFireable, bool madFresh,
            bool trackWithinRange, bool pinActive, bool overWater, out string refusal)
        {
            refusal = null;
            if (!IsAirWeapon(model)) { refusal = "NOT AN AIR STORE"; return AirReleaseAim.None; }
            bool lockValid = trackLocked && (trackFireable || madFresh);
            if (lockValid && trackWithinRange) return AirReleaseAim.SonarTrack;
            if (pinActive) return AirReleaseAim.MapPin;
            if (lockValid) { refusal = "OUT OF RANGE"; return AirReleaseAim.None; }
            if (overWater) return AirReleaseAim.Blind;
            refusal = "NOT OVER WATER";
            return AirReleaseAim.None;
        }

        internal static void Install(Harmony harmony)
        {
            // Core 0.0.30: the art-only UT_Air_ mounts get a real Weapon and so a station on the native weapon wheel
            harmony.Patch(AccessTools.Method(typeof(Hardpoint),"SpawnMount"),null,new HarmonyMethod(typeof(AirStoreWeapon),"Spawned_Postfix"));
            // Core 0.0.31: the Spacebar (WeaponManager.Fire) reaches LaunchMount, not WeaponStation.Fire, for a single or
            // no target - the store station is taken at the manager first, ahead of its safety / Ready / other mods
            var manager=new HarmonyMethod(typeof(AirStoreWeapon),"ManagerFire_Prefix"){priority=Priority.First};
            harmony.Patch(AccessTools.Method(typeof(WeaponManager),"Fire",Type.EmptyTypes),manager);
            var fire=new HarmonyMethod(typeof(AirStoreWeapon),"StationFire_Prefix"){priority=Priority.First};
            harmony.Patch(AccessTools.Method(typeof(WeaponStation),"Fire"),fire);
            var remote=new HarmonyMethod(typeof(AirStoreWeapon),"StationLaunch_Prefix"){priority=Priority.First};
            harmony.Patch(AccessTools.Method(typeof(WeaponStation),"LaunchMount"),remote);
            // Core 0.0.32: a depth charge station is a bomb to the HUD; its native bomb sight never meets a missing body
            harmony.Patch(AccessTools.Method(typeof(HUDBombingState),"SetHUDWeaponState"),new HarmonyMethod(typeof(AirStoreWeapon),"BombSight_Prefix"));
            // Pass 3A-2: the CCIP pipper of a depth charge stands on the fine 0.02 s solution its release flies
            harmony.Patch(AccessTools.Method(typeof(HUDBombingState),"CCIPTrajectory"),null,new HarmonyMethod(typeof(AirStoreWeapon),"CcipTrajectory_Postfix"));
            harmony.Patch(AccessTools.PropertySetter(typeof(Aircraft),"Networkloadout"),
                prefix:new HarmonyMethod(typeof(AirStoreFittings),"AssignAnglerLoadout"));
            harmony.Patch(AccessTools.Method(typeof(Mission),"BeforeSave"),
                prefix:new HarmonyMethod(typeof(AirStoreFittings),"SaveAnglerLoadouts"));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager),"SpawnWeapons"),
                prefix:new HarmonyMethod(typeof(AirStoreFittings),"NormalizeAnglerBeforeRefit"),
                postfix:new HarmonyMethod(typeof(AirStoreFittings),"SyncRackAfterRefit"));
            // AircraftSelectionMenu builds its rows here, one per indexed hardpoint set.
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector),"AssignAircraft"),
                prefix:new HarmonyMethod(typeof(AirStoreFittings),"PrepareSkuaPreview"));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager),"LoadHardpointSet"),
                prefix:new HarmonyMethod(typeof(AirStoreFittings),"FilterSkuaSelection"),
                postfix:new HarmonyMethod(typeof(AirStoreFittings),"SyncPreview"));
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector), "ShowHardpoints"),
                prefix: new HarmonyMethod(typeof(AirStoreFittings), "PrepareSelectors"),
                postfix: new HarmonyMethod(typeof(AirStoreFittings), "HideDonorRows"));
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector),"UpdateWeapons"),
                postfix:new HarmonyMethod(typeof(AirStoreFittings),"HideDonorRows"));
            harmony.Patch(AccessTools.Method(typeof(AircraftOptions),"SetupWeaponOptions"),
                prefix:new HarmonyMethod(typeof(AirStoreFittings),"PrepareEditor"),
                postfix:new HarmonyMethod(typeof(AirStoreFittings),"HideEditorRows"));
            harmony.Patch(AccessTools.Method(typeof(WeaponSelector),"SetHidden"),
                prefix:new HarmonyMethod(typeof(AirStoreFittings),"GuardHidden"));
            harmony.Patch(AccessTools.Method(typeof(WeaponSelector),"UpdateSymmetry"),
                prefix:new HarmonyMethod(typeof(AirStoreFittings),"GuardSymmetry"));
            harmony.Patch(AccessTools.Method(typeof(BayDoor),"OpenDoor"),null,new HarmonyMethod(typeof(AirStoreFittings),"Opened"));
        }
        private static string Compact(string value)
        {
            return (value ?? "").ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", "")
                .Replace("(", "").Replace(")", "").Replace("（", "").Replace("）", "");
        }

        public static bool IsBlockedAnglerHardpointSet(string setName)
        {
            switch (Compact(setName))
            {
                case "rescuecabin": case "doorguns": case "doorgun":
                case "cargo": case "cargofore": case "cargoaft": case "cargofront": case "cargorear":
                case "cargobay": case "cargobayfront": case "cargobayrear": case "cargobayfore": case "cargobayaft":
                case "sling": case "slinghook": case "slingloadhook":
                case "救援舱": case "救援机舱": case "舱门机枪": case "舱门炮": case "门枪":
                case "货舱": case "货舱前": case "货舱后": case "吊索": case "吊索挂钩": return true;
                default: return false;
            }
        }

        private static bool DonorElectronics(string value)
        {
            string n=Compact(value);
            // 0.10.12 WeaponMount references include Radome1, RadarContainerx1 and JammingPod1.
            // Match equipment, never the generic "radar" substring on guided stores.
            return n.Contains("radome") || n.Contains("awacs") || n.Contains("earlywarning") ||
                n.Contains("radarcontainer") || n.Contains("radarpod") || n.Contains("dorsalradar") ||
                n.Contains("jammingpod") || n.Contains("jammerpod") || n.Contains("ewpod") || n.Contains("ecmpod") ||
                n=="radar" || n=="radarmount" || n=="ew1radar" || n=="radarew1" ||
                n=="aew" || n=="aewc" || n=="预警雷达" || n=="雷达罩" || n=="雷达吊舱" || n=="雷达";
        }
        public static bool IsBlockedSkuaMount(string mountKey, string mountName, string setName)
        {
            if(Compact(setName)=="dorsalmount" || DonorElectronics(mountKey) ||
                DonorElectronics(mountName) || DonorElectronics(setName)) return true;
            string n = Compact(mountKey + " " + mountName + " " + setName);
            bool guided = n.Contains("laserguided") || n.Contains("激光制导");
            return n.Contains("directedenergy") || n.Contains("dewpod") || Compact(mountKey) == "dew" ||
                Compact(mountName) == "dew" || Compact(setName) == "dew" ||
                n.Contains("vectoredengine") || n.Contains("vectored") || n.Contains("thrustvector") || n.Contains("vectorthrust") ||
                n.Contains("vectorengine") || n.Contains("vectoring") || n.Contains("vectornozzle") || n.Contains("enginevector") ||
                n.Contains("vtolengine") || n.Contains("矢量") || n.Contains("定向能") ||
                (!guided && (n.Contains("laser") || n.Contains("激光")));
        }

        private static bool Blocked(string key, HardpointSet set, string mountKey, string mountName)
        {
            string name = set != null ? set.name : null;
            if(key==VentralBuoyBay.AircraftKey)
                return !VentralBuoyBay.Allowed(key,mountKey) ||
                    Acoustics.BuoyPacks.Floor(mountKey) && !VentralBuoyBay.IsFloor(set);
            if (key == "UT_Angler") return IsBlockedAnglerHardpointSet(name) || mountKey == DonorCabinLauncher;
            return key == "UT_Skua" && IsBlockedSkuaMount(mountKey, mountName, name);
        }

        private static HardpointSet SetAt(WeaponManager manager, int i)
        {
            return manager && manager.hardpointSets != null && i < manager.hardpointSets.Length ? manager.hardpointSets[i] : null;
        }

        internal static void PrepareCabin(AircraftDefinition definition)
        {
            if (definition && definition.unitPrefab)
            {
                var manager=definition.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                PrepareSets(definition.jsonKey,manager);
                if(definition.jsonKey=="UT_Skua")
                {
                    var plane=definition.unitPrefab.GetComponent<Aircraft>();
                    if(plane) plane.loadout=StripBlocked("UT_Skua",manager?manager.hardpointSets:null,plane.loadout);
                }
            }
        }

        private static void PrepareSets(string key, WeaponManager manager)
        {
            if (!AircraftUnits.IsSharedAswAircraft(key) || !manager || manager.hardpointSets == null) return;
            foreach (HardpointSet set in manager.hardpointSets)
            {
                if (set == null) continue;
                var selected=set.mount.WeaponMount;
                if(selected && Blocked(key,set,selected.jsonKey,selected.mountName))
                    set.mount=Loadout.Mount.Empty;
                // Do not mutate a shared list, move slots or change the hardpoint/symmetry indices.
                if (ShouldHideHardpointRow(key,set))
                {
                    if (set.weaponOptions == null || set.weaponOptions.Count != 1 || set.weaponOptions[0])
                        set.weaponOptions = new List<WeaponMount> { null };
                }
                else if (set.weaponOptions != null)
                {
                    List<WeaponMount> kept = null;
                    foreach (WeaponMount m in set.weaponOptions)
                    {
                        if (!m || !Blocked(key, set, m.jsonKey, m.mountName)) continue;
                        if (kept == null) kept = new List<WeaponMount>(set.weaponOptions);
                        kept.Remove(m);
                    }
                    if (kept != null)
                    {
                        if (kept.Count == 0) kept.Add(null);
                        set.weaponOptions = kept;
                    }
                }
            }
        }

        private static void PrepareSkuaPreview(Aircraft __0)
        {
            if(!__0 || !__0.definition) return;
            string id=__0.definition.jsonKey;
            // SpawnPreview creates a local clone. Neither network start callback runs.
            if(!__0.networked && (id=="UT_Skua" || id=="UT_Angler")){
                Ensure(__0,id);
                var rack=__0.GetComponent<AirStoreFittings>();
                rack.preview=true;
                rack.Refresh();
            }
            if(id!="UT_Skua") return;
            PrepareSets("UT_Skua",__0.weaponManager);
            __0.loadout=CleanLoadout(__0,__0.weaponManager,__0.loadout);
            AircraftCustomization custom;
            if(GameManager.aircraftCustomization!=null && GameManager.aircraftCustomization.TryGetValue(__0.definition,out custom) && custom!=null)
                custom.loadout=CleanLoadout(__0,__0.weaponManager,custom.loadout);
        }

        // Last gate before vanilla SpawnMounts, including a late preset from the preview menu.
        // Passing Empty takes the game's RemoveMounts path, retaining all row indices.
        private static void FilterSkuaSelection(Aircraft ___aircraft,HardpointSet __0,ref Loadout.Mount __1)
        {
            if(BlockedSkuaSelection(___aircraft,__0,__1.WeaponMount)) __1=Loadout.Mount.Empty;
        }

        internal static string SavedKey(SavedMount entry)
        {
            var weapon = entry as SavedWeaponMount;
            return weapon == null ? null : weapon.Key;
        }

        internal static void MapDefaults(AircraftParameters parameters, Func<Loadout,Loadout> map)
        {
            parameters.DefaultPlayerLoadout = map(parameters.DefaultPlayerLoadout);
            if (parameters.StandardLoadouts == null) return;
            foreach (var preset in parameters.StandardLoadouts)
                if (preset != null) preset.loadout = map(preset.loadout);
        }

        internal static bool BlockedSkuaSelection(Aircraft aircraft,HardpointSet set,WeaponMount mount)
        {
            return mount && aircraft && aircraft.definition && aircraft.definition.jsonKey=="UT_Skua" &&
                Blocked("UT_Skua",set,mount.jsonKey,mount.mountName);
        }

        private static void PrepareSelectors(Aircraft ___aircraft)
        {
            if (___aircraft && ___aircraft.definition && ___aircraft.definition.jsonKey==VentralBuoyBay.AircraftKey) VentralBuoyBay.PreparePreview(___aircraft);
            if (___aircraft && ___aircraft.definition) PrepareSets(___aircraft.definition.jsonKey, ___aircraft.weaponManager);
        }

        public static bool ShouldHideHardpointRow(string key,string name,bool hasMount)
        {
            return AircraftUnits.IsSharedAswAircraft(key) && (!hasMount ||
                (key=="UT_Angler" ? IsBlockedAnglerHardpointSet(name) : IsBlockedSkuaMount(null,null,name)));
        }

        public static bool ShouldHideHardpointRow(string key,HardpointSet set)
        {
            return set!=null && AircraftUnits.IsSharedAswAircraft(key) &&
                (Blocked(key,set,null,null) || set.weaponOptions==null || !set.weaponOptions.Exists(m=>m));
        }

        // Weak keys keep destroyed preview and editor rows out of subsequent selections.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WeaponSelector,object> hidden =
            new System.Runtime.CompilerServices.ConditionalWeakTable<WeaponSelector,object>();

        static bool Hidden(WeaponSelector row)
        {
            object value;
            return row && hidden.TryGetValue(row,out value);
        }

        static void GuardHidden(WeaponSelector __instance,ref bool __0)
        {
            if(Hidden(__instance)) __0=true;
        }

        static bool GuardSymmetry(WeaponSelector __instance,WeaponSelector ___symmetryWeaponSelector)
        {
            return !Hidden(__instance) && !Hidden(___symmetryWeaponSelector);
        }

        static void HideRows(Aircraft a,List<WeaponSelector> rows,RectTransform panel)
        {
            if(!a || !a.definition || rows==null || !AircraftUnits.IsSharedAswAircraft(a.definition.jsonKey)) return;
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                if(!row || !ShouldHideHardpointRow(a.definition.jsonKey,SetAt(a.weaponManager,i))) continue;
                hidden.GetOrCreateValue(row);
                row.gameObject.SetActive(false);
            }
            if(panel) UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
        }

        static void HideDonorRows(Aircraft ___aircraft,List<WeaponSelector> ___weaponSelectors,Transform ___backgroundTransform)
        {
            HideRows(___aircraft,___weaponSelectors,___backgroundTransform as RectTransform);
        }

        static void PrepareEditor(SavedAircraft __0,MultiSelect<SavedUnit> ___targets,out Aircraft __state)
        {
            __state=null;
            var a=__0==null ? null : __0.Unit as Aircraft;
            var targets=___targets==null ? null : ___targets.Targets;
            if(!a || !a.definition || !a.weaponManager || targets==null || targets.Count==0) return;
            string key=a.definition.jsonKey;
            if(!AircraftUnits.IsSharedAswAircraft(key)) return;
            foreach(var item in targets)
            {
                var other=item is SavedAircraft ? item.Unit as Aircraft : null;
                if(!other || !other.definition || !other.weaponManager || other.definition.jsonKey!=key) return;
            }
            __state=a;
            PrepareSets(key,a.weaponManager);
            foreach(SavedAircraft item in targets)
            {
                var saved=item.savedLoadout;
                if(saved==null) continue;
                if(saved.Selected==null) saved.Selected=new List<SavedMount>();
                for(int i=0;i<saved.Selected.Count;i++)
                    if(ShouldHideHardpointRow(key,SetAt(a.weaponManager,i))) saved.Selected[i]=SavedMount.Empty;
            }
        }

        static void HideEditorRows(Aircraft __state,List<WeaponSelector> ___weaponSelectors,RectTransform ___loadoutPanel)
        {
            HideRows(__state,___weaponSelectors,___loadoutPanel);
        }

        private static Loadout CleanLoadout(Aircraft aircraft, WeaponManager manager, Loadout source)
        {
            if (!aircraft || !aircraft.definition || source == null || source.mounts == null) return source;
            string key = aircraft.definition.jsonKey;
            if (!AircraftUnits.IsSharedAswAircraft(key) && key!=VentralBuoyBay.AircraftKey) return source;
            if (!manager && aircraft.definition.unitPrefab)
                manager = aircraft.definition.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            if(key==VentralBuoyBay.AircraftKey)
            {
                VentralBuoyBay.Reconcile(Encyclopedia.i);
                // A network setter can run before the manager is initialized.
                // Defer migration to SpawnWeapons while the original row is still intact.
                if(!manager || VentralBuoyBay.FloorIndex(manager.hardpointSets)<0) return source;
                VentralBuoyBay.Offer(manager.hardpointSets);
                source=VentralBuoyBay.Migrate(source,manager.hardpointSets);
            }
            return StripBlocked(key,manager?manager.hardpointSets:null,source);
        }

        internal static Loadout StripBlocked(string key,HardpointSet[] sets,Loadout source)
        {
            if(source==null || source.mounts==null) return source;
            Loadout copy = null;
            for (int i = 0; i < source.mounts.Count; i++)
            {
                WeaponMount m = source.mounts[i].WeaponMount;
                if (ReferenceEquals(m,null) || !Blocked(key, sets!=null && i<sets.Length?sets[i]:null, m.jsonKey, m.mountName)) continue;
                if (copy == null) copy = source.Clone();
                copy.mounts[i] = Loadout.Mount.Empty;
            }
            return copy ?? source;
        }

        private static void NormalizeAnglerBeforeRefit(WeaponManager __instance, Aircraft ___aircraft)
        {
            if (___aircraft) ___aircraft.loadout = CleanLoadout(___aircraft, __instance, ___aircraft.loadout);
        }

        private static void SyncRackAfterRefit(Aircraft ___aircraft)
        {
            // LoadoutSelector.UpdateWeapons also calls SpawnWeapons for the menu preview.
            BuoyLauncherRig.SyncEquippedPack(___aircraft);
            SyncPreview(___aircraft);
        }

        // LoadHardpointSet covers both SpawnMounts and Empty. Do not wait for LateUpdate.
        private static void SyncPreview(Aircraft ___aircraft)
        {
            if(!___aircraft || ___aircraft.networked) return;
            var rack=___aircraft.GetComponent<AirStoreFittings>();
            if(rack && rack.preview) rack.Refresh();
        }

        private static void AssignAnglerLoadout(Aircraft __instance, ref Loadout __0)
        {
            __0 = CleanLoadout(__instance, __instance.weaponManager, __0);
        }

        private static void SaveAnglerLoadouts(Mission __instance)
        {
            if (__instance.aircraft == null || !Encyclopedia.i) return;
            foreach (var saved in __instance.aircraft)
            {
                if (saved == null || (!AircraftUnits.IsSharedAswAircraft(saved.type) && saved.type!=VentralBuoyBay.AircraftKey) || saved.savedLoadout == null ||
                    saved.savedLoadout.Selected == null) continue;
                var type = Encyclopedia.i.aircraft.Find(delegate(AircraftDefinition d) { return d && d.jsonKey == saved.type; });
                var manager = type && type.unitPrefab ? type.unitPrefab.GetComponentInChildren<WeaponManager>(true) : null;
                if(saved.type==VentralBuoyBay.AircraftKey && manager)
                    VentralBuoyBay.MigrateSaved(saved.savedLoadout,VentralBuoyBay.FloorIndex(manager.hardpointSets));
                var rows = saved.savedLoadout.Selected;
                SavedLoadout clean = null;
                for (int i = 0; i < rows.Count; i++)
                {
                    string mount = SavedKey(rows[i]);
                    if (string.IsNullOrEmpty(mount)) continue;
                    var option = saved.type == "UT_Skua" && Encyclopedia.i.weaponMounts != null ?
                        Encyclopedia.i.weaponMounts.Find(delegate(WeaponMount m) { return m && m.jsonKey == mount; }) : null;
                    if (!Blocked(saved.type, SetAt(manager, i), mount, option ? option.mountName : null)) continue;
                    if (clean == null) clean = new SavedLoadout { Selected = new List<SavedMount>(rows) };
                    clean.Selected[i] = SavedMount.Empty;
                }
                if (clean != null) saved.savedLoadout = clean;
            }
        }
        internal static void Ensure(Aircraft a,string id)
        {
            if(id!="UT_Angler" && id!="UT_Skua" && id!="UT_SH90" && id!="UT_Gorgon")return;
            PrepareSets(id, a.weaponManager);
            if(!a.GetComponent<AirStoreFittings>()){
                var c=a.gameObject.AddComponent<AirStoreFittings>();c.owner=a;c.key=id;
            }
        }
        private static void Opened(BayDoor __instance,float __0)
        {
            AirStoreFittings f;
            if(Doors.TryGetValue(__instance,out f) && f && f.MayShowBay())f.doorUntil=Time.time+Mathf.Clamp(__0,0,30)+3f;
        }
        private bool MayShowBay()
        {
            if(preview || !owner || owner.disabled || owner.NetworkunitState==Unit.UnitState.Returned || !BayCarrying || owner.IsLanded())return false;
            var hangar=owner.NetworkspawningHangar;
            if(!hangar)return true;
            var origin=hangar.GetSpawnTransform();
            return !origin || (owner.transform.position-origin.position).sqrMagnitude>225;
        }
        private void Bind()
        {
            var manager=owner.weaponManager;
            if(!manager || manager.hardpointSets==null || (!preview && (owner.partLookup==null || owner.partLookup.Count<2)))return;
            var all=new HashSet<Transform>(owner.GetComponentsInChildren<Transform>(true));
            if(owner.partLookup!=null) foreach(var part in owner.partLookup)if(part)all.UnionWith(part.GetComponentsInChildren<Transform>(true));
            foreach(var t in all)if(t.name.StartsWith("UT_Anchor_",StringComparison.Ordinal))anchors[t.name.Substring(10)]=t;
            if(preview && anchors.Count==0) return;
            foreach(var set in manager.hardpointSets){
                for(int i=0;i<set.hardpoints.Count;i++){
                    var p=set.hardpoints[i];if(p==null || !p.transform)continue;
                    bool internalBay=set.name=="Weapon Bay";
                    string side=owner.transform.InverseTransformPoint(p.transform.position).x<0?"_L":"_R";
                    string name=internalBay?"Bay":set.name=="Left Fuselage Pylon"?"Pylon_L":set.name=="Right Fuselage Pylon"?"Pylon_R":
                        set.name=="Centerline store"?"Pylon_C":set.name=="Inner Wing Pylons"?"Inner"+side:set.name=="Outer Wing Pylons"?"Outer"+side:null;
                    if(name==null)continue;
                    Transform mark;anchors.TryGetValue(name,out mark);
                    fittings.Add(new Fitting{Point=p,Anchor=mark,Bay=internalBay});
                    if(key=="UT_Skua" && internalBay){bay=p;foreach(var d in p.bayDoors)if(d)Doors[d]=this;}
                }
            }
            if(key=="UT_Skua" && bay!=null){
                leftHinge=MakeHinge(all,"UT_BayDoor_L",out leftClosed);
                rightHinge=MakeHinge(all,"UT_BayDoor_R",out rightClosed);
            }
            Transform optic;
            if(key=="UT_Angler" && anchors.TryGetValue("Optic",out optic)){
                var turret=all.FirstOrDefault(t=>t.name=="UT_Turret");
                if(turret && !optic.IsChildOf(turret))turret.position=optic.position;
            }
            bound=true;
        }
        private Transform MakeHinge(IEnumerable<Transform> all,string name,out Quaternion rest)
        {
            rest=Quaternion.identity;
            var leaf=all.FirstOrDefault(t=>t.name==name);
            if(!leaf || !leaf.parent)return null;
            var native=leaf.parent.GetComponent<BayDoor>();
            if(!native)return null;
            var hinge=new GameObject("UT_VisualHinge_"+name.Substring(3)).transform;
            hinge.SetParent(native.transform.parent,false);
            hinge.position=leaf.position;hinge.rotation=owner.transform.rotation;
            rest=hinge.localRotation;
            leaf.SetParent(hinge,true);
            return hinge;
        }
        private void LateUpdate()
        {
            if(!owner)return;
            if(!bound && Time.unscaledTime<refreshAt)return;
            Refresh();
        }
        private void Refresh()
        {
            if(!bound){refreshAt=Time.unscaledTime+.2f;Bind();if(!bound)return;}
            if(bay!=null){
                if(!MayShowBay())doorUntil=0f;
                float fraction=0;
                if(doorUntil>Time.time)foreach(var d in bay.bayDoors)if(d)fraction=Mathf.Max(fraction,(float)OpenAmount.GetValue(d));
                BayFraction=Mathf.Clamp01(fraction);
                if(leftHinge)leftHinge.localRotation=leftClosed*Quaternion.AngleAxis(-110*BayFraction,Vector3.forward);
                if(rightHinge)rightHinge.localRotation=rightClosed*Quaternion.AngleAxis(110*BayFraction,Vector3.forward);
            }
            foreach(var f in fittings){
                Sync(f);
                bool visible=!f.Bay || key!="UT_Skua" || BayFraction>.025f;
                if(f.Artwork){
                    if(f.Anchor){f.Artwork.rotation=f.Anchor.rotation;f.Artwork.position=f.Anchor.position-f.Anchor.up*f.Height;}
                    f.Artwork.gameObject.SetActive(visible);
                }
                if(f.Stock!=null)f.Stock.Update(visible);
            }
        }
        private void Sync(Fitting f)
        {
            var current=(GameObject)Spawned.GetValue(f.Point);
            if(ReferenceEquals(current,f.Instance))return;
            // Unity defers destruction of the previous mount until the end of the frame.
            if(preview && f.Instance) f.Instance.SetActive(false);
            if(f.Stock!=null){f.Stock.Clear();f.Stock=null;}
            f.Instance=current;f.Artwork=null;f.Items=null;f.Model=null;f.Height=0;
            if(!current)return;
            var mount=f.Point.GetMount().WeaponMount;
            string id=mount?mount.jsonKey:null;
            if(id!=null && id.StartsWith("UT_Air_",StringComparison.Ordinal)){
                f.Artwork=current.transform.Find("UT_VisualStores");
                if(!f.Artwork)return;
                f.Items=f.Artwork.Cast<Transform>().Select(t=>t.gameObject).ToArray();
                f.Model=mount.mountName.Split(' ')[0];
                if(f.Anchor){
                    f.Artwork.position=f.Anchor.position;
                    f.Artwork.rotation=f.Anchor.rotation;
                }
                // The signed bay marker is its ceiling, like the underside of an external pylon.
                if(f.Anchor || !f.Bay){
                    Vector3 up=f.Anchor?f.Anchor.up:owner.transform.up;
                    f.Height=StockStoreAppearance.Top(f.Artwork,up);
                    f.Artwork.position-=up*f.Height;
                }
            }else if(f.Anchor){
                f.Stock=new StockStoreAppearance(current.transform,f.Anchor);
            }
        }
        private IEnumerable<Fitting> Installed(string model)
        {
            foreach(var f in fittings){
                Sync(f);
                if(f.Instance && f.Point.GetMount().WeaponMount && f.Model==model && f.Items!=null)yield return f;
            }
        }
        public static bool UsesSkuaBay(Aircraft aircraft,Transform item)
        {
            var rack=aircraft?aircraft.GetComponent<AirStoreFittings>():null;
            if(!rack || !item || rack.bay==null)return false;
            foreach(var f in rack.fittings)
                if(f.Point==rack.bay && f.Artwork && item.parent==f.Artwork &&
                    f.Instance && (GameObject)Spawned.GetValue(f.Point)==f.Instance)return true;
            return false;
        }
        public static bool Mounted(Aircraft a,string model)
        {
            var f=a?a.GetComponent<AirStoreFittings>():null;return f && f.Installed(model).Any();
        }
        public static int Count(Aircraft a,string model)
        {
            var f=a?a.GetComponent<AirStoreFittings>():null;
            return f?f.Installed(model).Sum(m=>m.Items.Count(i=>i && i.activeSelf)):0;
        }
        public static bool TryUse(Aircraft a,string model,Func<Transform,bool> show)
        {
            var f=a?a.GetComponent<AirStoreFittings>():null;
            if(!f || !a.IsServer || a.disabled || f.usingItem || show==null)return false;
            Player pilot;
            if(!GameManager.GetLocalPlayer(out pilot) || !pilot || pilot.Aircraft!=a)return false;
            f.usingItem=true;
            try{
                foreach(var m in f.Installed(model)){
                    var item=m.Items.LastOrDefault(i=>i && i.activeSelf);
                    if(!item)continue;
                    if(!show(item.transform))return false;
                    if(!item || !m.Point.GetMount().WeaponMount || (GameObject)Spawned.GetValue(m.Point)!=m.Instance)return false;
                    item.SetActive(false);
                    if(m.Bay && f.bay==m.Point && f.MayShowBay())m.Point.SpringOpenBayDoors();
                    return true;
                }
                return false;
            }finally{f.usingItem=false;}
        }
        /// <summary>Carried stores of a model still on the aircraft's installed pylons and bay (Core 0.0.29, the AI's stock).</summary>
        internal int CountModel(string model)
        {
            if(string.IsNullOrEmpty(model))return 0;
            if(!bound){Bind();if(!bound)return 0;}
            int n=0;
            foreach(var m in Installed(model))
                foreach(var i in m.Items)if(i && i.activeSelf)n++;
            return n;
        }

        /// <summary>
        /// The aircraft's own AI lets go of one carried <paramref name="model"/> (Core 0.0.29): the last live store on an
        /// installed pylon or in the bay (whose doors spring open for it) is hidden, so the aircraft visibly drops a real
        /// carried store and never more than it carries. Host-simulated aircraft nobody flies only. The release point
        /// (scene coordinates) and the nose direction it leaves along come back.
        /// </summary>
        internal bool TryConsumeForAI(string model,out Vector3 releaseLocal,out Vector3 releaseForward)
        {
            releaseLocal=Vector3.zero;releaseForward=Vector3.forward;
            if(!owner || owner.disabled || !owner.IsServer || !owner.LocalSim || usingItem || string.IsNullOrEmpty(model))return false;
            // a person in the seat always decides what is dropped
            if(owner.Player || owner.NetworkplayerRef.Valid())return false;
            if(!bound){Bind();if(!bound)return false;}
            usingItem=true;
            try{
                foreach(var m in Installed(model).ToList()){
                    if(!m.Point.GetMount().WeaponMount || (GameObject)Spawned.GetValue(m.Point)!=m.Instance)continue;
                    var item=m.Items.LastOrDefault(i=>i && i.activeSelf);
                    if(!item)continue;
                    bool internalBay=m.Bay && bay==m.Point;
                    if(internalBay && !MayShowBay())continue;
                    releaseLocal=item.transform.position;
                    releaseForward=owner.transform.forward;
                    if(internalBay)m.Point.SpringOpenBayDoors();
                    item.SetActive(false);
                    return true;
                }
                return false;
            }finally{usingItem=false;}
        }
        private void OnDestroy()
        {
            if(bay!=null)foreach(var d in bay.bayDoors)if(!ReferenceEquals(d,null))Doors.Remove(d);
            foreach(var f in fittings)if(f.Stock!=null)f.Stock.Clear();
        }
    }
}
