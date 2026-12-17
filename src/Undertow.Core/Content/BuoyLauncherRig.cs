using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>
    /// Core 0.0.33: the sonobuoy launchers' moving parts.
    /// <para>UT_Skua (Skua MR-7): three recessed 10-cell rotary launcher drums in the aft belly (art/skua/design.json BuoyPort:
    /// s = 14.56 / 15.30 / 16.04, 0.74 m pitch, r = 0.30 m), each with a rotating carousel of ten buoy canisters on a 0.21 m bolt
    /// circle and twin belly shutters. Drops cycle drum 0 -> 1 -> 2 -> 0: the drum's shutters swing open 82 deg in 0.22 s, the
    /// buoy leaves its bottom firing port, the carousel indexes 36 deg (0.28 s, eased), and the shutters close 0.35 s after
    /// standing open 1.8 s past that drum's last drop.</para>
    /// <para>UT_Angler (SH-52): a flush 5 x 5 port-side launch-tube rack 1.0 m forward of the dipping well, laid on the art's own
    /// tube bank (art/angler/design.json Int_BuoyTubes: s = 4.6, y = -1.0364, z = 2.05, 0.17 m pitch, r = 0.066 m), in the
    /// leaning cabin wall's plane (rows stacked along v = [0, 0.376, 0.927]). A dark bezel with chamfered fore/aft deflector
    /// lips frames 25 recessed tube sleeves, each showing a colour-coded canister end-cap (orange passive, cyan active, amber
    /// BT) or, once fired, its dark empty bore. A drop fires one tube: its cap vanishes, a 0.55 m canister slides out along
    /// that tube's outboard-downward axis (0.22 s stroke) and the puff comes from that tube's muzzle; the buoy itself is
    /// kicked down and out to port, clear of the gear.</para>
    /// Model space (Unity): x starboard, y up, z to the nose. The rigs hang under the art's own nodes (UT_Anchor_Bay /
    /// UT_DipExit) so they follow the model's scale; without those, under the aircraft at the art's coordinates.
    /// </summary>
    public sealed class BuoyLauncherRig : MonoBehaviour
    {
        public const int SkuaDrumCount = 3;
        public const int SkuaCellsPerDrum = 10;
        public const float SkuaIndexStepDeg = 36f;
        /// <summary>Carousel indexing time per drop, s.</summary>
        public const float SkuaIndexSec = .28f;
        public const float SkuaShutterOpenSec = .22f, SkuaShutterHoldSec = 1.8f, SkuaShutterCloseSec = .35f, SkuaShutterAngleDeg = 82f;
        public const float AnglerFlapOpenSec = .18f, AnglerFlapHoldSec = 1.4f, AnglerFlapCloseSec = .30f, AnglerFlapAngleDeg = 68f;
        /// <summary>Ejection velocity relative to the aircraft, m/s (SPEC 22.1: Angler -4.5 down + -1.2 port).</summary>
        public const float SkuaEjectSpeed = 5.0f, AnglerEjectDown = 4.5f, AnglerEjectPort = 1.2f;
        /// <summary>
        /// A drop on a shut (or barely open) shutter starts it this far into its opening stroke, so it is already visibly
        /// swinging (about 42 % open) on the frame the puff and the buoy appear.
        /// </summary>
        public const float ShutterKickFraction = .45f;
        public const float DrumRadius = .30f, CellBoltCircle = .21f;

        /// <summary>The drums' centres from UT_Anchor_Bay along the aircraft's -Z (aft), m: s = 14.56 / 15.30 / 16.04 less the bay's 10.85.</summary>
        public static readonly float[] SkuaDrumAftOfBay = { 3.71f, 4.45f, 5.19f };
        /// <summary>The belly's height at each drum from UT_Anchor_Bay (Fuselage loft bot 1.25 at s 13.6 to 1.62 at s 16.4, bay at 2.19), m.</summary>
        public static readonly float[] SkuaDrumBellyBelowBay = { .813f, .715f, .616f };
        /// <summary>The belly's rise aft over the drums (atan(0.37 / 2.8)), deg.</summary>
        public const float SkuaBellySlopeDeg = 7.53f;
        /// <summary>UT_Anchor_Bay in model space when the art's node is missing (design origin 10.40 aft of the nose, 2.27 up).</summary>
        public static readonly Vector3 SkuaBayFallback = new Vector3(0f, -.08f, -.45f);
        /// <summary>The chute's root from UT_DipExit (port, just below, 1.0 m forward), m; and UT_DipExit's model-space fallback.</summary>
        public static readonly Vector3 AnglerChuteFromDipExit = new Vector3(-1.02f, -.05f, 1.0f);
        public static readonly Vector3 AnglerDipExitFallback = new Vector3(0f, -1.0f, 0f);
        /// <summary>The firing port in a drum's frame (the aft cell, just below the carousel face), and the chute's mouth in its frame.</summary>
        public static readonly Vector3 SkuaFiringPortLocal = new Vector3(0f, -.05f, -CellBoltCircle);
        public static readonly Vector3 AnglerMouthLocal = new Vector3(-.22f, -.27f, 0f);

        // ---- UT_Angler 5 x 5 rack (0.0.33 Track A art pass). The chute / flap constants above are kept for compatibility only.
        public const int AnglerRackColumns = 5, AnglerRackRows = 5, AnglerCellCount = 25;
        /// <summary>Cell contents: an empty bore, or a passive (DIFAR), active (DICASS) or bathythermograph canister.</summary>
        public const int AnglerCellEmpty = 0, AnglerCellPassive = 1, AnglerCellActive = 2, AnglerCellBathy = 3;
        /// <summary>Standard colour mix for a generic full rack.</summary>
        public const int AnglerDefaultPassive = 18, AnglerDefaultActive = 5, AnglerDefaultBathy = 2;
        public const float AnglerRackOutboardClearanceM = 0.038f;
        internal const float AnglerSkirtDepthM = 0.044f;
        internal const float AnglerFrameHalfM = .45f, AnglerLipHalfM = .52f, AnglerLipEndM = .60f;
        internal const float AnglerPlateX = AnglerCellFaceX;
        internal const float AnglerInsertBaseY = .001f;
        public const float AnglerCellPitch = .17f, AnglerTubeRadius = .066f;
        /// <summary>Seat in the rack frame. Face depths are measured outwards, perpendicular to the wall.</summary>
        public const float AnglerCellFaceX = -.01f;
        public const float AnglerCapRadius = .050f, AnglerBoreRadius = .052f;
        public const float AnglerCapFaceY = .010f, AnglerSleeveFaceY = .022f;
        public const int AnglerRimSegments = 12;
        /// <summary>The ejected canister's tube stroke, s; its length, m; its exit speed along the tube, m/s (|(-4.5, -1.2)|).</summary>
        public const float AnglerEjectSlideSec = .22f, AnglerCanisterLength = .55f, AnglerCanisterSpeed = 4.66f;
        public const float AnglerCanisterHideSec = AnglerEjectSlideSec;

        public static float AnglerCapClearanceOverFuselageMm(float outboardClearanceM, float frozenTubeEndProtrusionM)
        {
            return (outboardClearanceM - frozenTubeEndProtrusionM) * 1000f;
        }

        public static bool IsRackSlideActive(float elapsedSec, float slideDurationSec)
        {
            return elapsedSec >= 0f && elapsedSec < slideDurationSec;
        }
        /// <summary>How far the fired tube's muzzle seal ring kicks out along the tube while the ejector stands open, m.</summary>
        public const float AnglerSleeveKick = .012f;
        /// <summary>The rack's centre from UT_DipExit (Int_BuoyTubes at [4.6, -1.0364, 2.05] less the well mouth at [5.6, 0, 1.86]), model space, m.</summary>
        public static readonly Vector3 AnglerRackFromDipExit = new Vector3(-1.0364f, .19f, 1.0f);
        /// <summary>The leaning port wall's "up" (Int_BuoyTubes v = [0, 0.376, 0.927] in the art's axes), model space.</summary>
        public static readonly Vector3 AnglerRackWallUp = new Vector3(.376f, .927f, 0f);
        /// <summary>The tubes' outboard (muzzle-ward) axis: Int_BuoyTubes normal [0, 0.985, 0.174] reversed, model space.</summary>
        public static readonly Vector3 AnglerTubeOutboard = new Vector3(-.985f, -.174f, 0f);

        private sealed class Drum
        {
            public Transform Root, Wheel, ShutterL, ShutterR;
            public int Completed;
            public float TriggerAt = float.NegativeInfinity, IndexAt = float.NegativeInfinity;
            /// <summary>The carousel's angle when its current index began, and the cell it is easing to, deg (0..360).</summary>
            public float FromAngleDeg, TargetAngleDeg;
        }

        private Aircraft aircraft;
        private bool skua, built;
        private int nextDrum, activeDrum, dropsAnimated, searches;
        private float nextSearch;
        private readonly List<Drum> drums = new List<Drum>();
        // UT_Angler rack: the rack frame (+Z fore, +Y up the leaning wall, -X out of the skin), its 25 caps and sleeves
        private Transform rack;
        private sealed class CanisterSlot
        {
            internal Transform Root;
            internal Renderer Body;
            internal int Cell = -1;
            internal float Start;
        }
        private struct Replay
        {
            internal int Cell, Paint;
            internal byte DepthIndex;
        }
        private readonly CanisterSlot[] canisters = new CanisterSlot[4];
        private readonly List<Replay> pendingReplays = new List<Replay>(4);
        private readonly float[] sleeveStarts = new float[AnglerCellCount];
        private readonly GameObject[] cellBores = new GameObject[AnglerCellCount];
        private readonly GameObject[] cellCaps = new GameObject[AnglerCellCount];
        private readonly Renderer[] cellCapRenderers = new Renderer[AnglerCellCount];
        private readonly Transform[] cellSleeves = new Transform[AnglerCellCount];
        private readonly Material[] cellPaints = new Material[4];
        private int[] cellTypes;
        private bool loadSynced;
        private int equippedStamp;
        internal int Passive { get; private set; }
        internal int Active { get; private set; }
        internal int Bt { get; private set; }
        internal bool LoadSynced { get { return loadSynced; } }
        private readonly Vector3 tubeAxisLocal = AnglerTubeAxisRackLocal();
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();

        public int ActiveDrumIndex { get { return activeDrum; } }
        public int DropsAnimated { get { return dropsAnimated; } }
        public bool IsRotary { get { return skua; } }
        public bool Built { get { return built; } }
        internal Transform RackFrame { get { return rack; } }

        // Project back from the kicked sleeve to the cap plane, then advance the full stroke.
        internal static Vector3 AnglerHandoffLocal(Vector3 muzzleLocal)
        {
            Vector3 axis = AnglerTubeAxisRackLocal();
            float stroke = EjectionSlideOffset(AnglerEjectSlideSec, AnglerCanisterSpeed, AnglerEjectSlideSec);
            float toMuzzle = (muzzleLocal.x - (AnglerCellFaceX - AnglerCapFaceY)) / axis.x;
            return muzzleLocal + axis * (stroke - toMuzzle);
        }
        /// <summary>UT_Angler: how many of the 25 tubes show a loaded canister.</summary>
        public int AnglerLoadedCells
        {
            get
            {
                if (cellTypes == null) return 0;
                int n = 0;
                for (int i = 0; i < cellTypes.Length; i++) if (cellTypes[i] != AnglerCellEmpty) n++;
                return n;
            }
        }

        // ---------------------------------------------------------------- pure kinematics (offline-testable, no engine calls)

        /// <summary>The carousel's resting angle after <paramref name="completedDropsOnDrum"/> drops: 36 deg a cell, 0..360.</summary>
        public static float RotaryDrumIndexAngle(int completedDropsOnDrum)
        {
            int n = Math.Max(0, completedDropsOnDrum);
            return (n * SkuaIndexStepDeg) % 360f;
        }

        /// <summary>
        /// The carousel's angle <paramref name="sinceIndexSec"/> into indexing for drop <paramref name="completedDropsOnDrum"/>:
        /// eased out from the previous cell to the new one over <paramref name="indexSec"/>, 0..360 deg.
        /// </summary>
        public static float RotaryDrumAnimatedAngle(int completedDropsOnDrum, float sinceIndexSec, float indexSec)
        {
            int n = Math.Max(0, completedDropsOnDrum);
            if (n == 0) return 0f;
            float u = indexSec > 0f && !float.IsNaN(sinceIndexSec) ? Math.Max(0f, Math.Min(1f, sinceIndexSec / indexSec)) : 1f;
            float ease = 1f - (1f - u) * (1f - u) * (1f - u);
            float a = ((n - 1) % SkuaCellsPerDrum) * SkuaIndexStepDeg + SkuaIndexStepDeg * ease;
            return a % 360f;
        }

        /// <summary>
        /// The carousel's angle <paramref name="sinceIndexSec"/> into an index that started at <paramref name="fromDeg"/> and
        /// turns <paramref name="deltaDeg"/> on (pure): the same cubic ease-out as <see cref="RotaryDrumAnimatedAngle"/>, so a
        /// re-index that starts mid-turn carries on from where the carousel visibly is. 0..360 deg.
        /// </summary>
        public static float InterpolateDrumAngle(float fromDeg, float deltaDeg, float sinceIndexSec, float indexSec)
        {
            float from = float.IsNaN(fromDeg) || float.IsInfinity(fromDeg) ? 0f : fromDeg;
            float delta = float.IsNaN(deltaDeg) || float.IsInfinity(deltaDeg) ? 0f : deltaDeg;
            float u = indexSec > 0f && !float.IsNaN(sinceIndexSec) ? Math.Max(0f, Math.Min(1f, sinceIndexSec / indexSec)) : 1f;
            float ease = 1f - (1f - u) * (1f - u) * (1f - u);
            return WrapDeg(from + delta * ease);
        }

        /// <summary>The forward (positive) turn from <paramref name="fromDeg"/> to <paramref name="toDeg"/>, 0..360 deg (pure).</summary>
        public static float ForwardTurnDeg(float fromDeg, float toDeg)
        {
            if (float.IsNaN(fromDeg) || float.IsNaN(toDeg) || float.IsInfinity(fromDeg) || float.IsInfinity(toDeg)) return 0f;
            return WrapDeg(toDeg - fromDeg);
        }

        private static float WrapDeg(float a)
        {
            float w = a % 360f;
            if (w < 0f) w += 360f;
            return w >= 360f ? 0f : w;
        }

        private static float Smooth(float x)
        {
            float u = Math.Max(0f, Math.Min(1f, x));
            return u * u * (3f - 2f * u);
        }

        /// <summary>
        /// A shutter's opening 0..1 at <paramref name="timeSinceTrigger"/>: smooth-stepped open over <paramref name="openSec"/>,
        /// held at 1 for <paramref name="holdSec"/>, smooth-stepped closed over <paramref name="closeSec"/>, then 0.
        /// </summary>
        public static float ShutterOpenFraction(float timeSinceTrigger, float openSec, float holdSec, float closeSec)
        {
            float t = timeSinceTrigger;
            if (float.IsNaN(t) || t < 0f || float.IsInfinity(t)) return 0f;
            float o = Math.Max(0f, openSec), h = Math.Max(0f, holdSec), c = Math.Max(0f, closeSec);
            if (t < o) return Smooth(t / o);
            if (t <= o + h) return 1f;
            if (t < o + h + c) return 1f - Smooth((t - o - h) / c);
            return 0f;
        }

        /// <summary>
        /// The time-since-trigger to carry on from when a drop re-triggers a shutter that is already moving (pure): opening keeps
        /// its progress, standing open restarts the hold, closing turns round at the same opening (smooth-step is symmetric).
        /// </summary>
        public static float RetriggerElapsed(float timeSinceTrigger, float openSec, float holdSec, float closeSec)
        {
            float t = timeSinceTrigger;
            float o = Math.Max(0f, openSec), h = Math.Max(0f, holdSec), c = Math.Max(0f, closeSec);
            if (float.IsNaN(t) || float.IsInfinity(t) || t < 0f || t >= o + h + c) return 0f;
            if (t < o) return t;
            if (t <= o + h) return o;
            float v = c > 0f ? (t - o - h) / c : 1f;
            return o * Math.Max(0f, Math.Min(1f, 1f - v));
        }

        /// <summary>
        /// The time-since-trigger a drop starts a shutter's timeline at (pure): as <see cref="RetriggerElapsed"/>, but a shutter
        /// that is shut (past open + hold + close) or less than <see cref="ShutterKickFraction"/> open is kicked straight to
        /// <see cref="ShutterKickFraction"/> x <paramref name="openSec"/> into its opening stroke (never backwards).
        /// </summary>
        public static float DropTriggerElapsed(float timeSinceTrigger, float openSec, float holdSec, float closeSec)
        {
            float elapsed = RetriggerElapsed(timeSinceTrigger, openSec, holdSec, closeSec);
            float t = timeSinceTrigger;
            float o = Math.Max(0f, openSec), h = Math.Max(0f, holdSec), c = Math.Max(0f, closeSec);
            bool shut = float.IsNaN(t) || float.IsInfinity(t) || t < 0f || t >= o + h + c
                || ShutterOpenFraction(t, openSec, holdSec, closeSec) < ShutterKickFraction;
            return shut ? Math.Max(elapsed, o * ShutterKickFraction) : elapsed;
        }

        /// <summary>
        /// How far a buoy has moved along its ejection axis <paramref name="elapsedSec"/> after release (pure), m: it accelerates
        /// evenly from rest to <paramref name="ejectSpeedMps"/> over the tube stroke <paramref name="slideDurationSec"/>, then runs on
        /// at that speed (continuous in position and velocity).
        /// </summary>
        public static float EjectionSlideOffset(float elapsedSec, float ejectSpeedMps, float slideDurationSec)
        {
            if (float.IsNaN(elapsedSec) || elapsedSec <= 0f || float.IsNaN(ejectSpeedMps)) return 0f;
            if (!(slideDurationSec > 0f)) return ejectSpeedMps * elapsedSec;
            if (elapsedSec < slideDurationSec) return .5f * ejectSpeedMps * elapsedSec * elapsedSec / slideDurationSec;
            return .5f * ejectSpeedMps * slideDurationSec + ejectSpeedMps * (elapsedSec - slideDurationSec);
        }

        /// <summary>The drum the next drop fires from (pure): drums take turns 0 -> 1 -> 2 -> 0.</summary>
        public static int NextDrumAfter(int drum)
        {
            int d = drum < 0 ? 0 : drum % SkuaDrumCount;
            return (d + 1) % SkuaDrumCount;
        }

        /// <summary>The drum's centre from UT_Anchor_Bay in model space (pure): along the belly centreline, aft and up to the skin.</summary>
        public static Vector3 SkuaDrumOffsetFromBay(int drum)
        {
            int d = Math.Max(0, Math.Min(SkuaDrumCount - 1, drum));
            return new Vector3(0f, -SkuaDrumBellyBelowBay[d], -SkuaDrumAftOfBay[d]);
        }

        /// <summary>A canister cap's place on the carousel (pure, carousel frame, before the carousel's own turn): cell 0 aft.</summary>
        public static Vector3 SkuaCellLocal(int cell)
        {
            double a = (cell % SkuaCellsPerDrum) * SkuaIndexStepDeg * Math.PI / 180.0;
            return new Vector3((float)(-Math.Sin(a) * CellBoltCircle), 0f, (float)(-Math.Cos(a) * CellBoltCircle));
        }

        /// <summary>
        /// The standard UT_Angler rack load (pure): 25 cells in reading order (row 0 at the top, column 0 forward), passive
        /// canisters first, then active, then BT; 0 = empty, 1 = passive, 2 = active, 3 = BT. Negative counts are 0 and the
        /// total is capped to 25 (passive first, then active, then BT).
        /// </summary>
        public static int[] BuildAnglerCellTypes(int passiveCount, int activeCount, int btCount)
        {
            var cells = new int[AnglerCellCount];
            int p = Math.Max(0, Math.Min(AnglerCellCount, passiveCount));
            int a = Math.Max(0, Math.Min(AnglerCellCount - p, activeCount));
            int t = Math.Max(0, Math.Min(AnglerCellCount - p - a, btCount));
            int k = 0;
            for (int i = 0; i < p; i++) cells[k++] = AnglerCellPassive;
            for (int i = 0; i < a; i++) cells[k++] = AnglerCellActive;
            for (int i = 0; i < t; i++) cells[k++] = AnglerCellBathy;
            return cells;
        }

        /// <summary>
        /// The rack after a re-count (pure): tubes that still hold the right canisters keep them, a type with too many loses
        /// its highest-numbered cells (the ones a drop fires first), and a type with too few is refilled into its own place in
        /// the standard layout first, then into any empty tube. Without a valid <paramref name="current"/> (25 cells), the
        /// standard layout (<see cref="BuildAnglerCellTypes"/>).
        /// </summary>
        public static int[] ReconcileAnglerCells(int[] current, int passiveCount, int activeCount, int btCount)
        {
            int[] want = BuildAnglerCellTypes(passiveCount, activeCount, btCount);
            if (current == null || current.Length != AnglerCellCount) return want;
            var wantCount = new int[4];
            var have = new int[4];
            var cells = new int[AnglerCellCount];
            for (int i = 0; i < AnglerCellCount; i++)
            {
                wantCount[want[i]]++;
                int c = current[i];
                cells[i] = c >= AnglerCellPassive && c <= AnglerCellBathy ? c : AnglerCellEmpty;
                have[cells[i]]++;
            }
            for (int i = AnglerCellCount - 1; i >= 0; i--)
            {
                int c = cells[i];
                if (c != AnglerCellEmpty && have[c] > wantCount[c]) { cells[i] = AnglerCellEmpty; have[c]--; }
            }
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < AnglerCellCount; i++)
                {
                    if (cells[i] != AnglerCellEmpty) continue;
                    int c = pass == 0 ? want[i] : FirstShortType(have, wantCount);
                    if (c != AnglerCellEmpty && have[c] < wantCount[c]) { cells[i] = c; have[c]++; }
                }
            return cells;
        }

        private static int FirstShortType(int[] have, int[] want)
        {
            for (int c = AnglerCellPassive; c <= AnglerCellBathy; c++) if (have[c] < want[c]) return c;
            return AnglerCellEmpty;
        }

        /// <summary>
        /// The rack cell type of a buoy type index (pure). The index is <c>(int)Acoustics.BuoyType</c> as passed to
        /// <see cref="NotifyDrop"/>: 0 Passive (SB-P / DIFAR) -> 1, 1 Active (SB-A / DICASS) -> 2, 2 Bathy (SB-T / BT) -> 3;
        /// anything else -> 0 (no preference).
        /// </summary>
        public static int AnglerCellTypeFor(int buoyTypeIndex)
        {
            return buoyTypeIndex >= 0 && buoyTypeIndex <= 2 ? buoyTypeIndex + 1 : AnglerCellEmpty;
        }

        /// <summary>
        /// The tube a drop fires from (pure): the highest-numbered loaded cell of <paramref name="cellType"/>, else the
        /// highest-numbered loaded cell of any type, else -1.
        /// </summary>
        public static int PickAnglerCell(int[] cells, int cellType)
        {
            if (cells == null) return -1;
            if (cellType != AnglerCellEmpty)
                for (int i = cells.Length - 1; i >= 0; i--) if (cells[i] == cellType) return i;
            for (int i = cells.Length - 1; i >= 0; i--) if (cells[i] != AnglerCellEmpty) return i;
            return -1;
        }

        /// <summary>A cell's centre on the rack face (pure, rack frame: +Z fore, +Y up the wall): row 0 top, column 0 forward.</summary>
        public static Vector3 AnglerCellLocal(int cell)
        {
            int c = Math.Max(0, Math.Min(AnglerCellCount - 1, cell));
            int col = c % AnglerRackColumns, row = c / AnglerRackColumns;
            return new Vector3(AnglerCellFaceX, ((AnglerRackRows - 1) * .5f - row) * AnglerCellPitch, ((AnglerRackColumns - 1) * .5f - col) * AnglerCellPitch);
        }

        /// <summary>
        /// The tubes' outboard axis in the rack frame (pure): the frame is +Z fore, +Y = <see cref="AnglerRackWallUp"/> made
        /// square to +Z, +X = Y x Z (as Quaternion.LookRotation(+Z, wall up) builds it), so the skin faces -X.
        /// </summary>
        public static Vector3 AnglerTubeAxisRackLocal()
        {
            var z = new Vector3(0f, 0f, 1f);
            Vector3 y = (AnglerRackWallUp - z * Vector3.Dot(AnglerRackWallUp, z)).normalized;
            Vector3 x = Vector3.Cross(y, z);
            Vector3 d = AnglerTubeOutboard.normalized;
            return new Vector3(Vector3.Dot(d, x), Vector3.Dot(d, y), Vector3.Dot(d, z));
        }

        // Cut the tilted tube parallel to the wall. In the mesh frame +X runs up the wall
        // and +Y points out. The cap stays centred, every other slice follows the tube.
        private static float TubeShift(float axialY, Vector3 axis)
        {
            return (axialY - AnglerCapFaceY) * axis.y / -axis.x;
        }

        /// <summary>Actual RigMesh half-step rim in aircraft model space, including the frozen
        /// UT_DipExit position. Use radius zero for the face centre. Depth is wall-normal.</summary>
        public static Vector3[] AnglerCellRimLocalPoints(int cell, float radius, float axialY, int segments)
        {
            int count = Math.Max(3, segments);
            var points = new Vector3[count];
            Vector3 up = AnglerRackWallUp.normalized;
            Vector3 outward = new Vector3(-up.y, up.x, 0f);
            Vector3 seat = AnglerCellLocal(cell);
            Vector3 origin = AnglerDipExitFallback + AnglerRackFromDipExit + outward * AnglerRackOutboardClearanceM;
            float shift = TubeShift(axialY, AnglerTubeAxisRackLocal());
            for (int i = 0; i < count; i++)
            {
                float angle = (i + .5f) * 2f * (float)Math.PI / count;
                points[i] = origin + outward * (axialY - seat.x)
                    + up * (seat.y + (shift + radius * (float)Math.Cos(angle)))
                    + new Vector3(0f, 0f, seat.z + radius * (float)Math.Sin(angle));
            }
            return points;
        }

        // ---------------------------------------------------------------- entry points

        internal static void SyncEquippedPack(Aircraft plane)
        {
            if (!plane || !plane.definition || plane.definition.jsonKey != "UT_Angler") return;
            var rig = plane.GetComponent<BuoyLauncherRig>();
            if (rig) rig.ReadPack();
            else Ensure(plane);
        }

        private void ReadPack()
        {
            int passive, active, bathy, stamp;
            BuoyPackMounts.Mounted(aircraft, out passive, out active, out bathy, out stamp);
            // A repeated stock refresh of the same mount must not refill spent tubes.
            if (stamp != 0 && loadSynced && stamp == equippedStamp) return;
            equippedStamp = stamp;
            loadSynced = false;
            SyncAnglerLoad(passive, active, bathy);
        }

        /// <summary>The rig of a Skua or Angler (added on first call; null for every other aircraft). Cheap to call every frame.</summary>
        public static BuoyLauncherRig Ensure(Aircraft aircraft)
        {
            if (!aircraft || aircraft.definition == null) return null;
            string key = aircraft.definition.jsonKey;
            bool isSkua = key == "UT_Skua";
            if (!isSkua && key != "UT_Angler") return null;
            var rig = aircraft.GetComponent<BuoyLauncherRig>();
            if (!rig)
            {
                rig = aircraft.gameObject.AddComponent<BuoyLauncherRig>();
                rig.aircraft = aircraft;
                rig.skua = isSkua;
                if (!isSkua) rig.ReadPack();
                rig.TryBuild();
            }
            return rig;
        }

        /// <summary>
        /// Animates one buoy drop and says where it leaves the aircraft: <paramref name="nozzleWorld"/> (the drum's firing port /
        /// the Angler's fired tube muzzle) and <paramref name="ejectVelocityWorld"/> (relative to the aircraft). False (with a belly-centre
        /// fallback) when the aircraft has no launcher rig.
        /// </summary>
        public static bool NotifyDrop(Aircraft aircraft, int buoyTypeIndex, out Vector3 nozzleWorld, out Vector3 ejectVelocityWorld)
        {
            nozzleWorld = Vector3.zero;
            ejectVelocityWorld = Vector3.zero;
            if (!aircraft) return false;
            if(aircraft.definition && aircraft.definition.jsonKey==VentralBuoyBay.AircraftKey)
                return VentralBuoyBay.Drop(aircraft,buoyTypeIndex,out nozzleWorld,out ejectVelocityWorld);
            Transform frame = aircraft.transform;
            nozzleWorld = frame.position - frame.up * 1.5f;
            ejectVelocityWorld = -frame.up * SkuaEjectSpeed;
            var rig = Ensure(aircraft);
            if (!rig) return false;
            if (!rig.built) rig.TryBuild();
            if (!rig.built || (rig.skua ? rig.drums.Count == 0 : !rig.rack)) return false;
            return rig.skua ? rig.DropSkua(buoyTypeIndex, out nozzleWorld, out ejectVelocityWorld)
                : rig.DropAngler(buoyTypeIndex, out nozzleWorld, out ejectVelocityWorld);
        }

        /// <summary>
        /// UT_Angler: shows the aircraft's buoy stock in the rack at once - fired tubes stay dark, a re-arm visibly refills them
        /// (see <see cref="ReconcileAnglerCells"/>). Counts beyond 25 tubes are not shown. No effect on a Skua.
        /// </summary>
        public void SyncAnglerLoad(int passiveCount, int activeCount, int btCount)
        {
            if (skua) return;
            // A new loadout starts in reading order. A drop leaves holes in the original layout.
            bool refill = passiveCount > Passive || activeCount > Active || btCount > Bt;
            cellTypes = ReconcileAnglerCells(loadSynced && !refill ? cellTypes : null, passiveCount, activeCount, btCount);
            Passive = passiveCount;
            Active = activeCount;
            Bt = btCount;
            loadSynced = true;
            RefreshAnglerCaps();
        }

        internal int NextAnglerCell(int buoyTypeIndex)
        {
            return PickAnglerCell(cellTypes, AnglerCellTypeFor(buoyTypeIndex));
        }

        internal int CellPaint(int cell)
        {
            return cellTypes != null && cell >= 0 && cell < cellTypes.Length ? cellTypes[cell] : AnglerCellEmpty;
        }

        // The server already counted this drop. Replay the exact tube without consuming a second cap.
        internal bool ReplayAnglerDrop(int cell, int paint, out Vector3 nozzleWorld, out Vector3 ejectVelocityWorld, byte depthIndex = 0)
        {
            nozzleWorld = ejectVelocityWorld = Vector3.zero;
            if (skua || cell < 0 || cell >= AnglerCellCount) return false;
            paint = Math.Max(AnglerCellPassive, Math.Min(AnglerCellBathy, paint));
            if (!built || pendingReplays.Count != 0 || !Datum.origin || FreeCanister(Time.time) == null)
            {
                if (pendingReplays.Count < AnglerCellCount)
                    pendingReplays.Add(new Replay { Cell = cell, Paint = paint, DepthIndex = depthIndex });
                return false;
            }
            return DropAngler(paint - 1, out nozzleWorld, out ejectVelocityWorld, cell);
        }

        private void DrainReplays(float now)
        {
            while (pendingReplays.Count > 0 && Datum.origin && FreeCanister(now) != null)
            {
                Replay next = pendingReplays[0];
                pendingReplays.RemoveAt(0);
                Vector3 nozzle, velocity;
                if (DropAngler(next.Paint - 1, out nozzle, out velocity, next.Cell))
                    SonobuoyVisual.DroppedRemote(aircraft, next.Paint - 1, nozzle, velocity, next.DepthIndex);
            }
        }

        private bool DropSkua(int buoyTypeIndex, out Vector3 nozzleWorld, out Vector3 ejectVelocityWorld)
        {
            Transform frame = aircraft.transform;
            int d = Math.Max(0, Math.Min(drums.Count - 1, nextDrum));
            Drum drum = drums[d];
            nozzleWorld = drum.Root ? drum.Root.TransformPoint(SkuaFiringPortLocal) : frame.position - frame.up * 1.5f;
            ejectVelocityWorld = -frame.up * SkuaEjectSpeed;
            float now = Time.time;
            drum.TriggerAt = now - DropTriggerElapsed(now - drum.TriggerAt, SkuaShutterOpenSec, SkuaShutterHoldSec, SkuaShutterCloseSec);
            // index on from where the carousel visibly is (mid-turn if its last 0.28 s index has not finished) to the next cell
            float from = CurrentDrumAngle(drum, now);
            drum.Completed++;
            drum.FromAngleDeg = from;
            drum.TargetAngleDeg = RotaryDrumIndexAngle(drum.Completed);
            drum.IndexAt = now;
            activeDrum = d;
            nextDrum = NextDrumAfter(d);
            dropsAnimated++;
            // pose the shutters now, so they already swing open on the frame the puff and the buoy appear
            ApplyDrumPose(drum, now);
            Effects(nozzleWorld, -frame.up);
            return true;
        }

        private bool DropAngler(int buoyTypeIndex, out Vector3 nozzleWorld, out Vector3 ejectVelocityWorld, int replayCell = -1)
        {
            Transform frame = aircraft.transform;
            ejectVelocityWorld = -frame.up * AnglerEjectDown - frame.right * AnglerEjectPort;
            if (cellTypes == null) ReadPack();
            // fire the matching loaded tube (else the last loaded one; with the rack shown empty, the centre tube)
            int cell = replayCell >= 0 ? replayCell : NextAnglerCell(buoyTypeIndex);
            int fired = cell >= 0 ? cell : AnglerCellCount / 2;
            int paint = replayCell < 0 && cell >= 0 ? cellTypes[cell] : AnglerCellTypeFor(buoyTypeIndex);
            if (replayCell < 0 && cell >= 0) cellTypes[cell] = AnglerCellEmpty;
            float now = Time.time;
            // the fired tube's ejector: its muzzle seal ring kicks out and stands open, as the old flap's timeline did
            sleeveStarts[fired] = now - DropTriggerElapsed(now - sleeveStarts[fired], AnglerFlapOpenSec, AnglerFlapHoldSec, AnglerFlapCloseSec);
            ShowCap(fired, cellTypes[fired]);
            LaunchCanister(fired, paint, now);
            activeDrum = 0;
            dropsAnimated++;
            ApplyAnglerPose(now);
            // Sample the actual mouth after posing the seal, including a partially open re-trigger.
            nozzleWorld = cellSleeves[fired].TransformPoint(new Vector3(TubeShift(AnglerSleeveFaceY, tubeAxisLocal), AnglerSleeveFaceY, 0f));
            Effects(nozzleWorld, rack.TransformDirection(tubeAxisLocal));
            return true;
        }

        private CanisterSlot FreeCanister(float now)
        {
            CanisterSlot oldest = null;
            for (int i = 0; i < canisters.Length; i++)
            {
                var slot = canisters[i];
                if (slot == null || !slot.Root) continue;
                if (slot.Cell < 0 || !IsRackSlideActive(now - slot.Start, AnglerEjectSlideSec))
                    return slot;
                if (oldest == null || slot.Start < oldest.Start) oldest = slot;
            }
            return oldest;
        }

        private void LaunchCanister(int cell, int paint, float now)
        {
            CanisterSlot slot = FreeCanister(now);
            if (slot == null) return;
            slot.Cell = cell;
            slot.Start = now;
            Material m = paint >= AnglerCellPassive && paint <= AnglerCellBathy ? cellPaints[paint] : null;
            if (slot.Body && m) slot.Body.sharedMaterial = m;
        }

        private static void Effects(Vector3 at, Vector3 direction)
        {
            try { OrdnanceEffects.MuzzlePuff(at, direction, .55f); }
            catch (Exception) { }
            try { RefitMedia.PlayDecoyEject(at); }
            catch (Exception) { }
        }

        // ---------------------------------------------------------------- build

        private void TryBuild()
        {
            if (built || !aircraft) return;
            searches++;
            nextSearch = Time.time + 1f;
            Transform anchor = FindNode(skua ? new[] { "UT_Anchor_Bay" } : new[] { "UT_DipExit", "UT_Anchor_DipExit" });
            // the art's nodes may arrive a little after spawn; after five tries use the art's coordinates under the aircraft
            if (!anchor && searches < 5) return;
            if (skua) BuildSkua(anchor);
            else BuildAngler(anchor);
            built = true;
            DrainReplays(Time.time);
        }

        private Transform FindNode(string[] names)
        {
            var all = new HashSet<Transform>(aircraft.GetComponentsInChildren<Transform>(true));
            if (aircraft.partLookup != null)
                foreach (var part in aircraft.partLookup)
                    if (part) all.UnionWith(part.GetComponentsInChildren<Transform>(true));
            foreach (string n in names)
                foreach (var t in all)
                    if (t && t.name == n) return t;
            return null;
        }

        private Transform Node(string label, Transform parent, Vector3 localPos, Quaternion localRot)
        {
            var go = new GameObject(label);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            return go.transform;
        }

        private Transform Solid(string label, Transform parent, Mesh mesh, Material mat, Vector3 localPos, Quaternion localRot, bool shadows)
        {
            var t = Node(label, parent, localPos, localRot);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = t.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            if (!shadows) r.shadowCastingMode = ShadowCastingMode.Off;
            return t;
        }

        private Mesh Own(Mesh m) { owned.Add(m); return m; }

        private Material OwnPaint(string label, Color c, float metal, float smooth)
        {
            var m = RigMesh.Paint(label, c, metal, smooth);
            if (m) owned.Add(m);
            return m;
        }

        private void BuildSkua(Transform bay)
        {
            Transform parent = bay ? bay.parent : aircraft.transform;
            if (!parent) parent = aircraft.transform;
            Vector3 bayLocal = bay ? bay.localPosition : SkuaBayFallback;
            Material housing = OwnPaint("UT_Rotary_Housing", new Color(.16f, .17f, .18f), .6f, .4f);
            Material wheelPaint = OwnPaint("UT_Rotary_Wheel", new Color(.27f, .29f, .30f), .55f, .45f);
            Material shutterPaint = OwnPaint("UT_Rotary_Shutter", new Color(.55f, .57f, .58f), .25f, .35f);
            Material[] caps =
            {
                OwnPaint("UT_Rotary_CapOrange", new Color(.95f, .45f, .1f), .1f, .5f),
                OwnPaint("UT_Rotary_CapCyan", new Color(.15f, .75f, .85f), .1f, .5f),
                OwnPaint("UT_Rotary_CapAmber", new Color(.95f, .72f, .15f), .1f, .5f),
            };
            if (!housing || !wheelPaint || !shutterPaint) return;
            Mesh ring = Own(RigMesh.AnnulusY(DrumRadius, DrumRadius + .045f, -.03f, .02f, 20));
            Mesh wheel = Own(RigMesh.PrismY(DrumRadius - .012f, -.012f, .02f, 20));
            Mesh hub = Own(RigMesh.PrismY(.055f, -.022f, -.01f, 10));
            Mesh cap = Own(RigMesh.PrismY(.045f, -.022f, -.01f, 10));
            Mesh leaf = Own(RigMesh.Box(new Vector3(DrumRadius + .034f, .012f, 2f * DrumRadius + .04f)));
            Mesh hinge = Own(RigMesh.Box(new Vector3(.03f, .03f, 2f * DrumRadius + .06f)));
            Quaternion tilt = Quaternion.Euler(SkuaBellySlopeDeg, 0f, 0f);
            float hingeX = DrumRadius + .035f, leafY = -.036f;
            for (int i = 0; i < SkuaDrumCount; i++)
            {
                var d = new Drum();
                d.Root = Node("UT_RotaryDrum_" + i, parent, bayLocal + SkuaDrumOffsetFromBay(i), tilt);
                Solid("UT_RotaryHousing_" + i, d.Root, ring, housing, Vector3.zero, Quaternion.identity, false);
                d.Wheel = Solid("UT_RotaryWheel_" + i, d.Root, wheel, wheelPaint, Vector3.zero, Quaternion.identity, false);
                Solid("UT_RotaryHub_" + i, d.Wheel, hub, housing, Vector3.zero, Quaternion.identity, false);
                for (int c = 0; c < SkuaCellsPerDrum; c++)
                {
                    Material m = caps[c % caps.Length] ? caps[c % caps.Length] : wheelPaint;
                    Solid("UT_RotaryCell_" + i + "_" + c, d.Wheel, cap, m, SkuaCellLocal(c), Quaternion.identity, false);
                }
                // twin shutters hinged along the housing's port and starboard edges; closed they lie flush across the drum
                for (int s = -1; s <= 1; s += 2)
                {
                    var pivot = Node("UT_RotaryShutter_" + i + (s < 0 ? "_L" : "_R"), d.Root, new Vector3(s * hingeX, leafY, 0f), Quaternion.identity);
                    Solid("UT_RotaryShutterLeaf_" + i + (s < 0 ? "_L" : "_R"), pivot, leaf, shutterPaint, new Vector3(-s * (DrumRadius + .034f) * .5f, 0f, 0f), Quaternion.identity, false);
                    Solid("UT_RotaryShutterHinge_" + i + (s < 0 ? "_L" : "_R"), pivot, hinge, housing, Vector3.zero, Quaternion.identity, false);
                    if (s < 0) d.ShutterL = pivot; else d.ShutterR = pivot;
                }
                drums.Add(d);
            }
            activeDrum = 0;
            nextDrum = 0;
        }

        private void BuildAngler(Transform dipExit)
        {
            Transform parent = dipExit ? dipExit.parent : aircraft.transform;
            if (!parent) parent = aircraft.transform;
            Vector3 exitLocal = dipExit ? dipExit.localPosition : AnglerDipExitFallback;
            // stealth matte charcoal like the fuselage skin; the tube face is the dark hollow the bores open into
            Material bezel = OwnPaint("UT_AnglerRack_Bezel", new Color(.11f, .12f, .13f), .35f, .3f);
            Material face = OwnPaint("UT_AnglerRack_Bore", new Color(.03f, .033f, .037f), .5f, .15f);
            Material sleevePaint = OwnPaint("UT_AnglerRack_Sleeve", new Color(.2f, .21f, .22f), .75f, .45f);
            Material drogue = OwnPaint("UT_AnglerRack_Drogue", new Color(.07f, .075f, .08f), .3f, .35f);
            Material band = OwnPaint("UT_AnglerRack_Band", new Color(.82f, .83f, .8f), .1f, .4f);
            cellPaints[AnglerCellPassive] = OwnPaint("UT_AnglerRack_CapOrange", new Color(.95f, .45f, .1f), .1f, .5f);
            cellPaints[AnglerCellActive] = OwnPaint("UT_AnglerRack_CapCyan", new Color(.15f, .75f, .85f), .1f, .5f);
            cellPaints[AnglerCellBathy] = OwnPaint("UT_AnglerRack_CapAmber", new Color(.95f, .72f, .15f), .1f, .5f);
            if (!bezel || !face) return;
            if (!sleevePaint) sleevePaint = bezel;
            if (!drogue) drogue = face;
            if (!band) band = bezel;
            for (int k = AnglerCellPassive; k <= AnglerCellBathy; k++) if (!cellPaints[k]) cellPaints[k] = sleevePaint;
            // rack frame: +Z fore, +Y up the leaning port wall, -X out of the skin (the wall's plane holds the 5 x 5 muzzles)
            Quaternion wall = Quaternion.LookRotation(Vector3.forward, AnglerRackWallUp);
            Vector3 normal = wall * Vector3.left;
            rack = Node("UT_AnglerBuoyRack", parent, exitLocal + AnglerRackFromDipExit + normal * AnglerRackOutboardClearanceM, wall);
            // The sheared tubes are cut parallel to this plate. Their seat is 10 mm
            // behind the caps. The skirt continues 6 mm through the cabin skin.
            float hi = AnglerFrameHalfM, lip = AnglerLipHalfM, proud = -.034f, back = AnglerSkirtDepthM;
            Solid("UT_AnglerRackFace", rack, Own(RigMesh.Box(new Vector3(back - AnglerPlateX, 2f * hi, 2f * hi))),
                face, new Vector3(.5f * (back + AnglerPlateX), 0f, 0f), Quaternion.identity, false);
            for (int s = -1; s <= 1; s += 2)
            {
                var ring = new[] { new Vector3(proud, s * hi, -hi), new Vector3(AnglerRackOutboardClearanceM, s * lip, -hi), new Vector3(back, s * lip, -hi), new Vector3(back, s * hi, -hi) };
                Solid(s > 0 ? "UT_AnglerRackRail_Top" : "UT_AnglerRackRail_Bottom", rack, Own(ConvexPrism(ring, new Vector3(0f, 0f, 2f * hi), false)), bezel, Vector3.zero, Quaternion.identity, false);
            }
            // fore / aft deflector lips: longer chamfers feathering the bezel into the skin
            for (int s = -1; s <= 1; s += 2)
            {
                var ring = new[] { new Vector3(proud, -lip, s * hi), new Vector3(AnglerRackOutboardClearanceM, -lip, s * AnglerLipEndM), new Vector3(back, -lip, s * AnglerLipEndM), new Vector3(back, -lip, s * hi) };
                Solid(s > 0 ? "UT_AnglerRackLip_Fore" : "UT_AnglerRackLip_Aft", rack, Own(ConvexPrism(ring, new Vector3(0f, 2f * lip, 0f))), bezel, Vector3.zero, Quaternion.identity, true);
            }
            Quaternion flush = Quaternion.AngleAxis(90f, Vector3.forward);
            // Open sleeve backs meet the plate without a second coplanar annular face.
            Mesh sleeve = TubeMesh(AnglerBoreRadius, AnglerTubeRadius, 0f, AnglerSleeveFaceY);
            Mesh bore = TubeMesh(0f, AnglerBoreRadius - .0005f, AnglerInsertBaseY, AnglerCapFaceY);
            Mesh cap = TubeMesh(0f, AnglerCapRadius, AnglerInsertBaseY, AnglerCapFaceY);
            Mesh button = Own(RigMesh.PrismY(.017f, AnglerCapFaceY, .015f, 8));
            for (int c = 0; c < AnglerCellCount; c++)
            {
                Vector3 at = AnglerCellLocal(c);
                sleeveStarts[c] = float.NegativeInfinity;
                cellBores[c] = Solid("UT_AnglerRackBore_" + c, rack, bore, face, at, flush, false).gameObject;
                cellSleeves[c] = Solid("UT_AnglerRackSleeve_" + c, rack, sleeve, sleevePaint, at, flush, false);
                Transform capT = Solid("UT_AnglerRackCap_" + c, rack, cap, cellPaints[AnglerCellPassive], at, flush, false);
                Solid("UT_AnglerRackCapDrogue_" + c, capT, button, drogue, Vector3.zero, Quaternion.identity, false);
                cellCaps[c] = capT.gameObject;
                cellCapRenderers[c] = capT.GetComponent<Renderer>();
            }
            // the ejected canister: 0.55 m along the tube, its drogue end leading out, a light nose band at the breech end
            float tail = AnglerCapFaceY + AnglerCanisterLength * tubeAxisLocal.x;
            Mesh casing = TubeMesh(0f, AnglerCapRadius, tail, AnglerCapFaceY);
            Mesh stripe = TubeMesh(.049f, .051f, tail + .05f, tail + .09f);
            for (int i = 0; i < canisters.Length; i++)
            {
                var slot = canisters[i] = new CanisterSlot();
                slot.Root = Node("UT_AnglerEjectCanister_" + i, rack, Vector3.zero, flush);
                slot.Root.gameObject.SetActive(false);
                slot.Body = Solid("UT_AnglerEjectCanisterBody", slot.Root, casing, cellPaints[AnglerCellPassive], Vector3.zero, Quaternion.identity, true).GetComponent<Renderer>();
                Solid("UT_AnglerEjectCanisterDrogue", slot.Root, button, drogue, Vector3.zero, Quaternion.identity, false);
                Solid("UT_AnglerEjectCanisterBand", slot.Root, stripe, band, Vector3.zero, Quaternion.identity, false);
            }
            if (cellTypes == null) ReadPack();
            RefreshAnglerCaps();
        }

        /// <summary>Shows every cell's cap in its canister's colour, or hides it to leave the dark bore.</summary>
        private void RefreshAnglerCaps()
        {
            if (!rack || cellTypes == null) return;
            for (int c = 0; c < AnglerCellCount && c < cellTypes.Length; c++) ShowCap(c, cellTypes[c]);
        }

        private void ShowCap(int cell, int type)
        {
            if (cell < 0 || cell >= AnglerCellCount) return;
            GameObject go = cellCaps[cell];
            if (!go) return;
            bool loaded = type >= AnglerCellPassive && type <= AnglerCellBathy;
            if (loaded && cellCapRenderers[cell] && cellPaints[type]) cellCapRenderers[cell].sharedMaterial = cellPaints[type];
            if (go.activeSelf != loaded) go.SetActive(loaded);
            if (cellBores[cell] && cellBores[cell].activeSelf == loaded) cellBores[cell].SetActive(!loaded);
        }

        private Mesh TubeMesh(float inner, float outer, float from, float to)
        {
            Mesh mesh = Own(RigMesh.AnnulusY(inner, outer, from, to, AnglerRimSegments, from != 0f));
            Vector3[] vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
                vertices[i].x += TubeShift(vertices[i].y, tubeAxisLocal);
            mesh.vertices = vertices;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// A convex solid: the planar polygon <paramref name="ring"/> swept along <paramref name="extrude"/>, flat-shaded, every
        /// face wound outwards (the same rule as RigMesh's faces).
        /// </summary>
        private static Mesh ConvexPrism(Vector3[] ring, Vector3 extrude, bool capEnds = true)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            int k = ring.Length;
            Vector3 centre = Vector3.zero;
            for (int i = 0; i < k; i++) centre += ring[i];
            centre = centre / k + extrude * .5f;
            var top = new Vector3[k];
            for (int i = 0; i < k; i++) top[i] = ring[i] + extrude;
            for (int i = 0; i < k; i++)
            {
                int j = (i + 1) % k;
                AddFace(v, n, uv, t, new[] { ring[i], ring[j], top[j], top[i] }, centre);
            }
            // The lips close the ends of the shorter rails.
            if (capEnds)
            {
                AddFace(v, n, uv, t, ring, centre);
                AddFace(v, n, uv, t, top, centre);
            }
            var m = new Mesh { name = "UT_Rig_Prism" };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        private static void AddFace(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t, Vector3[] p, Vector3 centre)
        {
            if (p.Length < 3) return;
            Vector3 c = Vector3.Cross(p[1] - p[0], p[2] - p[0]);
            if (c.sqrMagnitude < 1e-12f) return;
            Vector3 mid = Vector3.zero;
            for (int i = 0; i < p.Length; i++) mid += p[i];
            mid /= p.Length;
            Vector3 normal = c.normalized;
            if (Vector3.Dot(normal, mid - centre) < 0f) normal = -normal;
            bool flip = Vector3.Dot(c, normal) < 0f;
            int b = v.Count;
            Vector3 u = (p[1] - p[0]).normalized, w = Vector3.Cross(normal, u);
            for (int i = 0; i < p.Length; i++)
            {
                v.Add(p[i]);
                n.Add(normal);
                uv.Add(new Vector2(Vector3.Dot(p[i], u), Vector3.Dot(p[i], w)));
            }
            for (int i = 1; i < p.Length - 1; i++)
            {
                if (flip) { t.Add(b); t.Add(b + i + 1); t.Add(b + i); }
                else { t.Add(b); t.Add(b + i); t.Add(b + i + 1); }
            }
        }

        // ---------------------------------------------------------------- animation

        private void LateUpdate()
        {
            if (!aircraft) return;
            if (!built)
            {
                if (Time.time >= nextSearch) TryBuild();
                return;
            }
            float now = Time.time;
            if (skua)
            {
                for (int i = 0; i < drums.Count; i++) ApplyDrumPose(drums[i], now);
            }
            else
            {
                DrainReplays(now);
                ApplyAnglerPose(now);
            }
        }

        /// <summary>The carousel's visible angle at <paramref name="now"/>, deg (0..360).</summary>
        private static float CurrentDrumAngle(Drum d, float now)
        {
            return InterpolateDrumAngle(d.FromAngleDeg, ForwardTurnDeg(d.FromAngleDeg, d.TargetAngleDeg), now - d.IndexAt, SkuaIndexSec);
        }

        private static void ApplyDrumPose(Drum d, float now)
        {
            if (d == null || !d.Root) return;
            float f = ShutterOpenFraction(now - d.TriggerAt, SkuaShutterOpenSec, SkuaShutterHoldSec, SkuaShutterCloseSec);
            if (d.ShutterL) d.ShutterL.localRotation = Quaternion.Euler(0f, 0f, -SkuaShutterAngleDeg * f);
            if (d.ShutterR) d.ShutterR.localRotation = Quaternion.Euler(0f, 0f, SkuaShutterAngleDeg * f);
            if (d.Wheel) d.Wheel.localRotation = Quaternion.Euler(0f, CurrentDrumAngle(d, now), 0f);
        }

        private void ApplyAnglerPose(float now)
        {
            if (!rack) return;
            // the fired tube's muzzle seal ring kicks out along the tube, stands open, then settles back
            for (int cell = 0; cell < AnglerCellCount; cell++)
            {
                if (float.IsNegativeInfinity(sleeveStarts[cell]) || !cellSleeves[cell]) continue;
                float f = ShutterOpenFraction(now - sleeveStarts[cell], AnglerFlapOpenSec, AnglerFlapHoldSec, AnglerFlapCloseSec);
                cellSleeves[cell].localPosition = AnglerCellLocal(cell) + tubeAxisLocal * (AnglerSleeveKick * f);
                if (f == 0f) sleeveStarts[cell] = float.NegativeInfinity;
            }
            // Hand off to the falling body on the first frame at or beyond the stroke duration.
            foreach (var slot in canisters)
            {
                if (slot == null || slot.Cell < 0 || !slot.Root) continue;
                float t = now - slot.Start;
                bool show = IsRackSlideActive(t, AnglerEjectSlideSec);
                if (slot.Root.gameObject.activeSelf != show) slot.Root.gameObject.SetActive(show);
                if (show)
                    slot.Root.localPosition = AnglerCellLocal(slot.Cell)
                        + tubeAxisLocal * EjectionSlideOffset(t, AnglerCanisterSpeed, AnglerEjectSlideSec);
                else slot.Cell = -1;
            }
        }

        private void OnDestroy()
        {
            foreach (var d in drums) if (d.Root) Destroy(d.Root.gameObject);
            if (rack) Destroy(rack.gameObject);
            foreach (var o in owned) if (o) Destroy(o);
            owned.Clear();
        }
    }
}
