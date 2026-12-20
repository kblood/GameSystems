using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// 0.11.0: <see cref="TurnSignals"/>, when a traffic car blinks. One junction at (0, 100): lane "in" runs north along +z into it,
    /// and connectors lead on to a lane east (+x: a left turn in the lane graph's frame, + yaw), west (a right turn) and on north.
    /// </summary>
    public class TurnSignalTests
    {
        static LaneGraph Junction()
        {
            var graph = new LaneGraph();
            void Lane(string id, double x0, double z0, double x1, double z1)
            {
                double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
                graph.Nodes.Add(new LaneNode { Id = id + ":s", X = x0, Z = z0 });
                graph.Nodes.Add(new LaneNode { Id = id + ":e", X = x1, Z = z1 });
                graph.Edges.Add(new LaneEdge
                {
                    Id = id, Kind = "lane", From = id + ":s", To = id + ":e", SpeedLimit = 13.4, DirectionX = (x1 - x0) / len, DirectionZ = (z1 - z0) / len,
                    LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "local",
                });
            }
            void Connector(string to, string turn) => graph.Edges.Add(new LaneEdge
            {
                Id = "turn:in:" + to, Kind = "connector", From = "in:e", To = to + ":s", SpeedLimit = 8, Turn = turn, Intersection = "j",
            });
            Lane("in", 0, 0, 0, 92);
            Lane("east", 8, 100, 200, 100);
            Lane("west", -8, 100, -200, 100);
            Lane("north", 0, 108, 0, 300);
            Connector("east", "left");
            Connector("west", "right");
            Connector("north", "straight");
            graph.Intersections.Add(new LaneIntersection
            {
                Id = "j", X = 0, Z = 100, Incoming = new List<string> { "in" }, Outgoing = new List<string> { "east", "west", "north" },
            });
            foreach (var node in graph.Nodes) if (node.Id == "in:e" || node.Id.EndsWith(":s") && node.Id != "in:s") node.Intersection = "j";
            return graph;
        }

        static TrafficSystem Make() => Make(false, out _);

        static TrafficSystem Make(bool bicycle, out SimulationScheduler scheduler)
        {
            scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = Junction(), Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = bicycle,
            });
            traffic.SetQuality(Quality.High);
            return traffic;
        }

        static TrafficCar Car(TrafficSystem traffic, double s, string to, double lateral = 0, string role = "civilian", double speed = 0) =>
            traffic.Spawn("in", s, new SpawnOptions { Role = role, Speed = speed, Lateral = lateral, Route = new List<string> { "in", "turn:in:" + to, to } });

        static TrafficEdge Arc(params double[] yaws)
        {
            var edge = new TrafficEdge { Id = "c", Kind = "connector", Raw = new LaneEdge { Kind = "connector" } };
            foreach (double yaw in yaws) edge.Segments.Add(new ArcSegment { Yaw = yaw, Size = 1 });
            return edge;
        }

        [Test]
        public void AConnectorTurnsByItsLabelElseByHowItsLineBends()
        {
            var traffic = Make();
            Assert.That(TurnSignals.TurnOf(traffic.Network.Edge("turn:in:east")), Is.EqualTo(TurnSignal.Left));
            Assert.That(TurnSignals.TurnOf(traffic.Network.Edge("turn:in:west")), Is.EqualTo(TurnSignal.Right));
            Assert.That(TurnSignals.TurnOf(traffic.Network.Edge("turn:in:north")), Is.EqualTo(TurnSignal.None));
            Assert.That(TurnSignals.TurnOf(traffic.Network.Edge("in")), Is.EqualTo(TurnSignal.None), "a lane is no turn");
            Assert.That(TurnSignals.TurnOf(null), Is.EqualTo(TurnSignal.None));
            // unlabelled: + yaw is a left turn; a slight bend is none
            Assert.That(TurnSignals.TurnOf(Arc(0, 0.8, Math.PI / 2)), Is.EqualTo(TurnSignal.Left));
            Assert.That(TurnSignals.TurnOf(Arc(Math.PI, Math.PI / 2)), Is.EqualTo(TurnSignal.Right));
            Assert.That(TurnSignals.TurnOf(Arc(-0.85 * Math.PI, 0.85 * Math.PI)), Is.EqualTo(TurnSignal.Right), "measured the short way round");
            Assert.That(TurnSignals.TurnOf(Arc(0, 0.2)), Is.EqualTo(TurnSignal.None));
            var uTurn = Arc(0, Math.PI);
            uTurn.Raw.UTurn = true;
            Assert.That(TurnSignals.TurnOf(uTurn), Is.EqualTo(TurnSignal.Left), "a U-turn shows left");
        }

        [Test]
        public void ACarSignalsItsNextTurnOnceItIsWithinReachAndWhileItTurns()
        {
            var traffic = Make();
            Assert.That(TurnSignals.Reach(0), Is.EqualTo(30));
            Assert.That(TurnSignals.Reach(18), Is.EqualTo(55));
            var far = Car(traffic, 10, "east");
            Assert.That(TurnSignals.Of(traffic, far), Is.EqualTo(TurnSignal.None), "82 m short of the junction, standing");
            far.Speed = 13.4;
            Assert.That(TurnSignals.Of(traffic, far), Is.EqualTo(TurnSignal.None), "still beyond 43.5 m at 13.4 m/s");
            var left = Car(traffic, 70, "east");
            Assert.That(TurnSignals.Of(traffic, left), Is.EqualTo(TurnSignal.Left));
            Assert.That(TurnSignals.NextTurn(traffic, left, 30, out double metres), Is.EqualTo(TurnSignal.Left));
            Assert.That(metres, Is.EqualTo(22).Within(1e-6));
            var right = Car(traffic, 60, "west", speed: 12);
            Assert.That(TurnSignals.Of(traffic, right), Is.EqualTo(TurnSignal.Right), "32 m ahead is within reach at 12 m/s");
            Assert.That(TurnSignals.Of(traffic, Car(traffic, 80, "north")), Is.EqualTo(TurnSignal.None), "straight on");
            // on the connector itself
            var turning = traffic.Spawn("in", 90, new SpawnOptions { Speed = 0, Route = new List<string> { "in", "turn:in:east", "east" } });
            turning.Edge = "turn:in:east";
            turning.S = 3;
            turning.Route.RemoveAt(0);
            Assert.That(TurnSignals.Of(traffic, turning), Is.EqualTo(TurnSignal.Left));
            // on the lane after it, the turn is behind it
            turning.Edge = "east";
            turning.S = 5;
            turning.Route.RemoveAt(0);
            turning.Pose = TrafficGraph.SampleArc(traffic.Network.Edge("east"), 5);
            Assert.That(TurnSignals.Of(traffic, turning), Is.EqualTo(TurnSignal.None));
        }

        [Test]
        public void ACarOffItsLineSignalsBackTowardsIt()
        {
            var traffic = Make();
            var kerb = Car(traffic, 20, "north", lateral: 2.4);
            Assert.That(TurnSignals.LaneOffset(traffic, kerb), Is.EqualTo(2.4).Within(1e-6), "+ is the right, the kerb");
            Assert.That(TurnSignals.Of(traffic, kerb), Is.EqualTo(TurnSignal.Left), "pulls out from the kerb to the left");
            var other = Car(traffic, 30, "north", lateral: -1.5);
            Assert.That(TurnSignals.Of(traffic, other), Is.EqualTo(TurnSignal.Right));
            var near = Car(traffic, 40, "north", lateral: 0.5);
            Assert.That(TurnSignals.Of(traffic, near), Is.EqualTo(TurnSignal.None), "half a metre off is on its line");
            // a car pulling out right before its turn signals the pull-out first, then the turn
            var both = Car(traffic, 75, "east", lateral: 2.4);
            Assert.That(TurnSignals.Of(traffic, both), Is.EqualTo(TurnSignal.Left));
            var both2 = Car(traffic, 85, "west", lateral: 2.4);
            Assert.That(TurnSignals.Of(traffic, both2), Is.EqualTo(TurnSignal.Left), "pull-out first");
            both2.Lateral = 0;
            both2.Pose = TrafficGraph.SampleArc(traffic.Network.Edge("in"), both2.S);
            Assert.That(TurnSignals.Of(traffic, both2), Is.EqualTo(TurnSignal.Right), "then the turn");
        }

        /// <summary>A car put at the kerb and held there (a parked car joining traffic) blinks while it waits, then pulls out.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AHaltedCarKeepsItsKerbOffsetAndPullsOutOnceItGoes(bool bicycle)
        {
            var traffic = Make(bicycle, out var scheduler);
            var car = traffic.Spawn("in", 20, new SpawnOptions { Speed = 0, Lateral = 2.6, HoldOffset = true, Route = new List<string> { "in", "turn:in:north", "north" } });
            traffic.Halt(car.Id, 2);
            double now = 0;
            void Run(double until)
            {
                for (; now < until; now += 0.05)
                    scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 0, ObserverZ = 20 });
            }
            Run(1.5);
            Assert.That(TurnSignals.LaneOffset(traffic, car), Is.EqualTo(2.6).Within(0.05), "held at the kerb");
            Assert.That(car.S, Is.EqualTo(20).Within(0.05));
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.Left), "blinking towards the lane");
            Run(12);
            Assert.That(car.Pose.Z, Is.GreaterThan(25), "it drove off");
            Assert.That(Math.Abs(TurnSignals.LaneOffset(traffic, car)), Is.LessThan(TurnSignals.PullOutOffset), "back on its line");
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.None));
        }

        [Test]
        public void ABrokenDownOrParkedCarShowsItsHazardsAndAPoliceStopDoesNot()
        {
            var traffic = Make();
            var car = Car(traffic, 70, "east");
            traffic.Halt(car.Id, 5);
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.Left), "a short hold is no breakdown");
            traffic.Halt(car.Id, 3600);
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.Hazard));
            traffic.Halt(car.Id, 0);
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.Left), "released");
            car.Abandoning = true;
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.Hazard), "left on the road");
            var police = Car(traffic, 30, "north", role: "police");
            traffic.Halt(police.Id, 1e6);
            Assert.That(TurnSignals.Of(traffic, police), Is.EqualTo(TurnSignal.None));
        }

        [Test]
        public void SirensChasesAndSteeredCarsShowNothing()
        {
            var traffic = Make();
            var car = Car(traffic, 70, "east");
            car.Response = new ResponseState { Siren = true };
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.None));
            car.Response = null;
            car.Criminal = new CriminalState();
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.None));
            car.Criminal = null;
            car.Steered = true;
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.None));
            car.Steered = false;
            car.Pass = new PassState { Side = -1 };
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.Left), "passes on the left");
            car.Pass.Side = 1;
            Assert.That(TurnSignals.Of(traffic, car), Is.EqualTo(TurnSignal.Right));
            Assert.That(TurnSignals.Of(null, car), Is.EqualTo(TurnSignal.None));
            Assert.That(TurnSignals.Of(traffic, null), Is.EqualTo(TurnSignal.None));
        }
    }
}
