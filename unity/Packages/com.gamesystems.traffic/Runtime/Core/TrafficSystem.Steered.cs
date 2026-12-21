using System;

namespace GameSystems.Traffic
{
    /// <summary>
    /// Steered cars: a car without a physics body whose <see cref="TrafficCar.Intercept"/> gives a goal is driven to it as a kinematic
    /// bicycle off its lane (a police unit closing in on a suspect along a road path, against the traffic if it must) instead of along
    /// its lane. It brakes for anything in the corridor ahead (traffic cars, the player and his vehicle, walkers, obstacles), steps out
    /// sideways round something that stands in its way, and stops for <see cref="TrafficCar.HaltUntil"/>. Its lane is the nearest one,
    /// so the cars on that lane see it ahead of them. Once the goal is gone (null) the car is put back on the nearest lane that runs its
    /// way and drives on as traffic. Cars with a physics body keep the physics intercept (<see cref="InterceptControls"/>).
    /// </summary>
    public sealed partial class TrafficSystem
    {
        /// <summary>A steered car's acceleration and its comfortable braking (m/s^2), and how hard it may turn its wheels (rad/s).</summary>
        public const double SteerAccel = 4.2, SteerBrake = 6.5, SteerWheelRate = 1.6;
        /// <summary>How far round an obstacle a steered car moves over (m), and the clearance it keeps beside and before one (m).</summary>
        public const double SteerSidestep = 2.7, SteerClear = 0.35, SteerStopShort = 1.6;
        private int steeredSteps;

        /// <summary>Steps driven by a steered goal (all cars, this session).</summary>
        public int SteeredSteps => steeredSteps;

        private void Steered(TrafficCar car, InterceptGoal goal, double dt)
        {
            steeredSteps++;
            if (!car.Steered)
            {
                car.Steered = true;
                car.Avoid = 0;
                car.Lateral = 0;
                scheduler.Paths.Cancel(car.Id);
            }
            nearby.Clear();
            scheduler.Spatial.Query(car.Pose.X, car.Pose.Z, 32, (item, _) => item != car, nearby);
            double yaw = car.Pose.Yaw, fx = Math.Sin(yaw), fz = Math.Cos(yaw);
            double reach = JsMath.Max(14, car.Speed * 1.7 + 9);
            // the corridor straight on, and one a sidestep to either side: the clearest wins, the current one unless another is much clearer
            double here = Corridor(car, car.Avoid, reach, out var blocker);
            double want = car.Avoid;
            // 0.10.0: a car passing a standing obstacle (TrafficSystem.Pass.cs) is steered round it by its goal, not by a sidestep
            if (car.Pass != null) want = 0;
            else if (blocker != null && Math.Abs(blocker.Speed) < 2 && here < 16)
            {
                double best = here;
                foreach (double side in new[] { SteerSidestep, -SteerSidestep, 0.0 })
                {
                    if (Math.Abs(side - car.Avoid) < 0.1) continue;
                    double gap = Corridor(car, side, reach, out _);
                    if (gap > best + 3) { best = gap; want = side; }
                }
            }
            else if (blocker == null && Math.Abs(car.Avoid) > 0.05 && Corridor(car, 0, reach, out _) >= reach) want = 0;
            car.Avoid += (want - car.Avoid) * JsMath.Min(1, dt * 2.5);
            double gapAhead = Corridor(car, car.Avoid, reach, out blocker);
            // 0.7.1: the corridor moved over by the sidestep is where the car is going, not yet where its body is: the player's vehicle
            // in its own line still stops it (a police unit closing in drove 1.9 m into the side of the player's car it was stepping round)
            double own = Corridor(car, 0, reach, out var mine, true);
            if (own < gapAhead) { gapAhead = own; blocker = mine; }
            car.Blocked = blocker != null && gapAhead < 6 && goal.Speed > 1;

            double target = JsMath.Max(0, goal.Speed);
            if (car.HaltUntil > now) target = 0;
            if (gapAhead < double.PositiveInfinity) target = JsMath.Min(target, Math.Sqrt(JsMath.Max(0, 2 * SteerBrake * (gapAhead - SteerStopShort))));
            double before = car.Speed;
            double speed = target > before ? JsMath.Min(target, before + SteerAccel * dt) : JsMath.Max(target, before - MaxBrake * dt);
            speed = JsMath.Max(0, speed);
            double travel = (before + speed) / 2 * dt;
            if (gapAhead < double.PositiveInfinity) travel = JsMath.Min(travel, JsMath.Max(0, gapAhead - 0.3));

            // pure pursuit from the rear axle to the goal, moved over by the sidestep
            double gx = goal.X - car.Pose.X, gz = goal.Z - car.Pose.Z, gd = JsMath.Max(1e-6, JsMath.Hypot(gx, gz));
            double tx = goal.X - gz / gd * car.Avoid, tz = goal.Z + gx / gd * car.Avoid;
            double wheelbase = car.Wheelbase > 0.5 ? car.Wheelbase : 2.68, half = wheelbase / 2;
            double maxSteer = car.MaxSteer > 0 ? car.MaxSteer : 0.51;
            double grip = speed > 0.5 ? JsMath.Min(maxSteer, Math.Atan(wheelbase * LateralAccel * 1.3 / (speed * speed))) : maxSteer;
            int n = Math.Max(1, (int)Math.Ceiling(dt / 0.1 - 1e-9));
            double h = dt / n, d = travel / n;
            double rx = car.Pose.X - fx * half, rz = car.Pose.Z - fz * half;
            for (int i = 0; i < n; i++)
            {
                double steerTo = Clamp(TrafficModel.PursuitSteering(rx, rz, yaw, tx, tz, wheelbase, maxSteer) * maxSteer, -grip, grip);
                car.Steer = Clamp(car.Steer + Clamp(steerTo - car.Steer, -SteerWheelRate * h, SteerWheelRate * h), -maxSteer, maxSteer);
                double turn = d * Math.Tan(car.Steer) / wheelbase;
                double mid = yaw + turn / 2;
                rx += d * Math.Sin(mid);
                rz += d * Math.Cos(mid);
                yaw = WrapAngle(yaw + turn);
            }
            if (car.Pass != null && PassTouches(car, rx + Math.Sin(yaw) * half, rz + Math.Cos(yaw) * half, yaw))
            {
                // it would come too close to the obstacle it passes: it waits, wheels turned, rather than touch it
                rx = car.Pose.X - fx * half; rz = car.Pose.Z - fz * half; yaw = car.Pose.Yaw; speed = 0;
            }
            car.Curvature = Math.Tan(car.Steer) / wheelbase;
            car.Accel = dt > 0 ? (speed - before) / dt : 0;
            car.Speed = speed;
            car.Braking = speed < before - 0.18 * dt || speed < 0.4 && target < 0.4;
            car.Body = true;
            car.Pose.X = rx + Math.Sin(yaw) * half;
            car.Pose.Z = rz + Math.Cos(yaw) * half;
            car.Pose.Yaw = yaw;

            // its lane: the one it is on now (whichever way), for the cars behind it and the height of the road
            var edge = Network.Edge(car.Edge);
            var on = edge != null ? TrafficGraph.ProjectArc(edge, car.Pose.X, car.Pose.Z) : default;
            // 0.14.0: a through pass keeps its lane, connector and exit itself (Passing), so the junction sees it cross
            bool through = car.Pass?.Through != null && edge != null;
            if (!through && (edge == null || !edge.IsLane || on.Distance > 2.5))
            {
                var lane = NearestLane(car.Pose.X, car.Pose.Z, car.Pose.HasY ? car.Pose.Y : (double?)null);
                if (lane != null && lane != edge)
                {
                    edge = lane;
                    car.Edge = lane.Id;
                    car.Route = new System.Collections.Generic.List<string> { lane.Id };
                    on = TrafficGraph.ProjectArc(lane, car.Pose.X, car.Pose.Z);
                }
            }
            if (edge != null)
            {
                car.S = on.S;
                var road = TrafficGraph.SampleArc(edge, on.S);
                car.Pose.HasY = road.HasY;
                car.Pose.Y = road.Y;
                car.Pose.Pitch = 0;
            }
            Index(car);
        }

        /// <summary>The free distance ahead of a steered car's front in its corridor moved over by <paramref name="offset"/> (infinite when clear); only the player's vehicle when <paramref name="playerOnly"/>.</summary>
        private double Corridor(TrafficCar car, double offset, double reach, out SpatialAgent blocker, bool playerOnly = false)
        {
            blocker = null;
            double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw), carY = car.Pose.HasY ? car.Pose.Y : 0;
            double gap = double.PositiveInfinity;
            foreach (var other in nearby)
            {
                bool person = other.Kind == "pedestrian" || other.Kind == "player";
                if (!Ordinary(other) && !other.Obstacle && !person && !PlayerVehicle(other.Kind)) continue;
                if (car.Pass != null && car.Pass.Passes(other)) continue;
                if (playerOnly && !PlayerVehicle(other.Kind)) continue;
                if (Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - carY) > 2.6) continue;
                double dx = other.Pose.X - car.Pose.X, dz = other.Pose.Z - car.Pose.Z;
                double front = dx * fx + dz * fz;
                // + to the left of the heading: the sidestep's sign (a goal moved over by +offset lies to its left)
                double left = -(dx * fz - dz * fx);
                double halfOther = person ? 0.4 : other.Kind == "player-car" && other.Width > 0 ? other.Width / 2 : HalfWidth;
                if (front < -1 || front > reach || Math.Abs(left - offset) > HalfWidth + halfOther + SteerClear) continue;
                double length = person ? 0.8 : double.IsNaN(other.Length) ? 4.6 : other.Length;
                double g = JsMath.Max(0, front - (double.IsNaN(car.Length) ? 4.6 : car.Length) / 2 - length / 2);
                if (g < gap) { gap = g; blocker = other; }
            }
            return gap;
        }

        /// <summary>A steered car back on a lane: the nearest one running its way (any, when none does), its route begun again.</summary>
        private void Reseat(TrafficCar car)
        {
            car.Steered = false;
            car.Blocked = false;
            car.Avoid = 0;
            double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw);
            TrafficEdge best = null, any = null;
            double bestD = double.PositiveInfinity, anyD = double.PositiveInfinity;
            foreach (var lane in Network.Lanes)
            {
                if (Network.IsClosed(lane.Id)) continue;
                var p = TrafficGraph.ProjectArc(lane, car.Pose.X, car.Pose.Z);
                if (p.Distance < anyD) { anyD = p.Distance; any = lane; }
                if (p.Distance >= bestD || p.Distance > 12) continue;
                var at = TrafficGraph.SampleArc(lane, p.S);
                if (Math.Sin(at.Yaw) * fx + Math.Cos(at.Yaw) * fz < 0.3) continue;
                bestD = p.Distance;
                best = lane;
            }
            var edge = best ?? any;
            if (edge == null) return;
            car.Edge = edge.Id;
            car.S = TrafficGraph.ProjectArc(edge, car.Pose.X, car.Pose.Z).S;
            car.Route = new System.Collections.Generic.List<string> { edge.Id };
            car.Waited = null; car.Granted = null; car.Committed = null; car.Gate = null; car.StoppedAt = null;
            scheduler.Paths.Cancel(car.Id);
            RequestRoute(car, car.Goal != edge.Id ? car.Goal : null);
            if (!bicycle) UpdatePose(car);
            Index(car);
        }
    }
}
