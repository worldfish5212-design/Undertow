using System;
using System.Collections.Generic;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// The animated deck and hull fittings of a signed surface hull (Core 0.0.28), built at run time over the static
    /// fitting meshes of UndertowSurfaceHull: the hinged armoured TD-1 hatch on the stern transom (open while a TD-1 is
    /// streamed), the port and starboard 324 mm bays (dark recess, triple tube muzzles and hazard-framed upper / lower blast
    /// shutters that swing open for an ATT-16 or LT-324), and the outboard-canted NM-2 mortar banks (four tubes at 35 deg,
    /// hinged blast cover) and MD-6 canister dispensers (two canisters at 28 deg, split muzzle doors) in place of the
    /// old vertical lockers, with a propellant puff along the bore. Everything is cosmetic and local to each peer; the
    /// countermeasures leave from <see cref="TryGetLaunchPose"/>. The pure arithmetic is checked offline.
    /// </summary>
    public sealed partial class SurfaceFittings : MonoBehaviour
    {
        // ---------------------------------------------------------------- the numbers (checked offline)

        internal const float VlsDoorMaxDeg = 88f, VlsOpenSeconds = .22f, VlsHoldSeconds = 1.6f, VlsCloseSeconds = .45f;
        internal const int VlsCapacity = 16;
        internal const float TowDoorMaxDeg = 88f, TowDoorOpenSeconds = 1.1f, TowDoorCloseSeconds = 1.4f;
        internal const float Slot324MaxDeg = 95f, Slot324OpenSeconds = .35f, Slot324HoldSeconds = 2.0f, Slot324CloseSeconds = .45f;
        internal const float Nm2ElevationDeg = 35f, Nm2CoverDeg = 78f;
        internal const float Md6ElevationDeg = 28f, Md6DoorDeg = 82f;
        internal const float LauncherOpenSeconds = .16f, LauncherHoldSeconds = 1.3f, LauncherCloseSeconds = .5f;
        /// <summary>A tow request without a streamed TD-1 (a failed deployment) lets the hatch close again after this, s.</summary>
        internal const float TowRequestSeconds = 3f;

        /// <summary>The hinge angle at an open fraction (smoothstep, clamped 0..1): 0 shut, <paramref name="maxAngleDeg"/> open.</summary>
        internal static float ComputeDoorAngle(float openFraction, float maxAngleDeg)
        {
            if (float.IsNaN(openFraction)) openFraction = 0f;
            float f = openFraction < 0f ? 0f : openFraction > 1f ? 1f : openFraction;
            return maxAngleDeg * f * f * (3f - 2f * f);
        }

        /// <summary>The open fraction of a pulsed door <paramref name="elapsed"/> s after the pulse: opening, held, closing, shut.</summary>
        internal static float ComputePulseFraction(float elapsed, float openSeconds, float holdSeconds, float closeSeconds)
        {
            if (float.IsNaN(elapsed) || elapsed <= 0f) return 0f;
            if (elapsed < openSeconds) return elapsed / openSeconds;
            elapsed -= Math.Max(0f, openSeconds);
            if (elapsed <= holdSeconds) return 1f;
            elapsed -= holdSeconds;
            if (elapsed < closeSeconds) return 1f - elapsed / closeSeconds;
            return 0f;
        }

        /// <summary>
        /// The bore of an outboard-canted launcher in ship space (unit): <paramref name="elevationDeg"/> up from the deck and
        /// straight out to starboard (+X) or port (-X), no fore-aft component.
        /// </summary>
        internal static Vector3 ComputeAngledBoreLocal(bool starboard, float elevationDeg)
        {
            float e = elevationDeg * Mathf.Deg2Rad;
            return new Vector3((starboard ? 1f : -1f) * Mathf.Cos(e), Mathf.Sin(e), 0f);
        }

        internal static float ElevationFor(string model)
        {
            return model == "NM-2" ? Nm2ElevationDeg : model == "MD-6" ? Md6ElevationDeg : 0f;
        }

        internal static float CoverAngleFor(string model)
        {
            return model == "NM-2" ? Nm2CoverDeg : model == "MD-6" ? Md6DoorDeg : 0f;
        }

        /// <summary>A static fitting mesh (any level of detail) of <paramref name="group"/> on the signed hull, by its name.</summary>
        internal static bool IsStaticFitting(string name, string group)
        {
            return name != null && group != null && name.IndexOf("_fit_" + group, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>How deep the 324 mm bay is from the hull's outer face, m (the measured fit_slot324 depth of each class).</summary>
        internal static float Slot324Depth(bool frigate) { return frigate ? .68f : .84f; }

        /// <summary>
        /// The deck a launcher pod stands on (art y): Fathom's lockers share one deck; on Dynamo-S the aft locker (lower z
        /// fraction) is on the hangar roof at the top of the merged bounds and the forward one on the main deck.
        /// </summary>
        internal static float LockerDeckY(float minY, float maxY, bool frigate, float zFraction)
        {
            if (frigate || maxY - minY < 3f) return minY;
            return zFraction < .5f ? maxY - 1.3f : minY;
        }

        /// <summary>The point at a fraction of art bounds, x mirrored for port.</summary>
        internal static Vector3 FractionPoint(Vector3 min, Vector3 size, Vector3 fraction, bool starboard)
        {
            float fx = starboard ? fraction.x : 1f - fraction.x;
            return new Vector3(min.x + size.x * fx, min.y + size.y * fraction.y, min.z + size.z * fraction.z);
        }

        // ---------------------------------------------------------------- the moving parts

        private sealed class Leaf
        {
            internal Transform Node;
            internal Quaternion Rest;
            internal Vector3 Axis;
            internal float MaxDeg;
        }

        private sealed class Door
        {
            internal readonly List<Leaf> Leaves = new List<Leaf>();
            internal float Open, Hold, Close;
            internal float PulseAt = float.NegativeInfinity;
            internal float Fraction;
            internal bool Pulsed;
            internal Transform Muzzle;
            internal float PuffAt = float.NegativeInfinity, PuffScale;
            internal string Model;
        }

        private SurfaceEscort escort;
        private Ship ship;
        private Transform hull, root;
        private Transform radarSpinPivot;
        internal const float RadarSpinRpm = 20f;
        public bool HasRadarSpin { get { return radarSpinPivot != null; } }
        public float RadarSpinAngleDeg { get; private set; }

        internal static float ComputeRadarSpinDeg(float timeSec, float rpm)
        {
            if (float.IsNaN(timeSec) || float.IsInfinity(timeSec) ||
                float.IsNaN(rpm) || float.IsInfinity(rpm)) return 0f;
            double angle = ((double)timeSec * rpm * 6d) % 360d;
            float wrapped = (float)(angle < 0d ? angle + 360d : angle);
            return wrapped < 360f ? wrapped : 0f;
        }
        private bool frigate, built;
        private Door towDoor;
        private Door[] vls;
        public bool HasVlsHatches { get { return VlsCellCount > 0; } }
        public int VlsCellCount { get { return vls == null ? 0 : vls.Length; } }
        private readonly Door[] slot324 = new Door[2];
        private readonly Door[] nm2 = new Door[2];
        private readonly Door[] md6 = new Door[2];
        private readonly List<Door> doors = new List<Door>();
        private readonly List<Renderer> hiddenStatic = new List<Renderer>();
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private Material steel, darkSteel, paint, accent, bay, hazard;
        private bool towRequested;
        private float towRequestedAt;
        private int layer;

        /// <summary>Counted for the in-game checks.</summary>
        public int Pulses { get; private set; }
        public bool HasTowDoor { get { return towDoor != null; } }
        public bool HasSlot324 { get { return slot324[0] != null || slot324[1] != null; } }
        public bool HasLaunchers { get { return nm2[0] != null || nm2[1] != null || md6[0] != null || md6[1] != null; } }
        /// <summary>The TD-1 hatch's open fraction (0 shut, 1 open).</summary>
        public float TowDoorFraction { get { return towDoor != null ? towDoor.Fraction : 0f; } }

        internal void Build(SurfaceEscort owner, Transform signedHull, bool isFrigate)
        {
            TearDown();
            escort = owner;
            ship = GetComponent<Ship>();
            hull = signedHull;
            frigate = isFrigate;
            if (!hull) return;
            layer = hull.gameObject.layer;
            var node = new GameObject("UndertowSurfaceFittings");
            root = node.transform;
            root.SetParent(transform, false);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            root.localScale = Vector3.one;
            Paints();
            int parts = 0;
            try { if (BuildTowDoor()) parts++; }
            catch (Exception ex) { Warn("tow hatch", ex); }
            try { if (BuildVlsHatches()) parts++; }
            catch (Exception ex) { Warn("VLS hatches", ex); }
            try { if (BuildSlot324()) parts++; }
            catch (Exception ex) { Warn("324 bays", ex); }
            try { if (BuildLaunchers()) parts++; }
            catch (Exception ex) { Warn("decoy launchers", ex); }
            try { if (BuildHangarBay()) parts++; }
            catch (Exception ex) { Warn("hangar bay", ex); }
            try { if (BuildRadarSpin()) parts++; }
            catch (Exception ex) { Warn("mast radar", ex); }
            try { if (BuildAtr10()) parts++; }
            catch (Exception ex) { Warn("ATR-10 launchers", ex); }
            built = true;
            if (UndertowPlugin.Log != null)
                UndertowPlugin.Log.LogInfo("Undertow fittings on " + name + ": tow hatch " + HasTowDoor + ", 324 bays " + HasSlot324 +
                    ", VLS cells " + VlsCellCount + ", angled launchers " + HasLaunchers + ", hangar bay " + HasHangarBay + ", ATR-10 turrets " + HasAtr10 +
                    " (" + parts + " groups, " + HomedGroups + " on their live sections)");
        }

        private void Warn(string what, Exception ex)
        {
            if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow fittings " + what + ": " + ex.Message);
        }

        // ---------------------------------------------------------------- what the ship asks of them

        /// <summary>Holds the TD-1 transom hatch open (it also stays open while this ship's TD-1 is streamed) or lets it close.</summary>
        public void SetTowDoorOpen(bool open)
        {
            towRequested = open;
            towRequestedAt = Time.time;
            if (open && towDoor != null) Pulses++;
        }

        /// <summary>Swings one side's 324 mm bay shutters open (0.35 s), holds them 2 s and closes them.</summary>
        public void PulseSlot324(bool starboard)
        {
            Pulse(slot324[starboard ? 1 : 0]);
        }

        /// <summary>Snaps an NM-2 / MD-6 launcher's cover or muzzle doors open and puffs propellant smoke along its bore.</summary>
        public void PulseLauncher(string model, bool starboard)
        {
            Door door = Launcher(model, starboard);
            if (door == null) return;
            Pulse(door);
            door.PuffAt = Time.time + door.Open * .8f;
        }

        internal static int VlsIndex(int sequence, int count)
        {
            return ((sequence % count) + count) % count;
        }

        internal Transform VlsMuzzle(string model, int sequence)
        {
            if (!built || !HasVlsHatches) return null;
            Door door = vls[VlsIndex(sequence, VlsCellCount)];
            if (door.Model != model || !door.Muzzle || !door.Muzzle.gameObject.activeInHierarchy) return null;
            ShipPart part = door.Muzzle.GetComponentInParent<ShipPart>();
            return part && part.IsDetached() ? null : door.Muzzle;
        }

        public bool PulseVls(string model, int cellIndex, out Vector3 muzzleWorld)
        {
            muzzleWorld = Vector3.zero;
            Transform mouth = VlsMuzzle(model, cellIndex);
            if (!mouth) return false;
            Door door = vls[VlsIndex(cellIndex, VlsCellCount)];
            Pulse(door);
            door.PuffAt = Time.time + door.Open;
            muzzleWorld = mouth.position;
            return true;
        }

        private Door Launcher(string model, bool starboard)
        {
            int i = starboard ? 1 : 0;
            if (model == "NM-2") return nm2[i] ?? nm2[1 - i];
            if (model == "MD-6") return md6[i] ?? md6[1 - i];
            return null;
        }

        private void Pulse(Door door)
        {
            if (door == null) return;
            float now = Time.time;
            // a door still open is held from where it is, not slammed shut and opened again
            door.PulseAt = now - door.Open * Mathf.Clamp01(door.Fraction);
            door.Pulsed = true;
            Pulses++;
        }

        /// <summary>
        /// Where a store leaves its animated fitting (world): an NM-2 / MD-6 the muzzle of its canted bore (outboard and up),
        /// an ATT-16 / LT-324 the open 324 mm bay (outboard), a TD-1 the open transom hatch (aft).
        /// </summary>
        public bool TryGetLaunchPose(string model, bool starboard, out Vector3 worldPos, out Vector3 worldDir)
        {
            worldPos = Vector3.zero;
            worldDir = Vector3.forward;
            if (!built) return false;
            Door door = null;
            if (model == "NM-2" || model == "MD-6") door = Launcher(model, starboard);
            else if (model == "ATT-16" || model == "LT-324") door = slot324[starboard ? 1 : 0] ?? slot324[starboard ? 0 : 1];
            else if (model == "TD-1") door = towDoor;
            if (door == null || !door.Muzzle || !door.Muzzle.gameObject.activeInHierarchy) return false;
            worldPos = door.Muzzle.position;
            worldDir = door.Muzzle.forward;
            return true;
        }

        // ---------------------------------------------------------------- animation

        // Sample a running pulse on an isolated preview hull using the same
        // timing, leaf transforms and axis signs as a regular frame.
        internal void PoseVls(int cell, float elapsed)
        {
            vls[cell].PulseAt = Time.time - elapsed;
            LateUpdate();
        }

        private void LateUpdate()
        {
            if (!built) return;
            if (!hull || !root)
            {
                TearDown();
                return;
            }
            // the fittings ride their live sections, so a broken ship carries them on its wreck sections
            float now = Time.time, dt = Time.deltaTime;
            if (radarSpinPivot)
            {
                RadarSpinAngleDeg = ComputeRadarSpinDeg(now, RadarSpinRpm);
                radarSpinPivot.localRotation = Quaternion.Euler(0f, RadarSpinAngleDeg, 0f);
            }
            UpdateAtr10(now, dt);
            UpdateHangarLight();
            if (towDoor != null)
            {
                bool streaming = Td1Streaming();
                bool want = streaming || (towRequested && now - towRequestedAt < TowRequestSeconds);
                if (streaming) towRequestedAt = now;
                float rate = want ? 1f / TowDoorOpenSeconds : 1f / TowDoorCloseSeconds;
                towDoor.Fraction = Mathf.MoveTowards(towDoor.Fraction, want ? 1f : 0f, rate * dt);
            }
            for (int i = 0; i < doors.Count; i++)
            {
                Door door = doors[i];
                if (door != towDoor && door.Pulsed)
                {
                    door.Fraction = ComputePulseFraction(now - door.PulseAt, door.Open, door.Hold, door.Close);
                    if (now - door.PulseAt > door.Open + door.Hold + door.Close) { door.Pulsed = false; door.Fraction = 0f; }
                }
                if (door.PuffAt > float.NegativeInfinity && now >= door.PuffAt)
                {
                    door.PuffAt = float.NegativeInfinity;
                    if (door.Muzzle) OrdnanceEffects.MuzzlePuff(door.Muzzle.position, door.Muzzle.forward, door.PuffScale);
                }
                for (int j = 0; j < door.Leaves.Count; j++)
                {
                    Leaf leaf = door.Leaves[j];
                    if (!leaf.Node) continue;
                    leaf.Node.localRotation = leaf.Rest * Quaternion.AngleAxis(ComputeDoorAngle(door.Fraction, leaf.MaxDeg), leaf.Axis);
                }
            }
        }

        private bool Td1Streaming()
        {
            if (!ship) ship = GetComponent<Ship>();
            if (!ship) return false;
            var live = CountermeasureEntity.Live;
            for (int i = 0; i < live.Count; i++)
            {
                CountermeasureEntity c = live[i];
                if (c && c.Active && c.Model == "TD-1" && c.Launcher == (Unit)ship) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- the signed hull's fitting meshes

        /// <summary>The LOD0 mesh of a fitting group in the hull's own (art) space.</summary>
        private bool FittingBounds(string group, out Bounds bounds)
        {
            bounds = new Bounds();
            string suffix = "_LOD0_fit_" + group;
            foreach (var mesh in hull.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mesh || !mesh.sharedMesh || !mesh.name.EndsWith(suffix, StringComparison.Ordinal)) continue;
                var local = mesh.sharedMesh.bounds;
                var matrix = hull.worldToLocalMatrix * mesh.transform.localToWorldMatrix;
                bounds = new Bounds(matrix.MultiplyPoint3x4(local.center), Vector3.zero);
                for (int i = 0; i < 8; i++)
                {
                    var signs = new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
                    bounds.Encapsulate(matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, signs)));
                }
                return true;
            }
            return false;
        }

        /// <summary>Hides every level of detail of a static fitting the animated one replaces (no z-fighting).</summary>
        private void HideStatic(string group)
        {
            foreach (var r in hull.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r || r.forceRenderingOff) continue;
                var filter = r.GetComponent<MeshFilter>();
                string meshName = filter && filter.sharedMesh ? filter.sharedMesh.name : null;
                if (!IsStaticFitting(r.gameObject.name, group) && !IsStaticFitting(meshName, group)) continue;
                r.forceRenderingOff = true;
                hiddenStatic.Add(r);
            }
        }

        /// <summary>Art space (the registered hull's) to ship space (this root's).</summary>
        private Vector3 ToShip(Vector3 art)
        {
            return transform.InverseTransformPoint(hull.TransformPoint(art));
        }

        private bool BridgeR3()
        {
            return hull.Find("Anchor_DynamoBridgeR3");
        }

        // ---------------------------------------------------------------- TD-1: the stern transom hatch

        private bool BuildTowDoor()
        {
            Bounds b;
            if (!FittingBounds("tow_doors", out b)) return false;
            Vector3 port = b.min + Vector3.Scale(b.size, SurfaceDisplayMount.Td1TransomFraction(frigate));
            Vector3 c = ToShip(port);
            float face = c.z - .02f;
            const float w = 1.5f, h = 1.5f;
            Transform frame = Group("UT_TowHatch", new Vector3(c.x, c.y, face), Quaternion.identity);
            // the dark bay behind the hatch, and its armoured lip
            Part(frame, "Bay", Box(new Vector3(w, h, .04f), 1f), bay, new Vector3(0f, 0f, -.01f));
            Part(frame, "LipTop", Box(new Vector3(w + .2f, .1f, .12f), 1f), darkSteel, new Vector3(0f, h * .5f + .05f, -.06f));
            Part(frame, "LipBottom", Box(new Vector3(w + .2f, .1f, .12f), 1f), darkSteel, new Vector3(0f, -h * .5f - .05f, -.06f));
            Part(frame, "LipPort", Box(new Vector3(.1f, h, .12f), 1f), darkSteel, new Vector3(-w * .5f - .05f, 0f, -.06f));
            Part(frame, "LipStarboard", Box(new Vector3(.1f, h, .12f), 1f), darkSteel, new Vector3(w * .5f + .05f, 0f, -.06f));
            Part(frame, "Fairlead", Cylinder(.16f, .22f, 10, 1f), darkSteel, new Vector3(0f, -h * .5f + .28f, -.02f), Quaternion.identity);
            // the hatch hangs from its top edge and swings up and aft (+X rotation takes its lower edge to -Z)
            Transform hinge = Group("Hinge", Vector3.zero, Quaternion.identity, frame);
            hinge.localPosition = new Vector3(0f, h * .5f, -.1f);
            Part(hinge, "Leaf", Box(new Vector3(w - .04f, h - .04f, .08f), 1f), paint, new Vector3(0f, -(h - .04f) * .5f, -.04f));
            Part(hinge, "LeafRib", Box(new Vector3(w - .3f, .08f, .06f), 1f), darkSteel, new Vector3(0f, -h * .5f, -.1f));
            Part(frame, "HingePinPort", Cylinder(.05f, .3f, 8, 1f), darkSteel, new Vector3(-w * .3f - .15f, h * .5f, -.1f), Quaternion.Euler(0f, 90f, 0f));
            Part(frame, "HingePinStarboard", Cylinder(.05f, .3f, 8, 1f), darkSteel, new Vector3(w * .3f - .15f, h * .5f, -.1f), Quaternion.Euler(0f, 90f, 0f));
            towDoor = new Door { Open = TowDoorOpenSeconds, Hold = 0f, Close = TowDoorCloseSeconds, Model = "TD-1" };
            towDoor.Leaves.Add(new Leaf { Node = hinge, Rest = hinge.localRotation, Axis = Vector3.right, MaxDeg = TowDoorMaxDeg });
            Transform muzzle = Group("Muzzle", Vector3.zero, Quaternion.identity, frame);
            muzzle.localPosition = new Vector3(0f, -h * .5f + .28f, -.8f);
            muzzle.localRotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
            towDoor.Muzzle = muzzle;
            doors.Add(towDoor);
            Rehome(frame, "tow_doors", false);
            return true;
        }

        // ---------------------------------------------------------------- the 324 mm bays

        private bool BuildSlot324()
        {
            Bounds b;
            if (!FittingBounds("slot324", out b)) return false;
            float outer = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x));
            Vector3 scale = hull.localScale;
            float depth = Slot324Depth(frigate) * Mathf.Abs(scale.x);
            float height = b.size.y * Mathf.Abs(scale.y), length = b.size.z * Mathf.Abs(scale.z);
            for (int side = 0; side < 2; side++)
            {
                bool starboard = side == 1;
                float s = starboard ? 1f : -1f;
                Vector3 c = ToShip(new Vector3(s * outer, b.center.y, b.center.z));
                // the frame's +X is outboard on either side
                Transform frame = Group(starboard ? "UT_Bay324_Starboard" : "UT_Bay324_Port", c,
                    Quaternion.LookRotation(Vector3.forward, Vector3.up));
                float o = s;
                // the recess: back plate, walls and the three tube muzzles
                Part(frame, "Back", Box(new Vector3(.04f, height, length), 1f), bay, new Vector3(o * (-depth + .03f), 0f, 0f));
                Part(frame, "WallTop", Box(new Vector3(depth, .08f, length), 1f), darkSteel, new Vector3(o * -depth * .5f, height * .5f - .04f, 0f));
                Part(frame, "WallBottom", Box(new Vector3(depth, .08f, length), 1f), darkSteel, new Vector3(o * -depth * .5f, -height * .5f + .04f, 0f));
                Part(frame, "WallFore", Box(new Vector3(depth, height, .08f), 1f), darkSteel, new Vector3(o * -depth * .5f, 0f, length * .5f - .04f));
                Part(frame, "WallAft", Box(new Vector3(depth, height, .08f), 1f), darkSteel, new Vector3(o * -depth * .5f, 0f, -length * .5f + .04f));
                Quaternion outboard = Quaternion.LookRotation(new Vector3(o, 0f, 0f), Vector3.up);
                for (int t = -1; t <= 1; t++)
                {
                    Vector3 at = new Vector3(o * (-depth + .05f), -height * .12f, t * Mathf.Min(1.15f, length * .27f));
                    Part(frame, "Tube" + (t + 1), Cylinder(.2f, depth * .62f, 10, 1f), steel, at, outboard);
                    Part(frame, "Bore" + (t + 1), Cylinder(.16f, depth * .62f + .01f, 10, 1f), bay, at, outboard);
                }
                // the hazard-striped frame round the opening
                float lip = .09f;
                Part(frame, "HazardTop", Box(new Vector3(.05f, lip, length + 2f * lip), 2f), hazard, new Vector3(o * .03f, height * .5f + lip * .5f, 0f));
                Part(frame, "HazardBottom", Box(new Vector3(.05f, lip, length + 2f * lip), 2f), hazard, new Vector3(o * .03f, -height * .5f - lip * .5f, 0f));
                Part(frame, "HazardFore", Box(new Vector3(.05f, height, lip), 2f), hazard, new Vector3(o * .03f, 0f, length * .5f + lip * .5f));
                Part(frame, "HazardAft", Box(new Vector3(.05f, height, lip), 2f), hazard, new Vector3(o * .03f, 0f, -length * .5f - lip * .5f));
                // two shutters: the upper hangs from the top edge, the lower stands on the bottom one; both swing outboard
                var door = new Door { Open = Slot324OpenSeconds, Hold = Slot324HoldSeconds, Close = Slot324CloseSeconds, Model = "324" };
                float half = height * .5f - .01f;
                Transform upper = Group("UpperHinge", Vector3.zero, Quaternion.identity, frame);
                upper.localPosition = new Vector3(o * .07f, height * .5f, 0f);
                Part(upper, "Shutter", Box(new Vector3(.07f, half, length - .02f), 1f), paint, new Vector3(0f, -half * .5f, 0f));
                Part(upper, "Rib", Box(new Vector3(.05f, .07f, length - .3f), 1f), darkSteel, new Vector3(o * .05f, -half * .55f, 0f));
                Transform lower = Group("LowerHinge", Vector3.zero, Quaternion.identity, frame);
                lower.localPosition = new Vector3(o * .07f, -height * .5f, 0f);
                Part(lower, "Shutter", Box(new Vector3(.07f, half, length - .02f), 1f), paint, new Vector3(0f, half * .5f, 0f));
                Part(lower, "Rib", Box(new Vector3(.05f, .07f, length - .3f), 1f), darkSteel, new Vector3(o * .05f, half * .55f, 0f));
                // +Z rotation takes the upper shutter's lower edge to +X (starboard outboard); mirrored to port, opposite for the lower
                door.Leaves.Add(new Leaf { Node = upper, Rest = upper.localRotation, Axis = new Vector3(0f, 0f, s), MaxDeg = Slot324MaxDeg });
                door.Leaves.Add(new Leaf { Node = lower, Rest = lower.localRotation, Axis = new Vector3(0f, 0f, -s), MaxDeg = Slot324MaxDeg });
                Transform muzzle = Group("Muzzle", Vector3.zero, Quaternion.identity, frame);
                muzzle.localPosition = new Vector3(o * .5f, -height * .12f, 0f);
                muzzle.localRotation = Quaternion.LookRotation(new Vector3(o, -.18f, 0f).normalized, Vector3.up);
                door.Muzzle = muzzle;
                slot324[side] = door;
                doors.Add(door);
                Rehome(frame, "slot324", starboard);
            }
            HideStatic("slot324");
            return true;
        }

        // ---------------------------------------------------------------- NM-2 and MD-6: the canted launchers

        private bool BuildLaunchers()
        {
            Bounds b;
            if (!FittingBounds("lockers", out b)) return false;
            bool r3 = BridgeR3();
            int made = 0;
            foreach (string model in new[] { "NM-2", "MD-6" })
            {
                string group;
                Vector3 fraction;
                if (!SurfaceDisplayMount.FittingFraction(model, frigate, r3, out group, out fraction) || group != "lockers") continue;
                for (int side = 0; side < 2; side++)
                {
                    bool starboard = side == 1;
                    float s = starboard ? 1f : -1f;
                    Vector3 edge = FractionPoint(b.min, b.size, fraction, starboard);
                    float deck = LockerDeckY(b.min.y, b.max.y, frigate, fraction.z);
                    // the pod stands inboard of the locker's outer edge, on its deck
                    Vector3 c = ToShip(new Vector3(edge.x - s * .62f, deck, edge.z));
                    Door door = model == "NM-2" ? MortarBank(c, starboard) : CanisterDispenser(c, starboard);
                    if (door == null) continue;
                    if (model == "NM-2") nm2[side] = door;
                    else md6[side] = door;
                    doors.Add(door);
                    made++;
                }
            }
            if (made == 0) return false;
            HideStatic("lockers");
            return true;
        }

        /// <summary>The NM-2 bank: a low deck base, four tubes canted 35 deg up and outboard and a hinged armoured blast cover.</summary>
        private Door MortarBank(Vector3 deck, bool starboard)
        {
            float s = starboard ? 1f : -1f;
            Transform pod = Group(starboard ? "UT_NM2_Starboard" : "UT_NM2_Port", deck, Quaternion.identity);
            Part(pod, "Base", Box(new Vector3(1.15f, .28f, 1.85f), 1f), darkSteel, new Vector3(0f, .14f, 0f));
            Part(pod, "Cheek", Box(new Vector3(.9f, .22f, 1.6f), 1f), paint, new Vector3(-s * .08f, .36f, 0f));
            Vector3 bore = ComputeAngledBoreLocal(starboard, Nm2ElevationDeg);
            Transform frame = Group("Bore", Vector3.zero, Quaternion.identity, pod);
            frame.localPosition = new Vector3(s * .05f, .66f, 0f);
            frame.localRotation = Quaternion.LookRotation(bore, Vector3.up);
            Part(frame, "Casing", Box(new Vector3(.74f, .74f, .9f), 1f), paint, new Vector3(0f, 0f, .12f));
            Part(frame, "Band", Box(new Vector3(.78f, .78f, .07f), 2f), hazard, new Vector3(0f, 0f, .42f));
            for (int i = 0; i < 4; i++)
            {
                Vector3 at = new Vector3((i & 1) == 0 ? -.17f : .17f, (i & 2) == 0 ? -.17f : .17f, -.3f);
                Part(frame, "Tube" + i, Cylinder(.13f, .93f, 8, 1f), darkSteel, at, Quaternion.identity);
                Part(frame, "Bore" + i, Cylinder(.1f, .94f, 8, 1f), bay, at, Quaternion.identity);
            }
            // the cover hangs from the muzzle's top edge; -X rotation swings its lower edge out along the bore
            Transform hinge = Group("CoverHinge", Vector3.zero, Quaternion.identity, frame);
            hinge.localPosition = new Vector3(0f, .4f, .66f);
            Part(hinge, "Cover", Box(new Vector3(.8f, .8f, .06f), 1f), steel, new Vector3(0f, -.4f, .03f));
            Part(hinge, "CoverRib", Box(new Vector3(.5f, .07f, .05f), 1f), darkSteel, new Vector3(0f, -.4f, .08f));
            var door = new Door { Open = LauncherOpenSeconds, Hold = LauncherHoldSeconds, Close = LauncherCloseSeconds, Model = "NM-2", PuffScale = .8f };
            door.Leaves.Add(new Leaf { Node = hinge, Rest = hinge.localRotation, Axis = Vector3.left, MaxDeg = Nm2CoverDeg });
            Transform muzzle = Group("Muzzle", Vector3.zero, Quaternion.identity, frame);
            muzzle.localPosition = new Vector3(0f, 0f, .85f);
            door.Muzzle = muzzle;
            Rehome(pod, "lockers", starboard);
            return door;
        }

        /// <summary>The MD-6 dispenser: two heavy sloped canisters canted 28 deg up and outboard, each with split muzzle doors.</summary>
        private Door CanisterDispenser(Vector3 deck, bool starboard)
        {
            float s = starboard ? 1f : -1f;
            Transform pod = Group(starboard ? "UT_MD6_Starboard" : "UT_MD6_Port", deck, Quaternion.identity);
            Part(pod, "Base", Box(new Vector3(1.15f, .3f, 2.9f), 1f), darkSteel, new Vector3(0f, .15f, 0f));
            Part(pod, "Saddle", Box(new Vector3(1f, .35f, 2.5f), 1f), paint, new Vector3(-s * .06f, .45f, 0f));
            Vector3 bore = ComputeAngledBoreLocal(starboard, Md6ElevationDeg);
            Transform frame = Group("Bore", Vector3.zero, Quaternion.identity, pod);
            frame.localPosition = new Vector3(0f, .88f, 0f);
            frame.localRotation = Quaternion.LookRotation(bore, Vector3.up);
            var door = new Door { Open = LauncherOpenSeconds, Hold = LauncherHoldSeconds, Close = LauncherCloseSeconds, Model = "MD-6", PuffScale = 1f };
            // Pass 3A-1 fit check: the canisters stay 1.5 m. The bore pivots .88 m above the deck, .62 m inboard of the
            // locker's outer edge, canted 28 deg; a 1.5 m canister (-.75..+.75 m along the bore) puts the muzzle .04 m past
            // the locker edge and rests its butt (bottom ~.29 m) on the 0.3 m base. A ~2.42 m canister does not fit: centred,
            // the muzzle hangs .45 m outboard of the locker edge (over the side on UT_Fathom, off the hangar-roof edge on
            // UT_DynamoS) and the butt cuts down through the base and saddle (~.07 m); grown inboard only, keeping the muzzle
            // and launch pose, the butt drops ~.15 m below the deck. Neither is clean, so the dimensions are kept.
            for (int k = 0; k < 2; k++)
            {
                float x = k == 0 ? -.34f : .34f;
                Part(frame, "Canister" + k, Cylinder(.27f, 1.5f, 8, 1f), steel, new Vector3(x, 0f, -.75f), Quaternion.identity);
                Part(frame, "Band" + k, Cylinder(.29f, .09f, 8, 2f), hazard, new Vector3(x, 0f, .5f), Quaternion.identity);
                Part(frame, "Mouth" + k, Cylinder(.22f, .02f, 8, 1f), bay, new Vector3(x, 0f, .74f), Quaternion.identity);
                // split doors: hinged on the canister's two sides, each swinging out along the bore
                Transform left = Group("DoorL" + k, Vector3.zero, Quaternion.identity, frame);
                left.localPosition = new Vector3(x - .28f, 0f, .77f);
                Part(left, "Leaf", Box(new Vector3(.28f, .54f, .05f), 1f), darkSteel, new Vector3(.14f, 0f, .025f));
                Transform right = Group("DoorR" + k, Vector3.zero, Quaternion.identity, frame);
                right.localPosition = new Vector3(x + .28f, 0f, .77f);
                Part(right, "Leaf", Box(new Vector3(.28f, .54f, .05f), 1f), darkSteel, new Vector3(-.14f, 0f, .025f));
                door.Leaves.Add(new Leaf { Node = left, Rest = left.localRotation, Axis = Vector3.down, MaxDeg = Md6DoorDeg });
                door.Leaves.Add(new Leaf { Node = right, Rest = right.localRotation, Axis = Vector3.up, MaxDeg = Md6DoorDeg });
            }
            Transform muzzle = Group("Muzzle", Vector3.zero, Quaternion.identity, frame);
            muzzle.localPosition = new Vector3(0f, 0f, 1f);
            door.Muzzle = muzzle;
            Rehome(pod, "lockers", starboard);
            return door;
        }

        // ---------------------------------------------------------------- building blocks

        private Transform Group(string label, Vector3 shipLocal, Quaternion rotation, Transform parent = null)
        {
            var go = new GameObject(label);
            go.layer = layer;
            Transform t = go.transform;
            t.SetParent(parent ? parent : root, false);
            t.localPosition = shipLocal;
            t.localRotation = rotation;
            return t;
        }

        private void Part(Transform parent, string label, Mesh mesh, Material material, Vector3 at)
        {
            Part(parent, label, mesh, material, at, Quaternion.identity);
        }

        private void Part(Transform parent, string label, Mesh mesh, Material material, Vector3 at, Quaternion rotation)
        {
            if (!mesh || !material) return;
            var go = new GameObject(label);
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localRotation = rotation;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
        }

        private Mesh Box(Vector3 size, float uvPerMetre)
        {
            Mesh mesh = FittingMesh.Box(size, uvPerMetre);
            owned.Add(mesh);
            return mesh;
        }

        private Mesh Cylinder(float radius, float length, int sides, float uvPerMetre)
        {
            Mesh mesh = FittingMesh.Prism(radius, length, sides, uvPerMetre);
            owned.Add(mesh);
            return mesh;
        }

        internal static Color32 Palette(bool bdf, int slot)
        {
            int hex = slot == 0 ? (bdf ? 0x868D94 : 0x7A8086) :
                slot == 1 ? (bdf ? 0x7A828A : 0x6E747B) :
                slot == 2 ? (bdf ? 0x3B4148 : 0x363A3F) : 0x9A2B26;
            return new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);
        }

        private void Paints()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) shader = Shader.Find("Standard");
            if (!shader) shader = Shader.Find("Sprites/Default");
            if (!shader) return;
            // the signed hull's stealth grey, its darker fittings, the bay's shadow and the hazard stripes
            steel = Paint(shader, "UT_Fit_Steel", Palette(frigate, 0), .45f, .42f, null);
            darkSteel = Paint(shader, "UT_Fit_DarkSteel", Palette(frigate, 2), .5f, .35f, null);
            bay = Paint(shader, "UT_Fit_Bay", new Color(.035f, .04f, .045f), 0f, .1f, null);
            hazard = Paint(shader, "UT_Fit_Hazard", Color.white, .1f, .3f, HazardTexture());
            paint = Paint(shader, "UT_Fit_Body", Palette(frigate, 1), .32f, .38f, null);
            accent = frigate ? hazard : Paint(shader, "UT_Fit_Accent", Palette(false, 3), .2f, .32f, null);
            HangarPaints(shader);
        }

        private Material Paint(Shader shader, string label, Color colour, float metallic, float smoothness, Texture2D texture)
        {
            var m = new Material(shader) { name = label, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", colour);
            if (m.HasProperty("_Color")) m.SetColor("_Color", colour);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            if (texture)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", texture);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", texture);
            }
            owned.Add(m);
            return m;
        }

        private static Texture2D hazardTexture;

        /// <summary>Diagonal yellow and black stripes, repeating every half metre on the frames' metre-scaled UVs.</summary>
        private static Texture2D HazardTexture()
        {
            if (hazardTexture) return hazardTexture;
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "UT_Fit_HazardStripes", hideFlags = HideFlags.HideAndDontSave };
            var yellow = new Color(.98f, .76f, .06f);
            var black = new Color(.05f, .05f, .05f);
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = ((x + y) / (size / 2)) % 2 == 0 ? yellow : black;
            tex.SetPixels(pixels);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.Apply(true);
            hazardTexture = tex;
            return tex;
        }

        private void TearDown()
        {
            for (int i = 0; i < hiddenStatic.Count; i++)
                if (hiddenStatic[i]) hiddenStatic[i].forceRenderingOff = false;
            hiddenStatic.Clear();
            ReleaseHomed();
            radarSpinPivot = null;
            RadarSpinAngleDeg = 0f;
            if (root) Destroy(root.gameObject);
            root = null;
            for (int i = 0; i < owned.Count; i++)
                if (owned[i]) Destroy(owned[i]);
            owned.Clear();
            doors.Clear();
            towDoor = null;
            vls = null;
            for (int i = 0; i < 2; i++) { slot324[i] = null; nm2[i] = null; md6[i] = null; atr10[i] = null; }
            for (int i = 0; i < hangarLights.Length; i++) hangarLights[i] = null;
            hangarBay = null;
            atr10TrainedAt = float.NegativeInfinity;
            built = false;
        }

        private void OnDestroy()
        {
            TearDown();
        }
    }

    /// <summary>Flat-shaded low-poly boxes and prisms for the fittings, with UVs in metres (so stripes keep their width).</summary>
    internal static class FittingMesh
    {
        private sealed class Builder
        {
            internal readonly List<Vector3> Vertices = new List<Vector3>();
            internal readonly List<Vector3> Normals = new List<Vector3>();
            internal readonly List<Vector2> Uvs = new List<Vector2>();
            internal readonly List<int> Triangles = new List<int>();

            /// <summary>A flat polygon facing <paramref name="normal"/>; its winding is set so Unity draws that side.</summary>
            internal void Face(Vector3[] points, Vector3 normal, Vector3 uAxis, Vector3 vAxis, float uvPerMetre)
            {
                int start = Vertices.Count;
                for (int i = 0; i < points.Length; i++)
                {
                    Vertices.Add(points[i]);
                    Normals.Add(normal);
                    Uvs.Add(new Vector2(Vector3.Dot(points[i], uAxis) * uvPerMetre, Vector3.Dot(points[i], vAxis) * uvPerMetre));
                }
                bool flip = Vector3.Dot(Vector3.Cross(points[1] - points[0], points[2] - points[0]), normal) < 0f;
                for (int i = 1; i + 1 < points.Length; i++)
                {
                    Triangles.Add(start);
                    Triangles.Add(start + (flip ? i + 1 : i));
                    Triangles.Add(start + (flip ? i : i + 1));
                }
            }

            internal Mesh Build(string label)
            {
                var mesh = new Mesh { name = label, hideFlags = HideFlags.HideAndDontSave };
                mesh.SetVertices(Vertices);
                mesh.SetNormals(Normals);
                mesh.SetUVs(0, Uvs);
                mesh.SetTriangles(Triangles, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        /// <summary>A box of <paramref name="size"/> centred on its origin.</summary>
        internal static Mesh Box(Vector3 size, float uvPerMetre)
        {
            var b = new Builder();
            Vector3 h = size * .5f;
            Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
            for (int a = 0; a < 3; a++)
            {
                Vector3 n = axes[a], u = axes[(a + 1) % 3], v = axes[(a + 2) % 3];
                float hn = Vector3.Dot(h, n), hu = Vector3.Dot(h, u), hv = Vector3.Dot(h, v);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 c = n * (hn * s);
                    b.Face(new[] { c - u * hu - v * hv, c - u * hu + v * hv, c + u * hu + v * hv, c + u * hu - v * hv }, n * s, u, v, uvPerMetre);
                }
            }
            return b.Build("UT_Fit_Box");
        }

        /// <summary>A capped prism of <paramref name="sides"/> faces along +Z, from z = 0 to <paramref name="length"/>.</summary>
        internal static Mesh Prism(float radius, float length, int sides, float uvPerMetre)
        {
            var b = new Builder();
            int n = Math.Max(3, sides);
            var ring = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float a = (i + .5f) * 2f * Mathf.PI / n;
                ring[i] = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f);
            }
            Vector3 top = new Vector3(0f, 0f, length);
            for (int i = 0; i < n; i++)
            {
                Vector3 p = ring[i], q = ring[(i + 1) % n];
                Vector3 mid = (p + q) * .5f;
                Vector3 normal = new Vector3(mid.x, mid.y, 0f).normalized;
                Vector3 along = (q - p).normalized;
                b.Face(new[] { p, q, q + top, p + top }, normal, along, Vector3.forward, uvPerMetre);
            }
            var back = new Vector3[n];
            var front = new Vector3[n];
            for (int i = 0; i < n; i++) { back[i] = ring[i]; front[i] = ring[i] + top; }
            b.Face(back, Vector3.back, Vector3.right, Vector3.up, uvPerMetre);
            b.Face(front, Vector3.forward, Vector3.right, Vector3.up, uvPerMetre);
            return b.Build("UT_Fit_Prism");
        }
    }
}
