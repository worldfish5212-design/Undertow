using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Content
{
    // Each visual clip lives on the same structural part as its physical gear. The engine
    // controls the three physical hinges, including midway reversals and gear failures.
    internal sealed class FlightGearMotion
    {
        private const string RigPrefix = "UT_GearRig_", DriverPrefix = "UT_GearDriver_";
        internal const float StowedHideNoseFraction = .55f;
        internal const float StowedHideMainFraction = .78f;

        internal static bool ShouldHideStowedGear(bool isNose, float foldFraction)
        {
            return !float.IsNaN(foldFraction) && !float.IsInfinity(foldFraction) &&
                foldFraction >= (isNose ? StowedHideNoseFraction : StowedHideMainFraction);
        }
        private static readonly FieldInfo Hinge = AccessTools.Field(typeof(LandingGear),"gearHinge");
        private static readonly FieldInfo BaseAngles = AccessTools.Field(typeof(LandingGear),"hingeBaseAngles");
        private static readonly FieldInfo FoldAngle = AccessTools.Field(typeof(LandingGear),"foldDegrees");
        private static readonly FieldInfo DoorList = AccessTools.Field(typeof(LandingGear),"gearDoors");
        private readonly Dictionary<string, Assembly> assemblies = new Dictionary<string, Assembly>();
        private readonly Dictionary<string, Wheel> wheels = new Dictionary<string, Wheel>();

        private sealed class StowedRenderer
        {
            internal Renderer Mesh;
            private bool suppressed, wasEnabled, wasForced;

            internal void Suppress(bool hide)
            {
                if (!Mesh || suppressed == hide) return;
                if (hide)
                {
                    wasEnabled = Mesh.enabled;
                    wasForced = Mesh.forceRenderingOff;
                    // Damage owns enabled. Only add a rendering override to a visible part.
                    if (wasEnabled && !wasForced) Mesh.forceRenderingOff = true;
                }
                else if (wasEnabled && !wasForced)
                {
                    // Damage may have taken ownership of the same override while the gear was stowed.
                    var section = Mesh.GetComponentInParent<AirframePartLook>(true);
                    var part = Mesh.GetComponentInParent<UnitPart>(true);
                    if ((!section || !section.Fragmented) && (!part || !part.IsDetached()))
                        Mesh.forceRenderingOff = false;
                }
                suppressed = hide;
            }
        }

        private sealed class Assembly
        {
            internal Animation Rig;
            internal bool IsNose;
            internal readonly List<StowedRenderer> StowedRenderers = new List<StowedRenderer>();
            internal Transform Hinge;
            internal Quaternion Extended;
            internal float Travel;
            internal float Fraction = -1f;
        }

        private sealed class Wheel
        {
            internal string Station;
            internal Transform Source, Baseline, View;
            internal Vector3 Rest;
            internal Quaternion Axes;
        }

        internal void Find(Transform node)
        {
            if(node.name.StartsWith("UT_Axle",System.StringComparison.Ordinal)){
                var fields=node.name.Split(new[] { '_' });
                if(fields.Length!=4)return;
                string wheelKey=fields[2]+"_"+fields[3];
                Wheel w;
                if(!wheels.TryGetValue(wheelKey,out w))wheels[wheelKey]=w=new Wheel{Station=fields[2]};
                switch(fields[1]){
                    case "AxleRest": w.Baseline=node; break;
                    case "AxleSource": w.Source=node; break;
                    case "AxleView":
                        if(!w.View){w.View=node;w.Rest=node.localPosition;w.Axes=node.localRotation;}
                        break;
                }
                return;
            }
            bool rig=node.name.StartsWith(RigPrefix,System.StringComparison.Ordinal);
            if (!rig && !node.name.StartsWith(DriverPrefix,System.StringComparison.Ordinal)) return;
            string id=node.name.Substring(rig?RigPrefix.Length:DriverPrefix.Length);
            Assembly group;
            if (!assemblies.TryGetValue(id,out group)) assemblies[id]=group=new Assembly();
            if (rig)
            {
                group.Rig=node.GetComponent<Animation>();
                group.IsNose = id.IndexOf("Nose", StringComparison.OrdinalIgnoreCase) >= 0;
                group.Fraction = -1f;
                foreach (var part in group.StowedRenderers) part.Suppress(false);
                group.StowedRenderers.Clear();
                if (group.Rig)
                    foreach (var mesh in node.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        // A door leaf can have unnamed mesh children. Stop the search at this rig.
                        Transform part = mesh.transform;
                        while (part != node && part.name.IndexOf("Door", StringComparison.OrdinalIgnoreCase) < 0)
                            part = part.parent;
                        if (part == node) group.StowedRenderers.Add(new StowedRenderer { Mesh = mesh });
                    }
                return;
            }
            if (group.Hinge) return;
            var gear=node.parent?node.parent.GetComponent<LandingGear>():null;
            if (!gear) return;
            group.Hinge=(Transform)Hinge.GetValue(gear);
            group.Extended=Quaternion.Euler((Vector3)BaseAngles.GetValue(gear));
            group.Travel=Mathf.Abs((float)FoldAngle.GetValue(gear));
            if (group.Hinge) HideDonorGear(group.Hinge);
            if (gear.transform!=group.Hinge) HideDonorGear(gear.transform);
            var doors=DoorList.GetValue(gear) as List<LandingGear.GearDoor>;
            if(doors!=null)foreach(var door in doors)
                if(door!=null && door.transform && !door.transform.name.StartsWith("UT_",System.StringComparison.Ordinal))
                    HideDonorGear(door.transform);
        }

        private static void HideDonorGear(Transform assembly)
        {
            foreach (var mesh in assembly.GetComponentsInChildren<MeshRenderer>(true))
            {
                var t=mesh.transform;
                while (t!=assembly && !t.name.StartsWith("UT_",System.StringComparison.Ordinal)) t=t.parent;
                if (t==assembly && !mesh.name.StartsWith("UT_",System.StringComparison.Ordinal))
                    mesh.forceRenderingOff=true;
            }
        }

        internal void Apply()
        {
            foreach (var group in assemblies.Values)
            {
                if (!group.Hinge || !group.Rig || !group.Rig.clip || group.Travel<=.01f) continue;
                float fraction=Mathf.Clamp01(Quaternion.Angle(group.Extended,group.Hinge.localRotation)/group.Travel);
                bool hide = ShouldHideStowedGear(group.IsNose, fraction);
                if (Mathf.Abs(group.Fraction-fraction)<.00001f &&
                    hide == ShouldHideStowedGear(group.IsNose, group.Fraction)) continue;
                group.Fraction=fraction;
                group.Rig.clip.SampleAnimation(group.Rig.gameObject,group.Rig.clip.length*fraction);
                foreach (var part in group.StowedRenderers) part.Suppress(hide);
            }
            foreach(var w in wheels.Values)
            {
                Assembly group;
                if(!w.View || !w.Source || !w.Baseline || !assemblies.TryGetValue(w.Station,out group))continue;
                // The two markers share the physical fold hinge. Their difference is only
                // the stock wheel's suspension, steering and spin. Blend it out as it stows.
                float weight=1f-Mathf.SmoothStep(0f,1f,Mathf.Clamp01((group.Fraction-.04f)/.26f));
                // The donor's starboard gear uses a reflected Transform. Positions are
                // measured as a world-space vector; only the visual parent supplies scale.
                var worldAxes=w.View.parent.rotation*w.Axes;
                var offset=worldAxes*(Quaternion.Inverse(w.Baseline.rotation)*(w.Source.position-w.Baseline.position));
                var twist=Quaternion.Inverse(w.Baseline.rotation)*w.Source.rotation;
                w.View.localPosition=w.Rest+w.View.parent.InverseTransformVector(offset)*weight;
                w.View.localRotation=w.Axes*Quaternion.Slerp(Quaternion.identity,twist,weight);
            }
        }

        internal int Count {get{return assemblies.Count;}}
        internal float Position(string name)
        {
            Assembly group;
            return assemblies.TryGetValue(name,out group)?group.Fraction:-1f;
        }
    }
}
