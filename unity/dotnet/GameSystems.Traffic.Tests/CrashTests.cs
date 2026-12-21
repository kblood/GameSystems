using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>0.15.0: cars knocked out of their lane: let go, back again or left as a wreck, and the traffic round them.</summary>
    public class CrashTests
    {
        sealed class Ad : TrafficAdapter
        {
            public Func<TrafficPose, bool> See = _ => true;
            public Func<TrafficPose, bool> Free = _ => true;
            public Dictionary<string, int> Events = new Dictionary<string, int>();
            public List<string> Gone = new List<string>();
            public override bool? Visible(TrafficPose pose) => See(pose);
            public override bool Fits(TrafficCar car, TrafficPose pose) => Free(pose);
            public override void Emit(string name, TrafficCar car, string reason = null)
            {
                Events.TryGetValue(name, out int n); Events[name] = n + 1;
                if (name == "traffic:despawned") Gone.Add(car.Id + ":" + reason);
            }
        }

        sealed class World : IDisposable
        {
            public TrafficSystem Traffic; public SimulationScheduler Scheduler; public Ad Ad; public double Now, X, Z; public bool Ambient;
            public World(LaneGraph graph, double x = 0, double z = 0, int seed = 5)
            {
                X = x; Z = z; Ad = new Ad(); Scheduler = new SimulationScheduler(() => 0);
                Traffic = new TrafficSystem(new TrafficSystemOptions { Graph = graph, Scheduler = Scheduler, Random = TrafficRun.Lcg(seed), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true, Adapter = Ad });
                Traffic.SetQuality(Quality.High);
            }
            public void Tick(double dt = 0.05) { Scheduler.Tick(Now, new SchedulerContext { Active = true, Ambient = Ambient, Density = 1, ObserverX = X, ObserverZ = Z }); Now += dt; }
            public void Run(double seconds, Action each = null) { for (double end = Now + seconds; Now < end;) { Tick(); each?.Invoke(); } }
            public void Dispose() { Traffic.Dispose(); Scheduler.Dispose(); }
        }

        // two lanes, one each way: "lane:street#0" along +z at x 0, "lane:back#0" the other way at x -3.3
        static LaneGraph Street()
        {
            var graph = new LaneGraph();
            graph.Nodes.Add(new LaneNode { Id = "a", X = 0, Z = 0 }); graph.Nodes.Add(new LaneNode { Id = "b", X = 0, Z = 400 });
            graph.Nodes.Add(new LaneNode { Id = "c", X = -3.3, Z = 400 }); graph.Nodes.Add(new LaneNode { Id = "d", X = -3.3, Z = 0 });
            graph.Edges.Add(new LaneEdge { Id = "lane:street#0", Kind = "lane", From = "a", To = "b", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1, LaneIndex = 0, Lanes = 1, Next = new List<string>() });
            graph.Edges.Add(new LaneEdge { Id = "lane:back#0", Kind = "lane", From = "c", To = "d", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = -1, LaneIndex = 0, Lanes = 1, Next = new List<string>() });
            return graph;
        }

        const string Lane = "lane:street#0", Back = "lane:back#0";

        internal static double Box(SpatialAgent a, SpatialAgent b)
        {
            double L(SpatialAgent s) => double.IsNaN(s.Length) ? 4.5 : s.Length;
            double worst = double.NegativeInfinity, dx = b.Pose.X - a.Pose.X, dz = b.Pose.Z - a.Pose.Z;
            foreach (double yaw in new[] { a.Pose.Yaw, a.Pose.Yaw + Math.PI / 2, b.Pose.Yaw, b.Pose.Yaw + Math.PI / 2 })
            {
                double nx = Math.Sin(yaw), nz = Math.Cos(yaw);
                double R(SpatialAgent s) => Math.Abs(Math.Sin(s.Pose.Yaw) * nx + Math.Cos(s.Pose.Yaw) * nz) * L(s) / 2 + Math.Abs(Math.Cos(s.Pose.Yaw) * nx - Math.Sin(s.Pose.Yaw) * nz) * 0.95;
                worst = Math.Max(worst, Math.Abs(dx * nx + dz * nz) - R(a) - R(b));
            }
            return worst;
        }

        [Test]
        public void ALooseCarIsMovedByItsBodyOnly()
        {
            using var w = new World(Street(), 0, 100);
            var car = w.Traffic.Spawn(Lane, 100, new SpawnOptions { Speed = 10 });
            w.Run(0.5);
            Assert.That(w.Traffic.Loosen(car.Id), Is.True);
            var at = car.Pose;
            w.Run(2);
            Assert.That(car.Pose.X, Is.EqualTo(at.X)); Assert.That(car.Pose.Z, Is.EqualTo(at.Z));
            w.Traffic.MoveBody(car.Id, new TrafficPose(-3, 120, 2), 1, -6);
            Assert.That(car.Edge, Is.EqualTo(Back), "it counts on the lane it is in now");
            Assert.That(car.Speed, Is.EqualTo(6).Within(0.01), "as fast as it goes that lane's way");
            Assert.That(car.S, Is.EqualTo(280).Within(0.1));
            Assert.That(w.Scheduler.Spatial.Query(-3, 120, 1).Contains(car), Is.True);
        }

        [TestCase(0, 0)] [TestCase(1.5, 1.2)] [TestCase(-1.4, 1.57)]
        public void ThoseBehindStopForIt(double x, double yaw)
        {
            using var w = new World(Street(), 0, 100);
            var hit = w.Traffic.Spawn(Lane, 130, new SpawnOptions { Speed = 0 });
            var behind = w.Traffic.Spawn(Lane, 60, new SpawnOptions { Speed = 12 });
            w.Tick();
            w.Traffic.Loosen(hit.Id);
            w.Traffic.MoveBody(hit.Id, new TrafficPose(x, 130, yaw), 0, 0);
            double least = 99;
            w.Run(15, () => least = Math.Min(least, Box(behind, hit)));
            Assert.That(behind.Speed, Is.LessThan(0.1));
            Assert.That(least, Is.InRange(0.3, 14), "it stops short of its box");
        }

        [Test]
        public void ACarThrownOffTheRoadHoldsNoOneUp()
        {
            using var w = new World(Street(), 0, 100);
            var hit = w.Traffic.Spawn(Lane, 100, new SpawnOptions { Speed = 0 });
            var behind = w.Traffic.Spawn(Lane, 50, new SpawnOptions { Speed = 12 });
            w.Tick();
            w.Traffic.Loosen(hit.Id);
            w.Traffic.MoveBody(hit.Id, new TrafficPose(4.5, 100, 0.4), 0, 0);
            w.Run(8);
            Assert.That(behind.Pose.Z, Is.GreaterThan(115));
        }

        [TestCase(0.4, 0.3)] [TestCase(3, 0)] [TestCase(3, -1.57)] [TestCase(3, 1.57)] [TestCase(5, 3.1)] [TestCase(0, 3.1)] [TestCase(-3.3, 1.8)] [TestCase(9, 2.2)] [TestCase(12, -0.5)]
        public void ACarThatCanDriveReturnsToALaneByItself(double x, double yaw)
        {
            using var w = new World(Street(), 0, 100);
            var car = w.Traffic.Spawn(Lane, 100, new SpawnOptions { Speed = 0 });
            w.Tick();
            w.Traffic.Loosen(car.Id);
            w.Traffic.MoveBody(car.Id, new TrafficPose(x, 100, yaw), 0, 0);
            Assert.That(w.Traffic.Rejoin(car.Id), Is.True);
            double jump = 0, turn = 0, back = double.PositiveInfinity;
            var last = car.Pose;
            w.Run(60, () =>
            {
                double step = Math.Sqrt(Math.Pow(car.Pose.X - last.X, 2) + Math.Pow(car.Pose.Z - last.Z, 2));
                if (double.IsInfinity(back)) { jump = Math.Max(jump, step); turn = Math.Max(turn, Math.Abs(Math.Atan2(Math.Sin(car.Pose.Yaw - last.Yaw), Math.Cos(car.Pose.Yaw - last.Yaw)))); }
                last = car.Pose;
                if (car.Crash == CrashState.None && double.IsInfinity(back) && car.Speed > 6) back = w.Now;
            });
            TestContext.WriteLine("x " + x + " yaw " + yaw + ": back at " + back.ToString("0.0") + " s on " + car.Edge);
            Assert.That(back, Is.LessThan(35), "driving on, at speed");
            Assert.That(jump, Is.LessThan(0.6), "it is never put anywhere");
            Assert.That(turn, Is.LessThan(0.1), "nor turned on the spot");
            Assert.That(car.Obstacle, Is.False); Assert.That(car.Stationary, Is.False);
            Assert.That(w.Traffic.BodySnaps, Is.EqualTo(0));
        }

        [Test]
        public void AReturningCarLetsMovingTrafficByAndKeepsOffWhatItCannotSee()
        {
            using var w = new World(Street(), 0, 100);
            var car = w.Traffic.Spawn(Lane, 100, new SpawnOptions { Speed = 0 });
            w.Tick();
            w.Traffic.Loosen(car.Id);
            w.Traffic.MoveBody(car.Id, new TrafficPose(4.6, 100, -0.6), 0, 0);
            w.Ad.Free = p => p.Z < 104.5 || p.X < 2.5; // a lamp post row ahead of it on the pavement
            w.Traffic.Rejoin(car.Id);
            var others = new[] { 85.0, 60, 35 }.Select(s => w.Traffic.Spawn(Lane, s, new SpawnOptions { Speed = 12 })).ToList();
            double least = 99; int bad = 0;
            w.Run(40, () => { foreach (var o in others) least = Math.Min(least, Box(car, o)); if (car.Crash != CrashState.None && !w.Ad.Free(car.Pose)) bad++; });
            Assert.That(least, Is.GreaterThan(0.15), "no one is touched");
            Assert.That(bad, Is.EqualTo(0));
            Assert.That(car.Crash, Is.EqualTo(CrashState.None));
            Assert.That(others.All(o => o.Pose.Z > 200), Is.True, "and they are all by");
        }

        [Test]
        public void ACarWithNoWayOutStandsAndIsPassedUntilThereIsOne()
        {
            using var w = new World(Street(), 0, 100);
            var car = w.Traffic.Spawn(Lane, 130, new SpawnOptions { Speed = 0 });
            var behind = w.Traffic.Spawn(Lane, 80, new SpawnOptions { Speed = 10 });
            w.Tick();
            w.Traffic.Loosen(car.Id);
            w.Traffic.MoveBody(car.Id, new TrafficPose(0.8, 130, 0.9), 0, 0);
            bool walled = true;
            var at = new TrafficPose(0.8, 130, 0.9);
            w.Ad.Free = p => !walled || Math.Abs(p.X - at.X) + Math.Abs(p.Z - at.Z) < 0.05;
            w.Traffic.Rejoin(car.Id);
            w.Run(40);
            Assert.That(car.Crash, Is.EqualTo(CrashState.Returning)); Assert.That(car.Stationary, Is.True);
            Assert.That(behind.Pose.Z, Is.GreaterThan(145), "the car behind went round it");
            walled = false;
            w.Run(20);
            Assert.That(car.Crash, Is.EqualTo(CrashState.None));
        }

        [TestCase(0, 0)] [TestCase(0.3, 0.5)] [TestCase(0, 1.57)] [TestCase(0.6, -1.2)] [TestCase(0, 3.0)]
        public void AWreckIsPassedHoweverItLies(double x, double yaw)
        {
            using var w = new World(Street(), 0, 130);
            var wreck = w.Traffic.Spawn(Lane, 130, new SpawnOptions { Speed = 0 });
            var cars = new[] { 90.0, 70, 50 }.Select(s => w.Traffic.Spawn(Lane, s, new SpawnOptions { Speed = 9 })).ToList();
            w.Tick();
            w.Traffic.Loosen(wreck.Id);
            w.Traffic.MoveBody(wreck.Id, new TrafficPose(x, 130, yaw), 0, 0);
            w.Traffic.Wreck(wreck.Id);
            double least = 99, by = double.PositiveInfinity;
            w.Run(120, () => { foreach (var c in cars) least = Math.Min(least, Box(c, wreck)); if (double.IsInfinity(by) && cars.All(c => c.Pose.Z > 145 || w.Traffic.Get(c.Id) == null)) by = w.Now; });
            TestContext.WriteLine("all by at " + by.ToString("0.0") + " s, closest " + least.ToString("0.00") + " m");
            foreach (var c in cars) TestContext.WriteLine($"  {c.Id} at {c.Pose.X:0.0},{c.Pose.Z:0.0} yaw {c.Pose.Yaw:0.00} v {c.Speed:0.0} pass {c.Pass != null} {c.Pass?.Offset:0.0} until {c.Pass?.Until:0} back {c.Pass?.Back:0.0} wait {c.PassWait:0.0} after {c.PassAfter:0.0} steered {c.Steered} blocked {c.Blocked}");
            Assert.That(by, Is.LessThan(100), "all three get by");
            Assert.That(least, Is.GreaterThan(0.05), "without touching it");
            Assert.That(wreck.Pose.Z, Is.EqualTo(130)); Assert.That(wreck.Crash, Is.EqualTo(CrashState.Wreck));
        }

        [Test]
        public void AWreckInAJunctionShutsOnlyTheWaysItBlocksWhileItLiesThere()
        {
            using var w = new World(PassRoomTests.Grid(3, 3, 100), 100, 100);
            var car = w.Traffic.Spawn("lane:0,1>1,1", 60, new SpawnOptions { Speed = 0 });
            w.Tick();
            int before = w.Traffic.Network.Stats().Closures;
            w.Traffic.Loosen(car.Id);
            w.Traffic.MoveBody(car.Id, new TrafficPose(102, 98, 0.8), 0, 0);
            w.Traffic.Wreck(car.Id);
            int shut = w.Traffic.Network.Stats().Closures - before;
            Assert.That(shut, Is.InRange(1, 11), "some of the twelve ways");
            Assert.That(w.Traffic.Network.ById.Values.Where(e => w.Traffic.Network.IsClosed(e.Id)).All(e => e.IsConnector), Is.True);
            var others = new[] { "lane:0,1>1,1", "lane:1,0>1,1", "lane:2,1>1,1", "lane:1,2>1,1" }.Select(l => w.Traffic.Spawn(l, 30, new SpawnOptions { Speed = 8 })).ToList();
            double least = 99;
            w.Run(60, () => { foreach (var o in others) if (w.Traffic.Get(o.Id) != null) least = Math.Min(least, Box(o, car)); });
            int through = others.Count(o => w.Traffic.Get(o.Id) != null && !o.Edge.EndsWith(">1,1"));
            TestContext.WriteLine("shut " + shut + ", through " + through + ", closest " + least.ToString("0.00"));
            Assert.That(least, Is.GreaterThan(0));
            Assert.That(through, Is.GreaterThanOrEqualTo(3));
            w.Traffic.Remove(car.Id);
            Assert.That(w.Traffic.Network.Stats().Closures, Is.EqualTo(before), "open again");
        }

        [Test]
        public void ACarCaughtInTheJunctionBehindAWreckDrivesRoundIt()
        {
            using var w = new World(PassRoomTests.Grid(3, 3, 100), 100, 100);
            var car = w.Traffic.Spawn("lane:0,1>1,1", 80, new SpawnOptions { Speed = 6, Goal = "lane:1,1>2,1" });
            for (int i = 0; i < 400 && w.Traffic.Network.Edge(car.Edge).IsLane; i++) w.Tick();
            Assert.That(w.Traffic.Network.Edge(car.Edge).IsConnector, Is.True);
            var hit = w.Traffic.Spawn("lane:1,1>2,1", 5, new SpawnOptions { Speed = 0 });
            w.Traffic.Loosen(hit.Id);
            w.Traffic.MoveBody(hit.Id, new TrafficPose(car.Pose.X + 9, car.Pose.Z, 0.7), 0, 0);
            w.Traffic.Wreck(hit.Id);
            double least = 99, by = double.PositiveInfinity;
            w.Run(60, () => { if (w.Traffic.Get(car.Id) == null) return; least = Math.Min(least, Box(car, hit)); if (double.IsInfinity(by) && car.Pose.X > hit.Pose.X + 8) by = w.Now; });
            TestContext.WriteLine("by at " + by.ToString("0.0") + " closest " + least.ToString("0.00"));
            TestContext.WriteLine($"  {car.Crash} on {car.Edge} at {car.Pose.X:0.0},{car.Pose.Z:0.0} yaw {car.Pose.Yaw:0.00} gear {car.ReturnGear} stat {car.Stationary} stuck {car.Stuck:0} hit {hit.Pose.X:0.0},{hit.Pose.Z:0.0} detours {w.Traffic.Detours} next {(car.Route.Count > 1 ? car.Route[1] : null)}");
            Assert.That(by, Is.LessThan(45)); Assert.That(least, Is.GreaterThan(0.05));
            Assert.That(w.Ad.Gone, Is.Empty);
        }

        [Test]
        public void AWreckGoesOnlyWhenNoOneHasSeenItForAWhile()
        {
            using var w = new World(Street(), 0, 100);
            var car = w.Traffic.Spawn(Lane, 100, new SpawnOptions { Speed = 0 });
            w.Tick();
            w.Traffic.Loosen(car.Id); w.Traffic.Wreck(car.Id);
            w.Run(60);
            Assert.That(w.Traffic.Get(car.Id), Is.Not.Null, "seen: it stays");
            w.Ad.See = _ => false;
            w.Run(30);
            Assert.That(w.Traffic.Get(car.Id), Is.Not.Null, "unseen but near: it stays");
            w.Z = 160;
            w.Run(15);
            Assert.That(w.Traffic.Get(car.Id), Is.Not.Null);
            w.Run(8);
            Assert.That(w.Traffic.Get(car.Id), Is.Null);
            Assert.That(w.Ad.Gone.Single(), Does.EndWith(":towed"));
        }

        [Test]
        public void NoMoreWrecksThanTheTierHolds()
        {
            using var w = new World(Street(), 0, 0);
            w.Ad.See = _ => false;
            for (int i = 0; i < 9; i++)
            {
                var car = w.Traffic.Spawn(Lane, 60 + 8 * i, new SpawnOptions { Speed = 0 });
                w.Tick();
                w.Traffic.Loosen(car.Id); w.Traffic.Wreck(car.Id);
            }
            Assert.That(w.Traffic.Cars.Count(c => c.Crash == CrashState.Wreck), Is.EqualTo(TrafficSystem.MaxWrecks(Quality.High)));
            Assert.That(w.Traffic.Cars.First().Pose.Z, Is.GreaterThan(80), "the oldest went");
        }

        [Test]
        public void WhatStoodForGoodStandsWhereItWasPushed()
        {
            using var w = new World(Street(), 0, 100);
            var car = w.Traffic.Spawn(Lane, 100, new SpawnOptions { Role = "roadblock" });
            w.Tick();
            w.Traffic.Loosen(car.Id);
            w.Traffic.MoveBody(car.Id, new TrafficPose(1, 103, 0.6), 0, 0);
            w.Traffic.Rejoin(car.Id);
            w.Ad.See = _ => false; w.Z = 0;
            w.Run(40);
            Assert.That(car.Pose.Z, Is.EqualTo(103)); Assert.That(car.Stationary && car.Obstacle, Is.True);
            Assert.That(w.Traffic.Get(car.Id), Is.Not.Null, "and is no wreck to clear");
        }

        [Test]
        public void ACarLeftByItsCrewWhileItIsLooseIsNotDrivenBack()
        {
            using var w = new World(Street(), 0, 100);
            var car = w.Traffic.Spawn(Lane, 100, new SpawnOptions { Role = "police" });
            w.Tick();
            w.Traffic.Loosen(car.Id);
            w.Traffic.MakeStationary(car.Id);
            Assert.That(car.Crash, Is.EqualTo(CrashState.Loose), "its body still moves");
            w.Traffic.Rejoin(car.Id);
            Assert.That(car.Crash, Is.EqualTo(CrashState.Wreck));
        }

        [Test]
        public void APoliceUnitWithAGoalSteersItselfAtOnce()
        {
            using var w = new World(Street(), 0, 100);
            var car = w.Traffic.Spawn(Lane, 100, new SpawnOptions { Role = "police" });
            w.Tick();
            w.Traffic.Loosen(car.Id);
            w.Traffic.MoveBody(car.Id, new TrafficPose(3, 100, 1.2), 0, 0);
            w.Traffic.SetIntercept(car.Id, c => new InterceptGoal { X = 20, Z = 110, Speed = 6 });
            w.Traffic.Rejoin(car.Id);
            w.Run(4);
            Assert.That(car.Crash, Is.EqualTo(CrashState.None)); Assert.That(car.Steered, Is.True); Assert.That(car.Pose.X, Is.GreaterThan(8));
        }

        [TestCase(3u, true)] [TestCase(5u, true)] [TestCase(7u, true)] [TestCase(11u, true)] [TestCase(29u, true)] [TestCase(3u, false)]
        public void TrafficRecoversFromCrashAfterCrash(uint seed, bool crash)
        {
            // ten minutes of a small town with a crash every 12 s: cars thrown about, half of them wrecked
            using var w = new World(PassRoomTests.Grid(4, 4, 110), 165, 165, (int)seed) { Ambient = true };
            w.Ad.See = p => (p.X - 165) * 0.6 + (p.Z - 165) * 0.8 > 0; // the observer looks one way
            var random = TrafficRun.Lcg(seed + 100);
            w.Run(20);
            int doneBefore = w.Traffic.Stats().Completed;
            w.Run(60);
            double usual = (w.Traffic.Stats().Completed - doneBefore) / 60.0;
            double next = w.Now, worstStand = 0;
            var stood = new Dictionary<string, double>();
            int crashes = 0;
            w.Run(300, () =>
            {
                if (crash && w.Now >= next)
                {
                    next = w.Now + 12;
                    var pick = w.Traffic.Cars.Where(c => c.Crash == CrashState.None).OrderBy(_ => random()).FirstOrDefault();
                    if (pick != null)
                    {
                        crashes++;
                        w.Traffic.Loosen(pick.Id);
                        for (int k = 0; k < 8; k++)
                        {
                            var p = new TrafficPose(pick.Pose.X + (random() - 0.5) * 5, pick.Pose.Z + (random() - 0.5) * 5, pick.Pose.Yaw + (random() - 0.5) * 4);
                            var probe = new SpatialAgent { Pose = p, Length = 4.6 };
                            if (w.Traffic.Cars.Any(o => o != pick && Box(probe, o) < 0.3)) continue;
                            w.Traffic.MoveBody(pick.Id, p, 0, 0);
                            break;
                        }
                        if (random() < 0.5) w.Traffic.Wreck(pick.Id); else w.Traffic.Rejoin(pick.Id);
                    }
                }
            });
            // the crashes stop: two minutes on the traffic flows as before
            w.Run(120);
            int from = w.Traffic.Stats().Completed;
            w.Run(60, () =>
            {
                foreach (var c in w.Traffic.Cars)
                {
                    if (c.Crash == CrashState.Wreck || c.Speed > 0.3) stood[c.Id] = w.Now;
                    else if (!stood.ContainsKey(c.Id)) stood[c.Id] = w.Now;
                    worstStand = Math.Max(worstStand, w.Now - stood[c.Id]);
                }
            });
            double after = (w.Traffic.Stats().Completed - from) / 60.0;
            int wrecks = w.Traffic.Cars.Count(c => c.Crash == CrashState.Wreck), returning = w.Traffic.Cars.Count(c => c.Crash == CrashState.Returning);
            var overlaps = new List<string>();
            var all = w.Traffic.Cars.ToList();
            for (int i = 0; i < all.Count; i++) for (int j = i + 1; j < all.Count; j++) if (Box(all[i], all[j]) < -0.3) overlaps.Add(all[i] + " / " + all[j]);
            TestContext.WriteLine($"seed {seed}: {crashes} crashes, junctions a second {usual:0.00} before, {after:0.00} after; rejoined {w.Traffic.Rejoined}, wrecked {w.Traffic.Wrecked}, towed {w.Traffic.Towed}, detours {w.Traffic.Detours}, passes {w.Traffic.Passes}; now {all.Count} cars, {wrecks} wrecks, {returning} returning; longest stand {worstStand:0} s");
            foreach (var c in all.Where(c => c.Speed < 0.3).OrderBy(c => c.Edge).Take(40))
            {
                var e = w.Traffic.Network.Edge(c.Edge); var nx = c.Route.Count > 1 ? c.Route[1] : "-";
                TestContext.WriteLine($"  {c.Id} {c.Role} {c.Crash} on {c.Edge} {c.S:0.0}/{e.Length:0} at {c.Pose.X:0.0},{c.Pose.Z:0.0} yaw {c.Pose.Yaw:0.00} next {nx}{(w.Traffic.Network.IsClosed(nx) ? " CLOSED" : "")} pass {(c.Pass != null)} wait {c.PassWait:0} stuck {c.Stuck:0} stat {c.Stationary} obst {c.Obstacle} seen {w.Ad.See(c.Pose)} granted {c.Granted} kerb {c.ToKerb}/{c.AtKerb} by {c.Blocker?.Id} passes {c.Pass?.Side}*{c.Pass?.Offset:0.0} retreat {c.Pass?.Retreat} steered {c.Steered} since {c.CrashAt:0} hold {w.Traffic.HoldReason(c)}");
            }
            Assert.That(after, Is.GreaterThan(usual * 0.6), "the traffic flows again");
            Assert.That(returning, Is.LessThanOrEqualTo(2)); 
            // (more than the tier holds only while the observer sees them)
            Assert.That(wrecks <= TrafficSystem.MaxWrecks(Quality.High) || w.Traffic.Cars.Where(c => c.Crash == CrashState.Wreck).All(c => w.Ad.See(c.Pose)), Is.True, wrecks + " wrecks");
            Assert.That(worstStand, Is.LessThan(55)); Assert.That(overlaps, Is.Empty);
        }

        // ---- the rules ----------------------------------------------------------------------------------------------------------------

        [Test]
        public void ATyreHoldsNoMoreThanItsGripAndNeverPushesACarAtRest()
        {
            CrashRules.Tyre(3000, 12, -5, 1, 0.85, 300, 1 / 120.0, out double a, out double s);
            Assert.That(Math.Sqrt(a * a + s * s), Is.EqualTo(0.85 * 3000).Within(1)); Assert.That(a, Is.LessThan(0)); Assert.That(s, Is.GreaterThan(0));
            CrashRules.Tyre(3000, 0.001, 0, 1, 0.85, 300, 1 / 120.0, out a, out _);
            Assert.That(0.001 + a / 300 / 120, Is.EqualTo(0).Within(1e-9), "just stopped, not thrown back");
            CrashRules.Tyre(3000, 12, 0, 0, 0.85, 300, 1 / 120.0, out a, out _);
            Assert.That(a, Is.EqualTo(-45).Within(0.1), "it rolls when no one brakes");
            CrashRules.Tyre(0, 12, 3, 1, 0.85, 300, 1 / 120.0, out a, out s);
            Assert.That(a == 0 && s == 0, Is.True, "a wheel in the air holds nothing");
        }

        [TestCase(3, 1, 0, CrashEnd.DrivesOn)] [TestCase(12, 1, 0, CrashEnd.DrivesOn)] [TestCase(19, 1, 0, CrashEnd.Wreck)] [TestCase(5, 0, 0, CrashEnd.Wreck)] [TestCase(14, 1, 1, CrashEnd.Wreck)]
        public void ItDrivesOnUnlessItTookTooMuchOrLiesOnItsSide(double dv, double up, int again, CrashEnd end)
        {
            var r = new CrashRecord();
            r.Hit(dv);
            for (int i = 0; i < again; i++) r.Hit(dv);
            for (int i = 0; i < 240 && !r.Step(1 / 120.0, i < 60 ? 3 : 0, 0, up); i++) { }
            Assert.That(r.Settled, Is.True); Assert.That(r.SinceHit, Is.EqualTo(0.9).Within(0.02)); Assert.That(r.End, Is.EqualTo(end));
        }

        [Test]
        public void AnArmedCarsBodyComesInTimeForAFastStriker()
        {
            Assert.That(CrashRules.Arms(1.4, 0), Is.True); Assert.That(CrashRules.Arms(1.6, 0), Is.False);
            Assert.That(CrashRules.Arms(14, 30), Is.True); Assert.That(CrashRules.Arms(16, 30), Is.False);
            Assert.That(CrashRules.MaxBodies(Quality.Minimal), Is.LessThan(CrashRules.MaxBodies(Quality.High)));
        }
    }
}
