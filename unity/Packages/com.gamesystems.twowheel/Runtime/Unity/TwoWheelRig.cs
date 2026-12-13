using System;
using GameSystems.Vehicles;
using GameSystems.Vehicles.Unity;
using UnityEngine;

namespace GameSystems.TwoWheel.Unity
{
    public enum TwoWheelNode { Steer_F, Fork_Lower, Swingarm, Wheel_F, Wheel_R, Crank, Pedal_L, Pedal_R }

    /// <summary>Script-clock adapter for a unit-scale Rigidbody whose origin is the model ground origin.</summary>
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class TwoWheelRig : MonoBehaviour
    {
        const double ToDegrees = 180 / Math.PI;
        int handle;
        Pose previousBody, currentBody;
        TwoWheelOutput previous, current;

        public Rigidbody Body { get; private set; }
        public PhysxVehiclePhysics PhysicsAdapter { get; private set; }
        public TwoWheelSolver Solver { get; private set; }
        public TwoWheelSpec Spec => Solver.Spec;
        public TwoWheelControls Controls { get; set; }
        public double SurfaceGrip { get; set; } = 1;
        public TwoWheelOutput Output => Solver.Output;
        /// <summary>
        /// Crown radius of each tyre's cross-section (m). The model leans about the ground line under the body origin, which
        /// would sink a round-section tyre by crown x (1 - cos lean); <see cref="ModelPose"/> raises each axle by that much so
        /// the leaned tyre stays on the road. Build sets half the tyre width (a fully round section); hosts whose tyre mesh has
        /// a flatter or rounder crown set their own.
        /// </summary>
        public double FrontCrownRadiusM { get; set; }
        public double RearCrownRadiusM { get; set; }

        /// <summary>Uses the colliders installed by the host. Model descendants animated by NodePose should be visual only.</summary>
        public void Build(string specJson, PhysxVehiclePhysics physics, int groundLayerMask = -1) =>
            Build(TwoWheelSpec.Parse(specJson), physics, groundLayerMask);

        public void Build(TwoWheelSpec spec, PhysxVehiclePhysics physics, int groundLayerMask = -1)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (physics == null) throw new ArgumentNullException(nameof(physics));
            PhysicsAdapter?.Unregister(Body);
            Body = GetComponent<Rigidbody>();
            Body.mass = (float)spec.MassKg;
            Body.centerOfMass = JsMirror.ToUnity(spec.ComM);
            Body.interpolation = RigidbodyInterpolation.None;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            Body.useGravity = true;
            Body.linearDamping = 0;
            Body.angularDamping = 0;
            PhysicsAdapter = physics;
            handle = physics.Register(Body);
            Solver = new TwoWheelSolver(spec, new RayFilter { Ignore = handle, Mask = groundLayerMask });
            FrontCrownRadiusM = spec.FrontTyreWidthM * 0.5;
            RearCrownRadiusM = spec.RearTyreWidthM * 0.5;
            // The two ray springs provide pitch support. Keep the yaw inertia consistent with the reference.
            float pitchInertia = (float)(spec.MassKg * spec.WheelbaseM * spec.WheelbaseM * 0.22);
            Body.inertiaTensorRotation = Quaternion.identity;
            Body.inertiaTensor = new Vector3(pitchInertia, (float)Solver.YawInertiaKgM2, pitchInertia * 0.5f);
            Place(Body.position, Body.rotation);
        }

        public void Place(Vector3 modelOrigin, Quaternion bodyRotation, double signedSpeedMps = 0)
        {
            Body.position = modelOrigin;
            Body.rotation = WithoutRoll(bodyRotation);
            Body.linearVelocity = Body.rotation * Vector3.forward * (float)signedSpeedMps;
            Body.angularVelocity = Vector3.zero;
            Solver.Reset(signedSpeedMps);
            previousBody = currentBody = new Pose(Body.position, Body.rotation);
            previous = current = Solver.Output;
        }

        /// <summary>
        /// Rebases both visual interpolation samples by a world-space Unity displacement. A host's floating origin usually moves
        /// the body itself with the rest of the world (OpenCity's FloatingOrigin moves every Rigidbody, as VehicleRig.Shift
        /// expects); <paramref name="moveBody"/> has the rig move it too.
        /// </summary>
        public void Shift(Vector3 delta, bool moveBody = false)
        {
            if (moveBody) Body.position += delta;
            previousBody.position += delta;
            currentBody.position += delta;
        }

        /// <summary>Before the host's PhysX step, submit one fixed solver tick and apply its forces and torque.</summary>
        public void Tick(double dt)
        {
            ProjectBody();
            var pose = new BodyPose(JsMirror.ToJs(Body.position), JsMirror.ToJs(Body.rotation));
            var velocity = new BodyVelocity(JsMirror.ToJs(Body.linearVelocity), JsMirror.AxialToJs(Body.angularVelocity));
            TwoWheelOutput step = Solver.Tick(Controls, pose, velocity, PhysicsAdapter, dt, SurfaceGrip);
            step.ApplyForces(PhysicsAdapter, handle);
            Body.AddTorque(JsMirror.AxialToUnity(step.BodyTorqueNm), ForceMode.Force);
        }

        /// <summary>After the host's PhysX step, strip roll and capture the new interpolation sample.</summary>
        public void AfterSimulate()
        {
            ProjectBody();
            previousBody = currentBody;
            currentBody = new Pose(Body.position, Body.rotation);
            previous = current;
            current = Solver.Output;
        }

        /// <summary>For externally relayed collision impulses. Rigidbody collision callbacks also report impacts.</summary>
        public void ReportImpact(double impulseNs, double frontalFraction = 1) => Solver?.ReportImpact(impulseNs, frontalFraction);

        void OnCollisionEnter(Collision collision) => ReportCollision(collision);
        void OnCollisionStay(Collision collision) => ReportCollision(collision);

        void ReportCollision(Collision collision)
        {
            if (Solver == null) return;
            // Purely vertical impulses support the bike or land it; horizontal impulses can throw the rider.
            Vector3 impulse = Vector3.ProjectOnPlane(collision.impulse, Vector3.up);
            Vector3 forward = Vector3.ProjectOnPlane(Body.rotation * Vector3.forward, Vector3.up).normalized;
            double magnitude = impulse.magnitude;
            if (magnitude > 0)
                ReportImpact(magnitude, Math.Abs(Vector3.Dot(impulse, forward)) / magnitude);
        }

        void OnDestroy() => PhysicsAdapter?.Unregister(Body);

        /// <summary>Interpolated Unity world pose of the rendered model ground origin.</summary>
        public Pose ModelPose(float alpha)
        {
            float t = Mathf.Clamp01(alpha);
            var position = Vector3.Lerp(previousBody.position, currentBody.position, t);
            var body = Quaternion.Slerp(previousBody.rotation, currentBody.rotation, t);
            float lean = Degrees(previous.LeanRad, current.LeanRad, t);
            float pitch = Degrees(previous.PitchRad, current.PitchRad, t);
            Quaternion roll = Quaternion.AngleAxis(lean, Vector3.forward);
            Quaternion lift = Quaternion.AngleAxis(-pitch, Vector3.right);
            float contactZ = (float)(pitch > 0 ? Spec.RearAxle.Z : Spec.FrontAxle.Z);
            var pivot = new Vector3(0, 0, contactZ);
            // Crown: each axle rises by its tyre's crown x (1 - cos lean); the difference between the axles is a small pitch
            // about the body origin (midway between the contacts).
            double sag = 1 - Math.Cos(lean / ToDegrees);
            float riseF = (float)(FrontCrownRadiusM * sag), riseR = (float)(RearCrownRadiusM * sag);
            float span = (float)(Spec.FrontAxle.Z - Spec.RearAxle.Z);
            Quaternion crown = Quaternion.AngleAxis(-Mathf.Atan2(riseF - riseR, span) * Mathf.Rad2Deg, Vector3.right);
            Vector3 rise = Vector3.up * ((riseF + riseR) * 0.5f);
            return new Pose(position + body * (rise + pivot - lift * pivot), body * crown * lift * roll);
        }

        /// <summary>How far the crown lift raises the model's ground origin at a lean (m): the mean of both axles' lift.</summary>
        public double CrownLiftM(double leanRad) => (FrontCrownRadiusM + RearCrownRadiusM) * 0.5 * (1 - Math.Cos(leanRad));

        /// <summary>Interpolated local node pose given the imported node's original local rest pose.</summary>
        public Pose NodePose(TwoWheelNode node, float alpha, Pose rest)
        {
            float t = Mathf.Clamp01(alpha);
            switch (node)
            {
                case TwoWheelNode.Steer_F:
                    return Turn(rest, Vector3.up, -Degrees(previous.SteerRad, current.SteerRad, t));
                case TwoWheelNode.Fork_Lower:
                    return new Pose(rest.position + Vector3.up * (float)Mix(previous.Front.CompressionM, current.Front.CompressionM, t), rest.rotation);
                case TwoWheelNode.Swingarm:
                    if (Spec.IsBicycle) return rest;
                    Vec3 arm = Spec.RearAxle - Spec.SwingarmPivot;
                    double radius = Math.Sqrt(arm.Y * arm.Y + arm.Z * arm.Z);
                    double rise = Mix(previous.Rear.CompressionM, current.Rear.CompressionM, t);
                    double angle = Math.Asin(Math.Clamp((arm.Y + rise) / radius, -1, 1)) - Math.Asin(arm.Y / radius);
                    return Turn(rest, Vector3.right, (float)(angle * ToDegrees));
                case TwoWheelNode.Wheel_F:
                    return Turn(rest, Vector3.right, SpinDegrees(previous.Front.SpinRad, current.Front.SpinRad, t));
                case TwoWheelNode.Wheel_R:
                    return Turn(rest, Vector3.right, SpinDegrees(previous.Rear.SpinRad, current.Rear.SpinRad, t));
                case TwoWheelNode.Crank:
                    return Turn(rest, Vector3.right, SpinDegrees(previous.CrankRad, current.CrankRad, t));
                case TwoWheelNode.Pedal_L:
                case TwoWheelNode.Pedal_R:
                    return new Pose(rest.position, Quaternion.AngleAxis(-SpinDegrees(previous.CrankRad, current.CrankRad, t), Vector3.right) * rest.rotation);
                default:
                    throw new ArgumentOutOfRangeException(nameof(node));
            }
        }

        void ProjectBody()
        {
            Quaternion upright = WithoutRoll(Body.rotation);
            Body.rotation = upright;
            Vector3 forward = upright * Vector3.forward;
            Body.angularVelocity = Vector3.ProjectOnPlane(Body.angularVelocity, forward);
        }

        static Quaternion WithoutRoll(Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            if (Vector3.Cross(forward, Vector3.up).sqrMagnitude < 1e-6f)
                forward = Vector3.Cross(rotation * Vector3.right, Vector3.up);
            return Quaternion.LookRotation(forward, Vector3.up);
        }

        static Pose Turn(Pose rest, Vector3 localAxis, float angle) =>
            new Pose(rest.position, rest.rotation * Quaternion.AngleAxis(angle, localAxis));
        static double Mix(double previous, double current, float t) => previous + (current - previous) * t;
        static float Degrees(double previous, double current, float t) => (float)(Mix(previous, current, t) * ToDegrees);
        static float SpinDegrees(double previous, double current, float t) => (float)((Mix(previous, current, t) % (2 * Math.PI)) * ToDegrees);
    }
}
