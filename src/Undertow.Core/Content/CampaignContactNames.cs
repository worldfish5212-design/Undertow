using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Undertow.Acoustics;
using Undertow.Helm;
using Undertow.Tracks;

namespace Undertow.Content
{
    public static partial class UndertowCampaignMissions
    {
        internal static bool ShouldMaskBossFor(string mission, string faction, string key)
        {
            return mission == AbyssalLance && faction != "Primeva" && key == "UT_K99B";
        }

        public static string UnknownLargeTargetName(bool zh)
        {
            return zh ? "未知大型目标" : "UNKNOWN LARGE";
        }

        // Offline formatters have no Unity scene. Resolve the viewer at read time, including after a side switch.
        private static bool contactNamesInstalled;
        internal static bool InAbyssalLance()
        {
            if (!contactNamesInstalled || GameManager.gameState == GameState.Editor || GameManager.IsPlayingFromEditor) return false;
            var mission = MissionManager.CurrentMission;
            return IsWar(mission) && mission.LoadKey.Value.Key == AbyssalLance;
        }

        private static bool LocalMask()
        {
            if (!InAbyssalLance()) return false;
            FactionHQ hq;
            var faction = GameManager.GetLocalHQ(out hq) && hq && hq.faction ? hq.faction.factionName : null;
            return ShouldMaskBossFor(AbyssalLance, faction, "UT_K99B");
        }

        private static bool Boss(UnitDefinition definition)
        {
            return definition && definition.jsonKey == "UT_K99B";
        }

        internal static bool ShouldMaskUnitForLocal(Unit unit)
        {
            return unit && Boss(unit.definition) && LocalMask();
        }

        private static bool BossLabel(string name)
        {
            return name == "K99B" || name == "UT_K99B" || name == LanceName ||
                (name != null && (name == "K-99B" || name.StartsWith("K-99B ", StringComparison.Ordinal)));
        }

        internal static string ContactLabel(string name)
        {
            return BossLabel(name) && LocalMask() ? UnknownLargeTargetName(HelmSettings.Chinese()) : name;
        }

        internal static string SourceLabel(object owner, string name)
        {
            return ShouldMaskUnitForLocal(owner as Unit) ? UnknownLargeTargetName(HelmSettings.Chinese()) : ContactLabel(name);
        }

        // Do not promote anonymous bearings to classified contacts. Linked tracks may lack local provenance.
        internal static string TrackAlias(Track track, bool? zh = null)
        {
            if (string.IsNullOrEmpty(track.IdentifiedName) || !LocalMask()) return null;
            if (BossLabel(track.IdentifiedName)) return UnknownLargeTargetName(zh ?? HelmSettings.Chinese());
            var driver = AcousticDriver.Instance;
            if (track.TruthSourceId > 0 && driver)
                foreach (var c in driver.Carriers)
                    if (c.Source != null && c.Source.Id == track.TruthSourceId && c.Unit && Boss(c.Unit.definition))
                        return UnknownLargeTargetName(zh ?? HelmSettings.Chinese());
            return null;
        }

        internal static string TrackName(Track track, bool? zh = null)
        {
            return TrackAlias(track, zh) ?? track.IdentifiedName;
        }

        private static string UnitName(Unit unit)
        {
            return ShouldMaskUnitForLocal(unit) ? UnknownLargeTargetName(HelmSettings.Chinese()) : unit.unitName;
        }

        private static string UnitCode(UnitDefinition definition)
        {
            return Boss(definition) && LocalMask() ? UnknownLargeTargetName(HelmSettings.Chinese()) : definition.code;
        }

        private static string DefinitionName(UnitDefinition definition)
        {
            return Boss(definition) && LocalMask() ? UnknownLargeTargetName(HelmSettings.Chinese()) : definition.unitName;
        }

        private static string PersistentName(PersistentUnit unit)
        {
            return Boss(unit.definition) && LocalMask() ? UnknownLargeTargetName(HelmSettings.Chinese()) : ContactLabel(unit.unitName);
        }

        // Replace only display loads. Keep the object on the stack so decisions use its key, not a global string rewrite.
        private static IEnumerable<CodeInstruction> ReadContactNames(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var ins in instructions)
            {
                var field = ins.operand as FieldInfo;
                if (ins.opcode == OpCodes.Ldfld && field != null)
                {
                    string method = null;
                    if (field.Name == "unitName")
                    {
                        if (field.DeclaringType == typeof(Unit)) method = "UnitName";
                        if (field.DeclaringType == typeof(UnitDefinition)) method = "DefinitionName";
                        if (field.DeclaringType == typeof(PersistentUnit)) method = "PersistentName";
                    }
                    if (field.Name == "code" && field.DeclaringType == typeof(UnitDefinition)) method = "UnitCode";
                    if (method != null)
                    {
                        ins.opcode = OpCodes.Call;
                        ins.operand = AccessTools.Method(typeof(UndertowCampaignMissions), method);
                    }
                }
                yield return ins;
            }
        }

        private static void InstallContactNames(Harmony harmony)
        {
            var patch = new HarmonyMethod(typeof(UndertowCampaignMissions), "ReadContactNames");
            foreach (var method in new[] {
                AccessTools.Method(typeof(UnitMapIcon), "GetInfoText"),
                AccessTools.Method(typeof(TargetMarker), "ExtraSetup"),
                AccessTools.Method(typeof(CombatHUD), "ShowTargetInfo"),
                AccessTools.Method(typeof(TargetScreenUI), "UpdateTargetInfo"),
                AccessTools.Method(typeof(TargetListSelector_UnitItem), "SetUnit"),
                AccessTools.Method(typeof(KillDisplay), "DisplayKill")
            }) harmony.Patch(method, transpiler: patch);
            // Mirage generates a signature suffix for each local RPC implementation.
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(MessageManager)))
                if (method.Name.StartsWith("UserCode_Rpc", StringComparison.Ordinal) &&
                    (method.Name.Contains("KillMessage_") || method.Name.Contains("RepairMessage_") ||
                     method.Name.Contains("PilotCaptureMessage_") || method.Name.Contains("BombFailMessage_")))
                    harmony.Patch(method, transpiler: patch);
            contactNamesInstalled = true;
        }
    }
}
