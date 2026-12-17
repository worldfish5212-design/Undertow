using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using Undertow.Acoustics;
using Mirage.Serialization;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Helm
{
    internal struct MastSignal
    {
        internal uint Boat;
        internal byte Exposed;
        internal static void Write(NetworkWriter w,MastSignal m) { w.WriteUInt32(m.Boat); w.WriteByte(m.Exposed); }
        internal static MastSignal Read(NetworkReader r) { return new MastSignal { Boat=r.ReadUInt32(),Exposed=r.ReadByte() }; }
    }

    internal sealed partial class HelmNetwork
    {
        private readonly Dictionary<INetworkPlayer,float> mastPeers=new Dictionary<INetworkPlayer,float>();
        private readonly List<INetworkPlayer> disconnected=new List<INetworkPlayer>();
        private float nextMastPoll;
        private void PollMasts()
        {
            if (Time.unscaledTime<nextMastPoll) return;
            nextMastPoll=Time.unscaledTime+3;
            if (client!=null && FleetSupported()) client.Send(new MastSignal(),Channel.Reliable);
            disconnected.Clear();
            foreach (var peer in mastPeers.Keys) if (!peer.IsConnected || !peer.IsAuthenticated) disconnected.Add(peer);
            foreach (var peer in disconnected) mastPeers.Remove(peer);
        }
        internal static bool MastVisible(bool friendly, bool observed, bool tracked)
        {
            return friendly || observed || tracked;
        }

        private static bool MaySendMast(INetworkPlayer peer, SubmarinePlatform boat)
        {
            Player pilot;
            if (!peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady ||
                !PlayerHelper.TryGetPlayer(peer, out pilot) || !pilot || !pilot.HQ || !boat || !boat.Ship) return false;
            var hq = pilot.HQ;
            bool friendly = hq == boat.Ship.NetworkHQ;
            bool observed = false;
            if (!friendly && hq.trackingDatabase != null)
                foreach (var info in hq.trackingDatabase.Values)
                {
                    Unit target;
                    if (info != null && info.Observed() && info.TryGetUnit(out target) && target == boat.Ship)
                    { observed = true; break; }
                }
            var driver = AcousticDriver.Instance;
            var picture = !friendly && !observed && driver ? driver.PictureOf(hq) : null;
            var carrier = picture != null ? driver.CarrierOf(boat.Ship) : null;
            var track = carrier != null && carrier.Source != null ? picture.OfTruth(carrier.Source.Id) : null;
            return MastVisible(friendly, observed, track != null && !track.Empty && !track.Dropped);
        }

        private void SubscribeMasts(INetworkPlayer peer,MastSignal request)
        {
            float last;
            if (server==null || !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady || request.Boat!=0 ||
                (mastPeers.TryGetValue(peer,out last) && Time.unscaledTime-last<2)) return;
            mastPeers[peer]=Time.unscaledTime;
            foreach (var boat in SubmarineRegistry.All)
                if (boat && boat.Ship && boat.Ship.IsServer && boat.Ship.NetId!=0 && MaySendMast(peer, boat))
                    peer.Send(new MastSignal {Boat=boat.Ship.NetId,Exposed=boat.MastSignalBits},Channel.Reliable);
        }
        internal void MastChanged(SubmarinePlatform boat)
        {
            if (server==null || boat.Ship.NetId==0) return;
            var signal=new MastSignal {Boat=boat.Ship.NetId,Exposed=boat.MastSignalBits};
            foreach (var peer in mastPeers.Keys)
                if (MaySendMast(peer, boat)) peer.Send(signal,Channel.Reliable);
        }
        private void ReceiveMast(INetworkPlayer sender,MastSignal signal)
        {
            NetworkIdentity identity;
            if (client==null || !ReferenceEquals(sender,client.Player) || !client.World.TryGetIdentity(signal.Boat,out identity) || !identity) return;
            var boat=identity.GetComponent<SubmarinePlatform>();
            if (boat && boat.Ship && !boat.Ship.IsServer) boat.ApplyMastSignal(signal.Exposed);
        }
    }
}
