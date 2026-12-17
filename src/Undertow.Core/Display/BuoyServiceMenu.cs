using System.Collections.Generic;
using HarmonyLib;
using Undertow.Acoustics;

namespace Undertow.Display
{
    internal static class BuoyServiceMenu
    {
        public static void Install()
        {
            var patcher = new Harmony(UndertowPlugin.Id + ".buoy-info");
            patcher.Patch(AccessTools.Method(typeof(LoadoutSelector), "ShowHardpoints"),
                postfix: new HarmonyMethod(typeof(BuoyServiceMenu), "BindSelection"));
        }

        // Native hover already calls ShowMountInfo. A click only refits and saves defaults.
        // Route clicks on the same rows through the native inspector too, including Empty.
        private static void BindSelection(LoadoutSelector __instance, Aircraft ___aircraft,
            List<WeaponSelector> ___weaponSelectors)
        {
            if (!___aircraft || !___aircraft.weaponManager) return;
            var sets = ___aircraft.weaponManager.hardpointSets;
            for (int i = 0; i < ___weaponSelectors.Count && i < sets.Length; i++)
            {
                var row = ___weaponSelectors[i];
                if (!row) continue;
                row.OnWeaponSelected -= __instance.ShowMountInfo;
                var options = sets[i].weaponOptions;
                if (options != null && options.Exists(m => m && BuoyPacks.IsPack(m.jsonKey)))
                    row.OnWeaponSelected += __instance.ShowMountInfo;
            }
        }
    }
}
