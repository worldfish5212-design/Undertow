using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Undertow.Visuals;
using Object = UnityEngine.Object;

namespace Undertow.Content
{
    // Links authored renderers to the local aircraft's existing damageable parts.
    // Native hits, joints, rigidbodies and destruction are owned by the game.
    public sealed class AircraftDamageVisual : MonoBehaviour
    {
        private Aircraft aircraft;
        private readonly Dictionary<string, AirframePartLook> looks = new Dictionary<string, AirframePartLook>(StringComparer.Ordinal);
        private readonly List<MeshRenderer> replaced = new List<MeshRenderer>();
        private readonly List<MeshRenderer> interiors = new List<MeshRenderer>();
        private Material[] staticInterior;
        private Material[] currentInterior;
        private readonly List<SectionEnd> ends = new List<SectionEnd>();
        private readonly List<AircraftJointEnd> jointEnds = new List<AircraftJointEnd>();
        private bool initialized;
        private sealed class SectionEnd { public Renderer Face; public AirframePartLook Side, Other; }
        public int SectionCount { get; private set; }
        public int BindingCount { get { return looks.Count; } }
        public int DebrisCount { get; private set; }
        public int OriginalHidden { get { return replaced.Count(r => r && r.forceRenderingOff); } }
        public int OpenEndCount { get { return ends.Count(e => e.Face && !e.Face.forceRenderingOff); } }
        public int InteriorSectionCount { get { return interiors.Count; } }
        internal Transform BadgeSockets { get; private set; }
        internal void SetInteriorMaterials(Material[] materials)
        {
            currentInterior=materials;
            foreach(var piece in interiors) if(piece)
            {
                var owner=piece.GetComponentInParent<AirframePartLook>();
                piece.sharedMaterials=owner && (owner.Chunk || owner.Fragmented) ? staticInterior : materials;
            }
        }
        public string LastDebrisMesh { get; private set; }
        public bool AppliedDisable { get; private set; }

        internal static void Ensure(Aircraft plane, string key)
        {
            if (key != "UT_Angler" && key != "UT_Skua") return;
            if (!plane.GetComponent<AircraftDamageVisual>()) plane.gameObject.AddComponent<AircraftDamageVisual>().aircraft = plane;
        }

        private void Start()
        {
            if (!aircraft || !aircraft.definition) return;
            try
            {
                var parts = aircraft.GetComponentsInChildren<UnitPart>(true).Concat(aircraft.partLookup ?? new List<UnitPart>()).Where(p => p).Distinct().ToList();
                string key = aircraft.definition.jsonKey;
                var rootPart = aircraft.GetComponent<UnitPart>();
                if (!rootPart) return;
                foreach (var part in parts)
                {
                    string id = part == rootPart ? "Root" : part.name;
                    if (looks.ContainsKey(id)) continue;
                    var look = part.gameObject.AddComponent<AirframePartLook>();
                    look.Bind(this, part);
                    looks.Add(id, look);
                }
                var lod = aircraft.GetComponent<LODGroup>();
                var all = parts.SelectMany(p => p.GetComponentsInChildren<MeshRenderer>(true)).Distinct().ToArray();
                if (key == "UT_Angler" || key == "UT_Skua") InstallSections(key, rootPart, all, lod);
                var originals = new HashSet<MeshRenderer>(replaced);
                foreach (var mesh in all)
                {
                    if (!mesh || originals.Contains(mesh) || mesh.gameObject == aircraft.gameObject ||
                        !mesh.name.StartsWith("UT_", StringComparison.Ordinal) || !MeshOf(mesh)) continue;
                    var nearest = mesh.GetComponentInParent<AirframePartLook>();
                    if (nearest) nearest.Add(mesh, Detail(mesh.name));
                }
                jointEnds.AddRange(AircraftJointEnd.Install(aircraft,key,looks));
                aircraft.onDisableUnit += Disabled;
                initialized = true;
                RefreshEnds();
                if (aircraft.disabled) Disabled(aircraft);
                UndertowPlugin.Log.LogInfo("Undertow airframe visuals " + key + " owners=" + looks.Count + " sections=" + SectionCount + " replaced=" + replaced.Count);
            }
            catch (Exception ex) { UndertowPlugin.Log.LogError("Undertow airframe appearance: " + ex); }
        }

        private static int Detail(string name)
        {
            return name.EndsWith("_LOD2",StringComparison.Ordinal)?2:name.EndsWith("_LOD1",StringComparison.Ordinal)?1:0;
        }
        internal static Mesh MeshOf(Renderer r) { var mf = r.GetComponent<MeshFilter>(); return mf ? mf.sharedMesh : null; }

        // 0.10.12 substitutes baked damage pieces even on an intact aircraft. Split the changed
        // shells once per refit using the same coordinates as aircraft_sections.json.
        // The edits are remote from the cuts, so keep all authored joint caps and damage nodes.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, Dictionary<string, Mesh>>
            refitPieces = new System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, Dictionary<string, Mesh>>();

        private static void RefitSection(string id, string part, MeshRenderer source, MeshRenderer target, int level, Transform templateRoot)
        {
            bool angler = id == "ut_angler";
            string shell = level == 0 ? "UT_Fuselage" : "UT_Fuselage_LOD" + level;
            bool wing = !angler && source.name.StartsWith("UT_Wing_", StringComparison.Ordinal);
            if (!wing && source.name != shell && (angler || source.name != "UT_Interior")) return;
            var mesh = source.GetComponent<MeshFilter>().sharedMesh;
            if (!mesh || !mesh.isReadable || mesh.hideFlags != HideFlags.HideAndDontSave) return;
            Dictionary<string, Mesh> pieces;
            if (refitPieces.TryGetValue(mesh, out pieces) &&
                (pieces.Count == 0 || !pieces.ContainsKey(part) || pieces.Values.Any(m => !m || m.vertexCount == 0)))
            {
                // Other live airframes may still own the surviving sections.
                refitPieces.Remove(mesh);
                foreach (var survivor in pieces.Values)
                    if (survivor) survivor.hideFlags &= ~HideFlags.DontUnloadUnusedAsset;
                pieces = null;
            }
            if (pieces == null)
            {
                var names = new[] { angler ? "exhaust" : "fuselage_R", "Root", "fuselage_F" };
                var cuts = angler ? new[] { -2.025f, 1.33f } : new[] { -1.97f, 1.83f };
                // The pack's baked wing sections predate the livery UVs. Use the
                // same model-space cut planes as art/damage/aircraft_sections.json.
                var model = Matrix4x4.identity;
                if (wing)
                {
                    bool left = source.name.StartsWith("UT_Wing_L", StringComparison.Ordinal);
                    names = left ? new[] { "wingtip_L", "wing3_L", "wing2_L", "wing1b_L" }
                                 : new[] { "wing1b_R", "wing2_R", "wing3_R", "wingtip_R" };
                    cuts = left ? new[] { -9.55f, -6.81f, -4.35f } : new[] { 4.35f, 6.81f, 9.55f };
                    var original = templateRoot.GetComponentsInChildren<MeshFilter>(true).Single(f => f.name == source.name);
                    model = templateRoot.worldToLocalMatrix * original.transform.localToWorldMatrix;
                }
                var cells = SectionGeometry.Slabs(names, cuts, wing ? Vector3.right : Vector3.forward);
                SectionGeometry.Family family;
                using (var reader = new System.IO.StreamReader(MeshResource.Open("Undertow.Breakup.json")))
                    family = SectionGeometry.ReadFamily(reader.ReadToEnd(), "aircraft");
                var split = SectionGeometry.Split(mesh, model, cells, false, family, id, level);
                pieces = new Dictionary<string, Mesh>();
                foreach (var pair in split)
                {
                    var baked = pair.Value.Outside.Bake("UTRF_" + source.name + "_" + pair.Key, mesh.subMeshCount);
                    baked.hideFlags = HideFlags.HideAndDontSave;
                    pieces.Add(pair.Key, baked);
                }
                refitPieces.Add(mesh, pieces);
            }
            target.GetComponent<MeshFilter>().sharedMesh = pieces[part];
        }

        private readonly List<MeshRenderer> wholeShell = new List<MeshRenderer>();
        private readonly List<MeshRenderer> cutShell = new List<MeshRenderer>();
        internal void SeparateShell(List<MeshRenderer> affected)
        {
            if(wholeShell.Count==0 || !affected.Any(cutShell.Contains)) return;
            foreach(var r in wholeShell) if(r) r.forceRenderingOff=true;
            foreach(var r in cutShell) if(r) { r.enabled=true; r.forceRenderingOff=false; }
            wholeShell.Clear();
        }

        private void InstallSections(string key, UnitPart rootPart, MeshRenderer[] all, LODGroup lod)
        {
            string id = key.ToLowerInvariant();
            string path = "assets/blueprinter/mods/undertow/" + id.Substring(3) + "/" + id + "_sections.prefab";
            var bundle = AssetBundle.GetAllLoadedAssetBundles().FirstOrDefault(b => b.Contains(path));
            var prefab = bundle ? bundle.LoadAsset<GameObject>(path) : null;
            if (!prefab || !lod) return;  // previous content pack retains its intact appearance
            var stages = lod.GetLODs();
            if(stages.Length==0)return;
            var exteriorNames = new HashSet<string>(prefab.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r=>r.transform.parent && r.transform.parent.name=="Exterior").Select(r=>r.name));
            var originalNames=new HashSet<string>();
            var structural=key=="UT_Skua"?new[]{"UT_Fuselage","UT_Wing_L","UT_Wing_R"}:new[]{"UT_Fuselage"};
            foreach(var shell in structural)
                for(int i=0;i<Math.Min(stages.Length,3);i++)
                {
                    string name=shell+(i==0?"":"_LOD"+i);
                    if(!exteriorNames.Contains(name))return;
                    originalNames.Add(name);
                }
            if(exteriorNames.Contains("UT_Interior") && exteriorNames.Contains("UT_Lining"))
            {
                originalNames.Add("UT_Interior"); originalNames.Add("UT_Lining");
            }
            var original = all.Where(r => originalNames.Contains(r.name)).ToDictionary(r => r.name);
            if (original.Count != originalNames.Count) return;
            MeshRenderer interiorSource;
            if(original.TryGetValue("UT_Interior",out interiorSource))
            {
                var displays=aircraft.GetComponent<CockpitDisplays>();
                staticInterior=displays && displays.StaticInteriorMaterials!=null ? displays.StaticInteriorMaterials : interiorSource.sharedMaterials;
                if(displays && displays.Showing) currentInterior=interiorSource.sharedMaterials;
            }
            var templateParts = aircraft.definition.unitPrefab.GetComponentsInChildren<UnitPart>(true);
            var templateRoot = aircraft.definition.unitPrefab.transform;
            var targets = new List<Transform>();
            foreach (Transform built in prefab.transform)
            {
                if (!built.name.StartsWith("Section_", StringComparison.Ordinal)) continue;
                string target = built.name.Substring(8);
                if (!looks.ContainsKey(target) || (target != "Root" && !templateParts.Any(p => p.name == target))) return;
                foreach (var renderer in built.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var ancestry = renderer.transform;
                    while (ancestry != built && !ancestry.name.StartsWith("LOD", StringComparison.Ordinal)) ancestry = ancestry.parent;
                    int level;
                    if (ancestry == built || !int.TryParse(ancestry.name.Substring(3), out level) || level < 0 || level > 2) return;
                    if (renderer.name.StartsWith("Cap_", StringComparison.Ordinal) && !looks.ContainsKey(renderer.name.Substring(4))) return;
                }
                targets.Add(built);
            }
            if (targets.Count != (key == "UT_Skua" ? 11 : 3)) return;
            var added = stages.Select(s => s.renderers.ToList()).ToArray();
            foreach (Transform built in targets)
            {
                string idPart = built.name.Substring(8);
                var look = looks[idPart];
                var reference = idPart == "Root" ? templateRoot : templateParts.First(p => p.name == idPart).transform;
                var node = Object.Instantiate(built.gameObject, look.transform, false).transform;
                node.name = built.name;
                // The live aircraft owns LOD selection for its attached renderers.
                foreach (var nested in node.GetComponentsInChildren<LODGroup>(true))
                {
                    nested.enabled = false;
                    Object.Destroy(nested);
                }
                node.localPosition = reference.InverseTransformPoint(templateRoot.TransformPoint(built.localPosition));
                node.localRotation = Quaternion.Inverse(reference.rotation) * templateRoot.rotation * built.localRotation;
                foreach (Transform levelNode in node)
                {
                    int level;
                    if (!levelNode.name.StartsWith("LOD", StringComparison.Ordinal) || !int.TryParse(levelNode.name.Substring(3), out level)) continue;
                    if(level>=stages.Length){levelNode.gameObject.SetActive(false);continue;}
                    foreach (var renderer in levelNode.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        bool cap = renderer.name.StartsWith("Cap_", StringComparison.Ordinal);
                        if (cap)
                        {
                            ends.Add(new SectionEnd { Face = renderer, Side = look, Other = looks[renderer.name.Substring(4)] });
                            renderer.forceRenderingOff = true;
                        }
                        else
                        {
                            MeshRenderer source;
                            if (original.TryGetValue(renderer.name, out source))
                            {
                                RefitSection(id, idPart, source, renderer, level, templateRoot);
                                if(source.name.StartsWith("UT_Fuselage",StringComparison.Ordinal)) cutShell.Add(renderer);
                                // Wings stay on their individual damage nodes through separation.
                                else if(source.name.StartsWith("UT_Wing_",StringComparison.Ordinal)) { renderer.enabled=true; renderer.forceRenderingOff=false; }
                                renderer.sharedMaterials=source.sharedMaterials;
                                AirframePartLook.CopyBlocks(source, renderer);
                                if(renderer.name=="UT_Interior") interiors.Add(renderer);
                            }
                        }
                        look.Add(renderer, level);
                        added[level].Add(renderer);
                    }
                }
            }
            for (int i = 0; i < stages.Length; i++) stages[i].renderers = added[i].ToArray();
            lod.SetLODs(stages);
            // Keep the complete, authored LOD on an intact airframe. The moving
            // damage pieces take over atomically before detach or debris copying.
            foreach(var r in cutShell) r.forceRenderingOff=true;
            foreach(var mesh in original.Values)
            {
                bool whole=mesh.name.StartsWith("UT_Fuselage",StringComparison.Ordinal);
                if(whole) { wholeShell.Add(mesh); mesh.enabled=true; }
                mesh.forceRenderingOff=!whole;
                replaced.Add(mesh);
            }
            if(interiors.Count>0) AttachCockpitToSection(key,rootPart,all);
            SectionCount = targets.Count;
        }

        private void AttachCockpitToSection(string key,UnitPart rootPart,MeshRenderer[] all)
        {
            // These renderer transforms have zero pivots and aircraft-local geometry.
            // Moving the existing objects preserves the stock cockpit and display references.
            float join=key=="UT_Angler"?1.33f:1.83f;
            var fore=looks["fuselage_F"].transform;
            var aft=looks[key=="UT_Angler"?"exhaust":"fuselage_R"].transform;
            float rearJoin=key=="UT_Angler"?-2.025f:-1.97f;
            BadgeSockets=key=="UT_Angler"?aft:fore;
            foreach(string side in new[]{"Badge_Port","Badge_Stbd"})
                foreach(string suffix in new[]{"","_Right","_Up"})
                {
                    var mark=rootPart.transform.Find(side+suffix);
                    if(mark)mark.SetParent(BadgeSockets,true);
                }
            foreach(var renderer in all)
            {
                if(!renderer || renderer.transform.parent!=rootPart.transform)continue;
                if(!renderer.name.StartsWith("UT_Tac_",StringComparison.Ordinal) && !renderer.name.StartsWith("UT_Lamp_",StringComparison.Ordinal) &&
                    renderer.name!="UT_CrewDoor" && renderer.name!="UT_CrewDoor_LOD1" && renderer.name!="UT_CrewDoor_LOD2")continue;
                var mesh=MeshOf(renderer);
                if(!mesh)continue;
                float position=rootPart.transform.InverseTransformPoint(renderer.transform.TransformPoint(mesh.bounds.center)).z;
                if(position>join)renderer.transform.SetParent(fore,true);
                else if(position<rearJoin)renderer.transform.SetParent(aft,true);
            }
            foreach(var seat in rootPart.GetComponentsInChildren<Transform>(true))
                if(seat.parent==rootPart.transform && seat.name.StartsWith("UT_Crew_",StringComparison.Ordinal) &&
                    rootPart.transform.InverseTransformPoint(seat.position).z>join && !seat.GetComponentInChildren<Pilot>(true))
                    seat.SetParent(fore,true);
        }

        private void Disabled(Unit unused)
        {
            AppliedDisable = true;
            if(staticInterior!=null) SetInteriorMaterials(staticInterior);
            foreach (var look in looks.Values) if (look) look.PaintDamage(0f);
        }

        internal void RefreshEnds()
        {
            if(currentInterior!=null) SetInteriorMaterials(currentInterior);
            foreach(var end in jointEnds) if(end) end.Refresh();
            foreach (var end in ends) if (end.Face)
                end.Face.forceRenderingOff = !end.Side || end.Side.Fragmented || (end.Other && !end.Other.Fragmented && end.Side.Chunk == end.Other.Chunk);
        }

        internal void Debris(string mesh) { DebrisCount++; LastDebrisMesh = mesh; }

        internal void StopDrawingWithAircraft(List<MeshRenderer> separated)
        {
            var lod = aircraft ? aircraft.GetComponent<LODGroup>() : null;
            if (!lod || separated.Count == 0) return;
            var set = new HashSet<Renderer>(separated.Cast<Renderer>());
            var levels = lod.GetLODs();
            for (int i = 0; i < levels.Length; i++)
                levels[i].renderers = levels[i].renderers.Where(r => !set.Contains(r)).ToArray();
            lod.SetLODs(levels);
        }

        private void OnDestroy()
        {
            if (aircraft && initialized) aircraft.onDisableUnit -= Disabled;
        }
    }

    public sealed class AirframePartLook : MonoBehaviour
    {
        private AircraftDamageVisual skin;
        private UnitPart owner;
        private readonly List<MeshRenderer> renderers = new List<MeshRenderer>();
        private readonly Dictionary<MeshRenderer,int> detail = new Dictionary<MeshRenderer,int>();
        private MaterialPropertyBlock block;
        private LODGroup separatedLod;
        private AirframeVisualDebris fragment;
        private static readonly int Hp = Shader.PropertyToID("_HitPoints");
        private static readonly FieldInfo Attachment = typeof(UnitPart).GetField("attachInfo", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo Parent = Attachment == null ? null : Attachment.FieldType.GetField("parentPart");
        private static readonly FieldInfo Split = Attachment == null ? null : Attachment.FieldType.GetField("detachedFromParentPart");
        public bool Fragmented { get; private set; }
        public UnitPart Chunk { get; private set; }
        public int RendererCount { get { return renderers.Count; } }
        public float LastHitPoints { get; private set; }
        public int DebrisMeshes { get; private set; }

        internal void Bind(AircraftDamageVisual visual, UnitPart part)
        {
            skin = visual; owner = part; LastHitPoints = owner.hitPoints;
            owner.OnDetach += Detached;
            // 0.35 propagates parent separation through the same OnDetach event.
            owner.onApplyDamage += Damage;
        }
        internal void Add(MeshRenderer r, int level)
        {
            renderers.Add(r);
            detail.Add(r,level);
        }
        private void Detached(UnitPart p) { MarkSeparation(p); }

        private void MarkSeparation(UnitPart fallback)
        {
            if (!Chunk && !Fragmented && renderers.Count > 0 && skin)
            {
                skin.SeparateShell(renderers);
                skin.StopDrawingWithAircraft(renderers);
                // A remote/distant native detach may occur without a fragment event.
                // Give that moving part an independent LOD until native cleanup.
                if (!GetComponent<LODGroup>())
                {
                    separatedLod = gameObject.AddComponent<LODGroup>();
                    SetLevels(separatedLod,renderers.Where(r=>r).ToLookup(r=>detail[r],r=>(Renderer)r));
                }
            }
            Chunk = fallback;
            for (UnitPart at = owner; at && Parent != null && Split != null; )
            {
                object link = Attachment.GetValue(at);
                if (link == null || (bool)Split.GetValue(link)) { Chunk = at; break; }
                at = (UnitPart)Parent.GetValue(link);
            }
            if (fragment && fragment.enabled && owner.IsDetached()) fragment.Ride(owner.transform);
            if (skin) skin.RefreshEnds();
        }
        private void Damage(UnitPart.OnApplyDamage damage) { PaintDamage(skin && skin.AppliedDisable ? 0f : damage.hitPoints); }

        internal void PaintDamage(float value)
        {
            LastHitPoints = value;
            if (block == null) block = new MaterialPropertyBlock();
            foreach (var r in renderers)
            {
                if (!r) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) if (mats[i] && mats[i].HasProperty(Hp))
                {
                    r.GetPropertyBlock(block, i); block.SetFloat(Hp, value); r.SetPropertyBlock(block, i);
                }
            }
        }

        internal static void CopyBlocks(Renderer from, Renderer to)
        {
            var shared = new MaterialPropertyBlock();
            from.GetPropertyBlock(shared); to.SetPropertyBlock(shared);
            int count = Mathf.Min(from.sharedMaterials.Length, to.sharedMaterials.Length);
            for (int i = 0; i < count; i++) { from.GetPropertyBlock(shared, i); if (!shared.isEmpty) to.SetPropertyBlock(shared, i); }
        }

        private static void SetLevels(LODGroup group, ILookup<int,Renderer> byDetail)
        {
            var tiers=byDetail.OrderBy(t=>t.Key).ToArray();
            if(tiers.Length==0)return;
            var levels=new LOD[tiers.Length];
            for(int i=0;i<tiers.Length;i++)
            {
                float height=i==tiers.Length-1?.0001f:tiers[i].Key==0?.045f:Mathf.Sqrt(.045f*.0001f);
                levels[i]=new LOD(height,tiers[i].ToArray());
            }
            group.SetLODs(levels);
            group.RecalculateBounds();
        }

        internal void NativeFragments()
        {
            if (Fragmented) return;
            if(skin) skin.SeparateShell(renderers);
            Fragmented = true;
            if (separatedLod) { separatedLod.enabled = false; Object.Destroy(separatedLod); }
            if (skin) skin.RefreshEnds();
            PaintDamage(0f);
            // Native detach near the viewer also raises SpawnFragments. The shell is drawn once,
            // on that same native moving part. Fragmentation in place instead uses a short-lived,
            // render-only copy with no collider or rigidbody.
            bool riding = owner.IsDetached();
            GameObject debris = null;
            var copies=new Dictionary<Renderer,int>();
            foreach (var source in renderers)
            {
                if (!source || !source.gameObject.activeInHierarchy || !AircraftDamageVisual.MeshOf(source)) continue;
                bool cap = source.name.StartsWith("Cap_", StringComparison.Ordinal);
                if (source.forceRenderingOff && !cap && !source.name.Contains("Blade")) continue;
                if (!debris)
                {
                    debris = new GameObject("UT_AirframeDebris_" + owner.name);
                    debris.transform.SetParent(riding ? owner.transform : Datum.origin, false);
                    debris.transform.SetPositionAndRotation(owner.transform.position, owner.transform.rotation);
                    fragment = debris.AddComponent<AirframeVisualDebris>();
                    if (!riding) fragment.Initialize(owner.rb ? owner.rb.linearVelocity : Vector3.zero); else fragment.enabled = false;
                }
                var copy = new GameObject(source.name);
                copy.layer = source.gameObject.layer;
                copy.transform.SetParent(source.transform, false);
                copy.transform.SetParent(debris.transform, true);
                var mesh = AircraftDamageVisual.MeshOf(source);
                copy.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = copy.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = source.sharedMaterials;
                CopyBlocks(source, renderer);
                copies.Add(renderer,detail[source]);
                DebrisMeshes++;
                if (skin) skin.Debris(mesh.name);
            }
            if (debris && copies.Count > 0)
            {
                var group = debris.AddComponent<LODGroup>();
                SetLevels(group,copies.ToLookup(c=>c.Value,c=>c.Key));
            }
            foreach (var r in renderers) if (r) r.forceRenderingOff = true;
        }

        private void OnDestroy()
        {
            if (!owner) return;
            owner.OnDetach -= Detached;
            owner.onApplyDamage -= Damage;
        }
    }

    public sealed class AirframeVisualDebris : MonoBehaviour
    {
        private Vector3 velocity;
        private float expires;
        internal void Initialize(Vector3 initial) { velocity = initial; expires = Time.time + 2.5f; }
        internal void Ride(Transform part)
        {
            transform.SetParent(part, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            enabled = false;
        }
        private void Update()
        {
            if (Time.time >= expires) { Object.Destroy(gameObject); return; }
            float dt = Time.deltaTime; velocity += Physics.gravity * dt; transform.position += velocity * dt;
        }
    }
}
