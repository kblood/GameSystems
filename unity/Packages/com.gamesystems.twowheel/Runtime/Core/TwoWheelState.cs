using GameSystems.Vehicles;

namespace GameSystems.TwoWheel
{
    public enum RiderState { Riding, FootDown, Wheelie, Stoppie, Crashed }
    public enum TwoWheelCrashCause { None, Lowside, OverLean, OverPitch, Impact }

    /// <summary>Normalized controls. Positive steer requests a left turn in the JS frame.</summary>
    public struct TwoWheelControls
    {
        public double Steer, Throttle, FrontBrake, RearBrake;
        public bool Keyboard, WalkBack, Sprint, ManualGears;
        /// <summary>One up/down request on a change from zero or from the other direction.</summary>
        public int Shift;
    }

    /// <summary>A world-space load at a world-space point, in the JS frame.</summary>
    public readonly struct TwoWheelForce
    {
        public readonly Vec3 Force, Point;
        public TwoWheelForce(Vec3 force, Vec3 point) { Force = force; Point = point; }
    }

    public struct TwoWheelWheel
    {
        public bool Grounded;
        public int GroundHandle;
        public double NormalLoadN, CompressionM, SpinRad, SpinRateRadS, SlipRatio, SlipAngleRad;
        public TwoWheelForce Contact;
    }

    /// <summary>Core telemetry. Lean and steer are positive left; pitch is positive nose-up. Angles are in radians.</summary>
    public struct TwoWheelOutput
    {
        public double SteerRad, LeanRad, LeanRateRadS, PitchRad, PitchRateRadS;
        public double SpeedMps, SignedSpeedMps, LeanTargetRad;
        public double CrankRad, CadenceRpm, FreewheelRateHz, Rpm;
        /// <summary>Forward gear, one-based.</summary>
        public int Gear;
        public RiderState State;
        public TwoWheelCrashCause CrashCause;
        public TwoWheelWheel Front, Rear;
        public TwoWheelForce Drag;
        /// <summary>Pure moment about the body's centre of mass, in the JS world frame.</summary>
        public Vec3 BodyTorqueNm;

        /// <summary>Applies the reported forces. Hosts apply BodyTorqueNm through their own physics engine.</summary>
        public void ApplyForces(IVehiclePhysics physics, int bodyHandle)
        {
            ApplyContact(physics, bodyHandle, Front);
            ApplyContact(physics, bodyHandle, Rear);
            physics.ApplyForce(bodyHandle, Drag.Force);
        }

        static void ApplyContact(IVehiclePhysics physics, int bodyHandle, in TwoWheelWheel wheel)
        {
            if (wheel.Contact.Force.Equals(Vec3.Zero)) return;
            physics.ApplyForce(bodyHandle, wheel.Contact.Force, wheel.Contact.Point);
            if (wheel.GroundHandle != 0)
                physics.ApplyForce(wheel.GroundHandle, wheel.Contact.Force * -1, wheel.Contact.Point);
        }
    }
}
