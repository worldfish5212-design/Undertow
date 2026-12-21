using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Boss
{
    internal sealed class K99BDroneCatapult
    {
        internal enum Command {Auto,Hold,Designate}
        internal Command Mode;
        internal Unit Designation;
        internal sealed class Bay
        {
            internal int Stock=8;
            internal float Ready,Frame=1;
            internal int Clip=6;
            internal bool Released,Closing;
            internal Unit Target;
        }
        readonly K99BBossController b;
        internal readonly Bay[] Bays={new Bay(),new Bay()};
        internal readonly List<K99BInterceptorDrone> Air=new List<K99BInterceptorDrone>();
        internal float Next;
        internal int Limit {get{return b.AI.Rage?6:4;}}
        internal int Count {get{return Air.Count+Bays.Count(x=>x.Target && !x.Released);}}
        internal bool Sealed {get{return Bays.All(x=>x.Frame<=1 && x.Clip==6);}}
        internal K99BDroneCatapult(K99BBossController boss) {b=boss;}
        internal static bool Ready(float depth,float distance,int count,bool rage,int stock,float now,float bay,float shared)
        {
            return depth<=1 && distance<=50000 && count<(rage?6:4) && stock>0 && now>=Math.Max(bay,shared);
        }
        bool Legal(Unit u)
        {
            return Mode!=Command.Hold && (Mode!=Command.Designate || u==Designation) && !b.Diving && b.Depth<=1 && u is Aircraft && !((Aircraft)u).IsLanded() &&
                b.AI.Known(u) && Vector3.Distance(u.transform.position,b.Model.position)<=50000;
        }
        internal enum Status : byte { Ready, Hold, Submerged, Damaged, Empty, Full, Launching, Cycling, Cooldown, Invalid }
        internal Status RemoteStatus;
        internal Status Check(out int index)
        {
            index=-1;
            if(Mode==Command.Hold) return Status.Hold;
            if(b.Diving || b.Depth>1) return Status.Submerged;
            if(Bays.Any(x=>x.Target && !x.Released)) return Status.Launching;
            if(Count>=Limit) return Status.Full;
            var reason=Status.Damaged;
            for(int i=0;i<2;i++)
            {
                var bay=Bays[i];
                if(b.Damage.BayHP[i]<=0) continue;
                if(bay.Stock<=0) {if(reason==Status.Damaged) reason=Status.Empty;continue;}
                if(bay.Frame>1 || bay.Clip!=6 || bay.Closing) {reason=Status.Cycling;continue;}
                if(!Ready(b.Depth,0,Count,b.AI.Rage,bay.Stock,Time.time+2.05f,bay.Ready,Next))
                {reason=Status.Cooldown;continue;}
                index=i;return Status.Ready;
            }
            return reason;
        }
        internal Status State {get{int index;return b.Boat.Ship.IsServer?Check(out index):RemoteStatus;}}
        internal static string Explain(Status state,Command mode)
        {
            bool zh=Undertow.Helm.HelmSettings.Chinese();
            switch(state)
            {
                case Status.Hold:return (zh?"待命，暂停起飞":"Holding launches");
                case Status.Submerged:return (zh?"需浮航且无下潜令（≤1 米）":"Surface without a dive order (depth ≤ 1 m)");
                case Status.Damaged:return (zh?"弹射舱受损":"Catapult bay damaged");
                case Status.Empty:return (zh?"可用舱无备机":"No drones in operational bays");
                case Status.Full:return (zh?"已达在空上限":"Airborne limit reached");
                case Status.Launching:return (zh?"已锁定，弹射准备中":"Locked — preparing launch");
                case Status.Cycling:return (zh?"弹射轨复位或补机中":"Resetting catapult or replenishing drones");
                case Status.Cooldown:return (zh?"等待弹射间隔":"Waiting for launch interval");
                case Status.Invalid:return (zh?"请选择 50 km 内已发现的敌机":"Select a detected enemy aircraft within 50 km");
                default:return mode==Command.Designate?(zh?"点击 50 km 内敌机发射，不占用主炮雷达":"Click an enemy aircraft within 50 km to launch without using the FCR"):(zh?"浮航时自动拦截 50 km 内敌机，优先掠海目标":"Auto-intercept within 50 km while surfaced, sea skimmers first");
            }
        }
        internal Status Request(Unit u)
        {
            int i;
            var state=Check(out i);
            if(state!=Status.Ready) return state;
            if(!b.Boat.Ship.IsServer || !Legal(u)) return Status.Invalid;
            var x=Bays[i];
            x.Target=u;x.Frame=1.01f;x.Released=false;
            return Status.Launching;
        }
        internal Status Designate(Unit target)
        {
            if(Mode!=Command.Designate) return Status.Invalid;
            if(Bays.Any(x=>x.Target && !x.Released)) return Status.Launching;
            Designation=target;
            return Request(target);
        }
        float autoCheck;
        // Only an explicit AUTO order re-enables this station after boarding.
        void OperatorAuto()
        {
            if(Mode!=Command.Auto || !b.IsPlayerControlled || Time.time<autoCheck || !b.Boat.Ship.NetworkHQ) return;
            autoCheck=Time.time+.25f;
            int index;
            if(Check(out index)!=Status.Ready) return;
            Aircraft pick=null;float best=float.PositiveInfinity;
            foreach(var track in b.Boat.Ship.NetworkHQ.trackingDatabase.Values)
            {
                Unit u;
                if(track==null || !track.Observed() || !track.TryGetUnit(out u) || !u || !(u is Aircraft) || !Legal(u)) continue;
                float score=Vector3.Distance(u.transform.position,b.Model.position)+K99BBossAI.AirPriority(u.radarAlt)*51000;
                if(score<best) {best=score;pick=(Aircraft)u;}
            }
            if(pick) Request(pick);
        }
        internal void Tick(float dt)
        {
            Air.RemoveAll(d=>!d || d.Retired);
            if(b.Boat.Ship.IsServer) OperatorAuto();
            for(int i=0;i<2;i++)
            {
                var x=Bays[i];
                if(!b.Boat.Ship.IsServer){Pose(i); continue;}
                if(x.Frame==1 && x.Clip==6 && !x.Target) continue;
                int launch=100+i*6;
                if(b.Diving || b.Depth>1 || b.Damage.BayHP[i]<=0 || (x.Clip==6 && !x.Released && !Legal(x.Target)))
                {x.Closing=true;x.Target=null;}
                if(x.Clip==15)
                {
                    x.Frame=Math.Min(120,x.Frame+dt*50);
                    if(x.Frame>=120) Reset(x);
                }
                else if(x.Closing && !x.Released)
                {
                    x.Frame=Math.Max(1,x.Frame-dt*45);
                    if(x.Frame<=1) Reset(x);
                }
                else if(x.Released)
                {
                    x.Frame=Math.Min(240,x.Frame+dt*65);
                    if(x.Frame>=240)
                    {
                        if(x.Stock==0 || x.Closing) Reset(x);
                        else {x.Frame=1;x.Clip=15;}
                    }
                }
                else
                {
                    x.Frame=Math.Min(launch,x.Frame+dt*48);
                    if(x.Frame>=launch && Time.time>=Math.Max(Next,x.Ready))
                    {
                        Pose(i);
                        var drone=Count<=Limit && Legal(x.Target)?K99BInterceptorDrone.Spawn(b,i,x.Target):null;
                        x.Target=null;
                        if(drone)
                        {
                            Air.Add(drone);x.Released=true;x.Stock--;
                            b.Audio.CatapultLaunch(i);
                            var helm=Helm.HelmStation.Instance;
                            if(helm && helm.Network!=null)
                                helm.Network.PublishFlight(b.Boat.Ship,0,K99BShell.FlightEvent.CatapultLaunch,
                                    Round.AP,b.Boat.Ship.GlobalPosition(),Vector3.up,i);
                            Next=Time.time+4;x.Ready=Time.time+8;
                        }
                        else x.Closing=true;
                    }
                }
                Pose(i);
            }
        }
        static void Reset(Bay x) { x.Frame=1;x.Clip=6;x.Target=null;x.Released=x.Closing=false; }
        internal void Pose(int i)
        {
            var x=Bays[i];
            b.Rig.Drone(x.Clip,x.Frame,i);
            if((x.Clip==6 && x.Released) || x.Stock==0)
                b.Rig[i==0?"DEF_InterceptorDrone_L":"DEF_InterceptorDrone_R"].localScale=Vector3.zero;
        }
    }
}
