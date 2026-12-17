using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Platform
{
    /// <summary>
    /// Water protects a submerged boat. In the stock game a missile warhead that goes off at the surface, or a missile
    /// that flies on under water, wrecks a hull 120 m down (seen three times on the Heartland map, 2026-12-01: the
    /// boat was lost at 115 to 128 m to "Missile.ExplosionForceOnPhysicsFrame -> BlastFrag -> FragTrace -> TakeDamage").
    /// With the whole hull deeper than a few metres only an underwater weapon should reach it.
    ///
    /// The rule sits where damage arrives at a hull part (UnitPart.TakeDamage, known from that call chain), and it is
    /// deliberately blunt: once the top of the hull is ImmuneBelow metres under the surface, piercing, blast and fire
    /// damage from anything that has not announced itself as an underwater weapon is dropped. Impact damage is left
    /// alone (running aground). This also covers stray shots and missiles already in flight when the boat dives.
    /// </summary>
    public static class DepthProtection
    {
        /// <summary>Depth of the hull's highest point below the surface from which stock weapons do nothing, m.</summary>
        public static float ImmuneBelow = 5f;
        /// <summary>
        /// False lets all damage pass through, including in tests of stock target selection.
        /// </summary>
        public static bool Enabled = true;
        /// <summary>How many hits the rule has dropped since the game started (for tests and the debug overlay).</summary>
        public static int Dropped;
        /// <summary>How many hits reached a submarine's hull parts undiminished.</summary>
        public static int Passed;

        private static int underwaterWeapons;

        internal static void Install(Harmony harmony)
        {
            MethodInfo target = AccessTools.Method(typeof(UnitPart), "TakeDamage");
            if (target == null) throw new MissingMethodException("UnitPart.TakeDamage");
            harmony.Patch(target, new HarmonyMethod(typeof(DepthProtection), "TakeDamage_Prefix") { priority = Priority.First });
            harmony.Patch(AccessTools.Method(typeof(Missile), "PenetrateObject"),
                prefix: new HarmonyMethod(typeof(DepthProtection), "EnterPenetration"),
                finalizer: new HarmonyMethod(typeof(DepthProtection), "ExitPenetration"));
        }

        // The stock contact ray can deliver pierce damage before Warhead.Detonate.
        [ThreadStatic] private static int nuclearContact;

        private static void EnterPenetration(Missile __instance, out bool __state)
        {
            __state = __instance.GetYield() > Content.UnderwaterNuclearCoupling.StockThresholdKg;
            if (__state) nuclearContact++;
        }

        private static void ExitPenetration(bool __state)
        {
            if (__state) nuclearContact--;
        }

        internal static bool Shielded(SubmarinePlatform platform)
        {
            if (!platform || !platform.HasDepth) return false;
            if (nuclearContact > 0 && underwaterWeapons == 0) return Content.SubmarineShock.Submerged(platform, false);
            return Enabled && underwaterWeapons == 0 && platform.HullTopDepth >= ImmuneBelow;
        }

        /// <summary>
        /// For Undertow's own underwater weapons (torpedoes, depth charges): damage applied inside the returned scope
        /// reaches a submerged hull. Use with try / finally.
        /// </summary>
        public static void BeginUnderwaterWeapon()
        {
            underwaterWeapons++;
        }

        public static void EndUnderwaterWeapon()
        {
            if (underwaterWeapons > 0) underwaterWeapons--;
        }

        private static bool TakeDamage_Prefix(UnitPart __instance, ref float pierceDamage, ref float blastDamage, ref float fireDamage, float impactDamage)
        {
            try
            {
                if (__instance == null) return true;
                Ship ship = __instance.parentUnit as Ship;
                if (ship == null) return true;
                SubmarinePlatform platform = SubmarineRegistry.PlatformOf(ship);
                if (platform == null || !platform.HasDepth) return true;
                if (!Shielded(platform))
                {
                    Passed++;
                    return true;
                }
                Dropped++;
                pierceDamage = 0f;
                blastDamage = 0f;
                fireDamage = 0f;
                return nuclearContact == 0 && impactDamage > 0f;
            }
            catch (Exception)
            {
                return true;
            }
        }
    }
}
