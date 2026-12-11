using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// Fills a <see cref="DynamicsTuning"/> (or any of its nested tuning classes) from the JSON the JS writes for a resolved tuning
    /// (extensions/vehicle/dynamics-tuning.js dynamicsTuning(...), camelCase keys), given as a parsed tree: objects as
    /// <c>IDictionary&lt;string, object&gt;</c>, arrays as <c>IList</c>, numbers as double (or any IConvertible). Each key maps to the
    /// public field of the same name with its first letter upper-cased; unknown keys throw, so a JS field the port lacks is caught.
    /// </summary>
    public static class TuningJson
    {
        public static DynamicsTuning Tuning(IDictionary<string, object> json)
        {
            var tuning = new DynamicsTuning();
            Fill(tuning, json);
            return tuning.Validate();
        }

        public static void Fill(object target, IDictionary<string, object> json)
        {
            foreach (KeyValuePair<string, object> pair in json)
            {
                string name = char.ToUpperInvariant(pair.Key[0]) + pair.Key.Substring(1);
                FieldInfo field = target.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (field == null) throw new FormatException($"{target.GetType().Name} has no field for '{pair.Key}'");
                field.SetValue(target, Convert(field.FieldType, pair.Value, field.GetValue(target), pair.Key));
            }
        }

        static double Number(object value, string key) =>
            value is IConvertible c && !(value is string) ? c.ToDouble(System.Globalization.CultureInfo.InvariantCulture)
                : throw new FormatException($"{key} is not a number");

        static double[] Numbers(object value, string key)
        {
            if (!(value is IList list)) throw new FormatException($"{key} is not an array");
            var result = new double[list.Count];
            for (int i = 0; i < list.Count; i++) result[i] = Number(list[i], key);
            return result;
        }

        static object Convert(Type type, object value, object current, string key)
        {
            if (type == typeof(double)) return Number(value, key);
            if (type == typeof(Vec3))
            {
                double[] v = Numbers(value, key);
                if (v.Length != 3) throw new FormatException($"{key} is not a 3-vector");
                return new Vec3(v[0], v[1], v[2]);
            }
            if (type == typeof(double[])) return Numbers(value, key);
            if (type == typeof(double[][]))
            {
                if (!(value is IList list)) throw new FormatException($"{key} is not an array");
                var rows = new double[list.Count][];
                for (int i = 0; i < list.Count; i++) rows[i] = Numbers(list[i], key);
                return rows;
            }
            if (type.IsClass && current != null && value is IDictionary<string, object> nested)
            {
                Fill(current, nested);
                return current;
            }
            throw new FormatException($"No conversion of {key} to {type.Name}");
        }
    }
}
