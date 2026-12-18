using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>GPS routing over the lane graph (BACKLOG 61): one-way lanes respected, the quicker way chosen, the heading, the tracker and the reroute.</summary>
    public class GpsRouteTests
    {
        /// <summary>
        /// A grid of junctions <paramref name="spacing"/> m apart, (0,0) to ((cols-1)*spacing, (rows-1)*spacing); each street a lane each way,
        /// 2 m right of its centre line, ending 8 m short of the junction centres; at every junction a connector from each lane in to each
        /// lane out (no U-turns). <paramref name="oneWay"/> lists streets "a>b" (junction names "c,r") that run only from a to b.
        /// </summary>
        static LaneGraph Grid(int cols, int rows, double spacing, IEnumerable<string> oneWay = null, IEnumerable<string> missing = null)
        {
            var graph = new LaneGraph();
            var only = new HashSet<string>(oneWay ?? Enumerable.Empty<string>());
            var gone = new HashSet<string>(missing ?? Enumerable.Empty<string>());
            string J(int c, int r) => c + "," + r;
            var lanes = new List<(string id, string from, string to, double dx, double dz)>();
            void Street(int c0, int r0, int c1, int r1)
            {
                string a = J(c0, r0), b = J(c1, r1);
                if (gone.Contains(a + ">" + b) || gone.Contains(b + ">" + a)) return;
                foreach (var (p, q, c, r, cc, rr) in new[] { (a, b, c0, r0, c1, r1), (b, a, c1, r1, c0, r0) })
                {
                    if (only.Contains(q + ">" + p)) continue;
                    double x0 = c * spacing, z0 = r * spacing, x1 = cc * spacing, z1 = rr * spacing;
                    double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)), dx = (x1 - x0) / len, dz = (z1 - z0) / len;
                    // the right of travel (JS frame, +z south, yaw atan2(x, z)): (-dz, dx) is left, so right is (dz, -dx)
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

        static void AssertConnected(TrafficGraph network, GpsPath path)
        {
            for (int i = 1; i < path.Edges.Count; i++)
                Assert.That(network.Edge(path.Edges[i - 1]).Next, Does.Contain(path.Edges[i]), $"{path.Edges[i - 1]} does not lead to {path.Edges[i]}");
            for (int i = 1; i < path.Edges.Count; i++)
            {
                TrafficEdge a = network.Edge(path.Edges[i - 1]), b = network.Edge(path.Edges[i]);
                Assert.That(Math.Sqrt(Math.Pow(a.B.X - b.A.X, 2) + Math.Pow(a.B.Z - b.A.Z, 2)), Is.LessThan(0.5), $"{a.Id} ends away from where {b.Id} starts");
            }
            for (int i = 1; i < path.Points.Count; i++) Assert.That(path.Along[i], Is.GreaterThan(path.Along[i - 1]));
            Assert.That(path.Along[path.Along.Count - 1], Is.EqualTo(path.Length));
        }

        static IEnumerable<string> Lanes(GpsPath path) => path.Edges.Where(e => e.StartsWith("lane:"));

        [Test]
        public void StraightAlongATwoWayStreet()
        {
            var network = new TrafficGraph(Grid(3, 1, 100));
            var gps = new GpsPlanner(network);
            // from near junction 0,0 heading east (+x: yaw pi/2) to near 2,0 on the eastbound side
            var path = gps.Plan(20, -2, Math.PI / 2, 180, -2);
            Assert.That(path, Is.Not.Null);
            Assert.That(Lanes(path), Is.EqualTo(new[] { "lane:0,0>1,0", "lane:1,0>2,0" }));
            AssertConnected(network, path);
            Assert.That(path.Length, Is.EqualTo(160).Within(1.0));
            Assert.That(path.Points[0].X, Is.EqualTo(20).Within(0.01));
            Assert.That(path.Points[path.Points.Count - 1].X, Is.EqualTo(180).Within(0.01));
        }

        [Test]
        public void OneWayStreetIsNeverDrivenAgainstItsWay()
        {
            // a 3 x 2 grid; the top street 1,0 - 2,0 runs only west (2,0 > 1,0), so going east from 0,0 to 2,0 goes round by row 1
            var network = new TrafficGraph(Grid(3, 2, 100, new[] { "2,0>1,0" }));
            var gps = new GpsPlanner(network);
            Assert.That(network.Edge("lane:1,0>2,0"), Is.Null, "the one-way street has no eastbound lane");
            var path = gps.Plan(20, -2, Math.PI / 2, 180, 2);
            Assert.That(path, Is.Not.Null);
            AssertConnected(network, path);
            Assert.That(Lanes(path), Is.EqualTo(new[] { "lane:0,0>1,0", "lane:1,0>1,1", "lane:1,1>2,1", "lane:2,1>2,0", "lane:2,0>1,0" }),
                "round by row 1, up column 2 and onto the one-way street the way it runs");
            Assert.That(path.Length, Is.GreaterThan(300));
            // the other way the one-way street is the direct route
            var back = gps.Plan(180, 2, -Math.PI / 2, 20, 2);
            Assert.That(Lanes(back), Is.EqualTo(new[] { "lane:2,0>1,0", "lane:1,0>0,0" }));
        }

        [Test]
        public void QuickerOfTwoWaysAndUnreachableGoals()
        {
            // a 3 x 3 grid without the street 1,0 - 2,0: from the top left, east, to the street 2,0 - 2,1 goes down column 1 and back up
            var network = new TrafficGraph(Grid(3, 3, 100, null, new[] { "1,0>2,0" }));
            var gps = new GpsPlanner(network);
            var path = gps.Plan(20, -2, Math.PI / 2, 202, 50);
            Assert.That(path, Is.Not.Null);
            AssertConnected(network, path);
            Assert.That(Lanes(path), Is.EqualTo(new[] { "lane:0,0>1,0", "lane:1,0>1,1", "lane:1,1>2,1", "lane:2,1>2,0" }));
            Assert.That(path.Length, Is.LessThan(420), "round one block, not two");
            // nothing near the goal: no route
            Assert.That(gps.Plan(20, -2, null, 5000, 5000), Is.Null);
            // a closed street is avoided like a missing one
            network = new TrafficGraph(Grid(3, 3, 100));
            gps = new GpsPlanner(network);
            var open = gps.Plan(20, -2, Math.PI / 2, 180, -2);
            Assert.That(Lanes(open), Does.Contain("lane:1,0>2,0"));
            network.SetClosed("lane:1,0>2,0");
            var detour = gps.Plan(20, -2, Math.PI / 2, 180, -2);
            Assert.That(detour, Is.Not.Null);
            AssertConnected(network, detour);
            Assert.That(Lanes(detour), Does.Not.Contain("lane:1,0>2,0"));
        }

        [Test]
        public void HeadingPicksTheLaneTheDriverFaces()
        {
            var network = new TrafficGraph(Grid(3, 1, 100));
            var gps = new GpsPlanner(network);
            // standing on the centre line at x 50: east-facing snaps to the eastbound lane, west-facing (yaw -pi/2) to the westbound
            var east = gps.Plan(50, 0, Math.PI / 2, 180, -2);
            Assert.That(east.Start.Edge.Id, Is.EqualTo("lane:0,0>1,0"));
            var west = gps.Plan(50, 0, -Math.PI / 2, 20, 2);
            Assert.That(west.Start.Edge.Id, Is.EqualTo("lane:1,0>0,0"));
            Assert.That(west.Length, Is.EqualTo(30).Within(1.0));
        }

        [Test]
        public void GoalBehindOnTheSameLaneGoesRoundTheBlock()
        {
            var network = new TrafficGraph(Grid(3, 2, 100, new[] { "0,0>1,0", "1,0>2,0" }));
            var gps = new GpsPlanner(network);
            // the top row runs one way east; from x 80 to x 20 on it, facing east: round the block back to it
            var path = gps.Plan(80, -2, Math.PI / 2, 20, -2);
            Assert.That(path, Is.Not.Null);
            AssertConnected(network, path);
            Assert.That(path.Edges.First(), Is.EqualTo("lane:0,0>1,0"));
            Assert.That(path.Edges.Last(), Is.EqualTo("lane:0,0>1,0"));
            Assert.That(path.Length, Is.GreaterThan(250));
        }

        [Test]
        public void TrackerFollowsLeavesAndArrives()
        {
            var network = new TrafficGraph(Grid(3, 2, 100));
            var gps = new GpsPlanner(network);
            var path = gps.Plan(20, -2, Math.PI / 2, 180, -2);
            var tracker = new GpsTracker();
            tracker.Set(path);
            Assert.That(tracker.Update(20, -2), Is.EqualTo(GpsStatus.OnRoute));
            Assert.That(tracker.Update(60, 3), Is.EqualTo(GpsStatus.OnRoute));
            Assert.That(tracker.Along, Is.EqualTo(40).Within(0.5));
            Assert.That(tracker.Off, Is.EqualTo(5).Within(0.01));
            var ahead = new List<GraphPoint>();
            tracker.Ahead(ahead);
            Assert.That(ahead[0].X, Is.EqualTo(60).Within(0.01));
            Assert.That(ahead.Last().X, Is.EqualTo(180).Within(0.01));
            // 20 m off: still on it; 30 m off (down the side street): off route
            Assert.That(tracker.Update(70, 18), Is.EqualTo(GpsStatus.OnRoute));
            Assert.That(tracker.Update(100, 30), Is.EqualTo(GpsStatus.OffRoute));
            Assert.That(tracker.Along, Is.EqualTo(50).Within(0.5), "leaving does not move the progress");
            // the reroute: plan again from where he is, heading south down the side street; the new line starts there and reaches the goal
            var again = gps.Plan(102, 30, 0, 180, -2);
            Assert.That(again, Is.Not.Null);
            AssertConnected(network, again);
            Assert.That(again.Start.Gap, Is.LessThan(tracker.OffRouteDistance), "the new line starts near enough to be on it");
            tracker.Set(again);
            Assert.That(tracker.Update(102, 30), Is.EqualTo(GpsStatus.OnRoute));
            var last = again.Points.Last();
            Assert.That(tracker.Update(last.X - 5, last.Z), Is.EqualTo(GpsStatus.Arrived));
        }

        [Test]
        public void TrackerDoesNotJumpAheadWhereTheRouteComesBack()
        {
            var network = new TrafficGraph(Grid(3, 2, 100, new[] { "0,0>1,0", "1,0>2,0" }));
            var gps = new GpsPlanner(network);
            var path = gps.Plan(80, -2, Math.PI / 2, 20, -2);
            var tracker = new GpsTracker();
            tracker.Set(path);
            // at the start the end of the line (20 m back on the same lane) is near too; the tracker stays at the start
            Assert.That(tracker.Update(80, -2), Is.EqualTo(GpsStatus.OnRoute));
            Assert.That(tracker.Along, Is.LessThan(1));
        }

        [Test]
        public void RealCityGraphRoutesAreConnected()
        {
            var network = new TrafficGraph(Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph")));
            var gps = new GpsPlanner(network);
            var lanes = network.Lanes;
            var rng = new Random(5);
            int found = 0;
            for (int k = 0; k < 20; k++)
            {
                var a = lanes[rng.Next(lanes.Count)];
                var b = lanes[rng.Next(lanes.Count)];
                var pa = TrafficGraph.SampleArc(a, a.Length / 2);
                var pb = TrafficGraph.SampleArc(b, b.Length / 2);
                var path = gps.Plan(pa.X, pa.Z, pa.Yaw, pb.X, pb.Z);
                // the golden graph has parts no lane leads into; where the plain edge-to-edge A* gets there, so does the GPS
                if (network.Route(a.Id, b.Id) != null) Assert.That(path, Is.Not.Null, $"{a.Id} to {b.Id}");
                if (path == null) continue;
                found++;
                AssertConnected(network, path);
                Assert.That(path.Start.Gap, Is.LessThan(25), "starts within the off-route distance");
                Assert.That(path.Goal.Gap, Is.LessThan(25));
                Assert.That(gps.LastExpanded, Is.LessThan(network.ById.Count + 1));
            }
            Assert.That(found, Is.GreaterThanOrEqualTo(10));
        }
    }
}
