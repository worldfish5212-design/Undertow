using System;
using System.Collections.Generic;
using Undertow.Content;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// Draws a page into a render texture the way the cockpit displays are drawn (Content/CockpitDisplays.cs): plain
    /// triangles and the five-by-seven dot font, with Unity's immediate drawing. No cameras, no canvases, no assets.
    /// Coordinates are pixels of the page, x to the right, y down. Colours are written as for the screen and made
    /// linear here, as the game reads the pages as light given off.
    /// </summary>
    internal sealed class Painter
    {
        internal static readonly Color Back = C(3, 9, 13), Dim = C(13, 52, 64), Line = C(57, 198, 222), Soft = C(31, 127, 147), Green = C(87, 217, 138),
                                       Amber = C(230, 178, 60), White = C(217, 242, 247), Red = C(239, 106, 91), Panel = C(6, 24, 32), Grey = C(92, 112, 118),
                                       Faint = C(22, 78, 92), Sea = C(4, 16, 22);

        internal static Color C(int r, int g, int b) { return new Color(r / 255f, g / 255f, b / 255f, 1f).linear; }

        /// <summary>A colour darker by a factor: for what stands behind.</summary>
        internal static Color Shade(Color c, float k) { return new Color(c.r * k, c.g * k, c.b * k, 1f); }

        private static readonly Dictionary<char, byte[]> Font = new Dictionary<char, byte[]>();

        static Painter()
        {
            foreach (KeyValuePair<char, byte[]> kv in CockpitDisplays.Font) Font[kv.Key] = kv.Value;
            Font['?'] = new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x00, 0x04 };
            Font['!'] = new byte[] { 0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04 };
            Font['('] = new byte[] { 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02 };
            Font[')'] = new byte[] { 0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08 };
            Font['<'] = new byte[] { 0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02 };
            Font['>'] = new byte[] { 0x08, 0x04, 0x02, 0x01, 0x02, 0x04, 0x08 };
            Font['='] = new byte[] { 0x00, 0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00 };
            Font['*'] = new byte[] { 0x00, 0x15, 0x0E, 0x1F, 0x0E, 0x15, 0x00 };
            Font['\''] = new byte[] { 0x04, 0x04, 0x08, 0x00, 0x00, 0x00, 0x00 };
            Font[','] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x0C, 0x04, 0x08 };
        }

        internal readonly int W, H;
        private bool clip;
        private float cx0, cy0, cx1, cy1;
        private int vertices;

        internal Painter(int w, int h)
        {
            W = w;
            H = h;
        }

        internal static RenderTexture Sheet(string name, int w, int h)
        {
            RenderTexture rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            rt.name = name;
            rt.useMipMap = false;
            rt.filterMode = FilterMode.Bilinear;
            rt.wrapMode = TextureWrapMode.Clamp;
            rt.Create();
            return rt;
        }

        /// <summary>Starts a page; false when this machine has nothing to draw with. End() must follow a true.</summary>
        internal bool Begin(RenderTexture rt, Color back)
        {
            if (rt == null || !CockpitDisplays.Ink()) return false;
            if (!rt.IsCreated()) rt.Create();
            Graphics.SetRenderTarget(rt);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, W, H, 0f);
            GL.Clear(true, true, back);
            CockpitDisplays.ink.SetPass(0);
            GL.Begin(GL.TRIANGLES);
            clip = false;
            vertices = 0;
            return true;
        }

        internal void End()
        {
            GL.End();
            GL.PopMatrix();
        }

        private float Y(float y) { return CockpitDisplays.Flip ? H - y : y; }

        // ---------------------------------------------------------------- shapes

        internal void Tri(Vector2 a, Vector2 b, Vector2 c, Color col)
        {
            if (vertices >= 60000)
            {
                // (one batch is kept to a size every graphics driver takes)
                GL.End();
                GL.Begin(GL.TRIANGLES);
                vertices = 0;
            }
            vertices += 3;
            GL.Color(col);
            GL.Vertex3(a.x, Y(a.y), 0f);
            GL.Vertex3(b.x, Y(b.y), 0f);
            GL.Vertex3(c.x, Y(c.y), 0f);
        }

        internal void Box(float x, float y, float w, float h, Color col)
        {
            Vector2 a = new Vector2(x, y), b = new Vector2(x + w, y), c = new Vector2(x + w, y + h), d = new Vector2(x, y + h);
            Tri(a, b, c, col);
            Tri(a, c, d, col);
        }

        internal void Frame(float x, float y, float w, float h, float t, Color col)
        {
            Box(x, y, w, t, col);
            Box(x, y + h - t, w, t, col);
            Box(x, y, t, h, col);
            Box(x + w - t, y, t, h, col);
        }

        /// <summary>Lines drawn from now on are cut to this rectangle; what is not a line asks Shows() first.</summary>
        internal void Clip(float x0, float y0, float x1, float y1)
        {
            clip = true;
            cx0 = x0;
            cy0 = y0;
            cx1 = x1;
            cy1 = y1;
        }

        internal void Unclip()
        {
            clip = false;
        }

        /// <summary>Inside the rectangle lines are cut to, with so much room to its edge.</summary>
        internal bool Shows(Vector2 p, float margin)
        {
            return !clip || (p.x >= cx0 + margin && p.x <= cx1 - margin && p.y >= cy0 + margin && p.y <= cy1 - margin);
        }

        internal void Seg(Vector2 a, Vector2 b, float t, Color col)
        {
            if (clip)
            {
                float u0 = 0f, u1 = 1f;
                Vector2 d0 = b - a;
                if (!Cut(-d0.x, a.x - cx0, ref u0, ref u1) || !Cut(d0.x, cx1 - a.x, ref u0, ref u1) ||
                    !Cut(-d0.y, a.y - cy0, ref u0, ref u1) || !Cut(d0.y, cy1 - a.y, ref u0, ref u1) || u0 >= u1) return;
                Vector2 from = a + d0 * u0;
                b = a + d0 * u1;
                a = from;
            }
            Vector2 d = b - a;
            if (d.sqrMagnitude < 1e-6f) return;
            Vector2 n = new Vector2(-d.y, d.x).normalized * (t * 0.5f);
            Tri(a + n, b + n, b - n, col);
            Tri(a + n, b - n, a - n, col);
        }

        private static bool Cut(float p, float q, ref float u0, ref float u1)
        {
            if (Mathf.Abs(p) < 1e-6f) return q >= 0f;
            float r = q / p;
            if (p < 0f) u0 = Mathf.Max(u0, r);
            else u1 = Mathf.Min(u1, r);
            return true;
        }

        /// <summary>A broken line: so many pixels drawn, so many left out.</summary>
        internal void Dash(Vector2 a, Vector2 b, float t, float on, float off, Color col)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.5f) return;
            // (what lies far outside the page is not walked along dash by dash)
            if (len > 4000f)
            {
                Seg(a, b, t, col);
                return;
            }
            d /= len;
            for (float at = 0f; at < len; at += on + off) Seg(a + d * at, a + d * Mathf.Min(len, at + on), t, col);
        }

        internal void Ring(Vector2 c, float r, float t, Color col, int steps)
        {
            Vector2 before = c + new Vector2(0f, -r);
            for (int i = 1; i <= steps; i++)
            {
                float a = 2f * Mathf.PI * i / steps;
                Vector2 p = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * r;
                Seg(before, p, t, col);
                before = p;
            }
        }

        internal void Disc(Vector2 c, float r, Color col, int steps)
        {
            Vector2 before = c + new Vector2(0f, -r);
            for (int i = 1; i <= steps; i++)
            {
                float a = 2f * Mathf.PI * i / steps;
                Vector2 p = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * r;
                Tri(c, before, p, col);
                before = p;
            }
        }

        /// <summary>An ellipse: its long axis along u (a unit vector on the page), half length a, half width b; broken = every other piece left out.</summary>
        internal void Ellipse(Vector2 c, Vector2 u, float a, float b, float t, Color col, int steps, bool broken)
        {
            Vector2 v = new Vector2(-u.y, u.x);
            Vector2 before = c + u * a;
            for (int i = 1; i <= steps; i++)
            {
                float th = 2f * Mathf.PI * i / steps;
                Vector2 p = c + u * (a * Mathf.Cos(th)) + v * (b * Mathf.Sin(th));
                if (!broken || (i & 1) == 1) Seg(before, p, t, col);
                before = p;
            }
        }

        internal void Diamond(Vector2 c, float r, float t, Color col, bool filled)
        {
            Vector2 n = new Vector2(c.x, c.y - r), e = new Vector2(c.x + r, c.y), s = new Vector2(c.x, c.y + r), w = new Vector2(c.x - r, c.y);
            if (filled)
            {
                Tri(n, e, s, col);
                Tri(n, s, w, col);
                return;
            }
            Seg(n, e, t, col);
            Seg(e, s, t, col);
            Seg(s, w, t, col);
            Seg(w, n, t, col);
        }

        internal void Cross(Vector2 c, float r, float t, Color col)
        {
            Seg(new Vector2(c.x - r, c.y), new Vector2(c.x + r, c.y), t, col);
            Seg(new Vector2(c.x, c.y - r), new Vector2(c.x, c.y + r), t, col);
        }

        /// <summary>An arrow head pointing along a compass bearing (north = up the page).</summary>
        internal void Arrow(Vector2 c, float bearingDeg, float length, float width, Color col)
        {
            float a = bearingDeg * Mathf.Deg2Rad;
            Vector2 f = new Vector2(Mathf.Sin(a), -Mathf.Cos(a)), s = new Vector2(-f.y, f.x);
            Tri(c + f * (length * 0.6f), c - f * (length * 0.4f) + s * (width * 0.5f), c - f * (length * 0.4f) - s * (width * 0.5f), col);
        }

        // ---------------------------------------------------------------- words

        // Double-width glyphs for the classified contact on the fixed-grid sonar displays.
        private const string ContactGlyphs = "未知大型目标";
        private static readonly int[][] ContactRows = {
            new[] {32,32,1022,32,32,2047,112,168,292,546,1057,32},
            new[] {512,512,1023,1297,273,2001,273,401,657,607,1024,0},
            new[] {32,32,32,2047,32,80,80,136,260,514,1025,0},
            new[] {2033,657,661,2037,661,660,1297,38,1022,32,32,2047},
            new[] {1022,514,514,1022,514,514,1022,514,514,514,1022,514},
            new[] {256,319,256,1984,383,776,938,1322,1353,265,264,280}
        };

        internal static float TextWidth(string s, float size)
        {
            int cells = s.Length;
            foreach (char c in s) if (c > 127 && ContactGlyphs.IndexOf(c) >= 0) cells++;
            return cells * 6f * size - size;
        }

        /// <summary>Words in the dot font: size = the size of a dot; anchor 0 = x is the left end, 1 the middle, 2 the right end; y is the top.</summary>
        internal void Text(float x, float y, string s, float size, Color col, int anchor)
        {
            if (string.IsNullOrEmpty(s)) return;
            float width = TextWidth(s, size);
            float at = anchor == 1 ? x - width * 0.5f : anchor == 2 ? x - width : x;
            for (int i = 0; i < s.Length; i++)
            {
                int glyph = s[i] > 127 ? ContactGlyphs.IndexOf(s[i]) : -1;
                if (glyph >= 0)
                {
                    float dot = size * .72f;
                    for (int r = 0; r < 12; r++)
                        for (int b = 0; b < 11; b++)
                            if ((ContactRows[glyph][r] & (1024 >> b)) != 0)
                                Box(at + (b + 2) * dot, y + (r - 1) * dot, dot, dot, col);
                    at += 12f * size;
                    continue;
                }
                byte[] g;
                if (Font.TryGetValue(s[i], out g))
                    for (int r = 0; r < 7; r++)
                    {
                        // (dots side by side go down as one box)
                        int row = g[r], b = 0;
                        while (b < 5)
                        {
                            if ((row & (0x10 >> b)) == 0)
                            {
                                b++;
                                continue;
                            }
                            int from = b;
                            while (b < 5 && (row & (0x10 >> b)) != 0) b++;
                            Box(at + from * size, y + r * size, (b - from) * size, size, col);
                        }
                    }
                at += 6f * size;
            }
        }

        internal static string Num(float v) { return Mathf.RoundToInt(v).ToString(System.Globalization.CultureInfo.InvariantCulture); }
        internal static string Num1(float v) { return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture); }
        /// <summary>A compass bearing as three figures.</summary>
        internal static string Brg(float deg) { return Mathf.RoundToInt(Mathf.Repeat(deg, 360f) % 360f).ToString("000", System.Globalization.CultureInfo.InvariantCulture).Replace("360", "000"); }
        /// <summary>Seconds as minutes and seconds.</summary>
        internal static string Clock(float seconds)
        {
            int s = Mathf.Max(0, Mathf.RoundToInt(seconds));
            return (s / 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The row of soft keys along the foot of a cockpit page, as the other pages have it.</summary>
        internal void Keys(string[] labels, int on)
        {
            float w = (W - 24f) / labels.Length;
            for (int i = 0; i < labels.Length; i++)
            {
                float x = 12f + i * w + 3f;
                if (i == on) Box(x, H - 30f, w - 6f, 20f, Dim);
                Frame(x, H - 30f, w - 6f, 20f, 1.5f, i == on ? Line : Soft);
                Text(x + (w - 6f) * 0.5f, H - 25f, labels[i], 1.5f, i == on ? White : Soft, 1);
            }
        }
    }
}
