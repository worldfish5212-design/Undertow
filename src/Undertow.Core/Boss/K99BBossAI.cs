using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Platform;
using Undertow.Display;
using Undertow.Acoustics;
using Undertow.Tracks;
using Undertow.Stores;
using Undertow.Content;

namespace Undertow.Boss
{
    internal sealed class K99BBossAI
    {
        readonly K99BBossController b;
        internal readonly List<Unit> Tracks=new List<Unit>();
        internal bool Rage {get{return b.Damage.Health<.35f || b.Boat.Flooding!=null && b.Boat.Flooding.HullDamageFraction>.65f;}}
        internal bool Evading;
        internal bool NuclearStand;
        readonly List<Unit> nuclear=new List<Unit>();
        bool livePicture;
        float nuclearSprintUntil;
        internal K99BMissionHelper Group;
        float next,quietAfter,relocationHeading,broadcast,resurfaceUntil;
        GlobalPosition origin;
        internal K99BBossAI(K99BBossController boss) {b=boss;Group=b.GetComponent<K99BMissionHelper>();}
        internal bool Known(Unit u)
        {
            var hq=b.Boat.Ship.NetworkHQ;
            if(!u || u.disabled || !hq || !u.NetworkHQ || u.NetworkHQ==hq || StockTargeting.Hidden(u)) return false;
            TrackingInfo track;
            return local.Contains(u) || hq.trackingDatabase.TryGetValue(u.persistentID,out track) && track!=null && track.Observed();
        }
        readonly HashSet<Unit> local=new HashSet<Unit>();
        float nextSweep,nextRefresh;
        bool restoring;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void RefreshTracks()
        {
            if(Time.time<nextRefresh) return;
            nextRefresh=Time.time+.15f;
            var p=b.Boat;
            Tracks.Clear();local.Clear();
            if(!p.Ship.NetworkHQ || b.Dead) return;
            if(b.Damage.Emitting) Sweep();
            livePicture=p.Surfaced || Group && Group.Linked || SubmarineMapFog.AllowsLiveFactionIntel(p) || b.Active;
            if(livePicture)
                foreach(var track in p.Ship.NetworkHQ.trackingDatabase.Values)
                {
                    Unit u;
                    if(track!=null && track.Observed() && track.TryGetUnit(out u) && Known(u) &&
                        !local.Contains(u) && Distance(u)<=K99BRailgun.Range) Tracks.Add(u);
                }
            Tracks.AddRange(local);
            Tracks.Sort((a,c)=>Distance(a).CompareTo(Distance(c)));
        }
        internal static bool SweepDue(bool alive,bool emitting,float now,float nextTime)
        {
            return alive && emitting && now>=nextTime;
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void Sweep()
        {
            if(!SweepDue(!b.Dead,b.Damage.Emitting,Time.time,nextSweep) || UnitRegistry.allUnits==null) return;
            var hq=b.Boat.Ship.NetworkHQ;
            if(!hq) return;
            nextSweep=Time.time+.15f;
            var range=b.Damage.Reach;
            var eye=b.Active && b.Damage.Search && b.Damage.Alive("sail_aesa")?
                b.Damage.Search.transform.position:b.Model.position+Vector3.up*18;
            foreach(var u in UnitRegistry.allUnits)
            {
                if(!u || u.disabled || !u.NetworkHQ || u.NetworkHQ==hq ||
                   (!(u is Missile) && !(u is Aircraft) && !(u is Ship) && !Airfield(u)) || Distance(u)>range ||
                   StockTargeting.Hidden(u) || u.transform.position.y<Datum.LocalSeaY-2) continue;
                if(Physics.Linecast(eye,u.transform.position,1<<6,QueryTriggerInteraction.Ignore)) continue;
                if(u is Missile || Time.time>=broadcast || !Known(u)) hq.RpcUpdateTrackingInfo(u.persistentID);
                if((u is Missile || u is Aircraft) && Distance(u)<=11000) local.Add(u);
            }
            if(Time.time>=broadcast) broadcast=Time.time+1;
        }
        internal static bool Emergency(int incoming,int capacity,bool ballistic,float fastest)
        {
            return ballistic || fastest>=1700 || incoming>capacity;
        }
        internal static bool Ballistic(string key)
        {
            return key!=null && (key.IndexOf("SLB36",StringComparison.OrdinalIgnoreCase)>=0 ||
                key.IndexOf("SLB-36",StringComparison.OrdinalIgnoreCase)>=0 ||
                key.IndexOf("ballistic",StringComparison.OrdinalIgnoreCase)>=0);
        }
        internal static bool Relocated(float now,float clearAt,float moved,bool submerged)
        {
            return submerged && now>=clearAt && moved>=180;
        }
        internal static float NuclearYield(Missile missile)
        {
            if(!missile) return 0;
            var body=TorpedoEntity.Of(missile);
            string key=missile.definition?missile.definition.jsonKey:missile.unitName;
            if((body && Ballistic(body.ModelKey)) || (Ballistic(key) && key.IndexOf("SLB",StringComparison.OrdinalIgnoreCase)>=0))
                return StrategicTrajectory.Slb36RvYieldKt;
            float kt=missile.GetYield()*1e-6f;
            if(UnderwaterNuclearCoupling.StockNuclear(kt)) return kt;
            var info=missile.GetWeaponInfo();
            if(info && info.nuclear) return 20f;
            return Ballistic(key) || missile.GetComponent<BallisticMissileGuidance>()?StrategicTrajectory.Slb36RvYieldKt:0;
        }
        internal static float EstimateTimeToImpact(Vector3 delta,Vector3 relativeVelocity,float unitSpeed)
        {
            float d=delta.magnitude;
            float closing=-Vector3.Dot(delta,relativeVelocity)/Math.Max(1f,d);
            float effective=Math.Max(closing,Math.Max(unitSpeed,relativeVelocity.magnitude)*.5f);
            float seconds=d/Math.Max(1f,effective);
            return float.IsNaN(seconds)?0f:seconds;
        }
        internal static float RequiredNuclearEvadeTime(float yieldKt,float currentDepthM,float maxOrderDepthM,
            float deployFrame,float assemblyFrame,bool dronesSealed,int pendingVls,float railElevationDeg,
            float currentSpeedMps,float crashDiveRateMps,float flankSpeedMps)
        {
            if(maxOrderDepthM<15f) return float.PositiveInfinity;
            float deploy=Math.Max(0,(deployFrame-1)/110f);
            float assembly=Math.Max(0,(assemblyFrame-1)/110f);
            float rail=Math.Max(0,(railElevationDeg-K99BRailgun.Rest)/K99BRailgun.ReturnRate);
            float stow=Math.Max(Math.Max(deploy,assembly+rail),Math.Max(dronesSealed?0:2f,pendingVls>0?1.5f:0));
            if(currentDepthM>=15 && deployFrame<=1 && assemblyFrame<=1 && dronesSealed && pendingVls==0) stow=0;
            float crush=UnderwaterNuclearCoupling.Evaluate(yieldKt,0,0,true).Crush;
            float clearance=Math.Max(150f,crush*1.25f);
            float dive=Math.Max(0,(Math.Min(45f,maxOrderDepthM)-currentDepthM)/Math.Max(.5f,crashDiveRateMps));
            float speed=(float)Math.Sqrt(flankSpeedMps*flankSpeedMps+crashDiveRateMps*crashDiveRateMps);
            float clear=Math.Max(0,(clearance-currentDepthM)/Math.Max(1f,speed));
            return stow+(currentSpeedMps<5?5:2)+Math.Max(dive,clear)+4;
        }
        internal static bool ShouldEvadeNuclear(bool alreadySubmerged,float ttiSec,float requiredEvadeSec)
        {
            return alreadySubmerged || ttiSec>=requiredEvadeSec;
        }
        void NuclearDive()
        {
            var p=b.Boat;
            if(!Evading) origin=b.transform.position.ToGlobalPosition();
            Evading=true;quietAfter=Time.time+20;
            b.Rail.Select(null);
            b.Drones.Mode=K99BDroneCatapult.Command.Hold;
            p.Masts.LowerAll();
            b.Fortress=p.EmergencyBlow=p.SilentRunning=false;
            p.OrderedDepth=Mathf.Min(210,p.MaxOrderDepth());
            p.CrashDive=p.Depth<p.OrderedDepth;
            p.EngineOrder=Telegraph.AheadFlank;
            p.RudderOrder=K99BRailgun.Steering(Mathf.DeltaAngle(p.HeadingDeg,relocationHeading),0);
        }
        void StandAndDefend()
        {
            var p=b.Boat;
            Evading=restoring=false;
            deepUntil=0;
            b.Fortress=true;
            p.CrashDive=p.SilentRunning=false;
            p.OrderedDepth=p.RudderOrder=0;
            p.EngineOrder=Telegraph.Stop;
            b.Drones.Mode=K99BDroneCatapult.Command.Auto;
            if(b.Active)
            {
                foreach(var target in nuclear) b.Vls.ReserveAllTypes(target);
                foreach(var u in Tracks) if((u is Aircraft || u is Missile) && !nuclear.Contains(u)) b.Vls.Reserve(u);
            }
        }
        bool repairing;
        // Retain only the reported point of a static site. A fresh observation
        // always supersedes the snapshot. Never follow a stale mobile unit.
        GlobalPosition fieldPoint;
        float fieldExpiry;
        uint lastVlf;
        void ReadVlf(SubmarinePlatform p)
        {
            if(p.VlfSnapshot==null || p.VlfSequence==lastVlf ||
                !SubmarineMapFog.HasFreshVlfSnapshot(p,SubmarineMapFog.SnapshotClock(p))) return;
            lastVlf=p.VlfSequence;
            foreach(var contact in p.VlfSnapshot)
                if(!contact.Friendly && contact.Airfield &&
                    K99BRailgun.ValidRange(Vector3.Distance(contact.Pos.ToLocalPosition(),b.Model.position)))
                {
                    fieldPoint=contact.Pos;
                    fieldExpiry=p.LastVlfReceiveTime+SubmarineMapFog.VlfSnapshotHoldSec;
                    return;
                }
        }
        float deepUntil,sprintUntil,restUntil;
        internal static bool Distress(float health,float flood)
        {
            return health<=.72f || flood>=.06f;
        }
        bool DamageControl()
        {
            var p=b.Boat;
            float flood=p.Flooding==null?0:p.Flooding.TotalFloodFraction;
            if(!repairing && Distress(b.Damage.Health,flood))
            {
                repairing=true;Evading=false;deepUntil=0;
                p.CrashDive=false;b.Rail.Select(null);
                b.Drones.Mode=K99BDroneCatapult.Command.Auto;
            }
            if(!repairing) return false;
            if(p.Surfaced && b.Damage.Health>=.88f && flood<.01f)
            {
                repairing=false;p.EmergencyBlow=false;resurfaceUntil=Time.time+45;
                return false;
            }
            b.Fortress=true;p.EmergencyBlow=true;p.OrderedDepth=0;
            p.EngineOrder=Telegraph.Stop;p.SilentRunning=false;p.RudderOrder=0;
            return true;
        }
        bool HuntResponse(Aircraft hunter)
        {
            var p=b.Boat;
            if(!p.Surfaced && Time.time>=restUntil && (b.Screen.Threat>0 ||
                hunter && hunter.definition && (hunter.definition.jsonKey=="UT_Skua" || hunter.definition.jsonKey=="UT_Angler")))
            {
                deepUntil=Time.time+64;sprintUntil=Time.time+14;restUntil=Time.time+125;
                b.Rail.Select(null);p.EmergencyBlow=false;
                p.Masts.LowerAll();
            }
            if(Time.time>=deepUntil) return false;
            b.Fortress=false;
            p.OrderedDepth=Mathf.Min(355,p.MaxOrderDepth(),p.EffectiveWorkingDepth);
            p.CrashDive=p.Depth<p.OrderedDepth-10;
            p.SilentRunning=Time.time>=sprintUntil;
            p.EngineOrder=p.SilentRunning?Telegraph.AheadOneThird:Telegraph.AheadFlank;
            p.RudderOrder=p.SilentRunning?0:.45f;
            return true;
        }
        bool Evade(int incoming,bool ballistic,float fastest)
        {
            var p=b.Boat;
            int capacity=b.PD.Capacity+(b.Active?Math.Min(4,352-b.Vls.Spent.Count):0);
            if(Emergency(incoming,capacity,ballistic,fastest))
            {
                if(!Evading)
                {
                    origin=b.transform.position.ToGlobalPosition();
                    relocationHeading=p.HeadingDeg+65;
                    b.Rail.Select(null);
                    b.Drones.Mode=K99BDroneCatapult.Command.Hold;
                    p.Masts.LowerAll();
                    p.EmergencyBlow=false;
                    UndertowPlugin.Log.LogInfo("K-99B 紧急下潜躲避");
                }
                Evading=true;quietAfter=Time.time+20;
            }
            if(!Evading) return false;
            var offset=b.transform.position-origin.ToLocalPosition();
            offset.y=0;
            float depth=Mathf.Min(b.RaidPatrol == null ? 80 : 210,p.MaxOrderDepth());
            bool deep=b.Depth>=Mathf.Min(16,depth-p.SurfacedDraft-1);
            if(Relocated(Time.time,quietAfter,offset.magnitude,deep))
            {
                Evading=p.CrashDive=false;resurfaceUntil=Time.time+90;
                b.Drones.Mode=K99BDroneCatapult.Command.Auto;
                return false;
            }
            b.Fortress=false;p.OrderedDepth=depth;p.CrashDive=!deep;
            p.SilentRunning=true;
            p.RudderOrder=K99BRailgun.Steering(Mathf.DeltaAngle(p.HeadingDeg,relocationHeading),0);
            p.EngineOrder=Telegraph.AheadOneThird;
            return true;
        }
        internal static int Priority(bool nuclearBomber,bool carrier,bool airfield,bool heavy,bool ship,bool aircraft)
        {
            return nuclearBomber?6:carrier || airfield?5:heavy?3:ship?2:aircraft?1:0;
        }
        static bool NuclearBomber(Unit u)
        {
            return u is Aircraft && u.weaponStations!=null && u.weaponStations.Any(s=>s.WeaponInfo && s.WeaponInfo.nuclear && s.Ammo>0);
        }
        internal static bool FieldName(string label)
        {
            if(String.IsNullOrEmpty(label)) return false;
            var s=label.ToLowerInvariant();
            return s.Contains("airbase") || s.Contains("airfield") || s.Contains("runway") ||
                s.Contains("hangar") || s.Contains("机场") || s.Contains("机库") || s.Contains("跑道");
        }
        internal static bool Airfield(Unit u)
        {
            return u is Building && (u.MapAirbase || u.GetComponentInChildren<Airbase>(true) ||
                FieldName(u.unitName) || u.definition && FieldName(u.definition.jsonKey));
        }
        static int Value(Unit u)
        {
            return Priority(NuclearBomber(u),u is Ship && u.GetAirbase(),Airfield(u),
                u is Ship && u.rb && u.rb.mass>=5000000,u is Ship,u is Aircraft);
        }
        internal static int AirPriority(float height) {return height<500?0:1;}
        int patrolLeg;
        internal static float PatrolDepth(float now, float listenAt)
        {
            // Alternate a silent deep leg with a listening window inside the VLF hull limit.
            return now < listenAt || (now - listenAt) % 180f >= 100f ? 100f : 34f;
        }

        void Patrol(SubmarinePlatform p)
        {
            var points = b.RaidPatrol.waypoints;
            b.Fortress = false;
            p.Masts.LowerAll();
            p.SilentRunning = true;
            p.EngineOrder = Telegraph.AheadOneThird;
            p.OrderedDepth = Mathf.Min(PatrolDepth(Time.time, b.StalkUntil), p.MaxOrderDepth());
            if (points == null || points.Count == 0) return;
            var delta = points[patrolLeg].position.ToLocalPosition() - p.transform.position;
            if (delta.x * delta.x + delta.z * delta.z < 500f * 500f) patrolLeg = (patrolLeg + 1) % points.Count;
            float heading = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            p.RudderOrder = K99BRailgun.Steering(Mathf.DeltaAngle(p.HeadingDeg, heading), 0);
        }

        void Command(Aircraft aircraft,int incoming)
        {
            var p=b.Boat;
            b.NuclearPermission=b.Escalated;
            Unit target=null;
            if(b.Rail.Healthy)
                target=Tracks.Where(u=>u is Aircraft?b.Rail.FlakRounds>0:
                    (b.Rail.AP>0 || b.NuclearPermission && b.Rail.Nuclear>0) && (u is Ship || Airfield(u)))
                    .OrderByDescending(Value).FirstOrDefault();
            bool vlf=p.VlfSnapshot!=null && SubmarineMapFog.HasFreshVlfSnapshot(p,SubmarineMapFog.SnapshotClock(p)) &&
                p.VlfSnapshot.Any(x=>!x.Friendly && !x.IsSub && Vector3.Distance(x.Pos.ToLocalPosition(),b.transform.position)<=K99BRailgun.Range);
            ReadVlf(p);
            bool site=Time.time<fieldExpiry && (!target || Value(target)<5) && b.Rail.Healthy &&
                (b.Rail.AP>0 || b.NuclearPermission && b.Rail.Nuclear>0);
            if (b.RaidPatrol != null && incoming == 0 && !Rage && Time.time >= resurfaceUntil &&
                (Time.time < b.StalkUntil || (!site && (!target || Value(target) < 5) && !vlf)))
            {
                Patrol(p);
                return;
            }
            b.Fortress=site || repairing || target || aircraft || incoming>0 || Rage || vlf || Time.time<resurfaceUntil;
            p.OrderedDepth=b.Fortress?0:Mathf.Min(65,p.MaxOrderDepth());
            p.EngineOrder=b.Fortress?Telegraph.Stop:Telegraph.AheadOneThird;
            p.SilentRunning=!b.Fortress;
            p.RudderOrder=0;
            if(b.Rail.Frame>0)
            {
                if(b.Rail.FixedPoint) fieldExpiry=0;
                return;
            }
            if(site && (b.Rail.FixedPoint || !b.Rail.FireRequested))
            {
                if(!b.Rail.FixedPoint) b.Rail.SetPoint(fieldPoint);
                if(!b.Rail.FireRequested && b.Depth<=1)
                {
                    b.Rail.Ammo=b.NuclearPermission && b.Rail.Nuclear>0?Round.NUC:Round.AP;
                    b.Rail.Submit();
                }
                return;
            }
            if(!b.Rail.FireRequested || !Known(b.Rail.Target))
            {
                b.Rail.Select(target);
                if(target && !(target is Aircraft))
                    b.Rail.Ammo=b.NuclearPermission && b.Rail.Nuclear>0?Round.NUC:Round.AP;
            }
            if(b.Rail.Target && !b.Rail.FireRequested && b.Depth<=1) b.Rail.Submit();
        }
        internal void StandDown()
        {
            Evading=NuclearStand=repairing=restoring=false;
            nuclearSprintUntil=0;
            next=quietAfter=deepUntil=fieldExpiry=sprintUntil=restUntil=resurfaceUntil=0;
            lastVlf=0;
            if(salvo!=null) salvo.Cancel();
        }
        internal static bool Submerged(bool surfaced,float depth)
        {
            return !surfaced && depth>=8;
        }
        internal static bool InEnvelope(string model,double metres)
        {
            return metres>=0 && (model=="HT-533"?metres<=14000:model=="WH-650" && metres<=22000);
        }
        internal static string Response(Track t,double range)
        {
            if(!Undertow.AI.SubmarineTacticalAI.HostileVessel(t) || t.Coasting || t.Expendable ||
                !TrackDesignator.CanFireTrack(t)) return null;
            string name=t.IdentifiedName ?? "";
            bool agile=Undertow.AI.SubmarineTacticalAI.IsSubmarine(t) ||
                name.IndexOf("corvette",StringComparison.OrdinalIgnoreCase)>=0 ||
                name.IndexOf("shard",StringComparison.OrdinalIgnoreCase)>=0 || name.Contains("轻型护卫舰");
            string model=agile?"HT-533":"WH-650";
            return InEnvelope(model,range)?model:null;
        }

        // A second launch must occur on a later frame. Only a committed round
        // advances the pair. A lost solution or human takeover cancels the follow-up.
        internal sealed class Salvo
        {
            readonly Dictionary<int,float> until=new Dictionary<int,float>();
            internal int Pending;
            internal string Model;
            internal float Next,Deadline;
            internal void Cancel() {Pending=0;Model=null;}
            internal bool Ready(int id,float now)
            {
                float time;
                return now>=Next && (Pending!=0?Pending==id && now<=Deadline:
                    !until.TryGetValue(id,out time) || now>=time);
            }
            internal void Accepted(int id,string model,float now)
            {
                until[id]=now+32;
                if(Pending!=0) {Cancel();Next=now+4;return;}
                Pending=id;Model=model;Next=now+1.3f;Deadline=now+5;
            }
        }
        readonly Salvo salvo=new Salvo();
        void CounterAttack(SubmarinePlatform p)
        {
            if(!Submerged(p.Surfaced,p.Depth) || !p.Ready || p.ManualHelm)
            {salvo.Cancel();return;}
            float now=Time.time;
            if(now<salvo.Next) return;
            if(now>salvo.Deadline) salvo.Cancel();
            var driver=AcousticDriver.Instance;
            var c=driver?driver.CarrierOf(p.Ship):null;
            if(c==null || c.Own==null) {salvo.Cancel();return;}
            var here=p.transform.position.ToGlobalPosition();
            double nearest=double.PositiveInfinity;
            Track best=null;
            string model=null;
            foreach(var t in c.Own.Tracks)
            {
                if(!salvo.Ready(t.Id,now)) continue;
                double distance=TrackStoreCard.Distance(t.X-here.x,t.Z-here.z);
                if(distance>=nearest) continue;
                var choice=Response(t,distance);
                if(choice==null || salvo.Pending!=0 && choice!=salvo.Model) continue;
                var stock=p.Stores.Find(StoreBay.Magazine,choice);
                var rack=choice=="HT-533"?p.Tubes:p.HeavyTubes;
                if(stock==null || stock.Count<(salvo.Pending==0?2:1) || rack==null || !rack.CanUse(stock) ||
                    !b.Planes.CanUse(choice=="HT-533"?0:4)) continue;
                nearest=distance;best=t;model=choice;
            }
            if(best==null) {salvo.Cancel();return;}
            if(TorpedoRun.TryLaunchForAI(p,model,best.Id)) salvo.Accepted(best.Id,model,now);
        }

        internal static bool Committed(bool requested,bool valid,bool emergency)
        {
            return requested && valid && !emergency;
        }
        internal void Tick()
        {
            // Sensor updates have their own clock. StandDown resets the decision clock.
            if(b.Damage!=null) RefreshTracks();
            if(b.IsPlayerControlled) {StandDown();return;}
            AutonomousTick();
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void AutonomousTick()
        {
            if(b.Dead || Time.time<next) return;
            next=Time.time+.15f;
            var p=b.Boat;
            if(!p.Ship.NetworkHQ) return;
            CounterAttack(p);
            NuclearStand=false;
            nuclear.Clear();
            Vector3 away=Vector3.zero;
            float earliest=float.PositiveInfinity;
            float sprint=0;
            int incoming=0;
            float fastest=0;
            foreach(var u in Tracks)
            {
                if(!u || u.disabled) continue;
                if(u is Missile && b.PD.Inbound(u))
                {
                    float kt=NuclearYield((Missile)u);
                    if(kt>0)
                    {
                        nuclear.Add(u);
                        Vector3 delta=u.transform.position-b.transform.position;
                        float tti=EstimateTimeToImpact(delta,K99BPointDefence.Velocity(u)-p.Ship.rb.velocity,u.speed);
                        // Orders measure keel depth. Compare available travel and current immersion from the same datum.
                        float required=RequiredNuclearEvadeTime(kt,Math.Max(0,b.Depth),p.MaxOrderDepth()-p.SurfacedDraft,
                            b.Deploy,b.Assembly,b.Drones.Sealed,b.Vls.Pending.Count,b.Rail.Elevation,
                            Math.Abs(p.SpeedKnots)*SubmarineSpecs.KnotsToMps,PlatformConfiguration.RatesFor(p.Spec).CrashDive,
                            p.Spec.MaxSubmergedKnots*SubmarineSpecs.KnotsToMps);
                        NuclearStand|=!ShouldEvadeNuclear(!p.Surfaced && b.Depth>=15,tti,required);
                        sprint=Math.Max(sprint,Math.Min(tti,required));
                        if(tti<earliest) {earliest=tti;away=-delta;}
                    }
                    else if(K99BPointDefence.Classify(u)==K99BPointDefence.Kind.Missile)
                    {
                        incoming++;
                        fastest=Math.Max(fastest,Math.Max(u.speed,K99BPointDefence.Velocity(u).magnitude));
                    }
                }
            }
            if(!p.AiHelm) p.SetAiHelm(true);
            if(NuclearStand) {nuclearSprintUntil=0;StandAndDefend();return;}
            if(nuclear.Count!=0)
            {
                relocationHeading=away.x==0 && away.z==0?p.HeadingDeg:Mathf.Atan2(away.x,away.z)*Mathf.Rad2Deg;
                nuclearSprintUntil=Time.time+sprint;
                NuclearDive();
                return;
            }
            // Lowering the mast can remove the entire picture before the hull clears.
            // Finish only the timed manoeuvre, without resolving any hidden unit.
            if(!livePicture && Evading && Time.time<nuclearSprintUntil) {NuclearDive();return;}
            nuclearSprintUntil=0;
            // All ballistic contacts were assessed above, including unlabelled guidance bodies.
            if(Evade(incoming,false,fastest)) return;
            var aircraft=Tracks.OfType<Aircraft>().Where(u=>u && !u.disabled && !u.IsLanded() && Distance(u)<=50000)
                .OrderBy(u=>AirPriority(u.radarAlt)).FirstOrDefault();
            restoring=!b.Damage.RailgunDestroyed && b.Damage.RailgunIntegrity01<(restoring?.75f:.4f) &&
                incoming==0 && b.Rail.Frame==0 && !b.Rail.Charging && !b.Rail.FireRequested;
            if(restoring) {b.Fortress=false;b.Rail.ClearTarget();return;}
            if(!Committed(b.Rail.FireRequested,b.Rail.Designated,Evading))
            {
                if(DamageControl() || HuntResponse(aircraft)) return;
                p.CrashDive=false;
                Command(aircraft,incoming);
            }
            if(b.Active)
                foreach(var u in Tracks) if(u is Aircraft || u is Missile) b.Vls.Reserve(u);
            if(aircraft && b.Drones.Mode==K99BDroneCatapult.Command.Auto) b.Drones.Request(aircraft);
        }
        float Distance(Unit u) {return Vector3.Distance(u.transform.position,b.Model.position);}
    }
}
