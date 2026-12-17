using System;
using Undertow.Acoustics;

namespace Undertow.Tracks
{
    /// <summary>What a track is judged for (design 5.3): the kinds differ in how wide they search.</summary>
    public enum SearchKind
    {
        LightTorpedo,
        RocketTorpedo,
        HeavyTorpedo,
        DepthCharge
    }

    /// <summary>
    /// A station's choice of track, and what its picture says of that track for a weapon (design 5.3, 16.1). The
    /// displays of the aircraft and of the helm station select a track here; the weapons of the next stage take their
    /// aim point and their attack quality from it. Nothing of the game in it, and nothing of where the target really is.
    /// </summary>
    public class TrackDesignator
    {
        /// <summary>The width a weapon searches against a Scylla on its own side of the layer, m (5.3).</summary>
        public const float LightFootprint = 1200f, HeavyFootprint = 2000f;
        /// <summary>The target size the footprints are given for (4.3: a Scylla).</summary>
        public const float ReferenceSize = 0.75f;
        public const float AcrossLayer = 0.6f, ShallowWater = 0.7f;
        /// <summary>The quality from which an attack is worth making (12.4), and from which the AI makes it (5.3).</summary>
        public const float Good = 0.6f, AiLeast = 0.5f, AiSkilledLeast = 0.6f;
        /// <summary>A depth charge wants the best kind of track (6.5).</summary>
        public const int ChargeQuality = 5;

        public TrackPicture Picture;
        /// <summary>The number of the selected track in that picture; 0 = none.</summary>
        public int TrackId;
        public SearchKind Weapon = SearchKind.LightTorpedo;

        /// <summary>The selected track; null when there is none or it has been dropped.</summary>
        public Track Current
        {
            get
            {
                if (Picture == null || TrackId == 0) return null;
                Track t = Picture.Find(TrackId);
                return t != null && !t.Dropped && !t.Empty ? t : null;
            }
        }

        public static bool HasRangeEstimate(Track track)
        {
            return track!=null && !track.Empty && !track.Dropped && (track.DirectFix || track.SolutionPct>=40f);
        }

        public static bool CanFireTrack(Track track)
        {
            return track!=null && !track.Empty && !track.Dropped && (track.DirectFix || track.SolutionPct>=45f);
        }

        public static bool HasRange(Track track) { return HasRangeEstimate(track); }

        public void Select(Track t)
        {
            TrackId = t != null ? t.Id : 0;
        }

        /// <summary>The next track of the picture in the order of their numbers, round and round; null when it holds none.</summary>
        public Track Next()
        {
            if (Picture == null) return null;
            Track after = null, first = null;
            for (int i = 0; i < Picture.Tracks.Count; i++)
            {
                Track t = Picture.Tracks[i];
                if (t.Empty || t.Dropped) continue;
                if (first == null || t.Id < first.Id) first = t;
                if (t.Id > TrackId && (after == null || t.Id < after.Id)) after = t;
            }
            Track pick = after != null ? after : first;
            TrackId = pick != null ? pick.Id : 0;
            return pick;
        }

        /// <summary>When nothing is selected: the best track that may be a submarine.</summary>
        public Track Best()
        {
            if (Picture == null) return null;
            Track best = null;
            for (int i = 0; i < Picture.Tracks.Count; i++)
            {
                Track t = Picture.Tracks[i];
                if (t.Empty || t.Dropped || t.Class == TrackClass.NotSubmarine) continue;
                if (best == null || t.Quality > best.Quality || (t.Quality == best.Quality && t.Score > best.Score)) best = t;
            }
            return best;
        }

        /// <summary>
        /// The width a weapon searches, m (5.3): the reference against a Scylla, in proportion for a target that
        /// returns less or more, six tenths across the layer, seven tenths in shallow water.
        /// </summary>
        public static float Footprint(SearchKind kind, float targetSize, bool acrossLayer, bool shallow)
        {
            float f = kind == SearchKind.HeavyTorpedo ? HeavyFootprint : LightFootprint;
            if (targetSize > 0f) f *= Math.Max(0.5f, Math.Min(1.25f, targetSize / ReferenceSize));
            if (acrossLayer) f *= AcrossLayer;
            if (shallow) f *= ShallowWater;
            return f;
        }

        /// <summary>
        /// Attack quality 0..0.95 of a track for a kind of weapon that starts to search so many seconds from now.
        /// A picture does not know how deep its tracks are, so the layer is the caller's to say.
        /// </summary>
        public static float Quality(Track t, SearchKind kind, float secondsToSearch, bool acrossLayer, bool shallow)
        {
            if (t == null || t.Dropped) return 0f;
            if (kind == SearchKind.DepthCharge) return t.Quality >= ChargeQuality ? 0.95f : 0f;
            return TrackPicture.AttackQuality(t, Footprint(kind, ReferenceSize, acrossLayer, shallow), secondsToSearch);
        }

        public float Quality(float secondsToSearch, bool acrossLayer, bool shallow)
        {
            return Quality(Current, Weapon, secondsToSearch, acrossLayer, shallow);
        }

        /// <summary>Where a track will be so many seconds from now: its place, led along its course when that is known.</summary>
        public static void Lead(Track t, float seconds, out double x, out double z)
        {
            x = t.X;
            z = t.Z;
            if (!t.HasMotion || seconds <= 0f) return;
            double c = t.CourseDeg * Math.PI / 180.0, run = t.SpeedKnots * AcousticModel.KnotsToMps * seconds;
            x += Math.Sin(c) * run;
            z += Math.Cos(c) * run;
        }

        /// <summary>Three letters for a display: what the track is taken for.</summary>
        public static string ClassCode(Track t)
        {
            switch (t.Class)
            {
                case TrackClass.ConfirmedSubmarine: return "CERT";
                case TrackClass.ProbableSubmarine: return "PROB";
                case TrackClass.PossibleSubmarine: return "POSS";
                case TrackClass.NotSubmarine: return "NON";
                default: return "UNK";
            }
        }

        /// <summary>The letter of the map symbol (16.3): S submarine, N not a submarine, ? not known.</summary>
        public static string ClassLetter(Track t)
        {
            return t.Class == TrackClass.NotSubmarine ? "N" : t.Class == TrackClass.Unknown ? "?" : "S";
        }

        public static string KindCode(Track t)
        {
            switch (t.Kind)
            {
                case SourceKind.NuclearSubmarine: return "NUC";
                case SourceKind.ConventionalSubmarine: return "CONV";
                case SourceKind.SurfaceShip: return "SHIP";
                case SourceKind.Torpedo: return "TORP";
                case SourceKind.Submarine: return "SUB";
                case SourceKind.Aircraft: return "AIR";
                case SourceKind.Helicopter: return "HELO";
                case SourceKind.Buoy: return "BUOY";
                case SourceKind.Biologic: return "BIO";
                default: return "";
            }
        }
    }
}
