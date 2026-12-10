using System;

namespace GameSystems.Crowd
{
    /// <summary>Port of OpenCity src/systems/population/motion.js: how a walker keeps to its walk strip.</summary>
    public static class SidewalkMotion
    {
        /// <summary>
        /// approachCorner: separation can balance all forward velocity at a shared corner, so it is blended out as the strip
        /// narrows (within 0.75 m of the goal).
        /// </summary>
        public static void ApproachCorner(double px, double pz, ref double vx, ref double vz, double gx, double gz, double dt, double speed)
        {
            double dx = gx - px, dz = gz - pz;
            double distance = JsMath.Hypot(dx, dz);
            if (distance >= 0.75 || distance == 0 || dt <= 0) return;
            double direct = JsMath.Min(speed / distance, 1 / dt);
            double weight = JsMath.Clamp((0.75 - distance) / 0.6, 0, 1);
            double x = vx * (1 - weight) + dx * direct * weight;
            double z = vz * (1 - weight) + dz * direct * weight;
            vx = x; vz = z;
        }

        /// <summary>keepWalkProgress: push through the narrow corner and keep a crossing clear even if lateral avoidance balances out.</summary>
        public static void KeepWalkProgress(double px, double pz, ref double vx, ref double vz, WalkLink edge, double speed)
        {
            double distance = JsMath.Hypot(px - edge.From.X, pz - edge.From.Z);
            double minimum = speed * JsMath.Max(edge.IsCrossing ? 0.32 : 0, 0.75 * (1 - distance / 0.6));
            if (minimum == 0) return;
            double ux = (edge.To.X - edge.From.X) / edge.Length;
            double uz = (edge.To.Z - edge.From.Z) / edge.Length;
            double forward = vx * ux + vz * uz;
            double needed = JsMath.Max(0, minimum - forward);
            vx = vx + ux * needed;
            vz = vz + uz * needed;
        }

        /// <summary>
        /// stepSidewalk: the next position, with the full lateral avoidance step kept within the walk strip, narrowing to the
        /// portal at each end. On a crossing the height blends from the curb down to the road and back over 0.48 m at each end.
        /// </summary>
        public static void StepSidewalk(double px, double pz, double vx, double vz, double dt, WalkLink edge, out double nx, out double ny, out double nz)
        {
            WalkNode from = edge.From, to = edge.To;
            double length = edge.Length, width = edge.Width;
            double ux = (to.X - from.X) / length;
            double uz = (to.Z - from.Z) / length;
            double x = px + vx * dt - from.X;
            double z = pz + vz * dt - from.Z;
            double along = JsMath.Clamp(x * ux + z * uz, 0, length);
            double halfWidth = JsMath.Min(width, along, length - along);
            double lateral = JsMath.Clamp(z * ux - x * uz, -halfWidth, halfWidth);
            ny = edge.IsCrossing
                ? from.Y * JsMath.Max(0, 1 - along / 0.48) + to.Y * JsMath.Max(0, 1 - (length - along) / 0.48)
                : to.Y;
            nx = from.X + along * ux - lateral * uz;
            nz = from.Z + along * uz + lateral * ux;
        }

        /// <summary>pedestrianMotion: ground speed and facing from two positions.</summary>
        public static void PedestrianMotion(double bx, double bz, double ax, double az, double dt, double facing, out double speed, out bool moving, out double yaw)
        {
            double x = ax - bx, z = az - bz;
            speed = dt > 0 ? JsMath.Hypot(x, z) / dt : 0;
            moving = speed > 0.01;
            yaw = speed > 0.01 ? Math.Atan2(x, z) : facing;
        }
    }
}
