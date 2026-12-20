using System;

namespace GameSystems.Smashables
{
    /// <summary>
    /// A car's footprint on the ground swept along its travel, against a prop's footprint (a capsule: a segment widened by a radius),
    /// in any flat frame (x, z). The car is a box: centre, unit forward (its right is (fz, -fx)), half width and half length. Its sweep
    /// over <c>seconds</c> at (vx, vz) is the box that holds the start and the end: shifted by half the travel and grown by half the
    /// travel along each of the box's own axes. The JS kit's trigger() looks one step ahead the same way.
    /// </summary>
    public readonly struct CarBox
    {
        public readonly double X, Z, Fx, Fz, HalfWidth, HalfLength;

        public CarBox(double x, double z, double fx, double fz, double halfWidth, double halfLength)
        {
            double n = Math.Sqrt(fx * fx + fz * fz);
            if (n > 1e-9) { fx /= n; fz /= n; } else { fx = 0; fz = 1; }
            X = x; Z = z; Fx = fx; Fz = fz; HalfWidth = halfWidth; HalfLength = halfLength;
        }

        /// <summary>This box swept over <paramref name="seconds"/> of travel at (<paramref name="vx"/>, <paramref name="vz"/>), padded by <paramref name="pad"/>.</summary>
        public CarBox Swept(double vx, double vz, double seconds, double pad)
        {
            double dx = vx * seconds, dz = vz * seconds;
            double along = dx * Fx + dz * Fz, across = dx * Fz - dz * Fx;
            return new CarBox(X + dx / 2, Z + dz / 2, Fx, Fz, HalfWidth + Math.Abs(across) / 2 + pad, HalfLength + Math.Abs(along) / 2 + pad);
        }

        /// <summary>(x, z) in the box's frame: across (to its right) and along (forward).</summary>
        public void Local(double x, double z, out double across, out double along)
        {
            double dx = x - X, dz = z - Z;
            along = dx * Fx + dz * Fz;
            across = dx * Fz - dz * Fx;
        }

        /// <summary>How far (m) a point lies outside the box (0 inside).</summary>
        public double Distance(double x, double z)
        {
            Local(x, z, out double across, out double along);
            double ex = Math.Max(0, Math.Abs(across) - HalfWidth), ez = Math.Max(0, Math.Abs(along) - HalfLength);
            return Math.Sqrt(ex * ex + ez * ez);
        }
    }

    public static class SweptFootprint
    {
        /// <summary>
        /// Does the box touch a prop at (<paramref name="x"/>, <paramref name="z"/>) whose footprint is a segment of half length
        /// <paramref name="halfLength"/> along (<paramref name="ax"/>, <paramref name="az"/>) widened by <paramref name="radius"/>?
        /// The segment is sampled every radius/2 or closer, so a capsule is found to within a few centimetres.
        /// </summary>
        public static bool Touches(in CarBox box, double x, double z, double ax, double az, double halfLength, double radius) =>
            Clearance(box, x, z, ax, az, halfLength, radius) <= 0;

        /// <summary>The gap (m) between the box and the prop's footprint; 0 or less where they touch.</summary>
        public static double Clearance(in CarBox box, double x, double z, double ax, double az, double halfLength, double radius)
        {
            if (!(halfLength > 1e-6)) return box.Distance(x, z) - radius;
            double n = Math.Sqrt(ax * ax + az * az);
            if (n > 1e-9) { ax /= n; az /= n; } else { ax = 1; az = 0; }
            int steps = Math.Max(2, (int)Math.Ceiling(2 * halfLength / Math.Max(0.05, radius * 0.5)));
            double best = double.PositiveInfinity;
            for (int i = 0; i <= steps; i++)
            {
                double t = -halfLength + 2 * halfLength * i / steps;
                best = Math.Min(best, box.Distance(x + ax * t, z + az * t));
            }
            return best - radius;
        }

        /// <summary>Does <paramref name="box"/> touch a prop of <paramref name="kind"/> at (x, z) facing (ax, az) (its yaw's axis)?</summary>
        public static bool Touches(in CarBox box, SmashKind kind, double x, double z, double ax, double az)
        {
            var k = SmashKinds.Of(kind);
            return Touches(box, x, z, ax, az, k.HalfLength, k.Radius);
        }
    }
}
