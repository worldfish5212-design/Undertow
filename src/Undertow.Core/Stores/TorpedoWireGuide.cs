using System;

namespace Undertow.Stores
{
    /// <summary>Why a wire-guided torpedo's guidance cable parted (Pass 3A-1).</summary>
    public enum WireBreakReason { None, FastSpeed, HardTurn, RapidDepthChange, CableRange, BoatLost }

    /// <summary>
    /// The wire-guidance state of one heavyweight torpedo (Pass 3A-1): whether the cable from the launching boat is still
    /// intact, the waypoint and depth the helm has ordered down it, and the boat manoeuvres that snap it (overspeed / flank,
    /// a hard turn, a crash dive or emergency blow, the cable paying out to its end, the launcher lost). Once broken the
    /// wire stays broken and the torpedo runs on its own seeker. Pure: System.Math only, no engine calls, checked offline.
    /// </summary>
    public sealed class TorpedoWireGuide
    {
        public const float MaxBoatSpeedKnots = 18f;
        public const float MaxYawRateDegPerSec = 4.5f;
        public const float HardRudderThreshold = 0.75f;
        public const float HardRudderHoldSec = 2.5f;
        public const float MaxHeadingDeltaDeg = 75f;
        public const float MaxDepthRateMps = 2.2f;
        public const float MaxCableDistanceM = 20000f;
        public const float MinOrderedDepthM = 10f;
        public const float MaxOrderedDepthM = 250f;

        /// <summary>The helm's depth presets, m: 0 is auto (the torpedo's own search depth).</summary>
        public static readonly float[] DepthPresets = new float[] { 0f, 15f, 50f, 120f, 200f };

        public bool WireIntact { get; private set; }
        public WireBreakReason BreakReason { get; private set; }
        public bool HasCustomWaypoint { get; private set; }
        public double WaypointX { get; private set; }
        public double WaypointZ { get; private set; }
        /// <summary>The ordered running depth, m; 0 means auto.</summary>
        public float OrderedDepthM { get; private set; }
        public float LaunchHeadingDeg { get; private set; }
        public float HardRudderElapsedSec { get; private set; }

        public TorpedoWireGuide(float launchHeadingDeg)
        {
            WireIntact = true;
            BreakReason = WireBreakReason.None;
            LaunchHeadingDeg = NormalizeDeg(launchHeadingDeg);
        }

        /// <summary>Only the HT-533 heavyweight trails a guidance wire.</summary>
        public static bool IsWireGuidedModel(string model)
        {
            return model == "HT-533";
        }

        /// <summary>An angle folded into [0, 360) degrees (NaN / infinity give 0).</summary>
        public static float NormalizeDeg(float deg)
        {
            if (float.IsNaN(deg) || float.IsInfinity(deg)) return 0f;
            double d = deg % 360.0;
            if (d < 0.0) d += 360.0;
            if (d >= 360.0) d -= 360.0;
            return (float)d;
        }

        /// <summary>The signed shortest turn from <paramref name="fromDeg"/> to <paramref name="toDeg"/>, in (-180, 180] degrees.</summary>
        public static float DeltaDeg(float fromDeg, float toDeg)
        {
            double d = (double)NormalizeDeg(toDeg) - NormalizeDeg(fromDeg);
            if (d > 180.0) d -= 360.0;
            else if (d <= -180.0) d += 360.0;
            return (float)d;
        }

        /// <summary>
        /// One step of the launching boat's state against the wire's limits. Breaks the wire for good (and drops any ordered
        /// waypoint) on the first limit exceeded, checked in the order launcher lost, overspeed, rapid depth change, cable
        /// range, hard turn. Returns the break reason (None while intact).
        /// </summary>
        public WireBreakReason EvaluateStep(float dt, bool boatAlive, float boatSpeedKnots, bool flankOrdered, float boatYawRateDegPerSec,
            float boatRudderOrder, float boatHeadingDeg, float boatSinkRateMps, bool crashDive, bool emergencyBlow, float cableDistanceM)
        {
            if (!WireIntact) return BreakReason;
            if (Math.Abs(boatRudderOrder) > HardRudderThreshold)
                HardRudderElapsedSec += Math.Max(0f, float.IsNaN(dt) ? 0f : dt);
            else
                HardRudderElapsedSec = 0f;

            WireBreakReason reason = WireBreakReason.None;
            if (!boatAlive) reason = WireBreakReason.BoatLost;
            else if (flankOrdered || Math.Abs(boatSpeedKnots) > MaxBoatSpeedKnots) reason = WireBreakReason.FastSpeed;
            else if (crashDive || emergencyBlow || Math.Abs(boatSinkRateMps) > MaxDepthRateMps) reason = WireBreakReason.RapidDepthChange;
            else if (cableDistanceM > MaxCableDistanceM) reason = WireBreakReason.CableRange;
            else if (Math.Abs(boatYawRateDegPerSec) > MaxYawRateDegPerSec || Math.Abs(DeltaDeg(LaunchHeadingDeg, boatHeadingDeg)) > MaxHeadingDeltaDeg ||
                     HardRudderElapsedSec > HardRudderHoldSec) reason = WireBreakReason.HardTurn;

            if (reason != WireBreakReason.None)
            {
                WireIntact = false;
                HasCustomWaypoint = false;
                BreakReason = reason;
            }
            return BreakReason;
        }

        /// <summary>Orders the torpedo to steer for a map point (world x / z) down the wire; false if the wire is cut or the point invalid.</summary>
        public bool OrderWaypoint(double x, double z)
        {
            if (!WireIntact || double.IsNaN(x) || double.IsNaN(z) || double.IsInfinity(x) || double.IsInfinity(z)) return false;
            HasCustomWaypoint = true;
            WaypointX = x;
            WaypointZ = z;
            return true;
        }

        /// <summary>Orders a running depth down the wire: 0 or less is auto, otherwise clamped to [10, 250] m.</summary>
        public bool OrderDepth(float depthM)
        {
            if (!WireIntact || float.IsNaN(depthM) || float.IsInfinity(depthM)) return false;
            if (depthM <= 0f) OrderedDepthM = 0f;
            else OrderedDepthM = Math.Min(MaxOrderedDepthM, Math.Max(MinOrderedDepthM, depthM));
            return true;
        }

        /// <summary>
        /// Steps the ordered depth <paramref name="delta"/> presets along <see cref="DepthPresets"/> (wrapping both ways, from the
        /// preset nearest the current order) and returns the ordered depth afterwards (unchanged once the wire is cut).
        /// </summary>
        public float StepDepthPreset(int delta)
        {
            int n = DepthPresets.Length;
            if (n == 0) return OrderedDepthM;
            int at = 0;
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                float gap = Math.Abs(DepthPresets[i] - OrderedDepthM);
                if (gap < best) { best = gap; at = i; }
            }
            int next = (int)(((long)at + delta) % n);
            if (next < 0) next += n;
            OrderDepth(DepthPresets[next]);
            return OrderedDepthM;
        }

        /// <summary>A short helm-display reason for a parted wire.</summary>
        public static string BreakReasonText(WireBreakReason reason, bool chinese)
        {
            switch (reason)
            {
                case WireBreakReason.FastSpeed: return chinese ? "超速拉断" : "overspeed";
                case WireBreakReason.HardTurn: return chinese ? "大舵角拉断" : "hard turn";
                case WireBreakReason.RapidDepthChange: return chinese ? "快速变深拉断" : "rapid depth change";
                case WireBreakReason.CableRange: return chinese ? "超出线长" : "cable range";
                case WireBreakReason.BoatLost: return chinese ? "艇体失联" : "launcher lost";
                default: return chinese ? "导线完好" : "wire intact";
            }
        }
    }
}
