using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Content
{
    // UT moves both Ibis seats about 1.57 m aft, into the three adjacent
    // fuselage colliders. Their pilot capsules belong to the cockpit body.
    // Only exclude these self contacts while both parts are attached.
    internal sealed class AnglerCrewClearance : MonoBehaviour
    {
        sealed class Pair
        {
            internal Collider Seat, Shell;
            internal UnitPart Body;
        }
        readonly List<Pair> pairs=new List<Pair>();
        Aircraft aircraft;
        bool bound;

        internal void Bind(Aircraft a)
        {
            aircraft=a;
            FixedUpdate();
        }
        void FixedUpdate()
        {
            if(!aircraft || !aircraft.cockpit || aircraft.partLookup==null || aircraft.pilots==null)return;
            if(!bound){
                foreach(var part in aircraft.partLookup){
                    if(!part || (part.name!="fuselage_F" && part.name!="fuselage_FL" && part.name!="fuselage_FR"))continue;
                    foreach(var col in part.GetComponents<Collider>())
                    foreach(var pilot in aircraft.pilots){
                        if(!pilot || !pilot.pilotCollider || Physics.GetIgnoreCollision(pilot.pilotCollider,col))continue;
                        pairs.Add(new Pair{Seat=pilot.pilotCollider,Shell=col,Body=part});
                    }
                }
                bound=pairs.Count>0;
            }
            for(int i=pairs.Count-1;i>=0;i--){
                var p=pairs[i];
                if(!p.Seat || !p.Shell){pairs.RemoveAt(i);continue;}
                if(!p.Seat.enabled || !p.Shell.enabled)continue;
                bool attached=p.Body && !p.Body.IsDetached() && !aircraft.cockpit.IsDetached() &&
                    p.Seat.transform.IsChildOf(aircraft.cockpit.transform);
                if(Physics.GetIgnoreCollision(p.Seat,p.Shell)!=attached)
                    Physics.IgnoreCollision(p.Seat,p.Shell,attached);
                if(!attached)pairs.RemoveAt(i);
            }
            if(bound && pairs.Count==0)enabled=false;
        }
    }
}
