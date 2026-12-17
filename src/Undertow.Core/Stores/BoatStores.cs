using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Undertow.Stores
{
    public enum StoreBay { Magazine, Vertical, Equipment }

    /// <summary>A line in the conventional loadout of one spawned boat (design 10.2 and 10.3).</summary>
    public sealed class StoreStack
    {
        public readonly StoreBay Bay;
        public readonly string Model;
        public readonly int Capacity;
        public int Count { get; private set; }

        internal StoreStack(StoreBay bay, string model, int count)
        {
            Bay = bay;
            Model = model;
            Capacity = count;
            Count = count;
        }

        internal int Held { get; private set; }

        internal bool Hold(int quantity)
        {
            if (quantity <= 0 || quantity > Count - Held) return false;
            Held += quantity;
            return true;
        }

        internal void Finish(int quantity, bool commit)
        {
            Held -= quantity;
            if (commit) Count -= quantity;
        }

        internal bool Take(int quantity)
        {
            if (!Hold(quantity)) return false;
            Finish(quantity, true);
            return true;
        }

        internal void ReturnOne()
        {
            if (Count >= Capacity) throw new InvalidOperationException("No outstanding debit for " + Model);
            ++Count;
        }

        internal void SetCount(ushort count) { Count = count; }
    }

    public sealed partial class BoatStores
    {
        private readonly List<StoreStack> lines = new List<StoreStack>();
        public readonly ReadOnlyCollection<StoreStack> Lines;
        internal uint Layout { get; private set; }
        private bool mirror;
        private readonly object gate = new object();

        private BoatStores()
        {
            Lines = lines.AsReadOnly();
        }

        public static BoatStores ForClass(string key)
        {
            return ForClass(key, 0);
        }

        internal static BoatStores ForClass(string key, int convertedPods)
        {
            if (convertedPods < 0 || convertedPods > 2 || (convertedPods != 0 && key != "UT_Warden"))
                throw new ArgumentOutOfRangeException("convertedPods");
            BoatStores stores = new BoatStores();
            switch (key)
            {
                case "UT_Murmur":
                    stores.Magazine("HT-533", 8);
                    stores.Magazine("ST-533G", 2);
                    stores.Magazine("IRM-S2U", 4);
                    stores.Magazine("RDT-22", 8);
                    stores.Vertical("AGM-99", 4);
                    stores.Equipment("SD-5", 6);
                    stores.Equipment("NM-2", 6);
                    break;
                case "UT_Scylla":
                    stores.Magazine("HT-533", 10);
                    stores.Magazine("ST-533", 2);
                    stores.Magazine("IRM-S2U", 4);
                    stores.Magazine("AShM-300T", 8);
                    stores.Vertical("AShM-300", 6);
                    stores.Equipment("SD-5", 4);
                    stores.Equipment("NM-2", 6);
                    break;
                case "UT_Warden":
                    stores.Magazine("HT-533", 18);
                    stores.Magazine("ST-533G", 2);
                    stores.Magazine("IRM-S2U", 4);
                    // The 12 forward VLS cells are separate from the 4 aft dedicated (strategic) cells: converting the
                    // aft banks never takes conventional AGM-99s away. convertedPods still keys the layout below.
                    stores.Vertical("AGM-99", 12);
                    stores.Equipment("ATT-16", 4);
                    stores.Equipment("SD-5", 10);
                    stores.Equipment("NM-2", 8);
                    break;
                case "UT_K99B":
                    stores.Magazine("HT-533",16);
                    stores.Magazine("WH-650",18);
                    stores.Equipment("ATT-16",24);
                    stores.Equipment("MD-6",16);
                    stores.Equipment("SD-5",24);
                    stores.Equipment("NM-2",24);
                    stores.Equipment("TD-1",4);
                    break;
                case "UT_Maelstrom":
                    stores.Magazine("HT-533", 18);
                    stores.Magazine("ST-533", 6);
                    stores.Magazine("WH-650", 4);
                    stores.Magazine("IRM-S2U", 4);
                    stores.Vertical("AShM-300", 12);
                    stores.Equipment("SD-5", 8);
                    stores.Equipment("NM-2", 10);
                    break;
            }
            // Include the bay and model in display order. A different catalog must never label this boat's counts.
            uint layout = 2166136261u;
            unchecked
            {
                foreach (StoreStack line in stores.lines)
                {
                    layout = (layout ^ (byte)line.Bay) * 16777619u;
                    foreach (char c in line.Model) layout = (layout ^ c) * 16777619u;
                    layout = (layout ^ 255u) * 16777619u;
                }
                if (convertedPods != 0) layout = (layout ^ (uint)convertedPods) * 16777619u;
            }
            stores.Layout = layout;
            return stores;
        }

        internal static BoatStores MirrorForClass(string key, StoreSnapshot snapshot)
        {
            int variants = key == "UT_Warden" ? 3 : 1;
            for (int pods = 0; pods < variants; pods++)
            {
                var variant = ForClass(key, pods);
                if (variant.UpdateMirror(snapshot)) return variant;
            }
            return null;
        }

        private void Magazine(string model, int count) { lines.Add(new StoreStack(StoreBay.Magazine, model, count)); }
        private void Vertical(string model, int count) { lines.Add(new StoreStack(StoreBay.Vertical, model, count)); }
        private void Equipment(string model, int count) { lines.Add(new StoreStack(StoreBay.Equipment, model, count)); }

        /// <summary>Run on the simulating peer after a store transaction is accepted.</summary>
        public bool TryTake(StoreBay bay, string model, int quantity)
        {
            lock (gate)
            {
                StoreStack line = Find(bay, model);
                return !mirror && line != null && line.Take(quantity);
            }
        }

        internal StoreStack Find(StoreBay bay, string model)
        {
            foreach (StoreStack line in lines)
                if (line.Bay == bay && String.Equals(line.Model, model, StringComparison.Ordinal)) return line;
            return null;
        }

        public StoreDebit NewDebit(StoreBay bay, string model, int quantity)
        {
            return new StoreDebit(this, Find(bay, model), quantity);
        }

        /// <summary>Apply one local operation, then deduct its reserved stock only if it succeeds.
        /// Repeated calls with the same ticket never invoke the callback twice. The callback owns any
        /// cleanup its own side effects require if it fails. Exceptions release the reservation and propagate.</summary>
        public StoreDebitResult TryCommit(StoreDebit request, Func<bool> apply)
        {
            if (request == null || request.Owner != this || apply == null) return StoreDebitResult.Invalid;
            lock (gate)
            {
                if (mirror || request.Stack == null || request.Quantity <= 0) return StoreDebitResult.Invalid;
                if (request.Result.HasValue)
                    return request.Result == StoreDebitResult.Applied ? StoreDebitResult.AlreadyApplied : request.Result.Value;
                if (!request.Stack.Hold(request.Quantity))
                {
                    request.Result = StoreDebitResult.Unavailable;
                    return StoreDebitResult.Unavailable;
                }
                request.Result = StoreDebitResult.InProgress;
            }

            bool applied = false;
            try { applied = apply(); }
            finally
            {
                lock (gate)
                {
                    request.Stack.Finish(request.Quantity, applied);
                    request.Result = applied ? StoreDebitResult.Applied : StoreDebitResult.Declined;
                }
            }
            return applied ? StoreDebitResult.Applied : StoreDebitResult.Declined;
        }

        internal void ReturnOne(StoreStack stack)
        {
            lock (gate)
            {
                if (!mirror && lines.Contains(stack)) stack.ReturnOne();
            }
        }

        internal ushort[] CopyCounts()
        {
            lock (gate)
            {
                ushort[] counts = new ushort[lines.Count];
                for (int i = 0; i < counts.Length; i++) counts[i] = checked((ushort)lines[i].Count);
                return counts;
            }
        }

        internal bool UpdateMirror(StoreSnapshot snapshot)
        {
            if (snapshot.Counts == null || snapshot.Counts.Length != lines.Count || snapshot.Layout != Layout) return false;
            lock (gate)
            {
                for (int i = 0; i < lines.Count; i++)
                    if (snapshot.Counts[i] > lines[i].Capacity || lines[i].Held != 0) return false;
                mirror = true;
                for (int i = 0; i < lines.Count; i++) lines[i].SetCount(snapshot.Counts[i]);
                return true;
            }
        }
    }
}
