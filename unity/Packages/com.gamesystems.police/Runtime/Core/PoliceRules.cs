using System;

namespace GameSystems.Police
{
    /// <summary>
    /// The police numbers of the OpenCity browser build (src/game/city/life.js updatePolice, src/systems/crime/response.js RESPONSE,
    /// src/game/economy/model.js arrestEligible and PRICES, src/game/city/crime-world.js PURSUIT). Distances in metres, times in seconds.
    /// </summary>
    public static class PoliceRules
    {
        /// <summary>Seconds to the next dispatch: one unit at a time, the first ones faster (life.js: units &gt; 1 ? 2.5 : 1).</summary>
        public const double DispatchFirst = 1, DispatchNext = 2.5;
        /// <summary>How often a unit picks its approach lane again, and how far ahead of a fleeing suspect it aims.</summary>
        public const double RetargetEvery = 1.2, Lead = 14;
        /// <summary>A unit has arrived when on the suspect's level and this close, or after <see cref="ArriveSeenAfter"/> s this close with a clear view.</summary>
        public const double ArriveNear = 22, ArriveSeen = 32, ArriveSeenAfter = 6, Level = 2.7;
        /// <summary>An officer gets out when the suspect is on foot or slower than this, the car slower than <see cref="DeployCarSpeed"/>
        /// (or <see cref="DeployAfter"/> s after dispatch) and the suspect within <see cref="DeployRange"/>; he steps out this far to the side.</summary>
        public const double DeploySuspectSpeed = 1.2, DeployCarSpeed = 3.2, DeployAfter = 16, DeployRange = 35, OfficerSide = 1.84;
        /// <summary>0.7.0: the second of a crew of two gets out this long after the first (s), from the other door.</summary>
        public const double SecondOut = 0.8;

        /// <summary>0.7.0: after a car's whole crew fell, the next car is sent no sooner than this (s): word has to get back first.</summary>
        public const double ReinforceAfter = 10;

        /// <summary>0.7.0: cars sent in the place of emptied ones while the stars hold, by stars (a sixth star counts as five): with the
        /// cars the stars call (<see cref="PoliceSituation.MaxUnits"/>) the most that come to one incident. Spent, the police that are
        /// left carry on and the helicopter stays, but no more cars come until the stars rise or clear.</summary>
        public static int Reinforcements(int stars) => stars <= 0 ? 0 : new[] { 1, 2, 3, 4, 6 }[Math.Min(stars, 5) - 1];

        /// <summary>0.7.1: <see cref="Reinforcements(int)"/> bounded by the quality tier as well: never more than the cars the stars call
        /// on that tier (<paramref name="maxUnits"/>, <see cref="PoliceSituation.MaxUnits"/>), at least one while the stars hold.</summary>
        public static int Reinforcements(int stars, int maxUnits) => stars <= 0 ? 0 : Math.Min(Reinforcements(stars), Math.Max(1, maxUnits));

        /// <summary>0.7.0: a police car's crew, fixed by its id: one officer or two, about half each.</summary>
        public static int CrewOf(string id)
        {
            uint h = 2166136261u;
            if (id != null) foreach (char c in id) { h ^= c; h *= 16777619u; }
            h ^= h >> 13; h *= 2246822519u; h ^= h >> 16;
            return 1 + (int)(h & 1u);
        }

        /// <summary>A closing car held up by something in its way (TrafficCar.Blocked) for <see cref="StuckAfter"/> s within
        /// <see cref="StuckRange"/> of the suspect counts as there and puts the officer out to run (a jam, or a street the suspect's
        /// abandoned car blocks; not in the browser build, whose cars rarely queue that long). Farther out it keeps trying. A car in its
        /// lane standing (slower than <see cref="StuckSpeed"/>) for <see cref="LaneStuck"/> s closes in instead of waiting.</summary>
        public const double StuckSpeed = 0.5, StuckAfter = 5, StuckRange = 45, LaneStuck = 3;
        /// <summary>Up to 0.3.0 a unit pulled up at a stale sighting went on to the suspect within this range though nobody saw him;
        /// 0.4.0 dropped that rule (the host passes the position the police know). Kept for hosts that read it.</summary>
        public const double OnSuspectRange = 70;
        /// <summary>A unit this near the suspect (straight line, m) leaves its lane and closes in along the roads either way
        /// (<see cref="RoadPaths"/>); it pulls up <see cref="PullUp"/> m of road short of the point nearest him, never nearer him than
        /// <see cref="PullUpNear"/>, at up to <see cref="ClosingSpeed"/> m/s braking at <see cref="ClosingBrake"/> m/s^2, and plans its
        /// path again every <see cref="ReplanEvery"/> s (or when he has moved 4 m).</summary>
        public const double CloseIn = 120, PullUp = 9, PullUpNear = 11, ClosingSpeed = 16, ClosingBrake = 3.2, ReplanEvery = 1.2;
        /// <summary>0.5.0: a closing unit stops this far (m, bounds to bounds) short of another unit's car in its way (two units came in
        /// nose to nose, nearly touching); a car with no width given is <see cref="UnitWidth"/> m wide. Held up by one within
        /// <see cref="StaggerWithin"/> m it pulls over <see cref="Stagger"/> m to its right as it stops, so the two stand offset and angled.</summary>
        public const double UnitGap = 2.5, UnitWidth = 2.2, StaggerWithin = 10, Stagger = 1.6;
        /// <summary>0.4.0, searching the wanted area: the pace (signals kept), how near a road point counts as reached, how long a unit
        /// tries for one, the chance its officer gets out there to check on foot and for how long (s).</summary>
        public const double SearchPace = 0.62, SearchReach = 16, SearchGiveUp = 40, CheckChance = 0.35, CheckSeconds = 16;
        /// <summary>An officer on foot (response.js officerSpeed).</summary>
        public const double OfficerSpeed = 4.3;
        /// <summary>The siren a listener hears: the nearest unit in a car within this range (the browser's 70 m left a unit unheard until
        /// seconds before it pulled up; a real siren carries much farther).</summary>
        public const double SirenRange = 120;
        /// <summary>economy/model.js arrestEligible: this close, and on foot or the car almost stopped.</summary>
        public const double ArrestRange = 2.6, ArrestSpeed = 1.2;
        /// <summary>PRICES.bail, taken from cash (partially when short), and the respawn delay of the busted screen.</summary>
        public const int Bail = 150;
        public const double BustedSeconds = 1.9;
        /// <summary>crime-world.js PURSUIT: a unit chasing runs signals and drives faster.</summary>
        public const double PursuitPace = 1.3;

        /// <summary>economy/model.js arrestEligible.</summary>
        public static bool ArrestEligible(int stars, double distance, bool driving, double speed) =>
            stars > 0 && distance < ArrestRange && (!driving || Math.Abs(speed) < ArrestSpeed);

        /// <summary>Bail actually taken from <paramref name="cash"/> (wallet.spend(150, partial)).</summary>
        public static int BailFrom(int cash) => Math.Max(0, Math.Min(cash, Bail));
    }

    /// <summary>traffic.dispatch's distance window round the suspect. <see cref="RealCity"/> is the real-profile city's.</summary>
    public readonly struct DispatchWindow
    {
        public readonly double Min, Max, Ideal;
        public DispatchWindow(double min, double max, double ideal) { Min = min; Max = max; Ideal = ideal; }
        public static readonly DispatchWindow RealCity = new DispatchWindow(40, 190, 96);
        public static readonly DispatchWindow Legacy = new DispatchWindow(32, 96, 41);
    }

    /// <summary>The siren's sound (sound/synthesis.js pursuit tone, city.js pattern and doppler), as a pitch multiplier on the base tone.</summary>
    public static class SirenSound
    {
        /// <summary>The base tone: sin(2 pi 640 t) + 0.32 sin(2 pi 1280 t).</summary>
        public const double Tone = 640, Overtone = 1280, OvertoneGain = 0.32, Gain = 1.1;

        /// <summary>0 wail, 1 yelp, 2 hi-lo, each for 5 s in turn.</summary>
        public static int Pattern(double t) => (int)(Math.Floor(t / 5) % 3 + 3) % 3;

        /// <summary>The sweep at time <paramref name="t"/>: wail 1.18 + 0.52 sin 3.2t, yelp 1.18 + 0.52 sin 19t, hi-lo 1.58 / 1.</summary>
        public static double Sweep(double t)
        {
            switch (Pattern(t))
            {
                case 0: return 1.18 + 0.52 * Math.Sin(3.2 * t);
                case 1: return 1.18 + 0.52 * Math.Sin(19 * t);
                default: return Math.Sin(6 * t) > 0 ? 1.58 : 1;
            }
        }

        /// <summary>Doppler factor for a source moving away at <paramref name="radial"/> m/s (negative when closing).</summary>
        public static double Doppler(double radial) => Math.Max(0.86, Math.Min(1.15, 343 / (343 + radial)));

        /// <summary>One sample of the base tone, for a synthesised loop.</summary>
        public static double Sample(double t) => Math.Sin(2 * Math.PI * Tone * t) + OvertoneGain * Math.Sin(2 * Math.PI * Overtone * t);
    }
}
