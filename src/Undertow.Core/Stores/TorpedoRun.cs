using System;
using Undertow.Acoustics;
using Undertow.Content;
using Undertow.Helm;
using Undertow.Platform;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>
    /// One weapon from its opening to its end (docs/SPEC.md 6.3). It is flown by <see cref="OrdnanceMotion"/> at the
    /// model's real speeds and turn rates towards the position recorded at submission (kept up to date from the
    /// launching boat's track, then from its own seeker), is heard and seen through <see cref="OrdnanceTracker"/>,
    /// and scores once where it ends.
    /// </summary>
    public sealed partial class TorpedoRun : MonoBehaviour
    {
        // Lethal radius around where the weapon ends.
        private const float MarkerRadius = 80f;
        /// <summary>A launch cell's hatch takes this long to clear before the weapon moves.</summary>
        internal const float HatchSeconds = .38f;
        /// <summary>A tube's muzzle door takes this long to open before the weapon leaves it (docs/SPEC.md 8.7).</summary>
        internal const float TubeHatchSeconds = .58f;
        /// <summary>The cell hatch wait by its 8.7 name.</summary>
        internal const float VlsHatchSeconds = HatchSeconds;
        /// <summary>How far inside the muzzle a weapon's tail sits beyond half its length, m.</summary>
        internal const float TubeTailClearance = .30f;
        /// <summary>A rocket torpedo's payload searches with its own active sonar for this long after its water entry, s (docs/SPEC.md 9.2).</summary>
        internal const float ActiveSearchSeconds = 420f;
        internal TorpedoSearchMode SearchMode { get; private set; }
        TorpedoSearchState searchState;
        bool lostContact,aimedSearch;
        TorpedoSearchMode? orderedSearch;
        internal void AirSearchOrder(bool pin,bool? snake)
        {
            aimedSearch=pin;
            if(snake.HasValue) SearchMode=snake.Value ? TorpedoSearchMode.SovietSerpentine : TorpedoSearchMode.ExpandingSpiral;
        }
        Func<float,float,float> searchDepth;

        internal static bool SearchSpent(OrdnanceMotion m,TrackStoreCard store,float age)
        {
            if(m.AirLight) return m.Travelled>store.RangeMetres || age>store.EnduranceSeconds;
            return m.Phase==OrdnanceMotion.Stage.Terminal
                ? m.PhaseTime>ActiveSearchSeconds || m.WetDistance>10500f
                : age>store.EnduranceSeconds;
        }
        /// <summary>...pinging this often, s, at this source level, dB.</summary>
        internal const float ActivePingInterval = 2.5f, ActivePingLevel = 148f;
        /// <summary>A native-backed torpedo body's own seeker ping, every this many seconds (Core 0.0.30).</summary>
        internal const float SeekerPingInterval = 2.2f;
        /// <summary>No seeker pings before this long after launch, s.</summary>
        internal const float SeekerPingDelay = 1.5f;

        /// <summary>
        /// Pure rule (Core 0.0.30): whether a torpedo's seeker is heard pinging (torpedo_ping.wav). Under water and
        /// 1.5 s after launch: any weapon that searches actively, the active-homing LT-324 / LT-324G, the rocket
        /// torpedoes' payloads (RDT-22, AShM-300T), and the heavyweights HT-533 / ST-533G once they home.
        /// </summary>
        public static bool ShouldEmitSeekerPing(string model, bool underwater, bool activeSearching, bool homing, float elapsedSec)
        {
            if (!underwater || !(elapsedSec >= SeekerPingDelay)) return false;
            if (activeSearching) return true;
            if (model == "LT-324" || model == "LT-324G" || model == "RDT-22" || model == "AShM-300T") return true;
            return homing && (model == "HT-533" || model == "ST-533G");
        }
        /// <summary>...at this depth (global y), m.</summary>
        internal const float ActiveSearchDepthY = -18f;
        /// <summary>For this long after it enters the water a payload pulls level: it is held off the seabed and terrain does not set it off, s.</summary>
        internal const float WaterEntryPulloutSeconds = OrdnanceMotion.WaterEntryPulloutWindowSeconds;
        /// <summary>Under its parachute and this long after it enters the water, friendly weapons pass through each other, s.</summary>
        internal const float FriendlyEntryGraceSeconds = 3.0f;
        internal const float SearchMinRadius = 120f, SearchMaxRadius = 1100f, SearchRadiusGrowth = 5f;
        /// <summary>A torpedo tube fires only while the boat sinks or rises no faster than this, m/s (submerged depth hold).</summary>
        internal const float MaxTubeSinkRateMps = 0.35f;
        /// <summary>...and while its keel is within this of the depth it holds, m.</summary>
        internal const float MaxTubeDepthErrorM = 1.5f;
        /// <summary>Holding the surface the swell moves the hull: the sink-rate allowance there, m/s.</summary>
        internal const float SurfacedWaveSinkRateMps = 0.85f;
        /// <summary>...and the depth-error allowance there, m.</summary>
        internal const float SurfacedWaveDepthErrorM = 2.2f;
        internal const string DepthMovingZh = "潜艇正在上浮或下潜，请稳深后再发射鱼雷";
        internal const string DepthMovingEn = "Hold steady depth before firing torpedo tubes";
        private TrackStoreCard card;
        public string Model { get; private set; }
        private SubmarinePlatform owner;
        private Unit sender;
        private PersistentID strategicOwner;
        private FactionHQ senderHq;
        private FactionHQ ActiveSenderHq { get { return sender && sender.NetworkHQ ? sender.NetworkHQ : senderHq; } }
        private PersistentID ActiveSenderId { get { return sender ? sender.persistentID : strategicOwner; } }
        private bool IsDepthChargeModel { get { return card != null && card.Motion.Kind == OrdnanceKind.DepthCharge; } }
        private bool HasLiveServerAuthority
        {
            get
            {
                if (sender) return sender.IsServer;
                if (!IsDepthChargeModel || !senderHq) return false;
                return (body && body.Missile && body.Missile.IsServer) || NuclearEffects.ServerActive();
            }
        }
        private Transform surfaceCell;
        private Track pendingAiTarget;

        // Created only after a committed debit. The first exit or cancellation
        // consumes this ticket, so Finish and OnDestroy may both run safely.
        internal sealed class PendingRound
        {
            private readonly BoatStores stores;
            private StoreStack stock;

            internal PendingRound(BoatStores stores, StoreStack stock)
            {
                this.stores = stores;
                this.stock = stock;
            }

            internal void Resolve(bool released)
            {
                var line = System.Threading.Interlocked.Exchange(ref stock, null);
                if (line == null || released) return;
                if (stores != null) stores.ReturnOne(line);
                else line.ReturnOne();
            }
        }

        private PendingRound pendingRound;
        private NuclearOption.Networking.Player launchOperator;
        internal static NuclearOption.Networking.Player ApplyingOperator;
        private MapStorePoint manualPoint;
        /// <summary>The side picture an AI ship / aircraft launch (Core 0.0.29) keeps following its track in; null otherwise.</summary>
        private TrackPicture aiPicture;
        private GlobalPosition start, marker;
        private GameObject visual;
        private StoreWake wake;
        private UnitPart scoredPart;
        private float expectedDamage;
        private float started, damageTime;
        private int acceptedFrame;
        private bool scored;
        private bool explicitHatch, verticalExit;
        private string fittingGroup;
        private StrategicWeaponRunner strategic;
        private Unit lockedUnit;
        /// <summary>A warhead locked on a unit aims this far from it (its place in the spread), global metres.</summary>
        private Vector3 lockOffset;
        /// <summary>The SLB-36's one to three aims (docs/SPEC.md 9.4); null for every other run.</summary>
        private MirvAimEntry[] aims;
        private TorpedoParachute chute;
        private bool wingless;
        private float nextPing = float.NegativeInfinity, waterDepth = float.NaN;
        private bool strategicEnded;
        private OrdnanceMotion motion;
        private OrdnanceEntry entry;
        private OrdnanceSpinner spinner;
        private MissileTrail trail;
        private TorpedoAudio running;
        private TorpedoEntity body;
        private bool bodyMode;
        // an ejected re-entry body's native body appears here (global), at this velocity (0.0.24, BeginMirv)
        private bool hasExplicitSpawnOrigin;
        private Vector3 explicitSpawnOrigin, launchVelocity;
        private AcousticSource source;
        private AcousticWorld sourceWorld;
        private Unit homing;
        /// <summary>The enemy soft decoy its seeker has been pulled onto (Core 0.0.27); null while it is not seduced.</summary>
        private CountermeasureEntity homingDecoy;
        private float nextDecoySeek;
        private float holdUntil, launchedAt, nextSeek, nextSounding, closest = float.PositiveInfinity;
        private float floorY = float.NegativeInfinity, fuseY = float.NaN;
        private float waterEntryAt = -1f;
        private int side = -1;

        /// <summary>It entered the water within <see cref="WaterEntryPulloutSeconds"/> and is still pulling level.</summary>
        internal bool InWaterEntryPullout
        {
            get
            {
                return waterEntryAt >= 0f && Time.time - waterEntryAt < WaterEntryPulloutSeconds &&
                    (motion == null || motion.Phase != OrdnanceMotion.Stage.Sink);
            }
        }

        /// <summary>Under its parachute, or within <see cref="FriendlyEntryGraceSeconds"/> of its water entry.</summary>
        internal bool InFriendlyEntryGrace
        {
            get
            {
                return motion != null && (motion.Phase == OrdnanceMotion.Stage.Parachute ||
                    (waterEntryAt >= 0f && Time.time - waterEntryAt < FriendlyEntryGraceSeconds));
            }
        }

        /// <summary>The weapon has left its opening and is under way.</summary>
        public bool Launched { get { return motion != null; } }
        /// <summary>Global metres, y above the sea; where the weapon is now.</summary>
        public Vector3 WeaponPosition { get { return motion != null ? motion.Position : start.AsVector3(); } }
        public Vector3 WeaponVelocity { get { return motion != null ? motion.Velocity : Vector3.zero; } }
        public float WeaponSpeed { get { return motion != null ? motion.Speed : 0f; } }
        public float WeaponHeading { get { return motion != null ? motion.YawDeg : 0f; } }
        public Unit HomingOn { get { return homing; } }
        /// <summary>The decoy its seeker is locked on, or null (Core 0.0.27).</summary>
        public CountermeasureEntity HomingDecoy { get { return homingDecoy; } }
        /// <summary>
        /// A torpedo still running under the sea (Core 0.0.27): what a hard-kill interceptor can destroy and what a
        /// ship's torpedo defence counts as a threat. A rocket torpedo counts once its payload runs in the water.
        /// </summary>
        internal bool IsLiveUnderwaterTorpedo
        {
            get
            {
                return !Resolved && !scored && motion != null && motion.Underwater && (card != null && (card.Motion.Swims ||
                    (card.Motion.Kind == OrdnanceKind.RocketTorpedo && motion.Phase == OrdnanceMotion.Stage.Terminal)));
            }
        }
        internal OrdnanceMotion Motion { get { return motion; } }
        internal OrdnanceEntry Entry { get { return entry; } }

        public bool Resolved { get; private set; }
        public bool HandedOff { get; private set; }
        /// <summary>The SLB-36 bus has split into its re-entry bodies (docs/SPEC.md 9.4).</summary>
        public bool SplitDone { get; private set; }
        /// <summary>
        /// The empty SLB-36 PBV flies on as a fourth decoy (0.0.23): its native body stays on every radar and draws
        /// interceptors all the way down, and it ends in a small breakup puff (never a yield).
        /// </summary>
        public bool PbvDecoyActive { get; private set; }
        /// <summary>Where the empty PBV comes down: 480 m behind the middle of the aims.</summary>
        internal GlobalPosition PbvDecoyAim { get { return pbvDecoyAim; } }
        private GlobalPosition pbvDecoyAim;
        /// <summary>The status line while the empty PBV is on its decoy re-entry.</summary>
        internal const string PbvDecoyStatusZh = " 已分导 · 母舱再入诱饵", PbvDecoyStatusEn = " MIRV SPLIT · PBV DECOY REENTRY";
        /// <summary>The run went through its nuclear end (docs/SPEC.md 9.4).</summary>
        public bool NuclearEnd { get; private set; }
        /// <summary>A rocket torpedo payload is searching on its own (docs/SPEC.md 9.2).</summary>
        public bool ActiveSearching
        {
            get { return !SeekerBurned && motion != null && card != null && InActiveSearch(card.Motion, motion.Phase, homing != null || homingDecoy != null); }
        }
        public bool Hit { get; private set; }
        public bool Intercepted { get; private set; }
        public Unit InterceptedBy { get; private set; }
        public string StoppedByModel { get; private set; }
        public bool Diverted { get { return Intercepted && StoppedByModel!="Air defence" && StoppedByModel!="ATT-16" && StoppedByModel!="ATR-10"; } }
        public bool HasVisual { get; private set; }
        public Transform VisibleModel
        {
            get
            {
                if (body) return body.VisibleModel;
                return visual && visual.activeInHierarchy ? visual.transform : null;
            }
        }
        /// <summary>The native Missile body that carries this run (docs/SPEC.md 8.4), or null when it is flown as a plain model.</summary>
        internal TorpedoEntity Body { get { return body; } }
        /// <summary>Where it is going now: what its seeker holds, or the point it was sent to.</summary>
        internal GlobalPosition CurrentAimpoint
        {
            get
            {
                if(SeekerBurned)
                {
                    var p=motion.Position+blindCourse*4000;
                    return new GlobalPosition(p.x,p.y,p.z);
                }
                if (homingDecoy) { Vector3 d=homingDecoy.Position; return new GlobalPosition(d.x,d.y,d.z); }
                return homing ? homing.GlobalPosition() : marker;
            }
        }
        public int TrackId { get; private set; }
        public int TubeIndex { get; private set; }
        public string TrackLabel { get; private set; }
        public Unit HitUnit { get; private set; }
        public float HitHealthBefore { get; private set; }
        public float HitHealthAfter { get; private set; }
        public string StatusZh { get { return TrackLabel + (Diverted ? " 已被 " + StoppedByModel + " 引开" : Intercepted ? " 已拦截" : PbvDecoyActive && !Resolved ? PbvDecoyStatusZh : SplitDone ? " 已分导 6 个再入体" : HandedOff ? " 已出水飞行" : NuclearEnd ? " 核爆" : !Resolved ? (ActiveSearching ? " 主动声搜索" : " 在途") : Hit ? " 命中" : " 落空"); } }
        public string StatusEn { get { return TrackLabel + (Diverted ? " DIVERTED " + StoppedByModel : Intercepted ? " INTERCEPTED" : PbvDecoyActive && !Resolved ? PbvDecoyStatusEn : SplitDone ? " MIRV SPLIT (6 BODIES)" : HandedOff ? " AIRBORNE" : NuclearEnd ? " NUCLEAR DETONATION" : !Resolved ? (ActiveSearching ? " ACTIVE SEARCH" : " IN TRANSIT") : Hit ? " HIT" : " MISS"); } }
        public static bool Supports(string model) { return model == "HT-533"; }
        public static bool RequiresSharedTube(string model) { return Supports(model) || model=="IRM-S2U" || model=="ST-533" || model=="ST-533G" || model == "RDT-22" || model == "AShM-300T"; }
        /// <summary>Fired only from a 650 mm tube, which reloads on its own rack (docs/SPEC.md 8.4).</summary>
        public static bool RequiresHeavyTube(string model) { return model=="WH-650"; }

        /// <summary>
        /// Where a weapon starts in its tube (pure, docs/SPEC.md 8.7): back along the bore from the muzzle so its whole
        /// length begins inside the hull and slides out, not appearing whole in the water ahead of the door.
        /// </summary>
        internal static Vector3 ComputeTubeSpawnPoint(Vector3 aperture, Vector3 bore, float weaponLength)
        {
            Vector3 direction = bore.sqrMagnitude > 1e-6f ? bore.normalized : Vector3.forward;
            float retract = Mathf.Max(0f, weaponLength * .5f - TubeTailClearance);
            return aperture - direction * retract;
        }
        /// <summary>
        /// Where a searching payload steers (pure, docs/SPEC.md 9.2): an Archimedean spiral about its water entry whose
        /// radius grows from 120 m by 16 m a second up to 700 m, turning 0.24 rad/s, at the search depth.
        /// </summary>
        internal static float SafeSearchDepthY(float floorY)
        {
            return Mathf.Clamp(ActiveSearchDepthY, float.IsNegativeInfinity(floorY) ? ActiveSearchDepthY : floorY + 3.0f, -OrdnanceMotion.RunCeiling - 1f);
        }

        /// <summary>
        /// The steady-depth tube interlock (pure): no torpedo-tube launch during a crash dive or an emergency blow, nor
        /// while the boat is still rising or sinking towards its ordered depth. <paramref name="sinkRateMps"/> is the
        /// keel's vertical speed, positive = going deeper. Holding the surface the swell is allowed for.
        /// </summary>
        internal static bool CanFireTubeAtDepthMotion(float depthM, float orderedDepthM, float sinkRateMps, bool crashDive,
            bool emergencyBlow, bool surfaced, float surfacedDraftM)
        {
            if (crashDive || emergencyBlow) return false;
            if (float.IsNaN(depthM) || float.IsNaN(orderedDepthM) || float.IsNaN(sinkRateMps)) return false;
            float targetDepth = Mathf.Max(orderedDepthM, surfacedDraftM);
            bool holdingSurface = surfaced && orderedDepthM <= surfacedDraftM + 0.5f;
            float maxRate = holdingSurface ? SurfacedWaveSinkRateMps : MaxTubeSinkRateMps;
            float maxErr = holdingSurface ? SurfacedWaveDepthErrorM : MaxTubeDepthErrorM;
            return Mathf.Abs(sinkRateMps) <= maxRate && Mathf.Abs(targetDepth - depthM) <= maxErr;
        }

        /// <summary>
        /// <see cref="CanFireTubeAtDepthMotion"/> for a boat. The depth it holds is the ordered depth limited the same
        /// way its depth loop limits it (crush depth and the sounded seabed), so an order past the floor never locks the tubes.
        /// </summary>
        internal static bool BoatSteadyForTubes(SubmarinePlatform boat)
        {
            if (!boat || !boat.HasDepth) return true;
            float ordered = boat.OrderedDepth;
            float deepest = boat.MaxOrderDepth();
            if (deepest > 0f && deepest < ordered) ordered = deepest;
            if(boat.Fortress && boat.ManualHelm && ordered>boat.SurfacedDraft+.5f)
                return FortressSteady(boat.Depth,ordered,boat.SinkRate,boat.PitchDeg,boat.CrashDive,boat.EmergencyBlow);
            return CanFireTubeAtDepthMotion(boat.Depth, ordered, boat.SinkRate, boat.CrashDive, boat.EmergencyBlow,
                boat.Surfaced, boat.SurfacedDraft);
        }

        internal static bool FortressSteady(float depth,float ordered,float speed,float pitch,bool crash,bool blow)
        {
            return !crash && !blow && Math.Abs(depth-ordered)<=3 && Math.Abs(speed)<=.8f && Math.Abs(pitch)<=3;
        }

        // Historical preview API only. Live guidance always uses TorpedoSearchState.
        internal static Vector3 ActiveSearchWaypoint(Vector3 entryPoint, float searchSeconds, float searchDepthY)
        {
            float t = Mathf.Max(0f, searchSeconds);
            float radius = Mathf.Clamp(SearchMinRadius + SearchRadiusGrowth * t, SearchMinRadius, SearchMaxRadius);
            // Integrate angular velocity at a speed the payload can follow.
            float angle = 21f / SearchRadiusGrowth * Mathf.Log(radius / SearchMinRadius)
                + 21f * Mathf.Max(0,t-(SearchMaxRadius-SearchMinRadius)/SearchRadiusGrowth) / SearchMaxRadius;
            return new Vector3(entryPoint.x + Mathf.Sin(angle) * radius, searchDepthY, entryPoint.z + Mathf.Cos(angle) * radius);
        }

        /// <summary>A rocket torpedo's payload in the water with nothing held: it searches rather than ends at the pin.</summary>
        internal static bool InActiveSearch(OrdnanceProfile profile, OrdnanceMotion.Stage phase, bool homing)
        {
            return profile != null && (profile.Kind == OrdnanceKind.RocketTorpedo || profile.Lightweight) && phase == OrdnanceMotion.Stage.Terminal && !homing;
        }

        /// <summary>Whether its seeker looks all round (an active searching payload) or only ahead.</summary>
        internal static bool OmniSeeker(OrdnanceProfile profile, OrdnanceMotion.Stage phase)
        {
            return profile != null && (profile.Kind == OrdnanceKind.RocketTorpedo || profile.Lightweight) && phase == OrdnanceMotion.Stage.Terminal;
        }

        /// <summary>The light torpedo a rocket torpedo carries (docs/SPEC.md 9.2).</summary>
        internal static string PayloadModel(string carrier)
        {
            // the clean wingless 324 mm torpedo: never the air-drop glider kit (LT-324G)
            if (carrier == "RDT-22") return "LT-324";
            if (carrier == "AShM-300T") return "LT-324";
            return null;
        }

        /// <summary>The model shown once a weapon is under the sea: an air-dropped LT-324G sheds its glider wings.</summary>
        internal static string UnderwaterVisualModel(string model)
        {
            if (model == "LT-324G") return "LT-324";
            return PayloadModel(model) ?? model;
        }

        public static bool Conventional(string model)
        {
            return RequiresSharedTube(model) || model=="WH-650" || model=="RDT-22" || model=="AShM-300T" || StockDeckVisual.Supports(model);
        }
        public static bool UsesTrack(string model,int selectedTrackId)
        {
            return Supports(model) || (selectedTrackId>0 && Conventional(model));
        }
        public static TorpedoRun Latest(SubmarinePlatform boat) { return boat ? boat.LastTorpedo : null; }

        internal static int FixedSlot(SubmarinePlatform boat, StoreStack line)
        {
            int used=line.Capacity-line.Count;
            if(line.Model=="WH-650") return boat.Spec.TorpedoTubes + used%Math.Max(1,boat.Spec.HeavyTubes);
            int offset=0;
            foreach(var other in boat.Stores.Lines)
            {
                if(other==line) break;
                if(other.Bay==StoreBay.Vertical) offset+=other.Capacity;
            }
            return offset+used;
        }

        public static bool TryLaunch(SubmarinePlatform boat, string model, int trackId, out string zh, out string en)
        {
            return Submit(boat,model,trackId,false,false,null,false,out zh,out en);
        }

        internal static string RangeMessage(double distance,TrackStoreCard card,bool chinese)
        {
            return string.Format(chinese ? "距离 {0}，射程 {1}，保留库存" : "{0} away. Range {1}. Stock retained",
                TrackStoreCard.FormatDistance(distance), TrackStoreCard.FormatDistance(card.RangeMetres));
        }

        internal static bool TryLaunchPin(SubmarinePlatform boat,string model,out string zh,out string en)
        {
            return Submit(boat,model,0,true,false,null,false,out zh,out en);
        }

        // Invoked by the host after authenticating the peer and its current helm ticket.
        internal static bool LaunchForSeat(SubmarinePlatform boat,string model,int trackId,GlobalPosition? pin,out string zh,out string en,bool overrideSearch=false)
        {
            return Submit(boat,model,trackId,pin.HasValue,true,pin,false,out zh,out en,overrideSearch);
        }

        /// <summary>
        /// A launch ordered by Undertow's own tactical AI (Core 0.0.29) on a track of the boat's own picture. The same
        /// path as the captain's: host-simulated ready boat, real stock debit, tubes / 650 mm tubes and their salvo
        /// guard, a steady depth for tubes, the track found in <c>AcousticCarrier.Own</c> with a firing solution
        /// (<see cref="TrackDesignator.CanFireTrack"/>) and in the weapon's range. Only the helm-seat checks are
        /// skipped, and nothing is fired while a person has the helm. Never a strategic weapon.
        /// </summary>
        internal static bool TryLaunchForAI(SubmarinePlatform boat,string model,int trackId)
        {
            string zh,en;
            if (!boat || boat.ManualHelm || trackId<=0 || string.IsNullOrEmpty(model) ||
                Undertow.AI.TacticalAiLogic.IsStrategicModel(model) || StrategicTrajectory.IsStrategic(model)) return false;
            var driver = AcousticDriver.Instance;
            var carrier = driver && boat.Ship ? driver.CarrierOf(boat.Ship) : null;
            Track target = carrier != null && carrier.Own != null ? carrier.Own.Find(trackId) : null;
            if (!Undertow.AI.SubmarineTacticalAI.HostileVessel(target)) return false;
            return Submit(boat,model,trackId,false,false,null,true,out zh,out en);
        }

        /// <summary>
        /// Core 0.0.34: conventional VLS launch ordered by SubmarineTacticalAI at a known enemy shore facility coordinate.
        /// Never accepts strategic models or manual-helm boats.
        /// </summary>
        internal static bool TryLaunchPointForAI(SubmarinePlatform boat,string model,GlobalPosition goal)
        {
            string zh,en;
            if (!boat || boat.ManualHelm || string.IsNullOrEmpty(model) ||
                Undertow.AI.TacticalAiLogic.IsStrategicModel(model) || StrategicTrajectory.IsStrategic(model)) return false;
            return Submit(boat,model,0,true,false,goal,true,out zh,out en);
        }

        /// <summary>
        /// Weapons of one launcher still running against one of its tracks (Core 0.0.29): the AI keeps no more than
        /// <see cref="Undertow.AI.TacticalAiLogic.MaxActiveWeaponsPerTarget"/> on a target.
        /// </summary>
        internal static int ActiveCountAgainstTrack(Unit launcher,int trackId)
        {
            if (!launcher || trackId<=0) return 0;
            int count=0;
            var live=OrdnanceTracker.Live;
            for (int i=0;i<live.Count;i++)
            {
                OrdnanceEntry e=live[i];
                if (e==null || e.IsCountermeasure || !e.Run) continue;
                TorpedoRun run=e.Run;
                if (run.sender==launcher && run.TrackId==trackId && !run.Resolved) count++;
            }
            // still behind its door: not in the tracker yet
            TorpedoRun[] waiting=launcher.GetComponentsInChildren<TorpedoRun>(false);
            for (int i=0;i<waiting.Length;i++)
            {
                TorpedoRun run=waiting[i];
                if (run && run.entry==null && run.sender==launcher && run.TrackId==trackId && !run.Resolved) count++;
            }
            return count;
        }

        private static bool Submit(SubmarinePlatform boat,string model,int trackId,bool usePin,bool networkSeat,GlobalPosition? seatPin,bool aiLaunch,out string zh,out string en,bool overrideSearch=false)
        {
            zh = "需要本机主机艇长席位"; en = "Requires the host's local helm";
            HelmStation helm = HelmStation.Instance;
            if (!boat || !boat.Ready || !boat.Ship || boat.Ship.disabled || !boat.Ship.IsServer ||
                (aiLaunch ? (boat.ManualHelm || (usePin && !seatPin.HasValue)) : (!boat.ManualHelm || (!networkSeat && (!helm || helm.Boat != boat || helm.Network.Remote)))) ||
                boat.Tubes == null) return false;
            zh = "此型号尚未接入"; en = "This model is unavailable";
            if (!Conventional(model)) return false;
            var line=boat.Stores.Find(StoreBay.Magazine,model) ?? boat.Stores.Find(StoreBay.Vertical,model);
            if (line==null) return false;
            bool vertical=line.Bay==StoreBay.Vertical;
            if (line.Count==0) {zh="此型号库存已耗尽";en="This item is out of stock";return false;}
            // torpedo tubes need a steady depth; vertical cells do not (nothing is debited yet)
            bool counter=aiLaunch && boat.Fortress && !vertical && !usePin &&
                Boss.K99BBossAI.Submerged(boat.Surfaced,boat.Depth) && (model=="WH-650" || model=="HT-533");
            if (!vertical && !counter && !BoatSteadyForTubes(boat)) {zh=DepthMovingZh;en=DepthMovingEn;return false;}
            zh = "请重新选择本艇的有效航迹"; en = "Select a current track on this boat";
            var here=boat.Ship.transform.position.ToGlobalPosition();
            GlobalPosition goal;
            Track aiTarget = null;
            bool bearingOnly=false;
            string label;
            MapStorePoint pin=null;
            if(usePin)
            {
                if (seatPin.HasValue) goal=seatPin.Value;
                else
                {
                    pin=MapStorePoint.Active(boat.Ship,model);
                    if(!pin) {zh="请先在地图指定落点";en="Place a map pin first";return false;}
                    goal=pin.Point;
                }
                if (!Finite(goal.x) || !Finite(goal.z)) return false;
                label=string.Format("{0} ({1:0.0}, {2:0.0})",model,goal.x/1000f,goal.z/1000f);
            }
            else
            {
                var carrier=AcousticDriver.Instance ? AcousticDriver.Instance.CarrierOf(boat.Ship) : null;
                Track track=carrier!=null && carrier.Own!=null ? carrier.Own.Find(trackId) : null;
                if(trackId<=0 || track==null || track.Empty || track.Dropped || (!networkSeat && !aiLaunch && (helm.SelectedTrackId!=trackId || carrier.Fire.Current!=track)) ||
                    carrier.Own==null || carrier.Own.Find(trackId)!=track || !Finite(track.X) || !Finite(track.Z)) return false;
                if (aiLaunch) aiTarget = track;
                goal=new GlobalPosition((float)track.X,here.y,(float)track.Z);
                label=track.Label;
                bearingOnly=!TrackDesignator.CanFireTrack(track);
            }
            var entry=TrackStoreCard.For(model);
            if(entry==null) return false;
            double distance=TrackStoreCard.Distance((double)goal.x-here.x,(double)goal.z-here.z);
            if (bearingOnly || !(counter ? Boss.K99BBossAI.InEnvelope(model,distance) : entry.WithinDistance(distance)))
            {
                zh=bearingOnly ? "此航迹解算不足。请设置地图落点" : RangeMessage(distance,entry,true);
                en=bearingOnly ? "Insufficient firing solution. Set a map pin to specify a position" : RangeMessage(distance,entry,false);
                return false;
            }
            zh = "本次操作已受理"; en = "This input was already accepted";
            if (boat.LastTorpedo && boat.LastTorpedo.acceptedFrame == Time.frameCount) return false;
            zh = "外观初始化失败，库存已保留"; en = "Display initialization failed. Stock retained";
            GameObject prefab = StoreDrill.VisualPrefab(model);
            if (!prefab) return false;
            var previous = boat.LastTorpedo;
            GameObject holder = null;
            TorpedoRun current = null;
            bool tubeClearing = false;
            try
            {
                Func<int,bool> create=delegate(int slot)
                {
                    // the tube's door is still cycling from its last shot
                    if (!vertical && boat.Fortress && !boat.Fortress.Planes.CanUse(slot)) return false;
                    if (!vertical && !boat.SalvoGuard.Clear(slot,Time.time)) { tubeClearing=true; return false; }
                    Vector3 aperture;
                    if (!vertical && !boat.Fortress && boat.Fittings!=null && boat.Fittings.SlotCount("Tube")>0 &&
                        !boat.Fittings.Pivot("Tube",slot,out aperture)) return false;
                    holder = new GameObject("Undertow."+model+"." + trackId);
                    holder.transform.SetParent(boat.transform, false);
                    current = holder.AddComponent<TorpedoRun>();
                    current.owner = boat;
                    current.sender = boat.Ship;
                    current.aimedSearch=usePin;
                    var standard=TorpedoSearchPattern.Select(model,TorpedoSearchPattern.Faction(boat.Ship));
                    current.orderedSearch=aiLaunch ? standard : !networkSeat ? TorpedoSearchPattern.For(boat.Ship,model)
                        : !overrideSearch ? standard : standard==TorpedoSearchMode.ExpandingSpiral
                            ? TorpedoSearchMode.SovietSerpentine : TorpedoSearchMode.ExpandingSpiral;
                    current.launchOperator=SubmarineAssists.Operator(boat.Ship);
                    current.card = entry;
                    current.Model = model;
                    current.TubeIndex = slot;
                    current.TrackId = trackId;
                    current.pendingAiTarget = aiTarget;
                    current.TrackLabel = label;
                    current.start = GlobalPositionExtensions.ToGlobalPosition(boat.Ship.transform.position);
                    current.marker=goal;
                    current.started = Time.time;
                    current.acceptedFrame = Time.frameCount;
                    current.verticalExit = vertical;
                    current.visual = Instantiate(prefab, holder.transform, false);
                    current.HasVisual = current.visual != null;
                    if (current.HasVisual) current.Stow();
                    if (current.HasVisual && !vertical) boat.SalvoGuard.Mark(slot,Time.time);
                    return current.HasVisual;
                };
                TubeUseResult result;
                if (RequiresSharedTube(model)) result=boat.Tubes.TryUse(line,create);
                else if (RequiresHeavyTube(model))
                {
                    if (boat.HeavyTubes==null || boat.Spec.HeavyTubes<=0)
                    { zh="此潜艇无 650 mm 鱼雷管"; en="No 650 mm tubes fitted"; return false; }
                    result=boat.HeavyTubes.TryUse(line,delegate(int heavySlot) { return create(boat.Spec.TorpedoTubes+heavySlot); });
                }
                else
                {
                    int slot=StoreDrill.NextDisplaySlot(boat,line);
                    // another 533 mm tube when this one is still clearing
                    if (!vertical) slot=boat.SalvoGuard.FirstClear(slot,Math.Max(1,boat.Spec.TorpedoTubes),Time.time);
                    string fitting=vertical ? "VLS" : "Tube";
                    Vector3 point;
                    if (boat.Fittings!=null && boat.Fittings.SlotCount(fitting)>0 && !boat.Fittings.Pivot(fitting,slot,out point))
                    {zh="找不到对应舱口";en="Matching hatch unavailable";return false;}
                    var debit=boat.Stores.TryCommit(boat.Stores.NewDebit(line.Bay,model,1),delegate {return create(slot);});
                    result=debit==StoreDebitResult.Applied ? TubeUseResult.Applied : TubeUseResult.Unavailable;
                }
                if (result != TubeUseResult.Applied)
                {
                    if (holder) Destroy(holder);
                    if (tubeClearing)
                    { zh = "鱼雷管仍在发射中"; en = "That tube is still clearing its last launch"; }
                    else if (result == TubeUseResult.Reloading && RequiresHeavyTube(model))
                    { zh = "650 槽位正在装填"; en = "650 mm tubes are reloading"; }
                    else if (result == TubeUseResult.Reloading)
                    { zh = "533 槽位正在装填"; en = "533 slots are reloading"; }
                    else { zh = "未发射，请检查鱼雷舱余量"; en = "Not launched. Check magazine stock"; }
                    return false;
                }
            }
            catch (Exception e)
            {
                if (holder) Destroy(holder);
                UndertowPlugin.Log.LogError(model+" game action did not commit: " + e);
                zh = "发射未完成，库存已保留"; en = "Launch failed; stock retained";
                return false;
            }
            current.pendingRound = new PendingRound(boat.Stores, line);
            boat.LastTorpedo = current;
            if(pin) {current.manualPoint=pin;pin.RecordBoatRun(current);}
            Vector3 origin;
            string group=vertical ? "VLS" : "Tube";
            if (boat.Fortress && !vertical)
            {
                current.start=boat.Fortress.Planes.Mouth(current.TubeIndex).position.ToGlobalPosition();
                current.explicitHatch=true;
                boat.Fortress.Planes.Pulse(current.TubeIndex);
                current.holdUntil=Time.time+TubeHatchSeconds;
                current.Stow();
            }
            else if (boat.Fittings != null && boat.Fittings.Pivot(group,current.TubeIndex,out origin))
            {
                current.start=GlobalPositionExtensions.ToGlobalPosition(origin);
                current.explicitHatch=true;
                boat.Fittings.Pulse(group,current.TubeIndex);
                // the weapon waits behind its opening until that is clear
                current.holdUntil=Time.time+(vertical ? HatchSeconds : TubeHatchSeconds);
                current.Stow();
            }
            if (previous && previous.Resolved) Destroy(previous.gameObject);
            zh = model+" 已发射 · " + label; en = model+" launched · " + label;
            return true;
        }

        private static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v) && Math.Abs(v) < float.MaxValue; }

        internal static TorpedoRun BeginAtPoint(MapStorePoint point,Unit unit,string model,GlobalPosition goal,GameObject released)
        {
            var holder=new GameObject("Undertow.Map."+model);
            holder.transform.SetParent(unit.transform,false);
            var run=holder.AddComponent<TorpedoRun>();
            run.launchOperator=SubmarineAssists.Operator(unit);
            run.manualPoint=point; run.sender=unit; run.Model=model; run.card=TrackStoreCard.For(model);
            run.start=released.transform.position.ToGlobalPosition(); run.marker=goal;
            run.started=Time.time; run.TrackLabel=model; run.HasVisual=true;
            run.visual=released; released.transform.SetParent(holder.transform,true);
            if (run.card!=null)
            {
                // let go by an aircraft, a deck mount or a rack: it carries on from where and how it was released
                Vector3 velocity=unit.rb ? unit.rb.linearVelocity : Vector3.zero;
                var plane=unit as Aircraft;
                var drop=OrdnanceMotion.FromRelease(run.card.Motion,run.start.AsVector3(),released.transform.forward,
                    velocity,goal.AsVector3(),plane && plane.definition && HeavyTorpedoRack.Carrier(plane.definition.jsonKey),plane!=null);
                drop.GlideKit=drop.AirLight && model=="LT-324G" && drop.HorizontalDistance(goal.AsVector3())>700f;
                run.Fly(drop);
            }
            return run;
        }

        // ---------------------------------------------------------------- AI ships and aircraft (Core 0.0.29)

        /// <summary>The weapons an ASW surface ship's AI may launch (stand-off rocket torpedoes from its cells, LT-324 from its 324 mm bays).</summary>
        internal static bool SurfaceAiModel(string model)
        {
            return model=="RDT-22" || model=="AShM-300T" || model=="LT-324";
        }

        /// <summary>The weapons an ASW aircraft's AI may drop.</summary>
        internal static bool AirAiModel(string model)
        {
            return model=="LT-324" || model=="LT-324G" || model=="DCB-200" || AirStoreFittings.IsDepthCharge(model);
        }

        private static bool InCardRange(TrackStoreCard card,Vector3 here,GlobalPosition goal)
        {
            GlobalPosition at=GlobalPositionExtensions.ToGlobalPosition(here);
            return card!=null && Finite(goal.x) && Finite(goal.z) &&
                card.WithinDistance(TrackStoreCard.Distance((double)goal.x-at.x,(double)goal.z-at.z));
        }

        private static TrackPicture SidePicture(Unit unit)
        {
            AcousticDriver driver=AcousticDriver.Instance;
            return driver && unit ? driver.PictureOf(unit.NetworkHQ) : null;
        }

        /// <summary>
        /// A weapon launched by an ASW surface ship's own AI (Core 0.0.29) at a track of its side's picture. Host-simulated
        /// ships only; one real round is debited from the ship's equipment (<see cref="SurfaceEscort.TryConsumeEquipment"/>)
        /// and its fitting animates (the 324 mm bay shutters for an LT-324). The RDT-22 / AShM-300T leave their vertical cell
        /// (<see cref="OrdnanceMotion.FromCell"/>), the LT-324 is let go from its bay (<see cref="OrdnanceMotion.FromRelease"/>),
        /// each as a native Missile body where the Spawner is up: the same flight as a player's launch. Null when nothing left.
        /// </summary>
        internal static TorpedoRun BeginSurfaceLaunch(SurfaceEscort escort,string model,GlobalPosition goal,int trackId,string label)
        {
            if (!escort || !SurfaceAiModel(model) || Undertow.AI.TacticalAiLogic.IsStrategicModel(model)) return null;
            Ship ship=escort.GetComponent<Ship>();
            if (!ship || ship.disabled || !ship.IsServer || !ship.LocalSim) return null;
            TrackStoreCard card=TrackStoreCard.For(model);
            if (card==null || !InCardRange(card,ship.transform.position,goal)) return null;
            GameObject prefab=StoreDrill.VisualPrefab(model);
            if (!prefab) return null;
            SurfaceDisplayPose pose;
            // debit only (animate: false): the fitting opens once, right below, not a second time inside TryConsumeEquipment
            if (!escort.TryConsumeEquipment(model,1,out pose,false)) return null;
            var ticket = new PendingRound(null, escort.EquipmentStock(model));
            bool vertical=model!="LT-324";
            GameObject holder=null;
            try
            {
                escort.AnimateLaunch(model,ref pose,true);
                holder=new GameObject("Undertow.AI."+model+"."+trackId);
                holder.transform.SetParent(ship.transform,false);
                TorpedoRun run=holder.AddComponent<TorpedoRun>();
                run.sender=ship;
                run.launchOperator=null;
                run.card=card;
                run.Model=model;
                run.TrackId=trackId;
                run.TrackLabel=label ?? model;
                run.aiPicture=SidePicture(ship);
                run.marker=goal;
                run.started=Time.time;
                run.acceptedFrame=Time.frameCount;
                run.verticalExit=vertical;
                run.visual=Instantiate(prefab,holder.transform,false);
                run.HasVisual=run.visual!=null;
                Vector3 origin=pose.World;
                run.start=GlobalPositionExtensions.ToGlobalPosition(origin);
                if (run.visual) run.visual.transform.position=origin;
                if (vertical && pose.Cell)
                {
                    // Hold the prop below deck until the lid clears. Sample the moving mouth again at release.
                    run.pendingRound = ticket;
                    run.surfaceCell = pose.Cell;
                    run.holdUntil = Time.time + SurfaceFittings.VlsOpenSeconds;
                    if (run.visual) run.visual.SetActive(false);
                    return run;
                }
                Vector3 velocity=ship.rb ? ship.rb.linearVelocity : Vector3.zero;
                Vector3 from=run.start.AsVector3(), aim=goal.AsVector3();
                if (vertical)
                {
                    // straight up out of its cell, nose already on the bearing (as a boat's cell launch)
                    run.Fly(OrdnanceMotion.FromCell(card.Motion,from,AcousticModel.Bearing(from.x,from.z,aim.x,aim.z),velocity));
                    ticket.Resolve(true);
                    OrdnanceEffects.LaunchBurst(origin,Vector3.up,false);
                }
                else
                {
                    // out of the open 324 mm bay, along its bore, falling to the water beside the hull
                    Vector3 direction=escort.transform.TransformDirection(pose.Direction);
                    if (direction.sqrMagnitude<1e-4f) direction=escort.transform.right;
                    run.Fly(OrdnanceMotion.FromRelease(card.Motion,from,direction,velocity,aim,false,false));
                    ticket.Resolve(true);
                }
                return run;
            }
            catch (Exception e)
            {
                ticket.Resolve(false);
                if (holder) Destroy(holder);
                if (UndertowPlugin.Log!=null) UndertowPlugin.Log.LogWarning("Undertow AI "+model+" launch from "+ship.name+": "+e.Message);
                return null;
            }
        }

        /// <summary>
        /// Whether an aircraft's AI may drop <paramref name="model"/> at <paramref name="goal"/> now (checked before a
        /// carried store is taken off its pylon): host-simulated, nobody flying it, a supported model with art, in range.
        /// </summary>
        internal static bool AirLaunchReady(Aircraft aircraft,string model,GlobalPosition goal,bool piloted=false)
        {
            return AirLaunchReadyForPilot(aircraft, model, goal, piloted, LocalReleasePilot(piloted));
        }

        internal static bool IsAirReleasePilotAuthorized(bool isServer, bool piloted, bool hasAircraftPilot, bool pilotMatchesOwner, bool sameFaction)
        {
            return isServer && (piloted ? hasAircraftPilot && pilotMatchesOwner && sameFaction : !hasAircraftPilot);
        }

        private static NuclearOption.Networking.Player LocalReleasePilot(bool piloted)
        {
            NuclearOption.Networking.Player local;
            return piloted && GameManager.GetLocalPlayer(out local) ? local : null;
        }

        private static bool AirReleaseAuthority(Aircraft aircraft, bool piloted, NuclearOption.Networking.Player authorizedPilot)
        {
            if (!aircraft || aircraft.disabled || (!piloted && !aircraft.LocalSim)) return false;
            var pilot = aircraft.Player;
            return IsAirReleasePilotAuthorized(aircraft.IsServer, piloted, pilot || aircraft.NetworkplayerRef.Valid(),
                authorizedPilot && pilot == authorizedPilot, authorizedPilot && authorizedPilot.HQ && aircraft.NetworkHQ == authorizedPilot.HQ);
        }

        internal static bool AirLaunchReadyForPilot(Aircraft aircraft,string model,GlobalPosition goal,bool piloted, NuclearOption.Networking.Player authorizedPilot)
        {
            if (!AirReleaseAuthority(aircraft, piloted, authorizedPilot)) return false;
            if (!AirAiModel(model) || Undertow.AI.TacticalAiLogic.IsStrategicModel(model)) return false;
            if (DepthChargeShock.IsNuclearDepthBomb(model) && !AirStoreWeapon.TacticalThresholdAllowsNuclearDepthBomb()) return false;
            TrackStoreCard card=TrackStoreCard.For(model);
            return card!=null && InCardRange(card,aircraft.transform.position,goal) && (bool)StoreDrill.VisualPrefab(model);
        }

        /// <summary>
        /// A store dropped by an ASW aircraft's own AI (Core 0.0.29) after <see cref="AirStoreFittings.TryConsumeForAI"/>
        /// took it off its pylon or out of its bay: it carries on from where and how it was let go
        /// (<see cref="OrdnanceMotion.FromRelease"/> with the aircraft's velocity), as a native Missile body where the
        /// Spawner is up; the LT-324G sheds its glider wing, the LT-324 comes down under its chute, depth charges follow
        /// their ballistic trajectory, and the torpedoes search actively in the water. Null when the drop was refused.
        /// </summary>
        internal static TorpedoRun BeginAirLaunch(Aircraft aircraft,string model,Vector3 releaseLocal,Vector3 releaseForward,GlobalPosition goal,int trackId,string label,bool piloted=false)
        {
            return BeginAirLaunchForPilot(aircraft, model, releaseLocal, releaseForward, goal, trackId, label, piloted, LocalReleasePilot(piloted));
        }

        internal static float AirDropDrag(string model,float height)
        {
            return OrdnanceMotion.BallisticDragFactor(height,TorpedoUnitFactory.DepthChargeDragCoef(model),
                TorpedoUnitFactory.DepthChargeFinArea(model),TorpedoUnitFactory.DepthChargeMassKg(model));
        }

        internal static TorpedoRun BeginAirLaunchForPilot(Aircraft aircraft,string model,Vector3 releaseLocal,Vector3 releaseForward,GlobalPosition goal,int trackId,string label,bool piloted, NuclearOption.Networking.Player authorizedPilot)
        {
            if (!AirLaunchReadyForPilot(aircraft, model, goal, piloted, authorizedPilot)) return null;
            TrackStoreCard card=TrackStoreCard.For(model);
            GameObject prefab=StoreDrill.VisualPrefab(model);
            GameObject holder=null;
            try
            {
                holder=new GameObject((piloted ? "Undertow.Air." : "Undertow.AI.")+model+"."+trackId);
                if (card.Motion.Kind != OrdnanceKind.DepthCharge) holder.transform.SetParent(aircraft.transform,false);
                TorpedoRun run=holder.AddComponent<TorpedoRun>();
                run.sender=aircraft;
                run.strategicOwner=aircraft.persistentID;
                run.senderHq=aircraft.NetworkHQ;
                run.launchOperator=piloted ? aircraft.Player : null;
                run.card=card;
                run.Model=model;
                run.TrackId=trackId;
                run.TrackLabel=label ?? model;
                run.aiPicture=SidePicture(aircraft);
                if (!piloted && goal.y < 0) run.explicitTriggerDepthM=-goal.y;
                run.marker=goal;
                run.started=Time.time;
                run.acceptedFrame=Time.frameCount;
                run.start=GlobalPositionExtensions.ToGlobalPosition(releaseLocal);
                run.visual=Instantiate(prefab,holder.transform,false);
                run.HasVisual=run.visual!=null;
                if (run.visual) run.visual.transform.position=releaseLocal;
                Vector3 forward=releaseForward.sqrMagnitude>1e-4f ? releaseForward : aircraft.transform.forward;
                Vector3 velocity=aircraft.rb ? aircraft.rb.linearVelocity : Vector3.zero;
                var drop=!piloted && card.Motion.Kind==OrdnanceKind.DepthCharge ?
                    OrdnanceMotion.FromBallisticDrop(card.Motion,run.start.AsVector3(),velocity-Vector3.up*2.45f,AirDropDrag(model,run.start.y)) :
                    OrdnanceMotion.FromRelease(card.Motion,run.start.AsVector3(),forward,velocity,goal.AsVector3(),
                    aircraft.definition && HeavyTorpedoRack.Carrier(aircraft.definition.jsonKey));
                drop.GlideKit=drop.AirLight && model=="LT-324G" && drop.HorizontalDistance(goal.AsVector3())>700f;
                run.Fly(drop);
                return run;
            }
            catch (Exception e)
            {
                if (holder) Destroy(holder);
                if (UndertowPlugin.Log!=null) UndertowPlugin.Log.LogWarning("Undertow AI "+model+" drop from "+aircraft.name+": "+e.Message);
                return null;
            }
        }

        // ---------------------------------------------------------------- leaving the opening

        /// <summary>Behind its opening, not yet to be seen.</summary>
        private void Stow()
        {
            if (!visual) return;
            visual.transform.position=GlobalPositionExtensions.ToLocalPosition(start);
            if (explicitHatch) visual.SetActive(false);
        }

        /// <summary>The opening is clear: out along the tube's bore, or straight up out of a cell.</summary>
        private void LeaveBoat()
        {
            // A contact can disappear during the opening animation after the initial server check.
            if (pendingAiTarget != null && (!Undertow.AI.SubmarineTacticalAI.HostileVessel(pendingAiTarget) ||
                owner && owner.Fortress && (owner.ManualHelm || owner.Fortress.Dead || pendingAiTarget.Coasting ||
                !Boss.K99BBossAI.Submerged(owner.Surfaced,owner.Depth))))
            {
                Finish(false);
                return;
            }
            pendingAiTarget = null;
            bool surface = !ReferenceEquals(surfaceCell, null);
            if (surface && (!surfaceCell || !surfaceCell.gameObject.activeInHierarchy || !surfaceCell.IsChildOf(sender.transform) ||
                AcousticDriver.IsShipDeadOrDisabled(sender as Ship)))
            {
                Finish(false);
                return;
            }
            if (pendingRound != null) pendingRound.Resolve(true);
            Vector3 origin=surface ? surfaceCell.position : GlobalPositionExtensions.ToLocalPosition(start);
            Vector3 direction=owner ? owner.transform.forward : Vector3.forward;
            string group=fittingGroup ?? (verticalExit ? "VLS" : "Tube");
            if (owner && owner.Fortress && !verticalExit && group=="Tube")
            {
                var mouth=owner.Fortress.Planes.Mouth(TubeIndex);
                origin=mouth.position;
                direction=mouth.forward;
            }
            else if (owner && owner.Fittings!=null)
            {
                // the boat has moved on while the opening cleared
                Vector3 at;
                if (owner.Fittings.Pivot(group,TubeIndex,out at)) origin=at;
                // a tube fires along its bore: level, ahead, canted outward on a flank tube. Never the shutter's normal.
                if (!verticalExit && group=="Tube") owner.Fittings.TryGetTubeLaunchDirection(TubeIndex,out direction);
            }
            if (verticalExit) direction=Vector3.up;
            bool ownBoat = HelmStation.Instance && HelmStation.Instance.Active && HelmStation.Instance.Boat == owner;
            // a stock-backed missile is the real stock missile from inside its open cell on (docs/SPEC.md 9.3)
            if (verticalExit && StockMissileHandoff.Supports(Model) && NetworkSceneSingleton<Spawner>.i && sender && sender.IsServer &&
                TryColdLaunch(origin,ownBoat)) return;
            // a tube weapon starts with its whole length inside the tube; a cell's rises from the cell's mouth (an
            // SLB-36's from 1.8 m down in its open silo)
            Vector3 spawn=verticalExit ? (Model=="SLB-36" ? origin-Vector3.up*StrategicTrajectory.Slb36SiloRecessM : origin)
                : ComputeTubeSpawnPoint(origin,direction,TorpedoUnitFactory.LengthFor(Model));
            Vector3 velocity=sender && sender.rb ? sender.rb.linearVelocity : Vector3.zero;
            Vector3 from=GlobalPositionExtensions.ToGlobalPosition(spawn).AsVector3(), goal=marker.AsVector3();
            start=GlobalPositionExtensions.ToGlobalPosition(spawn);
            OrdnanceMotion flight=verticalExit
                ? OrdnanceMotion.FromCell(card.Motion,from,AcousticModel.Bearing(from.x,from.z,goal.x,goal.z),velocity)
                : OrdnanceMotion.FromTube(card.Motion,from,direction,velocity);
            Fly(flight);
            if (surface) OrdnanceEffects.SurfaceLaunchSound(origin);
            else if (!verticalExit || from.y < -.3f) OrdnanceEffects.LaunchBurst(origin,direction,ownBoat);
            if (verticalExit && from.y < -.3f && (card.Motion.Kind==OrdnanceKind.Ballistic || card.Motion.Kind==OrdnanceKind.RocketTorpedo))
                OrdnanceEffects.ColdLaunchColumn(origin,Mathf.Max(2f,(Datum.origin ? Datum.LocalSeaY : 0f)-origin.y),Model=="SLB-36" ? 1.6f : 1f);
        }

        /// <summary>The real stock missile spawned in the open cell and cold-launched; this run only reports on it from here.</summary>
        private bool TryColdLaunch(Vector3 cellMouth,bool ownBoat)
        {
            Missile spawned;
            if (!StockMissileHandoff.TrySpawnColdLaunch(Model,cellMouth,marker,ResolveTargetUnit(),sender,owner,TrackId,entry,ownBoat,out spawned))
                return false;
            if (visual) { Destroy(visual); visual=null; }
            HandedOff = true;
            Resolved = true;
            if ((!owner || owner.LastTorpedo != this) && (!manualPoint || manualPoint.Latest != this)) Destroy(gameObject);
            else enabled = false;
            return true;
        }

        // ---------------------------------------------------------------- the strategic weapons (docs/SPEC.md 9.4)

        /// <summary>
        /// A Poseidon or an SLB-36 out of its opening on <paramref name="boat"/>: the opening is pulsed, the weapon waits
        /// behind it until it is clear, then leaves as any other run does (a recessed silo or a heavy bow tube).
        /// </summary>
        internal static TorpedoRun BeginStrategic(SubmarinePlatform boat,string model,int slot,string group,GlobalPosition goal,
            Unit targetUnit,int trackId,string label)
        {
            var one=new MirvAimEntry {Point=goal,TargetUnit=targetUnit,TrackId=trackId,Label=label};
            return BeginStrategic(boat,model,slot,group,new MirvAimEntry[] {one},label);
        }

        /// <summary>
        /// The same with one to three aims: the bus flies for their middle and its warheads go one to each (an SLB-36's
        /// multi-target launch, docs/SPEC.md 9.4). A single aim keeps the plain launch's track and unit following.
        /// </summary>
        internal static TorpedoRun BeginStrategic(SubmarinePlatform boat,string model,int slot,string group,MirvAimEntry[] targets,string label)
        {
            MirvAimEntry[] picked=MirvAimEntry.Compact(targets);
            if (picked==null) return null;
            GlobalPosition goal=picked.Length==1 ? picked[0].Point : StrategicTrajectory.AimCentroid(MirvAimEntry.Points(picked));
            Unit targetUnit=picked.Length==1 ? picked[0].TargetUnit : null;
            int trackId=picked.Length==1 ? picked[0].TrackId : 0;
            var card=TrackStoreCard.For(model);
            if (!boat || !boat.Ship || card==null) return null;
            var holder=new GameObject("Undertow."+model+"."+slot);
            holder.transform.SetParent(boat.transform,false);
            var run=holder.AddComponent<TorpedoRun>();
            run.owner=boat;
            run.sender=boat.Ship;
            run.strategicOwner=boat.Ship.persistentID;
            run.launchOperator=SubmarineAssists.Operator(boat.Ship);
            run.card=card;
            run.Model=model;
            run.TubeIndex=slot;
            run.TrackId=trackId;
            run.TrackLabel=label ?? model;
            run.marker=goal;
            run.lockedUnit=targetUnit;
            run.started=Time.time;
            run.acceptedFrame=Time.frameCount;
            run.verticalExit=model=="SLB-36";
            run.fittingGroup=group;
            run.strategic=StrategicWeaponRunner.Attach(run,model);
            if (model=="SLB-36")
            {
                run.aims=picked;
                run.strategic.SetAims(picked);
            }
            run.start=GlobalPositionExtensions.ToGlobalPosition(boat.Ship.transform.position);
            GameObject prefab=StoreDrill.VisualPrefab(model);
            if (prefab)
            {
                run.visual=Instantiate(prefab,holder.transform,false);
                run.HasVisual=run.visual!=null;
            }
            Vector3 origin;
            if (group!=null && boat.Fittings!=null && boat.Fittings.Pivot(group,slot,out origin))
            {
                run.start=GlobalPositionExtensions.ToGlobalPosition(origin);
                run.explicitHatch=true;
                boat.Fittings.Pulse(group,slot);
                run.holdUntil=Time.time+(run.verticalExit ? StrategicTrajectory.Slb36HatchSeconds : TubeHatchSeconds);
            }
            if (run.HasVisual) run.Stow();
            var previous=boat.LastTorpedo;
            boat.LastTorpedo=run;
            if (previous && previous.Resolved && previous!=run) Destroy(previous.gameObject);
            return run;
        }

        /// <summary>
        /// One body the SLB-36 bus lets go (docs/SPEC.md 9.4): its own run and native Missile body, diving from where
        /// the bus split onto its own aim point. <paramref name="origin"/> and <paramref name="velocity"/> are global.
        /// </summary>
        internal static bool BeginMirv(SubmarinePlatform boat,Unit sender,string model,OrdnanceProfile profile,Vector3 origin,Vector3 velocity,
            GlobalPosition target,TorpedoRun bus)
        {
            return BeginMirv(boat,sender,model,profile,origin,velocity,target,bus,null,Vector3.zero);
        }

        /// <summary>
        /// The same, following <paramref name="lockOn"/> (at <paramref name="offset"/> from it, global metres) when its
        /// aim was a unit. A decoy feels the air on its way down (OrdnanceMotion.Decoy).
        /// </summary>
        internal static bool BeginMirv(SubmarinePlatform boat,Unit sender,string model,OrdnanceProfile profile,Vector3 origin,Vector3 velocity,
            GlobalPosition target,TorpedoRun bus,Unit lockOn,Vector3 offset)
        {
            return BeginMirv(boat,sender,model,profile,origin,origin,velocity,target,bus,lockOn,offset);
        }

        /// <summary>
        /// The same, frame-synchronized with the PBV's rigidbody (0.0.24, StrategicTrajectory.ComputeMirvSyncSpawn): the
        /// native body is spawned at <paramref name="spawnOrigin"/> (the socket on the PBV's rigidbody in this physics
        /// step) with <paramref name="velocity"/>, and its motion starts at <paramref name="motionOrigin"/>, where PhysX
        /// carries it by the end of this step; so it never jumps back behind the PBV. Global metres.
        /// </summary>
        internal static bool BeginMirv(SubmarinePlatform boat,Unit sender,string model,OrdnanceProfile profile,Vector3 spawnOrigin,Vector3 motionOrigin,
            Vector3 velocity,GlobalPosition target,TorpedoRun bus,Unit lockOn,Vector3 offset)
        {
            var card=TrackStoreCard.For(model);
            if (card==null || !sender) return false;
            try
            {
                var holder=new GameObject("Undertow."+model);
                holder.transform.SetParent(boat ? boat.transform : null,false);
                var run=holder.AddComponent<TorpedoRun>();
                run.owner=boat;
                run.sender=sender;
            run.strategicOwner=sender.persistentID;
                run.launchOperator=bus ? bus.launchOperator : SubmarineAssists.Operator(sender);
                run.card=card;
                run.Model=model;
                run.TrackId=bus ? bus.TrackId : 0;
                run.TrackLabel=model;
                run.marker=target;
                run.lockedUnit=lockOn;
                run.lockOffset=offset;
                run.started=Time.time;
                run.HasVisual=true;
                run.start=new GlobalPosition(motionOrigin.x,motionOrigin.y,motionOrigin.z);
                run.hasExplicitSpawnOrigin=true;
                run.explicitSpawnOrigin=spawnOrigin;
                run.launchVelocity=velocity;
                GameObject prefab=StoreDrill.VisualPrefab(model);
                if (prefab) run.visual=Instantiate(prefab,holder.transform,false);
                run.Fly(OrdnanceMotion.FromReentry(profile,motionOrigin,velocity,target.AsVector3(),StrategicTrajectory.IsDecoy(model)));
                return true;
            }
            catch (Exception e)
            {
                UndertowPlugin.Log.LogWarning("Undertow "+model+" body: "+e.Message);
                return false;
            }
        }

        /// <summary>The bus has let its bodies go: it is retired (its spent stage tumbles away on every peer).</summary>
        private void RetireBus()
        {
            SplitDone=true;
            HandedOff=true;
            Hush();
            OrdnanceTracker.Unregister(entry);
            if (trail) { trail.Detach(); trail=null; }
            if (body && !body.Detonated) body.Fizzle();
            else if (visual)
            {
                Slb36StageRig rig=visual.GetComponent<Slb36StageRig>();
                if (rig) rig.Retire(motion.Velocity);
                OrdnanceEffects.SpawnSeparatedBooster(visual,visual.transform.position,visual.transform.rotation,motion.Velocity);
                visual=null;
            }
            Resolved=true;
            if ((!owner || owner.LastTorpedo != this) && (!manualPoint || manualPoint.Latest!=this)) Destroy(gameObject);
            else enabled=false;
        }

        /// <summary>
        /// A strategic body's end where it is (docs/SPEC.md 9.4): a live warhead (or Poseidon) detonates, a decoy
        /// fizzles. Reached through the target, terrain, the coast, the end of its fuel, or its interception.
        /// </summary>
        private void StrategicFinish(Vector3 at)
        {
            if (strategicEnded) return;
            strategicEnded=true;
            scored=true;
            Hush();
            OrdnanceTracker.Unregister(entry);
            if (trail) { trail.Detach(); trail=null; }
            bool nuclear=StrategicTrajectory.IsNuclear(Model);
            NuclearEnd=nuclear;
            if (body && !body.Detonated)
            {
                // the body's warhead goes off on every peer (TorpedoEntity.OnWarhead): the nuclear one, or a decoy's pop
                if (Model == "SLB-36") body.Fizzle();
                else body.Explode(at,Vector3.up,false,false);
            }
            else if (!body)
            {
                if (nuclear) NuclearEffects.DetonateNuclear(at,strategicOwner.IsValid ? strategicOwner : (sender ? sender.persistentID : default(PersistentID)),
                    StrategicTrajectory.YieldKilotons(Model),StrategicTrajectory.RaisesTsunami(Model),NuclearEffects.ServerActive());
                else OrdnanceEffects.Pop(at);
            }
            if (visual) visual.SetActive(false);
            Finish(nuclear);
        }

        private void Fly(OrdnanceMotion flight)
        {
            motion=flight;
            SearchMode=orderedSearch ?? (sender is Aircraft && !launchOperator ? TorpedoSearchMode.ExpandingSpiral : TorpedoSearchPattern.For(sender,Model));
            searchDepth=Ocean.WaterColumn.DepthAt;
            launchedAt=Time.time;
            if (sender)
            {
                if (!strategicOwner.IsValid) strategicOwner=sender.persistentID;
                if (!senderHq) senderHq=sender.NetworkHQ;
            }
            InitWireGuide();
            var driver=AcousticDriver.Instance;
            if (driver && driver.World!=null && sender)
            {
                var carrier=driver.CarrierOf(sender);
                var kit=carrier==null ? driver.KitOf(sender) : null;
                side=carrier!=null ? carrier.Side : kit!=null ? kit.Side : driver.SideFor(sender.NetworkHQ);
            }
            entry=OrdnanceTracker.Register(this,Model,side,sender ? sender.NetworkHQ : null);
            // a native Missile carries it when the game can spawn one: it shows, sounds and collides on every peer
            if (TrySpawnBody())
            {
                if (visual) { Destroy(visual); visual=null; }
                // a live warhead goes off even when it is shot down (salvage fuze, docs/SPEC.md 9.4)
                if (StrategicTrajectory.IsNuclear(Model)) body.ArmWarhead();
                // where it is going is closed to its own side: Poseidon (2 Mt) as it leaves the boat, the SLB-36 (its
                // 150 kt warheads) as it leaves the silo, each live SLB-36/M as it is let go
                if (Model=="Poseidon") RegisterExclusionZone(marker,StrategicTrajectory.PoseidonYieldKt);
                else if (Model=="SLB-36") RegisterAimZones();
                else if (Model=="SLB-36/M") RegisterExclusionZone(marker,StrategicTrajectory.Slb36RvYieldKt);
                else if (DepthChargeShock.IsNuclearDepthBomb(Model)) RegisterExclusionZoneRadius(marker,DepthChargeShock.NuclearLethalRadiusM);
                PresentEntry();
                return;
            }
            if (!visual) return;
            visual.SetActive(true);
            var profile=card.Motion;
            if (profile.Kind==OrdnanceKind.Ballistic)
            {
                trail=OrdnanceEffects.AttachTrail(visual,StockFxProfile.BallisticPiledriver);
                if (Model=="SLB-36")
                {
                    wake=StoreWake.Attach(visual,false);
                    Slb36StageRig plainRig=Slb36StageRig.Attach(visual,trail);
                    if (plainRig) plainRig.MarkDriven();
                }
                Present();
                return;
            }
            // bubbles wherever it is in the water; a torpedo turns its propellers, a rocket carries flame and smoke
            wake=StoreWake.Attach(visual,profile.Kind==OrdnanceKind.Supercavitating);
            if (profile.Kind==OrdnanceKind.Torpedo) spinner=OrdnanceEffects.AttachPropeller(visual);
            if (profile.IsMissile) trail=OrdnanceEffects.AttachTrail(visual, OrdnanceEffects.PropulsionProfile(Model));
            if (profile.Kind==OrdnanceKind.Torpedo || profile.Kind==OrdnanceKind.Supercavitating)
                running=OrdnanceEffects.AttachTorpedoAudio(visual,profile.Kind==OrdnanceKind.Supercavitating);
            if (running && Model=="Poseidon") running.BindLoop(RefitMedia.PoseidonDriveFile,RefitMedia.PoseidonDriveGain,60f,2600f);
            Present();
            // Surface / deck launch of a stock-backed missile hands off immediately to the real vanilla Missile.
            if (!motion.Underwater && motion.Ignited && StockMissileHandoff.Supports(Model) && TryHandOffToStock(Local(motion.Position))) return;
        }

        private Unit defenceLock;
        internal bool HasLivePayload
        {
            get { return !PbvDecoyActive && StrategicWeaponRunner.LivePayload(Model, strategic ? strategic.ReleasedCount : 0); }
        }

        internal void AirIntercept(TorpedoEntity entity)
        {
            if (entity != body || Resolved || scored) return;
            NuclearEnd = HasLivePayload;
            Intercepted = scored = strategicEnded = true;
            StoppedByModel = "Air defence";
            Finish(false); // Missile.Detonate owns the one replicated warhead event.
        }

        private Vector3 AimVelocity
        {
            get { return homing && homing.rb ? homing.rb.linearVelocity : Vector3.zero; }
        }

        // Spawn commits its own initial aim immediately after preparing the same signature and target as a step.
        private Unit PresentBody(TorpedoEntity entity, Vector3 local, bool initial = false)
        {
            entity.Signature(local, motion.Velocity.magnitude, !motion.EnteredWater);
            Unit target = lockedUnit && !lockedUnit.disabled ? lockedUnit : homing;
            if (!target && !PbvDecoyActive) target = defenceLock;
            if (!initial) entity.Aim(CurrentAimpoint, AimVelocity, target);
            return target;
        }

        private Unit ResolveTargetUnit(bool trackOnly = false)
        {
            if (homing && Eligible(homing)) return homing;
            if (TrackId > 0)
            {
                AcousticDriver driver = AcousticDriver.Instance;
                AcousticCarrier carrier = driver && owner && owner.Ship ? driver.CarrierOf(owner.Ship) : null;
                TrackPicture picture = carrier != null && carrier.Own != null ? carrier.Own : aiPicture;
                Track track = picture != null ? picture.Find(TrackId) : null;
                if (track != null && !track.Empty && !track.Dropped && track.TruthId != 0 && driver != null)
                {
                    if (track.TruthId > 0)
                    {
                        for (int i = 0; i < driver.Carriers.Count; i++)
                        {
                            AcousticCarrier c = driver.Carriers[i];
                            if (c != null && c.Source != null && c.Source.Id == track.TruthId && Eligible(c.Unit))
                                return c.Unit;
                        }
                    }
                    else if (UnitRegistry.allUnits != null)
                    {
                        int absId = -track.TruthId;
                        for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
                        {
                            Unit u = UnitRegistry.allUnits[i];
                            if (u && Math.Abs(u.GetInstanceID()) == absId && Eligible(u)) return u;
                        }
                    }
                }
            }
            // Map-pin launch of a stock-backed missile: lock the closest hostile unit near the pin so optical/IR seekers engage immediately.
            if (!trackOnly && sender && sender.NetworkHQ && UnitRegistry.allUnits != null)
            {
                bool air = Model == "IRM-S2U";
                bool allowGround = Model == "AGM-99";
                float best = 2500f * 2500f;
                Unit pick = null;
                for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
                {
                    Unit u = UnitRegistry.allUnits[i];
                    if (!u || u == sender || u.disabled || !u.NetworkHQ || u.NetworkHQ == sender.NetworkHQ) continue;
                    if (air ? !(u is Aircraft) : allowGround ? (u is Aircraft || u is Missile) : !(u is Ship)) continue;
                    if (u is Ship && u.GlobalPosition().y < -5f) continue;
                    GlobalPosition gp = u.GlobalPosition();
                    float dx = gp.x - marker.x, dz = gp.z - marker.z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 >= best) continue;
                    best = d2;
                    pick = u;
                }
                if (pick) return pick;
            }
            return null;
        }

        private bool TryHandOffToStock(Vector3 breachLocal)
        {
            Missile spawned;
            if (!StockMissileHandoff.TryHandOff(Model, breachLocal, marker, ResolveTargetUnit(), sender, owner, TrackId, entry, out spawned))
                return false;
            StopListening();
            Hush();
            OrdnanceTracker.Unregister(entry);
            if (trail) trail.Detach();
            if (visual) Destroy(visual);
            HandedOff = true;
            Resolved = true;
            if ((!owner || owner.LastTorpedo != this) && (!manualPoint || manualPoint.Latest != this)) Destroy(gameObject);
            else enabled = false;
            return true;
        }

        internal static Vector3 Local(Vector3 global)
        {
            return GlobalPositionExtensions.ToLocalPosition(new GlobalPosition(global.x,global.y,global.z));
        }

        /// <summary>The model where the weapon is, nose along its way, rolled into its turn; its effects at its speed.</summary>
        private void Present()
        {
            PresentEntry();
            if (!visual) return;
            visual.transform.position=Local(motion.Position);
            visual.transform.rotation=Attitude();
            var profile=card.Motion;
            bool swims=motion.Phase==OrdnanceMotion.Stage.Run || motion.Phase==OrdnanceMotion.Stage.Terminal || motion.Phase==OrdnanceMotion.Stage.Tube;
            float cruise=motion.Phase==OrdnanceMotion.Stage.Terminal ? profile.TerminalSpeed :
                swims ? profile.CruiseSpeed : Mathf.Max(1f,profile.AscentSpeed>0f ? profile.AscentSpeed : profile.CruiseSpeed);
            if (wake)
            {
                wake.Drive(motion.AirLight && !motion.Underwater ? 0f : motion.Speed,cruise);
                // the booster flash gives way to the cavity once the rocket has run it up
                if (profile.Kind==OrdnanceKind.Supercavitating)
                    wake.SetAcceleration(motion.Phase==OrdnanceMotion.Stage.Run ? motion.AccelFraction : 0f);
            }
            if (spinner)
            {
                // the shafts stand still out of the water
                if (motion.Underwater) spinner.SetSpeed(motion.Speed,cruise);
                else spinner.Halt();
            }
            if (running) running.Drive(motion.Underwater,motion.Speed,cruise);
            if (trail) trail.Burn(motion.Ignited && (motion.Phase==OrdnanceMotion.Stage.Flight ||
                (motion.Phase==OrdnanceMotion.Stage.BallisticBoost && !(Model=="SLB-36" && motion.Stage2Separated)) ||
                (motion.Phase==OrdnanceMotion.Stage.BallisticReentry && motion.Y>20.0)));
        }

        /// <summary>What the displays know of it: where it is, how it moves, whether it is heard.</summary>
        private void PresentEntry()
        {
            if (entry==null || motion==null) return;
            entry.X=motion.X; entry.Y=motion.Y; entry.Z=motion.Z;
            entry.Velocity=motion.Velocity; entry.SpeedMps=motion.Speed; entry.HeadingDeg=motion.YawDeg;
            entry.IsMissile=motion.Flying;
            entry.IsTorpedo=source!=null;
            entry.Source=source;
            entry.BackingUnit=body ? body.Missile : null;
        }

        /// <summary>Nose along its way, rolled into its turn.</summary>
        private Quaternion Attitude()
        {
            Vector3 forward=motion.Forward, up=motion.Up;
            if (forward.sqrMagnitude<1e-6f) forward=Vector3.forward;
            if (up.sqrMagnitude<1e-6f || Vector3.Cross(forward,up).sqrMagnitude<1e-6f) up=Vector3.up;
            return Quaternion.LookRotation(forward,up)*Quaternion.AngleAxis(-motion.BankDeg,Vector3.forward);
        }

        // ---------------------------------------------------------------- the native body (docs/SPEC.md 8.4)

        /// <summary>A native Missile body for the run, spawned on the server through the stock Spawner.</summary>
        private bool TrySpawnBody()
        {
            if (body || bodyMode || motion==null || !sender || !sender.IsServer || StockMissileHandoff.Supports(Model)) return false;
            // a countermeasure's native body (0.0.28) is flown by its CountermeasureEntity, never by a run
            if (CountermeasureSpecs.IsCountermeasure(Model)) return false;
            MissileDefinition definition=TorpedoUnitFactory.DefinitionFor(Model);
            Spawner spawner=NetworkSceneSingleton<Spawner>.i;
            if (!definition || !spawner) return false;
            Missile spawned=null;
            try
            {
                // an ejected re-entry body appears on its socket of the PBV's rigidbody as it is in this physics step
                // (0.0.24), not where its motion will be by the end of the step
                Vector3 at=Local(hasExplicitSpawnOrigin ? explicitSpawnOrigin : motion.Position);
                Vector3 velocity=hasExplicitSpawnOrigin ? launchVelocity : motion.Velocity;
                spawned=spawner.SpawnMissile(definition,at,Attitude(),velocity,null,sender);
                if (!spawned) return false;
                TorpedoEntity entity=spawned.GetComponent<TorpedoEntity>();
                if (entity==null) { spawned.Detonate(Vector3.up,false,false); return false; }
                body=entity;
                bodyMode=true;
                entity.Launch(this,sender,velocity);
                if (TorpedoUnitFactory.SpecFor(Model).RadarSize > 0f)
                {
                    defenceLock = ResolveTargetUnit(true);
                    if (!defenceLock && aims != null)
                        foreach (var aim in aims)
                            if (aim.TargetUnit && !aim.TargetUnit.disabled) { defenceLock = aim.TargetUnit; break; }
                }
                Unit target = PresentBody(entity, at, true);
                entity.Aim(CurrentAimpoint, AimVelocity, target);
                return true;
            }
            catch (Exception e)
            {
                UndertowPlugin.Log.LogWarning("Undertow "+Model+" body: "+e.Message);
                body=null;
                bodyMode=false;
                return false;
            }
        }

        /// <summary>
        /// One physics step of the body on the server: the same guidance, integrator, acoustics and endings as the
        /// plain run, with the rigidbody carried to the integrator's point so it collides with everything solid.
        /// </summary>
        internal void BodyStep(TorpedoEntity entity,float dt)
        {
            if (entity!=body || Resolved || scored || motion==null || card==null || dt<=0f) return;
            if (!Datum.origin || (!sender && (!IsDepthChargeModel || !senderHq))) { Finish(false); return; }
            TickWireGuide(dt);
            Vector3 goal=Guide();
            bool aground=Sound();
            bool wasSinking=motion.Phase==OrdnanceMotion.Stage.Sink;
            Vector3 prevLocal=Local(motion.Position);
            motion.Step(dt,goal,floorY);
            WaterEntry(ref aground);
            Vector3 currLocal=Local(motion.Position);
            Radiate();
            PresentEntry();
            PresentBody(body, currLocal);
            body.DriveBody(currLocal,Attitude(),dt);
            if (StageEvents(currLocal,dt)) return;
            if (TickSpreadPod(currLocal)) return;

            var phase=motion.Phase;
            bool isDepthCharge = card.Motion.Kind == OrdnanceKind.DepthCharge;
            bool armed=!isDepthCharge && (phase==OrdnanceMotion.Stage.Run || phase==OrdnanceMotion.Stage.Terminal || phase==OrdnanceMotion.Stage.Flight || phase==OrdnanceMotion.Stage.Sink);
            if (armed && motion.Elapsed>=1.0f)
            {
                Unit physUnit;
                UnitPart physPart;
                Vector3 physPoint, physNormal;
                // the hull contact the rigidbody may not register in time, and the under-keel influence fuse
                if (TryPhysicalHit(prevLocal,currLocal,out physUnit,out physPart,out physPoint,out physNormal))
                {
                    body.DetonatePhysical(physPoint,physNormal,physUnit,physPart,true,false);
                    return;
                }
            }
            if (phase==OrdnanceMotion.Stage.Sink)
            {
                if (card.Motion.Kind==OrdnanceKind.DepthCharge) { TickDepthChargeSink(); return; }
                if (!wasSinking || float.IsNaN(fuseY)) fuseY=FuseDepth();
                if (motion.Y<=fuseY || motion.Y<=floorY+.05f) Arrive();
                else if (Time.time-launchedAt>card.EnduranceSeconds) Finish(false);
                return;
            }
            EndOfRun(goal,dt,aground);
        }

        /// <summary>
        /// What happens between steps on the server, body or not (docs/SPEC.md 9.2-9.4): the booster separates, the
        /// payload's active pings, the bus split, a re-entry body's impact. True when the run has ended here.
        /// </summary>
        private bool StageEvents(Vector3 currLocal,float dt)
        {
            if (motion.SeparatedNow && !body && visual) SeparateVisual();
            if (!body && motion.AirLight && motion.Phase==OrdnanceMotion.Stage.Parachute && visual && !chute)
            {
                if (Model=="LT-324G" && !wingless) SwapToWinglessVisual();
                float tail,radius;
                OrdnanceEffects.Measure(visual,out tail,out radius);
                chute=OrdnanceEffects.AttachParachute(visual.transform,tail);
            }
            if (motion.EnteredWaterNow && chute)
            {
                chute.CutAndDetach(Local(motion.EntryPoint));
                chute=null;
            }
            // a rocket torpedo's payload only searches once it is down in the water (not on its way up from a tube)
            bool rocket=card.Motion.Kind==OrdnanceKind.RocketTorpedo;
            bool seekerWet=motion.Underwater && (!rocket || motion.Phase==OrdnanceMotion.Stage.Terminal);
            if (!SeekerBurned && ShouldEmitSeekerPing(Model,seekerWet,ActiveSearching,homing!=null,Time.time-launchedAt))
            {
                if (float.IsNegativeInfinity(nextPing)) nextPing=Time.time;
                if (Time.time>=nextPing)
                {
                    nextPing=Time.time+ActivePingInterval;
                    // the body pings on every peer itself; the plain run pings here
                    if (!body) RefitMedia.PlayTorpedoPing(currLocal);
                    // the active ping is a loud transient every sonar in reach hears, enemy boats included
                    if (source!=null && sourceWorld!=null)
                        sourceWorld.Emit(source,Mathf.Max(0f,ActivePingLevel-source.Level),.6f,false,"active ping");
                }
            }
            if (strategic!=null && Model=="SLB-36" && motion.Phase==OrdnanceMotion.Stage.BallisticBoost)
            {
                // the stages and the fairing come off at the simulation's own moments, on the visual every peer sees
                Slb36StageRig rig=StageRig();
                if (rig) rig.MarkDriven();
                if (motion.Stage1SeparatedNow && rig) rig.SeparateStage1(motion.Velocity,trail);
                if (motion.Stage2SeparatedNow)
                {
                    if (rig) rig.SeparateStage2AndFairing(motion.Velocity,trail);
                    if (trail) trail.Burn(false);
                }
                if (motion.Dispensing)
                {
                    // one body off its socket every 0.75 s, each ahead of the PBV's nose, while it glides on across the apogee
                    bool all=strategic.StepDispense(owner,sender,motion,marker,rig,dt);
                    // the arc is running out before the PBV is empty: whatever is left goes at once
                    if (!all && Slb36DispenseOverdue(motion.LoftProgress,(float)motion.Y))
                    {
                        strategic.Split(owner,sender,motion,marker,rig,dt);
                        all=true;
                    }
                    // empty: the PBV is not retired in space, it flies on down as a fourth decoy (0.0.23)
                    if (all && !EnterPbvDecoyReentry(rig))
                    {
                        RetireBus();
                        return true;
                    }
                }
            }
            if (motion.ImpactedNow && StrategicTrajectory.IsStrategic(Model))
            {
                StrategicFinish(currLocal);
                return true;
            }
            return false;
        }

        /// <summary>
        /// The PBV has let all six bodies go (0.0.23): it is not retired in space. Its run goes on, its motion turns from
        /// its boost arc onto its own re-entry curve from exactly where it is at exactly its velocity, onto a point 480 m
        /// behind the middle of the aims; its native body stays alive (radar size 2.5) to draw the enemy's interceptors;
        /// its visual tumbles and burns up below 28 km (0.0.25). False when it is not on its boost arc any more.
        /// </summary>
        private bool EnterPbvDecoyReentry(Slb36StageRig rig)
        {
            if (motion==null || PbvDecoyActive) return PbvDecoyActive;
            GlobalPosition aim=StrategicTrajectory.PbvDecoyAimpoint(marker,motion.YawDeg);
            if (!motion.BeginPbvDecoyReentry(aim.AsVector3())) return false;
            pbvDecoyAim=aim;
            SplitDone=true;
            PbvDecoyActive=true;
            if (rig) rig.EnterDecoyReentry();
            return true;
        }

        /// <summary>The PBV has run out of arc (90 % of it, or under 1.5 km on a short shot) with bodies still aboard (pure).</summary>
        internal static bool Slb36DispenseOverdue(float loftProgress,float heightM)
        {
            return loftProgress>=.9f || (loftProgress>.5f && heightM<1500f);
        }

        /// <summary>The SLB-36's stage rig: on its native body's visual, or on the plain visual.</summary>
        private Slb36StageRig StageRig()
        {
            if (body) return body.StageRig;
            return visual ? visual.GetComponent<Slb36StageRig>() : null;
        }

        /// <summary>
        /// Every distinct aim of an SLB-36 is closed to its own side as it leaves the silo: one native 150 kt red
        /// exclusion zone per aim point (one to three rings on the map).
        /// </summary>
        private void RegisterAimZones()
        {
            if (aims==null || aims.Length==0) { RegisterExclusionZone(marker,StrategicTrajectory.Slb36RvYieldKt); return; }
            var done=new System.Collections.Generic.List<GlobalPosition>();
            for (int i=0;i<aims.Length;i++)
            {
                GlobalPosition at=aims[i].CurrentPoint();
                bool seen=false;
                for (int k=0;k<done.Count;k++) if (MirvTargetQueue.HorizontalDistance(done[k],at)<50f) { seen=true; break; }
                if (seen) continue;
                done.Add(at);
                RegisterExclusionZone(at,StrategicTrajectory.Slb36RvYieldKt);
            }
        }

        /// <summary>The end of a guided run: at its goal (never while a payload is still searching), aground, or out of fuel.</summary>
        internal static float RunAge(bool airLight,float now,float launch,float entry)
        {
            return !airLight ? now-launch : entry<0 ? 0 : now-entry;
        }

        private bool EndOfRun(Vector3 goal,float dt,bool aground)
        {
            var profile=card.Motion;
            var phase=motion.Phase;
            // seduced: it goes off against the decoy once inside the decoy's detonation radius (Core 0.0.27)
            if (homingDecoy && Vector3.Distance(motion.Position,homingDecoy.Position)<=CountermeasureLogic.DecoyDetonationRadiusM)
            { DecoyEnd(); return true; }
            bool searching=InActiveSearch(profile,phase,homing!=null || homingDecoy!=null);
            bool ballistic=phase==OrdnanceMotion.Stage.BallisticBoost || phase==OrdnanceMotion.Stage.BallisticReentry;
            bool guided=!searching && !ballistic && (phase==OrdnanceMotion.Stage.Run || phase==OrdnanceMotion.Stage.Terminal || phase==OrdnanceMotion.Stage.Flight);
            if (guided)
            {
                float distance=profile.Kind==OrdnanceKind.AirDefence ? motion.Distance(goal) : motion.HorizontalDistance(goal);
                if (Arrived(distance,closest,motion.Speed,dt,profile.TurnRadius))
                {
                    // a seduced seeker "arrives" at the decoy, never at a hull
                    if (homingDecoy) DecoyEnd(); else Arrive();
                    return true;
                }
                closest=Mathf.Min(closest,distance);
            }
            else if (searching) closest=float.PositiveInfinity;
            // a ballistic body flies an arc ~10 km high: its way is not measured against the card's ground range
            float maxRunTime = profile.Kind == OrdnanceKind.DepthCharge ? Mathf.Max(card.EnduranceSeconds, 120f) : card.EnduranceSeconds;
            float age=RunAge(motion.AirLight,Time.time,launchedAt,waterEntryAt);
            bool spent=motion.AirLight || profile.Kind==OrdnanceKind.RocketTorpedo
                ? SearchSpent(motion,card,age)
                : age>maxRunTime || (profile.Kind!=OrdnanceKind.Ballistic && profile.Kind!=OrdnanceKind.DepthCharge &&
                    motion.Travelled>1.25f*card.RangeMetres+800f);
            if (aground || spent)
            {
                // a strategic weapon goes off where it runs aground or runs out (docs/SPEC.md 9.4); the PBV decoy fizzles
                if (StrategicTrajectory.IsStrategic(Model) && (Model!="SLB-36" || PbvDecoyActive)) StrategicFinish(Local(motion.Position));
                else Finish(false);
                return true;
            }
            return false;
        }

        /// <summary>The plain run's visual drops its booster and hangs its payload under the drogue (docs/SPEC.md 9.2).</summary>
        private void SeparateVisual()
        {
            if (trail) { trail.Detach(); trail=null; }
            OrdnanceEffects.SpawnSeparatedBooster(visual,visual.transform.position,visual.transform.rotation,motion.Velocity);
            visual=null; wake=null; spinner=null; running=null;
            GameObject prefab=StoreDrill.VisualPrefab(PayloadModel(Model));
            if (!prefab) return;
            visual=Instantiate(prefab,transform,false);
            visual.SetActive(true);
            foreach (var col in visual.GetComponentsInChildren<Collider>(true)) Destroy(col);
            spinner=OrdnanceEffects.AttachPropeller(visual);
            if (spinner) spinner.Halt();
            float tail,radius;
            OrdnanceEffects.Measure(visual,out tail,out radius);
            chute=OrdnanceEffects.AttachParachute(visual.transform,tail);
            Present();
        }

        /// <summary>The plain run's air-dropped LT-324G becomes the clean wingless LT-324 in the water.</summary>
        private void SwapToWinglessVisual()
        {
            GameObject prefab=StoreDrill.VisualPrefab(UnderwaterVisualModel(Model));
            if (!prefab) return;
            if (chute) { chute.CutAndDetach(Local(motion.EntryPoint)); chute=null; }
            Destroy(visual);
            wingless=true;
            visual=null; wake=null; spinner=null; running=null;
            visual=Instantiate(prefab,transform,false);
            visual.SetActive(true);
            foreach (var col in visual.GetComponentsInChildren<Collider>(true)) Destroy(col);
            spinner=OrdnanceEffects.AttachPropeller(visual);
            running=OrdnanceEffects.AttachTorpedoAudio(visual,false);
            wake=StoreWake.Attach(visual,false);
            Present();
        }

        /// <summary>
        /// The body has touched something solid. Returns true ONLY when the contact is intentionally held/suppressed
        /// (e.g., DCB-N15 resting on the seabed inside its 8 s safe-escape window) so <see cref="TorpedoEntity.DetonatePhysical"/>
        /// does not execute its generic detonation fallback.
        /// </summary>
        private float CurrentWaterDepthAt(Vector3 globalPos)
        {
            if (Ocean.WaterColumn.Ready)
            {
                float liveDepth = Ocean.WaterColumn.DepthAt(globalPos.x, globalPos.z);
                if (!float.IsNaN(liveDepth) && !float.IsInfinity(liveDepth))
                {
                    waterDepth = liveDepth;
                    return liveDepth;
                }
            }
            if (Datum.origin)
            {
                Vector3 local = Local(globalPos);
                RaycastHit ground;
                if (Physics.Raycast(new Vector3(local.x, Datum.LocalSeaY + 2500f, local.z), Vector3.down, out ground, 4000f,
                    PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                {
                    float rayDepth = Datum.LocalSeaY - ground.point.y;
                    waterDepth = rayDepth;
                    return rayDepth;
                }
                return float.PositiveInfinity;
            }
            return waterDepth;
        }

        internal bool BodyContact(TorpedoEntity entity,Unit struck,UnitPart part,Vector3 at,Vector3 normal,bool hitArmor,bool hitTerrain)
        {
            if (entity!=body || Resolved || scored) return false;
            bool sinking = motion != null && motion.Phase == OrdnanceMotion.Stage.Sink;
            float contactDepth = Datum.origin ? CurrentWaterDepthAt(GlobalPositionExtensions.ToGlobalPosition(at).AsVector3()) : waterDepth;
            bool overWater = !DepthChargeShock.IsDryLandEntry(contactDepth) && !(hitTerrain && Datum.origin && at.y >= Datum.LocalSeaY - 1.0f);
            if (DepthChargeShock.IsNuclearDepthBomb(Model))
            {
                var action = DepthChargeShock.EvaluateNuclearDepthBombContact(sinking && overWater, sinking ? motion.PhaseTime : 0f);
                if (action == DepthChargeShock.NuclearDepthContactAction.IgnoreHoldForSafeEscape) return true;
                if (action == DepthChargeShock.NuclearDepthContactAction.DetonateWave) { FinishDepthChargeWave(); return false; }
                body.Fizzle();
                Finish(false);
                return false;
            }
            if (IsDepthChargeModel)
            {
                bool hitHostile = struck && Eligible(struck);
                bool hitFriendlyOrStructure = !hitTerrain && !hitHostile && (struck != null || hitArmor);
                var action = DepthChargeShock.EvaluateConventionalDepthChargeContact(sinking, overWater, hitHostile, hitTerrain, hitFriendlyOrStructure);
                if (action == DepthChargeShock.DepthChargeContactAction.Ignore) return true;
                if (action == DepthChargeShock.DepthChargeContactAction.DetonateWave)
                {
                    FinishDepthChargeWave(at, hitHostile);
                    return false;
                }
                body.Fizzle();
                Finish(false);
                return false;
            }
            if (StrategicTrajectory.IsStrategic(Model) && (Model!="SLB-36" || PbvDecoyActive)) { StrategicFinish(at); return false; }
            if (struck && Eligible(struck)) { ArriveAt(struck,part,at,normal,true); return false; }
            // terrain, a friendly hull after the clearance, a structure: it goes off where it is, nothing is scored
            if (Model == "SLB-36") body.Fizzle();
            else body.Explode(at,normal,hitArmor,hitTerrain);
            Finish(false);
            return false;
        }

        /// <summary>The body is gone (destroyed by the game, or by a blast that set it off) before the run ended.</summary>
        internal void BodyGone(TorpedoEntity entity)
        {
            if (entity!=body) return;
            bool salvage=!Resolved && !scored && !strategicEnded && StrategicTrajectory.IsNuclear(Model) && !entity.Detonated && motion!=null;
            float currentDepth = motion != null ? CurrentWaterDepthAt(motion.Position) : waterDepth;
            bool sinking = motion != null && motion.Phase == OrdnanceMotion.Stage.Sink && !DepthChargeShock.IsDryLandEntry(currentDepth);
            bool sympatheticDepth = DepthChargeShock.ShouldSympatheticDetonateOnBodyLost(
                IsDepthChargeModel, DepthChargeShock.IsNuclearDepthBomb(Model),
                sinking, sinking ? motion.PhaseTime : 0f, Resolved || scored, entity.Detonated);
            body=null;
            if (entry!=null) entry.BackingUnit=null;
            // a live warhead whose body is destroyed without going off still goes off where it was (salvage fuze)
            if (salvage && this) { StrategicFinish(Local(motion.Position)); return; }
            if (sympatheticDepth && this) { FinishDepthChargeWave(); return; }
            if (!Resolved && !scored && this) Finish(false);
        }

        // ---------------------------------------------------------------- where it is going

        private bool Eligible(Unit unit)
        {
            FactionHQ hq = ActiveSenderHq;
            return unit && unit!=sender && !unit.disabled && unit.IsServer && unit.NetworkHQ && hq &&
                unit.NetworkHQ!=hq && (Model=="IRM-S2U" ? unit is Aircraft : unit is Ship);
        }

        /// <summary>
        /// Midcourse: the launching boat's track is followed while it lasts. Terminal: the weapon's own seeker takes
        /// the nearest thing of the other side ahead of it and inside its reach, and from then on steers for that.
        /// </summary>
        internal bool SeekerBurned {get;private set;}
        Vector3 blindCourse;
        internal bool AcousticHoming
        {
            get
            {
                if(SeekerBurned || !IsLiveUnderwaterTorpedo) return false;
                var kind=CountermeasureLogic.SeekerKindOf(Model);
                return kind==TorpedoSeekerKind.Passive || kind==TorpedoSeekerKind.ActivePassive;
            }
        }
        internal void ShockPulse(Ship senderShip,bool destroy)
        {
            if(!AcousticHoming) return;
            if(destroy) {InterceptByHardKill("K99B-PULSE",senderShip,Local(motion.Position));return;}
            SeekerBurned=true;
            homing=lockedUnit=defenceLock=null;homingDecoy=null;closest=float.PositiveInfinity;
            ClearWireRun();WireGuide=null;
            var ahead=motion.Velocity;ahead.y=0;
            blindCourse=Quaternion.AngleAxis(32,Vector3.up)*(ahead.sqrMagnitude>.01f?ahead.normalized:Vector3.forward);
        }
        private Vector3 Guide()
        {
            if(SeekerBurned) return motion.Position+blindCourse*4000;
            var profile=card.Motion;
            if (!profile.Inertial && TrackId>0 && owner && owner.Ship)
            {
                var driver=AcousticDriver.Instance;
                var carrier=driver ? driver.CarrierOf(owner.Ship) : null;
                Track track=carrier!=null && carrier.Own!=null ? carrier.Own.Find(TrackId) : null;
                if (track!=null && !track.Empty && !track.Dropped && Finite(track.X) && Finite(track.Z))
                    marker=new GlobalPosition((float)track.X,marker.y,(float)track.Z);
            }
            else if (!profile.Inertial && TrackId>0 && aiPicture!=null)
            {
                // an AI ship's or aircraft's weapon (0.0.29) follows the track of its side's shared picture
                Track track=aiPicture.Find(TrackId);
                if (track!=null && !track.Empty && !track.Dropped && Finite(track.X) && Finite(track.Z))
                    marker=new GlobalPosition((float)track.X,marker.y,(float)track.Z);
            }
            // a strategic launch at a unit follows that unit wherever it goes
            if (lockedUnit && !lockedUnit.disabled)
            {
                GlobalPosition at=lockedUnit.GlobalPosition();
                marker=new GlobalPosition(at.x+lockOffset.x,at.y,at.z+lockOffset.z);
            }
            // an SLB-36 bus with several aims flies for their middle, wherever their units have gone
            else if (aims!=null && aims.Length>1 && Model=="SLB-36")
            {
                var points=new GlobalPosition[aims.Length];
                for (int i=0;i<aims.Length;i++) points[i]=aims[i].CurrentPoint();
                marker=StrategicTrajectory.AimCentroid(points);
            }
            // the empty PBV comes down on its own point behind the aims
            if (PbvDecoyActive) return pbvDecoyAim.AsVector3();
            bool seeking=profile.SeekerRange>0f && (motion.Phase==OrdnanceMotion.Stage.Run || motion.Phase==OrdnanceMotion.Stage.Terminal ||
                (motion.Phase==OrdnanceMotion.Stage.Flight && profile.Kind!=OrdnanceKind.RocketTorpedo));
            // a seeker pulled onto a decoy holds it while the decoy lives and stays in reach (Core 0.0.27)
            if (homingDecoy && (!homingDecoy.Active || homingDecoy.Consumed || !seeking ||
                Vector3.Distance(motion.Position,homingDecoy.Position)>1.5f*Mathf.Max(profile.SeekerRange,homingDecoy.Spec.EffectRadiusM)))
            { homingDecoy=null; closest=float.PositiveInfinity; }
            else if (!homingDecoy && !ReferenceEquals(homingDecoy,null)) homingDecoy=null;
            if (homing && (!Eligible(homing) || !seeking ||
                motion.HorizontalDistance(homing.GlobalPosition().AsVector3())>1.5f*profile.SeekerRange))
            { homing=null; closest=float.PositiveInfinity; }
            if (seeking && !homing && !homingDecoy && Time.time>=nextSeek)
            {
                nextSeek=Time.time+.25f;
                homing=Acquire(profile.SeekerRange,OmniSeeker(profile,motion.Phase));
                if (homing) closest=float.PositiveInfinity;
            }
            // the other side's decoys are weighed every look, even with a target already held: one in the water now
            // can pull a seeker off the hull it has locked
            if (seeking && !homingDecoy && CountermeasureEntity.Live.Count>0 && Time.time>=nextDecoySeek)
            {
                nextDecoySeek=Time.time+.25f;
                CountermeasureEntity decoy=SeducingDecoy(profile);
                if (decoy)
                {
                    homingDecoy=decoy;
                    homing=null;
                    closest=float.PositiveInfinity;
                }
            }
            Vector3 goal=homingDecoy ? homingDecoy.Position : homing ? homing.GlobalPosition().AsVector3() : marker.AsVector3();
            goal=ApplyWireGoal(goal);
            if (homing || homingDecoy) { searchState=null; lostContact=true; }
            else if (InActiveSearch(profile,motion.Phase,false))
            {
                if(searchState==null)
                {
                    Vector3 bearing=goal-motion.EntryPoint;
                    bearing.y=0;
                    bool aimed=!lostContact && SearchMode==TorpedoSearchMode.SovietSerpentine &&
                        bearing.sqrMagnitude>100 && (aimedSearch || manualPoint || TrackId!=0);
                    searchState=new TorpedoSearchState(SearchMode,lostContact ? motion.Position : motion.EntryPoint,
                        aimed ? bearing : motion.Forward);
                }
                float depth=explicitTriggerDepthM>0
                    ? Mathf.Min(-OrdnanceMotion.RunCeiling-1,Mathf.Max(floorY+3,-explicitTriggerDepthM)) : SafeSearchDepthY(floorY);
                goal=searchState.Step(motion.Position,depth,Ocean.WaterColumn.Ready ? searchDepth : null);
            }
            if (strategic!=null && Model=="Poseidon")
                goal=strategic.ShapePoseidonGoal(motion,goal,start.AsVector3(),waterDepth,homing!=null || homingDecoy!=null);
            return goal;
        }

        /// <summary>
        /// The other side's soft decoy that pulls this seeker hardest now, if one pulls hard enough
        /// (CountermeasureLogic.EvaluateSeekerSeduction): an inertial weapon is never seduced, a wake homer ignores
        /// noise makers, a wire-guided one resists.
        /// </summary>
        private CountermeasureEntity SeducingDecoy(OrdnanceProfile profile)
        {
            TorpedoSeekerKind kind=CountermeasureLogic.SeekerKindOf(Model);
            if (kind==TorpedoSeekerKind.Inertial || motion==null) return null;
            Vector3 here=motion.Position, ahead=motion.Forward;
            ahead.y=0f;
            bool omni=OmniSeeker(profile,motion.Phase) || ahead.sqrMagnitude<1e-4f;
            if (!omni) ahead.Normalize();
            float targetDistance=0f, targetLevel=130f;
            if (homing)
            {
                targetDistance=Vector3.Distance(homing.GlobalPosition().AsVector3(),here);
                targetLevel=TargetSourceLevel(homing);
            }
            bool wire=WireGuide!=null ? WireGuide.WireIntact : (!profile.Inertial && TrackId>0 && owner && owner.Ship && !owner.Ship.disabled);
            FactionHQ mine=sender ? sender.NetworkHQ : null;
            float best=0f;
            CountermeasureEntity pick=null;
            var live=CountermeasureEntity.Live;
            for (int i=0;i<live.Count;i++)
            {
                CountermeasureEntity d=live[i];
                if (!d || !d.Active || d.Consumed || !d.IsSoftDecoy || !d.Underwater) continue;
                if (mine ? d.Hq==mine : d.Side==side) continue;
                Vector3 to=d.Position-here;
                float distance=to.magnitude;
                Vector3 flat=new Vector3(to.x,0f,to.z);
                bool cone=omni || (flat.sqrMagnitude>1e-4f && Vector3.Dot(flat.normalized,ahead)>=CountermeasureLogic.SeekerConeCos);
                float score=CountermeasureLogic.EvaluateSeekerSeduction(kind,d.Spec,distance,targetDistance,d.Spec.SourceLevelDb,targetLevel,wire,cone);
                if (!CountermeasureLogic.ShouldSeduce(score) || score<=best) continue;
                best=score;
                pick=d;
            }
            return pick;
        }

        /// <summary>The radiated level of what the seeker holds, as the acoustic world has it; 130 dB when unknown.</summary>
        private static float TargetSourceLevel(Unit unit)
        {
            var driver=AcousticDriver.Instance;
            var carrier=driver && unit ? driver.CarrierOf(unit) : null;
            if (carrier!=null && carrier.Source!=null && carrier.Source.Level>0f) return carrier.Source.Level;
            return 130f;
        }

        /// <summary>
        /// The seduced torpedo reaches its decoy (Core 0.0.27): it goes off harmlessly against it, the decoy is
        /// spent, and the run counts as diverted by that decoy's model.
        /// </summary>
        private void DecoyEnd()
        {
            CountermeasureEntity decoy=homingDecoy;
            homingDecoy=null;
            Vector3 at=Local(motion.Position);
            scored=true;
            Intercepted=true;
            StoppedByModel=decoy ? decoy.Model : "NM-2";
            InterceptedBy=decoy ? decoy.Launcher : null;
            Hush();
            OrdnanceTracker.Unregister(entry);
            if (body && !body.Detonated) body.Explode(at,Vector3.up,false,false);
            else if (!body) OrdnanceEffects.DetonateUnderwater(at,Vector3.up,false);
            if (decoy) decoy.ConsumeByTorpedo();
            if (visual) visual.SetActive(false);
            Finish(false);
        }

        /// <summary>
        /// A hard-kill interceptor (ATT-16 / ATR-10) has destroyed this torpedo in mid-water (Core 0.0.27). A Poseidon's
        /// warhead still goes off where it is stopped (its salvage fuze); a conventional torpedo blows up there, unscored.
        /// </summary>
        internal bool InterceptByHardKill(string interceptorModel,Unit defender,Vector3 impactLocal)
        {
            if (Resolved || scored || strategicEnded) return false;
            homingDecoy=null;
            Intercepted=true;
            StoppedByModel=interceptorModel;
            InterceptedBy=defender;
            if (Model=="Poseidon")
            {
                StrategicFinish(impactLocal);
                return true;
            }
            scored=true;
            Hush();
            OrdnanceTracker.Unregister(entry);
            if (body && !body.Detonated) body.Explode(impactLocal,Vector3.up,false,false);
            else if (!body) OrdnanceEffects.DetonateUnderwater(impactLocal,Vector3.up,false);
            if (visual) visual.SetActive(false);
            Finish(false);
            return true;
        }

        private Unit Acquire(float reach,bool omni)
        {
            if (!sender.NetworkHQ || UnitRegistry.allUnits==null) return null;
            Vector3 here=motion.Position, ahead=motion.Forward, aim=marker.AsVector3();
            ahead.y=0f;
            float best=float.PositiveInfinity;
            Unit pick=null;
            // a seeker that looks from the air does not find a boat that is under water; a sonar seeker does
            bool fromAir=motion.Flying && Model!="AShM-300T";
            foreach (Unit unit in UnitRegistry.allUnits)
            {
                if (!Eligible(unit)) continue;
                if (fromAir && unit is Ship)
                {
                    var boat=SubmarineRegistry.PlatformOf((Ship)unit);
                    if (boat && !boat.StockTargetable) continue;
                }
                Vector3 at=unit.GlobalPosition().AsVector3();
                Vector3 to=new Vector3(at.x-here.x,0f,at.z-here.z);
                float range=to.magnitude;
                if (range>reach) continue;
                // the seeker looks ahead; right on top of it anything is in view
                if (!omni && range>150f && ahead.sqrMagnitude>1e-4f && Vector3.Dot(to/range,ahead.normalized)<.34f) continue;
                // of several in reach, the one nearest to where the weapon was sent
                float off=(at.x-aim.x)*(at.x-aim.x)+(at.z-aim.z)*(at.z-aim.z);
                if (off>=best) continue;
                best=off;
                pick=unit;
            }
            return pick;
        }

        /// <summary>The seabed under an underwater weapon, twice a second: the lowest it may run, and whether it has run aground.</summary>
        private bool Sound()
        {
            return Sound(false);
        }

        /// <summary>
        /// Pure seabed floor clamp Y (R3-02): sinking depth charges settle to within 0.5 m of the actual sounded seabed
        /// so shallow-water bursts never deadlock above goal depth, while running torpedoes keep 4 m keel clearance.
        /// </summary>
        public static float SeabedFloorY(float waterDepthM, bool isDepthCharge)
        {
            if (float.IsNaN(waterDepthM) || float.IsInfinity(waterDepthM) || waterDepthM <= 0f) return float.NegativeInfinity;
            return isDepthCharge ? -Math.Max(0.5f, waterDepthM - 0.5f) : -Math.Max(1f, waterDepthM - 4f);
        }

        /// <summary>The same; <paramref name="force"/> sounds now (the frame it enters the water, still at the surface).</summary>
        private bool Sound(bool force)
        {
            if (!force && Time.time<nextSounding) return false;
            nextSounding=Time.time+.5f;
            floorY=float.NegativeInfinity;
            if ((!force && !motion.Underwater) || !Ocean.WaterColumn.Ready) return false;
            float depth=Ocean.WaterColumn.DepthAt((float)motion.X,(float)motion.Z);
            if (float.IsNaN(depth) || float.IsInfinity(depth)) return false;
            waterDepth=depth;
            if (depth<=1f) return true;
            floorY=SeabedFloorY(depth, card!=null && card.Motion.Kind==OrdnanceKind.DepthCharge);
            return false;
        }

        /// <summary>
        /// The water entry and the pull-out after it: the seabed is sounded at once on the entry step, and for
        /// <see cref="WaterEntryPulloutSeconds"/> the payload is held 2 m over the sounded floor and cannot run aground.
        /// </summary>
        private void WaterEntry(ref bool aground)
        {
            if (motion.EnteredWaterNow)
            {
                waterEntryAt=Time.time;
                bool entryAground = Sound(true);
                if (IsDepthChargeModel && entryAground)
                {
                    aground = true;
                    return;
                }
                if(IsDepthChargeModel)
                    Boss.K99BScreen.Splash(Local(motion.EntryPoint),sender);
            }
            if (!InWaterEntryPullout) return;
            if (IsDepthChargeModel && DepthChargeShock.IsDryLandEntry(waterDepth)) { aground = true; return; }
            aground=false;
            if (!float.IsNegativeInfinity(floorY)) motion.ClampAboveSeabed(floorY+2.0f);
        }

        /// <summary>
        /// A nuclear aim point on the map (Nuclear Option's own exclusion zone, docs/SPEC.md 9.4): the side's units
        /// are warned off it. Only for a run with a native body; never fatal.
        /// </summary>
        private void RegisterExclusionZone(GlobalPosition pos,float yieldKt)
        {
            if (yieldKt<=0f) return;
            RegisterExclusionZoneRadius(pos,StrategicTrajectory.ExclusionZoneRadiusMetres(yieldKt));
        }

        private void RegisterExclusionZoneRadius(GlobalPosition pos,float radiusM)
        {
            if (!(sender && sender.NetworkHQ && body && body.Missile && radiusM>0f)) return;
            try { sender.NetworkHQ.AddExclusionZone(body.Missile,pos,radiusM); }
            catch (Exception e) { UndertowPlugin.Log.LogWarning("Undertow "+Model+" exclusion zone: "+e.Message); }
        }

        /// <summary>A sinking charge goes off level with what it was thrown at; with nothing there, at forty metres.</summary>
        private float FuseDepth()
        {
            Unit below=UnitAt(Local(motion.Position));
            if (below) return Mathf.Min(-6f,below.GlobalPosition().y);
            return marker.y<-6f ? marker.y : -40f;
        }

        /// <summary>A torpedo in the water is a source in the acoustic world: every sonar in reach hears it.</summary>
        private void Radiate()
        {
            var driver=AcousticDriver.Instance;
            var world=driver ? driver.World : null;
            if (world==null || !motion.Swimming) { Hush(); return; }
            if (source==null || sourceWorld!=world)
            {
                Hush();
                source=world.AddSource(Model,SourceKind.Torpedo,side);
                source.Owner=this;
                source.TargetSize=.12f;
                sourceWorld=world;
            }
            var profile=card.Motion;
            float cruise=motion.Phase==OrdnanceMotion.Stage.Terminal ? profile.TerminalSpeed : profile.CruiseSpeed;
            source.X=motion.X; source.Z=motion.Z;
            source.Depth=Mathf.Max(0f,-(float)motion.Y);
            source.HeadingDeg=motion.YawDeg;
            source.SpeedKnots=motion.Speed/AcousticModel.KnotsToMps;
            source.Level=source.LevelHf=RadiatedLevel(profile.SourceLevel,motion.Speed,cruise);
            source.Alive=true;
        }

        /// <summary>The level at a speed: the profile's at cruise, 6 dB less for each halving, no quieter than a third of cruise.</summary>
        internal static float RadiatedLevel(float cruiseLevel,float speed,float cruise)
        {
            if (cruiseLevel<=0f || cruise<=0f) return 0f;
            return cruiseLevel+20f*Mathf.Log10(Mathf.Clamp(speed/cruise,.35f,1.2f));
        }

        private void Hush()
        {
            if (source==null) return;
            source.Alive=false;
            if (sourceWorld!=null) sourceWorld.Remove(source);
            source=null;
            sourceWorld=null;
        }

        private void Update()
        {
            if (Resolved) return;
            if (!HasLiveServerAuthority || !Datum.origin)
            {
                Finish(false);
                return;
            }
            if (scored)
            {
                if (!scoredPart || Time.time - damageTime >= 1f) Finish(false);
                return;
            }
            if (card==null) { Finish(false); return; }
            if (motion==null)
            {
                if (Time.time<holdUntil) return;
                LeaveBoat();
                return;
            }
            if (bodyMode)
            {
                // the body is flown in the physics step; here only whether it still exists
                if (body && body.Missile && body.Missile.disabled) body.DisabledBody();
                if (!Resolved && (!body || !body.Missile || body.Missile.disabled))
                {
                    float currentDepth = motion != null ? CurrentWaterDepthAt(motion.Position) : waterDepth;
                    bool sinking = motion != null && motion.Phase == OrdnanceMotion.Stage.Sink && !DepthChargeShock.IsDryLandEntry(currentDepth);
                    if (DepthChargeShock.ShouldSympatheticDetonateOnBodyLost(
                        IsDepthChargeModel, DepthChargeShock.IsNuclearDepthBomb(Model),
                        sinking, sinking ? motion.PhaseTime : 0f, Resolved || scored, body && body.Detonated))
                    {
                        FinishDepthChargeWave();
                        return;
                    }
                    Finish(false);
                }
                return;
            }
            float dt=Time.deltaTime;
            if (dt<=0f) return;
            TickWireGuide(dt);
            Vector3 goal=Guide();
            bool aground=Sound();
            bool wasSinking=motion.Phase==OrdnanceMotion.Stage.Sink;
            Vector3 prevLocal=Local(motion.Position);
            motion.Step(dt,goal,floorY);
            WaterEntry(ref aground);
            Vector3 currLocal=Local(motion.Position);
            if (motion.BreachedNow)
            {
                Vector3 breachLocal=Local(motion.BreachPoint);
                OrdnanceEffects.Breach(breachLocal,Model=="SLB-36" ? 1.6f : 1f);
                if (StockMissileHandoff.Supports(Model) && TryHandOffToStock(breachLocal)) return;
            }
            if (motion.EnteredWaterNow)
            {
                if (!(IsDepthChargeModel && DepthChargeShock.IsDryLandEntry(waterDepth)))
                    OrdnanceEffects.Splash(Local(motion.EntryPoint),card.Motion.Kind==OrdnanceKind.RocketTorpedo ? .9f : .55f);
                if (card.Motion.Kind==OrdnanceKind.RocketTorpedo && !spinner && visual) spinner=OrdnanceEffects.AttachPropeller(visual);
                // its payload runs as a torpedo from here: the running sound and the bubbles start in the water
                if (card.Motion.Kind==OrdnanceKind.RocketTorpedo && !running && visual) running=OrdnanceEffects.AttachTorpedoAudio(visual,false);
                if (card.Motion.Kind==OrdnanceKind.RocketTorpedo && !wake && visual) wake=StoreWake.Attach(visual,false);
                // an air-dropped LT-324G sheds its glider wing kit as it goes in
                if (Model=="LT-324G" && visual && !wingless) SwapToWinglessVisual();
            }
            Radiate();
            if (StageEvents(currLocal,dt)) return;
            if (TickSpreadPod(currLocal)) return;
            Present();

            var phase=motion.Phase;
            bool isDepthCharge = card.Motion.Kind == OrdnanceKind.DepthCharge;
            bool armed=!isDepthCharge && (phase==OrdnanceMotion.Stage.Run || phase==OrdnanceMotion.Stage.Terminal || phase==OrdnanceMotion.Stage.Flight || phase==OrdnanceMotion.Stage.Sink);
            if (armed && motion.Elapsed>=1.0f)
            {
                Unit physUnit;
                UnitPart physPart;
                Vector3 physPoint, physNormal;
                if (TryPhysicalHit(prevLocal,currLocal,out physUnit,out physPart,out physPoint,out physNormal))
                {
                    ArriveAt(physUnit,physPart,physPoint,physNormal,true);
                    return;
                }
            }
            if (phase==OrdnanceMotion.Stage.Sink)
            {
                if (card.Motion.Kind==OrdnanceKind.DepthCharge) { TickDepthChargeSink(); return; }
                if (!wasSinking || float.IsNaN(fuseY)) fuseY=FuseDepth();
                if (motion.Y<=fuseY || motion.Y<=floorY+.05f) Arrive();
                else if (Time.time-launchedAt>card.EnduranceSeconds) Finish(false);
                return;
            }
            // at the goal, out of fuel, or into the shore
            EndOfRun(goal,dt,aground);
        }

        internal const float PhysicalContactRadius = 0.45f;
        internal const float OverlapContactRadius = 0.70f;
        internal const float KeelProximityRadius = 3.2f;

        /// <summary>
        /// Pure geometric check for torpedo outer-hull contact and under-keel magnetic proximity fuse (docs/SPEC.md 7.4).
        /// Tested offline against representative ship hull bounds to prove zero center-point hull clipping.
        /// </summary>
        internal static bool EvaluateTorpedoImpact(Vector3 prev, Vector3 curr, Bounds hullBounds,
            float contactRadius, float keelFuseRadius, out Vector3 hitPoint)
        {
            hitPoint = curr;
            Vector3 min = hullBounds.min;
            Vector3 max = hullBounds.max;
            Vector3 eMin = min - new Vector3(contactRadius, contactRadius, contactRadius);
            Vector3 eMax = max + new Vector3(contactRadius, contactRadius, contactRadius);
            Vector3 seg = curr - prev;
            float tEnter;
            if (RayIntersectsAabb(prev, seg, eMin, eMax, out tEnter) && tEnter >= 0f && tEnter <= 1f)
            {
                Vector3 sample = prev + seg * tEnter;
                hitPoint = ClampToBox(sample, min, max);
                return true;
            }
            Vector3 closestOnHull = ClampToBox(curr, min, max);
            float d = Vector3.Distance(curr, closestOnHull);
            if (d <= contactRadius || d <= keelFuseRadius)
            {
                hitPoint = closestOnHull;
                return true;
            }
            return false;
        }

        private static Vector3 ClampToBox(Vector3 p, Vector3 min, Vector3 max)
        {
            return new Vector3(
                Mathf.Clamp(p.x, min.x, max.x),
                Mathf.Clamp(p.y, min.y, max.y),
                Mathf.Clamp(p.z, min.z, max.z));
        }

        private static bool RayIntersectsAabb(Vector3 origin, Vector3 delta, Vector3 min, Vector3 max, out float tEnter)
        {
            float t0 = 0f, t1 = 1f;
            tEnter = 0f;
            for (int axis = 0; axis < 3; axis++)
            {
                float o = axis == 0 ? origin.x : axis == 1 ? origin.y : origin.z;
                float d = axis == 0 ? delta.x : axis == 1 ? delta.y : delta.z;
                float lo = axis == 0 ? min.x : axis == 1 ? min.y : min.z;
                float hi = axis == 0 ? max.x : axis == 1 ? max.y : max.z;
                if (Mathf.Abs(d) < 1e-6f)
                {
                    if (o < lo || o > hi) return false;
                }
                else
                {
                    float inv = 1f / d;
                    float a = (lo - o) * inv;
                    float b = (hi - o) * inv;
                    if (a > b) { float tmp = a; a = b; b = tmp; }
                    if (a > t0) t0 = a;
                    if (b < t1) t1 = b;
                    if (t0 > t1) return false;
                }
            }
            tEnter = t0;
            return true;
        }

        private static Vector3 SafeClosestPoint(Collider col, Vector3 point)
        {
            MeshCollider mc = col as MeshCollider;
            if (mc != null && !mc.convex)
                return ClampToBox(point, col.bounds.min, col.bounds.max);
            return col.ClosestPoint(point);
        }

        private bool TryPhysicalHit(Vector3 prevLocal, Vector3 currLocal, out Unit hitUnit, out UnitPart hitPart,
            out Vector3 hitPoint, out Vector3 hitNormal)
        {
            hitUnit = null; hitPart = null; hitPoint = currLocal; hitNormal = Vector3.up;
            int mask = ~PhysicsLayers.ExclusionZonesMask.value;
            Vector3 delta = currLocal - prevLocal;
            float dist = delta.magnitude;

            // 1. Continuous swept spherecast along this frame's travel segment so fast torpedoes/missiles hit the outer skin.
            if (dist > 1e-3f)
            {
                RaycastHit[] hits = Physics.SphereCastAll(prevLocal, PhysicalContactRadius, delta / dist, dist, mask, QueryTriggerInteraction.Ignore);
                float bestDist = float.PositiveInfinity;
                for (int i = 0; i < hits.Length; i++)
                {
                    Collider col = hits[i].collider;
                    if (!col) continue;
                    Unit u = col.GetComponentInParent<Unit>();
                    if (!Eligible(u)) continue;
                    if (hits[i].distance >= bestDist) continue;
                    bestDist = hits[i].distance;
                    hitUnit = u;
                    hitPart = col.GetComponentInParent<UnitPart>();
                    hitPoint = hits[i].point;
                    hitNormal = hits[i].normal.sqrMagnitude > 1e-4f ? hits[i].normal : -delta.normalized;
                }
                if (hitUnit) return true;
            }

            // 2. Overlap sphere at current position.
            Collider[] overlaps = Physics.OverlapSphere(currLocal, OverlapContactRadius, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider col = overlaps[i];
                if (!col) continue;
                Unit u = col.GetComponentInParent<Unit>();
                if (!Eligible(u)) continue;
                hitUnit = u;
                hitPart = col.GetComponentInParent<UnitPart>();
                hitPoint = SafeClosestPoint(col, currLocal);
                Vector3 n = currLocal - hitPoint;
                hitNormal = n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.up;
                return true;
            }

            // 3. Under-keel / close-hull magnetic proximity fuse for underwater torpedoes passing near a hull collider.
            if (motion != null && motion.Underwater && UnitRegistry.allUnits != null)
            {
                float best = KeelProximityRadius;
                for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
                {
                    Ship ship = UnitRegistry.allUnits[i] as Ship;
                    if (!Eligible(ship)) continue;
                    float boundR = Mathf.Max(25f, ship.maxRadius) + 15f;
                    if ((ship.transform.position - currLocal).sqrMagnitude > boundR * boundR) continue;
                    Collider[] cols = ship.GetComponentsInChildren<Collider>(false);
                    for (int c = 0; c < cols.Length; c++)
                    {
                        Collider col = cols[c];
                        if (!col || !col.enabled || col.isTrigger) continue;
                        Vector3 pt = SafeClosestPoint(col, currLocal);
                        float d = Vector3.Distance(currLocal, pt);
                        if (d > best) continue;
                        best = d;
                        hitUnit = ship;
                        hitPart = col.GetComponentInParent<UnitPart>();
                        hitPoint = pt;
                        Vector3 n = currLocal - pt;
                        hitNormal = n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.down;
                    }
                }
                if (hitUnit) return true;
            }
            return false;
        }

        /// <summary>
        /// At the goal: inside what one step covers, or it has just passed its nearest point inside the circle it
        /// could never turn into (so it does not orbit a point it cannot reach).
        /// </summary>
        internal static bool Arrived(float distance,float closest,float speed,float dt,float turnRadius)
        {
            if (distance<=Mathf.Max(12f,speed*Mathf.Max(dt,.02f)*1.5f)) return true;
            float pass=float.IsInfinity(turnRadius) ? 40f : Mathf.Max(40f,.3f*turnRadius);
            return closest<=pass && distance>closest+Mathf.Max(3f,speed*dt);
        }

        /// <summary>The run ends here: whoever of the other side is inside the lethal radius takes it.</summary>
        private void Arrive()
        {
            if (card != null && card.Motion.Kind == OrdnanceKind.DepthCharge) { FinishDepthChargeWave(); return; }
            Vector3 at=Local(motion.Position);
            Unit target = homing && Eligible(homing) && Flat(homing.transform.position-at)<MarkerRadius*MarkerRadius ? homing : UnitAt(at);
            // A homing terminal solution can reach the centreline between
            // physics steps. Require three-dimensional contact here as well.
            bool close=target && target==homing && (target.transform.position-at).sqrMagnitude<=12*12;
            ArriveAt(target, null, at, Vector3.up,close);
        }

        private void ArriveAt(Unit target, UnitPart struckPart, Vector3 at, Vector3 normal,bool hullContact=false)
        {
            if (DepthChargeShock.IsNuclearDepthBomb(Model))
            {
                bool sinking = motion != null && motion.Phase == OrdnanceMotion.Stage.Sink;
                var action = DepthChargeShock.EvaluateNuclearDepthBombContact(sinking, sinking ? motion.PhaseTime : 0f);
                if (action == DepthChargeShock.NuclearDepthContactAction.IgnoreHoldForSafeEscape) return;
                if (action == DepthChargeShock.NuclearDepthContactAction.DetonateWave) { FinishDepthChargeWave(); return; }
                if (body && !body.Detonated) body.Fizzle();
                Finish(false);
                return;
            }
            if (IsDepthChargeModel) { FinishDepthChargeWave(at, target && Eligible(target)); return; }
            if (StrategicTrajectory.IsStrategic(Model) && Model!="SLB-36") { StrategicFinish(at); return; }
            scored = true;
            Hush();
            OrdnanceTracker.Unregister(entry);
            if (trail) trail.Detach();
            if (visual) visual.SetActive(false);
            if (!target)
            {
                if (body)
                {
                    // the body's warhead shows the blast on every peer
                    if (motion != null && motion.Underwater) body.Explode(at, normal, false, false);
                    else body.Fizzle();
                }
                else if (motion != null && motion.Underwater) OrdnanceEffects.DetonateUnderwater(at, normal, false);
                Finish(false);
                return;
            }
            var ship=target as Ship;
            if (struckPart && !struckPart.IsDetached() && struckPart.hitPoints > 0f)
            {
                scoredPart = struckPart;
            }
            else
            {
                System.Collections.Generic.IEnumerable<UnitPart> parts=ship ?
                    (System.Collections.Generic.IEnumerable<UnitPart>)ship.parts : target.GetComponentsInChildren<UnitPart>();
                if(parts==null) {Finish(false);return;}
                float nearestPart = float.PositiveInfinity;
                foreach (UnitPart part in parts)
                {
                    if (!part || part.IsDetached() || part.hitPoints <= 0f) continue;
                    float d2 = (part.transform.position - at).sqrMagnitude;
                    if (d2 < nearestPart) { nearestPart = d2; scoredPart = part; }
                }
            }
            if (!scoredPart) { Finish(false); return; }
            HitHealthBefore = scoredPart.hitPoints;
            HitHealthAfter = HitHealthBefore;
            // Core 0.0.27: no prepaid shield erases a torpedo at the hull. Decoys and hard-kill interceptors stop it
            // physically in the water before it gets here (SeducingDecoy, InterceptByHardKill).
            if (body) body.Explode(at, normal, true, false);
            else OrdnanceEffects.DetonateUnderwater(at, normal, true);
            HitUnit = target;
            expectedDamage=card.DamageTo(target);
            damageTime = Time.time;
            // Damage confirmation comes through Unit.RpcDamage. Preserve
            // the impact compartment before either body moves or is removed.
            if(hullContact && ship && motion.Underwater && (Model=="LT-324" || Model=="LT-324G"))
            {
                var boat=SubmarineRegistry.PlatformOf(ship);
                if(boat && boat.Depth>8 && !boat.Fortress && boat.Flooding!=null)
                {
                    struckHull=boat.Flooding;
                    impactCompartment=NearestCompartment(boat,at);
                }
            }
            scoredPart.onApplyDamage += OnGameDamage;
            var previousOperator=ApplyingOperator;
            ApplyingOperator=launchOperator;
            DepthProtection.BeginUnderwaterWeapon();
            try
            {
                scoredPart.TakeDamage(0f, 0f, 1f, 0f, expectedDamage, sender.persistentID);

            }
            finally { ApplyingOperator=previousOperator; DepthProtection.EndUnderwaterWeapon(); }
        }

        private SubmarineFlooding struckHull;
        private FloodCompartmentId impactCompartment;
        internal static void ContactBreach(SubmarineFlooding hull,FloodCompartmentId compartment)
        {
            // Damage to the adjacent bulkhead is smaller. Pumps can cope with
            // isolated damage, but repeated shocks overwhelm damage control.
            hull.InflictBreach(compartment,.8f,.22f);
            for(int i=0;i<3;i++)
                if(Math.Abs(i-(int)compartment)==1)hull.InflictBreach((FloodCompartmentId)i,.34f,.08f);
        }

        private static float Flat(Vector3 delta) { return delta.x*delta.x+delta.z*delta.z; }

        private void OnGameDamage(UnitPart.OnApplyDamage applied)
        {
            if (Resolved || !Mathf.Approximately(applied.impactDamage, expectedDamage) ||
                applied.pierceDamage != 0f || applied.blastDamage != 0f || applied.fireDamage != 0f) return;
            HitHealthAfter = applied.hitPoints;
            if(HitHealthAfter<HitHealthBefore && struckHull!=null)
            {
                ContactBreach(struckHull,impactCompartment);
                struckHull=null;
            }
            Finish(HitHealthAfter < HitHealthBefore);
        }

        /// <summary>The nearest unit of the other side within the lethal radius of a place, over the ground.</summary>
        private Unit UnitAt(Vector3 end)
        {
            if (!sender.NetworkHQ || UnitRegistry.allUnits == null) return null;
            float best = MarkerRadius * MarkerRadius;
            Unit pick = null;
            foreach (Unit unit in UnitRegistry.allUnits)
            {
                if (!Eligible(unit)) continue;
                float distance = Flat(unit.transform.position - end);
                if (distance >= best) continue;
                pick = unit;
                best = distance;
            }
            return pick;
        }

        private void Finish(bool hit)
        {
            if (pendingRound != null) pendingRound.Resolve(false);
            StopListening();
            Hush();
            OrdnanceTracker.Unregister(entry);
            // a body sounds its own hit where its warhead goes off, on every peer; one still running stops harmlessly
            bool bodied=bodyMode;
            if (body && !body.Detonated) body.Fizzle();
            if (hit && !bodied) Content.RefitMedia.PlayHit(motion!=null ? Local(motion.Position) : GlobalPositionExtensions.ToLocalPosition(marker));
            Hit = hit;
            Resolved = true;
            if (!hit) HitUnit = null;
            if (trail) trail.Detach();
            if (visual) Destroy(visual);
            if ((!owner || owner.LastTorpedo != this) && (!manualPoint || manualPoint.Latest!=this)) Destroy(gameObject);
            else enabled = false;
        }

        private void StopListening()
        {
            if (scoredPart) scoredPart.onApplyDamage -= OnGameDamage;
            scoredPart = null;
        }

        private void OnDestroy()
        {
            if (pendingRound != null) pendingRound.Resolve(false);
            StopListening();
            Hush();
            OrdnanceTracker.Unregister(entry);
            // Fizzle sends a client RPC. During scene teardown Mirage may already
            // have stopped the host or unspawned this identity before OnDestroy.
            if (body && !body.Detonated && body.Missile && body.Missile.IsServer) body.Fizzle();
            body=null;
        }
    }
}
