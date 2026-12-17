using System;

namespace Undertow.Stores
{
    public enum TubeState { Ready, Reloading, Empty }
    internal enum TubeUseResult { Applied, Unavailable, Reloading, Declined }

    /// <summary>
    /// The per-boat game slots of one tube calibre: the 533 mm HT-533 rack, or the 650 mm WH-650 rack
    /// (docs/SPEC.md 8.4). The inventory row includes loaded and reserve items.
    /// </summary>
    public sealed class TubeRack
    {
        internal const string DefaultModel = "HT-533";
        internal const double DefaultDuration = 60d;
        private const double QuietRate = 2d / 3d;
        private readonly string model;
        private readonly double duration;
        private readonly BoatStores stores;
        private readonly StoreStack stock;
        private readonly double[] readyAt;
        private readonly bool[] pending;
        private readonly object gate = new object();
        private double workClock;

        internal TubeRack(BoatStores stores, int count) : this(stores, count, DefaultModel, DefaultDuration) { }

        internal TubeRack(BoatStores stores, int count, string model, double reloadDuration)
        {
            this.stores = stores;
            this.model = model ?? DefaultModel;
            duration = reloadDuration > 0d ? reloadDuration : DefaultDuration;
            stock = stores.Find(StoreBay.Magazine, this.model);
            readyAt = new double[count];
            pending = new bool[count];
        }

        public int Count { get { return readyAt.Length; } }
        /// <summary>The model this rack's slots hold ready ("HT-533", "WH-650").</summary>
        public string ModelName { get { return model; } }
        /// <summary>Game seconds of work to reload one slot.</summary>
        public double ReloadDuration { get { return duration; } }

        // The clock advances in game time. Changing mode changes only work still to be done.
        internal void Advance(float gameSeconds, bool silent)
        {
            if (!(gameSeconds > 0f) || float.IsInfinity(gameSeconds)) return;
            lock (gate) workClock += gameSeconds * (silent ? QuietRate : 1d);
        }

        private double WorkLeft(int index)
        {
            double left = readyAt[index] - workClock;
            return left > 0.00001d ? left : 0d;
        }

        private TubeState StateAt(int index)
        {
            double left = WorkLeft(index);
            if (stock == null || stock.Count <= 0) return TubeState.Empty;
            // With little stock left, allocate the remaining items to the earliest available slots.
            // Lower indices break ties. No item is taken a second time to mark it as loaded.
            int ahead = 0;
            for (int i = 0; i < Count; i++)
            {
                if (readyAt[i] < readyAt[index] || (readyAt[i] == readyAt[index] && i < index)) ahead++;
            }
            if (ahead >= stock.Count) return TubeState.Empty;
            return left > 0d ? TubeState.Reloading : TubeState.Ready;
        }

        public TubeState State(int index) { lock (gate) return StateAt(index); }

        public float RemainingSeconds(int index, bool silent)
        {
            lock (gate) return StateAt(index) == TubeState.Reloading ? (float)(WorkLeft(index) / (silent ? QuietRate : 1d)) : 0f;
        }

        public float Progress(int index)
        {
            lock (gate)
            {
                if (StateAt(index) == TubeState.Empty) return 0f;
                return (float)(1d - WorkLeft(index) / duration);
            }
        }

        private int NextSlot(StoreStack item)
        {
            if (item != null && item.Count > 0)
                for (int i=0; i<Count; i++)
                    if (!pending[i] && (item==stock ? StateAt(i)==TubeState.Ready : WorkLeft(i)==0d)) return i;
            return -1;
        }

        internal int ReadySlot(StoreStack item) { lock (gate) return NextSlot(item); }
        internal bool CanUse(StoreStack item) { return ReadySlot(item)>=0; }

        internal TubeUseResult TryUse(Func<int, bool> apply)
        {
            return TryUse(stock,apply);
        }

        internal TubeUseResult TryUse(StoreStack item, Func<int, bool> apply)
        {
            if (apply == null) return TubeUseResult.Declined;
            int slot;
            lock (gate)
            {
                if (item == null || item.Count == 0) return TubeUseResult.Unavailable;
                slot=NextSlot(item);
                if (slot < 0) return TubeUseResult.Reloading;
                pending[slot] = true;
            }

            StoreDebitResult result = StoreDebitResult.Declined;
            try
            {
                result = stores.TryCommit(stores.NewDebit(item.Bay, item.Model, 1), delegate { return apply(slot); });
            }
            finally
            {
                lock (gate)
                {
                    if (result == StoreDebitResult.Applied) readyAt[slot] = workClock + duration;
                    pending[slot] = false;
                }
            }
            if (result == StoreDebitResult.Applied) return TubeUseResult.Applied;
            return result == StoreDebitResult.Unavailable ? TubeUseResult.Unavailable : TubeUseResult.Declined;
        }
    }
}

namespace Undertow.Stores
{
    /// <summary>
    /// Per-tube launch clearance (docs/SPEC.md 8.4): a tube that has just fired is not fired again until its door
    /// has opened, held and closed, so two weapons never start from the same tube at the same instant and point.
    /// Pure managed state, checked offline.
    /// </summary>
    internal sealed class TubeSalvoGuard
    {
        /// <summary>One full door cycle, s: BoatFittings TubeOpenSeconds + TubeHoldSeconds + TubeCloseSeconds.</summary>
        internal const float ClearSeconds = 3.55f;
        private readonly System.Collections.Generic.Dictionary<int, float> fired = new System.Collections.Generic.Dictionary<int, float>();

        internal bool Clear(int slot, float now)
        {
            float at;
            return !fired.TryGetValue(slot, out at) || now - at >= ClearSeconds || now < at;
        }

        internal void Mark(int slot, float now)
        {
            fired[slot] = now;
        }

        /// <summary>The preferred slot if it is clear, else the next clear one of <paramref name="count"/>, else the preferred.</summary>
        internal int FirstClear(int preferred, int count, float now)
        {
            if (count < 1 || Clear(preferred, now)) return preferred;
            for (int k = 1; k < count; k++)
            {
                int slot = ((preferred + k) % count + count) % count;
                if (Clear(slot, now)) return slot;
            }
            return preferred;
        }
    }
}
