using System;
using System.Collections.Generic;
using Undertow.Ocean;
using Undertow.Tracks;

namespace Undertow.Acoustics
{
    public enum SourceKind
    {
        Unknown,
        ConventionalSubmarine,
        NuclearSubmarine,
        SurfaceShip,
        Torpedo,
        Decoy,
        Biologic,
        Helicopter,
        Buoy, Aircraft, Submarine
    }

    /// <summary>The water the sound travels through (design 4.1).</summary>
    public interface ISea
    {
        /// <summary>Water depth at a place, m; infinity where nothing is known (counts as deep).</summary>
        float WaterDepth(double x, double z);
        /// <summary>0..6.</summary>
        int SeaState { get; }
        /// <summary>Depth of the layer, m; 0 = none.</summary>
        float LayerDepth { get; }
    }

    internal interface IGriddedSea
    {
        BathymetryGrid Grid { get; }
    }

    public interface IRegionalSea : ISea
    {
        int SeaStateAt(double x, double z);
        float LayerDepthAt(double x, double z);
    }

    public static class LocalWater
    {
        public static int SeaStateAt(this ISea sea, double x, double z)
        {
            var regional = sea as IRegionalSea;
            return regional != null ? regional.SeaStateAt(x,z) : sea != null ? sea.SeaState : 3;
        }

        public static float LayerDepthAt(this ISea sea, double x, double z)
        {
            var regional = sea as IRegionalSea;
            return regional != null ? regional.LayerDepthAt(x,z) : sea != null ? sea.LayerDepth : 0f;
        }
    }

    /// <summary>A sea of one depth: tests and the simulator without a map.</summary>
    public class FlatSea : ISea
    {
        public float Depth = 2000f;
        public int State = 3;
        public float Layer;

        public float WaterDepth(double x, double z)
        {
            return Depth;
        }

        public int SeaState
        {
            get { return State; }
        }

        public float LayerDepth
        {
            get { return Layer; }
        }
    }

    /// <summary>A short, loud event (4.2): a tube fired, a missile leaving the water, tanks being blown.</summary>
    public class Transient
    {
        public double Start;
        public float Seconds;
        /// <summary>What it adds to the level while it lasts, dB.</summary>
        public float Delta;
        /// <summary>A weapon was launched: it counts for the classification of whoever is found there (5.4).</summary>
        public bool Launch;
        public string What;
    }

    /// <summary>Something that makes noise in the water, or returns a ping.</summary>
    public class AcousticSource
    {
        internal int FrameIndex;
        public int Id;
        public string Name;
        public SourceKind Kind;
        /// <summary>Whose it is; -1 = nobody's.</summary>
        public int Side = -1;
        /// <summary>Global metres: x east, z north.</summary>
        public double X, Z;
        /// <summary>Metres under the surface.</summary>
        public float Depth;
        public float SpeedKnots, HeadingDeg;
        /// <summary>AS now, states included, dB; 0 = makes no sound.</summary>
        public float Level;
        /// <summary>AS in the torpedo band, dB; 0 = none.</summary>
        public float LevelHf;
        /// <summary>How well it returns a ping (4.3); 0 = gives no echo.</summary>
        public float TargetSize;
        internal Boss.K99BScreen Screen;
        public bool Alive = true;
        /// <summary>The sound's signature; 0 = its own (a decoy carries its boat's).</summary>
        public int Fingerprint;
        /// <summary>The unit or thing behind it.</summary>
        public object Owner;
        public readonly List<Transient> Transients = new List<Transient>();

        public int Print
        {
            get { return Fingerprint != 0 ? Fingerprint : Id; }
        }

        /// <summary>The level with what the transients add right now.</summary>
        public float LevelAt(double now)
        {
            float add = 0f;
            for (int i = 0; i < Transients.Count; i++)
            {
                Transient t = Transients[i];
                if (now >= t.Start && now <= t.Start + t.Seconds && t.Delta > add) add = t.Delta;
            }
            return Level > 0f ? Level + add : 0f;
        }
    }

    /// <summary>One source on one channel of one sensor: the trace on the display, before and after it becomes a contact.</summary>
    public class SensorContact
    {
        public AcousticSource Source;
        public AcousticSensor Pinger;
        /// <summary>0 = passive, 1 = passive in the torpedo band, 2 = echoes, 3 = somebody's pings.</summary>
        public int Channel;
        public int Serial;
        /// <summary>Evidence gathered (4.4); a bearing is reported each time it reaches 1.</summary>
        public float Evidence;
        public bool Held;
        public double HeldSince, LastHeard;
        /// <summary>Seconds spent further away than 1.1 times the range; the contact is lost at 30.</summary>
        public float Outside;
        public float TrackingSeconds;
        /// <summary>The truth, for the debug view: distance and what the range was at the last look.</summary>
        public float Range, DetectionRange;
        public float HeadingAtStart, Turned;
        public bool SideKnown;
        public double NextMotion;
        public int Reports;
        internal float Solution, RangeError = .45f, Bias;
        internal double NextEstimate;
    }

    /// <summary>One sensor in the water (4.3), on a ship, a boat, a cable or by itself.</summary>
    public class AcousticSensor
    {
        public int Id;
        public string Name;
        public SensorSpec Spec;
        public int Side = -1;
        public double X, Z;
        public float Depth, SpeedKnots, HeadingDeg;
        /// <summary>The passive channels are manned.</summary>
        public bool Listening = true;
        /// <summary>It pings. Only people and tests switch this on: a boat under AI never pings.</summary>
        public bool Pinging;
        /// <summary>In the water and in one piece.</summary>
        public bool Working = true;
        /// <summary>The source it rides on: it does not hear its own carrier.</summary>
        public AcousticSource Carrier;
        /// <summary>Whose picture its reports go to.</summary>
        public TrackPicture Picture;
        /// <summary>Seconds between two looks (design 18.3: 1 to 4 Hz, staggered).</summary>
        internal double OverloadUntil;
        public float Period = 0.5f;
        public object Owner;
        public readonly Dictionary<long, SensorContact> Contacts = new Dictionary<long, SensorContact>();
        public int Pings;
        public float EchoRadialKnots = float.NaN;
        internal double NextLook, LastLook, NextPing;
    }

    /// <summary>
    /// Who hears whom (design 4.4, module "AcousticWorld" of 18.3): sources and sensors, the three ranges, evidence
    /// gathering, pings and their interception. Runs on the server. It knows nothing of the game: the driver feeds it
    /// the units' places and noise, tests feed it what they like, and its reports go to the sensors' pictures.
    /// </summary>
    public class AcousticWorld
    {
        public readonly List<AcousticSource> Sources = new List<AcousticSource>();
        public readonly List<AcousticSensor> Sensors = new List<AcousticSensor>();
        public ISea Sea = new FlatSea();
        public double Now;
        /// <summary>Sensors report the sources of their own side too (off: friends are known by other means).</summary>
        public bool HearOwnSide;
        /// <summary>Events in words, for tests and the debug log.</summary>
        public Action<string> Log;
        /// <summary>Every report made, before it goes to its picture.</summary>
        public Action<ContactReport> Reported;
        internal Action<int> CountermeasureRemoved;
        public Action<AcousticSensor> PingEmitted;
        /// <summary>Sensor-source pairs worked out since the start: the cost of 18.8.</summary>
        public long PairsEvaluated;
        public int ReportsMade;
        /// <summary>Calibration: the slow random factor of 4.4 stays at 1.</summary>
        public bool NoSlowFactor;

        /// <summary>How far a line array's carrier must have turned before it knows the side of a contact, degrees.</summary>
        public const float SideTurn = 20f;
        /// <summary>Target motion analysis (5.2): three minutes of unbroken passive tracking and one own turn of 30 degrees.</summary>
        public const float MotionSeconds = 180f, MotionTurn = 30f, MotionEvery = 60f;
        /// <summary>What a motion solution is worth, one sigma: range 7.5%, course 10 degrees, speed 15%.</summary>
        public const float MotionRangeError = 0.075f, MotionCourseError = 10f, MotionSpeedError = 0.15f;

        private readonly Random rng;
        private int nextId = 1, nextSerial = 1;

        public AcousticWorld(int seed)
        {
            rng = new Random(seed);
        }

        // ---------------------------------------------------------------- who is in the water

        /// <summary>A number nobody else in this world has: for reporters that are not sonars (a magnetic detector, a radar).</summary>
        public int NewId()
        {
            return nextId++;
        }

        /// <summary>A contact number for such a reporter's display.</summary>
        public int NewSerial()
        {
            return nextSerial++;
        }

        /// <summary>A report that no sonar made (magnetic, radar, visual) goes the way the sonars' reports go.</summary>
        public void Submit(ContactReport report, TrackPicture picture)
        {
            if (report == null) return;
            if (report.Kind != ReportKind.Lost) ReportsMade++;
            if (Reported != null) Reported(report);
            if (picture != null) picture.Accept(report);
        }

        public AcousticSource AddSource(string name, SourceKind kind, int side)
        {
            AcousticSource s = new AcousticSource { Id = nextId++, Name = name, Kind = kind, Side = side };
            Sources.Add(s);
            return s;
        }

        public AcousticSensor AddSensor(SensorSpec spec, string name, int side, AcousticSource carrier, TrackPicture picture)
        {
            AcousticSensor s = new AcousticSensor { Id = nextId++, Name = name, Spec = spec, Side = side, Carrier = carrier, Picture = picture };
            // the sensors take their looks one after the other, not all in one frame
            s.LastLook = Now;
            s.NextLook = Now + s.Period * ((s.Id * 5) % 8 + 1) / 8.0;
            s.NextPing = Now + 1.0;
            Sensors.Add(s);
            return s;
        }

        public void Remove(AcousticSource source)
        {
            if (source == null || !Sources.Remove(source)) return;
            for (int i = 0; i < Sensors.Count; i++) Forget(Sensors[i], source);
            if (CountermeasureRemoved!=null && Tracks.Track.Transient(source.Kind,source.Name))
                CountermeasureRemoved(source.Id);
        }

        public void Remove(AcousticSensor sensor)
        {
            if (sensor == null || !Sensors.Remove(sensor)) return;
            DropAll(sensor);
            for (int i = 0; i < Sensors.Count; i++)
            {
                SensorContact c;
                long key = -(long)sensor.Id;
                if (Sensors[i].Contacts.TryGetValue(key, out c))
                {
                    if (c.Held) Lose(Sensors[i], c);
                    Sensors[i].Contacts.Remove(key);
                }
            }
        }

        /// <summary>A loud moment of a source, from now on for so many seconds.</summary>
        public void Emit(AcousticSource source, float delta, float seconds, bool launch, string what)
        {
            if (source == null) return;
            source.Transients.Add(new Transient { Start = Now, Seconds = seconds, Delta = delta, Launch = launch, What = what });
            Say(source.Name + ": transient '" + what + "' (+" + delta.ToString("0") + " dB for " + seconds.ToString("0") + " s)");
        }

        private void Forget(AcousticSensor sensor, AcousticSource source)
        {
            for (int ch = 0; ch <= 2; ch++)
            {
                long key = Key(source, ch);
                SensorContact c;
                if (!sensor.Contacts.TryGetValue(key, out c)) continue;
                if (c.Held) Lose(sensor, c);
                sensor.Contacts.Remove(key);
            }
        }

        private void DropAll(AcousticSensor sensor)
        {
            foreach (SensorContact c in sensor.Contacts.Values)
                if (c.Held) Lose(sensor, c);
            sensor.Contacts.Clear();
        }

        private static long Key(AcousticSource source, int channel)
        {
            return (long)source.Id * 4 + channel;
        }

        // ---------------------------------------------------------------- time

        /// <summary>Moves the world on by dt seconds: every sensor whose turn has come takes its look, pingers ping.</summary>
        internal void Overload(AcousticSensor sensor,float seconds)
        {
            if(seconds<=0) return;
            sensor.OverloadUntil=Math.Max(sensor.OverloadUntil,Now+seconds);
            DropAll(sensor);
        }
        // Rebuild once per acoustic frame. Bucket links use indices, so moving and
        // expired sources leave no references behind and do not create per-cell lists.
        readonly Dictionary<long,int> heads=new Dictionary<long,int>(256);
        readonly List<int> links=new List<int>(256);
        readonly List<int> nearby=new List<int>(256);
        readonly HashSet<int> included=new HashSet<int>();
        const double Bucket=5000;
        static long Cell(int x,int z) {return ((long)x<<32)|(uint)z;}
        void IndexSources()
        {
            heads.Clear();links.Clear();
            for(int i=0;i<Sources.Count;i++)
            {
                var p=Sources[i];
                long key=Cell((int)Math.Floor(p.X/Bucket),(int)Math.Floor(p.Z/Bucket));
                int head;
                links.Add(heads.TryGetValue(key,out head)?head:-1);
                heads[key]=i;
                p.FrameIndex=i;
            }
        }
        void Query(AcousticSensor s,double r,bool passive)
        {
            nearby.Clear();included.Clear();
            if(Sources.Count<32 || r>100000)
            {
                for(int i=0;i<Sources.Count;i++) nearby.Add(i);
                return;
            }
            int x0=(int)Math.Floor((s.X-r)/Bucket),x1=(int)Math.Floor((s.X+r)/Bucket);
            int z0=(int)Math.Floor((s.Z-r)/Bucket),z1=(int)Math.Floor((s.Z+r)/Bucket);
            for(int x=x0;x<=x1;x++) for(int z=z0;z<=z1;z++)
            {
                int i;
                if(!heads.TryGetValue(Cell(x,z),out i)) continue;
                for(;i>=0;i=links[i]) {nearby.Add(i);if(passive) included.Add(i);}
            }
            // Continue the ordinary evidence decay for tracks now outside the grid query.
            if(passive) foreach(var c in s.Contacts.Values)
                if(c.Channel<2 && c.Source!=null && included.Add(c.Source.FrameIndex)) nearby.Add(c.Source.FrameIndex);
        }
        public void Step(float dt)
        {
            Now += dt;
            IndexSources();
            for (int i = 0; i < Sensors.Count; i++)
            {
                AcousticSensor s = Sensors[i];
                if (Now<s.OverloadUntil) {s.LastLook=Now;continue;}
                if (Now >= s.NextLook)
                {
                    float since = (float)(Now - s.LastLook);
                    Look(s, since);
                    s.LastLook = Now;
                    s.NextLook += s.Period;
                    if (s.NextLook <= Now) s.NextLook = Now + s.Period;
                }
                if (s.Pinging && s.Working && s.Spec.Active && Now >= s.NextPing)
                {
                    s.NextPing = Now + Math.Max(1f, s.Spec.PingSeconds);
                    Ping(s);
                    if (PingEmitted != null) PingEmitted(s);
                }
            }
            for (int i = 0; i < Sources.Count; i++)
            {
                List<Transient> ts = Sources[i].Transients;
                for (int k = ts.Count - 1; k >= 0; k--)
                    if (Now > ts[k].Start + ts[k].Seconds + 5.0) ts.RemoveAt(k);
            }
        }

        // ---------------------------------------------------------------- listening

        public static float BathymetricShadowFactor(ISea sea, double x0, double z0, float d0, double x1, double z1, float d1)
        {
            float start = sea.WaterDepth(x0,z0), end = sea.WaterDepth(x1,z1);
            if (float.IsInfinity(start) || float.IsInfinity(end)) return 1f;
            if (start <= 0f || end <= 0f) return 0f;
            double dx = x1-x0, dz = z1-z0;
            var gridded=sea as IGriddedSea;
            var grid=gridded==null ? null : gridded.Grid;
            if (grid!=null && grid.CrossesLand(x0,z0,x1,z1)) return 0f;
            int count=Math.Max(2,(int)Math.Ceiling(Math.Sqrt(dx*dx+dz*dz)/250.0));
            // Taper the clearance to the available water at each endpoint. A flat
            // shallow bottom under a receiver is not an intervening ridge.
            double clearance0=Math.Min(start,d0+15f), clearance1=Math.Min(end,d1+15f);
            float factor = 1f;
            for (int i=1; i<count; i++)
            {
                double t = (double)i/count;
                float bottom = sea.WaterDepth(x0+t*dx,z0+t*dz);
                if (bottom <= 0f) return 0f;
                if (bottom < clearance0+t*(clearance1-clearance0)) factor = .35f;
            }
            return factor;
        }

        /// <summary>
        /// From how far this sensor hears this source right now, m: the better of its low-frequency and torpedo-band
        /// channels with everything Look() weighs (zone, sea state, layer, own noise, blind sectors, the slow factor)
        /// and the seabed between them. 0 = it cannot. Asks only; gathers nothing and reports nothing.
        /// </summary>
        public float HearingRange(AcousticSensor s, AcousticSource src)
        {
            if (s == null || src == null || s.Spec == null || Now<s.OverloadUntil || !s.Working || !s.Listening || !src.Alive || src == s.Carrier) return 0f;
            SensorSpec spec = s.Spec;
            if (!spec.Passive && !spec.TorpedoBand) return 0f;
            double dx = src.X - s.X, dz = src.Z - s.Z;
            float r = (float)Math.Sqrt(dx * dx + dz * dz);
            if (r > spec.CapKm * 1000f) return 0f;
            float waterHere = Sea.WaterDepth(s.X, s.Z), waterThere = Sea.WaterDepth(src.X, src.Z);
            float zone = Math.Min(AcousticModel.ZonePassive(WaterColumn.ZoneOf(waterHere)), AcousticModel.ZonePassive(WaterColumn.ZoneOf(waterThere)));
            float sea = AcousticModel.SeaStatePassive(Sea.SeaStateAt(s.X, s.Z));
            bool cross = AcousticModel.CrossLayer(Sea.LayerDepthAt(s.X, s.Z), s.Depth, waterHere, src.Depth, waterThere);
            float slow = NoSlowFactor ? 1f : AcousticModel.SlowFactor(s.Id * 7919 + src.Id * 104729, Now);
            bool blind = AcousticModel.Blind(AcousticModel.Delta(s.HeadingDeg, AcousticModel.Bearing(s.X, s.Z, src.X, src.Z)), spec.BlindAheadDeg, spec.BlindAsternDeg);
            float best = 0f;
            if (spec.Passive && src.Level > 0f && !blind)
                best = AcousticModel.PassiveRange(spec.PassiveKm, src.LevelAt(Now), zone, sea, AcousticModel.LayerFactor(cross, false),
                                                  ReceiverFactor(s, spec.SpeedLimitKnots), slow, spec.CapKm);
            if (spec.TorpedoBand && src.LevelHf > 0f)
            {
                float self = ReceiverFactor(s, spec.SpeedLimitHfKnots), lay = AcousticModel.LayerFactor(cross, true);
                if (!blind && spec.HfKm > 0f) best = Math.Max(best, AcousticModel.PassiveRange(spec.HfKm, src.LevelHf, zone, sea, lay, self, slow, spec.CapKm));
                if (spec.NearWarningKm > 0f) best = Math.Max(best, AcousticModel.PassiveRange(spec.NearWarningKm, src.LevelHf, zone, sea, lay, self, slow, spec.CapKm));
            }
            if (best <= 0f) return 0f;
            return best * BathymetricShadowFactor(Sea, s.X, s.Z, s.Depth, src.X, src.Z, src.Depth);
        }

        /// <summary>Some working sensor of this side hears the source at this moment.</summary>
        public bool HeardBy(int side, AcousticSource src)
        {
            return HeardBy(side, src, Sensors);
        }

        internal bool HeardBy(int side, AcousticSource src, List<AcousticSensor> receivers)
        {
            if (src == null || side < 0) return false;
            for (int i = 0; i < receivers.Count; i++)
            {
                AcousticSensor s = receivers[i];
                if (s.Side != side) continue;
                double dx = src.X - s.X, dz = src.Z - s.Z;
                double cap=s.Spec.CapKm*1000;
                if(dx*dx+dz*dz>cap*cap) continue;
                float range = HearingRange(s, src);
                if (range <= 0f) continue;
                if (dx * dx + dz * dz < (double)range * range) return true;
            }
            return false;
        }

        private static float ReceiverFactor(AcousticSensor sensor, float limit)
        {
            return sensor.Spec.Kind == SensorKind.DippingSonar
                ? AcousticModel.DipFactor(sensor.SpeedKnots * AcousticModel.KnotsToMps * 3.6f)
                : AcousticModel.SelfNoise(sensor.SpeedKnots,limit);
        }

        private readonly List<long> stale = new List<long>();

        private void Look(AcousticSensor s, float dt)
        {
            SensorSpec spec = s.Spec;
            if (!s.Working)
            {
                if (s.Contacts.Count > 0) DropAll(s);
                return;
            }
            bool lf = spec.Passive && s.Listening, hf = spec.TorpedoBand && s.Listening;
            float waterHere = Sea.WaterDepth(s.X, s.Z);
            float zoneHere = AcousticModel.ZonePassive(WaterColumn.ZoneOf(waterHere));
            float sea = AcousticModel.SeaStatePassive(Sea.SeaStateAt(s.X,s.Z));
            float layer = Sea.LayerDepthAt(s.X,s.Z);
            float cap = spec.CapKm * 1000f;

            if (spec.Passive || spec.TorpedoBand)
            {
                // nothing is heard past the sensor's cap: most pairs of a large sea end at this one comparison
                double reach = cap * 1.25, reach2 = reach * reach;
                bool holdsAny = s.Contacts.Count > 0;
                Query(s,reach,true);
                for (int i = 0; i < nearby.Count; i++)
                {
                    AcousticSource src = Sources[nearby[i]];
                    if (src == s.Carrier) continue;
                    if (src.Side == s.Side && s.Side >= 0 && !HearOwnSide) continue;
                    double dx = src.X - s.X, dz = src.Z - s.Z, r2 = dx * dx + dz * dz;
                    if (r2 > reach2 && !holdsAny) continue;
                    bool known = holdsAny && (s.Contacts.ContainsKey(Key(src, 0)) || s.Contacts.ContainsKey(Key(src, 1)));
                    if (r2 > reach2 && !known) continue;
                    bool hearsLf = lf && src.Alive && src.Level > 0f, hearsHf = hf && src.Alive && src.LevelHf > 0f;
                    if (!hearsLf && !hearsHf && !known) continue;
                    float r = (float)Math.Sqrt(r2);
                    PairsEvaluated++;
                    float bearing = AcousticModel.Bearing(s.X, s.Z, src.X, src.Z);
                    bool blind = AcousticModel.Blind(AcousticModel.Delta(s.HeadingDeg, bearing), spec.BlindAheadDeg, spec.BlindAsternDeg);
                    float waterThere = Sea.WaterDepth(src.X, src.Z);
                    float zone = Math.Min(zoneHere, AcousticModel.ZonePassive(WaterColumn.ZoneOf(waterThere)));
                    bool cross = AcousticModel.CrossLayer(layer, s.Depth, waterHere, src.Depth, waterThere);
                    float slow = NoSlowFactor ? 1f : AcousticModel.SlowFactor(s.Id * 7919 + src.Id * 104729, Now);

                    float shadow = r <= cap ? BathymetricShadowFactor(Sea,s.X,s.Z,s.Depth,src.X,src.Z,src.Depth) : 0f;
                    if (spec.Passive)
                    {
                        float level = src.LevelAt(Now);
                        float range = hearsLf && !blind
                            ? AcousticModel.PassiveRange(spec.PassiveKm, level, zone, sea, AcousticModel.LayerFactor(cross, false),
                                                         ReceiverFactor(s, spec.SpeedLimitKnots), slow, spec.CapKm)
                            : 0f;
                        range *= shadow;
                        if (hearsLf) Transients(s, src, r, range, bearing);
                        Gather(s, src, 0, r, range, bearing, dt);
                    }
                    if (spec.TorpedoBand)
                    {
                        float range = 0f;
                        if (hearsHf)
                        {
                            float self = ReceiverFactor(s, spec.SpeedLimitHfKnots), lay = AcousticModel.LayerFactor(cross, true);
                            if (!blind && spec.HfKm > 0f) range = AcousticModel.PassiveRange(spec.HfKm, src.LevelHf, zone, sea, lay, self, slow, spec.CapKm);
                            if (spec.NearWarningKm > 0f)
                                range = Math.Max(range, AcousticModel.PassiveRange(spec.NearWarningKm, src.LevelHf, zone, sea, lay, self, slow, spec.CapKm));
                        }
                        Gather(s, src, 1, r, range * shadow, bearing, dt);
                    }
                }
            }

            // echoes and pings that have stopped coming
            stale.Clear();
            foreach (KeyValuePair<long, SensorContact> kv in s.Contacts)
            {
                SensorContact c = kv.Value;
                if (c.Channel < 2) continue;
                c.TrackingSeconds += dt;
                float patience = c.Channel == 2 ? 5f * Math.Max(1f, spec.PingSeconds) : 60f;
                if (Now - c.LastHeard > patience) stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++)
            {
                SensorContact c = s.Contacts[stale[i]];
                if (c.Held) Lose(s, c);
                s.Contacts.Remove(stale[i]);
            }
        }

        /// <summary>Evidence of one source on one passive channel (4.4), and what comes of it.</summary>
        private void Gather(AcousticSensor s, AcousticSource src, int channel, float r, float range, float bearing, float dt)
        {
            long key = Key(src, channel);
            SensorContact c;
            if (!s.Contacts.TryGetValue(key, out c))
            {
                if (range <= 0f || r >= range) return;
                c = new SensorContact { Source = src, Channel = channel, HeadingAtStart = s.HeadingDeg, SideKnown = !s.Spec.Ambiguous };
                s.Contacts[key] = c;
            }
            c.Range = r;
            c.DetectionRange = range;
            float rate = AcousticModel.EvidenceRate(r, range);
            if (rate > 0f)
            {
                c.Evidence += rate * dt;
                c.Outside = 0f;
                c.LastHeard = Now;
            }
            else
            {
                c.Evidence = Math.Max(0f, c.Evidence + rate * dt);
                if (r > 1.1f * range) c.Outside += dt;
                else c.Outside = 0f;
            }
            float turned = Math.Abs(AcousticModel.Delta(c.HeadingAtStart, s.HeadingDeg));
            if (turned > c.Turned) c.Turned = turned;
            if (!c.SideKnown && c.Turned >= SideTurn) c.SideKnown = true;
            if (c.Held) c.TrackingSeconds += dt;

            if (c.Evidence >= 1f)
            {
                c.Evidence -= 1f;
                if (c.Evidence > 1f) c.Evidence = 1f;
                if (!c.Held)
                {
                    c.Held = true;
                    c.HeldSince = Now;
                    c.Serial = nextSerial++;
                    c.Bias = rng.NextDouble() < .5 ? -1f : 1f;
                    Say(s.Name + " holds " + src.Name + (channel == 1 ? " (torpedo band)" : "") + " at " + (r / 1000f).ToString("0.0") + " km of " +
                        (range / 1000f).ToString("0.0") + " km");
                }
                ReportBearing(s, src, c, r, range, bearing);
            }
            if (c.Held && channel == 0 && rate > 0f)
            {
                float snr = range / Math.Max(100f,r) - 1f;
                float decay = snr < .5f ? .96f : snr < 1.5f ? .90f : .80f;
                float gain = snr < .5f ? 1.5f : snr < 1.5f ? 4f : 8f;
                Track fused = s.Picture != null ? s.Picture.TrackOf(s.Id,c.Serial) : null;
                float elapsed = c.Turned >= SideTurn || (fused != null && Now-fused.LastCrossing < 12.0) ? dt*1.5f : dt;
                c.RangeError *= (float)Math.Pow(decay,elapsed);
                c.Solution = Math.Min(100f,c.Solution + gain*elapsed);
                if (Now >= c.NextEstimate)
                {
                    c.NextEstimate = Now+1.0;
                    if (c.Solution >= 40f) ReportMotion(s,src,c,r,range,bearing);
                    else if (Now>c.HeldSince) ReportBearing(s,src,c,r,range,bearing);
                }
            }
            if (c.Held && c.Outside >= 30f)
            {
                Lose(s, c);
                s.Contacts.Remove(key);
            }
            else if (!c.Held && c.Evidence <= 0f && rate <= 0f) s.Contacts.Remove(key);
        }

        /// <summary>
        /// A transient that began since this sensor's last look (4.4): no gathering, one roll of 1 - r/R, and if it is
        /// heard a bearing with a rough range, which the picture keeps as an area stretched along the bearing.
        /// </summary>
        private void Transients(AcousticSensor s, AcousticSource src, float r, float range, float bearing)
        {
            for (int i = 0; i < src.Transients.Count; i++)
            {
                Transient t = src.Transients[i];
                // "began since the last look": one that began at the very moment of that look was not there yet to be heard
                if (t.Start < s.LastLook || t.Start > Now) continue;
                if (range <= 0f || r >= range) continue;
                if (rng.NextDouble() >= 1.0 - r / range) continue;
                float sigma = AcousticModel.BearingSigma(s.Spec.SigmaDeg, r, range);
                float measured = AcousticModel.Wrap(bearing + Gauss() * sigma);
                float guess = Math.Max(500f, r * (1f + Gauss() * 0.25f));
                float along = Math.Max(3000f, Math.Min(8000f, 0.5f * guess));
                float across = Math.Max(500f, Math.Min(along, guess * (float)Math.Tan(2.0 * sigma * Math.PI / 180.0)));
                SensorContact held;
                s.Contacts.TryGetValue(Key(src, 0), out held);
                ContactReport rep = Blank(s, ReportKind.AreaCue, src);
                // a trace of its own on the display, unless the sensor already holds the boat that made the noise
                rep.ContactSerial = held != null && held.Held ? held.Serial : nextSerial++;
                rep.Fingerprint = held != null && held.Held ? src.Print : 0;
                rep.BearingDeg = measured;
                rep.SigmaDeg = sigma;
                rep.AxisDeg = measured;
                rep.RangeM = guess;
                rep.X = s.X + Math.Sin(measured * Math.PI / 180.0) * guess;
                rep.Z = s.Z + Math.Cos(measured * Math.PI / 180.0) * guess;
                rep.AlongSigma = along / 2f;
                rep.AcrossSigma = across / 2f;
                rep.Launch = t.Launch;
                Say(s.Name + " hears the transient '" + t.What + "' of " + src.Name + " at " + (r / 1000f).ToString("0.0") + " km");
                Send(s, rep);
            }
        }

        private void ReportBearing(AcousticSensor s, AcousticSource src, SensorContact c, float r, float range, float bearing)
        {
            float sigma = AcousticModel.BearingSigma(s.Spec.SigmaDeg, r, range);
            float measured = AcousticModel.Wrap(bearing + Gauss() * sigma);
            ContactReport rep = Blank(s, ReportKind.Bearing, src);
            rep.ContactSerial = c.Serial;
            rep.BearingDeg = measured;
            if (!c.SideKnown) rep.MirrorDeg = AcousticModel.Wrap(2f * s.HeadingDeg - measured);
            rep.SigmaDeg = sigma;
            rep.MaxRange = s.Spec.CapKm * 1000f;
            rep.SensorTag = PassiveTag(s);
            rep.SolutionPct = c.Channel == 0 ? c.Solution : 0f;
            rep.TorpedoBand = c.Channel == 1;
            rep.TrackingSeconds = c.TrackingSeconds;
            rep.Fingerprint = src.Print;
            // a torpedo is known for what it is at once; a hull takes a minute of listening (5.4)
            rep.Heard = c.Channel == 1 ? SourceKind.Torpedo : c.TrackingSeconds >= 60f ? src.Kind : SourceKind.Unknown;
            c.Reports++;
            Send(s, rep);
        }

        private void ReportMotion(AcousticSensor s, AcousticSource src, SensorContact c, float r, float range, float bearing)
        {
            float sigma = Math.Max(.15f,AcousticModel.BearingSigma(s.Spec.SigmaDeg,r,range)*c.RangeError/.45f);
            float measured = AcousticModel.Wrap(bearing + Gauss() * sigma);
            float guess = Math.Max(1f,r * (1f+c.Bias*c.RangeError));
            ContactReport rep = Blank(s, ReportKind.Motion, src);
            rep.ContactSerial = c.Serial;
            rep.BearingDeg = measured;
            rep.SigmaDeg = sigma;
            rep.MaxRange = s.Spec.CapKm * 1000f;
            rep.AxisDeg = measured;
            rep.RangeM = guess;
            rep.X = s.X + Math.Sin(measured * Math.PI / 180.0) * guess;
            rep.Z = s.Z + Math.Cos(measured * Math.PI / 180.0) * guess;
            rep.AlongSigma = Math.Max(20f,r*c.RangeError);
            rep.AcrossSigma = Math.Max(50f, r * sigma * (float)(Math.PI / 180.0));
            rep.SolutionPct = c.Solution;
            rep.SensorTag = PassiveTag(s);
            if (c.Solution >= 70f) Identify(rep,src,s.Side,c.Solution >= 90f);
            rep.TrackingSeconds = c.TrackingSeconds;
            rep.Fingerprint = src.Print;
            rep.Heard = c.Solution >= 70f ? src.Kind : BroadClass(src.Kind);
            Send(s, rep);
        }

        private static SourceKind BroadClass(SourceKind kind)
        {
            return kind==SourceKind.NuclearSubmarine || kind==SourceKind.ConventionalSubmarine ? SourceKind.Submarine : kind;
        }

        private static void Identify(ContactReport report, AcousticSource target, int side, bool motion)
        {
            report.IdentifiedName = target.Name;
            report.Iff = target.Side < 0 ? TrackIff.Neutral : target.Side == side ? TrackIff.Friendly : TrackIff.Hostile;
            if (!motion) return;
            report.CourseDeg = target.HeadingDeg;
            report.SpeedKnots = Math.Abs(target.SpeedKnots);
        }

        private void Lose(AcousticSensor s, SensorContact c)
        {
            c.Held = false;
            ContactReport rep = Blank(s, ReportKind.Lost, c.Source);
            rep.ContactSerial = c.Serial;
            Say(s.Name + " loses " + (c.Source != null ? c.Source.Name : c.Pinger != null ? "the pings of " + c.Pinger.Name : "a contact") + " after " +
                c.TrackingSeconds.ToString("0") + " s");
            Send(s, rep);
        }

        // ---------------------------------------------------------------- pinging

        /// <summary>One ping (4.4): echoes by chance, and everybody with an intercept receiver in reach hears it.</summary>
        private void Ping(AcousticSensor s)
        {
            SensorSpec spec = s.Spec;
            s.Pings++;
            s.EchoRadialKnots = float.NaN;
            float waterHere = Sea.WaterDepth(s.X, s.Z);
            WaterZone zoneHere = WaterColumn.ZoneOf(waterHere);
            float sea = AcousticModel.SeaStatePassive(Sea.SeaStateAt(s.X,s.Z));
            float layer = Sea.LayerDepthAt(s.X,s.Z);
            bool deaf = ReceiverFactor(s, spec.SpeedLimitKnots) <= 0f;

            if(!deaf) Query(s,spec.ActiveCap*1000,false);
            for (int i = 0; i < nearby.Count && !deaf; i++)
            {
                AcousticSource src = Sources[nearby[i]];
                if (!src.Alive || src == s.Carrier || src.TargetSize <= 0f) continue;
                if (src.Side == s.Side && s.Side >= 0 && !HearOwnSide) continue;
                double dx = src.X - s.X, dz = src.Z - s.Z;
                float r = (float)Math.Sqrt(dx * dx + dz * dz);
                if (r > spec.ActiveCap * 1000f) continue;
                PairsEvaluated++;
                float bearing = AcousticModel.Bearing(s.X, s.Z, src.X, src.Z);
                if (AcousticModel.Blind(AcousticModel.Delta(s.HeadingDeg, bearing), spec.BlindAheadDeg, spec.BlindAsternDeg)) continue;
                float waterThere = Sea.WaterDepth(src.X, src.Z);
                WaterZone zoneThere = WaterColumn.ZoneOf(waterThere);
                float zone = Math.Min(AcousticModel.ZoneActive(zoneHere), AcousticModel.ZoneActive(zoneThere));
                bool cross = AcousticModel.CrossLayer(layer, s.Depth, waterHere, src.Depth, waterThere);
                float slow = NoSlowFactor ? 1f : AcousticModel.SlowFactor(s.Id * 7919 + src.Id * 104729 + 17, Now);
                // which side of its hull the target shows to the sonar
                float aspect = AcousticModel.Aspect(AcousticModel.Delta(src.HeadingDeg, AcousticModel.Wrap(bearing + 180f)));
                if(src.Screen!=null && src.Side!=s.Side && r<=spec.ActiveKm*1000) src.Screen.Hunted();
                float size=src.TargetSize*(src.Screen==null?1:src.Screen.ReturnScale());
                float range = AcousticModel.ActiveRange(spec.ActiveKm, size, aspect, zone, sea, AcousticModel.LayerFactor(cross, false), slow, spec.ActiveCap);
                range *= BathymetricShadowFactor(Sea,s.X,s.Z,s.Depth,src.X,src.Z,src.Depth);
                if (spec.Kind == SensorKind.DippingSonar) range *= ReceiverFactor(s,0f);
                if (rng.NextDouble() >= AcousticModel.PingChance(r, range)) continue;

                long key = Key(src, 2);
                SensorContact c;
                if (!s.Contacts.TryGetValue(key, out c))
                {
                    c = new SensorContact { Source = src, Channel = 2, Serial = nextSerial++, Held = true, HeldSince = Now, SideKnown = true };
                    s.Contacts[key] = c;
                    Say(s.Name + " has an echo from " + src.Name + " at " + (r / 1000f).ToString("0.0") + " km of " + (range / 1000f).ToString("0.0") + " km");
                }
                c.LastHeard = Now;
                c.Range = r;
                c.DetectionRange = range;
                c.Reports++;
                float sigma = Math.Min(spec.SigmaDeg, 1.5f);
                float measured = AcousticModel.Wrap(bearing + Math.Max(-1.5f,Math.Min(1.5f,Gauss()*sigma)));
                float measuredRange = r*(1f+Math.Max(-.02f,Math.Min(.02f,Gauss()*.01f)));
                ContactReport rep = Blank(s, ReportKind.Fix, src);
                rep.ContactSerial = c.Serial;
                rep.BearingDeg = measured;
                rep.SigmaDeg = sigma;
                rep.AxisDeg = measured;
                rep.RangeM = measuredRange;
                rep.X = s.X + Math.Sin(measured * Math.PI / 180.0) * measuredRange;
                rep.Z = s.Z + Math.Cos(measured * Math.PI / 180.0) * measuredRange;
                rep.AlongSigma = Math.Max(10f, r * 0.01f);
                rep.AcrossSigma = Math.Max(10f, r * sigma * (float)(Math.PI / 180.0));
                rep.SolutionPct = c.Reports == 1 ? 75f : spec.Kind == SensorKind.DippingSonar ? 95f : 92f;
                rep.SensorTag = "ACTIVE";
                rep.EchoDepthM = Math.Max(0f, (float)Math.Round(src.Depth / 5f) * 5f);
                rep.Heard = c.Reports==1 ? BroadClass(src.Kind) : src.Kind;
                rep.Fingerprint = src.Print;
                if (c.Reports >= 2) Identify(rep,src,s.Side,true);
                if (float.IsNaN(s.EchoRadialKnots))
                    s.EchoRadialKnots = (float)(src.SpeedKnots*Math.Cos((src.HeadingDeg-bearing)*Math.PI/180.0)
                        - s.SpeedKnots*Math.Cos((s.HeadingDeg-bearing)*Math.PI/180.0));
                rep.Doppler = Math.Abs(src.SpeedKnots) > 2f;
                rep.Shallow = zoneThere == WaterZone.Shallow || zoneThere == WaterZone.VeryShallow;
                rep.TrackingSeconds = c.TrackingSeconds;
                Send(s, rep);
            }

            // the price of pinging: everybody with a receiver in reach has a bearing and the kind of sonar
            int emitter = s.Carrier != null ? s.Carrier.Print : 1000000 + s.Id;
            float nominal = Math.Min(AcousticModel.InterceptCap, 2.5f * spec.ActiveKm * 1000f);
            for (int i = 0; i < Sensors.Count; i++)
            {
                AcousticSensor o = Sensors[i];
                if (Now<o.OverloadUntil || o.Spec.Kind != SensorKind.Intercept || !o.Working || !o.Listening || o == s) continue;
                if (o.Side == s.Side && s.Side >= 0 && !HearOwnSide) continue;
                if (o.Carrier != null && o.Carrier == s.Carrier) continue;
                double dx = s.X - o.X, dz = s.Z - o.Z;
                float r = (float)Math.Sqrt(dx * dx + dz * dz);
                if (r > AcousticModel.InterceptCap) continue;
                PairsEvaluated++;
                float waterThere = Sea.WaterDepth(o.X, o.Z);
                float zone = Math.Min(AcousticModel.ZonePassive(zoneHere), AcousticModel.ZonePassive(WaterColumn.ZoneOf(waterThere)));
                bool cross = AcousticModel.CrossLayer(layer, s.Depth, waterHere, o.Depth, waterThere);
                float range = AcousticModel.InterceptRange(spec.ActiveKm, zone, AcousticModel.LayerFactor(cross, false));
                range *= BathymetricShadowFactor(Sea,s.X,s.Z,s.Depth,o.X,o.Z,o.Depth);
                if (r >= range) continue;

                long key = -(long)s.Id;
                SensorContact c;
                if (!o.Contacts.TryGetValue(key, out c))
                {
                    c = new SensorContact { Pinger = s, Source = s.Carrier, Channel = 3, Serial = nextSerial++, Held = true, HeldSince = Now, SideKnown = true };
                    o.Contacts[key] = c;
                    Say(o.Name + " hears the pings of " + s.Name + " at " + (r / 1000f).ToString("0.0") + " km of " + (range / 1000f).ToString("0.0") + " km");
                }
                c.LastHeard = Now;
                c.Range = r;
                c.DetectionRange = range;
                c.Reports++;
                float sigma = AcousticModel.BearingSigma(o.Spec.SigmaDeg, r, range);
                ContactReport rep = Blank(o, ReportKind.Bearing, s.Carrier);
                rep.ContactSerial = c.Serial;
                rep.BearingDeg = AcousticModel.Wrap(AcousticModel.Bearing(o.X, o.Z, s.X, s.Z) + Gauss() * sigma);
                rep.SigmaDeg = sigma;
                rep.MaxRange = nominal;
                rep.Intercept = true;
                rep.SensorTag = "ESM";
                rep.Pinger = spec.Kind;
                rep.TrackingSeconds = c.TrackingSeconds;
                rep.Fingerprint = emitter;
                rep.Heard = KindOf(spec.Kind, s.Carrier);
                Send(o, rep);
            }
        }

        /// <summary>What kind of thing a sonar of this type hangs on: the receiver knows the type from the ping itself.</summary>
        private static SourceKind KindOf(SensorKind pinger, AcousticSource carrier)
        {
            switch (pinger)
            {
                case SensorKind.HullSonar:
                case SensorKind.Vds: return SourceKind.SurfaceShip;
                case SensorKind.DippingSonar: return SourceKind.Helicopter;
                case SensorKind.ActiveBuoy: return SourceKind.Buoy;
                default: return carrier != null ? carrier.Kind : SourceKind.Unknown;
            }
        }

        // ---------------------------------------------------------------- reports

        /// <summary>The tag of a passive report: "PASSIVE", or "SOSUS" for a seabed array node (Core 0.0.31).</summary>
        internal static string PassiveTag(AcousticSensor s)
        {
            return s != null && s.Spec != null && s.Spec.Kind == SensorKind.SeabedArray ? ShoreFacilityLogic.SosusTag : "PASSIVE";
        }

        private ContactReport Blank(AcousticSensor s, ReportKind kind, AcousticSource about)
        {
            ContactReport r = new ContactReport();
            r.Kind = kind;
            r.Time = Now;
            r.SensorId = s.Id;
            r.Sensor = s.Name;
            r.SensorKind = s.Spec.Kind;
            // Core 0.0.31: the seabed nodes' reports carry their network's tag into the side picture
            if (s.Spec.Kind == SensorKind.SeabedArray) r.SensorTag = ShoreFacilityLogic.SosusTag;
            r.SensorX = s.X;
            r.SensorZ = s.Z;
            r.TruthId = about != null ? about.Id : 0;
            r.ExcludeAsw=about!=null && (about.Side<0 || about.Side==s.Side || about.Kind==SourceKind.SurfaceShip ||
                about.Kind==SourceKind.Decoy || about.Kind==SourceKind.Buoy || about.Kind==SourceKind.Biologic ||
                about.Kind==SourceKind.Aircraft || about.Kind==SourceKind.Helicopter);
            r.AcousticCue=kind==ReportKind.AreaCue || kind==ReportKind.Bearing;
            r.ShortLived=about!=null && Tracks.Track.Transient(about.Kind,about.Name);
            return r;
        }

        private void Send(AcousticSensor s, ContactReport report)
        {
            if (report.Kind != ReportKind.Lost) ReportsMade++;
            if (Reported != null) Reported(report);
            if (s.Picture != null) s.Picture.Accept(report);
        }

        private void Say(string what)
        {
            if (Log != null) Log(what);
        }

        private bool spare;
        private float spareValue;

        /// <summary>A normally distributed number, mean 0, sigma 1.</summary>
        private float Gauss()
        {
            if (spare)
            {
                spare = false;
                return spareValue;
            }
            double u, v, q;
            do
            {
                u = rng.NextDouble() * 2.0 - 1.0;
                v = rng.NextDouble() * 2.0 - 1.0;
                q = u * u + v * v;
            } while (q >= 1.0 || q == 0.0);
            double f = Math.Sqrt(-2.0 * Math.Log(q) / q);
            spareValue = (float)(v * f);
            spare = true;
            return (float)(u * f);
        }
    }
}
