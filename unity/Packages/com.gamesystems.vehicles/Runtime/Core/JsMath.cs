using System;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// The few JavaScript Math semantics the ports depend on, so C# results match the JS source of truth:
    /// V8's Math.hypot (scaled Kahan sum, not a plain square root of the sum of squares), Math.sign keeping -0 and NaN,
    /// Math.max/min propagating NaN and ordering -0 below +0, and Math.round (ties towards +infinity).
    /// sin, cos, atan2, exp and sqrt are left to System.Math: V8 uses fdlibm, .NET the C runtime; both are within an ulp.
    /// </summary>
    public static class JsMath
    {
        /// <summary>Math.hypot(a, b) as V8 computes it.</summary>
        public static double Hypot(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b))
            {
                return double.IsInfinity(a) || double.IsInfinity(b) ? double.PositiveInfinity : double.NaN;
            }
            double x = Math.Abs(a), y = Math.Abs(b);
            double max = 0;
            if (x > max) max = x;
            if (y > max) max = y;
            if (double.IsPositiveInfinity(max)) return double.PositiveInfinity;
            if (max == 0) return 0;
            double sum = 0, compensation = 0;
            Kahan(x / max, ref sum, ref compensation);
            Kahan(y / max, ref sum, ref compensation);
            return Math.Sqrt(sum) * max;
        }

        /// <summary>Math.hypot(a, b, c) as V8 computes it.</summary>
        public static double Hypot(double a, double b, double c)
        {
            if (double.IsNaN(a) || double.IsNaN(b) || double.IsNaN(c))
            {
                return double.IsInfinity(a) || double.IsInfinity(b) || double.IsInfinity(c) ? double.PositiveInfinity : double.NaN;
            }
            double x = Math.Abs(a), y = Math.Abs(b), z = Math.Abs(c);
            double max = 0;
            if (x > max) max = x;
            if (y > max) max = y;
            if (z > max) max = z;
            if (double.IsPositiveInfinity(max)) return double.PositiveInfinity;
            if (max == 0) return 0;
            double sum = 0, compensation = 0;
            Kahan(x / max, ref sum, ref compensation);
            Kahan(y / max, ref sum, ref compensation);
            Kahan(z / max, ref sum, ref compensation);
            return Math.Sqrt(sum) * max;
        }

        private static void Kahan(double n, ref double sum, ref double compensation)
        {
            double summand = n * n - compensation;
            double preliminary = sum + summand;
            compensation = (preliminary - sum) - summand;
            sum = preliminary;
        }

        /// <summary>Math.sign: -1, +1, or the argument itself for +-0 and NaN.</summary>
        public static double Sign(double x) => x > 0 ? 1 : x < 0 ? -1 : x;

        /// <summary>Math.max of two numbers: NaN if either is NaN, +0 over -0.</summary>
        public static double Max(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (a > b) return a;
            if (b > a) return b;
            return IsNegativeZero(a) ? b : a;
        }

        /// <summary>Math.min of two numbers: NaN if either is NaN, -0 under +0.</summary>
        public static double Min(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (a < b) return a;
            if (b < a) return b;
            return IsNegativeZero(b) ? b : a;
        }

        /// <summary>host/system.js clamp: Math.max(a, Math.min(b, v)).</summary>
        public static double Clamp(double v, double a, double b) => Max(a, Min(b, v));

        /// <summary>Math.round: the nearest integer, ties towards +infinity.</summary>
        public static double Round(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            double r = Math.Ceiling(x);
            if (r - 0.5 > x) r -= 1;
            return r;
        }

        public static bool IsNegativeZero(double x) => x == 0 && double.IsNegative(x);

        /// <summary>JS truthiness of a number (0, -0 and NaN are false).</summary>
        public static bool Truthy(double x) => x != 0 && !double.IsNaN(x);
    }
}
