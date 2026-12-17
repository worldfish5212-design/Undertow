using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>One allocated line on the new surface ship's equipment card. Count is its complement at spawn.</summary>
    public sealed class SurfaceStore
    {
        public readonly string Model, Bay, VisualPath;
        public readonly int Count;
        public GameObject VisualPrefab { get; internal set; }
        internal readonly string ArtId;

        internal SurfaceStore(string model, string artId, string bay, int count)
        {
            Model = model;
            ArtId = artId;
            Bay = bay;
            Count = count;
            VisualPath = "assets/blueprinter/mods/undertow/storevisuals/" + artId + "/" + artId + ".prefab";
        }
    }

    internal sealed class SurfaceClass
    {
        internal readonly string Key, Donor, Title, Faction, AircraftKey, ArtFolder;
        internal readonly int Complement, Price;
        internal readonly ReadOnlyCollection<SurfaceStore> Equipment;
        internal ShipDefinition Definition;
        internal AircraftDefinition Aircraft;
        internal GameObject Dressing, Hull, Sections;

        private SurfaceClass(string key, string donor, string title, string faction, string aircraft, string artFolder,
                             int complement, int price, params SurfaceStore[] stores)
        {
            Key = key; Donor = donor; Title = title; Faction = faction; AircraftKey = aircraft; ArtFolder = artFolder;
            Complement = complement; Price = price; Equipment = Array.AsReadOnly(stores);
        }

        internal static readonly SurfaceStore Atr10 = new SurfaceStore("ATR-10","st_atr10","Palisade",40);
        internal static readonly SurfaceClass Fathom = new SurfaceClass("UT_Fathom", "Frigate1", "Fathom Class ASW Frigate", "BDF",
            "UT_Angler", "ut_fathom", 1, 820,
            new SurfaceStore("RDT-22","st_rdt22","Vertical",16), new SurfaceStore("LT-324","st_lt324","Rack324",8),
            new SurfaceStore("ATT-16","st_att16","Rack324",8), new SurfaceStore("TD-1","st_td1","Towed",2),
            new SurfaceStore("MD-6","st_md6","Dispenser",12), new SurfaceStore("NM-2","st_nm2","Dispenser",8));
        internal static readonly SurfaceClass DynamoS = new SurfaceClass("UT_DynamoS", "Destroyer1", "Dynamo-S Class ASW Destroyer", "PALA",
            "UT_Angler", "ut_dynamos", 2, 1500,
            new SurfaceStore("AShM-300T","st_ashm300t","Vertical",16), new SurfaceStore("LT-324","st_lt324","Rack324",8),
            new SurfaceStore("ATT-16","st_att16","Rack324",8), Atr10,
            new SurfaceStore("TD-1","st_td1","Towed",1), new SurfaceStore("MD-6","st_md6","Dispenser",8),
            new SurfaceStore("NM-2","st_nm2","Dispenser",6));
        internal static readonly SurfaceClass[] All = { Fathom, DynamoS };
        internal static SurfaceClass Find(string key) { return key == Fathom.Key ? Fathom : key == DynamoS.Key ? DynamoS : null; }
    }

    /// <summary>Ship-specific presentation and native hangar availability. The stock donor is never modified.</summary>
    public sealed class SurfaceEscort : MonoBehaviour
    {
        [SerializeField] private string unitKey;
        private Ship nativeShip;
        internal ShipPart[] HullParts { get; private set; }
        // Instance state, never serialized onto the template or shared through the class's allocation card.
        private StoreStack atrStock;
        private readonly Dictionary<SurfaceStore,StoreStack> displayStock = new Dictionary<SurfaceStore,StoreStack>();
        public string LastInterceptedModel { get; private set; }
        public string LastNativeDisplayMount { get; internal set; }
        /// <summary>The ship's layered torpedo defence (Core 0.0.27).</summary>
        public Stores.TorpedoDefenseController Defense { get; private set; }
        /// <summary>The ship's own ASW tactical AI (Core 0.0.29).</summary>
        public AI.AswSurfaceAI TacticalAI { get; private set; }
        private SurfaceClass Spec { get { return SurfaceClass.Find(unitKey); } }
        public string UnitKey { get { return unitKey; } }
        public string FactionTag { get { return Spec.Faction; } }
        public string HangarAircraftKey { get { return Spec.AircraftKey; } }
        public int HangarCapacity { get { return Spec.Complement; } }
        public IList<SurfaceStore> Equipment { get { return Spec.Equipment; } }
        public IList<SurfaceAirMount> NativeAirDefense
        {
            get
            {
                if (!nativeShip) nativeShip = GetComponent<Ship>();
                return SurfaceAirMount.Read(nativeShip, Spec == SurfaceClass.Fathom);
            }
        }

        /// <summary>Read confirmed remaining stock on the simulating ship.</summary>
        public bool TryGetRemaining(SurfaceStore row, out int count)
        {
            count = 0;
            var stock = Inventory(row);
            if (stock == null) return false;
            count = stock.Count;
            return true;
        }

        internal StoreStack EquipmentStock(string model) { return Inventory(Row(model)); }

        private StoreStack Inventory(SurfaceStore row)
        {
            if (row==null || Spec==null || !Spec.Equipment.Contains(row)) return null;
            if (ReferenceEquals(row,SurfaceClass.Atr10)) return AtrInventory();
            if (!nativeShip) nativeShip=GetComponent<Ship>();
            if (!gameObject.activeInHierarchy || !nativeShip || !nativeShip.IsServer || !nativeShip.LocalSim) return null;
            StoreStack item;
            if (!displayStock.TryGetValue(row,out item)) {
                item = new StoreStack(StoreBay.Equipment,row.Model,row.Count);
                displayStock.Add(row,item);
            }
            return item;
        }

        internal DrillResult ShowAllocated(SurfaceStore row, Func<bool> show)
        {
            var item=Inventory(row);
            if(item==null || !item.Hold(1)) return DrillResult.NoStock;
            bool shown=false;
            try { shown=show(); return shown ? DrillResult.Shown : DrillResult.ArtUnavailable; }
            finally { item.Finish(1,shown); }
        }

        // Called once at resolution by the abstract HT-533 map action, after it found a valid game ship part.
        internal bool TryCancelHt533()
        {
            var stock = AtrInventory();
            if (stock == null || !stock.Take(1)) return false;
            LastInterceptedModel = "HT-533";
            return true;
        }

        private SurfaceStore Row(string model)
        {
            var spec = Spec;
            if (spec == null || model == null) return null;
            foreach (var row in spec.Equipment) if (row.Model == model) return row;
            return null;
        }

        /// <summary>Confirmed rounds of a model left on the simulating ship (0 when not carried).</summary>
        internal int EquipmentRemaining(string model)
        {
            var stock = Inventory(Row(model));
            return stock == null ? 0 : Math.Max(0, stock.Count - stock.Held);
        }

        /// <summary>
        /// Debits <paramref name="count"/> rounds of a countermeasure from the ship's real equipment (Core 0.0.27) and
        /// gives the pose of the fitting it leaves from (tow doors, lockers, the 324 mm slots, the ATR-10 launcher);
        /// a plain hull position when that fitting cannot be found. With <paramref name="animate"/> false the caller opens
        /// the fitting itself (<see cref="AnimateLaunch"/>), so it animates exactly once per launch.
        /// </summary>
        internal bool TryConsumeEquipment(string model, int count, out SurfaceDisplayPose pose, bool animate = true)
        {
            pose = default(SurfaceDisplayPose);
            if (count <= 0) return false;
            var row = Row(model);
            var stock = Inventory(row);
            if (stock == null || stock.Count - stock.Held < count) return false;
            bool fitted = false;
            try { fitted = SurfaceDisplayMount.Find(this, row, row.Count - stock.Count, out pose); }
            catch (Exception) { fitted = false; }
            if (!fitted && row.Bay == "Vertical" && Fittings && Fittings.HasVlsHatches) return false;
            if (!fitted) pose = HullPose(row, row.Count - stock.Count);
            if (!stock.Take(count)) return false;
            if (animate) AnimateLaunch(model, ref pose, true);
            return true;
        }

        /// <summary>The animated fittings (Core 0.0.28) on the signed hull; null on packs without one.</summary>
        internal SurfaceFittings Fittings { get; private set; }

        internal void AttachFittings(Transform hull, bool frigate)
        {
            try
            {
                if (!Fittings) Fittings = GetComponent<SurfaceFittings>();
                if (!Fittings) Fittings = gameObject.AddComponent<SurfaceFittings>();
                Fittings.Build(this, hull, frigate);
            }
            catch (Exception ex)
            {
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow surface fittings " + unitKey + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Opens the fitting a store leaves from (0.0.28): the TD-1 transom hatch, the 324 mm bay shutters, the NM-2 /
        /// MD-6 launcher covers; with <paramref name="fromMuzzle"/> the pose becomes the open muzzle, bay or hatch itself.
        /// </summary>
        internal void AnimateLaunch(string model, ref SurfaceDisplayPose pose, bool fromMuzzle)
        {
            if (!Fittings || model == null) return;
            try
            {
                if (pose.Cell)
                {
                    Vector3 mouth;
                    if (Fittings.PulseVls(model, pose.Sequence, out mouth)) pose.World = mouth;
                    return;
                }
                bool starboard = transform.InverseTransformPoint(pose.World).x >= 0f;
                if (model == "TD-1") Fittings.SetTowDoorOpen(true);
                else if (model == "ATT-16" || model == "LT-324") Fittings.PulseSlot324(starboard);
                else if (model == "NM-2" || model == "MD-6") Fittings.PulseLauncher(model, starboard);
                else return;
                Vector3 world, direction;
                if (fromMuzzle && Fittings.TryGetLaunchPose(model, starboard, out world, out direction))
                {
                    pose.World = world;
                    pose.Direction = transform.InverseTransformDirection(direction);
                }
            }
            catch (Exception) { }
        }

        private SurfaceDisplayPose HullPose(SurfaceStore row, int sequence)
        {
            if (!nativeShip) nativeShip = GetComponent<Ship>();
            float r = nativeShip ? Mathf.Max(20f, nativeShip.maxRadius) : 60f;
            float side = sequence % 2 == 0 ? 1f : -1f;
            var pose = new SurfaceDisplayPose { Source = "hull" };
            switch (row.Bay)
            {
                case "Towed":
                {
                    // 0.0.28: the stern transom (the signed hull's Anchor_Stern), never inside the side wall
                    Transform anchor = SternAnchor();
                    float anchorZ = anchor ? transform.InverseTransformPoint(anchor.position).z : 0f;
                    pose.World = transform.TransformPoint(new Vector3(0f, 1.5f, TowedFallbackZ(anchor, anchorZ, r)));
                    pose.Direction = Vector3.back;
                    break;
                }
                case "Palisade":
                    pose.World = transform.TransformPoint(new Vector3(0f, 9f, -r * .2f));
                    pose.Direction = Vector3.up;
                    break;
                default:
                    pose.World = transform.TransformPoint(new Vector3(side * r * .12f, 4f, -r * .3f));
                    pose.Direction = side > 0f ? Vector3.right : Vector3.left;
                    break;
            }
            return pose;
        }

        /// <summary>
        /// Ship-local z of the towed-store fallback exit (pure, 0.0.28): the hull's stern anchor when it has one, else
        /// 0.98 of the ship's radius aft (the old 0.85 lay inside the side wall under the name board).
        /// </summary>
        internal static float TowedFallbackZ(bool hasSternAnchor, float sternAnchorZ, float radius)
        {
            return hasSternAnchor ? sternAnchorZ : -.98f * radius;
        }

        private Transform SternAnchor()
        {
            Transform hull = transform.Find("UndertowSurfaceHull");
            if (!hull) return null;
            foreach (var node in hull.GetComponentsInChildren<Transform>(true))
                if (node.name == "Anchor_Stern") return node;
            return null;
        }

        private StoreStack AtrInventory()
        {
            if (Spec != SurfaceClass.DynamoS || !gameObject.activeInHierarchy) return null;
            if (!nativeShip) nativeShip = GetComponent<Ship>();
            if (!nativeShip || !nativeShip.IsServer || !nativeShip.LocalSim) return null;
            if (atrStock == null)
                atrStock = new StoreStack(StoreBay.Equipment, SurfaceClass.Atr10.Model, SurfaceClass.Atr10.Count);
            return atrStock;
        }

        internal void Configure(string key) { unitKey = key; }
        private void AuditStations()
        {
            if (Spec == SurfaceClass.Fathom || Spec == SurfaceClass.DynamoS)
                SurfaceAirMount.Audit(gameObject, Spec == SurfaceClass.Fathom);
        }

        private void OnDisable()
        {
            if (nativeShip) nativeShip.onInitialize -= AuditStations;
        }

        private void OnEnable()
        {
            nativeShip = GetComponent<Ship>();
            AuditStations();
            if (nativeShip) nativeShip.onInitialize += AuditStations;
            // Remember the original instance before any native compartment is detached or destroyed.
            if (HullParts == null) HullParts = GetComponentsInChildren<ShipPart>(true);
            if(Spec!=null) HullFracture.Bind(GetComponent<Ship>(),unitKey,HullParts);
            if (!Defense)
            {
                Defense = GetComponent<Stores.TorpedoDefenseController>();
                if (!Defense) Defense = gameObject.AddComponent<Stores.TorpedoDefenseController>();
            }
            Defense.Bind(this);
            // Core 0.0.29: the ship's own ASW AI (sonar and weapons on its side's picture; off while a test harness runs)
            if (!TacticalAI)
            {
                TacticalAI = GetComponent<AI.AswSurfaceAI>();
                if (!TacticalAI) TacticalAI = gameObject.AddComponent<AI.AswSurfaceAI>();
            }
            TacticalAI.Bind(this);
            Refresh();
        }

        internal void Refresh()
        {
            var spec = Spec;
            if (spec == null) return;
            if (spec.Aircraft)
            {
                foreach (var hangar in GetComponentsInChildren<Hangar>(true))
                    SurfaceShipFactory.AddAircraft(hangar, spec.Aircraft);
            }
            if (!gameObject.activeInHierarchy) return;
            if (spec.Hull && SurfaceHullSkin.TryAttach(this, spec.Hull, spec.Sections, spec == SurfaceClass.Fathom)) return;
            // Optional signed, cosmetic deck attachments. Socket locations come from the artist.
            // On packs without the attachment, the full stock deck and its hangar remain usable.
            if (!spec.Dressing || transform.Find("UndertowSurfaceDress")) return;
            GameObject dressing = Instantiate(spec.Dressing, transform, false);
            dressing.name = "UndertowSurfaceDress";
            var sockets = dressing.GetComponentsInChildren<Transform>(true);
            foreach (var store in spec.Equipment)
            {
                if (!store.VisualPrefab) continue;
                string socketName = "Store_" + store.ArtId;
                foreach (var socket in sockets)
                {
                    if (socket.name != socketName && !socket.name.StartsWith(socketName + "_", StringComparison.Ordinal)) continue;
                    Instantiate(store.VisualPrefab, socket, false);
                }
            }
        }
    }
}
