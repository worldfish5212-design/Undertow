using System.Collections.Generic;
using HarmonyLib;

namespace Undertow.Platform
{
    /// <summary>
    /// Which ships are submarines, and the one stock rule that has to be switched off for them:
    /// Ship.CheckShipBuoyancy (every 2 s on the simulating peer) declares a ship sunk when its origin is lower than
    /// sea level - definition.spawnOffset.y, when it lists more than about 45 degrees, or when the bow points up more
    /// than 14.5 degrees. A submarine's own limits are kept by SubmarinePlatform (crush depth, capsizing).
    /// Other mods patch the same method (expansion82 has a prefix and a postfix), so this prefix only ever acts on
    /// registered submarines.
    /// </summary>
    public static class SubmarineRegistry
    {
        private static readonly Dictionary<Ship, SubmarinePlatform> platforms = new Dictionary<Ship, SubmarinePlatform>();

        public static int StockChecksSkipped { get; private set; }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Unit),"ReportKilled",new[]{typeof(KillCause)}),
                new HarmonyMethod(typeof(Stores.SubmarineAssists),"ReportKilled"),
                transpiler:new HarmonyMethod(typeof(Stores.SubmarineAssists),"RewardInstructions"));
            harmony.Patch(AccessTools.Method(typeof(Ship), "CheckShipBuoyancy"),
                new HarmonyMethod(typeof(SubmarineRegistry), "CheckShipBuoyancy_Prefix"));
        }

        public static void Register(Ship ship, SubmarinePlatform platform)
        {
            if (ship != null) platforms[ship] = platform;
        }

        public static void Unregister(Ship ship)
        {
            if (ship != null) platforms.Remove(ship);
        }

        public static bool IsSubmarine(Ship ship)
        {
            return ship != null && platforms.ContainsKey(ship);
        }

        public static SubmarinePlatform PlatformOf(Ship ship)
        {
            SubmarinePlatform p;
            return ship != null && platforms.TryGetValue(ship, out p) ? p : null;
        }

        public static ICollection<SubmarinePlatform> All
        {
            get { return platforms.Values; }
        }

        private static bool CheckShipBuoyancy_Prefix(Ship __instance)
        {
            if (!platforms.ContainsKey(__instance)) return true;
            StockChecksSkipped++;
            return false;
        }
    }
}
