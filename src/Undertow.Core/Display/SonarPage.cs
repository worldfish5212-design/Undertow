using System;
using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Platform;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// The sonar page of a submarine's helm station (design 14.9): the bearings of the last ten minutes as they came
    /// in (bearing across, time down), the plot around the boat with the tracks of its own picture, and the list of
    /// contacts with what they are taken for and how far their motion analysis has come. One picture, 512 by 416.
    /// </summary>
    internal static class SonarPage
    {
        internal const int W = 512, H = 416;
        internal static readonly float[] Ranges = { 5000f, 10000f, 25000f, 50000f };
        internal static readonly Rect ModeButton = new Rect(88f, 6f, 148f, 22f);

        private static readonly TacPlot plot = new TacPlot();
        internal static readonly Rect DepthButton=new Rect(245,6,95,22);
        private const float FallX = 10f, FallY = 46f, FallW = 240f, FallH = 196f;

        internal static void Draw(Painter p, RenderTexture rt, AcousticCarrier c, AcousticDriver d, SonarChart chart, string modeKey)
        {
            if (c == null || c.Own == null || d == null || (d.World == null && !(Helm.HelmStation.Instance && Helm.HelmStation.Instance.Network.Remote))) return;
            if (!p.Begin(rt, Painter.Back)) return;
            try
            {
                chart.Begin();
                Page(p, c, d, chart, modeKey);
                p.Unclip();
                p.Frame(3f, 3f, W - 6f, H - 6f, 2f, Painter.Dim);
            }
            finally
            {
                p.End();
            }
        }

        private static void Page(Painter p, AcousticCarrier c, AcousticDriver d, SonarChart chart, string modeKey)
        {
            double now = Helm.HelmStation.Instance && Helm.HelmStation.Instance.Network.Remote ? Time.time : d.World.Now;
            TrackPicture pic = c.Own;
            Track sel = c.Fire != null ? c.Fire.Current : null;
            float range = chart.Range;
            var station=Undertow.Helm.HelmStation.Instance;
            bool active = station && station.Network.Remote ? station.Network.ChartActive : d.ActiveSonar(c);
            float heading = c.Source.HeadingDeg;

            p.Text(14f, 10f, "SONAR", 1.8f, Painter.Green, 0);
            Color modeColor = active ? Painter.Amber : Painter.Line;
            p.Box(ModeButton.x, ModeButton.y, ModeButton.width, ModeButton.height, Painter.Panel);
            p.Frame(ModeButton.x, ModeButton.y, ModeButton.width, ModeButton.height, 1f, modeColor);
            string mode = active ? "ACTIVE" : "PASSIVE";
            if (modeKey != "None") mode = modeKey.ToUpperInvariant() + "  " + mode;
            p.Text(ModeButton.center.x, ModeButton.y + 6f, mode, 1.3f, modeColor, 1);
            p.Box(DepthButton.x,DepthButton.y,DepthButton.width,DepthButton.height,Painter.Panel);
            p.Text(DepthButton.center.x,12f,TacPlot.DepthZones ? "DEPTH ON" : "DEPTH OFF",1.2f,Painter.Soft,1);
            p.Text(500f, 12f, "RNG " + Painter.Num1(range / 1000f) + " KM", 1.4f, Painter.White, 2);

            // ---- the bearings as they came in: north at both edges, south in the middle, the newest at the top
            p.Box(FallX, FallY, FallW, FallH, Painter.Sea);
            string[] marks = { "N", "E", "S", "W", "N" };
            for (int i = 0; i <= 4; i++)
            {
                float x = FallX + FallW * i / 4f;
                p.Seg(new Vector2(x, FallY - 4f), new Vector2(x, FallY + FallH), 1f, Painter.Dim);
                p.Text(x, FallY - 14f, marks[i], 1.2f, Painter.Soft, i == 0 ? 0 : i == 4 ? 2 : 1);
            }
            for (int m = 2; m < 10; m += 2)
            {
                float y = FallY + FallH * m * 60f / TrackPicture.BearingLife;
                p.Seg(new Vector2(FallX, y), new Vector2(FallX + FallW, y), 1f, Painter.Dim);
                p.Text(FallX + 3f, y - 10f, m + "M", 1f, Painter.Faint, 0);
            }
            float hx = FallX + FallW * Mathf.Repeat(heading, 360f) / 360f;
            p.Tri(new Vector2(hx - 5f, FallY - 5f), new Vector2(hx + 5f, FallY - 5f), new Vector2(hx, FallY + 2f), Painter.Amber);
            List<BearingMark> list = pic.Bearings;
            for (int i = 0; i < list.Count; i++)
            {
                BearingMark b = list[i];
                float age = (float)(now - b.Time);
                if (age < 0f || age > TrackPicture.BearingLife) continue;
                float x = FallX + FallW * Mathf.Repeat(b.Bearing, 360f) / 360f, y = FallY + FallH * age / TrackPicture.BearingLife;
                bool mine = sel != null && b.TrackId == sel.Id;
                Color col = b.Kind == 1 ? Painter.Red : b.Kind == 2 ? Painter.Amber : b.Kind == 3 ? Painter.White : Painter.Green;
                float s = mine ? 2.6f : 1.8f;
                p.Box(x - s * 0.5f, y - s * 0.5f, s, s, mine ? col : Painter.Shade(col, 0.75f));
            }
            p.Frame(FallX, FallY, FallW, FallH, 1.5f, Painter.Soft);

            // ---- the boat itself, under the bearings
            SubmarinePlatform boat = c.Boat;
            float y0 = FallY + FallH + 8f;
            p.Text(FallX, y0, "HDG " + Painter.Brg(heading), 1.3f, Painter.White, 0);
            p.Text(FallX + 80f, y0, "SPD " + Painter.Num1(c.Source.SpeedKnots), 1.3f, Painter.White, 0);
            p.Text(FallX + 160f, y0, "DEPTH " + Painter.Num(boat != null ? boat.Depth : c.Source.Depth), 1.3f, Painter.White, 0);
            float layer = d.LayerDepthAt(c.Source.X,c.Source.Z);
            p.Text(FallX, y0 + 13f, layer > 0f ? "LAYER " + Painter.Num(layer) + " M" : "NO LAYER", 1.3f, Painter.Soft, 0);
            p.Text(FallX + 110f, y0 + 13f, "SEA " + d.SeaStateAt(c.Source.X,c.Source.Z), 1.3f, Painter.Soft, 0);
            if (boat != null) p.Text(FallX + 160f, y0 + 13f, "NOISE " + Painter.Num(boat.Signature), 1.3f, boat.Cavitating ? Painter.Amber : Painter.Soft, 0);

            // ---- the plot
            Rect bounds=SonarChart.Plot;
            plot.Set(bounds.x,bounds.y,bounds.width,c.Source.X+chart.OffsetX,c.Source.Z+chart.OffsetZ,range,now);
            plot.Ground(p);
            bool allowsLive = SubmarineMapFog.AllowsLiveFactionIntel(boat);
            if (allowsLive) DrawFactionContacts(p, c.Unit, chart);
            for (int i = 0; i < pic.Tracks.Count; i++)
                if (!pic.Tracks[i].Empty) plot.Bearings(p, pic.Tracks[i], pic.Tracks[i] == sel);
            for (int i = 0; i < pic.Tracks.Count; i++)
                if (!pic.Tracks[i].Empty && pic.Tracks[i] != sel) plot.Track(p, pic.Tracks[i], false);
            if (sel != null) plot.Track(p, sel, true);
            foreach(Track mark in pic.Tracks){
                if(mark.Empty || mark.Dropped)continue;
                Vector2 pos=plot.At(mark.X,mark.Z);
                if(p.Shows(pos,4f))chart.Symbol(mark,pos);
            }
            // Faction discoveries persist. During silence only this carrier's receivers count.
            if (d.Buoys != null)
                for (int i = 0; i < d.Buoys.Buoys.Count; i++)
                {
                    Buoy buoy = d.Buoys.Buoys[i];
                    if (buoy.State == BuoyState.Spent || c.Side < 0 || buoy.Side < 0) continue;
                    bool friendly = buoy.Side == c.Side;
                    bool heard = !allowsLive && !friendly && d.World != null &&
                        (d.World.HeardBy(c.Side, buoy.Splash, c.Sensors) ||
                         (buoy.Type == BuoyType.Active && buoy.Sensor != null && buoy.Sensor.Pinging &&
                          Stores.OrdnanceTracker.PingsCaught(c.Sensors, buoy.Sensor, c.Side)));
                    if (SubmarineMapFog.ShouldShowSonarPageBuoy(allowsLive, friendly,
                        allowsLive && buoy.ShownTo(c.Side), heard)) plot.Buoy(p, buoy, friendly);
                }
            plot.Torpedoes(p, c.Side, allowsLive, c, d.World);
            // Pass 3A-2: this boat's guidance wires, the ordered courses and the torpedo being steered
            WireGuideHud.DrawSonarWires(p, plot, Helm.HelmStation.Instance, boat);
            if (active) p.Ring(plot.At(c.Source.X, c.Source.Z), 12f, 1f, Painter.Amber, 24);
            plot.Own(p, c.Source.X, c.Source.Z, heading, Painter.Amber);
            var helm=Helm.HelmStation.Instance;
            if (helm && helm.Boat==boat)
            {
                var card=Stores.TrackStoreCard.For(helm.SelectedStore);
                var pin=Stores.MapStorePoint.Active(c.Unit,helm.SelectedStore);
                var target=helm.SelectedTrack;
                Vector2 origin=plot.At(c.Source.X,c.Source.Z);
                if (card!=null) p.Ring(origin,card.RangeMetres*plot.Scale,1f,Painter.Dim,64);
                if (pin || target!=null)
                {
                    Vector2 at=pin ? plot.At(pin.Point.x,pin.Point.z) : plot.At(target.X,target.Z);
                    p.Seg(origin,at,1.3f,Painter.Amber);
                    p.Cross(at,4f,1.3f,Painter.Amber);
                }
            }
            plot.Edge(p);
            p.Text(263f, 32f, "+ FRIEND", 1.1f, Painter.Line, 0);
            p.Text(330f, 32f, "V HOSTILE", 1.1f, Painter.Red, 0);

            float ly = 296f;
            p.Box(8f, ly - 3f, W - 16f, 13f, Painter.Panel);
            p.Text(14f, ly, "TRK", 1.2f, Painter.Line, 0);
            p.Text(66f, ly, "BRG", 1.2f, Painter.Line, 0);
            p.Text(108f, ly, "KM", 1.2f, Painter.Line, 0);
            p.Text(150f, ly, "TQ", 1.2f, Painter.Line, 0);
            p.Text(180f, ly, "CLASS", 1.2f, Painter.Line, 0);
            p.Text(290f, ly, "CRS/SPD", 1.2f, Painter.Line, 0);
            p.Text(372f, ly, "TMA", 1.2f, Painter.Line, 0);
            p.Text(500f, ly, "AGE", 1.2f, Painter.Line, 2);
            ly += 14f;
            int rows = 0, total = 0;
            for (int i = 0; i < pic.Tracks.Count; i++)
            {
                Track t = pic.Tracks[i];
                if (t.Empty) continue;
                total++;
                // the list holds seven: the selected one always has its line
                if (rows >= 7 || (rows == 6 && sel != null && t != sel && Later(pic, i, sel))) continue;
                rows++;
                chart.Row(t);
                Color col = TacPlot.Tint(t);
                if (t == sel) p.Box(8f, ly - 2f, W - 16f, 12f, Painter.Dim);
                double dx = t.X - c.Source.X, dz = t.Z - c.Source.Z;
                p.Text(14f, ly, t.Label, 1.3f, t == sel ? Painter.White : col, 0);
                p.Text(66f, ly, Painter.Brg(AcousticModel.Bearing(c.Source.X, c.Source.Z, t.X, t.Z)), 1.3f, Painter.White, 0);
                // a range is only worth showing once the track is more than a line of bearing
                p.Text(108f, ly, TrackDesignator.HasRangeEstimate(t)
                    ? Painter.Num1((float)Math.Sqrt(dx * dx + dz * dz) / 1000f) : "--", 1.3f, Painter.White, 0);
                p.Text(150f, ly, t.Quality.ToString(), 1.3f, Painter.White, 0);
                string kind = TrackDesignator.KindCode(t);
                string alias = Content.UndertowCampaignMissions.TrackAlias(t);
                p.Text(180f, ly, alias ?? (string.IsNullOrEmpty(t.IdentifiedName) ? TrackDesignator.ClassCode(t)+" "+kind : t.IdentifiedName+" "+t.Iff), 1.3f, col, 0);
                p.Text(290f, ly, t.HasMotion ? Painter.Brg(t.CourseDeg) + "/" + Painter.Num(t.SpeedKnots) : "--", 1.3f, Painter.White, 0);
                p.Text(372f,ly,t.Coasting ? "COAST" : Painter.Num(t.SolutionPct)+"%",1.3f,Painter.Soft,0);
                p.Text(500f, ly, Painter.Clock((float)(now - t.Updated)), 1.3f, now - t.Updated > 60.0 ? Painter.Amber : Painter.Soft, 2);
                ly += 12.5f;
            }
            if (total == 0) p.Text(W * 0.5f, ly + 20f, "NO CONTACTS", 1.6f, Painter.Grey, 1);
            else if (total > rows) p.Text(500f, 402f - 10f, "+" + (total - rows) + " MORE", 1.1f, Painter.Grey, 2);
        }

        private static void DrawFactionContacts(Painter p, Unit own, SonarChart chart)
        {
            if (!own || !own.NetworkHQ) return;
            var hq = own.NetworkHQ;
            foreach (PersistentID id in hq.factionUnits)
            {
                Unit ally;
                if (!id.TryGetUnit(out ally) || !ally || ally == own || ally.disabled || ally.NetworkHQ != hq) continue;
                var position = ally.GlobalPosition();
                Vector2 marker = plot.At(position.x, position.z);
                if (p.Shows(marker, 4f))
                    p.Cross(marker, 4f, 1.4f, Painter.Line);
            }
            foreach (TrackingInfo observed in hq.trackingDatabase.Values)
            {
                Unit enemy;
                if (observed == null || !observed.Observed() || !observed.TryGetUnit(out enemy) ||
                    !enemy || enemy.disabled || !enemy.NetworkHQ || enemy.NetworkHQ == hq) continue;
                // Only use the position reported by stock faction detection. Do not read the hidden unit's transform.
                var position = observed.lastKnownPosition;
                Vector2 marker = plot.At(position.x, position.z);
                if (!p.Shows(marker, 5f)) continue;
                chart.Symbol(observed,enemy,marker);
                Vector2 left = marker + new Vector2(-4f, -3f), right = marker + new Vector2(4f, -3f);
                Vector2 bottom = marker + new Vector2(0f, 4f);
                p.Seg(left, right, 1.4f, Painter.Red);
                p.Seg(right, bottom, 1.4f, Painter.Red);
                p.Seg(bottom, left, 1.4f, Painter.Red);
            }
        }

        private static bool Later(TrackPicture pic, int from, Track sel)
        {
            for (int i = from + 1; i < pic.Tracks.Count; i++)
                if (pic.Tracks[i] == sel) return true;
            return false;
        }
    }
}
