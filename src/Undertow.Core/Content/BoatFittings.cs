using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>Moves only the exterior panel assigned to an accepted game action, at every visible LOD.</summary>
    public sealed class BoatFittings
    {
        private sealed class Panel
        {
            internal string group;
            internal int slot;
            internal float angle, hold, fraction;
            internal Vector3 axis;
            internal bool recessSlide;
            internal Vector3 inset, slide, aperture;
            // Tube bore in model-root space. Zero when the catalogue has no authored apertureAxis.
            internal Vector3 apertureAxis;
            internal readonly List<Transform> parts = new List<Transform>();
            internal readonly List<Quaternion> rest = new List<Quaternion>();
            internal readonly List<Vector3> restPositions = new List<Vector3>();
        }

        /// <summary>A tube's muzzle door (docs/SPEC.md 8.7): it opens deliberately, stays open while the weapon slides out, then closes.</summary>
        internal const float TubeOpenSeconds = .55f, TubeHoldSeconds = 2.45f, TubeCloseSeconds = .55f;
        /// <summary>Every other opening (launch cells, bays): the brisk 0.0.18 cycle.</summary>
        internal const float DefaultOpenSeconds = .38f, DefaultHoldSeconds = 1.55f, DefaultCloseSeconds = .52f;

        /// <summary>The opening, open-hold and closing times of a fitting group (pure).</summary>
        internal static void TimingForGroup(string group, out float open, out float hold, out float close)
        {
            if (group == "Tube")
            {
                open = TubeOpenSeconds; hold = TubeHoldSeconds; close = TubeCloseSeconds;
                return;
            }
            open = DefaultOpenSeconds; hold = DefaultHoldSeconds; close = DefaultCloseSeconds;
        }

        private static JObject catalogue;
        private readonly Transform hull;
        private readonly Transform modelRoot;
        private readonly List<Panel> panels = new List<Panel>();
        private readonly Dictionary<string,Dictionary<int,Panel>> groups = new Dictionary<string,Dictionary<int,Panel>>();
        public Vector3 TowPointLocal { get; private set; }
        private BoatFittings(Transform hull, Transform modelRoot) { this.hull = hull; this.modelRoot = modelRoot; }

        internal static BoatFittings Bind(Transform hull, Transform model, string key)
        {
            var data = ReadCatalogue();
            var type = data == null ? null : data[key.StartsWith("UT_", StringComparison.Ordinal) ? key.Substring(3) : key] ?? data[key];
            BindWells(model.GetComponent<ModelParts>(), type == null ? null : type["mastWells"]);
            if (type == null) return null;
            var result = new BoatFittings(hull, model);
            var all = model.GetComponentsInChildren<Transform>(true);
            string towMesh=(string)type["towMesh"] ?? "UT_TowPort";
            var fairlead=Array.Find(all,t=>t.name==towMesh);
            result.TowPointLocal=hull.InverseTransformPoint(fairlead ? fairlead.position : model.TransformPoint(Vector(type["tow"])));
            int normalTubes=(int?)type["counts"]["Tube"] ?? 0;
            foreach (var entry in type["doors"])
            {
                if (entry["sharedLeaf"]!=null) continue;
                string name = (string)entry["name"];
                var panel = new Panel { group=(string)entry["group"], slot=(int)entry["slot"],
                    recessSlide=(string)entry["motion"]=="recessSlide" };
                if (panel.recessSlide)
                {
                    panel.inset=Vector(entry["inset"]);
                    panel.slide=Vector(entry["slide"]);
                }
                else
                {
                    panel.axis=Vector(entry["axis"]).normalized;
                    panel.angle=(float)entry["angle"];
                }
                if (panel.group=="HeavyTube") { panel.group="Tube"; panel.slot+=normalTubes; }
                foreach (var part in all)
                {
                    if (part.name != name && part.name != name + "_LOD1" && part.name != name + "_LOD2") continue;
                    panel.parts.Add(part);
                    panel.rest.Add(part.localRotation);
                    panel.restPositions.Add(part.localPosition);
                }
                if (panel.parts.Count > 0)
                {
                    var first=panel.parts.Find(t=>t.name==name) ?? panel.parts[0];
                    var mesh=first.GetComponent<MeshFilter>();
                    var center=mesh && mesh.sharedMesh?mesh.sharedMesh.bounds.center:Vector3.zero;
                    panel.aperture=entry["apertureCenter"]!=null ? Vector(entry["apertureCenter"]) :
                        model.InverseTransformPoint(first.TransformPoint(center));
                    panel.apertureAxis=AuthoredAxis(entry);
                    result.panels.Add(panel);
                    result.Register(panel.group,panel.slot,panel);
                }
            }
            foreach(var entry in type["doors"])
            {
                var shared=entry["sharedLeaf"];
                if(shared==null)continue;
                var leaf=result.Find((string)shared["group"],(int)shared["slot"]);
                if(leaf!=null)result.Register((string)entry["group"],(int)entry["slot"],leaf);
            }
            return result;
        }

        internal static void WellDimensions(JToken wells, string name, ref Vector3 top, ref Vector3 size)
        {
            JObject row = null;
            if (wells is JObject) row = (wells[name] ?? wells[name.Substring(5)]) as JObject;
            if (wells is JArray)
                foreach (var item in wells)
                {
                    var o = item as JObject;
                    if (o == null) continue;
                    string id = (string)(o["mast"] ?? o["name"] ?? o["mastName"]);
                    if (id == name || id == name.Substring(5)) { row = o; break; }
                }
            if (row == null) return;
            var center = (row["center"] ?? row["pos"] ?? row["apertureCenter"]) as JArray;
            var dims = (row["size"] ?? row["footprint"]) as JArray;
            if (center != null && center.Count == 3) top = Vector(center);
            top.y = (float?)row["roofY"] ?? top.y;
            size.y = (float?)row["wellDepth"] ?? 0f;
            float width = (float?)row["width"] ?? size.x;
            float length = (float?)row["length"] ?? size.z;
            if (dims != null && dims.Count >= 2) { width = (float)dims[0]; length = (float)dims[dims.Count-1]; }
            if (width > 0f && length > 0f) { size.x = width; size.z = length; }
        }

        private static Transform WellNode(Transform parent, string name, Vector3 at)
        {
            var node = new GameObject(name);
            node.layer = parent.gameObject.layer;
            node.transform.SetParent(parent, false);
            node.transform.localPosition = at;
            return node.transform;
        }

        private static void Plate(Transform parent, string label, Vector3 at, Vector3 size, Material finish)
        {
            var node = WellNode(parent, "Sail_" + label, at).gameObject;
            var mesh = FittingMesh.Box(size, 1f);
            node.AddComponent<SectionMeshLifetime>().Owned = mesh;
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            node.AddComponent<MeshRenderer>().sharedMaterial = finish;
        }

        private static Material Finish(Shader shader, string name, Color color)
        {
            var mat = new Material(shader) { name = name };
            mat.SetColor(mat.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", .26f);
            return mat;
        }

        private static void BindWells(ModelParts model, JToken wells)
        {
            if (!model || model.Port != null) return;
            Transform root = model.transform;
            var roof = root.Find("Sail_MastHouse") ?? root.Find("Sail");
            var roofMesh = roof ? roof.GetComponent<MeshFilter>() : null;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (!shader) return;
            model.WellFinish = Finish(shader, "UT_Well", new Color(.025f,.032f,.04f));
            model.LeafFinish = Finish(shader, "UT_MastLeaf", new Color(.125f,.147f,.16f));
            model.Port = new Transform[model.Masts.Length];
            model.Stbd = new Transform[model.Masts.Length];
            for (int i = 0; i < model.Masts.Length; ++i)
            {
                Transform mast = model.Masts[i];
                if (!mast) continue;
                var filter = mast.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;
                var b = filter.sharedMesh.bounds;
                Vector3 top = mast.localPosition + b.center;
                top.y = model.HousedY[i] + b.max.y;
                if (roofMesh && roofMesh.sharedMesh)
                    top.y = roof.localPosition.y + roofMesh.sharedMesh.bounds.max.y;
                Vector3 size = new Vector3(b.size.x+.04f,0,b.size.z+.04f);
                try { WellDimensions(wells, mast.name, ref top, ref size); }
                catch (Exception ex) { UndertowPlugin.Log.LogWarning("Mast well " + mast.name + " using bounds: " + ex.Message); }
                var well = WellNode(root, "Sail_Well_" + mast.name, top);
                float w = size.x, d = size.z;
                // The current mast-house mesh has a real bore with a bevel and dark returns.
                // Put the shadow at its floor. Older solid roofs get a shallow raised coaming.
                float sill = size.y > 0f ? 0f : .036f;
                Plate(well, "Recess", Vector3.up * (.003f-size.y), new Vector3(w,.006f,d), model.WellFinish);
                for (int side = -1; side <= 1; side += 2)
                {
                    Plate(well, "Seal", new Vector3(0,sill-.018f,side*d*.5f), new Vector3(w,.036f,.014f), model.WellFinish);
                    Plate(well, "Sill", new Vector3(side*w*.5f,sill-.018f,0), new Vector3(.008f,.036f,d), model.WellFinish);
                    var hinge = WellNode(well, side < 0 ? "Port" : "Stbd", new Vector3(side*w*.5f,sill-.009f,0));
                    if (side < 0) model.Port[i] = hinge; else model.Stbd[i] = hinge;
                    Plate(hinge, "Leaf", new Vector3(-side*w*.25f,0,0), new Vector3(w*.5f-.004f,.02f,d-.018f), model.LeafFinish);
                }
            }
        }

        private static Vector3 Vector(JToken p) { return new Vector3((float)p[0], (float)p[1], (float)p[2]); }

        public int SlotCount(string group)
        {
            int count = 0;
            Dictionary<int,Panel> slots;
            if(groups.TryGetValue(group,out slots)) foreach(int id in slots.Keys)count=Math.Max(count,id+1);
            return count;
        }

        private void Register(string group,int slot,Panel p)
        {
            Dictionary<int,Panel> slots;
            if (!groups.TryGetValue(group,out slots)) groups[group]=slots=new Dictionary<int,Panel>();
            slots.Add(slot,p);
        }
        private Panel Find(string group,int slot)
        {
            Dictionary<int,Panel> slots; Panel p;
            return groups.TryGetValue(group,out slots) && slots.TryGetValue(slot,out p)?p:null;
        }
        public bool SharesOpening(string group,int slot,string other,int otherSlot)
        {
            var a=Find(group,slot);
            return a!=null && a==Find(other,otherSlot);
        }

        public float Fraction(string group, int slot)
        {
            var p=Find(group,slot);
            return p!=null?p.fraction:0f;
        }

        public bool Pulse(string group, int slot)
        {
            var p=Find(group,slot);
            if(p==null || !Attached(p))return false;
            float open, hold, close;
            TimingForGroup(p.group, out open, out hold, out close);
            p.hold=hold;
            return true;
        }

        public bool Pivot(string group, int slot, out Vector3 world)
        {
            var p=Find(group,slot);
            if (p!=null && Attached(p))
            {
                world = modelRoot.TransformPoint(p.aperture);
                return true;
            }
            world = hull.position;
            return false;
        }

        private bool Attached(Panel panel)
        {
            return panel.parts.Count>0 && panel.parts[0] && panel.parts[0].IsChildOf(modelRoot);
        }

        /// <summary>Outward cant of a flank bow tube that has no authored bore axis, degrees from dead ahead.</summary>
        internal const float FlankTubeCantDegrees=12f;

        private static Vector3 AuthoredAxis(JToken entry)
        {
            var axis=entry["apertureAxis"];
            return axis!=null && axis.Type==JTokenType.Array ? Vector(axis) : Vector3.zero;
        }

        /// <summary>
        /// The bore of a torpedo tube in model-root space (+Z bow, +X starboard, +Y up). An authored apertureAxis wins.
        /// A flank bow tube without one is level and canted outward to its own side. Anything else points dead ahead.
        /// The shutter's inset is a hull-skin normal and is never a launch direction.
        /// </summary>
        internal static Vector3 TubeAxisModel(Vector3 authoredAxis,Vector3 apertureCenter)
        {
            if (authoredAxis.sqrMagnitude>1e-6f) return authoredAxis.normalized;
            if (Mathf.Abs(apertureCenter.x)>.5f)
            {
                float cant=FlankTubeCantDegrees*Mathf.Deg2Rad;
                return new Vector3(Mathf.Sign(apertureCenter.x)*Mathf.Sin(cant),0f,Mathf.Cos(cant)).normalized;
            }
            return Vector3.forward;
        }

        internal struct TubeAxis
        {
            internal int Slot;
            internal bool Authored;
            internal Vector3 Aperture, Axis;
        }

        /// <summary>The tube bores of one class straight from the catalogue (no scene needed); slots as the game numbers them.</summary>
        internal static List<TubeAxis> ReadTubeAxes(JObject fittings,string key)
        {
            var result=new List<TubeAxis>();
            if (fittings==null || key==null) return result;
            var type=fittings[key.StartsWith("UT_", StringComparison.Ordinal) ? key.Substring(3) : key] ?? fittings[key];
            if (type==null || type["doors"]==null) return result;
            int normalTubes=type["counts"]!=null ? ((int?)type["counts"]["Tube"] ?? 0) : 0;
            foreach (var entry in type["doors"])
            {
                if (entry["sharedLeaf"]!=null) continue;
                string group=(string)entry["group"];
                if (group!="Tube" && group!="HeavyTube") continue;
                var authored=AuthoredAxis(entry);
                var aperture=entry["apertureCenter"]!=null ? Vector(entry["apertureCenter"]) :
                    entry["pivot"]!=null ? Vector(entry["pivot"]) : Vector3.zero;
                result.Add(new TubeAxis {Slot=(int)entry["slot"]+(group=="HeavyTube" ? normalTubes : 0),
                    Authored=authored.sqrMagnitude>1e-6f,Aperture=aperture,Axis=TubeAxisModel(authored,aperture)});
            }
            return result;
        }

        internal static JObject ReadCatalogue()
        {
            if (catalogue!=null) return catalogue;
            using (Stream s = typeof(BoatFittings).Assembly.GetManifestResourceStream("Undertow.Fittings.json"))
            {
                if (s == null) return null;
                using (var reader = new StreamReader(s)) catalogue = JObject.Parse(reader.ReadToEnd());
            }
            return catalogue;
        }

        /// <summary>
        /// World direction a weapon leaves torpedo tube <paramref name="slot"/> in: along the tube's bore.
        /// False (with the boat's own bow direction) when the class has no such tube fitted.
        /// </summary>
        internal bool TryGetTubeLaunchDirection(int slot,out Vector3 worldDirection)
        {
            var p=Find("Tube",slot);
            if (p!=null && Attached(p))
            {
                worldDirection=modelRoot.TransformDirection(TubeAxisModel(p.apertureAxis,p.aperture)).normalized;
                if (worldDirection.sqrMagnitude>.9f) return true;
            }
            worldDirection=modelRoot.forward;
            return false;
        }

        internal void Tick(float dt)
        {
            foreach (var p in panels)
            {
                float was = p.fraction;
                float open, hold, close;
                TimingForGroup(p.group, out open, out hold, out close);
                float opening = Mathf.Min(p.hold, dt);
                p.fraction = Mathf.MoveTowards(p.fraction, 1f, opening / open);
                p.hold -= opening;
                p.fraction = Mathf.MoveTowards(p.fraction, 0f, (dt - opening) / close);
                if (p.fraction == was || !Attached(p)) continue;
                Vector3 shift=Vector3.zero;
                if (p.recessSlide)
                {
                    // Both offsets are authored in model-root space. The shutter first clears
                    // the painted skin, then slips behind it. Closing uses the same path back.
                    float insetFraction=Mathf.SmoothStep(0f,1f,2f*p.fraction);
                    float slideFraction=Mathf.SmoothStep(0f,1f,2f*p.fraction-1f);
                    shift=modelRoot.TransformVector(p.inset*insetFraction+p.slide*slideFraction);
                }
                for (int i=0; i<p.parts.Count; i++)
                {
                    var part = p.parts[i];
                    if (!part || !part.parent) continue;
                    if (p.recessSlide)
                    {
                        part.localPosition=p.restPositions[i]+part.parent.InverseTransformVector(shift);
                        continue;
                    }
                    Vector3 localAxis = part.parent.InverseTransformDirection(hull.TransformDirection(p.axis));
                    part.localRotation = Quaternion.AngleAxis(p.angle * Mathf.SmoothStep(0f, 1f, p.fraction), localAxis) * p.rest[i];
                }
            }
        }
    }
}
