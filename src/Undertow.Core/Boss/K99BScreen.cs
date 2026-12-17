using System;
using UnityEngine;
using Undertow.Acoustics;
using Undertow.Content;
using Undertow.Platform;
using Undertow.Stores;

namespace Undertow.Boss
{
    // Only the server advances the charge and resolves the burst.
    internal sealed class K99BScreen
    {
        readonly K99BBossController b;
        internal const float Cooldown=45, Duration=2, SilentDb=-11, Radius=2000;
        internal const float ChargeDuration = 1.60f;
        internal float Charge;
        internal bool Charging {get{return Charge>0f && !b.Dead;}}
        K99BShockPulseFx telegraph;
        internal float Wait,Threat;
        float next;
        internal GlobalPosition Origin;
        internal bool Active {get{return Wait>Cooldown-Duration && b && !b.Dead;}}
        internal K99BScreen(K99BBossController owner) {b=owner;}
        internal static float Modifier(bool quiet) {return quiet?(float)Math.Pow(10,SilentDb/40):1;}
        internal float ReturnScale()
        {
            if(!b || b.Dead || b.Boat.Surfaced) return 1;
            return Modifier(b.Boat.SilentRunning && Math.Abs(b.Boat.SpeedKnots)<=8);
        }
        internal void Hunted() {if(b && !b.Dead && b.Boat.Ship.IsServer) Threat=35;}
        internal static int PulseEffect(double squared,bool hostile,bool torpedo)
        {
            if(!hostile || squared>Radius*Radius) return 0;
            return !torpedo || squared<600*600?2:1;
        }
        internal static float Overload(double squared,bool dipping)
        {
            return squared<=Radius*Radius?(dipping?15:0):squared<=3000*3000?6:0;
        }
        static double Range2(Vector3 at,double x,double z)
        {
            double dx=x-at.x,dz=z-at.z;
            return dx*dx+dz*dz;
        }
        bool Nearby(AcousticDriver d,int side,Vector3 at)
        {
            var live=OrdnanceTracker.Live;
            for(int i=0;i<live.Count;i++)
            {
                var e=live[i];
                if(e.Run && e.Run.AcousticHoming && CountermeasureEntity.Hostile(b.Boat.Ship.NetworkHQ,side,e) &&
                    (e.Run.WeaponPosition-at).sqrMagnitude<=1800*1800) return true;
            }
            if(d.Buoys!=null)
                foreach(var buoy in d.Buoys.Buoys)
                    if(buoy.Side>=0 && buoy.Side!=side && buoy.State!=BuoyState.Spent &&
                        Range2(at,buoy.X,buoy.Z)<=Radius*Radius) return true;
            return false;
        }
        internal static bool Advance(ref float elapsed,float dt,bool dead)
        {
            if(dead || elapsed<=0) {elapsed=0;return false;}
            elapsed+=dt;
            if(elapsed<ChargeDuration) return false;
            elapsed=0;
            return true;
        }
        internal void Cancel()
        {
            Charge=0;
            if(b.Audio!=null) b.Audio.StopPulseCharge();
            if(telegraph) UnityEngine.Object.Destroy(telegraph.gameObject);
            telegraph=null;
        }
        internal void PresentCharge()
        {
            if(Application.isBatchMode || !Charging || telegraph) return;
            float elapsed=Charge<=.0001f?0:Charge;
            if(b.Audio!=null) b.Audio.PulseCharge(elapsed);
            telegraph=K99BShockPulseFx.Charge(b.Model,elapsed);
        }
        internal void Tick(float dt)
        {
            Threat=Math.Max(0,Threat-dt);
            if(Charge>0)
            {
                bool dead=b.Dead;
                if(Advance(ref Charge,dt,dead)) Burst();
                else if(dead) Cancel();
                return;
            }
            Wait=Math.Max(0,Wait-dt);
            if(b.IsPlayerControlled || Wait>0 || Time.time<next || !K99BWave.Automatic.Value) return;
            next=Time.time+.1f;
            Trigger(false);
        }
        internal void Trigger(bool manual)
        {
            if(b.Dead || Charging || Wait>0 || !b.Boat.Ship.IsServer || !manual && b.IsPlayerControlled) return;
            var d=AcousticDriver.Instance;
            if(!d || d.World==null) return;
            int side=d.SideFor(b.Boat.Ship.NetworkHQ);
            var at=b.Boat.Ship.GlobalPosition().AsVector3();
            if(side<0 || !manual && !Nearby(d,side,at)) return;
            if(!manual) Threat=35;
            Charge=.0001f;
            Origin=b.Boat.Ship.GlobalPosition();
            PresentCharge();
            var h=Helm.HelmStation.Instance;
            if(h && h.Network!=null) h.Network.PublishFlight(b.Boat.Ship,0,K99BShell.FlightEvent.PulseCharge,Round.AP,Origin,Vector3.up,0);
        }
        void Burst()
        {
            var d=AcousticDriver.Instance;
            if(!d || d.World==null || !b.Boat.Ship.IsServer || b.Dead) {Cancel();return;}
            int side=d.SideFor(b.Boat.Ship.NetworkHQ);
            if(side<0) {Cancel();return;}
            Wait=Cooldown;
            Origin=b.Boat.Ship.GlobalPosition();
            var at=Origin.AsVector3();
            var live=OrdnanceTracker.Live;
            for(int i=live.Count-1;i>=0;i--)
            {
                var e=live[i];
                if(!e.Run || !e.Run.AcousticHoming) continue;
                int effect=PulseEffect((e.Run.WeaponPosition-at).sqrMagnitude,
                    CountermeasureEntity.Hostile(b.Boat.Ship.NetworkHQ,side,e),true);
                if(effect>0) e.Run.ShockPulse(b.Boat.Ship,effect==2);
            }
            if(d.Buoys!=null)
                for(int i=d.Buoys.Buoys.Count-1;i>=0;i--)
                {
                    var buoy=d.Buoys.Buoys[i];
                    if(buoy.State==BuoyState.Spent || PulseEffect(Range2(at,buoy.X,buoy.Z),
                        buoy.Side>=0 && buoy.Side!=side,false)==0) continue;
                    d.Buoys.Shatter(d.World,i);
                    if(!Application.isBatchMode) OrdnanceEffects.Splash(
                        new GlobalPosition((float)buoy.X,Datum.SeaLevel.y,(float)buoy.Z).ToLocalPosition(),.6f);
                }
            foreach(var s in d.World.Sensors)
                if(s.Side>=0 && s.Side!=side)
                    d.World.Overload(s,Overload(Range2(at,s.X,s.Z),s.Spec.Kind==SensorKind.DippingSonar));
            Present();
            var h=Helm.HelmStation.Instance;
            if(h && h.Network!=null) h.Network.PublishFlight(b.Boat.Ship,0,K99BShell.FlightEvent.Pulse,Round.AP,Origin,Vector3.up,0);
        }
        internal void Present()
        {
            Cancel();
            if(Application.isBatchMode) return;
            K99BShockPulseFx.Play(Origin.ToLocalPosition());
            if(b.Audio!=null) b.Audio.Pulse();
        }
        internal static void Splash(Vector3 at,Unit sender)
        {
            foreach(var p in SubmarineRegistry.All)
                if(p && p.Fortress && p.Fortress.Screen!=null && sender && p.Ship.NetworkHQ!=sender.NetworkHQ &&
                    (p.transform.position-at).sqrMagnitude<900*900) p.Fortress.Screen.Hunted();
        }
    }
}
