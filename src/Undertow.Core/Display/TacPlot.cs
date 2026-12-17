using System;
using Undertow.Acoustics;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// The plot of a tactical page (design 16.1, 16.3): a square of sea seen from above, north up, with a place of
    /// one's own in the middle. It draws what a picture holds: the tracks with their ellipses and the lines of
    /// bearing they stand on. Never anything of where things really are.
    /// </summary>
    internal sealed class TacPlot
    {
        internal static bool DepthZones=false;
        internal static string DepthCaption(bool zh)
        {
            return (zh ? "等深线 " : "Contours ")+(DepthZones ? (zh ? "开" : "ON") : (zh ? "关" : "OFF"));
        }
        internal float X0, Y0, Size;
        internal double CentreX, CentreZ;
        /// <summary>Half the width of the square, m.</summary>
        internal float RangeM = 10000f;
        internal double Now;
        private float scale;

        internal void Set(float x0, float y0, float size, double centreX, double centreZ, float rangeM, double now)
        {
            X0 = x0;
            Y0 = y0;
            Size = size;
            CentreX = centreX;
            CentreZ = centreZ;
            RangeM = Mathf.Max(100f, rangeM);
            Now = now;
            scale = size * 0.5f / RangeM;
        }

        internal float Scale { get { return scale; } }

        internal Vector2 At(double x, double z)
        {
            return new Vector2(X0 + Size * 0.5f + (float)((x - CentreX) * scale), Y0 + Size * 0.5f - (float)((z - CentreZ) * scale));
        }

        /// <summary>The sea, the range rings and the north mark; lines drawn after it are cut to the square.</summary>
        internal void Ground(Painter p)
        {
            Vector2 c = new Vector2(X0 + Size * 0.5f, Y0 + Size * 0.5f);
            p.Box(X0, Y0, Size, Size, Painter.Sea);
            p.Clip(X0, Y0, X0 + Size, Y0 + Size);
            var water=AcousticDriver.Instance;
            if (DepthZones && water)
            {
                const int cells=16;
                float step=Size/cells;
                for(int j=0;j<cells;j++)
                    for(int i=0;i<cells;i++)
                    {
                        float depth=water.WaterDepth(CentreX+((i+.5f)*step-Size/2)/scale,
                            CentreZ+(Size/2-(j+.5f)*step)/scale);
                        if(depth>=400f) continue;
                        Color shade=depth<=0 ? new Color(.16f,.19f,.16f) : depth<80f ?
                            new Color(.09f,.19f,.19f) : new Color(.05f,.13f,.16f);
                        p.Box(X0+i*step,Y0+j*step,step+.25f,step+.25f,shade);
                    }
            }
            p.Ring(c, Size * 0.25f, 1f, Painter.Dim, 48);
            p.Ring(c, Size * 0.5f - 1f, 1f, Painter.Dim, 64);
            p.Seg(new Vector2(c.x, Y0), new Vector2(c.x, Y0 + 8f), 1f, Painter.Soft);
            p.Seg(new Vector2(c.x, Y0 + Size - 8f), new Vector2(c.x, Y0 + Size), 1f, Painter.Dim);
            p.Seg(new Vector2(X0, c.y), new Vector2(X0 + 8f, c.y), 1f, Painter.Dim);
            p.Seg(new Vector2(X0 + Size - 8f, c.y), new Vector2(X0 + Size, c.y), 1f, Painter.Dim);
            p.Text(c.x + 5f, Y0 + 4f, "N", 1.3f, Painter.Soft, 0);
            float km = RangeM / 1000f;
            p.Text(c.x + 4f, c.y - Size * 0.25f + 3f, km >= 4f ? Painter.Num(km * 0.5f) : Painter.Num1(km * 0.5f), 1.1f, Painter.Faint, 0);
        }

        /// <summary>The frame goes on last, over whatever reached the edge.</summary>
        internal void Edge(Painter p)
        {
            p.Unclip();
            p.Frame(X0, Y0, Size, Size, 1.5f, Painter.Soft);
        }

        internal static Color Tint(Track t)
        {
            switch (t.Class)
            {
                case TrackClass.ConfirmedSubmarine:
                case TrackClass.ProbableSubmarine: return Painter.Red;
                case TrackClass.PossibleSubmarine: return Painter.Amber;
                case TrackClass.NotSubmarine: return Painter.Grey;
                default: return Painter.White;
            }
        }

        /// <summary>The lines of bearing a track stands on, each with its sector of error; a line array's other side broken.</summary>
        internal void Bearings(Painter p, Track t, bool selected)
        {
            Color line = selected ? Painter.Soft : Painter.Faint, edge = Painter.Dim;
            for (int i = 0; i < t.Lines.Count; i++)
            {
                Line l = t.Lines[i];
                if (Now - l.Time > TrackPicture.LineLife) continue;
                float reach = Mathf.Min(l.MaxRange > 0f ? l.MaxRange : 4f * RangeM, 6f * RangeM);
                Vector2 from = At(l.Sx, l.Sz);
                p.Seg(from, from + Along(l.Bearing) * (reach * scale), 1f, line);
                float spread = Mathf.Clamp(2f * l.Sigma, 1f, 30f);
                p.Dash(from, from + Along(l.Bearing - spread) * (reach * scale), 1f, 3f, 5f, edge);
                p.Dash(from, from + Along(l.Bearing + spread) * (reach * scale), 1f, 3f, 5f, edge);
                if (!float.IsNaN(l.Mirror) && t.Ambiguous) p.Dash(from, from + Along(l.Mirror) * (reach * scale), 1f, 6f, 6f, edge);
            }
        }

        private static Vector2 Along(float bearingDeg)
        {
            float a = bearingDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
        }

        /// <summary>
        /// A track (16.3): its ellipse (broken up to quality 2, whole from 3), the diamond with number, quality and
        /// letter, its course when known, and for how long nothing new has come in.
        /// </summary>
        internal void Track(Painter p, Track t, bool selected)
        {
            Vector2 c = At(t.X, t.Z);
            Color col = Tint(t);
            bool stale = t.Coasting;
            float a = t.SemiMajor * scale, b = Mathf.Max(1.5f, t.SemiMinor * scale);
            if (a > 4f || stale) p.Ellipse(c, Along(t.AxisDeg), Mathf.Max(5f,a), b, selected ? 1.6f : 1.1f, stale ? Painter.Shade(col, 0.55f) : Painter.Shade(col, 0.8f), 56, stale || t.Quality <= 2);
            if (t.Ambiguous)
            {
                Vector2 m = At(t.MirrorX, t.MirrorZ);
                if (p.Shows(m, 6f))
                {
                    p.Diamond(m, 4f, 1f, Painter.Shade(col, 0.6f), false);
                    p.Text(m.x + 6f, m.y - 4f, "?", 1.1f, Painter.Shade(col, 0.6f), 0);
                }
            }
            if (!p.Shows(c, 4f)) return;
            if (t.HasMotion)
            {
                // six minutes of its run
                float run = Mathf.Max(10f, t.SpeedKnots * AcousticModel.KnotsToMps * 360f * scale);
                Vector2 vector=Along(t.CourseDeg)*run;
                if (!stale) p.Seg(c,c+vector,1.2f,col);
                else for(int dash=0;dash<10;dash+=2)
                    p.Seg(c+vector*(dash/10f),c+vector*((dash+1)/10f),1.2f,col);
            }
            p.Diamond(c, 5f, 1.4f, col, selected);
            if (selected) p.Frame(c.x - 9f, c.y - 9f, 18f, 18f, 1f, Painter.White);
            string label = t.Label + " " + t.Quality + TrackDesignator.ClassLetter(t);
            if (stale) label += " COAST";
            float lx = c.x + 9f, ly = c.y - 12f;
            if (lx + Painter.TextWidth(label, 1.2f) > X0 + Size - 3f) lx = c.x - 9f - Painter.TextWidth(label, 1.2f);
            if (ly < Y0 + 3f) ly = c.y + 8f;
            p.Text(lx, ly, label, 1.2f, selected ? Painter.White : col, 0);
        }

        /// <summary>
        /// A sonobuoy (docs/SPEC.md 6.4): a ring with its tag; one's own in its state's colour, the other side's (found)
        /// in red; a pinging one with a second ring. False when it lies outside the plot.
        /// </summary>
        internal bool Buoy(Painter p, Buoy b, bool own)
        {
            Vector2 c = At(b.X, b.Z);
            if (!p.Shows(c, 6f)) return false;
            Color col = !own ? Painter.Red : b.State != BuoyState.Working ? Painter.Amber : b.Heard ? Painter.Green : Painter.Grey;
            p.Ring(c, 4f, 1.2f, col, 12);
            if (b.Type == BuoyType.Active && b.Pinging && b.State == BuoyState.Working && (b.Heard || !own)) p.Ring(c, 7.5f, 1f, col, 16);
            p.Text(c.x, c.y + 6f, TacticalMapOverlay.BuoyTag(b), 1f, col, 1);
            return true;
        }

        /// <summary>
        /// A torpedo in the water: a sharp dart along its heading, a tick ahead of it as long as a minute of its run,
        /// and the word. One's own in the display's blue, another's in red. A countermeasure (Core 0.0.27) has marks of
        /// its own: a soft decoy a hollow diamond in its jammer ring (one's own amber with its model and, for a TD-1, the
        /// dashed tow cable to its ship; another's a pulsing red sonar contact), a hard-kill interceptor a dart with its
        /// model, green for one's own.
        /// </summary>
        internal bool Torpedo(Painter p, Undertow.Stores.OrdnanceEntry e, bool own, bool showLauncher)
        {
            Vector2 c = At(e.X, e.Z);
            if (!p.Shows(c, 5f)) return false;
            if (e.IsCountermeasure && e.IsDecoy) return Decoy(p, e, own, c, showLauncher);
            bool interceptor = e.IsCountermeasure;
            Color col = interceptor ? (own ? Painter.Green : Painter.Red) : own ? Painter.Line : Painter.Red;
            Vector2 f = Along(e.HeadingDeg), s = new Vector2(-f.y, f.x);
            Vector2 tip = c + f * 7f;
            p.Tri(tip, c - f * 5f + s * 2.8f, c - f * 5f - s * 2.8f, col);
            p.Seg(tip, tip + f * Mathf.Clamp(e.SpeedMps * (interceptor ? 20f : 60f) * scale, 5f, 40f), 1.1f, col);
            if (interceptor) p.Seg(c - f * 5f, c - f * 9f, 1f, Painter.Shade(col, .6f));
            Label(p, c, interceptor ? TacticalMapOverlay.CountermeasureMapTag(e) : "TORP", col);
            return true;
        }

        /// <summary>A soft decoy: one's own a hollow amber diamond in its acoustic jammer ring; another's a pulsing red contact.</summary>
        private bool Decoy(Painter p, Undertow.Stores.OrdnanceEntry e, bool own, Vector2 c, bool showLauncher)
        {
            if (own)
            {
                Undertow.Stores.CountermeasureEntity cm = e.Countermeasure;
                if (showLauncher && e.Model == "TD-1" && cm && cm.Launcher && !cm.Launcher.disabled)
                {
                    Vector3 ship = cm.Launcher.GlobalPosition().AsVector3();
                    p.Dash(At(ship.x, ship.z), c, 1f, 3f, 3f, Painter.Shade(Painter.Amber, .8f));
                }
                p.Diamond(c, 5f, 1.3f, Painter.Amber, false);
                p.Ring(c, 9f, 1f, Painter.Shade(Painter.Amber, .7f), 14);
                Label(p, c, TacticalMapOverlay.CountermeasureMapTag(e), Painter.Amber);
                return true;
            }
            // heard, not known: a loud source in the water, drifting (DECOY) or running like a weapon (TORP)
            float beat = Mathf.Repeat(Time.unscaledTime * 1.2f, 1f);
            p.Diamond(c, 4.5f, 1.3f, Painter.Red, false);
            p.Ring(c, 7f + 5f * beat, 1f, Painter.Shade(Painter.Red, 1f - .6f * beat), 16);
            Label(p, c, e.SpeedMps > 3f ? "TORP" : "DECOY", Painter.Red);
            return true;
        }

        private void Label(Painter p, Vector2 c, string label, Color col)
        {
            float lx = c.x + 8f, ly = c.y - 11f;
            if (lx + Painter.TextWidth(label, 1.1f) > X0 + Size - 3f) lx = c.x - 8f - Painter.TextWidth(label, 1.1f);
            if (ly < Y0 + 3f) ly = c.y + 7f;
            p.Text(lx, ly, label, 1.1f, col, 0);
        }

        /// <summary>
        /// Every torpedo this side has on its displays: its own, and the other side's while a sonar of its hears them;
        /// with them the countermeasures in the water, and one's own ATR-10 rockets while they are still in the air.
        /// </summary>
        internal int Torpedoes(Painter p, int side, bool allowsLive = true, AcousticCarrier carrier = null, AcousticWorld world = null)
        {
            int shown = 0;
            var live = Undertow.Stores.OrdnanceTracker.Live;
            double clock = Undertow.Stores.OrdnanceTracker.Now;
            for (int i = 0; i < live.Count; i++)
            {
                var e = live[i];
                if (e == null) continue;
                bool ownRocket = e.IsCountermeasure && !e.IsDecoy && e.Side == side && e.Model == "ATR-10";
                if (!ownRocket && (e.IsMissile || !e.Underwater)) continue;
                bool friendly = e.Side == side;
                bool mine = !allowsLive && carrier != null && carrier.Boat && SubmarineMapFog.OwnOrdnance(e, carrier.Boat.Ship);
                bool heard = !allowsLive && !friendly && e.Side >= 0 && e.IsTorpedo && world != null &&
                    carrier != null && world.HeardBy(side, e.Source, carrier.Sensors);
                if (!SubmarineMapFog.ShouldShowSonarPageOrdnance(allowsLive, friendly,
                    allowsLive && e.VisibleTo(side, clock), mine, heard)) continue;
                if (Torpedo(p, e, mine || friendly, SubmarineMapFog.ShouldShowDecoyLauncher(allowsLive, friendly))) shown++;
            }
            return shown;
        }

        /// <summary>Oneself: an arrow along the heading.</summary>
        internal void Own(Painter p, double x, double z, float headingDeg, Color col)
        {
            Vector2 c = At(x, z);
            if (!p.Shows(c, 2f)) return;
            p.Arrow(c, headingDeg, 15f, 10f, col);
        }
    }
}
