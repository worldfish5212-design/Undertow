using Undertow.Acoustics;
using Undertow.Display;
using Mirage.Serialization;
using Undertow.Platform;
using Undertow.Stores;

namespace Undertow.Helm
{
    internal enum HelmRequestKind : byte { Take, Steer, Leave }
    internal enum HelmReplyKind : byte { Granted, Updated, Unavailable, Busy, Ended, RankRequired }

    // Fixed-size messages with explicit serializers. The plugin is built with csc and does not run Mirage's weaver.
    internal struct HelmOrders
    {
        internal byte Bell, Modes;
        internal float Rudder, Depth;

        internal static HelmOrders From(SubmarinePlatform boat)
        {
            return new HelmOrders { Bell = (byte)boat.EngineOrder, Rudder = boat.RudderOrder, Depth = boat.OrderedDepth,
                Modes = (byte)((boat.CrashDive ? 1 : 0) | (boat.EmergencyBlow ? 2 : 0) | (boat.Fortress && boat.SilentRunning ? 4 : 0)) };
        }

        internal bool Valid(float maximumDepth)
        {
            return Bell <= (byte)Telegraph.AheadFlank && Modes <= 7 &&
                Rudder >= -1f && Rudder <= 1f && Depth >= 0f && Depth <= maximumDepth;
        }

        internal void Apply(SubmarinePlatform boat)
        {
            if(boat.Fortress && boat.Fortress.Dead) return;
            boat.EngineOrder = (Telegraph)Bell;
            if(boat.Fortress)
            {
                boat.SilentRunning=(Modes & 4)!=0;
                if(Rudder!=0 && boat.Fortress.Rail!=null) boat.Fortress.Rail.ManualSteer();
            }
            boat.RudderOrder = Rudder;
            boat.OrderedDepth = Depth;
            boat.CrashDive = (Modes & 1) != 0;
            boat.EmergencyBlow = (Modes & 2) != 0;
        }

        internal void Write(NetworkWriter w)
        {
            w.WriteByte(Bell);
            w.WriteByte(Modes);
            w.WriteSingle(Rudder);
            w.WriteSingle(Depth);
        }

        internal static HelmOrders Read(NetworkReader r)
        {
            return new HelmOrders { Bell = r.ReadByte(), Modes = r.ReadByte(), Rudder = r.ReadSingle(), Depth = r.ReadSingle() };
        }
    }

    // Core 0.0.35 helm communications state. A seat requires a matching protocol.
    // A grant always starts with sequence zero on the client, including reboarding the same boat.
    internal struct HelmComms
    {
        internal VlfLinkState Link;
        internal byte Exposure;
        internal bool Surfaced;
        internal double ReceivedNetTime, SentNetTime;
        internal uint Sequence;
        internal float Age;
        internal SnapshotContact[] Contacts;

        internal static HelmComms From(SubmarinePlatform boat, uint acknowledged, float now, double sentNetTime)
        {
            var state = new HelmComms { Link = boat.VlfState, Exposure = boat.Exposure, Surfaced = boat.Surfaced,
                ReceivedNetTime = double.NaN, SentNetTime = sentNetTime };
            if (boat.VlfSequence == 0) return state;
            state.ReceivedNetTime = boat.LastVlfReceiveNetTime;
            state.Age = !double.IsNaN(sentNetTime) && !double.IsNaN(state.ReceivedNetTime)
                ? (float)System.Math.Max(0, sentNetTime - state.ReceivedNetTime)
                : System.Math.Max(0f, now - boat.LastVlfReceiveTime);
            state.Sequence = boat.VlfSequence;
            if (acknowledged != state.Sequence && state.Age <= SubmarineMapFog.VlfSnapshotHoldSec)
                state.Contacts = boat.VlfSnapshot;
            return state;
        }

        internal void Write(NetworkWriter w)
        {
            w.WriteByte(HelmNetwork.ProtocolVersion);
            w.WriteByte((byte)Link);
            w.WriteByte(Exposure);
            w.WriteByte((byte)(Surfaced ? 1 : 0));
            w.WriteDouble(ReceivedNetTime);
            w.WriteDouble(SentNetTime);
            w.WriteUInt32(Sequence);
            w.WriteSingle(Age);
            int count = Contacts == null ? 0 : System.Math.Min(Contacts.Length, SubmarineMapFog.SnapshotLimit);
            w.WriteByte((byte)count);
            for (int i = 0; i < count; i++)
            {
                SnapshotContact c = Contacts[i];
                w.WriteSingle(c.Pos.x);
                w.WriteSingle(c.Pos.z);
                w.WriteByte((byte)((c.Friendly ? 1 : 0) | (c.IsSub ? 2 : 0)));
                ChartText.Write(w, c.Label);
            }
        }

        internal static HelmComms Read(NetworkReader r)
        {
            if (r.ReadByte() != HelmNetwork.ProtocolVersion) throw new System.FormatException("Incompatible helm protocol");
            var state = new HelmComms { Link = (VlfLinkState)r.ReadByte(), Exposure = r.ReadByte() };
            byte surfaced = r.ReadByte();
            state.Surfaced = surfaced == 1;
            state.ReceivedNetTime = r.ReadDouble();
            state.SentNetTime = r.ReadDouble();
            state.Sequence = r.ReadUInt32();
            state.Age = r.ReadSingle();
            int count = r.ReadByte();
            if (count > SubmarineMapFog.SnapshotLimit || state.Link > VlfLinkState.Offline || state.Exposure > 7 || surfaced > 1 ||
                double.IsInfinity(state.ReceivedNetTime) || double.IsInfinity(state.SentNetTime) ||
                state.ReceivedNetTime > state.SentNetTime ||
                !HelmNetworkAudit.ValidFiniteNonNegative(state.Age, float.MaxValue))
                throw new System.FormatException("Invalid helm communications state");
            if (count > 0) state.Contacts = new SnapshotContact[count];
            for (int i = 0; i < count; i++)
            {
                float x = r.ReadSingle(), z = r.ReadSingle();
                byte flags = r.ReadByte();
                string label = ChartText.Read(r);
                if (!HelmNetworkAudit.ValidWorldCoordinate(x, z) || flags > 3 || label.Length > 16)
                    throw new System.FormatException("Invalid snapshot marker");
                state.Contacts[i] = new SnapshotContact { Pos = new GlobalPosition(x, 0f, z), Label = label,
                    Friendly = (flags & 1) != 0, IsSub = (flags & 2) != 0 };
            }
            return state;
        }
    }

    // Complete replacement, including an empty roster on last release. No enemy IDs or player identifiers.
    internal struct HelmOccupancy
    {
        internal const int MaxSeats = 64, MaxName = 24;
        internal struct Entry
        {
            internal uint Boat;
            internal string Captain;
        }
        internal Entry[] Rows;
        internal static string Clean(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "—";
            var result = new System.Text.StringBuilder();
            foreach (char c in name.Trim())
            {
                if (result.Length == MaxName) break;
                if (!char.IsControl(c) && !char.IsSurrogate(c) && c != '<' && c != '>') result.Append(c);
            }
            string value = result.ToString().Trim();
            return value.Length == 0 ? "—" : value;
        }

        internal static void Write(NetworkWriter w, HelmOccupancy message)
        {
            if (message.Rows == null || message.Rows.Length > MaxSeats) throw new System.FormatException("Invalid roster");
            w.WriteByte((byte)message.Rows.Length);
            foreach (var entry in message.Rows)
            {
                w.WriteUInt32(entry.Boat);
                ChartText.Write(w, Clean(entry.Captain));
            }
        }

        internal static HelmOccupancy Read(NetworkReader r)
        {
            int count = r.ReadByte();
            if (count > MaxSeats) throw new System.FormatException("Invalid roster size");
            var rows = new Entry[count];
            var ids = new System.Collections.Generic.HashSet<uint>();
            for (int i = 0; i < count; i++)
            {
                uint id = r.ReadUInt32();
                string name = ChartText.Read(r);
                if (id == 0 || id == uint.MaxValue || !ids.Add(id) || name.Length > MaxName ||
                    name != Clean(name) || name.Contains("\uFFFD")) throw new System.FormatException("Invalid helm occupant");
                rows[i] = new Entry { Boat = id, Captain = name };
            }
            if (r.BitLength - r.BitPosition >= 8) throw new System.FormatException("Trailing roster data");
            return new HelmOccupancy { Rows = rows };
        }
    }

    internal struct HelmRequestV2
    {
        internal HelmRequestKind Kind;
        internal uint Boat, Ticket;
        internal HelmOrders Orders;
        internal bool Extended;
        internal uint Acknowledged;

        internal static void Write(NetworkWriter w, HelmRequestV2 m)
        {
            w.WriteByte((byte)m.Kind);
            w.WriteUInt32(m.Boat);
            w.WriteUInt32(m.Ticket);
            if (m.Kind == HelmRequestKind.Steer) m.Orders.Write(w);
            if (m.Extended) { w.WriteByte(HelmNetwork.ProtocolVersion); w.WriteUInt32(m.Acknowledged); }
        }

        internal static HelmRequestV2 Read(NetworkReader r)
        {
            HelmRequestV2 m = new HelmRequestV2 { Kind = (HelmRequestKind)r.ReadByte(), Boat = r.ReadUInt32(), Ticket = r.ReadUInt32() };
            if (m.Kind == HelmRequestKind.Steer) m.Orders = HelmOrders.Read(r);
            if (r.BitLength - r.BitPosition >= 40 && r.ReadByte() == HelmNetwork.ProtocolVersion)
            {
                m.Extended = true;
                m.Acknowledged = r.ReadUInt32();
            }
            return m;
        }
    }

    internal struct HelmReplyV2
    {
        internal HelmReplyKind Kind;
        internal uint Boat, Ticket;
        internal HelmOrders Orders;
        internal float Periscope, Working, Crush, Draft, Limit, Speed;
        internal byte StrategicCapacity, StrategicTotal;
        internal bool StrategicReady, StrategicBusy;
        internal float StrategicSpeed;
        internal StoreSnapshot Inventory;
        internal bool Extended;
        internal HelmComms Comms;

        internal static void Write(NetworkWriter w, HelmReplyV2 m)
        {
            w.WriteByte((byte)m.Kind);
            w.WriteUInt32(m.Boat);
            w.WriteUInt32(m.Ticket);
            if (m.Kind == HelmReplyKind.Granted)
            {
                m.Orders.Write(w);
                w.WriteSingle(m.Periscope);
                w.WriteSingle(m.Working);
                w.WriteSingle(m.Crush);
                w.WriteSingle(m.Draft);
            }
            if (m.Kind == HelmReplyKind.Granted || m.Kind == HelmReplyKind.Updated)
            {
                w.WriteSingle(m.Limit);
                w.WriteSingle(m.Speed);
                m.Inventory.Write(w);
                w.WriteByte(m.StrategicCapacity);
                w.WriteByte(m.StrategicTotal);
                w.WriteByte((byte)((m.StrategicReady ? 1 : 0) | (m.StrategicBusy ? 2 : 0) | (m.Extended ? 128 : 0)));
                if (m.StrategicCapacity > 0) w.WriteSingle(m.StrategicSpeed);
                if (m.Extended) m.Comms.Write(w);
            }
        }

        internal static HelmReplyV2 Read(NetworkReader r)
        {
            HelmReplyV2 m = new HelmReplyV2 { Kind = (HelmReplyKind)r.ReadByte(), Boat = r.ReadUInt32(), Ticket = r.ReadUInt32() };
            if (m.Kind > HelmReplyKind.RankRequired) throw new System.FormatException("Invalid helm reply");
            if (m.Kind == HelmReplyKind.Granted)
            {
                m.Orders = HelmOrders.Read(r);
                m.Periscope = r.ReadSingle();
                m.Working = r.ReadSingle();
                m.Crush = r.ReadSingle();
                m.Draft = r.ReadSingle();
            }
            if (m.Kind == HelmReplyKind.Granted || m.Kind == HelmReplyKind.Updated)
            {
                m.Limit = r.ReadSingle();
                m.Speed = r.ReadSingle();
                m.Inventory = StoreSnapshot.Read(r);
                m.StrategicCapacity = r.ReadByte();
                m.StrategicTotal = r.ReadByte();
                byte flags = r.ReadByte();
                m.StrategicReady = (flags & 1) != 0;
                m.StrategicBusy = (flags & 2) != 0;
                if (m.StrategicCapacity > 0) m.StrategicSpeed = r.ReadSingle();
                m.Extended = (flags & 128) != 0;
                if (m.Extended) m.Comms = HelmComms.Read(r);
            }
            return m;
        }
    }
}
