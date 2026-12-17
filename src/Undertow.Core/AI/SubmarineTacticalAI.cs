using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Undertow.Acoustics;
using Undertow.Ocean;
using Undertow.Platform;
using Undertow.Stores;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.AI
{
    /// <summary>
    /// The live autonomous submarine (Core 0.0.29): a thin Unity shell around <see cref="TacticalAiLogic.EvaluateSubmarine"/>.
    /// Runs only on the peer that simulates the boat, decides twice a second and steers every frame. It knows only what
    /// the boat's own sensors know: its own picture (<c>AcousticCarrier.Own</c>), its side's picture, and its torpedo
    /// defence's warnings; it never reads where an enemy really is, and gates strategic payloads on mission escalation.
    /// A person taking the helm always wins: while <see cref="SubmarinePlatform.ManualHelm"/> is set it does nothing.
    /// </summary>
    public sealed class SubmarineTacticalAI : MonoBehaviour
    {
        /// <summary>Config switch [AI] SubmarineTacticalAI.</summary>
        internal static bool Enabled = true;
        /// <summary>Forced off (tests); also off by default while the in-game test harness is installed.</summary>
        internal static bool Suppressed;
        internal const string SelfTestPluginId = "com.undertow.selftest";

        public const float DecisionIntervalSec = 0.5f;
        public const float DecoyCooldownSec = 20f;
        /// <summary>A launch the stores or tubes refused is tried again after this, s.</summary>
        public const float FailedShotRetrySec = 4f;
        /// <summary>How long the boat holds its depth to let the tubes fire, s.</summary>
        public const float SteadyHoldSec = 15f;
        /// <summary>Patrolling this long with nothing else to do hands the steering back to the stock ship AI, s.</summary>
        public const float StockNavigationAfterSec = 20f;
        /// <summary>Rudder slew, full span per second.</summary>
        public const float RudderSlewPerSec = 1.5f;

        public SubAiState State { get; private set; }
        public bool Active { get; private set; }
        public int ShotsFired { get; private set; }
        public SubAiDecision LastDecision { get; private set; }
        /// <summary>The own-picture track it works on; 0 = none.</summary>
        public int TargetTrackId { get; private set; }
        public string LastWeapon { get; private set; }

        private SubmarinePlatform boat;
        private Func<string, int> stockOf;
        private ShipAI stockNavigator;
        private bool stockNavigatorLooked;
        private float nextDecision, nextDecoy, nextShot, nextLandVls, nextStrategic, holdUntil, holdDepth, patrolSince = -1f;
        private float desiredHeading;
        private readonly float[] legDepths = new float[8];
        private float patrolHeading, patrolWater, nextSounding, nextLeg, searchBaseHeading;
        private int searchLegIndex;
        private float lastSync, mastExposedSince = -1f, targetUnactionableSince = -1f;
        private int unactionableTrackId, engagedSurfaceTrackId;
        private readonly Dictionary<int, float> staleCooldowns = new Dictionary<int, float>();
        private bool wasSnorkelling, pingingByAi, justClearedLocalShips;
        private bool vlfIntelValid;
        private double vlfIntelX, vlfIntelZ;
        private float vlfIntelUntil;
        private static int harness;      // 0 not looked yet, 1 absent, 2 installed

        internal static void Bind(ConfigFile config)
        {
            Enabled = config.Bind("AI", "SubmarineTacticalAI", true,
                "Undertow's own tactical AI commands AI submarines (dive, patrol, snorkel, stalk, fire on hostile tracks, evade). " +
                "It acts only on its own sonar picture and torpedo warnings and reserves strategic payloads for eligible native AI after escalation.").Value;
        }

        internal void Bind(SubmarinePlatform platform)
        {
            boat = platform;
            stockOf = StockOf;
        }

        private static bool HarnessInstalled()
        {
            if (harness == 0)
            {
                try { harness = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(SelfTestPluginId) ? 2 : 1; }
                catch (Exception) { harness = 1; }
            }
            return harness == 2;
        }

        /// <summary>The boat may be commanded by the AI right now (before the helm question).</summary>
        private bool Controllable()
        {
            return Enabled && !Suppressed && !HarnessInstalled() && boat && boat.enabled && boat.Ready && boat.Spec != null &&
                   boat.Power != null && boat.Masts != null && boat.Ship && !boat.Ship.disabled && boat.Ship.IsServer && boat.Ship.LocalSim &&
                   // a player's own commissioned boat is theirs to command
                   (!FleetVessel.IsPrivate(boat.Ship.NetworkUniqueName) || DisconnectRecovery.AllowsAiTakeover(boat));
        }

        private void Update()
        {
            if (!boat) return;
            if (boat.ManualHelm) { Active = false; return; }
            if (!Controllable())
            {
                if (Active) Release();
                return;
            }
            if (!Active)
            {
                // Time spent at a human helm does not count toward either timer.
                lastSync = Time.time;
                mastExposedSince = -1f;
                nextLeg = nextDecision = 0f;
            }
            Active = true;
            if (Time.time >= nextDecision)
            {
                nextDecision = Time.time + DecisionIntervalSec;
                Decide();
            }
            if (boat.AiHelm)
            {
                float wanted = TacticalAiLogic.ComputeRudderForHeading(boat.HeadingDeg, desiredHeading);
                boat.RudderOrder = Mathf.MoveTowards(boat.RudderOrder, wanted, RudderSlewPerSec * Time.deltaTime);
            }
        }

        private void OnDisable()
        {
            if (boat && Active && !boat.ManualHelm) Release();
            Active = false;
        }

        /// <summary>Gives the boat back to the stock ship AI; the orders in force stay.</summary>
        private void Release()
        {
            Active = false;
            if (boat.Masts != null && LastDecision.WantCommsMast) boat.Masts.Order(MastKind.Comms, false);
            mastExposedSince = -1f;
            if (boat.AiHelm) boat.SetAiHelm(false);
            if (pingingByAi)
            {
                var driver = AcousticDriver.Instance;
                if (driver && boat.Ship) driver.SetActiveSonar(driver.CarrierOf(boat.Ship), false);
                pingingByAi = false;
            }
        }

        // ---------------------------------------------------------------- deciding

        private void Decide()
        {
            AcousticDriver driver = AcousticDriver.Instance;
            AcousticCarrier carrier = driver ? driver.CarrierOf(boat.Ship) : null;
            GlobalPosition here = boat.Ship.transform.position.ToGlobalPosition();
            double hx = here.x, hz = here.z;

            SubAiInput input = new SubAiInput();
            input.Nuclear = boat.Spec.Nuclear;
            input.Battery = boat.Power.Battery;
            input.Snorkelling = boat.Power.DieselRunning && !boat.Surfaced;
            input.Depth = boat.Depth;
            input.SurfacedDraft = boat.SurfacedDraft;
            input.PeriscopeDepth = boat.Spec.PeriscopeDepth;
            input.EffectiveWorkingDepth = boat.EffectiveWorkingDepth;
            input.SeabedLimit = boat.SeabedLimit;
            input.LayerDepth = driver ? driver.LayerDepthAt(hx, hz) : AcousticDriver.LayerDepthNow;
            input.HeadingDeg = boat.HeadingDeg;
            input.SpeedKnots = boat.SpeedKnots;
            input.CavitationKnots = boat.CavitationKnotsNow;
            SubmarineFlooding flooding = boat.Flooding;
            input.TotalFloodFraction = flooding != null ? flooding.TotalFloodFraction : 0f;
            input.HasActiveBreach = flooding != null && flooding.HasActiveBreach;
            input.NetBuoyancyFraction = flooding != null ? flooding.NetBuoyancyFraction : 1f;
            input.BlowAirFraction = flooding != null ? flooding.BlowAirFraction : 0f;
            TorpedoDefenseController defense = boat.Defense;
            if (defense && defense.ThreatCount > 0)
            {
                input.ThreatCount = defense.ThreatCount;
                input.NearestThreatBearingDeg = defense.NearestThreatBearingDeg;
                input.NearestThreatDistanceM = defense.NearestThreatDistanceM;
            }
            else input.NearestThreatDistanceM = float.PositiveInfinity;
            input.WasSnorkelling = wasSnorkelling;

            // ---- the picture: own tracks for the target, own and side tracks for who is near
            TrackPicture own = carrier != null ? carrier.Own : null;
            TrackPicture side = carrier != null && driver && carrier.Side >= 0 && carrier.Side < driver.SidePictures.Count ? driver.SidePictures[carrier.Side] : null;
            input.NearestEnemyClose = EnemyWithin(own, hx, hz, TacticalAiLogic.SnorkelAbortEnemyRangeM) ||
                                      EnemyWithin(side, hx, hz, TacticalAiLogic.SnorkelAbortEnemyRangeM);
            Track target = PickTarget(own, hx, hz);
            if (engagedSurfaceTrackId > 0)
            {
                Track engaged = own != null ? own.Find(engagedSurfaceTrackId) : null;
                if (engaged == null || !HostileVessel(engaged))
                {
                    engagedSurfaceTrackId = 0;
                    if (!HasHostileSurfaceShip(own)) justClearedLocalShips = true;
                }
            }
            string weapon = null;
            if (target != null)
            {
                double dx = target.X - hx, dz = target.Z - hz;
                float distance = (float)Math.Sqrt(dx * dx + dz * dz);
                bool isSub = IsSubmarine(target);
                input.HasTarget = true;
                input.TargetIsSubmarine = isSub;
                input.TargetBearingDeg = TacticalAiLogic.BearingDeg(dx, dz);
                input.TargetDistanceM = distance;
                weapon = TacticalAiLogic.ChooseSubWeapon(isSub, distance, boat.Depth, stockOf);
                TrackStoreCard card = weapon != null ? TrackStoreCard.For(weapon) : null;
                input.TargetFireable = weapon != null && card != null && card.WithinDistance(distance) && TrackDesignator.CanFireTrack(target) &&
                                       Time.time >= nextShot && boat.Tubes != null &&
                                       TorpedoRun.ActiveCountAgainstTrack(boat.Ship, target.Id) < TacticalAiLogic.MaxActiveWeaponsPerTarget;
                if (target.Id != unactionableTrackId)
                {
                    unactionableTrackId = target.Id;
                    targetUnactionableSince = -1f;
                }
                if (!input.TargetFireable)
                {
                    if (targetUnactionableSince < 0f) targetUnactionableSince = Time.time;
                    else if (TacticalAiLogic.ShouldDropUnactionableTarget(input.TargetFireable, Time.time - targetUnactionableSince))
                    {
                        staleCooldowns[target.Id] = Time.time + 60f;
                        TargetTrackId = 0;
                        unactionableTrackId = 0;
                        target = null;
                        input.HasTarget = false;
                        targetUnactionableSince = -1f;
                    }
                }
                else targetUnactionableSince = -1f;
                if (target != null)
                {
                    TargetTrackId = target.Id;
                    if (!isSub) justClearedLocalShips = false;
                }
            }
            else
            {
                unactionableTrackId = 0;
                targetUnactionableSince = -1f;
                TargetTrackId = 0;
            }

            bool escortPatrol = DisconnectRecovery.IsAiEscortPatrol(boat);
            bool privateBoat = FleetVessel.IsPrivate(boat.Ship.NetworkUniqueName);

            // ---- strategic strike targets (native AI Warden / Maelstrom ONLY, strictly after stock strategic threshold)
            MirvAimEntry[] strategicAims = null;
            StrategicPayloadBay bay = boat.PayloadBay;
            bool allowStrategic = TacticalAiLogic.CanAiUseStrategic(
                privateBoat || escortPatrol,
                NetworkSceneSingleton<MissionManager>.i && MissionManager.AllowStrategic(),
                bay != null && bay.Enabled,
                bay != null && bay.HasLoadedSlot,
                boat.Spec.Nuclear);
            if (allowStrategic && input.ThreatCount == 0 && Time.time >= nextStrategic)
            {
                bool isWarden = boat.Spec.Key == "UT_Warden";
                strategicAims = PickStrategicAims(driver, own, side, hx, hz, isWarden);
                if (strategicAims != null && strategicAims.Length > 0)
                {
                    double sdx = strategicAims[0].Point.x - hx, sdz = strategicAims[0].Point.z - hz;
                    input.AllowStrategicStrike = true;
                    input.IsWarden = isWarden;
                    input.StrategicStockAvailable = true;
                    input.HasStrategicTarget = true;
                    input.StrategicBearingDeg = TacticalAiLogic.BearingDeg(sdx, sdz);
                    input.StrategicDistanceM = (float)Math.Sqrt(sdx * sdx + sdz * sdz);
                    input.StrategicReady = isWarden
                        ? TacticalAiLogic.IsStrategicLaunchDepthReady(true, boat.Depth, boat.Spec.WorkingDepth, boat.Surfaced)
                        : (TacticalAiLogic.IsStrategicLaunchDepthReady(false, boat.Depth, boat.Spec.WorkingDepth, boat.Surfaced) &&
                           TorpedoRun.BoatSteadyForTubes(boat));
                }
            }

            // ---- opportunistic conventional VLS shore-facility target (when no enemy ships or threats are close)
            string landVlsWeapon = null;
            GlobalPosition landVlsPoint = default(GlobalPosition);
            if (!escortPatrol && target == null && !input.NearestEnemyClose && input.ThreatCount == 0 && Time.time >= nextLandVls)
            {
                if (PickLandVlsTarget(hx, hz, out landVlsPoint, out landVlsWeapon))
                {
                    double ldx = landVlsPoint.x - hx, ldz = landVlsPoint.z - hz;
                    input.HasLandVlsTarget = true;
                    input.LandVlsBearingDeg = TacticalAiLogic.BearingDeg(ldx, ldz);
                    input.LandVlsDistanceM = (float)Math.Sqrt(ldx * ldx + ldz * ldz);
                    input.LandVlsReady = true;
                }
            }

            SubAiDecision d = TacticalAiLogic.EvaluateSubmarine(input);
            // Only sample the sea when the higher priority states have yielded to patrol.
            if (d.State == SubAiState.TransitPatrol && driver && !escortPatrol)
            {
                ReadPatrolConditions(ref input, driver, carrier, side, hx, hz);
                d = TacticalAiLogic.EvaluatePatrol(input);
            }
            else nextLeg = 0f;
            if (!d.WantCommsMast) mastExposedSince = -1f;

            if (d.State == SubAiState.StalkEngage && Time.time < holdUntil)
            {
                d.OrderedDepth = holdDepth;
                d.CrashDive = false;
            }
            Apply(d, carrier, driver);

            // ---- firing (after movement/depth orders are applied, enforcing final depth & steady-state preconditions)
            if (d.State == SubAiState.StalkEngage && d.WantFireWeapon && target != null && weapon != null)
            {
                int before = ShotsFired;
                Fire(ref d, weapon, target.Id);
                if (ShotsFired > before && target.Kind == SourceKind.SurfaceShip && !IsSubmarine(target))
                    engagedSurfaceTrackId = target.Id;
            }
            else if (d.State == SubAiState.StrategicStrike && d.WantFireStrategic && strategicAims != null && bay != null)
            {
                if (bay.TryLaunchForAI(strategicAims))
                {
                    ShotsFired++;
                    LastWeapon = bay.Model;
                    nextStrategic = Time.time + TacticalAiLogic.StrategicSalvoCooldownSec;
                }
                else nextStrategic = Time.time + FailedShotRetrySec;
            }
            else if (d.State == SubAiState.LandAttackVls && d.WantFireLandVls && landVlsWeapon != null)
            {
                if (TorpedoRun.TryLaunchPointForAI(boat, landVlsWeapon, landVlsPoint))
                {
                    ShotsFired++;
                    LastWeapon = landVlsWeapon;
                    nextLandVls = Time.time + TacticalAiLogic.LandVlsCooldownSec;
                }
                else nextLandVls = Time.time + FailedShotRetrySec;
            }
            else if (d.State != SubAiState.StalkEngage) holdUntil = 0f;

            wasSnorkelling = d.State == SubAiState.SnorkelCharge;
            State = d.State;
            LastDecision = d;
        }

        private void ReadPatrolConditions(ref SubAiInput input, AcousticDriver driver, AcousticCarrier carrier, TrackPicture side, double x, double z)
        {
            float now = Time.time;
            input.MastMaxKnots = boat.Spec.MastMaxKnots;
            input.SlowAheadKnots = PowerPlant.OrderedKnots(boat.Spec, Telegraph.AheadOneThird);
            input.JustClearedLocalShips = justClearedLocalShips;
            if (carrier != null && carrier.Side >= 0 && boat.Masts.Fitted(MastKind.Comms) && !boat.Masts.Damaged(MastKind.Comms))
            {
                float interval;
                input.FriendlyVlfAlive = ShoreFacilityLogic.VlfReceivesDownlink(
                    ShoreFacilityDriver.EvaluateBoatVlf(carrier.Side, x, z, input.PeriscopeDepth, false, out interval));
            }
            // Start the hold only once the mast is physically up, excluding ascent and mast travel.
            if (State == SubAiState.VlfCommsSync && input.FriendlyVlfAlive && !input.NearestEnemyClose &&
                input.ThreatCount == 0 && boat.Masts.Exposed(MastKind.Comms, input.Depth))
            {
                if (mastExposedSince < 0f) mastExposedSince = now;
                if (now - mastExposedSince >= TacticalAiLogic.VlfSyncHoldSec)
                {
                    lastSync = now;
                    mastExposedSince = -1f;
                    justClearedLocalShips = false;
                    RefreshVlfBattlefieldIntel(side, x, z, now);
                }
            }
            else mastExposedSince = -1f;
            input.TimeSinceLastVlfSyncSec = now - lastSync;

            // Proactive ship-hunting hint from side picture or fresh VLF comms downlink
            double huntX = 0.0, huntZ = 0.0;
            bool hasHint = false;
            Track sideTarget = PickTarget(side, x, z);
            if (sideTarget != null)
            {
                huntX = sideTarget.X;
                huntZ = sideTarget.Z;
                hasHint = true;
            }
            else if (vlfIntelValid && now < vlfIntelUntil)
            {
                double vdx = vlfIntelX - x, vdz = vlfIntelZ - z;
                if (vdx * vdx + vdz * vdz > 2500.0 * 2500.0)
                {
                    huntX = vlfIntelX;
                    huntZ = vlfIntelZ;
                    hasHint = true;
                }
                else vlfIntelValid = false;
            }
            if (hasHint)
            {
                double hdx = huntX - x, hdz = huntZ - z;
                float wantBearing = TacticalAiLogic.BearingDeg(hdx, hdz);
                float safeDepth = TacticalAiLogic.ChoosePatrolDepth(input.LayerDepth, input.SurfacedDraft,
                    input.EffectiveWorkingDepth, input.SeabedLimit, true);
                for (int i = 0; i < legDepths.Length; i++)
                {
                    double angle = TacticalAiLogic.PatrolCourseDeg(wantBearing, i) * Math.PI / 180d;
                    double dx = Math.Sin(angle), dz = Math.Cos(angle);
                    float water = float.PositiveInfinity;
                    for (int m = 100; m <= 600; m += 100)
                        water = Math.Min(water, driver.WaterDepth(x + dx * m, z + dz * m));
                    legDepths[i] = water;
                }
                int leg = TacticalAiLogic.ChoosePatrolLeg(legDepths, safeDepth);
                if (leg >= 0)
                {
                    input.HasHuntHint = true;
                    input.HuntHintBearingDeg = TacticalAiLogic.PatrolCourseDeg(wantBearing, leg);
                    input.HuntHintDistanceM = (float)Math.Sqrt(hdx * hdx + hdz * hdz);
                }
            }

            if (now >= nextLeg)
            {
                if (nextLeg == 0f)
                {
                    searchBaseHeading = input.HeadingDeg;
                    searchLegIndex = 0;
                    patrolHeading = searchBaseHeading;
                }
                else
                {
                    searchLegIndex++;
                    patrolHeading = TacticalAiLogic.ExpandSearchHeadingDeg(searchBaseHeading, searchLegIndex);
                }
                nextLeg = now + TacticalAiLogic.ExpandSearchLegDurationSec(searchLegIndex);
                nextSounding = now;
            }
            if (now >= nextSounding)
            {
                nextSounding = now + 5f;
                float depth = TacticalAiLogic.ChoosePatrolDepth(input.LayerDepth, input.SurfacedDraft,
                    input.EffectiveWorkingDepth, input.SeabedLimit, false);
                for (int i = 0; i < legDepths.Length; i++)
                {
                    double angle = TacticalAiLogic.PatrolCourseDeg(patrolHeading, i) * Math.PI / 180d;
                    double dx = Math.Sin(angle), dz = Math.Cos(angle);
                    float water = float.PositiveInfinity;
                    for (int m = 100; m <= 600; m += 100)
                        water = Math.Min(water, driver.WaterDepth(x + dx * m, z + dz * m));
                    legDepths[i] = water;
                }
                int leg = TacticalAiLogic.ChoosePatrolLeg(legDepths, depth);
                patrolWater = leg < 0 ? 0f : legDepths[leg];
                if (leg >= 0) patrolHeading = TacticalAiLogic.PatrolCourseDeg(patrolHeading, leg);
            }
            input.HasPatrolLeg = true;
            input.PatrolHeadingDeg = patrolHeading;
            input.PatrolWaterDepthM = patrolWater;
        }

        /// <summary>
        /// Authorized VLF intelligence pull (B05): consumes ONLY the friendly shared picture (side acoustic picture and
        /// FactionHQ recognized contacts). Never leaks undetected enemy units; an empty broadcast stays empty.
        /// </summary>
        private void RefreshVlfBattlefieldIntel(TrackPicture side, double hx, double hz, float now)
        {
            double bestD2 = double.PositiveInfinity;
            bool hasSideShip = false, hasHqShip = false;
            double bx = 0.0, bz = 0.0;
            Track sideTarget = PickTarget(side, hx, hz);
            if (sideTarget != null)
            {
                double sdx = sideTarget.X - hx, sdz = sideTarget.Z - hz;
                bestD2 = sdx * sdx + sdz * sdz;
                bx = sideTarget.X;
                bz = sideTarget.Z;
                hasSideShip = true;
            }
            FactionHQ myHq = boat.Ship.NetworkHQ;
            if (myHq && myHq.trackingDatabase != null)
            {
                foreach (TrackingInfo observed in myHq.trackingDatabase.Values)
                {
                    Unit enemy;
                    if (observed == null || !observed.Observed() || !observed.TryGetUnit(out enemy) ||
                        !enemy || enemy.disabled || enemy.Networkdisabled || enemy.NetworkHQ == myHq) continue;
                    Ship s = enemy as Ship;
                    if (!s || SubmarineRegistry.PlatformOf(s) != null) continue;
                    GlobalPosition fix = observed.lastKnownPosition;
                    if (float.IsNaN(fix.x) || float.IsNaN(fix.z) || float.IsInfinity(fix.x) || float.IsInfinity(fix.z)) continue;
                    double dx = fix.x - hx, dz = fix.z - hz, d2 = dx * dx + dz * dz;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bx = fix.x;
                        bz = fix.z;
                    }
                    hasHqShip = true;
                }
            }
            if (TacticalAiLogic.HasAuthorizedVlfIntel(hasSideShip, hasHqShip))
            {
                vlfIntelValid = true;
                vlfIntelX = bx;
                vlfIntelZ = bz;
                vlfIntelUntil = now + 240f;
            }
            else vlfIntelValid = false;
        }

        /// <summary>
        /// Conventional VLS shore-facility selector (R2-03): reads ONLY authorized friendly HQ recognized contacts
        /// (myHq.trackingDatabase with observed.Observed() and lastKnownPosition). Never enumerates UnitRegistry.allUnits.
        /// </summary>
        private bool PickLandVlsTarget(double hx, double hz, out GlobalPosition bestPoint, out string bestWeapon)
        {
            bestPoint = default(GlobalPosition);
            bestWeapon = null;
            FactionHQ myHq = boat.Ship.NetworkHQ;
            if (!myHq) return false;
            if (StockOf("AShM-300") <= 0 && StockOf("AGM-99") <= 0) return false;
            int bestScore = 59;
            double bestD2 = double.PositiveInfinity;
            if (myHq.trackingDatabase != null)
            {
                foreach (TrackingInfo observed in myHq.trackingDatabase.Values)
                {
                    Unit enemy;
                    if (observed == null || !observed.Observed() || !observed.TryGetUnit(out enemy)) continue;
                    Building b = enemy as Building;
                    if (!b || b.disabled || !b.NetworkHQ || b.NetworkHQ == myHq) continue;
                    GlobalPosition g = observed.lastKnownPosition;
                    if (float.IsNaN(g.x) || float.IsNaN(g.z) || float.IsInfinity(g.x) || float.IsInfinity(g.z)) continue;
                    double dx = g.x - hx, dz = g.z - hz;
                    float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                    string w = TacticalAiLogic.ChooseLandVlsWeapon(dist, stockOf);
                    if (w == null) continue;
                    string key = b.definition ? b.definition.jsonKey : null;
                    bool isShore = b.GetComponent<Content.ShoreFacility>() != null;
                    bool isRadar = b.GetComponentInChildren<Radar>(true) != null;
                    bool isAirbase = b.GetComponentInChildren<Airbase>(true) != null;
                    int score = TacticalAiLogic.ScoreShoreFacilityPriority(key, b.unitName, isAirbase, isRadar, isShore);
                    if (score < 60) continue;
                    double d2 = dx * dx + dz * dz;
                    if (score > bestScore || (score == bestScore && d2 < bestD2))
                    {
                        bestScore = score;
                        bestD2 = d2;
                        bestPoint = g;
                        bestWeapon = w;
                    }
                }
            }
            // Fixed public map airbases belonging to enemy HQs (never mobile carrier/ship AttachedAirbase)
            foreach (FactionHQ otherHq in FactionRegistry.GetAllHQs())
            {
                if (!otherHq || otherHq == myHq) continue;
                foreach (Airbase ab in otherHq.GetAirbases())
                {
                    GlobalPosition g;
                    string label;
                    int score = EvaluateStaticEnemyAirbase(ab, otherHq, out g, out label);
                    if (score < 60) continue;
                    double dx = g.x - hx, dz = g.z - hz;
                    float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                    string w = TacticalAiLogic.ChooseLandVlsWeapon(dist, stockOf);
                    if (w == null) continue;
                    double d2 = dx * dx + dz * dz;
                    if (score > bestScore || (score == bestScore && d2 < bestD2))
                    {
                        bestScore = score;
                        bestD2 = d2;
                        bestPoint = g;
                        bestWeapon = w;
                    }
                }
            }
            return bestWeapon != null;
        }

        private static int EvaluateStaticEnemyAirbase(Airbase ab, FactionHQ expectedHq, out GlobalPosition pos, out string label)
        {
            pos = default(GlobalPosition);
            label = null;
            if (!ab || ab.CurrentHQ != expectedHq) return 0;
            bool hasRunwayOrHangar = (ab.runways != null && ab.runways.Length > 0) || (ab.hangars != null && ab.hangars.Count > 0);
            int score = TacticalAiLogic.ScoreHostileStaticAirbase(ab.disabled, ab.AttachedAirbase, hasRunwayOrHangar);
            if (score <= 0) return 0;
            Transform anchor = ab.center ? ab.center : ab.transform;
            if (!anchor) return 0;
            pos = anchor.position.ToGlobalPosition();
            if (float.IsNaN(pos.x) || float.IsNaN(pos.z) || float.IsInfinity(pos.x) || float.IsInfinity(pos.z)) return 0;
            label = ab.SavedAirbase != null && !string.IsNullOrEmpty(ab.SavedAirbase.DisplayName) ? ab.SavedAirbase.DisplayName : ab.name;
            return score;
        }

        /// <summary>
        /// Strategic aim selector (R2-03): consumes ONLY authorized friendly intelligence — FactionHQ recognized contacts
        /// (observed.Observed() + lastKnownPosition) and own/side acoustic hostile surface ship tracks. Never enumerates
        /// UnitRegistry.allUnits or reads undiscovered enemy world coordinates.
        /// </summary>
        private MirvAimEntry[] PickStrategicAims(AcousticDriver driver, TrackPicture own, TrackPicture side, double hx, double hz, bool isWarden)
        {
            FactionHQ myHq = boat.Ship.NetworkHQ;
            if (!myHq) return null;
            TrackStoreCard card = TrackStoreCard.For(boat.PayloadBay.Model);
            if (card == null) return null;
            if (isWarden)
            {
                var scored = new List<KeyValuePair<int, MirvAimEntry>>();
                if (myHq.trackingDatabase != null)
                {
                    foreach (TrackingInfo observed in myHq.trackingDatabase.Values)
                    {
                        Unit u;
                        if (observed == null || !observed.Observed() || !observed.TryGetUnit(out u) ||
                            !u || u.disabled || u.Networkdisabled || !u.NetworkHQ || u.NetworkHQ == myHq) continue;
                        GlobalPosition g = observed.lastKnownPosition;
                        if (float.IsNaN(g.x) || float.IsNaN(g.z) || float.IsInfinity(g.x) || float.IsInfinity(g.z)) continue;
                        double dx = g.x - hx, dz = g.z - hz;
                        double dist = Math.Sqrt(dx * dx + dz * dz);
                        if (dist < 10000.0 || !card.WithinDistance(dist)) continue;
                        int score = 0;
                        Ship s = u as Ship;
                        if (s)
                        {
                            if (SubmarineRegistry.PlatformOf(s) != null) continue;
                            score = 80;
                        }
                        else
                        {
                            Building b = u as Building;
                            if (!b) continue;
                            string key = b.definition ? b.definition.jsonKey : null;
                            bool isShore = b.GetComponent<Content.ShoreFacility>() != null;
                            bool isRadar = b.GetComponentInChildren<Radar>(true) != null;
                            bool isAirbase = b.GetComponentInChildren<Airbase>(true) != null;
                            score = TacticalAiLogic.ScoreShoreFacilityPriority(key, b.unitName, isAirbase, isRadar, isShore);
                        }
                        if (score < 65) continue;
                        // R3-01: keep ONLY the authorized observed lastKnownPosition snapshot; never retain a live Unit reference
                        scored.Add(new KeyValuePair<int, MirvAimEntry>(score, new MirvAimEntry { Point = g, TargetUnit = null, Label = u.unitName }));
                    }
                }
                AddAcousticSurfaceAims(own, hx, hz, 10000.0, card, scored);
                AddAcousticSurfaceAims(side, hx, hz, 10000.0, card, scored);
                AddStaticEnemyAirbaseAims(myHq, hx, hz, 10000.0, card, scored);
                if (scored.Count == 0) return null;
                scored.Sort(delegate(KeyValuePair<int, MirvAimEntry> a, KeyValuePair<int, MirvAimEntry> b) { return b.Key.CompareTo(a.Key); });
                var picked = new List<MirvAimEntry>(StrategicTrajectory.Slb36MirvCount);
                for (int i = 0; i < scored.Count && picked.Count < StrategicTrajectory.Slb36MirvCount; i++)
                {
                    MirvAimEntry cand = scored[i].Value;
                    bool dup = false;
                    for (int j = 0; j < picked.Count; j++)
                    {
                        double dx = picked[j].Point.x - cand.Point.x, dz = picked[j].Point.z - cand.Point.z;
                        if (dx * dx + dz * dz < 1200.0 * 1200.0) { dup = true; break; }
                    }
                    if (!dup) picked.Add(cand);
                }
                return picked.Count > 0 ? picked.ToArray() : null;
            }
            // Maelstrom Poseidon: authorized enemy surface fleets in navigable water OR recognized coastal key facilities
            if (!driver || !WaterColumn.Ready) return null;
            MirvAimEntry bestAim = null;
            int bestPoseidonScore = -1;
            double bestPoseidonD2 = double.PositiveInfinity;
            if (myHq.trackingDatabase != null)
            {
                foreach (TrackingInfo observed in myHq.trackingDatabase.Values)
                {
                    Unit u;
                    if (observed == null || !observed.Observed() || !observed.TryGetUnit(out u) ||
                        !u || u.disabled || u.Networkdisabled || !u.NetworkHQ || u.NetworkHQ == myHq) continue;
                    GlobalPosition g = observed.lastKnownPosition;
                    if (float.IsNaN(g.x) || float.IsNaN(g.z) || float.IsInfinity(g.x) || float.IsInfinity(g.z)) continue;
                    double dx = g.x - hx, dz = g.z - hz;
                    double dist = Math.Sqrt(dx * dx + dz * dz);
                    Ship s = u as Ship;
                    if (s)
                    {
                        if (!TacticalAiLogic.PoseidonInRange(dist, card) || SubmarineRegistry.PlatformOf(s) != null) continue;
                        if (!TacticalAiLogic.IsNavigableWaterDepth(WaterColumn.Ready, driver.WaterDepth(g.x, g.z), TacticalAiLogic.PoseidonMinWaterM)) continue;
                        int score = 95;
                        double d2 = dx * dx + dz * dz;
                        if (score > bestPoseidonScore || (score == bestPoseidonScore && d2 < bestPoseidonD2))
                        {
                            bestPoseidonScore = score;
                            bestPoseidonD2 = d2;
                            // R3-01: keep ONLY the authorized observed lastKnownPosition snapshot; never retain a live Unit reference
                            bestAim = new MirvAimEntry { Point = g, TargetUnit = null, Label = s.unitName };
                        }
                        continue;
                    }
                    Building b = u as Building;
                    if (!b || !driver) continue;
                    string key = b.definition ? b.definition.jsonKey : null;
                    bool isShore = b.GetComponent<Content.ShoreFacility>() != null;
                    bool isRadar = b.GetComponentInChildren<Radar>(true) != null;
                    bool isAirbase = b.GetComponentInChildren<Airbase>(true) != null;
                    int bScore = TacticalAiLogic.ScoreShoreFacilityPriority(key, b.unitName, isAirbase, isRadar, isShore);
                    if (bScore < 70) continue;
                    GlobalPosition coastSea;
                    if (!FindCoastalDeepStrikePoint(driver, hx, hz, g.x, g.z, out coastSea)) continue;
                    double cdx = coastSea.x - hx, cdz = coastSea.z - hz;
                    double cDist = Math.Sqrt(cdx * cdx + cdz * cdz);
                    if (!TacticalAiLogic.PoseidonInRange(cDist, card)) continue;
                    double cd2 = cdx * cdx + cdz * cdz;
                    if (bScore > bestPoseidonScore || (bScore == bestPoseidonScore && cd2 < bestPoseidonD2))
                    {
                        bestPoseidonScore = bScore;
                        bestPoseidonD2 = cd2;
                        bestAim = new MirvAimEntry { Point = coastSea, TargetUnit = null, Label = b.unitName + " (Coast)" };
                    }
                }
            }
            ConsiderAcousticPoseidonAims(own, driver, hx, hz, card, ref bestAim, ref bestPoseidonScore, ref bestPoseidonD2);
            ConsiderAcousticPoseidonAims(side, driver, hx, hz, card, ref bestAim, ref bestPoseidonScore, ref bestPoseidonD2);
            ConsiderStaticEnemyAirbasePoseidonAims(myHq, driver, hx, hz, card, ref bestAim, ref bestPoseidonScore, ref bestPoseidonD2);
            return bestAim != null ? new MirvAimEntry[] { bestAim } : null;
        }

        private static void AddStaticEnemyAirbaseAims(FactionHQ myHq, double hx, double hz, double minDistM, TrackStoreCard card, List<KeyValuePair<int, MirvAimEntry>> scored)
        {
            foreach (FactionHQ otherHq in FactionRegistry.GetAllHQs())
            {
                if (!otherHq || otherHq == myHq) continue;
                foreach (Airbase ab in otherHq.GetAirbases())
                {
                    GlobalPosition g;
                    string label;
                    int score = EvaluateStaticEnemyAirbase(ab, otherHq, out g, out label);
                    if (score < 65) continue;
                    double dx = g.x - hx, dz = g.z - hz;
                    double dist = Math.Sqrt(dx * dx + dz * dz);
                    if (dist < minDistM || !card.WithinDistance(dist)) continue;
                    scored.Add(new KeyValuePair<int, MirvAimEntry>(score, new MirvAimEntry { Point = g, TargetUnit = null, Label = label }));
                }
            }
        }

        private static void ConsiderStaticEnemyAirbasePoseidonAims(FactionHQ myHq, AcousticDriver driver, double hx, double hz, TrackStoreCard card,
            ref MirvAimEntry bestAim, ref int bestScore, ref double bestD2)
        {
            if (!driver) return;
            foreach (FactionHQ otherHq in FactionRegistry.GetAllHQs())
            {
                if (!otherHq || otherHq == myHq) continue;
                foreach (Airbase ab in otherHq.GetAirbases())
                {
                    GlobalPosition g;
                    string label;
                    int score = EvaluateStaticEnemyAirbase(ab, otherHq, out g, out label);
                    if (score < 70) continue;
                    GlobalPosition coastSea;
                    if (!FindCoastalDeepStrikePoint(driver, hx, hz, g.x, g.z, out coastSea)) continue;
                    double cdx = coastSea.x - hx, cdz = coastSea.z - hz;
                    double cDist = Math.Sqrt(cdx * cdx + cdz * cdz);
                    if (!TacticalAiLogic.PoseidonInRange(cDist, card)) continue;
                    double cd2 = cdx * cdx + cdz * cdz;
                    if (score > bestScore || (score == bestScore && cd2 < bestD2))
                    {
                        bestScore = score;
                        bestD2 = cd2;
                        bestAim = new MirvAimEntry { Point = coastSea, TargetUnit = null, Label = label + " (Coast)" };
                    }
                }
            }
        }

        private static void AddAcousticSurfaceAims(TrackPicture picture, double hx, double hz, double minDistM, TrackStoreCard card, List<KeyValuePair<int, MirvAimEntry>> scored)
        {
            if (picture == null) return;
            List<Track> tracks = picture.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                Track t = tracks[i];
                if (!HostileVessel(t) || IsSubmarine(t) || !TrackDesignator.CanFireTrack(t)) continue;
                double dx = t.X - hx, dz = t.Z - hz;
                double dist = Math.Sqrt(dx * dx + dz * dz);
                if (dist < minDistM || !card.WithinDistance(dist)) continue;
                scored.Add(new KeyValuePair<int, MirvAimEntry>(78, new MirvAimEntry { Point = new GlobalPosition((float)t.X, 0f, (float)t.Z), Label = "Surface Track" }));
            }
        }

        private static void ConsiderAcousticPoseidonAims(TrackPicture picture, AcousticDriver driver, double hx, double hz, TrackStoreCard card,
            ref MirvAimEntry bestAim, ref int bestScore, ref double bestD2)
        {
            if (picture == null || !driver || !WaterColumn.Ready) return;
            List<Track> tracks = picture.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                Track t = tracks[i];
                if (!HostileVessel(t) || IsSubmarine(t) || !TrackDesignator.CanFireTrack(t)) continue;
                double dx = t.X - hx, dz = t.Z - hz;
                double dist = Math.Sqrt(dx * dx + dz * dz);
                if (!TacticalAiLogic.PoseidonInRange(dist, card)) continue;
                if (!TacticalAiLogic.IsNavigableWaterDepth(WaterColumn.Ready, driver.WaterDepth(t.X, t.Z), TacticalAiLogic.PoseidonMinWaterM)) continue;
                int score = 92;
                double d2 = dx * dx + dz * dz;
                if (score > bestScore || (score == bestScore && d2 < bestD2))
                {
                    bestScore = score;
                    bestD2 = d2;
                    bestAim = new MirvAimEntry { Point = new GlobalPosition((float)t.X, 0f, (float)t.Z), Label = "Surface Track" };
                }
            }
        }

        private static bool FindCoastalDeepStrikePoint(AcousticDriver driver, double hx, double hz, double tx, double tz, out GlobalPosition seaPoint)
        {
            seaPoint = default(GlobalPosition);
            return driver && TacticalAiLogic.FindCoastalWater(WaterColumn.Ready, driver.WaterDepth, hx, hz, tx, tz, out seaPoint);
        }

        private void Fire(ref SubAiDecision d, string weapon, int trackId)
        {
            bool vertical = boat.Stores != null && boat.Stores.Find(StoreBay.Magazine, weapon) == null && boat.Stores.Find(StoreBay.Vertical, weapon) != null;
            if (!vertical && !TorpedoRun.BoatSteadyForTubes(boat))
            {
                if (Time.time >= holdUntil)
                {
                    holdUntil = Time.time + SteadyHoldSec;
                    holdDepth = TacticalAiLogic.SafeSubDepth(boat.Depth, boat.SurfacedDraft, boat.EffectiveWorkingDepth, boat.SeabedLimit);
                }
                return;
            }
            if (TorpedoRun.TryLaunchForAI(boat, weapon, trackId))
            {
                ShotsFired++;
                LastWeapon = weapon;
                nextShot = Time.time + TacticalAiLogic.SubSalvoCooldownSec;
                holdUntil = 0f;
            }
            else nextShot = Time.time + FailedShotRetrySec;
        }

        private void Apply(SubAiDecision d, AcousticCarrier carrier, AcousticDriver driver)
        {
            // who steers: the AI whenever it has something to do; on a quiet patrol the stock ship AI goes back to
            // its mission route (the depth and running orders below stay the AI's)
            bool patrolling = d.State == SubAiState.TransitPatrol;
            if (!patrolling) patrolSince = -1f;
            else if (patrolSince < 0f) patrolSince = Time.time;
            bool stockRoute = patrolling && !DisconnectRecovery.IsAiEscortPatrol(boat) && HasStockNavigator() && Time.time - patrolSince >= StockNavigationAfterSec;
            if (stockRoute) { if (boat.AiHelm) boat.SetAiHelm(false); }
            else if (!boat.AiHelm)
            {
                boat.SetAiHelm(true);
                desiredHeading = boat.HeadingDeg;
            }
            if (boat.ManualHelm) return;

            // Steer toward the AI decision heading whenever AI helm owns rudder control (including expanding patrol legs).
            if (boat.AiHelm) desiredHeading = d.DesiredHeadingDeg;
            boat.OrderedDepth = d.OrderedDepth;
            boat.EngineOrder = d.EngineOrder;
            boat.SilentRunning = d.SilentRunning;
            boat.AvoidCavitation = d.AvoidCavitation;
            boat.CrashDive = d.CrashDive;
            boat.EmergencyBlow = d.EmergencyBlow;
            if (boat.Flooding != null) boat.Flooding.PumpMode = d.PumpMode;
            if (boat.Masts.Fitted(MastKind.Snorkel)) boat.Masts.Order(MastKind.Snorkel, d.WantSnorkel);
            if (d.WantCommsMast || LastDecision.WantCommsMast) boat.Masts.Order(MastKind.Comms, d.WantCommsMast);

            if (driver && carrier != null && d.WantActiveSonar != pingingByAi)
            {
                driver.SetActiveSonar(carrier, d.WantActiveSonar);
                pingingByAi = d.WantActiveSonar;
            }

            // soft decoys on top of what the torpedo defence ejects by itself, never two of ours at once
            if (d.WantDeployDecoy && Time.time >= nextDecoy && boat.Defense && boat.Defense.ActiveDecoyCount == 0)
            {
                string zh, en;
                if (boat.Defense.DeploySoftDecoy(d.WantNoiseMaker, out zh, out en)) nextDecoy = Time.time + DecoyCooldownSec;
            }
        }

        private bool HasStockNavigator()
        {
            if (!stockNavigatorLooked)
            {
                stockNavigatorLooked = true;
                stockNavigator = boat.Ship.GetComponentInChildren<ShipAI>(true);
            }
            return stockNavigator != null;
        }

        // ---------------------------------------------------------------- what the boat knows

        private int StockOf(string model)
        {
            if (!boat || boat.Stores == null || model == null || TacticalAiLogic.IsStrategicModel(model)) return 0;
            if (TorpedoRun.RequiresHeavyTube(model) && (boat.HeavyTubes == null || boat.Spec == null || boat.Spec.HeavyTubes <= 0)) return 0;
            StoreStack line = boat.Stores.Find(StoreBay.Magazine, model);
            if (line == null) line = boat.Stores.Find(StoreBay.Vertical, model);
            return line != null ? line.Count : 0;
        }

        private static bool Live(Track t)
        {
            return t != null && !t.Empty && !t.Dropped && !double.IsNaN(t.X) && !double.IsNaN(t.Z) &&
                   !double.IsInfinity(t.X) && !double.IsInfinity(t.Z);
        }

        internal static bool IsSubmarine(Track t)
        {
            return t.Kind == SourceKind.Submarine || t.Kind == SourceKind.ConventionalSubmarine || t.Kind == SourceKind.NuclearSubmarine ||
                   t.Class == TrackClass.ProbableSubmarine || t.Class == TrackClass.ConfirmedSubmarine;
        }

        /// <summary>A vessel the boat may attack: identified hostile, a ship or a submarine.</summary>
        internal static bool HostileVessel(Track t)
        {
            return Live(t) && t.Iff == TrackIff.Hostile && (t.Kind == SourceKind.SurfaceShip || IsSubmarine(t)) &&
                   TacticalAiLogic.CurrentAttackTrack(t);
        }

        /// <summary>A ship or aircraft that is not known to be friendly or neutral.</summary>
        internal static bool PossibleEnemyPlatform(Track t)
        {
            if (!Live(t) || t.Iff == TrackIff.Friendly || t.Iff == TrackIff.Neutral) return false;
            return t.Kind == SourceKind.SurfaceShip || t.Kind == SourceKind.Helicopter || t.Kind == SourceKind.Aircraft ||
                   (t.Iff == TrackIff.Hostile && t.Kind != SourceKind.Torpedo && t.Kind != SourceKind.Decoy &&
                    t.Kind != SourceKind.Biologic && t.Kind != SourceKind.Buoy);
        }

        private static bool EnemyWithin(TrackPicture picture, double hx, double hz, float range)
        {
            if (picture == null) return false;
            double r2 = (double)range * range;
            List<Track> tracks = picture.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                Track t = tracks[i];
                if (!PossibleEnemyPlatform(t)) continue;
                double dx = t.X - hx, dz = t.Z - hz;
                if (dx * dx + dz * dz <= r2) return true;
            }
            return false;
        }

        private static bool HasHostileSurfaceShip(TrackPicture picture)
        {
            if (picture == null) return false;
            List<Track> tracks = picture.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                Track t = tracks[i];
                if (HostileVessel(t) && t.Kind == SourceKind.SurfaceShip && !IsSubmarine(t)) return true;
            }
            return false;
        }

        private bool IsTrackStale(int trackId, float now)
        {
            float until;
            if (trackId <= 0 || !staleCooldowns.TryGetValue(trackId, out until)) return false;
            if (TacticalAiLogic.IsTrackOnStaleCooldown(trackId, trackId, now, until)) return true;
            staleCooldowns.Remove(trackId);
            return false;
        }

        /// <summary>The hostile track to work on: the one already chosen while it lasts, else a fireable one, nearest first.</summary>
        private Track PickTarget(TrackPicture picture, double hx, double hz)
        {
            if (picture == null) return null;
            float now = Time.time;
            Track kept = TargetTrackId > 0 ? picture.Find(TargetTrackId) : null;
            bool escort = DisconnectRecovery.IsAiEscortPatrol(boat);
            if (kept != null && HostileVessel(kept) &&
                !IsTrackStale(kept.Id, now) &&
                (!escort || DisconnectRecovery.WithinSafeRange(kept.X - hx, 0, kept.Z - hz))) return kept;
            Track best = null;
            bool bestFireable = false;
            double bestD2 = double.PositiveInfinity;
            List<Track> tracks = picture.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                Track t = tracks[i];
                if (!HostileVessel(t)) continue;
                if (IsTrackStale(t.Id, now)) continue;
                bool fireable = TrackDesignator.CanFireTrack(t);
                double dx = t.X - hx, dz = t.Z - hz, d2 = dx * dx + dz * dz;
                if (escort && !DisconnectRecovery.WithinSafeRange(dx, 0, dz)) continue;
                if (best == null || (fireable && !bestFireable) || (fireable == bestFireable && d2 < bestD2))
                {
                    best = t;
                    bestFireable = fireable;
                    bestD2 = d2;
                }
            }
            return best;
        }
    }
}
