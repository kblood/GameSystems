using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// 0.10.0: a car stood behind something that stands for good in its lane (a car the host left there: OpenCity's driver who bailed out,
    /// a wreck) passes it through the lane beside it, the oncoming one too, once that is clear, and is back on its lane beyond it. Before
    /// 0.10.0 it stood there for good, and so did every car behind it (OpenCity's play session: two cars and the player's hatch stood 150 s).
    /// </summary>
    public class PassTests
    {
        const double ProxyLength = 4.5, ProxyWidth = 1.9;

        /// <summary>A street 400 m long along +z, one lane each way: ours at x 0, the oncoming one at x -3.3 (to the left).</summary>
        static LaneGraph Street()
        {
            var graph = new LaneGraph();
            graph.Nodes.Add(new LaneNode { Id = "a", X = 0, Z = 0 });
            graph.Nodes.Add(new LaneNode { Id = "b", X = 0, Z = 400 });
            graph.Nodes.Add(new LaneNode { Id = "c", X = -3.3, Z = 400 });
            graph.Nodes.Add(new LaneNode { Id = "d", X = -3.3, Z = 0 });
            graph.Edges.Add(new LaneEdge
            {
                Id = "lane:street#0", Kind = "lane", From = "a", To = "b", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1,
                LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "collector",
            });
            graph.Edges.Add(new LaneEdge
            {
                Id = "lane:back#0", Kind = "lane", From = "c", To = "d", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = -1,
                LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "collector",
            });
            return graph;
        }

        sealed class Seen : TrafficAdapter { public override bool? Visible(TrafficPose pose) => true; }

        static (TrafficSystem traffic, SimulationScheduler scheduler) Make(Quality quality, LaneGraph graph = null)
        {
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph ?? Street(), Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true,
                Adapter = new Seen(),
            });
            traffic.SetQuality(quality);
            return (traffic, scheduler);
        }

        /// <summary>A car the host left standing (OpenCity's "parked" agent: a car the player or a driver left, a wreck).</summary>
        static SpatialAgent Left(SimulationScheduler scheduler, double x, double z, string id = "left-car", double yaw = 0)
        {
            var agent = new SpatialAgent { Id = id, Kind = "parked", Obstacle = true, Stationary = true, Length = 4.4, Pose = new TrafficPose(x, z, yaw) };
            scheduler.Spatial.Set(agent.Id, x, z, agent);
            return agent;
        }

        static double Gap(TrafficCar a, SpatialAgent b, double length) =>
            PullOutBox(a.Pose.X, a.Pose.Z, a.Pose.Yaw, ProxyLength, ProxyWidth, b.Pose.X, b.Pose.Z, b.Pose.Yaw, length, ProxyWidth);

        /// <summary>The separation of two boxes on the ground (m; negative: overlap).</summary>
        static double PullOutBox(double ax, double az, double ayaw, double al, double aw, double bx, double bz, double byaw, double bl, double bw)
        {
            double worst = double.NegativeInfinity, dx = bx - ax, dz = bz - az;
            void Axis(double nx, double nz)
            {
                double Reach(double yaw, double l, double w) => Math.Abs(Math.Sin(yaw) * nx + Math.Cos(yaw) * nz) * l / 2 + Math.Abs(Math.Cos(yaw) * nx - Math.Sin(yaw) * nz) * w / 2;
                worst = Math.Max(worst, Math.Abs(dx * nx + dz * nz) - Reach(ayaw, al, aw) - Reach(byaw, bl, bw));
            }
            Axis(Math.Sin(ayaw), Math.Cos(ayaw));
            Axis(Math.Cos(ayaw), -Math.Sin(ayaw));
            Axis(Math.Sin(byaw), Math.Cos(byaw));
            Axis(Math.Cos(byaw), -Math.Sin(byaw));
            return worst;
        }

        static void Tick(SimulationScheduler scheduler, double now) =>
            scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 0, ObserverZ = 100 });

        /// <summary>A car left square in the lane: the car behind (and the one behind that) waits, passes it on the left and is back on its lane beyond it.</summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void CarsPassACarLeftInTheirLane(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            var left = Left(scheduler, 0, 100);
            var first = traffic.Spawn("lane:street#0", 60, new SpawnOptions { Speed = 8 });
            var second = traffic.Spawn("lane:street#0", 45, new SpawnOptions { Speed = 8 });
            double least = double.PositiveInfinity, between = double.PositiveInfinity, now = 0;
            for (; now < 60; now += 0.05)
            {
                Tick(scheduler, now);
                least = Math.Min(least, Math.Min(Gap(first, left, 4.4), Gap(second, left, 4.4)));
                between = Math.Min(between, PullOutBox(first.Pose.X, first.Pose.Z, first.Pose.Yaw, ProxyLength, ProxyWidth, second.Pose.X, second.Pose.Z, second.Pose.Yaw, ProxyLength, ProxyWidth));
                if (first.Pose.Z > 140 && second.Pose.Z > 140 && !first.Steered && !second.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality}: both by after {now:0.0} s, {traffic.Passes} passes, least gap {least:0.00} m, between {between:0.00} m"));
            Assert.That(first.Pose.Z, Is.GreaterThan(140), "the first car got by");
            Assert.That(second.Pose.Z, Is.GreaterThan(140), "and the one behind it");
            Assert.That(traffic.Passes, Is.EqualTo(2));
            Assert.That(traffic.PassesGivenUp, Is.EqualTo(0));
            Assert.That(least, Is.GreaterThan(0.1), "neither touches the car left there");
            Assert.That(between, Is.GreaterThan(0.1), "nor each other");
            Assert.That(first.Edge, Is.EqualTo("lane:street#0"), "back on its own lane");
            Assert.That(Math.Abs(first.Pose.X), Is.LessThan(0.6), "and on its line");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>An oncoming car on its way: the car waits behind the one left there until it has gone by, then passes; they never meet.</summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void CarWaitsForOncomingTrafficBeforeItPasses(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            var left = Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 85, new SpawnOptions { Speed = 0 });
            // the oncoming lane runs from z 400 down: S 240 is z 160, 60 m ahead of the car left there, at 10 m/s
            var oncoming = traffic.Spawn("lane:back#0", 225, new SpawnOptions { Speed = 10 });
            double least = double.PositiveInfinity, now = 0, passedAt = double.NaN;
            for (; now < 60; now += 0.05)
            {
                Tick(scheduler, now);
                if (traffic.Cars.Contains(oncoming))
                    least = Math.Min(least, PullOutBox(car.Pose.X, car.Pose.Z, car.Pose.Yaw, ProxyLength, ProxyWidth, oncoming.Pose.X, oncoming.Pose.Z, oncoming.Pose.Yaw, ProxyLength, ProxyWidth));
                if (double.IsNaN(passedAt) && car.Steered) passedAt = now;
                if (car.Pose.Z > 140 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality}: stepped out at {passedAt:0.0} s, by after {now:0.0} s, oncoming least {least:0.00} m, it at z {oncoming.Pose.Z:0}"));
            Assert.That(car.Pose.Z, Is.GreaterThan(140), "it got by");
            Assert.That(least, Is.GreaterThan(0.5), "it never met the oncoming car");
            Assert.That(passedAt, Is.GreaterThan(TrafficSystem.PassDelay), "it waited before it stepped out");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>A car parked at the kerb (2.85 m off the lane's line) is not in the way: a car drives on by at its pace, no pass.</summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void ACarParkedAtTheKerbIsNotPassed(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            Left(scheduler, 2.85, 100);
            var car = traffic.Spawn("lane:street#0", 60, new SpawnOptions { Speed = 10 });
            double slowest = double.PositiveInfinity;
            for (double now = 0; now < 10; now += 0.05)
            {
                Tick(scheduler, now);
                if (car.Pose.Z > 80 && car.Pose.Z < 115) slowest = Math.Min(slowest, car.Speed);
            }
            Assert.That(traffic.Passes, Is.EqualTo(0));
            Assert.That(slowest, Is.GreaterThan(8), "it did not slow for it");
            Assert.That(car.Pose.Z, Is.GreaterThan(140));
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>The player's car standing in the lane is not passed this way (the standoff handles it): the car waits behind it.</summary>
        [Test]
        public void ThePlayersCarIsNotPassedThisWay()
        {
            var (traffic, scheduler) = Make(Quality.High);
            var me = new SpatialAgent { Id = "player-car", Kind = "player-car", Obstacle = true, Stationary = true, Length = 4.05, Width = 2.0, Pose = new TrafficPose(0, 100, 0) };
            scheduler.Spatial.Set(me.Id, 0, 100, me);
            traffic.Spawn("lane:street#0", 70, new SpawnOptions { Speed = 8 });
            for (double now = 0; now < 20; now += 0.05) Tick(scheduler, now);
            Assert.That(traffic.Passes, Is.EqualTo(0));
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>0.10.1: two cars left nose to tail (no room to turn in between): passed in one go, neither touched.</summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void TwoCarsLeftNoseToTailArePassedInOneGo(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            var a = Left(scheduler, 0, 100, "left-a");
            var b = Left(scheduler, 0.3, 107.5, "left-b");
            var car = traffic.Spawn("lane:street#0", 60, new SpawnOptions { Speed = 8 });
            double least = double.PositiveInfinity, now = 0;
            for (; now < 60; now += 0.05)
            {
                Tick(scheduler, now);
                least = Math.Min(least, Math.Min(Gap(car, a, 4.4), Gap(car, b, 4.4)));
                if (car.Pose.Z > 150 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality}: by after {now:0.0} s, {traffic.Passes} passes, {traffic.PassesGivenUp} given up, least gap {least:0.00} m"));
            Assert.That(car.Pose.Z, Is.GreaterThan(150), "it got by both");
            Assert.That(traffic.Passes, Is.EqualTo(1), "in one go");
            Assert.That(traffic.PassesGivenUp, Is.EqualTo(0));
            Assert.That(least, Is.GreaterThan(0.1), "neither touched");
            Assert.That(Math.Abs(car.Pose.X), Is.LessThan(0.6), "back on its line");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// 0.10.1: an oncoming car 110 m off at the limit (beyond the old 70 m look) is still waited for: the pass takes about 8 s, in which
        /// it comes 100 m. They never meet.
        /// </summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void AnOncomingCarFurtherThanSeventyMetresIsWaitedFor(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 88, new SpawnOptions { Speed = 0 });
            TrafficCar oncoming = null;
            double least = double.PositiveInfinity, now = 0, steppedAt = double.NaN;
            for (; now < 60; now += 0.05)
            {
                // the oncoming car comes on at z 260 at the limit, 2 s before the car has waited: about 145 m off when it may pass
                if (oncoming == null && now >= TrafficSystem.PassDelay - 2) oncoming = traffic.Spawn("lane:back#0", 400 - 260, new SpawnOptions { Speed = 13.4 });
                Tick(scheduler, now);
                if (oncoming != null && traffic.Cars.Contains(oncoming))
                    least = Math.Min(least, PullOutBox(car.Pose.X, car.Pose.Z, car.Pose.Yaw, ProxyLength, ProxyWidth, oncoming.Pose.X, oncoming.Pose.Z, oncoming.Pose.Yaw, ProxyLength, ProxyWidth));
                if (double.IsNaN(steppedAt) && car.Steered) steppedAt = now;
                if (car.Pose.Z > 140 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality}: stepped out at {steppedAt:0.0} s, by after {now:0.0} s, oncoming least {least:0.00} m, {traffic.PassesGivenUp} given up"));
            Assert.That(car.Pose.Z, Is.GreaterThan(140), "it got by in the end");
            Assert.That(least, Is.GreaterThan(0.5), "it never met the oncoming car");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>0.10.1: a car left where the lane ends too soon to pass it: the car behind comes up to it as before (no stand-back), no pass.</summary>
        [Test]
        public void NoStandBackWhereThereIsNoRoomToPass()
        {
            var (traffic, scheduler) = Make(Quality.High);
            var left = Left(scheduler, 0, 394);
            var car = traffic.Spawn("lane:street#0", 350, new SpawnOptions { Speed = 8 });
            for (double now = 0; now < 20; now += 0.05) Tick(scheduler, now);
            double gap = Gap(car, left, 4.4);
            TestContext.Progress.WriteLine(FormattableString.Invariant($"stood {gap:0.00} m behind it, {traffic.Passes} passes"));
            Assert.That(traffic.Passes, Is.EqualTo(0));
            Assert.That(gap, Is.LessThan(4), "it came up to it");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>0.10.1: a car given a steered goal mid-pass (a lent police unit) drops the pass: its corridor and sidestep are its own again.</summary>
        [Test]
        public void ASteeredGoalDropsThePass()
        {
            var (traffic, scheduler) = Make(Quality.High);
            Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 85, new SpawnOptions { Speed = 0 });
            double now = 0;
            for (; now < 30 && car.Pass == null; now += 0.05) Tick(scheduler, now);
            Assert.IsNotNull(car.Pass, "it began a pass");
            traffic.SetIntercept(car.Id, c => new InterceptGoal { X = 0, Z = 200, Speed = 6 });
            Tick(scheduler, now += 0.05);
            Assert.IsNull(car.Pass, "the goal dropped it");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// 0.10.1: an oncoming car that turns up (out of a side street, say) once the car has stepped out, before it is beside the car
        /// left there: it turns back onto its own line, steered, they never meet, and it passes once the way is clear.
        /// </summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void AnOncomingCarTurningUpMidPassTurnsItBack(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 85, new SpawnOptions { Speed = 0 });
            TrafficCar oncoming = null;
            double least = double.PositiveInfinity, now = 0, widest = 0;
            for (; now < 80; now += 0.05)
            {
                if (oncoming == null && car.Pass != null && car.Pass.Back <= 0 && car.Steered && car.Speed > 0.5)
                    oncoming = traffic.Spawn("lane:back#0", 400 - (car.Pose.Z + 55), new SpawnOptions { Speed = 13.4 });
                Tick(scheduler, now);
                if (oncoming != null && traffic.Cars.Contains(oncoming))
                {
                    least = Math.Min(least, PullOutBox(car.Pose.X, car.Pose.Z, car.Pose.Yaw, ProxyLength, ProxyWidth, oncoming.Pose.X, oncoming.Pose.Z, oncoming.Pose.Yaw, ProxyLength, ProxyWidth));
                    if (oncoming.Pose.Z > car.Pose.Z) widest = Math.Max(widest, -car.Pose.X);
                }
                if (oncoming != null && car.Pose.Z > 140 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality}: by after {now:0.0} s, {traffic.Passes} passes, {traffic.PassesGivenUp} given up, oncoming least {least:0.00} m, out {widest:0.00} m while it came"));
            Assert.IsNotNull(oncoming, "it stepped out");
            Assert.That(traffic.PassesGivenUp, Is.GreaterThanOrEqualTo(1), "it turned back");
            Assert.That(least, Is.GreaterThan(0.3), "they never met");
            Assert.That(car.Pose.Z, Is.GreaterThan(140), "and it got by after");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>0.10.1 review: walkers standing on the far sidewalk (7 m left) are not in the oncoming lane: the car passes, no turning back.</summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void WalkersOnTheFarSidewalkDoNotHoldThePass(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            Left(scheduler, 0, 100);
            for (int i = 0; i <= 13; i++)
            {
                var w = new SpatialAgent { Id = "ped" + i, Kind = "pedestrian", Obstacle = false, Stationary = true, Pose = new TrafficPose(-7, 105 + 5 * i, 0) };
                scheduler.Spatial.Set(w.Id, w.Pose.X, w.Pose.Z, w);
            }
            var car = traffic.Spawn("lane:street#0", 85, new SpawnOptions { Speed = 0 });
            double now = 0;
            for (; now < 60; now += 0.05)
            {
                Tick(scheduler, now);
                if (car.Pose.Z > 140 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality}: by after {now:0.0} s, {traffic.Passes} passes, {traffic.PassesGivenUp} given up"));
            Assert.That(car.Pose.Z, Is.GreaterThan(140), "it got by");
            Assert.That(traffic.PassesGivenUp, Is.EqualTo(0), "it never turned back for them");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>0.10.1 review: ten cars left nose to tail (a 70 m run, longer than one query) are passed in one go and the car is back on its line.</summary>
        [Test]
        public void ALongRunOfLeftCarsIsPassedInOneGo()
        {
            var (traffic, scheduler) = Make(Quality.High);
            var left = Enumerable.Range(0, 10).Select(i => Left(scheduler, 0, 100 + 7.5 * i, "left-" + i)).ToList();
            var car = traffic.Spawn("lane:street#0", 60, new SpawnOptions { Speed = 8 });
            double least = double.PositiveInfinity, now = 0;
            for (; now < 90; now += 0.05)
            {
                Tick(scheduler, now);
                foreach (var l in left) least = Math.Min(least, Gap(car, l, 4.4));
                if (car.Pose.Z > 200 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"by after {now:0.0} s, {traffic.Passes} passes, {traffic.PassesGivenUp} given up, least gap {least:0.00} m, x {car.Pose.X:0.00}"));
            Assert.That(car.Pose.Z, Is.GreaterThan(200), "it got by the whole run");
            Assert.That(traffic.Passes, Is.EqualTo(1));
            Assert.That(traffic.PassesGivenUp, Is.EqualTo(0));
            Assert.That(least, Is.GreaterThan(0.1));
            Assert.That(Math.Abs(car.Pose.X), Is.LessThan(0.6), "back on its line");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// 0.10.1 review: an oncoming car turning up 60 m ahead once the car is already turned out (its heading off the lane's): the
        /// watch follows the lane, not the heading, so it turns back and they never meet.
        /// </summary>
        [TestCase(Quality.High, 0.06)]
        [TestCase(Quality.High, 0.12)]
        [TestCase(Quality.Minimal, 0.08)]
        public void TheWatchFollowsTheLaneWhileTheCarIsTurnedOut(Quality quality, double turned)
        {
            var (traffic, scheduler) = Make(quality);
            Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 80, new SpawnOptions { Speed = 0 });
            TrafficCar oncoming = null;
            double least = double.PositiveInfinity, now = 0;
            for (; now < 80; now += 0.05)
            {
                if (oncoming == null && car.Pass != null && car.Pass.Back <= 0 && Math.Abs(car.Pose.Yaw) >= turned && car.S < car.Pass.Begin - TrafficSystem.PassRamp * 0.5)
                    oncoming = traffic.Spawn("lane:back#0", 400 - (car.Pose.Z + 60), new SpawnOptions { Speed = 13.4 });
                Tick(scheduler, now);
                if (oncoming != null && traffic.Cars.Contains(oncoming))
                    least = Math.Min(least, PullOutBox(car.Pose.X, car.Pose.Z, car.Pose.Yaw, ProxyLength, ProxyWidth, oncoming.Pose.X, oncoming.Pose.Z, oncoming.Pose.Yaw, ProxyLength, ProxyWidth));
                if (oncoming != null && car.Pose.Z > 140 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality} turned {turned}: oncoming {(oncoming != null ? "came" : "never came")}, by after {now:0.0} s, {traffic.PassesGivenUp} given up, least {least:0.00} m"));
            if (oncoming == null) Assert.Inconclusive("the car never turned out that far before the point of no return");
            Assert.That(least, Is.GreaterThan(0.3), "they never met");
            Assert.That(car.Pose.Z, Is.GreaterThan(140), "and it got by after");
            traffic.Dispose();
            scheduler.Dispose();
        }

        static double Box(TrafficCar a, SpatialAgent b, double length = ProxyLength) =>
            PullOutBox(a.Pose.X, a.Pose.Z, a.Pose.Yaw, ProxyLength, ProxyWidth, b.Pose.X, b.Pose.Z, b.Pose.Yaw, length, ProxyWidth);

        /// <summary>
        /// 0.10.1, third review round: an oncoming car turning up once the car is past the point of no return. It stops for the car out
        /// in its lane (further off: room to finish), the car gets by, and it is never put back on its lane through the oncoming car.
        /// </summary>
        [TestCase(Quality.High, 35)]
        [TestCase(Quality.High, 22)]
        [TestCase(Quality.Minimal, 40)]
        public void AnOncomingCarAfterThePointOfNoReturnNeverDrivesThroughIt(Quality quality, double ahead)
        {
            var (traffic, scheduler) = Make(quality);
            var left = Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 85, new SpawnOptions { Speed = 0 });
            TrafficCar oncoming = null;
            double least = double.PositiveInfinity, leastLeft = double.PositiveInfinity, now = 0;
            for (; now < 90; now += 0.05)
            {
                if (oncoming == null && car.Pass != null && car.Pass.Back <= 0 && car.Pose.X <= -1.5)
                    oncoming = traffic.Spawn("lane:back#0", 400 - (car.Pose.Z + ahead), new SpawnOptions { Speed = 13.4 });
                Tick(scheduler, now);
                if (!traffic.Cars.Contains(car)) break;
                leastLeft = Math.Min(leastLeft, Box(car, left, 4.4));
                if (oncoming != null && traffic.Cars.Contains(oncoming)) least = Math.Min(least, Box(car, oncoming));
                if (oncoming != null && car.Pose.Z > 140 && !car.Steered && oncoming.Pose.Z < 60) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality} {ahead} m: after {now:0.0} s car at ({car.Pose.X:0.00}, {car.Pose.Z:0.0}), oncoming at z {oncoming?.Pose.Z:0.0}, {traffic.Passes} passes, {traffic.PassesGivenUp} given up, least {least:0.00} m, left {leastLeft:0.00} m"));
            Assert.IsNotNull(oncoming, "it stepped out");
            Assert.That(least, Is.GreaterThan(0), "they never met");
            Assert.That(leastLeft, Is.GreaterThan(0), "nor did it touch the car left there");
            Assert.That(car.Pose.Z, Is.GreaterThan(140), "it got by");
            Assert.That(oncoming.Pose.Z, Is.LessThan(60), "and so did the oncoming car");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// 0.10.1, third review round: a second car left nose to tail but standing 1.2 m out toward the oncoming lane is in the way the car
        /// steps out: it waits in its own lane (as in 0.10.0), it never starts a pass it cannot finish, and nothing drives through it.
        /// </summary>
        [TestCase(Quality.High, -1.2)]
        [TestCase(Quality.Minimal, -1.5)]
        public void ACarLeftStandingOutIntoTheWayHoldsThePassBack(Quality quality, double x)
        {
            var (traffic, scheduler) = Make(quality);
            var a = Left(scheduler, 0, 100, "left-a");
            var b = Left(scheduler, x, 107.5, "left-b");
            var car = traffic.Spawn("lane:street#0", 70, new SpawnOptions { Speed = 8 });
            TrafficCar oncoming = null;
            double least = double.PositiveInfinity, leastLeft = double.PositiveInfinity, now = 0, outFor = 0;
            for (; now < 120; now += 0.05)
            {
                if (oncoming == null && now >= 15) oncoming = traffic.Spawn("lane:back#0", 200, new SpawnOptions { Speed = 13.4 });
                Tick(scheduler, now);
                leastLeft = Math.Min(leastLeft, Math.Min(Box(car, a, 4.4), Box(car, b, 4.4)));
                if (oncoming != null && traffic.Cars.Contains(oncoming)) least = Math.Min(least, Box(car, oncoming));
                if (car.Pose.X < -1.4) outFor += 0.05;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality} b at {x}: car at ({car.Pose.X:0.00}, {car.Pose.Z:0.0}), {traffic.Passes} passes, {traffic.PassesGivenUp} given up, out {outFor:0.0} s, least {least:0.00} m, left {leastLeft:0.00} m"));
            Assert.That(traffic.Passes, Is.EqualTo(0), "no pass it cannot finish");
            Assert.That(outFor, Is.LessThan(1), "it never stood out in the oncoming lane");
            Assert.That(least, Is.GreaterThan(0), "the oncoming car went by it");
            Assert.That(leastLeft, Is.GreaterThan(0));
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>A one-way street 400 m long along +z, two lanes: ours at x 0, the other at x -3.3 (to the left), both running +z.</summary>
        static LaneGraph OneWay()
        {
            var graph = new LaneGraph();
            graph.Nodes.Add(new LaneNode { Id = "a", X = 0, Z = 0 });
            graph.Nodes.Add(new LaneNode { Id = "b", X = 0, Z = 400 });
            graph.Nodes.Add(new LaneNode { Id = "c", X = -3.3, Z = 0 });
            graph.Nodes.Add(new LaneNode { Id = "d", X = -3.3, Z = 400 });
            graph.Edges.Add(new LaneEdge
            {
                Id = "lane:street#0", Kind = "lane", From = "a", To = "b", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1,
                LaneIndex = 0, Lanes = 2, Next = new List<string>(), Class = "collector",
            });
            graph.Edges.Add(new LaneEdge
            {
                Id = "lane:street#1", Kind = "lane", From = "c", To = "d", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1,
                LaneIndex = 1, Lanes = 2, Next = new List<string>(), Class = "collector",
            });
            return graph;
        }

        /// <summary>
        /// 0.10.1, third review round: passing into a lane that runs the same way, with cars coming up it from behind at the limit: the
        /// car looks behind too, steps out only in a gap, and none of them runs into it.
        /// </summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void ALaneRunningTheSameWayIsWatchedBehind(Quality quality)
        {
            var (traffic, scheduler) = Make(quality, OneWay());
            var left = Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 85, new SpawnOptions { Speed = 0 });
            var coming = new List<TrafficCar>();
            double least = double.PositiveInfinity, leastLeft = double.PositiveInfinity, now = 0, next = 1;
            for (; now < 90; now += 0.05)
            {
                // a car up the other lane every 3.5 s (47 m apart: no room), then every 9 s (120 m: room) after 30 s
                if (now >= next)
                {
                    coming.Add(traffic.Spawn("lane:street#1", 2, new SpawnOptions { Speed = 13.4 }));
                    next += now < 30 ? 3.5 : 9;
                }
                Tick(scheduler, now);
                leastLeft = Math.Min(leastLeft, Box(car, left, 4.4));
                foreach (var c in coming) if (traffic.Cars.Contains(c)) least = Math.Min(least, Box(car, c));
                if (car.Pose.Z > 140 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{quality}: after {now:0.0} s car at ({car.Pose.X:0.00}, {car.Pose.Z:0.0}), {traffic.Passes} passes, {traffic.PassesGivenUp} given up, least {least:0.00} m, left {leastLeft:0.00} m"));
            Assert.That(least, Is.GreaterThan(0), "none of them ran into it");
            Assert.That(leastLeft, Is.GreaterThan(0));
            Assert.That(car.Pose.Z, Is.GreaterThan(140), "it got by in a gap");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// 0.10.1, fourth review round: a turn-back that ends close behind the obstacle with a car queued behind it. The car behind backs
        /// off to give it room to turn out (it waited there for good, or turned out without room and stood against the obstacle's corner).
        /// </summary>
        [TestCase(0.4)]
        [TestCase(1.0)]
        public void ACarTurnedBackWithOneQueuedBehindGetsByAfterAll(double k)
        {
            var (traffic, scheduler) = Make(Quality.High);
            var left = Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 70, new SpawnOptions { Speed = 8 });
            var behind = traffic.Spawn("lane:street#0", 60, new SpawnOptions { Speed = 8 });
            TrafficCar oncoming = null;
            double now = 0, leastLeft = double.PositiveInfinity, least = double.PositiveInfinity, between = double.PositiveInfinity;
            for (; now < 90; now += 0.05)
            {
                if (oncoming == null && car.Pass != null && car.Pass.Back <= 0 && !car.Pass.Retreat && car.S >= car.Pass.Begin - TrafficSystem.PassRamp * 0.5 - k)
                    oncoming = traffic.Spawn("lane:back#0", 400 - (car.Pose.Z + 60), new SpawnOptions { Speed = 13.4 });
                Tick(scheduler, now);
                leastLeft = Math.Min(leastLeft, Box(car, left, 4.4));
                between = Math.Min(between, Box(car, behind));
                if (oncoming != null && traffic.Cars.Contains(oncoming)) least = Math.Min(least, Box(car, oncoming));
                if (car.Pose.Z > 140 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"k {k}: after {now:0.0} s car at ({car.Pose.X:0.00}, {car.Pose.Z:0.0}), {traffic.Passes} passes, {traffic.PassesGivenUp} given up, {traffic.Reversals} reversals, least {least:0.00} m, left {leastLeft:0.00} m, behind {between:0.00} m"));
            Assert.IsNotNull(oncoming);
            Assert.That(traffic.PassesGivenUp, Is.GreaterThanOrEqualTo(1), "it turned back");
            Assert.That(car.Pose.Z, Is.GreaterThan(140), "and got by after all");
            Assert.That(Math.Min(least, Math.Min(leastLeft, between)), Is.GreaterThan(0), "touching nothing");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// 0.10.1, fourth review round: a wreck left turned across the lane (14 to 30 degrees) is measured by its turned box: the car
        /// passes it where there is room and waits where there is not; it never stands out against its corner in the oncoming lane.
        /// </summary>
        [TestCase(0.15, true)]
        [TestCase(0.25, false)]
        [TestCase(0.5, false)]
        public void AWreckLeftAtAnAngleIsMeasuredByItsTurnedBox(double yaw, bool passes)
        {
            var (traffic, scheduler) = Make(Quality.High);
            var wreck = Left(scheduler, 0, 100, "wreck", yaw);
            var car = traffic.Spawn("lane:street#0", 70, new SpawnOptions { Speed = 8 });
            double now = 0, least = double.PositiveInfinity, stillOut = 0;
            for (; now < 60; now += 0.05)
            {
                Tick(scheduler, now);
                least = Math.Min(least, Box(car, wreck, 4.4));
                if (car.Pose.X < -0.9 && car.Speed < 0.1) stillOut += 0.05;
                if (car.Pose.Z > 140 && !car.Steered) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"yaw {yaw}: after {now:0.0} s car at ({car.Pose.X:0.00}, {car.Pose.Z:0.0}), {traffic.Passes} passes, stood out {stillOut:0.0} s, least {least:0.00} m"));
            Assert.That(stillOut, Is.LessThan(1), "never stood out against it");
            Assert.That(least, Is.GreaterThan(0));
            if (passes) Assert.That(car.Pose.Z, Is.GreaterThan(140), "passed it");
            else Assert.That(traffic.Passes, Is.EqualTo(0), "waited for it");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// 0.10.1, fourth review round: two or three oncoming cars nose to tail turn up after the point of no return. The first cannot back
        /// off for the passing car (one is right behind it): the face-off is ended in bounded time (the passing car is put back on its lane
        /// short of the obstacle), nothing overlaps and the oncoming cars get by.
        /// </summary>
        [TestCase(2, 25.0)]
        [TestCase(3, 30.0)]
        public void AnOncomingPlatoonFaceToFaceEndsInBoundedTime(int n, double ahead)
        {
            var (traffic, scheduler) = Make(Quality.High);
            var left = Left(scheduler, 0, 100);
            var car = traffic.Spawn("lane:street#0", 85, new SpawnOptions { Speed = 0 });
            var oncoming = new List<TrafficCar>();
            double now = 0, least = double.PositiveInfinity, leastLeft = double.PositiveInfinity;
            for (; now < 120; now += 0.05)
            {
                if (oncoming.Count == 0 && car.Pass != null && car.Pass.Back <= 0 && !car.Pass.Retreat && car.S >= car.Pass.Begin - TrafficSystem.PassRamp * 0.5 + 0.2)
                    for (int i = 0; i < n; i++) oncoming.Add(traffic.Spawn("lane:back#0", 400 - (car.Pose.Z + ahead + 8 * i), new SpawnOptions { Speed = 13.4 }));
                Tick(scheduler, now);
                leastLeft = Math.Min(leastLeft, Box(car, left, 4.4));
                foreach (var o in oncoming) if (traffic.Cars.Contains(o)) least = Math.Min(least, Box(car, o));
                if (oncoming.Count > 0 && oncoming.All(o => o.Pose.Z < 60)) break;
            }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{n} at {ahead} m: after {now:0.0} s car at ({car.Pose.X:0.00}, {car.Pose.Z:0.0}), {traffic.Passes} passes, {traffic.PassesGivenUp} given up, least {least:0.00} m, left {leastLeft:0.00} m, oncoming at z {string.Join(", ", oncoming.Select(o => o.Pose.Z.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))}"));
            Assert.That(oncoming.Count, Is.EqualTo(n));
            Assert.That(oncoming.All(o => o.Pose.Z < 60), "the oncoming cars got by");
            Assert.That(now, Is.LessThan(25 + TrafficSystem.PassRetreatTime + TrafficSystem.PassStuckSeen + 25), "in bounded time");
            Assert.That(Math.Min(least, leastLeft), Is.GreaterThan(0), "touching nothing");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>A bend, half a circle: our lane at radius <paramref name="r"/> (clockwise), the oncoming one 3.3 m outside it.</summary>
        static LaneGraph Bend(double r)
        {
            List<GraphPoint> Arc(double radius, bool clockwise) => Enumerable.Range(0, 61).Select(i =>
            {
                double th = clockwise ? Math.PI - Math.PI * i / 60 : Math.PI * i / 60;
                return new GraphPoint { X = radius * Math.Cos(th), Z = radius * Math.Sin(th) };
            }).ToList();
            var graph = new LaneGraph();
            var a = Arc(r, true);
            var b = Arc(r + 3.3, false);
            graph.Nodes.Add(new LaneNode { Id = "a0", X = a[0].X, Z = a[0].Z });
            graph.Nodes.Add(new LaneNode { Id = "a1", X = a[60].X, Z = a[60].Z });
            graph.Nodes.Add(new LaneNode { Id = "b0", X = b[0].X, Z = b[0].Z });
            graph.Nodes.Add(new LaneNode { Id = "b1", X = b[60].X, Z = b[60].Z });
            graph.Edges.Add(new LaneEdge { Id = "lane:ours#0", Kind = "lane", From = "a0", To = "a1", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1, LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "collector", Path = a });
            graph.Edges.Add(new LaneEdge { Id = "lane:other#0", Kind = "lane", From = "b0", To = "b1", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = -1, LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "collector", Path = b });
            return graph;
        }

        /// <summary>
        /// 0.10.1, fourth review round: a police unit standing steered on the oncoming lane of a tight bend is not in this car's lane (a
        /// check along the heading saw it ahead and held cars up for good): only a car passing, out in this car's lane, is braked for.
        /// </summary>
        [TestCase(30)]
        [TestCase(50)]
        [TestCase(70)]
        public void ASteeredUnitOnTheOncomingLaneOfABendHoldsNoOneUp(double r)
        {
            var (traffic, scheduler) = Make(Quality.High, Bend(r));
            var unit = traffic.Spawn("lane:other#0", Math.PI * (r + 3.3) / 2, new SpawnOptions { Speed = 0, Role = "police" });
            double ux = double.NaN, uz = double.NaN;
            traffic.SetIntercept(unit.Id, c =>
            {
                if (double.IsNaN(ux)) { ux = c.Pose.X + Math.Sin(c.Pose.Yaw); uz = c.Pose.Z + Math.Cos(c.Pose.Yaw); }
                return new InterceptGoal { X = ux, Z = uz, Speed = 0 };
            });
            var car = traffic.Spawn("lane:ours#0", 5, new SpawnOptions { Speed = 9 });
            double now = 0, length = Math.PI * r;
            for (; now < 60 && car.S < length - 10; now += 0.05) Tick(scheduler, now);
            TestContext.Progress.WriteLine(FormattableString.Invariant($"r {r}: after {now:0.0} s car at S {car.S:0.0} of {length:0}, unit steered {unit.Steered}, {traffic.Reversals} reversals"));
            Assert.That(unit.Steered, "the unit stands steered");
            Assert.That(car.S, Is.GreaterThan(length - 10), "the car went round the bend");
            Assert.That(traffic.Reversals, Is.EqualTo(0));
            traffic.Dispose();
            scheduler.Dispose();
        }
    }
}
