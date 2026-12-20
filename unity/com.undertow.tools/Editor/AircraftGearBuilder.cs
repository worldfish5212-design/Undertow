using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    internal static class AircraftGearBuilder
    {
        // The clips contain only the artist's gear poses. Native colliders, suspension and
        // contact sounds stay on the original mechanism; runtime samples its hinge angle.
        internal static void Add(GameObject root,string unitRoot,string designPath)
        {
            if (root.name!="UT_Skua" && root.name!="UT_Angler") return;
            string art=Directory.GetParent(Path.GetDirectoryName(designPath)).FullName;
            string source=Path.Combine(art,"refit/flightgear/rig.json");
            if (!File.Exists(source)) throw new FileNotFoundException("Missing authored landing gear curves",source);
            var document=JsonUtility.FromJson<GearFile>(File.ReadAllText(source));
            var stations=ReadStations(document,root.name);
            var gears=root.GetComponentsInChildren<MonoBehaviour>(true).Where(c=>c && c.GetType().Name=="LandingGear").ToArray();
            foreach (var entry in stations)
            {
                string station=entry.Key;
                var gear=gears.Single(g=>Station(root.transform.InverseTransformPoint(g.transform.position).x)==station);
                var serial=new SerializedObject(gear);
                var hinge=(Transform)serial.FindProperty("gearHinge").objectReferenceValue;
                if(!hinge || !hinge.parent) throw new InvalidDataException(root.name+" missing native hinge "+station);
                var support=hinge.parent;
                while(support!=root.transform && !support.GetComponents<Component>().Any(c=>c && c.GetType().Name=="AeroPart"))
                    support=support.parent;
                var carrier=new GameObject("UT_GearRig_"+station).transform;
                carrier.SetParent(support,false);
                carrier.SetPositionAndRotation(hinge.position,root.transform.rotation);
                new GameObject("UT_GearDriver_"+station).transform.SetParent(gear.transform,false);
                var clip=new AnimationClip { name=root.name+"_"+station+"_Retract", legacy=true, wrapMode=WrapMode.ClampForever, frameRate=30 };
                // Resolve all original nodes before splitting any parent/child tracks.
                var nodes=root.GetComponentsInChildren<Transform>(true);
                foreach(var track in entry.Value)
                {
                    string name=track.Name.StartsWith("UT_",StringComparison.Ordinal)?track.Name:"UT_"+track.Name;
                    var node=nodes.Single(t=>t.name==name);
                    // A distinct hinge keeps the exported mesh and all its LODs at their
                    // original extended pose even if the artist supplied an off-centre axle.
                    var hingeFrame=new GameObject("Motion_"+name).transform;
                    hingeFrame.SetParent(carrier,false);
                    hingeFrame.position=track.Pivot.HasValue?root.transform.TransformPoint(track.Pivot.Value):node.position;
                    node.SetParent(hingeFrame,true);
                    WriteTrack(clip,hingeFrame,track.Poses);
                }
                BindWheelMotion(station,carrier,hinge,serial.FindProperty("wheels"));
                clip.EnsureQuaternionContinuity();
                AssetDatabase.CreateAsset(clip,unitRoot+"/"+clip.name+".anim");
                var view=carrier.gameObject.AddComponent<Animation>();
                view.playAutomatically=false;
                view.AddClip(clip,clip.name);
                view.clip=clip;
                view.enabled=false;
                Debug.Log("[Undertow] gear "+root.name+"/"+station+" -> "+gear.name+"; "+entry.Value.Count+" tracks");
            }
        }

        private static bool IsTyre(Transform node)
        {
            string name=node.name.ToLowerInvariant();
            return name.StartsWith("ut_") && !name.Contains("_lod") &&
                (name.Contains("wheel") || name.Contains("tyre") || name.Contains("tire"));
        }

        internal static void VerifySaved(GameObject prefab)
        {
            if(!prefab || (prefab.name!="UT_Angler" && prefab.name!="UT_Skua"))return;
            var copy=UnityEngine.Object.Instantiate(prefab);
            try{
                var rigs=copy.GetComponentsInChildren<Animation>(true).Where(a=>a.name.StartsWith("UT_GearRig_")).ToArray();
                if(rigs.Length!=3)throw new InvalidDataException(prefab.name+" must have three saved wheel rigs");
                foreach(var rig in rigs){
                    var axes=rig.GetComponentsInChildren<Transform>(true).Where(t=>t.name.StartsWith("UT_AxleView_")).ToArray();
                    if(!rig.clip || rig.clip.length<=0f || axes.Length==0)throw new InvalidDataException(rig.name+" missing clip or tires");
                    var initial=axes.Select(t=>t.position).ToArray();
                    rig.clip.SampleAnimation(rig.gameObject,0f);
                    if(axes.Where((t,i)=>Vector3.Distance(t.position,initial[i])>.015f).Any())
                        throw new InvalidDataException(rig.name+" saved clip displaces its extended wheel");
                    rig.clip.SampleAnimation(rig.gameObject,rig.clip.length);
                    if(axes.Where((t,i)=>Vector3.Distance(t.position,initial[i])<.15f).Any())
                        throw new InvalidDataException(rig.name+" saved clip does not move an authored wheel");
                    rig.clip.SampleAnimation(rig.gameObject,0f);
                    if(axes.Where((t,i)=>Vector3.Distance(t.position,initial[i])>.015f).Any())
                        throw new InvalidDataException(rig.name+" saved clip fails to redeploy");
                    Debug.Log("[Undertow] Reloaded "+prefab.name+"/"+rig.name+": "+axes.Length+" wheels retract and redeploy");
                }
            }finally{UnityEngine.Object.DestroyImmediate(copy);}
        }

        private static void BindWheelMotion(string station,Transform carrier,Transform hinge,SerializedProperty wheels)
        {
            var sources=new List<Transform>();
            for(int i=0;i<wheels.arraySize;i++){
                var wheel=wheels.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
                if(wheel)sources.Add(wheel);
            }
            if(sources.Count==0)throw new InvalidDataException(hinge.name+" missing original wheel axle");
            var tyres=carrier.GetComponentsInChildren<Transform>(true)
                .Where(t=>IsTyre(t) && !t.GetComponentsInParent<Transform>(true).Any(a=>a!=t && IsTyre(a))).ToArray();
            for(int i=0;i<tyres.Length;i++){
                var tyre=tyres[i];
                var axle=sources.OrderBy(s=>(s.position-tyre.position).sqrMagnitude).First();
                string id=station+"_"+i;
                var baseline=new GameObject("UT_AxleRest_"+id).transform;
                baseline.SetParent(hinge,false);
                baseline.SetPositionAndRotation(axle.position,axle.rotation);
                var source=new GameObject("UT_AxleSource_"+id).transform;
                source.SetParent(axle,false);
                var visual=new GameObject("UT_AxleView_"+id).transform;
                visual.SetParent(tyre.parent,false);
                visual.SetPositionAndRotation(tyre.position,axle.rotation);
                tyre.SetParent(visual,true);
            }
        }

        private sealed class Track
        {
            internal string Name;
            internal Vector3? Pivot;
            internal List<Pose> Poses = new List<Pose>();
        }
        private struct Pose { internal float Time; internal Vector3 Move; internal Quaternion Turn; }
        private static string Station(float x){return Mathf.Abs(x)<.35f?"Nose":x<0?"Left":"Right";}
        [Serializable] private class GearFile { public Fleet aircraft; }
        [Serializable] private class Fleet { public Airframe UT_Angler, UT_Skua; }
        [Serializable] private class Airframe { public StationData[] stations; }
        [Serializable] private class StationData { public string name; public Piece[] pieces; }
        [Serializable] private class Piece { public string name; public float[] pivot; public Sample[] poses; }
        [Serializable] private class Sample { public float t; public float[] delta,rotation; }
        private static Vector3 Vector(float[] v){return new Vector3(v[0],v[1],v[2]);}
        private static Dictionary<string,List<Track>> ReadStations(GearFile data,string key)
        {
            var result=new Dictionary<string,List<Track>>();
            var airframe=key=="UT_Angler"?data.aircraft.UT_Angler:data.aircraft.UT_Skua;
            if(airframe==null || airframe.stations==null)throw new InvalidDataException(key+" missing landing gear");
            var pieces=new HashSet<string>();
            foreach(var station in airframe.stations)
            {
                var tracks=new List<Track>();
                foreach(var piece in station.pieces)
                {
                    if(!pieces.Add(piece.name))throw new InvalidDataException(key+" duplicate gear piece "+piece.name);
                    var track=new Track{Name=piece.name};
                    if(piece.pivot!=null && piece.pivot.Length==3)track.Pivot=Vector(piece.pivot);
                    foreach(var p in piece.poses){
                        if(p.delta==null || p.delta.Length!=3 || p.rotation==null || p.rotation.Length!=4)
                            throw new InvalidDataException(key+" malformed gear pose on "+piece.name);
                        var q=p.rotation;
                        track.Poses.Add(new Pose{Time=p.t,Move=Vector(p.delta),Turn=new Quaternion(q[0],q[1],q[2],q[3]).normalized});
                    }
                    tracks.Add(track);
                }
                result.Add(station.name,tracks);
            }
            if(result.Count!=3 || new[]{"Nose","Left","Right"}.Any(n=>!result.ContainsKey(n) || result[n].Count==0))
                throw new InvalidDataException(key+" requires nose, left and right landing gear");
            return result;
        }
        private static void WriteTrack(AnimationClip clip,Transform node,List<Pose> poses)
        {
            if(poses.Count<5 || poses[0].Time!=0f || poses[poses.Count-1].Time!=1f ||
               poses.Skip(1).Where((p,i)=>p.Time<=poses[i].Time).Any())
                throw new InvalidDataException(node.name+" gear motion has incomplete endpoints");
            string[] channels={"localPosition.x","localPosition.y","localPosition.z","localRotation.x","localRotation.y","localRotation.z","localRotation.w"};
            var frames=channels.Select(c=>new List<Keyframe>()).ToArray();
            Vector3 start=node.localPosition;
            Quaternion initial=node.localRotation,previous=initial;
            foreach(var p in poses)
            {
                Vector3 v=start+p.Move;
                Quaternion q=p.Turn*initial;
                if(Quaternion.Dot(previous,q)<0f)q=new Quaternion(-q.x,-q.y,-q.z,-q.w);
                previous=q;
                float[] components={v.x,v.y,v.z,q.x,q.y,q.z,q.w};
                for(int i=0;i<channels.Length;i++) frames[i].Add(new Keyframe(p.Time,components[i]));
            }
            for(int i=0;i<channels.Length;i++)
            {
                var curve=new AnimationCurve(frames[i].ToArray());
                for(int k=0;k<curve.length;k++){
                    AnimationUtility.SetKeyLeftTangentMode(curve,k,AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curve,k,AnimationUtility.TangentMode.Linear);
                }
                clip.SetCurve(node.name,typeof(Transform),channels[i],curve);
            }
        }
    }
}
