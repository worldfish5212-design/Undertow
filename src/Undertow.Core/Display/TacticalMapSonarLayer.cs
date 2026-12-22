using System;
using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Content;
using Undertow.Boss;
using Undertow.Helm;
using Undertow.Stores;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// Core 0.0.31 pass 2: the sonar picture on the game's own M-key map, replacing the small RenderTexture sonar pages as the
    /// place where contacts are seen and worked. What is drawn is sensor-honest: a captain at the helm sees his boat's own
    /// picture (<see cref="HelmStation.ChartCarrier"/>), everybody else his side's shared picture (buoys, dipping sonar, ASW
    /// ships, reported submarines). Every sonar contact retains its own icon, including a decoy
    /// near a stock radar return. Only the detail and labels depend on zoom and occupancy.
    ///
    /// The vector layer is drawn by <see cref="TacticalMapOverlay"/> on its repaint (through <see cref="DrawMapLayer"/>, so
    /// the overlay itself stays free of the helm station); this component adds the pilot's ASW control bar on the map and
    /// the click that locks a sonar contact.
    /// </summary>
    public sealed class TacticalMapSonarLayer : MonoBehaviour
    {
        public const int MaxBearingRaysPerFrame = 16;
        public const float TrackPickRadiusPx = 22f;
        /// <summary>A MAD mark stays on the map this long, s.</summary>
        public const double MadMarkSeconds = 60.0;

        /// <summary>Tests: how often the layer was drawn, how many tracks and rays the last repaint showed.</summary>
        public static int Draws { get; private set; }
        public static int LastTracks { get; private set; }
        public static int LastRays { get; private set; }
        public static int BarDraws { get; private set; }

        internal static readonly Color SubAmber = new Color(1f, .74f, .2f), SubRed = new Color(1f, .27f, .22f),
            ShipTeal = new Color(.3f, .92f, .86f), ShipUnknown = new Color(1f, .9f, .55f), Selected = new Color(1f, 1f, 1f, .98f),
            RayFaint = new Color(.85f, .9f, .95f, .28f), ReachRing = new Color(.55f, .9f, 1f, .32f), PingRing = new Color(1f, .78f, .3f, .9f),
            MadAmber = new Color(1f, .8f, .2f),
            SosusEmerald = new Color(.28f, .96f, .62f), SosusCable = new Color(.35f, .9f, .82f, .62f), SosusDim = new Color(.55f, .6f, .62f, .75f),
            VlfCyan = new Color(.45f, .86f, 1f);

        // ---------------------------------------------------------------- arithmetic (checked offline)

        /// <summary>A track with a place to draw: made, not dropped, finite.</summary>
        public static bool ShouldDrawTrackOnMap(Track t)
        {
            return t != null && !t.Empty && !t.Dropped && !double.IsNaN(t.X) && !double.IsNaN(t.Z) &&
                   !double.IsInfinity(t.X) && !double.IsInfinity(t.Z);
        }

        public static bool IsSubmarineTrack(Track t)
        {
            return t != null && (t.Class == TrackClass.PossibleSubmarine || t.Class == TrackClass.ProbableSubmarine ||
                                 t.Class == TrackClass.ConfirmedSubmarine);
        }

        /// <summary>One line of bearing and nothing more: where the track's place is no better than a wedge.</summary>
        public static bool IsBearingOnly(Track t)
        {
            return t != null && t.Solution == TrackSolution.Wedge;
        }

        /// <summary>
        /// The uncertainty ellipse on the map: the selected track's whenever it is a readable size, another's only when it is
        /// neither a dot nor a sheet over half the map.
        /// </summary>
        public static bool ShouldDrawEllipseOnMap(bool selected, float majorPx, float minorPx)
        {
            return selected ? (majorPx >= 4f && majorPx <= 260f) : (majorPx >= 10f && majorPx <= 90f && minorPx >= 4f);
        }

        /// <summary>The tag of a sonar track on the map: "S01 SUB 86%", "T04 NON 40%", "S02 SUB CST".</summary>
        public static string FormatMapTrackLabel(Track t)
        {
            if (t == null) return "";
            string name;
            if (!string.IsNullOrEmpty(t.IdentifiedName)) name = Content.UndertowCampaignMissions.TrackName(t);
            else name = IsSubmarineTrack(t) ? "SUB" : TrackDesignator.ClassCode(t);
            return t.Label + " " + name + (t.Coasting ? " CST" : " " + Math.Round(t.SolutionPct) + "%");
        }

        /// <summary>The closest drawable non-friendly track within <paramref name="maxRadiusPx"/> of the pointer; null when none.</summary>
        public static Track PickMapTrack(IList<Track> tracks, Vector2 imageOrigin, float pixelsPerMetre, float screenHeight,
            Rect clipRect, Vector2 pointerGui, float maxRadiusPx)
        {
            if (tracks == null || pixelsPerMetre <= 0f || !clipRect.Contains(pointerGui)) return null;
            float best = maxRadiusPx * maxRadiusPx;
            Track pick = null;
            for (int i = 0; i < tracks.Count; i++)
            {
                Track t = tracks[i];
                if (!ShouldDrawTrackOnMap(t) || t.Iff == TrackIff.Friendly) continue;
                Vector2 p = TacticalMapOverlay.MapToScreen(imageOrigin, pixelsPerMetre, t.X, t.Z, screenHeight);
                if (!clipRect.Contains(p)) continue;
                float d2 = (p - pointerGui).sqrMagnitude;
                if (d2 > best) continue;
                best = d2;
                pick = t;
            }
            return pick;
        }

        /// <summary>The pilot's ASW bar on the map: the map is open, he flies a kit, and no captain is aiming on it.</summary>
        public static bool ShouldShowAswBar(bool mapMaximized, bool hasActiveKit, bool helmMapAim)
        {
            return mapMaximized && hasActiveKit && !helmMapAim;
        }

        /// <summary>
        /// A sonar track worth a mark of its own: every submarine, and anything else only while the stock radar does not
        /// already show it.
        /// </summary>
        public static bool HasSonarDetectedUnit(Track t, bool alreadyObservedByStockRadar)
        {
            return ShouldDrawTrackOnMap(t) && (IsSubmarineTrack(t) || !alreadyObservedByStockRadar);
        }

        /// <summary>Within <paramref name="radiusM"/> of one of the stock radar's fixes (x, z in the vectors' x, y).</summary>
        public static bool NearObserved(double x, double z, float radiusM, IList<Vector2> observedXZ)
        {
            if (observedXZ == null) return false;
            double r2 = (double)radiusM * radiusM;
            for (int i = 0; i < observedXZ.Count; i++)
            {
                double dx = x - observedXZ[i].x, dz = z - observedXZ[i].y;
                if (dx * dx + dz * dz <= r2) return true;
            }
            return false;
        }

        /// <summary>How close to a radar fix a sonar track is taken for the same ship: its ellipse, 400 m to 2.5 km.</summary>
        public static float SameShipRadius(Track t)
        {
            return t == null ? 400f : Mathf.Clamp(t.SemiMajor, 400f, 2500f);
        }

        /// <summary>A MAD mark young enough for the map (60 s).</summary>
        public static bool MadMarkFresh(double lastMark, double now)
        {
            return lastMark >= 0.0 && now >= lastMark && now - lastMark <= MadMarkSeconds;
        }

        /// <summary>Contacts the helm summary counts: drawable, not friendly.</summary>
        public static int CountContacts(IList<Track> tracks)
        {
            int n = 0;
            if (tracks == null) return 0;
            for (int i = 0; i < tracks.Count; i++)
                if (ShouldDrawTrackOnMap(tracks[i]) && tracks[i].Iff != TrackIff.Friendly) n++;
            return n;
        }

        /// <summary>The helm's one-line sonar state: "被动 · 接触 3 · 按 M 开声呐海图".</summary>
        public static string HelmSonarSummary(bool active, int contacts, bool zh)
        {
            return zh ? (active ? "主动" : "被动") + " · 接触 " + contacts + " · 按 M 开声呐海图"
                      : (active ? "Active" : "Passive") + " · contacts " + contacts + " · Press M for sonar map";
        }

        /// <summary>The top line of the pilot's map bar: the locked contact, or how to lock one.</summary>
        public static string AswLockSummary(Track t, double distanceM, bool zh)
        {
            if (t == null) return zh ? "未锁定声呐航迹 · 点击地图声呐目标锁定" : "No sonar track locked · click a sonar contact on the map";
            string name = !string.IsNullOrEmpty(t.IdentifiedName) ? Content.UndertowCampaignMissions.TrackName(t, zh) : IsSubmarineTrack(t) ? "SUB" : TrackDesignator.ClassCode(t);
            return (zh ? "声呐锁定: " : "Sonar lock: ") + t.Label + " " + name + " · " + TrackStoreCard.FormatDistance(distanceM) + " · " +
                   (t.Coasting ? "CST" : Math.Round(t.SolutionPct) + "%");
        }

        /// <summary>
        /// Core 0.0.31: the tag of a friendly VLF station on the map: "VLF" while sound, "VLF 受损" under half health,
        /// "VLF 失联" once destroyed (or below 5 %).
        /// </summary>
        public static string VlfMapLabel(bool alive, float health, bool zh)
        {
            if (!alive || float.IsNaN(health) || health <= ShoreFacilityLogic.VlfMinHealth) return ShoreFacilityLogic.VlfStatusText(VlfLinkState.Offline, zh);
            if (health < ShoreFacilityLogic.VlfDegradedHealth) return ShoreFacilityLogic.VlfStatusText(VlfLinkState.Degraded, zh);
            return "VLF";
        }

        /// <summary>Core 0.0.31: the tag of a friendly array terminal: "SOSUS 3/3", "SOSUS 1/3", "SOSUS 离线".</summary>
        public static string SosusMapLabel(bool alive, float health, bool zh)
        {
            int n = ShoreFacilityLogic.ActiveSosusNodes(alive, health);
            if (n <= 0) return zh ? "SOSUS 离线" : "SOSUS offline";
            return n==3?"SOSUS 3/3":n==2?"SOSUS 2/3":"SOSUS 1/3";
        }

        /// <summary>The buoy kind's short code: SB-P / SB-A / SB-T.</summary>
        public static string BuoyTypeCode(BuoyType t)
        {
            return t == BuoyType.Passive ? "SB-P" : t == BuoyType.Active ? "SB-A" : "SB-T";
        }

        // ---------------------------------------------------------------- which picture, which selection

        /// <summary>The picture the map shows: the manned helm's own, else the side's shared one.</summary>
        internal static TrackPicture ShownPicture(AcousticDriver driver, int side, out HelmStation helm)
        {
            helm = HelmStation.Instance;
            if (helm && helm.Active && helm.Boat)
            {
                AcousticCarrier carrier = helm.ChartCarrier;
                return carrier != null ? carrier.Own : null;
            }
            helm = null;
            if (driver == null || side < 0 || side >= driver.SidePictures.Count) return null;
            return driver.SidePictures[side];
        }

        private static AirKit PilotKit()
        {
            AswStation s = AswStation.Instance;
            return s ? s.Kit : null;
        }

        /// <summary>The ASW store selected on the native weapon wheel of the aircraft one flies; null when none.</summary>
        private static string PilotWeaponModel()
        {
            Aircraft air;
            if (!GameManager.GetLocalAircraft(out air) || !air || air.disabled || !air.weaponManager) return null;
            AirStoreWeapon w = AirStoreWeapon.Of(air.weaponManager.currentWeaponStation);
            return w ? w.Model : null;
        }

        // ---------------------------------------------------------------- drawing primitives

        private static Rect clip;
        private static GUIStyle word;
        private static void Line(Vector2 a, Vector2 b, float width, Color colour)
        {
            if (!TacticalMapOverlay.ClipSegment(clip, ref a, ref b)) return;
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < .25f) return;
            Matrix4x4 before = GUI.matrix;
            Color old = GUI.color;
            GUI.color = colour;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * .5f, length, width), Texture2D.whiteTexture);
            GUI.matrix = before;
            GUI.color = old;
        }

        private static void Dashed(Vector2 a, Vector2 b, float width, float on, float off, Color colour)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < .5f) return;
            if (length > 3000f) { Line(a, b, width, colour); return; }
            d /= length;
            for (float at = 0f; at < length; at += on + off) Line(a + d * at, a + d * Mathf.Min(length, at + on), width, colour);
        }

        private static void Ring(Vector2 c, float r, float width, Color colour, int steps)
        {
            // Large reach rings frequently enclose the entire viewport.
            float dx=Math.Max(Math.Abs(c.x-clip.xMin),Math.Abs(c.x-clip.xMax));
            float dy=Math.Max(Math.Abs(c.y-clip.yMin),Math.Abs(c.y-clip.yMax));
            if(r*r*.96f>dx*dx+dy*dy) return;
            SonarSprites.Ring(c,r,r,0,colour,false);
        }

        internal static readonly SonarCommands Commands=new SonarCommands();
        void OnDestroy() {SonarSprites.Release();}
        static readonly GUIContent mapLabel=new GUIContent();
        private static void Word(Vector2 at, string text, Color colour)
        {
            if (word == null)
            {
                word = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, wordWrap = false, alignment = TextAnchor.UpperLeft };
                word.normal.textColor = Color.white;
                word.padding = new RectOffset(0, 0, 0, 0);
            }
            word.fontSize = TacticalMapOverlay.MinimizedPass ? 9 : 11;
            mapLabel.text=text;
            Vector2 size = word.CalcSize(mapLabel);
            Rect r = new Rect(at.x, at.y, size.x, size.y);
            if (r.xMin < clip.xMin || r.xMax > clip.xMax || r.yMin < clip.yMin || r.yMax > clip.yMax) return;
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, .85f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), mapLabel, word);
            GUI.color = colour;
            GUI.Label(r, mapLabel, word);
            GUI.color = old;
        }

        private static Color Fade(Color c, float alpha) { return new Color(c.r, c.g, c.b, alpha); }

        private static Color TrackColour(Track t)
        {
            switch (t.Class)
            {
                case TrackClass.ProbableSubmarine:
                case TrackClass.ConfirmedSubmarine: return SubRed;
                case TrackClass.PossibleSubmarine: return SubAmber;
                case TrackClass.NotSubmarine: return ShipTeal;
                default: return ShipUnknown;
            }
        }

        /// <summary>The white selection brackets "[ ]" round a locked contact.</summary>
        private static void Brackets(Vector2 p, float r)
        {
            float l = 5f;
            Line(p + new Vector2(-r, -r), p + new Vector2(-r + l, -r), 1.6f, Selected);
            Line(p + new Vector2(-r, -r), p + new Vector2(-r, -r + l), 1.6f, Selected);
            Line(p + new Vector2(r, -r), p + new Vector2(r - l, -r), 1.6f, Selected);
            Line(p + new Vector2(r, -r), p + new Vector2(r, -r + l), 1.6f, Selected);
            Line(p + new Vector2(-r, r), p + new Vector2(-r + l, r), 1.6f, Selected);
            Line(p + new Vector2(-r, r), p + new Vector2(-r, r - l), 1.6f, Selected);
            Line(p + new Vector2(r, r), p + new Vector2(r - l, r), 1.6f, Selected);
            Line(p + new Vector2(r, r), p + new Vector2(r, r - l), 1.6f, Selected);
        }

        private static void Rays(Track t, Vector2 origin, float scale, double now, bool selected, ref int rays)
        {
            for (int i = t.Lines.Count - 1; i >= 0; i--)
            {
                Undertow.Tracks.Line l = t.Lines[i];
                if (now - l.Time > TrackPicture.LineLife) continue;
                if (rays >= MaxBearingRaysPerFrame) return;
                float reach = Mathf.Clamp(l.MaxRange > 0f ? l.MaxRange : 30000f, 500f, 60000f);
                Vector2 from = TacticalMapOverlay.DrawPoint(origin, scale, l.Sx, l.Sz);
                Vector2 to = from + TacticalMapOverlay.Along(l.Bearing) * (reach * scale);
                if (!TacticalMapOverlay.ClipSegment(clip, ref from, ref to)) continue;
                if (TacticalMapOverlay.MinimizedPass) to = from + Vector2.ClampMagnitude(to - from, 40f);
                if (selected) {Line(from, to, 1.4f, Fade(TrackColour(t), .9f));rays++;}
                else
                {
                    Line(from, to, 1f, RayFaint);
                    rays++;
                    // one ray each for the others: twenty contacts never become a fan of lines
                    return;
                }
            }
        }

        // ---------------------------------------------------------------- the map layer

        /// <summary>
        /// The M-map overlay's entry (its repaint): the shown picture's contacts, the locked one's ellipse and bearings, the
        /// selected weapon's reach, one's own active sonar ring and a fresh MAD mark. Never throws into the overlay.
        /// </summary>
        internal static void DrawMapLayer(Rect clipRect, Vector2 origin, float scale, int side, FactionHQ hq, AcousticDriver driver)
        {
            try
            {
                if (scale <= 0f || driver == null || driver.World == null) return;
                clip = clipRect;
                DrawShoreFacilities(origin, scale, side);
                if (HelmStation.AtHelm && !TacticalMapOverlay.MinimizedPass)
                    Word(new Vector2(clip.xMin + 14f, clip.yMin + 42f), SubmarineMapFog.Status(Zh()),
                        SubmarineMapFog.Silent ? SubAmber : VlfCyan);
                if (HelmStation.AtHelm && SubmarineMapFog.HasFreshVlfSnapshot(HelmStation.Instance.Boat,
                    SubmarineMapFog.SnapshotClock(HelmStation.Instance.Boat)))
                    DrawSnapshot(HelmStation.Instance.Boat.VlfSnapshot, origin, scale);
                HelmStation helm;
                TrackPicture picture = ShownPicture(driver, side, out helm);
                var snapshot=MapSnapshot.Shared;
                if(!snapshot.Matches(driver,side,hq,picture)) return;
                AirKit kit = helm == null ? PilotKit() : null;
                double now = driver.World.Now;
                Track selected = helm != null ? helm.SelectedTrack : kit != null ? kit.Fire.Current :
                    AswStation.Instance ? AswStation.Instance.RackTrack : null;

                // one's own place, the reach of the selected weapon, one's own active sonar
                bool hasOwn = false;
                double ownX = 0.0, ownZ = 0.0;
                float reachM = 0f;
                bool pinging = false;
                if (helm != null && helm.Boat && helm.Boat.Ship)
                {
                    Vector3 at = helm.Boat.Ship.GlobalPosition().AsVector3();
                    ownX = at.x; ownZ = at.z; hasOwn = true;
                    TrackStoreCard card = TrackStoreCard.For(helm.SelectedStore);
                    if (card != null) reachM = card.RangeMetres;
                    pinging = driver.ActiveSonar(helm.ChartCarrier);
                }
                else if (kit != null)
                {
                    ownX = kit.X; ownZ = kit.Z; hasOwn = true;
                    string model = PilotWeaponModel();
                    TrackStoreCard card = model != null ? TrackStoreCard.For(model) : null;
                    if (card != null) reachM = card.RangeMetres;
                    pinging = kit.Dip != null && kit.Dip.Down && kit.Dip.Active;
                }
                else if(AswStation.Instance && AswStation.Instance.RackAircraft){
                    var at=AswStation.Instance.RackAircraft.GlobalPosition();
                    ownX=at.x;ownZ=at.z;hasOwn=true;
                    string model=PilotWeaponModel();
                    var card=model==null?null:TrackStoreCard.For(model);
                    if(card!=null)reachM=card.RangeMetres;
                }
                if (hasOwn)
                {
                    Vector2 own = TacticalMapOverlay.DrawPoint(origin, scale, ownX, ownZ);
                    float reachPx = reachM * scale;
                    var console=K99BConsole.Current;
                    if(console!=null && !TacticalMapOverlay.MinimizedPass)
                    {
                        var gun=HelmStation.Instance.Boat.Fortress.Rail;
                        Ring(own,K99BRailgun.Range*scale,1.5f,SubAmber,160);
                        var boss=HelmStation.Instance.Boat.Fortress;
                        if(boss.Screen.Active)
                            Ring(TacticalMapOverlay.DrawPoint(origin,scale,boss.Screen.Origin.x,boss.Screen.Origin.z),K99BScreen.Radius*scale,2,VlfCyan,64);
                        if(boss.CoolingJamActive) Word(new Vector2(clip.xMin+14,clip.yMin+62),CoolingText(),SubAmber);
                        if(gun.Designated)
                        {
                            var p=TacticalMapOverlay.DrawPoint(origin,scale,gun.Point.x,gun.Point.z);
                            Line(own,p,2,SubRed);
                            Ring(p,6,2,SubRed,18);
                            if(gun.Ammo==Round.NUC) Ring(p,NuclearEffects.BlastDamageRadiusMetres(K99BRailgun.Yield)*scale,2,SubRed,72);
                            if(clip.Contains(p)) Word(p+new Vector2(9,8),Zh()?(gun.FixedPoint?"定距开火":"主炮目标"):(gun.FixedPoint?"Fixed point":"Main gun target"),SubRed);
                        }
                    }
                    if (reachPx >= 8f && reachPx <= 20000f) Ring(own, reachPx, 1.2f, ReachRing, 72);
                    if (pinging)
                    {
                        float beat = Mathf.Repeat(Time.unscaledTime * .7f, 1f);
                        Ring(own, 12f, 1.4f, Fade(PingRing, .85f), 20);
                        Ring(own, 14f + 26f * beat, 1.2f, Fade(PingRing, .8f * (1f - beat)), 28);
                    }
                }
                if (kit != null && kit.Mad != null && MadMarkFresh(kit.Mad.LastMark, now))
                {
                    Vector2 m = TacticalMapOverlay.DrawPoint(origin, scale, kit.Mad.MarkX, kit.Mad.MarkZ);
                    if (clip.Contains(m))
                    {
                        Line(m + new Vector2(0f, -8f), m + new Vector2(8f, 0f), 2.2f, MadAmber);
                        Line(m + new Vector2(8f, 0f), m + new Vector2(0f, 8f), 2.2f, MadAmber);
                        Line(m + new Vector2(0f, 8f), m + new Vector2(-8f, 0f), 2.2f, MadAmber);
                        Line(m + new Vector2(-8f, 0f), m + new Vector2(0f, -8f), 2.2f, MadAmber);
                        Word(m + new Vector2(11f, -7f), "MAD", MadAmber);
                    }
                }

                int shown = 0, rays = 0;
                if (picture != null)
                {
                    bool mini=TacticalMapOverlay.MinimizedPass;
                    Commands.Build(snapshot.Contacts,clip,new Vector2(origin.x,Screen.height-origin.y),
                        TacticalMapOverlay.MapEast,scale,mini,selected,Event.current.mousePosition,now);
                    foreach(var m in Commands.Marks)
                    {
                        Track t=m.Track;
                        Vector2 p=m.Point;
                        Color col=TrackColour(t);
                        if(t.Coasting) col=Fade(col,.55f);
                        if(IsBearingOnly(t) && (m.Focus || !mini && !t.Expendable))
                            Rays(t,origin,scale,now,m.Focus,ref rays);
                        if(m.Ring)
                        {
                            var axis=TacticalMapOverlay.Along(t.AxisDeg);
                            SonarSprites.Ring(p,t.SemiMajor*scale,Mathf.Max(2,t.SemiMinor*scale),
                                Mathf.Atan2(axis.y,axis.x)*Mathf.Rad2Deg,Fade(col,m.Focus?.9f:.45f),t.Coasting || t.Quality<=2);
                        }
                        if(m.Motion)
                        {
                            float run=Mathf.Clamp(t.SpeedKnots*AcousticModel.KnotsToMps*360*scale,8,60);
                            Line(p,p+TacticalMapOverlay.Along(t.CourseDeg)*run,1.3f,col);
                        }
                        SonarSprites.Icon(p,col,m.Sub,mini);
                        if(t==selected) Brackets(p,12);
                        if(m.Label) Word(m.Text,mini?t.Label:t.MapText,m.Focus?Selected:col);
                        shown++;
                    }
                }
                LastTracks = shown;
                LastRays = rays;
                Draws++;
            }
            catch (Exception)
            {
                // the sonar layer of a later game version must never cost the map its weapons and buoys
            }
        }

        private static void DrawSnapshot(SnapshotContact[] contacts, Vector2 origin, float scale)
        {
            if (contacts == null) return;
            foreach (SnapshotContact contact in contacts)
            {
                Vector2 p = TacticalMapOverlay.DrawPoint(origin, scale, contact.Pos.x, contact.Pos.z);
                if (!clip.Contains(p)) continue;
                Color tint = Fade(contact.Friendly ? VlfCyan : SubAmber, .65f);
                Ring(p, contact.IsSub ? 5f : 4f, 1f, tint, contact.IsSub ? 12 : 4);
                if (!TacticalMapOverlay.MinimizedPass) Word(p + new Vector2(7f, -7f), Content.UndertowCampaignMissions.ContactLabel(contact.Label), tint);
            }
        }

        /// <summary>Coastal facilities drawn on the last repaint (tests).</summary>
        public static int LastFacilities { get; private set; }

        internal static void DrawMinimapWires(Rect clipRect, Vector2 origin, float scale)
        {
            HelmStation helm = HelmStation.Instance;
            if (!WireGuideHud.ShowsWires(helm)) return;
            if (helm.Network.Remote) { WireGuideHud.DrawRemoteWires(helm, clipRect, origin, scale); return; }
            clip = clipRect;
            Unit ship = helm.Boat.Ship;
            Vector3 at = ship.GlobalPosition().AsVector3();
            Vector2 own = TacticalMapOverlay.DrawPoint(origin, scale, at.x, at.z);
            foreach (TorpedoRun run in TorpedoRun.DisplayWires(ship))
            {
                if (!run.TryGetWirePosition(out at)) continue;
                Vector2 p = TacticalMapOverlay.DrawPoint(origin, scale, at.x, at.z);
                bool selected = run == helm.SelectedWireRun;
                Color colour = selected ? WireGuideHud.WireBright : WireGuideHud.WireCyan;
                Dashed(own, p, 1.2f, 4f, 3f, colour);
                TorpedoWireGuide guide = run.WireGuide;
                if (guide.HasCustomWaypoint)
                {
                    Vector2 wp = TacticalMapOverlay.DrawPoint(origin, scale, guide.WaypointX, guide.WaypointZ);
                    Dashed(p, wp, 1f, 3f, 3f, WireGuideHud.WireAmber);
                    Ring(wp, 3f, 1f, WireGuideHud.WireAmber, 8);
                }
                if (!clip.Contains(p)) continue;
                if (selected) Brackets(p, 8f);
                string depth = selected && guide.OrderedDepthM > 0f ? "/" + guide.OrderedDepthM.ToString("0") + "m" : "";
                Word(p + new Vector2(8f, 3f), "W" + run.WireNumber + depth, colour);
            }
        }

        /// <summary>
        /// Core 0.0.31: one's own side's coastal facilities. An array terminal: dashed seabed cables out to its three
        /// hydrophone nodes S1-S3 (emerald rings while they listen, grey when silenced) with a faint listening arc round each
        /// live node. A VLF station: a "VLF" badge and a slow cyan broadcast ring (amber "VLF 受损" under half health, red
        /// "VLF 失联" destroyed).
        /// </summary>
        private static void DrawShoreFacilities(Vector2 origin, float scale, int side)
        {
            int drawn = 0;
            if (side < 0) { LastFacilities = 0; return; }
            bool zh = Zh();
            IList<SosusSiteSnapshot> arrays = ShoreFacilityDriver.SosusSites;
            for (int i = 0; i < arrays.Count; i++)
            {
                SosusSiteSnapshot s = arrays[i];
                if (s == null || s.Side != side) continue;
                Vector2 t = TacticalMapOverlay.DrawPoint(origin, scale, s.X, s.Z);
                for (int k = 0; k < ShoreFacilityLogic.SosusNodeCount; k++)
                {
                    Vector2 n = TacticalMapOverlay.DrawPoint(origin, scale, s.NodeX[k], s.NodeZ[k]);
                    bool on = s.NodeActive[k];
                    Dashed(t, n, 1.3f, 6f, 4f, on ? SosusCable : Fade(SosusDim, .45f));
                    if (!clip.Contains(n)) continue;
                    Ring(n, 6f, 1.8f, on ? SosusEmerald : SosusDim, 18);
                    if (on)
                    {
                        Ring(n, 2.5f, 2f, SosusEmerald, 8);
                        float reach = s.PassiveKm * 1000f * scale;
                        if (reach >= 14f && reach <= 6000f) Ring(n, reach, 1f, Fade(SosusEmerald, .16f), 64);
                    }
                    Word(n + new Vector2(8f, -6f), ShoreFacilityLogic.SosusNodeLabel(k), on ? SosusEmerald : SosusDim);
                }
                if (clip.Contains(t))
                {
                    Color c = s.Alive ? SosusEmerald : SubRed;
                    Line(t + new Vector2(-5f, -5f), t + new Vector2(5f, -5f), 2f, c);
                    Line(t + new Vector2(5f, -5f), t + new Vector2(5f, 5f), 2f, c);
                    Line(t + new Vector2(5f, 5f), t + new Vector2(-5f, 5f), 2f, c);
                    Line(t + new Vector2(-5f, 5f), t + new Vector2(-5f, -5f), 2f, c);
                    Word(t + new Vector2(9f, 4f), TacticalMapOverlay.MinimizedPass ? "SOSUS" : SosusMapLabel(s.Alive, s.Health, zh), c);
                }
                drawn++;
            }
            IList<VlfSiteSnapshot> stations = ShoreFacilityDriver.VlfSites;
            for (int i = 0; i < stations.Count; i++)
            {
                VlfSiteSnapshot v = stations[i];
                if (v == null || v.Side != side) continue;
                Vector2 p = TacticalMapOverlay.DrawPoint(origin, scale, v.X, v.Z);
                bool sound = v.Alive && v.Health > ShoreFacilityLogic.VlfMinHealth;
                Color c = !sound ? SubRed : v.Health < ShoreFacilityLogic.VlfDegradedHealth ? SubAmber : VlfCyan;
                if (sound)
                {
                    float beat = Mathf.Repeat(Time.unscaledTime * .35f, 1f);
                    Ring(p, 10f + 22f * beat, 1.1f, Fade(c, .55f * (1f - beat)), 28);
                    float h = Mathf.Min(1f, v.Health);
                    float reach = ShoreFacilityLogic.VlfMaxRangeM * (.35f + .65f * h) * scale;
                    if (reach >= 20f && reach <= 6000f) Ring(p, reach, 1f, Fade(c, .14f), 96);
                }
                if (!clip.Contains(p)) { drawn++; continue; }
                // the mast: a short spire with a cross-arm
                Line(p + new Vector2(0f, 6f), p + new Vector2(0f, -8f), 2f, c);
                Line(p + new Vector2(-5f, -3f), p + new Vector2(5f, -3f), 1.6f, c);
                Ring(p, 7f, 1.4f, Fade(c, .9f), 16);
                Word(p + new Vector2(10f, -8f), TacticalMapOverlay.MinimizedPass ? "VLF" : VlfMapLabel(v.Alive, v.Health, zh), c);
                drawn++;
            }
            LastFacilities = drawn;
        }

        // ---------------------------------------------------------------- the pilot on the map: lock and control

        internal static void Install(GameObject on)
        {
            on.AddComponent<TacticalMapSonarLayer>();
            PatchIconClicks();
        }

        private int pressButton = -1;
        private Vector2 pressStart;
        private float pressTime, pressExtent;
        private bool pressValid;
        private GUIStyle barTitle, barHint, barButton;
        private Texture2D barPlate, barEdge;

        internal static string CoolingText() {return Zh()?"散热排汽中 · 14km 雷达干扰生效":"Venting steam · 14 km radar jamming active";}
        internal static string SearchLabel(bool spiral) {return Zh() ? (spiral ? "搜索: 渐扩螺旋" : "搜索: 蛇形矿道")
                              : (spiral ? "SEARCH: SPIRAL" : "SEARCH: SNAKE");}
        private static bool Zh() { return HelmSettings.Chinese(); }

        private static bool HelmMapAim()
        {
            HelmStation h = HelmStation.Instance;
            return h && h.MapAim;
        }

        /// <summary>
        /// Core 0.0.31: the pointer is on the pilot's ASW bar while the bar is shown. The helm's map-input gate
        /// (HelmStation.MapMouseDown / PanelAtPointer) and the map icons' click prefix swallow such presses, so "投浮标",
        /// "吊放" or "清锁" never select a stock unit under the bar.
        /// </summary>
        internal static bool OverAswBar()
        {
            if (!DynamicMap.mapMaximized) return false;
            if(K99BConsole.OverBar() || OverSearchButton()) return true;
            if (!ShouldShowAswBar(true, PilotKit() != null || (AswStation.Instance && AswStation.Instance.RemoteAircraft), HelmMapAim())) return false;
            return PointerOnBar(Screen.width, Screen.height, Input.mousePosition);
        }

        /// <summary>Pure: a screen pointer (origin bottom-left) on the bar at the top of the map (GUI origin top-left).</summary>
        public static bool PointerOnBar(float screenWidth, float screenHeight, Vector2 mouse)
        {
            return MapStorePoint.BarRect(screenWidth).Contains(new Vector2(mouse.x, screenHeight - mouse.y));
        }

        /// <summary>Clicks on the map icons (uGUI) swallowed under the ASW bar (tests).</summary>
        public static int SwallowedIconClicks { get; private set; }

        /// <summary>Harmony prefix on MapIcon's IPointerClickHandler.OnPointerClick: false = the stock icon never sees the click.</summary>
        private static bool IconClick_Prefix()
        {
            bool over;
            try { over = OverAswBar(); }
            catch (Exception) { over = false; }
            if (over) SwallowedIconClicks++;
            return !over;
        }

        private static void PatchIconClicks()
        {
            try
            {
                System.Reflection.MethodInfo click = typeof(MapIcon)
                    .GetInterfaceMap(typeof(UnityEngine.EventSystems.IPointerClickHandler)).TargetMethods[0];
                if (click.Name != "UnityEngine.EventSystems.IPointerClickHandler.OnPointerClick")
                    throw new MissingMethodException(typeof(MapIcon).FullName, click.Name);
                new HarmonyLib.Harmony("undertow.map.aswbar").Patch(click,
                    new HarmonyLib.HarmonyMethod(typeof(TacticalMapSonarLayer), "IconClick_Prefix"));
            }
            catch (Exception ex)
            {
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow: the ASW bar's map-icon click guard is off: " + ex.Message);
            }
        }

        private void LateUpdate()
        {
            var driver=AcousticDriver.Instance;
            FactionHQ hq;
            if(!driver || driver.World==null || !GameManager.GetLocalHQ(out hq) || !hq) return;
            int side=driver.SideFor(hq);
            if(side<0) return;
            HelmStation helm;
            var picture=ShownPicture(driver,side,out helm);
            var snapshot=MapSnapshot.Shared;
            snapshot.Refresh(driver,side,hq,picture);
            if(DynamicMap.mapMaximized && K99BConsole.Current!=null) K99BConsole.Current.RefreshText();
        }
        private void Update()
        {
            if (!DynamicMap.mapMaximized || GameManager.gameState == GameState.Editor)
            {
                pressButton = -1;
                return;
            }
            MapInput.Poll();
            AirKit kit = PilotKit();
            if ((kit == null && !(AswStation.Instance && AswStation.Instance.RackAircraft)) || HelmMapAim())
            {
                pressButton = -1;
                return;
            }
            Vector2 mouse = Input.mousePosition;
            int down = Input.GetMouseButtonDown(0) ? 0 : Input.GetMouseButtonDown(1) ? 1 : -1;
            if (down >= 0)
            {
                pressButton = down;
                pressStart = mouse;
                pressTime = Time.unscaledTime;
                pressExtent = 0f;
                pressValid = !OverAswBar();
            }
            if (pressButton < 0) return;
            pressExtent = MapStorePoint.DragExtent(pressExtent, pressStart, mouse);
            if (!Input.GetMouseButtonUp(pressButton)) return;
            bool clicked = MapStorePoint.IsClick(pressExtent, Time.unscaledTime - pressTime, pressValid, !OverAswBar());
            pressButton = -1;
            if (!clicked) return;
            try
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                AcousticDriver driver = AcousticDriver.Instance;
                FactionHQ hq;
                Rect mapClip;
                if (!map || !map.mapImage || map.mapDimension <= 0f || !driver || driver.World == null) return;
                if (!GameManager.GetLocalHQ(out hq) || !hq || !TacticalMapOverlay.MapRect(map, out mapClip)) return;
                int side = driver.SideFor(hq);
                HelmStation helm;
                TrackPicture picture = ShownPicture(driver, side, out helm);
                if (picture == null || helm != null) return;
                float scale = 900f * map.mapImage.transform.lossyScale.x / map.mapDimension;
                Vector2 origin = map.mapImage.transform.position;
                Vector2 pointerGui = new Vector2(mouse.x, Screen.height - mouse.y);
                Track picked = PickMapTrack(picture.Tracks, origin, scale, Screen.height, mapClip, pointerGui, TrackPickRadiusPx);
                if (picked != null && AswStation.Instance) AswStation.Instance.SelectChartTrack(picked);
            }
            catch (Exception)
            {
            }
        }

        private static Texture2D Flat(Color colour)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, colour);
            t.Apply();
            return t;
        }

        private void Styles()
        {
            if (barTitle != null && barPlate && barEdge) return;
            barPlate = Flat(new Color(.02f, .09f, .14f, .88f));
            barEdge = Flat(new Color(1f, .74f, .25f, .9f));
            barTitle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false };
            barTitle.normal.textColor = new Color(.93f, .98f, 1f);
            barHint = new GUIStyle(barTitle) { fontSize = 13, fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleRight };
            barHint.normal.textColor = new Color(1f, .86f, .42f);
            barButton = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip, wordWrap = false };
        }

        /// <summary>The pilot's ASW bar on the M-map: the locked contact and the buoys, then the buoy, dip and lock buttons.</summary>
        internal enum BarAction { Depth, Active, Dip, RotarySalvo }
        private static readonly BarAction[] anglerBar = { BarAction.Depth, BarAction.Active, BarAction.Dip };
        private static readonly BarAction[] skuaBar = { BarAction.RotarySalvo, BarAction.Active, BarAction.Depth };
        private static readonly BarAction[] rackBar = { BarAction.Depth, BarAction.Active };
        internal static BarAction[] Controls(string key)
        {
            return key == "UT_Angler" ? anglerBar : key == "UT_Skua" ? skuaBar : rackBar;
        }

        static bool CarriesLightTorpedo(Aircraft a)
        {
            if(!a || a.weaponStations==null) return false;
            foreach(var s in a.weaponStations)
            {
                if(s==null || s.WeaponInfo==null) continue;
                string m=Content.AirStoreFittings.ResolveAirWeaponModel(null,s.WeaponInfo.weaponName);
                if(m=="LT-324" || m=="LT-324G") return true;
            }
            return false;
        }
        internal static bool SupportsActiveSearchStore(string model)
        {
            return model=="RDT-22" || model=="AShM-300T" || model=="LT-324" || model=="LT-324G";
        }

        internal static Unit SearchLauncher()
        {
            if(HelmStation.AtHelm)
            {
                var boat=HelmStation.Instance.Boat;
                if(boat.Stores!=null)
                    foreach(var line in boat.Stores.Lines)
                        if(SupportsActiveSearchStore(line.Model)) return boat.Ship;
                return null;
            }
            var station=AswStation.Instance;
            if(station && station.RackAircraft) return CarriesLightTorpedo(station.RackAircraft) ? station.RackAircraft : null;
            if(station && station.RemoteAircraft) return CarriesLightTorpedo(station.RemoteAircraft) ? station.RemoteAircraft : null;
            NuclearOption.Networking.Player player;
            if(GameManager.GetLocalPlayer(out player) && player && player.Aircraft &&
                CarriesLightTorpedo(player.Aircraft))
                return player.Aircraft;
            return null;
        }
        internal static Rect ComputeSearchButtonRect(float screenWidth, bool wireStripVisible)
        {
            Rect bar=MapStorePoint.BarRect(screenWidth);
            float topY=wireStripVisible ? WireGuideHud.StripRect(screenWidth).yMax+4f : bar.yMax+4f;
            return new Rect(bar.xMax-168f,topY,168f,28f);
        }
        internal static Rect SearchButtonRect()
        {
            return ComputeSearchButtonRect(Screen.width, WireGuideHud.ActiveOnMap(HelmStation.Instance));
        }
        internal static bool OverSearchButton()
        {
            return DynamicMap.mapMaximized && SearchLauncher() &&
                SearchButtonRect().Contains(new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y));
        }
        internal void DrawSearchButton(Unit launcher)
        {
            Styles();
            string model=launcher is Aircraft ? "LT-324" : "RDT-22";
            bool spiral=TorpedoSearchPattern.For(launcher,model)==TorpedoSearchMode.ExpandingSpiral;
            string label=SearchLabel(spiral);
            Rect button=SearchButtonRect();
            GUI.DrawTexture(button,barPlate);
            if(MapInput.Button(button,label,barButton)) TorpedoSearchPattern.Toggle(launcher,model);
        }

        private void OnGUI()
        {
            if (Event.current.type!=EventType.Repaint || !DynamicMap.mapMaximized) return;
            var launcher=SearchLauncher();
            if(launcher) DrawSearchButton(launcher);
            var boss=K99BConsole.Current;
            if(boss!=null)
            {
                Styles();
                boss.Draw(barPlate,barEdge,barTitle,barButton);
                return;
            }
            AswStation station = AswStation.Instance;
            AirKit kit = station ? station.Kit : null;
            if (!ShouldShowAswBar(DynamicMap.mapMaximized, kit != null || (station && station.RemoteAircraft), HelmMapAim())) return;
            try
            {
                AcousticDriver d = AcousticDriver.Instance;
                if (kit != null && (!d || d.World == null)) return;
                Styles();
                bool zh = Zh();
                Rect bar = MapStorePoint.BarRect(Screen.width);
                GUI.DrawTexture(bar, barPlate);
                GUI.DrawTexture(new Rect(bar.x, bar.yMax - 2f, bar.width, 2f), barEdge);
                float pad = 10f, row = 26f;
                bool remote = kit == null;
                Track locked = remote ? null : kit.Fire.Current;
                double dist = 0.0;
                if (locked != null)
                {
                    double dx = locked.X - kit.X, dz = locked.Z - kit.Z;
                    dist = Math.Sqrt(dx * dx + dz * dz);
                }
                string buoys = !remote ? AswStation.BuoyCountText(kit, zh) :
                    station.RemoteAircraft.definition.jsonKey==VentralBuoyBay.AircraftKey ?
                    (zh ? "浮标 " : "Buoys ") + Math.Max(0,station.RemoteBuoysRemaining) + "/20" :
                    station.RemoteBuoysRemaining < 0 ? "" : (zh ? "剩余 " : "Remaining ") + station.RemoteBuoysRemaining;
                string title = remote ? (zh ? "声呐浮标" : "Sonobuoys") : AswLockSummary(locked, dist, zh);
                GUI.Label(new Rect(bar.x + pad, bar.y + 4f, bar.width - 2f * pad - 110f, row), title, barTitle);
                GUI.Label(new Rect(bar.xMax - pad - 110f, bar.y + 4f, 110f, row), buoys, barHint);

                // the buttons share the second row
                string unit = remote ? station.RemoteAircraft.definition.jsonKey : kit.Spec.Key;
                var controls = Controls(unit);
                float gap = 6f, y = bar.y + 4f + row + 2f;
                float w = (bar.width - 2f * pad - gap * (controls.Length - 1)) / controls.Length;
                for (int i = 0; i < controls.Length; ++i)
                {
                    Rect button = new Rect(bar.x + pad + i * (w + gap), y, w, row);
                    switch (controls[i])
                    {
                        case BarAction.Depth:
                            float depth = remote ? BuoyField.DepthAt(unit,station.RemoteBuoyDepth) : kit.NextBuoyDepth;
                            if (MapInput.Button(button, (zh ? "浮标深度 " : "Buoy depth ") + depth + "m", barButton)) station.CycleDepth();
                            break;
                        case BarAction.Active:
                            bool ping = remote ? station.RemoteActive : kit.BuoysPinging;
                            if (MapInput.Button(button, (zh ? "浮标主动 " : "Buoy ping ") + (ping ? (zh ? "开" : "ON") : (zh ? "关" : "OFF")), barButton))
                            {
                                if (remote) station.RemoteCommand(0); else station.ToggleBuoysActive();
                            }
                            break;
                        case BarAction.RotarySalvo:
                            if (MapInput.Button(button, zh ? "旋转齐射 ×3" : "Rotary ×3", barButton)) station.DropRotarySalvo();
                            break;
                        case BarAction.Dip:
                            bool down = remote ? station.RemoteDip : kit.Dip != null && kit.Dip.Down;
                            bool active = remote ? station.RemoteDipPing : down && kit.Dip.Active;
                            string label = down ? (zh ? "吊放 收回" : "Dip • raise") : (zh ? "吊放 下放" : "Dip • lower");
                            if (down) label += zh ? (active ? "｜右键静默" : "｜右键发射") : (active ? " • RMB quiet" : " • RMB ping");
                            if (down && MapInput.Hit(button,1))
                            {
                                if (remote) station.RemoteCommand(2); else station.ToggleDipActive();
                            }
                            if (MapInput.Button(button, label, barButton))
                            {
                                if (remote) station.RemoteCommand(1); else station.ToggleDip();
                            }
                            break;
                    }
                }
                if (Event.current.type == EventType.Repaint) BarDraws++;
            }
            catch (Exception)
            {
            }
        }
    }
}
