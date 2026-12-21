using System;
using System.Collections.Generic;

namespace GameSystems.Reactions
{
    /// <summary>
    /// Which horns of the traffic are heard. Traffic asks for a honk at a car whenever it is held up; this lets through a few: near
    /// enough, not over <see cref="Voices"/> at once, not two in the same breath, not one car over and over, and at most
    /// <see cref="Budget"/> in <see cref="Window"/> s however large the jam is. A car's first honk is a tap, the next ones are longer.
    /// </summary>
    public sealed class HornVoices
    {
        public const int Voices = 3, Budget = 7;
        public const double Range = 80, Gap = 0.35, SameCar = 2.5, Window = 10, Forget = 25;
        public const double Tap = 0.22, Longer = 0.45, Longest = 1.1;

        struct Last { public double At; public int Times; }
        readonly Dictionary<string, Last> last = new Dictionary<string, Last>(StringComparer.Ordinal);
        readonly Queue<double> recent = new Queue<double>();
        readonly List<string> drop = new List<string>();
        double latest = double.NegativeInfinity;

        /// <summary>Honks let through and honks dropped.</summary>
        public int Heard { get; private set; }
        public int Dropped { get; private set; }

        /// <summary>How long car <paramref name="id"/> sounds its horn (s), 0 when this one is not heard. <paramref name="playing"/>:
        /// horns sounding now. <paramref name="answer"/>: a driver answering the player's own horn, which passes the budget and the
        /// same-car gap but not the voice cap.</summary>
        public double Ask(string id, double now, double distance, int playing, bool answer = false)
        {
            while (recent.Count > 0 && now - recent.Peek() > Window) recent.Dequeue();
            bool known = last.TryGetValue(id, out var l) && now - l.At < Forget;
            if (distance > Range || playing >= Voices || now - latest < Gap && !answer ||
                !answer && (recent.Count >= Budget || known && now - l.At < SameCar))
            {
                Dropped++;
                return 0;
            }
            int times = known ? l.Times + 1 : 1;
            if (last.Count >= 64)
            {
                drop.Clear();
                foreach (var e in last) if (now - e.Value.At >= Forget) drop.Add(e.Key);
                foreach (string k in drop) last.Remove(k);
            }
            last[id] = new Last { At = now, Times = times };
            latest = now;
            recent.Enqueue(now);
            Heard++;
            return times == 1 ? Tap : Math.Min(Longest, Longer + 0.2 * (times - 2));
        }
    }
}
