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

        static (TrafficSystem traffic, SimulationScheduler scheduler) Make(Quality quality)
        {
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = Street(), Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true,
                Adapter = new Seen(),
            });
            traffic.SetQuality(quality);
            return (traffic, scheduler);
        }

        /// <summary>A car the host left standing (OpenCity's "parked" agent: a car the player or a driver left, a wreck).</summary>
        static SpatialAgent Left(SimulationScheduler scheduler, double x, double z, string id = "left-car")
        {
            var agent = new SpatialAgent { Id = id, Kind = "parked", Obstacle = true, Stationary = true, Length = 4.4, Pose = new TrafficPose(x, z, 0) };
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
    }
}
