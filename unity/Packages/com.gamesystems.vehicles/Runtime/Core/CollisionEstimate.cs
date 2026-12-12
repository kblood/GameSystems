using System;
using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>A 3 x 3 matrix (row major), for a body's world-space inverse inertia.</summary>
    public readonly struct Mat3
    {
        public readonly double M00, M01, M02, M10, M11, M12, M20, M21, M22;

        public Mat3(double m00, double m01, double m02, double m10, double m11, double m12, double m20, double m21, double m22)
        {
            M00 = m00; M01 = m01; M02 = m02; M10 = m10; M11 = m11; M12 = m12; M20 = m20; M21 = m21; M22 = m22;
        }

        public static readonly Mat3 Zero = new Mat3(0, 0, 0, 0, 0, 0, 0, 0, 0);

        public Vec3 Multiply(Vec3 v) => new Vec3(M00 * v.X + M01 * v.Y + M02 * v.Z, M10 * v.X + M11 * v.Y + M12 * v.Z,
            M20 * v.X + M21 * v.Y + M22 * v.Z);

        /// <summary>R diag(d) R^T for the rotation <paramref name="rotation"/>: a principal inverse inertia turned into the world.</summary>
        public static Mat3 RotatedDiagonal(Quat rotation, Vec3 diagonal)
        {
            Vec3 c0 = rotation.Rotate(new Vec3(1, 0, 0)), c1 = rotation.Rotate(new Vec3(0, 1, 0)), c2 = rotation.Rotate(new Vec3(0, 0, 1));
            double E(double a0, double a1, double a2, double b0, double b1, double b2) =>
                a0 * diagonal.X * b0 + a1 * diagonal.Y * b1 + a2 * diagonal.Z * b2;
            return new Mat3(
                E(c0.X, c1.X, c2.X, c0.X, c1.X, c2.X), E(c0.X, c1.X, c2.X, c0.Y, c1.Y, c2.Y), E(c0.X, c1.X, c2.X, c0.Z, c1.Z, c2.Z),
                E(c0.Y, c1.Y, c2.Y, c0.X, c1.X, c2.X), E(c0.Y, c1.Y, c2.Y, c0.Y, c1.Y, c2.Y), E(c0.Y, c1.Y, c2.Y, c0.Z, c1.Z, c2.Z),
                E(c0.Z, c1.Z, c2.Z, c0.X, c1.X, c2.X), E(c0.Z, c1.Z, c2.Z, c0.Y, c1.Y, c2.Y), E(c0.Z, c1.Z, c2.Z, c0.Z, c1.Z, c2.Z));
        }
    }

    /// <summary>
    /// Jolt's EstimateCollisionResponse (Jolt/Physics/Collision/EstimateCollisionResponse.cpp), which the browser host calls for a
    /// car's contacts (extensions/host/physics-jolt.js: bodies made with collisionImpulse): the impulse that would stop the closing
    /// velocity at every point of a manifold, solved by sequential impulses from the bodies' velocities before the step, with
    /// friction (Coulomb, the combined coefficient) and restitution. Its sum is the crash impulse, so a car hitting a wall reports
    /// the whole crash on the tick the contact appears, whatever the solver then does over the next ticks (PhysX's speculative
    /// contacts spread one wall stop over three ticks; Jolt's estimate does not). World frame, any handedness.
    /// </summary>
    public static class CollisionEstimate
    {
        /// <summary>A body as the estimate sees it: inverse mass and world inverse inertia (zero for static and kinematic bodies).</summary>
        public struct Body
        {
            public double InverseMass;
            public Mat3 InverseInertia;
            public Vec3 Centre, Linear, Angular;

            public static Body Static => new Body { InverseInertia = Mat3.Zero };
        }

        struct Axis
        {
            public Vec3 R1xAxis, R2xAxis, InvI1R1xAxis, InvI2R2xAxis;
            public double EffectiveMass, Bias;

            public void Initialize(Vec3 r1, Vec3 r2, Vec3 axis, in Body b1, in Body b2)
            {
                R1xAxis = Vec3.Cross(r1, axis);
                R2xAxis = Vec3.Cross(r2, axis);
                InvI1R1xAxis = b1.InverseInertia.Multiply(R1xAxis);
                InvI2R2xAxis = b2.InverseInertia.Multiply(R2xAxis);
                EffectiveMass = 1.0 / (b1.InverseMass + Vec3.Dot(InvI1R1xAxis, R1xAxis) + b2.InverseMass + Vec3.Dot(InvI2R2xAxis, R2xAxis));
                Bias = 0;
            }

            public double Lambda(Vec3 axis, Vec3 v1, Vec3 w1, Vec3 v2, Vec3 w2) =>
                EffectiveMass * (Vec3.Dot(axis, v1 - v2) + Vec3.Dot(R1xAxis, w1) - Vec3.Dot(R2xAxis, w2) - Bias);

            public void Apply(Vec3 axis, double lambda, in Body b1, in Body b2, ref Vec3 v1, ref Vec3 w1, ref Vec3 v2, ref Vec3 w2)
            {
                v1 = v1 - axis * (lambda * b1.InverseMass);
                w1 = w1 - InvI1R1xAxis * lambda;
                v2 = v2 + axis * (lambda * b2.InverseMass);
                w2 = w2 + InvI2R2xAxis * lambda;
            }
        }

        // Scratch for one call at a time per thread (no allocation per contact).
        [ThreadStatic] static Axis[] pool;
        [ThreadStatic] static double[] values;

        /// <summary>Jolt's Vec3::GetNormalizedPerpendicular.</summary>
        public static Vec3 Perpendicular(Vec3 n)
        {
            if (Math.Abs(n.X) > Math.Abs(n.Y))
            {
                double length = Math.Sqrt(n.X * n.X + n.Z * n.Z);
                return new Vec3(n.Z / length, 0, -n.X / length);
            }
            double l = Math.Sqrt(n.Y * n.Y + n.Z * n.Z);
            return new Vec3(0, n.Z / l, -n.Y / l);
        }

        /// <summary>
        /// The summed normal impulse (N s) of a manifold between <paramref name="b1"/> and <paramref name="b2"/>: <paramref name="points"/>
        /// (world), <paramref name="normal"/> the unit normal from body 1 towards body 2 (out of the car). <paramref name="impulses"/>,
        /// when given (at least as long as the points), receives each point's normal impulse.
        /// </summary>
        public static double Total(in Body b1, in Body b2, IReadOnlyList<Vec3> points, Vec3 normal, double friction, double restitution,
            double minVelocityForRestitution = 1.0, int iterations = 10, double[] impulses = null)
        {
            int count = points.Count;
            if (count == 0) return 0;
            Vec3 t1 = Perpendicular(normal), t2 = Vec3.Cross(normal, t1);
            Vec3 v1 = b1.Linear, w1 = b1.Angular, v2 = b2.Linear, w2 = b2.Angular;
            if (pool == null || pool.Length < 3 * count)
            {
                int size = Math.Max(8, count);
                pool = new Axis[size * 3];
                values = new double[size * 3];
            }
            Axis[] contact = pool;
            double[] normalImpulse = values;
            int a1 = count, a2 = 2 * count;
            Array.Clear(values, 0, 3 * count);
            for (int c = 0; c < count; c++)
            {
                Vec3 r1 = points[c] - b1.Centre, r2 = points[c] - b2.Centre;
                contact[c].Initialize(r1, r2, normal, b1, b2);
                if (restitution > 0)
                {
                    Vec3 relative = v2 + Vec3.Cross(w2, r2) - v1 - Vec3.Cross(w1, r1);
                    double normalVelocity = Vec3.Dot(relative, normal);
                    if (normalVelocity < -minVelocityForRestitution) contact[c].Bias = restitution * normalVelocity;
                }
                if (friction > 0)
                {
                    pool[a1 + c].Initialize(r1, r2, t1, b1, b2);
                    pool[a2 + c].Initialize(r1, r2, t2, b1, b2);
                }
            }
            int passes = friction <= 0 && count == 1 ? 1 : iterations;
            for (int iteration = 0; iteration < passes; iteration++)
            {
                // friction first (not on the first pass: no contact impulse yet to bound it)
                if (friction > 0 && iteration > 0)
                    for (int c = 0; c < count; c++)
                    {
                        double lambda1 = values[a1 + c] + pool[a1 + c].Lambda(t1, v1, w1, v2, w2);
                        double lambda2 = values[a2 + c] + pool[a2 + c].Lambda(t2, v1, w1, v2, w2);
                        double max = friction * normalImpulse[c];
                        double square = lambda1 * lambda1 + lambda2 * lambda2;
                        if (square > max * max)
                        {
                            double scale = max / Math.Sqrt(square);
                            lambda1 *= scale;
                            lambda2 *= scale;
                        }
                        pool[a1 + c].Apply(t1, lambda1 - values[a1 + c], b1, b2, ref v1, ref w1, ref v2, ref w2);
                        pool[a2 + c].Apply(t2, lambda2 - values[a2 + c], b1, b2, ref v1, ref w1, ref v2, ref w2);
                        values[a1 + c] = lambda1;
                        values[a2 + c] = lambda2;
                    }
                for (int c = 0; c < count; c++)
                {
                    double total = Math.Max(0, normalImpulse[c] + contact[c].Lambda(normal, v1, w1, v2, w2));
                    contact[c].Apply(normal, total - normalImpulse[c], b1, b2, ref v1, ref w1, ref v2, ref w2);
                    normalImpulse[c] = total;
                }
            }
            double sum = 0;
            for (int c = 0; c < count; c++)
            {
                sum += normalImpulse[c];
                if (impulses != null && c < impulses.Length) impulses[c] = normalImpulse[c];
            }
            return sum;
        }
    }
}
