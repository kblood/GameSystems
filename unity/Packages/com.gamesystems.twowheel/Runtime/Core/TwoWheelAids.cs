using System;

namespace GameSystems.TwoWheel
{
    /// <summary>
    /// Optional rider aids between a player's input and <see cref="TwoWheelSolver.Tick"/>. A key is all or nothing and the tyres
    /// are not, so holding throttle and lean together would slide every bike out. <see cref="Apply"/> does what a practised
    /// rider (and a motorcycle's cornering electronics) does without thinking:
    /// 1. it never asks for more lean than the grip holds nor, at low speed, than the bars can carry;
    /// 2. leaned over, it brakes and opens the throttle only as far as what is left of the friction circle;
    /// 3. slowing in a turn, it picks the bike up before the speed is gone.
    /// Walls, jumps, wheelies and sudden loss of grip still throw the rider. Without the aids the solver is unchanged.
    /// </summary>
    public sealed class TwoWheelAids
    {
        /// <summary>Share of the friction angle used for the lean, and of the remaining circle used for brakes and throttle.</summary>
        public double LeanShare = 0.63, BrakeShare = 0.55, DriveShare = 0.4;
        /// <summary>At low speed the lean is capped at that of a circle of this radius (m).</summary>
        public double TightestTurnM;
        /// <summary>The target leads the lean by at most this (rad): the front tyre that starts a roll also has to stop it.</summary>
        public double LeanLeadRad = 0.25;
        /// <summary>The lean cap while braking, as a share of the cap without: the bike stands up a little to brake.</summary>
        public double BrakingLean = 0.75;
        /// <summary>The front wheel's share of its static load kept on the road by the throttle in a turn: it is what steers.</summary>
        public double FrontLoadKept = 0.8;
        /// <summary>Anti-lock: the share of a tyre's remaining friction, at the load it carries now, that its brake may use, and the
        /// slip ratio at which the brake lets go. Braking lightens the rear wheel; without this a held brake locks it and the bike
        /// spins round.</summary>
        public double AntiLockShare = 0.8, AntiLockSlip = 0.12;
        /// <summary>The rear tyre's slip angle (rad) past which both brakes ease off, gone at twice it.</summary>
        public double RearStepRad = 0.06;

        readonly TwoWheelSpec spec;
        readonly double grip;

        public TwoWheelAids(TwoWheelSolver solver)
        {
            spec = solver.Spec;
            grip = solver.TyreGrip;
            TightestTurnM = spec.IsBicycle ? 3.2 : 5;
        }

        /// <summary>The largest lean (rad) the aids ask for at a speed.</summary>
        public double LeanCap(double speedMps, double surfaceGrip = 1)
        {
            double v = Math.Max(0, speedMps - 0.3);
            return Math.Min(spec.MaxLeanRad, Math.Min(Math.Atan(LeanShare * grip * surfaceGrip),
                Math.Atan(v * v / (TwoWheelSolver.Gravity * TightestTurnM))));
        }

        public TwoWheelControls Apply(TwoWheelControls c, in TwoWheelOutput o, double surfaceGrip = 1)
        {
            const double g = TwoWheelSolver.Gravity;
            double v = Math.Max(0, o.SignedSpeedMps), limit = grip * surfaceGrip * g, lean = Math.Abs(o.LeanRad);
            double moving = Math.Clamp((v - 1.6) / 0.8, 0, 1); // below it the bars steer, not the lean
            double cap = LeanCap(v, surfaceGrip), asked = Math.Clamp(c.Steer, -1, 1) * spec.MaxLeanRad;
            double brake = c.FrontBrake * spec.FrontBrakeMaxDecel + c.RearBrake * spec.RearBrakeMaxDecel;
            double most = cap * (1 + (BrakingLean - 1) * Math.Min(1, brake / 3));
            double target = Math.Clamp(asked, -most, most);
            target = Math.Clamp(target, Math.Min(0, o.LeanRad - LeanLeadRad), Math.Max(0, o.LeanRad + LeanLeadRad));
            c.Steer = (asked + (target - asked) * moving) / spec.MaxLeanRad;

            if (brake > 0)
            {
                double frontArm = spec.FrontAxle.Z - spec.ComM.Z, rearArm = spec.ComM.Z - spec.RearAxle.Z, span = frontArm + rearArm;
                // together no more than leaves the rear tyre the load it needs to hold its end of the lean
                double hold = Math.Tan(Math.Min(lean, 1.2)) / (0.85 * grip * Math.Max(0.1, surfaceGrip));
                double allowed = g * (frontArm - (spec.IsBicycle ? 0 : 0.17)) / (spec.ComM.Y + (spec.IsBicycle ? 0 : 0.09)) * Math.Max(0.1, 0.9 - hold);
                // a rear end that steps out gets its load back first
                double steps = Math.Clamp(2 - Math.Abs(o.Rear.SlipAngleRad) / RearStepRad, 0, 1);
                double share = Math.Min(1, allowed / brake) * (1 + (steps - 1) * moving);
                c.FrontBrake = AntiLock(c.FrontBrake * share, spec.FrontBrakeMaxDecel, o.Front, rearArm / span, lean, surfaceGrip);
                c.RearBrake = AntiLock(c.RearBrake * share, spec.RearBrakeMaxDecel, o.Rear, frontArm / span, lean, surfaceGrip);
            }
            brake = c.FrontBrake * spec.FrontBrakeMaxDecel + c.RearBrake * spec.RearBrakeMaxDecel;

            double turning = Math.Max(lean, Math.Abs(target));
            double leaned = Math.Clamp((turning - 0.05) / 0.07, 0, 1) * moving;
            if (leaned <= 0) return c;
            double lateral = g * Math.Tan(Math.Min(turning, 1.2));
            double left = Math.Sqrt(Math.Max(0, limit * limit - lateral * lateral));
            if (brake > 0)
            {
                // leaned to the cap or past it: no braking until the bike is up a little
                double allowed = Math.Min(BrakeShare * left, Math.Max(0, 25 * (cap * 0.95 - lean)));
                double scale = 1 + (Math.Min(1, allowed / brake) - 1) * leaned;
                c.FrontBrake *= scale;
                c.RearBrake *= scale;
            }
            if (!spec.IsBicycle && c.Throttle > 0)
            {
                double rearArm = spec.ComM.Z - spec.RearAxle.Z;
                double allowed = Math.Min(DriveShare * left, (1 - FrontLoadKept) * g * rearArm / spec.ComM.Y);
                double pull = Math.Min(g, spec.PeakPowerW / (spec.MassKg * Math.Max(1, v)));
                c.Throttle *= 1 + (Math.Min(1, allowed / pull) - 1) * leaned;
            }
            return c;
        }

        double AntiLock(double lever, double maxDecel, in TwoWheelWheel wheel, double staticShare, double lean, double surfaceGrip)
        {
            if (!(lever > 0)) return lever;
            double limit = grip * surfaceGrip * Math.Max(0, wheel.NormalLoadN);
            double lateral = Math.Tan(Math.Min(lean, 1.2)) * staticShare * spec.MassKg * TwoWheelSolver.Gravity;
            double left = Math.Sqrt(Math.Max(0, limit * limit - lateral * lateral));
            double release = Math.Clamp(2 + wheel.SlipRatio / AntiLockSlip, 0, 1);
            return Math.Min(lever, AntiLockShare * left / (spec.MassKg * maxDecel)) * release;
        }
    }
}
