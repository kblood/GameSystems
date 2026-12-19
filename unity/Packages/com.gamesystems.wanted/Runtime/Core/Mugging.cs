using System;
using System.Collections.Generic;

namespace GameSystems.Wanted
{
    /// <summary>How a person at gunpoint ends the encounter (0.5.0).</summary>
    public enum MugOutcome
    {
        None,
        /// <summary>Hands the cash over (drops it at their feet) and runs.</summary>
        Pay,
        /// <summary>Hands the cash over, runs and calls the police themselves.</summary>
        PayAndReport,
        /// <summary>Runs without paying.</summary>
        Flee,
        /// <summary>Squares up and swings at the player, then runs; pays nothing.</summary>
        Fight,
        /// <summary>The player lowered the gun or lost them before the hold was over: they run, nothing paid.</summary>
        Cancel,
    }

    /// <summary>What <see cref="MuggingEncounter.Tick"/> reports for the frame.</summary>
    public enum MugEvent { None, Tracking, HandsUp, Paid, Fled, FightBack, Punch, FightOver, Cancelled }

    /// <summary>
    /// A kind of person on the street as a mugger meets them: what they carry and how they take a gun pointed at them (OpenCity
    /// src/game/economy/model.js ARCHETYPES: commuter 45, student 22, regular 32, shopper 61) and how common they are.
    /// </summary>
    public sealed class MugArchetype
    {
        public readonly string Name;
        /// <summary>The cash in their purse before the district and the luck of the day (<c>CashDrops.Amount</c> in playerstate).</summary>
        public readonly int Cash;
        /// <summary>What they do with a gun on them; and with a long gun (shotgun, rifle: nobody squares up to one).</summary>
        public readonly MugOutcome Armed, LongGun;
        /// <summary>Their share of the street (the weights need not sum to 1).</summary>
        public readonly double Weight;

        public MugArchetype(string name, int cash, MugOutcome armed, MugOutcome longGun, double weight)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("an archetype needs a name", nameof(name));
            if (cash < 0) throw new ArgumentOutOfRangeException(nameof(cash));
            if (!(weight >= 0)) throw new ArgumentOutOfRangeException(nameof(weight));
            Name = name; Cash = cash; Armed = armed; LongGun = longGun; Weight = weight;
        }

        public override string ToString() => Name;
    }

    /// <summary>
    /// The mugging's numbers (0.5.0), from the browser build (src/game/economy/index.js and model.js): a gun held on a person within
    /// <see cref="Reach"/> m for <see cref="Track"/> s makes them put their hands up; held on them (within <see cref="KeepReach"/> m)
    /// for <see cref="Hold"/> s more, they act on their archetype's disposition. The browser's 0.85 s hold is longer here so the hands
    /// up reads before the cash falls; a new demand waits <see cref="Cooldown"/> s, and nobody is mugged twice.
    /// </summary>
    public static class MuggingRules
    {
        /// <summary>The farthest a gun makes someone put their hands up (m), and keeps them there.</summary>
        public const double Reach = 10, KeepReach = 11;
        /// <summary>The gun on a person this long (s) before they react.</summary>
        public const double Track = 0.3;
        /// <summary>Hands up this long (s) before they act.</summary>
        public const double Hold = 1.4;
        /// <summary>The gun off them this long (s) during the hold ends it (they run, nothing paid).</summary>
        public const double LostGrace = 0.35;
        /// <summary>Between two demands (s).</summary>
        public const double Cooldown = 8;
        /// <summary>One who fights back swings for this long (s), a punch at each of <see cref="PunchTimes"/> (s from the start), landing
        /// within <see cref="PunchReach"/> m for <see cref="PunchDamage"/> (before the armour's share).</summary>
        public const double FightSeconds = 1.6, PunchReach = 1.9, PunchDamage = 7;
        public static readonly IReadOnlyList<double> PunchTimes = new[] { 0.45, 1.15 };

        /// <summary>The browser's four, and their dispositions with a gun on them (a regular with a pistol fights, with a long gun he pays;
        /// the shopper, who calls it in, pays first here: most people hand the cash over).</summary>
        public static readonly IReadOnlyList<MugArchetype> Archetypes = new[]
        {
            new MugArchetype("commuter", 45, MugOutcome.Pay, MugOutcome.Pay, 0.35),
            new MugArchetype("student", 22, MugOutcome.Flee, MugOutcome.Flee, 0.2),
            new MugArchetype("regular", 32, MugOutcome.Fight, MugOutcome.Pay, 0.2),
            new MugArchetype("shopper", 61, MugOutcome.PayAndReport, MugOutcome.PayAndReport, 0.25),
        };

        /// <summary>FNV-1a of a person's id: who they are decides their archetype, the same each time.</summary>
        public static uint Hash(string id)
        {
            uint h = 2166136261;
            if (id != null) foreach (char c in id) { h ^= c; h *= 16777619; }
            // finalise (murmur3 fmix32): neighbouring ids ("walker:12#3", "walker:13#3") spread over the whole range
            h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
            return h;
        }

        /// <summary>The archetype of <paramref name="id"/> by the weights of <paramref name="table"/> (default <see cref="Archetypes"/>).</summary>
        public static MugArchetype ArchetypeOf(string id, IReadOnlyList<MugArchetype> table = null)
        {
            table = table ?? Archetypes;
            if (table.Count == 0) throw new ArgumentException("no archetypes", nameof(table));
            double total = 0;
            foreach (var a in table) total += a.Weight;
            if (!(total > 0)) return table[0];
            double u = Hash(id) / 4294967296.0 * total;
            foreach (var a in table)
            {
                if (u < a.Weight) return a;
                u -= a.Weight;
            }
            return table[table.Count - 1];
        }

        /// <summary>What <paramref name="who"/> does with a gun on them (<paramref name="longGun"/>: a shotgun or a rifle).</summary>
        public static MugOutcome OutcomeOf(MugArchetype who, bool longGun) => who == null ? MugOutcome.Pay : longGun ? who.LongGun : who.Armed;

        /// <summary>Whether <paramref name="outcome"/> leaves cash on the ground.</summary>
        public static bool Pays(MugOutcome outcome) => outcome == MugOutcome.Pay || outcome == MugOutcome.PayAndReport;

        /// <summary>Whether the victim calls the police themselves (the witnesses may anyway).</summary>
        public static bool VictimCalls(MugOutcome outcome) => outcome == MugOutcome.PayAndReport;
    }

    /// <summary>
    /// The player's side of one mugging at a time, engine-free (0.5.0). Each frame the host says whom the gun is on now (within
    /// <see cref="MuggingRules.Reach"/>, in sight; null for nobody) and whether the person held up is still held (within
    /// <see cref="MuggingRules.KeepReach"/>, in sight, the gun on them); <see cref="Tick"/> answers with the frame's event:
    /// Idle → Tracking (the gun on someone) → HandsUp (after <see cref="MuggingRules.Track"/> s) → Paid / Fled / FightBack after
    /// <see cref="MuggingRules.Hold"/> s, or Cancelled once the gun is off them for <see cref="MuggingRules.LostGrace"/> s; a fight
    /// gives a Punch at each punch time and FightOver at its end. The host poses the person, drops the cash, reports the crime.
    /// </summary>
    public sealed class MuggingEncounter
    {
        public enum Phase { Idle, Tracking, HandsUp, Fighting }

        /// <summary>People mugged once (or who fought back) are not mugged again; the oldest are forgotten past this many.</summary>
        public const int Remembered = 256;

        public Phase State { get; private set; }
        /// <summary>The person tracked, held up or fighting (null when idle).</summary>
        public string Target { get; private set; }
        public MugArchetype Archetype { get; private set; }
        /// <summary>What the person held up will do once the hold is over (set at the demand).</summary>
        public MugOutcome Outcome { get; private set; }
        /// <summary>When the current phase began, and when it ends (the hold, the fight).</summary>
        public double Since { get; private set; }
        public double Until { get; private set; }
        /// <summary>No new demand before this time.</summary>
        public double NextDemand { get; private set; } = double.NegativeInfinity;
        /// <summary>The last finished encounter's target and outcome.</summary>
        public string LastTarget { get; private set; }
        public MugOutcome LastOutcome { get; private set; }
        /// <summary>Totals: demands made, paid, fled, fights, cancelled, punches thrown.</summary>
        public int Demands { get; private set; }
        public int PaidCount { get; private set; }
        public int FledCount { get; private set; }
        public int Fights { get; private set; }
        public int Cancelled { get; private set; }
        public int Punches { get; private set; }

        /// <summary>The archetypes people are drawn from (default <see cref="MuggingRules.Archetypes"/>).</summary>
        public IReadOnlyList<MugArchetype> Table;
        /// <summary>Overrides who someone is (a host that knows its people's archetypes); null: <see cref="MuggingRules.ArchetypeOf"/>.</summary>
        public Func<string, MugArchetype> ArchetypeFor;

        readonly HashSet<string> done = new HashSet<string>();
        readonly Queue<string> doneOrder = new Queue<string>();
        double lostSince = double.NaN;
        int punched;

        /// <summary>Whether <paramref name="id"/> was mugged already (or fought back): no second demand.</summary>
        public bool Claimed(string id) => id != null && done.Contains(id);

        /// <summary>Whether <paramref name="id"/> could be held up now (not claimed, not the one already held).</summary>
        public bool Muggable(string id) => id != null && !done.Contains(id);

        /// <summary>One frame at <paramref name="now"/> s.</summary>
        /// <param name="aimed">Who the gun is on now within reach and in sight (null: nobody).</param>
        /// <param name="held">The person held up is still held: in reach, in sight, the gun on them.</param>
        /// <param name="longGun">The gun is a long gun (shotgun, rifle).</param>
        public MugEvent Tick(double now, string aimed, bool held, bool longGun)
        {
            switch (State)
            {
                case Phase.Idle:
                    if (aimed == null || now < NextDemand || done.Contains(aimed)) return MugEvent.None;
                    State = Phase.Tracking;
                    Target = aimed;
                    Since = now;
                    return MugEvent.Tracking;

                case Phase.Tracking:
                    if (aimed != Target)
                    {
                        Reset();
                        return aimed != null ? Tick(now, aimed, held, longGun) : MugEvent.None;
                    }
                    if (now - Since < MuggingRules.Track) return MugEvent.None;
                    Archetype = ArchetypeFor?.Invoke(Target) ?? MuggingRules.ArchetypeOf(Target, Table);
                    Outcome = MuggingRules.OutcomeOf(Archetype, longGun);
                    State = Phase.HandsUp;
                    Since = now;
                    Until = now + MuggingRules.Hold;
                    NextDemand = now + MuggingRules.Cooldown;
                    lostSince = double.NaN;
                    Claim(Target);
                    Demands++;
                    return MugEvent.HandsUp;

                case Phase.HandsUp:
                    if (!held)
                    {
                        if (double.IsNaN(lostSince)) lostSince = now;
                        if (now - lostSince >= MuggingRules.LostGrace)
                        {
                            Cancelled++;
                            Finish(MugOutcome.Cancel);
                            return MugEvent.Cancelled;
                        }
                    }
                    else lostSince = double.NaN;
                    if (now < Until) return MugEvent.None;
                    switch (Outcome)
                    {
                        case MugOutcome.Pay:
                        case MugOutcome.PayAndReport:
                            PaidCount++;
                            Finish(Outcome);
                            return MugEvent.Paid;
                        case MugOutcome.Fight:
                            Fights++;
                            State = Phase.Fighting;
                            Since = now;
                            Until = now + MuggingRules.FightSeconds;
                            punched = 0;
                            return MugEvent.FightBack;
                        default:
                            FledCount++;
                            Finish(MugOutcome.Flee);
                            return MugEvent.Fled;
                    }

                case Phase.Fighting:
                    if (punched < MuggingRules.PunchTimes.Count && now - Since >= MuggingRules.PunchTimes[punched])
                    {
                        punched++;
                        Punches++;
                        return MugEvent.Punch;
                    }
                    if (now < Until) return MugEvent.None;
                    Finish(MugOutcome.Fight);
                    return MugEvent.FightOver;
            }
            return MugEvent.None;
        }

        /// <summary>Ends whatever is going on now without an outcome (the player got in a car, went down, the person is gone).</summary>
        public void Abort()
        {
            if (State == Phase.HandsUp) { Cancelled++; Finish(MugOutcome.Cancel); return; }
            if (State == Phase.Fighting) { Finish(MugOutcome.Fight); return; }
            Reset();
        }

        /// <summary>How far into the hold the person held up is (0..1), 0 when nobody is.</summary>
        public double HoldProgress(double now) => State == Phase.HandsUp ? Math.Max(0, Math.Min(1, (now - Since) / MuggingRules.Hold)) : 0;

        void Claim(string id)
        {
            if (!done.Add(id)) return;
            doneOrder.Enqueue(id);
            while (doneOrder.Count > Remembered) done.Remove(doneOrder.Dequeue());
        }

        void Finish(MugOutcome outcome)
        {
            LastTarget = Target;
            LastOutcome = outcome;
            Reset();
        }

        void Reset()
        {
            State = Phase.Idle;
            Target = null;
            Since = Until = 0;
            lostSince = double.NaN;
        }
    }
}
