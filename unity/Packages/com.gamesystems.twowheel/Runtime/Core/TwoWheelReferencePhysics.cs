using GameSystems.Vehicles;

namespace GameSystems.TwoWheel
{
    /// <summary>A planar rigid body and a flat ground ray implementation. Uses the same loads as the Unity rig.</summary>
    public sealed class TwoWheelReferencePhysics : IVehiclePhysics
    {
        Vec3 force, torque;

        public TwoWheelSolver Solver { get; }
        public Vec3 CenterPosition { get; private set; }
        public Vec3 Velocity { get; private set; }
        public double YawRad { get; private set; }
        public double YawRateRadS { get; private set; }
        public double ForwardSpeedMps => Vec3.Dot(Velocity, Vec3.Horizontal(YawRad));
        public double LateralSpeedMps => Vec3.Dot(Velocity, Vec3.Cross(Vec3.Up, Vec3.Horizontal(YawRad)));
        public TwoWheelOutput Output => Solver.Output;
        public BodyPose ModelPose
        {
            get
            {
                Quat rotation = Quat.Yaw(YawRad);
                return new BodyPose(CenterPosition - rotation.Rotate(Solver.Spec.ComM), rotation);
            }
        }

        public TwoWheelReferencePhysics(TwoWheelSpec spec)
        {
            Solver = new TwoWheelSolver(spec);
            Reset();
        }

        public void Reset(double speedMps = 0, double? leanRad = null, double yawRad = 0)
        {
            YawRad = yawRad;
            YawRateRadS = 0;
            CenterPosition = Quat.Yaw(yawRad).Rotate(Solver.Spec.ComM);
            Velocity = Vec3.Horizontal(yawRad) * speedMps;
            force = torque = Vec3.Zero;
            Solver.Reset(speedMps, leanRad);
        }

        public TwoWheelOutput Tick(in TwoWheelControls controls, double dt = TwoWheelSolver.FixedStep, double surfaceGrip = 1)
        {
            // The constructor and Reset share the same model origin and use the same motion input as the adapter.
            var velocity = new BodyVelocity(Velocity, new Vec3(0, YawRateRadS, 0));
            TwoWheelOutput next = Solver.Tick(controls, ModelPose, velocity, this, dt, surfaceGrip);
            next.ApplyForces(this, 1);
            torque += next.BodyTorqueNm;
            Velocity += new Vec3(force.X, 0, force.Z) * (dt / Solver.Spec.MassKg);
            YawRateRadS += torque.Y * dt / Solver.YawInertiaKgM2;
            YawRad += YawRateRadS * dt;
            CenterPosition += Velocity * dt;
            force = torque = Vec3.Zero;
            return next;
        }

        public bool Raycast(Vec3 from, Vec3 to, RayFilter filter, out RayHit hit)
        {
            hit = default;
            if (from.Y < 0 || to.Y > 0 || to.Y >= from.Y) return false;
            Vec3 segment = to - from;
            double fraction = -from.Y / segment.Y;
            hit = new RayHit { Point = from + segment * fraction, Normal = Vec3.Up, Fraction = fraction, DistanceM = segment.Norm() * fraction };
            return true;
        }

        public Vec3 LinearVelocity(int handle) => handle == 1 ? Velocity : Vec3.Zero;

        public void ApplyForce(int handle, Vec3 value)
        {
            if (handle == 1) force += value;
        }

        public void ApplyForce(int handle, Vec3 value, Vec3 point)
        {
            if (handle != 1) return;
            force += value;
            torque += Vec3.Cross(point - CenterPosition, value);
        }
    }
}
