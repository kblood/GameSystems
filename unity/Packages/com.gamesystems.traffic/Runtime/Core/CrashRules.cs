using System;

namespace GameSystems.Traffic
{
    /// <summary>
    /// 0.15.0: the numbers a host needs to give traffic cars real bodies when they are hit: how many at once, how near a striker must be,
    /// what a tyre holds, when a struck car has come to rest and whether it can drive on. Engine-free; the bodies are the host's.
    /// </summary>
    public static class CrashRules
    {
        /// <summary>The most cars with a dynamic body at once on a quality tier (those hit, and those about to be): what bounds a chain crash. Beyond it a car stays a solid, unmoved box.</summary>
        public static int MaxBodies(Quality quality) => quality == Quality.High ? 6 : quality == Quality.Medium ? 4 : quality == Quality.Low ? 3 : 2;

        /// <summary>A car gets its body when a striker's box is within this (m) of its own, or this long (s) from it at the speed they close in at.</summary>
        public const double ArmGap = 1.5, ArmTime = 0.5;
        /// <summary>Is a hit near enough for the car to need its body? <paramref name="gap"/>: between the boxes (m); <paramref name="closing"/>: how fast it shrinks (m/s).</summary>
        public static bool Arms(double gap, double closing) => gap < Math.Max(ArmGap, closing * ArmTime);

        /// <summary>A change of speed (m/s) below this does a car no harm; the share of its life one above it takes; the share at which it no longer drives.</summary>
        public const double HarmlessDeltaV = 4, HarmPerSquare = 0.0024, WreckDamage = 0.45;
        /// <summary>The damage (0..1) of one blow that changed the car's speed by <paramref name="deltaV"/> m/s.</summary>
        public static double Damage(double deltaV)
        {
            double over = Math.Max(0, deltaV - HarmlessDeltaV);
            return Math.Min(1, over * over * HarmPerSquare);
        }

        /// <summary>How long (s) after the blow its driver is on the brake, what the tyres hold on a dry road (share of the load), and what a car sliding on its side or roof does.</summary>
        public const double BrakeAfter = 0.25, Grip = 0.85, BodyGrip = 0.45;

        /// <summary>
        /// The force (N) of one wheel's tyre on the road: against its sideways slip, and along the car against its speed when braked.
        /// Never more than <paramref name="grip"/> x <paramref name="load"/> together, nor more than stops <paramref name="mass"/> (the
        /// share of the car it carries, kg) within <paramref name="dt"/> s (so a car at rest stays at rest).
        /// </summary>
        public static void Tyre(double load, double along, double side, double brake, double grip, double mass, double dt, out double fAlong, out double fSide)
        {
            fAlong = 0; fSide = 0;
            if (!(load > 0) || !(dt > 0)) return;
            double most = grip * load, stop = mass / dt;
            double rolling = 0.015 * load, braked = Math.Max(rolling, Math.Min(1, Math.Max(0, brake)) * most);
            fAlong = Math.Max(-braked, Math.Min(braked, -along * stop));
            fSide = Math.Max(-most, Math.Min(most, -side * stop));
            double both = Math.Sqrt(fAlong * fAlong + fSide * fSide);
            if (both > most) { fAlong *= most / both; fSide *= most / both; }
        }
    }

    /// <summary>What becomes of a struck car once it is at rest.</summary>
    public enum CrashEnd { DrivesOn, Wreck }

    /// <summary>
    /// 0.15.0: one struck car's record from the first blow until it is at rest: the damage it took, whether it rolled over, and when it
    /// has settled. <see cref="Step"/> it with the body's motion each physics step.
    /// </summary>
    public sealed class CrashRecord
    {
        /// <summary>At rest: slower than this (m/s), turning slower than this (rad/s), for this long (s); at the last after this long (s) if it is only creeping.</summary>
        public const double RestSpeed = 0.3, RestTurn = 0.12, RestTime = 0.4, Longest = 10, CreepSpeed = 1;

        public double Damage { get; private set; }
        /// <summary>The hardest blow so far, as a change of speed (m/s).</summary>
        public double Hardest { get; private set; }
        public double Age { get; private set; }
        public double SinceHit { get; private set; }
        public int Hits { get; private set; }
        public bool OnItsSide { get; private set; }
        public bool Settled { get; private set; }
        private double still;

        /// <summary>A blow that changed the car's speed by <paramref name="deltaV"/> m/s; <paramref name="harm"/>: a model's share of the damage (a truck's under 1).</summary>
        public void Hit(double deltaV, double harm = 1)
        {
            Hits++;
            Hardest = Math.Max(Hardest, deltaV);
            Damage = Math.Min(1, Damage + CrashRules.Damage(deltaV) * Math.Max(0, harm));
            SinceHit = 0; still = 0;
            Settled = false;
        }

        /// <summary>Its body's motion over <paramref name="dt"/> s; <paramref name="up"/>: how upright it stands (1 on its wheels, 0 on its side, -1 on its roof). True once it has settled.</summary>
        public bool Step(double dt, double speed, double turn, double up)
        {
            Age += dt; SinceHit += dt;
            OnItsSide = up < 0.5;
            still = speed < RestSpeed && turn < RestTurn ? still + dt : 0;
            Settled = still >= RestTime || SinceHit > Longest && speed < CreepSpeed;
            return Settled;
        }

        /// <summary>It drives on unless it lies on its side or roof, or took too much.</summary>
        public CrashEnd End => OnItsSide || Damage >= CrashRules.WreckDamage ? CrashEnd.Wreck : CrashEnd.DrivesOn;
    }
}
