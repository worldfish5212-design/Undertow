using System.Collections.Generic;

namespace Undertow.Platform
{
    /// <summary>
    /// The numbers of one submarine class (design document section 10). Everything here is data: the classes share one
    /// platform implementation. PlatformConfiguration takes the host's depth-command rates from units.json.
    /// </summary>
    public class SubmarineSpec
    {
        /// <summary>jsonKey of the unit in the game's encyclopedia.</summary>
        public string Key;
        public string DisplayName;
        public string Code;
        public string Description;
        /// <summary>jsonKey of the stock ship whose prefab the unit is built from (until it has its own hull).</summary>
        public string DonorKey;
        /// <summary>
        /// Mesh pack with the class's own visible model (models<file> next to the plugin); empty: the donor hull is shown.
        /// </summary>
        public string ModelFile;
        /// <summary>How far the model is drawn above the keel of the donor's collision hull, m (see UnitFactory.AttachModel).</summary>
        public float ModelLift = 1.1f;
        /// <summary>Top speed of the unmodified donor hull when fully submerged, m/s (measured in game; Corvette1: 7.5).</summary>
        public float DonorSubmergedMps = 7.5f;

        public float MassKg;
        public float LengthM;
        public float BeamM;
        public float HeightM;
        public float PriceMillions, CommissionPriceMillions, DonationRequiredMillions;

        // ---- buoyancy and hydrodynamics of the hull
        /// <summary>(buoyancy fully submerged - weight) / weight with all ballast blown. 0.2 gives 0.2 g for an emergency blow.</summary>
        public float ReserveBuoyancy = 0.2f;
        /// <summary>How far the ballast can make the boat heavier than neutral, as a fraction of its weight.</summary>
        public float NegativeBuoyancy = 0.1f;
        /// <summary>ShipPart.directionalDrag.y of every hull part, 1/m: vertical drag acceleration = this * v^2.</summary>
        public float VerticalDrag = 0.03f;
        /// <summary>Centre of buoyancy above the effective centre of gravity when submerged, m (pendulum stability).</summary>
        public float MetacentricHeight = 3f;

        // ---- depth keeping (section 10.1)
        public float PeriscopeDepth = 18f;
        public float WorkingDepth = 300f;
        public float CrushDepth = 450f;
        public float DiveRate = 3f;
        public float CrashDiveRate = 5f;
        public float EmergencyBlowRate = 8f;
        /// <summary>Pitch the boat may take in a crash dive or emergency blow; half of it is used for ordinary depth changes.</summary>
        public float MaxPitchDeg = 20f;

        // ---- speed (knots)
        public float MaxSubmergedKnots = 20f;
        public float MaxSurfacedKnots = 12f;

        // ---- propulsion and energy (section 10.1)
        /// <summary>Nuclear boats have no battery to run down, and no snorkel.</summary>
        public bool Nuclear;
        /// <summary>Battery drain with the boat stopped, % per minute.</summary>
        public float BatteryIdleDrain = 0.4f;
        /// <summary>Battery drain per knot^3, % per minute: 0.00195 gives 190 / 70 / 26 / 6 minutes at 4 / 8 / 12 / 20 knots.</summary>
        public float BatterySpeedDrain = 0.00195f;
        /// <summary>What the diesels put into the battery on top of carrying the load, % per minute (a full charge in 12 min).</summary>
        public float DieselChargeRate = 8f;
        /// <summary>Fastest speed at which the snorkel can be used, knots.</summary>
        public float SnorkelMaxKnots = 8f;
        /// <summary>AIP fuel, minutes; 0 = no AIP plant.</summary>
        public float AipMinutes;
        /// <summary>The speed whose consumption the AIP plant covers, knots.</summary>
        public float AipKnots = 4f;

        // ---- masts (section 10.1)
        public float MastTravelSeconds = 5f;
        /// <summary>A raised mast is damaged above this speed, knots.</summary>
        public float MastMaxKnots = 10f;
        /// <summary>How much deeper than periscope depth a raised mast still reaches the surface, m.</summary>
        public float MastHeadMargin = 1.5f;

        // ---- noise (section 4.2): signature = SignatureRef + 20 log10(max(speed, floor) / 5 kn) + states, in dB
        /// <summary>Acoustic signature at 5 knots, dB (the design's AS_ref).</summary>
        public float SignatureRef = 102f;
        /// <summary>Going slower than this makes the boat no quieter, knots (3 on a battery; 6 to 7 with reactor pumps).</summary>
        public float NoiseFloorKnots = 3f;
        /// <summary>Speed above which the propeller cavitates at periscope depth, knots (+8 dB while it does).</summary>
        public float CavitationKnots = 7f;
        /// <summary>The cavitation speed rises by one knot for every so many metres of depth (15 conventional, 12 nuclear).</summary>
        public float CavitationMetresPerKnot = 15f;
        /// <summary>Fastest speed under the "silent running" order, knots (-3 dB while it is kept).</summary>
        public float SilentMaxKnots = 6f;
        /// <summary>What running the diesels through the snorkel adds, dB (Murmur 18, Scylla 20).</summary>
        public float SnorkelNoise = 18f;

        // ---- weapons fit (sections 10.1 to 10.3): data only so far, the weapons themselves come in a later phase
        /// <summary>533 mm torpedo tubes in the bow.</summary>
        public int TorpedoTubes = 6;
        /// <summary>650 mm tubes (Maelstrom: 2, for the wake-homing WH-650).</summary>
        public int HeavyTubes;
        /// <summary>Fastest speed at which the boat still counts as quiet (10.3: 14 knots Warden, 12 Maelstrom); 0 = not given.</summary>
        public float QuietTacticalKnots;
        /// <summary>
        /// Vertical launch cells built into the hull by the sail (Murmur 6, Scylla 8, the nuclear boats 12; forward of
        /// the sail on the Warden, aft of it on the others). A cell holds one missile or one rocket-assisted torpedo
        /// and is reloaded only at the submarine base.
        /// </summary>
        public int VlsCells;
    }

    public static class SubmarineSpecs
    {
        public const float KnotsToMps = 0.514444f;

        private static readonly List<SubmarineSpec> all = new List<SubmarineSpec>();
        private static readonly Dictionary<string, SubmarineSpec> byKey = new Dictionary<string, SubmarineSpec>();

        static SubmarineSpecs()
        {
            // BDF conventional boat with AIP (section 10.2): the Warden's faceted lines on a small hull, an open
            // propeller. Its own hull comes with the content pack; without the pack it is built on the Shard corvette's
            // hull (76 m).
            Add(new SubmarineSpec
            {
                Key = "UT_Murmur",
                DisplayName = "Murmur Class Submarine",
                Code = "SSK",
                Description = "Diesel-electric attack submarine with air-independent propulsion. Six torpedo tubes and six vertical launch cells; the quietest boat of its size.",
                DonorKey = "Corvette1",
                MassKg = 2400000f,
                LengthM = 72f,
                BeamM = 8.4f,
                HeightM = 13.8f,                            // keel to sail top
                PriceMillions = 650f, CommissionPriceMillions = 120f, DonationRequiredMillions = 50f,
                WorkingDepth = 300f,
                CrushDepth = 450f,
                MaxSubmergedKnots = 20f,
                MaxSurfacedKnots = 12f,
                ModelFile = "Murmur.utmesh",
                VlsCells = 6,                 // 2 x 3 aft of the sail (10.2)
                AipMinutes = 120f,            // 190 min on the battery at 4 knots, about 310 with AIP (10.2)
                DieselChargeRate = 100f / 15f // a full charge in 15 min (10.2)
            });

            // PALA conventional boat (section 10.2): built in numbers, no AIP, a battery 15% larger, louder, eight launch
            // cells (anti-ship missiles and rocket-assisted torpedoes; no ballistic missiles: it is not a nuclear boat).
            Add(new SubmarineSpec
            {
                Key = "UT_Scylla",
                DisplayName = "Scylla Class Submarine",
                Code = "SSK",
                Description = "Diesel-electric attack submarine built in numbers. Six torpedo tubes and eight vertical launch cells for anti-ship missiles and rocket-assisted torpedoes; louder than its rivals.",
                DonorKey = "Corvette1",
                MassKg = 3100000f,
                LengthM = 74f,
                BeamM = 9.8f,
                HeightM = 12.1f,                            // keel to sail top: the Maelstrom's wide flat hull in small
                PriceMillions = 500f, CommissionPriceMillions = 100f, DonationRequiredMillions = 50f,
                PeriscopeDepth = 17f,                       // its raised masts reach 18.5 m above the keel
                WorkingDepth = 300f,
                CrushDepth = 420f,
                MaxSubmergedKnots = 19f,
                MaxSurfacedKnots = 11f,
                ModelFile = "Scylla.utmesh",
                VlsCells = 8,                               // 2 x 4 aft of the sail (10.2)
                SignatureRef = 106f,
                SnorkelNoise = 20f,
                BatteryIdleDrain = 0.4f / 1.15f,            // the same plant on a battery 15% larger:
                BatterySpeedDrain = 0.00195f / 1.15f,       // about 220 min at 4 knots (10.2)
                DieselChargeRate = 100f / 12f               // a full charge in 12 min (10.2)
            });

            // BDF nuclear attack boat (section 10.3): the hunter. A faceted single hull with little reserve buoyancy,
            // a pump-jet, the best sonar; unlimited endurance at the price of a noise floor at 6 knots (4.2).
            Add(new SubmarineSpec
            {
                Key = "UT_Warden",
                DisplayName = "Warden Class Submarine",
                Code = "SSN",
                Description = "Nuclear-powered attack submarine. Faceted hull, pump-jet, the best sonar suite afloat; four torpedo tubes and twelve vertical launch cells for land-attack and anti-ship missiles. Hunts submarines and escorts the carrier.",
                DonorKey = "Corvette1",
                MassKg = 7800000f,
                LengthM = 112f,
                BeamM = 13f,
                HeightM = 17.6f,
                PriceMillions = 1800f, CommissionPriceMillions = 290f, DonationRequiredMillions = 120f,
                Nuclear = true,
                ReserveBuoyancy = 0.14f,                    // the waterline of its sheet: 9.2 m of its 11.6 m hull under water
                VerticalDrag = 0.0215f,                     // so that 0.14 g of reserve still gives the 8 m/s emergency ascent of 10.1
                PeriscopeDepth = 21.5f,
                WorkingDepth = 450f,
                CrushDepth = 650f,
                MaxSubmergedKnots = 32f,
                MaxSurfacedKnots = 15f,
                QuietTacticalKnots = 14f,
                SignatureRef = 110f,
                NoiseFloorKnots = 6f,
                CavitationKnots = 10f,
                CavitationMetresPerKnot = 12f,
                ModelFile = "Warden.utmesh",
                TorpedoTubes = 4,
                VlsCells = 12                               // 2 x 6 forward of the sail (10.3)
            });

            // PALA nuclear cruise-missile boat (section 10.3): the fleet killer. Wide double hull with a lot of reserve
            // buoyancy, two pump-jets; faster, deeper and louder than the Warden.
            Add(new SubmarineSpec
            {
                Key = "UT_Maelstrom",
                DisplayName = "Maelstrom Class Submarine",
                Code = "SSGN",
                Description = "Nuclear-powered cruise-missile submarine, the fleet killer. Wide double hull, twin pump-jets, fast and deep-diving; eight torpedo tubes, two of them 650 mm for wake-homing torpedoes, and twelve large vertical launch cells for heavy anti-ship missiles. Loud.",
                DonorKey = "Corvette1",
                MassKg = 11000000f,
                LengthM = 125f,
                BeamM = 14.8f,
                HeightM = 15.6f,
                PriceMillions = 2200f, CommissionPriceMillions = 330f, DonationRequiredMillions = 120f,
                Nuclear = true,
                ReserveBuoyancy = 0.28f,                    // the waterline of its sheet: 7.6 m of its 10.4 m hull under water
                // Vertical drag to match 0.28 g of reserve (a level boat then rises at 8 m/s). In game the emergency
                // ascent peaks at 9.1 m/s all the same: the boat pitches up 20 degrees and drives up along its own axis,
                // where the drag is small; a higher vertical drag (0.05 tried) does not change that.
                VerticalDrag = 0.043f,
                NegativeBuoyancy = 0.12f,                   // against that drag a crash dive still needs its 5 m/s
                PeriscopeDepth = 19.8f,
                WorkingDepth = 550f,
                CrushDepth = 800f,
                MaxSubmergedKnots = 35f,
                MaxSurfacedKnots = 15f,
                QuietTacticalKnots = 12f,
                SignatureRef = 114f,
                NoiseFloorKnots = 7f,
                CavitationKnots = 10f,
                CavitationMetresPerKnot = 12f,
                SilentMaxKnots = 7f,                        // slower than its noise floor makes it no quieter
                ModelFile = "Maelstrom.utmesh",
                TorpedoTubes = 6,
                HeavyTubes = 2,
                VlsCells = 12                               // 2 x 6 aft of the sail (10.3)
            });
        }

        internal static void RegisterBoss(SubmarineSpec spec) { Add(spec); }

        private static void Add(SubmarineSpec spec)
        {
            all.Add(spec);
            byKey[spec.Key] = spec;
        }

        public static IList<SubmarineSpec> All
        {
            get { return all; }
        }

        public static SubmarineSpec Find(string key)
        {
            SubmarineSpec spec;
            return key != null && byKey.TryGetValue(key, out spec) ? spec : null;
        }
    }
}
