using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Undertow.Content
{
    // Keep the original native mount and its components intact. Only its rendered meshes
    // are offset to the approved airframe's support. A moving turret/rail keeps its animation.
    internal sealed class StockStoreAppearance
    {
        private sealed class Pair
        {
            internal MeshRenderer Source,View;
            internal bool Off;
        }
        private readonly List<Pair> pairs=new List<Pair>();
        private readonly Dictionary<LODGroup,LOD[]> levels=new Dictionary<LODGroup,LOD[]>();
        private readonly Transform root,anchor;
        private readonly float top;
        internal static float Top(Transform visual,Vector3 normal)
        {
            float highest=float.NegativeInfinity;
            foreach(var r in visual.GetComponentsInChildren<MeshRenderer>(true)){
                var f=r.GetComponent<MeshFilter>();if(!f || !f.sharedMesh)continue;
                var b=f.sharedMesh.bounds;
                for(int i=0;i<8;i++){
                    var local=b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                    highest=Mathf.Max(highest,Vector3.Dot(f.transform.TransformPoint(local)-visual.position,normal));
                }
            }
            return float.IsNegativeInfinity(highest)?0:highest;
        }
        internal StockStoreAppearance(Transform source,Transform target)
        {
            root=source;anchor=target;top=Top(source,source.up);
            foreach(var mr in source.GetComponentsInChildren<MeshRenderer>(true)){
                var filter=mr.GetComponent<MeshFilter>();if(!filter || !filter.sharedMesh || mr.forceRenderingOff)continue;
                var echo=new GameObject("UT_Aligned_"+mr.name);
                echo.layer=mr.gameObject.layer;echo.transform.SetParent(mr.transform,false);
                echo.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
                var view=echo.AddComponent<MeshRenderer>();
                view.sharedMaterials=mr.sharedMaterials;view.shadowCastingMode=mr.shadowCastingMode;view.receiveShadows=mr.receiveShadows;
                view.lightProbeUsage=mr.lightProbeUsage;view.reflectionProbeUsage=mr.reflectionProbeUsage;
                view.renderingLayerMask=mr.renderingLayerMask;
                AirframePartLook.CopyBlocks(mr,view);
                pairs.Add(new Pair{Source=mr,View=view,Off=mr.forceRenderingOff});
                mr.forceRenderingOff=true;
            }
            foreach(var group in source.GetComponentsInChildren<LODGroup>(true)){
                var original=group.GetLODs();var updated=group.GetLODs();bool changed=false;
                for(int i=0;i<updated.Length;i++){
                    var rr=updated[i].renderers;
                    for(int j=0;j<rr.Length;j++){var p=pairs.FirstOrDefault(v=>v.Source==rr[j]);if(p!=null){rr[j]=p.View;changed=true;}}
                    updated[i].renderers=rr;
                }
                if(changed){levels[group]=original;group.SetLODs(updated);}
            }
        }
        internal void Update(bool visible)
        {
            if(!root || !anchor)return;
            var origin=anchor.position-anchor.up*top;
            var rotation=anchor.rotation*Quaternion.Inverse(root.rotation);
            foreach(var pair in pairs){
                if(!pair.View || !pair.Source)continue;
                pair.View.transform.SetPositionAndRotation(origin+rotation*(pair.Source.transform.position-root.position),rotation*pair.Source.transform.rotation);
                pair.View.enabled=visible && pair.Source.enabled;
            }
        }
        internal void Clear()
        {
            foreach(var pair in levels)if(pair.Key)pair.Key.SetLODs(pair.Value);
            foreach(var p in pairs){
                if(p.Source)p.Source.forceRenderingOff=p.Off;
                if(p.View){p.View.enabled=false;Object.Destroy(p.View.gameObject);}
            }
        }
    }
}
