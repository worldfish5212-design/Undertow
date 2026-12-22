using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Boss
{
    internal sealed class K99BMount : MonoBehaviour
    {
        internal K99BBossController Owner;
        internal Turret Head;
        internal Transform Sight;
        internal Transform Elevation;
        internal Renderer[] Renderers,Beams;
        internal ParticleSystem[] DamageSmoke;
        internal bool? Visible;
        internal WeaponStation Station;
        internal Unit Assigned;
        internal int Index;
        internal bool CanFire(Unit target)
        {
            return Owner && Owner.Active && Owner.Damage.MountHP[Index]>0 && Head && Head.enabled &&
                target && target==Assigned && target==Head.GetTarget() && Owner.PD!=null && Owner.PD.Valid(this,target);
        }
        internal static bool Registered(Component c)
        {
            return c && c.GetComponentInParent<K99BMount>(true);
        }
        internal static bool Registered(WeaponStation station)
        {
            return station!=null && station.Weapons!=null && station.Weapons.Count>0 &&
                station.Weapons.All(w=>Registered(w));
        }
    }
    internal sealed class K99BPointDefence
    {
        internal readonly List<Turret> Turrets=new List<Turret>();
        readonly K99BBossController owner;
        readonly List<K99BMount> mounts=new List<K99BMount>();
        bool? deployed;
        float assess;
        static void Bind(object target,string field,object value)
        {
            AccessTools.Field(target.GetType(),field).SetValue(target,value);
        }
        internal K99BPointDefence(K99BBossController b)
        {
            owner=b;
            var ship=b.Boat.Ship;
            var weapons=GameEncyclopedia.Current.ships.Where(d=>d && d.unitPrefab && !d.jsonKey.StartsWith("UT_"))
                .SelectMany(d=>d.unitPrefab.GetComponentsInChildren<Weapon>(true)).Where(w=>w.info && w.GetComponentInParent<Turret>(true)).ToList();
            var ew=Resources.FindObjectsOfTypeAll<Laser>().First(w=>w.info && w.info.name=="Laser_EW1");
            for(int i=0;i<10;i++)
            {
                string mount=i<4?"Sock_CIWS_"+(i+1):i<8?"Sock_Laser_"+(i-3):RamMount(i-7);
                string key=i<4?"Gun20mm_CIWS":i<8?"Laser_APS2":"AAM3_info";
                var donor=weapons.First(w=>w.info.name==key);
                var pivot=new GameObject(i>=8?"RAM_"+(i-7):"K99B_"+mount);
                pivot.SetActive(false);
                var slot=pivot.AddComponent<K99BMount>();
                slot.Owner=b;slot.Index=i;mounts.Add(slot);
                pivot.transform.SetParent(b.Rig[mount],false);
                pivot.transform.rotation=b.transform.rotation;
                var t=UnityEngine.Object.Instantiate(donor.GetComponentInParent<Turret>(true),pivot.transform);
                t.transform.localPosition=Vector3.zero;
                t.transform.localRotation=Quaternion.identity;
                // The stock RAM pivot lies inside the rotating base, above its foot.
                // Keep the socket anchor fixed and seat the lowest base vertex on it.
                if(i>=8)
                {
                    // Unscaled launcher sweeps 2.975 m at hatch height. The two open
                    // hatch hinges are 2.42 m from the axis, with a 1.45 m flange.
                    t.transform.localScale*=.76f;
                    var baseMesh=t.GetComponent<MeshFilter>().sharedMesh;
                    float bottom=baseMesh.vertices.Min(v=>pivot.transform.InverseTransformPoint(t.transform.TransformPoint(v)).y);
                    t.transform.localPosition=Vector3.down*bottom;
                }
                foreach(var c in t.GetComponentsInChildren<Collider>(true)) c.enabled=false;
                var part=b.Damage.BindMount(slot);
                Bind(t,"attachedUnit",ship);
                Bind(t,"criticalParts",new[]{part});
                // A post-initialization controller per station. Use the native aiming and firing
                // path, with only one writer (our server feeder) for target assignment.
                var control=pivot.AddComponent<FireControl>();
                Bind(control,"attachedUnit",ship);
                var field=AccessTools.Field(typeof(FireControl),"deployables");
                field.SetValue(control,Array.CreateInstance(field.FieldType.GetElementType(),0));
                Bind(t,"fireControl",control);
                Bind(t,"targetAcquisitionMode",Enum.Parse(AccessTools.Field(typeof(Turret),"targetAcquisitionMode").FieldType,"fireControl"));
                Bind(t,"traverseRange",360f);
                if(AccessTools.Field(typeof(Turret),"aimSolver").GetValue(t)==null) Bind(t,"aimSolver",new AimSolver());
                Bind(t,"firingCones",new FiringCone[0]);
                Bind(t,"minElevation",-10f);Bind(t,"maxElevation",89f);
                Bind(t,"firesWithoutAiming",false);
                Bind(t,"stowed",false);Bind(t,"manual",false);
                Bind(t,"potentialTargets",new List<Unit>());
                Bind(t,"targetDetectors",new List<TargetDetector>());
                foreach(var p in t.GetComponentsInChildren<UnitPart>(true)) p.parentUnit=ship;
                foreach(var detector in t.GetComponentsInChildren<TargetDetector>(true))
                {
                    detector.SetAttachedUnit(ship);
                    Bind(detector,"part",part);
                }
                var station=t.GetWeaponStations().First(s=>s.Weapons.Any(w=>w && w.info && w.info.name==key));
                station.Weapons.RemoveAll(w=>!w || !w.info || w.info.name!=key);
                if(i==6 || i==7)
                {
                    var old=station.Weapons[0];
                    var laser=UnityEngine.Object.Instantiate(ew,old.transform);
                    laser.transform.localPosition=Vector3.zero;
                    laser.transform.localRotation=Quaternion.identity;
                    old.enabled=false;
                    station.Weapons[0]=laser;
                    station.WeaponInfo=laser.info;
                }
                station.Turrets=new List<Turret>();
                Bind(t,"weaponStations",new[]{station});
                foreach(var w in t.GetComponentsInChildren<Weapon>(true)) w.enabled=false;
                foreach(var w in station.Weapons)
                {
                    w.attachedUnit=ship;
                    if(w is Gun) Bind(w,"startLoaded",true);
                    if(w is Laser && w.ammo<1) w.ammo=1;
                    if(w is MissileLauncher) {w.ammo=21; Bind(w,"maxAmmo",21);}
                }
                t.gameObject.SetActive(true);
                pivot.SetActive(true);
                AccessTools.Method(typeof(Turret),"Turret_OnInitialize").Invoke(t,null);
                foreach(var w in station.Weapons)
                {
                    // Ship has no Aircraft power supply. Use the stock naval laser path.
                    if(w is Laser) Bind(w,"vehicularPowerSupply",true);
                    else w.AttachToUnit(ship);
                    w.SetWeaponStation(station);
                }
                if(station.Number>=ship.weaponStations.Count || ship.weaponStations[station.Number]!=station)
                    throw new InvalidOperationException("Missing station "+mount);
                station.AssessAmmo();
                station.AccountAmmo();
                control.RegisterTurret(t);
                slot.Head=t;slot.Station=station;
                slot.Sight=station.Weapons[0].transform;
                slot.Elevation=(Transform)AccessTools.Field(typeof(Turret),"elevationTransform").GetValue(t);
                slot.Renderers=t.GetComponentsInChildren<Renderer>(true);
                // Include the disabled APS donor underneath each EW replacement.
                slot.Beams=t.GetComponentsInChildren<Laser>(true)
                    .Select(l=>(Renderer)AccessTools.Field(typeof(Laser),"beamRenderer").GetValue(l)).Where(r=>r).ToArray();
                Turrets.Add(t);
            }
            // The entire ten-head proxy is one skin. Switch it off only after all stations bind.
            b.Rig["SK_K99B_PD_TurretProxy"].GetComponent<SkinnedMeshRenderer>().enabled=false;
            Enable(false);
        }
        internal static string RamMount(int side) { return "Sock_RAM_"+side; }

        static void Reset(K99BMount slot)
        {
            var t=slot.Head;
            var station=slot.Station;
            slot.Assigned=null;
            Bind(t,"target",null);
            Bind(t,"timeOnTarget",0f);
            Bind(t,"onTarget",false);
            Bind(t,"lastTargetAssessment",0f);
            Bind(t,"potentialTargets",new List<Unit>());
            if(slot.Owner.Boat.Ship.IsServer && !slot.Owner.Boat.Ship.disabled)
                slot.Owner.Boat.Ship.SetFiringState(station.Number,false);
            station.SalvoInProgress=station.WeaponActive=false;
            foreach(var w in station.Weapons)
            {
                w.SetTarget(null);
                if(w is Gun)
                {
                    // Gun.FixedUpdate treats 0 and 1 as a trigger pull, even on a fresh clone.
                    Bind(w,"queuedBullets",0f); Bind(w,"ticksSinceTriggerPull",ReleasedTicks);
                }
                if(w is Laser)
                {
                    Bind(w,"fireCommanded",false);Bind(w,"fireTime",0f);
                    var beam=AccessTools.Field(typeof(Laser),"beamRenderer").GetValue(w) as Renderer;
                    if(beam) beam.enabled=false;
                }
                w.enabled=false;
            }
            t.enabled=false;
        }
        internal const int ReleasedTicks=3;
        // Rev 15 Clip 2 numbers port first, then starboard. Our list is grouped
        // by type (CIWS, laser, RAM), with alternating port/starboard mounts.
        static readonly int[] Hatch={1,6,5,10,2,7,4,9,3,8};
        internal static bool PodVisible(int index,float deployFrame,bool alive)
        {
            // RAM reaches 6.132 m against a 5.8 m deck. At +8 the leaves
            // have swung 17.5 degrees and clear its upper housing.
            return alive && deployFrame>Hatch[index]+(index>=8?8f:0f);
        }
        static void Centre(K99BMount m,float frame)
        {
            // Stock AimTurret writes local Y and X from these two accumulators.
            // Keep them in step so reacquisition cannot restore the last pose.
            var yaw=m.Head.transform;
            var pitch=m.Elevation;
            float y=Mathf.DeltaAngle(0,yaw.localEulerAngles.y);
            float x=Mathf.DeltaAngle(0,pitch.localEulerAngles.x);
            if(y==0 && x==0) return;
            // Even an emergency stow must finish centring before entering the well.
            float limit=Mathf.Max(0,frame-140)*9;
            float step=240*Time.fixedDeltaTime;
            y=Mathf.Clamp(Mathf.MoveTowards(y,0,step),-limit,limit);
            x=Mathf.Clamp(Mathf.MoveTowards(x,0,step),-limit,limit);
            yaw.localRotation=Quaternion.Euler(0,y,0);
            pitch.localRotation=Quaternion.Euler(x,0,0);
            Bind(m.Head,"traverseAngle",y);
            Bind(m.Head,"elevationAngle",x);
        }
        internal void SyncVisibility(float deployFrame,bool alive)
        {
            foreach(var m in mounts)
            {
                if(deployed!=true)
                {
                    foreach(var beam in m.Beams) if(beam && beam.enabled) beam.enabled=false;
                    Centre(m,deployFrame);
                }
                bool visible=PodVisible(m.Index,deployFrame,alive);
                if(m.DamageSmoke!=null)
                foreach(var ps in m.DamageSmoke)
                {
                    if(!ps) continue;
                    bool dry=visible && deployed==true && m.transform.position.y>Datum.LocalSeaY;
                    if(!dry && (ps.isPlaying || ps.particleCount>0)) ps.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                    else if(dry && !ps.isPlaying && ps.main.loop) ps.Play(false);
                }
                if(m.Visible==visible) continue;
                foreach(var r in m.Renderers) if(r) r.forceRenderingOff=!visible;
                m.Visible=visible;
            }
        }
        internal void Disable(int i)
        {
            var m=mounts[i];
            Reset(m);
            // The proxy is the sole damage receiver. Run stock visual damage on the
            // cloned part locally on each peer without a second network damage event.
            var part=m.Head.GetComponentInChildren<UnitPart>(true);
            if(!part) return;
            var before=part.GetComponentsInChildren<ParticleSystem>(true);
            part.ApplyDamage(part.hitPoints+1,0,0,0);
            m.DamageSmoke=part.GetComponentsInChildren<ParticleSystem>(true).Except(before).ToArray();
        }
        internal void Enable(bool active)
        {
            if(deployed==active) return;
            deployed=active;
            assess=0;
            foreach(var m in mounts)
            {
                Reset(m);
                m.Station.LastFiredTime=Time.timeSinceLevelLoad;
            }
        }
        internal enum Kind { None, Aircraft, Missile, Bomb, Shell }
        internal static Kind Classify(Unit u)
        {
            if(u is Aircraft) return Kind.Aircraft;
            var missile=u as Missile;
            if(!missile) return Kind.None;
            if(missile.GetComponent<InertialSeekerShell>() || missile.GetComponent<OpticalSeekerShell>()) return Kind.Shell;
            var info=missile.GetWeaponInfo();
            if(info && (info.bomb || info.glideBomb)) return Kind.Bomb;
            return Kind.Missile;
        }
        internal static bool Eligible(int index,Kind kind,bool hostile,bool inbound,float distance,bool visible)
        {
            if(index<0 || index>=10 || !hostile || !visible || kind==Kind.None || distance<=0 || (kind!=Kind.Aircraft && !inbound)) return false;
            if(index>=8) return (kind==Kind.Aircraft || kind==Kind.Missile) && distance>=500 && distance<=10000;
            return distance<=Range(index);
        }
        internal static bool Incoming(Vector3 offset,Vector3 velocity)
        {
            float closing=-Vector3.Dot(offset,velocity);
            return closing>0 && (offset+velocity*(closing/velocity.sqrMagnitude)).sqrMagnitude<=1500f*1500f;
        }
        internal static Vector3 Velocity(Unit u)
        {
            var body=Stores.TorpedoEntity.Of(u);
            return body?body.EstimatedVelocity:u.rb?u.rb.linearVelocity:Vector3.zero;
        }
        internal bool Inbound(Unit u)
        {
            var missile=u as Missile;
            if(!missile) return false;
            var body=Stores.TorpedoEntity.Of(u);
            if(body && body.Run && K99BBossAI.Ballistic(body.ModelKey))
                return Vector3.Distance(body.Run.CurrentAimpoint.ToLocalPosition(),owner.transform.position)<=1500;
            Unit target;
            return (missile.targetID.TryGetUnit(out target) && target==owner.Boat.Ship) ||
                Incoming(u.transform.position-owner.transform.position,Velocity(u)-owner.Boat.Ship.rb.linearVelocity);
        }
        internal static float Range(int index) {return index<4?4000:index<8?8000:10000;}
        static readonly RaycastHit[] hits=new RaycastHit[64];
        static bool Obstructed(K99BMount m,Vector3 from,Vector3 to,int mask,out RaycastHit hit)
        {
            Vector3 delta=to-from;
            hit=default(RaycastHit);
            int count=Physics.RaycastNonAlloc(from,delta.normalized,hits,delta.magnitude,mask,QueryTriggerInteraction.Ignore);
            float nearest=float.PositiveInfinity;
            for(int i=0;i<count;i++)
            {
                var c=hits[i].collider;
                var mount=c.GetComponentInParent<K99BMount>();
                if(mount && mount.Owner==m.Owner) continue;
                if(hits[i].distance<nearest) {nearest=hits[i].distance;hit=hits[i];}
            }
            return count==hits.Length || nearest<float.PositiveInfinity;
        }
        static bool Visible(K99BMount m,Unit u)
        {
            RaycastHit hit;
            return !Obstructed(m,m.Sight.position,u.transform.position,Physics.DefaultRaycastLayers,out hit) ||
                hit.collider && hit.collider.GetComponentInParent<Unit>()==u;
        }
        // Stock FixedUpdate casts a second ray along the current bore after the aim solver.
        static bool BoreCast(Vector3 from,Vector3 to,out RaycastHit hit,int mask,Turret head)
        {
            var m=head.GetComponentInParent<K99BMount>();
            return m?Obstructed(m,from,to,mask,out hit):Physics.Linecast(from,to,out hit,mask);
        }
        internal static IEnumerable<CodeInstruction> FilterSight(IEnumerable<CodeInstruction> instructions)
        {
            var cast=AccessTools.Method(typeof(Physics),"Linecast",new[]{typeof(Vector3),typeof(Vector3),typeof(RaycastHit).MakeByRefType(),typeof(int)});
            foreach(var instruction in instructions)
            {
                if(instruction.Calls(cast))
                {
                    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0);
                    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call,AccessTools.Method(typeof(K99BPointDefence),"BoreCast"));
                }
                else yield return instruction;
            }
        }
        internal bool Valid(K99BMount m,Unit u)
        {
            if(owner.Damage.MountHP[m.Index]<=0 || !owner.AI.Known(u) || m.Station.Ammo<=0 || (u is Aircraft && ((Aircraft)u).IsLanded())) return false;
            var kind=Classify(u);
            // Preserve conventional bomb/shell restrictions on the two RAM stations.
            if(m.Index>=8 && (kind==Kind.Bomb || kind==Kind.Shell) && K99BBossAI.NuclearYield((Missile)u)>0)
                kind=Kind.Missile;
            var at=m.Sight.position;
            float d=Vector3.Distance(u.transform.position,at);
            return Eligible(m.Index,kind,true,Inbound(u),d,true) && Visible(m,u);
        }
        internal void Assign(int i,Unit u)
        {
            var m=mounts[i];
            if(owner.Damage.MountHP[i]<=0) u=null;
            if(!u && ReferenceEquals(m.Assigned,null) && !m.Head.GetTarget() && !m.Head.enabled) return;
            if(u && m.Assigned==u && m.Head.GetTarget()==u && m.Head.enabled) return;
            Reset(m);
            if(!u || deployed!=true) return;
            m.Assigned=u;
            // SetTargetFromController always addresses station 0 in this game build.
            m.Head.SetTarget(u.persistentID,m.Station.Number);
            if(m.Head.GetTarget()!=u) {Reset(m);return;}
            Bind(m.Head,"maxRange",Range(i));
            m.Head.enabled=true;
            foreach(var w in m.Station.Weapons)
            {
                w.SetTarget(u);
                w.enabled=true;
                if(w is Laser && !(AccessTools.Field(typeof(Laser),"currentTargetTransform").GetValue(w) as Transform))
                    Bind(w,"currentTargetTransform",u.transform);
            }
        }
        internal Unit Target(int i) {return mounts[i].Assigned;}
        internal int Capacity {get{return deployed==true?mounts.Count(x=>owner.Damage.MountHP[x.Index]>0 && x.Head && x.Station.Ammo>0):0;}}
        readonly HashSet<Unit> nuclear=new HashSet<Unit>();
        internal void Feed()
        {
            if(deployed!=true || Time.time<assess) return;
            assess=Time.time+.08f;
            nuclear.Clear();
            foreach(var u in owner.AI.Tracks)
                if(u && !u.disabled && u is Missile && Inbound(u) && K99BBossAI.NuclearYield((Missile)u)>0) nuclear.Add(u);
            foreach(var m in mounts)
            {
                if(owner.Damage.MountHP[m.Index]<=0) continue;
                Unit best=null;float score=float.MaxValue;
                foreach(var u in owner.AI.Tracks)
                {
                    if(!u || (!(u is Aircraft) && !(u is Missile))) continue;
                    float cost=(u.transform.position-m.Sight.position).magnitude+(u is Aircraft?50000:0);
                    // Outweigh even nine existing assignments plus the entire engagement range.
                    if(nuclear.Contains(u)) cost-=40000;
                    if(u==m.Assigned) cost-=200;
                    for(int j=0;j<m.Index;j++) if(mounts[j].Assigned==u) cost+=3000;
                    if(cost<score && Valid(m,u)) {score=cost;best=u;}
                }
                Assign(m.Index,best);
            }
        }
    }
}
