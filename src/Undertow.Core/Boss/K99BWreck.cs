using System.Collections.Generic;
using UnityEngine;
using Undertow.Content;
using Undertow.Ocean;

namespace Undertow.Boss
{
    internal sealed class K99BWreck
    {
        readonly K99BBossController b;
        readonly List<ParticleSystem> smoke=new List<ParticleSystem>();
        readonly List<LineRenderer> arcs=new List<LineRenderer>();
        readonly MaterialPropertyBlock slag=new MaterialPropertyBlock();
        readonly List<KeyValuePair<Renderer,int>> embers=new List<KeyValuePair<Renderer,int>>();
        float next,until;
        internal K99BWreck(K99BBossController owner)
        {
            b=owner;
            var rig=b.Rig;
            K99BGlbLoader.EnsureWreck(rig);
            rig["SK_K99B_Lance_Assembly"].gameObject.SetActive(false);
            rig["SK_K99B_Barbette_Stage1_Only"].gameObject.SetActive(true);
            rig.StowShells();
            rig.Light("mag_glow",0);rig.Light("rad_heat",0);rig.Light("fcr_lock",0);
            for(int i=0;i<4;i++) rig.Wall(i,1);
            foreach(string name in new[]{"Wreck_Barbette_Gantry","Wreck_Railgun_Lance"})
            {
                var node=rig[name];node.gameObject.SetActive(true);
                var r=node.GetComponent<MeshRenderer>();
                var mats=r.sharedMaterials;
                for(int i=0;i<mats.Length;i++)
                    if(mats[i].name=="M_K99B_Wreck_Embers") embers.Add(new KeyValuePair<Renderer,int>(r,i));
            }
            if(Application.isBatchMode) return;
            foreach(string key in new[]{"Breech","Mid"})
            {
                var ps=OrdnanceEffects.Burst(rig["HP_Wreck_Smoke_"+key],"missile_smoke",-1,64,0,
                    .8f,1.6f,3,5,1.6f,3,12,.3f,-.12f,3,.74f);
                if(!ps) continue;
                ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
                var main=ps.main;main.loop=true;main.startColor=new Color(.09f,.08f,.075f);
                var emission=ps.emission;emission.SetBursts(new ParticleSystem.Burst[0]);emission.rateOverTime=11;
                smoke.Add(ps);
            }
            for(int i=1;i<=2;i++)
            {
                var arc=K99BRailgunFx.Line(rig["HP_Wreck_Spark_"+i],"Short circuit",Vector3.zero,Vector3.up,
                    .09f,.02f,Color.white*4,K99BRailgunFx.Ice*3);
                arc.positionCount=7;arc.enabled=false;arcs.Add(arc);
            }
        }
        internal void Restore()
        {
            Stop();
            foreach(var ps in smoke) if(ps) Object.Destroy(ps.gameObject);
            foreach(var arc in arcs) if(arc) Object.Destroy(arc.gameObject);
            var rig=b.Rig;
            foreach(string name in new[]{"Wreck_Barbette_Gantry","Wreck_Railgun_Lance","SK_K99B_Barbette_Stage1_Only"})
                rig[name].gameObject.SetActive(false);
            rig["SK_K99B_Lance_Assembly"].gameObject.SetActive(true);
        }
        internal void Stop()
        {
            foreach(var ps in smoke) if(ps) ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            foreach(var arc in arcs) arc.enabled=false;
        }
        internal void Tick()
        {
            b.Rig.Cradle(-4);
            bool dry=b.CanStayUp && b.Assembly>=240;
            foreach(var ps in smoke)
            {
                ps.transform.rotation=Quaternion.LookRotation(Vector3.up,b.Model.forward);
                if(dry && !ps.isPlaying) ps.Play();
                else if(!dry && ps.isPlaying) ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if(Time.time>=next)
            {
                next=Time.time+Random.Range(.45f,2.1f);until=Time.time+.11f;
            }
            foreach(var arc in arcs)
            {
                arc.enabled=dry && Time.time<until;
                if(arc.enabled)
                    for(int i=1;i<7;i++) arc.SetPosition(i,Vector3.up*(i*.22f)+Random.insideUnitSphere*.18f);
            }
            foreach(var slot in embers){
                bool clear=dry && slot.Key.bounds.min.y>Datum.LocalSeaY;
                slag.SetColor("_EmissionColor",clear?new Color(1,.18f,.02f)*(1.3f+.45f*Mathf.Sin(Time.time*3)):Color.black);
                slot.Key.SetPropertyBlock(slag,slot.Value);
            }
        }
    }
}
