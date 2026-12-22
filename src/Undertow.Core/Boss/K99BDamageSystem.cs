using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Undertow.Platform;

namespace Undertow.Boss
{
    // The game resolves IDamageable on the struck collider. Forward the starboard
    // collider into the same registered zone, keeping separate armored bay budgets.
    internal sealed class K99BStarboardBay : MonoBehaviour, IDamageable
    {
        internal K99BDamageSystem Damage;
        UnitPart Zone {get{return Damage.Parts["drone_catapult"];}}
        public void TakeDamage(float pierce,float blast,float fraction,float fire,float impact,PersistentID owner)
        {
            if (DepthProtection.Shielded(SubmarineRegistry.PlatformOf(GetUnit() as Ship))) return;
            Damage.Apply("drone_catapult",K99BDamageSystem.Net(GetArmorProperties(),pierce,blast,fraction,fire,impact),owner,1);
        }
        public void ApplyDamage(float pierce,float blast,float fire,float impact)
        {TakeDamage(pierce,blast,1,fire,impact,default(PersistentID));}
        public void TakeShockwave(Vector3 point,float pressure,float impulse) {Zone.TakeShockwave(point,pressure,impulse);}
        public void Break(Vector3 velocity,Vector3 relativePos) {Damage.Apply("drone_catapult",4800,default(PersistentID),1);}
        public ArmorProperties GetArmorProperties() {return Zone.GetArmorProperties();}
        public Unit GetUnit() {return Zone.parentUnit;}
        public float GetMass() {return Zone.GetMass();}
        public Transform GetTransform() {return transform;}
    }

    internal sealed class K99BDamageSystem
    {
        internal readonly Dictionary<string,UnitPart> Parts=new Dictionary<string,UnitPart>();
        readonly Dictionary<string,float> initial=new Dictionary<string,float>();
        readonly K99BBossController boss;
        readonly BoxCollider[] faces=new BoxCollider[4];
        readonly BoxCollider[] bays=new BoxCollider[2];
        internal readonly float[] BayHP={2400,2400};
        internal const float MountMaxHP=1200, RailgunMaxHP=15000;
        internal readonly float[] MountHP=Enumerable.Repeat(MountMaxHP,10).ToArray();
        internal readonly UnitPart[] TurretParts=new UnitPart[10];
        internal float RailgunHP {get;private set;}
        internal float RailgunIntegrity01 {get{return RailgunHP/RailgunMaxHP;}}
        internal bool RailgunDestroyed {get{return RailgunHP<=0;}}
        internal bool StowedRepairing;
        internal float RailSeconds, RadarSeconds;
        internal const float RebuildTime=600;
        internal static float Service(float hp,float max,float dt,ref float seconds)
        {
            if(hp>0) {seconds=0;return Restore(hp,max,dt);}
            seconds+=dt;
            if(seconds<RebuildTime) return 0;
            seconds=0;
            return max;
        }
        internal string Progress(bool zh)
        {
            if(!StowedRepairing) return "";
            return Estimate(zh?"电磁炮":"Rail",RailgunIntegrity01,RailSeconds,zh)+
                Estimate(zh?"火控雷达":"FCR",Parts["sail_fcr"].hitPoints/initial["sail_fcr"],RadarSeconds,zh);
        }
        internal static string Estimate(string label,float hp,float seconds,bool zh)
        {
            if(hp>=1) return "";
            float done=hp>0?hp:seconds/RebuildTime;
            string task=hp>0?(zh?"修复":"repair"):(zh?"重建":"rebuild");
            return label+" "+task+" "+done.ToString("P0")+" "+Math.Ceiling((1-done)*(hp>0?40:RebuildTime))+"s   ";
        }
        UnitPart lance;
        internal float Health=1;
        internal static ArmorProperties Armor(bool turret)
        {
            return new ArmorProperties{pierceArmor=turret?32:100,blastArmor=turret?70:130,fireArmor=turret?50:90};
        }
        internal static float Net(ArmorProperties armor,float pierce,float blast,float fraction,float fire,float impact)
        {
            float cover=Math.Max(0,Math.Min(1,fraction));
            float scale=pierce>0 || impact>0 || cover>=.99f?1:.06f;
            return Math.Max(0,pierce-armor.pierceArmor)+Math.Max(0,impact)+scale*(
                Math.Max(0,blast*cover-armor.blastArmor)+Math.Max(0,fire-armor.fireArmor));
        }
        internal static float Restore(float hp,float max,float dt)
        {
            return hp<=0?0:Math.Min(max,hp+max*.025f*dt);
        }
        internal static bool CanRestore(bool dead,bool deployed,bool fortress,float assembly)
        {
            return !dead && !deployed && !fortress && assembly<=1;
        }
        internal void SetMount(int i,float hp)
        {
            if(MountHP[i]<=0 || MountHP[i]==hp) return;
            TurretParts[i].hitPoints=MountHP[i]=Mathf.Clamp(hp,0,MountMaxHP);
            if(MountHP[i]<=0 && boss.PD!=null) boss.PD.Disable(i);
        }
        internal void SetRail(float hp,bool restored=false)
        {
            if((RailgunDestroyed && !restored) || RailgunHP==hp) return;
            lance.hitPoints=RailgunHP=Mathf.Clamp(hp,0,RailgunMaxHP);
            if(!RailgunDestroyed) return;
            StowedRepairing=false;
            boss.Rail.Blackout();
            boss.Rail.Frame=boss.Rail.Heat=0;
            boss.Rail.Elevation=-4;
        }
        void RestoreStowed(float dt)
        {
            StowedRepairing=false;
            if(!CanRestore(boss.Dead,boss.Deploy>1,boss.Fortress,boss.Assembly)) return;
            float before=RailgunHP;
            SetRail(Service(before,RailgunMaxHP,dt,ref RailSeconds),true);
            StowedRepairing=RailgunHP>before || RailSeconds>0;
            foreach(var key in repairable)
            {
                var p=Parts[key];before=p.hitPoints;
                p.hitPoints=key=="sail_fcr"?Service(before,initial[key],dt,ref RadarSeconds):Restore(before,initial[key],dt);
                StowedRepairing|=RadarSeconds>0;
                StowedRepairing|=p.hitPoints>before;
            }
            for(int i=0;i<10;i++)
            {
                before=MountHP[i];SetMount(i,Restore(before,MountMaxHP,dt));
                StowedRepairing|=MountHP[i]>before;
            }
        }
        static readonly string[] repairable={"railgun_cooling","sail_fcr"};
        internal bool Cooked;
        internal Radar Search, Director;
        internal bool Emitting;
        internal static float Radius(bool intact) {return intact?50000:20000;}
        internal float Reach {get{return Radius(Alive("sail_aesa"));}}
        internal bool Alive(string zone) {return Parts[zone].hitPoints>0;}
        // R13-M9.6. Both outer leaves and both independent blast doors must clear.
        internal static bool Open(float left,float right,float lRatio,float rRatio)
        {
            return Math.Min(Math.Abs(left),Math.Abs(right))>=60 && Math.Min(lRatio,rRatio)>=.45f;
        }
        internal static float AngleY(float y,float w)
        {
            return (float)(2*Math.Atan2(Math.Abs(y),Math.Abs(w))*180/Math.PI);
        }
        float Opening(string name)
        {
            Transform leaf;
            var rig=boss.Rig;
            if(rig.Nodes.TryGetValue(name,out leaf) && leaf)
            {
                var q=leaf.localRotation;
                return AngleY(q.y,q.w);
            }
            // Recover the authored, non-linear angle only when the live transform is absent.
            var v=rig.Clips[3].First(c=>c.Name==name && c.Path=="rotation").At(boss.Assembly);
            return AngleY(v.y,v.w);
        }
        internal static float Ratio(float x) {return (Math.Abs(x)-.8f)/1.75f;}
        internal bool Exposed
        {
            get
            {
                var a=boss.Rig;
                return Open(Opening("DEF_SpineDoor_L_Out"),Opening("DEF_SpineDoor_R_Out"),
                    Ratio(a["DEF_Mag_BlastDoor_L"].localPosition.x),Ratio(a["DEF_Mag_BlastDoor_R"].localPosition.x));
            }
        }
        internal static string Priority(bool lower,bool emitting,bool upper)
        {
            return lower ? (emitting?"sail_aesa":null) : upper?"sail_fcr":null;
        }
        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Turret),"FixedUpdate"),transpiler:new HarmonyMethod(typeof(K99BPointDefence),"FilterSight"));
            h.Patch(AccessTools.Method(typeof(Missile),"PenetrateObject"),prefix:new HarmonyMethod(typeof(K99BDamageSystem),"Penetration"));
            h.Patch(AccessTools.Method(typeof(UnitPart),"TakeDamage"),prefix:new HarmonyMethod(typeof(K99BDamageSystem),"Hit"));
            h.Patch(AccessTools.Method(typeof(Radar),"CanSeeRadarReturn"),postfix:new HarmonyMethod(typeof(K99BDamageSystem),"RadarClutter"));
            foreach(var t in new[]{typeof(ARHSeeker),typeof(SARHSeeker)})
                h.Patch(AccessTools.Method(t,t==typeof(ARHSeeker)?"GetRadarReturn":"GetTrackingStrength"),
                    postfix:new HarmonyMethod(typeof(K99BDamageSystem),"SeekerClutter"));
            foreach(var name in new[]{"TrackCurrentTarget","EvaluateRadarSources"})
                h.Patch(AccessTools.Method(typeof(ARMSeeker),name),postfix:new HarmonyMethod(typeof(K99BDamageSystem),"SelectRadar"));
        }
        internal const float JamRadius=14000;
        internal static bool Clutter(bool active,bool enemy,float distanceSquared)
        {
            return active && enemy && distanceSquared<=JamRadius*JamRadius;
        }
        internal static bool Noisy(Unit receiver,K99BBossController b)
        {
            if(!receiver || !b || !b.Boat.Ship.NetworkHQ) return false;
            var faction=receiver.NetworkHQ;
            var missile=receiver as Missile;
            if(!faction && missile && missile.owner) faction=missile.owner.NetworkHQ;
            if(!faction) return false;
            return Clutter(b.CoolingJamActive,faction!=b.Boat.Ship.NetworkHQ,
                (receiver.transform.position-b.Model.position).sqrMagnitude) &&
                (((int)(Time.time*4)+receiver.GetInstanceID()) & 3)==0;
        }
        internal static bool RadarNoise(Unit receiver)
        {
            foreach(var source in K99BBossController.Venting) if(Noisy(receiver,source)) return true;
            return false;
        }
        static void RadarClutter(Radar __instance,ref bool __result)
        {
            if(__result && K99BBossController.Venting.Count>0 && RadarNoise(__instance.GetAttachedUnit())) __result=false;
        }
        static void SeekerClutter(Missile ___missile,Unit ___targetUnit,ref float __result)
        {
            var p=SubmarineRegistry.PlatformOf(___targetUnit as Ship);
            if(p && p.Fortress && Noisy(___missile,p.Fortress)) __result=0;
        }
        internal static void SelectRadar(ref Radar __result)
        {
            if(!__result || !__result.GetAttachedUnit()) return;
            var host=__result.GetAttachedUnit().GetComponent<K99BBossController>();
            if(!host || host.Damage==null) return;
            var d=host.Damage;
            string id=Priority(d.Alive("sail_aesa"),d.Emitting,d.Director && d.Director.activated && d.Alive("sail_fcr"));
            __result=id==null?null:id=="sail_aesa"?d.Search:d.Director;
        }
        // ArmorPenetrate distributes fragments over overlapping boxes. Account for
        // the direct structural load once at the armed missile contact, even on a breached section.
        internal static float DirectLoss(float yield,float pierce,float armor)
        {
            return pierce<=armor?0:Math.Min(.32f,Math.Max(0,yield)/3000f);
        }
        static void Penetration(Missile __instance,IDamageable __0,Vector3 __1,float ___pierceDamage)
        {
            if(__0==null || !__instance.IsServer || !__instance.IsArmed()) return;
            var ship=__0.GetUnit() as Ship;
            if(!ship || !ship.IsServer) return;
            var b=ship.GetComponent<K99BBossController>();
            if(!b || b.Damage==null || b.Dead || DepthProtection.Shielded(b.Boat)) return;
            var d=b.Damage;
            float loss=DirectLoss(__instance.GetYield(),___pierceDamage,__0.GetArmorProperties().pierceArmor);
            if(loss<=0) return;
            var z=b.Model.InverseTransformPoint(__1).z;
            var section=z>65?FloodCompartmentId.Bow:z< -65?FloodCompartmentId.Stern:FloodCompartmentId.Midships;
            if(b.Boat.Flooding!=null) b.Boat.Flooding.InflictBreach(section,loss*.7f,loss*.25f);
            d.ApplyShock(loss,section);
        }
        static bool Hit(UnitPart __instance,float pierceDamage,float blastDamage,float amountAffected,float fireDamage,float impactDamage,PersistentID dealerID)
        {
            if(!__instance || !__instance.parentUnit || !(__instance.parentUnit is Ship)) return true;
            var b=__instance.parentUnit.GetComponent<K99BBossController>();
            if(!b || b.Damage==null) return true;
            UnitPart part;
            var d=b.Damage;
            int index=Array.IndexOf(d.TurretParts,__instance);
            if(index<0 && __instance!=d.lance && (!d.Parts.TryGetValue(__instance.name,out part) || __instance!=part)) return true;
            if(!b.Dead && b.Boat.Ship.IsServer)
            {
                float total=Net(__instance.GetArmorProperties(),pierceDamage,blastDamage,amountAffected,fireDamage,impactDamage);
                if(index>=0) d.SetMount(index,d.MountHP[index]-total);
                else if(__instance==d.lance) d.SetRail(d.RailgunHP-total);
                else d.Apply(__instance.name,total,dealerID);
            }
            return false;
        }
        internal float Apply(string key,float value,PersistentID attacker,int side=0)
        {
            if(boss.Dead || !boss.Boat.Ship.IsServer || !(value>0) || float.IsInfinity(value)) return 0;
            if(key=="WP_Autoloader")
            {
                if((Exposed || boss.Assembly>=240) && !RailgunDestroyed)
                {
                    float loss=Math.Min(value,RailgunHP);
                    SetRail(RailgunHP-loss);
                    return loss;
                }
                key="spine";value*=.05f;
            }
            // The fixed spine boxes include the entire keel. Only the raised deck is exposed.
            if(key=="spine" && boss.Assembly>=270 && !RailgunDestroyed) SetRail(RailgunHP-value*.15f);
            var part=Parts[key];
            if(part.hitPoints<=0) return 0;
            if(key=="drone_catapult")
            {
                value=Mathf.Min(value*.5f,BayHP[side]);
                BayHP[side]-=value;
                bays[side].enabled=BayHP[side]>0;
            }
            value=Mathf.Min(value,part.hitPoints);
            part.hitPoints-=value;
            Health=Mathf.Max(0,Health-value/initial.Values.Sum());
            if(part.hitPoints==0)
            {
                var compartment=key=="bow"?FloodCompartmentId.Bow:
                    key=="twin_stern"?FloodCompartmentId.Stern:FloodCompartmentId.Midships;
                if(key=="bow" || key=="spine" || key=="twin_stern" || key.StartsWith("ballast"))
                    boss.Boat.Flooding.InflictBreach(compartment,.5f,.15f);
            }
            CheckLoss();
            return value;
        }
        void CheckLoss()
        {
            if(!Alive("bow") && !Alive("spine") && !Alive("twin_stern")) Health=0;
            if(Health<=.0001f && !boss.Boat.Ship.disabled)
            {
                boss.Kill();
                boss.Boat.Ship.Networkdisabled=true;
                boss.Boat.Ship.ReportKilled();
            }
        }

        // A conventional wave is one hull event, independent of the number of
        // colliders or remaining HP on the borrowed Corvette parts.
        internal static float Trauma(float waveHp)
        {
            return Math.Max(0,Math.Min(.24f,waveHp/480f));
        }
        internal static float WaveDamage(SubmarineFlooding flooding,float waveHp,FloodCompartmentId section,float breach,float water)
        {
            if(flooding!=null) flooding.InflictBreach(section,breach*.21f,water*.55f);
            return Trauma(waveHp);
        }
        internal void Shock(float waveHp,FloodCompartmentId section,float breach,float water)
        {
            if(boss.Dead || !boss.Boat.Ship.IsServer) return;
            ApplyShock(WaveDamage(boss.Boat.Flooding,waveHp,section,breach,water),section);
        }

        // A game nuclear shock already specifies the normalized hull loss.
        // Conventional depth charges retain their independent Trauma cap.
        internal void Shock(Content.UnderwaterNuclearCoupling hit,FloodCompartmentId section)
        {
            if(boss.Dead || !boss.Boat.Ship.IsServer) return;
            if(boss.Boat.Flooding!=null) boss.Boat.Flooding.InflictBreach(section,hit.Breach,hit.Water);
            ApplyShock(hit.Loss,section);
        }

        private void ApplyShock(float loss,FloodCompartmentId section)
        {
            Health=Mathf.Max(0,Health-loss);
            var key=section==FloodCompartmentId.Bow?"bow":section==FloodCompartmentId.Stern?"twin_stern":"spine";
            var part=Parts[key];
            part.hitPoints=Mathf.Max(0,part.hitPoints-loss*initial[key]);
            boss.Screen.Hunted();
            CheckLoss();
        }
        internal void Repair(float dt)
        {
            var p=boss.Boat;
            RestoreStowed(dt);
            if(!p.EmergencyBlow || !p.Surfaced || boss.Dead || p.Flooding==null) return;
            foreach(var c in p.Flooding.Compartments)
            {
                c.Water=Mathf.Max(0,c.Water-.025f*dt);
                c.Breach=Mathf.Max(0,c.Breach-.018f*dt);
            }
            Health=Mathf.MoveTowards(Health,Mathf.Max(.9f,Health),.005f*dt);
            foreach(var key in structure)
            {
                var part=Parts[key];
                if(part.hitPoints>0) part.hitPoints=Mathf.Min(initial[key],part.hitPoints+initial[key]*.005f*dt);
            }
        }
        static readonly string[] structure={"bow","spine","twin_stern"};

        UnitPart CreatePart(string name,int layer,Transform parent,float hp,bool turret)
        {
            var go=new GameObject(name){layer=layer};
            go.SetActive(false);go.transform.SetParent(parent,false);
            var p=go.AddComponent<UnitPart>();
            p.parentUnit=boss.Boat.Ship;p.mass=100;
            AccessTools.Field(typeof(UnitPart),"armorProperties").SetValue(p,Armor(turret));
            AccessTools.Field(typeof(UnitPart),"damageMaterial").SetValue(p,new DamageMaterial {renderers=new List<Renderer>(),indices=new byte[0]});
            go.SetActive(true);p.hitPoints=hp;
            return p;
        }
        internal UnitPart BindMount(K99BMount slot)
        {
            var part=CreatePart("PD_Armor_"+slot.Index,lance.gameObject.layer,slot.transform,MountMaxHP,true);
            var box=part.gameObject.AddComponent<BoxCollider>();
            box.size=new Vector3(3,4,3);box.center=Vector3.up*1.5f;
            return TurretParts[slot.Index]=part;
        }
        BoxCollider Box(string key,Vector3 p,Vector3 size)
        {
            var box=Parts[key].gameObject.AddComponent<BoxCollider>();
            box.center=p; box.size=size;
            return box;
        }
        internal K99BDamageSystem(K99BBossController b,int layer)
        {
            boss=b;RailgunHP=RailgunMaxHP;
            var ship=b.Boat.Ship;
            foreach(var zone in b.Rig.Manifest.Zones.Values.Distinct())
            {
                float hp=zone=="sail_aesa"?1800:zone=="drone_catapult"?4800:zone=="spine"?28000:
                    zone=="bow" || zone=="twin_stern"?14000:zone=="sail_fcr"?5500:zone=="sail"?14500:3200;
                initial.Add(zone,hp);
                Parts.Add(zone,CreatePart(zone,layer,b.Model,hp,false));
            }
            Box("bow",new Vector3(0,-4,104),new Vector3(23,18,36));
            Box("spine",new Vector3(0,-6,0),new Vector3(39,17,173));
            Box("spine",new Vector3(0,4,9),new Vector3(12,3.6f,108));
            Box("twin_stern",new Vector3(0,-4,-104),new Vector3(26,16,36));
            Box("sail",Vector3.zero,new Vector3(7,8,24));
            Box("sail_fcr",Vector3.zero,new Vector3(3,3.2f,3));
            Box("WP_Autoloader",new Vector3(0,-1,-33.75f),new Vector3(4,14,12));
            for(int i=0;i<4;i++) faces[i]=Box("sail_aesa",Vector3.zero,i<2?new Vector3(6,3,1):new Vector3(1,3,20));
            for(int i=0;i<2;i++)
            {
                float x=i==0?-1:1;
                string side=i==0?"port":"stbd";
                if(i==0) bays[i]=Box("drone_catapult",new Vector3(x*7.2f,3,81),new Vector3(9.5f,6,30));
                else
                {
                    var go=new GameObject("Starboard bay"){layer=layer};
                    go.transform.SetParent(Parts["drone_catapult"].transform,false);
                    go.transform.localPosition=new Vector3(x*7.2f,3,81);
                    go.AddComponent<K99BStarboardBay>().Damage=this;
                    bays[i]=go.AddComponent<BoxCollider>();
                    bays[i].size=bays[0].size;
                }
                Box("ballast_"+side,new Vector3(x*20.75f,-2,0),new Vector3(2.5f,9,132));
                Box("cm_"+side,new Vector3(x*16,-3,-74),new Vector3(8,9,12));
                Box("railgun_cooling",new Vector3(x*6,4,10),new Vector3(1,4,107));
                Box("torp_waist",new Vector3(x*20,-6,64),new Vector3(4,6,11));
            }
            Box("torp_bow",new Vector3(0,-5,108),new Vector3(29,9,6));
            Box("tow_array",new Vector3(0,-4,-121),new Vector3(5,5,3));
            foreach(var g in b.Rig.Manifest.Cells.GroupBy(c=>c.Hatch))
            {
                var c=g.First();
                var bounds=new Bounds(c.Position,new Vector3(1.6f,1.5f,1.6f));
                foreach(var v in g) bounds.Encapsulate(new Bounds(v.Position,new Vector3(1.6f,1.5f,1.6f)));
                Box(c.Zone,bounds.center,bounds.size);
            }
            lance=CreatePart("RailgunArmor",layer,b.Rig["DEF_Gun_Cradle"],RailgunMaxHP,false);
            lance.transform.localRotation=Quaternion.Euler(90,0,0);
            var breech=lance.gameObject.AddComponent<BoxCollider>();
            breech.center=new Vector3(0,0,-3);breech.size=new Vector3(6,5,16);
            var barrel=lance.gameObject.AddComponent<BoxCollider>();
            barrel.center=new Vector3(0,0,30);barrel.size=new Vector3(3,3,50);
            lance.gameObject.SetActive(false);
            var donor=GameEncyclopedia.Current.ships.Where(d=>d && d.unitPrefab && !d.jsonKey.StartsWith("UT_"))
                .SelectMany(d=>d.unitPrefab.GetComponentsInChildren<Radar>(true)).First();
            Search=MakeRadar(donor,"sail_aesa",ship);
            Director=MakeRadar(donor,"sail_fcr",ship);
            ship.radar=Search;
        }
        Radar MakeRadar(Radar donor,string zone,Ship ship)
        {
            var go=new GameObject("K99B_"+zone);
            go.SetActive(false);
            go.transform.SetParent(boss.Model,false);
            var radar=go.AddComponent<Radar>();
            radar.SetAttachedUnit(ship);
            var rotators=AccessTools.Field(typeof(TargetDetector),"rotators");
            rotators.SetValue(radar,Array.CreateInstance(rotators.FieldType.GetElementType(),0));
            AccessTools.Field(typeof(TargetDetector),"scanner").SetValue(radar,go.transform);
            foreach(string name in new[]{"checkInterval","alertCheckInterval","maxSpeed","magnification"})
            {
                var field=AccessTools.Field(typeof(TargetDetector),name);
                field.SetValue(radar,field.GetValue(donor));
            }
            radar.RadarParameters=donor.RadarParameters;
            AccessTools.Field(typeof(TargetDetector),"part").SetValue(radar,Parts[zone]);
            AccessTools.Field(typeof(Radar),"radarCone").SetValue(radar,zone=="sail_fcr"?15f:180f);
            go.SetActive(true);
            AccessTools.Method(typeof(TargetDetector),"TargetDetector_OnInitialize").Invoke(radar,null);
            radar.activated=false;
            return radar;
        }
        readonly string[] directions={"Fwd","Aft","Port","Stbd"};
        internal void Update(bool active,bool locked)
        {
            var a=boss.Rig;
            bool exposed=boss.Assembly>=240 && !RailgunDestroyed;
            if(lance.gameObject.activeSelf!=exposed) lance.gameObject.SetActive(exposed);
            for(int i=0;i<4;i++) faces[i].center=boss.Model.InverseTransformPoint(a["HP_Sail_AESA_"+directions[i]].position);
            Parts["sail"].transform.position=a["HP_Radar_Sail_AESA"].position-boss.transform.up*4;
            Parts["sail_fcr"].transform.position=a["DEF_FCR_Head_Pitch"].position;
            if(boss.Boat.Ship.IsServer && Alive("ballast_port")!=Alive("ballast_stbd"))
                boss.Boat.Ship.rb.AddRelativeTorque(Vector3.forward*(Alive("ballast_port")?-.025f:.025f),ForceMode.Acceleration);
            Emitting=!boss.Boat.Ship.disabled && boss.CanStayUp && Alive("sail") &&
                (active || boss.Boat.Masts.Raised(MastKind.Radar) || boss.Boat.Surfaced);
            if(Search)
            {
                Search.activated=Emitting;
                Search.RadarParameters.maxRange=Reach;
                Director.RadarParameters.maxRange=K99BRailgun.Range;
                Search.transform.position=a["HP_Radar_Sail_AESA"].position;
                Director.transform.position=a["HP_Radar_Sail_R"].position;
                Director.transform.rotation=a["HP_FCR_Boresight"].rotation;
                Director.activated=active && locked && Alive("sail_fcr") && Alive("sail");
            }
        }
    }
}
