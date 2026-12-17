using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Undertow.Acoustics;
using Undertow.Content;
using Undertow.Stores;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.AI
{
    /// <summary>
    /// The live ASW surface ship (Core 0.0.29): a thin Unity shell around <see cref="TacticalAiLogic.ShouldSurfaceActiveSonar"/>
    /// and <see cref="TacticalAiLogic.ChooseSurfaceAswWeapon"/> on a Fathom or Dynamo-S. Runs only on the peer that
    /// simulates the ship and decides twice a second. It knows only its side's shared picture
    /// (<see cref="AcousticDriver.PictureOf"/>): it pings while a submarine contact is near, and fires rocket torpedoes
    /// or LT-324s from the ship's real, debited equipment at submarine tracks with a firing solution. It never reads
    /// where a submarine really is. The stock ship AI keeps the helm.
    /// Core 0.0.30: it also fuses its side's radar / lookout fixes on surfaced submarines (<see cref="AswRadarHelper"/>),
    /// sweeps with the hull sonar 40 s in every 120 s while nothing is held (staggered per ship), fires its rocket torpedoes
    /// out to the submarine cards' 16 / 18 km, and, while the stock helm is idle, has it close a datum to 5 km.
    /// </summary>
    public sealed class AswSurfaceAI : MonoBehaviour
    {
        /// <summary>Config switch [AI] AswSurfaceAI.</summary>
        internal static bool Enabled = true;
        /// <summary>Forced off (tests).</summary>
        internal static bool Suppressed;
        /// <summary>Run even while the in-game test harness is installed (tests that exercise this AI).</summary>
        internal static bool ForceWithHarness;

        public const float DecisionIntervalSec = 0.5f;
        /// <summary>A launch the equipment refused is tried again after this, s.</summary>
        public const float FailedShotRetrySec = 4f;

        public bool Active { get; private set; }
        /// <summary>A submarine contact is held (or was, within the sonar's silence hold).</summary>
        public bool Hunting { get; private set; }
        public int ShotsFired { get; private set; }
        /// <summary>The side-picture track it works on; 0 = none.</summary>
        public int TargetTrackId { get; private set; }
        public string LastWeapon { get; private set; }
        public bool Pinging { get { return pingingByAi; } }
        /// <summary>Core 0.0.30: the hull sonar is out on an open-ocean search sweep (no contact held).</summary>
        public bool Searching { get; private set; }
        /// <summary>Core 0.0.30: shots at radar / lookout fixes on surfaced submarines.</summary>
        public int RadarShots { get; private set; }
        /// <summary>Core 0.0.30: times the idle stock helm was sent toward a submarine datum.</summary>
        public int Vectors { get; private set; }

        private SurfaceEscort escort;
        private Ship ship;
        private Func<string, int> stockOf;
        private readonly Dictionary<int, float> nextShotAt = new Dictionary<int, float>();
        private float nextDecision, lastContactTime = float.NegativeInfinity;
        private bool pingingByAi;
        private static int harness;      // 0 not looked yet, 1 absent, 2 installed
        private float searchEpoch;
        private bool searchEpochSet;
        private readonly RadarShotBook radarRuns = new RadarShotBook();
        // the stock ship helm (Core 0.0.30), only ever retargeted while it is idle
        private ShipAI stockHelm;
        private bool helmLooked, helmBroken, vectored;
        private float lastVectorTime = float.NegativeInfinity;
        private GlobalPosition lastVector;
        private static readonly FieldInfo HelmTarget = AccessTools.Field(typeof(ShipAI), "currentTarget");
        private static readonly FieldInfo HelmCommanded = AccessTools.Field(typeof(ShipAI), "commandedDestination");
        private static readonly FieldInfo HelmDestination = AccessTools.Field(typeof(ShipAI), "destination");
        private static readonly MethodInfo HelmSetDestination = AccessTools.Method(typeof(ShipAI), "SetDestination", new[] { typeof(GlobalPosition) });

        internal static void Bind(ConfigFile config)
        {
            Enabled = config.Bind("AI", "AswSurfaceAI", true,
                "Undertow's own ASW AI on AI Fathom / Dynamo-S ships: hull sonar pings near submarine contacts, rocket torpedoes and " +
                "LT-324s from the ship's real equipment at submarine tracks of its side's picture and its side's radar fixes on surfaced submarines; " +
                "open-ocean search sweeps; the idle stock helm closes a datum. Never acts on where a submarine really is.").Value;
        }

        internal void Bind(SurfaceEscort owner)
        {
            escort = owner;
            ship = owner ? owner.GetComponent<Ship>() : null;
            stockOf = StockOf;
        }

        private static bool HarnessInstalled()
        {
            if (ForceWithHarness) return false;
            if (harness == 0)
            {
                try { harness = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(SubmarineTacticalAI.SelfTestPluginId) ? 2 : 1; }
                catch (Exception) { harness = 1; }
            }
            return harness == 2;
        }

        /// <summary>The ship may be worked by the AI right now.</summary>
        private bool Controllable()
        {
            return Enabled && !Suppressed && !HarnessInstalled() && escort && escort.enabled && ship && !ship.disabled &&
                   ship.IsServer && ship.LocalSim && !FleetVessel.IsPrivate(ship.NetworkUniqueName);
        }

        private void Update()
        {
            if (!escort) return;
            if (!ship) ship = escort.GetComponent<Ship>();
            if (!Controllable())
            {
                if (Active) Release();
                return;
            }
            Active = true;
            if (Time.time < nextDecision) return;
            nextDecision = Time.time + DecisionIntervalSec;
            try { Decide(); }
            catch (Exception e)
            {
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow ASW surface AI " + ship.name + ": " + e.Message);
            }
        }

        private void OnEnable()
        {
            // a fresh, staggered search phase every time the ship (re)joins
            searchEpochSet = false;
        }

        private void OnDisable()
        {
            if (Active) Release();
            Active = false;
        }

        private void Release()
        {
            Active = false;
            Hunting = false;
            Searching = false;
            if (!pingingByAi) return;
            AcousticDriver driver = AcousticDriver.Instance;
            if (driver && ship) driver.SetActiveSonar(driver.CarrierOf(ship), false);
            pingingByAi = false;
        }

        // ---------------------------------------------------------------- deciding

        private void Decide()
        {
            AcousticDriver driver = AcousticDriver.Instance;
            if (!driver) return;
            TrackPicture picture = driver.PictureOf(ship.NetworkHQ);
            GlobalPosition here = ship.transform.position.ToGlobalPosition();
            double hx = here.x, hz = here.z;
            if (!searchEpochSet)
            {
                // staggered per ship so escorts in company do not ping in lockstep
                searchEpoch = Time.time - TacticalAiLogic.SearchPhaseOffsetSec(ship.GetInstanceID(), TacticalAiLogic.SurfaceSearchPeriodSec);
                searchEpochSet = true;
            }

            // ---- the nearest submarine contact, and the nearest one with a firing solution
            Track nearest = null, target = null;
            double nearestD2 = double.PositiveInfinity, targetD2 = double.PositiveInfinity;
            Track kept = TargetTrackId > 0 && picture != null ? picture.Find(TargetTrackId) : null;
            if (picture != null)
            {
                List<Track> tracks = picture.Tracks;
                for (int i = 0; i < tracks.Count; i++)
                {
                    Track t = tracks[i];
                    if (!SubContact(t)) continue;
                    double dx = t.X - hx, dz = t.Z - hz, d2 = dx * dx + dz * dz;
                    if (d2 < nearestD2) { nearest = t; nearestD2 = d2; }
                    if (Attackable(t) && d2 < targetD2) { target = t; targetD2 = d2; }
                }
            }
            // stay on a track already being worked while it can still be fired at
            if (kept != null && Attackable(kept))
            {
                double kx = kept.X - hx, kz = kept.Z - hz;
                target = kept;
                targetD2 = kx * kx + kz * kz;
            }

            // ---- Core 0.0.30: a submarine its side's radar / lookouts see on the surface (an exact fix, never the hull itself)
            GlobalPosition radarPos;
            float radarDistance;
            int radarKey;
            bool radar = AswRadarHelper.NearestSpottedSubmarine(ship.NetworkHQ, hx, hz, out radarPos, out radarDistance, out radarKey);

            // ---- the hull sonar: a contact (acoustic or radar) near, or the open-ocean search sweep
            float acousticDistance = nearest != null ? (float)Math.Sqrt(nearestD2) : float.PositiveInfinity;
            bool hasContact = nearest != null || radar;
            float nearestDistance = radar ? Math.Min(acousticDistance, radarDistance) : acousticDistance;
            if (hasContact && nearestDistance <= TacticalAiLogic.SurfaceShipActiveSonarRangeM) lastContactTime = Time.time;
            float sinceContact = float.IsNegativeInfinity(lastContactTime) ? float.PositiveInfinity : Time.time - lastContactTime;
            float waterDepth = driver.WaterDepth(hx, hz);
            bool contactPing = TacticalAiLogic.ShouldSurfaceActiveSonar(hasContact, nearestDistance, sinceContact);
            bool searchPing = TacticalAiLogic.ShouldSurfacePeriodicSearch(Time.time - searchEpoch, waterDepth);
            bool wantActive = contactPing || searchPing;
            Hunting = contactPing || hasContact;
            Searching = searchPing && !Hunting;
            if (wantActive != pingingByAi)
            {
                driver.SetActiveSonar(driver.CarrierOf(ship), wantActive);
                pingingByAi = wantActive;
            }

            // ---- Core 0.0.30: the idle stock helm closes the datum (acoustic or radar)
            if (hasContact)
            {
                bool radarDatum = TacticalAiLogic.RadarFixPreferred(radar, radarDistance, nearest != null, acousticDistance);
                double datumX = radarDatum ? radarPos.x : nearest.X, datumZ = radarDatum ? radarPos.z : nearest.Z;
                VectorToDatum(hx, hz, datumX, datumZ, nearestDistance);
            }

            // ---- the weapons: a radar fix nearer than any firing solution is fired at directly
            float targetDistance = target != null ? (float)Math.Sqrt(targetD2) : float.PositiveInfinity;
            if (TacticalAiLogic.RadarFixPreferred(radar, radarDistance, target != null, targetDistance))
            {
                TargetTrackId = 0;
                FireAtRadarFix(radarPos, radarDistance, radarKey);
                return;
            }
            if (target == null) { TargetTrackId = 0; return; }
            TargetTrackId = target.Id;
            float distance = targetDistance;
            if (TryAtr10Salvo(driver, target, distance)) return;
            float nextAt;
            if (nextShotAt.TryGetValue(target.Id, out nextAt) && Time.time < nextAt) return;
            if (TorpedoRun.ActiveCountAgainstTrack(ship, target.Id) >= TacticalAiLogic.MaxActiveWeaponsPerTarget) return;
            string model = TacticalAiLogic.ChooseSurfaceAswWeapon(distance, stockOf);
            if (model == null) return;
            GlobalPosition goal = new GlobalPosition((float)target.X, 0f, (float)target.Z);
            TorpedoRun run = TorpedoRun.BeginSurfaceLaunch(escort, model, goal, target.Id, target.Label);
            if (run != null)
            {
                ShotsFired++;
                LastWeapon = model;
                nextShotAt[target.Id] = Time.time + TacticalAiLogic.SurfaceAswCooldown(model);
                if (model == "LT-324") lt324ReadyAt = Time.time + TacticalAiLogic.SurfaceLightTorpedoCooldownSec;
            }
            else nextShotAt[target.Id] = Time.time + FailedShotRetrySec;
        }

        /// <summary>
        /// Core 0.0.30: a radar / lookout fix on a surfaced submarine gives exact range and bearing: the Dynamo-S lays ATR-10s
        /// on it (depth 0 m) when close, else the stand-off rockets or LT-324 go to the fix, at most two in the water per
        /// submarine, on the same per-target cooldowns as a track.
        /// </summary>
        private void FireAtRadarFix(GlobalPosition radarPos, float distance, int radarKey)
        {
            if (TryAtr10AtFix(radarPos.x, radarPos.z, distance, 0f)) return;
            float nextAt;
            if (nextShotAt.TryGetValue(radarKey, out nextAt) && Time.time < nextAt) return;
            if (radarRuns.Live(radarKey) >= TacticalAiLogic.MaxActiveWeaponsPerTarget) return;
            string model = TacticalAiLogic.ChooseSurfaceAswWeapon(distance, stockOf);
            if (model == null) return;
            GlobalPosition goal = new GlobalPosition(radarPos.x, 0f, radarPos.z);
            TorpedoRun run = TorpedoRun.BeginSurfaceLaunch(escort, model, goal, 0, "RADAR");
            if (run != null)
            {
                radarRuns.Add(radarKey, run);
                ShotsFired++;
                RadarShots++;
                LastWeapon = model;
                nextShotAt[radarKey] = Time.time + TacticalAiLogic.SurfaceAswCooldown(model);
                if (model == "LT-324") lt324ReadyAt = Time.time + TacticalAiLogic.SurfaceLightTorpedoCooldownSec;
            }
            else nextShotAt[radarKey] = Time.time + FailedShotRetrySec;
        }

        /// <summary>
        /// Core 0.0.30: points the stock ship helm (<c>ShipAI</c>) at a point 5 km short of a submarine datum inside 18 km, only
        /// while that helm is idle: no target of its own (a surface threat always wins), no commanded destination, holding
        /// or still on this AI's last vector. Without the commanded flag, so the stock AI's own 30 s target choice can take the
        /// helm back at any time. Any failure turns it off for this ship and leaves the stock helm alone.
        /// </summary>
        private void VectorToDatum(double hx, double hz, double datumX, double datumZ, float datumDistance)
        {
            if (helmBroken) return;
            try
            {
                if (!helmLooked)
                {
                    helmLooked = true;
                    stockHelm = ship.GetComponent<ShipAI>();
                    if (HelmTarget == null || HelmCommanded == null || HelmDestination == null || HelmSetDestination == null) helmBroken = true;
                }
                if (helmBroken || !stockHelm || !stockHelm.enabled || ship.holdPosition) return;
                bool hasTarget = (UnityEngine.Object)HelmTarget.GetValue(stockHelm);
                bool commanded = (bool)HelmCommanded.GetValue(stockHelm);
                GlobalPosition destination = (GlobalPosition)HelmDestination.GetValue(stockHelm);
                double ddx = destination.x - hx, ddz = destination.z - hz;
                bool holding = stockHelm.state == ShipAI.ShipAIState.holding || ddx * ddx + ddz * ddz <= (ship.maxRadius + 150.0) * (ship.maxRadius + 150.0);
                double vdx = destination.x - lastVector.x, vdz = destination.z - lastVector.z;
                bool onOurVector = vectored && stockHelm.state == ShipAI.ShipAIState.navigating && vdx * vdx + vdz * vdz <= 50.0 * 50.0;
                double px, pz;
                TacticalAiLogic.EscortVectorPoint(hx, hz, datumX, datumZ, TacticalAiLogic.EscortVectorStandOffM, out px, out pz);
                double sx = px - lastVector.x, sz = pz - lastVector.z;
                float shift = vectored ? (float)Math.Sqrt(sx * sx + sz * sz) : float.PositiveInfinity;
                float since = float.IsNegativeInfinity(lastVectorTime) ? float.PositiveInfinity : Time.time - lastVectorTime;
                if (!TacticalAiLogic.ShouldVectorEscortToDatum(true, datumDistance, hasTarget, commanded, holding || onOurVector, since, shift)) return;
                GlobalPosition point = new GlobalPosition((float)px, 0f, (float)pz);
                HelmSetDestination.Invoke(stockHelm, new object[] { point });
                stockHelm.state = ShipAI.ShipAIState.navigating;
                lastVector = point;
                vectored = true;
                lastVectorTime = Time.time;
                Vectors++;
            }
            catch (Exception e)
            {
                helmBroken = true;
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow ASW surface AI " + ship.name + ": stock helm left alone (" + e.Message + ")");
            }
        }

        private float lt324ReadyAt = float.NegativeInfinity, atr10ReadyAt = float.NegativeInfinity;
        public int Atr10Salvos { get; private set; }

        /// <summary>
        /// Core 0.0.30: a Dynamo-S lays four ATR-10 depth charges on a shallow submarine contact while its LT-324 cools down or
        /// the boat is close in. The depth is only known while its own sonar is pinging and holds the contact.
        /// </summary>
        private bool TryAtr10Salvo(AcousticDriver driver, Track target, float distance)
        {
            if (!escort || escort.UnitKey != "UT_DynamoS" || Time.time < atr10ReadyAt) return false;
            float depth = pingingByAi ? EstimatedDepth(driver, target) : float.NaN;
            return TryAtr10AtFix((float)target.X, (float)target.Z, distance, depth);
        }

        /// <summary>The ATR-10 salvo at a contact whose depth is known (its own sonar's echo, or 0 m for a radar fix on a surfaced boat).</summary>
        private bool TryAtr10AtFix(float x, float z, float distance, float depth)
        {
            if (!escort || escort.UnitKey != "UT_DynamoS" || Time.time < atr10ReadyAt) return false;
            bool ltCooling = Time.time < lt324ReadyAt || StockOf("LT-324") <= 0;
            if (!TacticalAiLogic.ShouldFireAtr10AtSubmarine(escort.UnitKey, distance, depth, escort.EquipmentRemaining("ATR-10"), ltCooling)) return false;
            TorpedoDefenseController defense = escort.Defense;
            if (!defense) return false;
            Vector3 contact = GlobalPositionExtensions.ToLocalPosition(new GlobalPosition(x, -depth, z));
            if (!defense.FireAtr10AtSubmarine(contact, distance, depth))
            {
                atr10ReadyAt = Time.time + FailedShotRetrySec;
                return false;
            }
            atr10ReadyAt = Time.time + TacticalAiLogic.SurfaceAtr10CooldownSec;
            Atr10Salvos++;
            ShotsFired++;
            LastWeapon = "ATR-10";
            return true;
        }

        /// <summary>The depth of a held contact from the ship's own active sonar return (its echo's source), or NaN.</summary>
        private static float EstimatedDepth(AcousticDriver driver, Track target)
        {
            if (driver == null || driver.World == null || target == null || target.TruthId <= 0) return float.NaN;
            if (target.Coasting) return float.NaN;
            List<AcousticSource> sources = driver.World.Sources;
            for (int i = 0; i < sources.Count; i++)
            {
                AcousticSource s = sources[i];
                if (s == null || s.Id != target.TruthId || !s.Alive) continue;
                return s.Depth;
            }
            return float.NaN;
        }

        // ---------------------------------------------------------------- what the ship knows

        private int StockOf(string model)
        {
            if (!escort || model == null || TacticalAiLogic.IsStrategicModel(model) || !TorpedoRun.SurfaceAiModel(model)) return 0;
            return escort.EquipmentRemaining(model);
        }

        private static bool Live(Track t)
        {
            return t != null && !t.Empty && !t.Dropped && !double.IsNaN(t.X) && !double.IsNaN(t.Z) &&
                   !double.IsInfinity(t.X) && !double.IsInfinity(t.Z);
        }

        /// <summary>A contact classified (possibly or probably) a submarine that is not known to be friendly or neutral.</summary>
        internal static bool SubContact(Track t)
        {
            if (!Live(t) || t.Iff == TrackIff.Friendly || t.Iff == TrackIff.Neutral) return false;
            return t.Class == TrackClass.PossibleSubmarine || t.Class == TrackClass.ProbableSubmarine || t.Class == TrackClass.ConfirmedSubmarine ||
                   (t.Iff == TrackIff.Hostile && SubmarineTacticalAI.IsSubmarine(t));
        }

        /// <summary>A submarine contact the ship may fire at: hostile or at least a probable submarine, with a firing solution.</summary>
        internal static bool Attackable(Track t)
        {
            return SubContact(t) && (t.Iff == TrackIff.Hostile || t.Class == TrackClass.ProbableSubmarine || t.Class == TrackClass.ConfirmedSubmarine) &&
                   TacticalAiLogic.CurrentAttackTrack(t) && TrackDesignator.CanFireTrack(t);
        }
    }
}
