using System;

namespace GameSystems.Vehicles
{
    /// <summary>Collision filter of a ray: the GameSystems physics adapter's { group, mask, ignore }.</summary>
    [Serializable]
    public sealed class RayFilter
    {
        public int Group;
        public int Mask = -1;
        /// <summary>Body handle the ray skips (0 = none).</summary>
        public int Ignore;
    }

    /// <summary>A ray hit: point and unit normal in world space, the body hit (0 = static), fraction along the ray and distance.</summary>
    public struct RayHit
    {
        public Vec3 Point, Normal;
        public int Handle;
        public double Fraction, DistanceM;
    }

    /// <summary>Pose of a rigid body's centre of mass.</summary>
    public struct BodyPose
    {
        public Vec3 Position;
        public Quat Rotation;

        public BodyPose(Vec3 position, Quat rotation) { Position = position; Rotation = rotation; }
    }

    /// <summary>Linear (m/s) and angular (rad/s) velocity of a rigid body, world space.</summary>
    public struct BodyVelocity
    {
        public Vec3 Linear, Angular;

        public BodyVelocity(Vec3 linear, Vec3 angular) { Linear = linear; Angular = angular; }
    }

    /// <summary>
    /// What the chassis solver needs from a physics engine: the subset of the GameSystems physics adapter that solver.js calls.
    /// Handles are non-zero integers; 0 means "no body" (static ground). The Unity adapter implements this over PhysX.
    /// </summary>
    public interface IVehiclePhysics
    {
        /// <summary>The first hit along the segment from..to, honouring the filter; false when nothing is hit.</summary>
        bool Raycast(Vec3 from, Vec3 to, RayFilter filter, out RayHit hit);

        /// <summary>Linear velocity of a body (used for moving ground under a tyre and for impact probes).</summary>
        Vec3 LinearVelocity(int handle);

        /// <summary>A force through the centre of mass for the next physics step.</summary>
        void ApplyForce(int handle, Vec3 force);

        /// <summary>A force at a world point for the next physics step.</summary>
        void ApplyForce(int handle, Vec3 force, Vec3 point);
    }
}
