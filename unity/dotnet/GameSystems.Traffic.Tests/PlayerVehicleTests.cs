using System;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// The player's two-wheeler by its outline (SpatialAgent.Width): cars keep a real gap from a motorcycle across their way, behind it,
    /// beside it when they pass, when they change lanes, and at a junction it rides through.
    /// </summary>
    public class PlayerVehicleTests
    {
        const double BikeLength = 2.1, BikeWidth = 0.8, CarWidth = 1.9;

        /// <summary>The separation of two boxes on the ground (m; negative: overlap), as OpenCity's session meter measures it.</summary>
        static double BoxGap(TrafficPose a, double al, double aw, TrafficPose b, double bl, double bw)
        {
            double worst = double.NegativeInfinity, dx = b.X - a.X, dz = b.Z - a.Z;
            void Axis(double nx, double nz)
            {
                double Reach(double yaw, double l, double w) => Math.Abs(Math.Sin(yaw) * nx + Math.Cos(yaw) * nz) * l / 2 + Math.Abs(Math.Cos(yaw) * nx - Math.Sin(yaw) * nz) * w / 2;
                worst = Math.Max(worst, Math.Abs(dx * nx + dz * nz) - Reach(a.Yaw, al, aw) - Reach(b.Yaw, bl, bw));
            }
            Axis(Math.Sin(a.Yaw), Math.Cos(a.Yaw));
            Axis(Math.Cos(a.Yaw), -Math.Sin(a.Yaw));
            Axis(Math.Sin(b.Yaw), Math.Cos(b.Yaw));
            Axis(Math.Cos(b.Yaw), -Math.Sin(b.Yaw));
            return worst;
        }

        /// <summary>A straight road of two lanes the same way, 3.2 m apart, 300 m long (no junctions).</summary>
        static LaneGraph TwoLanes()
        {
            var graph = new LaneGraph();
            for (int i = 0; i < 2; i++)
            {
                double x = i * 3.2;
                graph.Nodes.Add(new LaneNode { Id = "a" + i, X = x, Z = 0 });
                graph.Nodes.Add(new LaneNode { Id = "b" + i, X = x, Z = 300 });
                graph.Edges.Add(new LaneEdge
                {
                    Id = "lane:road#" + i, Kind = "lane", From = "a" + i, To = "b" + i, SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1,
                    LaneIndex = i, Lanes = 2, Neighbor = "lane:road#" + (1 - i), Next = new System.Collections.Generic.List<string>(), Class = "arterial",
                });
            }
            return graph;
        }

        static (TrafficSystem traffic, SimulationScheduler scheduler) Make(Quality quality = Quality.High, bool road = false)
        {
            var graph = road ? TwoLanes() : Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph"));
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(3), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true,
                Adapter = new Seen(),
            });
            traffic.SetQuality(quality);
            return (traffic, scheduler);
        }

        /// <summary>In the player's sight: no gridlock recovery takes a waiting car away.</summary>
        sealed class Seen : TrafficAdapter { public override bool? Visible(TrafficPose pose) => true; }

        static TrafficPose Beside(TrafficEdge lane, double s, double side, double yaw)
        {
            var c = TrafficGraph.SampleArc(lane, s);
            return new TrafficPose(c.X + Math.Cos(c.Yaw) * side, c.Z - Math.Sin(c.Yaw) * side, c.Yaw + yaw);
        }

        static SpatialAgent Bike(TrafficPose pose, double speed, bool outline = true) => new SpatialAgent
        {
            Id = "player-car", Kind = "player-car", Obstacle = true, Stationary = speed < 0.3, Speed = speed, Length = BikeLength,
            Width = outline ? BikeWidth : double.NaN, Pose = pose,
        };

        /// <summary>
        /// A motorcycle stands across the lane's edge 40 m ahead, its centre 2.1 m to the side (outside the old 2.05 m centre test) and
        /// its nose 1.05 m from the lane's centre: the car stops short of the nose. Without the width (a point) it brushes past 0.1 m off it.
        /// </summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void CarStopsForTheNoseOfABikeAcrossItsWay(Quality quality)
        {
            double Run(bool outline)
            {
                var (traffic, scheduler) = Make(quality);
                var lane = traffic.Network.Lanes.Where(l => l.Length > 80 && l.Segments.Count == 1).OrderByDescending(l => l.Length).First();
                var car = traffic.Spawn(lane.Id, 4, new SpawnOptions { Speed = lane.SpeedLimit });
                var bike = Bike(Beside(lane, 4 + 40, 2.1, Math.PI / 2), 0, outline);
                scheduler.Spatial.Set(bike.Id, bike.Pose.X, bike.Pose.Z, bike);
                var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = bike.Pose.X, ObserverZ = bike.Pose.Z };
                double least = double.PositiveInfinity;
                for (int step = 1; step <= 20 * 20; step++)
                {
                    scheduler.Tick(step / 20.0, context);
                    least = Math.Min(least, BoxGap(car.Pose, car.Length, CarWidth, bike.Pose, BikeLength, BikeWidth));
                }
                traffic.Dispose();
                scheduler.Dispose();
                return least;
            }
            double with = Run(true), without = Run(false);
            TestContext.Progress.WriteLine($"{quality}: bike across the lane edge: least gap {with:0.00} m by its outline, {without:0.00} m as a point");
            Assert.That(with, Is.GreaterThanOrEqualTo(0.5), "stops short of the bike's nose");
            Assert.That(without, Is.LessThan(0.2), "the scene is one the centre test gets wrong");
        }

        /// <summary>
        /// A slow motorcycle (3 m/s) rides the middle of a car's lane on a road of two lanes the same way: the car never comes within
        /// 0.5 m of it, and when it goes by in the next lane it keeps the pass clearance from the bike's side.
        /// </summary>
        [Test]
        public void CarPassesASlowBikeWithRoom()
        {
            var (traffic, scheduler) = Make(Quality.High, true);
            var lane = traffic.Network.Edge("lane:road#0");
            var car = traffic.Spawn(lane.Id, 4, new SpawnOptions { Speed = lane.SpeedLimit });
            double bikeS = 30, bikeSpeed = 3;
            var bike = Bike(Beside(lane, bikeS, 0, 0), bikeSpeed);
            scheduler.Spatial.Set(bike.Id, bike.Pose.X, bike.Pose.Z, bike);
            double least = double.PositiveInfinity, alongside = double.PositiveInfinity;
            bool passed = false;
            int step = 1;
            for (; step <= 20 * 45 && bikeS < lane.Length - 10; step++)
            {
                bikeS += bikeSpeed / 20;
                bike.Pose = Beside(lane, bikeS, 0, 0);
                scheduler.Spatial.Set(bike.Id, bike.Pose.X, bike.Pose.Z, bike);
                var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = bike.Pose.X, ObserverZ = bike.Pose.Z };
                scheduler.Tick(step / 20.0, context);
                double gap = BoxGap(car.Pose, car.Length, CarWidth, bike.Pose, BikeLength, BikeWidth);
                least = Math.Min(least, gap);
                double dx = car.Pose.X - bike.Pose.X, dz = car.Pose.Z - bike.Pose.Z;
                double ahead = dx * Math.Sin(bike.Pose.Yaw) + dz * Math.Cos(bike.Pose.Yaw);
                if (Math.Abs(ahead) < (car.Length + BikeLength) / 2) alongside = Math.Min(alongside, gap);
                if (ahead > car.Length / 2 + BikeLength / 2 + 2) passed = true;
            }
            TestContext.Progress.WriteLine($"slow bike on {lane.Id}: least gap {least:0.00} m, alongside {alongside:0.00} m, passed {passed} after {step / 20.0:0.0} s, lane changes {traffic.Stats().LaneChanges}");
            Assert.That(least, Is.GreaterThanOrEqualTo(0.5), "never within 0.5 m of the bike");
            Assert.That(passed, Is.True, "goes by it in the next lane");
            Assert.That(alongside, Is.GreaterThanOrEqualTo(TrafficSystem.PassClearance), "passes with room");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// A stopped car blocks a car's lane; the motorcycle rides alongside it in the next lane. The car does not change into the bike
        /// (it waits behind the stopped car); with no bike there it changes lanes.
        /// </summary>
        [Test]
        public void CarDoesNotChangeLanesIntoTheBike()
        {
            (bool changed, double least) Run(bool withBike)
            {
                var (traffic, scheduler) = Make(Quality.High, true);
                var lane = traffic.Network.Edge("lane:road#0");
                var other = traffic.Network.Edge(lane.Neighbors[0]);
                var stopped = traffic.Spawn(lane.Id, 70, new SpawnOptions { Speed = 0 });
                traffic.MakeStationary(stopped.Id);
                var car = traffic.Spawn(lane.Id, 20, new SpawnOptions { Speed = 7 });
                var bike = Bike(Beside(other, 21, 0, 0), 7);
                if (withBike) scheduler.Spatial.Set(bike.Id, bike.Pose.X, bike.Pose.Z, bike);
                bool changed = false;
                double least = double.PositiveInfinity;
                for (int step = 1; step <= 20 * 20; step++)
                {
                    if (withBike)
                    {
                        // alongside, a metre ahead of the car's centre, at its speed
                        var at = TrafficGraph.ProjectArc(other, car.Pose);
                        bike.Pose = Beside(other, at.S + 1, 0, 0);
                        bike.Speed = car.Speed;
                        bike.Stationary = car.Speed < 0.3;
                        scheduler.Spatial.Set(bike.Id, bike.Pose.X, bike.Pose.Z, bike);
                        least = Math.Min(least, BoxGap(car.Pose, car.Length, CarWidth, bike.Pose, BikeLength, BikeWidth));
                    }
                    var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = car.Pose.X, ObserverZ = car.Pose.Z };
                    scheduler.Tick(step / 20.0, context);
                    if (car.Edge != lane.Id) changed = true;
                }
                traffic.Dispose();
                scheduler.Dispose();
                return (changed, least);
            }
            var alone = Run(false);
            var beside = Run(true);
            TestContext.Progress.WriteLine($"blocked lane: changes lanes alone {alone.changed}; with the bike alongside {beside.changed}, least gap {beside.least:0.00} m");
            Assert.That(alone.changed, Is.True, "the scene makes it change lanes");
            Assert.That(beside.changed, Is.False, "not into the bike");
            Assert.That(beside.least, Is.GreaterThanOrEqualTo(0.5));
        }

        /// <summary>
        /// The motorcycle rides through the middle of the turn a car waits to take at a junction: the car stays at its line (it does not
        /// pull into the junction up to the bike) and goes once the bike has gone.
        /// </summary>
        [Test]
        public void CarWaitsAtTheLineWhileTheBikeCrossesItsWay()
        {
            var (traffic, scheduler) = Make();
            // a lane into a signalled junction, going straight on
            var lane = traffic.Network.Lanes.Where(l => l.Length > 60 && l.Next.Any(id => traffic.Network.Edge(id).Turn == "straight" &&
                traffic.Network.Intersections.Get(traffic.Network.Edge(id).Intersection).Mode == "signal")).OrderByDescending(l => l.Length).First();
            var turn = traffic.Network.Edge(lane.Next.First(id => traffic.Network.Edge(id).Turn == "straight"));
            var car = traffic.Spawn(lane.Id, lane.Length - 25, new SpawnOptions { Speed = 0 });
            var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = car.Pose.X, ObserverZ = car.Pose.Z };
            int step = 1;
            for (; step <= 5; step++) scheduler.Tick(step / 20.0, context);
            // straight on (its own route may turn)
            car.Goal = turn.Next[0];
            car.Route = new System.Collections.Generic.List<string> { lane.Id, turn.Id, turn.Next[0] };
            var mid = TrafficGraph.SampleArc(turn, turn.Length / 2);
            var bike = Bike(new TrafficPose(mid.X, mid.Z, mid.Yaw + Math.PI / 2), 4);
            scheduler.Spatial.Set(bike.Id, bike.Pose.X, bike.Pose.Z, bike);
            bool entered = false;
            double least = double.PositiveInfinity;
            for (int end = step + 20 * 40; step <= end; step++)
            {
                scheduler.Tick(step / 20.0, context);
                if (car.Edge != lane.Id && !entered) { entered = true; TestContext.Progress.WriteLine($"entered {car.Edge} at {step / 20.0:0.00} s, speed {car.Speed:0.0}, bike at S {TrafficGraph.ProjectArc(turn, bike.Pose).S:0.0} of {turn.Length:0.0}"); }
                least = Math.Min(least, BoxGap(car.Pose, car.Length, CarWidth, bike.Pose, BikeLength, BikeWidth));
            }
            scheduler.Spatial.Remove(bike.Id);
            bool wentOn = false;
            for (int end = step + 20 * 60; step <= end && !wentOn; step++)
            {
                scheduler.Tick(step / 20.0, context);
                wentOn = car.Edge != lane.Id;
            }
            TestContext.Progress.WriteLine($"junction {turn.Intersection} by {turn.Id}: entered while the bike crossed {entered}, least gap {least:0.00} m, went on after {wentOn}");
            Assert.That(entered, Is.False, "waits at its line");
            Assert.That(least, Is.GreaterThanOrEqualTo(0.5));
            Assert.That(wentOn, Is.True, "goes once the bike has gone");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// 0.7.1: a police unit closes in off its lane (an intercept goal) to a point beyond the player's SUV, which stands across the
        /// lane's edge (its centre 1.3 m off the lane's line); then it goes searching (the goal is dropped). 0.7.0 drove the steered car
        /// 1.9 m into the SUV (its corridor had moved over for a sidestep its body had not yet made) and put it back on the next lane
        /// through it. Now it never touches the SUV, steered or back on its lane, and drives on once the SUV has gone.
        /// </summary>
        [Test]
        public void ACarBackFromOffLaneDrivingIsNotPutDownInThePlayersCar()
        {
            const double SuvLength = 4.8, SuvWidth = 1.9;
            (double least, double movedOn) Run(bool suv)
            {
                var (traffic, scheduler) = Make(Quality.High, true);
                var lane = traffic.Network.Edge("lane:road#0");
                var car = traffic.Spawn(lane.Id, 60, new SpawnOptions { Speed = 7.8 });
                var player = new SpatialAgent
                {
                    Id = "player-car", Kind = "player-car", Obstacle = true, Stationary = true, Speed = 0, Length = SuvLength, Width = SuvWidth,
                    Pose = Beside(lane, 100, -1.3, 0),
                };
                if (suv) scheduler.Spatial.Set(player.Id, player.Pose.X, player.Pose.Z, player);
                bool closing = true;
                var goal = Beside(lane, 140, -4.6, 0);
                traffic.SetIntercept(car.Id, c => closing ? new InterceptGoal { X = goal.X, Z = goal.Z, Speed = 7.8 } : (InterceptGoal?)null);
                double least = double.PositiveInfinity, releasedAt = double.NaN;
                int step = 1;
                for (; step <= 20 * 30; step++)
                {
                    var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = player.Pose.X, ObserverZ = player.Pose.Z };
                    scheduler.Tick(step / 20.0, context);
                    if (closing && (TrafficGraph.ProjectArc(lane, car.Pose).S >= 99 || step >= 20 * 8)) { closing = false; traffic.SetIntercept(car.Id, null); }
                    if (!closing && double.IsNaN(releasedAt)) releasedAt = step / 20.0;
                    least = Math.Min(least, BoxGap(car.Pose, car.Length, CarWidth, player.Pose, SuvLength, SuvWidth));
                    if (!double.IsNaN(releasedAt) && step / 20.0 > releasedAt + 8) break;
                }
                double heldAt = car.Edge == lane.Id ? car.S : double.NaN;
                if (suv) scheduler.Spatial.Remove(player.Id);
                for (int end = step + 20 * 20; step <= end; step++)
                {
                    var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = player.Pose.X, ObserverZ = player.Pose.Z };
                    scheduler.Tick(step / 20.0, context);
                }
                double movedOn = car.Edge != lane.Id ? double.PositiveInfinity : car.S - heldAt;
                TestContext.Progress.WriteLine($"back on its lane beside the SUV ({suv}): released at {releasedAt:0.0} s, least gap {least:0.00} m, on {car.Edge} at {car.S:0.0}, moved on {movedOn:0.0} m, snaps {traffic.BodySnaps}");
                traffic.Dispose();
                scheduler.Dispose();
                return (least, movedOn);
            }
            var with = Run(true);
            Assert.That(with.least, Is.GreaterThanOrEqualTo(0), "never put down in the SUV, nor driven into it");
            Assert.That(with.movedOn, Is.GreaterThan(20), "drives on once the SUV has gone");
        }

        /// <summary>
        /// 0.7.2: the player's car tailgates a car so close its nose is just inside the car's length (a long van, a bumper touch at a
        /// red light): the car still drives off. 0.7.1 held a car for any outline point beside its body, and that held it for good.
        /// </summary>
        [Test]
        public void ACarDrivesOffFromThePlayersCarTouchingItsRear()
        {
            var (traffic, scheduler) = Make(Quality.High, true);
            var lane = traffic.Network.Edge("lane:road#0");
            var car = traffic.Spawn(lane.Id, 50, new SpawnOptions { Speed = 0 });
            var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = car.Pose.X, ObserverZ = car.Pose.Z };
            scheduler.Tick(0.05, context);
            double start = car.S;
            var player = new SpatialAgent
            {
                Id = "player-car", Kind = "player-car", Obstacle = true, Stationary = true, Speed = 0, Length = 4.4, Width = 1.9,
                Pose = Beside(lane, start - car.Length / 2 - 4.4 / 2 + 0.1, 0, 0),
            };
            scheduler.Spatial.Set(player.Id, player.Pose.X, player.Pose.Z, player);
            for (int step = 2; step <= 20 * 10; step++) scheduler.Tick(step / 20.0, context);
            TestContext.Progress.WriteLine($"tailgated: moved {car.S - start:0.0} m in 10 s");
            Assert.That(car.S - start, Is.GreaterThan(20), "drives off");
            traffic.Dispose();
            scheduler.Dispose();
        }
    }
}
