using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>Loads the JS goldens (Goldens/*.json, written by generate.mjs) and converts their values. JSON null stands for +/-Infinity or NaN.</summary>
    internal static class Golden
    {
        private static readonly Dictionary<string, JsonDocument> cache = new Dictionary<string, JsonDocument>();
        private static readonly Dictionary<string, WalkGraph> graphs = new Dictionary<string, WalkGraph>();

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
        public static double D(this JsonElement e) => e.IsNull() ? double.PositiveInfinity : e.GetDouble();
        public static string Str(this JsonElement e) => e.IsNull() ? null : e.GetString();
        public static JsonElement P(this JsonElement e, string key) => e.GetProperty(key);
        public static List<JsonElement> A(this JsonElement e) => e.EnumerateArray().ToList();
        public static bool B(this JsonElement e) => e.ValueKind == JsonValueKind.True;

        /// <summary>The walk graph a golden file carries (its <c>walk</c> section), built once per file.</summary>
        public static WalkGraph Graph(string file)
        {
            lock (graphs)
            {
                if (graphs.TryGetValue(file, out var graph)) return graph;
                var root = Load(file);
                double curb = root.P("meta").P("curb").GetDouble();
                var walk = root.P("walk");
                var nodes = walk.P("nodes").EnumerateArray().Select(n => new WalkNodeData(n.P("id").GetString(), n.P("x").GetDouble(), n.P("z").GetDouble()));
                var edges = walk.P("edges").EnumerateArray().Select(e => new WalkEdgeData(e.P("a").GetString(), e.P("b").GetString(), e.P("kind").Str(),
                    e.P("id").Str(), e.P("width").IsNull() ? (double?)null : e.P("width").GetDouble()));
                return graphs[file] = WalkGraph.Build(nodes, edges, curb);
            }
        }

        /// <summary>The real frame's districts a golden file carries.</summary>
        public static DistrictMap Districts(string file)
        {
            var map = new DistrictMap();
            foreach (var d in Load(file).P("districts").EnumerateArray())
                map.Add(d.P("id").GetString(), d.P("polygon").EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble())).ToList());
            return map;
        }

        public static WalkLink Link(this WalkGraph graph, string from, string to) => graph.ById[from].Links.First(l => l.To.Id == to);
        public static WalkLink Link(this WalkGraph graph, JsonElement pair) => pair.IsNull() ? null : graph.Link(pair[0].GetString(), pair[1].GetString());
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

        public bool Ok => Failures.Count == 0;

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
