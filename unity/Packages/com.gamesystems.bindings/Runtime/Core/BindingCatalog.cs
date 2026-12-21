using System;
using System.Collections.Generic;
using System.Text;

namespace GameSystems.Bindings
{
    /// <summary>
    /// A game's actions and the names its controls are shown by, read from a JSON tree (the parsed shape of
    /// <c>{"actions": [...], "names": {"keys": {...}, "pad": {...}}}</c>; any other keys of the object are the host's). An action
    /// is <c>{"id", "name", "contexts": [...], "keys": "Shift+F", "pad": "West"}</c> with optional <c>keysFixed</c>, <c>padFixed</c>,
    /// <c>keysAlt</c>, <c>padAlt</c> and <c>shares</c>. Strict: a bad shape is a <see cref="FormatException"/> (it is shipped data).
    /// </summary>
    public sealed class BindingCatalog
    {
        public BindingSet Set { get; }
        readonly Dictionary<string, string>[] names;

        BindingCatalog(BindingSet set, Dictionary<string, string> keys, Dictionary<string, string> pad)
        {
            Set = set;
            names = new[] { keys, pad };
        }

        /// <summary>The display names of a side's controls ("Mouse.Left": "left mouse", "West": "X").</summary>
        public IReadOnlyDictionary<string, string> Names(BindingSide side) => names[(int)side];

        public static BindingCatalog Parse(object tree)
        {
            if (!(tree is Dictionary<string, object> root)) throw new FormatException("the bindings are not a JSON object");
            if (!(root.TryGetValue("actions", out object a) && a is List<object> list)) throw new FormatException("the bindings have no actions");
            var actions = new List<BindingAction>();
            foreach (object item in list)
            {
                if (!(item is Dictionary<string, object> o)) throw new FormatException("an action is not an object");
                string id = Str(o, "id");
                if (string.IsNullOrWhiteSpace(id)) throw new FormatException("an action has no id");
                if (!(o.TryGetValue("contexts", out object c) && c is List<object> cl && cl.Count > 0)) throw new FormatException($"action {id} has no contexts");
                var contexts = new List<string>();
                foreach (object x in cl) contexts.Add(x as string ?? throw new FormatException($"action {id}: a context is not a string"));
                var shares = new List<string>();
                if (o.TryGetValue("shares", out object s))
                {
                    if (!(s is List<object> sl)) throw new FormatException($"action {id}: shares is not a list");
                    foreach (object x in sl) shares.Add(x as string ?? throw new FormatException($"action {id}: a share is not a string"));
                }
                try
                {
                    actions.Add(new BindingAction(id, Str(o, "name"), contexts.ToArray(), Chord.Parse(Str(o, "keys")), Chord.Parse(Str(o, "pad")),
                        Bool(o, "keysFixed"), Bool(o, "padFixed"), Chord.Parse(Str(o, "keysAlt")), Chord.Parse(Str(o, "padAlt")), shares.ToArray()));
                }
                catch (ArgumentException e) { throw new FormatException(e.Message); }
            }
            BindingSet set;
            try { set = new BindingSet(actions); }
            catch (ArgumentException e) { throw new FormatException(e.Message); }
            var keys = new Dictionary<string, string>(StringComparer.Ordinal);
            var pad = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root.TryGetValue("names", out object n))
            {
                if (!(n is Dictionary<string, object> nm)) throw new FormatException("names is not an object");
                Names(nm, "keys", keys);
                Names(nm, "pad", pad);
            }
            return new BindingCatalog(set, keys, pad);
        }

        static void Names(Dictionary<string, object> nm, string side, Dictionary<string, string> into)
        {
            if (!nm.TryGetValue(side, out object v)) return;
            if (!(v is Dictionary<string, object> map)) throw new FormatException($"names.{side} is not an object");
            foreach (var kv in map) into[kv.Key] = kv.Value as string ?? throw new FormatException($"names.{side}.{kv.Key} is not a string");
        }

        static string Str(Dictionary<string, object> o, string key)
        {
            if (!o.TryGetValue(key, out object v) || v == null) return null;
            return v as string ?? throw new FormatException($"{key} is not a string");
        }

        static bool Bool(Dictionary<string, object> o, string key) => o.TryGetValue(key, out object v) && v is bool b && b;
    }

    /// <summary>
    /// Chords shown to the player and text that names them: "Shift+F" on the keys side, "LB + X" on the pad's, and templates where
    /// <c>{enter}</c> stands for the keys bound to the action "enter" and <c>{pad:enter}</c> for its pad button.
    /// </summary>
    public static class BindingText
    {
        public const string KeysJoin = "+", PadJoin = " + ";

        /// <summary>A control's name: the table's, else <paramref name="fallback"/>'s, else the control itself.</summary>
        public static string Name(string control, IReadOnlyDictionary<string, string> names, Func<string, string> fallback = null)
        {
            if (control == null) return "";
            if (names != null && names.TryGetValue(control, out string n)) return n;
            return fallback?.Invoke(control) ?? control;
        }

        /// <summary>"Shift+F" / "LB + X"; "" when unbound.</summary>
        public static string Label(Chord chord, BindingSide side, IReadOnlyDictionary<string, string> names, Func<string, string> fallback = null)
        {
            if (chord.IsNone) return "";
            string control = Name(chord.Control, names, fallback);
            if (!chord.HasModifier) return control;
            return Name(chord.Modifier, names, fallback) + (side == BindingSide.Pad ? PadJoin : KeysJoin) + control;
        }

        /// <summary>The ids a template names, with the side of each.</summary>
        public static List<(string Id, BindingSide Side)> Ids(string template)
        {
            var list = new List<(string, BindingSide)>();
            if (string.IsNullOrEmpty(template)) return list;
            for (int i = 0; i < template.Length; i++)
            {
                if (template[i] != '{') continue;
                int end = template.IndexOf('}', i + 1);
                if (end < 0) break;
                string inner = template.Substring(i + 1, end - i - 1);
                if (inner.StartsWith("pad:", StringComparison.Ordinal)) list.Add((inner.Substring(4), BindingSide.Pad));
                else list.Add((inner, BindingSide.Keys));
                i = end;
            }
            return list;
        }

        /// <summary>The template with each <c>{id}</c> and <c>{pad:id}</c> replaced by <paramref name="label"/>'s text.</summary>
        public static string Render(string template, Func<string, BindingSide, string> label)
        {
            if (string.IsNullOrEmpty(template) || template.IndexOf('{') < 0) return template ?? "";
            var sb = new StringBuilder(template.Length + 16);
            for (int i = 0; i < template.Length; i++)
            {
                char ch = template[i];
                int end = ch == '{' ? template.IndexOf('}', i + 1) : -1;
                if (end < 0) { sb.Append(ch); continue; }
                string inner = template.Substring(i + 1, end - i - 1);
                bool pad = inner.StartsWith("pad:", StringComparison.Ordinal);
                sb.Append(label(pad ? inner.Substring(4) : inner, pad ? BindingSide.Pad : BindingSide.Keys));
                i = end;
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// "Press a key": the chord the player presses for a binding, from the controls going down and up. A modifier held when
    /// another control goes down makes a chord ("Shift+F", "LB + X"); a modifier let go alone is bound by itself (Shift to
    /// sprint); a control in <c>cancel</c> stops without a chord (Esc, Start). Engine-free; the host feeds it the device events.
    /// </summary>
    public sealed class ChordCapture
    {
        readonly HashSet<string> modifiers, cancel;
        string held;

        public bool Done { get; private set; }
        public bool Cancelled { get; private set; }
        public Chord Result { get; private set; }

        public ChordCapture(IEnumerable<string> modifiers, IEnumerable<string> cancel)
        {
            this.modifiers = new HashSet<string>(modifiers ?? Array.Empty<string>(), StringComparer.Ordinal);
            this.cancel = new HashSet<string>(cancel ?? Array.Empty<string>(), StringComparer.Ordinal);
        }

        /// <summary>The modifier held so far (null: none).</summary>
        public string Holding => held;

        public void Down(string control)
        {
            if (Done || string.IsNullOrEmpty(control)) return;
            if (cancel.Contains(control)) { Cancelled = true; Done = true; return; }
            if (held == null && modifiers.Contains(control)) { held = control; return; }
            if (control == held) return;
            Result = new Chord(control, held);
            Done = true;
        }

        public void Up(string control)
        {
            if (Done || control == null || control != held) return;
            Result = new Chord(control);
            Done = true;
        }
    }
}
