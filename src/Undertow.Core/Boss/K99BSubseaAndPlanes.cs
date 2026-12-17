using System;
using UnityEngine;
using Undertow.Platform;

namespace Undertow.Boss
{
    internal sealed class K99BSubseaAndPlanes
    {
        readonly K99BBossController b;
        internal static Vector3 JetOutlet(int side)
        {
            return new Vector3(side==0?-9.2f:9.2f,-6,-121);
        }
        internal float Bow=1,Stern=1;
        internal bool Silent {get{return b.Boat.SilentRunning;} set{b.Boat.SilentRunning=value;}}
        internal float Fairlead,DecoyDoor,RemoteTow;
        internal static float DoorStep(float open,float progress,bool deploying,float dt)
        {
            if(progress>0) return 1;
            return Mathf.MoveTowards(open,deploying?1:0,dt/.8f);
        }
        internal static bool ArrayChannel(string name)
        {
            return name=="DEF_TowDrogue" || name=="DEF_TowWinch_Drum";
        }
        internal float Authority {get{return (.45f+.55f*Math.Min(Bow,Stern))*(b.Damage.Alive("twin_stern")?1:.4f);}}
        internal float Margin {get{return Stowed?2.5f:0;}}
        internal static float NoiseDelta(bool stowed) {return stowed?-8:0;}
        internal float Noise {get{return NoiseDelta(Stowed);}}
        internal bool Stowed {get{return Bow==0 && Stern==0 && b.Damage.Alive("bow") && b.Damage.Alive("twin_stern");}}
        readonly string[] masts={"Periscope","ESM","Comms","NavRadar"};
        internal static readonly MastKind[] RoofKinds={MastKind.Periscope,MastKind.Esm,MastKind.Comms,MastKind.Radar};
        readonly float[] tubes=new float[10];
        readonly string[] names=new string[10];
        float cm;
        internal K99BSubseaAndPlanes(K99BBossController boss)
        {
            b=boss;
            var heads=new Transform[MastSet.Count];
            for(int i=0;i<RoofKinds.Length;i++) heads[(int)RoofKinds[i]]=b.Rig["HP_Mast_"+masts[i]];
            b.Boat.Masts.RoofHeads=heads;
            for(int i=0;i<10;i++) names[i]=(string)b.Rig.Manifest.Data["tube_slots"]["T"+(i+1)];
        }
        internal bool CanUse(int i) {return i>=0 && i<10 && b.Damage!=null && b.Damage.Alive(i<4?"torp_waist":"torp_bow");}
        internal Transform Mouth(int i) {return b.Rig[names[i]];}
        internal void Pulse(int i) {tubes[i]=1;}
        internal byte DoorFrame(int i) {return (byte)Math.Round(tubes[i]);}
        internal void ReceiveDoor(int i,byte frame)
        {
            if(frame>0 && frame<=108) tubes[i]=frame;
            else if(tubes[i]>0) tubes[i]=108; // sample the fully closed pose once
        }
        internal void Countermeasure() {cm=1;}
        internal static bool Retract(bool request,float depth,float knots,bool emergency)
        {
            return request && depth>=12 && Math.Abs(knots)<=14 && !emergency;
        }
        internal void Tick(float dt)
        {
            var p=b.Boat;
            var a=b.Rig;
            if(p.Ship.IsServer)
            {
                float want=Retract(Silent,b.Depth,p.SpeedKnots,p.EmergencyBlow || p.CrashDive ||
                    p.OrderedDepth<=p.SurfacedDraft || (p.Defense!=null && p.Defense.ThreatCount>0))?0:1;
                if(b.Damage.Alive("bow")) Bow=Mathf.MoveTowards(Bow,want,dt/3.5f);
                if(b.Damage.Alive("twin_stern")) Stern=Mathf.MoveTowards(Stern,want,dt/3.5f);
                if(!b.Damage.Alive("sail")) p.Masts.LowerAll();
                if(p.TowArray!=null && !b.Damage.Alive("tow_array")) p.TowArray.Recall();
            }
            // Clip 14 owns translation. Once extended, play the paired blade and collar
            // rotations from clip 2, without retracting the planes on Fortress exit.
            a.Planes(Bow,Stern,b.Deploy);
            a.Sample(1,1+Time.time*30%59,n=>n.StartsWith("DEF_Rotor"));
            for(int i=0;i<4;i++)
            {
                string name=masts[i];
                float rise=b.EffectiveSailFrame>=99.5f?p.Masts.Position(RoofKinds[i]):0f;
                a.Sample(11,1+89*rise,n=>n.Contains("_"+name+"_"));
            }
            for(int i=0;i<tubes.Length;i++) if(tubes[i]>0)
            {
                string shutter="DEF_Shutter_T"+names[i].Substring(7);
                a.Sample(8,tubes[i],n=>n==shutter);
                tubes[i]=tubes[i]>=108?0:Mathf.Min(108,tubes[i]+30*dt);
            }
            if(cm>0)
            {
                a.Zone(9,cm,"cm_port"); a.Zone(9,cm,"cm_stbd");
                cm=cm>=60?0:Mathf.Min(60,cm+30*dt);
            }
            if(p.TowArray!=null)
            {
                if(p.Ship.IsServer)
                {
                    Fairlead=DoorStep(Fairlead,p.TowArray.Progress,p.TowArray.State==TowArrayState.Deploying,dt);
                }
                float progress=p.Ship.IsServer?p.TowArray.Progress:RemoteTow;
                a.Sample(10,16+104*progress,ArrayChannel);
                a.Sample(10,1+15*Fairlead,n=>n=="DEF_TowFairlead_Door");
            }
            if(p.Ship.IsServer)
                DecoyDoor=Mathf.MoveTowards(DecoyDoor,p.Defense!=null && p.Defense.HasActive("TD-1")?1:0,dt/.8f);
            a.Sample(16,1+11*DecoyDoor,n=>n=="DEF_Door_TD1");
        }
    }
}
