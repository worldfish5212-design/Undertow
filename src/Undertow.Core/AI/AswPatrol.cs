using System;
using UnityEngine;
using Undertow.Acoustics;
using Undertow.Content;
using Undertow.Stores;
using Undertow.Tracks;

namespace Undertow.AI
{
    public sealed partial class AswAircraftAI
    {
        public AirMission Mission { get; private set; }
        public int ActiveBuoys { get; private set; }
        public int Dips { get; private set; }
        internal TorpedoRun LastRun;
        internal bool HasLeg, Hovering;
        internal GlobalPosition Leg;
        internal float Height { get { return kit.Height; } }
        bool sounded, onStation, hasSearchPoint;
        float stationTime, wetSince=-1, extendUntil, legExpires;
        GlobalPosition searchPoint, hoverPoint;
        int legIndex;
        Vector3 outbound;

        internal static bool Candidate(Track t,double now)
        {
            if(t==null || t.Dropped || t.Empty || t.Iff==TrackIff.Friendly || t.Iff==TrackIff.Neutral ||
                now-t.Updated>100 || t.Expendable || t.TorpedoBand || t.Class==TrackClass.NotSubmarine) return false;
            return AswSurfaceAI.SubContact(t) || SubmarineTacticalAI.IsSubmarine(t) ||
                t.Solution==TrackSolution.AreaCue || (t.Kind==SourceKind.Unknown && t.Lines.Count>0);
        }

        internal static bool Fireable(Track t,double now)
        {
            if(!Candidate(t,now))return false;
            return now-t.MadTime<=TacticalAiLogic.AirMadFreshSec ||
                (now-t.LastRange<45 && (Confirmed(t) || (SubmarineTacticalAI.IsSubmarine(t) &&
                t.DirectFix && TrackDesignator.CanFireTrack(t))));
        }

        bool Assigned(Track t,double distance2)
        {
            // Do not recall the entire screen for one contact. Ignore crews
            // without weapons when the picture already has a firing solution.
            bool firing=Fireable(t,driver.World.Now);
            if(firing && !Armed())return false;
            foreach(var other in Live.Values)
            {
                if(!other || other==this || !other.Active || !other.aircraft || other.aircraft.disabled ||
                    other.kit.Side!=kit.Side || other.kit.Height<12 || other.aircraft.Player ||
                    other.aircraft.NetworkplayerRef.Valid() || (firing && !other.Armed()))continue;
                double dx=other.kit.X-t.X,dz=other.kit.Z-t.Z;
                if(dx*dx+dz*dz<distance2*.85)return false;
            }
            return true;
        }

        bool Armed()
        {
            return TacticalAiLogic.ChooseAirAswWeapon(0,30,true,false,stockOf)!=null;
        }

        GlobalPosition Intercept(Track t)
        {
            float x=(float)t.X,z=(float)t.Z;
            if(t.Solution==TrackSolution.Wedge && t.Lines.Count>0)
            {
                var line=t.Lines[t.Lines.Count-1];
                float bearing=line.Bearing*Mathf.Deg2Rad;
                float range=Mathf.Min(3000,line.MaxRange*.4f);
                x=(float)line.Sx+Mathf.Sin(bearing)*range;
                z=(float)line.Sz+Mathf.Cos(bearing)*range;
            }
            else if(t.HasMotion)
            {
                float lead=t.SpeedKnots*AcousticModel.KnotsToMps*Mathf.Clamp(Mathf.Sqrt(2*kit.Height/9.81f)+8,8,25);
                x+=lead*Mathf.Sin(t.CourseDeg*Mathf.Deg2Rad);
                z+=lead*Mathf.Cos(t.CourseDeg*Mathf.Deg2Rad);
            }
            return new GlobalPosition(x,0,z);
        }

        Vector3 Here { get { return new Vector3((float)kit.X,0,(float)kit.Z); } }
        Vector3 Forward { get { return Vector3.ProjectOnPlane(aircraft.transform.forward,Vector3.up).normalized; } }

        void NextLeg()
        {
            Vector3 origin=Here, course=Forward;
            float best=30000;
            // Screen ahead of a friendly group when one is nearby.
            foreach(var unit in UnitRegistry.allUnits)
            {
                var ship=unit as Ship;
                if(!ship || ship.disabled || ship.NetworkHQ!=aircraft.NetworkHQ || ship.GetComponent<Platform.SubmarinePlatform>())continue;
                Vector3 p=ship.GlobalPosition().AsVector3();p.y=0;
                float cost=Vector3.Distance(p,Here)*(ship.definition.jsonKey.Contains("Carrier")?.55f:1);
                if((legIndex==0 && kit.WaterDepth>80) || cost>=best)continue;
                best=cost;
                origin=p+ship.transform.forward*4000;origin.y=0;
                course=Vector3.Cross(Vector3.up,ship.transform.forward).normalized;
            }
            bool dip=kit.Dip!=null;
            float length=dip?2450:7200;
            float turn=(legIndex++%2==0?1:-1);
            if(best<30000)course*=turn;
            else if(legIndex>1)course=Quaternion.Euler(0,turn*110,0)*course;
            // Sample both the end and the midpoint. Expand seaward from inland bases.
            for(int i=0;i<48;i++)
            {
                var v=Quaternion.Euler(0,(i%2==0?1:-1)*((i+1)%16/2)*22.5f,0)*course;
                var p=origin+v*(length+(i/16)*8500);
                var mid=(Here+p)*.5f;
                if(!(driver.WaterDepth(p.x,p.z)>80) || (kit.WaterDepth>30 && !(driver.WaterDepth(mid.x,mid.z)>30)))continue;
                searchPoint=new GlobalPosition(p.x,0,p.z);
                hasSearchPoint=true;
                legExpires=Time.time+60+Vector3.Distance(Here,p)/(dip?28:53);
                return;
            }
            hasSearchPoint=false;
        }

        void Plan(bool contact,bool attack)
        {
            HasLeg=false;
            Hovering=false;
            bool helo=kit.Dip!=null;
            bool wet=helo && kit.Dip.State!=DipState.Stowed && kit.Dip.State!=DipState.Lost;
            if(!wet && kit.BuoysLeft==0 && !Armed() && (!helo || kit.Dip.State==DipState.Lost))
            { Mission=AirMission.Winchester;return; }
            if(!contact && (!hasSearchPoint || Time.time>legExpires ||
                (!helo && (searchPoint.AsVector3()-Here).magnitude<700))) NextLeg();
            if(!hasSearchPoint && !contact && !wet)return;
            Leg=contact?NavDatum:searchPoint;
            HasLeg=true;
            float distance=(Leg.AsVector3()-Here).magnitude;
            Mission=attack?AirMission.AttackRun:contact?AirMission.Localize:AirMission.Search;
            if(!helo)
            {
                if(attack && Time.time>=extendUntil && distance<1850 && Vector3.Dot((Leg.AsVector3()-Here).normalized,Forward)<.38f)
                {
                    outbound=Forward;
                    extendUntil=Time.time+39;
                }
                if(Time.time<extendUntil)
                {
                    Mission=AirMission.Extend;
                    var ahead=Here+outbound*3400;
                    Leg=new GlobalPosition(ahead.x,0,ahead.z);
                }
                Leg.y=attack || Mission==AirMission.Extend ? 218 : contact && kit.Mad!=null && distance<5200 && kit.WaterDepth>30 ? 48:330;
                return;
            }

            if(!onStation && distance<1330)
            {
                hoverPoint=Leg;
                stationTime=Time.time;
                onStation=true;
            }
            if(onStation && !wet && (kit.GroundKnots>13 || kit.Height>DippingSonar.EnterHeight))stationTime=Time.time;
            bool depart=onStation && ((!contact && Time.time-stationTime>44) ||
                (contact && (hoverPoint.AsVector3()-Leg.AsVector3()).magnitude>(attack?1700:2800)) ||
                (Time.time-stationTime>85 && !attack));
            if(depart && !wet)
            {
                onStation=false;
                hasSearchPoint=false;
            }
            if(onStation || wet)
            {
                Hovering=true;
                Leg=hoverPoint;
                Leg.y=26;
                if(depart)Mission=AirMission.Recover;
                else if(!attack)Mission=AirMission.Dip;
            }
            else
            {
                if(!contact)Mission=AirMission.Sprint;
                Leg.y=distance<2250?36:85;
            }
        }

        internal static bool InEnvelope(string model,float height,float speed,float range,float cosine)
        {
            if(height<12 || range<0 || !(cosine>=-1))return false;
            if(model=="LT-324G")return cosine>.84f && range>=220 && range<=Mathf.Min(8500,5*height+820);
            if(model=="LT-324")return (speed<9 && range<1800) || (range<1300 && cosine>.6f);
            float release=speed*Mathf.Sqrt(2*height/9.81f);
            return height<=450 && Mathf.Abs(range-release)<Mathf.Max(35,speed*.42f) && (speed<8 || cosine>.97f);
        }

        bool ReleaseWindow(string model,GlobalPosition goal,float range)
        {
            if(Time.time<extendUntil || !(driver.WaterDepth(goal.x,goal.z)>10))return false;
            var delta=goal.AsVector3()-Here;delta.y=0;
            if(AirStoreFittings.IsDepthCharge(model))
            {
                if(kit.Height>450 || range>900 || !aircraft.rb)return false;
                var from=Here;from.y=kit.Height;
                float x,z,t;
                if(!OrdnanceMotion.PredictBallisticWaterImpact(from,aircraft.rb.linearVelocity-Vector3.up*2.45f,
                    TorpedoRun.AirDropDrag(model,kit.Height),out x,out z,out t))return false;
                float miss=Mathf.Max(32,kit.SpeedKmh/3.6f*.42f);
                return (new Vector3(x,0,z)-Here-delta).sqrMagnitude<miss*miss;
            }
            return InEnvelope(model,kit.Height,kit.SpeedKmh/3.6f,delta.magnitude,Vector3.Dot(delta.normalized,Forward));
        }
    }
}
