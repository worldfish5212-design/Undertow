using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using Undertow.Content;
using Undertow.Helm;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>Single-player transactions against the local player's native allocation and fleet register.</summary>
    public static class FleetDock
    {
        private static bool busy;

        internal static void ObserveDonations(HarmonyLib.Harmony harmony)
        {
            // Mirage's command wrapper also runs on clients. Observe the actual server debit.
            var body=HarmonyLib.AccessTools.Method(typeof(Player),"UserCode_CmdDonateFactionFunds_-1612289293");
            if (body!=null) harmony.Patch(body,new HarmonyLib.HarmonyMethod(typeof(FleetDock),"BeforeDonation"),
                new HarmonyLib.HarmonyMethod(typeof(FleetDock),"AfterDonation"));
        }
        private static void BeforeDonation(Player __instance,out float __state) { __state=__instance.Allocation; }
        private static void AfterDonation(Player __instance,float __state)
        {
            float amount=__state-__instance.Allocation;
            if (amount>0 && __instance.IsServer && __instance.HQ && __instance.HQ.faction)
                FleetRegistry.CreditDonation(__instance,amount);
        }
        public static float FundingDue(Player player,SubmarineSpec spec)
        {
            return Math.Max(0f,spec.DonationRequiredMillions-FleetRegistry.Donated(player));
        }
        public static FleetResult Fund(Player player,GreycapeBase port,SubmarineSpec spec)
        {
            return Run(delegate {
                var valid=PurchaseAllowed(player,port,spec);
                if(valid!=FleetResult.Ready) return valid;
                float due=FundingDue(player,spec);
                if(due<=0) return FleetResult.Ready;
                if(player.HQ.NetworkpreventDonation) return FleetResult.DonationUnavailable;
                if(player.Allocation<due) return FleetResult.Insufficient;
                // The native donation transfers Allocation to HQ bonus funds and enforces its cooldown.
                player.CmdDonateFactionFunds(due);
                return FundingDue(player,spec)<=0 ? FleetResult.Ready : FleetResult.DonationUnavailable;
            });
        }

        public static int RequiredRank(SubmarineSpec spec) { return HelmAccess.RequiredRank(spec); }

        private static string Side(string key)
        {
            switch (key)
            {
                case "UT_Murmur": case "UT_Warden": return "BDF";
                case "UT_Scylla": case "UT_Maelstrom": return "PALA";
                default: return null;
            }
        }

        public static SubmarineSpec[] HullsFor(Player player)
        {
            var result = new List<SubmarineSpec>();
            if (player && player.HQ && player.HQ.faction)
                foreach (var spec in SubmarineSpecs.All)
                    if (Available(spec.Key, player.HQ.faction.factionTag)) result.Add(spec);
            return result.ToArray();
        }

        private static bool LocalCaptain(Player player)
        {
            Player local;
            return GameManager.GetLocalPlayer(out local) && player==local;
        }

        private static FleetResult Context(Player player, GreycapeBase port)
        {
            if ((GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer) ||
                !player || string.IsNullOrEmpty(FleetRegistry.OwnerKey(player)) || !player.IsServer || !player.HQ || !player.HQ.faction ||
                player.Aircraft || player.AircraftSpawnPending || player.PilotDismounted) return FleetResult.NotLocal;
            if (!port || !port.Operational || string.IsNullOrEmpty(port.Native.NetworkUniqueName)) return FleetResult.NoPort;
            return port.Native.NetworkHQ == player.HQ ? FleetResult.Ready : FleetResult.WrongFaction;
        }

        internal static bool Available(string key,string side)
        {
            return AvailableForMission(key, side, null);
        }

        internal static bool AvailableForMission(string key, string side, string mission)
        {
            if (key == Boss.K99BManifest.Key) return false;
            return Side(key) == side;
        }

        private static FleetResult PurchaseAllowed(Player player, GreycapeBase port, SubmarineSpec spec)
        {
            var result = Context(player, port);
            if (result != FleetResult.Ready) return result;
            if (spec == null || !Available(spec.Key, player.HQ.faction.factionTag)) return FleetResult.WrongFaction;
            if (player.PlayerRank < RequiredRank(spec)) return FleetResult.RankRequired;
            FleetRecord old;
            if (FleetRegistry.TryGet(FleetRegistry.OwnerKey(player), out old)) return FleetResult.AlreadyOwned;
            if (spec.Nuclear && FleetRegistry.CountNuclear(Side(spec.Key)) >= FleetRegistry.NuclearLimit) return FleetResult.NuclearLimit;
            if (LocalCaptain(player) && (!HelmStation.Instance || HelmStation.Instance.Active || HelmStation.Instance.Network.Pending)) return FleetResult.SeatBusy;
            return FleetResult.Ready;
        }

        public static FleetResult Quote(Player player, GreycapeBase port, string hull, out FleetQuote quote)
        {
            quote = null;
            try
            {
                var spec = SubmarineSpecs.Find(hull);
                var status = PurchaseAllowed(player, port, spec);
                if (status != FleetResult.Ready) return status;
                quote = new FleetQuote(player, port, spec);
                return FleetResult.Ready;
            }
            catch (Exception ex) { return Problem(ex); }
        }

        private static FleetResult Run(Func<FleetResult> transaction)
        {
            if (busy) return FleetResult.Busy;
            busy = true;
            try { return transaction(); }
            catch (Exception ex) { return Problem(ex); }
            finally { busy = false; }
        }

        internal static FleetResult Problem(Exception ex)
        {
            UndertowPlugin.Log.LogWarning("Undertow private fleet: " + ex.Message);
            return FleetResult.LedgerError;
        }

        private static bool Finite(float n) { return !float.IsNaN(n) && !float.IsInfinity(n); }

        internal static bool SetAllocation(Player player, float amount)
        {
            try { player.SetAllocation(amount); }
            catch (Exception ex) { Problem(ex); }
            // SyncVar notifications may throw after writing the requested amount.
            return player && player.Allocation == amount;
        }

        // Restore the exact original allocation on any failed conditional file write.
        private static FleetResult Transfer(Player player, float delta, FleetRecord old, FleetRecord next)
        {
            float before = player.Allocation;
            float after = before + delta;
            if (!Finite(before) || !Finite(after) || !Finite(delta) || delta == 0f || before == after) return FleetResult.LedgerError;
            if (delta < 0f && before < -delta) return FleetResult.Insufficient;
            if (!SetAllocation(player, after)) return FleetResult.LedgerError;
            bool saved = false;
            try
            {
                saved = FleetRegistry.TryChange(FleetRegistry.OwnerKey(player), old, next);
                return saved ? FleetResult.Ready : FleetResult.Changed;
            }
            finally
            {
                if (!saved && !SetAllocation(player, before))
                    throw new InvalidOperationException("The native player allocation could not be restored after a rejected fleet write.");
            }
        }

        public static FleetResult Buy(FleetQuote quote)
        {
            return Run(delegate
            {
                if (quote == null || quote.Closed) return FleetResult.Changed;
                var player = quote.Payer;
                var site = quote.Site;
                var spec = SubmarineSpecs.Find(quote.Hull);
                var allowed = PurchaseAllowed(player, site, spec);
                if (allowed != FleetResult.Ready) return allowed;
                if (quote.Owner != FleetRegistry.OwnerKey(player) || quote.Harbor != site.Native.NetworkUniqueName ||
                    quote.Faction != player.HQ.faction.factionTag || quote.HullPrice != spec.CommissionPriceMillions ||
                    !quote.PricesCurrent()) return FleetResult.Changed;
                if (FundingDue(player,spec)>0) return FleetResult.FundingRequired;
                float cost = quote.Total;
                if (!Finite(cost) || !(cost > 0f)) return FleetResult.Unpriced;
                if (player.Allocation < cost) return FleetResult.Insufficient;
                int slot = quote.ForwardPatrol ? 0 : FleetBerths.Free(site, spec, 0);
                if (slot < 0) return FleetResult.NoBerth;
                var record = new FleetRecord {
                    Owner = quote.Owner, Faction = quote.Faction, Hull = spec.Key, HullPrice = spec.CommissionPriceMillions,
                    Vessel = "UT_PRIVATE_" + Guid.NewGuid().ToString("N"), Harbor = quote.Harbor,
                    LastMission = FleetBerths.MissionKey(), Slot = slot, Stores = quote.Manifest(),
                    Battery = 1f, AipMinutes = spec.AipMinutes
                };
                var marker = FleetBerths.Spawn(player, site, record,quote.ForwardPatrol,true);
                if (!marker) return FleetResult.SpawnFailed;
                bool committed = false;
                try
                {
                    if (LocalCaptain(player) && !HelmStation.Instance.Take(marker.Boat)) return FleetResult.SeatBusy;
                    var paid = Transfer(player, -cost, null, record);
                    if (paid != FleetResult.Ready) return paid;
                    committed = true;
                    quote.Closed = true;
                    marker.Track(record);
                    return FleetResult.Bought;
                }
                finally { if (!committed) marker.Retire(); }
            });
        }

        private static FleetResult Owned(Player player, GreycapeBase site, FleetRecord expected, out FleetRecord record, bool liveBoard = false)
        {
            record = null;
            var result = Context(player, site);
            if (result != FleetResult.Ready && !(result == FleetResult.NoPort && liveBoard && !site && expected != null && FleetBerths.FindShip(expected.Vessel))) return result;
            if (!FleetRegistry.TryGet(FleetRegistry.OwnerKey(player), out record)) return FleetResult.NotOwned;
            if (expected == null || record.Owner != expected.Owner || record.Vessel != expected.Vessel ||
                record.Hull != expected.Hull || record.HullPrice != expected.HullPrice || record.Harbor != expected.Harbor ||
                record.LastMission != expected.LastMission || record.Slot != expected.Slot) return FleetResult.Changed;
            if (record.Faction != player.HQ.faction.factionTag || !Available(record.Hull, record.Faction))
                return FleetResult.WrongFaction;
            return FleetResult.Ready;
        }

        public static FleetResult Board(Player player, GreycapeBase site, FleetRecord expected)
        {
            return Run(delegate
            {
                FleetRecord record;
                var valid = Owned(player, site, expected, out record, true);
                if (valid != FleetResult.Ready) return valid;
                if (DisconnectRecovery.IsVesselDestroyed(record.Owner, record.Vessel))
                {
                    DisconnectRecovery.MarkDestroyed(record.Owner, record.Vessel);
                    return FleetResult.NotOwned;
                }
                var helm = HelmStation.Instance;
                bool local=LocalCaptain(player);
                if (local && (!helm || helm.Active || helm.Network.Pending)) return FleetResult.SeatBusy;
                var boat = FleetBerths.FindShip(record.Vessel);
                if (boat)
                {
                    if (!boat.Ship) return FleetResult.NotOwned;
                    if (boat.Ship.disabled || boat.Ship.Networkdisabled || boat.Ship.NetworkunitState == Unit.UnitState.Destroyed)
                    {
                        DisconnectRecovery.MarkDestroyed(record.Owner, record.Vessel);
                        return FleetResult.NotOwned;
                    }
                    if (boat.Ship.NetworkHQ != player.HQ) return FleetResult.NotOwned;
                    var marker = boat.GetComponent<FleetVessel>();
                    if (!marker || !marker.Owns(record)) return FleetResult.Changed;
                    if (boat.ManualHelm) return FleetResult.SeatBusy;
                    if (local && !helm.Take(boat)) return FleetResult.SeatBusy;
                    // The remote seat becomes manned when the subsequent Take request is granted.
                    if (local) DisconnectRecovery.NotifyManned(boat, record.Owner);
                    return FleetResult.Boarded;
                }
                if (!FleetBerths.CanRetrieve(record, site)) return FleetResult.OtherHarbor;
                var spec = SubmarineSpecs.Find(record.Hull);
                int slot = FleetBerths.Free(site, spec, record.Slot);
                if (slot < 0) return FleetResult.NoBerth;
                var next = record.Copy();
                next.Slot = slot; next.Harbor = site.Native.NetworkUniqueName; next.LastMission = FleetBerths.MissionKey();
                var spawned = FleetBerths.Spawn(player, site, next);
                if (!spawned) return FleetResult.SpawnFailed;
                bool committed = false;
                try
                {
                    if (local && !helm.Take(spawned.Boat)) return FleetResult.SeatBusy;
                    if (!FleetRegistry.TryChange(record.Owner, record, next)) return FleetResult.Changed;
                    committed = true;
                    spawned.Track(next);
                    if (local) DisconnectRecovery.NotifyManned(spawned.Boat, record.Owner);
                    return FleetResult.Boarded;
                }
                finally { if (!committed) spawned.Retire(); }
            });
        }

        public static FleetResult Park(Player player, GreycapeBase site)
        {
            return Run(delegate
            {
                var status = Context(player, site);
                if (status != FleetResult.Ready) return status;
                FleetRecord record;
                if (!FleetRegistry.TryGet(FleetRegistry.OwnerKey(player), out record)) return FleetResult.NotOwned;
                var helm = HelmStation.Instance;
                if (!helm || !helm.Active || !helm.Boat || !helm.Boat.Ship || helm.Network.Remote) return FleetResult.SeatBusy;
                var marker = helm.Boat.GetComponent<FleetVessel>();
                if (!marker || !marker.Owns(record) || helm.Boat.Ship.NetworkHQ != player.HQ) return FleetResult.NotOwned;
                int slot = FleetBerths.Docked(helm.Boat, site);
                if (slot < 0) return FleetResult.AtSea;
                var next = marker.Capture(record);
                next.Slot = slot; next.Harbor = site.Native.NetworkUniqueName; next.LastMission = FleetBerths.MissionKey();
                if (!FleetRegistry.TryChange(record.Owner, record, next)) return FleetResult.Changed;
                DisconnectRecovery.NotifyParked(record.Owner, record.Vessel);
                marker.Retire();
                return FleetResult.Parked;
            });
        }

        internal static bool CanSellManifest(bool isVesselDestroyed, bool boatFound, bool boatDisabled)
        {
            return !isVesselDestroyed && (!boatFound || !boatDisabled);
        }

        public static FleetResult Sell(Player player, GreycapeBase site, FleetRecord expected)
        {
            return Run(delegate
            {
                FleetRecord record;
                var valid = Owned(player, site, expected, out record);
                if (valid != FleetResult.Ready) return valid;
                bool lost = DisconnectRecovery.IsVesselDestroyed(record.Owner, record.Vessel);
                var boat = lost ? null : FleetBerths.FindShip(record.Vessel);
                if (boat && !boat.Ship) return FleetResult.NotOwned;
                bool disabled = boat && (boat.Ship.disabled || boat.Ship.Networkdisabled || boat.Ship.NetworkunitState == Unit.UnitState.Destroyed);
                if (!CanSellManifest(lost, boat, disabled))
                {
                    DisconnectRecovery.MarkDestroyed(record.Owner, record.Vessel);
                    return FleetResult.NotOwned;
                }
                FleetVessel marker = null;
                if (boat)
                {
                    marker = boat.GetComponent<FleetVessel>();
                    if (!marker || !marker.Owns(record) || boat.Ship.NetworkHQ != player.HQ)
                        return FleetResult.NotOwned;
                    if (FleetBerths.Docked(boat, site) < 0) return FleetResult.AtSea;
                }
                else if (!FleetBerths.CanRetrieve(record, site)) return FleetResult.OtherHarbor;
                var paid = Transfer(player, record.HullPrice * .5f, record, null);
                if (paid != FleetResult.Ready) return paid;
                if (marker) marker.Retire();
                return FleetResult.Sold;
            });
        }
    }
}
