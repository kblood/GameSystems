using System;

namespace GameSystems.Traffic
{
    /// <summary>What a traffic car's indicators show: nothing, one side, or both (hazard lights).</summary>
    public enum TurnSignal { None, Left, Right, Hazard }

    /// <summary>
    /// 0.11.0: when a traffic car blinks, read off its state each frame. It needs no memory of its own, so a host can ask it for
    /// any car it draws, at any rate.
    /// <list type="bullet">
    /// <item>Hazards: a car parked for good on the road (<see cref="TrafficCar.Abandoning"/>), or a civilian held for over a minute
    /// (a dead engine, a breakdown: the host's long <see cref="TrafficSystem.Halt"/>).</item>
    /// <item>A turn: the next connector on its route that turns (by its label, else by the way its line bends), once it lies within
    /// <see cref="Reach"/> of the car, and while the car is on it. A U-turn shows left.</item>
    /// <item>Pulling out: a car off its lane's line by more than <see cref="PullOutOffset"/> (pulled up at the kerb, spawned there,
    /// back from a lay-by) shows the side its line is on, until it is back on it.</item>
    /// <item>A pass round a standing obstacle shows the side it steps out to.</item>
    /// </list>
    /// Police with a siren, a pursuit, a fleeing criminal and a car steered off its lane show nothing. The lane graph's frame:
    /// yaw = atan2(dx, dz), a + yaw change is a left turn, and a car's lateral offset is + to the right of its lane (the kerb).
    /// </summary>
    public static class TurnSignals
    {
        /// <summary>A car further than this (m) off its lane's line signals back towards it.</summary>
        public const double PullOutOffset = 0.9;
        /// <summary>A civilian held for longer than this (s) shows its hazard lights.</summary>
        public const double HazardHold = 60;
        /// <summary>A connector whose line turns by more than this (rad) counts as a turn when it has no label.</summary>
        public const double TurnAngle = 0.5;

        /// <summary>How far ahead (m) a car starts to signal its next turn at <paramref name="speed"/> (m/s): 30 m standing, 55 m at 18 m/s.</summary>
        public static double Reach(double speed) => Math.Max(30, Math.Min(55, 10 + 2.5 * Math.Max(0, speed)));

        /// <summary>The side a connector turns to (None: straight on, or not a connector).</summary>
        public static TurnSignal TurnOf(TrafficEdge edge)
        {
            if (edge == null || !edge.IsConnector) return TurnSignal.None;
            if (edge.Raw.UTurn) return TurnSignal.Left;
            switch (edge.Turn)
            {
                case "left": return TurnSignal.Left;
                case "right": return TurnSignal.Right;
                case "straight": return TurnSignal.None;
            }
            if (edge.Segments.Count == 0) return TurnSignal.None;
            double from = edge.Segments[0].Yaw, to = edge.Segments[edge.Segments.Count - 1].Yaw;
            double bend = Math.Atan2(Math.Sin(to - from), Math.Cos(to - from));
            return bend > TurnAngle ? TurnSignal.Left : bend < -TurnAngle ? TurnSignal.Right : TurnSignal.None;
        }

        /// <summary>
        /// The next turn on <paramref name="car"/>'s route within <paramref name="reach"/> m (the connector it is on counts, at 0 m),
        /// and how far ahead it starts.
        /// </summary>
        public static TurnSignal NextTurn(TrafficSystem traffic, TrafficCar car, double reach, out double metres)
        {
            metres = double.PositiveInfinity;
            if (traffic == null || car == null) return TurnSignal.None;
            var edge = traffic.Network.Edge(car.Edge);
            if (edge == null) return TurnSignal.None;
            var turn = TurnOf(edge);
            if (turn != TurnSignal.None) { metres = 0; return turn; }
            double ahead = Math.Max(0, edge.Length - car.S);
            var route = car.Route;
            if (route == null) return TurnSignal.None;
            int start = route.Count > 0 && route[0] == car.Edge ? 1 : 0;
            for (int i = start; i < route.Count && ahead <= reach; i++)
            {
                var next = traffic.Network.Edge(route[i]);
                if (next == null) break;
                turn = TurnOf(next);
                if (turn != TurnSignal.None) { metres = ahead; return turn; }
                ahead += next.Length;
            }
            return TurnSignal.None;
        }

        /// <summary>How far (m) the car stands off its lane's line at its place along it: + right (the kerb side), - left.</summary>
        public static double LaneOffset(TrafficSystem traffic, TrafficCar car)
        {
            var edge = traffic?.Network.Edge(car?.Edge);
            if (edge == null || edge.Segments.Count == 0) return 0;
            var p = TrafficGraph.SampleArc(edge, car.S);
            return (car.Pose.X - p.X) * -Math.Cos(p.Yaw) + (car.Pose.Z - p.Z) * Math.Sin(p.Yaw);
        }

        /// <summary>What <paramref name="car"/>'s indicators show now.</summary>
        public static TurnSignal Of(TrafficSystem traffic, TrafficCar car) => Of(traffic, car, traffic?.Now ?? 0);

        /// <summary>What <paramref name="car"/>'s indicators show at <paramref name="now"/> (the traffic system's clock).</summary>
        public static TurnSignal Of(TrafficSystem traffic, TrafficCar car, double now)
        {
            if (traffic == null || car == null) return TurnSignal.None;
            if (car.Siren || car.Pursuit != null || car.Criminal != null || car.Steered) return TurnSignal.None;
            if (car.Abandoning) return TurnSignal.Hazard;
            if (car.Role == "civilian" && car.HaltUntil - now > HazardHold) return TurnSignal.Hazard;
            if (car.Pass != null) return car.Pass.Side < 0 ? TurnSignal.Left : TurnSignal.Right;
            var edge = traffic.Network.Edge(car.Edge);
            if (edge == null) return TurnSignal.None;
            if (edge.IsLane)
            {
                double offset = LaneOffset(traffic, car);
                if (offset > PullOutOffset) return TurnSignal.Left;
                if (offset < -PullOutOffset) return TurnSignal.Right;
            }
            return NextTurn(traffic, car, Reach(car.Speed), out _);
        }
    }
}
