using System;
using System.Collections.Generic;
using System.Linq;

namespace GameSystems.Traffic
{
    /// <summary>
    /// Permitted (permissive) lefts (<see cref="TrafficSystemOptions.PermittedLefts"/>, with bicycle bodies only): at a signal a
    /// left-turner first at its line may also turn on its axis's through green when nothing comes the other way. 0.12.0 makes it safe
    /// outside slow downtown streets: it is gated per approach (the opposite approach has one lane and a limit of at most
    /// <see cref="TrafficSystemOptions.PermittedMaxLimit"/>, else the left stays protected-only), it looks up the opposite approach and
    /// on through the junction behind it as far as the fastest plausible oncoming car comes in <see cref="PermittedGap"/>, it times cars
    /// as they accelerate, and a through car on a green watches its junction from its braking distance for a left that has pulled out.
    /// </summary>
    public sealed partial class TrafficSystem
    {
        /// <summary>The gap a permitted left wants (s): no car (nor the player's vehicle) coming the other way reaches its stop line sooner.</summary>
        public const double PermittedGap = 4.5;
        /// <summary>A car moving on the opposite approach (or the road behind it) this near its stop line (m) counts as coming whatever its speed.</summary>
        public const double PermittedNear = 30;
        /// <summary>An opposing left standing within this of its line (m) is at its line (of two there, the one that has stood longer turns first).</summary>
        public const double PermittedAtLine = 8;
        /// <summary>The fastest pace over the limit a car may come at (a pursuit or a fleeing suspect), which sizes the look up the opposite approach.</summary>
        public const double PermittedPace = 1.35;
        /// <summary>The acceleration (m/s²) a car coming the other way is timed with while below its top speed (the larger of its speed and limit x pace).</summary>
        public const double PermittedAccel = 2;
        /// <summary>The defaults of <see cref="TrafficSystemOptions.PlayerTop"/> and <see cref="TrafficSystemOptions.PlayerAccel"/> (m/s, m/s²).</summary>
        public const double DefaultPlayerTop = 35, DefaultPlayerAccel = 2.5;
        /// <summary>The farthest (m) a permitted left looks up the road the other way for cars (35 m/s for <see cref="PermittedGap"/>).</summary>
        public const double CarSight = PermittedGap * DefaultPlayerTop;
        /// <summary>The farthest (m) a permitted left looks up the road the other way: the player's vehicle at its top speed (at least <see cref="CarSight"/>) for <see cref="PermittedGap"/>.</summary>
        public double PermittedSight => permittedSight;
        /// <summary>The top speed (m/s) and acceleration (m/s²) the player's vehicle is timed with (<see cref="TrafficSystemOptions.PlayerTop"/>).</summary>
        public double PlayerTop => playerTop;
        public double PlayerAccel => playerAccel;
        /// <summary>
        /// The deceleration (m/s²) a through car on a green plans with: it watches its junction for a left that has pulled out from
        /// v²/(2 x this) + v x its IDM time gap + <see cref="ThroughMargin"/> (at least 21 m).
        /// </summary>
        public const double ThroughBrake = 3.5;
        /// <summary>
        /// The distance (m) added to a through car's comfortable braking distance and time gap before its line. Its IDM stops for what
        /// it sees from there braking at most about 4 m/s² (from just v²/7 + 8 m, one at 9.5 m/s braked 5.7 m/s² downtown).
        /// </summary>
        public const double ThroughMargin = 4;

        /// <summary>Whether <see cref="TrafficSystemOptions.PermittedLefts"/> is on (it needs <see cref="TrafficSystemOptions.Bicycle"/>).</summary>
        public bool PermittedLefts => permittedLefts;
        private readonly bool permittedLefts;
        private readonly double permittedMaxLimit, playerTop, playerAccel, permittedSight;
        // the player's vehicles, gathered once per tick (stamped with the time) for every left that asks
        private readonly List<SpatialAgent> playerCars = new List<SpatialAgent>();
        private double playerCarsAt = double.NaN;

        /// <summary>The opposite approach a left from one lane yields to, and the road behind it as far as <see cref="PermittedSight"/>.</summary>
        private sealed class OppositeView
        {
            /// <summary>The lanes into the same junction that run the other way along the axis.</summary>
            public readonly List<TrafficEdge> Lanes = new List<TrafficEdge>();
            /// <summary>The edges before them (connectors of the junction behind, the lanes before those, ...), with the distance (m) from each one's end to the stop line.</summary>
            public readonly List<(TrafficEdge Edge, double Beyond)> Up = new List<(TrafficEdge, double)>();
            /// <summary>Every edge of the view, lanes and road behind, for a car's next-edge check.</summary>
            public readonly HashSet<string> Ids = new HashSet<string>();
            /// <summary>The highest limit of the opposite lanes (m/s).</summary>
            public double Limit;
            /// <summary>Whether a left from this lane may turn permitted at all (one opposite lane at most, its limit within <see cref="permittedMaxLimit"/>).</summary>
            public bool Permits;
            /// <summary>How far (m) to either side of an edge of the view the player's vehicle is on the road: the whole width of the opposite arm (both directions' lanes) and a lane's reach.</summary>
            public double Reach = LaneReach + 1;
            /// <summary>Whether the player's vehicle is coming, and the time it was worked out (once per tick for every left that yields to this view).</summary>
            public bool PlayerComing;
            public double PlayerAt = double.NaN;
        }

        private readonly Dictionary<string, OppositeView> opposite = new Dictionary<string, OppositeView>();
        private Dictionary<string, List<TrafficEdge>> predecessors;

        /// <summary>The opposite approach of lane <paramref name="edge"/> into <paramref name="intersection"/>, built once per lane (the graph is fixed).</summary>
        private OppositeView Opposite(TrafficIntersection intersection, TrafficEdge edge)
        {
            if (opposite.TryGetValue(edge.Id, out var view)) return view;
            view = new OppositeView();
            opposite[edge.Id] = view;
            double ax = edge.B.X - edge.A.X, az = edge.B.Z - edge.A.Z, norm = JsMath.Hypot(ax, az);
            if (!(norm > 1e-6)) return view;
            ax /= norm; az /= norm;
            int lanes = 0;
            var bases = new HashSet<string>();
            foreach (string id in intersection.Incoming)
            {
                var lane = Network.Edge(id);
                if (lane == null || lane == edge || !lane.IsLane) continue;
                double bx = lane.B.X - lane.A.X, bz = lane.B.Z - lane.A.Z, bn = JsMath.Hypot(bx, bz);
                if (!(bn > 1e-6) || (ax * bx + az * bz) / bn > -0.5) continue;
                view.Lanes.Add(lane);
                view.Ids.Add(lane.Id);
                view.Limit = Math.Max(view.Limit, lane.SpeedLimit);
                lanes = Math.Max(lanes, lane.Lanes ?? 1);
                bases.Add(lane.Base ?? lane.Id);
            }
            lanes = Math.Max(lanes, bases.Count);
            // the road's whole width: the lanes leaving the junction the other way beside the opposite lanes (a player may come down the
            // wrong side, overtaking or against the traffic)
            double across = 0;
            foreach (var lane in view.Lanes)
            {
                double lx = lane.B.X - lane.A.X, lz = lane.B.Z - lane.A.Z, ln = JsMath.Hypot(lx, lz);
                lx /= ln; lz /= ln;
                foreach (string id in intersection.Outgoing.Concat(intersection.Incoming))
                {
                    var other = Network.Edge(id);
                    if (other == null || other == lane || !other.IsLane) continue;
                    double ox = other.B.X - other.A.X, oz = other.B.Z - other.A.Z, on = JsMath.Hypot(ox, oz);
                    if (!(on > 1e-6) || Math.Abs((lx * ox + lz * oz) / on) < 0.87) continue;
                    // the near end of the other lane (its start leaving the junction, its end arriving), across the opposite lane's line
                    var near = intersection.Incoming.Contains(id) ? other.B : other.A;
                    double side = Math.Abs(lx * (near.Z - lane.B.Z) - lz * (near.X - lane.B.X));
                    if (side < 15) across = Math.Max(across, side);
                }
            }
            view.Reach = LaneReach + 1 + across;
            view.Permits = lanes <= 1 && view.Limit <= permittedMaxLimit;
            if (predecessors == null)
            {
                predecessors = new Dictionary<string, List<TrafficEdge>>();
                foreach (var item in Network.ById.Values)
                    foreach (string id in item.Next)
                    {
                        if (!predecessors.TryGetValue(id, out var list)) predecessors[id] = list = new List<TrafficEdge>();
                        list.Add(item);
                    }
            }
            // walk back from the opposite lanes, each edge at the least distance from its end to the stop line
            var beyond = new Dictionary<string, double>();
            var open = new Queue<TrafficEdge>();
            foreach (var lane in view.Lanes) { beyond[lane.Id] = 0; open.Enqueue(lane); }
            while (open.Count > 0)
            {
                var at = open.Dequeue();
                double past = beyond[at.Id] + at.Length;
                if (past >= permittedSight || !predecessors.TryGetValue(at.Id, out var list)) continue;
                foreach (var before in list)
                {
                    if (before == edge || beyond.TryGetValue(before.Id, out double known) && known <= past) continue;
                    beyond[before.Id] = past;
                    open.Enqueue(before);
                }
            }
            foreach (var pair in beyond)
            {
                if (pair.Value <= 0) continue;
                var up = Network.Edge(pair.Key);
                view.Up.Add((up, pair.Value));
                view.Ids.Add(up.Id);
            }
            return view;
        }

        /// <summary>
        /// Whether movement <paramref name="next"/> is a left that may turn permitted on <paramref name="green"/>: permitted lefts are on,
        /// it is a left of a protected-left group "axis:s", the green is that axis's through group, and its approach permits lefts.
        /// </summary>
        private bool PermittedLeftApplies(TrafficEdge next, string green) =>
            green != null && PermitsLeft(next) && SignalFaces.IsLeftOf(next.Group, green, out _);

        /// <summary>
        /// Whether the left <paramref name="connector"/> at a signal may ever turn on its axis's through green: permitted lefts are on
        /// (with bicycle bodies), it is a left of a protected-left group, and the opposite approach has at most one lane and a limit of at
        /// most <see cref="TrafficSystemOptions.PermittedMaxLimit"/> (else the left stays protected-only, on its arrow).
        /// </summary>
        public bool PermitsLeft(TrafficEdge connector)
        {
            if (!permittedLefts || connector == null || !connector.IsConnector || connector.Turn != "left" || connector.Group == null || connector.Group.IndexOf(':') < 0) return false;
            var lane = Network.Edge(connector.Incoming);
            var intersection = Network.Intersections.Get(connector.Intersection);
            return lane != null && intersection != null && intersection.Mode == "signal" && Opposite(intersection, lane).Permits;
        }

        /// <summary>The pace a car drives at over its lane's limit (pursuit, police, a fleeing suspect, an escape, its own).</summary>
        private double DrivePace(TrafficCar car) =>
            car.Pursuit != null ? car.Pursuit.Pace : car.Role == "police" ? 1.12 : car.Criminal != null ? car.Criminal.Pace : car.EscapeUntil > now ? 1.14 : car.Pace;

        /// <summary>The time (s) to cover <paramref name="distance"/> from <paramref name="speed"/>, accelerating at <paramref name="accel"/> up to <paramref name="top"/>.</summary>
        public static double Arrival(double speed, double distance, double top, double accel)
        {
            if (distance <= 0) return 0;
            if (top <= speed || accel <= 0) return speed > 1e-6 ? distance / speed : double.PositiveInfinity;
            double t1 = (top - speed) / accel, d1 = (speed + top) / 2 * t1;
            if (d1 >= distance) return (-speed + Math.Sqrt(speed * speed + 2 * accel * distance)) / accel;
            return t1 + (distance - d1) / top;
        }

        /// <summary>Is a car moving <paramref name="distance"/> (m) before the stop line coming within the gap (accelerating toward its top speed)?</summary>
        private bool Coming(TrafficCar other, double distance, double limit)
        {
            if (other.Speed <= 0.3) return false;
            if (distance < PermittedNear) return true;
            double top = Math.Max(other.Speed, limit * DrivePace(other));
            return Arrival(other.Speed, distance, top, Math.Max(PermittedAccel, other.Idm.Acceleration)) < PermittedGap;
        }

        /// <summary>Of two opposing lefts at their lines, does <paramref name="other"/> turn first (it has stood longer; then the lower id)? Both read it alike.</summary>
        private bool TurnsFirst(TrafficCar other, TrafficCar car)
        {
            double a = other.StoppedAt ?? now, b = car.StoppedAt ?? now;
            if (Math.Abs(a - b) > 1e-6) return a < b;
            return string.CompareOrdinal(other.Id, car.Id) < 0;
        }

        /// <summary>
        /// What keeps a left-turner from turning permitted now, once <see cref="PermittedLeftApplies"/> holds and its box, exit and
        /// crossing are clear (the road-ahead checks before it): "queue" when it is not the first car of its lane (it waits behind that one),
        /// "oncoming" when a car coming the other way (going straight or right, or an opposing left whose way meets its own) on the
        /// opposite approach or the road behind it (through the junction before, up to <see cref="PermittedSight"/>), or the player's
        /// vehicle there, reaches its stop line within <see cref="PermittedGap"/> accelerating toward the larger of its speed and the
        /// limit x its pace, or moves within <see cref="PermittedNear"/> of it; null when it may turn. A car already turning (granted,
        /// under way and at its line) keeps going: the cars it crosses see it as a runner, then as a crosser.
        /// </summary>
        private string PermittedLeftClear(TrafficIntersection intersection, TrafficCar car, TrafficEdge edge, TrafficEdge next)
        {
            if (!laneCars.TryGetValue(edge.Id, out var own) || own.Count == 0 || own[own.Count - 1] != car) return "queue";
            if (car.Granted == intersection.Id && car.Committed == next.Id && car.Speed > 1) return null;
            var view = Opposite(intersection, edge);
            string axis = next.Group.Substring(0, next.Group.IndexOf(':'));
            // a car behind one standing in its lane comes no sooner than that one goes (a queue moving up behind a waiting left does not
            // hold this one); the road behind matters only while some opposite lane is open
            bool open = view.Lanes.Count == 0;
            foreach (var lane in view.Lanes)
            {
                bool blocked = false;
                if (laneCars.TryGetValue(lane.Id, out var queue))
                    for (int i = queue.Count - 1; i >= 0 && !blocked; i--)
                    {
                        var other = queue[i];
                        if (other.Speed <= 0.3 || other.Stationary) blocked = true;
                        if (other.Stationary || other.Role == "roadblock") continue;
                        double toEnd = lane.Length - other.S;
                        var turn = Network.Edge(other.Route.Count > 1 ? other.Route[1] : null);
                        if (turn != null && turn.IsConnector && turn.Intersection == intersection.Id && turn.Group != axis)
                        {
                            // an opposing left: only one whose way meets this one's. Of two at their lines (standing, creeping or pulling
                            // away) the one that holds the grant keeps it, else the one that has stood longer turns first; the other, and the
                            // cars queued behind it, wait (by speed alone each would wait for the other's creep, and a car pulling away is no
                            // longer "stopped", so its grant, dropped only when it has to wait, settles the order)
                            if (turn.Group == next.Group || !(turn.Outgoing == next.Outgoing || PathsCross(turn, next))) continue;
                            if (i == queue.Count - 1 && toEnd < PermittedAtLine && other.Speed < 3)
                            {
                                bool theirs = other.Granted == intersection.Id, mine = car.Granted == intersection.Id;
                                if (theirs != mine ? theirs : TurnsFirst(other, car)) return Wait(intersection, car);
                                blocked = true;
                                continue;
                            }
                        }
                        if (Coming(other, toEnd, view.Limit)) return Wait(intersection, car);
                    }
                if (!blocked) open = true;
            }
            if (open)
            foreach (var (up, beyond) in view.Up)
            {
                if (!laneCars.TryGetValue(up.Id, out var queue)) continue;
                if (beyond >= CarSight) continue;
                foreach (var other in queue)
                {
                    if (other.Stationary || other.Role == "roadblock" || other == car) continue;
                    // a car on a lane behind counts when it is bound onto the road toward the junction (or has no route yet)
                    if (up.IsLane && other.Route.Count > 1 && !view.Ids.Contains(other.Route[1])) continue;
                    if (Coming(other, beyond + up.Length - other.S, Math.Max(view.Limit, up.SpeedLimit))) return Wait(intersection, car);
                }
            }
            if (PlayerComing(view)) return Wait(intersection, car);
            if (car.Committed == next.Id) car.Granted = intersection.Id;
            return null;
        }

        /// <summary>A left that has to wait drops a grant it has not used (one standing at its line), so an opposing left does not wait for it.</summary>
        private string Wait(TrafficIntersection intersection, TrafficCar car)
        {
            if (car.Granted == intersection.Id && car.Speed <= 1) car.Granted = null;
            return "oncoming";
        }

        /// <summary>
        /// Is one of the player's vehicles on the opposite approach or the road behind it (by its centre anywhere across the road's
        /// width, either direction's lanes, so wrong-way and overtaking too, and heading toward the junction) and, moving, within
        /// <see cref="PermittedNear"/> of the stop line or the gap from it, timed at its speed or accelerating at
        /// <see cref="PlayerAccel"/> toward <see cref="PlayerTop"/>; standing, timed from rest? (A permitted left waits for it as for any
        /// oncoming car.) Worked out once per tick per view; the player's vehicles are gathered once per tick.
        /// </summary>
        private bool PlayerComing(OppositeView view)
        {
            if (playerCarsAt != now)
            {
                playerCarsAt = now;
                playerCars.Clear();
                scheduler.Spatial.All((item, _) => item.Kind == "player-car", playerCars);
            }
            if (playerCars.Count == 0) return false;
            if (view.PlayerAt == now) return view.PlayerComing;
            view.PlayerAt = now;
            view.PlayerComing = false;
            foreach (var player in playerCars)
            {
                double best = double.PositiveInfinity;
                foreach (var lane in view.Lanes) best = Math.Min(best, Along(lane, 0, player, view.Reach));
                foreach (var (up, beyond) in view.Up) if (beyond < best) best = Math.Min(best, Along(up, beyond, player, view.Reach));
                if (double.IsPositiveInfinity(best)) continue;
                bool coming = player.Speed > 0.3
                    ? best < PermittedNear || best < PermittedGap * player.Speed || Arrival(player.Speed, best, playerTop, playerAccel) < PermittedGap
                    : Arrival(0, best, playerTop, playerAccel) < PermittedGap;
                if (coming) return view.PlayerComing = true;
            }
            return false;
        }

        /// <summary>
        /// The distance (m) from <paramref name="agent"/> along <paramref name="edge"/> to the stop line <paramref name="beyond"/> past its
        /// end, or infinity when it is not within <paramref name="reach"/> of it heading its way.
        /// </summary>
        private static double Along(TrafficEdge edge, double beyond, SpatialAgent agent, double reach)
        {
            var at = TrafficGraph.ProjectArc(edge, agent.Pose.X, agent.Pose.Z);
            double toEnd = edge.Length - at.S;
            if (at.Distance > reach || toEnd < -1 || at.S < -1) return double.PositiveInfinity;
            if (Math.Sin(agent.Pose.Yaw) * Math.Sin(at.Yaw) + Math.Cos(agent.Pose.Yaw) * Math.Cos(at.Yaw) < 0.5) return double.PositiveInfinity;
            return beyond + Math.Max(0, toEnd);
        }

        /// <summary>
        /// The distance (m) before its line from which a through car on a green watches its junction for a left that has pulled out
        /// across it: its comfortable braking distance (<see cref="ThroughBrake"/>), its time gap and <see cref="ThroughMargin"/>, at least
        /// 21 m (where every car checks its junction).
        /// </summary>
        private static double ThroughReach(TrafficCar car) =>
            Math.Max(21, car.Speed * car.Speed / (2 * ThroughBrake) + car.Speed * (car.Idm ?? IdmTuning.Defaults).TimeGap + ThroughMargin);

        /// <summary>
        /// Is a left (on its arrow or permitted) in the box of <paramref name="intersection"/> across <paramref name="next"/>, or one
        /// granted a permitted turn there that has pulled out from its line, so a car coming on a green brakes for it from afar?
        /// </summary>
        private bool LeftAcross(TrafficIntersection intersection, TrafficCar car, TrafficEdge next)
        {
            if (crossers.TryGetValue(intersection.Id, out var list))
                foreach (var other in list)
                {
                    if (other == car) continue;
                    var turn = Network.Edge(other.Edge);
                    if (turn != null && turn.Turn == "left" && turn.Group != next.Group && (turn.Outgoing == next.Outgoing || PathsCross(turn, next))) return true;
                }
            foreach (string id in intersection.Incoming)
            {
                if (!laneCars.TryGetValue(id, out var queue) || queue.Count == 0) continue;
                var first = queue[queue.Count - 1];
                if (first == car || first.Granted != intersection.Id || first.Committed == null || first.Speed <= 1) continue;
                var turn = Network.Edge(first.Committed);
                if (turn != null && turn.Turn == "left" && turn.Group != next.Group && (turn.Outgoing == next.Outgoing || PathsCross(turn, next))) return true;
            }
            return false;
        }
    }
}
