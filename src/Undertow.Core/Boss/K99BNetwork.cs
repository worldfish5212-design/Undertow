using System;
using System.IO;
using System.Linq;
using Mirage;
using Mirage.Serialization;
using Undertow.Boss;
using UnityEngine;

namespace Undertow.Helm
{
    internal struct BossPacket
    {
        internal uint Boat,Ticket,Sequence;
        internal byte Order;
        internal byte[] Data;
        internal static void Write(NetworkWriter w,BossPacket p)
        {
            w.WriteUInt32(p.Boat);w.WriteUInt32(p.Ticket);w.WriteUInt32(p.Sequence);w.WriteByte(p.Order);
            w.WriteUInt16((ushort)(p.Data==null?0:p.Data.Length));
            if(p.Data!=null) foreach(byte v in p.Data) w.WriteByte(v);
        }
        internal static BossPacket Read(NetworkReader r)
        {
            var p=new BossPacket{Boat=r.ReadUInt32(),Ticket=r.ReadUInt32(),Sequence=r.ReadUInt32(),Order=r.ReadByte()};
            int len=r.ReadUInt16();
            if(len>768) throw new InvalidDataException("K99B packet");
            p.Data=new byte[len];
            for(int i=0;i<len;i++) p.Data[i]=r.ReadByte();
            return p;
        }
    }
    internal sealed partial class HelmNetwork
    {
        uint bossSerial,commandSerial;
        void BindBossServer(MessageHandler handler)
        {
            if(serverHandler!=null) serverHandler.UnregisterHandler<BossPacket>();
            if(handler!=null) handler.RegisterHandler<BossPacket>(ReceiveBossOrder,false);
        }
        void BindBossClient(MessageHandler handler)
        {
            if(clientHandler!=null) clientHandler.UnregisterHandler<BossPacket>();
            if(handler!=null) handler.RegisterHandler<BossPacket>(ReceiveBoss,false);
        }
        static void RegisterBoss()
        {
            MessagePacker.RegisterMessage<BossPacket>();
            Writer<BossPacket>.Write=BossPacket.Write;
            Reader<BossPacket>.Read=BossPacket.Read;
        }
        internal void SendBoss(K99BConsole.Action action,Unit target,GlobalPosition point)
        {
            if(Remote && client!=null && client.IsConnected && ticket!=0)
            {
                if(action==K99BConsole.Action.Clear) clearSequence=commandSerial+1;
                client.Send(new BossPacket {Boat=boatId,Ticket=ticket,Sequence=++commandSerial,Order=(byte)action,
                    Data=OrderData(target?target.NetId:0,point.x,point.z)},Channel.Reliable);
            }
        }
        uint clearSequence;
        internal static byte[] OrderData(uint target,float x,float z)
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream))
            {
                w.Write(target);w.Write(x);w.Write(z);return stream.ToArray();
            }
        }
        void ReceiveBossOrder(INetworkPlayer peer,BossPacket p)
        {
            Seat s;
            if(!seats.TryGetValue(peer,out s) || !SeatValid(peer,s) || s.Ticket!=p.Ticket || s.Id!=p.Boat ||
                p.Sequence<=s.LastBoss || p.Order<1 || p.Order>(byte)K99BConsole.Action.Steer || p.Data.Length!=12) return;
            s.LastBoss=p.Sequence;
            var b=s.Boat.Fortress;
            if(!b || b.Dead || b.Console==null) return;
            var action=(K99BConsole.Action)p.Order;
            Unit target=null;
            if(action==K99BConsole.Action.Track || action==K99BConsole.Action.EO)
            {
                uint id=BitConverter.ToUInt32(p.Data,0);
                if(id==0 || (target=UnitRegistry.allUnits.FirstOrDefault(u=>u && u.NetId==id && b.AI.Known(u)))==null) return;
            }
            b.Console.Execute(action,false,target,new GlobalPosition(BitConverter.ToSingle(p.Data,4),Datum.SeaLevel.y,BitConverter.ToSingle(p.Data,8)));
        }
        internal void PublishBoss(K99BBossController b)
        {
            if(server==null || !b.Boat.Ship.IsServer || b.Boat.Ship.NetId==0) return;
            foreach(var peer in mastPeers.Keys)
            {
                if(!MaySendMast(peer,b.Boat)) continue;
                Seat seat;
                bool captain=seats.TryGetValue(peer,out seat) && seat.Boat==b.Boat && SeatValid(peer,seat);
                var p=BossState(b,++bossSerial,captain,captain?seat.LastBoss:0);
                peer.Send(p,Channel.Reliable);
            }
        }
        // Keep the original wire offsets. These two sections bracket the station inventories.
        internal static void WritePose(BinaryWriter w,K99BBossController b)
        {
            var r=b.Rail;
            w.Write(b.Deploy);w.Write(b.Assembly);
            w.Write(b.Planes.Silent);w.Write(b.Planes.Bow);w.Write(b.Planes.Stern);
            w.Write(r.Frame);w.Write(r.Yaw);w.Write(r.Pitch);w.Write(r.Elevation);w.Write(r.Glow);
        }
        internal static void ReadPose(BinaryReader r,K99BBossController b,bool current,bool syncSilent)
        {
            b.Deploy=r.ReadSingle();b.Assembly=r.ReadSingle();
            bool silent=r.ReadBoolean();
            if(syncSilent) b.Planes.Silent=silent;
            b.Planes.Bow=r.ReadSingle();b.Planes.Stern=r.ReadSingle();
            var g=b.Rail;
            g.Frame=r.ReadSingle();g.Yaw=r.ReadSingle();g.Pitch=r.ReadSingle();g.RemoteElevation=r.ReadSingle();
            if(!current) g.Elevation=g.RemoteElevation;
            g.Glow=r.ReadSingle();
        }
        internal static void WriteRoof(BinaryWriter w,K99BBossController b)
        {
            w.Write(b.SailDeploy);w.Write(b.RapidDeploy);
            foreach(var kind in K99BSubseaAndPlanes.RoofKinds) w.Write((byte)Math.Round(255*b.Boat.Masts.Position(kind)));
            if(w.BaseStream.Length+4<=768) w.Write(b.Screen.Charge);
        }
        internal static void ReadRoof(BinaryReader r,K99BBossController b,bool current)
        {
            if(r.BaseStream.Length-r.BaseStream.Position<9) return;
            b.SailDeploy=r.ReadSingle();b.RapidDeploy=r.ReadBoolean();
            foreach(var kind in K99BSubseaAndPlanes.RoofKinds)
            {
                float rise=r.ReadByte()/255f;
                var masts=b.Boat.Masts;
                if(masts==null) continue;
                if(b.EffectiveSailFrame<99.5f) masts.Hatches[(int)kind]=default(Platform.MastHatchState);
                else if(!current || rise==0 || rise==1 || Math.Abs(masts.Position(kind)-rise)>.04f)
                    masts.Hatches[(int)kind]=new Platform.MastHatchState {MastRise=rise,DoorAngle=rise>0?1:0};
            }
            if(r.BaseStream.Length-r.BaseStream.Position>=4) b.Screen.Charge=r.ReadSingle();
        }
        internal static BossPacket BossState(K99BBossController b,uint sequence,bool captain,uint ticket)
        {
            return new BossPacket{Boat=b.Boat.Ship.NetId,Sequence=sequence,Ticket=ticket,Data=Snapshot(b,captain)};
        }
        // Keep the legacy pose, VLS and roof offsets stable. 26 bytes fit
        // before the optional pair of rebuild timers.
        internal static void WriteIntegrity(BinaryWriter w,float fraction,bool destroyed,bool repairing,float[] mounts)
        {
            w.Write(fraction);w.Write(destroyed);w.Write(repairing);
            foreach(float hp in mounts) w.Write((ushort)Math.Ceiling(hp));
        }
        internal static void ReadIntegrity(BinaryReader r,K99BDamageSystem damage)
        {
            if(r.BaseStream.Length-r.BaseStream.Position<26) return;
            float hp=r.ReadSingle()*K99BDamageSystem.RailgunMaxHP;
            damage.SetRail(r.ReadBoolean()?0:hp,true);
            damage.StowedRepairing=r.ReadBoolean();
            for(int i=0;i<10;i++) damage.SetMount(i,r.ReadUInt16());
        }
        static byte[] Snapshot(K99BBossController b,bool captain)
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream))
            {
                var r=b.Rail;
                w.Write(b.Dead);w.Write(b.Damage.Cooked);
                if(b.Dead){
                    if(b.death!=null){w.Write(b.death.Age);w.Write(b.death.crushed);}
                    return stream.ToArray();
                }
                w.Write(b.Fortress);w.Write(b.Diving);w.Write(captain && b.NuclearPermission);
                w.Write(r.Shots);w.Write(r.BearingError);
                foreach(float hp in b.Damage.BayHP) w.Write(hp);
                WritePose(w,b);
                w.Write(r.Locked);w.Write(r.Aligned);w.Write((byte)r.Ammo);w.Write((byte)r.AP);w.Write(r.Charge);w.Write(b.Screen.Wait);w.Write((byte)r.Nuclear);w.Write((byte)r.FlakRounds);
                w.Write(captain && r.Target?r.Target.NetId:0u);
                w.Write(captain && r.FixedPoint);w.Write(captain && r.FireRequested);
                w.Write(captain?r.Point.x:0);w.Write(captain?r.Point.z:0);w.Write(r.Desired);
                w.Write(b.Planes.Fairlead);w.Write(b.Planes.DecoyDoor);
                w.Write(b.Boat.TowArray==null?0f:b.Boat.TowArray.Progress);
                w.Write((byte)b.Drones.State);
                for(int i=0;i<10;i++) {var u=b.PD.Target(i);w.Write(u?u.NetId:0u);}
                w.Write(b.Damage.Health);
                foreach(var p in b.Damage.Parts.Values) w.Write(p.hitPoints);
                w.Write((byte)b.Drones.Mode);w.Write((byte)b.Drones.Air.Count);
                foreach(var x in b.Drones.Bays)
                {
                    w.Write((byte)x.Stock);w.Write(x.Released);w.Write((byte)x.Clip);w.Write(x.Frame);
                }
                for(int i=0;i<352;i+=8)
                {
                    int mask=0;
                    for(int j=0;j<8;j++) if(b.Vls.Spent.Contains(b.Vls.Cells[i+j].Id)) mask|=1<<j;
                    w.Write((byte)mask);
                }
                w.Write((byte)b.Vls.Pending.Count);
                foreach(var s in b.Vls.Pending){w.Write((ushort)s.Index);w.Write(s.Frame);}
                // Maintain all existing offsets. The optional tail follows the ten door bytes.
                if(stream.Length+10+9<=768)
                {
                    for(int i=0;i<10;i++) w.Write(b.Planes.DoorFrame(i));
                    WriteRoof(w,b);
                    WriteIntegrity(w,b.Damage.RailgunIntegrity01,b.Damage.RailgunDestroyed,b.Damage.StowedRepairing,b.Damage.MountHP);
                    w.Write(b.Damage.RailSeconds);w.Write(b.Damage.RadarSeconds);
                    if(stream.Length>768) throw new InvalidDataException("K99B snapshot size");
                }
                return stream.ToArray();
            }
        }
        readonly System.Collections.Generic.Dictionary<uint,K99BShell> flying=
            new System.Collections.Generic.Dictionary<uint,K99BShell>();
        internal void PublishFlight(Ship ship,uint key,K99BShell.FlightEvent action,Round kind,GlobalPosition at,Vector3 axis,float value)
        {
            if(server==null || !ship.IsServer || ship.NetId==0) return;
            var packet=FlightPacket(ship.NetId,key,action,kind,at,axis,value);
            // Public scene effects carry no target identity or helm state.
            foreach(var peer in mastPeers.Keys)
                if(peer.IsConnected && peer.IsAuthenticated && peer.SceneIsReady) peer.Send(packet,Channel.Reliable);
        }
        internal static BossPacket FlightPacket(uint boat,uint key,K99BShell.FlightEvent action,Round kind,GlobalPosition at,Vector3 axis,float value)
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream))
            {
                w.Write((byte)kind);w.Write(at.x);w.Write(at.y);w.Write(at.z);
                w.Write(axis.x);w.Write(axis.y);w.Write(axis.z);w.Write(value);
                return new BossPacket{Boat=boat,Sequence=key,Order=(byte)action,Data=stream.ToArray()};
            }
        }
        // Flight packets intentionally omit unit IDs. Use locally visible colliders only.
        static Unit NearbyTarget(Vector3 at,bool aircraft)
        {
            float radius=aircraft?60:8;
            float best=radius*radius;
            Unit nearest=null;
            foreach(var c in Physics.OverlapSphere(at,radius))
            {
                var part=c.GetComponentInParent<UnitPart>();
                var u=part && part.parentUnit?part.parentUnit:c.GetComponentInParent<Unit>();
                if(!u || (aircraft && !(u is Aircraft))) continue;
                float distance=((aircraft?u.transform.position:c.bounds.ClosestPoint(at))-at).sqrMagnitude;
                if(distance<best) {nearest=u;best=distance;}
            }
            return nearest;
        }
        internal static bool DecodeFlight(BossPacket p,out Round kind,out GlobalPosition origin,out Vector3 axis,out float value)
        {
            kind=Round.AP;origin=default(GlobalPosition);axis=Vector3.zero;value=0;
            if(p.Data==null || p.Data.Length!=29) return false;
            using(var r=new BinaryReader(new MemoryStream(p.Data)))
            {
                kind=(Round)r.ReadByte();
                origin=new GlobalPosition(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                axis=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                value=r.ReadSingle();
                return true;
            }
        }
        internal void ApplyFlight(K99BBossController b,BossPacket p)
        {
            Round kind;GlobalPosition origin;Vector3 axis;float value;
            if(!b || b.Screen==null || b.Audio==null || !DecodeFlight(p,out kind,out origin,out axis,out value)) return;
            var at=origin.ToLocalPosition();
            switch((K99BShell.FlightEvent)p.Order)
            {
                case K99BShell.FlightEvent.PulseCharge:
                    if(b.Dead || b.Screen.Charging || b.Screen.Wait>0) return;
                    b.Screen.Origin=origin;b.Screen.Charge=.0001f;
                    b.Screen.PresentCharge();
                    break;
                case K99BShell.FlightEvent.Pulse:
                    if(b.Dead) return;
                    b.Screen.Origin=origin;b.Screen.Wait=K99BScreen.Cooldown;
                    b.Screen.Present();
                    Content.SonobuoyVisual.ShatterRemote(origin,b.Boat.Ship.NetworkHQ);
                    break;
                case K99BShell.FlightEvent.CatapultLaunch:
                    if(!b.Dead && (value==0 || value==1)) b.Audio.CatapultLaunch((int)value);
                    break;
                case K99BShell.FlightEvent.Start:
                    foreach(var id in flying.Where(x=>!x.Value).Select(x=>x.Key).ToArray()) flying.Remove(id);
                    flying[p.Sequence]=K99BShell.Spawn(at,axis,value,kind,true);
                    break;
                case K99BShell.FlightEvent.Finish:
                    K99BShell shell;
                    if(flying.TryGetValue(p.Sequence,out shell) && shell) UnityEngine.Object.Destroy(shell.gameObject);
                    flying.Remove(p.Sequence);
                    if(kind!=Round.NUC) K99BRailgunFx.Impact(at,axis,kind==Round.FLAK,value,kind==Round.AP?NearbyTarget(at,false):null);
                    break;
                case K99BShell.FlightEvent.Shred: K99BRailgunFx.Shred(at,axis,NearbyTarget(at,true) as Aircraft);break;
            }
        }
        void ReceiveBoss(INetworkPlayer peer,BossPacket p)
        {
            NetworkIdentity id;
            if(client==null || !ReferenceEquals(peer,client.Player) || client.World==null || p.Data==null || p.Data.Length==0 ||
                !client.World.TryGetIdentity(p.Boat,out id) || !id) return;
            var b=id.GetComponent<K99BBossController>();
            if(!b || !b.Boat || !b.Boat.Ship || b.Boat.Ship.IsServer) return;
            if(p.Order!=0) ApplyFlight(b,p);
            else ApplyBoss(b,p);
        }
        internal void ApplyBoss(K99BBossController b,BossPacket p)
        {
            if(!b || b.Console==null || b.Screen==null || b.Audio==null || p.Data==null || p.Data.Length<2) return;
            if(b.Received>=p.Sequence) return;
            bool current=b.Received!=0;
            b.Received=p.Sequence;
            using(var r=new BinaryReader(new MemoryStream(p.Data)))
            {
                if(r.ReadBoolean())
                {
                    b.Damage.Cooked=r.ReadBoolean();
                    b.Kill();
                    if(b.death!=null && p.Data.Length>=7) b.death.CatchUp(r.ReadSingle(),r.ReadBoolean(),!current);
                    return;
                }
                if(b.Dead) return;
                b.Damage.Cooked=r.ReadBoolean();
                b.Fortress=r.ReadBoolean();b.RemoteDive=r.ReadBoolean();b.NuclearPermission=r.ReadBoolean();
                uint shots=r.ReadUInt32();
                bool flash=current && shots!=b.Rail.Shots;
                b.Rail.Shots=shots;b.Rail.BearingError=r.ReadSingle();
                for(int side=0;side<2;side++) b.Damage.BayHP[side]=r.ReadSingle();
                ReadPose(r,b,current,!Remote || boatId!=p.Boat);
                var g=b.Rail;
                if(flash && g.Frame>0 && g.Frame<14)
                {
                    var muzzle=b.Rig["HP_Railgun_Muzzle"];
                    var bore=muzzle.position-b.Rig["HP_Railgun_Trunnion"].position;
                    Undertow.Content.OrdnanceEffects.MuzzlePuff(muzzle.position,bore.normalized,3);
                    Undertow.Content.OrdnanceEffects.ShockRing(muzzle.position,bore.normalized,12);
                    b.Audio.Fire();
                }
                else if(flash) b.Audio.CutCharge(); // A late shot still ends the charge before the next audio tick.
                g.Locked=r.ReadBoolean();g.Aligned=r.ReadBoolean();g.Ammo=(Round)r.ReadByte();g.AP=r.ReadByte();g.Charge=r.ReadSingle();b.Screen.Wait=r.ReadSingle();g.Nuclear=r.ReadByte();g.FlakRounds=r.ReadByte();
                b.Console.RemoteLock=r.ReadUInt32();
                g.FixedPoint=r.ReadBoolean();g.FireRequested=r.ReadBoolean();
                g.Point=new GlobalPosition(r.ReadSingle(),Datum.SeaLevel.y,r.ReadSingle());g.Desired=r.ReadSingle();
                if(Remote && boatId==p.Boat && clearSequence!=0)
                {
                    if(p.Ticket<clearSequence) g.ClearTarget();
                    else clearSequence=0;
                }
                b.Planes.Fairlead=r.ReadSingle();b.Planes.DecoyDoor=r.ReadSingle();b.Planes.RemoteTow=r.ReadSingle();
                b.Drones.RemoteStatus=(K99BDroneCatapult.Status)r.ReadByte();
                b.PD.Enable(b.Active);
                for(int i=0;i<10;i++)
                {
                    uint target=r.ReadUInt32();
                    NetworkIdentity obj;
                    b.PD.Assign(i,target!=0 && client!=null && client.World!=null && client.World.TryGetIdentity(target,out obj) && obj?obj.GetComponent<Unit>():null);
                }
                b.Damage.Health=r.ReadSingle();
                foreach(var part in b.Damage.Parts.Values) part.hitPoints=r.ReadSingle();
                b.Drones.Mode=(K99BDroneCatapult.Command)r.ReadByte();b.Console.RemoteAir=r.ReadByte();
                foreach(var x in b.Drones.Bays)
                {
                    x.Stock=r.ReadByte();x.Released=r.ReadBoolean();x.Clip=r.ReadByte();x.Frame=r.ReadSingle();
                }
                for(int i=0;i<352;i+=8)
                {
                    int mask=r.ReadByte();
                    for(int j=0;j<8;j++) if((mask&(1<<j))!=0) b.Vls.Spent.Add(b.Vls.Cells[i+j].Id);
                }
                foreach(var s in b.Vls.Pending) b.Rig.Sample(5,1,n=>n==b.Vls.Cells[s.Index].Hatch);
                b.Vls.Pending.Clear();
                int count=r.ReadByte();
                for(int i=0;i<count;i++) b.Vls.Pending.Add(new K99BVlsController.Salvo{Index=r.ReadUInt16(),Frame=r.ReadSingle()});
                if(r.BaseStream.Length-r.BaseStream.Position>=10)
                    for(int i=0;i<10;i++) b.Planes.ReceiveDoor(i,r.ReadByte());
                bool wasCharging=b.Screen.Charging;
                ReadRoof(r,b,current);
                ReadIntegrity(r,b.Damage);
                if(r.BaseStream.Length-r.BaseStream.Position>=8) {b.Damage.RailSeconds=r.ReadSingle();b.Damage.RadarSeconds=r.ReadSingle();}
                if(!wasCharging && b.Screen.Charging)
                {
                    b.Screen.Origin=b.Boat.Ship.GlobalPosition();
                    b.Screen.PresentCharge();
                }
                else if(wasCharging && !b.Screen.Charging) b.Screen.Cancel();
                if(!current && b.Audio!=null) b.Audio.Prime();
            }
        }
    }
}
