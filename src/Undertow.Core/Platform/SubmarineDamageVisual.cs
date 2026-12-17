using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Platform
{
    // Identifies the boat's own exterior after the native part leaves its original position.
    internal sealed class SubmarineSectionLook : MonoBehaviour { }

    internal sealed class SubmarineDamageVisual : MonoBehaviour
    {
        private static readonly int HitPoints = Shader.PropertyToID("_HitPoints");
        private static readonly FieldInfo Fragmented = AccessTools.Field(typeof(UnitPart), "fragmented");
        private static readonly string[] Keys = { "stern", "Root", "bow", "sail" };
        private static readonly Dictionary<string,GameObject> SectionAssets = new Dictionary<string,GameObject>();
        private sealed class Region
        {
            internal string key;
            internal ShipPart part;
            internal float originalHP;
            internal float painted = -1f;
            internal bool detached;
            internal Transform root;
            internal readonly List<Renderer> paint = new List<Renderer>();
            internal readonly List<MeshRenderer> accessories = new List<MeshRenderer>();
            internal readonly List<Renderer>[] levels = {new List<Renderer>(), new List<Renderer>(), new List<Renderer>()};
            internal LODGroup lod;
        }
        private readonly Region[] regions = new Region[4];
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly Dictionary<Renderer,int> levels = new Dictionary<Renderer,int>();
        private readonly List<KeyValuePair<Renderer,int>> caps = new List<KeyValuePair<Renderer,int>>();
        private Ship ship;
        private SubmarineSpec spec;
        private Transform model;
        private LODGroup stockLod;
        private float nextCheck, sternZ, bowZ;
        private bool ready, failed;
        private bool authored;

        internal void Bind(Ship native, Transform original, SubmarineSpec type)
        {
            ship = native; model = original; spec = type;
            stockLod = ship.GetComponent<LODGroup>();
            if (stockLod)
            {
                LOD[] lods = stockLod.GetLODs();
                for (int i = 0; i < Mathf.Min(3,lods.Length); i++)
                    foreach (var renderer in lods[i].renderers) if (renderer) levels[renderer] = i;
            }
            var parts = ship.GetComponentsInChildren<ShipPart>(true);
            var template = ship.definition ? ship.definition.unitPrefab : null;
            var templateParts = template ? template.GetComponentsInChildren<ShipPart>(true) : new ShipPart[0];
            // The pack supplies named pieces. The loose model uses these equivalent objects on its Corvette1 host.
            string[] loose = {"stern1", ship.name, "bow1", "sideL"};
            for (int i = 0; i < regions.Length; i++)
            {
                ShipPart part = i == 1 ? ship.GetComponent<ShipPart>() : Array.Find(parts, p => p.name == Keys[i]);
                if (!part) part = Array.Find(parts, p => p.name == loose[i]);
                if (!part) { enabled = false; return; }
                // A joining client may already have received damage on its instance.
                ShipPart full = i == 1 && template ? template.GetComponent<ShipPart>() :
                    Array.Find(templateParts, p => p.name == part.name);
                float capacity = full && full.hitPoints > 0f ? full.hitPoints : part.hitPoints;
                regions[i] = new Region { key=Keys[i], part=part, originalHP=Mathf.Max(1f,capacity) };
            }
            sternZ = JointZ(regions[0].part,regions[1].part);
            bowZ = JointZ(regions[1].part,regions[2].part);
            // A donor's hull sections may use a common local pivot. Its loose exterior is still keyed to the real ship.
            if (sternZ >= bowZ)
            {
                float z = transform.InverseTransformPoint(model.position).z;
                sternZ = z - spec.LengthM/6f; bowZ = z + spec.LengthM/6f;
            }
            // With authored capped shells the continuous model keeps partial-hit paint.
            // Only one component may cut or reparent its renderers.
            authored = GetComponent<Content.SubmarineBattleDamage>();
            if (authored)
            {
                foreach (var mesh in model.GetComponentsInChildren<MeshRenderer>(true))
                    regions[Owner(mesh)].paint.Add(mesh);
                ready=true;
            }
            else foreach (var r in regions) r.part.onDetachFromParent += NativeDetached;
        }

        private float JointZ(ShipPart aft, ShipPart fore)
        {
            Bounds a = BoundsOnShip(aft), b = BoundsOnShip(fore);
            return (a.max.z + b.min.z) * 0.5f;
        }

        private Bounds BoundsOnShip(ShipPart part)
        {
            var collider = part.GetComponent<MeshCollider>();
            if (!collider || !collider.sharedMesh) return new Bounds(transform.InverseTransformPoint(part.transform.position), Vector3.zero);
            var local = collider.sharedMesh.bounds;
            var m = transform.worldToLocalMatrix * collider.transform.localToWorldMatrix;
            var bounds = new Bounds(m.MultiplyPoint3x4(local.center),Vector3.zero);
            for (int i=0;i<8;i++)
                bounds.Encapsulate(m.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents,
                    new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1))));
            return bounds;
        }

        private void NativeDetached(ShipPart part) { Refresh(); }
        private void LateUpdate()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.15f;
            Refresh();
        }
        private static bool Lost(ShipPart p)
        {
            return !p || p.IsDetached() || (Fragmented != null && (bool)Fragmented.GetValue(p));
        }

        private void Refresh()
        {
            if (failed || !ship || !model || regions[3] == null) return;
            if (!ready)
            {
                bool changed = ship.disabled;
                foreach (var r in regions) changed |= Lost(r.part) || r.part.hitPoints < r.originalHP - 0.01f;
                if (!changed) return;
                try { Prepare(); }
                catch(Exception ex)
                {
                    failed=true;
                    enabled=false;
                    UndertowPlugin.Log.LogWarning("Submarine "+spec.Key+" damage exterior could not be prepared: "+ex);
                    return;
                }
                ready = true;
            }
            bool opened = false;
            foreach (var r in regions)
            {
                if (authored && !r.part) continue;
                if (!authored && !r.detached && Lost(r.part)) { Transfer(r); opened = true; }
                float hp = r.detached ? 0f : Mathf.Clamp01(r.part.hitPoints/r.originalHP)*100f;
                if (ship.disabled) hp = Mathf.Min(hp,18f);
                if (Mathf.Abs(hp-r.painted)>0.01f || opened) Paint(r,hp);
            }
            if (opened)
                foreach (var item in caps)
                    if (item.Key) item.Key.forceRenderingOff = !regions[item.Value/4].detached && !regions[item.Value%4].detached;
        }

        private static GameObject Asset(string unitKey)
        {
            GameObject prefab;
            if (SectionAssets.TryGetValue(unitKey,out prefab) && prefab) return prefab;
            string id = unitKey.Substring(3).ToLowerInvariant();
            string path = "assets/blueprinter/mods/undertow/"+id+"/ut_"+id+"_sections.prefab";
            foreach (var bundle in AssetBundle.GetAllLoadedAssetBundles())
            {
                if (!bundle.Contains(path)) continue;
                prefab = bundle.LoadAsset<GameObject>(path);
                if (prefab) SectionAssets[unitKey] = prefab;
                return prefab;
            }
            return null;
        }

        private static bool Cut(string name)
        {
            return name == "Hull" || name == "Hull_LOD1" || name == "Hull_LOD2" ||
                name == "Marks_Hull" || name.StartsWith("Marks_Hull_LOD",StringComparison.Ordinal) ||
                name.StartsWith("FlankArray_",StringComparison.Ordinal);
        }

        private void Prepare()
        {
            var originals = model.GetComponentsInChildren<MeshRenderer>(true);
            GameObject prefab = Asset(spec.Key);
            // Embedded art can be checked before touching the scene, including on a mod-loader build
            // that cannot deserialize the optional fallback appearance.
            if (!prefab) SubmarineLooseSections.CheckStyle();
            GameObject staged = prefab ? Instantiate(prefab,transform,false) : null;
            if (staged) staged.SetActive(false);
            var maskedOriginals=new List<MeshRenderer>();
            try
            {
                for (int i=0;i<regions.Length;i++)
                {
                    var r = regions[i];
                    var section = staged && i!=3 ? staged.transform.Find("Section_"+r.key) : null;
                    r.root = section ? section : new GameObject().transform;
                    r.root.name = "UT_Damage_"+r.key;
                    r.root.SetParent(transform,section);
                    r.root.gameObject.AddComponent<SubmarineSectionLook>();
                    if (!section) continue;
                    r.lod = section.GetComponent<LODGroup>();
                    foreach (var mesh in section.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        int level = LevelOf(mesh.transform,section);
                        r.levels[level].Add(mesh);
                        if (mesh.name.StartsWith("Cap_",StringComparison.Ordinal))
                        {
                            int neighbour = Array.IndexOf(Keys,mesh.name.Substring(4));
                            if (neighbour >= 0) caps.Add(new KeyValuePair<Renderer,int>(mesh,i*4+neighbour));
                            mesh.forceRenderingOff = true;
                        }
                        else r.paint.Add(mesh);
                    }
                }
                bool precut = regions[0].paint.Count>0 && regions[1].paint.Count>0 && regions[2].paint.Count>0;
                foreach (var mesh in originals)
                {
                    if (!mesh || mesh.forceRenderingOff) continue;
                    if (Cut(mesh.name) && (precut || SliceLoose(mesh)))
                    {
                        maskedOriginals.Add(mesh);
                        mesh.forceRenderingOff = true;
                        continue;
                    }
                    var r = regions[Owner(mesh)];
                    r.accessories.Add(mesh);
                    r.paint.Add(mesh);
                }
                foreach (var r in regions) ApplyLods(r);
                UndertowPlugin.Log.LogInfo("Submarine damage exterior "+spec.Key+": "+(precut?"signed section prefab":"loose model")+
                                         ", "+caps.Count+" cut faces");
            }
            catch
            {
                foreach(var renderer in maskedOriginals) if(renderer) renderer.forceRenderingOff=false;
                foreach(var region in regions)
                    if(region.root) {region.root.gameObject.SetActive(false);Destroy(region.root.gameObject);}
                throw;
            }
            finally {if(staged) Destroy(staged);}
        }

        private static int LevelOf(Transform t, Transform stop)
        {
            for (; t && t!=stop; t=t.parent)
            {
                if (t.name=="LOD1") return 1;
                if (t.name=="LOD2") return 2;
            }
            return 0;
        }
        private int Owner(MeshRenderer renderer)
        {
            string n = renderer.name;
            if (n.StartsWith("Sail",StringComparison.Ordinal) || n.StartsWith("Mast_",StringComparison.Ordinal) ||
                n.StartsWith("Badge",StringComparison.Ordinal) || n.StartsWith("Marks_Sail",StringComparison.Ordinal)) return 3;
            if (n.StartsWith("Propeller",StringComparison.Ordinal) || n.StartsWith("Duct",StringComparison.Ordinal) ||
                n.StartsWith("SternPlane",StringComparison.Ordinal) || n.StartsWith("TowedArray",StringComparison.Ordinal)) return 0;
            if (n.StartsWith("TubeDoor",StringComparison.Ordinal) || n.StartsWith("BowPlane",StringComparison.Ordinal)) return 2;
            float z = transform.InverseTransformPoint(renderer.bounds.center).z;
            return z < sternZ ? 0 : z > bowZ ? 2 : 1;
        }

        private void ApplyLods(Region r)
        {
            if (r.levels[0].Count==0 && r.levels[1].Count==0 && r.levels[2].Count==0) return;
            if (!r.lod) r.lod = r.root.gameObject.AddComponent<LODGroup>();
            var stock = stockLod ? stockLod.GetLODs() : new LOD[0];
            float[] defaults = {0.12f,0.035f,0.0001f};
            var lods = new List<LOD>();
            for (int i=0;i<3;i++)
                if (r.levels[i].Count!=0)
                    lods.Add(new LOD(stock.Length>i ? stock[i].screenRelativeTransitionHeight : defaults[i],r.levels[i].ToArray()));
            if (lods.Count==1) lods[0]=new LOD(0.0001f,lods[0].renderers);
            r.lod.SetLODs(lods.ToArray());
            r.lod.RecalculateBounds();
            if (stockLod && !r.detached) { r.lod.size=stockLod.size; r.lod.localReferencePoint=transform.InverseTransformPoint(stockLod.transform.TransformPoint(stockLod.localReferencePoint)); }
        }

        private void Transfer(Region r)
        {
            r.detached = true;
            if (!r.part)
            {
                if (r.root) r.root.gameObject.SetActive(false);
                foreach (var mesh in r.accessories) if (mesh) mesh.forceRenderingOff=true;
                return;
            }
            var oldFrames = new Dictionary<Transform,Transform>();
            foreach (var mr in r.accessories)
            {
                if (!mr) continue;
                var old = mr.transform.parent;
                Transform frame;
                if (!oldFrames.TryGetValue(old,out frame))
                {
                    frame=new GameObject("Pose_"+old.name).transform;
                    frame.SetParent(old,false);
                    frame.SetParent(r.root,true);
                    oldFrames.Add(old,frame);
                }
                mr.transform.SetParent(frame,false);
                int level;
                r.levels[levels.TryGetValue(mr,out level)?level:LevelOf(old,model)].Add(mr);
            }
            if (stockLod)
            {
                LOD[] lods=stockLod.GetLODs();
                for (int i=0;i<lods.Length;i++)
                    lods[i].renderers=Array.FindAll(lods[i].renderers,renderer => !r.accessories.Contains(renderer as MeshRenderer));
                stockLod.SetLODs(lods);
            }
            r.root.SetParent(r.part.transform,true);
            ApplyLods(r);
        }

        private void Paint(Region r,float hp)
        {
            foreach (var renderer in r.paint)
            {
                if (!renderer) continue;
                var mats = renderer.sharedMaterials;
                for (int i=0;i<mats.Length;i++)
                {
                    if (!mats[i] || !mats[i].HasProperty(HitPoints)) continue;
                    renderer.GetPropertyBlock(block,i);
                    block.SetFloat(HitPoints,hp);
                    renderer.SetPropertyBlock(block,i);
                }
            }
            r.painted = hp;
        }

        private bool SliceLoose(MeshRenderer renderer)
        {
            var mf = renderer.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh || !mf.sharedMesh.isReadable) return false;
            var parents = new[] {regions[0].root, regions[1].root, regions[2].root};
            MeshRenderer[] faces;
            int level;
            if (!levels.TryGetValue(renderer,out level)) level = LevelOf(renderer.transform,model);
            var generated = SubmarineLooseSections.Cut(renderer,transform,sternZ,bowZ,parents,
                                                       spec.Key.ToLowerInvariant(),level,out faces);
            for (int i=0;i<3;i++)
                if (generated[i]) { regions[i].paint.Add(generated[i]); regions[i].levels[level].Add(generated[i]); }
            int[] owners={0,1,1,2}, neighbours={1,0,2,1};
            for(int i=0;i<faces.Length;i++)
                if(faces[i])
                {
                    var owner=regions[owners[i]];
                    owner.paint.Add(faces[i]); owner.levels[level].Add(faces[i]);
                    caps.Add(new KeyValuePair<Renderer,int>(faces[i],owners[i]*4+neighbours[i]));
                }
            return generated[0] || generated[1] || generated[2];
        }

        private void OnDestroy()
        {
            foreach(var r in regions) if(r!=null && r.part) r.part.onDetachFromParent -= NativeDetached;
        }
    }
}
