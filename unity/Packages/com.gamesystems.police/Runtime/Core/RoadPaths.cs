using System;
using System.Collections.Generic;
using GameSystems.Traffic;

namespace GameSystems.Police
{
    /// <summary>A path along the roads: points every few metres (traffic frame, with the road's height) and its length.</summary>
    public sealed class RoadPath
    {
        public readonly List<TrafficPose> Points = new List<TrafficPose>();
        /// <summary>Metres along the path at each point.</summary>
        public readonly List<double> At = new List<double>();
        /// <summary>Metres driven against a lane's direction.</summary>
        public double WrongWay;
        public double Length => At.Count > 0 ? At[At.Count - 1] : 0;
        public TrafficPose End => Points[Points.Count - 1];

        internal void Add(TrafficPose p)
        {
            if (Points.Count > 0)
            {
                var last = Points[Points.Count - 1];
                double d = PoliceDispatch.Dist(last.X, last.Z, p.X, p.Z);
                if (d < 0.05) return;
                At.Add(At[At.Count - 1] + d);
            }
            else At.Add(0);
            Points.Add(p);
        }

        /// <summary>The point <paramref name="metres"/> along the path (clamped to its ends).</summary>
        public TrafficPose Sample(double metres)
        {
            if (Points.Count == 1 || metres <= 0) return Points[0];
            if (metres >= Length) return End;
            int lo = 0, hi = At.Count - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (At[mid] <= metres) lo = mid; else hi = mid; }
            double t = (metres - At[lo]) / Math.Max(1e-9, At[hi] - At[lo]);
            var a = Points[lo];
            var b = Points[hi];
            return new TrafficPose(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t, Math.Atan2(b.X - a.X, b.Z - a.Z)) { Y = a.Y + (b.Y - a.Y) * t, HasY = a.HasY && b.HasY };
        }

        /// <summary>Metres along the path of the point on it nearest (x, z), searched between <paramref name="from"/> and <paramref name="to"/> metres.</summary>
        public double Project(double x, double z, double from = 0, double to = double.PositiveInfinity, double? y = null)
        {
            double best = double.PositiveInfinity, bestAt = Math.Max(0, Math.Min(from, Length));
            for (int i = 0; i + 1 < Points.Count; i++)
            {
                if (At[i + 1] < from || At[i] > to) continue;
                var a = Points[i];
                var b = Points[i + 1];
                double ex = b.X - a.X, ez = b.Z - a.Z, len2 = ex * ex + ez * ez;
                double t = len2 > 1e-12 ? Math.Max(0, Math.Min(1, ((x - a.X) * ex + (z - a.Z) * ez) / len2)) : 0;
                double px = a.X + ex * t, pz = a.Z + ez * t;
                double d = (px - x) * (px - x) + (pz - z) * (pz - z);
                if (y.HasValue && a.HasY) { double dy = a.Y - y.Value; d += dy * dy * 4; }
                if (d < best) { best = d; bestAt = At[i] + Math.Sqrt(len2) * t; }
            }
            return bestAt;
        }
    }

    /// <summary>
    /// Paths on the roads in either direction: the traffic graph's lanes and junction connectors as an undirected network, so a police unit
    /// can close in on the point of the road nearest a suspect against a lane's direction (a wrong-way metre costs
    /// <see cref="WrongWayCost"/> metres, so it keeps to its own side where that is about as short). A* from where the car is (its heading
    /// says which way along its lane is ahead; turning round costs <see cref="TurnCost"/>) to the projection of the target on the
    /// nearest lanes. Engine-free; a few hundred microseconds on a city's graph.
    /// </summary>
    public sealed class RoadPaths
    {
        public const double WrongWayCost = 1.35, TurnCost = 18, Spacing = 2.5;

        private readonly TrafficGraph network;
        private readonly List<Node> nodes = new List<Node>();
        private readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
        private readonly Dictionary<string, (int a, int b)> ends = new Dictionary<string, (int, int)>();
        private const double Merge = 0.9, Cell = 2;

        private sealed class Node
        {
            public double X, Z;
            public readonly List<Arc> Arcs = new List<Arc>();
        }

        private struct Arc { public int To; public TrafficEdge Edge; public bool Reverse; public double Cost; }

        public RoadPaths(TrafficGraph network)
        {
            this.network = network ?? throw new ArgumentNullException(nameof(network));
            foreach (var edge in network.ById.Values)
            {
                if (edge.Length <= 0) continue;
                int a = NodeAt(edge.A.X, edge.A.Z), b = NodeAt(edge.B.X, edge.B.Z);
                ends[edge.Id] = (a, b);
                if (a == b) continue;
                nodes[a].Arcs.Add(new Arc { To = b, Edge = edge, Reverse = false, Cost = edge.Length });
                nodes[b].Arcs.Add(new Arc { To = a, Edge = edge, Reverse = true, Cost = edge.Length * WrongWayCost });
            }
        }

        public int Nodes => nodes.Count;

        private static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        private int NodeAt(double x, double z)
        {
            int ci = (int)Math.Floor(x / Cell), cj = (int)Math.Floor(z / Cell);
            for (int i = ci - 1; i <= ci + 1; i++)
                for (int j = cj - 1; j <= cj + 1; j++)
                    if (grid.TryGetValue(Key(i, j), out var list))
                        foreach (int n in list)
                            if (PoliceDispatch.Dist(nodes[n].X, nodes[n].Z, x, z) < Merge) return n;
            nodes.Add(new Node { X = x, Z = z });
            if (!grid.TryGetValue(Key(ci, cj), out var cell)) grid[Key(ci, cj)] = cell = new List<int>();
            cell.Add(nodes.Count - 1);
            return nodes.Count - 1;
        }

        private struct Entry { public TrafficEdge Edge; public double S, Distance; }

        /// <summary>The open edges (lanes, and connectors when <paramref name="connectors"/>) within <paramref name="slack"/> m of the nearest one to the point.</summary>
        private List<Entry> Near(double x, double z, double? y, double slack, bool connectors)
        {
            var list = new List<Entry>();
            double nearest = double.PositiveInfinity;
            foreach (var edge in network.ById.Values)
            {
                if (edge.Length <= 0 || network.IsClosed(edge.Id) || !edge.IsLane && !connectors) continue;
                var p = TrafficGraph.ProjectArc(edge, x, z, y);
                if (p.Distance > nearest + slack) continue;
                nearest = Math.Min(nearest, p.Distance);
                list.Add(new Entry { Edge = edge, S = p.S, Distance = p.Distance });
            }
            list.RemoveAll(e => e.Distance > nearest + slack);
            return list;
        }

        /// <summary>The road point nearest (x, z): a lane and the metres along it (null when the graph has no open lane).</summary>
        public (TrafficEdge lane, double s)? NearestRoad(double x, double z, double? y = null)
        {
            var near = Near(x, z, y, 0, false);
            if (near.Count == 0) return null;
            return (near[0].Edge, near[0].S);
        }

        /// <summary>
        /// The path from (fromX, fromZ) heading <paramref name="fromYaw"/> (NaN: either way is ahead) to the road point nearest (toX, toZ).
        /// Null when nothing joins them within <paramref name="maxMetres"/>.
        /// </summary>
        public RoadPath Find(double fromX, double fromZ, double fromYaw, double toX, double toZ, double? fromY = null, double? toY = null, double maxMetres = 2500)
        {
            var starts = Near(fromX, fromZ, fromY, 4, true);
            var goals = Near(toX, toZ, toY, 3, false);
            if (starts.Count == 0 || goals.Count == 0) return null;
            double fx = Math.Sin(fromYaw), fz = Math.Cos(fromYaw);
            double Turn(TrafficEdge edge, double s, bool reverse)
            {
                if (double.IsNaN(fromYaw)) return 0;
                var at = TrafficGraph.SampleArc(edge, s);
                double along = Math.Sin(at.Yaw) * fx + Math.Cos(at.Yaw) * fz;
                return (reverse ? -along : along) < -0.2 ? TurnCost : 0;
            }

            // the goal: reached from a goal edge's ends
            var goalAt = new Dictionary<int, (double cost, Entry entry, bool reverse)>();
            void Goal(int node, double cost, Entry e, bool reverse)
            {
                if (!goalAt.TryGetValue(node, out var known) || cost < known.cost) goalAt[node] = (cost, e, reverse);
            }
            foreach (var g in goals)
            {
                var (a, b) = ends[g.Edge.Id];
                Goal(a, g.S + g.Distance * 2, g, false);
                Goal(b, (g.Edge.Length - g.S) * WrongWayCost + g.Distance * 2, g, true);
            }

            // a start and a goal on the same edge: straight along it
            double direct = double.PositiveInfinity;
            Entry directStart = default, directGoal = default;
            bool directReverse = false;
            foreach (var st in starts)
                foreach (var g in goals)
                {
                    if (st.Edge != g.Edge) continue;
                    bool reverse = g.S < st.S;
                    double cost = Math.Abs(g.S - st.S) * (reverse ? WrongWayCost : 1) + Turn(st.Edge, st.S, reverse) + st.Distance + g.Distance * 2;
                    if (cost < direct) { direct = cost; directStart = st; directGoal = g; directReverse = reverse; }
                }

            var cost0 = new Dictionary<int, double>();
            var parent = new Dictionary<int, (int from, Arc arc)>();
            var first = new Dictionary<int, (Entry entry, bool reverse)>();
            var open = new SortedSet<(double f, int n)>();
            void Open(int n, double g, Entry? entry, bool reverse, int from, Arc arc)
            {
                if (cost0.TryGetValue(n, out double known))
                {
                    if (g >= known) return;
                    open.Remove((known + Heuristic(n, toX, toZ), n));
                }
                cost0[n] = g;
                if (entry.HasValue) { first[n] = (entry.Value, reverse); parent.Remove(n); }
                else { parent[n] = (from, arc); first.Remove(n); }
                open.Add((g + Heuristic(n, toX, toZ), n));
            }
            foreach (var st in starts)
            {
                var (a, b) = ends[st.Edge.Id];
                Open(b, (st.Edge.Length - st.S) + Turn(st.Edge, st.S, false) + st.Distance, st, false, -1, default);
                Open(a, st.S * WrongWayCost + Turn(st.Edge, st.S, true) + st.Distance, st, true, -1, default);
            }
            int end = -1;
            double best = direct;
            var closed = new HashSet<int>();
            while (open.Count > 0)
            {
                var top = open.Min;
                open.Remove(top);
                if (top.f >= best) break;
                int n = top.n;
                if (!closed.Add(n)) continue;
                double g = cost0[n];
                if (g > maxMetres) break;
                if (goalAt.TryGetValue(n, out var goal) && g + goal.cost < best) { best = g + goal.cost; end = n; }
                foreach (var arc in nodes[n].Arcs)
                {
                    if (network.IsClosed(arc.Edge.Id) || closed.Contains(arc.To)) continue;
                    Open(arc.To, g + arc.Cost, null, false, n, arc);
                }
            }

            var path = new RoadPath();
            if (end < 0)
            {
                if (double.IsPositiveInfinity(direct)) return null;
                Segment(path, directStart.Edge, directStart.S, directGoal.S, directReverse);
                return path;
            }
            // back from the end node to the start
            var arcs = new List<Arc>();
            int at = end;
            while (parent.TryGetValue(at, out var step)) { arcs.Add(step.arc); at = step.from; }
            arcs.Reverse();
            var (startEntry, startReverse) = first[at];
            Segment(path, startEntry.Edge, startEntry.S, startReverse ? 0 : startEntry.Edge.Length, startReverse);
            foreach (var arc in arcs) Segment(path, arc.Edge, arc.Reverse ? arc.Edge.Length : 0, arc.Reverse ? 0 : arc.Edge.Length, arc.Reverse);
            var last = goalAt[end];
            Segment(path, last.entry.Edge, last.reverse ? last.entry.Edge.Length : 0, last.entry.S, last.reverse);
            return path;
        }

        private double Heuristic(int n, double x, double z) => PoliceDispatch.Dist(nodes[n].X, nodes[n].Z, x, z);

        private static void Segment(RoadPath path, TrafficEdge edge, double from, double to, bool reverse)
        {
            double length = Math.Abs(to - from);
            int steps = Math.Max(1, (int)Math.Ceiling(length / Spacing));
            for (int i = 0; i <= steps; i++)
            {
                double s = from + (to - from) * i / steps;
                var p = TrafficGraph.SampleArc(edge, s);
                path.Add(p);
            }
            if (reverse) path.WrongWay += length;
        }
    }
}
