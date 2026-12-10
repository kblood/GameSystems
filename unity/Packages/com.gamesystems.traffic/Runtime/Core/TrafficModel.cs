using System;

namespace GameSystems.Traffic
{
    /// <summary>Intelligent Driver Model parameters (model.js IDM_DEFAULTS).</summary>
    public sealed class IdmTuning
    {
        public double TimeGap = 1.05, MinGap = 1.8, Acceleration = 2.2, Braking = 3.2, Exponent = 4;

        public static readonly IdmTuning Defaults = new IdmTuning();

        public IdmTuning() { }
        public IdmTuning(double timeGap, double minGap, double acceleration, double braking, double exponent)
        {
            TimeGap = timeGap; MinGap = minGap; Acceleration = acceleration; Braking = braking; Exponent = exponent;
        }
    }

    /// <summary>Per-vehicle driving profile (model.js DEFAULT_TRAFFIC_PROFILE). Hosts supply longer, slower ones (trucks) through the adapter.</summary>
    public sealed class TrafficProfile
    {
        public double Length = TrafficModel.CarLength;
        public IdmTuning Idm = IdmTuning.Defaults;
        public double Wheelbase = 2.68, MaxSteer = 0.51, Lookahead = 2.5, Politeness = 0.28, PaceScale = 1;

        public static readonly TrafficProfile Default = new TrafficProfile();
        public TrafficProfile Clone() => (TrafficProfile)MemberwiseClone();
    }

    /// <summary>The inputs of one MOBIL lane-change decision (model.js mobilLaneChange), defaults as in the JS.</summary>
    public struct MobilInput
    {
        public double Before, After, OldFollowerBefore, OldFollowerAfter, NewFollowerBefore, NewFollowerAfter;
        public double Politeness, Threshold, SafeBrake, Bias;

        public static MobilInput Create(double before, double after) => new MobilInput
        { Before = before, After = after, Politeness = 0.28, Threshold = 0.24, SafeBrake = 3.4 };
    }

    /// <summary>The physics a traffic car carries near the player (model.js trafficPhysicsTier): none, or a medium / low body.</summary>
    public enum PhysicsTier { None, Medium, Low }

    /// <summary>Simulation quality tiers (scheduler SIMULATION_TIERS).</summary>
    public enum Quality { Minimal, Low, Medium, High }

    /// <summary>Port of OpenCity src/systems/traffic/model.js: IDM car following, MOBIL lane changes, pure-pursuit steering, the body tier and spawn rule.</summary>
    public static class TrafficModel
    {
        public const double CarLength = 4.65;
        /// <summary>Cars within this distance of the player are solid on every tier, with a full body or a proxy collider.</summary>
        public const double ProxyRange = 75;

        private static double Clamp(double value, double min, double max) => JsMath.Min(max, JsMath.Max(min, value));

        /// <summary>Half the summed lengths of two cars (trafficSpan); NaN length means the default car.</summary>
        public static double Span(double a, double b) => ((double.IsNaN(a) ? CarLength : a) + (double.IsNaN(b) ? CarLength : b)) / 2;

        /// <summary>IDM acceleration. <paramref name="gap"/> +Infinity for a free road; <paramref name="leaderSpeed"/> null means "as fast as me".</summary>
        public static double IdmAcceleration(double speed, double target, double gap = double.PositiveInfinity, double? leaderSpeed = null, IdmTuning tuning = null)
        {
            tuning ??= IdmTuning.Defaults;
            double leader = leaderSpeed ?? speed;
            if (target <= 0) return speed > 0 ? -tuning.Braking : 0;
            double desired = tuning.MinGap + JsMath.Max(0, speed * tuning.TimeGap + speed * (speed - leader) / (2 * Math.Sqrt(tuning.Acceleration * tuning.Braking)));
            return Clamp(tuning.Acceleration * (1 - JsMath.Pow(speed / target, tuning.Exponent) - JsMath.Pow(desired / JsMath.Max(0.1, gap), 2)), -8, tuning.Acceleration);
        }

        /// <summary>MOBIL: change lanes when the gain (own plus politeness-weighted followers', plus bias) beats the threshold and the new follower need not brake harder than safeBrake.</summary>
        public static bool MobilLaneChange(in MobilInput m) =>
            m.NewFollowerAfter >= -m.SafeBrake &&
            m.After - m.Before + m.Politeness * (m.OldFollowerAfter - m.OldFollowerBefore + m.NewFollowerAfter - m.NewFollowerBefore) + m.Bias > m.Threshold;

        /// <summary>Pure-pursuit steering towards a target point, -1..1 of max steer (yaw 0 faces +z, right is (cos yaw, -sin yaw)).</summary>
        public static double PursuitSteering(double x, double z, double yaw, double targetX, double targetZ, double wheelbase = 2.68, double maxSteer = 0.51)
        {
            double dx = targetX - x, dz = targetZ - z;
            double side = dx * Math.Cos(yaw) - dz * Math.Sin(yaw);
            double ahead = dx * Math.Sin(yaw) + dz * Math.Cos(yaw);
            if (ahead < 0)
            {
                double sign = JsMath.Sign(side);
                return JsMath.Truthy(sign) ? sign : 1;
            }
            return Clamp(Math.Atan2(2 * wheelbase * side, JsMath.Max(0.3, dx * dx + dz * dz)) / maxSteer, -1, 1);
        }

        /// <summary>The body a traffic car should have at this distance from the player on this quality tier.</summary>
        public static PhysicsTier TrafficPhysicsTier(double distance, PhysicsTier current, Quality quality, bool held = false)
        {
            if (held && current != PhysicsTier.None) return current;
            if (distance > (current != PhysicsTier.None ? 90 : 60)) return PhysicsTier.None;
            if (quality == Quality.High) return PhysicsTier.Medium;
            if (quality == Quality.Medium || quality == Quality.Low) return PhysicsTier.Low;
            return PhysicsTier.None;
        }

        public static bool CanSpawnTraffic(double distance, bool visible, double gap, bool bootstrap, double inner, double outer) =>
            distance >= inner && distance <= outer && (!visible || bootstrap) && gap >= CarLength + 3;
    }
}
