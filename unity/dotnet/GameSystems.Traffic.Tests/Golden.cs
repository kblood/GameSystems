using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>Loads the JS goldens (Goldens/*.json, written by generate.mjs) and converts their values. JSON null stands for +/-Infinity or NaN.</summary>
    internal static class Golden
    {
        private static readonly Dictionary<string, JsonDocument> cache = new Dictionary<string, JsonDocument>();

        public static JsonElement Load(string name)
        {
            lock (cache)
            {
                if (!cache.TryGetValue(name, out JsonDocument document))
                {
                    string file = Path.Combine(TestContext.CurrentContext.TestDirectory, "Goldens", name);
                    cache[name] = document = JsonDocument.Parse(File.ReadAllBytes(file));
                }
                return document.RootElement;
            }
        }

        public static bool IsNull(this JsonElement e) => e.ValueKind == JsonValueKind.Null || e.ValueKind == JsonValueKind.Undefined;
        /// <summary>A number; null (Infinity in the JS) reads as +Infinity.</summary>
        public static double D(this JsonElement e) => e.IsNull() ? double.PositiveInfinity : e.GetDouble();
        public static double? ND(this JsonElement e) => e.IsNull() ? (double?)null : e.GetDouble();
        public static string Str(this JsonElement e) => e.IsNull() ? null : e.GetString();
        public static JsonElement P(this JsonElement e, string key) => e.GetProperty(key);
        public static bool Has(this JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out JsonElement v) && !v.IsNull();
        public static bool HasKey(this JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out _);
        public static JsonElement At(this JsonElement e, int index) => e[index];
        public static List<JsonElement> A(this JsonElement e) => e.EnumerateArray().ToList();
        public static List<string> Strings(this JsonElement e) => e.EnumerateArray().Select(x => x.Str()).ToList();
        public static double? OptD(this JsonElement e, string key) => e.Has(key) ? e.GetProperty(key).GetDouble() : (double?)null;
        public static int? OptI(this JsonElement e, string key) => e.Has(key) ? e.GetProperty(key).GetInt32() : (int?)null;
        public static string OptS(this JsonElement e, string key) => e.Has(key) ? e.GetProperty(key).GetString() : null;
        public static bool OptB(this JsonElement e, string key) => e.Has(key) && e.GetProperty(key).GetBoolean();

        public static Quality Quality(string name) =>
            name == "HIGH" ? Traffic.Quality.High : name == "MEDIUM" ? Traffic.Quality.Medium : name == "LOW" ? Traffic.Quality.Low : Traffic.Quality.Minimal;

        public static PhysicsTier Tier(string name) => name == "medium" ? PhysicsTier.Medium : name == "low" ? PhysicsTier.Low : PhysicsTier.None;

        public static IdmTuning Tuning(JsonElement e) => new IdmTuning(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble(), e[3].GetDouble(), e[4].GetDouble());

        // ---- the lane graph as the JS city generators write it --------------------------------------------------------------------

        private static GraphPoint Point(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Array) return e.GetArrayLength() > 2 ? new GraphPoint(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble()) : new GraphPoint(e[0].GetDouble(), e[1].GetDouble());
            return e.Has("y") ? new GraphPoint(e.P("x").GetDouble(), e.P("z").GetDouble(), e.P("y").GetDouble()) : new GraphPoint(e.P("x").GetDouble(), e.P("z").GetDouble());
        }

        public static LaneGraph LaneGraph(JsonElement json)
        {
            var graph = new LaneGraph();
            foreach (var n in json.P("nodes").EnumerateArray())
                graph.Nodes.Add(new LaneNode { Id = n.OptS("id"), X = n.P("x").GetDouble(), Z = n.P("z").GetDouble(), Intersection = n.OptS("intersection") });
            foreach (var n in json.P("intersections").EnumerateArray())
            {
                graph.Intersections.Add(new LaneIntersection
                {
                    Id = n.OptS("id"), X = n.P("x").GetDouble(), Z = n.P("z").GetDouble(), Mode = n.OptS("mode"),
                    Incoming = n.P("incoming").Strings(), Outgoing = n.P("outgoing").Strings(),
                });
            }
            foreach (var e in json.P("edges").EnumerateArray())
            {
                var edge = new LaneEdge
                {
                    Id = e.OptS("id"), Kind = e.OptS("kind"), From = e.OptS("from"), To = e.OptS("to"), SpeedLimit = e.P("speedLimit").GetDouble(),
                    Class = e.OptS("class"), District = e.OptS("district"), Axis = e.OptS("axis"), Type = e.OptS("type"), Neighbor = e.OptS("neighbor"),
                    Street = e.OptS("street"), Link = e.OptS("link"), LaneIndex = e.OptI("laneIndex"), Lanes = e.OptI("lanes"), Sign = e.OptI("sign"),
                    Intersection = e.OptS("intersection"), Turn = e.OptS("turn"), UTurn = e.OptB("uTurn"), FromLane = e.OptI("fromLane"), ToLane = e.OptI("toLane"),
                    LaneShift = e.OptD("laneShift"),
                };
                if (e.Has("direction")) { edge.DirectionX = e.P("direction")[0].GetDouble(); edge.DirectionZ = e.P("direction")[1].GetDouble(); }
                if (e.Has("path")) edge.Path = e.P("path").EnumerateArray().Select(Point).ToList();
                if (e.Has("control")) edge.Control = Point(e.P("control"));
                if (e.Has("next")) edge.Next = e.P("next").Strings();
                graph.Edges.Add(edge);
            }
            return graph;
        }

        // ---- signal plans ------------------------------------------------------------------------------------------------------------

        /// <summary>A plan as the JS states it: a missing timing takes the default, a null one is Infinity; pedestrian false is no pedestrian interval.</summary>
        public static SignalPlanConfig Plan(JsonElement json)
        {
            var plan = new SignalPlanConfig { Rest = json.OptS("rest") };
            if (json.HasKey("stages"))
            {
                foreach (var s in json.P("stages").EnumerateArray())
                {
                    double? Timing(string key) => s.HasKey(key) ? (s.P(key).IsNull() ? double.PositiveInfinity : s.P(key).GetDouble()) : (double?)null;
                    plan.Stages.Add(new SignalStageConfig { Id = s.OptS("id"), Green = s.OptS("green"), Min = Timing("min"), Max = Timing("max"), Gap = Timing("gap"), Clear = Timing("clear"), Recall = s.OptB("recall") });
                }
            }
            if (json.HasKey("pedestrian"))
            {
                var p = json.P("pedestrian");
                if (p.ValueKind == JsonValueKind.False) plan.NoPedestrian = true;
                else if (p.ValueKind == JsonValueKind.Object) plan.Pedestrian = new PedestrianConfig { Walk = p.OptD("walk"), Clear = p.OptD("clear"), Lockout = p.OptD("lockout") };
            }
            if (json.Has("coordination"))
            {
                var c = json.P("coordination");
                plan.Coordination = new CoordinationConfig { Cycle = c.OptD("cycle"), Offset = c.OptD("offset"), Yield = c.OptD("yield"), Stage = c.OptS("stage") };
            }
            return plan;
        }

        public static string JsString(int? value) => value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "undefined";
        public static string JsString(string value) => value ?? "undefined";
    }

    /// <summary>
    /// Tracks the worst error of a golden set. Error metric: |actual - expected| / max(|expected|, 1), i.e. relative for magnitudes
    /// above 1 and absolute below. Bit-exact matches are counted too.
    /// </summary>
    internal sealed class ErrorTracker
    {
        public readonly string Name;
        public readonly double Tolerance;
        public double Worst;
        public string WorstAt = "";
        public int Count, Exactly;
        public readonly List<string> Failures = new List<string>();

        public ErrorTracker(string name, double tolerance)
        {
            Name = name;
            Tolerance = tolerance;
        }

        public static double Error(double actual, double expected)
        {
            if (double.IsNaN(expected) || double.IsNaN(actual)) return double.IsNaN(expected) == double.IsNaN(actual) ? 0 : double.PositiveInfinity;
            if (double.IsInfinity(expected) || double.IsInfinity(actual)) return actual == expected ? 0 : double.PositiveInfinity;
            return Math.Abs(actual - expected) / Math.Max(Math.Abs(expected), 1);
        }

        /// <summary>A number against a golden one (null: either infinity, or NaN).</summary>
        public void Check(double actual, JsonElement expected, string at)
        {
            if (expected.IsNull())
            {
                Count++;
                if (double.IsInfinity(actual) || double.IsNaN(actual)) Exactly++;
                else if (Failures.Count < 20) Failures.Add($"{at}: {actual:R} vs null (Infinity / NaN)");
                return;
            }
            Check(actual, expected.GetDouble(), at);
        }

        public void Check(double actual, double expected, string at)
        {
            Count++;
            if (actual.Equals(expected)) Exactly++;
            double error = Error(actual, expected);
            if (error > Worst)
            {
                Worst = error;
                WorstAt = at;
            }
            if (!(error <= Tolerance) && Failures.Count < 20) Failures.Add($"{at}: {actual:R} vs {expected:R} (error {error:E3})");
        }

        public void Exact<T>(T actual, T expected, string at)
        {
            Count++;
            if (EqualityComparer<T>.Default.Equals(actual, expected)) Exactly++;
            else if (Failures.Count < 20) Failures.Add($"{at}: {Show(actual)} vs {Show(expected)}");
        }

        public void Sequence<T>(IEnumerable<T> actual, IEnumerable<T> expected, string at)
        {
            var a = actual?.ToList();
            var e = expected?.ToList();
            bool same = a == null || e == null ? a == null && e == null : a.SequenceEqual(e);
            Count++;
            if (same) Exactly++;
            else if (Failures.Count < 20) Failures.Add($"{at}: [{(a == null ? "null" : string.Join(", ", a))}] vs [{(e == null ? "null" : string.Join(", ", e))}]");
        }

        private static string Show(object value) => value == null ? "null" : value is double d ? d.ToString("R", CultureInfo.InvariantCulture) : value.ToString();

        /// <summary>Reports the worst error and fails on any value out of tolerance.</summary>
        public void Assert()
        {
            string line = $"{Name}: {Count} values, {Exactly} bit-exact, worst error {Worst:E3} at {WorstAt} (tolerance {Tolerance:E0})";
            TestContext.Progress.WriteLine(line);
            NUnit.Framework.Assert.That(Failures, Is.Empty, line + "\n" + string.Join("\n", Failures));
        }
    }
}
