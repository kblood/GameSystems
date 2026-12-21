using System;

namespace GameSystems.Bindings
{
    /// <summary>The two sides a game action is bound on: keyboard and mouse, and the gamepad.</summary>
    public enum BindingSide
    {
        Keys = 0,
        Pad = 1,
    }

    /// <summary>
    /// What a binding presses: one control, or a modifier held and then a control ("Shift+F", "LeftShoulder+West"). The names are
    /// the host's own (OpenCity: Input System key names such as "F", "Shift", "Mouse.Left"; gamepad button names such as "West",
    /// "LeftShoulder"); the kit only compares them. A name never holds '+'. <see cref="None"/> is unbound.
    /// </summary>
    public readonly struct Chord : IEquatable<Chord>
    {
        public static readonly Chord None = default;

        /// <summary>The control pressed ("" or null: unbound).</summary>
        public readonly string Control;
        /// <summary>The control held while it is pressed ("" or null: none).</summary>
        public readonly string Modifier;

        public Chord(string control, string modifier = null)
        {
            Control = string.IsNullOrWhiteSpace(control) ? null : control.Trim();
            Modifier = Control == null || string.IsNullOrWhiteSpace(modifier) ? null : modifier.Trim();
            if (Modifier != null && Modifier == Control) Modifier = null;
        }

        public bool IsNone => Control == null;
        public bool HasModifier => Modifier != null;

        /// <summary>"Shift+F" to (F, Shift), "F" to (F), "" to <see cref="None"/>; spaces round the '+' are allowed.</summary>
        public static Chord Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return None;
            int plus = text.LastIndexOf('+');
            if (plus < 0) return new Chord(text);
            string control = text.Substring(plus + 1), modifier = text.Substring(0, plus);
            if (string.IsNullOrWhiteSpace(control)) throw new FormatException($"'{text}' has no control after its '+'");
            if (modifier.IndexOf('+') >= 0) throw new FormatException($"'{text}' has more than one modifier");
            return new Chord(control, modifier);
        }

        /// <summary>Whether <paramref name="control"/> is this chord's control or its modifier.</summary>
        public bool Uses(string control) => control != null && (control == Control || control == Modifier);

        public bool Equals(Chord other) => string.Equals(Control, other.Control, StringComparison.Ordinal) && string.Equals(Modifier, other.Modifier, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is Chord c && Equals(c);
        public override int GetHashCode() => ((Control?.GetHashCode() ?? 0) * 397) ^ (Modifier?.GetHashCode() ?? 0);
        public static bool operator ==(Chord a, Chord b) => a.Equals(b);
        public static bool operator !=(Chord a, Chord b) => !a.Equals(b);

        /// <summary>The form <see cref="Parse"/> reads ("" when unbound).</summary>
        public override string ToString() => IsNone ? "" : HasModifier ? Modifier + "+" + Control : Control;
    }
}
