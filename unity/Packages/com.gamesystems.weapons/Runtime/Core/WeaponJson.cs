using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameSystems.Weapons
{
    /// <summary>
    /// The JSON values the weapons kit reads (the GameSystems weapon manifest; copied from GameSystems.Missions MissionJson), as a plain
    /// tree: null, bool, double, string, <see cref="List{T}"/> of object and <see cref="Dictionary{TKey,TValue}"/> of string
    /// to object. Strict (RFC 8259, no comments or trailing commas), no reflection and no engine dependency, so Runtime/Core
    /// stays engine-free. Numbers parse to the nearest double, exactly as JSON.parse does.
    /// </summary>
    public static class WeaponJson
    {
        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var reader = new Reader(text);
            reader.Space();
            object value = reader.Value(0);
            reader.Space();
            if (!reader.End) throw reader.Error("trailing characters");
            return value;
        }

        /// <summary>Compact JSON text. Numbers use the shortest round-trip form; throws on non-finite numbers.</summary>
        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        /// <summary>A deep copy of a JSON tree (what JSON.parse(JSON.stringify(v)) gives in JS).</summary>
        public static object Clone(object value)
        {
            switch (value)
            {
                case null: return null;
                case Dictionary<string, object> map:
                {
                    var copy = new Dictionary<string, object>(map.Count);
                    foreach (var pair in map) copy[pair.Key] = Clone(pair.Value);
                    return copy;
                }
                case List<object> list:
                {
                    var copy = new List<object>(list.Count);
                    foreach (object item in list) copy.Add(Clone(item));
                    return copy;
                }
                default: return value;
            }
        }

        /// <summary>
        /// The GameSystems jsonState contract (extensions/host/state.js): a JSON tree of at most 200,000 nodes and depth 32,
        /// finite numbers only, at most <paramref name="maxBytes"/> UTF-8 bytes as text. Returns a deep copy.
        /// </summary>
        public static object State(object value, int maxBytes = 2 * 1024 * 1024)
        {
            int nodes = 0;
            Visit(value, 0, ref nodes);
            string text = Write(value);
            if (Encoding.UTF8.GetByteCount(text) > maxBytes) throw new ArgumentOutOfRangeException(nameof(value), "State exceeds byte budget");
            return Clone(value);
        }

        static void Visit(object value, int depth, ref int nodes)
        {
            if (++nodes > 200000 || depth > 32) throw new ArgumentOutOfRangeException(nameof(value), "State structure exceeds budget");
            switch (value)
            {
                case null: case bool _: case string _: return;
                case double d: if (double.IsNaN(d) || double.IsInfinity(d)) throw new ArgumentException("State numbers must be finite"); return;
                case int _: case long _: return;
                case Dictionary<string, object> map: foreach (object item in map.Values) Visit(item, depth + 1, ref nodes); return;
                case List<object> list: foreach (object item in list) Visit(item, depth + 1, ref nodes); return;
                default: throw new ArgumentException("State must contain JSON values");
            }
        }

        static void WriteValue(StringBuilder sb, object value, int depth)
        {
            if (depth > 64) throw new ArgumentOutOfRangeException(nameof(value), "JSON too deep");
            switch (value)
            {
                case null: sb.Append("null"); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case string s: WriteString(sb, s); return;
                case double d:
                    if (double.IsNaN(d) || double.IsInfinity(d)) throw new ArgumentException("JSON numbers must be finite");
                    sb.Append(d == Math.Floor(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture));
                    return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case Dictionary<string, object> map:
                {
                    sb.Append('{');
                    bool first = true;
                    foreach (var pair in map)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, pair.Key);
                        sb.Append(':');
                        WriteValue(sb, pair.Value, depth + 1);
                    }
                    sb.Append('}');
                    return;
                }
                case List<object> list:
                {
                    sb.Append('[');
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (k > 0) sb.Append(',');
                        WriteValue(sb, list[k], depth + 1);
                    }
                    sb.Append(']');
                    return;
                }
                default: throw new ArgumentException($"Not a JSON value: {value.GetType().Name}");
            }
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        sealed class Reader
        {
            readonly string text;
            int at;
            public Reader(string text) { this.text = text; }
            public bool End => at >= text.Length;
            public FormatException Error(string what) => new FormatException($"JSON: {what} at {at}");

            public void Space()
            {
                while (at < text.Length && (text[at] == ' ' || text[at] == '\t' || text[at] == '\n' || text[at] == '\r')) at++;
            }

            public object Value(int depth)
            {
                if (depth > 64) throw Error("nesting too deep");
                if (End) throw Error("unexpected end");
                char c = text[at];
                switch (c)
                {
                    case '{': return Object(depth);
                    case '[': return Array(depth);
                    case '"': return String();
                    case 't': Word("true"); return true;
                    case 'f': Word("false"); return false;
                    case 'n': Word("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return Number();
                        throw Error($"unexpected '{c}'");
                }
            }

            void Word(string word)
            {
                if (string.CompareOrdinal(text, at, word, 0, word.Length) != 0) throw Error($"expected {word}");
                at += word.Length;
            }

            Dictionary<string, object> Object(int depth)
            {
                var map = new Dictionary<string, object>();
                at++;
                Space();
                if (!End && text[at] == '}') { at++; return map; }
                while (true)
                {
                    Space();
                    if (End || text[at] != '"') throw Error("expected a key");
                    string key = String();
                    Space();
                    if (End || text[at] != ':') throw Error("expected ':'");
                    at++;
                    Space();
                    map[key] = Value(depth + 1);
                    Space();
                    if (End) throw Error("unexpected end");
                    if (text[at] == ',') { at++; continue; }
                    if (text[at] == '}') { at++; return map; }
                    throw Error("expected ',' or '}'");
                }
            }

            List<object> Array(int depth)
            {
                var list = new List<object>();
                at++;
                Space();
                if (!End && text[at] == ']') { at++; return list; }
                while (true)
                {
                    Space();
                    list.Add(Value(depth + 1));
                    Space();
                    if (End) throw Error("unexpected end");
                    if (text[at] == ',') { at++; continue; }
                    if (text[at] == ']') { at++; return list; }
                    throw Error("expected ',' or ']'");
                }
            }

            string String()
            {
                at++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw Error("unterminated string");
                    char c = text[at++];
                    if (c == '"') return sb.ToString();
                    if (c < 0x20) throw Error("control character in string");
                    if (c != '\\') { sb.Append(c); continue; }
                    if (End) throw Error("unterminated escape");
                    char e = text[at++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (at + 4 > text.Length) throw Error("short \\u escape");
                            sb.Append((char)int.Parse(text.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            at += 4;
                            break;
                        default: throw Error($"bad escape \\{e}");
                    }
                }
            }

            static bool IsDigit(char c) => c >= '0' && c <= '9';

            double Number()
            {
                int start = at;
                if (text[at] == '-') at++;
                if (End) throw Error("bad number");
                if (text[at] == '0') at++;
                else if (text[at] >= '1' && text[at] <= '9') while (!End && IsDigit(text[at])) at++;
                else throw Error("bad number");
                if (!End && text[at] == '.')
                {
                    at++;
                    if (End || !IsDigit(text[at])) throw Error("bad fraction");
                    while (!End && IsDigit(text[at])) at++;
                }
                if (!End && (text[at] == 'e' || text[at] == 'E'))
                {
                    at++;
                    if (!End && (text[at] == '+' || text[at] == '-')) at++;
                    if (End || !IsDigit(text[at])) throw Error("bad exponent");
                    while (!End && IsDigit(text[at])) at++;
                }
                return double.Parse(text.Substring(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}
