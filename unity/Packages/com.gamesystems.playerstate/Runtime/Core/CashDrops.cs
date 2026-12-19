using System;
using System.Collections.Generic;

namespace GameSystems.PlayerState
{
    /// <summary>
    /// Cash lying on the street (0.3.0): wallets a mugged person dropped or the dead left, as the browser build keeps them
    /// (src/game/economy/index.js drop / tick, model.js PICKUP_CAP): each lies <see cref="Lifetime"/> s, the player on foot walks over
    /// it (within <see cref="Reach"/> m flat, <see cref="ReachUp"/> m in height) to take it, and no more than <see cref="Cap"/> lie at
    /// once (the oldest goes for a new one; per quality tier <see cref="CapFor"/>). Positions are the host's (any frame; a host whose
    /// frame moves, a floating origin, calls <see cref="Shift"/>). <see cref="Amount"/> rolls a drop's cash from a purse and the
    /// district. Engine-free; the host draws the drops and credits the <see cref="Wallet"/> with what <see cref="Step"/> collected.
    /// </summary>
    public sealed class CashDrops
    {
        /// <summary>A drop lies this long (s); the browser's 35 s.</summary>
        public const double Lifetime = 35;
        /// <summary>Taken within this (m, flat from the player's feet; the browser's 1 m) and this height (m) above or below.</summary>
        public const double Reach = 1.0, ReachUp = 1.4;

        /// <summary>At most this many lie at once per quality tier (the browser's PICKUP_CAP).</summary>
        public static readonly IReadOnlyDictionary<string, int> TierCaps = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["HIGH"] = 20, ["MEDIUM"] = 14, ["LOW"] = 9, ["MINIMAL"] = 5,
        };

        /// <summary>
        /// How much fuller a purse is in each district (OpenCity districts.js ids): downtown's office crowd carries the most, the docks
        /// and the industrial estate the least (the browser's DISTRICT_PRICE runs the same way). An unknown district reads 1.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, double> DistrictFactors = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["downtown"] = 1.25, ["midrise"] = 1.1, ["suburbs"] = 1, ["suburb"] = 1, ["park"] = 0.9, ["corridor"] = 0.9,
            ["highway"] = 1, ["industrial"] = 0.75, ["docks"] = 0.7,
        };

        /// <summary>The luck of the day: a purse holds this share of its usual cash, low to high (<see cref="Amount"/>).</summary>
        public const double LuckLow = 0.6, LuckHigh = 1.4;

        public static int CapFor(string tier) => tier != null && TierCaps.TryGetValue(tier, out int cap) ? cap : TierCaps["HIGH"];

        public static double DistrictFactor(string district) => district != null && DistrictFactors.TryGetValue(district, out double f) ? f : 1;

        /// <summary>The cash in a purse of <paramref name="purse"/> dollars in <paramref name="district"/>, with <paramref name="u"/> in
        /// [0, 1) the luck (0 the least): at least $1 for any purse above 0.</summary>
        public static int Amount(int purse, string district, double u)
        {
            if (purse <= 0) return 0;
            if (double.IsNaN(u)) u = 0.5;
            u = Math.Max(0, Math.Min(1, u));
            double cash = purse * DistrictFactor(district) * (LuckLow + (LuckHigh - LuckLow) * u);
            return Math.Max(1, (int)Math.Round(cash, MidpointRounding.AwayFromZero));
        }

        /// <summary>One drop on the street.</summary>
        public struct Drop
        {
            /// <summary>Unique for this <see cref="CashDrops"/> (from 1).</summary>
            public int Id;
            public int Amount;
            public double X, Y, Z;
            /// <summary>When it fell and when it goes (s, the host's clock).</summary>
            public double Born, Expires;
            /// <summary>What left it ("mugging", "body"...), for logs and tests.</summary>
            public string Source;
        }

        readonly List<Drop> drops = new List<Drop>();
        int cap = 20, nextId;

        /// <summary>The drops lying now, oldest first.</summary>
        public IReadOnlyList<Drop> Drops => drops;
        public int Count => drops.Count;

        /// <summary>Totals: drops made, taken, the cash taken, gone by time, pushed out by a newer one at the cap.</summary>
        public int Dropped { get; private set; }
        public int Collected { get; private set; }
        public long CollectedCash { get; private set; }
        public int Expired { get; private set; }
        public int Evicted { get; private set; }

        /// <summary>Raised for every drop that goes without being taken (expired, evicted, cleared): the host hides it.</summary>
        public event Action<Drop> Removed;

        /// <summary>At most this many at once (at least 1); lowering it removes the oldest now.</summary>
        public int Cap
        {
            get => cap;
            set
            {
                cap = Math.Max(1, value);
                while (drops.Count > cap) Evict();
            }
        }

        /// <summary>Drops <paramref name="amount"/> at (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>) at
        /// <paramref name="now"/>; the oldest goes first when <see cref="Cap"/> lie already. Returns its id, 0 for no cash.</summary>
        public int Add(int amount, double x, double y, double z, double now, string source = null)
        {
            if (amount <= 0 || double.IsNaN(x + y + z) || double.IsInfinity(x + y + z)) return 0;
            while (drops.Count >= cap) Evict();
            var d = new Drop { Id = ++nextId, Amount = amount, X = x, Y = y, Z = z, Born = now, Expires = now + Lifetime, Source = source };
            drops.Add(d);
            Dropped++;
            return d.Id;
        }

        /// <summary>
        /// A frame at <paramref name="now"/> with the player's feet at (<paramref name="px"/>, <paramref name="py"/>, <paramref name="pz"/>):
        /// with <paramref name="canCollect"/> (on foot, in play) the drops in reach are taken (added to <paramref name="collected"/>),
        /// and the ones whose time is up go (<see cref="Removed"/>). Returns the cash taken this frame.
        /// </summary>
        public int Step(double now, double px, double py, double pz, bool canCollect, List<Drop> collected = null)
        {
            int cash = 0;
            for (int i = drops.Count - 1; i >= 0; i--)
            {
                var d = drops[i];
                if (canCollect && InReach(d, px, py, pz))
                {
                    drops.RemoveAt(i);
                    Collected++;
                    CollectedCash += d.Amount;
                    cash = (int)Math.Min(int.MaxValue, (long)cash + d.Amount);
                    collected?.Add(d);
                    continue;
                }
                if (now >= d.Expires)
                {
                    drops.RemoveAt(i);
                    Expired++;
                    Removed?.Invoke(d);
                }
            }
            return cash;
        }

        /// <summary>Whether the player's feet at (<paramref name="px"/>, <paramref name="py"/>, <paramref name="pz"/>) reach <paramref name="d"/>.</summary>
        public static bool InReach(in Drop d, double px, double py, double pz)
        {
            double dx = d.X - px, dz = d.Z - pz, dy = d.Y - py;
            return dx * dx + dz * dz <= Reach * Reach && Math.Abs(dy) <= ReachUp;
        }

        /// <summary>Seconds left for drop <paramref name="d"/> at <paramref name="now"/> (0 once due).</summary>
        public static double Left(in Drop d, double now) => Math.Max(0, d.Expires - now);

        /// <summary>Moves every drop by (<paramref name="dx"/>, <paramref name="dy"/>, <paramref name="dz"/>): the host's frame moved.</summary>
        public void Shift(double dx, double dy, double dz)
        {
            for (int i = 0; i < drops.Count; i++)
            {
                var d = drops[i];
                d.X += dx; d.Y += dy; d.Z += dz;
                drops[i] = d;
            }
        }

        /// <summary>Removes every drop (a loaded save, a new game).</summary>
        public void Clear()
        {
            for (int i = drops.Count - 1; i >= 0; i--)
            {
                var d = drops[i];
                drops.RemoveAt(i);
                Removed?.Invoke(d);
            }
        }

        void Evict()
        {
            var d = drops[0];
            drops.RemoveAt(0);
            Evicted++;
            Removed?.Invoke(d);
        }
    }
}
