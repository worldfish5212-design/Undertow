using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Undertow.Ocean;
using Undertow.Platform;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Acoustics
{
    /// <summary>One unit of the game in the acoustic world: its noise, its sensors and, for a submarine, its own picture.</summary>
    public class AcousticCarrier
    {
        public Unit Unit;
        public SubmarinePlatform Boat;
        public AcousticSource Source;
        public readonly List<AcousticSensor> Sensors = new List<AcousticSensor>();
        /// <summary>A submarine's own picture: what its own sonars hold. Null for ships, whose sensors report to their side's.</summary>
        public TrackPicture Own;
        public int Side;
        internal float Reference;
        internal bool Blowing;
        internal double NextSend, NextMastScan;
        /// <summary>Core 0.0.31: when the next VLF broadcast is copied, and when the last one was (World.Now).</summary>
        internal double NextVlfReceive, LastVlfReceive = double.NegativeInfinity;
        internal int LinkId, EsmId, VlfLinkId;
        /// <summary>A submarine as the detectors that are not sonars meet it (6.2, 6.5); made when first needed.</summary>
        internal MagneticTarget Hull;
        internal MastTarget Mast;
        /// <summary>A submarine's fire control: the track its captain has selected in its own picture.</summary>
        public TrackDesignator Fire;
    }

    /// <summary>
    /// The game's side of the acoustic model (design 4, 5, 18.3): finds the ships and submarines of the running
    /// mission, keeps their sources and sensors in the acoustic world up to date, lets the world and the pictures run,
    /// and passes a submarine's tracks to its side when it can talk (5.6). Only for units this machine simulates, so
    /// it does nothing on a client.
    ///
    /// Who knows what: a ship's sensors report to its side's picture at once; a submarine's sensors report to the
    /// boat's own picture, and that reaches the side only while the communications mast is out of the water.
    /// </summary>
    public partial class AcousticDriver : MonoBehaviour, IRegionalSea, IGriddedSea
    {
        public static AcousticDriver Instance { get; private set; }

        /// <summary>Current mission sea state (fixed or selected by the game's weather).</summary>
        public static int SeaStateNow = 3;
        /// <summary>Depth of the layer, m; 0 = none (4.1: none / 40 / 80 / 120 / 160).</summary>
        public static float LayerDepthNow = 80f;
        /// <summary>Events of the acoustic world go to the BepInEx log.</summary>
        public static bool LogEvents;

        public AcousticWorld World { get; private set; }
        public readonly List<AcousticCarrier> Carriers = new List<AcousticCarrier>();
        /// <summary>The sides' shared pictures, in the order the sides were met.</summary>
        public readonly List<TrackPicture> SidePictures = new List<TrackPicture>();
        /// <summary>Seconds of the world's own work in the last second of game time, ms per frame on average (18.8).</summary>
        public float CostMs { get; private set; }

        private static ConfigEntry<bool> enabledSetting, logSetting;
        private static ConfigEntry<int> seaStateSetting;
        private static ConfigEntry<float> layerSetting;
        internal static ConfigEntry<KeyboardShortcut> OverlayKey;
        internal static ConfigEntry<float> OverlayRange;

        private readonly Dictionary<Unit, AcousticCarrier> byUnit = new Dictionary<Unit, AcousticCarrier>();
        private readonly List<FactionHQ> sides = new List<FactionHQ>();
        private bool bound;
        private float nextScan, pictureClock, costClock, acousticClock;
        private double costTicks;
        private int costFrames;
        private int nextLinkId = 1;
        /// <summary>Core 0.0.31: the coastal VLF stations and seabed array terminals of the mission.</summary>
        private ShoreFacilityDriver shore;
        private readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();

        /// <summary>Called once at load. The settings are bound on the first frame, when the plugin's own are ready.</summary>
        internal static void Install()
        {
            GameObject go = new GameObject("Undertow.Acoustics");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            Instance = go.AddComponent<AcousticDriver>();
            go.AddComponent<AcousticOverlay>();
            go.AddComponent<Undertow.Display.TacticalMapOverlay>();
            Undertow.Display.TacticalMapSonarLayer.Install(go);
            Undertow.Display.AswStation.Install(go);
            go.AddComponent<Undertow.Display.SonarHudMarkers>();
            RackGuard.Install();
        }

        private void Bind()
        {
            bound = true;
            try
            {
                BepInEx.PluginInfo info;
                if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(UndertowPlugin.Id, out info) || info.Instance == null) return;
                ConfigFile c = info.Instance.Config;
                const string S = "Acoustics";
                enabledSetting = c.Bind(S, "Enabled", true, "Run the acoustic model and the track pictures (host only).");
                seaStateSetting = c.Bind(S, "SeaState", 3, new ConfigDescription("Fallback sea state 0 to 6 when mission weather is unavailable.",
                    new AcceptableValueRange<int>(0, 6)));
                layerSetting = c.Bind(S, "LayerDepthMetres", 80f, new ConfigDescription("Fallback thermal layer depth when the mission supplies no override. " +
                    "A sensor and a target on different sides of it hear each other at a third of the distance.", new AcceptableValueRange<float>(0f, 400f)));
                logSetting = c.Bind("Debug", "AcousticEvents", false, "Write contacts gained and lost, pings heard and tracks dropped to the BepInEx log.");
                OverlayKey = c.Bind("Debug", "AcousticOverlayKey", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftAlt),
                    "Shows the debug plot of the acoustic model: where everything really is, who holds whom, and the tracks (host only).");
                OverlayRange = c.Bind("Debug", "AcousticOverlayKm", 25f, new ConfigDescription("Half width of the debug plot, km.", new AcceptableValueRange<float>(2f, 200f)));
                SeaStateNow = seaStateSetting.Value;
                LayerDepthNow = layerSetting.Value;
                LogEvents = logSetting.Value;
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: the acoustic settings could not be read, the defaults are used: " + ex.Message);
            }
        }

        // ---------------------------------------------------------------- the sea (ISea)

        BathymetryGrid IGriddedSea.Grid { get { return WaterColumn.Grid; } }

        public float WaterDepth(double x, double z)
        {
            return WaterColumn.DepthAt((float)x, (float)z);
        }

        public int SeaState
        {
            get { return SeaStateNow; }
        }

        public float LayerDepth
        {
            get { return LayerDepthNow; }
        }

        public int SeaStateAt(double x, double z)
        {
            return MissionWater.SeaAt(MissionManager.CurrentMission,x,z,seaStateSetting == null ? 3 : seaStateSetting.Value,
                GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Multiplayer);
        }

        public float LayerDepthAt(double x, double z)
        {
            return MissionWater.LayerAt(MissionManager.CurrentMission,x,z,layerSetting == null ? 80f : layerSetting.Value);
        }

        // ---------------------------------------------------------------- questions

        public AcousticCarrier CarrierOf(Unit unit)
        {
            AcousticCarrier c;
            return unit != null && byUnit.TryGetValue(unit, out c) ? c : null;
        }

        /// <summary>The shared picture of a side; null while it has nothing in the water.</summary>
        public TrackPicture PictureOf(FactionHQ hq)
        {
            int i = hq != null ? sides.IndexOf(hq) : -1;
            return i >= 0 ? SidePictures[i] : null;
        }

        /// <summary>
        /// Core 0.0.32: the best live track of a side's sonar picture on a hostile submarine that is good enough to stand
        /// on the 3D HUD (<see cref="Undertow.Display.SonarHudMarkers.QualifiesForHudMarker"/>: a range / area / cross /
        /// fix / motion / link estimate within 4.5 km, never a bare bearing wedge). Prefers a held track over a coasting
        /// one, then the better solution. False for anything else - a ship, a friend, a sunk boat, no picture.
        /// </summary>
        public bool TryGetSonarFixForUnit(FactionHQ hq, Unit unit, out Track bestTrack)
        {
            bestTrack = null;
            TrackPicture picture = PictureOf(hq);
            AcousticCarrier carrier = CarrierOf(unit);
            if (picture == null || carrier == null || carrier.Boat == null || carrier.Source == null || unit == null || unit.disabled ||
                unit.NetworkHQ == hq) return false;
            int truth = carrier.Source.Id;
            List<Track> tracks = picture.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                Track t = tracks[i];
                if (t == null || t.TruthId != truth || !Undertow.Display.SonarHudMarkers.QualifiesForHudMarker(t)) continue;
                if (bestTrack == null || (bestTrack.Coasting && !t.Coasting) ||
                    (bestTrack.Coasting == t.Coasting && t.SolutionPct > bestTrack.SolutionPct)) bestTrack = t;
            }
            return bestTrack != null;
        }

        /// <summary>Core 0.0.32: the live hostile submarine a sonar track is of (by the truth it was heard from), or null.</summary>
        public Unit ResolveSubmarineForTrack(FactionHQ observerHq, Track track)
        {
            if (track == null || track.TruthId <= 0) return null;
            for (int i = 0; i < Carriers.Count; i++)
            {
                AcousticCarrier c = Carriers[i];
                if (c.Boat != null && c.Source != null && c.Source.Id == track.TruthId && c.Unit && !c.Unit.disabled && c.Unit.NetworkHQ != observerHq)
                    return c.Unit;
            }
            return null;
        }

        internal static ContactReport DatumReport(float x,float z,double now,int serial)
        {
            return new ContactReport {Kind=ReportKind.AreaCue,SensorTag="DATUM",Time=now,
                SensorId=0,ContactSerial=serial,X=x,Z=z,AlongSigma=400,AcrossSigma=400};
        }

        internal void AddDatum(FactionHQ hq,float x,float z)
        {
            if (World==null || !hq) return;
            int side=SideIndex(hq);
            var report=DatumReport(x,z,World.Now,World.NewSerial());
            World.Submit(report,SidePictures[side]);
            foreach (var boat in Carriers)
                if (boat.Side==side && boat.Own!=null &&
                    Display.SubmarineMapFog.ShouldReceiveFactionDatum(boat.Boat != null,
                        Display.SubmarineMapFog.AllowsLiveFactionIntel(boat.Boat)))
                    World.Submit(report,boat.Own);
        }

        public FactionHQ SideOf(int index)
        {
            return index >= 0 && index < sides.Count ? sides[index] : null;
        }

        /// <summary>The headquarters of a side number, or null (docs/SPEC.md 8.4: the side a detection is pushed to).</summary>
        public FactionHQ HqForSide(int side)
        {
            FactionHQ hq = SideOf(side);
            return hq ? hq : null;
        }

        /// <summary>The number of a side that is already in the water or in the air; -1 for one that is not (nothing is made).</summary>
        public int SideNumber(FactionHQ hq)
        {
            return hq != null ? sides.IndexOf(hq) : -1;
        }

        /// <summary>The number of a side, made on the spot when it is new (a launch or a radar can be a side's first sign).</summary>
        internal int SideFor(FactionHQ hq)
        {
            return World != null ? SideIndex(hq) : -1;
        }

        // ---------------------------------------------------------------- running

        private static bool InMission()
        {
            GameState gs = GameManager.gameState;
            return (gs == GameState.SinglePlayer || gs == GameState.Multiplayer) && Datum.origin != null && UnitRegistry.allUnits != null;
        }

        private void Update()
        {
            if (!bound) Bind();
            var mission = MissionManager.CurrentMission;
            var mode = GameManager.gameState;
            bool liveWeather = mode == GameState.SinglePlayer || mode == GameState.Multiplayer;
            SeaStateNow = MissionWater.SeaFor(mission, seaStateSetting == null ? 3 : seaStateSetting.Value, liveWeather);
            LayerDepthNow = MissionWater.LayerFor(mission, layerSetting == null ? 80f : layerSetting.Value);
            bool run = false;
            try
            {
                run = (enabledSetting == null || enabledSetting.Value) && InMission();
            }
            catch (Exception)
            {
            }
            if (!run)
            {
                if (World != null) Shut();
                return;
            }
            try
            {
                if (World == null) Open();
                watch.Reset();
                watch.Start();
                if (Time.time >= nextScan)
                {
                    nextScan = Time.time + 2f;
                    Scan();
                }
                if (shore != null) shore.Tick(this);
                acousticClock+=Time.deltaTime;
                if(acousticClock>=.1f)
                {
                    float dt=acousticClock;acousticClock=0;
                    for (int i = 0; i < Carriers.Count; i++) Feed(Carriers[i]);
                    for (int i=0; i<Carriers.Count; i++) ScanMasts(Carriers[i]);
                    StepAir(dt);
                    World.Step(dt);
                    Stores.OrdnanceTracker.Tick(this, dt);
                    AdvancePictures(dt);
                }
                else if(!Content.SonobuoyVisual.Remote) Content.SonobuoyVisual.Tick(World.Now+acousticClock);
                watch.Stop();
                costTicks += watch.Elapsed.TotalMilliseconds;
                costFrames++;
                costClock += Time.unscaledDeltaTime;
                if (costClock >= 1f)
                {
                    CostMs = (float)(costTicks / Math.Max(1, costFrames));
                    costTicks = 0.0;
                    costFrames = 0;
                    costClock = 0f;
                }
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogError("Undertow: the acoustic model stopped for 10 s: " + ex);
                nextScan = Time.time + 10f;
                enabled = false;
                Invoke("Resume", 10f);
            }
        }

        internal void AdvancePictures(float dt)
        {
            pictureClock+=dt;
            bool full=pictureClock>=1;
            foreach(var p in SidePictures)
                if(full) p.Tick(World.Now,pictureClock);
                else p.PruneExpendables(World.Now);
            foreach(var c in Carriers)
            {
                if(c.Own==null) continue;
                if(!full) {c.Own.PruneExpendables(World.Now);continue;}
                c.Own.Tick(World.Now,pictureClock);
                Talk(c);
            }
            if(full) pictureClock=0;
        }

        private void Resume()
        {
            enabled = true;
        }

        private void CreditObservation(ContactReport r)
        {
            if (r.TruthId<=0 || r.Kind==ReportKind.Lost || r.Kind==ReportKind.AreaCue || r.Kind==ReportKind.Link) return;
            var target=Carriers.Find(c=>c.Boat && c.Source.Id==r.TruthId);
            if (target==null || !target.Unit.IsServer || target.Unit.disabled) return;
            var sensor=World.Sensors.Find(s=>s.Id==r.SensorId);
            Unit observer=sensor!=null ? sensor.Owner as Unit : null;
            var kit=sensor!=null ? sensor.Owner as AirKit : null;
            var buoy=sensor!=null ? sensor.Owner as Buoy : null;
            if (buoy!=null) kit=Kits.Find(k=>k.Id==buoy.OwnerId);
            if (sensor==null)
            {
                kit=Kits.Find(k=>(k.Mad!=null && k.Mad.Id==r.SensorId) || (k.Radar!=null && k.Radar.Id==r.SensorId));
                var mast=Carriers.Find(c=>c.Boat && (c.Source.Id==r.SensorId || c.LinkId==r.SensorId || c.EsmId==r.SensorId));
                if (mast!=null) observer=mast.Unit;
            }
            if (kit!=null) observer=kit.Owner as Unit;
            if (observer && observer.NetworkHQ!=target.Unit.NetworkHQ)
                target.Boat.Assists.Discover(Stores.SubmarineAssists.Operator(observer));
        }

        private void Open()
        {
            Content.UnitFactory.ReportContent();
            World = new AcousticWorld(Environment.TickCount);
            World.Sea = this;
            World.Reported+=CreditObservation;
            World.CountermeasureRemoved=RetireCountermeasure;
            World.PingEmitted = delegate(AcousticSensor sensor)
            {
                var ship = sensor.Owner as Ship;
                SensorKind kind = sensor.Spec.Kind;
                if (ship && kind == SensorKind.BowArray)
                    Content.BoatPingSound.Emit(ship.GetComponent<SubmarinePlatform>(),sensor.EchoRadialKnots);
                // Core 0.0.30: an ASW escort's hull sonar / VDS (UT_Fathom, UT_DynamoS) is heard at its bow
                else if (ship && (kind == SensorKind.HullSonar || kind == SensorKind.Vds))
                    Content.BoatPingSound.EmitShip(ship,WaterDepth(sensor.X,sensor.Z),sensor.EchoRadialKnots);
                var kit=sensor.Owner as AirKit;
                if (kit!=null && kind==SensorKind.DippingSonar)
                {
                    // the transducer where the cable has it, in the pilot's head when he flies that helicopter
                    var aircraft=kit.Owner as Aircraft;
                    Vector3 transducer=GlobalPositionExtensions.ToLocalPosition(new GlobalPosition((float)sensor.X,-sensor.Depth,(float)sensor.Z));
                    if (aircraft) Content.BoatPingSound.EmitDip(aircraft,transducer,WaterDepth(sensor.X,sensor.Z),sensor.EchoRadialKnots);
                    if (kit.DipRig) kit.DipRig.CountPing();
                }
            };
            if (LogEvents) World.Log = delegate(string s) { UndertowPlugin.Log.LogInfo("Undertow acoustics: " + s); };
            nextScan = 0f;
            shore = new ShoreFacilityDriver();
            OpenAir();
            UndertowPlugin.Log.LogInfo("Undertow: acoustic model running (sea state " + SeaStateNow + ", layer " +
                                       (LayerDepthNow > 0f ? LayerDepthNow.ToString("0") + " m" : "none") + ")");
        }

        private void Shut()
        {
            foreach (var c in Carriers)
                if (c.Boat && c.Boat.TowArray != null) c.Boat.TowArray.Reset();
            acousticClock=0;
            Display.MapSnapshot.Shared.Reset();
            Stores.OrdnanceTracker.Reset();
            if (shore != null) shore.Reset(this);
            shore = null;
            World = null;
            Carriers.Clear();
            byUnit.Clear();
            sides.Clear();
            SidePictures.Clear();
            ShutAir();
        }

        private int SideIndex(FactionHQ hq)
        {
            if (hq == null) return -1;
            int i = sides.IndexOf(hq);
            if (i >= 0) return i;
            sides.Add(hq);
            string name = hq.faction != null ? hq.faction.name : "side " + sides.Count;
            TrackPicture p = new TrackPicture(name, sides.Count - 1);
            p.Prefix = "T";
            if (LogEvents) p.Log = delegate(string s) { UndertowPlugin.Log.LogInfo("Undertow tracks: " + s); };
            SidePictures.Add(p);
            return sides.Count - 1;
        }

        // Ship_OnCriticalPartDamage sets Networkdisabled at the game's critical-part threshold.
        public static bool IsShipDeadOrDisabled(Ship ship)
        {
            return ship == null || ship.disabled || ship.Networkdisabled;
        }

        // Provenance can veto an engagement. Never return a unit or position to the AI.
        public static bool IsTrackTargetAlive(Track t)
        {
            if (t == null || t.Empty || t.Dropped) return false;
            if (t.TruthSourceId <= 0) return true;
            AcousticDriver driver = Instance;
            if (ReferenceEquals(driver, null) || driver.World == null) return false;
            foreach (AcousticCarrier c in driver.Carriers)
            {
                if (c.Source == null || c.Source.Id != t.TruthSourceId) continue;
                return c.Source.Alive && !IsShipDeadOrDisabled(c.Unit as Ship) &&
                    driver.World.Sources.Contains(c.Source) && UnitRegistry.allUnits.Contains(c.Unit);
            }
            return false;
        }

        /// <summary>Every two seconds, register new ships and retire lost ones.</summary>
        internal void SnapshotContacts(TrackPicture picture,List<Track> output)
        {
            output.Clear();
            if(picture==null) return;
            double now=World==null?0:World.Now;
            foreach(var t in picture.Tracks)
            {
                if(!Display.TacticalMapSonarLayer.ShouldDrawTrackOnMap(t) || t.Iff==TrackIff.Friendly || t.Expired(now)) continue;
                string name=String.IsNullOrEmpty(t.IdentifiedName)?
                    (Display.TacticalMapSonarLayer.IsSubmarineTrack(t)?"SUB":TrackDesignator.ClassCode(t)):Content.UndertowCampaignMissions.TrackName(t);
                int pct=t.Coasting?-1:(int)Math.Round(t.SolutionPct);
                if(t.MapText==null || t.MapName!=name || t.MapPercent!=pct)
                {
                    t.MapText=Display.TacticalMapSonarLayer.FormatMapTrackLabel(t);
                    t.MapName=name;t.MapPercent=pct;
                }
                t.MapX=t.X;t.MapZ=t.Z;
                output.Add(t);
            }
        }

        internal void RetireCountermeasure(int source)
        {
            foreach(var p in SidePictures) p.DropByTruthSource(source);
            foreach(var c in Carriers) if(c.Own!=null) c.Own.DropByTruthSource(source);
        }

        private void Scan()
        {
            List<Unit> all = UnitRegistry.allUnits;
            for (int i = 0; i < all.Count; i++)
            {
                Ship ship = all[i] as Ship;
                if (IsShipDeadOrDisabled(ship) || byUnit.ContainsKey(ship)) continue;
                if (!ship.IsServer) continue;                    // somebody else's machine does the listening
                if (ship.NetworkHQ == null) continue;            // not on a side yet
                Add(ship);
            }
            for (int i = Carriers.Count - 1; i >= 0; i--)
            {
                AcousticCarrier c = Carriers[i];
                if (!IsShipDeadOrDisabled(c.Unit as Ship) && all.Contains(c.Unit)) continue;
                // sunk, or gone with its scene: out of the water, and its contacts on every sensor end
                foreach (TrackPicture picture in SidePictures) picture.DropByTruthSource(c.Source.Id);
                foreach (AcousticCarrier listener in Carriers)
                    if (listener.Own != null) listener.Own.DropByTruthSource(c.Source.Id);
                World.Remove(c.Source);
                for (int k = 0; k < c.Sensors.Count; k++) World.Remove(c.Sensors[k]);
                if (!ReferenceEquals(c.Unit, null)) byUnit.Remove(c.Unit);
                Carriers.RemoveAt(i);
            }
            ScanAir(all);
        }

        private void Add(Ship ship)
        {
            AcousticCarrier c = new AcousticCarrier();
            c.Unit = ship;
            c.Side = SideIndex(ship.NetworkHQ);
            c.Boat = SubmarineRegistry.PlatformOf(ship);
            c.LinkId = -(nextLinkId++);
            c.EsmId = -(nextLinkId++);
            c.VlfLinkId = -(nextLinkId++);
            string name = ship.name;
            TrackPicture side = c.Side >= 0 ? SidePictures[c.Side] : null;
            List<SensorSpec> fit;
            if (c.Boat != null && c.Boat.Spec != null)
            {
                SubmarineSpec spec = c.Boat.Spec;
                c.Source = World.AddSource(spec.Key.Substring(3), spec.Nuclear ? SourceKind.NuclearSubmarine : SourceKind.ConventionalSubmarine, c.Side);
                c.Source.TargetSize = SensorCatalogue.TargetSize(spec);
                c.Own = new TrackPicture(name, c.Side);
                c.Own.Prefix = "C";
                c.Own.KeepBearings = true;                       // the sonar room's bearing-time display (14.9)
                c.Fire = new TrackDesignator();
                c.Fire.Picture = c.Own;
                c.Fire.Weapon = SearchKind.HeavyTorpedo;
                fit = SensorCatalogue.ForSubmarine(spec);
            }
            else
            {
                string className = ship.definition != null ? ship.definition.unitName : name;
                float tonnes = ship.rb != null ? ship.rb.mass / 1000f : 0f;
                c.Source = World.AddSource(className, SourceKind.SurfaceShip, c.Side);
                c.Source.TargetSize = ShipNoise.TargetSize(className,tonnes);
                c.Reference = ShipNoise.Reference(className, tonnes);
                // the ASW escorts carry their own suites (hull sonar, towed array, VDS); everybody else the basic kit or nothing
                Content.SurfaceEscort escort = ship.GetComponent<Content.SurfaceEscort>();
                if (escort != null && !string.IsNullOrEmpty(escort.UnitKey) && (escort.UnitKey == "UT_Fathom" || escort.UnitKey == "UT_DynamoS"))
                    fit = SensorCatalogue.ForSurfaceEscort(escort.UnitKey);
                else
                    fit = ShipNoise.CarriesBasicKit(className, tonnes) ? SensorCatalogue.BasicKit() : new List<SensorSpec>();
            }
            c.Source.Owner = ship;
            for (int i = 0; i < fit.Count; i++)
            {
                AcousticSensor s = World.AddSensor(fit[i], name + " " + fit[i].Name, c.Side, c.Source, c.Own != null ? c.Own : side);
                s.Owner = ship;
                if (c.Boat && fit[i].Kind == SensorKind.SubTowedArray) c.Boat.FitTowArray();
                c.Sensors.Add(s);
            }
            Carriers.Add(c);
            byUnit[ship] = c;
            Feed(c);
            if (LogEvents)
                UndertowPlugin.Log.LogInfo("Undertow acoustics: " + name + " joins the water: " + c.Source.Kind + ", " + fit.Count + " sensors" +
                                           (c.Boat == null ? ", AS " + c.Reference.ToString("0") + " at 15 kn" : ""));
        }

        /// <summary>Where a unit is and how loud, now.</summary>
        private void Feed(AcousticCarrier c)
        {
            Unit u = c.Unit;
            AcousticSource src = c.Source;
            if (IsShipDeadOrDisabled(u as Ship))
            {
                src.Alive = false;
                for (int i = 0; i < c.Sensors.Count; i++) c.Sensors[i].Working = false;
                return;
            }
            Transform tr = u.transform;
            GlobalPosition gp = GlobalPositionExtensions.ToGlobalPosition(tr.position);
            src.X = gp.x;
            src.Z = gp.z;
            float heading, knots, depth;
            bool working = true;
            if (c.Boat != null)
            {
                SubmarinePlatform p = c.Boat;
                working = p.Ready;
                heading = p.HeadingDeg;
                knots = Mathf.Abs(p.SpeedKnots);
                // the middle of the hull: between keel and deck
                depth = p.HasDepth ? Mathf.Max(0f, (p.Depth + Mathf.Max(0f, p.HullTopDepth)) / 2f) : 0f;
                src.Screen=p.Fortress?p.Fortress.Screen:null;
                src.Level = p.Ready ? p.Signature : 0f;
                bool blowing = p.Ready && p.EmergencyBlow && !p.Surfaced;
                if (blowing && !c.Blowing) World.Emit(src, 0f, 6f, false, "emergency blow");
                c.Blowing = blowing;
            }
            else
            {
                Vector3 f = tr.forward;
                heading = Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f);
                knots = Mathf.Abs(u.speed) / AcousticModel.KnotsToMps;
                depth = 4f;
                src.Level = ShipNoise.Level(c.Reference, knots);
            }
            src.Alive = true;
            src.HeadingDeg = heading;
            src.SpeedKnots = knots;
            src.Depth = depth;
            float water = c.Sensors.Count > 0 ? WaterColumn.DepthAt((float)src.X, (float)src.Z) : float.PositiveInfinity;
            for (int i = 0; i < c.Sensors.Count; i++)
            {
                AcousticSensor s = c.Sensors[i];
                s.X = src.X;
                s.Z = src.Z;
                s.HeadingDeg = heading;
                s.SpeedKnots = knots;
                float hang = float.IsNaN(s.Spec.FixedDepth) ? depth + s.Spec.DepthBelow : s.Spec.FixedDepth;
                // what hangs below its carrier stays 15 m clear of the bottom (4.3)
                if (hang > depth) hang = Mathf.Max(depth, Mathf.Min(hang, water - 15f));
                s.Depth = hang;
                if(c.Boat && c.Boat.Fortress && c.Boat.Fortress.Loaded && s.Spec.Kind==SensorKind.BowArray)
                {
                    var bow=c.Boat.Fortress.Rig["HP_Sonar_Bow"].position.ToGlobalPosition();
                    s.X=bow.x;s.Z=bow.z;s.Depth=Math.Max(0,Datum.SeaLevel.y-bow.y);
                }
                s.Working = working && (!c.Boat || !c.Boat.Fortress || c.Boat.Fortress.Damage==null ||
                    (s.Spec.Kind!=SensorKind.BowArray || c.Boat.Fortress.Damage.Alive("bow")) &&
                    (s.Spec.Kind!=SensorKind.SubTowedArray || c.Boat.Fortress.Damage.Alive("tow_array"))) &&
                    (s.Spec.Kind != SensorKind.SubTowedArray ||
                    (c.Boat && c.Boat.TowArray != null && c.Boat.TowArray.Listening));
            }
        }

        static readonly Func<Vector3,Vector3,int,QueryTriggerInteraction,bool> MastLinecast = Physics.Linecast;

        internal static bool CanReportMastFix(bool radarFix, bool sub, Vector3 ship, float seaY, Vector3 target,
            Func<Vector3,Vector3,int,QueryTriggerInteraction,bool> linecast)
        {
            // At periscope depth the donor radar can be underwater even with the mast exposed.
            return radarFix && !sub && !linecast(new Vector3(ship.x,seaY+3f,ship.z),
                target+Vector3.up*5f,1 << 6,QueryTriggerInteraction.Ignore);
        }

        private void ScanMasts(AcousticCarrier c)
        {
            var boat = c.Boat;
            if (!boat || !boat.Ready || !boat.Ship || boat.Ship.disabled || boat.Masts == null ||
                c.Own == null || World.Now < c.NextMastScan) return;
            c.NextMastScan = World.Now + 2;
            bool radar = boat.DetectorExposed(true);
            bool scope = boat.Masts.Exposed(MastKind.Periscope,boat.Depth);
            bool esm = boat.Masts.Exposed(MastKind.Esm,boat.Depth);
            if(radar && Boss.K99BDamageSystem.RadarNoise(c.Unit)) radar=false;
            if (!radar && !scope && !esm) return;
            float sea = SearchRadar.SeaFactor(SeaStateAt(c.Source.X,c.Source.Z));
            foreach (var target in Carriers)
            {
                if (target == c || !target.Source.Alive || target.Side == c.Side) continue;
                bool sub = target.Boat;
                if (sub && (!target.Boat.Ready || target.Boat.Masts == null)) continue;
                bool exposed = !sub || target.Boat.Surfaced || target.Boat.Masts.AnyExposed(target.Boat.Depth);
                if (!exposed) continue;
                var source = target.Source;
                double dx = source.X-c.Source.X, dz = source.Z-c.Source.Z;
                double range = Math.Sqrt(dx*dx+dz*dz);
                bool radarFix=radar && (boat.Fortress?boat.Fortress.Damage.Reach:MastReach(source.Kind,true,sea))>=range;
                if (radarFix || scope && MastReach(source.Kind,false,sea)>=range)
                {
                    MastFix(c,source.Id,source.Name,source.Side,source.X,source.Z,source.Kind,radarFix);
                    if (boat.Ship.IsServer && boat.Ship.NetworkHQ && target.Unit && !target.Unit.disabled &&
                        CanReportMastFix(radarFix,sub,boat.Ship.transform.position,Datum.LocalSeaY,
                            target.Unit.transform.position,MastLinecast))
                        boat.Ship.NetworkHQ.RpcUpdateTrackingInfo(target.Unit.persistentID);
                }
                else if (esm && sub && target.Boat.Masts.Exposed(MastKind.Radar,target.Boat.Depth) && range <= 40000*sea)
                    World.Submit(new ContactReport { Kind=ReportKind.Bearing, SensorTag="ESM", Time=World.Now,
                        SensorId=c.EsmId, ContactSerial=source.Id, Fingerprint=source.Print, TruthId=source.Id,
                        SensorX=c.Source.X, SensorZ=c.Source.Z, BearingDeg=AcousticModel.Bearing(c.Source.X,c.Source.Z,source.X,source.Z),
                        MaxRange=40000*sea, SigmaDeg=3f },c.Own);
            }
            if (!radar) return;
            foreach (var unit in UnitRegistry.allUnits)
            {
                var air = unit as Aircraft;
                if (!air || air.disabled || air.IsLanded() || !air.NetworkHQ || air.NetworkHQ == c.Unit.NetworkHQ) continue;
                var pos = air.GlobalPosition();
                double dx=pos.x-c.Source.X, dz=pos.z-c.Source.Z;
                float reach=boat.Fortress?boat.Fortress.Damage.Reach:MastReach(SourceKind.Aircraft,true,sea);
                if (boat.Fortress ? (air.transform.position-boat.transform.position).sqrMagnitude>reach*reach : pos.y-Datum.SeaLevel.y > 1000f || dx*dx+dz*dz > reach*reach) continue;
                MastFix(c,-Math.Abs(air.GetInstanceID()),air.definition ? air.definition.unitName : air.name,
                    SideIndex(air.NetworkHQ),pos.x,pos.z,SourceKind.Aircraft,true);
            }
        }

        internal static float MastReach(SourceKind kind,bool radar,float seaFactor)
        {
            if (kind==SourceKind.Aircraft) return radar ? 18000f*seaFactor : 0f;
            return (radar && kind==SourceKind.SurfaceShip ? 28000f : 12000f)*seaFactor;
        }

        private void MastFix(AcousticCarrier c,int id,string name,int side,double x,double z,SourceKind kind,bool radar)
        {
            var report = MastReport(c.Source,c.LinkId,id,name,side,x,z,kind,radar,World.Now,airRandom.NextDouble()*2-1);
            World.Submit(report,c.Own);
        }

        public static ContactReport MastReport(AcousticSource receiver,int sensorId,int id,string name,int side,
            double x,double z,SourceKind kind,bool radar,double time,double sample)
        {
            float tolerance = radar ? 50f : 80f;
            double dx=x-receiver.X, dz=z-receiver.Z, distance=Math.Sqrt(dx*dx+dz*dz);
            double error=Math.Max(-distance,tolerance*Math.Max(-1.0,Math.Min(1.0,sample)));
            return new ContactReport { Kind=ReportKind.Visual, SensorTag=radar ? "RADAR" : "SCOPE",
                SensorKind=radar ? SensorKind.Radar : SensorKind.Optical, Time=time, SensorId=sensorId,
                ContactSerial=id, TruthId=id, Fingerprint=id, Heard=kind, SensorX=receiver.X, SensorZ=receiver.Z,
                X=x+dx*error/Math.Max(1.0,distance), Z=z+dz*error/Math.Max(1.0,distance),
                RangeM=(float)(distance+error), AxisDeg=AcousticModel.Bearing(receiver.X,receiver.Z,x,z),
                AlongSigma=tolerance/2, AcrossSigma=tolerance/2, SolutionPct=radar ? 95f : 92f,
                IdentifiedName=name, Iff=side<0 ? TrackIff.Neutral : side==receiver.Side ? TrackIff.Friendly : TrackIff.Hostile };
        }

        /// <summary>
        /// The boat and its side (5.6). With the communications mast up it tells its side what it holds (unchanged). Core
        /// 0.0.31: submerged, it may still copy its side's VLF broadcast - one way only: fresh hostile / unknown tracks of the
        /// side picture into the boat's own, every 15 s (30 s from a hurt station), never anything back to the side.
        /// </summary>
        private void Talk(AcousticCarrier c)
        {
            SubmarinePlatform p = c.Boat;
            if (p == null || !p.Ready || p.Masts == null || c.Side < 0) return;
            if (!p.Masts.Exposed(MastKind.Comms, p.Depth))
            {
                float interval;
                bool towed = p.TowArray != null && p.TowArray.State == TowArrayState.Deployed;
                p.VlfState = ShoreFacilityDriver.EvaluateBoatVlf(c.Side, c.Source.X, c.Source.Z, p.Depth, towed, out interval);
                if (!ShoreFacilityLogic.VlfReceivesDownlink(p.VlfState) || World.Now < c.NextVlfReceive) return;
                double heardSince = c.LastVlfReceive;
                c.NextVlfReceive = World.Now + interval;
                c.LastVlfReceive = World.Now;
                // receive only: the side picture is read, the boat's own picture is written
                int copied = ShoreFacilityLogic.VlfDownlink(SidePictures[c.Side], c.Own, c.VlfLinkId, heardSince, World.Now);
                double receivedNetTime = Helm.HelmNetwork.NetTime(p.Ship.World);
                p.RecordVlfReceive(Time.time, Display.SubmarineMapFog.Capture(p.Ship), receivedNetTime);
                if (copied > 0 && LogEvents) UndertowPlugin.Log.LogInfo("Undertow tracks: " + c.Unit.name + " copies " + copied + " tracks off the VLF broadcast");
                return;
            }
            p.VlfState = VlfLinkState.None;
            if (World.Now < c.NextSend) return;
            double since = c.NextSend - 5.0;
            c.NextSend = World.Now + 5.0;
            TrackPicture side = SidePictures[c.Side];
            int sent = 0;
            for (int i = 0; i < c.Own.Tracks.Count; i++)
            {
                Track t = c.Own.Tracks[i];
                if (t.Updated < since) continue;
                side.Import(t, c.LinkId, World.Now);
                sent++;
            }
            if (sent > 0 && LogEvents) UndertowPlugin.Log.LogInfo("Undertow tracks: " + c.Unit.name + " reports " + sent + " tracks to " + side.Name);
        }
    }
}
