using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using Undertow.Acoustics;
using Undertow.Platform;
using Undertow.Stores;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Helm
{
    internal struct SubmarineWireOrder
    {
        internal const byte FlagBearing = 1, FlagDepth = 2;
        internal byte Flags;
        internal uint Ticket, Boat, WireId;
        internal float BearingDeg, DepthM;

        internal static bool ValidFlags(byte flags)
        {
            return flags != 0 && (flags & ~(FlagBearing | FlagDepth)) == 0;
        }

        internal bool ApplyTo(TorpedoRun run)
        {
            if (WireId == 0 || WireId != run.WireRunId || !run.WireIntact || !ValidFlags(Flags)) return false;
            if ((Flags & FlagBearing) != 0) run.OrderWireBearing(BearingDeg);
            if ((Flags & FlagDepth) != 0) run.OrderWireDepth(DepthM);
            return true;
        }

        internal static void Write(NetworkWriter w, SubmarineWireOrder m)
        {
            if (!ValidFlags(m.Flags)) throw new FormatException("Invalid wire order flags");
            w.WriteByte(m.Flags);
            w.WriteUInt32(m.Ticket);
            w.WriteUInt32(m.Boat);
            w.WriteUInt32(m.WireId);
            w.WriteSingle(m.BearingDeg);
            w.WriteSingle(m.DepthM);
        }

        internal static SubmarineWireOrder Read(NetworkReader r)
        {
            byte flags = r.ReadByte();
            if (!ValidFlags(flags)) throw new FormatException("Invalid wire order flags");
            return new SubmarineWireOrder
            {
                Flags = flags,
                Ticket = r.ReadUInt32(),
                Boat = r.ReadUInt32(),
                WireId = r.ReadUInt32(),
                BearingDeg = r.ReadSingle(),
                DepthM = r.ReadSingle()
            };
        }
    }

    internal struct WireGuideItem
    {
        internal uint WireId;
        internal uint BodyNetId, BodyPersistentId;
        internal float X, Z, HeadingDeg, DepthM, OrderedBearingDeg, OrderedDepthM;
        internal bool Intact;
        internal string Model;

        internal static void Write(NetworkWriter w, WireGuideItem m)
        {
            w.WriteUInt32(m.WireId);
            w.WriteSingle(m.X);
            w.WriteSingle(m.Z);
            w.WriteSingle(m.HeadingDeg);
            w.WriteSingle(m.DepthM);
            w.WriteSingle(m.OrderedBearingDeg);
            w.WriteSingle(m.OrderedDepthM);
            bool extended = m.BodyNetId != 0 || m.BodyPersistentId != 0;
            w.WriteByte((byte)((m.Intact ? 1 : 0) | (extended ? 128 : 0)));
            ChartText.Write(w, m.Model);
            if (extended) { w.WriteUInt32(m.BodyNetId); w.WriteUInt32(m.BodyPersistentId); }
        }

        internal static WireGuideItem Read(NetworkReader r)
        {
            var item = new WireGuideItem
            {
                WireId = r.ReadUInt32(),
                X = r.ReadSingle(),
                Z = r.ReadSingle(),
                HeadingDeg = r.ReadSingle(),
                DepthM = r.ReadSingle(),
                OrderedBearingDeg = r.ReadSingle(),
                OrderedDepthM = r.ReadSingle()
            };
            byte flags = r.ReadByte();
            item.Intact = (flags & 1) != 0;
            item.Model = ChartText.Read(r);
            if ((flags & 128) != 0) { item.BodyNetId = r.ReadUInt32(); item.BodyPersistentId = r.ReadUInt32(); }
            return item;
        }
    }

    internal struct WireGuideState
    {
        internal const int Limit = 16;
        internal uint Ticket, Boat;
        internal WireGuideItem[] Items;

        internal static void Write(NetworkWriter w, WireGuideState state)
        {
            int count = state.Items == null ? 0 : Math.Min(Limit, state.Items.Length);
            w.WriteUInt32(state.Ticket);
            w.WriteUInt32(state.Boat);
            w.WriteByte((byte)count);
            for (int i = 0; i < count; i++) WireGuideItem.Write(w, state.Items[i]);
        }

        internal static WireGuideState Read(NetworkReader r)
        {
            var state = new WireGuideState { Ticket = r.ReadUInt32(), Boat = r.ReadUInt32() };
            int count = r.ReadByte();
            if (count > Limit) throw new FormatException("Invalid wire count");
            state.Items = new WireGuideItem[count];
            for (int i = 0; i < count; i++) state.Items[i] = WireGuideItem.Read(r);
            return state;
        }
    }

    internal enum ChartAction : byte { Poll, Launch, Observe, Active, Radar, Periscope, Esm, Comms, HouseMasts }

    // Limit individual UTF-8 fields so an order or an eight-contact page has a bounded wire size.
    internal static class ChartText
    {
        internal static void Write(NetworkWriter w,string value)
        {
            value=value ?? string.Empty;
            if (value.Length>128) value=value.Substring(0,128);
            var bytes=System.Text.Encoding.UTF8.GetBytes(value);
            w.WriteUInt16((ushort)bytes.Length);
            foreach (byte b in bytes) w.WriteByte(b);
        }

        internal static string Read(NetworkReader r)
        {
            int count=r.ReadUInt16();
            if (count>512) throw new FormatException("Invalid helm chart text length");
            if (count==0) return string.Empty;
            var bytes=new byte[count];
            for(int i=0;i<count;i++) bytes[i]=r.ReadByte();
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
    }

    internal struct ChartOrder
    {
        internal uint Ticket, Boat, Serial, Observed;
        internal ChartAction Action;
        internal bool OverrideSearch;
        internal int Track;
        internal string Model;
        internal float X,Z;
        internal static void Write(NetworkWriter w,ChartOrder m)
        {
            w.WriteUInt32(m.Ticket); w.WriteUInt32(m.Boat); w.WriteUInt32(m.Serial); w.WriteByte((byte)((int)m.Action|(m.OverrideSearch?128:0)));
            if (m.Action==ChartAction.Observe) w.WriteUInt32(m.Observed);
            if (m.Action!=ChartAction.Launch) return;
            ChartText.Write(w,m.Model); w.WriteInt32(m.Track); w.WriteSingle(m.X); w.WriteSingle(m.Z);
        }
        internal static ChartOrder Read(NetworkReader r)
        {
            var m=new ChartOrder {Ticket=r.ReadUInt32(),Boat=r.ReadUInt32(),Serial=r.ReadUInt32(),Action=(ChartAction)r.ReadByte()};
            m.OverrideSearch=((int)m.Action&128)!=0;
            m.Action=(ChartAction)((int)m.Action&127);
            if (m.Action==ChartAction.Observe) m.Observed=r.ReadUInt32();
            if (m.Action==ChartAction.Launch) {m.Model=ChartText.Read(r);m.Track=r.ReadInt32();m.X=r.ReadSingle();m.Z=r.ReadSingle();}
            return m;
        }
    }

    // A private display snapshot. Only the measured plot and the operator's labels cross the wire.
    internal struct ChartPage
    {
        internal uint Ticket;
        internal bool First,Last,Active;
        internal int Select, Pings;
        internal float Radial;
        internal string Zh,En;
        internal Track[] Rows;
        internal double Now;
        internal BearingMark[] History;
        internal const int HistoryLimit=32;
        internal static void Write(NetworkWriter w,ChartPage m)
        {
            w.WriteUInt32(m.Ticket); w.WriteByte((byte)((m.First?1:0)|(m.Last?2:0)|(m.Active?4:0)));
            w.WriteInt32(m.Select); w.WriteInt32(m.Pings); w.WriteSingle(m.Radial); ChartText.Write(w,m.Zh); ChartText.Write(w,m.En);
            if (m.Rows != null && m.Rows.Length > 8) throw new FormatException("Invalid helm chart page size");
            w.WriteByte((byte)(m.Rows==null ? 0 : m.Rows.Length));
            int history=m.History==null ? 0 : m.History.Length;
            if (history>HistoryLimit) throw new FormatException("Invalid chart history");
            w.WriteByte((byte)history);
            for (int i=0;i<history;i++)
            {
                var mark=m.History[i];
                w.WriteInt32(mark.TrackId); w.WriteInt32(mark.SensorId); w.WriteByte(mark.Kind);
                w.WriteSingle(mark.Bearing); w.WriteSingle((float)Math.Max(0,m.Now-mark.Time));
            }
            if (m.Rows==null) return;
            foreach (var t in m.Rows)
            {
                w.WriteSingle((float)Math.Max(0,m.Now-t.Updated));
                w.WriteSingle((float)Math.Max(0,m.Now-t.LastRange));
                w.WriteInt32(t.Id); ChartText.Write(w,t.Label); ChartText.Write(w,t.IdentifiedName); ChartText.Write(w,t.SensorTag);
                w.WriteSingle((float)t.X); w.WriteSingle((float)t.Z); w.WriteSingle(t.SemiMajor); w.WriteSingle(t.SemiMinor);
                w.WriteSingle(t.AxisDeg); w.WriteSingle(t.SolutionPct); w.WriteByte((byte)t.Quality);
                w.WriteByte((byte)t.Iff); w.WriteByte((byte)t.Class); w.WriteByte((byte)t.Kind); w.WriteByte((byte)t.Solution);
                w.WriteByte((byte)((t.Coasting?1:0)|(t.HasMotion?2:0)|(t.Ambiguous?4:0)|(t.TorpedoBand?8:0)|(t.DirectFix?16:0)));
                w.WriteSingle(t.CourseDeg); w.WriteSingle(t.SpeedKnots); w.WriteSingle((float)t.MirrorX); w.WriteSingle((float)t.MirrorZ);
            }
        }
        internal static ChartPage Read(NetworkReader r)
        {
            var m=new ChartPage {Ticket=r.ReadUInt32()};
            int flags=r.ReadByte();
            m.First=(flags&1)!=0; m.Last=(flags&2)!=0; m.Active=(flags&4)!=0;
            m.Select=r.ReadInt32(); m.Pings=r.ReadInt32(); m.Radial=r.ReadSingle(); m.Zh=ChartText.Read(r); m.En=ChartText.Read(r);
            int count=r.ReadByte();
            if (count>8) throw new FormatException("Invalid helm chart page size");
            int history=r.ReadByte();
            if (history>HistoryLimit) throw new FormatException("Invalid chart history");
            m.History=new BearingMark[history];
            for (int i=0;i<history;i++)
                m.History[i]=new BearingMark { TrackId=r.ReadInt32(),SensorId=r.ReadInt32(),Kind=r.ReadByte(),
                    Bearing=r.ReadSingle(),Time=-r.ReadSingle() };
            m.Rows=new Track[count];
            for (int i=0;i<count;i++)
            {
                var t=new Track {Updated=-r.ReadSingle(),LastRange=-r.ReadSingle(),Empty=false,Id=r.ReadInt32(),Label=ChartText.Read(r),IdentifiedName=ChartText.Read(r),SensorTag=ChartText.Read(r),
                    X=r.ReadSingle(),Z=r.ReadSingle(),SemiMajor=r.ReadSingle(),SemiMinor=r.ReadSingle(),AxisDeg=r.ReadSingle(),
                    SolutionPct=r.ReadSingle(),Quality=r.ReadByte(),Iff=(TrackIff)r.ReadByte(),Class=(TrackClass)r.ReadByte(),
                    Kind=(SourceKind)r.ReadByte(),Solution=(TrackSolution)r.ReadByte()};
                flags=r.ReadByte();
                t.DirectFix=(flags&16)!=0; t.Coasting=(flags&1)!=0; t.HasMotion=(flags&2)!=0; t.Ambiguous=(flags&4)!=0; t.TorpedoBand=(flags&8)!=0;
                t.CourseDeg=r.ReadSingle(); t.SpeedKnots=r.ReadSingle(); t.MirrorX=r.ReadSingle(); t.MirrorZ=r.ReadSingle();
                m.Rows[i]=t;
            }
            return m;
        }
    }

    internal sealed partial class HelmNetwork
    {
        internal WireGuideItem[] RemoteWires = new WireGuideItem[0];
        internal uint SelectedRemoteWire;
        private bool receivingChart;

        internal static bool ValidWireOrder(float bearing, float depth)
        {
            return HelmNetworkAudit.Finite(bearing) && depth >= 0f && depth <= 1000f;
        }

        private void ReceiveSubmarineWireOrder(INetworkPlayer peer, SubmarineWireOrder order)
        {
            Seat seat;
            if (server == null || !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady ||
                !seats.TryGetValue(peer, out seat) || seat.Ticket != order.Ticket || seat.Id != order.Boat ||
                !SeatValid(peer, seat) || !ValidWireOrder(order.BearingDeg, order.DepthM)) return;
            foreach (var run in TorpedoRun.LiveWireRunsFor(seat.Boat.Ship))
                if (order.ApplyTo(run)) return;
        }

        private static void SendWireState(INetworkPlayer peer, Seat seat)
        {
            var items = new List<WireGuideItem>();
            foreach (var run in TorpedoRun.LiveWireRunsFor(seat.Boat.Ship))
            {
                WireGuideItem item;
                if (!TryBuildWireItem(run, out item)) continue;
                Unit body = seat.Extended ? run.WireBodyUnit : null;
                if (body)
                {
                    item.BodyNetId = body.NetId;
                    if (body.persistentID.IsValid) item.BodyPersistentId = body.persistentID.Id;
                }
                items.Add(item);
                if (items.Count == WireGuideState.Limit) break;
            }
            peer.Send(new WireGuideState { Ticket = seat.Ticket, Boat = seat.Id, Items = items.ToArray() }, Channel.Reliable);
        }

        internal static bool TryBuildWireItem(TorpedoRun run, out WireGuideItem item)
        {
            item = default(WireGuideItem);
            Vector3 pos;
            if (!run.WireIntact || !run.TryGetWirePosition(out pos)) return false;
            var guide = run.WireGuide;
            item = new WireGuideItem { WireId = run.WireRunId, Model = run.Model, Intact = true,
                X = pos.x, Z = pos.z, DepthM = Math.Max(0f, -pos.y), HeadingDeg = run.Motion.YawDeg,
                OrderedBearingDeg = guide.HasCustomWaypoint ? AcousticModel.Bearing(pos.x, pos.z, guide.WaypointX, guide.WaypointZ) : run.Motion.YawDeg,
                OrderedDepthM = guide.OrderedDepthM };
            return true;
        }

        internal static bool ValidWireItem(WireGuideItem item)
        {
            return item.WireId != 0 && HelmNetworkAudit.ValidWorldCoordinate(item.X, item.Z) &&
                HelmNetworkAudit.Finite(item.HeadingDeg) && HelmNetworkAudit.Finite(item.DepthM) && item.DepthM >= 0 &&
                ValidWireOrder(item.OrderedBearingDeg, item.OrderedDepthM);
        }

        private void ReceiveWireGuideState(INetworkPlayer sender, WireGuideState state)
        {
            if (client == null || !ReferenceEquals(sender, client.Player) || !Remote || state.Ticket != ticket ||
                state.Boat != boatId || state.Items == null || state.Items.Length > WireGuideState.Limit) return;
            foreach (var item in state.Items) if (!ValidWireItem(item)) return;
            RemoteWires = Array.FindAll(state.Items, item => item.Intact);
            if (!Array.Exists(RemoteWires, item => item.WireId == SelectedRemoteWire)) SelectedRemoteWire = 0;
        }

        internal bool SteerRemoteWire(float bearing, float depth, byte flags)
        {
            if (!Remote || !FleetSupported() || SelectedRemoteWire == 0 || !SubmarineWireOrder.ValidFlags(flags) || !ValidWireOrder(bearing, depth)) return false;
            int index = Array.FindIndex(RemoteWires, item => item.WireId == SelectedRemoteWire);
            if (index < 0) return false;
            client.Send(new SubmarineWireOrder { Ticket = ticket, Boat = boatId, WireId = SelectedRemoteWire, Flags = flags,
                BearingDeg = bearing, DepthM = depth }, Channel.Reliable);
            if ((flags & SubmarineWireOrder.FlagBearing) != 0) RemoteWires[index].OrderedBearingDeg = bearing;
            if ((flags & SubmarineWireOrder.FlagDepth) != 0) RemoteWires[index].OrderedDepthM = depth;
            return true;
        }

        private AcousticCarrier remoteChart;
        private readonly List<Track> pendingRows=new List<Track>();
        private uint chartSerial;
        private float nextChart;
        private int heardPings=-1;
        internal bool ChartActive {get;private set;}
        internal AcousticCarrier Chart
        {
            get
            {
                if (!Remote || !requested || remoteChart==null) return null;
                var pos=requested.Ship.GlobalPosition();
                remoteChart.Source.X=pos.x; remoteChart.Source.Z=pos.z;
                remoteChart.Source.HeadingDeg=requested.transform.eulerAngles.y;
                remoteChart.Source.SpeedKnots=State.Speed;
                return remoteChart;
            }
        }
        internal void ChartCommand(ChartOrder order)
        {
            if (!Remote || !FleetSupported()) return;
            order.Boat=boatId; order.Ticket=ticket; order.Serial=++chartSerial;
            if(order.Action==ChartAction.Launch && HelmStation.AtHelm)
            {
                var ship=HelmStation.Instance.Boat.Ship;
                order.OverrideSearch=TorpedoSearchPattern.For(ship,order.Model)!=TorpedoSearchPattern.Select(order.Model,TorpedoSearchPattern.Faction(ship));
            }
            client.Send(order,Channel.Reliable);
        }
        private void PollChart()
        {
            if (!Remote || Time.unscaledTime<nextChart) return;
            nextChart=Time.unscaledTime+1f;
            ChartCommand(new ChartOrder {Action=ChartAction.Poll});
        }
        private void ReceiveChartOrder(INetworkPlayer peer,ChartOrder order)
        {
            Seat seat;
            if (server==null || !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady || !seats.TryGetValue(peer,out seat) || seat.Ticket!=order.Ticket || seat.Id!=order.Boat ||
                order.Serial<=seat.LastChartOrder || !SeatValid(peer,seat)) return;
            seat.LastChartOrder=order.Serial;
            var driver=AcousticDriver.Instance;
            var boat=seat.Boat;
            var carrier=driver && driver.World!=null ? driver.CarrierOf(boat.Ship) : null;
            double now=Time.unscaledTime;
            if(order.Action>=ChartAction.Radar && order.Action<=ChartAction.HouseMasts)
            {
                if(boat.Masts==null) return;
                if(order.Action==ChartAction.HouseMasts) {boat.Masts.LowerAll();return;}
                var kind=order.Action==ChartAction.Radar?MastKind.Radar:order.Action==ChartAction.Esm?MastKind.Esm:
                    order.Action==ChartAction.Comms?MastKind.Comms:MastKind.Periscope;
                if(boat.Masts.Ordered(kind) || boat.Depth<=boat.Spec.PeriscopeDepth+5f) boat.Masts.Toggle(kind);
                return;
            }
            if (order.Action==ChartAction.Launch)
            {
                if (order.Track == 0 && !HelmNetworkAudit.ValidWorldCoordinate(order.X, order.Z)) return;
                if (now<seat.NextChartAction) return;
                seat.NextChartAction=now+.20;
                string zh,en;
                var point=order.Track==0 ? (GlobalPosition?)new GlobalPosition(order.X,Datum.SeaLevel.y,order.Z) : null;
                TorpedoRun.LaunchForSeat(boat,order.Model,order.Track,point,out zh,out en,order.OverrideSearch);
                peer.Send(new ChartPage {Ticket=seat.Ticket,Zh=zh,En=en},Channel.Reliable);
                return;
            }

            int select=0;
            if (order.Action==ChartAction.Poll)
            {
                if (now<seat.NextChartPoll) return;
                seat.NextChartPoll=now+.75;
                SendWireState(peer, seat);
                if (carrier == null || carrier.Own == null) return;
            }
            else
            {
                if (carrier == null || carrier.Own == null || now<seat.NextChartAction) return;
                seat.NextChartAction=now+.15;
                SendWireState(peer, seat);
                if (order.Action==ChartAction.Active) driver.SetActiveSonar(carrier,!driver.ActiveSonar(carrier));
                else if (order.Action==ChartAction.Observe)
                {
                    if (!Display.SubmarineMapFog.AllowsLiveFactionIntel(boat) || !boat.Ship.NetworkHQ ||
                        boat.Ship.NetworkHQ.trackingDatabase == null) return;
                    foreach (var info in boat.Ship.NetworkHQ.trackingDatabase.Values)
                    {
                        Unit target;
                        if (info==null || !info.Observed() || !info.TryGetUnit(out target) || !target || target.disabled ||
                            target.NetId!=order.Observed || target.NetworkHQ==boat.Ship.NetworkHQ) continue;
                        var t=MapStorePoint.Observe(driver,carrier,info,target);
                        if (t!=null) select=t.Id;
                        break;
                    }
                }
                else return;
            }
            var bow=carrier.Sensors.Find(s=>s.Spec.Kind==SensorKind.BowArray);
            var tracks=carrier.Own.Tracks.FindAll(t=>!t.Empty && !t.Dropped);
            for (int i=0;;i+=8)
            {
                int count=Math.Min(8,tracks.Count-i);
                bool last=i+count==tracks.Count;
                peer.Send(new ChartPage {Ticket=seat.Ticket,First=i==0,Last=last,Active=driver.ActiveSonar(carrier),
                    Pings=bow==null ? 0 : bow.Pings,Radial=bow != null && HelmNetworkAudit.Finite(bow.EchoRadialKnots) ? bow.EchoRadialKnots : 0f,
                    Now=driver.World.Now,History=last ? RecentBearings(carrier.Own,driver.World.Now) : null,
                    Rows=tracks.GetRange(i,count).ToArray(),Select=select},Channel.Reliable);
                if (last) break;
            }
        }
        internal static BearingMark[] RecentBearings(TrackPicture picture,double now)
        {
            var marks=picture.Bearings;
            int first=marks.Count;
            while (first>0 && marks.Count-first<ChartPage.HistoryLimit && now-marks[first-1].Time<=TrackPicture.BearingLife) first--;
            return marks.GetRange(first,marks.Count-first).ToArray();
        }

        internal static void ApplySnapshot(TrackPicture picture,List<Track> rows,BearingMark[] history,double now)
        {
            var live=new HashSet<int>();
            foreach (var row in rows)
            {
                live.Add(row.Id);
                var t=picture.Find(row.Id);
                if (t==null) { t=new Track { Id=row.Id,Empty=false }; picture.Tracks.Add(t); }
                t.Label=row.Label; t.IdentifiedName=row.IdentifiedName; t.SensorTag=row.SensorTag;
                t.X=row.X; t.Z=row.Z; t.SemiMajor=row.SemiMajor; t.SemiMinor=row.SemiMinor; t.AxisDeg=row.AxisDeg;
                t.SolutionPct=row.SolutionPct; t.Quality=row.Quality; t.Iff=row.Iff; t.Class=row.Class; t.Kind=row.Kind;
                t.Solution=row.Solution; t.Coasting=row.Coasting; t.HasMotion=row.HasMotion; t.Ambiguous=row.Ambiguous;
                t.DirectFix=row.DirectFix; t.TorpedoBand=row.TorpedoBand; t.CourseDeg=row.CourseDeg; t.SpeedKnots=row.SpeedKnots;
                t.MirrorX=row.MirrorX; t.MirrorZ=row.MirrorZ; t.Updated=now+row.Updated; t.LastRange=now+row.LastRange;
            }
            for (int i=picture.Tracks.Count-1;i>=0;i--)
                if (!live.Contains(picture.Tracks[i].Id)) { picture.Tracks[i].Dropped=true; picture.Tracks.RemoveAt(i); }
            picture.Bearings.Clear();
            if (history == null) return;
            foreach (var item in history)
            {
                var mark=item;
                mark.Time+=now;
                picture.Bearings.Add(mark);
            }
        }

        internal static bool ValidChartPage(ChartPage page)
        {
            if (!HelmNetworkAudit.Finite(page.Radial)) return false;
            if (page.History != null)
                foreach (var m in page.History)
                    if (!HelmNetworkAudit.Finite(m.Bearing) || !HelmNetworkAudit.Finite(m.Time)) return false;
            if (page.Rows != null)
                foreach (var t in page.Rows)
                    if (t == null || !HelmNetworkAudit.ValidWorldCoordinate((float)t.X, (float)t.Z) ||
                        !HelmNetworkAudit.ValidWorldCoordinate((float)t.MirrorX, (float)t.MirrorZ) ||
                        !HelmNetworkAudit.Finite(t.SemiMajor) || t.SemiMajor < 0 ||
                        !HelmNetworkAudit.Finite(t.SemiMinor) || t.SemiMinor < 0 || !HelmNetworkAudit.Finite(t.AxisDeg) ||
                        !HelmNetworkAudit.Finite(t.CourseDeg) || !HelmNetworkAudit.Finite(t.SpeedKnots) ||
                        !HelmNetworkAudit.Finite(t.SolutionPct) || !HelmNetworkAudit.Finite(t.Updated) ||
                        !(HelmNetworkAudit.Finite(t.LastRange) || double.IsNegativeInfinity(t.LastRange))) return false;
            return true;
        }

        private void ReceiveChartPage(INetworkPlayer sender,ChartPage page)
        {
            if (client==null || !ReferenceEquals(sender,client.Player) || !Remote || ticket!=page.Ticket || !requested) return;
            if (!string.IsNullOrEmpty(page.En)) {station.ReportStoreNotice(page.Zh,page.En,3f);return;}
            if (page.First) { pendingRows.Clear(); receivingChart = true; }
            if (!ValidChartPage(page)) receivingChart = false;
            if (!receivingChart) return;
            if (page.Rows == null) return;
            for (int i = 0; i < page.Rows.Length && pendingRows.Count < 256; i++) pendingRows.Add(page.Rows[i]);
            if (!page.Last) return;
            receivingChart = false;
            if (remoteChart==null)
            {
                var picture=new TrackPicture("Helm",0);
                remoteChart=new AcousticCarrier {Boat=requested,Unit=requested.Ship,Source=new AcousticSource(),
                    Own=picture,Fire=new TrackDesignator {Picture=picture}};
            }
            ApplySnapshot(remoteChart.Own,pendingRows,page.History,Time.time);
            ChartActive=page.Active;
            if (heardPings>=0 && page.Pings>heardPings) Content.BoatPingSound.Emit(requested,page.Radial);
            heardPings=page.Pings;
            if (page.Select>0) station.SelectMapTrack(remoteChart.Own.Find(page.Select));
        }
    }
}
