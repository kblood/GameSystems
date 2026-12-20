using System;

namespace GameSystems.Smashables
{
    /// <summary>The kinds of street furniture a car can hit.</summary>
    public enum SmashKind
    {
        Lamp,
        Hydrant,
        Bin,
        Bench,
        /// <summary>A small post sign (a street name, a parking plate): snaps over like a lamp, but light.</summary>
        Sign,
        /// <summary>Never breaks: the car crashes into it as into a wall.</summary>
        Bollard,
        /// <summary>A traffic signal pole: heavy, solid like a bollard.</summary>
        SignalPole,
    }

    /// <summary>What a prop does when it breaks loose.</summary>
    public enum SmashBehaviour
    {
        /// <summary>Snaps at the base and falls over, away from the car (a lamp post, a sign).</summary>
        Snap,
        /// <summary>Pops off its base, which then sprays water for a while (a hydrant).</summary>
        Pop,
        /// <summary>Tumbles away (a bin, a bench).</summary>
        Tumble,
        /// <summary>Never breaks.</summary>
        Solid,
    }

    /// <summary>
    /// One kind's numbers, from the JS kit's STREET_KINDS (extensions/smashables/index.js) where it has the kind.
    /// <see cref="KnockMps"/> is the approach speed at which a car breaks the prop loose (slower contact is an ordinary solid
    /// hit), <see cref="Loss"/> the share of the car's speed that breaking it costs, <see cref="Dent"/> the crumple delta-v per
    /// m/s of approach speed and <see cref="Damage"/> the body damage per m/s. The footprint is a capsule on the ground: a segment
    /// of half length <see cref="HalfLength"/> along the prop's yaw, widened by <see cref="Radius"/> (0 half length: a circle).
    /// </summary>
    public readonly struct KindSpec
    {
        public readonly SmashKind Kind;
        public readonly SmashBehaviour Behaviour;
        public readonly double MassKg, KnockMps, PersonKnockMps, Loss, Dent, Damage;
        public readonly double Radius, HalfLength, Height;
        /// <summary>The loose piece's shape: a box of these full sizes (m), its base on the ground.</summary>
        public readonly double PieceWidth, PieceHeight, PieceDepth;
        /// <summary>A popped piece's mass and the lift its body starts at (a hydrant's top), else the prop's.</summary>
        public readonly double PieceMassKg, Lift;

        public KindSpec(SmashKind kind, SmashBehaviour behaviour, double massKg, double knockMps, double personKnockMps, double loss, double dent,
            double damage, double radius, double halfLength, double height, double pieceWidth, double pieceHeight, double pieceDepth,
            double pieceMassKg, double lift)
        {
            Kind = kind; Behaviour = behaviour; MassKg = massKg; KnockMps = knockMps; PersonKnockMps = personKnockMps; Loss = loss; Dent = dent;
            Damage = damage; Radius = radius; HalfLength = halfLength; Height = height; PieceWidth = pieceWidth; PieceHeight = pieceHeight;
            PieceDepth = pieceDepth; PieceMassKg = pieceMassKg; Lift = lift;
        }

        public bool Solid => Behaviour == SmashBehaviour.Solid;
    }

    /// <summary>The kinds' numbers and their names (the browser's prop kinds: lamp, hydrant, bin, bench; signal for a signal pole).</summary>
    public static class SmashKinds
    {
        static readonly KindSpec[] specs =
        {
            // the JS lamp: snaps at 5 m/s, 150 kg, a 0.2 x 5.5 x 0.2 m box
            new KindSpec(SmashKind.Lamp, SmashBehaviour.Snap, 150, 5, double.PositiveInfinity, 0.14, 0.12, 0.0035, 0.11, 0, 5.5, 0.2, 5.5, 0.2, 150, 0),
            // the JS hydrant: pops at 4.5 m/s, 95 kg; its 38 kg top (r 0.17 x 0.45 m) flies, lifted 0.3 m
            new KindSpec(SmashKind.Hydrant, SmashBehaviour.Pop, 95, 4.5, double.PositiveInfinity, 0.1, 0.1, 0.0025, 0.23, 0, 0.75, 0.34, 0.62, 0.34, 38, 0.3),
            // the JS bin: tumbles at 0.8 m/s, 16 kg (r 0.29 x 0.9 m)
            new KindSpec(SmashKind.Bin, SmashBehaviour.Tumble, 16, 0.8, 1.1, 0.03, 0.035, 0, 0.3, 0, 0.93, 0.55, 0.96, 0.55, 16, 0),
            // the JS bench: tumbles at 1.5 m/s, 60 kg, 1.8 x 0.85 x 0.6 m
            new KindSpec(SmashKind.Bench, SmashBehaviour.Tumble, 60, 1.5, 4.6, 0.06, 0.06, 0, 0.3, 0.6, 0.85, 1.8, 0.85, 0.6, 60, 0),
            // not in the JS kit: a light post sign, between the fence and the bin
            new KindSpec(SmashKind.Sign, SmashBehaviour.Snap, 22, 2.5, double.PositiveInfinity, 0.04, 0.04, 0.0005, 0.08, 0, 2.4, 0.08, 2.4, 0.08, 22, 0),
            // the JS bollard: solid, 0.32 x 0.9 x 0.32 m
            new KindSpec(SmashKind.Bollard, SmashBehaviour.Solid, double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity, 0, 0, 0, 0.16, 0, 0.9, 0.32, 0.9, 0.32, 0, 0),
            // a signal pole (the browser's r 0.13 x 6.2 m pole with its arm): solid
            new KindSpec(SmashKind.SignalPole, SmashBehaviour.Solid, double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity, 0, 0, 0, 0.14, 0, 6.2, 0.28, 6.2, 0.28, 0, 0),
        };

        static readonly string[] names = { "lamp", "hydrant", "bin", "bench", "sign", "bollard", "signal" };

        public static int Count => specs.Length;

        public static KindSpec Of(SmashKind kind) => specs[(int)kind];

        public static string Name(SmashKind kind) => names[(int)kind];

        /// <summary>A kind by its name ("signal" or "signalpole" for a signal pole); false for anything else.</summary>
        public static bool TryParse(string name, out SmashKind kind)
        {
            kind = SmashKind.Lamp;
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Trim().ToLowerInvariant();
            if (n == "signalpole" || n == "signal-pole" || n == "pole") n = "signal";
            int i = Array.IndexOf(names, n);
            if (i < 0) return false;
            kind = (SmashKind)i;
            return true;
        }
    }
}
