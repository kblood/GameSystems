using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static System.FormattableString;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// 0.11.1: a car stopped in the junction box (for a walker at its exit) does not spend the protected arrow of the left-turner
    /// waiting at its line for it. Before, the arrow ran out at its 6 s maximum while the box was blocked, and the turner stood a whole
    /// cycle more (the ~60 s green-light stalls of the game's session meter).
    /// </summary>
    public class GreenHoldTests
    {
        sealed class Ad : TrafficAdapter
        {
            public override bool? Visible(TrafficPose pose) => true;
        }

        const string Junction = "1,1";
        // the eastbound street, whose right turn takes the northbound exit; the northbound street; the westbound one, whose left
        // turn (the protected x:-1 arrow) takes the same exit
        const string East = "lane:0,1>1,1", North = "lane:1,0>1,1", Exit = "lane:1,1>1,2", West = "lane:2,1>1,1";

        static void Tick(SimulationScheduler scheduler, double now) =>
            scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 150, ObserverZ = 150 });

        /// <summary>What happened to the left-turner: when it got into the junction (NaN never), on which of its arrows (1 the first), and what held it at its line on its arrow (s by <see cref="TrafficSystem.HoldReason"/>).</summary>
        sealed class Outcome
        {
            public double Entered = double.NaN;
            public int Arrow;
            public readonly Dictionary<string, double> Held = new Dictionary<string, double>();
            public string Greens = "";
            public string Report => Invariant($"entered {Entered:0.0} s on arrow {Arrow}; held {string.Join(", ", Held.Select(p => Invariant($"{p.Key} {p.Value:0.0} s")))}; greens{Greens}");
        }

        // A signalled junction in a 3 x 3 grid of two-way streets, bicycle bodies. An eastbound car turns right into the northbound
        // exit on the first green (x) and stops in the box for a walker standing on the exit's crossing; the westbound left-turner
        // comes up to its line for the arrow (x:-1) that follows, into the same exit; a northbound car at its red calls z, so the arrow
        // has a rival and runs out at its maximum. The walker steps off <paramref name="walkerLeaves"/> s into the arrow.
        static Outcome Run(double walkerLeaves, bool boxHold = true)
        {
            var graph = PassRoomTests.Grid(3, 3, 150);
            graph.Intersections.First(item => item.Id == Junction).Mode = "signal";
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true, Adapter = new Ad(),
            });
            traffic.SetQuality(Quality.High);
            if (!boxHold) traffic.Signals.Held = null; // as before 0.11.1
            var walker = new SpatialAgent { Id = "walker", Kind = "pedestrian", Obstacle = true, Stationary = true, Length = 0.5, Pose = new TrafficPose(152, 159.6, Math.PI / 2) };
            scheduler.Spatial.Set(walker.Id, walker.Pose.X, walker.Pose.Z, walker);
            var turner = traffic.Spawn(East, 112, new SpawnOptions { Speed = 6 });
            traffic.Retarget(turner.Id, Exit);
            var left = traffic.Spawn(West, 100, new SpawnOptions { Speed = 0 });
            traffic.Retarget(left.Id, Exit);
            var rival = traffic.Spawn(North, 100, new SpawnOptions { Speed = 0 });
            traffic.Retarget(rival.Id, Exit);
            string arrow = traffic.Network.Edge(West).Next.Select(id => traffic.Network.Edge(id)).First(edge => edge.Outgoing == Exit).Group;
            Assert.That(arrow, Is.EqualTo("x:-1"), "the westbound turn into the exit is a protected left");
            var outcome = new Outcome();
            string shown = null;
            double arrowAt = double.NaN;
            bool gone = false;
            for (double now = 0; now < 120 && double.IsNaN(outcome.Entered); now += 0.05)
            {
                Tick(scheduler, now);
                string green = traffic.Phase(Junction).Value.Green;
                if (green != shown)
                {
                    outcome.Greens += Invariant($" {now:0.0} {green ?? "-"}");
                    if (green == arrow && ++outcome.Arrow == 1) arrowAt = now;
                    shown = green;
                }
                if (!gone && now - arrowAt >= walkerLeaves) { scheduler.Spatial.Remove(walker.Id); gone = true; }
                if (green == arrow && traffic.Network.Edge(left.Edge).IsLane && traffic.Network.Edge(left.Edge).Length - left.S < 6)
                {
                    string why = traffic.HoldReason(left) ?? "none";
                    outcome.Held[why] = (outcome.Held.TryGetValue(why, out double t) ? t : 0) + 0.05;
                }
                if (traffic.Network.Edge(left.Edge).IsConnector) outcome.Entered = now;
            }
            traffic.Dispose(); scheduler.Dispose();
            return outcome;
        }

        [TestCase(4)]
        [TestCase(7)]
        public void ACarStoppedInTheBoxDoesNotSpendTheArrowOfTheTurnerBehindIt(double walkerLeaves)
        {
            var outcome = Run(walkerLeaves);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Held.ContainsKey("body") || outcome.Held.ContainsKey("crosser"), Is.True, "the car in the box held the turner at its line on its arrow: " + outcome.Report);
            Assert.That(outcome.Entered, Is.Not.NaN, "the turner gets into the junction: " + outcome.Report);
            Assert.That(outcome.Arrow, Is.EqualTo(1), "on the arrow it waited at, not a whole cycle later: " + outcome.Report);
        }

        [Test]
        public void WithoutTheHoldTheArrowRunsOutWhileTheBoxIsBlocked()
        {
            // the scenario reproduces the stall: with no box hold (0.11.0) the arrow maxes out and the turner waits for the next one
            var outcome = Run(4, boxHold: false);
            TestContext.WriteLine(outcome.Report);
            Assert.That(outcome.Arrow, Is.GreaterThan(1), "the turner missed its first arrow: " + outcome.Report);
        }

        /// <summary>
        /// How long the first x:-1 arrow at the junction stays green: <paramref name="lefts"/> westbound left-turners queued at its line
        /// (into the northbound exit), a northbound car at its red calling z (a rival, so the arrow runs out at its maximum), and when
        /// <paramref name="stationary"/> a car left standing in the box across the turn (a stationary car, which will never clear); with
        /// <paramref name="walker"/> a walker on the exit's crossing for the arrow's first 8 s, so the first turner stops in the box and
        /// the next one waits at the line behind it.
        /// </summary>
        static double ArrowLength(int lefts, bool stationary, bool boxHold = true, bool walker = false)
        {
            var graph = PassRoomTests.Grid(3, 3, 150);
            graph.Intersections.First(item => item.Id == Junction).Mode = "signal";
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true, Adapter = new Ad(),
            });
            traffic.SetQuality(Quality.High);
            if (!boxHold) traffic.Signals.Held = null;
            TrafficCar parked = null;
            if (stationary)
            {
                // an eastbound car turning right into the same exit, made to stand for good once it is inside the box
                parked = traffic.Spawn(East, 126, new SpawnOptions { Speed = 4 });
                traffic.Retarget(parked.Id, Exit);
            }
            for (int i = 0; i < lefts; i++)
            {
                var left = traffic.Spawn(West, 128 - 7 * i, new SpawnOptions { Speed = 0 });
                traffic.Retarget(left.Id, Exit);
            }
            var rival = traffic.Spawn(North, 100, new SpawnOptions { Speed = 0 });
            traffic.Retarget(rival.Id, Exit);
            var person = new SpatialAgent { Id = "walker", Kind = "pedestrian", Obstacle = true, Stationary = true, Length = 0.5, Pose = new TrafficPose(152, 159.6, Math.PI / 2) };
            if (walker) scheduler.Spatial.Set(person.Id, person.Pose.X, person.Pose.Z, person);
            double start = double.NaN, length = double.NaN;
            for (double now = 0; now < 120 && double.IsNaN(length); now += 0.05)
            {
                Tick(scheduler, now);
                if (parked != null && !parked.Stationary && traffic.Network.Edge(parked.Edge).IsConnector && parked.S > 3) traffic.MakeStationary(parked.Id);
                string green = traffic.Phase(Junction).Value.Green;
                if (green == "x:-1" && double.IsNaN(start)) start = now;
                if (walker && now - start >= 8) { scheduler.Spatial.Remove(person.Id); walker = false; }
                if (green != "x:-1" && !double.IsNaN(start)) length = now - start;
            }
            traffic.Dispose(); scheduler.Dispose();
            return length;
        }

        [Test]
        public void ACarLeftStandingInTheBoxDoesNotHoldTheArrow()
        {
            // review fix: only a blocker that will clear holds the arrow; a stationary car never will
            double length = ArrowLength(1, stationary: true);
            Assert.That(length, Is.EqualTo(6.1).Within(0.2), "the arrow runs out at its maximum");
        }

        [Test]
        public void TheArrowsOwnQueueDoesNotStretchIt()
        {
            // review fix: the left-turners ahead in the box on the same arrow are its queue discharging, not blockers (also when the
            // first of them stops in the box for a walker at the exit and the next waits at the line behind it)
            double held = ArrowLength(4, stationary: false, walker: true), plain = ArrowLength(4, stationary: false, boxHold: false, walker: true);
            TestContext.WriteLine(Invariant($"arrow with the box hold {held:0.0} s, without {plain:0.0} s"));
            Assert.That(held, Is.EqualTo(plain).Within(0.06), "the same arrow as with no hold at all");
        }

        static SignalController Arrow(double heldMax)
        {
            var plan = new SignalPlanConfig { Rest = "last", NoPedestrian = true };
            plan.Stages.Add(new SignalStageConfig { Id = "x", Green = "x", Min = 6, Max = 14, Gap = 2.4, Clear = 1 });
            plan.Stages.Add(new SignalStageConfig { Id = "x:-1", Green = "x:-1", Min = 3.1, Max = 6, Gap = 1.4, Clear = 1 });
            return new SignalController(plan, new SignalControllerOptions { HeldMax = heldMax });
        }

        // the time (s) stage x:-1, called and extended by a car at its line and, when held, held throughout, keeps its green against a call for x
        static double ArrowRuns(bool held, double heldMax)
        {
            var controller = Arrow(heldMax);
            var readings = new Dictionary<string, SignalReading> { ["x:-1"] = new SignalReading(true, true) { Held = held }, ["x"] = new SignalReading(true, false) };
            double start = double.NaN;
            for (double now = 0; now < 120; now += 0.1)
            {
                controller.Advance(now, readings);
                string green = controller.Phase().Green;
                if (green == "x:-1" && double.IsNaN(start)) start = now;
                if (green != "x:-1" && !double.IsNaN(start)) return now - start;
            }
            return double.PositiveInfinity;
        }

        [Test]
        public void AHeldArrowKeepsItsGreenOnlyUpToHeldMax()
        {
            double plain = ArrowRuns(false, 10), held = ArrowRuns(true, 10), off = ArrowRuns(true, 0);
            Assert.That(plain, Is.EqualTo(6.1).Within(0.15), "an arrow a car keeps extending runs out at its maximum");
            Assert.That(held, Is.EqualTo(16.1).Within(0.15), "held, it keeps its green HeldMax longer, and no more");
            Assert.That(off, Is.EqualTo(plain).Within(0.01), "HeldMax 0: a held reading changes nothing");
        }

        [Test]
        public void HeldTimeSurvivesASnapshot()
        {
            var controller = Arrow(10);
            var readings = new Dictionary<string, SignalReading> { ["x:-1"] = new SignalReading(true, true) { Held = true }, ["x"] = new SignalReading(true, false) };
            double now = 0;
            for (; controller.Phase().Green != "x:-1"; now += 0.1) controller.Advance(now, readings);
            for (double until = now + 8; now < until; now += 0.1) controller.Advance(now, readings);
            var saved = controller.Snapshot();
            Assert.That(saved.HeldUsed, Is.GreaterThan(0));
            var copy = Arrow(10).Restore(saved);
            for (double until = now + 30; now < until; now += 0.1)
            {
                controller.Advance(now, readings);
                copy.Advance(now, readings);
                Assert.That(copy.Phase().Green, Is.EqualTo(controller.Phase().Green), Invariant($"at {now:0.0} s"));
            }
        }
    }
}
