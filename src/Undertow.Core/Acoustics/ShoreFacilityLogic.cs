using System;
using System.Collections.Generic;
using Undertow.Tracks;

namespace Undertow.Acoustics
{
    /// <summary>What a submerged boat hears of its side's VLF broadcast (Core 0.0.31).</summary>
    public enum VlfLinkState { None = 0, Online = 1, Degraded = 2, TooDeep = 3, OutOfRange = 4, Offline = 5 }

    /// <summary>One VLF broadcast station as the map and the boats see it (a snapshot, refreshed by the facility driver).</summary>
    public sealed class VlfSiteSnapshot
    {
        public double X, Z;
        public int Side = -1;
        public bool Alive;
        public float Health;
    }

    /// <summary>One seabed array terminal and its three offshore hydrophone nodes (a snapshot).</summary>
    public sealed class SosusSiteSnapshot
    {
        public double X, Z;
        public int Side = -1;
        public bool Alive;
        public float Health;
        public float PassiveKm;
        public readonly double[] NodeX = new double[ShoreFacilityLogic.SosusNodeCount];
        public readonly double[] NodeZ = new double[ShoreFacilityLogic.SosusNodeCount];
        public readonly bool[] NodeActive = new bool[ShoreFacilityLogic.SosusNodeCount];
    }

    /// <summary>
    /// Core 0.0.31, priority 4: the coastal facilities' rules, pure arithmetic (checked offline). A VLF communications
    /// station (UT_VlfStation) broadcasts one way to its side's submerged boats: a boat at periscope / wire depth inside
    /// the station's reach copies its side's picture every 15 s (30 s once the station is badly hurt), but can never answer
    /// without its communications mast. A seabed array terminal (UT_ArrayTerminal) wires three passive hydrophone nodes
    /// 5.5 km offshore, 4 km apart, straight into its side's shared picture; damage switches nodes off and dulls the rest.
    /// </summary>
    public static class ShoreFacilityLogic
    {
        // ---- VLF
        public const float VlfMaxRangeM = 180000f;
        public const float VlfHullMaxDepthM = 40f;
        public const float VlfTowedWireMaxDepthM = 80f;
        public const float VlfHealthyIntervalSec = 15f;
        public const float VlfDegradedIntervalSec = 30f;
        public const float VlfDegradedHealth = 0.50f;
        public const float VlfMinHealth = 0.05f;

        // ---- SOSUS
        public const float SosusPassiveKm = 32f;
        public const int SosusNodeCount = 3;
        public const float SosusForwardOffsetM = 5500f;
        public const float SosusLateralSpanM = 4000f;
        public const float SosusMinWaterDepthM = 18f;
        public const float SosusFullHealth = 0.70f;
        public const float SosusMidHealth = 0.30f;
        public const float SosusMinHealth = 0.05f;
        /// <summary>A node on land or in shallows is marched seaward in these steps, up to the limit, m.</summary>
        public const float SosusSeawardStepM = 1000f;
        public const float SosusSeawardLimitM = 12000f;
        /// <summary>The sensor tag of the reports the seabed nodes make.</summary>
        public const string SosusTag = "SOSUS";

        // ---------------------------------------------------------------- VLF

        /// <summary>
        /// The link a submerged boat has with one VLF station: offline (station dead or below 5 %), out of its reach (180 km
        /// healthy, down to 35 % of that as it is hurt), too deep (40 m on the hull antenna, 80 m with the towed array out
        /// as a trailing wire), else online (>= 50 % health, every 15 s) or degraded (every 30 s).
        /// </summary>
        public static VlfLinkState EvaluateVlfLink(bool stationAlive, float healthFraction, float distanceM, float boatDepthM, bool towArrayDeployed,
            out float broadcastIntervalSec, out float effectiveRangeM)
        {
            if (!stationAlive || float.IsNaN(healthFraction) || healthFraction <= VlfMinHealth)
            {
                broadcastIntervalSec = 0f;
                effectiveRangeM = 0f;
                return VlfLinkState.Offline;
            }
            float h = healthFraction > 1f ? 1f : healthFraction;
            effectiveRangeM = VlfMaxRangeM * (0.35f + 0.65f * h);
            broadcastIntervalSec = h >= VlfDegradedHealth ? VlfHealthyIntervalSec : VlfDegradedIntervalSec;
            if (distanceM > effectiveRangeM) return VlfLinkState.OutOfRange;
            float maxDepth = towArrayDeployed ? VlfTowedWireMaxDepthM : VlfHullMaxDepthM;
            if (boatDepthM > maxDepth) return VlfLinkState.TooDeep;
            return h >= VlfDegradedHealth ? VlfLinkState.Online : VlfLinkState.Degraded;
        }

        /// <summary>The boat copies the broadcast.</summary>
        public static bool VlfReceivesDownlink(VlfLinkState state)
        {
            return state == VlfLinkState.Online || state == VlfLinkState.Degraded;
        }

        /// <summary>How good a link is: Online 5 > Degraded 4 > TooDeep 3 > OutOfRange 2 > Offline 1 > None 0.</summary>
        public static int VlfLinkRank(VlfLinkState state)
        {
            switch (state)
            {
                case VlfLinkState.Online: return 5;
                case VlfLinkState.Degraded: return 4;
                case VlfLinkState.TooDeep: return 3;
                case VlfLinkState.OutOfRange: return 2;
                case VlfLinkState.Offline: return 1;
                default: return 0;
            }
        }

        /// <summary>
        /// The best link a boat of <paramref name="side"/> has with any of its side's VLF stations (None when the side has
        /// none); the broadcast interval of that link (the shorter one between equally good links).
        /// </summary>
        public static VlfLinkState BestVlfLink(IList<VlfSiteSnapshot> sites, int side, double x, double z, float boatDepthM, bool towArrayDeployed,
            out float broadcastIntervalSec)
        {
            VlfLinkState best = VlfLinkState.None;
            broadcastIntervalSec = 0f;
            if (sites == null || side < 0) return best;
            for (int i = 0; i < sites.Count; i++)
            {
                VlfSiteSnapshot s = sites[i];
                if (s == null || s.Side != side) continue;
                double dx = s.X - x, dz = s.Z - z;
                float interval, reach;
                VlfLinkState state = EvaluateVlfLink(s.Alive, s.Health, (float)Math.Sqrt(dx * dx + dz * dz), boatDepthM, towArrayDeployed, out interval, out reach);
                int rank = VlfLinkRank(state), bestRank = VlfLinkRank(best);
                if (rank > bestRank || (rank == bestRank && interval > 0f && (broadcastIntervalSec <= 0f || interval < broadcastIntervalSec)))
                {
                    best = state;
                    broadcastIntervalSec = interval;
                }
            }
            return best;
        }

        /// <summary>A track of the side's picture the broadcast carries: made, not dropped, not friendly, heard since the last copy.</summary>
        public static bool ShouldVlfImport(Track t, double since)
        {
            return t != null && !t.Empty && !t.Dropped && t.Iff != TrackIff.Friendly && t.Updated >= since;
        }

        /// <summary>
        /// The one-way downlink: copies the side picture's fresh hostile / unknown tracks into the boat's own picture. Nothing
        /// ever goes the other way (the boat answers only through its communications mast). The number of tracks copied.
        /// </summary>
        public static int VlfDownlink(TrackPicture sidePicture, TrackPicture own, int linkId, double since, double now)
        {
            if (sidePicture == null || own == null || ReferenceEquals(sidePicture, own)) return 0;
            int copied = 0;
            List<Track> tracks = sidePicture.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                Track t = tracks[i];
                if (!ShouldVlfImport(t, since)) continue;
                own.Import(t, linkId, now);
                copied++;
            }
            return copied;
        }

        /// <summary>The short HUD / map words of a link: "VLF 在线", "VLF 受损", "VLF 超深", "VLF 超距", "VLF 失联".</summary>
        public static string VlfStatusText(VlfLinkState state, bool chinese)
        {
            switch (state)
            {
                case VlfLinkState.Online: return chinese ? "VLF 在线" : "VLF online";
                case VlfLinkState.Degraded: return chinese ? "VLF 受损" : "VLF degraded";
                case VlfLinkState.TooDeep: return chinese ? "VLF 超深" : "VLF too deep";
                case VlfLinkState.OutOfRange: return chinese ? "VLF 超距" : "VLF out of range";
                case VlfLinkState.Offline: return chinese ? "VLF 失联" : "VLF offline";
                default: return "";
            }
        }

        // ---------------------------------------------------------------- SOSUS

        /// <summary>Nodes still listening: 3 from 70 % health, 2 from 30 %, 1 above 5 %, none when the terminal is gone.</summary>
        public static int ActiveSosusNodes(bool terminalAlive, float healthFraction)
        {
            if (!terminalAlive || float.IsNaN(healthFraction) || healthFraction <= SosusMinHealth) return 0;
            if (healthFraction >= SosusFullHealth) return 3;
            if (healthFraction >= SosusMidHealth) return 2;
            return 1;
        }

        /// <summary>The nodes' ears as the terminal is hurt: 1.0 / 0.75 / 0.5, 0 offline.</summary>
        public static float SosusSensitivityScale(bool terminalAlive, float healthFraction)
        {
            if (!terminalAlive || float.IsNaN(healthFraction) || healthFraction <= SosusMinHealth) return 0f;
            if (healthFraction >= SosusFullHealth) return 1.0f;
            if (healthFraction >= SosusMidHealth) return 0.75f;
            return 0.50f;
        }

        /// <summary>Whether node <paramref name="index"/> (0..2) listens: the middle node last of all, then starboard, then port.</summary>
        public static bool SosusNodeActive(int index, int activeNodes)
        {
            // 3: all; 2: middle + starboard; 1: middle only
            if (index < 0 || index >= SosusNodeCount || activeNodes <= 0) return false;
            if (activeNodes >= 3) return true;
            if (index == 1) return true;
            return activeNodes == 2 && index == 2;
        }

        /// <summary>
        /// The three nodes (port, middle, starboard): 5.5 km seaward of the terminal along its waterfront's forward, spread
        /// -4 / 0 / +4 km across it, so a contact is cross-fixed from three bearings.
        /// </summary>
        public static void ComputeSosusNodePositions(double termX, double termZ, float forwardX, float forwardZ, out double[] xs, out double[] zs)
        {
            double fx = forwardX, fz = forwardZ;
            double length = Math.Sqrt(fx * fx + fz * fz);
            if (length < 1e-6 || double.IsNaN(length) || double.IsInfinity(length)) { fx = 0.0; fz = 1.0; }
            else { fx /= length; fz /= length; }
            double rightX = fz, rightZ = -fx;
            xs = new double[SosusNodeCount];
            zs = new double[SosusNodeCount];
            for (int i = 0; i < SosusNodeCount; i++)
            {
                double offset = i - 1;
                xs[i] = termX + fx * SosusForwardOffsetM + rightX * (offset * SosusLateralSpanM);
                zs[i] = termZ + fz * SosusForwardOffsetM + rightZ * (offset * SosusLateralSpanM);
            }
        }

        /// <summary>
        /// A node that landed ashore or in the shallows moves seaward along forward in 1 km steps (up to 12 km) until the water
        /// is 18 m deep. False when it never is (the node keeps its first place and stays off).
        /// </summary>
        public static bool MarchNodeSeaward(double x, double z, float forwardX, float forwardZ, Func<double, double, float> waterDepth,
            out double nodeX, out double nodeZ)
        {
            nodeX = x;
            nodeZ = z;
            if (waterDepth == null) return false;
            double fx = forwardX, fz = forwardZ;
            double length = Math.Sqrt(fx * fx + fz * fz);
            if (length < 1e-6 || double.IsNaN(length)) { fx = 0.0; fz = 1.0; }
            else { fx /= length; fz /= length; }
            for (float step = 0f; step <= SosusSeawardLimitM + 1f; step += SosusSeawardStepM)
            {
                double px = x + fx * step, pz = z + fz * step;
                float d = waterDepth(px, pz);
                if (!float.IsNaN(d) && d >= SosusMinWaterDepthM)
                {
                    nodeX = px;
                    nodeZ = pz;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Where a node rests: 5 m off the seabed (15 % of the column in shallow water), never above 12 m.</summary>
        public static float SosusNodeDepth(float waterDepthM)
        {
            return waterDepthM <= 0f || float.IsNaN(waterDepthM) ? 0f : Math.Max(12f, Math.Min(waterDepthM - 5f, waterDepthM * 0.85f));
        }

        /// <summary>A facility's health: the parts' hit points left against those first seen, 0..1 (0 without any).</summary>
        public static float HealthRatio(float remainingHitPoints, float initialHitPoints)
        {
            if (!(initialHitPoints > 0f) || float.IsNaN(remainingHitPoints)) return 0f;
            float r = remainingHitPoints / initialHitPoints;
            return r < 0f ? 0f : r > 1f ? 1f : r;
        }

        /// <summary>The node's map tag: S1 / S2 / S3.</summary>
        public static string SosusNodeLabel(int index)
        {
            return index==0?"S1":index==1?"S2":index==2?"S3":"S"+(index+1);
        }
    }
}
