using System;
using System.Collections.Generic;

namespace Undertow.Ocean
{
    /// <summary>An axis-aligned rectangle in the native mission's global X/Z metres.</summary>
    public sealed class WaterRegion
    {
        public const int InheritSea = -2;
        public double West { get; private set; }
        public double South { get; private set; }
        public double East { get; private set; }
        public double North { get; private set; }
        public int Sea { get; internal set; }
        public int Layer { get; internal set; }

        internal WaterRegion() { Sea = InheritSea; Layer = -1; }

        private static bool Finite(double n) { return !double.IsInfinity(n) && !double.IsNaN(n); }

        internal bool SetBounds(double x1, double z1, double x2, double z2)
        {
            if (!Finite(x1) || !Finite(z1) || !Finite(x2) || !Finite(z2) || x1 == x2 || z1 == z2) return false;
            West = Math.Min(x1, x2); East = Math.Max(x1, x2);
            South = Math.Min(z1, z2); North = Math.Max(z1, z2);
            return true;
        }

        internal static int Locate(IList<WaterRegion> regions, double x, double z)
        {
            for (int i = regions.Count - 1; i >= 0; i--)
            {
                var r = regions[i];
                if (x >= r.West && x <= r.East && z >= r.South && z <= r.North) return i;
            }
            return -1;
        }
    }
}
