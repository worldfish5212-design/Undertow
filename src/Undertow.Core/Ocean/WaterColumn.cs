using UnityEngine;

namespace Undertow.Ocean
{
    /// <summary>Depth zones of design document 4.1.</summary>
    public enum WaterZone
    {
        Land,
        /// <summary>Less than 25 m of water: surface or periscope depth only.</summary>
        VeryShallow,
        /// <summary>25 to 80 m.</summary>
        Shallow,
        /// <summary>80 to 400 m.</summary>
        Shelf,
        /// <summary>More than 400 m.</summary>
        Deep
    }

    /// <summary>
    /// The sea the submarines live in: water depth and depth zones from the bathymetry grid of the loaded map
    /// (design document 4.1 / 18.3). Read-only for everything else; BathymetryBuilder fills it when a map loads.
    /// Layer depth and sea state join it with the acoustic model.
    /// </summary>
    public static class WaterColumn
    {
        public const float VeryShallowLimit = 25f;
        public const float ShallowLimit = 80f;
        public const float DeepLimit = 400f;

        /// <summary>Null until the grid of the loaded map is ready.</summary>
        public static BathymetryGrid Grid { get; internal set; }

        public static bool Ready
        {
            get { return Grid != null; }
        }

        /// <summary>Water depth at a global position, metres; 0 on land. Unknown (no grid yet) counts as deep water.</summary>
        public static float DepthAt(float globalX, float globalZ)
        {
            BathymetryGrid g = Grid;
            return g != null ? g.Sample(globalX, globalZ) : float.PositiveInfinity;
        }

        /// <summary>Water depth under a point of the current scene (Unity world space).</summary>
        public static float DepthAtLocal(Vector3 worldPosition)
        {
            GlobalPosition gp = GlobalPositionExtensions.ToGlobalPosition(worldPosition);
            return DepthAt(gp.x, gp.z);
        }

        /// <summary>The least water within one grid cell of a point of the current scene: what a keel there has to clear.</summary>
        public static float ShallowestAtLocal(Vector3 worldPosition)
        {
            BathymetryGrid g = Grid;
            if (g == null) return float.PositiveInfinity;
            GlobalPosition gp = GlobalPositionExtensions.ToGlobalPosition(worldPosition);
            return g.SampleShallowest(gp.x, gp.z);
        }

        public static WaterZone ZoneOf(float waterDepth)
        {
            if (waterDepth <= 0f) return WaterZone.Land;
            if (waterDepth < VeryShallowLimit) return WaterZone.VeryShallow;
            if (waterDepth < ShallowLimit) return WaterZone.Shallow;
            if (waterDepth < DeepLimit) return WaterZone.Shelf;
            return WaterZone.Deep;
        }

        /// <summary>
        /// Deepest keel depth a submarine may be ordered to in water of this depth. The design table gives the clearance
        /// per zone (15 m in shallow water, 30 m on the shelf); taken literally that lets a boat go deeper in 79 m of
        /// water (64 m) than in 81 m (51 m), so the clearance grows steadily between the two instead:
        /// 15 m up to 75 m of water, 20% of the depth from there, 30 m from 150 m on.
        /// Periscope depth stays allowed wherever it leaves 3 m under the keel (the table's "very shallow" rule; without
        /// it the 15 m clearance would forbid periscope depth in 25 to 33 m of water but allow it in 24 m).
        /// </summary>
        public static float MaxKeelDepth(float waterDepth, float periscopeDepth)
        {
            if (float.IsPositiveInfinity(waterDepth)) return float.PositiveInfinity;
            float byClearance = waterDepth - Mathf.Clamp(0.2f * waterDepth, 15f, 30f);
            float atPeriscope = Mathf.Min(periscopeDepth, waterDepth - 3f);
            return Mathf.Max(0f, Mathf.Max(byClearance, atPeriscope));
        }
    }
}
