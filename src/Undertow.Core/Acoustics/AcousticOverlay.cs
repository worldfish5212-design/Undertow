using System;
using System.Collections.Generic;
using System.Text;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Acoustics
{
    /// <summary>
    /// The debug plot of design 18.10: where everything really is, what the sensors of the unit being looked at hold
    /// and how much evidence they have, and the tracks of one picture with their ellipses. North is up. It shows the
    /// truth, so it only exists on the machine that runs the model (the host), behind a key of its own.
    /// </summary>
    public class AcousticOverlay : MonoBehaviour
    {
        public static bool Shown;
        /// <summary>Tests: which side's or boat's picture to draw; null = the one of the unit the camera follows.</summary>
        public static TrackPicture Forced;
        /// <summary>Tests: the unit in the middle of the plot; null = the one the camera follows.</summary>
        public static Unit Follow;

        private GUIStyle text, small;
        private float styledFor;
        private readonly StringBuilder sb = new StringBuilder(1024);

        private static readonly Color[] SideColour = { new Color(0.35f, 0.75f, 1f), new Color(1f, 0.45f, 0.35f), new Color(0.6f, 1f, 0.5f), new Color(1f, 0.8f, 0.3f) };
        private static readonly Color Nobody = new Color(0.75f, 0.75f, 0.75f);
        private static readonly Color TrackColour = new Color(1f, 0.92f, 0.3f);

        private void LateUpdate()
        {
            try
            {
                if (AcousticDriver.OverlayKey == null || !AcousticDriver.OverlayKey.Value.IsDown()) return;
                if (AcousticDriver.OverlayKey.Value.MainKey == KeyCode.F9 && Stores.MapStorePoint.ShortcutFrame == Time.frameCount) return;
                Shown = !Shown;
            }
            catch (Exception)
            {
            }
        }

        private static bool Chinese()
        {
            return Helm.HelmSettings.Chinese();
        }

        private static string T(string zh, string en)
        {
            return Chinese() ? zh : en;
        }

        private void OnGUI()
        {
            if (!Shown || Event.current.type != EventType.Repaint) return;
            AcousticDriver d = AcousticDriver.Instance;
            if (d == null || d.World == null) return;
            try
            {
                Draw(d);
            }
            catch (Exception ex)
            {
                Shown = false;
                UndertowPlugin.Log.LogWarning("Undertow: the acoustic debug plot was switched off: " + ex.Message);
            }
        }

        private void Styles(float k)
        {
            if (text != null && Mathf.Approximately(styledFor, k)) return;
            styledFor = k;
            if(text==null) text = new GUIStyle(GUI.skin.label);
            text.fontSize = Mathf.RoundToInt(13f * k);
            text.richText = false;
            text.wordWrap = false;
            text.normal.textColor = Color.white;
            if(small==null) small = new GUIStyle(text);
            small.fontSize = Mathf.RoundToInt(11f * k);
        }

        private void Draw(AcousticDriver d)
        {
            float k = Mathf.Max(0.75f, Screen.height / 1080f);
            Styles(k);
            AcousticWorld w = d.World;

            // what the camera follows decides the middle of the plot and whose picture is shown
            Unit followed = null;
            Vector3 middle = Vector3.zero;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (Follow != null)
            {
                followed = Follow;
                middle = followed.transform.position;
            }
            else if (csm != null)
            {
                followed = csm.followingUnit;
                middle = followed != null ? followed.transform.position : csm.transform.position;
            }
            GlobalPosition gm = GlobalPositionExtensions.ToGlobalPosition(middle);
            AcousticCarrier own = d.CarrierOf(followed);
            TrackPicture picture = Forced;
            if (picture == null && own != null) picture = own.Own != null ? own.Own : own.Side >= 0 && own.Side < d.SidePictures.Count ? d.SidePictures[own.Side] : null;
            if (picture == null && d.SidePictures.Count > 0) picture = d.SidePictures[0];

            float size = Mathf.Min(Screen.height * 0.64f, Screen.width * 0.44f);
            Rect plot = new Rect(Screen.width - size - 14f * k, 60f * k, size, size);
            float rangeKm = AcousticDriver.OverlayRange != null ? AcousticDriver.OverlayRange.Value : 25f;
            float pxPerMetre = size / 2f / (rangeKm * 1000f);
            Vector2 c = plot.center;

            Fill(plot, new Color(0.02f, 0.05f, 0.08f, 0.82f));
            Circle(c, size / 2f, new Color(1f, 1f, 1f, 0.25f), 1f);
            Circle(c, size / 4f, new Color(1f, 1f, 1f, 0.15f), 1f);
            Line(new Vector2(c.x, plot.yMin), new Vector2(c.x, plot.yMax), new Color(1f, 1f, 1f, 0.08f), 1f);
            Line(new Vector2(plot.xMin, c.y), new Vector2(plot.xMax, c.y), new Color(1f, 1f, 1f, 0.08f), 1f);
            Label(new Rect(c.x + 4f, plot.yMin + 2f, 200f, 20f), "N  " + rangeKm.ToString("0") + " km", small, new Color(1f, 1f, 1f, 0.6f));
            Label(new Rect(c.x + 4f, c.y - size / 4f, 200f, 20f), (rangeKm / 2f).ToString("0.#") + " km", small, new Color(1f, 1f, 1f, 0.45f));

            // what the followed unit's sensors hold: a line to each source, bright once it is a contact
            if (own != null)
            {
                for (int i = 0; i < own.Sensors.Count; i++)
                {
                    AcousticSensor s = own.Sensors[i];
                    foreach (SensorContact sc in s.Contacts.Values)
                    {
                        AcousticSource src = sc.Source;
                        if (src == null) continue;
                        Vector2 a = At(c, pxPerMetre, gm, s.X, s.Z), b = At(c, pxPerMetre, gm, src.X, src.Z);
                        if (!plot.Contains(b)) continue;
                        Line(a, b, sc.Held ? new Color(0.4f, 1f, 0.5f, 0.75f) : new Color(0.4f, 1f, 0.5f, 0.25f), sc.Held ? 2f : 1f);
                    }
                }
            }

            // the truth
            for (int i = 0; i < w.Sources.Count; i++)
            {
                AcousticSource src = w.Sources[i];
                Vector2 p = At(c, pxPerMetre, gm, src.X, src.Z);
                if (!plot.Contains(p)) continue;
                Color col = src.Side >= 0 ? SideColour[src.Side % SideColour.Length] : Nobody;
                if (!src.Alive) col.a = 0.35f;
                Fill(new Rect(p.x - 3f * k, p.y - 3f * k, 6f * k, 6f * k), col);
                // its heading
                float h = src.HeadingDeg * Mathf.Deg2Rad;
                Line(p, p + new Vector2(Mathf.Sin(h), -Mathf.Cos(h)) * (6f + src.SpeedKnots) * k, col, 1.5f);
                // above the mark: a track of this very thing writes its own words below the same place
                Label(new Rect(p.x + 6f * k, p.y - 19f * k, 320f * k, 18f * k),
                      Short(Content.UndertowCampaignMissions.SourceLabel(src.Owner, src.Name)) + "  " + src.LevelAt(w.Now).ToString("0") + " dB  " + src.SpeedKnots.ToString("0") + " kn" + (src.Depth > 6f ? "  -" + src.Depth.ToString("0") + " m" : ""),
                      small, col);
            }

            // the picture
            if (picture != null)
            {
                for (int i = 0; i < picture.Tracks.Count; i++)
                {
                    Track t = picture.Tracks[i];
                    Vector2 p = At(c, pxPerMetre, gm, t.X, t.Z);
                    Color col = TrackColour;
                    if (t.Class == TrackClass.NotSubmarine) col = new Color(0.8f, 0.8f, 0.8f);
                    if(!t.Expendable) Ellipse(p, t.SemiMajor * pxPerMetre, t.SemiMinor * pxPerMetre, t.AxisDeg, col, plot);
                    if (t.Ambiguous) Cross(At(c, pxPerMetre, gm, t.MirrorX, t.MirrorZ), 5f * k, new Color(col.r, col.g, col.b, 0.6f), plot);
                    if (!plot.Contains(p)) continue;
                    if(t.Expendable) {Display.SonarSprites.Icon(p,col,false,false);continue;}
                    Cross(p, 4f * k, col, plot);
                    if (t.HasMotion)
                    {
                        float h = t.CourseDeg * Mathf.Deg2Rad;
                        Line(p, p + new Vector2(Mathf.Sin(h), -Mathf.Cos(h)) * (8f + t.SpeedKnots * 1.5f) * k, col, 1.5f);
                    }
                    Label(new Rect(p.x + 6f * k, p.y + 4f * k, 360f * k, 18f * k), Describe(t), small, col);
                }
            }

            // the words
            sb.Length = 0;
            float localLayer=d.LayerDepthAt(gm.x,gm.z);
            sb.Append(T("声学调试图", "Acoustic debug plot")).Append("  ").Append(T("海况 ", "sea state ")).Append(d.SeaStateAt(gm.x,gm.z))
              .Append("  ").Append(T("层深 ", "layer ")).Append(localLayer > 0f ? localLayer.ToString("0") + " m" : T("无", "none"))
              .Append("  ").Append(w.Sources.Count).Append(T(" 声源 ", " sources ")).Append(w.Sensors.Count).Append(T(" 传感器  ", " sensors  "))
              .Append(d.CostMs.ToString("0.000")).Append(" ms");
            Label(new Rect(plot.xMin, plot.yMin - 22f * k, plot.width, 20f * k), sb.ToString(), text, Color.white);
            if (picture != null)
                Label(new Rect(plot.xMin, plot.yMax + 2f * k, plot.width, 20f * k),
                      T("航迹图：", "picture: ") + Content.UndertowCampaignMissions.SourceLabel(own != null && picture == own.Own ? own.Unit : null, picture.Name) + (own != null && picture == own.Own ? T("（本艇）", " (own boat)") : T("（阵营）", " (side)")) + "  " +
                      picture.Tracks.Count + T(" 条航迹", " tracks"), text, TrackColour);

            if (own != null)
            {
                float y = plot.yMax + 24f * k;
                for (int i = 0; i < own.Sensors.Count; i++)
                {
                    AcousticSensor s = own.Sensors[i];
                    foreach (SensorContact sc in s.Contacts.Values)
                    {
                        if (y > Screen.height - 24f * k) break;
                        string who = sc.Source != null ? Short(Content.UndertowCampaignMissions.SourceLabel(sc.Source.Owner, sc.Source.Name)) : sc.Pinger != null ? Short(Content.UndertowCampaignMissions.SourceLabel(sc.Pinger.Owner, sc.Pinger.Name)) : "?";
                        string channel = sc.Channel == 1 ? T("鱼雷频段", "torpedo band") : sc.Channel == 2 ? T("回波", "echo") : sc.Channel == 3 ? T("截获", "intercept") : T("被动", "passive");
                        Label(new Rect(plot.xMin, y, plot.width * 0.62f, 18f * k),
                              (Chinese() ? s.Spec.NameZh : s.Spec.Name) + " > " + who + "  " + channel + "  " + (sc.Range / 1000f).ToString("0.0") + " / " +
                              (sc.DetectionRange / 1000f).ToString("0.0") + " km" + (sc.Held ? "  " + sc.TrackingSeconds.ToString("0") + " s" : ""), small,
                              sc.Held ? new Color(0.5f, 1f, 0.6f) : new Color(0.7f, 0.7f, 0.7f));
                        // the evidence gathered towards the next bearing
                        Rect bar = new Rect(plot.xMin + plot.width * 0.64f, y + 5f * k, plot.width * 0.34f, 8f * k);
                        Fill(bar, new Color(1f, 1f, 1f, 0.12f));
                        Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(sc.Evidence), bar.height), sc.Held ? new Color(0.4f, 1f, 0.5f, 0.9f) : new Color(1f, 0.8f, 0.3f, 0.9f));
                        y += 17f * k;
                    }
                }
            }
        }

        private static string Describe(Track t)
        {
            string what;
            switch (t.Class)
            {
                case TrackClass.PossibleSubmarine: what = T("可能潜艇", "POSS SUB"); break;
                case TrackClass.ProbableSubmarine: what = T("很可能潜艇", "PROB SUB"); break;
                case TrackClass.ConfirmedSubmarine: what = T("确认潜艇", "CERT SUB"); break;
                case TrackClass.NotSubmarine: what = T("非潜艇", "NON SUB"); break;
                default: what = T("未知", "UNKNOWN"); break;
            }
            string kind = t.Kind == SourceKind.ConventionalSubmarine ? T(" 常规", " SSK") : t.Kind == SourceKind.NuclearSubmarine ? T(" 核", " SSN")
                : t.Kind == SourceKind.SurfaceShip ? T(" 水面", " surface") : t.Kind == SourceKind.Torpedo ? T(" 鱼雷", " torpedo") : "";
            return t.Label + " TQ" + t.Quality + " " + (Content.UndertowCampaignMissions.TrackAlias(t) ?? (what + kind)) + (t.HasMotion ? "  " + t.CourseDeg.ToString("000") + "/" + t.SpeedKnots.ToString("0") + "kn" : "") +
                   (t.Ambiguous ? T("  左右舷不明", "  side unknown") : "");
        }

        private static string Short(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            int cut = name.IndexOf("(Clone)", StringComparison.Ordinal);
            if (cut > 0) name = name.Substring(0, cut);
            return name.Length > 26 ? name.Substring(0, 26) : name;
        }

        // ---------------------------------------------------------------- drawing

        /// <summary>A place of the world on the plot: east to the right, north up.</summary>
        private static Vector2 At(Vector2 centre, float pxPerMetre, GlobalPosition middle, double x, double z)
        {
            return new Vector2(centre.x + (float)(x - middle.x) * pxPerMetre, centre.y - (float)(z - middle.z) * pxPerMetre);
        }

        private static void Fill(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static void Label(Rect r, string s, GUIStyle style, Color c)
        {
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), s, style);
            GUI.color = c;
            GUI.Label(r, s, style);
            GUI.color = old;
        }

        private static void Line(Vector2 a, Vector2 b, Color c, float width)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < 0.5f) return;
            Matrix4x4 m = GUI.matrix;
            Color old = GUI.color;
            GUI.color = c;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width / 2f, length, width), Texture2D.whiteTexture);
            GUI.matrix = m;
            GUI.color = old;
        }

        private static void Circle(Vector2 centre, float radius, Color c, float width)
        {
            Display.SonarSprites.Ring(centre,radius,radius,0,c,false);
        }

        private static void Cross(Vector2 p, float arm, Color c, Rect clip)
        {
            if (!clip.Contains(p)) return;
            Line(p - new Vector2(arm, 0f), p + new Vector2(arm, 0f), c, 1.5f);
            Line(p - new Vector2(0f, arm), p + new Vector2(0f, arm), c, 1.5f);
        }

        /// <summary>An ellipse with its long axis along a compass direction; the parts outside the plot are left out.</summary>
        private static void Ellipse(Vector2 centre, float major, float minor, float axisDeg, Color c, Rect clip)
        {
            if (major > clip.width * 6f) return;        // far too large to mean anything on this plot
            Display.SonarSprites.Ring(centre,major,minor,axisDeg-90,c,false);
        }
    }
}
