using System;
using System.Collections.Generic;

namespace GameSystems.PlayerState
{
    /// <summary>
    /// Hurts the driver of a crashing car, modestly: nothing below a delta-v of <see cref="ThresholdMps"/> (a parking knock, a kerb,
    /// a nudge in traffic), then <see cref="HpPerMps"/> points for every m/s above it, at most <see cref="MaxPerCrash"/> per crash.
    /// A wall at 50 km/h (about 14 m/s of delta-v) costs about 15 points, a head-on at speed the full 40. A crash's delta-v grows
    /// over its first ticks and is reported more than once (the vehicle kit's crumple reports carry the crash id), so each report
    /// pays only what the crash's largest delta-v adds over what it has already paid.
    /// </summary>
    public sealed class CrashInjury
    {
        public double ThresholdMps = 7, HpPerMps = 2.2, MaxPerCrash = 40;

        readonly Dictionary<int, double> paid = new Dictionary<int, double>();
        readonly Queue<int> order = new Queue<int>();
        const int Remembered = 32;

        /// <summary>The injury of a crash with this delta-v (m/s), in health points before armour.</summary>
        public double For(double deltaV)
        {
            if (!(deltaV > ThresholdMps)) return 0;
            return Math.Min(MaxPerCrash, (deltaV - ThresholdMps) * HpPerMps);
        }

        /// <summary>A report of crash <paramref name="crash"/> at <paramref name="deltaV"/>: the points of damage to apply now (0 or more).</summary>
        public double Report(int crash, double deltaV)
        {
            double total = For(deltaV);
            paid.TryGetValue(crash, out double before);
            if (!(total > before)) return 0;
            if (!paid.ContainsKey(crash))
            {
                order.Enqueue(crash);
                if (order.Count > Remembered) paid.Remove(order.Dequeue());
            }
            paid[crash] = total;
            return total - before;
        }

        public void Clear() { paid.Clear(); order.Clear(); }
    }
}
