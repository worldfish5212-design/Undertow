using System;
using UnityEngine;
using Undertow.Tracks;
using Undertow.Acoustics;

namespace Undertow.AI
{
    /// <summary>Stable state identifiers. Priority is determined by EvaluateSubmarine.</summary>
    public enum SubAiState
    {
        TransitPatrol = 0,
        SnorkelCharge = 1,
        StalkEngage = 2,
        EvadeTorpedo = 3,
        FloodSurvival = 4,
        HuntSearch = 5,
        VlfCommsSync = 6,
        LandAttackVls = 7,
        StrategicStrike = 8
    }

    /// <summary>
    /// Everything an autonomous submarine knows when it decides (Core 0.0.29). Filled from its own platform, its own
    /// sonar picture (<c>AcousticCarrier.Own</c>), its side's picture and its torpedo-defence warnings; never from where
    /// an enemy really is.
    /// </summary>
    public struct SubAiInput
    {
        public bool Nuclear;
        /// <summary>0..1.</summary>
        public float Battery;
        public bool Snorkelling;
        /// <summary>Keel depth now, m.</summary>
        public float Depth;
        public float SurfacedDraft;
        public float PeriscopeDepth;
        /// <summary>Working depth the hull is still rated for, m (shallower once damaged).</summary>
        public float EffectiveWorkingDepth;
        /// <summary>Deepest keel depth the seabed allows, m; infinity where nothing is sounded.</summary>
        public float SeabedLimit;
        /// <summary>Thermal layer depth here, m; 0 or less = no layer.</summary>
        public float LayerDepth;
        public float HeadingDeg;
        public float SpeedKnots;
        public float CavitationKnots;

        public float TotalFloodFraction;
        public bool HasActiveBreach;
        /// <summary>1 = full dry reserve, 0 = at the neutral limit, below 0 = going down.</summary>
        public float NetBuoyancyFraction;
        /// <summary>HPA air bank, 0..1.</summary>
        public float BlowAirFraction;

        /// <summary>Hostile torpedoes the boat's own torpedo defence has warned of.</summary>
        public int ThreatCount;
        /// <summary>True bearing from the boat to the nearest of them, degrees.</summary>
        public float NearestThreatBearingDeg;
        public float NearestThreatDistanceM;

        /// <summary>A hostile track is held in the boat's own picture.</summary>
        public bool HasTarget;
        public bool TargetIsSubmarine;
        /// <summary>True bearing to the track's estimated place, degrees.</summary>
        public float TargetBearingDeg;
        public float TargetDistanceM;
        /// <summary>A firing solution, a weapon in range and stock, no salvo cooldown and fewer than two weapons on it.</summary>
        public bool TargetFireable;

        /// <summary>An enemy (or unidentified) ship or aircraft track within 12 km: no snorkelling.</summary>
        public bool NearestEnemyClose;
        /// <summary>The boat was charging at the last decision (snorkel hysteresis 0.32 .. 0.85).</summary>
        public bool WasSnorkelling;
        public bool FriendlyVlfAlive;
        public float TimeSinceLastVlfSyncSec, MastMaxKnots;
        // No soundings means keep the legacy transit order and mission navigator.
        public bool HasPatrolLeg;
        public float PatrolHeadingDeg, PatrolWaterDepthM, SlowAheadKnots;

        // Core 0.0.34: proactive hunting, post-kill VLF comms sync, opportunistic land VLS, and strategic nuclear strike
        public bool JustClearedLocalShips;
        public bool HasHuntHint;
        public float HuntHintBearingDeg, HuntHintDistanceM;
        public bool HasLandVlsTarget, LandVlsReady;
        public float LandVlsBearingDeg, LandVlsDistanceM;
        public bool AllowStrategicStrike, IsWarden, StrategicStockAvailable, HasStrategicTarget, StrategicReady;
        public float StrategicBearingDeg, StrategicDistanceM;
    }

    /// <summary>The orders an autonomous submarine gives itself for the next half second (Core 0.0.29).</summary>
    public struct SubAiDecision
    {
        public SubAiState State;
        public float OrderedDepth;
        public float DesiredHeadingDeg;
        public Platform.Telegraph EngineOrder;
        public bool SilentRunning, AvoidCavitation, CrashDive, EmergencyBlow, WantSnorkel, WantActiveSonar;
        public Platform.DamageControlPumpMode PumpMode;
        public bool WantDeployDecoy, WantNoiseMaker, WantFireWeapon;
        public bool WantCommsMast;
        public bool WantFireLandVls, WantFireStrategic;
    }

    /// <summary>
    /// The tactical brain of Undertow's own AI (Core 0.0.29): autonomous submarines, ASW surface ships and ASW
    /// aircraft. Pure arithmetic (System.Math / Mathf only, no Unity native calls), so the offline checks can run it.
    /// The live controllers (<see cref="SubmarineTacticalAI"/>) feed it only what their own sensors hold; it never
    /// chooses a strategic weapon (Poseidon, SLB-36).
    /// </summary>
    public static class TacticalAiLogic
    {
        public const float MaxAttackCoastSec = 20f;

        internal static bool CanAttackTrack(Track track, double now)
        {
            return AcousticDriver.IsTrackTargetAlive(track) &&
                (!track.Coasting || now - track.Updated <= MaxAttackCoastSec);
        }

        internal static bool CurrentAttackTrack(Track track)
        {
            // Track timestamps use acoustic simulation time, which resets with each mission.
            AcousticDriver driver = AcousticDriver.Instance;
            double now = ReferenceEquals(driver, null) || driver.World == null ? double.PositiveInfinity : driver.World.Now;
            return CanAttackTrack(track, now);
        }

        // ---- submarine
        public const float SnorkelStartBattery = 0.32f;
        public const float SnorkelStopBattery = 0.85f;
        public const float SnorkelAbortEnemyRangeM = 12000f;
        public const float FloodSurvivalThreshold = 0.20f;
        public const float FloodEmergencyBlowFraction = 0.34f;
        public const float FloodEmergencyBlowBuoyancy = 0.08f;
        public const float SubSalvoCooldownSec = 35f;
        public const int MaxActiveWeaponsPerTarget = 2;
        /// <summary>Net buoyancy below which a boat fights for its life whatever the flood level.</summary>
        public const float FloodSurvivalBuoyancy = 0.25f;
        /// <summary>Damage control on a flat battery: Boost would drain the last of it.</summary>
        public const float FloodBoostMinBattery = 0.18f;
        /// <summary>The HPA bank needs at least this much air to be worth blowing.</summary>
        public const float FloodBlowMinAir = 0.02f;
        /// <summary>Knuckle depth change away from a torpedo, m; deeper only from above this depth.</summary>
        public const float EvadeDepthShiftM = 45f, EvadeDiveAboveM = 80f, EvadeCrashDiveMarginM = 25f;
        public const float EvadeDecoyRangeM = 3200f, EvadeNoiseMakerRangeM = 1500f;
        /// <summary>Stalking: close in beyond, angle off inside, m; the angle off, degrees.</summary>
        public const float StalkCloseInRangeM = 9000f, StalkAngleOffRangeM = 2500f, StalkAngleOffDeg = 35f;
        public const float StalkFastRangeM = 10000f, StalkSilentRangeM = 6500f;
        /// <summary>Cruise depth with no layer, m.</summary>
        public const float PatrolDepthNoLayerM = 60f;
        public const float VlfSyncIntervalSec = 90f;
        public const float VlfSyncAfterKillSec = 20f;
        public const float VlfSyncHoldSec = 12f;
        public const float LandVlsCooldownSec = 45f;
        public const float StrategicSalvoCooldownSec = 75f;
        public const float HuntFastRangeM = 18000f;
        public const float PoseidonCoastMaxDistanceM = 5500f;
        public const float PoseidonMinStandoffM = 4000f;
        public const float PoseidonMinWaterM = 15f;

        internal static bool PoseidonInRange(double distance, Stores.TrackStoreCard card)
        {
            return distance >= PoseidonMinStandoffM && card != null && card.WithinDistance(distance);
        }

        public static bool IsNavigableWaterDepth(bool bathymetryReady, float depthM, float minDepthM)
        {
            return bathymetryReady && !float.IsNaN(depthM) && !float.IsInfinity(depthM) && depthM >= minDepthM;
        }

        // Sample concentric rings, alternating sides of the bearing to the boat.
        internal static bool FindCoastalWater(bool ready, Func<double, double, float> sample,
            double hx, double hz, double tx, double tz, out GlobalPosition point)
        {
            point = default(GlobalPosition);
            if (!ready || sample == null) return false;
            double dx = hx - tx, dz = hz - tz;
            if (dx * dx + dz * dz < 10000d) return false;
            double bearing = Math.Atan2(dz, dx);
            for (double radius = 400d; ; radius = Math.Min(radius + 350d, PoseidonCoastMaxDistanceM))
            {
                for (int ray = 0; ray < 12; ray++)
                {
                    int offset = (ray + 1) / 2 * (ray % 2 == 0 ? -1 : 1);
                    double angle = bearing + offset * Math.PI / 6d;
                    double x = tx + Math.Cos(angle) * radius, z = tz + Math.Sin(angle) * radius;
                    // Skip a near-side point inside the exclusion circle and keep searching the ring.
                    double sx = x - hx, sz = z - hz;
                    if (sx * sx + sz * sz < PoseidonMinStandoffM * PoseidonMinStandoffM ||
                        !IsNavigableWaterDepth(ready, sample(x, z), PoseidonMinWaterM)) continue;
                    point = new GlobalPosition((float)x, 0f, (float)z);
                    return true;
                }
                if (radius >= PoseidonCoastMaxDistanceM) return false;
            }
        }

        public const float PoseidonAiMinSubmergedDepthM = 18f;
        public const float StaleTargetDropSec = 40f;
        internal const float PatrolLegSec = 120f;
        /// <summary>A layer shallower than this does not count, m.</summary>
        public const float LayerUsableM = 25f;
        /// <summary>Rudder: full over at this heading error, degrees.</summary>
        public const float RudderFullDeg = 25f;

        // ---- ASW surface ship
        public const float SurfaceShipActiveSonarRangeM = 14000f;
        public const float SurfaceShipSonarSilenceSec = 60f;

        // ---- ASW aircraft
        public const float AirBuoySpacingM = 3200f;
        public const float AirBuoyIntervalSec = 22f;
        public const float AirBuoyDatumRangeM = 18000f;
        public const float AirActiveBuoyRangeM = 5000f;
        public const float HeliDipDatumRangeM = 14000f;
        public const float HeliDipActiveRangeM = 10000f;
        public const float HeliDipMaxHeightM = 55f;
        public const float HeliDipSafeSpeedShare = 0.80f;
        public const float HeliDipRetractSpeedShare = 0.85f;
        public const float AirWeaponCooldownSec = 30f;
        public const float AirMadDropRangeM = 1200f;

        // ---- the live ASW controllers (Core 0.0.29 pass 2)
        /// <summary>An ASW ship waits this long between rocket torpedoes at one track, s; this long between LT-324s.</summary>
        public const float SurfaceRocketCooldownSec = 28f, SurfaceLightTorpedoCooldownSec = 22f;
        /// <summary>A MAD mark younger than this is fresh enough to drop on, s.</summary>
        public const float AirMadFreshSec = 25f;
        /// <summary>An aircraft lower than this is landing, landed or about to ditch: it does nothing, m.</summary>
        public const float AirMinWorkingHeightM = 12f;

        // ================================================================ geometry

        /// <summary>An angle in [0, 360).</summary>
        public static float NormalizeDeg(float deg)
        {
            if (float.IsNaN(deg) || float.IsInfinity(deg)) return 0f;
            float r = deg % 360f;
            if (r < 0f) r += 360f;
            if (r >= 360f) r -= 360f;
            return r;
        }

        /// <summary>Shortest signed turn from one heading to another, degrees in [-180, 180] (positive: to starboard).</summary>
        public static float DeltaAngleDeg(float fromDeg, float toDeg)
        {
            float d = NormalizeDeg(toDeg) - NormalizeDeg(fromDeg);
            if (d > 180f) d -= 360f;
            else if (d < -180f) d += 360f;
            return d;
        }

        /// <summary>Compass bearing of a horizontal offset (x east, z north), [0, 360).</summary>
        public static float BearingDeg(double dx, double dz)
        {
            if (dx == 0.0 && dz == 0.0) return 0f;
            return NormalizeDeg((float)(Math.Atan2(dx, dz) * 180.0 / Math.PI));
        }

        // ================================================================ submarine

        /// <summary>
        /// Pure expanding square-spiral search heading (W06): turns 90 deg each leg instead of looping a tight hexagon.
        /// </summary>
        public static float ExpandSearchHeadingDeg(float baseHeadingDeg, int legIndex)
        {
            int n = Math.Max(0, legIndex);
            return NormalizeDeg(baseHeadingDeg + 90f * (n % 4));
        }

        /// <summary>
        /// Pure expanding search leg duration (W06): lengthens every two 90 deg legs (120, 120, 160, 160, 200, ... capped at 320 s).
        /// </summary>
        public static float ExpandSearchLegDurationSec(int legIndex)
        {
            int pair = Math.Max(0, legIndex) / 2;
            return Math.Min(320f, PatrolLegSec + 40f * pair);
        }

        /// <summary>
        /// Pure strategic launch depth gate (B06): Warden requires periscope depth (<= 35 m); Maelstrom requires submerged
        /// depth (>= 18 m, not surfaced, and within working depth).
        /// </summary>
        public static bool IsStrategicLaunchDepthReady(bool isWarden, float depthM, float workingDepthM, bool surfaced)
        {
            if (float.IsNaN(depthM) || float.IsInfinity(depthM)) return false;
            if (isWarden) return depthM <= Stores.StrategicTrajectory.Slb36MaxLaunchDepthM;
            return !surfaced && depthM >= PoseidonAiMinSubmergedDepthM && depthM <= workingDepthM + 5f;
        }

        /// <summary>
        /// Pure authorized VLF intelligence filter (B05): returns true only when the friendly shared picture or HQ
        /// recognized contacts contain a valid enemy target (an empty picture remains empty).
        /// </summary>
        public static bool HasAuthorizedVlfIntel(bool hasSidePictureShip, bool hasHqRecognizedShip)
        {
            return hasSidePictureShip || hasHqRecognizedShip;
        }

        /// <summary>
        /// Pure stale-target drop predicate (R2-08): drops a currently unactionable target (out of range,
        /// no weapon, or insufficient track quality) after StaleTargetDropSec so the boat can switch targets or search.
        /// </summary>
        public static bool ShouldDropUnactionableTarget(bool targetFireable, float unactionableSec)
        {
            return !targetFireable && !float.IsNaN(unactionableSec) && !float.IsInfinity(unactionableSec) &&
                unactionableSec >= StaleTargetDropSec;
        }

        /// <summary>
        /// Pure stale-target cooldown predicate (R2-08): suppresses re-selecting a just-dropped unactionable track
        /// until its cooldown expires.
        /// </summary>
        public static bool IsTrackOnStaleCooldown(int trackId, int ignoredTrackId, float nowSec, float ignoreUntilSec)
        {
            return trackId > 0 && trackId == ignoredTrackId &&
                !float.IsNaN(nowSec) && !float.IsNaN(ignoreUntilSec) && nowSec < ignoreUntilSec;
        }

        // Try the intended course, then alternate starboard and port in 45 degree
        // steps. Each depth is the shallowest sounding along that leg.
        internal static float PatrolCourseDeg(float headingDeg, int index)
        {
            int steps = (index + 1) / 2;
            return NormalizeDeg(headingDeg + ((index & 1) == 0 ? -45f : 45f) * steps);
        }

        internal static int ChoosePatrolLeg(float[] depths, float desiredDepth)
        {
            int best = -1;
            if (depths == null) return best;
            for (int i = 0; i < depths.Length; i++)
            {
                if (float.IsNaN(depths[i]) || depths[i] <= 0f) continue;
                if (depths[i] >= desiredDepth + 8f) return i;
                if (best < 0 || depths[i] > depths[best]) best = i;
            }
            return best;
        }

        /// <summary>
        /// A depth the boat can hold safely: no shallower than its surfaced draft + 4 m (and 12 m), no deeper than 82 % of
        /// the working depth it is still rated for, nor than 8 m over the sounded seabed. 0 (an explicit surface order)
        /// stays 0. Where the water is too shallow to dive, the deepest safe depth, or the surface.
        /// </summary>
        public static float SafeSubDepth(float wantedDepth, float surfacedDraft, float effectiveWorkingDepth, float seabedLimit)
        {
            if (wantedDepth <= 0f || float.IsNaN(wantedDepth)) return 0f;
            float shallowest = Mathf.Max(surfacedDraft + 4f, 12f);
            float rated = effectiveWorkingDepth * 0.82f;
            float deepest = Mathf.Min(rated, float.IsInfinity(seabedLimit) || float.IsNaN(seabedLimit) ? rated : seabedLimit - 8f);
            if (deepest < shallowest) return deepest > surfacedDraft + 1f ? deepest : 0f;
            return Mathf.Clamp(wantedDepth, shallowest, deepest);
        }

        /// <summary>
        /// Patrol depth: below the thermal layer to hide from surface sonars, or, when stalking a surface ship, just
        /// above it so the bow array hears the hulls on the same side of the layer. 60 m with no usable layer.
        /// </summary>
        public static float ChoosePatrolDepth(float layerDepth, float surfacedDraft, float effectiveWorkingDepth, float seabedLimit, bool stalkingSurface)
        {
            float wanted;
            if (layerDepth > LayerUsableM)
                wanted = stalkingSurface ? Mathf.Clamp(layerDepth - 15f, 25f, 55f) : layerDepth + 20f;
            else wanted = PatrolDepthNoLayerM;
            return SafeSubDepth(wanted, surfacedDraft, effectiveWorkingDepth, seabedLimit);
        }

        /// <summary>Rudder order for a wanted heading, -1 (hard to port) .. 1 (hard to starboard), full over at 25 degrees off.</summary>
        public static float ComputeRudderForHeading(float currentHeadingDeg, float desiredHeadingDeg)
        {
            return Mathf.Clamp(DeltaAngleDeg(currentHeadingDeg, desiredHeadingDeg) / RudderFullDeg, -1f, 1f);
        }

        /// <summary>
        /// The knuckle away from a torpedo: the heading square to its bearing (bearing + 90 or - 90), whichever is the
        /// smaller turn from the present heading, [0, 360).
        /// </summary>
        public static float ComputeEvadeHeading(float threatBearingDeg, float currentHeadingDeg)
        {
            float right = NormalizeDeg(threatBearingDeg + 90f), left = NormalizeDeg(threatBearingDeg - 90f);
            return Mathf.Abs(DeltaAngleDeg(currentHeadingDeg, right)) <= Mathf.Abs(DeltaAngleDeg(currentHeadingDeg, left)) ? right : left;
        }

        /// <summary>
        /// One decision of an autonomous submarine, by strict priority: flooding survival, torpedo evasion, snorkel
        /// charge, strategic strike, stalking a hostile track, land attack, communications, patrol.
        /// </summary>
        public static SubAiDecision EvaluateSubmarine(SubAiInput input)
        {
            SubAiDecision d = new SubAiDecision();
            d.DesiredHeadingDeg = NormalizeDeg(input.HeadingDeg);
            d.PumpMode = Platform.DamageControlPumpMode.Auto;
            d.EngineOrder = Platform.Telegraph.AheadTwoThirds;

            // 1) the boat itself is in danger
            if (input.TotalFloodFraction >= FloodSurvivalThreshold || input.HasActiveBreach || input.NetBuoyancyFraction < FloodSurvivalBuoyancy)
            {
                d.State = SubAiState.FloodSurvival;
                d.PumpMode = !input.Nuclear && input.Battery < FloodBoostMinBattery
                    ? Platform.DamageControlPumpMode.Auto : Platform.DamageControlPumpMode.Boost;
                // shallow water presses less water in through the breach
                d.OrderedDepth = 0f;
                d.EmergencyBlow = (input.NetBuoyancyFraction < FloodEmergencyBlowBuoyancy || input.TotalFloodFraction >= FloodEmergencyBlowFraction) &&
                                  input.BlowAirFraction > FloodBlowMinAir;
                d.EngineOrder = Platform.Telegraph.AheadStandard;
                d.AvoidCavitation = false;
                d.SilentRunning = false;
                d.WantSnorkel = false;
                return d;
            }

            // 2) a torpedo is coming
            if (input.ThreatCount > 0)
            {
                d.State = SubAiState.EvadeTorpedo;
                d.DesiredHeadingDeg = ComputeEvadeHeading(input.NearestThreatBearingDeg, input.HeadingDeg);
                float deeper = SafeSubDepth(input.Depth + EvadeDepthShiftM, input.SurfacedDraft, input.EffectiveWorkingDepth, input.SeabedLimit);
                bool room = deeper >= input.Depth + EvadeDepthShiftM * 0.5f;
                if (input.Depth < EvadeDiveAboveM && room) d.OrderedDepth = deeper;
                else
                {
                    // climb, but stay under: the surface is no refuge from a torpedo
                    float shallower = Mathf.Max(input.Depth - EvadeDepthShiftM, Mathf.Max(input.SurfacedDraft + 4f, 12f));
                    d.OrderedDepth = SafeSubDepth(shallower, input.SurfacedDraft, input.EffectiveWorkingDepth, input.SeabedLimit);
                }
                d.EngineOrder = Platform.Telegraph.AheadFlank;
                d.AvoidCavitation = false;
                d.SilentRunning = false;
                d.CrashDive = d.OrderedDepth > input.Depth + EvadeCrashDiveMarginM;
                d.WantDeployDecoy = input.NearestThreatDistanceM <= EvadeDecoyRangeM;
                d.WantNoiseMaker = input.NearestThreatDistanceM <= EvadeNoiseMakerRangeM;
                return d;
            }

            // 3) the battery needs air (conventional boats, nobody hostile close)
            if (!input.Nuclear && !input.NearestEnemyClose &&
                (input.Battery <= SnorkelStartBattery || (input.WasSnorkelling && input.Battery < SnorkelStopBattery)))
            {
                d.State = SubAiState.SnorkelCharge;
                d.OrderedDepth = input.PeriscopeDepth;
                d.WantSnorkel = true;
                // slow enough for the snorkel head (SnorkelMaxKnots)
                d.EngineOrder = Platform.Telegraph.AheadOneThird;
                d.AvoidCavitation = true;
                d.SilentRunning = false;
                return d;
            }

            // 4) native AI nuclear submarines: strategic strike once mission escalation allows it (never private/escort boats)
            if (input.AllowStrategicStrike && input.StrategicStockAvailable && input.HasStrategicTarget && input.ThreatCount == 0)
            {
                d.State = SubAiState.StrategicStrike;
                d.DesiredHeadingDeg = NormalizeDeg(input.StrategicBearingDeg);
                d.EngineOrder = Platform.Telegraph.AheadOneThird;
                d.AvoidCavitation = true;
                d.SilentRunning = true;
                if (input.IsWarden)
                {
                    d.OrderedDepth = Math.Min(input.PeriscopeDepth,
                        SafeSubDepth(input.PeriscopeDepth, input.SurfacedDraft, input.EffectiveWorkingDepth, input.SeabedLimit));
                    d.WantFireStrategic = input.StrategicReady && IsStrategicLaunchDepthReady(true, input.Depth, input.EffectiveWorkingDepth, input.Depth <= input.SurfacedDraft + 1f);
                }
                else
                {
                    bool submerged = IsStrategicLaunchDepthReady(false, input.Depth, input.EffectiveWorkingDepth,
                        input.Depth <= input.SurfacedDraft + 1f);
                    d.OrderedDepth = SafeSubDepth(submerged ? input.Depth : PoseidonAiMinSubmergedDepthM,
                        input.SurfacedDraft, input.EffectiveWorkingDepth, input.SeabedLimit);
                    d.WantFireStrategic = input.StrategicReady && submerged && d.OrderedDepth >= PoseidonAiMinSubmergedDepthM;
                }
                return d;
            }

            // 5) a hostile track to work on
            if (input.HasTarget)
            {
                d.State = SubAiState.StalkEngage;
                float bearing = NormalizeDeg(input.TargetBearingDeg);
                if (input.TargetDistanceM < StalkAngleOffRangeM)
                {
                    // too close: angle off so as not to run into it
                    float right = NormalizeDeg(bearing + StalkAngleOffDeg), left = NormalizeDeg(bearing - StalkAngleOffDeg);
                    d.DesiredHeadingDeg = Mathf.Abs(DeltaAngleDeg(input.HeadingDeg, right)) <= Mathf.Abs(DeltaAngleDeg(input.HeadingDeg, left)) ? right : left;
                }
                else d.DesiredHeadingDeg = bearing;
                d.OrderedDepth = ChoosePatrolDepth(input.LayerDepth, input.SurfacedDraft, input.EffectiveWorkingDepth, input.SeabedLimit, !input.TargetIsSubmarine);
                d.EngineOrder = input.TargetDistanceM > StalkFastRangeM ? Platform.Telegraph.AheadTwoThirds : Platform.Telegraph.AheadOneThird;
                d.AvoidCavitation = true;
                d.SilentRunning = input.TargetDistanceM <= StalkSilentRangeM;
                d.PumpMode = d.SilentRunning && input.TotalFloodFraction < 0.02f
                    ? Platform.DamageControlPumpMode.Silent : Platform.DamageControlPumpMode.Auto;
                d.WantFireWeapon = input.TargetFireable;
                return d;
            }

            // 6) opportunistic conventional VLS strike on nearby high-value shore facilities when no ships or threats are close
            if (!input.NearestEnemyClose && input.ThreatCount == 0 && input.HasLandVlsTarget && input.LandVlsReady)
            {
                d.State = SubAiState.LandAttackVls;
                d.DesiredHeadingDeg = NormalizeDeg(input.LandVlsBearingDeg);
                d.OrderedDepth = Math.Min(input.PeriscopeDepth,
                    SafeSubDepth(input.PeriscopeDepth, input.SurfacedDraft, input.EffectiveWorkingDepth, input.SeabedLimit));
                d.EngineOrder = Platform.Telegraph.AheadOneThird;
                d.AvoidCavitation = true;
                d.SilentRunning = true;
                d.WantFireLandVls = input.Depth <= 42f;
                return d;
            }

            return EvaluatePatrol(input);
        }

        public static bool CanAiUseStrategic(bool isPrivateOrEscort, bool missionAllowStrategic, bool bayEnabled, bool bayHasLoadedSlot, bool isNuclearSub)
        {
            return !isPrivateOrEscort && missionAllowStrategic && bayEnabled && bayHasLoadedSlot && isNuclearSub;
        }

        public static bool ShouldSyncVlf(bool friendlyVlfAlive, bool nearestEnemyClose, int threatCount, float timeSinceSyncSec, bool justClearedLocalShips)
        {
            if (!friendlyVlfAlive || nearestEnemyClose || threatCount > 0 || float.IsNaN(timeSinceSyncSec)) return false;
            float cadence = justClearedLocalShips ? VlfSyncAfterKillSec : VlfSyncIntervalSec;
            return timeSinceSyncSec >= cadence;
        }

        public static string ChooseLandVlsWeapon(float distanceM, Func<string, int> stockOf)
        {
            if (float.IsNaN(distanceM) || distanceM < 3500f) return null;
            if (distanceM <= 18000f && Stock(stockOf, "AShM-300") > 0) return "AShM-300";
            if (distanceM <= 16000f && Stock(stockOf, "AGM-99") > 0) return "AGM-99";
            return null;
        }

        /// <summary>
        /// Pure hostile static land airbase priority (Core 0.0.35): public map airbases (not disabled and not attached
        /// to a mobile ship/carrier) are known fixed strategic targets for Warden SLB-36, Maelstrom coastal Poseidon,
        /// and conventional VLS strikes. Main runway/hangar airfields score 100; fixed forward bases score 90.
        /// </summary>
        public static int ScoreHostileStaticAirbase(bool isDisabled, bool isAttachedToMobileUnit, bool hasRunwaysOrHangars)
        {
            if (isDisabled || isAttachedToMobileUnit) return 0;
            return hasRunwaysOrHangars ? 100 : 90;
        }

        public static int ScoreShoreFacilityPriority(string unitKey, string unitName, bool isAirbase, bool isRadarOrSam, bool isShoreFacility)
        {
            if (isAirbase) return 100;
            if (isRadarOrSam) return 85;
            if (isShoreFacility) return 75;
            string s = ((unitKey ?? "") + " " + (unitName ?? "")).ToLowerInvariant();
            if (s.IndexOf("airbase", StringComparison.Ordinal) >= 0 || s.IndexOf("airfield", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("runway", StringComparison.Ordinal) >= 0 || s.IndexOf("hangar", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("helipad", StringComparison.Ordinal) >= 0) return 95;
            if (s.IndexOf("radar", StringComparison.Ordinal) >= 0 || s.IndexOf("ewr", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("samsite", StringComparison.Ordinal) >= 0 || s.IndexOf("sam_site", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("samlauncher", StringComparison.Ordinal) >= 0 || s.IndexOf("stratolance", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("patriot", StringComparison.Ordinal) >= 0) return 85;
            if (s.IndexOf("ut_vlf", StringComparison.Ordinal) >= 0 || s.IndexOf("vlf_station", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("ut_sosus", StringComparison.Ordinal) >= 0 || s.IndexOf("sosus", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("munitions", StringComparison.Ordinal) >= 0 || s.IndexOf("ammo_depot", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("ammodepot", StringComparison.Ordinal) >= 0 || s.IndexOf("fuel_depot", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("fueldepot", StringComparison.Ordinal) >= 0 || s.IndexOf("command_bunker", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("hq_bunker", StringComparison.Ordinal) >= 0 || s.IndexOf("factory", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("power_plant", StringComparison.Ordinal) >= 0 || s.IndexOf("powerplant", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("substation", StringComparison.Ordinal) >= 0 || s.IndexOf("harbor_hq", StringComparison.Ordinal) >= 0) return 70;
            return 0;
        }

        internal static SubAiDecision EvaluatePatrol(SubAiInput input)
        {
            var d = new SubAiDecision();
            d.DesiredHeadingDeg = NormalizeDeg(input.HeadingDeg);
            d.PumpMode = Platform.DamageControlPumpMode.Auto;
            if (ShouldSyncVlf(input.FriendlyVlfAlive, input.NearestEnemyClose, input.ThreatCount, input.TimeSinceLastVlfSyncSec, input.JustClearedLocalShips))
            {
                d.State = SubAiState.VlfCommsSync;
                d.OrderedDepth = Math.Min(input.PeriscopeDepth,
                    SafeSubDepth(input.PeriscopeDepth, input.SurfacedDraft, input.EffectiveWorkingDepth, input.SeabedLimit));
                d.EngineOrder = input.HasPatrolLeg && input.PatrolWaterDepthM <= input.SurfacedDraft + 8f
                    ? Platform.Telegraph.Stop : Platform.Telegraph.AheadOneThird;
                if (input.HasPatrolLeg) d.DesiredHeadingDeg = NormalizeDeg(input.PatrolHeadingDeg);
                d.SilentRunning = d.AvoidCavitation = true;
                d.WantCommsMast = input.Depth <= input.PeriscopeDepth + 1f && Math.Abs(input.SpeedKnots) <= input.MastMaxKnots;
                return d;
            }

            if (input.HasHuntHint)
            {
                d.State = SubAiState.HuntSearch;
                d.DesiredHeadingDeg = NormalizeDeg(input.HuntHintBearingDeg);
                float waterCap = input.HasPatrolLeg ? Math.Min(input.SeabedLimit, input.PatrolWaterDepthM) : input.SeabedLimit;
                d.OrderedDepth = ChoosePatrolDepth(input.LayerDepth, input.SurfacedDraft, input.EffectiveWorkingDepth, waterCap, true);
                d.AvoidCavitation = true;
                bool far = !float.IsNaN(input.HuntHintDistanceM) && input.HuntHintDistanceM > HuntFastRangeM;
                d.SilentRunning = !far;
                d.EngineOrder = far ? Platform.Telegraph.AheadTwoThirds : Platform.Telegraph.AheadOneThird;
                return d;
            }

            if (input.HasPatrolLeg)
            {
                d.State = SubAiState.HuntSearch;
                d.DesiredHeadingDeg = NormalizeDeg(input.PatrolHeadingDeg);
                d.OrderedDepth = ChoosePatrolDepth(input.LayerDepth, input.SurfacedDraft, input.EffectiveWorkingDepth,
                    Math.Min(input.SeabedLimit, input.PatrolWaterDepthM), false);
                d.SilentRunning = d.AvoidCavitation = true;
                float limit = input.CavitationKnots - 1.5f;
                d.EngineOrder = input.PatrolWaterDepthM <= input.SurfacedDraft + 8f ||
                    (input.SlowAheadKnots > limit && input.SpeedKnots >= limit)
                    ? Platform.Telegraph.Stop : Platform.Telegraph.AheadOneThird;
                return d;
            }

            // Legacy callers without a sampled course retain stock navigation.
            d.State = SubAiState.TransitPatrol;
            d.OrderedDepth = ChoosePatrolDepth(input.LayerDepth, input.SurfacedDraft, input.EffectiveWorkingDepth, input.SeabedLimit, false);
            d.EngineOrder = Platform.Telegraph.AheadTwoThirds;
            d.AvoidCavitation = true;
            d.SilentRunning = false;
            d.PumpMode = Platform.DamageControlPumpMode.Auto;
            return d;
        }

        private static bool Within(float d, float least, float most)
        {
            return d >= least && d <= most;
        }

        private static int Stock(Func<string, int> stockOf, string model)
        {
            return stockOf != null ? stockOf(model) : 0;
        }

        /// <summary>True for a model the AI must never choose: the strategic weapons.</summary>
        public static bool IsStrategicModel(string model)
        {
            return model == "Poseidon" || model == "SLB-36" || (model != null && model.StartsWith("SLB-36", StringComparison.Ordinal));
        }

        /// <summary>
        /// The weapon an autonomous submarine fires at a track, by range, from what it carries; null when nothing fits.
        /// Never a strategic weapon (Poseidon, SLB-36).
        /// </summary>
        public static string ChooseSubWeapon(bool targetIsSubmarine, float distanceM, float boatDepthM, Func<string, int> stockOf)
        {
            if (float.IsNaN(distanceM) || distanceM < 0f) return null;
            if (targetIsSubmarine)
            {
                if (Within(distanceM, 4000f, 15500f) && Stock(stockOf, "RDT-22") > 0) return "RDT-22";
                if (Within(distanceM, 4000f, 17500f) && Stock(stockOf, "AShM-300T") > 0) return "AShM-300T";
                if (Within(distanceM, 800f, 18000f) && Stock(stockOf, "HT-533") > 0) return "HT-533";
                if (Within(distanceM, 800f, 12000f) && Stock(stockOf, "ST-533G") > 0) return "ST-533G";
                if (Within(distanceM, 800f, 9000f) && Stock(stockOf, "ST-533") > 0) return "ST-533";
                return null;
            }
            if (Within(distanceM, 1800f, 18500f) && Stock(stockOf, "WH-650") > 0) return "WH-650";
            if (Within(distanceM, 1000f, 18000f) && Stock(stockOf, "HT-533") > 0) return "HT-533";
            if (boatDepthM <= 45f && Within(distanceM, 5500f, 16000f))
            {
                if (Stock(stockOf, "AGM-99") > 0) return "AGM-99";
                if (Stock(stockOf, "AShM-300") > 0) return "AShM-300";
            }
            if (Within(distanceM, 1000f, 12000f) && Stock(stockOf, "ST-533G") > 0) return "ST-533G";
            if (Within(distanceM, 1000f, 9000f) && Stock(stockOf, "ST-533") > 0) return "ST-533";
            return null;
        }

        // ================================================================ ASW surface ship

        /// <summary>
        /// Whether an ASW ship's hull sonar pings: with a submarine contact inside 14 km, and for 60 s after the last
        /// one there (<paramref name="secondsSinceContact"/>: seconds since a contact was last inside that range;
        /// infinity when there never was one).
        /// </summary>
        public static bool ShouldSurfaceActiveSonar(bool hasSubContact, float nearestSubDistanceM, float secondsSinceContact)
        {
            if (hasSubContact && nearestSubDistanceM <= SurfaceShipActiveSonarRangeM) return true;
            return secondsSinceContact >= 0f && secondsSinceContact < SurfaceShipSonarSilenceSec;
        }

        /// <summary>Core 0.0.30: the ships' stand-off rockets fly as far as the submarine's own cards say, m.</summary>
        public const float SurfaceRocketMinRangeM = 2000f, SurfaceRdt22MaxRangeM = 16000f, SurfaceAshm300tMaxRangeM = 18000f;
        /// <summary>The ship's LT-324 out of its deck tubes, m.</summary>
        public const float SurfaceLt324MinRangeM = 400f, SurfaceLt324MaxRangeM = 6500f;

        /// <summary>
        /// An ASW ship's weapon at a submarine track (Core 0.0.30: the submarine cards' ranges): RDT-22 2..16 km, AShM-300T
        /// 2..18 km, the LT-324 400 m..6.5 km (close in, or once the stand-off rockets are gone).
        /// </summary>
        public static string ChooseSurfaceAswWeapon(float distanceM, Func<string, int> stockOf)
        {
            if (float.IsNaN(distanceM) || distanceM < 0f) return null;
            if (Within(distanceM, SurfaceRocketMinRangeM, SurfaceRdt22MaxRangeM) && Stock(stockOf, "RDT-22") > 0) return "RDT-22";
            if (Within(distanceM, SurfaceRocketMinRangeM, SurfaceAshm300tMaxRangeM) && Stock(stockOf, "AShM-300T") > 0) return "AShM-300T";
            // also the fallback inside 2..6.5 km once the stand-off rockets are gone
            if (Within(distanceM, SurfaceLt324MinRangeM, SurfaceLt324MaxRangeM) && Stock(stockOf, "LT-324") > 0) return "LT-324";
            return null;
        }

        // ---- Core 0.0.30: looking for submarines before anybody has found one

        /// <summary>An ASW ship with no contact sweeps with its hull sonar for this long in every period, over water deeper than this.</summary>
        public const float SurfaceSearchPeriodSec = 120f, SurfaceSearchPulseSec = 40f, SurfaceSearchMinWaterM = 25f;

        /// <summary>
        /// Core 0.0.30: the open-ocean sweep of an ASW ship with nothing held: its hull sonar pings for the first 40 s of every
        /// 120 s (<paramref name="elapsedSec"/>: seconds since its own, staggered, search epoch) over water deeper than 25 m.
        /// </summary>
        public static bool ShouldSurfacePeriodicSearch(float elapsedSec, float waterDepthM)
        {
            return !float.IsNaN(elapsedSec) && !float.IsInfinity(elapsedSec) && elapsedSec >= 0f && waterDepthM > SurfaceSearchMinWaterM &&
                   (elapsedSec % SurfaceSearchPeriodSec) < SurfaceSearchPulseSec;
        }

        /// <summary>
        /// A fixed phase offset in [0, <paramref name="periodSec"/>) from a seed (a ship's instance id), so that escorts in
        /// company do not ping in lockstep. The same seed always gives the same offset.
        /// </summary>
        public static float SearchPhaseOffsetSec(int seed, float periodSec)
        {
            if (!(periodSec > 0f) || float.IsInfinity(periodSec)) return 0f;
            uint h = unchecked((uint)seed * 2654435761u);
            h ^= h >> 16;
            float offset = (float)((h % 10000u) / 10000.0 * periodSec);
            return offset < periodSec ? offset : 0f;
        }

        /// <summary>Search sonobuoys go down 4.5 km apart, 40 s apart, and never out of the last 40 % of the load (kept for a datum).</summary>
        public const float AirSearchBuoySpacingM = 4500f, AirSearchBuoyIntervalSec = 40f, AirSearchBuoyReserveShare = 0.40f;

        /// <summary>The buoys an ASW aircraft keeps back from searching for a real datum: 40 % of its load, rounded up.</summary>
        public static int AirSearchBuoyReserve(int buoyCapacity)
        {
            return (int)Math.Ceiling(Math.Max(0, buoyCapacity) * AirSearchBuoyReserveShare);
        }

        /// <summary>
        /// Core 0.0.30: an ASW aircraft with no datum lays a passive search barrier: buoys beyond its 40 % reserve, low enough,
        /// over water deeper than 25 m, 40 s after the last drop and 4.5 km from every buoy already down.
        /// </summary>
        public static bool ShouldDropAiSearchBuoy(int buoysLeft, int buoyCapacity, float heightM, float waterDepthM, float minExistingBuoyDistM,
            float secondsSinceLastDrop, out Acoustics.BuoyType chosenType)
        {
            chosenType = Acoustics.BuoyType.Passive;
            int reserve = AirSearchBuoyReserve(buoyCapacity);
            return buoyCapacity > 0 && buoysLeft > reserve && heightM <= Acoustics.BuoyField.MaxDropHeight && waterDepthM > 25f &&
                   secondsSinceLastDrop >= AirSearchBuoyIntervalSec && minExistingBuoyDistM >= AirSearchBuoySpacingM;
        }

        /// <summary>A helicopter with no datum dips for a search sweep during the first 45 s of every 150 s.</summary>
        public const float HeliSearchDipPeriodSec = 150f, HeliSearchDipPulseSec = 45f;

        /// <summary>Inside the search-dip pulse (<paramref name="elapsedSec"/>: seconds since the aircraft's own search epoch).</summary>
        public static bool InAiSearchDipPulse(float elapsedSec)
        {
            return !float.IsNaN(elapsedSec) && !float.IsInfinity(elapsedSec) && elapsedSec >= 0f && (elapsedSec % HeliSearchDipPeriodSec) < HeliSearchDipPulseSec;
        }

        /// <summary>
        /// Core 0.0.30: a hovering helicopter with no datum lowers its dipping sonar for an active search sweep: it has one, the
        /// water is deeper than 25 m, it is no higher than 55 m, no faster than 80 % of the cable's speed limit, and in the pulse.
        /// </summary>
        public static bool ShouldAiSearchDip(bool hasDip, float heightM, float groundKnots, float dipSpeedLimitKnots, float waterDepthM, float elapsedSec)
        {
            return hasDip && waterDepthM > 25f && heightM <= HeliDipMaxHeightM && groundKnots <= dipSpeedLimitKnots * HeliDipSafeSpeedShare &&
                   elapsedSec >= 0f && InAiSearchDipPulse(elapsedSec);
        }

        // ---- Core 0.0.30: what its side's radar and lookouts see

        /// <summary>
        /// The cooldown key of a radar (or optical) fix on a surfaced submarine: never a track id (those are positive), the
        /// negative of the unit's instance id.
        /// </summary>
        public static int RadarKey(int instanceId)
        {
            return instanceId == int.MinValue ? int.MinValue : -Math.Abs(instanceId);
        }

        /// <summary>Whether a radar fix (or none) is the nearer of it and an acoustic contact: no acoustic contact, or closer.</summary>
        public static bool RadarFixPreferred(bool hasRadarFix, float radarDistanceM, bool hasAcoustic, float acousticDistanceM)
        {
            if (!hasRadarFix || float.IsNaN(radarDistanceM)) return false;
            return !hasAcoustic || float.IsNaN(acousticDistanceM) || radarDistanceM < acousticDistanceM;
        }

        // ---- Core 0.0.30: closing a datum (the stock ship helm, only while it is idle)

        /// <summary>An idle escort heads for a submarine datum inside 18 km, to stop this short of it, re-vectored no oftener than 30 s or for less than 1 km.</summary>
        public const float EscortVectorMaxRangeM = 18000f, EscortVectorStandOffM = 5000f, EscortVectorIntervalSec = 30f, EscortVectorMinShiftM = 1000f;

        /// <summary>
        /// Core 0.0.30: whether an ASW escort's stock ship helm is given a datum: it holds one inside 18 km and beyond its 5 km
        /// stand-off, the stock AI has no target of its own, is not under a commanded destination and is idle (holding, or still
        /// on the AI's last vector), it is 30 s since the last vector and the datum has moved 1 km since.
        /// </summary>
        public static bool ShouldVectorEscortToDatum(bool hasDatum, float datumDistM, bool stockHasTarget, bool stockCommanded, bool stockIdle,
            float secondsSinceLastVector, float shiftFromLastVectorM)
        {
            if (!hasDatum || float.IsNaN(datumDistM) || stockHasTarget || stockCommanded || !stockIdle) return false;
            return datumDistM <= EscortVectorMaxRangeM && datumDistM > EscortVectorStandOffM &&
                   secondsSinceLastVector >= EscortVectorIntervalSec && shiftFromLastVectorM >= EscortVectorMinShiftM;
        }

        /// <summary>The point <paramref name="standOffM"/> short of a datum on the line from the ship (the ship itself when already that close).</summary>
        public static void EscortVectorPoint(double shipX, double shipZ, double datumX, double datumZ, float standOffM, out double x, out double z)
        {
            double dx = datumX - shipX, dz = datumZ - shipZ, d = Math.Sqrt(dx * dx + dz * dz);
            if (!(d > standOffM) || double.IsNaN(d))
            {
                x = shipX;
                z = shipZ;
                return;
            }
            double k = (d - standOffM) / d;
            x = shipX + dx * k;
            z = shipZ + dz * k;
        }

        // ---- Core 0.0.30: the stock pilot of an ASW aircraft with nothing else to do

        /// <summary>A datum older than this no longer steers the aircraft, s; one further than this never does, m.</summary>
        public const float AirVectorDatumHoldSec = 45f, AirVectorMaxRangeM = 25000f;

        /// <summary>
        /// Core 0.0.30: whether the stock pilot of an ASW aircraft with no target of its own is pointed at the ASW AI's datum:
        /// nobody aboard, the ASW AI working it, a datum fresher than 45 s and within 25 km.
        /// </summary>
        public static bool ShouldVectorAircraftToDatum(bool playerAboard, bool aswAiActive, bool hasDatum, float datumAgeSec, float datumDistM)
        {
            return !playerAboard && aswAiActive && hasDatum && datumAgeSec >= 0f && datumAgeSec <= AirVectorDatumHoldSec &&
                   datumDistM >= 0f && datumDistM <= AirVectorMaxRangeM;
        }

        /// <summary>How long an ASW ship waits before its next weapon of this model at the same track, s.</summary>
        public static float SurfaceAswCooldown(string model)
        {
            return model == "LT-324" ? SurfaceLightTorpedoCooldownSec : SurfaceRocketCooldownSec;
        }

        /// <summary>Core 0.0.30: a Dynamo-S lays its next ATR-10 salvo on a submarine no sooner than this, s.</summary>
        public const float SurfaceAtr10CooldownSec = 20f;
        /// <summary>Inside this a shallow submarine is close in: the ATR-10 goes even with an LT-324 ready, m.</summary>
        public const float Atr10SubCloseInM = 1500f;
        /// <summary>ATR-10 rockets a Dynamo-S always keeps back for its torpedo defence (two salvos).</summary>
        public const int Atr10TorpedoDefenceReserve = 8;

        /// <summary>
        /// Core 0.0.30: a Dynamo-S fires a four-rocket ATR-10 salvo at a hostile submarine contact (pure): its estimated depth
        /// is known (from its own active sonar) and no deeper than 60 m, it is 350..2500 m away, the ship has rockets beyond its
        /// torpedo-defence reserve, and either its LT-324 is cooling down (or gone) or the boat is close in.
        /// </summary>
        public static bool ShouldFireAtr10AtSubmarine(string unitKey, float distanceM, float estimatedDepthM, int atr10Stock, bool lt324CoolingDown)
        {
            if (unitKey != "UT_DynamoS" || atr10Stock <= Atr10TorpedoDefenceReserve) return false;
            if (float.IsNaN(estimatedDepthM) || float.IsInfinity(estimatedDepthM) || estimatedDepthM < 0f) return false;
            if (!Undertow.Stores.CountermeasureLogic.CanAtr10EngageSubmarine(distanceM, estimatedDepthM)) return false;
            return lt324CoolingDown || distanceM <= Atr10SubCloseInM;
        }

        // ================================================================ ASW aircraft

        /// <summary>QuadVTOL1 also requires a fitted ventral kit at attachment.</summary>
        public static bool IsAiAswAircraft(string unitKey)
        {
            return unitKey=="QuadVTOL1" || Content.AircraftUnits.IsSharedAswAircraft(unitKey);
        }

        public static bool IsLegacyAswAircraft(string unitKey)
        {
            return Content.AircraftUnits.IsRetiredAircraft(unitKey);
        }

        /// <summary>
        /// The preset (index into <paramref name="presets"/>, ascending depths) for a wanted depth: the shallowest at or
        /// below it that still clears the bottom by 15 m; else the deepest that does; 0 when none does.
        /// </summary>
        public static int ChooseDepthPreset(float[] presets, float wantedDepthM, float waterDepthM)
        {
            if (presets == null || presets.Length == 0) return 0;
            float floor = float.IsNaN(waterDepthM) ? float.PositiveInfinity : waterDepthM - 15f;
            int deepestFitting = -1;
            for (int i = 0; i < presets.Length; i++)
            {
                if (presets[i] > floor) break;
                deepestFitting = i;
                if (presets[i] >= wantedDepthM) return i;
            }
            return deepestFitting >= 0 ? deepestFitting : 0;
        }

        /// <summary>
        /// The depth an AI sonobuoy hangs at: under the layer where there is one (layer + 20 m), else 25 m; as a preset of
        /// <paramref name="presets"/> (the buoy field's 25 / 150 / 300 m) that clears the bottom.
        /// </summary>
        public static int ChooseAiBuoyDepth(float[] presets, float layerDepthM, float waterDepthM)
        {
            float wanted = layerDepthM > LayerUsableM ? layerDepthM + 20f : 25f;
            return ChooseDepthPreset(presets, wanted, waterDepthM);
        }

        /// <summary>
        /// Whether an ASW aircraft drops a sonobuoy now: buoys left, low enough, water deep enough, 22 s since the last,
        /// 3.2 km from every buoy already down, a datum within 18 km. Active inside 5 km of the datum, passive further out.
        /// </summary>
        public static bool ShouldDropAiBuoy(int buoysLeft, float heightM, float waterDepthM, float nearestDatumDistM, float minExistingBuoyDistM,
            float secondsSinceLastDrop, bool hasDatum, out Acoustics.BuoyType chosenType)
        {
            chosenType = Acoustics.BuoyType.Passive;
            if (buoysLeft <= 0 || !(heightM <= Acoustics.BuoyField.MaxDropHeight) || !(waterDepthM > 25f) ||
                !(secondsSinceLastDrop >= AirBuoyIntervalSec) || !(minExistingBuoyDistM >= AirBuoySpacingM) ||
                !hasDatum || !(nearestDatumDistM <= AirBuoyDatumRangeM)) return false;
            chosenType = nearestDatumDistM <= AirActiveBuoyRangeM ? Acoustics.BuoyType.Active : Acoustics.BuoyType.Passive;
            return true;
        }

        /// <summary>
        /// A helicopter's dipping sonar: recover it when too fast, too high, over shallow water or with no datum near;
        /// lower it in a low slow hover near a datum; ping inside 10 km of the datum; set it under the layer.
        /// </summary>
        public static void EvaluateAiDipping(bool hasDip, float heightM, float groundKnots, float dipSpeedLimitKnots, float waterDepthM,
            bool hasDatum, float datumDistM, float layerDepthM, bool dipWet,
            out bool wantDeploy, out bool wantRecover, out bool wantActivePing, out float targetDipDepth)
        {
            wantRecover = dipWet && (groundKnots >= dipSpeedLimitKnots * HeliDipRetractSpeedShare || heightM > HeliDipMaxHeightM + 10f ||
                                     waterDepthM <= 20f || !hasDatum || datumDistM > HeliDipDatumRangeM + 2000f);
            wantDeploy = hasDip && !wantRecover && hasDatum && datumDistM <= HeliDipDatumRangeM && heightM <= HeliDipMaxHeightM &&
                         groundKnots <= dipSpeedLimitKnots * HeliDipSafeSpeedShare && waterDepthM > 25f;
            wantActivePing = dipWet && hasDatum && datumDistM <= HeliDipActiveRangeM;
            targetDipDepth = layerDepthM > LayerUsableM
                ? Mathf.Clamp(layerDepthM + 15f, 30f, Mathf.Max(30f, waterDepthM - 15f))
                : Mathf.Clamp(50f, 25f, Mathf.Max(25f, waterDepthM - 15f));
        }

        /// <summary>The heavier airborne depth charges an ASW aircraft drops close and low when it has no DCB-200 (Pass 3A-2).</summary>
        public static readonly string[] AirHeavyChargeOrder = { "DCB-500", "DCB-C6", "DCB-1500" };

        /// <summary>
        /// An ASW aircraft's weapon: only on a confirmed submarine or a fresh MAD mark under it. A depth charge close and
        /// low - DCB-200 first, then (Pass 3A-2) the heavier DCB-500, the DCB-C6 spread pod and the DCB-1500 - LT-324
        /// inside 5 km, LT-324G inside 8.5 km, each falling back to the next that is in stock.
        /// </summary>
        public static string ChooseAirAswWeapon(float distanceM, float heightM, bool confirmedSub, bool freshMadMark, Func<string, int> stockOf)
        {
            if (float.IsNaN(distanceM) || distanceM < 0f) return null;
            if (!confirmedSub && !(freshMadMark && distanceM <= AirMadDropRangeM)) return null;
            if (distanceM <= 900f && heightM <= 450f)
            {
                if (Stock(stockOf, "DCB-200") > 0) return "DCB-200";
                for (int i = 0; i < AirHeavyChargeOrder.Length; i++)
                    if (Stock(stockOf, AirHeavyChargeOrder[i]) > 0) return AirHeavyChargeOrder[i];
                if (confirmedSub && Stock(stockOf, "DCB-N15") > 0) return "DCB-N15";
            }
            if (distanceM <= 5000f && Stock(stockOf, "LT-324") > 0) return "LT-324";
            if (distanceM <= 8500f && Stock(stockOf, "LT-324G") > 0) return "LT-324G";
            return null;
        }
    }
}
