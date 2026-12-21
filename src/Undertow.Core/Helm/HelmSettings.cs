using BepInEx.Configuration;
using UnityEngine;

namespace Undertow.Helm
{
    /// <summary>What a key at the helm station does. The station has its own key table that is only live while it is manned.</summary>
    public enum HelmAction
    {
        TelegraphUp,
        TelegraphDown,
        RudderPort,
        RudderStarboard,
        Shallower,
        Deeper,
        Periscope,
        Esm,
        Comms,
        Snorkel,
        Radar,
        HouseMasts,
        CrashDive,
        EmergencyBlow,
        Aip,
        SilentRunning,
        AvoidCavitation,
        SwitchView,
        Leave,
        ActiveSonar,
        NextTrack,
        PlotRange,
        SonarPage,
        StoresPage,
        PreviousStore,
        NextStore,
        DeckCovers,
        LaunchStore,
        PayloadPage,
        TowArray,
        ClearTrack,
        DamageControlPump,
        DamageControlFocus,
        DeployDecoy,
        CountermeasureMode,
        Count
    }

    public enum HudLanguage
    {
        Auto,
        Chinese,
        English
    }

    /// <summary>
    /// Keys and options of the helm station (design 14.9). Defaults follow the design: W/S engine order, A/D rudder,
    /// R/F depth, P periscope, M masts, Space for the selected store, Backspace to leave.
    /// Everything can be changed in BepInEx/config/com.undertow.core.cfg.
    /// </summary>
    internal static class HelmSettings
    {
        internal static ConfigEntry<KeyboardShortcut> TakeHelm;
        internal static ConfigEntry<HudLanguage> Language;
        internal static ConfigEntry<float> HudScale;
        internal static ConfigEntry<float> FineDepthStep;
        private static readonly ConfigEntry<KeyboardShortcut>[] keys = new ConfigEntry<KeyboardShortcut>[(int)HelmAction.Count];

        internal static void Bind(ConfigFile c)
        {
            const string S = "Helm station";
            TakeHelm = c.Bind(S, "TakeHelm", new KeyboardShortcut(KeyCode.H),
                "Open or cancel your faction's submarine selection. Click a boat or use the arrows and Enter to take its helm.");
            Language = c.Bind(S, "Language", HudLanguage.Auto, "Language of the helm display. Auto: Chinese when the system language is Chinese, English otherwise.");
            HudScale = c.Bind(S, "DisplayScale", 1f, new ConfigDescription("Size of the helm display.", new AcceptableValueRange<float>(0.6f, 2f)));
            FineDepthStep = c.Bind(S, "FineDepthStep", 10f, "Metres per press when the depth keys are used together with Shift.");

            const string K = "Helm station keys";
            Key(c, K, HelmAction.DeckCovers, KeyCode.U, "Locally preview the open or closed foredeck covers on the Warden.");
            Key(c, K, HelmAction.TelegraphUp, KeyCode.W, "Engine order: one step faster.");
            Key(c, K, HelmAction.TelegraphDown, KeyCode.S, "Engine order: one step slower / astern.");
            Key(c, K, HelmAction.RudderPort, KeyCode.A, "Rudder to port while held.");
            Key(c, K, HelmAction.RudderStarboard, KeyCode.D, "Rudder to starboard while held.");
            Key(c, K, HelmAction.Shallower, KeyCode.R, "Depth: next shallower preset (with Shift: a fine step up).");
            Key(c, K, HelmAction.Deeper, KeyCode.F, "Depth: next deeper preset (with Shift: a fine step down).");
            Key(c, K, HelmAction.Periscope, KeyCode.P, "Raise / lower the periscope.");
            Key(c, K, HelmAction.Esm, KeyCode.Alpha2, "Raise / lower the ESM mast.");
            Key(c, K, HelmAction.Comms, KeyCode.Alpha3, "Raise / lower the communications mast.");
            Key(c, K, HelmAction.Snorkel, KeyCode.Alpha4, "Raise / lower the snorkel (charges the battery at periscope depth, 8 knots or slower).");
            Key(c, K, HelmAction.Radar, KeyCode.Alpha5, "Raise / lower the radar mast.");
            Key(c, K, HelmAction.HouseMasts, KeyCode.Alpha1, "House all masts. The game's map key stays available at the helm.");
            Key(c, K, HelmAction.CrashDive, KeyCode.C, "Crash dive on / off (use the boat's configured crash-dive rate on the way down).");
            Key(c, K, HelmAction.EmergencyBlow, KeyCode.B, "Emergency blow: hold for one second. Press again to cancel once on the surface.");
            Key(c, K, HelmAction.Aip, KeyCode.I, "AIP plant on / off.");
            Key(c, K, HelmAction.SilentRunning, KeyCode.Q, "Silent running on / off: no faster than the silent speed (6 knots), 3 dB quieter.");
            Key(c, K, HelmAction.AvoidCavitation, KeyCode.E, "Avoid cavitation on / off: no faster than the propeller stays quiet at the present depth.");
            Key(c, K, HelmAction.SwitchView, KeyCode.Tab, "Switch between the outside view and the periscope (when it is up).");
            Key(c, K, HelmAction.Leave, KeyCode.Backspace, "Leave the helm station.");
            Key(c, K, HelmAction.ActiveSonar, KeyCode.G, "Active sonar on / off. Everybody within reach hears it, and from further than it sees.");
            Key(c, K, HelmAction.NextTrack, KeyCode.J, "Select the next track of the boat's own picture.");
            Key(c, K, HelmAction.ClearTrack, KeyCode.C, "Clear the displayed sonar selection. If shared with CrashDive, Shift plus this key orders a crash dive while the sonar page is open.");
            Key(c, K, HelmAction.PlotRange, KeyCode.Z, "Range of the sonar plot: 5 / 10 / 25 / 50 km.");
            Key(c, K, HelmAction.SonarPage, KeyCode.O, "Sonar page on / off.");
            Key(c, K, HelmAction.StoresPage, KeyCode.K, "Open or close the boat's stores manifest.");
            Key(c, K, HelmAction.PreviousStore, KeyCode.UpArrow, "Select the previous item on the inventory page.");
            Key(c, K, HelmAction.NextStore, KeyCode.DownArrow, "Select the next item on the inventory page.");
            Key(c, K, HelmAction.LaunchStore, KeyCode.Space, "Submit the selected loaded store and player-selected track once.");
            Key(c, K, HelmAction.PayloadPage, KeyCode.Y, "Switch between the inventory and dedicated payload slots on compatible boats.");
            Key(c, K, HelmAction.TowArray, KeyCode.L, "Deploy or recover the installed towed array (whenever the helm is manned; the sonar page need not be open).");
            Key(c, K, HelmAction.DamageControlPump, KeyCode.X, "Cycle damage-control bilge pumps: Auto (+6 dB) / Boost (+14 dB) / Silent (0 dB).");
            Key(c, K, HelmAction.DamageControlFocus, KeyCode.T, "Cycle damage-control repair focus: Auto / Bow / Midships / Stern.");
            Key(c, K, HelmAction.DeployDecoy, KeyCode.N, "Deploy a soft-kill acoustic decoy (SD-5 mobile decoy; Shift+N for NM-2 noise maker).");
            Key(c, K, HelmAction.CountermeasureMode, KeyCode.Alpha6, "Toggle automatic ATT-16 hard-kill torpedo defense (Warden) or fire ATT-16 with Shift.");
        }

        private static void Key(ConfigFile c, string section, HelmAction action, KeyCode key, string description)
        {
            keys[(int)action] = c.Bind(section, action.ToString(), new KeyboardShortcut(key), description);
        }

        internal static KeyCode KeyOf(HelmAction action)
        {
            ConfigEntry<KeyboardShortcut> e = keys[(int)action];
            KeyCode key = e != null ? e.Value.MainKey : KeyCode.None;
            var helm = HelmStation.Instance;
            return helm ? helm.MapKeys.Effective(action, key) : key;
        }

        internal static bool Chinese()
        {
            HudLanguage l = Language != null ? Language.Value : HudLanguage.Auto;
            if (l == HudLanguage.Chinese) return true;
            if (l == HudLanguage.English) return false;
            return SystemChinese();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool SystemChinese()
        {
            SystemLanguage s = Application.systemLanguage;
            return s == SystemLanguage.Chinese || s == SystemLanguage.ChineseSimplified || s == SystemLanguage.ChineseTraditional;
        }
    }
}
