using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Content;

namespace Undertow.Boss
{
    // Rev15 packs different damage zones together in a single skinned draw.
    // Filter triangles on instance copies, never scale a shared bone or alter its sockets.
    internal sealed class K99BBattleDamage : IDisposable
    {
        readonly K99BBossController b;
        readonly HashSet<string> down=new HashSet<string>();
        readonly Dictionary<string,GameObject> visuals=new Dictionary<string,GameObject>();
        readonly Dictionary<SkinnedMeshRenderer,Mesh> originals=new Dictionary<SkinnedMeshRenderer,Mesh>();
        K99BGlbLoader.DamagePack zones,wreck;
        const string Bay="drone_catapult";
        internal K99BBattleDamage(K99BBossController owner){b=owner;}
        bool Set(string key,bool lost)
        {
            if(lost ? !down.Add(key) : !down.Remove(key)) return false;
            GameObject go;
            if(!visuals.TryGetValue(key,out go)){
                if(zones==null) zones=K99BGlbLoader.DamagePack.Open(Path.Combine(K99BManifest.Folder,"K99B_BattleDamage_v057.glb"));
                go=zones.Place(key,b.Model,b.Rig["SK_K99B_Hull_Main"].gameObject.layer);
                visuals.Add(key,go);
                string joint=key=="sail_fcr" || key=="sail" || key=="sail_aesa"?"DEF_Sail_R":null;
                if(joint!=null){
                    var bone=b.Rig[joint];
                    var pivot=K99BManifest.FromArt(b.Rig.Manifest.Data["bones"][joint]["pivot"]);
                    go.transform.SetParent(bone,false);
                    // Bind-space orientation is taken from the inverse bind, including bone roll.
                    var skin=b.Rig["SK_K99B_Sail_System"].GetComponent<SkinnedMeshRenderer>();
                    int index=Array.IndexOf(skin.bones,bone);
                    var rotation=skin.sharedMesh.bindposes[index].rotation;
                    go.transform.localRotation=rotation;
                    go.transform.localPosition=rotation*(-pivot);
                }
            }
            go.SetActive(lost);
            return true;
        }
        internal void Refresh()
        {
            if(Application.isBatchMode || wreck!=null) return;
            bool changed=false;
            foreach(var pair in b.Damage.Parts){
                if(pair.Key==Bay) continue;
                changed|=Set(pair.Key,pair.Value.hitPoints<=0 || pair.Key=="WP_Autoloader" && b.Damage.RailgunDestroyed);
            }
            for(int i=0;i<2;i++) changed|=Set(i==0?Bay+"_L":Bay+"_R",b.Damage.BayHP[i]<=0 || !b.Damage.Alive(Bay));
            if(!changed) return;
            foreach(var skin in b.Model.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
                if(!skin.name.StartsWith("SK_K99B_")) continue;
                string id=skin.name.Substring(8);
                if(id=="Lance_Assembly" || id=="Barbette_Stage1_Only" || id=="PD_TurretProxy" ||
                    id=="Deck_Fittings" || id=="Spine_Doors") continue;
                Mesh original;
                if(!originals.TryGetValue(skin,out original)) originals.Add(skin,original=skin.sharedMesh);
                if(skin.sharedMesh!=original) UnityEngine.Object.Destroy(skin.sharedMesh);
                skin.sharedMesh=original;
                if(down.Count==0) continue;
                // Keep an unbroken pressure skin behind the torn plates. Displace only
                // the impact footprints, never remove the backing triangles.
                if(id=="Hull_Main"){
                    if(!down.Contains("bow") && !down.Contains("spine") && !down.Contains("twin_stern")) continue;
                    var points=original.vertices;
                    for(int i=0;i<points.Length;i++){
                        var p=points[i];
                        string region=p.z>65?"bow":p.z< -65?"twin_stern":"spine";
                        if(!down.Contains(region))continue;
                        float dz=(p.z-(region=="bow"?94:region=="spine"?-12:-91))/7;
                        float dy=(p.y+3)/4.4f;
                        float dx=p.x/5;
                        if(Mathf.Abs(p.x)>10) points[i].x-=Mathf.Sign(p.x)*2.4f*Mathf.Max(0,1-dz*dz-dy*dy);
                        if(p.y>3 && region!="twin_stern") points[i].y-=2.7f*Mathf.Max(0,1-dz*dz-dx*dx);
                    }
                    skin.sharedMesh=UnityEngine.Object.Instantiate(original);
                    skin.sharedMesh.vertices=points;
                    continue;
                }
                var v=original.vertices;
                var joints=skin.bones.Select(t=>b.Rig.Manifest.Zones[t.name]).ToArray();
                var weights=original.boneWeights;
                Mesh copy=null;
                for(int k=0;k<original.subMeshCount;k++){
                    var src=original.GetTriangles(k);
                    int used=0;
                    for(int i=0;i<src.Length;i+=3){
                        int a=src[i];
                        string key=joints[weights[a].boneIndex0];
                        switch(id){
                            case "DroneCatapult":key=v[a].x<0?Bay+"_L":Bay+"_R";break;
                            case "Stern_Propulsion":key="twin_stern";break;
                            case "DivePlanes":key="bow";break;
                            case "Railgun_Cooling":key="railgun_cooling";break;
                            case "Autoloader":key="WP_Autoloader";break;
                            case "Sail_AESA":key="sail_aesa";break;
                            case "Sail_System":if(key!="sail_fcr")key="sail";break;
                            case "PD_Grid":key="pd_grid";break;
                        }
                        if(down.Contains(key) && key!="spine") continue;
                        src[used++]=a;src[used++]=src[i+1];src[used++]=src[i+2];
                    }
                    if(used==src.Length) continue;
                    if(!copy)copy=UnityEngine.Object.Instantiate(original);
                    copy.SetTriangles(src,0,used,k,false);
                }
                if(copy) skin.sharedMesh=copy;
            }
        }
        readonly GameObject[] halves=new GameObject[4];
        GameObject crater;
        readonly List<GameObject> fragments=new List<GameObject>();
        internal void Tear()
        {
            if(Application.isBatchMode) return;
            wreck=K99BGlbLoader.DamagePack.Open(Path.Combine(K99BManifest.Folder,"K99B_Wreck_TornHull_v057.glb"));
            foreach(var r in b.Model.GetComponentsInChildren<Renderer>(true))r.forceRenderingOff=true;
            int layer=b.Rig["SK_K99B_Hull_Main"].gameObject.layer;
            int j=0;
            foreach(var name in new[]{"TornFore","TornAft","CrushFore","CrushAft"})
                halves[j++]=wreck.Place(name,b.Model,layer);
            crater=wreck.Place("Blowout",halves[1].transform,layer);
            Pose(0,false,1);
        }
        // Only the local copy changes. Mesh instances from DamagePack are shared
        // by all ships, including wrecks at different stages of implosion.
        sealed class Morph
        {
            readonly MeshFilter filter;
            readonly Mesh source,copy;
            readonly Vector3[] from,to,points,n0,n1,normals;
            public Morph(GameObject torn,GameObject crushed)
            {
                filter=torn.GetComponent<MeshFilter>();
                source=filter.sharedMesh;
                Mesh target=crushed.GetComponent<MeshFilter>().sharedMesh;
                if(source.vertexCount!=target.vertexCount)return;
                from=source.vertices;to=target.vertices;points=new Vector3[from.Length];
                n0=source.normals;n1=target.normals;normals=new Vector3[from.Length];
                copy=UnityEngine.Object.Instantiate(source);
                copy.MarkDynamic();
                filter.sharedMesh=copy;
            }
            public bool Step(float t)
            {
                if(!copy)return false;
                for(int i=0;i<points.Length;i++){
                    points[i]=Vector3.LerpUnclamped(from[i],to[i],t);
                    normals[i]=Vector3.LerpUnclamped(n0[i],n1[i],t).normalized;
                }
                copy.vertices=points;copy.normals=normals;
                return true;
            }
            public void Release()
            {
                if(!copy)return;
                if(filter)filter.sharedMesh=source;
                UnityEngine.Object.Destroy(copy);
            }
        }
        readonly Morph[] morph=new Morph[2];
        float start=-1;
        bool snap;
        internal void SnapCrush(){snap=true;}
        internal static float Progress(float seconds)
        {
            float t=Math.Min(1,Math.Max(0,seconds/.55f));
            return t*t*(3-2*t);
        }
        internal void Pose(float time,bool crushed,float side)
        {
            if(wreck==null) return;
            float t=Mathf.SmoothStep(0,1,time/8);
            if(crushed && start<0)start=Time.time;
            float fraction=snap?1:Progress(Time.time-start);
            for(int i=0;i<2;i++){
                bool final=crushed;
                if(crushed && fraction<1){
                    if(morph[i]==null)morph[i]=new Morph(halves[i],halves[i+2]);
                    final=!morph[i].Step(fraction);
                }else if(morph[i]!=null){
                    morph[i].Release();morph[i]=null;
                }
                var go=halves[i+(final?2:0)];
                int dir=i==0?1:-1;
                go.transform.localPosition=new Vector3(dir*side*t*11,-t*(dir>0?6:2),dir*(.35f+t*16));
                go.transform.localRotation=Quaternion.Euler(dir*t*17,side*t*11*dir,dir*t*side*14);
                if(i==1 && crater.transform.parent!=go.transform)crater.transform.SetParent(go.transform,false);
                if(!go.activeSelf){
                    go.SetActive(true);
                    halves[i+(final?0:2)].SetActive(false);
                }
            }
            if(time>=.36f && !crater.activeSelf){
                crater.SetActive(true);
                if(!snap)Scatter(crater.transform.TransformPoint(0,6,-33.75f),18);
            }
        }
        internal void Scatter(Vector3 at,int count)
        {
            if(wreck==null)return;
            var rng=new System.Random((int)b.Boat.Ship.NetId+count);
            for(int i=0;i<count;i++){
                var go=wreck.Place("Spall",null,halves[0].layer);
                fragments.Add(go);
                float a=i*2.4f;
                var dir=new Vector3(Mathf.Cos(a),(float)rng.NextDouble()*1.3f,Mathf.Sin(a));
                go.transform.position=at+dir*2;
                go.transform.localScale=Vector3.one*(.39f+(float)rng.NextDouble());
                var body=go.AddComponent<Rigidbody>();
                body.mass=180;body.linearDamping=count>20?1.8f:.28f;
                go.SetActive(true);
                body.linearVelocity=dir*rng.Next(9,28);
                body.angularVelocity=new Vector3(dir.z,1,dir.x)*rng.Next(2,7);
                UnityEngine.Object.Destroy(go,6);
            }
        }
        public void Dispose()
        {
            foreach(var m in morph)if(m!=null)m.Release();
            foreach(var go in fragments) if(go) UnityEngine.Object.Destroy(go);
            foreach(var pair in originals) if(pair.Key && pair.Key.sharedMesh!=pair.Value) UnityEngine.Object.Destroy(pair.Key.sharedMesh);
            if(zones!=null) zones.Dispose();
            if(wreck!=null) wreck.Dispose();
        }
    }
}
