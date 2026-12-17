using System;

namespace Undertow.Stores
{
    internal static class FleetHome
    {
        // A move to a different friendly berth is only available when changing to a mission
        // which genuinely lacks the old facility. The caller has already checked the new base.
        internal static bool Allows(string original, string requested, string previousMission,
            string currentMission, Func<string, bool> facilityExists)
        {
            if (string.IsNullOrEmpty(original) || string.IsNullOrEmpty(requested)) return false;
            if (original == requested) return true;
            return !string.IsNullOrEmpty(previousMission) && !string.IsNullOrEmpty(currentMission) &&
                previousMission != currentMission && !facilityExists(original);
        }
    }
}
