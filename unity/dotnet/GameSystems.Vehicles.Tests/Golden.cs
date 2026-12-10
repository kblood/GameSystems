using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    /// <summary>Loads the JS goldens (Goldens/*.json, written by generate-goldens.mjs) and converts their values.</summary>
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
        public static double D(this JsonElement e) => e.GetDouble();
        public static double D(this JsonElement e, string key) => e.GetProperty(key).GetDouble();
        public static int I(this JsonElement e, string key) => e.GetProperty(key).GetInt32();
        public static bool B(this JsonElement e, string key) => e.GetProperty(key).GetBoolean();
        public static string S(this JsonElement e, string key) => e.GetProperty(key).GetString();
        public static JsonElement P(this JsonElement e, string key) => e.GetProperty(key);
        public static bool Has(this JsonElement e, string key) => e.TryGetProperty(key, out JsonElement v) && !v.IsNull();
        public static IEnumerable<JsonElement> A(this JsonElement e) => e.EnumerateArray();
        public static IEnumerable<JsonElement> A(this JsonElement e, string key) => e.GetProperty(key).EnumerateArray();

        public static double[] Doubles(this JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();
        public static float[] Floats(this JsonElement e) => e.EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
        public static int[] Ints(this JsonElement e) => e.EnumerateArray().Select(x => x.GetInt32()).ToArray();

        public static Vec3 V(this JsonElement e)
        {
            double[] v = e.Doubles();
            return new Vec3(v[0], v[1], v[2]);
        }

        public static Vec3 V(this JsonElement e, string key) => e.GetProperty(key).V();
        public static Vec3? NV(this JsonElement e, string key) => e.Has(key) ? e.GetProperty(key).V() : (Vec3?)null;

        public static Quat Q(this JsonElement e)
        {
            double[] v = e.Doubles();
            return new Quat(v[0], v[1], v[2], v[3]);
        }

        public static DynamicsTier Tier(string name) =>
            name == "high" ? DynamicsTier.High : name == "medium" ? DynamicsTier.Medium : name == "low" ? DynamicsTier.Low : DynamicsTier.Minimal;

        public static TireState Tire(JsonElement e) => new TireState
        {
            Condition = TireState.Parse(e.S("state")), Damage = e.D("damage"), DeflateSeconds = e.D("deflateSeconds"),
            FlatDriveSeconds = e.D("flatDriveSeconds"),
        };

        public static TireState[] Tires(JsonElement e) => e.A().Select(Tire).ToArray();

        // --------------------------------------------------------------------------------------------------------------------------
        // Tuning: JSON (camelCase, as dynamicsTuning() returns it) onto the C# fields (PascalCase) by reflection, every key mapped.

        private static readonly Dictionary<string, DynamicsTuning> tunings = new Dictionary<string, DynamicsTuning>();

        public static DynamicsTuning Tuning(string carId)
        {
            lock (tunings)
            {
                if (!tunings.TryGetValue(carId, out DynamicsTuning tuning))
                {
                    tuning = new DynamicsTuning();
                    Fill(tuning, Load("runs.json").P("tuning").P(carId));
                    tunings[carId] = tuning.Validate();
                }
                return tuning.Clone();
            }
        }

        public static void Fill(object target, JsonElement json)
        {
            foreach (JsonProperty property in json.EnumerateObject())
            {
                string name = char.ToUpperInvariant(property.Name[0]) + property.Name.Substring(1);
                FieldInfo field = target.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (field == null) throw new InvalidOperationException($"{target.GetType().Name} has no field for '{property.Name}'");
                field.SetValue(target, Convert(field.FieldType, property.Value, field.GetValue(target)));
            }
        }

        private static object Convert(Type type, JsonElement value, object current)
        {
            if (type == typeof(double)) return value.GetDouble();
            if (type == typeof(Vec3)) return value.V();
            if (type == typeof(double[])) return value.Doubles();
            if (type == typeof(double[][])) return value.A().Select(x => x.Doubles()).ToArray();
            if (type.IsClass && current != null)
            {
                Fill(current, value);
                return current;
            }
            throw new InvalidOperationException($"No conversion to {type.Name}");
        }

        /// <summary>Every JSON key equals the C# field it maps to (bit for bit).</summary>
        public static IEnumerable<string> Differences(object actual, JsonElement json, string path = "")
        {
            foreach (JsonProperty property in json.EnumerateObject())
            {
                string name = char.ToUpperInvariant(property.Name[0]) + property.Name.Substring(1);
                FieldInfo field = actual.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (field == null) { yield return $"{path}{property.Name}: no field"; continue; }
                object value = field.GetValue(actual);
                string here = path + property.Name;
                if (value is double d)
                {
                    if (d != property.Value.GetDouble()) yield return $"{here}: {d} vs {property.Value}";
                }
                else if (value is Vec3 v)
                {
                    if (!v.Equals(property.Value.V())) yield return $"{here}: {v} vs {property.Value}";
                }
                else if (value is double[] list)
                {
                    if (!list.SequenceEqual(property.Value.Doubles())) yield return $"{here}: [{string.Join(",", list)}] vs {property.Value}";
                }
                else if (value is double[][] table)
                {
                    double[][] expected = property.Value.A().Select(x => x.Doubles()).ToArray();
                    if (table.Length != expected.Length || table.Where((row, k) => !row.SequenceEqual(expected[k])).Any())
                        yield return $"{here}: table differs";
                }
                else
                {
                    foreach (string inner in Differences(value, property.Value, here + ".")) yield return inner;
                }
            }
        }
    }

    /// <summary>
    /// Tracks the worst error of a golden set. Error metric: |actual - expected| / max(|expected|, 1), i.e. relative for magnitudes
    /// above 1 and absolute below (forces of thousands of newtons next to slip ratios of 1e-9 share one scale this way).
    /// </summary>
    internal sealed class ErrorTracker
    {
        public readonly string Name;
        public readonly double Tolerance;
        public double Worst;
        public string WorstAt = "";
        public int Count;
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

        public void Check(double actual, double expected, string at)
        {
            Count++;
            double error = Error(actual, expected);
            if (error > Worst || (Worst == 0 && WorstAt == ""))
            {
                Worst = error;
                WorstAt = at;
            }
            if (!(error <= Tolerance) && Failures.Count < 20) Failures.Add($"{at}: {actual:R} vs {expected:R} (error {error:E3})");
        }

        public void Check(JsonElement expected, double actual, string at) => Check(actual, expected.GetDouble(), at);

        public void Check(Vec3 actual, Vec3 expected, string at)
        {
            Check(actual.X, expected.X, at + ".x");
            Check(actual.Y, expected.Y, at + ".y");
            Check(actual.Z, expected.Z, at + ".z");
        }

        public void Check(Quat actual, Quat expected, string at)
        {
            Check(actual.X, expected.X, at + ".x");
            Check(actual.Y, expected.Y, at + ".y");
            Check(actual.Z, expected.Z, at + ".z");
            Check(actual.W, expected.W, at + ".w");
        }

        public void Exact(bool equal, string at)
        {
            Count++;
            if (!equal && Failures.Count < 20) Failures.Add($"{at}: differs");
        }

        public void Exact<T>(T actual, T expected, string at)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(actual, expected) && Failures.Count < 20) Failures.Add($"{at}: {actual} vs {expected}");
        }

        /// <summary>Reports the worst error (TestContext and the shared summary) and fails on any value out of tolerance.</summary>
        public void Assert()
        {
            string line = $"{Name}: {Count} values, worst error {Worst:E3} at {WorstAt} (tolerance {Tolerance:E0})";
            TestContext.Progress.WriteLine(line);
            Report.Add(line);
            NUnit.Framework.Assert.That(Failures, Is.Empty, line + "\n" + string.Join("\n", Failures));
        }

        public static readonly List<string> Report = new List<string>();
    }
}
