using UnityEngine;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>
    /// The browser build's frame (three.js: right-handed, +Y up) against Unity's (left-handed, +Y up): a mirror in x. A point or
    /// a free vector maps by negating x; a rotation (and an angular velocity, an axis) by negating its y and z parts. The chassis
    /// solver runs in the JS frame so its numbers are the goldens' numbers; this is the only place the frames meet.
    /// </summary>
    public static class JsMirror
    {
        public static Vec3 ToJs(Vector3 v) => new Vec3(-v.x, v.y, v.z);
        public static Vector3 ToUnity(Vec3 v) => new Vector3((float)-v.X, (float)v.Y, (float)v.Z);

        public static Quat ToJs(Quaternion q) => new Quat(q.x, -q.y, -q.z, q.w);
        public static Quaternion ToUnity(Quat q) => new Quaternion((float)q.X, (float)-q.Y, (float)-q.Z, (float)q.W);

        /// <summary>An axial vector (angular velocity, a rotation axis times angle).</summary>
        public static Vec3 AxialToJs(Vector3 w) => new Vec3(w.x, -w.y, -w.z);
        public static Vector3 AxialToUnity(Vec3 w) => new Vector3((float)w.X, (float)-w.Y, (float)-w.Z);

        /// <summary>A yaw (radians, atan2(x, z) heading) in one frame is minus the yaw in the other.</summary>
        public static double Yaw(double yaw) => -yaw;
    }
}
