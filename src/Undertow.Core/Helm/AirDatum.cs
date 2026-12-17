using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using Undertow.Acoustics;
using UnityEngine;

namespace Undertow.Helm
{
    internal struct WireAlarm { internal uint Aircraft; }

    internal struct AirDatum
    {
        internal uint Aircraft;
        internal float X,Z;
        internal static void Write(NetworkWriter w,AirDatum m)
        { w.WriteUInt32(m.Aircraft); w.WriteSingle(m.X); w.WriteSingle(m.Z); }
        internal static AirDatum Read(NetworkReader r)
        { return new AirDatum { Aircraft=r.ReadUInt32(),X=r.ReadSingle(),Z=r.ReadSingle() }; }
    }

    internal sealed partial class HelmNetwork
    {
        internal Player Operator(Unit unit)
        {
            var aircraft=unit as Aircraft;
            if (aircraft) return aircraft.Player;
            foreach (var seat in seats.Values)
                if (seat.Boat && seat.Boat.Ship==unit) return seat.Captain;
            Player local;
            return station.Boat && station.Boat.Ship==unit && GameManager.GetLocalPlayer(out local) ? local : null;
        }

        internal void WarnCable(Aircraft plane)
        {
            if (GameManager.IsLocalAircraft(plane)) PlayWireAlarm(plane);
            else if (plane.IsServer && plane.Player)
            {
                var peer = plane.Player.Owner;
                if (peer != null && peer.IsConnected && peer.IsAuthenticated && peer.SceneIsReady && mastPeers.ContainsKey(peer))
                    peer.Send(new WireAlarm {Aircraft=plane.NetId},Channel.Reliable);
            }
        }
        private void ReceiveWireAlarm(INetworkPlayer sender,WireAlarm alarm)
        {
            Aircraft plane;
            if (client!=null && ReferenceEquals(sender,client.Player) && GameManager.GetLocalAircraft(out plane) &&
                plane && plane.NetId==alarm.Aircraft && !plane.disabled) PlayWireAlarm(plane);
        }
        private static void PlayWireAlarm(Aircraft plane)
        {
            var cabin=plane.GetComponent<AircraftWireAlarm>() ?? plane.gameObject.AddComponent<AircraftWireAlarm>();
            cabin.Play();
        }

        internal void SendDatum(Aircraft plane,GlobalPosition point)
        {
            var m=new AirDatum {Aircraft=plane.NetId,X=point.x,Z=point.z};
            if (plane.IsServer) BroadcastDatum(plane.Player,m);
            else if (FleetSupported())
            {
                var peer = client.Player;
                if (peer != null && peer.IsConnected && peer.IsAuthenticated && peer.SceneIsReady)
                    client.Send(m,Channel.Reliable);
            }
        }

        private void ReceiveDatum(INetworkPlayer peer,AirDatum m)
        {
            Player player;
            if (server!=null && peer.IsConnected && peer.IsAuthenticated && peer.SceneIsReady && PlayerHelper.TryGetPlayer(peer,out player))
                BroadcastDatum(player,m);
        }

        private void BroadcastDatum(Player player,AirDatum m)
        {
            if (!player || !player.IsServer || !player.HQ) return;
            var air=player.Aircraft;
            var driver=AcousticDriver.Instance;
            if (!air || air.disabled || air.NetId!=m.Aircraft || !driver || driver.World==null ||
                !HelmNetworkAudit.ValidWorldCoordinate(m.X, m.Z)) return;
            var cooldown=air.GetComponent<DatumCooldown>() ?? air.gameObject.AddComponent<DatumCooldown>();
            if (Time.time<cooldown.Next) return;
            cooldown.Next=Time.time+2f;
            driver.AddDatum(player.HQ,m.X,m.Z);
            foreach (var carrier in driver.Carriers)
            {
                if (!carrier.Boat || carrier.Unit.NetworkHQ==player.HQ || carrier.Unit.disabled) continue;
                double dx=carrier.Source.X-m.X,dz=carrier.Source.Z-m.Z;
                if (dx*dx+dz*dz<=800*800 && HasDatumEvidence(air,carrier,driver))
                    carrier.Boat.Assists.Discover(player);
            }
            foreach (var ally in player.HQ.GetPlayers(false))
            {
                var peer = ally ? ally.Owner : null;
                if (peer != null && peer.IsConnected && peer.IsAuthenticated && peer.SceneIsReady && mastPeers.ContainsKey(peer))
                    peer.Send(m,Channel.Reliable);
            }
        }

        private static bool HasDatumEvidence(Aircraft air,AcousticCarrier target,AcousticDriver driver)
        {
            if (KnownContact(driver.KitOf(air),target.Source.Id,driver.World.Now)) return true;
            var radar=air.radar;
            if (radar && radar.isActiveAndEnabled && radar.activated && radar.detectedTargets!=null &&
                radar.detectedTargets.Contains(target.Unit)) return true;
            if (!target.Boat.HasDepth || target.Boat.State!=Platform.DepthState.Surfaced) return false;
            var from=air.transform.position;
            var to=target.Unit.transform.position;
            if ((to-from).sqrMagnitude>800f*800f || from.y<Datum.LocalSeaY) return false;
            RaycastHit hit;
            return !Physics.Linecast(from,to,out hit,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) ||
                hit.transform.IsChildOf(target.Unit.transform);
        }

        internal static bool KnownContact(AirKit kit,int target,double now)
        {
            if (kit==null) return false;
            if (kit.Radar!=null && kit.Radar.On && kit.Radar.Holds(target)) return true;
            if (kit.Mad!=null && kit.Mad.LastTarget==target && kit.Mad.LastMark>=0 && now-kit.Mad.LastMark<=12) return true;
            if (kit.Dip!=null && kit.Dip.Sensor.Working)
                foreach (var contact in kit.Dip.Sensor.Contacts.Values)
                    if (contact.Held && contact.Source!=null && contact.Source.Id==target && now-contact.LastHeard<=12)
                        return true;
            return false;
        }

        private void DisplayDatum(INetworkPlayer sender,AirDatum m)
        {
            FactionHQ side;
            if (!HelmNetworkAudit.ValidWorldCoordinate(m.X, m.Z)) return;
            if (client!=null && ReferenceEquals(sender,client.Player) && GameManager.GetLocalHQ(out side) &&
                AcousticDriver.Instance)
            {
                AcousticDriver.Instance.ReceiveAirDatum(side,m.X,m.Z);
                AcousticDriver.Instance.AddDatum(side,m.X,m.Z);
            }
        }
    }

    internal sealed class AircraftWireAlarm : MonoBehaviour
    {
        private AudioSource voice;
        internal void Play()
        {
            if (!voice) { voice=gameObject.AddComponent<AudioSource>(); voice.playOnAwake=false; }
            Content.RefitMedia.PlayVoice(voice,Content.RefitMedia.Clip("wire_warn.wav"),Content.RefitMedia.AlertGain);
        }
    }

    internal sealed class DatumCooldown : MonoBehaviour { internal float Next; }
}
