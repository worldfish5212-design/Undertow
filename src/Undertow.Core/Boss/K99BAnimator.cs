using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Undertow.Boss
{
    internal sealed class K99BAnimator
    {
        internal readonly Dictionary<string,Transform> Nodes;
        internal readonly K99BManifest Manifest;
        internal readonly Dictionary<int,List<Channel>> Clips;
        internal readonly Dictionary<string,Material> Lights=new Dictionary<string,Material>();
        internal Transform this[string name] {get{return Nodes[name];}}
        internal K99BAnimator(K99BManifest m,Dictionary<string,Transform> nodes,Dictionary<int,List<Channel>> tracks)
        {
            Manifest=m; Nodes=nodes; Clips=tracks;
            foreach(var node in nodes.Values)
            {
                var r=node.GetComponent<SkinnedMeshRenderer>();
                if(!r) continue;
                var mats=r.sharedMaterials;
                for(int i=0;i<mats.Length;i++)
                {
                    var src=mats[i];
                    if(!src.name.EndsWith("LockGlow") && !src.name.EndsWith("RadiatorCore")) continue;
                    string key=src.name.EndsWith("LockGlow")?"fcr_lock":node.name.EndsWith("Autoloader")?"mag_glow":
                        // The fixed cores belong to the deck. The separate cooling skin only holds the vanes.
                        node.name=="SK_K99B_Deck_Fittings"?"rad_heat":null;
                    if(key==null) continue;
                    if(!Lights.ContainsKey(key)) Lights.Add(key,new Material(src){name=src.name});
                    mats[i]=Lights[key];
                }
                r.sharedMaterials=mats;
            }
            K99BManifest.Require(Lights.Count==3,"independent emission channels");
        }
        internal void Light(string key,float level)
        {
            Material mat;
            if(Lights.TryGetValue(key,out mat))
                mat.SetColor("_EmissionColor",(key=="fcr_lock"?new Color(1,.2f,.05f)*14:new Color(1,.24f,.025f)*6)*level);
        }
        internal sealed class Channel
        {
            internal readonly string Name,Path;
            readonly float[] times;
            readonly Vector4[] values;
            readonly bool step;
            internal int LastFrame {get{return (int)Math.Round(times[times.Length-1]*30);}}
            internal Channel(K99BGlbLoader loader,JToken target,JToken sampler)
            {
                Name=loader.Names[(int)target["node"]];
                Path=(string)target["path"];
                step=(string)sampler["interpolation"]=="STEP";
                int index=(int)sampler["input"];
                float[] cached;
                if(!loader.Times.TryGetValue(index,out cached))
                {
                    var t=loader.Read(index);
                    cached=new float[t.Count];
                    for(int i=0;i<t.Count;i++) cached[i]=t.F(i);
                    loader.Times.Add(index,cached);
                }
                times=cached;
                var v=loader.Read((int)sampler["output"]);
                K99BManifest.Require(times.Length==v.Count && (step || (string)sampler["interpolation"]=="LINEAR"),Name);
                values=new Vector4[v.Count];
                for(int i=0;i<v.Count;i++)
                    values[i]=new Vector4(v.F(i),v.F(i,1),v.F(i,2),v.Width==4?v.F(i,3):0);
            }
            static Quaternion Q(Vector4 v) {return new Quaternion(v.x,v.y,v.z,v.w).normalized;}
            internal Vector4 At(float frame)
            {
                float sec=frame/30;
                int hi=Array.BinarySearch(times,sec);
                if(hi>=0) return values[hi];
                hi=~hi;
                if(hi==0) return values[0];
                if(hi==times.Length) return values[hi-1];
                if(step || (Path=="scale" && (Name.StartsWith("DEF_DroneReloadCraft") || Name.StartsWith("DEF_InterceptorDrone"))))
                    return sec>=times[hi]-.000001f?values[hi]:values[hi-1];
                float u=(sec-times[hi-1])/(times[hi]-times[hi-1]);
                if(Path!="rotation") return Vector4.LerpUnclamped(values[hi-1],values[hi],u);
                // Managed shortest-arc interpolation also runs in the offline validator.
                var a=values[hi-1]; var b=values[hi];
                float dot=Vector4.Dot(a,b);
                if(dot<0){dot=-dot;b=-b;}
                if(dot>.9995f) return Vector4.LerpUnclamped(a,b,u).normalized;
                double theta=Math.Acos(dot);
                return (a*(float)Math.Sin((1-u)*theta)+b*(float)Math.Sin(u*theta)).normalized;
            }
            internal void Apply(Transform t,float frame)
            {
                var v=At(frame);
                if(Path=="rotation") t.localRotation=Q(v);
                else if(Path=="scale") t.localScale=v;
                else t.localPosition=v;
            }
        }
        internal void Sample(int clip,float frame,Predicate<string> mask=null)
        {
            foreach(var c in Clips[clip]) if(mask==null || mask(c.Name)) c.Apply(Nodes[c.Name],frame);
        }
        internal static string ShellName(Round kind)
        {
            return kind==Round.NUC?shellBones[0]:kind==Round.FLAK?shellBones[1]:shellBones[2];
        }
        internal void StowShells()
        {
            foreach(var name in shellBones) Nodes[name].localScale=Vector3.zero;
        }
        // Rev 15 retracts the bridge through f156. Advance the empty return
        // by three frames, easing back to the authored clock at f176. Keep
        // all parts in the same evaluated pose, including the breech locks.
        internal static float ReloadFrame(float frame)
        {
            if(frame<=150 || frame>=176) return frame;
            float t=frame<=155?(frame-150)/5:(176-frame)/21;
            return frame+3*t*t*(3-2*t);
        }
        // Use actual sampled frames (including reverse travel and replicated frame jumps).
        internal static bool LiftMoving(float sail,float spine)
        {
            return sail>1 && sail<160 || spine>=45 && spine<145;
        }
        internal void Assemble(float frame)
        {
            Sample(3,frame,n=>n!="DEF_Gun_Cradle" && Manifest.Zones[n]=="spine");
            if(frame<270) Cradle(K99BRailgun.DeployPitch(frame));
        }
        internal void Cradle(float elevation)
        {
            Nodes["DEF_Gun_Cradle"].localRotation=Quaternion.AngleAxis(-elevation,Vector3.right);
        }
        internal bool Raised {get{return Mathf.Abs(Nodes["DEF_Gantry_Lift"].localPosition.z-6.3f)<.001f;}}
        internal void Cycle(float frame,Round kind,float elevation=K99BRailgun.Rest)
        {
            Cradle(elevation);
            // Recoil is independent of the loader and the preview pitch.
            if(frame<=70 || !Raised || Math.Abs(elevation-K99BRailgun.Rest)>.1f)
            {
                Sample(4,Math.Min(frame,70),n=>n=="DEF_Gun_Recoil");
                StowShells();
                return;
            }
            Sample(4,ReloadFrame(frame),ReloadBone);
            // Keep the selected bone's authored STEP, including the empty return.
            string selected=ShellName(kind);
            foreach(var name in shellBones)
                if(name!=selected) Nodes[name].localScale=Vector3.zero;
        }
        bool ReloadBone(string name)
        {
            string zone=Manifest.Zones[name];
            return name!="DEF_Gun_Cradle" && (zone=="spine" || zone=="WP_Autoloader");
        }
        static readonly string[] shellBones={"DEF_Hoist_Shell_NUC","DEF_Hoist_Shell_FLAK","DEF_Hoist_Shell_AP"};

        internal void Zone(int clip,float frame,string zone)
        {
            Sample(clip,frame,n=>Manifest.Zones[n]==zone);
        }
        internal void Planes(float bow,float stern,float deploy)
        {
            foreach(var c in Clips[14])
            {
                bool forward=c.Name.StartsWith("DEF_DivePlane",StringComparison.Ordinal) ||
                    c.Name.StartsWith("DEF_Plane",StringComparison.Ordinal);
                if(!forward && !c.Name.StartsWith("DEF_Rudder",StringComparison.Ordinal)) continue;
                c.Apply(Nodes[c.Name],1+59*(forward?bow:stern));
            }
            if(deploy<=52) return;
            foreach(var c in Clips[2])
                if(c.Path=="rotation" && (bow==1 && (c.Name.StartsWith("DEF_DivePlane_") || c.Name.StartsWith("DEF_PlanePitchCollar_")) ||
                    stern==1 && c.Name.StartsWith("DEF_Rudder")))
                    c.Apply(Nodes[c.Name],deploy);
        }
        internal void Wall(int side,float frame)
        {
            string prefix=wallPrefix[side];
            Sample(12,frame,n=>n.StartsWith(prefix,StringComparison.Ordinal));
        }
        static readonly string[] wallPrefix={"DEF_Rad_Wall_Port","DEF_Rad_Wall_Stbd","DEF_Rad_Wall_Fwd","DEF_Rad_Wall_Aft"};
        internal void Drone(int clip,float frame,int side)
        {
            Sample(clip,frame,n=>Manifest.Zones[n]=="drone_catapult" && n[n.LastIndexOf('_')+1]==(side==0?'L':'R'));
        }
        internal float Curve(string clip,string key,float frame)
        {
            var v=Manifest.Data["float_curves"][clip][key];
            float f=Mathf.Clamp(frame-1,0,((JArray)v).Count-1);
            return Mathf.Lerp((float)v[(int)f],(float)v[Mathf.CeilToInt(f)],f-(int)f);
        }
    }
}
