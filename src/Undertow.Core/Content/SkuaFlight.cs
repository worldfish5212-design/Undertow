using HarmonyLib;
using UnityEngine;

namespace Undertow.Content
{
    // Use the game's segmented wing jobs, so damage, local airflow and stall
    // still affect each panel independently. No forces on the root body.
    internal sealed class SkuaFlight : MonoBehaviour
    {
        internal static void Configure(AircraftDefinition def, AircraftParameters p)
        {
            p.takeoffSpeed=64f;
            p.maxSpeed=275f;
            p.takeoffDistance=850f;
            p.approachSpeed=70f;
            p.landingSpeed=60f;
            p.cruiseThrottle=.72f;
            foreach(var part in def.unitPrefab.GetComponentsInChildren<AeroPart>(true))
            {
                var key=part.name.Split('_')[0];
                switch(key)
                {
                    case "hstab": part.SetWingArea(5);break;
                    case "elevator":
                        // Retain low-speed rotation authority, reduce hinge loads
                        // at high dynamic pressure without overriding joint failure.
                        var elevator=part.gameObject.AddComponent<SkuaFlight>();
                        elevator.panel=part;
                        elevator.elevatorPanel=true;
                        elevator.Schedule(0);
                        break;
                    case "fuselage": part.dragArea=.19f;break;
                    case "wing2": case "wing3": case "flap":
                        var normal=new GameObject("Skua incidence").transform;
                        normal.SetParent(part.transform,false);
                        normal.rotation=def.unitPrefab.transform.rotation;
                        AccessTools.Field(typeof(AeroPart),"liftNormal").SetValue(part,normal);
                        // A straight quarter-chord line in place of the swept donor.
                        var z=def.unitPrefab.transform.InverseTransformPoint(part.transform.position).z;
                        AccessTools.Field(typeof(AeroPart),"centerOfLift").SetValue(part,new Vector3(0,0,(key=="flap"?.45f:1.77f)-z));
                        var surface=part.gameObject.AddComponent<SkuaFlight>();
                        surface.panel=part;
                        surface.normal=normal;
                        surface.flap=key=="flap";
                        surface.Schedule(0);
                        break;
                }
            }
            foreach(var part in def.unitPrefab.GetComponentsInChildren<AeroPart>(true)) part.dragArea*=.70f;
            // Swivel multiplies the combined curve by spool ratio. The two
            // generator ratings alone do not change the force at the outlets.
            foreach(var duct in def.unitPrefab.GetComponentsInChildren<DuctedThrustSystem>(true))
                AccessTools.Field(typeof(DuctedThrustSystem),"thrustAtAirspeed").SetValue(duct,
                    new AnimationCurve(new Keyframe(0,124000),new Keyframe(36,146000),new Keyframe(65,168000),
                        new Keyframe(105,164000),new Keyframe(185,164000),new Keyframe(251,176000),new Keyframe(280,166000),new Keyframe(320,38000)));
            foreach(var jet in def.unitPrefab.GetComponentsInChildren<Turbojet>(true)) jet.maxThrust=84000;
        }

        [SerializeField] AeroPart panel;
        [SerializeField] Transform normal;
        [SerializeField] bool flap;
        [SerializeField] bool elevatorPanel;
        Rigidbody body;
        void FixedUpdate()
        {
            if(!body)body=GetComponentInParent<Rigidbody>();
            if(body)Schedule(body.linearVelocity.magnitude);
        }
        void Schedule(float speed)
        {
            if(!panel)return;
            if(elevatorPanel){
                panel.SetWingArea(Mathf.SmoothStep(8.5f,4.25f,Mathf.InverseLerp(115,210,speed)));
                return;
            }
            // Equivalent area includes the lift coefficient increment of the
            // slotted high-lift system, washed out through the acceleration.
            var extension=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(62,110,speed));
            if(!normal)return;
            panel.SetWingArea(flap?5+3*extension:16+4*extension);
            normal.localRotation=Quaternion.Euler(-(flap?2+9*extension:2+3.6f*extension),0,0);
        }
    }
}
