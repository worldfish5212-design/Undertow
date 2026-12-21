using System;
using System.Linq;
using UnityEngine;
using Undertow.Content;

namespace Undertow.Boss
{
    internal enum Round : byte { FLAK, NUC, AP }

    internal sealed class K99BRailgun
    {
        internal const float Range=200000, Yield=50;
        internal const int Load=20, APReserve=20, APCapacity=Load+APReserve;
        internal const float Rest=-2;
        internal const float ReturnRate=11.25f;
        internal enum Motion { Resting, Tracking, Charging, Recoil, Depressing, Loading }
        internal Motion Phase {get{return State(Frame,Locked,Charging);}}
        internal static Motion State(float frame,bool locked,bool charging)
        {
            if(frame<=0) return charging?Motion.Charging:locked?Motion.Tracking:Motion.Resting;
            return frame<70?Motion.Recoil:frame==70?Motion.Depressing:Motion.Loading;
        }
        internal static float DeployPitch(float frame)
        {
            float u=Math.Max(0,Math.Min(1,(frame-238)/32));
            return Rest*u*u*(3-2*u);
        }
        internal static float Slew(float current,float goal,float dt)
        {
            goal=Math.Max(Rest,Math.Min(52,goal));
            return goal>current?Math.Min(goal,current+10*dt):Math.Max(goal,current-ReturnRate*dt);
        }
        internal static float CycleStep(float frame,ref float pitch,bool raised,float dt,bool emergency)
        {
            switch(State(frame,false,false))
            {
                case Motion.Recoil: return Math.Min(70,frame+dt*(69/1.8f));
                case Motion.Depressing:
                    pitch=Slew(pitch,Rest,dt);
                    return raised && pitch==Rest?NextFrame(70,dt):70;
                case Motion.Loading:
                    return raised && Math.Abs(pitch-Rest)<=.1f?
                        (emergency?frame+dt*150:NextFrame(frame,dt)):frame;
                default: return 0;
            }
        }
        internal float RemoteElevation=Rest;
        internal void Interpolate(float dt)
        {
            Elevation=Slew(Elevation,RemoteElevation,dt);
        }
        internal int Nuclear=Load, FlakRounds=Load, AP=APCapacity;
        internal Round Ammo;
        internal bool Flak {get{return Ammo==Round.FLAK;}}
        internal const float ChargeTime=8;
        internal const float TrackGraceSeconds=6;
        float lastSeenTime=float.NegativeInfinity,nextReport;
        internal float Charge;
        internal bool Charging { get {return Charge>0;} }
        internal static float Advance(float elapsed,float dt,bool ready,bool cancelled)
        {
            if(!ready || cancelled) return 0;
            return elapsed+dt>=ChargeTime-.00005f?ChargeTime:elapsed+dt;
        }
        internal void CancelCharge(bool aborted=true)
        {
            Charge=0;
            if(!ReferenceEquals(bore,null)) QuenchBore();
            if(b.Audio!=null) b.Audio.StopCharge(aborted);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void QuenchBore() {if(bore) bore.intensity=0;}
        readonly Light bore;
        internal GlobalPosition Point;
        internal bool FixedPoint;
        internal float AutoRudder,Desired;
        internal bool Driving {get{return FireRequested && Locked && Frame==0 && b.Active;}}
        internal bool Designated {get{return FixedPoint || Target && !Target.disabled || b.Console!=null && b.Console.RemoteLock!=0;}}
        internal static string RangeNotice() {return Undertow.Helm.HelmSettings.Chinese()?"预计落点超出 200 km，已取消发射":"Predicted impact beyond 200 km — fire cancelled";}
        internal bool HasRound {get{return Flak?FlakRounds>0:Ammo==Round.AP?AP>0:Nuclear>0;}}
        internal bool Healthy {get{return !b.Damage.RailgunDestroyed && !b.Damage.Cooked && b.Damage.Alive("spine") &&
            b.Damage.Alive("WP_Autoloader") && b.Damage.Alive("sail_fcr") && b.Damage.Alive("sail");}}
        internal bool FireRequested,Locked,Aligned;
        internal float Yaw,Pitch,Glow,Frame,Heat,Elevation=Rest;
        internal Unit Target;
        internal uint Shots;
        internal float BearingError;
        

        readonly K99BBossController b;
        readonly Light[] vents=new Light[4];
        internal K99BRailgun(K99BBossController owner)
        {
            b=owner;
            bore=b.Rig["HP_Railgun_Muzzle"].gameObject.AddComponent<Light>();
            bore.color=new Color(.32f,.72f,1);bore.range=19;bore.intensity=0;
            string[] side={"Port","Stbd","Fwd","Aft"};
            for(int i=0;i<4;i++)
            {
                var l=b.Rig["HP_Rad_Vent_"+side[i]].gameObject.AddComponent<Light>();
                l.color=new Color(1,.19f,.025f);l.range=16;l.intensity=0;
                vents[i]=l;
            }
        }
        internal static bool ValidRange(float distance) {return distance>0 && distance<=Range;}
        internal static bool CanSubmit(bool healthy,bool ready,bool round,bool flak,bool permission,bool escalated)
        {
            return healthy && ready && round && (flak || (permission && escalated));
        }
        internal static bool CancelForSteering(bool pending,bool manual,float rudder)
        {
            return pending && manual && rudder!=0;
        }
        internal static bool WithinAim(float bearing,float elevationError,bool director)
        {
            return director && Math.Abs(bearing)<=1.5f && Math.Abs(elevationError)<=.2f;
        }
        internal static float Steering(float error,float yawRate)
        {
            return Mathf.Clamp((error-3*yawRate)*.18f,-1,1);
        }
        internal static float ScanPitch(float time) {return 17+5*(float)Math.Sin(time*.6);}
        internal static float ScanYaw(float yaw,float dt) {return (yaw+32*dt)%360;}
        internal void Blackout()
        {
            Select(null);
            foreach(var vent in vents) vent.intensity=0;
        }
        internal void Select(Unit target)
        {
            if(target && b.Damage.RailgunDestroyed) return;
            if(target && target==Target && !FixedPoint) return;
            ClearTarget();
            Target=target;
            if(target)
            {
                Point=target.GlobalPosition();
                if(b.AI.Known(target)) lastSeenTime=Time.time;
                if(Frame==0 && target is Aircraft) Ammo=Round.FLAK;
                else if(Frame==0 && Flak) Ammo=Round.AP;
            }
        }
        internal void SetPoint(GlobalPosition point)
        {
            if(b.Damage.RailgunDestroyed) return;
            Select(null); Point=point; FixedPoint=true;
        }
        internal void ClearTarget()
        {
            CancelCharge();
            lastSeenTime=float.NegativeInfinity;nextReport=0;
            Target=null;FixedPoint=Locked=Aligned=FireRequested=false;
            Glow=AutoRudder=BearingError=0;
            Point=default(GlobalPosition);
            if(b.Console!=null) b.Console.ForgetLock();
        }
        internal static float ChargeStep(float elapsed,float dt,bool requested,bool aligned,bool automatic,float yaw)
        {
            if(!requested) return 0;
            if(elapsed==0 || aligned) return Advance(elapsed,dt,aligned,false);
            // A wave or a reacquired track can briefly spoil alignment. Manual
            // steering and explicit cancellation still clear the request immediately.
            if(!automatic) return elapsed;
            // Hold stored energy through larger excursions. Release still requires precise alignment.
            return Math.Abs(yaw)<=4.5f?Advance(elapsed,dt,true,false):elapsed;
        }
        internal void ManualSteer()
        {
            if(!b.IsPlayerControlled || !FireRequested) return;
            Select(null);
            b.Console.Notify(K99BConsole.SteerNotice);
        }
        internal static bool TargetGone(bool missing,bool unityAlive,bool disabled)
        {return missing || !unityAlive || disabled;}
        internal static bool MaintainTrack(float now,bool observed,bool direct,ref float lastSeen)
        {
            if(observed || direct) lastSeen=now;
            return now>=lastSeen && now-lastSeen<=TrackGraceSeconds;
        }
        internal bool ValidTarget()
        {
            if(FixedPoint)
            {
                var delta=Point.ToLocalPosition()-b.Model.position;
                delta.y=0;
                return ValidRange(delta.magnitude);
            }
            if(TargetGone(ReferenceEquals(Target,null),Target,Target && Target.disabled)) return false;
            var hq=b.Boat.Ship.NetworkHQ;
            if(!hq || !Target.NetworkHQ || Target.NetworkHQ==hq) return false;
            var position=Target.transform.position;
            if(!ValidRange((position-b.Model.position).magnitude)) return false;
            float now=Time.time;
            bool direct=b.Active && Healthy && position.y>=Datum.LocalSeaY-2 &&
                !Platform.StockTargeting.Hidden(Target) &&
                !Physics.Linecast(b.Rig["HP_FCR_Boresight"].position,position,1<<6,QueryTriggerInteraction.Ignore);
            bool known=b.AI.Known(Target);
            if(!MaintainTrack(now,known,direct,ref lastSeenTime)) return false;
            if(direct && now>=nextReport)
            {
                nextReport=now+1;
                hq.RpcUpdateTrackingInfo(Target.persistentID);
            }
            if(known || direct) Point=Target.GlobalPosition();
            return true;
        }
        internal bool Submit()
        {
            if(b.Dead || !CanSubmit(Healthy,Frame==0 && b.CanDeploy,HasRound,Ammo!=Round.NUC,b.NuclearPermission,b.Escalated) ||
               !ValidTarget()) return false;
            b.Fortress=true;
            return FireRequested=true;
        }
        internal void Aim(Vector3 point,float dt)
        {
            var a=b.Rig;
            var yaw=a["DEF_FCR_Turret_Yaw"];
            var pitch=a["DEF_FCR_Head_Pitch"];
            var v=b.Model.InverseTransformDirection(point-yaw.position);
            float desired=v.x*v.x+v.z*v.z<.00001f?Yaw:Mathf.Atan2(v.z,v.x)*Mathf.Rad2Deg;
            Yaw=Mathf.MoveTowardsAngle(Yaw,desired,75*dt);
            v=b.Model.InverseTransformDirection(point-pitch.position);
            Pitch=Mathf.MoveTowards(Pitch,Mathf.Clamp(Mathf.Atan2(v.y,new Vector2(v.x,v.z).magnitude)*Mathf.Rad2Deg,-10,85),60*dt);
            Director();
            var eye=a["HP_FCR_Boresight"];
            Aligned=Vector3.Dot(eye.forward,(point-eye.position).normalized)>.999f;
        }
        void Director()
        {
            b.Rig["DEF_FCR_Turret_Yaw"].localRotation=Quaternion.AngleAxis(-Yaw,Vector3.forward);
            b.Rig["DEF_FCR_Head_Pitch"].localRotation=Quaternion.AngleAxis(b.Damage.Alive("sail_fcr")?-Pitch:25,Vector3.up);
            b.Rig.Light("fcr_lock",b.Damage.Alive("sail_fcr")?Glow:0);
        }
        // Solve against the same fixed-step game arc used by K99BShell. World origin
        // shifts are handled by storing the designation and shell in GlobalPosition.
        internal static Vector3 GameArc(Vector3 delta,Vector3 motion,out float seconds,float speed=K99BShell.Speed)
        {
            seconds=delta.magnitude/speed;
            Vector3 aim=delta;
            for(int i=0;i<8;i++)
            {
                aim=delta+motion*seconds-Vector3.down*(K99BShell.Gravity*.5f*seconds*seconds);
                seconds=aim.magnitude/speed;
            }
            return aim;
        }
        internal void Tick(float dt)
        {
            if(b.Damage.RailgunDestroyed) return;
            if(b.Dead) {Select(null);return;}
            // A destroyed Unity object compares equal to null and can no longer satisfy Designated.
            if((!ReferenceEquals(Target,null) || FixedPoint || FireRequested || Locked || Charging) &&
               (!Healthy || b.Diving || !ValidTarget() || (!b.Fortress && FireRequested))) ClearTarget();
            if(FireRequested && (!HasRound || (Ammo==Round.NUC && (!b.NuclearPermission || !b.Escalated)))) FireRequested=false;
            if(!FireRequested && Charging) CancelCharge();
            bool track=Designated && b.Active && Healthy;
            if(Charging && (!track || b.Assembly<270) && b.IsPlayerControlled) CancelCharge();
            if(track)
            {
                if(!Locked && Target is Aircraft) ((Aircraft)Target).RpcGetRadarWarning(b.Boat.Ship);
                Locked=true;Glow=1;
                Aim(Point.ToLocalPosition(),dt);
            }
            else
            {
                Locked=Aligned=false;Glow=AutoRudder=0;
                bool scan=b.Active && b.Damage.Alive("sail_fcr") && b.Damage.Alive("sail");
                Yaw=scan?ScanYaw(Yaw,dt):Mathf.MoveTowardsAngle(Yaw,0,75*dt);
                Pitch=Mathf.MoveTowards(Pitch,scan?ScanPitch(Time.time):0,60*dt);
            }
            if(Locked && Frame==0)
            {
                var muzzle=b.Rig["HP_Railgun_Muzzle"];
                Vector3 motion=Target && Target.rb?Target.rb.linearVelocity:Vector3.zero;
                float duration;
                if(b.Assembly>=270) b.Rig.Cradle(Elevation);
                var from=b.Assembly>=270?muzzle.position:b.Model.position;
                var aim=GameArc(Point.ToLocalPosition()-from,motion,out duration,K99BShell.Velocity(Ammo));
                var local=b.Model.InverseTransformDirection(aim);
                BearingError=Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg;
                Desired=Mathf.Atan2(local.y,new Vector2(local.x,local.z).magnitude)*Mathf.Rad2Deg;
                AutoRudder=Steering(BearingError,Vector3.Dot(b.transform.up,b.Boat.Ship.rb.angularVelocity)*Mathf.Rad2Deg);
                if(b.Assembly<270) return;
                Elevation=Slew(Elevation,Math.Min(45,Desired),dt);
                bool aligned=Desired<=45 && Desired>=Rest && WithinAim(BearingError,Elevation-Desired,Aligned);
                Charge=ChargeStep(Charge,dt,FireRequested,aligned,!b.IsPlayerControlled,BearingError);
                if(Charge<ChargeTime || !aligned) return;
                if(!FixedPoint && !ValidRange((Point.ToLocalPosition()+motion*duration-b.Model.position).magnitude))
                {
                    FireRequested=false;CancelCharge();
                    if(b.Boat.ManualHelm) b.Console.Notify(RangeNotice());
                    return;
                }
                b.Rig.Cradle(Elevation);
                from=muzzle.position;
                aim=GameArc(Point.ToLocalPosition()-from,motion,out duration,K99BShell.Velocity(Ammo));
                K99BShell.Launch(b.Boat.Ship,from,aim.normalized,duration,Ammo,Target);
                CancelCharge(false);
                b.Audio.Fire();
                Shots++;
                if(Flak) FlakRounds--; else if(Ammo==Round.AP) AP--; else Nuclear--;
                FireRequested=false;Frame=1;
                return;
            }
            if(Frame<=0)
            {
                Elevation=Slew(Elevation,Rest,dt);
                return;
            }
            Frame=CycleStep(Frame,ref Elevation,b.Assembly>=270 && b.Rig.Raised,dt,b.AI.Evading);
            if(Frame>=K99BManifest.ReloadEnd)
            {
                b.Rig.Cycle(K99BManifest.ReloadEnd,Ammo);
                Frame=0;
                Select(null);
            }
        }
        // Preserve the source transfer timing once the interlock clears.
        internal static float NextFrame(float frame,float dt)
        {
            if(frame<77 && dt>(77-frame)/30) {dt-=(77-frame)/30;frame=77;}
            return frame+dt*(frame>=77 && frame<174?7.5f:30);
        }
        internal void Pose()
        {
            var a=b.Rig;
            Director();
            if(Frame>0)
            {
                a.Cycle(Frame,Ammo,Elevation);
            }
            else
            {
                // Remote snapshots can skip the last frame. Reset the loader
                // without overriding Clip 3 while the spine is folding.
                a.Zone(4,K99BManifest.ReloadEnd,"WP_Autoloader");
                a.StowShells();
                if(b.Assembly>=270) a.Cradle(Elevation);
            }
            float cool=b.Damage.Alive("railgun_cooling") && Frame>1?K99BCoolingFx.CoolingFrame(Frame):1;
            for(int i=0;i<vents.Length;i++) a.Wall(i,cool);
            Heat=a.Curve("K99B_12_Railgun_Cooling","rad_heat",cool);
            if(Charging) Heat=Charge/ChargeTime;
            bore.intensity=Charging?Heat*Heat*48:0;
            a.Light("rad_heat",Heat);
            foreach(var light in vents) light.intensity=Heat*95;
            a.Light("mag_glow",Charging?Heat:Frame>0?a.Curve(K99BManifest.Reload,"mag_glow",K99BAnimator.ReloadFrame(Frame)):0);
        }
    }

    // A transient scene effect, deliberately absent from the Unit and missile registries.
    internal sealed class K99BShell : MonoBehaviour
    {
        internal const float Speed=3100,Gravity=9.81f;
        GlobalPosition position;
        Vector3 direction;
        PersistentID owner;
        Ship ship;
        GlobalPosition launch;
        Vector3 initial;
        double elapsed;
        float lifetime;
        internal const float AirRadius=220;
        internal static float Velocity(Round type) {return type==Round.FLAK?6000:type==Round.AP?3900:Speed;}
        Round ammo;
        Unit track;
        bool spent,visualOnly,leased;
        float spin;
        internal Vector3 VelocityVector {get{return direction;}}
        internal Round Kind {get{return ammo;}}
        internal static K99BShell Launch(Ship source,Vector3 start,Vector3 heading,float seconds,Round type,Unit target)
        {
            if(!source || !source.IsServer) return null;
            var s=Spawn(start,heading,seconds,type,false);
            s.ship=source;s.owner=source.persistentID;s.track=target;
            s.Publish(FlightEvent.Start,start,seconds);
            OrdnanceEffects.MuzzlePuff(start,heading,3);
            OrdnanceEffects.ShockRing(start,heading,12);
            var flash=s.gameObject.AddComponent<Light>();
            Destroy(flash,.12f);
            flash.color=K99BRailgunFx.Wake(type);flash.range=25;flash.intensity=12;
            return s;
        }
        internal static K99BShell Spawn(Vector3 start,Vector3 heading,float seconds,Round type,bool remote)
        {
            var s=new GameObject("K99B flight "+type).AddComponent<K99BShell>();
            s.position=s.launch=start.ToGlobalPosition();s.lifetime=seconds;s.visualOnly=remote;
            s.transform.SetPositionAndRotation(start,Quaternion.LookRotation(heading));
            s.ammo=type;s.direction=s.initial=heading*Velocity(type);
            if(!Application.isBatchMode)
            {
                K99BGlbLoader.AttachShell(s.gameObject,type);
                s.leased=true;
                K99BRailgunFx.Slipstream(s.transform,type);
            }
            return s;
        }
        void OnDestroy() {if(leased) K99BGlbLoader.ReleaseShell();}
        internal enum FlightEvent : byte { Start=250,Finish,Shred,Pulse,PulseCharge,CatapultLaunch }
        void Publish(FlightEvent kind,Vector3 at,float value)
        {
            var h=Helm.HelmStation.Instance;
            if(h && h.Network!=null && ship)
                h.Network.PublishFlight(ship,(uint)GetInstanceID(),kind,ammo,at.ToGlobalPosition(),direction.normalized,value);
        }
        internal static float WaterDistance(float height,float vertical,bool hull)
        {
            if(height<=.05f) return 0;
            if(!hull || vertical>=0) return -1;
            float d=-height/vertical;
            return d<=K99BRailgunFx.Jet?d:-1;
        }
        internal static Vector3 ArcPosition(Vector3 initial,float seconds)
        {
            return initial*seconds+Vector3.down*(Gravity*.5f*seconds*seconds);
        }
        void FixedUpdate()
        {
            if(spent) return;
            elapsed=Math.Min(lifetime,elapsed+Time.fixedDeltaTime);
            float t=(float)elapsed;
            var start=position.ToLocalPosition();
            var end=launch.ToLocalPosition()+ArcPosition(initial,t);
            direction=initial+Vector3.down*(Gravity*t);
            float remaining=lifetime-t;
            spin=(spin+Time.fixedDeltaTime*96)%360;
            transform.rotation=Quaternion.LookRotation(direction)*Quaternion.AngleAxis(spin,Vector3.forward);
            if(visualOnly)
            {
                transform.position=end;position=end.ToGlobalPosition();
                if(remaining<=0) Destroy(gameObject);
                return;
            }
            RaycastHit hit;
            bool contact=Physics.Linecast(start,end,out hit,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                && (!ship || hit.collider.GetComponentInParent<Ship>()!=ship);
            Collider struck=contact?hit.collider:null;
            if(contact) end=hit.point;
            if(end.y<=Datum.LocalSeaY && end.y<start.y)
            {
                end=Vector3.Lerp(start,end,Mathf.InverseLerp(start.y,end.y,Datum.LocalSeaY));
                contact=true;struck=null;
            }
            if(ammo==Round.FLAK && track && !track.disabled)
            {
                var segment=end-start;
                var offset=track.transform.position-start;
                var closest=start+segment*Mathf.Clamp01(Vector3.Dot(segment,offset)/Mathf.Max(.001f,segment.sqrMagnitude));
                if((closest-track.transform.position).sqrMagnitude<90*90) {contact=true;end=closest;}
            }
            transform.position=end;
            position=end.ToGlobalPosition();
            if(!contact && remaining>0) return;
            spent=true;
            Destroy(gameObject);
            var axis=direction.normalized;
            var part=struck?struck.GetComponentInParent<UnitPart>():null;
            bool hull=struck && (struck.GetComponentInParent<Ship>() || part && part.parentUnit is Ship);
            float water=WaterDistance(end.y-Datum.LocalSeaY,axis.y,hull);
            Publish(FlightEvent.Finish,end,water);
            if(ammo==Round.FLAK)
            {
                K99BRailgunFx.Impact(end,axis,true,-1);
                Fragment(end,AirRadius,owner,ship,this);
            }
            else if(ammo==Round.AP)
            {
                var target=part && part.parentUnit?part.parentUnit:struck?struck.GetComponentInParent<Unit>():null;
                K99BRailgunFx.Impact(end,axis,false,water,target);
                if(contact && part && part.parentUnit!=ship) part.TakeDamage(1800,450,1,0,600,owner);
                Fragment(end,32,owner,ship,this);
            }
            else if(contact || end.y<=Datum.LocalSeaY+.5f)
                NuclearEffects.DetonateNuclear(end,owner,K99BRailgun.Yield,false,true);
        }
        internal static float GameDamage(float hp,float distance)
        {return Math.Max(100,hp)*(distance<160?4:1.2f);}
        internal static int HitCount(float distance,float roll,int available)
        {
            if(distance>AirRadius || available<=0) return 0;
            float close=Math.Max(0,Math.Min(1,(110-distance)/20));
            float hits=(4+4*close)*(1+roll);
            return Math.Min(available,(int)Math.Round(hits));
        }
        internal static void PickParts<T>(System.Collections.Generic.List<T> parts,int count,System.Random rng)
        {
            for(int i=0;i<count;i++)
            {
                int j=rng.Next(i,parts.Count);
                var tmp=parts[i];parts[i]=parts[j];parts[j]=tmp;
            }
        }
        static readonly System.Reflection.FieldInfo critical=HarmonyLib.AccessTools.Field(typeof(UnitPart),"criticalPart");
        static readonly System.Random random=new System.Random();
        static void AircraftBurst(Aircraft plane,float distance,PersistentID source)
        {
            var parts=new System.Collections.Generic.List<UnitPart>();
            if(plane.partLookup!=null) parts.AddRange(plane.partLookup);
            if(parts.Count==0) parts.AddRange(plane.GetComponentsInChildren<UnitPart>());
            var unique=new System.Collections.Generic.HashSet<UnitPart>();
            parts.RemoveAll(p=>!p || p.parentUnit!=plane || p.IsDetached() || p.hitPoints<=0 || !unique.Add(p));
            int count=HitCount(distance,(float)random.NextDouble(),parts.Count);
            PickParts(parts,count,random);
            // Retain a critical section in the sample on a close hit. Damage goes through
            // the game's server RPC so clients receive the same UnitPart.ApplyDamage.
            if(distance<160 && count>0)
                for(int i=0;i<parts.Count;i++) if(critical!=null && (bool)critical.GetValue(parts[i]))
                {
                    var tmp=parts[count-1];parts[count-1]=parts[i];parts[i]=tmp;break;
                }
            for(int i=0;i<count;i++)
            {
                var p=parts[i];
                if(!p || p.IsDetached() || !p.parentUnit) continue;
                float points=GameDamage(p.hitPoints,distance);
                p.TakeDamage(points,points*.55f,1,0,0,source);
            }
        }
        internal static void Fragment(Vector3 point,float radius,PersistentID owner,Unit excluded,K99BShell shell=null,Aircraft direct=null)
        {
            if(!shell) OrdnanceEffects.Pop(point);
            bool air=shell && shell.ammo==Round.FLAK;
            var units=new System.Collections.Generic.HashSet<Unit>();
            if(direct && !direct.disabled && (!excluded || direct.NetworkHQ!=excluded.NetworkHQ))
            {
                units.Add(direct);
                AircraftBurst(direct,0,owner);
            }
            foreach(var c in Physics.OverlapSphere(point,radius))
            {
                var part=c.GetComponentInParent<UnitPart>();
                if(part && part.parentUnit && part.parentUnit!=excluded && units.Add(part.parentUnit))
                {
                    var u=part.parentUnit;
                    if(air && u is Aircraft)
                    {
                        float distance=Vector3.Distance(point,u.transform.position);
                        if(u.disabled || distance>AirRadius || excluded && u.NetworkHQ==excluded.NetworkHQ) continue;
                        K99BRailgunFx.Shred(u.transform.position,u.rb?u.rb.linearVelocity:Vector3.zero,(Aircraft)u);
                        shell.Publish(FlightEvent.Shred,u.transform.position,0);
                        AircraftBurst((Aircraft)u,distance,owner);
                        continue;
                    }
                    part.TakeDamage(0,0,1,0,180,owner);
                }
            }
        }
    }
}
