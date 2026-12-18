using System;
using UnityEngine;
using Undertow.Content;
using Undertow.Ocean;

namespace Undertow.Boss
{
    // Disabled platforms stop observing keel depth. Measure the wreck directly.
    internal sealed class K99BDeathSequence
    {
        readonly K99BBossController b;
        readonly float heading,side;
        readonly Quaternion initial;
        float time,bubbles;
        int bay;
        internal bool crushed;
        internal float Age {get{return time;}}
        internal void CatchUp(float age,bool collapse,bool initialSnapshot=false)
        {
            if(age>time && age<86400) time=age;
            if(initialSnapshot && collapse){
                crushed=true;
                bay=events.Length;
                b.Battle.SnapCrush();
            }else if(collapse && !crushed) Collapse();
            b.Battle.Pose(time,crushed,side);
        }
        void Collapse()
        {
            crushed=true;
            if(Application.isBatchMode)return;
            var p=b.Model.position;
            b.Audio.Cue("boss_death_implosion");
            b.Battle.Scatter(p,44);
            OrdnanceEffects.SubmergedBlast(p,5);
            OrdnanceEffects.ShockRing(p,Vector3.up,125);
            for(int i=-4;i<=4;i++) OrdnanceEffects.Bubbles(b.Model.TransformPoint(0,0,i*18),Vector3.up);
        }
        float publish;
        static readonly float[] events={0,.36f,1.1f,1.65f,2.48f,3.1f,3.68f,4.32f};
        static readonly float[] station={62,-34,26,-70,77,-12,-48,8};
        internal static float Fall(float age)
        {
            return 1.5f+11*Math.Min(1,Math.Max(0,(age-3)/8));
        }
        internal static bool Crush(float age,float depth,bool spent)
        {
            return !spent && age>=4.5f && depth>=108;
        }
        internal K99BDeathSequence(K99BBossController boss)
        {
            b=boss;
            heading=b.transform.eulerAngles.y;
            initial=b.transform.rotation;
            side=(b.Boat.Ship.NetId&1)==0?1:-1;
            if(b.Boat.Ship.LocalSim)
            {
                var rb=b.Boat.Ship.rb;
                if(!rb.isKinematic)
                {
                    rb.linearVelocity=Vector3.zero;
                    rb.angularVelocity=Vector3.zero;
                }
                // Hand off to a one-way wreck pose. Native water jobs cannot
                // re-float the disabled donor between fixed steps.
                rb.isKinematic=true;
            }
            b.Audio.Cue("boss_death_tear");
            b.Battle.Tear();
        }
        internal void Tick(float dt)
        {
            time+=dt;
            b.Boat.EmergencyBlow=false;
            b.Fortress=false;
            var p=b.Model.position;
            float depth=Datum.LocalSeaY-p.y;
            if(b.Boat.Ship.LocalSim)
            {
                var rb=b.Boat.Ship.rb;
                var gp=p.ToGlobalPosition();
                float floor=WaterColumn.DepthAt(gp.x,gp.z);
                float list=Mathf.SmoothStep(0,1,(time-3)/11);
                float clearance=13+49*list;
                if(floor<90) clearance=Mathf.Min(clearance,Mathf.Max(4,floor*.45f));
                float sink=Mathf.Min(dt*Fall(time),Mathf.Max(0,floor-clearance-depth));
                rb.MovePosition(rb.position+Vector3.down*sink);
                rb.MoveRotation(Quaternion.Slerp(initial,Quaternion.Euler(23,heading,side*36),list));
            }
            if(b.Boat.Ship.IsServer){
                if(Crush(time,depth,crushed)){ Collapse();publish=0; }
                if(time>=publish && Helm.HelmStation.Instance && Helm.HelmStation.Instance.Network!=null){
                    publish=time+(time<16?.5f:4);
                    Helm.HelmStation.Instance.Network.PublishBoss(b);
                }
            }
            if(Application.isBatchMode) return;
            b.Battle.Pose(time,crushed,side);
            while(bay<events.Length && time>=events[bay])
            {
                if(bay==1) b.Audio.Cue("boss_death_cookoff");
                bool magazine=bay==1 && b.Damage.Cooked;
                var at=magazine?b.Rig["HP_Weakpoint_Autoloader"].position:
                    b.Model.TransformPoint(new Vector3((bay%2==0?1:-1)*9,4,station[bay]));
                OrdnanceEffects.WreckBurst(at,magazine?2.6f:1);
                bay++;
            }
            if(time>3 && time<19 && time>=bubbles)
            {
                bubbles=time+.24f;
                OrdnanceEffects.Bubbles(b.Model.TransformPoint(0,2,75*Mathf.Sin(time*4)),Vector3.up);
            }

        }
    }
}
