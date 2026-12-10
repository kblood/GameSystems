using System;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// How a damaged tyre drives: extensions/vehicle-dynamics/tires.js profile fields. Scales apply to the intact values.
    /// </summary>
    [Serializable]
    public sealed class TireProfile
    {
        public double RadiusScale = 1, Grip = 1, LongitudinalStiffness = 1, CorneringStiffness = 1, ExtraRollingN, MinimalSpeedLimitMps = 58;

        public static readonly TireProfile Intact = new TireProfile();

        public TireProfile Clone() => (TireProfile)MemberwiseClone();
    }

    /// <summary>extensions/vehicle/dynamics-tuning.js TIRE_DAMAGE.</summary>
    [Serializable]
    public sealed class TireDamageTuning
    {
        public double PunctureAmount = 0.25, RimAmount = 0.9;
        public double DeflateSeconds = 4, FlatDriveSeconds = 12, WearSpeedMps = 2;
        public double ImpactSpeedMps = 0, ImpactRadiusScale = 1.75;
        public double MinimalPullPerM = 0.009;
        public TireProfile Flat = new TireProfile { RadiusScale = 0.78, Grip = 0.26, LongitudinalStiffness = 0.38, CorneringStiffness = 0.32,
            ExtraRollingN = 570, MinimalSpeedLimitMps = 18 };
        public TireProfile Rim = new TireProfile { RadiusScale = 0.61, Grip = 0.08, LongitudinalStiffness = 0.13, CorneringStiffness = 0.12,
            ExtraRollingN = 1040, MinimalSpeedLimitMps = 9 };

        public TireDamageTuning Clone()
        {
            var copy = (TireDamageTuning)MemberwiseClone();
            copy.Flat = Flat.Clone();
            copy.Rim = Rim.Clone();
            return copy;
        }
    }

    /// <summary>
    /// Chassis, suspension, tyre, drivetrain and crush tuning of one car: extensions/vehicle/dynamics-tuning.js. The defaults are
    /// ASTER_DYNAMICS; a car's <c>*.vehicle.json</c> "dynamics" block overrides any of them (the host maps the JSON onto this).
    /// Units: metres, kilograms, newtons, seconds, radians, rpm. Model frame: +Y up, +Z forward, origin on the ground under the car.
    /// </summary>
    [Serializable]
    public sealed class DynamicsTuning
    {
        /// <summary>vehicle/dynamics-tuning.js VEHICLE_REVERSE_LIMIT_MPS.</summary>
        public const double VehicleReverseLimitMps = 12;

        public double MassKg = 1530, WheelbaseM = 2.82, TrackM = 1.834, RadiusM = 0.34;
        public Vec3 CenterM = new Vec3(0, 0.66, 0);
        public Vec3 ChassisSizeM = new Vec3(1.98, 1.03, 4.56);
        public Vec3 ChassisOffsetM = new Vec3(0, 0.86, 0);
        public double ChassisClearance = 0.55, ChassisBelly = 0.24, ChassisBellyLength = 0.5;
        public double RestM = 0.26, CompressionM = 0.17, DroopM = 0.16;
        public double SpringNPerM = 34000, DamperNsPerM = 4500, AntiRollNPerM = 7800;
        public double Grip = 1.02, LongitudinalStiffnessN = 54000, CorneringStiffnessN = 33000;
        public double WheelInertia = 1.25, BrakeN = 5400, HandbrakeN = 6200, RollingN = 26;
        public double HandbrakeGrip = 0.56, StaticGripScale = 1.1, MaxSteerRad = 0.48;
        public double Drag = 0.45, Downforce = 0;
        /// <summary>Share of drive torque at the rear axle: 0 front-wheel drive, 1 rear-wheel drive.</summary>
        public double RearDrive = 0;
        public double FinalDrive = 3.62, ReverseRatio = 2.85, Efficiency = 0.87;
        public double ReverseLimitMps = VehicleReverseLimitMps;
        public double[] Ratios = { 3.48, 2.08, 1.43, 1.08, 0.82 };
        /// <summary>Torque samples [rpm, Nm], rpm increasing; the first rpm is the idle rpm.</summary>
        public double[][] TorqueCurve =
        {
            new double[] { 800, 142 }, new double[] { 1700, 207 }, new double[] { 3200, 258 },
            new double[] { 4600, 246 }, new double[] { 5800, 198 }, new double[] { 6600, 0 },
        };
        public double IdleRpm = 800, LaunchRpm = 1700, ShiftUpRpm = 5650, ShiftDownRpm = 2450;
        public TireDamageTuning TireDamage = new TireDamageTuning();
        public double CrushThresholdMps = 4, CrushKneeMps = 1, CrushCoefficient = 0.0024, CrushStrength = 1;

        /// <summary>ASTER_DYNAMICS.</summary>
        public static DynamicsTuning Aster() => new DynamicsTuning();

        public DynamicsTuning Clone()
        {
            var copy = (DynamicsTuning)MemberwiseClone();
            copy.Ratios = (double[])Ratios.Clone();
            copy.TorqueCurve = Array.ConvertAll(TorqueCurve, sample => (double[])sample.Clone());
            copy.TireDamage = TireDamage.Clone();
            return copy;
        }

        /// <summary>The checks of dynamicsTuning(); throws ArgumentException on invalid tuning. Returns this.</summary>
        public DynamicsTuning Validate()
        {
            Positive(MassKg, nameof(MassKg)); Positive(WheelbaseM, nameof(WheelbaseM)); Positive(TrackM, nameof(TrackM));
            Positive(RadiusM, nameof(RadiusM)); Positive(ChassisClearance, nameof(ChassisClearance)); Positive(ChassisBelly, nameof(ChassisBelly));
            Positive(ChassisBellyLength, nameof(ChassisBellyLength)); Positive(RestM, nameof(RestM)); Positive(CompressionM, nameof(CompressionM));
            Positive(DroopM, nameof(DroopM)); Positive(SpringNPerM, nameof(SpringNPerM)); Positive(DamperNsPerM, nameof(DamperNsPerM));
            Positive(AntiRollNPerM, nameof(AntiRollNPerM), true); Positive(Grip, nameof(Grip));
            Positive(LongitudinalStiffnessN, nameof(LongitudinalStiffnessN)); Positive(CorneringStiffnessN, nameof(CorneringStiffnessN));
            Positive(WheelInertia, nameof(WheelInertia)); Positive(BrakeN, nameof(BrakeN)); Positive(HandbrakeN, nameof(HandbrakeN));
            Positive(RollingN, nameof(RollingN), true); Positive(HandbrakeGrip, nameof(HandbrakeGrip)); Positive(StaticGripScale, nameof(StaticGripScale));
            Positive(MaxSteerRad, nameof(MaxSteerRad)); Positive(Drag, nameof(Drag), true); Positive(Downforce, nameof(Downforce), true);
            Positive(RearDrive, nameof(RearDrive), true); Positive(FinalDrive, nameof(FinalDrive)); Positive(ReverseRatio, nameof(ReverseRatio));
            Positive(Efficiency, nameof(Efficiency)); Positive(ReverseLimitMps, nameof(ReverseLimitMps)); Positive(IdleRpm, nameof(IdleRpm));
            Positive(LaunchRpm, nameof(LaunchRpm)); Positive(ShiftUpRpm, nameof(ShiftUpRpm)); Positive(ShiftDownRpm, nameof(ShiftDownRpm));
            Positive(CrushThresholdMps, nameof(CrushThresholdMps), true); Positive(CrushKneeMps, nameof(CrushKneeMps), true);
            Positive(CrushCoefficient, nameof(CrushCoefficient)); Positive(CrushStrength, nameof(CrushStrength));
            foreach (Vec3 v in new[] { CenterM, ChassisSizeM, ChassisOffsetM })
            {
                if (!IsFinite(v.X) || !IsFinite(v.Y) || !IsFinite(v.Z)) throw new ArgumentException("Tuning vectors need three finite numbers");
            }
            if (ReverseLimitMps > VehicleReverseLimitMps) throw new ArgumentOutOfRangeException(nameof(ReverseLimitMps), "Reverse limit exceeds the vehicle core limit");
            if (ChassisSizeM.X <= 0 || ChassisSizeM.Y <= 0 || ChassisSizeM.Z <= 0 || WheelbaseM < 0.1 || CompressionM >= RestM ||
                Efficiency > 1 || HandbrakeGrip > 1 || MaxSteerRad >= Math.PI / 2 || RearDrive > 1 ||
                ChassisClearance >= 1 || ChassisBelly > ChassisClearance)
                throw new ArgumentException("Invalid chassis, suspension, steering or grip tuning");
            if (Ratios == null || Ratios.Length == 0) throw new ArgumentException("At least one forward gear is required");
            for (int i = 0; i < Ratios.Length; i++)
            {
                Positive(Ratios[i], "gear ratio");
                if (i > 0 && Ratios[i] >= Ratios[i - 1]) throw new ArgumentException("Gear ratios must be decreasing");
            }
            if (TorqueCurve == null || TorqueCurve.Length < 2) throw new ArgumentException("At least two torque samples are required");
            for (int i = 0; i < TorqueCurve.Length; i++)
            {
                if (TorqueCurve[i] == null || TorqueCurve[i].Length != 2) throw new ArgumentException("Torque samples are [rpm, Nm]");
                Positive(TorqueCurve[i][0], "rpm");
                Positive(TorqueCurve[i][1], "torque", true);
                if (i > 0 && TorqueCurve[i][0] <= TorqueCurve[i - 1][0]) throw new ArgumentException("Torque RPM must be increasing");
            }
            if (!(IdleRpm == TorqueCurve[0][0] && IdleRpm <= LaunchRpm && LaunchRpm < ShiftDownRpm && ShiftDownRpm < ShiftUpRpm &&
                  ShiftUpRpm < TorqueCurve[TorqueCurve.Length - 1][0]))
                throw new ArgumentException("Invalid RPM tuning");
            double sag = MassKg * 9.81 / (4 * SpringNPerM);
            if (!IsFinite(sag)) throw new ArgumentException("static sag must be finite");
            if (sag >= CompressionM) throw new ArgumentException("Spring rate cannot support the vehicle within compression travel");
            TireDamageTuning d = TireDamage ?? throw new ArgumentException("Invalid tireDamage tuning");
            Positive(d.PunctureAmount, "tireDamage.punctureAmount"); Positive(d.RimAmount, "tireDamage.rimAmount");
            Positive(d.DeflateSeconds, "tireDamage.deflateSeconds"); Positive(d.FlatDriveSeconds, "tireDamage.flatDriveSeconds");
            Positive(d.WearSpeedMps, "tireDamage.wearSpeedMps"); Positive(d.ImpactSpeedMps, "tireDamage.impactSpeedMps", true);
            Positive(d.ImpactRadiusScale, "tireDamage.impactRadiusScale"); Positive(d.MinimalPullPerM, "tireDamage.minimalPullPerM", true);
            foreach (TireProfile p in new[] { d.Flat, d.Rim })
            {
                Positive(p.RadiusScale, "tireDamage radiusScale"); Positive(p.Grip, "tireDamage grip");
                Positive(p.LongitudinalStiffness, "tireDamage longitudinalStiffness"); Positive(p.CorneringStiffness, "tireDamage corneringStiffness");
                Positive(p.ExtraRollingN, "tireDamage extraRollingN", true); Positive(p.MinimalSpeedLimitMps, "tireDamage minimalSpeedLimitMps");
            }
            if (!(d.Rim.RadiusScale <= d.Flat.RadiusScale && d.Flat.RadiusScale <= 1) || !(d.Rim.Grip <= d.Flat.Grip && d.Flat.Grip <= 1) ||
                !(d.Rim.LongitudinalStiffness <= d.Flat.LongitudinalStiffness && d.Flat.LongitudinalStiffness <= 1) ||
                !(d.Rim.CorneringStiffness <= d.Flat.CorneringStiffness && d.Flat.CorneringStiffness <= 1))
                throw new ArgumentException("Invalid tireDamage scale progression");
            if (d.RimAmount <= d.PunctureAmount || d.RimAmount > 1 || d.Rim.ExtraRollingN < d.Flat.ExtraRollingN ||
                d.Rim.MinimalSpeedLimitMps > d.Flat.MinimalSpeedLimitMps || d.Flat.MinimalSpeedLimitMps > 58)
                throw new ArgumentException("Invalid tireDamage progression");
            return this;
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private static void Positive(double value, string name, bool zero = false)
        {
            if (!IsFinite(value)) throw new ArgumentException($"{name} must be finite");
            if (zero ? value < 0 : value <= 0) throw new ArgumentOutOfRangeException(name, $"{name} must be {(zero ? "nonnegative" : "positive")}");
        }
    }
}
