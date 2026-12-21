using System;
using GameSystems.HitReact;

namespace GameSystems.Melee
{
    /// <summary>What a move is: a blow at someone standing, a finisher on someone who cannot defend, or a sidestep.</summary>
    public enum MoveKind { Strike, Takedown, Dodge }

    /// <summary>Whom a takedown works on: someone on the ground, someone unaware of the attacker with their back to them.</summary>
    [Flags]
    public enum TakedownOn { None = 0, Downed = 1, UnawareFromBehind = 2 }

    /// <summary>
    /// One attack (or dodge) as data. Seconds, metres, health points, N s. The browser's MOVES (extensions/melee/controller.js)
    /// give when the contact window opens and closes; wind-up, active and recovery are the three parts of that timeline.
    /// Immutable: build a set once and share it between fighters.
    /// </summary>
    public sealed class MeleeMove
    {
        /// <summary>The move's name (jab, cross, hook, kick, whip, takedown, subdue, dodge): with the set's animation class it names the clip.</summary>
        public readonly string Id;
        public readonly MoveKind Kind;
        /// <summary>The contact (or, for a dodge, evade) window opens and closes at these seconds; the move ends at <see cref="Duration"/>.</summary>
        public readonly double Open, Close, Duration;
        /// <summary>Stamina taken when the move starts.</summary>
        public readonly double Cost;
        /// <summary>Farthest target (m, centre to centre) and the cosine of the half angle in front that the blow covers.</summary>
        public readonly double Reach, Arc;
        /// <summary>Health taken, the push (N s; <see cref="HitReaction"/> turns it into stagger and knock-downs) and the height of the contact (m).</summary>
        public readonly double Damage, Impulse, Height;
        public readonly TakedownOn On;
        /// <summary>A takedown of someone standing puts them down for this long (s); 0 leaves the reaction alone.</summary>
        public readonly double DownSeconds;

        public double WindUp => Open;
        public double Active => Close - Open;
        public double Recovery => Duration - Close;

        MeleeMove(string id, MoveKind kind, double open, double close, double duration, double cost, double reach, double arc,
            double damage, double impulse, double height, TakedownOn on, double downSeconds)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("a move needs an id", nameof(id));
            if (!(open >= 0 && close > open && duration >= close) || double.IsInfinity(duration))
                throw new ArgumentException($"{id}: want 0 <= open < close <= duration, got {open}, {close}, {duration}");
            if (!(cost >= 0 && reach >= 0 && damage >= 0 && impulse >= 0 && downSeconds >= 0)) throw new ArgumentException($"{id}: negative numbers");
            if (!(arc >= -1 && arc <= 1)) throw new ArgumentException($"{id}: arc is a cosine, got {arc}");
            if (kind == MoveKind.Takedown && on == TakedownOn.None) throw new ArgumentException($"{id}: a takedown needs a condition");
            Id = id; Kind = kind; Open = open; Close = close; Duration = duration; Cost = cost; Reach = reach; Arc = arc;
            Damage = damage; Impulse = impulse; Height = height; On = on; DownSeconds = downSeconds;
        }

        /// <summary>A blow given by its three phases (s).</summary>
        public static MeleeMove Strike(string id, double windUp, double active, double recovery, double cost, double reach, double arc,
            double damage, double impulse, double height) =>
            new MeleeMove(id, MoveKind.Strike, windUp, windUp + active, windUp + active + recovery, cost, reach, arc, damage, impulse, height, TakedownOn.None, 0);

        /// <summary>A blow given the browser's way: total duration, window open and close.</summary>
        public static MeleeMove Timed(string id, double duration, double open, double close, double cost, double reach, double arc,
            double damage, double impulse, double height) =>
            new MeleeMove(id, MoveKind.Strike, open, close, duration, cost, reach, arc, damage, impulse, height, TakedownOn.None, 0);

        public static MeleeMove Takedown(string id, double duration, double open, double close, double cost, double reach, double arc,
            double damage, double height, TakedownOn on, double downSeconds) =>
            new MeleeMove(id, MoveKind.Takedown, open, close, duration, cost, reach, arc, damage, 0, height, on, downSeconds);

        public static MeleeMove Dodge(string id, double duration, double open, double close, double cost) =>
            new MeleeMove(id, MoveKind.Dodge, open, close, duration, cost, 0, 0, 0, 0, 0, TakedownOn.None, 0);

        /// <summary>
        /// This blow with a tool in the hand: the browser's weaponMove (src/game/combat/melee.js: damage x (1 + 2 d), push x
        /// (1 + d / 2), reach + 0.8 r), and slower or quicker by the tool's speed (new here: the browser keeps the fists' timing,
        /// which <see cref="MeleeWeapon.Speed"/> 1 gives). Dodges and takedowns are unchanged.
        /// </summary>
        public MeleeMove With(MeleeWeapon w)
        {
            if (w == null || Kind != MoveKind.Strike) return this;
            return new MeleeMove(Id, Kind, Open / w.Speed, Close / w.Speed, Duration / w.Speed, Cost, Reach + 0.8 * w.Reach, Arc,
                Damage * (1 + 2 * w.Damage), Impulse * (1 + 0.5 * w.Damage), Height, On, DownSeconds);
        }

        public override string ToString() => Id;
    }

    /// <summary>
    /// A melee tool's scales: the damage, reach and speed of the weapon catalog's melee block (extensions/weapons/catalog.json).
    /// The swords there belong to a duelling game and are left out of <see cref="Street"/>.
    /// </summary>
    public sealed class MeleeWeapon
    {
        public readonly string Id;
        /// <summary>The catalog's animClass (bat, sword, knife): the host's clip family.</summary>
        public readonly string AnimClass;
        public readonly double Damage, Reach, Speed;
        /// <summary>Blunt or bladed: for the swing and impact sounds only.</summary>
        public readonly bool Blunt;

        public MeleeWeapon(string id, string animClass, double damage, double reach, double speed, bool blunt)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("a weapon needs an id", nameof(id));
            if (!(damage >= 0 && reach >= 0 && speed > 0)) throw new ArgumentException($"{id}: bad scales");
            Id = id; AnimClass = animClass; Damage = damage; Reach = reach; Speed = speed; Blunt = blunt;
        }

        public static readonly MeleeWeapon Bat = new MeleeWeapon("bat", "bat", 1.35, 0.55, 0.85, true);
        public static readonly MeleeWeapon Crowbar = new MeleeWeapon("crowbar", "sword", 1.3, 0.35, 0.9, true);
        public static readonly MeleeWeapon Pipe = new MeleeWeapon("pipe", "bat", 1.2, 0.32, 0.95, true);
        public static readonly MeleeWeapon Knife = new MeleeWeapon("shear", "knife", 1.05, 0.05, 1.4, false);

        public static readonly System.Collections.Generic.IReadOnlyList<MeleeWeapon> Street = new[] { Bat, Crowbar, Pipe, Knife };
    }

    /// <summary>What a fighter can do with what is in their hands. Built once per weapon and shared; a press only looks moves up.</summary>
    public sealed class MoveSet
    {
        /// <summary>The clip family ("fists", a weapon's animClass, "firearm").</summary>
        public readonly string AnimClass;
        public readonly MeleeWeapon Weapon;
        readonly MeleeMove[] light;
        /// <summary>The heavy blow, the blow with a gun's butt, the sidestep; null when this set has none.</summary>
        public readonly MeleeMove Heavy, Butt, Dodge;
        /// <summary>The finisher on someone down, and the one on someone unaware from behind; null when this set has none.</summary>
        public readonly MeleeMove Takedown, Subdue;
        public readonly bool CanGuard;

        /// <param name="lightChain">The combo: each light press inside the window plays the next, then round again.</param>
        public MoveSet(string animClass, MeleeMove[] lightChain, MeleeMove heavy = null, MeleeMove butt = null, MeleeMove dodge = null,
            MeleeMove takedown = null, MeleeMove subdue = null, bool canGuard = true, MeleeWeapon weapon = null)
        {
            AnimClass = animClass ?? "fists";
            light = lightChain == null ? new MeleeMove[0] : (MeleeMove[])lightChain.Clone();
            foreach (var m in light) if (m == null || m.Kind != MoveKind.Strike) throw new ArgumentException("the light chain holds strikes", nameof(lightChain));
            Check(heavy, MoveKind.Strike, nameof(heavy));
            Check(butt, MoveKind.Strike, nameof(butt));
            Check(dodge, MoveKind.Dodge, nameof(dodge));
            Check(takedown, MoveKind.Takedown, nameof(takedown));
            Check(subdue, MoveKind.Takedown, nameof(subdue));
            Heavy = heavy; Butt = butt; Dodge = dodge; Takedown = takedown; Subdue = subdue; CanGuard = canGuard; Weapon = weapon;
        }

        static void Check(MeleeMove m, MoveKind kind, string name)
        {
            if (m != null && m.Kind != kind) throw new ArgumentException($"{m.Id} is not a {kind}", name);
        }

        public int LightCount => light.Length;
        public MeleeMove Light(int i) => light[i];

        // extensions/melee/controller.js MOVES
        public static readonly MeleeMove Jab = MeleeMove.Timed("jab", .42, .145, .218, 9, 1.24, .81, 11, 3.8, 1.30);
        public static readonly MeleeMove Cross = MeleeMove.Timed("cross", .52, .195, .282, 14, 1.32, .78, 16, 5.1, 1.28);
        public static readonly MeleeMove Hook = MeleeMove.Timed("hook", .64, .268, .36, 21, 1.19, .51, 22, 6.9, 1.36);
        public static readonly MeleeMove Kick = MeleeMove.Timed("kick", .81, .335, .437, 28, 1.58, .77, 25, 8.6, .95);
        public static readonly MeleeMove Whip = MeleeMove.Timed("whip", .59, .25, .334, 19, 1.21, .59, 20, 6.5, 1.27);
        public static readonly MeleeMove GroundTakedown = MeleeMove.Takedown("takedown", .94, .36, .44, 24, 1.16, .60, 16, .64, TakedownOn.Downed, 0);
        public static readonly MeleeMove Sidestep = MeleeMove.Dodge("dodge", .39, .035, .255, 16);
        /// <summary>New here: a hold from behind on someone unaware. No harm; they are out for a while.</summary>
        public static readonly MeleeMove Hold = MeleeMove.Takedown("subdue", 1.6, 1.0, 1.1, 24, 1.16, .60, 0, 1.35, TakedownOn.UnawareFromBehind, 12);

        /// <summary>Bare hands.</summary>
        public static readonly MoveSet Fists = new MoveSet("fists", new[] { Jab, Cross, Hook }, Kick, null, Sidestep, GroundTakedown, Hold);
        /// <summary>A gun in the hand: the butt and the sidestep; no guard, light presses fire the gun and never come here.</summary>
        public static readonly MoveSet Firearm = new MoveSet("firearm", null, null, Whip, Sidestep, null, null, false);

        // Swings of a tool's own (before With): slower than fists, across, back across, down. New here: the browser plays punches.
        static readonly MeleeMove Swing = MeleeMove.Timed("swing", .62, .24, .32, 16, 1.24, .45, 10, 6.0, 1.28);
        static readonly MeleeMove Back = MeleeMove.Timed("back", .60, .22, .30, 16, 1.24, .45, 10, 6.0, 1.28);
        static readonly MeleeMove Over = MeleeMove.Timed("over", .80, .32, .40, 22, 1.22, .75, 14, 8.0, 1.40);

        /// <summary>
        /// A bat or a bar swung as one: across, back, down from over the head; the kick, the guard, the sidestep and the takedowns stay
        /// (allocates: build once per weapon, or use <see cref="Bat"/> and <see cref="Crowbar"/>). <see cref="For"/> keeps the
        /// browser's rule of fists with a tool in them.
        /// </summary>
        public static MoveSet Swung(MeleeWeapon w)
        {
            if (w == null) return Fists;
            return new MoveSet(w.AnimClass, new[] { Swing.With(w), Back.With(w), Over.With(w) }, Kick, null, Sidestep, GroundTakedown, Hold, true, w);
        }

        public static readonly MoveSet Bat = Swung(MeleeWeapon.Bat), Crowbar = Swung(MeleeWeapon.Crowbar);

        /// <summary>The fists' moves scaled by a tool (allocates: build once per weapon). The kick is still a kick.</summary>
        public static MoveSet For(MeleeWeapon w)
        {
            if (w == null) return Fists;
            return new MoveSet(w.AnimClass, new[] { Jab.With(w), Cross.With(w), Hook.With(w) }, Kick, null, Sidestep, GroundTakedown, Hold, true, w);
        }
    }
}
