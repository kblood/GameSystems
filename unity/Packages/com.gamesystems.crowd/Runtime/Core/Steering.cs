using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>
    /// The parts of GameSystems extensions/ai/steering.js a civilian walker uses (MOVE_DEFAULTS, pushToward, finishVelocity and
    /// stand) with the player inactive and no navmesh, as pedestrians.js calls them. The JS sums separation and sidestep over
    /// every simulated agent in order; only agents closer than <see cref="AvoidLookahead"/> contribute, so a grid lookup sorted
    /// back into that order gives the same sums bit for bit.
    /// </summary>
    public static class Steering
    {
        public const double Separation = 0.7;
        public const double SeparationGain = 1.6;
        public const double AvoidLookahead = 1.0;

        /// <summary>stand(agent).</summary>
        public static void Stand(CrowdActor agent)
        {
            agent.VelX = 0; agent.VelZ = 0; agent.IntentSpeed = 0; agent.IntentMoving = false;
        }

        /// <summary>pushToward(agent, ctx, target, speed).</summary>
        public static void PushToward(CrowdActor agent, NeighbourGrid ctx, double tx, double tz, double speed)
        {
            double dx = tx - agent.X, dz = tz - agent.Z, d = JsMath.Hypot(dx, dz);
            if (d < 1e-4) { Stand(agent); return; }
            FinishVelocity(agent, ctx, dx / d * speed, dz / d * speed, speed);
        }

        /// <summary>finishVelocity(agent, ctx, vx, vz, maxSpeed) with ctx.player inactive and ctx.nav null.</summary>
        public static void FinishVelocity(CrowdActor agent, NeighbourGrid ctx, double vx, double vz, double maxSpeed)
        {
            double sx = 0, sz = 0;
            var others = ctx.Around(agent);
            for (int i = 0; i < others.Count; i++)
            {
                CrowdActor other = others[i];
                if (other == agent || other.Dead) continue;
                double ax = agent.X - other.X, az = agent.Z - other.Z, d = JsMath.Hypot(ax, az);
                double r = (Separation + Separation) * 0.5;
                if (d < r && d > 1e-4) { double k = (r - d) / r * SeparationGain; sx += ax / d * k; sz += az / d * k; }
                else if (d <= 1e-4) sx += agent.Index < other.Index ? 0.5 : -0.5;
                double sp = JsMath.Hypot(vx, vz);
                if (sp > 0.05 && d < AvoidLookahead && d > 1e-4)
                {
                    double ahead = (-ax * vx + -az * vz) / (d * sp);
                    double theirs = other.IntentSpeed;
                    if (ahead > 0.8 && theirs < sp * 0.7)
                    {
                        double side = agent.Index < other.Index ? 1 : -1;
                        sx += vz / sp * 0.5 * side;
                        sz -= vx / sp * 0.5 * side;
                    }
                }
            }
            vx += sx * JsMath.Max(0.3, maxSpeed);
            vz += sz * JsMath.Max(0.3, maxSpeed);
            double speed = JsMath.Hypot(vx, vz), cap = maxSpeed * 1.15;
            if (speed > cap) { vx *= cap / speed; vz *= cap / speed; }
            agent.VelX = vx; agent.VelZ = vz;
            agent.IntentSpeed = JsMath.Hypot(vx, vz);
            agent.IntentMoving = agent.IntentSpeed > 0.02;
        }

        /// <summary>stepBody(position, intent, dt) without a navmesh: moves by the intent's velocity. Returns the distance moved.</summary>
        public static double StepBody(CrowdActor agent, double dt)
        {
            double vx = agent.VelX * dt, vz = agent.VelZ * dt;
            if (vx == 0 && vz == 0) return 0;
            double nx = agent.X + vx, nz = agent.Z + vz;
            double moved = JsMath.Hypot(nx - agent.X, nz - agent.Z);
            agent.X = nx; agent.Z = nz;
            return moved;
        }
    }

    /// <summary>
    /// The simulated agents (the JS <c>steer.agents</c>, ranked in that order) on a 2 m grid, kept current as they move, so a
    /// steering call visits only the agents within reach, in rank order.
    /// </summary>
    public sealed class NeighbourGrid
    {
        private const double Cell = 2;
        private readonly Dictionary<long, List<CrowdActor>> cells = new Dictionary<long, List<CrowdActor>>();
        private readonly List<CrowdActor> found = new List<CrowdActor>(32);
        private readonly List<List<CrowdActor>> spare = new List<List<CrowdActor>>();
        private static readonly Comparison<CrowdActor> ByRank = (a, b) => a.Rank.CompareTo(b.Rank);
        public int Count { get; private set; }

        private static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
        private static int CellOf(double v) => (int)Math.Floor(v / Cell);

        /// <summary>Starts a new tick's agent list: <paramref name="ranked"/> in steer.agents order.</summary>
        public void Reset(List<CrowdActor> ranked)
        {
            foreach (var list in cells.Values) { list.Clear(); spare.Add(list); }
            cells.Clear();
            for (int i = 0; i < ranked.Count; i++)
            {
                var actor = ranked[i];
                actor.Rank = i;
                Insert(actor);
            }
            Count = ranked.Count;
        }

        private void Insert(CrowdActor actor)
        {
            actor.CellX = CellOf(actor.X);
            actor.CellZ = CellOf(actor.Z);
            long key = Key(actor.CellX, actor.CellZ);
            if (!cells.TryGetValue(key, out var list))
            {
                if (spare.Count > 0) { list = spare[spare.Count - 1]; spare.RemoveAt(spare.Count - 1); }
                else list = new List<CrowdActor>(4);
                cells[key] = list;
            }
            list.Add(actor);
            actor.InGrid = true;
        }

        /// <summary>Call after an agent in the list moved.</summary>
        public void Moved(CrowdActor actor)
        {
            if (!actor.InGrid) return;
            int cx = CellOf(actor.X), cz = CellOf(actor.Z);
            if (cx == actor.CellX && cz == actor.CellZ) return;
            long key = Key(actor.CellX, actor.CellZ);
            if (cells.TryGetValue(key, out var list))
            {
                list.Remove(actor);
                if (list.Count == 0) { cells.Remove(key); spare.Add(list); }
            }
            Insert(actor);
        }

        public void Remove(CrowdActor actor)
        {
            if (!actor.InGrid) return;
            long key = Key(actor.CellX, actor.CellZ);
            if (cells.TryGetValue(key, out var list))
            {
                list.Remove(actor);
                if (list.Count == 0) { cells.Remove(key); spare.Add(list); }
            }
            actor.InGrid = false;
        }

        /// <summary>The listed agents within the avoidance reach of <paramref name="agent"/> (and maybe a few more), in rank order.</summary>
        public List<CrowdActor> Around(CrowdActor agent)
        {
            found.Clear();
            int x0 = CellOf(agent.X - Steering.AvoidLookahead), x1 = CellOf(agent.X + Steering.AvoidLookahead);
            int z0 = CellOf(agent.Z - Steering.AvoidLookahead), z1 = CellOf(agent.Z + Steering.AvoidLookahead);
            for (int cx = x0; cx <= x1; cx++)
            {
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!cells.TryGetValue(Key(cx, cz), out var list)) continue;
                    for (int i = 0; i < list.Count; i++) found.Add(list[i]);
                }
            }
            if (found.Count > 1) found.Sort(ByRank);
            return found;
        }

        /// <summary>Visits listed agents within <paramref name="radius"/> of (x, z) (flat), in no particular order.</summary>
        public void Query(double x, double z, double radius, List<CrowdActor> output)
        {
            int x0 = CellOf(x - radius), x1 = CellOf(x + radius), z0 = CellOf(z - radius), z1 = CellOf(z + radius);
            for (int cx = x0; cx <= x1; cx++)
            {
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!cells.TryGetValue(Key(cx, cz), out var list)) continue;
                    foreach (var actor in list)
                        if (WalkGraph.Flat(actor.X, actor.Z, x, z) <= radius) output.Add(actor);
                }
            }
        }
    }
}
