using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>A corner of the walker graph (JS frame, metres). Y is the curb height every node shares.</summary>
    public sealed class WalkNode
    {
        public readonly string Id;
        public readonly int Index;
        public readonly double X, Y, Z;
        /// <summary>The links leaving this corner, in the order the JS pushes them.</summary>
        public readonly List<WalkLink> Links = new List<WalkLink>();

        internal WalkNode(string id, int index, double x, double y, double z)
        {
            Id = id; Index = index; X = x; Y = y; Z = z;
        }

        public override string ToString() => Id;
    }

    /// <summary>
    /// One direction of a walk edge (population/index.js createWalkGraph). The forward link (as listed) and its reverse share
    /// <see cref="Id"/> ("a/b" of the sorted node ids) and <see cref="Edge"/>; <see cref="Crossing"/> is the crossing's id (the
    /// junction id or a "mid:" id) or null on a sidewalk or corner path. <see cref="Width"/> is the half-width the walker may
    /// stray from the line: (crossing ? 2.4 : width ?? 2) / 2 - 0.3.
    /// </summary>
    public sealed class WalkLink
    {
        public readonly string Id;
        public readonly WalkNode From, To;
        public readonly double Length;
        public readonly string Crossing;
        public readonly double Width;
        /// <summary>Index of the edge in <see cref="WalkGraph.Edges"/> (both directions).</summary>
        public readonly int Edge;
        public readonly bool Reverse;
        /// <summary>The same edge walked the other way (JS: <c>link.to.links.find(l => l.id === link.id)</c>).</summary>
        public WalkLink Twin { get; internal set; }
        /// <summary>The kind the export gave ("sidewalk", "corner", "crossing", ...).</summary>
        public readonly string Kind;

        internal WalkLink(string id, WalkNode from, WalkNode to, double length, string crossing, double width, int edge, bool reverse, string kind)
        {
            Id = id; From = from; To = to; Length = length; Crossing = crossing; Width = width; Edge = edge; Reverse = reverse; Kind = kind;
        }

        /// <summary>JS truthiness of <c>link.crossing</c>.</summary>
        public bool IsCrossing => !string.IsNullOrEmpty(Crossing);

        public override string ToString() => $"{From.Id}->{To.Id}";
    }

    /// <summary>A walk node as the export / lane-network kit writes it.</summary>
    public struct WalkNodeData
    {
        public string Id;
        public double X, Z;
        public WalkNodeData(string id, double x, double z) { Id = id; X = x; Z = z; }
    }

    /// <summary>A walk edge as the export / lane-network kit writes it: kind sidewalk / corner / crossing, the crossing id, the strip width.</summary>
    public struct WalkEdgeData
    {
        public string A, B, Kind, Id;
        public double? Width;
        public WalkEdgeData(string a, string b, string kind, string id, double? width) { A = a; B = b; Kind = kind; Id = id; Width = width; }
    }

    /// <summary>The nearest point on a walk line: the edge, the point (at curb height) and the flat gap to it.</summary>
    public struct WalkHit
    {
        public WalkLink Edge;
        public double X, Y, Z, Gap;
    }

    /// <summary>Port of OpenCity src/systems/population/index.js createWalkGraph (the lane graph's <c>walk</c> section).</summary>
    public sealed class WalkGraph
    {
        public readonly List<WalkNode> Nodes = new List<WalkNode>();
        public readonly Dictionary<string, WalkNode> ById = new Dictionary<string, WalkNode>(StringComparer.Ordinal);
        /// <summary>Forward links of every edge, in export order.</summary>
        public readonly List<WalkLink> Edges = new List<WalkLink>();
        /// <summary>The edges that are not crossings (spawning, nearest, statistical records).</summary>
        public readonly List<WalkLink> Walks = new List<WalkLink>();
        public readonly double Curb;

        private WalkGraph(double curb) { Curb = curb; }

        public static double Flat(double ax, double az, double bx, double bz) => JsMath.Hypot(ax - bx, az - bz);

        public static WalkGraph Build(IEnumerable<WalkNodeData> nodes, IEnumerable<WalkEdgeData> edges, double curb)
        {
            var graph = new WalkGraph(curb);
            foreach (var n in nodes)
            {
                var node = new WalkNode(n.Id, graph.Nodes.Count, n.X, curb, n.Z);
                if (graph.ById.TryGetValue(n.Id, out var old)) graph.Nodes[old.Index] = node = new WalkNode(n.Id, old.Index, n.X, curb, n.Z);
                else graph.Nodes.Add(node);
                graph.ById[n.Id] = node;
            }
            foreach (var e in edges)
            {
                WalkNode a = graph.ById[e.A], b = graph.ById[e.B];
                bool duplicate = false;
                foreach (var link in a.Links) if (link.To == b) { duplicate = true; break; }
                if (duplicate) continue;
                double length = Flat(a.X, a.Z, b.X, b.Z);
                if (length == 0 || double.IsNaN(length)) continue;
                string crossing = e.Kind == "crossing" ? e.Id : null;
                double width = (!string.IsNullOrEmpty(crossing) ? 2.4 : e.Width ?? 2) / 2 - 0.3;
                string id = string.CompareOrdinal(a.Id, b.Id) <= 0 ? a.Id + "/" + b.Id : b.Id + "/" + a.Id;
                var forward = new WalkLink(id, a, b, length, crossing, width, graph.Edges.Count, false, e.Kind);
                var reverse = new WalkLink(id, b, a, length, crossing, width, graph.Edges.Count, true, e.Kind);
                forward.Twin = reverse;
                reverse.Twin = forward;
                a.Links.Add(forward);
                b.Links.Add(reverse);
                graph.Edges.Add(forward);
                if (!forward.IsCrossing) graph.Walks.Add(forward);
            }
            return graph;
        }

        /// <summary>The nearest point on a walk line (crossings excluded); the first edge wins a tie, as in the JS.</summary>
        public WalkHit Nearest(double x, double z)
        {
            var best = new WalkHit { Gap = double.NaN };
            bool found = false;
            foreach (var edge in Walks)
            {
                WalkNode from = edge.From, to = edge.To;
                double t = JsMath.Max(0, JsMath.Min(1, ((x - from.X) * (to.X - from.X) + (z - from.Z) * (to.Z - from.Z)) / (edge.Length * edge.Length)));
                double px = from.X + (to.X - from.X) * t, pz = from.Z + (to.Z - from.Z) * t;
                double gap = Flat(x, z, px, pz);
                if (!found || gap < best.Gap)
                {
                    best = new WalkHit { Edge = edge, X = px, Y = Curb, Z = pz, Gap = gap };
                    found = true;
                }
            }
            return best;
        }
    }
}
