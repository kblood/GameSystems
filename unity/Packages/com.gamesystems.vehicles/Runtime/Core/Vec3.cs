using System;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// A double-precision 3-vector with the operations of extensions/vehicle-dynamics/math.js, evaluated in the same order
    /// (right-handed, Y up, +Z forward as in the JS; the Unity adapter converts at its boundary).
    /// </summary>
    [Serializable]
    public readonly struct Vec3 : IEquatable<Vec3>
    {
        public readonly double X, Y, Z;

        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static readonly Vec3 Up = new Vec3(0, 1, 0);

        public double this[int i] => i == 0 ? X : i == 1 ? Y : i == 2 ? Z : throw new ArgumentOutOfRangeException(nameof(i));

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, double s) => new Vec3(a.X * s, a.Y * s, a.Z * s);

        public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static Vec3 Cross(Vec3 a, Vec3 b) =>
            new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        /// <summary>math.js norm: Math.hypot of the three components.</summary>
        public double Norm() => JsMath.Hypot(X, Y, Z);

        /// <summary>math.js unit: multiplies by 1 / norm (not a division per component).</summary>
        public Vec3 Unit() => this * (1 / Norm());

        /// <summary>The horizontal unit direction of a heading (radians about +Y, 0 = +Z).</summary>
        public static Vec3 Horizontal(double heading) => new Vec3(Math.Sin(heading), 0, Math.Cos(heading));

        public bool Equals(Vec3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is Vec3 other && Equals(other);
        public override int GetHashCode() => (X, Y, Z).GetHashCode();
        public override string ToString() => $"[{X:R}, {Y:R}, {Z:R}]";
    }

    /// <summary>A unit quaternion [x, y, z, w] with the helpers of extensions/vehicle-dynamics/math.js.</summary>
    [Serializable]
    public readonly struct Quat : IEquatable<Quat>
    {
        public readonly double X, Y, Z, W;

        public Quat(double x, double y, double z, double w) { X = x; Y = y; Z = z; W = w; }

        public static readonly Quat Identity = new Quat(0, 0, 0, 1);

        private Vec3 Axis => new Vec3(X, Y, Z);

        /// <summary>Rotation about +Y by an angle (radians).</summary>
        public static Quat Yaw(double angle) => new Quat(0, Math.Sin(angle / 2), 0, Math.Cos(angle / 2));

        public Quat Inverse() => new Quat(-X, -Y, -Z, W);

        public Vec3 Rotate(Vec3 v)
        {
            Vec3 axis = Axis, t = Vec3.Cross(axis, v) * 2;
            return v + (t * W + Vec3.Cross(axis, t));
        }

        /// <summary>math.js multiplyQuaternion(a, b): a after b.</summary>
        public static Quat Multiply(Quat a, Quat b)
        {
            Vec3 xyz = a.Axis * b.W + b.Axis * a.W + Vec3.Cross(a.Axis, b.Axis);
            return new Quat(xyz.X, xyz.Y, xyz.Z, a.W * b.W - Vec3.Dot(a.Axis, b.Axis));
        }

        /// <summary>The rotation an angular velocity turns through in dt.</summary>
        public static Quat Spin(Vec3 angular, double dt)
        {
            double rate = angular.Norm();
            if (rate < 1e-12) return Identity;
            double halfAngle = rate * dt / 2;
            Vec3 v = angular * (Math.Sin(halfAngle) / rate);
            return new Quat(v.X, v.Y, v.Z, Math.Cos(halfAngle));
        }

        /// <summary>
        /// The heading (radians about +Y, 0 = +Z) of the rotated forward axis; when that axis is vertical (a car on its nose),
        /// the heading of the rotated right axis, which is still horizontal.
        /// </summary>
        public double Heading()
        {
            Vec3 forward = Rotate(new Vec3(0, 0, 1));
            if (JsMath.Hypot(forward.X, forward.Z) > 1e-6) return Math.Atan2(forward.X, forward.Z);
            Vec3 right = Rotate(new Vec3(1, 0, 0));
            return Math.Atan2(-right.Z, right.X);
        }

        public double Norm() => Math.Sqrt(X * X + Y * Y + Z * Z + W * W);

        public bool Equals(Quat other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);
        public override bool Equals(object obj) => obj is Quat other && Equals(other);
        public override int GetHashCode() => (X, Y, Z, W).GetHashCode();
        public override string ToString() => $"[{X:R}, {Y:R}, {Z:R}, {W:R}]";
    }
}
