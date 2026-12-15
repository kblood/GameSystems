using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>Bicycle bodies (TrafficSystemOptions.Bicycle): cars move like cars, brake for people and keep the lane logic.</summary>
    public class BicycleTests
    {
        /// <summary>Rear-axle velocity across the heading (m/s) between two poses of one body.</summary>
        static double Slip(TrafficPose a, TrafficPose b, double wheelbase, double dt)
        {
            double half = wheelbase / 2;
            double ax = a.X - Math.Sin(a.Yaw) * half, az = a.Z - Math.Cos(a.Yaw) * half;
            double bx = b.X - Math.Sin(b.Yaw) * half, bz = b.Z - Math.Cos(b.Yaw) * half;
            double mid = a.Yaw + Math.Atan2(Math.Sin(b.Yaw - a.Yaw), Math.Cos(b.Yaw - a.Yaw)) / 2;
            double side = (bx - ax) * Math.Cos(mid) - (bz - az) * Math.Sin(mid);
            return Math.Abs(side) / dt;
        }

        [TestCase(1704)]
        [TestCase(7)]
        public void AmbientRunHasNoSideSlipAndKeepsFlowing(int seed)
        {
            var graph = Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph"));
            var last = new Dictionary<string, (TrafficPose pose, double at, bool body)>();
            double maxSlip = 0, maxBrake = 0;
            string worst = null;
            var speeds = new Dictionary<string, (double v, double at)>();
            int snaps = 0, hard = 0;
            var report = TrafficRun.Run(new TrafficRunOptions
            {
                Graph = graph, Seconds = 300, Seed = seed, Quality = Quality.High, Bicycle = true,
                OnStep = (traffic, step, now) =>
                {
                    foreach (var car in traffic.Cars)
                    {
                        if (last.TryGetValue(car.Id, out var was) && car.Body && was.body && now > was.at &&
                            (car.Pose.X != was.pose.X || car.Pose.Z != was.pose.Z))
                        {
                            double slip = Slip(was.pose, car.Pose, car.Wheelbase, now - was.at);
                            if (slip > maxSlip) { maxSlip = slip; worst = car.Id + " on " + car.Edge; }
                        }
                        if (!last.TryGetValue(car.Id, out was) || car.Pose.X != was.pose.X || car.Pose.Z != was.pose.Z || car.Pose.Yaw != was.pose.Yaw)
                            last[car.Id] = (car.Pose, now, car.Body);
                        if (speeds.TryGetValue(car.Id, out var s) && now > s.at && car.Body) maxBrake = Math.Max(maxBrake, (s.v - car.Speed) / (now - s.at));
                        speeds[car.Id] = (car.Speed, now);
                    }
                    snaps = traffic.BodySnaps;
                    hard = traffic.HardStops;
                },
            });
            var plain = TrafficRun.Run(new TrafficRunOptions { Graph = graph, Seconds = 300, Seed = seed, Quality = Quality.High });
            int entries = report.Entries.Values.Sum(), plainEntries = plain.Entries.Values.Sum();
            TestContext.Progress.WriteLine($"seed {seed}: max rear-axle slip {maxSlip:0.0000} m/s ({worst}), max brake {maxBrake:0.0} m/s2, snaps {snaps}, hard stops {hard}, " +
                $"entries {entries} (lane poses {plainEntries}), conflicts {report.Conflicts}, red {report.RedLight}, stuck {report.StuckCars.Count}, lane changes {report.Stats.LaneChanges}");
            Assert.That(maxSlip, Is.LessThan(0.05), "rear axle moves along the heading");
            Assert.That(report.RedLight, Is.Zero);
            Assert.That(report.StuckCars, Is.Empty);
            Assert.That(entries, Is.GreaterThan(plainEntries * 0.8), "traffic keeps flowing");
        }

        /// <summary>A long straight lane, one car at its speed, the player standing in the middle of the lane 45 m ahead.</summary>
        [TestCase(Quality.Minimal)]
        [TestCase(Quality.High)]
        public void CarStopsShortOfThePlayerInTheLane(Quality quality)
        {
            var graph = Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph"));
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(3), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true,
            });
            traffic.SetQuality(quality);
            var lane = traffic.Network.Lanes.Where(l => l.Length > 80 && l.Segments.Count == 1).OrderByDescending(l => l.Length).First();
            var car = traffic.Spawn(lane.Id, 4, new SpawnOptions { Speed = lane.SpeedLimit });
            Assert.That(car, Is.Not.Null);
            var at = TrafficGraph.SampleArc(lane, 4 + 45);
            var player = new SpatialAgent { Id = "player", Kind = "player", Obstacle = true, Stationary = true, Length = 0.6, Pose = new TrafficPose(at.X, at.Z, 0) };
            scheduler.Spatial.Set(player.Id, at.X, at.Z, player);
            var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = at.X, ObserverZ = at.Z };
            TrafficPose before = car.Pose;
            double beforeAt = 0, maxSlip = 0, minGap = double.PositiveInfinity, maxSide = 0;
            for (int step = 1; step <= 20 * 20; step++)
            {
                double now = step / 20.0;
                scheduler.Tick(now, context);
                if (car.Pose.X != before.X || car.Pose.Z != before.Z)
                {
                    if (car.Body) maxSlip = Math.Max(maxSlip, Slip(before, car.Pose, car.Wheelbase, now - beforeAt));
                    before = car.Pose;
                    beforeAt = now;
                }
                double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw), dx = at.X - car.Pose.X, dz = at.Z - car.Pose.Z;
                double front = dx * fx + dz * fz, side = Math.Abs(dx * fz - dz * fx);
                if (front > 0) minGap = Math.Min(minGap, front - car.Length / 2 - 0.35);
                maxSide = Math.Max(maxSide, side);
            }
            TestContext.Progress.WriteLine($"{quality}: lane {lane.Id} ({lane.Length:0} m, {lane.SpeedLimit:0.0} m/s): bumper to player {minGap:0.00} m, speed {car.Speed:0.000}, slip {maxSlip:0.0000} m/s, hard stops {traffic.HardStops}, honks n/a");
            Assert.That(car.Speed, Is.LessThan(0.05), "stopped");
            Assert.That(minGap, Is.GreaterThanOrEqualTo(1.0), "stops at least 1 m short");
            Assert.That(maxSlip, Is.LessThan(0.02), "no sideways motion");
            Assert.That(traffic.HardStops, Is.Zero, "braked within the brake bound");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>The player at the lane's edge: the car slows, steers over and passes him with room, then goes back to its lane.</summary>
        [Test]
        public void CarSteersSlowlyRoundThePlayerAtTheLaneEdge()
        {
            var graph = Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph"));
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(3), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true,
            });
            traffic.SetQuality(Quality.High);
            var lane = traffic.Network.Lanes.Where(l => l.Length > 80 && l.Segments.Count == 1).OrderByDescending(l => l.Length).First();
            var car = traffic.Spawn(lane.Id, 4, new SpawnOptions { Speed = lane.SpeedLimit });
            var c = TrafficGraph.SampleArc(lane, 4 + 45);
            double edge = 1.45; // across the lane, on its +side
            var at = new TrafficPose(c.X + Math.Cos(c.Yaw) * edge, c.Z - Math.Sin(c.Yaw) * edge, 0);
            var player = new SpatialAgent { Id = "player", Kind = "player", Obstacle = true, Stationary = true, Length = 0.6, Pose = at };
            scheduler.Spatial.Set(player.Id, at.X, at.Z, player);
            var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = at.X, ObserverZ = at.Z };
            TrafficPose before = car.Pose;
            double beforeAt = 0, maxSlip = 0, minClear = double.PositiveInfinity, passSpeed = 0;
            bool passed = false;
            for (int step = 1; step <= 20 * 30 && !passed; step++)
            {
                double now = step / 20.0;
                scheduler.Tick(now, context);
                if (car.Pose.X != before.X || car.Pose.Z != before.Z)
                {
                    maxSlip = Math.Max(maxSlip, Slip(before, car.Pose, car.Wheelbase, now - beforeAt));
                    before = car.Pose;
                    beforeAt = now;
                }
                double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw), dx = at.X - car.Pose.X, dz = at.Z - car.Pose.Z;
                double front = dx * fx + dz * fz, side = Math.Abs(dx * fz - dz * fx);
                if (Math.Abs(front) < car.Length / 2 + 0.35) { minClear = Math.Min(minClear, side - 0.95 - 0.35); passSpeed = Math.Max(passSpeed, car.Speed); }
                if (front < -(car.Length / 2 + 8)) passed = true;
            }
            TestContext.Progress.WriteLine($"edge pass: passed {passed}, clearance {minClear:0.00} m at {passSpeed:0.0} m/s, slip {maxSlip:0.0000} m/s");
            Assert.That(passed, Is.True);
            Assert.That(minClear, Is.GreaterThan(0.3));
            Assert.That(passSpeed, Is.LessThan(5.5));
            Assert.That(maxSlip, Is.LessThan(0.02));
        }

        [Test]
        public void PlainRunsAreUnchanged()
        {
            Assert.That(new TrafficSystemOptions().Bicycle, Is.False, "the JS port's lane poses stay the default (the goldens)");
        }
    }
}
