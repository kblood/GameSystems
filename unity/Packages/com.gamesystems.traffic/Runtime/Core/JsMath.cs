using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameSystems.Traffic
{
    /// <summary>
    /// The JavaScript semantics the port depends on, so results match the JS source of truth: V8's Math.hypot (scaled Kahan sum),
    /// Math.max / Math.min (NaN propagation, +0 over -0), Math.round (ties towards +infinity), Math.sign, the exponent operator
    /// (x ** 2 is x * x as fdlibm's pow returns it), number-to-string for ids, string ordering by UTF-16 code units and a stable sort
    /// (Array.prototype.sort is stable; List.Sort is not). sin, cos, atan2 and exp are System.Math (V8 uses fdlibm; both are within an ulp).
    /// </summary>
    public static class JsMath
    {
        /// <summary>Math.hypot(a, b) as V8 computes it.</summary>
        public static double Hypot(double a, double b)
        {
            if (double.IsInfinity(a) || double.IsInfinity(b)) return double.PositiveInfinity;
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            double x = Math.Abs(a), y = Math.Abs(b);
            double max = 0;
            if (x > max) max = x;
            if (y > max) max = y;
            if (max == 0) return 0;
            double sum = 0, compensation = 0;
            Kahan(x / max, ref sum, ref compensation);
            Kahan(y / max, ref sum, ref compensation);
            return Math.Sqrt(sum) * max;
        }

        private static void Kahan(double n, ref double sum, ref double compensation)
        {
            double summand = n * n - compensation;
            double preliminary = sum + summand;
            compensation = (preliminary - sum) - summand;
            sum = preliminary;
        }

        /// <summary>Math.max of two numbers: NaN if either is NaN, +0 over -0.</summary>
        public static double Max(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (a > b) return a;
            if (b > a) return b;
            return a == 0 && double.IsNegative(a) ? b : a;
        }

        /// <summary>Math.min of two numbers: NaN if either is NaN, -0 under +0.</summary>
        public static double Min(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (a < b) return a;
            if (b < a) return b;
            return b == 0 && double.IsNegative(b) ? b : a;
        }

        public static double Min(double a, double b, double c) => Min(Min(a, b), c);

        /// <summary>Math.round: the nearest integer, ties towards +infinity.</summary>
        public static double Round(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            double r = Math.Ceiling(x);
            if (r - 0.5 > x) r -= 1;
            return r;
        }

        /// <summary>Math.sign: -1, +1, or the argument itself for +-0 and NaN.</summary>
        public static double Sign(double x) => x > 0 ? 1 : x < 0 ? -1 : x;

        /// <summary>JS truthiness of a number (0, -0 and NaN are false).</summary>
        public static bool Truthy(double x) => x != 0 && !double.IsNaN(x);

        /// <summary>x ** y. fdlibm (and so V8) returns x * x for y == 2; every other exponent goes to the C runtime's pow.</summary>
        public static double Pow(double x, double y) => y == 2 ? x * x : Math.Pow(x, y);

        /// <summary>A number as JS prints it inside a template string (integers without a decimal point).</summary>
        public static string Str(double x)
        {
            if (x == Math.Floor(x) && Math.Abs(x) < 1e15) return ((long)x).ToString(CultureInfo.InvariantCulture);
            return x.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>JS string comparison (UTF-16 code units).</summary>
        public static int Compare(string a, string b) => string.CompareOrdinal(a, b);

        /// <summary>Array.prototype.sort with a comparator: stable (a merge sort, so equal keys keep their order).</summary>
        public static void StableSort<T>(List<T> list, Comparison<T> compare)
        {
            if (list.Count < 2) return;
            var buffer = new T[list.Count];
            var items = list.ToArray();
            MergeSort(items, buffer, 0, items.Length, compare);
            for (int i = 0; i < items.Length; i++) list[i] = items[i];
        }

        private static void MergeSort<T>(T[] items, T[] buffer, int lo, int hi, Comparison<T> compare)
        {
            if (hi - lo < 2) return;
            if (hi - lo <= 12)
            {
                for (int i = lo + 1; i < hi; i++)
                {
                    T item = items[i];
                    int j = i - 1;
                    while (j >= lo && compare(items[j], item) > 0) { items[j + 1] = items[j]; j--; }
                    items[j + 1] = item;
                }
                return;
            }
            int mid = (lo + hi) / 2;
            MergeSort(items, buffer, lo, mid, compare);
            MergeSort(items, buffer, mid, hi, compare);
            if (compare(items[mid - 1], items[mid]) <= 0) return;
            Array.Copy(items, lo, buffer, lo, hi - lo);
            int a = lo, b = mid, k = lo;
            while (a < mid && b < hi) items[k++] = compare(buffer[b], buffer[a]) < 0 ? buffer[b++] : buffer[a++];
            while (a < mid) items[k++] = buffer[a++];
            while (b < hi) items[k++] = buffer[b++];
        }

        /// <summary>A comparator's number result (a - b in JS) as a sort sign; NaN counts as equal, as in V8.</summary>
        public static int SortSign(double difference) => difference > 0 ? 1 : difference < 0 ? -1 : 0;
    }

    /// <summary>
    /// A JS Map: insertion-ordered keys, deleting and re-adding a key moves it to the end, and iteration that removes the entry it
    /// is on (or ones not yet visited) still visits every remaining entry once. Iterate with <see cref="Snapshot"/> when the loop body
    /// may change the map.
    /// </summary>
    public sealed class OrderedMap<TKey, TValue>
    {
        private readonly Dictionary<TKey, LinkedListNode<KeyValuePair<TKey, TValue>>> index = new Dictionary<TKey, LinkedListNode<KeyValuePair<TKey, TValue>>>();
        private readonly LinkedList<KeyValuePair<TKey, TValue>> order = new LinkedList<KeyValuePair<TKey, TValue>>();

        public int Count => index.Count;
        public bool ContainsKey(TKey key) => index.ContainsKey(key);

        public bool TryGetValue(TKey key, out TValue value)
        {
            if (index.TryGetValue(key, out var node)) { value = node.Value.Value; return true; }
            value = default;
            return false;
        }

        public TValue Get(TKey key) => index.TryGetValue(key, out var node) ? node.Value.Value : default;

        public void Set(TKey key, TValue value)
        {
            if (index.TryGetValue(key, out var node)) { node.Value = new KeyValuePair<TKey, TValue>(key, value); return; }
            index[key] = order.AddLast(new KeyValuePair<TKey, TValue>(key, value));
        }

        public bool Delete(TKey key)
        {
            if (!index.TryGetValue(key, out var node)) return false;
            order.Remove(node);
            index.Remove(key);
            return true;
        }

        public void Clear() { index.Clear(); order.Clear(); }

        public TKey FirstKey => order.First.Value.Key;

        public IEnumerable<TKey> Keys { get { foreach (var pair in order) yield return pair.Key; } }
        public IEnumerable<TValue> Values { get { foreach (var pair in order) yield return pair.Value; } }
        public IEnumerable<KeyValuePair<TKey, TValue>> Pairs => order;

        /// <summary>The values in order, copied (safe to change the map while walking it).</summary>
        public List<TValue> Snapshot()
        {
            var list = new List<TValue>(order.Count);
            foreach (var pair in order) list.Add(pair.Value);
            return list;
        }
    }
}
