using System;
using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>One interval of a fixed-time plan: the green group (null: all red) and its length in seconds.</summary>
    public readonly struct FixedInterval
    {
        public readonly string Green;
        public readonly double Seconds;
        public FixedInterval(string green, double seconds) { Green = green; Seconds = seconds; }
    }

    /// <summary>What a signal shows now: the green group (null: none), whether pedestrians walk, and the seconds left in the interval.</summary>
    public struct FixedPhase
    {
        public string Green;
        public bool Pedestrian;
        public double Remaining;
    }

    /// <summary>
    /// A fixed-time signal plan (signals.js). Only the four plans of the JS exist, and they are told apart by identity, as in the JS
    /// (planCycle / planAxis look plans up by object): the legacy 96 m grid plan, the even real plan and the two arterial plans.
    /// </summary>
    public sealed class FixedPlan
    {
        public readonly IReadOnlyList<FixedInterval> Intervals;
        /// <summary>The axis whose arterial the plan favours (a green wave runs along it), or null.</summary>
        public readonly string Axis;
        public readonly double Cycle;

        private FixedPlan(FixedInterval[] intervals, string axis)
        {
            Intervals = intervals;
            Axis = axis;
            double sum = 0;
            foreach (var interval in intervals) sum += interval.Seconds;
            Cycle = sum;
        }

        private static FixedPlan Make(double x, double z, string axis) => new FixedPlan(new[]
        {
            new FixedInterval("x", x), new FixedInterval(null, 1.3), new FixedInterval("x:1", 3.1), new FixedInterval(null, 1), new FixedInterval("x:-1", 3.1), new FixedInterval(null, 1),
            new FixedInterval("z", z), new FixedInterval(null, 1.3), new FixedInterval("z:1", 3.1), new FixedInterval(null, 1), new FixedInterval("z:-1", 3.1), new FixedInterval(null, 2.4),
        }, axis);

        /// <summary>The legacy grid's plan (PHASES).</summary>
        public static readonly FixedPlan Legacy = new FixedPlan(new[]
        {
            new FixedInterval("x", 9), new FixedInterval(null, 1.6), new FixedInterval("x:1", 3.8), new FixedInterval(null, 1.2), new FixedInterval("x:-1", 3.8), new FixedInterval(null, 1.2),
            new FixedInterval("z", 9), new FixedInterval(null, 1.6), new FixedInterval("z:1", 3.8), new FixedInterval(null, 1.2), new FixedInterval("z:-1", 3.8), new FixedInterval(null, 4.5),
        }, null);
        /// <summary>R7-7a: the even real-scale plan (REAL_PHASES).</summary>
        public static readonly FixedPlan Real = Make(12, 12, null);
        public static readonly FixedPlan MajorX = Make(21, 8, "x");
        public static readonly FixedPlan MajorZ = Make(8, 21, "z");
    }

    /// <summary>Port of OpenCity src/systems/traffic/signals.js: fixed-time plans, green-wave offsets and unsignalled gap acceptance.</summary>
    public static class FixedSignals
    {
        private const double GreenWave = 16;

        /// <summary>The plan of a real junction whose through street runs along <paramref name="major"/> ("x" or "z"); the even plan otherwise.</summary>
        public static FixedPlan RealPlan(string major) => major == "x" ? FixedPlan.MajorX : major == "z" ? FixedPlan.MajorZ : FixedPlan.Real;

        public static FixedPhase SignalPhase(double now, double offset = 0, FixedPlan plan = null)
        {
            plan ??= FixedPlan.Legacy;
            double cycle = plan.Cycle;
            double time = ((now + offset) % cycle + cycle) % cycle;
            foreach (var interval in plan.Intervals)
            {
                if (time < interval.Seconds) return new FixedPhase { Green = interval.Green, Pedestrian = interval.Green == null && interval.Seconds > 4, Remaining = interval.Seconds - time };
                time -= interval.Seconds;
            }
            return new FixedPhase { Green = null, Pedestrian = true, Remaining = 0 };
        }

        public static double SignalOffset(double x, double z, FixedPlan plan = null)
        {
            plan ??= FixedPlan.Legacy;
            if (plan.Axis != null)
            {
                double cycle = plan.Cycle;
                double along = plan.Axis == "x" ? x : z;
                return ((-along / GreenWave) % cycle + cycle) % cycle;
            }
            return Math.Abs(x * 0.073 + z * 0.047) % plan.Cycle;
        }

        public static bool GapAccepted(string turn, bool occupied, bool first = true, double stoppedFor = double.PositiveInfinity,
            double approaching = double.PositiveInfinity, bool stop = false) =>
            !occupied && first && (!stop || stoppedFor >= 0.85) && approaching >= (turn == "left" ? 3.6 : 2.5);
    }
}
