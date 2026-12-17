using System;
using System.Collections.Generic;

namespace GameSystems.Wanted
{
    /// <summary>
    /// The crime kinds the player can be wanted for and the heat each one adds once a witness has reported it, the five star
    /// thresholds and the heat cap: the numbers of the OpenCity browser build (src/systems/wanted/index.js CRIME_HEAT,
    /// STAR_THRESHOLDS). Kinds are strings so a host can add its own with <see cref="Define"/>.
    /// </summary>
    public static class Crimes
    {
        public const string Gunshot = "gunshot", Assault = "assault", Killing = "killing", Carjack = "carjack", BreakIn = "breakIn",
            CarAlarm = "carAlarm", PoliceAssault = "policeAssault", Mugging = "mugging", StoreRobbery = "storeRobbery", Vandalism = "vandalism",
            Harassment = "harassment", Menacing = "menacing", ResistingArrest = "resistingArrest";

        static readonly Dictionary<string, double> heat = new Dictionary<string, double>
        {
            [Gunshot] = 24, [Assault] = 22, [Killing] = 46, [Carjack] = 36, [BreakIn] = 27, [CarAlarm] = 10, [PoliceAssault] = 53,
            [Mugging] = 28, [StoreRobbery] = 56, [Vandalism] = 6,
            // the browser's V2 social calls: insults or following (two calls make a star), a gun pointed at someone
            [Harassment] = 11, [Menacing] = 21,
            // 0.3.0: breaking free of an officer's handcuffs (not in the browser, whose busts are instant); the smallest gap between
            // two stars, and WantedLevel.Witnessed lifts it to the next star at least
            [ResistingArrest] = 32,
        };

        /// <summary>Heat at which each of the five stars comes on.</summary>
        public static readonly IReadOnlyList<double> StarThresholds = new double[] { 20, 52, 94, 146, 205 };
        /// <summary>Heat never goes above this (five stars and a margin).</summary>
        public const double MaxHeat = 230;
        public const int MaxStars = 5;

        /// <summary>Every known kind and its heat.</summary>
        public static IReadOnlyDictionary<string, double> Heat => heat;

        /// <summary>The heat a reported crime of <paramref name="kind"/> adds; 0 for an unknown kind (it is never reported).</summary>
        public static double HeatOf(string kind) => kind != null && heat.TryGetValue(kind, out double h) ? h : 0;

        /// <summary>Adds or changes a kind (a host's own crime).</summary>
        public static void Define(string kind, double heatAdded)
        {
            if (string.IsNullOrEmpty(kind)) throw new ArgumentException("a crime kind needs a name", nameof(kind));
            if (!(heatAdded > 0)) throw new ArgumentOutOfRangeException(nameof(heatAdded), "a crime adds positive heat");
            heat[kind] = heatAdded;
        }

        /// <summary>Stars for a heat: how many thresholds it has reached (0..5).</summary>
        public static int Stars(double h)
        {
            int n = 0;
            foreach (double t in StarThresholds) if (h >= t) n++;
            return n;
        }

        /// <summary>
        /// Whether the victim of a crime of this kind calls it in once safely away (life.js crime(): everything but a gunshot, a
        /// break-in, whose car has nobody in it, and a killing).
        /// </summary>
        public static bool VictimReports(string kind) => kind != Gunshot && kind != BreakIn && kind != Killing;
    }

    /// <summary>
    /// Who sees a crime and how long they take to call it in: the browser's numbers (src/game/city/life.js witnesses() and crime(),
    /// src/game/combat/pedestrians.js hear(): the instant delays), and since 0.2.0 the staged call (<see cref="Staged"/>: react, take
    /// the phone out, talk; 6-12 s) that gives the player a chance to stop it. The host finds the people (its crowd, its officers)
    /// and checks the line of sight; these say how far to look and what delay each one gets.
    /// </summary>
    public static class WitnessRules
    {
        /// <summary>People within this of the crime (m) with a line of sight to it can witness it.</summary>
        public const double Radius = 30;
        /// <summary>A line of sight runs from a witness's eyes (this high above their feet, m) to this high above the crime's point.</summary>
        public const double EyeHeight = 1.55, TargetHeight = 1.15;
        /// <summary>A civilian calls after 1.25 s plus up to 0.65 s more; a guard (an officer on foot among the crowd) after 0.35 s.</summary>
        public const double CivilianDelay = 1.25, CivilianSpread = 0.65, GuardDelay = 0.35;
        /// <summary>The victim of a crime against them (a carjacked driver) calls after this, once out of the car, when the crime
        /// happened within <see cref="VictimRange"/> of the player.</summary>
        public const double VictimDelay = 2.05, VictimRange = 5;
        /// <summary>Officers and police cars within this (m) with a line of sight report at once (after 0.32 s, officially).</summary>
        public const double OfficerRange = 33, OfficerDelay = 0.32;
        /// <summary>Someone who heard a gunshot calls after 1.15 s plus up to 0.9 s more.</summary>
        public const double HeardDelay = 1.15, HeardSpread = 0.9;

        /// <summary>A civilian's delay for a random draw <paramref name="r01"/> in [0, 1).</summary>
        public static double Civilian(double r01) => CivilianDelay + Clamp01(r01) * CivilianSpread;
        /// <summary>The delay of someone who heard a shot, for a random draw <paramref name="r01"/> in [0, 1).</summary>
        public static double Heard(double r01) => HeardDelay + Clamp01(r01) * HeardSpread;

        // ---- staged calls (0.2.0): a witness reacts, takes the phone out, then the call takes time ---------------------------------

        /// <summary>Reacting (startled, a few steps away or down if a gun is out): 1.1 s plus up to 0.8 s, plus 1 s per 30 m to the crime.</summary>
        public const double ReactBase = 1.1, ReactSpread = 0.8, ReactPer30m = 1.0;
        /// <summary>Someone who only heard a shot takes this much longer to react (finding where it came from).</summary>
        public const double HeardReactExtra = 0.4;
        /// <summary>Taking the phone out and dialling: 1.4 s plus up to 0.6 s.</summary>
        public const double DialBase = 1.4, DialSpread = 0.6;
        /// <summary>The call itself: <see cref="TalkSeconds"/> of the kind plus up to 1.2 s, plus 1.5 s per 30 m (more to explain).</summary>
        public const double TalkSpread = 1.2, TalkPer30m = 1.5;
        /// <summary>The victim of a crime against them (a carjacked driver on the ground): gets up 1.8-2.6 s, dials 1.0-1.4 s, calls 2.4-3.4 s.</summary>
        public const double VictimReact = 1.8, VictimReactSpread = 0.8, VictimDial = 1.0, VictimDialSpread = 0.4, VictimTalk = 2.4, VictimTalkSpread = 1.0;
        /// <summary>A witness who loses sight of the player this long (s) while still reacting makes no call (see <see cref="WantedObservation.WitnessSees"/>).</summary>
        public const double SightGrace = 0.5;

        /// <summary>How long the call itself takes for a crime of <paramref name="kind"/> (s, before the spread and the distance): the
        /// gravest are the quickest to tell.</summary>
        public static double TalkSeconds(string kind) => kind switch
        {
            Crimes.Killing => 3.0,
            Crimes.PoliceAssault => 3.0,
            Crimes.ResistingArrest => 3.0,
            Crimes.Gunshot => 3.2,
            Crimes.Assault => 3.6,
            Crimes.StoreRobbery => 3.4,
            Crimes.Carjack => 4.0,
            Crimes.Mugging => 3.8,
            Crimes.Menacing => 4.2,
            _ => 3.8,
        };

        /// <summary>
        /// The staged call of a civilian who saw (or, with <paramref name="heard"/>, heard) a crime of <paramref name="kind"/>
        /// <paramref name="distance"/> m away, for three random draws in [0, 1): about 6-12 s in all.
        /// </summary>
        public static CallTimeline Staged(string kind, double distance, double r1, double r2, double r3, bool heard = false)
        {
            double near = Math.Min(Math.Max(distance, 0), Radius) / 30.0;
            double react = ReactBase + Clamp01(r1) * ReactSpread + near * ReactPer30m + (heard ? HeardReactExtra : 0);
            double dial = DialBase + Clamp01(r2) * DialSpread;
            double talk = TalkSeconds(kind) + Clamp01(r3) * TalkSpread + near * TalkPer30m;
            return new CallTimeline(react, dial, talk);
        }

        /// <summary>The staged call of the victim of a crime against them (5.2-7.4 s), for three random draws in [0, 1).</summary>
        public static CallTimeline Victim(double r1, double r2, double r3) =>
            new CallTimeline(VictimReact + Clamp01(r1) * VictimReactSpread, VictimDial + Clamp01(r2) * VictimDialSpread, VictimTalk + Clamp01(r3) * VictimTalkSpread);

        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }

    /// <summary>
    /// Police numbers per quality tier for the player's wanted level (src/systems/wanted/index.js WANTED_QUALITY): cars in the
    /// pursuit, officers on foot, roadblocks, and the rate the wanted state is stepped at.
    /// </summary>
    public readonly struct WantedQuality
    {
        public readonly int Units, Officers, Roadblocks, Hz;
        public WantedQuality(int units, int officers, int roadblocks, int hz) { Units = units; Officers = officers; Roadblocks = roadblocks; Hz = hz; }

        public static readonly WantedQuality High = new WantedQuality(5, 4, 2, 8), Medium = new WantedQuality(4, 3, 2, 6),
            Low = new WantedQuality(3, 2, 1, 5), Minimal = new WantedQuality(2, 1, 1, 4);

        /// <summary>The tier by name (HIGH, MEDIUM, LOW, MINIMAL; anything else is MEDIUM).</summary>
        public static WantedQuality Of(string tier) => tier switch
        {
            "HIGH" => High,
            "LOW" => Low,
            "MINIMAL" => Minimal,
            _ => Medium,
        };

        /// <summary>
        /// Police cars the player's stars ask for out of a pool of <paramref name="capacity"/> (src/systems/crime/dispatch.js
        /// playerDemand): one per star, one more from three stars, never more than the pool.
        /// </summary>
        public static int PlayerDemand(int stars, int capacity) => stars > 0 ? Math.Min(capacity, stars + (stars > 2 ? 1 : 0)) : 0;
    }
}
