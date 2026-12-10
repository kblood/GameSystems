using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>
    /// Whole crowds against Goldens/scenario.json: the civilian walkers of pedestrians.js (transcribed in harness.mjs) on the real
    /// population, scheduler, motion and steering code, 60 frames a second along a scripted observer route, with a timed crossing
    /// gate, posts on and beside walk lines (the step-back), a view cone, plaza spots and social holds / hurries / flees. Every
    /// slot and the counters are compared at each snapshot.
    /// </summary>
    public class ScenarioGoldenTests
    {
        private const string File = "scenario.json";

        private sealed class Gate : ICrossingGate
        {
            public double Now;
            private readonly double walkPeriod, walkWindow, jayPeriod, jayWindow;
            private readonly Dictionary<string, long> hashes = new Dictionary<string, long>(StringComparer.Ordinal);

            public Gate(JsonElement g)
            {
                walkPeriod = g.P("walkPeriod").GetDouble(); walkWindow = g.P("walkWindow").GetDouble();
                jayPeriod = g.P("jayPeriod").GetDouble(); jayWindow = g.P("jayWindow").GetDouble();
            }

            private long Hash(string id)
            {
                if (hashes.TryGetValue(id, out long h)) return h;
                h = 0;
                foreach (char ch in id) h = (h * 31 + ch) % 1000003;
                return hashes[id] = h;
            }

            public bool CanCross(string crossing, bool jaywalk) => jaywalk
                ? (Now + Hash(crossing)) % jayPeriod < jayWindow
                : (Now + Hash(crossing) % (long)walkPeriod) % walkPeriod < walkWindow;
        }

        private static (double x, double z) Route(List<JsonElement> waypoints, double t)
        {
            for (int i = 1; i < waypoints.Count; i++)
            {
                double t0 = waypoints[i - 1][0].GetDouble(), x0 = waypoints[i - 1][1].GetDouble(), z0 = waypoints[i - 1][2].GetDouble();
                double t1 = waypoints[i][0].GetDouble(), x1 = waypoints[i][1].GetDouble(), z1 = waypoints[i][2].GetDouble();
                if (t <= t1)
                {
                    double k = t1 > t0 ? (t - t0) / (t1 - t0) : 1;
                    return (x0 + (x1 - x0) * k, z0 + (z1 - z0) * k);
                }
            }
            var last = waypoints[waypoints.Count - 1];
            return (last[1].GetDouble(), last[2].GetDouble());
        }

        public static IEnumerable<int> Runs => Enumerable.Range(0, Golden.Load(File).P("runs").GetArrayLength());

        [TestCaseSource(nameof(Runs))]
        public void CrowdMatchesTheJs(int index)
        {
            var root = Golden.Load(File);
            var run = root.P("runs")[index];
            var spec = run.P("spec");
            var graph = Golden.Graph(File);
            double curb = graph.Curb;
            var obstacles = new ObstacleField();
            foreach (var post in run.P("posts").EnumerateArray()) obstacles.AddCircle(post[0].GetDouble(), post[1].GetDouble(), post[2].GetDouble(), -10, 10, "post");
            var route = spec.P("route").A();
            var view = spec.P("view");
            double vx = view[0].GetDouble(), vz = view[1].GetDouble(), range = view[2].GetDouble(), loaded = spec.P("loaded").GetDouble();
            var gate = new Gate(spec.P("gate"));
            double ox = 0, oz = 0;
            var options = new CrowdOptions
            {
                Seed = spec.P("seed").GetDouble(), Ambient = spec.P("ambient").GetInt32(),
                OriginX = spec.P("origin")[0].GetDouble(), OriginZ = spec.P("origin")[1].GetDouble(),
                PlazaSpots = spec.P("spots").EnumerateArray().Select(s => new PlazaSpot(s[0].GetDouble(), s[1].GetDouble(), s[2].GetString(), s[3].GetDouble())).ToList(),
                Districts = Golden.Districts(File), Crossings = gate, Obstacles = obstacles,
                VisibleAt = (x, y, z) => (x - ox) * vx + (z - oz) * vz > 0 && JsMath.Hypot(x - ox, z - oz) < range,
                Eligible = (x, y, z) => Math.Abs(x) < loaded && Math.Abs(z) < loaded,
            };
            var sim = new CrowdSim(graph, options);
            var q = spec.P("quality");
            sim.SetQuality(new CrowdQuality(q[0].GetString(), q[1].GetDouble(), q[2].GetDouble(), q[3].GetDouble(), q[4].GetDouble()));
            var events = spec.P("events").A();
            var snapshots = run.P("snapshots").A();
            int every = spec.P("every").GetInt32(), frames = (int)Math.Round(spec.P("seconds").GetDouble() * 60);
            double rain = spec.P("rain").GetDouble();
            var t = new ErrorTracker(spec.P("name").GetString(), 1e-9);
            var yaw = new ErrorTracker(spec.P("name").GetString() + " yaw", 1e-6);
            int snapshot = 0;
            for (int frame = 0; frame <= frames; frame++)
            {
                double now = frame / 60.0;
                gate.Now = now;
                (ox, oz) = Route(route, now);
                foreach (var e in events)
                {
                    if (e[0].GetInt32() != frame) continue;
                    int rank = e[2].GetInt32();
                    if (rank >= sim.Visible.Count) continue;
                    var actor = sim.Visible[rank];
                    switch (e[1].GetString())
                    {
                        case "hold": sim.Hold(actor, e[3].GetDouble(), now, true, ox, oz); break;
                        case "hurry": sim.HurryUp(actor, e[3].GetDouble(), now + 20); break;
                        case "flee": sim.Flee(actor, ox, oz, now); break;
                    }
                }
                sim.Tick(now, ox, curb, oz, true, 1, rain);
                if (frame % every != 0) continue;
                var s = snapshots[snapshot++];
                string at = $"frame {frame}";
                var stats = s.P("stats");
                t.Exact(sim.Stats.Records, stats.P("records").GetInt32(), at + " records");
                t.Exact(sim.Stats.Statistical, stats.P("statistical").GetInt32(), at + " statistical");
                t.Exact(sim.Stats.Recycled, stats.P("recycled").GetInt32(), at + " recycled");
                t.Exact(sim.Stats.Crossings, stats.P("crossings").GetInt32(), at + " crossings");
                t.Exact(sim.Stats.StallEvents, stats.P("stallEvents").GetInt32(), at + " stallEvents");
                t.Exact(sim.Stats.DestinationsReached, stats.P("destinationsReached").GetInt32(), at + " destinationsReached");
                t.Exact(sim.Stats.Jaywalks, stats.P("jaywalks").GetInt32(), at + " jaywalks");
                t.Check(sim.Stats.HiddenDistance, stats.P("hiddenDistance").GetDouble(), at + " hiddenDistance");
                t.Sequence(sim.Visible.Select(a => a.Index), s.P("visible").EnumerateArray().Select(v => v.GetInt32()), at + " visible");
                t.Exact(sim.Simulated.Count, s.P("simulated").GetInt32(), at + " simulated");
                foreach (var row in s.P("actors").EnumerateArray())
                {
                    var a = sim.Actors[row[0].GetInt32()];
                    string who = $"{at} {a.Id}";
                    t.Exact(a.Expired, row[1].GetInt32() == 1, who + " expired");
                    t.Exact(a.Generation, row[2].GetInt32(), who + " generation");
                    if (a.Expired || row[1].GetInt32() == 1) continue;
                    t.Check(a.X, row[3].GetDouble(), who + " x");
                    t.Check(a.Y, row[4].GetDouble(), who + " y");
                    t.Check(a.Z, row[5].GetDouble(), who + " z");
                    t.Check(a.RootX, row[6].GetDouble(), who + " root x");
                    t.Check(a.RootY, row[7].GetDouble(), who + " root y");
                    t.Check(a.RootZ, row[8].GetDouble(), who + " root z");
                    t.Exact(a.Edge.From.Id, row[9].GetString(), who + " edge from");
                    t.Exact(a.Edge.To.Id, row[10].GetString(), who + " edge to");
                    t.Exact(a.Goal.Id, row[11].GetString(), who + " goal");
                    t.Exact(a.Destination?.Id, row[12].Str(), who + " destination");
                    t.Exact(a.Route.Count, row[13].GetInt32(), who + " route");
                    t.Exact(a.Mode, row[14].Str(), who + " mode");
                    t.Exact(a.Activity, row[15].Str(), who + " activity");
                    t.Check(a.ActivityUntil, row[16].GetDouble(), who + " activityUntil");
                    t.Check(a.IdleUntil, row[17].GetDouble(), who + " idleUntil");
                    t.Exact(a.Crossing, row[18].Str(), who + " crossing");
                    t.Check(a.Pace, row[19].GetDouble(), who + " pace");
                    t.Check(a.LackProgress, row[20].GetDouble(), who + " lackProgress");
                    t.Exact(a.Visible, row[21].GetInt32() == 1, who + " visible");
                    t.Exact(a.HiddenSimulated, row[22].GetInt32() == 1, who + " hiddenSimulated");
                    t.Check(a.NextMove, row[23].GetDouble(), who + " nextMove");
                    yaw.Check(a.Yaw, row[24].GetDouble(), who + " yaw");
                    t.Check(a.GroundSpeed, row[25].GetDouble(), who + " groundSpeed");
                    t.Check(a.VelX, row[26].GetDouble(), who + " vx");
                    t.Check(a.VelZ, row[27].GetDouble(), who + " vz");
                    t.Exact(a.Escape.Count, row[28].GetInt32(), who + " escape");
                    t.Exact(a.Look.Skin, row[29].GetString(), who + " skin");
                    t.Exact(a.Look.Silhouette.Top, row[30].GetString(), who + " top");
                }
                if (!t.Ok) break;
            }
            Assert.That(snapshot, Is.EqualTo(snapshots.Count).Or.Matches<int>(_ => !t.Ok), "snapshots compared");
            TestContext.Progress.WriteLine($"{spec.P("name").GetString()}: {sim.Stats.Recycled} recycled, {sim.Stats.Crossings} crossings, {sim.Stats.StallEvents} stalls, {sim.Stats.Jaywalks} jaywalks, {sim.Stats.Moves} moves");
            t.Assert();
            yaw.Assert();
        }
    }
}
