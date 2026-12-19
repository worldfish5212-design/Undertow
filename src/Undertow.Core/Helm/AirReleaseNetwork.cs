using System;
using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Display;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using Undertow.Content;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    internal struct BuoyDropRequest
    {
        internal uint Ticket, AircraftId;
        internal byte Count, BuoyType, DepthIndex;

        internal static void Write(NetworkWriter w, BuoyDropRequest m)
        {
            w.WriteUInt32(m.Ticket);
            w.WriteUInt32(m.AircraftId);
            w.WriteByte(m.Count);
            w.WriteByte(m.BuoyType);
            w.WriteByte(m.DepthIndex);
        }

        internal static BuoyDropRequest Read(NetworkReader r)
        {
            return new BuoyDropRequest
            {
                Ticket = r.ReadUInt32(),
                AircraftId = r.ReadUInt32(),
                Count = r.ReadByte(),
                BuoyType = r.ReadByte(),
                DepthIndex = r.ReadByte()
            };
        }
    }

    internal struct BuoyRackSyncMessage
    {
        internal uint AircraftId;
        internal byte Passive, Active, Bt, DepthIndex;
        internal sbyte FiredCell;

        internal static void Write(NetworkWriter w, BuoyRackSyncMessage m)
        {
            w.WriteUInt32(m.AircraftId);
            w.WriteByte(m.Passive);
            w.WriteByte(m.Active);
            w.WriteByte(m.Bt);
            w.WriteByte(unchecked((byte)m.FiredCell));
            w.WriteByte(m.DepthIndex);
        }

        internal static BuoyRackSyncMessage Read(NetworkReader r)
        {
            return new BuoyRackSyncMessage
            {
                AircraftId = r.ReadUInt32(), Passive = r.ReadByte(), Active = r.ReadByte(),
                Bt = r.ReadByte(), FiredCell = unchecked((sbyte)r.ReadByte()), DepthIndex = r.ReadByte()
            };
        }
    }

    internal struct BuoyDropReply
    {
        internal uint Ticket, AircraftId;
        internal byte Dropped, Remaining;
        internal bool Accepted;
        internal string Zh, En;

        internal static void Write(NetworkWriter w, BuoyDropReply m)
        {
            w.WriteUInt32(m.Ticket);
            w.WriteUInt32(m.AircraftId);
            w.WriteByte(m.Dropped);
            w.WriteByte(m.Remaining);
            w.WriteByte((byte)(m.Accepted ? 1 : 0));
            ChartText.Write(w, m.Zh);
            ChartText.Write(w, m.En);
        }

        internal static BuoyDropReply Read(NetworkReader r)
        {
            return new BuoyDropReply
            {
                Ticket = r.ReadUInt32(),
                AircraftId = r.ReadUInt32(),
                Dropped = r.ReadByte(),
                Remaining = r.ReadByte(),
                Accepted = r.ReadByte() == 1,
                Zh = ChartText.Read(r),
                En = ChartText.Read(r)
            };
        }
    }

    internal struct AirReleaseRequest
    {
        internal uint Ticket;
        internal uint AircraftId;
        internal byte Station;
        internal string Model;
        internal int TrackId;
        internal byte Flags;
        internal bool HasGoal { get { return (Flags&1)!=0; } set { Flags=(byte)((Flags&2)|(value?1:0)); } }
        internal bool Snake { get { return (Flags&2)!=0; } set { Flags=(byte)((Flags&1)|(value?2:0)); } }
        internal float GoalX;
        internal float GoalZ;

        internal static void Write(NetworkWriter w, AirReleaseRequest m)
        {
            w.WriteUInt32(m.Ticket);
            w.WriteUInt32(m.AircraftId);
            w.WriteByte(m.Station);
            ChartText.Write(w, m.Model);
            w.WriteInt32(m.TrackId);
            w.WriteByte(m.Flags);
            w.WriteSingle(m.GoalX);
            w.WriteSingle(m.GoalZ);
        }

        internal static AirReleaseRequest Read(NetworkReader r)
        {
            return new AirReleaseRequest
            {
                Ticket = r.ReadUInt32(),
                AircraftId = r.ReadUInt32(),
                Station = r.ReadByte(),
                Model = ChartText.Read(r),
                TrackId = r.ReadInt32(),
                Flags = r.ReadByte(),
                GoalX = r.ReadSingle(),
                GoalZ = r.ReadSingle()
            };
        }
    }

    internal struct AirReleaseReply
    {
        internal uint Ticket;
        internal uint AircraftId;
        internal byte Station;
        internal bool Accepted;
        internal string Model;
        internal int Remaining;
        internal string Zh;
        internal string En;

        internal static void Write(NetworkWriter w, AirReleaseReply m)
        {
            w.WriteUInt32(m.Ticket);
            w.WriteUInt32(m.AircraftId);
            w.WriteByte(m.Station);
            w.WriteByte((byte)(m.Accepted ? 1 : 0));
            ChartText.Write(w, m.Model);
            w.WriteInt32(m.Remaining);
            ChartText.Write(w, m.Zh);
            ChartText.Write(w, m.En);
        }

        internal static AirReleaseReply Read(NetworkReader r)
        {
            return new AirReleaseReply
            {
                Ticket = r.ReadUInt32(),
                AircraftId = r.ReadUInt32(),
                Station = r.ReadByte(),
                Accepted = r.ReadByte() == 1,
                Model = ChartText.Read(r),
                Remaining = r.ReadInt32(),
                Zh = ChartText.Read(r),
                En = ChartText.Read(r)
            };
        }
    }

    internal static class HelmNetworkAudit
    {
        internal static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        public const float MaxWorldCoordM = 500000f;
        public static bool ValidWorldCoordinate(float x, float z)
        {
            return Math.Abs(x) <= MaxWorldCoordM && Math.Abs(z) <= MaxWorldCoordM;
        }
        public static bool ValidFiniteNonNegative(float value, float max)
        {
            return !float.IsInfinity(value) && value >= 0f && value <= max;
        }
        public static bool ValidReloadCount(byte count) { return count >= 1 && count <= 4; }
    }

    internal sealed partial class HelmNetwork
    {
        internal enum BuoyStep { Waiting, Drop, Ended }

        internal static BuoyStep NextBuoyStep(bool ready, int stock, int left, float now, float due)
        {
            if (!ready || stock <= 0 || left <= 0) return BuoyStep.Ended;
            return now >= due ? BuoyStep.Drop : BuoyStep.Waiting;
        }

        private sealed class BuoyBurst
        {
            internal INetworkPlayer Peer;
            internal Player Pilot;
            internal Aircraft Plane;
            internal AirKit Kit;
            internal BuoyDropRequest Request;
            internal int Left;
            internal float Next;
        }

        private readonly List<BuoyBurst> bursts = new List<BuoyBurst>();
        private uint buoySerial, buoyPending, buoyAircraft;
        private int buoyShotsLeft;
        private uint controlPending;

        // Count zero is a control, never a release. Share authentication and the replay sequence.
        internal void RequestBuoyControl(Aircraft aircraft, byte action)
        {
            if (!aircraft || !FleetSupported() || action > 2) return;
            if (++buoySerial == 0) ++buoySerial;
            controlPending = buoySerial;
            client.Send(new BuoyDropRequest { Ticket = controlPending, AircraftId = aircraft.NetId,
                Count = 0, BuoyType = action }, Channel.Reliable);
        }
        private float buoyDeadline;

        internal static bool ValidBuoyRequest(byte count, byte type, byte depth)
        {
            return (count == 1 || count == 3) && type <= 2 && depth < BuoyField.Depths.Length;
        }

        internal bool RequestBuoyDrop(Aircraft aircraft, byte count, byte type, byte depth)
        {
            if (!aircraft || !FleetSupported() || !ValidBuoyRequest(count, type, depth) ||
                (buoyPending != 0 && buoyAircraft == aircraft.NetId && Time.unscaledTime < buoyDeadline)) return false;
            if (++buoySerial == 0) ++buoySerial;
            buoyPending = buoySerial;
            buoyAircraft = aircraft.NetId;
            buoyShotsLeft = count;
            buoyDeadline = Time.unscaledTime + Timeout;
            client.Send(new BuoyDropRequest { Ticket = buoyPending, AircraftId = buoyAircraft, Count = count,
                BuoyType = type, DepthIndex = depth }, Channel.Reliable);
            return true;
        }

        private void ReceiveBuoyDropRequest(INetworkPlayer peer, BuoyDropRequest req)
        {
            Player pilot;
            NetworkIdentity identity;
            if (server == null || !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady || req.Ticket == 0 ||
                !PlayerHelper.TryGetPlayer(peer, out pilot) || !pilot ||
                !server.World.TryGetIdentity(req.AircraftId, out identity) || !identity) return;
            var plane = identity.GetComponent<Aircraft>();
            if (!plane || plane.Player != pilot || !pilot.HQ || plane.NetworkHQ != pilot.HQ) return;
            var sequence = plane.GetComponent<AirReleaseSequence>() ?? plane.gameObject.AddComponent<AirReleaseSequence>();
            if (ReferenceEquals(sequence.BuoyPeer, peer) && req.Ticket <= sequence.LastBuoy) return;
            sequence.BuoyPeer = peer;
            sequence.LastBuoy = req.Ticket;
            var d = AcousticDriver.Instance;
            var kit = d ? d.KitOf(plane) : null;
            if(d && plane.definition && plane.definition.jsonKey==VentralBuoyBay.AircraftKey) kit=d.PilotKit(plane);
            if (req.Count == 0)
            {
                if (!plane.IsServer || plane.disabled || kit == null || d.World == null || d.Buoys == null ||
                    req.DepthIndex != 0 || req.BuoyType > 2) return;
                var dip = kit.Dip;
                if (req.BuoyType == 0) {kit.CommandBuoys(d.Buoys, !kit.BuoysPinging);BuoysChanged();}
                else if (dip != null && !plane.IsLanded())
                {
                    string reason;
                    if (req.BuoyType == 2) { if (dip.Down) dip.Active = !dip.Active; }
                    else if (dip.Down) dip.Raise();
                    else dip.Lower(kit.Height, kit.GroundKnots, d.SeaStateAt(kit.X, kit.Z), out reason, kit.WaterDepth);
                }
                byte flags = (byte)((kit.BuoysPinging ? 1 : 0) | (dip != null && dip.Down ? 2 : 0) |
                    (dip != null && dip.Active ? 4 : 0));
                peer.Send(new BuoyDropReply { Ticket = req.Ticket, AircraftId = plane.NetId,
                    Accepted = true, Dropped = 0, Remaining = flags, Zh = "", En = "" }, Channel.Reliable);
                return;
            }
            var burst = new BuoyBurst { Peer = peer, Pilot = pilot, Plane = plane, Kit = kit, Request = req, Left = req.Count };
            bool active = bursts.Exists(delegate(BuoyBurst b) { return b.Plane == plane; });
            if (plane.disabled || plane.IsLanded() || !ValidBuoyRequest(req.Count, req.BuoyType, req.DepthIndex) ||
                kit == null || !plane.definition || req.DepthIndex>=BuoyField.Presets(kit.Spec.Key).Length || active || (req.Count == 3 &&
                !AswStation.CanRotarySalvo(plane.definition.jsonKey, kit.BuoysLeft, false, active)))
            {
                ReplyBuoy(burst, false);
                return;
            }
            if (StepBuoyBurst(burst)) bursts.Add(burst);
        }

        private static void ReplyBuoy(BuoyBurst b, bool dropped)
        {
            int remaining = b.Kit == null ? 0 : b.Kit.BuoysLeft;
            b.Peer.Send(new BuoyDropReply { Ticket = b.Request.Ticket, AircraftId = b.Request.AircraftId,
                Accepted = dropped, Dropped = (byte)(dropped ? 1 : 0), Remaining = (byte)Math.Min(byte.MaxValue, remaining),
                Zh = dropped ? "浮标已投放 · 剩余 " + remaining : "浮标投放已取消",
                En = dropped ? "Buoy away · remaining " + remaining : "Buoy drop unavailable" }, Channel.Reliable);
        }

        private static bool StepBuoyBurst(BuoyBurst b)
        {
            if (!b.Peer.IsConnected || !b.Peer.IsAuthenticated || !b.Peer.SceneIsReady) return false;
            var d = AcousticDriver.Instance;
            bool valid = b.Plane && b.Plane.IsServer && !b.Plane.disabled && b.Pilot && b.Plane.Player == b.Pilot &&
                b.Pilot.Identity == b.Peer.Identity && b.Plane.NetworkHQ == b.Pilot.HQ && !b.Plane.IsLanded() &&
                d && d.World != null && d.Buoys != null && b.Kit == d.KitOf(b.Plane) && b.Kit != null;
            float now = Time.time;
            var step = NextBuoyStep(valid, b.Kit == null ? 0 : b.Kit.Left((BuoyType)b.Request.BuoyType), b.Left, now, b.Next);
            if (step == BuoyStep.Waiting) return true;
            bool dropped = false;
            if (step == BuoyStep.Drop)
            {
                b.Kit.NextType = (BuoyType)b.Request.BuoyType;
                b.Kit.NextDepth = b.Request.DepthIndex;
                dropped = b.Kit.DropBuoyForPilot(d.World, d.Buoys, b.Pilot) != null;
            }
            ReplyBuoy(b, dropped);
            b.Next = now + AswStation.RotarySalvoIntervalSec;
            return dropped && --b.Left > 0 && b.Kit.BuoysLeft > 0;
        }

        private void TickBuoyBursts()
        {
            for (int i = bursts.Count - 1; i >= 0; i--)
                if (!StepBuoyBurst(bursts[i])) bursts.RemoveAt(i);
        }

        private readonly HashSet<INetworkPlayer> rackPeers = new HashSet<INetworkPlayer>();
        private readonly Dictionary<INetworkPlayer, float> rackRequestTimes = new Dictionary<INetworkPlayer, float>();
        private readonly List<INetworkPlayer> staleRackPeers = new List<INetworkPlayer>();
        private struct PendingRack
        {
            internal BuoyRackSyncMessage Message;
            internal float Expires;
        }

        private readonly List<PendingRack> pendingRacks = new List<PendingRack>();
        private float nextRackPoll;
        private bool rackRequested, rackSnapshotReceived;
        private int rackRequestAttempts;
        private float nextRackRequest;
        private readonly HashSet<uint> expiredRackIds = new HashSet<uint>();

        internal static bool RackRequestDue(int attempts, bool received, float now, float next)
        {
            return attempts == 0 || (!received && attempts < 5 && now >= next);
        }

        internal static bool AllowRackRequest(bool previousRequest, float last, float now)
        {
            return !previousRequest || now - last >= 1f;
        }

        private bool RackPeerReady(INetworkPlayer peer)
        {
            return server != null && peer != null && !ReferenceEquals(peer, server.LocalPlayer) &&
                peer.IsConnected && peer.IsAuthenticated && peer.SceneIsReady;
        }

        private static BuoyRackSyncMessage RackState(Aircraft plane, BuoyLauncherRig rig, int fired)
        {
            return new BuoyRackSyncMessage { AircraftId = plane.NetId, Passive = (byte)rig.Passive,
                Active = (byte)rig.Active, Bt = (byte)rig.Bt, FiredCell = (sbyte)fired };
        }

        internal void BroadcastBuoyRack(Aircraft plane, BuoyLauncherRig rig, int fired)
        {
            if (server == null || serverHandler == null || !plane || !plane.IsServer || plane.NetId == 0) return;
            var msg = RackState(plane, rig, fired);
            var driver = AcousticDriver.Instance;
            var kit = driver ? driver.KitOf(plane) : null;
            if (kit != null) msg.DepthIndex = (byte)kit.NextDepth;
            BroadcastRackState(msg);
        }

        private static BuoyRackSyncMessage SkuaState(Aircraft plane, AirKit kit, int kind)
        {
            return new BuoyRackSyncMessage { AircraftId = plane.NetId, FiredCell = (sbyte)kind,
                Passive = (byte)kit.Left(BuoyType.Passive), Active = (byte)kit.Left(BuoyType.Active),
                Bt = (byte)kit.Left(BuoyType.Bathy), DepthIndex = (byte)kit.NextDepth };
        }

        internal void BroadcastSkua(Aircraft plane, AirKit kit, int kind)
        {
            if (server == null || serverHandler == null || !plane || !plane.IsServer || plane.NetId == 0 || !kit.TypedStock) return;
            BroadcastRackState(SkuaState(plane, kit, kind));
        }

        private void BroadcastRackState(BuoyRackSyncMessage msg)
        {
            foreach (var peer in server.AuthenticatedPlayers)
            {
                if (!RackPeerReady(peer)) continue;
                try { peer.Send(msg, Channel.Reliable); }
                catch (Exception ex)
                {
                    // One disappearing observer must not interrupt the drop or the pilot's reply.
                    rackPeers.Remove(peer);
                    UndertowPlugin.Log.LogWarning("Undertow rack sync failed: " + ex.Message);
                }
            }
        }

        private void SendBuoyRacks(INetworkPlayer peer)
        {
            var driver = AcousticDriver.Instance;
            if (!driver || driver.World == null) return;
            foreach (var kit in driver.Kits)
            {
                var plane = kit.Owner as Aircraft;
                if (!plane || plane.disabled || !plane.IsServer || plane.NetId == 0) continue;
                if ((kit.Spec.Key == "UT_Skua" || BuoyPacks.Floor(kit.Spec.Key)) && kit.TypedStock) peer.Send(SkuaState(plane, kit, -1), Channel.Reliable);
                if (kit.Spec.Key != "UT_Angler") continue;
                var rig = BuoyLauncherRig.Ensure(plane);
                if (!rig || !rig.LoadSynced) continue;
                var state = RackState(plane, rig, -1);
                // Seed a late joiner's layout before applying the remaining counts. Otherwise spent
                // passive tubes would shift every active and BT cap toward the front of the rack.
                if (kit.BuoysLeft < kit.BuoyCapacity)
                {
                    int p, a, t, generic;
                    kit.Missing(out p, out a, out t, out generic);
                    peer.Send(new BuoyRackSyncMessage { AircraftId = plane.NetId, FiredCell = -1,
                        Passive = (byte)(kit.TypedStock ? state.Passive + p : BuoyLauncherRig.AnglerDefaultPassive),
                        Active = (byte)(kit.TypedStock ? state.Active + a : BuoyLauncherRig.AnglerDefaultActive),
                        Bt = (byte)(kit.TypedStock ? state.Bt + t : BuoyLauncherRig.AnglerDefaultBathy) }, Channel.Reliable);
                }
                peer.Send(state, Channel.Reliable);
            }
            rackPeers.Add(peer);
        }

        // A client that bound after scene readiness may request a snapshot, never write stock.
        private void ReceiveBuoyRackRequest(INetworkPlayer peer, BuoyRackSyncMessage msg)
        {
            float last;
            if (!RackPeerReady(peer) || msg.AircraftId != 0 || msg.FiredCell != -1 ||
                msg.Passive != 0 || msg.Active != 0 || msg.Bt != 0) return;
            float now = Time.unscaledTime;
            if (!AllowRackRequest(rackRequestTimes.TryGetValue(peer, out last), last, now)) return;
            rackRequestTimes[peer] = now;
            SendBuoyRacks(peer);
        }

        private void TickBuoyRacks()
        {
            // Keep animation independent of the 4 Hz identity poll and of the acoustic world.
            if (client != null) SonobuoyVisual.TickRemote();
            else if (SonobuoyVisual.Remote) SonobuoyVisual.Shut();
            if (server == null) rackRequestTimes.Clear();
            float now = Time.unscaledTime;
            if (now < nextRackPoll) return;
            nextRackPoll = now + .25f;
            if (server != null)
            {
                staleRackPeers.Clear();
                foreach (var peer in rackPeers) if (!RackPeerReady(peer)) staleRackPeers.Add(peer);
                foreach (var peer in rackRequestTimes.Keys) if (!RackPeerReady(peer)) staleRackPeers.Add(peer);
                foreach (var peer in staleRackPeers)
                {
                    rackPeers.Remove(peer);
                    rackRequestTimes.Remove(peer);
                }
                foreach (var peer in server.AuthenticatedPlayers)
                    if (RackPeerReady(peer) && !rackPeers.Contains(peer)) SendBuoyRacks(peer);
            }
            // BindRackClient resets rackRequested and pendingRacks on disconnect or rebind.
            if (!rackRequested)
            {
                rackRequestAttempts = 0;
                rackSnapshotReceived = false;
                expiredRackIds.Clear();
            }
            if (client == null) return;
            for (int i = 0; i < pendingRacks.Count;)
            {
                PendingRack pending = pendingRacks[i];
                if (now >= pending.Expires)
                {
                    // A snapshot for a different aircraft cannot repair this one. Start one
                    // bounded recovery round per missing identity, even for a seed/state pair.
                    if (expiredRackIds.Add(pending.Message.AircraftId))
                    {
                        rackRequestAttempts = 0;
                        rackSnapshotReceived = false;
                    }
                }
                else if (!ApplyBuoyRack(pending.Message)) { i++; continue; }
                pendingRacks.RemoveAt(i);
            }
            if (RackRequestDue(rackRequestAttempts, rackSnapshotReceived && expiredRackIds.Count == 0, now, nextRackRequest)
                && FleetSupported())
            {
                rackRequested = true;
                rackRequestAttempts++;
                nextRackRequest = now + 2f;
                client.Send(new BuoyRackSyncMessage { FiredCell = -1 }, Channel.Reliable);
            }

            // AswStation resets its HUD on seat changes, including after an early spawn snapshot.
            var stationView = AswStation.Instance;
            var local = stationView ? stationView.RemoteAircraft : null;
            if (local && stationView.RemoteBuoysRemaining < 0)
            {
                var rig = local.GetComponent<BuoyLauncherRig>();
                if (rig && rig.LoadSynced) stationView.RemoteBuoysRemaining = rig.Passive + rig.Active + rig.Bt;
            }
        }

        private void ReceiveBuoyRackSync(INetworkPlayer sender, BuoyRackSyncMessage msg)
        {
            if (client == null || !ReferenceEquals(sender, client.Player) || msg.AircraftId == 0 ||
                msg.Passive + msg.Active + msg.Bt > 96 || msg.DepthIndex >= BuoyField.Depths.Length ||
                msg.FiredCell < -1 || msg.FiredCell >= BuoyLauncherRig.AnglerCellCount) return;
            // A reliable snapshot can precede the identity or its aircraft definition.
            if (msg.FiredCell == -1) rackSnapshotReceived = true;
            bool queued = false;
            foreach (var pending in pendingRacks)
                if (pending.Message.AircraftId == msg.AircraftId) { queued = true; break; }
            if (queued || !ApplyBuoyRack(msg))
                pendingRacks.Add(new PendingRack { Message = msg, Expires = Time.unscaledTime + 30f });
        }

        internal static bool ApplyFloorRack(Aircraft plane,BuoyRackSyncMessage msg)
        {
            if(!plane) return false;
            if(msg.DepthIndex>=3 || msg.FiredCell < -1) return true;
            if(msg.Bt!=0 || msg.Active+msg.Passive>20 || msg.FiredCell>1) return true;
            var bay=VentralBuoyBay.Installed(plane);
            if(!bay || !bay.Ready) return false;
            Vector3 nozzle,velocity;
            if(msg.FiredCell>=0 && bay.RemoteDrop(msg.Active+msg.Passive,msg.FiredCell,out nozzle,out velocity))
                SonobuoyVisual.PresentRemote(plane,msg.FiredCell,nozzle,velocity,msg.DepthIndex);
            BuoyStation.Sync(plane,msg.Passive,msg.Active,0);
            if(AswStation.Instance && AswStation.Instance.RemoteAircraft==plane)
                AswStation.Instance.RemoteBuoysRemaining=msg.Passive+msg.Active;
            return true;
        }

        private bool ApplyBuoyRack(BuoyRackSyncMessage msg)
        {
            NetworkIdentity identity;
            if (client.World == null || !client.World.TryGetIdentity(msg.AircraftId, out identity) || !identity) return false;
            var plane = identity.GetComponent<Aircraft>();
            if (!plane) return false;
            if (plane.IsServer) return true;
            if (!plane.definition || (msg.FiredCell >= 0 && !Datum.origin)) return false;
            if (plane.definition.jsonKey == VentralBuoyBay.AircraftKey) return ApplyFloorRack(plane,msg);
            if (plane.definition.jsonKey == "UT_Skua")
            {
                if (msg.FiredCell > 2) return true;
                BuoyStation.Sync(plane, msg.Passive, msg.Active, msg.Bt);
                if (AswStation.Instance && AswStation.Instance.RemoteAircraft == plane)
                    AswStation.Instance.RemoteBuoysRemaining = msg.Passive + msg.Active + msg.Bt;
                Vector3 pos, eject;
                if (msg.FiredCell >= 0 && BuoyLauncherRig.NotifyDrop(plane, msg.FiredCell, out pos, out eject))
                    SonobuoyVisual.DroppedRemote(plane, msg.FiredCell, pos, eject, msg.DepthIndex);
                return true;
            }
            if (plane.definition.jsonKey != "UT_Angler" || msg.Passive + msg.Active + msg.Bt > BuoyLauncherRig.AnglerCellCount) return true;
            BuoyStation.Sync(plane, msg.Passive, msg.Active, msg.Bt);
            var rig = BuoyLauncherRig.Ensure(plane);
            if (!rig) return false;
            int paint = rig.CellPaint(msg.FiredCell);
            rig.SyncAnglerLoad(msg.Passive, msg.Active, msg.Bt);
            if (msg.FiredCell < 0) expiredRackIds.Remove(msg.AircraftId);
            else
            {
                Vector3 nozzle, velocity;
                if (rig.ReplayAnglerDrop(msg.FiredCell, paint, out nozzle, out velocity, msg.DepthIndex))
                    SonobuoyVisual.DroppedRemote(plane, Math.Max(0, Math.Min(2, paint - 1)), nozzle, velocity, msg.DepthIndex);
            }
            if (AswStation.Instance && AswStation.Instance.RemoteAircraft == plane)
                AswStation.Instance.RemoteBuoysRemaining = msg.Passive + msg.Active + msg.Bt;
            return true;
        }

        private void ReceiveBuoyDropReply(INetworkPlayer sender, BuoyDropReply reply)
        {
            var view = AswStation.Instance;
            if (client != null && ReferenceEquals(sender, client.Player) && controlPending != 0 &&
                reply.Ticket == controlPending && view && view.RemoteAircraft && view.RemoteAircraft.NetId == reply.AircraftId)
            {
                controlPending = 0;
                view.RemoteActive = (reply.Remaining & 1) != 0;
                view.RemoteDip = (reply.Remaining & 2) != 0;
                view.RemoteDipPing = (reply.Remaining & 4) != 0;
                return;
            }
            if (client == null || !ReferenceEquals(sender, client.Player) || buoyPending == 0 ||
                reply.Ticket != buoyPending || reply.AircraftId != buoyAircraft || reply.Dropped != (reply.Accepted ? 1 : 0)) return;
            buoyShotsLeft -= reply.Dropped;
            if (!reply.Accepted || buoyShotsLeft == 0 || reply.Remaining == 0) buoyPending = 0;
            Aircraft plane;
            if (!GameManager.GetLocalAircraft(out plane) || !plane || plane.NetId != reply.AircraftId) return;
            // Both aircraft replay once from the authoritative rack message.
            if (AswStation.Instance)
            {
                AswStation.Instance.RemoteBuoysRemaining = reply.Remaining;
                AswStation.Instance.Say(reply.Zh, reply.En, 3f);
            }
        }

        private uint airSerial, airPending, airId;
        private string airModel;
        private float airDeadline;

        internal bool RequestAirRelease(Aircraft aircraft, string model, byte station, int track, GlobalPosition? goal)
        {
            if (!FleetSupported() || (airPending != 0 && airId == aircraft.NetId && Time.unscaledTime < airDeadline)) return false;
            if (++airSerial == 0) ++airSerial;
            airId = aircraft.NetId;
            airModel = model;
            airPending = airSerial;
            airDeadline = Time.unscaledTime + Timeout;
            client.Send(new AirReleaseRequest { Ticket = airSerial, Station=station, AircraftId = airId, Model = model,
                Snake=TorpedoSearchPattern.For(aircraft,model)==TorpedoSearchMode.SovietSerpentine, TrackId = track, HasGoal = goal.HasValue, GoalX = goal.HasValue ? goal.Value.x : 0f,
                GoalZ = goal.HasValue ? goal.Value.z : 0f }, Channel.Reliable);
            return true;
        }

        private void ReceiveAirReleaseRequest(INetworkPlayer peer, AirReleaseRequest req)
        {
            Player pilot;
            NetworkIdentity id;
            if (server == null || !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady ||
                !PlayerHelper.TryGetPlayer(peer, out pilot) || !pilot || req.Ticket == 0) return;
            var aircraft = server.World.TryGetIdentity(req.AircraftId, out id) && id ? id.GetComponent<Aircraft>() : null;
            if (!aircraft || aircraft.disabled || aircraft.Player != pilot || !pilot.HQ || aircraft.NetworkHQ != pilot.HQ ||
                !AirStoreFittings.IsAirWeapon(req.Model)) return;
            var sequence = aircraft.GetComponent<AirReleaseSequence>() ?? aircraft.gameObject.AddComponent<AirReleaseSequence>();
            if (ReferenceEquals(sequence.Peer, peer) && req.Ticket <= sequence.Last) return;
            sequence.Peer = peer;
            sequence.Last = req.Ticket;
            var reply = new AirReleaseReply { Ticket = req.Ticket, Station=req.Station, AircraftId = req.AircraftId, Model = req.Model };
            reply.Accepted = AirStoreWeapon.ReleaseForPilot(aircraft, pilot, req.Model, req.TrackId,
                req.HasGoal, req.GoalX, req.GoalZ, req.Station,out reply.Remaining, out reply.Zh, out reply.En,req.Snake);
            peer.Send(reply, Channel.Reliable);
        }

        private void ReceiveAirReleaseReply(INetworkPlayer sender, AirReleaseReply reply)
        {
            if (client == null || !ReferenceEquals(client.Player, sender) || airPending == 0 ||
                reply.Ticket != airPending || reply.AircraftId != airId || reply.Model != airModel) return;
            airPending = 0;
            Aircraft aircraft;
            if (!GameManager.GetLocalAircraft(out aircraft) || !aircraft || aircraft.NetId != airId) return;
            AirStoreWeapon.ApplyRemoteReply(aircraft, reply);
        }
    }

    internal sealed class AirReleaseSequence : MonoBehaviour
    {
        internal INetworkPlayer Peer;
        internal uint Last, LastBuoy;
        internal INetworkPlayer BuoyPeer;
    }
}
