using System;
using System.Collections.Generic;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.AI
{
    /// <summary>
    /// Core 0.0.30: what an ASW ship's or aircraft's side sees of submarines with radar and lookouts. A submarine is only in
    /// its side's stock tracking database while it shows above the water (surfaced, or a mast at periscope depth: the stock
    /// sensors never see a submerged hull, see <see cref="StockTargeting"/>), and then the fix is exact. Reads only the
    /// side's <c>FactionHQ.trackingDatabase</c> entries that are observed right now and their <c>lastKnownPosition</c>:
    /// never where the submarine really is, nor its depth.
    /// </summary>
    internal static class AswRadarHelper
    {
        /// <summary>
        /// The nearest enemy submarine its side spots right now, from (<paramref name="hx"/>, <paramref name="hz"/>): its last
        /// known position, distance (m) and cooldown key (<see cref="TacticalAiLogic.RadarKey"/>). False when there is none.
        /// </summary>
        internal static bool NearestSpottedSubmarine(FactionHQ hq, double hx, double hz, out GlobalPosition pos, out float distM, out int radarKey)
        {
            pos = default(GlobalPosition);
            distM = float.PositiveInfinity;
            radarKey = 0;
            if (hq == null || hq.trackingDatabase == null) return false;
            bool found = false;
            double best = double.PositiveInfinity;
            foreach (TrackingInfo observed in hq.trackingDatabase.Values)
            {
                Unit enemy;
                if (observed == null || !observed.Observed() || !observed.TryGetUnit(out enemy) || !enemy || enemy.disabled || enemy.NetworkHQ == hq) continue;
                Ship enemyShip = enemy as Ship;
                SubmarinePlatform sub = enemyShip ? SubmarineRegistry.PlatformOf(enemyShip) : null;
                if (sub == null) continue;
                // the side's fix, never the hull's real place
                GlobalPosition fix = observed.lastKnownPosition;
                if (float.IsNaN(fix.x) || float.IsNaN(fix.z) || float.IsInfinity(fix.x) || float.IsInfinity(fix.z)) continue;
                double dx = fix.x - hx, dz = fix.z - hz, d2 = dx * dx + dz * dz;
                if (d2 >= best) continue;
                best = d2;
                pos = fix;
                radarKey = TacticalAiLogic.RadarKey(enemy.GetInstanceID());
                found = true;
            }
            if (found) distM = (float)Math.Sqrt(best);
            return found;
        }
    }

    /// <summary>
    /// Core 0.0.30: the weapons an ASW AI has in the water against one radar fix (no picture track to count them by), so it
    /// keeps to <see cref="TacticalAiLogic.MaxActiveWeaponsPerTarget"/> per submarine.
    /// </summary>
    internal sealed class RadarShotBook
    {
        private readonly Dictionary<int, List<TorpedoRun>> runs = new Dictionary<int, List<TorpedoRun>>();

        /// <summary>Weapons fired at this key that are still running.</summary>
        internal int Live(int key)
        {
            List<TorpedoRun> list;
            if (!runs.TryGetValue(key, out list)) return 0;
            for (int i = list.Count - 1; i >= 0; i--)
                if (!list[i] || list[i].Resolved) list.RemoveAt(i);
            if (list.Count == 0) runs.Remove(key);
            return list.Count;
        }

        internal void Add(int key, TorpedoRun run)
        {
            if (!run) return;
            List<TorpedoRun> list;
            if (!runs.TryGetValue(key, out list))
            {
                list = new List<TorpedoRun>();
                runs[key] = list;
            }
            list.Add(run);
        }
    }
}
