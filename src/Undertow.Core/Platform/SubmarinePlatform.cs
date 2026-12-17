using System;
using UnityEngine;

namespace Undertow.Platform
{
    public enum DepthState
    {
        Surfaced,
        Periscope,
        Shallow,
        Deep
    }

    /// <summary>
    /// Depth and trim of one submarine (design document 10.1 / 18.4, route A): the unit is a stock Ship; this component
    /// takes over the vertical axis on the simulating peer (the host). Verified in game on 2026-11-30:
    ///   * "trim" ballast at the hull's trim point cancels the excess buoyancy the game applies (also while awash),
    ///   * "control" ballast at the centre of mass carries the depth loop, so changing depth does not pitch the boat,
    ///   * a pitch torque stands for trim tanks and planes; under way, pitch times speed changes depth on its own.
    /// The stock sunk/capsized rule is switched off for registered submarines (SubmarineRegistry).
    ///
    /// All depths are keel depths: metres from the sea surface down to the lowest point of the hull.
    /// </summary>
    public class SubmarinePlatform : MonoBehaviour
    {
        /// <summary>Set on the unit template by the unit factory.</summary>
        public string SpecKey;

        // ---- orders (set by the AI, the helm station or a test)
        /// <summary>Keel depth to hold. Anything not deeper than the surfaced draft means: stay on / come to the surface.</summary>
        internal Boss.K99BBossController Fortress;
        internal float PlaneAuthority {get{return Fortress && Fortress.Damage!=null?Fortress.Planes.Authority:1;}}
        internal float Margin {get{return Fortress && Fortress.Loaded?Fortress.Planes.Margin:0;}}
        public float OrderedDepth;
        public bool CrashDive;
        /// <summary>Blow everything and come up without braking; stays in force until it is cleared.</summary>
        public bool EmergencyBlow;
        /// <summary>Degrees, bow up positive. NaN = the platform trims by itself.</summary>
        public float OrderedPitch = float.NaN;
        /// <summary>False: hold neutral buoyancy only and leave the depth to pitch and thrust.</summary>
        public bool DepthLoop = true;
        /// <summary>Engine order; drives the throttle while somebody has the helm.</summary>
        public Telegraph EngineOrder = Telegraph.Stop;
        /// <summary>Rudder, -1 (hard to port) .. 1 (hard to starboard); used while somebody has the helm.</summary>
        public float RudderOrder;
        /// <summary>
        /// Running order "silent running" (design 4.2): no faster than the class's silent speed whatever the telegraph
        /// says; 3 dB quieter while that is kept. Later systems read it too (no active sonar, slower reloading).
        /// </summary>
        public bool SilentRunning;
        /// <summary>Running order "avoid cavitation": no faster than the propeller stays quiet at the present depth.</summary>
        public bool AvoidCavitation;

        // ---- state (read by AI, interface, tests)
        /// <summary>The platform simulates this boat (true on the host only).</summary>
        public bool Ready { get; private set; }
        /// <summary>Depth, pitch and state are being worked out (on every peer; on clients from the replicated pose).</summary>
        public bool HasDepth
        {
            get { return Hull != null; }
        }
        /// <summary>
        /// A person (later also Undertow's own AI) has the helm: throttle and rudder follow EngineOrder / RudderOrder and
        /// the stock ship AI is switched off. Otherwise the stock AI steers and the platform only limits its throttle.
        /// </summary>
        public bool ManualHelm { get; private set; }
        /// <summary>
        /// Undertow's own tactical AI has the helm (Core 0.0.29): throttle and rudder follow EngineOrder / RudderOrder as
        /// under ManualHelm and the stock ship AI is off. A person taking the helm clears it at once.
        /// </summary>
        public bool AiHelm { get; private set; }
        /// <summary>The autonomous submarine brain of this boat (Core 0.0.29); it yields whenever a person has the helm.</summary>
        public AI.SubmarineTacticalAI TacticalAI { get; private set; }
        public PowerPlant Power { get; private set; }
        /// <summary>Compartment flooding, the HPA air bank and damage control (Core 0.0.26).</summary>
        public SubmarineFlooding Flooding { get; private set; }
        /// <summary>Working depth the hull is still rated for, m: shallower once the pressure hull is damaged.</summary>
        public float EffectiveWorkingDepth
        {
            get { return Flooding != null && Spec != null ? Flooding.EffectiveWorkingDepth : (Spec != null ? Spec.WorkingDepth : 0f); }
        }
        /// <summary>Conventional inventory of this live boat, owned by its simulating peer.</summary>
        public Undertow.Stores.BoatStores Stores { get; private set; }
        // A private hull is commissioned with exactly the stores on its paid manifest.
        internal bool InstallFleetStores(Undertow.Stores.BoatStores stores,bool restore=false)
        {
            if (stores==null || !Ship || !Ship.IsServer || (!restore && (Ready || Stores!=null))) return false;
            if (restore && Ready)
            {
                Tubes=new Undertow.Stores.TubeRack(stores,Spec.TorpedoTubes);
                HeavyTubes=NewHeavyTubes(stores);
            }
            if (PayloadBay == null) PayloadBay = Undertow.Stores.StrategicPayloadBay.ForBoat(this);
            Stores = stores;
            return true;
        }
        public Undertow.Stores.TubeRack Tubes { get; private set; }
        /// <summary>The 650 mm WH-650 slots, on a boat that has any (docs/SPEC.md 8.4); null otherwise.</summary>
        public Undertow.Stores.TubeRack HeavyTubes { get; private set; }
        /// <summary>Which tube fired when: none fires again before its door has cycled (docs/SPEC.md 8.4).</summary>
        internal readonly Undertow.Stores.TubeSalvoGuard SalvoGuard = new Undertow.Stores.TubeSalvoGuard();
        internal const string HeavyTubeModel = "WH-650";
        internal const double HeavyTubeReloadSeconds = 75d;

        private Undertow.Stores.TubeRack NewHeavyTubes(Undertow.Stores.BoatStores stores)
        {
            return stores!=null && Spec!=null && Spec.HeavyTubes>0
                ? new Undertow.Stores.TubeRack(stores,Spec.HeavyTubes,HeavyTubeModel,HeavyTubeReloadSeconds) : null;
        }
        internal Undertow.Stores.TorpedoRun LastTorpedo;
        public Undertow.Stores.StrategicPayloadBay PayloadBay { get; private set; }
        /// <summary>The boat's layered torpedo defence: decoys and hard-kill interceptors (Core 0.0.27).</summary>
        public Undertow.Stores.TorpedoDefenseController Defense { get; private set; }
        public MastSet Masts { get; private set; }
        public Content.WardenElytra Elytra { get; private set; }
        public Content.BoatFittings Fittings { get; private set; }
        public SubmarineTowArray TowArray { get; private set; }
        /// <summary>Core 0.0.31: the boat's VLF broadcast reception while its communications mast is under (None with the mast up).</summary>
        public Acoustics.VlfLinkState VlfState { get; internal set; }
        public float LastVlfReceiveTime { get; private set; }
        internal double LastVlfReceiveNetTime { get; private set; }
        internal uint VlfSequence { get; private set; }
        internal Display.SnapshotContact[] VlfSnapshot { get; private set; }
        internal bool RemoteCommsContext { get; private set; }
        internal bool HasAuthoritativeRemoteComms { get; private set; }
        internal bool RemoteSurfaced { get; private set; }
        internal byte RemoteExposure { get; private set; }
        internal Acoustics.VlfLinkState RemoteVlfState { get; private set; }
        private float lastCommsUpdate;

        internal void RecordVlfReceive(float now, Display.SnapshotContact[] contacts, double receivedNetTime)
        {
            if (++VlfSequence == 0) VlfSequence = 1;
            LastVlfReceiveTime = now;
            LastVlfReceiveNetTime = receivedNetTime;
            int count = contacts == null ? 0 : Math.Min(contacts.Length, Display.SubmarineMapFog.SnapshotLimit);
            VlfSnapshot = new Display.SnapshotContact[count];
            if (count != 0) Array.Copy(contacts, VlfSnapshot, count);
        }

        internal void ApplyRemoteCommsState(Helm.HelmComms state, float now, double currentNetTime, float oneWayLatencySec)
        {
            RemoteCommsContext = true;
            bool synced = !double.IsNaN(currentNetTime) && !double.IsNaN(state.SentNetTime) &&
                currentNetTime >= state.SentNetTime;
            if (synced) oneWayLatencySec = (float)(currentNetTime - state.SentNetTime);
            lastCommsUpdate = now - oneWayLatencySec;
            HasAuthoritativeRemoteComms = oneWayLatencySec >= 0 && oneWayLatencySec < Helm.HelmNetwork.CommsGrace;
            RemoteSurfaced = state.Surfaced;
            RemoteExposure = state.Exposure;
            RemoteVlfState = VlfState = state.Link;
            ApplyExposure(state.Exposure);
            LastVlfReceiveNetTime = state.ReceivedNetTime;
            // Do not acknowledge a picture until a synchronized network clock can date it. The next heartbeat will resend it.
            if (state.Sequence == 0 || !synced || float.IsInfinity(oneWayLatencySec) || !(oneWayLatencySec >= 0))
            {
                VlfSequence = 0;
                LastVlfReceiveTime = float.NegativeInfinity;
                VlfSnapshot = null;
                return;
            }
            float age = Display.SubmarineMapFog.EvaluateRemoteSnapshotAgeSec(synced, currentNetTime,
                state.ReceivedNetTime, state.Age, 0f, oneWayLatencySec);
            if (float.IsInfinity(age) || float.IsNaN(age) || age < 0f)
            {
                VlfSequence = 0;
                LastVlfReceiveTime = float.NegativeInfinity;
                VlfSnapshot = null;
                return;
            }
            float received = now - age;
            if (state.Sequence != VlfSequence)
            {
                VlfSequence = state.Sequence;
                LastVlfReceiveTime = received;
                VlfSnapshot = state.Contacts;
            }
            else LastVlfReceiveTime = Math.Min(LastVlfReceiveTime, received);
        }

        internal void ExpireRemoteComms(float now)
        {
            if (now - lastCommsUpdate >= Helm.HelmNetwork.CommsGrace || now < lastCommsUpdate)
                HasAuthoritativeRemoteComms = false;
        }

        internal void ResetRemoteCommsState()
        {
            // Keep the remote context even if the local pose still looks surfaced.
            RemoteCommsContext = true;
            HasAuthoritativeRemoteComms = RemoteSurfaced = false;
            RemoteVlfState = VlfState = Acoustics.VlfLinkState.None;
            ApplyExposure(RemoteExposure = 0);
            LastVlfReceiveTime = float.NegativeInfinity;
            LastVlfReceiveNetTime = double.NaN;
            VlfSequence = 0;
            VlfSnapshot = null;
        }

        internal void FitTowArray()
        {
            if (TowArray == null) TowArray = new SubmarineTowArray(this);
        }
        public float SpeedKnots { get; private set; }
        public float HeadingDeg { get; private set; }
        /// <summary>Speed above which the propeller cavitates at the present depth, knots (deeper = faster).</summary>
        public float CavitationKnotsNow { get; private set; }
        public bool Cavitating { get; private set; }
        /// <summary>The fastest the running orders allow right now, knots; infinity = no order in force.</summary>
        public float SpeedLimitKnots { get; private set; }
        /// <summary>Acoustic signature now, dB (design 4.2). The acoustic model will listen to this number.</summary>
        public float Signature { get; private set; }
        /// <summary>How far the highest point of the hull lies under the surface, m (negative: out of the water).</summary>
        public float HullTopDepth
        {
            get { return Hull != null ? Depth - (Hull.TopLocalY - Hull.KeelLocalY) : 0f; }
        }
        public SubmarineSpec Spec { get; private set; }
        public HullModel Hull { get; private set; }
        public Ship Ship { get; private set; }
        /// <summary>Keel depth now, m.</summary>
        public float Depth { get; private set; }
        /// <summary>Keel depth when the boat floats with blown tanks, m.</summary>
        public float SurfacedDraft { get; private set; }
        internal static float StockTargetDepthMargin = 3f;
        /// <summary>Stock weapons can target the boat through this margin below its surfaced keel depth.</summary>
        public bool StockTargetable
        {
            get { return FreshHull ? remoteHull.Targetable : HasDepth ? Depth <= SurfacedDraft + StockTargetDepthMargin :
                !(Fortress && Fortress.RaidPatrol != null); }
        }
        public float SinkRate { get; private set; }
        public float PitchDeg { get; private set; }
        public float RollDeg { get; private set; }
        public DepthState State { get; private set; }
        /// <summary>On the surface with blown tanks (the depth loop is idle).</summary>
        public bool Surfaced { get; private set; }
        /// <summary>1 = as much hull out of the water as when floating on the surface, 0 = fully under water.</summary>
        public float AwashFraction { get; private set; }
        /// <summary>Total ballast force / neutral ballast: 0 = blown, 1 = neutral when fully submerged.</summary>
        public float BallastFraction { get; private set; }
        public float PitchTorqueFraction { get; private set; }
        /// <summary>Seconds spent below the working depth, weighted by how far below; the hull fails at 1.</summary>
        public float HullStress { get; private set; }
        /// <summary>The hull that is left cannot carry the boat any more, even with every tank blown.</summary>
        public bool Foundering { get; private set; }
        /// <summary>Least water depth under the boat and on its track ahead, m. Infinity while the map's grid is not ready.</summary>
        public float WaterDepth { get; private set; }
        /// <summary>Deepest keel depth the seabed allows here (design 4.1), m.</summary>
        public float SeabedLimit { get; private set; }

        private const float LookAheadSeconds = 40f;

        private Rigidbody rb;
        private Vector3 keelPointLocal;
        private bool shockAscent;

        internal void BroachAfterShock()
        {
            shockAscent = true;
            EmergencyBlow = true;
            OrderedDepth = 0;
            CrashDive = false;
        }

        internal void ShockHull(float loss, PersistentID owner)
        {
            var part = floodParts[(int)FloodCompartmentId.Midships];
            if (part && !part.IsDetached() && part.hitPoints > 0)
                part.TakeDamage(0, 0, 1, 0, loss * floodPartHP[(int)FloodCompartmentId.Midships], owner);
            if (loss >= 1 && !Ship.disabled)
            {
                Ship.Networkdisabled = true;
                Ship.ReportKilled();
            }
        }
        private int initTicks;
        private DiveRates diveRates;
        private int seabedTick;
        private readonly DepthKeeper keeper = new DepthKeeper();
        private float waveDrag;           // N per (m/s)^2 on the surface
        private float capsizedFor, founderingFor;
        private Content.ModelParts model;
        private int hideChecks;
        private float nextHideCheck;

        private ShipAI stockAi;
        private bool stockAiWasOn;
        private float lastObservedDepth;
        private bool wasStockTargetable = true;
        // the pressure-hull sections the flooding model reads (bow, midships, stern; the sail and side pods do not flood)
        private readonly ShipPart[] floodParts = new ShipPart[3];
        private readonly float[] floodPartHP = new float[3];
        private readonly bool[] floodPartBound = new bool[3];

        internal Stores.SubmarineAssists Assists;
        private TargetDetector[] donorDetectors;
        internal byte Exposure;
        // The mast-only message has five spare bits. Keep the helm exposure mask at three bits.
        internal byte MastSignalBits { get; private set; }
        internal void ApplyMastSignal(byte bits)
        {
            ApplyExposure((byte)(bits & 7));
            if (Masts == null) return;
            for (int i=0; i<MastSet.Count; ++i)
                Masts.Order((MastKind)i, (bits & (8 << i)) != 0);
        }
        internal bool DetectorExposed(bool radar)
        {
            if(Fortress && radar && Ship && Ship.IsServer) return Fortress.Loaded && Fortress.Damage!=null && Fortress.Damage.Emitting;
            if (Ship && !Ship.IsServer) return !Ship.disabled && (Exposure & (radar ? 1 : 2))!=0;
            return Ship && !Ship.disabled && HasDepth && Masts!=null &&
                Masts.DetectorExposed(radar,State==DepthState.Surfaced,Depth);
        }
        internal static void ApplyDetector(TargetDetector detector,byte exposed)
        {
            detector.activated=(exposed & (detector is Radar ? 1 : 2))!=0 && detector.IsOperational();
        }

        internal void ApplyExposure(byte state)
        {
            Exposure=state;
            if (donorDetectors == null) return;
            foreach (var detector in donorDetectors)
                if (detector) ApplyDetector(detector,state);
        }

        private void SyncDonorDetectors()
        {
            if (Ship && !Ship.IsServer) return; // ReceiveMast and helm replies own the entire replicated mask.
            byte state=(byte)((DetectorExposed(true) ? 1 : 0) | (DetectorExposed(false) ? 2 : 0) |
                (Ship && !Ship.disabled && HasDepth && Masts != null && Masts.Exposed(MastKind.Comms, Depth) ? 4 : 0));
            byte bits = state;
            if (Masts != null && Ship && !Ship.disabled)
                for (int i=0; i<MastSet.Count; ++i)
                    if (Masts.Ordered((MastKind)i)) bits |= (byte)(8 << i);
            bool changed=MastSignalBits!=bits;
            MastSignalBits=bits;
            ApplyExposure(state);
            if (changed && Ship && Ship.IsServer)
            {
                var helm=Helm.HelmStation.Instance;
                if (helm && helm.Network!=null) helm.Network.MastChanged(this);
            }
        }

        private void Awake()
        {
            LastVlfReceiveTime = float.NegativeInfinity;
            Content.UnitFactory.Disarm(gameObject);
            donorDetectors=GetComponentsInChildren<TargetDetector>(true);
            Ship = GetComponent<Ship>();
            Assists=new Undertow.Stores.SubmarineAssists(this,GetComponentsInChildren<ShipPart>(true));
            if (Ship) Ship.onDisableUnit+=Assists.OnDisabled;
            Spec = SubmarineSpecs.Find(SpecKey);
            if (Spec != null)
            {
                Power = new PowerPlant(Spec);
                Masts = new MastSet(Spec);
                Flooding = new SubmarineFlooding();
            }
            SyncDonorDetectors();
            if (Ship != null) SubmarineRegistry.Register(Ship, this);
            Defense = GetComponent<Undertow.Stores.TorpedoDefenseController>();
            if (!Defense) Defense = gameObject.AddComponent<Undertow.Stores.TorpedoDefenseController>();
            Defense.Bind(this);
            if (Ship && Spec!=null) Content.HullFracture.Bind(Ship,Spec.Key,GetComponentsInChildren<ShipPart>(true));
            model = GetComponentInChildren<Content.ModelParts>(true);
            gameObject.AddComponent<Content.SubmarinePropWake>().Bind(this,model);
            gameObject.AddComponent<Content.SubmarineAudio>().Bind(this);
            gameObject.AddComponent<Content.SubmarineFloodingVisual>().Bind(this);
            TacticalAI = GetComponent<AI.SubmarineTacticalAI>();
            if (!TacticalAI) TacticalAI = gameObject.AddComponent<AI.SubmarineTacticalAI>();
            TacticalAI.Bind(this);
            Fortress=GetComponent<Boss.K99BBossController>();
            if(Fortress) TacticalAI.enabled=false;
            if (model != null)
            {
                HideDonorLook();
                if (Spec != null) Fittings = Content.BoatFittings.Bind(transform, model.transform, Spec.Key);
                if (Spec != null && Spec.Key == "UT_Warden") Elytra = Content.WardenElytra.Bind(transform, model.transform);
                if (Ship && Spec != null)
                    gameObject.AddComponent<SubmarineDamageVisual>().Bind(Ship, model.transform, Spec);
            }
        }

        /// <summary>
        /// A boat with its own model shows only that: everything else under the unit that draws a mesh (the hull it is
        /// built on, and what the game hangs on it after spawning) is switched off for rendering. Effects stay.
        /// </summary>
        private void HideDonorLook()
        {
            Renderer[] all = GetComponentsInChildren<Renderer>(true);
            Transform keep = model.transform;
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null || r.forceRenderingOff || r.transform.IsChildOf(keep)) continue;
                if (r.GetComponentInParent<SubmarineSectionLook>(true)) continue;
                if (r.GetComponentInParent<Undertow.Stores.TorpedoRun>(true)) continue;
                if (r.GetComponentInParent<Undertow.Stores.StoreDrillCue>(true)) continue;
                if (r is MeshRenderer || r is SkinnedMeshRenderer) r.forceRenderingOff = true;
            }
        }

        private void Update()
        {
            if (Ship && Ship.disabled) Assists.Settle();
            SyncDonorDetectors();
            if (TowArray != null) TowArray.Tick(Time.deltaTime);
            if (model == null) return;
            // mounts and details the game adds in the first moments after spawning
            if (hideChecks < 12 && Time.time >= nextHideCheck)
            {
                hideChecks++;
                nextHideCheck = Time.time + 1f;
                HideDonorLook();
            }
            if (Elytra != null) Elytra.Tick(Time.deltaTime);
            if (Fittings != null) Fittings.Tick(Time.deltaTime);
            model.Apply(Masts, HasDepth ? SpeedKnots : 0f, Time.deltaTime);
        }

        /// <summary>Hands the helm to a person (true) or back to the ship's own AI (false). Host only.</summary>
        public void SetManualHelm(bool manual)
        {
            if (ManualHelm == manual || Ship == null) return;
            ManualHelm = manual;
            if(Fortress && Fortress.Rail!=null)
            {
                // Hand over the existing cycle, never a pending shot or designation.
                Fortress.AI.StandDown();
                Fortress.Vls.CancelPending();
                foreach(var bay in Fortress.Drones.Bays)
                    if(!bay.Released && bay.Target) {bay.Target=null;bay.Closing=true;}
                Fortress.Rail.ClearTarget();
                Fortress.Rail.FireRequested=false;
                Fortress.NuclearPermission=false;
                Fortress.Drones.Designation=null;
                Fortress.Drones.Mode=manual?Boss.K99BDroneCatapult.Command.Hold:Boss.K99BDroneCatapult.Command.Auto;
            }
            if (stockAi == null) stockAi = Ship.GetComponentInChildren<ShipAI>(true);
            if (manual)
            {
                if (AiHelm)
                {
                    // the person takes over from Undertow's AI at once; the stock AI is already off and
                    // stockAiWasOn still holds what it was before the AI took the helm
                    AiHelm = false;
                    CrashDive = false;
                }
                else stockAiWasOn = stockAi != null && stockAi.enabled;
                if (stockAi != null) stockAi.enabled = false;
            }
            else
            {
                var acoustics=Undertow.Acoustics.AcousticDriver.Instance;
                if (acoustics) acoustics.SetActiveSonar(acoustics.CarrierOf(Ship),false);
                if (TowArray != null) TowArray.Recall();
                RudderOrder = 0f;
                if (stockAi != null) stockAi.enabled = stockAiWasOn;
            }
        }

        /// <summary>
        /// Hands the helm to Undertow's tactical AI (true) or back to the ship's stock AI (false). Host only; no effect
        /// while a person has the helm (ManualHelm always wins).
        /// </summary>
        internal void SetAiHelm(bool ai)
        {
            if (Ship == null || ManualHelm || AiHelm == ai) return;
            if (stockAi == null) stockAi = Ship.GetComponentInChildren<ShipAI>(true);
            if (ai)
            {
                stockAiWasOn = stockAi != null && stockAi.enabled;
                if (stockAi != null) stockAi.enabled = false;
                AiHelm = true;
            }
            else
            {
                AiHelm = false;
                RudderOrder = 0f;
                CrashDive = false;
                if (stockAi != null) stockAi.enabled = stockAiWasOn;
            }
        }

        private void OnDisable()
        {
            if (TowArray != null) TowArray.Reset();
        }

        private void OnDestroy()
        {
            if (TowArray != null) TowArray.Dispose();
            if (Ship != null) { Ship.onDisableUnit-=Assists.OnDisabled; SubmarineRegistry.Unregister(Ship); }
        }

        /// <summary>Use the platform on a ship that was not built by the unit factory (tests on stock hulls).</summary>
        public void Adopt(Ship ship, SubmarineSpec spec)
        {
            Ship = ship;
            Spec = spec;
            Power = new PowerPlant(spec);
            Masts = new MastSet(spec);
            if (Spec != null) Flooding = new SubmarineFlooding();
            SubmarineRegistry.Register(ship, this);
        }

        /// <summary>Deepest keel depth the platform holds right now: the hull's crush depth, or less where the seabed is near.</summary>
        public float MaxOrderDepth()
        {
            return Spec != null ? Mathf.Min(Spec.CrushDepth, SeabedLimit) : 0f;
        }

        /// <summary>
        /// The least water under the boat and along the next 40 seconds of its track, and the keel depth that leaves the
        /// clearance of design 4.1 over it. Looked up twice a second: the map's grid (250 m cells, which smooth a steep
        /// island flank by 15 m on average and up to 70 m), and an echo sounder for the real seabed where the map has one.
        /// </summary>
        private void SoundTheSeabed()
        {
            Vector3 here = rb.worldCenterOfMass;
            Vector3 run = rb.linearVelocity;
            run.y = 0f;
            float least = float.PositiveInfinity;
            for (int i = 0; i <= 4; i++)
            {
                Vector3 p = here + run * (LookAheadSeconds * i / 4f);
                if (Ocean.WaterColumn.Ready) least = Mathf.Min(least, Ocean.WaterColumn.ShallowestAtLocal(p));
                least = Mathf.Min(least, EchoDepth(p));
            }
            WaterDepth = least;
            SeabedLimit = float.IsPositiveInfinity(least) ? least : Ocean.WaterColumn.MaxKeelDepth(Mathf.Max(0f, least), Spec.PeriscopeDepth);
        }

        /// <summary>Depth of the first solid ground under the sea surface at a spot; infinity where the map has none.</summary>
        internal static float EchoDepth(Vector3 worldPosition)
        {
            float sea = Datum.LocalSeaY;
            RaycastHit hit;
            if (Physics.Raycast(new Vector3(worldPosition.x, sea, worldPosition.z), Vector3.down, out hit, 2000f, 1 << 6, QueryTriggerInteraction.Ignore))
                return hit.distance;
            return float.PositiveInfinity;
        }

        private bool TryInit()
        {
            if (Ship == null || Spec == null) return false;
            rb = Ship.rb;
            if (rb == null || Ship.parts == null || Ship.parts.Count == 0) return false;
            initTicks++;
            if (initTicks < 5) return false;     // let the parts take their heights from their colliders first
            HullModel hull = HullModel.Build(Ship, Spec.MetacentricHeight);
            if (hull == null) return false;
            if (!hull.PartsInitialised() && initTicks < 150) return false;
            // TryInit is reached only by the peer simulating this boat; remote observers keep the replicated pose.
            diveRates = PlatformConfiguration.RatesFor(Spec);
            Power.EnduranceMultiplier = PlatformConfiguration.BatteryEnduranceMultiplier;
            Hull = hull;
            WaterDepth = float.PositiveInfinity;
            SeabedLimit = float.PositiveInfinity;

            // The game computes the centre of mass from the colliders. A hull that lies almost completely in the water has
            // to carry it under the centre of its buoyancy or it floats down by the head or stern (the stand-in hull did,
            // by 17 degrees). Level on the surface needs it under the surfaced centre; the trim point then takes care of
            // the difference to the fully submerged centre.
            Vector3 stock = rb.centerOfMass;
            Vector3 com = new Vector3(hull.SurfacedCentreLocal.x,
                                      Mathf.Min(hull.SurfacedCentreLocal.y, hull.BuoyancyCentreLocal.y) - Spec.MetacentricHeight,
                                      hull.SurfacedCentreLocal.z);
            rb.centerOfMass = com;
            hull.SetMassCentre(com, Spec.MetacentricHeight);
            SurfacedDraft = hull.SurfacedDraft;
            keelPointLocal = new Vector3(com.x, hull.KeelLocalY, com.z);

            // Surfaced, a submarine is slower than submerged (wave-making). The game's drag only scales with the wetted
            // share of the hull, which would make it faster, so the platform adds the missing resistance on the surface.
            float vSub = Spec.MaxSubmergedKnots * SubmarineSpecs.KnotsToMps, vSurf = Spec.MaxSurfacedKnots * SubmarineSpecs.KnotsToMps;
            waveDrag = vSurf > 0.1f ? Mathf.Max(0f, hull.SubmergedForwardDrag * (vSub * vSub / (vSurf * vSurf)) - hull.SurfacedForwardDrag) : 0f;

            if (Stores == null)
            {
                if (Ship.IsServer) PayloadBay = Undertow.Stores.StrategicPayloadBay.ForBoat(this);
                Stores = Undertow.Stores.BoatStores.ForClass(Spec.Key, PayloadBay != null ? PayloadBay.ConvertedPods : 0);
            }
            if (Tubes == null && Ship.IsServer) Tubes = new Undertow.Stores.TubeRack(Stores, Spec.TorpedoTubes);
            if (HeavyTubes == null && Ship.IsServer) HeavyTubes = NewHeavyTubes(Stores);
            BindFloodParts();
            Content.UnitFactory.Disarm(gameObject);
            if (Ship.IsServer && Fortress && Fortress.RaidPatrol != null && !ManualHelm)
            {
                // Correct the approximate spawn origin once the donor hull has supplied its keel offset.
                Vector3 at = rb.position;
                at.y = Datum.LocalSeaY - 100f - (rb.rotation * keelPointLocal).y;
                rb.position = at;
                Ship.transform.position = at;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                Masts.LowerAll();
            }
            Ready = true;
            Vector2 gm = hull.SurfacedStability();
            UndertowPlugin.Log.LogInfo("Undertow: " + Ship.name + " platform ready: mass " + (hull.Mass / 1000f).ToString("0") + " t, buoyancy/weight " +
                                       (hull.MaxBuoyancy / hull.Weight).ToString("0.00") + (hull.Floats ? "" : " (DOES NOT FLOAT)") + ", surfaced draft " + SurfacedDraft.ToString("0.00") +
                                       " m with " + (hull.SurfacedFraction * 100f).ToString("0") + "% under water, hull top " + (hull.TopLocalY - hull.KeelLocalY).ToString("0.0") +
                                       " m above keel, centre of mass " + stock.ToString("F2") + " -> " + com.ToString("F2") + ", surfaced GM roll/pitch " +
                                       gm.x.ToString("0.00") + "/" + gm.y.ToString("0.00") + " m");
            return true;
        }

        /// <summary>
        /// The three pressure-hull sections, named as SubmarineDamageVisual names them: bow ("bow" / "bow1"), midships (the
        /// ship's own part / "Root" / the ship's name) and stern ("stern" / "stern1"). Full health is the template's hit
        /// points where there is a template, so damage taken before binding still counts.
        /// </summary>
        private void BindFloodParts()
        {
            ShipPart[] parts = Ship.GetComponentsInChildren<ShipPart>(true);
            var template = Ship.definition ? Ship.definition.unitPrefab : null;
            ShipPart[] templateParts = template ? template.GetComponentsInChildren<ShipPart>(true) : new ShipPart[0];
            for (int i = 0; i < 3; i++)
            {
                ShipPart part;
                if (i == 0) part = FindPart(parts, "bow", "bow1");
                else if (i == 2) part = FindPart(parts, "stern", "stern1");
                else
                {
                    part = Ship.GetComponent<ShipPart>();
                    if (!part) part = FindPart(parts, "Root", Ship.name);
                }
                floodParts[i] = part;
                floodPartBound[i] = part != null;
                if (!part) continue;
                ShipPart full = i == 1 && template && part == Ship.GetComponent<ShipPart>() ? template.GetComponent<ShipPart>() : FindPart(templateParts, part.name, null);
                float capacity = full && full.hitPoints > 0f ? full.hitPoints : part.hitPoints;
                floodPartHP[i] = Mathf.Max(1f, capacity);
            }
        }

        private static ShipPart FindPart(ShipPart[] parts, string name, string alternative)
        {
            for (int i = 0; i < parts.Length; i++) if (parts[i] && parts[i].name == name) return parts[i];
            if (alternative == null) return null;
            for (int i = 0; i < parts.Length; i++) if (parts[i] && parts[i].name == alternative) return parts[i];
            return null;
        }

        /// <summary>Hands each bound section's health to the flooding model (a section that is gone counts as destroyed).</summary>
        private void PollFloodParts()
        {
            for (int i = 0; i < 3; i++)
            {
                if (!floodPartBound[i]) continue;
                ShipPart part = floodParts[i];
                bool detached = !part || part.IsDetached();
                float health = detached ? 0f : Mathf.Clamp01(part.hitPoints / floodPartHP[i]);
                Flooding.ApplyCompartmentHealth((FloodCompartmentId)i, health, detached);
            }
        }

        /// <summary>
        /// On a peer that does not simulate the boat: depth, attitude and state from the pose the host sends, so that
        /// interface and rules there read the same numbers. No forces.
        /// </summary>
        Helm.SeaFrame remoteHull;
        float hullAt;
        bool FreshHull {get{return remoteHull!=null && Time.unscaledTime-hullAt<.65f;}}
        internal void ReceiveHull(Helm.SeaFrame state)
        {
            remoteHull=state;hullAt=Time.unscaledTime;
            ApplyHull();
            FactionHQ hq;
            TrackingInfo track;
            if(state.Targetable && state.Observed && GameManager.GetLocalHQ(out hq) && hq &&
                hq.trackingDatabase.TryGetValue(Ship.persistentID,out track) && track!=null)
                track.UpdateInfo(state.Position);
        }
        void ApplyHull()
        {
            var m=remoteHull;
            if(m.MaskOnly) {Surfaced=m.Surface;return;}
            Depth=lastObservedDepth=m.Depth;Surfaced=m.Surface;HeadingDeg=m.Heading;
            State=Surfaced?DepthState.Surfaced:Depth<=Spec.PeriscopeDepth+2?DepthState.Periscope:Depth<60?DepthState.Shallow:DepthState.Deep;
            if(!Datum.origin || !Ship.rb) return;
            Vector3 at=m.Position.ToLocalPosition();
            var angles=Ship.transform.eulerAngles;angles.y=m.Heading;
            var rotation=Quaternion.Euler(angles);
            Ship.rb.position=at;Ship.rb.rotation=rotation;
            Ship.transform.SetPositionAndRotation(at,rotation);
        }
        private void LateUpdate()
        {
            if(FreshHull && Ship && !Ship.IsServer && !Ship.disabled) ApplyHull();
        }
        private void Observe(float dt)
        {
            if (Hull == null)
            {
                if (Spec == null) return;
                rb = Ship.rb;
                if (rb == null || Ship.parts == null || Ship.parts.Count == 0 || ++initTicks < 5) return;
                HullModel hull = HullModel.Build(Ship, Spec.MetacentricHeight);
                if (hull == null || (!hull.PartsInitialised() && initTicks < 150)) return;
                Hull = hull;
                SurfacedDraft = hull.SurfacedDraft;
                keelPointLocal = new Vector3(hull.SurfacedCentreLocal.x, hull.KeelLocalY, hull.SurfacedCentreLocal.z);
                WaterDepth = float.PositiveInfinity;
                SeabedLimit = float.PositiveInfinity;
                lastObservedDepth = Datum.LocalSeaY - Ship.transform.TransformPoint(keelPointLocal).y;
            }
            Transform tr = Ship.transform;
            Depth = Datum.LocalSeaY - tr.TransformPoint(keelPointLocal).y;
            SinkRate = Mathf.Lerp(SinkRate, (Depth - lastObservedDepth) / Mathf.Max(0.001f, dt), 0.1f);
            lastObservedDepth = Depth;
            PitchDeg = Mathf.Asin(Mathf.Clamp(tr.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            RollDeg = Mathf.Asin(Mathf.Clamp(tr.right.y, -1f, 1f)) * Mathf.Rad2Deg;
            HeadingDeg = Mathf.Repeat(Mathf.Atan2(tr.forward.x, tr.forward.z) * Mathf.Rad2Deg, 360f);
            SpeedKnots = Ship.speed / SubmarineSpecs.KnotsToMps;
            AwashFraction = Hull.SurfacedFraction < .999f ? Mathf.Clamp01((1f-Hull.SubmergedFraction())/(1f-Hull.SurfacedFraction)) : 0f;
            CavitationKnotsNow = Mathf.Max(2f,Spec.CavitationKnots+Margin+(Depth-Spec.PeriscopeDepth)/Mathf.Max(1f,Spec.CavitationMetresPerKnot));
            Cavitating = Mathf.Abs(SpeedKnots)>CavitationKnotsNow;
            bool atSurface = Depth < SurfacedDraft + 1.5f;
            Surfaced = atSurface;
            State = atSurface ? DepthState.Surfaced : Depth <= Spec.PeriscopeDepth + 2f ? DepthState.Periscope : Depth < 60f ? DepthState.Shallow : DepthState.Deep;
        }

        private float nextFleetRestore;
        private void FixedUpdate()
        {
            if (!Ship) return;
            if (Ship.IsServer && Undertow.Stores.FleetVessel.IsPrivate(Ship.NetworkUniqueName) &&
                !GetComponent<Undertow.Stores.FleetVessel>())
            {
                if (Time.unscaledTime<nextFleetRestore) return;
                if (!Undertow.Stores.FleetVessel.RestoreSaved(this))
                {
                    nextFleetRestore=Time.unscaledTime+1f;
                    return;
                }
            }
            if (Ship.disabled || Fortress && Fortress.Dead)
            {
                if(Fortress) { EmergencyBlow=false; BallastFraction=1; }
                SyncDonorDetectors(); return;
            }
            if(Fortress && Masts!=null)
                Masts.SetRoof(Fortress.EffectiveSailFrame,Fortress.Damage!=null && Fortress.Damage.Alive("sail"));
            if (!Ship.LocalSim)
            {
                Observe(Time.fixedDeltaTime);
                if(FreshHull) ApplyHull();
                if (Masts != null) Masts.Tick(Time.fixedDeltaTime, 0f);
                // a client's own HQ copy, HUD and locks drop the boat as it goes under too (Core 0.0.30)
                bool observedTargetable = StockTargetable;
                if (wasStockTargetable && !observedTargetable) StockTargeting.OnSubmerged(Ship);
                wasStockTargetable = observedTargetable;
                SyncDonorDetectors();
                return;
            }
            if (!Ready && !TryInit()) return;

            float dt = Time.fixedDeltaTime;
            if (Tubes != null) Tubes.Advance(dt, SilentRunning);
            if (HeavyTubes != null) HeavyTubes.Advance(dt, SilentRunning);
            if (PayloadBay != null) PayloadBay.Advance(dt);
            Transform tr = Ship.transform;
            Vector3 keel = tr.TransformPoint(keelPointLocal);
            Depth = Datum.LocalSeaY - keel.y;
            bool stockTargetable = StockTargetable;
            if (wasStockTargetable && !stockTargetable) StockTargeting.OnSubmerged(Ship);
            wasStockTargetable = stockTargetable;
            SinkRate = -rb.GetPointVelocity(keel).y;
            float pitch = Mathf.Asin(Mathf.Clamp(tr.forward.y, -1f, 1f));
            PitchDeg = pitch * Mathf.Rad2Deg;
            RollDeg = Mathf.Asin(Mathf.Clamp(tr.right.y, -1f, 1f)) * Mathf.Rad2Deg;
            HeadingDeg = Mathf.Repeat(Mathf.Atan2(tr.forward.x, tr.forward.z) * Mathf.Rad2Deg, 360f);
            float forward = Vector3.Dot(rb.linearVelocity, tr.forward);
            SpeedKnots = forward / SubmarineSpecs.KnotsToMps;
            AwashFraction = Hull.SurfacedFraction < 0.999f ? Mathf.Clamp01((1f - Hull.SubmergedFraction()) / (1f - Hull.SurfacedFraction)) : 0f;

            // ---- masts, energy, and who has the helm
            if (Depth > Spec.PeriscopeDepth + 5f || Fortress && (CrashDive || Fortress.DeepDive)) Masts.LowerAll();        // the watch houses the masts on the way down
            Masts.Tick(dt, SpeedKnots);
            bool onSurface = Depth < SurfacedDraft + 1.5f;
            State = onSurface ? DepthState.Surfaced : Depth <= Spec.PeriscopeDepth + 2f ? DepthState.Periscope : Depth < 60f ? DepthState.Shallow : DepthState.Deep;
            // AI and helm orders can change every tick. Hold only until the first broach.
            if (shockAscent)
            {
                if (onSurface) shockAscent = false;
                else BroachAfterShock();
            }
            SyncDonorDetectors();
            bool snorkelling = Masts.Exposed(MastKind.Snorkel, Depth) && Mathf.Abs(SpeedKnots) <= Spec.SnorkelMaxKnots;
            // ---- flooding, the HPA air bank and damage control (Core 0.0.26)
            float extraDrain = 0f;
            if (Flooding != null)
            {
                PollFloodParts();
                Flooding.Step(dt, Depth, SurfacedDraft, Spec.WorkingDepth, Spec.CrushDepth, EmergencyBlow, onSurface || snorkelling,
                              Hull.Neutral, Hull.Weight, Spec.LengthM);
                extraDrain = Flooding.ExtraBatteryDrainPctPerMin;
            }
            Power.Tick(dt, SpeedKnots, onSurface || snorkelling, extraDrain);

            // ---- running orders and noise (design 4.2)
            CavitationKnotsNow = Mathf.Max(2f, Spec.CavitationKnots + Margin + (Depth - Spec.PeriscopeDepth) / Mathf.Max(1f, Spec.CavitationMetresPerKnot));
            float speedCap = float.PositiveInfinity;
            if (SilentRunning) speedCap = Mathf.Min(speedCap, Spec.SilentMaxKnots);
            if (AvoidCavitation) speedCap = Mathf.Min(speedCap, CavitationKnotsNow - 0.3f);
            SpeedLimitKnots = speedCap;
            float way = Mathf.Abs(SpeedKnots);
            Cavitating = way > CavitationKnotsNow;
            float noise = (Fortress && Fortress.Loaded ? Fortress.Planes.Noise : 0) + Spec.SignatureRef + 20f * Mathf.Log10(Mathf.Max(way, Spec.NoiseFloorKnots) / 5f);
            if (Cavitating) noise += 8f;
            if (onSurface) noise += 22f;
            else if (Power.DieselRunning) noise += Spec.SnorkelNoise;
            if (Power.AipRunning) noise += 2f;
            // no blow roar once the HPA bank is empty
            bool blowing = EmergencyBlow && (Flooding == null || Flooding.BlowActive);
            if (blowing && !onSurface) noise += 25f;
            if (Flooding != null) noise += Flooding.PumpNoiseDb;
            if (Mathf.Abs(RudderOrder) > 0.6f || Mathf.Abs(SinkRate) > 2f) noise += 3f;
            if (SilentRunning && way <= Spec.SilentMaxKnots + 0.5f) noise -= 3f;
            Signature = noise;
            ShipInputs inputs = Ship.GetInputs();
            if (inputs != null)
            {
                if (ManualHelm || AiHelm)
                {
                    var gun=Fortress?Fortress.Rail:null;
                    bool aligning=gun!=null && gun.Driving;
                    inputs.throttle = Power.ThrottleFor(aligning?Telegraph.AheadOneThird:EngineOrder, SpeedLimitKnots);
                    // the game's ship steering is positive to port (measured: +1 for 15 s turned the boat 27 degrees left)
                    inputs.steering = -PlaneAuthority*Mathf.Clamp(aligning?gun.AutoRudder:RudderOrder, -1f, 1f);
                }
                else
                {
                    float most = Power.MaxThrottle(SpeedLimitKnots);
                    if (inputs.throttle > most) inputs.throttle = most;
                }
            }

            if (seabedTick-- <= 0)
            {
                seabedTick = Mathf.Max(1, Mathf.RoundToInt(0.5f / dt));
                SoundTheSeabed();
            }
            float deepest = MaxOrderDepth();
            bool wantSurface = EmergencyBlow || OrderedDepth <= SurfacedDraft + 0.5f || deepest <= SurfacedDraft + 0.5f;
            // Hold an already submerged boat at its present depth during stow.
            bool holding = Fortress && Fortress.BlockDive;
            if (holding && onSurface) wantSurface=true;
            float ordered = wantSurface ? SurfacedDraft : Mathf.Min(holding ? Depth : OrderedDepth, deepest);
            AwashFraction = Hull.SurfacedFraction < .999f ? Mathf.Clamp01((1f-Hull.SubmergedFraction())/(1f-Hull.SurfacedFraction)) : 0f;
            CavitationKnotsNow = Mathf.Max(2f,Spec.CavitationKnots+Margin+(Depth-Spec.PeriscopeDepth)/Mathf.Max(1f,Spec.CavitationMetresPerKnot));
            Cavitating = Mathf.Abs(SpeedKnots)>CavitationKnotsNow;
            Surfaced = wantSurface && onSurface;

            // ---- depth and pitch: the loops themselves are DepthKeeper's (the same arithmetic the offline checks fly)
            DepthInput law = new DepthInput
            {
                Dt = dt, Depth = Depth, SinkRate = SinkRate, Pitch = pitch,
                PitchRate = -Vector3.Dot(rb.angularVelocity, tr.right), Forward = forward,
                Ordered = ordered, WantSurface = wantSurface, Surfaced = Surfaced, EmergencyBlow = blowing,
                CrashDive = CrashDive, DepthLoop = DepthLoop, TooDeep = Depth > deepest + 2f, OrderedPitch = OrderedPitch,
                DiveRate = diveRates.Dive, CrashRate = diveRates.CrashDive, BlowRate = diveRates.EmergencyBlow,
                Mass = Hull.Mass, Neutral = Hull.Neutral, Weight = Hull.Weight, Gravity = Mathf.Abs(Physics.gravity.y),
                VerticalDrag = Hull.VerticalDragCoeff, NegativeBuoyancy = Spec.NegativeBuoyancy,
                PeriscopeDepth = Spec.PeriscopeDepth, MaxPitchDeg = Spec.MaxPitchDeg, Length = Spec.LengthM,
                Inertia = rb.inertiaTensor.x, Buoyancy = Surfaced ? 0f : Hull.CurrentBuoyancy(), Awash = AwashFraction
            };
            DepthOutput helm = keeper.Step(ref law);
            float ctlCmd = helm.ControlOrder;
            if (Surfaced) SurfaceDamping(rb.linearVelocity.y);
            BallastFraction = helm.BallastFraction;
            if (helm.Trim > 0f) rb.AddForceAtPosition(Vector3.down * helm.Trim, tr.TransformPoint(Hull.TrimPointLocal), ForceMode.Force);
            float atCentre = helm.Control + helm.Guard;
            if (atCentre != 0f) rb.AddForceAtPosition(Vector3.down * atCentre, rb.worldCenterOfMass, ForceMode.Force);

            // ---- wave-making resistance while (partly) on the surface
            if (waveDrag > 0f && AwashFraction > 0f)
                rb.AddForce(-tr.forward * (waveDrag * AwashFraction * forward * Mathf.Abs(forward)), ForceMode.Force);

            PitchTorqueFraction = helm.TorqueFraction;
            // Unity is left-handed: a positive torque about +right pushes the bow down
            rb.AddTorque(-tr.right * helm.Torque * PlaneAuthority, ForceMode.Force);

            // ---- the water in the boat: its weight, the HPA blow's lift and the trim moment of flooded ends
            if (Flooding != null)
            {
                if (Flooding.FloodWeightNewtons > 0f)
                    rb.AddForceAtPosition(Vector3.down * Flooding.FloodWeightNewtons, rb.worldCenterOfMass, ForceMode.Force);
                if (Flooding.EmergencyBlowLiftNewtons > 0f)
                    rb.AddForceAtPosition(Vector3.up * Flooding.EmergencyBlowLiftNewtons, rb.worldCenterOfMass, ForceMode.Force);
                // same sign convention as the depth keeper's torque above
                if (Mathf.Abs(Flooding.FloodTrimTorqueNm) > 0.01f)
                    rb.AddTorque(-tr.right * Flooding.FloodTrimTorqueNm, ForceMode.Force);
            }

            // Credit an uncommanded broach only while rising against an actual dive order
            // with failed depth control or a controller demanding downward force.
            // A flooding emergency that drives the boat up counts as forced in any case.
            float floatable=Hull.FloatableBuoyancy();
            bool floodEmerg=Flooding!=null && Flooding.FloodingEmergency;
            bool forced=ForcedSurface(EmergencyBlow,wantSurface || ordered<Spec.PeriscopeDepth,
                SinkRate,floatable<Hull.MaxBuoyancy || (Flooding!=null && Flooding.HullDamageFraction>0.01f),
                !DepthLoop || ctlCmd>0f || Foundering,floodEmerg);
            Assists.SurfaceStep(forced,floodEmerg);
            HullLimits(dt,floatable);
        }

        internal static bool ForcedSurface(bool emergencyBlow,bool surfaceOrder,float sinkRate,bool damaged,bool losingDepth)
        {
            return !emergencyBlow && !surfaceOrder && sinkRate<0f && damaged && losingDepth;
        }

        internal static bool ForcedSurface(bool emergencyBlow,bool surfaceOrder,float sinkRate,bool damaged,bool losingDepth,bool floodingEmergency)
        {
            if (floodingEmergency) return emergencyBlow || surfaceOrder || sinkRate<0f;
            return ForcedSurface(emergencyBlow,surfaceOrder,sinkRate,damaged,losingDepth);
        }

        /// <summary>
        /// A hull with the low vertical drag a submarine needs under water would bob on the surface for minutes (the game's
        /// only heave damping is that drag). On the surface the platform adds the damping waves would give.
        /// </summary>
        private void SurfaceDamping(float verticalSpeed)
        {
            rb.AddForce(Vector3.up * (-0.8f * Hull.Mass * verticalSpeed), ForceMode.Force);
        }

        /// <summary>
        /// When the boat is lost (10.1). Below the working depth the hull collects stress; at the crush depth, or when the
        /// stress is full, it is crushed. A boat that has lost or flooded more hull than its reserve buoyancy covers
        /// cannot come up again: the stock sunk rule is switched off for submarines, so the platform has to call it.
        /// (Seen on Heartland, 2026-12-01: one hull part shot away on the surface, and the boat went down by the head.)
        /// </summary>
        private void HullLimits(float dt,float floatable)
        {
            // a damaged hull is rated shallower (SubmarineFlooding.ComputeEffectiveWorkingDepth)
            float effWork = EffectiveWorkingDepth;
            if (Depth > effWork)
            {
                float span = Mathf.Max(1f, Spec.CrushDepth - effWork);
                HullStress += dt * ((Depth - effWork) / span) / 60f;   // a minute at the crush depth
            }
            bool capsized = Ship.transform.up.y < 0.5f;
            capsizedFor = capsized ? capsizedFor + dt : 0f;
            // flood water eats the reserve; the HPA blow can lend some back while its air lasts
            float floodWeight = Flooding != null ? Flooding.FloodWeightNewtons : 0f;
            float blowReserve = Flooding != null ? Flooding.EmergencyBlowReserveNewtons : 0f;
            Foundering = (floatable - floodWeight + blowReserve) < rb.mass * Mathf.Abs(Physics.gravity.y) || (Flooding != null && Flooding.Unrecoverable);
            founderingFor = Foundering ? founderingFor + dt : 0f;
            if (Depth > Spec.CrushDepth || HullStress >= 1f || capsizedFor > 10f || founderingFor > 20f)
            {
                UndertowPlugin.Log.LogInfo("Undertow: " + Ship.name + " lost (" + (capsizedFor > 10f ? "capsized" : founderingFor > 20f ? "foundered at " + Depth.ToString("0") + " m" :
                                           "hull crushed at " + Depth.ToString("0") + " m") + ")");
                Assists.Settle(founderingFor>20f || capsizedFor>10f);
                enabled = false;
                // the same two calls the stock sunk rule makes
                Ship.Networkdisabled = true;
                Ship.ReportKilled();
            }
        }
    }
}
