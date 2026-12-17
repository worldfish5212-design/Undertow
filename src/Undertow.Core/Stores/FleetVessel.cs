using System;
using NuclearOption.Networking;
using Undertow.Helm;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    // This component is attached only to the player's individually registered ship.
    public sealed class FleetVessel : MonoBehaviour
    {
        internal SubmarinePlatform Boat { get; private set; }
        public bool AiEscortActive { get; internal set; }
        internal string OwnerKey { get { return record != null ? record.Owner : preparedOwner; } }
        private Ship native;
        private BoatStores cargo;
        private PowerPlant power;
        private FleetRecord record;
        private string preparedOwner;
        private bool retiring, lost, commissioning, invalidated;
        private float nextCargoSave, nextEnergySave, retryAt;

        internal void Prepare(SubmarinePlatform boat, FleetRecord snapshot,bool purchasing=false)
        {
            commissioning=purchasing;
            record=purchasing ? null : snapshot;
            preparedOwner = snapshot.Owner;
            Boat = boat; native = boat.Ship; cargo = boat.Stores; power = boat.Power;
            if (boat.PayloadBay != null && snapshot.StrategicLoadedMask >= 0)
                boat.PayloadBay.RestoreStrategicState(snapshot.StrategicLoadedMask, snapshot.StrategicReserve);
            power.Battery = Mathf.Clamp01(snapshot.Battery);
            if (snapshot.AipMinutes >= 0f) power.AipMinutes = Mathf.Clamp(snapshot.AipMinutes, 0f, boat.Spec.AipMinutes);
        }

        internal void Track(FleetRecord snapshot)
        {
            commissioning=false;
            record = snapshot;
            nextEnergySave = Time.unscaledTime + 30f;
        }

        internal bool Allows(Player player)
        {
            return player && AllowsOwner(FleetRegistry.OwnerKey(player),FleetRegistry.Registered);
        }

        internal bool AllowsOwner(string owner,Func<FleetRecord,bool> registered)
        {
            return !retiring && !lost && !invalidated && preparedOwner!=null && owner==preparedOwner &&
                (record==null ? commissioning : registered(record));
        }

        internal bool Owns(FleetRecord expected)
        {
            return !retiring && !lost && record != null && expected != null &&
                expected.Owner == record.Owner && expected.Vessel == record.Vessel && expected.Revision == record.Revision;
        }

        internal FleetRecord Capture(FleetRecord source)
        {
            var next = source.Copy();
            if (Boat && Boat.PayloadBay != null)
                Boat.PayloadBay.CaptureStrategicState(out next.StrategicLoadedMask, out next.StrategicReserve);
            next.Stores = cargo.CaptureFleetCounts();
            next.Battery = power.Battery;
            next.AipMinutes = power.AipMinutes;
            return next;
        }

        private void LateUpdate()
        {
            if (retiring) return;
            if (invalidated) { if (native && native.IsServer) Retire(); return; }
            if (record == null) return;
            // Unit.OnDestroy also sets Networkdisabled/Destroyed during an ordinary scene unload.
            // Only a native ship observed disabled in a live mission frame is a confirmed loss.
            ObserveLoss();
            if (Time.unscaledTime < retryAt) return;
            if (lost || Time.unscaledTime >= nextCargoSave)
            {
                nextCargoSave = Time.unscaledTime + 1f;
                Save(lost || Time.unscaledTime >= nextEnergySave);
                if (invalidated && native && native.IsServer) Retire();
            }
        }

        internal void Save(bool includeEnergy,Func<FleetRecord,bool> registered=null)
        {
            if (record == null || retiring) return;
            if (!(registered ?? FleetRegistry.Registered)(record)) { Invalidate(); return; }
            SaveCurrent(includeEnergy);
        }

        private void SaveCurrent(bool includeEnergy)
        {
            int mask = record.StrategicLoadedMask, reserve = record.StrategicReserve;
            if (!lost && Boat && Boat.PayloadBay != null) Boat.PayloadBay.CaptureStrategicState(out mask, out reserve);
            bool change = mask != record.StrategicLoadedMask || reserve != record.StrategicReserve || lost || !cargo.HasFleetCounts(record.Stores) ||
                (includeEnergy && (power.Battery != record.Battery || power.AipMinutes != record.AipMinutes));
            if (includeEnergy) nextEnergySave = Time.unscaledTime + 30f;
            if (!change) return;
            try
            {
                var next = lost ? null : Capture(record);
                if (FleetRegistry.TryChange(record.Owner, record, next)) record = next;
                else
                {
                    // A newer deployment or sale superseded this ship. A late teardown may not revive it.
                    Invalidate();
                }
            }
            catch (Exception ex) { FleetDock.Problem(ex); retryAt = Time.unscaledTime + 2f; }
        }

        private void Invalidate()
        {
            invalidated=true;
            commissioning=false;
            record=null;
            // MayBoard denies both local and network requests immediately, including during teardown.
        }

        private void OnApplicationQuit() { Save(true); }

        private bool ConfirmedLoss()
        {
            return !retiring && native && gameObject.scene.isLoaded &&
                (GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Multiplayer) &&
                (native.disabled || native.Networkdisabled || native.NetworkunitState == Unit.UnitState.Destroyed);
        }

        private void ObserveLoss()
        {
            if (lost || !ConfirmedLoss()) return;
            lost = true;
            DisconnectRecovery.MarkDestroyed(OwnerKey, record != null ? record.Vessel : (native ? native.NetworkUniqueName : null));
        }

        private void OnDestroy()
        {
            ObserveLoss();
            Save(true);
        }

        internal bool ReturnToDock(Undertow.Content.GreycapeBase port, int slot)
        {
            if (retiring || lost || record == null || !FleetRegistry.Registered(record)) return false;
            if (!port || !port.Operational || !native.NetworkHQ || port.Native.NetworkHQ != native.NetworkHQ || slot < 0) return false;
            var snapshot = Capture(record);
            snapshot.Harbor = port.Native.NetworkUniqueName;
            snapshot.Slot = slot;
            snapshot.LastMission = FleetBerths.MissionKey();
            if (!FleetRegistry.TryChange(record.Owner, record, snapshot)) return false;
            record = snapshot;
            Retire();
            return true;
        }

        internal void Retire()
        {
            if (retiring) return;
            retiring = true;
            commissioning=false;
            var helm = HelmStation.Instance;
            try { if (helm && helm.Boat == Boat) helm.Leave(true); }
            finally { Remove(native); }
        }

        internal static void Remove(Ship ship)
        {
            if (!ship) return;
            var manager = ship.ServerObjectManager;
            if (manager) manager.Destroy(ship.gameObject);
            else UnityEngine.Object.Destroy(ship.gameObject);
        }

        internal static bool IsPrivate(string name)
        {
            return name!=null && name.StartsWith("UT_PRIVATE_",StringComparison.Ordinal);
        }

        // Native saved missions can already contain the owned ship. Bind the same paid manifest on reload.
        internal static bool RestoreSaved(SubmarinePlatform boat)
        {
            var ship = boat.Ship;
            string name=ship.NetworkUniqueName;
            if (!IsPrivate(name)) return true;
            if (boat.Spec==null) { Remove(ship); return false; }
            string faction=ship.NetworkHQ && ship.NetworkHQ.faction ? ship.NetworkHQ.faction.factionTag : null;
            if (faction==null) return false;
            FleetRecord entry;
            try { entry=FleetRegistry.ForSavedVessel(name,boat.Spec.Key,faction); }
            catch (Exception ex) { FleetDock.Problem(ex); return false; } // Retry while the ledger is unreadable.
            try
            {
                if (entry==null)
                {
                    Remove(ship);
                    return false;
                }
                foreach (var other in SubmarineRegistry.All)
                    if (other!=boat && other && other.Ship && other.Ship.NetworkUniqueName==name && other.GetComponent<FleetVessel>())
                    { Remove(ship); return false; }
                var stores = BoatStores.ForClass(entry.Hull);
                if (!stores.RestoreFleetCounts(entry.Stores) || !boat.InstallFleetStores(stores,true))
                { Remove(ship); return false; }
                var marker = boat.gameObject.AddComponent<FleetVessel>();
                marker.Prepare(boat, entry);
                marker.Track(entry);
                return true;
            }
            catch (Exception ex) { FleetDock.Problem(ex); Remove(ship); return false; }
        }
    }
}
