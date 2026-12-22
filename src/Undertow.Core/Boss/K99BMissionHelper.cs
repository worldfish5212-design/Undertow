using UnityEngine;
using System.Linq;
using Undertow.Platform;

namespace Undertow.Boss
{
    // Scenario opt-in. The mission supplies an already spawned CV and its escorts.
    public sealed class K99BMissionHelper : MonoBehaviour
    {
        Ship carrier;
        float next;
        internal bool Linked {get{return carrier && !carrier.disabled && carrier.NetworkHQ==GetComponent<Ship>().NetworkHQ;}}
        internal static Vector3 Offset(float bearing,float distance)
        {
            float angle=bearing*Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(angle)*distance,-58,Mathf.Cos(angle)*distance);
        }
        public static Ship SpawnHidden(Ship cv,params Ship[] escorts)
        {
            if(!cv || !cv.IsServer || cv.disabled || !cv.NetworkHQ || !GameEncyclopedia.Current || escorts==null ||
                escorts.Any(e=>!e || e.NetworkHQ!=cv.NetworkHQ)) return null;
            var def=GameEncyclopedia.Current.ships.FirstOrDefault(d=>d && d.jsonKey==K99BManifest.Key);
            var grid=Ocean.WaterColumn.Grid;
            if(!def || grid==null) return null;
            for(int i=0;i<32;i++)
            {
                var p=cv.transform.position+Offset(Random.Range(0f,360f),Random.Range(15000f,30000f));
                p.y=Datum.LocalSeaY-58;
                var pos=p.ToGlobalPosition();
                if(pos.x<grid.MinX+grid.Cell || pos.z<grid.MinZ+grid.Cell ||
                   pos.x>grid.NodeX(grid.Nx-2) || pos.z>grid.NodeZ(grid.Nz-2) ||
                   grid.SampleShallowest(pos.x,pos.z)<120 || SubmarinePlatform.EchoDepth(p)<120 ||
                   Physics.CheckBox(p,new Vector3(30,20,130),Quaternion.identity,
                       Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) continue;
                var ship=NetworkSceneSingleton<Spawner>.i.SpawnShip(def.unitPrefab,p.ToGlobalPosition(),
                    Quaternion.identity,cv.NetworkHQ,"K99B_CSG_"+cv.NetId,1f,true);
                if(!ship) return null;
                var boat=ship.GetComponent<SubmarinePlatform>();
                boat.OrderedDepth=65;boat.SilentRunning=true;
                ship.gameObject.AddComponent<K99BMissionHelper>().carrier=cv;
                return ship;
            }
            return null;
        }
        void FixedUpdate()
        {
            if(GetComponent<Ship>().disabled || !Linked || !carrier.IsServer || Time.time<next) return;
            next=Time.time+1;
            foreach(var hq in FactionRegistry.GetAllHQs())
                if(hq && hq!=carrier.NetworkHQ) hq.RpcUpdateTrackingInfo(carrier.persistentID);
        }
    }
}
