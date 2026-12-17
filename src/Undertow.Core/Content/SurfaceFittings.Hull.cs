using System;
using System.Collections.Generic;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// Core 0.0.30 additions to the signed hull's fittings: every fitting group rides the live ShipPart it stands on (a
    /// damaged, broken or sinking ship keeps its pods, shutters and turrets on their sections instead of falling back to
    /// the sections' old static boxes), the enclosed double-sided hangar bay interior, and Dynamo-S's two articulated
    /// 12-tube ATR-10 rocket turrets that slew and elevate onto their target and fire from the live tube muzzles.
    /// </summary>
    public sealed partial class SurfaceFittings
    {
        // ---------------------------------------------------------------- the native sections (art space, checked offline)

        internal struct SectionBox
        {
            internal readonly string Name;
            internal readonly Vector3 Min, Max;
            internal SectionBox(string name, float x0, float y0, float z0, float x1, float y1, float z1)
            {
                Name = name;
                Min = new Vector3(x0, y0, z0);
                Max = new Vector3(x1, y1, z1);
            }
        }

        /// <summary>The intact-art bounds of each native ShipPart's exterior (art/surface/damage_sections.json, +X starboard).</summary>
        internal static readonly SectionBox[] FathomSections = {
            new SectionBox("frigate1_hull_F", -7.50f, -6.56f, 7.15f, 7.49f, 15.32f, 33.40f),
            new SectionBox("frigate1_hull_R", -7.28f, -6.56f, -44.26f, 7.30f, 7.83f, -17.49f),
            new SectionBox("frigate1_hull_port", -9.03f, -4.84f, -20.04f, -2.48f, 18.69f, 10.21f),
            new SectionBox("frigate1_hull_starboard", 3.07f, -4.83f, -18.99f, 9.03f, 18.69f, 9.97f),
            new SectionBox("frigate1_bridge", -8.05f, 12.01f, 16.24f, 8.05f, 20.87f, 29.41f),
            new SectionBox("frigate1_hull_FF", -8.80f, -6.48f, 30.03f, 8.68f, 11.41f, 49.29f),
            new SectionBox("frigate1_hull_FL", -9.03f, -4.83f, 4.68f, -3.44f, 14.62f, 32.59f),
            new SectionBox("frigate1_hull_FR", 3.44f, -4.83f, 5.46f, 9.03f, 14.37f, 33.59f),
            new SectionBox("frigate1_radar", -6.83f, 12.85f, 1.48f, 6.83f, 29.55f, 19.84f),
            new SectionBox("frigate1_hangar", -5.46f, 7.58f, -41.26f, 5.46f, 19.67f, -16.74f),
            new SectionBox("frigate1_hull_RL", -9.01f, -4.84f, -44.61f, -3.59f, 19.67f, -16.77f),
            new SectionBox("frigate1_hull_RR", 4.69f, -4.84f, -44.31f, 9.01f, 19.67f, -14.66f),
            new SectionBox("frigate1_stern", -9.03f, -7.14f, -69.99f, 9.03f, 8.77f, -40.07f),
            new SectionBox("frigate1_bow", -6.22f, -6.40f, 46.69f, 6.30f, 9.31f, 70.00f),
            new SectionBox("frigate1_antenna", -4.19f, 23.87f, 7.63f, 2.18f, 36.98f, 14.44f)
        };

        internal static readonly SectionBox[] DynamoSections = {
            new SectionBox("Hull_Bridge", -6.63f, 19.51f, -1.44f, 6.63f, 25.31f, 10.59f),
            new SectionBox("Hull_CF", -3.59f, -10.19f, 11.48f, 3.59f, 16.45f, 27.97f),
            new SectionBox("Hull_CR", -10.30f, -10.22f, -26.49f, 10.30f, 11.33f, -10.82f),
            new SectionBox("Hull_ExhaustStack", -6.51f, 18.99f, -12.46f, 6.51f, 32.54f, 0.95f),
            new SectionBox("Hull_L", -10.30f, -4.68f, -12.66f, -3.43f, 20.98f, 14.89f),
            new SectionBox("Hull_R", 3.99f, -4.68f, -12.79f, 10.30f, 20.94f, 13.34f),
            new SectionBox("Hull_Radar", -5.37f, 23.81f, -1.47f, 5.60f, 32.71f, 7.83f),
            new SectionBox("Hull_CFF", -7.38f, -8.87f, 26.29f, 7.29f, 14.90f, 49.16f),
            new SectionBox("Hull_FL", -10.13f, -9.32f, 11.11f, -1.94f, 14.06f, 33.89f),
            new SectionBox("Hull_FR", 1.94f, -9.32f, 11.36f, 10.13f, 14.06f, 33.89f),
            new SectionBox("Hull_CruiseMissileBattery3", -9.29f, 7.94f, -25.64f, 9.42f, 20.38f, -11.11f),
            new SectionBox("Hull_hangarFloor", -5.82f, -9.28f, -61.15f, 5.82f, 19.14f, -24.38f),
            new SectionBox("Hull_CFFF", -3.94f, -10.86f, 45.96f, 3.92f, 14.06f, 65.50f),
            new SectionBox("Hull_hangarRoof", -5.08f, 16.69f, -43.65f, 5.31f, 20.58f, -24.38f),
            new SectionBox("Hull_RearL", -10.30f, -10.42f, -73.00f, 3.70f, 9.49f, -44.43f),
            new SectionBox("Hull_RearR", -1.67f, -10.42f, -73.00f, 10.30f, 9.49f, -44.46f),
            new SectionBox("Hull_hangarL", -10.30f, -4.96f, -45.40f, -3.39f, 20.88f, -24.38f),
            new SectionBox("Hull_hangarR", 3.39f, -4.96f, -45.40f, 10.30f, 20.88f, -24.52f)
        };

        /// <summary>A point counts as on a section this close outside its measured box, m (art).</summary>
        internal const float SectionMargin = .6f;
        /// <summary>A preferred section this near still takes a fitting just off its box (a transom hatch on the stern), m.</summary>
        internal const float SectionReach = 3f;

        private static float OutsideDistance(SectionBox box, Vector3 p)
        {
            float dx = Math.Max(0f, Math.Max(box.Min.x - p.x, p.x - box.Max.x));
            float dy = Math.Max(0f, Math.Max(box.Min.y - p.y, p.y - box.Max.y));
            float dz = Math.Max(0f, Math.Max(box.Min.z - p.z, p.z - box.Max.z));
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// The native ShipPart a fitting at <paramref name="art"/> (signed-hull art space) rides (pure): the first preferred
        /// section whose box holds it, else the nearest preferred one within <see cref="SectionReach"/>, else the smallest
        /// section of the class that holds it; null for the ship's root.
        /// </summary>
        internal static string ChooseFittingSection(bool frigate, Vector3 art, string[] preferred)
        {
            SectionBox[] table = frigate ? FathomSections : DynamoSections;
            if (preferred != null)
            {
                foreach (string name in preferred)
                    for (int i = 0; i < table.Length; i++)
                        if (table[i].Name == name && OutsideDistance(table[i], art) <= SectionMargin) return name;
                string nearest = null;
                float best = SectionReach;
                foreach (string name in preferred)
                    for (int i = 0; i < table.Length; i++)
                    {
                        if (table[i].Name != name) continue;
                        float d = OutsideDistance(table[i], art);
                        if (d <= best) { best = d; nearest = name; }
                    }
                if (nearest != null) return nearest;
            }
            string smallest = null;
            float volume = float.PositiveInfinity;
            for (int i = 0; i < table.Length; i++)
            {
                if (OutsideDistance(table[i], art) > SectionMargin) continue;
                Vector3 size = table[i].Max - table[i].Min;
                float v = size.x * size.y * size.z;
                if (v < volume) { volume = v; smallest = table[i].Name; }
            }
            return smallest;
        }

        /// <summary>The sections each fitting prefers, by class and side (pure).</summary>
        internal static string[] PreferredSections(string fitting, bool frigate, bool starboard)
        {
            switch (fitting)
            {
                case "tow_doors": return frigate ? new[] { "frigate1_stern" } : new[] { "Hull_RearR", "Hull_RearL" };
                case "slot324": return frigate ? new[] { starboard ? "frigate1_hull_RR" : "frigate1_hull_RL" } : new[] { starboard ? "Hull_R" : "Hull_L" };
                case "lockers":
                    return frigate ? new[] { starboard ? "frigate1_hull_RR" : "frigate1_hull_RL", "frigate1_hangar" }
                                   : new[] { "Hull_CruiseMissileBattery3", "Hull_hangarRoof", starboard ? "Hull_hangarR" : "Hull_hangarL" };
                case "vls_rdt22": return new[] { "frigate1_hull_FF" };
                case "vls_ashm300t": return new[] { "Hull_hangarRoof", "Hull_CruiseMissileBattery3" };
                case "atr10": return new[] { "Hull_hangarRoof" };
                case "radar": return frigate ? new[] { "frigate1_antenna" } : new[] { "Hull_Radar" };
                case "hangar": return frigate ? new[] { "frigate1_hangar" } : new[] { "Hull_hangarFloor" };
                default: return null;
            }
        }

        // ---------------------------------------------------------------- riding the live sections

        internal static float CellPitch(Vector3 span, bool frigate)
        {
            return Math.Min(Math.Abs(span.x) / (frigate ? 4f : 2.5f), Math.Abs(span.z) / (frigate ? 4f : 8f));
        }

        internal static Vector3 LidSize(float pitch)
        {
            return new Vector3(pitch - .14f, .09f, pitch - .14f);
        }

        internal static Vector3 VlsCellOffset(Vector3 span, int index, bool frigate)
        {
            int i = VlsIndex(index, VlsCapacity);
            float pitch = CellPitch(span, frigate);
            if (frigate) return new Vector3((i % 4 - 1.5f) * pitch, 0f, (1.5f - i / 4) * pitch);
            float offset = (Math.Abs(span.x) - pitch) * .5f;
            return new Vector3(i % 2 == 0 ? -offset : offset, 0f, (3.5f - i / 2) * pitch);
        }

        private bool BuildVlsHatches()
        {
            string group = frigate ? "vls_rdt22" : "vls_ashm300t";
            Bounds b;
            if (!FittingBounds(group, out b)) return false;
            Vector3 span = Vector3.Scale(b.size, hull.localScale);
            float w = CellPitch(span, frigate), d = w;
            if (w < .5f || d < .5f) return false;
            float depth = Mathf.Clamp(Math.Abs(span.y), .3f, 1.5f);
            Transform frame = Group("UT_" + group, ToShip(new Vector3(b.center.x, b.max.y, b.center.z)),
                Quaternion.Inverse(transform.rotation) * hull.rotation);
            // Shared geometry. The coamings form continuous dividers between recessed wells.
            Mesh side = Box(new Vector3(.07f, depth, d), 1f);
            Mesh end = Box(new Vector3(w - .14f, depth, .07f), 1f);
            Mesh floor = Box(new Vector3(w, .05f, d), 1f);
            Mesh plate = Box(LidSize(w), 1f);
            Mesh panel = Box(new Vector3(w - .36f, .035f, d - .36f), 1f);
            Mesh hingePin = Cylinder(.075f, d * .68f, 12, 1f);
            Mesh marking = Box(new Vector3(.09f, .015f, d * .44f), 2f);
            Part(frame, "Coaming", Box(new Vector3(Math.Abs(span.x)+.1f,.12f,Math.Abs(span.z)+.1f),1f),
                steel, Vector3.down * (depth+.09f));
            if (!frigate)
            {
                float gap = Math.Abs(span.x) - 2f*w;
                Part(frame, "ExhaustSpine", Box(new Vector3(gap, depth, 8f*d), 1f), darkSteel, Vector3.down * (depth*.5f));
                Mesh slat = Box(new Vector3(gap*.88f,.06f,.1f), 1f);
                for (int k=0; k<32; ++k)
                    Part(frame, "Louvre", slat, paint, new Vector3(0,.025f,(k-15.5f)*d*.25f));
            }
            var cells = new Door[VlsCapacity];
            for (int i = 0; i < cells.Length; i++)
            {
                Vector3 p = VlsCellOffset(span, i, frigate);
                Transform cell = Group("Cell_" + i, p, Quaternion.identity, frame);
                Part(cell, "Well", floor, bay, Vector3.down * depth);
                for (int s = -1; s <= 1; s += 2)
                {
                    Part(cell, "Side", side, darkSteel, new Vector3(s * (w * .5f - .035f), -depth * .5f, 0f));
                    Part(cell, "End", end, darkSteel, new Vector3(0f, -depth * .5f, s * (d * .5f - .035f)));
                }
                float outboard = p.x < 0f ? -1f : 1f;
                float x = outboard * (w * .5f - .07f);
                Transform hinge = Group("Hinge", new Vector3(x, .06f, 0f), Quaternion.identity, cell);
                Part(hinge, "Pin", hingePin, darkSteel, Vector3.back * (d * .34f));
                Part(hinge, "BlastDoor", plate, steel, new Vector3(-x, 0f, 0f));
                Part(hinge, "Armour", panel, paint, new Vector3(-x, .062f, 0f));
                Part(hinge, "Latch", marking, accent, new Vector3(-1.8f * x, .084f, 0f));
                Door door = new Door { Model = frigate ? "RDT-22" : "AShM-300T", Open = VlsOpenSeconds,
                    Hold = VlsHoldSeconds, Close = VlsCloseSeconds, PuffScale = 1.5f,
                    Muzzle = Group("Mouth", Vector3.up * .12f, Quaternion.LookRotation(Vector3.up, Vector3.forward), cell) };
                door.Leaves.Add(new Leaf { Node = hinge, Rest = hinge.localRotation, Axis = Vector3.back * outboard, MaxDeg = VlsDoorMaxDeg });
                cells[i] = door;
            }
            Rehome(frame, group, false);
            HideStatic(group);
            doors.AddRange(cells);
            vls = cells;
            return true;
        }

        private readonly List<Transform> homed = new List<Transform>();
        /// <summary>Fitting groups carried by a live ShipPart (the rest stay on the ship's root).</summary>
        public int HomedGroups { get { return homed.Count; } }

        private ShipPart LivePart(string partName)
        {
            if (partName == null || !escort || escort.HullParts == null) return null;
            foreach (var part in escort.HullParts)
                if (part && part.name == partName && part.transform != transform) return part;
            return null;
        }

        /// <summary>
        /// Moves a group built in ship space onto the live ShipPart it stands on, posed from the template's rest pose (so a
        /// part that has already moved away on a late join still gets it in the right place). Stays on the root otherwise.
        /// </summary>
        private void Rehome(Transform group, string fitting, bool starboard)
        {
            if (!group) return;
            try
            {
                Vector3 art = hull.InverseTransformPoint(transform.TransformPoint(group.localPosition));
                string partName = ChooseFittingSection(frigate, art, PreferredSections(fitting, frigate, starboard));
                ShipPart live = LivePart(partName);
                if (!live || !ship || !ship.definition || !ship.definition.unitPrefab) return;
                Transform template = ship.definition.unitPrefab.transform;
                ShipPart rest = null;
                foreach (var p in template.GetComponentsInChildren<ShipPart>(true))
                    if (p.name == partName && p.transform != template) { rest = p; break; }
                if (!rest) return;
                Vector3 shipLocal = group.localPosition;
                Quaternion shipRotation = group.localRotation;
                group.SetParent(live.transform, false);
                group.localPosition = rest.transform.InverseTransformPoint(template.TransformPoint(shipLocal));
                group.localRotation = Quaternion.Inverse(rest.transform.rotation) * template.rotation * shipRotation;
                Vector3 from = template.lossyScale, to = rest.transform.lossyScale;
                group.localScale = new Vector3(from.x / to.x, from.y / to.y, from.z / to.z);
                homed.Add(group);
            }
            catch (Exception ex) { Warn("rehoming " + group.name, ex); }
        }

        public SurfaceHangarDoor HangarDoor { get; private set; }

        private void ReleaseHomed()
        {
            HangarDoor = null;
            for (int i = 0; i < homed.Count; i++)
                if (homed[i]) Destroy(homed[i].gameObject);
            homed.Clear();
        }

        private Transform HullAnchor(string anchor)
        {
            foreach (var node in hull.GetComponentsInChildren<Transform>(true))
                if (node.name == anchor) return node;
            return null;
        }

        private bool BuildRadarSpin()
        {
            if (!frigate || !steel || !darkSteel) return false;
            Transform anchor = HullAnchor("Anchor_RadarSpin");
            // The legacy mast ends at model y=25.35. Convert the base only, so the
            // nonuniform hull registration scale cannot distort the turning array.
            Vector3 at = anchor ? anchor.position : hull.TransformPoint(new Vector3(0f, 25.35f, 12.6f));
            Transform hub = Group("UT_RadarSpinHub", transform.InverseTransformPoint(at), Quaternion.identity);
            Quaternion up = Quaternion.Euler(-90f, 0f, 0f);
            Part(hub, "Foot", Cylinder(.46f, .12f, 16, 1f), darkSteel, Vector3.zero, up);
            Part(hub, "Neck", Cylinder(.23f, .54f, 16, 1f), steel, Vector3.up * .12f, up);
            Part(hub, "Collar", Cylinder(.32f, .12f, 16, 1f), darkSteel, Vector3.up * .66f, up);
            var face = Paint(steel.shader, "UT_RadarFace", new Color(.72f, .76f, .78f), .22f, .35f, null);
            radarSpinPivot = Group("UT_RadarSpinBar", Vector3.up * 1.155f, Quaternion.identity, hub);
            Part(radarSpinPivot, "Array", Box(new Vector3(5.4f, .75f, .56f), 1f), face, Vector3.zero);
            Part(radarSpinPivot, "Back", Box(new Vector3(4.96f, .56f, .16f), 1f), darkSteel, Vector3.back * .36f);
            Part(radarSpinPivot, "Housing", Box(new Vector3(1.18f, .65f, .22f), 1f), steel, Vector3.back * .55f);
            Rehome(hub, "radar", false);
            return true;
        }

        // ---------------------------------------------------------------- the hangar bay interior

        private readonly Light[] hangarLights = new Light[HangarLightCount];
        private Transform hangarBay;
        private Vector3 hangarInner;
        private Material deckPaint, stripePaint, wallPaint, ceilingPaint, ribPaint, lampPaint;
        /// <summary>Core 0.0.32: two warm-white overhead floodlights, fore and aft in the bay.</summary>
        internal const int HangarLightCount = 2;
        /// <summary>Each floodlight's reach, m (0.0.30-0.0.31: one 18 m lamp).</summary>
        internal const float HangarLightRange = 28f;
        internal const float HangarLightIntensity = 2.6f;
        /// <summary>The floodlights are on while the camera is within this distance of the bay (on the flight deck looking in), m.</summary>
        internal const float HangarLightReach = 36f;
        public bool HasHangarBay { get { return hangarBay; } }
        /// <summary>How many of the bay's floodlights are on now (in-game checks).</summary>
        public int HangarLightsOn
        {
            get
            {
                int on = 0;
                for (int i = 0; i < hangarLights.Length; i++) if (hangarLights[i] && hangarLights[i].enabled) on++;
                return on;
            }
        }

        /// <summary>
        /// A closed naval hangar bay inside the native hangar, from the door sill forward (Core 0.0.32: the spacious 10.2 x 6.0
        /// x 17.0 m Fathom / 13.2 x 6.8 x 18.0 m Dynamo-S bay, just outside the box carved from the hull): dark non-skid deck
        /// with yellow striping, light-mid battleship grey ribbed walls, a white-grey ribbed overhead with lamp strips, the
        /// forward bulkhead, and two warm-white floodlights. Every panel is a closed box, so it reads from both sides.
        /// </summary>
        private bool BuildHangarBay()
        {
            Transform door = HullAnchor("Anchor_HangarDoor"), landing = HullAnchor("Anchor_DeckLanding");
            if (!door || !landing) return false;
            Vector3 doorShip = transform.InverseTransformPoint(door.position), landingShip = transform.InverseTransformPoint(landing.position);
            Vector3 min, max;
            SurfaceHullSkin.ComputeHangarBay(doorShip, landingShip, frigate, out min, out max);
            float half = max.x + .06f, height = max.y - doorShip.y + .06f, depth = max.z - min.z;
            if (!(half > 1f && height > 1f && depth > 1f)) return false;
            bool aftOpen = doorShip.z >= landingShip.z;
            Quaternion facing = aftOpen ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
            Transform room = Group("UT_HangarBay", new Vector3(0f, doorShip.y, doorShip.z), facing);
            const float t = .06f;
            float clearHalf = max.x, clearHeight = max.y - doorShip.y;
            float wallFace = clearHalf + .14f, ceiling = clearHeight + .18f;
            // the deck: dark non-skid with a centre line, edge lines and a safety line at the door
            Part(room, "Deck", Box(new Vector3(2f * half, .04f, depth), .5f), deckPaint, new Vector3(0f, .01f, depth * .5f));
            Part(room, "StripeCentre", Box(new Vector3(.16f, .012f, depth - .5f), 1f), stripePaint, new Vector3(0f, .036f, depth * .5f));
            for (int s = -1; s <= 1; s += 2)
                Part(room, s < 0 ? "StripePort" : "StripeStarboard", Box(new Vector3(.12f, .012f, depth - .5f), 1f), stripePaint, new Vector3(s * (half - .45f), .036f, depth * .5f));
            Part(room, "StripeDoor", Box(new Vector3(2f * half - .9f, .012f, .14f), 1f), stripePaint, new Vector3(0f, .036f, .7f));
            Part(room, "StripeStop", Box(new Vector3(2f * half - .9f, .012f, .14f), 1f), stripePaint, new Vector3(0f, .036f, depth - 1.2f));
            // light-mid grey walls with their frames and two stringers
            for (int s = -1; s <= 1; s += 2)
            {
                string side = s < 0 ? "Port" : "Starboard";
                Part(room, "Wall" + side, Box(new Vector3(t, ceiling, depth), .5f), wallPaint, new Vector3(s * (wallFace + t * .5f), ceiling * .5f, depth * .5f));
                Part(room, "Stringer" + side, Box(new Vector3(.1f, .12f, depth), 1f), ribPaint, new Vector3(s * (wallFace - .05f), 2.2f, depth * .5f));
                Part(room, "StringerHigh" + side, Box(new Vector3(.1f, .12f, depth), 1f), ribPaint, new Vector3(s * (wallFace - .05f), height * .72f, depth * .5f));
                for (float z = .8f; z < depth - .3f; z += 1.6f)
                    Part(room, "Rib" + side + Mathf.RoundToInt(z * 10f), Box(new Vector3(.14f, height - .1f, .18f), 1f), ribPaint,
                        new Vector3(s * (clearHalf + .07f), (height - .1f) * .5f, z));
            }
            // the white-grey overhead and its beams, with lamp strips
            Part(room, "Overhead", Box(new Vector3(2f * (wallFace + t), t, depth), .5f), ceilingPaint, new Vector3(0f, ceiling + t * .5f, depth * .5f));
            for (float z = 1.2f; z < depth - .3f; z += 2.4f)
            {
                Part(room, "Beam" + Mathf.RoundToInt(z * 10f), Box(new Vector3(2f * wallFace, .18f, .22f), 1f), ribPaint, new Vector3(0f, ceiling - .09f, z));
                for (int s = -1; s <= 1; s += 2)
                    Part(room, "Lamp" + Mathf.RoundToInt(z * 10f) + (s < 0 ? "P" : "S"), Box(new Vector3(1.1f, .05f, .2f), 1f), lampPaint, new Vector3(s * half * .45f, ceiling - .025f, z + .25f));
            }
            // the forward bulkhead
            Part(room, "Bulkhead", Box(new Vector3(2f * (wallFace + t), ceiling + t, t), .5f), wallPaint, new Vector3(0f, (ceiling + t) * .5f, depth + .05f + t * .5f));
            Part(room, "BulkheadDoor", Box(new Vector3(1.0f, 2.1f, .05f), 1f), ribPaint, new Vector3(half * .55f, 1.06f, depth + .025f));
            Part(room, "BulkheadHazard", Box(new Vector3(2f * half - .4f, .16f, .03f), 2f), hazard, new Vector3(0f, .3f, depth + .015f));
            // two warm-white floodlights, fore and aft under the overhead
            for (int i = 0; i < HangarLightCount; i++)
            {
                var lamp = new GameObject(i == 0 ? "UT_HangarLight_Aft" : "UT_HangarLight_Fore");
                lamp.layer = layer;
                lamp.transform.SetParent(room, false);
                lamp.transform.localPosition = new Vector3(0f, height - .6f, depth * (i == 0 ? .27f : .73f));
                Light light = lamp.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, .93f, .82f);
                light.range = HangarLightRange;
                light.intensity = HangarLightIntensity;
                light.shadows = LightShadows.None;
                light.enabled = false;
                hangarLights[i] = light;
            }
            hangarInner = new Vector3(half, height, depth);
            hangarBay = room;
            HangarDoor = SurfaceHangarDoor.Attach(room, transform, half, height, frigate, wallPaint, ribPaint, hazard, layer, DoorPreviewDepth(depth));
            Rehome(room, "hangar", false);
            return true;
        }

        internal static float DoorPreviewDepth(float clearDepth) { return clearDepth; }

        /// <summary>Whether a point (bay space) is inside the bay with a 0.5 m margin (pure).</summary>
        internal static bool InsideHangarBay(Vector3 local, Vector3 inner)
        {
            const float m = .5f;
            return local.x >= -inner.x - m && local.x <= inner.x + m && local.y >= -m && local.y <= inner.y + m && local.z >= -m && local.z <= inner.z + m;
        }

        /// <summary>The distance from a point (bay space) to the bay box (x +-inner.x, y 0..inner.y, z 0..inner.z) (pure), m.</summary>
        internal static float DistanceToHangarBay(Vector3 local, Vector3 inner)
        {
            float dx = Math.Max(0f, Math.Abs(local.x) - Math.Abs(inner.x));
            float dy = Math.Max(0f, Math.Max(-local.y, local.y - inner.y));
            float dz = Math.Max(0f, Math.Max(-local.z, local.z - inner.z));
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// Core 0.0.32 (pure): the bay's floodlights are on while the camera is inside the bay, or within
        /// <see cref="HangarLightReach"/> of it (the aircraft preview camera stands out on the flight deck looking in), or
        /// whenever the aircraft selection menu is open. 0.0.30-0.0.31 lit it only with the camera inside, so the preview
        /// looked into a pitch-black bay.
        /// </summary>
        internal static bool ShouldLightHangarBay(Vector3 camLocal, Vector3 inner, bool selectionMenuOpen)
        {
            if (selectionMenuOpen) return true;
            if (float.IsNaN(camLocal.x) || float.IsNaN(camLocal.y) || float.IsNaN(camLocal.z)) return false;
            return InsideHangarBay(camLocal, inner) || DistanceToHangarBay(camLocal, inner) <= HangarLightReach;
        }

        private static float selectionCheckedAt = float.NegativeInfinity;
        private static bool selectionOpen;
        private static AircraftSelectionMenu selectionMenu;

        /// <summary>Whether the stock aircraft selection menu is up (looked up at most twice a second for every ship).</summary>
        private static bool AircraftSelectionOpen()
        {
            float now = Time.unscaledTime;
            if (now - selectionCheckedAt < .5f) return selectionOpen;
            selectionCheckedAt = now;
            if (!selectionMenu) selectionMenu = UnityEngine.Object.FindFirstObjectByType<AircraftSelectionMenu>();
            selectionOpen = selectionMenu && selectionMenu.isActiveAndEnabled;
            return selectionOpen;
        }

        private void UpdateHangarLight()
        {
            if (!hangarBay || (!hangarLights[0] && !hangarLights[1])) return;
            Camera cam = Camera.main;
            Vector3 camLocal = cam ? hangarBay.InverseTransformPoint(cam.transform.position) : new Vector3(float.NaN, float.NaN, float.NaN);
            bool on = ShouldLightHangarBay(camLocal, hangarInner, AircraftSelectionOpen());
            for (int i = 0; i < hangarLights.Length; i++)
                if (hangarLights[i] && hangarLights[i].enabled != on) hangarLights[i].enabled = on;
        }

        // ---------------------------------------------------------------- ATR-10: the articulated turrets (Dynamo-S)

        internal const float Atr10YawLimitDeg = 155f, Atr10MinElevationDeg = 10f, Atr10MaxElevationDeg = 62f;
        internal const float Atr10YawRateDegPerSec = 75f, Atr10PitchRateDegPerSec = 45f;
        /// <summary>After this long without a target the launchers train back to their stowed pose, s.</summary>
        internal const float Atr10StowAfterSeconds = 8f;
        internal const int Atr10TubesPerTurret = 12;
        /// <summary>The launcher's centre within the merged fit_atr10 bounds (the measured x +-4.915 of +-6.64, z -40.0).</summary>
        internal static readonly Vector3 Atr10PedestalFraction = new Vector3(.8701f, 0f, .5f);

        /// <summary>
        /// The launch elevation for a range (pure): the tangent at launch of the ATR-10's own arc
        /// (CountermeasureLogic.ComputeAtr10ArcPoint; launch and entry at one height its control stands
        /// twice the apex over the midpoint, tan = 4 apex / range), clamped to the launcher's 10..62 deg.
        /// </summary>
        internal static float ComputeAtr10ElevationDeg(float rangeM)
        {
            if (float.IsNaN(rangeM) || rangeM <= 1f) return Atr10MaxElevationDeg;
            float apex = CountermeasureLogic.ComputeAtr10ApexMetres(rangeM);
            float deg = Mathf.Atan(4f * apex / rangeM) * Mathf.Rad2Deg;
            return Mathf.Clamp(deg, Atr10MinElevationDeg, Atr10MaxElevationDeg);
        }

        /// <summary>
        /// The training of a launcher onto a target (pure): yaw from the bow (+ to starboard) of the target direction on the
        /// deck plane, clamped to +-155 deg, and the elevation for the range. False when the target lies in the aft dead arc.
        /// </summary>
        internal static bool ComputeAtr10TurretAngles(Vector3 shipForward, Vector3 shipRight, Vector3 toTarget, float rangeM, out float yawDeg, out float pitchDeg)
        {
            float f = Vector3.Dot(toTarget, shipForward), r = Vector3.Dot(toTarget, shipRight);
            yawDeg = (f * f + r * r) > 1e-8f ? Mathf.Atan2(r, f) * Mathf.Rad2Deg : 0f;
            bool reachable = Math.Abs(yawDeg) <= Atr10YawLimitDeg;
            yawDeg = Mathf.Clamp(yawDeg, -Atr10YawLimitDeg, Atr10YawLimitDeg);
            pitchDeg = ComputeAtr10ElevationDeg(rangeM);
            return reachable;
        }

        /// <summary>The bore of a launcher at a yaw and elevation in ship space (pure, unit).</summary>
        internal static Vector3 ComputeAtr10BoreLocal(float yawDeg, float pitchDeg)
        {
            float y = yawDeg * Mathf.Deg2Rad, p = pitchDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(y) * Mathf.Cos(p), Mathf.Sin(p), Mathf.Cos(y) * Mathf.Cos(p));
        }

        private sealed class Atr10Turret
        {
            internal Transform Yaw, Pitch;
            internal readonly Transform[] Muzzles = new Transform[Atr10TubesPerTurret];
            internal float YawDeg, PitchDeg = Atr10MinElevationDeg, WantYaw, WantPitch = Atr10MinElevationDeg;
            internal int NextTube;
        }

        private readonly Atr10Turret[] atr10 = new Atr10Turret[2];
        private float atr10TrainedAt = float.NegativeInfinity;
        public bool HasAtr10 { get { return atr10[0] != null || atr10[1] != null; } }
        /// <summary>The tube (turret * 12 + tube) the last <see cref="TrainAtr10"/> gave the muzzle of.</summary>
        public int TrainedAtr10Tube { get; private set; }
        public int Atr10Pulses { get; private set; }
        /// <summary>How far (deg, yaw plus elevation) the launcher of the last <see cref="TrainAtr10"/> still is from its training.</summary>
        public float Atr10AimErrorDeg { get; private set; }

        private bool BuildAtr10()
        {
            if (frigate) return false;
            Bounds b;
            if (!FittingBounds("atr10", out b)) return false;
            int made = 0;
            for (int side = 0; side < 2; side++)
            {
                bool starboard = side == 1;
                Vector3 art = FractionPoint(b.min, b.size, Atr10PedestalFraction, starboard);
                art.y = b.min.y;
                Atr10Turret turret = Atr10Launcher(ToShip(art), starboard);
                if (turret == null) continue;
                atr10[side] = turret;
                made++;
            }
            if (made == 0) return false;
            HideStatic("atr10");
            return true;
        }

        /// <summary>Pedestal, yaw-rotating yoke and the elevating 12-tube armoured pod (3 rows of 4, recessed dark tube faces).</summary>
        private Atr10Turret Atr10Launcher(Vector3 deck, bool starboard)
        {
            Transform pedestal = Group(starboard ? "UT_ATR10_Starboard" : "UT_ATR10_Port", deck, Quaternion.identity);
            Quaternion up = Quaternion.Euler(-90f, 0f, 0f);
            Part(pedestal, "Base", Cylinder(.82f, .22f, 14, 1f), darkSteel, Vector3.zero, up);
            Part(pedestal, "Column", Cylinder(.55f, .38f, 14, 1f), steel, new Vector3(0f, .22f, 0f), up);
            var turret = new Atr10Turret();
            turret.Yaw = Group("Yaw", Vector3.zero, Quaternion.identity, pedestal);
            turret.Yaw.localPosition = new Vector3(0f, .6f, 0f);
            Part(turret.Yaw, "Turntable", Cylinder(.78f, .12f, 16, 1f), darkSteel, Vector3.zero, up);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(turret.Yaw, s < 0 ? "YokePort" : "YokeStarboard", Box(new Vector3(.16f, 1.05f, .7f), 1f), paint, new Vector3(s * .86f, .6f, 0f));
                Part(turret.Yaw, s < 0 ? "TrunnionPort" : "TrunnionStarboard", Cylinder(.13f, .2f, 10, 1f), darkSteel, new Vector3(s * .96f - .1f, 1.0f, 0f), Quaternion.Euler(0f, 90f, 0f));
            }
            turret.Pitch = Group("Pitch", Vector3.zero, Quaternion.identity, turret.Yaw);
            turret.Pitch.localPosition = new Vector3(0f, 1.0f, 0f);
            // the armoured pod: 1.5 m wide, 1.15 m high, 2.1 m long, the tube faces 1.2 m ahead of the trunnions
            Part(turret.Pitch, "Pod", Box(new Vector3(1.5f, 1.15f, 2.1f), 1f), paint, new Vector3(0f, 0f, .15f));
            Part(turret.Pitch, "PodRib", Box(new Vector3(1.56f, .12f, 1.6f), 1f), darkSteel, new Vector3(0f, .6f, .05f));
            Part(turret.Pitch, "Stencil", Box(new Vector3(1.52f, .1f, .08f), 2f), hazard, new Vector3(0f, .25f, 1.1f));
            Part(turret.Pitch, "Face", Box(new Vector3(1.4f, 1.0f, .04f), 1f), darkSteel, new Vector3(0f, -.05f, 1.2f));
            for (int i = 0; i < Atr10TubesPerTurret; i++)
            {
                int row = i / 4, col = i % 4;
                var at = new Vector3((col - 1.5f) * .32f, .22f - row * .3f - .05f, 1.0f);
                Part(turret.Pitch, "Tube" + i, Cylinder(.12f, .24f, 10, 1f), darkSteel, at, Quaternion.identity);
                Part(turret.Pitch, "Bore" + i, Cylinder(.09f, .245f, 10, 1f), bay, at, Quaternion.identity);
                Transform muzzle = Group("Muzzle" + i, Vector3.zero, Quaternion.identity, turret.Pitch);
                muzzle.localPosition = at + new Vector3(0f, 0f, .3f);
                turret.Muzzles[i] = muzzle;
            }
            Pose(turret);
            Rehome(pedestal, "atr10", starboard);
            return turret;
        }

        private static void Pose(Atr10Turret turret)
        {
            if (turret.Yaw) turret.Yaw.localRotation = Quaternion.Euler(0f, turret.YawDeg, 0f);
            if (turret.Pitch) turret.Pitch.localRotation = Quaternion.Euler(-turret.PitchDeg, 0f, 0f);
        }

        /// <summary>
        /// Trains both ATR-10 launchers onto <paramref name="targetWorldPos"/> (yaw toward it, elevation for its range) and
        /// gives the muzzle and bore of the next tube of the launcher on the target's side (as it stands now: the turrets
        /// keep slewing smoothly). False when there is no launcher left.
        /// </summary>
        public bool TrainAtr10(Vector3 targetWorldPos, out Vector3 muzzleWorld, out Vector3 muzzleDir)
        {
            muzzleWorld = Vector3.zero;
            muzzleDir = Vector3.up;
            if (!built || !HasAtr10) return false;
            Vector3 toTarget = targetWorldPos - transform.position;
            float range = new Vector2(toTarget.x, toTarget.z).magnitude;
            Vector3 fwd = transform.forward, right = transform.right;
            fwd.y = 0f; right.y = 0f;
            for (int side = 0; side < 2; side++)
            {
                Atr10Turret turret = atr10[side];
                if (turret == null || !turret.Yaw) continue;
                float yaw, pitch;
                ComputeAtr10TurretAngles(fwd.normalized, right.normalized, new Vector3(toTarget.x, 0f, toTarget.z), range, out yaw, out pitch);
                turret.WantYaw = yaw;
                turret.WantPitch = pitch;
            }
            atr10TrainedAt = Time.time;
            int pick = Vector3.Dot(toTarget, transform.right) >= 0f ? 1 : 0;
            if (atr10[pick] == null || !atr10[pick].Yaw) pick = 1 - pick;
            Atr10Turret use = atr10[pick];
            if (use == null || !use.Yaw) return false;
            int tube = use.NextTube % Atr10TubesPerTurret;
            Transform muzzle = use.Muzzles[tube];
            if (!muzzle) return false;
            TrainedAtr10Tube = pick * Atr10TubesPerTurret + tube;
            Atr10AimErrorDeg = Math.Abs(use.WantYaw - use.YawDeg) + Math.Abs(use.WantPitch - use.PitchDeg);
            muzzleWorld = muzzle.position;
            muzzleDir = muzzle.forward;
            return true;
        }

        /// <summary>The rocket leaves tube <paramref name="tubeIndex"/> (turret * 12 + tube): flash and smoke at its live muzzle.</summary>
        public void PulseAtr10(int tubeIndex)
        {
            int side = tubeIndex / Atr10TubesPerTurret, tube = tubeIndex % Atr10TubesPerTurret;
            if (side < 0 || side > 1 || tube < 0 || atr10[side] == null) return;
            Atr10Turret turret = atr10[side];
            turret.NextTube = (tube + 1) % Atr10TubesPerTurret;
            Transform muzzle = turret.Muzzles[tube];
            if (!muzzle) return;
            Atr10Pulses++;
            Pulses++;
            OrdnanceEffects.MuzzlePuff(muzzle.position, muzzle.forward, .7f);
            OrdnanceEffects.MuzzlePuff(muzzle.position - muzzle.forward * 1.6f, -muzzle.forward, .45f);
        }

        private void UpdateAtr10(float now, float dt)
        {
            bool stow = now - atr10TrainedAt > Atr10StowAfterSeconds;
            for (int side = 0; side < 2; side++)
            {
                Atr10Turret turret = atr10[side];
                if (turret == null || !turret.Yaw) continue;
                float wantYaw = stow ? 0f : turret.WantYaw, wantPitch = stow ? Atr10MinElevationDeg : turret.WantPitch;
                turret.YawDeg = Mathf.MoveTowards(turret.YawDeg, wantYaw, Atr10YawRateDegPerSec * dt);
                turret.PitchDeg = Mathf.MoveTowards(turret.PitchDeg, wantPitch, Atr10PitchRateDegPerSec * dt);
                Pose(turret);
            }
        }

        // ---------------------------------------------------------------- the hangar's paints

        private void HangarPaints(Shader shader)
        {
            // Core 0.0.32: a bright naval bay - mid-dark non-skid deck, light-mid battleship grey bulkheads, white-grey overhead
            deckPaint = Paint(shader, "UT_Hangar_Deck", new Color(.24f, .25f, .26f), 0f, .14f, null);
            stripePaint = Paint(shader, "UT_Hangar_Stripe", new Color(.93f, .74f, .1f), 0f, .3f, null);
            wallPaint = Paint(shader, "UT_Hangar_Bulkhead", new Color(.58f, .61f, .63f), .1f, .32f, null);
            ceilingPaint = Paint(shader, "UT_Hangar_Overhead", new Color(.82f, .84f, .84f), .05f, .3f, null);
            ribPaint = Paint(shader, "UT_Hangar_Frames", new Color(.5f, .53f, .55f), .25f, .36f, null);
            lampPaint = Paint(shader, "UT_Hangar_Lamp", new Color(1f, .95f, .86f), 0f, .6f, null);
            if (lampPaint)
            {
                lampPaint.EnableKeyword("_EMISSION");
                if (lampPaint.HasProperty("_EmissionColor")) lampPaint.SetColor("_EmissionColor", new Color(1.6f, 1.4f, 1.1f));
            }
        }
    }
}
