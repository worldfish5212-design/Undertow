using System;
using BepInEx.Configuration;
using Undertow.Acoustics;
using Undertow.Helm;
using Undertow.Content;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>What a key of the anti-submarine station does. The keys are only live while one flies an aircraft that has the equipment.</summary>
    public enum AswAction
    {
        Page,
        Range,
        NextTrack,
        Dip,
        DipDepth,
        Active,
        DropBuoy,
        BuoyType,
        BuoyDepth,
        CutCable,
        CockpitPage,
        MarkDatum,
        Count
    }

    public enum PagePlace
    {
        RightMiddle,
        RightTop,
        RightBottom,
        LeftMiddle,
        LeftTop,
        LeftBottom
    }

    /// <summary>
    /// The anti-submarine station of the aircraft one flies (design 12.2, 12.3, 16.1, 16.2): the keys for buoys and
    /// dipping sonar, the tactical page on the screen and on the cockpit display, and what the head-up view adds: the
    /// hover the cable needs, the cable warning, the magnetic detector's alert.
    ///
    /// Like the helm station it works on the machine that simulates the aircraft's equipment (single player, or the
    /// host); other players' equipment needs the messages of the multiplayer stage.
    /// </summary>
    public class AswStation : MonoBehaviour
    {
        public static AswStation Instance { get; private set; }

        /// <summary>Tests: the kit the station works while the player flies nothing that has one.</summary>
        public AirKit Forced;
        public AirKit Kit { get; private set; }
        public bool PageOn;
        /// <summary>The cockpit's navigation display shows the tactical page instead (only cockpits of our own).</summary>
        public bool CockpitPageOn = true;
        /// <summary>How often the page has been drawn (tests).</summary>
        public int Draws { get; private set; }
        public int CockpitDraws { get; private set; }

        private static readonly ConfigEntry<KeyboardShortcut>[] keys = new ConfigEntry<KeyboardShortcut>[(int)AswAction.Count];
        private static ConfigEntry<bool> showAtStart;
        private static ConfigEntry<PagePlace> place;
        private static ConfigEntry<float> scale;

        private readonly bool[] injected = new bool[(int)AswAction.Count];
        private readonly Painter painter = new Painter(AswPage.W, AswPage.H), cockpitPainter = new Painter(AswPage.W, AswPage.H);
        private RenderTexture page;
        private Aircraft remoteAircraft;
        internal Aircraft RemoteAircraft { get { return remoteAircraft; } }
        internal byte RemoteBuoyType, RemoteBuoyDepth;
        internal int RemoteBuoysRemaining = -1;
        private bool RequestRemoteDrop(byte count)
        {
            var helm = HelmStation.Instance;
            return remoteAircraft && helm && helm.Network.RequestBuoyDrop(remoteAircraft, count, RemoteBuoyType, RemoteBuoyDepth);
        }
        private int datumRange=2;
        private bool bound, cutByKey;
        private float nextDraw;
        private string notice = "";
        private float noticeUntil;
        private string lastMessage = "";
        private double lastMessageAt;
        private GUIStyle text, small, big;
        private int builtFor;
        /// <summary>The pilot let go of the sonar chart's track with C: no other is picked for him until he picks one (J).</summary>
        private bool chartHeld;

        /// <summary>A track is locked on the ASW sonar chart of the aircraft one flies.</summary>
        public bool ChartTrackLocked
        {
            get { return Kit != null && Kit.Fire.Current != null; }
        }

        /// <summary>The stock Cancel key (C) let go of the chart's track (StockTargeting.DeselectPlan decides when).</summary>
        public void ClearChartTrack()
        {
            AirKit kit = Kit;
            if (kit == null) return;
            chartHeld = true;
            if (kit.Fire.Current == null) return;
            kit.Fire.Select(null);
            Say("声呐航迹已解锁", "Sonar track unlocked", 2f);
            // Core 0.0.32: the 3D HUD lets go of the sonar-held boat too
            SonarHudMarkers.SyncHudFromTrack(null);
        }

        /// <summary>
        /// Core 0.0.32: the pilot locked (or let go of) a sonar-held submarine on the 3D HUD (T / C): the chart follows
        /// quietly - no notice, and never back into <see cref="SonarHudMarkers"/>.
        /// </summary>
        internal void SyncTrackFromHud(Track track)
        {
            AirKit kit = Kit;
            if (kit == null) return;
            kit.Fire.Select(track);
            chartHeld = track == null;
        }

        /// <summary>
        /// Core 0.0.31: a sonar contact picked on the M-key map is locked for the weapon wheel's LT-324 / LT-324G / DCB-200
        /// (Space releases at it at once); null lets go and keeps the chart from picking another by itself.
        /// </summary>
        public void SelectChartTrack(Track track)
        {
            AirKit kit = Kit;
            if (kit == null) return;
            kit.Fire.Select(track);
            chartHeld = track == null;
            if (track != null) Say("声呐已锁定 " + track.Label, "Sonar track locked: " + track.Label, 2.5f);
            else Say("声呐航迹已解锁", "Sonar track unlocked", 2f);
            // Core 0.0.32: the M-map lock is the 3D HUD's lock too (its marker is made and selected when it may stand)
            SonarHudMarkers.SyncHudFromTrack(track);
        }

        // ---------------------------------------------------------------- the station's actions (keys and the M-map bar)

        public const int RotarySalvoCount = 3;
        public const float RotarySalvoIntervalSec = .25f;
        private static ConfigEntry<KeyboardShortcut> rotarySalvoKey;
        private int salvoRemaining, salvoDepth;
        private BuoyType salvoKind;
        internal bool RemoteActive, RemoteDip, RemoteDipPing;

        private static string DepthKey(Aircraft a)
        {
            return "Undertow.BuoyDepth." + a.definition.jsonKey;
        }

        private static int SavedDepth(Aircraft a)
        {
            return a && a.definition ? Mathf.Clamp(PlayerPrefs.GetInt(DepthKey(a), 0), 0, BuoyField.Presets(a.definition.jsonKey).Length - 1) : 0;
        }

        internal void CycleDepth()
        {
            if (Kit == null) { CycleRemoteDepth(); return; }
            Kit.NextDepth = (Kit.NextDepth + 1) % BuoyField.Presets(Kit.Spec.Key).Length;
            var a = Kit.Owner as Aircraft;
            if (a && a.definition) PlayerPrefs.SetInt(DepthKey(a), Kit.NextDepth);
            Say("浮标深度 " + Kit.NextBuoyDepth + " m", "Buoy depth " + Kit.NextBuoyDepth + " m", 2f);
        }

        internal bool ReleaseSelected(Aircraft plane, BuoyType kind)
        {
            if (!plane.IsServer)
            {
                if (remoteAircraft != plane) return false;
                RemoteBuoyType = (byte)kind;
                return RequestRemoteDrop(1);
            }
            var d = AcousticDriver.Instance;
            var kit = d ? d.PilotKit(plane) : null;
            if (kit == null || kit.Left(kind) <= 0 || (kit == Kit && salvoRemaining > 0)) return false;
            kit.NextType = kind;
            return kit.DropBuoy(d.World, d.Buoys) != null;
        }

        internal void RemoteCommand(byte action)
        {
            var helm = HelmStation.Instance;
            if (remoteAircraft && helm && helm.Network != null) helm.Network.RequestBuoyControl(remoteAircraft, action);
        }
        private float nextSalvo;

        public static bool CanRotarySalvo(string aircraftKey, int buoysLeft, bool landed, bool salvoActive)
        {
            return aircraftKey == "UT_Skua" && buoysLeft > 0 && !landed && !salvoActive;
        }

        public bool DropRotarySalvo()
        {
            Aircraft a = Kit != null ? Kit.Owner as Aircraft : remoteAircraft;
            var selected = a && a.weaponManager ? BuoyStation.Of(a.weaponManager.currentWeaponStation) : null;
            if (!selected || selected.GetAmmoLoaded() == 0)
            {
                Say("请先选择浮标", "Select a loaded sonobuoy first", 2f);
                return false;
            }
            if (Kit == null) { RemoteBuoyType = (byte)selected.Kind; return RequestRemoteDrop(3); }
            if (!a || a.disabled || a.definition == null ||
                !CanRotarySalvo(a.definition.jsonKey, Kit.BuoysLeft, a.IsLanded(), salvoRemaining > 0)) return false;
            salvoKind = selected.Kind;
            salvoDepth = Kit.NextDepth;
            salvoRemaining = Math.Min(RotarySalvoCount, Kit.Left(salvoKind));
            nextSalvo = Time.time;
            Say("旋转发射舱 3 发齐射", "Rotary launcher 3-buoy salvo", 3f);
            return true;
        }

        private void StepSalvo(AcousticDriver d)
        {
            if (salvoRemaining == 0) return;
            Aircraft a = Kit != null ? Kit.Owner as Aircraft : null;
            if (!a || a.disabled || a.IsLanded() || Kit.BuoysLeft <= 0 || !d || d.World == null || d.Buoys == null)
            { salvoRemaining = 0; return; }
            if (Time.time < nextSalvo) return;
            int restore = Kit.NextDepth;
            Kit.NextType = salvoKind;
            Kit.NextDepth = salvoDepth;
            try
            {
                if (Kit.Left(salvoKind) <= 0 || Kit.DropBuoy(d.World, d.Buoys) == null) { salvoRemaining = 0; return; }
            }
            finally { Kit.NextDepth = restore; }
            salvoRemaining--;
            nextSalvo = Time.time + RotarySalvoIntervalSec;
        }

        /// <summary>Drops a buoy of the kind and depth set.</summary>
        public void DropBuoyNow()
        {
            if (Kit == null) { RequestRemoteDrop(1); return; }
            AirKit kit = Kit;
            AcousticDriver d = AcousticDriver.Instance;
            if (kit == null || d == null || d.World == null || d.Buoys == null) return;
            kit.DropBuoy(d.World, d.Buoys);
        }

        /// <summary>The next buoy's kind: SB-P, SB-A, SB-T.</summary>
        internal void CycleRemoteDepth()
        {
            if(!remoteAircraft || !remoteAircraft.definition) return;
            var depths=BuoyField.Presets(remoteAircraft.definition.jsonKey);
            RemoteBuoyDepth = (byte)((RemoteBuoyDepth + 1) % depths.Length);
            if (remoteAircraft) PlayerPrefs.SetInt(DepthKey(remoteAircraft), RemoteBuoyDepth);
            Say("浮标深度 " + depths[RemoteBuoyDepth], "Buoy depth " + depths[RemoteBuoyDepth], 2f);
        }

        public void CycleBuoyType()
        {
            if(Kit!=null && BuoyPacks.Floor(Kit.Spec.Key) ||
                remoteAircraft && remoteAircraft.definition.jsonKey==VentralBuoyBay.AircraftKey) return;
            if (Kit == null && remoteAircraft)
            {
                RemoteBuoyType = (byte)((RemoteBuoyType + 1) % 3);
                Say("浮标类型 " + TypeName((BuoyType)RemoteBuoyType), "Buoy kind " + TypeName((BuoyType)RemoteBuoyType), 2f);
                return;
            }
            AirKit kit = Kit;
            if (kit == null) return;
            kit.NextType = (BuoyType)(((int)kit.NextType + 1) % 3);
            Say("浮标类型 " + TypeName(kit.NextType), "Buoy kind " + TypeName(kit.NextType), 2f);
        }

        /// <summary>Tells the aircraft's active buoys to ping, or to fall silent.</summary>
        public void ToggleBuoysActive()
        {
            AirKit kit = Kit;
            AcousticDriver d = AcousticDriver.Instance;
            if (kit == null || d == null || d.Buoys == null) return;
            kit.CommandBuoys(d.Buoys, !kit.BuoysPinging);
            Say(kit.BuoysPinging ? "主动浮标：开始发射" : "主动浮标：停止发射", kit.BuoysPinging ? "Active buoys: pinging" : "Active buoys: silent", 3f);
        }

        /// <summary>The dipping sonar's own active mode, while it is down.</summary>
        public void ToggleDipActive()
        {
            AirKit kit = Kit;
            DippingSonar dip = kit != null ? kit.Dip : null;
            if (dip == null) return;
            if (!dip.Down)
            {
                Say("先下放吊放声呐", "Lower the dipping sonar first", 2f);
                return;
            }
            dip.Active = !dip.Active;
            Say(dip.Active ? "吊放声呐：主动" : "吊放声呐：被动", dip.Active ? "Dipping sonar: active" : "Dipping sonar: passive", 3f);
        }

        /// <summary>Lowers the dipping sonar (hover, height, sea and water permitting) or raises it.</summary>
        public void ToggleDip()
        {
            AirKit kit = Kit;
            AcousticDriver d = AcousticDriver.Instance;
            if (kit == null || d == null || d.World == null) return;
            DippingSonar dip = kit.Dip;
            if (dip == null) Say("本机没有吊放声呐", "This aircraft has no dipping sonar", 3f);
            else if (dip.Down)
            {
                dip.Raise();
                Say("收回吊放声呐", "Raising the dipping sonar", 3f);
            }
            else if (kit.DipRig && ((Aircraft)kit.Owner).IsLanded())
                Say("离开甲板或地面后再吊放声呐", "Lift off before lowering the sonar", 4f);
            else
            {
                string why;
                int sea = d.SeaStateAt(kit.X, kit.Z);
                if (dip.Lower(kit.Height, kit.GroundKnots, sea, out why, kit.WaterDepth)) Say("下放吊放声呐至 " + dip.OrderedDepth.ToString("0") + " m", "Lowering the dipping sonar to " + dip.OrderedDepth.ToString("0") + " m", 3f);
                else if (why == "TOO HIGH") Say("太高：距水面不超过 30 m", "Too high: stay within 30 m of the water", 4f);
                else if (why == "TOO FAST")
                {
                    string maximum = dip.GroundLimitKmh.ToString("0.#") + " km/h";
                    Say("太快：地速不超过 " + maximum, "Too fast: ground speed at most " + maximum, 4f);
                }
                else if (why == "SEA STATE") Say("6 级海况禁止吊放", "No dipping in sea state 6", 4f);
                else if (why == "NO WATER") Say("下方水域太浅，无法吊放", "The water below is too shallow to dip", 4f);
                else Say("吊放声呐已丢失", "The dipping sonar is lost", 4f);
            }
        }

        internal static void Install(GameObject on)
        {
            Instance = on.AddComponent<AswStation>();
            on.AddComponent<AirStoreDisplay>();
        }

        private void Bind()
        {
            bound = true;
            try
            {
                BepInEx.PluginInfo info;
                if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(UndertowPlugin.Id, out info) || info.Instance == null) return;
                ConfigFile c = info.Instance.Config;
                const string S = "ASW station";
                // Core 0.0.31: a fresh key, so a 0.0.30 .cfg that cached ShowPageAtStart = true starts on the clean M-map UX too
                showAtStart = c.Bind(S, "ShowMiniSonarPageAtStart", false, "Show the small floating anti-submarine page as soon as you fly an aircraft that has the equipment (the M-key map is the sonar chart; O opens the page).");
                place = c.Bind(S, "PagePlace", PagePlace.RightMiddle, "Where on the screen the anti-submarine page stands.");
                scale = c.Bind(S, "PageScale", 1f, new ConfigDescription("Size of the anti-submarine page.", new AcceptableValueRange<float>(0.5f, 2f)));
                const string K = "ASW station keys";
                Key(c, K, AswAction.Page, KeyCode.O, "Anti-submarine page on the screen: on / off.");
                Key(c, K, AswAction.Range, KeyCode.Z, "Range of the plot: 2 / 5 / 10 / 25 km.");
                Key(c, K, AswAction.NextTrack, KeyCode.J, "Select the next track.");
                Key(c, K, AswAction.Dip, KeyCode.Alpha5, "Dipping sonar: lower / raise (up to 30 m above water, ground speed limit shown on the panel).");
                Key(c, K, AswAction.DipDepth, KeyCode.Alpha6, "Dipping sonar: next depth (25 / 75 / 150 / 300 m).");
                Key(c, K, AswAction.Active, KeyCode.Alpha7, "Active on / off: the dipping sonar while it is down, the active buoys otherwise.");
                rotarySalvoKey = c.Bind(K, "RotarySalvo", new KeyboardShortcut(KeyCode.Alpha8, KeyCode.LeftAlt), "Skua-7: fire a 3-buoy staggered salvo across all 3 belly rotary launcher drums.");
                Key(c, K, AswAction.DropBuoy, KeyCode.Alpha8, "Drop a buoy of the kind and depth set.");
                Key(c, K, AswAction.BuoyType, KeyCode.Alpha9, "Kind of the next buoy: passive (SB-P), active (SB-A), bathythermograph (SB-T).");
                Key(c, K, AswAction.BuoyDepth, KeyCode.Alpha0, "Next buoy depth (VL-49 30 / 80 / 180 m, others 30 / 60 / 120 / 250 m).");
                Key(c, K, AswAction.CutCable, KeyCode.End, "Cut the dipping sonar's cable: hold for one second. The sonar is lost for the sortie.");
                Key(c, K, AswAction.MarkDatum, KeyCode.Backslash, "Broadcast a suspected submarine datum at the map cursor, selected track or aircraft.");
                Key(c, K, AswAction.CockpitPage, KeyCode.P, "Cockpit navigation display: tactical page / compass.");
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: the settings of the anti-submarine station could not be read, the defaults are used: " + ex.Message);
            }
        }

        private static void Key(ConfigFile c, string section, AswAction action, KeyCode key, string description)
        {
            keys[(int)action] = c.Bind(section, action.ToString(), new KeyboardShortcut(key), description);
        }

        public static KeyCode KeyOf(AswAction action)
        {
            ConfigEntry<KeyboardShortcut> e = keys[(int)action];
            return e != null ? e.Value.MainKey : KeyCode.None;
        }

        private static string KeyName(AswAction a)
        {
            string s = KeyOf(a).ToString();
            if (s.StartsWith("Alpha")) s = s.Substring(5);
            return s;
        }

        /// <summary>Tests: one press of a key of the station.</summary>
        public void Inject(AswAction action)
        {
            injected[(int)action] = true;
        }

        private bool Down(AswAction a)
        {
            if (injected[(int)a])
            {
                injected[(int)a] = false;
                return true;
            }
            KeyCode k = KeyOf(a);
            return k != KeyCode.None && !HelmStation.Typing() && Input.GetKeyDown(k);
        }

        private static bool Held(AswAction a)
        {
            KeyCode k = KeyOf(a);
            return k != KeyCode.None && !HelmStation.Typing() && Input.GetKey(k);
        }

        private static bool Zh()
        {
            return HelmSettings.Chinese();
        }

        public void Say(string zh, string en, float seconds)
        {
            notice = Zh() ? zh : en;
            noticeUntil = Time.unscaledTime + seconds;
        }

        // ---------------------------------------------------------------- each frame

        private void Update()
        {
            if (!bound) Bind();
            try
            {
                AcousticDriver d = AcousticDriver.Instance;
                AirKit kit = null;
                Aircraft local;
                GameManager.GetLocalAircraft(out local);
                var remote=local && !local.IsServer && AcousticDriver.HasAswStation(local) ? local : null;
                if (remoteAircraft!=remote)
                {
                    remoteAircraft=remote;
                    RemoteBuoyType = 0;
                    RemoteBuoyDepth = (byte)SavedDepth(remote);
                    RemoteActive = RemoteDip = RemoteDipPing = false;
                    RemoteBuoysRemaining = -1;
                    if (remote) { PageOn=showAtStart!=null && showAtStart.Value; nextDraw=0; }
                }
                if(remote && remote.definition.jsonKey==VentralBuoyBay.AircraftKey)
                {
                    HardpointSet set;
                    int stamp;
                    RemoteBuoyType=(byte)(VentralBuoyBay.Resolve(remote,out set,out stamp)==BuoyPacks.FloorA?1:0);
                    var bay=VentralBuoyBay.Installed(remote);
                    if(bay) RemoteBuoysRemaining=bay.Remaining;
                    else if(RemoteBuoysRemaining<0) RemoteBuoysRemaining=20;
                }
                if (d != null && d.World != null)
                {
                    if (local) kit=d.PilotKit(local);
                    if (kit == null && Forced != null && d.Kits.Contains(Forced)) kit = Forced;
                }
                if (kit != Kit)
                {
                    salvoRemaining = 0;
                    Kit = kit;
                    cutByKey = false;
                    chartHeld = false;
                    if (kit != null)
                    {
                        kit.NextDepth = SavedDepth(local);
                        // Core 0.0.31: the floating page starts closed; the M-key map is the sonar chart (O still opens it)
                        PageOn = showAtStart != null && showAtStart.Value;
                        lastMessage = kit.Message;
                        lastMessageAt = kit.MessageAt;
                    }
                }
                if (Down(AswAction.MarkDatum)) MarkDatum();
                if (kit==null && (!remote || !d)) return;
                if (kit==null)
                {
                    if (rotarySalvoKey != null && !HelmStation.Typing() && rotarySalvoKey.Value.IsDown() && remote.definition.jsonKey == "UT_Skua") DropRotarySalvo();
                    else if (Down(AswAction.DropBuoy)) DropBuoyNow();
                    if (Down(AswAction.BuoyType)) CycleBuoyType();
                    if (Down(AswAction.BuoyDepth)) CycleRemoteDepth();
                    if (Down(AswAction.Page)) PageOn=!PageOn;
                    if (Down(AswAction.Range)) datumRange=(datumRange+1)%AswPage.Ranges.Length;
                    if (Down(AswAction.CockpitPage)) CockpitPageOn=!CockpitPageOn;
                }
                else Work(kit,d);
                StepSalvo(d);
                // a track stays selected; with none, the best that may be a submarine is taken
                if (kit!=null && kit.Fire.Current == null && !chartHeld)
                {
                    Track best = kit.Fire.Best();
                    kit.Fire.Select(best);
                }
                if (PageOn && Time.unscaledTime >= nextDraw)
                {
                    nextDraw = Time.unscaledTime + 0.1f;
                    if (page == null) page = Painter.Sheet("UT_Asw_Page", AswPage.W, AswPage.H);
                    RenderTexture before = RenderTexture.active;
                    try
                    {
                        if (kit!=null) AswPage.Draw(painter,page,kit,d,"");
                        else AswPage.DrawDatums(painter,page,remote,d.ClientDatums(remote.NetworkHQ),AswPage.Ranges[datumRange]);
                        Draws++;
                    }
                    finally
                    {
                        RenderTexture.active = before;
                    }
                }
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogError("Undertow: the anti-submarine station stopped for 10 s: " + ex);
                enabled = false;
                Invoke("Resume", 10f);
            }
        }

        private void MarkDatum()
        {
            Aircraft air;
            if (!GameManager.GetLocalAircraft(out air) || !air || air.disabled || !HelmStation.Instance) return;
            var point=air.GlobalPosition();
            var map=SceneSingleton<DynamicMap>.i;
            if (DynamicMap.mapMaximized)
            {
                if (!map || !map.TryGetCursorCoordinates(out point)) return;
            }
            else if (Kit!=null && Kit.Fire.Current!=null)
            {
                point.x=(float)Kit.Fire.Current.X;
                point.z=(float)Kit.Fire.Current.Z;
            }
            HelmStation.Instance.Network.SendDatum(air,point);
        }

        private void Resume()
        {
            enabled = true;
        }

        private void OnDestroy()
        {
            if (page != null)
            {
                page.Release();
                Destroy(page);
            }
        }

        private void Work(AirKit kit, AcousticDriver d)
        {
            if (Down(AswAction.Page)) PageOn = !PageOn;
            // (a stock aircraft that has its kit from a mount has no display of ours in its cockpit)
            if (Down(AswAction.CockpitPage) && kit.Spec.MountKey == null)
            {
                CockpitPageOn = !CockpitPageOn;
                Say(CockpitPageOn ? "座舱导航屏：战术页" : "座舱导航屏：罗盘", CockpitPageOn ? "Cockpit display: tactical page" : "Cockpit display: compass", 3f);
            }
            if (Down(AswAction.Range) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
                TacPlot.DepthZones=!TacPlot.DepthZones;
            else if (Down(AswAction.Range))
            {
                kit.PlotRange = (kit.PlotRange + 1) % AswPage.Ranges.Length;
                Say("量程 " + (AswPage.Ranges[kit.PlotRange] / 1000f).ToString("0") + " km", "Range " + (AswPage.Ranges[kit.PlotRange] / 1000f).ToString("0") + " km", 2f);
            }
            if (Down(AswAction.NextTrack))
            {
                chartHeld = false;
                Track t = kit.Fire.Next();
                if (t == null) Say("没有航迹", "No tracks", 2f);
                else Say("选定航迹 " + t.Label, "Track " + t.Label + " selected", 2f);
                if (t != null) SonarHudMarkers.SyncHudFromTrack(t);
            }
            DippingSonar dip = kit.Dip;
            if (Down(AswAction.Dip)) ToggleDip();
            if (Down(AswAction.DipDepth) && dip != null)
            {
                dip.NextDepth();
                Say("吊放深度 " + dip.OrderedDepth.ToString("0") + " m", "Dipping depth " + dip.OrderedDepth.ToString("0") + " m", 2f);
            }
            if (Down(AswAction.Active))
            {
                if (dip != null && dip.Down) ToggleDipActive();
                else ToggleBuoysActive();
            }
            if (rotarySalvoKey != null && !HelmStation.Typing() && rotarySalvoKey.Value.IsDown()) DropRotarySalvo();
            else if (Down(AswAction.DropBuoy)) DropBuoyNow();
            if (Down(AswAction.BuoyType)) CycleBuoyType();
            if (Down(AswAction.BuoyDepth)) CycleDepth();
            if (dip != null)
            {
                // the cut: a press starts its second, letting the key go before it is over stops it
                if (Input.GetKeyDown(KeyOf(AswAction.CutCable)) && !HelmStation.Typing() && dip.State != DipState.Stowed && dip.State != DipState.Lost)
                {
                    dip.Cut();
                    cutByKey = true;
                }
                else if (cutByKey && dip.Cutting > 0f && !Held(AswAction.CutCable))
                {
                    dip.Cutting = 0f;
                    cutByKey = false;
                }
                if (dip.Cutting <= 0f) cutByKey = false;
            }
            // what the equipment itself reports goes on the screen once
            if (kit.Message != lastMessage || kit.MessageAt != lastMessageAt)
            {
                lastMessage = kit.Message;
                lastMessageAt = kit.MessageAt;
                if (kit.Message.Length > 0)
                {
                    notice = Zh() ? Translate(kit.Message) : Sentence(kit.Message);
                    // buoys are bought with the loadout (Core 0.0.30): what is left, never a charge, follows a drop
                    if (kit.Message.StartsWith("BUOY ") && kit.Message.EndsWith(" AWAY"))
                        notice += "  · " + BuoyCountText(kit, Zh());
                    noticeUntil = Time.unscaledTime + 4f;
                }
            }
        }

        /// <summary>The pre-loaded buoys: "浮标 X/Y" / "Buoys X/Y" (paid with the loadout, Core 0.0.30).</summary>
        internal static string BuoyCountText(AirKit kit, bool zh)
        {
            return (zh ? "浮标 " : "Buoys ") + kit.BuoysLeft + "/" + kit.BuoyCapacity;
        }

        private static string BuoyMixText(AirKit kit, bool zh)
        {
            if (!kit.TypedStock) return zh ? "已随挂载预付" : "prepaid with the loadout";
            return "P " + kit.Left(BuoyType.Passive) + "  A " + kit.Left(BuoyType.Active) + "  T " + kit.Left(BuoyType.Bathy) +
                   (zh ? "  · 已随挂载预付" : "  · prepaid with the loadout");
        }

        private static string TypeName(BuoyType t)
        {
            bool zh = Zh();
            return t == BuoyType.Passive ? (zh ? "SB-P 被动" : "SB-P passive") : t == BuoyType.Active ? (zh ? "SB-A 主动" : "SB-A active") : (zh ? "SB-T 温深" : "SB-T bathythermograph");
        }

        private static string Sentence(string m)
        {
            return m.Length > 1 ? m.Substring(0, 1) + m.Substring(1).ToLowerInvariant() : m;
        }

        private static string Translate(string m)
        {
            if (m == "NO BUOYS LEFT") return "浮标已用完";
            if (m == "INSUFFICIENT FUNDS") return "个人资金不足，未扣款";
            if (m == "NO SB-P LEFT") return "SB-P 被动浮标已用完";
            if (m == "NO SB-A LEFT") return "SB-A 主动浮标已用完";
            if (m == "NO SB-T LEFT") return "SB-T 温深浮标已用完";
            if (m == "NO BUOYS LOADED") return "未选装浮标包：在挂载界面选择 SB 浮标包";
            if (m == "BUOY SERVICE UNAVAILABLE") return "本机席位无法领取该浮标";
            if (m == "TOO HIGH FOR BUOYS") return "高度超过 6000 m，不能投放浮标";
            if (m == "SONAR LOST") return "吊放声呐已丢失";
            if (m == "SONAR STOWED") return "吊放声呐已收回";
            if (m == "MAD MARK") return "磁探标记";
            if (m == "RADAR MAST") return "雷达发现桅杆";
            if (m == "NO LAYER") return "温深浮标实测：无跃层";
            if (m.StartsWith("SONAR AT ")) return "吊放声呐到位 " + m.Substring(9).ToLowerInvariant();
            if (m.StartsWith("LAYER ")) return "温深浮标实测跃层 " + m.Substring(6).ToLowerInvariant();
            if (m.StartsWith("BUOY ") && m.EndsWith(" AWAY")) return "浮标 " + m.Substring(5, m.Length - 10) + " 已投放";
            return m;
        }

        // ---------------------------------------------------------------- the cockpit display

        /// <summary>
        /// Draws the tactical page of this aircraft into one of its cockpit displays; false when it has no equipment
        /// (or the page is switched off) and the display keeps its own page.
        /// </summary>
        internal static bool CockpitPage(Aircraft aircraft, RenderTexture into)
        {
            AswStation s = Instance;
            AcousticDriver d = AcousticDriver.Instance;
            if (s == null || !s.CockpitPageOn || d == null || aircraft == null) return false;
            AirKit kit = d.KitOf(aircraft);
            if (kit!=null) AswPage.Draw(s.cockpitPainter,into,kit,d,null);
            else if (s.remoteAircraft==aircraft)
                AswPage.DrawDatums(s.cockpitPainter,into,aircraft,d.ClientDatums(aircraft.NetworkHQ),AswPage.Ranges[s.datumRange]);
            else return false;
            s.CockpitDraws++;
            return true;
        }

        // ---------------------------------------------------------------- on the screen

        private static readonly Color Panel = new Color(0.04f, 0.07f, 0.09f, 0.78f), Ink = new Color(0.86f, 0.95f, 0.96f, 1f), DimInk = new Color(0.6f, 0.72f, 0.75f, 1f),
                                      On = new Color(0.25f, 0.85f, 0.75f, 1f), Warn = new Color(1f, 0.78f, 0.25f, 1f), Bad = new Color(1f, 0.38f, 0.32f, 1f),
                                      Rule = new Color(0.55f, 0.75f, 0.8f, 0.5f);

        private void Styles(float k)
        {
            int size = Mathf.RoundToInt(17f * k);
            if (text != null && builtFor == size) return;
            builtFor = size;
            text = new GUIStyle(GUI.skin.label);
            text.fontSize = size;
            text.normal.textColor = Ink;
            text.alignment = TextAnchor.MiddleCenter;
            text.wordWrap = false;
            text.clipping = TextClipping.Overflow;
            small = new GUIStyle(text);
            small.fontSize = Mathf.RoundToInt(13f * k);
            small.alignment = TextAnchor.UpperLeft;
            small.wordWrap = true;
            small.clipping = TextClipping.Clip;
            big = new GUIStyle(text);
            big.fontSize = Mathf.RoundToInt(34f * k);
            big.fontStyle = FontStyle.Bold;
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
            Color old = style.normal.textColor;
            style.normal.textColor = c;
            GUI.Label(r, s, style);
            style.normal.textColor = old;
        }

        /// <summary>Where the page stands on the screen now (tests look there).</summary>
        public Rect PageRect()
        {
            float k = Screen.height / 1080f * Mathf.Clamp(scale != null ? scale.Value : 1f, 0.5f, 2f);
            float w = AswPage.W * k, h = AswPage.H * k, m = 22f * k;
            PagePlace p = place != null ? place.Value : PagePlace.RightMiddle;
            bool left = p == PagePlace.LeftMiddle || p == PagePlace.LeftTop || p == PagePlace.LeftBottom;
            bool top = p == PagePlace.RightTop || p == PagePlace.LeftTop, bottom = p == PagePlace.RightBottom || p == PagePlace.LeftBottom;
            float x = left ? m : Screen.width - w - m;
            float y = top ? m + 70f * k : bottom ? Screen.height - h - m - 64f * k : (Screen.height - h) * 0.5f - 20f * k;
            return new Rect(x, y, w, h);
        }

        private void OnGUI()
        {
            AirKit kit = Kit;
            if (kit==null)
            {
                if (remoteAircraft && Time.unscaledTime < noticeUntil) GUI.Label(new Rect(20f, Screen.height - 116f, 480f, 28f), notice);
                if (remoteAircraft && PageOn && page)
                {
                    var area=PageRect();
                    GUI.DrawTexture(area,page,ScaleMode.StretchToFill,false);
                    if (GUI.Button(new Rect(area.x,area.y-25,160,24),KeyName(AswAction.MarkDatum)+(Zh() ? " 标记疑似点" : " Mark datum"))) MarkDatum();
                }
                return;
            }
            try
            {
                AcousticDriver d = AcousticDriver.Instance;
                if (d == null || d.World == null) return;
                float k = Screen.height / 1080f * Mathf.Clamp(scale != null ? scale.Value : 1f, 0.5f, 2f);
                Styles(k);
                bool zh = Zh();
                Rect r = PageRect();
                if (PageOn && page != null)
                {
                    GUI.DrawTexture(r, page, ScaleMode.StretchToFill, false);
                    if (GUI.Button(new Rect(r.x,r.y-26*k,128*k,25*k),TacPlot.DepthCaption(zh)))
                        TacPlot.DepthZones=!TacPlot.DepthZones;
                    if (GUI.Button(new Rect(r.x+130*k,r.y-26*k,160*k,25*k),KeyName(AswAction.MarkDatum)+(zh ? " 标记疑似点" : " Mark datum")))
                        MarkDatum();
                    if (Event.current.type!=EventType.Repaint) return;
                    string help = KeyName(AswAction.Page) + (zh ? " 页面  " : " page  ") + KeyName(AswAction.Range) + (zh ? " 量程 / Shift 等深线  " : " range / Shift depths  ") +
                                  KeyName(AswAction.NextTrack) + (zh ? " 选航迹  " : " next track  ") +
                                  KeyName(AswAction.DropBuoy) + (zh ? " 投浮标  " : " drop buoy  ") + KeyName(AswAction.BuoyType) + (zh ? " 类型  " : " kind  ") +
                                  KeyName(AswAction.BuoyDepth) + (zh ? " 浮标深度  " : " buoy depth  ") + KeyName(AswAction.Active) + (zh ? " 主动  " : " active  ");
                    if (kit.Dip != null)
                        help += KeyName(AswAction.Dip) + (zh ? " 吊放/收回  " : " dip / raise  ") + KeyName(AswAction.DipDepth) + (zh ? " 吊放深度  " : " dip depth  ") +
                                KeyName(AswAction.CutCable) + (zh ? " 长按切缆  " : " hold: cut cable  ");
                    if (kit.Spec.MountKey == null) help += KeyName(AswAction.CockpitPage) + (zh ? " 座舱屏" : " cockpit display");
                    Rect hr = new Rect(r.x, r.yMax + 2f * k, r.width, 40f * k);
                    Fill(hr, Panel);
                    Label(new Rect(hr.x + 8f * k, hr.y + 3f * k, hr.width - 16f * k, hr.height - 4f * k), help, small, DimInk);
                    Rect fees = new Rect(hr.x, hr.yMax, hr.width, 24f * k);
                    Fill(fees, Panel);
                    Texture2D serviceIcon = ServiceArt.Buoy;
                    if (serviceIcon) GUI.DrawTexture(new Rect(fees.x + 6f * k, fees.y + k, 22f * k, 22f * k), serviceIcon, ScaleMode.ScaleToFit, true);
                    Label(new Rect(fees.x + 32f * k, fees.y + 3f * k, fees.width - 36f * k, 20f * k),
                        BuoyCountText(kit, zh) + "   " + BuoyMixText(kit, zh), small, kit.BuoysLeft > 0 ? Ink : Warn);
                }
                // Core 0.0.31: with the floating page closed, one line of state (no RenderTexture) and the way to the sonar map
                else if (!DynamicMap.mapMaximized && Event.current.type == EventType.Repaint) CompactStrip(kit, k, zh);
                Cues(kit, d, k, zh, r);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>The words of the compact strip: lock and range (or none), buoys, the dipping sonar, the M-map hint.</summary>
        internal static string CompactStatusText(string lockLabel, double distanceM, string buoyText, string dipText, bool zh)
        {
            string lockText = string.IsNullOrEmpty(lockLabel) ? (zh ? "无锁定" : "No lock")
                                                             : lockLabel + " " + Undertow.Stores.TrackStoreCard.FormatDistance(distanceM);
            return (zh ? "声呐 " : "Sonar ") + lockText + "  ·  " + buoyText + (string.IsNullOrEmpty(dipText) ? "" : "  ·  " + dipText) +
                   "  ·  " + (zh ? "按 M 打开声呐海图" : "Press M for sonar map");
        }

        private static string DipText(DippingSonar dip, bool zh)
        {
            if (dip == null) return "";
            string state;
            switch (dip.State)
            {
                case DipState.Lowering: state = zh ? "下放中" : "lowering"; break;
                case DipState.Wet: state = zh ? "到位" : "in place"; break;
                case DipState.Raising: state = zh ? "收回中" : "raising"; break;
                case DipState.Stowed: state = zh ? "收起" : "stowed"; break;
                default: state = zh ? "丢失" : "lost"; break;
            }
            return (zh ? "吊放 " : "Dip ") + state + (dip.Down && dip.Active ? (zh ? " 主动" : " active") : "");
        }

        /// <summary>The compact one-line ASW strip at the bottom right (drawn only on repaint, no pixels written).</summary>
        private void CompactStrip(AirKit kit, float k, bool zh)
        {
            Track t = kit.Fire.Current;
            double dist = 0.0;
            if (t != null)
            {
                double dx = t.X - kit.X, dz = t.Z - kit.Z;
                dist = Math.Sqrt(dx * dx + dz * dz);
            }
            string line = CompactStatusText(t != null ? t.Label : null, dist, BuoyCountText(kit, zh), DipText(kit.Dip, zh), zh);
            float h = 26f * k, w = Mathf.Min(Screen.width - 44f * k, small.CalcSize(new GUIContent(line)).x + 24f * k);
            Rect r = new Rect(Screen.width - w - 22f * k, Screen.height - h - 86f * k, w, h);
            Fill(r, Panel);
            Fill(new Rect(r.x, r.y, 3f * k, r.height), t != null ? On : Warn);
            Label(new Rect(r.x + 12f * k, r.y + 5f * k, r.width - 16f * k, r.height - 6f * k), line, small, t != null ? Ink : DimInk);
        }

        /// <summary>What the head-up view adds (16.2): the hover of a dip, the cable warning, the magnetic alert, what was last said.</summary>
        private void Cues(AirKit kit, AcousticDriver d, float k, bool zh, Rect pageRect)
        {
            float cx = Screen.width * 0.5f, y = 150f * k;
            double now = d.World.Now;
            if (kit.Mad != null && kit.Mad.LastMark >= 0.0 && now - kit.Mad.LastMark < 6.0)
            {
                Rect r = new Rect(cx - 150f * k, y, 300f * k, 62f * k);
                Fill(r, Panel);
                Fill(new Rect(r.x, r.y, r.width, 3f * k), Warn);
                Label(new Rect(r.x, r.y + 2f * k, r.width, 40f * k), "MAD", big, Warn);
                Label(new Rect(r.x, r.y + 38f * k, r.width, 22f * k), zh ? "磁探信号 · 已标记" : "Magnetic contact · marked", Centre(), Ink);
                y += 70f * k;
            }
            DippingSonar dip = kit.Dip;
            if (dip != null && (dip.State == DipState.Lowering || dip.State == DipState.Wet || dip.State == DipState.Raising))
            {
                if (dip.Warning > 0f || dip.Cutting > 0f)
                {
                    bool blink = Mathf.Repeat(Time.unscaledTime, 0.5f) < 0.3f;
                    Rect r = new Rect(cx - 190f * k, y, 380f * k, 40f * k);
                    Fill(r, blink ? new Color(0.5f, 0.08f, 0.06f, 0.85f) : Panel);
                    string s = dip.Cutting > 0f ? (zh ? "切断缆绳 " : "Cutting the cable ") + dip.Cutting.ToString("0.0") + " s"
                                                : (zh ? "缆绳警告！回到悬停 " : "Cable warning! Back into the hover ") + dip.Warning.ToString("0.0") + " s";
                    Label(r, s, text, Bad);
                    y += 46f * k;
                }
                Hover(kit, dip, k, zh, pageRect);
            }
            if (Time.unscaledTime < noticeUntil && notice.Length > 0)
            {
                float w = 460f * k;
                Rect r = new Rect(cx - w * 0.5f, y, w, 36f * k);
                Fill(r, Panel);
                Label(r, notice, text, Ink);
            }
        }

        private GUIStyle centred;

        private GUIStyle Centre()
        {
            if (centred == null || centred.fontSize != small.fontSize)
            {
                centred = new GUIStyle(small);
                centred.alignment = TextAnchor.MiddleCenter;
            }
            return centred;
        }

        /// <summary>
        /// A cross showing ground speed relative to the sonar's cable limit, the height on a bar
        /// with its limits (30 m to lower, 40 m for the cable), and under it where the sonar is.
        /// </summary>
        private void Hover(AirKit kit, DippingSonar dip, float k, bool zh, Rect pageRect)
        {
            float size = 150f * k, x = pageRect.x > Screen.width * 0.5f ? pageRect.x - size - 46f * k : pageRect.xMax + 14f * k, y = pageRect.yMax - size - 34f * k;
            if (!PageOn)
            {
                x = Screen.width * 0.5f - size * 0.5f;
                y = Screen.height - size - 190f * k;
            }
            Rect box = new Rect(x - 8f * k, y - 8f * k, size + 46f * k, size + 62f * k);
            Fill(box, Panel);
            Vector2 c = new Vector2(x + size * 0.5f, y + size * 0.5f);
            float ring = size * 0.3f;
            Fill(new Rect(x, c.y - 0.5f, size, 1f), Rule);
            Fill(new Rect(c.x - 0.5f, y, 1f, size), Rule);
            // the ring, as dots
            for (int i = 0; i < 40; i++)
            {
                float a = i * Mathf.PI / 20f;
                Fill(new Rect(c.x + Mathf.Sin(a) * ring - 1f, c.y - Mathf.Cos(a) * ring - 1f, 2f, 2f), Rule);
            }
            float rel = (kit.TrackDeg - kit.HeadingDeg) * Mathf.Deg2Rad, far = Mathf.Min(1.6f, kit.GroundKnots / dip.GroundLimitKnots) * ring;
            Vector2 dot = c + new Vector2(Mathf.Sin(rel), -Mathf.Cos(rel)) * far;
            bool drifting = kit.GroundKnots > dip.GroundLimitKnots;
            Fill(new Rect(dot.x - 5f * k, dot.y - 5f * k, 10f * k, 10f * k), drifting ? Bad : On);
            // the height bar: 0 to 60 m
            Rect bar = new Rect(x + size + 12f * k, y, 12f * k, size);
            Fill(bar, new Color(1f, 1f, 1f, 0.1f));
            float per = size / 60f;
            Fill(new Rect(bar.x - 3f * k, bar.yMax - DippingSonar.EnterHeight * per - 1f, bar.width + 6f * k, 2f), Warn);
            Fill(new Rect(bar.x - 3f * k, bar.yMax - DippingSonar.WarnHeight * per - 1f, bar.width + 6f * k, 2f), Bad);
            float hh = Mathf.Clamp(kit.Height, 0f, 60f) * per;
            Fill(new Rect(bar.x, bar.yMax - hh, bar.width, hh), kit.Height > DippingSonar.WarnHeight ? Bad : kit.Height > DippingSonar.EnterHeight ? Warn : On);
            GUIStyle mid = Centre();
            string state = dip.State == DipState.Wet ? (zh ? "到位" : "in place") : dip.State == DipState.Lowering ? (zh ? "下放" : "lowering") : (zh ? "收回" : "raising");
            Label(new Rect(box.x, y + size + 4f * k, box.width, 20f * k),
                  (zh ? "高度 " : "Height ") + kit.Height.ToString("0") + " m   " + (zh ? "地速 " : "GS ") +
                  (kit.GroundKnots * AcousticModel.KnotsToMps * 3.6f).ToString("0") + " km/h", mid,
                  drifting || kit.Height > DippingSonar.WarnHeight ? Bad : Ink);
            Label(new Rect(box.x, y + size + 24f * k, box.width, 20f * k),
                  (zh ? "声呐 " : "Sonar ") + state + " " + dip.Depth.ToString("0") + "/" + dip.OrderedDepth.ToString("0") + " m" + (dip.Active ? (zh ? " 主动" : " active") : (zh ? " 被动" : " passive")), mid,
                  dip.State == DipState.Wet ? On : Ink);
        }
    }
}
