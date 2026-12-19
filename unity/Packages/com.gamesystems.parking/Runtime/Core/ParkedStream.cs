using System;
using System.Collections.Generic;

namespace GameSystems.Parking
{
    /// <summary>How many parked cars a quality tier draws and how close a car must be to become a real, stealable vehicle.</summary>
    public sealed class ParkingTier
    {
        public readonly string Name;
        /// <summary>Slots farther than this draw nothing.</summary>
        public readonly double DrawRadius;
        /// <summary>The most cars drawn at once (static and real together): the pool's bound.</summary>
        public readonly int MaxViews;
        /// <summary>A drawn car this close to a player on foot becomes a real vehicle he can enter or break into.</summary>
        public readonly double RealRadius;
        /// <summary>The most real parked vehicles at once.</summary>
        public readonly int MaxReal;
        /// <summary>Scales the fill rate (fewer cars on low tiers).</summary>
        public readonly double FillScale;
        /// <summary>True when the host should draw the static cars at its lowest detail and without lamps.</summary>
        public readonly bool Cheap;

        public ParkingTier(string name, double drawRadius, int maxViews, double realRadius, int maxReal, double fillScale, bool cheap)
        {
            Name = name; DrawRadius = drawRadius; MaxViews = maxViews; RealRadius = realRadius; MaxReal = maxReal; FillScale = fillScale; Cheap = cheap;
        }

        public static readonly ParkingTier High = new ParkingTier("HIGH", 150, 160, 11, 4, 1.0, false);
        public static readonly ParkingTier Medium = new ParkingTier("MEDIUM", 120, 110, 10, 3, 0.95, false);
        public static readonly ParkingTier Low = new ParkingTier("LOW", 90, 70, 9, 3, 0.85, true);
        public static readonly ParkingTier Minimal = new ParkingTier("MINIMAL", 60, 36, 8, 2, 0.7, true);

        /// <summary>The tier by name (HIGH, MEDIUM, LOW, MINIMAL; any other name is HIGH).</summary>
        public static ParkingTier For(string name)
        {
            switch ((name ?? "").ToUpperInvariant())
            {
                case "MEDIUM": return Medium;
                case "LOW": return Low;
                case "MINIMAL": return Minimal;
                default: return High;
            }
        }
    }

    /// <summary>What one <see cref="ParkedStream.Update"/> asks the host to do, as slot indices.</summary>
    public sealed class StreamChanges
    {
        /// <summary>Draw a static car on these slots.</summary>
        public readonly List<int> Show = new List<int>();
        /// <summary>Stop drawing these (static or real; a real one is demoted first).</summary>
        public readonly List<int> Hide = new List<int>();
        /// <summary>Swap the static car for a real vehicle.</summary>
        public readonly List<int> Promote = new List<int>();
        /// <summary>Swap the real vehicle back for a static car (it was never touched).</summary>
        public readonly List<int> Demote = new List<int>();

        public bool Any => Show.Count + Hide.Count + Promote.Count + Demote.Count > 0;
        public void Clear() { Show.Clear(); Hide.Clear(); Promote.Clear(); Demote.Clear(); }
    }

    /// <summary>
    /// Streams the parked cars round the player: which slots hold a car (<see cref="ParkingFill"/>), which of those are drawn
    /// (the nearest, up to the tier's bound), and which few of those are real vehicles because he is on foot beside them.
    /// A slot's occupant is fixed while it is in range and only redrawn after it has been out of range, so the hour or a tier
    /// change never makes a car pop in or out in view; a slot the host refuses (a session car stands on it) stays empty the
    /// same way. A car the player has taken (moved, entered, broken into) leaves its slot for good: <see cref="Take"/>.
    /// </summary>
    public sealed class ParkedStream
    {
        /// <summary>Slots are drawn (their occupant fixed) this far past the draw radius, and forgotten past this second margin.</summary>
        public const double KnowMargin = 20, ForgetMargin = 40;
        /// <summary>A drawn car is hidden only this far past the draw radius; a real one demoted this far past the real radius.</summary>
        public const double DrawHysteresis = 8, RealHysteresis = 6;
        /// <summary>At most this many promotions per update, nearest first, so a frame never builds several vehicles.</summary>
        public const int PromotePerUpdate = 1;

        readonly SlotGrid grid;
        readonly uint seed;
        readonly int models, paints, shades;
        readonly Dictionary<int, Occupant?> known = new Dictionary<int, Occupant?>();
        readonly HashSet<int> shown = new HashSet<int>(), real = new HashSet<int>(), taken = new HashSet<int>(), keep = new HashSet<int>();
        readonly List<int> near = new List<int>(), order = new List<int>(), scratch = new List<int>();
        ParkingTier tier = ParkingTier.High;

        /// <summary>The hour of day (0-24) the fill uses for slots that come into range.</summary>
        public double Hour = 12;
        /// <summary>The host's say on a slot coming into range: false keeps it empty while it stays in range (a car of the
        /// session or of the police stands there, or the place is reserved). Null accepts every slot.</summary>
        public Func<int, bool> Accept;
        /// <summary>The host's scale on the share of unlocked cars (<see cref="ParkingFill.OccupantOf"/>); 1 the kit's table.</summary>
        public double UnlockedScale = 1;

        public ParkedStream(SlotGrid grid, uint seed, int models, int paints, int shades = 0)
        {
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            this.seed = seed; this.models = models; this.paints = paints; this.shades = shades;
        }

        public SlotGrid Grid => grid;
        public IReadOnlyCollection<int> Shown => shown;
        public IReadOnlyCollection<int> Real => real;
        public int Taken => taken.Count;

        /// <summary>The tier. A change applies as slots come into range (nothing in view is redrawn), except that the bounds
        /// apply at the next update.</summary>
        public ParkingTier Tier { get => tier; set => tier = value ?? ParkingTier.High; }

        /// <summary>The car slot holds while it is in range (null when it is empty or not in range).</summary>
        public Occupant? OccupantAt(int slot) => known.TryGetValue(slot, out var o) ? o : null;
        public bool IsShown(int slot) => shown.Contains(slot);
        public bool IsReal(int slot) => real.Contains(slot);
        public bool IsTaken(int slot) => taken.Contains(slot);

        /// <summary>The player has the car of this slot now (or it has gone): the slot stays empty and the stream forgets the
        /// car without telling the host to hide or demote it; the host owns the vehicle from here.</summary>
        public void Take(int slot)
        {
            taken.Add(slot);
            shown.Remove(slot); real.Remove(slot);
            known[slot] = null;
        }

        /// <summary>One step round the player at (x, z), JS frame: fills <paramref name="into"/> with what changed.</summary>
        public void Update(double x, double z, bool onFoot, StreamChanges into)
        {
            into.Clear();
            var slots = grid.Slots;
            // forget what is far, so it is drawn afresh (with the hour then) when he comes back
            double forget = tier.DrawRadius + ForgetMargin;
            scratch.Clear();
            foreach (var kv in known)
                if (!shown.Contains(kv.Key) && Dist2(slots[kv.Key], x, z) > forget * forget) scratch.Add(kv.Key);
            foreach (int s in scratch) known.Remove(s);

            grid.Within(x, z, tier.DrawRadius + KnowMargin, near);
            foreach (int s in near)
            {
                if (known.ContainsKey(s)) continue;
                Occupant? o = null;
                if (!taken.Contains(s) && (Accept == null || Accept(s)))
                    o = ParkingFill.OccupantOf(slots[s].Id, slots[s].District, slots[s].Kind, Hour, seed, models, paints, shades, tier.FillScale, UnlockedScale);
                known[s] = o;
            }

            // the drawn set: the nearest occupied slots in the draw radius, up to the bound; one already drawn stays drawn
            // in the hysteresis band
            order.Clear();
            foreach (int s in near)
            {
                if (!(known[s] is Occupant)) continue;
                double d2 = Dist2(slots[s], x, z), reach = tier.DrawRadius + (shown.Contains(s) ? DrawHysteresis : 0);
                if (d2 <= reach * reach) order.Add(s);
            }
            order.Sort((a, b) => Dist2(slots[a], x, z).CompareTo(Dist2(slots[b], x, z)));
            if (order.Count > tier.MaxViews) order.RemoveRange(tier.MaxViews, order.Count - tier.MaxViews);
            keep.Clear(); foreach (int s in order) keep.Add(s);

            scratch.Clear();
            foreach (int s in shown) if (!keep.Contains(s)) scratch.Add(s);
            foreach (int s in scratch)
            {
                if (real.Remove(s)) into.Demote.Add(s);
                shown.Remove(s); into.Hide.Add(s);
            }
            foreach (int s in order) if (shown.Add(s)) into.Show.Add(s);

            // the real set: demote what he left behind, promote the nearest within reach while he is on foot
            scratch.Clear();
            foreach (int s in real) if (Dist2(slots[s], x, z) > Sq(tier.RealRadius + RealHysteresis)) scratch.Add(s);
            foreach (int s in scratch) { real.Remove(s); into.Demote.Add(s); }
            while (real.Count > tier.MaxReal)
            {
                int far = -1; double best = -1;
                foreach (int s in real) { double d = Dist2(slots[s], x, z); if (d > best) { best = d; far = s; } }
                real.Remove(far); into.Demote.Add(far);
            }
            if (!onFoot) return;
            int budget = PromotePerUpdate;
            foreach (int s in order)
            {
                if (budget == 0 || real.Count >= tier.MaxReal) break;
                if (Dist2(slots[s], x, z) > Sq(tier.RealRadius)) break;
                if (real.Add(s)) { into.Promote.Add(s); budget--; }
            }
        }

        static double Sq(double v) => v * v;
        static double Dist2(in Slot s, double x, double z) { double dx = s.X - x, dz = s.Z - z; return dx * dx + dz * dz; }
    }
}
