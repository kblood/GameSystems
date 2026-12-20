using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static System.FormattableString;

namespace GameSystems.Traffic.Tests
{
    /// <summary>0.10.1 fifth review: the car behind backs off to give a car waiting to pass room to turn out, only where that helps.</summary>
    public class PassRoomTests
    {
        internal static LaneGraph Grid(int cols, int rows, double spacing)
        {
            var graph = new LaneGraph();
            string J(int c, int r) => c + "," + r;
            var lanes = new List<(string id, string from, string to, double dx, double dz)>();
            void Street(int c0, int r0, int c1, int r1)
            {
                string a = J(c0, r0), b = J(c1, r1);
                foreach (var (p, q, c, r, cc, rr) in new[] { (a, b, c0, r0, c1, r1), (b, a, c1, r1, c0, r0) })
                {
                    double x0 = c * spacing, z0 = r * spacing, x1 = cc * spacing, z1 = rr * spacing;
                    double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)), dx = (x1 - x0) / len, dz = (z1 - z0) / len;
                    double rx = dz * 2, rz = -dx * 2;
                    string id = "lane:" + p + ">" + q;
                    graph.Nodes.Add(new LaneNode { Id = id + ":s", X = x0 + dx * 8 + rx, Z = z0 + dz * 8 + rz, Intersection = p });
                    graph.Nodes.Add(new LaneNode { Id = id + ":e", X = x1 - dx * 8 + rx, Z = z1 - dz * 8 + rz, Intersection = q });
                    graph.Edges.Add(new LaneEdge { Id = id, Kind = "lane", From = id + ":s", To = id + ":e", SpeedLimit = 13.4, DirectionX = dx, DirectionZ = dz, LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "local" });
                    lanes.Add((id, p, q, dx, dz));
                }
            }
            for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                {
                    if (c + 1 < cols) Street(c, r, c + 1, r);
                    if (r + 1 < rows) Street(c, r, c, r + 1);
                }
            for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                {
                    string j = J(c, r);
                    graph.Intersections.Add(new LaneIntersection { Id = j, X = c * spacing, Z = r * spacing, Mode = "yield",
                        Incoming = lanes.Where(l => l.to == j).Select(l => l.id).ToList(), Outgoing = lanes.Where(l => l.from == j).Select(l => l.id).ToList() });
                }
            foreach (var inLane in lanes)
                foreach (var outLane in lanes)
                {
                    if (inLane.to != outLane.from || outLane.to == inLane.from) continue;
                    double cross = inLane.dx * outLane.dz - inLane.dz * outLane.dx;
                    string turn = Math.Abs(cross) < 1e-6 ? "straight" : cross > 0 ? "right" : "left";
                    graph.Edges.Add(new LaneEdge { Id = "conn:" + inLane.id + "|" + outLane.id, Kind = "connector", From = inLane.id + ":e", To = outLane.id + ":s", SpeedLimit = 8, Turn = turn, Intersection = inLane.to });
                }
            return graph;
        }

        static LaneGraph Street()
        {
            var graph = new LaneGraph();
            graph.Nodes.Add(new LaneNode { Id = "a", X = 0, Z = 0 });
            graph.Nodes.Add(new LaneNode { Id = "b", X = 0, Z = 400 });
            graph.Nodes.Add(new LaneNode { Id = "c", X = -3.3, Z = 400 });
            graph.Nodes.Add(new LaneNode { Id = "d", X = -3.3, Z = 0 });
            graph.Edges.Add(new LaneEdge { Id = "lane:street#0", Kind = "lane", From = "a", To = "b", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1, LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "collector" });
            graph.Edges.Add(new LaneEdge { Id = "lane:back#0", Kind = "lane", From = "c", To = "d", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = -1, LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "collector" });
            return graph;
        }

        sealed class Ad : TrafficAdapter
        {
            public bool Vis = true;
            public Dictionary<string, int> Events = new Dictionary<string, int>();
            public override bool? Visible(TrafficPose pose) => Vis;
            public override void Emit(string name, TrafficCar car, string reason = null) { Events.TryGetValue(name, out int n); Events[name] = n + 1; }
            public int N(string k) => Events.TryGetValue(k, out int n) ? n : 0;
        }

        static (TrafficSystem, SimulationScheduler, Ad) Make(LaneGraph graph, bool vis = true)
        {
            var ad = new Ad { Vis = vis };
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true, Adapter = ad,
            });
            traffic.SetQuality(Quality.High);
            return (traffic, scheduler, ad);
        }

        static SpatialAgent Left(SimulationScheduler scheduler, double x, double z, double yaw, string id = "left", bool stationary = true)
        {
            var agent = new SpatialAgent { Id = id, Kind = "parked", Obstacle = true, Stationary = stationary, Length = 4.4, Pose = new TrafficPose(x, z, yaw) };
            scheduler.Spatial.Set(agent.Id, x, z, agent);
            return agent;
        }

        static double Box(TrafficCar a, SpatialAgent b, double bl = 4.5)
        {
            double ax = a.Pose.X, az = a.Pose.Z, ayaw = a.Pose.Yaw, al = 4.5, aw = 1.9, bx = b.Pose.X, bz = b.Pose.Z, byaw = b.Pose.Yaw, bw = 1.9;
            double worst = double.NegativeInfinity, dx = bx - ax, dz = bz - az;
            void Axis(double nx, double nz)
            {
                double Reach(double yaw, double l, double w) => Math.Abs(Math.Sin(yaw) * nx + Math.Cos(yaw) * nz) * l / 2 + Math.Abs(Math.Cos(yaw) * nx - Math.Sin(yaw) * nz) * w / 2;
                worst = Math.Max(worst, Math.Abs(dx * nx + dz * nz) - Reach(ayaw, al, aw) - Reach(byaw, bl, bw));
            }
            Axis(Math.Sin(ayaw), Math.Cos(ayaw)); Axis(Math.Cos(ayaw), -Math.Sin(ayaw)); Axis(Math.Sin(byaw), Math.Cos(byaw)); Axis(Math.Cos(byaw), -Math.Sin(byaw));
            return worst;
        }

        static void Tick(SimulationScheduler scheduler, double now, double ox, double oz) =>
            scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = ox, ObserverZ = oz });

        [TestCase(11)] [TestCase(13)]
        public void AnObstacleJustPastAJunctionIsPassed(double d)
        {
            // the start of the lane, not a car, limits the room behind it: it turns out with the room there is (no one can give more)
            var (traffic, scheduler, ad) = Make(Grid(4, 1, 150), true);
            var left = Left(scheduler, 158 + d, -2, Math.PI / 2);
            var car = traffic.Spawn("lane:0,0>1,0", 100, new SpawnOptions { Speed = 8 });
            traffic.Retarget(car.Id, "lane:2,0>3,0");
            double least = double.PositiveInfinity, passedAt = double.NaN;
            for (double now = 0; now < 60 && double.IsNaN(passedAt); now += 0.05)
            {
                Tick(scheduler, now, 150, 0);
                least = Math.Min(least, Box(car, left, 4.4));
                if (car.Pose.X > 158 + d + 8 && Math.Abs(car.Pose.Z + 2) < 0.6) passedAt = now;
            }
            Assert.That(passedAt, Is.LessThan(40), "it gets by");
            Assert.That(least, Is.GreaterThan(0.1), "without touching it");
            traffic.Dispose(); scheduler.Dispose();
        }

        [TestCase(1, true)] [TestCase(2, true)] [TestCase(3, false)]
        public void AQueueBehindACarLeftInItGetsByOrWaitsOnItsLine(int n, bool getsBy)
        {
            // a car in a moving queue is left standing; the one behind the lead backs off for it, and keeps off while it backs into the
            // room; where the queue nose to tail leaves too little room, the lead waits on its line (never half out in the oncoming lane)
            var (traffic, scheduler, ad) = Make(Street(), true);
            var left = Left(scheduler, 0, 100, 0, "left", false);
            var cars = new List<TrafficCar>();
            for (int i = 0; i < n; i++) cars.Add(traffic.Spawn("lane:street#0", 80 - 10 * i, new SpawnOptions { Speed = 6 }));
            var lead = cars[0];
            double least = double.PositiveInfinity, between = double.PositiveInfinity, standingOut = 0, byAt = double.NaN;
            for (double now = 0; now < 240; now += 0.05)
            {
                if (now >= 15) left.Stationary = true;
                Tick(scheduler, now, 0, 100);
                least = Math.Min(least, Box(lead, left, 4.4));
                for (int i = 0; i < cars.Count; i++) for (int j = i + 1; j < cars.Count; j++) between = Math.Min(between, Box(cars[i], cars[j]));
                if (lead.Pose.X < -0.9 && lead.Speed < 0.1) standingOut += 0.05;
                if (double.IsNaN(byAt) && lead.Pose.Z > 110 && Math.Abs(lead.Pose.X) < 0.6) byAt = now;
            }
            if (getsBy) Assert.That(byAt, Is.LessThan(60), "the lead gets by");
            Assert.That(standingOut, Is.LessThan(2), "it never stands out in the oncoming lane");
            Assert.That(least, Is.GreaterThan(0.1), "nor against the obstacle");
            Assert.That(between, Is.GreaterThan(0.5), "nor against the car behind");
            traffic.Dispose(); scheduler.Dispose();
        }

        static LaneGraph OneWay()
        {
            var graph = new LaneGraph();
            graph.Nodes.Add(new LaneNode { Id = "a", X = 0, Z = 0 });
            graph.Nodes.Add(new LaneNode { Id = "b", X = 0, Z = 400 });
            graph.Edges.Add(new LaneEdge { Id = "lane:street#0", Kind = "lane", From = "a", To = "b", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1, LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "collector" });
            return graph;
        }

        [TestCase(2)] [TestCase(3)]
        public void NoOneBacksOffWhereThereIsNoLaneToTurnOutIn(int n)
        {
            var (traffic, scheduler, ad) = Make(OneWay(), true);
            Left(scheduler, 0, 100, 0);
            var cars = new List<TrafficCar>();
            for (int i = 0; i < n; i++) cars.Add(traffic.Spawn("lane:street#0", 60 - 15 * i, new SpawnOptions { Speed = 8 }));
            bool wanted = false;
            for (double now = 0; now < 120; now += 0.05)
            {
                Tick(scheduler, now, 0, 100);
                wanted |= cars[0].WantsRoom;
            }
            Assert.That(wanted, Is.False);
            Assert.That(traffic.Reversals, Is.EqualTo(0));
            traffic.Dispose(); scheduler.Dispose();
        }
    }
}
