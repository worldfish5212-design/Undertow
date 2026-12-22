using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Helm;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// The wire-guidance controls of the helm (Pass 3A-2): a strip under the M-map fire-control bar with one button per live
    /// HT-533 on its wire and, for the one being steered, its depth presets; the wires, ordered courses and the steered
    /// torpedo drawn on the M-map and the sonar plot; and the clicks that pick a torpedo and steer it. Host helm only: the
    /// runs live on the host.
    /// </summary>
    internal static class WireGuideHud
    {
        internal static readonly Color WireCyan = new Color(.3f, .95f, 1f, .8f), WireBright = new Color(.6f, 1f, 1f, 1f),
            WireAmber = new Color(1f, .78f, .3f, .95f), StripSelected = new Color(.35f, .95f, 1f, 1f), StripIdle = new Color(.55f, .65f, .7f, 1f);
        /// <summary>How close (page pixels) a click on the sonar plot must come to a torpedo to pick it.</summary>
        internal const float SonarPickRadius = 10f;
        internal const float StripHeight = 30f;

        static readonly GUIContent mapTag=new GUIContent();
        private static GUIStyle stripLabel, stripButton, mapWord;
        private static Texture2D stripPlate, stripEdge;
        private static Unit lastIconUnit;
        private static Rect clip;

        internal static bool HasSelection
        {
            get
            {
                var station = HelmStation.Instance;
                return HasWireSelection(lastIconUnit != null, station && station.SelectedWireRun,
                    station && station.Network != null && station.Network.SelectedRemoteWire != 0);
            }
        }

        internal static bool HasWireSelection(bool pickedIcon, bool localRun, bool remoteWire)
        {
            return pickedIcon || localRun || remoteWire;
        }

        internal static void ClearSelection()
        {
            lastIconUnit = null;
            var station = HelmStation.Instance;
            if (!station) return;
            station.SelectedWireRun = null;
            if (station.Network != null) station.Network.SelectedRemoteWire = 0;
        }

        // ---------------------------------------------------------------- where and when

        /// <summary>The strip: just under the fire-control bar, as wide as it.</summary>
        internal static Rect StripRect(float screenWidth)
        {
            Rect bar = MapStorePoint.BarRect(screenWidth);
            return new Rect(bar.x, bar.yMax + 4f, bar.width, StripHeight);
        }

        /// <summary>The captain aims on the M-map and has at least one HT-533 on its wire.</summary>
        internal static bool ActiveOnMap(HelmStation station)
        {
            return station && station.MapAim && ShowsWires(station);
        }

        internal static bool OverStrip(HelmStation station)
        {
            return ActiveOnMap(station) &&
                   StripRect(Screen.width).Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y));
        }

        /// <summary>The words for an ordered wire depth.</summary>
        internal static string DepthText(float depthM, bool zh)
        {
            return depthM > 0f ? depthM.ToString("0") + " m" : (zh ? "自动" : "AUTO");
        }

        /// <summary>A depth preset's button: auto, then shallow / medium / deep by depth.</summary>
        internal static string PresetLabel(float depthM, bool zh)
        {
            if (depthM <= 0f) return zh ? "自动" : "AUTO";
            string metres = depthM.ToString("0") + "m";
            if (!zh) return metres;
            return (depthM <= 30f ? "浅" : depthM <= 80f ? "中" : "深") + metres;
        }

        // ---------------------------------------------------------------- choosing and steering

        private static bool OwnLiveRun(HelmStation station, TorpedoRun run)
        {
            return station && station.Active && !station.Network.Remote && station.Boat && station.Boat.Ship &&
                   run && !run.Resolved && run.WireIntact && run.OwnerShip == station.Boat.Ship;
        }

        private static void Choose(HelmStation station, TorpedoRun run)
        {
            station.SelectedWireRun = run;
            if (run == null)
            {
                station.Say("已退出线导操控", "Wire steering released", 2f);
                return;
            }
            station.Say("已选定线导 #" + run.WireNumber + " · 右键改向 · 深度 " + DepthText(run.WireGuide.OrderedDepthM, true),
                "Wire #" + run.WireNumber + " selected · right-click to steer · depth " + DepthText(run.WireGuide.OrderedDepthM, false), 3f);
        }

        /// <summary>The stock map's selection holds a live friendly wire-guided torpedo: it is taken for steering (once per pick).</summary>
        internal static void SyncMapIconSelection(HelmStation station, DynamicMap map)
        {
            if (!station || !map || station.Network.Remote || !station.Boat || !station.Boat.Ship ||
                map.selectedIcons == null || map.selectedIcons.Count == 0 || !TorpedoRun.HasLiveWireRun(station.Boat.Ship))
            {
                lastIconUnit = null;
                return;
            }
            List<TorpedoRun> runs = TorpedoRun.DisplayWires(station.Boat.Ship);
            Unit found = null;
            TorpedoRun foundRun = null;
            for (int i = 0; i < map.selectedIcons.Count && foundRun == null; i++)
            {
                UnitMapIcon icon = map.selectedIcons[i] as UnitMapIcon;
                if (!icon || !icon.unit) continue;
                for (int j = 0; j < runs.Count; j++)
                {
                    Unit body = runs[j].WireBodyUnit;
                    if (body && body == icon.unit)
                    {
                        found = body;
                        foundRun = runs[j];
                        break;
                    }
                }
            }
            if (foundRun != null && found != lastIconUnit && station.SelectedWireRun != foundRun) Choose(station, foundRun);
            lastIconUnit = found;
        }

        /// <summary>A left-click on the map overlay picked one of the captain's own live wire torpedoes: steer it, keep the camera.</summary>
        internal static bool TrySelectPicked(HelmStation station, OrdnanceEntry picked)
        {
            if (picked == null || !OwnLiveRun(station, picked.Run)) return false;
            if (station.SelectedWireRun != picked.Run) Choose(station, picked.Run);
            return true;
        }

        /// <summary>Orders the steered torpedo to a point and says which way it now runs.</summary>
        private static bool SteerTo(HelmStation station, TorpedoRun run, GlobalPosition point)
        {
            Vector3 at;
            if (!run.TryGetWirePosition(out at) || !run.OrderWireWaypoint(point)) return false;
            string brg = Painter.Brg(AcousticModel.Bearing(at.x, at.z, point.x, point.z));
            double dx = (double)point.x - at.x, dz = (double)point.z - at.z;
            string range = TrackStoreCard.FormatDistance(TrackStoreCard.Distance(dx, dz));
            station.ReportStoreNotice("HT-533 线导改向 → 方位 " + brg + "° · " + range,
                "HT-533 wire steer → BRG " + brg + "° · " + range, 3f);
            return true;
        }

        /// <summary>The M-map right-click while a wire torpedo is steered: a new course for it (true: the launch aim is left alone).</summary>
        internal static bool TryHandleMapRightClick(HelmStation station, GlobalPosition point)
        {
            if (!station) return false;
            if (station.Network.Remote)
            {
                foreach (var wire in station.Network.RemoteWires)
                    if (wire.WireId == station.Network.SelectedRemoteWire)
                        return station.Network.SteerRemoteWire(AcousticModel.Bearing(wire.X, wire.Z, point.x, point.z), 0f, SubmarineWireOrder.FlagBearing);
                return false;
            }
            TorpedoRun run = station.SelectedWireRun;
            if (run == null || !run.WireIntact) return false;
            SteerTo(station, run, point);
            return true;
        }

        /// <summary>The captain's own live wire torpedo nearest a point of the sonar plot (page pixels), within the pick radius.</summary>
        internal static bool TryPickSonarWire(HelmStation station, Vector2 point, TacPlot plot, out TorpedoRun picked)
        {
            picked = null;
            if (plot == null || !station || !station.Active || station.Network.Remote || !station.Boat || !station.Boat.Ship) return false;
            List<TorpedoRun> runs = TorpedoRun.DisplayWires(station.Boat.Ship);
            float best = SonarPickRadius * SonarPickRadius;
            for (int i = 0; i < runs.Count; i++)
            {
                Vector3 at;
                if (!runs[i].TryGetWirePosition(out at)) continue;
                float d2 = (plot.At(at.x, at.z) - point).sqrMagnitude;
                if (d2 > best) continue;
                best = d2;
                picked = runs[i];
            }
            return picked != null;
        }

        /// <summary>A pick on the sonar plot: a wire torpedo under the click is taken for steering.</summary>
        internal static bool TrySelectSonarWire(HelmStation station, Vector2 point, TacPlot plot)
        {
            TorpedoRun picked;
            if (!TryPickSonarWire(station, point, plot, out picked)) return false;
            if (station.SelectedWireRun != picked) Choose(station, picked);
            else station.Say("线导 #" + picked.WireNumber + " · 点击海面或右键改向", "Wire #" + picked.WireNumber + " · click sea or right-click to steer", 2f);
            return true;
        }

        /// <summary>A click on open water of the sonar plot while a wire torpedo is steered: its new course.</summary>
        internal static bool TryHandleSonarWireClick(HelmStation station, GlobalPosition at)
        {
            if (!station || station.Network.Remote) return false;
            TorpedoRun run = station.SelectedWireRun;
            if (run == null || !run.WireIntact) return false;
            SteerTo(station, run, at);
            return true;
        }

        // ---------------------------------------------------------------- the strip on the M-map

        private static Texture2D Flat(Color colour)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, colour);
            t.Apply();
            return t;
        }

        private static void Styles()
        {
            if (stripLabel != null && stripPlate && stripEdge) return;
            stripPlate = Flat(new Color(.02f, .07f, .11f, .9f));
            stripEdge = Flat(new Color(.3f, .95f, 1f, .85f));
            stripLabel = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false };
            stripLabel.normal.textColor = new Color(1f, .86f, .42f);
            stripButton = new GUIStyle(GUI.skin.button) { fontSize = 12, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip, wordWrap = false };
        }

        private static string KeyName(HelmAction action)
        {
            string s = HelmSettings.KeyOf(action).ToString();
            if (s.StartsWith("Alpha")) s = s.Substring(5);
            return s;
        }

        private static bool StripButton(Rect r, string text, bool lit)
        {
            Color bg = GUI.backgroundColor, fg = GUI.contentColor;
            GUI.backgroundColor = lit ? StripSelected : StripIdle;
            GUI.contentColor = lit ? Color.white : new Color(.85f, .92f, .95f);
            bool hit = MapInput.Button(r, text, stripButton);
            GUI.backgroundColor = bg;
            GUI.contentColor = fg;
            return hit;
        }

        /// <summary>
        /// The wire strip: a button per live wire torpedo (cyan: being steered); with one steered, its depth presets, how to
        /// steer it and the way out.
        /// </summary>
        internal static void DrawMapStrip(HelmStation station, bool zh)
        {
            if (!station || !station.Boat || !station.Boat.Ship) return;
            if (station.Network.Remote) { DrawRemoteStrip(station.Network, zh); return; }
            List<TorpedoRun> runs = TorpedoRun.DisplayWires(station.Boat.Ship);
            if (runs.Count == 0) return;
            Styles();
            Rect r = StripRect(Screen.width);
            GUI.DrawTexture(r, stripPlate);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 2f, r.width, 2f), stripEdge);
            TorpedoRun sel = station.SelectedWireRun;
            float k = Mathf.Clamp(r.width / 720f, .6f, 1f);
            float pad = 6f, gap = 4f, h = 22f, y = r.y + 3f, x = r.x + pad;
            for (int i = 0; i < runs.Count; i++)
            {
                TorpedoRun run = runs[i];
                bool lit = run == sel;
                string label = sel == null ? (zh ? "线导 #" + run.WireNumber + " [连通]" : "WIRE #" + run.WireNumber + " [LINK]") : "#" + run.WireNumber;
                float w = (sel == null ? 118f : 40f) * k;
                if (x + w > r.xMax - pad) break;
                if (StripButton(new Rect(x, y, w, h), label, lit)) Choose(station, lit ? null : run);
                x += w + gap;
            }
            string depthKeys = "Shift+" + KeyName(HelmAction.Shallower) + "/" + KeyName(HelmAction.Deeper);
            if (sel == null)
            {
                string pick = zh ? "点选线导鱼雷以操控（或点地图上的图标）" : "Pick a wire torpedo to steer it (or click its map icon)";
                if (r.xMax - pad - x > 40f) GUI.Label(new Rect(x + gap, y, r.xMax - pad - x - gap, h), pick, stripLabel);
                return;
            }
            x += gap * 2f;
            float[] presets = TorpedoWireGuide.DepthPresets;
            float ordered = sel.WireGuide.OrderedDepthM;
            for (int i = 0; i < presets.Length; i++)
            {
                float w = (zh ? 58f : 52f) * k;
                if (x + w > r.xMax - pad - 56f * k) break;
                if (StripButton(new Rect(x, y, w, h), PresetLabel(presets[i], zh), Mathf.Abs(ordered - presets[i]) < .5f) &&
                    sel.OrderWireDepth(presets[i]))
                    station.Say("线导深度: " + DepthText(presets[i], true), "Wire depth: " + DepthText(presets[i], false), 2.5f);
                x += w + gap;
            }
            float exitW = 52f * k;
            Rect exit = new Rect(r.xMax - pad - exitW, y, exitW, h);
            float available = exit.x - x - gap * 2f;
            string steer = zh ? "\u53f3\u952e\u6539\u5411" : "RMB steer";
            string hint = steer + " \u00b7 " + depthKeys;
            if (stripLabel.CalcSize(new GUIContent(hint)).x > available) hint = steer;
            if (stripLabel.CalcSize(new GUIContent(hint)).x <= available)
                GUI.Label(new Rect(x + gap, y, available, h), hint, stripLabel);
            if (StripButton(exit, zh ? "退出" : "Exit", false)) Choose(station, null);
        }

        // ---------------------------------------------------------------- the wires on the M-map

        private static void DrawRemoteStrip(HelmNetwork network, bool zh)
        {
            Styles();
            var items = network.RemoteWires;
            if (items.Length == 0) return;
            Rect bar = StripRect(Screen.width);
            GUI.DrawTexture(bar, stripPlate);
            float x = bar.x + 4f, y = bar.y + 3f;
            int index = System.Array.FindIndex(items, item => item.WireId == network.SelectedRemoteWire);
            string label = index < 0 ? (zh ? "选择线导" : "Select wire") : items[index].Model + " #" + items[index].WireId;
            if (StripButton(new Rect(x, y, 118f, 23f), label, index >= 0))
            {
                index = (index + 1) % items.Length;
                network.SelectedRemoteWire = items[index].WireId;
            }
            if (index < 0) return;
            x += 122f;
            var wire = items[index];
            foreach (float depth in TorpedoWireGuide.DepthPresets)
            {
                if (StripButton(new Rect(x, y, 54f, 23f), PresetLabel(depth, zh), Mathf.Abs(depth-wire.OrderedDepthM)<.5f))
                    network.SteerRemoteWire(0f, depth, SubmarineWireOrder.FlagDepth);
                x += 58f;
            }
            if (StripButton(new Rect(x, y, 52f, 23f), zh ? "退出" : "Exit", false)) network.SelectedRemoteWire = 0;
        }

        internal static void DrawRemoteWires(HelmStation station, Rect bounds, Vector2 origin, float scale)
        {
            clip = bounds;
            var boat = station.Boat.Ship.GlobalPosition();
            Vector2 own = TacticalMapOverlay.DrawPoint(origin, scale, boat.x, boat.z);
            foreach (var wire in station.Network.RemoteWires)
            {
                bool selected = station.Network.SelectedRemoteWire == wire.WireId;
                var color = selected ? WireBright : WireCyan;
                Vector2 end = TacticalMapOverlay.DrawPoint(origin, scale, wire.X, wire.Z);
                Dashed(own, end, 1.4f, 5f, 3f, color);
                Line(end, end + TacticalMapOverlay.Along(wire.OrderedBearingDeg) * 18f, 1.4f, WireAmber);
                if (!clip.Contains(end)) continue;
                Ring(end, selected ? 7f : 4f, 1.2f, color, 12);
                Word(end + new Vector2(8f, 2f), "W" + wire.WireId + " " + DepthText(wire.OrderedDepthM, false), color);
            }
        }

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
            if (length > 4000f) { Line(a, b, width, colour); return; }
            d /= length;
            for (float at = 0f; at < length; at += on + off) Line(a + d * at, a + d * Mathf.Min(length, at + on), width, colour);
        }

        private static void Ring(Vector2 c, float r, float width, Color colour, int steps)
        {
            Vector2 before = c + new Vector2(0f, -r);
            for (int i = 1; i <= steps; i++)
            {
                float a = 2f * Mathf.PI * i / steps;
                Vector2 p = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * r;
                Line(before, p, width, colour);
                before = p;
            }
        }

        private static void Word(Vector2 at, string text, Color colour)
        {
            if (mapWord == null)
            {
                mapWord = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, wordWrap = false, alignment = TextAnchor.UpperLeft };
                mapWord.normal.textColor = Color.white;
                mapWord.padding = new RectOffset(0, 0, 0, 0);
            }
            mapTag.text=text;
            Vector2 size = mapWord.CalcSize(mapTag);
            Rect r = new Rect(at.x, at.y, size.x, size.y);
            if (r.xMin < clip.xMin || r.xMax > clip.xMax || r.yMin < clip.yMin || r.yMax > clip.yMax) return;
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, .85f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), mapTag, mapWord);
            GUI.color = colour;
            GUI.Label(r, mapTag, mapWord);
            GUI.color = old;
        }

        /// <summary>
        /// On the M-map: a dashed cyan wire from the boat to each of its live wire torpedoes; for the one steered (or any with an
        /// ordered course) a ring round it, the dashed course to its waypoint and its wire depth.
        /// </summary>
        internal static void DrawMapWires(HelmStation station, DynamicMap map, Rect clipRect, Vector2 origin, float scale)
        {
            if (!station || !map || !station.Boat || !station.Boat.Ship || scale <= 0f) return;
            if (station.Network.Remote) { DrawRemoteWires(station, clipRect, origin, scale); return; }
            List<TorpedoRun> runs = TorpedoRun.DisplayWires(station.Boat.Ship);
            if (runs.Count == 0) return;
            clip = clipRect;
            Vector3 boat = station.Boat.Ship.GlobalPosition().AsVector3();
            Vector2 own = TacticalMapOverlay.MapToScreen(origin, scale, boat.x, boat.z, Screen.height);
            TorpedoRun sel = station.SelectedWireRun;
            for (int i = 0; i < runs.Count; i++)
            {
                TorpedoRun run = runs[i];
                Vector3 at;
                if (!run.TryGetWirePosition(out at)) continue;
                bool lit = run == sel;
                Vector2 p = TacticalMapOverlay.MapToScreen(origin, scale, at.x, at.z, Screen.height);
                Dashed(own, p, lit ? 1.6f : 1.2f, 6f, 4f, lit ? WireBright : WireCyan);
                TorpedoWireGuide guide = run.WireGuide;
                if (!lit && !guide.HasCustomWaypoint) continue;
                if (guide.HasCustomWaypoint)
                {
                    Vector2 wp = TacticalMapOverlay.MapToScreen(origin, scale, guide.WaypointX, guide.WaypointZ, Screen.height);
                    Color course = lit ? WireBright : WireAmber;
                    Dashed(p, wp, 1.4f, 7f, 4f, course);
                    Line(wp + new Vector2(-5f, -5f), wp + new Vector2(5f, 5f), 1.6f, course);
                    Line(wp + new Vector2(-5f, 5f), wp + new Vector2(5f, -5f), 1.6f, course);
                }
                if (lit)
                {
                    float beat = Mathf.Repeat(Time.unscaledTime * .8f, 1f);
                    Ring(p, 13f, 1.8f, WireBright, 20);
                    Ring(p, 15f + 6f * beat, 1.1f, new Color(WireBright.r, WireBright.g, WireBright.b, .7f * (1f - beat)), 20);
                }
                string depth = guide.OrderedDepthM > 0f ? guide.OrderedDepthM.ToString("0") + "m" : "AUTO";
                Word(p + new Vector2(10f, 4f), "WIRE " + depth + " #" + run.WireNumber, lit ? WireBright : WireCyan);
            }
        }

        /// <summary>
        /// The M-map overlay's entry: the manned helm's wires, if it has any. The overlay itself stays free of the helm
        /// station; the station is looked up here.
        /// </summary>
        internal static void DrawHelmMapWires(DynamicMap map, Rect clipRect, Vector2 origin, float scale)
        {
            HelmStation station = HelmStation.Instance;
            if (ShowsWires(station)) DrawMapWires(station, map, clipRect, origin, scale);
        }

        /// <summary>The M-map overlay's left-click pick handed to the manned helm (true: taken for wire steering).</summary>
        internal static bool TrySelectPickedForHelm(OrdnanceEntry picked)
        {
            return picked != null && TrySelectPicked(HelmStation.Instance, picked);
        }

        internal static uint MatchRemoteWire(WireGuideItem[] entries, uint netId, uint persistentId)
        {
            foreach (WireGuideItem item in entries)
            {
                if (!item.Intact) continue;
                if (item.BodyPersistentId != 0 && persistentId != 0)
                {
                    if (item.BodyPersistentId == persistentId) return item.WireId;
                }
                else if (netId != 0 && netId == item.BodyNetId) return item.WireId;
            }
            return 0;
        }

        internal static uint RemoteWireForUnit(Unit unit)
        {
            if (!unit || !HelmStation.AtHelm || !HelmStation.Instance.Network.Remote) return 0;
            return MatchRemoteWire(HelmStation.Instance.Network.RemoteWires, unit.NetId,
                unit.persistentID.IsValid ? unit.persistentID.Id : 0);
        }

        internal static bool TrySelectPickedUnitForHelm(Unit unit)
        {
            uint id = RemoteWireForUnit(unit);
            if (id == 0) return false;
            HelmStation.Instance.Network.SelectedRemoteWire = id;
            return true;
        }

        /// <summary>Whether the M-map overlay has wires of the helm's boat to draw.</summary>
        internal static bool ShowsWires(HelmStation station)
        {
            return station && station.Active && station.Boat && station.Boat.Ship &&
                (station.Network.Remote ? station.Network.RemoteWires.Length > 0 : TorpedoRun.HasLiveWireRun(station.Boat.Ship));
        }

        // ---------------------------------------------------------------- the wires on the sonar plot

        /// <summary>
        /// On the sonar plot: the dashed wire from the boat to each of its live wire torpedoes, the ordered course and a W tag
        /// (W50: 50 m ordered); the one steered in a square frame.
        /// </summary>
        internal static void DrawSonarWires(Painter p, TacPlot plot, HelmStation station, SubmarinePlatform boat)
        {
            if (p == null || plot == null || !station || boat == null || station.Boat != boat || station.Network.Remote || !boat.Ship) return;
            if (!TorpedoRun.HasLiveWireRun(boat.Ship)) return;
            List<TorpedoRun> runs = TorpedoRun.DisplayWires(boat.Ship);
            Vector3 ship = boat.Ship.GlobalPosition().AsVector3();
            Vector2 own = plot.At(ship.x, ship.z);
            TorpedoRun sel = station.SelectedWireRun;
            for (int i = 0; i < runs.Count; i++)
            {
                TorpedoRun run = runs[i];
                Vector3 at;
                if (!run.TryGetWirePosition(out at)) continue;
                bool lit = run == sel;
                Vector2 c = plot.At(at.x, at.z);
                p.Dash(own, c, 1f, 4f, 3f, lit ? Painter.Line : Painter.Soft);
                TorpedoWireGuide guide = run.WireGuide;
                if (guide.HasCustomWaypoint)
                {
                    Vector2 wp = plot.At(guide.WaypointX, guide.WaypointZ);
                    p.Dash(c, wp, 1f, 3f, 3f, lit ? Painter.White : Painter.Amber);
                    if (p.Shows(wp, 4f)) p.Cross(wp, 3.5f, 1.1f, lit ? Painter.White : Painter.Amber);
                }
                if (!p.Shows(c, 6f)) continue;
                if (lit) p.Frame(c.x - 9f, c.y - 9f, 18f, 18f, 1f, Painter.White);
                string tag = guide.OrderedDepthM > 0f ? "W" + guide.OrderedDepthM.ToString("0") : "W";
                p.Text(c.x + 8f, c.y + 5f, tag, 1.1f, lit ? Painter.White : Painter.Line, 0);
            }
        }
    }
}
