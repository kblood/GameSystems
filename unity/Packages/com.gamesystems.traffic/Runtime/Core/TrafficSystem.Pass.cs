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
    /// Third review round: a car that times out (or loses what it passes) off its line is steered back to it, never put back on its
    /// lane where it stands (an oncoming car that had stopped for it drove through it), and cars brake for a steered car in their way
    /// (one facing them <see cref="PassYield"/> m further off, room to finish its pass); one left nose to tail that stands out into the
    /// way it steps out holds the pass back as before; and a lane beside running its way is watched behind for traffic coming up.
    /// 0.14.0: where the lane ends too soon to pass on it (an obstacle within about 13.5 m of its end) and the car's next movement is a
    /// straight connector whose exit lines up, it passes on through the junction (<see cref="ThroughPlan"/>): begun only when the junction
    /// lets it in, on a green that lasts (or a stop or yield junction with no one coming), with the box and exit clear and nothing coming
    /// into the lane beside; it holds the junction as a committed car, is moved onto the connector and the exit as it goes, and is back in
    /// traffic on the exit.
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
        /// where it could pass it, on a lane with room beyond and a lane beside: a car on a junction's connector stood back inside the
        /// junction, never passed, and was cleared away as gridlock. Worked out again when the blocker changes, or once a second.
        /// </summary>
        private bool StandsBack(TrafficCar car, TrafficEdge edge, SpatialAgent blocker)
        {
            if (!Passable(blocker) || !MayPass(car, edge) || blocker == car.PassFailed && now < car.PassFailedUntil) return false;
            if (car.StandFor == blocker && now - car.StandCheckedAt < 1) return car.StandOk;
            car.StandFor = blocker;
            car.StandCheckedAt = now;
            car.StandOk = (LaneBeside(car, edge, 1) != null || LaneBeside(car, edge, -1) != null || Squeeze(car, edge, blocker, out _) != 0) &&
                (!double.IsNaN(PassPlan(car, edge, blocker, null, out _)) || !double.IsNaN(ThroughPlan(car, edge, blocker, out _, out _, out _)));
            return car.StandOk;
        }

        // (PassClear's own query list: Drive's nearby is still read after PassCheck, by Alongside and Reverse)
        private readonly List<SpatialAgent> passRun = new List<SpatialAgent>(), passMembers = new List<SpatialAgent>(), passScratch = new List<SpatialAgent>(),
            passNearby = new List<SpatialAgent>();

        /// <summary>
        /// How far an obstacle reaches along <paramref name="edge"/> from its centre and across it (m), by its box turned as it stands (a
        /// wreck left at an angle reaches further across: 0.10.1 review, the turn-out clipped its corner).
        /// </summary>
        private static void Extent(TrafficEdge edge, SpatialAgent o, out double along, out double across)
        {
            double l = double.IsNaN(o.Length) ? TrafficModel.CarLength : o.Length, w = double.IsNaN(o.Width) ? HalfWidth * 2 : o.Width;
            var p = TrafficGraph.SampleArc(edge, TrafficGraph.ProjectArc(edge, o.Pose.X, o.Pose.Z).S);
            double d = o.Pose.Yaw - p.Yaw, c = Math.Abs(Math.Cos(d)), n = Math.Abs(Math.Sin(d));
            along = c * l / 2 + n * w / 2;
            across = n * l / 2 + c * w / 2;
        }
        /// <summary>The most standing obstacles nose to tail a car passes in one go.</summary>
        public const int PassRunMost = 32;

        /// <summary>
        /// Where along <paramref name="edge"/> a car is back on its line beyond <paramref name="blocker"/> and the standing obstacles nose to
        /// tail beyond it (too close to turn in between: collected in <paramref name="run"/> when given), and where the first one begins
        /// (<paramref name="begin"/>); NaN when the lane ends too soon for it, or the run is longer than <see cref="PassRunMost"/>.
        /// </summary>
        private double PassPlan(TrafficCar car, TrafficEdge edge, SpatialAgent blocker, List<SpatialAgent> run, out double begin, bool through = false)
        {
            double length = double.IsNaN(car.Length) ? TrafficModel.CarLength : car.Length;
            var at = TrafficGraph.ProjectArc(edge, blocker.Pose.X, blocker.Pose.Z);
            Extent(edge, blocker, out double half, out _);
            begin = at.S - half - length / 2 - 1.5;
            double end = at.S + half + length / 2 + 0.5;
            run?.Clear();
            passRun.Clear();
            passMembers.Clear();
            // the candidates round the first obstacle, and round each one taken into the run (a run may be longer than one query)
            void Collect(SpatialAgent round)
            {
                passScratch.Clear();
                scheduler.Spatial.Query(round.Pose.X, round.Pose.Z, 24, (item, _) => item != car && item != blocker && Passable(item), passScratch);
                foreach (var item in passScratch) if (!passRun.Contains(item)) passRun.Add(item);
            }
            Collect(blocker);
            for (bool grew = true; grew;)
            {
                grew = false;
                for (int i = 0; i < passRun.Count; i++)
                {
                    var other = passRun[i];
                    if (passMembers.Contains(other)) continue;
                    var o = TrafficGraph.ProjectArc(edge, other.Pose.X, other.Pose.Z);
                    Extent(edge, other, out double ohalf, out _);
                    if (o.Distance > 2.05 || o.S <= at.S || o.S - ohalf > end + PassRamp + length / 2 + 1) continue;
                    passMembers.Add(other);
                    if (passMembers.Count > PassRunMost) return double.NaN;
                    end = JsMath.Max(end, o.S + ohalf + length / 2 + 0.5);
                    Collect(other);
                    grew = true;
                }
            }
            run?.AddRange(passMembers);
            // (a through pass finishes beyond the lane's end: ThroughPlan checks that)
            return !through && end + PassRamp > edge.Length - 0.5 ? double.NaN : end;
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
            bool waiting = Passable(blocker) && MayPass(car, edge) && obstacle < PassNear + PassRoomFor(edge, blocker) - PassRoom && car.Speed < 0.5 && car.HaltUntil <= now && car.BackLeft <= 0 &&
                (blocker != car.PassFailed || now >= car.PassFailedUntil);
            if (!waiting) { car.PassWait = null; car.WantsRoom = false; return; }
            if (car.PassWait == null) car.PassWait = now;
            // 0.15.0: a wreck no one gets by is rolled aside
            if (now - car.PassWait.Value > AsideAfter && blocker is TrafficCar wreck) MoveAside(wreck);
            if (now - car.PassWait.Value < PassDelay || now < car.PassAfter) return;
            // where the obstacle (and any nose to tail beyond it) stands along the lane, and where the car is back on its line beyond it
            double end = PassPlan(car, edge, blocker, null, out double begin);
            // 0.14.0: no room to finish on its lane: on through the junction ahead, where it goes straight on
            TrafficEdge through = null, exit = null;
            if (double.IsNaN(end)) end = ThroughPlan(car, edge, blocker, out begin, out through, out exit);
            // (0.15.0: behind a wreck by the junction a car bound to turn goes straight on instead, where it can pass)
            if (double.IsNaN(end)) { StraightOn(car, edge, blocker); car.PassAfter = now + PassRecheck; return; }
            double wants = PassRoomFor(edge, blocker), back = JsMath.Max(0, wants - obstacle);
            // 0.10.1 review: it must be able to back into the room it turns out in (a car turned back close to the obstacle with one
            // queued behind it turned out anyway and stood against the obstacle's corner): it waits
            // queued behind it; the car behind backs off for it (WantsRoom: Standoff)
            // (0.10.1 fifth review: only for a car behind, not the start of the lane, which no one can clear; only where there is a lane
            // to turn out in; and for PassRoomWait s at most, then it turns out with the room there is)
            double room = RoomBehind(car);
            car.WantsRoom = back > 0.5 && room < JsMath.Min(car.S, back) - 0.5 && now - car.PassWait.Value < PassDelay + PassRoomWait &&
                (LaneBeside(car, edge, 1) != null || LaneBeside(car, edge, -1) != null);
            if (car.WantsRoom) { car.PassAfter = now + PassRecheck; return; }
            if (through != null && !ThroughOpen(car, edge, through, exit, end, blocker, passMembers, true, back)) { car.PassAfter = now + PassRecheck; return; }
            // the side away from the obstacle (left on a tie), where there is a lane and nothing in it ahead
            double first = SignedLateral(edge, car.S, blocker.Pose.X, blocker.Pose.Z) > 0.3 ? -1 : 1;
            double side = 0, behind = 0, offset = SteerSidestep;
            // 0.15.0: a wreck that leaves nearly room enough in the lane: over a little, no lane beside needed
            double squeeze = Squeeze(car, edge, blocker, out double little);
            if (squeeze != 0 && through == null && SqueezeClear(car, edge, squeeze * little, blocker, passMembers, begin, end)) { side = squeeze; offset = little; }
            for (int k = 0; k < 2 && side == 0; k++)
            {
                double s = k == 0 ? first : -first;
                var beside = LaneBeside(car, edge, s);
                if (beside == null) continue;
                double look = PassLookFor(edge, beside, end + PassRamp - car.S + back), from = SameWayBehind(car, edge, beside);
                if (through != null && !FeedersClear(through, beside, end + PassRamp - car.S + back)) continue;
                double out_ = PassOffset(edge, s, blocker, passMembers);
                if (PassClear(car, edge, car.S, s * out_, blocker, passMembers, look, from, end + PassRamp - car.S)) { side = s; behind = from; offset = out_; }
            }
            // (the long look runs a few times a second at most while the lane beside stays busy)
            if (side == 0) { car.PassAfter = now + PassRecheck; return; }
            car.Pass = new PassState
            {
                Edge = edge.Id, Obstacle = blocker, Others = new List<SpatialAgent>(passMembers), Begin = begin, End = end, Side = side,
                Until = now + PassTimeout, Back = back, Behind = behind, Through = through?.Id, Exit = exit?.Id, Offset = offset, Room = wants,
            };
            if (through != null) BeginThrough(car, edge, through);
            car.PassWait = null;
            // (WantsRoom stays raised while it backs into the room, so the car behind keeps standing off: WantsRoomNow)
            car.WantsRoom = back > 0.5;
            passes++;
            adapter.Emit("traffic:pass", car);
        }

        /// <summary>How often a waiting car looks again whether it can pass (s).</summary>
        public const double PassRecheck = 0.5;

        /// <summary>How long (s) a car waiting to pass waits, after <see cref="PassDelay"/>, for the car behind to back off and give it room.</summary>
        public const double PassRoomWait = 8;

        /// <summary>The least gap (m) to the obstacle a car turns out from; with less room behind it it does not pass but waits on its line.</summary>
        public const double PassTurnGap = 4.5;

        /// <summary>Does this car (ahead of another in its lane) want room behind it now: waiting to pass, or backing into the room as its pass begins?</summary>
        private static bool WantsRoomNow(TrafficCar car) => car.WantsRoom && (car.Pass == null || car.Pass.Back > 0 && !car.Pass.Retreat);

        /// <summary>A lane (any way) a sidestep to <paramref name="side"/> of the car's place on <paramref name="edge"/> (by the lane, not the body's heading), or null.</summary>
        private TrafficEdge LaneBeside(TrafficCar car, TrafficEdge edge, double side)
        {
            var p = TrafficGraph.SampleArc(edge, JsMath.Min(edge.Length, JsMath.Max(0, car.S)));
            // + left of the lane's heading: (-cos, sin)
            double x = p.X - Math.Cos(p.Yaw) * side * SteerSidestep * 1.2, z = p.Z + Math.Sin(p.Yaw) * side * SteerSidestep * 1.2;
            var lane = NearestLane(x, z, car.Pose.HasY ? car.Pose.Y : (double?)null);
            if (lane == null || lane.Id == edge.Id) return null;
            return TrafficGraph.ProjectArc(lane, x, z).Distance < 1.6 ? lane : null;
        }

        /// <summary>
        /// 0.10.1 review: how far back (m) a lane beside must be clear of traffic coming up: where it runs the car's way, as far as a car
        /// at the limit comes while the car turns out (and its length); 0 for an oncoming lane (what is behind there drives away).
        /// </summary>
        private double SameWayBehind(TrafficCar car, TrafficEdge edge, TrafficEdge beside)
        {
            var p = TrafficGraph.SampleArc(edge, JsMath.Min(edge.Length, JsMath.Max(0, car.S)));
            var o = TrafficGraph.ProjectArc(beside, p.X, p.Z);
            var q = TrafficGraph.SampleArc(beside, o.S);
            if (Math.Cos(q.Yaw - p.Yaw) <= 0) return 0;
            double limit = JsMath.Max(edge.SpeedLimit, beside.SpeedLimit);
            if (!(limit > 0)) limit = 13.4;
            return limit * (PassRamp / PassSpeed + 2);
        }

        /// <summary>How much further off (m) a car stops for a steered car facing it in its way (one passing: room to finish its pass).</summary>
        public const double PassYield = 6;

        /// <summary>
        /// Drive's and Scan's check for a car passing (steered, out of its lane's queue): when its body stands out into this car's lane
        /// ahead (by the lane, not the heading: 0.10.1 review, a steered police unit beside a bend or a junction held cars up), it is
        /// braked for as an obstacle; one facing this car is seen 28 m off and stopped for <see cref="PassYield"/> m further off (room
        /// to finish its pass), and Standoff backs off from it. True when <paramref name="other"/> is a car passing (handled here).
        /// </summary>
        private bool PassingInLane(TrafficCar car, TrafficEdge edge, SpatialAgent other, ref double obstacle, ref SpatialAgent blocker)
        {
            if (!(other is TrafficCar p) || p == car || p.Pass == null || !p.Steered) return false;
            if (edge == null || !edge.IsLane) return true;
            if (Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - (car.Pose.HasY ? car.Pose.Y : 0)) > 2.6) return true;
            var o = TrafficGraph.ProjectArc(edge, other.Pose.X, other.Pose.Z);
            double front = o.S - car.S;
            bool facing = Math.Cos(other.Pose.Yaw - car.Pose.Yaw) < 0;
            if (front < 0 || front >= (facing ? 28 : 19) || o.Distance > 2.05 || o.S >= edge.Length - 1e-6) return true;
            double g = JsMath.Max(0, front - Span(car, other));
            if (facing) g = JsMath.Max(0, g - PassYield);
            if (g < obstacle) { obstacle = g; blocker = other; }
            return true;
        }

        /// <summary>A point <paramref name="s"/> m along <paramref name="edge"/>, carried straight on past either end, and the heading there.</summary>
        private static (double X, double Z, double Yaw) LanePoint(TrafficEdge edge, double s)
        {
            double clamped = JsMath.Min(edge.Length, JsMath.Max(0, s)), over = s - clamped;
            var p = TrafficGraph.SampleArc(edge, clamped);
            return (p.X + Math.Sin(p.Yaw) * over, p.Z + Math.Cos(p.Yaw) * over, p.Yaw);
        }

        /// <summary>Where a point lies in <paramref name="edge"/>'s frame: m along it (carried straight on past either end) and m to the left of its line.</summary>
        private static void LaneFrame(TrafficEdge edge, double x, double z, out double along, out double left)
        {
            var o = TrafficGraph.ProjectArc(edge, x, z);
            double s = o.S;
            if (s >= edge.Length - 1e-6 || s <= 1e-6)
            {
                var p = TrafficGraph.SampleArc(edge, s);
                double ahead = (x - p.X) * Math.Sin(p.Yaw) + (z - p.Z) * Math.Cos(p.Yaw);
                if (s >= edge.Length - 1e-6 ? ahead > 0 : ahead < 0) s += ahead;
                left = (x - p.X) * -Math.Cos(p.Yaw) + (z - p.Z) * Math.Sin(p.Yaw);
                along = s;
                return;
            }
            along = s;
            left = SignedLateral(edge, s, x, z);
        }

        /// <summary>
        /// Nothing but the obstacles passed (a car, a walker, an obstacle, the player) in the corridor <paramref name="offset"/> m to the
        /// left of <paramref name="edge"/>'s line (a sidestep; negative: to the right) from the car's length behind <paramref name="from"/>
        /// to <paramref name="look"/> m ahead of it, measured along the lane (a heading turned out a little swung the far end of a straight
        /// corridor off the lane, 0.10.1 review). Small queries along the corridor, not one disc of its length. The obstacles passed
        /// hold it back only where their box reaches into the way it steps out (one left nose to tail and standing out into it, third
        /// review round); and in a lane running its way, traffic coming up from <paramref name="behind"/> m back.
        /// </summary>
        private bool PassClear(TrafficCar car, TrafficEdge edge, double from, double offset, SpatialAgent passed, List<SpatialAgent> run, double look, double behind = 0, double finish = double.PositiveInfinity)
        {
            // 0.15.0: a wreck in the lane beside, beyond where this pass is over, holds up what comes behind it: only one passing it comes on
            double shut = offset != 0 && finish < look ? WreckBeyond(car, edge, from, offset, finish, look) : double.PositiveInfinity;
            double carY = car.Pose.HasY ? car.Pose.Y : 0, length = double.IsNaN(car.Length) ? TrafficModel.CarLength : car.Length;
            double reach = HalfWidth * 2 + SteerClear + 0.2, back = length + JsMath.Max(0, behind);
            for (double a = -back; a <= look + 8; a += 16)
            {
                var p = LanePoint(edge, from + a);
                double qx = p.X - Math.Cos(p.Yaw) * offset, qz = p.Z + Math.Sin(p.Yaw) * offset;
                passNearby.Clear();
                scheduler.Spatial.Query(qx, qz, 12, (item, _) => item != car, passNearby);
                foreach (var other in passNearby)
                {
                    if (Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - carY) > 2.6) continue;
                    LaneFrame(edge, other.Pose.X, other.Pose.Z, out double along, out double left);
                    double ahead = along - from;
                    if (ahead < -back || ahead > look) continue;
                    if (ahead >= shut && !(other is TrafficCar coming && coming.Pass != null)) continue;
                    if (other == passed || run != null && run.Contains(other))
                    {
                        Extent(edge, other, out _, out double across);
                        // (and a little more: a box turned across the lane is passed with the car turned out too, its corners reach further)
                        if (Math.Abs(left - offset) < HalfWidth + across + PassByClearance + 0.25) return false;
                        continue;
                    }
                    // behind the car: only what comes up (one standing there stays behind); in a lane running its way, one ahead going
                    // its way faster than it passes drives away from it
                    if (ahead < -length && !(other.Speed > 0.5)) continue;
                    if (behind > 0 && ahead > length && other.Speed > PassSpeed + 1 && Math.Cos(other.Pose.Yaw - p.Yaw) > 0.5) continue;
                    if (Math.Abs(left - offset) < reach) return false;
                }
            }
            return true;
        }

        /// <summary>The ground gap between two boxes (m; negative: they overlap).</summary>
        private static double BoxGap(double ax, double az, double ayaw, double al, double aw, double bx, double bz, double byaw, double bl, double bw)
        {
            double worst = double.NegativeInfinity, dx = bx - ax, dz = bz - az;
            for (int axis = 0; axis < 4; axis++)
            {
                double axisYaw = (axis < 2 ? ayaw : byaw) + (axis % 2 == 0 ? 0 : Math.PI / 2);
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
            if (pass.Passes(pass.Obstacle) && Touches(car, pass.Obstacle, x, z, yaw)) return true;
            if (pass.Others != null) foreach (var o in pass.Others) if (pass.Passes(o) && Touches(car, o, x, z, yaw)) return true;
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
            // 0.14.0: a through pass is measured along its lane's line carried straight on, and moved onto the connector and the exit
            bool through = pass.Through != null;
            if (!done && through)
            {
                LaneFrame(edge, car.Pose.X, car.Pose.Z, out double along, out double left);
                on.S = along;
                on.Distance = Math.Abs(left);
                done = !ThroughStep(car, edge, pass, along);
            }
            // off its line (out in the lane beside): never put back on its lane where it stands, an oncoming car that stopped for it
            // drove through it (third review round); steered back to its line first
            bool offLine = !done && on.Distance >= 0.6;
            // by, and back on its line
            if (!done) done = on.S >= pass.End + PassRamp * 0.6 && on.Distance < 0.8 && (!through || car.Edge == pass.Exit);
            // what it passes went (drove off, or is not standing any more): back to its lane as usual, steered back to its line first
            if (!done && !pass.Passes(pass.Obstacle) && (pass.Others == null || !pass.Others.Exists(pass.Passes)))
            {
                if (!offLine) done = true;
                else if (!pass.Retreat) { pass.Retreat = true; pass.Until = now; pass.Begin = double.PositiveInfinity; }
            }
            // turning back: done once on its line again; at the last, cleared away where no one sees it, or it waits on, steered
            if (!done && pass.Retreat)
            {
                done = !offLine;
                if (!done && now > pass.Until + PassRetreatTime && Unstick(car, edge, pass)) return true;
            }
            // not yet near it (room left to turn back in short of it): the lane it steps into stays clear for as far as traffic comes in
            // the time the rest takes, or it turns back; past that point it is committed
            if (!done && !pass.Retreat && pass.Back <= 0 && on.S < pass.Begin - PassRamp * 0.5)
            {
                double watch = PassLookFor(edge, null, pass.End + PassRamp - on.S) - PassLook + 20;
                if (now > pass.Until || !PassClear(car, edge, on.S, pass.Side * pass.Offset, pass.Obstacle, pass.Others, watch, pass.Behind, pass.End + PassRamp - on.S) ||
                    through && !ThroughStillOpen(car, edge, pass, on.S)) Retreat(car, pass);
            }
            else if (!done && !pass.Retreat && now > pass.Until)
            {
                // by it already, or still backing up: given up where it is (on its line), or it carries on round, steered, until it is
                // back on its line; at the last cleared away where no one sees it
                if (!pass.GivenUp)
                {
                    pass.GivenUp = true;
                    passesGivenUp++;
                    car.PassAfter = now + PassRetry;
                }
                if (!offLine) done = true;
                else if (now > pass.Until + PassRetreatTime && Unstick(car, edge, pass)) return true;
            }
            if (done)
            {
                car.Pass = null;
                // out of its lane into the junction or beyond: back in traffic where it is (Drive's Reseat would pick by distance)
                if (through && edge != null && car.Edge != edge.Id) ThroughReseat(car);
                // (review: over on its own lane, what it passed gone or given up: it no longer holds the junction it was let into)
                else if (through) { car.Committed = null; car.Granted = null; }
                return false;
            }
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
                car.WantsRoom = false;
                // 0.10.1 fifth review: too little room behind it to turn out without standing against the obstacle's corner, out in
                // the lane beside (a queue nose to tail behind it): it does not turn out but waits on its line, and tries again later
                if (pass.Room - pass.Back < PassTurnGap)
                {
                    car.PassFailed = pass.Obstacle;
                    car.PassFailedUntil = now + PassFailedWait;
                    car.Pass = null;
                    car.PassWait = null;
                    car.PassAfter = now + PassRetry;
                    passesGivenUp++;
                    adapter.Emit("traffic:pass-short", car);
                    return false;
                }
                pass.Back = 0;
            }
            // a point a little ahead along the lane, moved over to the side it passes on: out before the obstacle, by it, back in after
            // (turning back: on its own line, short of the obstacle)
            // (a through pass aims past the lane's end, along its line carried straight on)
            double look = JsMath.Max(3, car.Speed * 0.6 + 2.5), s = through ? on.S + look : JsMath.Min(edge.Length, on.S + look);
            // (0.15.0: further out needs a little more road to get there)
            double ramp = pass.Offset > SteerSidestep ? PassRamp * pass.Offset / SteerSidestep : PassRamp;
            double out_ = s < pass.Begin ? (s - (pass.Begin - ramp)) / ramp : s <= pass.End ? 1 : 1 - (s - pass.End) / PassRamp;
            double lateral = pass.Side * pass.Offset * Clamp(out_, 0, 1);
            // (back to its line ahead, when what it passed went)
            if (pass.Retreat) { s = JsMath.Max(on.S + 2.5, JsMath.Min(s, pass.Begin - 1)); lateral = 0; }
            var p = LanePoint(edge, s);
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
            // (a through pass no longer holds the junction)
            if (pass.Through != null) { car.Committed = null; car.Granted = null; }
            passesGivenUp++;
            car.PassAfter = now + PassRetry;
            adapter.Emit("traffic:pass-given-up", car);
        }

        /// <summary>How much longer (s) a car seen stuck off its line waits before it is put back on its lane (where that is clear), and how long it then leaves that obstacle be (s).</summary>
        public const double PassStuckSeen = 20, PassFailedWait = 45;

        /// <summary>
        /// A car that could not get back on its line in time: cleared away (as gridlock) where no one sees it. Where it is seen it waits
        /// on, steered and braked for, <see cref="PassStuckSeen"/> s more (something may still give way), and is then put back on its lane
        /// short of what it passed, where its box stands clear of everything (at the last, cleared away even so): a face-off with cars
        /// that cannot back, or a frozen turn-out, never holds both lanes for good. True when it was moved or cleared.
        /// </summary>
        private bool Unstick(TrafficCar car, TrafficEdge edge, PassState pass)
        {
            if (adapter.Visible(car.Pose) != true || now > pass.Until + PassRetreatTime + PassStuckSeen && !PutBack(car, edge, pass))
            {
                recoveries++;
                RemoveCar(car, "gridlock");
                return true;
            }
            return car.Pass == null;
        }

        /// <summary>Puts a stuck passing car back on its lane, short of what it passed (or else beyond it), where its box is clear.</summary>
        private bool PutBack(TrafficCar car, TrafficEdge edge, PassState pass)
        {
            double length = double.IsNaN(car.Length) ? TrafficModel.CarLength : car.Length;
            double on = TrafficGraph.ProjectArc(edge, car.Pose.X, car.Pose.Z).S;
            double start = JsMath.Min(on, double.IsInfinity(pass.Begin) ? on : pass.Begin + 1);
            for (double s = start; s >= JsMath.Max(length / 2, start - 30); s -= 0.5) if (Place(car, edge, s, length)) return true;
            for (double s = JsMath.Max(on, pass.End + length / 2); s <= JsMath.Min(edge.Length - length / 2, pass.End + 20); s += 0.5) if (Place(car, edge, s, length)) return true;
            return false;
        }

        private bool Place(TrafficCar car, TrafficEdge edge, double s, double length)
        {
            var p = TrafficGraph.SampleArc(edge, s);
            passNearby.Clear();
            scheduler.Spatial.Query(p.X, p.Z, 9, (item, _) => item != car, passNearby);
            foreach (var other in passNearby)
            {
                if (!other.Obstacle && other.Kind != "pedestrian" && !(other is TrafficCar) && !PlayerVehicle(other.Kind) && other.Kind != "player") continue;
                if (Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - (p.HasY ? p.Y : 0)) > 2.6) continue;
                double ol = double.IsNaN(other.Length) ? (other.Kind == "pedestrian" || other.Kind == "player" ? 0.8 : TrafficModel.CarLength) : other.Length;
                double ow = double.IsNaN(other.Width) ? (other.Kind == "pedestrian" || other.Kind == "player" ? 0.8 : HalfWidth * 2) : other.Width;
                if (BoxGap(p.X, p.Z, p.Yaw, length, HalfWidth * 2, other.Pose.X, other.Pose.Z, other.Pose.Yaw, ol, ow) < 0.3) return false;
            }
            car.PassFailed = car.Pass?.Obstacle;
            car.PassFailedUntil = now + PassFailedWait;
            car.Pass = null;
            car.PassWait = null;
            car.PassAfter = now + PassRetry;
            car.Pose = p;
            car.S = s;
            car.Speed = 0; car.Accel = 0; car.Steer = 0; car.Curvature = 0;
            Reseat(car);
            car.Edge = edge.Id;
            car.S = s;
            car.Route = new List<string> { edge.Id };
            scheduler.Paths.Cancel(car.Id);
            RequestRoute(car, car.Goal != edge.Id ? car.Goal : null);
            Index(car);
            adapter.Emit("traffic:pass-put-back", car);
            return true;
        }

        /// <summary>
        /// 0.14.0: how far (m) a straight connector and its exit lane may lie off the lane's line carried straight on, and turn from its
        /// heading (rad), for a through pass; how far into the exit that is checked (m); and the time (s) to spare, beyond reaching the
        /// line at <see cref="PassSpeed"/>, that a green must surely last for one to begin.
        /// </summary>
        public const double ThroughAlign = 0.5, ThroughYaw = 0.1, ThroughExitLook = 20, ThroughGreenMargin = 2;

        /// <summary>
        /// 0.14.0: where a car is back on its line beyond <paramref name="blocker"/> (along its lane's line carried straight on) when the
        /// lane ends too soon to pass it there (a car left at the stop line, a wreck by the junction): on through the junction, where its
        /// next movement is a straight connector (<paramref name="next"/>) whose exit lane (<paramref name="exit"/>) carries the line on
        /// with room to turn back in. NaN otherwise. Fills passMembers as <see cref="PassPlan"/> does.
        /// </summary>
        private double ThroughPlan(TrafficCar car, TrafficEdge edge, SpatialAgent blocker, out double begin, out TrafficEdge next, out TrafficEdge exit)
        {
            begin = double.NaN;
            if (!ThroughShape(car, edge, out next, out exit)) return double.NaN;
            double end = PassPlan(car, edge, blocker, null, out begin, true);
            if (double.IsNaN(end) || end + PassRamp + 2 > edge.Length + next.Length + exit.Length) return double.NaN;
            return end;
        }

        /// <summary>Is the car's next movement a straight connector that, with its exit lane, lies on its lane's line carried straight on?</summary>
        private bool ThroughShape(TrafficCar car, TrafficEdge edge, out TrafficEdge next, out TrafficEdge exit)
        {
            next = NextEdge(car);
            exit = null;
            if (next == null || !next.IsConnector || next.Turn != "straight") return false;
            exit = Network.Edge(next.Outgoing);
            if (exit == null || !exit.IsLane || Network.IsClosed(exit.Id)) return false;
            double yaw = TrafficGraph.SampleArc(edge, edge.Length).Yaw;
            bool OnLine(TrafficEdge e, double s)
            {
                var p = TrafficGraph.SampleArc(e, s);
                LaneFrame(edge, p.X, p.Z, out _, out double left);
                return Math.Abs(left) <= ThroughAlign && Math.Cos(p.Yaw - yaw) >= Math.Cos(ThroughYaw);
            }
            return OnLine(next, 0) && OnLine(next, next.Length / 2) && OnLine(next, next.Length) && OnLine(exit, 0) &&
                OnLine(exit, JsMath.Min(exit.Length, ThroughExitLook));
        }

        /// <summary>
        /// May a through pass begin (<paramref name="begin"/>), or go on before it is beside what it passes: the junction lets it in
        /// (RoadAhead, on beginning), nothing in the box across its way and no walker on its crossing; at a signal a green for its movement
        /// that lasts to the line (an actuated one: or no other stage called), at a stop or yield junction no one coming or waiting on
        /// another approach; and its own line clear through the box and the exit to where it is back on it. <paramref name="backing"/>:
        /// the metres it backs first, before it drives to the line.
        /// </summary>
        private bool ThroughOpen(TrafficCar car, TrafficEdge edge, TrafficEdge next, TrafficEdge exit, double end, SpatialAgent blocker, List<SpatialAgent> run, bool begin, double backing = 0)
        {
            var junction = Network.Intersections.Get(next.Intersection);
            if (junction == null || Network.IsClosed(next.Id) || Network.IsClosed(exit.Id)) return false;
            if (begin)
            {
                // review: at a stop junction it has stood PassDelay s behind what it passes, a full stop: counted as one at its line
                // (Drive counts only a stop at the line, so a through pass there never got the junction's turn)
                double? stopped = car.StoppedAt;
                if (junction.Mode == "stop" && stopped == null && car.Speed < 0.48 && car.PassWait != null) car.StoppedAt = car.PassWait;
                bool lets = RoadAhead(car, edge, next);
                car.StoppedAt = stopped;
                if (!lets) return false;
            }
            if (JunctionBusy(junction, car, next) || adapter.Crossing(junction.Id, next)) return false;
            if (junction.Mode == "signal")
            {
                var phase = SignalNow(junction);
                if (phase.Green != next.Group) return false;
                // (review: and the time it backs first, and the metres backed)
                double need = (JsMath.Max(0, edge.Length - car.S) + backing) / PassSpeed + backing / PassBackSpeed + ThroughGreenMargin;
                if (begin && !(phase.Remaining >= need) && (actuated == null || actuated.ControllerOf(junction).Contested)) return false;
            }
            else if (!ApproachesQuiet(car, junction, edge, end + PassRamp - car.S)) return false;
            // (out to where it is back on its line, and at least a car's length onto the exit with a car's length to spare)
            double length = double.IsNaN(car.Length) ? TrafficModel.CarLength : car.Length;
            double to = JsMath.Max(end + PassRamp, edge.Length + next.Length + length) + length + 2;
            return ThroughExitClear(car, edge, end - length, to, blocker, run);
        }

        /// <summary>A through pass under way, before it is beside what it passes: still open (the light still green, the box and exit clear, no one coming into the lane it is out in).</summary>
        private bool ThroughStillOpen(TrafficCar car, TrafficEdge edge, PassState pass, double s)
        {
            var next = Network.Edge(pass.Through);
            var exit = Network.Edge(pass.Exit);
            if (next == null || exit == null || !ThroughOpen(car, edge, next, exit, pass.End, pass.Obstacle, pass.Others, false)) return false;
            var beside = LaneBeside(car, edge, pass.Side);
            return beside == null || FeedersClear(next, beside, pass.End + PassRamp - s);
        }

        /// <summary>
        /// Out in a lane beside that begins at the junction (the oncoming one): no car on a connector into it, nor one on an approach within
        /// reach (the limit at pursuit pace for the time the pass takes) bound for such a connector that goes now (its movement green, or
        /// too close to stop; any at a stop or yield junction).
        /// </summary>
        private bool FeedersClear(TrafficEdge next, TrafficEdge beside, double metres)
        {
            var junction = Network.Intersections.Get(next.Intersection);
            if (junction == null) return false;
            string green = junction.Mode == "signal" ? SignalNow(junction).Green : null;
            foreach (string id in junction.Incoming)
            {
                var lane = Network.Edge(id);
                if (lane == null || id == next.Incoming) continue;
                foreach (string key in lane.Next)
                {
                    var feeder = Network.Edge(key);
                    if (feeder == null || feeder.Outgoing != beside.Id) continue;
                    if (laneCars.TryGetValue(feeder.Id, out var inside) && inside.Count > 0) return false;
                    if (!laneCars.TryGetValue(lane.Id, out var queue)) continue;
                    double limit = lane.SpeedLimit > 0 ? lane.SpeedLimit : 13.4, reach = limit * 1.35 * (JsMath.Max(0, metres) / PassSpeed + 2) + 10;
                    foreach (var other in queue)
                    {
                        double toEnd = lane.Length - other.S;
                        if (other.Stationary || toEnd > reach || toEnd < -1) continue;
                        if (other.Route.Count > 1 && other.Route[1] != feeder.Id) continue;
                        if (junction.Mode == "signal")
                        {
                            bool runs = other.Speed > 1 && other.Speed * other.Speed / (2 * MaxBrake) > toEnd - StopMargin(other);
                            if (feeder.Group != green && !runs) continue;
                        }
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// A stop or yield junction: no car (not left standing) on another approach coming within reach or waiting at its line; when the car
        /// holds the junction's turn (granted, or first waiting: the others wait for it), only one granted or too close to stop at its line.
        /// </summary>
        private bool ApproachesQuiet(TrafficCar car, TrafficIntersection junction, TrafficEdge edge, double metres)
        {
            bool holds = car.Granted == junction.Id || waits.TryGetValue(junction.Id, out TrafficCar first) && first == car;
            foreach (string id in junction.Incoming)
            {
                if (id == edge.Id || !laneCars.TryGetValue(id, out var queue)) continue;
                var lane = Network.Edge(id);
                double limit = lane.SpeedLimit > 0 ? lane.SpeedLimit : 13.4, reach = limit * 1.35 * (JsMath.Max(0, metres) / PassSpeed + 2) + 10;
                foreach (var other in queue)
                {
                    double toEnd = lane.Length - other.S;
                    if (other.Stationary || toEnd > reach || toEnd < -1) continue;
                    if (other.Granted == junction.Id) return false;
                    bool coming = other.Speed > 0.5;
                    if (holds ? coming && other.Speed * other.Speed / (2 * MaxBrake) > toEnd - StopMargin(other) : coming || toEnd < 14) return false;
                }
            }
            return true;
        }

        /// <summary>Nothing (a car, a walker, an obstacle, the player) but what it passes on the lane's line carried straight on from <paramref name="from"/> to <paramref name="to"/> (m along it).</summary>
        private bool ThroughExitClear(TrafficCar car, TrafficEdge edge, double from, double to, SpatialAgent passed, List<SpatialAgent> run)
        {
            double carY = car.Pose.HasY ? car.Pose.Y : 0, reach = HalfWidth * 2 + SteerClear;
            for (double a = from; a <= to + 8; a += 16)
            {
                var p = LanePoint(edge, a);
                passNearby.Clear();
                scheduler.Spatial.Query(p.X, p.Z, 12, (item, _) => item != car && item != passed && (run == null || !run.Contains(item)), passNearby);
                foreach (var other in passNearby)
                {
                    if (!other.Obstacle && other.Kind != "pedestrian" && !(other is TrafficCar) && !PlayerVehicle(other.Kind) && other.Kind != "player") continue;
                    if (Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - carY) > 2.6) continue;
                    LaneFrame(edge, other.Pose.X, other.Pose.Z, out double along, out double left);
                    if (along >= from && along <= to && Math.Abs(left) < reach) return false;
                }
            }
            return true;
        }

        /// <summary>A through pass begins: the car holds its movement as one committed on its green does (others' runner checks see it), or its granted turn at a stop or yield junction.</summary>
        private void BeginThrough(TrafficCar car, TrafficEdge edge, TrafficEdge next)
        {
            car.Committed = next.Id;
            car.GreenAt = now;
            var junction = Network.Intersections.Get(next.Intersection);
            if (junction != null && junction.Mode != "signal") { car.Granted = junction.Id; car.Gate = junction.Id; }
        }

        /// <summary>A through pass moves on: onto its connector past the lane's end and onto the exit past the connector's (the junction's crossing books as for any car). False once either is gone or closed.</summary>
        private bool ThroughStep(TrafficCar car, TrafficEdge edge, PassState pass, double along)
        {
            var next = Network.Edge(pass.Through);
            var exit = Network.Edge(pass.Exit);
            if (next == null || exit == null || Network.IsClosed(next.Id) || Network.IsClosed(exit.Id)) return false;
            if (car.Edge == edge.Id && along >= edge.Length) ThroughEnter(car, edge, next);
            if (car.Edge == next.Id && along >= edge.Length + next.Length) ThroughEnter(car, next, exit);
            return true;
        }

        private void ThroughEnter(TrafficCar car, TrafficEdge from, TrafficEdge to)
        {
            if (car.Route.Count < 2 || car.Route[0] != from.Id || car.Route[1] != to.Id) car.Route = new List<string> { from.Id, to.Id };
            Advance(car, from, to);
            car.S = TrafficGraph.ProjectArc(to, car.Pose.X, car.Pose.Z).S;
            Index(car);
        }

        /// <summary>A through pass over in the junction or on its exit: back in traffic on the edge it is on now, its route begun again from there.</summary>
        private void ThroughReseat(TrafficCar car)
        {
            var at = Network.Edge(car.Edge);
            car.Steered = false;
            car.Blocked = false;
            car.Avoid = 0;
            car.Waited = null; car.Granted = null; car.Committed = null; car.Gate = null; car.StoppedAt = null;
            if (at == null) return;
            car.S = TrafficGraph.ProjectArc(at, car.Pose.X, car.Pose.Z).S;
            car.Route = at.IsConnector ? new List<string> { at.Id, at.Outgoing } : new List<string> { at.Id };
            scheduler.Paths.Cancel(car.Id);
            if (at.IsLane) RequestRoute(car, car.Goal != at.Id ? car.Goal : null);
            Index(car);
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
