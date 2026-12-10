using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Weather.Tests
{
    /// <summary>
    /// Compares a C# readout (nested IDictionary / IList / double / bool / string / null) to a JS golden JsonElement.
    /// Numbers pass when |actual - expected| &lt;= Tolerance * max(1, |expected|); everything else must be equal, and both
    /// sides must have the same keys. Keeps the worst absolute and relative error seen.
    /// </summary>
    public sealed class Golden
    {
        public const double Tolerance = 1e-12;
        public double MaxAbs, MaxRel;
        public string WorstPath = "";
        public int Numbers, Values;
        readonly List<string> failures = new List<string>();

        public static JsonElement Load(string file)
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Goldens", file);
            return JsonDocument.Parse(File.ReadAllText(path)).RootElement;
        }

        public void Compare(JsonElement expected, object actual, string path)
        {
            Values++;
            switch (expected.ValueKind)
            {
                case JsonValueKind.Null:
                    if (actual != null) Fail(path, "null", actual);
                    return;
                case JsonValueKind.True:
                case JsonValueKind.False:
                    if (!(actual is bool b) || b != expected.GetBoolean()) Fail(path, expected.GetBoolean(), actual);
                    return;
                case JsonValueKind.String:
                    if (!(actual is string s) || s != expected.GetString()) Fail(path, expected.GetString(), actual);
                    return;
                case JsonValueKind.Number:
                {
                    double want = expected.GetDouble();
                    double got;
                    switch (actual)
                    {
                        case double d: got = d; break;
                        case int i: got = i; break;
                        case uint u: got = u; break;
                        case long l: got = l; break;
                        default: Fail(path, want, actual); return;
                    }
                    Numbers++;
                    double abs = Math.Abs(got - want);
                    double rel = abs / Math.Max(1, Math.Abs(want));
                    if (double.IsNaN(abs)) { Fail(path, want, got); return; }
                    if (abs > MaxAbs) MaxAbs = abs;
                    if (rel > MaxRel) { MaxRel = rel; WorstPath = path; }
                    if (rel > Tolerance) Fail(path, want, got);
                    return;
                }
                case JsonValueKind.Array:
                {
                    if (!(actual is IList list)) { Fail(path, "array", actual); return; }
                    int n = expected.GetArrayLength();
                    if (list.Count != n) { Fail(path, $"array[{n}]", $"array[{list.Count}]"); return; }
                    int k = 0;
                    foreach (var item in expected.EnumerateArray()) { Compare(item, list[k], $"{path}[{k}]"); k++; }
                    return;
                }
                case JsonValueKind.Object:
                {
                    if (!(actual is IDictionary<string, object> map)) { Fail(path, "object", actual); return; }
                    var seen = new HashSet<string>();
                    foreach (var property in expected.EnumerateObject())
                    {
                        seen.Add(property.Name);
                        if (!map.TryGetValue(property.Name, out var value)) { Fail($"{path}.{property.Name}", "present", "missing"); continue; }
                        Compare(property.Value, value, $"{path}.{property.Name}");
                    }
                    foreach (string key in map.Keys) if (!seen.Contains(key)) Fail($"{path}.{key}", "absent", "extra key");
                    return;
                }
            }
        }

        void Fail(string path, object want, object got)
        {
            if (failures.Count < 25) failures.Add($"{path}: JS {Show(want)} C# {Show(got)}");
            else if (failures.Count == 25) failures.Add("...");
        }

        static string Show(object v) => v is double d ? d.ToString("R", CultureInfo.InvariantCulture) : v?.ToString() ?? "null";

        public void AssertClean(string what)
        {
            TestContext.WriteLine($"{what}: {Numbers} numbers / {Values} values; worst abs {MaxAbs:E3}, worst rel {MaxRel:E3} at {WorstPath}");
            Console.WriteLine($"[golden] {what}: {Numbers} numbers; worst abs {MaxAbs:E3}, worst rel {MaxRel:E3}");
            if (failures.Count > 0) Assert.Fail($"{what}: {failures.Count} mismatches\n" + string.Join("\n", failures));
        }
    }
}
