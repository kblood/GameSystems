using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>
    /// The JavaScript semantics the port depends on, so results match the JS source of truth: V8's Math.hypot (scaled Kahan sum),
    /// Math.max / Math.min (NaN propagation, +0 over -0), ToUint32 / ToInt32, Math.imul and a stable sort (Array.prototype.sort is
    /// stable; List.Sort is not). atan2 is System.Math (V8 uses fdlibm; both are within an ulp and only yaw reads it).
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

        public static double Max(double a, double b, double c) => Max(Max(a, b), c);

        /// <summary>Math.min of two numbers: NaN if either is NaN, -0 under +0.</summary>
        public static double Min(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (a < b) return a;
            if (b < a) return b;
            return b == 0 && double.IsNegative(b) ? b : a;
        }

        public static double Min(double a, double b, double c) => Min(Min(a, b), c);

        /// <summary>motion.js clamp: Math.min(max, Math.max(min, value)).</summary>
        public static double Clamp(double value, double min, double max) => Min(max, Max(min, value));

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

        /// <summary>ToUint32 (x >>> 0) of a number.</summary>
        public static uint ToUint32(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return 0;
            double t = Math.Truncate(x);
            double m = t % 4294967296.0;
            if (m < 0) m += 4294967296.0;
            return (uint)m;
        }

        /// <summary>ToInt32 (x | 0) of a number.</summary>
        public static int ToInt32(double x) => unchecked((int)ToUint32(x));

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
    /// The mulberry32 generators of the JS: <c>createRng</c> (GameSystems extensions/ai/math.js, a zero seed becomes 1) and
    /// <c>lookRandom</c> (OpenCity src/game/people/appearance.js, the seed as given). Same seed, same sequence, bit for bit.
    /// </summary>
    public sealed class CrowdRng
    {
        private uint state;

        private CrowdRng(uint state) { this.state = state; }

        /// <summary>createRng(seed): <c>(seed >>> 0) || 1</c>.</summary>
        public static CrowdRng Create(double seed)
        {
            uint s = JsMath.ToUint32(seed);
            return new CrowdRng(s == 0 ? 1u : s);
        }

        /// <summary>lookRandom(seed): <c>seed >>> 0</c>.</summary>
        public static CrowdRng Look(uint seed) => new CrowdRng(seed);

        public uint State { get => state; set => state = value; }

        /// <summary>The next number in [0, 1).</summary>
        public double Next()
        {
            unchecked
            {
                state += 0x6D2B79F5u;
                uint t = state;
                t = (t ^ (t >> 15)) * (t | 1u);
                t ^= t + (t ^ (t >> 7)) * (t | 61u);
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        }
    }
}
