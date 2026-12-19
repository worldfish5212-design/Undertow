using System.Collections.Generic;

namespace Undertow.Stores
{
    public enum OrdnanceKind
    {
        /// <summary>A propeller-driven torpedo: leaves its tube slowly, then runs up to its cruise speed.</summary>
        Torpedo,
        /// <summary>A rocket torpedo in its own gas cavity.</summary>
        Supercavitating,
        /// <summary>Cold-launched, breaks the surface, lights its booster and skims the sea.</summary>
        CruiseMissile,
        /// <summary>A rocket that carries a light torpedo over a ballistic arc.</summary>
        RocketTorpedo,
        /// <summary>A tube-launched surface-to-air missile.</summary>
        AirDefence,
        /// <summary>Unguided: thrown, then sinks.</summary>
        DepthCharge,
        /// <summary>A strategic ballistic missile: cold-launched, boosted to a high apogee, its bus splits past it (docs/SPEC.md 9.4).</summary>
        Ballistic
    }

    /// <summary>
    /// How one model moves (docs/SPEC.md 6.3). Speeds in m/s, rates in degrees per second, times in seconds. The
    /// integrator that flies these numbers is <see cref="OrdnanceMotion"/>.
    /// </summary>
    public sealed class OrdnanceProfile
    {
        public OrdnanceKind Kind;
        internal bool Lightweight;
        /// <summary>Speed relative to the carrier as it leaves, and how long it runs straight before it may steer.</summary>
        public float ExitSpeed, ExitSeconds;
        /// <summary>Seconds from the end of the exit (or from ignition) to the cruise speed.</summary>
        public float AccelSeconds;
        public float CruiseSpeed;
        public float YawRate, PitchRate;
        /// <summary>Roll into a turn at the full turn rate, degrees.</summary>
        public float MaxBank;
        /// <summary>Missiles: speed of the unpowered rise through the water, and the pause between surface and ignition.</summary>
        public float AscentSpeed, IgniteDelay;
        /// <summary>Sea-skimming height, m.</summary>
        public float CruiseAltitude;
        /// <summary>Rocket torpedo: the top of its arc lies between these, m.</summary>
        public float ApexMin, ApexMax;
        /// <summary>Rocket torpedo: its payload's own run after the water entry.</summary>
        public float TerminalSpeed, TerminalYawRate;
        public float SinkSpeed;
        /// <summary>Radiated level under way under water, dB (AS); 0 = makes no sound of its own.</summary>
        public float SourceLevel;
        /// <summary>How far its own seeker reaches, m; 0 = none.</summary>
        public float SeekerRange;
        /// <summary>Steers for the point it was given at launch only.</summary>
        public bool Inertial;

        public bool IsMissile
        {
            get { return Kind == OrdnanceKind.CruiseMissile || Kind == OrdnanceKind.RocketTorpedo || Kind == OrdnanceKind.AirDefence || Kind == OrdnanceKind.Ballistic; }
        }

        public bool Swims
        {
            get { return Kind == OrdnanceKind.Torpedo || Kind == OrdnanceKind.Supercavitating; }
        }

        /// <summary>The turn it can make at cruise speed, m.</summary>
        public float TurnRadius
        {
            get { return YawRate > 0f ? CruiseSpeed / (YawRate * UnityEngine.Mathf.Deg2Rad) : float.PositiveInfinity; }
        }

        internal static OrdnanceProfile Heavy(float cruise)
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.Torpedo, ExitSpeed = 6f, ExitSeconds = 1f, AccelSeconds = 3.5f, CruiseSpeed = cruise,
                YawRate = 22f, PitchRate = 10f, MaxBank = 12f, SourceLevel = 126f, SeekerRange = 1200f };
        }

        internal static OrdnanceProfile Light(float seeker)
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.Torpedo, Lightweight = true, TerminalSpeed = 23f, ExitSpeed = 8f, ExitSeconds = .6f, AccelSeconds = 2.5f, CruiseSpeed = 23f,
                YawRate = 30f, PitchRate = 14f, MaxBank = 12f, SourceLevel = 126f, SeekerRange = seeker };
        }

        internal static OrdnanceProfile Cavity(bool guided)
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.Supercavitating, ExitSpeed = 8f, ExitSeconds = .8f, AccelSeconds = 2.2f, CruiseSpeed = 103f,
                YawRate = 14f, PitchRate = 8f, MaxBank = 8f, SourceLevel = 152f, SeekerRange = guided ? 800f : 0f, Inertial = !guided };
        }

        internal static OrdnanceProfile SeaSkimmer()
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.CruiseMissile, ExitSpeed = 8f, ExitSeconds = .8f, AscentSpeed = 18f, IgniteDelay = .30f,
                AccelSeconds = 3.5f, CruiseSpeed = 290f, YawRate = 55f, PitchRate = 55f, MaxBank = 18f, CruiseAltitude = 35f, SeekerRange = 4000f };
        }

        /// <summary>
        /// RDT-22 (docs/SPEC.md 9.2): a ballistic rocket that lofts a light torpedo 400-650 m high, separates past the
        /// top of its arc, lets the payload down under a drogue and leaves it to search with its own active sonar.
        /// </summary>
        internal static OrdnanceProfile RocketTorpedo()
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.RocketTorpedo, ExitSpeed = 9f, ExitSeconds = .85f, AscentSpeed = 19f, IgniteDelay = .22f,
                AccelSeconds = 3f, CruiseSpeed = 260f, YawRate = 55f, PitchRate = 55f, MaxBank = 15f, ApexMin = 400f, ApexMax = 650f,
                TerminalSpeed = 24f, TerminalYawRate = 30f, SourceLevel = 126f, SeekerRange = 1600f };
        }

        /// <summary>AShM-300T (docs/SPEC.md 9.2): the same multi-stage delivery on a low, winged 160-260 m loft.</summary>
        internal static OrdnanceProfile RocketTorpedoCruise()
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.RocketTorpedo, ExitSpeed = 9f, ExitSeconds = .85f, AscentSpeed = 19f, IgniteDelay = .22f,
                AccelSeconds = 3.0f, CruiseSpeed = 260f, YawRate = 55f, PitchRate = 55f, MaxBank = 15f, ApexMin = 160f, ApexMax = 260f,
                TerminalSpeed = 24f, TerminalYawRate = 30f, SourceLevel = 126f, SeekerRange = 1600f };
        }

        /// <summary>Poseidon (docs/SPEC.md 9.4): a very large, quiet, nuclear-powered torpedo; its speed is set by its run.</summary>
        internal static OrdnanceProfile StrategicTorpedo()
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.Torpedo, ExitSpeed = 10f, ExitSeconds = 1.4f, AccelSeconds = 9f,
                CruiseSpeed = StrategicTrajectory.PoseidonCruiseMps, YawRate = 9f, PitchRate = 6f, MaxBank = 6f, SourceLevel = 118f, SeekerRange = 2500f };
        }

        /// <summary>
        /// SLB-36 (docs/SPEC.md 9.4): cold-launched, boosted on two stages (950 then 1850 m/s) along a
        /// ~10 km (8.5-12 km) map-scale ballistic arc; its PBV glides at 1850 m/s while it lets its six bodies go.
        /// </summary>
        internal static OrdnanceProfile Ballistic()
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.Ballistic, ExitSpeed = 8f, ExitSeconds = .8f, AscentSpeed = 20f, IgniteDelay = .40f,
                AccelSeconds = StrategicTrajectory.Slb36Stage1BurnSeconds, CruiseSpeed = StrategicTrajectory.Slb36BusCruiseSpeedMps, YawRate = 18f, PitchRate = 22f, MaxBank = 0f };
        }

        /// <summary>One re-entry vehicle of the SLB-36 bus: hypersonic, unpowered, steered only by its own body.</summary>
        internal static OrdnanceProfile Reentry(float speed)
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.Ballistic, AccelSeconds = 6f, CruiseSpeed = speed, YawRate = 6f, PitchRate = 30f, MaxBank = 0f };
        }

        internal static OrdnanceProfile SurfaceToAir()
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.AirDefence, ExitSpeed = 8f, ExitSeconds = .8f, AscentSpeed = 20f, IgniteDelay = .28f,
                AccelSeconds = 3f, CruiseSpeed = 550f, YawRate = 75f, PitchRate = 75f, MaxBank = 25f, SeekerRange = 4000f };
        }

        internal static OrdnanceProfile Charge()
        {
            return Charge(12f);
        }

        internal static OrdnanceProfile Charge(float sinkSpeed)
        {
            return new OrdnanceProfile { Kind = OrdnanceKind.DepthCharge, ExitSpeed = 0f, CruiseSpeed = sinkSpeed, SinkSpeed = sinkSpeed, YawRate = 0f, PitchRate = 60f };
        }
    }

    /// <summary>Game range in map metres and the way the model travels it.</summary>
    public sealed class TrackStoreCard
    {
        public readonly int RangeMetres, HitPoints, ArcadeAP;
        public readonly string GuidanceZh, GuidanceEn;
        public readonly OrdnanceProfile Motion;
        private TrackStoreCard(string zh,string en,int rangeMetres, int hitPoints, OrdnanceProfile motion,int arcadeAP)
        { GuidanceZh=zh; GuidanceEn=en; RangeMetres=rangeMetres; HitPoints=hitPoints; Motion=motion; ArcadeAP=arcadeAP; }

        private static readonly Dictionary<string,TrackStoreCard> cards=new Dictionary<string,TrackStoreCard> {
            {"HT-533",new TrackStoreCard("线导+主被动声自导","Wire + active/passive acoustic",24000,25,OrdnanceProfile.Heavy(28f),2)},
            {"ST-533",new TrackStoreCard("惯导直航超空泡","Inertial supercavitation",12000,20,OrdnanceProfile.Cavity(false),1)},
            {"ST-533G",new TrackStoreCard("超空泡+末段主动","Supercavitation + terminal active",14000,20,OrdnanceProfile.Cavity(true),1)},
            {"WH-650",new TrackStoreCard("惯导+尾流自导","Inertial + wake homing",20000,35,OrdnanceProfile.Heavy(27f),3)},
            {"RDT-22",new TrackStoreCard("弹道助飞+伞降+主动声搜索","Ballistic assist + chute + active sonar search",16000,22,OrdnanceProfile.RocketTorpedo(),1)},
            {"AShM-300T",new TrackStoreCard("有翼助飞+伞降+主动声搜索","Winged assist + chute + active sonar search",18000,28,OrdnanceProfile.RocketTorpedoCruise(),2)},
            {"AGM-99",new TrackStoreCard("主动雷达反舰","Active radar anti-ship",16000,22,OrdnanceProfile.SeaSkimmer(),1)},
            {"AShM-300",new TrackStoreCard("主动雷达反舰","Active radar anti-ship",18000,28,OrdnanceProfile.SeaSkimmer(),2)},
            {"LT-324",new TrackStoreCard("主被动声自导","Active/passive acoustic",16000,15,OrdnanceProfile.Light(900f),1)},
            {"LT-324G",new TrackStoreCard("主被动声自导","Active/passive acoustic",20000,18,OrdnanceProfile.Light(1100f),1)},
            {"DCB-200",new TrackStoreCard("无制导深弹","Unguided depth charge",3500,24,OrdnanceProfile.Charge(12f),1)},
            {"DCB-500",new TrackStoreCard("重型航空深弹","Heavy depth charge",5500,48,OrdnanceProfile.Charge(15f),2)},
            {"DCB-1500",new TrackStoreCard("超重型震荡深弹","Seismic depth charge",8000,95,OrdnanceProfile.Charge(18f),3)},
            {"DCB-C6",new TrackStoreCard("6联集束深弹","6-unit spread depth charge",6500,24,OrdnanceProfile.Charge(12f),1)},
            {"DCB-N15",new TrackStoreCard("战术核深弹 (15 kt · 战术解锁)","Tactical nuclear depth bomb (15 kt · tactical)",9000,3500,OrdnanceProfile.Charge(17f),3)},
            {"IRM-S2U",new TrackStoreCard("红外潜射防空","Sub-launched infrared SAM",6000,15,OrdnanceProfile.SurfaceToAir(),0)},
            {"Poseidon",new TrackStoreCard("自主战略核鱼雷 (2 Mt)","Autonomous strategic nuclear torpedo (2 Mt)",120000,100,OrdnanceProfile.StrategicTorpedo(),3)},
            {"SLB-36",new TrackStoreCard("潜射分导弹道导弹 (3×150 kt + 3 诱饵)","SLBM (3×150 kt MIRV + 3 decoys)",120000,100,OrdnanceProfile.Ballistic(),3)}
        };
        // The SLB-36 bus's own re-entry vehicles: flown and scored like any weapon, never offered in an inventory.
        private static readonly Dictionary<string,TrackStoreCard> carried=new Dictionary<string,TrackStoreCard> {
            {"SLB-36/M",new TrackStoreCard("分导核弹头 150 kt","MIRV warhead 150 kt",120000,100,OrdnanceProfile.Reentry(StrategicTrajectory.Slb36ReentrySpeedMps),3)},
            {"SLB-36/E",new TrackStoreCard("突防诱饵","Penetration decoy",120000,1,OrdnanceProfile.Reentry(StrategicTrajectory.Slb36DecoySpaceMaxMps),0)}
        };
        public static TrackStoreCard For(string model)
        {
            TrackStoreCard card;
            if (model==null) return null;
            return cards.TryGetValue(model,out card) || carried.TryGetValue(model,out card) ? card : null;
        }
        public static IEnumerable<string> Models { get { return cards.Keys; } }
        public string Caption(bool chinese)
        {
            return string.Format(chinese ? "射程 {0} · {1} HP · AP {2}" :
                "Range {0} · {1} HP · AP {2}", FormatDistance(RangeMetres), HitPoints, ArcadeAP);
        }
        public static double Distance(double dx,double dz) { return System.Math.Sqrt(dx*dx+dz*dz); }
        public static string FormatDistance(double metres)
        { return metres < 1000.0 ? metres.ToString("0") + " m" : (metres / 1000.0).ToString("0.##") + " km"; }
        public bool WithinDistance(double metres) { return metres >= 0.0 && metres <= RangeMetres; }
        public bool Within(double dx,double dz)
        { return WithinDistance(Distance(dx,dz)); }

        /// <summary>
        /// Fuel: the longest a run may last before it is given up, s. The card's range at the model's slowest leg
        /// with a margin for the launch, the turn onto the bearing and a moving target.
        /// </summary>
        public float EnduranceSeconds
        {
            get
            {
                // the ~70 km near-space arc (~70-100 s), and a light decoy (or the empty PBV) dragged down slowly through the air
                if (Motion.Kind == OrdnanceKind.Ballistic) return BallisticEnduranceSeconds;
                float slowest = Motion.Kind == OrdnanceKind.RocketTorpedo ? Motion.TerminalSpeed :
                    Motion.Kind == OrdnanceKind.DepthCharge ? 60f : Motion.CruiseSpeed;
                float leg = Motion.Kind == OrdnanceKind.RocketTorpedo ? 2500f : RangeMetres;
                float flight = Motion.Kind == OrdnanceKind.RocketTorpedo ? RangeMetres / (.55f * Motion.CruiseSpeed) : 0f;
                // a rocket torpedo's payload also hangs under its chute from as high as 300 m, then searches for up to 420 s
                float chute = Motion.Kind == OrdnanceKind.RocketTorpedo ? 300f / OrdnanceMotion.ParachuteTerminalSpeed + TorpedoRun.ActiveSearchSeconds : 0f;
                return 30f + flight + chute + 1.35f * leg / UnityEngine.Mathf.Max(1f, slowest);
            }
        }

        /// <summary>Every ballistic body (the SLB-36 bus, its warheads and decoys) may fly this long, s.</summary>
        public const float BallisticEnduranceSeconds = 420f;

        public float DamageTo(Unit unit)
        {
            string key=unit && unit.definition ? unit.definition.jsonKey : null;
            int armor=key=="UT_DynamoS" ? 2 : key=="UT_Fathom" || key=="UT_Maelstrom" || key=="UT_Warden" ? 1 : 0;
            return HitPoints-4*System.Math.Max(0,armor-ArcadeAP);
        }
    }
}
