using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Undertow.Platform
{
    /// <summary>Stock fire control only sees a weapon opportunity while a registered boat is exposed.</summary>
    public static class StockTargeting
    {
        public static int RejectedEvaluations { get; private set; }
        public static int ReleasedLocks { get; private set; }
        public static int RejectedShots { get; private set; }

        private static Action<Turret, bool> chooseTarget;
        private static FieldInfo turretManual, turretFireControl, turretLockTime, turretOnTarget;
        private static MethodInfo planeMode, heloMode;
        private static object[] planeNoTarget, heloNoTarget;
        private static bool installed, errorLogged;
        private static readonly Predicate<Unit> hiddenOnHost = HiddenOnHost;

        internal static void Install(Harmony harmony)
        {
            chooseTarget = (Action<Turret, bool>)Delegate.CreateDelegate(typeof(Action<Turret, bool>),
                AccessTools.Method(typeof(Turret), "ChooseTarget"));
            turretManual = AccessTools.Field(typeof(Turret), "manual");
            turretFireControl = AccessTools.Field(typeof(Turret), "fireControl");
            turretLockTime = AccessTools.Field(typeof(Turret), "timeOnTarget");
            turretOnTarget = AccessTools.Field(typeof(Turret), "onTarget");
            planeMode = AccessTools.Method(typeof(AIPilotCombatModes), "SetCombatMode");
            heloMode = AccessTools.Method(typeof(AIHeloCombatState), "SetCombatMode");
            planeNoTarget = new object[] { Enum.Parse(planeMode.GetParameters()[0].ParameterType, "NoTarget") };
            heloNoTarget = new object[] { Enum.Parse(heloMode.GetParameters()[0].ParameterType, "NoTarget") };

            harmony.Patch(AccessTools.DeclaredMethod(typeof(Turret),"Awake",Type.EmptyTypes),
                prefix:new HarmonyMethod(typeof(StockTargeting),"AllowTurretAwake"));
            foreach (var method in new[] {"Turret_OnInitialize","RegisterTargetDetector","Turret_OnDetectTarget","Turret_OnCompleteScan"})
                Prefix(harmony,typeof(Turret),method,"AllowDonorBehaviour");
            foreach (var method in new[] {"Awake","FireControl_OnInitialize","RegisterTurret","HQTargetAssessment","DistributeTurretTargets"})
                Prefix(harmony,typeof(FireControl),method,"AllowDonorBehaviour");
            Prefix(harmony,typeof(Radar),"RadarCheck","AllowDetectorSearch");
            Prefix(harmony,typeof(RadarLocator),"Awake","AllowRadarLocator");
            Prefix(harmony,typeof(WaterEffect),"Start","AllowDonorBehaviour");
            foreach (var type in new[] {typeof(TargetDetector),typeof(Radar)})
                Prefix(harmony,type,"TargetSearch","AllowDetectorSearch");
            harmony.Patch(AccessTools.Method(typeof(Radar),"Awake"),
                postfix:new HarmonyMethod(typeof(StockTargeting),"SyncDetector"));
            harmony.Patch(AccessTools.Method(typeof(TargetDetector),"TargetDetector_OnInitialize"),
                postfix:new HarmonyMethod(typeof(StockTargeting),"SyncDetector"));
            Prefix(harmony, typeof(CombatAI), "AnalyzeTarget", "Evaluate");
            Prefix(harmony, AccessTools.Inner(typeof(FireControl), "FireControlTarget"), "StillRelevant", "SalvoTarget");
            Prefix(harmony, AccessTools.Inner(typeof(FireControl), "QueuedAttack"), "StillValid", "QueuedTarget");
            Prefix(harmony, typeof(MissileLauncher), "Fire", "LauncherFire");
            Prefix(harmony, typeof(Gun), "FixedUpdate", "ValidateBurst");
            Prefix(harmony, typeof(Laser), "FixedUpdate", "ValidateBeam");
            Prefix(harmony, typeof(Unit), "RegisterWeaponStation", "RegisterStation");
            Prefix(harmony, typeof(WeaponStation), "Fire", "Fire");
            Prefix(harmony, typeof(WeaponStation), "LaunchMount", "Fire");
            Prefix(harmony, typeof(Turret), "SetTarget", "SetTurretTarget");
            Prefix(harmony, typeof(ShipAI), "ChooseTarget", "SurfaceDecision");
            Prefix(harmony, typeof(ShipAI), "AssessHQTargets", "SurfaceDecision");
            Prefix(harmony, typeof(ShipAI), "Update", "ShipTick");
            Prefix(harmony, typeof(AIPilotCombatModes), "FixedUpdateState", "PlaneTick");
            Prefix(harmony, typeof(AIPilotCombatModes), "ChooseCombatMode", "PlaneTick");
            Prefix(harmony, typeof(AIHeloCombatState), "FixedUpdateState", "HeloTick");
            Prefix(harmony, typeof(AIHeloCombatState), "ChooseCombatMode", "HeloTick");
            Prefix(harmony, typeof(Gun), "SetTarget", "SetGunTarget");
            Prefix(harmony, typeof(JammingPod), "SetTarget", "SetWeaponTarget");
            Prefix(harmony, typeof(Laser), "SetTarget", "SetWeaponTarget");
            Prefix(harmony, typeof(Pilot), "SetPrimaryTarget", "SelectPrimary");
            Prefix(harmony, typeof(WeaponManager), "AddTargetList", "SelectTarget");
            Prefix(harmony, typeof(Pilot), "Update", "PilotTick");
            // a submerged torpedo body or a submerged boat is found by sonar only, never by a stock radar or optic (docs/SPEC.md 8.3)
            Prefix(harmony, typeof(TargetDetector), "DetectTarget", "DetectTargetGate");
            InstallSensorGates(harmony);
            InstallDeselect(harmony);
            harmony.Patch(AccessTools.Method(typeof(CombatAI), "LookForJammingTargets"),
                postfix: new HarmonyMethod(typeof(StockTargeting), "JammingTargets"));
            harmony.Patch(AccessTools.Method(typeof(CombatAI), "LookForMissileTargets"),
                postfix: new HarmonyMethod(typeof(StockTargeting), "SalvoFallback"));
            harmony.Patch(AccessTools.Method(typeof(CombatAI), "LookForBombingTargets"),
                postfix: new HarmonyMethod(typeof(StockTargeting), "SalvoFallback"));
            harmony.Patch(AccessTools.Method(typeof(UnitPart),"TakeDamage"),
                transpiler:new HarmonyMethod(typeof(Stores.SubmarineAssists),"DamageInstructions"));
            installed = true;
        }

        private static void Prefix(Harmony harmony, Type type, string method, string patch)
        {
            MethodInfo original = AccessTools.Method(type, method);
            if (original == null) throw new MissingMethodException(type.FullName, method);
            harmony.Patch(original, new HarmonyMethod(typeof(StockTargeting), patch));
        }

        /// <summary>The y below which a torpedo body counts as submerged, global metres.</summary>
        internal const float SubmergedOrdnanceY = -.5f;

        /// <summary>Pure rule: a torpedo body under the surface is hidden from stock sensors and weapons.</summary>
        internal static bool SubmergedOrdnanceHidden(bool torpedoBody, float globalY)
        {
            return torpedoBody && globalY < SubmergedOrdnanceY;
        }

        /// <summary>
        /// A native Missile that carries an Undertow torpedo and is under water: stock radar, optics, turrets, CIWS,
        /// SAMs and AI planners neither see nor engage it (docs/SPEC.md 8.3).
        /// </summary>
        public static bool IsHiddenSubmergedOrdnance(Unit target)
        {
            Missile missile = target as Missile;
            if ((object)missile == null) return false;
            return SubmergedBody(missile);
        }

        // kept apart, and never inlined, so the pure checks above run without the engine
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool SubmergedBody(Missile missile)
        {
            if (!missile) return false;
            return SubmergedOrdnanceHidden(Stores.TorpedoEntity.IsEntity(missile), missile.GlobalPosition().y);
        }

        /// <summary>
        /// Pure rule (Core 0.0.30): whether a stock radar, optic or detector may report a unit. A torpedo body under the
        /// surface and a registered boat below its stock-target depth (surfaced draft + margin) are found by sonar only.
        /// </summary>
        public static bool ShouldStockSensorDetect(bool isSubmarine, bool stockTargetable, bool isSubmergedOrdnance)
        {
            if (isSubmergedOrdnance) return false;
            return !isSubmarine || stockTargetable;
        }

        // TargetDetector.DetectTarget is the one funnel from every stock radar (Radar.RadarCheck's job results) and
        // optic (VisualCheck) into detectedTargets and FactionHQ.RpcUpdateTrackingInfo: neither ordnance nor a boat
        // that is under water gets past it.
        private static bool DetectTargetGate(Unit target)
        {
            try { return !IsHiddenSubmergedOrdnance(target) && !HiddenSubmarine(target); }
            catch (Exception ex) { Failed(ex); return true; }
        }

        internal static bool Hidden(Unit target)
        {
            if (IsHiddenSubmergedOrdnance(target)) return true;
            return HiddenSubmarine(target);
        }

        /// <summary>Core 0.0.32: a registered boat below its stock-target depth (stock radar, optics and weapons never see it).</summary>
        internal static bool IsHiddenSubmarine(Unit target)
        {
            return HiddenSubmarine(target);
        }

        /// <summary>
        /// Core 0.0.32: the one exception to the stock lock gates - the local player's own aircraft may lock (T) and keep
        /// a submerged boat while its side's sonar holds a live surface fix on it (the HUD marker stands on that fix, never
        /// on the boat). Never an AI aircraft, never a torpedo body, never without the fix; radars, optics, turrets,
        /// guns, SAMs and every AI planner stay blind to it.
        /// </summary>
        private static bool PlayerSonarLockAllowed(Aircraft aircraft, Unit target)
        {
            if (aircraft == null || !aircraft.LocalSim || !HiddenSubmarine(target) || IsHiddenSubmergedOrdnance(target)) return false;
            NuclearOption.Networking.Player local;
            if (!GameManager.GetLocalPlayer(out local) || !local || aircraft.Player != local) return false;
            Undertow.Acoustics.AcousticDriver driver = Undertow.Acoustics.AcousticDriver.Instance;
            Undertow.Tracks.Track track;
            bool hasFix = driver != null && driver.TryGetSonarFixForUnit(aircraft.NetworkHQ, target, out track);
            return Undertow.Display.SonarHudMarkers.ShouldAllowPlayerSonarLock(true, hasFix, false);
        }

        private static bool HiddenSubmarine(Unit target)
        {
            Ship ship = target as Ship;
            if (ship == null) return false;
            SubmarinePlatform platform = SubmarineRegistry.PlatformOf(ship);
            return platform != null && !ShouldStockSensorDetect(true, platform.StockTargetable, false);
        }

        public static int GatedRadarChecks { get; private set; }
        public static int GatedTrackReports { get; private set; }
        public static int PurgedTracks { get; private set; }

        // The radar sweep hands every unit in its cone to the detection jobs; a hidden one is not even queued. The HQ's
        // tracking RPC (DetectTarget, a submunition's approach, a mission's reveal) is refused for it on every peer.
        private static void InstallSensorGates(Harmony harmony)
        {
            try
            {
                Type jobs = AccessTools.TypeByName("NuclearOption.Jobs.DetectorManager");
                MethodInfo request = jobs != null ? AccessTools.Method(jobs, "RequestRadarCheck") : null;
                if (request != null) harmony.Patch(request, new HarmonyMethod(typeof(StockTargeting), "RadarCheckGate"));
                MethodInfo rpc = AccessTools.Method(typeof(FactionHQ), "RpcUpdateTrackingInfo", new[] { typeof(PersistentID) });
                if (rpc != null) harmony.Patch(rpc, new HarmonyMethod(typeof(StockTargeting), "TrackingGate"));
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(FactionHQ)))
                    if (m.Name.StartsWith("UserCode_RpcUpdateTrackingInfo", StringComparison.Ordinal) && m.GetParameters().Length == 1 &&
                        m.GetParameters()[0].ParameterType == typeof(PersistentID))
                        harmony.Patch(m, new HarmonyMethod(typeof(StockTargeting), "TrackingGate"));
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: the radar sweep / HQ tracking gates could not be installed (DetectTarget still gates): " + ex.Message);
            }
        }

        private static bool RadarCheckGate(Unit __1)
        {
            try
            {
                if (!Hidden(__1)) return true;
                GatedRadarChecks++;
                return false;
            }
            catch (Exception ex) { Failed(ex); return true; }
        }

        private static bool TrackingGate(FactionHQ __instance, PersistentID __0)
        {
            try
            {
                Unit unit;
                if (!__0.TryGetUnit(out unit) || !Hidden(unit)) return true;
                // Stock detection remains gated. Allow a server HQ report for an exposed mast.
                if (Acoustics.MaritimeSurfaceRadar.Contact(unit, __instance) == Acoustics.MaritimeSurfaceRadar.Echo.Mast) return true;
                GatedTrackReports++;
                return false;
            }
            catch (Exception ex) { Failed(ex); return true; }
        }

        /// <summary>
        /// The boat has just gone below its stock-target depth: every other side's HQ forgets its track (the stock
        /// DeregisterTrackedUnit, which also tells the HUD and the map), and no live detector keeps it in its list.
        /// Runs on every peer, each for its own copy of the HQs.
        /// </summary>
        internal static void PurgeTracks(Ship ship)
        {
            if (!ship) return;
            PersistentID id = ship.persistentID;
            FactionHQ own = ship.NetworkHQ;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq == own || hq.trackingDatabase == null || !hq.trackingDatabase.ContainsKey(id)) continue;
                hq.DeregisterTrackedUnit(ship);
                PurgedTracks++;
            }
            TargetDetector[] detectors = UnityEngine.Object.FindObjectsByType<TargetDetector>(UnityEngine.FindObjectsSortMode.InstanceID);
            for (int i = 0; i < detectors.Length; i++)
            {
                TargetDetector d = detectors[i];
                if (d == null || d.detectedTargets == null) continue;
                d.detectedTargets.RemoveAll(u => u == ship);
            }
        }

        private static bool HiddenOnHost(Unit target)
        {
            return Hidden(target) && target.IsServer;
        }

        private static void Failed(Exception ex)
        {
            if (errorLogged) return;
            errorLogged = true;
            UndertowPlugin.Log.LogWarning("Stock targeting hook failed; using stock behavior: " + ex);
        }

        // Shared candidate score for ship AI, air AI, turrets/CIWS and fire-control launchers.
        // Zero is the stock score for an unresolved target. Keep the HQ track itself for other consumers.
        private static bool Evaluate(TrackingInfo trackingInfo, ref OpportunityThreat __result)
        {
            try
            {
                Unit target;
                if (trackingInfo == null || !trackingInfo.TryGetUnit(out target) || !HiddenOnHost(target)) return true;
                __result = new OpportunityThreat(0f, 0f);
                RejectedEvaluations++;
                return false;
            }
            catch (Exception ex) { Failed(ex); return true; }
        }

        private static void JammingTargets(List<Unit> outTargets, ref int __result)
        {
            try
            {
                int removed = outTargets.RemoveAll(hiddenOnHost);
                if (removed == 0) return;
                __result = outTargets.Count;
                RejectedEvaluations += removed;
            }
            catch (Exception ex) { Failed(ex); }
        }

        // Both planners can insert the current target without scoring it. A salvo can contain the
        // same target several times, but the return value counts distinct candidates.
        private static void SalvoFallback(Unit currentTarget, List<Unit> outTargets, ref int __result)
        {
            try
            {
                if (!HiddenOnHost(currentTarget)) return;
                int removed = outTargets.RemoveAll(unit => unit == currentTarget);
                if (removed == 0) return;
                __result = Math.Max(0, __result - 1);
                RejectedEvaluations++;
            }
            catch (Exception ex) { Failed(ex); }
        }

        // The stock salvo planner calls these again after delays. False runs its own cancellation bookkeeping.
        private static bool SalvoTarget(TrackingInfo ___trackingInfo, ref bool __result)
        {
            try
            {
                Unit target;
                if (___trackingInfo == null || !___trackingInfo.TryGetUnit(out target) || !HiddenOnHost(target)) return true;
                __result = false;
                return false;
            }
            catch (Exception ex) { Failed(ex); return true; }
        }

        private static bool QueuedTarget(Unit ___target, ref bool __result)
        {
            try
            {
                if (!HiddenOnHost(___target)) return true;
                __result = false;
                return false;
            }
            catch (Exception ex) { Failed(ex); return true; }
        }

        // Ordinary fire and individual aircraft salvo releases both pass the actual target here.
        // The host also receives a remote player's missile-launch command through LaunchMount.
        private static bool RegisterStation(Unit __instance, WeaponStation __0)
        {
            if (!(__instance is Ship)) return true;
            if (__instance.GetComponent<SubmarinePlatform>()) return Boss.K99BMount.Registered(__0);
            var escort = __instance.GetComponent<Content.SurfaceEscort>();
            return !escort || Content.SurfaceAirMount.KeepStation(__0, escort.UnitKey == "UT_Fathom");
        }

        private static bool SubmarineOwner(UnityEngine.Component part)
        {
            return part && part.GetComponentInParent<SubmarinePlatform>(true) && !Boss.K99BMount.Registered(part);
        }

        private static bool AllowDonorBehaviour(UnityEngine.Component __instance) { return !SubmarineOwner(__instance); }

        // Disabled components still wake on active UnitParts. With no stations, stock Awake
        // skips the elevationTransform fallback but still reads its localEulerAngles.
        internal static bool StrippedEscortTurret(string key, bool enabled, WeaponStation[] stations)
        {
            return !enabled && (stations == null || stations.Length == 0) && Content.SurfaceClass.Find(key) != null;
        }

        private static bool AllowTurretAwake(Turret __instance)
        {
            if (!AllowDonorBehaviour(__instance)) return false;
            bool enabled = __instance.enabled;
            if (enabled) return true;
            // Resolve the nearest unit so a parked aircraft never inherits the carrier's rule.
            var owner = __instance.GetComponentInParent<Unit>(true) as Ship;
            var escort = owner ? owner.GetComponent<Content.SurfaceEscort>() : null;
            return !escort || !StrippedEscortTurret(escort.UnitKey, enabled, __instance.GetWeaponStations());
        }

        private static void SyncDetector(TargetDetector __instance)
        {
            var boat = __instance.GetComponentInParent<SubmarinePlatform>(true);
            if(boat && boat.Fortress && boat.Fortress.Damage!=null &&
                (__instance==boat.Fortress.Damage.Search || __instance==boat.Fortress.Damage.Director)) return;
            if (boat) __instance.activated = __instance.IsOperational() && boat.DetectorExposed(__instance is Radar);
        }

        // The Medusa locator subscribes to radar warnings in Awake even on a disabled component.
        private static bool AllowRadarLocator(RadarLocator __instance)
        {
            return !__instance.GetComponentInParent<Acoustics.MaritimeSurfaceRadar>(true);
        }

        private static bool AllowDetectorSearch(TargetDetector __instance)
        {
            if (Acoustics.MaritimeSurfaceRadar.Owns(__instance)) return false;
            var boat = __instance.GetComponentInParent<SubmarinePlatform>(true);
            if(boat && boat.Fortress && boat.Fortress.Damage!=null && __instance is Radar)
                {
                    var damage=boat.Fortress.Damage;
                    return __instance==damage.Search && __instance.activated && __instance.IsOperational();
                }
                return !boat || (__instance.IsOperational() && boat.DetectorExposed(__instance is Radar));
        }

        // Station.Fire and the actual beam/bullet simulation need not run in the same tick.
        // Cancel residual commands without suppressing the native reload and cooling loops.
        private static bool InvalidMount(Weapon weapon)
        {
            var ship=weapon.attachedUnit as Ship;
            if(!ship || !ship.IsServer || !SubmarineRegistry.PlatformOf(ship)) return false;
            var m=weapon.GetComponentInParent<Boss.K99BMount>(true);
            return m && !m.CanFire(weapon.GetTarget());
        }
        private static void ValidateBurst(Gun __instance,ref int ___ticksSinceTriggerPull,ref float ___queuedBullets)
        {
            if(InvalidMount(__instance))
            {
                ___ticksSinceTriggerPull=Boss.K99BPointDefence.ReleasedTicks;
                ___queuedBullets=0;
            }
        }
        private static void ValidateBeam(Laser __instance,ref bool ___fireCommanded)
        {
            if(InvalidMount(__instance)) ___fireCommanded=false;
        }

        private static bool LauncherFire(MissileLauncher __instance, Unit owner, Unit __1)
        {
            if (owner is Ship && owner.GetComponent<Content.SurfaceEscort>()) return false;
            if (__instance && __instance.attachedUnit is Ship && __instance.attachedUnit.GetComponent<Content.SurfaceEscort>()) return false;
            var mount=__instance.GetComponentInParent<Boss.K99BMount>(true);
            if(mount) return mount.CanFire(__1);
            return !SubmarineOwner(__instance) && !SubmarineRegistry.PlatformOf(owner as Ship);
        }

        private static bool Fire(WeaponStation __instance, Unit owner, Unit target)
        {
            try
            {
                var boat=SubmarineRegistry.PlatformOf(owner as Ship);
                if(!HiddenOnHost(target) && (!boat || (boat.Fortress && Boss.K99BMount.Registered(__instance) &&
                    __instance.Weapons[0].GetComponentInParent<Boss.K99BMount>(true).CanFire(target)))) return true;
                RejectedShots++;
                return false;
            }
            catch (Exception ex) { Failed(ex); return !Boss.K99BMount.Registered(__instance); }
        }

        private static bool SetTurretTarget(Turret __instance, ref PersistentID id)
        {
            try
            {
                if (SubmarineOwner(__instance)) return false;
                Unit target;
                if (SubmarineRegistry.All.Count > 0 && id.TryGetUnit(out target) && HiddenOnHost(target))
                    id = PersistentID.None;
            }
            catch (Exception ex) { Failed(ex); }
            return true;
        }

        // Walk the live loadouts once at the depth boundary. A stowed turret or a disabled Gun component
        // can retain a valid surface assignment without ever receiving a FixedUpdate after the dive.
        internal static void OnSubmerged(Ship ship)
        {
            try
            {
                if (!installed || !Hidden(ship)) return;
                // every peer: the enemy HQs drop the track and the HUD / map / pilots' locks let go of it at once -
                // unless (Core 0.0.32) the local pilot's side already holds it on sonar: then the lock stays, its HUD marker
                // moving to the sonar fix on the surface
                PurgeTracks(ship);
                Aircraft localAircraft;
                if (!GameManager.GetLocalAircraft(out localAircraft) || !PlayerSonarLockAllowed(localAircraft, ship))
                    ReleaseLocalLocks(ship);
                if (!ship.IsServer) return;
                for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
                {
                    Unit owner = UnitRegistry.allUnits[i];
                    if (owner == null || owner.disabled || owner.weaponStations == null) continue;
                    foreach (WeaponStation station in owner.weaponStations)
                        if (station != null) ReleaseStation(owner, station, ship);
                }
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static void ReleaseStation(Unit owner, WeaponStation station, Ship ship)
        {
            try
            {
                if (station.Weapons != null)
                    foreach (Weapon weapon in station.Weapons)
                    {
                        if (weapon == null || weapon.GetTarget() != ship) continue;
                        if (!(weapon is Gun) && !(weapon is Laser) && !(weapon is JammingPod)) continue;
                        weapon.SetTarget(null);
                        ReleasedLocks++;
                    }
                if (station.Turrets == null) return;
                foreach (Turret turret in station.Turrets)
                {
                    if (turret == null || turret.GetTarget() != ship) continue;
                    // Use the stock bookkeeping and station RPC of the system that owned the lock.
                    if (!owner.LocalSim || (bool)turretManual.GetValue(turret))
                        turret.SetTarget(PersistentID.None, station.Number);
                    else if ((FireControl)turretFireControl.GetValue(turret) != null)
                        turret.SetTargetFromController(null);
                    else
                        chooseTarget(turret, false);
                    turretLockTime.SetValue(turret, 0f);
                    turretOnTarget.SetValue(turret, false);
                    ReleasedLocks++;
                }
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static bool SurfaceDecision(Ship ___ship) { return !SubmarineRegistry.IsSubmarine(___ship); }

        private static void ShipTick(ShipAI __instance, ref Unit ___currentTarget, ref float ___currentTargetPriority)
        {
            try
            {
                if (!___currentTarget || (!SubmarineOwner(__instance) && !HiddenOnHost(___currentTarget))) return;
                ___currentTarget = null;
                ___currentTargetPriority = 0f;
                ReleasedLocks++;
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static void PlaneTick(AIPilotCombatModes __instance, Pilot ___pilot, ref Unit ___currentTarget,
            ref TrackingInfo ___currentTargetTracking, ref WeaponInfo ___currentWeaponInfo, ref bool ___allowTargetAssessment)
        {
            try
            {
                if (!HiddenOnHost(___currentTarget)) return;
                planeMode.Invoke(__instance, planeNoTarget);
                PruneSelected(___pilot);
                ___currentTarget = null;
                ___currentTargetTracking = null;
                ___currentWeaponInfo = null;
                ___allowTargetAssessment = true;
                ReleasedLocks++;
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static void HeloTick(AIHeloCombatState __instance, Pilot ___pilot, ref Unit ___currentTarget, ref WeaponInfo ___currentWeaponInfo)
        {
            try
            {
                if (!HiddenOnHost(___currentTarget)) return;
                heloMode.Invoke(__instance, heloNoTarget);
                PruneSelected(___pilot);
                ___currentTarget = null;
                ___currentWeaponInfo = null;
                ReleasedLocks++;
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static bool SetGunTarget(Gun __instance, ref Unit target, ref int ___ticksSinceTriggerPull)
        {
            try
            {
                if (HiddenOnHost(target)) target = null;
                if (SubmarineOwner(__instance)) { ___ticksSinceTriggerPull = 2; return false; }
                // Release a burst aimed at a diving boat. A newly assigned valid target keeps its own trigger.
                if (target == null && HiddenOnHost(__instance.GetTarget())) ___ticksSinceTriggerPull = 2;
            }
            catch (Exception ex) { Failed(ex); }
            return true;
        }

        private static void SetWeaponTarget(ref Unit target)
        {
            try { if (HiddenOnHost(target)) target = null; }
            catch (Exception ex) { Failed(ex); }
        }

        // These are local input/selection operations, including on a pure client's own aircraft.
        // The host independently enforces the firing rule above, without a custom network message.
        private static bool SelectPrimary(Pilot __instance, Unit __0)
        {
            try { return !Hidden(__0) || __instance.aircraft == null || !__instance.aircraft.LocalSim || PlayerSonarLockAllowed(__instance.aircraft, __0); }
            catch (Exception ex) { Failed(ex); return true; }
        }

        private static bool SelectTarget(Aircraft ___aircraft, Unit target)
        {
            try { return !Hidden(target) || ___aircraft == null || !___aircraft.LocalSim || PlayerSonarLockAllowed(___aircraft, target); }
            catch (Exception ex) { Failed(ex); return true; }
        }

        private static void PilotTick(Pilot __instance)
        {
            try
            {
                if (SubmarineRegistry.All.Count > 0 && __instance.aircraft != null && __instance.aircraft.LocalSim)
                    PruneSelected(__instance);
            }
            catch (Exception ex) { Failed(ex); }
        }

        // CombatHUD.TargetSelect inserts straight into the list it shares with WeaponManager and marks the HUD marker
        // selected. Before 0.0.30 this removed a hidden boat from that list only: the marker (and map icon) stayed
        // "locked" while CombatHUD.HasTargets was false, and ExtraUiInput skips the stock Cancel (C) entirely without
        // targets, so C could never clear the lock that was still drawn. Every removal now goes through the marker too.
        private static readonly List<Unit> pruned = new List<Unit>();

        private static void PruneSelected(Pilot pilot)
        {
            Aircraft aircraft = pilot ? pilot.aircraft : null;
            // TargetListChanged also sends station targets through the aircraft's network session.
            if (!aircraft || (!aircraft.IsServer && (!aircraft.Client || !aircraft.Client.IsConnected))) return;
            Unit primary = pilot.GetPrimaryTarget();
            if (Hidden(primary) && !PlayerSonarLockAllowed(aircraft, primary))
            {
                pilot.SetPrimaryTarget(null);
                ReleasedLocks++;
            }
            WeaponManager manager = aircraft.weaponManager;
            if (manager == null) return;
            List<Unit> list = manager.GetTargetList();
            pruned.Clear();
            // Core 0.0.32: the local player's sonar-held boat stays locked; everything else hidden goes
            for (int i = 0; i < list.Count; i++)
                if (Hidden(list[i]) && !PlayerSonarLockAllowed(aircraft, list[i])) pruned.Add(list[i]);
            if (pruned.Count == 0) return;
            for (int i = 0; i < pruned.Count; i++) list.Remove(pruned[i]);
            if (HudAircraft() == pilot.aircraft)
                for (int i = 0; i < pruned.Count; i++) ReleaseHudSelection(pruned[i]);
            manager.TargetListChanged();
            ReleasedLocks += pruned.Count;
            pruned.Clear();
        }

        // ---------------------------------------------------------------- the stock Cancel (C) key

        /// <summary>What one press of the stock Cancel / Deselect key (C) clears (Core 0.0.30).</summary>
        [Flags]
        public enum DeselectClear
        {
            None = 0,
            /// <summary>The stock game deselects the last locked unit (a tap) - its own code, untouched.</summary>
            StockLast = 1,
            /// <summary>The stock game deselects every locked unit (a hold) - its own code, untouched.</summary>
            StockAll = 2,
            /// <summary>HUD markers still drawn as locked whose unit is no longer in the target list (a boat that dived).</summary>
            StaleMarkers = 4,
            /// <summary>The track locked on the ASW sonar chart.</summary>
            ChartTrack = 8,
            FriendlyUnits = 16,
            WireSelection = 32,
            FriendlyMapIcons = 64
        }

        /// <summary>
        /// The configured Cancel action clears the entire local selection on tap or hold.
        /// </summary>
        public static DeselectClear DeselectPlan(bool tap, bool hold, bool hudHadTargets, bool staleMarker, bool chartTrackLocked)
        {
            DeselectClear plan = DeselectClear.None;
            if (!tap && !hold) return plan;
            if (hudHadTargets) plan |= DeselectClear.StockAll;
            if (staleMarker) plan |= DeselectClear.StaleMarkers;
            if (chartTrackLocked) plan |= DeselectClear.ChartTrack;
            return plan;
        }

        /// <summary>
        /// Pure check of a press: after it, neither a unit lock (stock list or stale marker) nor the chart's track is
        /// left when the press was meant to clear everything there was.
        /// </summary>
        public static bool DeselectClearsAll(DeselectClear plan, bool hudHadTargets, bool staleMarker, bool chartTrackLocked)
        {
            if (hudHadTargets && (plan & DeselectClear.StockAll) == 0) return false;
            if (staleMarker && (plan & DeselectClear.StaleMarkers) == 0) return false;
            if (chartTrackLocked && (plan & DeselectClear.ChartTrack) == 0) return false;
            return true;
        }

        public static int CancelSweeps { get; private set; }
        public static int StaleMarkersCleared { get; private set; }
        private static FieldInfo hudMarkers;

        private static void InstallDeselect(Harmony harmony)
        {
            try
            {
                hudMarkers = AccessTools.Field(typeof(CombatHUD), "markerLookup");
                MethodInfo update = AccessTools.Method(typeof(ExtraUiInput), "Update");
                if (update == null) return;
                harmony.Patch(update, new HarmonyMethod(typeof(StockTargeting), "CancelBefore"), new HarmonyMethod(typeof(StockTargeting), "CancelAfter"));
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: the Cancel (C) follow-up could not be installed: " + ex.Message);
            }
        }

        private static Aircraft HudAircraft()
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            return hud != null ? hud.aircraft : null;
        }

        private static Dictionary<Unit, HUDUnitMarker> Markers()
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            return hud != null && hudMarkers != null ? hudMarkers.GetValue(hud) as Dictionary<Unit, HUDUnitMarker> : null;
        }

        /// <summary>The HUD marker and the map icon of a unit let go of their "locked" look.</summary>
        private static void ReleaseHudSelection(Unit unit)
        {
            if (ReferenceEquals(unit, null)) return;
            Dictionary<Unit, HUDUnitMarker> markers = Markers();
            HUDUnitMarker marker;
            if (markers != null && markers.TryGetValue(unit, out marker) && marker != null && marker.selected)
            {
                marker.DeselectMarker();
                StaleMarkersCleared++;
                return;
            }
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            // An enemy may dive before the local map has ever tracked it.
            UnitMapIcon icon;
            if (map && unit && DynamicMap.TryGetMapIcon(unit, out icon) && icon)
                map.DeselectIcon(unit);
        }

        /// <summary>A boat that just dived leaves the local pilot's list and the HUD at once (not a tick later).</summary>
        private static void ReleaseLocalLocks(Ship ship)
        {
            Aircraft local;
            if (GameManager.GetLocalAircraft(out local) && local && local.weaponManager != null)
            {
                List<Unit> list = local.weaponManager.GetTargetList();
                if (list != null && list.Remove(ship))
                {
                    if (local.IsServer || (local.Client && local.Client.IsConnected)) local.weaponManager.TargetListChanged();
                    ReleasedLocks++;
                }
            }
            ReleaseHudSelection(ship);
            Display.SonarHudMarkers.RetireHidden(SceneSingleton<CombatHUD>.i,ship);
        }

        private static int StaleCount(bool clear)
        {
            Dictionary<Unit, HUDUnitMarker> markers = Markers();
            Aircraft a = HudAircraft();
            List<Unit> list = a != null && a.weaponManager != null ? a.weaponManager.GetTargetList() : null;
            if (markers == null) return 0;
            int n = 0;
            List<HUDUnitMarker> stale = null;
            foreach (KeyValuePair<Unit, HUDUnitMarker> pair in markers)
            {
                HUDUnitMarker m = pair.Value;
                if (m == null || !m.selected || (list != null && list.Contains(pair.Key))) continue;
                n++;
                if (!clear) continue;
                if (stale == null) stale = new List<HUDUnitMarker>();
                stale.Add(m);
            }
            if (stale != null)
                for (int i = 0; i < stale.Count; i++)
                {
                    stale[i].DeselectMarker();
                    StaleMarkersCleared++;
                }
            return n;
        }

        private static void CancelBefore(out bool __state)
        {
            __state = false;
            try
            {
                CombatHUD hud = SceneSingleton<CombatHUD>.i;
                __state = hud != null && hud.HasTargets;
            }
            catch (Exception ex) { Failed(ex); }
        }

        internal static bool ShouldClearFriendlyTorpedoOnCancel(bool hasWireSelection, bool hasSelectedMapIcon)
        {
            return hasWireSelection || hasSelectedMapIcon;
        }

        /// <summary>Complete the stock tap/hold plan for a confirmed Cancel press.</summary>
        public static DeselectClear EvaluateCancelAction(DeselectClear stockPlan, bool hasWireSelection, bool hasSelectedMapIcon)
        {
            // A primary friendly selection can exist independently of CombatHUD.HasTargets.
            DeselectClear plan = stockPlan | DeselectClear.FriendlyUnits;
            if (hasSelectedMapIcon) plan |= DeselectClear.FriendlyMapIcons;
            if (ShouldClearFriendlyTorpedoOnCancel(hasWireSelection, hasSelectedMapIcon)) plan |= DeselectClear.WireSelection;
            return plan;
        }

        private static void ClearFriendlySelection(DeselectClear plan, DynamicMap map)
        {
            if ((plan & DeselectClear.WireSelection) != 0) Display.WireGuideHud.ClearSelection();
            if ((plan & DeselectClear.FriendlyUnits) == 0) return;

            // A world click can leave a HUD selection without a map icon. Conversely,
            // the helm can have a map selection without an aircraft or a CombatHUD.
            FactionHQ local;
            if (!GameManager.GetLocalHQ(out local) || !local)
            {
                local = map ? map.HQ : null;
                if (!local) return;
            }
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            Aircraft aircraft = hud ? hud.aircraft : null;
            if (aircraft && aircraft.pilots != null)
                foreach (Pilot pilot in aircraft.pilots)
                {
                    Unit primary = pilot ? pilot.GetPrimaryTarget() : null;
                    if (primary && primary.NetworkHQ == local) pilot.SetPrimaryTarget(null);
                }
            var targets = aircraft && aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
            if (targets != null && targets.Count != 0)
                foreach (Unit unit in targets.ToArray())
                    if (unit && unit.NetworkHQ == local && targets.Contains(unit)) hud.DeSelectUnit(unit);

            // Stock callbacks mutate selectedIcons. Deselect individually so a tap
            // doesn't also drop unrelated locks, airfields or custom map markers.
            var icons = map ? map.selectedIcons : null;
            if ((plan & DeselectClear.FriendlyMapIcons) == 0 || icons == null || icons.Count == 0) return;
            foreach (MapIcon item in icons.ToArray())
            {
                UnitMapIcon icon = item as UnitMapIcon;
                if (icon && icon.unit && icon.unit.NetworkHQ == local && icons.Contains(item))
                    map.DeselectIcon(icon.unit);
            }
        }

        // Run after stock input even when HasTargets was false.
        private static void CancelAfter(bool __state)
        {
            try
            {
                Rewired.Player input = GameManager.playerInput;
                if (input == null || Helm.HelmStation.Typing()) return;
                bool hold = input.GetButtonTimedPressDown("Cancel", PlayerSettings.pressDelay);
                bool tap = input.GetButtonTimedPressUp("Cancel", 0f, PlayerSettings.pressDelay);
                bool pressed = input.GetButtonDown("Cancel");
                if (!pressed && !hold && !tap) return;
                Undertow.Display.AswStation asw = Undertow.Display.AswStation.Instance;
                bool chart = asw != null && asw.ChartTrackLocked;
                DeselectClear plan = DeselectPlan(pressed || tap, hold, __state, StaleCount(false) > 0, chart);
                CombatHUD hud = SceneSingleton<CombatHUD>.i;
                Aircraft local;
                if (!GameManager.GetLocalAircraft(out local) && hud) local = hud.aircraft;
                // Clear the independent selections even when the stock HUD has no aircraft.
                var helm = Helm.HelmStation.Instance;
                if (helm && helm.Active) helm.ClearStoreTrack();
                if (asw != null) asw.ClearChartTrack();
                if (Display.WireGuideHud.HasSelection) Display.WireGuideHud.ClearSelection();
                if (hud && hud.HasTargets) hud.DeselectAll(false);
                if (local && local.weaponManager)
                {
                    var list = local.weaponManager.GetTargetList();
                    if (list != null && list.Count > 0) { list.Clear(); local.weaponManager.TargetListChanged(); }
                    if (local.pilots != null)
                        foreach (var pilot in local.pilots)
                            if (pilot && pilot.GetPrimaryTarget()) pilot.SetPrimaryTarget(null);
                }
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                plan = EvaluateCancelAction(plan, Display.WireGuideHud.HasSelection, map && map.selectedIcons != null && map.selectedIcons.Count != 0);
                ClearFriendlySelection(plan, map);
                if (map && map.selectedIcons != null && map.selectedIcons.Count != 0) map.DeselectAllIcons();
                if ((plan & DeselectClear.StaleMarkers) != 0) StaleCount(true);
                CancelSweeps++;
            }
            catch (Exception ex) { Failed(ex); }
        }
    }
}
