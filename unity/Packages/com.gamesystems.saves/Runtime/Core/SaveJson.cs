using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameSystems.Saves
{
    /// <summary>
    /// The JSON a save file is: a plain tree of null, bool, double, string, <see cref="List{T}"/> of object and
    /// <see cref="Dictionary{TKey,TValue}"/> of string to object. Strict on reading (RFC 8259, no comments or trailing commas;
    /// <see cref="FormatException"/> on anything else), indented on writing so a person can read a save, no reflection and no
    /// engine dependency (IL2CPP strips nothing it needs). The reader is the one of com.gamesystems.missions' MissionJson.
    /// </summary>
    public static class SaveJson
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

        /// <summary>JSON text indented by two spaces, "\n" line ends. Numbers use the shortest round-trip form; throws on non-finite numbers.</summary>
        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, int depth)
        {
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        /// <summary>Lists of plain values (numbers, strings) stay on one line.</summary>
        static bool Flat(List<object> list)
        {
            foreach (object item in list) if (item is Dictionary<string, object> || item is List<object>) return false;
            return true;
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
                case float f: WriteValue(sb, (double)f, depth); return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case Dictionary<string, object> map:
                {
                    if (map.Count == 0) { sb.Append("{}"); return; }
                    sb.Append('{');
                    bool first = true;
                    foreach (var pair in map)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Indent(sb, depth + 1);
                        WriteString(sb, pair.Key);
                        sb.Append(": ");
                        WriteValue(sb, pair.Value, depth + 1);
                    }
                    Indent(sb, depth);
                    sb.Append('}');
                    return;
                }
                case List<object> list:
                {
                    if (list.Count == 0) { sb.Append("[]"); return; }
                    bool flat = Flat(list);
                    sb.Append('[');
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (k > 0) sb.Append(flat ? ", " : ",");
                        if (!flat) Indent(sb, depth + 1);
                        WriteValue(sb, list[k], depth + 1);
                    }
                    if (!flat) Indent(sb, depth);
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
