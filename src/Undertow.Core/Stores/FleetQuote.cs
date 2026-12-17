using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using Undertow.Content;
using Undertow.Platform;

namespace Undertow.Stores
{
    public enum FleetResult
    {
        Ready, Bought, Boarded, Sold, Parked, NotLocal, WrongFaction, NoPort, RankRequired,
        AlreadyOwned, NotOwned, OtherHarbor, NoBerth, AtSea, Unpriced, Insufficient, Changed,
        Busy, SpawnFailed, LedgerError, SeatBusy, NuclearLimit, FundingRequired, DonationUnavailable
    }

    public sealed class FleetQuote
    {
        internal readonly Player Payer;
        internal readonly GreycapeBase Site;
        internal readonly string Hull, Owner, Faction, Harbor;
        private readonly int[] counts;
        private readonly float[] prices;
        internal bool Closed;
        public bool ForwardPatrol;
        public BoatStores Catalog { get; private set; }
        public float HullPrice { get; private set; }
        public float LoadoutPrice
        {
            get
            {
                decimal due = 0;
                for (int i = 0; i < counts.Length; i++)
                    if (counts[i] != 0) due += counts[i] * (decimal)prices[i];
                return (float)due;
            }
        }
        public float Total { get { return HullPrice + LoadoutPrice; } }

        internal FleetQuote(Player payer, GreycapeBase site, SubmarineSpec spec)
        {
            Payer = payer; Site = site; Hull = spec.Key; HullPrice = spec.CommissionPriceMillions;
            Faction = payer.HQ.faction.factionTag; Owner = FleetRegistry.OwnerKey(payer);
            Harbor = site.Native.NetworkUniqueName;
            Catalog = BoatStores.ForClass(Hull);
            counts = new int[Catalog.Lines.Count];
            prices = new float[counts.Length];
            for (int i = 0; i < counts.Length; i++) prices[i] = HarborOrder.Price(Catalog.Lines[i].Model);
        }

        public int Quantity(int index) { return counts[index]; }
        public float UnitPrice(int index) { return prices[index]; }

        public bool SetQuantity(int index, int quantity)
        {
            if (Closed || index < 0 || index >= counts.Length || quantity < 0 ||
                quantity > Catalog.Lines[index].Capacity || (quantity > 0 && !(prices[index] >= 0f))) return false;
            counts[index] = quantity;
            return true;
        }

        internal bool PricesCurrent()
        {
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] != 0 && HarborOrder.Price(Catalog.Lines[i].Model) != prices[i]) return false;
            return true;
        }

        internal Dictionary<string, int> Manifest()
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < counts.Length; i++) result.Add(Catalog.Lines[i].Model, counts[i]);
            return result;
        }
    }

    public sealed partial class BoatStores
    {
        internal bool RestoreFleetCounts(Dictionary<string, int> cargo)
        {
            lock (gate)
            {
                if (mirror || cargo == null) return false;
                foreach (var item in cargo)
                {
                    var line = lines.Find(row => row.Model == item.Key);
                    if (line == null || item.Value < 0 || item.Value > line.Capacity) return false;
                }
                foreach (var line in lines) if (line.Held != 0) return false;
                foreach (var line in lines)
                {
                    int value;
                    cargo.TryGetValue(line.Model, out value);
                    line.SetCount((ushort)value);
                }
                return true;
            }
        }

        internal bool HasFleetCounts(Dictionary<string, int> counts)
        {
            lock (gate)
            {
                if (counts.Count != lines.Count) return false;
                foreach (var row in lines)
                {
                    int value;
                    if (!counts.TryGetValue(row.Model, out value) || row.Count != value) return false;
                }
                return true;
            }
        }

        internal Dictionary<string, int> CaptureFleetCounts()
        {
            lock (gate)
            {
                var result = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var line in lines) result.Add(line.Model, line.Count);
                return result;
            }
        }
    }
}
