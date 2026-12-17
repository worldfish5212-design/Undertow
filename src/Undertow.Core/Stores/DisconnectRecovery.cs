using System;
using System.Collections.Generic;
using Undertow.Platform;
using Undertow.Content;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Undertow.Stores
{
    public enum RecoveryState : byte { None, Manned, AiEscortPatrol, ReturnedToDock, Destroyed }

    public sealed class DisconnectRecord
    {
        public string Owner, Vessel;
        public RecoveryState State;
        public double DisconnectedAt, LastChangedAt;
        public bool IsPrivate;
    }

    public sealed class DisconnectTracker
    {
        private readonly Dictionary<string, DisconnectRecord> records = new Dictionary<string, DisconnectRecord>();
        internal IEnumerable<DisconnectRecord> Records { get { return records.Values; } }

        public DisconnectRecord GetByVessel(string vessel)
        {
            DisconnectRecord record;
            return vessel != null && records.TryGetValue(vessel, out record) ? record : null;
        }

        public DisconnectRecord GetByOwner(string owner)
        {
            DisconnectRecord latest = null;
            foreach (var record in records.Values)
                if (record.Owner == owner && (latest == null || record.LastChangedAt >= latest.LastChangedAt)) latest = record;
            return latest;
        }

        private readonly Dictionary<string, HashSet<string>> destroyedVessels = new Dictionary<string, HashSet<string>>();
        private readonly Dictionary<string, string> pendingLossPurges = new Dictionary<string, string>();
        internal IEnumerable<KeyValuePair<string, string>> PendingLossPurges
        {
            get { return new List<KeyValuePair<string, string>>(pendingLossPurges); }
        }

        public void Clear()
        {
            // Patrols belong to the scene. Confirmed losses and their ledger retries follow the vessel GUID.
            records.Clear();
        }

        internal void RecordDestroyed(string owner, string vessel, double now)
        {
            var rec = GetByVessel(vessel) ?? OnManned(owner, vessel, true, now);
            rec.Owner = owner;
            rec.IsPrivate = true;
            rec.State = RecoveryState.Destroyed;
            rec.LastChangedAt = now;
            HashSet<string> losses;
            if (!destroyedVessels.TryGetValue(owner, out losses))
                destroyedVessels.Add(owner, losses = new HashSet<string>());
            losses.Add(vessel);
            pendingLossPurges[owner] = vessel;
        }

        internal void SettlePendingLoss(string owner, string vessel, FleetRecord current,
            Func<string, FleetRecord, FleetRecord, bool> change)
        {
            // A late teardown can arrive after the same owner has lost another vessel.
            // Keep retrying the loss which actually occupies the ledger.
            if (current != null && current.Vessel != vessel && IsDestroyed(owner, current.Vessel))
            {
                pendingLossPurges[owner] = current.Vessel;
                return;
            }
            if (current == null || current.Vessel != vessel || change(owner, current, null))
                pendingLossPurges.Remove(owner);
        }

        public DisconnectRecord OnManned(string owner, string vessel, bool isPrivate, double now)
        {
            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(vessel)) return null;
            var record = GetByVessel(vessel) ?? new DisconnectRecord { Vessel = vessel };
            record.Owner = owner;
            record.IsPrivate = isPrivate;
            record.State = RecoveryState.Manned;
            record.LastChangedAt = now;
            records[vessel] = record;
            return record;
        }

        public DisconnectRecord OnDisconnected(string owner, string vessel, bool isPrivate, double now)
        {
            var record = GetByVessel(vessel);
            if (record != null && record.Owner == owner && record.State == RecoveryState.AiEscortPatrol) return record;
            record = OnManned(owner, vessel, isPrivate, now);
            if (record == null) return null;
            record.State = RecoveryState.AiEscortPatrol;
            record.DisconnectedAt = now;
            return record;
        }

        public RecoveryState StepRecord(DisconnectRecord rec, double now, float returnDelaySec, bool hullAlive,
            float floodFraction, bool hostileWithinSafeRange)
        {
            var previous = rec.State;
            if (!hullAlive) rec.State = RecoveryState.Destroyed;
            else if (rec.State == RecoveryState.AiEscortPatrol && rec.IsPrivate && returnDelaySec > 0f &&
                now - rec.DisconnectedAt >= returnDelaySec && floodFraction < DisconnectRecovery.MaxSafeReturnFloodFraction &&
                !hostileWithinSafeRange) rec.State = RecoveryState.ReturnedToDock;
            if (previous != rec.State) rec.LastChangedAt = now;
            return rec.State;
        }

        internal bool IsDestroyed(string owner, string vessel)
        {
            HashSet<string> losses;
            if (owner != null && destroyedVessels.TryGetValue(owner, out losses) && losses.Contains(vessel)) return true;
            var rec = GetByVessel(vessel);
            return rec != null && rec.Owner == owner && rec.State == RecoveryState.Destroyed;
        }

        internal void OnParked(string owner, string vessel, double now)
        {
            var rec = OnManned(owner, vessel, true, now);
            if (rec != null) rec.State = RecoveryState.ReturnedToDock;
        }

        public RecoveryState OnReboarded(string owner, double now)
        {
            var record = GetByOwner(owner);
            if (record == null) return RecoveryState.None;
            if (record.State == RecoveryState.AiEscortPatrol || record.State == RecoveryState.ReturnedToDock)
            {
                record.State = RecoveryState.Manned;
                record.LastChangedAt = now;
            }
            return record.State;
        }
    }

    public static class DisconnectRecovery
    {
        public const float DefaultReturnToDockSeconds = 300f, SafeReturnEnemyRangeM = 8000f, MaxSafeReturnFloodFraction = .15f;
        public static float ReturnToDockSeconds = DefaultReturnToDockSeconds;
        private static readonly DisconnectTracker tracker = new DisconnectTracker();
        private static object mission;
        private static int scene;
        private static double nextTick;

        private static void CheckSession()
        {
            int handle = SceneManager.GetActiveScene().handle;
            var current = MissionManager.CurrentMission;
            if (handle == scene && ReferenceEquals(current, mission)) return;
            tracker.Clear();
            scene = handle;
            mission = current;
            nextTick = 0;
        }

        public static void NotifyManned(SubmarinePlatform boat, string ownerKey)
        {
            if (!boat || !boat.Ship || !boat.Ship.IsServer) return;
            CheckSession();
            var vessel = boat.GetComponent<FleetVessel>();
            if (vessel)
            {
                vessel.AiEscortActive = false;
                ownerKey = vessel.OwnerKey;
            }
            if (!tracker.IsDestroyed(ownerKey, boat.Ship.NetworkUniqueName))
                tracker.OnManned(ownerKey, boat.Ship.NetworkUniqueName, vessel != null, Time.unscaledTime);
        }

        public static void NotifyDisconnected(SubmarinePlatform boat, string ownerKey)
        {
            if (!boat || !boat.Ship || !boat.Ship.IsServer) return;
            CheckSession();
            var vessel = boat.GetComponent<FleetVessel>();
            if (vessel) ownerKey = vessel.OwnerKey;
            if (tracker.IsDestroyed(ownerKey, boat.Ship.NetworkUniqueName)) return;
            var record = tracker.OnDisconnected(ownerKey, boat.Ship.NetworkUniqueName, vessel != null, Time.unscaledTime);
            if (record == null) return;
            if (vessel) vessel.AiEscortActive = true;
            UndertowPlugin.Log.LogInfo("Undertow recovery: " + record.Vessel + " taken over by defensive AI patrol");
        }

        public static bool IsAiEscortPatrol(SubmarinePlatform boat)
        {
            if (!boat || !boat.Ship) return false;
            CheckSession();
            var record = tracker.GetByVessel(boat.Ship.NetworkUniqueName);
            return record != null && record.State == RecoveryState.AiEscortPatrol;
        }

        public static bool AllowsAiTakeover(SubmarinePlatform boat) { return IsAiEscortPatrol(boat); }

        public static RecoveryState StateForOwner(string ownerKey, out SubmarinePlatform liveBoat)
        {
            CheckSession();
            FleetRecord owned;
            var record = FleetRegistry.TryGet(ownerKey, out owned) ? tracker.GetByVessel(owned.Vessel) : tracker.GetByOwner(ownerKey);
            liveBoat = record != null && record.State != RecoveryState.ReturnedToDock ? FleetBerths.FindShip(record.Vessel) : null;
            if (liveBoat && liveBoat.Ship.disabled) liveBoat = null;
            return record == null ? RecoveryState.None : record.State;
        }

        public static bool WithinSafeRange(double dx, double dy, double dz)
        {
            return dx*dx + dy*dy + dz*dz <= (double)SafeReturnEnemyRangeM * SafeReturnEnemyRangeM;
        }

        internal static bool ShouldTriggerDisconnectRecovery(bool voluntaryLeave, bool boatAlive, bool captainInAircraft)
        {
            return !voluntaryLeave && boatAlive && !captainInAircraft;
        }

        internal static bool CanAutoReturnToHarbor(bool hullAlive, bool hasUsableFriendlyHarbor, float floodFraction, bool hostileWithinSafeRange)
        {
            return hullAlive && hasUsableFriendlyHarbor && floodFraction < MaxSafeReturnFloodFraction && !hostileWithinSafeRange;
        }

        internal static bool IsVesselDestroyed(string owner, string vessel)
        {
            CheckSession();
            return tracker.IsDestroyed(owner, vessel);
        }

        internal static void NotifyParked(string owner, string vessel)
        {
            CheckSession();
            tracker.OnParked(owner, vessel, Time.unscaledTime);
        }

        private static GreycapeBase ReturnPort(SubmarinePlatform boat, FleetRecord record, out int slot)
        {
            GreycapeBase nearest = null;
            float distance = float.PositiveInfinity;
            slot = -1;
            foreach (var port in UnityEngine.Object.FindObjectsByType<GreycapeBase>(UnityEngine.FindObjectsSortMode.InstanceID))
            {
                if (!port.Operational || !port.Native || string.IsNullOrEmpty(port.Native.NetworkUniqueName) || !boat.Ship.NetworkHQ || port.Native.NetworkHQ != boat.Ship.NetworkHQ) continue;
                bool home = port.Native.NetworkUniqueName == record.Harbor;
                float gap = (port.transform.position - boat.transform.position).sqrMagnitude;
                if (!home && gap >= distance) continue;
                int available = FleetBerths.Free(port, boat.Spec, home ? record.Slot : 0);
                if (available < 0) continue;
                slot = available;
                if (home) return port;
                nearest = port;
                distance = gap;
            }
            return nearest;
        }

        public static void MarkDestroyed(string owner, string vessel)
        {
            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(vessel)) return;
            CheckSession();
            tracker.RecordDestroyed(owner, vessel, Time.unscaledTime);
            TryPurgeLostRecord(owner, vessel);
        }

        internal static bool MatchesLostVessel(DisconnectRecord rec, FleetRecord current)
        {
            return rec.IsPrivate && current != null && current.Owner == rec.Owner && current.Vessel == rec.Vessel;
        }

        private static void TryPurgeLostRecord(string owner, string vessel)
        {
            try
            {
                FleetRecord current;
                FleetRegistry.TryGet(owner, out current);
                tracker.SettlePendingLoss(owner, vessel, current, FleetRegistry.TryChange);
            }
            catch (Exception ex) { FleetDock.Problem(ex); }
        }

        public static void TickServer(double now)
        {
            CheckSession();
            if (now < nextTick) return;
            nextTick = now + 1;
            foreach (var loss in tracker.PendingLossPurges) TryPurgeLostRecord(loss.Key, loss.Value);
            var units = UnitRegistry.allUnits;
            foreach (var rec in tracker.Records)
            {
                bool manned = rec.State == RecoveryState.Manned && rec.IsPrivate;
                if (!manned && rec.State != RecoveryState.AiEscortPatrol) continue;
                var boat = FleetBerths.FindShip(rec.Vessel);
                bool alive = boat && boat.Ship && !boat.Ship.disabled && !boat.Ship.Networkdisabled && boat.Ship.NetworkunitState != Unit.UnitState.Destroyed;
                if (manned)
                {
                    if (boat && boat.Ship && !alive) MarkDestroyed(rec.Owner, rec.Vessel);
                    continue;
                }
                float flood = alive && boat.Flooding != null ? boat.Flooding.TotalFloodFraction : 0f;
                bool hostile = false;
                GreycapeBase port = null;
                int slot = -1;
                FleetRecord current;
                if (alive && rec.IsPrivate && ReturnToDockSeconds > 0 && now - rec.DisconnectedAt >= ReturnToDockSeconds)
                {
                    if (units == null) continue;
                    foreach (Unit unit in units)
                    {
                        if (!unit || unit.disabled || !unit.NetworkHQ || unit.NetworkHQ == boat.Ship.NetworkHQ) continue;
                        Vector3 delta = unit.transform.position - boat.transform.position;
                        if (WithinSafeRange(delta.x, delta.y, delta.z))
                        { hostile = true; break; }
                    }
                    if (!hostile && flood < MaxSafeReturnFloodFraction && FleetRegistry.TryGet(rec.Owner, out current) && MatchesLostVessel(rec, current))
                        port = ReturnPort(boat, current, out slot);
                    if (!CanAutoReturnToHarbor(alive, port, flood, hostile)) continue;
                }
                double changed = rec.LastChangedAt;
                var state = tracker.StepRecord(rec, now, ReturnToDockSeconds, alive, flood, hostile);
                if (state == RecoveryState.Destroyed && rec.IsPrivate) MarkDestroyed(rec.Owner, rec.Vessel);
                if (state != RecoveryState.ReturnedToDock) continue;
                bool returned = false;
                try
                {
                    var vessel = boat.GetComponent<FleetVessel>();
                    returned = vessel && vessel.ReturnToDock(port, slot);
                    if (returned) UndertowPlugin.Log.LogInfo("Undertow recovery: " + rec.Vessel + " returned safely to dock");
                }
                catch (Exception ex) { FleetDock.Problem(ex); }
                finally { if (!returned) { rec.State = RecoveryState.AiEscortPatrol; rec.LastChangedAt = changed; } }
            }
        }
    }
}
