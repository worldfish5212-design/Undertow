using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Chat;
using NuclearOption.Networking;
using Undertow.Content;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    internal enum FleetAction : byte { Status, Buy, Board }

    // No account, faction, price authority or spawn coordinates are delegated to the client.
    internal struct FleetRequest
    {
        internal FleetAction Action;
        internal uint Ticket, Port, Layout;
        internal byte Hull;
        internal float QuotedTotal;
        internal bool Forward;
        internal ushort[] Counts;
        internal static void Write(NetworkWriter w,FleetRequest m)
        {
            w.WriteByte((byte)m.Action); w.WriteUInt32(m.Ticket); w.WriteUInt32(m.Port);
            if (m.Action!=FleetAction.Buy) return;
            w.WriteByte(m.Hull); w.WriteSingle(m.QuotedTotal); w.WriteByte((byte)(m.Forward ? 1 : 0));
            w.WriteUInt32(m.Layout); w.WriteByte((byte)m.Counts.Length);
            foreach(ushort count in m.Counts) w.WriteUInt16(count);
        }
        internal static FleetRequest Read(NetworkReader r)
        {
            var m=new FleetRequest {Action=(FleetAction)r.ReadByte(),Ticket=r.ReadUInt32(),Port=r.ReadUInt32()};
            if(m.Action!=FleetAction.Buy) return m;
            m.Hull=r.ReadByte();m.QuotedTotal=r.ReadSingle();m.Forward=r.ReadByte()==1;
            m.Layout=r.ReadUInt32();
            int count=r.ReadByte();
            if(count>32) throw new FormatException("Fleet order exceeds inventory size");
            m.Counts=new ushort[count];
            for(int i=0;i<count;i++) m.Counts[i]=r.ReadUInt16();
            return m;
        }
    }

    internal struct FleetReply
    {
        internal uint Ticket, Vessel;
        internal FleetResult Result;
        internal byte Hull;
        internal byte Recovery;
        internal float Donated;
        internal static void Write(NetworkWriter w,FleetReply m)
        {
            w.WriteUInt32(m.Ticket);w.WriteUInt32(m.Vessel);w.WriteByte((byte)m.Result);
            w.WriteByte(m.Hull);w.WriteSingle(m.Donated);w.WriteByte(m.Recovery);
        }
        internal static FleetReply Read(NetworkReader r)
        {
            return new FleetReply {Ticket=r.ReadUInt32(),Vessel=r.ReadUInt32(),Result=(FleetResult)r.ReadByte(),
                Hull=r.ReadByte(),Donated=r.ReadSingle(),Recovery=r.ReadByte()};
        }
    }

    internal sealed partial class HelmNetwork
    {
        private const string FleetCapability="utfleet35";
        private bool fleetAdvertised;
        private static void RegisterFleetMessages()
        {
            MessagePacker.RegisterMessage<StrategicReloadRequest>();
            Writer<StrategicReloadRequest>.Write = StrategicReloadRequest.Write;
            Reader<StrategicReloadRequest>.Read = StrategicReloadRequest.Read;
            MessagePacker.RegisterMessage<StrategicReloadReply>();
            Writer<StrategicReloadReply>.Write = StrategicReloadReply.Write;
            Reader<StrategicReloadReply>.Read = StrategicReloadReply.Read;
            MessagePacker.RegisterMessage<AirReleaseRequest>();
            Writer<AirReleaseRequest>.Write = AirReleaseRequest.Write;
            Reader<AirReleaseRequest>.Read = AirReleaseRequest.Read;
            MessagePacker.RegisterMessage<AirReleaseReply>();
            Writer<AirReleaseReply>.Write = AirReleaseReply.Write;
            Reader<AirReleaseReply>.Read = AirReleaseReply.Read;
            MessagePacker.RegisterMessage<SubmarineWireOrder>();
            Writer<SubmarineWireOrder>.Write = SubmarineWireOrder.Write;
            Reader<SubmarineWireOrder>.Read = SubmarineWireOrder.Read;
            MessagePacker.RegisterMessage<WireGuideState>();
            Writer<WireGuideState>.Write = WireGuideState.Write;
            Reader<WireGuideState>.Read = WireGuideState.Read;
            MessagePacker.RegisterMessage<BuoyDropRequest>();
            Writer<BuoyDropRequest>.Write = BuoyDropRequest.Write;
            Reader<BuoyDropRequest>.Read = BuoyDropRequest.Read;
            MessagePacker.RegisterMessage<BuoyDropReply>();
            Writer<BuoyDropReply>.Write = BuoyDropReply.Write;
            Reader<BuoyDropReply>.Read = BuoyDropReply.Read;
            MessagePacker.RegisterMessage<ChartOrder>(); MessagePacker.RegisterMessage<ChartPage>();
            MessagePacker.RegisterMessage<WireAlarm>();
            Writer<WireAlarm>.Write=delegate(NetworkWriter w,WireAlarm alarm) {w.WriteUInt32(alarm.Aircraft);};
            Reader<WireAlarm>.Read=delegate(NetworkReader r) {return new WireAlarm { Aircraft=r.ReadUInt32() };};
            MessagePacker.RegisterMessage<MastSignal>();
            Writer<MastSignal>.Write=MastSignal.Write; Reader<MastSignal>.Read=MastSignal.Read;
            MessagePacker.RegisterMessage<AirDatum>();
            Writer<AirDatum>.Write=AirDatum.Write; Reader<AirDatum>.Read=AirDatum.Read;
            Writer<ChartOrder>.Write=ChartOrder.Write; Reader<ChartOrder>.Read=ChartOrder.Read;
            Writer<ChartPage>.Write=ChartPage.Write; Reader<ChartPage>.Read=ChartPage.Read;
            MessagePacker.RegisterMessage<FleetRequest>();MessagePacker.RegisterMessage<FleetReply>();
            Writer<FleetRequest>.Write=FleetRequest.Write;Reader<FleetRequest>.Read=FleetRequest.Read;
            Writer<FleetReply>.Write=FleetReply.Write;Reader<FleetReply>.Read=FleetReply.Read;
        }
        internal bool FleetSupported()
        {
            ChatCommandDescriptor descriptor;
            return client!=null && client.IsConnected && ChatCommandManager.i!=null &&
                ChatCommandManager.i.TryGetModServerCommandDescriptor(FleetCapability,out descriptor);
        }
        internal void SendFleet(FleetRequest request) { client.Send(request,Channel.Reliable); }
        private void ReceiveFleetReply(INetworkPlayer sender,FleetReply reply)
        {
            if(client!=null && ReferenceEquals(sender,client.Player) && HarborFleetMenu.Instance)
                HarborFleetMenu.Instance.ReceiveFleet(reply);
        }
        internal static byte HullIndex(string key)
        {
            for(int i=0;i<SubmarineSpecs.All.Count;i++) if(SubmarineSpecs.All[i].Key==key) return (byte)(i+1);
            return 0;
        }
        private void ReceiveFleetRequest(INetworkPlayer peer,FleetRequest req)
        {
            Player captain;
            if(server==null || !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady || !PlayerHelper.TryGetPlayer(peer,out captain) ||
                !captain || !captain.IsServer || !captain.HQ || !captain.HQ.faction || string.IsNullOrEmpty(FleetRegistry.OwnerKey(captain))) return;
            var reply=new FleetReply {Ticket=req.Ticket,Result=FleetResult.Changed};
            try
            {
                FleetRecord record;
                string owner=FleetRegistry.OwnerKey(captain);
                FleetRegistry.TryGet(owner,out record);
                if(req.Action==FleetAction.Status) reply.Result=FleetResult.Ready;
                else if(seats.ContainsKey(peer)) reply.Result=FleetResult.SeatBusy;
                else
                {
                    NetworkIdentity id;
                    var port=server.World.TryGetIdentity(req.Port,out id) && id ? id.GetComponent<GreycapeBase>() : null;
                    if(req.Action==FleetAction.Board && record!=null) reply.Result=FleetDock.Board(captain,port,record);
                    if(req.Action==FleetAction.Buy && HelmNetworkAudit.ValidFiniteNonNegative(req.QuotedTotal,100000f) && req.Hull>0 && req.Hull<=SubmarineSpecs.All.Count)
                        reply.Result=Commission(captain,port,req);
                    FleetRegistry.TryGet(owner,out record);
                }
                SubmarinePlatform liveBoat;
                reply.Recovery = (byte)DisconnectRecovery.StateForOwner(owner, out liveBoat);
                if (liveBoat && (req.Action == FleetAction.Status || reply.Result == FleetResult.Boarded))
                    reply.Vessel = liveBoat.Ship.NetId;
                if(record!=null)
                {
                    reply.Hull=HullIndex(record.Hull);
                    if(reply.Result==FleetResult.Boarded || reply.Result==FleetResult.Bought)
                    {
                        var boat=FleetBerths.FindShip(record.Vessel);
                        if(boat && boat.Ship) reply.Vessel=boat.Ship.NetId;
                    }
                }
                reply.Donated=FleetRegistry.Donated(captain);
            }
            catch(Exception ex) {reply.Result=FleetDock.Problem(ex);}
            peer.Send(reply,Channel.Reliable);
        }
        private static FleetResult Commission(Player player,GreycapeBase port,FleetRequest req)
        {
            FleetQuote quote;
            var result=FleetDock.Quote(player,port,SubmarineSpecs.All[req.Hull-1].Key,out quote);
            if(result!=FleetResult.Ready) return result;
            if(req.Counts==null || req.Counts.Length!=quote.Catalog.Lines.Count || req.Layout!=quote.Catalog.Layout) return FleetResult.Changed;
            for(int i=0;i<req.Counts.Length;i++) if(!quote.SetQuantity(i,req.Counts[i])) return FleetResult.Changed;
            if(quote.Total!=req.QuotedTotal) return FleetResult.Changed;
            quote.ForwardPatrol=req.Forward;
            return FleetDock.Buy(quote);
        }
    }

    public sealed partial class HarborFleetMenu
    {
        private RecoveryState remoteRecovery;
        private bool takingRemoteHelm;
        private uint nextRemoteTicket, remoteTicket, remoteVessel;
        private float remoteDeadline, remoteFunding;
        private void RequestFleet(FleetAction action)
        {
            if(remoteTicket!=0 || remoteVessel!=0) return;
            var network=HelmStation.Instance.Network;
            if(!network.FleetSupported()) return;
            if(++nextRemoteTicket==0) nextRemoteTicket++;
            var req=new FleetRequest {Ticket=nextRemoteTicket,Action=action,Port=selectedPort ? selectedPort.Native.NetId : 0};
            if(action==FleetAction.Buy)
            {
                req.Hull=HelmNetwork.HullIndex(quote.Hull);req.Forward=quote.ForwardPatrol;
                req.QuotedTotal=quote.Total;req.Layout=quote.Catalog.Layout;
                req.Counts=new ushort[quote.Catalog.Lines.Count];
                for(int i=0;i<req.Counts.Length;i++) req.Counts[i]=(ushort)quote.Quantity(i);
            }
            remoteTicket=req.Ticket;remoteDeadline=Time.unscaledTime+10;
            network.SendFleet(req);
        }
        internal void ReceiveFleet(FleetReply reply)
        {
            if(!PanelOpen || remoteTicket==0 || reply.Ticket!=remoteTicket) return;
            takingRemoteHelm = false;
            remoteTicket=0; remoteFunding=reply.Donated;
            owned=reply.Hull>0 && reply.Hull<=SubmarineSpecs.All.Count ?
                new FleetRecord {Hull=SubmarineSpecs.All[reply.Hull-1].Key} : null;
            if(owned!=null) ResetQuote();
            status=Message(reply.Result);
            remoteRecovery=(RecoveryState)reply.Recovery;
            remoteVessel=reply.Result==FleetResult.Boarded || reply.Result==FleetResult.Bought ? reply.Vessel : 0; remoteDeadline=Time.unscaledTime+12;
        }
        internal static bool BoardConfirmed(uint requestedVessel, bool helmActive, uint helmVessel)
        {
            return requestedVessel != 0 && helmActive && requestedVessel == helmVessel;
        }

        private void UpdateRemote()
        {
            if(remoteTicket==0 && remoteVessel==0) return;
            var helm = HelmStation.Instance;
            if (BoardConfirmed(remoteVessel, helm && helm.Active, helm && helm.Boat && helm.Boat.Ship ? helm.Boat.Ship.NetId : 0))
            {
                Close();
                return;
            }
            if (takingRemoteHelm && helm && !helm.Network.Pending)
            {
                remoteVessel = 0;
                takingRemoteHelm = false;
                status = string.IsNullOrEmpty(helm.Notice) ? Message(FleetResult.SeatBusy) : helm.Notice;
                return;
            }
            if(Time.unscaledTime>=remoteDeadline)
            {
                takingRemoteHelm = false;
                remoteTicket=remoteVessel=0;
                status=T("船籍同步超时，请刷新或按 H 接管。","Shipyard timed out. Refresh or press H to take the helm.");
                return;
            }
            if(remoteVessel==0 || takingRemoteHelm || !helm) return;
            foreach(var boat in SubmarineRegistry.All)
            {
                if(!boat || !boat.Ship || boat.Ship.NetId!=remoteVessel || !boat.Ready) continue;
                takingRemoteHelm = helm.Take(boat);
                if (!takingRemoteHelm)
                {
                    remoteVessel = 0;
                    status = Message(FleetResult.SeatBusy);
                }
                return;
            }
        }
    }
}
