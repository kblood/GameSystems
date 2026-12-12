using System;
using System.Linq;
using GameSystems.Vehicles;

namespace GameSystems.TwoWheel
{
    sealed class TwoWheelDrive
    {
        const double RpmPerRadS = 60 / (2 * Math.PI);
        readonly TwoWheelSpec spec;
        internal readonly VehicleChassis Treads;
        int previousShift;
        double shiftCutS;

        internal TwoWheelDrive(TwoWheelSpec spec)
        {
            this.spec = spec;
            var tuning = new DynamicsTuning
            {
                MassKg = spec.MassKg, RadiusM = spec.RearRadiusM, RearDrive = 1,
                WheelInertia = spec.IsBicycle ? 0.12 : 0.55,
                LongitudinalStiffnessN = spec.MassKg * 80,
                RollingN = spec.MassKg * TwoWheelSolver.Gravity * spec.RollingResistance / 2
            };
            if (!spec.IsBicycle)
            {
                tuning.Ratios = spec.GearRatios.ToArray();
                tuning.FinalDrive = spec.PrimaryRatio * spec.FinalRatio;
                tuning.IdleRpm = spec.IdleRpm;
                tuning.LaunchRpm = spec.PeakTorqueRpm * 0.9;
                tuning.ShiftUpRpm = spec.RedlineRpm * 0.975;
                tuning.ShiftDownRpm = (spec.PeakTorqueRpm + spec.IdleRpm) / 2;
                tuning.Efficiency = spec.Efficiency;
                double powerTorque = spec.PeakPowerW * RpmPerRadS / spec.PeakPowerRpm;
                tuning.TorqueCurve = new[]
                {
                    new[] { spec.IdleRpm, spec.PeakTorqueNm * 0.42 },
                    new[] { (spec.IdleRpm + spec.PeakTorqueRpm) / 2, spec.PeakTorqueNm * 0.77 },
                    new[] { spec.PeakTorqueRpm, spec.PeakTorqueNm },
                    new[] { spec.PeakPowerRpm, powerTorque },
                    new[] { tuning.ShiftUpRpm, powerTorque * 0.88 },
                    new[] { spec.RedlineRpm, 0.0 }
                };
                if (tuning.ShiftUpRpm <= spec.PeakPowerRpm)
                {
                    tuning.ShiftUpRpm = (spec.PeakPowerRpm + spec.RedlineRpm) / 2;
                    tuning.TorqueCurve[4][0] = tuning.ShiftUpRpm;
                }
            }
            Treads = new VehicleChassis(tuning);
        }

        internal void Reset(double speed)
        {
            Treads.Gear = previousShift = 0;
            Treads.Rpm = spec.IdleRpm;
            Treads.TreadSpeed[0] = Treads.TreadSpeed[1] = speed;
            shiftCutS = 0;
        }

        internal double Tick(in TwoWheelControls controls, double throttle, double speed, double dt, ref TwoWheelOutput output)
        {
            int shift = Math.Sign(controls.Shift);
            int oldGear = Treads.Gear;
            if (shift != 0 && shift != previousShift)
                Treads.Gear = Math.Clamp(oldGear + shift, 0, spec.GearRatios.Count - 1);
            previousShift = shift;
            bool automatic = !controls.ManualGears && shift == 0;
            double radius = spec.RearRadiusM;
            double wheelRpm = Math.Max(0, speed) / radius * RpmPerRadS;
            double force;
            if (spec.IsBicycle)
            {
                var gears = spec.GearRatios;
                if (automatic && throttle > 0)
                {
                    double best = Math.Abs(wheelRpm / gears[Treads.Gear] - spec.CadenceRpm);
                    for (int i = 0; i < gears.Count; i++)
                    {
                        double difference = Math.Abs(wheelRpm / gears[i] - spec.CadenceRpm);
                        if (difference + 2 >= best) continue;
                        Treads.Gear = i;
                        best = difference;
                    }
                }
                double gear = gears[Treads.Gear];
                double crankRate = wheelRpm / (gear * RpmPerRadS);
                output.CadenceRpm = throttle > 0 ? crankRate * RpmPerRadS : 0;
                output.CrankRad += output.CadenceRpm / RpmPerRadS * dt;
                // A 36-tooth freehub gives one click per passing tooth while the crank is still.
                output.FreewheelRateHz = throttle > 0 ? 0 : Math.Abs(speed) / radius * RpmPerRadS * 0.6;
                double power = controls.Sprint ? spec.SprintPowerW : spec.PedalPowerW;
                force = throttle * Math.Min(power / Math.Max(0.35, speed), spec.MaxPedalForceN * spec.CrankLengthM / (gear * radius));
            }
            else
            {
                DynamicsTuning tuning = Treads.Tuning;
                if (automatic)
                {
                    var automaticDrive = new VehicleControls(throttle, 0, 0, 1, false);
                    force = ChassisSolver.Gearbox(Treads, automaticDrive, throttle, Math.Max(0, speed), true) / radius;
                }
                else
                {
                    double ratio = tuning.Ratios[Treads.Gear] * tuning.FinalDrive;
                    double freeRpm = tuning.IdleRpm + (tuning.LaunchRpm - tuning.IdleRpm) * throttle;
                    double rpm = Math.Max(freeRpm, wheelRpm * ratio);
                    Treads.Rpm = Math.Min(rpm, spec.RedlineRpm);
                    force = ChassisSolver.TorqueAt(tuning.TorqueCurve, rpm) * ratio * tuning.Efficiency * throttle / radius;
                }
                double overall = tuning.Ratios[Treads.Gear] * tuning.FinalDrive;
                double coupledRpm = wheelRpm * overall;
                // The slipping clutch spends driver torque bringing the input shaft up to speed at launch.
                double clutch = 0.58 + 0.42 * Math.Clamp(coupledRpm / tuning.LaunchRpm, 0, 1);
                force *= clutch;
                if (coupledRpm > spec.IdleRpm && speed > 0)
                {
                    double engineBrakeNm = (1 - throttle) * spec.PeakTorqueNm * 0.14 *
                        Math.Clamp((coupledRpm - spec.IdleRpm) / 1800, 0, 1);
                    force -= engineBrakeNm * overall / radius;
                }
                if (Treads.Gear != oldGear) shiftCutS = 0.10;
                if (shiftCutS > 0)
                {
                    force *= 0.18 + 0.82 * (1 - shiftCutS / 0.10);
                    shiftCutS -= dt;
                }
                output.Rpm = Treads.Rpm;
            }
            output.Gear = Treads.Gear + 1;
            return force;
        }
    }
}
