namespace GameSystems.Traffic
{
    /// <summary>How the driver of a car being stolen takes it (<see cref="CarjackOdds.For"/>).</summary>
    public enum CarjackResponse
    {
        /// <summary>He lets himself be pulled out (and, chased on the move, brakes when he sees the runner at his door).</summary>
        Comply,
        /// <summary>He holds on to the wheel a while (<see cref="CarjackOdds.ResistSeconds"/>) and shoves the thief before he is pulled out.</summary>
        Resist,
        /// <summary>Chased on the move, he floors it when the runner comes near his door: the thief is left behind.</summary>
        Flee,
    }

    /// <summary>
    /// Stealing a traffic car from the street with its driver in it (OpenCity BACKLOG 46): a tap of the take key steals a car going up
    /// to <see cref="TapMaxMps"/> (18 km/h) where it is; holding the key runs after a car going up to <see cref="HoldMaxMps"/> (25 km/h),
    /// alongside its door, and steals it there. The driver's response is fixed by the car's id (the same car always does the same):
    /// about <see cref="FleePercent"/> % flee when chased on the move, <see cref="ResistPercent"/> % resist, the rest comply.
    /// </summary>
    public static class CarjackOdds
    {
        /// <summary>A tap steals a car up to this speed (m/s, 18 km/h); holding the key, up to <see cref="HoldMaxMps"/> (25 km/h).</summary>
        public const double TapMaxMps = 5.0, HoldMaxMps = 25.0 / 3.6;
        /// <summary>Of every hundred drivers this many flee a runner (only on the move) and this many resist.</summary>
        public const int FleePercent = 15, ResistPercent = 20;
        /// <summary>A car slower than this (m/s) is standing: its driver cannot flee (he is pulled out before he can pull away).</summary>
        public const double MovingMps = 1.0;
        /// <summary>A resisting driver holds the wheel this long (s) before he is pulled out.</summary>
        public const double ResistSeconds = 1.6;
        /// <summary>The driver sees the runner once his door is this near (m): the complying one brakes, the fleeing one floors it.</summary>
        public const double NoticeMetres = 4.5;

        /// <summary>Whether a car going <paramref name="speedMps"/> can be stolen with a tap (false) or with the key held (<paramref name="held"/>).</summary>
        public static bool Takes(double speedMps, bool held) => speedMps <= TapMaxMps || held && speedMps <= HoldMaxMps;

        /// <summary>Whether a car going <paramref name="speedMps"/> needs the key held (faster than a tap takes, slow enough to run after).</summary>
        public static bool NeedsHold(double speedMps) => speedMps > TapMaxMps && speedMps <= HoldMaxMps;

        /// <summary>
        /// The response of the driver of car <paramref name="carId"/> going <paramref name="speedMps"/>; <paramref name="chased"/>: the thief
        /// runs after the car (the key held). Fleeing needs both the chase and a moving car; otherwise those drivers comply.
        /// </summary>
        public static CarjackResponse For(string carId, double speedMps, bool chased)
        {
            int r = (int)(Hash(carId) % 100u);
            if (r < FleePercent) return chased && speedMps >= MovingMps ? CarjackResponse.Flee : CarjackResponse.Comply;
            return r < FleePercent + ResistPercent ? CarjackResponse.Resist : CarjackResponse.Comply;
        }

        /// <summary>FNV-1a with a final mix: the same id, the same response, on every machine.</summary>
        public static uint Hash(string s)
        {
            uint h = 2166136261u;
            if (s != null) foreach (char c in s) { h ^= c; h *= 16777619u; }
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return h;
        }
    }
}
