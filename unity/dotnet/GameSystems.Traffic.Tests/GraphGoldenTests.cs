using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>graph.js on the real-profile lane graph: the built edges (arc lengths, connector groups, lane order), sampleArc / projectArc and A* routes with closures.</summary>
    public class GraphGoldenTests
    {
        private static JsonElement Graph => Golden.Load("graph.json");

        [Test]
        public void BuiltEdgesMatchJs()
        {
            var network = new TrafficGraph(Golden.LaneGraph(Graph.P("laneGraph")));
            var errors = new ErrorTracker("graph.edges", 1e-12);
            var edges = Graph.P("edges").A();
            errors.Sequence(network.ById.Keys, edges.Select(e => e.P("id").GetString()), "edge order");
            foreach (var e in edges)
            {
                string id = e.P("id").GetString();
                var edge = network.Edge(id);
                if (edge == null) { errors.Exact(id, "missing", id); continue; }
                errors.Exact(edge.Kind, e.OptS("kind"), id + ".kind");
                errors.Check(edge.Length, e.P("length").GetDouble(), id + ".length");
                errors.Exact(edge.Base, e.OptS("base"), id + ".base");
                errors.Exact(edge.IsLane ? edge.Index : (int?)null, e.OptI("index"), id + ".index");
                errors.Exact(edge.Group, e.OptS("group"), id + ".group");
                errors.Exact(edge.Incoming, e.OptS("incoming"), id + ".incoming");
                errors.Exact(edge.Outgoing, e.OptS("outgoing"), id + ".outgoing");
                errors.Sequence(edge.Next, e.P("next").Strings(), id + ".next");
                errors.Sequence(edge.IsLane ? edge.Neighbors : null, e.Has("neighbors") ? e.P("neighbors").Strings() : null, id + ".neighbors");
                errors.Exact(edge.Segments.Count, e.P("segments").GetInt32(), id + ".segments");
                errors.Check(edge.A.X, e.P("a")[0].GetDouble(), id + ".a.x");
                errors.Check(edge.A.Z, e.P("a")[1].GetDouble(), id + ".a.z");
                errors.Check(edge.B.X, e.P("b")[0].GetDouble(), id + ".b.x");
                errors.Check(edge.B.Z, e.P("b")[1].GetDouble(), id + ".b.z");
                errors.Check(edge.Segments[0].Yaw, e.P("yaw0").GetDouble(), id + ".yaw0");
                errors.Check(edge.Segments[edge.Segments.Count - 1].Yaw, e.P("yaw1").GetDouble(), id + ".yaw1");
            }
            errors.Sequence(network.Lanes.Select(l => l.Id), Graph.P("lanes").Strings(), "lanes");
            errors.Sequence(network.Intersections.Values.Select(n => n.Id + "/" + n.Mode), Graph.P("intersections").EnumerateArray().Select(n => n[0].GetString() + "/" + n[1].GetString()), "intersections");
            errors.Assert();
        }

        [Test]
        public void SampleAndProjectMatchJs()
        {
            var network = new TrafficGraph(Golden.LaneGraph(Graph.P("laneGraph")));
            var errors = new ErrorTracker("graph.samples", 1e-9);
            int i = 0;
            foreach (var c in Graph.P("samples").EnumerateArray())
            {
                var edge = network.Edge(c[0].GetString());
                var p = TrafficGraph.SampleArc(edge, c[1].GetDouble());
                errors.Check(p.X, c[2], $"sample[{i}].x");
                errors.Check(p.Z, c[3], $"sample[{i}].z");
                errors.Check(p.Yaw, c[4], $"sample[{i}].yaw");
                var q = TrafficGraph.ProjectArc(edge, c[5].GetDouble(), c[6].GetDouble());
                errors.Check(q.S, c[7], $"sample[{i}].proj.s");
                errors.Check(q.Distance, c[8], $"sample[{i}].proj.distance");
                errors.Check(q.Yaw, c[9], $"sample[{i}].proj.yaw");
                i++;
            }
            errors.Assert();
        }

        [Test]
        public void RoutesAndClosuresMatchJs()
        {
            var network = new TrafficGraph(Golden.LaneGraph(Graph.P("laneGraph")));
            var errors = new ErrorTracker("graph.routes", 0);
            var closed = Graph.P("closed").Strings();
            bool closing = false;
            int i = 0;
            foreach (var c in Graph.P("routes").EnumerateArray())
            {
                bool closedRoute = c.GetArrayLength() > 3;
                if (closedRoute && !closing)
                {
                    foreach (string id in closed) network.SetClosed(id, true);
                    closing = true;
                }
                var route = network.Route(c[0].GetString(), c[1].GetString());
                errors.Sequence(route, c[2].IsNull() ? null : c[2].Strings(), $"route[{i++}] {c[0]} -> {c[1]}");
            }
            foreach (string id in closed) network.SetClosed(id, false);
            var stats = network.Stats();
            var expected = Graph.P("stats");
            errors.Exact(stats.Searches, expected.P("searches").GetInt32(), "stats.searches");
            errors.Exact(stats.Hits, expected.P("hits").GetInt32(), "stats.hits");
            errors.Exact(stats.Cached, expected.P("cached").GetInt32(), "stats.cached");
            errors.Exact(stats.Closures, expected.P("closures").GetInt32(), "stats.closures");
            errors.Assert();
        }
    }
}
