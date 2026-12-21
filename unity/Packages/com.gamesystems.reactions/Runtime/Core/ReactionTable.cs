using System;
using System.Collections.Generic;

namespace GameSystems.Reactions
{
    /// <summary>What happened on the street.</summary>
    public enum StreetEvent { Horn, KnockedDown, HandsUp }

    /// <summary>Who may answer it.</summary>
    public enum Audience { Walker, Driver, Officer }

    /// <summary>What they do.</summary>
    public enum Reaction { None, Hurry, Move, HonkBack, Angry, DriveOff, Stop, HoldFire }

    /// <summary>One row: of <see cref="Who"/> within reach of <see cref="Event"/>, <see cref="Chance"/> do <see cref="What"/>.</summary>
    public readonly struct ReactionRow
    {
        public readonly StreetEvent Event;
        public readonly Audience Who;
        public readonly Reaction What;
        /// <summary>0..1. The rows of one event and audience add up to at most 1; the rest do nothing.</summary>
        public readonly double Chance;
        /// <summary>Metres from the event, and half the width of the strip ahead of it (0: all round).</summary>
        public readonly double Reach, HalfWidth;

        public ReactionRow(StreetEvent ev, Audience who, Reaction what, double chance, double reach, double halfWidth = 0)
        {
            Event = ev; Who = who; What = what; Chance = chance; Reach = reach; HalfWidth = halfWidth;
        }

        /// <summary>Whether someone <paramref name="ahead"/> m in front and <paramref name="side"/> m beside the event is in reach.</summary>
        public bool Reaches(double ahead, double side) => HalfWidth > 0
            ? ahead >= 0 && ahead <= Reach && Math.Abs(side) <= HalfWidth
            : ahead * ahead + side * side <= Reach * Reach;
    }

    /// <summary>One table of "event -> who reacts how". The host finds who is near, rolls once per person and does what comes back.</summary>
    public sealed class ReactionTable
    {
        /// <summary>The street's answers. Drivers and a horn: those waiting ahead of it. Drivers and a knock-down: the one who did it.</summary>
        public static readonly ReactionTable Street = new ReactionTable(
            new ReactionRow(StreetEvent.Horn, Audience.Walker, Reaction.Hurry, 0.75, 16, 2.6),
            new ReactionRow(StreetEvent.Horn, Audience.Driver, Reaction.Move, 0.50, 18, 2.2),
            new ReactionRow(StreetEvent.Horn, Audience.Driver, Reaction.HonkBack, 0.28, 18, 2.2),
            new ReactionRow(StreetEvent.Horn, Audience.Driver, Reaction.Angry, 0.08, 18, 2.2),
            new ReactionRow(StreetEvent.KnockedDown, Audience.Driver, Reaction.Stop, 0.70, 10),
            new ReactionRow(StreetEvent.KnockedDown, Audience.Driver, Reaction.DriveOff, 0.20, 10),
            new ReactionRow(StreetEvent.KnockedDown, Audience.Driver, Reaction.Angry, 0.10, 10),
            new ReactionRow(StreetEvent.KnockedDown, Audience.Walker, Reaction.Hurry, 0.50, 12),
            new ReactionRow(StreetEvent.HandsUp, Audience.Officer, Reaction.HoldFire, 1.00, 45));

        /// <summary>Someone who has answered an event does not answer the next this long (s).</summary>
        public const double Cooldown = 5;

        readonly ReactionRow[] rows;
        public IReadOnlyList<ReactionRow> Rows => rows;

        public ReactionTable(params ReactionRow[] rows)
        {
            this.rows = rows ?? throw new ArgumentNullException(nameof(rows));
        }

        /// <summary>The farthest any row of this event reaches this audience (m; 0: they do not care).</summary>
        public double Reach(StreetEvent ev, Audience who)
        {
            double reach = 0;
            foreach (var r in rows) if (r.Event == ev && r.Who == who) reach = Math.Max(reach, r.Reach);
            return reach;
        }

        /// <summary>What one of them does, <paramref name="ahead"/> m in front of and <paramref name="side"/> m beside the event, on a
        /// roll of 0..1. A row out of reach keeps its share of the roll, so distance never makes another answer likelier.</summary>
        public Reaction Pick(StreetEvent ev, Audience who, double ahead, double side, double roll)
        {
            double sum = 0;
            foreach (var r in rows)
            {
                if (r.Event != ev || r.Who != who) continue;
                sum += r.Chance;
                if (roll < sum) return r.Reaches(ahead, side) ? r.What : Reaction.None;
            }
            return Reaction.None;
        }
    }

    /// <summary>Who has answered lately: one press of a horn is one roll per person, and leaning on it is not a roll a frame.</summary>
    public sealed class ReactionMemory
    {
        readonly Dictionary<string, double> until = new Dictionary<string, double>(StringComparer.Ordinal);
        readonly List<string> drop = new List<string>();

        public int Count => until.Count;

        /// <summary>True, and remembered for <paramref name="seconds"/>, when <paramref name="id"/> may answer now.</summary>
        public bool Ask(string id, double now, double seconds = ReactionTable.Cooldown)
        {
            if (until.TryGetValue(id, out double t) && now < t) return false;
            if (until.Count >= 64)
            {
                drop.Clear();
                foreach (var e in until) if (e.Value <= now) drop.Add(e.Key);
                foreach (string k in drop) until.Remove(k);
            }
            until[id] = now + seconds;
            return true;
        }

        public void Clear() => until.Clear();
    }
}
