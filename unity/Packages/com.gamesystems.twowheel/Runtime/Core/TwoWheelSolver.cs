using System;
using GameSystems.Vehicles;

namespace GameSystems.TwoWheel
{
    /// <summary>A deterministic, caller-clocked two-wheeler. The pose origin is the laden model's ground origin.</summary>
    public sealed class TwoWheelSolver
    {
        public const double Gravity = 9.81;
        public const double FixedStep = VehicleDynamics.Step;
        const double LowsideDelayS = 0.21;
        /// <summary>A wall takes the speed over several ticks (the bike pitches about the contact): delta-v adds up over this time.</summary>
        const double ImpactMemoryS = 0.05;
        const double MaxGroundSteerRad = 0.56;
        /// <summary>How fast arms turn the bars (rad/s): at walking pace, and with the bike balanced on its steering. At walking pace
        /// they also ease into the angle asked for (<see cref="BarEasePerS"/>); balancing follows it at once.</summary>
        public const double SlowBarRateRadS = 3.5, BalancingBarRateRadS = 12;
        const double BarEasePerS = 16;
        const double CamberStiffness = 0.14;
        static readonly double[] TreadReach = { 0.33, 0.66, 0.97 };
        const double EdgeStepM = 0.015, ClimbShare = 0.62;
        static readonly Vec3 Forward = new Vec3(0, 0, 1);

        readonly TwoWheelDrive drive;
        readonly RayFilter ray;
        readonly WheelSample front, rear;
        readonly double frontArm, rearArm, grip, corneringStiffness;
        readonly Vec3 frontTravelAxis, rearTravelAxis;
        TwoWheelOutput output;
        Vec3 frontVelocity, rearVelocity;
        bool seeded;
        double longitudinalAcceleration, keyboardTarget, barRad, overGripTime, pendingImpactDeltaV, impactDeltaV;

        public TwoWheelSpec Spec { get; }
        public TwoWheelOutput Output => output;
        /// <summary>Estimated laden inertia about the vertical axis through the centre of mass.</summary>
        public double YawInertiaKgM2 => Spec.MassKg * Spec.WheelbaseM * Spec.WheelbaseM * 0.22;

        public TwoWheelSolver(TwoWheelSpec spec, RayFilter rayFilter = null)
        {
            Spec = spec ?? throw new ArgumentNullException(nameof(spec));
            ray = rayFilter ?? new RayFilter();
            drive = new TwoWheelDrive(Spec);
            front = new WheelSample { RadiusM = Spec.FrontRadiusM, Tire = drive.Treads.TireProfiles[0], Front = true };
            rear = new WheelSample { RadiusM = Spec.RearRadiusM, Tire = drive.Treads.TireProfiles[1] };
            frontArm = Spec.FrontAxle.Z - Spec.ComM.Z;
            rearArm = Spec.ComM.Z - Spec.RearAxle.Z;
            grip = Spec.IsBicycle ? 1.02 : 1.22;
            corneringStiffness = Spec.MassKg * Gravity * 5.2;
            frontTravelAxis = Spec.SteeringAxis.Unit();
            Vec3 arm = Spec.RearAxle - Spec.SwingarmPivot;
            rearTravelAxis = Spec.IsBicycle ? Vec3.Up : new Vec3(0, -arm.Z, arm.Y).Unit();
            Reset();
        }

        public void Reset(double signedSpeedMps = 0, double? leanRad = null)
        {
            bool stopped = Math.Abs(signedSpeedMps) < 0.13;
            output = new TwoWheelOutput
            {
                Gear = 1, Rpm = Spec.IdleRpm, State = stopped ? RiderState.FootDown : RiderState.Riding,
                LeanRad = leanRad ?? (stopped ? FootLean : 0), SpeedMps = Math.Abs(signedSpeedMps), SignedSpeedMps = signedSpeedMps
            };
            drive.Reset(signedSpeedMps);
            seeded = false;
            longitudinalAcceleration = keyboardTarget = barRad = overGripTime = pendingImpactDeltaV = impactDeltaV = 0;
        }

        /// <summary>The tyres' friction coefficient on dry asphalt (surfaceGrip 1).</summary>
        public double TyreGrip => grip;

        double FootLean => Spec.FootDownLeanRad * (Spec.FootDownLeft ? 1 : -1);

        /// <summary>Queues an impact for the next tick. Head-on delta-v uses the class threshold; oblique hits are weighted down.
        /// The largest report of a tick counts; consecutive ticks add up (<see cref="ImpactMemoryS"/>).</summary>
        public void ReportImpact(double impulseNs, double frontalFraction = 1)
        {
            if (!double.IsFinite(impulseNs) || !double.IsFinite(frontalFraction) || impulseNs <= 0) return;
            double deltaV = impulseNs / Spec.MassKg * (0.65 + 0.35 * Math.Clamp(frontalFraction, 0, 1));
            pendingImpactDeltaV = Math.Max(pendingImpactDeltaV, deltaV);
        }

        public TwoWheelOutput Tick(in TwoWheelControls controls, in BodyPose modelPose, in BodyVelocity velocity,
            IVehiclePhysics physics, double dt, double surfaceGrip = 1)
        {
            if (!(dt > 0) || !double.IsFinite(dt)) throw new ArgumentOutOfRangeException(nameof(dt));
            if (!double.IsFinite(surfaceGrip) || surfaceGrip < 0) throw new ArgumentOutOfRangeException(nameof(surfaceGrip));
            if (physics == null) throw new ArgumentNullException(nameof(physics));
            impactDeltaV = impactDeltaV * Math.Exp(-dt / ImpactMemoryS) + pendingImpactDeltaV;
            if (impactDeltaV > Spec.ImpactDeltaVMps) Crash(TwoWheelCrashCause.Impact);
            pendingImpactDeltaV = 0;

            Vec3 heading = Vec3.Horizontal(modelPose.Rotation.Heading());
            Vec3 left = Vec3.Cross(Vec3.Up, heading);
            Vec3 com = modelPose.Position + modelPose.Rotation.Rotate(Spec.ComM);
            Vec3 planarVelocity = new Vec3(velocity.Linear.X, 0, velocity.Linear.Z);
            double speed = JsMath.Hypot(planarVelocity.X, planarVelocity.Z);
            double forwardSpeed = Vec3.Dot(planarVelocity, heading);
            output.SpeedMps = speed;
            output.SignedSpeedMps = forwardSpeed;

            double throttle = Math.Clamp(controls.Throttle, 0, 1);
            double frontBrake = Math.Clamp(controls.FrontBrake, 0, 1);
            double rearBrake = Math.Clamp(controls.RearBrake, 0, 1);
            bool crashed = output.CrashCause != TwoWheelCrashCause.None;
            if (crashed) { throttle = 0; frontBrake = 1; rearBrake = 1; }
            bool walkingBack = !crashed && controls.WalkBack && speed <= 1.25 && forwardSpeed < 0.15 && throttle == 0;
            bool footDown = speed < 0.13 && !walkingBack;
            double steerInput = crashed ? 0 : Math.Clamp(controls.Steer, -1, 1);
            double move = controls.Keyboard ? 1.7 * dt : Spec.MaxLeanRad * 2;
            double balancing = SmoothStep(1.6, 2.4, Math.Max(0, forwardSpeed));
            // At walking pace the steering asks for bars, not for lean: a target wound up there would throw the bike over the moment
            // it starts to balance, at a speed whose steering cannot catch it again.
            keyboardTarget += Math.Clamp(steerInput * Spec.MaxLeanRad * balancing - keyboardTarget, -move, move);
            output.LeanTargetRad = footDown ? FootLean : keyboardTarget;

            double mass = Spec.MassKg;
            double weight = mass * Gravity;
            // Rider shifts their upper body under hard acceleration and braking. Offsets are combined CoM motion.
            double shift = Spec.IsBicycle ? 0 : 0.17 * frontBrake - 0.18 * throttle;
            double height = Spec.ComM.Y + (Spec.IsBicycle ? 0 : 0.09 * Math.Max(throttle, frontBrake));
            double span = frontArm + rearArm;
            double loadTransfer = (weight * shift - mass * longitudinalAcceleration * height) / span;
            double supportF = Sample(front, Spec.FrontAxle, frontTravelAxis, Spec.ForkTravelM,
                weight * rearArm / span, modelPose, velocity, com, physics);
            double supportR = Sample(rear, Spec.RearAxle, rearTravelAxis, Spec.RearTravelM,
                weight * frontArm / span, modelPose, velocity, com, physics);

            double loadF = supportF, loadR = supportR;
            if (front.Grounded && rear.Grounded)
            {
                double total = supportF + supportR;
                loadF = Math.Clamp(supportF + loadTransfer, 0, total);
                loadF *= 1 - SmoothStep(0.001, 0.018, output.PitchRad);
                loadR = (total - loadF) * (1 - SmoothStep(0.001, 0.018, -output.PitchRad));
                loadF = total - loadR;
            }

            // Invert the pendulum and the front slip curve. A positive lean target initially calls for negative lateral force.
            // Feedback includes the rear tyre's force, so yaw settles through the same tyre forces that balance the bike.
            double stiffness = corneringStiffness * Math.Clamp(surfaceGrip, 0.22, 1.4);
            double driveDir = Math.Sign(forwardSpeed);
            double lowSpeedSteer = steerInput * MaxGroundSteerRad;
            double lean = output.LeanRad;
            Vec3 travelLeft = speed > 0.2 && driveDir > 0 ? Vec3.Cross(Vec3.Up, planarVelocity) * (1 / speed) : left;
            double rollFrequency = controls.Keyboard ? 6.0 : 5.6;
            double rollDamping = controls.Keyboard ? 11.6 : 10.6;
            double wantedAcceleration = (Gravity * Math.Sin(lean) +
                height * (rollFrequency * rollFrequency * (lean - output.LeanTargetRad) + rollDamping * output.LeanRateRadS)) /
                Math.Max(0.3, Math.Cos(lean));
            wantedAcceleration = Math.Clamp(wantedAcceleration, -Gravity * 1.65, Gravity * 1.65);

            SampleSlip(rear, heading, loadR, lean, stiffness, balancing);
            double rearLateral = Math.Clamp(rear.Lateral, -grip * surfaceGrip * loadR, grip * surfaceGrip * loadR);
            double frontDemand = (mass * wantedAcceleration - rearLateral * Vec3.Dot(rear.Side, travelLeft)) /
                Math.Max(0.65, Vec3.Dot(travelLeft, left));
            double roadSteer = lowSpeedSteer;
            if (front.Grounded && balancing > 0)
            {
                double frontSide = Vec3.Dot(frontVelocity, left);
                double frontLong = Math.Max(0.2, Vec3.Dot(frontVelocity, heading));
                double desiredSlip = (CamberStiffness * loadF * lean - frontDemand) / stiffness;
                double lateralAngle = Math.Asin(Math.Clamp(Math.Tan(desiredSlip) * (frontLong + 2.5) /
                    JsMath.Hypot(frontLong, frontSide), -0.75, 0.75));
                double balanceSteer = Math.Atan2(frontSide, frontLong) - lateralAngle;
                roadSteer += (balanceSteer - roadSteer) * balancing;
            }
            if (footDown || crashed) roadSteer = 0;
            // The bars have a rider's arms on them: pulling away with the steering held, coming to a stand or changing between
            // reverse and forward asks for another angle from one tick to the next, the bars turn to it.
            roadSteer = Math.Clamp(roadSteer, -MaxGroundSteerRad, MaxGroundSteerRad);
            double ease = 1 - Math.Exp(-dt * BarEasePerS);
            double barStep = (SlowBarRateRadS + (BalancingBarRateRadS - SlowBarRateRadS) * balancing) * dt;
            barRad += Math.Clamp((roadSteer - barRad) * (ease + (1 - ease) * balancing), -barStep, barStep);
            roadSteer = barRad;
            output.SteerRad = Math.Atan(Math.Tan(roadSteer) / Math.Cos(Spec.RakeRad));
            Vec3 frontHeading = heading * Math.Cos(roadSteer) + left * Math.Sin(roadSteer);
            SampleSlip(front, frontHeading, loadF, lean, stiffness, balancing);

            if (!seeded)
            {
                drive.Treads.TreadSpeed[0] = front.Grounded ? front.LongSpeed : forwardSpeed;
                drive.Treads.TreadSpeed[1] = rear.Grounded ? rear.LongSpeed : forwardSpeed;
                seeded = true;
            }

            double motor = drive.Tick(controls, throttle, forwardSpeed, dt, ref output);
            if (walkingBack)
                motor = -mass * Math.Clamp(5 * (forwardSpeed + 1.2), 0, 2.6);
            double predictedPitch = output.PitchRad + output.PitchRateRadS * 0.095;
            motor = motor > 0 ? motor * (1 - SmoothStep(Spec.WheelieLimitRad * 0.24, Spec.WheelieLimitRad * 0.85, predictedPitch)) : motor;
            double brakeF = frontBrake * mass * Spec.FrontBrakeMaxDecel *
                (1 - SmoothStep(Spec.StoppieLimitRad * 0.25, Spec.StoppieLimitRad * 0.82, -predictedPitch));
            double brakeR = rearBrake * mass * Spec.RearBrakeMaxDecel;
            if (motor < 0 && !walkingBack)
            {
                // Engine braking holds the rear wheel back as a brake does: it can stop the wheel, never turn it backwards. The
                // clutch slips before the tyre does: it fades as the wheel falls behind the road.
                brakeR -= motor * Math.Clamp(1.5 + rear.SlipRatio / 0.1, 0, 1);
                motor = 0;
            }

            double limitF = grip * surfaceGrip * loadF, limitR = grip * surfaceGrip * loadR;
            Vec3 tyreF = SolveWheel(front, 0, loadF, limitF, 0, brakeF, dt, ref output.Front);
            Vec3 tyreR = SolveWheel(rear, 1, loadR, limitR, motor, brakeR, dt, ref output.Rear);
            Vec3 drag = planarVelocity * (-0.5 * 1.225 * Spec.DragAreaM2 * speed);
            output.Drag = new TwoWheelForce(drag, com);
            double ax = Vec3.Dot(tyreF + tyreR, heading) / mass;
            longitudinalAcceleration += (ax - longitudinalAcceleration) * Math.Min(1, dt * 30);
            double ay = Vec3.Dot(tyreF + tyreR, travelLeft) / mass;

            // Both rays define the body's road attitude. Cancel pitch moments from the virtual load transfer and tyres;
            // the pitch degree of freedom about the real contact is integrated below and exposed to the render rig.
            Vec3 transferF = front.Normal * (loadF - supportF) + tyreF;
            Vec3 transferR = rear.Normal * (loadR - supportR) + tyreR;
            Vec3 transferTorque = Vec3.Cross(front.Point - com, transferF) + Vec3.Cross(rear.Point - com, transferR);
            output.BodyTorqueNm = left * -Vec3.Dot(transferTorque, left);

            if (!crashed)
            {
                // Weight shift and roll damping hold the bike near upright while the steering tyre is unloaded.
                double frontAuthority = SmoothStep(0.03, 0.25, loadF / (weight * rearArm / span));
                AdvanceLean(footDown, balancing * frontAuthority, steerInput, ay, height, dt);
                AdvancePitch(ax, height, shift, front.Grounded || rear.Grounded, dt);

                // Compare lean-implied demand with the lateral budget left after actual longitudinal work.
                double demand = Math.Abs(Gravity * Math.Tan(output.LeanRad) * mass);
                double available = LateralBudget(limitF, tyreF, front.Forward) + LateralBudget(limitR, tyreR, rear.Forward);
                bool requestingGrip = Math.Abs(output.LeanTargetRad) + 0.02 >= Math.Abs(output.LeanRad) ||
                    Math.Sign(output.LeanRateRadS) == Math.Sign(output.LeanRad);
                bool clipping = Math.Abs(front.Lateral) > limitF || Math.Abs(rear.Lateral) > limitR;
                bool sliding = Math.Max(Math.Abs(front.SlipAngle), Math.Abs(rear.SlipAngle)) > 0.16;
                bool overloaded = balancing > 0.8 && Math.Abs(output.LeanRad) > 0.16 &&
                    ((demand > available * 1.02 && requestingGrip) || (clipping && sliding && requestingGrip));
                overGripTime = overloaded ? overGripTime + dt : Math.Max(0, overGripTime - 2 * dt);
                // Sliding round: once it travels more sideways than ahead at speed nothing balances a bike.
                bool sideways = speed > 3 && Math.Abs(forwardSpeed) < speed * 0.64;
                if (overGripTime >= LowsideDelayS || sideways) Crash(TwoWheelCrashCause.Lowside);
                else if (Math.Abs(output.LeanRad) > Spec.MaxLeanRad + 0.14) Crash(TwoWheelCrashCause.OverLean);
                else if (output.PitchRad > Spec.WheelieLimitRad + 0.13 || output.PitchRad < -Spec.StoppieLimitRad - 0.13)
                    Crash(TwoWheelCrashCause.OverPitch);
                else output.State = footDown ? RiderState.FootDown :
                    output.PitchRad > 0.007 || (front.Grounded && loadF <= 0 && loadR > 0) ? RiderState.Wheelie :
                    output.PitchRad < -0.007 || (rear.Grounded && loadR <= 0 && loadF > 0) ? RiderState.Stoppie : RiderState.Riding;
            }

            return output;
        }

        double Sample(WheelSample wheel, Vec3 localAxle, Vec3 localAxis, double travel, double staticLoad,
            in BodyPose pose, in BodyVelocity velocity, Vec3 com, IVehiclePhysics physics)
        {
            Vec3 axis = pose.Rotation.Rotate(localAxis);
            Vec3 up = pose.Rotation.Rotate(Vec3.Up);
            Vec3 axle = pose.Position + pose.Rotation.Rotate(localAxle);
            double rest = wheel.RadiusM / localAxis.Y;
            double bump = Math.Max(0.09, travel * 0.72);
            double droop = Math.Max(0.13, travel * 0.72);
            Vec3 start = axle + axis * bump;
            Vec3 end = axle - axis * (rest + droop);
            wheel.Grounded = physics.Raycast(start, end, ray, out RayHit hit) && Vec3.Dot(hit.Normal, up) > 0.24;
            wheel.Ground = wheel.Grounded ? hit.Handle : 0;
            wheel.Normal = wheel.Grounded ? hit.Normal : up;
            // The incline of a fork/swingarm ray shifts its hit fore/aft. Project the travelling hub back to the contact plane.
            double compression = wheel.Grounded ? rest + bump - hit.DistanceM : -droop;
            double rolled = Envelope(wheel.RadiusM, start, axis, pose.Rotation.Rotate(Forward), up, bump,
                wheel.Grounded ? hit.DistanceM : double.PositiveInfinity, bump + rest + droop, physics, out RayHit touch);
            if (rolled > compression + 1e-6)
            {
                compression = rolled;
                hit = touch;
                wheel.Grounded = true;
                wheel.Ground = hit.Handle;
                wheel.Normal = hit.Normal;
            }
            Vec3 hub = axle + axis * Math.Clamp(compression, -droop, bump);
            wheel.Point = wheel.Grounded ? hub - hit.Normal * Vec3.Dot(hub - hit.Point, hit.Normal) : hub - up * wheel.RadiusM;
            wheel.CompressionM = travel == 0 ? 0 : Math.Clamp(compression, -travel * 0.35, travel * 0.65);
            Vec3 relative = velocity.Linear + Vec3.Cross(velocity.Angular, wheel.Point - com);
            if (wheel.Ground != 0) relative -= physics.LinearVelocity(wheel.Ground);
            if (wheel.Front) frontVelocity = relative;
            else rearVelocity = relative;
            double spring = staticLoad / Math.Max(0.035, travel * 0.35);
            double damper = 1.2 * Math.Sqrt(spring * staticLoad / Gravity);
            return wheel.Grounded ? Math.Clamp(staticLoad + compression * spring - Vec3.Dot(relative, wheel.Normal) * damper,
                0, staticLoad * 3) : 0;
        }

        /// <summary>
        /// How far the round wheel itself is pushed up by ground ahead of and behind the ray through its hub: it meets a kerb
        /// with the front of its tread well before the hub is over it, and rolls up instead of stepping up. Rays along the travel axis at
        /// <see cref="TreadReach"/> of the radius find the ground; where two neighbours differ by a step, bisection finds its
        /// edge. Ground higher than <see cref="ClimbShare"/> of the radius is a wall: the host's colliders meet it.
        /// On even ground the hub's own ray is the highest and nothing changes.
        /// </summary>
        double Envelope(double radius, Vec3 start, Vec3 axis, Vec3 heading, Vec3 up, double bump, double middle, double length,
            IVehiclePhysics physics, out RayHit best)
        {
            double skew = Vec3.Dot(heading, axis), most = double.NegativeInfinity;
            RayHit found = default;
            best = default;
            for (int side = 1; side >= -1; side -= 2)
            {
                double near = 0, nearDistance = middle;
                foreach (double share in TreadReach)
                {
                    // the rays lean back with the fork: centred on where they pass the tread's lower half
                    double far = radius * (side * share + 0.7 * skew), farDistance = Probe(far);
                    if (Math.Abs(farDistance - nearDistance) > EdgeStepM)
                    {
                        // an edge between the two: close in on it from its higher side
                        double high = farDistance < nearDistance ? far : near, low = farDistance < nearDistance ? near : far;
                        double split = (farDistance + nearDistance) * 0.5;
                        if (double.IsInfinity(split)) split = length;
                        for (int i = 0; i < 8; i++)
                        {
                            double between = (high + low) * 0.5;
                            if (Probe(between) < split) high = between; else low = between;
                        }
                    }
                    near = far;
                    nearDistance = farDistance;
                }
            }
            best = found;
            return most;

            double Probe(double offset)
            {
                Vec3 from = start + heading * offset;
                // a kerb's face counts as the lower side of its edge
                if (!physics.Raycast(from, from - axis * length, ray, out RayHit hit) || Vec3.Dot(hit.Normal, up) <= 0.24)
                    return double.PositiveInfinity;
                double below = hit.DistanceM - bump;
                if (below < radius * (1 - ClimbShare)) return hit.DistanceM;
                // the hub travel at which the wheel's rim touches this point
                double along = offset * skew;
                double rise = along + Math.Sqrt(Math.Max(0, radius * radius - offset * offset + along * along)) - below;
                if (rise > most) { most = rise; found = hit; }
                return hit.DistanceM;
            }
        }

        void SampleSlip(WheelSample wheel, Vec3 heading, double load, double lean, double stiffness, double balancing)
        {
            wheel.Forward = (heading - wheel.Normal * Vec3.Dot(heading, wheel.Normal)).Unit();
            wheel.Side = Vec3.Cross(wheel.Normal, wheel.Forward);
            Vec3 relative = wheel.Front ? frontVelocity : rearVelocity;
            wheel.LongSpeed = Vec3.Dot(relative, wheel.Forward);
            wheel.SideSpeed = Vec3.Dot(relative, wheel.Side);
            wheel.SlipAngle = Math.Atan2(wheel.SideSpeed, Math.Abs(wheel.LongSpeed) + 0.6 + 1.9 * balancing);
            wheel.Lateral = wheel.Grounded ? -stiffness * wheel.SlipAngle + CamberStiffness * load * lean * balancing : 0;
        }

        Vec3 SolveWheel(WheelSample wheel, int i, double load, double limit, double motor, double brake, double dt, ref TwoWheelWheel frame)
        {
            Vec3 tyre = Vec3.Zero;
            if (wheel.Grounded && load > 0)
            {
                double tread = drive.Treads.TreadSpeed[i];
                var (longitudinal, lateral) = ChassisSolver.HighLongitudinal(drive.Treads, i, wheel, motor, brake, limit, 1, dt);
                // HighLongitudinal sizes the brake for the tyre force before the friction limit; on a sliding tyre that would spin
                // the wheel backwards and then drive the bike back. A brake only ever stops its wheel.
                if (brake > Math.Abs(motor) && drive.Treads.TreadSpeed[i] * (tread != 0 ? tread : wheel.LongSpeed) < 0)
                {
                    drive.Treads.TreadSpeed[i] = 0;
                    wheel.SlipRatio = -wheel.LongSpeed / Math.Max(3, Math.Abs(wheel.LongSpeed));
                }
                tyre = wheel.Forward * longitudinal + wheel.Side * lateral;
            }
            else
            {
                double equivalentMass = drive.Treads.Tuning.WheelInertia / (wheel.RadiusM * wheel.RadiusM);
                double spin = drive.Treads.TreadSpeed[i] + motor * dt / equivalentMass;
                drive.Treads.TreadSpeed[i] = Math.Sign(spin) * Math.Max(0, Math.Abs(spin) - brake * dt / equivalentMass);
                wheel.SlipRatio = wheel.SlipAngle = 0;
            }

            frame.Grounded = wheel.Grounded && load > 0;
            frame.GroundHandle = wheel.Ground;
            frame.NormalLoadN = load;
            frame.CompressionM = wheel.CompressionM;
            frame.Contact = new TwoWheelForce(tyre + wheel.Normal * load, wheel.Point);
            frame.SlipAngleRad = wheel.SlipAngle;
            frame.SlipRatio = wheel.SlipRatio;
            frame.SpinRateRadS = drive.Treads.TreadSpeed[i] / wheel.RadiusM;
            frame.SpinRad += frame.SpinRateRadS * dt;
            return tyre;
        }

        void AdvanceLean(bool footDown, double balancing, double steer, double lateralAcceleration, double height, double dt)
        {
            if (footDown)
            {
                // The bike settles onto the planted foot in about 0.4 s (critically damped) instead of snapping over.
                output.LeanRateRadS += (100 * (FootLean - output.LeanRad) - 20 * output.LeanRateRadS) * dt;
                output.LeanRad += output.LeanRateRadS * dt;
                return;
            }
            double lean = output.LeanRad, rate = output.LeanRateRadS;
            double free = (Gravity * Math.Sin(lean) - lateralAcceleration * Math.Cos(lean)) / height - 0.38 * rate;
            double held = 36 * (steer * 0.10 - lean) - 12 * rate;
            output.LeanRateRadS += (held + (free - held) * balancing) * dt;
            output.LeanRad += output.LeanRateRadS * dt;
        }

        void AdvancePitch(double acceleration, double height, double shift, bool onGround, double dt)
        {
            double pitch = output.PitchRad, rate = output.PitchRateRadS;
            double direction = pitch != 0 ? Math.Sign(pitch) : Math.Sign(acceleration);
            if (direction == 0) return;
            double arm = direction > 0 ? rearArm + shift : frontArm - shift;
            double angle = Math.Abs(pitch);
            double heightAbovePivot = height * Math.Cos(angle) + arm * Math.Sin(angle);
            double armAheadOfPivot = arm * Math.Cos(angle) - height * Math.Sin(angle);
            double moment = onGround ? direction * acceleration * heightAbovePivot - Gravity * armAheadOfPivot : 0;
            double angularAcceleration = moment / (arm * arm + height * height) - 7.5 * rate * direction;
            double nextRate = rate * direction + angularAcceleration * dt;
            double nextAngle = angle + nextRate * dt;
            output.PitchRad = direction * Math.Max(0, nextAngle);
            output.PitchRateRadS = nextAngle > 0 ? direction * nextRate : 0;
        }

        void Crash(TwoWheelCrashCause cause)
        {
            if (output.CrashCause != TwoWheelCrashCause.None) return;
            output.CrashCause = cause;
            output.State = RiderState.Crashed;
        }

        static double SmoothStep(double low, double high, double value)
        {
            double t = Math.Clamp((value - low) / (high - low), 0, 1);
            return t * t * (3 - 2 * t);
        }

        static double LateralBudget(double gripLimit, Vec3 tyreForce, Vec3 wheelForward)
        {
            double longitudinal = Vec3.Dot(tyreForce, wheelForward);
            return Math.Sqrt(Math.Max(0, gripLimit * gripLimit - longitudinal * longitudinal));
        }
    }
}
