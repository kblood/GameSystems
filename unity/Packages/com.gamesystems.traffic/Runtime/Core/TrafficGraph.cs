using System;
using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>A position and heading on the ground (yaw 0 faces +z, the JS world frame). Y and pitch only where the graph has heights.</summary>
    public struct TrafficPose
    {
        public double X, Z, Y, Yaw, Pitch;
        public bool HasY;

        public TrafficPose(double x, double z, double yaw) { X = x; Z = z; Yaw = yaw; Y = 0; Pitch = 0; HasY = false; }
        public override string ToString() => $"({X}, {Z}) yaw {Yaw}";
    }

    /// <summary>One straight piece of an edge's polyline.</summary>
    public sealed class ArcSegment
    {
        public GraphPoint A, B;
        public double Start, Size, Yaw;
    }

    /// <summary>The nearest point of an edge to a position: arc length, distance and the segment's heading.</summary>
    public struct ArcProjection
    {
        public double S, Distance, Yaw;
    }

    /// <summary>A lane or connector of the traffic graph, built from a raw <see cref="LaneEdge"/> (graph.js createTrafficGraph).</summary>
    public sealed class TrafficEdge
    {
        public string Id, Kind;
        public LaneEdge Raw;
        /// <summary>Lanes: the raw lane id this variant came from, and its lane index.</summary>
        public string Base;
        public int Index;
        public GraphPoint A, B;
        public List<string> Next = new List<string>();
        public List<string> Neighbors = new List<string>();
        public List<ArcSegment> Segments = new List<ArcSegment>();
        public double Length, SpeedLimit;
        /// <summary>Connectors: the lane it leaves, the lane it joins, and its signal group ("x", "z", or "x:1" style for a protected left).</summary>
        public string Incoming, Outgoing, Group;

        public bool IsLane => Kind == "lane";
        public bool IsConnector => Kind == "connector";
        public string Intersection => Raw.Intersection;
        public string Turn => Raw.Turn;
        public string Class => Raw.Class;
        public string Axis => Raw.Axis;
        public string District => Raw.District;
        public string From => Raw.From;
        public string To => Raw.To;
        public int? Lanes => Raw.Lanes;
        public int? LaneIndex => Raw.LaneIndex;
        public int? FromLane => Raw.FromLane;
        public double? LaneShift => Raw.LaneShift;
        public override string ToString() => Id;
    }

    /// <summary>A junction of the traffic graph: the raw one plus its control mode and the cached plan choices of the traffic system.</summary>
    public sealed class TrafficIntersection
    {
        public string Id, Mode;
        public double X, Z;
        public List<string> Incoming, Outgoing;
        public LaneIntersection Raw;
        internal bool majorKnown, planKnown;
        internal string major;
        internal FixedPlan plan;
        public override string ToString() => Id;
    }

    public struct RoutingStats { public int Searches, Hits, Cached, Closures; }

    public sealed class TrafficGraphOptions
    {
        public double ParallelSpacing = 0, ArterialSpeed = 13;
        public int CacheSize = 192;
        /// <summary>Lane offsets of a raw lane without its own path (graph.js laneOffsets); null result falls back to the parallel spacing rule.</summary>
        public Func<LaneEdge, double[]> LaneOffsets;
    }

    /// <summary>Port of OpenCity src/systems/traffic/graph.js: lanes and connectors with arc lengths, A* routing with closures and a route cache.</summary>
    public sealed class TrafficGraph
    {
        public readonly OrderedMap<string, TrafficEdge> ById = new OrderedMap<string, TrafficEdge>();
        public readonly List<TrafficEdge> Lanes = new List<TrafficEdge>();
        public readonly OrderedMap<string, TrafficIntersection> Intersections = new OrderedMap<string, TrafficIntersection>();
        private readonly HashSet<string> closed = new HashSet<string>();
        private readonly OrderedMap<string, List<string>> cache = new OrderedMap<string, List<string>>();
        private readonly int cacheSize;
        private int hits, searches, version;
        private double maxSpeed = 1;

        private static double Distance(GraphPoint a, GraphPoint b) => JsMath.Hypot(a.X - b.X, a.Z - b.Z);

        internal static GraphPoint Lerp(GraphPoint a, GraphPoint b, double t)
        {
            var at = new GraphPoint(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t);
            if (a.HasY || b.HasY) { at.Y = (a.HasY ? a.Y : 0) + ((b.HasY ? b.Y : 0) - (a.HasY ? a.Y : 0)) * t; at.HasY = true; }
            return at;
        }

        private static void Arc(TrafficEdge edge, IReadOnlyList<GraphPoint> points)
        {
            double distance = 0;
            for (int i = 1; i < points.Count; i++)
            {
                GraphPoint a = points[i - 1], b = points[i];
                double size = Distance(a, b);
                if (!JsMath.Truthy(size)) continue;
                edge.Segments.Add(new ArcSegment { A = a, B = b, Start = distance, Size = size, Yaw = Math.Atan2(b.X - a.X, b.Z - a.Z) });
                distance += size;
            }
            edge.Length = distance;
        }

        /// <summary>The pose <paramref name="distance"/> metres along an edge (clamped to it).</summary>
        public static TrafficPose SampleArc(TrafficEdge edge, double distance)
        {
            double at = JsMath.Min(edge.Length, JsMath.Max(0, distance));
            ArcSegment segment = null;
            foreach (var item in edge.Segments) if (at < item.Start + item.Size) { segment = item; break; }
            segment ??= edge.Segments[edge.Segments.Count - 1];
            GraphPoint p = Lerp(segment.A, segment.B, (at - segment.Start) / segment.Size);
            var sample = new TrafficPose(p.X, p.Z, segment.Yaw);
            if (p.HasY)
            {
                sample.Y = p.Y; sample.HasY = true;
                sample.Pitch = -Math.Atan2((segment.B.HasY ? segment.B.Y : 0) - (segment.A.HasY ? segment.A.Y : 0), segment.Size);
            }
            return sample;
        }

        /// <summary>The nearest point of an edge to <paramref name="at"/> (a height difference counts 1.8 times where both have one).</summary>
        public static ArcProjection ProjectArc(TrafficEdge edge, double x, double z, double? y = null)
        {
            var best = new ArcProjection { S = 0, Distance = double.PositiveInfinity, Yaw = 0 };
            foreach (var seg in edge.Segments)
            {
                GraphPoint a = seg.A, b = seg.B;
                double t = JsMath.Min(1, JsMath.Max(0, ((x - a.X) * (b.X - a.X) + (z - a.Z) * (b.Z - a.Z)) / (seg.Size * seg.Size)));
                GraphPoint sample = Lerp(a, b, t);
                double flat = JsMath.Hypot(x - sample.X, z - sample.Z);
                double distance = JsMath.Hypot(flat, y == null ? 0 : (y.Value - (sample.HasY ? sample.Y : 0)) * 1.8);
                if (distance < best.Distance) best = new ArcProjection { S = seg.Start + seg.Size * t, Distance = distance, Yaw = seg.Yaw };
            }
            return best;
        }

        public static ArcProjection ProjectArc(TrafficEdge edge, TrafficPose pose) => ProjectArc(edge, pose.X, pose.Z, pose.HasY ? pose.Y : (double?)null);

        private TrafficEdge Add(TrafficEdge edge)
        {
            ById.Set(edge.Id, edge);
            maxSpeed = JsMath.Max(maxSpeed, edge.SpeedLimit);
            return edge;
        }

        public TrafficGraph(LaneGraph graph, TrafficGraphOptions options = null)
        {
            options ??= new TrafficGraphOptions();
            cacheSize = options.CacheSize;
            var nodes = new Dictionary<string, LaneNode>();
            foreach (var node in graph.Nodes) nodes[node.Id] = node;
            foreach (var item in graph.Intersections)
            {
                string mode = item.Mode ?? (item.Incoming.Count == 4 ? "signal" : item.Incoming.Count == 3 ? "stop" : "yield");
                Intersections.Set(item.Id, new TrafficIntersection { Id = item.Id, Mode = mode, X = item.X, Z = item.Z, Incoming = item.Incoming, Outgoing = item.Outgoing, Raw = item });
            }
            var approach = new Dictionary<string, List<TrafficEdge>>();
            var departure = new Dictionary<string, List<TrafficEdge>>();

            foreach (var raw in graph.Edges)
            {
                if (raw.Kind != "lane") continue;
                nodes.TryGetValue(raw.From, out LaneNode from);
                nodes.TryGetValue(raw.To, out LaneNode to);
                double dx = raw.DirectionX, dz = raw.DirectionZ;
                double[] offsets;
                if (raw.Path != null) offsets = new[] { 0.0 };
                else
                {
                    offsets = options.LaneOffsets?.Invoke(raw);
                    if (offsets == null)
                    {
                        double p = options.ParallelSpacing;
                        offsets = JsMath.Truthy(p) && raw.SpeedLimit >= options.ArterialSpeed ? new[] { -p / 2, p / 2 } : new[] { 0.0 };
                    }
                }
                var variants = new List<TrafficEdge>();
                for (int index = 0; index < offsets.Length; index++)
                {
                    double offset = offsets[index];
                    List<GraphPoint> points = raw.Path ?? new List<GraphPoint>
                    {
                        new GraphPoint(from.X - dz * offset, from.Z + dx * offset), new GraphPoint(to.X - dz * offset, to.Z + dx * offset),
                    };
                    var edge = new TrafficEdge
                    {
                        Id = index == 0 ? raw.Id : raw.Id + ":outer", Kind = raw.Kind, Raw = raw, Base = raw.Id, Index = raw.LaneIndex ?? index,
                        A = points[0], B = points[points.Count - 1], SpeedLimit = raw.SpeedLimit,
                        Next = raw.Next != null ? new List<string>(raw.Next) : new List<string>(),
                    };
                    Arc(edge, points);
                    variants.Add(Add(edge));
                }
                foreach (var lane in variants)
                {
                    if (raw.Neighbor != null) lane.Neighbors = new List<string> { raw.Neighbor };
                    else { lane.Neighbors = new List<string>(); foreach (var other in variants) if (other != lane) lane.Neighbors.Add(other.Id); }
                }
                if (raw.Type != "weave") Lanes.AddRange(variants);
                approach[raw.To] = variants;
                departure[raw.From] = variants;
            }

            foreach (var raw in graph.Edges)
            {
                if (raw.Kind != "connector") continue;
                var incoming = approach[raw.From];
                var outgoing = departure[raw.To];
                foreach (var entry in incoming)
                {
                    if (incoming.Count > 1 && (raw.Turn == "left" && entry.Index != 0 ||
                        raw.Turn == "right" && entry.Index != incoming.Count - 1 ||
                        raw.Turn == "straight" && outgoing.Count == 1 && entry.Index != 0 && incoming[0].Next.Exists(id => ById.Get(id).Turn == "straight"))) continue;
                    List<TrafficEdge> targets = outgoing;
                    if (outgoing.Count > 1)
                    {
                        int preferred = raw.Turn == "left" ? 0 : raw.Turn == "right" ? outgoing.Count - 1 : entry.Index;
                        targets = new List<TrafficEdge> { outgoing[preferred] };
                    }
                    foreach (var exit in targets)
                    {
                        GraphPoint a = entry.B, b = exit.A;
                        // R7-2: a connector from the lane-network kit names its own control point (any angle); the legacy grid derives it.
                        GraphPoint control = raw.Control.HasValue ? raw.Control.Value : raw.UTurn ? raw.Path[1]
                            : entry.Raw.DirectionX == 0 ? new GraphPoint(a.X, b.Z) : new GraphPoint(b.X, a.Z);
                        List<GraphPoint> points;
                        if (raw.Turn == "straight") points = new List<GraphPoint> { a, b };
                        else
                        {
                            points = new List<GraphPoint>(13);
                            for (int i = 0; i < 13; i++)
                            {
                                double t = i / 12.0;
                                points.Add(Lerp(Lerp(a, control, t), Lerp(control, b, t), t));
                            }
                        }
                        double dx = entry.Raw.DirectionX, dz = entry.Raw.DirectionZ;
                        string axis = entry.Raw.Axis ?? (JsMath.Truthy(dx) ? "x" : "z");
                        string group = raw.Turn == "left" ? axis + ":" + (entry.Raw.Sign.HasValue ? JsMath.Str(entry.Raw.Sign.Value) : JsMath.Str(dx + dz)) : axis;
                        var connector = new TrafficEdge
                        {
                            Id = entry.Index != 0 || exit.Index != 0 ? $"{raw.Id}@{entry.Index}:{exit.Index}" : raw.Id, Kind = raw.Kind, Raw = raw,
                            A = a, B = b, Incoming = entry.Id, Outgoing = exit.Id, Group = group, SpeedLimit = raw.SpeedLimit,
                            Next = new List<string> { exit.Id },
                        };
                        Arc(connector, points);
                        Add(connector);
                        entry.Next.Add(connector.Id);
                    }
                }
            }
        }

        public TrafficEdge Edge(string id) => id == null ? null : ById.Get(id);

        private List<string> CacheRoute(string key, List<string> route)
        {
            if (cacheSize > 0)
            {
                cache.Set(key, route);
                if (cache.Count > cacheSize) cache.Delete(cache.FirstKey);
            }
            return route == null ? null : new List<string>(route);
        }

        private struct Frontier { public string Id; public double Cost, Priority; }

        /// <summary>A* from edge to edge (travel time plus a small cost per lane shift inside a junction); null when unreachable or closed.</summary>
        public List<string> Route(string from, string to)
        {
            if (!ById.ContainsKey(from) || !ById.ContainsKey(to) || (closed.Contains(to) && from != to)) return null;
            string key = from + ">" + to;
            if (cache.TryGetValue(key, out List<string> cached))
            {
                hits++;
                cache.Delete(key);
                return CacheRoute(key, cached);
            }
            searches++;
            GraphPoint goal = ById.Get(to).B;
            var open = new List<Frontier>();
            var parents = new Dictionary<string, string>();
            var costs = new Dictionary<string, double> { [from] = 0 };
            Push(open, new Frontier { Id = from, Cost = 0, Priority = 0 });
            while (open.Count > 0)
            {
                Frontier current = Pop(open);
                if (costs[current.Id] != current.Cost) continue;
                if (current.Id == to)
                {
                    var path = new List<string> { to };
                    for (string id = to; parents.TryGetValue(id, out string parent);) { id = parent; path.Add(id); }
                    path.Reverse();
                    return CacheRoute(key, path);
                }
                foreach (string id in ById.Get(current.Id).Next)
                {
                    if (closed.Contains(id)) continue;
                    TrafficEdge edge = ById.Get(id);
                    double cost = current.Cost + edge.Length / edge.SpeedLimit + (edge.LaneShift ?? 0) * 1.5;
                    if (cost >= (costs.TryGetValue(id, out double known) ? known : double.PositiveInfinity)) continue;
                    costs[id] = cost;
                    parents[id] = current.Id;
                    Push(open, new Frontier { Id = id, Cost = cost, Priority = cost + Distance(edge.B, goal) / maxSpeed });
                }
            }
            return CacheRoute(key, null);
        }

        // graph.js RouteFrontier: a binary heap, sifted exactly as the JS does (ties resolve the same way).
        private static void Push(List<Frontier> entries, Frontier entry)
        {
            int i = entries.Count;
            entries.Add(entry);
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (entries[parent].Priority <= entry.Priority) break;
                entries[i] = entries[parent];
                i = parent;
            }
            entries[i] = entry;
        }

        private static Frontier Pop(List<Frontier> entries)
        {
            Frontier first = entries[0];
            Frontier last = entries[entries.Count - 1];
            entries.RemoveAt(entries.Count - 1);
            if (entries.Count == 0) return first;
            int i = 0;
            while (i * 2 + 1 < entries.Count)
            {
                int child = i * 2 + 1;
                if (child + 1 < entries.Count && entries[child + 1].Priority < entries[child].Priority) child++;
                if (entries[child].Priority >= last.Priority) break;
                entries[i] = entries[child];
                i = child;
            }
            entries[i] = last;
            return first;
        }

        public bool SetClosed(string id, bool value = true)
        {
            if (!ById.ContainsKey(id) || closed.Contains(id) == value) return false;
            if (value) closed.Add(id); else closed.Remove(id);
            version++;
            cache.Clear();
            return true;
        }

        public bool IsClosed(string id) => id != null && closed.Contains(id);
        public int Version => version;
        public RoutingStats Stats() => new RoutingStats { Searches = searches, Hits = hits, Cached = cache.Count, Closures = closed.Count };
    }
}
