using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Undertow.AI
{
    // Leave taxi, takeoff, emergency manoeuvres and the entire landing sequence
    // with the stock pilot. In combat, fly the mission leg at the physics rate.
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
                "Fly maritime search, localization and attack legs for uncrewed ASW aircraft.").Value;
            if (StateAircraft == null || StatePilot == null || StateDestination == null || HeloIdle == null || PlaneIdle == null)
                throw new MissingFieldException("stock pilot state fields");
            MethodInfo helo = AccessTools.Method(typeof(AIHeloCombatState), "NoTarget", Type.EmptyTypes);
            MethodInfo plane = AccessTools.Method(typeof(AIPilotCombatModes), "NoTarget", new[] { typeof(bool), typeof(bool) });
            if (helo == null || plane == null) throw new MissingMethodException("stock NoTarget modes");
            var fly = new HarmonyMethod(typeof(AswAiNavigation), "Fly");
            foreach(var type in new[]{typeof(AIHeloCombatState),typeof(AIPilotCombatModes)})
                harmony.Patch(AccessTools.Method(type,"FixedUpdateState"),prefix:fly);
            harmony.Patch(helo, null, new HarmonyMethod(typeof(AswAiNavigation), "HeloNoTarget_Postfix"));
            harmony.Patch(plane, null, new HarmonyMethod(typeof(AswAiNavigation), "PlaneNoTarget_Postfix"));
        }

        private static bool Fly(PilotBaseState __instance, Pilot __0, Missile ___reactingToMissiles)
        {
            var a = __0.aircraft;
            if (!Enabled || broken || !a || a.disabled || a.Player || a.NetworkplayerRef.Valid() ||
                !a.IsServer || !a.LocalSim || __0.currentState!=__instance || ___reactingToMissiles) return true;
            var ai=AswAircraftAI.Find(a);
            if(!ai || !ai.Active || !ai.HasLeg || !a.autopilot || a.IsLanded())return true;
            try
            {
                var dest=ai.Leg;
                if (a.autopilot is AutopilotPlane)
                {
                    float height=dest.y;
                    dest.y=0;
                    a.autopilot.AutoAim(dest,true,false,false,.8f,37f,true,height,Vector3.zero);
                    var input=a.GetInputs();
                    input.brake=0;
                    input.throttle=Mathf.Clamp(.39f+(78-a.speed)*.035f+Mathf.Clamp((height-ai.Height)*.004f,0,.42f),.1f,1);
                }
                else
                {
                    float height=dest.y;
                    dest.y=0;
                    if(ai.Hovering)a.autopilot.Hover(dest,height,a.transform.forward);
                    else a.autopilot.AutoAim(dest,height,Vector3.zero,Vector3.zero,true);
                    if (a.autopilot is AutopilotHelo && a.rb)
                    {
                        // Limit vertical speed during
                        // the approach and arrest the sink before the hover.
                        float error=height-Mathf.Min(a.radarAlt,a.GlobalPosition().y);
                        float vertical=Mathf.Clamp(.35f*error,ai.Hovering?-2.75f:-5,6);
                        float tilt=Mathf.Clamp01(1-a.transform.up.y);
                        a.GetInputs().throttle=Mathf.Clamp(.36f+tilt+.115f*(vertical-a.rb.linearVelocity.y),.07f,1);
                    }
                }
                return false;
            }
            catch(Exception ex)
            {
                broken=true;
                UndertowPlugin.Log.LogError("ASW flight control: "+ex);
                return true;
            }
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
                if (!ai || !ai.Active || !ai.HasLeg) return;
                if (!ai.NavigationHint(out datum)) datum=ai.Leg;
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
