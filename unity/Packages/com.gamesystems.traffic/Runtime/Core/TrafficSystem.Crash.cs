using System;
using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>
    /// 0.15.0: where a car hit hard stands between the lane simulation and the host's physics. None: ordinary traffic. Loose: the host's
    /// physics moves its body (<see cref="TrafficSystem.MoveBody"/>). Returning: it drives itself back onto a lane, forwards and in
    /// reverse. Wreck: it stays where it came to rest, and the traffic goes round it.
    /// </summary>
    public enum CrashState { None, Loose, Returning, Wreck }

    /// <summary>
    /// 0.15.0: cars knocked out of their lane. The host decides when a car is hit and moves its body meanwhile; the car stays the same
    /// car of the traffic (id, driver, route goal, police unit) throughout:
    /// <list type="bullet">
    /// <item><see cref="Loosen"/>: the lane simulation lets go of it. Others brake for its box where that reaches into their lane.</item>
    /// <item><see cref="Rejoin"/>: it has come to rest and can drive: it turns round where it must (a few short arcs forwards and
    /// backwards, chosen a few times a second), keeps off everything in its way, lets moving traffic by, and is an ordinary car again on
    /// its lane, without being put anywhere.</item>
    /// <item><see cref="Wreck"/>: it stays. Cars pass it (<see cref="TrafficCar.Pass"/>), further out where it lies across the lane; a
    /// junction movement it blocks is closed while it lies there, so the others take another way. It is cleared away once no one has
    /// seen it for a while (<see cref="TowUnseen"/>).</item>
    /// </list>
    /// </summary>
    public sealed partial class TrafficSystem
    {
        /// <summary>A wreck is cleared away after this long out of sight (s), this far from the observer (m); one that blocks a junction sooner.</summary>
        public const double TowUnseen = 20, TowDistance = 40, TowUnseenJunction = 6, TowDistanceJunction = 25;
        /// <summary>How fast a returning car drives (m/s, forwards; three fifths of it in reverse), and the room it keeps from everything (m).</summary>
        public const double RejoinSpeed = 3, RejoinClear = 0.35;
        /// <summary>A returning car is back in its lane within this of its line (m) and this of its heading (cosine).</summary>
        public const double RejoinOffset = 1.2, RejoinHeading = 0.85;
        /// <summary>A returning car that cannot move for this long (s) counts as standing: the others pass it, until it finds a way.</summary>
        public const double RejoinStands = 4;
        /// <summary>The furthest out (m) a car passes a wreck that lies across its lane (<see cref="SteerSidestep"/> for anything else).</summary>
        public const double WreckSidestep = 4;

        private readonly Dictionary<string, List<string>> wreckClosed = new Dictionary<string, List<string>>();
        private readonly List<SpatialAgent> rejoinNear = new List<SpatialAgent>();
        private int loosened, rejoined, wrecked, towed, detours, asides;

        /// <summary>Cars let go to the host's physics, back in their lane, left as wrecks, wrecks cleared away, and cars that drove round a wreck out of a junction (this session).</summary>
        public int Loosened => loosened;
        public int Rejoined => rejoined;
        public int Wrecked => wrecked;
        public int Towed => towed;
        public int Detours => detours;
        /// <summary>Wrecks rolled to the kerb because others could not get by.</summary>
        public int Asides => asides;

        /// <summary>The most wrecks that lie about at once on a quality tier; beyond it the oldest no one sees is cleared away at once.</summary>
        public static int MaxWrecks(Quality quality) => quality == Quality.High ? 6 : quality == Quality.Medium ? 4 : quality == Quality.Low ? 3 : 2;

        /// <summary>
        /// The host's physics takes this car's body: the lane simulation stops driving it until <see cref="Rejoin"/> or <see cref="Wreck"/>.
        /// <paramref name="width"/>: its body's width (m), for those who pass it. False when there is no such car.
        /// </summary>
        public bool Loosen(string id, double width = double.NaN)
        {
            var car = cars.Get(id);
            if (car == null) return false;
            if (car.Crash == CrashState.Loose) return true;
            if (car.Crash == CrashState.None)
            {
                car.StoodBefore = car.Stationary;
                loosened++;
            }
            OpenWays(car);
            DropPass(car);
            car.Crash = CrashState.Loose;
            car.ToKerb = false; car.AtKerb = false;
            car.CrashAt = now;
            car.UnseenSince = null;
            car.Stationary = false;
            car.Obstacle = true;
            car.Width = width;
            car.Steered = false; car.Blocked = false; car.WantsRoom = false; car.HoldOffset = false;
            car.Avoid = 0; car.Lateral = 0; car.YawOffset = 0; car.LaybyNow = 0; car.Layby = null;
            car.StandoffSince = null; car.BackedOff = false; car.BackLeft = 0;
            car.Body = true; car.Steer = 0; car.Curvature = 0; car.Accel = 0; car.Braking = false;
            FreeJunction(car);
            scheduler.Paths.Cancel(id);
            Locate(car, true);
            Index(car);
            adapter.Emit("traffic:loose", car);
            return true;
        }

        /// <summary>Where the host's physics has a loose car now, and its velocity over the ground (m/s).</summary>
        public void MoveBody(string id, TrafficPose pose, double vx, double vz)
        {
            var car = cars.Get(id);
            if (car == null || car.Crash != CrashState.Loose) return;
            car.Pose = pose;
            Locate(car, false);
            // to those behind it on its lane it is as fast as it goes their way
            double yaw = TrafficGraph.SampleArc(Network.Edge(car.Edge), car.S).Yaw;
            car.Speed = JsMath.Max(0, vx * Math.Sin(yaw) + vz * Math.Cos(yaw));
            Index(car);
        }

        /// <summary>
        /// A loose car (or a wreck) that has come to rest drives on: back onto a lane by itself. One that stood for good before it was hit
        /// (a roadblock, an emptied police car) stands where it is now. False when it is not a crashed car.
        /// </summary>
        public bool Rejoin(string id)
        {
            var car = cars.Get(id);
            if (car == null || car.Crash == CrashState.None) return false;
            if (car.StoodBefore) return Wreck(id);
            if (car.Crash == CrashState.Returning) return true;
            OpenWays(car);
            BeginReturn(car, null);
            return true;
        }

        /// <summary>A loose or returning car stays where it is for good, as a wreck. False when it is not a crashed car.</summary>
        public bool Wreck(string id)
        {
            var car = cars.Get(id);
            if (car == null || car.Crash == CrashState.None) return false;
            if (car.Crash == CrashState.Wreck) return true;
            car.Crash = CrashState.Wreck;
            car.CrashAt = now;
            car.UnseenSince = null;
            car.Stationary = true; car.Obstacle = true;
            car.Speed = 0; car.Accel = 0; car.Steer = 0; car.Curvature = 0; car.Braking = false;
            Locate(car, true);
            CloseWays(car);
            Index(car);
            if (car.AsideAt > 0) return true; // (it was one before it was rolled aside)
            car.AsideAt = double.Epsilon;
            wrecked++;
            adapter.Emit("traffic:wreck", car);
            ThinWrecks(car);
            return true;
        }

        private void BeginReturn(TrafficCar car, TrafficEdge lane)
        {
            car.Crash = CrashState.Returning;
            car.CrashAt = now;
            car.UnseenSince = null;
            car.Stationary = false; car.Obstacle = true;
            car.Speed = 0; car.Accel = 0; car.Steer = 0; car.Curvature = 0; car.ReturnSpeed = 0;
            car.Body = true;
            car.ReturnTo = lane?.Id ?? ReturnLane(car)?.Id;
            car.ReturnArc = 0;
            car.ReturnGear = 0;
            car.ReturnStood = null;
            car.ReturnWay.Clear();
            car.ReturnPlans = 0;
            car.ReturnPlanAt = double.NegativeInfinity;
        }

        /// <summary>Where a wreck rolled aside stands: this far (m) off the outermost lane's line, on the side no lane runs beyond. A car waits this long (s) behind one before it goes there.</summary>
        public const double KerbOffset = 2.4, AsideAfter = 14;

        /// <summary>
        /// A wreck that has held others up for <see cref="AsideAfter"/> s (none could pass it), or lies in a junction that long, is rolled to
        /// the kerb at a walking pace, if the host lets it (<see cref="TrafficAdapter.Rolls"/>: not one on its roof), and stands there.
        /// </summary>
        private void MoveAside(TrafficCar car)
        {
            if (car.Crash != CrashState.Wreck || car.AtKerb || car.StoodBefore || now < car.AsideAt || !adapter.Rolls(car)) return;
            car.AsideAt = now + 30;
            var lane = ReturnLane(car);
            if (lane == null) return;
            lane = Outermost(lane, car.Pose, 1, out bool kerb);
            car.KerbSide = 1;
            if (!kerb)
            {
                var other = Outermost(lane, car.Pose, -1, out kerb);
                if (kerb) { lane = other; car.KerbSide = -1; }
            }
            OpenWays(car);
            car.ToKerb = true;
            BeginReturn(car, lane);
        }

        /// <summary>The last lane running <paramref name="lane"/>'s way on one side of it (1, -1), and whether there is no lane at all beyond it (<paramref name="kerb"/>).</summary>
        private TrafficEdge Outermost(TrafficEdge lane, TrafficPose at, int side, out bool kerb)
        {
            kerb = false;
            for (int i = 0; i < 6; i++)
            {
                var p = TrafficGraph.SampleArc(lane, TrafficGraph.ProjectArc(lane, at.X, at.Z).S);
                double x = p.X - Math.Cos(p.Yaw) * side * 3.6, z = p.Z + Math.Sin(p.Yaw) * side * 3.6;
                TrafficEdge beside = null;
                double near = 1.6;
                foreach (var other in Network.Lanes)
                {
                    if (other == lane) continue;
                    double d = TrafficGraph.ProjectArc(other, x, z).Distance;
                    if (d < near) { near = d; beside = other; }
                }
                if (beside == null) { kerb = true; return lane; }
                var q = TrafficGraph.ProjectArc(beside, x, z);
                if (Math.Cos(q.Yaw - p.Yaw) < 0) return lane;
                lane = beside;
            }
            return lane;
        }

        /// <summary>An ordinary car of the traffic again, driving on from where it stands.</summary>
        private void EndCrash(TrafficCar car)
        {
            car.Crash = CrashState.None;
            car.Stationary = false; car.Obstacle = false;
            car.Width = double.NaN;
            car.AsideAt = 0;
            car.Curvature = 0; car.Steer = 0;
            car.Stuck = null;
            // (Drive puts a steered car back on the nearest lane running its way: Reseat)
            car.Steered = true;
        }

        private void FreeJunction(TrafficCar car)
        {
            car.Waited = null; car.Granted = null; car.Committed = null; car.Gate = null; car.StoppedAt = null; car.QueuedSince = null; car.Stuck = null;
        }

        /// <summary>The lane a crashed car counts on: the nearest (looked for again a few times a second at most while it moves).</summary>
        private void Locate(TrafficCar car, bool fresh)
        {
            var edge = Network.Edge(car.Edge);
            var on = edge != null ? TrafficGraph.ProjectArc(edge, car.Pose.X, car.Pose.Z) : default;
            if (fresh || edge == null || !edge.IsLane || on.Distance > 2.5 && now >= car.LocateAt)
            {
                car.LocateAt = now + 0.25;
                var lane = NearestLane(car.Pose.X, car.Pose.Z, car.Pose.HasY ? car.Pose.Y : (double?)null);
                if (lane != null && lane != edge)
                {
                    edge = lane;
                    car.Edge = lane.Id;
                    car.Route = new List<string> { lane.Id };
                    on = TrafficGraph.ProjectArc(lane, car.Pose.X, car.Pose.Z);
                }
            }
            if (edge != null) car.S = on.S;
        }

        /// <summary>Drive's step for a crashed car.</summary>
        private void DriveCrashed(TrafficCar car, double dt)
        {
            if (car.Crash == CrashState.Loose) return;
            if (Tow(car)) return;
            if (car.Crash == CrashState.Wreck && now - car.CrashAt > AsideAfter && wreckClosed.ContainsKey(car.Id)) MoveAside(car);
            if (car.Crash == CrashState.Returning) Return(car, dt);
        }

        // ---- clearing away -----------------------------------------------------------------------------------------------------------

        /// <summary>A wreck (or a returning car that stands) no one has seen for a while is cleared away. A police car whose crew is out is left alone.</summary>
        private bool Tow(TrafficCar car)
        {
            bool blocks = wreckClosed.ContainsKey(car.Id);
            if (!car.Stationary || car.StoodBefore || car.Role != "civilian" && car.Crash != CrashState.Wreck || car.HaltUntil > now && car.Role != "civilian" || adapter.Visible(car.Pose) == true ||
                FromObserver(car.Pose) < (blocks ? TowDistanceJunction : TowDistance)) { car.UnseenSince = null; return false; }
            if (car.UnseenSince == null) car.UnseenSince = now;
            // (more of them than the tier holds, all in view when the last came: the first one out of sight goes)
            if (now - car.UnseenSince.Value < (blocks || Standing() > MaxWrecks(quality) ? TowUnseenJunction : TowUnseen)) return false;
            towed++;
            RemoveCar(car, "towed");
            return true;
        }

        private int Standing()
        {
            int count = 0;
            foreach (var car in cars.Values) if (car.Crash == CrashState.Wreck && !car.StoodBefore && car.Role == "civilian") count++;
            return count;
        }

        private void ThinWrecks(TrafficCar latest)
        {
            int count = 0;
            TrafficCar oldest = null;
            foreach (var car in cars.Values)
            {
                if (car.Crash != CrashState.Wreck || car.StoodBefore || car.Role != "civilian") continue;
                count++;
                if (car == latest || adapter.Visible(car.Pose) == true || FromObserver(car.Pose) < TowDistanceJunction) continue;
                if (oldest == null || car.CrashAt < oldest.CrashAt) oldest = car;
            }
            if (count <= MaxWrecks(quality) || oldest == null) return;
            towed++;
            RemoveCar(oldest, "towed");
        }

        // ---- what the others make of it ----------------------------------------------------------------------------------------------

        private static double LengthOf(SpatialAgent a) => double.IsNaN(a.Length) ? TrafficModel.CarLength : a.Length;
        private static double WidthOf(SpatialAgent a) => double.IsNaN(a.Width) || !(a.Width > 0) ? HalfWidth * 2 : a.Width;

        /// <summary>Does a crashed car's box reach into the way of a car on <paramref name="edge"/>'s line? And how far along it is that box (its near and far end, m)?</summary>
        private static bool InLane(TrafficEdge edge, SpatialAgent car, out double near, out double far, double margin = 0.25)
        {
            LaneFrame(edge, car.Pose.X, car.Pose.Z, out double along, out double left);
            Extent(edge, car, out double half, out double across);
            near = along - half;
            far = along + half;
            return Math.Abs(left) - across < HalfWidth + margin;
        }

        /// <summary>RebuildLanes: a crashed car leads those behind it only while it lies in its lane, never in a junction (they see its box).</summary>
        private static bool LeadsLane(TrafficCar car, TrafficEdge edge) => edge.IsLane && InLane(edge, car, out _, out _);

        /// <summary>
        /// Drive's obstacle scan: a crashed car is braked for by its box, where that reaches into the way ahead (this lane, and the next
        /// piece of the route), up to 30 m off. True when <paramref name="other"/> is one (handled here).
        /// </summary>
        private bool CrashAhead(TrafficCar car, TrafficEdge edge, SpatialAgent other, ref double obstacle, ref SpatialAgent blocker)
        {
            if (!(other is TrafficCar hit) || hit.Crash == CrashState.None) return false;
            if (Math.Abs((hit.Pose.HasY ? hit.Pose.Y : 0) - (car.Pose.HasY ? car.Pose.Y : 0)) > 2.6) return true;
            double start = car.S, front = LengthOf(car) / 2;
            for (int piece = 0; piece < 2 && edge != null; piece++)
            {
                bool inLane = InLane(edge, hit, out double near, out double far);
                // (one it is beside already it goes on past, however little it is clear of it: it cannot turn out any more)
                if (inLane && near - start < front - 0.3) inLane = InLane(edge, hit, out near, out far, 0.04);
                // (the next piece counts from its own beginning: its line carried back along this lane swings off it)
                if (inLane && far > (piece == 0 ? start : 0) && near < edge.Length + (piece == 0 && NextEdge(car) == null ? 30 : 0) && near - start < 30)
                {
                    double gap = JsMath.Max(0, near - start - front);
                    if (gap < obstacle) { obstacle = gap; blocker = other; }
                    return true;
                }
                start -= edge.Length;
                edge = NextEdge(car);
            }
            return true;
        }

        /// <summary>How far out (m) a car must steer to pass these on <paramref name="side"/>: further than <see cref="SteerSidestep"/> only for a crashed car that lies across the lane.</summary>
        private static double PassOffset(TrafficEdge edge, double side, SpatialAgent blocker, List<SpatialAgent> run)
        {
            double most = SteerSidestep;
            void Need(SpatialAgent o)
            {
                if (!(o is TrafficCar hit) || hit.Crash == CrashState.None) return;
                LaneFrame(edge, o.Pose.X, o.Pose.Z, out _, out double left);
                Extent(edge, o, out _, out double across);
                most = JsMath.Max(most, side * left + across + HalfWidth + PassByClearance + 0.3);
            }
            Need(blocker);
            foreach (var o in run) Need(o);
            return JsMath.Min(most, WreckSidestep);
        }

        /// <summary>The room (m) before an obstacle a car turns out in: more for a wreck it must pass further out.</summary>
        private double PassRoomFor(TrafficEdge edge, SpatialAgent blocker)
        {
            if (!(blocker is TrafficCar hit) || hit.Crash == CrashState.None || edge == null) return PassRoom;
            passMembersNone.Clear();
            LaneFrame(edge, blocker.Pose.X, blocker.Pose.Z, out _, out double left);
            return PassRoom + 3.5 * (PassOffset(edge, left > 0.3 ? -1 : 1, blocker, passMembersNone) - SteerSidestep);
        }
        private readonly List<SpatialAgent> passMembersNone = new List<SpatialAgent>();

        /// <summary>The most (m) a car moves over in its own lane, a wheel on the kerb if need be, past a wreck that leaves nearly room enough.</summary>
        public const double MostSqueeze = 1.3;

        /// <summary>The side (1, -1) on which a car gets by a crashed one with a small move over (<paramref name="offset"/>, m), no lane beside needed; 0: neither.</summary>
        private static double Squeeze(TrafficCar car, TrafficEdge edge, SpatialAgent blocker, out double offset)
        {
            offset = 0;
            if (!(blocker is TrafficCar hit) || hit.Crash == CrashState.None) return 0;
            LaneFrame(edge, blocker.Pose.X, blocker.Pose.Z, out _, out double left);
            Extent(edge, blocker, out _, out double across);
            double side = left > 0 ? -1 : 1;
            // (a little more than PassClear asks for)
            offset = JsMath.Max(0.1, side * left + across + HalfWidth + PassByClearance + 0.3);
            return offset <= MostSqueeze ? side : 0;
        }

        /// <summary>Nothing (but what it passes) in the way of a small move over, and room there for the car's body.</summary>
        private bool SqueezeClear(TrafficCar car, TrafficEdge edge, double offset, SpatialAgent passed, List<SpatialAgent> run, double begin, double end)
        {
            if (!PassClear(car, edge, car.S, offset, passed, run, end + PassRamp - car.S)) return false;
            for (double s = JsMath.Max(car.S, begin - 2); s <= end + 2; s += 2)
            {
                var p = LanePoint(edge, s);
                if (!adapter.Fits(car, new TrafficPose(p.X - Math.Cos(p.Yaw) * offset, p.Z + Math.Sin(p.Yaw) * offset, p.Yaw))) return false;
            }
            return true;
        }

        /// <summary>How far ahead (m) of <paramref name="from"/> a crashed car that stands blocks the way <paramref name="offset"/> to the side, beyond <paramref name="finish"/> (none: infinity).</summary>
        private double WreckBeyond(TrafficCar car, TrafficEdge edge, double from, double offset, double finish, double look)
        {
            double nearest = double.PositiveInfinity;
            foreach (var other in cars.Values)
            {
                if (other.Crash == CrashState.None || !other.Stationary || other == car || Dist(other.Pose.X, other.Pose.Z, car.Pose.X, car.Pose.Z) > look + 10) continue;
                LaneFrame(edge, other.Pose.X, other.Pose.Z, out double along, out double left);
                Extent(edge, other, out double half, out double across);
                double ahead = along - from;
                if (ahead - half < finish || ahead > look || Math.Abs(left - offset) > across + HalfWidth) continue;
                nearest = JsMath.Min(nearest, ahead);
            }
            return nearest;
        }

        /// <summary>
        /// A car waits behind a wreck too near its lane's end to pass there, and its own movement does not go straight on: it takes the
        /// straight one, where there is one, so that it can pass through the junction. True when it changed its route.
        /// </summary>
        private bool StraightOn(TrafficCar car, TrafficEdge edge, SpatialAgent blocker)
        {
            if (!(blocker is TrafficCar hit) || hit.Crash == CrashState.None || !string.IsNullOrEmpty(car.Goal)) return false;
            var next = NextEdge(car);
            if (next != null && next.Turn == "straight") return false;
            foreach (string id in edge.Next)
            {
                var way = Network.Edge(id);
                if (way == null || !way.IsConnector || way.Turn != "straight" || Network.IsClosed(id) || Network.IsClosed(way.Outgoing)) continue;
                scheduler.Paths.Cancel(car.Id);
                car.Route = new List<string> { edge.Id, way.Id, way.Outgoing };
                FreeJunction(car);
                return true;
            }
            return false;
        }

        /// <summary>
        /// There is no way to where a car is bound (a wreck closes the only one): it drives on, a lane at a time, and looks again in a
        /// while. Before 0.15.0 it stood for good, in the middle of the junction too.
        /// </summary>
        private void NoWay(TrafficCar car)
        {
            car.NoWayUntil = now + 4;
            var edge = Network.Edge(car.Edge);
            if (edge == null || car.Route.Count > 1 || car.Route.Count == 0 || car.Route[0] != car.Edge) return;
            string open = null;
            int seen = 0;
            foreach (string id in edge.Next)
            {
                var way = Network.Edge(id);
                if (way == null || Network.IsClosed(id) || way.IsConnector && Network.IsClosed(way.Outgoing)) continue;
                if (random() * ++seen < 1) open = id;
            }
            if (open == null) return;
            car.Route.Add(open);
            if (Network.Edge(open).IsConnector) car.Route.Add(Network.Edge(open).Outgoing);
        }

        /// <summary>A car stopped inside a junction behind a crashed car that stands there: it drives round it, off its connector's line, to the lane it was bound for.</summary>
        private bool Detour(TrafficCar car, TrafficEdge edge, SpatialAgent blocker)
        {
            if (!bicycle || !edge.IsConnector || !(blocker is TrafficCar hit) || hit.Crash == CrashState.None || !hit.Stationary ||
                car.Physics != PhysicsTier.None || car.HaltUntil > now) return false;
            var lane = Network.Edge(edge.Outgoing);
            if (lane == null) return false;
            detours++;
            FreeJunction(car);
            scheduler.Paths.Cancel(car.Id);
            car.StoodBefore = false;
            car.Edge = lane.Id;
            car.Route = new List<string> { lane.Id };
            car.S = 0;
            BeginReturn(car, lane);
            return true;
        }

        /// <summary>Closes the junction movements a wreck lies in (its box, and a car's length beyond their end), so that routes go another way.</summary>
        private void CloseWays(TrafficCar car)
        {
            List<string> shut = null;
            double reach = LengthOf(car) / 2 + HalfWidth + 0.3;
            foreach (var junction in Network.Intersections.Values)
            {
                if (Dist(junction.X, junction.Z, car.Pose.X, car.Pose.Z) > 60) continue;
                foreach (string id in junction.Incoming)
                {
                    var lane = Network.Edge(id);
                    if (lane == null) continue;
                    foreach (string key in lane.Next)
                    {
                        var way = Network.Edge(key);
                        if (way == null || !way.IsConnector || way.Segments.Count == 0 || !LiesIn(car, way, reach)) continue;
                        // (one closed already by something else stays its business)
                        if (Network.IsClosed(key) && !ClosedByWreck(key)) continue;
                        Network.SetClosed(key);
                        (shut ?? (shut = new List<string>())).Add(key);
                    }
                }
            }
            if (shut != null) wreckClosed[car.Id] = shut;
        }

        private bool LiesIn(TrafficCar car, TrafficEdge way, double reach)
        {
            var exit = Network.Edge(way.Outgoing);
            double beyond = exit != null && exit.Segments.Count > 0 ? 7 : 0;
            for (double s = 0; s <= way.Length + beyond; s += 1)
            {
                var p = s <= way.Length ? TrafficGraph.SampleArc(way, s) : TrafficGraph.SampleArc(exit, s - way.Length);
                double dx = p.X - car.Pose.X, dz = p.Z - car.Pose.Z;
                if (dx * dx + dz * dz > (reach + 1) * (reach + 1)) continue;
                double f = dx * Math.Sin(car.Pose.Yaw) + dz * Math.Cos(car.Pose.Yaw), r = dx * Math.Cos(car.Pose.Yaw) - dz * Math.Sin(car.Pose.Yaw);
                if (Math.Abs(f) < LengthOf(car) / 2 + HalfWidth + 0.3 && Math.Abs(r) < WidthOf(car) / 2 + HalfWidth + 0.3) return true;
            }
            return false;
        }

        private bool ClosedByWreck(string id)
        {
            foreach (var list in wreckClosed.Values) if (list.Contains(id)) return true;
            return false;
        }

        private void OpenWays(TrafficCar car)
        {
            if (!wreckClosed.TryGetValue(car.Id, out var shut)) return;
            wreckClosed.Remove(car.Id);
            foreach (string id in shut) if (!ClosedByWreck(id)) Network.SetClosed(id, false);
        }

        // ---- driving back onto a lane ------------------------------------------------------------------------------------------------

        /// <summary>The lane a car knocked off its own takes: near, running its way, with road left on it.</summary>
        private TrafficEdge ReturnLane(TrafficCar car)
        {
            TrafficEdge best = null;
            double score = double.PositiveInfinity;
            foreach (var lane in Network.Lanes)
            {
                if (Network.IsClosed(lane.Id)) continue;
                var p = TrafficGraph.ProjectArc(lane, car.Pose.X, car.Pose.Z);
                if (p.Distance > 40 || p.Distance >= score) continue;
                double turn = Math.Abs(WrapAngle(TrafficGraph.SampleArc(lane, p.S).Yaw - car.Pose.Yaw));
                double cost = p.Distance + 6 * turn + (lane.Length - p.S < 10 ? 8 : 0);
                if (cost < score) { score = cost; best = lane; }
            }
            return best;
        }

        // How far from done: metres off the lane's line, and the heading against the one that brings it there (towards the line, along it once on it).
        private static double ReturnCost(TrafficEdge lane, double radius, double x, double z, double yaw, double offset)
        {
            LaneFrame(lane, x, z, out double along, out double left);
            left -= offset;
            double want = TrafficGraph.SampleArc(lane, JsMath.Max(0, along)).Yaw + Clamp(left * 0.22, -1.2, 1.2);
            double cost = Math.Abs(left) + 1.2 * radius * Math.Abs(WrapAngle(yaw - want));
            if (along < 1) cost += (1 - along) * 0.6;
            if (along > lane.Length - 3) cost += (along - lane.Length + 3) * 2;
            return cost;
        }

        private struct Spot { public double X, Z, Yaw; }

        /// <summary>The body <paramref name="metres"/> on (negative: backwards) along an arc: the rear axle follows the heading.</summary>
        private static Spot ArcTo(Spot from, double curvature, double metres, double half)
        {
            double rx = from.X - Math.Sin(from.Yaw) * half, rz = from.Z - Math.Cos(from.Yaw) * half, yaw = from.Yaw + curvature * metres;
            if (Math.Abs(curvature) < 1e-6) { rx += Math.Sin(yaw) * metres; rz += Math.Cos(yaw) * metres; }
            else { rx += (Math.Cos(from.Yaw) - Math.Cos(yaw)) / curvature; rz += (Math.Sin(yaw) - Math.Sin(from.Yaw)) / curvature; }
            return new Spot { X = rx + Math.Sin(yaw) * half, Z = rz + Math.Cos(yaw) * half, Yaw = yaw };
        }

        /// <summary>
        /// Would the car's box at <paramref name="at"/> come within <see cref="RejoinClear"/> of anything, and nearer to it than it is now?
        /// <paramref name="seconds"/>: how far ahead the way of moving traffic is kept free (0: not at all).
        /// </summary>
        private bool ReturnBlocked(TrafficCar car, Spot at, double seconds)
        {
            double length = LengthOf(car), width = WidthOf(car), y = car.Pose.HasY ? car.Pose.Y : 0;
            foreach (var other in rejoinNear)
            {
                bool person = other.Kind == "pedestrian" || other.Kind == "player";
                if (!person && !other.Obstacle && !Ordinary(other) && !PlayerVehicle(other.Kind)) continue;
                if (Math.Abs((other.Pose.HasY ? other.Pose.Y : 0) - y) > 2.6) continue;
                double ol = person ? 0.8 : LengthOf(other), ow = person ? 0.8 : WidthOf(other), keep = person ? 0.9 : RejoinClear;
                if (other.Kind == "player-car-corner") { ol = 0.3; ow = 0.3; }
                double run = person || other.Speed < 2 ? 0 : other.Speed * seconds, near = (length + ol + width + ow) / 2 + 1;
                if (Dist(at.X, at.Z, other.Pose.X, other.Pose.Z) > near + run) continue;
                double gap = BoxGap(at.X, at.Z, at.Yaw, length, width, other.Pose.X, other.Pose.Z, other.Pose.Yaw, ol, ow);
                if (gap < keep && gap < BoxGap(car.Pose.X, car.Pose.Z, car.Pose.Yaw, length, width, other.Pose.X, other.Pose.Z, other.Pose.Yaw, ol, ow) - 1e-4) return true;
                if (run <= 0) continue;
                // the ground a moving car covers next: one long box ahead of it
                double mid = run / 2;
                if (BoxGap(at.X, at.Z, at.Yaw, length, width, other.Pose.X + Math.Sin(other.Pose.Yaw) * mid, other.Pose.Z + Math.Cos(other.Pose.Yaw) * mid,
                    other.Pose.Yaw, ol + run, ow) < 0.2) return true;
            }
            return false;
        }

        private void Return(TrafficCar car, double dt)
        {
            // a police unit with somewhere to be steers itself from here (TrafficSystem.Steered.cs)
            if (!car.ToKerb && car.Intercept != null && car.Intercept(car).HasValue) { rejoined++; EndCrash(car); return; }
            // rolling aside, and no way there: it stays a wreck where it is
            if (car.ToKerb && now - car.CrashAt > 40) { car.ToKerb = false; Wreck(car.Id); return; }
            var lane = Network.Edge(car.ReturnTo);
            if (lane == null || Network.IsClosed(lane.Id))
            {
                lane = ReturnLane(car);
                if (lane == null) { Wreck(car.Id); return; }
                car.ReturnTo = lane.Id;
            }
            LaneFrame(lane, car.Pose.X, car.Pose.Z, out double along, out double left);
            double heading = Math.Cos(car.Pose.Yaw - TrafficGraph.SampleArc(lane, along).Yaw);
            if (car.ToKerb ? OnLine(lane, new Spot { X = car.Pose.X, Z = car.Pose.Z, Yaw = car.Pose.Yaw }, car.KerbSide * KerbOffset, LengthOf(car), WidthOf(car)) :
                Math.Abs(left) < RejoinOffset && heading > RejoinHeading && along > 0 && car.ReturnGear >= 0)
            {
                if (car.ToKerb) { car.ToKerb = false; car.AtKerb = true; asides++; Wreck(car.Id); return; }
                rejoined++;
                car.Edge = lane.Id;
                EndCrash(car);
                adapter.Emit("traffic:rejoined", car);
                Index(car);
                return;
            }
            double wheelbase = car.Wheelbase > 0.5 ? car.Wheelbase : 2.68, half = wheelbase / 2, maxSteer = car.MaxSteer > 0 ? car.MaxSteer : 0.51;
            double tight = Math.Tan(maxSteer) / wheelbase, radius = 1 / tight;
            var here = new Spot { X = car.Pose.X, Z = car.Pose.Z, Yaw = car.Pose.Yaw };
            rejoinNear.Clear();
            scheduler.Spatial.Query(here.X, here.Z, 34, (item, _) => item != car, rejoinNear);
            if (car.HaltUntil > now && !car.ToKerb) { Stand(car); return; }
            if (car.ReturnArc <= 0)
            {
                if (car.ReturnWay.Count == 0 && now >= car.ReturnPlanAt && planned != now)
                {
                    planned = now;
                    PlanReturn(car, lane, here, tight, radius, half);
                    // (no way: it looks again now and then, and stands long enough in between for others to pass it)
                    if (car.ReturnWay.Count == 0 || ++car.ReturnPlans > 6) { car.ReturnWay.Clear(); car.ReturnPlans = 0; car.ReturnPlanAt = now + (car.ReturnStood == null ? 3 : 12); }
                }
                if (car.ReturnWay.Count == 0) { Stand(car); return; }
                // it lets moving traffic by before each move; after a while it noses out, and the others brake for it
                double waited = car.ReturnStood == null ? 0 : now - car.ReturnStood.Value;
                var leg = car.ReturnWay[0];
                if (ReturnBlocked(car, ArcTo(here, leg.Bend, LegLength * leg.Gear, half), waited < 8 ? 1.6 : 0.3))
                {
                    if (waited > 3) car.ReturnWay.Clear();
                    Stand(car);
                    return;
                }
                car.ReturnWay.RemoveAt(0);
                if (leg.Gear != car.ReturnGear) car.ReturnSpeed = 0;
                car.ReturnGear = leg.Gear; car.ReturnBend = leg.Bend; car.ReturnArc = LegLength;
            }
            double top = (car.ToKerb ? 0.4 : car.ReturnGear < 0 ? 0.6 : 1) * RejoinSpeed, left_ = car.ReturnArc;
            for (int i = 0; i < car.ReturnWay.Count && car.ReturnWay[i].Gear == car.ReturnGear; i++) left_ += LegLength;
            double speed = JsMath.Min(top, JsMath.Min(Math.Sqrt(2 * 2.5 * left_) + 0.2, car.ReturnSpeed + 2 * dt));
            double step = JsMath.Min(speed * dt, car.ReturnArc);
            double wheels = Math.Atan(car.ReturnBend * wheelbase);
            car.Steer += Clamp(wheels - car.Steer, -2.5 * dt, 2.5 * dt);
            double bend = Math.Tan(car.Steer) / wheelbase;
            var to = ArcTo(here, bend, step * car.ReturnGear, half);
            if (ReturnBlocked(car, to, 0) || !Fits(car, here, to)) { car.ReturnArc = 0; car.ReturnWay.Clear(); car.ReturnPlanAt = now + 1; Stand(car); return; }
            car.ReturnArc -= step;
            if (car.ReturnArc < LegLength / 2) car.ReturnStood = null;
            car.Stationary = false;
            car.Braking = speed < car.ReturnSpeed;
            car.Accel = 0;
            car.ReturnSpeed = speed;
            car.Speed = car.ReturnGear > 0 ? speed : 0;
            car.Curvature = bend;
            car.Pose.X = to.X; car.Pose.Z = to.Z; car.Pose.Yaw = WrapAngle(to.Yaw);
            Locate(car, false);
            if (car.Pose.HasY) { var road = TrafficGraph.SampleArc(Network.Edge(car.Edge), car.S); if (road.HasY) { car.Pose.Y = road.Y; car.Pose.Pitch = 0; } }
            Index(car);
        }

        private bool Fits(TrafficCar car, Spot here, Spot to) =>
            adapter.Fits(car, new TrafficPose(to.X, to.Z, to.Yaw)) || !adapter.Fits(car, new TrafficPose(here.X, here.Z, here.Yaw));

        private void Stand(TrafficCar car)
        {
            car.Speed = 0; car.ReturnSpeed = 0; car.Accel = 0; car.Braking = true;
            if (car.ReturnStood == null) car.ReturnStood = now;
            if (now - car.ReturnStood.Value > RejoinStands) car.Stationary = true;
            Index(car);
        }

        // The search's nodes (one search at a time, the arrays kept).
        private struct Leg { public Spot At; public double Cost, Rest; public int From, Gear, Bend; public bool Done; }
        private readonly List<Leg> legs = new List<Leg>();
        private readonly HashSet<long> legSeen = new HashSet<long>();
        private double planned = double.NegativeInfinity;
        private const double LegLength = 2;

        /// <summary>The most places a returning car's search looks at on a quality tier (a few hundred short arcs; one search a step for all cars).</summary>
        private int LegBudget => quality == Quality.High ? 260 : quality == Quality.Medium ? 200 : quality == Quality.Low ? 140 : 100;

        /// <summary>
        /// A way back for a returning car: short arcs forwards and in reverse, the best first by the metres driven and what is left
        /// (<see cref="ReturnCost"/>), clear of everything that stands, until one ends on the lane's line and heading; at the end of the
        /// budget, the way to the best place found when that is any nearer. Fills <see cref="TrafficCar.ReturnWay"/>.
        /// </summary>
        private void PlanReturn(TrafficCar car, TrafficEdge lane, Spot here, double tight, double radius, double half)
        {
            car.ReturnWay.Clear();
            legs.Clear(); legSeen.Clear();
            double offset = car.ToKerb ? car.KerbSide * KerbOffset : 0;
            double start = ReturnCost(lane, radius, here.X, here.Z, here.Yaw, offset);
            legs.Add(new Leg { At = here, Rest = start, From = -1, Gear = 0 });
            double length = LengthOf(car), width = WidthOf(car);
            bool checks = adapter.Fits(car, new TrafficPose(here.X, here.Z, here.Yaw));
            int best = 0, goal = -1;
            for (int looked = 0; looked < LegBudget && goal < 0; looked++)
            {
                int next = -1;
                double least = double.PositiveInfinity;
                for (int i = 0; i < legs.Count; i++)
                {
                    if (legs[i].Done) continue;
                    double total = legs[i].Cost + legs[i].Rest;
                    if (total < least) { least = total; next = i; }
                }
                if (next < 0) break;
                var from = legs[next];
                from.Done = true;
                legs[next] = from;
                for (int g = 1; g >= -1 && goal < 0; g -= 2)
                {
                    for (int b = -1; b <= 1; b++)
                    {
                        var at = ArcTo(from.At, b * tight, LegLength * g, half);
                        // (places a step apart and headings a twelfth of a turn apart count once)
                        long key = ((long)Math.Round((at.X - here.X) / 0.8) + 512) << 24 | ((long)Math.Round((at.Z - here.Z) / 0.8) + 512) << 8 |
                            (long)Math.Round((WrapAngle(at.Yaw) + Math.PI) / 0.26) << 1 | (g > 0 ? 1L : 0L);
                        if (legSeen.Contains(key)) continue;
                        if (ReturnBlocked(car, ArcTo(from.At, b * tight, LegLength * g / 2, half), 0) || ReturnBlocked(car, at, 0) ||
                            checks && !adapter.Fits(car, new TrafficPose(at.X, at.Z, at.Yaw))) continue;
                        legSeen.Add(key);
                        legs.Add(new Leg
                        {
                            At = at, From = next, Gear = g, Bend = b, Rest = ReturnCost(lane, radius, at.X, at.Z, at.Yaw, offset),
                            Cost = from.Cost + LegLength * (g < 0 ? 0.8 : 0.5) + (from.Gear != 0 && from.Gear != g ? 1.5 : 0),
                        });
                        int last = legs.Count - 1;
                        if (legs[last].Rest < legs[best].Rest) best = last;
                        if ((g > 0 || car.ToKerb) && OnLine(lane, at, offset, length, width)) { goal = last; break; }
                    }
                }
            }
            if (goal < 0) { if (legs[best].Rest > start - 0.8) return; goal = best; }
            for (int i = goal; i > 0; i = legs[i].From) car.ReturnWay.Add(new ReturnLeg { Gear = legs[i].Gear, Bend = legs[i].Bend * tight });
            car.ReturnWay.Reverse();
        }

        private static bool OnLine(TrafficEdge lane, Spot at, double offset, double length, double width)
        {
            LaneFrame(lane, at.X, at.Z, out double along, out double left);
            // (one at the kerb must leave the lane clear: nearer, and straighter)
            if (offset != 0)
            {
                double turn = at.Yaw - TrafficGraph.SampleArc(lane, along).Yaw, across = (width * Math.Abs(Math.Cos(turn)) + length * Math.Abs(Math.Sin(turn))) / 2;
                double clear = left * Math.Sign(offset) - across - HalfWidth;
                return along > 0 && along < lane.Length - 1 && clear > 0.3 && clear < 1.1 && Math.Cos(turn) > RejoinHeading + 0.05;
            }
            return along > 0 && along < lane.Length - 1 && Math.Abs(left - offset) < RejoinOffset * 0.7 &&
                Math.Cos(at.Yaw - TrafficGraph.SampleArc(lane, along).Yaw) > RejoinHeading + 0.05;
        }
    }
}
