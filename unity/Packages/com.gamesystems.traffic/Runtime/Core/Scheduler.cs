using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace GameSystems.Traffic
{
    public enum SimulationBand { Near, Visible, Far }

    /// <summary>What the scheduler passes every task: whether the world runs, where the observer is, ambient spawning and density.</summary>
    public sealed class SchedulerContext
    {
        public bool Active = true;
        public double ObserverX, ObserverZ;
        public bool Ambient = true;
        public double Density = 1;
    }

    /// <summary>A uniform-grid spatial hash over the ground plane (scheduler/index.js createSpatialHash), with the JS iteration order.</summary>
    public sealed class SpatialHash<T> where T : class
    {
        private sealed class Item { public string Id; public double X, Z; public T Value; public (long, long) Key; }

        private readonly double cellSize;
        private readonly Dictionary<(long, long), OrderedMap<string, Item>> cells = new Dictionary<(long, long), OrderedMap<string, Item>>();
        private readonly Dictionary<string, Item> entries = new Dictionary<string, Item>();

        public SpatialHash(double cellSize = 12)
        {
            if (!(cellSize > 0) || double.IsInfinity(cellSize)) throw new ArgumentOutOfRangeException(nameof(cellSize), "Invalid spatial cell size");
            this.cellSize = cellSize;
        }

        private long Cell(double value) => (long)Math.Floor(value / cellSize);

        public bool Remove(string id)
        {
            if (!entries.TryGetValue(id, out Item item)) return false;
            var bucket = cells[item.Key];
            bucket.Delete(id);
            if (bucket.Count == 0) cells.Remove(item.Key);
            return entries.Remove(id);
        }

        public void Set(string id, double x, double z, T value)
        {
            if (double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(z) || double.IsInfinity(z)) throw new ArgumentOutOfRangeException(nameof(x), "Invalid spatial position");
            var key = (Cell(x), Cell(z));
            if (entries.TryGetValue(id, out Item previous) && previous.Key == key)
            {
                previous.X = x; previous.Z = z; previous.Value = value;
                return;
            }
            Remove(id);
            var item = new Item { Id = id, X = x, Z = z, Value = value, Key = key };
            if (!cells.TryGetValue(key, out var bucket)) cells[key] = bucket = new OrderedMap<string, Item>();
            bucket.Set(id, item);
            entries[id] = item;
        }

        /// <summary>Every value within <paramref name="radius"/> that <paramref name="accept"/> takes, appended to <paramref name="output"/> (cells by x then z, each in insertion order).</summary>
        public List<T> Query(double x, double z, double radius, Func<T, string, bool> accept = null, List<T> output = null)
        {
            if (double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(z) || double.IsInfinity(z) || double.IsNaN(radius) || double.IsInfinity(radius) || radius < 0)
                throw new ArgumentOutOfRangeException(nameof(radius), "Invalid spatial query");
            output ??= new List<T>();
            double squared = radius * radius;
            for (long cx = Cell(x - radius); cx <= Cell(x + radius); cx++)
            {
                for (long cz = Cell(z - radius); cz <= Cell(z + radius); cz++)
                {
                    if (!cells.TryGetValue((cx, cz), out var bucket)) continue;
                    foreach (Item item in bucket.Values)
                    {
                        if ((item.X - x) * (item.X - x) + (item.Z - z) * (item.Z - z) <= squared && (accept == null || accept(item.Value, item.Id))) output.Add(item.Value);
                    }
                }
            }
            return output;
        }

        /// <summary>Every value <paramref name="accept"/> takes, wherever it is, appended to <paramref name="output"/> (one pass over the entries).</summary>
        public List<T> All(Func<T, string, bool> accept, List<T> output = null)
        {
            output ??= new List<T>();
            foreach (var item in entries.Values)
                if (accept == null || accept(item.Value, item.Id)) output.Add(item.Value);
            return output;
        }

        public void Clear() { cells.Clear(); entries.Clear(); }
        public int Size => entries.Count;
    }

    /// <summary>Route requests serviced a few per tick, highest priority first (scheduler/index.js createPathBudget).</summary>
    public sealed class PathBudget
    {
        private sealed class Job { public string Id; public Func<List<string>> Solve; public Action<List<string>> Complete; public int Priority; }

        private readonly OrderedMap<string, Job> jobs = new OrderedMap<string, Job>();
        private int serviced;

        public bool Request(string id, Func<List<string>> solve, Action<List<string>> complete, int priority = 0)
        {
            if (jobs.ContainsKey(id)) return false;
            jobs.Set(id, new Job { Id = id, Solve = solve, Complete = complete, Priority = priority });
            return true;
        }

        public bool Cancel(string id) => jobs.Delete(id);

        public int Drain(int limit, Func<bool> canRun = null)
        {
            if (jobs.Count == 0 || limit <= 0) return 0;
            var ordered = jobs.Snapshot();
            JsMath.StableSort(ordered, (a, b) => b.Priority - a.Priority);
            int count = 0;
            foreach (var job in ordered)
            {
                if (count >= limit || (canRun != null && !canRun())) break;
                if (jobs.Get(job.Id) != job) continue;
                jobs.Delete(job.Id);
                count++;
                serviced++;
                job.Complete(job.Solve());
            }
            return count;
        }

        public void Clear() => jobs.Clear();
        public int Pending => jobs.Count;
        public int Serviced => serviced;
    }

    /// <summary>
    /// Port of OpenCity src/systems/scheduler/index.js: tasks at their own rates under a per-tick time budget, the spatial hash and the
    /// path budget. A due task runs to completion; the budget only limits when new ones start. Pass a fixed <c>clock</c> (() => 0) for a
    /// deterministic run: then every due task runs and the path budget is limited by count only.
    /// </summary>
    public sealed class SimulationScheduler
    {
        public delegate double RateFunction(SchedulerContext context, Quality quality);
        public delegate void UpdateFunction(double dt, double now, SchedulerContext context, Quality quality);

        private sealed class Job
        {
            public RateFunction Rate;
            public UpdateFunction Update;
            public double MaxDt, Next = double.NegativeInfinity, Ms, MaxMs;
            public double? Last;
            public int Calls;
        }

        private static readonly Dictionary<Quality, (double ms, int paths)> Budgets = new Dictionary<Quality, (double, int)>
        {
            [Quality.Minimal] = (0.6, 2), [Quality.Low] = (1, 3), [Quality.Medium] = (1.5, 4), [Quality.High] = (2, 6),
        };

        public readonly SpatialHash<SpatialAgent> Spatial = new SpatialHash<SpatialAgent>();
        public readonly PathBudget Paths = new PathBudget();
        private readonly OrderedMap<string, Job> jobs = new OrderedMap<string, Job>();
        private readonly Func<double> clock;
        private Quality quality = Quality.Medium;
        private int ticks;
        private double pathMs, lastMs;

        public SimulationScheduler(Func<double> clock = null)
        {
            if (clock == null)
            {
                var watch = Stopwatch.StartNew();
                clock = () => watch.Elapsed.TotalMilliseconds;
            }
            this.clock = clock;
        }

        public static SimulationBand Band(double distance, bool visible, double near, double far)
        {
            if (distance <= near) return SimulationBand.Near;
            return visible && distance <= far ? SimulationBand.Visible : SimulationBand.Far;
        }

        public Action Register(string id, RateFunction rate, UpdateFunction update, double maxDt = 0.25)
        {
            if (jobs.ContainsKey(id)) throw new InvalidOperationException($"Duplicate simulation task: {id}");
            jobs.Set(id, new Job { Rate = rate, Update = update, MaxDt = maxDt });
            return () => jobs.Delete(id);
        }

        public void Invalidate(string id)
        {
            if (jobs.TryGetValue(id, out Job job)) job.Next = double.NegativeInfinity;
        }

        public Quality Quality => quality;

        public void SetQuality(Quality tier)
        {
            quality = tier;
            foreach (var job in jobs.Values) job.Next = double.NegativeInfinity;
        }

        public int Tick(double now, SchedulerContext context)
        {
            double start = clock();
            var budget = Budgets[quality];
            var due = new List<(Job job, double hz)>();
            foreach (var job in jobs.Snapshot())
            {
                double hz = job.Rate(context, quality);
                if (!(hz > 0)) { job.Last = null; job.Next = double.NegativeInfinity; continue; }
                if (now + 1e-8 >= job.Next) due.Add((job, hz));
            }
            JsMath.StableSort(due, (a, b) => JsMath.SortSign(a.job.Next - b.job.Next));
            int ran = 0;
            bool InBudget() => clock() - start < budget.ms;
            foreach (var (job, hz) in due)
            {
                if (ran > 0 && !InBudget()) break;
                double period = 1 / hz;
                double dt = job.Last == null ? 0 : JsMath.Min(job.MaxDt, JsMath.Max(0, now - job.Last.Value));
                job.Last = now;
                job.Next = JsMath.Max(now, job.Next + period);
                if (job.Next <= now + 1e-8) job.Next = now + period;
                double before = clock();
                job.Update(dt, now, context, quality);
                double ms = clock() - before;
                job.Calls++;
                job.Ms += ms;
                job.MaxMs = JsMath.Max(job.MaxMs, ms);
                ran++;
            }
            double beforePaths = clock();
            int pathStart = Paths.Serviced;
            // One path can make progress even when simulation jobs exhaust the budget.
            int solved = Paths.Drain(budget.paths, () => Paths.Pending > 0 && (InBudget() || Paths.Serviced == pathStart));
            pathMs += clock() - beforePaths;
            lastMs = clock() - start;
            if (ran > 0 || solved > 0) ticks++;
            return ran + solved;
        }

        public int Ticks => ticks;
        public double LastMs => lastMs;
        public double PathMs => pathMs;

        public void Dispose() { jobs.Clear(); Paths.Clear(); Spatial.Clear(); }
    }
}
