using System;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Visuals;
using Vertex = Undertow.Visuals.SectionGeometry.Vertex;

namespace Undertow.Content
{
    // A disjoint binary partition in signed-hull space. Each plane is clipped by
    // its ancestors. A join spanning three or more parts is tiled by both child
    // partitions, so removing one neighbour never reveals the other one's cap.
    internal sealed class SurfaceCuts
    {
        private sealed class Node
        {
            internal string Id;
            internal int Axis;
            internal float Plane;
            internal Node Low, High;
            internal readonly List<Vector3> Points = new List<Vector3>();
        }

        internal sealed class Joint
        {
            internal string Low, High;
            internal Vector3 Normal;
            internal List<Vector3> Outline;
        }

        private readonly Node root;
        internal readonly List<Joint> Joints = new List<Joint>();
        internal readonly Dictionary<string, SectionGeometry.Geometry> Shells =
            new Dictionary<string, SectionGeometry.Geometry>();
        private static Node Part(string id) { return new Node { Id = id }; }
        private static Node Split(int axis, float plane, Node low, Node high)
        {
            return new Node { Axis = axis, Plane = plane, Low = low, High = high };
        }

        internal SurfaceCuts(bool frigate)
        {
            var boxes = frigate ? SurfaceFittings.FathomSections : SurfaceFittings.DynamoSections;
            var bounds = new Dictionary<string,SurfaceFittings.SectionBox>();
            foreach (var b in boxes) bounds.Add(b.Name, b);
            Func<string, string, string, Node> sides = (left, mid, right) =>
                Split(0, bounds[left].Max.x, Part(left), Split(0, bounds[right].Min.x, Part(mid), Part(right)));
            if (frigate)
            {
                var aft = Split(1, bounds["frigate1_hangar"].Min.y,
                    sides("frigate1_hull_RL","frigate1_hull_R","frigate1_hull_RR"), Part("frigate1_hangar"));
                Func<Node> tower = () => Split(1, bounds["frigate1_antenna"].Min.y, Part("frigate1_radar"), Part("frigate1_antenna"));
                var mid = Split(1, bounds["frigate1_radar"].Min.y,
                    sides("frigate1_hull_port","Root","frigate1_hull_starboard"), tower());
                var fore = Split(1, bounds["frigate1_bridge"].Min.y,
                    sides("frigate1_hull_FL","frigate1_hull_F","frigate1_hull_FR"),
                    Split(2, bounds["frigate1_bridge"].Min.z, tower(), Part("frigate1_bridge")));
                root = Split(2, bounds["frigate1_stern"].Max.z, Part("frigate1_stern"),
                    Split(2, bounds["frigate1_hangar"].Max.z, aft,
                    Split(2, bounds["frigate1_hull_F"].Min.z, mid,
                    Split(2, bounds["frigate1_hull_FF"].Min.z, fore,
                    Split(2, bounds["frigate1_bow"].Min.z, Part("frigate1_hull_FF"), Part("frigate1_bow"))))));
            }
            else
            {
                var aft = Split(0, 0f, Part("Hull_RearL"), Part("Hull_RearR"));
                var hangar = Split(1, bounds["Hull_hangarRoof"].Min.y,
                    sides("Hull_hangarL","Hull_hangarFloor","Hull_hangarR"), Part("Hull_hangarRoof"));
                var battery = Split(1, bounds["Hull_CR"].Max.y, Part("Hull_CR"), Part("Hull_CruiseMissileBattery3"));
                var tower = Split(2, bounds["Hull_Bridge"].Min.z, Part("Hull_ExhaustStack"),
                    Split(1, bounds["Hull_Radar"].Min.y, Part("Hull_Bridge"), Part("Hull_Radar")));
                var mid = Split(1, bounds["Hull_ExhaustStack"].Min.y, sides("Hull_L","Root","Hull_R"), tower);
                root = Split(2, bounds["Hull_RearL"].Max.z, aft,
                    Split(2, bounds["Hull_CR"].Min.z, hangar,
                    Split(2, bounds["Hull_CR"].Max.z, battery,
                    Split(2, bounds["Hull_CF"].Min.z, mid,
                    Split(2, bounds["Hull_CFF"].Min.z, sides("Hull_FL","Hull_CF","Hull_FR"),
                    Split(2, bounds["Hull_CFFF"].Min.z, Part("Hull_CFF"), Part("Hull_CFFF")))))));
            }
        }

        private readonly List<Vertex> triangle = new List<Vertex>(3);
        internal void Triangle(Vertex a, Vertex b, Vertex c, int slot)
        {
            triangle.Clear();
            triangle.Add(a);
            triangle.Add(b);
            triangle.Add(c);
            Route(root, triangle, slot, null, null, Vector3.zero);
        }

        // The same clipping path handles exterior triangles and temporary seam
        // polygons. Interpolate once and share the exact intersection on both sides.
        private void Route(Node node, List<Vertex> poly, int slot, Node other, string first, Vector3 normal)
        {
            if (poly.Count < 3) return;
            if (node.Id != null)
            {
                if (slot >= 0)
                {
                    SectionGeometry.Geometry shell;
                    if (!Shells.TryGetValue(node.Id, out shell))
                        Shells.Add(node.Id, shell = new SectionGeometry.Geometry());
                    shell.Polygon(poly, slot);
                }
                else if (other != null) Route(other, poly, slot, null, node.Id, normal);
                else if (node.Id != first)
                {
                    var ring = poly.ConvertAll(v => v.P);
                    ring = Envelope(ring, normal);
                    if (ring.Count >= 3)
                        Joints.Add(new Joint { Low = first, High = node.Id, Normal = normal, Outline = ring });
                }
                return;
            }

            int axis = node.Axis;
            bool below = false, above = false;
            foreach (var v in poly)
            {
                if (v.P[axis] < node.Plane) below = true;
                if (v.P[axis] > node.Plane) above = true;
            }
            if (!below || !above)
            {
                foreach (var v in poly) if (v.P[axis] == node.Plane) node.Points.Add(v.P);
                Route(above ? node.High : node.Low, poly, slot, other, first, normal);
                return;
            }
            var low = new List<Vertex>(poly.Count + 1);
            var high = new List<Vertex>(poly.Count + 1);
            Vertex prev = poly[poly.Count - 1];
            float d = prev.P[axis] - node.Plane;
            foreach (Vertex v in poly)
            {
                float e = v.P[axis] - node.Plane;
                if (d * e < 0f)
                {
                    var a = d < 0f ? prev : v;
                    var b = d < 0f ? v : prev;
                    var cut = Vertex.Mix(a, b, (node.Plane-a.P[axis])/(b.P[axis]-a.P[axis]));
                    cut.P[axis] = node.Plane;
                    low.Add(cut);
                    high.Add(cut);
                    node.Points.Add(cut.P);
                }
                if (e == 0f) node.Points.Add(v.P);
                if (e <= 0f) low.Add(v);
                if (e >= 0f) high.Add(v);
                prev = v;
                d = e;
            }
            Route(node.Low, low, slot, other, first, normal);
            Route(node.High, high, slot, other, first, normal);
        }

        // The exports contain disconnected plating, unshared hard edges and
        // an intentionally open hangar. Bridge gaps with the outermost section
        // envelope, avoiding the self-intersections of a polar point sort.
        private static List<Vector3> Envelope(List<Vector3> points, Vector3 n)
        {
            int x = n.x != 0 ? 1 : n.y != 0 ? 2 : 0, y = (x+1)%3;
            points.Sort((a,b) => a[x] == b[x] ? a[y].CompareTo(b[y]) : a[x].CompareTo(b[x]));
            var ring = new List<Vector3>();
            for (int pass=0; pass<2; ++pass)
            {
                int start = ring.Count;
                for (int k=0; k<points.Count; ++k)
                {
                    var p = points[pass == 0 ? k : points.Count - 1 - k];
                    while (ring.Count >= start+2)
                    {
                        Vector3 a = ring[ring.Count-2], b = ring[ring.Count-1];
                        if (Vector3.Dot(Vector3.Cross(b-a,p-a),n) > .00001f) break;
                        ring.RemoveAt(ring.Count-1);
                    }
                    ring.Add(p);
                }
                if (ring.Count > start) ring.RemoveAt(ring.Count-1);
            }
            return ring;
        }

        internal void Seal() { Seal(root); }
        private void Seal(Node node)
        {
            if (node.Id != null) return;
            var normal = Vector3.zero;
            normal[node.Axis] = 1f;
            var outline = Envelope(node.Points, normal);
            // Feed the cut back through both subtrees to complete internal corners
            // (e.g. an inner keel joint bounded by two lateral parts and the deck).
            if (outline.Count >= 3)
                Route(node.Low, outline.ConvertAll(p => new Vertex { P=p }), -1, node.High, null, normal);
            Seal(node.Low);
            Seal(node.High);
        }
    }
}
