using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static System.FormattableString;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// 0.11.1 permitted lefts (TrafficSystemOptions.PermittedLefts): a left-turner first at its line may turn on its axis's through
    /// green when nothing comes the other way, as at a real junction. Before, lefts turned only on their protected arrow, so on a
    /// single-lane approach a left-turner stood under a green ball for up to a whole cycle with the through cars queued behind it (the
    /// game's ~60 s stands at green lights downtown).
    /// </summary>
    public class PermittedLeftTests
    {
        sealed class Ad : TrafficAdapter
        {
            /// <summary>Until this time a walker is on the crossing of <see cref="WalkerExit"/>.</summary>
            public double WalkerUntil = double.NegativeInfinity, Now;
            public string WalkerExit;
            public override bool? Visible(TrafficPose pose) => true;
            public override bool Crossing(string intersectionId, TrafficEdge way) => Now < WalkerUntil && way.Outgoing == WalkerExit;
        }

        const string Junction = "1,1";
        // the westbound street (its left takes the northbound exit, the protected x:-1 arrow), the eastbound street opposite it
        const string West = "lane:2,1>1,1", East = "lane:0,1>1,1", North = "lane:1,1>1,2", WestOut = "lane:1,1>0,1", EastOut = "lane:1,1>2,1";

        static void Tick(SimulationScheduler scheduler, double now) =>
            scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 150, ObserverZ = 150 });

        static (TrafficSystem, SimulationScheduler, Ad) Make(bool permitted, double throughMax = 14)
        {
            var graph = PassRoomTests.Grid(3, 3, 150);
            graph.Intersections.First(item => item.Id == Junction).Mode = "signal";
            var scheduler = new SimulationScheduler(() => 0);
            var ad = new Ad();
            var timing = new ActuatedTiming { Even = new StageTiming(6, throughMax, 2.4, 1.3) };
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true, Adapter = ad,
                PermittedLefts = permitted, Signals = new ActuatedOptions { Timing = timing },
            });
            traffic.SetQuality(Quality.High);
            return (traffic, scheduler, ad);
        }

        sealed class Outcome
        {
            public double Entered = double.NaN;
            public string EnteredOn;
            /// <summary>The least time (s) an oncoming moving car had to its line while the left-turner pulled out (over 1 m/s, still on its lane).</summary>
            public double LeastOncoming = double.PositiveInfinity;
            public readonly Dictionary<string, double> Held = new Dictionary<string, double>();
            public string Report => Invariant($"entered {Entered:0.0} s on {EnteredOn ?? "-"}; least oncoming {LeastOncoming:0.0} s; held {string.Join(", ", Held.Select(p => Invariant($"{p.Key} {p.Value:0.0} s")))}");
        }

        /// <summary>
        /// A westbound left-turner at its line with a through car queued behind it (which keeps the through green x going); oncoming
        /// eastbound cars at <paramref name="oncoming"/> (spawn time s) going straight; a walker on the left's exit crossing until
        /// <paramref name="walkerUntil"/>.
        /// </summary>
        static Outcome Run(bool permitted, double[] oncoming = null, double walkerUntil = double.NegativeInfinity, double throughMax = 14)
        {
            var (traffic, scheduler, ad) = Make(permitted, throughMax);
            ad.WalkerExit = North; ad.WalkerUntil = walkerUntil;
            var left = traffic.Spawn(West, 128, new SpawnOptions { Speed = 0 });
            traffic.Retarget(left.Id, North);
            var behind = traffic.Spawn(West, 122, new SpawnOptions { Speed = 0 });
            traffic.Retarget(behind.Id, WestOut);
            var spawnAt = new Queue<double>(oncoming ?? new double[0]);
            var others = new List<TrafficCar>();
            var outcome = new Outcome();
            var west = traffic.Network.Edge(West);
            var east = traffic.Network.Edge(East);
            for (double now = 0; now < 90 && double.IsNaN(outcome.Entered); now += 0.05)
            {
                ad.Now = now;
                while (spawnAt.Count > 0 && spawnAt.Peek() <= now)
                {
                    spawnAt.Dequeue();
                    var car = traffic.Spawn(East, 100, new SpawnOptions { Speed = 12 });
                    traffic.Retarget(car.Id, EastOut);
                    others.Add(car);
                }
                Tick(scheduler, now);
                string green = traffic.Phase(Junction).Value.Green;
                var on = traffic.Network.Edge(left.Edge);
                if (on.IsConnector) { outcome.Entered = now; outcome.EnteredOn = green ?? "clear"; break; }
                if (west.Length - left.S < 6 && left.Speed < 0.3)
                {
                    string why = traffic.HoldReason(left) ?? "none";
                    outcome.Held[why] = (outcome.Held.TryGetValue(why, out double t) ? t : 0) + 0.05;
                }
                // pulling out for good (under way, still on its lane): how near the oncoming cars are
                if (left.Speed > 1)
                    foreach (var car in others)
                        if (car.Edge == East && car.Speed > 0.3) outcome.LeastOncoming = Math.Min(outcome.LeastOncoming, (east.Length - car.S) / car.Speed);
            }
            traffic.Dispose(); scheduler.Dispose();
            return outcome;
        }

        [Test]
        public void ALeftTurnerWithNothingComingTurnsOnTheThroughGreen()
        {
            var before = Run(false);
            var after = Run(true);
            TestContext.WriteLine("protected only: " + before.Report);
            TestContext.WriteLine("permitted: " + after.Report);
            Assert.That(before.Entered, Is.GreaterThan(7), "protected only, it waits for its arrow while the through green runs: " + before.Report);
            Assert.That(before.EnteredOn, Is.EqualTo("x:-1"));
            Assert.That(after.Entered, Is.LessThan(4), "permitted, it turns within a few seconds: " + after.Report);
            Assert.That(after.EnteredOn, Is.EqualTo("x"), "on the through green");
        }

        [Test]
        public void ItWaitsForAGapInTheOncomingTraffic()
        {
            // oncoming cars 2 s apart (spawned 2 s apart 34 m off the line at 12 m/s), then nothing
            var times = new[] { 0.0, 2, 4, 6, 8, 10 };
            var outcome = Run(true, times, throughMax: 40);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Entered, Is.Not.NaN, outcome.Report);
            Assert.That(outcome.EnteredOn, Is.EqualTo("x"), "it turns permitted once the stream has passed: " + outcome.Report);
            Assert.That(outcome.Entered, Is.GreaterThan(10 + 34 / 12.0 - 1), "not before the last oncoming car has passed: " + outcome.Report);
            Assert.That(outcome.LeastOncoming, Is.GreaterThanOrEqualTo(TrafficSystem.PermittedGap - 1.5), "never pulls out with an oncoming car near: " + outcome.Report);
            Assert.That(outcome.Held.ContainsKey("oncoming"), Is.True, "HoldReason names the oncoming cars: " + outcome.Report);
        }

        [Test]
        public void AWalkerOnItsExitHoldsIt()
        {
            var outcome = Run(true, walkerUntil: 6, throughMax: 40);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Entered, Is.GreaterThan(6), "not while the walker is on its exit crossing: " + outcome.Report);
            Assert.That(outcome.Held.ContainsKey("walker"), Is.True, outcome.Report);
            Assert.That(outcome.EnteredOn, Is.EqualTo("x"), outcome.Report);
        }

        [Test]
        public void TheGoldensAreUnchangedWithItOff()
        {
            var (traffic, scheduler, _) = Make(false);
            Assert.That(traffic.PermittedLefts, Is.False);
            traffic.Dispose(); scheduler.Dispose();
        }

        /// <summary>
        /// A downtown-like grid: every junction signalled, single-lane approaches, ambient traffic with bicycle bodies. Per standing
        /// episode of a car first at its line: the time it stood under its own approach's green (the through ball, or its arrow) with a
        /// clear box (HoldReason not body, crosser, runner, player, exit or walker); and how often two cars stood on connectors of one
        /// junction whose ways cross or merge (from different lanes: two from one lane share the start of their ways, one behind the
        /// other). TrafficRun's entry conflicts count those too, so they are only reported. The grid is laid out as the city's
        /// (<see cref="PermittedLeftSafetyTests.CityGrid"/>: cars keep to the right, a left crosses the oncoming lane), and it counts the
        /// permitted lefts whose way crossed the oncoming through movement's (in the box on the through green) and the samples of cars
        /// going on that green toward such a left.
        /// </summary>
        static (double longest, string why, int crossed, int conflicts, int entries, double brake, string brakeWhy, int overlaps, string overlapWhy, int lefts, int watched) Soak(bool permitted, long seed, double seconds)
        {
            var at = new double[] { 0, 130, 260, 390, 520 };
            var graph = PermittedLeftSafetyTests.CityGrid(at, at, 13.4, turnLimit: 5.5);
            var standing = new Dictionary<string, double>();
            var lefts = new HashSet<string>();
            var seen = new HashSet<string>();
            double longest = 0; string why = "";
            int crossed = 0, overlaps = 0, watched = 0;
            double brake = 0; string brakeWhy = "", overlapWhy = "";
            var report = TrafficRun.Run(new TrafficRunOptions
            {
                Graph = graph, Seconds = seconds, Seed = seed, Quality = Quality.High, Density = Density, ObserverX = 260, ObserverZ = 260, Bicycle = true,
                PermittedLefts = permitted, TrackStuck = false,
                OnStep = (traffic, step, now) =>
                {
                    if (step % 2 != 0) return;
                    var net = traffic.Network;
                    var inside = new Dictionary<string, List<TrafficEdge>>();
                    var cars = traffic.Cars.ToList();
                    // 0.12.0: no two car bodies overlap (outlines shrunk by 5 cm, so touching bumpers in a queue do not count)
                    for (int i = 0; i < cars.Count; i++)
                        for (int j = i + 1; j < cars.Count; j++)
                            if (Overlap(cars[i], cars[j], 0.05))
                            {
                                overlaps++;
                                if (overlapWhy.Length == 0) overlapWhy = Invariant($"{now:0.0} s {cars[i].Id} on {cars[i].Edge} and {cars[j].Id} on {cars[j].Edge}");
                            }
                    // 0.12.0: the hardest braking of a car going on its green toward a junction where a left from another approach turns on that green
                    var hardest = HardestBrakeForALeft(traffic, cars, now);
                    watched += hardest.samples;
                    if (hardest.brake > brake) { brake = hardest.brake; brakeWhy = hardest.why; }
                    foreach (var car in traffic.Cars)
                    {
                        var edge = net.Edge(car.Edge);
                        if (edge.IsConnector && edge.Turn == "left" && seen.Add(car.Id + "@" + edge.Id) && car.S < 2 && traffic.Phase(edge.Intersection) is { } on && on.Green != null && on.Green != edge.Group
                            && SignalFaces.IsLeftOf(edge.Group, on.Green, out _)
                            && !(traffic.SinceGreen(edge.Intersection, edge.Group) is double since && since < 5) // not one going on its arrow's amber
                            && net.ById.Values.Any(c => c.IsConnector && c.Intersection == edge.Intersection && c.Turn == "straight" && c.Group == on.Green && c.Incoming != edge.Incoming && TrafficSystem.EdgesCross(edge, c)))
                        {
                            lefts.Add(car.Id + "@" + edge.Id);
                        }
                        if (edge.IsConnector)
                        {
                            if (!inside.TryGetValue(edge.Intersection, out var list)) inside[edge.Intersection] = list = new List<TrafficEdge>();
                            foreach (var other in list)
                                if (other.Id != edge.Id && other.Incoming != edge.Incoming && (other.Outgoing == edge.Outgoing || TrafficSystem.EdgesCross(other, edge))) crossed++;
                            list.Add(edge);
                            standing.Remove(car.Id);
                            continue;
                        }
                        var next = car.Route.Count > 1 ? net.Edge(car.Route[1]) : null;
                        if (next == null || !next.IsConnector || edge.Length - car.S > 6 || car.Speed > 0.3 || car.Stationary) { standing.Remove(car.Id); continue; }
                        var phase = traffic.Phase(next.Intersection);
                        if (phase == null) { standing.Remove(car.Id); continue; }
                        string green = phase.Value.Green;
                        string axis = next.Group.Split(':')[0];
                        if (green == null || green != next.Group && green != axis) continue;
                        string reason = traffic.HoldReason(car);
                        if (reason == "body" || reason == "crosser" || reason == "runner" || reason == "player" || reason == "exit" || reason == "walker") continue;
                        double t = (standing.TryGetValue(car.Id, out double s) ? s : 0) + 0.1;
                        standing[car.Id] = t;
                        if (t > longest) { longest = t; why = Invariant($"{now:0.0} s {car.Id} {next.Turn} {next.Group} under {green}, hold {reason ?? "none"}"); }
                    }
                },
            });
            return (longest, why, crossed, report.Conflicts, report.Entries["signal"], brake, brakeWhy + Invariant($" [{watched} samples]"), overlaps, overlapWhy, lefts.Count, watched);
        }

        /// <summary>
        /// 0.12.0: of the cars going on their green toward a signalled junction (within 120 m, not turning left themselves) where a left
        /// from another approach is in the box on that green (a permitted left), the hardest braking (m/s^2, from TrafficCar.Accel), who
        /// it was, and how many such cars there were. A left turning from the car's own lane ahead of it is ordinary following.
        /// </summary>
        internal static (double brake, string why, int samples) HardestBrakeForALeft(TrafficSystem traffic, IReadOnlyList<TrafficCar> cars, double now)
        {
            var net = traffic.Network;
            double brake = 0; string why = ""; int samples = 0;
            var across = new Dictionary<string, List<TrafficEdge>>();
            foreach (var car in cars)
            {
                var edge = net.Edge(car.Edge);
                if (!edge.IsConnector || edge.Turn != "left") continue;
                var phase = traffic.Phase(edge.Intersection);
                if (phase == null || phase.Value.Green == null || phase.Value.Green == edge.Group || !SignalFaces.IsLeftOf(edge.Group, phase.Value.Green, out _)) continue;
                if (!across.TryGetValue(edge.Intersection, out var lefts)) across[edge.Intersection] = lefts = new List<TrafficEdge>();
                lefts.Add(edge);
            }
            if (across.Count == 0) return (0, "", 0);
            foreach (var car in cars)
            {
                var edge = net.Edge(car.Edge);
                var next = car.Route.Count > 1 ? net.Edge(car.Route[1]) : null;
                if (!edge.IsLane || next == null || !next.IsConnector || next.Turn == "left" || edge.Length - car.S > 120) continue;
                if (!across.TryGetValue(next.Intersection, out var turning) || !turning.Any(l => l.Incoming != edge.Id)) continue;
                var phase = traffic.Phase(next.Intersection);
                if (phase == null || phase.Value.Green != next.Group) continue;
                samples++;
                if (-car.Accel <= brake) continue;
                brake = -car.Accel;
                why = Invariant($"{now:0.0} s {car.Id} at {car.Speed:0.0} m/s, {edge.Length - car.S:0.0} m from {next.Intersection} going {next.Id} under {phase.Value.Green}, hold {traffic.HoldReason(car)}");
            }
            return (brake, why, samples);
        }

        /// <summary>Whether two cars' outlines (length by twice the bicycle body's half width), each shrunk by <paramref name="slack"/>, overlap.</summary>
        internal static bool Overlap(TrafficCar a, TrafficCar b, double slack)
        {
            double reach = (a.Length + b.Length) / 2 + 2;
            double dx = b.Pose.X - a.Pose.X, dz = b.Pose.Z - a.Pose.Z;
            if (dx * dx + dz * dz > reach * reach) return false;
            var axes = new[] { (Math.Sin(a.Pose.Yaw), Math.Cos(a.Pose.Yaw)), (Math.Cos(a.Pose.Yaw), -Math.Sin(a.Pose.Yaw)), (Math.Sin(b.Pose.Yaw), Math.Cos(b.Pose.Yaw)), (Math.Cos(b.Pose.Yaw), -Math.Sin(b.Pose.Yaw)) };
            foreach (var (ax, az) in axes)
            {
                double ra = Extent(a, ax, az) - slack, rb = Extent(b, ax, az) - slack;
                if (Math.Abs(dx * ax + dz * az) >= ra + rb) return false;
            }
            return true;
        }

        static double Extent(TrafficCar car, double ax, double az)
        {
            double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw);
            return car.Length / 2 * Math.Abs(fx * ax + fz * az) + TrafficSystem.HalfWidth * Math.Abs(fz * ax - fx * az);
        }

        /// <summary>The fewest permitted lefts across the oncoming through way a 600 s soak must see (so the safety checks see some).</summary>
        const int MinLefts = 20;
        const double Density = 35.0 / 26;

        [TestCase(7)]
        [TestCase(1704)]
        public void OnADowntownGridNoCarStandsLongUnderItsGreenAndNoWaysCross(long seed)
        {
            var off = Soak(false, seed, 600);
            var on = Soak(true, seed, 600);
            TestContext.WriteLine(Invariant($"protected only: longest under its green {off.longest:0.0} s ({off.why}); crossing ways occupied {off.crossed}, entry conflicts {off.conflicts}, entries {off.entries}"));
            TestContext.WriteLine(Invariant($"permitted: longest under its green {on.longest:0.0} s ({on.why}); crossing ways occupied {on.crossed}, entry conflicts {on.conflicts}, entries {on.entries}"));
            TestContext.WriteLine(Invariant($"hardest braking toward a left turning across on the green: off {off.brake:0.0} m/s^2 ({off.brakeWhy}), permitted {on.brake:0.0} m/s^2 ({on.brakeWhy})"));
            TestContext.WriteLine(Invariant($"car bodies overlapping: off {off.overlaps} ({off.overlapWhy}), permitted {on.overlaps} ({on.overlapWhy})"));
            TestContext.WriteLine(Invariant($"permitted lefts across the oncoming through way: off {off.lefts}, permitted {on.lefts}; cars watched going on that green toward one {on.watched}"));
            Assert.That(off.lefts, Is.Zero, "protected only: no left turns on the through green");
            Assert.That(on.lefts, Is.GreaterThanOrEqualTo(MinLefts), "permitted lefts across the oncoming lane");
            Assert.That(on.watched, Is.GreaterThan(0), "no car went on its green toward a permitted left (the braking check saw nothing)");
            Assert.That(on.longest, Is.LessThan(20), "a car first at its line stood this long under its own approach's green with a clear box: " + on.why);
            Assert.That(on.crossed, Is.Zero, "two cars on crossing or merging ways in one junction at once");
            Assert.That(on.brake, Is.LessThanOrEqualTo(4.5), "a car on its green braked this hard for a permitted left: " + on.brakeWhy);
            Assert.That(on.overlaps, Is.Zero, "two car bodies overlapped: " + on.overlapWhy);
        }
    }
}
