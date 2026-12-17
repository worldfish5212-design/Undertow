using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Undertow.Acoustics
{
    /// <summary>
    /// The buoy rack is a load for a player to choose (design 12.1): the game's own choice of a load for an aircraft
    /// without a player does not see it. While the game chooses, the rack is out of the lists it chooses from, and it
    /// is back where it was as soon as the game has chosen. Nothing of how the game chooses is touched.
    /// </summary>
    public static class RackGuard
    {
        /// <summary>Tests switch it off to see what the game does when left to itself.</summary>
        public static bool Enabled = true;
        /// <summary>How often the rack was kept out of a choice.</summary>
        public static int Hidden;
        public static bool Installed { get; private set; }

        private sealed class Place
        {
            public List<WeaponMount> List;
            public int Index;
            public WeaponMount Mount;
        }

        internal static void Install()
        {
            try
            {
                MethodInfo choose = AccessTools.Method(typeof(WeaponManager), "SelectAIAircraftWeapons");
                if (choose == null)
                {
                    UndertowPlugin.Log.LogWarning("Undertow: the game's choice of an aircraft's load was not found: the buoy rack is not kept out of it");
                    return;
                }
                Harmony harmony = new Harmony(UndertowPlugin.Id + ".rack");
                harmony.Patch(choose, new HarmonyMethod(typeof(RackGuard), "Choose_Prefix"), null, null, new HarmonyMethod(typeof(RackGuard), "Choose_Finalizer"), null);
                Installed = true;
            }
            catch (Exception ex)
            {
                UndertowPlugin.Log.LogWarning("Undertow: the buoy rack is not kept out of the game's own choice of loads: " + ex.Message);
            }
        }

        private static void Choose_Prefix(WeaponManager __instance, out List<Place> __state)
        {
            __state = null;
            if (!Enabled || __instance == null) return;
            HardpointSet[] sets = __instance.hardpointSets;
            for (int i = 0; sets != null && i < sets.Length; i++)
            {
                List<WeaponMount> options = sets[i] != null ? sets[i].weaponOptions : null;
                for (int k = options != null ? options.Count - 1 : -1; k >= 0; k--)
                {
                    WeaponMount m = options[k];
                    // (an AI aircraft keeps its class's own buoys: it never buys an SB pack, Core 0.0.30)
                    if (m == null || (!AswCatalogue.IsKitMount(m.jsonKey) && !BuoyPacks.IsPack(m.jsonKey) &&
                        (m.jsonKey == null || !m.jsonKey.StartsWith("UT_Air_",StringComparison.Ordinal)))) continue;
                    if (__state == null) __state = new List<Place>();
                    __state.Add(new Place { List = options, Index = k, Mount = m });
                    options.RemoveAt(k);
                    Hidden++;
                }
            }
        }

        /// <summary>Whatever became of the choice: the lists are as they were (the last taken out goes back first).</summary>
        private static void Choose_Finalizer(List<Place> __state)
        {
            if (__state == null) return;
            for (int i = __state.Count - 1; i >= 0; i--)
            {
                Place p = __state[i];
                p.List.Insert(Math.Min(p.Index, p.List.Count), p.Mount);
            }
        }
    }
}
