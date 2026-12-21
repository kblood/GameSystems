using System;

namespace GameSystems.Reactions
{
    /// <summary>What hit the player.</summary>
    public enum ImpactCause { Round, Punch, Car, Fall, Crash, Blast }

    /// <summary>How one hit is felt: a camera jolt (0..1), the pad's two motors (0..1) and for how long, the screen arc (0..1) and
    /// for how long.</summary>
    public struct Feel
    {
        public double Jolt, Low, High, RumbleSeconds, Arc, ArcSeconds;
    }

    /// <summary>One table: a hit's cause at full strength, scaled by its strength.</summary>
    public static class ImpactFeel
    {
        /// <summary>Damage that counts as full strength, and the least a hit is felt.</summary>
        public const double FullDamage = 40, Least = 0.25;

        /// <summary>A hit's strength (0..1) from the health it cost.</summary>
        public static double StrengthOf(double damage) => damage <= 0 ? 0 : Math.Min(1, Least + (1 - Least) * damage / FullDamage);

        /// <summary>Full strength by cause. A round is a sharp tick, a car a heavy thud, a landing low and short. A blast shakes the
        /// camera where it goes off (the host's own explosion), so its row has no jolt.</summary>
        static Feel Full(ImpactCause cause)
        {
            switch (cause)
            {
                case ImpactCause.Round: return Row(0.35, 0.35, 0.9, 0.16, 1, 1.1);
                case ImpactCause.Punch: return Row(0.4, 0.6, 0.5, 0.2, 1, 0.9);
                case ImpactCause.Car: return Row(0.8, 1, 0.7, 0.45, 1, 1.4);
                case ImpactCause.Fall: return Row(0.6, 0.9, 0.3, 0.3, 0, 0);
                case ImpactCause.Crash: return Row(0.5, 1, 0.6, 0.4, 0, 0);
                default: return Row(0, 1, 1, 0.8, 1, 1.6);
            }
        }

        static Feel Row(double jolt, double low, double high, double rumble, double arc, double seconds) =>
            new Feel { Jolt = jolt, Low = low, High = high, RumbleSeconds = rumble, Arc = arc, ArcSeconds = seconds };

        public static Feel Of(ImpactCause cause, double strength)
        {
            double s = Math.Max(0, Math.Min(1, strength));
            var f = Full(cause);
            if (s <= 0) return default;
            f.Jolt *= s;
            f.Low *= s;
            f.High *= s;
            f.RumbleSeconds *= 0.6 + 0.4 * s;
            f.Arc *= 0.45 + 0.55 * s; // a light hit's arc is still seen
            return f;
        }

        /// <summary>Where on the screen the hit came from: degrees clockwise from straight ahead (-180..180), for a camera facing
        /// <paramref name="yaw"/> (0 = +z, 90 = +x) and a source <paramref name="dx"/>, <paramref name="dz"/> m from the player.</summary>
        public static double Bearing(double yaw, double dx, double dz)
        {
            double a = Math.Atan2(dx, dz) * 180 / Math.PI - yaw;
            a %= 360;
            return a > 180 ? a - 360 : a < -180 ? a + 360 : a;
        }
    }

    /// <summary>The pad's motors over time: each pulse fades to nothing over its seconds, and the strongest at the moment is felt.</summary>
    public sealed class RumbleMix
    {
        struct Pulse { public double Low, High, Seconds, Left; }
        readonly Pulse[] pulses = new Pulse[4];

        public double Low { get; private set; }
        public double High { get; private set; }

        public void Add(double low, double high, double seconds)
        {
            if (!(seconds > 0)) return;
            int slot = 0;
            for (int i = 0; i < pulses.Length; i++)
            {
                if (pulses[i].Left <= 0) { slot = i; break; }
                if (pulses[i].Left < pulses[slot].Left) slot = i;
            }
            pulses[slot] = new Pulse { Low = low, High = high, Seconds = seconds, Left = seconds };
            Mix();
        }

        public void Step(double dt)
        {
            for (int i = 0; i < pulses.Length; i++) pulses[i].Left = Math.Max(0, pulses[i].Left - dt);
            Mix();
        }

        public void Stop()
        {
            for (int i = 0; i < pulses.Length; i++) pulses[i] = default;
            Low = High = 0;
        }

        void Mix()
        {
            Low = High = 0;
            foreach (var p in pulses)
            {
                if (p.Left <= 0) continue;
                double k = p.Left / p.Seconds;
                Low = Math.Max(Low, p.Low * k);
                High = Math.Max(High, p.High * k);
            }
        }
    }
}
