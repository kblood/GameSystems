using System;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// extensions/vehicle-dynamics/solver.js: the rigid-body chassis step. Each solver tick samples the four wheels against the
    /// ground (raycasts), computes suspension loads, the gearbox and the tyre forces (Pacejka-lite: a linear-stiffness slip model with
    /// a friction circle, an implicit wheel-inertia tread on HIGH, and a static-friction bristle when braked at rest), and applies
    /// them to the chassis body through <see cref="IVehiclePhysics"/>. The physics engine integrates the body afterwards.
    /// Every expression keeps the JS evaluation order, in double precision.
    /// </summary>
    public static class ChassisSolver
    {
        private static readonly Vec3 Up = Vec3.Up;

        /// <summary>Engine torque (Nm) at an rpm, linear between samples, 0 past the last.</summary>
        public static double TorqueAt(double[][] curve, double rpm)
        {
            for (int i = 1; i < curve.Length; i++)
            {
                double high = curve[i][0], end = curve[i][1];
                if (rpm <= high)
                {
                    double low = curve[i - 1][0], start = curve[i - 1][1];
                    return start + (end - start) * JsMath.Clamp((rpm - low) / (high - low), 0, 1);
                }
            }
            return 0;
        }

        /// <summary>
        /// The automatic gearbox: shifts car.Gear, sets car.Rpm, and returns the wheel torque (Nm, both driven wheels together) for
        /// a signed throttle (throttle x gear direction).
        /// </summary>
        public static double Gearbox(VehicleChassis car, VehicleControls controls, double throttle, double signedSpeed, bool running)
        {
            DynamicsTuning t = car.Tuning;
            TireProfile[] p = car.TireProfiles;
            double front = (p[0].RadiusScale + p[1].RadiusScale) / 2;
            double rear = (p[2].RadiusScale + p[3].RadiusScale) / 2;
            double drivenRadius = t.RadiusM * (front * (1 - t.RearDrive) + rear * t.RearDrive);
            double wheelRpm = Math.Abs(signedSpeed) / drivenRadius * 60 / (2 * Math.PI);
            double[] ratios = t.Ratios;
            if (controls.Gear == 1)
            {
                double rpmNow = wheelRpm * t.FinalDrive * ratios[car.Gear];
                // Shift up at the limit set in the data, or earlier once the next gear pulls at least as hard.
                double nextRpm = wheelRpm * t.FinalDrive * (car.Gear + 1 < ratios.Length ? ratios[car.Gear + 1] : 0);
                bool pullsHarder = car.Gear < ratios.Length - 1 && nextRpm >= t.ShiftDownRpm &&
                    TorqueAt(t.TorqueCurve, nextRpm) * ratios[car.Gear + 1] >= TorqueAt(t.TorqueCurve, rpmNow) * ratios[car.Gear];
                if ((rpmNow > t.ShiftUpRpm || pullsHarder) && car.Gear < ratios.Length - 1) car.Gear++;
                else if (rpmNow < t.ShiftDownRpm && car.Gear > 0) car.Gear--;
            }
            else car.Gear = 0;
            double ratio = controls.Gear == -1 ? t.ReverseRatio : ratios[car.Gear];
            double coupledRpm = controls.Gear == 0 || signedSpeed * controls.Gear < 0 ? 0 : wheelRpm * ratio * t.FinalDrive;
            double rpm = JsMath.Max(t.IdleRpm + (t.LaunchRpm - t.IdleRpm) * Math.Abs(throttle), coupledRpm);
            car.Rpm = running ? JsMath.Min(t.TorqueCurve[t.TorqueCurve.Length - 1][0], rpm) : 0;
            // Fade reverse torque over the last part of the range without rewriting rigid-body momentum.
            double governor = controls.Gear == -1
                ? JsMath.Clamp((t.ReverseLimitMps + signedSpeed) / JsMath.Min(1, t.ReverseLimitMps * 0.25), 0, 1) : 1;
            return throttle * governor * TorqueAt(t.TorqueCurve, rpm) * ratio * t.FinalDrive * t.Efficiency;
        }

        private struct Sampled
        {
            public bool HasHit;
            public RayHit Hit;
            public double Lift;
        }

        private sealed class Geometry
        {
            public VehicleChassis Car;
            public DynamicsTuning T;
            public BodyPose Pose;
            public Vec3 Up;
            public IVehiclePhysics Physics;
            public double CastLength;
            public Vec3 Sweep;

            public Vec3 World(Vec3 local) => Pose.Position + Pose.Rotation.Rotate(local - T.CenterM);

            public bool Ray(Vec3 origin, out RayHit hit) =>
                Physics.Raycast(origin + Vec3.Up * (T.RadiusM * 2), origin + Up * -CastLength, Car.WheelRay, out hit);

            public double LengthAt(Vec3 origin, bool has, RayHit hit, double radiusM)
            {
                double alignment = has ? Vec3.Dot(Up, hit.Normal) : 0;
                return alignment > 0.25 && hit.Normal.Y > 0.6
                    ? (Vec3.Dot(origin - hit.Point, hit.Normal) - radiusM) / alignment : double.PositiveInfinity;
            }

            public Sampled Sample(Vec3 origin, double radiusM)
            {
                bool hasBase = Ray(origin, out RayHit @base);
                if (Math.Abs(Car.SignedSpeed) < 0.5) return new Sampled { HasHit = hasBase, Hit = @base, Lift = 0 };
                bool hasAhead = Ray(origin + Sweep, out RayHit ahead);
                double baseLength = LengthAt(origin, hasBase, @base, radiusM), aheadLength = LengthAt(origin, hasAhead, ahead, radiusM);
                // Let the leading tires load at a curb or break in slope before the bumper reaches it. An established contact plane
                // needs no additional lift.
                double stepHeight = radiusM * 0.5;
                double rise = hasAhead ? -Vec3.Dot(Sweep, ahead.Normal) : 0;
                if (rise > 0 && aheadLength <= baseLength + rise && hasBase && Vec3.Dot(@base.Normal, ahead.Normal) < 0.99 &&
                    aheadLength >= JsMath.Min(baseLength, T.RestM) - stepHeight)
                    return new Sampled { HasHit = hasAhead, Hit = ahead, Lift = rise };
                if (aheadLength < baseLength - 0.015 && aheadLength >= JsMath.Min(baseLength, T.RestM) - stepHeight)
                    return new Sampled { HasHit = hasAhead, Hit = ahead, Lift = 0 };
                return new Sampled { HasHit = hasBase, Hit = @base, Lift = 0 };
            }
        }

        /// <summary>solver.js wheelGeometry: suspension length, hub and contact of each wheel.</summary>
        public static WheelSample[] WheelGeometry(VehicleChassis car, BodyPose centerPose, Vec3 up, IVehiclePhysics physics)
        {
            DynamicsTuning t = car.Tuning;
            double sag = car.MassKg * 9.81 / (4 * t.SpringNPerM);
            double mountHeight = t.RadiusM + t.RestM - sag;
            var g = new Geometry
            {
                Car = car, T = t, Pose = centerPose, Up = up, Physics = physics,
                CastLength = t.RadiusM + t.RestM + t.DroopM,
                Sweep = Vec3.Horizontal(centerPose.Rotation.Heading()) *
                        (JsMath.Sign(car.SignedSpeed) * JsMath.Min(t.WheelbaseM * 1.15, t.RadiusM * 0.65 + Math.Abs(car.SignedSpeed) * 0.12)),
            };
            Sampled[] axleHits = null;
            if (car.Tier == DynamicsTier.Low)
            {
                // At low quality the two wheels on each axle share the sampled ground plane.
                axleHits = new[]
                {
                    g.Sample(g.World(new Vec3(0, mountHeight, t.WheelbaseM / 2)), t.RadiusM),
                    g.Sample(g.World(new Vec3(0, mountHeight, -t.WheelbaseM / 2)), t.RadiusM),
                };
            }
            var wheels = new WheelSample[4];
            Quat inverse = centerPose.Rotation.Inverse();
            for (int i = 0; i < 4; i++)
            {
                bool front = i < 2;
                TireProfile tire = car.TireProfiles[i];
                double radiusM = t.RadiusM * tire.RadiusScale;
                Vec3 origin = g.World(new Vec3((i % 2 != 0 ? 1.0 : -1.0) * t.TrackM / 2, mountHeight, (front ? 1.0 : -1.0) * t.WheelbaseM / 2));
                Sampled s = axleHits != null ? axleHits[front ? 0 : 1] : g.Sample(origin, radiusM);
                double contactLength = g.LengthAt(origin, s.HasHit, s.Hit, radiusM);
                double distance = contactLength - s.Lift;
                bool grounded = car.Tires[i].Condition != TireCondition.Detached && distance <= t.RestM + t.DroopM;
                double lengthM = grounded ? JsMath.Clamp(distance, t.RestM - t.CompressionM, t.RestM + t.DroopM) : t.RestM + t.DroopM;
                Vec3 hub = origin + up * -lengthM;
                var w = new WheelSample
                {
                    Index = i, Front = front, Tire = tire, RadiusM = radiusM, Grounded = grounded, CompressionM = t.RestM - lengthM,
                    LocalHub = inverse.Rotate(hub - centerPose.Position),
                };
                if (grounded)
                {
                    w.Point = (origin + up * -contactLength) - s.Hit.Normal * radiusM;
                    w.Normal = s.Hit.Normal;
                    w.Ground = s.Hit.Handle;
                    w.Lift = s.Lift;
                    w.StopM = JsMath.Max(0, lengthM - distance);
                }
                wheels[i] = w;
            }
            return wheels;
        }

        /// <summary>solver.js sampleTires: wheel geometry, suspension loads, contact frames, slip and the lateral tyre force.</summary>
        public static void SampleTires(VehicleChassis car, BodyPose centerPose, BodyVelocity velocity, IVehiclePhysics physics, double steer, double dt)
        {
            DynamicsTuning t = car.Tuning;
            Quat q = centerPose.Rotation;
            Vec3 up = q.Rotate(new Vec3(0, 1, 0));
            WheelSample[] wheels = WheelGeometry(car, centerPose, up, physics);
            double speedLimit = 1 + 0.035 * Math.Abs(car.SignedSpeed);
            double angle = steer * t.MaxSteerRad / speedLimit;
            Vec3 frontDirection = q.Rotate(new Vec3(Math.Sin(angle), 0, Math.Cos(angle)));
            Vec3 rearDirection = q.Rotate(new Vec3(0, 0, 1));
            double maxLoad = car.MassKg * 9.81;
            Quat inverse = q.Inverse();

            for (int i = 0; i < wheels.Length; i++)
            {
                WheelSample w = wheels[i];
                if (!w.Grounded) continue;
                Vec3 otherLinear = w.Ground != 0 ? physics.LinearVelocity(w.Ground) : Vec3.Zero;
                Vec3 pointVelocity = velocity.Linear + Vec3.Cross(velocity.Angular, w.Point - centerPose.Position);
                Vec3 relative = pointVelocity - otherLinear;
                WheelSample mate = wheels[i ^ 1];
                double roll = mate.Grounded ? (w.CompressionM - mate.CompressionM) * t.AntiRollNPerM : 0;
                w.Load = JsMath.Clamp((w.CompressionM + w.StopM) * t.SpringNPerM - Vec3.Dot(relative, w.Normal) * t.DamperNsPerM + roll, 0, maxLoad);
                Vec3 direction = w.Front ? frontDirection : rearDirection;
                w.Forward = (direction - w.Normal * Vec3.Dot(direction, w.Normal)).Unit();
                w.Side = Vec3.Cross(w.Normal, w.Forward);
                w.LocalPoint = inverse.Rotate(w.Point - centerPose.Position);
                w.LongSpeed = Vec3.Dot(relative, w.Forward);
                double sideSpeed = w.SideSpeed = Vec3.Dot(relative, w.Side);
                double maxSideForce = Math.Abs(sideSpeed) * car.MassKg / (4 * dt);
                w.SlipAngle = Math.Atan2(sideSpeed, Math.Abs(w.LongSpeed) + 2.5);
                double sideForce = car.Tier == DynamicsTier.High ? -w.SlipAngle * t.CorneringStiffnessN
                    : -sideSpeed * car.MassKg / (car.Tier == DynamicsTier.Medium ? 0.39 : 0.26);
                w.Lateral = JsMath.Clamp(sideForce * w.Tire.CorneringStiffness, -maxSideForce, maxSideForce);
            }
            car.SteerRad = angle;
            car.Wheels = wheels;
        }

        /// <summary>
        /// solver.js highLongitudinal (HIGH tier): the tread speed of an implicit wheel inertia against a linear slip stiffness, the
        /// brake (which can stop the tread but never reverse it), and the friction circle shared with the lateral force.
        /// Updates car.TreadSpeed[i] and w.SlipRatio; returns (longitudinal, lateral) forces in newtons.
        /// </summary>
        public static (double longitudinal, double lateral) HighLongitudinal(VehicleChassis car, int i, WheelSample w, double motor, double brake,
            double gripLimit, double lateralScale, double dt)
        {
            DynamicsTuning t = car.Tuning;
            double wheelMass = t.WheelInertia / (w.RadiusM * w.RadiusM);
            double rolling = t.RollingN * JsMath.Clamp(w.LongSpeed * 4, -1, 1);
            double speed = car.TreadSpeed[i];
            double slipDenominator = JsMath.Max(3, Math.Abs(w.LongSpeed));
            double stiffness = t.LongitudinalStiffnessN * w.Tire.LongitudinalStiffness / slipDenominator;
            double free = speed + (motor - rolling) * dt / wheelMass;
            double unlocked = (free + stiffness * dt / wheelMass * w.LongSpeed) / (1 + stiffness * dt / wheelMass);
            double braking = JsMath.Sign(unlocked) * JsMath.Min(brake, Math.Abs(unlocked) * (wheelMass / dt + stiffness));
            double target = (free + (stiffness * w.LongSpeed - braking) * dt / wheelMass) / (1 + stiffness * dt / wheelMass);
            double longitudinal = stiffness * (target - w.LongSpeed);
            double lateral = w.Lateral * lateralScale;
            double friction = JsMath.Min(1, gripLimit / JsMath.Max(1e-12, JsMath.Hypot(longitudinal, lateral)));
            double actual = longitudinal * friction;
            double next = free - (actual + braking) * dt / wheelMass;
            // Bound the virtual tread speed when a tire spins on a low-grip patch.
            double maxSlipSpeed = JsMath.Max(6, Math.Abs(w.LongSpeed) * 0.6);
            car.TreadSpeed[i] = JsMath.Clamp(next, w.LongSpeed - maxSlipSpeed, w.LongSpeed + maxSlipSpeed);
            w.SlipRatio = (car.TreadSpeed[i] - w.LongSpeed) / slipDenominator;
            return (actual, lateral * friction);
        }

        /// <summary>
        /// solver.js holdTire: static friction. A braked, nearly stationary tyre sticks through a stiff damped bristle (an anchor
        /// deflection in the contact plane), capped by static friction and by what the brake can hold; it releases into the sliding
        /// model above HoldExitMps. Returns false (and resets the hold) when the tyre is not held.
        /// </summary>
        public static bool HoldTire(VehicleChassis car, int i, WheelSample w, double drive, double brake, double dt, double update, double surfaceGrip,
            out double longitudinal, out double lateral)
        {
            DynamicsTuning t = car.Tuning;
            TireHold hold = car.Holds[i];
            double speed = JsMath.Hypot(w.LongSpeed, w.SideSpeed);
            double cap = JsMath.Min(w.Load * t.Grip * surfaceGrip * w.Tire.Grip * t.StaticGripScale, brake - Math.Abs(drive));
            if (!(cap > t.BrakeN * VehicleDynamics.HoldMinBrake) || speed >= (hold.Active ? VehicleDynamics.HoldExitMps : VehicleDynamics.HoldEnterMps))
            {
                hold.Active = false;
                hold.X = hold.Y = 0;
                longitudinal = lateral = 0;
                return false;
            }
            hold.Active = true;
            if (JsMath.Truthy(update))
            {
                hold.X += w.LongSpeed * update;
                hold.Y += w.SideSpeed * update;
            }
            double mass = car.MassKg / 4, stiffness = mass * (VehicleDynamics.HoldOmega * VehicleDynamics.HoldOmega),
                damping = 2 * mass * VehicleDynamics.HoldOmega;
            double x = -(stiffness * hold.X + damping * w.LongSpeed), y = -(stiffness * hold.Y + damping * w.SideSpeed);
            double magnitude = JsMath.Hypot(x, y);
            if (magnitude > cap)
            {
                // Past the friction limit the bristle slides: keep the force on the circle and re-seat the anchor under it.
                x *= cap / magnitude;
                y *= cap / magnitude;
                hold.X = -(x + damping * w.LongSpeed) / stiffness;
                hold.Y = -(y + damping * w.SideSpeed) / stiffness;
            }
            longitudinal = x;
            lateral = y;
            return true;
        }

        /// <summary>
        /// solver.js stepChassis: one fixed solver tick (dt = <see cref="VehicleDynamics.Step"/>) for a car with a physics body.
        /// Call it with the body's pose and velocity before the physics step; set car.SignedSpeed to
        /// <see cref="VehicleDynamics.LongitudinalSpeed"/> of that velocity first. throttle is the signed engine demand
        /// (controls.Throttle x controls.Gear x power scale). tick is the system's tick counter (tier sampling phase).
        /// </summary>
        public static void StepChassis(VehicleChassis car, BodyPose centerPose, BodyVelocity velocity, IVehiclePhysics physics,
            VehicleControls controls, bool running, double throttle, double dt, long tick, double surfaceGrip = 1)
        {
            DynamicsTuning t = car.Tuning;
            int interval = VehicleDynamics.TierInterval(car.Tier);
            bool crossing = false;
            if (interval > 1 && Math.Abs(car.SignedSpeed) * dt * interval > t.RadiusM)
            {
                foreach (WheelSample w in car.Wheels)
                {
                    if (w.Lift > 0 || (w.Grounded && w.Normal.Y < 0.99)) { crossing = true; break; }
                }
            }
            double sampledDt = 0;
            if (tick % interval == 0 || car.Wheels.Length == 0 || crossing || car.ResampleTires)
            {
                sampledDt = dt * (crossing ? 1 : interval);
                SampleTires(car, centerPose, velocity, physics, controls.Steer, sampledDt);
                car.ResampleTires = false;
            }
            if (car.Holds == null)
            {
                car.Holds = new TireHold[4];
                for (int i = 0; i < 4; i++) car.Holds[i] = new TireHold();
            }
            double torque = Gearbox(car, controls, throttle, car.SignedSpeed, running);
            Vec3 position = centerPose.Position;
            Quat quaternion = centerPose.Rotation;
            double driveN = 0;
            for (int i = 0; i < car.Wheels.Length; i++)
            {
                WheelSample w = car.Wheels[i];
                if (!w.Grounded)
                {
                    car.TreadSpeed[i] = car.SignedSpeed;
                    car.Holds[i].Active = false;
                    car.Holds[i].X = car.Holds[i].Y = 0;
                    continue;
                }
                bool handbrake = controls.Handbrake && !w.Front;
                double brake = controls.Brake * t.BrakeN * (w.Front ? 1 : 0.74) + (handbrake ? t.HandbrakeN : 0);
                double drive = torque * (w.Front ? 1 - t.RearDrive : t.RearDrive) / (2 * w.RadiusM);
                driveN += drive;
                double limit = w.Load * t.Grip * surfaceGrip * w.Tire.Grip * (handbrake ? t.HandbrakeGrip : 1);
                double lateralScale = handbrake ? 0.34 : 1;
                double longitudinal, lateral;
                if (HoldTire(car, i, w, drive, brake, dt, sampledDt, surfaceGrip, out longitudinal, out lateral))
                {
                    w.SlipRatio = 0;
                    car.TreadSpeed[i] = w.LongSpeed;
                }
                else if (car.Tier == DynamicsTier.High)
                {
                    (longitudinal, lateral) = HighLongitudinal(car, i, w, drive, brake, limit, lateralScale, dt);
                }
                else
                {
                    double stopForce = w.LongSpeed * car.MassKg / (4 * dt * interval);
                    longitudinal = drive - JsMath.Sign(stopForce) * JsMath.Min(Math.Abs(stopForce), brake + t.RollingN);
                    lateral = w.Lateral * lateralScale;
                    double scale = JsMath.Min(1, limit / JsMath.Max(1e-12, JsMath.Hypot(longitudinal, lateral)));
                    longitudinal *= scale;
                    lateral *= scale;
                    w.SlipRatio = 0;
                    car.TreadSpeed[i] = w.LongSpeed;
                }
                // Energy lost deforming the tire or scraping the rim acts at this wheel's contact patch.
                if (JsMath.Truthy(w.Tire.ExtraRollingN))
                {
                    longitudinal -= w.Tire.ExtraRollingN * JsMath.Clamp(w.LongSpeed * 4, -1, 1) * JsMath.Min(1, w.Load * 4 / (car.MassKg * 9.81));
                }
                Vec3 force = w.Normal * w.Load + (w.Forward * longitudinal + w.Side * lateral);
                if (w.Load > 0)
                {
                    physics.ApplyForce(car.Body, force, position + quaternion.Rotate(w.LocalPoint));
                    if (w.Ground != 0) physics.ApplyForce(w.Ground, force * -1, w.Point);
                }
            }
            var planarVelocity = new Vec3(velocity.Linear.X, 0, velocity.Linear.Z);
            double speed = planarVelocity.Norm();
            Vec3 drag = planarVelocity * (-t.Drag * speed);
            Vec3 aero = JsMath.Truthy(t.Downforce) ? drag + quaternion.Rotate(new Vec3(0, -1, 0)) * (t.Downforce * (speed * speed)) : drag;
            if (aero.Norm() > 0) physics.ApplyForce(car.Body, aero);
            car.DriveN = driveN;
        }

        /// <summary>A tyre that struck a wall or step (solver.js tireImpactProbes): the contact point and the closing speed.</summary>
        public struct TireImpact
        {
            public bool Hit;
            public Vec3 Point;
            public double Speed;
        }

        /// <summary>
        /// solver.js tireImpactProbes: the chassis boxes clear the tyres, so hard steps and wheel-height walls can strike a tyre before
        /// the body. Probes each intact tyre's leading lower tread; returns null when the impact ray has no mask or nothing is struck.
        /// </summary>
        public static TireImpact[] TireImpactProbes(VehicleChassis car, BodyPose pose, BodyVelocity velocity, IVehiclePhysics physics, double dt)
        {
            if (car.ImpactRay.Mask == 0) return null;
            double threshold = car.Tuning.TireDamage.ImpactSpeedMps;
            Vec3 up = pose.Rotation.Rotate(Up);
            TireImpact[] hits = null;
            for (int i = 0; i < car.Wheels.Length; i++)
            {
                if (car.Tires[i].Condition != TireCondition.Intact) continue;
                WheelSample wheel = car.Wheels[i];
                Vec3 arm = pose.Rotation.Rotate(wheel.LocalHub);
                Vec3 hubVelocity = velocity.Linear + Vec3.Cross(velocity.Angular, arm);
                var planar = new Vec3(hubVelocity.X, 0, hubVelocity.Z);
                double speed = planar.Norm();
                if (!JsMath.Truthy(speed) || speed < threshold) continue;
                Vec3 from = (pose.Position + arm) + up * (-wheel.RadiusM * 0.66);
                Vec3 to = from + planar * (wheel.RadiusM * 0.75 / speed + dt);
                if (!physics.Raycast(from, to, car.ImpactRay, out RayHit hit) || Math.Abs(hit.Normal.Y) > 0.6) continue;
                Vec3 relative = hit.Handle == 0 ? hubVelocity : hubVelocity - physics.LinearVelocity(hit.Handle);
                double impactSpeed = -Vec3.Dot(relative, hit.Normal);
                if (impactSpeed >= threshold)
                {
                    hits = hits ?? new TireImpact[4];
                    hits[i] = new TireImpact { Hit = true, Point = hit.Point, Speed = impactSpeed };
                }
            }
            return hits;
        }
    }
}
