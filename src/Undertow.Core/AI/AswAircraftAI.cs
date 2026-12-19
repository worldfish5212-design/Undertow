using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Undertow.Acoustics;
using Undertow.Content;
using Undertow.Stores;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.AI
{
    public enum AirMission { Search, Sprint, Dip, Recover, Localize, AttackRun, Extend, Winchester }

    public sealed partial class AswAircraftAI : MonoBehaviour
    {
        /// <summary>Config switch [AI] AswAircraftAI.</summary>
        internal static bool Enabled = true;
        /// <summary>Forced off (tests).</summary>
        internal static bool Suppressed;
        /// <summary>Run even while the in-game test harness is installed (tests that exercise this AI).</summary>
        internal static bool ForceWithHarness;

        public const float DecisionIntervalSec = 0.25f;
        /// <summary>Active buoys are told to stop pinging this long after the last datum, s.</summary>
        public const float BuoySilenceAfterSec = 60f;

        public bool Active { get; private set; }
        public int BuoysDropped { get; private set; }
        public int ShotsFired { get; private set; }
        /// <summary>The AI has its dipping sonar lowered (or on its way down).</summary>
        public bool DippingOrdered { get; private set; }
        /// <summary>The kit-picture track it works on; 0 = none (or a MAD mark only).</summary>
        public int TargetTrackId { get; private set; }
        public string LastWeapon { get; private set; }
        /// <summary>Core 0.0.30: search sonobuoys laid with no datum.</summary>
        public int SearchBuoysDropped { get; private set; }
        /// <summary>Core 0.0.30: the dipping sonar is down for a search sweep (no datum).</summary>
        public bool SearchDipping { get; private set; }
        /// <summary>Core 0.0.30: drops on radar / lookout fixes on surfaced submarines.</summary>
        public int RadarShots { get; private set; }
        /// <summary>Core 0.0.30: the datum the aircraft is working (acoustic, MAD or radar), for the stock pilot's hint.</summary>
        public bool HasNavDatum { get; private set; }
        public GlobalPosition NavDatum { get; private set; }
        public float NavDatumDistance { get; private set; }

        private Aircraft aircraft;
        private AirKit kit;
        private AcousticDriver driver;
        private AirStoreFittings stores;
        private Func<string, int> stockOf;
        private readonly Dictionary<int, float> nextShotAt = new Dictionary<int, float>();
        private float nextDecision, lastBuoyDropTime = float.NegativeInfinity, lastDatumTime = float.NegativeInfinity;
        private bool pingingBuoysByAi, dipPingByAi, searchDipByAi;
        private float searchEpoch, navDatumTime = float.NegativeInfinity;
        private bool searchEpochSet;
        private readonly RadarShotBook radarRuns = new RadarShotBook();
        private static int harness;      // 0 not looked yet, 1 absent, 2 installed
        /// <summary>The cooldown key of a MAD-mark-only attack (no track).</summary>
        private const int MadKey = -1;

        internal static void Bind(ConfigFile config)
        {
            Enabled = config.Bind("AI", "AswAircraftAI", true,
                "Undertow's own ASW AI on AI Angler / Skua / buoy-equipped Tarantula aircraft: sonobuoys towards datums, the dipping sonar, and " +
                "real carried LT-324 / LT-324G / DCB-200 / DCB-500 / DCB-C6 / DCB-1500 on confirmed submarine tracks, fresh MAD marks and its side's radar fixes on surfaced " +
                "submarines; passive search barriers and search dips with no datum. Yields at once to any player aircraft.").Value;
        }

        /// <summary>Attaches (or rebinds) the AI to an aircraft whose ASW kit the driver has just made.</summary>
        internal static AswAircraftAI Attach(Aircraft a, AirKit airKit, AcousticDriver owner)
        {
            if (!a || airKit == null || a.definition == null || AircraftUnits.IsRetiredAircraft(a.definition.jsonKey) ||
                !TacticalAiLogic.IsAiAswAircraft(a.definition.jsonKey)) return null;
            if (a.definition.jsonKey=="QuadVTOL1" && !BuoyPacks.Floor(airKit.Spec.Key)) return null;
            AswAircraftAI ai = a.GetComponent<AswAircraftAI>();
            if (!ai) ai = a.gameObject.AddComponent<AswAircraftAI>();
            ai.aircraft = a;
            ai.kit = airKit;
            ai.driver = owner;
            ai.stores = null;
            ai.stockOf = ai.StockOf;
            ai.searchEpochSet = false;
            Live[a.GetInstanceID()] = ai;
            return ai;
        }

        /// <summary>Core 0.0.30: the ASW AIs alive, by their aircraft's instance id (the stock pilot hint looks them up here).</summary>
        private static readonly Dictionary<int, AswAircraftAI> Live = new Dictionary<int, AswAircraftAI>();

        /// <summary>The ASW AI on this aircraft, or null (cheap: most aircraft have none).</summary>
        internal static AswAircraftAI Find(Aircraft a)
        {
            if (Live.Count == 0 || !a) return null;
            AswAircraftAI ai;
            if (!Live.TryGetValue(a.GetInstanceID(), out ai)) return null;
            if (ai && ai.aircraft == a) return ai;
            Live.Remove(a.GetInstanceID());
            return null;
        }

        private void OnDestroy()
        {
            if (aircraft) Live.Remove(aircraft.GetInstanceID());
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

        private void Update()
        {
            // a player aboard (or a host-simulated aircraft that is not ours to fly) takes it over at once
            if (!aircraft || aircraft.disabled || !aircraft.IsServer || !aircraft.LocalSim || aircraft.Player || aircraft.NetworkplayerRef.Valid())
            {
                HasLeg = false;
                Active = false;
                HasNavDatum = false;
                return;
            }
            if (!Enabled || Suppressed || HarnessInstalled() || kit == null || !driver || driver.KitOf(aircraft) != kit || driver.World == null)
            {
                HasLeg = false;
                Active = false;
                HasNavDatum = false;
                return;
            }
            Active = true;
            if (Time.time < nextDecision) return;
            nextDecision = Time.time + DecisionIntervalSec;
            if (!(kit.Height > TacticalAiLogic.AirMinWorkingHeightM) || aircraft.IsLanded()) { HasLeg=false;return; }
            try { Decide(); }
            catch (Exception e)
            {
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow ASW aircraft AI " + aircraft.name + ": " + e.Message);
            }
        }

        private void OnDisable()
        {
            HasLeg = false;
            Active = false;
            HasNavDatum = false;
        }

        /// <summary>
        /// Core 0.0.30: the datum the stock pilot of this aircraft may be pointed at while it has no target of its own: nobody
        /// aboard, this AI working it, a datum fresher than 45 s and within 25 km (<see cref="TacticalAiLogic.ShouldVectorAircraftToDatum"/>).
        /// </summary>
        internal bool NavigationHint(out GlobalPosition datum)
        {
            datum = NavDatum;
            if (!aircraft) return false;
            bool playerAboard = aircraft.Player || aircraft.NetworkplayerRef.Valid();
            float age = float.IsNegativeInfinity(navDatumTime) ? float.PositiveInfinity : Time.time - navDatumTime;
            return TacticalAiLogic.ShouldVectorAircraftToDatum(playerAboard, Active, HasNavDatum, age, NavDatumDistance);
        }

        // ---------------------------------------------------------------- deciding

        private void Decide()
        {
            AcousticWorld world = driver.World;
            double hx = kit.X, hz = kit.Z;

            // ---- the datum: the nearest submarine contact of the kit's picture, or a fresh MAD mark
            Track nearest = null, confirmed = null;
            double bestScore=double.PositiveInfinity;
            double nearestD2 = double.PositiveInfinity, confirmedD2 = double.PositiveInfinity;
            TrackPicture picture = kit.Picture;
            if (picture != null)
            {
                List<Track> tracks = picture.Tracks;
                for (int i = 0; i < tracks.Count; i++)
                {
                    Track t = tracks[i];
                    if (!Candidate(t,world.Now)) continue;
                    var point=Center(t);
                    double dx = point.x - hx, dz = point.z - hz, d2 = dx * dx + dz * dz;
                    if (d2>45000d*45000d || !Assigned(t,d2)) continue;
                    double score=d2*(t.TorpedoBand ? .16 : t.Intercept || t.Solution==TrackSolution.AreaCue ? .55 : 1);
                    if (score < bestScore) { bestScore=score; nearest = t; nearestD2 = d2; }
                    if (Fireable(t,world.Now) && d2 < confirmedD2) { confirmed = t; confirmedD2 = d2; }
                }
            }
            Track kept = TargetTrackId > 0 && picture != null ? picture.Find(TargetTrackId) : null;
            if (kept != null && Fireable(kept,world.Now) && Assigned(kept,confirmedD2) && kept==nearest)
            {
                double kx = kept.X - hx, kz = kept.Z - hz;
                confirmed = kept;
                confirmedD2 = kx * kx + kz * kz;
            }
            if (confirmed!=null) {nearest=confirmed;nearestD2=confirmedD2;}
            MadSensor mad = kit.Mad;
            bool freshMad = mad != null && mad.LastMark >= 0.0 && world.Now - mad.LastMark <= TacticalAiLogic.AirMadFreshSec;
            double mdx = freshMad ? mad.MarkX - hx : 0.0, mdz = freshMad ? mad.MarkZ - hz : 0.0;
            float madDistance = freshMad ? (float)Math.Sqrt(mdx * mdx + mdz * mdz) : float.PositiveInfinity;

            // Core 0.0.30: a submarine its side's radar / lookouts see on the surface (an exact fix, never the hull itself)
            GlobalPosition radarPos;
            float radarDistance;
            int radarKey;
            bool radar = AswRadarHelper.NearestSpottedSubmarine(aircraft.NetworkHQ, hx, hz, out radarPos, out radarDistance, out radarKey);

            float acousticDistance = nearest != null ? (float)Math.Sqrt(nearestD2) : float.PositiveInfinity;
            bool hasDatum = nearest != null || freshMad || radar;
            float datumDistance = Mathf.Min(Mathf.Min(acousticDistance, madDistance), radar ? radarDistance : float.PositiveInfinity);
            if (hasDatum)
            {
                lastDatumTime = Time.time;
                // the nearest of the three is where the stock pilot may be sent
                GlobalPosition datumPos;
                if (radar && radarDistance <= datumDistance) datumPos = radarPos;
                else if (freshMad && madDistance <= datumDistance) datumPos = new GlobalPosition((float)mad.MarkX, 0f, (float)mad.MarkZ);
                else datumPos = Center(nearest);
                NavDatum = datumPos;
                NavDatumDistance = datumDistance;
                navDatumTime = Time.time;
            }
            HasNavDatum = hasDatum;
            if (!searchEpochSet)
            {
                // staggered per aircraft so a flight does not dip in lockstep
                searchEpoch = Time.time + TacticalAiLogic.SearchPhaseOffsetSec(aircraft.GetInstanceID(), 3f);
                searchEpochSet = true;
            }
            bool measured;
            float layer = driver.LayerKnown(kit.Side, hx, hz, out measured);

            if (hasDatum && nearest!=null && !radar && !freshMad) NavDatum=Intercept(nearest);
            bool attack=confirmed!=null || radar || (freshMad && madDistance<=TacticalAiLogic.AirMadDropRangeM);
            if(aircraft.GetFuelLevel()<.12f && (kit.Dip==null || !kit.Dip.Down))
            {Mission=AirMission.Winchester;HasLeg=false;return;}
            Plan(hasDatum,attack);
            if (!HasLeg) return;
            bool ranged=confirmed!=null && world.Now-confirmed.EchoTime<30;
            if ((!ranged || ActiveBuoys==0) && (Mission!=AirMission.Extend || datumDistance<1200))
                Sonobuoys(world, hasDatum, datumDistance, layer);
            if (kit.Dip != null) Dipping(hasDatum, datumDistance, layer);
            if (!attack && nearest!=null) Probe(nearest,world.Now);
            Prosecute(confirmed, confirmedD2, freshMad, madDistance, mad, radar, radarPos, radarDistance, radarKey);
        }

        // ---------------------------------------------------------------- sonobuoys

        private void Sonobuoys(AcousticWorld world, bool hasDatum, float datumDistance, float layer)
        {
            BuoyField field = driver.Buoys;
            if (field == null || (!hasDatum && Time.time<searchEpoch)) return;
            float nearestBuoy = NearestOwnSideBuoy(field);
            float sinceDrop = float.IsNegativeInfinity(lastBuoyDropTime) ? float.PositiveInfinity : Time.time - lastBuoyDropTime;
            BuoyType type;
            bool drop = TacticalAiLogic.ShouldDropAiBuoy(kit.BuoysLeft, kit.Height, kit.WaterDepth, datumDistance, nearestBuoy, sinceDrop, hasDatum, out type);
            // Core 0.0.30: nothing held yet: a passive search barrier over open ocean, the reserve kept for a datum
            bool search = !drop && !hasDatum &&
                          TacticalAiLogic.ShouldDropAiSearchBuoy(kit.BuoysLeft, kit.BuoyCapacity, kit.Height, kit.WaterDepth, nearestBuoy, sinceDrop, out type);
            bool sound = !hasDatum && !sounded && kit.TypedStock && kit.Left(BuoyType.Bathy)>0 &&
                kit.WaterDepth>40 && kit.Height<600 && sinceDrop>5 && SearchBuoysDropped>0;
            if(sound)type=BuoyType.Bathy;
            // A passive receiver must not exclude the active transmitter needed
            // to localize its own bearing. Keep spacing between transmitters.
            if(hasDatum && kit.Left(BuoyType.Active)>0 && kit.WaterDepth>35 && kit.Height<600 &&
               datumDistance<5500 && sinceDrop>=8 && NearestOwnSideBuoy(field,true)>1250)
            {drop=true;type=BuoyType.Active;}
            if (!hasDatum && kit.Dip!=null && !Hovering) return;
            if (drop || search || sound)
            {
                kit.NextType = type;
                kit.NextDepth = TacticalAiLogic.ChooseAiBuoyDepth(BuoyField.Presets(kit.Spec.Key), layer, kit.WaterDepth);
                // Bracket the thermocline. A deep transmitter alone can lose
                // a shallow contact residing on the other side of the layer.
                if(type==BuoyType.Active && ActiveBuoys%2==0)kit.NextDepth=0;
                Buoy b = kit.DropBuoy(world, field);
                if (b != null)
                {
                    lastBuoyDropTime = Time.time;
                    BuoysDropped++;
                    if(b.Type==BuoyType.Bathy)sounded=true;
                    if(b.Type==BuoyType.Active)ActiveBuoys++;
                    if (search) SearchBuoysDropped++;
                    if (b.Type == BuoyType.Active && !kit.BuoysPinging)
                    {
                        kit.CommandBuoys(field, true);
                        pingingBuoysByAi = true;
                    }
                }
            }
            // the datum has gone cold: the active buoys go quiet again (only when the AI set them pinging)
            if (pingingBuoysByAi && kit.BuoysPinging && !hasDatum && Time.time - lastDatumTime > BuoySilenceAfterSec)
            {
                kit.CommandBuoys(field, false);
                pingingBuoysByAi = false;
            }
        }

        /// <summary>Distance from the aircraft to the nearest buoy of its side still in service, m; infinity when there is none.</summary>
        private float NearestOwnSideBuoy(BuoyField field,bool activeOnly=false)
        {
            double best = double.PositiveInfinity;
            List<Buoy> buoys = field.Buoys;
            for (int i = 0; i < buoys.Count; i++)
            {
                Buoy b = buoys[i];
                if (b == null || b.Side != kit.Side || b.State == BuoyState.Spent || b.Type == BuoyType.Bathy || (activeOnly && b.Type!=BuoyType.Active)) continue;
                double dx = b.X - kit.X, dz = b.Z - kit.Z, d2 = dx * dx + dz * dz;
                if (d2 < best) best = d2;
            }
            return double.IsPositiveInfinity(best) ? float.PositiveInfinity : (float)Math.Sqrt(best);
        }

        // ---------------------------------------------------------------- the dipping sonar

        private void Dipping(bool hasDatum, float datumDistance, float layer)
        {
            DippingSonar dip = kit.Dip;
            // a sonar on its way down is on its cable as much as one at depth: recover it the same way
            bool dipWet = dip.State == DipState.Wet || dip.State == DipState.Lowering;
            bool wantDeploy, wantRecover, wantActivePing;
            float targetDepth;
            // Core 0.0.30: no datum: a search sweep in the pulse, low and slow over open ocean (and kept down, while wet, until the
            // pulse ends or the cable's own limits say recover); the sweep counts as a datum under the aircraft
            float sinceEpoch = Time.time - stationTime;
            bool searchDip = Hovering && !hasDatum &&
                             (TacticalAiLogic.ShouldAiSearchDip(dip.State != DipState.Lost, kit.Height, kit.GroundKnots, dip.GroundLimitKnots, kit.WaterDepth, sinceEpoch) ||
                              (searchDipByAi && dipWet && TacticalAiLogic.InAiSearchDipPulse(sinceEpoch)));
            bool workDatum = Hovering && Mission!=AirMission.Recover && (hasDatum || searchDip);
            float workDistance = hasDatum ? datumDistance : 0f;
            TacticalAiLogic.EvaluateAiDipping(dip.State != DipState.Lost, kit.Height, kit.GroundKnots, dip.GroundLimitKnots, kit.WaterDepth,
                workDatum, workDistance, layer, dipWet, out wantDeploy, out wantRecover, out wantActivePing, out targetDepth);
            if (wantRecover)
            {
                // before the cable is snapped by too much speed or height
                dip.Active = false;
                dip.Raise();
                DippingOrdered = false;
                dipPingByAi = false;
                searchDipByAi = false;
                SearchDipping = false;
                return;
            }
            if (wantDeploy && kit.GroundKnots<13.4f && dip.State == DipState.Stowed)
            {
                dip.Preset = TacticalAiLogic.ChooseDepthPreset(DippingSonar.Depths, targetDepth, kit.WaterDepth);
                string why;
                if (dip.Lower(kit.Height, kit.GroundKnots, driver.SeaStateAt(kit.X, kit.Z), out why, kit.WaterDepth))
                {
                    DippingOrdered = true;
                    Dips++;
                    searchDipByAi = searchDip;
                }
            }
            if (dip.State==DipState.Wet)
            {
                if(wetSince<0)wetSince=Time.time;
                wantActivePing=hasDatum || Time.time-wetSince>=4;
            }
            else {wetSince=-1;wantActivePing=false;}
            if (hasDatum) searchDipByAi = false;
            if (dip.Down && (dipPingByAi || wantActivePing) && dip.Active != wantActivePing)
            {
                dip.Active = wantActivePing;
                dipPingByAi = wantActivePing;
            }
            if (!dip.Down) DippingOrdered = false;
            SearchDipping = searchDipByAi && dip.Down;
        }

        // ---------------------------------------------------------------- weapons

        private float probeUntil;
        private Vector3 probePoint;

        internal static bool ProbeBlocked(float remaining,float distance)
        {
            return remaining>0 && distance<2000;
        }

        private void Probe(Track t,double now)
        {
            if (!ProbeAllowed(t,now) || Time.time<probeUntil || aircraft.Player || aircraft.NetworkplayerRef.Valid()) return;
            var goal=Center(t);
            var point=goal.AsVector3();
            foreach(var other in Live.Values)
                if (other && other.kit!=null && other.kit.Side==kit.Side &&
                    ProbeBlocked(other.probeUntil-Time.time,Vector3.Distance(point,other.probePoint))) return;
            string model=StockOf("LT-324")>0 ? "LT-324" : StockOf("LT-324G")>0 ? "LT-324G" : null;
            float distance=Vector3.Distance(Here,point);
            if (model==null || !ReleaseWindow(model,goal,distance) || !TorpedoRun.AirLaunchReady(aircraft,model,goal)) return;
            Vector3 local,forward;
            if (!stores.TryConsumeForAI(model,out local,out forward)) return;
            t.Probed=true;
            probePoint=point;
            probeUntil=Time.time+180;
            LastRun=TorpedoRun.BeginAirLaunch(aircraft,model,local,forward,goal,0,"ASW DATUM");
            if (LastRun) { LastWeapon=model; ShotsFired++; }
        }

        private void Prosecute(Track confirmed, double confirmedD2, bool freshMad, float madDistance, MadSensor mad,
            bool radar, GlobalPosition radarPos, float radarDistance, int radarKey)
        {
            if (!stores) stores = aircraft.GetComponent<AirStoreFittings>();
            if (!stores) return;
            bool onTrack = confirmed != null;
            bool onMad = freshMad && madDistance <= TacticalAiLogic.AirMadDropRangeM &&
                         (!onTrack || madDistance * madDistance < confirmedD2);
            // Core 0.0.30: a radar / lookout fix on a surfaced submarine is a confirmed submarine at an exact place
            bool onRadar = TacticalAiLogic.RadarFixPreferred(radar, radarDistance, onTrack, onTrack ? (float)Math.Sqrt(confirmedD2) : float.PositiveInfinity) &&
                           (!onMad || radarDistance < madDistance);
            if (onRadar) onMad = false;
            if (!onTrack && !onMad && !onRadar) { TargetTrackId = 0; return; }

            int trackId = onMad || onRadar ? 0 : confirmed.Id;
            int key = onRadar ? radarKey : onMad ? MadKey : confirmed.Id;
            float distance = onRadar ? radarDistance : onMad ? madDistance : (float)Math.Sqrt(confirmedD2);
            GlobalPosition goal = onRadar ? new GlobalPosition(radarPos.x, 0f, radarPos.z)
                                : onMad ? new GlobalPosition((float)mad.MarkX, 0f, (float)mad.MarkZ)
                                        : new GlobalPosition((float)confirmed.X, 0f, (float)confirmed.Z);
            TargetTrackId = trackId;
            float nextAt;
            if (nextShotAt.TryGetValue(key, out nextAt) && Time.time < nextAt) return;
            if (trackId > 0 && TorpedoRun.ActiveCountAgainstTrack(aircraft, trackId) >= TacticalAiLogic.MaxActiveWeaponsPerTarget) return;
            if (onRadar && radarRuns.Live(radarKey) >= TacticalAiLogic.MaxActiveWeaponsPerTarget) return;
            string model = TacticalAiLogic.ChooseAirAswWeapon(distance, kit.Height, onRadar || (onTrack && !onMad), onMad, stockOf);
            if (!onRadar && !onMad)
            {
                goal=Intercept(confirmed);
                if(driver.World.Now-confirmed.EchoTime<55) goal.y=-confirmed.EchoDepthM;
            }
            if (model!=null && !ReleaseWindow(model,goal,distance))
            {
                model=StockOf("LT-324G")>0 && ReleaseWindow("LT-324G",goal,distance) ? "LT-324G" :
                    StockOf("LT-324")>0 && ReleaseWindow("LT-324",goal,distance) ? "LT-324" : null;
            }
            if (model == null || !TorpedoRun.AirLaunchReady(aircraft, model, goal)) return;
            Vector3 releaseLocal, releaseForward;
            if (!stores.TryConsumeForAI(model, out releaseLocal, out releaseForward))
            {
                nextShotAt[key] = Time.time + SubmarineTacticalAI.FailedShotRetrySec;
                return;
            }
            string label = onRadar ? "RADAR" : onMad ? "MAD" : confirmed.Label;
            TorpedoRun run = TorpedoRun.BeginAirLaunch(aircraft, model, releaseLocal, releaseForward, goal, trackId, label);
            nextShotAt[key] = Time.time + (model=="LT-324G" ? 10f : model.StartsWith("DCB-") ? .42f : TacticalAiLogic.AirWeaponCooldownSec);
            if (run == null) return;
            if (onRadar)
            {
                radarRuns.Add(radarKey, run);
                RadarShots++;
            }
            ShotsFired++;
            LastWeapon = model;
            LastRun=run;

        }

        // ---------------------------------------------------------------- what the aircraft knows

        private int StockOf(string model)
        {
            if (model == null || TacticalAiLogic.IsStrategicModel(model) || !TorpedoRun.AirAiModel(model)) return 0;
            if (DepthChargeShock.IsNuclearDepthBomb(model) && !AirStoreWeapon.TacticalThresholdAllowsNuclearDepthBomb()) return 0;
            if (!stores && aircraft) stores = aircraft.GetComponent<AirStoreFittings>();
            return stores ? stores.CountModel(model) : 0;
        }

        /// <summary>A submarine track the aircraft may drop on: probable (or confirmed) submarine with a firing solution.</summary>
        internal static bool Confirmed(Track t)
        {
            return AswSurfaceAI.SubContact(t) && (t.Class == TrackClass.ProbableSubmarine || t.Class == TrackClass.ConfirmedSubmarine) &&
                   TrackDesignator.CanFireTrack(t);
        }
    }
}
