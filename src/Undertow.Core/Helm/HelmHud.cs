using System.Globalization;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    /// <summary>
    /// What the helm station shows (design 14.9 "helm station": telegraph and depth panels, rudder, masts): drawn with
    /// Unity's immediate-mode GUI so that it needs no assets. Sizes are for a 1080-line screen and scale with it.
    /// </summary>
    internal sealed class HelmHud
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly Color Panel = new Color(0.04f, 0.07f, 0.09f, 0.78f);
        private static readonly Color Line = new Color(0.55f, 0.75f, 0.8f, 0.5f);
        private static readonly Color Ink = new Color(0.86f, 0.95f, 0.96f, 1f);
        private static readonly Color Dim = new Color(0.6f, 0.72f, 0.75f, 1f);
        private static readonly Color On = new Color(0.25f, 0.85f, 0.75f, 1f);
        private static readonly Color Warn = new Color(1f, 0.78f, 0.25f, 1f);
        private static readonly Color Bad = new Color(1f, 0.38f, 0.32f, 1f);

        private readonly HelmStation station;
        internal readonly InventoryPanel Inventory = new InventoryPanel();
        private GUIStyle text, small, big, centre;
        private int builtFor;
        private bool zh;
        internal int StorePageDraws { get; private set; }

        internal HelmHud(HelmStation station)
        {
            this.station = station;
        }

        private string T(string chinese, string english)
        {
            return zh ? chinese : english;
        }

        private void Styles(float k)
        {
            int size = Mathf.RoundToInt(17f * k);
            if (text != null && builtFor == size) return;
            builtFor = size;
            text = new GUIStyle(GUI.skin.label);
            text.fontSize = size;
            text.normal.textColor = Ink;
            text.alignment = TextAnchor.MiddleLeft;
            text.wordWrap = false;
            text.clipping = TextClipping.Overflow;
            small = new GUIStyle(text);
            small.fontSize = Mathf.RoundToInt(13f * k);
            small.normal.textColor = Dim;
            small.wordWrap = true;
            small.alignment = TextAnchor.UpperLeft;
            big = new GUIStyle(text);
            big.fontSize = Mathf.RoundToInt(30f * k);
            centre = new GUIStyle(text);
            centre.alignment = TextAnchor.MiddleCenter;
            centre.fontSize = Mathf.RoundToInt(14f * k);
        }

        private static void Fill(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void Label(Rect r, string s, GUIStyle style, Color c)
        {
            Color old = style.normal.textColor;
            style.normal.textColor = c;
            GUI.Label(r, s, style);
            style.normal.textColor = old;
        }

        private void Cell(Rect r, string s, bool lit, Color litColor)
        {
            Fill(r, lit ? new Color(litColor.r, litColor.g, litColor.b, 0.85f) : new Color(1f, 1f, 1f, 0.07f));
            Label(r, s, centre, lit ? new Color(0.02f, 0.06f, 0.07f, 1f) : Dim);
        }

        private static string N(float v, string format)
        {
            return v.ToString(format, Inv);
        }

        private void ShowOwnStore(TorpedoRun run,float scale)
        {
            var model=run ? run.VisibleModel : null;
            var manager=SceneSingleton<CameraStateManager>.i;
            if(!model || !manager || !manager.mainCamera) return;
            var screen=manager.mainCamera.WorldToScreenPoint(model.position);
            if(screen.z<=0 || screen.x<0 || screen.x>Screen.width || screen.y<0 || screen.y>Screen.height) return;
            float x=screen.x,y=Screen.height-screen.y;
            Fill(new Rect(x-2*scale,y-2*scale,4*scale,4*scale),On);
            var tag=new Rect(Mathf.Clamp(x+7*scale,0f,Screen.width-190*scale),Mathf.Clamp(y-22*scale,0f,Screen.height-23*scale),190*scale,23*scale);
            Fill(tag,Panel);
            Label(tag,run.Model+T(" · 在途"," · In transit"),centre,Ink);
        }

        private void MastRow(SubmarinePlatform b,float cx,float cy,float row,float k)
        {
            // ---- masts
            Label(new Rect(cx, cy, 70f * k, row), T("桅杆", "Masts"), text, Dim);
            string[] masts = zh ? new string[] { "潜望镜", "电侦", "通信", "通气管", "雷达" } : new string[] { "Scope", "ESM", "Comms", "Snorkel", "Radar" };
            HelmAction[] keys = new HelmAction[] { HelmAction.Periscope, HelmAction.Esm, HelmAction.Comms, HelmAction.Snorkel, HelmAction.Radar };
            float mw = 100f * k;
            for (int i = 0; i < MastSet.Count; i++)
            {
                MastKind m = (MastKind)i;
                Rect r = new Rect(cx + 70f * k + i * (mw + 3f * k), cy + 3f * k, mw, row - 6f * k);
                if (!b.Masts.Fitted(m))
                {
                    Cell(r, "—", false, On);
                    continue;
                }
                bool damaged = b.Masts.Damaged(m);
                if(b.Fortress && !damaged && GUI.Button(r,GUIContent.none,GUIStyle.none)) station.Inject(keys[i]);
                bool exposed = b.Masts.Exposed(m, b.Depth);
                Fill(r, new Color(1f, 1f, 1f, 0.07f));
                Color mc = damaged ? Bad : exposed ? Warn : On;
                Fill(new Rect(r.x, r.y, r.width * b.Masts.Position(m), r.height), new Color(mc.r, mc.g, mc.b, 0.8f));
                string cap = KeyName(keys[i]) + " " + masts[i] + (damaged ? T(" 损", " X") : "");
                Label(r, cap, centre, b.Masts.Position(m) > 0.5f ? new Color(0.02f, 0.06f, 0.07f, 1f) : Dim);
            }
        }

        internal void Draw()
        {
            zh = HelmSettings.Chinese();
            float k = Screen.height / 1080f * Mathf.Clamp(HelmSettings.HudScale != null ? HelmSettings.HudScale.Value : 1f, 0.6f, 2f);
            Styles(k);
            string notice = station.Notice;
            if (!station.Active)
            {
                if (notice.Length > 0) Toast(notice, k);
                return;
            }
            SubmarinePlatform b = station.Boat;
            if (b == null || b.Spec == null || b.Power == null) return;
            if (station.Camera != null && station.Camera.PeriscopeView) Periscope(b, k);
            // a hostile torpedo inside the 2.5 km hard-kill zone (0.0.27): an urgent banner over every view
            if (b.Defense != null && b.Defense.ThreatInsideHardKillZone) DrawTorpedoBanner(b.Defense, k);

            bool remote = station.Network.Remote;
            // 7.7: weapon name/status stays on radar, sonar and HUD status lines, not floating in 3D third-person space.
            HelmReplyV2 host = station.Network.State;
            // the local helm's panel carries the two damage-control rows (0.0.26): 350 + 62, and the countermeasures row
            // (0.0.27): 412 + 32 = 444
            bool cmRow = !remote && b.Defense != null && b.Stores != null;
            float w = 600f * k, h = (remote ? (b.Fortress?343f:313f) : (b.Flooding != null ? 412f : 350f) + (cmRow ? 32f : 0f)) * k, x = 22f * k, y = Screen.height - h - 22f * k;
            BoatStores stores = station.VisibleStores;
            if (station.StoresOpen && stores != null)
            {
                if (Inventory.Draw(stores, b.Spec, zh, HelmSettings.HudScale.Value, station)) station.CloseInventory();
                if (Event.current.type == EventType.Repaint) StorePageDraws++;
                return;
            }
            Fill(new Rect(x, y, w, h), Panel);
            Fill(new Rect(x, y, w, 2f * k), Line);
            SonarSummary(x, y, w, k);
            float pad = 14f * k, row = 30f * k, cx = x + pad, cy = y + 8f * k, cw = w - 2f * pad;

            // ---- title
            Label(new Rect(cx, cy, cw, row), T("艇长台 · ", "Helm · ") + b.Ship.unitName, text, Ink);
            string state = b.State == DepthState.Surfaced ? T("水面", "Surfaced") : b.State == DepthState.Periscope ? T("潜望深度", "Periscope depth") :
                           b.State == DepthState.Shallow ? T("浅深度", "Shallow") : T("深潜", "Deep");
            GUIStyle right = new GUIStyle(text);
            right.alignment = TextAnchor.MiddleRight;
            Label(new Rect(cx, cy, cw, row), state, right, On);
            cy += row + 2f * k;

            // ---- engine order telegraph
            Label(new Rect(cx, cy, 70f * k, row), T("车钟", "Engine"), text, Dim);
            string[] bells = zh ? new string[] { "倒车", "停车", "前进一", "前进二", "标准", "全速", "最大" } : new string[] { "Back", "Stop", "1/3", "2/3", "Std", "Full", "Flank" };
            float bw = 50f * k, bx = cx + 70f * k;
            for (int i = 0; i < bells.Length; i++)
                Cell(new Rect(bx + i * (bw + 3f * k), cy + 3f * k, bw, row - 6f * k), bells[i], (int)b.EngineOrder == i, i == 0 ? Warn : On);
            bool capped = !remote && Mathf.Abs(PowerPlant.OrderedKnots(b.Spec, b.EngineOrder)) > b.SpeedLimitKnots + 0.05f;
            Label(new Rect(cx, cy, cw, row), N(remote ? host.Speed : b.SpeedKnots, "0.0") + T(" 节", " kn") + (capped ? T("  限", "  max ") + N(b.SpeedLimitKnots, "0.0") : ""), right, capped ? Warn : Ink);
            cy += row;

            // ---- course and rudder
            Label(new Rect(cx, cy, 70f * k, row), T("航向", "Course"), text, Dim);
            Label(new Rect(cx + 70f * k, cy, 90f * k, row), N(b.HeadingDeg, "000") + "°", text, Ink);
            Label(new Rect(cx + 160f * k, cy, 50f * k, row), T("舵", "Rudder"), text, Dim);
            Rect bar = new Rect(cx + 215f * k, cy + 11f * k, 170f * k, 8f * k);
            Fill(bar, new Color(1f, 1f, 1f, 0.1f));
            Fill(new Rect(bar.x + bar.width * 0.5f - 1f, bar.y - 3f * k, 2f, bar.height + 6f * k), Line);
            float rud = Mathf.Clamp(b.RudderOrder, -1f, 1f);
            Fill(new Rect(bar.x + bar.width * 0.5f + Mathf.Min(0f, rud) * bar.width * 0.5f, bar.y, Mathf.Abs(rud) * bar.width * 0.5f, bar.height), On);
            Label(new Rect(cx, cy, cw, row), T("纵倾 ", "Pitch ") + N(b.PitchDeg, "+0.0;-0.0;0.0") + "°", right, Mathf.Abs(b.PitchDeg) > 15f ? Warn : Ink);
            cy += row;

            // ---- running orders and noise (design 4.2, 14.9): they cap the speed, the telegraph stays as rung
            if (!remote)
            {
                Label(new Rect(cx, cy, 70f * k, row), T("航行", "Running"), text, Dim);
                float ow = 138f * k;
                Cell(new Rect(cx + 70f * k, cy + 3f * k, ow, row - 6f * k), KeyName(HelmAction.SilentRunning) + T(" 静默航行", " Silent running"), b.SilentRunning, On);
                Cell(new Rect(cx + 70f * k + ow + 3f * k, cy + 3f * k, ow, row - 6f * k), KeyName(HelmAction.AvoidCavitation) + T(" 避免空化", " Avoid cavitation"), b.AvoidCavitation, On);
                string noise = T("噪声 ", "Noise ") + N(b.Signature, "0") + " dB" + (b.Cavitating ? T("  空化!", "  cavitating!") : "");
                Label(new Rect(cx, cy, cw, row), noise, right, b.Cavitating ? Warn : Ink);
                cy += row;
            }

            // ---- depth
            Label(new Rect(cx, cy + 4f * k, 70f * k, row), T("深度", "Depth"), text, Dim);
            float rated = remote ? b.Spec.WorkingDepth : b.EffectiveWorkingDepth;
            Label(new Rect(cx + 70f * k, cy, 150f * k, row + 10f * k), N(b.Depth, b.Fortress?"0.0":"0") + " m", big, b.Depth > rated ? Bad : Ink);
            bool surfaceOrder = b.EmergencyBlow || b.OrderedDepth <= (remote ? host.Draft : b.SurfacedDraft) + 0.5f;
            float limit = remote ? host.Limit : b.MaxOrderDepth();
            string ordered = surfaceOrder ? T("令 水面", "ordered: surface") : T("令 ", "ordered ") + N(b.OrderedDepth, b.Fortress?"0.#":"0") + " m";
            if (!surfaceOrder && b.OrderedDepth > limit + 0.5f) ordered += T("（受限 ", " (held at ") + N(limit, "0") + " m" + T("）", ")");
            Label(new Rect(cx + 225f * k, cy + 4f * k, 300f * k, row), ordered, text, !surfaceOrder && b.OrderedDepth > limit + 0.5f ? Warn : Ink);
            Label(new Rect(cx, cy + 4f * k, cw, row), N(-b.SinkRate, "+0.0;-0.0;0.0") + " m/s", right, Dim);
            cy += row + 8f * k;
            string[] names = zh ? new string[] { "水面", "潜望", "浅", "中", "深", "极限" } : new string[] { "Surf", "Peri", "40", "100", "Deep", "Max" };
            float pw = 80f * k;
            for (int i = 0; i < station.DepthPresets.Length && i < names.Length; i++)
            {
                string caption = names[i] + (i >= 2 ? " " + N(station.DepthPresets[i], "0") : "");
                Cell(new Rect(cx + 70f * k + i * (pw + 3f * k), cy + 2f * k, pw, row - 8f * k), caption, station.PresetIndex == i && !b.EmergencyBlow, On);
            }
            cy += row - 2f * k;
            if (remote)
            {
                string config;
                if (PlatformConfiguration.HostHash != null)
                {
                    bool same = PlatformConfiguration.HostHash == PlatformConfiguration.EffectiveHash;
                    DiveRates rates = PlatformConfiguration.RatesFor(b.Spec);
                    config = same ? T("主机配置 · 与本地一致", "Host settings · match local") : T("主机配置 · 与本地不同", "Host settings · differ from local");
                    config += "\n" + T("下潜 / 速潜 / 吹除 ", "Dive / crash dive / blow ") +
                        N(rates.Dive, "0.##") + " / " + N(rates.CrashDive, "0.##") + " / " + N(rates.EmergencyBlow, "0.##") +
                        T(" 米/秒   电池续航 ×", " m/s   Battery endurance ×") + N(PlatformConfiguration.BatteryEnduranceMultiplier, "0.##");
                }
                else if (PlatformConfigNetwork.Rejected) config = T("主机配置版本或数据不兼容", "Host settings are incompatible");
                else config = PlatformConfigNetwork.Requested ? T("正在接收主机配置", "Receiving host settings") :
                    T("主机尚未提供平台配置", "Host platform settings unavailable");
                Label(new Rect(cx, cy, cw, 42f * k), config, small, PlatformConfiguration.HostHash != null ? Ink : Warn);
                cy += 42f * k;
                string controls = KeyName(HelmAction.TelegraphUp) + "/" + KeyName(HelmAction.TelegraphDown) + T(" 车钟   ", " engine   ") +
                    KeyName(HelmAction.RudderPort) + "/" + KeyName(HelmAction.RudderStarboard) + T(" 舵   ", " rudder   ") +
                    KeyName(HelmAction.Shallower) + "/" + KeyName(HelmAction.Deeper) + T(" 深度（Shift 微调）   ", " depth (Shift: fine)   ") +
                    station.CrashKeyLabel + T(" 速潜   ", " crash dive   ") + KeyName(HelmAction.EmergencyBlow) + T(" 长按吹除   ", " hold: blow   ") +
                    (b.Elytra != null ? KeyName(HelmAction.DeckCovers) + T(" 舱盖预览   ", " cover preview   ") : "") +
                    (stores != null ? KeyName(HelmAction.StoresPage) + T(" 库存   ", " stores   ") : "") +
                    KeyName(HelmAction.Leave) + T(" 离开", " leave");
                string status = b.EmergencyBlow ? T("紧急吹除", "Emergency blow") : b.CrashDive ? T("速潜", "Crash dive") : T("远程操艇", "Remote helm");
                if (station.BlowHeld > 0f) status += "  " + N(station.BlowHeld * 100f, "0") + "%";
                if(b.Fortress) {MastRow(b,cx,cy,row,k);cy+=row;}
                Label(new Rect(cx, cy, cw, row), notice.Length > 0 ? status + "  ·  " + notice : status, text, On);
                GUI.Label(new Rect(cx, cy + row, cw, row * 2f), controls, small);
                return;
            }
            string water = float.IsInfinity(b.WaterDepth) ? T("水深 —", "Water —") : T("水深 ", "Water ") + N(b.WaterDepth, "0") + " m";
            string under = float.IsInfinity(b.WaterDepth) ? "" : T("   龙骨下 ", "   under keel ") + N(Mathf.Max(0f, b.WaterDepth - b.Depth), "0") + " m";
            // a damaged hull is rated shallower (0.0.26): the working depth shown is the effective one, the rating after it
            bool derated = b.EffectiveWorkingDepth < b.Spec.WorkingDepth - 1f;
            string working = N(b.EffectiveWorkingDepth, "0") + (derated ? "/" + N(b.Spec.WorkingDepth, "0") : "");
            Label(new Rect(cx + 70f * k, cy, cw, row - 6f * k), water + under + T("   工作 ", "   working ") + working + T(" / 压坏 ", " / crush ") + N(b.Spec.CrushDepth, "0") + " m" +
                  T("   空化航速 ", "   cavitation at ") + N(b.CavitationKnotsNow, "0.0") + T(" 节", " kn"), small, derated ? Warn : Dim);
            cy += row - 6f * k;

            // ---- energy
            Label(new Rect(cx, cy, 70f * k, row), T("电池", "Battery"), text, Dim);
            if (b.Spec.Nuclear) Label(new Rect(cx + 70f * k, cy, 300f * k, row), T("反应堆", "Reactor"), text, On);
            else
            {
                Rect bat = new Rect(cx + 70f * k, cy + 8f * k, 150f * k, 14f * k);
                Fill(bat, new Color(1f, 1f, 1f, 0.1f));
                Color bc = b.Power.Battery < 0.15f ? Bad : b.Power.Battery < 0.35f ? Warn : On;
                Fill(new Rect(bat.x, bat.y, bat.width * Mathf.Clamp01(b.Power.Battery), bat.height), bc);
                Label(new Rect(cx + 228f * k, cy, 150f * k, row), N(b.Power.Battery * 100f, "0") + "%  " + N(b.Power.NetPercentPerMinute, "+0.0;-0.0;0.0") + T("%/分", "%/min"), text, bc);
                string plant = b.Power.DieselRunning ? T("柴油机充电", "Diesels charging") :
                               b.Spec.AipMinutes > 0f ? "AIP " + N(b.Power.AipMinutes, "0") + T(" 分", " min") + (b.Power.AipRunning ? T(" 运行", " on") : b.Power.AipAllowed ? T(" 待机", " ready") : T(" 关", " off")) :
                               T("电池供电", "On battery");
                Label(new Rect(cx, cy, cw, row), plant, right, b.Power.DieselRunning ? On : Ink);
            }
            cy += row;

            MastRow(b,cx,cy,row,k);
            cy += row;

            // ---- damage control (0.0.26): the three pressure-hull compartments, the HPA air bank, buoyancy and the pumps
            SubmarineFlooding fl = b.Flooding;
            if (fl != null)
            {
                DamageControl(fl, k, cx, cy, cw, row);
                cy += 2f * row + 2f * k;
            }

            // ---- countermeasures (0.0.27): SD-5 and NM-2 decoys from real stock, the ATT-16 hard-kill mode
            if (cmRow)
            {
                Countermeasures(b, k, cx, cy, cw, row);
                cy += row + 2f * k;
            }

            // ---- what needs attention
            string alert = "";
            Color ac = Warn;
            if (b.Foundering) { alert = T("失去浮力！", "Losing buoyancy!"); ac = Bad; }
            else if (b.Defense != null && b.Defense.ThreatCount > 0)
            {
                TorpedoDefenseController d = b.Defense;
                alert = T("鱼雷来袭！方位 ", "TORPEDO INCOMING! BRG ") + N(d.NearestThreatBearingDeg, "000") + "° · " +
                        TrackStoreCard.FormatDistance(d.NearestThreatDistanceM) +
                        (d.ThreatCount > 1 ? T(" (共", " (") + d.ThreatCount + T("枚)", ")") : "") +
                        T(" · 按 ", " · Press ") + KeyName(HelmAction.DeployDecoy) + T(" 释放诱饵", " for decoy");
                ac = d.ThreatInsideHardKillZone ? Bad : Warn;
            }
            else if (b.Depth > b.EffectiveWorkingDepth)
            {
                alert = (derated ? T("超过受损艇体工作深度，艇体应力 ", "Below damaged hull's working depth, hull stress ") :
                    T("超过工作深度，艇体应力 ", "Below working depth, hull stress ")) + N(b.HullStress * 100f, "0") + "%";
                ac = Bad;
            }
            else if (fl != null && fl.TotalFloodFraction >= 0.35f)
            {
                alert = T("严重进水 ", "Heavy flooding ") + N(fl.TotalFloodFraction * 100f, "0") + T("%，立即上浮或吹除！", "% - surface or blow now!");
                ac = Bad;
            }
            else if (b.EmergencyBlow && fl != null && !fl.BlowActive) { alert = T("高压气耗尽，吹除失效！", "HPA air exhausted - the blow has stopped!"); ac = Bad; }
            else if (b.EmergencyBlow)
                alert = T("紧急吹除", "Emergency blow") + (fl != null ? T(" 高压气 ", ", HPA ") + N(fl.BlowAirFraction * 100f, "0") + "%" : "") +
                        T("（再按 ", " (press ") + KeyName(HelmAction.EmergencyBlow) + T(" 解除）", " to end)");
            else if (fl != null && fl.HasActiveBreach)
            {
                alert = T("舱室漏水，进水 ", "Hull breached, flooded ") + N(fl.TotalFloodFraction * 100f, "0") + "%" +
                        (station.BlowHeld > 0.05f ? T("   按住以紧急吹除 ", "   hold for emergency blow ") + N(station.BlowHeld * 100f, "0") + "%" : "");
            }
            else if (station.BlowHeld > 0.05f) alert = T("按住以紧急吹除 ", "Hold for emergency blow ") + N(station.BlowHeld * 100f, "0") + "%";
            else if (!b.Spec.Nuclear && b.Power.Battery <= 0.001f && !b.Power.DieselRunning) { alert = T("电池耗尽", "Battery flat"); ac = Bad; }
            else if (b.Masts.AnyUp && Mathf.Abs(b.SpeedKnots) > b.Spec.MastMaxKnots) { alert = T("桅杆超速！", "Too fast for the masts!"); ac = Bad; }
            else if (b.CrashDive) alert = T("速潜", "Crash dive");
            else if (b.Masts.AnyExposed(b.Depth)) alert = T("桅杆露出水面", "Masts above the surface");
            string message = station.Notice.Length > 0 ? station.Notice : station.StoreStatus;
            if (!string.IsNullOrEmpty(message)) alert = alert.Length > 0 ? alert + "   ·   " + message : message;
            Label(new Rect(cx, cy, cw, row), alert, text, ac);
            cy += row - 2f * k;

            // ---- keys
            string help = KeyName(HelmAction.TelegraphUp) + "/" + KeyName(HelmAction.TelegraphDown) + T(" 车钟  ", " engine  ") +
                          KeyName(HelmAction.RudderPort) + "/" + KeyName(HelmAction.RudderStarboard) + T(" 舵  ", " rudder  ") +
                          KeyName(HelmAction.Shallower) + "/" + KeyName(HelmAction.Deeper) + T(" 深度档（Shift 微调）  ", " depth (Shift: fine)  ") +
                          KeyName(HelmAction.SilentRunning) + "/" + KeyName(HelmAction.AvoidCavitation) + T(" 静默/避免空化  ", " silent / no cavitation  ") +
                          KeyName(HelmAction.HouseMasts) + T(" 全部降桅  ", " house masts  ") + station.CrashKeyLabel + T(" 速潜  ", " crash dive  ") +
                          KeyName(HelmAction.EmergencyBlow) + T(" 长按吹除  ", " hold: blow  ") + (b.Spec.AipMinutes > 0f ? KeyName(HelmAction.Aip) + " AIP  " : "") +
                          KeyName(HelmAction.DamageControlPump) + T(" 排水  ", " pump  ") + KeyName(HelmAction.DamageControlFocus) + T(" 重点舱  ", " focus  ") +
                          (b.Defense != null ? KeyName(HelmAction.DeployDecoy) + T(" 诱饵  ", " decoy  ") : "") +
                          (b.Defense != null && AttFitted(b) ? KeyName(HelmAction.CountermeasureMode) + T(" 反鱼雷  ", " hard-kill  ") : "") +
                          KeyName(HelmAction.SwitchView) + T(" 潜望镜视角  ", " periscope view  ") + T("右键拖动环视  ", "right mouse: look  ") +
                          (b.Elytra != null ? KeyName(HelmAction.DeckCovers) + T(" 舱盖预览  ", " cover preview  ") : "") +
                          (stores != null ? KeyName(HelmAction.StoresPage) + T(" 库存  ", " stores  ") : "") +
                          KeyName(HelmAction.Leave) + T(" 离开", " leave");
            GUI.Label(new Rect(cx, cy, cw, 44f * k), help, small);
        }


        /// <summary>
        /// The damage-control strip (0.0.26, docs/SPEC.md 15.4), two rows under the masts. Row 1: the bow, midships and
        /// stern compartments, filled to their water level and coloured On (dry, intact) / Warn (leaking or wet) / Bad
        /// (lost, or 45 % full and more); * marks where the repair party works, [ ] a focus the captain has locked (a click
        /// locks / unlocks it). Row 2: the HPA air bank, the net buoyancy and the pump mode (a click cycles it).
        /// </summary>
        private void DamageControl(SubmarineFlooding fl, float k, float cx, float cy, float cw, float row)
        {
            Color dark = new Color(0.02f, 0.06f, 0.07f, 1f);
            Event e = Event.current;
            bool click = e != null && e.type == EventType.MouseDown && e.button == 0;

            // row 1: the compartments
            Label(new Rect(cx, cy, 70f * k, row), T("舱室", "Hull"), text, Dim);
            string[] names = zh ? new string[] { "艏", "中", "艉" } : new string[] { "BOW", "MID", "STERN" };
            float gap = 3f * k, ccw = (cw - 70f * k - 2f * gap) / 3f;
            for (int i = 0; i < 3 && i < fl.Compartments.Length; i++)
            {
                FloodCompartmentState c = fl.Compartments[i];
                Rect r = new Rect(cx + 70f * k + i * (ccw + gap), cy + 3f * k, ccw, row - 6f * k);
                bool leaking = c.Breach > 0.01f;
                bool wet = c.Water > 0.02f;
                Color cc = c.Destroyed || c.Water >= 0.45f ? Bad : leaking || wet ? Warn : On;
                Fill(r, new Color(1f, 1f, 1f, 0.07f));
                float level = Mathf.Clamp01(c.Water);
                if (wet) Fill(new Rect(r.x, r.y, r.width * level, r.height), new Color(cc.r, cc.g, cc.b, 0.8f));
                else Fill(new Rect(r.x, r.yMax - 3f * k, r.width, 3f * k), new Color(cc.r, cc.g, cc.b, 0.8f));
                string pct = N(c.Water * 100f, "0") + "%";
                string status = c.Destroyed ? T("毁", "X") + (wet ? " " + pct : "") :
                                wet ? T("水", "") + pct + (leaking ? T(" 漏", " LK") : "") :
                                leaking ? T("漏", "LK") : T("干", "OK");
                string name = fl.FocusCompartment == i ? "[" + names[i] + "]" : names[i];
                string cap = (fl.EffectiveFocusIndex == i ? "*" : "") + name + " " + status;
                Label(r, cap, centre, wet && level > 0.5f ? dark : leaking || c.Destroyed ? cc : Ink);
                if (click && r.Contains(e.mousePosition))
                {
                    fl.FocusCompartment = fl.FocusCompartment == i ? -1 : i;
                    e.Use();
                    click = false;
                }
            }
            cy += row + 2f * k;

            // row 2: HPA air bank, net buoyancy, pump mode
            Label(new Rect(cx, cy, 70f * k, row), T("损管", "DC"), text, Dim);
            float air = Mathf.Clamp01(fl.BlowAirFraction);
            Color hc = air > 0.35f ? On : air >= 0.12f ? Warn : Bad;
            Rect hpa = new Rect(cx + 70f * k, cy + 8f * k, 100f * k, 14f * k);
            Fill(hpa, new Color(1f, 1f, 1f, 0.1f));
            Fill(new Rect(hpa.x, hpa.y, hpa.width * air, hpa.height), hc);
            Label(new Rect(hpa.xMax + 6f * k, cy, 120f * k, row), T("高压气 ", "HPA ") + N(air * 100f, "0") + "%", text, hc);
            float net = fl.NetBuoyancyFraction;
            Color nc = net > 0.25f ? On : net >= 0f ? Warn : Bad;
            string buoy = net >= 0f ? T("浮力 ", "Buoy ") + N(net * 100f, "+0") + "%" : T("下沉 ", "Sink ") + N(net * 100f, "0") + "%";
            Label(new Rect(hpa.xMax + 132f * k, cy, 130f * k, row), buoy, text, nc);
            DamageControlPumpMode mode = fl.PumpMode;
            string pump = KeyName(HelmAction.DamageControlPump) + " " +
                (mode == DamageControlPumpMode.Boost ? T("全力 +14dB", "Boost +14dB") : mode == DamageControlPumpMode.Auto ? T("常规 +6dB", "Auto +6dB") : T("静默 0dB", "Silent 0dB"));
            Rect pr = new Rect(cx + cw - 150f * k, cy + 3f * k, 150f * k, row - 6f * k);
            Cell(pr, pump, mode != DamageControlPumpMode.Silent, mode == DamageControlPumpMode.Boost ? Warn : On);
            if (click && pr.Contains(e.mousePosition))
            {
                fl.CyclePumpMode();
                e.Use();
            }
        }

        /// <summary>The boat has an ATT-16 line in its stores (the Warden): the hard-kill cell and key are offered.</summary>
        private static bool AttFitted(SubmarinePlatform b)
        {
            return b.Stores != null && b.Stores.Find(StoreBay.Equipment, "ATT-16") != null;
        }

        /// <summary>
        /// The countermeasures row (0.0.27, docs/SPEC.md 16), under the damage-control strip: the SD-5 mobile decoy and the NM-2
        /// noise maker left in stock (a click deploys one), and on a boat that carries ATT-16 the interceptors left with the
        /// automatic hard-kill mode (a click toggles it); otherwise the countermeasures in the water, or that all is clear.
        /// </summary>
        private void Countermeasures(SubmarinePlatform b, float k, float cx, float cy, float cw, float row)
        {
            TorpedoDefenseController d = b.Defense;
            Event e = Event.current;
            bool click = e != null && e.type == EventType.MouseDown && e.button == 0;
            Label(new Rect(cx, cy, 70f * k, row), T("反制", "CM"), text, Dim);
            float gap = 3f * k, ccw = (cw - 70f * k - 2f * gap) / 3f;
            Rect r1 = new Rect(cx + 70f * k, cy + 3f * k, ccw, row - 6f * k);
            Rect r2 = new Rect(r1.xMax + gap, r1.y, ccw, r1.height);
            Rect r3 = new Rect(r2.xMax + gap, r1.y, ccw, r1.height);
            bool threat = d.ThreatCount > 0;
            int sd = d.Stock("SD-5"), nm = d.Stock("NM-2");
            Cell(r1, KeyName(HelmAction.DeployDecoy) + " SD-5:" + sd, threat && sd > 0, Warn);
            Cell(r2, "Shift+" + KeyName(HelmAction.DeployDecoy) + " NM-2:" + nm, threat && nm > 0, Warn);
            string zh, en;
            if (click && r1.Contains(e.mousePosition))
            {
                d.DeployModel("SD-5", out zh, out en);
                station.Say(zh, en, 3f);
                e.Use();
                click = false;
            }
            if (click && r2.Contains(e.mousePosition))
            {
                d.DeployModel("NM-2", out zh, out en);
                station.Say(zh, en, 3f);
                e.Use();
                click = false;
            }
            if (AttFitted(b))
            {
                bool auto = d.AutoHardKill;
                Cell(r3, KeyName(HelmAction.CountermeasureMode) + " ATT-16:" + d.Stock("ATT-16") + (auto ? T(" 自动", " AUTO") : T(" 手动", " MANUAL")), auto, On);
                if (click && r3.Contains(e.mousePosition))
                {
                    d.AutoHardKill = !d.AutoHardKill;
                    station.Say(d.AutoHardKill ? "ATT-16 自动反鱼雷拦截：开启 (2.5 km)" : "ATT-16 自动反鱼雷拦截：手动",
                        d.AutoHardKill ? "ATT-16 auto hard-kill: ON (2.5 km)" : "ATT-16 auto hard-kill: MANUAL", 3f);
                    e.Use();
                }
                return;
            }
            int active = d.ActiveDecoyCount + d.ActiveInterceptorCount;
            string status = active > 0 ? T("在役诱饵 ", "Active ") + active : threat ? T("来袭 ", "Inbound ") + d.ThreatCount : T("无威胁", "Clear");
            Cell(r3, status, active > 0 || threat, threat ? Bad : On);
        }

        /// <summary>
        /// The urgent torpedo banner (0.0.27): top centre, under the periscope readout, with a pulsing red border, so the bearing
        /// and the distance of the nearest torpedo inside 2.5 km are seen from any camera.
        /// </summary>
        /// <summary>
        /// Core 0.0.31: one line over the panel with the sonar's state, so the captain sees it with the mini sonar page
        /// closed: active / passive, the contacts of the boat's own picture, and the way to the sonar map (M).
        /// </summary>
        private void SonarSummary(float x, float panelTop, float w, float k)
        {
            if (Event.current.type != EventType.Repaint || DynamicMap.mapMaximized) return;
            Undertow.Acoustics.AcousticCarrier c = station.ChartCarrier;
            if (c == null) return;
            int contacts = Undertow.Display.TacticalMapSonarLayer.CountContacts(c.Own != null ? c.Own.Tracks : null);
            bool active = station.ActiveSonarOn;
            Rect r = new Rect(x, panelTop - 26f * k, w, 24f * k);
            Fill(r, Panel);
            Fill(new Rect(r.x, r.y, 3f * k, r.height), active ? Warn : On);
            // Core 0.0.31: the VLF broadcast reception while the communications mast is under
            SubmarinePlatform b = station.Boat;
            Undertow.Acoustics.VlfLinkState vlf = b ? b.VlfState : Undertow.Acoustics.VlfLinkState.None;
            float vlfWidth = vlf != Undertow.Acoustics.VlfLinkState.None ? 118f * k : 0f;
            Label(new Rect(r.x + 10f * k, r.y, r.width - 14f * k - vlfWidth, r.height), (zh ? "声呐 " : "Sonar ") +
                Undertow.Display.TacticalMapSonarLayer.HelmSonarSummary(active, contacts, zh), small, active ? Warn : Ink);
            if (vlf != Undertow.Acoustics.VlfLinkState.None)
                Label(new Rect(r.xMax - vlfWidth, r.y, vlfWidth - 6f * k, r.height), Undertow.Acoustics.ShoreFacilityLogic.VlfStatusText(vlf, zh), small,
                    Undertow.Acoustics.ShoreFacilityLogic.VlfReceivesDownlink(vlf) ? (vlf == Undertow.Acoustics.VlfLinkState.Online ? On : Warn) : Ink);
        }

        private void DrawTorpedoBanner(TorpedoDefenseController d, float k)
        {
            float w = 560f * k, h = 46f * k;
            Rect r = new Rect((Screen.width - w) * 0.5f, 70f * k, w, h);
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 8f);
            Fill(r, new Color(0.18f, 0.02f, 0.02f, 0.82f));
            Color edge = new Color(Bad.r, Bad.g, Bad.b, pulse);
            float t = 3f * k;
            Fill(new Rect(r.x, r.y, r.width, t), edge);
            Fill(new Rect(r.x, r.yMax - t, r.width, t), edge);
            Fill(new Rect(r.x, r.y, t, r.height), edge);
            Fill(new Rect(r.xMax - t, r.y, t, r.height), edge);
            string s = T("鱼雷来袭！方位 ", "TORPEDO INCOMING! BRG ") + N(d.NearestThreatBearingDeg, "000") + "° · " +
                       TrackStoreCard.FormatDistance(d.NearestThreatDistanceM) +
                       (d.NearestThreatClosingMps > 0.5f ? " · " + N(d.NearestThreatClosingMps / 0.514444f, "0") + T(" 节逼近", " kn closing") : "") +
                       (d.ThreatCount > 1 ? T(" (共", " (") + d.ThreatCount + T("枚)", ")") : "");
            GUIStyle c = new GUIStyle(text);
            c.alignment = TextAnchor.MiddleCenter;
            c.fontStyle = FontStyle.Bold;
            Label(r, s, c, new Color(1f, 0.86f, 0.80f, 1f));
        }

        private static string KeyName(HelmAction a)
        {
            KeyCode k = HelmSettings.KeyOf(a);
            string s = k.ToString();
            if (s.StartsWith("Alpha")) s = s.Substring(5);
            return s;
        }

        private void Toast(string s, float k)
        {
            float w = 520f * k, h = 40f * k;
            Rect r = new Rect((Screen.width - w) * 0.5f, Screen.height - 120f * k, w, h);
            Fill(r, Panel);
            GUIStyle c = new GUIStyle(text);
            c.alignment = TextAnchor.MiddleCenter;
            Label(r, s, c, Ink);
        }

        /// <summary>Graticule and bearing of the periscope view.</summary>
        private void Periscope(SubmarinePlatform b, float k)
        {
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            Color g = new Color(0.7f, 1f, 0.85f, 0.75f);
            float gap = 14f * k, len = 150f * k;
            Fill(new Rect(cx - len, cy - 1f, len - gap, 2f), g);
            Fill(new Rect(cx + gap, cy - 1f, len - gap, 2f), g);
            Fill(new Rect(cx - 1f, cy - len, 2f, len - gap), g);
            Fill(new Rect(cx - 1f, cy + gap, 2f, len - gap), g);
            for (int i = -4; i <= 4; i++)
            {
                if (i == 0) continue;
                float tick = (i % 2 == 0 ? 10f : 6f) * k;
                Fill(new Rect(cx + i * 30f * k - 1f, cy - tick, 2f, 2f * tick), g);
            }
            float bearing = station.Camera.ScopeBearing;
            float relative = Mathf.Repeat(bearing - b.HeadingDeg + 180f, 360f) - 180f;
            string s = T("方位 ", "Bearing ") + N(bearing, "000") + "°   " + T("舷角 ", "relative ") + N(relative, "+000;-000;000") + "°   ×" + N(40f / Mathf.Max(1f, station.Camera.ScopeFov), "0.0");
            float w = 460f * k, h = 34f * k;
            Rect r = new Rect(cx - w * 0.5f, 28f * k, w, h);
            Fill(r, Panel);
            GUIStyle c = new GUIStyle(text);
            c.alignment = TextAnchor.MiddleCenter;
            Label(r, s, c, Ink);
        }
    }
}
