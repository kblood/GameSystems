using System;
using System.Collections.Generic;
using GameSystems.Traffic;

namespace GameSystems.Police
{
    /// <summary>
    /// The browser traffic system's police lanes (src/systems/traffic/index.js dispatch and approachLane), which the C# traffic port
    /// leaves out: where a unit enters the map, and which lane takes it to a point.
    /// </summary>
    public static class PoliceDispatch
    {
        /// <summary>
        /// index.js dispatch's lane pick: a lane whose middle (0.52 of its length) lies in the window round <paramref name="x"/>,
        /// <paramref name="z"/>, heads towards the target, is open and has no car within 8 m; nearest the ideal distance, then the
        /// one ending closest to the target, a lane straight into the target's lane first. <paramref name="avoid"/> rejects a point
        /// (in view, not loaded). Null when none qualifies.
        /// </summary>
        public static TrafficEdge PickLane(TrafficSystem traffic, double x, double z, DispatchWindow window, Func<double, double, bool> avoid = null)
        {
            var network = traffic.Network;
            var goal = traffic.NearestLane(x, z);
            TrafficEdge best = null;
            double bestScore = double.PositiveInfinity;
            foreach (var lane in network.Lanes)
            {
                if (network.IsClosed(lane.Id)) continue;
                var at = TrafficGraph.SampleArc(lane, lane.Length * 0.52);
                double distance = Dist(at.X, at.Z, x, z);
                if (distance <= window.Min || distance >= window.Max) continue;
                double end = Dist(lane.B.X, lane.B.Z, x, z);
                if (end > distance + 10) continue;
                if (Occupied(traffic, at.X, at.Z, 8)) continue;
                if (avoid != null && avoid(at.X, at.Z)) continue;
                bool direct = false;
                if (goal != null)
                    foreach (var id in lane.Next) { var next = network.Edge(id); if (next != null && next.Outgoing == goal.Id) { direct = true; break; } }
                double score = Math.Abs(distance - window.Ideal) + end * 0.28 - (direct ? 18 : 0);
                if (score < bestScore) { bestScore = score; best = lane; }
            }
            return best;
        }

        /// <summary>Every open lane whose middle lies in the window round the point (patrol spawns pick among these).</summary>
        public static List<TrafficEdge> LanesWithin(TrafficSystem traffic, double x, double z, double min, double max, Func<double, double, bool> avoid = null)
        {
            var list = new List<TrafficEdge>();
            foreach (var lane in traffic.Network.Lanes)
            {
                if (traffic.Network.IsClosed(lane.Id)) continue;
                var at = TrafficGraph.SampleArc(lane, lane.Length * 0.52);
                double distance = Dist(at.X, at.Z, x, z);
                if (distance <= min || distance >= max || Occupied(traffic, at.X, at.Z, 8)) continue;
                if (avoid != null && avoid(at.X, at.Z)) continue;
                list.Add(lane);
            }
            return list;
        }

        /// <summary>
        /// index.js approachLane: of the lanes within <paramref name="slack"/> m of the nearest one to the point, the one the car
        /// reaches soonest (route metres + twice the lane's distance to the point).
        /// </summary>
        public static TrafficEdge ApproachLane(TrafficSystem traffic, TrafficCar car, double x, double z, double? y = null, double slack = 8)
        {
            var network = traffic.Network;
            var near = new List<(TrafficEdge lane, double s, double distance)>();
            double nearest = double.PositiveInfinity;
            foreach (var lane in network.Lanes)
            {
                if (network.IsClosed(lane.Id)) continue;
                var p = TrafficGraph.ProjectArc(lane, x, z, y);
                if (p.Distance > nearest + slack) continue;
                nearest = Math.Min(nearest, p.Distance);
                near.Add((lane, p.S, p.Distance));
            }
            TrafficEdge best = null;
            double bestScore = double.PositiveInfinity, bestDistance = double.PositiveInfinity;
            foreach (var option in near)
            {
                if (option.distance > nearest + slack) continue;
                double score = Metres(network, car, option.lane, option.s) + option.distance * 2;
                if (best == null || score < bestScore || double.IsPositiveInfinity(bestScore) && option.distance < bestDistance)
                {
                    best = option.lane; bestScore = score; bestDistance = option.distance;
                }
            }
            return best;
        }

        /// <summary>dispatchResponse's stop: 5 m short of the point's projection, kept off the lane's ends.</summary>
        public static double StopShort(TrafficEdge lane, double x, double z, double? y = null)
        {
            double s = TrafficGraph.ProjectArc(lane, x, z, y).S;
            return Math.Max(3, Math.Min(lane.Length - 4, s - 5));
        }

        /// <summary>Metres the car drives to reach s on the lane (infinite when it cannot).</summary>
        public static double Metres(TrafficGraph network, TrafficCar car, TrafficEdge lane, double s)
        {
            if (car == null) return 0;
            if (lane.Id == car.Edge) return s >= car.S ? s - car.S : double.PositiveInfinity;
            var route = network.Route(car.Edge, lane.Id);
            if (route == null) return double.PositiveInfinity;
            double sum = s - car.S;
            for (int i = 0; i < route.Count - 1; i++) sum += network.Edge(route[i]).Length;
            return sum;
        }

        internal static bool Occupied(TrafficSystem traffic, double x, double z, double radius)
        {
            foreach (var car in traffic.Cars)
                if (Dist(car.Pose.X, car.Pose.Z, x, z) < radius) return true;
            return false;
        }

        internal static double Dist(double ax, double az, double bx, double bz) { double dx = ax - bx, dz = az - bz; return Math.Sqrt(dx * dx + dz * dz); }
    }
}
