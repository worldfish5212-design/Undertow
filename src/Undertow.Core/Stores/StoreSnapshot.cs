using System;
using Mirage.Serialization;

namespace Undertow.Stores
{
    /// <summary>Conventional store counts sent only to the player occupying this boat's helm.</summary>
    internal struct StoreSnapshot
    {
        private const int MaxLines = 32;
        internal uint Layout;
        internal ushort[] Counts;

        internal static StoreSnapshot From(BoatStores stores)
        {
            if (stores == null || stores.Lines.Count == 0 || stores.Lines.Count > MaxLines) return new StoreSnapshot();
            return new StoreSnapshot { Layout = stores.Layout, Counts = stores.CopyCounts() };
        }

        internal void Write(NetworkWriter writer)
        {
            int length = Counts == null ? 0 : Counts.Length;
            writer.WriteByte((byte)length);
            if (length == 0) return;
            writer.WriteUInt32(Layout);
            foreach (ushort count in Counts) writer.WriteUInt16(count);
        }

        internal static StoreSnapshot Read(NetworkReader reader)
        {
            int length = reader.ReadByte();
            if (length == 0) return new StoreSnapshot();
            if (length > MaxLines) throw new FormatException("Invalid Undertow inventory length.");
            StoreSnapshot snapshot = new StoreSnapshot { Layout = reader.ReadUInt32(), Counts = new ushort[length] };
            for (int i = 0; i < length; i++) snapshot.Counts[i] = reader.ReadUInt16();
            return snapshot;
        }
    }
}
