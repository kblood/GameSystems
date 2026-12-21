using System;

namespace GameSystems.PlayerState
{
    /// <summary>
    /// Diving out of a moving car (the exit key above <see cref="MinSpeedMps"/>, 15 km/h): the player leaves by the door of his side,
    /// pushes off sideways and a little up, keeps most of the car's speed and tumbles along the road; the car rolls on without a
    /// driver. Below that speed the exit waits for the car to stop. Engine-free rules, so a host and its tests agree:
    /// <list type="bullet">
    /// <item><see cref="Hurt"/>: <see cref="HurtAtMin"/> points just over the threshold, <see cref="HpPerMps"/> more for every m/s above
    /// it, at most <see cref="MaxHurt"/> (before armour): about 22 at 50 km/h, 50 at 100 km/h. Never a kill from full health.</item>
    /// <item><see cref="Launch"/>: the body's velocity in the car's frame (x out of the door, y up, z along the car).</item>
    /// <item><see cref="LieSeconds"/>: how long he lies before getting up, longer the faster he went.</item>
    /// <item><see cref="Side"/>: the door he dives from (his own side when it is clear, else the other, else none).</item>
    /// </list>
    /// </summary>
    public static class BailOut
    {
        /// <summary>The exit key dives out above this speed (m/s; 15 km/h).</summary>
        public const double MinSpeedMps = 15.0 / 3.6;
        /// <summary>Damage just over the threshold, per m/s above it, and at most (health points before armour).</summary>
        public const double HurtAtMin = 3, HpPerMps = 2.0, MaxHurt = 55;
        /// <summary>Of the car's speed the body keeps this share (the push off the sill takes the rest).</summary>
        public const double CarryShare = 0.85;
        /// <summary>The push out of the door (m/s): this much at the threshold, growing by <see cref="SidePerMps"/>, at most <see cref="SideMax"/>.</summary>
        public const double SideMps = 2.2, SidePerMps = 0.03, SideMax = 3.0;
        /// <summary>The hop up out of the seat (m/s).</summary>
        public const double UpMps = 1.1;
        /// <summary>The roll about the car's length (rad/s per m/s of speed, at most <see cref="SpinMax"/>).</summary>
        public const double SpinPerMps = 0.22, SpinMax = 5.5;
        /// <summary>He lies at least this long once still (s), plus <see cref="LiePerMps"/> per m/s, at most <see cref="LieMax"/>.</summary>
        public const double LieMin = 0.6, LiePerMps = 0.04, LieMax = 1.8;

        /// <summary>Whether the exit key at <paramref name="speedMps"/> dives out (true) or waits for the car to stop.</summary>
        public static bool Dives(double speedMps) => speedMps > MinSpeedMps;

        /// <summary>The damage of a dive at <paramref name="speedMps"/> (health points before armour; 0 when it is no dive).</summary>
        public static double Hurt(double speedMps)
        {
            if (!Dives(speedMps)) return 0;
            return Math.Min(MaxHurt, HurtAtMin + (speedMps - MinSpeedMps) * HpPerMps);
        }

        /// <summary>
        /// The body's velocity leaving the car at <paramref name="speedMps"/> (signed: negative reversing), in the car's frame: x out of
        /// the door (always positive: the host turns it to the door's side), y up, z along the car's forward.
        /// </summary>
        public static (double x, double y, double z) Launch(double speedMps)
        {
            double v = Math.Abs(speedMps);
            double side = Math.Min(SideMax, SideMps + v * SidePerMps);
            return (side, UpMps, speedMps * CarryShare);
        }

        /// <summary>The roll (rad/s) about the car's forward axis, towards the door's side: faster the faster he went.</summary>
        public static double Spin(double speedMps) => Math.Min(SpinMax, Math.Abs(speedMps) * SpinPerMps);

        /// <summary>How long he lies still before he gets up (s).</summary>
        public static double LieSeconds(double speedMps) => Math.Min(LieMax, LieMin + Math.Abs(speedMps) * LiePerMps);

        /// <summary>
        /// The side he dives out of: +1 his own door's side, -1 the other, 0 neither (both blocked: he stays in). His own side wins
        /// when clear (a driver goes out of the driver's door).
        /// </summary>
        public static int Side(bool ownClear, bool otherClear) => ownClear ? 1 : otherClear ? -1 : 0;
    }
}
