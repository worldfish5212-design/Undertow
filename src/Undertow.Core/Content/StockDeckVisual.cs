using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>References the player's installed stock mesh for the two conventional deck inventory entries.</summary>
    internal static class StockDeckVisual
    {
        private static readonly Dictionary<string,GameObject> cache=new Dictionary<string,GameObject>();
        private static Transform shelf;
        internal static bool Supports(string model) { return model=="AGM-99" || model=="AShM-300"; }

        internal static GameObject Find(string model)
        {
            GameObject visual;
            if (cache.TryGetValue(model,out visual) && visual) return visual;
            foreach (var info in Resources.FindObjectsOfTypeAll<WeaponInfo>())
            {
                if (!info || (info.weaponName!=model && info.shortName!=model) || !info.weaponPrefab) continue;
                var template=info.weaponPrefab.transform;
                var lod=template.GetComponentInChildren<LODGroup>(true);
                Renderer[] renderers=lod && lod.lodCount>0 ? lod.GetLODs()[0].renderers : null;
                // The native AShM1 has a real body, wings and fins, but its single LOD renderer list is empty.
                if(renderers==null || !System.Array.Exists(renderers,r=>r is MeshRenderer && r.enabled && r.GetComponent<MeshFilter>()))
                    renderers=template.GetComponentsInChildren<MeshRenderer>(true);
                if (!shelf)
                {
                    shelf=new GameObject("UT_StockDeckVisuals").transform;
                    shelf.gameObject.SetActive(false);
                }
                visual=new GameObject("UT_StockVisual_"+model);
                visual.transform.SetParent(shelf,false);
                foreach(var renderer in renderers)
                {
                    var source=renderer as MeshRenderer;
                    if (!source || !source.enabled || !source.gameObject.activeSelf) continue;
                    var filter=source.GetComponent<MeshFilter>();
                    if (!filter || !filter.sharedMesh) continue;
                    var part=new GameObject(source.name).transform;
                    part.SetParent(visual.transform,false);
                    part.localPosition=template.InverseTransformPoint(source.transform.position);
                    part.localRotation=Quaternion.Inverse(template.rotation)*source.transform.rotation;
                    var relative=template.worldToLocalMatrix*source.transform.localToWorldMatrix;
                    part.localScale=relative.lossyScale;
                    part.gameObject.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
                    part.gameObject.AddComponent<MeshRenderer>().sharedMaterials=source.sharedMaterials;
                }
                if (visual.transform.childCount>0) { cache[model]=visual;return visual; }
                Object.Destroy(visual);
            }
            return null;
        }
    }
}
