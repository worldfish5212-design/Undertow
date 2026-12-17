using Undertow.Content;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>A short authored placement animation, with terrain/deck contact and the native Skua door as visual boundaries.</summary>
    public sealed class AirPracticeCue : MonoBehaviour
    {
        private Aircraft plane;
        private Transform item, model;
        private AirStoreFittings fittings;
        private GlobalPosition start, end;
        private float began, releasedAt, flightSeconds;
        private bool waiting, sea;
        public bool Released {get;private set;}
        public bool SurfaceReached {get;private set;}
        public bool WaterEntered {get;private set;}
        /// <summary>The store went straight to its map run on release.</summary>
        public bool HandedOver {get;private set;}

        internal static void Create(Aircraft aircraft,GameObject visual,Transform nativeItem,bool internalBay)
        {
            var holder=new GameObject("UT_AirPractice");
            holder.transform.SetParent(aircraft.transform,false);
            var cue=holder.AddComponent<AirPracticeCue>();
            cue.plane=aircraft; cue.item=nativeItem; cue.model=visual.transform; cue.waiting=internalBay;
            cue.fittings=aircraft.GetComponent<AirStoreFittings>(); cue.began=Time.time;
            visual.transform.SetParent(holder.transform,true);
            visual.transform.rotation=nativeItem.rotation;
            if(internalBay) visual.SetActive(false);
            else cue.Release();
        }

        private void Release()
        {
            if(!item || !model || !Datum.origin) {Destroy(gameObject);return;}
            model.position=item.position; model.rotation=item.rotation; model.gameObject.SetActive(true);
            // Sent to a map pin: its own run flies it from here (the fall, the water entry and what follows).
            if(MapStoreTicket.Depart(model.gameObject)) {Released=HandedOver=true;Destroy(gameObject);return;}
            start=GlobalPositionExtensions.ToGlobalPosition(model.position);
            float y=Datum.LocalSeaY, obstruction=float.NegativeInfinity;
            var top=model.position+Vector3.up*.1f;
            // The original terrain mesh uses layer 6. A ship or building above it is also a dry surface.
            foreach(var hit in Physics.RaycastAll(top,Vector3.down,Mathf.Max(.2f,top.y-y+1f),Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                var c=hit.collider;
                if(!c || c.transform.IsChildOf(plane.transform)) continue;
                var unit=c.GetComponentInParent<Unit>();
                if(c.gameObject.layer!=6 && (!unit || unit==plane)) continue;
                obstruction=Mathf.Max(obstruction,hit.point.y);
            }
            sea=obstruction<y && Undertow.Ocean.WaterColumn.DepthAt(start.x,start.z)>0f;
            var surface=new Vector3(top.x,sea?y:Mathf.Max(y,obstruction),top.z);
            end=GlobalPositionExtensions.ToGlobalPosition(surface);
            releasedAt=Time.time;
            flightSeconds=Mathf.Clamp((top.y-surface.y)*.03f,.32f,2.4f);
            Released=true;
        }

        private void LateUpdate()
        {
            if(!model || !plane || !Datum.origin) {Destroy(gameObject);return;}
            if(!Released)
            {
                if(!waiting || !fittings || !item || plane.disabled || Time.time-began>6f) {Destroy(gameObject);return;}
                model.position=item.position;
                if(fittings.BayFraction<.75f) return;
                Release();
                if(!Released || HandedOver) return;
            }
            if(HandedOver) return;
            float t=Mathf.Clamp01((Time.time-releasedAt)/flightSeconds);
            Vector3 target=GlobalPositionExtensions.ToLocalPosition(end);
            model.position=Vector3.Lerp(GlobalPositionExtensions.ToLocalPosition(start),target,Mathf.SmoothStep(0,1,t));
            if(t<1) return;
            SurfaceReached=true;
            float rest=Time.time-releasedAt-flightSeconds;
            if(sea)
            {
                model.position=target-Vector3.up*Mathf.Min(1.4f,rest*1.8f);
                if(!WaterEntered && model.position.y<=Datum.LocalSeaY)
                {
                    WaterEntered=true; StoreWake.Attach(model.gameObject,false);
                }
            }
            if(rest>=.25f && MapStoreTicket.Depart(model.gameObject)) {Destroy(gameObject);return;}
            if(rest>1.5f) Destroy(gameObject);
        }
    }
}
