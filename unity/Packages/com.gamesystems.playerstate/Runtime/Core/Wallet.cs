using System;

namespace GameSystems.PlayerState
{
    /// <summary>
    /// The player's cash, the OpenCity browser build's wallet (src/game/economy/model.js createWallet): it starts at $350, credits
    /// add, spends take whole amounts (or what there is, when partial: the hospital fee and bail). Whole dollars, never below zero.
    /// </summary>
    public sealed class Wallet
    {
        public const int StartingCash = 350;

        public int Cash { get; private set; }
        /// <summary>Everything credited since the wallet was made (mission pay, pickups).</summary>
        public long Earned { get; private set; }

        /// <summary>After every change: the new cash and the change (positive for a credit).</summary>
        public event Action<int, int> Changed;

        public Wallet(int cash = StartingCash)
        {
            if (cash < 0) throw new ArgumentOutOfRangeException(nameof(cash));
            Cash = cash;
        }

        /// <summary>Adds <paramref name="amount"/> (ignored unless positive; the cash stops at int.MaxValue).</summary>
        public void Credit(int amount)
        {
            if (amount <= 0) return;
            int next = (int)Math.Min(int.MaxValue, (long)Cash + amount);
            Earned += next - Cash;
            Set(next);
        }

        /// <summary>Takes <paramref name="amount"/>; returns what was paid. Without <paramref name="partial"/> a sum larger than the cash pays nothing.</summary>
        public int Spend(int amount, bool partial = false)
        {
            if (amount <= 0 || !partial && amount > Cash) return 0;
            int paid = Math.Min(amount, Cash);
            Set(Cash - paid);
            return paid;
        }

        /// <summary>Sets the cash outright (a loaded save).</summary>
        public void Restore(int cash)
        {
            if (cash < 0) throw new ArgumentOutOfRangeException(nameof(cash));
            Set(cash);
        }

        void Set(int value)
        {
            int delta = value - Cash;
            Cash = value;
            if (delta != 0) Changed?.Invoke(Cash, delta);
        }

        /// <summary>"$1,050": the browser's money() (en-US grouping), "-$75" below zero.</summary>
        public static string Format(long amount) =>
            (amount < 0 ? "-$" : "$") + Math.Abs(amount).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    }
}
