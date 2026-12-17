using System;
using Undertow.Acoustics;
using Undertow.Ocean;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// The anti-submarine page of an aircraft (design 16.1): the plot around the aircraft with its side's tracks, the
    /// lines of bearing, the buoys; and beside it the water, the buoy store, the dipping sonar, the magnetic
    /// detector's strip and the selected track with what it is worth to a weapon. One picture, 512 by 416, used on the
    /// cockpit display and on the screen.
    /// </summary>
    internal static class AswPage
    {
        internal const int W = 512, H = 416;
        internal static readonly float[] Ranges = { 2000f, 5000f, 10000f, 25000f, 50000f };
        /// <summary>The envelope of the light torpedo's drop (7.3), for the weapon lines.</summary>
        internal const float DropMaxHeight = 300f, DropMaxKmh = 350f;

        private static readonly TacPlot plot = new TacPlot();
        private static readonly string[] MainKeys = { "PFD", "NAV", "ENG", "SYS", "MSN" };
        private const float ColX = 370f, ColR = 500f, Pitch = 11.6f, Size = 1.3f;

        /// <summary>footer: what stands along the foot of the page; null = the soft keys of a cockpit display.</summary>
        internal static void Draw(Painter p, RenderTexture rt, AirKit kit, AcousticDriver d, string footer)
        {
            if (kit == null || d == null || d.World == null) return;
            if (!p.Begin(rt, Painter.Back)) return;
            try
            {
                Page(p, kit, d, footer);
                p.Unclip();
                p.Frame(3f, 3f, W - 6f, H - 6f, 2f, Painter.Dim);
            }
            finally
            {
                p.End();
            }
        }

        internal static Track LatestDatum(TrackPicture picture)
        {
            for (int i=picture.Tracks.Count-1;i>=0;i--)
            {
                var track=picture.Tracks[i];
                if (track.SensorTag=="DATUM" && !track.Dropped && !track.Empty) return track;
            }
            return null;
        }

        internal static void DrawDatums(Painter p,RenderTexture into,Aircraft air,TrackPicture picture,float range)
        {
            if (!p.Begin(into,Painter.Back)) return;
            try
            {
                var pos=air.GlobalPosition();
                float heading=air.transform.eulerAngles.y;
                p.Text(14,10,"ASW   DATUM",1.8f,Painter.Green,0);
                p.Text(490,10,"HDG "+Painter.Brg(heading),1.5f,Painter.Soft,2);
                plot.Set(10,28,352,pos.x,pos.z,range,Time.time);
                plot.Ground(p);
                var latest=LatestDatum(picture);
                foreach (var track in picture.Tracks)
                    if (!track.Dropped && !track.Empty) plot.Track(p,track,track==latest);
                plot.Own(p,pos.x,pos.z,heading,Painter.Amber);
                plot.Edge(p);
                if (latest!=null)
                {
                    float y=34;
                    Head(p,ref y,"DATUM",latest.Label,Painter.Amber);
                    Row(p,ref y,"BRG",Painter.Brg(AcousticModel.Bearing(pos.x,pos.z,latest.X,latest.Z)),Painter.White);
                    double dx=latest.X-pos.x,dz=latest.Z-pos.z;
                    Row(p,ref y,"RNG",Painter.Num1((float)Math.Sqrt(dx*dx+dz*dz)/1000f)+" KM",Painter.White);
                }
            }
            finally { p.End(); }
        }

        private static void Page(Painter p, AirKit kit, AcousticDriver d, string footer)
        {
            double now = d.World.Now;
            float range = Ranges[Mathf.Clamp(kit.PlotRange, 0, Ranges.Length - 1)];
            TrackPicture pic = kit.Picture;
            Track sel = kit.Fire.Current;

            p.Text(14f, 10f, "ASW", 1.8f, Painter.Green, 0);
            p.Text(70f, 12f, kit.Spec.Name.ToUpperInvariant(), 1.3f, Painter.Soft, 0);
            p.Text(362f, 12f, "RNG " + Painter.Num(range / 1000f) + " KM", 1.4f, Painter.White, 2);
            p.Text(ColR, 12f, "HDG " + Painter.Brg(kit.HeadingDeg), 1.4f, Painter.Soft, 2);

            // ---- the plot
            plot.Set(10f, 28f, 352f, kit.X, kit.Z, range, now);
            plot.Ground(p);
            if (pic != null)
                for (int i = 0; i < pic.Tracks.Count; i++)
                    if (!pic.Tracks[i].Empty) plot.Bearings(p, pic.Tracks[i], pic.Tracks[i] == sel);
            int wet = 0, heard = 0;
            if (d.Buoys != null)
                for (int i = 0; i < d.Buoys.Buoys.Count; i++)
                {
                    Buoy b = d.Buoys.Buoys[i];
                    if (b.State == BuoyState.Spent) continue;
                    if (b.Side != kit.Side)
                    {
                        // the other side's, once this side has found it (6.4)
                        if (b.ShownTo(kit.Side)) plot.Buoy(p, b, false);
                        continue;
                    }
                    wet++;
                    if (b.Heard) heard++;
                    plot.Buoy(p, b, true);
                }
            plot.Torpedoes(p, kit.Side);
            if (kit.Mad != null && kit.Mad.LastMark >= 0.0 && now - kit.Mad.LastMark < 180.0)
            {
                Vector2 m = plot.At(kit.Mad.MarkX, kit.Mad.MarkZ);
                if (p.Shows(m, 6f))
                {
                    p.Cross(m, 6f, 1.4f, Painter.Amber);
                    p.Text(m.x + 7f, m.y + 3f, "M", 1.1f, Painter.Amber, 0);
                }
            }
            if (pic != null)
                for (int i = 0; i < pic.Tracks.Count; i++)
                    if (!pic.Tracks[i].Empty && pic.Tracks[i] != sel) plot.Track(p, pic.Tracks[i], false);
            float eta = 0f, aq = 0f;
            double dropX = 0.0, dropZ = 0.0;
            if (sel != null)
            {
                plot.Track(p, sel, true);
                eta = SecondsTo(kit, sel);
                TrackDesignator.Lead(sel, eta, out dropX, out dropZ);
                bool shallow = WaterColumn.DepthAt((float)sel.X, (float)sel.Z) < WaterColumn.ShallowLimit;
                aq = kit.Fire.Quality(eta, false, shallow);
                Vector2 dp = plot.At(dropX, dropZ);
                if (p.Shows(dp, 6f))
                {
                    p.Ring(dp, 6f, 1f, Painter.Line, 16);
                    p.Cross(dp, 9f, 1f, Painter.Line);
                }
            }
            Vector2 own = plot.At(kit.X, kit.Z);
            if (kit.Dip != null && kit.Dip.Depth > 0f)
            {
                p.Ring(own, 9f, 1.2f, Painter.Line, 20);
                if (kit.Dip.State == DipState.Wet && kit.Dip.Active) p.Ring(own, 13f, 1f, Painter.Line, 24);
            }
            plot.Own(p, kit.X, kit.Z, kit.HeadingDeg, Painter.Amber);
            plot.Edge(p);
            if (kit.Message.Length > 0 && now - kit.MessageAt < 10.0)
            {
                float w = Painter.TextWidth(kit.Message, 1.5f) + 12f;
                p.Box(14f, 360f, w, 16f, Painter.Back);
                p.Frame(14f, 360f, w, 16f, 1f, Painter.Amber);
                p.Text(20f, 363f, kit.Message, 1.5f, Painter.Amber, 0);
            }

            // ---- the column
            float y = 30f;
            int sea = d.SeaStateAt(kit.X,kit.Z);
            Head(p, ref y, "ENV", "SS " + sea, sea >= 5 ? Painter.Amber : Painter.Soft);
            WaterZone zone = WaterColumn.ZoneOf(kit.WaterDepth);
            string water = float.IsInfinity(kit.WaterDepth) ? "DEEP" : kit.WaterDepth <= 0f ? "LAND" :
                           Painter.Num(kit.WaterDepth) + (zone == WaterZone.Deep ? " DEEP" : zone == WaterZone.Shelf ? " SHELF" : zone == WaterZone.Shallow ? " SHAL" : " VSHAL");
            Row(p, ref y, "WATER", water, Painter.White);
            bool measured;
            float layer = d.LayerKnown(kit.Side, kit.X,kit.Z,out measured);
            Row(p, ref y, "LAYER", layer <= 0f ? (measured ? "NONE" : "NONE FC") : Painter.Num(layer) + (measured ? " M MEAS" : " M FCST"), measured ? Painter.Green : Painter.White);

            y += 4f;
            Head(p, ref y, "BUOYS", kit.BuoysPinging ? "PING" : "", Painter.Amber);
            Row(p, ref y, "LEFT", kit.BuoysLeft + "/" + kit.Spec.Buoys, kit.BuoysLeft > 0 ? Painter.White : Painter.Amber);
            Row(p, ref y, "WET", wet + " HEARD " + heard, Painter.White);
            Row(p, ref y, "NEXT", kit.NextType == BuoyType.Bathy ? "SB-T" : (kit.NextType == BuoyType.Active ? "SB-A " : "SB-P ") + Painter.Num(kit.NextBuoyDepth) + " M", Painter.Line);

            if (kit.Dip != null)
            {
                DippingSonar dip = kit.Dip;
                y += 4f;
                string state = dip.State == DipState.Stowed ? "STOWED" : dip.State == DipState.Lowering ? "DOWN" : dip.State == DipState.Wet ? "WET" :
                               dip.State == DipState.Raising ? "UP" : "LOST";
                Head(p, ref y, "DIP", state, dip.State == DipState.Wet ? Painter.Green : dip.State == DipState.Lost ? Painter.Red : Painter.White);
                Row(p, ref y, "DEPTH", Painter.Num(dip.Depth) + "/" + Painter.Num(dip.OrderedDepth) + " M", Painter.White);
                Row(p, ref y, "CABLE", Painter.Num(dip.Cable) + " M  " + (dip.Active ? "ACT" : "PAS"), dip.Active ? Painter.Amber : Painter.White);
                bool withinLimits = kit.Height <= DippingSonar.EnterHeight && kit.GroundKnots <= dip.GroundLimitKnots;
                if (dip.Warning > 0f) Row(p, ref y, "CABLE WARN", Painter.Num1(dip.Warning) + " S", Painter.Red);
                else Row(p, ref y, "HEIGHT / GS", Painter.Num(kit.Height) + " M " +
                    Painter.Num(kit.GroundKnots * AcousticModel.KnotsToMps * 3.6f) + " KM/H", withinLimits ? Painter.Green : Painter.Amber);
            }

            if (kit.Mad != null)
            {
                MadSensor mad = kit.Mad;
                y += 4f;
                string why = mad.Reliable ? "MARKS " + mad.Marks : kit.Height > MadSensor.MaxHeight ? "TOO HIGH" : "TOO FAST";
                Head(p, ref y, "MAD", why, mad.Reliable ? Painter.Green : Painter.Grey);
                const float sw = ColR - ColX, sh = 22f;
                p.Box(ColX, y, sw, sh, Painter.Panel);
                Vector2 before = Vector2.zero;
                for (int i = 0; i < MadSensor.TraceLength; i += 2)
                {
                    float v = mad.Trace[(mad.TraceAt + i) % MadSensor.TraceLength];
                    Vector2 at = new Vector2(ColX + sw * i / (MadSensor.TraceLength - 1f), y + sh - 2f - v * (sh - 4f));
                    if (i > 0) p.Seg(before, at, 1.2f, mad.Reliable ? Painter.Green : Painter.Grey);
                    before = at;
                }
                p.Frame(ColX, y, sw, sh, 1f, Painter.Dim);
                y += sh + 4f;
            }

            if (kit.Radar != null)
            {
                y += 2f;
                Row(p, ref y, "RADAR", kit.Radar.On ? "SEA SEARCH" : "OFF", kit.Radar.On ? Painter.Green : Painter.Grey);
            }

            y += 4f;
            if (sel == null)
            {
                Head(p, ref y, "TGT", "NONE", Painter.Grey);
                int n = 0;
                if (pic != null)
                    for (int i = 0; i < pic.Tracks.Count; i++)
                        if (!pic.Tracks[i].Empty) n++;
                Row(p, ref y, "TRACKS", n.ToString(), n > 0 ? Painter.White : Painter.Grey);
            }
            else
            {
                Head(p, ref y, "TGT " + sel.Label, "TQ" + sel.Quality, TacPlot.Tint(sel));
                string kind = TrackDesignator.KindCode(sel);
                Row(p, ref y, "CLASS", Content.UndertowCampaignMissions.TrackAlias(sel) ?? (TrackDesignator.ClassCode(sel) + (kind.Length > 0 ? " " + kind : "")), TacPlot.Tint(sel));
                double dx = sel.X - kit.X, dz = sel.Z - kit.Z;
                Row(p, ref y, "BRG/RNG", Painter.Brg(AcousticModel.Bearing(kit.X, kit.Z, sel.X, sel.Z)) + " " + Painter.Num1((float)Math.Sqrt(dx * dx + dz * dz) / 1000f), Painter.White);
                Row(p, ref y, "CRS/SPD", sel.HasMotion ? Painter.Brg(sel.CourseDeg) + " " + Painter.Num(sel.SpeedKnots) : "--", Painter.White);
                Row(p, ref y, "ELLIPSE", Painter.Num(sel.SemiMajor) + " M", Painter.White);
                Row(p, ref y, "AGE", Painter.Clock((float)(now - sel.Updated)), now - sel.Updated > 60.0 ? Painter.Amber : Painter.White);
                Row(p, ref y, kit.Fire.Weapon == SearchKind.DepthCharge ? "AQ DCB" : "AQ LT", Painter.Num(aq * 100f) + "%",
                    aq >= TrackDesignator.Good ? Painter.Green : aq >= 0.3f ? Painter.Amber : Painter.Grey);
                double ddx = dropX - kit.X, ddz = dropZ - kit.Z;
                Row(p, ref y, "DROP", Painter.Brg(AcousticModel.Bearing(kit.X, kit.Z, dropX, dropZ)) + " " + Painter.Num1((float)Math.Sqrt(ddx * ddx + ddz * ddz) / 1000f), Painter.Line);
                string env = kit.Height > DropMaxHeight ? "TOO HIGH" : kit.SpeedKmh > DropMaxKmh ? "TOO FAST" : "OK";
                Row(p, ref y, "ENVELOPE", env, env == "OK" ? Painter.Green : Painter.Amber);
            }

            if (footer == null) p.Keys(MainKeys, 4);
            else p.Text(W * 0.5f, H - 24f, footer, 1.2f, Painter.Soft, 1);
        }

        /// <summary>How long the aircraft needs to the track and to get a weapon searching there, s.</summary>
        internal static float SecondsTo(AirKit kit, Track t)
        {
            double dx = t.X - kit.X, dz = t.Z - kit.Z;
            float speed = Mathf.Max(40f, kit.SpeedKmh / 3.6f);
            return Mathf.Min(900f, (float)Math.Sqrt(dx * dx + dz * dz) / speed + 20f);
        }

        private static void Head(Painter p, ref float y, string title, string value, Color col)
        {
            p.Box(ColX - 2f, y - 2f, ColR - ColX + 4f, Pitch + 1f, Painter.Panel);
            p.Text(ColX, y, title, Size, Painter.Line, 0);
            if (!string.IsNullOrEmpty(value)) p.Text(ColR, y, value, Size, col, 2);
            y += Pitch + 2f;
        }

        private static void Row(Painter p, ref float y, string label, string value, Color col)
        {
            p.Text(ColX, y, label, Size, Painter.Soft, 0);
            p.Text(ColR, y, value, Size, col, 2);
            y += Pitch;
        }
    }
}
