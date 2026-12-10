using System;

namespace GameSystems.Vehicles
{
    /// <summary>vehicle-dynamics tiers (tuning.js VEHICLE_DYNAMICS_TIERS). Minimal is kinematic and never reaches the chassis solver.</summary>
    public enum DynamicsTier { Minimal = 0, Low = 1, Medium = 2, High = 3 }

    /// <summary>Driver controls of the vehicle core: pedals 0..1, steer -1..1, gear -1 (reverse), 0 (neutral) or 1 (drive).</summary>
    [Serializable]
    public struct VehicleControls
    {
        public double Throttle, Brake, Steer;
        public int Gear;
        public bool Handbrake;

        public VehicleControls(double throttle, double brake, double steer, int gear, bool handbrake)
        {
            Throttle = throttle; Brake = brake; Steer = steer; Gear = gear; Handbrake = handbrake;
        }
    }

    /// <summary>The static-friction bristle of one tyre (solver.js holdTire): engaged flag and anchor deflection (m).</summary>
    [Serializable]
    public sealed class TireHold
    {
        public bool Active;
        public double X, Y;
    }

    /// <summary>
    /// One wheel as sampled by the chassis solver (solver.js wheelGeometry and sampleTires). Fields past <see cref="LocalHub"/>
    /// are meaningful only while <see cref="Grounded"/>. World-space vectors are in the physics world; LocalHub and LocalPoint
    /// are in the chassis body frame (centre of mass origin).
    /// </summary>
    [Serializable]
    public sealed class WheelSample
    {
        public int Index;
        public bool Front;
        public TireProfile Tire;
        public double RadiusM;
        public bool Grounded;
        public double CompressionM;
        public Vec3 LocalHub;
        public Vec3 Point, Normal;
        /// <summary>Physics handle of the ground body under the tyre, 0 for static ground.</summary>
        public int Ground;
        public double Lift, StopM;
        public double Load;
        public Vec3 Forward, Side, LocalPoint;
        public double LongSpeed, SideSpeed, SlipAngle, Lateral, SlipRatio;

        public string Name => VehicleDynamics.WheelNames[Index];
    }

    /// <summary>
    /// The per-car state the chassis solver reads and writes (the `car` record of extensions/vehicle-dynamics/index.js, body path).
    /// </summary>
    public sealed class VehicleChassis
    {
        public string Id = "car";
        public DynamicsTuning Tuning;
        public DynamicsTier Tier = DynamicsTier.High;
        public double MassKg;
        /// <summary>Physics handle of the chassis body (0 = none: the car is on the kinematic minimal tier).</summary>
        public int Body;
        public RayFilter WheelRay = new RayFilter { Mask = -1 };
        public RayFilter ImpactRay = new RayFilter { Group = 8, Mask = -1 };

        /// <summary>The wheels sampled on the last solver tick (empty before the first).</summary>
        public WheelSample[] Wheels = Array.Empty<WheelSample>();
        public readonly double[] TreadSpeed = new double[4];
        /// <summary>Forward gear index (0-based) while in drive.</summary>
        public int Gear;
        public double Rpm, SteerRad, SignedSpeed, DriveN;
        public double MinimalRideM;
        public bool ResampleTires;
        /// <summary>Created on the first solver tick, like the JS `car.holds ??=`.</summary>
        public TireHold[] Holds;

        public TireState[] Tires;
        public TireProfile[] TireProfiles;
        public bool ActiveTires;

        public VehicleChassis(DynamicsTuning tuning, DynamicsTier tier = DynamicsTier.High)
        {
            Tuning = tuning ?? throw new ArgumentNullException(nameof(tuning));
            Tier = tier;
            MassKg = tuning.MassKg;
            TireModel.SetTires(this, TireModel.NewTires());
        }
    }

    /// <summary>Constants of extensions/vehicle-dynamics/tuning.js.</summary>
    public static class VehicleDynamics
    {
        public const double Step = 1.0 / 120;
        public static readonly string[] WheelNames = { "FL", "FR", "RL", "RR" };
        public const double HoldEnterMps = 0.2, HoldExitMps = 0.6, HoldMinBrake = 0.02, HoldOmega = 14;

        /// <summary>Solver ticks between tyre samples per tier (TIER_INTERVAL).</summary>
        public static int TierInterval(DynamicsTier tier)
        {
            switch (tier)
            {
                case DynamicsTier.High: return 1;
                case DynamicsTier.Medium: return 2;
                case DynamicsTier.Low: return 4;
                default: throw new ArgumentOutOfRangeException(nameof(tier), "The minimal tier has no chassis solver");
            }
        }

        /// <summary>Signed speed along the car's horizontal heading (index.js longitudinalSpeed).</summary>
        public static double LongitudinalSpeed(Vec3 linear, Quat rotation) => Vec3.Dot(linear, Vec3.Horizontal(rotation.Heading()));
    }
}
