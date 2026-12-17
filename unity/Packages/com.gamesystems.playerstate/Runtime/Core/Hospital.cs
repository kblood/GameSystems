using System;
using System.Collections.Generic;

namespace GameSystems.PlayerState
{
    /// <summary>A hospital the player is taken to when he goes down: its id and the spot he stands again (the host's frame, yaw in radians).</summary>
    public readonly struct HospitalSpot
    {
        public readonly string Id;
        public readonly double X, Y, Z, Yaw;

        public HospitalSpot(string id, double x, double y, double z, double yaw)
        {
            Id = id; X = x; Y = y; Z = z; Yaw = yaw;
        }
    }

    /// <summary>
    /// The player going down, the OpenCity browser build's rules (src/game/combat/index.js hitPlayer and tick, DEATH_DELAY 1.8 s,
    /// nearestHospital; src/game/economy/model.js PRICES.hospital $75 and index.js, which takes the fee as a partial spend on
    /// 'combat:player-respawned'; src/game/city/life.js, which clears the wanted level and sends the police home then). He keeps his
    /// guns and their ammunition (the browser's arsenal is untouched by a death). Plain C#: the host times the screen and moves him.
    /// </summary>
    public static class HospitalRules
    {
        /// <summary>The hospital's bill ($), taken from the cash as far as it goes.</summary>
        public const int Fee = 75;
        /// <summary>Seconds from the killing blow to the hospital (the browser's DEATH_DELAY).</summary>
        public const double DownSeconds = 1.8;
        /// <summary>A death takes the guns away (false: the browser keeps them).</summary>
        public static readonly bool LoseWeapons = false;

        /// <summary>The hospital nearest (flat x/z) to <paramref name="x"/>, <paramref name="z"/>; the first of equals; false when there is none.</summary>
        public static bool Nearest(IReadOnlyList<HospitalSpot> hospitals, double x, double z, out HospitalSpot nearest)
        {
            nearest = default;
            if (hospitals == null) return false;
            double best = double.PositiveInfinity;
            bool found = false;
            foreach (var h in hospitals)
            {
                double d = Math.Sqrt((h.X - x) * (h.X - x) + (h.Z - z) * (h.Z - z));
                if (d >= best) continue;
                best = d;
                nearest = h;
                found = true;
            }
            return found;
        }

        /// <summary>Takes the bill from <paramref name="wallet"/> (what there is, when less); returns what was paid.</summary>
        public static int Bill(Wallet wallet) => wallet != null ? wallet.Spend(Fee, partial: true) : 0;
    }
}
