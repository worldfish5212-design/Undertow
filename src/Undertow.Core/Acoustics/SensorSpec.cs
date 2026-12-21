using System.Collections.Generic;
using Undertow.Platform;

namespace Undertow.Acoustics
{
    public enum SensorKind
    {
        HullSonar,
        TorpedoWarning,
        TowedArray,
        Vds,
        DippingSonar,
        PassiveBuoy,
        ActiveBuoy,
        BowArray,
        FlankArray,
        SubTowedArray,
        Intercept,
        /// <summary>Not sonars: they report to the same pictures (design 6.2, 6.5).</summary>
        Mad,
        Radar, Optical,
        /// <summary>Core 0.0.31: a fixed seabed hydrophone node of a coastal array terminal (SOSUS), all-round, passive, silent.</summary>
        SeabedArray
    }

    /// <summary>
    /// One row of the sensor table (design 4.3). Ranges are kilometres as in the table: passive against a source of
    /// AS 120, active against a target of size 1 seen on the beam, torpedo band against AS_HF 120; all in deep water,
    /// sea state 3, sensor and target on the same side of the layer. 0 = the sensor has no such channel.
    /// </summary>
    public class SensorSpec
    {
        public SensorKind Kind;
        public string Name;
        public string NameZh;
        public float PassiveKm;
        public float ActiveKm;
        public float HfKm;
        /// <summary>A second, all-round receiver for the torpedo band close in (the torpedo warning sonar's 1.5 km).</summary>
        public float NearWarningKm;
        public float CapKm;
        /// <summary>The cap of the active channel where the table gives it one of its own (the dipping sonar); 0 = CapKm.</summary>
        public float ActiveCapKm;
        /// <summary>One sigma of a bearing, degrees.</summary>
        public float SigmaDeg;
        /// <summary>Own speed above which the low-frequency channel is deaf, knots; 0 = no limit.</summary>
        public float SpeedLimitKnots;
        /// <summary>The same for the torpedo band (30 knots on ships: fast evasive steering only dulls the warning).</summary>
        public float SpeedLimitHfKnots;
        /// <summary>Full width of the blind sector ahead / astern, degrees.</summary>
        public float BlindAheadDeg, BlindAsternDeg;
        /// <summary>A line array cannot tell port from starboard until its carrier has turned.</summary>
        public bool Ambiguous;
        /// <summary>Seconds between pings (4.4).</summary>
        public float PingSeconds;
        /// <summary>Where the sensor hangs, metres under the surface; NaN = at its carrier's own depth plus DepthBelow.</summary>
        public float FixedDepth = float.NaN;
        public float DepthBelow;

        public float ActiveCap
        {
            get { return ActiveCapKm > 0f ? ActiveCapKm : CapKm; }
        }

        public bool Passive
        {
            get { return PassiveKm > 0f; }
        }

        public bool Active
        {
            get { return ActiveKm > 0f; }
        }

        public bool TorpedoBand
        {
            get { return HfKm > 0f || NearWarningKm > 0f; }
        }
    }

    /// <summary>The sensors of design 4.3 and who carries which.</summary>
    public static class SensorCatalogue
    {
        /// <summary>Hull-mounted medium-frequency sonar of the escorts (Fathom, the destroyer module pack; Dynamo-S: 9 / 12 km).</summary>
        public static SensorSpec HullSonar(float passiveKm, float activeKm)
        {
            return new SensorSpec
            {
                Kind = SensorKind.HullSonar, Name = "hull sonar", NameZh = "舰壳声呐",
                PassiveKm = passiveKm, ActiveKm = activeKm, HfKm = 5f, CapKm = 20f, SigmaDeg = 3f,
                SpeedLimitKnots = 22f, SpeedLimitHfKnots = 30f, BlindAsternDeg = 60f, PingSeconds = 8f, FixedDepth = 8f
            };
        }

        /// <summary>The basic kit of every warship from the Shard up (11.3): hears torpedoes only.</summary>
        public static SensorSpec TorpedoWarning()
        {
            return new SensorSpec
            {
                Kind = SensorKind.TorpedoWarning, Name = "torpedo warning sonar", NameZh = "鱼雷告警声呐",
                HfKm = 4f, NearWarningKm = 1.5f, CapKm = 10f, SigmaDeg = 5f,
                SpeedLimitHfKnots = 30f, BlindAsternDeg = 60f, FixedDepth = 8f
            };
        }

        /// <summary>Towed passive line array of the escorts: 20 km (Fathom), 18 (Dynamo-S), 16 (module pack).</summary>
        public static SensorSpec TowedArray(float passiveKm)
        {
            return new SensorSpec
            {
                Kind = SensorKind.TowedArray, Name = "towed array", NameZh = "拖曳线列阵",
                PassiveKm = passiveKm, HfKm = 4f, CapKm = 30f, SigmaDeg = 2f, Ambiguous = true,
                SpeedLimitKnots = 15f, SpeedLimitHfKnots = 15f, BlindAheadDeg = 40f, FixedDepth = 120f
            };
        }

        public static SensorSpec Vds()
        {
            return new SensorSpec
            {
                Kind = SensorKind.Vds, Name = "variable depth sonar", NameZh = "变深声呐",
                ActiveKm = 18f, CapKm = 25f, SigmaDeg = 1f, SpeedLimitKnots = 12f, PingSeconds = 12f, FixedDepth = 120f
            };
        }

        /// <summary>
        /// The helicopters' dipping sonar as strengthened on 2026-12-03: Angler 20 / 30 km.
        /// The table caps each channel at its own range.
        /// </summary>
        public static SensorSpec DippingSonar(float passiveKm, float activeKm)
        {
            return new SensorSpec
            {
                Kind = SensorKind.DippingSonar, Name = "dipping sonar", NameZh = "吊放声呐",
                PassiveKm = passiveKm, ActiveKm = activeKm, HfKm = 3f, CapKm = passiveKm, ActiveCapKm = activeKm, SigmaDeg = 2f,
                SpeedLimitKnots = 5f, SpeedLimitHfKnots = 5f, PingSeconds = 6f, FixedDepth = 25f
            };
        }

        public static SensorSpec PassiveBuoy()
        {
            return new SensorSpec
            {
                Kind = SensorKind.PassiveBuoy, Name = "passive buoy", NameZh = "被动浮标",
                PassiveKm = 3f, HfKm = 1.5f, CapKm = 8f, SigmaDeg = 6f, FixedDepth = 25f
            };
        }

        public static SensorSpec ActiveBuoy()
        {
            return new SensorSpec
            {
                Kind = SensorKind.ActiveBuoy, Name = "active buoy", NameZh = "主动浮标",
                ActiveKm = 3.5f, CapKm = 5f, SigmaDeg = 2f, PingSeconds = 10f, FixedDepth = 25f
            };
        }

        /// <summary>A submarine's bow array: the only one it can ping with.</summary>
        public static SensorSpec BowArray(float passiveKm, float activeKm, bool nuclear)
        {
            return new SensorSpec
            {
                Kind = SensorKind.BowArray, Name = "bow array", NameZh = "艇艏阵",
                PassiveKm = passiveKm, ActiveKm = activeKm, HfKm = 6f, CapKm = 25f, SigmaDeg = 2f,
                SpeedLimitKnots = nuclear ? 20f : 14f, SpeedLimitHfKnots = 30f, BlindAsternDeg = 60f, PingSeconds = 8f
            };
        }

        public static SensorSpec FlankArray(float passiveKm, bool nuclear)
        {
            return new SensorSpec
            {
                Kind = SensorKind.FlankArray, Name = "flank array", NameZh = "舷侧阵",
                PassiveKm = passiveKm, HfKm = 6f, CapKm = 25f, SigmaDeg = 3f,
                SpeedLimitKnots = nuclear ? 20f : 14f, SpeedLimitHfKnots = 30f, BlindAheadDeg = 30f, BlindAsternDeg = 30f
            };
        }

        /// <summary>The nuclear boats' towed array: the longest ears, below the boat, deaf above 15 knots and blind ahead.</summary>
        public static SensorSpec SubTowedArray(float passiveKm)
        {
            return new SensorSpec
            {
                Kind = SensorKind.SubTowedArray, Name = "towed array", NameZh = "拖曳阵",
                PassiveKm = passiveKm, HfKm = 4f, CapKm = 30f, SigmaDeg = 2f, Ambiguous = true,
                SpeedLimitKnots = 15f, SpeedLimitHfKnots = 15f, BlindAheadDeg = 40f, DepthBelow = 15f
            };
        }

        /// <summary>Hears other people's pings (4.4); its range is the pinger's, not its own.</summary>
        public static SensorSpec Intercept()
        {
            return new SensorSpec { Kind = SensorKind.Intercept, Name = "intercept receiver", NameZh = "截获接收机", CapKm = 40f, SigmaDeg = 5f };
        }

        /// <summary>
        /// Core 0.0.31: one seabed hydrophone node of a UT_ArrayTerminal (SOSUS): passive and all-round, no own noise
        /// (it never moves), resting near the bottom; 32 km at full health, its terminal's damage scales the passive reach.
        /// </summary>
        public static SensorSpec SeabedArray(float passiveKm)
        {
            return new SensorSpec
            {
                Kind = SensorKind.SeabedArray, Name = "seabed array", NameZh = "海底监听阵",
                PassiveKm = passiveKm, HfKm = 6f, CapKm = 45f, SigmaDeg = 2.5f, FixedDepth = 150f
            };
        }

        /// <summary>What a submarine class listens with (4.3): bow and flank arrays, the towed array on nuclear boats, an intercept receiver.</summary>
        public static List<SensorSpec> ForSubmarine(SubmarineSpec boat)
        {
            List<SensorSpec> fit = new List<SensorSpec>();
            if (boat == null) return fit;
            float bow, bowActive, flank, towed;
            switch (boat.Key)
            {
                case "UT_Murmur": bow = 12f; bowActive = 12f; flank = 10f; towed = 0f; break;
                case "UT_Scylla": bow = 11f; bowActive = 12f; flank = 9f; towed = 0f; break;
                case "UT_Warden": bow = 18f; bowActive = 15f; flank = 15f; towed = 26f; break;
                case "UT_Maelstrom": bow = 16f; bowActive = 15f; flank = 13f; towed = 22f; break;
                default:
                    // a class nobody has written a row for yet listens like its kind's lesser boat
                    bow = boat.Nuclear ? 16f : 11f;
                    bowActive = boat.Nuclear ? 15f : 12f;
                    flank = boat.Nuclear ? 13f : 9f;
                    towed = boat.Nuclear ? 22f : 0f;
                    break;
            }
            fit.Add(BowArray(bow, bowActive, boat.Nuclear));
            fit.Add(FlankArray(flank, boat.Nuclear));
            if (towed > 0f) fit.Add(SubTowedArray(towed));
            fit.Add(Intercept());
            return fit;
        }

        /// <summary>The basic kit (11.3): torpedo warning and intercept. It finds no submarine.</summary>
        public static List<SensorSpec> BasicKit()
        {
            List<SensorSpec> fit = new List<SensorSpec>();
            fit.Add(TorpedoWarning());
            fit.Add(Intercept());
            return fit;
        }

        /// <summary>
        /// The ASW escorts' suites (4.3, Core 0.0.29): the basic kit plus, on the Fathom, an 8 / 10 km hull sonar, a 20 km
        /// towed array and the 18 km VDS; on the Dynamo-S a 9 / 12 km hull sonar and an 18 km towed array. Any other key
        /// gets the basic kit alone.
        /// </summary>
        public static List<SensorSpec> ForSurfaceEscort(string unitKey)
        {
            List<SensorSpec> fit = BasicKit();
            if (unitKey == "UT_Fathom")
            {
                fit.Add(HullSonar(8f, 10f));
                fit.Add(TowedArray(20f));
                fit.Add(Vds());
            }
            else if (unitKey == "UT_DynamoS")
            {
                fit.Add(HullSonar(9f, 12f));
                fit.Add(TowedArray(18f));
            }
            return fit;
        }

        /// <summary>From how far, slant, a magnetic detector feels a submarine class, m (6.5; the Maelstrom's hull is low-magnetic).</summary>
        public static float MagneticRange(SubmarineSpec boat)
        {
            if (boat == null) return 0f;
            switch (boat.Key)
            {
                case "UT_Warden": return 600f;
                case "UT_Scylla": return 500f;
                case "UT_Murmur": return 450f;
                case "UT_Maelstrom": return 400f;
                default: return boat.Nuclear ? 550f : 450f;
            }
        }

        /// <summary>How well a submarine class returns a ping (4.3, anechoic tiles included).</summary>
        public static float TargetSize(SubmarineSpec boat)
        {
            if (boat == null) return 0.8f;
            switch (boat.Key)
            {
                case "UT_Murmur": return 0.65f;
                case "UT_Scylla": return 0.75f;
                case "UT_Warden": return 0.8f;
                case "UT_Maelstrom": return 0.9f;
                default: return boat.Nuclear ? 0.85f : 0.7f;
            }
        }
    }

    /// <summary>
    /// How loud a surface ship is (design 4.2): AS at 15 knots, by the class's name; ships nobody has listed go by
    /// their weight, as the design asks for other mods' ships. Its speed adds 20 log10(max(v, 6) / 15).
    /// </summary>
    public static class ShipNoise
    {
        public const float ReferenceKnots = 15f;
        public const float FloorKnots = 6f;

        private static readonly string[] names = { "Annex", "Hyperion", "Cursor", "Dynamo", "Argus", "Shard", "Surf" };
        private static readonly float[] levels = { 143f, 143f, 138f, 137f, 134f, 132f, 130f };

        /// <summary>AS at 15 knots for a ship of this name (as the encyclopedia shows it) and this weight in tonnes.</summary>
        public static float TargetSize(string className, float tonnes)
        {
            string name = (className ?? "").ToLowerInvariant();
            if (name.Contains("annex") || name.Contains("hyperion")) return 2.2f;
            if (name.Contains("cursor")) return 1.6f;
            if (name.Contains("dynamo")) return 1.4f;
            if (name.Contains("argus") || name.Contains("fathom")) return 1.25f;
            if (name.Contains("shard") || name.Contains("corvette")) return 1f;
            if (name.Contains("surf") && !name.Contains("surface")) return .8f;
            return tonnes >= 30000 ? 2.2f : tonnes >= 12000 ? 1.6f : tonnes >= 7000 ? 1.4f :
                tonnes >= 3000 ? 1.25f : tonnes >= 800 ? 1f : .8f;
        }

        public static float Reference(string className, float tonnes)
        {
            if (!string.IsNullOrEmpty(className))
                for (int i = 0; i < names.Length; i++)
                    if (className.IndexOf(names[i], System.StringComparison.OrdinalIgnoreCase) >= 0) return levels[i];
            if (tonnes >= 30000f) return 143f;
            if (tonnes >= 12000f) return 138f;
            if (tonnes >= 7000f) return 137f;
            if (tonnes >= 3000f) return 134f;
            if (tonnes >= 800f) return 132f;
            return 130f;
        }

        /// <summary>From the Shard up a warship carries the basic kit (11.3); boats smaller than that do not.</summary>
        public static bool CarriesBasicKit(string className, float tonnes)
        {
            if (!string.IsNullOrEmpty(className) && className.IndexOf("Surf", System.StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return Reference(className, tonnes) >= 132f;
        }

        public static float Level(float reference, float knots)
        {
            return AcousticModel.SourceLevel(reference, knots, FloorKnots, ReferenceKnots);
        }
    }
}
