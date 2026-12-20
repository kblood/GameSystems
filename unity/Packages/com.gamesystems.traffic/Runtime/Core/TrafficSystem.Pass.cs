using System;
using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>
    /// 0.10.0: passing something that stands for good in a car's lane. A car without a physics body that has stood
    /// <see cref="PassDelay"/> s behind a standing obstacle in its lane (a car left there, a wreck, an emptied police car: anything the
    /// host marks stationary that is not a person or the player's vehicle) steps out round it into the lane beside it, the oncoming one
    /// too, once that is clear for <see cref="PassLook"/> m ahead. It is steered (TrafficSystem.Steered.cs) to a point on its own lane
    /// beyond the obstacle, stepping out only to the side it chose and braking for anything in its way, and is put back on its lane
    /// there. It gives up after <see cref="PassTimeout"/> s and does not try again for <see cref="PassRetry"/> s. Before 0.10.0 a car
    /// stood behind such an obstacle for good, and so did every car behind it (only the player's vehicle was ever driven round).
    /// With bicycle bodies only (<see cref="TrafficSystemOptions.Bicycle"/>): the JS port's lane poses (the goldens) are unchanged.
    /// 0.10.1: the oncoming lane must be clear for as far as traffic at the limit comes in the time the pass takes (not 70 m only), and
    /// is watched until the car is beside the obstacle: something closing turns it back in, steered, not snapped onto its lane. Two or
    /// more standing obstacles nose to tail are passed in one go. A car stands back only where it can begin a pass (on a lane with room
    /// beyond, not on a junction's connector), and a car given a steered goal or a physics body drops the pass it was on.
    /// </summary>
    public sealed partial class TrafficSystem
    {
        /// <summary>How long a car stands behind the obstacle before it passes (s), how far ahead the lane it steps into must be clear (m), the pace it passes at (m/s), when it gives up (s) and how long until it tries again (s).</summary>
        public const double PassDelay = 4, PassLook = 70, PassSpeed = 5, PassTimeout = 25, PassRetry = 10;
        /// <summary>How close the obstacle must be (m), and the room the car leaves beyond it before it is back on its lane (m).</summary>
        public const double PassNear = 11, PassBeyond = 5;
        /// <summary>The room a car wants before the obstacle to turn out round it (m: it backs into it first, where there is room behind) and how fast it backs (m/s).</summary>
        public const double PassRoom = 9, PassBackSpeed = 1.8;
        /// <summary>How far it turns out and back in again (m along the lane), and the room it keeps from the obstacle's box as it goes by (m).</summary>
        public const double PassRamp = 8, PassByClearance = 0.2;
        private int passes, passesGivenUp;

        /// <summary>Passes begun round a standing obstacle (all cars, this session), and those given up.</summary>
        public int Passes => passes;
        public int PassesGivenUp => passesGivenUp;

        /// <summary>A standing obstacle a car may pass: not a person, not the player's vehicle, not a car still in the traffic.</summary>
        private static bool Passable(SpatialAgent other) =>
            other != null && other.Stationary && other.Obstacle && other.Kind != "pedestrian" && other.Kind != "player" && !PlayerVehicle(other.Kind);

        /// <summary>A car that may pass at all: body-less ordinary traffic on a lane, not chasing, fleeing, answering a call, stopping or steered.</summary>
        private bool MayPass(TrafficCar car, TrafficEdge edge) =>
            bicycle && car.Physics == PhysicsTier.None && edge != null && edge.IsLane && car.Pursuit == null && car.Criminal == null &&
            car.Response == null && car.StopAt == null && car.Intercept == null && !car.Abandoning;

        /// <summary>
        /// Drive's stand-back: whether a car stops <see cref="PassRoom"/> m short of <paramref name="blocker"/> (room to turn out). Only
        /// where it could pass it: a car on a junction's connector stood back inside the junction, never passed, and was cleared away as gridlock.
        /// </summary>
        private bool StandsBack(TrafficCar car, TrafficEdge edge, SpatialAgent blocker) =>
            Passable(blocker) && MayPass(car, edge) && !double.IsNaN(PassPlan(car, edge, blocker, null, out _));

        private readonly List<SpatialAgent> passRun = new List<SpatialAgent>();

        /// <summary>
        /// Where along <paramref name="edge"/> a car is back on its line beyond <paramref name="blocker"/> and the standing obstacles nose to
        /// tail beyond it (too close to turn in between: collected in <paramref name="run"/> when given), and where the first one begins
        /// (<paramref name="begin"/>); NaN when the lane ends too soon for it.
        /// </summary>
        private double PassPlan(TrafficCar car, TrafficEdge edge, SpatialAgent blocker, List<SpatialAgent> run, out double begin)
        {
            double length = double.IsNaN(car.Length) ? TrafficModel.CarLength : car.Length;
            var at = TrafficGraph.ProjectArc(edge, blocker.Pose.X, blocker.Pose.Z);
            double half = (double.IsNaN(blocker.Length) ? TrafficModel.CarLength : blocker.Length) / 2;
            begin = at.S - half - length / 2 - 1.5;
            double end = at.S + half + length / 2 + 0.5;
            run?.Clear();
            passRun.Clear();
            scheduler.Spatial.Query(blocker.Pose.X, blocker.Pose.Z, 60, (item, _) => item != car && item != blocker && Passable(item), passRun);
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var other in passRun)
                {
                    if (run != null && run.Contains(other)) continue;
                    var o = TrafficGraph.ProjectArc(edge, other.Pose.X, other.Pose.Z);
                    double ohalf = (double.IsNaN(other.Length) ? TrafficModel.CarLength : other.Length) / 2;
                    if (o.Distance > 2.05 || o.S <= at.S || o.S - ohalf > end + PassRamp + length / 2 + 1) continue;
                    double oend = o.S + ohalf + length / 2 + 0.5;
                    if (oend <= end) continue;
                    end = oend;
                    run?.Add(other);
                    grew = true;
                }
            }
            return end + PassRamp > edge.Length - 0.5 ? double.NaN : end;
        }

        /// <summary>How far ahead (m) the lane it steps into must be clear: as far as traffic at the limit comes while it drives <paramref name="metres"/> out and back.</summary>
        private static double PassLookFor(TrafficEdge edge, TrafficEdge beside, double metres)
        {
            double limit = JsMath.Max(edge.SpeedLimit, beside != null ? beside.SpeedLimit : 0);
            if (!(limit > 0)) limit = 13.4;
            return PassLook + limit * (JsMath.Max(0, metres) / PassSpeed + 2);
        }

        /// <summary>
        /// Drive's check, behind the obstacle scan: a car that has stood <see cref="PassDelay"/> s behind a passable obstacle begins a
        /// pass when a lane beside it is clear. Only a body-less car of the ordinary traffic does (no chase, response, halt or stop), and
        /// it stands <see cref="PassRoom"/> m back from such an obstacle, room to turn out round it.
        /// </summary>
        private void PassCheck(TrafficCar car, TrafficEdge edge, SpatialAgent blocker, double obstacle)
        {
            bool waiting = Passable(blocker) && MayPass(car, edge) && obstacle < PassNear && car.Speed < 0.5 && car.HaltUntil <= now && car.BackLeft <= 0;
            if (!waiting) { car.PassWait = null; return; }
            if (car.PassWait == null) car.PassWait = now;
            if (now - car.PassWait.Value < PassDelay || now < car.PassAfter) return;
            // where the obstacle (and any nose to tail beyond it) stands along the lane, and where the car is back on its line beyond it
            var run = new List<SpatialAgent>();
            double end = PassPlan(car, edge, blocker, run, out double begin);
            if (double.IsNaN(end)) return;
            double back = JsMath.Max(0, PassRoom - obstacle);
            // the side away from the obstacle (left on a tie), where there is a lane and nothing in it ahead
            double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw);
            double dx = blocker.Pose.X - car.Pose.X, dz = blocker.Pose.Z - car.Pose.Z;
            double left = -(dx * fz - dz * fx);
            double first = left > 0.3 ? -1 : 1;
            double side = 0;
            foreach (double s in new[] { first, -first })
            {
                var beside = LaneBeside(car, s);
                if (beside == null) continue;
                double look = PassLookFor(edge, beside, end + PassRamp - car.S + back);
                if (!PassClear(car, s * SteerSidestep, blocker, run, look)) continue;
                side = s;
                break;
            }
            if (side == 0) return;
            car.Pass = new PassState
            {
                Edge = edge.Id, Obstacle = blocker, Others = run, Begin = begin, End = end, Side = side, Until = now + PassTimeout, Back = back,
            };
            car.PassWait = null;
            passes++;
            adapter.Emit("traffic:pass", car);
        }

        /// <summary>A lane (any way) a sidestep to <paramref name="side"/> of the car, or null.</summary>
        private TrafficEdge LaneBeside(TrafficCar car, double side)
        {
            double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw);
            // + left of the heading: (-fz, fx)
            double x = car.Pose.X - fz * side * SteerSidestep * 1.2, z = car.Pose.Z + fx * side * SteerSidestep * 1.2;
            var lane = NearestLane(x, z, car.Pose.HasY ? car.Pose.Y : (double?)null);
            if (lane == null || lane.Id == car.Edge) return null;
            return TrafficGraph.ProjectArc(lane, x, z).Distance < 1.6 ? lane : null;
        }

        /// <summary>
        /// Nothing but the obstacles passed (a car, a walker, an obstacle, the player) in the corridor <paramref name="offset"/> m to the
        /// left of the car (a sidestep; negative: to the right) for <paramref name="look"/> m ahead.
        /// </summary>
        private bool PassClear(TrafficCar car, double offset, SpatialAgent passed, List<SpatialAgent> run, double look)
        {
            nearby.Clear();
            scheduler.Spatial.Query(car.Pose.X, car.Pose.Z, look, (item, _) => item != car && item != passed && (run == null || !run.Contains(item)), nearby);
            double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw), carY = car.Pose.HasY ? car.Pose.Y : 0;
            double length = double.IsNaN(car.Length) ? TrafficModel.CarLength : car.Length;
            foreach (var other in nearby)
            {
                if (Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - carY) > 2.6) continue;
                double dx = other.Pose.X - car.Pose.X, dz = other.Pose.Z - car.Pose.Z;
                double front = dx * fx + dz * fz, left = -(dx * fz - dz * fx);
                if (front < -length || front > look) continue;
                if (Math.Abs(left - offset) < HalfWidth * 2 + SteerClear + 0.2) return false;
            }
            return true;
        }

        /// <summary>The ground gap between two boxes (m; negative: they overlap).</summary>
        private static double BoxGap(double ax, double az, double ayaw, double al, double aw, double bx, double bz, double byaw, double bl, double bw)
        {
            double worst = double.NegativeInfinity, dx = bx - ax, dz = bz - az;
            foreach (double axisYaw in new[] { ayaw, ayaw + Math.PI / 2, byaw, byaw + Math.PI / 2 })
            {
                double nx = Math.Sin(axisYaw), nz = Math.Cos(axisYaw);
                double ra = Math.Abs(Math.Sin(ayaw) * nx + Math.Cos(ayaw) * nz) * al / 2 + Math.Abs(Math.Cos(ayaw) * nx - Math.Sin(ayaw) * nz) * aw / 2;
                double rb = Math.Abs(Math.Sin(byaw) * nx + Math.Cos(byaw) * nz) * bl / 2 + Math.Abs(Math.Cos(byaw) * nx - Math.Sin(byaw) * nz) * bw / 2;
                worst = JsMath.Max(worst, Math.Abs(dx * nx + dz * nz) - ra - rb);
            }
            return worst;
        }

        /// <summary>Would the passing car at this pose come closer than <see cref="PassByClearance"/> to an obstacle it passes (and closer than it is now)?</summary>
        private static bool PassTouches(TrafficCar car, double x, double z, double yaw)
        {
            var pass = car.Pass;
            if (pass?.Obstacle == null) return false;
            if (Touches(car, pass.Obstacle, x, z, yaw)) return true;
            if (pass.Others != null) foreach (var o in pass.Others) if (Touches(car, o, x, z, yaw)) return true;
            return false;
        }

        private static bool Touches(TrafficCar car, SpatialAgent o, double x, double z, double yaw)
        {
            double length = double.IsNaN(car.Length) ? TrafficModel.CarLength : car.Length, olength = double.IsNaN(o.Length) ? TrafficModel.CarLength : o.Length;
            double owidth = double.IsNaN(o.Width) ? HalfWidth * 2 : o.Width;
            double next = BoxGap(x, z, yaw, length, HalfWidth * 2, o.Pose.X, o.Pose.Z, o.Pose.Yaw, olength, owidth);
            if (next >= PassByClearance) return false;
            return next < BoxGap(car.Pose.X, car.Pose.Z, car.Pose.Yaw, length, HalfWidth * 2, o.Pose.X, o.Pose.Z, o.Pose.Yaw, olength, owidth);
        }

        /// <summary>Drops the pass a car was on (it was given a steered goal or a physics body): it does not wait on to pass either.</summary>
        private static void DropPass(TrafficCar car)
        {
            car.Pass = null;
            car.PassWait = null;
        }

        /// <summary>
        /// Drive's step for a car passing: steered round the obstacle along its lane. False once it is by (or gave up): Drive puts it
        /// back on its lane and goes on as usual.
        /// </summary>
        private bool Passing(TrafficCar car, double dt)
        {
            var pass = car.Pass;
            var edge = Network.Edge(pass.Edge);
            bool done = edge == null || Network.IsClosed(pass.Edge);
            var on = done ? default : TrafficGraph.ProjectArc(edge, car.Pose.X, car.Pose.Z);
            // by, and back on its line (or well beyond)
            if (!done) done = on.S >= pass.End + PassRamp * 0.6 && on.Distance < 0.8 || on.S >= pass.End + PassRamp + 3;
            // turning back: done once on its line again (or, at the last, put back on it)
            if (!done && pass.Retreat) done = on.Distance < 0.6 || now > pass.Until + PassRetreatTime;
            if (!done && !pass.Retreat && pass.Back <= 0 && on.S < pass.Begin)
            {
                // not yet beside it: the lane it steps into stays clear for as far as traffic comes in the time the rest takes, or it turns back
                double sideNow = SignedLateral(edge, on.S, car.Pose.X, car.Pose.Z);
                double watch = PassLookFor(edge, null, pass.End + PassRamp - on.S) - PassLook + 20;
                if (now > pass.Until || !PassClear(car, pass.Side * SteerSidestep - sideNow, pass.Obstacle, pass.Others, watch)) Retreat(car, pass);
            }
            else if (!done && !pass.Retreat && now > pass.Until)
            {
                // by it already, or still backing up: given up where it is
                done = true;
                passesGivenUp++;
                car.PassAfter = now + PassRetry;
            }
            if (done) { car.Pass = null; return false; }
            if (pass.Back > 0)
            {
                // first back into the room it needs to turn out, as far as there is room behind
                nearby.Clear();
                scheduler.Spatial.Query(car.Pose.X, car.Pose.Z, 29, (item, _) => item != car, nearby);
                double back = JsMath.Min(JsMath.Min(PassBackSpeed * dt, pass.Back), JsMath.Min(car.S, RoomBehind(car)));
                if (back > 1e-4)
                {
                    car.S -= back;
                    pass.Back -= back;
                    car.Speed = 0; car.Accel = 0; car.Braking = false;
                    if (car.Body)
                    {
                        car.Pose.X -= Math.Sin(car.Pose.Yaw) * back;
                        car.Pose.Z -= Math.Cos(car.Pose.Yaw) * back;
                    }
                    else UpdatePose(car);
                    Index(car);
                    return true;
                }
                pass.Back = 0;
            }
            // a point a little ahead along the lane, moved over to the side it passes on: out before the obstacle, by it, back in after
            // (turning back: on its own line, short of the obstacle)
            double look = JsMath.Max(3, car.Speed * 0.6 + 2.5), s = JsMath.Min(edge.Length, on.S + look);
            double out_ = s < pass.Begin ? (s - (pass.Begin - PassRamp)) / PassRamp : s <= pass.End ? 1 : 1 - (s - pass.End) / PassRamp;
            double lateral = pass.Side * SteerSidestep * Clamp(out_, 0, 1);
            if (pass.Retreat) { s = JsMath.Max(on.S + 2.5, JsMath.Min(s, pass.Begin)); lateral = 0; }
            var p = TrafficGraph.SampleArc(edge, s);
            // + left of the lane's heading: (-cos, sin)
            Steered(car, new InterceptGoal { X = p.X - Math.Cos(p.Yaw) * lateral, Z = p.Z + Math.Sin(p.Yaw) * lateral, Speed = pass.Retreat ? PassSpeed * 0.5 : PassSpeed }, dt);
            return true;
        }

        /// <summary>How long a car turning back from a pass has to get back on its line before it is put there (s).</summary>
        public const double PassRetreatTime = 10;

        /// <summary>Given up before it is beside the obstacle: it turns back onto its own line (steered) and tries again later.</summary>
        private void Retreat(TrafficCar car, PassState pass)
        {
            pass.Retreat = true;
            pass.Until = now;
            passesGivenUp++;
            car.PassAfter = now + PassRetry;
            adapter.Emit("traffic:pass-given-up", car);
        }

        /// <summary>How far (m) a point lies to the left of <paramref name="edge"/>'s line at <paramref name="s"/> (negative: to the right).</summary>
        private static double SignedLateral(TrafficEdge edge, double s, double x, double z)
        {
            var p = TrafficGraph.SampleArc(edge, s);
            // + left of the lane's heading: (-cos, sin)
            return (x - p.X) * -Math.Cos(p.Yaw) + (z - p.Z) * Math.Sin(p.Yaw);
        }
    }
}
