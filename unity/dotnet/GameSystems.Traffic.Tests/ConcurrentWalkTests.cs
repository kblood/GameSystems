using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// The concurrent walk (PedestrianConfig.Concurrent): walkers cross beside the parallel through green, never in an all-red
    /// scramble; a walk holds its stage until its clearance is over; a call alone brings its axis's green; turners yield to a
    /// walker on the crossing they cut while the through cars beside the walk go on.
    /// </summary>
    public class ConcurrentWalkTests
    {
        static readonly PedestrianConfig Walkers = new PedestrianConfig { Concurrent = true, Walk = 7, ClearX = 10, ClearZ = 12, LateWalk = 2 };

        static SignalController Controller() => new SignalController(ActuatedSignals.ActuatedPlan(new[] { "x", "z" }, "x", null, Walkers));

        static Dictionary<string, SignalReading> Call(string stage, bool extend = false) =>
            new Dictionary<string, SignalReading> { [stage] = new SignalReading(true, extend) };

        [Test]
        public void AWalkAlongXRunsBesideTheXGreenThenClearsAndNeverScrambles()
        {
            var c = Controller();
            c.Advance(0);
            var seen = new List<WalkLamp>();
            for (int tick = 1; tick <= 400; tick++)
            {
                double now = tick * 0.1;
                c.Advance(now, null, tick == 10, false);
                var phase = c.Phase();
                Assert.That(phase.Interval, Is.Not.EqualTo("ped").And.Not.EqualTo("pedclear"), $"{now:0.0} s");
                Assert.That(phase.Pedestrian, Is.False);
                Assert.That(phase.WalkZ, Is.EqualTo(WalkLamp.DontWalk), "nobody called the z crossings");
                if (phase.WalkX != WalkLamp.DontWalk) Assert.That(phase.Green, Is.EqualTo("x"), "the x walk only beside the x green");
                if (seen.Count == 0 || seen[seen.Count - 1] != phase.WalkX) seen.Add(phase.WalkX);
            }
            Assert.That(seen, Is.EqualTo(new[] { WalkLamp.DontWalk, WalkLamp.Walk, WalkLamp.Clear, WalkLamp.DontWalk }));
        }

        [Test]
        public void TenMinutesOfRandomCallsHaveNoLongAllRed()
        {
            var c = Controller();
            var rng = new Random(11);
            double allRed = 0, longest = 0;
            int walksX = 0, walksZ = 0;
            WalkLamp lastX = WalkLamp.DontWalk, lastZ = WalkLamp.DontWalk;
            for (int tick = 0; tick <= 6000; tick++)
            {
                double now = tick * 0.1;
                var readings = rng.NextDouble() < 0.05 ? Call(rng.NextDouble() < 0.5 ? "z" : "x", rng.NextDouble() < 0.5) : null;
                c.Advance(now, readings, rng.NextDouble() < 0.01, rng.NextDouble() < 0.01);
                var phase = c.Phase();
                Assert.That(phase.Pedestrian, Is.False, $"{now:0.0} s: a scramble");
                if (phase.Green == null) { allRed += 0.1; longest = Math.Max(longest, allRed); } else allRed = 0;
                if (phase.WalkX == WalkLamp.Walk && lastX != WalkLamp.Walk) walksX++;
                if (phase.WalkZ == WalkLamp.Walk && lastZ != WalkLamp.Walk) walksZ++;
                lastX = phase.WalkX; lastZ = phase.WalkZ;
            }
            TestContext.Progress.WriteLine($"longest all-red {longest:0.0} s, walks x {walksX}, z {walksZ}");
            Assert.That(longest, Is.LessThanOrEqualTo(2.0 + 1e-9), "longest all-red (s)");
            Assert.That(walksX, Is.GreaterThan(5));
            Assert.That(walksZ, Is.GreaterThan(5));
        }

        [Test]
        public void TheSideStageDoesNotGapOutBeforeItsWalkersAreClear()
        {
            var c = Controller();
            c.Advance(0);
            double zGreenAt = -1, walkAt = -1, clearEnd = -1, zEnd = -1;
            for (int tick = 1; tick <= 800 && zEnd < 0; tick++)
            {
                double now = tick * 0.1;
                // a car calls z once; the x arterial keeps calling, so z gaps out at its minimum unless the walk holds it
                var readings = tick < 5 ? Call("z") : Call("x");
                bool pedZ = zGreenAt >= 0 && walkAt < 0;
                c.Advance(now, readings, false, pedZ);
                var phase = c.Phase();
                if (phase.Green == "z" && zGreenAt < 0) zGreenAt = now;
                if (phase.WalkZ == WalkLamp.Walk && walkAt < 0) walkAt = now;
                if (walkAt >= 0 && clearEnd < 0 && phase.WalkZ == WalkLamp.DontWalk) clearEnd = now;
                if (zGreenAt >= 0 && phase.Green != "z" && zEnd < 0) zEnd = now;
            }
            TestContext.Progress.WriteLine($"z green {zGreenAt:0.0} s, walk {walkAt:0.0} s, walkers clear {clearEnd:0.0} s, z ended {zEnd:0.0} s");
            Assert.That(walkAt, Is.GreaterThan(0).And.LessThanOrEqualTo(zGreenAt + 2.2), "the walk starts early in the stage");
            Assert.That(clearEnd - walkAt, Is.EqualTo(7 + 12).Within(0.25), "walk then the z clearance");
            Assert.That(zEnd, Is.GreaterThanOrEqualTo(clearEnd - 1e-9), "z keeps its green until the walkers are clear");
            Assert.That(zEnd - zGreenAt, Is.GreaterThan(11 + 1), "longer than the side stage's max: the walk held it");
        }

        [Test]
        public void APedestrianCallAloneBringsTheSideStreetsGreen()
        {
            var c = Controller();
            c.Advance(0);
            double walk = -1;
            for (int tick = 1; tick <= 600 && walk < 0; tick++)
            {
                double now = tick * 0.1;
                c.Advance(now, null, false, tick == 1);
                var phase = c.Phase();
                if (phase.WalkZ == WalkLamp.Walk) { walk = now; Assert.That(phase.Green, Is.EqualTo("z")); }
            }
            Assert.That(walk, Is.GreaterThan(0).And.LessThan(35), "the z walk within one cycle of a call with no car about");
        }

        [Test]
        public void AV2SnapshotRoundTripsMidWalk()
        {
            var a = Controller();
            a.Advance(0);
            for (int tick = 1; tick <= 40; tick++) a.Advance(tick * 0.1, null, tick == 5, tick == 7);
            Assert.That(a.Phase().WalkX, Is.EqualTo(WalkLamp.Walk));
            var saved = a.Snapshot();
            Assert.That(saved.V, Is.EqualTo(2));
            Assert.That(saved.PedCallZ, Is.True, "the z press waits for the z stage");
            var b = Controller().Restore(saved);
            for (int tick = 41; tick <= 600; tick++)
            {
                a.Advance(tick * 0.1);
                b.Advance(tick * 0.1);
                var pa = a.Phase();
                var pb = b.Phase();
                Assert.That((pb.Green, pb.Interval, pb.WalkX, pb.WalkZ), Is.EqualTo((pa.Green, pa.Interval, pa.WalkX, pa.WalkZ)), $"{tick * 0.1:0.0} s");
            }
            var v1 = Controller().Snapshot();
            v1.V = 1;
            Assert.That(() => Controller().Restore(v1), Throws.Nothing, "a V1 snapshot still restores");
        }

        [Test]
        public void AnAxisWithoutAStageFallsBackToTheExclusiveInterval()
        {
            var c = new SignalController(ActuatedSignals.ActuatedPlan(new[] { "x", "x:1" }, "x", null, Walkers));
            c.Advance(0);
            bool scramble = false;
            for (int tick = 1; tick <= 600 && !scramble; tick++)
            {
                c.Advance(tick * 0.1, null, false, tick == 1);
                var phase = c.Phase();
                scramble = phase.Pedestrian && phase.WalkZ == WalkLamp.Walk && phase.WalkX == WalkLamp.Walk;
            }
            Assert.That(scramble, Is.True, "z walkers with no z stage get the exclusive walk");
        }

        sealed class Adapter : TrafficAdapter
        {
            public string Blocked;
            public override bool Crossing(string intersectionId, TrafficEdge way) => way.Id == Blocked;
        }

        [Test]
        public void ATurnerYieldsToItsCrossingWhileTheThroughCarBesideItGoes()
        {
            var graph = Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph"));
            var network = new TrafficGraph(graph);
            var probe = new ActuatedSignals(network, _ => null);
            TrafficEdge turnLane = null, right = null, throughLane = null, straight = null;
            foreach (var junction in probe.Signalled)
            {
                var lanes = probe.Info.Get(junction.Id).Lanes;
                foreach (var a in lanes)
                {
                    var r = a.Next.Select(network.Edge).FirstOrDefault(e => e != null && e.IsConnector && e.Turn == "right");
                    if (r == null) continue;
                    foreach (var b in lanes)
                    {
                        if (b == a) continue;
                        var s = b.Next.Select(network.Edge).FirstOrDefault(e => e != null && e.IsConnector && e.Turn == "straight" && e.Group == r.Group);
                        if (s == null) continue;
                        turnLane = a; right = r; throughLane = b; straight = s;
                        break;
                    }
                    if (turnLane != null) break;
                }
                if (turnLane != null) break;
            }
            Assert.That(turnLane, Is.Not.Null, "a signalled approach with a right turn and a straight lane beside it");

            var adapter = new Adapter { Blocked = right.Id };
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Adapter = adapter,
                Signals = new ActuatedOptions { Pedestrian = Walkers },
            });
            traffic.SetQuality(Quality.High);
            var turner = traffic.Spawn(turnLane.Id, turnLane.Length - 25, new SpawnOptions { Speed = 5, Route = new List<string> { turnLane.Id, right.Id, right.Next[0] } });
            var through = traffic.Spawn(throughLane.Id, throughLane.Length - 25, new SpawnOptions { Speed = 5, Route = new List<string> { throughLane.Id, straight.Id, straight.Next[0] } });
            Assert.That(turner, Is.Not.Null);
            Assert.That(through, Is.Not.Null);
            var context = new SchedulerContext { Active = true, Ambient = false, ObserverX = turnLane.B.X, ObserverZ = turnLane.B.Z };
            bool throughWent = false, turnerWent = false;
            for (int step = 1; step <= 20 * 90; step++)
            {
                scheduler.Tick(step / 20.0, context);
                if (traffic.Get(through.Id) is TrafficCar t && t.Edge != throughLane.Id) throughWent = true;
                if (traffic.Get(turner.Id) is TrafficCar u && u.Edge != turnLane.Id) turnerWent = true;
            }
            TestContext.Progress.WriteLine($"{right.Intersection}: turner {turnLane.Id} -> {right.Id} held: {!turnerWent}, through {throughLane.Id} -> {straight.Id} went: {throughWent}");
            Assert.That(throughWent, Is.True, "the through car beside the walk goes");
            Assert.That(turnerWent, Is.False, "the turner waits for the walker on its crossing");
            adapter.Blocked = null;
            for (int step = 20 * 90 + 1; step <= 20 * 180 && !turnerWent; step++)
            {
                scheduler.Tick(step / 20.0, context);
                if (traffic.Get(turner.Id) is not TrafficCar u || u.Edge != turnLane.Id) turnerWent = true;
            }
            Assert.That(turnerWent, Is.True, "and turns once the crossing is clear");
            traffic.Dispose();
            scheduler.Dispose();
        }
    }
}
