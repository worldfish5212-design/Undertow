using System;
using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Ocean;
using Undertow.Stores;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// The native weapon-wheel station of an airborne LT-324, LT-324G or DCB-200 (Core 0.0.30).
    ///
    /// Why it never fired before: the store builder's UT_Air_ mounts are art only (their prefab holds UT_VisualStores
    /// and no Weapon, ammo 0), so Hardpoint.SpawnMount found no Weapon to register, WeaponManager built no station for
    /// them, and the native weapon wheel never offered them - only the practice panel (Alt+F8) and the aircraft's own
    /// AI could let one go. Now SpawnMount's postfix adds this Weapon to the spawned art and registers it the stock way
    /// (one station per model, its count the live stores on the pylons / in the bay), and the native Fire on that
    /// station is taken over: it never reaches a stock missile path, it releases one real carried store as a
    /// physical TorpedoRun at the sonar chart's track, the map pin, or blind ahead over water.
    /// </summary>
    public sealed class AirStoreWeapon : Weapon
    {
        public string Model { get; private set; }
        public static int Releases { get; private set; }
        public static int Refusals { get; private set; }
        public static int Suppressed { get; private set; }
        private Transform art;
        private float nextRecount;
        private static readonly Dictionary<string, WeaponInfo> infos = new Dictionary<string, WeaponInfo>();
        private static Sprite icon, nuclearIcon;
        private static bool iconLooked, nuclearIconLooked, warned;

        internal static bool TacticalThresholdAllowsNuclearDepthBomb()
        {
            try
            {
                return NetworkSceneSingleton<MissionManager>.i && MissionManager.AllowTactical();
            }
            catch (Exception) { return false; }
        }

        private DepthBay depthBay;
        private bool stacked;

        internal static float Interval(string model,bool heavy)
        {
            return DepthChargeShock.IsNuclearDepthBomb(model)?1f:heavy?.095f:.25f;
        }

        // WeaponManager groups by WeaponInfo identity. Never change a light
        // aircraft's timer when another pilot fits the same store on a tower.
        internal static WeaponInfo InfoFor(string model,bool heavy=false,bool tower=false)
        {
            WeaponInfo info;
            bool charge = AirStoreFittings.IsDepthCharge(model);
            bool nuclearDepth = DepthChargeShock.IsNuclearDepthBomb(model);
            string key=tower?model+"/tower":heavy?model+"/heavy":model;
            if (infos.TryGetValue(key, out info) && info)
            {
                // Core 0.0.32: a station made before the encyclopedia had loaded still gets its body for the bomb sight
                if (charge) BombSight(info, model);
                // Pass 3A-2: an info first made in Encyclopedia.AfterLoad (the standard racks) gets its icon once there is one
                if (!info.weaponIcon) info.weaponIcon = nuclearDepth ? (StockNuclearIcon() ?? StockIcon()) : StockIcon();
                return info;
            }
            info = ScriptableObject.CreateInstance<WeaponInfo>();
            info.name = "UT_AirStore_" + model;
            info.hideFlags = HideFlags.DontUnloadUnusedAsset;
            info.weaponName = nuclearDepth ? "DCB-N15 nuclear depth bomb" : model + (charge ? " depth charge" : model == "LT-324G" ? " glide ASW torpedo" : " ASW torpedo");
            info.shortName = model;
            info.description = nuclearDepth ? "15 kt tactical nuclear depth bomb (unlocked at tactical threshold; safe-escape fuse, 1.1 km lethal crush radius)." :
                charge ? "Ballistic depth charge with native CCIP/CCRP sight." :
                "Active-homing lightweight torpedo: on the sonar chart's track, the map pin, or a blind search 600 m ahead.";
            info.fireInterval = Interval(model,heavy);
            info.nuclear = nuclearDepth;
            info.strategic = false;
            // nothing in the stock planners scores it (zero effectiveness): the aircraft's own ASW AI drops these
            info.effectiveness = default(RoleIdentity);
            info.useWeaponDoors = true;
            try { info.costPerRound = AircraftStorePrices.MountCost(model, 1); } catch (ArgumentException) { }
            info.weaponIcon = nuclearDepth ? (StockNuclearIcon() ?? StockIcon()) : StockIcon();
            // Core 0.0.32: a depth charge is a bomb to the HUD - CombatHUD.ShowWeaponStation builds the native
            // HUDBombingState for it (CCIP pipper, fall line and time; CCRP bar, countdown and circle on a lock)
            if (charge) BombSight(info, model);
            infos[key] = info;
            return info;
        }

        /// <summary>What the native bomb sight reads of a depth charge's weapon info: a bomb, its mass, no muzzle velocity, its body.</summary>
        private static void BombSight(WeaponInfo info, string model)
        {
            info.bomb = true;
            info.massPerRound = TorpedoUnitFactory.DepthChargeMassKg(model);
            info.muzzleVelocity = 0f;
            info.airburstHeight = 0f;
            if (!info.weaponPrefab) info.weaponPrefab = TorpedoUnitFactory.PrefabFor(model);
        }

        /// <summary>
        /// Core 0.0.32: HUDBombingState.SetHUDWeaponState reads weaponInfo.weaponPrefab's Missile (drag, fin area). An
        /// airborne store's station whose info has no body yet gets it here first, so the sight never meets a null prefab.
        /// </summary>
        private static void BombSight_Prefix(WeaponStation weaponStation)
        {
            try
            {
                AirStoreWeapon w = Of(weaponStation);
                if (!w || weaponStation.WeaponInfo == null || weaponStation.WeaponInfo.weaponPrefab) return;
                GameObject prefab = TorpedoUnitFactory.PrefabFor(w.Model);
                if (prefab) weaponStation.WeaponInfo.weaponPrefab = prefab;
            }
            catch (Exception) { }
        }

        private static Sprite StockIcon()
        {
            if (icon || iconLooked) return icon;
            Encyclopedia e = GameEncyclopedia.Current;
            // (looked at again until the encyclopedia has its mounts: the standard racks ask during its AfterLoad)
            if (e == null || e.weaponMounts == null || e.weaponMounts.Count == 0) return null;
            iconLooked = true;
            foreach (WeaponMount m in e.weaponMounts)
                if (m && m.info && m.info.bomb && !m.info.nuclear && m.info.weaponIcon) { icon = m.info.weaponIcon; break; }
            return icon;
        }

        private static Sprite StockNuclearIcon()
        {
            if (nuclearIcon || nuclearIconLooked) return nuclearIcon;
            Encyclopedia e = GameEncyclopedia.Current;
            if (e == null || e.weaponMounts == null || e.weaponMounts.Count == 0) return null;
            nuclearIconLooked = true;
            foreach (WeaponMount m in e.weaponMounts)
                if (m && m.info && m.info.bomb && m.info.nuclear && m.info.weaponIcon) { nuclearIcon = m.info.weaponIcon; break; }
            return nuclearIcon;
        }

        // ---------------------------------------------------------------- the station on the native wheel

        private static void Spawned_Postfix(Hardpoint __instance, Aircraft __0, NuclearOption.SavedMission.Loadout.Mount __1, GameObject __result)
        {
            var selected = __1.WeaponMount;
            try
            {
                if (!__result || !__0 || !selected || __0.weaponManager == null) return;
                if (__0.GetComponent<MaritimeSurfaceRadar>())
                    foreach (var pod in __result.GetComponentsInChildren<JammingPod>(true)) pod.enabled = false;
                BuoyPack pack = BuoyPacks.For(selected.jsonKey);
                if (pack != null)
                {
                    BuoyStation.Bind(__0, __instance, selected, __result, pack);
                    return;
                }
                string model = AirStoreFittings.ResolveAirWeaponModel(selected.jsonKey, selected.mountName);
                if (model == null || __result.GetComponent<AirStoreWeapon>()) return;
                // Pass 3A-2: a standard ASW rack (AswLoadoutExpander) is spawned empty: its stores' 3D models are hung first
                AswStoreRackMarker rack = __result.GetComponent<AswStoreRackMarker>();
                if (rack)
                {
                    string rackModel = AirStoreFittings.IsAirWeapon(rack.Model) ? rack.Model : model;
                    int rackCount = rack.Count > 0 ? rack.Count : AswLoadoutExpander.StoreCountOf(selected.jsonKey, selected.mountName);
                    Transform empty = __result.transform.Find("UT_VisualStores");
                    if (!empty || empty.childCount == 0) AswLoadoutExpander.PopulateRack(__result.transform, rackModel, rackCount);
                }
                Transform stores = __result.transform.Find("UT_VisualStores");
                if (!stores) stores = FindDeep(__result.transform, "UT_VisualStores");
                if (!stores) return;
                AirStoreWeapon weapon = __result.AddComponent<AirStoreWeapon>();
                weapon.Model = model;
                weapon.art = stores;
                weapon.depthBay=DepthBay.Find(model,stores.childCount);
                weapon.stacked=weapon.depthBay!=null || (stores.childCount==HeavyTorpedoRack.Mercator && HeavyTorpedoRack.IsRack(model,stores.childCount));
                bool heavy=stores.childCount>1 && __0.definition && HeavyTorpedoRack.Carrier(__0.definition.jsonKey);
                weapon.info = InfoFor(model,heavy,weapon.stacked);
                weapon.Rearmable = true;
                weapon.Safety = false;
                weapon.ammo = weapon.LiveCount();
                __0.weaponManager.RegisterWeapon(weapon, selected, __instance);
                // Core 0.0.31: the station counts its stores at once (Ammo / FullAmmo never 0 on spawn) and no gear /
                // ground safety holds the trigger: Release itself refuses on the ground
                weapon.Resync();
                ClearSafeties(weapon.weaponStation);
            }
            catch (Exception ex)
            {
                if (warned) return;
                warned = true;
                UndertowPlugin.Log.LogWarning("Undertow: an airborne store could not be put on the weapon wheel: " + ex);
            }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (!root) return null;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child.name == name) return child;
                Transform deeper = FindDeep(child, name);
                if (deeper) return deeper;
            }
            return null;
        }

        private static readonly System.Reflection.FieldInfo GearSafety = HarmonyLib.AccessTools.Field(typeof(WeaponStation), "gearSafety");
        private static readonly System.Reflection.FieldInfo GroundSafety = HarmonyLib.AccessTools.Field(typeof(WeaponStation), "groundSafety");

        private static void ClearSafeties(WeaponStation station)
        {
            if (station == null) return;
            if (GearSafety != null && GearSafety.FieldType == typeof(bool)) GearSafety.SetValue(station, false);
            if (GroundSafety != null && GroundSafety.FieldType == typeof(bool)) GroundSafety.SetValue(station, false);
        }

        internal int LiveCount()
        {
            if (!art) return 0;
            int n = 0;
            foreach (Transform item in art) if (item && item.gameObject.activeSelf) n++;
            return n;
        }

        private int FullCount()
        {
            return art ? art.childCount : 0;
        }

        public override int GetAmmoLoaded() { return LiveCount(); }
        public override int GetAmmoTotal() { return LiveCount(); }
        public override int GetFullAmmo() { return FullCount(); }
        public override bool HasMagazines() { return false; }
        public override float GetReloadProgress() { return 1f; }

        // Releases go through ManagerFire_Prefix / StationFire_Prefix / StationLaunch_Prefix; a direct call never spawns a stock projectile.
        public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint) { }
        public override void RemoteSingleFire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint) { }

        /// <summary>A re-arm puts every store back on the pylon / in the bay.</summary>
        public override void Rearm(int amount, WeaponStation station)
        {
            if (art) foreach (Transform item in art) if (item) item.gameObject.SetActive(true);
            Resync();
        }

        private void Update()
        {
            // the AI (TryConsumeForAI) and the practice panel take stores off too: the wheel's count follows
            if (Time.unscaledTime < nextRecount) return;
            nextRecount = Time.unscaledTime + .5f;
            if (LiveCount() != ammo) Resync();
        }

        // Hardpoint.SpawnMount accounts for emptyMass only. These stores
        // have no native Bomb components to credit/debit the live rounds.
        float appliedPayload;
        private void SetPayload(float kg)
        {
            if(hardpoint==null || !hardpoint.part || !hardpoint.part.rb || kg==appliedPayload)return;
            hardpoint.ModifyMass(kg-appliedPayload);
            appliedPayload=kg;
        }
        private void OnDestroy(){if(appliedPayload!=0)SetPayload(0);}
        private void Resync()
        {
            ammo = LiveCount();
            if(art && stacked){
                HeavyTorpedoRack.SetShelves(art,ammo,depthBay);
                if(mount && attachedUnit && attachedUnit.networked)
                    SetPayload(ammo*((mount.mass-mount.emptyMass)/art.childCount));
            }
            if (weaponStation == null) return;
            weaponStation.AccountAmmo();
            weaponStation.Updated();
        }

        /// <summary>Takes the last live store off this pylon / out of this bay (its doors spring open): where it leaves from.</summary>
        private bool TryTake(Aircraft aircraft, out Vector3 releaseLocal, out Vector3 releaseForward, out GameObject taken)
        {
            releaseLocal = Vector3.zero;
            releaseForward = aircraft.transform.forward;
            taken = null;
            if (!art) return false;
            for (int i = art.childCount - 1; i >= 0; i--)
            {
                Transform item = art.GetChild(i);
                if (!item || !item.gameObject.activeSelf) continue;
                if (hardpoint != null && hardpoint.bayDoors != null && hardpoint.bayDoors.Length > 0){
                    if(HeavyTorpedoRack.IsRack(Model,art.childCount))hardpoint.SetBayDoorsInstant(true);
                    hardpoint.SpringOpenBayDoors();
                }
                releaseLocal = item.position;
                item.gameObject.SetActive(false);
                taken = item.gameObject;
                Resync();
                return true;
            }
            return false;
        }

        internal static AirStoreWeapon Of(WeaponStation station)
        {
            if (station == null || station.Weapons == null) return null;
            for (int i = 0; i < station.Weapons.Count; i++)
            {
                AirStoreWeapon w = station.Weapons[i] as AirStoreWeapon;
                if (w) return w;
            }
            return null;
        }

        // ---------------------------------------------------------------- the native Fire

        /// <summary>
        /// Pure (Core 0.0.31): whether a station may release again. A station that never fired (LastFiredTime 0, or a
        /// time from before the level clock restarted) is always ready: the first shot right after spawn is never held.
        /// </summary>
        public static bool CooldownReady(float nowTime, float lastFiredTime, float intervalSec)
        {
            return lastFiredTime <= 0f || nowTime < lastFiredTime || nowTime - lastFiredTime >= intervalSec;
        }

        /// <summary>
        /// Core 0.0.31, the Spacebar: WeaponManager.Fire checks the station's safety and Ready() and then, with at most
        /// one target (always so for a submerged sonar track or a blind drop), calls WeaponStation.LaunchMount - never
        /// WeaponStation.Fire - whose prefix used to swallow the press. An airborne store station is taken here, first,
        /// before the safety, the target list, SalvoFire or another mod's patch can intervene.
        /// </summary>
        private static bool ManagerFire_Prefix(WeaponManager __instance, Aircraft ___aircraft)
        {
            if (!__instance || !___aircraft) return true;
            WeaponStation st = __instance.currentWeaponStation;
            if (BuoyStation.Handle(st, ___aircraft)) return false;
            if (!Of(st)) return true;
            try { Release(st, ___aircraft); }
            catch (Exception ex) { UndertowPlugin.Log.LogWarning("Undertow: an airborne release failed: " + ex); }
            Suppressed++;
            return false;
        }

        private static bool StationFire_Prefix(WeaponStation __instance, Unit __0)
        {
            if (BuoyStation.Handle(__instance, __0 as Aircraft)) return false;
            AirStoreWeapon any = Of(__instance);
            if (!any) return true;
            try { Release(__instance, __0 as Aircraft); }
            catch (Exception ex) { UndertowPlugin.Log.LogWarning("Undertow: an airborne release failed: " + ex); }
            Suppressed++;
            return false;
        }

        // Anything calling LaunchMount directly (the stock single-target path, another mod) releases the store cleanly
        // instead of the press being swallowed. Release sends remote pilot input to the server.
        private static bool StationLaunch_Prefix(WeaponStation __instance, Unit __0)
        {
            if (BuoyStation.Handle(__instance, __0 as Aircraft)) return false;
            if (!Of(__instance)) return true;
            try { Release(__instance, __0 as Aircraft); }
            catch (Exception ex) { UndertowPlugin.Log.LogWarning("Undertow: an airborne release failed: " + ex); }
            Suppressed++;
            return false;
        }

        private static void Say(string zh, string en)
        {
            Display.AswStation s = Display.AswStation.Instance;
            if (s) s.Say(zh, en, 3f);
        }

        /// <summary>
        /// Core 0.0.32: the sonar track a release is aimed with - the ASW kit's chart lock first; else, on any aircraft (an
        /// ASW kit or a stock fighter / bomber / helicopter without one), the first unit locked on the HUD that the side's
        /// sonar holds a fire-quality surface fix on. Null when neither.
        /// </summary>
        internal static Track LockedSonarTrack(Aircraft aircraft, AirKit kit, AcousticDriver d)
        {
            Track current = kit != null ? kit.Fire.Current : null;
            if (current != null) return current;
            var station=Display.AswStation.Instance;
            if(aircraft && station && station.RackAircraft==aircraft && station.RackTrack!=null)
                return station.RackTrack;
            if (!aircraft || d == null || aircraft.weaponManager == null) return null;
            List<Unit> targets = aircraft.weaponManager.GetTargetList();
            if (targets == null) return null;
            for (int i = 0; i < targets.Count; i++)
            {
                Track hud;
                if (targets[i] && d.TryGetSonarFixForUnit(aircraft.NetworkHQ, targets[i], out hud)) return hud;
                if (targets[i] is Ship && kit != null && kit.Picture != null && kit.Maritime)
                {
                    var carrier = d.CarrierOf(targets[i]);
                    if (carrier != null && carrier.Source != null)
                        foreach (var track in kit.Picture.Tracks)
                            if (track != null && !track.Empty && !track.Dropped && track.TruthId == carrier.Source.Id &&
                                track.Iff != TrackIff.Friendly && TrackDesignator.CanFireTrack(track)) return track;
                }
            }
            return null;
        }

        // ---------------------------------------------------------------- the ballistic drop and its sight (Pass 3A-2)

        /// <summary>
        /// Pure: where a depth charge's ballistic fall starts (global metres, y above the sea) - the aircraft's position
        /// less its definition's spawn offset, exactly the origin of the native sight (HUDBombingState.CCIPTrajectory).
        /// </summary>
        public static Vector3 ComputeBallisticDropOrigin(GlobalPosition aircraftPos, float spawnOffsetY)
        {
            return new Vector3(aircraftPos.x, aircraftPos.y - spawnOffsetY, aircraftPos.z);
        }

        /// <summary>Pure: a depth charge's velocity as it leaves: the aircraft's, plus the sight's 2.45 m/s downward ejection.</summary>
        public static Vector3 ComputeBallisticDropVelocity(Vector3 aircraftVel)
        {
            return aircraftVel - Vector3.up * (OrdnanceMotion.Gravity * 0.25f);
        }

        /// <summary>Pure: a depth charge's quadratic air drag factor from where it starts, 1/m (its body's Cd, area and mass).</summary>
        public static float BallisticDragFor(string model, float originAltitudeM)
        {
            return OrdnanceMotion.BallisticDragFactor(originAltitudeM, TorpedoUnitFactory.DepthChargeDragCoef(model),
                TorpedoUnitFactory.DepthChargeFinArea(model), TorpedoUnitFactory.DepthChargeMassKg(model));
        }

        /// <summary>
        /// Where a depth charge let go from the aircraft now meets the sea: the one solution both the CCIP pipper and the
        /// release use (the same origin, velocity, drag and 0.02 s integration), so the splash is on the pipper.
        /// </summary>
        internal static bool PredictDepthChargeSplash(Aircraft aircraft, string model, out Vector3 origin, out Vector3 velocity,
            out float dragK, out float impactX, out float impactZ, out float fallTime, bool gravity=false)
        {
            float spawnOffsetY = aircraft.definition != null ? aircraft.definition.spawnOffset.y : 0f;
            origin = ComputeBallisticDropOrigin(aircraft.GlobalPosition(), spawnOffsetY);
            velocity = aircraft.rb ? aircraft.rb.linearVelocity : Vector3.zero;
            if(!gravity)velocity=ComputeBallisticDropVelocity(velocity);
            dragK = BallisticDragFor(model, origin.y);
            return OrdnanceMotion.PredictBallisticWaterImpact(origin, velocity, dragK, out impactX, out impactZ, out fallTime,gravity);
        }

        private static readonly System.Reflection.FieldInfo CcipStation = HarmonyLib.AccessTools.Field(typeof(HUDBombingState), "weaponStation");
        private static readonly System.Reflection.FieldInfo CcipImpactPoint = HarmonyLib.AccessTools.Field(typeof(HUDBombingState), "ccipImpactPoint");
        private static readonly System.Reflection.FieldInfo CcipFallTime = HarmonyLib.AccessTools.Field(typeof(HUDBombingState), "ccipFallTime");
        private static readonly System.Reflection.FieldInfo CcipPipper = HarmonyLib.AccessTools.Field(typeof(HUDBombingState), "ccipPipper");
        private static readonly System.Reflection.FieldInfo CcipLine = HarmonyLib.AccessTools.Field(typeof(HUDBombingState), "ccipLine");
        public static int CcipAligned { get; private set; }
        private static bool ccipWarned;

        /// <summary>
        /// Pass 3A-2: the stock sight integrates in coarse, growing steps (0.54 s and up: ~30 m short at 600 m, ~117 m at
        /// 4 km). With a depth charge selected its impact point is replaced by the fine 0.02 s solution the release
        /// flies (<see cref="PredictDepthChargeSplash"/>), and its fall time with that solution's.
        /// </summary>
        private static void CcipTrajectory_Postfix(HUDBombingState __instance, Aircraft __0)
        {
            try
            {
                if (__instance == null || !__0 || CcipStation == null || CcipImpactPoint == null) return;
                AirStoreWeapon w = Of(CcipStation.GetValue(__instance) as WeaponStation);
                if (!w || !AirStoreFittings.IsDepthCharge(w.Model)) return;
                Vector3 origin, velocity;
                float dragK, ix, iz, fallTime;
                if (!PredictDepthChargeSplash(__0, w.Model, out origin, out velocity, out dragK, out ix, out iz, out fallTime,w.stacked)) return;
                CcipImpactPoint.SetValue(__instance, new GlobalPosition(ix, 0f, iz));
                TMPro.TextMeshProUGUI text = CcipFallTime != null ? CcipFallTime.GetValue(__instance) as TMPro.TextMeshProUGUI : null;
                if (text != null)
                {
                    text.text = string.Format("{0:F1}s", fallTime);
                    if (!text.enabled) text.enabled = true;
                }
                // the stock sim may have given up short of the sea at height: the fine solution shows the pipper again
                // (UpdatePipperPosition, called next, still hides it when it is behind the camera)
                UnityEngine.UI.Image pipper = CcipPipper != null ? CcipPipper.GetValue(__instance) as UnityEngine.UI.Image : null;
                UnityEngine.UI.Image line = CcipLine != null ? CcipLine.GetValue(__instance) as UnityEngine.UI.Image : null;
                if (pipper != null && !pipper.enabled) pipper.enabled = true;
                if (line != null && !line.enabled) line.enabled = true;
                CcipAligned++;
            }
            catch (Exception ex)
            {
                if (ccipWarned) return;
                ccipWarned = true;
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow: the depth-charge CCIP solution could not be shown (stock pipper kept): " + ex);
            }
        }

        internal sealed class PilotRelease
        {
            internal NuclearOption.Networking.Player Pilot;
            internal bool Snake;
            internal string Model, Zh, En;
            internal int TrackId;
            internal GlobalPosition? Goal;
        }

        private static void Notice(PilotRelease request, string zh, string en)
        {
            if (request == null) Say(zh, en);
            else { request.Zh = zh; request.En = en; }
        }

        private static int ModelRemaining(Aircraft aircraft, string model,byte number)
        {
            int count = 0;
            foreach (var station in aircraft.weaponStations)
                if (station != null && station.Number==number && station.Weapons != null)
                    foreach (var store in station.Weapons)
                    {
                        var w = store as AirStoreWeapon;
                        if (w && w.Model == model) count += w.LiveCount();
                    }
            return count;
        }

        internal static bool ReleaseForPilot(Aircraft aircraft, NuclearOption.Networking.Player pilot, string model,
            int requestedTrackId, bool hasGoal, float goalX, float goalZ, byte number,out int remaining, out string zh, out string en,bool snake=false)
        {
            remaining = 0;
            zh = "投放不可用"; en = "Release unavailable";
            if (!aircraft || aircraft.disabled || !aircraft.IsServer || !pilot || aircraft.Player != pilot ||
                !pilot.HQ || aircraft.NetworkHQ != pilot.HQ || !AirStoreFittings.IsAirWeapon(model) || aircraft.weaponStations == null) return false;
            remaining = ModelRemaining(aircraft, model,number);
            if (aircraft.IsLanded()) { zh = "落地时不能投放"; en = "Not on the ground"; return false; }
            if (hasGoal && !Helm.HelmNetworkAudit.ValidWorldCoordinate(goalX, goalZ)) return false;
            var request = new PilotRelease { Snake=snake, Pilot = pilot, Model = model, TrackId = requestedTrackId, Zh = zh, En = en,
                Goal = hasGoal ? (GlobalPosition?)new GlobalPosition(goalX, 0f, goalZ) : null };
            foreach (var station in aircraft.weaponStations)
            {
                if (station == null || station.Number!=number || station.Weapons == null) continue;
                foreach (var store in station.Weapons)
                {
                    var w = store as AirStoreWeapon;
                    if (!w || w.Model != model || w.LiveCount() == 0) continue;
                    bool accepted = false;
                    try { accepted = Release(station, aircraft, request); }
                    catch (Exception ex) { UndertowPlugin.Log.LogError("Undertow remote release: " + ex); }
                    remaining = ModelRemaining(aircraft, model,number);
                    zh = request.Zh; en = request.En;
                    return accepted;
                }
            }
            zh = "挂点已空"; en = "No stores remaining";
            return false;
        }

        internal static void SyncRemoteRemaining(WeaponStation station,string model,int remaining)
        {
            // The first racks fire first on a tie, so distribute the remainder
            // starting at the last rack. Never truncate a four-bay count to a byte.
            int racks=0;
            foreach(var gun in station.Weapons){
                var rack=gun as AirStoreWeapon;
                if(rack && rack.Model==model && rack.stacked)racks++;
            }
            for(int j=station.Weapons.Count-1;j>=0;j--){
                var w=station.Weapons[j] as AirStoreWeapon;
                if(!w || w.Model!=model || !w.art)continue;
                int keep=w.stacked?(remaining+racks-1)/racks:Math.Min(remaining,w.FullCount());
                if(w.stacked)racks--;
                remaining-=keep;
                for(int k=0;k<w.art.childCount;k++)
                    w.art.GetChild(k).gameObject.SetActive(k<keep);
                w.Resync();
            }
        }

        internal static void ApplyRemoteReply(Aircraft aircraft, Helm.AirReleaseReply reply)
        {
            if (aircraft.weaponStations == null) return;
            foreach(var st in aircraft.weaponStations)
                if(st!=null && st.Number==reply.Station && st.Weapons!=null)
                    SyncRemoteRemaining(st,reply.Model,reply.Remaining);
            if (reply.Accepted)
            {
                foreach (var station in aircraft.weaponStations)
                {
                    var w = Of(station);
                    if (w && station.Number==reply.Station && w.Model == reply.Model) station.LastFiredTime = Time.timeSinceLevelLoad;
                }
            }
            Say(reply.Zh, reply.En);
        }

        /// <summary>
        /// Core 0.0.32, a depth charge on the Spacebar: it is let go as a free-falling bomb for the native CCIP / CCRP sight.
        /// Pass 3A-2: from the sight's own origin and velocity with the same drag (<see cref="PredictDepthChargeSplash"/>),
        /// so it meets the sea on the pipper at every height. The predicted splash must be over water; the locked sonar
        /// track (if any) only names the run.
        /// </summary>
        private static bool ReleaseDepthCharge(WeaponStation station, Aircraft aircraft, AirStoreWeapon weapon, string model, Track track, PilotRelease request)
        {
            Vector3 releaseGlobal, releaseVel;
            float dragK, ix, iz, fallTime;
            if (!PredictDepthChargeSplash(aircraft, model, out releaseGlobal, out releaseVel, out dragK, out ix, out iz, out fallTime,weapon.stacked))
            {
                Refusals++;
                Notice(request, "投弹落点无法解算", "No CCIP impact solution");
                return false;
            }
            bool impactOverWater = !Datum.origin || WaterColumn.DepthAt(ix, iz) > 2f;
            if (!impactOverWater)
            {
                Refusals++;
                Notice(request, "投弹落点不在水域", "CCIP impact point is not over water");
                return false;
            }
            Vector3 storeLocal, releaseForward;
            GameObject taken;
            if (!weapon.TryTake(aircraft, out storeLocal, out releaseForward, out taken))
            {
                Refusals++;
                return false;
            }
            // Pass 3B: the store leaves its own pylon / bay transform (storeLocal), so the released model never pops 1-3 m to
            // the centerline sight origin; the pylon offset is negligible against the 55-165 m inner pressure-wave radius, and
            // the CCIP pipper and the over-water check above keep the sight's own solution
            TorpedoRun run = null;
            try
            {
                run = request == null ? TorpedoRun.BeginBallisticAirDrop(aircraft, model, storeLocal, releaseForward, releaseVel, dragK,
                new GlobalPosition(ix, 0f, iz), track != null ? track.Id : 0, track != null ? track.Label : model, true,null,weapon.stacked) :
                    TorpedoRun.BeginBallisticAirDropForPilot(aircraft, model, storeLocal, releaseForward, releaseVel, dragK,
                        new GlobalPosition(ix, 0f, iz), track != null ? track.Id : 0, track != null ? track.Label : model, true, request.Pilot,null,weapon.stacked);
            }
            finally
            {
                if (run == null && taken) { taken.SetActive(true); weapon.Resync(); }
            }
            if (run == null)
            {
                Refusals++;
                Notice(request, model + " 投弹失败", model + " release failed");
                return false;
            }
            station.LastFiredTime = Time.timeSinceLevelLoad;
            Releases++;
            string t = fallTime.ToString("0.0");
            Notice(request, model + " 投弹 · 预计入水 " + t + " s · 剩余 " + weapon.LiveCount(),
                model + " away · splash in " + t + " s · left " + weapon.LiveCount());
            return true;
        }

        /// <summary>The native Fire with an airborne LT-324 / LT-324G / DCB-200 station selected on the wheel.</summary>
        internal static bool Release(WeaponStation station, Aircraft aircraft, PilotRelease request = null)
        {
            if (!aircraft || aircraft.disabled) return false;
            if(station==null || !station.WeaponInfo ||
                !CooldownReady(Time.timeSinceLevelLoad,station.LastFiredTime,station.WeaponInfo.fireInterval))return false;
            AirStoreWeapon weapon = null;
            for (int i = 0; station.Weapons != null && i < station.Weapons.Count; i++)
            {
                AirStoreWeapon w = station.Weapons[i] as AirStoreWeapon;
                if (!w || (request != null && w.Model != request.Model) || w.LiveCount()==0)continue;
                // Round robin across paired Mercator bays. Ties follow the
                // native station order, also used by remote reconciliation.
                if(!weapon || w.LiveCount()>weapon.LiveCount())weapon=w;
                if(!w.stacked)break;
            }
            if (!weapon) { Refusals++; Notice(request, "该挂点已无存弹", "Nothing left on this station"); return false; }
            string model = weapon.Model;
            NuclearOption.Networking.Player local;
            if (request == null && (!GameManager.GetLocalPlayer(out local) || !local || aircraft.Player != local)) return false;
            if (aircraft.IsLanded()) { Refusals++; Notice(request, "落地时不能投放", "Not on the ground"); return false; }
            if (DepthChargeShock.IsNuclearDepthBomb(model) &&
                !DepthChargeShock.CanReleaseNuclearDepthBomb(TacticalThresholdAllowsNuclearDepthBomb()))
            {
                Refusals++;
                Notice(request, "DCB-N15 需等待战术核阈值解锁", "DCB-N15 locked until tactical nuclear threshold");
                return false;
            }
            

            AcousticDriver d = AcousticDriver.Instance;
            AirKit kit = d != null ? d.KitOf(aircraft) : null;
            // Core 0.0.32: the sonar chart's lock, or else a sonar-held submarine locked with T on the 3D HUD (any aircraft)
            Track track = null;
            MapStorePoint pin = null;
            if (request == null)
            {
                track = LockedSonarTrack(aircraft, kit, d);
                pin = MapStorePoint.Active(aircraft, model);
                if (!aircraft.IsServer)
                {
                    var helm = Helm.HelmStation.Instance;
                    return helm && helm.Network.FleetSupported() && helm.Network.RequestAirRelease(aircraft, model,station.Number,
                        track == null ? 0 : track.Id, pin ? (GlobalPosition?)pin.Point : null);
                }
            }
            else if (request.TrackId > 0)
            {
                var picture = d ? d.PictureOf(aircraft.NetworkHQ) : null;
                if (kit != null && kit.Picture != null) track = kit.Picture.Find(request.TrackId);
                if (track == null && picture != null) track = picture.Find(request.TrackId);
                if (track == null && !request.Goal.HasValue && !AirStoreFittings.IsDepthCharge(model))
                { Notice(request, "航迹已丢失", "Requested track unavailable"); return false; }
            }
            if (AirStoreFittings.IsDepthCharge(model)) return ReleaseDepthCharge(station, aircraft, weapon, model, track, request);
            bool fireable = track != null && TrackDesignator.CanFireTrack(track);
            bool madFresh = kit != null && kit.Mad != null && kit.Mad.LastMark >= 0.0 && d.World != null &&
                            d.World.Now - kit.Mad.LastMark <= AI.TacticalAiLogic.AirMadFreshSec;
            TrackStoreCard card = TrackStoreCard.For(model);
            GlobalPosition here = aircraft.GlobalPosition();
            bool within = track != null && card != null && card.WithinDistance(TrackStoreCard.Distance(track.X - here.x, track.Z - here.z));
            GlobalPosition? point = request != null ? request.Goal : pin ? (GlobalPosition?)pin.Point : null;
            Vector3 flat = aircraft.transform.forward;
            flat.y = 0f;
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            flat.Normalize();
            float ahead = AirStoreFittings.BlindAheadMetres(model);
            GlobalPosition blind = new GlobalPosition(here.x + flat.x * ahead, 0f, here.z + flat.z * ahead);
            bool overWater = Datum.origin && WaterColumn.DepthAt(blind.x, blind.z) > 8f;
            string refusal;
            AirReleaseAim aim = AirStoreFittings.EvaluateAirRelease(model, track != null, fireable, madFresh, within, point.HasValue, overWater, out refusal);
            GlobalPosition goal;
            int trackId = 0;
            string label = model;
            switch (aim)
            {
                case AirReleaseAim.SonarTrack:
                    goal = new GlobalPosition((float)track.X, 0f, (float)track.Z);
                    trackId = track.Id;
                    label = track.Label;
                    break;
                case AirReleaseAim.MapPin:
                    goal = point.Value;
                    break;
                case AirReleaseAim.Blind:
                    goal = blind;
                    break;
                default:
                    Refusals++;
                    if (refusal == "OUT OF RANGE") Notice(request, "锁定航迹超出 " + model + " 射程", "Locked track beyond " + model + " reach");
                    else Notice(request, "无锁定航迹 / 落点，且前方不是水域", "No locked track or pin, and no water ahead");
                    return false;
            }
            if (!(request == null ? TorpedoRun.AirLaunchReady(aircraft, model, goal, true) :
                TorpedoRun.AirLaunchReadyForPilot(aircraft, model, goal, true, request.Pilot)))
            {
                Refusals++;
                Notice(request, model + " 无法投向该点（射程 / 弹体）", model + " cannot be released at that point (reach / body)");
                return false;
            }
            Vector3 releaseLocal, releaseForward;
            GameObject taken;
            if (!weapon.TryTake(aircraft, out releaseLocal, out releaseForward, out taken))
            {
                Refusals++;
                return false;
            }
            TorpedoRun run = null;
            try
            {
                run = request == null ? TorpedoRun.BeginAirLaunch(aircraft, model, releaseLocal, releaseForward, goal, trackId, label, true) :
                    TorpedoRun.BeginAirLaunchForPilot(aircraft, model, releaseLocal, releaseForward, goal, trackId, label, true, request.Pilot);
                if(run) run.AirSearchOrder(aim==AirReleaseAim.MapPin,request==null ? (bool?)null : request.Snake);
            }
            finally
            {
                if (run == null && taken) { taken.SetActive(true); weapon.Resync(); }
            }
            if (run == null)
            {
                Refusals++;
                Notice(request, model + " 投放失败", model + " release failed");
                return false;
            }
            station.LastFiredTime = Time.timeSinceLevelLoad;
            Releases++;
            string where = aim == AirReleaseAim.SonarTrack ? label : aim == AirReleaseAim.MapPin ? "PIN" : (ahead.ToString("0") + " m");
            Notice(request, model + " 投放 → " + (aim == AirReleaseAim.Blind ? "前方 " + where : where) + "  剩余 " + weapon.LiveCount(),
                model + " away → " + (aim == AirReleaseAim.Blind ? "ahead " + where : where) + "  left " + weapon.LiveCount());
            return true;
        }
    }
}
