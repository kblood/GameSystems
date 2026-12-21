using System;
using System.Collections.Generic;

namespace GameSystems.Bindings
{
    /// <summary>
    /// One thing the player does (get in, fire, quick-save) and where it applies: its contexts ("foot", "car"; <see
    /// cref="BindingSet.Global"/> applies everywhere), its default chord on each side, whether a side is fixed (shown, never
    /// rebound), a fixed alternate per side (the arrows beside W A S D) and the actions whose chords may meet its fixed alternate on
    /// purpose (the host gives one of them the press by a rule of its own, as a mission ring takes the d-pad's right from the gun);
    /// two bound chords never share.
    /// </summary>
    public sealed class BindingAction
    {
        public readonly string Id;
        /// <summary>What the controls page calls it ("Get in or out").</summary>
        public readonly string Name;
        public readonly string[] Contexts;
        readonly Chord[] defaults = new Chord[2], alternates = new Chord[2];
        readonly bool[] fixedSide = new bool[2];
        readonly string[] shares;

        public BindingAction(string id, string name, string[] contexts, Chord keys, Chord pad, bool keysFixed = false, bool padFixed = false,
            Chord keysAlternate = default, Chord padAlternate = default, string[] shares = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("an action needs an id", nameof(id));
            if (contexts == null || contexts.Length == 0) throw new ArgumentException($"action {id} has no context", nameof(contexts));
            Id = id;
            Name = string.IsNullOrWhiteSpace(name) ? id : name;
            Contexts = (string[])contexts.Clone();
            defaults[0] = keys; defaults[1] = pad;
            fixedSide[0] = keysFixed; fixedSide[1] = padFixed;
            alternates[0] = keysAlternate; alternates[1] = padAlternate;
            this.shares = shares != null ? (string[])shares.Clone() : Array.Empty<string>();
        }

        public Chord Default(BindingSide side) => defaults[(int)side];
        /// <summary>A side the player cannot rebind (it is shown as it is).</summary>
        public bool IsFixed(BindingSide side) => fixedSide[(int)side];
        /// <summary>A second chord that always works besides the bound one (<see cref="Chord.None"/>: none).</summary>
        public Chord Alternate(BindingSide side) => alternates[(int)side];
        public IReadOnlyList<string> Shares => shares;

        /// <summary>Whether the action applies in <paramref name="context"/> (null: anywhere it applies).</summary>
        public bool In(string context) => context == null || Array.IndexOf(Contexts, BindingSet.Global) >= 0 || Array.IndexOf(Contexts, context) >= 0;

        public override string ToString() => Id;
    }

    /// <summary>Two actions bound to the same chord on a side in a context they share (the controls page flags it).</summary>
    public readonly struct BindingConflict
    {
        public readonly string A, B;
        public readonly BindingSide Side;
        public readonly Chord Chord;

        public BindingConflict(string a, string b, BindingSide side, Chord chord) { A = a; B = b; Side = side; Chord = chord; }

        public override string ToString() => $"{Side} {Chord}: {A} and {B}";
    }

    /// <summary>
    /// The game's actions with the player's bindings over their defaults: rebinding, reset, conflicts, the chord rules (a plain
    /// press yields to a chord of the same control whose modifier is held; a control that is some chord's modifier taps on its
    /// release) and the player's overrides as JSON for a settings file. Engine-free; the host reads the devices.
    /// </summary>
    public sealed class BindingSet
    {
        /// <summary>The context of an action that applies everywhere (pause, map, quick-save).</summary>
        public const string Global = "global";
        public const string OverridesSchema = "gamesystems.bindings.v1";

        readonly List<BindingAction> actions = new List<BindingAction>();
        readonly Dictionary<string, BindingAction> byId = new Dictionary<string, BindingAction>(StringComparer.Ordinal);
        readonly Dictionary<string, Chord>[] overrides = { new Dictionary<string, Chord>(StringComparer.Ordinal), new Dictionary<string, Chord>(StringComparer.Ordinal) };

        /// <summary>Counts changes (a page or a prompt sees one it missed).</summary>
        public int Version { get; private set; }
        /// <summary>A binding changed.</summary>
        public event Action Changed;

        public BindingSet(IEnumerable<BindingAction> list)
        {
            if (list == null) throw new ArgumentNullException(nameof(list));
            foreach (var a in list)
            {
                if (a == null) throw new ArgumentException("a null action");
                if (byId.ContainsKey(a.Id)) throw new ArgumentException($"two actions are called {a.Id}");
                byId.Add(a.Id, a);
                actions.Add(a);
            }
            foreach (var a in actions)
                foreach (string s in a.Shares)
                    if (!byId.ContainsKey(s)) throw new ArgumentException($"action {a.Id} shares with {s}, which is no action");
        }

        public IReadOnlyList<BindingAction> Actions => actions;

        public BindingAction Find(string id) => id != null && byId.TryGetValue(id, out var a) ? a : null;

        /// <summary>The chord bound (the player's, else the default); <see cref="Chord.None"/> for an unknown id.</summary>
        public Chord Get(string id, BindingSide side)
        {
            var a = Find(id);
            if (a == null) return Chord.None;
            return overrides[(int)side].TryGetValue(id, out var c) ? c : a.Default(side);
        }

        public bool IsDefault(string id, BindingSide side) => !overrides[(int)side].ContainsKey(id ?? "");

        /// <summary>Whether any binding differs from its default.</summary>
        public bool AnyChanged => overrides[0].Count > 0 || overrides[1].Count > 0;

        /// <summary>Binds <paramref name="id"/>'s <paramref name="side"/> to <paramref name="chord"/> (None: unbound). False for an
        /// unknown id or a fixed side. Its default again drops the override.</summary>
        public bool Set(string id, BindingSide side, Chord chord)
        {
            var a = Find(id);
            if (a == null || a.IsFixed(side)) return false;
            var map = overrides[(int)side];
            bool had = map.TryGetValue(id, out var was);
            if (chord == a.Default(side))
            {
                if (!had) return true;
                map.Remove(id);
            }
            else
            {
                if (had && was == chord) return true;
                map[id] = chord;
            }
            Bump();
            return true;
        }

        /// <summary>One side of one action back to its default.</summary>
        public void Reset(string id, BindingSide side)
        {
            if (overrides[(int)side].Remove(id ?? "")) Bump();
        }

        /// <summary>Every binding back to its default.</summary>
        public void ResetAll()
        {
            if (!AnyChanged) return;
            overrides[0].Clear();
            overrides[1].Clear();
            Bump();
        }

        void Bump()
        {
            Version++;
            Changed?.Invoke();
        }

        /// <summary>Whether two context lists meet (<see cref="Global"/> meets every context).</summary>
        public static bool Overlap(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            foreach (string x in a)
            {
                if (x == Global) return true;
                foreach (string y in b)
                    if (y == Global || x == y) return true;
            }
            return false;
        }

        /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> may share a chord (either names the other).</summary>
        public bool MayShare(string a, string b)
        {
            var x = Find(a);
            var y = Find(b);
            if (x == null || y == null) return false;
            foreach (string s in x.Shares) if (s == b) return true;
            foreach (string s in y.Shares) if (s == a) return true;
            return false;
        }

        /// <summary>The chords that work for an action on a side: the bound one and the fixed alternate (each None when absent).</summary>
        public void Chords(string id, BindingSide side, out Chord bound, out Chord alternate)
        {
            bound = Get(id, side);
            var a = Find(id);
            alternate = a != null ? a.Alternate(side) : Chord.None;
        }

        /// <summary>Every pair of actions with the same chord (bound or alternate) on a side in a context they share, but for a
        /// declared share's fixed alternate; each pair once, in the order of the actions.</summary>
        public List<BindingConflict> Conflicts()
        {
            var found = new List<BindingConflict>();
            for (int side = 0; side < 2; side++)
                for (int i = 0; i < actions.Count; i++)
                    for (int j = i + 1; j < actions.Count; j++)
                        if (Clash(actions[i], actions[j], (BindingSide)side, out var chord))
                            found.Add(new BindingConflict(actions[i].Id, actions[j].Id, (BindingSide)side, chord));
            return found;
        }

        /// <summary>The actions whose chord on <paramref name="side"/> clashes with <paramref name="id"/>'s.</summary>
        public List<string> ConflictsOf(string id, BindingSide side)
        {
            var list = new List<string>();
            var a = Find(id);
            if (a == null) return list;
            foreach (var b in actions)
                if (b != a && Clash(a, b, side, out _)) list.Add(b.Id);
            return list;
        }

        bool Clash(BindingAction a, BindingAction b, BindingSide side, out Chord chord)
        {
            chord = Chord.None;
            if (!Overlap(a.Contexts, b.Contexts)) return false;
            bool share = MayShare(a.Id, b.Id);
            Chords(a.Id, side, out var a1, out var a2);
            Chords(b.Id, side, out var b1, out var b2);
            if (Same(a1, b1, b2, a2, b2, share, out chord)) return true;
            return Same(a2, b1, b2, a2, b2, share, out chord);
        }

        // x matches b1 or b2; a declared share only covers a match on a fixed alternate (the mission's plain d-pad right beside
        // the gun's), never two bound chords (gun-next rebound to the mission's LB + d-pad right is a clash).
        static bool Same(Chord x, Chord b1, Chord b2, Chord aAlt, Chord bAlt, bool share, out Chord chord)
        {
            chord = Chord.None;
            if (x.IsNone || x != b1 && x != b2) return false;
            if (share && (x == aAlt || x == bAlt)) return false;
            chord = x;
            return true;
        }

        /// <summary>
        /// The chord rule for a plain press: whether a press of <paramref name="plain"/>'s control in <paramref name="context"/>
        /// belongs to another action's chord of the same control whose modifier <paramref name="held"/> says is down (Shift+F
        /// rides, so F alone does not get in while Shift is held). A chord with a modifier never yields.
        /// </summary>
        public bool Yields(Chord plain, BindingSide side, string context, Func<string, bool> held)
        {
            if (plain.IsNone || plain.HasModifier || held == null) return false;
            foreach (var m in ModifierIndex(side))
                if (m.Chord.Control == plain.Control && m.Action.In(context) && held(m.Chord.Modifier)) return true;
            return false;
        }

        /// <summary>Whether <paramref name="control"/> is the modifier of a chord of an action in <paramref name="context"/>: a plain
        /// tap on it then counts on its release, and only when no chord used it meanwhile (LB shifts a bike down on release, so
        /// LB + d-pad up quick-saves without a gear change).</summary>
        public bool IsModifier(string control, BindingSide side, string context)
        {
            if (control == null) return false;
            foreach (var m in ModifierIndex(side))
                if (m.Chord.Modifier == control && m.Action.In(context)) return true;
            return false;
        }

        readonly struct ModifierUse
        {
            public readonly BindingAction Action;
            public readonly Chord Chord;
            public ModifierUse(BindingAction action, Chord chord) { Action = action; Chord = chord; }
        }

        readonly List<ModifierUse>[] modifierIndex = { new List<ModifierUse>(), new List<ModifierUse>() };
        int modifierIndexVersion = -1;

        // The chords with a modifier (bound and alternate) and their actions, rebuilt on a change: a host asks Yields and
        // IsModifier on every read, so they walk these few instead of every action.
        List<ModifierUse> ModifierIndex(BindingSide side)
        {
            if (modifierIndexVersion != Version)
            {
                for (int s = 0; s < 2; s++)
                {
                    var list = modifierIndex[s];
                    list.Clear();
                    foreach (var a in actions)
                    {
                        Chords(a.Id, (BindingSide)s, out var c1, out var c2);
                        if (c1.HasModifier) list.Add(new ModifierUse(a, c1));
                        if (c2.HasModifier) list.Add(new ModifierUse(a, c2));
                    }
                }
                modifierIndexVersion = Version;
            }
            return modifierIndex[(int)side];
        }

        /// <summary>Every chord with a modifier on a side (bound and alternate), for a host that marks the modifiers a chord used.</summary>
        public List<Chord> ModifierChords(BindingSide side)
        {
            var list = new List<Chord>();
            foreach (var a in actions)
            {
                Chords(a.Id, side, out var c1, out var c2);
                if (c1.HasModifier && !list.Contains(c1)) list.Add(c1);
                if (c2.HasModifier && !list.Contains(c2)) list.Add(c2);
            }
            return list;
        }

        /// <summary>The player's overrides as a JSON tree (<c>{"schema", "keys": {id: chord}, "pad": {...}}</c>; "" is unbound) for
        /// a settings file.</summary>
        public Dictionary<string, object> OverridesTree()
        {
            var tree = new Dictionary<string, object> { ["schema"] = OverridesSchema };
            string[] names = { "keys", "pad" };
            for (int side = 0; side < 2; side++)
            {
                var map = new Dictionary<string, object>();
                foreach (var a in actions)
                    if (overrides[side].TryGetValue(a.Id, out var c)) map[a.Id] = c.ToString();
                tree[names[side]] = map;
            }
            return tree;
        }

        /// <summary>
        /// The overrides of a settings file over the defaults (all of them reset first). Never throws: another schema, an unknown
        /// action, a fixed side or a bad chord is skipped and named in <paramref name="problems"/>. Returns the bindings taken.
        /// </summary>
        public int ReadOverrides(object tree, List<string> problems = null)
        {
            overrides[0].Clear();
            overrides[1].Clear();
            int taken = 0;
            try
            {
                if (!(tree is Dictionary<string, object> root)) { problems?.Add("the controls are not a JSON object"); return 0; }
                if (!(root.TryGetValue("schema", out object schema) && schema as string == OverridesSchema)) { problems?.Add($"the controls are not {OverridesSchema}"); return 0; }
                string[] names = { "keys", "pad" };
                for (int side = 0; side < 2; side++)
                {
                    if (!root.TryGetValue(names[side], out object m)) continue;
                    if (!(m is Dictionary<string, object> map)) { problems?.Add($"{names[side]} is not an object"); continue; }
                    foreach (var kv in map)
                    {
                        var a = Find(kv.Key);
                        if (a == null) { problems?.Add($"{names[side]}: no action {kv.Key}"); continue; }
                        if (a.IsFixed((BindingSide)side)) { problems?.Add($"{names[side]}: {kv.Key} is fixed"); continue; }
                        if (!(kv.Value is string text)) { problems?.Add($"{names[side]}: {kv.Key} is not a string"); continue; }
                        Chord c;
                        try { c = Chord.Parse(text); }
                        catch (FormatException e) { problems?.Add($"{names[side]}: {kv.Key}: {e.Message}"); continue; }
                        if (c == a.Default((BindingSide)side)) continue;
                        overrides[side][a.Id] = c;
                        taken++;
                    }
                }
                return taken;
            }
            finally
            {
                Bump();
            }
        }
    }
}
