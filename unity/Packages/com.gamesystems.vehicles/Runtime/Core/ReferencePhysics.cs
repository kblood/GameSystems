using System;
using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// The reference rigid-body physics the JS goldens run on: webxr-demo/tests/helpers/vehicle-dynamics-physics.js (forces and
    /// torques accumulated per step, gravity, semi-implicit Euler, a scalar inertia equal to the mass, no collisions), with terrain
    /// made of bounded planes. It exists to check the solver against the JS bit for bit in dotnet test and EditMode; the game runs the
    /// solver on PhysX.
    /// </summary>
    public sealed class ReferencePhysics : IVehiclePhysics
    {
        /// <summary>A ground plane, used where its hit lies within [ZMin, ZMax) (NaN = unbounded).</summary>
        public readonly struct Plane
        {
            public readonly Vec3 Point, Normal;
            public readonly double ZMin, ZMax;

            public Plane(Vec3 point, Vec3 normal, double zMin = double.NaN, double zMax = double.NaN)
            {
                Point = point; Normal = normal; ZMin = zMin; ZMax = zMax;
            }
        }

        private sealed class Body
        {
            public double Mass;
            public Vec3 Position, Linear, Angular, Force, Torque;
            public Quat Rotation;
        }

        private readonly Dictionary<int, Body> bodies = new Dictionary<int, Body>();
        private readonly List<Plane> planes = new List<Plane>();
        private int next = 1;

        public double Gravity = 9.81;
        public long Ticks { get; private set; }
        public int Rays { get; private set; }

        public ReferencePhysics(IEnumerable<Plane> terrain = null)
        {
            if (terrain != null) planes.AddRange(terrain);
        }

        /// <summary>Flat ground at y = 0, exactly what the JS helper's raycast returns.</summary>
        public static ReferencePhysics Flat() => new ReferencePhysics(new[] { new Plane(Vec3.Zero, Vec3.Up) });

        public IList<Plane> Terrain => planes;

        public int AddBody(double mass, BodyPose pose, Vec3 linear, Vec3 angular)
        {
            int handle = next++;
            bodies[handle] = new Body { Mass = mass, Position = pose.Position, Rotation = pose.Rotation, Linear = linear, Angular = angular };
            return handle;
        }

        public void Remove(int handle) => bodies.Remove(handle);

        public BodyPose Pose(int handle)
        {
            Body b = bodies[handle];
            return new BodyPose(b.Position, b.Rotation);
        }

        public BodyVelocity Velocity(int handle)
        {
            Body b = bodies[handle];
            return new BodyVelocity(b.Linear, b.Angular);
        }

        public void SetVelocity(int handle, Vec3 linear, Vec3 angular)
        {
            Body b = bodies[handle];
            b.Linear = linear;
            b.Angular = angular;
        }

        public Vec3 LinearVelocity(int handle) => bodies[handle].Linear;

        public void ApplyForce(int handle, Vec3 force)
        {
            Body b = bodies[handle];
            b.Force = b.Force + force;
        }

        public void ApplyForce(int handle, Vec3 force, Vec3 point)
        {
            Body b = bodies[handle];
            b.Force = b.Force + force;
            b.Torque = b.Torque + Vec3.Cross(point - b.Position, force);
        }

        public bool Raycast(Vec3 from, Vec3 to, RayFilter filter, out RayHit hit)
        {
            Rays++;
            Vec3 ray = to - from;
            hit = default;
            bool found = false;
            foreach (Plane plane in planes)
            {
                double denom = Vec3.Dot(ray, plane.Normal);
                if (!(denom < 0)) continue;
                double fraction = Vec3.Dot(plane.Point - from, plane.Normal) / denom;
                if (fraction < 0 || fraction > 1) continue;
                Vec3 point = from + ray * fraction;
                if ((!double.IsNaN(plane.ZMin) && point.Z < plane.ZMin) || (!double.IsNaN(plane.ZMax) && point.Z >= plane.ZMax)) continue;
                if (found && fraction >= hit.Fraction) continue;
                hit = new RayHit { Point = point, Normal = plane.Normal, Handle = 0, Fraction = fraction, DistanceM = ray.Norm() * fraction };
                found = true;
            }
            return found;
        }

        /// <summary>One step: v += (g + F/m) dt, w += T/m dt, x += v dt, q = spin(w, dt) q; accumulators cleared.</summary>
        public void StepFixed(double dt)
        {
            Ticks++;
            foreach (Body b in bodies.Values)
            {
                b.Linear = b.Linear + (new Vec3(0, -Gravity * dt, 0) + b.Force * (dt / b.Mass));
                b.Angular = b.Angular + b.Torque * (dt / b.Mass);
                b.Position = b.Position + b.Linear * dt;
                b.Rotation = Quat.Multiply(Quat.Spin(b.Angular, dt), b.Rotation);
                b.Force = Vec3.Zero;
                b.Torque = Vec3.Zero;
            }
        }
    }
}
