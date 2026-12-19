using Undertow.Acoustics;

namespace Undertow.Tracks
{
    /// <summary>What a sensor can tell (design 5.1).</summary>
    public enum TrackIff { Unknown, Hostile, Friendly, Neutral }

    public enum ReportKind
    {
        /// <summary>A line of bearing: passive sonar, intercept receiver.</summary>
        Bearing,
        /// <summary>Range and bearing: an echo.</summary>
        Fix,
        /// <summary>A place and a radius: a launch or blow heard far away, a listening array.</summary>
        AreaCue,
        /// <summary>Range, course and speed worked out from a long passive track (target motion analysis).</summary>
        Motion,
        Mad,
        Visual,
        Esm,
        /// <summary>A track handed over by somebody else's picture (5.6).</summary>
        Link,
        /// <summary>The sensor has lost the contact: no report, only the end of its line.</summary>
        Lost
    }

    /// <summary>
    /// One report of one sensor about one contact. Sonars make reports, the pictures make tracks of them (design 5):
    /// nothing here says what the contact really is or where, except TruthId, which no fusion rule reads.
    /// </summary>
    public class ContactReport
    {
        public ReportKind Kind;
        public float SolutionPct;
        public string IdentifiedName = "", SensorTag = "";
        public TrackIff Iff;
        public double Time;

        // ---- who reports
        public int SensorId;
        /// <summary>The contact on that sensor's display: all reports of one contact go to one track.</summary>
        public int ContactSerial;
        public string Sensor;
        public SensorKind SensorKind;
        public double SensorX, SensorZ;

        // ---- a line of bearing
        public float BearingDeg;
        /// <summary>The other side of a line array that has not turned yet; NaN = the side is known.</summary>
        public float MirrorDeg = float.NaN;
        /// <summary>One sigma of the bearing, degrees.</summary>
        public float SigmaDeg;
        /// <summary>The furthest this sensor hears anything, m: where a single bearing's wedge ends (5.2).</summary>
        public float MaxRange;
        /// <summary>Heard in the torpedo band.</summary>
        public bool TorpedoBand;
        /// <summary>Somebody's ping, heard by an intercept receiver: bearing and the kind of sonar.</summary>
        public bool Intercept;
        public SensorKind Pinger;
        /// <summary>How long the sensor has held this contact without a break, s (5.4).</summary>
        public float TrackingSeconds;
        /// <summary>What a minute of listening tells about the source; Unknown before.</summary>
        public SourceKind Heard;
        /// <summary>
        /// The sound's own signature; 0 = none. The same machinery sounds the same on every sensor, which is how two
        /// sensors know they hold the same contact (and what a decoy copies).
        /// </summary>
        public int Fingerprint;

        // ---- a place
        public double X, Z;
        /// <summary>The place's error, one sigma, m, along and across AxisDeg.</summary>
        public float AlongSigma, AcrossSigma, AxisDeg;
        public float RangeM;
        public float EchoDepthM; // active measurement only, zero if unavailable
        /// <summary>An echo from something moving faster than 2 knots (5.4).</summary>
        public bool Doppler;
        /// <summary>The echo comes from shallow water, where the bottom returns many of its own (5.4).</summary>
        public bool Shallow;
        /// <summary>The transient of a weapon leaving a boat (5.4: +2).</summary>
        public bool Launch;
        internal bool ExcludeAsw, AcousticCue;

        // ---- motion
        public float CourseDeg = float.NaN;
        public float SpeedKnots = float.NaN;

        // ---- a handed-over track
        public float LinkScore;
        internal bool DirectFix;
        internal double RangeTime=double.NaN;
        /// <summary>The sender does not know the side of its line array: the thing may be at the mirror place instead.</summary>
        public bool Ambiguous;
        public double MirrorX, MirrorZ;

        /// <summary>The source behind the report: for tests and the debug view. No rule of the pictures reads it.</summary>
        public int TruthId;
        internal bool ShortLived; // lifetime only, never displayed as identification
    }
}
