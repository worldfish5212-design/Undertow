using System.IO;
using System.Linq;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Boss
{
    internal static class K99BRegistration
    {
        internal static readonly SubmarineSpec Spec=new SubmarineSpec {
            Key=K99BManifest.Key,DisplayName="K-99B Abyssal Lance",Code="K-99B",
            Description=Content.EncyclopediaCatalog.FortressDescription,DonorKey="Corvette1",MassKg=50000000,
            LengthM=244,BeamM=44,HeightM=21.6f,Nuclear=true,TorpedoTubes=4,HeavyTubes=6,
            PriceMillions=4200,CommissionPriceMillions=600,DonationRequiredMillions=200,
            WorkingDepth=400,CrushDepth=600,PeriscopeDepth=24.5f,MaxSubmergedKnots=25,
            MaxSurfacedKnots=14,SilentMaxKnots=8,CavitationKnots=10,NoiseFloorKnots=6,SignatureRef=115
        };
        internal static void Register(Encyclopedia e)
        {
            if(!File.Exists(Path.Combine(K99BManifest.Folder,K99BManifest.Glb)) ||
               !File.Exists(Path.Combine(K99BManifest.Folder,K99BManifest.Json))) return;
            if(!Application.isBatchMode) K99BGlbLoader.Begin();
            if(SubmarineSpecs.Find(Spec.Key)==null) SubmarineSpecs.RegisterBoss(Spec);
        }
        internal static void Prepare(GameObject prefab)
        {
            foreach(var r in prefab.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff=true;
            foreach(var lod in prefab.GetComponentsInChildren<LODGroup>(true)) lod.enabled=false;
            foreach(var t in prefab.GetComponentsInChildren<Turret>(true))
                if(t.gameObject!=prefab && !t.GetComponent<ShipPart>()) t.gameObject.SetActive(false);
            prefab.AddComponent<K99BBossController>();
        }
    }
}
