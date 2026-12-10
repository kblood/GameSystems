using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>A spawn point on a walk line and the edge it lies on.</summary>
    public struct SpawnPick
    {
        public WalkLink Edge;
        public double X, Y, Z;
    }

    /// <summary>Port of the pure parts of OpenCity src/systems/population/index.js: spawning, itineraries, escape paths, recycling.</summary>
    public static class Population
    {
        /// <summary>canSpawnPerson: in the ring, out of view and 2.4 m from everyone.</summary>
        public static bool CanSpawnPerson(double distance, bool visible, double gap, double inner, double outer) =>
            distance >= inner && distance <= outer && !visible && gap >= 2.4;

        [ThreadStatic] private static SpawnField scratch;

        /// <summary>
        /// selectPersonSpawn(walks, actors, observer, { inner, outer, preferred, visible, eligible, random }): the walk point in the
        /// ring nearest the preferred range, on the least used line, out of view and 2.4 m from everyone. Same pick and the same
        /// <paramref name="random"/> calls as the JS; see <see cref="SpawnField"/> for how it avoids the JS's full scan.
        /// </summary>
        public static SpawnPick? SelectPersonSpawn(List<WalkLink> walks, IReadOnlyList<CrowdActor> actors, double ox, double oz,
            double inner, double outer, double preferred, Func<double, double, double, bool> visible, Func<double, double, double, bool> eligible,
            Func<double> random)
        {
            scratch ??= new SpawnField();
            scratch.Build(actors, ox, oz, outer);
            return scratch.Select(walks, inner, preferred, visible, eligible, random);
        }

        private struct Step
        {
            public WalkNode Corner;
            public int Parent;
            public WalkLink Link;
            public int Depth;
        }

        [ThreadStatic] private static List<Step> queue;
        [ThreadStatic] private static HashSet<WalkNode> visited;
        [ThreadStatic] private static List<int> options;

        /// <summary>
        /// itinerary(start, previous, random, { center, radius }): a breadth-first walk of up to four links; a destination at least
        /// two links away, inside the radius of the centre when one is given and any qualifies. <paramref name="random"/> is called
        /// once, as in the JS.
        /// </summary>
        public static void Itinerary(WalkNode start, WalkNode previous, Func<double> random, bool hasCenter, double cx, double cz, double radius, List<WalkLink> path)
        {
            queue ??= new List<Step>(256);
            visited ??= new HashSet<WalkNode>();
            options ??= new List<int>(256);
            queue.Clear(); visited.Clear(); options.Clear();
            path.Clear();
            queue.Add(new Step { Corner = start, Parent = -1 });
            visited.Add(start);
            bool other = false;
            foreach (var link in start.Links) if (link.To != previous) { other = true; break; }
            if (other && previous != null) visited.Add(previous);
            for (int q = 0; q < queue.Count; q++)
            {
                var step = queue[q];
                if (step.Depth >= 4) continue;
                foreach (var link in step.Corner.Links)
                {
                    if (visited.Contains(link.To)) continue;
                    visited.Add(link.To);
                    queue.Add(new Step { Corner = link.To, Parent = q, Link = link, Depth = step.Depth + 1 });
                }
            }
            if (hasCenter)
            {
                for (int q = 0; q < queue.Count; q++)
                {
                    if (queue[q].Depth < 2) continue;
                    bool inside = true;
                    for (int s = q; s > 0 && inside; s = queue[s].Parent)
                        if (WalkGraph.Flat(queue[s].Link.To.X, queue[s].Link.To.Z, cx, cz) > radius) inside = false;
                    if (inside) options.Add(q);
                }
            }
            if (options.Count == 0) for (int q = 0; q < queue.Count; q++) if (queue[q].Depth >= 2) options.Add(q);
            if (options.Count == 0) for (int q = 1; q < queue.Count; q++) options.Add(q);
            double roll = random();
            if (options.Count == 0) return;
            int pick = options[(int)Math.Floor(roll * options.Count)];
            for (int s = pick; s > 0; s = queue[s].Parent) path.Add(queue[s].Link);
            path.Reverse();
        }

        /// <summary>escapePath(start, danger, maxLinks): the corner (crossings excluded) that best trades distance from danger for path cost.</summary>
        public static void EscapePath(WalkNode start, double dx, double dz, List<WalkLink> path, int maxLinks = 4)
        {
            var steps = new List<(WalkNode corner, int parent, WalkLink link, int depth, double cost)> { (start, -1, null, 0, 0) };
            var seen = new HashSet<WalkNode> { start };
            int best = 0;
            double score = WalkGraph.Flat(start.X, start.Z, dx, dz);
            for (int i = 0; i < steps.Count; i++)
            {
                var (corner, _, _, depth, cost) = steps[i];
                if (depth >= maxLinks) continue;
                foreach (var link in corner.Links)
                {
                    if (link.IsCrossing || seen.Contains(link.To)) continue;
                    seen.Add(link.To);
                    double nextCost = cost + link.Length;
                    steps.Add((link.To, i, link, depth + 1, nextCost));
                    double nextScore = WalkGraph.Flat(link.To.X, link.To.Z, dx, dz) - nextCost * 0.45;
                    if (nextScore > score) { best = steps.Count - 1; score = nextScore; }
                }
            }
            path.Clear();
            for (int s = best; s > 0; s = steps[s].parent) path.Add(steps[s].link);
            path.Reverse();
        }

        /// <summary>pinnedPerson(actor, now): protected, crossing or busy with something that must finish.</summary>
        public static bool PinnedPerson(CrowdActor actor, double now) =>
            actor.Protected || actor.OnCrossing || actor.ReportUntil > now || actor.FleeUntil > now || actor.FightUntil > now;

        /// <summary>recyclablePerson(actor, observer, far, now).</summary>
        public static bool RecyclablePerson(CrowdActor actor, double ox, double oz, double far, double now) =>
            !PinnedPerson(actor, now) && (actor.Expired || !actor.Dead && WalkGraph.Flat(actor.X, actor.Z, ox, oz) >= far + 0.75);
    }
}
