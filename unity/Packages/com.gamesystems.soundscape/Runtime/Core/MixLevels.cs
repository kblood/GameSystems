using System;
using System.Collections.Generic;

namespace GameSystems.Soundscape
{
    /// <summary>
    /// The player's mix: a level per bus and one mute switch. <see cref="Effective"/> is what reaches a bus (0 while muted, the
    /// master included); <see cref="Decibels"/> is that as a mixer group's volume. A host keeps it in its settings store through
    /// <see cref="Load"/> / <see cref="Save"/> with its own key prefix. Changes raise <see cref="Changed"/> with the bus
    /// (null for the mute switch).
    /// </summary>
    public sealed class MixLevels
    {
        readonly Dictionary<string, double> levels = new Dictionary<string, double>();

        public MixLevels()
        {
            foreach (string bus in MixBus.All) levels[bus] = MixBus.Default(bus);
        }

        /// <summary>A bus changed (its name), or the mute switch (null).</summary>
        public event Action<string> Changed;

        public bool Muted { get; private set; }

        /// <summary>The level set for a bus (linear 0..1), mute or not.</summary>
        public double Level(string bus) => levels.TryGetValue(bus, out double v) ? v : throw new ArgumentException("no bus " + bus, nameof(bus));

        /// <summary>What reaches the bus: 0 while muted, else its level.</summary>
        public double Effective(string bus) => Muted ? 0 : Level(bus);

        /// <summary>The bus's mixer volume (dB). Master is not multiplied in: the mixer nests the groups under it.</summary>
        public double Decibels(string bus) => MixBus.ToDecibels(Effective(bus));

        /// <summary>Sets a bus (clamped, rounded to 5 %). Returns the stored level.</summary>
        public double Set(string bus, double level)
        {
            double was = Level(bus), now = MixBus.Round(level);
            levels[bus] = now;
            if (now != was) Changed?.Invoke(bus);
            return now;
        }

        /// <summary>One settings step up (+1) or down (-1).</summary>
        public double Step(string bus, int direction) => Set(bus, Level(bus) + Math.Sign(direction) * MixBus.Step);

        public void SetMuted(bool muted)
        {
            if (Muted == muted) return;
            Muted = muted;
            Changed?.Invoke(null);
        }

        /// <summary>Back to the defaults, unmuted.</summary>
        public void Reset()
        {
            foreach (string bus in MixBus.All) Set(bus, MixBus.Default(bus));
            SetMuted(false);
        }

        /// <summary>The store key of a bus ("prefix.master"), and "prefix.muted" for the switch.</summary>
        public static string Key(string prefix, string bus) => prefix + "." + (bus ?? "muted").ToLowerInvariant();

        /// <summary>Reads every bus and the switch; a missing or unreadable value keeps the default.</summary>
        public void Load(string prefix, Func<string, double?> read)
        {
            if (read == null) return;
            foreach (string bus in MixBus.All)
            {
                double? v = read(Key(prefix, bus));
                if (v.HasValue && !double.IsNaN(v.Value)) Set(bus, v.Value);
            }
            double? m = read(Key(prefix, null));
            if (m.HasValue) SetMuted(m.Value >= 0.5);
        }

        /// <summary>Writes every bus and the switch (1 muted, 0 not).</summary>
        public void Save(string prefix, Action<string, double> write)
        {
            if (write == null) return;
            foreach (string bus in MixBus.All) write(Key(prefix, bus), Level(bus));
            write(Key(prefix, null), Muted ? 1 : 0);
        }
    }
}
