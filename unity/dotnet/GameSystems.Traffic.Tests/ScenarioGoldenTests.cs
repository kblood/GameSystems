using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// The traffic system end to end against the JS (generate.mjs runScenario, which is tools/real-traffic-sim.mjs line for line with the
    /// scheduler on a fixed clock): for each seed the ambient real-graph run, the scripted arterial junction run and the legacy-grid run with
    /// lane changes and the scripted API calls. Junction entries and conflicts must match exactly, car states within 1e-6.
    /// </summary>
    public class ScenarioGoldenTests
    {
        private static JsonElement Scenario => Golden.Load("scenario.json");

        public static IEnumerable<string> Runs() => new[]
        {
            "ambient-7", "ambient-1704", "ambient-20261210", "junction-7", "junction-1704", "junction-20261210", "legacy-7", "legacy-1704", "legacy-20261210",
        };

        /// <summary>real-traffic-sim.mjs's random: a 32-bit LCG.</summary>
        private static Func<double> Lcg(long seed)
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
            private readonly double x, z;
            public NearAdapter(double x, double z) { this.x = x; this.z = z; }
            public override bool? Visible(TrafficPose pose) => JsMath.Hypot(pose.X - x, pose.Z - z) < 60;
        }

        private sealed class Report
        {
            public readonly Dictionary<string, int> Entries = new Dictionary<string, int> { ["signal"] = 0, ["stop"] = 0, ["yield"] = 0 };
            public int RedLight, RolledStop, StoppedAtStop, TurnOk, TurnBad, MaxCars, Conflicts;
            public readonly Dictionary<string, int> LanesUsed = new Dictionary<string, int>();
            public readonly HashSet<string> CarsSeen = new HashSet<string>();
            public readonly List<double> MinSpeedBeforeStop = new List<double>();
        }

        private sealed class Result
        {
            public Report Report;
            public TrafficStats Stats;
            public readonly List<object[]> EntryLog = new List<object[]>();
            public readonly List<object[]> ConflictLog = new List<object[]>();
            public readonly List<(int step, List<object[]> cars)> States = new List<(int, List<object[]>)>();
            public readonly List<object[]> ActionLog = new List<object[]>();
        }

        private static string PickCar(TrafficSystem traffic, int n)
        {
            var list = traffic.Cars.Where(car => car.Role == "civilian" && traffic.Network.Edge(car.Edge).IsLane).Select(car => car.Id).ToList();
            JsMath.StableSort(list, string.CompareOrdinal);
            return list.Count > 0 ? list[n % list.Count] : null;
        }

        private static object[] RunAction(TrafficSystem traffic, JsonElement action)
        {
            string op = action.P("op").GetString();
            int n = action.Has("n") ? action.P("n").GetInt32() : 0;
            string id;
            switch (op)
            {
                case "roadblock":
                    {
                        var car = traffic.Spawn(action.P("lane").GetString(), action.P("s").GetDouble(), new SpawnOptions { Role = "roadblock", CloseLane = true, Id = action.P("id").GetString() });
                        return new object[] { "roadblock", car?.Id };
                    }
                case "remove": return new object[] { "remove", action.P("id").GetString(), traffic.Remove(action.P("id").GetString()) };
                case "halt": id = PickCar(traffic, n); return new object[] { "halt", id, id != null && traffic.Halt(id, action.P("seconds").GetDouble()) };
                case "criminal": id = PickCar(traffic, n); return new object[] { "criminal", id, id != null && traffic.SetCriminal(id, new CriminalState()) };
                case "pursuit": id = PickCar(traffic, n); return new object[] { "pursuit", id, id != null && traffic.SetPursuit(id, new PursuitState()) };
                case "stationary": id = PickCar(traffic, n); if (id != null) traffic.MakeStationary(id); return new object[] { "stationary", id };
                case "react": id = PickCar(traffic, n); return new object[] { "react", id, id != null && traffic.React(id, action.P("reaction").GetString(), 9) };
                case "retarget": id = PickCar(traffic, n); if (id != null) traffic.Retarget(id, action.P("lane").GetString()); return new object[] { "retarget", id };
                case "stopAt":
                    {
                        id = PickCar(traffic, n);
                        var car = id != null ? traffic.Get(id) : null;
                        return new object[] { "stopAt", id, car != null && traffic.StopAt(id, car.Edge, JsMath.Min(traffic.Network.Edge(car.Edge).Length - 2, car.S + 20)) };
                    }
                case "release": id = PickCar(traffic, n); return new object[] { "release", id, id != null && traffic.StopAt(id, null) };
                case "clearAhead":
                    {
                        var position = action.P("position");
                        return new object[] { "clearAhead", (double)traffic.ClearAhead(position.P("x").GetDouble(), position.P("z").GetDouble(), action.P("yaw").GetDouble(), action.P("radius").GetDouble()) };
                    }
                case "predict":
                    {
                        id = PickCar(traffic, n);
                        var p = id != null ? traffic.Predict(id, action.P("seconds").GetDouble()) : null;
                        return new object[] { "predict", id, p.HasValue ? new object[] { p.Value.X, p.Value.Z } : null };
                    }
                case "nearest":
                    {
                        var point = action.P("point");
                        return new object[] { "nearest", traffic.NearestLane(point.P("x").GetDouble(), point.P("z").GetDouble())?.Id };
                    }
                case "quality": traffic.SetQuality(Golden.Quality(action.P("tier").GetString())); return new object[] { "quality", action.P("tier").GetString() };
                default: throw new InvalidOperationException("unknown action " + op);
            }
        }

        private static Result Run(JsonElement run, LaneGraph graph)
        {
            int seconds = run.P("seconds").GetInt32();
            double ox = run.P("observer")[0].GetDouble(), oz = run.P("observer")[1].GetDouble();
            bool legacy = run.OptB("legacy");
            Dictionary<string, double> classWeights = null;
            if (run.Has("classWeights")) classWeights = run.P("classWeights").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble());
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = Lcg(run.P("seed").GetInt64()), ParallelSpacing = legacy ? 2.65 : 0,
                GroupedJunctions = !legacy, SignalControl = "actuated", ClassWeights = classWeights, Adapter = new NearAdapter(ox, oz),
            });
            if (run.Has("quality")) traffic.SetQuality(Golden.Quality(run.P("quality").GetString()));
            var net = traffic.Network;
            var result = new Result { Report = new Report() };
            var report = result.Report;
            var context = new SchedulerContext { Active = true, ObserverX = ox, ObserverZ = oz, Ambient = run.P("ambient").GetBoolean(), Density = 1 };
            var last = new Dictionary<string, string>();
            var approachSpeed = new Dictionary<string, double>();
            var script = run.P("script").A();
            var actions = run.Has("actions") ? run.P("actions").A() : new List<JsonElement>();
            int cue = 0, act = 0;
            for (int step = 0; step <= seconds * 20; step++)
            {
                double now = step / 20.0;
                while (cue < script.Count && script[cue].P("step").GetInt32() <= step)
                {
                    var item = script[cue++];
                    traffic.Spawn(item.P("lane").GetString(), item.P("s").GetDouble(),
                        new SpawnOptions { Route = item.Has("route") ? item.P("route").Strings() : null, Speed = item.P("speed").GetDouble() });
                }
                while (act < actions.Count && actions[act].P("step").GetInt32() <= step)
                {
                    var entry = new List<object> { step };
                    entry.AddRange(RunAction(traffic, actions[act++]));
                    result.ActionLog.Add(entry.ToArray());
                }
                scheduler.Tick(now, context);
                int live = 0;
                var inside = new Dictionary<string, List<TrafficCar>>();
                foreach (var car in traffic.Cars)
                {
                    var edge = net.Edge(car.Edge);
                    if (edge.IsConnector)
                    {
                        if (!inside.TryGetValue(edge.Intersection, out var list)) inside[edge.Intersection] = list = new List<TrafficCar>();
                        list.Add(car);
                    }
                }
                foreach (var car in traffic.Cars.ToList())
                {
                    live++;
                    report.CarsSeen.Add(car.Id);
                    var edge = net.Edge(car.Edge);
                    last.TryGetValue(car.Id, out string before);
                    if (edge.IsLane)
                    {
                        double room = edge.Length - car.S;
                        if (room < 7) approachSpeed[car.Id] = JsMath.Min(approachSpeed.TryGetValue(car.Id, out double slot) ? slot : double.PositiveInfinity, car.Speed);
                        string key = $"{Golden.JsString(edge.Class)}:{Golden.JsString(edge.LaneIndex)}/{Golden.JsString(edge.Lanes)}";
                        if (car.S < 1 && before != edge.Id) report.LanesUsed[key] = (report.LanesUsed.TryGetValue(key, out int count) ? count : 0) + 1;
                    }
                    if (edge.IsConnector && before != edge.Id && car.Route[0] == edge.Id)
                    {
                        var inter = net.Intersections.Get(edge.Intersection);
                        report.Entries[inter.Mode]++;
                        bool red = false;
                        if (inter.Mode == "signal")
                        {
                            var phase = traffic.Phase(inter.Id).Value;
                            double? since = traffic.SinceGreen(inter.Id, edge.Group);
                            bool was = since != null && since.Value <= 2.4;
                            if (phase.Green != edge.Group && !was && car.Role == "civilian") { report.RedLight++; red = true; }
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
                        var against = (inside.TryGetValue(edge.Intersection, out var others) ? others : new List<TrafficCar>()).Where(other =>
                        {
                            if (other == car || other.Edge == edge.Id) return false;
                            var o = net.Edge(other.Edge);
                            return o.Outgoing == edge.Outgoing || TrafficSystem.EdgesCross(o, edge);
                        }).Select(other => other.Id).ToList();
                        JsMath.StableSort(against, string.CompareOrdinal);
                        if (against.Count > 0) { report.Conflicts++; result.ConflictLog.Add(new object[] { step, car.Id, edge.Id, against.ToArray() }); }
                        result.EntryLog.Add(new object[] { step, car.Id, edge.Id, inter.Mode, red });
                    }
                    last[car.Id] = edge.Id;
                }
                report.MaxCars = Math.Max(report.MaxCars, live);
                if (step % 20 == 0) result.States.Add((step, traffic.Cars.Select(car => new object[] { car.Id, car.Edge, car.S, car.Speed, car.Lateral, (double)car.Route.Count }).ToList()));
            }
            result.Stats = traffic.Stats();
            traffic.Dispose();
            scheduler.Dispose();
            return result;
        }

        /// <summary>Compares a C# value (string, bool, number, null, array) with its JSON golden; numbers within the tracker's tolerance.</summary>
        private static void Compare(object actual, JsonElement expected, ErrorTracker errors, string at)
        {
            switch (actual)
            {
                case null: errors.Exact(expected.IsNull() ? "null" : expected.GetRawText(), "null", at); break;
                case string s: errors.Exact(s, expected.ValueKind == JsonValueKind.String ? expected.GetString() : expected.GetRawText(), at); break;
                case bool b: errors.Exact(b.ToString(), expected.ValueKind == JsonValueKind.True || expected.ValueKind == JsonValueKind.False ? expected.GetBoolean().ToString() : expected.GetRawText(), at); break;
                case int i: errors.Exact((double)i, expected.ValueKind == JsonValueKind.Number ? expected.GetDouble() : double.NaN, at); break;
                case double d:
                    if (expected.ValueKind == JsonValueKind.Number || expected.IsNull()) errors.Check(d, expected, at);
                    else errors.Exact(d.ToString(), expected.GetRawText(), at);
                    break;
                case object[] list:
                    if (expected.ValueKind != JsonValueKind.Array || expected.GetArrayLength() != list.Length) { errors.Exact($"[{list.Length} items]", expected.GetRawText(), at); break; }
                    for (int k = 0; k < list.Length; k++) Compare(list[k], expected[k], errors, $"{at}[{k}]");
                    break;
                default: throw new InvalidOperationException(actual.GetType().Name);
            }
        }

        private static void CompareLog(List<object[]> actual, JsonElement expected, ErrorTracker errors, string name)
        {
            errors.Exact(actual.Count, expected.GetArrayLength(), name + ".length");
            for (int k = 0; k < Math.Min(actual.Count, expected.GetArrayLength()); k++) Compare(actual[k], expected[k], errors, $"{name}[{k}]");
        }

        [TestCaseSource(nameof(Runs))]
        public void ScenarioMatchesJs(string name)
        {
            var run = Scenario.P("runs").EnumerateArray().First(r => r.P("name").GetString() == name);
            var graph = Golden.LaneGraph(run.OptB("legacy") ? Scenario.P("legacyGraph") : Golden.Load("graph.json").P("laneGraph"));
            var result = Run(run, graph);
            var expected = run.P("report");

            // the acceptance items: junction entries by control and the conflicts, exact; the entry and conflict logs, exact
            var exact = new ErrorTracker(name + " entries+conflicts", 0);
            foreach (string mode in new[] { "signal", "stop", "yield" }) exact.Exact(result.Report.Entries[mode], expected.P("entries").P(mode).GetInt32(), "entries." + mode);
            exact.Exact(result.Report.Conflicts, expected.P("conflicts").GetInt32(), "conflicts");
            exact.Exact(result.Report.RedLight, expected.P("redLight").GetInt32(), "redLight");
            CompareLog(result.EntryLog, run.P("entryLog"), exact, "entryLog");
            CompareLog(result.ConflictLog, run.P("conflictLog"), exact, "conflictLog");

            // the rest of the report, the system's stats, the scripted calls and the per-second car states
            var errors = new ErrorTracker(name + " report+states", 1e-6);
            errors.Exact(result.Report.RolledStop, expected.P("rolledStop").GetInt32(), "rolledStop");
            errors.Exact(result.Report.StoppedAtStop, expected.P("stoppedAtStop").GetInt32(), "stoppedAtStop");
            errors.Exact(result.Report.TurnOk, expected.P("turnLane").P("ok").GetInt32(), "turnLane.ok");
            errors.Exact(result.Report.TurnBad, expected.P("turnLane").P("bad").GetInt32(), "turnLane.bad");
            errors.Exact(result.Report.MaxCars, expected.P("maxCars").GetInt32(), "maxCars");
            errors.Exact(result.Report.CarsSeen.Count, expected.P("carsSeen").GetInt32(), "carsSeen");
            errors.Sequence(result.Report.LanesUsed.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value),
                expected.P("lanesUsed").EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name + "=" + p.Value.GetInt32()), "lanesUsed");
            Compare(result.Report.MinSpeedBeforeStop.Cast<object>().ToArray(), expected.P("minSpeedBeforeStop"), errors, "minSpeedBeforeStop");
            var stats = expected.P("stats");
            errors.Exact(result.Stats.Active, stats.P("active").GetInt32(), "stats.active");
            errors.Exact(result.Stats.Spawned, stats.P("spawned").GetInt32(), "stats.spawned");
            errors.Exact(result.Stats.Despawned, stats.P("despawned").GetInt32(), "stats.despawned");
            errors.Exact(result.Stats.Entries, stats.P("entries").GetInt32(), "stats.entries");
            errors.Exact(result.Stats.Completed, stats.P("completed").GetInt32(), "stats.completed");
            errors.Exact(result.Stats.Recoveries, stats.P("recoveries").GetInt32(), "stats.recoveries");
            errors.Exact(result.Stats.LaneChanges, stats.P("laneChanges").GetInt32(), "stats.laneChanges");
            var routing = stats.P("routing");
            errors.Exact(result.Stats.Routing.Searches, routing.P("searches").GetInt32(), "stats.routing.searches");
            errors.Exact(result.Stats.Routing.Hits, routing.P("hits").GetInt32(), "stats.routing.hits");
            errors.Exact(result.Stats.Routing.Cached, routing.P("cached").GetInt32(), "stats.routing.cached");
            errors.Exact(result.Stats.Routing.Closures, routing.P("closures").GetInt32(), "stats.routing.closures");
            errors.Sequence(result.Stats.Throughput.Pairs.Select(p => p.Key + "=" + p.Value),
                stats.P("throughput").EnumerateObject().Select(p => p.Name + "=" + p.Value.GetInt32()), "stats.throughput");
            CompareLog(result.ActionLog, run.P("actionLog"), errors, "actionLog");
            var states = run.P("states").A();
            errors.Exact(result.States.Count, states.Count, "states.length");
            for (int k = 0; k < Math.Min(result.States.Count, states.Count); k++)
            {
                var (step, cars) = result.States[k];
                errors.Exact(step, states[k][0].GetInt32(), $"states[{k}].step");
                CompareLog(cars, states[k][1], errors, $"states[{k}]@{step}");
            }
            TestContext.Progress.WriteLine($"{name}: entries {string.Join(", ", result.Report.Entries.Select(p => p.Key + " " + p.Value))}, conflicts {result.Report.Conflicts}, " +
                $"red {result.Report.RedLight}, cars {result.Report.CarsSeen.Count}, lane changes {result.Stats.LaneChanges}");
            exact.Assert();
            errors.Assert();
        }
    }
}
