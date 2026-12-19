using System;

namespace GameSystems.Parking
{
    /// <summary>Plane geometry for parked cars, JS frame (x east, z south, yaw = atan2(dx, dz)): a car's footprint as four corners
    /// and a separating-axis overlap test against convex polygons (a junction, a crossing), so the host and its tests can check
    /// that no slot or car touches a place it must keep clear.</summary>
    public static class SlotGeometry
    {
        /// <summary>The browser's CAR_SIZE: width and length of the footprint a slot is cut for.</summary>
        public const double CarWidth = 1.9, CarLength = 4.8;

        /// <summary>The corners of a width x length rectangle centred on (x, z), its length along yaw, as x0, z0, x1, z1...</summary>
        public static double[] Footprint(double x, double z, double yaw, double width = CarWidth, double length = CarLength)
        {
            double fx = Math.Sin(yaw), fz = Math.Cos(yaw), rx = fz, rz = -fx, hw = width / 2, hl = length / 2;
            return new[]
            {
                x + fx * hl + rx * hw, z + fz * hl + rz * hw,
                x + fx * hl - rx * hw, z + fz * hl - rz * hw,
                x - fx * hl - rx * hw, z - fz * hl - rz * hw,
                x - fx * hl + rx * hw, z - fz * hl + rz * hw,
            };
        }

        /// <summary>True when the convex polygons a and b (flat x, z pairs) overlap, with b grown by <paramref name="pad"/> metres
        /// (negative shrinks it). Touching counts as overlapping.</summary>
        public static bool Overlaps(double[] a, double[] b, double pad = 0)
        {
            return !Separated(a, b, a, pad) && !Separated(a, b, b, pad);
        }

        /// <summary>How far apart two convex polygons are along the best separating axis of either: positive when they are
        /// clear of each other (the gap, a lower bound of the true distance), negative when they overlap.</summary>
        public static double Clearance(double[] a, double[] b)
        {
            return Math.Max(Gap(a, b, a), Gap(a, b, b));
        }

        static bool Separated(double[] a, double[] b, double[] edges, double pad)
        {
            int n = edges.Length / 2;
            for (int i = 0; i < n; i++)
            {
                double ax, az;
                if (!Normal(edges, i, n, out ax, out az)) continue;
                Project(a, ax, az, out double a0, out double a1);
                Project(b, ax, az, out double b0, out double b1);
                if (a1 < b0 - pad || b1 + pad < a0) return true;
            }
            return false;
        }

        static double Gap(double[] a, double[] b, double[] edges)
        {
            int n = edges.Length / 2; double best = double.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                if (!Normal(edges, i, n, out double ax, out double az)) continue;
                Project(a, ax, az, out double a0, out double a1);
                Project(b, ax, az, out double b0, out double b1);
                best = Math.Max(best, Math.Max(b0 - a1, a0 - b1));
            }
            return best;
        }

        static bool Normal(double[] poly, int i, int n, out double nx, out double nz)
        {
            int j = (i + 1) % n;
            nx = poly[j * 2 + 1] - poly[i * 2 + 1]; nz = poly[i * 2] - poly[j * 2];
            double len = Math.Sqrt(nx * nx + nz * nz);
            if (len < 1e-9) return false;
            nx /= len; nz /= len; return true;
        }

        static void Project(double[] poly, double nx, double nz, out double lo, out double hi)
        {
            lo = double.PositiveInfinity; hi = double.NegativeInfinity;
            for (int i = 0; i < poly.Length; i += 2) { double d = poly[i] * nx + poly[i + 1] * nz; if (d < lo) lo = d; if (d > hi) hi = d; }
        }
    }
}
