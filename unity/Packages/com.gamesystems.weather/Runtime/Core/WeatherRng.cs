namespace GameSystems.Weather
{
    /// <summary>
    /// The weather core's seeded stream (extensions/weather/rng.js), bit for bit: mulberry32 with a nonzero start state.
    /// The core owns several independent streams so a change in one (how often lightning fires) never moves another
    /// (the schedule). Next() is in [0, 1).
    /// </summary>
    public sealed class WeatherRng
    {
        public const uint ZeroSeedState = 0x9e3779b9u;

        /// <summary>The raw 32-bit state; part of a checkpoint.</summary>
        public uint State;

        public WeatherRng(double seed = 1)
        {
            uint s = JsMath.ToUint32(System.Math.Floor(seed));
            State = s != 0 ? s : ZeroSeedState;
        }

        public double Next()
        {
            unchecked
            {
                State += 0x6d2b79f5u;
                uint t = State;
                t = (t ^ (t >> 15)) * (t | 1u);
                t ^= t + (t ^ (t >> 7)) * (t | 61u);
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        }

        public double Range(double a, double b) => a + (b - a) * Next();

        public WeatherRng Clone() => new WeatherRng(1) { State = State };

        /// <summary>A distinct, stable sub-seed for a named stream (FNV-1a over the UTF-16 code units).</summary>
        public static uint SubSeed(double seed, string name)
        {
            unchecked
            {
                uint h = JsMath.ToUint32(System.Math.Floor(seed)) ^ 0x811c9dc5u;
                foreach (char c in name) h = (h ^ c) * 16777619u;
                return h;
            }
        }
    }

    /// <summary>The few JS number semantics the port needs to stay bit-exact.</summary>
    public static class JsMath
    {
        /// <summary>ECMAScript ToUint32 (x &gt;&gt;&gt; 0): the integer part modulo 2^32; NaN and infinities give 0.</summary>
        public static uint ToUint32(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return 0;
            double m = System.Math.Truncate(x) % 4294967296.0;
            if (m < 0) m += 4294967296.0;
            return (uint)m;
        }

        /// <summary>ECMAScript Math.round: halves round towards +infinity (C#'s Math.Round rounds them to even).</summary>
        public static double Round(double x)
        {
            double r = System.Math.Floor(x);
            return x - r >= 0.5 ? r + 1 : r;
        }

        /// <summary>Math.max / Math.min clamp, in the JS order: max(a, min(b, v)).</summary>
        public static double Clamp(double v, double a, double b) => System.Math.Max(a, System.Math.Min(b, v));
    }
}
