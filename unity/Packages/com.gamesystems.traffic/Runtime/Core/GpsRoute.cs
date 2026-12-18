using System;
using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>A point snapped onto a lane: the lane, how far along it (m), how far off it the point was (m) and the lane's heading there.</summary>
    public struct LaneSnap
    {
        public TrafficEdge Edge;
        public double S, Gap, Yaw;
        public override string ToString() => $"{Edge?.Id} s {S:0.0} gap {Gap:0.0}";
    }

    /// <summary>
    /// A GPS route over the lane graph: the edges driven in order and the line along them, from the start snapped onto its lane to the goal
    /// snapped onto its lane (JS frame x, z). <see cref="Along"/> holds the distance along the line at each point.
    /// </summary>
    public sealed class GpsPath
    {
        public readonly List<string> Edges = new List<string>();
        public readonly List<GraphPoint> Points = new List<GraphPoint>();
        public readonly List<double> Along = new List<double>();
        /// <summary>The line's length (m) and the time the search costed it at (s, lanes at their speed limit).</summary>
        public double Length, Cost;
        /// <summary>The point asked for, and the snaps the route starts and ends at.</summary>
        public double ToX, ToZ;
        public LaneSnap Start, Goal;

        internal void Add(GraphPoint p)
        {
            if (Points.Count > 0)
            {
                GraphPoint last = Points[Points.Count - 1];
                double d = Math.Sqrt((p.X - last.X) * (p.X - last.X) + (p.Z - last.Z) * (p.Z - last.Z));
                if (d < 0.05) return;
                Length += d;
            }
            Points.Add(p);
            Along.Add(Length);
        }
    }

    /// <summary>
    /// GPS routing for a host's map (OpenCity Unity's pause map and minimap, BACKLOG 61): A* over the traffic lane graph from wherever the
    /// player is to any point, respecting one-way lanes (only an edge's <see cref="TrafficEdge.Next"/> is followed) and closed edges. The start
    /// and the goal snap onto the nearest few lanes; a start lane against the player's heading costs a turn-round, so a driver is routed
    /// the way he faces unless turning is much shorter. A spatial grid of the lanes keeps the snapping cheap. Engine-free.
    /// </summary>
    public sealed class GpsPlanner
    {
        /// <summary>Lanes considered at each end, how far out they are looked for (m, then wider) and the costs (s) of a metre off the lane and of facing the wrong way.</summary>
        public int Candidates = 6;
        public double SnapRadius = 60, MaxSnapRadius = 400, GapSecondsPerMetre = 1.0, TurnRoundSeconds = 25, MaxExpansions = 200000;
        /// <summary>Only lanes at most this much further off than the nearest are snapped to (m): the route starts on the road the player is on.</summary>
        public double SnapSlack = 12;
        readonly TrafficGraph graph;
        readonly double cell;
        readonly Dictionary<long, List<TrafficEdge>> grid = new Dictionary<long, List<TrafficEdge>>();
        double maxSpeed = 1;

        public TrafficGraph Graph => graph;
        /// <summary>A* searches run and edges expanded by the last one (for tests and stats).</summary>
        public int Searches { get; private set; }
        public int LastExpanded { get; private set; }

        public GpsPlanner(TrafficGraph graph, double cellSize = 48)
        {
            this.graph = graph ?? throw new ArgumentNullException(nameof(graph));
            cell = cellSize;
            foreach (var edge in graph.Lanes)
            {
                maxSpeed = Math.Max(maxSpeed, edge.SpeedLimit);
                var seen = new HashSet<long>();
                foreach (var seg in edge.Segments)
                {
                    double minX = Math.Min(seg.A.X, seg.B.X), maxX = Math.Max(seg.A.X, seg.B.X), minZ = Math.Min(seg.A.Z, seg.B.Z), maxZ = Math.Max(seg.A.Z, seg.B.Z);
                    for (long i = Cell(minX); i <= Cell(maxX); i++)
                        for (long j = Cell(minZ); j <= Cell(maxZ); j++)
                        {
                            long key = Key(i, j);
                            if (!seen.Add(key)) continue;
                            if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<TrafficEdge>();
                            list.Add(edge);
                        }
                }
            }
            foreach (var edge in graph.ById.Values) maxSpeed = Math.Max(maxSpeed, edge.SpeedLimit);
        }

        long Cell(double v) => (long)Math.Floor(v / cell);
        static long Key(long i, long j) => (i << 32) ^ (j & 0xffffffffL);

        /// <summary>The nearest lanes to a point (one snap per lane, nearest first), out to <paramref name="radius"/> m; at most <paramref name="max"/>.</summary>
        public List<LaneSnap> Near(double x, double z, double radius, int max)
        {
            var found = new List<LaneSnap>();
            var seen = new HashSet<TrafficEdge>();
            for (long i = Cell(x - radius); i <= Cell(x + radius); i++)
                for (long j = Cell(z - radius); j <= Cell(z + radius); j++)
                {
                    if (!grid.TryGetValue(Key(i, j), out var list)) continue;
                    foreach (var edge in list)
                    {
                        if (!seen.Add(edge) || graph.IsClosed(edge.Id)) continue;
                        var p = TrafficGraph.ProjectArc(edge, x, z);
                        if (p.Distance > radius) continue;
                        found.Add(new LaneSnap { Edge = edge, S = p.S, Gap = p.Distance, Yaw = p.Yaw });
                    }
                }
            found.Sort((a, b) => a.Gap != b.Gap ? a.Gap.CompareTo(b.Gap) : string.CompareOrdinal(a.Edge.Id, b.Edge.Id));
            if (found.Count > max) found.RemoveRange(max, found.Count - max);
            return found;
        }

        List<LaneSnap> Snaps(double x, double z)
        {
            for (double r = SnapRadius; ; r *= 2)
            {
                var near = Near(x, z, Math.Min(r, MaxSnapRadius), Candidates);
                if (near.Count > 0) near.RemoveAll(n => n.Gap > near[0].Gap + SnapSlack);
                if (near.Count > 0 || r >= MaxSnapRadius) return near;
            }
        }

        static double AngleBetween(double a, double b)
        {
            double d = Math.Abs(a - b) % (2 * Math.PI);
            return d > Math.PI ? 2 * Math.PI - d : d;
        }

        struct Entry { public int Node; public double Cost, Priority; }

        /// <summary>
        /// The quickest route from (<paramref name="fromX"/>, <paramref name="fromZ"/>), facing <paramref name="heading"/> (yaw = atan2(x, z);
        /// null: any way), to (<paramref name="toX"/>, <paramref name="toZ"/>); null when no lane is near either end or none leads there.
        /// </summary>
        public GpsPath Plan(double fromX, double fromZ, double? heading, double toX, double toZ)
        {
            var starts = Snaps(fromX, fromZ);
            var goals = Snaps(toX, toZ);
            if (starts.Count == 0 || goals.Count == 0) return null;
            Searches++;
            // nodes: one per edge reached ("at the end of this edge"), plus one terminal per goal snap ("arrived there")
            var index = new Dictionary<TrafficEdge, int>();
            var nodes = new List<TrafficEdge>();
            var cost = new List<double>();
            var parent = new List<int>();
            var goalOf = new Dictionary<TrafficEdge, List<int>>();
            for (int g = 0; g < goals.Count; g++)
            {
                if (!goalOf.TryGetValue(goals[g].Edge, out var list)) goalOf[goals[g].Edge] = list = new List<int>();
                list.Add(g);
            }
            int terminalBase = 1 << 24;
            var terminalCost = new double[goals.Count];
            var terminalParent = new int[goals.Count]; // the edge node the goal edge was entered from, -1: from the start snap on the same edge
            var terminalStart = new int[goals.Count];
            for (int g = 0; g < goals.Count; g++) { terminalCost[g] = double.PositiveInfinity; terminalParent[g] = -2; terminalStart[g] = -1; }
            var startOf = new Dictionary<int, int>(); // edge node -> start snap index it was entered by (a start lane)
            var open = new List<Entry>();
            double H(GraphPoint p) => Math.Sqrt((p.X - toX) * (p.X - toX) + (p.Z - toZ) * (p.Z - toZ)) / maxSpeed;
            double GoalExtra(LaneSnap s) => s.S / s.Edge.SpeedLimit + s.Gap * GapSecondsPerMetre;

            int NodeOf(TrafficEdge e)
            {
                if (index.TryGetValue(e, out int n)) return n;
                n = nodes.Count;
                index[e] = n;
                nodes.Add(e);
                cost.Add(double.PositiveInfinity);
                parent.Add(-1);
                return n;
            }

            void Reach(int n, double c, int from)
            {
                if (c >= cost[n]) return;
                cost[n] = c;
                parent[n] = from;
                startOf.Remove(n);
                Push(open, new Entry { Node = n, Cost = c, Priority = c + H(nodes[n].B) });
            }

            for (int k = 0; k < starts.Count; k++)
            {
                var s = starts[k];
                double penalty = s.Gap * GapSecondsPerMetre;
                if (heading.HasValue && AngleBetween(heading.Value, s.Yaw) > Math.PI * 0.6) penalty += TurnRoundSeconds;
                // the same lane, the goal still ahead: straight there
                if (goalOf.TryGetValue(s.Edge, out var gs))
                    foreach (int g in gs)
                    {
                        if (goals[g].S < s.S) continue;
                        double t = penalty + (goals[g].S - s.S) / s.Edge.SpeedLimit + goals[g].Gap * GapSecondsPerMetre;
                        if (t < terminalCost[g]) { terminalCost[g] = t; terminalParent[g] = -1; terminalStart[g] = k; Push(open, new Entry { Node = terminalBase + g, Cost = t, Priority = t }); }
                    }
                int n = NodeOf(s.Edge);
                double c = penalty + (s.Edge.Length - s.S) / s.Edge.SpeedLimit;
                if (c < cost[n]) { cost[n] = c; parent[n] = -1; startOf[n] = k; Push(open, new Entry { Node = n, Cost = c, Priority = c + H(s.Edge.B) }); }
            }

            int expanded = 0, done = -1;
            while (open.Count > 0)
            {
                Entry current = Pop(open);
                if (current.Node >= terminalBase)
                {
                    int g = current.Node - terminalBase;
                    if (terminalCost[g] != current.Cost) continue;
                    done = g;
                    break;
                }
                if (cost[current.Node] != current.Cost) continue;
                if (++expanded > MaxExpansions) break;
                TrafficEdge edge = nodes[current.Node];
                foreach (string id in edge.Next)
                {
                    if (graph.IsClosed(id)) continue;
                    TrafficEdge next = graph.Edge(id);
                    if (next == null) continue;
                    double entry = current.Cost + (next.LaneShift ?? 0) * 1.5;
                    // the goal on this edge: there once its part of the edge is driven (also a goal behind the start on the start's own lane)
                    if (goalOf.TryGetValue(next, out var gs))
                        foreach (int g in gs)
                        {
                            double t = entry + GoalExtra(goals[g]);
                            if (t < terminalCost[g]) { terminalCost[g] = t; terminalParent[g] = current.Node; terminalStart[g] = -1; Push(open, new Entry { Node = terminalBase + g, Cost = t, Priority = t }); }
                        }
                    Reach(NodeOf(next), entry + next.Length / next.SpeedLimit, current.Node);
                }
            }
            LastExpanded = expanded;
            if (done < 0) return null;

            // the chain of edge nodes, first to last, then the line
            var goal = goals[done];
            var path = new GpsPath { ToX = toX, ToZ = toZ, Goal = goal, Cost = terminalCost[done] };
            if (terminalParent[done] == -1)
            {
                var s = starts[terminalStart[done]];
                path.Start = s;
                path.Edges.Add(s.Edge.Id);
                AddArc(path, s.Edge, s.S, goal.S);
                return path;
            }
            var chain = new List<int>();
            for (int n = terminalParent[done]; n >= 0; n = parent[n]) chain.Add(n);
            chain.Reverse();
            int first = chain[0];
            path.Start = starts[startOf[first]];
            AddArc(path, nodes[first], path.Start.S, nodes[first].Length);
            path.Edges.Add(nodes[first].Id);
            for (int i = 1; i < chain.Count; i++)
            {
                path.Edges.Add(nodes[chain[i]].Id);
                AddArc(path, nodes[chain[i]], 0, nodes[chain[i]].Length);
            }
            path.Edges.Add(goal.Edge.Id);
            AddArc(path, goal.Edge, 0, goal.S);
            return path;
        }

        /// <summary>The part of an edge from <paramref name="from"/> to <paramref name="to"/> metres along it, onto the line.</summary>
        static void AddArc(GpsPath path, TrafficEdge edge, double from, double to)
        {
            var a = TrafficGraph.SampleArc(edge, from);
            path.Add(new GraphPoint(a.X, a.Z));
            foreach (var seg in edge.Segments)
            {
                double end = seg.Start + seg.Size;
                if (end <= from || end >= to) continue;
                path.Add(new GraphPoint(seg.B.X, seg.B.Z));
            }
            var b = TrafficGraph.SampleArc(edge, to);
            path.Add(new GraphPoint(b.X, b.Z));
        }

        static void Push(List<Entry> entries, Entry entry)
        {
            int i = entries.Count;
            entries.Add(entry);
            while (i > 0)
            {
                int up = (i - 1) / 2;
                if (entries[up].Priority <= entry.Priority) break;
                entries[i] = entries[up];
                i = up;
            }
            entries[i] = entry;
        }

        static Entry Pop(List<Entry> entries)
        {
            Entry first = entries[0];
            Entry last = entries[entries.Count - 1];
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
    }

    public enum GpsStatus { None, OnRoute, OffRoute, Arrived }

    /// <summary>
    /// Follows the player along a <see cref="GpsPath"/>: how far along it he is (searching a window round his last place, so a route that
    /// passes near itself does not jump ahead), how far off it, and whether he has left it (more than <see cref="OffRouteDistance"/>, then
    /// the host plans again from where he is) or arrived (within <see cref="ArriveDistance"/> of the point asked for, or at the line's end).
    /// </summary>
    public sealed class GpsTracker
    {
        public double OffRouteDistance = 25, ArriveDistance = 12, BackWindow = 40, AheadWindow = 250;
        public GpsPath Path { get; private set; }
        /// <summary>Metres along the line of the player's nearest point, and his distance from the line (m).</summary>
        public double Along { get; private set; }
        public double Off { get; private set; }
        public GpsStatus Status { get; private set; }
        /// <summary>The segment the player is on (index of its first point).</summary>
        public int Segment { get; private set; }
        public double Remaining => Path == null ? 0 : Math.Max(0, Path.Length - Along);

        public void Set(GpsPath path)
        {
            Path = path;
            Along = 0; Off = 0; Segment = 0;
            Status = path == null ? GpsStatus.None : GpsStatus.OnRoute;
        }

        public GpsStatus Update(double x, double z)
        {
            if (Path == null) return Status = GpsStatus.None;
            var pts = Path.Points;
            if (Math.Sqrt((x - Path.ToX) * (x - Path.ToX) + (z - Path.ToZ) * (z - Path.ToZ)) <= ArriveDistance) return Status = GpsStatus.Arrived;
            if (pts.Count < 2) { Off = Math.Sqrt((x - pts[0].X) * (x - pts[0].X) + (z - pts[0].Z) * (z - pts[0].Z)); return Status = Off > OffRouteDistance ? GpsStatus.OffRoute : GpsStatus.Arrived; }
            double best = double.PositiveInfinity, bestAlong = Along;
            int bestSeg = Segment;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                if (Path.Along[i + 1] < Along - BackWindow) continue;
                if (Path.Along[i] > Along + AheadWindow) break;
                GraphPoint a = pts[i], b = pts[i + 1];
                double dx = b.X - a.X, dz = b.Z - a.Z, len2 = dx * dx + dz * dz;
                double t = len2 > 0 ? Math.Max(0, Math.Min(1, ((x - a.X) * dx + (z - a.Z) * dz) / len2)) : 0;
                double px = a.X + dx * t, pz = a.Z + dz * t;
                double d = Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
                if (d < best - 1e-9) { best = d; bestSeg = i; bestAlong = Path.Along[i] + (Path.Along[i + 1] - Path.Along[i]) * t; }
            }
            Off = best;
            if (best > OffRouteDistance) return Status = GpsStatus.OffRoute;
            Segment = bestSeg;
            Along = Math.Max(Along, bestAlong);
            if (Path.Length - Along <= ArriveDistance * 0.5) return Status = GpsStatus.Arrived;
            return Status = GpsStatus.OnRoute;
        }

        /// <summary>The line still ahead, from the player's point on it to the end (JS frame); cleared first.</summary>
        public void Ahead(List<GraphPoint> into)
        {
            into.Clear();
            if (Path == null || Path.Points.Count == 0) return;
            var pts = Path.Points;
            int i = Math.Min(Segment, pts.Count - 1);
            if (i + 1 < pts.Count)
            {
                double span = Path.Along[i + 1] - Path.Along[i];
                double t = span > 0 ? Math.Max(0, Math.Min(1, (Along - Path.Along[i]) / span)) : 0;
                into.Add(new GraphPoint(pts[i].X + (pts[i + 1].X - pts[i].X) * t, pts[i].Z + (pts[i + 1].Z - pts[i].Z) * t));
            }
            for (int k = i + 1; k < pts.Count; k++) into.Add(pts[k]);
        }
    }
}
