using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
using Undertow.Acoustics;
using Object=UnityEngine.Object;

namespace Undertow.Content
{
    // Resolve the stock floor station by identity, never by the old cargo set index.
    internal sealed class VentralBuoyBay : MonoBehaviour
    {
        internal const string AircraftKey="QuadVTOL1", DonorKey="AGM1_floorLauncher_QuadVTOL1";
        const int Capacity=20;
        static readonly WeaponMount[] options=new WeaponMount[2];
        [SerializeField] Transform[] cells;
        [SerializeField] BayDoor[] doors;
        Aircraft plane;
        BuoyStation station;
        int left=Capacity;
        internal bool Ready {get{return station && plane;}}
        internal static bool Allowed(string aircraft,string mount)
        {
            return mount!=AswCatalogue.BuoyRack20 && (!BuoyPacks.Floor(mount) || aircraft==AircraftKey);
        }
        static readonly System.Reflection.FieldInfo Disabled=AccessTools.Field(typeof(WeaponMount),"disabled");
        static int knownCount=-1;
        static WeaponMount lastLegacy;
        internal static void CheckPack(Encyclopedia e)
        {
            if(!e || e.weaponMounts==null) return;
            WeaponMount legacy;
            if(knownCount!=e.weaponMounts.Count || Encyclopedia.WeaponLookup!=null &&
                Encyclopedia.WeaponLookup.TryGetValue(AswCatalogue.BuoyRack20,out legacy) &&
                !ReferenceEquals(lastLegacy,legacy)) Reconcile(e);
        }
        internal static void Reconcile(Encyclopedia e)
        {
            if(!e || e.weaponMounts==null) return;
            // Registration belongs to the pre-index pass. Never reorder or delete network definitions here.
            IndexMounts(e.weaponMounts);
            WeaponMount old;
            if(Encyclopedia.WeaponLookup!=null && Encyclopedia.WeaponLookup.TryGetValue(AswCatalogue.BuoyRack20,out old) && old)
            {
                Disabled.SetValue(old,true);
                lastLegacy=old;
            }
            if(e.aircraft==null) return;
            foreach(var def in e.aircraft)
            {
                if(!def || !def.unitPrefab) continue;
                var wm=def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                if(wm) Offer(wm.hardpointSets,def.jsonKey==AircraftKey);
            }
            knownCount=e.weaponMounts.Count;
        }
        internal static void IndexMounts(List<WeaponMount> mounts)
        {
            foreach(var m in mounts)
            {
                if(ReferenceEquals(m,null)) continue;
                if(Legacy(m)) Disabled.SetValue(m,true);
                else if(BuoyPacks.Floor(m.jsonKey))
                {
                    Disabled.SetValue(m,false);
                    options[m.jsonKey==BuoyPacks.FloorP?0:1]=m;
                }
            }
        }
        internal static bool IsFloor(HardpointSet set)
        {
            return set!=null && set.weaponOptions!=null && set.weaponOptions.Exists(m=>!ReferenceEquals(m,null) && m.jsonKey==DonorKey);
        }
        internal static int FloorIndex(HardpointSet[] sets)
        {
            return sets==null?-1:Array.FindIndex(sets,IsFloor);
        }
        static bool Legacy(WeaponMount m) {return !ReferenceEquals(m,null) && m.jsonKey==AswCatalogue.BuoyRack20;}
        internal static Loadout Migrate(Loadout source,HardpointSet[] sets)
        {
            if(source==null || source.mounts==null || !source.mounts.Exists(m=>Legacy(m.WeaponMount))) return source;
            int floor=FloorIndex(sets);
            if(floor<0 || ReferenceEquals(options[0],null)) return source;
            var rows=new List<Loadout.Mount>(source.mounts);
            for(int i=0;i<rows.Count;i++) if(Legacy(rows[i].WeaponMount)) rows[i]=Loadout.Mount.Empty;
            while(rows.Count<=floor) rows.Add(Loadout.Mount.Empty);
            if(ReferenceEquals(rows[floor].WeaponMount,null) || !BuoyPacks.Floor(rows[floor].WeaponMount.jsonKey)) rows[floor]=new Loadout.Mount(options[0]);
            return new Loadout(rows);
        }
        internal static void MigrateSaved(SavedLoadout saved,int floor)
        {
            if(saved==null || saved.Selected==null || floor<0 || !saved.Selected.Exists(x=>AirStoreFittings.SavedKey(x)==AswCatalogue.BuoyRack20)) return;
            var rows=new List<SavedMount>(saved.Selected);
            for(int i=0;i<rows.Count;i++) if(AirStoreFittings.SavedKey(rows[i])==AswCatalogue.BuoyRack20) rows[i]=SavedMount.Empty;
            while(rows.Count<=floor) rows.Add(SavedMount.Empty);
            if(!BuoyPacks.Floor(AirStoreFittings.SavedKey(rows[floor]))) rows[floor]=new SavedWeaponMount(BuoyPacks.FloorP);
            saved.Selected=rows;
        }
        // Native CreateLoadout discards disabled mounts before the network setter ever sees them.
        static void BeforeCreate(SavedLoadout __instance,WeaponManager __0)
        {
            if(!__0 || FloorIndex(__0.hardpointSets)<0) return;
            var a=__0.GetComponentInParent<Aircraft>(true);
            if(a && a.definition && a.definition.jsonKey!=AircraftKey) return;
            Reconcile(GameEncyclopedia.Current);
            Offer(__0.hardpointSets);
            MigrateSaved(__instance,FloorIndex(__0.hardpointSets));
        }
        static void BeforePreview() {Reconcile(GameEncyclopedia.Current);}
        internal static void PreparePreview(Aircraft a)
        {
            if(!a.weaponManager) return;
            var sets=a.weaponManager.hardpointSets;
            Offer(sets);
            AircraftCustomization custom;
            if(GameManager.aircraftCustomization!=null && GameManager.aircraftCustomization.TryGetValue(a.definition,out custom) && custom!=null)
                custom.loadout=Migrate(custom.loadout,sets);
            var param=a.definition.aircraftParameters;
            if(param) AirStoreFittings.MapDefaults(param,load=>Migrate(load,sets));
        }
        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(AircraftSelectionMenu),"OnEnable"),new HarmonyMethod(typeof(VentralBuoyBay),"BeforePreview"));
            h.Patch(AccessTools.Method(typeof(AircraftSelectionMenu),"SpawnPreview"),new HarmonyMethod(typeof(VentralBuoyBay),"BeforePreview"));
            h.Patch(AccessTools.Method(typeof(SavedLoadout),"CreateLoadout",new[]{typeof(WeaponManager)}),new HarmonyMethod(typeof(VentralBuoyBay),"BeforeCreate"));
            h.Patch(AccessTools.Method(typeof(Hardpoint),"SpawnMount"),new HarmonyMethod(typeof(VentralBuoyBay),"BeforeSpawn"));
        }
        static HardpointSet LegacyFloor(Aircraft a)
        {
            if(!a || !a.definition || a.definition.jsonKey!=AircraftKey || !a.weaponManager) return null;
            Reconcile(GameEncyclopedia.Current);
            var sets=a.weaponManager.hardpointSets;
            Offer(sets);
            int index=FloorIndex(sets);
            if(index<0 || !options[0]) return null;
            a.loadout=Migrate(a.loadout,sets);
            return sets[index];
        }
        static void Redirect(HardpointSet floor,Aircraft a)
        {
            if(floor.mount.WeaponMount && BuoyPacks.Floor(floor.mount.WeaponMount.jsonKey) && Installed(a)) return;
            floor.RemoveMounts();
            floor.SpawnMounts(a,new Loadout.Mount(options[0]));
        }
        internal static bool AllowMount(HardpointSet __instance,Aircraft __0,ref Loadout.Mount __1)
        {
            if(!__1.WeaponMount) return true;
            // Old saved v059 loadouts can still name a standard rack on a JATO set.
            if(AswLoadoutExpander.Booster(__instance.name) && (__1.WeaponMount.jsonKey??"").StartsWith("UT_"))return false;
            if(AirStoreFittings.BlockedSkuaSelection(__0,__instance,__1.WeaponMount)) return false;
            if(Legacy(__1.WeaponMount))
            {
                var floor=LegacyFloor(__0);
                if(floor==null) return false;
                if(__instance!=floor) {Redirect(floor,__0);return false;}
                __1=new Loadout.Mount(options[0]);
            }
            return Allowed(__0 && __0.definition?__0.definition.jsonKey:null,__1.WeaponMount.jsonKey) &&
                (!BuoyPacks.Floor(__1.WeaponMount.jsonKey) || IsFloor(__instance));
        }
        internal static bool BeforeSpawn(Hardpoint __instance,Aircraft __0,ref Loadout.Mount __1)
        {
            if(AirStoreFittings.BlockedSkuaSelection(__0,null,__1.WeaponMount)) return false;
            if(!Legacy(__1.WeaponMount)) return true;
            var floor=LegacyFloor(__0);
            if(floor==null || floor.hardpoints==null) return false;
            if(!floor.hardpoints.Contains(__instance)) {Redirect(floor,__0);return false;}
            floor.mount=__1=new Loadout.Mount(options[0]);
            return true;
        }

        internal static void Register(Encyclopedia e,Transform templates)
        {
            Array.Clear(options,0,options.Length);
            var donor=e.weaponMounts.Find(m=>m && m.jsonKey==DonorKey);
            if(!donor || !donor.prefab)
            {
                UndertowPlugin.Log.LogWarning("VL-49 floor launcher unavailable: "+DonorKey);
                return;
            }
            for(int i=0;i<options.Length;i++)
            {
                var pack=BuoyPacks.FloorPacks[i];
                var mount=e.weaponMounts.Find(m=>m && m.jsonKey==pack.Key);
                if(!mount)
                {
                    var root=Object.Instantiate(donor.prefab,templates,false);
                    root.name=pack.Key;
                    var rig=root.AddComponent<VentralBuoyBay>();
                    if(!rig.ConvertCells(pack.Active>0))
                    {
                        Object.Destroy(root);
                        UndertowPlugin.Log.LogWarning("VL-49: incompatible floor prefab, expected twenty individual cells");
                        return;
                    }
                    mount=Object.Instantiate(donor);
                    mount.name=mount.jsonKey=pack.Key;
                    mount.hideFlags=HideFlags.DontUnloadUnusedAsset;
                    mount.prefab=root;mount.mountName=pack.Name;
                    BuoyPackMounts.SetPackInfo(mount,pack);
                    mount.ammo=Capacity;
                    Disabled.SetValue(mount,false);
                    mount.emptyCost=donor.emptyCost+pack.Price;
                    mount.emptyMass=mount.mass=donor.emptyMass+pack.Count*BuoyPacks.BuoyMassKg;
                    mount.Cargo=mount.Troops=false;
                    mount.missileBay=true;
                    e.weaponMounts.Add(mount);
                }
                options[i]=mount;
            }
        }
        internal static void Offer(HardpointSet[] sets,bool tarantula=true)
        {
            if(sets==null) return;
            int floor=tarantula?FloorIndex(sets):-1;
            bool migrate=false;
            for(int i=0;i<sets.Length;i++)
            {
                var set=sets[i];
                if(set==null) continue;
                if(Legacy(set.mount.WeaponMount)) {set.mount=Loadout.Mount.Empty;migrate=true;}
                var list=set.weaponOptions;
                if(list==null) continue;
                bool offer=i==floor && !ReferenceEquals(options[0],null) && !ReferenceEquals(options[1],null);
                int found=0;
                bool dirty=false;
                foreach(var m in list)
                {
                    if(ReferenceEquals(m,null)) continue;
                    if(Legacy(m)) {Disabled.SetValue(m,true);dirty=true;}
                    if(!BuoyPacks.Floor(m.jsonKey)) continue;
                    if(!offer || found>=2 || !ReferenceEquals(m,options[found])) dirty=true;
                    found++;
                }
                if(!dirty && found==(offer?2:0)) continue;
                var clean=list.FindAll(m=>ReferenceEquals(m,null) || !AswCatalogue.IsKitMount(m.jsonKey));
                if(clean.Count==0) clean.Add(null);
                if(offer) clean.AddRange(options);
                set.weaponOptions=clean;
            }
            if(migrate && floor>=0 && ReferenceEquals(sets[floor].mount.WeaponMount,null)) sets[floor].mount=new Loadout.Mount(options[0]);
        }

        // Spawned hardware wins over stale UI state. During initialization the
        // replicated loadout may arrive before either native mount field.
        internal static string ResolveKey(string installed,string point,string selected,string saved)
        {
            string key=installed ?? point ?? selected ?? saved;
            return key==AswCatalogue.BuoyRack20?BuoyPacks.FloorP:BuoyPacks.Floor(key)?key:null;
        }
        internal static string Resolve(Aircraft a,out HardpointSet set,out int stamp)
        {
            set=null;stamp=0;
            if(!a || !a.definition || a.definition.jsonKey!=AircraftKey || !a.weaponManager) return null;
            var sets=a.weaponManager.hardpointSets;
            int i=FloorIndex(sets);
            if(i<0) return null;
            set=sets[i];
            var rows=a.loadout==null?null:a.loadout.mounts;
            var saved=rows!=null && i<rows.Count?rows[i].WeaponMount:null;
            WeaponMount point=null;
            string installed=null;
            if(set.hardpoints!=null) foreach(var hp in set.hardpoints)
            {
                if(hp==null) continue;
                var root=(GameObject)AirStoreFittings.Spawned.GetValue(hp);
                if(hp.GetMount().WeaponMount) point=hp.GetMount().WeaponMount;
                if(!root) continue;
                var bay=root.GetComponent<VentralBuoyBay>();
                if(!bay) continue;
                stamp=(root.GetInstanceID() & 0x7fffffff) | 1;
                if(bay.station) installed=bay.station.Kind==BuoyType.Active?BuoyPacks.FloorA:BuoyPacks.FloorP;
                break;
            }
            string key=ResolveKey(installed,point?point.jsonKey:null,set.mount.WeaponMount?set.mount.WeaponMount.jsonKey:null,saved?saved.jsonKey:null);
            if(key!=null && stamp==0) stamp=key==BuoyPacks.FloorA?2:4;
            return key;
        }
        internal int Remaining {get{return left;}}
        static Transform Part(Transform parent,string name,Mesh mesh,Material paint)
        {
            var go=new GameObject(name);
            go.layer=parent.gameObject.layer;
            go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial=paint;
            return go.transform;
        }
        static T Field<T>(object obj,string key)
        {
            return (T)AccessTools.Field(obj.GetType(),key).GetValue(obj);
        }
        internal static Vector3 CellOffset(int i,int columns,int rows,float pitch)
        {
            return new Vector3(i%columns*pitch,i/columns%rows*pitch,0);
        }
        bool ConvertCells(bool active)
        {
            var anchors=new List<Transform>(Capacity);
            // Preserve both the moving parent and the individual round's authored pose.
            foreach(var round in GetComponentsInChildren<MountedMissile>(true))
            {
                anchors.Add(round.transform);
                foreach(var r in round.GetComponentsInChildren<Renderer>(true)) r.enabled=false;
                foreach(var collider in round.GetComponentsInChildren<Collider>(true)) collider.enabled=false;
            }
            foreach(var launcher in GetComponentsInChildren<MissileLauncher>(true))
            {
                var exits=Field<Transform[]>(launcher,"launchTransforms");
                if(exits!=null && exits.Length>0) anchors.AddRange(exits);
                else
                {
                    int cols=Field<int>(launcher,"cellColumns"),rows=Field<int>(launcher,"cellRows");
                    float pitch=Field<float>(launcher,"cellSeperation");
                    if(cols*rows!=Capacity || pitch<=0) return false;
                    for(int i=0;i<Capacity;i++)
                    {
                        var cell=new GameObject("SB exit").transform;
                        cell.SetParent(launcher.transform,false);
                        cell.localPosition=CellOffset(i,cols,rows,pitch);
                        anchors.Add(cell);
                    }
                }
            }
            if(anchors.Count!=Capacity || anchors.Exists(t=>!t)) return false;
            // Inactive private template only. A disabled Weapon is still enumerated by SpawnMount.
            foreach(var w in GetComponentsInChildren<Weapon>(true)) Object.DestroyImmediate(w);
            // Round and hardpoint references can point outside the mount, to the cargo ramp.
            doors=Array.FindAll(GetComponentsInChildren<BayDoor>(true),OwnHinge);
            cells=new Transform[Capacity];
            var body=RigMesh.PrismY(.062f,-.42f,.38f,18);
            var rim=RigMesh.AnnulusY(.045f,.065f,.37f,.406f,20);
            var plug=RigMesh.PrismY(.044f,.378f,.405f,16);
            var stripe=RigMesh.AnnulusY(.061f,.064f,.28f,.316f,20);
            var steel=RigMesh.Paint("SB alloy",new Color(.48f,.52f,.55f),.7f,.35f);
            var cap=RigMesh.Paint("SB cap",active?new Color(1,.55f,.04f):new Color(.05f,.85f,1),.2f,.4f);
            var tip=RigMesh.Paint("SB lock",active?new Color(.78f,.025f,.09f):new Color(1,.86f,.1f),.3f,.45f);
            // Stock exits sit inside the floor cassette. Project its front face onto
            // the cell axis so the coloured end caps are visible in the apertures.
            var box=Array.Find(GetComponentsInChildren<MeshFilter>(true),x=>x.name=="launcherBox" && x.sharedMesh);
            for(int i=0;i<Capacity;i++)
            {
                var cell=Part(anchors[i],"SB "+(i+1),body,steel);
                cell.localRotation=Quaternion.FromToRotation(Vector3.up,Vector3.forward);
                if(box)
                {
                    var bounds=box.sharedMesh.bounds;
                    var toCell=anchors[i].worldToLocalMatrix*box.transform.localToWorldMatrix;
                    var extent=bounds.extents;
                    float face=toCell.MultiplyPoint3x4(bounds.center).z+Mathf.Abs(toCell.m20)*extent.x+
                        Mathf.Abs(toCell.m21)*extent.y+Mathf.Abs(toCell.m22)*extent.z;
                    cell.localPosition=Vector3.forward*(face-.39f);
                }
                Part(cell,"Collar",rim,cap);
                Part(cell,"Drogue",plug,tip);
                Part(cell,"Band",stripe,cap);
                cells[i]=cell;
            }
            return true;
        }
        internal void Attach(Aircraft aircraft,Hardpoint hp,BuoyStation w)
        {
            plane=aircraft;station=w;
        }
        internal static bool ShouldOpenDoor(bool owned,string path)
        {
            if(!owned || string.IsNullOrEmpty(path)) return false;
            string n=path.Replace("_","").Replace(" ","").Replace("-","").ToLowerInvariant();
            return n.Contains("launcherhinge") && !n.Contains("cargo") && !n.Contains("ramp") &&
                !n.Contains("hatch") && !n.Contains("reardoor");
        }
        bool OwnHinge(BayDoor door)
        {
            if(!door || !door.transform.IsChildOf(transform)) return false;
            string path=door.name;
            for(var t=door.transform.parent;t && t!=transform;t=t.parent) path=t.name+"/"+path;
            return ShouldOpenDoor(true,path);
        }
        void Open()
        {
            foreach(var door in doors)
                if(door && door.transform.IsChildOf(transform)) door.OpenDoor(1.5f);
        }
        void Update()
        {
            if(Ready && left>0 && !plane.disabled && plane.weaponManager &&
                BuoyStation.Of(plane.weaponManager.currentWeaponStation)==station && !plane.IsLanded()) Open();
        }
        internal static int NextCell(int aboard) {return aboard<=0 || aboard>Capacity?-1:Capacity-aboard;}
        internal void Sync(int aboard)
        {
            left=Math.Max(0,Math.Min(aboard,Capacity));
            for(int i=0;i<cells.Length;i++) cells[i].gameObject.SetActive(i>=Capacity-left);
        }
        // In flight the rear floor belongs to a separate rigid body, outside
        // the aircraft transform tree. Follow the actual spawned mount.
        internal static VentralBuoyBay Installed(Aircraft a)
        {
            var set=AcousticDriver.MountSet(a,BuoyPacks.FloorP) ?? AcousticDriver.MountSet(a,BuoyPacks.FloorA);
            if(set==null || set.hardpoints==null) return null;
            foreach(var hp in set.hardpoints)
            {
                var instance=hp!=null?(GameObject)AirStoreFittings.Spawned.GetValue(hp):null;
                var bay=instance?instance.GetComponent<VentralBuoyBay>():null;
                if(bay) return bay;
            }
            return null;
        }
        internal static bool Drop(Aircraft a,int kind,out Vector3 nozzle,out Vector3 velocity)
        {
            var bay=Installed(a);
            if(bay) return bay.RemoteDrop(bay.left-1,kind,out nozzle,out velocity);
            nozzle=velocity=Vector3.zero;return false;
        }
        internal bool RemoteDrop(int after,int kind,out Vector3 nozzle,out Vector3 velocity)
        {
            nozzle=velocity=Vector3.zero;
            int index=NextCell(after+1);
            if(!Ready || index<0 || kind!=(int)station.Kind) return false;
            Open();
            nozzle=cells[index].position+cells[index].up*.405f-plane.transform.up*.44f;
            velocity=-plane.transform.up*6;
            Sync(after);
            return true;
        }
    }
}
