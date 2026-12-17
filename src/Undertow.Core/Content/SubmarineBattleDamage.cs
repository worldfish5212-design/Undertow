using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Boss;

namespace Undertow.Content
{
    // The signed pack has one continuous Hull renderer. Only after structural
    // loss, exchange it for three matching independently capped sections.
    internal sealed class SubmarineBattleDamage : MonoBehaviour
    {
        sealed class Section
        {
            internal string Key;
            internal UnitPart Part;
            internal Vector3 Origin;
            internal Quaternion Rotation;
            internal GameObject Ruin,Seal;
            internal bool Broken,Shown;
            internal float Next;
            internal void Break(UnitPart p){Broken=true;}
        }
        readonly List<Section> sections=new List<Section>();
        readonly List<Renderer> hidden=new List<Renderer>();
        Transform model;
        string boat;
        K99BGlbLoader.DamagePack pack;
        bool split;
        internal static string Key(string name)
        {
            switch(name){
                case "sideL":return "sail";
                case "bow1":return "bow";
                case "stern1":return "stern";
                default:return name;
            }
        }
        internal static void Bind(Ship ship,string id)
        {
            if(Application.isBatchMode || ship.GetComponent<SubmarineBattleDamage>()) return;
            switch(id){
                case "UT_Murmur":case "UT_Scylla":case "UT_Warden":case "UT_Maelstrom":break;
                default:return;
            }
            var root=ship.transform.Find("UT_Model");
            if(!root) return;
            var owner=ship.gameObject.AddComponent<SubmarineBattleDamage>();
            owner.boat=id.Substring(3);
            owner.model=root;
            foreach(var p in ship.GetComponentsInChildren<UnitPart>(true)){
                var t=p.transform;
                string key=t==ship.transform?"midships":Key(p.name);
                if(key!="midships" && key!="sail" && key!="Radar" && key!="bow" && key!="stern") continue;
                var s=new Section{Key=key,Part=p,Origin=t.InverseTransformPoint(root.position),
                    Rotation=Quaternion.Inverse(t.rotation)*root.rotation};
                owner.sections.Add(s);
                p.onJointBroken+=s.Break;
                p.OnDetach+=s.Break;
            }
        }
        GameObject Make(Section s,string suffix)
        {
            var go=pack.Place(boat+"_"+s.Key+suffix,s.Part.transform,model.Find("Hull").gameObject.layer);
            go.AddComponent<Platform.SubmarineSectionLook>();
            go.transform.localPosition=s.Origin;
            go.transform.localRotation=s.Rotation;
            return go;
        }
        bool Down(string key){return sections.Exists(s=>s.Key==key && s.Shown);}
        void Refit()
        {
            split=Down("bow") || Down("stern") || Down("midships");
            bool sail=Down("sail"),radar=Down("Radar");
            foreach(var r in hidden) if(r) r.forceRenderingOff=false;
            hidden.Clear();
            foreach(var r in model.GetComponentsInChildren<MeshRenderer>(true)){
                string n=r.name;
                bool hide=split && ((n=="Hull" || n.StartsWith("Hull_LOD")) || n.StartsWith("Marks_Hull") || n.StartsWith("UTD_Steel") || n.StartsWith("UTD_Dark")) ||
                    Down("bow") && (n.StartsWith("BowPlane") || n.Contains("Hatch_Tube") || n.StartsWith("UTD_Elastomer")) ||
                    Down("stern") && (n.StartsWith("Propeller") || n.StartsWith("SternPlane") || n.StartsWith("Duct") ||
                        n.Contains("Tow") || n.StartsWith("UTD_Anode")) ||
                    Down("midships") && (n.Contains("Hatch_VLS") || n.Contains("Hatch_Special") || n.StartsWith("FlankArray")) ||
                    sail && (n.Contains("Sail") || n.Contains("Mast") || n.StartsWith("Badge") || n.StartsWith("UTD_Glass")) ||
                    radar && n.Contains("Mast_Radar");
                if(hide && !r.forceRenderingOff){r.forceRenderingOff=true;hidden.Add(r);}
            }
            foreach(var s in sections){
                if(!s.Part) continue;
                if(s.Shown && !s.Ruin) s.Ruin=Make(s,"");
                if(s.Ruin) s.Ruin.SetActive(s.Shown);
                if(split && !s.Shown && !s.Seal && s.Key!="sail" && s.Key!="Radar") s.Seal=Make(s,"_seal");
                if(s.Seal) s.Seal.SetActive(split && !s.Shown);
            }
        }
        internal void Refresh()
        {
            bool change=false;
            foreach(var s in sections){
                bool down=s.Broken || !s.Part || s.Part.hitPoints<=0 || (s.Part.transform!=transform && s.Part.IsDetached());
                if(s.Shown!=down){s.Shown=down;change=true;}
            }
            if(change){
                if(pack==null) pack=K99BGlbLoader.DamagePack.Open(Path.Combine(Path.GetDirectoryName(K99BManifest.Folder),boat+"_BattleDamage_v057.glb"));
                Refit();
            }
        }
        void LateUpdate()
        {
            if(!model) return;
            Refresh();
            foreach(var s in sections) if(s.Shown && s.Ruin && Time.time>=s.Next){
                s.Next=Time.time+.82f;
                var box=s.Ruin.GetComponent<MeshFilter>().sharedMesh.bounds;
                OrdnanceEffects.VentDamage(s.Ruin.transform.TransformPoint(box.center+Vector3.up*box.extents.y*.73f));
            }
        }
        void OnDestroy()
        {
            foreach(var s in sections) if(s.Part){
                s.Part.onJointBroken-=s.Break;s.Part.OnDetach-=s.Break;
                if(s.Ruin) Destroy(s.Ruin);
                if(s.Seal) Destroy(s.Seal);
            }
            if(pack!=null) pack.Dispose();
        }
    }
}
