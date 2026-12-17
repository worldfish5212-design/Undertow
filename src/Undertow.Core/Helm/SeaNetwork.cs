using System;
using System.Collections.Generic;
using System.IO;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using Undertow.Acoustics;
using Undertow.Platform;
using Undertow.Stores;
using Undertow.Content;
using Undertow.Display;
using Undertow.Tracks;

namespace Undertow.Helm
{
    // Host-only, reliable. Id means ship NetId for a pose and HQ NetId for a field.
    internal sealed class SeaFrame
    {
        internal enum Event : byte {Hull,Field,Burst}
        internal Event Kind;
        internal uint Serial,Id;
        internal GlobalPosition Position;
        internal float Depth,Heading,Yield;
        internal bool Surface,Targetable,Observed,Hit,MaskOnly;
        internal string Model;
        static readonly string[] models={"DCB-200","DCB-500","DCB-1500","DCB-C6","DCB-N15"};
        internal List<Buoy> Buoys;
        internal List<Track> Contacts;
        internal static void Write(NetworkWriter w,SeaFrame m)
        {
            w.WriteByte((byte)m.Kind); w.WriteUInt32(m.Serial);w.WriteUInt32(m.Id);
            if(m.Kind!=Event.Field)
            {
                w.WriteSingle(m.Position.x);w.WriteSingle(m.Position.y);w.WriteSingle(m.Position.z);
                w.WriteSingle(m.Depth);
                if(m.Kind==Event.Hull)
                {
                    w.WriteSingle(m.Heading);
                    w.WriteByte((byte)((m.Surface?1:0)|(m.Targetable?2:0)|(m.Observed?4:0)|(m.MaskOnly?8:0)));
                }
                else {w.WriteByte((byte)Array.IndexOf(models,m.Model));w.WriteSingle(m.Yield);w.WriteByte((byte)(m.Hit?1:0));}
                return;
            }
            w.WriteByte((byte)m.Buoys.Count);
            foreach(var b in m.Buoys)
            {
                w.WriteUInt32((uint)b.Number);w.WriteUInt32((uint)b.OwnerId);
                w.WriteByte((byte)b.Type);w.WriteByte((byte)b.State);
                w.WriteByte((byte)((b.Pinging?1:0)|(b.Heard?2:0)));
                w.WriteSingle((float)b.X);w.WriteSingle((float)b.Z);
                w.WriteSingle(b.OrderedDepth);w.WriteSingle(b.Depth);w.WriteSingle(b.TargetDepth);
            }
            w.WriteByte((byte)m.Contacts.Count);
            foreach(var t in m.Contacts)
            {
                w.WriteUInt32((uint)t.Id);w.WriteSingle((float)t.X);w.WriteSingle((float)t.Z);
                w.WriteSingle(t.SemiMajor);w.WriteSingle(t.SemiMinor);w.WriteSingle(t.AxisDeg);
                w.WriteByte((byte)t.Class);w.WriteByte((byte)t.Iff);w.WriteByte((byte)t.Solution);
                w.WriteSingle(t.SolutionPct);w.WriteByte((byte)(t.Coasting?1:0));
            }
        }
        internal static SeaFrame Read(NetworkReader r)
        {
            var m=new SeaFrame{Kind=(Event)r.ReadByte(),Serial=r.ReadUInt32(),Id=r.ReadUInt32()};
            if(m.Kind!=Event.Field)
            {
                m.Position=new GlobalPosition(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());m.Depth=r.ReadSingle();
                if(m.Kind==Event.Hull)
                {
                    m.Heading=r.ReadSingle();byte f=r.ReadByte();
                    m.Surface=(f&1)!=0;m.Targetable=(f&2)!=0;m.Observed=(f&4)!=0;m.MaskOnly=(f&8)!=0;
                }
                else
                {
                    int key=r.ReadByte();
                    if(key>=models.Length) throw new InvalidDataException("DCB model");
                    m.Model=models[key];m.Yield=r.ReadSingle();m.Hit=r.ReadByte()!=0;
                    if(m.Kind!=Event.Burst || DepthChargeShock.SpecFor(m.Model)==null) throw new InvalidDataException("DCB model");
                }
                return m;
            }
            m.Buoys=new List<Buoy>();m.Contacts=new List<Track>();
            int count=r.ReadByte();
            if(count>BuoyField.PerSide) throw new InvalidDataException("Buoy count");
            for(int i=0;i<count;i++)
            {
                var b=new Buoy{Number=(int)r.ReadUInt32(),OwnerId=(int)r.ReadUInt32(),Type=(BuoyType)r.ReadByte(),State=(BuoyState)r.ReadByte()};
                int flags=r.ReadByte();b.Pinging=(flags&1)!=0;b.Heard=(flags&2)!=0;
                b.X=r.ReadSingle();b.Z=r.ReadSingle();b.OrderedDepth=r.ReadSingle();b.Depth=r.ReadSingle();b.TargetDepth=r.ReadSingle();
                m.Buoys.Add(b);
            }
            count=r.ReadByte();
            for(int i=0;i<count;i++)
            {
                var t=new Track{Id=(int)r.ReadUInt32(),X=r.ReadSingle(),Z=r.ReadSingle(),Empty=false,
                    SemiMajor=r.ReadSingle(),SemiMinor=r.ReadSingle(),AxisDeg=r.ReadSingle(),
                    Class=(TrackClass)r.ReadByte(),Iff=(TrackIff)r.ReadByte(),Solution=(TrackSolution)r.ReadByte(),
                    SolutionPct=r.ReadSingle(),Coasting=r.ReadByte()!=0};
                t.Label="T"+t.Id.ToString("000");t.MapX=t.X;t.MapZ=t.Z;
                t.MapText=TacticalMapSonarLayer.FormatMapTrackLabel(t);
                m.Contacts.Add(t);
            }
            return m;
        }
        internal bool Append(uint faction,int side,MapSnapshot map,bool shared)
        {
            if(Buoys==null || faction!=Id || side<0) return false;
            foreach(var b in Buoys) {b.Side=side;map.AddBuoy(b,true);}
            if(shared) map.Contacts.AddRange(Contacts);
            return true;
        }
        internal void Play()
        {
            var at=Position.ToLocalPosition();
            if(DepthChargeShock.IsNuclearDepthBomb(Model))
                NuclearEffects.DetonateNuclear(at,default(PersistentID),Yield,false,false);
            else OrdnanceEffects.DepthChargeEffect(at,DepthChargeShock.SpecFor(Model).EffectScale,Hit);
        }
    }

    internal sealed partial class HelmNetwork
    {
        uint seaSerial,lastSea;
        float nextHull,nextField;
        internal SeaFrame Field;
        internal void BuoysChanged() {nextField=0;}
        static void RegisterSea()
        {
            MessagePacker.RegisterMessage<SeaFrame>();
            Writer<SeaFrame>.Write=SeaFrame.Write;Reader<SeaFrame>.Read=SeaFrame.Read;
        }
        void BindSea(MessageHandler handler)
        {
            lastSea=0;Field=null;
            if(clientHandler!=null) clientHandler.UnregisterHandler<SeaFrame>();
            if(handler!=null) handler.RegisterHandler<SeaFrame>(ReceiveSea,false);
        }
        void ReceiveSea(INetworkPlayer peer,SeaFrame m)
        {
            if(server!=null || client==null || !ReferenceEquals(peer,client.Player) || m.Serial<=lastSea) return;
            lastSea=m.Serial;
            if(m.Kind==SeaFrame.Event.Burst) {m.Play();return;}
            if(m.Kind==SeaFrame.Event.Field)
            {
                FactionHQ hq;
                if(!GameManager.GetLocalHQ(out hq) || !hq || m.Id!=hq.NetId) return;
                Field=m;MapSnapshot.Shared.Reset();return;
            }
            NetworkIdentity id;
            if(!client.World.TryGetIdentity(m.Id,out id) || !id) return;
            var p=id.GetComponent<SubmarinePlatform>();
            if(p && p.Ship && !p.Ship.IsServer && p.Fortress && !p.Ship.disabled) p.ReceiveHull(m);
        }
        internal void PublishBurst(Vector3 at,DepthChargeSpec spec,bool hit)
        {
            if(server==null) return;
            var m=new SeaFrame{Kind=SeaFrame.Event.Burst,Serial=++seaSerial,Position=at.ToGlobalPosition(),Depth=Datum.LocalSeaY-at.y,
                Model=spec.Model,Yield=DepthChargeShock.IsNuclearDepthBomb(spec.Model)?DepthChargeShock.NuclearYieldKt:spec.MassKg,Hit=hit};
            foreach(var peer in server.AuthenticatedPlayers)
                if(RackPeerReady(peer)) try {peer.Send(m,Channel.Reliable);}
                catch(Exception ex){UndertowPlugin.Log.LogWarning("Depth charge replication "+ex.Message);}
        }
        internal static SeaFrame CaptureField(AcousticDriver d,FactionHQ hq,uint serial)
        {
            var m=new SeaFrame{Kind=SeaFrame.Event.Field,Id=hq.NetId,Serial=serial,Buoys=new List<Buoy>(),Contacts=new List<Track>()};
            int side=d.SideNumber(hq);
            foreach(var b in d.Buoys.Buoys)
                if(b.Side==side && b.State!=BuoyState.Spent) m.Buoys.Add(b);
            if(m.Buoys.Count!=0)
            {
                d.SnapshotContacts(d.PictureOf(hq),m.Contacts);
                if(m.Contacts.Count>128) m.Contacts.RemoveRange(128,m.Contacts.Count-128);
            }
            return m;
        }
        void PublishSea()
        {
            if(server==null) return;
            var d=AcousticDriver.Instance;
            float now=Time.unscaledTime;
            bool hull=now>=nextHull,field=now>=nextField && d && d.World!=null && d.Buoys!=null;
            if(!hull && !field) return;
            if(hull) nextHull=now+.125f;
            if(field) nextField=now+.75f;
            foreach(var peer in server.AuthenticatedPlayers)
            {
                Player pilot;
                if(!RackPeerReady(peer) || !PlayerHelper.TryGetPlayer(peer,out pilot) || !pilot || !pilot.HQ) continue;
                var hq=pilot.HQ;
                if(field) peer.Send(CaptureField(d,hq,++seaSerial),Channel.Reliable);
                if(!hull) continue;
                foreach(var p in SubmarineRegistry.All)
                {
                    if(!p || !p.Fortress || !p.HasDepth || !p.Ship || !p.Ship.IsServer || p.Ship.disabled) continue;
                    TrackingInfo t;
                    bool seen=hq.trackingDatabase.TryGetValue(p.Ship.persistentID,out t) && t!=null && t.Observed();
                    bool friendly=hq==p.Ship.NetworkHQ;
                    // Send the sensor mask even when the client's stale depth has
                    // suppressed every tracking update. Never disclose a hidden position.
                    if(!friendly && (!p.StockTargetable || !seen))
                    {
                        peer.Send(new SeaFrame{Kind=SeaFrame.Event.Hull,Serial=++seaSerial,Id=p.Ship.NetId,
                            MaskOnly=true,Targetable=p.StockTargetable,Surface=p.Surfaced},Channel.Reliable);
                        continue;
                    }
                    peer.Send(new SeaFrame{Kind=SeaFrame.Event.Hull,Serial=++seaSerial,Id=p.Ship.NetId,Position=p.Ship.GlobalPosition(),
                        Heading=p.HeadingDeg,Depth=p.Depth,Surface=p.Surfaced,Targetable=p.StockTargetable,Observed=seen},Channel.Reliable);
                }
            }
        }
    }
}
