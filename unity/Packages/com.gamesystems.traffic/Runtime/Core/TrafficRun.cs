using System;
using System.Collections.Generic;
using System.Linq;

namespace GameSystems.Traffic
{
    /// <summary>The traffic report of one run: OpenCity tools/real-traffic-sim.mjs's counts plus the conflict count and a stuck-car monitor.</summary>
    public sealed class TrafficRunReport
    {
        public double Seconds;
        public long Seed;
        public readonly Dictionary<string, int> Entries = new Dictionary<string, int> { ["signal"] = 0, ["stop"] = 0, ["yield"] = 0 };
        public int RedLight, RolledStop, StoppedAtStop, TurnOk, TurnBad, MaxCars, Conflicts;
        public readonly Dictionary<string, int> LanesUsed = new Dictionary<string, int>();
        public readonly HashSet<string> CarsSeen = new HashSet<string>();
        public readonly List<double> MinSpeedBeforeStop = new List<double>();
        public TrafficStats Stats;
        /// <summary>Cars that moved less than <see cref="TrafficRunOptions.StuckMetres"/> in <see cref="TrafficRunOptions.StuckSeconds"/> while nothing held them (distinct car ids).</summary>
        public readonly List<string> StuckCars = new List<string>();
        /// <summary>Longest time (s) any ordinary civilian car went without moving more than a metre, while it was on a lane or in a junction.</summary>
        public double LongestStandstill;
        public int Steps;
    }

    public sealed class TrafficRunOptions
    {
        public LaneGraph Graph;
        public double Seconds = 240;
        public long Seed = 7;
        public double ObserverX, ObserverZ;
        public Quality Quality = Quality.Medium;
        /// <summary>Scales the quality's car cap (HIGH 26 x 35/26 = 35 cars). 1 is the browser build.</summary>
        public double Density = 1;
        /// <summary>The adapter's "visible" radius: cars closer than this to the observer count as in view (real-traffic-sim.mjs: 60).</summary>
        public double VisibleRadius = 60;
        public double StepsPerSecond = 20;
        public string SignalControl = "actuated";
        public bool TrackStuck = true;
        public double StuckSeconds = 180, StuckMetres = 2;
        /// <summary>Called after every scheduler tick, with the step index (0-based) and the simulated time.</summary>
        public Action<TrafficSystem, int, double> OnStep;
        /// <summary>Kinematic bicycle bodies (<see cref="TrafficSystemOptions.Bicycle"/>).</summary>
        public bool Bicycle;
        /// <summary>Permitted lefts on the through green (<see cref="TrafficSystemOptions.PermittedLefts"/>).</summary>
        public bool PermittedLefts;
        /// <summary>The highest opposite-approach limit a permitted left turns across (<see cref="TrafficSystemOptions.PermittedMaxLimit"/>).</summary>
        public double PermittedMaxLimit = 13.5;
        /// <summary>The player's vehicle's top speed and acceleration a permitted left times it with (<see cref="TrafficSystemOptions.PlayerTop"/>).</summary>
        public double PlayerTop = TrafficSystem.DefaultPlayerTop, PlayerAccel = TrafficSystem.DefaultPlayerAccel;
    }

    /// <summary>
    /// real-traffic-sim.mjs as a library: a headless traffic run on a lane graph with an observer that stays put. Cars spawn in the ring round
    /// the observer, drive their routes and obey every junction's control; the run counts junction entries by control kind, red-light and
    /// stop-sign violations, the lane held for each turn, the lanes used per class, junction conflicts (a car entering while another car was
    /// inside on a crossing or merging path) and cars that never got anywhere. The scheduler runs on a fixed clock (the time budget never cuts a
    /// tick), so the run is deterministic for a seed. Goldens: the scenario runs of GameSystems.Traffic.Tests.
    /// </summary>
    public static class TrafficRun
    {
        /// <summary>real-traffic-sim.mjs's random: a 32-bit LCG.</summary>
        public static Func<double> Lcg(long seed)
        {
            uint s = (uint)seed;
            return () =>
            {
                s = unchecked(s * 1664525u + 1013904223u);
                return s / 4294967296.0;
            };
        }

        private sealed class NearAdapter : TrafficAdapter
        {
            private readonly double x, z, radius;
            public NearAdapter(double x, double z, double radius) { this.x = x; this.z = z; this.radius = radius; }
            public override bool? Visible(TrafficPose pose) => JsMath.Hypot(pose.X - x, pose.Z - z) < radius;
        }

        private struct Track { public double X, Z, Since; public bool Flagged; }

        public static TrafficRunReport Run(TrafficRunOptions o)
        {
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = o.Graph, Scheduler = scheduler, Random = Lcg(o.Seed), ParallelSpacing = 0, GroupedJunctions = true,
                SignalControl = o.SignalControl, Adapter = new NearAdapter(o.ObserverX, o.ObserverZ, o.VisibleRadius), Bicycle = o.Bicycle, PermittedLefts = o.PermittedLefts, PermittedMaxLimit = o.PermittedMaxLimit, PlayerTop = o.PlayerTop, PlayerAccel = o.PlayerAccel,
            });
            traffic.SetQuality(o.Quality);
            var report = new TrafficRunReport { Seconds = o.Seconds, Seed = o.Seed };
            var net = traffic.Network;
            var context = new SchedulerContext { Active = true, ObserverX = o.ObserverX, ObserverZ = o.ObserverZ, Ambient = true, Density = o.Density };
            var last = new Dictionary<string, string>();
            var approachSpeed = new Dictionary<string, double>();
            var tracks = new Dictionary<string, Track>();
            var inside = new Dictionary<string, List<TrafficCar>>();
            var cars = new List<TrafficCar>();
            long steps = (long)(o.Seconds * o.StepsPerSecond);
            for (int step = 0; step <= steps; step++)
            {
                double now = step / o.StepsPerSecond;
                scheduler.Tick(now, context);
                o.OnStep?.Invoke(traffic, step, now);
                cars.Clear();
                foreach (var list in inside.Values) list.Clear();
                foreach (var car in traffic.Cars)
                {
                    cars.Add(car);
                    var edge = net.Edge(car.Edge);
                    if (edge.IsConnector)
                    {
                        if (!inside.TryGetValue(edge.Intersection, out var list)) inside[edge.Intersection] = list = new List<TrafficCar>();
                        list.Add(car);
                    }
                }
                int live = 0;
                foreach (var car in cars)
                {
                    live++;
                    report.CarsSeen.Add(car.Id);
                    var edge = net.Edge(car.Edge);
                    last.TryGetValue(car.Id, out string before);
                    if (edge.IsLane)
                    {
                        double room = edge.Length - car.S;
                        if (room < 7) approachSpeed[car.Id] = JsMath.Min(approachSpeed.TryGetValue(car.Id, out double slot) ? slot : double.PositiveInfinity, car.Speed);
                        string key = (edge.Class ?? "undefined") + ":" + (edge.LaneIndex.HasValue ? edge.LaneIndex.Value.ToString() : "undefined") + "/" + (edge.Lanes.HasValue ? edge.Lanes.Value.ToString() : "undefined");
                        if (car.S < 1 && before != edge.Id) report.LanesUsed[key] = (report.LanesUsed.TryGetValue(key, out int count) ? count : 0) + 1;
                    }
                    if (edge.IsConnector && before != edge.Id && car.Route[0] == edge.Id)
                    {
                        var inter = net.Intersections.Get(edge.Intersection);
                        report.Entries[inter.Mode]++;
                        if (inter.Mode == "signal")
                        {
                            var phase = traffic.Phase(inter.Id).Value;
                            double? since = traffic.SinceGreen(inter.Id, edge.Group);
                            bool was = since != null && since.Value <= 2.4;
                            // a permitted left turns on its axis's through green (where its approach permits lefts)
                            bool permitted = phase.Green != null && traffic.PermitsLeft(edge) && SignalFaces.IsLeftOf(edge.Group, phase.Green, out _);
                            if (phase.Green != edge.Group && !permitted && !was && car.Role == "civilian") report.RedLight++;
                        }
                        else if (inter.Mode == "stop")
                        {
                            double slow = approachSpeed.TryGetValue(car.Id, out double v) ? v : 99;
                            report.MinSpeedBeforeStop.Add(slow);
                            if (slow > 1.5) report.RolledStop++; else report.StoppedAtStop++;
                        }
                        var incoming = net.Edge(edge.Incoming);
                        if ((edge.Turn == "left" && edge.FromLane != 0) || (edge.Turn == "right" && !(edge.FromLane.HasValue && incoming.Lanes.HasValue && edge.FromLane.Value == incoming.Lanes.Value - 1) && incoming.Lanes > 1)) report.TurnBad++;
                        else report.TurnOk++;
                        approachSpeed.Remove(car.Id);
                        if (inside.TryGetValue(edge.Intersection, out var others))
                        {
                            foreach (var other in others)
                            {
                                if (other == car || other.Edge == edge.Id) continue;
                                var oe = net.Edge(other.Edge);
                                if (oe.Outgoing == edge.Outgoing || TrafficSystem.EdgesCross(oe, edge)) { report.Conflicts++; break; }
                            }
                        }
                    }
                    last[car.Id] = edge.Id;
                    if (o.TrackStuck && car.Role == "civilian") Watch(o, report, tracks, car, now);
                }
                report.MaxCars = Math.Max(report.MaxCars, live);
                report.Steps = step + 1;
            }
            report.Stats = traffic.Stats();
            traffic.Dispose();
            scheduler.Dispose();
            return report;
        }

        private static void Watch(TrafficRunOptions o, TrafficRunReport report, Dictionary<string, Track> tracks, TrafficCar car, double now)
        {
            var p = car.Pose;
            if (!tracks.TryGetValue(car.Id, out var t)) { tracks[car.Id] = new Track { X = p.X, Z = p.Z, Since = now }; return; }
            if (JsMath.Hypot(p.X - t.X, p.Z - t.Z) > 1) { tracks[car.Id] = new Track { X = p.X, Z = p.Z, Since = now }; return; }
            double still = now - t.Since;
            if (still > report.LongestStandstill) report.LongestStandstill = still;
            if (!t.Flagged && still >= o.StuckSeconds && JsMath.Hypot(p.X - t.X, p.Z - t.Z) <= o.StuckMetres)
            {
                t.Flagged = true;
                tracks[car.Id] = t;
                report.StuckCars.Add(car.Id);
            }
        }
    }
}
