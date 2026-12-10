using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace GameSystems.Cover
{
    /// <summary>
    /// A small JSON reader (System.Text.Json is not in netstandard2.1) and a strict binder from parsed JSON onto the public
    /// fields of the config classes. Objects parse to SortedDictionary&lt;string, object&gt; (ordinal), arrays to List&lt;object&gt;,
    /// numbers to double. Unknown keys are errors, so a typo in a data file never silently falls back to a default.
    /// </summary>
    public static class CoverJson
    {
        public static object Parse(string text)
        {
            int i = 0;
            object v = Value(text, ref i);
            Ws(text, ref i);
            if (i != text.Length) throw Err(text, i, "trailing characters");
            return v;
        }

        static FormatException Err(string s, int i, string what) => new FormatException($"cover json: {what} at {i}");

        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++; }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw Err(s, i, "unexpected end");
            char c = s[i];
            if (c == '{')
            {
                var o = new SortedDictionary<string, object>(StringComparer.Ordinal);
                i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i);
                    if (s[i] != '"') throw Err(s, i, "expected key");
                    string k = Str(s, ref i);
                    Ws(s, ref i);
                    if (s[i++] != ':') throw Err(s, i, "expected ':'");
                    if (o.ContainsKey(k)) throw Err(s, i, $"duplicate key '{k}'");
                    o[k] = Value(s, ref i);
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return o; }
                    throw Err(s, i, "expected ',' or '}'");
                }
            }
            if (c == '[')
            {
                var a = new List<object>();
                i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return a; }
                    throw Err(s, i, "expected ',' or ']'");
                }
            }
            if (c == '"') return Str(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw Err(s, i, "unexpected character");
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++;
            while (true)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
        }

        /// <summary>
        /// Copies a parsed JSON object onto <paramref name="target"/>'s public fields (JSON keys are the field names; a
        /// <c>[JsonKey]</c> attribute renames). Nested classes bind recursively into the existing instance, so a partial
        /// object only overrides what it names. Supported field types: double, int, bool, string, double[], string[],
        /// nested classes and Dictionary&lt;string, T&gt; of those.
        /// </summary>
        public static void Bind(object target, object json, string path = "")
        {
            if (!(json is IDictionary<string, object> o)) throw new FormatException($"cover json: {path} is not an object");
            var fields = FieldsOf(target.GetType());
            foreach (var kv in o)
            {
                string p = path.Length == 0 ? kv.Key : path + "." + kv.Key;
                if (!fields.TryGetValue(kv.Key, out FieldInfo f)) throw new FormatException($"cover json: unknown key {p}");
                f.SetValue(target, Convert(f.GetValue(target), f.FieldType, kv.Value, p));
            }
        }

        static object Convert(object existing, Type type, object v, string path)
        {
            if (type == typeof(double)) return v == null ? double.NaN : v is double d ? d : throw new FormatException($"cover json: {path} is not a number");
            if (type == typeof(int))
            {
                if (!(v is double d) || d != Math.Floor(d)) throw new FormatException($"cover json: {path} is not an integer");
                return (int)d;
            }
            if (type == typeof(bool)) return v is bool b ? b : throw new FormatException($"cover json: {path} is not a boolean");
            if (type == typeof(string))
            {
                if (v == null) return null;
                return v is string s ? s : throw new FormatException($"cover json: {path} is not a string");
            }
            if (type.IsArray)
            {
                if (v == null) return null;
                if (!(v is List<object> list)) throw new FormatException($"cover json: {path} is not an array");
                Type et = type.GetElementType();
                Array arr = Array.CreateInstance(et, list.Count);
                for (int i = 0; i < list.Count; i++) arr.SetValue(Convert(null, et, list[i], $"{path}[{i}]"), i);
                return arr;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                if (!(v is IDictionary<string, object> o)) throw new FormatException($"cover json: {path} is not an object");
                var dict = (IDictionary)(existing ?? Activator.CreateInstance(type));
                Type vt = type.GetGenericArguments()[1];
                foreach (var kv in o)
                    dict[kv.Key] = Convert(dict.Contains(kv.Key) ? dict[kv.Key] : null, vt, kv.Value, path + "." + kv.Key);
                return dict;
            }
            if (type.IsClass)
            {
                if (v == null) return null;
                object inst = existing ?? Activator.CreateInstance(type);
                Bind(inst, v, path);
                return inst;
            }
            throw new FormatException($"cover json: {path} has unsupported type {type.Name}");
        }

        static readonly Dictionary<Type, Dictionary<string, FieldInfo>> fieldCache = new Dictionary<Type, Dictionary<string, FieldInfo>>();

        internal static Dictionary<string, FieldInfo> FieldsOf(Type t)
        {
            lock (fieldCache)
            {
                if (fieldCache.TryGetValue(t, out var m)) return m;
                m = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.GetCustomAttribute<NonBoundAttribute>() != null) continue;
                    var key = f.GetCustomAttribute<JsonKeyAttribute>();
                    m[key?.Name ?? f.Name] = f;
                }
                fieldCache[t] = m;
                return m;
            }
        }

        /// <summary>
        /// Flattens an object (config instance or parsed JSON) to sorted "dotted.path=value" lines, so data files and C#
        /// defaults can be compared exactly in tests.
        /// </summary>
        public static SortedDictionary<string, string> Flatten(object v)
        {
            var o = new SortedDictionary<string, string>(StringComparer.Ordinal);
            Flatten(v, "", o);
            return o;
        }

        static void Flatten(object v, string path, SortedDictionary<string, string> o)
        {
            switch (v)
            {
                case null: o[path] = "null"; return;
                case double d: o[path] = double.IsNaN(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture); return;
                case int n: o[path] = ((double)n).ToString("R", CultureInfo.InvariantCulture); return;
                case bool b: o[path] = b ? "true" : "false"; return;
                case string s: o[path] = "\"" + s + "\""; return;
                case IDictionary<string, object> map:
                    foreach (var kv in map) Flatten(kv.Value, Join(path, kv.Key), o);
                    return;
                case IDictionary dict:
                    foreach (DictionaryEntry kv in dict) Flatten(kv.Value, Join(path, (string)kv.Key), o);
                    return;
                case IList list:
                    o[path + "#"] = list.Count.ToString(CultureInfo.InvariantCulture);
                    for (int i = 0; i < list.Count; i++) Flatten(list[i], $"{path}[{i}]", o);
                    return;
            }
            foreach (var kv in FieldsOf(v.GetType())) Flatten(kv.Value.GetValue(v), Join(path, kv.Key), o);
        }

        static string Join(string a, string b) => a.Length == 0 ? b : a + "." + b;

        /// <summary>
        /// Writes a config instance (or parsed JSON) as indented JSON in field declaration order; objects whose values are
        /// all scalars stay on one line. Used to produce Runtime/Data/cover.data.json from the C# defaults.
        /// </summary>
        public static string Write(object v)
        {
            var sb = new StringBuilder();
            Write(v, sb, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        static bool IsScalar(object v) => v == null || v is double || v is int || v is bool || v is string;

        static IEnumerable<KeyValuePair<string, object>> Members(object v)
        {
            switch (v)
            {
                case IDictionary<string, object> map: foreach (var kv in map) yield return kv; yield break;
                case IDictionary dict: foreach (DictionaryEntry kv in dict) yield return new KeyValuePair<string, object>((string)kv.Key, kv.Value); yield break;
            }
            foreach (var kv in FieldsOf(v.GetType())) yield return new KeyValuePair<string, object>(kv.Key, kv.Value.GetValue(v));
        }

        static void Write(object v, StringBuilder sb, int indent)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case double d: sb.Append(double.IsNaN(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture)); return;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case string s: sb.Append('"').Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"'); return;
                case IList list:
                    sb.Append('[');
                    for (int i = 0; i < list.Count; i++) { if (i > 0) sb.Append(", "); Write(list[i], sb, indent); }
                    sb.Append(']');
                    return;
            }
            var members = new List<KeyValuePair<string, object>>(Members(v));
            bool flat = true;
            foreach (var kv in members) if (!IsScalar(kv.Value) && !(kv.Value is IList l && AllScalar(l))) flat = false;
            if (flat)
            {
                sb.Append("{ ");
                for (int i = 0; i < members.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append('"').Append(members[i].Key).Append("\": ");
                    Write(members[i].Value, sb, indent);
                }
                sb.Append(members.Count > 0 ? " }" : "}");
                return;
            }
            sb.Append("{\n");
            for (int i = 0; i < members.Count; i++)
            {
                sb.Append(' ', indent + 2).Append('"').Append(members[i].Key).Append("\": ");
                Write(members[i].Value, sb, indent + 2);
                if (i < members.Count - 1) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append(' ', indent).Append('}');
        }

        static bool AllScalar(IList l)
        {
            foreach (var x in l) if (!IsScalar(x)) return false;
            return true;
        }
    }

    /// <summary>Names the JSON key of a config field when it is not a valid C# identifier (for example "low-hide").</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class JsonKeyAttribute : Attribute
    {
        public string Name { get; }
        public JsonKeyAttribute(string name) { Name = name; }
    }
}
