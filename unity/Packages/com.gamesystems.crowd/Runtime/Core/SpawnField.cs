using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>
    /// The people a spawn must keep clear of, for one observer and ring: per walk edge, how many stand within the ring's outer
    /// radius (population/index.js selectPersonSpawn's <c>occupied</c>), and a 4 m grid for the 2.4 m gap test. Build it once,
    /// then <see cref="Select"/> any number of spawns, telling it who moved (<see cref="Remove"/> / <see cref="Add"/>) in
    /// between, as a seeding pass or a multi-spawn refill does.
    /// <para>
    /// <see cref="Select"/> returns the JS's pick with the JS's random calls, without its full scan: the JS walks every edge in
    /// order, calls random() once per edge in reach, and keeps the first candidate with the lowest score (people on the line
    /// times the outer radius, plus how far the range is from the preferred one, plus that random). Here the random calls are
    /// made in the same order, each edge gets a lower bound on its candidates' scores, and edges are tried cheapest bound first
    /// until no bound can beat the best pick; a tie goes to the earlier edge and step, as the JS's strict comparison does.
    /// </para>
    /// </summary>
    public sealed class SpawnField
    {
        private const double GapCell = 4;
        private const double Gap = 2.4;
        /// <summary>Slack on the score bounds, far above the rounding of a range (about 1e-13 m).</summary>
        private const double Slack = 1e-7;

        private readonly Dictionary<int, int> occupied = new Dictionary<int, int>();
        private readonly Dictionary<long, List<CrowdActor>> cells = new Dictionary<long, List<CrowdActor>>();
        private readonly Dictionary<CrowdActor, (long cell, int edge)> members = new Dictionary<CrowdActor, (long, int)>();
        private readonly List<List<CrowdActor>> spare = new List<List<CrowdActor>>();
        private readonly List<Candidate> candidates = new List<Candidate>(512);
        private static readonly Comparison<Candidate> ByBound = (a, b) => a.Bound != b.Bound ? a.Bound.CompareTo(b.Bound) : a.Order.CompareTo(b.Order);

        private struct Candidate
        {
            public double Bound, Variation;
            public int Order, Taken;
            public WalkLink Edge;
        }

        public double ObserverX { get; private set; }
        public double ObserverZ { get; private set; }
        public double Outer { get; private set; }
        public int Count => members.Count;

        /// <summary>Starts over with <paramref name="actors"/> (the JS's <c>actors</c> list) around an observer and outer radius.</summary>
        public void Build(IReadOnlyList<CrowdActor> actors, double ox, double oz, double outer)
        {
            occupied.Clear();
            foreach (var list in cells.Values) { list.Clear(); spare.Add(list); }
            cells.Clear();
            members.Clear();
            ObserverX = ox; ObserverZ = oz; Outer = outer;
            for (int i = 0; i < actors.Count; i++) Add(actors[i]);
        }

        /// <summary>Counts a person at their current position and edge.</summary>
        public void Add(CrowdActor actor)
        {
            if (members.ContainsKey(actor)) Remove(actor);
            int edge = -1;
            if (actor.Edge != null && WalkGraph.Flat(actor.X, actor.Z, ObserverX, ObserverZ) <= Outer)
            {
                edge = actor.Edge.Edge;
                occupied.TryGetValue(edge, out int count);
                occupied[edge] = count + 1;
            }
            long key = Key(Cell(actor.X), Cell(actor.Z));
            if (!cells.TryGetValue(key, out var bucket))
            {
                if (spare.Count > 0) { bucket = spare[spare.Count - 1]; spare.RemoveAt(spare.Count - 1); }
                else bucket = new List<CrowdActor>(4);
                cells[key] = bucket;
            }
            bucket.Add(actor);
            members[actor] = (key, edge);
        }

        /// <summary>Forgets a person (before they are moved or recycled).</summary>
        public void Remove(CrowdActor actor)
        {
            if (!members.TryGetValue(actor, out var entry)) return;
            members.Remove(actor);
            if (entry.edge >= 0)
            {
                int count = occupied[entry.edge] - 1;
                if (count > 0) occupied[entry.edge] = count;
                else occupied.Remove(entry.edge);
            }
            if (cells.TryGetValue(entry.cell, out var bucket))
            {
                bucket.Remove(actor);
                if (bucket.Count == 0) { cells.Remove(entry.cell); spare.Add(bucket); }
            }
        }

        /// <summary>Whether anyone but <paramref name="except"/> stands within <paramref name="radius"/> (flat, at most 4 m) of (x, z).</summary>
        public bool AnyWithin(double x, double z, double radius, CrowdActor except = null)
        {
            int x0 = Cell(x - radius), x1 = Cell(x + radius), z0 = Cell(z - radius), z1 = Cell(z + radius);
            for (int cx = x0; cx <= x1; cx++)
            {
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!cells.TryGetValue(Key(cx, cz), out var bucket)) continue;
                    foreach (var actor in bucket)
                        if (actor != except && !(WalkGraph.Flat(actor.X, actor.Z, x, z) > radius)) return true;
                }
            }
            return false;
        }

        /// <summary>The people counted on a walk edge (by <see cref="WalkLink.Edge"/>).</summary>
        public int Taken(int edge) => occupied.TryGetValue(edge, out int count) ? count : 0;

        /// <summary>selectPersonSpawn's pick for this field's observer and outer radius (see the class remarks).</summary>
        public SpawnPick? Select(List<WalkLink> walks, double inner, double preferred, Func<double, double, double, bool> visible,
            Func<double, double, double, bool> eligible, Func<double> random)
        {
            double ox = ObserverX, oz = ObserverZ, outer = Outer;
            candidates.Clear();
            for (int e = 0; e < walks.Count; e++)
            {
                WalkLink edge = walks[e];
                WalkNode from = edge.From, to = edge.To;
                double length = edge.Length;
                if (Math.Abs(from.X - ox) > outer + length || Math.Abs(from.Z - oz) > outer + length) continue;
                double variation = random();
                // The samples lie on the segment, so their ranges lie in [nearest, farthest].
                double nearest = SegmentDistance(ox, oz, from, to, length);
                double farthest = JsMath.Max(WalkGraph.Flat(from.X, from.Z, ox, oz), WalkGraph.Flat(to.X, to.Z, ox, oz));
                if (farthest < inner - Slack || nearest > outer + Slack) continue;
                double off = preferred < nearest ? nearest - preferred : preferred > farthest ? preferred - farthest : 0;
                int taken = Taken(edge.Edge);
                candidates.Add(new Candidate { Bound = taken * outer + off + variation - Slack, Variation = variation, Order = e, Taken = taken, Edge = edge });
            }
            candidates.Sort(ByBound);
            SpawnPick? best = null;
            double bestScore = double.PositiveInfinity;
            long bestOrder = long.MaxValue;
            foreach (var c in candidates)
            {
                if (c.Bound > bestScore) break;
                WalkLink edge = c.Edge;
                WalkNode from = edge.From, to = edge.To;
                double steps = Math.Ceiling(edge.Length / 4);
                for (int i = 0; i < steps; i++)
                {
                    double t = (i + 0.2 + c.Variation * 0.6) / steps;
                    double px = from.X + (to.X - from.X) * t, py = from.Y, pz = from.Z + (to.Z - from.Z) * t;
                    double range = WalkGraph.Flat(px, pz, ox, oz);
                    double score = c.Taken * outer + Math.Abs(range - preferred) + c.Variation;
                    long order = ((long)c.Order << 20) + i;
                    if (score > bestScore || score == bestScore && order >= bestOrder) continue;
                    if (!Population.CanSpawnPerson(range, false, double.PositiveInfinity, inner, outer) || eligible != null && !eligible(px, py, pz)) continue;
                    bool seen = visible != null && visible(px, py, pz);
                    if (seen || Crowded(px, pz)) continue;
                    best = new SpawnPick { Edge = edge, X = px, Y = py, Z = pz };
                    bestScore = score;
                    bestOrder = order;
                }
            }
            return best;
        }

        /// <summary>The JS gap test: someone stands closer than 2.4 m.</summary>
        private bool Crowded(double x, double z)
        {
            int x0 = Cell(x - Gap), x1 = Cell(x + Gap), z0 = Cell(z - Gap), z1 = Cell(z + Gap);
            for (int cx = x0; cx <= x1; cx++)
            {
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!cells.TryGetValue(Key(cx, cz), out var bucket)) continue;
                    foreach (var actor in bucket)
                        if (WalkGraph.Flat(actor.X, actor.Z, x, z) < Gap) return true;
                }
            }
            return false;
        }

        private static double SegmentDistance(double x, double z, WalkNode from, WalkNode to, double length)
        {
            double dx = to.X - from.X, dz = to.Z - from.Z;
            double t = ((x - from.X) * dx + (z - from.Z) * dz) / (length * length);
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            return WalkGraph.Flat(from.X + dx * t, from.Z + dz * t, x, z);
        }

        private static int Cell(double v) => (int)Math.Floor(v / GapCell);
        private static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
    }
}
