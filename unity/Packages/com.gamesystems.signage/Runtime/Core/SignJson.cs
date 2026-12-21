using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameSystems.Signage
{
    /// <summary>
    /// A small JSON reader for the sign data (System.Text.Json is not in netstandard2.1): objects parse to
    /// Dictionary&lt;string, object&gt; (ordinal), arrays to List&lt;object&gt;, numbers to double. With the typed getters the
    /// font and sign files read without reflection.
    /// </summary>
    public static class SignJson
    {
        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            int i = 0;
            object v = Value(text, ref i);
            Ws(text, ref i);
            if (i != text.Length) throw Err(i, "trailing characters");
            return v;
        }

        public static Dictionary<string, object> Obj(object v, string what) =>
            v as Dictionary<string, object> ?? throw new FormatException($"sign json: {what} is not an object");

        public static List<object> Arr(Dictionary<string, object> o, string key) =>
            o.TryGetValue(key, out var v) && v is List<object> a ? a : throw new FormatException($"sign json: '{key}' is not an array");

        public static double Num(Dictionary<string, object> o, string key) =>
            o.TryGetValue(key, out var v) && v is double d ? d : throw new FormatException($"sign json: '{key}' is not a number");

        public static double Num(Dictionary<string, object> o, string key, double fallback) =>
            o.TryGetValue(key, out var v) && v is double d ? d : fallback;

        public static string Str(Dictionary<string, object> o, string key) =>
            o.TryGetValue(key, out var v) && v is string s ? s : throw new FormatException($"sign json: '{key}' is not a string");

        public static string Str(Dictionary<string, object> o, string key, string fallback) =>
            o.TryGetValue(key, out var v) && v is string s ? s : fallback;

        public static double[] Nums(object v, int count, string what)
        {
            if (!(v is List<object> a) || a.Count != count) throw new FormatException($"sign json: {what} is not {count} numbers");
            var r = new double[count];
            for (int i = 0; i < count; i++) r[i] = a[i] is double d ? d : throw new FormatException($"sign json: {what}[{i}] is not a number");
            return r;
        }

        static FormatException Err(int i, string what) => new FormatException($"sign json: {what} at {i}");

        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++; }

        static char At(string s, int i) => i < s.Length ? s[i] : throw Err(i, "unexpected end");

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            char c = At(s, i);
            if (c == '{')
            {
                var o = new Dictionary<string, object>(StringComparer.Ordinal);
                i++; Ws(s, ref i);
                if (At(s, i) == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i);
                    if (At(s, i) != '"') throw Err(i, "expected key");
                    string k = Str(s, ref i);
                    Ws(s, ref i);
                    if (At(s, i++) != ':') throw Err(i, "expected ':'");
                    o[k] = Value(s, ref i);
                    Ws(s, ref i);
                    char n = At(s, i++);
                    if (n == ',') continue;
                    if (n == '}') return o;
                    throw Err(i, "expected ',' or '}'");
                }
            }
            if (c == '[')
            {
                var a = new List<object>();
                i++; Ws(s, ref i);
                if (At(s, i) == ']') { i++; return a; }
                while (true)
                {
                    a.Add(Value(s, ref i));
                    Ws(s, ref i);
                    char n = At(s, i++);
                    if (n == ',') continue;
                    if (n == ']') return a;
                    throw Err(i, "expected ',' or ']'");
                }
            }
            if (c == '"') return Str(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw Err(i, "unexpected character");
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++;
            while (true)
            {
                char c = At(s, i++);
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = At(s, i++);
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw Err(i, "short \\u escape");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
        }
    }
}
