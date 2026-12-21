using System;

namespace GameSystems.Reactions
{
    public enum KnockLevel { None, Stumble, Fall }

    /// <summary>What a car does to a person on foot it meets.</summary>
    public struct Knock
    {
        public KnockLevel Level;
        /// <summary>The speed the two close at along the contact (m/s), and the health it costs.</summary>
        public double Closing, Damage;
        /// <summary>The velocity it gives the person on the ground plane, and upwards (m/s).</summary>
        public double PushX, PushZ, Up;
    }

    /// <summary>
    /// A car meeting a person on foot. Only the car's own speed towards them counts: walking into a parked car, or along the flank of
    /// a passing one, is nothing. Below <see cref="StumbleFrom"/> they are only slid aside, below <see cref="FallFrom"/> they stumble,
    /// above it they go down. One health per km/h, so a town speed hurts and a road speed may kill.
    /// </summary>
    public static class BodyKnock
    {
        public const double StumbleFrom = 1.2, FallFrom = 3.5, StumbleDamage = 1.2, FallDamage = 3.6;
        /// <summary>How much their own running at the car may add (m/s).</summary>
        public const double OwnShare = 3;
        public const double PushShare = 0.8, PushMost = 13, UpMost = 2.4;

        /// <summary>The car's and the person's velocity on the ground plane, and the unit normal of the contact from the car to them.</summary>
        public static Knock Meet(double carX, double carZ, double meX, double meZ, double normalX, double normalZ)
        {
            var k = new Knock();
            double car = carX * normalX + carZ * normalZ;
            if (!(car >= StumbleFrom)) return k;
            double closing = Math.Min(car + OwnShare, car - (meX * normalX + meZ * normalZ));
            if (closing < StumbleFrom) return k; // running from it as fast as it comes
            k.Closing = closing;
            bool fall = closing >= FallFrom;
            k.Level = fall ? KnockLevel.Fall : KnockLevel.Stumble;
            k.Damage = closing * (fall ? FallDamage : StumbleDamage);
            double speed = Math.Sqrt(carX * carX + carZ * carZ), share = speed > 1e-6 ? Math.Min(PushMost, speed * PushShare) / speed : 0;
            k.PushX = carX * share;
            k.PushZ = carZ * share;
            k.Up = fall ? Math.Min(UpMost, 0.6 + 0.14 * closing) : 0;
            return k;
        }
    }

    /// <summary>A landing after a drop, by the speed it ends at (m/s down): about 4 m is free, 16 m kills.</summary>
    public static class HardFall
    {
        public const double StumbleFrom = 7, HurtFrom = 9, LieFrom = 11, Deadly = 17.5;

        public static double Damage(double speed) => speed <= HurtFrom ? 0 : (speed - HurtFrom) / (Deadly - HurtFrom) * 100;

        public static KnockLevel Level(double speed) =>
            speed >= LieFrom ? KnockLevel.Fall : speed >= StumbleFrom ? KnockLevel.Stumble : KnockLevel.None;
    }
}
