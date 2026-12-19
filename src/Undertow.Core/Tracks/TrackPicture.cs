using System;
using System.Collections.Generic;
using Undertow.Acoustics;

namespace Undertow.Tracks
{
    /// <summary>What a track is taken for (design 5.4).</summary>
    public enum TrackClass
    {
        Unknown,
        PossibleSubmarine,
        ProbableSubmarine,
        ConfirmedSubmarine,
        NotSubmarine
    }

    /// <summary>Where a track's place comes from.</summary>
    public enum TrackSolution
    {
        /// <summary>A place and a radius: somebody heard a launch.</summary>
        AreaCue,
        /// <summary>One line of bearing, cut off at the sensor's furthest range.</summary>
        Wedge,
        /// <summary>Lines of bearing from different places.</summary>
        CrossFix,
        /// <summary>An echo, a magnetic or a visual fix.</summary>
        Fix,
        /// <summary>Target motion analysis of one sensor.</summary>
        Motion,
        /// <summary>Handed over by another picture.</summary>
        Link
    }

    /// <summary>
    /// A track (design 5): where a picture believes something to be. The place is the middle of an ellipse that holds
    /// the thing with about two sigma; the ellipse grows while nothing new comes in. Weapons and the AI see tracks,
    /// never the boat itself.
    /// </summary>
    public class Track
    {
        public int Id;
        public string Label;
        internal string MapText, MapName;
        internal int MapPercent;
        internal bool ShortLived;
        internal static bool Transient(SourceKind kind,string name)
        {
            return kind==SourceKind.Decoy || name=="NM-2" || name=="SD-5" || name=="MD-6" || name=="ATT-16";
        }
        internal bool Expendable {get{return ShortLived || Transient(Kind,IdentifiedName);}}
        internal bool Expired(double time) {return time-Updated>=4 && Expendable;}
        internal double MapX,MapZ;
        /// <summary>Global metres.</summary>
        public double X, Z;
        /// <summary>The ellipse: half length, half width (m) and the compass direction of its long axis.</summary>
        public float SemiMajor, SemiMinor, AxisDeg;
        /// <summary>Track quality 1..5 (5.3).</summary>
        public int Quality;
        public TrackSolution Solution;
        public float SolutionPct;
        public string IdentifiedName = "", SensorTag = "";
        public TrackIff Iff;
        public bool Coasting, DirectFix;
        public float EchoDepthM;
        public double EchoTime = double.NegativeInfinity, MadTime = double.NegativeInfinity;
        public double LastRange = double.NegativeInfinity;
        internal float RangeConfidence;
        /// <summary>Classification score (5.4) and what it makes of the track.</summary>
        public float Score;
        public TrackClass Class;
        /// <summary>What listening has told about the source; Unknown until a sensor has heard it for a minute.</summary>
        public SourceKind Kind;
        public bool HasMotion;
        public float CourseDeg, SpeedKnots;
        /// <summary>Only line arrays that have not turned yet hold it: it may as well be at the mirror place.</summary>
        public bool Ambiguous;
        public double MirrorX, MirrorZ;
        public double Created, Updated;
        public int Reports;
        public bool TorpedoBand;
        internal bool ExcludeAsw, AcousticCue, HasOrigin, OriginRanged, OriginCourse, Probed;
        internal double FirstX, FirstZ, FirstTime;
        internal float FirstCourse;
        /// <summary>Known from its pings; Pinger says what kind of sonar.</summary>
        public bool Intercept;
        public SensorKind Pinger;
        public int Fingerprint;
        /// <summary>Report provenance. Used for retirement, never for aiming or classification.</summary>
        public int TruthId;
        public int TruthSourceId { get { return TruthId; } }
        public bool Dropped;

        // one sigma, m^2
        internal double Cxx, Cxz, Czz;
        internal bool Empty = true;
        internal readonly List<Line> Lines = new List<Line>();
        internal float PassiveSeconds, EchoScore, StaticScore, OtherScore, LinkScore;
        internal bool ShallowEchoes, PingScored;
        /// <summary>A magnetic detector has marked it (5.4: counted once, however often the aircraft passes).</summary>
        internal bool MadSeen;
        internal bool Anchored;
        internal double LastCrossing=double.NegativeInfinity;
        internal double AnchorX, AnchorZ, AnchorTime;
        internal float AnchorSize;

        public float EquivalentRadius
        {
            get { return (float)Math.Sqrt(Math.Max(1f, SemiMajor) * Math.Max(1f, SemiMinor)); }
        }
    }

    /// <summary>One bearing as it came in: what a bearing-time display draws (design 14.9).</summary>
    public struct BearingMark
    {
        public double Time;
        public float Bearing;
        public int TrackId;
        public int SensorId;
        /// <summary>0 = heard, 1 = heard in the torpedo band, 2 = somebody's ping, 3 = an echo.</summary>
        public byte Kind;
    }

    /// <summary>The latest line of bearing of one sensor contact.</summary>
    internal class Line
    {
        public long Key;
        public double Sx, Sz;
        public float Bearing, Mirror, Sigma, MaxRange;
        public double Time;
    }

    /// <summary>
    /// One picture of what is in the water: a side's shared one, or a submarine's own (design 5.2 to 5.4, module
    /// "TrackManager" of 18.3). It takes the sensors' reports, decides which track each belongs to, and keeps every
    /// track's place, ellipse, quality and classification. Server side; nothing of the game in it.
    ///
    /// The numbers: bearings and positions come with one-sigma errors; the ellipse shown is two sigma; a report joins
    /// a track when it lies within three sigma of it ("the 3-sigma ellipse" of 5.2).
    /// </summary>
    public class TrackPicture
    {
        public readonly string Name;
        public readonly int Side;
        public readonly List<Track> Tracks = new List<Track>();
        public Action<string> Log;
        public string Prefix = "T";
        public int Made, Lost;

        /// <summary>A track nobody has reported on for so long is dropped, s.</summary>
        public float ForgetAfter = 1800f;
        /// <summary>... or one whose ellipse has grown past this half length, m.</summary>
        public float ForgetSize = 40000f;
        /// <summary>A line of bearing older than this no longer crosses with others, s.</summary>
        public const float LineLife = 90f;
        /// <summary>Lines closer to parallel than this are one point of view, degrees.</summary>
        public const float LeastCrossing = 5f;

        /// <summary>Keep the bearings as they come in, for a bearing-time display (a submarine's own picture does).</summary>
        public bool KeepBearings;
        /// <summary>The bearings of the last ten minutes, oldest first.</summary>
        public readonly List<BearingMark> Bearings = new List<BearingMark>();
        public const float BearingLife = 600f;

        private readonly Dictionary<long, Track> byContact = new Dictionary<long, Track>();
        private int nextId = 1;
        private double now;

        public TrackPicture(string name, int side)
        {
            Name = name;
            Side = side;
        }

        // ---------------------------------------------------------------- reports in

        public void Accept(ContactReport r)
        {
            if (r == null) return;
            if (r.Time > now) now = r.Time;
            long key = ((long)r.SensorId << 32) | (uint)r.ContactSerial;
            Track t;
            if (r.Kind == ReportKind.Lost)
            {
                if (byContact.TryGetValue(key, out t))
                {
                    RemoveLine(t, key);
                    byContact.Remove(key);
                }
                return;
            }
            if (!byContact.TryGetValue(key, out t) || t.Dropped)
            {
                t = Associate(r);
                if (t == null) t = NewTrack(r);
                byContact[key] = t;
            }
            Apply(t, r, key);
        }

        private Track NewTrack(ContactReport r)
        {
            Track t = new Track();
            t.Id = nextId++;
            t.Label = (r.SensorTag=="DATUM" ? "DATUM " : "") + Prefix + t.Id.ToString("00");
            t.Created = r.Time;
            t.Updated = r.Time;
            t.TruthId = r.TruthId;
            Tracks.Add(t);
            Made++;
            return t;
        }

        /// <summary>
        /// Which track a new contact belongs to (5.2): the one with the same sound if there is one; otherwise the
        /// nearest one it lies within three sigma of; otherwise none (a new track).
        /// </summary>
        private Track Associate(ContactReport r)
        {
            if (r.SensorTag=="DATUM") return null;
            if (r.Fingerprint != 0)
                for (int i = 0; i < Tracks.Count; i++)
                    if (!Tracks[i].Dropped && Tracks[i].Fingerprint == r.Fingerprint && Tracks[i].TorpedoBand == r.TorpedoBand) return Tracks[i];

            Track best = null;
            double bestD = 9.0;
            bool line = r.Kind == ReportKind.Bearing;
            for (int i = 0; i < Tracks.Count; i++)
            {
                Track t = Tracks[i];
                if (t.Dropped || t.Empty || t.SensorTag=="DATUM") continue;
                if (r.Fingerprint != 0 && t.Fingerprint != 0) continue;      // two different sounds are two things
                if (t.TorpedoBand != r.TorpedoBand) continue;
                double d;
                if (line)
                {
                    double b = r.BearingDeg * Math.PI / 180.0, dx = Math.Sin(b), dz = Math.Cos(b);
                    double along = (t.X - r.SensorX) * dx + (t.Z - r.SensorZ) * dz;
                    if (along <= 0.0 || along > r.MaxRange * 1.2) continue;
                    double nx = dz, nz = -dx;
                    double h = (t.X - r.SensorX) * nx + (t.Z - r.SensorZ) * nz;
                    double sm = along * r.SigmaDeg * Math.PI / 180.0;
                    double s = nx * (t.Cxx * nx + t.Cxz * nz) + nz * (t.Cxz * nx + t.Czz * nz) + sm * sm;
                    d = h * h / Math.Max(1.0, s);
                }
                else
                {
                    double rxx, rxz, rzz;
                    Covariance(r.AlongSigma, r.AcrossSigma, r.AxisDeg, out rxx, out rxz, out rzz);
                    double sxx = t.Cxx + rxx, sxz = t.Cxz + rxz, szz = t.Czz + rzz;
                    double det = sxx * szz - sxz * sxz;
                    if (det <= 0.0) continue;
                    double ex = r.X - t.X, ez = r.Z - t.Z;
                    d = (ex * (szz * ex - sxz * ez) + ez * (-sxz * ex + sxx * ez)) / det;
                }
                if (d < bestD)
                {
                    bestD = d;
                    best = t;
                }
            }
            return best;
        }

        private void Apply(Track t, ContactReport r, long key)
        {
            t.Updated = Math.Max(t.Updated,r.Time);
            // Mast observations are direct position fixes. A previous bearing ellipse must
            // not bias a measured radar/scope range, even after a long passive track.
            if (r.SensorTag=="RADAR" || r.SensorTag=="SCOPE") t.Empty=true;
            bool direct = r.Kind==ReportKind.Fix || r.Kind==ReportKind.Visual || r.Kind==ReportKind.Mad ||
                (r.Kind==ReportKind.Link && (r.DirectFix || double.IsNaN(r.RangeTime)));
            bool range = direct || r.Kind==ReportKind.Motion || (r.Kind==ReportKind.Link && r.SolutionPct>=40f);
            if (range)
                RecordRange(t,r.Kind==ReportKind.Link && !double.IsNaN(r.RangeTime) ? r.RangeTime : r.Time,r.SolutionPct,direct);
            else if (r.Kind==ReportKind.Bearing && double.IsNegativeInfinity(t.LastRange))
                t.SolutionPct=Math.Min(39.99f,r.SolutionPct);
            AgeRange(t,Math.Max(now,r.Time));
            if (!string.IsNullOrEmpty(r.SensorTag)) t.SensorTag = r.SensorTag;
            if (!string.IsNullOrEmpty(r.IdentifiedName)) { t.IdentifiedName = r.IdentifiedName; t.Iff = r.Iff; }
            if (r.Heard != SourceKind.Unknown && (r.Heard!=SourceKind.Submarine || string.IsNullOrEmpty(t.IdentifiedName))) t.Kind = r.Heard;
            t.ExcludeAsw=r.ExcludeAsw;
            t.AcousticCue |= r.AcousticCue || r.Launch || r.Kind==ReportKind.AreaCue || r.Kind==ReportKind.Bearing;
            t.Reports++;
            if (r.Fingerprint != 0 && t.Fingerprint == 0) t.Fingerprint = r.Fingerprint;
            if (r.TruthId != 0) {t.TruthId = r.TruthId;t.ShortLived=r.ShortLived;}
            switch (r.Kind)
            {
                case ReportKind.Bearing:
                    Bearing(t, r, key);
                    break;
                case ReportKind.Fix:
                case ReportKind.Mad:
                case ReportKind.Visual:
                    Place(t, r);
                    t.Solution = TrackSolution.Fix;
                    t.Ambiguous = false;
                    if (r.Kind == ReportKind.Fix)
                    {
                        if (r.Time >= t.EchoTime && r.EchoDepthM > 0) { t.EchoTime = r.Time; t.EchoDepthM = r.EchoDepthM; }
                        if (r.Doppler) t.EchoScore += 0.5f;
                        else t.StaticScore += 0.2f;
                        if (r.Shallow) t.ShallowEchoes = true;
                    }
                    else if (r.Kind == ReportKind.Mad) { t.MadSeen = true; t.MadTime = r.Time; }
                    else t.OtherScore += 3f;
                    if (KeepBearings && r.Kind == ReportKind.Fix)
                        Bearings.Add(new BearingMark { Time = r.Time, Bearing = AcousticModel.Bearing(r.SensorX, r.SensorZ, r.X, r.Z), TrackId = t.Id, SensorId = r.SensorId, Kind = 3 });
                    Anchor(t, r.Time);
                    if (!float.IsNaN(r.CourseDeg)) SetMotion(t,r.CourseDeg,r.SpeedKnots,1f);
                    break;
                case ReportKind.AreaCue:
                    Place(t, r);
                    if (t.Reports == 1) t.Solution = TrackSolution.AreaCue;
                    if (r.Launch) t.OtherScore += 2f;
                    break;
                case ReportKind.Motion:
                    Place(t, r);
                    t.Solution = TrackSolution.Motion;
                    t.Ambiguous = false;
                    if (!float.IsNaN(r.CourseDeg)) SetMotion(t, r.CourseDeg, r.SpeedKnots, 0.5f);
                    if (r.TrackingSeconds > t.PassiveSeconds) t.PassiveSeconds = r.TrackingSeconds;
                    if (r.Heard != SourceKind.Unknown && (r.Heard!=SourceKind.Submarine || string.IsNullOrEmpty(t.IdentifiedName))) t.Kind = r.Heard;
                    break;
                case ReportKind.Link:
                    Linked(t, r);
                    break;
            }
            if (t.TorpedoBand && !t.Empty)
            {
                // A wedge midpoint is only provisional until the first crossing or fix.
                bool ranged=t.Solution!=TrackSolution.Wedge && t.EquivalentRadius<=1600;
                if (!t.HasOrigin || (!t.OriginRanged && ranged))
                {
                    t.OriginRanged=ranged;
                    t.HasOrigin=true;
                    t.FirstX=t.X; t.FirstZ=t.Z; t.FirstTime=t.Created;
                }
                if (!t.OriginCourse && t.HasMotion)
                {
                    t.OriginCourse=true;
                    t.FirstCourse=t.CourseDeg;
                }
            }
            Describe(t);
        }

        private static void RecordRange(Track t,double time,float confidence,bool direct)
        {
            if (time<t.LastRange) return;
            if (direct==false && t.DirectFix && time-t.LastRange<=12 && confidence<t.RangeConfidence) return;
            t.LastRange=time;
            t.RangeConfidence=Math.Min(100f,confidence);
            t.DirectFix=direct;
        }

        private static void AgeRange(Track t,double time)
        {
            if (double.IsNegativeInfinity(t.LastRange)) { t.Coasting=time-t.Updated>12; return; }
            double stale=Math.Max(0,time-t.LastRange-12);
            t.Coasting=stale>0;
            if (t.Coasting) t.DirectFix=false;
            t.SolutionPct=Math.Max(0,t.RangeConfidence-(float)stale*.5f);
        }

        // ---------------------------------------------------------------- lines of bearing

        private void Bearing(Track t, ContactReport r, long key)
        {
            Line line = null;
            for (int i = 0; i < t.Lines.Count; i++)
                if (t.Lines[i].Key == key) line = t.Lines[i];
            if (line == null)
            {
                line = new Line { Key = key };
                t.Lines.Add(line);
            }
            line.Sx = r.SensorX;
            line.Sz = r.SensorZ;
            line.Bearing = r.BearingDeg;
            line.Mirror = r.MirrorDeg;
            line.Sigma = r.SigmaDeg;
            line.MaxRange = r.MaxRange;
            line.Time = r.Time;
            if (KeepBearings)
                Bearings.Add(new BearingMark { Time = r.Time, Bearing = r.BearingDeg, TrackId = t.Id, SensorId = r.SensorId, Kind = (byte)(r.TorpedoBand ? 1 : r.Intercept ? 2 : 0) });

            if (r.TorpedoBand)
            {
                t.TorpedoBand = true;
                t.Kind = SourceKind.Torpedo;
            }
            else if (r.Intercept)
            {
                t.Intercept = true;
                t.Pinger = r.Pinger;
                if (r.Heard != SourceKind.Unknown && t.Kind == SourceKind.Unknown) t.Kind = r.Heard;
                // the ping tells the type of the sonar (4.4), and only a submarine pings with a bow array: counted once,
                // like a launch heard (the table of 5.4 has no row for it)
                if (r.Pinger == SensorKind.BowArray && !t.PingScored)
                {
                    t.PingScored = true;
                    t.OtherScore += 2f;
                }
            }
            else
            {
                if (r.TrackingSeconds > t.PassiveSeconds) t.PassiveSeconds = r.TrackingSeconds;
                if (r.Heard != SourceKind.Unknown && (r.Heard!=SourceKind.Submarine || string.IsNullOrEmpty(t.IdentifiedName))) t.Kind = r.Heard;
            }

            // the freshest line from another point of view that really crosses this one
            Line other = null;
            for (int i = 0; i < t.Lines.Count; i++)
            {
                Line o = t.Lines[i];
                if (o == line || r.Time - o.Time > LineLife) continue;
                double away = Math.Sqrt((o.Sx - line.Sx) * (o.Sx - line.Sx) + (o.Sz - line.Sz) * (o.Sz - line.Sz));
                if (away < 300.0) continue;
                float crossing = Math.Abs(AcousticModel.Delta(o.Bearing, line.Bearing));
                if (crossing > 90f) crossing = 180f - crossing;
                if (crossing < LeastCrossing) continue;
                if (other == null || o.Time > other.Time) other = o;
            }

            if (other!=null) t.LastCrossing=r.Time;
            bool placed = !t.Empty && t.Solution != TrackSolution.Wedge;
            if (!placed)
            {
                if (other == null) Wedge(t, line);
                else
                {
                    Wedge(t, other);
                    if (Cut(t, line, r.Time))
                    {
                        t.Solution = TrackSolution.CrossFix;
                        RecordRange(t,r.Time,Math.Max(40f,r.SolutionPct),false);
                        AgeRange(t,r.Time);
                    }
                    else Wedge(t, line);
                }
            }
            else
            {
                bool ok = Cut(t, line, r.Time);
                if (ok && other!=null && t.Solution==TrackSolution.CrossFix)
                {
                    RecordRange(t,r.Time,Math.Max(40f,r.SolutionPct),false);
                    AgeRange(t,r.Time);
                }
                // a line across an area heard from elsewhere is a cross-fix; so is one across a handed-over place, which
                // is somebody else's point of view by itself (and from now on this picture's own knowledge, see Linked)
                if (ok && (t.Solution == TrackSolution.Link || (other != null && t.Solution == TrackSolution.AreaCue))) t.Solution = TrackSolution.CrossFix;
                // a place that has grown past what the one sensor left can say anything about is a wedge again
                Eigen(t);
                if (t.SolutionPct<40f && (!ok || (other == null && t.SemiMajor > line.MaxRange / 2f))) Wedge(t, line);
            }

            // port or starboard? only when every line that holds the track is one of an array that has not turned
            bool allAmbiguous = t.Solution == TrackSolution.Wedge || t.Solution == TrackSolution.CrossFix;
            for (int i = 0; i < t.Lines.Count && allAmbiguous; i++)
                if (r.Time - t.Lines[i].Time <= LineLife && float.IsNaN(t.Lines[i].Mirror)) allAmbiguous = false;
            t.Ambiguous = false;
            if (allAmbiguous && !float.IsNaN(line.Mirror))
            {
                if (other == null)
                {
                    // the same wedge on the other side of the array
                    double m = line.Mirror * Math.PI / 180.0;
                    t.MirrorX = line.Sx + Math.Sin(m) * line.MaxRange / 2.0;
                    t.MirrorZ = line.Sz + Math.Cos(m) * line.MaxRange / 2.0;
                    t.Ambiguous = true;
                }
                else
                {
                    // two arrays that have not turned: the place may be where one's mirror line meets the other's line
                    double px, pz;
                    bool ghost = RayHit(line.Sx, line.Sz, line.Mirror, line.MaxRange, other.Sx, other.Sz, other.Bearing, other.MaxRange, out px, out pz);
                    if (!ghost && !float.IsNaN(other.Mirror))
                        ghost = RayHit(line.Sx, line.Sz, line.Bearing, line.MaxRange, other.Sx, other.Sz, other.Mirror, other.MaxRange, out px, out pz) ||
                                RayHit(line.Sx, line.Sz, line.Mirror, line.MaxRange, other.Sx, other.Sz, other.Mirror, other.MaxRange, out px, out pz);
                    if (ghost)
                    {
                        t.MirrorX = px;
                        t.MirrorZ = pz;
                        t.Ambiguous = true;
                    }
                }
            }
            if (t.Solution == TrackSolution.CrossFix) Anchor(t, r.Time);
        }

        /// <summary>One line and nothing else (5.2): the wedge from the sensor out to the furthest it can hear.</summary>
        private static void Wedge(Track t, Line line)
        {
            double b = line.Bearing * Math.PI / 180.0;
            double half = line.MaxRange / 2.0;
            t.X = line.Sx + Math.Sin(b) * half;
            t.Z = line.Sz + Math.Cos(b) * half;
            double across = Math.Max(100.0, half * Math.Tan(Math.Min(40.0, line.Sigma) * Math.PI / 180.0));
            Covariance(half / 2.0, across, line.Bearing, out t.Cxx, out t.Cxz, out t.Czz);
            t.Solution = TrackSolution.Wedge;
            t.Empty = false;
            t.Anchored = false;
            t.HasMotion = false;
        }

        /// <summary>
        /// Brings a line of bearing into a track's place: the place moves onto the line as far as the line is better
        /// than what was known across it, and the ellipse shrinks across it. False: the line does not fit the place at all.
        /// </summary>
        private static bool Cut(Track t, Line line, double time)
        {
            double b = line.Bearing * Math.PI / 180.0, dx = Math.Sin(b), dz = Math.Cos(b), nx = dz, nz = -dx;
            double x = t.X, z = t.Z, cxx = t.Cxx, cxz = t.Cxz, czz = t.Czz;
            double px = x, pz = z;
            for (int pass = 0; pass < 2; pass++)
            {
                // the bearing's error in metres depends on how far away the place is: taken from the place found so far
                double range = Math.Max(200.0, (px - line.Sx) * dx + (pz - line.Sz) * dz);
                double sm = range * line.Sigma * Math.PI / 180.0;
                double h = (x - line.Sx) * nx + (z - line.Sz) * nz;
                double cnx = cxx * nx + cxz * nz, cnz = cxz * nx + czz * nz;
                double s = nx * cnx + nz * cnz + sm * sm;
                if (s <= 0.0) return false;
                double kx = cnx / s, kz = cnz / s;
                px = x - kx * h;
                pz = z - kz * h;
                if (pass == 1)
                {
                    double along = (px - line.Sx) * dx + (pz - line.Sz) * dz;
                    if (along <= 0.0 || along > line.MaxRange * 1.3) return false;
                    t.X = px;
                    t.Z = pz;
                    t.Cxx = cxx - kx * cnx;
                    t.Cxz = cxz - kx * cnz;
                    t.Czz = czz - kz * cnz;
                }
            }
            t.Empty = false;
            return true;
        }

        /// <summary>Where two rays meet, if they do within their lengths.</summary>
        private static bool RayHit(double ax, double az, float bearingA, float lengthA, double bx, double bz, float bearingB, float lengthB, out double px, out double pz)
        {
            double a = bearingA * Math.PI / 180.0, b = bearingB * Math.PI / 180.0;
            double adx = Math.Sin(a), adz = Math.Cos(a), bdx = Math.Sin(b), bdz = Math.Cos(b);
            double det = adx * (-bdz) - adz * (-bdx);
            px = pz = 0.0;
            if (Math.Abs(det) < 1e-6) return false;
            double ex = bx - ax, ez = bz - az;
            double u = (ex * (-bdz) - ez * (-bdx)) / det;
            double v = (adx * ez - adz * ex) / det;
            if (u <= 0.0 || v <= 0.0 || u > lengthA || v > lengthB) return false;
            px = ax + adx * u;
            pz = az + adz * u;
            return true;
        }

        private static void RemoveLine(Track t, long key)
        {
            for (int i = t.Lines.Count - 1; i >= 0; i--)
                if (t.Lines[i].Key == key) t.Lines.RemoveAt(i);
        }

        // ---------------------------------------------------------------- places

        /// <summary>Brings a report with a place into a track: the two are weighed by how good each is.</summary>
        private static void Place(Track t, ContactReport r)
        {
            double rxx, rxz, rzz;
            Covariance(r.AlongSigma, r.AcrossSigma, r.AxisDeg, out rxx, out rxz, out rzz);
            if (t.Empty)
            {
                t.X = r.X;
                t.Z = r.Z;
                t.Cxx = rxx;
                t.Cxz = rxz;
                t.Czz = rzz;
                t.Empty = false;
                return;
            }
            double sxx = t.Cxx + rxx, sxz = t.Cxz + rxz, szz = t.Czz + rzz;
            double det = sxx * szz - sxz * sxz;
            if (det <= 0.0) return;
            double ixx = szz / det, ixz = -sxz / det, izz = sxx / det;
            // gain = C S^-1
            double kxx = t.Cxx * ixx + t.Cxz * ixz, kxz = t.Cxx * ixz + t.Cxz * izz;
            double kzx = t.Cxz * ixx + t.Czz * ixz, kzz = t.Cxz * ixz + t.Czz * izz;
            double ex = r.X - t.X, ez = r.Z - t.Z;
            t.X += kxx * ex + kxz * ez;
            t.Z += kzx * ex + kzz * ez;
            double cxx = t.Cxx - (kxx * t.Cxx + kxz * t.Cxz);
            double cxz = t.Cxz - (kxx * t.Cxz + kxz * t.Czz);
            double czz = t.Czz - (kzx * t.Cxz + kzz * t.Czz);
            t.Cxx = Math.Max(1.0, cxx);
            t.Cxz = cxz;
            t.Czz = Math.Max(1.0, czz);
        }

        /// <summary>
        /// A handed-over track (5.6) is all somebody else knows, told again every few seconds. It is never added to what
        /// this picture has - the same news twice is not two pieces of news: it takes the place of it while the track
        /// lives on that news alone, or when it is the better of the two.
        /// </summary>
        private static void Linked(Track t, ContactReport r)
        {
            double rxx, rxz, rzz;
            Covariance(r.AlongSigma, r.AcrossSigma, r.AxisDeg, out rxx, out rxz, out rzz);
            bool onlyLink = t.Empty || t.Solution == TrackSolution.Link;
            if (onlyLink || rxx * rzz - rxz * rxz < t.Cxx * t.Czz - t.Cxz * t.Cxz)
            {
                t.X = r.X;
                t.Z = r.Z;
                t.Cxx = rxx;
                t.Cxz = rxz;
                t.Czz = rzz;
                t.Empty = false;
                t.Solution = TrackSolution.Link;
                t.Anchored = false;
                t.Ambiguous = r.Ambiguous;
                t.MirrorX = r.MirrorX;
                t.MirrorZ = r.MirrorZ;
                if (!float.IsNaN(r.CourseDeg) && !float.IsNaN(r.SpeedKnots)) SetMotion(t, r.CourseDeg, r.SpeedKnots, 1f);
                else t.HasMotion = false;
            }
            if (r.TorpedoBand) t.TorpedoBand = true;
            if (r.Intercept)
            {
                t.Intercept = true;
                t.Pinger = r.Pinger;
            }
            if (onlyLink) t.LinkScore = r.LinkScore;
            else if (r.LinkScore > t.LinkScore) t.LinkScore = r.LinkScore;
            if (r.Heard != SourceKind.Unknown && (r.Heard!=SourceKind.Submarine || string.IsNullOrEmpty(t.IdentifiedName))) t.Kind = r.Heard;
        }

        /// <summary>The covariance of an error of so much along and so much across a compass direction.</summary>
        internal static void Covariance(double along, double across, float axisDeg, out double cxx, out double cxz, out double czz)
        {
            double a = axisDeg * Math.PI / 180.0, dx = Math.Sin(a), dz = Math.Cos(a);
            double l = along * along, w = across * across;
            cxx = l * dx * dx + w * dz * dz;
            czz = l * dz * dz + w * dx * dx;
            cxz = (l - w) * dx * dz;
        }

        /// <summary>A track that has not moved to speak of in a minute is given no more than this, knots.</summary>
        public const float SlowKnots = 3f;

        /// <summary>
        /// Course and speed from two good places a while apart. The measuring starts where the track is first placed,
        /// and starts again whenever its place has become twice as good as the one it started from: a first cross-fix
        /// is often some hundred metres off the mark, and measured from there the way to the first good place would
        /// count as a run. A speed is taken when the track has moved twice as far as the two places are uncertain by.
        /// After a minute a smaller move means a slow target - if the places are good enough for 3 knots to have shown.
        /// </summary>
        private void Anchor(Track t, double time)
        {
            Eigen(t);
            if (t.SemiMajor > 1500f) return;
            if (!t.Anchored || t.SemiMajor < t.AnchorSize * 0.5f)
            {
                t.Anchored = true;
                t.AnchorX = t.X;
                t.AnchorZ = t.Z;
                t.AnchorTime = time;
                t.AnchorSize = t.SemiMajor;
                return;
            }
            double dt = time - t.AnchorTime;
            if (dt < 20.0) return;
            double mx = t.X - t.AnchorX, mz = t.Z - t.AnchorZ, moved = Math.Sqrt(mx * mx + mz * mz);
            // (the half lengths are two sigma: their sum is twice what the two places are uncertain by)
            double far = t.AnchorSize + t.SemiMajor;
            float knots = (float)(moved / dt / AcousticModel.KnotsToMps);
            if (moved < far)
            {
                if (dt < 60.0 || far / dt > SlowKnots * AcousticModel.KnotsToMps) return;
                knots = Math.Min(knots, SlowKnots);
            }
            if (t.Solution != TrackSolution.Motion)
                SetMotion(t, AcousticModel.Bearing(t.AnchorX, t.AnchorZ, t.X, t.Z), Math.Min(45f, knots), t.HasMotion ? 0.5f : 1f);
            t.AnchorX = t.X;
            t.AnchorZ = t.Z;
            t.AnchorTime = time;
            t.AnchorSize = t.SemiMajor;
        }

        private static void SetMotion(Track t, float course, float knots, float weight)
        {
            if (float.IsNaN(course) || float.IsNaN(knots)) return;
            if (!t.HasMotion || weight >= 1f)
            {
                t.CourseDeg = AcousticModel.Wrap(course);
                t.SpeedKnots = knots;
            }
            else
            {
                t.CourseDeg = AcousticModel.Wrap(t.CourseDeg + AcousticModel.Delta(t.CourseDeg, course) * weight);
                t.SpeedKnots += (knots - t.SpeedKnots) * weight;
            }
            t.HasMotion = true;
        }

        // ---------------------------------------------------------------- time

        /// <summary>
        /// Lets the time pass for every track (5.2): the ellipse grows by the speed the thing may have, a third of it
        /// once its motion is known, and then it moves along with it; what nobody reports on any more is dropped.
        /// </summary>
        public void Tick(double time, float dt)
        {
            if (time > now) now = time;
            PruneExpendables(time);
            if (Bearings.Count > 0 && time - Bearings[0].Time > BearingLife)
            {
                int old = 0;
                while (old < Bearings.Count && time - Bearings[old].Time > BearingLife) old++;
                Bearings.RemoveRange(0, old);
            }
            for (int i = Tracks.Count - 1; i >= 0; i--)
            {
                Track t = Tracks[i];
                if (t.Empty) continue;
                AgeRange(t,time);
                float grow = EstimatedSpeed(t) * dt;
                if (t.HasMotion)
                {
                    grow /= 3f;
                    double c = t.CourseDeg * Math.PI / 180.0, run = t.SpeedKnots * AcousticModel.KnotsToMps * dt;
                    t.X += Math.Sin(c) * run;
                    t.Z += Math.Cos(c) * run;
                }
                Grow(t, grow);
                Describe(t);
                if (time - t.Updated > ForgetAfter || t.SemiMajor > ForgetSize) Drop(t, i);
            }
        }

        /// <summary>
        /// The speed a track may be running away with, m/s (5.2): 15 knots unclassified, 10 a conventional boat,
        /// 25 a nuclear one. The design stops there; a surface ship is given 30 knots and a torpedo 50.
        /// </summary>
        public static float EstimatedSpeed(Track t)
        {
            float knots;
            switch (t.Kind)
            {
                case SourceKind.ConventionalSubmarine: knots = 10f; break;
                case SourceKind.NuclearSubmarine: knots = 25f; break;
                case SourceKind.SurfaceShip: knots = 30f; break;
                case SourceKind.Torpedo: knots = 50f; break;
                case SourceKind.Buoy: knots = 1f; break;
                default: knots = 15f; break;
            }
            return knots * AcousticModel.KnotsToMps;
        }

        // Bulk expiry uses one compaction and one reverse-index sweep even
        // when an entire burst crosses the time limit on the same tick.
        internal void PruneExpendables(double time)
        {
            int keep=0;
            for(int i=0;i<Tracks.Count;i++)
            {
                Track t=Tracks[i];
                if(t.Expired(time)) {t.Dropped=true;Lost++;continue;}
                if(keep!=i) Tracks[keep]=t;
                keep++;
            }
            if(keep==Tracks.Count) return;
            Tracks.RemoveRange(keep,Tracks.Count-keep);
            stale.Clear();
            foreach(var pair in byContact) if(pair.Value.Dropped) stale.Add(pair.Key);
            foreach(long key in stale) byContact.Remove(key);
        }

        public void DropByTruthSource(int truthSourceId)
        {
            if (truthSourceId <= 0) return;
            for (int i = Tracks.Count - 1; i >= 0; --i)
                if (Tracks[i].TruthSourceId == truthSourceId) Drop(Tracks[i], i);
        }

        private void Drop(Track t, int index)
        {
            t.Dropped = true;
            Tracks.RemoveAt(index);
            Lost++;
            stale.Clear();
            foreach (KeyValuePair<long, Track> kv in byContact)
                if (kv.Value == t) stale.Add(kv.Key);
            for (int i = 0; i < stale.Count; i++) byContact.Remove(stale[i]);
            if (Log != null) Log(Name + ": track " + t.Label + " dropped (" + (t.SemiMajor / 1000f).ToString("0.0") + " km, " + (now - t.Updated).ToString("0") + " s without a report)");
        }

        private readonly List<long> stale = new List<long>();

        /// <summary>Both half axes of the ellipse longer by so many metres.</summary>
        private static void Grow(Track t, float metres)
        {
            double l1, l2, ax, az;
            Decompose(t.Cxx, t.Cxz, t.Czz, out l1, out l2, out ax, out az);
            double s1 = Math.Sqrt(l1) + metres / 2.0, s2 = Math.Sqrt(l2) + metres / 2.0;
            l1 = s1 * s1;
            l2 = s2 * s2;
            t.Cxx = l1 * ax * ax + l2 * az * az;
            t.Czz = l1 * az * az + l2 * ax * ax;
            t.Cxz = (l1 - l2) * ax * az;
        }

        private static void Decompose(double cxx, double cxz, double czz, out double l1, out double l2, out double ax, out double az)
        {
            double mean = (cxx + czz) / 2.0, diff = (cxx - czz) / 2.0;
            double root = Math.Sqrt(diff * diff + cxz * cxz);
            l1 = Math.Max(1.0, mean + root);
            l2 = Math.Max(1.0, mean - root);
            // direction of the long axis
            if (Math.Abs(cxz) > 1e-9 || Math.Abs(diff) > 1e-9)
            {
                double angle = 0.5 * Math.Atan2(2.0 * cxz, cxx - czz);     // from the x axis
                ax = Math.Cos(angle);
                az = Math.Sin(angle);
            }
            else
            {
                ax = 0.0;
                az = 1.0;
            }
        }

        private static void Eigen(Track t)
        {
            double l1, l2, ax, az;
            Decompose(t.Cxx, t.Cxz, t.Czz, out l1, out l2, out ax, out az);
            t.SemiMajor = (float)(2.0 * Math.Sqrt(l1));
            t.SemiMinor = (float)(2.0 * Math.Sqrt(l2));
            float axis = (float)(Math.Atan2(ax, az) * 180.0 / Math.PI);
            t.AxisDeg = AcousticModel.Wrap(axis) % 180f;
        }

        /// <summary>Ellipse, quality and classification from what the track holds now.</summary>
        private static void Describe(Track t)
        {
            if (t.Empty) return;
            Eigen(t);
            t.Quality = AcousticModel.TrackQuality(t.SemiMajor);
            if (t.SolutionPct >= 92f && !t.Coasting) t.Quality = 5;
            // 5.4: a point for every 20 s of passive tracking, two at most; half a point for an echo with doppler;
            // a fifth for one without, 1.5 at most (1 in shallow water); visual and launches as they come; a magnetic
            // mark once: two points on a track that has doppler or a passive signature, one on a track that has neither
            // (a wreck gives magnetic marks and still echoes for ever, and must never add up to a submarine)
            float passive = Math.Min(2f, (float)Math.Floor(t.PassiveSeconds / 20f));
            float still = Math.Min(t.ShallowEchoes ? 1f : 1.5f, t.StaticScore);
            float magnetic = !t.MadSeen ? 0f : t.EchoScore > 0f || t.PassiveSeconds >= 20f ? 2f : 1f;
            t.Score = Math.Max(passive + t.EchoScore + still + magnetic + t.OtherScore, t.LinkScore);
            bool notASubmarine = t.Kind == SourceKind.SurfaceShip || t.Kind == SourceKind.Torpedo || t.Kind == SourceKind.Biologic ||
                                 t.Kind == SourceKind.Aircraft || t.Kind == SourceKind.Helicopter || t.Kind == SourceKind.Buoy;
            t.Class = notASubmarine ? TrackClass.NotSubmarine
                : (t.Score >= 3f || (t.SolutionPct >= 70f && !string.IsNullOrEmpty(t.IdentifiedName) &&
                   (t.Kind == SourceKind.NuclearSubmarine || t.Kind == SourceKind.ConventionalSubmarine))) ? TrackClass.ConfirmedSubmarine
                : t.Score >= 2f ? TrackClass.ProbableSubmarine
                : t.Score >= 1f ? TrackClass.PossibleSubmarine
                : TrackClass.Unknown;
        }

        /// <summary>Wipes the plot: every track is forgotten. What the sensors still hold comes back with their next reports.</summary>
        public void Clear()
        {
            for (int i = 0; i < Tracks.Count; i++) Tracks[i].Dropped = true;
            Tracks.Clear();
            byContact.Clear();
        }

        // ---------------------------------------------------------------- questions

        public Track Find(int id)
        {
            for (int i = 0; i < Tracks.Count; i++)
                if (Tracks[i].Id == id) return Tracks[i];
            return null;
        }

        /// <summary>The track a sensor's contact has gone to; null when it has none (yet).</summary>
        public Track TrackOf(int sensorId, int contactSerial)
        {
            Track t;
            return byContact.TryGetValue(((long)sensorId << 32) | (uint)contactSerial, out t) && !t.Dropped ? t : null;
        }

        /// <summary>The track that follows a source (tests and the debug view: the pictures themselves never ask this).</summary>
        public Track OfTruth(int truthId)
        {
            Track best = null;
            for (int i = 0; i < Tracks.Count; i++)
                if (Tracks[i].TruthId == truthId && (best == null || Tracks[i].SemiMajor < best.SemiMajor)) best = Tracks[i];
            return best;
        }

        /// <summary>
        /// Attack quality of a track for a weapon (5.3): how much of the ellipse, as it will be when the weapon starts
        /// to search, its search covers. The footprint is the weapon's against this kind of target (1.2 km for a light
        /// torpedo, 2 km wire-guided, less against a Murmur, across the layer or in shallow water). A track whose side
        /// is not known is worth half: the weapon may as well be sent to the mirror place.
        /// </summary>
        public static float AttackQuality(Track t, float footprint, float secondsToSearch)
        {
            if (t == null || t.Empty) return 0f;
            float grow = EstimatedSpeed(t) * Math.Max(0f, secondsToSearch) / (t.HasMotion ? 3f : 1f);
            float q = AcousticModel.AttackQuality(footprint, t.SemiMajor + grow, t.SemiMinor + grow);
            return t.Ambiguous ? q * 0.5f : q;
        }

        /// <summary>
        /// Hands a track of another picture over (5.6): it arrives as a place with that track's ellipse and what is
        /// known about it. The sender keeps its own track; the two stay linked through sender and track number.
        /// </summary>
        public void Import(Track from, int senderId, double time)
        {
            if (from == null || from.Empty || from.Dropped || from.Expired(time)) return;
            ContactReport r = new ContactReport();
            r.Kind = ReportKind.Link;
            r.Time = from.Updated;
            r.SensorTag = "LINK";
            r.SolutionPct = from.RangeConfidence;
            r.DirectFix = from.DirectFix;
            r.RangeTime = from.LastRange;
            r.Iff = from.Iff;
            r.IdentifiedName = from.IdentifiedName;
            r.SensorId = senderId;
            r.ContactSerial = from.Id;
            r.Sensor = "link";
            r.X = from.X;
            r.Z = from.Z;
            r.AlongSigma = from.SemiMajor / 2f;
            r.AcrossSigma = from.SemiMinor / 2f;
            r.AxisDeg = from.AxisDeg;
            r.Fingerprint = from.Fingerprint;
            r.ExcludeAsw=from.ExcludeAsw;
            r.AcousticCue=from.AcousticCue;
            r.TorpedoBand = from.TorpedoBand;
            r.Intercept = from.Intercept;
            r.Pinger = from.Pinger;
            r.Ambiguous = from.Ambiguous;
            r.MirrorX = from.MirrorX;
            r.MirrorZ = from.MirrorZ;
            r.Heard = from.Kind;
            r.LinkScore = from.Score;
            if (from.HasMotion)
            {
                r.CourseDeg = from.CourseDeg;
                r.SpeedKnots = from.SpeedKnots;
            }
            r.TruthId = from.TruthId;
            r.ShortLived=from.Expendable;
            Accept(r);
        }
    }
}
