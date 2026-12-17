using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using Undertow.Content;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    internal struct StrategicReloadRequest
    {
        internal uint Ticket;
        internal uint Boat;
        internal byte Count;

        internal static void Write(NetworkWriter w, StrategicReloadRequest m)
        {
            w.WriteUInt32(m.Ticket);
            w.WriteUInt32(m.Boat);
            w.WriteByte(m.Count);
        }

        internal static StrategicReloadRequest Read(NetworkReader r)
        {
            return new StrategicReloadRequest
            {
                Ticket = r.ReadUInt32(),
                Boat = r.ReadUInt32(),
                Count = r.ReadByte()
            };
        }
    }

    internal struct StrategicReloadReply
    {
        internal uint Ticket;
        internal uint Boat;
        internal HarborResult Result;
        internal byte Reloaded;
        internal byte TotalNow;
        internal byte CapacityNow;
        internal float Cost;

        internal static void Write(NetworkWriter w, StrategicReloadReply m)
        {
            w.WriteUInt32(m.Ticket);
            w.WriteUInt32(m.Boat);
            w.WriteByte((byte)m.Result);
            w.WriteByte(m.Reloaded);
            w.WriteByte(m.TotalNow);
            w.WriteByte(m.CapacityNow);
            w.WriteSingle(m.Cost);
        }

        internal static StrategicReloadReply Read(NetworkReader r)
        {
            return new StrategicReloadReply
            {
                Ticket = r.ReadUInt32(),
                Boat = r.ReadUInt32(),
                Result = (HarborResult)r.ReadByte(),
                Reloaded = r.ReadByte(),
                TotalNow = r.ReadByte(),
                CapacityNow = r.ReadByte(),
                Cost = r.ReadSingle()
            };
        }
    }

    internal sealed partial class HelmNetwork
    {
        private uint nextReload, pendingReload;
        private float reloadDeadline;

        internal bool RequestStrategicReload(int count)
        {
            if (!Remote || !FleetSupported() || count < 1 || count > 4 ||
                (pendingReload != 0 && Time.unscaledTime < reloadDeadline)) return false;
            if (++nextReload == 0) ++nextReload;
            pendingReload = nextReload;
            reloadDeadline = Time.unscaledTime + Timeout;
            client.Send(new StrategicReloadRequest { Ticket = pendingReload, Boat = boatId, Count = (byte)count }, Channel.Reliable);
            return true;
        }

        private void ReceiveStrategicReloadRequest(INetworkPlayer peer, StrategicReloadRequest req)
        {
            Seat seat;
            if (server == null || !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady ||
                !seats.TryGetValue(peer, out seat) || seat.Id != req.Boat || !SeatValid(peer, seat) ||
                !HelmNetworkAudit.ValidReloadCount(req.Count) || req.Ticket <= seat.LastReload) return;
            seat.LastReload = req.Ticket;
            int added;
            float cost;
            var boat = seat.Boat;
            var result = HarborStation.SettleStrategic(boat, seat.Captain, req.Count, out added, out cost);
            var bay = boat.PayloadBay;
            peer.Send(new StrategicReloadReply { Ticket = req.Ticket, Boat = req.Boat, Result = result,
                Reloaded = (byte)added, Cost = cost, TotalNow = (byte)(bay == null ? 0 : bay.CurrentTotalCount),
                CapacityNow = (byte)(bay == null ? 0 : bay.ConfiguredCapacity) }, Channel.Reliable);
            Reply(peer, new HelmRequestV2 { Ticket = seat.Ticket, Boat = seat.Id }, HelmReplyKind.Updated, boat);
        }

        private void ReceiveStrategicReloadReply(INetworkPlayer sender, StrategicReloadReply reply)
        {
            if (client == null || !ReferenceEquals(client.Player, sender) || !Remote || boatId != reply.Boat ||
                pendingReload == 0 || pendingReload != reply.Ticket) return;
            pendingReload = 0;
            if (HarborStation.Instance) HarborStation.Instance.StrategicResult(reply);
        }
    }
}
