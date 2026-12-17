using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Undertow.AI
{
    /// <summary>
    /// Core 0.0.30: a navigation hint for the stock pilot of an AI ASW aircraft. Only in the stock combat state's own
    /// "no target" mode (<c>AIHeloCombatState.NoTarget</c>, <c>AIPilotCombatModes.NoTarget</c>), i.e. when the stock AI has
    /// nothing of its own to fly to: then, if the aircraft's <see cref="AswAircraftAI"/> holds a live datum (acoustic, MAD
    /// or its side's radar fix), the stock destination becomes that datum and the "no target, go home" timer is held at
    /// zero. A helicopter in that mode already comes down to its minimum height and slows into a hover over its
    /// destination, which is the dipping / drop envelope. Fuel, missile evasion and every stock target still win: nothing
    /// else is touched. Never with anybody aboard, and any failure switches the hint off for the session.
    /// </summary>
    internal static class AswAiNavigation
    {
        /// <summary>Config switch [AI] AswNavigationHints.</summary>
        internal static bool Enabled = true;
        private static bool broken;

        private static readonly FieldInfo StateAircraft = AccessTools.Field(typeof(PilotBaseState), "aircraft");
        private static readonly FieldInfo StatePilot = AccessTools.Field(typeof(PilotBaseState), "pilot");
        private static readonly FieldInfo StateDestination = AccessTools.Field(typeof(PilotBaseState), "destination");
        private static readonly FieldInfo HeloIdle = AccessTools.Field(typeof(AIHeloCombatState), "timeWithoutTarget");
        private static readonly FieldInfo PlaneIdle = AccessTools.Field(typeof(AIPilotCombatModes), "timeWithoutTarget");

        internal static void Install(Harmony harmony, ConfigFile config)
        {
            Enabled = config.Bind("AI", "AswNavigationHints", true,
                "While the stock pilot of an AI ASW aircraft (Angler / SH-90 / Skua / Cormorant) has no target of its own, point it at the " +
                "submarine datum Undertow's ASW AI is working (helicopters then hover low over it to dip and drop). Never with a player aboard.").Value;
            if (StateAircraft == null || StatePilot == null || StateDestination == null || HeloIdle == null || PlaneIdle == null)
                throw new MissingFieldException("stock pilot state fields");
            MethodInfo helo = AccessTools.Method(typeof(AIHeloCombatState), "NoTarget", Type.EmptyTypes);
            MethodInfo plane = AccessTools.Method(typeof(AIPilotCombatModes), "NoTarget", new[] { typeof(bool), typeof(bool) });
            if (helo == null || plane == null) throw new MissingMethodException("stock NoTarget modes");
            harmony.Patch(helo, null, new HarmonyMethod(typeof(AswAiNavigation), "HeloNoTarget_Postfix"));
            harmony.Patch(plane, null, new HarmonyMethod(typeof(AswAiNavigation), "PlaneNoTarget_Postfix"));
        }

        private static void HeloNoTarget_Postfix(AIHeloCombatState __instance)
        {
            Hint(__instance, HeloIdle, false);
        }

        private static void PlaneNoTarget_Postfix(AIPilotCombatModes __instance)
        {
            Hint(__instance, PlaneIdle, true);
        }

        private static void Hint(PilotBaseState state, FieldInfo idleTimer, bool keepAltitude)
        {
            if (!Enabled || broken || state == null) return;
            try
            {
                Aircraft a = StateAircraft.GetValue(state) as Aircraft;
                // nobody aboard: a player's own aircraft is never steered (it would not run a stock AI state anyway)
                if (!a || a.disabled || a.Player || a.NetworkplayerRef.Valid()) return;
                AswAircraftAI ai = AswAircraftAI.Find(a);
                GlobalPosition datum;
                if (!ai || !ai.NavigationHint(out datum)) return;
                Pilot pilot = StatePilot.GetValue(state) as Pilot;
                // the stock mode may just have handed over to landing (fuel): leave that alone
                if (pilot == null || pilot.currentState != state) return;
                // a fixed-wing keeps its height and overflies the datum; a helicopter's height is its own desiredHeight
                datum.y = keepAltitude ? a.transform.position.ToGlobalPosition().y : 0f;
                StateDestination.SetValue(state, datum);
                idleTimer.SetValue(state, 0f);
            }
            catch (Exception e)
            {
                broken = true;
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow ASW navigation hint switched off: " + e.Message);
            }
        }
    }
}
