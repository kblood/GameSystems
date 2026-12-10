using System;

namespace GameSystems.Core
{
    /// <summary>
    /// The one conversion between the JS world frame (three.js: right-handed, y up, metres, yaw = atan2(x, z) so yaw 0 faces
    /// +z) and Unity's left-handed, y-up frame. x is negated, y and z are kept; a heading mirrors to -yaw, so a point one metre
    /// along a JS yaw lands one metre along the Unity yaw (Unity's rotation of +z by θ about y is (sin θ, 0, cos θ)).
    /// The mapping is its own inverse. Every importer and port that reads JS data converts here, once.
    /// </summary>
    public static class JsFrame
    {
        public const double RadToDeg = 180.0 / Math.PI;

        public static void ToUnity(double jsX, double jsY, double jsZ, out double x, out double y, out double z)
        {
            x = -jsX;
            y = jsY;
            z = jsZ;
        }

        public static void FromUnity(double x, double y, double z, out double jsX, out double jsY, out double jsZ)
        {
            jsX = -x;
            jsY = y;
            jsZ = z;
        }

        /// <summary>JS yaw (radians, atan2(x, z)) to Unity yaw (radians about +y, wrapped to [-π, π)).</summary>
        public static double YawToUnity(double jsYaw) => WrapRadians(-jsYaw);

        /// <summary>Unity yaw (radians) back to the JS yaw (radians, wrapped to [-π, π)).</summary>
        public static double YawFromUnity(double yaw) => WrapRadians(-yaw);

        /// <summary>JS yaw (radians) to the Unity Euler y angle in degrees, wrapped to [-180, 180).</summary>
        public static double YawToUnityDegrees(double jsYaw) => YawToUnity(jsYaw) * RadToDeg;

        /// <summary>An axis-aligned JS rectangle [x0, z0, x1, z1] (x0 &lt;= x1) as the Unity rectangle with x0 &lt;= x1.</summary>
        public static void RectToUnity(double x0, double z0, double x1, double z1, out double ux0, out double uz0, out double ux1, out double uz1)
        {
            ux0 = -Math.Max(x0, x1);
            ux1 = -Math.Min(x0, x1);
            uz0 = Math.Min(z0, z1);
            uz1 = Math.Max(z0, z1);
        }

        /// <summary>Signed difference a - b of two angles in radians, in [-π, π).</summary>
        public static double AngleDelta(double a, double b) => WrapRadians(a - b);

        public static double WrapRadians(double angle)
        {
            double twoPi = 2 * Math.PI;
            double r = (angle + Math.PI) % twoPi;
            if (r < 0) r += twoPi;
            return r - Math.PI;
        }
    }
}
