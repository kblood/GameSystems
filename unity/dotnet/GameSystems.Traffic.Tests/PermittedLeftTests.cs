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
        /// other). TrafficRun's entry conflicts count those too, so they are only reported.
        /// </summary>
        static (double longest, string why, int crossed, int conflicts, int entries) Soak(bool permitted, long seed, double seconds)
        {
            var graph = PassRoomTests.Grid(4, 4, 130);
            foreach (var item in graph.Intersections) item.Mode = "signal";
            var standing = new Dictionary<string, double>();
            double longest = 0; string why = "";
            int crossed = 0;
            var report = TrafficRun.Run(new TrafficRunOptions
            {
                Graph = graph, Seconds = seconds, Seed = seed, Quality = Quality.High, Density = 35.0 / 26, ObserverX = 195, ObserverZ = 195, Bicycle = true,
                PermittedLefts = permitted, TrackStuck = false,
                OnStep = (traffic, step, now) =>
                {
                    if (step % 2 != 0) return;
                    var net = traffic.Network;
                    var inside = new Dictionary<string, List<TrafficEdge>>();
                    foreach (var car in traffic.Cars)
                    {
                        var edge = net.Edge(car.Edge);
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
            return (longest, why, crossed, report.Conflicts, report.Entries["signal"]);
        }

        [TestCase(7)]
        [TestCase(1704)]
        public void OnADowntownGridNoCarStandsLongUnderItsGreenAndNoWaysCross(long seed)
        {
            var off = Soak(false, seed, 600);
            var on = Soak(true, seed, 600);
            TestContext.WriteLine(Invariant($"protected only: longest under its green {off.longest:0.0} s ({off.why}); crossing ways occupied {off.crossed}, entry conflicts {off.conflicts}, entries {off.entries}"));
            TestContext.WriteLine(Invariant($"permitted: longest under its green {on.longest:0.0} s ({on.why}); crossing ways occupied {on.crossed}, entry conflicts {on.conflicts}, entries {on.entries}"));
            Assert.That(on.longest, Is.LessThan(20), "a car first at its line stood this long under its own approach's green with a clear box: " + on.why);
            Assert.That(on.crossed, Is.Zero, "two cars on crossing or merging ways in one junction at once");
        }
    }
}
