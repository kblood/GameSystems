using System;

namespace GameSystems.PlayerState
{
    /// <summary>
    /// The HUD's view of a <see cref="Wallet"/>, as plain numbers a UI draws: the shown amount rolls to the real one over
    /// <see cref="RollSeconds"/>, a change pops a "+$115" (or "-$75") line that holds, then fades over its last
    /// <see cref="FadeSeconds"/>, changes that come while it shows add up in it, and the counter flashes green or red for
    /// <see cref="FlashSeconds"/> (the browser's 650 ms wallet-cash animation, src/game/economy/index.js). Step it once a frame.
    /// </summary>
    public sealed class CashTicker
    {
        public double RollSeconds = 0.9, PopupSeconds = 2.6, FadeSeconds = 0.6, FlashSeconds = 0.65;

        double from, to, rollT = 1, popupLeft, flashLeft;
        bool primed;

        /// <summary>The amount to draw now.</summary>
        public long Shown { get; private set; }
        /// <summary>The sum of the changes on the popup line (0 when it is gone).</summary>
        public long Delta { get; private set; }
        /// <summary>The popup's opacity, 0..1.</summary>
        public double DeltaAlpha => popupLeft <= 0 ? 0 : Math.Min(1, popupLeft / FadeSeconds);
        /// <summary>The counter's flash, 0..1 (1 at the change), and whether it was a gain.</summary>
        public double Flash => flashLeft <= 0 ? 0 : flashLeft / FlashSeconds;
        public bool FlashGain { get; private set; }
        /// <summary>"+$115", or "" when no popup shows.</summary>
        public string DeltaText => popupLeft > 0 && Delta != 0 ? (Delta > 0 ? "+" : "-") + Wallet.Format(Math.Abs(Delta)) : "";
        public string ShownText => Wallet.Format(Shown);

        /// <summary>Advances by <paramref name="dt"/> seconds with the wallet holding <paramref name="cash"/>. The first call shows it at once.</summary>
        public void Step(double dt, long cash)
        {
            if (!primed) { primed = true; from = to = cash; Shown = cash; return; }
            if (cash != (long)to)
            {
                long change = cash - (long)to;
                from = Shown; to = cash; rollT = 0;
                Delta = popupLeft > 0 && Math.Sign(Delta) == Math.Sign(change) ? Delta + change : change;
                popupLeft = PopupSeconds;
                flashLeft = FlashSeconds;
                FlashGain = change > 0;
                // The frame of the change already shows the flash and the popup; the roll starts with the next step.
                return;
            }
            if (!(dt > 0)) return;
            if (rollT < 1)
            {
                rollT = Math.Min(1, rollT + dt / RollSeconds);
                double e = 1 - (1 - rollT) * (1 - rollT) * (1 - rollT); // ease out
                Shown = rollT >= 1 ? (long)to : (long)Math.Round(from + (to - from) * e);
            }
            if (popupLeft > 0) { popupLeft -= dt; if (popupLeft <= 0) { popupLeft = 0; Delta = 0; } }
            if (flashLeft > 0) flashLeft = Math.Max(0, flashLeft - dt);
        }
    }
}
