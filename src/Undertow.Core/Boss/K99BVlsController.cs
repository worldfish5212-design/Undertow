using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Boss
{
    internal sealed class K99BVlsController
    {
        internal sealed class Salvo
        {
            internal int Index;
            internal float Frame=1;
            internal Unit Target;
            internal bool Released,Layered;
        }
        internal readonly HashSet<string> Spent=new HashSet<string>();
        internal readonly List<Salvo> Pending=new List<Salvo>();
        internal readonly List<K99BManifest.Cell> Cells;
        readonly Dictionary<string,MissileDefinition> definitions=new Dictionary<string,MissileDefinition>();
        readonly K99BBossController b;
        float next;
        internal sealed class Flight
        {
            internal uint TargetId;
            internal string WeaponClass;
            internal GlobalPosition LaunchPos;
            internal float InitialRange;
            internal float LaunchHoldUntil;
            internal Missile Live;
            internal Unit Target;
            internal bool Holding()
            {
                Unit tracked;
                if(!Target || Target.disabled || TargetId!=Target.persistentID.Id) return false;
                // Stock launch setup spans frames. Do not interpret a pending seeker/transform
                // update as a lost flight. IR also keeps a short per-target launch cooldown.
                if(Time.time<LaunchHoldUntil) return true;
                if(!Live || Live.disabled || !Live.isActiveAndEnabled ||
                    !Live.targetID.TryGetUnit(out tracked) || tracked!=Target) return false;
                float flown=Vector3.Distance(LaunchPos.ToLocalPosition(),Live.transform.position);
                return Blocks(TargetId,Target.persistentID.Id,WeaponClass,true,InitialRange,flown,Vector3.Distance(Target.transform.position,Live.transform.position));
            }
        }
        internal static bool Paced(string type) {return type=="SAM_Radar2" || type=="ARH1" || type=="SAM_IR1";}
        internal static bool Blocks(uint id,uint requested,string type,bool live,float initial,float flown,float left)
        {
            return id==requested && Paced(type) && live && BeforeHalf(initial,flown,left);
        }
        internal static bool BeforeHalf(float initial,float flown,float left)
        {
            return flown<initial*.5f;
        }
        // Only the newest, still-blocking salvo matters. Crossing halfway is irreversible.
        internal readonly List<Flight> Flights=new List<Flight>();
        // Each layer owns one hold per persistent target, including IR.
        internal static bool SharesHold(string flying,string layer)
        {
            return flying==layer;
        }
        bool HeldClass(Unit target,string weaponClass)
        {
            foreach(var flight in Flights)
                if(flight.TargetId==target.persistentID.Id && SharesHold(flight.WeaponClass,weaponClass) && flight.Holding()) return true;
            return false;
        }
        internal K99BVlsController(K99BBossController boss)
        {
            b=boss; Cells=b.Rig.Manifest.Cells;
            foreach(string key in Cells.Select(c=>c.Type).Distinct())
            {
                var definition=GameEncyclopedia.Current.missiles.FirstOrDefault(x=>x && x.jsonKey==key);
                if(definition) definitions.Add(key,definition);
                else UndertowPlugin.Log.LogWarning("K99B missing definition "+key+", skipping matching cells");
            }
        }
        internal static bool Eligible(string type,float distance,float height,float speed)
        {
            return NuclearEligible(type,distance,height) && (type!="SAM_IR1" || speed<=700);
        }
        internal static bool NuclearEligible(string type,float distance,float height)
        {
            if(height<0 || height>100000) return false;
            if(type=="SAM_IR1") return distance>=350 && distance<=5000 && height<=10000;
            return (type=="ARH1" || type=="SAM_Radar2") && distance>=(type=="ARH1"?900:1800) && distance<=50000;
        }
        bool Legal(K99BManifest.Cell c,Unit target,bool held,bool layered=false)
        {
            if(!b.Active || !definitions.ContainsKey(c.Type) || !b.Damage.Alive(c.Zone) || !target || !(target is Aircraft || target is Missile) ||
               !b.AI.Known(target) || Spent.Contains(c.Id)) return false;
            if(!Paced(c.Type) || held) return false;
            if(c.Type=="SAM_Radar2" && !b.Damage.Emitting) return false;
            float d=Vector3.Distance(b.transform.position,target.transform.position);
            float h=target.transform.position.y-Datum.LocalSeaY;
            return layered?NuclearEligible(c.Type,d,h):Eligible(c.Type,d,h,target.speed);
        }
        static readonly string[] Layers={"SAM_Radar2","ARH1","SAM_IR1"};
        internal void ReserveAllTypes(Unit target)
        {
            if(!b.Boat.Ship.IsServer || !b.Active || !target || !b.AI.Known(target) || Pending.Count>=MaxPending) return;
            float d=Vector3.Distance(b.transform.position,target.transform.position);
            float h=target.transform.position.y-Datum.LocalSeaY;
            QueueLayers(Cells,Pending,target,d,h,type=>HeldClass(target,type),c=>Legal(c,target,false,true));
        }
        internal static void QueueLayers(List<K99BManifest.Cell> cells,List<Salvo> pending,Unit target,float d,float h,
            Func<string,bool> held,Func<K99BManifest.Cell,bool> legal)
        {
            foreach(var type in Layers)
            {
                if(pending.Count>=MaxPending) break;
                if(!NuclearEligible(type,d,h) || held(type)) continue;
                var queued=pending.FirstOrDefault(s=>!s.Released && ReferenceEquals(s.Target,target) && cells[s.Index].Type==type);
                if(queued!=null) {queued.Layered=true;continue;}
                for(int i=0;i<cells.Count;i++)
                {
                    var c=cells[i];
                    if(c.Type!=type || !legal(c) || pending.Any(s=>cells[s.Index].Hatch==c.Hatch)) continue;
                    pending.Add(new Salvo{Index=i,Target=target,Layered=true});
                    break;
                }
            }
        }
        internal static string Preferred(float d)
        {
            return d<=5000?"SAM_IR1":d<25000?"ARH1":"SAM_Radar2";
        }
        internal const int MaxPending=20;
        internal const float Ripple=.21f;
        // Bounded by the 352 spent cells. A seeker that drops its lock must not
        // let one threat monopolize the first ripple.
        internal readonly HashSet<uint> Engaged=new HashSet<uint>();
        // Cover unengaged inbound weapons before allocating another layer or servicing aircraft.
        internal void Defend(List<Unit> tracks)
        {
            if(!b.Active || Time.time<next || Pending.Count>=MaxPending) return;
            for(int pass=0;pass<3;pass++)
            foreach(var target in tracks)
            {
                if(!target || target.disabled) continue;
                if(pass==2)
                {
                    var ac=target as Aircraft;
                    if(!ac || ac.IsLanded()) continue;
                }
                else if(!(target is Missile) || !b.PD.Inbound(target) ||
                    Engaged.Contains(target.persistentID.Id)!=(pass==1)) continue;
                Reserve(target);
                if(Time.time<next) return;
            }
        }
        internal void Reserve(Unit target)
        {
            if(!b.Boat.Ship.IsServer || !b.Active || !target || Time.time<next || Pending.Count>=MaxPending ||
                Pending.Any(x=>!x.Released && x.Target && x.Target.persistentID==target.persistentID)) return;
            float d=Vector3.Distance(b.transform.position,target.transform.position);
            string preferred=target is Missile && d>=900 && d<=5000?"ARH1":Preferred(d);
            int best=-1;
            foreach(var layer in Layers)
            {
                if(best>=0 && layer!=preferred || HeldClass(target,layer)) continue;
                if(!Eligible(layer,d,target.transform.position.y-Datum.LocalSeaY,target.speed)) continue;
                for(int i=0;i<Cells.Count;i++)
                {
                    var c=Cells[i];
                    if(c.Type!=layer || Spent.Contains(c.Id) || Pending.Exists(s=>Cells[s.Index].Hatch==c.Hatch) ||
                        !Legal(c,target,false)) continue;
                    best=i;break;
                }
                if(best>=0 && Cells[best].Type==preferred) break;
            }
            if(best<0) return;
            Pending.Add(new Salvo{Index=best,Target=target});
            next=Time.time+Ripple;
        }
        internal void CancelPending()
        {
            foreach(var salvo in Pending)
                if(!salvo.Released)
                {
                    // Close the hatch through the normal animation without committing a round.
                    salvo.Target=null;salvo.Released=true;salvo.Frame=Math.Max(65,salvo.Frame);
                }
        }
        internal void Tick(float dt)
        {
            for(int i=Flights.Count-1;i>=0;i--) if(!Flights[i].Holding()) Flights.RemoveAt(i);
            for(int i=Pending.Count-1;i>=0;i--)
            {
                var s=Pending[i]; var c=Cells[s.Index];
                s.Frame=Mathf.Min(120,s.Frame+dt*75);
                if(!b.Active) s.Frame=Mathf.Min(120,Mathf.Max(65,s.Frame)+dt*90);
                if(!s.Released && s.Frame>=56 && b.Boat.Ship.IsServer)
                {
                    s.Released=true;
                    if(s.Target && (!s.Layered || b.PD.Inbound(s.Target)) &&
                        Legal(c,s.Target,HeldClass(s.Target,c.Type),s.Layered))
                    {
                        var t=b.Model;
                        var from=t.TransformPoint(c.Position);
                        var dir=t.TransformDirection(c.Aim);
                        b.Rig.Sample(5,60,n=>n==c.Hatch);
                        if(from.y>Datum.LocalSeaY && Quaternion.Angle(Quaternion.identity,b.Rig[c.Hatch].localRotation)>40)
                        {
                            var missile=NetworkSceneSingleton<Spawner>.i.SpawnMissile(definitions[c.Type],from,
                                Quaternion.LookRotation(dir,t.forward),b.Boat.Ship.rb.linearVelocity+dir*38,s.Target,b.Boat.Ship);
                            if(missile)
                            {
                                Spent.Add(c.Id);
                            Engaged.Add(s.Target.persistentID.Id);
                                if(Paced(c.Type) || s.Layered)
                                    Flights.Add(new Flight{TargetId=s.Target.persistentID.Id,Target=s.Target,WeaponClass=c.Type,
                                        LaunchHoldUntil=Time.time+.2f,
                                        LaunchPos=from.ToGlobalPosition(),InitialRange=Vector3.Distance(from,s.Target.transform.position),Live=missile});
                                if(c.Type=="SAM_Radar2") b.Damage.Search.AddGuidedMissile(missile);
                            }
                        }
                    }
                }
                b.Rig.Sample(5,s.Frame,n=>n==c.Hatch);
                if(s.Frame>=120) Pending.RemoveAt(i);
            }
        }
    }
}
