using System;

namespace GameSystems.Smashables
{
    /// <summary>A piece slot's state in <see cref="DebrisLedger"/>.</summary>
    public enum PieceState
    {
        Free,
        /// <summary>Moving under physics.</summary>
        Live,
        /// <summary>Lying still (no physics); still drawn.</summary>
        Resting,
    }

    /// <summary>What the host does before it uses <see cref="Plan.Slot"/>: put a piece to rest, or take one back from its prop.</summary>
    public readonly struct Plan
    {
        /// <summary>The slot the new piece goes in (-1: none, the tier has no pieces).</summary>
        public readonly int Slot;
        /// <summary>A live piece to put to rest where it is first (-1: none).</summary>
        public readonly int Rest;
        /// <summary>A piece to take back from its prop first, which stays gone until it resets (-1: none); when set it is <see cref="Slot"/>.</summary>
        public readonly int Recycle;

        public Plan(int slot, int rest, int recycle) { Slot = slot; Rest = rest; Recycle = recycle; }
    }

    /// <summary>
    /// The pooled pieces of smashed props, bookkeeping only (the host owns the bodies): at most <see cref="Pieces"/> slots, at most
    /// <see cref="LiveCap"/> of them live. A new piece first puts the oldest live piece to rest when the live cap is full, then takes a
    /// free slot, else takes back the oldest piece at rest that nobody sees, else the oldest at rest, else the oldest live one.
    /// </summary>
    public sealed class DebrisLedger
    {
        PieceState[] state;
        double[] born;
        int liveCap;

        public DebrisLedger(int pieces, int liveCap)
        {
            state = new PieceState[Math.Max(0, pieces)];
            born = new double[state.Length];
            this.liveCap = Math.Max(0, Math.Min(liveCap, state.Length));
        }

        public DebrisLedger(SmashTier tier) : this(tier.Pieces, tier.LiveDebris) { }

        public int Pieces => state.Length;
        public int LiveCap => liveCap;
        public PieceState State(int slot) => state[slot];
        public double Born(int slot) => born[slot];

        public int Count(PieceState s)
        {
            int n = 0;
            foreach (var x in state) if (x == s) n++;
            return n;
        }

        /// <summary>
        /// Where a new piece made at <paramref name="now"/> goes, and what makes room for it. <paramref name="seen"/> says whether a
        /// slot's piece is in sight (null: none is). The ledger already counts the new piece live in the slot, and the rested one at rest.
        /// </summary>
        public Plan Take(double now, Func<int, bool> seen = null)
        {
            if (state.Length == 0 || liveCap == 0) return new Plan(-1, -1, -1);
            int rest = -1;
            if (Count(PieceState.Live) >= liveCap)
            {
                rest = Oldest(PieceState.Live, null, false);
                if (rest >= 0) state[rest] = PieceState.Resting;
            }
            int slot = Array.IndexOf(state, PieceState.Free), recycle = -1;
            if (slot < 0)
            {
                slot = Oldest(PieceState.Resting, seen, true);
                if (slot < 0) slot = Oldest(PieceState.Resting, null, false);
                if (slot < 0) slot = Oldest(PieceState.Live, null, false);
                recycle = slot;
                if (slot == rest) rest = -1; // taken back outright: no need to rest it first
            }
            state[slot] = PieceState.Live;
            born[slot] = now;
            return new Plan(slot, rest, recycle);
        }

        /// <summary>The piece in <paramref name="slot"/> has settled (or was frozen by the host).</summary>
        public void Rest(int slot) { if (state[slot] == PieceState.Live) state[slot] = PieceState.Resting; }

        /// <summary>
        /// The piece at rest in <paramref name="slot"/> moves again (a car knocked it): it counts live, and when that puts the live cap
        /// over, the oldest other live piece is put to rest (<paramref name="rest"/>, else -1), as <see cref="Take"/> does. False (and
        /// nothing changes) when the slot is not at rest or the tier moves no pieces at all.
        /// </summary>
        public bool Wake(int slot, double now, out int rest)
        {
            rest = -1;
            if (slot < 0 || slot >= state.Length || state[slot] != PieceState.Resting || liveCap == 0) return false;
            if (Count(PieceState.Live) >= liveCap)
            {
                rest = Oldest(PieceState.Live, null, false);
                if (rest >= 0) state[rest] = PieceState.Resting;
            }
            state[slot] = PieceState.Live;
            born[slot] = now;
            return true;
        }

        /// <summary>The piece in <paramref name="slot"/> went back to the pool (its prop reset).</summary>
        public void Free(int slot) => state[slot] = PieceState.Free;

        /// <summary>Every slot free.</summary>
        public void Clear() { Array.Clear(state, 0, state.Length); Array.Clear(born, 0, born.Length); }

        /// <summary>
        /// Another tier: the pool and the live cap change. Returns the slots whose pieces the host must take back (from the end of the
        /// old pool, when it shrinks), and puts the oldest live pieces over the new cap to rest (<paramref name="rested"/>).
        /// </summary>
        public int[] Resize(int pieces, int newLiveCap, out int[] rested)
        {
            pieces = Math.Max(0, pieces);
            var dropped = new System.Collections.Generic.List<int>();
            for (int i = pieces; i < state.Length; i++) if (state[i] != PieceState.Free) dropped.Add(i);
            var s = new PieceState[pieces];
            var b = new double[pieces];
            Array.Copy(state, s, Math.Min(pieces, state.Length));
            Array.Copy(born, b, Math.Min(pieces, born.Length));
            state = s; born = b;
            liveCap = Math.Max(0, Math.Min(newLiveCap, pieces));
            var rest = new System.Collections.Generic.List<int>();
            while (Count(PieceState.Live) > liveCap)
            {
                int o = Oldest(PieceState.Live, null, false);
                state[o] = PieceState.Resting;
                rest.Add(o);
            }
            rested = rest.ToArray();
            return dropped.ToArray();
        }

        int Oldest(PieceState s, Func<int, bool> seen, bool unseenOnly)
        {
            int best = -1;
            for (int i = 0; i < state.Length; i++)
            {
                if (state[i] != s) continue;
                if (unseenOnly && seen != null && seen(i)) continue;
                if (best < 0 || born[i] < born[best]) best = i;
            }
            return best;
        }
    }
}
