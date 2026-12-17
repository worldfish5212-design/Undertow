using System;
using Undertow.Content;
using UnityEngine;

namespace Undertow.Stores
{
    internal struct SurfaceDisplayPose
    {
        public Vector3 World, Direction;
        public int Sequence;
        public Transform Cell;
        public string Source, NativeName;
    }

    internal static class SurfaceDisplayMount
    {
        // Fractions of the actual near mesh's local bounds, measured per individual fitting in
        // Fable's source before its paired fittings are merged. X is mirrored for the other side.
        private struct Fitting
        {
            public readonly string Group, Port, Starboard;
            public readonly Vector3 Fraction;
            public Fitting(string group, string port, string starboard, float x, float y, float z)
            { Group=group; Port=port; Starboard=starboard; Fraction=new Vector3(x,y,z); }
        }

        private static Fitting Shape(string model, bool frigate,bool bridgeR3)
        {
            string port=frigate ? "frigate1_hull_RL" : "Hull_L";
            string starboard=frigate ? "frigate1_hull_RR" : "Hull_R";
            switch (model)
            {
                case "RDT-22": return new Fitting("vls_rdt22",null,"frigate1_hull_FF",.5f,1f,.5f);
                case "AShM-300T": return new Fitting("vls_ashm300t",null,bridgeR3 ? "Hull_hangarRoof" : "Hull_CruiseMissileBattery3",.5f,1f,.5f);
                case "LT-324":
                case "ATT-16": return new Fitting("slot324",port,starboard,1f,.5f,.5f);
                case "ATR-10": return new Fitting("atr10","Hull_hangarRoof","Hull_hangarRoof",1f,.5f,.5f);
                case "TD-1":
                {
                    // 0.0.28: the starboard tow port on the outer stern transom face (bounds.min.z), not inside the hull
                    Vector3 t=Td1TransomFraction(frigate);
                    return new Fitting("tow_doors",null,Td1Owners(frigate)[0],t.x,t.y,t.z);
                }
                case "MD-6": return frigate
                    ? new Fitting("lockers",port,starboard,1f,.5f,.727575f)
                    : bridgeR3 ? new Fitting("lockers","Hull_hangarRoof","Hull_hangarRoof",1f,.5f,.125960f)
                    : new Fitting("lockers","Hull_hangarRoof","Hull_hangarRoof",.997230f,.5f,.091010f);
                case "NM-2": return frigate
                    ? new Fitting("lockers",port,starboard,.994898f,.434615f,.162791f)
                    : bridgeR3 ? new Fitting("lockers","Hull_CruiseMissileBattery3","Hull_CruiseMissileBattery3",.995822f,.434615f,.924731f)
                    : new Fitting("lockers","Hull_CruiseMissileBattery3","Hull_CruiseMissileBattery3",1f,.434615f,.945616f);
                default: return default(Fitting);
            }
        }

        /// <summary>The fitting group a model leaves from and its point as a fraction of that group's merged bounds (starboard).</summary>
        internal static bool FittingFraction(string model,bool frigate,bool bridgeR3,out string group,out Vector3 fraction)
        {
            var fitting=Shape(model,frigate,bridgeR3);
            group=fitting.Group;
            fraction=fitting.Fraction;
            return group!=null;
        }

        /// <summary>The TD-1 tow port as a fraction of the tow-door fitting's bounds (pure, 0.0.28): starboard, mid-height, the outer transom face.</summary>
        internal static Vector3 Td1TransomFraction(bool frigate)
        {
            return new Vector3(frigate ? .935f : .930f,.50f,0f);
        }

        /// <summary>The ship parts that can own the TD-1 stern (pure, 0.0.28): the stern section, or the aft hull it rides on.</summary>
        internal static string[] Td1Owners(bool frigate)
        {
            return frigate ? new[] { "frigate1_stern","frigate1_hull_R" } : new[] { "Hull_RearR","Hull_CR" };
        }

        internal static bool Find(SurfaceEscort escort,SurfaceStore row,int sequence,out SurfaceDisplayPose pose)
        {
            pose=default(SurfaceDisplayPose);
            pose.Sequence = sequence;
            bool frigate=escort.UnitKey=="UT_Fathom";
            Transform hull=escort.transform.Find("UndertowSurfaceHull");
            var fitting=Shape(row.Model,frigate,hull && hull.Find("Anchor_DynamoBridgeR3"));
            if(fitting.Group==null) return false;
            string suffix="_LOD0_fit_"+fitting.Group;
            var mesh=hull ? Array.Find(hull.GetComponentsInChildren<MeshFilter>(true),
                m=>m && m.sharedMesh && m.name.EndsWith(suffix,StringComparison.Ordinal)) : null;
            if (row.Bay == "Vertical" && escort.Fittings && escort.Fittings.HasVlsHatches)
            {
                pose.Cell = escort.Fittings.VlsMuzzle(row.Model, sequence);
                if (!pose.Cell) return false;
                pose.World = pose.Cell.position;
                pose.Direction = escort.transform.InverseTransformDirection(Vector3.up);
                pose.Source = mesh ? mesh.name : pose.Cell.parent.name;
                return true;
            }
            if(!mesh)
            {
                // The old pack can expose the donor's real stock vertical-bay node. Never substitute
                // the center of the vessel for a missing fitting or create a new native component.
                if(row.Bay!="Vertical") return false;
                string native=frigate ? "VLS_bow" : "VLS1 (1)";
                var stock=Array.Find(escort.GetComponentsInChildren<Transform>(),node=>node.name==native);
                if(!stock) return false;
                var part=stock.GetComponentInParent<ShipPart>();
                if(!part || part.IsDetached()) return false;
                pose.World=stock.position; pose.Direction=Vector3.up; pose.Source=pose.NativeName=native;
                return true;
            }
            bool mirrored=fitting.Port!=null && sequence%2!=0;
            string support=mirrored ? fitting.Port : fitting.Starboard;
            var parts=escort.HullParts;
            var owner=Attached(parts,escort.transform,support);
            if(!owner && row.Model=="TD-1")
            {
                // the stern can be carried by either aft part of the donor; an intact signed hull still has its transom
                foreach(string alternative in Td1Owners(frigate))
                    if(!owner) owner=Attached(parts,escort.transform,alternative);
                if(!owner && !hull.gameObject.activeInHierarchy) return false;
            }
            else if(!owner)
            {
                if(fitting.Port==null || fitting.Port==fitting.Starboard) return false;
                mirrored=!mirrored;
                owner=Attached(parts,escort.transform,mirrored ? fitting.Port : fitting.Starboard);
                if(!owner) return false;
            }
            // FBX import may place axes on an intermediate transform. Evaluate bounds in signed hull
            // space (X starboard, Y up, Z forward), then use the registered hull transform exactly once.
            var local=mesh.sharedMesh.bounds;
            var matrix=hull.worldToLocalMatrix*mesh.transform.localToWorldMatrix;
            var bounds=new Bounds(matrix.MultiplyPoint3x4(local.center),Vector3.zero);
            for(int i=0;i<8;i++)
            {
                var signs=new Vector3((i&1)==0 ? -1:1,(i&2)==0 ? -1:1,(i&4)==0 ? -1:1);
                bounds.Encapsulate(matrix.MultiplyPoint3x4(local.center+Vector3.Scale(local.extents,signs)));
            }
            var t=fitting.Fraction;
            if(mirrored) t.x=1f-t.x;
            // Section roots carry the same art-space coordinates as the intact mesh.
            var section=!hull.gameObject.activeInHierarchy ? owner.transform.Find("Section_"+owner.name) : null;
            var frame=section && section.gameObject.activeInHierarchy ? section : hull;
            pose.World=frame.TransformPoint(bounds.min+Vector3.Scale(bounds.size,t));
            pose.Source=mesh.name;
            pose.Direction=row.Bay=="Vertical" ? Vector3.up : row.Bay=="Towed" ? Vector3.back : mirrored ? Vector3.left : Vector3.right;
            return true;
        }

        private static ShipPart Attached(ShipPart[] parts,Transform hull,string name)
        {
            var owner=parts==null ? null : Array.Find(parts,p=>p && p.name==name);
            return owner && !owner.IsDetached() && owner.gameObject.activeInHierarchy && owner.transform.IsChildOf(hull) ? owner : null;
        }
    }

    /// <summary>The authored prop follows a brief, untargeted display animation in its ship's local frame.</summary>
    public sealed class SurfaceStoreCue : MonoBehaviour
    {
        public string SourceName { get; private set; }
        public Vector3 OriginLocal { get; private set; }
        private Transform carrier, cell;
        private Vector3 displayScale;
        private Vector3 direction;
        private bool wetDisplay, vertical;
        private float began;
        private StoreWake wake;

        internal void Begin(Transform ship,SurfaceDisplayPose pose,string bay)
        {
            carrier=ship; SourceName=pose.Source; OriginLocal=ship.InverseTransformPoint(pose.World);
            direction=pose.Direction; began=Time.time;
            cell = pose.Cell;
            if (cell)
            {
                began += SurfaceFittings.VlsOpenSeconds;
                displayScale = transform.localScale;
                transform.localScale = Vector3.zero;
            }
            vertical=bay=="Vertical"; wetDisplay=bay=="Rack324";
            transform.rotation=Quaternion.LookRotation(ship.TransformDirection(direction),vertical ? ship.forward : ship.up);
        }

        private void Update()
        {
            if(!carrier) { Destroy(gameObject); return; }
            float age=Time.time-began;
            float t=Mathf.Clamp01(age/1.35f);
            Vector3 start=cell ? cell.position : carrier.TransformPoint(OriginLocal);
            if (age < 0f) return;
            if (vertical && displayScale.sqrMagnitude > 0f)
            {
                transform.localScale = displayScale;
                displayScale = Vector3.zero;
            }
            var world=start+(vertical ? Vector3.up : carrier.TransformDirection(direction))*(Mathf.SmoothStep(0f,1f,t)*(vertical ? 7f : 8f));
            if(wetDisplay && Datum.origin)
            {
                // Two authored poses: clear the opening, then settle the display beneath the waterline.
                world.y=Mathf.Lerp(world.y,Datum.LocalSeaY-2f,Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.32f,.9f,t)));
            }
            transform.position=world;
            if(wetDisplay && !wake && Datum.origin && world.y<Datum.LocalSeaY-.12f) wake=StoreWake.Attach(gameObject,false);
            if(t>=.92f && MapStoreTicket.Depart(gameObject)) {enabled=false;return;}
            if(age>=3f) Destroy(gameObject);
        }
    }
}
