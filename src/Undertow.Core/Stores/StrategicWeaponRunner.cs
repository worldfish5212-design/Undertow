using System;
using Undertow.Content;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>
    /// The strategic weapons' own numbers and geometry (docs/SPEC.md 9.4): Poseidon's two speeds and its depth gate,
    /// the SLB-36's depth gate, apogee and the spread of its six re-entry bodies. Plain arithmetic, checked offline.
    /// </summary>
    internal static class StrategicTrajectory
    {
        internal const float PoseidonCruiseMps = 21.6f;          // 42 kn stealth cruise
        internal const float PoseidonSprintMps = 41.2f;          // 80 kn terminal sprint
        internal const float PoseidonSprintRangeM = 8000f;
        internal const float PoseidonShortTestRangeM = 15000f;
        internal const float PoseidonYieldKt = 2000f;            // 2 Mt
        internal const float PoseidonMaxLaunchDepthM = 550f;
        internal const float PoseidonCruiseDepthM = 120f;
        /// <summary>Poseidon keeps this much water under its keel over a shallow seabed, m.</summary>
        internal const float PoseidonSeabedClearanceM = 6f;
        /// <summary>Poseidon changes speed at no more than this, m/s².</summary>
        internal const float PoseidonAccelMps2 = 1.2f;

        internal const float Slb36MaxLaunchDepthM = 35f;
        internal const int Slb36MirvCount = 3;
        internal const int Slb36DecoyCount = 3;
        internal const float Slb36RvYieldKt = 150f;
        internal const float Slb36RvSpreadM = 350f;
        internal const float Slb36DecoySpreadM = 550f;
        /// <summary>The bus "splits" (its PBV starts letting bodies go) where the dispensing starts: 28 % of the arc (0.0.25; 0.0.24 34 %).</summary>
        internal const float Slb36SplitFraction = Slb36DispenseStartFraction;
        /// <summary>
        /// A live re-entry vehicle's terminal hypersonic speed, m/s (0.0.25): 1.78-1.832 km/s, 1.806 km/s
        /// nominal, fast enough to be hard but slow enough for a high-end SAM to intercept (0.0.24 6.4-6.84 km/s).
        /// </summary>
        internal const float Slb36ReentrySpeedMps = 1806f;
        internal const float Slb36ReentryMinMps = 1780f, Slb36ReentryMaxMps = 1832f;
        /// <summary>The silo door opens this long before the missile moves, s.</summary>
        internal const float Slb36HatchSeconds = .55f;
        /// <summary>How deep in its open silo the SLB-36 starts, m.</summary>
        internal const float Slb36SiloRecessM = 1.8f;
        /// <summary>A Maelstrom moves one onboard Poseidon into an emptied tube in this time, s.</summary>
        internal const float PoseidonReloadSeconds = 90f;

        /// <summary>80 kn on a short run or inside the last 8 km; 42 kn otherwise.</summary>
        internal static float PoseidonTargetSpeedMps(double totalRangeM, double remainingRangeM)
        {
            return totalRangeM <= PoseidonShortTestRangeM || remainingRangeM <= PoseidonSprintRangeM ? PoseidonSprintMps : PoseidonCruiseMps;
        }

        /// <summary>Poseidon leaves from any depth the boat can work at.</summary>
        internal static bool CanLaunchPoseidon(float boatDepthM, float workingDepthM)
        {
            return boatDepthM <= workingDepthM + 5f;
        }

        /// <summary>The SLB-36 leaves from periscope or shallow depth only.</summary>
        internal static bool CanLaunchSlb36(float boatDepthM)
        {
            return boatDepthM <= Slb36MaxLaunchDepthM;
        }

        /// <summary>
        /// The top of the SLB-36's steep near-space ballistic arc for a range, m (0.0.25): 58 km + 0.22 × range held to
        /// 60-75 km, so 60.64 km at 12 km, 66.80 km at 40 km, 71.20 km at 60 km and 75 km from 77.3 km out
        /// (0.0.24: 8.5-12 km; 0.0.23: 550-700 km; 0.0.22: 2.5-22 km).
        /// </summary>
        internal static float Slb36ApogeeMetres(double rangeM)
        {
            return Mathf.Clamp(58000f + (float)rangeM * 0.22f, Slb36ApogeeMinM, Slb36ApogeeMaxM);
        }

        /// <summary>The apogee's band, m (0.0.25; 0.0.24 8.5-12 km).</summary>
        internal const float Slb36ApogeeMinM = 60000f, Slb36ApogeeMaxM = 75000f;

        // ---------------------------------------------------------------- the SLB-36 bus's stages (docs/SPEC.md 9.4)

        /// <summary>The first stage drops off at this fraction of the arc (~22-27 km up, 0.0.25; 0.0.24 14 %).</summary>
        internal const float Slb36Stage1SepFraction = 0.10f;
        /// <summary>The second stage and the clamshell fairing go at this fraction (~44-55 km, near space; 0.0.24 30 %).</summary>
        internal const float Slb36Stage2SepFraction = 0.24f;
        /// <summary>The post-boost vehicle starts letting its six bodies go at this fraction (~49-60 km, gliding on over the ~70 km apogee; 0.0.24 34 %).</summary>
        internal const float Slb36DispenseStartFraction = 0.28f;
        /// <summary>One body leaves the PBV every this many seconds, s.</summary>
        internal const float Slb36ReleaseIntervalSeconds = 0.75f;
        /// <summary>The first stage takes the missile from its breach speed (~20 m/s) to this, m/s ...</summary>
        internal const float Slb36Stage1BurnoutMps = 820f;
        /// <summary>... on a C1 ramp over this long, s (the visual separation cues remain arc-based).</summary>
        internal const float Slb36Stage1BurnSeconds = 34f;
        /// <summary>The second stage takes it on to this, m/s ...</summary>
        internal const float Slb36Stage2BurnoutMps = 1650f;
        /// <summary>... over this long, s (a burn the PBV's own motor finishes when the stage drops off before it is done).</summary>
        internal const float Slb36Stage2BurnSeconds = 28f;
        /// <summary>The PBV glides across the apogee at this speed once the second stage has gone, m/s (6,300 km/h) ...</summary>
        internal const float Slb36BusCruiseSpeedMps = 1750f;
        /// <summary>... less this much vernier recoil for every body it pushes off ahead of it, m/s (1750 -> 1666) ...</summary>
        internal const float Slb36PbvRecoilPerSlotMps = 14f;
        /// <summary>... easing onto its new speed at no more than this, m/s².</summary>
        internal const float Slb36PbvTrimMps2 = 40f;
        /// <summary>A live SLB-36/M leaves its socket this much faster than the PBV, along its nose, m/s ...</summary>
        internal const float Slb36RvPushAheadMps = 65f;
        /// <summary>... and a light SLB-36/E this much faster, m/s: every body glides away ahead of the PBV.</summary>
        internal const float Slb36DecoyPushAheadMps = 210f;
        /// <summary>A light decoy speeds up to no more than this above the thick air (and never less than its own start), m/s.</summary>
        internal const float Slb36DecoySpaceMaxMps = 2240f;
        /// <summary>A decoy leads the warheads above this altitude and feels the thick air below it, m (0.0.25; 0.0.24 4.5 km) ...</summary>
        internal const float DecoyDragAltitudeM = 14000f;
        /// <summary>... and slows towards this speed at the sea, m/s.</summary>
        internal const float DecoyTerminalSpeedMps = 2180f;
        /// <summary>The empty PBV (the fourth decoy) feels the air below this altitude, m (0.0.25; 0.0.24 5.5 km) ...</summary>
        internal const float PbvDragAltitudeM = 18000f;
        /// <summary>... and slows towards this speed at the sea, m/s.</summary>
        internal const float PbvTerminalSpeedMps = 280f;
        /// <summary>The empty PBV comes down this far behind the middle of the aims, m.</summary>
        internal const float PbvDecoyAftOffsetM = 480f;
        /// <summary>Re-entry plasma lights on a body coming down below this altitude, m (0.0.25; 0.0.24 8.5 km).</summary>
        internal const float ReentryPlasmaAltitudeM = 28000f;
        /// <summary>A re-entry curve never peaks above this, m (0.0.25: the ~70 km arc; 0.0.24 13.5 km) ...</summary>
        internal const float ReentryPeakCapM = 82000f;
        /// <summary>
        /// ... and one let go climbing above <see cref="ReentryPeakFloorFromM"/> crests no lower than this (or its own
        /// height), m: the apogee band's floor (0.0.25; 0.0.24 8.5 km).
        /// </summary>
        internal const float ReentryPeakFloorM = 60000f;
        /// <summary>The peak floor holds only for a body let go climbing above this height, m (0.0.25).</summary>
        internal const float ReentryPeakFloorFromM = 20000f;
        /// <summary>The six sockets on the PBV: a ring this far off the axis, m (blender_qa.py slb36_fit) ...</summary>
        internal const float Slb36PbvRingRadiusM = 0.48f;
        /// <summary>... with every body's base on the PBV deck, which lies 2.60 m behind the nose (Unity +z = 5.20 - 2.60).</summary>
        internal const float Slb36PbvDeckZ = 2.60f;
        /// <summary>A live marker (SLB-36/M) and a decoy echo (SLB-36/E) are this long, m (separation manifest).</summary>
        internal const float Slb36MarkerLengthM = 1.65f, Slb36EchoLengthM = 1.35f;
        /// <summary>Six bodies on the PBV.</summary>
        internal const int Slb36SlotCount = 6;

        /// <summary>Where the bus is in its life for its progress along the arc (pure).</summary>
        internal static Slb36BusStage BusStageAt(float loftProgress, bool allReleased)
        {
            if (allReleased) return Slb36BusStage.Retired;
            if (!(loftProgress >= Slb36Stage1SepFraction)) return Slb36BusStage.BoostStage1;
            if (loftProgress < Slb36Stage2SepFraction) return Slb36BusStage.BoostStage2;
            if (loftProgress < Slb36DispenseStartFraction) return Slb36BusStage.FairingJettison;
            return Slb36BusStage.PbvDispensing;
        }

        /// <summary>
        /// The Unity local position of socket <paramref name="slotIndex"/> inside st_slb36 (pure; blender_qa.py
        /// slb36_fit): r = 0.48 m at 60° steps from the top (Blender +Z = Unity +y; Blender +X = Unity -x), each body's
        /// base seated on the deck at z = +2.60 and its pivot at its own mid-length ahead of it. Even slots (0°, 120°,
        /// 240°) carry the 1.65 m SLB-36/M markers (centre z = 3.425), odd slots (60°, 180°, 300°) the 1.35 m SLB-36/E
        /// echoes (centre z = 3.275).
        /// </summary>
        internal static Vector3 PbvMountLocalPosition(int slotIndex)
        {
            int slot = ((slotIndex % Slb36SlotCount) + Slb36SlotCount) % Slb36SlotCount;
            float a = 60f * slot * Mathf.Deg2Rad;
            float length = SlotIsLive(slot) ? Slb36MarkerLengthM : Slb36EchoLengthM;
            return new Vector3(-Slb36PbvRingRadiusM * Mathf.Sin(a), Slb36PbvRingRadiusM * Mathf.Cos(a), Slb36PbvDeckZ + .5f * length);
        }

        /// <summary>Even sockets hold live warheads, odd ones decoys (pure).</summary>
        internal static bool SlotIsLive(int slotIndex)
        {
            return ((slotIndex % 2) + 2) % 2 == 0;
        }

        /// <summary>The model a socket carries (pure).</summary>
        internal static string SlotModel(int slotIndex)
        {
            return SlotIsLive(slotIndex) ? "SLB-36/M" : "SLB-36/E";
        }

        /// <summary>
        /// The order the PBV lets its bodies go: socket 0 (RV1), 1 (decoy 1), 2 (RV2), 3 (decoy 2), 4 (RV3), 5 (decoy 3).
        /// </summary>
        internal static int SlotForRelease(int order)
        {
            return order;
        }

        /// <summary>How many bodies are due after <paramref name="dispenseSeconds"/> s of dispensing (pure): the first at once.</summary>
        internal static int ReleasesDue(float dispenseSeconds)
        {
            if (!(dispenseSeconds >= 0f)) return 0;
            return Mathf.Min(Slb36SlotCount, Mathf.FloorToInt(dispenseSeconds / Slb36ReleaseIntervalSeconds + 1e-4f) + 1);
        }

        /// <summary>
        /// A light decoy's speed in the air (pure): unchanged above 14 km, then dragged down towards 2180 m/s at the
        /// sea on a smoothstep of the height (no kink where the air begins), so it stays ahead of the heavy
        /// spin-stabilised warheads on re-entry.
        /// </summary>
        internal static float DecoyAtmosphericSpeed(float altitudeM, float baseSpeedMps)
        {
            return AtmosphericSpeed(altitudeM, baseSpeedMps, DecoyDragAltitudeM, DecoyTerminalSpeedMps);
        }

        /// <summary>The empty PBV's speed in the air (pure): unchanged above 18 km, then dragged down towards 280 m/s at the sea.</summary>
        internal static float PbvAtmosphericSpeed(float altitudeM, float baseSpeedMps)
        {
            return AtmosphericSpeed(altitudeM, baseSpeedMps, PbvDragAltitudeM, PbvTerminalSpeedMps);
        }

        private static float AtmosphericSpeed(float altitudeM, float baseSpeedMps, float dragAltitudeM, float terminalMps)
        {
            if (!(altitudeM < dragAltitudeM)) return baseSpeedMps;
            if (baseSpeedMps <= terminalMps) return baseSpeedMps;
            float h = Mathf.Clamp01(altitudeM / dragAltitudeM);
            return Mathf.Lerp(terminalMps, baseSpeedMps, h * h * (3f - 2f * h));
        }

        /// <summary>Where the empty PBV comes down (pure): 480 m behind the middle of the aims along the line of flight.</summary>
        internal static GlobalPosition PbvDecoyAimpoint(GlobalPosition centroid, float yawDeg)
        {
            return Offset(centroid, yawDeg + 180f, PbvDecoyAftOffsetM);
        }

        /// <summary>How much faster than the PBV a body leaves its socket, along the PBV's nose (pure), m/s.</summary>
        internal static float PushAheadMps(int slotIndex)
        {
            return SlotIsLive(slotIndex) ? Slb36RvPushAheadMps : Slb36DecoyPushAheadMps;
        }

        /// <summary>
        /// A body's velocity as it leaves socket <paramref name="slotIndex"/> (pure, global m/s): the PBV's own, plus its
        /// push ahead along the nose, plus the spring's <paramref name="lateralMps"/> straight out from its socket
        /// (r = 0.48 m at 60° steps; ±8 m/s at most). <paramref name="right"/> and <paramref name="up"/> are the PBV's.
        /// </summary>
        internal static Vector3 EjectVelocity(Vector3 busVelocity, Vector3 forward, Vector3 right, Vector3 up, int slotIndex, float lateralMps)
        {
            int slot = ((slotIndex % Slb36SlotCount) + Slb36SlotCount) % Slb36SlotCount;
            float a = 60f * slot * Mathf.Deg2Rad;
            Vector3 radial = right * -Mathf.Sin(a) + up * Mathf.Cos(a);
            if (radial.sqrMagnitude > 1e-6f) radial = radial.normalized;
            return busVelocity + forward * PushAheadMps(slot) + radial * lateralMps;
        }

        /// <summary>
        /// Where a body ejected from socket <paramref name="slot"/> appears and starts flying, frame-synchronized with
        /// the PBV's rigidbody (pure, global metres; 0.0.24). It is called inside the PBV's own physics step, after its
        /// motion has advanced to <paramref name="busPos"/> but before PhysX carries the PBV's rigidbody there from
        /// busPos - busVel·dt. The basis is the PBV's own: right = up × forward, up = forward × right.
        /// <paramref name="spawnOrigin"/> is the socket on the PBV's rigidbody as it is now (where the native body is
        /// spawned); <paramref name="motionOrigin"/> = spawnOrigin + velocity·dt is where PhysX puts it at the end of
        /// this same step, push·dt ahead of the PBV's socket at busPos: its motion starts there, so it never snaps back
        /// behind the PBV. <paramref name="velocity"/> is <see cref="EjectVelocity"/>.
        /// </summary>
        internal static void ComputeMirvSyncSpawn(Vector3 busPos, Vector3 busVel, Vector3 busForward, Vector3 busUp, int slot, float dt, float ejectPushMps,
            out Vector3 spawnOrigin, out Vector3 motionOrigin, out Vector3 velocity)
        {
            Vector3 forward = busForward.sqrMagnitude > 1e-8f ? busForward.normalized : Vector3.up;
            Vector3 right = Vector3.Cross(busUp, forward);
            if (right.sqrMagnitude < 1e-8f)
            {
                // an up along the nose: any right across it will do
                right = Vector3.Cross(Vector3.up, forward);
                if (right.sqrMagnitude < 1e-8f) right = Vector3.Cross(Vector3.forward, forward);
            }
            right = right.normalized;
            Vector3 up = Vector3.Cross(forward, right).normalized;
            Vector3 mount = PbvMountLocalPosition(slot);
            Vector3 socketOffset = right * mount.x + up * mount.y + forward * mount.z;
            velocity = EjectVelocity(busVel, forward, right, up, slot, ejectPushMps);
            float stepDt = dt > 1e-4f ? dt : 0.02f;
            spawnOrigin = (busPos - busVel * stepDt) + socketOffset;
            motionOrigin = busPos + socketOffset + (velocity - busVel) * stepDt;
        }

        /// <summary>
        /// The bus's progress along its parabola from what any peer can see (pure): horizontal metres from where it
        /// left the water, its height, its climb and its ground speed. On y = 4A s (1 - s) with s = x / W the ratio
        /// q = (dy/dx)(x/y) = (1 - 2s)/(1 - s) does not depend on A or W, so s = (1 - q)/(2 - q). 0 while it still
        /// rises near the vertical.
        /// </summary>
        internal static float LoftProgressFromState(float horizontalM, float altitudeM, float climbMps, float groundSpeedMps)
        {
            if (!(horizontalM > 1f) || !(altitudeM > 1f) || !(groundSpeedMps > 1f)) return 0f;
            float q = climbMps / groundSpeedMps * horizontalM / altitudeM;
            if (float.IsNaN(q) || q >= 1f) return 0f;
            if (float.IsNegativeInfinity(q)) return 1f;
            return Mathf.Clamp01((1f - q) / (2f - q));
        }

        /// <summary>
        /// Poseidon's running depth over a seabed (global y, negative down): 120 m, or the seabed less its clearance
        /// where the water is shallower; never shallower than the run ceiling.
        /// </summary>
        internal static float PoseidonRunDepthY(float waterDepthM)
        {
            float depth = PoseidonCruiseDepthM;
            if (!float.IsNaN(waterDepthM) && !float.IsInfinity(waterDepthM) && waterDepthM > 0f)
                depth = Mathf.Min(depth, waterDepthM - PoseidonSeabedClearanceM);
            return -Mathf.Max(OrdnanceMotion.RunCeiling + 2f, depth);
        }

        /// <summary>
        /// Where the SLB-36's six bodies go (deterministic): three live warheads on an equilateral triangle 350 m from
        /// the aim point, the first on the line of flight; three decoys 550 m out on the triangle turned 60° from it.
        /// </summary>
        internal static void ComputeMirvTargets(GlobalPosition center, float bearingDeg, out GlobalPosition[] rvs, out GlobalPosition[] decoys)
        {
            rvs = new GlobalPosition[Slb36MirvCount];
            decoys = new GlobalPosition[Slb36DecoyCount];
            for (int i = 0; i < Slb36MirvCount; i++)
                rvs[i] = Offset(center, bearingDeg + 120f * i, Slb36RvSpreadM);
            for (int i = 0; i < Slb36DecoyCount; i++)
                decoys[i] = Offset(center, bearingDeg + 60f + 120f * i, Slb36DecoySpreadM);
        }

        /// <summary>
        /// The six bodies over one to three aim points (deterministic). Three aims: a warhead on each, a decoy 450 m
        /// off each on the triangle turned 60°. Two: two warheads 180 m either side of the first across the line of
        /// flight and one on the second, decoys 450 m off. One (or none): <see cref="ComputeMirvTargets"/>.
        /// </summary>
        internal static void AssignMirvTargets(GlobalPosition[] aimPoints, float bearingDeg, out GlobalPosition[] rvs, out GlobalPosition[] decoys)
        {
            int count = aimPoints == null ? 0 : Math.Min(aimPoints.Length, Slb36MirvCount);
            if (count >= 3)
            {
                rvs = new GlobalPosition[Slb36MirvCount];
                decoys = new GlobalPosition[Slb36DecoyCount];
                for (int i = 0; i < 3; i++)
                {
                    rvs[i] = aimPoints[i];
                    decoys[i] = Offset(aimPoints[i], bearingDeg + 60f + 120f * i, MultiDecoyOffsetM);
                }
                return;
            }
            if (count == 2)
            {
                GlobalPosition a0 = aimPoints[0], a1 = aimPoints[1];
                rvs = new GlobalPosition[] { Offset(a0, bearingDeg - 90f, PairRvOffsetM), Offset(a0, bearingDeg + 90f, PairRvOffsetM), a1 };
                decoys = new GlobalPosition[] { Offset(a0, bearingDeg + 30f, MultiDecoyOffsetM), Offset(a0, bearingDeg + 210f, MultiDecoyOffsetM),
                    Offset(a1, bearingDeg + 60f, MultiDecoyOffsetM) };
                return;
            }
            ComputeMirvTargets(count == 1 ? aimPoints[0] : default(GlobalPosition), bearingDeg, out rvs, out decoys);
        }

        /// <summary>With several aims, a decoy lies this far off its aim, m; two warheads share the first of two aims this far apart each side.</summary>
        internal const float MultiDecoyOffsetM = 450f, PairRvOffsetM = 180f;

        /// <summary>Which aim warhead <paramref name="rvIndex"/> goes for among <paramref name="aimCount"/> (pure; <see cref="AssignMirvTargets"/>).</summary>
        internal static int MirvAimIndex(int aimCount, int rvIndex)
        {
            if (aimCount >= 3) return Mathf.Clamp(rvIndex, 0, 2);
            if (aimCount == 2) return rvIndex < 2 ? 0 : 1;
            return 0;
        }

        /// <summary>Which aim decoy <paramref name="decoyIndex"/> is laid off (pure).</summary>
        internal static int DecoyAimIndex(int aimCount, int decoyIndex)
        {
            return MirvAimIndex(aimCount, decoyIndex);
        }

        /// <summary>The middle of the aims (pure): where the bus's own arc goes. The origin for none.</summary>
        internal static GlobalPosition AimCentroid(GlobalPosition[] aimPoints)
        {
            if (aimPoints == null || aimPoints.Length == 0) return default(GlobalPosition);
            double x = 0.0, y = 0.0, z = 0.0;
            for (int i = 0; i < aimPoints.Length; i++) { x += aimPoints[i].x; y += aimPoints[i].y; z += aimPoints[i].z; }
            int n = aimPoints.Length;
            return new GlobalPosition((float)(x / n), (float)(y / n), (float)(z / n));
        }

        private static GlobalPosition Offset(GlobalPosition center, float bearingDeg, float metres)
        {
            float a = bearingDeg * Mathf.Deg2Rad;
            return new GlobalPosition(center.x + Mathf.Sin(a) * metres, center.y, center.z + Mathf.Cos(a) * metres);
        }

        /// <summary>The re-entry speed of body <paramref name="index"/> of six: earlier live slots get more speed to clear the faster bus.</summary>
        internal static float ReentrySpeed(int index, int count)
        {
            if (count <= 1) return Slb36ReentrySpeedMps;
            if (!SlotIsLive(index)) return Slb36DecoySpaceMaxMps;
            int lastLive = (count - 1) / 2;
            if (lastLive == 0) return Slb36ReentrySpeedMps;
            float u = 1f - Mathf.Clamp01((index / 2) / (float)lastLive);
            return Mathf.Lerp(Slb36ReentryMinMps, Slb36ReentryMaxMps, u);
        }

        /// <summary>Nuclear yield of a model's warhead, kt; 0 = conventional (or a decoy).</summary>
        internal static float YieldKilotons(string model)
        {
            if (model == "Poseidon") return PoseidonYieldKt;
            if (model == "SLB-36/M") return Slb36RvYieldKt;
            return 0f;
        }

        internal static bool IsNuclear(string model) { return YieldKilotons(model) > 0f; }

        /// <summary>
        /// The map exclusion zone around a nuclear aim point, m: the same rule as Nuclear Option's own
        /// Missile.CheckExclusionZone (cube root of the yield in kg of TNT, × 13, × 2). 0 for no yield.
        /// </summary>
        internal static float ExclusionZoneRadiusMetres(float yieldKilotons)
        {
            return yieldKilotons > 0f ? Mathf.Pow(yieldKilotons * 1e6f, 0.3333f) * 13f * 2f : 0f;
        }
        internal static bool IsDecoy(string model) { return model == "SLB-36/E"; }
        internal static bool IsStrategicLaunch(string model) { return model == "Poseidon" || model == "SLB-36"; }
        internal static bool IsStrategic(string model) { return IsStrategicLaunch(model) || model == "SLB-36/M" || model == "SLB-36/E"; }
        /// <summary>A 2 Mt Poseidon raises the mega-tsunami; an air- or surface-burst warhead does not.</summary>
        internal static bool RaisesTsunami(string model) { return model == "Poseidon"; }
    }

    /// <summary>Where an SLB-36 bus is in its life (docs/SPEC.md 9.4).</summary>
    internal enum Slb36BusStage
    {
        /// <summary>On its first stage.</summary>
        BoostStage1,
        /// <summary>The first stage gone, on its second.</summary>
        BoostStage2,
        /// <summary>The second stage and both fairing halves gone: the PBV coasts with its six bodies bared.</summary>
        FairingJettison,
        /// <summary>The PBV lets its bodies go one by one.</summary>
        PbvDispensing,
        /// <summary>Empty: the spent PBV is retired.</summary>
        Retired
    }

    /// <summary>What becomes of a strategic body when its flight ends (docs/SPEC.md 9.4).</summary>
    internal enum StrategicEnd
    {
        /// <summary>No warhead effect: the spent bus.</summary>
        None,
        /// <summary>A small pop: a decoy at its end, or shot down.</summary>
        Fizzle,
        /// <summary>The full nuclear detonation where it is.</summary>
        Nuclear
    }

    /// <summary>
    /// One SLB-36 re-entry body on every peer (docs/SPEC.md 9.4): a live warhead spins about its axis at 720°/s (a
    /// spin-stabilised cone), a decoy tumbles, faster once it is in the dense air under 14 km; both light their
    /// incandescent plasma trail only while they plunge back down below 28 km (never while they climb over the top
    /// of the arc). A live warhead goes off at its impact and also when it is shot down (salvage fuze); a decoy
    /// draws the same fire and fizzles either way.
    /// </summary>
    public sealed class MirvReentryEntity : MonoBehaviour
    {
        /// <summary>A live warhead's spin, degrees per second.</summary>
        internal const float WarheadSpinDegPerSec = 720f;
        /// <summary>The plasma shows below this height, m.</summary>
        internal const float PlasmaAltitudeM = StrategicTrajectory.ReentryPlasmaAltitudeM;
        /// <summary>... and only while the body comes down faster than this, m/s.</summary>
        internal const float PlasmaDescentMps = 30f;

        private MissileTrail plasma;
        private Transform cone;
        private Quaternion rest = Quaternion.identity;
        private float spin, tumble, lastAltitude, climb;
        private bool lit, ended, altitudeKnown;
        public string ModelKey { get; private set; }
        public bool Live { get { return ModelKey == "SLB-36/M"; } }

        /// <summary>
        /// How a body of the given kind ends (pure). The empty SLB-36 PBV flies on as a fourth decoy (0.0.23): it
        /// fizzles however it ends, like a decoy, never with a yield.
        /// </summary>
        internal static StrategicEnd Outcome(string model, bool intercepted, bool reachedTarget, bool fuelOut)
        {
            if (StrategicTrajectory.IsDecoy(model) || model == "SLB-36") return intercepted || reachedTarget || fuelOut ? StrategicEnd.Fizzle : StrategicEnd.None;
            if (StrategicTrajectory.IsNuclear(model)) return intercepted || reachedTarget || fuelOut ? StrategicEnd.Nuclear : StrategicEnd.None;
            return StrategicEnd.None;
        }

        /// <summary>The plasma's height band: between 20 m over the sea and 28 km (pure).</summary>
        internal static bool PlasmaOn(float altitudeAboveSeaM)
        {
            return altitudeAboveSeaM > 20f && altitudeAboveSeaM < PlasmaAltitudeM;
        }

        /// <summary>The plasma burns inside its height band while the body is coming down (pure; climb in m/s, up positive).</summary>
        internal static bool PlasmaOn(float altitudeAboveSeaM, float climbMps)
        {
            return PlasmaOn(altitudeAboveSeaM) && climbMps < -PlasmaDescentMps;
        }

        /// <summary>A decoy's tumble, degrees per second (pure): 140 in thin air, 320 in the dense air under 14 km.</summary>
        internal static float DecoyTumbleRate(float altitudeAboveSeaM)
        {
            return altitudeAboveSeaM < StrategicTrajectory.DecoyDragAltitudeM ? 320f : 140f;
        }

        internal void Bind(string model, GameObject visual)
        {
            ModelKey = model;
            if (!visual) return;
            cone = visual.transform;
            rest = cone.localRotation;
            plasma = OrdnanceEffects.AttachTrail(visual, StockFxProfile.BallisticPiledriver, visualOnly: true);
        }

        private void Update()
        {
            if (ended) return;
            Vector3 p = transform.position;
            float sea = Datum.origin ? Datum.LocalSeaY : 0f;
            float altitude = p.y - sea;
            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                // the height above the sea does not jump with a floating-origin shift: its rate is the body's climb
                if (altitudeKnown) climb = Mathf.Lerp(climb, (altitude - lastAltitude) / dt, Mathf.Clamp01(dt * 8f));
                lastAltitude = altitude;
                altitudeKnown = true;
            }
            if (cone && dt > 0f)
            {
                if (Live)
                {
                    spin = Mathf.Repeat(spin + WarheadSpinDegPerSec * dt, 360f);
                    cone.localRotation = rest * Quaternion.Euler(0f, 0f, spin);
                }
                else if (StrategicTrajectory.IsDecoy(ModelKey))
                {
                    // a light cone off its axis: a roll and a nodding coning motion, wilder in the thick air
                    float rate = DecoyTumbleRate(altitude);
                    spin = Mathf.Repeat(spin + rate * dt, 360f);
                    tumble += dt * (altitude < StrategicTrajectory.DecoyDragAltitudeM ? 4.2f : 2.2f);
                    float nod = altitude < StrategicTrajectory.DecoyDragAltitudeM ? 9f : 4f;
                    cone.localRotation = rest * Quaternion.Euler(nod * Mathf.Sin(tumble), nod * Mathf.Cos(1.3f * tumble), spin);
                }
            }
            if (!plasma) return;
            bool on = PlasmaOn(altitude, climb);
            if (on != lit)
            {
                lit = on;
                plasma.Burn(on);
            }
        }

        internal void End()
        {
            if (ended) return;
            ended = true;
            if (plasma) plasma.Detach();
        }

        private void OnDisable() { End(); }
    }

    /// <summary>
    /// The strategic part of a <see cref="TorpedoRun"/> on the server (docs/SPEC.md 9.4): Poseidon's depth and its
    /// two speeds, and the SLB-36 PBV letting its three live warheads and three decoys go one by one, every 0.75 s,
    /// each off its own socket ahead of the PBV's nose (RV +65 m/s, decoy +210 m/s), onto one to three aim points;
    /// every push costs the PBV 14 m/s of vernier recoil.
    /// </summary>
    public sealed class StrategicWeaponRunner : MonoBehaviour
    {
        /// <summary>Each body's spring pushes it straight out from its socket this fast (on top of its push ahead), m/s.</summary>
        internal const float EjectPushMps = 8f;

        private TorpedoRun run;
        private double totalRange = -1.0;
        private MirvAimEntry[] aims;
        private bool[] releasedSlots = new bool[StrategicTrajectory.Slb36SlotCount];
        private float dispenseClock;
        private bool bearingSet;
        private float bearing;
        internal string Model { get; private set; }
        internal int SpawnedBodies { get; private set; }
        /// <summary>How many bodies have left the PBV.</summary>
        internal int ReleasedCount { get; private set; }
        internal static bool LivePayload(string model, int released)
        {
            if (model != "SLB-36") return model == "SLB-36/M";
            for (int i = released; i < StrategicTrajectory.Slb36SlotCount; ++i)
                if (StrategicTrajectory.SlotIsLive(StrategicTrajectory.SlotForRelease(i))) return true;
            return false;
        }

        internal bool AllReleased { get { return ReleasedCount >= StrategicTrajectory.Slb36SlotCount; } }
        internal MirvAimEntry[] Aims { get { return aims; } }

        internal static StrategicWeaponRunner Attach(TorpedoRun run, string model)
        {
            var runner = run.gameObject.GetComponent<StrategicWeaponRunner>() ?? run.gameObject.AddComponent<StrategicWeaponRunner>();
            runner.run = run;
            runner.Model = model;
            return runner;
        }

        /// <summary>The one to three points (or units) the SLB-36's warheads go for.</summary>
        internal void SetAims(MirvAimEntry[] targets)
        {
            aims = MirvAimEntry.Compact(targets);
        }

        /// <summary>Poseidon: shapes the goal it steers for (depth) and sets its speed for the distance still to go.</summary>
        internal Vector3 ShapePoseidonGoal(OrdnanceMotion motion, Vector3 goal, Vector3 start, float waterDepth, bool homing)
        {
            if (motion == null) return goal;
            double remaining = motion.HorizontalDistance(goal);
            if (totalRange < 0.0)
            {
                double dx = goal.x - start.x, dz = goal.z - start.z;
                totalRange = Math.Sqrt(dx * dx + dz * dz);
            }
            motion.SetCruiseOverride(StrategicTrajectory.PoseidonTargetSpeedMps(totalRange, remaining), StrategicTrajectory.PoseidonAccelMps2);
            // deep and quiet until the last two kilometres, then up to what it is going for
            if (remaining > 2000.0 || !homing) goal.y = StrategicTrajectory.PoseidonRunDepthY(waterDepth);
            return goal;
        }

        /// <summary>
        /// One step of the PBV's dispensing: the bodies now due leave their sockets (the first at once, then one every
        /// 0.75 s). True once all six have gone.
        /// </summary>
        internal bool StepDispense(SubmarinePlatform boat, Unit sender, OrdnanceMotion bus, GlobalPosition fallbackAim, Slb36StageRig rig, float dt)
        {
            if (bus == null) return true;
            if (AllReleased) return true;
            int due = StrategicTrajectory.ReleasesDue(dispenseClock);
            if (dt > 0f) dispenseClock += dt;
            if (ReleasedCount >= due) return false;
            GlobalPosition[] rvs, decoys;
            Targets(bus, fallbackAim, out rvs, out decoys);
            while (ReleasedCount < due && !AllReleased)
            {
                int slot = StrategicTrajectory.SlotForRelease(ReleasedCount);
                ReleaseSlot(boat, sender, bus, rig, slot, rvs, decoys, dt);
            }
            return AllReleased;
        }

        /// <summary>
        /// Every body still on the PBV leaves at once (the arc ran out before the dispensing was done, or a plain
        /// one-shot split): three live warheads and three decoys, each its own run with its own native body.
        /// </summary>
        internal int Split(SubmarinePlatform boat, Unit sender, OrdnanceMotion bus, GlobalPosition aim)
        {
            return Split(boat, sender, bus, aim, null);
        }

        internal int Split(SubmarinePlatform boat, Unit sender, OrdnanceMotion bus, GlobalPosition aim, Slb36StageRig rig)
        {
            return Split(boat, sender, bus, aim, rig, Time.fixedDeltaTime);
        }

        /// <summary>The same inside a physics step of <paramref name="dt"/> s (the bodies spawn frame-synchronized with the PBV).</summary>
        internal int Split(SubmarinePlatform boat, Unit sender, OrdnanceMotion bus, GlobalPosition aim, Slb36StageRig rig, float dt)
        {
            if (bus == null) return 0;
            GlobalPosition[] rvs, decoys;
            if (aims == null || aims.Length <= 1) StrategicTrajectory.ComputeMirvTargets(aim, BearingFor(bus), out rvs, out decoys);
            else Targets(bus, aim, out rvs, out decoys);
            int made = 0;
            for (int slot = 0; slot < StrategicTrajectory.Slb36SlotCount; slot++)
            {
                if (releasedSlots[slot]) continue;
                GlobalPosition target;
                Unit lockOn;
                Vector3 lockOffset;
                SlotTarget(slot, rvs, decoys, out target, out lockOn, out lockOffset);
                Vector3 spawnAt, motionAt, velocity;
                SlotLaunch(bus, rig, slot, dt, out spawnAt, out motionAt, out velocity);
                releasedSlots[slot] = true;
                ReleasedCount++;
                bus.ApplyPbvRecoil(StrategicTrajectory.Slb36PbvRecoilPerSlotMps);
                var profile = OrdnanceProfile.Reentry(StrategicTrajectory.ReentrySpeed(slot, StrategicTrajectory.Slb36SlotCount));
                if (TorpedoRun.BeginMirv(boat, sender, StrategicTrajectory.SlotModel(slot), profile, spawnAt, motionAt, velocity, target, run, lockOn, lockOffset)) made++;
            }
            SpawnedBodies += made;
            return made;
        }

        private void ReleaseSlot(SubmarinePlatform boat, Unit sender, OrdnanceMotion bus, Slb36StageRig rig, int slot, GlobalPosition[] rvs, GlobalPosition[] decoys, float dt)
        {
            GlobalPosition target;
            Unit lockOn;
            Vector3 lockOffset;
            SlotTarget(slot, rvs, decoys, out target, out lockOn, out lockOffset);
            Vector3 spawnAt, motionAt, velocity;
            SlotLaunch(bus, rig, slot, dt, out spawnAt, out motionAt, out velocity);
            releasedSlots[slot] = true;
            ReleasedCount++;
            // the push ahead costs the PBV a little of its own way (vernier recoil): 1750 -> 1666 m/s over the six
            bus.ApplyPbvRecoil(StrategicTrajectory.Slb36PbvRecoilPerSlotMps);
            var profile = OrdnanceProfile.Reentry(StrategicTrajectory.ReentrySpeed(slot, StrategicTrajectory.Slb36SlotCount));
            if (TorpedoRun.BeginMirv(boat, sender, StrategicTrajectory.SlotModel(slot), profile, spawnAt, motionAt, velocity, target, run, lockOn, lockOffset)) SpawnedBodies++;
        }

        /// <summary>The bearing the spread is laid along: the bus's heading when the first body goes, kept from then on.</summary>
        private float BearingFor(OrdnanceMotion bus)
        {
            if (!bearingSet) { bearing = bus.YawDeg; bearingSet = true; }
            return bearing;
        }

        /// <summary>Where the six bodies go now: from the aims (each unit where it is now), or the bus's own aim.</summary>
        private void Targets(OrdnanceMotion bus, GlobalPosition fallbackAim, out GlobalPosition[] rvs, out GlobalPosition[] decoys)
        {
            GlobalPosition[] points = CurrentAimPoints(fallbackAim);
            StrategicTrajectory.AssignMirvTargets(points, BearingFor(bus), out rvs, out decoys);
        }

        private GlobalPosition[] CurrentAimPoints(GlobalPosition fallbackAim)
        {
            if (aims == null || aims.Length <= 1) return new GlobalPosition[] { fallbackAim };
            var points = new GlobalPosition[aims.Length];
            for (int i = 0; i < aims.Length; i++) points[i] = aims[i].CurrentPoint();
            return points;
        }

        /// <summary>A socket's aim point, and the unit (with the offset from it) a live warhead follows when its aim was a unit.</summary>
        private void SlotTarget(int slot, GlobalPosition[] rvs, GlobalPosition[] decoys, out GlobalPosition target, out Unit lockOn, out Vector3 lockOffset)
        {
            int index = slot / 2;
            bool live = StrategicTrajectory.SlotIsLive(slot);
            target = live ? rvs[Mathf.Clamp(index, 0, rvs.Length - 1)] : decoys[Mathf.Clamp(index, 0, decoys.Length - 1)];
            lockOn = null;
            lockOffset = Vector3.zero;
            if (!live) return;
            int count = aims == null ? 0 : aims.Length;
            Unit unit = null;
            GlobalPosition from = default(GlobalPosition);
            if (count >= 1)
            {
                MirvAimEntry aim = aims[StrategicTrajectory.MirvAimIndex(count, index)];
                unit = aim.TargetUnit;
                if (unit && !unit.disabled) from = aim.CurrentPoint();
            }
            if (!unit || unit.disabled) return;
            lockOn = unit;
            lockOffset = new Vector3(target.x - from.x, 0f, target.z - from.z);
        }

        /// <summary>
        /// Where a body starts and how it moves (0.0.24): off its own socket on the PBV's rigidbody as it is in this
        /// physics step (<see cref="StrategicTrajectory.ComputeMirvSyncSpawn"/>), never off the interpolated visual rig,
        /// which lags a step or two behind. The rig only loses its mounted model, puffs and wobbles. The velocity is the
        /// PBV's, plus its push ahead along the PBV's nose (RV +65 m/s, decoy +210 m/s: never slower than the PBV) and its
        /// 8 m/s spring straight out from the socket. Global metres.
        /// </summary>
        private static void SlotLaunch(OrdnanceMotion bus, Slb36StageRig rig, int slot, float dt, out Vector3 spawnOrigin, out Vector3 motionOrigin, out Vector3 velocity)
        {
            if (rig)
            {
                Vector3 unusedPos;
                Quaternion unusedRot;
                rig.EjectPayloadSlot(slot, out unusedPos, out unusedRot);
            }
            StrategicTrajectory.ComputeMirvSyncSpawn(bus.Position, bus.Velocity, bus.Forward, bus.Up, slot, dt, EjectPushMps,
                out spawnOrigin, out motionOrigin, out velocity);
        }
    }
}
