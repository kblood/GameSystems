using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>
    /// The pure functions against Goldens/units.json: the walk graph of the real-profile city (createSidewalkGraph on
    /// createRealLaneGraph seed 1704) and its nearest-point query, the sidewalk motion (motion.js), steering (ai/steering.js
    /// pushToward), spawning, itineraries and escape paths (population/index.js), and districtAt.
    /// </summary>
    public class UnitGoldenTests
    {
        private const string File = "units.json";
        private static WalkGraph Graph => Golden.Graph(File);

        [Test]
        public void WalkGraphMatchesTheJs()
        {
            var json = Golden.Load(File).P("graph");
            var t = new ErrorTracker("graph", 0);
            var edges = json.P("edges").A();
            t.Exact(Graph.Edges.Count, edges.Count, "edge count");
            for (int i = 0; i < Math.Min(edges.Count, Graph.Edges.Count); i++)
            {
                var e = edges[i];
                var link = Graph.Edges[i];
                t.Exact(link.Id, e[0].GetString(), $"edge {i} id");
                t.Exact(link.From.Id, e[1].GetString(), $"edge {i} from");
                t.Exact(link.To.Id, e[2].GetString(), $"edge {i} to");
                t.Check(link.Length, e[3].GetDouble(), $"edge {i} length");
                t.Exact(link.Crossing, e[4].Str(), $"edge {i} crossing");
                t.Check(link.Width, e[5].GetDouble(), $"edge {i} width");
            }
            t.Exact(Graph.Walks.Count, json.P("walks").GetInt32(), "walks");
            foreach (var (q, i) in json.P("nearest").A().Select((q, i) => (q, i)))
            {
                var hit = Graph.Nearest(q[0].GetDouble(), q[1].GetDouble());
                t.Exact(hit.Edge.From.Id, q[2].GetString(), $"nearest {i} from");
                t.Exact(hit.Edge.To.Id, q[3].GetString(), $"nearest {i} to");
                t.Check(hit.X, q[4].GetDouble(), $"nearest {i} x");
                t.Check(hit.Y, q[5].GetDouble(), $"nearest {i} y");
                t.Check(hit.Z, q[6].GetDouble(), $"nearest {i} z");
                t.Check(hit.Gap, q[7].GetDouble(), $"nearest {i} gap");
            }
            t.Assert();
        }

        [Test]
        public void SidewalkMotionMatchesTheJs()
        {
            var t = new ErrorTracker("motion", 1e-12);
            var yaw = new ErrorTracker("motion yaw", 1e-12);
            foreach (var (c, i) in Golden.Load(File).P("motion").A().Select((c, i) => (c, i)))
            {
                var link = Graph.Link(c[0].GetString(), c[1].GetString());
                double px = c[2].GetDouble(), pz = c[3].GetDouble(), vx = c[4].GetDouble(), vz = c[5].GetDouble();
                double dt = c[6].GetDouble(), speed = c[7].GetDouble();
                SidewalkMotion.ApproachCorner(px, pz, ref vx, ref vz, link.To.X, link.To.Z, dt, speed);
                t.Check(vx, c[8].GetDouble(), $"{i} approach x");
                t.Check(vz, c[9].GetDouble(), $"{i} approach z");
                SidewalkMotion.KeepWalkProgress(px, pz, ref vx, ref vz, link, speed);
                t.Check(vx, c[10].GetDouble(), $"{i} keep x");
                t.Check(vz, c[11].GetDouble(), $"{i} keep z");
                SidewalkMotion.StepSidewalk(px, pz, vx, vz, dt, link, out double nx, out double ny, out double nz);
                t.Check(nx, c[12].GetDouble(), $"{i} step x");
                t.Check(ny, c[13].GetDouble(), $"{i} step y");
                t.Check(nz, c[14].GetDouble(), $"{i} step z");
                SidewalkMotion.PedestrianMotion(px, pz, nx, nz, dt, 0.3, out double ground, out bool moving, out double facing);
                t.Check(ground, c[15].GetDouble(), $"{i} speed");
                t.Exact(moving, c[16].B(), $"{i} moving");
                yaw.Check(facing, c[17].GetDouble(), $"{i} yaw");
            }
            t.Assert();
            yaw.Assert();
        }

        [Test]
        public void SteeringMatchesTheJs()
        {
            var t = new ErrorTracker("steering", 1e-12);
            foreach (var (c, i) in Golden.Load(File).P("steering").A().Select((c, i) => (c, i)))
            {
                var agents = c.P("agents").A().Select((a, k) => new CrowdActor($"a{k}", a[0].GetInt32(), 0, false, CrowdRng.Create(1))
                {
                    X = a[1].GetDouble(), Z = a[2].GetDouble(), IntentSpeed = k == 0 ? 0 : a[3].GetDouble(),
                }).ToList();
                var grid = new NeighbourGrid();
                grid.Reset(agents);
                var target = c.P("target");
                Steering.PushToward(agents[0], grid, target[0].GetDouble(), target[1].GetDouble(), c.P("speed").GetDouble());
                var o = c.P("out");
                t.Check(agents[0].VelX, o[0].GetDouble(), $"{i} vx");
                t.Check(agents[0].VelZ, o[1].GetDouble(), $"{i} vz");
                t.Check(agents[0].IntentSpeed, o[2].GetDouble(), $"{i} speed");
                t.Exact(agents[0].IntentMoving, o[3].B(), $"{i} moving");
            }
            t.Assert();
        }

        [Test]
        public void SpawnPicksMatchTheJs()
        {
            var t = new ErrorTracker("spawn", 0);
            foreach (var (c, i) in Golden.Load(File).P("spawn").A().Select((c, i) => (c, i)))
            {
                double ox = c.P("observer")[0].GetDouble(), oz = c.P("observer")[1].GetDouble();
                var actors = c.P("actors").A().Select((a, k) => new CrowdActor($"a{k}", k, 0, false, CrowdRng.Create(1))
                {
                    Edge = Graph.Link(a[0].GetString(), a[1].GetString()), X = a[2].GetDouble(), Y = Graph.Curb, Z = a[3].GetDouble(),
                }).ToList();
                var rng = CrowdRng.Create(c.P("seed").GetDouble());
                Func<double, double, double, bool> visible = null;
                if (!c.P("view").IsNull())
                {
                    double vx = c.P("view")[0].GetDouble(), vz = c.P("view")[1].GetDouble();
                    visible = (x, y, z) => (x - ox) * vx + (z - oz) * vz > 0;
                }
                Func<double, double, double, bool> eligible = c.P("eligible").B() ? (x, y, z) => Math.Abs(x) < 400 : (Func<double, double, double, bool>)null;
                var pick = Population.SelectPersonSpawn(Graph.Walks, actors, ox, oz, c.P("inner").GetDouble(), c.P("outer").GetDouble(),
                    c.P("preferred").GetDouble(), visible, eligible, rng.Next);
                var expected = c.P("pick");
                t.Exact(pick.HasValue, !expected.IsNull(), $"{i} picked");
                if (pick.HasValue && !expected.IsNull())
                {
                    t.Exact(pick.Value.Edge.From.Id, expected[0].GetString(), $"{i} from");
                    t.Exact(pick.Value.Edge.To.Id, expected[1].GetString(), $"{i} to");
                    t.Check(pick.Value.X, expected[2].GetDouble(), $"{i} x");
                    t.Check(pick.Value.Y, expected[3].GetDouble(), $"{i} y");
                    t.Check(pick.Value.Z, expected[4].GetDouble(), $"{i} z");
                }
                t.Exact(rng.State, c.P("state").GetUInt32(), $"{i} generator");
            }
            t.Assert();
        }

        private static List<string> Path(IEnumerable<WalkLink> path) => path.Select(l => l.From.Id + ">" + l.To.Id).ToList();
        private static List<string> Path(JsonElement path) => path.EnumerateArray().Select(p => p[0].GetString() + ">" + p[1].GetString()).ToList();

        [Test]
        public void ItinerariesAndEscapePathsMatchTheJs()
        {
            var t = new ErrorTracker("paths", 0);
            var path = new List<WalkLink>();
            foreach (var (c, i) in Golden.Load(File).P("itinerary").A().Select((c, i) => (c, i)))
            {
                var start = Graph.ById[c.P("start").GetString()];
                var previous = c.P("previous").IsNull() ? null : Graph.ById[c.P("previous").GetString()];
                var rng = CrowdRng.Create(c.P("seed").GetDouble());
                bool hasCenter = !c.P("center").IsNull();
                Population.Itinerary(start, previous, rng.Next, hasCenter, hasCenter ? c.P("center")[0].GetDouble() : 0,
                    hasCenter ? c.P("center")[1].GetDouble() : 0, c.P("radius").GetDouble(), path);
                t.Sequence(Path(path), Path(c.P("path")), $"itinerary {i}");
                t.Exact(rng.State, c.P("state").GetUInt32(), $"itinerary {i} generator");
            }
            foreach (var (c, i) in Golden.Load(File).P("escape").A().Select((c, i) => (c, i)))
            {
                Population.EscapePath(Graph.ById[c.P("start").GetString()], c.P("danger")[0].GetDouble(), c.P("danger")[1].GetDouble(), path);
                t.Sequence(Path(path), Path(c.P("path")), $"escape {i}");
            }
            t.Assert();
        }

        [Test]
        public void DistrictsMatchTheJs()
        {
            var map = Golden.Districts(File);
            var t = new ErrorTracker("districts", 0);
            foreach (var (c, i) in Golden.Load(File).P("districtAt").A().Select((c, i) => (c, i)))
                t.Exact(map.At(c[0].GetDouble(), c[1].GetDouble()), c[2].GetString(), $"district {i}");
            Assert.That(t.Count, Is.GreaterThan(100));
            t.Assert();
        }
    }
}
