using System;
using System.Collections.Generic;
using Undertow.Ocean;
using Undertow.Platform;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Acoustics
{
    /// <summary>
    /// The driver's part for the air (design 6.2, 6.5, 12): the anti-submarine aircraft of the running mission get
    /// their kits, the kits are told where their aircraft are, the buoys in the water are looked after, and the
    /// submarines are described to the detectors that are not sonars (what a magnetic detector can feel, what a radar
    /// can see above the water). A stock aircraft with a buoy rack in its bay (12.1: the VL-49 Tarantula) has a kit for
    /// as long as it carries the rack.
    /// </summary>
    public partial class AcousticDriver
    {
        /// <summary>The kits of the anti-submarine aircraft this machine simulates.</summary>
        public readonly List<AirKit> Kits = new List<AirKit>();
        public BuoyField Buoys { get; private set; }

        private readonly Dictionary<Unit, AirKit> kitByUnit = new Dictionary<Unit, AirKit>();
        private readonly List<MagneticTarget> hulls = new List<MagneticTarget>();
        private readonly List<MastTarget> masts = new List<MastTarget>();
        private readonly List<BuoyListener> listeners = new List<BuoyListener>(32);
        readonly List<BuoyListener> listenerPool=new List<BuoyListener>(32);
        void SetListener(int side,double x,double z,float height,int channels,bool ship)
        {
            int i=listeners.Count;
            if(i==listenerPool.Count) listenerPool.Add(new BuoyListener());
            var item=listenerPool[i];
            item.Side=side;item.X=x;item.Z=z;item.Height=height;item.Ship=ship;item.Channels=channels;
            listeners.Add(item);
        }
        private readonly Dictionary<int,HashSet<WaterRegion>> layerMeasured = new Dictionary<int,HashSet<WaterRegion>>();
        private readonly List<float> layerForecast = new List<float>();
        private readonly Dictionary<AirKit, Action> rearmHooks = new Dictionary<AirKit, Action>();
        private System.Random airRandom;
        private float listenerClock;
        private bool bayWarned;

        /// <summary>The doors of a bay stay open this long for a buoy, s.</summary>
        public const float BayOpenSeconds = 3f;
        /// <summary>How often the doors of a bay have been opened for a buoy, and how often an aircraft's buoys were made up again.</summary>
        public int BayOpenings, Refills;

        public AirKit KitOf(Unit unit)
        {
            AirKit k;
            return unit != null && kitByUnit.TryGetValue(unit, out k) ? k : null;
        }

        /// <summary>
        /// What a side believes the depth of the layer to be (4.1): the forecast, good to 25 m, until one of its
        /// bathythermograph buoys has reached the water; the real depth from then on. 0 = no layer.
        /// </summary>
        public float LayerKnown(int side, out bool measured)
        {
            return KnownDepth(side,null,LayerDepthNow,out measured);
        }

        private static WaterRegion LayerRegion(double x, double z)
        {
            var mission = MissionManager.CurrentMission;
            var r = MissionWater.GetRegion(mission,MissionWater.RegionAt(mission,x,z));
            return r != null && r.Layer != MissionWater.DefaultLayer ? r : null;
        }

        public float LayerKnown(int side, double x, double z, out bool measured)
        {
            return KnownDepth(side,LayerRegion(x,z),LayerDepthAt(x,z),out measured);
        }

        private float KnownDepth(int side, WaterRegion region, float depth, out bool measured)
        {
            HashSet<WaterRegion> readings;
            measured = layerMeasured.TryGetValue(side,out readings) && readings.Contains(region);
            if (depth <= 0f || measured || side < 0 || side >= layerForecast.Count) return depth;
            return Mathf.Max(10f, depth + layerForecast[side]);
        }

        /// <summary>
        /// The carrier-mounted sonars that can be switched to active: a boat's bow array, an escort's hull sonar and VDS
        /// (dipping sonars and buoys are switched by their own aircraft, not here).
        /// </summary>
        internal static bool SwitchableActive(SensorKind kind)
        {
            return kind == SensorKind.BowArray || kind == SensorKind.HullSonar || kind == SensorKind.Vds;
        }

        /// <summary>Whether a carrier's active sonar pings: a boat's bow array, an ASW escort's hull sonar / VDS.</summary>
        public bool ActiveSonar(AcousticCarrier c)
        {
            if (c == null) return false;
            for (int i = 0; i < c.Sensors.Count; i++)
                if (SwitchableActive(c.Sensors[i].Spec.Kind) && c.Sensors[i].Pinging) return true;
            return false;
        }

        /// <summary>Switches every active-capable bow array / hull sonar / VDS of the carrier; false when it has none.</summary>
        public bool SetActiveSonar(AcousticCarrier c, bool on)
        {
            bool any = false;
            if (c == null) return false;
            for (int i = 0; i < c.Sensors.Count; i++)
                if (SwitchableActive(c.Sensors[i].Spec.Kind) && c.Sensors[i].Spec.Active)
                {
                    c.Sensors[i].Pinging = on;
                    any = true;
                }
            return any;
        }

        // Broadcasts can arrive before the local aircraft (or acoustic world) exists.
        private TrackPicture datumPicture;
        private FactionHQ datumSide;
        private object datumMission;
        private int datumScene, datumSerial;
        private float datumTick;
        internal TrackPicture ClientDatums(FactionHQ hq)
        {
            var mission=MissionManager.CurrentMission;
            int scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (datumPicture==null || datumSide!=hq || !ReferenceEquals(datumMission,mission) || datumScene!=scene)
            {
                datumSide=hq; datumMission=mission; datumScene=scene; datumTick=Time.time;
                datumPicture=new TrackPicture("Air datums",0);
            }
            float elapsed=Time.time-datumTick;
            if (elapsed>=1f) { datumPicture.Tick(Time.time,elapsed); datumTick=Time.time; }
            return datumPicture;
        }

        internal void ReceiveAirDatum(FactionHQ hq,float x,float z)
        {
            ClientDatums(hq).Accept(DatumReport(x,z,Time.time,++datumSerial));
        }

        private void OpenAir()
        {
            Buoys = new BuoyField();
            Buoys.Log = World.Log;
            Buoys.Bathy = OnBathy;
            Buoys.OnDrop = OnBuoyDropped;
            airRandom = new System.Random(Environment.TickCount ^ 0x5eed);
        }

        private void ShutAir()
        {
            for (int i = 0; i < Kits.Count; i++)
            {
                AirKit kit=Kits[i];
                if (kit.DipRig) kit.DipRig.Release();
                UnhookRearm(kit);
            }
            rearmHooks.Clear();
            Kits.Clear();
            kitByUnit.Clear();
            hulls.Clear();
            masts.Clear();
            listeners.Clear();
            layerMeasured.Clear();
            layerForecast.Clear();
            Buoys = null;
            Content.SonobuoyVisual.Shut();
        }

        private void OnBathy(Buoy b)
        {
            if (b.Side < 0) return;
            HashSet<WaterRegion> readings;
            if (!layerMeasured.TryGetValue(b.Side,out readings)) layerMeasured[b.Side] = readings = new HashSet<WaterRegion>();
            readings.Add(LayerRegion(b.X,b.Z));
            float depth = LayerDepthAt(b.X,b.Z);
            for (int i = 0; i < Kits.Count; i++)
                if (Kits[i].Side == b.Side) Kits[i].Say(World, depth > 0f ? "LAYER " + depth.ToString("0") + " M" : "NO LAYER");
        }

        // A pilot can open the map or press Fire before the periodic scan.
        internal AirKit PilotKit(Aircraft a)
        {
            if(!a || !a.definition || a.definition.jsonKey!=Content.VentralBuoyBay.AircraftKey) return KitOf(a);
            if(!a.IsServer || World==null || Buoys==null || a.disabled) return null;
            HardpointSet set;
            int stamp;
            string key=Content.VentralBuoyBay.Resolve(a,out set,out stamp);
            if(key==null) return null;
            if(!kitByUnit.ContainsKey(a)) ScanAir(null,a);
            var kit=KitOf(a);
            if(kit!=null && kit.LoadStamp!=stamp) LoadBuoys(kit,a);
            return kit;
        }

        /// <summary>Periodic fleet scan, or just one newly piloted aircraft before its first drop.</summary>
        private void ScanAir(List<Unit> all,Aircraft pilot=null)
        {
            int count=pilot?1:all.Count;
            for (int i = 0; i < count; i++)
            {
                Aircraft a = pilot?pilot:all[i] as Aircraft;
                if (a == null || a.disabled || a.definition == null || kitByUnit.ContainsKey(a)) continue;
                if (!a.IsServer || a.NetworkHQ == null) continue;
                if (Content.AircraftUnits.IsRetiredAircraft(a.definition.jsonKey)) continue;
                AswKitSpec spec = AswCatalogue.For(a.definition.jsonKey);
                if (spec == null) spec = MountKit(a);
                if (spec == null) continue;
                int side = SideIndex(a.NetworkHQ);
                AirKit kit = new AirKit(World, spec, side, a.name, side >= 0 ? SidePictures[side] : null);
                kit.Owner = a;
                kit.Maritime = a.GetComponent<MaritimeSurfaceRadar>();
                LoadBuoys(kit, a);
                if (kit.Dip!=null)
                {
                    kit.Dip.WireWarning=delegate {
                        var helm=Helm.HelmStation.Instance;
                        if (a && helm && helm.Network!=null) helm.Network.WarnCable(a);
                    };
                }
                if (a.definition.jsonKey=="UT_Angler" && kit.Dip!=null)
                    kit.DipRig=Content.AnglerDippingRig.Attach(a,kit.Dip);
                Kits.Add(kit);
                kitByUnit[a] = kit;
                HookRearm(kit, a);
                FeedKit(kit, a);
                // Core 0.0.29: the aircraft's own ASW AI works this kit while nobody flies it
                AI.AswAircraftAI.Attach(a, kit, this);
                if (LogEvents)
                    UndertowPlugin.Log.LogInfo("Undertow acoustics: " + a.name + " carries " + (spec.HasDip ? "a dipping sonar, " : "") + spec.Buoys + " buoys" +
                                               (spec.Mad ? ", a magnetic detector" : "") + (spec.RadarMastKm > 0f ? ", a sea-search radar" : ""));
            }
            if(pilot) return;
            for (int i = 0; i < Kits.Count; i++)
            {
                Aircraft carrier = Kits[i].Owner as Aircraft;
                if (carrier && !carrier.disabled) LoadBuoys(Kits[i], carrier);
            }
            for (int i = Kits.Count - 1; i >= 0; i--)
            {
                AirKit kit = Kits[i];
                Unit u = kit.Owner as Unit;
                // (a kit that came with a mount goes with it: the aircraft may have been given another load at a base)
                if (u != null && !u.disabled && (kit.Spec.MountKey == null || MountSet(u as Aircraft, kit.Spec.MountKey) != null)) continue;
                kit.Remove(World);
                if (kit.DipRig) kit.DipRig.Release();
                UnhookRearm(kit);
                if (!ReferenceEquals(kit.Owner, null)) kitByUnit.Remove((Unit)kit.Owner);
                Kits.RemoveAt(i);
            }
        }

        /// <summary>The place in the aircraft where it carries a mount of this key now; null when it does not.</summary>
        public static HardpointSet MountSet(Aircraft a, string mountKey)
        {
            WeaponManager wm = a != null ? a.weaponManager : null;
            HardpointSet[] sets = wm != null ? wm.hardpointSets : null;
            if (sets == null || mountKey == null) return null;
            if(BuoyPacks.Floor(mountKey))
            {
                HardpointSet floor;
                int stamp;
                return Content.VentralBuoyBay.Resolve(a,out floor,out stamp)==mountKey?floor:null;
            }
            for (int i = 0; i < sets.Length; i++)
                if (sets[i] != null && sets[i].mount.WeaponMount != null && sets[i].mount.WeaponMount.jsonKey == mountKey) return sets[i];
            return null;
        }

        /// <summary>The kit a stock aircraft has because of what is in one of its bays (12.1); null without such a mount.</summary>
        internal static bool HasAswStation(Aircraft aircraft)
        {
            return aircraft && !aircraft.disabled && aircraft.definition &&
                !Content.AircraftUnits.IsRetiredAircraft(aircraft.definition.jsonKey) &&
                (AswCatalogue.For(aircraft.definition.jsonKey)!=null || MountKit(aircraft)!=null);
        }

        private static AswKitSpec MountKit(Aircraft a)
        {
            HardpointSet set;
            int stamp;
            string key=Content.VentralBuoyBay.Resolve(a,out set,out stamp);
            var spec=AswCatalogue.ForMount(key);
            if(spec!=null && !string.IsNullOrEmpty(a.definition.unitName)) spec.Name=a.definition.unitName;
            return spec;
        }

        /// <summary>
        /// The buoys an aircraft carries (Core 0.0.30): what its SB packs add up to when it bought some with its loadout;
        /// for a class that offers packs, none when a person flies it without one (they are paid for up front); else
        /// the class's own outfit (AI aircraft, a stock aircraft's rack, an aircraft built without the chutes set).
        /// Read again whenever the installed packs or who flies it change; a re-armed or re-bought loadout is full.
        /// </summary>
        private void LoadBuoys(AirKit kit, Aircraft a)
        {
            int p, act, t, stamp;
            bool chutes = Content.BuoyPackMounts.Mounted(a, out p, out act, out t, out stamp);
            bool piloted = a.Player || a.NetworkplayerRef.Valid();
            kit.AutoKind = !piloted;
            // An empty Angler rack has no virtual reserve, including before a player takes the seat.
            int mode = (kit.Spec.Key == "UT_Angler" || BuoyPacks.Floor(kit.Spec.Key)) && stamp == 0 ? -2 :
                !chutes ? -1 : stamp != 0 ? stamp : piloted ? -2 : -3;
            if (kit.LoadStamp == mode) return;
            if(BuoyPacks.Floor(kit.Spec.Key) && stamp!=0)
                kit.Spec.Key=kit.Spec.MountKey=act>0?BuoyPacks.FloorA:BuoyPacks.FloorP;
            kit.LoadStamp = mode;
            if (mode == -1 || mode == -3) kit.LoadGeneric(kit.Spec.Buoys);
            else if (mode == -2) kit.LoadTyped(0, 0, 0);
            else kit.LoadTyped(p, act, t);
            if(BuoyPacks.Floor(kit.Spec.Key)) kit.NextType=act>0?BuoyType.Active:BuoyType.Passive;
            Content.BuoyStation.Sync(a, kit);
            SyncSkua(kit, a, -1);
            SyncAnglerRack(kit, a, -1, 0);
            if (LogEvents) UndertowPlugin.Log.LogInfo("Undertow acoustics: " + kit.Name + " carries " + kit.BuoyCapacity + " buoys" + (kit.TypedStock ? " (P " + p + ", A " + act + ", T " + t + ", prepaid)" : ""));
        }

        /// <summary>When the game re-arms the aircraft at a base, its buoys are made up again - and paid for, as any store.</summary>
        private void HookRearm(AirKit kit, Aircraft a)
        {
            Action hook = delegate
            {
                if (World == null || !BuoyIssue.Current(kit, a)) return;
                int stampBefore = kit.LoadStamp;
                LoadBuoys(kit, a);
                // a loadout bought anew is full and was paid in the loadout menu: nothing more to put back
                bool rebought = kit.LoadStamp != stampBefore;
                int before = kit.BuoysLeft;
                bool lostSonar = kit.Dip != null && kit.Dip.State == DipState.Lost;
                float charged;
                bool paid = rebought || BuoyIssue.ChargeRefill(kit, a, out charged);
                kit.Refill(World, paid);
                Content.BuoyStation.Sync(a, kit);
                SyncSkua(kit, a, -1);
                if (!rebought) SyncAnglerRack(kit, a, -1, 0);
                if (!paid) kit.Say(World, "INSUFFICIENT FUNDS");
                if (before == kit.BuoysLeft && !lostSonar) return;
                Refills++;
                if (LogEvents) UndertowPlugin.Log.LogInfo("Undertow acoustics: " + kit.Name + " re-armed: " + before + " -> " + kit.BuoysLeft + " buoys");
            };
            try
            {
                a.OnRearmUnit += hook;
                rearmHooks[kit] = hook;
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow acoustics: no re-arming of the buoys of " + kit.Name + ": " + ex.Message);
            }
        }

        private void UnhookRearm(AirKit kit)
        {
            Action hook;
            if (!rearmHooks.TryGetValue(kit, out hook)) return;
            rearmHooks.Remove(kit);
            try
            {
                Unit u = kit.Owner as Unit;
                if (!ReferenceEquals(u, null)) u.OnRearmUnit -= hook;
            }
            catch (Exception)
            {
            }
        }

        /// <summary>A buoy from a rack in a bay: the doors of that bay open for it, as they do for the game's own loads.</summary>
        private void OnBuoyDropped(Buoy b)
        {
            Aircraft dropper = null;
            AirKit owner = null;
            for (int i = 0; i < Kits.Count; i++)
            {
                AirKit kit = Kits[i];
                if (kit.Id != b.OwnerId) continue;
                owner = kit;
                dropper = kit.Owner as Aircraft;
                if (kit.Spec.MountKey != null) OpenBay(dropper, kit.Spec.MountKey);
                break;
            }
            // the buoy one can see: out of the chute, down under its drogue, into the sea (6.8)
            // AirKit already deducted stock. The visual rack still has the pre-drop cell layout.
            var rack = owner != null && owner.Spec.Key == "UT_Angler" ? Content.BuoyLauncherRig.Ensure(dropper) : null;
            int fired = rack ? rack.NextAnglerCell((int)b.Type) : -1;
            int paint = rack ? rack.CellPaint(fired) : 0;
            var helm=Helm.HelmStation.Instance;
            if(helm && helm.Network!=null) helm.Network.BuoysChanged();
            Content.SonobuoyVisual.Dropped(b, dropper);
            if (dropper && owner != null) Content.BuoyStation.Sync(dropper, owner);
            SyncAnglerRack(owner, dropper, fired, paint);
            SyncSkua(owner, dropper, (int)b.Type);
        }

        private static void SyncSkua(AirKit kit, Aircraft aircraft, int kind)
        {
            var helm = Helm.HelmStation.Instance;
            if (kit != null && (kit.Spec.Key == "UT_Skua" || BuoyPacks.Floor(kit.Spec.Key)) && helm && helm.Network != null)
                helm.Network.BroadcastSkua(aircraft, kit, kind);
        }

        private static void SyncAnglerRack(AirKit kit, Aircraft aircraft, int fired, int paint)
        {
            if (kit == null || kit.Spec.Key != "UT_Angler" || !aircraft || !aircraft.IsServer) return;
            var rig = Content.BuoyLauncherRig.Ensure(aircraft);
            if (!rig) return;
            int p, a, t;
            if (kit.TypedStock)
            {
                p = kit.Left(BuoyType.Passive);
                a = kit.Left(BuoyType.Active);
                t = kit.Left(BuoyType.Bathy);
            }
            else if (rig.LoadSynced && rig.Passive + rig.Active + rig.Bt == kit.BuoysLeft + (fired >= 0 ? 1 : 0))
            {
                // A generic AI kit counts slots only. Retain the paint of every unfired cell.
                p = rig.Passive - (paint == Content.BuoyLauncherRig.AnglerCellPassive ? 1 : 0);
                a = rig.Active - (paint == Content.BuoyLauncherRig.AnglerCellActive ? 1 : 0);
                t = rig.Bt - (paint == Content.BuoyLauncherRig.AnglerCellBathy ? 1 : 0);
            }
            else
            {
                p = Math.Min(kit.BuoysLeft, Content.BuoyLauncherRig.AnglerDefaultPassive);
                a = Math.Min(kit.BuoysLeft - p, Content.BuoyLauncherRig.AnglerDefaultActive);
                t = kit.BuoysLeft - p - a;
            }
            var helm = Helm.HelmStation.Instance;
            // A smaller replacement pack can look like a sequence of drops. Clear the previous
            // layout first so all peers, including late joiners, seed the same full pack.
            if (fired < 0 && kit.BuoysLeft == kit.BuoyCapacity && rig.LoadSynced &&
                p <= rig.Passive && a <= rig.Active && t <= rig.Bt && p + a + t < rig.AnglerLoadedCells && p + a + t > 0)
            {
                rig.SyncAnglerLoad(0, 0, 0);
                if (helm && helm.Network != null) helm.Network.BroadcastBuoyRack(aircraft, rig, -1);
            }
            rig.SyncAnglerLoad(p, a, t);
            if (helm && helm.Network != null) helm.Network.BroadcastBuoyRack(aircraft, rig, fired);
        }

        private void OpenBay(Aircraft a, string mountKey)
        {
            // The VL-49 cassette opens its own hinge in VentralBuoyBay. Its hardpoint
            // door list belongs to the cargo ramp, including on the actual drop.
            if(BuoyPacks.Floor(mountKey)) return;
            try
            {
                HardpointSet set = MountSet(a, mountKey);
                if (set == null || set.hardpoints == null) return;
                bool any = false;
                for (int h = 0; h < set.hardpoints.Count; h++)
                {
                    Hardpoint hp = set.hardpoints[h];
                    if (hp == null || hp.bayDoors == null) continue;
                    for (int d = 0; d < hp.bayDoors.Length; d++)
                    {
                        if (hp.bayDoors[d] == null) continue;
                        hp.bayDoors[d].OpenDoor(Mathf.Max(BayOpenSeconds, hp.doorOpenDuration));
                        any = true;
                    }
                }
                if (any) BayOpenings++;
            }
            catch (Exception ex)
            {
                if (!bayWarned) UndertowPlugin.Log.LogWarning("Undertow acoustics: the doors of the bay could not be opened: " + ex.Message);
                bayWarned = true;
            }
        }

        private void FeedKit(AirKit kit, Aircraft a)
        {
            Transform tr = a.transform;
            GlobalPosition gp = GlobalPositionExtensions.ToGlobalPosition(tr.position);
            kit.X = gp.x;
            kit.Z = gp.z;
            kit.Height = tr.position.y - Datum.LocalSeaY;
            Vector3 v = a.rb != null ? a.rb.linearVelocity : Vector3.zero;
            kit.SpeedKmh = v.magnitude * 3.6f;
            kit.GroundKnots = new Vector2(v.x, v.z).magnitude / AcousticModel.KnotsToMps;
            Vector3 f = tr.forward;
            kit.HeadingDeg = Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f);
            kit.TrackDeg = v.x * v.x + v.z * v.z > 0.04f ? Mathf.Repeat(Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, 360f) : kit.HeadingDeg;
            kit.WaterDepth = WaterColumn.DepthAt((float)kit.X, (float)kit.Z);
            if (kit.DipRig)
            {
                kit.DipRig.Feed(kit);
                if (kit.Dip.Down && a.IsLanded()) kit.Dip.Raise();
                kit.WaterDepth=WaterColumn.DepthAt((float)kit.X+kit.DipMountX+kit.Dip.SwayEast,
                    (float)kit.Z+kit.DipMountZ+kit.Dip.SwayNorth);
            }
        }

        /// <summary>Each frame, before the world takes its step: the kits and the buoys.</summary>
        private void StepAir(float dt)
        {
            while (layerForecast.Count < sides.Count)
            {
                // the forecast each side starts with is off by up to 25 m (4.1)
                layerForecast.Add(airRandom.Next(-25, 26));
            }
            if (Kits.Count > 0)
            {
                // the boats as the detectors that are not sonars meet them
                hulls.Clear();
                masts.Clear();
                for (int i = 0; i < Carriers.Count; i++)
                {
                    AcousticCarrier c = Carriers[i];
                    SubmarinePlatform p = c.Boat;
                    if (p == null || p.Spec == null || !p.Ready || c.Unit == null || c.Unit.disabled) continue;
                    if (c.Hull == null)
                    {
                        c.Hull = new MagneticTarget { Id = c.Source.Id, Range = SensorCatalogue.MagneticRange(p.Spec) };
                        c.Mast = new MastTarget { Id = c.Source.Id };
                    }
                    c.Hull.Side = c.Source.Side;
                    c.Hull.X = c.Source.X;
                    c.Hull.Z = c.Source.Z;
                    c.Hull.Depth = c.Source.Depth;
                    hulls.Add(c.Hull);
                    // a boat on the surface is the game's own business (5.7); under it, only what it puts up shows
                    bool under = p.State != DepthState.Surfaced && p.Masts != null;
                    c.Mast.Side = c.Source.Side;
                    c.Mast.X = c.Source.X;
                    c.Mast.Z = c.Source.Z;
                    c.Mast.Radiating = under && p.Masts.Exposed(MastKind.Radar,p.Depth);
                    c.Mast.Snorkel = under && p.Masts.Exposed(MastKind.Snorkel, p.Depth);
                    c.Mast.Mast = under && (p.Masts.Exposed(MastKind.Periscope, p.Depth) || p.Masts.Exposed(MastKind.Esm, p.Depth) ||
                                            p.Masts.Exposed(MastKind.Comms, p.Depth) || p.Masts.Exposed(MastKind.Radar, p.Depth));
                    if (c.Mast.Mast || c.Mast.Snorkel) masts.Add(c.Mast);
                }
                for (int i = 0; i < Kits.Count; i++)
                {
                    AirKit kit = Kits[i];
                    Aircraft a = kit.Owner as Aircraft;
                    if (a == null || a.disabled) continue;
                    FeedKit(kit, a);
                    if (kit.Maritime) kit.Maritime.Step(this, kit);
                    kit.Step(World, dt, hulls, masts, airRandom);
                }
            }
            if (Buoys == null) return;
            listenerClock += dt;
            if (listenerClock >= 1f || listeners.Count == 0)
            {
                listenerClock = 0f;
                listeners.Clear();
                if (Buoys.Buoys.Count > 0)
                {
                    for (int i = 0; i < Kits.Count; i++)
                    {
                        AirKit kit = Kits[i];
                        SetListener(kit.Side,kit.X,kit.Z,kit.Height,kit.Spec.Channels,false);
                    }
                    for (int i = 0; i < Carriers.Count; i++)
                    {
                        AcousticCarrier c = Carriers[i];
                        if (c.Boat != null || c.Unit == null || c.Unit.disabled) continue;
                        SetListener(c.Side,c.Source.X,c.Source.Z,0,32,true);
                    }
                }
            }
            if (Buoys.Buoys.Count > 0) Buoys.Step(World, listeners);
            // HelmNetwork advances client-only replays every frame on the rack's scaled clock.
            if(!Content.SonobuoyVisual.Remote) Content.SonobuoyVisual.Tick(World.Now+dt);
        }
    }
}
