using System;
using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>
    /// The player's vehicle by its outline. A host that gives its "player-car" agent a <see cref="SpatialAgent.Width"/> (and a
    /// <see cref="SpatialAgent.Length"/>) is seen as a box at its pose, not as a point: a motorcycle is 2.1 m long and 0.8 m wide, so
    /// across a car's way its nose reaches a metre from its centre, which the centre-to-line test (2.05 m) let into the car's side.
    /// Cars brake for the outline in their path or line with <see cref="PassClearance"/> to spare, do not change lanes into or just in
    /// front of it, treat it as the vehicle ahead when they weigh a lane change, and do not enter a junction across its way while it
    /// moves through there.
    /// </summary>
    public sealed partial class TrafficSystem
    {
        /// <summary>The room a car keeps between its side and the player's vehicle when it passes or crosses ahead of it (m).</summary>
        public const double PassClearance = 0.6;
        /// <summary>The room a car put back on its lane wants round the player's vehicle there (m).</summary>
        public const double SideTouch = 0.2;
        /// <summary>An outline point within this of a lane's centre line is on that lane (m).</summary>
        public const double LaneReach = 1.75;
        /// <summary>The gap a car changing lanes leaves to the player's vehicle on the new lane, ahead and behind (m), and the seconds of closing speed added.</summary>
        public const double ChangeAhead = 2.5, ChangeBehind = 3, ChangeCloseS = 1.5;
        /// <summary>The player's vehicle counts as crossing a junction above this speed (m/s).</summary>
        public const double CrossingSpeed = 0.5;

        private readonly List<(double X, double Z)> outline = new List<(double, double)>();
        private readonly List<SpatialAgent> playerNear = new List<SpatialAgent>();

        /// <summary>
        /// Points on the outline of the player's vehicle (its "player-car" agent with a width): stations at most 1.05 m apart along
        /// its length, each on its centre line and both sides. False (and no points) for anything else, or without a width.
        /// </summary>
        public static bool Outline(SpatialAgent agent, List<(double X, double Z)> points)
        {
            points.Clear();
            if (agent == null || agent.Kind != "player-car" || double.IsNaN(agent.Width) || !(agent.Width > 0)) return false;
            double length = double.IsNaN(agent.Length) ? TrafficModel.CarLength : agent.Length, half = agent.Width / 2;
            double fx = Math.Sin(agent.Pose.Yaw), fz = Math.Cos(agent.Pose.Yaw);
            int n = Math.Max(1, (int)Math.Ceiling(length / 1.05));
            for (int i = 0; i <= n; i++)
            {
                double f = -length / 2 + length * i / n;
                for (int k = -1; k <= 1; k++)
                {
                    double r = k * half;
                    points.Add((agent.Pose.X + fx * f + fz * r, agent.Pose.Z + fz * f - fx * r));
                }
            }
            return true;
        }

        /// <summary>
        /// The player's vehicle (with an outline) ahead of a car: the nearest outline point within <see cref="HalfWidth"/> +
        /// <see cref="PassClearance"/> of the car's path (its lane with the offset it steers to) or of its own line, up to 19 m
        /// ahead, gives the gap. False when the agent has no outline (the caller keeps the centre test). (0.7.1 also held a car for an
        /// outline point beside its body; 0.7.2 drops that: a player's car tailgating a long car at a red light held it there for good.)
        /// </summary>
        private bool PlayerVehicleAhead(TrafficCar car, SpatialAgent other, ref double obstacle, ref SpatialAgent blocker)
        {
            if (!Outline(other, outline)) return false;
            double forward = Math.Sin(car.Pose.Yaw), along = Math.Cos(car.Pose.Yaw), reach = HalfWidth + PassClearance;
            double offset = car.Avoid + car.LaybyNow;
            foreach (var p in outline)
            {
                double dx = p.X - car.Pose.X, dz = p.Z - car.Pose.Z;
                double front = dx * forward + dz * along;
                if (front < 0 || front >= 19) continue;
                bool inLine = Math.Abs(dx * along - dz * forward) < reach;
                if (!inLine)
                {
                    var lane = PointAhead(car, front, offset);
                    double across = (p.X - lane.X) * Math.Cos(lane.Yaw) - (p.Z - lane.Z) * Math.Sin(lane.Yaw);
                    if (Math.Abs(across) >= reach) continue;
                }
                double g = JsMath.Max(0, front - car.Length / 2);
                if (g < obstacle) { obstacle = g; blocker = other; }
            }
            Lead(car, other, offset, reach, ref obstacle, ref blocker);
            return true;
        }

        /// <summary>
        /// 0.9.0: the player's vehicle under way is also seen where its nose will be <see cref="LeadSeconds"/> on (at most
        /// <see cref="LeadMax"/> m along its heading), so a car brakes for one pulling out from the kerb or cutting in across its way
        /// before the nose is in it, and stops behind it rather than beside it.
        /// </summary>
        public const double LeadSeconds = 1.2, LeadMax = 2.5;

        /// <summary>
        /// The nose of the player's vehicle (corners and middle) swept on by its lead: only points ahead of the car's front bumper
        /// count, so one beside it never holds it (0.7.2), and one going its way ahead only ever leads away from it.
        /// </summary>
        private void Lead(TrafficCar car, SpatialAgent other, double offset, double reach, ref double obstacle, ref SpatialAgent blocker)
        {
            if (!(other.Speed > 0.3)) return;
            double lead = JsMath.Min(LeadMax, other.Speed * LeadSeconds);
            double length = double.IsNaN(other.Length) ? TrafficModel.CarLength : other.Length, half = other.Width / 2;
            double fx = Math.Sin(other.Pose.Yaw), fz = Math.Cos(other.Pose.Yaw), nose = length / 2 + lead;
            double forward = Math.Sin(car.Pose.Yaw), along = Math.Cos(car.Pose.Yaw);
            for (int k = -1; k <= 1; k++)
            {
                double px = other.Pose.X + fx * nose + fz * k * half, pz = other.Pose.Z + fz * nose - fx * k * half;
                double dx = px - car.Pose.X, dz = pz - car.Pose.Z;
                double front = dx * forward + dz * along;
                if (front < car.Length / 2 || front >= 19) continue;
                if (Math.Abs(dx * along - dz * forward) >= reach)
                {
                    var lane = PointAhead(car, front, offset);
                    if (Math.Abs((px - lane.X) * Math.Cos(lane.Yaw) - (pz - lane.Z) * Math.Sin(lane.Yaw)) >= reach) continue;
                }
                double g = front - car.Length / 2;
                if (g < obstacle) { obstacle = g; blocker = other; }
            }
        }

        /// <summary>
        /// 0.7.1: is the player's vehicle (by its outline) where a car of <paramref name="length"/> would stand at
        /// <paramref name="pose"/>, with <see cref="SideTouch"/> to spare? A body that has lost its lane is not put back on it there.
        /// </summary>
        private bool PlayerVehicleAt(TrafficPose pose, double length)
        {
            double fx = Math.Sin(pose.Yaw), fz = Math.Cos(pose.Yaw), half = (double.IsNaN(length) ? TrafficModel.CarLength : length) / 2 + SideTouch;
            foreach (var other in nearby)
            {
                if (!Outline(other, outline)) continue;
                foreach (var p in outline)
                {
                    double dx = p.X - pose.X, dz = p.Z - pose.Z;
                    if (Math.Abs(dx * fx + dz * fz) < half && Math.Abs(dx * fz - dz * fx) < HalfWidth + SideTouch) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The player's vehicle on a lane, by its outline, around <paramref name="s"/>: the bumper gap from a car of
        /// <paramref name="length"/> there to the nearest of it ahead and behind (+Infinity: none), and its speed. Agents come from
        /// <see cref="nearby"/> (the car's surroundings this step).
        /// </summary>
        private void PlayerOnLane(TrafficEdge lane, double s, double length, out double ahead, out double aheadSpeed, out double behind, out double behindSpeed)
        {
            ahead = behind = double.PositiveInfinity;
            aheadSpeed = behindSpeed = 0;
            foreach (var other in nearby)
            {
                if (!Outline(other, outline)) continue;
                double first = double.PositiveInfinity, last = double.NegativeInfinity;
                foreach (var p in outline)
                {
                    var at = TrafficGraph.ProjectArc(lane, p.X, p.Z);
                    if (at.Distance > LaneReach) continue;
                    first = JsMath.Min(first, at.S);
                    last = JsMath.Max(last, at.S);
                }
                if (double.IsInfinity(first)) continue;
                double front = s + length / 2, back = s - length / 2;
                if (first > front) { if (first - front < ahead) { ahead = first - front; aheadSpeed = other.Speed; } }
                else if (last < back) { if (back - last < behind) { behind = back - last; behindSpeed = other.Speed; } }
                else { ahead = 0; aheadSpeed = other.Speed; } // alongside
            }
        }

        /// <summary>
        /// Would a lane change to <paramref name="lane"/> put a car into the player's vehicle, or too close in front of or behind it?
        /// The gaps grow with the closing speed.
        /// </summary>
        private bool PlayerBlocksChange(TrafficCar car, TrafficEdge lane)
        {
            PlayerOnLane(lane, car.S, car.Length, out double ahead, out double aheadSpeed, out double behind, out double behindSpeed);
            if (ahead < ChangeAhead + JsMath.Max(0, car.Speed - aheadSpeed) * ChangeCloseS) return true;
            if (behind < ChangeBehind + JsMath.Max(0, behindSpeed - car.Speed) * ChangeCloseS) return true;
            return false;
        }

        /// <summary>Does the player's vehicle, moving, have its outline in the way of this junction movement (within <see cref="HalfWidth"/> + <see cref="PassClearance"/> of it)?</summary>
        private bool PlayerInJunction(TrafficEdge next)
        {
            if (next == null || next.Length <= 0) return false;
            var mid = TrafficGraph.SampleArc(next, next.Length / 2);
            playerNear.Clear();
            scheduler.Spatial.Query(mid.X, mid.Z, next.Length / 2 + 6, (item, _) => item.Kind == "player-car", playerNear);
            foreach (var other in playerNear)
            {
                if (other.Speed < CrossingSpeed || !Outline(other, outline)) continue;
                foreach (var p in outline)
                {
                    var at = TrafficGraph.ProjectArc(next, p.X, p.Z);
                    // beyond its start: a vehicle queued on the lane behind the line is not in the junction
                    if (at.S > 0.05 && at.Distance < HalfWidth + PassClearance) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Is another traffic car's body inside the junction across this movement? A body follows its lane progress a little behind and
        /// cuts its corners, so one that has just left its connector (no longer a crosser) can still stand in the way of another.
        /// <paramref name="clearing"/>: count only a car that will clear by itself and is not on a connector of <paramref name="next"/>'s
        /// own group (the blockers a held arrow waits for, <see cref="WillClear"/>).
        /// </summary>
        private bool BodyInJunction(TrafficEdge next, TrafficCar car, bool clearing = false)
        {
            if (next == null || next.Length <= 0) return false;
            var mid = TrafficGraph.SampleArc(next, next.Length / 2);
            playerNear.Clear();
            scheduler.Spatial.Query(mid.X, mid.Z, next.Length / 2 + 6, (item, _) => item != car && Ordinary(item), playerNear);
            foreach (var item in playerNear)
            {
                if (!(item is TrafficCar other) || other.Crash == CrashState.None && (other.Edge == car.Edge || other.Edge == next.Id)) continue;
                // (one just out onto this movement's exit lane drives on ahead of it: the queue discharging, not a blocker)
                if (clearing && (!WillClear(other) || other.Edge == next.Outgoing || Network.Edge(other.Edge) is TrafficEdge on && on.IsConnector && on.Group == next.Group)) continue;
                double length = double.IsNaN(other.Length) ? TrafficModel.CarLength : other.Length;
                double fx = Math.Sin(other.Pose.Yaw), fz = Math.Cos(other.Pose.Yaw);
                for (int i = 0; i <= 4; i++)
                {
                    double f = -length / 2 + length * i / 4;
                    for (int k = -1; k <= 1; k++)
                    {
                        double x = other.Pose.X + fx * f + fz * k * HalfWidth, z = other.Pose.Z + fz * f - fx * k * HalfWidth;
                        var at = TrafficGraph.ProjectArc(next, x, z);
                        if (at.S > 0.05 && at.S < next.Length - 0.05 && at.Distance < HalfWidth + BodyClearance) return true;
                    }
                }
            }
            return false;
        }

        /// <summary>The room a car entering a junction wants between its way and another car's body there (m).</summary>
        public const double BodyClearance = 0.3;

        /// <summary>
        /// Signalled junctions: a car still on its lane that took its movement on a green that has ended and can no longer stop
        /// (it is committed and under way) enters as surely as one already inside, so a movement of the new green that crosses it waits.
        /// </summary>
        private bool RunnerCrosses(TrafficIntersection intersection, TrafficCar car, TrafficEdge next, string green)
        {
            foreach (string id in intersection.Incoming)
            {
                if (!laneCars.TryGetValue(id, out var queue) || queue.Count == 0) continue;
                var first = queue[queue.Count - 1];
                if (first == car || first.Committed == null || first.Speed <= 1) continue;
                var turn = Network.Edge(first.Committed);
                if (turn == null || turn.Group == green || turn.Group == next.Group) continue;
                if (turn.Outgoing == next.Outgoing || PathsCross(turn, next)) return true;
            }
            return false;
        }
    }
}
