using System;
using Undertow.Ocean;

namespace Undertow.Acoustics
{
    /// <summary>
    /// The sea's sound in numbers: design document 4.1 to 4.4 and the two measures of 5.3. Nothing of the game in here,
    /// only arithmetic, so that the same functions serve the game, the tests and a simulator without graphics.
    /// Distances are metres, speeds knots, levels the design's "AS" decibels, angles degrees.
    /// </summary>
    public static class AcousticModel
    {
        public const float KnotsToMps = 0.514444f;
        /// <summary>The source level the sensors' ranges are given for (4.3).</summary>
        public const float ReferenceLevel = 120f;
        /// <summary>No intercept receiver hears a sonar from further away (4.4).</summary>
        public const float InterceptCap = 40000f;

        // ---------------------------------------------------------------- 4.1 the sea

        /// <summary>Passive ranges by depth zone. The design gives no number for water under 25 m: the shallow one is used.</summary>
        public static float ZonePassive(WaterZone zone)
        {
            switch (zone)
            {
                case WaterZone.Deep: return 1f;
                case WaterZone.Shelf: return 0.9f;
                case WaterZone.Shallow:
                case WaterZone.VeryShallow: return 0.75f;
                default: return 0f;
            }
        }

        public static float ZoneActive(WaterZone zone)
        {
            switch (zone)
            {
                case WaterZone.Deep: return 1f;
                case WaterZone.Shelf: return 0.8f;
                case WaterZone.Shallow:
                case WaterZone.VeryShallow: return 0.55f;
                default: return 0f;
            }
        }

        /// <summary>Passive ranges by sea state 0..6. Active ranges take the square root of it (4.4), which is the table's own column.</summary>
        public static float SeaStatePassive(int seaState)
        {
            if (seaState <= 1) return 1.2f;
            if (seaState <= 3) return 1f;
            if (seaState == 4) return 0.8f;
            if (seaState == 5) return 0.65f;
            return 0.5f;
        }

        /// <summary>
        /// Sensor and target on different sides of the layer. There is no layer in water of less than 80 m (4.1), and
        /// none where the water is not deeper than the layer itself; both ends of the path have to have one.
        /// </summary>
        public static bool CrossLayer(float layerDepth, float depthA, float waterA, float depthB, float waterB)
        {
            if (layerDepth <= 0f) return false;
            float least = Math.Min(waterA, waterB);
            if (least < WaterColumn.ShallowLimit || least <= layerDepth) return false;
            return (depthA < layerDepth) != (depthB < layerDepth);
        }

        /// <summary>Across the layer: low frequencies reach 0.32 of the distance (-10 dB), the torpedo band half of it.</summary>
        public static float LayerFactor(bool crossLayer, bool torpedoBand)
        {
            return !crossLayer ? 1f : torpedoBand ? 0.5f : 0.32f;
        }

        // ---------------------------------------------------------------- 4.2 the source

        /// <summary>AS at a speed, without the states: twice the speed is 6 dB more.</summary>
        public static float SourceLevel(float reference, float knots, float floorKnots, float referenceKnots)
        {
            return reference + 20f * (float)Math.Log10(Math.Max(Math.Abs(knots), floorKnots) / referenceKnots);
        }

        // ---------------------------------------------------------------- 4.3 / 4.4 the sensor

        /// <summary>Cable flow noise from aircraft ground speed in km/h.</summary>
        public static float DipFactor(float kmh)
        {
            float t = Math.Max(0f,Math.Min(1f,(Math.Abs(kmh)-30f)/50f));
            return Math.Abs(kmh) > 80f ? 0f : 1f-.75f*t*t;
        }

        public static float SelfNoise(float knots, float limitKnots)
        {
            if (limitKnots <= 0f) return 1f;
            float v = Math.Abs(knots) / limitKnots;
            return v > 1f ? 0f : 1f - 0.6f * v * v;
        }

        /// <summary>
        /// A bearing relative to the sensor's own bow (-180..180) lies in one of its blind sectors, given by their full
        /// widths: "stern 60" is 30 degrees either side of dead astern.
        /// </summary>
        public static bool Blind(float relativeBearing, float blindAhead, float blindAstern)
        {
            float off = Math.Abs(relativeBearing);
            return (blindAhead > 0f && off < blindAhead / 2f) || (blindAstern > 0f && off > 180f - blindAstern / 2f);
        }

        /// <summary>How well a hull returns a ping by the side it shows: beam 1, quarter 0.9, bow or stern 0.7.</summary>
        public static float Aspect(float offTheTargetsBow)
        {
            float a = Math.Abs(offTheTargetsBow) % 360f;
            if (a > 180f) a = 360f - a;
            if (a < 30f || a > 150f) return 0.7f;
            if (a < 60f || a > 120f) return 0.9f;
            return 1f;
        }

        public static float PassiveRange(float referenceKm, float level, float zone, float seaState, float layer, float self, float slow, float capKm)
        {
            double r = referenceKm * Math.Pow(10.0, (level - ReferenceLevel) / 20.0) * zone * seaState * layer * self * slow;
            return (float)Math.Min(capKm, r) * 1000f;
        }

        public static float ActiveRange(float referenceKm, float size, float aspect, float zoneActive, float seaStatePassive, float layer, float slow, float capKm)
        {
            double r = referenceKm * size * aspect * zoneActive * Math.Sqrt(seaStatePassive) * layer * slow;
            return (float)Math.Min(capKm, r) * 1000f;
        }

        /// <summary>How far a sonar's ping is heard by an intercept receiver: 2.5 times its own range, 40 km at most.</summary>
        public static float InterceptRange(float pingerActiveKm, float zonePassive, float layer)
        {
            return Math.Min(InterceptCap, 2.5f * pingerActiveKm * zonePassive * layer * 1000f);
        }

        /// <summary>
        /// The slow random factor of one sensor-target pair (4.4): 0.85 to 1.15, changing over about a minute, the same
        /// for the same seed and time. Its mean is 1.
        /// </summary>
        public static float SlowFactor(int seed, double time)
        {
            double t = time / 30.0;
            double whole = Math.Floor(t);
            float u = (float)(t - whole);
            u = u * u * (3f - 2f * u);
            int k = (int)whole;
            float a = Knot(seed, k), b = Knot(seed, k + 1);
            return 1f + 0.15f * (a + (b - a) * u);
        }

        private static float Knot(int seed, int k)
        {
            unchecked
            {
                uint h = (uint)seed * 374761393u + (uint)k * 668265263u + 0x9E3779B9u;
                h = (h ^ (h >> 15)) * 2246822519u;
                h = (h ^ (h >> 13)) * 3266489917u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / (float)0xFFFFFF * 2f - 1f;
            }
        }

        /// <summary>
        /// Passive evidence per second (4.4): inside the range it gathers with the square root of (1 - r/R) over 6,
        /// which is 6 s to a contact close by, 12 s at three quarters of the range, half a minute at the edge;
        /// outside it drains in 20 s.
        /// </summary>
        public static float EvidenceRate(float range, float detectionRange)
        {
            if (detectionRange <= 0f || range >= detectionRange) return -1f / 20f;
            float fraction=range/detectionRange;
            float seconds=fraction<.4f ? 2f+10f*fraction :
                fraction<.75f ? 6f+(fraction-.4f)*(6f/.35f) : 12f+12f*(fraction-.75f);
            return 1f/seconds;
        }

        /// <summary>The chance of an echo from one ping (4.4): 0.2 + 1.5 (1 - r/R), at most 0.95, none outside the range.</summary>
        public static float PingChance(float range, float detectionRange)
        {
            if (detectionRange <= 0f || range >= detectionRange) return 0f;
            return Math.Max(0f, Math.Min(0.95f, 0.2f + 1.5f * (1f - range / detectionRange)));
        }

        /// <summary>A bearing's error grows towards the edge of the range (5.1): sigma (1 + (r/R)^2).</summary>
        public static float BearingSigma(float sigma, float range, float detectionRange)
        {
            float q = detectionRange > 0f ? Math.Min(1.1f, range / detectionRange) : 1.1f;
            return sigma * (1f + q * q);
        }

        // ---------------------------------------------------------------- 5.3 what a track is worth

        /// <summary>Track quality 1..5 from the half length of the ellipse.</summary>
        public static int TrackQuality(float semiMajor)
        {
            if (semiMajor > 5000f) return 1;
            if (semiMajor > 2000f) return 2;
            if (semiMajor > 800f) return 3;
            if (semiMajor > 250f) return 4;
            return 5;
        }

        /// <summary>
        /// Attack quality: the share of the ellipse a weapon's search covers, (footprint / sqrt(a b))^2, at most 0.95.
        /// </summary>
        public static float AttackQuality(float footprint, float semiMajor, float semiMinor)
        {
            float ell = (float)Math.Sqrt(Math.Max(1f, semiMajor) * Math.Max(1f, semiMinor));
            float q = footprint / ell;
            return Math.Min(0.95f, q * q);
        }

        // ---------------------------------------------------------------- angles

        /// <summary>The compass bearing from one point to another, 0..360; x is east, z is north.</summary>
        public static float Bearing(double fromX, double fromZ, double toX, double toZ)
        {
            double b = Math.Atan2(toX - fromX, toZ - fromZ) * 180.0 / Math.PI;
            return (float)(b < 0.0 ? b + 360.0 : b);
        }

        /// <summary>b - a, brought into -180..180.</summary>
        public static float Delta(float a, float b)
        {
            float d = (b - a) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        public static float Wrap(float bearing)
        {
            float b = bearing % 360f;
            return b < 0f ? b + 360f : b;
        }
    }
}
