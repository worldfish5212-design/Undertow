using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Chat;
using NuclearOption.ModdingApi;
using NuclearOption.Networking;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    /// <summary>Host-owned, exclusive helm seats. Mirage supplies the authenticated sender and the live ship's NetId.</summary>
    internal sealed partial class HelmNetwork
    {
        // Core 0.0.35 peers only. WeaponMount precedes Faction in the shared IndexLookup.
        // The four new packs shift every Faction index by +4 versus 0.0.34.
        internal const byte ProtocolVersion = 35;
        private const string Capability = "uthelm35";
        internal const float Timeout = 6f;
        private const float SendInterval = 0.125f;
        private const float Heartbeat = 0.75f;
        internal const float CommsGrace = 4 * Heartbeat;

        private sealed class Seat
        {
            internal string OwnerKey;
            internal Player Captain;
            internal SubmarinePlatform Boat;
            internal uint Id, Ticket;
            internal bool Extended;
            internal float LastSeen;
            internal uint LastChartOrder, LastReload, LastBoss;
            internal double NextChartAction, NextChartPoll;
        }

        private readonly HelmStation station;
        private readonly Dictionary<INetworkPlayer, Seat> seats = new Dictionary<INetworkPlayer, Seat>();
        private readonly List<INetworkPlayer> expired = new List<INetworkPlayer>();
        private NetworkClient client;
        private NetworkServer server;
        private MessageHandler clientHandler, serverHandler;
        private bool serializers, advertised;
        private float retryAfter;
        private uint counter, ticket, boatId;
        private SubmarinePlatform requested;
        private CameraBaseState previousCamera;
        private float lastReply, nextSend, lastSend;
        private HelmOrders lastOrders;
        internal HelmReplyV2 State { get; private set; }
        internal bool Remote { get; private set; }
        internal bool Pending { get { return ticket != 0 && !Remote; } }

        internal HelmNetwork(HelmStation station) { this.station = station; }

        internal bool Supported()
        {
            ChatCommandDescriptor descriptor;
            return client != null && client.IsConnected && clientHandler != null &&
                ChatCommandManager.i != null && ChatCommandManager.i.TryGetModServerCommandDescriptor(Capability, out descriptor);
        }

        internal void Tick()
        {
            if (Time.unscaledTime < retryAfter) return;
            try
            {
                bool inMatch = GameManager.gameState == GameState.Multiplayer;
                NetworkManagerNuclearOption net = inMatch && NetworkManagerNuclearOption.IsLoaded ? NetworkManagerNuclearOption.i : null;
                server = net != null && net.Server != null && net.Server.Active ? net.Server : null;
                client = net != null && server == null && net.Client != null && net.Client.IsConnected ? net.Client : null;
                BindHandlers();
                TickBuoyRacks();
                TickBuoyBursts();
                PollMasts();
                PublishSea();
                if (seats.Count != 0) ValidateSeats();
                SyncOccupancy();
                if (server != null || GameManager.gameState == GameState.SinglePlayer) DisconnectRecovery.TickServer(Time.unscaledTime);
                if (ticket == 0) return;
                if (Remote && requested) requested.ExpireRemoteComms(Time.unscaledTime);
                PollChart();
                bool invalidSeat = requested == null || requested.Ship == null || requested.Ship.disabled || requested.Ship.LocalSim;
                bool expiredRequest = Time.unscaledTime - lastReply >= Timeout;
                if (client == null || invalidSeat ||
                    expiredRequest || (Pending && !CanEnter()))
                {
                    CloseClient(false);
                    station.Say("远程艇长台已断开", "Remote helm disconnected", 4f);
                }
            }
            catch (Exception ex)
            {
                retryAfter = Time.unscaledTime + 2f;
                // A scene or transport can go away between these calls. Release any captured input and rebind
                // from the current network manager on the next attempt.
                try { Dispose(); }
                finally { clientHandler = serverHandler = null; }
                UndertowPlugin.Log.LogError("Undertow: remote helm session reset: " + ex);
            }
        }

        private static void RegisterBuoyRackMessage()
        {
            MessagePacker.RegisterMessage<BuoyRackSyncMessage>();
            Writer<BuoyRackSyncMessage>.Write = BuoyRackSyncMessage.Write;
            Reader<BuoyRackSyncMessage>.Read = BuoyRackSyncMessage.Read;
        }

        private void BindRackServer(MessageHandler handler)
        {
            if (serverHandler != null) serverHandler.UnregisterHandler<BuoyRackSyncMessage>();
            rackPeers.Clear();
            if (handler != null) handler.RegisterHandler<BuoyRackSyncMessage>(ReceiveBuoyRackRequest, false);
        }

        private void BindRackClient(MessageHandler handler)
        {
            if (clientHandler != null) clientHandler.UnregisterHandler<BuoyRackSyncMessage>();
            pendingRacks.Clear();
            rackRequested = false;
            if (handler != null) handler.RegisterHandler<BuoyRackSyncMessage>(ReceiveBuoyRackSync, false);
        }

        private void BindHandlers()
        {
            MessageHandler sh = server != null ? server.MessageHandler : null;
            MessageHandler ch = client != null ? client.MessageHandler : null;
            if (sh == serverHandler && ch == clientHandler) return;

            if (!serializers && (sh != null || ch != null))
            {
                MessagePacker.RegisterMessage<HelmRequestV2>();
                MessagePacker.RegisterMessage<HelmReplyV2>();
                MessagePacker.RegisterMessage<HelmOccupancy>();
                Writer<HelmOccupancy>.Write = HelmOccupancy.Write;
                Reader<HelmOccupancy>.Read = HelmOccupancy.Read;
                Writer<HelmRequestV2>.Write = HelmRequestV2.Write;
                Reader<HelmRequestV2>.Read = HelmRequestV2.Read;
                Writer<HelmReplyV2>.Write = HelmReplyV2.Write;
                Reader<HelmReplyV2>.Read = HelmReplyV2.Read;
                RegisterFleetMessages();
                RegisterBoss();
                RegisterSea();
                RegisterBuoyRackMessage();
                serializers = true;
            }
            if (sh != serverHandler)
            {
                bursts.Clear();
                DropAllSeats();
                if (serverHandler != null)
                {
                    serverHandler.UnregisterHandler<HelmRequestV2>();
                    serverHandler.UnregisterHandler<MastSignal>();
                    serverHandler.UnregisterHandler<AirDatum>();
                    serverHandler.UnregisterHandler<ChartOrder>();
                    serverHandler.UnregisterHandler<FleetRequest>();
                    serverHandler.UnregisterHandler<StrategicReloadRequest>();
                    serverHandler.UnregisterHandler<AirReleaseRequest>();
                    serverHandler.UnregisterHandler<BuoyDropRequest>();
                    serverHandler.UnregisterHandler<SubmarineWireOrder>();
                }
                mastPeers.Clear();
                BindRackServer(sh);
                BindBossServer(sh);
                serverHandler = sh;
                if (sh != null)
                {
                    sh.RegisterHandler<MastSignal>(SubscribeMasts,false);
                    sh.RegisterHandler<AirDatum>(ReceiveDatum,false);
                    sh.RegisterHandler<ChartOrder>(ReceiveChartOrder,false);
                    sh.RegisterHandler<FleetRequest>(ReceiveFleetRequest,false);
                    sh.RegisterHandler<StrategicReloadRequest>(ReceiveStrategicReloadRequest, false);
                    sh.RegisterHandler<AirReleaseRequest>(ReceiveAirReleaseRequest, false);
                    sh.RegisterHandler<BuoyDropRequest>(ReceiveBuoyDropRequest, false);
                    sh.RegisterHandler<SubmarineWireOrder>(ReceiveSubmarineWireOrder, false);
                    if (!fleetAdvertised) fleetAdvertised=ChatCommands.RegisterServerCommand(FleetCapability,"Undertow session shipyard",
                        new ChatCommandCallback(Help),new ChatCommandArgument[0],PermissionLevel.Player,new string[0]);
                    sh.RegisterHandler<HelmRequestV2>(ReceiveOrder, false);
                    if (!advertised)
                    {
                        advertised = ChatCommands.RegisterServerCommand(Capability, "Undertow remote helm controls",
                            new ChatCommandCallback(Help), new ChatCommandArgument[0], PermissionLevel.Player, new string[0]);
                        if (!advertised) throw new InvalidOperationException("Cannot register /" + Capability);
                    }
                }
            }
            if (ch != clientHandler)
            {
                roster.Clear();
                CloseClient(false);
                buoyPending = airPending = pendingReload = 0;
                if (clientHandler != null)
                {
                    clientHandler.UnregisterHandler<HelmReplyV2>();
                    clientHandler.UnregisterHandler<HelmOccupancy>();
                    clientHandler.UnregisterHandler<WireAlarm>();
                    clientHandler.UnregisterHandler<MastSignal>();
                    clientHandler.UnregisterHandler<AirDatum>();
                    clientHandler.UnregisterHandler<ChartPage>();
                    clientHandler.UnregisterHandler<FleetReply>();
                    clientHandler.UnregisterHandler<StrategicReloadReply>();
                    clientHandler.UnregisterHandler<AirReleaseReply>();
                    clientHandler.UnregisterHandler<BuoyDropReply>();
                    clientHandler.UnregisterHandler<WireGuideState>();
                }
                BindRackClient(ch);
                BindSea(ch);
                BindBossClient(ch);
                clientHandler = ch;
                if (ch != null)
                {
                    ch.RegisterHandler<HelmOccupancy>(ReceiveOccupancy, false);
                    ch.RegisterHandler<HelmReplyV2>(ReceiveReply, false);
                    ch.RegisterHandler<WireAlarm>(ReceiveWireAlarm, false);
                    ch.RegisterHandler<MastSignal>(ReceiveMast, false);
                    ch.RegisterHandler<AirDatum>(DisplayDatum, false);
                    ch.RegisterHandler<ChartPage>(ReceiveChartPage, false);
                    ch.RegisterHandler<FleetReply>(ReceiveFleetReply, false);
                    ch.RegisterHandler<StrategicReloadReply>(ReceiveStrategicReloadReply, false);
                    ch.RegisterHandler<AirReleaseReply>(ReceiveAirReleaseReply, false);
                    ch.RegisterHandler<BuoyDropReply>(ReceiveBuoyDropReply, false);
                    ch.RegisterHandler<WireGuideState>(ReceiveWireGuideState, false);
                }
            }
        }

        private static ChatCommandResult Help(ChatCommandRequest _)
        {
            return ChatCommandResult.Ok("Undertow: use the Take Helm key (default H) to request an available friendly submarine.");
        }

        internal bool Request(SubmarinePlatform boat)
        {
            if (!station.CanTake(boat) || ticket != 0 || boat.Ship.NetId == 0 || !Supported()) return false;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            Aircraft flying;
            if (csm == null || (GameManager.GetLocalAircraft(out flying) && flying != null)) return false;
            previousCamera = csm.currentState;
            requested = boat;
            boatId = boat.Ship.NetId;
            if (++counter == 0) counter++;
            ticket = counter;
            lastReply = Time.unscaledTime;
            Send(HelmRequestKind.Take, new HelmOrders());
            station.Say("正在请求艇长台…", "Requesting the helm…", 3f);
            return true;
        }

        private bool CanEnter()
        {
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            Aircraft flying;
            FactionHQ hq;
            return csm != null && csm.currentState == previousCamera && requested != null && requested.Ship != null &&
                GameManager.GetLocalHQ(out hq) && hq != null && requested.Ship.NetworkHQ == hq &&
                (!GameManager.GetLocalAircraft(out flying) || flying == null);
        }

        private void Send(HelmRequestKind kind, HelmOrders orders)
        {
            client.Send(new HelmRequestV2 { Kind = kind, Boat = boatId, Ticket = ticket, Orders = orders,
                Extended = true, Acknowledged = Remote && requested ? requested.VlfSequence : 0 }, Channel.Reliable);
        }

        internal static bool HeartbeatDue(float now, float lastSend)
        {
            return now - lastSend >= Heartbeat;
        }

        internal void Flush()
        {
            float now = Time.unscaledTime;
            if (!Remote || now < nextSend || requested == null) return;
            HelmOrders orders = HelmOrders.From(requested);
            nextSend = now + SendInterval;
            if (orders.Bell == lastOrders.Bell && orders.Modes == lastOrders.Modes &&
                orders.Rudder == lastOrders.Rudder && orders.Depth == lastOrders.Depth && !HeartbeatDue(now, lastSend)) return;
            Send(HelmRequestKind.Steer, orders);
            lastOrders = orders;
            lastSend = now;
        }

        internal void Cancel() { CloseClient(true); }

        internal void CloseClient(bool send)
        {
            if (ticket == 0) return;
            try
            {
                if (send && client != null && client.IsConnected) Send(HelmRequestKind.Leave, new HelmOrders());
            }
            finally
            {
                bool active = Remote;
                Remote = false;
                RemoteWires = new WireGuideItem[0]; SelectedRemoteWire = 0; receivingChart = false;
                remoteChart=null; pendingRows.Clear(); nextChart=0f; heardPings=-1; ChartActive=false;
                pendingReload = 0;
                if (active && requested) requested.ResetRemoteCommsState();
                State = default(HelmReplyV2);
                ticket = 0;
                requested = null;
                previousCamera = null;
                if (active && station.Active) station.Leave(true);
            }
        }

        internal static bool ValidHelmReply(HelmReplyV2 reply)
        {
            return HelmNetworkAudit.Finite(reply.Limit) && HelmNetworkAudit.Finite(reply.Speed) &&
                HelmNetworkAudit.Finite(reply.StrategicSpeed) && HelmNetworkAudit.Finite(reply.Periscope) &&
                HelmNetworkAudit.Finite(reply.Working) && HelmNetworkAudit.Finite(reply.Crush) && HelmNetworkAudit.Finite(reply.Draft) &&
                (reply.Kind != HelmReplyKind.Granted || reply.Orders.Valid(reply.Crush));
        }

        internal static double NetTime(NetworkWorld world)
        {
            return world != null && world.Time != null ? world.Time.Time : double.NaN;
        }

        private void ReceiveReply(INetworkPlayer sender, HelmReplyV2 reply)
        {
            if (client == null || !ReferenceEquals(client.Player, sender) || ticket == 0 ||
                ticket != reply.Ticket || boatId != reply.Boat) return;
            if (!ValidHelmReply(reply)) return;
            if (Remote && (reply.Kind == HelmReplyKind.Granted || reply.Kind == HelmReplyKind.Busy || reply.Kind == HelmReplyKind.RankRequired)) return;
            if ((reply.Kind == HelmReplyKind.Granted || reply.Kind == HelmReplyKind.Updated) && !reply.Extended) return;
            NetworkWorld world = client.World;
            double currentNetTime = NetTime(world);
            // Before the first RTT sample the offset is unknown. Fail closed if neither clock is usable.
            float oneWayLatencySec = world != null && world.Time != null && world.Time.Rtt > 0
                ? (float)(world.Time.Rtt * .5) : float.PositiveInfinity;
            if (float.IsInfinity(oneWayLatencySec)) currentNetTime = double.NaN;
            lastReply = Time.unscaledTime;
            if (reply.Kind == HelmReplyKind.Granted && Pending && CanEnter())
            {
                // Client-only crews may have no locally simulated carrier to register their map side.
                var driver = Acoustics.AcousticDriver.Instance;
                if (driver) driver.SideFor(requested.Ship.NetworkHQ);
                requested.ResetRemoteCommsState();
                requested.ApplyRemoteCommsState(reply.Comms, Time.unscaledTime, currentNetTime, oneWayLatencySec);
                State = reply;
                Remote = true;
                reply.Orders.Apply(requested);
                lastOrders = reply.Orders;
                lastSend = nextSend = 0f;
                if (!station.Enter(requested, reply.Periscope, reply.Working))
                {
                    CloseClient(true);
                    station.Say("艇长台不可用", "The helm is unavailable", 4f);
                }
            }
            else if (reply.Kind == HelmReplyKind.Updated && Remote)
            {
                HelmReplyV2 state = State;
                if (requested) requested.ApplyRemoteCommsState(reply.Comms, Time.unscaledTime, currentNetTime, oneWayLatencySec);
                state.Comms = reply.Comms;
                state.Limit = reply.Limit;
                state.Speed = reply.Speed;
                state.Inventory = reply.Inventory;
                state.StrategicCapacity = reply.StrategicCapacity;
                state.StrategicTotal = reply.StrategicTotal;
                state.StrategicReady = reply.StrategicReady;
                state.StrategicBusy = reply.StrategicBusy;
                state.StrategicSpeed = reply.StrategicSpeed;
                State = state;
            }
            else
            {
                var denied = requested;
                CloseClient(false);
                if (reply.Kind == HelmReplyKind.RankRequired && denied) station.RankNotice(HelmAccess.RequiredRank(denied.Spec));
                else if (reply.Kind == HelmReplyKind.Busy) station.BusyNotice(denied);
                else station.Say("艇长台不可用", "The helm is unavailable", 4f);
            }
        }

        private static bool Eligible(INetworkPlayer peer, Player player, SubmarinePlatform boat)
        {
            return peer.IsConnected && peer.IsAuthenticated && peer.SceneIsReady && player != null &&
                player.Aircraft == null && !player.AircraftSpawnPending && player.HQ != null &&
                boat != null && boat.Ready && boat.Spec != null && boat.Ship != null && !boat.Ship.disabled &&
                boat.Ship.LocalSim && player.HQ == boat.Ship.NetworkHQ && MayBoard(player,boat);
        }

        internal static bool MayBoard(Player player,SubmarinePlatform boat)
        {
            var owned=boat.GetComponent<Undertow.Stores.FleetVessel>();
            return owned ? owned.Allows(player) : !Undertow.Stores.FleetVessel.IsPrivate(boat.Ship.NetworkUniqueName);
        }

        private void ReceiveOrder(INetworkPlayer peer, HelmRequestV2 request)
        {
            if (server == null || !request.Extended || !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady ||
                GameManager.gameState != GameState.Multiplayer || request.Ticket == 0) return;
            Seat seat;
            seats.TryGetValue(peer, out seat);
            if (request.Kind == HelmRequestKind.Leave)
            {
                if (Matches(seat, request)) Drop(peer, seat);
                return;
            }
            Player player;
            if (!PlayerHelper.TryGetPlayer(peer, out player)) return;
            if (request.Kind == HelmRequestKind.Take)
            {
                NetworkIdentity identity;
                SubmarinePlatform boat = server.World.TryGetIdentity(request.Boat, out identity) && identity != null
                    ? SubmarineRegistry.PlatformOf(identity.GetComponent<Ship>()) : null;
                HelmReplyKind result = Eligible(peer, player, boat)
                    ? TakeSeat(peer, player, boat, request) : HelmReplyKind.Unavailable;
                Reply(peer, request, result, result == HelmReplyKind.Granted ? boat : null);
                return;
            }
            if (request.Kind != HelmRequestKind.Steer || !Matches(seat, request)) return;
            if (seat.Captain != player || !SeatValid(peer, seat) || !request.Orders.Valid(seat.Boat.Spec.CrushDepth))
            {
                if (RecoverInvalidSeat(seat)) DisconnectRecovery.NotifyDisconnected(seat.Boat, seat.OwnerKey);
                Drop(peer, seat);
                Reply(peer, request, HelmReplyKind.Ended, null);
                return;
            }
            request.Orders.Apply(seat.Boat);
            seat.LastSeen = Time.unscaledTime;
            Reply(peer, request, HelmReplyKind.Updated, seat.Boat);
        }

        // Called on the server after resolving the sender and verifying HQ and private ownership.
        // Check the destination first, so an unsuccessful switch preserves the old seat.
        private HelmReplyKind TakeSeat(INetworkPlayer peer, Player player, SubmarinePlatform boat, HelmRequestV2 request)
        {
            Seat prior;
            seats.TryGetValue(peer, out prior);
            bool own = prior != null && prior.Boat == boat && prior.Captain == player;
            var result = HelmAccess.Decide(boat.Spec, player.PlayerRank,
                station.Boat == boat || (!own && (boat.ManualHelm || SeatFor(boat) != null)));
            if (result != HelmReplyKind.Granted) return result;
            if (own && Matches(prior, request) && boat.ManualHelm)
            {
                prior.LastSeen = Time.unscaledTime;
                return result;
            }
            if (prior != null) Drop(peer, prior);
            string owner = FleetRegistry.OwnerKey(player);
            HelmStation.StartManual(boat);
            seats.Add(peer, new Seat { OwnerKey = owner, Captain = player, Boat = boat, Id = request.Boat,
                Ticket = request.Ticket, Extended = request.Extended, LastSeen = Time.unscaledTime });
            OccupancyChanged();
            DisconnectRecovery.NotifyManned(boat, owner);
            return result;
        }

        private Seat SeatFor(SubmarinePlatform boat)
        {
            foreach (var seat in seats.Values) if (seat.Boat == boat) return seat;
            return null;
        }

        private readonly Dictionary<uint,string> roster = new Dictionary<uint,string>();
        private FactionHQ rosterSide;
        private float nextOccupancy;
        internal void OccupancyChanged() { nextOccupancy = 0; }

        private static string CaptainName(Player player)
        {
            return HelmOccupancy.Clean(player ? player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard) : null);
        }

        internal bool TryGetOccupant(SubmarinePlatform boat, out string captainName, out bool isSelf)
        {
            isSelf = false;
            captainName = null;
            if (!boat || !boat.Ship) return false;
            if (station.Active && station.Boat == boat)
            {
                Player local;
                GameManager.GetLocalPlayer(out local);
                captainName = CaptainName(local);
                isSelf = true;
                return true;
            }
            if (!boat.Ship.LocalSim)
            {
                FactionHQ side;
                return GameManager.GetLocalHQ(out side) && side && side == rosterSide && side == boat.Ship.NetworkHQ &&
                    roster.TryGetValue(boat.Ship.NetId, out captainName);
            }
            Seat seat = SeatFor(boat);
            if (seat != null) captainName = CaptainName(seat.Captain);
            else if (boat.ManualHelm) captainName = "—";
            return captainName != null;
        }

        internal static bool VisibleSeat(object recipient, object owner, object captain)
        {
            return recipient != null && ReferenceEquals(recipient, owner) && ReferenceEquals(owner, captain);
        }

        private static void AppendSeat(List<HelmOccupancy.Entry> rows, FactionHQ side, SubmarinePlatform boat, Player captain)
        {
            if (!boat || !boat.Ship || boat.Ship.disabled || !captain || !side ||
                !VisibleSeat(side, boat.Ship.NetworkHQ, captain.HQ) || boat.Ship.NetId == 0 || rows.Count >= HelmOccupancy.MaxSeats) return;
            rows.Add(new HelmOccupancy.Entry { Boat = boat.Ship.NetId, Captain = CaptainName(captain) });
        }

        internal HelmOccupancy OccupancyFor(FactionHQ side)
        {
            var rows = new List<HelmOccupancy.Entry>();
            Player local;
            if (station.Active && GameManager.GetLocalPlayer(out local)) AppendSeat(rows, side, station.Boat, local);
            foreach (var seat in seats.Values) AppendSeat(rows, side, seat.Boat, seat.Captain);
            return new HelmOccupancy { Rows = rows.ToArray() };
        }

        // Coalesce changes at the next Tick, including a switch or multiple disconnects in one frame.
        // Periodic full snapshots cover new peers, faction changes and chooser opens without client polling.
        private void SyncOccupancy()
        {
            if (server == null || Time.unscaledTime < nextOccupancy) return;
            nextOccupancy = Time.unscaledTime + 1f;
            var snapshots = new Dictionary<FactionHQ, HelmOccupancy>();
            foreach (var peer in server.AuthenticatedPlayers)
            {
                Player recipient;
                if (!RackPeerReady(peer) || !PlayerHelper.TryGetPlayer(peer, out recipient) || !recipient || !recipient.HQ) continue;
                HelmOccupancy message;
                if (!snapshots.TryGetValue(recipient.HQ, out message))
                    snapshots[recipient.HQ] = message = OccupancyFor(recipient.HQ);
                try { peer.Send(message, Channel.Reliable); }
                catch (Exception ex) { UndertowPlugin.Log.LogWarning("Helm roster unavailable: " + ex.Message); }
            }
        }

        private void ReceiveOccupancy(INetworkPlayer sender, HelmOccupancy message)
        {
            if (client == null || !ReferenceEquals(client.Player, sender)) return;
            roster.Clear();
            if (!GameManager.GetLocalHQ(out rosterSide) || !rosterSide) return;
            foreach (var entry in message.Rows) roster[entry.Boat] = entry.Captain;
        }

        private static bool Matches(Seat seat, HelmRequestV2 request)
        {
            return seat != null && seat.Ticket == request.Ticket && seat.Id == request.Boat;
        }

        private static bool SeatValid(INetworkPlayer peer, Seat seat)
        {
            return Time.unscaledTime - seat.LastSeen < Timeout && Eligible(peer, seat.Captain, seat.Boat) &&
                seat.Boat.ManualHelm && seat.Boat.Ship.NetId == seat.Id && seat.Captain.Identity == peer.Identity;
        }

        private void Reply(INetworkPlayer peer, HelmRequestV2 request, HelmReplyKind kind, SubmarinePlatform boat)
        {
            HelmReplyV2 reply = new HelmReplyV2 { Kind = kind, Boat = request.Boat, Ticket = request.Ticket };
            if (kind == HelmReplyKind.Granted)
            {
                reply.Orders = HelmOrders.From(boat);
                reply.Crush = boat.Spec.CrushDepth;
                reply.Periscope = boat.Spec.PeriscopeDepth;
                reply.Working = boat.Spec.WorkingDepth;
                reply.Draft = boat.SurfacedDraft;
            }
            if (boat != null)
            {
                reply.Extended = true;
                reply.Comms = HelmComms.From(boat, request.Acknowledged, Time.time, NetTime(server.World));
                if (boat.PayloadBay != null)
                {
                    reply.StrategicCapacity = (byte)boat.PayloadBay.ConfiguredCapacity;
                    reply.StrategicTotal = (byte)boat.PayloadBay.CurrentTotalCount;
                    reply.StrategicReady = boat.PayloadBay.Unlocked;
                    reply.StrategicBusy = boat.PayloadBay.AnySlotReloading;
                    reply.StrategicSpeed = HarborStation.HorizontalKnots(boat);
                }
                reply.Limit = boat.MaxOrderDepth();
                reply.Speed = boat.SpeedKnots;
                reply.Inventory = StoreSnapshot.From(boat.Stores);
            }
            peer.Send(reply, Channel.Reliable);
        }

        private static bool RecoverInvalidSeat(Seat seat)
        {
            var ship = seat.Boat ? seat.Boat.Ship : null;
            return DisconnectRecovery.ShouldTriggerDisconnectRecovery(false,
                ship && !ship.disabled && !ship.Networkdisabled && ship.NetworkunitState != Unit.UnitState.Destroyed,
                seat.Captain && seat.Captain.Aircraft);
        }

        private void ValidateSeats()
        {
            expired.Clear();
            foreach (KeyValuePair<INetworkPlayer, Seat> entry in seats)
                if (!SeatValid(entry.Key, entry.Value)) expired.Add(entry.Key);
            foreach (INetworkPlayer peer in expired)
            {
                Seat seat = seats[peer];
                if (RecoverInvalidSeat(seat))
                    DisconnectRecovery.NotifyDisconnected(seat.Boat, seat.OwnerKey);
                Drop(peer, seat);
                if (peer.IsConnected && peer.IsAuthenticated && peer.SceneIsReady) Reply(peer, new HelmRequestV2 { Boat = seat.Id, Ticket = seat.Ticket }, HelmReplyKind.Ended, null);
            }
        }

        private void Drop(INetworkPlayer peer, Seat seat)
        {
            seats.Remove(peer);
            OccupancyChanged();
            if (seat.Boat != null && seat.Boat.Ship != null) seat.Boat.SetManualHelm(false);
        }

        private void DropAllSeats()
        {
            foreach (Seat seat in seats.Values)
            {
                if (seat.Boat == null || seat.Boat.Ship == null) continue;
                if (GameManager.gameState == GameState.Multiplayer && seat.Boat.gameObject.scene.isLoaded && RecoverInvalidSeat(seat))
                    DisconnectRecovery.NotifyDisconnected(seat.Boat, seat.OwnerKey);
                seat.Boat.SetManualHelm(false);
            }
            seats.Clear();
            OccupancyChanged();
        }

        internal void Dispose()
        {
            roster.Clear();
            BindRackClient(null);
            BindRackServer(null);
            BindBossServer(null);
            BindSea(null);
            BindBossClient(null);
            bursts.Clear();
            buoyPending = airPending = pendingReload = 0;
            CloseClient(false);
            DropAllSeats();
            if (clientHandler != null)
            {
                clientHandler.UnregisterHandler<HelmReplyV2>();
                clientHandler.UnregisterHandler<HelmOccupancy>();
                clientHandler.UnregisterHandler<WireAlarm>();
                clientHandler.UnregisterHandler<MastSignal>();
                clientHandler.UnregisterHandler<AirDatum>();
                clientHandler.UnregisterHandler<ChartPage>();
                clientHandler.UnregisterHandler<FleetReply>();
                clientHandler.UnregisterHandler<StrategicReloadReply>();
                clientHandler.UnregisterHandler<AirReleaseReply>();
                clientHandler.UnregisterHandler<BuoyDropReply>();
                clientHandler.UnregisterHandler<WireGuideState>();
            }
            if (serverHandler != null)
            {
                serverHandler.UnregisterHandler<HelmRequestV2>();
                serverHandler.UnregisterHandler<MastSignal>();
                serverHandler.UnregisterHandler<AirDatum>();
                serverHandler.UnregisterHandler<ChartOrder>();
                serverHandler.UnregisterHandler<FleetRequest>();
                serverHandler.UnregisterHandler<StrategicReloadRequest>();
                serverHandler.UnregisterHandler<AirReleaseRequest>();
                serverHandler.UnregisterHandler<BuoyDropRequest>();
                serverHandler.UnregisterHandler<SubmarineWireOrder>();
            }
            if(fleetAdvertised) ChatCommands.UnregisterServerCommand(FleetCapability);
            fleetAdvertised=false;
            if (advertised) ChatCommands.UnregisterServerCommand(Capability);
            clientHandler = serverHandler = null;
            advertised = false;
        }
    }
}
