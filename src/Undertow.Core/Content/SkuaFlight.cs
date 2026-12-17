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
            p.takeoffSpeed=44f;
            p.takeoffDistance=620f;
            p.approachSpeed=61f;
            p.landingSpeed=49f;
            p.cruiseThrottle=.72f;
            foreach(var part in def.unitPrefab.GetComponentsInChildren<AeroPart>(true))
            {
                var key=part.name.Split('_')[0];
                switch(key)
                {
                    case "hstab": part.SetWingArea(5);break;
                    case "elevator": part.SetWingArea(8.5f);break;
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
            // Swivel multiplies the combined curve by spool ratio. The two
            // generator ratings alone do not change the force at the outlets.
            foreach(var duct in def.unitPrefab.GetComponentsInChildren<DuctedThrustSystem>(true))
                AccessTools.Field(typeof(DuctedThrustSystem),"thrustAtAirspeed").SetValue(duct,
                    new AnimationCurve(new Keyframe(0,54000),new Keyframe(36,76500),new Keyframe(53,128000),
                        new Keyframe(95,120000),new Keyframe(185,108000),new Keyframe(245,75000)));
            foreach(var jet in def.unitPrefab.GetComponentsInChildren<Turbojet>(true)) jet.maxThrust=54000;
        }

        [SerializeField] AeroPart panel;
        [SerializeField] Transform normal;
        [SerializeField] bool flap;
        Rigidbody body;
        void FixedUpdate()
        {
            if(!body)body=GetComponentInParent<Rigidbody>();
            if(body)Schedule(body.linearVelocity.magnitude);
        }
        void Schedule(float speed)
        {
            // Equivalent area includes the lift coefficient increment of the
            // slotted high-lift system, washed out through the acceleration.
            var extension=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(46,100,speed));
            if(!normal || !panel)return;
            panel.SetWingArea(flap?5+7*extension:16+13*extension);
            normal.localRotation=Quaternion.Euler(-(flap?2+17*extension:2+7*extension),0,0);
        }
    }
}
