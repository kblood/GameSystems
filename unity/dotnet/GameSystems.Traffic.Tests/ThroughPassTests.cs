using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static System.FormattableString;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// 0.14.0: a car left standing near the end of its lane (at the stop line, a wreck by the junction) leaves no room to pass it on the
    /// lane. Where the car behind goes straight on and the exit lines up, it passes it on through the junction (a through pass): only on
    /// a green that lasts, with the box and the exit clear and nothing coming into the lane it steps out in, and it is back on its line on
    /// the exit lane. Before 0.14.0 the queue behind such a car stood for good while it was seen.
    /// </summary>
    public class ThroughPassTests
    {
        const double ProxyLength = 4.5, ProxyWidth = 1.9;
        const string Junction = "1,1";
        // in a 3 x 3 grid 150 m apart (lanes 2 m right of the street's line, 8 m short of each junction): the eastbound approach (z 148,
        // x 8 to 142), its straight exit (x 158 on), the oncoming lane beside it (westbound, z 152, from the junction), the opposite
        // approach (westbound into the junction), and the north and south exits
        const string East = "lane:0,1>1,1", Exit = "lane:1,1>2,1", Beside = "lane:1,1>0,1", Opposite = "lane:2,1>1,1", North = "lane:1,1>1,2", South = "lane:1,1>1,0";

        sealed class Seen : TrafficAdapter { public override bool? Visible(TrafficPose pose) => true; }

        static (TrafficSystem traffic, SimulationScheduler scheduler) Make(Quality quality, string mode = "signal", string control = "actuated")
        {
            var graph = PassRoomTests.Grid(3, 3, 150);
            graph.Intersections.First(item => item.Id == Junction).Mode = mode;
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true,
                Adapter = new Seen(), SignalControl = control,
            });
            traffic.SetQuality(quality);
            return (traffic, scheduler);
        }

        static void Tick(SimulationScheduler scheduler, double now) =>
            scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 140, ObserverZ = 150 });

        /// <summary>A car left standing at <paramref name="x"/>, <paramref name="z"/> (on the eastbound approach by default), facing east.</summary>
        static SpatialAgent Left(SimulationScheduler scheduler, double x, double z = 148, string id = "left-car")
        {
            var agent = new SpatialAgent { Id = id, Kind = "parked", Obstacle = true, Stationary = true, Length = 4.4, Pose = new TrafficPose(x, z, Math.PI / 2) };
            scheduler.Spatial.Set(agent.Id, x, z, agent);
            return agent;
        }

        static TrafficCar Car(TrafficSystem traffic, string lane, double s, double speed, string goal)
        {
            var car = traffic.Spawn(lane, s, new SpawnOptions { Speed = speed });
            traffic.Retarget(car.Id, goal);
            return car;
        }

        static double Box(SpatialAgent a, SpatialAgent b, double bl = ProxyLength)
        {
            double worst = double.NegativeInfinity, dx = b.Pose.X - a.Pose.X, dz = b.Pose.Z - a.Pose.Z;
            void Axis(double nx, double nz)
            {
                double Reach(double yaw, double l, double w) => Math.Abs(Math.Sin(yaw) * nx + Math.Cos(yaw) * nz) * l / 2 + Math.Abs(Math.Cos(yaw) * nx - Math.Sin(yaw) * nz) * w / 2;
                worst = Math.Max(worst, Math.Abs(dx * nx + dz * nz) - Reach(a.Pose.Yaw, ProxyLength, ProxyWidth) - Reach(b.Pose.Yaw, bl, ProxyWidth));
            }
            Axis(Math.Sin(a.Pose.Yaw), Math.Cos(a.Pose.Yaw));
            Axis(Math.Cos(a.Pose.Yaw), -Math.Sin(a.Pose.Yaw));
            Axis(Math.Sin(b.Pose.Yaw), Math.Cos(b.Pose.Yaw));
            Axis(Math.Cos(b.Pose.Yaw), -Math.Sin(b.Pose.Yaw));
            return worst;
        }

        /// <summary>The group of the eastbound approach's straight connector.</summary>
        static string Group(TrafficSystem traffic) =>
            traffic.Network.Edge(East).Next.Select(id => traffic.Network.Edge(id)).First(edge => edge.Outgoing == Exit).Group;

        /// <summary>
        /// A car left 6 m short of the stop line (its tail 3.8 m from it, no room to pass on the lane): the two cars queued behind it pass
        /// it through the junction on a green, touch nothing, and are back on their line on the exit lane with a sane place and heading.
        /// </summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void CarsPassACarLeftAtTheStopLineThroughTheJunction(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            var left = Left(scheduler, 136);
            var first = Car(traffic, East, 100, 8, Exit);
            var second = Car(traffic, East, 85, 8, Exit);
            string group = Group(traffic);
            double least = double.PositiveInfinity, between = double.PositiveInfinity, now = 0;
            int begun = 0, onRed = 0;
            bool firstWasOut = false, secondWasOut = false;
            for (; now < 120; now += 0.05)
            {
                bool a = first.Pass?.Through != null, b = second.Pass?.Through != null;
                Tick(scheduler, now);
                foreach (var (car, was) in new[] { (first, a), (second, b) })
                {
                    if (was || car.Pass?.Through == null) continue;
                    begun++;
                    if (traffic.Phase(Junction).Value.Green != group) onRed++;
                }
                firstWasOut |= first.Pass?.Through != null;
                secondWasOut |= second.Pass?.Through != null;
                least = Math.Min(least, Math.Min(Box(first, left, 4.4), Box(second, left, 4.4)));
                between = Math.Min(between, Box(first, second));
                if (first.Edge == Exit && second.Edge == Exit && !first.Steered && !second.Steered && second.Pose.X > 175) break;
            }
            var exit = traffic.Network.Edge(Exit);
            TestContext.Progress.WriteLine(Invariant($"{quality}: after {now:0.0} s first on {first.Edge} at S {first.S:0.0} ({first.Pose.X:0.00}, {first.Pose.Z:0.00}) yaw {first.Pose.Yaw:0.000}, second on {second.Edge} x {second.Pose.X:0.0}; {begun} through passes begun, {traffic.Passes} passes, {traffic.PassesGivenUp} given up, least {least:0.00} m, between {between:0.00} m"));
            Assert.That(firstWasOut && secondWasOut, "both passed it through the junction");
            Assert.That(onRed, Is.EqualTo(0), "never begun but on its green");
            Assert.That(least, Is.GreaterThan(0.1), "neither touched the car left there");
            Assert.That(between, Is.GreaterThan(0.1), "nor each other");
            foreach (var car in new[] { first, second })
            {
                Assert.That(car.Edge, Is.EqualTo(Exit), "back on the exit lane");
                Assert.That(car.S, Is.InRange(0.0, exit.Length), "at a place on it");
                Assert.That(Math.Abs(car.Pose.Z - 148), Is.LessThan(0.6), "on its line");
                Assert.That(Math.Abs(Math.Atan2(Math.Sin(car.Pose.Yaw - Math.PI / 2), Math.Cos(car.Pose.Yaw - Math.PI / 2))), Is.LessThan(0.15), "heading along it");
                Assert.That(car.Pass, Is.Null);
                Assert.That(car.Steered, Is.False);
            }
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// Fixed-time signals: a through pass begins only on its movement's green with time left to reach the line; through the red the car
        /// waits on its lane behind the car left there (never out in the oncoming lane), and gets by on a green.
        /// </summary>
        [Test]
        public void AThroughPassBeginsOnlyOnAGreenWithTimeLeft()
        {
            var (traffic, scheduler) = Make(Quality.High, control: "fixed");
            var left = Left(scheduler, 136);
            var car = Car(traffic, East, 90, 8, Exit);
            string group = Group(traffic);
            double now = 0, least = double.PositiveInfinity, redStand = 0, outOnRed = 0;
            var begins = new List<(string green, double remaining, double toLine)>();
            for (; now < 150; now += 0.05)
            {
                bool was = car.Pass != null;
                Tick(scheduler, now);
                var phase = traffic.Phase(Junction).Value;
                if (!was && car.Pass != null) begins.Add((phase.Green, phase.Remaining, 134 - car.S));
                if (phase.Green != group && car.Pass == null && car.Edge == East && car.Speed < 0.1) redStand += 0.05;
                if (phase.Green != group && car.Pass != null && car.Pass.Back <= 0 && car.Edge == East && car.Pose.Z > 149.5 && car.Speed < 0.1) outOnRed += 0.05;
                least = Math.Min(least, Box(car, left, 4.4));
                if (car.Edge == Exit && !car.Steered && car.Pose.X > 175) break;
            }
            TestContext.Progress.WriteLine(Invariant($"after {now:0.0} s car on {car.Edge} x {car.Pose.X:0.0}; begun {string.Join("; ", begins.Select(b => Invariant($"{b.green ?? "-"} {b.remaining:0.0} s left, {b.toLine:0.0} m to the line")))}; stood {redStand:0.0} s on red, out on red {outOnRed:0.0} s, least {least:0.00} m"));
            Assert.That(begins, Is.Not.Empty, "it passed");
            foreach (var b in begins)
            {
                Assert.That(b.green, Is.EqualTo(group), "on its green");
                Assert.That(b.remaining, Is.GreaterThanOrEqualTo(b.toLine / TrafficSystem.PassSpeed + TrafficSystem.ThroughGreenMargin - 0.1), "with time left to reach the line");
            }
            Assert.That(redStand, Is.GreaterThan(3), "it waited through a red on its lane");
            Assert.That(outOnRed, Is.LessThan(1), "never stood out in the oncoming lane at a red");
            Assert.That(least, Is.GreaterThan(0.1));
            Assert.That(car.Edge, Is.EqualTo(Exit), "it got by on a green");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>A car whose next movement turns (left or right) has no through plan: it stays behind the car left at the line (as 0.10.1's no-room case), no pass.</summary>
        [TestCase(North)]
        [TestCase(South)]
        public void NoThroughPassIntoATurn(string goal)
        {
            var (traffic, scheduler) = Make(Quality.High);
            var left = Left(scheduler, 136);
            var car = Car(traffic, East, 100, 8, goal);
            double least = double.PositiveInfinity, wide = 0;
            for (double now = 0; now < 60; now += 0.05)
            {
                Tick(scheduler, now);
                least = Math.Min(least, Box(car, left, 4.4));
                wide = Math.Max(wide, Math.Abs(car.Pose.Z - 148));
            }
            string turn = traffic.Network.Edge(car.Route.Count > 1 ? car.Route[1] : null)?.Turn;
            TestContext.Progress.WriteLine(Invariant($"{goal} ({turn}): car at ({car.Pose.X:0.00}, {car.Pose.Z:0.00}) on {car.Edge}, {traffic.Passes} passes, least {least:0.00} m, widest {wide:0.00} m"));
            Assert.That(turn, Is.Not.EqualTo("straight"), "its next movement turns");
            Assert.That(traffic.Passes, Is.EqualTo(0));
            Assert.That(car.Edge, Is.EqualTo(East), "it waits on its lane");
            Assert.That(wide, Is.LessThan(0.6), "never out of its line");
            Assert.That(least, Is.GreaterThan(0));
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>A car left in the junction box on the line, or on the exit just beyond it: the through pass never begins and nothing is touched.</summary>
        [TestCase(150.0)]
        [TestCase(160.0)]
        public void AnOccupiedBoxOrExitHoldsTheThroughPassBack(double x)
        {
            var (traffic, scheduler) = Make(Quality.High);
            var left = Left(scheduler, 136);
            var other = Left(scheduler, x, 148, "in-the-way");
            var car = Car(traffic, East, 100, 8, Exit);
            double least = double.PositiveInfinity;
            for (double now = 0; now < 60; now += 0.05)
            {
                Tick(scheduler, now);
                least = Math.Min(least, Math.Min(Box(car, left, 4.4), Box(car, other, 4.4)));
            }
            TestContext.Progress.WriteLine(Invariant($"x {x}: car at ({car.Pose.X:0.00}, {car.Pose.Z:0.00}) on {car.Edge}, {traffic.Passes} passes, least {least:0.00} m"));
            Assert.That(traffic.Passes, Is.EqualTo(0), "no pass it cannot finish");
            Assert.That(car.Edge, Is.EqualTo(East));
            Assert.That(least, Is.GreaterThan(0));
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// Cars on the opposite approach going straight on into the oncoming lane beside (they share the green): the car waits until they
        /// have come through, never meets them, then passes through the junction.
        /// </summary>
        [TestCase(Quality.High, 2)]
        [TestCase(Quality.Minimal, 3)]
        public void TrafficComingIntoTheLaneBesideHoldsItBack(Quality quality, int n)
        {
            var (traffic, scheduler) = Make(quality);
            var left = Left(scheduler, 136);
            var car = Car(traffic, East, 100, 8, Exit);
            var coming = new List<TrafficCar>();
            double now = 0, least = double.PositiveInfinity, leastLeft = double.PositiveInfinity, next = 3, begunAt = double.NaN, lastIn = double.NaN;
            for (; now < 120; now += 0.05)
            {
                // straight through the junction into the lane beside, one every 4 s from 3 s on (when the car has about waited)
                if (coming.Count < n && now >= next) { coming.Add(Car(traffic, Opposite, 20, 12, Beside)); next += 4; }
                Tick(scheduler, now);
                if (double.IsNaN(begunAt) && car.Pass != null) begunAt = now;
                // (the last of them through the junction, into the lane beside)
                if (double.IsNaN(lastIn) && coming.Count == n && coming.All(o => o.Pose.X < 142)) lastIn = now;
                foreach (var o in coming) if (traffic.Cars.Contains(o)) least = Math.Min(least, Box(car, o));
                leastLeft = Math.Min(leastLeft, Box(car, left, 4.4));
                if (car.Edge == Exit && !car.Steered && car.Pose.X > 175 && coming.Count == n) break;
            }
            TestContext.Progress.WriteLine(Invariant($"{quality} {n}: begun {begunAt:0.0} s, the last into the lane beside at {lastIn:0.0} s; after {now:0.0} s car on {car.Edge} x {car.Pose.X:0.0}, oncoming at x {string.Join(", ", coming.Select(o => o.Pose.X.ToString("0", System.Globalization.CultureInfo.InvariantCulture)))}, {traffic.Passes} passes, {traffic.PassesGivenUp} given up, least {least:0.00} m, left {leastLeft:0.00} m"));
            Assert.That(coming.Count, Is.EqualTo(n));
            Assert.That(begunAt, Is.GreaterThan(lastIn), "it began only once they had come into the lane beside");
            Assert.That(least, Is.GreaterThan(0.5), "it never met them");
            Assert.That(leastLeft, Is.GreaterThan(0.1));
            Assert.That(car.Edge, Is.EqualTo(Exit), "it got through after them");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// A yield or stop junction with cars coming up the cross street (straight on, one every 5 s): the through pass begins only while
        /// none is in the box or too close to stop at its line, they never meet, and every car gets through.
        /// </summary>
        [TestCase(Quality.High, "yield")]
        [TestCase(Quality.Minimal, "yield")]
        [TestCase(Quality.High, "stop")]
        public void AtAStopOrYieldJunctionItNeverMeetsCrossTraffic(Quality quality, string mode)
        {
            var (traffic, scheduler) = Make(quality, mode);
            var left = Left(scheduler, 136);
            var car = Car(traffic, East, 100, 8, Exit);
            var cross = new List<TrafficCar>();
            double now = 0, least = double.PositiveInfinity, leastLeft = double.PositiveInfinity, next = 0, through = double.NaN;
            for (; now < 120; now += 0.05)
            {
                // northbound up the cross street (x 152), straight on through the junction
                if (cross.Count < 4 && now >= next) { cross.Add(Car(traffic, "lane:1,0>1,1", 30, 10, "lane:1,1>1,2")); next += 5; }
                Tick(scheduler, now);
                foreach (var o in cross) if (traffic.Cars.Contains(o)) least = Math.Min(least, Box(car, o));
                leastLeft = Math.Min(leastLeft, Box(car, left, 4.4));
                if (double.IsNaN(through) && car.Edge == Exit && !car.Steered) through = now;
                // (it drives on round the grid after: watched while the cross cars come through)
                if (!double.IsNaN(through) && cross.Count == 4 && cross.All(o => o.Pose.Z > 175)) break;
            }
            TestContext.Progress.WriteLine(Invariant($"{quality} {mode}: after {now:0.0} s, on the exit at {through:0.0} s, cross cars at z {string.Join(", ", cross.Select(o => o.Pose.Z.ToString("0", System.Globalization.CultureInfo.InvariantCulture)))}, {traffic.Passes} passes, {traffic.PassesGivenUp} given up, least {least:0.00} m, left {leastLeft:0.00} m"));
            Assert.That(least, Is.GreaterThan(0.5), "it never met them");
            Assert.That(leastLeft, Is.GreaterThan(0.1));
            Assert.That(through, Is.Not.NaN, "it got through onto the exit");
            Assert.That(cross.All(o => o.Pose.Z > 175), "and so did they");
            traffic.Dispose();
            scheduler.Dispose();
        }
    }
}
