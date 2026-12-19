using System;
using UnityEngine;

namespace Undertow.Stores
{
    public enum TorpedoSearchMode { ExpandingSpiral, SovietSerpentine }

    public static class TorpedoSearchPattern
    {
        public const float InitialRadiusM=180, RadiusGrowthPerLoopM=480;

        public static TorpedoSearchMode Select(string model,string key,TorpedoSearchMode? choice=null)
        {
            if(choice.HasValue) return choice.Value;
            if(model!="RDT-22" && model!="AShM-300T") return TorpedoSearchMode.ExpandingSpiral;
            return DefaultForFaction(key);
        }

        internal static string Faction(Unit unit)
        {
            var hq=unit ? unit.NetworkHQ : null;
            return hq && hq.faction ? hq.faction.factionTag : null;
        }

        // Each launcher retains its own selection. In-flight stores snapshot it at release.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Unit,Preference> preferences=
            new System.Runtime.CompilerServices.ConditionalWeakTable<Unit,Preference>();
        sealed class Preference { public TorpedoSearchMode? Value; public Preference(){} }
        internal static TorpedoSearchMode For(Unit unit,string model)
        {
            Preference p;
            return Select(model,Faction(unit),unit && preferences.TryGetValue(unit,out p) ? p.Value : null);
        }
        internal static void Toggle(Unit unit,string model)
        {
            preferences.GetOrCreateValue(unit).Value=For(unit,model)==TorpedoSearchMode.ExpandingSpiral
                ? TorpedoSearchMode.SovietSerpentine : TorpedoSearchMode.ExpandingSpiral;
        }

        static TorpedoSearchMode DefaultForFaction(string key)
        {
            string name=(key??"").ToUpperInvariant();
            return name.Contains("PRIMEVA") || name.Contains("PALA")
                ? TorpedoSearchMode.SovietSerpentine : TorpedoSearchMode.ExpandingSpiral;
        }
    }

    public sealed class TorpedoSearchState
    {
        readonly TorpedoSearchMode mode;
        Vector3 origin, forward, right, target;
        double theta;
        int leg;
        float lateral, advance=450;
        bool detour;
        float best=float.PositiveInfinity, stalledDistance;
        Vector3 previous;
        public Vector3 Target { get { return target; } }

        public TorpedoSearchState(TorpedoSearchMode mode,Vector3 origin,Vector3 heading)
        {
            this.mode=mode;
            this.origin=origin;
            heading.y=0;
            forward=heading.sqrMagnitude<.001f ? Vector3.forward : heading.normalized;
            right=new Vector3(forward.z,0,-forward.x);
            SetTarget();
        }

        bool Spiral { get { return mode==TorpedoSearchMode.ExpandingSpiral; } }
        double Radius { get { return TorpedoSearchPattern.InitialRadiusM+
            TorpedoSearchPattern.RadiusGrowthPerLoopM*theta/(2*Math.PI); } }

        void SetTarget()
        {
            best=float.PositiveInfinity;
            stalledDistance=0;
            target=Spiral ? origin+(float)Radius*((float)Math.Cos(theta)*forward+(float)Math.Sin(theta)*right)
                          : origin+advance*forward+lateral*right;
        }

        void Next()
        {
            if(Spiral) theta+=120/Radius;
            else if((++leg&1)==1) lateral=(leg&2)==0 ? 600 : -600;
            else advance+=520;
            SetTarget();
        }

        static bool Blocked(Vector3 p,Vector3 delta,Func<float,float,float> depth)
        {
            float length=delta.magnitude;
            if(depth(p.x+delta.x,p.z+delta.z)<12) return true;
            for(float d=40;d<length && d<=200;d+=40)
            {
                Vector3 sample=p+delta*(d/length);
                if(depth(sample.x,sample.z)<12) return true;
            }
            return false;
        }

        public Vector3 Step(Vector3 position,float y,Func<float,float,float> waterDepthAt=null)
        {
            float capture=Spiral ? 140 : 95;
            position.y=origin.y;
            float distance=(target-position).magnitude;
            if(distance<best){ best=distance; stalledDistance=0; }
            else stalledDistance+=(position-previous).magnitude;
            previous=position;
            // A deflected swimmer can orbit a missed waypoint. Count actual travel, never elapsed time.
            if(stalledDistance>320){ detour=false; Next(); }
            for(int i=0;i<64;i++)
            {
                Vector3 delta=target-position;
                if(delta.sqrMagnitude<=capture*capture)
                {
                    if(detour) { detour=false; SetTarget(); }
                    else Next();
                    continue;
                }
                if(waterDepthAt==null || !Blocked(position,delta,waterDepthAt)) break;
                detour=false;
                if(Spiral) Next();
                else if((leg&1)==1)
                {
                    lateral=Vector3.Dot(position-origin,right);
                    Next();
                }
                else
                {
                    forward=-forward;
                    origin=position-right*lateral;
                    advance=520;
                    SetTarget();
                }
                // Avoid a chord across land after skipping an obstructed arc.
                if(i==63)
                {
                    for(int k=0;k<16;k++)
                    {
                        double a=k*Math.PI/8;
                        Vector3 escape=240*((float)Math.Cos(a)*forward+(float)Math.Sin(a)*right);
                        if(Blocked(position,escape,waterDepthAt)) continue;
                        target=position+escape;
                        detour=true;
                        break;
                    }
                }
            }
            return new Vector3(target.x,y,target.z);
        }
    }
}
