using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static System.FormattableString;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// 0.12.0 permitted lefts outside slow downtown streets (an adversarial review of 0.11.1): the left looked only 80 m up the opposite
    /// lane itself (25 m between two signals on the arterial), timed cars at their speed (not a pursuit at 1.3x the limit, nor the
    /// player's car at 30 m/s), turned across arterials, and a fast through car checked its junction only from 21 m. Now the look runs up
    /// the opposite approach and on through the junction behind it as far as the fastest plausible car comes in the gap, cars are timed
    /// as they accelerate, an approach permits lefts only across one lane at most 13.5 m/s (else protected-only), and a through car on a
    /// green watches its junction from its braking distance. These scenes use a grid laid out as the city's (cars keep to the right,
    /// lefts swing wide across the oncoming lane), so opposing lefts cross.
    /// </summary>
    public class PermittedLeftSafetyTests
    {
        /// <summary>A grid of streets at the given column and row positions, one lane each way 1.675 m off the centre line on the right, stop lines 8 m from each junction.</summary>
        /// <paramref name="wideLefts"/>: lefts swing <paramref name="wideLefts"/> m wider through the box (their control point pushed
        /// out past the corner), so the two opposing lefts' ways cross, as at a junction whose lefts turn behind each other.
        /// <paramref name="turnLimit"/>: the limit (m/s) of the turning connectors (default 8, as the straight ones).
        internal static LaneGraph CityGrid(double[] xs, double[] zs, double limit, string mode = "signal", double wideLefts = 0, double turnLimit = 8)
        {
            var graph = new LaneGraph();
            const double half = 1.675;
            string J(int c, int r) => c + "," + r;
            var lanes = new List<(string id, string from, string to, double dx, double dz)>();
            void Street(int c0, int r0, int c1, int r1)
            {
                string a = J(c0, r0), b = J(c1, r1);
                foreach (var (p, q, x0, z0, x1, z1) in new[] { (a, b, xs[c0], zs[r0], xs[c1], zs[r1]), (b, a, xs[c1], zs[r1], xs[c0], zs[r0]) })
                {
                    double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)), dx = (x1 - x0) / len, dz = (z1 - z0) / len;
                    double rx = -dz * half, rz = dx * half;
                    string id = "lane:" + p + ">" + q;
                    graph.Nodes.Add(new LaneNode { Id = id + ":s", X = x0 + dx * 8 + rx, Z = z0 + dz * 8 + rz, Intersection = p });
                    graph.Nodes.Add(new LaneNode { Id = id + ":e", X = x1 - dx * 8 + rx, Z = z1 - dz * 8 + rz, Intersection = q });
                    graph.Edges.Add(new LaneEdge { Id = id, Kind = "lane", From = id + ":s", To = id + ":e", SpeedLimit = limit, DirectionX = dx, DirectionZ = dz, LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "local" });
                    lanes.Add((id, p, q, dx, dz));
                }
            }
            for (int c = 0; c < xs.Length; c++)
                for (int r = 0; r < zs.Length; r++)
                {
                    if (c + 1 < xs.Length) Street(c, r, c + 1, r);
                    if (r + 1 < zs.Length) Street(c, r, c, r + 1);
                }
            for (int c = 0; c < xs.Length; c++)
                for (int r = 0; r < zs.Length; r++)
                {
                    string j = J(c, r);
                    graph.Intersections.Add(new LaneIntersection { Id = j, X = xs[c], Z = zs[r], Mode = mode,
                        Incoming = lanes.Where(l => l.to == j).Select(l => l.id).ToList(), Outgoing = lanes.Where(l => l.from == j).Select(l => l.id).ToList() });
                }
            foreach (var inLane in lanes)
                foreach (var outLane in lanes)
                {
                    if (inLane.to != outLane.from || outLane.to == inLane.from) continue;
                    double cross = inLane.dx * outLane.dz - inLane.dz * outLane.dx;
                    string turn = Math.Abs(cross) < 1e-6 ? "straight" : cross > 0 ? "right" : "left";
                    GraphPoint? control = null;
                    if (turn == "left" && wideLefts > 0)
                    {
                        var a = graph.Nodes.First(n => n.Id == inLane.id + ":e");
                        var b = graph.Nodes.First(n => n.Id == outLane.id + ":s");
                        double cx = inLane.dx != 0 ? b.X : a.X, cz = inLane.dx != 0 ? a.Z : b.Z;
                        control = new GraphPoint(cx + (inLane.dx - outLane.dx) * wideLefts, cz + (inLane.dz - outLane.dz) * wideLefts);
                    }
                    graph.Edges.Add(new LaneEdge { Id = "conn:" + inLane.id + "|" + outLane.id, Kind = "connector", From = inLane.id + ":e", To = outLane.id + ":s", SpeedLimit = turn == "straight" ? 8 : turnLimit, Turn = turn, Intersection = inLane.to, Control = control });
                }
            return graph;
        }

        sealed class Ad : TrafficAdapter
        {
            public override bool? Visible(TrafficPose pose) => true;
        }

        const string J = "1,1";
        // the eastbound street (its left takes the southbound exit) and the westbound street opposite it
        const string East = "lane:0,1>1,1", West = "lane:2,1>1,1", South = "lane:1,1>1,0", North = "lane:1,1>1,2", EastOut = "lane:1,1>2,1", WestOut = "lane:1,1>0,1";
        static string Conn(string from, string to) => "conn:" + from + "|" + to;

        static void Tick(SimulationScheduler scheduler, double now) =>
            scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 150, ObserverZ = 150 });

        static (TrafficSystem, SimulationScheduler) Make(LaneGraph graph, bool permitted = true, bool bicycle = true, double maxLimit = 13.5, double throughMax = 40,
            double playerTop = TrafficSystem.DefaultPlayerTop, double playerAccel = TrafficSystem.DefaultPlayerAccel)
        {
            var scheduler = new SimulationScheduler(() => 0);
            var timing = new ActuatedTiming { Even = new StageTiming(6, throughMax, 2.4, 1.3) };
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = bicycle, Adapter = new Ad(),
                PermittedLefts = permitted, PermittedMaxLimit = maxLimit, Signals = new ActuatedOptions { Timing = timing }, PlayerTop = playerTop, PlayerAccel = playerAccel,
            });
            traffic.SetQuality(Quality.High);
            return (traffic, scheduler);
        }

        /// <summary>What happened to the left-turner: when it first pulled out (over 1 m/s), when it entered the box and on which green, and the least time an oncoming thing had to its line as it pulled out.</summary>
        sealed class Outcome
        {
            public double PulledOut = double.NaN, Entered = double.NaN, Least = double.PositiveInfinity;
            public string EnteredOn;
            public readonly Dictionary<string, double> Held = new Dictionary<string, double>();
            public string Report => Invariant($"pulled out {PulledOut:0.0} s, entered {Entered:0.0} s on {EnteredOn ?? "-"}; least oncoming as it pulled out {Least:0.0} s; held {string.Join(", ", Held.Select(p => Invariant($"{p.Key} {p.Value:0.0} s")))}");
        }

        /// <summary>
        /// The eastbound left-turner at its line with a through car behind it; once the through green is on and it stands at its line,
        /// <paramref name="launch"/> sets the oncoming thing going (called once); <paramref name="step"/> runs before every tick and
        /// returns the oncoming thing's time to the left's line (s, infinity when gone or past); <paramref name="ready"/>, when given, must
        /// hold too before the launch.
        /// </summary>
        static Outcome Run(TrafficSystem traffic, SimulationScheduler scheduler, Action<double> launch, Func<double, double> step, double seconds = 40, Func<bool> ready = null)
        {
            var east = traffic.Network.Edge(East);
            var left = traffic.Spawn(East, east.Length - 6, new SpawnOptions { Speed = 0 });
            traffic.Retarget(left.Id, South);
            var behind = traffic.Spawn(East, east.Length - 13, new SpawnOptions { Speed = 0 });
            traffic.Retarget(behind.Id, EastOut);
            var outcome = new Outcome();
            bool launched = false;
            double toLine = double.PositiveInfinity;
            for (double now = 0; now < seconds && double.IsNaN(outcome.Entered); now += 0.05)
            {
                string green = traffic.Phase(J).Value.Green;
                if (!launched && launch != null && green == "x" && east.Length - left.S < 6 && (ready == null || ready())) { launched = true; launch(now); }
                if (launched && step != null) toLine = step(now);
                Tick(scheduler, now);
                var on = traffic.Network.Edge(left.Edge);
                if (left.Speed > 1 && double.IsNaN(outcome.PulledOut)) { outcome.PulledOut = now; outcome.Least = toLine; }
                if (on.IsConnector) { outcome.Entered = now; outcome.EnteredOn = traffic.Phase(J).Value.Green ?? "clear"; break; }
                if (east.Length - left.S < 6 && left.Speed < 0.3)
                {
                    string why = traffic.HoldReason(left) ?? "none";
                    outcome.Held[why] = (outcome.Held.TryGetValue(why, out double t) ? t : 0) + 0.05;
                }
            }
            traffic.Dispose(); scheduler.Dispose();
            return outcome;
        }

        [Test]
        public void TheLeftWaitsForThePlayersCarComingAt30MetresASecond()
        {
            // 100 m blocks: the opposite lane is 84 m, so the player is on the road behind it (through the junction before) when the left is ready
            var graph = CityGrid(new double[] { 0, 100, 200, 300 }, new double[] { 0, 100, 200 }, 13.4);
            var (traffic, scheduler) = Make(graph);
            var player = new SpatialAgent { Id = "player-car", Kind = "player-car", Obstacle = true, Length = 4.5, Width = 1.9, Speed = 30 };
            double line = 108, start = 0, from = 125;
            var outcome = Run(traffic, scheduler,
                now => start = now,
                now =>
                {
                    double x = line + from - 30 * (now - start);
                    player.Pose = new TrafficPose(x, 100 - 1.675, -Math.PI / 2);
                    scheduler.Spatial.Set(player.Id, x, player.Pose.Z, player);
                    return x > line ? (x - line) / 30 : double.PositiveInfinity;
                });
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Entered, Is.Not.NaN, "it turns once the player's car has passed: " + outcome.Report);
            Assert.That(outcome.Least, Is.GreaterThanOrEqualTo(TrafficSystem.PermittedGap), "it never pulls out with the player's car within the gap: " + outcome.Report);
            Assert.That(outcome.Held.ContainsKey("oncoming"), Is.True, outcome.Report);
        }

        /// <summary>
        /// The player's vehicle on the street opposite (eastbound left at "1,1", line at x 108), heading west at <paramref name="z"/>:
        /// at x <paramref name="from"/> past the line when launched, it stands <paramref name="stand"/> s, then accelerates at
        /// <paramref name="accel"/> from <paramref name="speed"/> up to <paramref name="top"/>; the step returns its time to the line,
        /// timed as the kit should (from rest while it stands).
        /// </summary>
        static Outcome RunPlayer(TrafficSystem traffic, SimulationScheduler scheduler, double z, double from, double speed, double stand = 0, double accel = 0, double top = 0)
        {
            var player = new SpatialAgent { Id = "player-car", Kind = "player-car", Obstacle = true, Length = 2.2, Width = 0.8, Speed = speed };
            const double line = 108;
            double start = 0, x = line + from, last = 0;
            void Place() { player.Pose = new TrafficPose(x, z, -Math.PI / 2); player.Stationary = player.Speed < 0.3; scheduler.Spatial.Set(player.Id, x, z, player); }
            Place();
            return Run(traffic, scheduler,
                now => { start = last = now; },
                now =>
                {
                    double dt = now - last;
                    last = now;
                    if (now - start >= stand && accel > 0) player.Speed = Math.Min(top, player.Speed + accel * dt);
                    x -= player.Speed * dt;
                    Place();
                    if (x <= line) return double.PositiveInfinity;
                    return accel > 0 ? TrafficSystem.Arrival(player.Speed, x - line, top, accel) : (x - line) / player.Speed;
                });
        }

        [Test]
        public void TheLeftWaitsForAPlayerComingTheWrongWay()
        {
            // the player at 20 m/s down the eastbound lanes (overtaking, or against the traffic), 3.35 m off the opposite lane
            var graph = CityGrid(new double[] { 0, 100, 200, 300 }, new double[] { 0, 100, 200 }, 13.4);
            var (traffic, scheduler) = Make(graph);
            var outcome = RunPlayer(traffic, scheduler, 100 + 1.675, 100, 20);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Entered, Is.Not.NaN, "it turns once the player has passed: " + outcome.Report);
            Assert.That(outcome.Least, Is.GreaterThanOrEqualTo(TrafficSystem.PermittedGap), "it never pulls out with the wrong-way player within the gap: " + outcome.Report);
            Assert.That(outcome.Held.ContainsKey("oncoming"), Is.True, outcome.Report);
        }

        [Test]
        public void TheLeftWaitsForAPlayerAt48MetresASecond()
        {
            // a motorcycle's top speed (TrafficSystemOptions.PlayerTop 52 m/s, as OpenCity passes it): 230 m out, two junctions back
            var graph = CityGrid(new double[] { 0, 100, 200, 300, 400 }, new double[] { 0, 100, 200 }, 13.4);
            var (traffic, scheduler) = Make(graph, playerTop: 52, playerAccel: 8);
            var outcome = RunPlayer(traffic, scheduler, 100 - 1.675, 230, 48);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Entered, Is.Not.NaN, "it turns once the player has passed: " + outcome.Report);
            Assert.That(outcome.Least, Is.GreaterThanOrEqualTo(TrafficSystem.PermittedGap), "it never pulls out with the player within the gap: " + outcome.Report);
            Assert.That(outcome.Held.ContainsKey("oncoming"), Is.True, outcome.Report);
        }

        [Test]
        public void TheLeftWaitsForAPlayerStandingWhoLaunches()
        {
            // the player stands 70 m out (from rest at 8 m/s^2 that is 4.2 s), then floors it 4 s after the left is ready
            var graph = CityGrid(new double[] { 0, 100, 200, 300 }, new double[] { 0, 100, 200 }, 13.4);
            var (traffic, scheduler) = Make(graph, playerTop: 52, playerAccel: 8);
            var outcome = RunPlayer(traffic, scheduler, 100 - 1.675, 70, 0, stand: 4, accel: 8, top: 52);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Entered, Is.Not.NaN, "it turns once the player has passed: " + outcome.Report);
            Assert.That(outcome.Least, Is.GreaterThanOrEqualTo(TrafficSystem.PermittedGap - 0.1), "it never pulls out with the standing player within the gap from rest: " + outcome.Report);
            Assert.That(outcome.PulledOut, Is.GreaterThan(4), "it waited while the player stood: " + outcome.Report);
        }

        [Test]
        public void TheLeftWaitsForAPursuitAt13TimesAnArterialLimit()
        {
            // an arterial limit, permitted lefts allowed across it here (the default keeps such an approach protected-only)
            var graph = CityGrid(new double[] { 0, 150, 300 }, new double[] { 0, 150, 300 }, 17.9);
            var (traffic, scheduler) = Make(graph, maxLimit: 18);
            TrafficCar pursuit = null;
            var west = traffic.Network.Edge(West);
            var outcome = Run(traffic, scheduler,
                now =>
                {
                    // 120 m out at 1.3 x 17.9 m/s: 5.2 s from the line, beyond the 0.11.1 look (80 m)
                    pursuit = traffic.Spawn(West, west.Length - 120, new SpawnOptions { Speed = 17.9 * 1.3, Role = "police" });
                    traffic.Retarget(pursuit.Id, WestOut);
                    traffic.SetPursuit(pursuit.Id, new PursuitState { Pace = 1.3 });
                },
                now => pursuit.Edge == West && pursuit.Speed > 0.3 ? (west.Length - pursuit.S) / pursuit.Speed : double.PositiveInfinity);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Entered, Is.Not.NaN, outcome.Report);
            Assert.That(outcome.Least, Is.GreaterThanOrEqualTo(TrafficSystem.PermittedGap - 0.3), "it never pulls out with the pursuit within the gap: " + outcome.Report);
            Assert.That(outcome.Held.ContainsKey("oncoming"), Is.True, outcome.Report);
        }

        [Test]
        public void TheLeftLooksThroughTheSignalBehindAShortOppositeApproach()
        {
            // a 25 m opposite approach between two signals (the arterial's j:0:379.579 behind j:0:420.218), a car at 13 m/s on the far
            // signal's connector toward it
            var graph = CityGrid(new double[] { 0, 150, 191, 341 }, new double[] { 0, 150, 300 }, 13.4);
            var (traffic, scheduler) = Make(graph);
            var west = traffic.Network.Edge(West);
            Assert.That(west.Length, Is.EqualTo(25).Within(0.01));
            string before = "lane:3,1>2,1", feeder = Conn(before, West);
            var far = traffic.Network.Edge(before);
            TrafficCar fast = null;
            var outcome = Run(traffic, scheduler,
                now =>
                {
                    // 3 m before the far signal's line on its green: next on its connector, 44 m (3.4 s) from the left's line
                    fast = traffic.Spawn(before, far.Length - 3, new SpawnOptions { Speed = 13, Route = new List<string> { before, feeder, West, Conn(West, WestOut), WestOut } });
                },
                now =>
                {
                    if (fast == null || fast.Speed < 0.3) return double.PositiveInfinity;
                    var edge = traffic.Network.Edge(fast.Edge);
                    double d = fast.Edge == before ? far.Length - fast.S + traffic.Network.Edge(feeder).Length + west.Length
                        : fast.Edge == feeder ? edge.Length - fast.S + west.Length : fast.Edge == West ? west.Length - fast.S : double.NaN;
                    return double.IsNaN(d) ? double.PositiveInfinity : d / fast.Speed;
                }, ready: () => traffic.Phase("2,1").Value.Green == "x");
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Entered, Is.Not.NaN, outcome.Report);
            Assert.That(outcome.Least, Is.GreaterThanOrEqualTo(TrafficSystem.PermittedGap - 0.3), "it never pulls out with the car behind the far signal within the gap: " + outcome.Report);
            Assert.That(outcome.Held.ContainsKey("oncoming"), Is.True, outcome.Report);
        }

        [Test]
        public void AnArterialSpeedApproachIsProtectedOnly()
        {
            var graph = CityGrid(new double[] { 0, 150, 300 }, new double[] { 0, 150, 300 }, 17.9);
            var (traffic, scheduler) = Make(graph, throughMax: 14);
            Assert.That(traffic.PermittedLefts, Is.True);
            Assert.That(traffic.PermitsLeft(traffic.Network.Edge(Conn(East, South))), Is.False, "across a 17.9 m/s opposite approach");
            var outcome = Run(traffic, scheduler, null, null, 90);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.EnteredOn, Is.EqualTo("x:1"), "only on its arrow: " + outcome.Report);
            Assert.That(outcome.Held.ContainsKey("oncoming"), Is.False, outcome.Report);
            // the same street at a downtown limit does permit it
            var (slow, slowScheduler) = Make(CityGrid(new double[] { 0, 150, 300 }, new double[] { 0, 150, 300 }, 11.2));
            Assert.That(slow.PermitsLeft(slow.Network.Edge(Conn(East, South))), Is.True);
            slow.Dispose(); slowScheduler.Dispose();
        }

        [Test]
        public void WithoutBicycleBodiesTheOptionIsIgnored()
        {
            var graph = CityGrid(new double[] { 0, 150, 300 }, new double[] { 0, 150, 300 }, 11.2);
            var (traffic, scheduler) = Make(graph, bicycle: false, throughMax: 14);
            Assert.That(traffic.PermittedLefts, Is.False);
            Assert.That(traffic.PermitsLeft(traffic.Network.Edge(Conn(East, South))), Is.False);
            var outcome = Run(traffic, scheduler, null, null, 90);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.EnteredOn, Is.EqualTo("x:1"), outcome.Report);
        }

        /// <summary>Count of steps on which two cars stood on connectors of one junction whose ways cross or merge (from different lanes).</summary>
        static int Crossed(TrafficSystem traffic)
        {
            int crossed = 0;
            var inside = new Dictionary<string, List<TrafficEdge>>();
            foreach (var car in traffic.Cars)
            {
                var edge = traffic.Network.Edge(car.Edge);
                if (!edge.IsConnector) continue;
                if (!inside.TryGetValue(edge.Intersection, out var list)) inside[edge.Intersection] = list = new List<TrafficEdge>();
                foreach (var other in list)
                    if (other.Id != edge.Id && other.Incoming != edge.Incoming && (other.Outgoing == edge.Outgoing || TrafficSystem.EdgesCross(other, edge))) crossed++;
                list.Add(edge);
            }
            return crossed;
        }

        [Test]
        public void OpposingLeftsWhoseWaysCrossNeitherDeadlockNorStarve()
        {
            var graph = CityGrid(new double[] { 0, 150, 300 }, new double[] { 0, 150, 300 }, 11.2, wideLefts: 3);
            var (traffic, scheduler) = Make(graph, permitted: true, throughMax: 30);
            Assert.That(TrafficSystem.EdgesCross(traffic.Network.Edge(Conn(East, South)), traffic.Network.Edge(Conn(West, North))), Is.True, "the opposing lefts' ways cross");
            var spawned = new Dictionary<string, double>();
            var side = new Dictionary<string, string>();
            var waits = new List<(string side, double wait)>();
            int crossed = 0;
            var nextLeft = new[] { 0.0, 1.5 };
            double nextThrough = 3;
            int throughs = 0, samples = 0, overlaps = 0;
            double brake = 0; string brakeWhy = "", overlapWhy = "";
            for (double now = 0; now < 160; now += 0.05)
            {
                for (int k = 0; k < 2; k++)
                {
                    if (now < nextLeft[k] || now > 100) continue;
                    var car = traffic.Spawn(k == 0 ? East : West, 20, new SpawnOptions { Speed = 9 });
                    if (car == null) continue;
                    traffic.Retarget(car.Id, k == 0 ? South : North);
                    spawned[car.Id] = now; side[car.Id] = k == 0 ? "east" : "west";
                    nextLeft[k] = now + 15;
                }
                if (now >= nextThrough && now <= 100)
                {
                    // a through car now and then, alternately each way, so the through green comes up and lefts face oncoming cars
                    bool east = throughs++ % 2 == 0;
                    var car = traffic.Spawn(east ? East : West, 20, new SpawnOptions { Speed = 9 });
                    if (car != null) traffic.Retarget(car.Id, east ? EastOut : WestOut);
                    nextThrough = now + 10;
                }
                Tick(scheduler, now);
                foreach (var car in traffic.Cars)
                    if (spawned.TryGetValue(car.Id, out double at) && traffic.Network.Edge(car.Edge).IsConnector && car.Edge.Contains(">1,1|"))
                    {
                        waits.Add((side[car.Id], now - at));
                        spawned.Remove(car.Id);
                    }
                crossed += Crossed(traffic);
                var cars = traffic.Cars.ToList();
                var hardest = PermittedLeftTests.HardestBrakeForALeft(traffic, cars, now);
                samples += hardest.samples;
                if (hardest.brake > brake) { brake = hardest.brake; brakeWhy = hardest.why; }
                for (int i = 0; i < cars.Count; i++)
                    for (int j = i + 1; j < cars.Count; j++)
                        if (PermittedLeftTests.Overlap(cars[i], cars[j], 0.05) && overlaps++ == 0) overlapWhy = Invariant($"{now:0.0} s {cars[i].Id} on {cars[i].Edge} and {cars[j].Id} on {cars[j].Edge}");
                // cars that are through the junction leave the grid, so they do not circle back and saturate the box
                foreach (var gone in traffic.Cars.Where(c => c.Edge.StartsWith("lane:1,1>", StringComparison.Ordinal) && c.S > 40).Select(c => c.Id).ToList())
                    traffic.Remove(gone);
            }
            double longest = waits.Count > 0 ? waits.Max(w => w.wait) : 0;
            int eastTurned = waits.Count(w => w.side == "east"), westTurned = waits.Count(w => w.side == "west");
            double stillWaiting = spawned.Count > 0 ? spawned.Values.Max(t => 160 - t) : 0;
            string report = Invariant($"turned east {eastTurned}, west {westTurned}; longest from spawn to the box {longest:0.0} s; still waiting {spawned.Count} (longest {stillWaiting:0.0} s); crossing ways occupied {crossed}; hardest braking toward a permitted left {brake:0.0} m/s^2 of {samples} samples ({brakeWhy}); bodies overlapping {overlaps} ({overlapWhy})");
            TestContext.WriteLine(report);
            traffic.Dispose(); scheduler.Dispose();
            Assert.That(eastTurned, Is.GreaterThanOrEqualTo(7), report);
            Assert.That(westTurned, Is.GreaterThanOrEqualTo(7), report);
            Assert.That(longest, Is.LessThan(60), "no left starves: " + report);
            Assert.That(stillWaiting, Is.LessThan(60), "none is left waiting for good: " + report);
            Assert.That(crossed, Is.Zero, report);
            Assert.That(samples, Is.GreaterThan(0), "cars came on the green while a left turned across: " + report);
            Assert.That(brake, Is.LessThanOrEqualTo(4.5), "no car on its green brakes hard for a permitted left: " + report);
            Assert.That(overlaps, Is.Zero, report);
        }

        [Test]
        public void ThroughGreenEndingWithAGrantedLeftStillOnItsLaneOccupiesNoCrossingWays()
        {
            // the left waits at its line on a short through green for an oncoming car; the gap it takes comes as the green ends,
            // with the cross street's cars waiting at their lines
            int crossed = 0, granted = 0, runs = 0;
            for (double delay = 0; delay <= 6; delay += 0.1)
            {
                var graph = CityGrid(new double[] { 0, 150, 300 }, new double[] { 0, 150, 300 }, 11.2);
                var (traffic, scheduler) = Make(graph, throughMax: 9);
                foreach (var (lane, exit) in new[] { ("lane:1,0>1,1", "lane:1,1>1,2"), ("lane:1,2>1,1", "lane:1,1>1,0"), ("lane:1,0>1,1", "lane:1,1>2,1") })
                {
                    var waiting = traffic.Spawn(lane, lane == "lane:1,0>1,1" && exit == "lane:1,1>2,1" ? 120 : 127, new SpawnOptions { Speed = 0 });
                    traffic.Retarget(waiting.Id, exit);
                }
                TrafficCar left = null;
                double xAt = double.NaN, sent = 0;
                bool sawGranted = false;
                for (double now = 0; now < 50; now += 0.05)
                {
                    var phase = traffic.Phase(J).Value;
                    if (left == null && now > 1 && phase.Green == "z")
                    {
                        // under the cross street's green: the left at its line and one car the other way, both waiting for the through green
                        left = traffic.Spawn(East, 127, new SpawnOptions { Speed = 0 });
                        traffic.Retarget(left.Id, South);
                        var queued = traffic.Spawn(West, 127, new SpawnOptions { Speed = 0 });
                        traffic.Retarget(queued.Id, WestOut);
                    }
                    if (left != null && double.IsNaN(xAt) && phase.Green == "x") xAt = now;
                    // then one oncoming car, sent at the swept delay into the through green: the gap after it comes near the green's end
                    if (!double.IsNaN(xAt) && sent == 0 && now >= xAt + delay)
                    {
                        var oncoming = traffic.Spawn(West, 75, new SpawnOptions { Speed = 11 });
                        if (oncoming != null) traffic.Retarget(oncoming.Id, WestOut);
                        sent = 1;
                    }
                    Tick(scheduler, now);
                    crossed += Crossed(traffic);
                    if (left != null && left.Edge == East && left.Granted == J && traffic.Phase(J).Value.Green != "x") sawGranted = true;
                }
                if (sawGranted) granted++;
                runs++;
                traffic.Dispose(); scheduler.Dispose();
            }
            string report = Invariant($"{runs} runs, the green ended on a granted left still on its lane in {granted}; crossing ways occupied {crossed}");
            TestContext.WriteLine(report);
            Assert.That(granted, Is.GreaterThan(0), "the scene happens: " + report);
            Assert.That(crossed, Is.Zero, report);
        }
    }
}
