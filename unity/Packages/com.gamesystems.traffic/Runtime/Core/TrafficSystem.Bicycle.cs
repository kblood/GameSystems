using System;

namespace GameSystems.Traffic
{
    /// <summary>
    /// Kinematic bicycle bodies (<see cref="TrafficSystemOptions.Bicycle"/>). The lane logic is untouched: IDM, MOBIL, junctions and the
    /// route still move a car's <c>S</c> along its lane. Its pose is a body of its own: the rear axle moves only along the heading, the
    /// heading turns only with forward motion (curvature tan(steer) / wheelbase), the wheels turn at a bounded rate up to a bounded angle,
    /// and braking is bounded. The body chases its lane (with the lane change, avoidance and layby offsets) by pure pursuit, and its
    /// distance travelled is the lane progress, so it never moves sideways and never runs ahead of the sim's gap. Cars in the far band
    /// (out of sight) keep the cheap lane pose.
    /// </summary>
    public sealed partial class TrafficSystem
    {
        /// <summary>Braking bound (m/s^2): a firm emergency stop. The gap clamp still stops a car that cannot (a person steps out in front).</summary>
        public const double MaxBrake = 8.5;
        /// <summary>How fast the front wheels turn (rad/s) and the sideways acceleration a car's steering keeps under (m/s^2).</summary>
        public const double SteerRate = 0.9, LateralAccel = 5.0;
        /// <summary>A person within this of a car's path is braked for (m, centre to path): the player, a walker; and the body's own line.</summary>
        public const double PlayerPath = 2.05, WalkerPath = 1.45, PlayerBody = 1.55;
        /// <summary>The most a car moves over in its lane to pass the player on foot (m), below what speed it starts to, and its pace meanwhile.</summary>
        public const double MaxAvoid = 0.9, AvoidStart = 6, AvoidSpeed = 4.5;
        /// <summary>How far ahead a car looks for people (m from its centre).</summary>
        public const double SeePeople = 27;
        public const double HalfWidth = 0.95;

        private readonly bool bicycle;
        private SimulationBand driveBand;
        private int hardStops, bodySnaps;

        /// <summary>Bicycle bodies: steps where the brake bound could not stop a car in its gap, and bodies put back on their lane.</summary>
        public int HardStops => hardStops;
        public int BodySnaps => bodySnaps;
        public bool Bicycle => bicycle;

        /// <summary>The lane point <paramref name="metres"/> ahead of a car along its route, moved <paramref name="offset"/> to its side as UpdatePose does.</summary>
        private TrafficPose PointAhead(TrafficCar car, double metres, double offset)
        {
            var edge = Network.Edge(car.Edge);
            double s = car.S + metres;
            int index = 0;
            while (s > edge.Length)
            {
                var next = index + 1 < car.Route.Count ? Network.Edge(car.Route[index + 1]) : null;
                if (next == null) { s = edge.Length; break; }
                s -= edge.Length;
                edge = next;
                index++;
            }
            var pose = TrafficGraph.SampleArc(edge, JsMath.Max(0, s));
            if (offset != 0)
            {
                pose.X -= Math.Cos(pose.Yaw) * offset;
                pose.Z += Math.Sin(pose.Yaw) * offset;
            }
            return pose;
        }

        /// <summary>
        /// People and obstacles in a bicycle car's way. Vehicles as the JS has it. A person counts when he is within
        /// <see cref="PlayerPath"/> / <see cref="WalkerPath"/> of the path the car will take (its lane, with the offset it steers to) or of
        /// its own line ahead; the car brakes to stop short of him. The player on foot near the lane's edge is passed by moving over at most
        /// <see cref="MaxAvoid"/>, only below <see cref="AvoidStart"/> and only where nothing is on that side.
        /// </summary>
        private void Scan(TrafficCar car, TrafficEdge edge, TrafficQualityConfig config, ref double obstacle, ref bool playerBlocked, ref double avoid, ref bool avoiding, ref SpatialAgent blocker)
        {
            double forward = Math.Sin(car.Pose.Yaw), along = Math.Cos(car.Pose.Yaw);
            double carY = car.Pose.HasY ? car.Pose.Y : 0;
            foreach (var other in nearby)
            {
                bool steered = SteeredCar(car, other), facing = steered && Math.Cos(other.Pose.Yaw - car.Pose.Yaw) < 0;
                if (!other.Obstacle && other.Kind != "pedestrian" && !steered) continue;
                var at = other.Pose;
                if (Math.Abs((at.HasY ? at.Y : 0) - carY) > 2.6) continue;
                double dx = at.X - car.Pose.X, dz = at.Z - car.Pose.Z;
                double front = dx * forward + dz * along;
                double signedSide = dx * along - dz * forward;
                bool player = other.Kind == "player";
                if (!player && other.Kind != "pedestrian")
                {
                    if (PlayerVehicleAhead(car, other, ref obstacle, ref blocker)) continue;
                    // 0.10.1: a steered car facing it (one passing, out in its lane) is seen further off and stopped for further off: room
                    // to finish its pass (and it backs off, as for the player's vehicle face to face with it: Standoff)
                    if (front < 0 || front >= (facing ? 28 : 19) || Math.Abs(signedSide) > 2.05) continue;
                    double g = JsMath.Max(0, front - Span(car, other));
                    if (facing) g = JsMath.Max(0, g - PassYield);
                    if (g < obstacle) { obstacle = g; blocker = other; }
                    continue;
                }
                // a player being passed keeps the car over until its tail is by him
                double tail = player && car.Avoid != 0 ? -(car.Length / 2 + 1.5) : 0;
                if (front < tail || front >= SeePeople) continue;
                // where he stands across the lane at his distance ahead (unshifted lane, layby kept)
                var lane = PointAhead(car, front, car.LaybyNow);
                double across = (at.X - lane.X) * Math.Cos(lane.Yaw) - (at.Z - lane.Z) * Math.Sin(lane.Yaw);
                double path = player ? PlayerPath : WalkerPath;
                double want = 0;
                if (player && config.Change && edge.IsLane && edge.Length - car.S > 6 && front < 20)
                {
                    double sign = across >= 0 ? 1 : -1, need = path + 0.15 - Math.Abs(across);
                    bool already = car.Avoid * sign > 0.05;
                    if (need > 0 && need <= MaxAvoid && (car.Speed < AvoidStart || already) && Room(car, sign, need, other)) want = sign * need;
                }
                if (want != 0)
                {
                    avoiding = true;
                    if (Math.Abs(want) > Math.Abs(avoid)) avoid = want;
                }
                if (front < 0) continue;
                double offset = want != 0 ? want : car.Avoid;
                bool inPath = Math.Abs(across + offset) < path;
                bool inLine = Math.Abs(signedSide) < (player ? PlayerBody : WalkerPath);
                if (!inPath && !inLine) continue;
                double gapTo = JsMath.Max(0, front - (car.Length / 2 + 0.325));
                if (gapTo < obstacle) { obstacle = gapTo; blocker = other; }
                if (player && gapTo < 12) playerBlocked = true;
            }
        }

        /// <summary>The player's vehicle in the spatial hash: OpenCity's "player-car" and the corners of a wide one ("player-car-corner").</summary>
        public static bool PlayerVehicle(string kind) => kind == "player-car" || kind == "player-car-corner";

        /// <summary>
        /// A standoff: the player's vehicle stands (under 0.6 m/s) closer than <see cref="StandoffNear"/> in front of a stopped car (further
        /// once it has begun, so backing off does not end it). After <see cref="StandoffRelease"/> s the car gives up its turn at the
        /// junction (a player may never move, and the other approaches must not wait on him), after <see cref="StandoffHonk"/> s it honks
        /// (only when it could go on but for him, or he faces it) and looks for a lane change round him, and when he faces it (head on, or
        /// across its lane) or stands alongside it (0.9.0: pulls out beside it) it backs <see cref="BackDistance"/> m after
        /// <see cref="StandoffBack"/> s, once, where there is room behind, and holds until he goes.
        /// </summary>
        public const double StandoffNear = 3, StandoffRelease = 1, StandoffHonk = 2, StandoffBack = 3, BackDistance = 2.5, BackSpeed = 1.2, BackClear = 1;
        private int reversals;
        /// <summary>Standoffs in which a car backed off for the player's vehicle.</summary>
        public int Reversals => reversals;

        private bool Standoff(TrafficCar car, SpatialAgent blocker, double obstacle)
        {
            double reach = car.StandoffSince != null ? StandoffNear + BackDistance + 1 : StandoffNear;
            // 0.10.1: and a steered car face to face with it (one passing, out in its lane, that cannot get by it; creeping on, too)
            bool facing = blocker is TrafficCar t && t != car && t.Steered && Math.Cos(t.Pose.Yaw - car.Pose.Yaw) < 0;
            bool on = blocker != null && (PlayerVehicle(blocker.Kind) || facing) && obstacle < reach && (blocker.Speed < 0.6 || facing) && car.Speed < 0.5 &&
                car.Pursuit == null && car.Criminal == null && !car.Stationary;
            if (on) { if (car.StandoffSince == null) car.StandoffSince = now; }
            else { car.StandoffSince = null; car.BackedOff = false; car.BackLeft = 0; }
            return on;
        }

        /// <summary>
        /// 0.9.0: how far beside a car's side the player's vehicle may reach and still stand alongside it (m): within
        /// <see cref="HalfWidth"/> + this of its line, between its bumpers.
        /// </summary>
        public const double AlongsideReach = 1.2;

        /// <summary>
        /// 0.9.0: does the player's vehicle, in a standoff with this car, reach back alongside its body (by its outline, or its points in
        /// the hash: a wide car's corners, a point for anything else)? Then it is pulling out from the kerb, or cutting in, beside this car,
        /// not queued ahead of it, and neither can go: its nose is in this car's way and this car is in the way it turns into the lane by.
        /// The car gives way as it does to one face to face with it (backs off once after <see cref="StandoffBack"/> s, where there is
        /// room, and holds until he goes). One queued ahead the same way never reaches back past the car's front bumper.
        /// </summary>
        private bool Alongside(TrafficCar car)
        {
            double forward = Math.Sin(car.Pose.Yaw), along = Math.Cos(car.Pose.Yaw), half = car.Length / 2, side = HalfWidth + AlongsideReach;
            double carY = car.Pose.HasY ? car.Pose.Y : 0;
            foreach (var other in nearby)
            {
                if (!PlayerVehicle(other.Kind) || Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - carY) > 2.6) continue;
                if (!Outline(other, outline))
                {
                    outline.Clear();
                    outline.Add((other.Pose.X, other.Pose.Z));
                }
                foreach (var p in outline)
                {
                    double dx = p.X - car.Pose.X, dz = p.Z - car.Pose.Z;
                    if (Math.Abs(dx * forward + dz * along) <= half && Math.Abs(dx * along - dz * forward) < side) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Does the player's vehicle going this car's way, <paramref name="at"/> m along its lane, wait for a reason: a traffic car within
        /// 12 m beyond him (<paramref name="beyond"/>: the gap from him to the car ahead), or the line of a signal that is not green for
        /// this lane's movement within 12 m? A car behind him then waits quietly; it honks only at one who stands for nothing.
        /// </summary>
        private bool Waiting(TrafficEdge edge, TrafficEdge next, double at, double beyond)
        {
            if (beyond < 12) return true;
            if (next == null || !edge.IsLane || next.IsLane || edge.Length - at > 12) return false;
            var intersection = Network.Intersections.Get(next.Intersection);
            return intersection != null && intersection.Mode == "signal" && SignalNow(intersection).Green != next.Group;
        }

        /// <summary>One step of backing off along its lane (straight back along the heading, at <see cref="BackSpeed"/>); false when there is no room.</summary>
        private bool Reverse(TrafficCar car, double dt)
        {
            double back = JsMath.Min(JsMath.Min(BackSpeed * dt, car.BackLeft), JsMath.Min(car.S, RoomBehind(car)));
            if (!(back > 1e-4)) { car.BackLeft = 0; return false; }
            if (car.BackLeft == BackDistance) reversals++;
            car.S -= back;
            car.BackLeft -= back;
            if (car.BackLeft < 1e-3) car.BackLeft = 0;
            car.Speed = 0; car.Accel = 0; car.Braking = false;
            if (car.Body)
            {
                car.Pose.X -= Math.Sin(car.Pose.Yaw) * back;
                car.Pose.Z -= Math.Cos(car.Pose.Yaw) * back;
            }
            else UpdatePose(car);
            return true;
        }

        /// <summary>How far a car can back before it comes within <see cref="BackClear"/> m of a car, a vehicle or a person behind it (m).</summary>
        private double RoomBehind(TrafficCar car)
        {
            double forward = Math.Sin(car.Pose.Yaw), along = Math.Cos(car.Pose.Yaw), carY = car.Pose.HasY ? car.Pose.Y : 0, room = double.PositiveInfinity;
            foreach (var other in nearby)
            {
                if (!other.Obstacle && other.Kind != "pedestrian" && !Ordinary(other)) continue;
                if (Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - carY) > 2.6) continue;
                double dx = other.Pose.X - car.Pose.X, dz = other.Pose.Z - car.Pose.Z;
                double behind = -(dx * forward + dz * along), side = Math.Abs(dx * along - dz * forward);
                if (behind <= 0 || side > 1.8) continue;
                double reach = Ordinary(other) ? other.Length / 2 : 0.5;
                room = JsMath.Min(room, behind - car.Length / 2 - reach - BackClear);
            }
            return JsMath.Max(0, room);
        }

        /// <summary>Is the side a car would move over to (<paramref name="sign"/> as the person's side, so it moves the other way) clear?</summary>
        private bool Room(TrafficCar car, double sign, double need, SpatialAgent passing)
        {
            double forward = Math.Sin(car.Pose.Yaw), along = Math.Cos(car.Pose.Yaw);
            foreach (var other in nearby)
            {
                if (ReferenceEquals(other, passing)) continue;
                double dx = other.Pose.X - car.Pose.X, dz = other.Pose.Z - car.Pose.Z;
                double front = dx * forward + dz * along;
                if (front < -6 || front > 18) continue;
                double away = -(dx * along - dz * forward) * sign; // + on the side it moves to
                bool person = other.Kind == "player" || other.Kind == "pedestrian";
                double reach = need + HalfWidth + (person ? 0.6 : HalfWidth + 0.4);
                if (away > 0.6 && away < reach) return false;
            }
            return true;
        }

        /// <summary>
        /// One step of a car's body: <paramref name="step"/> is how far the sim moved it along its lane in <paramref name="dt"/>. Sub-steps of
        /// at most 0.1 s; pure pursuit from the rear axle to a point ahead on the lane, the wheel angle rate- and grip-bounded, the rear axle
        /// carried along the heading (midpoint), the centre put back a half wheelbase ahead. The distance travelled is the lane progress
        /// with a bounded correction towards the car's place on the lane, so body and lane stay together.
        /// </summary>
        private static double Distance(TrafficPose a, TrafficPose b) => JsMath.Hypot(a.X - b.X, a.Z - b.Z);

        private void StepBody(TrafficCar car, double dt, double step)
        {
            double offset = car.Avoid + car.LaybyNow + car.Lateral;
            var here = PointAhead(car, 0, offset);
            // 0.7.1: a body put back on its lane (from off-lane driving, a teleport) is not put down in the player's vehicle standing
            // there (a police unit that closed in, then went searching beside his car): it holds where it is until there is room
            if ((!car.Body || Math.Abs((here.X - car.Pose.X) * Math.Sin(car.Pose.Yaw) + (here.Z - car.Pose.Z) * Math.Cos(car.Pose.Yaw)) > 6 ||
                 Math.Abs((here.X - car.Pose.X) * Math.Cos(car.Pose.Yaw) - (here.Z - car.Pose.Z) * Math.Sin(car.Pose.Yaw)) > 3.5) &&
                Distance(here, car.Pose) > 0.5 && PlayerVehicleAt(here, car.Length))
            {
                car.S -= step;
                car.Speed = 0;
                return;
            }
            if (!car.Body)
            {
                car.Pose = here;
                car.Body = true;
                car.Steer = 0;
                car.Curvature = 0;
                return;
            }
            double yaw = car.Pose.Yaw, fx = Math.Sin(yaw), fz = Math.Cos(yaw);
            double ex = here.X - car.Pose.X, ez = here.Z - car.Pose.Z;
            double alongError = ex * fx + ez * fz, sideError = ex * fz - ez * fx;
            if (Math.Abs(alongError) > 6 || Math.Abs(sideError) > 3.5)
            {
                // lost its lane (a teleport, a tight hairpin): back on it
                bodySnaps++;
                car.Pose = here;
                car.Steer = 0;
                car.Curvature = 0;
                return;
            }
            double travel = step > 0 ? JsMath.Max(0, step + Clamp(alongError * JsMath.Min(1, 2 * dt), -0.5 * step, 0.5 * step)) : 0;
            double wheelbase = car.Wheelbase > 0.5 ? car.Wheelbase : 2.68, half = wheelbase / 2;
            double maxSteer = car.MaxSteer > 0 ? car.MaxSteer : 0.51;
            double speed = dt > 0 ? travel / dt : 0;
            double grip = speed > 0.5 ? JsMath.Min(maxSteer, Math.Atan(wheelbase * LateralAccel / (speed * speed))) : maxSteer;
            double look = Clamp(3.2 + 0.55 * JsMath.Max(speed, car.Speed), 3.5, 11);
            int n = Math.Max(1, (int)Math.Ceiling(dt / 0.1 - 1e-9));
            double h = dt / n, d = travel / n;
            double rx = car.Pose.X - fx * half, rz = car.Pose.Z - fz * half;
            for (int i = 0; i < n; i++)
            {
                var carrot = PointAhead(car, JsMath.Max(0.5, look - step + step * (i + 1) / n), offset);
                double want = Clamp(TrafficModel.PursuitSteering(rx, rz, yaw, carrot.X, carrot.Z, wheelbase, maxSteer) * maxSteer, -grip, grip);
                car.Steer = Clamp(car.Steer + Clamp(want - car.Steer, -SteerRate * h, SteerRate * h), -maxSteer, maxSteer);
                double turn = d * Math.Tan(car.Steer) / wheelbase;
                double mid = yaw + turn / 2;
                rx += d * Math.Sin(mid);
                rz += d * Math.Cos(mid);
                yaw = WrapAngle(yaw + turn);
            }
            car.Curvature = Math.Tan(car.Steer) / wheelbase;
            car.Pose.X = rx + Math.Sin(yaw) * half;
            car.Pose.Z = rz + Math.Cos(yaw) * half;
            car.Pose.Yaw = yaw;
            car.Pose.Y = here.Y;
            car.Pose.HasY = here.HasY;
            car.Pose.Pitch = here.Pitch;
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
