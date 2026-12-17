using System;
using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Content;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>
    /// A vessel's layered torpedo defence (Core 0.0.27). On the simulating peer it watches for hostile torpedoes in
    /// the water four times a second, and answers them with real countermeasures debited from its real stock: surface
    /// escorts stream a TD-1, pop MD-6 and NM-2 decoys and engage with ATR-10 barrages or ATT-16 interceptors; a
    /// UT_Warden fires ATT-16s on its own (while <see cref="AutoHardKill"/>); AI submarines eject SD-5 and NM-2 decoys.
    /// The player's helm and Stores page deploy through the same calls.
    /// </summary>
    public sealed class TorpedoDefenseController : MonoBehaviour
    {
        /// <summary>Fire ATT-16 at incoming torpedoes without being told (player Warden toggle; always on for escorts and AI boats).</summary>
        public bool AutoHardKill = true;
        public TorpedoRun NearestThreat { get; private set; }
        /// <summary>m; infinity with no threat.</summary>
        public float NearestThreatDistanceM { get; private set; }
        public float NearestThreatBearingDeg { get; private set; }
        /// <summary>Closing speed of the nearest threat on this vessel, m/s (positive: coming in).</summary>
        public float NearestThreatClosingMps { get; private set; }
        /// <summary>Hostile torpedoes known inside 6 km.</summary>
        public int ThreatCount { get; private set; }
        public bool ThreatInsideHardKillZone { get { return NearestThreatDistanceM <= CountermeasureLogic.HardKillEngageRangeM; } }
        public int ActiveDecoyCount { get; private set; }
        public int ActiveInterceptorCount { get; private set; }
        /// <summary>The countermeasure this vessel launched last.</summary>
        public CountermeasureEntity LastDeployed { get; private set; }
        public string LastActionZh { get; private set; }
        public string LastActionEn { get; private set; }
        public bool IsSurfaceEscort { get { return escort != null; } }

        private struct PendingShot
        {
            public string Model;
            public Vector3 ShipLocal, ShipDir;
            public TorpedoRun Target;
            public bool AtPoint;
            public Vector3 PointScene;
            public float Offset, FireAt, QueuedAt;
        }

        /// <summary>A queued ATR-10 waits at most this long for its launcher to train onto the target, s.</summary>
        internal const float Atr10TrainWaitSec = 2.5f;
        /// <summary>The launcher counts as on target within this (yaw plus elevation error), deg.</summary>
        internal const float Atr10OnTargetDeg = 6f;

        private Ship ship;
        private SubmarinePlatform boat;
        private SurfaceEscort escort;
        private float nextScan, nextNoiseMaker, nextMobile;
        private int decoySerial, interceptorSerial;
        private bool warned;
        private readonly List<TorpedoRun> threats = new List<TorpedoRun>();
        private readonly Dictionary<TorpedoRun, float> engagedAt = new Dictionary<TorpedoRun, float>();
        private readonly List<PendingShot> pending = new List<PendingShot>();
        private readonly List<TorpedoRun> stale = new List<TorpedoRun>();

        /// <summary>The threats of the last look, nearest not first.</summary>
        internal IList<TorpedoRun> Threats { get { return threats; } }

        private void Awake()
        {
            NearestThreatDistanceM = float.PositiveInfinity;
        }

        internal void Bind(SubmarinePlatform platform)
        {
            boat = platform;
            escort = null;
            ship = platform && platform.Ship ? platform.Ship : GetComponent<Ship>();
        }

        internal void Bind(SurfaceEscort surface)
        {
            escort = surface;
            boat = null;
            ship = GetComponent<Ship>();
        }

        private bool Simulating()
        {
            if (!ship) ship = GetComponent<Ship>();
            return ship && !ship.disabled && ship.IsServer && ship.LocalSim && Datum.origin && (escort != null || boat != null);
        }

        private void Update()
        {
            if (!Simulating())
            {
                ClearThreats();
                pending.Clear();
                return;
            }
            try
            {
                FirePending();
                if (Time.time < nextScan) return;
                nextScan = Time.time + .25f;
                Scan();
                AutoDefend();
            }
            catch (Exception ex)
            {
                // the defence must never take the ship down with it
                if (!warned && UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow torpedo defence: " + ex.Message);
                warned = true;
            }
        }

        // ---------------------------------------------------------------- looking

        private void ClearThreats()
        {
            threats.Clear();
            NearestThreat = null;
            NearestThreatDistanceM = float.PositiveInfinity;
            NearestThreatClosingMps = 0f;
            ThreatCount = 0;
        }

        private int OwnSide()
        {
            var driver = AcousticDriver.Instance;
            if (!driver || driver.World == null || !ship) return -1;
            var carrier = driver.CarrierOf(ship);
            if (carrier != null) return carrier.Side;
            return driver.SideNumber(ship.NetworkHQ);
        }

        private Vector3 OwnPosition() { return ship.GlobalPosition().AsVector3(); }
        private Vector3 OwnVelocity() { return ship.rb ? ship.rb.linearVelocity : Vector3.zero; }

        /// <summary>Hostile torpedoes running in the water inside 6 km that this side hears or that are inside the 3.2 km close warning.</summary>
        private void Scan()
        {
            ClearThreats();
            Vector3 own = OwnPosition(), ownVel = OwnVelocity();
            int mySide = OwnSide();
            FactionHQ hq = ship.NetworkHQ;
            var live = OrdnanceTracker.Live;
            for (int i = 0; i < live.Count; i++)
            {
                OrdnanceEntry e = live[i];
                if (e == null || !e.Run || !e.Run.IsLiveUnderwaterTorpedo) continue;
                if (!CountermeasureEntity.Hostile(hq, mySide, e)) continue;
                Vector3 p = e.Run.WeaponPosition;
                if((p-own).sqrMagnitude>CountermeasureLogic.ThreatDetectRangeM*CountermeasureLogic.ThreatDetectRangeM) continue;
                float d = Vector3.Distance(p, own);
                if (!CountermeasureLogic.CanDetectThreat(d)) continue;
                bool known = d <= CountermeasureLogic.CloseWarningRangeM || (mySide >= 0 && e.VisibleTo(mySide, OrdnanceTracker.Now));
                if (!known) continue;
                threats.Add(e.Run);
                if (d >= NearestThreatDistanceM) continue;
                NearestThreat = e.Run;
                NearestThreatDistanceM = d;
                NearestThreatBearingDeg = CountermeasureLogic.BearingDeg(p.x - own.x, p.z - own.z);
                NearestThreatClosingMps = CountermeasureLogic.ClosingSpeed(p, e.Run.WeaponVelocity, own, ownVel);
            }
            ThreatCount = threats.Count;
            RecountOwn();
            stale.Clear();
            foreach (var pair in engagedAt)
                if (!pair.Key || !pair.Key.IsLiveUnderwaterTorpedo) stale.Add(pair.Key);
            for (int i = 0; i < stale.Count; i++) engagedAt.Remove(stale[i]);
        }

        private void RecountOwn()
        {
            int decoys = 0, interceptors = 0;
            var live = CountermeasureEntity.Live;
            for (int i = 0; i < live.Count; i++)
            {
                CountermeasureEntity c = live[i];
                if (!c || !c.Active || c.Launcher != ship) continue;
                if (c.IsSoftDecoy) decoys++;
                else interceptors++;
            }
            ActiveDecoyCount = decoys;
            ActiveInterceptorCount = interceptors;
        }

        internal bool HasActive(string model)
        {
            var live = CountermeasureEntity.Live;
            for (int i = 0; i < live.Count; i++)
            {
                CountermeasureEntity c = live[i];
                if (c && c.Active && c.Launcher == ship && c.Model == model) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- answering

        private void AutoDefend()
        {
            if (threats.Count == 0 || !NearestThreat) return;
            float d = NearestThreatDistanceM;
            // a torpedo running away or passing wide is not answered with decoys
            bool incoming = NearestThreatClosingMps > .5f || d <= 1000f;
            if (escort)
            {
                if (incoming && d <= CountermeasureLogic.EscortTowedDecoyRangeM && !HasActive("TD-1") && Stock("TD-1") > 0)
                    DeploySoft("TD-1");
                if (incoming && d <= CountermeasureLogic.EscortMobileDecoyRangeM && Time.time >= nextMobile && Stock("MD-6") > 0 && DeploySoft("MD-6"))
                    nextMobile = Time.time + CountermeasureLogic.EscortMobileDecoyCooldown;
                if (incoming && d <= CountermeasureLogic.EscortNoiseMakerRangeM && Time.time >= nextNoiseMaker && Stock("NM-2") > 0 && DeploySoft("NM-2"))
                    nextNoiseMaker = Time.time + CountermeasureLogic.EscortNoiseMakerCooldown;
                EngageThreats();
                return;
            }
            if (!boat) return;
            bool ai = !boat.ManualHelm;
            if ((AutoHardKill || ai) && Stock("ATT-16") > 0) EngageThreats();
            if (!ai || !incoming) return;
            if (d <= CountermeasureLogic.SubMobileDecoyRangeM && Time.time >= nextMobile && Stock("SD-5") > 0 && DeploySoft("SD-5"))
                nextMobile = Time.time + CountermeasureLogic.SubDecoyCooldown;
            if (d <= CountermeasureLogic.SubNoiseMakerRangeM && Time.time >= nextNoiseMaker && Stock("NM-2") > 0 && DeploySoft("NM-2"))
                nextNoiseMaker = Time.time + CountermeasureLogic.SubDecoyCooldown;
        }

        /// <summary>Each incoming torpedo inside the hard-kill envelope not engaged in the last 10 s gets an ATR-10 barrage or an ATT-16.</summary>
        private void EngageThreats()
        {
            Vector3 own = OwnPosition(), ownVel = OwnVelocity();
            for (int i = 0; i < threats.Count; i++)
            {
                TorpedoRun run = threats[i];
                if (!run || !run.IsLiveUnderwaterTorpedo) continue;
                float last;
                if (engagedAt.TryGetValue(run, out last) && Time.time - last < CountermeasureLogic.HardKillReengageSeconds) continue;
                Vector3 p = run.WeaponPosition;
                if((p-own).sqrMagnitude>CountermeasureLogic.ThreatDetectRangeM*CountermeasureLogic.ThreatDetectRangeM) continue;
                float d = Vector3.Distance(p, own);
                if (CountermeasureLogic.ClosingSpeed(p, run.WeaponVelocity, own, ownVel) <= .5f) continue;
                if (FireBest(run, d)) engagedAt[run] = Time.time;
            }
        }

        private bool FireBest(TorpedoRun run, float distance)
        {
            if (escort && Stock("ATR-10") > 0 && CountermeasureLogic.CanEngageHardKill(CountermeasureSpecs.Atr10, distance) && FireAtr10(run))
                return true;
            return Stock("ATT-16") > 0 && CountermeasureLogic.CanEngageHardKill(CountermeasureSpecs.Att16, distance) && FireAtt16(run);
        }

        // ---------------------------------------------------------------- stock

        /// <summary>Rounds of a countermeasure left on this vessel (its real BoatStores line or escort equipment).</summary>
        public int Stock(string model)
        {
            if (escort) return escort.EquipmentRemaining(model);
            if (boat && boat.Stores != null)
            {
                StoreStack line = boat.Stores.Find(StoreBay.Equipment, model);
                return line != null ? Math.Max(0, line.Count - line.Held) : 0;
            }
            return 0;
        }

        /// <summary>One debited unit of a submarine's equipment line, applied only if <paramref name="apply"/> succeeds.</summary>
        private bool DebitBoat(string model, Func<bool> apply)
        {
            if (!boat || boat.Stores == null) return false;
            var boss=boat.Fortress;
            if(boss && (boss.Damage==null || (model=="TD-1" ? !boss.Damage.Alive("tow_array") ||
               (boat.TowArray!=null && (boat.TowArray.State==TowArrayState.Deploying || boat.TowArray.Progress>0 || boss.Planes.Fairlead>0)) : !boss.Damage.Alive("cm_port") && !boss.Damage.Alive("cm_stbd")))) return false;
            bool done=boat.Stores.TryCommit(boat.Stores.NewDebit(StoreBay.Equipment, model, 1), apply)==StoreDebitResult.Applied;
            if(done && boss && model!="TD-1") boss.Planes.Countermeasure();
            return done;
        }

        // ---------------------------------------------------------------- launching

        private bool DeploySoft(string model)
        {
            CountermeasureEntity made = null;
            if (escort)
            {
                SurfaceDisplayPose pose;
                if (!escort.TryConsumeEquipment(model, 1, out pose)) return false;
                Vector3 dir = ship.transform.TransformDirection(pose.Direction);
                float depthY = model == "MD-6" ? -10f : model == "NM-2" ? -8f : -CountermeasureSpecs.Td1.TowDepthM;
                made = CountermeasureEntity.SpawnSoftDecoy(ship, model, pose.World, dir, depthY);
            }
            else if (boat)
            {
                Transform t = ship.transform;
                float side = (decoySerial++ % 2) == 0 ? 1f : -1f;
                float beam = boat.Spec != null ? boat.Spec.BeamM : 8f, length = boat.Spec != null ? boat.Spec.LengthM : 70f;
                // the signal ejectors aft of the fin, either beam
                Vector3 launch = t.TransformPoint(new Vector3(side * beam * .55f, 0f, -length * .3f));
                if(boat.Fortress) launch=boat.Fortress.CountermeasurePoint(model.Replace("-",""),side);
                Vector3 eject = t.TransformDirection(new Vector3(side, 0f, -.35f).normalized);
                float depthY = GlobalPositionExtensions.ToGlobalPosition(launch).y;
                DebitBoat(model, delegate
                {
                    made = CountermeasureEntity.SpawnSoftDecoy(ship, model, launch, eject, depthY);
                    return made != null;
                });
            }
            return Launched(made, model, null);
        }

        private bool FireAtt16(TorpedoRun run)
        {
            CountermeasureEntity made = null;
            if (escort)
            {
                SurfaceDisplayPose pose;
                if (!escort.TryConsumeEquipment("ATT-16", 1, out pose)) return false;
                made = CountermeasureEntity.SpawnHardKill(ship, "ATT-16", pose.World, ship.transform.TransformDirection(pose.Direction), run);
            }
            else if (boat)
            {
                Transform t = ship.transform;
                float side = (interceptorSerial++ % 2) == 0 ? 1f : -1f;
                float beam = boat.Spec != null ? boat.Spec.BeamM : 8f, length = boat.Spec != null ? boat.Spec.LengthM : 70f;
                Vector3 launch = t.TransformPoint(new Vector3(side * beam * .55f, 0f, length * .2f));
                Vector3 toThreat = Local(run.WeaponPosition) - launch;
                Vector3 dir = toThreat.sqrMagnitude > 1f ? toThreat.normalized : t.forward;
                // 0.0.28: a UT_Warden fires it out of one of its real torpedo tubes, whose door opens for it
                int tube = WardenTube(interceptorSerial - 1);
                if (tube >= 0)
                {
                    Vector3 mouth, bore;
                    if (boat.Fittings.Pivot("Tube", tube, out mouth)) launch = mouth;
                    if (boat.Fittings.TryGetTubeLaunchDirection(tube, out bore) && bore.sqrMagnitude > 1e-4f) dir = bore.normalized;
                }
                if(boat.Fortress) launch=boat.Fortress.CountermeasurePoint("ATT16",side);
                DebitBoat("ATT-16", delegate
                {
                    made = CountermeasureEntity.SpawnHardKill(ship, "ATT-16", launch, dir, run);
                    return made != null;
                });
                if (made && tube >= 0) boat.Fittings.Pulse("Tube", tube);
            }
            return Launched(made, "ATT-16", run);
        }

        /// <summary>The Warden torpedo tube an ATT-16 leaves from (its doors are animated fittings), or -1 on any other boat.</summary>
        private int WardenTube(int serial)
        {
            if (!boat || boat.Spec == null || boat.Spec.Key != "UT_Warden" || boat.Fittings == null) return -1;
            int tubes = boat.Fittings.SlotCount("Tube");
            if (tubes <= 0) return -1;
            return ((serial % tubes) + tubes) % tubes;
        }

        /// <summary>A Dynamo-S's four-rocket ATR-10 barrage, 0.22 s apart, laid as a picket line along the torpedo's track.</summary>
        private bool FireAtr10(TorpedoRun run)
        {
            if (!escort) return false;
            CountermeasureSpec spec = CountermeasureSpecs.Atr10;
            int n = Math.Min(spec.SalvoCount, Stock("ATR-10"));
            SurfaceDisplayPose pose;
            if (n <= 0 || !escort.TryConsumeEquipment("ATR-10", n, out pose)) return false;
            QueueAtr10(pose, run, false, Vector3.zero, n);
            LastActionZh = "ATR-10 齐射 " + n + " 发 · 拦截 " + Km(run) + " km 来袭鱼雷";
            LastActionEn = "ATR-10 salvo x" + n + " · intercepting torpedo at " + Km(run) + " km";
            return true;
        }

        /// <summary>Queues an ATR-10 salvo (against a torpedo or, Core 0.0.30, a shallow submarine) and starts the launchers training.</summary>
        private void QueueAtr10(SurfaceDisplayPose pose, TorpedoRun run, bool atPoint, Vector3 pointScene, int n)
        {
            CountermeasureSpec spec = CountermeasureSpecs.Atr10;
            Vector3 shipLocal = ship.transform.InverseTransformPoint(pose.World);
            float now = Time.time;
            for (int i = 0; i < n; i++)
            {
                pending.Add(new PendingShot
                {
                    Model = "ATR-10", ShipLocal = shipLocal, ShipDir = Vector3.up, Target = run, AtPoint = atPoint, PointScene = pointScene,
                    Offset = (i - (n - 1) * .5f) * CountermeasureLogic.Atr10SalvoSpacingM, FireAt = now + i * spec.SalvoIntervalSec, QueuedAt = now
                });
            }
            Vector3 aim;
            Vector3 muzzle, dir;
            SurfaceFittings fit = escort ? escort.Fittings : null;
            if (fit && fit.HasAtr10 && Atr10AimPoint(run, atPoint, pointScene, out aim)) fit.TrainAtr10(aim, out muzzle, out dir);
            FirePending();
        }

        private static bool Atr10AimPoint(TorpedoRun run, bool atPoint, Vector3 pointScene, out Vector3 aim)
        {
            aim = Vector3.zero;
            if (run && run.IsLiveUnderwaterTorpedo)
            {
                Vector3 g = run.WeaponPosition;
                aim = GlobalPositionExtensions.ToLocalPosition(new GlobalPosition(g.x, g.y, g.z));
                return true;
            }
            if (atPoint) { aim = pointScene; return true; }
            return false;
        }

        private void FirePending()
        {
            float now = Time.time;
            SurfaceFittings fit = escort ? escort.Fittings : null;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                PendingShot shot = pending[i];
                if (now < shot.FireAt) continue;
                Transform t = ship.transform;
                Vector3 launch = t.TransformPoint(shot.ShipLocal), dir = t.TransformDirection(shot.ShipDir);
                int tube = -1;
                Vector3 aim;
                if (shot.Model == "ATR-10" && fit && fit.HasAtr10 && Atr10AimPoint(shot.Target, shot.AtPoint, shot.PointScene, out aim))
                {
                    // Core 0.0.30: the rocket leaves the live tube of its trained launcher; the salvo waits for the training
                    Vector3 muzzle, bore;
                    if (fit.TrainAtr10(aim, out muzzle, out bore))
                    {
                        if (fit.Atr10AimErrorDeg > Atr10OnTargetDeg && now - shot.QueuedAt < Atr10TrainWaitSec)
                        {
                            shot.FireAt = now + .05f;
                            pending[i] = shot;
                            continue;
                        }
                        launch = muzzle;
                        dir = bore;
                        tube = fit.TrainedAtr10Tube;
                    }
                }
                pending.RemoveAt(i);
                CountermeasureEntity made = shot.AtPoint
                    ? CountermeasureEntity.SpawnAtr10AtSubmarine(ship, launch, dir, shot.PointScene, shot.Offset)
                    : CountermeasureEntity.SpawnHardKill(ship, shot.Model, launch, dir, shot.Target, shot.Offset);
                if (made)
                {
                    if (tube >= 0) fit.PulseAtr10(tube);
                    LastDeployed = made;
                    RecountOwn();
                }
            }
        }

        /// <summary>
        /// Core 0.0.30: a Dynamo-S lays a four-rocket ATR-10 salvo on a hostile submarine contact at
        /// <paramref name="contactScene"/> (scene space, at its estimated depth) held at 350..2500 m and no deeper than 60 m.
        /// False (stock kept) when the boat is out of the ATR-10's reach or the ship has no rockets left.
        /// </summary>
        internal bool FireAtr10AtSubmarine(Vector3 contactScene, float distanceM, float subDepthM)
        {
            if (!escort || !ship) return false;
            if (!CountermeasureLogic.CanAtr10EngageSubmarine(distanceM, subDepthM)) return false;
            int n = Math.Min(CountermeasureLogic.Atr10SubSalvoCount, Stock("ATR-10"));
            SurfaceDisplayPose pose;
            if (n <= 0 || !escort.TryConsumeEquipment("ATR-10", n, out pose)) return false;
            QueueAtr10(pose, null, true, contactScene, n);
            LastActionZh = "ATR-10 齐射 " + n + " 发 · 压制 " + (distanceM / 1000f).ToString("0.0") + " km 浅深度潜艇";
            LastActionEn = "ATR-10 salvo x" + n + " · on a shallow submarine at " + (distanceM / 1000f).ToString("0.0") + " km";
            return true;
        }

        private bool Launched(CountermeasureEntity made, string model, TorpedoRun target)
        {
            if (!made) return false;
            LastDeployed = made;
            CountermeasureSpec spec = made.Spec;
            if (target)
            {
                LastActionZh = model + " " + spec.NameZh + " 已发射 · 拦截 " + Km(target) + " km 来袭鱼雷";
                LastActionEn = model + " " + spec.NameEn + " launched · intercepting torpedo at " + Km(target) + " km";
            }
            else
            {
                LastActionZh = model + " " + spec.NameZh + " 已投放 · 库存 −1";
                LastActionEn = model + " " + spec.NameEn + " deployed · stock −1";
            }
            RecountOwn();
            return true;
        }

        private string Km(TorpedoRun run)
        {
            float d = run && ship ? Vector3.Distance(run.WeaponPosition, OwnPosition()) : 0f;
            return (d / 1000f).ToString("0.0");
        }

        // ---------------------------------------------------------------- the helm and the Stores page

        /// <summary>Ejects one soft decoy: the NM-2 noise maker or the mobile decoy (SD-5; MD-6 on an escort), whichever is left.</summary>
        public bool DeploySoftDecoy(bool preferNoiseMaker, out string zh, out string en)
        {
            string mobile = escort ? "MD-6" : "SD-5";
            string first = preferNoiseMaker ? "NM-2" : mobile, second = preferNoiseMaker ? mobile : "NM-2";
            string model = Stock(first) > 0 ? first : Stock(second) > 0 ? second : null;
            if (model == null)
            {
                zh = "软杀伤诱饵已耗尽";
                en = "No soft-kill decoys remaining";
                return false;
            }
            return DeployModel(model, out zh, out en);
        }

        /// <summary>Fires one hard-kill interceptor now at the nearest incoming torpedo inside 2.5 km.</summary>
        public bool DeployHardKill(out string zh, out string en)
        {
            return FireHardKill(escort && Stock("ATR-10") > 0 && Stock("ATT-16") <= 0 ? "ATR-10" : "ATT-16", out zh, out en);
        }

        /// <summary>Deploys one countermeasure of a model (NM-2, SD-5, MD-6, TD-1, ATT-16, ATR-10) from real stock.</summary>
        public bool DeployModel(string model, out string zh, out string en)
        {
            zh = "需要本机模拟的舰艇";
            en = "Requires a locally simulated vessel";
            if (!Simulating()) return false;
            CountermeasureSpec spec = CountermeasureSpecs.For(model);
            if (spec == null)
            {
                zh = "此型号不是水下对抗器材";
                en = "Not an underwater countermeasure";
                return false;
            }
            if (spec.Layer == CountermeasureLayer.HardKill) return FireHardKill(model, out zh, out en);
            if (Stock(model) <= 0)
            {
                zh = model + " 库存已耗尽";
                en = model + " is out of stock";
                return false;
            }
            if (model == "TD-1" && HasActive("TD-1"))
            {
                zh = "TD-1 已在拖曳中，库存已保留";
                en = "TD-1 is already streamed. Stock retained";
                return false;
            }
            if (!DeploySoft(model))
            {
                zh = model + " 投放失败";
                en = model + " deployment failed";
                return false;
            }
            zh = LastActionZh;
            en = LastActionEn;
            return true;
        }

        private bool FireHardKill(string model, out string zh, out string en)
        {
            zh = "需要本机模拟的舰艇";
            en = "Requires a locally simulated vessel";
            if (!Simulating()) return false;
            if (model == "ATR-10" && !escort)
            {
                zh = "本艇未装备 ATR-10";
                en = "ATR-10 is not fitted on this boat";
                return false;
            }
            if (Stock(model) <= 0)
            {
                zh = model + " 库存已耗尽";
                en = model + " is out of stock";
                return false;
            }
            Scan();
            TorpedoRun target = NearestThreat;
            if (!target || !ThreatInsideHardKillZone)
            {
                zh = "2.5 km 内无来袭鱼雷，库存已保留";
                en = "No incoming torpedo inside 2.5 km. Stock retained";
                return false;
            }
            CountermeasureSpec spec = CountermeasureSpecs.For(model);
            if (!CountermeasureLogic.CanEngageHardKill(spec, NearestThreatDistanceM))
            {
                zh = string.Format("来袭鱼雷 {0:0} m，低于 {1} 最小拦截距离 {2:0} m，库存已保留", NearestThreatDistanceM, model, spec.MinEngageRangeM);
                en = string.Format("Torpedo at {0:0} m is inside the {1} minimum range of {2:0} m. Stock retained", NearestThreatDistanceM, model, spec.MinEngageRangeM);
                return false;
            }
            bool fired = model == "ATR-10" ? FireAtr10(target) : FireAtt16(target);
            if (!fired)
            {
                zh = model + " 发射失败";
                en = model + " launch failed";
                return false;
            }
            engagedAt[target] = Time.time;
            zh = LastActionZh;
            en = LastActionEn;
            return true;
        }

        // ---------------------------------------------------------------- status

        /// <summary>Something to report: a threat, or own countermeasures in the water.</summary>
        internal bool HasActivity { get { return ThreatCount > 0 || ActiveDecoyCount > 0 || ActiveInterceptorCount > 0; } }

        /// <summary>One status line for the Stores page and the inspector.</summary>
        internal string Status(bool chinese)
        {
            string threat = ThreatCount > 0
                ? string.Format(chinese ? "来袭鱼雷 {0} · 最近 {1:0.0} km 方位 {2:000}°" : "{0} torpedo(es) inbound · nearest {1:0.0} km brg {2:000}",
                    ThreatCount, NearestThreatDistanceM / 1000f, NearestThreatBearingDeg)
                : chinese ? "无来袭鱼雷" : "No torpedo inbound";
            return threat + string.Format(chinese ? " · 诱饵 {0} · 拦截弹 {1}" : " · decoys {0} · interceptors {1}", ActiveDecoyCount, ActiveInterceptorCount);
        }

        private static Vector3 Local(Vector3 global)
        {
            return GlobalPositionExtensions.ToLocalPosition(new GlobalPosition(global.x, global.y, global.z));
        }
    }
}
