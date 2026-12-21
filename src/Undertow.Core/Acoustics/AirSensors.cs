using System;
using System.Collections.Generic;
using Undertow.Tracks;

namespace Undertow.Acoustics
{
    // ================================================================ what an aircraft class carries (design 12.1)

    /// <summary>The mission equipment of one class of anti-submarine aircraft (design 12.1).</summary>
    public class AswKitSpec
    {
        public string Key;
        public string Name;
        public bool Helicopter;
        /// <summary>Dipping sonar, km as in the sensor table; 0 = none.</summary>
        public float DipPassiveKm, DipActiveKm;
        /// <summary>Buoys on board.</summary>
        public int Buoys;
        /// <summary>Buoys it can listen to at the same time.</summary>
        public int Channels;
        public bool Mad;
        /// <summary>Sea-search radar against a mast and against a snorkel, km at sea state 2 to 3 (6.2); 0 = none.</summary>
        public float RadarMastKm, RadarSnorkelKm;
        /// <summary>The kit comes with this mount in a bay of a stock aircraft, not with the class (12.1); null otherwise.</summary>
        public string MountKey;

        public int PersonalBuoyLimit { get { return Key=="UT_Skua" ? 64 : BuoyField.PerOwner; } }

        public bool HasDip
        {
            get { return DipPassiveKm > 0f || DipActiveKm > 0f; }
        }
    }

    public static class AswCatalogue
    {
        /// <summary>The key of the twenty-buoy rack for the rear bay of the VL-49 Tarantula (12.1).</summary>
        public const string BuoyRack20 = "UT_BuoyRack20";

        /// <summary>
        /// The kit that comes with a mount in a bay of a stock aircraft (12.1): the Tarantula's rack is twenty buoys
        /// and the twenty channels to hear them, and nothing else. Null for every other mount.
        /// </summary>
        public static AswKitSpec ForMount(string mountKey)
        {
            if (IsKitMount(mountKey)) return new AswKitSpec { Key = mountKey, MountKey = mountKey, Name = "VL-49 Tarantula", Buoys = 20, Channels = 20 };
            return null;
        }

        /// <summary>Whether a mount brings a kit with it (nothing is made to answer).</summary>
        public static bool IsKitMount(string mountKey)
        {
            return mountKey == BuoyRack20 || BuoyPacks.Floor(mountKey);
        }

        /// <summary>The kit of a unit class, by its key; null for everything that is not an anti-submarine aircraft.</summary>
        public static AswKitSpec For(string unitKey)
        {
            switch (unitKey)
            {
                case "UT_Angler":
                    return new AswKitSpec { Key = unitKey, Name = "SH-52 Angler", Helicopter = true, DipPassiveKm = 10f, DipActiveKm = 14f, Buoys = 25, Channels = 25,
                                            RadarMastKm = 8f, RadarSnorkelKm = 15f };
                case "UT_Skua":
                    return new AswKitSpec { Key = unitKey, Name = "Skua MR-7", Buoys = 96, Channels = 64, Mad = true, RadarMastKm = 12f, RadarSnorkelKm = 22f };
                default:
                    return null;
            }
        }
    }

    internal static class Chance
    {
        /// <summary>A normally distributed number, mean 0, sigma 1.</summary>
        internal static float Gauss(Random rng)
        {
            double u = 1.0 - rng.NextDouble(), v = rng.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2.0 * Math.PI * v));
        }
    }

    // ================================================================ sonobuoys (design 12.2, 5.6)

    public enum BuoyType
    {
        /// <summary>SB-P: listens, gives bearings.</summary>
        Passive,
        /// <summary>SB-A: pings when told to, gives range and bearing.</summary>
        Active,
        /// <summary>SB-T: tells the depth of the layer as it enters the water, then sinks.</summary>
        Bathy
    }

    public enum BuoyState
    {
        Falling,
        /// <summary>In the water, hydrophone on its way down.</summary>
        Settling,
        Working,
        Spent
    }

    public class Buoy
    {
        internal string MapTag,MapText;
        internal int MapDepth;
        internal bool Shattered;
        /// <summary>Its number on its side's displays.</summary>
        public int Number;
        public BuoyType Type;
        public BuoyState State;
        public int Side;
        /// <summary>The kit that dropped it.</summary>
        public int OwnerId;
        public double X, Z;
        /// <summary>The depth asked for, and where the hydrophone hangs (never nearer the bottom than 15 m).</summary>
        public float OrderedDepth, Depth, TargetDepth;

        internal void Lower(double now)
        {
            double t = WorksAt <= WetAt ? 1 : Math.Max(0, Math.Min(1, (now - WetAt) / (WorksAt - WetAt)));
            Depth = TargetDepth * (float)(t * t * (3 - 2 * t));
        }
        public double DroppedAt, WetAt, WorksAt, EndsAt;
        public int PulsesLeft;
        /// <summary>Somebody of its side is in radio range and has a channel for it (5.6). Unheard, it only grows old.</summary>
        public bool Heard;
        /// <summary>An active buoy that has been told to ping.</summary>
        public bool Pinging;
        public AcousticSensor Sensor;
        internal AcousticSource Splash;
        internal double SplashEnds;
        internal TrackPicture Picture;
        internal double GoneAt;
        /// <summary>One bit per side that has found this buoy (its splash heard, its pings caught, or seen close by).</summary>
        internal int DetectedSides;

        /// <summary>Shown on a side's displays: its own until spent, another side's once that side has found it.</summary>
        public bool ShownTo(int side)
        {
            if (State == BuoyState.Spent || side < 0) return false;
            return side == Side || (side < 31 && (DetectedSides & (1 << side)) != 0);
        }

        public float LifeLeft(double now)
        {
            return State == BuoyState.Spent ? 0f : (float)Math.Max(0.0, EndsAt - now);
        }

        public string Code
        {
            get { return Type == BuoyType.Passive ? "P" : Type == BuoyType.Active ? "A" : "T"; }
        }
    }

    /// <summary>Somebody who can listen to buoys: an anti-submarine aircraft or a surface ship (5.6).</summary>
    public class BuoyListener
    {
        public int Side;
        public double X, Z;
        /// <summary>Above the sea, m.</summary>
        public float Height;
        public bool Ship;
        public int Channels;

        /// <summary>How far its buoy radio reaches, m: 35 km from 150 m up, 10 km below (the horizon), 15 km for a ship.</summary>
        public float Reach
        {
            get { return (Ship ? BuoyField.LinkShipKm : Height >= BuoyField.LinkHighFrom ? BuoyField.LinkHighKm : BuoyField.LinkLowKm) * 1000f; }
        }
    }

    /// <summary>
    /// All buoys in the water (design 12.2): their fall, their waking up, their life, who hears them, and the limits
    /// on how many there may be. Plain rules, no game: the driver drops them and names the listeners.
    /// </summary>
    public class BuoyField
    {
        /// <summary>At most so many in the water for one aircraft and for one side; the oldest unheard one goes first.</summary>
        public const int PerOwner = 40, PerSide = 120;
        public const float PassiveLife = 25f * 60f, ActiveLife = 15f * 60f;
        public const int ActivePulses = 30;
        public const float MaxDropHeight = 6000f;
        /// <summary>How fast a buoy comes down under its parachute, m/s.</summary>
        public const float FallSpeed = 50f;
        /// <summary>From the water to work: 20 s after a low drop, 60 s from 6,000 m.</summary>
        public const float WakeLow = 20f, WakeHigh = 60f;
        public const float LinkHighKm = 35f, LinkLowKm = 10f, LinkShipKm = 15f, LinkHighFrom = 150f;
        /// <summary>A buoy entering the water is heard like a source of this level for a moment (6.6: 3 km for a boat's bow array).</summary>
        public const float SplashLevel = 80f, SplashDelta = 28f, SplashSeconds = 3f;
        public static readonly float[] Depths = { 30f, 60f, 120f, 250f };
        static readonly float[] FloorDepths = {30f,80f,180f};
        internal static float[] Presets(string key)
        {
            return key==Content.VentralBuoyBay.AircraftKey || BuoyPacks.Floor(key)?FloorDepths:Depths;
        }
        internal static float DepthAt(string key,int index)
        {
            var values=Presets(key);
            return values[Math.Max(0,Math.Min(values.Length-1,index))];
        }

        internal static float SuspendedDepth(float ordered, float water)
        {
            return water >= 20f && ordered > 0 ? Math.Min(ordered, water - 15f) : 0f;
        }

        public readonly List<Buoy> Buoys = new List<Buoy>();
        public Action<string> Log;
        /// <summary>A bathythermograph buoy has reached the water: its side now knows the layer.</summary>
        public Action<Buoy> Bathy;
        /// <summary>A buoy has left its aircraft.</summary>
        public Action<Buoy> OnDrop;
        public int Dropped, Recovered;

        private readonly Dictionary<int, int> numbers = new Dictionary<int, int>();
        private double nextLink;
        private readonly List<Buoy> inReach = new List<Buoy>();
        sealed class ByDistance : IComparer<Buoy>
        {
            internal BuoyListener Listener;
            double Squared(Buoy b)
            {
                double x=b.X-Listener.X,z=b.Z-Listener.Z;
                return x*x+z*z;
            }
            public int Compare(Buoy a,Buoy b)
            {
                int cmp=Squared(a).CompareTo(Squared(b));
                return cmp==0?a.Number.CompareTo(b.Number):cmp;
            }
        }
        readonly ByDistance byDistance=new ByDistance();

        public int InWater(int side)
        {
            int n = 0;
            for (int i = 0; i < Buoys.Count; i++)
                if (Buoys[i].Side == side && Buoys[i].State != BuoyState.Spent) n++;
            return n;
        }

        public int InWaterOf(int ownerId)
        {
            int n = 0;
            for (int i = 0; i < Buoys.Count; i++)
                if (Buoys[i].OwnerId == ownerId && Buoys[i].State != BuoyState.Spent) n++;
            return n;
        }

        /// <summary>
        /// A buoy leaves an aircraft at this height above the sea. Null when it cannot be dropped (too high).
        /// </summary>
        public Buoy Drop(AcousticWorld world, int side, int ownerId, BuoyType type, float depth, double x, double z, float height, TrackPicture picture)
        {
            return Drop(world,side,ownerId,type,depth,x,z,height,picture,PerOwner);
        }

        public Buoy Drop(AcousticWorld world, int side, int ownerId, BuoyType type, float depth, double x, double z, float height, TrackPicture picture, int personalLimit)
        {
            if (world == null || height > MaxDropHeight) return null;
            // the limits (12.2): the oldest buoy nobody listens to makes room
            while (InWaterOf(ownerId) >= Math.Max(1,personalLimit)) Recover(world, Oldest(side, ownerId, true));
            while (InWater(side) >= PerSide) Recover(world, Oldest(side, 0, false));

            int number;
            numbers.TryGetValue(side, out number);
            number++;
            numbers[side] = number;
            Buoy b = new Buoy();
            b.Number = number;
            b.Type = type;
            b.Side = side;
            b.OwnerId = ownerId;
            b.X = x;
            b.Z = z;
            b.OrderedDepth = depth;
            b.Depth = 0f;
            b.State = BuoyState.Falling;
            b.DroppedAt = world.Now;
            float h = Math.Max(0f, height);
            b.WetAt = world.Now + 1.0 + h / FallSpeed;
            b.WorksAt = b.WetAt + WakeLow + (WakeHigh - WakeLow) * Math.Min(1f, h / MaxDropHeight);
            b.EndsAt = double.MaxValue;
            b.PulsesLeft = type == BuoyType.Active ? ActivePulses : 0;
            b.Picture = picture;
            Buoys.Add(b);
            Dropped++;
            Say("buoy " + b.Code + number.ToString("00") + " of side " + side + " dropped from " + h.ToString("0") + " m, set to " + depth.ToString("0") + " m");
            if (OnDrop != null) OnDrop(b);
            return b;
        }

        private Buoy Oldest(int side, int ownerId, bool ofOwner)
        {
            Buoy unheard = null, any = null;
            for (int i = 0; i < Buoys.Count; i++)
            {
                Buoy b = Buoys[i];
                if (b.State == BuoyState.Spent || b.Side != side) continue;
                if (ofOwner && b.OwnerId != ownerId) continue;
                if (any == null || b.DroppedAt < any.DroppedAt) any = b;
                if (!b.Heard && (unheard == null || b.DroppedAt < unheard.DroppedAt)) unheard = b;
            }
            return unheard != null ? unheard : any;
        }

        private void Recover(AcousticWorld world, Buoy b)
        {
            if (b == null) return;
            Recovered++;
            Say("buoy " + b.Code + b.Number.ToString("00") + " given up to make room");
            End(world, b);
            b.GoneAt = world.Now;
        }

        internal void Shatter(AcousticWorld world,int index)
        {
            Buoys[index].Shattered=true;
            End(world,Buoys[index]);
            Buoys.RemoveAt(index);
        }

        private void End(AcousticWorld world, Buoy b)
        {
            b.State = BuoyState.Spent;
            b.Heard = false;
            b.Pinging = false;
            b.GoneAt = world.Now + 30.0;
            if (b.Sensor != null)
            {
                world.Remove(b.Sensor);
                b.Sensor = null;
            }
            if (b.Splash != null)
            {
                world.Remove(b.Splash);
                b.Splash = null;
            }
        }

        /// <summary>Takes every buoy out of the water (the end of a mission).</summary>
        public void Clear(AcousticWorld world)
        {
            if (world != null)
                for (int i = 0; i < Buoys.Count; i++) End(world, Buoys[i]);
            Buoys.Clear();
            numbers.Clear();
        }

        /// <summary>Tells the active buoys of one aircraft to ping, or to stop.</summary>
        public void Command(int ownerId, bool ping)
        {
            for (int i = 0; i < Buoys.Count; i++)
                if (Buoys[i].OwnerId == ownerId && Buoys[i].Type == BuoyType.Active && Buoys[i].State != BuoyState.Spent) Buoys[i].Pinging = ping;
        }

        /// <summary>
        /// Once a frame: buoys reach the water, wake up, grow old and die; once a second, who hears which.
        /// </summary>
        public void Step(AcousticWorld world, IList<BuoyListener> listeners)
        {
            if (world == null) return;
            double now = world.Now;
            for (int i = Buoys.Count - 1; i >= 0; i--)
            {
                Buoy b = Buoys[i];
                if (b.Splash != null && now >= b.SplashEnds)
                {
                    world.Remove(b.Splash);
                    b.Splash = null;
                }
                if (b.State == BuoyState.Spent)
                {
                    if (now >= b.GoneAt && b.Splash == null) Buoys.RemoveAt(i);
                    continue;
                }
                if (b.State == BuoyState.Falling && now >= b.WetAt) Enter(world, b, world.Sea.SeaStateAt(b.X,b.Z));
                if (b.State == BuoyState.Settling)
                {
                    b.Lower(now);
                    if (now >= b.WorksAt) Wake(world, b);
                }
                if (b.State == BuoyState.Working)
                {
                    if (b.Type == BuoyType.Active && b.Sensor != null)
                    {
                        b.PulsesLeft = Math.Max(0, ActivePulses - b.Sensor.Pings);
                        b.Sensor.Pinging = b.Pinging && b.Heard && b.PulsesLeft > 0;
                    }
                    else if (b.Sensor != null) b.Sensor.Listening = b.Heard;
                    if (now >= b.EndsAt || (b.Type == BuoyType.Active && b.PulsesLeft <= 0))
                    {
                        Say("buoy " + b.Code + b.Number.ToString("00") + " is spent");
                        End(world, b);
                    }
                }
            }
            if (now >= nextLink)
            {
                nextLink = now + 1.0;
                Link(listeners);
            }
        }

        private void Enter(AcousticWorld world, Buoy b, int seaState)
        {
            float water = world.Sea != null ? world.Sea.WaterDepth(b.X, b.Z) : float.PositiveInfinity;
            // what the splash sounds like under water (6.6): a moment of noise at the surface, for those of the other side
            b.Splash = world.AddSource("buoy splash", SourceKind.Buoy, b.Side);
            b.Splash.X = b.X;
            b.Splash.Z = b.Z;
            b.Splash.Depth = 0f;
            b.Splash.Level = SplashLevel;
            b.SplashEnds = world.Now + SplashSeconds + 6.0;
            world.Emit(b.Splash, SplashDelta, SplashSeconds, false, "buoy splash");

            if (b.Type == BuoyType.Bathy)
            {
                Say("buoy T" + b.Number.ToString("00") + " reports the layer");
                if (Bathy != null) Bathy(b);
                b.State = BuoyState.Spent;
                b.GoneAt = world.Now + 30.0;
                return;
            }
            if (water < 20f)
            {
                Say("buoy " + b.Code + b.Number.ToString("00") + " fell where there is no water for it");
                b.State = BuoyState.Spent;
                b.GoneAt = world.Now + 30.0;
                return;
            }
            b.TargetDepth = SuspendedDepth(b.OrderedDepth, water);
            float life = b.Type == BuoyType.Active ? ActiveLife : PassiveLife;
            if (seaState >= 6) life *= 0.5f;                 // 4.1: a gale halves a buoy's life
            b.EndsAt = b.WetAt + life;
            b.State = BuoyState.Settling;
        }

        private void Wake(AcousticWorld world, Buoy b)
        {
            SensorSpec spec = b.Type == BuoyType.Active ? SensorCatalogue.ActiveBuoy() : SensorCatalogue.PassiveBuoy();
            AcousticSensor s = world.AddSensor(spec, "buoy " + b.Code + b.Number.ToString("00"), b.Side, null, b.Picture);
            s.X = b.X;
            s.Z = b.Z;
            s.Depth = b.Depth;
            s.Period = 1f;
            s.Owner = b;
            s.Listening = false;
            b.Sensor = s;
            b.State = BuoyState.Working;
            Say("buoy " + b.Code + b.Number.ToString("00") + " works at " + b.Depth.ToString("0") + " m");
        }

        /// <summary>Who hears which buoy (5.6): each listener takes the nearest ones it has channels for.</summary>
        private void Link(IList<BuoyListener> listeners)
        {
            for (int i = 0; i < Buoys.Count; i++) Buoys[i].Heard = false;
            if (listeners == null) return;
            for (int l = 0; l < listeners.Count; l++)
            {
                BuoyListener who = listeners[l];
                if (who.Channels <= 0) continue;
                double reach = who.Reach, reach2 = reach * reach;
                inReach.Clear();
                byDistance.Listener=who;
                for (int i = 0; i < Buoys.Count; i++)
                {
                    Buoy b = Buoys[i];
                    if (b.Side != who.Side || b.State == BuoyState.Spent || b.State == BuoyState.Falling) continue;
                    double dx = b.X - who.X, dz = b.Z - who.Z, d2 = dx * dx + dz * dz;
                    if (d2 > reach2) continue;
                    if(!b.Heard) inReach.Add(b);
                }
                if(inReach.Count>who.Channels) inReach.Sort(byDistance);
                int free = who.Channels;
                // (a buoy somebody else already hears needs no channel of this one)
                for (int i = 0; i < inReach.Count && free > 0; i++)
                    if (!inReach[i].Heard)
                    {
                        inReach[i].Heard = true;
                        free--;
                    }
            }
        }

        private void Say(string what)
        {
            if (Log != null) Log(what);
        }
    }

    // ================================================================ the dipping sonar (design 12.3)

    public enum DipState
    {
        Stowed,
        Lowering,
        /// <summary>At its depth and working.</summary>
        Wet,
        Raising,
        /// <summary>The cable has been cut: no more dipping on this sortie.</summary>
        Lost
    }

    /// <summary>
    /// A helicopter's dipping sonar on its cable (design 12.3): the winch, the depths, the hover it needs and what
    /// happens when the hover is lost. The sonar itself is a sensor of the acoustic world.
    /// </summary>
    public class DippingSonar
    {
        public const float Winch = 6f;
        public const float AnglerGroundLimitKmh = 80f;
        private const float KmhPerKnot = AcousticModel.KnotsToMps * 3.6f;
        public const float AnglerGroundLimitKnots = AnglerGroundLimitKmh / KmhPerKnot;
        /// <summary>It may be lowered while under these height and ground-speed limits.</summary>
        public const float EnterHeight = 30f;
        /// <summary>Beyond these the cable is in danger; after so many seconds of that it is cut.</summary>
        public const float WarnHeight = 40f, WarnSeconds = 5f;
        public const float CutSeconds = 1f;
        public static readonly float[] Depths = { 25f, 75f, 150f, 300f };

        public readonly AcousticSensor Sensor;
        public readonly float GroundLimitKnots;
        public float GroundLimitKmh { get { return GroundLimitKnots * KmhPerKnot; } }
        public DipState State;
        /// <summary>Cable paid out, m.</summary>
        public float Cable;
        public int Preset;
        /// <summary>The operator wants it to ping.</summary>
        public bool Active;
        /// <summary>The hover is being lost: seconds until the cable is cut, 0 = all is well.</summary>
        public float Warning;
        /// <summary>The cut has been ordered: seconds left.</summary>
        public float Cutting;
        /// <summary>Where the transducer is, m under the surface; 0 while it is in the air.</summary>
        public float Depth;
        public float SwayEast { get; private set; }
        public float SwayNorth { get; private set; }
        public float VerticalCable { get; private set; }
        public Action<string> Log;
        internal Action WireWarning;
        private float outOfHover;

        public DippingSonar(AcousticSensor sensor, float groundLimitKnots = AnglerGroundLimitKnots)
        {
            Sensor = sensor;
            GroundLimitKnots = groundLimitKnots;
            if (sensor != null)
            {
                sensor.Working = false;
                sensor.Pinging = false;
            }
        }

        public float OrderedDepth
        {
            get { return Depths[Math.Max(0, Math.Min(Depths.Length - 1, Preset))]; }
        }

        public bool Down
        {
            get { return State == DipState.Lowering || State == DipState.Wet; }
        }

        /// <summary>Whether the sonar may be lowered now; if not, why (for the display).</summary>
        public bool CanLower(float height, float groundKnots, int seaState, out string why,
                             float waterDepth = float.PositiveInfinity)
        {
            why = null;
            if (State == DipState.Lost) why = "NO SONAR";
            else if (seaState >= 6) why = "SEA STATE";
            else if (waterDepth < 5f) why = "NO WATER";
            else if (height > EnterHeight) why = "TOO HIGH";
            else if (groundKnots > GroundLimitKnots) why = "TOO FAST";
            return why == null;
        }

        public bool Lower(float height, float groundKnots, int seaState, out string why,
                          float waterDepth = float.PositiveInfinity)
        {
            if (!CanLower(height, groundKnots, seaState, out why, waterDepth)) return false;
            if (State == DipState.Stowed || State == DipState.Raising) State = DipState.Lowering;
            return true;
        }

        public void Raise()
        {
            if (State == DipState.Lowering || State == DipState.Wet) State = DipState.Raising;
        }

        public void NextDepth()
        {
            Preset = (Preset + 1) % Depths.Length;
            if (State == DipState.Wet) State = DipState.Lowering;
        }

        /// <summary>Back at a base: a sonar lost on the last sortie is replaced. False when there was nothing to replace.</summary>
        public bool Refit()
        {
            if (State != DipState.Lost) return false;
            State = DipState.Stowed;
            Say("dipping sonar replaced");
            return true;
        }

        /// <summary>Emergency cut: a second, and the sonar is gone for the sortie.</summary>
        public void Cut()
        {
            if (State == DipState.Stowed || State == DipState.Lost) return;
            if (Cutting <= 0f)
            {
                if (Warning<=0f && WireWarning!=null) WireWarning();
                Cutting = CutSeconds;
            }
        }

        public void Step(float dt, double x, double z, float headingDeg, float height, float groundKnots,
                         float waterDepth, int seaState, float eastMps = 0f, float northMps = 0f,
                         bool canPayOut = true, float guideLength = 0f)
        {
            if (Sensor == null) return;
            Sensor.X = x;
            Sensor.Z = z;
            Sensor.HeadingDeg = headingDeg;
            Sensor.SpeedKnots = groundKnots;
            if (State == DipState.Lost || State == DipState.Stowed)
            {
                Cable = 0f;
                ResetSway();
                Depth = 0f;
                Warning = 0f;
                outOfHover = 0f;
                Sensor.Working = false;
                Sensor.Pinging = false;
                if (State == DipState.Stowed) Cutting = 0f;
                return;
            }
            if (waterDepth < 5f) Raise();
            // 4.1: in sea state 5 the winch takes half as long again
            float winch = Winch / (seaState >= 5 ? 1.5f : 1f);
            float deepest = float.IsInfinity(waterDepth) ? OrderedDepth : Math.Max(5f, Math.Min(OrderedDepth, waterDepth - 15f));
            float altitude = Math.Max(0f, height);
            float verticalWanted = altitude + deepest;
            // The suspended head trails the winch. Use its actual position for the acoustic sample.
            float trailTime = Math.Min(0.95f, Math.Max(0f,Cable-guideLength) * 0.045f);
            float settle = 1f - (float)Math.Exp(-2.4f * dt);
            SwayEast += (-eastMps * trailTime - SwayEast) * settle;
            SwayNorth += (-northMps * trailTime - SwayNorth) * settle;
            float offsetSquared = SwayEast*SwayEast + SwayNorth*SwayNorth;
            float wanted = State == DipState.Raising ? 0f : (float)Math.Sqrt(verticalWanted*verticalWanted + offsetSquared);
            if (Cable < wanted && canPayOut) Cable = Math.Min(wanted, Cable + winch * dt);
            else if (Cable > wanted) Cable = Math.Max(wanted, Cable - winch * dt);
            if (offsetSquared > Cable*Cable*0.36f)
            {
                float scale = 0.6f*Cable/(float)Math.Sqrt(offsetSquared);
                SwayEast *= scale;
                SwayNorth *= scale;
                offsetSquared = Cable*Cable*0.36f;
            }
            VerticalCable = (float)Math.Sqrt(Math.Max(0f, Cable*Cable-offsetSquared));
            Depth = Math.Max(0f, VerticalCable-altitude);
            Sensor.X = x+SwayEast;
            Sensor.Z = z+SwayNorth;
            if (State == DipState.Raising && Cable <= 0f)
            {
                State = DipState.Stowed;
                Say("dipping sonar stowed");
            }
            else if (State == DipState.Lowering && Math.Abs(Cable - wanted) < 0.01f)
            {
                State = DipState.Wet;
                Say("dipping sonar at " + Depth.ToString("0") + " m");
            }
            else if (State == DipState.Wet && Math.Abs(Cable - wanted) > 3f) State = DipState.Lowering;       // the helicopter has climbed or sunk

            // drift protection: out of the hover for five seconds and the cable goes
            bool danger = Cable > 0f && (groundKnots > GroundLimitKnots || height > WarnHeight);
            if (danger && outOfHover==0f && Cutting<=0f && WireWarning!=null) WireWarning();
            outOfHover = danger ? outOfHover + dt : 0f;
            Warning = danger ? Math.Max(0.01f, WarnSeconds - outOfHover) : 0f;
            if (Cutting > 0f)
            {
                Cutting -= dt;
                if (Cutting <= 0f) Lose("cut by the crew");
            }
            else if (danger && outOfHover >= WarnSeconds) Lose("torn off: the hover was lost");

            bool works = State == DipState.Wet && Depth > 0f && Depth < waterDepth;
            Sensor.Depth = Depth;
            Sensor.Working = works;
            Sensor.Pinging = works && Active;
        }

        private void Lose(string how)
        {
            State = DipState.Lost;
            Cable = 0f;
            ResetSway();
            Depth = 0f;
            Cutting = 0f;
            Warning = 0f;
            Active = false;
            Sensor.Working = false;
            Sensor.Pinging = false;
            if (WireWarning!=null) WireWarning();
            Say("dipping sonar lost, " + how);
        }

        private void ResetSway()
        {
            SwayEast = SwayNorth = VerticalCable = 0f;
        }

        private void Say(string what)
        {
            if (Log != null) Log(what);
        }
    }

    // ================================================================ the magnetic anomaly detector (design 6.5)

    /// <summary>A hull the detector can feel: where it is and from how far (slant) its class shows.</summary>
    public class MagneticTarget
    {
        public int Id;
        public int Side;
        public double X, Z;
        public float Depth;
        public float Range;
    }

    /// <summary>
    /// The magnetic anomaly detector (design 6.5): a signal only while the slant distance between aircraft and hull is
    /// inside the hull's range, and only believed below 100 m and 500 km/h. As the aircraft passes the nearest point
    /// it marks: one report of a place, good to 120 m.
    /// </summary>
    public class MadSensor
    {
        public const float MaxHeight = 100f, MaxKmh = 500f;
        /// <summary>One sigma of a mark, m: "within 120 m" is two of them.</summary>
        public const float Sigma = 60f;
        public const float Period = 0.25f;
        public const int TraceLength = 240;

        /// <summary>Its number as a reporter (not a sensor of the acoustic world).</summary>
        public int Id;
        public string Name = "MAD";
        /// <summary>Low and slow enough for the signal to mean something.</summary>
        public bool Reliable;
        /// <summary>The signal now, 0 to 1.</summary>
        public float Signal;
        /// <summary>The last minute of it, a ring: the strip on the display.</summary>
        public readonly float[] Trace = new float[TraceLength];
        public int TraceAt;
        public int Marks;
        public double LastMark = -1.0;
        internal int LastTarget;
        public double MarkX, MarkZ;

        private class Pass
        {
            public float Nearest;
            public bool Marked;
        }

        private readonly Dictionary<int, Pass> passes = new Dictionary<int, Pass>();
        private readonly Dictionary<int, int> serials = new Dictionary<int, int>();
        private readonly List<int> gone = new List<int>();
        private float clock;

        public void Step(double now, float dt, double x, double z, float height, float kmh, int side, IList<MagneticTarget> targets, Random rng,
                         Func<int> newSerial, Action<ContactReport> send)
        {
            clock += dt;
            if (clock < Period) return;
            clock = 0f;
            Reliable = height <= MaxHeight && kmh <= MaxKmh;
            float strongest = 0f;
            gone.Clear();
            foreach (int id in passes.Keys) gone.Add(id);
            if (Reliable && targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    MagneticTarget t = targets[i];
                    if (t.Range <= 0f || (t.Side == side && side >= 0)) continue;
                    double dx = t.X - x, dz = t.Z - z, dy = Math.Max(0f, height) + Math.Max(0f, t.Depth);
                    float slant = (float)Math.Sqrt(dx * dx + dz * dz + dy * dy);
                    if (slant > t.Range) continue;
                    gone.Remove(t.Id);
                    float s = 1f - slant / t.Range;
                    if (s > strongest) strongest = s;
                    Pass p;
                    if (!passes.TryGetValue(t.Id, out p))
                    {
                        p = new Pass { Nearest = slant };
                        passes[t.Id] = p;
                    }
                    if (slant < p.Nearest) p.Nearest = slant;
                    else if (!p.Marked && slant > p.Nearest + 5f) Mark(now, x, z, t, p, rng, newSerial, send);
                }
            }
            // a hull left behind without the nearest point having been noticed (a turn inside its range) is marked as it goes
            for (int i = 0; i < gone.Count; i++)
            {
                Pass p = passes[gone[i]];
                if (!p.Marked && Reliable && targets != null)
                    for (int k = 0; k < targets.Count; k++)
                        if (targets[k].Id == gone[i]) Mark(now, x, z, targets[k], p, rng, newSerial, send);
                passes.Remove(gone[i]);
            }
            // the strip: the signal with the sea's own small wobble; unreliable, it is all wobble
            float noise = (float)(rng.NextDouble() - 0.5) * (Reliable ? 0.06f : 0.3f);
            Signal = Math.Max(0f, Math.Min(1f, (float)Math.Pow(strongest, 0.7) + noise + (Reliable ? 0f : 0.15f)));
            Trace[TraceAt] = Signal;
            TraceAt = (TraceAt + 1) % TraceLength;
        }

        private void Mark(double now, double x, double z, MagneticTarget t, Pass p, Random rng, Func<int> newSerial, Action<ContactReport> send)
        {
            p.Marked = true;
            Marks++;
            LastMark = now;
            LastTarget = t.Id;
            int serial;
            if (!serials.TryGetValue(t.Id, out serial))
            {
                serial = newSerial != null ? newSerial() : t.Id;
                serials[t.Id] = serial;
            }
            ContactReport r = new ContactReport();
            r.Kind = ReportKind.Mad;
            r.Time = now;
            r.SensorId = Id;
            r.ContactSerial = serial;
            r.Sensor = Name;
            r.SensorKind = SensorKind.Mad;
            r.SensorX = x;
            r.SensorZ = z;
            r.X = t.X + Chance.Gauss(rng) * Sigma;
            r.Z = t.Z + Chance.Gauss(rng) * Sigma;
            r.AlongSigma = Sigma;
            r.AcrossSigma = Sigma;
            r.TruthId = t.Id;
            MarkX = r.X;
            MarkZ = r.Z;
            if (send != null) send(r);
        }
    }

    // ================================================================ the sea-search radar (design 6.2)

    /// <summary>What a submerged boat shows above the water: a mast, a snorkel, or nothing.</summary>
    public class MastTarget
    {
        public int Id;
        public int Side;
        public double X, Z;
        /// <summary>A periscope, an ESM, radio or radar mast is out of the water.</summary>
        public bool Mast;
        public bool Snorkel, Radiating;
    }

    /// <summary>
    /// The sea-search mode of a radar (design 6.2): a sweep every four seconds, each with a chance of
    /// 0.2 + 0.6 (1 - r / R) of seeing an exposed mast; two sweeps of three that see it confirm it, and from then on,
    /// for as long as it stays up, every sweep reports its place.
    /// </summary>
    public class SearchRadar
    {
        public const float SweepSeconds = 4f;
        /// <summary>One sigma of a radar place, m ("within 50 m").</summary>
        public const float Sigma = 25f;

        public int Id;
        public string Name = "search radar";
        public float MastKm, SnorkelKm;
        public bool On = true;
        public int Sweeps, Confirmations;

        private class Seen
        {
            public int History;
            public bool Confirmed;
            public int Serial;
            public int Sweep;
        }

        private readonly Dictionary<int, Seen> seen = new Dictionary<int, Seen>();
        private float clock;

        /// <summary>How the sea state changes the range against a mast (4.1).</summary>
        public static float SeaFactor(int seaState)
        {
            if (seaState <= 1) return 1.25f;
            if (seaState <= 3) return 1f;
            if (seaState == 4) return 0.75f;
            if (seaState == 5) return 0.5f;
            return 0.3f;
        }

        public bool Holds(int targetId)
        {
            Seen s;
            return seen.TryGetValue(targetId, out s) && s.Confirmed;
        }

        public void Step(double now, float dt, double x, double z, int side, int seaState, IList<MastTarget> targets, Random rng, Func<int> newSerial,
                         Action<ContactReport> send)
        {
            clock += dt;
            if (clock < SweepSeconds) return;
            clock = 0f;
            if (!On || targets == null)
            {
                seen.Clear();
                return;
            }
            Sweeps++;
            float sea = SeaFactor(seaState);
            for (int i = 0; i < targets.Count; i++)
            {
                MastTarget t = targets[i];
                if (t.Side == side && side >= 0) continue;
                Seen s;
                seen.TryGetValue(t.Id, out s);
                float reach = (t.Radiating ? 2f*SnorkelKm : t.Snorkel ? SnorkelKm : t.Mast ? MastKm : 0f) * 1000f * sea;
                double dx = t.X - x, dz = t.Z - z;
                float r = (float)Math.Sqrt(dx * dx + dz * dz);
                if (reach <= 0f || r >= reach)
                {
                    // nothing above the water, or too far: what was seen is forgotten
                    if (s != null)
                    {
                        s.History = 0;
                        s.Confirmed = false;
                    }
                    continue;
                }
                if (s == null)
                {
                    s = new Seen();
                    s.Serial = newSerial != null ? newSerial() : t.Id;
                    seen[t.Id] = s;
                }
                s.Sweep = Sweeps;
                bool hit = rng.NextDouble() < 0.2 + 0.6 * (1.0 - r / reach);
                s.History = ((s.History << 1) | (hit ? 1 : 0)) & 7;
                int hits = (s.History & 1) + ((s.History >> 1) & 1) + ((s.History >> 2) & 1);
                if (!s.Confirmed && hits >= 2)
                {
                    s.Confirmed = true;
                    Confirmations++;
                }
                if (!s.Confirmed) continue;
                ContactReport rep = new ContactReport();
                rep.Kind = ReportKind.Visual;
                rep.Time = now;
                rep.SensorId = Id;
                rep.ContactSerial = s.Serial;
                rep.Sensor = Name;
                rep.SensorKind = SensorKind.Radar;
                rep.SensorX = x;
                rep.SensorZ = z;
                rep.X = t.X + Chance.Gauss(rng) * Sigma;
                rep.Z = t.Z + Chance.Gauss(rng) * Sigma;
                rep.AlongSigma = Sigma;
                rep.AcrossSigma = Sigma;
                rep.TruthId = t.Id;
                if (send != null) send(rep);
            }
            // what this sweep did not even have before it (the mast is down) has to be found anew
            foreach (Seen s in seen.Values)
                if (s.Sweep != Sweeps)
                {
                    s.History = 0;
                    s.Confirmed = false;
                }
        }
    }

    // ================================================================ one aircraft's kit

    /// <summary>
    /// The mission equipment of one anti-submarine aircraft in the air (design 12): dipping sonar, buoys, magnetic
    /// detector, sea-search radar, and the noise a hovering helicopter makes in the water under it. Plain rules; the
    /// driver tells it where the aircraft is, people and tests tell it what to do.
    /// </summary>
    public class AirKit
    {
        /// <summary>A hovering helicopter is heard under water like a source of this level (6.6: 1.5 km for a boat's bow array).</summary>
        public const float HoverLevel = 102f, HoverHeight = 40f, HoverKnots = 30f;

        public readonly int Id;
        public readonly AswKitSpec Spec;
        public readonly string Name;
        public int Side;
        public object Owner;
        public TrackPicture Picture;

        // ---- where the aircraft is: fed every frame
        public double X, Z;
        /// <summary>Above the sea, m.</summary>
        public float Height;
        public float GroundKnots, SpeedKmh, HeadingDeg;
        /// <summary>Where it is going over the ground, compass degrees (the heading while it stands still).</summary>
        public float TrackDeg;
        public float WaterDepth = float.PositiveInfinity;

        public DippingSonar Dip;
        internal float DipMountX, DipMountY, DipMountZ, DipEastMps, DipNorthMps;
        internal Content.AnglerDippingRig DipRig;
        public MadSensor Mad;
        public SearchRadar Radar;
        internal MaritimeSurfaceRadar Maritime;
        public AcousticSource Hover;

        public int BuoysLeft;
        /// <summary>
        /// How many buoys the aircraft carries when full (Core 0.0.30): what it bought with its loadout (SB packs), or the
        /// class's own outfit for an aircraft without packs (AI aircraft, a stock aircraft's rack, the standalone model).
        /// </summary>
        public int BuoyCapacity { get; private set; }
        /// <summary>Which loadout the buoys were last read from (the driver's bookkeeping; 0 = none yet).</summary>
        public int LoadStamp;
        /// <summary>No person aboard: an empty kind is replaced by one that is left instead of refusing the drop.</summary>
        public bool AutoKind;
        private int[] typedLeft, typedFull;
        /// <summary>Nothing is billed for a buoy any more: these stay 0 (kept for older displays and tests).</summary>
        public int PaidBuoys { get; private set; }
        public float LastBuoyPrice { get; private set; }

        /// <summary>The buoys are of the kinds that were bought (SB-P / SB-A / SB-T packs), not generic slots.</summary>
        public bool TypedStock { get { return typedLeft != null; } }

        /// <summary>Buoys of a kind still aboard (the generic count when the stock is not typed).</summary>
        public int Left(BuoyType type)
        {
            if (typedLeft == null) return BuoysLeft;
            int i = (int)type;
            return i >= 0 && i < typedLeft.Length ? typedLeft[i] : 0;
        }

        /// <summary>Loads what the loadout bought: so many passive, active and bathythermograph buoys, all aboard.</summary>
        public void LoadTyped(int passive, int active, int bathy)
        {
            typedFull = new int[] { Math.Max(0, passive), Math.Max(0, active), Math.Max(0, bathy) };
            typedLeft = (int[])typedFull.Clone();
            BuoyCapacity = typedFull[0] + typedFull[1] + typedFull[2];
            BuoysLeft = BuoyCapacity;
        }

        /// <summary>Generic slots of any kind (no packs): the class's outfit, all aboard.</summary>
        public void LoadGeneric(int count)
        {
            typedFull = typedLeft = null;
            BuoyCapacity = Math.Max(0, count);
            BuoysLeft = BuoyCapacity;
        }

        /// <summary>What a re-arm has to put back, by kind (generic slots are counted as <paramref name="generic"/>).</summary>
        public void Missing(out int passive, out int active, out int bathy, out int generic)
        {
            passive = active = bathy = generic = 0;
            if (typedLeft == null) { generic = Math.Max(0, BuoyCapacity - BuoysLeft); return; }
            passive = Math.Max(0, typedFull[0] - typedLeft[0]);
            active = Math.Max(0, typedFull[1] - typedLeft[1]);
            bathy = Math.Max(0, typedFull[2] - typedLeft[2]);
        }

        private static string Code(BuoyType t)
        {
            return t == BuoyType.Passive ? "P" : t == BuoyType.Active ? "A" : "T";
        }
        public BuoyType NextType = BuoyType.Passive;
        public int NextDepth;
        /// <summary>Its active buoys have been told to ping.</summary>
        public bool BuoysPinging;
        /// <summary>The last thing that happened, for the display's message line.</summary>
        public string Message = "";
        public double MessageAt = -100.0;
        /// <summary>The operator's console: the track selected for a weapon, and the range step of the plot.</summary>
        public readonly TrackDesignator Fire = new TrackDesignator();
        public int PlotRange = 2;

        public AirKit(AcousticWorld world, AswKitSpec spec, int side, string name, TrackPicture picture)
        {
            Id = world.NewId();
            Spec = spec;
            Side = side;
            Name = name;
            Picture = picture;
            Fire.Picture = picture;
            BuoyCapacity = spec.Buoys;
            BuoysLeft = spec.Buoys;
            if (spec.HasDip)
            {
                AcousticSensor s = world.AddSensor(SensorCatalogue.DippingSonar(spec.DipPassiveKm, spec.DipActiveKm), name + " dipping sonar", side, null, picture);
                s.Owner = this;
                Dip = spec.Key == "UT_Angler" ? new DippingSonar(s, DippingSonar.AnglerGroundLimitKnots) : new DippingSonar(s);
                Dip.Log = world.Log;
            }
            if (spec.Mad) Mad = new MadSensor { Id = -(1000000 + world.NewId()), Name = name + " MAD" };
            if (spec.RadarMastKm > 0f)
                Radar = new SearchRadar { Id = -(1000000 + world.NewId()), Name = name + " radar", MastKm = spec.RadarMastKm, SnorkelKm = spec.RadarSnorkelKm };
            if (spec.Helicopter)
            {
                Hover = world.AddSource(name, SourceKind.Helicopter, side);
                Hover.Owner = this;
                Hover.Level = 0f;
            }
        }

        public float NextBuoyDepth
        {
            get { return BuoyField.DepthAt(Spec.Key,NextDepth); }
        }

        public void Say(AcousticWorld world, string message)
        {
            Message = message;
            MessageAt = world != null ? world.Now : 0.0;
        }

        /// <summary>Drops the next buoy as it is set; null when there is none left or the aircraft is too high.</summary>
        public Buoy DropBuoy(AcousticWorld world, BuoyField field)
        {
            return DropBuoyForPilot(world, field, null);
        }

        internal Buoy DropBuoyForPilot(AcousticWorld world, BuoyField field, NuclearOption.Networking.Player authorizedPilot)
        {
            if (BuoysLeft <= 0)
            {
                Say(world, "NO BUOYS LEFT");
                return null;
            }
            if (world == null || field == null || Height > BuoyField.MaxDropHeight)
            {
                Say(world, "TOO HIGH FOR BUOYS");
                return null;
            }
            if ((uint)NextType > (uint)BuoyType.Bathy)
            {
                Say(world, "BUOY SERVICE UNAVAILABLE");
                return null;
            }
            if (typedLeft != null && typedLeft[(int)NextType] <= 0)
            {
                // a crew picks what is left; a person is told and picks again
                int other = -1;
                if (AutoKind)
                    for (int k = 0; k < typedLeft.Length && other < 0; k++) if (typedLeft[k] > 0) other = k;
                if (other < 0)
                {
                    Say(world, "NO SB-" + Code(NextType) + " LEFT");
                    return null;
                }
                NextType = (BuoyType)other;
            }
            NuclearOption.Networking.Player payer;
            string reason;
            if (!BuoyIssue.CanIssue(this, out payer, out reason, authorizedPilot))
            {
                Say(world, reason);
                return null;
            }
            BuoyType issuedType = NextType;
            // Core 0.0.30: the buoys were bought with the loadout (BuoyIssue.BilledOnDrop is false) - a drop only takes
            // one of them out of the chute; no money moves in the air and no funds check can stop it.
            BuoysLeft--;
            if (typedLeft != null) typedLeft[(int)issuedType]--;
            Buoy b;
            int previous = field.Dropped;
            try
            {
                b = field.Drop(world, Side, Id, issuedType, NextBuoyDepth, X, Z, Height, Picture, Spec.PersonalBuoyLimit);
            }
            finally
            {
                if (field.Dropped == previous)
                {
                    BuoysLeft++;
                    if (typedLeft != null) typedLeft[(int)issuedType]++;
                }
                else LastBuoyPrice = 0f;
            }
            if (b == null) return null;
            if (b.Type == BuoyType.Active) b.Pinging = BuoysPinging;
            Say(world, "BUOY " + b.Code + b.Number.ToString("00") + " AWAY");
            return b;
        }

        public void CommandBuoys(BuoyField field, bool ping)
        {
            BuoysPinging = ping;
            field.Command(Id, ping);
        }

        /// <summary>The aircraft has been re-armed at a base: its buoys are all there again, and a lost sonar is replaced.</summary>
        public void Refill(AcousticWorld world, bool buoys = true)
        {
            bool sonar = Dip != null && Dip.Refit();
            int p, a, t, g;
            Missing(out p, out a, out t, out g);
            bool missing = buoys && p + a + t + g > 0;
            if (!missing && !sonar) return;
            if (missing)
            {
                BuoysLeft = BuoyCapacity;
                if (typedFull != null) typedLeft = (int[])typedFull.Clone();
            }
            Say(world, "BUOYS " + BuoysLeft + (sonar ? ", SONAR REPLACED" : ""));
        }

        public void Step(AcousticWorld world, float dt, IList<MagneticTarget> hulls, IList<MastTarget> masts, Random rng)
        {
            int seaState = world.Sea.SeaStateAt(X,Z);
            if (Dip != null)
            {
                DipState before = Dip.State;
                Dip.Step(dt, X + DipMountX, Z + DipMountZ, HeadingDeg, Height + DipMountY,
                         GroundKnots, WaterDepth, seaState, DipEastMps, DipNorthMps,
                         !DipRig || !DipRig.Ready || DipRig.HatchFraction>=1f, DipRig ? DipRig.GuideLength : 0f);
                if (Dip.State != before)
                {
                    if (Dip.State == DipState.Lost) Say(world, "SONAR LOST");
                    else if (Dip.State == DipState.Wet) Say(world, "SONAR AT " + Dip.Depth.ToString("0") + " M");
                    else if (Dip.State == DipState.Stowed) Say(world, "SONAR STOWED");
                }
            }
            if (Hover != null)
            {
                Hover.X = X;
                Hover.Z = Z;
                Hover.Depth = 0f;
                Hover.HeadingDeg = HeadingDeg;
                Hover.SpeedKnots = GroundKnots;
                Hover.Level = Height <= HoverHeight && GroundKnots <= HoverKnots ? HoverLevel : 0f;
            }
            Wire(world);
            if (Mad != null)
            {
                int marks = Mad.Marks;
                Mad.Step(world.Now, dt, X, Z, Height, SpeedKmh, Side, hulls, rng, serials, sender);
                if (Mad.Marks != marks) Say(world, "MAD MARK");
            }
            if (Radar != null && ReferenceEquals(Maritime, null))
            {
                int held = Radar.Confirmations;
                Radar.Step(world.Now, dt, X, Z, Side, seaState, masts, rng, serials, sender);
                if (Radar.Confirmations != held) Say(world, "RADAR MAST");
            }
        }

        // (made once: a new delegate every frame would be litter)
        private Action<ContactReport> sender;
        private Func<int> serials;
        private AcousticWorld senderWorld;

        private void Wire(AcousticWorld world)
        {
            if (sender != null && senderWorld == world) return;
            senderWorld = world;
            sender = delegate(ContactReport r) { world.Submit(r, Picture); };
            serials = world.NewSerial;
        }

        /// <summary>The aircraft is gone: its sonar and its noise leave the water. Its buoys stay.</summary>
        public void Remove(AcousticWorld world)
        {
            if (Dip != null) world.Remove(Dip.Sensor);
            if (Hover != null) world.Remove(Hover);
        }
    }
}
