using System;

namespace GameSystems.Smashables
{
    /// <summary>What breaking a prop costs the car that broke it.</summary>
    public readonly struct CarCost
    {
        /// <summary>Speed taken off the car along its travel (m/s).</summary>
        public readonly double SpeedLossMps;
        /// <summary>The crumple report's delta-v (m/s): the dent the prop leaves.</summary>
        public readonly double DentDeltaV;
        /// <summary>Body damage (health share, 0..1).</summary>
        public readonly double Damage;

        public CarCost(double speedLoss, double dent, double damage) { SpeedLossMps = speedLoss; DentDeltaV = dent; Damage = damage; }

        /// <summary>The JS kit reports a crumple only above 0.4 m/s of dent or with damage.</summary>
        public bool Crumples => DentDeltaV > 0.4 || Damage > 0;
    }

    /// <summary>A vehicle meeting a fallen piece (<see cref="SmashRules.BumpOf"/>): what the vehicle pays, the rider's knock and the piece's shove.</summary>
    public readonly struct Bump
    {
        /// <summary>The vehicle's speed loss (capped), scuff and damage.</summary>
        public readonly CarCost Cost;
        /// <summary>The uncapped speed change (m/s): what a two-wheeler's rider feels.</summary>
        public readonly double JoltMps;
        /// <summary>The speed (m/s) the piece is shoved on at, along the vehicle's travel.</summary>
        public readonly double PieceMps;

        public Bump(CarCost cost, double joltMps, double pieceMps) { Cost = cost; JoltMps = joltMps; PieceMps = pieceMps; }

        /// <summary>Did anything happen (a closing speed above <see cref="SmashRules.MinBumpMps"/>)?</summary>
        public bool Any => JoltMps > 0;
    }

    /// <summary>A loose piece's start: velocity (m/s) and spin (rad/s) in the host's frame, the frame the travel direction came in.</summary>
    public readonly struct Launch
    {
        public readonly double Vx, Vy, Vz, Wx, Wy, Wz;
        public Launch(double vx, double vy, double vz, double wx, double wy, double wz) { Vx = vx; Vy = vy; Vz = vz; Wx = wx; Wy = wy; Wz = wz; }
    }

    /// <summary>
    /// The rules of a smash, ported from the JS kit's release() (extensions/smashables/index.js): who breaks, what the car pays,
    /// how the piece flies, how long a hydrant sprays, when a loose piece has settled. Deterministic (no clock, no randomness: the
    /// sideways scatter comes from a hash of the prop's id).
    /// </summary>
    public static class SmashRules
    {
        /// <summary>The most speed one prop can take off a car (m/s).</summary>
        public const double MaxSpeedLoss = 3;
        /// <summary>The most body damage one prop can do.</summary>
        public const double MaxDamage = 0.12;
        /// <summary>Below this flat speed (m/s) the car pays nothing for a prop it pushed over.</summary>
        public const double MinPayingMps = 0.5;
        /// <summary>Seconds of travel looked ahead on top of the frame time, and the padding round the car (m).</summary>
        public const double Look = 0.04, Pad = 0.12;
        /// <summary>A prop released ahead of the car that the car never reaches in this time is whole again (s).</summary>
        public const double PendingSeconds = 0.6;
        /// <summary>A loose piece is put to rest where it is after this long (s), and when it has been this still for <see cref="SettleSeconds"/>.</summary>
        public const double MaxAwakeSeconds = 14, SettleSpeed = 0.16, SettleSpin = 0.5, SettleSeconds = 0.7;
        /// <summary>A hydrant sprays for 20 to 30 s.</summary>
        public const double JetMinSeconds = 20, JetMaxSeconds = 30;

        /// <summary>Does a car at <paramref name="speedMps"/> break a <paramref name="kind"/> loose? Never for a solid kind.</summary>
        public static bool Breaks(SmashKind kind, double speedMps)
        {
            var k = SmashKinds.Of(kind);
            return !k.Solid && speedMps >= k.KnockMps;
        }

        /// <summary>Does a person (running, kicking) at <paramref name="speedMps"/> knock a <paramref name="kind"/> over?</summary>
        public static bool PersonBreaks(SmashKind kind, double speedMps)
        {
            var k = SmashKinds.Of(kind);
            return !k.Solid && speedMps >= k.PersonKnockMps;
        }

        /// <summary>
        /// The speed a car brings into a prop it touches (JS reach()): its velocity along the line to the prop, at least half its flat
        /// speed (a graze still hits). (<paramref name="px"/>, <paramref name="pz"/>) is the prop less the car's centre.
        /// </summary>
        public static double Approach(double px, double pz, double vx, double vz)
        {
            double distance = Math.Sqrt(px * px + pz * pz);
            if (!(distance > 0)) distance = 1;
            double along = (vx * px + vz * pz) / distance;
            return Math.Max(along, 0.5 * Math.Sqrt(vx * vx + vz * vz));
        }

        /// <summary>What breaking a <paramref name="kind"/> at <paramref name="speedMps"/> (flat) costs the car (JS: dv = min(3, flat x loss),
        /// deltaV = speed x dent, damage = min(0.12, speed x damage)); nothing for a solid kind or a car slower than 0.5 m/s.</summary>
        public static CarCost Cost(SmashKind kind, double speedMps)
        {
            var k = SmashKinds.Of(kind);
            if (k.Solid || !(speedMps > MinPayingMps)) return default;
            return new CarCost(Math.Min(MaxSpeedLoss, speedMps * k.Loss), speedMps * k.Dent, Math.Min(MaxDamage, speedMps * k.Damage));
        }

        /// <summary>
        /// The knock a rider feels breaking a <paramref name="kind"/> at <paramref name="speedMps"/> on a two-wheeler of
        /// <paramref name="riderMassKg"/> (the machine and its rider): the speed change of a plastic collision with the prop,
        /// speed x m_prop / (m_prop + m_rider) (m/s). A two-wheeler throws its rider above its own limit (4 m/s a bicycle, 6 a
        /// motorbike in GameSystems twowheel): a bicycle at 7 m/s into a lamp (150 kg) falls, into a bin (16 kg) at 8 m/s it rides
        /// on. 0 for a solid kind (its collider stops the machine instead) or below <see cref="MinPayingMps"/>.
        /// </summary>
        public static double RiderJolt(SmashKind kind, double speedMps, double riderMassKg)
        {
            var k = SmashKinds.Of(kind);
            if (k.Solid || !(speedMps > MinPayingMps)) return 0;
            return speedMps * k.MassKg / (k.MassKg + Math.Max(1, riderMassKg));
        }

        /// <summary>Below this closing speed (m/s) a vehicle meeting a fallen piece feels nothing (it nudges it aside).</summary>
        public const double MinBumpMps = 0.6;
        /// <summary>The most speed a fallen piece takes off a car (m/s), and the most body damage one bump does.</summary>
        public const double MaxBumpLoss = 1.5, MaxBumpDamage = 0.03;
        /// <summary>Body damage per m/s of closing speed for a 150 kg piece (a lamp post), scaled by the piece's mass up to that.</summary>
        public const double BumpDamage = 0.0025;
        /// <summary>A bump's crumple delta-v per m/s of closing speed (a scuff, not a dent, for a light piece).</summary>
        public const double BumpDent = 0.04;
        /// <summary>The same piece bumps the same vehicle again only after this long (s): one knock per meeting.</summary>
        public const double BumpCooldown = 0.6;

        /// <summary>
        /// What driving into a fallen piece (a snapped lamp post lying in the road, a tumbled bin) at <paramref name="closingMps"/>
        /// costs a vehicle of <paramref name="vehicleMassKg"/>: a light push. The vehicle loses closing x m_piece / (m_piece +
        /// m_vehicle) of its speed (at most <see cref="MaxBumpLoss"/>), takes a scuff and a little damage (min(<see cref="MaxBumpDamage"/>,
        /// closing x <see cref="BumpDamage"/> x min(1, m_piece / 150))); the piece is shoved on at the speed a plastic collision gives it,
        /// a little more (it is knocked ahead, not run over). <see cref="Bump.JoltMps"/> is the uncapped speed change, the knock a
        /// rider feels (a bicycle into a fallen lamp at 8 m/s falls). Nothing below <see cref="MinBumpMps"/>.
        /// </summary>
        public static Bump BumpOf(double pieceMassKg, double closingMps, double vehicleMassKg)
        {
            if (!(closingMps > MinBumpMps) || !(pieceMassKg > 0)) return default;
            double mv = Math.Max(1, vehicleMassKg);
            double share = pieceMassKg / (pieceMassKg + mv);
            double jolt = closingMps * share;
            double damage = Math.Min(MaxBumpDamage, closingMps * BumpDamage * Math.Min(1, pieceMassKg / 150));
            // the piece: the common speed of a plastic hit, 20 % on (a bounce off the bumper), never faster than the vehicle plus 2 m/s
            double piece = Math.Min(closingMps + 2, closingMps * (1 - share) * 1.2);
            return new Bump(new CarCost(Math.Min(MaxBumpLoss, jolt), closingMps * BumpDent, damage), jolt, piece);
        }

        /// <summary>
        /// The loose piece's velocity and spin: (<paramref name="dirX"/>, <paramref name="dirZ"/>) is the car's travel (unit, flat),
        /// <paramref name="side"/> a scatter in -0.5..0.5 (<see cref="Side"/>). A snapped post hinges about its base so its top falls
        /// away from the car; a popped top flies up; a tumbling piece is carried on and rolls.
        /// </summary>
        public static Launch LaunchOf(SmashKind kind, double dirX, double dirZ, double speedMps, double side)
        {
            var k = SmashKinds.Of(kind);
            switch (k.Behaviour)
            {
                case SmashBehaviour.Snap:
                {
                    double rate = Clamp(1.4 + speedMps * 0.06, 1, 3.4);
                    double wx = dirZ * rate, wy = side * 0.2, wz = -dirX * rate;
                    // velocity = spin x (0, h/2, 0), level
                    double h = k.PieceHeight / 2;
                    return new Launch(-wz * h, 0, wx * h, wx, wy, wz);
                }
                case SmashBehaviour.Pop:
                {
                    double carry = Math.Min(speedMps * 0.35, 6);
                    return new Launch(dirX * carry + side * 1.4, 4.4 + speedMps * 0.18, dirZ * carry - side * 1.1, side * 5, side * 3, -side * 4);
                }
                case SmashBehaviour.Tumble:
                {
                    double carry = Math.Min(speedMps * 0.85, 13);
                    double rate = Clamp(speedMps * 0.9, 2, 11);
                    return new Launch(dirX * carry - dirZ * side * 1.5, 1.1 + Math.Min(speedMps * 0.1, 3.5), dirZ * carry + dirX * side * 1.5,
                        dirZ * rate + side * 2, side * 5, -dirX * rate - side * 2);
                }
                default: return default;
            }
        }

        /// <summary>A prop's sideways scatter, -0.5..0.5, the same every run.</summary>
        public static double Side(string id) => Hash01(id) - 0.5;

        /// <summary>How long a hydrant of this id sprays (s): 20..30, the same every run (JS: hash(id + ':jet')).</summary>
        public static double JetSeconds(string id) => JetMinSeconds + (JetMaxSeconds - JetMinSeconds) * Hash01((id ?? "") + ":jet");

        /// <summary>FNV-1a over the UTF-16 code units, as the JS kit's hash (Math.imul, then &gt;&gt;&gt; 0).</summary>
        public static uint Hash(string text)
        {
            uint h = 2166136261u;
            if (text != null) foreach (char c in text) h = unchecked((h ^ c) * 16777619u);
            return h;
        }

        /// <summary><see cref="Hash"/> as 0..1 (JS: (h &gt;&gt;&gt; 0) / 2^32).</summary>
        public static double Hash01(string text) => Hash(text) / 4294967296.0;

        /// <summary>
        /// A loose piece's stillness clock: seconds it has been slower than <see cref="SettleSpeed"/> and spinning slower than
        /// <see cref="SettleSpin"/>, back to 0 when it moves. <see cref="Settled"/> says when to put it to rest.
        /// </summary>
        public static double StillFor(double stillSeconds, double speedMps, double spinRadS, double dt) =>
            speedMps < SettleSpeed && spinRadS < SettleSpin ? stillSeconds + dt : 0;

        public static bool Settled(double stillSeconds, double awakeSeconds) => stillSeconds >= SettleSeconds || awakeSeconds >= MaxAwakeSeconds;

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
