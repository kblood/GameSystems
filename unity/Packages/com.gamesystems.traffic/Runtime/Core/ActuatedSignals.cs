using System;
using System.Collections.Generic;

namespace GameSystems.Traffic
{
    public struct StageTiming
    {
        public double Min, Max, Gap, Clear;
        public StageTiming(double min, double max, double gap, double clear) { Min = min; Max = max; Gap = gap; Clear = clear; }
    }

    /// <summary>
    /// Timings in seconds (actuated.js ACTUATED_TIMING). <c>Main</c>: an arterial meeting a smaller street (recall: it rests green);
    /// <c>Side</c>: that smaller street; <c>Even</c>: neither street outranks (the signal rests on the last green); <c>Left</c>: a protected left, on call.
    /// </summary>
    public sealed class ActuatedTiming
    {
        public StageTiming Main = new StageTiming(9, 22, 2.6, 1.3);
        public StageTiming Side = new StageTiming(5, 11, 2.2, 1.3);
        public StageTiming Even = new StageTiming(6, 14, 2.4, 1.3);
        public StageTiming Left = new StageTiming(3.1, 6, 1.4, 1);
        public static readonly ActuatedTiming Default = new ActuatedTiming();
    }

    /// <summary>The player's car as the detectors see it: position, speed and (when moving) heading.</summary>
    public struct DriverReading
    {
        public double X, Z, Speed;
        public bool HasHeading;
        public double HeadingX, HeadingZ;
    }

    /// <summary>Saved state of every junction controller and the pending pedestrian calls.</summary>
    public sealed class ActuatedSnapshot
    {
        public int V = 1;
        public Dictionary<string, SignalSnapshot> Controllers = new Dictionary<string, SignalSnapshot>();
        public List<string> Pedestrians = new List<string>();
    }

    /// <summary>
    /// Port of OpenCity src/systems/traffic/actuated.js (SIG-1): one <see cref="SignalController"/> per signalled junction, its stages
    /// read off the junction's connectors, detector readings built from the cars on its approaches.
    /// </summary>
    public sealed class ActuatedSignals
    {
        /// <summary>A vehicle this close to its stop line (metres) places a call.</summary>
        public const double CallRange = 70;
        private static readonly string[] Order = { "x", "x:1", "x:-1", "z", "z:1", "z:-1" };
        private static double ExtendRange(double speed) => JsMath.Min(60, JsMath.Max(32, speed * 3.6));

        public sealed class JunctionInfo
        {
            public readonly List<string> Groups = new List<string>();
            public readonly HashSet<string> GroupSet = new HashSet<string>();
            public readonly List<TrafficEdge> Lanes = new List<TrafficEdge>();
            internal readonly HashSet<TrafficEdge> laneSet = new HashSet<TrafficEdge>();
            internal readonly Dictionary<string, SignalReading> readings = new Dictionary<string, SignalReading>();
            internal readonly List<string> readingKeys = new List<string>();
        }

        /// <summary>The signal plan of a junction with these movement groups, whose through street runs along <paramref name="major"/> ("x", "z" or null).</summary>
        public static SignalPlanConfig ActuatedPlan(ICollection<string> groups, string major, ActuatedTiming timing = null, PedestrianConfig pedestrian = null)
        {
            timing ??= ActuatedTiming.Default;
            pedestrian ??= new PedestrianConfig { Walk = 5.5, Clear = 1, Lockout = 26 };
            var plan = new SignalPlanConfig { Rest = major ?? "last", Pedestrian = pedestrian };
            foreach (string id in Order)
            {
                if (!groups.Contains(id)) continue;
                bool left = id.Contains(":");
                string axis = id.Substring(0, 1);
                StageTiming through = left ? timing.Left : major == null ? timing.Even : axis == major ? timing.Main : timing.Side;
                plan.Stages.Add(new SignalStageConfig { Id = id, Green = id, Min = through.Min, Max = through.Max, Gap = through.Gap, Clear = through.Clear, Recall = !left && major != null && axis == major });
            }
            return plan;
        }

        /// <summary>
        /// A green wave along the arterials (actuated.js greenWave): the arterial's stage keeps the green for the first <paramref name="split"/>
        /// of every cycle; each junction's clock is staggered by the time a platoon at <paramref name="speed"/> m/s needs to reach it.
        /// </summary>
        public static Func<TrafficIntersection, SignalPlanConfig, CoordinationConfig> GreenWave(double cycle = 52, double split = 0.62, double speed = 15) =>
            (intersection, plan) => GreenWaveFor(intersection.X, intersection.Z, plan, cycle, split, speed);

        public static CoordinationConfig GreenWaveFor(double x, double z, SignalPlanConfig plan, double cycle = 52, double split = 0.62, double speed = 15)
        {
            string major = plan.Rest ?? "last";
            if (major == "last") return null;
            double along = major == "x" ? x : major == "z" ? z : double.NaN;
            return new CoordinationConfig { Cycle = cycle, Yield = JsMath.Round(cycle * split), Offset = ((-along / speed) % cycle + cycle) % cycle, Stage = major };
        }

        private readonly TrafficGraph network;
        private readonly Func<TrafficIntersection, string> majorOf;
        private readonly ActuatedTiming timing;
        private readonly PedestrianConfig pedestrian;
        private readonly Func<TrafficIntersection, SignalPlanConfig, CoordinationConfig> coordination;
        private readonly SignalControllerOptions options;
        /// <summary>
        /// The length (m) of a junction's crossings walked along an axis ("x" or "z"), for a concurrent walk's clearance (length /
        /// <see cref="ClearanceSpeed"/> + 1 s); null, or a length not above 0: the plan's own clearance.
        /// </summary>
        public Func<TrafficIntersection, string, double> CrossingLength;
        /// <summary>The walking speed the clearance is timed for (m/s).</summary>
        public double ClearanceSpeed = 1.4;
        /// <summary>
        /// Whether the first car of an approach, standing at its line, is kept out of the junction only by a car still inside it across its
        /// way (one stopped in the box for walkers, say): the car, the connector it waits to take. When it is, that car's stage reads
        /// <see cref="SignalReading.Held"/> and keeps its green until the box clears (bounded by <see cref="SignalControllerOptions.HeldMax"/>).
        /// Null: no stage is ever held (the JS kit).
        /// </summary>
        public Func<TrafficIntersection, TrafficCar, TrafficEdge, bool> Held;
        /// <summary>A car counts as waiting at its line for <see cref="Held"/> within this of the lane's end (m), below <see cref="WaitingSpeed"/>.</summary>
        public const double HeldRange = 8;
        public readonly OrderedMap<string, SignalController> Controllers = new OrderedMap<string, SignalController>();
        private readonly HashSet<string> pedestrians = new HashSet<string>();
        public readonly List<TrafficIntersection> Signalled = new List<TrafficIntersection>();
        public readonly OrderedMap<string, JunctionInfo> Info = new OrderedMap<string, JunctionInfo>();

        public ActuatedSignals(TrafficGraph network, Func<TrafficIntersection, string> majorOf, ActuatedTiming timing = null, PedestrianConfig pedestrian = null,
            Func<TrafficIntersection, SignalPlanConfig, CoordinationConfig> coordination = null, SignalControllerOptions options = null)
        {
            this.network = network;
            this.majorOf = majorOf;
            this.timing = timing;
            this.pedestrian = pedestrian;
            this.coordination = coordination;
            this.options = options;
            foreach (var edge in network.ById.Values)
            {
                if (!edge.IsLane) continue;
                foreach (string id in edge.Next)
                {
                    var connector = network.Edge(id);
                    if (connector == null || !connector.IsConnector) continue;
                    if (!Info.TryGetValue(connector.Intersection, out JunctionInfo item)) Info.Set(connector.Intersection, item = new JunctionInfo());
                    if (item.GroupSet.Add(connector.Group)) item.Groups.Add(connector.Group);
                    if (item.laneSet.Add(edge)) item.Lanes.Add(edge);
                }
            }
            foreach (var item in network.Intersections.Values) if (item.Mode == "signal" && Info.ContainsKey(item.Id)) Signalled.Add(item);
        }

        public SignalController ControllerOf(TrafficIntersection intersection)
        {
            if (!Controllers.TryGetValue(intersection.Id, out SignalController controller))
            {
                var walkers = pedestrian;
                if (walkers != null && walkers.Concurrent && CrossingLength != null)
                {
                    walkers = walkers.Clone();
                    double x = CrossingLength(intersection, "x"), z = CrossingLength(intersection, "z");
                    if (x > 0) walkers.ClearX = x / ClearanceSpeed + 1;
                    if (z > 0) walkers.ClearZ = z / ClearanceSpeed + 1;
                }
                var plan = ActuatedPlan(Info.Get(intersection.Id).GroupSet, majorOf(intersection), timing, walkers);
                if (coordination != null)
                {
                    var wave = coordination(intersection, plan);
                    if (wave != null) plan.Coordination = wave;
                }
                controller = new SignalController(plan, options);
                Controllers.Set(intersection.Id, controller);
            }
            return controller;
        }

        private static SignalReading Reading(JunctionInfo item, string group)
        {
            if (!item.readings.TryGetValue(group, out SignalReading reading)) item.readingKeys.Add(group);
            if (reading == null) item.readings[group] = reading = new SignalReading(true, false);
            return reading;
        }

        // Detector readings from the cars on the approach lanes: a car heading for a stage's movement within CallRange calls it, and one in the
        // stage's extension zone (the dilemma zone included) holds its green. A car stopped far from the line (a queue tail) does not extend.
        private Dictionary<string, SignalReading> Sense(TrafficIntersection intersection, JunctionInfo item, OrderedMap<string, List<TrafficCar>> laneCars, DriverReading? player, string green)
        {
            foreach (string key in item.readingKeys) item.readings[key] = null;
            foreach (var lane in item.Lanes)
            {
                if (!laneCars.TryGetValue(lane.Id, out List<TrafficCar> list)) continue;
                foreach (var car in list)
                {
                    if (car.Stationary || car.Role == "roadblock") continue;
                    var turn = network.Edge(car.Route.Count > 1 ? car.Route[1] : null) ?? network.Edge(lane.Next.Count > 0 ? lane.Next[0] : null);
                    double toEnd = lane.Length - car.S;
                    if (toEnd > CallRange || toEnd < -1) continue;
                    string group = turn?.Group;
                    if (group == null) continue;
                    var reading = Reading(item, group);
                    if (!reading.Extend && toEnd < ExtendRange(car.Speed) && (car.Speed > 1 || toEnd < 14)) reading.Extend = true;
                    // the lane's first car (the list runs by S), stopped at its line, that only a car still in the box keeps out; only the
                    // stage green now can be held, so the others are not asked
                    if (Held != null && group == green && !reading.Held && car == list[list.Count - 1] && toEnd < HeldRange && car.Speed < WaitingSpeed && turn.IsConnector
                        && Held(intersection, car, turn)) reading.Held = true;
                }
            }
            if (player.HasValue) SenseDriver(item, player.Value);
            return item.readings;
        }

        // The car the player drives is not an ambient car, so the detector reads it from its pose: it calls and extends the stage of the lane it
        // is on, by the straight connector (or the right-turn or first one when the lane has none), the same way an ambient car heading on does.
        // Nobody knows which way the player will turn, so a car of his that waits at the line (as a stop-line detector in a shared lane does)
        // also calls the stage of every other movement of his lane: a protected left that no ambient car wanted otherwise never came.
        private void SenseDriver(JunctionInfo item, DriverReading player)
        {
            TrafficEdge bestLane = null;
            double bestToEnd = 0, bestDistance = 0;
            foreach (var lane in item.Lanes)
            {
                var at = TrafficGraph.ProjectArc(lane, player.X, player.Z);
                double toEnd = lane.Length - at.S;
                if (at.Distance > 2.8 || toEnd > CallRange || toEnd < -1 || (bestLane != null && at.Distance >= bestDistance)) continue;
                if (player.Speed > 1.5 && player.HasHeading && player.HeadingX * Math.Sin(at.Yaw) + player.HeadingZ * Math.Cos(at.Yaw) < 0.5) continue;
                bestLane = lane; bestToEnd = toEnd; bestDistance = at.Distance;
            }
            if (bestLane == null) return;
            var turns = new List<TrafficEdge>();
            foreach (string id in bestLane.Next) { var edge = network.Edge(id); if (edge != null && edge.IsConnector) turns.Add(edge); }
            var chosen = turns.Find(edge => edge.Turn == "straight") ?? turns.Find(edge => edge.Turn == "right") ?? (turns.Count > 0 ? turns[0] : null);
            string group = chosen?.Group;
            if (group == null) return;
            var reading = Reading(item, group);
            if (!reading.Extend && bestToEnd < ExtendRange(player.Speed) && (player.Speed > 1 || bestToEnd < 14)) reading.Extend = true;
            if (player.Speed > WaitingSpeed || bestToEnd > WaitingRange) return;
            foreach (var turn in turns) if (turn.Group != null && turn.Group != group) Reading(item, turn.Group);
        }

        /// <summary>The player's car waits at the line below this speed (m/s) and within this of the lane's end (m).</summary>
        public const double WaitingSpeed = 1, WaitingRange = 14;

        /// <summary>Run the junctions within <paramref name="range"/> of the observer up to <paramref name="now"/> (and any far one a car waits at).</summary>
        public void Update(double now, double observerX, double observerZ, double range, OrderedMap<string, List<TrafficCar>> laneCars, DriverReading? player = null)
        {
            foreach (var intersection in Signalled)
            {
                string id = intersection.Id;
                var info = Info.Get(id);
                if (Math.Abs(intersection.X - observerX) > range || Math.Abs(intersection.Z - observerZ) > range)
                {
                    bool waiting = false;
                    foreach (var lane in info.Lanes) if (laneCars.TryGetValue(lane.Id, out var list) && list.Count > 0) { waiting = true; break; }
                    if (!waiting) continue;
                }
                var controller = ControllerOf(intersection);
                var readings = Sense(intersection, info, laneCars, player, controller.GreenGroup);
                bool both = pedestrians.Remove(id), x = pedestrians.Remove(id + "|x"), z = pedestrians.Remove(id + "|z");
                controller.Advance(now, readings, both || x, both || z);
            }
        }

        public SignalState Phase(TrafficIntersection intersection, double now)
        {
            var controller = ControllerOf(intersection);
            if (controller.Tick == 0 || controller.Tick * controller.Step < now - 0.45) controller.Advance(now);
            return controller.Phase();
        }

        public double? SinceGreen(TrafficIntersection intersection, string group, double now) => ControllerOf(intersection).SinceGreen(group, now);

        public void CallPedestrian(string id) => pedestrians.Add(id);

        /// <summary>A walker's press at junction <paramref name="id"/> for the crossings walked along <paramref name="axis"/> ("x" or "z").</summary>
        public void CallPedestrian(string id, string axis) => pedestrians.Add(axis == "x" || axis == "z" ? id + "|" + axis : id);

        public ActuatedSnapshot Snapshot()
        {
            var saved = new ActuatedSnapshot();
            foreach (var pair in Controllers.Pairs) saved.Controllers[pair.Key] = pair.Value.Snapshot();
            saved.Pedestrians.AddRange(pedestrians);
            saved.Pedestrians.Sort(string.CompareOrdinal);
            return saved;
        }

        public void Restore(ActuatedSnapshot saved)
        {
            Controllers.Clear();
            pedestrians.Clear();
            foreach (string id in saved.Pedestrians ?? new List<string>()) pedestrians.Add(id);
            foreach (var pair in saved.Controllers ?? new Dictionary<string, SignalSnapshot>())
            {
                if (network.Intersections.TryGetValue(pair.Key, out TrafficIntersection intersection) && Info.ContainsKey(pair.Key)) ControllerOf(intersection).Restore(pair.Value);
            }
        }
    }
}
