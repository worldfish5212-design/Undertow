using System.Collections.Generic;
using HarmonyLib;
using Undertow.Acoustics;
using Undertow.Content;
using Undertow.Helm;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Display
{
    internal struct SnapshotContact
    {
        internal GlobalPosition Pos;
        internal bool Friendly, IsSub, Airfield;
        internal string Label;
    }

    public enum CommsMode { LiveComms, VlfSnapshot, RadioSilent }

    public static class SubmarineMapFog
    {
        public const float VlfSnapshotHoldSec = 45f;
        // The stock map retains exclusive control of activeSelf, including the pilot preference.
        private static readonly Dictionary<UnitMapIcon, CanvasGroup> hidden = new Dictionary<UnitMapIcon, CanvasGroup>();
        private static readonly List<UnitMapIcon> expired = new List<UnitMapIcon>();
        private static readonly HashSet<Unit> launched = new HashSet<Unit>();
        private static SubmarinePlatform boat;
        internal const int SnapshotLimit = 32;
        internal static bool Silent { get; private set; }

        public static CommsMode EvaluateCommsMode(bool surfaced, bool mastExposed, VlfLinkState state, float age)
        {
            if (Live(surfaced, mastExposed, state)) return CommsMode.LiveComms;
            return age >= 0f && age <= VlfSnapshotHoldSec ? CommsMode.VlfSnapshot : CommsMode.RadioSilent;
        }

        internal static bool MastLink(bool local, byte exposure)
        {
            // Stock radar and optical detector bits, plus the communications mast.
            return local || (exposure & 7) != 0;
        }

        private static bool Live(bool surfaced, bool mastExposed, VlfLinkState state)
        {
            return surfaced || mastExposed || ShoreFacilityLogic.VlfReceivesDownlink(state);
        }

        private static bool MastExposed(SubmarinePlatform p)
        {
            bool local = p.Masts != null && (p.Masts.Exposed(MastKind.Comms, p.Depth) ||
                p.Masts.Exposed(MastKind.Radar, p.Depth) || p.Masts.Exposed(MastKind.Periscope, p.Depth));
            return MastLink(local, p.Exposure);
        }

        public static bool AllowsLiveFactionIntel(SubmarinePlatform boat)
        {
            if (ReferenceEquals(boat, null)) return false;
            if (boat.RemoteCommsContext || (!ReferenceEquals(boat.Ship, null) && !boat.Ship.IsServer))
                return boat.HasAuthoritativeRemoteComms &&
                    Live(boat.RemoteSurfaced, MastLink(false, boat.RemoteExposure), boat.RemoteVlfState);
            return Live(boat.Surfaced, MastExposed(boat), boat.VlfState);
        }

        public static bool AllowsLiveUnitResolution(bool allowsLiveFactionIntel, bool contactCurrentlyObservedByHq)
        {
            return allowsLiveFactionIntel && contactCurrentlyObservedByHq;
        }

        public static bool ShouldReceiveFactionDatum(bool isSubmarineCarrier, bool allowsLiveFactionIntel)
        {
            return !isSubmarineCarrier || allowsLiveFactionIntel;
        }

        public static bool AuthorizeNativeSelectionEntry(bool allowsLiveFactionIntel, bool hasTrackingInfo,
            bool currentlyObserved, GlobalPosition livePos, GlobalPosition lastKnownPos,
            out GlobalPosition chosenPos, out bool keepLiveUnit)
        {
            chosenPos = default(GlobalPosition);
            keepLiveUnit = false;
            if (!allowsLiveFactionIntel || !hasTrackingInfo) return false;
            if (AllowsLiveUnitResolution(true, currentlyObserved))
            {
                if (!HelmNetworkAudit.ValidWorldCoordinate(livePos.x, livePos.z)) return false;
                chosenPos = livePos;
                keepLiveUnit = true;
                return true;
            }
            if (!HelmNetworkAudit.ValidWorldCoordinate(lastKnownPos.x, lastKnownPos.z)) return false;
            chosenPos = lastKnownPos;
            keepLiveUnit = false;
            return true;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool CurrentlyObserved(Ship ship, Unit target)
        {
            if (!ship || !target || target.disabled) return false;
            FactionHQ hq = ship.NetworkHQ;
            TrackingInfo observed;
            Unit current;
            return hq && hq.trackingDatabase != null && target.NetworkHQ != hq &&
                hq.trackingDatabase.TryGetValue(target.persistentID, out observed) && observed != null &&
                observed.Observed() && observed.TryGetUnit(out current) && current == target;
        }

        internal static bool CanFollowContact(SubmarinePlatform platform, Unit target)
        {
            bool live = AllowsLiveFactionIntel(platform);
            return AllowsLiveUnitResolution(live, live && !ReferenceEquals(platform.Ship, null) &&
                !ReferenceEquals(target, null) && CurrentlyObserved(platform.Ship, target));
        }

        internal static bool TryAuthorizedAimForUnit(SubmarinePlatform platform, Unit target, out MirvAimEntry entry)
        {
            entry = null;
            if (!AllowsLiveFactionIntel(platform) || ReferenceEquals(platform.Ship, null) || ReferenceEquals(target, null))
                return false;
            return TryAuthorizedAimLive(platform, target, out entry);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool TryAuthorizedAimLive(SubmarinePlatform platform, Unit target, out MirvAimEntry entry)
        {
            entry = null;
            if (!platform.Ship || !target || target.disabled) return false;
            FactionHQ hq = platform.Ship.NetworkHQ;
            TrackingInfo info = null;
            bool hasInfo = hq && hq.trackingDatabase != null && target.NetworkHQ != hq &&
                hq.trackingDatabase.TryGetValue(target.persistentID, out info) && info != null;
            Unit current;
            bool observed = hasInfo && info.Observed() && info.TryGetUnit(out current) && current == target;
            GlobalPosition livePos = observed ? target.GlobalPosition() : default(GlobalPosition);
            GlobalPosition lastKnown = hasInfo ? info.lastKnownPosition : default(GlobalPosition);
            GlobalPosition chosen;
            bool keepLive;
            if (!AuthorizeNativeSelectionEntry(true, hasInfo, observed, livePos, lastKnown, out chosen, out keepLive))
                return false;
            string name = target.definition ? target.definition.unitName : target.unitName;
            entry = new MirvAimEntry { Point = chosen, TargetUnit = keepLive ? target : null, TrackId = 0, Label = name };
            return true;
        }

        // Fail closed unless synchronized network timestamps establish the true transit-inclusive age.
        public static float EvaluateRemoteSnapshotAgeSec(bool hasSyncedClock, double currentSyncTimeSec,
            double receivedSyncTimeSec, float transmittedAgeSec, float elapsedSinceReceiveSec, float oneWayLatencySec)
        {
            if (!hasSyncedClock || double.IsNaN(currentSyncTimeSec) || double.IsNaN(receivedSyncTimeSec) ||
                double.IsInfinity(currentSyncTimeSec) || double.IsInfinity(receivedSyncTimeSec) ||
                currentSyncTimeSec < receivedSyncTimeSec)
                return float.PositiveInfinity;
            return (float)(currentSyncTimeSec - receivedSyncTimeSec);
        }

        internal static float SnapshotClock(SubmarinePlatform platform)
        {
            return platform && platform.RemoteCommsContext ? Time.unscaledTime : Time.time;
        }

        public static bool HasFreshVlfSnapshot(SubmarinePlatform boat, float now)
        {
            if (ReferenceEquals(boat, null) || boat.VlfSequence == 0 || AllowsLiveFactionIntel(boat)) return false;
            float age = now - boat.LastVlfReceiveTime;
            return age >= 0f && age <= VlfSnapshotHoldSec;
        }

        // Preserve the public signature. Snapshot age affects only the separate frozen layer.
        public static bool ShouldShowStockUnitIconOnHelmMap(bool atHelm, bool isOwnBoat, bool isOwnOrdnance,
            bool boatSurfaced, bool mastExposed, bool vlfLinkActive, float secSinceVlfSync)
        {
            return ShouldShowStockUnitIconOnHelmMap(atHelm, isOwnBoat, isOwnOrdnance,
                boatSurfaced || mastExposed || vlfLinkActive);
        }

        private static bool ShouldShowStockUnitIconOnHelmMap(bool atHelm, bool isOwnBoat, bool isOwnOrdnance, bool live)
        {
            return !atHelm || isOwnBoat || isOwnOrdnance || live;
        }

        // Capture value data only, on the server, even when no captain is currently seated.
        internal static SnapshotContact[] Capture(Ship own)
        {
            var contacts = new List<SnapshotContact>(SnapshotLimit);
            FactionHQ hq = own.NetworkHQ;
            if (!hq) return contacts.ToArray();
            if (hq.trackingDatabase != null)
                foreach (TrackingInfo info in hq.trackingDatabase.Values)
                {
                    Unit u;
                    if (contacts.Count == SnapshotLimit) break;
                    if (info == null || !info.Observed() || !info.TryGetUnit(out u) || !u || u.disabled ||
                        !u.NetworkHQ || u.NetworkHQ == hq || u is PilotDismounted) continue;
                    AddContact(contacts, u, info.lastKnownPosition, false);
                }
            if (hq.factionUnits != null)
                foreach (PersistentID id in hq.factionUnits)
                {
                    Unit u;
                    if (contacts.Count == SnapshotLimit) break;
                    if (!id.TryGetUnit(out u) || !u || u.disabled || u == own || u.NetworkHQ != hq ||
                        u is PilotDismounted || u is Missile || u is Building) continue;
                    AddContact(contacts, u, u.GlobalPosition(), true);
                }
            return contacts.ToArray();
        }

        private static void AddContact(List<SnapshotContact> contacts, Unit u, GlobalPosition pos, bool friendly)
        {
            if (!HelmNetworkAudit.ValidWorldCoordinate(pos.x, pos.z)) return;
            string label = u.unitName ?? "";
            contacts.Add(new SnapshotContact { Pos = pos, Friendly = friendly, Airfield = !friendly && Boss.K99BBossAI.Airfield(u), IsSub = u is Ship && u.GetComponent<SubmarinePlatform>(),
                Label = label.Length > 16 ? label.Substring(0, 16) : label });
        }

        public static bool ShouldAllowCameraFollowSwitch(bool atHelm, bool targetIsOwnBoat)
        {
            return !atHelm || targetIsOwnBoat;
        }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(UnitMapIcon), "ClickIcon"),
                prefix: new HarmonyMethod(typeof(SubmarineMapFog), "ClickIcon"));
            harmony.Patch(AccessTools.Method(typeof(CameraStateManager), "SetFollowingUnit", new[] { typeof(Unit) }),
                prefix: new HarmonyMethod(typeof(SubmarineMapFog), "Follow"));
        }

        private static bool Follow(Unit __0)
        {
            return ShouldAllowCameraFollowSwitch(HelmStation.AtHelm,
                __0 && HelmStation.AtHelm && __0 == HelmStation.Instance.Boat.Ship);
        }

        private static bool ClickIcon(UnitMapIcon __instance)
        {
            if (!HelmStation.AtHelm) return true;
            // The stock left-click handler minimizes the map before calling SetFollowingUnit.
            // Give a live wire to the existing steering UI without entering that branch.
            Unit unit = __instance.unit;
            if (unit)
            {
                foreach (OrdnanceEntry e in OrdnanceTracker.Live)
                    if (e.BackingUnit == unit && WireGuideHud.TrySelectPickedForHelm(e)) return false;
                WireGuideHud.TrySelectPickedUnitForHelm(unit);
            }
            return false;
        }

        internal static bool OwnOrdnance(OrdnanceEntry entry)
        {
            return boat && OwnOrdnance(entry, boat.Ship);
        }

        internal static bool OwnOrdnance(OrdnanceEntry entry, Ship ship)
        {
            return ship && ((entry.Run && entry.Run.OwnerShip == ship) ||
                (entry.Countermeasure && entry.Countermeasure.Launcher == ship));
        }

        public static bool ShouldShowSonarPageBuoy(bool allowsLive, bool friendly, bool factionVisible, bool heardByBoat)
        {
            return allowsLive ? factionVisible : !friendly && heardByBoat;
        }

        public static bool ShouldShowSonarPageOrdnance(bool allowsLive, bool friendly, bool factionVisible,
            bool launchedByBoat, bool heardByBoat)
        {
            return allowsLive ? factionVisible : launchedByBoat || (!friendly && heardByBoat);
        }

        internal static bool ShouldShowDecoyLauncher(bool allowsLive, bool friendly)
        {
            return allowsLive && friendly;
        }

        internal static bool Keep(Unit unit, bool silent)
        {
            if (!unit) return false;
            if (ShouldShowStockUnitIconOnHelmMap(true, unit == boat.Ship, launched.Contains(unit), !silent)) return true;
            if (WireGuideHud.RemoteWireForUnit(unit) != 0) return true;
            Missile missile = unit as Missile;
            if (missile)
            {
                if (boat.Ship.persistentID.IsValid && missile.ownerID == boat.Ship.persistentID) return true;
                TorpedoEntity body = missile.GetComponent<TorpedoEntity>();
                return body && body.Run && body.Run.OwnerShip == boat.Ship;
            }
            return unit is Building && unit.NetworkHQ == boat.Ship.NetworkHQ && unit.GetComponent<ShoreFacility>();
        }

        internal static bool IsSilentAtHelm()
        {
            return HelmStation.AtHelm && !AllowsLiveFactionIntel(HelmStation.Instance.Boat);
        }

        internal static bool HiddenTooltipTarget(Unit target)
        {
            if (!IsSilentAtHelm()) return false;
            SubmarinePlatform active = HelmStation.Instance.Boat;
            return !boat || !boat.Ship || boat != active || !Keep(target, true);
        }

        internal static void Tick()
        {
            if (!HelmStation.AtHelm) { Reset(); return; }
            SubmarinePlatform current = HelmStation.Instance.Boat;
            if (boat != current) { Reset(); boat = current; }
            bool wasSilent = Silent;
            Silent = !AllowsLiveFactionIntel(boat);
            if (Silent && !wasSilent) MapTooltipBridge.ClearActiveTooltipLine();
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (!Silent || !boat.Ship || !map || map.mapIcons == null) { Restore(); return; }

            launched.Clear();
            foreach (OrdnanceEntry e in OrdnanceTracker.Live)
                if (e.BackingUnit && OwnOrdnance(e)) launched.Add(e.BackingUnit);
            // Both canvases use this same list. Leave AirbaseMapIcon and stock-hidden
            // objects alone. The stock map still updates and removes its own entries.
            foreach (MapIcon item in map.mapIcons)
            {
                UnitMapIcon icon = item as UnitMapIcon;
                if (!icon) continue;
                CanvasGroup mask;
                if (Keep(icon.unit, Silent))
                {
                    if (hidden.TryGetValue(icon, out mask)) { Release(mask); hidden.Remove(icon); }
                }
                else if (!hidden.ContainsKey(icon))
                {
                    mask = icon.gameObject.AddComponent<CanvasGroup>();
                    mask.alpha = 0f;
                    mask.blocksRaycasts = mask.interactable = false;
                    hidden.Add(icon, mask);
                }
            }
            foreach (var pair in hidden) if (!pair.Key || !pair.Value) expired.Add(pair.Key);
            foreach (var icon in expired) { Release(hidden[icon]); hidden.Remove(icon); }
            expired.Clear();
        }

        private static void Release(CanvasGroup mask)
        {
            if (!mask) return;
            mask.enabled = false;
            Object.Destroy(mask);
        }

        private static void Restore()
        {
            foreach (var mask in hidden.Values) Release(mask);
            hidden.Clear();
            launched.Clear();
        }

        internal static void Reset()
        {
            Restore();
            boat = null;
            Silent = false;
        }

        internal static string Status(bool zh)
        {
            float now = SnapshotClock(boat);
            if (HasFreshVlfSnapshot(boat, now))
                return "VLF SNAPSHOT (-" + (now - boat.LastVlfReceiveTime).ToString("0") + "s)";
            if (!Silent) return boat && ShoreFacilityLogic.VlfReceivesDownlink(boat.VlfState)
                ? (zh ? "VLF 甚低频同步在线" : "VLF downlink online")
                : (zh ? "水面/潜望镜通讯在线" : "Surface / mast comms online");
            return zh ? "深潜静默 · 仅本艇声呐" : "Radio silence · own sonar only";
        }
    }
}
