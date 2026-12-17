using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>
    /// Core 0.0.33: the flush sectional overhead door of the Fathom / Dynamo-S hangar (replaces the donor's narrower, inward-tilted
    /// hangarDoor whose renderer is suppressed). One continuous steel curtain, detailed as six ribbed slats, sits flush between
    /// the side guide rails 0.08 m inside the sill plane; it runs up together with the native hangar's doors (or while the
    /// aircraft selection menu previews a helicopter in this bay), every moving piece ending 4 mm under the overhead head box
    /// and each slat's details vanishing once they reach it, so the open door never shows above the bay's height and no two
    /// faces of the door ever touch. hangarRoom space: z = 0 is the sill plane, +Z runs forward into the bay, y = 0 is the deck.
    /// </summary>
    public sealed class SurfaceHangarDoor : MonoBehaviour
    {
        public const int SlatCount = 6;
        /// <summary>Depth of the overhead head box the slats retract into, m (it spans height - 0.25 .. height).</summary>
        public const float LintelDepth = .25f;
        /// <summary>Gap the closed slats leave to the deck and to the bay's height, and to each jamb, m.</summary>
        public const float EdgeGap = .02f, JambGap = .04f;
        /// <summary>The door's plane: this far forward of the sill plane, m.</summary>
        public const float PlaneZ = .08f;
        /// <summary>Open fraction per second (a full run takes about 1.5 s).</summary>
        public const float OpenRatePerSec = .65f;
        /// <summary>
        /// Catch-up cap while following the native door's own openAmount mid-travel, fraction per second: fast enough to stay in
        /// 1:1 lockstep with any native door slower than 0.25 s end to end, while never popping in a single frame.
        /// </summary>
        public const float TrackRatePerSec = 4f;
        /// <summary>
        /// How far below each slat's top edge the dark seam strip starts, m: the strip spans slatH - 0.024 .. slatH - 0.004, a
        /// thin strip standing 4 mm proud of both faces of the continuous curtain.
        /// </summary>
        public const float SlatSeam = .024f;
        /// <summary>The bay's carved depth behind the sill, m (Core 0.0.33: frigate 22.5, destroyer 23).</summary>
        public const float FrigateBayDepth = 22.5f, DestroyerBayDepth = 23f;
        /// <summary>
        /// Clearance every moving piece (curtain and its details) and the side rails keep below the head box's underside, and
        /// the curtain keeps to each rail, m: no face of the door ever touches another.
        /// </summary>
        public const float LintelClearance = .004f;
        /// <summary>Width of each fixed side guide rail along a jamb, m (centred halfWidth - 0.04 off the centre line).</summary>
        public const float RailWidth = .08f;

        private const float SlatThickness = .06f;

        /// <summary>One box of the door: a moving band riding a slat (y relative to that slat's bottom) or a fixed part.</summary>
        private struct PieceSpec
        {
            public string Name;
            public bool Moving;
            public int Slat;
            /// <summary>Moving: the band relative to the slat's bottom edge. Fixed: absolute door-space y.</summary>
            public float Y0, Y1;
            public float X, Z, Width, Depth;
            /// <summary>0 panel, 1 frame, 2 hazard.</summary>
            public int Mat;
        }

        private struct Piece
        {
            public Transform Node;
            public PieceSpec Spec;
        }

        /// <summary>The axis-aligned extent of one shown piece of the door in hangarRoom space (pure layout output).</summary>
        public struct DoorBox
        {
            public string Name;
            public Vector3 Min, Max;
        }

        private Transform hangarRoom, shipRoot, doorRoot;
        private Hangar hangar;
        private float halfWidth, height, openFraction, bayDepth = DestroyerBayDepth;
        private bool frigate;
        private readonly List<Piece> pieces = new List<Piece>();
        private Transform[] nativeDoors;
        private Vector3[] nativeRestPos;
        private Quaternion[] nativeRestRot;
        private float nextHangarSearch;
        private int hangarSearches;

        public float OpenFraction { get { return openFraction; } }
        public bool Frigate { get { return frigate; } }
        public Hangar NativeHangar { get { return hangar; } }

        private static readonly FieldInfo DoorStateField = AccessTools.Field(typeof(Hangar), "doorState");
        private static readonly FieldInfo DoorsField = AccessTools.Field(typeof(Hangar), "doors");
        private static readonly FieldInfo PreviewField = AccessTools.Field(typeof(AircraftSelectionMenu), "previewAircraft");
        private static FieldInfo openingField, openAmountField;
        private static bool stateFieldsRead;

        // ---------------------------------------------------------------- pure helpers (offline-testable, no engine calls)

        /// <summary>
        /// The bottom edge of slat <paramref name="slatIndex"/> (0 = the lowest, with the hazard bar) in door space, m, at
        /// <paramref name="openFraction"/> (0 shut .. 1 open). Closed, the slats tile 0.02 .. height - 0.02; opening, they all
        /// run up by the same amount until the lowest one's bottom reaches the head box (height - 0.25). A slat is
        /// <paramref name="visible"/> only while its bottom edge is still below the head box.
        /// </summary>
        public static float ComputeSlatLocalY(int slatIndex, int slatCount, float doorHeight, float openFraction, out bool visible)
        {
            int n = Math.Max(1, slatCount);
            visible = false;
            if (float.IsNaN(doorHeight) || doorHeight <= 2f * EdgeGap) return 0f;
            float pitch = (doorHeight - 2f * EdgeGap) / n;
            int i = Math.Max(0, Math.Min(n - 1, slatIndex));
            float open = float.IsNaN(openFraction) ? 0f : Math.Max(0f, Math.Min(1f, openFraction));
            float travel = Math.Max(0f, doorHeight - LintelDepth - EdgeGap);
            float bottom = EdgeGap + pitch * i + open * travel;
            visible = slatIndex >= 0 && slatIndex < n && bottom < doorHeight - LintelDepth - 1e-4f;
            return bottom;
        }

        /// <summary>
        /// The height of one slat, m (pure): its full share of the closed door, so the closed slats tile 0.02 .. height - 0.02
        /// with no daylight between them.
        /// </summary>
        public static float SlatHeight(int slatCount, float doorHeight)
        {
            int n = Math.Max(1, slatCount);
            if (float.IsNaN(doorHeight)) return .01f;
            return Math.Max(.01f, (doorHeight - 2f * EdgeGap) / n);
        }

        /// <summary>
        /// The shown part of a band [bottom + y0, bottom + y1] of a slat (pure): clipped at the top of the head box (height - 0.02)
        /// so nothing ever rises through the hangar roof. Returns false when nothing of the band shows.
        /// </summary>
        public static bool ClipBand(float bottom, float y0, float y1, float doorHeight, out float shownBottom, out float shownTop)
        {
            return ClipBandAt(bottom, y0, y1, doorHeight - EdgeGap, out shownBottom, out shownTop);
        }

        /// <summary>The shown part of a band [bottom + y0, bottom + y1] below <paramref name="limit"/> (pure); false when none shows.</summary>
        public static bool ClipBandAt(float bottom, float y0, float y1, float limit, out float shownBottom, out float shownTop)
        {
            shownBottom = bottom + y0;
            shownTop = Math.Min(bottom + y1, limit);
            return shownTop - shownBottom > 1e-4f;
        }

        /// <summary>
        /// The shown part of a band [bottom + y0, bottom + y1] of a moving piece (pure): clipped 4 mm below the head box's
        /// underside (height - 0.25 - 0.004), so no moving face ever meets the head box. Returns false when nothing shows.
        /// </summary>
        public static bool ClipBelowLintel(float bottom, float y0, float y1, float doorHeight, out float shownBottom, out float shownTop)
        {
            return ClipBandAt(bottom, y0, y1, doorHeight - LintelDepth - LintelClearance, out shownBottom, out shownTop);
        }

        /// <summary>
        /// The continuous curtain's shown span (pure): from the lowest slat's bottom edge up to 4 mm below the head box's
        /// underside. False once the curtain has fully run up into the head box.
        /// </summary>
        public static bool ComputeCurtainSpan(int slatCount, float doorHeight, float openFraction, out float bottom, out float top)
        {
            bool visible;
            float b = ComputeSlatLocalY(0, slatCount, doorHeight, openFraction, out visible);
            bottom = b;
            top = b;
            if (!visible) return false;
            return ClipBelowLintel(b, 0f, doorHeight, doorHeight, out bottom, out top);
        }

        /// <summary>The door's open fraction one step on (pure): towards 1 while wanted open, towards 0 otherwise.</summary>
        public static float StepOpenFraction(float current, bool wantOpen, float dt, float ratePerSec)
        {
            float c = float.IsNaN(current) ? 0f : Math.Max(0f, Math.Min(1f, current));
            if (float.IsNaN(dt) || dt <= 0f || float.IsNaN(ratePerSec) || ratePerSec <= 0f) return c;
            float step = dt * ratePerSec;
            return wantOpen ? Math.Min(1f, c + step) : Math.Max(0f, c - step);
        }

        /// <summary>
        /// The door's open fraction one step on toward <paramref name="target"/> (pure), moving at most
        /// <paramref name="ratePerSec"/> x <paramref name="dt"/>; lands exactly on the target once within reach.
        /// </summary>
        public static float StepTowardOpen(float current, float target, float dt, float ratePerSec)
        {
            float c = float.IsNaN(current) ? 0f : Math.Max(0f, Math.Min(1f, current));
            float g = float.IsNaN(target) ? 0f : Math.Max(0f, Math.Min(1f, target));
            if (float.IsNaN(dt) || dt <= 0f || float.IsNaN(ratePerSec) || ratePerSec <= 0f) return c;
            float step = dt * ratePerSec;
            if (Math.Abs(g - c) <= step) return g;
            return g > c ? c + step : c - step;
        }

        /// <summary>
        /// Whether the door should be open (pure): the native hangar's doors are opening or stand (nearly) open, the native door
        /// transforms have left their rest pose, or the selection menu previews an aircraft inside this bay.
        /// </summary>
        public static bool ShouldOpen(bool nativeOpening, float nativeOpenAmount, bool nativeDoorsMoved, bool previewInBay)
        {
            if (nativeOpening || previewInBay || nativeDoorsMoved) return true;
            return !float.IsNaN(nativeOpenAmount) && nativeOpenAmount > .98f;
        }

        /// <summary>
        /// The open fraction the door should show (pure). A preview in the bay wants it fully open. With the native
        /// Hangar.doorState read, the door tracks its openAmount (clamped 0 .. 1) 1:1 in both directions: openAmount itself
        /// animates 0 -> 1 while opening and 1 -> 0 while closing, so a door that has only just begun opening (opening = true,
        /// openAmount = 0) stays shut rather than snapping open. Without the native state, 1 while the native door transforms
        /// have left their rest pose, else 0.
        /// </summary>
        public static float ComputeTargetOpen(bool haveNativeState, bool nativeOpening, float nativeOpenAmount, bool nativeDoorsMoved, bool previewInBay)
        {
            if (previewInBay) return 1f;
            if (haveNativeState)
                return Math.Max(0f, Math.Min(1f, float.IsNaN(nativeOpenAmount) ? 0f : nativeOpenAmount));
            return nativeDoorsMoved ? 1f : 0f;
        }

        /// <summary>The same as <see cref="ComputeTargetOpen"/> (pure).</summary>
        public static float ResolveTargetOpenFraction(bool haveNativeState, bool nativeOpening, float nativeOpenAmount, bool nativeDoorsMoved, bool previewInBay)
        {
            return ComputeTargetOpen(haveNativeState, nativeOpening, nativeOpenAmount, nativeDoorsMoved, previewInBay);
        }

        /// <summary>Whether a point in hangarRoom space is in or just at the mouth of a 23 m bay (pure; the menu's preview test).</summary>
        public static bool PreviewInBay(Vector3 local, float halfWidth, float height)
        {
            return PreviewInBay(local, halfWidth, height, DestroyerBayDepth);
        }

        /// <summary>
        /// Whether a point in hangarRoom space is in or just at the mouth of a bay <paramref name="bayDepth"/> deep (pure): up to
        /// 6 m out over the flight deck and no further in than the bay's back wall (z = bayDepth, no rear padding).
        /// </summary>
        public static bool PreviewInBay(Vector3 local, float halfWidth, float height, float bayDepth)
        {
            if (float.IsNaN(local.x) || float.IsNaN(local.y) || float.IsNaN(local.z)) return false;
            float depth = float.IsNaN(bayDepth) || bayDepth <= 0f ? DestroyerBayDepth : bayDepth;
            return Math.Abs(local.x) <= halfWidth + 3f && local.y >= -3f && local.y <= height + 6f && local.z >= -6f && local.z <= depth;
        }

        // ---------------------------------------------------------------- layout (pure)

        /// <summary>
        /// Every box of the door (pure). hangarRoom z: the curtain spans PlaneZ -/+ 0.03 (outer face 0.050, inner face 0.110);
        /// every detail stands 4 mm proud of a face, the rails stop 4 mm under the head box and 4 mm outboard of the curtain,
        /// and all details on one slat occupy strictly disjoint y bands, so no two faces of the door ever touch or overlap.
        /// </summary>
        private static List<PieceSpec> Layout(float halfWidth, float height)
        {
            var list = new List<PieceSpec>();
            float slatH = SlatHeight(SlatCount, height);
            float w = 2f * (halfWidth - RailWidth - LintelClearance);
            float outer = PlaneZ - SlatThickness * .5f, inner = PlaneZ + SlatThickness * .5f;
            const float barDepth = .016f, ribDepth = .016f, seamDepth = .010f, ribHeight = .055f;
            float barOuterZ = outer - (LintelClearance + barDepth * .5f);    // 0.030 .. 0.046
            float barInnerZ = inner + (LintelClearance + barDepth * .5f);    // 0.114 .. 0.130
            float ribZ = outer - (LintelClearance + ribDepth * .5f);         // 0.030 .. 0.046
            float seamOuterZ = outer - (LintelClearance + seamDepth * .5f);  // 0.036 .. 0.046
            float seamInnerZ = inner + (LintelClearance + seamDepth * .5f);  // 0.114 .. 0.124

            // one continuous curtain from the lowest slat's bottom edge up to 4 mm under the head box
            list.Add(MovingSpec("UT_HangarDoor_Curtain", 0, 0f, height, PlaneZ, w, SlatThickness, 0));
            // the yellow/black hazard bar along the lowest slat, both faces
            list.Add(MovingSpec("UT_HangarDoor_Hazard", 0, .02f, .28f, barOuterZ, w - .04f, barDepth, 2));
            list.Add(MovingSpec("UT_HangarDoor_HazardInner", 0, .02f, .28f, barInnerZ, w - .04f, barDepth, 2));
            for (int i = 0; i < SlatCount; i++)
            {
                // pressed ribs on the outer (flight-deck) face; the lowest slat carries only the high one, clear of the hazard bar
                if (i > 0)
                    list.Add(MovingSpec("UT_HangarDoor_Slat" + i + "_RibLow", i, slatH * .28f, slatH * .28f + ribHeight, ribZ, w - .10f, ribDepth, 1));
                list.Add(MovingSpec("UT_HangarDoor_Slat" + i + "_RibHigh", i, slatH * .66f, slatH * .66f + ribHeight, ribZ, w - .10f, ribDepth, 1));
                // a dark seam strip just under each slat joint, both faces (none above the top slat, which runs to the head box)
                if (i < SlatCount - 1)
                {
                    list.Add(MovingSpec("UT_HangarDoor_Slat" + i + "_Seam", i, slatH - SlatSeam, slatH - LintelClearance, seamOuterZ, w - .02f, seamDepth, 1));
                    list.Add(MovingSpec("UT_HangarDoor_Slat" + i + "_SeamInner", i, slatH - SlatSeam, slatH - LintelClearance, seamInnerZ, w - .02f, seamDepth, 1));
                }
            }
            // fixed side guide rails along the jambs (z 0.03 .. 0.17), ending 4 mm under the head box (z 0.03 .. 0.19)
            float railTop = height - LintelDepth - LintelClearance;
            for (int s = -1; s <= 1; s += 2)
            {
                PieceSpec rail = FixedSpec(s < 0 ? "UT_HangarDoor_RailPort" : "UT_HangarDoor_RailStarboard", 0f, railTop, PlaneZ + .02f, RailWidth, .14f, 1);
                rail.X = s * (halfWidth - RailWidth * .5f);
                list.Add(rail);
            }
            list.Add(FixedSpec("UT_HangarDoor_HeadBox", height - LintelDepth, height, PlaneZ + .03f, 2f * halfWidth, .16f, 1));
            return list;
        }

        private static PieceSpec MovingSpec(string name, int slat, float y0, float y1, float z, float width, float depth, int mat)
        {
            PieceSpec p = FixedSpec(name, y0, y1, z, width, depth, mat);
            p.Moving = true;
            p.Slat = slat;
            return p;
        }

        private static PieceSpec FixedSpec(string name, float y0, float y1, float z, float width, float depth, int mat)
        {
            PieceSpec p;
            p.Name = name;
            p.Moving = false;
            p.Slat = 0;
            p.Y0 = y0;
            p.Y1 = y1;
            p.X = 0f;
            p.Z = z;
            p.Width = width;
            p.Depth = depth;
            p.Mat = mat;
            return p;
        }

        /// <summary>The shown door-space y band of a piece at <paramref name="openFraction"/> (pure); false when hidden.</summary>
        private static bool ShownBand(PieceSpec p, float height, float openFraction, out float b0, out float b1)
        {
            b0 = p.Y0;
            b1 = p.Y1;
            if (!p.Moving) return b1 - b0 > 1e-4f;
            bool visible;
            float bottom = ComputeSlatLocalY(p.Slat, SlatCount, height, openFraction, out visible);
            return visible && ClipBelowLintel(bottom, p.Y0, p.Y1, height, out b0, out b1);
        }

        /// <summary>
        /// The hangarRoom-space boxes of every piece of the door shown at <paramref name="openFraction"/> (pure; the exact
        /// geometry <see cref="Apply"/> poses, for offline overlap checks).
        /// </summary>
        public static DoorBox[] ComputeDoorBoxes(float halfWidth, float height, float openFraction)
        {
            var result = new List<DoorBox>();
            if (!(halfWidth > .5f) || !(height > 1f)) return result.ToArray();
            List<PieceSpec> layout = Layout(halfWidth, height);
            for (int k = 0; k < layout.Count; k++)
            {
                PieceSpec p = layout[k];
                float b0, b1;
                if (!ShownBand(p, height, openFraction, out b0, out b1)) continue;
                DoorBox box;
                box.Name = p.Name;
                box.Min = new Vector3(p.X - p.Width * .5f, b0, p.Z - p.Depth * .5f);
                box.Max = new Vector3(p.X + p.Width * .5f, b1, p.Z + p.Depth * .5f);
                result.Add(box);
            }
            return result.ToArray();
        }

        // ---------------------------------------------------------------- build

        /// <summary>
        /// Builds the door inside <paramref name="hangarRoom"/> (z = 0 the sill plane, +Z into the bay) and binds it to the ship's
        /// native Hangar, for the class's own bay depth (frigate 22.5 m, destroyer 23 m).
        /// </summary>
        internal static SurfaceHangarDoor Attach(Transform hangarRoom, Transform shipRoot, float halfWidth, float height, bool frigate,
            Material panelMat, Material frameMat, Material hazardMat, int layer)
        {
            return Attach(hangarRoom, shipRoot, halfWidth, height, frigate, panelMat, frameMat, hazardMat, layer,
                frigate ? FrigateBayDepth : DestroyerBayDepth);
        }

        /// <summary>
        /// Builds the door inside <paramref name="hangarRoom"/> (z = 0 the sill plane, +Z into the bay) and binds it to the ship's
        /// native Hangar. <paramref name="halfWidth"/> / <paramref name="height"/>: the clear portal between the jambs and up to the
        /// bay's overhead, m; <paramref name="bayDepth"/>: the bay's clear depth behind the sill, m (the menu preview test ends at
        /// it; anything not above 1 m falls back to the class's own depth). The depth is set before the first preview sample, so
        /// the door's initial pose already uses it.
        /// </summary>
        internal static SurfaceHangarDoor Attach(Transform hangarRoom, Transform shipRoot, float halfWidth, float height, bool frigate,
            Material panelMat, Material frameMat, Material hazardMat, int layer, float bayDepth)
        {
            if (!hangarRoom || !(halfWidth > .5f) || !(height > 1f) || !panelMat) return null;
            if (!frameMat) frameMat = panelMat;
            if (!hazardMat) hazardMat = frameMat;
            var old = hangarRoom.Find("UT_HangarDoor");
            if (old)
            {
                var existing = old.GetComponent<SurfaceHangarDoor>();
                if (existing) return existing;
                UnityEngine.Object.Destroy(old.gameObject);
            }
            var go = new GameObject("UT_HangarDoor");
            go.layer = layer;
            go.transform.SetParent(hangarRoom, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            var door = go.AddComponent<SurfaceHangarDoor>();
            door.hangarRoom = hangarRoom;
            door.shipRoot = shipRoot ? shipRoot : hangarRoom.root;
            door.doorRoot = go.transform;
            door.halfWidth = halfWidth;
            door.height = height;
            door.frigate = frigate;
            door.bayDepth = bayDepth > 1f ? bayDepth : (frigate ? FrigateBayDepth : DestroyerBayDepth);
            door.Build(panelMat, frameMat, hazardMat, layer);
            door.FindHangar();
            // start at the native door's own position, so a bay that is already (half) open does not run up from shut
            bool shown;
            door.openFraction = door.CurrentTarget(out shown);
            door.Apply();
            return door;
        }

        /// <summary>
        /// The bay's clear depth behind the sill, m (the menu preview test ends exactly at it). Re-evaluates the door's pose at
        /// once, so a preview that is (or is no longer) inside the new depth shows straight away.
        /// </summary>
        internal void SetBayDepth(float depth)
        {
            if (float.IsNaN(depth) || !(depth > 1f)) return;
            bayDepth = depth;
            if (!hangarRoom || !doorRoot) return;
            bool shown;
            openFraction = CurrentTarget(out shown);
            Apply();
        }

        private void Build(Material panelMat, Material frameMat, Material hazardMat, int layer)
        {
            var mats = new[] { panelMat, frameMat, hazardMat };
            var sizes = new List<Vector3>();
            var meshes = new List<Mesh>();
            List<PieceSpec> layout = Layout(halfWidth, height);
            for (int k = 0; k < layout.Count; k++)
            {
                PieceSpec p = layout[k];
                // moving bands are unit-height boxes scaled in y every frame to their shown part; fixed parts are built to size
                var size = new Vector3(p.Width, p.Moving ? 1f : p.Y1 - p.Y0, p.Depth);
                int m = sizes.IndexOf(size);
                if (m < 0)
                {
                    m = sizes.Count;
                    sizes.Add(size);
                    meshes.Add(RigMesh.Box(size));
                }
                var node = Fixed(p.Name, meshes[m], mats[Math.Max(0, Math.Min(2, p.Mat))], layer);
                if (!p.Moving)
                {
                    node.localPosition = new Vector3(p.X, (p.Y0 + p.Y1) * .5f, p.Z);
                    continue;
                }
                node.localPosition = new Vector3(p.X, 0f, p.Z);
                // thin details cast no shadow (the curtain and the hazard bar do)
                var r = node.GetComponent<MeshRenderer>();
                if (r && p.Y1 - p.Y0 < .2f) r.shadowCastingMode = ShadowCastingMode.Off;
                Piece piece;
                piece.Node = node;
                piece.Spec = p;
                pieces.Add(piece);
            }
        }

        private Transform Fixed(string label, Mesh mesh, Material mat, int layer)
        {
            var go = new GameObject(label);
            go.layer = layer;
            go.transform.SetParent(doorRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go.transform;
        }

        // ---------------------------------------------------------------- native sync

        private void FindHangar()
        {
            hangarSearches++;
            nextHangarSearch = Time.time + 2f;
            if (!shipRoot) return;
            Hangar best = null;
            float bestD = float.MaxValue;
            foreach (var h in shipRoot.GetComponentsInChildren<Hangar>(true))
            {
                if (!h) continue;
                float d = (h.transform.position - hangarRoom.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = h; }
            }
            hangar = best;
            nativeDoors = null;
            if (!hangar || DoorsField == null) return;
            var doors = DoorsField.GetValue(hangar) as HangarDoor[];
            if (doors == null) return;
            var list = new List<Transform>();
            foreach (var d in doors) if (d != null && d.transform) list.Add(d.transform);
            nativeDoors = list.ToArray();
            nativeRestPos = new Vector3[nativeDoors.Length];
            nativeRestRot = new Quaternion[nativeDoors.Length];
            for (int i = 0; i < nativeDoors.Length; i++)
            {
                nativeRestPos[i] = nativeDoors[i].localPosition;
                nativeRestRot[i] = nativeDoors[i].localRotation;
            }
        }

        private static void ReadStateFields()
        {
            stateFieldsRead = true;
            if (DoorStateField == null) return;
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            openingField = DoorStateField.FieldType.GetField("opening", any);
            openAmountField = DoorStateField.FieldType.GetField("openAmount", any);
        }

        /// <summary>
        /// The native hangar door's state: <paramref name="haveState"/> says whether Hangar.doorState was actually read (then
        /// <paramref name="opening"/> / <paramref name="openAmount"/> are live); otherwise <paramref name="moved"/> says whether
        /// the native door leaves have left their rest pose.
        /// </summary>
        private void NativeState(out bool haveState, out bool opening, out float openAmount, out bool moved)
        {
            haveState = false;
            opening = false;
            openAmount = 0f;
            moved = false;
            if (!hangar) return;
            if (!stateFieldsRead) ReadStateFields();
            try
            {
                if (DoorStateField != null && openingField != null)
                {
                    object state = DoorStateField.GetValue(hangar);
                    if (state != null)
                    {
                        opening = (bool)openingField.GetValue(state);
                        if (openAmountField != null) openAmount = (float)openAmountField.GetValue(state);
                        haveState = true;
                    }
                }
            }
            catch (Exception) { haveState = false; opening = false; openAmount = 0f; }
            if (haveState || nativeDoors == null) return;
            // fallback: the native door leaves have moved off their rest pose
            for (int i = 0; i < nativeDoors.Length; i++)
            {
                var t = nativeDoors[i];
                if (!t) continue;
                if ((t.localPosition - nativeRestPos[i]).sqrMagnitude > .0025f || Quaternion.Angle(t.localRotation, nativeRestRot[i]) > 2f)
                {
                    moved = true;
                    return;
                }
            }
        }

        private static float menuCheckedAt = float.NegativeInfinity;
        private static AircraftSelectionMenu menu;
        private static Aircraft menuPreview;

        /// <summary>The aircraft the selection menu is previewing, if it is up (looked up at most twice a second).</summary>
        private static Aircraft MenuPreview()
        {
            float now = Time.unscaledTime;
            if (now - menuCheckedAt < .5f) return menuPreview;
            menuCheckedAt = now;
            menuPreview = null;
            if (!menu) menu = UnityEngine.Object.FindFirstObjectByType<AircraftSelectionMenu>();
            if (!menu || !menu.isActiveAndEnabled || PreviewField == null) return null;
            try { menuPreview = PreviewField.GetValue(menu) as Aircraft; }
            catch (Exception) { menuPreview = null; }
            return menuPreview;
        }

        /// <summary>Whether the aircraft selection menu is up (the cached instance found by <see cref="MenuPreview"/>).</summary>
        private static bool MenuActive()
        {
            if (!menu) MenuPreview();
            return menu && menu.isActiveAndEnabled;
        }

        /// <summary>
        /// The open fraction the door should show now (see <see cref="ComputeTargetOpen"/>); <paramref name="preview"/> says
        /// whether the selection menu is previewing an aircraft in this bay.
        /// </summary>
        private float CurrentTarget(out bool preview)
        {
            bool haveState, opening, moved;
            float amount;
            NativeState(out haveState, out opening, out amount, out moved);
            preview = false;
            var shown = MenuPreview();
            if (shown && shown.gameObject.activeInHierarchy)
                preview = PreviewInBay(hangarRoom.InverseTransformPoint(shown.transform.position), halfWidth, height, bayDepth);
            return ComputeTargetOpen(haveState, opening, amount, moved, preview);
        }

        private void Update()
        {
            if (!hangarRoom) { Destroy(gameObject); return; }
            if (!hangar && hangarSearches < 10 && Time.time >= nextHangarSearch) FindHangar();
            bool preview;
            float target = CurrentTarget(out preview);
            // the selection menu may pause the game; its preview still opens the door on unscaled time, and the door still
            // closes on unscaled time once the paused preview moves out of the bay
            float dt = Time.deltaTime;
            if (dt <= 0f && (preview || openFraction > 0f) && MenuActive()) dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            // mid-travel targets follow the native door's own openAmount (1:1); end targets run at the door's own rate
            bool tracking = !preview && target > .001f && target < .999f;
            float next = StepTowardOpen(openFraction, target, dt, tracking ? TrackRatePerSec : OpenRatePerSec);
            if (next != openFraction)
            {
                openFraction = next;
                Apply();
            }
        }

        private void Apply()
        {
            for (int k = 0; k < pieces.Count; k++)
            {
                Piece p = pieces[k];
                if (!p.Node) continue;
                float b0, b1;
                // every moving piece ends 4 mm under the head box's underside (see Layout / ComputeDoorBoxes)
                bool show = ShownBand(p.Spec, height, openFraction, out b0, out b1);
                if (p.Node.gameObject.activeSelf != show) p.Node.gameObject.SetActive(show);
                if (!show) continue;
                Vector3 at = p.Node.localPosition;
                p.Node.localPosition = new Vector3(at.x, (b0 + b1) * .5f, at.z);
                p.Node.localScale = new Vector3(1f, b1 - b0, 1f);
            }
        }

        private void OnDestroy()
        {
            foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
                if (mf && mf.sharedMesh && mf.sharedMesh.name.StartsWith("UT_Rig_", StringComparison.Ordinal)) Destroy(mf.sharedMesh);
        }
    }

    /// <summary>Closed, flat-shaded procedural meshes for the hangar door and the buoy launcher rigs (Core 0.0.33).</summary>
    internal static class RigMesh
    {
        private sealed class Builder
        {
            private readonly List<Vector3> v = new List<Vector3>();
            private readonly List<Vector3> n = new List<Vector3>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<int> t = new List<int>();

            /// <summary>A planar convex face; its winding is fixed so that it faces <paramref name="normal"/>.</summary>
            internal void Face(Vector3[] p, Vector3 normal)
            {
                if (p.Length < 3) return;
                Vector3 c = Vector3.Cross(p[1] - p[0], p[2] - p[0]);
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

            internal Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetUVs(0, uv);
                m.SetTriangles(t, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>A box of <paramref name="size"/> centred on its origin.</summary>
        internal static Mesh Box(Vector3 size)
        {
            var b = new Builder();
            Vector3 h = size * .5f;
            Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
            for (int a = 0; a < 3; a++)
            {
                Vector3 nn = axes[a], u = axes[(a + 1) % 3], w = axes[(a + 2) % 3];
                float hn = Vector3.Dot(h, nn), hu = Vector3.Dot(h, u), hw = Vector3.Dot(h, w);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 c = nn * (hn * s);
                    b.Face(new[] { c - u * hu - w * hw, c - u * hu + w * hw, c + u * hu + w * hw, c + u * hu - w * hw }, nn * s);
                }
            }
            return b.Build("UT_Rig_Box");
        }

        /// <summary>A capped prism of <paramref name="sides"/> faces along +Y, from y0 to y1, radius r, centred on the Y axis.</summary>
        internal static Mesh PrismY(float r, float y0, float y1, int sides)
        {
            return AnnulusY(0f, r, y0, y1, sides);
        }

        /// <summary>A ring (rIn > 0) or a capped prism (rIn = 0) along +Y from y0 to y1.</summary>
        internal static Mesh AnnulusY(float rIn, float rOut, float y0, float y1, int sides, bool closeBase = true)
        {
            var b = new Builder();
            int k = Math.Max(3, sides);
            var o = new Vector3[k];
            var i = new Vector3[k];
            for (int j = 0; j < k; j++)
            {
                float a = (j + .5f) * 2f * Mathf.PI / k;
                o[j] = new Vector3(Mathf.Cos(a) * rOut, 0f, Mathf.Sin(a) * rOut);
                i[j] = new Vector3(Mathf.Cos(a) * rIn, 0f, Mathf.Sin(a) * rIn);
            }
            Vector3 lo = new Vector3(0f, y0, 0f), hi = new Vector3(0f, y1, 0f);
            for (int j = 0; j < k; j++)
            {
                int q = (j + 1) % k;
                Vector3 mid = (o[j] + o[q]) * .5f;
                b.Face(new[] { o[j] + lo, o[q] + lo, o[q] + hi, o[j] + hi }, mid.normalized);
                if (rIn > 1e-4f)
                {
                    Vector3 mi = (i[j] + i[q]) * .5f;
                    b.Face(new[] { i[j] + lo, i[q] + lo, i[q] + hi, i[j] + hi }, -mi.normalized);
                    b.Face(new[] { i[j] + hi, i[q] + hi, o[q] + hi, o[j] + hi }, Vector3.up);
                    if (closeBase) b.Face(new[] { i[j] + lo, i[q] + lo, o[q] + lo, o[j] + lo }, Vector3.down);
                }
            }
            if (rIn <= 1e-4f)
            {
                var top = new Vector3[k];
                var bottom = new Vector3[k];
                for (int j = 0; j < k; j++) { top[j] = o[j] + hi; bottom[j] = o[j] + lo; }
                b.Face(top, Vector3.up);
                b.Face(bottom, Vector3.down);
            }
            return b.Build("UT_Rig_Prism");
        }

        /// <summary>A plain lit material in the URP / Standard shader, or null.</summary>
        internal static Material Paint(string label, Color colour, float metallic, float smoothness)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) shader = Shader.Find("Standard");
            if (!shader) shader = Shader.Find("Sprites/Default");
            if (!shader) return null;
            var m = new Material(shader) { name = label, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", colour);
            if (m.HasProperty("_Color")) m.SetColor("_Color", colour);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            return m;
        }
    }
}
