using System;
using System.Collections.Generic;

namespace GameSystems.Saves
{
    /// <summary>
    /// First-run tips, each shown once per save: the host says every frame which tips its situation calls for (in priority
    /// order) and whether tips must keep quiet (a menu, a cutscene, a busy moment); this picks one, shows it for
    /// <see cref="ShowSeconds"/> with a fade, leaves <see cref="GapSeconds"/> of quiet before the next, and marks it in the
    /// save's <see cref="SaveGame.Flags"/> ("tip." + id) the moment it shows, so a save made while it is up keeps it seen. A tip
    /// the player has already acted on (<see cref="Done"/>) is marked without showing. The player may dismiss the one showing.
    /// Engine-free: time is the host's play time in seconds, frozen while it is paused.
    /// </summary>
    public sealed class FirstRunTips
    {
        public const string Prefix = "tip.";

        /// <summary>How long a tip stays up (s), its fade in and out (s), the quiet after one (s), and the quiet at the start of
        /// play before the first (s).</summary>
        public double ShowSeconds = 9, FadeSeconds = 0.35, GapSeconds = 12, FirstAfterSeconds = 3;

        /// <summary>Off: nothing shows and nothing is marked (automated runs).</summary>
        public bool Enabled = true;

        ISet<string> flags;
        double left, gap;

        /// <summary>The tip showing (its id), or null.</summary>
        public string Current { get; private set; }

        /// <summary>The current tip's opacity, 0..1 (fade in and out; 0 while quiet).</summary>
        public double Alpha { get; private set; }

        /// <summary>Tips shown in this run (for the host's log and tests).</summary>
        public int Shown { get; private set; }

        /// <param name="flags">The live save's marks (<see cref="SaveGame.Flags"/>, or the host's copy of them).</param>
        public FirstRunTips(ISet<string> flags)
        {
            this.flags = flags ?? throw new ArgumentNullException(nameof(flags));
            gap = FirstAfterSeconds;
        }

        /// <summary>A loaded save brings its own marks: anything showing goes, and the start-of-play quiet runs again.</summary>
        public void Use(ISet<string> marks)
        {
            flags = marks ?? throw new ArgumentNullException(nameof(marks));
            Current = null; Alpha = 0; left = 0; gap = FirstAfterSeconds;
        }

        public static string Flag(string id) => Prefix + id;

        public bool Seen(string id) => flags.Contains(Flag(id));

        /// <summary>The player did what tip <paramref name="id"/> teaches: it is marked, and taken down if it is showing.</summary>
        public void Done(string id)
        {
            if (!Enabled || string.IsNullOrEmpty(id)) return;
            flags.Add(Flag(id));
            if (Current == id) Hide();
        }

        /// <summary>The player dismissed the tip showing (it stays marked).</summary>
        public bool Dismiss()
        {
            if (Current == null) return false;
            Hide();
            return true;
        }

        void Hide()
        {
            Current = null; Alpha = 0; left = 0; gap = GapSeconds;
        }

        /// <summary>
        /// One frame. <paramref name="dt"/>: play seconds since the last call (0 while paused). <paramref name="quiet"/>: no tip
        /// may show now (the one up waits, hidden, and its time stands still). <paramref name="wanted"/>: the tips the moment
        /// calls for, the first unseen one wins. Returns the tip showing, or null.
        /// </summary>
        public string Tick(double dt, bool quiet, IReadOnlyList<string> wanted)
        {
            if (!Enabled) { Current = null; Alpha = 0; return null; }
            if (dt < 0 || double.IsNaN(dt)) dt = 0;
            if (quiet) { Alpha = 0; return Current; }
            if (Current != null)
            {
                left -= dt;
                if (left <= 0) { Hide(); return null; }
                double shown = ShowSeconds - left;
                Alpha = Math.Max(0, Math.Min(1, Math.Min(shown, left) / Math.Max(1e-6, FadeSeconds)));
                return Current;
            }
            if (gap > 0) { gap -= dt; return null; }
            if (wanted == null) return null;
            foreach (string id in wanted)
            {
                if (string.IsNullOrEmpty(id) || Seen(id)) continue;
                flags.Add(Flag(id));
                Current = id; left = ShowSeconds; Alpha = 0; Shown++;
                return Current;
            }
            return null;
        }
    }
}
