using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameSystems.Traffic
{
    /// <summary>Per-tier traffic budget (index.js TRAFFIC_QUALITY): car cap, bodies, spawn ring, draw distance, rates per band, lane changes.</summary>
    public sealed class TrafficQualityConfig
    {
        public int Cars, Bodies;
        public double Inner, Outer, Draw;
        public double[] Hz;
        public bool Change;

        private static readonly TrafficQualityConfig high = new TrafficQualityConfig { Cars = 26, Bodies = 5, Inner = 28, Outer = 130, Draw = 128, Hz = new double[] { 20, 12, 4 }, Change = true };
        private static readonly TrafficQualityConfig medium = new TrafficQualityConfig { Cars = 18, Bodies = 3, Inner = 26, Outer = 108, Draw = 106, Hz = new double[] { 15, 9, 3 }, Change = true };
        private static readonly TrafficQualityConfig low = new TrafficQualityConfig { Cars = 10, Bodies = 2, Inner = 22, Outer = 80, Draw = 78, Hz = new double[] { 10, 6, 2 }, Change = false };
        private static readonly TrafficQualityConfig minimal = new TrafficQualityConfig { Cars = 6, Bodies = 0, Inner = 19, Outer = 56, Draw = 54, Hz = new double[] { 7, 4, 2 }, Change = false };

        public static TrafficQualityConfig For(Quality quality) =>
            quality == Quality.High ? high : quality == Quality.Medium ? medium : quality == Quality.Low ? low : minimal;
    }

    /// <summary>The SIG-1 actuated signal options (index.js `signals`).</summary>
    public sealed class ActuatedOptions
    {
        public ActuatedTiming Timing;
        public PedestrianConfig Pedestrian;
        public Func<TrafficIntersection, SignalPlanConfig, CoordinationConfig> Coordination;
        public SignalControllerOptions Controller;
        /// <summary>The length of a junction's crossings walked along "x" or "z" (m), for a concurrent walk's clearance (ActuatedSignals.CrossingLength).</summary>
        public Func<TrafficIntersection, string, double> CrossingLength;
    }

    public sealed class TrafficSystemOptions
    {
        public LaneGraph Graph;
        public SimulationScheduler Scheduler;
        public double ParallelSpacing;
        public Func<LaneEdge, double[]> LaneOffsets;
        /// <summary>Uniform random numbers in [0, 1) (the JS `random`); seed it for a deterministic run.</summary>
        public Func<double> Random;
        public TrafficAdapter Adapter;
        /// <summary>The real-scale junction rules (R7-7a): grouped signal entries, actuated signals, stop / yield conflict sets.</summary>
        public bool GroupedJunctions;
        /// <summary>Share of spawns per road class, e.g. arterial 1, collector 0.6, local 0.3 (R7-7a classWeights).</summary>
        public Dictionary<string, double> ClassWeights;
        /// <summary>"actuated" (SIG-1) or "fixed" (the R7-7a time plans); only with grouped junctions.</summary>
        public string SignalControl = "actuated";
        public ActuatedOptions Signals;
        /// <summary>Let cars whose paths do not meet share a stop or yield junction; null: on with actuated signals.</summary>
        public bool? UnsignalledGroups;
        /// <summary>
        /// Kinematic bicycle bodies (TrafficSystem.Bicycle.cs): a drawn car's pose is integrated from its speed, a bounded steering angle and
        /// steer rate, and bounded braking, chasing its lane by pure pursuit, so it never moves sideways; people in the lane are braked for
        /// and only passed by steering round at low speed where there is room. Off: the JS port's lane poses (the goldens).
        /// </summary>
        public bool Bicycle;
        /// <summary>
        /// Permitted (permissive) lefts: at a signal, a left-turner first at its line may also turn on its axis's through green, as at
        /// a real junction, when nothing in the box crosses its way, its exit has room, no walker is on its crossing and no car (the
        /// player's vehicle included) comes on the opposite approach within <see cref="TrafficSystem.PermittedGap"/>. The protected arrow
        /// stays as it is. Off: lefts turn only on their arrow (the JS kit and its goldens).
        /// </summary>
        public bool PermittedLefts;
    }

    /// <summary>Spawn options (index.js create): role, speed (null: a random share of the limit), goal lane, explicit route and id, paint, lateral offset.</summary>
    public sealed class SpawnOptions
    {
        public string Role = "civilian", Goal, Id, ModelId;
        public double? Speed, Paint;
        public List<string> Route;
        public double Lateral, YawOffset;
        public bool CloseLane;
        /// <summary>0.11.0: the car stands at the kerb (<see cref="Lateral"/> off its line): it keeps the offset while <see cref="Halt"/> holds it, so it pulls out once it goes.</summary>
        public bool HoldOffset;
    }

    public sealed class TrafficStats
    {
        public int Active, Physical, Spawned, Despawned, Entries, Completed, Recoveries, LaneChanges;
        public RoutingStats Routing;
        public OrderedMap<string, int> Throughput;
    }

    /// <summary>
    /// Port of OpenCity src/systems/traffic/index.js createTrafficSystem: ambient cars spawned in a ring around the observer, driven along
    /// the lane graph with IDM, MOBIL lane changes, signals (fixed-time or actuated), stop and yield gap acceptance and the junction conflict
    /// rules; near cars can carry physics bodies through the adapter. Runs as the scheduler task "traffic".
    /// Not ported (the browser build's police and crime layer, see the package README): dispatch, dispatchResponse, releaseResponse,
    /// the intercept planners (PIT / box), carjack and telemetry. <see cref="TrafficCar.Intercept"/> and the response / pursuit / criminal
    /// fields keep their effect on driving.
    /// </summary>
    public sealed partial class TrafficSystem
    {
        private const double LongLane = 110;
        private const double NearBand = 58;

        public readonly TrafficGraph Network;
        private readonly SimulationScheduler scheduler;
        private readonly Func<double> random;
        private readonly TrafficAdapter adapter;
        private readonly bool groupedJunctions, unsignalledGroups;
        private readonly Dictionary<string, double> classWeights;
        private readonly Dictionary<string, string> corridors = new Dictionary<string, string>();
        private readonly OrderedMap<string, TrafficCar> cars = new OrderedMap<string, TrafficCar>();
        private readonly OrderedMap<string, List<TrafficCar>> laneCars = new OrderedMap<string, List<TrafficCar>>();
        private readonly Dictionary<string, TrafficCar> crossing = new Dictionary<string, TrafficCar>();
        private readonly Dictionary<string, TrafficCar> waits = new Dictionary<string, TrafficCar>();
        // R7-7a: every car inside a junction, so a signal admits cars of its own group instead of one at a time.
        private readonly Dictionary<string, List<TrafficCar>> crossers = new Dictionary<string, List<TrafficCar>>();
        private readonly OrderedMap<string, int> throughput = new OrderedMap<string, int>();
        private readonly Dictionary<string, bool> crossCache = new Dictionary<string, bool>();
        private readonly ActuatedSignals actuated;
        private readonly Action unregister;
        private Quality quality = Quality.Medium;
        private int sequence, spawned, despawned, entries, completed, recoveries, changes;
        private double now, spawnAt, pullOutAt = 65;
        private bool bootstrapped;
        private double observerX, observerZ;
        // R7-7a-2: where the observer is heading (smoothed from its own movement), so a spawn can leave the road ahead of a moving player free.
        private bool hasHeading;
        private double headingX, headingZ;
        private double? watchedAt;
        // SIG-1: after the player takes a car, the road ahead of it stays free of fresh spawns for a while (see ClearAhead).
        private bool hasKeepClear;
        private double keepX, keepZ, keepFx, keepFz, keepUntil;
        private readonly List<SpatialAgent> nearby = new List<SpatialAgent>();

        private static double Dist(double ax, double az, double bx, double bz) => JsMath.Hypot(ax - bx, az - bz);
        private double FromObserver(TrafficPose p) => JsMath.Hypot(p.X - observerX, p.Z - observerZ);
        private static double WrapAngle(double angle) => Math.Atan2(Math.Sin(angle), Math.Cos(angle));
        // Distance from the stop line to a waiting car's centre.
        private static double StopMargin(TrafficCar car) => car.Length * 0.5 + 0.55;
        private static double Span(SpatialAgent a, SpatialAgent b) => TrafficModel.Span(a.Length, b.Length);
        private static bool Ordinary(SpatialAgent item) => item.Kind == "traffic";
        private static bool Reckless(TrafficCar car) => (car.Criminal != null && car.Criminal.Reckless) || (car.Pursuit != null && car.Pursuit.Reckless);

        public TrafficSystem(TrafficSystemOptions options)
        {
            scheduler = options.Scheduler ?? throw new ArgumentNullException(nameof(options.Scheduler));
            random = options.Random ?? new Random().NextDouble;
            adapter = options.Adapter ?? new TrafficAdapter();
            groupedJunctions = options.GroupedJunctions;
            classWeights = options.ClassWeights;
            unsignalledGroups = options.UnsignalledGroups ?? options.SignalControl == "actuated";
            bicycle = options.Bicycle;
            permittedLefts = options.PermittedLefts;
            Network = new TrafficGraph(options.Graph, new TrafficGraphOptions { ParallelSpacing = options.ParallelSpacing, LaneOffsets = options.LaneOffsets });
            var intersectionOf = new Dictionary<string, string>();
            foreach (var node in options.Graph.Nodes) intersectionOf[node.Id] = node.Intersection;
            foreach (var lane in Network.Lanes)
            {
                intersectionOf.TryGetValue(lane.From, out string a);
                intersectionOf.TryGetValue(lane.To, out string b);
                var pair = new List<string> { a, b };
                JsMath.StableSort(pair, CompareSortDefault);
                corridors[lane.Id] = (pair[0] ?? "") + "/" + (pair[1] ?? "");
            }
            if (groupedJunctions && options.SignalControl == "actuated")
            {
                actuated = new ActuatedSignals(Network, MajorOf, options.Signals?.Timing, options.Signals?.Pedestrian, options.Signals?.Coordination, options.Signals?.Controller);
                actuated.CrossingLength = options.Signals?.CrossingLength;
                // a car stopped in the box (for walkers at its exit, in bicycle mode) must not spend the short protected arrow of the
                // left-turner waiting at its line for it: that one would wait a whole cycle more (a through stage is long enough as it is)
                // Only a blocker that will clear counts (not a car left standing, a roadblock, a wreck being abandoned, a halted or
                // steered car), and never a car of the arrow's own group: the queue discharging into the junction is the arrow at work.
                if (bicycle) actuated.Held = (intersection, car, next) => next.Group != null && next.Group.IndexOf(':') >= 0 &&
                    (BodyInJunction(next, car, true) || CrosserIn(intersection, car, next, true));
            }
            unregister = scheduler.Register("traffic", (context, _) => context.Active ? TrafficQualityConfig.For(quality).Hz[0] : 0, Update);
        }

        // Array.prototype.sort without a comparator: undefined last, everything else in UTF-16 order.
        private static int CompareSortDefault(string a, string b)
        {
            if (a == null) return b == null ? 0 : 1;
            if (b == null) return -1;
            return string.CompareOrdinal(a, b);
        }

        // ---- cars --------------------------------------------------------------------------------------------------------------------

        private void UpdatePose(TrafficCar car)
        {
            car.Pose = TrafficGraph.SampleArc(Network.Edge(car.Edge), car.S);
            double lateral = car.Lateral + car.Avoid + car.LaybyNow;
            if (JsMath.Truthy(lateral))
            {
                car.Pose.X -= Math.Cos(car.Pose.Yaw) * lateral;
                car.Pose.Z += Math.Sin(car.Pose.Yaw) * lateral;
            }
            if (JsMath.Truthy(car.YawOffset)) car.Pose.Yaw += car.YawOffset;
        }

        private void Index(TrafficCar car) => scheduler.Spatial.Set(car.Id, car.Pose.X, car.Pose.Z, car);

        private TrafficCar Create(TrafficEdge lane, double s, SpawnOptions o = null)
        {
            o = o ?? new SpawnOptions();
            string id = o.Id;
            if (string.IsNullOrEmpty(id))
            {
                do { id = "traffic-" + (++sequence).ToString(CultureInfo.InvariantCulture); } while (!adapter.IdAvailable(id) || cars.ContainsKey(id));
            }
            if (cars.ContainsKey(id) || Network.IsClosed(lane.Id)) return null;
            var car = new TrafficCar { Id = id, Role = o.Role, Edge = lane.Id, District = lane.District, S = s };
            car.Speed = o.Speed ?? lane.SpeedLimit * (0.28 + random() * 0.25);
            car.Pace = 0.82 + random() * 0.22;
            car.Paint = o.Paint ?? random();
            car.Passenger = o.Role == "civilian" && random() < 0.23;
            car.Route = o.Route ?? new List<string> { lane.Id };
            car.Goal = o.Goal;
            car.PathVersion = Network.Version;
            car.Last = now; car.Due = now;
            car.Lateral = o.Lateral; car.YawOffset = o.YawOffset; car.CloseLane = o.CloseLane; car.HoldOffset = o.HoldOffset;
            if (!string.IsNullOrEmpty(o.ModelId)) car.ModelId = o.ModelId;
            var profile = adapter.Profile(car) ?? TrafficProfile.Default;
            car.Length = profile.Length; car.Idm = profile.Idm; car.Wheelbase = profile.Wheelbase; car.MaxSteer = profile.MaxSteer;
            car.Lookahead = profile.Lookahead; car.Politeness = profile.Politeness; car.Pace *= profile.PaceScale;
            UpdatePose(car);
            Index(car);
            cars.Set(id, car);
            if (o.Role == "roadblock")
            {
                car.Speed = 0; car.Stationary = true; car.Obstacle = true;
                if (o.CloseLane) Network.SetClosed(car.Edge);
            }
            else if (o.Route == null) RequestRoute(car, o.Goal);
            spawned++;
            adapter.Emit("traffic:spawned", car);
            return car;
        }

        private void RemoveCar(TrafficCar car, string reason)
        {
            scheduler.Paths.Cancel(car.Id);
            scheduler.Spatial.Remove(car.Id);
            cars.Delete(car.Id);
            if (car.CloseLane) Network.SetClosed(car.Edge, false);
            if (car.Physics != PhysicsTier.None) adapter.Detach(car, reason);
            if (car.Proxy) adapter.Proxy(car, false);
            despawned++;
            adapter.Emit("traffic:despawned", car, reason);
        }

        private string Destination(TrafficCar car)
        {
            var edge = Network.Edge(car.Edge);
            if (car.EscapeUntil > now)
            {
                TrafficEdge best = Network.Lanes[0];
                for (int i = 1; i < Network.Lanes.Count; i++)
                {
                    var lane = Network.Lanes[i];
                    if (Dist(observerX, observerZ, lane.B.X, lane.B.Z) > Dist(observerX, observerZ, best.B.X, best.B.Z)) best = lane;
                }
                return best.Id;
            }
            var next = new List<TrafficEdge>();
            foreach (string id in edge.Next)
            {
                var item = Network.Edge(id);
                if (!Network.IsClosed(item.Id) && (item.IsLane || !Network.IsClosed(item.Next[0]))) next.Add(item);
            }
            if (next.Count > 0 && random() < 0.58)
            {
                int index = (int)Math.Floor(JsMath.Pow(random(), 1.4) * next.Count);
                JsMath.StableSort(next, (a, b) => (a.Turn != "straight" ? 1 : 0) - (b.Turn != "straight" ? 1 : 0));
                var target = next[index];
                return target.IsLane ? target.Id : target.Next[0];
            }
            int pick = (int)Math.Floor(random() * Network.Lanes.Count);
            return pick < Network.Lanes.Count ? Network.Lanes[pick].Id : null;
        }

        private void RequestRoute(TrafficCar car, string target = null)
        {
            string from = car.Edge;
            string to = target != from ? (!string.IsNullOrEmpty(target) ? target : Destination(car)) : Destination(car);
            if (string.IsNullOrEmpty(to) || to == from) return;
            int version = Network.Version;
            scheduler.Paths.Request(car.Id, () => Network.Route(from, to), path =>
            {
                if (!cars.ContainsKey(car.Id) || car.Edge != from || version != Network.Version) return;
                if (path != null && path.Count > 1)
                {
                    car.Route = path;
                    adapter.OnRoute(car.Id, from, to);
                }
                car.PathVersion = version;
            }, car.Role == "police" || car.Response != null ? 3 : 1);
        }

        private TrafficEdge NextEdge(TrafficCar car)
        {
            string id = car.Route.Count > 1 ? car.Route[1] : null;
            if (!string.IsNullOrEmpty(id) && !Network.IsClosed(id)) return Network.Edge(id);
            return null;
        }

        private string ArterialAxis(TrafficIntersection intersection)
        {
            var axes = new List<string>();
            foreach (string id in intersection.Incoming)
            {
                var edge = Network.Edge(id);
                if (edge != null && edge.Class == "arterial" && !axes.Contains(edge.Axis)) axes.Add(edge.Axis);
            }
            return axes.Count == 1 ? axes[0] : null;
        }

        /// <summary>The fixed-time plan of an intersection: null on the legacy profile (its one plan), else the plan that favours the arterial through it.</summary>
        public FixedPlan PlanOf(TrafficIntersection intersection)
        {
            if (!groupedJunctions) return null;
            if (!intersection.planKnown) { intersection.plan = FixedSignals.RealPlan(ArterialAxis(intersection)); intersection.planKnown = true; }
            return intersection.plan;
        }

        private string MajorOf(TrafficIntersection intersection)
        {
            if (!intersection.majorKnown) { intersection.major = ArterialAxis(intersection); intersection.majorKnown = true; }
            return intersection.major;
        }

        private SignalState SignalNow(TrafficIntersection intersection)
        {
            if (actuated != null) return actuated.Phase(intersection, now);
            var plan = PlanOf(intersection);
            var phase = FixedSignals.SignalPhase(now, FixedSignals.SignalOffset(intersection.X, intersection.Z, plan), plan);
            return new SignalState { Green = phase.Green, Pedestrian = phase.Pedestrian, Remaining = phase.Remaining };
        }

        private bool PathsCross(TrafficEdge a, TrafficEdge b)
        {
            string key = a.Id + "|" + b.Id;
            if (crossCache.TryGetValue(key, out bool hit)) return hit;
            hit = EdgesCross(a, b);
            crossCache[key] = hit;
            return hit;
        }

        /// <summary>Do two edges' polylines intersect anywhere (index.js pathsCross, touching ends included)?</summary>
        public static bool EdgesCross(TrafficEdge a, TrafficEdge b)
        {
            foreach (var p in a.Segments)
            {
                foreach (var q in b.Segments)
                {
                    double d = (p.B.X - p.A.X) * (q.B.Z - q.A.Z) - (p.B.Z - p.A.Z) * (q.B.X - q.A.X);
                    if (Math.Abs(d) < 1e-9) continue;
                    double t = ((q.A.X - p.A.X) * (q.B.Z - q.A.Z) - (q.A.Z - p.A.Z) * (q.B.X - q.A.X)) / d;
                    double u = ((q.A.X - p.A.X) * (p.B.Z - p.A.Z) - (q.A.Z - p.A.Z) * (p.B.X - p.A.X)) / d;
                    if (t >= 0 && t <= 1 && u >= 0 && u <= 1) return true;
                }
            }
            return false;
        }

        private void AddCrosser(string id, TrafficCar car)
        {
            if (!crossers.TryGetValue(id, out var list)) crossers[id] = new List<TrafficCar> { car };
            else if (!list.Contains(car)) list.Add(car);
        }

        private void DropCrosser(string id, TrafficCar car)
        {
            if (crossers.TryGetValue(id, out var list)) list.Remove(car);
        }

        /// <summary>
        /// Is a car on a connector of signalled junction <paramref name="intersection"/> in the way of <paramref name="car"/> entering by
        /// <paramref name="next"/>: one bound for the same exit, or one left over from another group whose path crosses it.
        /// <paramref name="clearing"/>: count only a car that will clear the box by itself and is not of <paramref name="next"/>'s own
        /// group (<see cref="WillClear"/>), the blockers a held arrow waits for.
        /// </summary>
        private bool CrosserIn(TrafficIntersection intersection, TrafficCar car, TrafficEdge next, bool clearing = false)
        {
            if (!crossers.TryGetValue(intersection.Id, out var list)) return false;
            foreach (var other in list)
            {
                if (other == car) continue;
                var edge = Network.Edge(other.Edge);
                if (clearing && (edge.Group == next.Group || !WillClear(other))) continue;
                if (edge.Outgoing == next.Outgoing) return true;
                // a car left over from the previous phase only holds back those whose paths cross its own
                if (edge.Group != next.Group && PathsCross(edge, next)) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a car standing in a junction can be expected to drive out of it by itself: not one left standing (stationary, a
        /// roadblock), a wreck being abandoned, one halted in place, one stopped for a police response or one steered to a goal off its
        /// lane. A protected arrow is only held (<see cref="ActuatedSignals.Held"/>) for blockers that will clear.
        /// </summary>
        private bool WillClear(TrafficCar other) =>
            !other.Stationary && other.Role != "roadblock" && !other.Abandoning && !other.Steered && other.HaltUntil <= now && other.Response == null;

        /// <summary>Is another car in the junction in a way that stops <paramref name="car"/> entering by <paramref name="next"/>?</summary>
        private bool JunctionBusy(TrafficIntersection intersection, TrafficCar car, TrafficEdge next)
        {
            // the player's vehicle moving through the junction across this movement, by its outline
            if (PlayerInJunction(next)) return true;
            // and any car's body still in there across it (one just out of its connector, a body behind its lane progress)
            if (bicycle && BodyInJunction(next, car)) return true;
            if (groupedJunctions && intersection.Mode == "signal")
            {
                // one still on its lane that runs the end of its green crosses as surely as one inside
                if (bicycle && RunnerCrosses(intersection, car, next, SignalNow(intersection).Green)) return true;
                return CrosserIn(intersection, car, next);
            }
            // SIG-1: cars whose paths do not meet may be inside a real-scale stop or yield junction together; the turn order is unchanged.
            if (groupedJunctions && unsignalledGroups)
            {
                if (!crossers.TryGetValue(intersection.Id, out var list)) return false;
                foreach (var other in list)
                {
                    if (other == car) continue;
                    var edge = Network.Edge(other.Edge);
                    if (edge.Outgoing == next.Outgoing || PathsCross(edge, next)) return true;
                }
                return false;
            }
            return crossing.TryGetValue(intersection.Id, out TrafficCar inside) && inside != car;
        }

        private void RebuildLanes()
        {
            laneCars.Clear();
            crossing.Clear();
            crossers.Clear();
            waits.Clear();
            foreach (var car in cars.Values)
            {
                var edge = Network.Edge(car.Edge);
                // R7-7a-2: a bus laid over in its layby has left the travel lane
                if (Math.Abs(car.LaybyNow) > 1.8 && edge.IsLane) continue;
                if (!laneCars.TryGetValue(car.Edge, out var list)) laneCars.Set(car.Edge, list = new List<TrafficCar>());
                list.Add(car);
                if (edge.IsConnector) { crossing[edge.Intersection] = car; AddCrosser(edge.Intersection, car); }
            }
            foreach (var list in laneCars.Values) JsMath.StableSort(list, (a, b) => JsMath.SortSign(a.S - b.S));
            // SIG-1: the car a stop or yield junction waits for is the first at the line of its own lane.
            foreach (var list in laneCars.Values)
            {
                var car = list[list.Count - 1];
                if (car.Waited == null || string.IsNullOrEmpty(car.Gate)) continue;
                waits.TryGetValue(car.Gate, out TrafficCar first);
                if (first == null || car.Waited < first.Waited || (car.Waited == first.Waited && string.CompareOrdinal(car.Id, first.Id) < 0)) waits[car.Gate] = car;
            }
        }

        private void Neighbors(string edge, double s, TrafficCar self, out TrafficCar leader, out TrafficCar follower)
        {
            leader = null; follower = null;
            if (!laneCars.TryGetValue(edge, out var list)) return;
            foreach (var car in list)
            {
                if (car == self || car.Edge != edge) continue;
                if (car.S >= s && (leader == null || car.S < leader.S)) leader = car;
                if (car.S <= s && (follower == null || car.S > follower.S)) follower = car;
            }
        }

        private struct Gap { public double Value, Speed; }

        private Gap Clearance(TrafficCar car, TrafficEdge lane, double s)
        {
            Neighbors(lane.Id, s, car, out TrafficCar leader, out _);
            if (leader != null) return new Gap { Value = leader.S - s - Span(car, leader), Speed = leader.Speed };
            return new Gap { Value = double.PositiveInfinity, Speed = car.Speed };
        }

        private bool RoadAhead(TrafficCar car, TrafficEdge edge, TrafficEdge next)
        {
            double remaining = edge.Length - car.S;
            if (next == null) return false;
            if (!edge.IsLane || next.IsLane) return true;
            var intersection = Network.Intersections.Get(next.Intersection);
            if (remaining > 21) return true;
            if (JunctionBusy(intersection, car, next)) return false;
            string outgoing = next.Next[0];
            TrafficCar first = laneCars.TryGetValue(outgoing, out var queue) && queue.Count > 0 ? queue[0] : null;
            if (Network.IsClosed(outgoing) || (first != null ? first.S - Span(car, first) : double.PositiveInfinity) < 2.5) return false;
            if (adapter.Crossing(intersection.Id, next)) return false;
            if (intersection.Mode == "signal")
            {
                var phase = SignalNow(intersection);
                // 0.11.1: a left on its axis's through green, when nothing comes the other way (see PermittedLefts)
                bool permitted = phase.Green != next.Group && PermittedLeftApplies(next, phase.Green) && PermittedLeftClear(intersection, car, edge, next) == null;
                // A car that committed on green but then stopped at the line waits for the next green.
                if (phase.Green == next.Group || permitted) car.GreenAt = now;
                // R7-2: the exemption lasts only as long as the green it was committed on (the clearance interval).
                return phase.Green == next.Group || permitted || (car.Committed == next.Id && car.Speed > 1 && now - car.GreenAt < 0.9) || Reckless(car) ||
                    // bicycle bodies brake within a bound: one that can no longer stop at the line goes on, as a driver does at the amber's end
                    bicycle && car.Committed == next.Id && now - car.GreenAt < 3 && car.Speed * car.Speed / (2 * MaxBrake) > remaining - StopMargin(car);
            }
            // Fleeing suspects and police in pursuit do not wait their turn at a stop sign either.
            if (Reckless(car)) return true;
            if (car.Waited == null || car.Gate != intersection.Id)
            {
                car.Waited = now;
                car.Gate = intersection.Id;
            }
            waits.TryGetValue(intersection.Id, out TrafficCar firstWaiting);
            double approaching = double.PositiveInfinity;
            if (next.Turn == "left" && now - car.Waited.Value < 4)
            {
                foreach (var candidate in cars.Values)
                {
                    if (candidate == car || candidate.Speed < 0.8) continue;
                    var entry = Network.Edge(candidate.Edge);
                    var after = Network.Edge(candidate.Route.Count > 1 ? candidate.Route[1] : null);
                    if (entry.IsLane && after != null && after.Intersection == intersection.Id)
                        approaching = JsMath.Min(approaching, (entry.Length - candidate.S) / candidate.Speed);
                }
            }
            // R7-7a: a car that has been waved on keeps its turn until it is through.
            if (groupedJunctions && car.Granted == intersection.Id) return true;
            bool accepted = FixedSignals.GapAccepted(next.Turn, false, firstWaiting == null || firstWaiting == car,
                car.StoppedAt == null ? 0 : now - car.StoppedAt.Value, approaching, intersection.Mode == "stop");
            if (accepted && groupedJunctions) car.Granted = intersection.Id;
            return accepted;
        }

        /// <summary>The gap a permitted left wants (s): no car on the opposite approach reaches its stop line sooner at its speed.</summary>
        public const double PermittedGap = 4.5;
        /// <summary>A car on the opposite approach this near its stop line (m) and moving counts as coming whatever its speed.</summary>
        public const double PermittedNear = 8;
        /// <summary>How far up the opposite approach a permitted left looks for cars (m).</summary>
        private const double PermittedLook = 80;

        /// <summary>Whether <see cref="TrafficSystemOptions.PermittedLefts"/> is on.</summary>
        public bool PermittedLefts => permittedLefts;
        private readonly bool permittedLefts;

        /// <summary>
        /// Whether movement <paramref name="next"/> is a left that may turn permitted on <paramref name="green"/>: permitted lefts are on,
        /// it is a left of a protected-left group "axis:s", and the green is that axis's through group.
        /// </summary>
        private bool PermittedLeftApplies(TrafficEdge next, string green) =>
            permittedLefts && green != null && next.Turn == "left" && next.Group != null && SignalFaces.IsLeftOf(next.Group, green, out _);

        /// <summary>
        /// What keeps a left-turner from turning permitted now, once <see cref="PermittedLeftApplies"/> holds and its box, exit and
        /// crossing are clear (the road-ahead checks before it): "queue" when it is not the first car of its lane (it waits behind that one),
        /// "oncoming" when a car on the opposite approach of the axis (one going straight or right, or an opposing left whose way meets
        /// its own), or the player's vehicle there, reaches its stop line within <see cref="PermittedGap"/>, or is moving within
        /// <see cref="PermittedNear"/> of it; null when it may turn. A car already turning (granted, under way and at its line) keeps going:
        /// the cars it crosses see it as a runner, then as a crosser.
        /// </summary>
        private string PermittedLeftClear(TrafficIntersection intersection, TrafficCar car, TrafficEdge edge, TrafficEdge next)
        {
            if (!laneCars.TryGetValue(edge.Id, out var own) || own.Count == 0 || own[own.Count - 1] != car) return "queue";
            if (car.Granted == intersection.Id && car.Committed == next.Id && car.Speed > 1) return null;
            double ax = edge.B.X - edge.A.X, az = edge.B.Z - edge.A.Z, norm = JsMath.Hypot(ax, az);
            if (!(norm > 1e-6)) return null;
            ax /= norm; az /= norm;
            string axis = next.Group.Substring(0, next.Group.IndexOf(':'));
            // the player's vehicles moving near the junction, looked up once
            playerNear.Clear();
            scheduler.Spatial.Query(intersection.X, intersection.Z, PermittedLook + 20, (item, _) => item.Kind == "player-car" && item.Speed > 0.3, playerNear);
            foreach (string id in intersection.Incoming)
            {
                var lane = Network.Edge(id);
                if (lane == null || lane == edge || !lane.IsLane) continue;
                double bx = lane.B.X - lane.A.X, bz = lane.B.Z - lane.A.Z, bn = JsMath.Hypot(bx, bz);
                // the opposite approach: its lanes run the other way along the axis
                if (!(bn > 1e-6) || (ax * bx + az * bz) / bn > -0.5) continue;
                if (PlayerComing(lane)) return "oncoming";
                if (!laneCars.TryGetValue(id, out var queue)) continue;
                for (int i = queue.Count - 1; i >= 0; i--)
                {
                    var other = queue[i];
                    double toEnd = lane.Length - other.S;
                    if (toEnd > PermittedLook) break;
                    if (other.Stationary || other.Role == "roadblock") continue;
                    var turn = Network.Edge(other.Route.Count > 1 ? other.Route[1] : null);
                    if (turn != null && turn.IsConnector && turn.Intersection == intersection.Id && turn.Group != axis)
                    {
                        // an opposing left: only one whose way meets this one's; of two standing at their lines the lower id turns first
                        if (turn.Group == next.Group || !(turn.Outgoing == next.Outgoing || PathsCross(turn, next))) continue;
                        if (i == queue.Count - 1 && toEnd < PermittedNear && other.Speed <= 0.3 && string.CompareOrdinal(other.Id, car.Id) < 0) return "oncoming";
                    }
                    if (other.Speed > 0.3 && (toEnd < PermittedNear || toEnd / other.Speed < PermittedGap)) return "oncoming";
                }
            }
            if (car.Committed == next.Id) car.Granted = intersection.Id;
            return null;
        }

        /// <summary>
        /// Is one of the player's vehicles in <see cref="playerNear"/> on approach lane <paramref name="lane"/>, heading along it and
        /// moving, within <see cref="PermittedNear"/> of its stop line or <see cref="PermittedGap"/> from it at its speed? (A permitted
        /// left waits for it as for any oncoming car.)
        /// </summary>
        private bool PlayerComing(TrafficEdge lane)
        {
            foreach (var player in playerNear)
            {
                var at = TrafficGraph.ProjectArc(lane, player.Pose.X, player.Pose.Z);
                double toEnd = lane.Length - at.S;
                if (at.Distance > LaneReach + 1 || toEnd < -1 || toEnd > PermittedLook) continue;
                if (Math.Sin(player.Pose.Yaw) * Math.Sin(at.Yaw) + Math.Cos(player.Pose.Yaw) * Math.Cos(at.Yaw) < 0.5) continue;
                if (toEnd < PermittedNear || toEnd / player.Speed < PermittedGap) return true;
            }
            return false;
        }

        private void Advance(TrafficCar car, TrafficEdge edge, TrafficEdge next)
        {
            if (next == null) return;
            car.S = JsMath.Max(0, car.S - edge.Length);
            car.Edge = next.Id;
            car.Route.RemoveAt(0);
            car.Waited = null;
            car.StoppedAt = null;
            car.Committed = null;
            car.Granted = null;
            car.Gate = null;
            if (next.IsConnector)
            {
                entries++;
                crossing[next.Intersection] = car;
                AddCrosser(next.Intersection, car);
            }
            if (edge.IsConnector)
            {
                completed++;
                throughput.Set(edge.Intersection, (throughput.TryGetValue(edge.Intersection, out int n) ? n : 0) + 1);
                if (crossing.TryGetValue(edge.Intersection, out TrafficCar inside) && inside == car) crossing.Remove(edge.Intersection);
                DropCrosser(edge.Intersection, car);
            }
        }

        private TrafficEdge LaneChange(TrafficCar car, TrafficEdge edge, double pole, bool playerBlocked, bool yieldToPolice)
        {
            if (!TrafficQualityConfig.For(quality).Change || now < car.ChangeAt || !edge.IsLane || edge.Length - car.S < 13 || car.Role == "roadblock") return null;
            foreach (string id in edge.Neighbors)
            {
                if (Network.IsClosed(id)) continue;
                var lane = Network.Edge(id);
                Neighbors(id, car.S, car, out _, out TrafficCar follower);
                Neighbors(edge.Id, car.S, car, out TrafficCar leader, out TrafficCar oldFollower);
                var candidate = Clearance(car, lane, car.S);
                // the player's vehicle: never into it or just in front of it, and it is the vehicle ahead where it is nearer than the leader
                if (PlayerBlocksChange(car, lane)) continue;
                PlayerOnLane(lane, car.S, car.Length, out double mineAhead, out double mineSpeed, out _, out _);
                if (mineAhead < candidate.Value) { candidate.Value = mineAhead; candidate.Speed = mineSpeed; }
                double leaderGap = leader != null ? leader.S - car.S - Span(car, leader) : double.PositiveInfinity;
                double? leaderSpeed = leader?.Speed;
                PlayerOnLane(edge, car.S, car.Length, out double ownAhead, out double ownSpeed, out _, out _);
                if (ownAhead < leaderGap) { leaderGap = ownAhead; leaderSpeed = ownSpeed; }
                double before = TrafficModel.IdmAcceleration(car.Speed, pole, leaderGap, leaderSpeed, car.Idm);
                double after = TrafficModel.IdmAcceleration(car.Speed, pole, candidate.Value, candidate.Speed, car.Idm);
                if (candidate.Value < 2.2 || (follower != null && car.S - follower.S < Span(car, follower) + 2.3)) continue;
                double followerTarget = follower != null ? lane.SpeedLimit * follower.Pace : 0;
                double oldTarget = oldFollower != null ? edge.SpeedLimit * oldFollower.Pace : 0;
                double signedBias = yieldToPolice ? (lane.Index > edge.Index ? 1.5 : -1.5) : 0;
                var input = MobilInput.Create(before, after);
                input.Bias = signedBias + (playerBlocked ? 2 : 0);
                input.Politeness = car.Politeness;
                input.NewFollowerAfter = follower != null ? TrafficModel.IdmAcceleration(follower.Speed, followerTarget, car.S - follower.S - Span(car, follower), car.Speed, follower.Idm) : 0;
                input.NewFollowerBefore = follower != null ? TrafficModel.IdmAcceleration(follower.Speed, followerTarget, candidate.Value + car.S - follower.S, candidate.Speed, follower.Idm) : 0;
                input.OldFollowerBefore = oldFollower != null ? TrafficModel.IdmAcceleration(oldFollower.Speed, oldTarget, car.S - oldFollower.S - Span(car, oldFollower), car.Speed, oldFollower.Idm) : 0;
                input.OldFollowerAfter = oldFollower != null ? TrafficModel.IdmAcceleration(oldFollower.Speed, oldTarget,
                    leader != null ? leader.S - oldFollower.S - Span(oldFollower, leader) : double.PositiveInfinity, leader?.Speed, oldFollower.Idm) : 0;
                if (!TrafficModel.MobilLaneChange(input)) continue;
                var beforePose = TrafficGraph.SampleArc(edge, car.S);
                var afterPose = TrafficGraph.SampleArc(lane, car.S);
                car.Lateral = (afterPose.X - beforePose.X) * Math.Cos(afterPose.Yaw) - (afterPose.Z - beforePose.Z) * Math.Sin(afterPose.Yaw);
                if (bicycle && car.Body) car.Lateral = 0; // the body stays where it is and steers over to the new lane
                string destination = car.Route[car.Route.Count - 1];
                car.Edge = lane.Id;
                string third = car.Route.Count > 2 ? car.Route[2] : null;
                TrafficEdge equivalent = null;
                foreach (string key in lane.Next) { var turn = Network.Edge(key); if (turn.Outgoing == third) { equivalent = turn; break; } }
                if (equivalent != null)
                {
                    var route = new List<string> { lane.Id, equivalent.Id };
                    for (int i = 2; i < car.Route.Count; i++) route.Add(car.Route[i]);
                    car.Route = route;
                }
                else car.Route = new List<string> { lane.Id };
                car.ChangeAt = now + 4;
                scheduler.Paths.Cancel(car.Id);
                if (equivalent == null) RequestRoute(car, car.Goal ?? destination);
                changes++;
                return lane;
            }
            return null;
        }

        private TrafficEdge CurrentPhysics(TrafficCar car, TrafficEdge edge, TrafficEdge next)
        {
            var reading = adapter.Read(car);
            if (reading == null) return edge;
            car.Pose = reading.Value.Pose;
            car.Speed = JsMath.Max(0, reading.Value.Speed);
            var projection = TrafficGraph.ProjectArc(edge, car.Pose);
            car.S = projection.S;
            if (next != null && projection.S >= edge.Length - 1.15 && TrafficGraph.ProjectArc(next, car.Pose).S > 0.10)
            {
                Advance(car, edge, next);
                car.S = TrafficGraph.ProjectArc(next, car.Pose).S;
                return next;
            }
            return edge;
        }

        private void Steer(TrafficCar car, TrafficEdge edge, TrafficEdge next, double acceleration, double cap, bool permitted)
        {
            double length = JsMath.Min(8 + car.Lookahead - 2.5, car.Lookahead + car.Speed * 0.55);
            double approach = car.S + length;
            var target = TrafficGraph.SampleArc(edge, approach);
            if (next != null && permitted && approach > edge.Length) target = TrafficGraph.SampleArc(next, approach - edge.Length);
            if (JsMath.Truthy(car.Avoid))
            {
                target.X -= Math.Cos(target.Yaw) * car.Avoid;
                target.Z += Math.Sin(target.Yaw) * car.Avoid;
            }
            double rate = Math.Abs(WrapAngle(target.Yaw - car.Pose.Yaw));
            bool lateralBrake = rate > 0.7 && car.Speed > 3.2;
            double desired = JsMath.Max(0, JsMath.Min(cap, car.Speed + acceleration * 0.48));
            double error = desired - car.Speed;
            bool stopped = desired < 0.45 && car.Speed < 0.46;
            adapter.Control(car, new TrafficControls
            {
                Gear = 1, Throttle = lateralBrake || stopped ? 0 : JsMath.Min(1, JsMath.Max(0, error * 0.42 + 0.08)),
                Brake = stopped ? 1 : JsMath.Min(1, JsMath.Max(lateralBrake ? 0.32 : 0, -error * 0.41)),
                Steer = TrafficModel.PursuitSteering(car.Pose.X, car.Pose.Z, car.Pose.Yaw, target.X, target.Z, car.Wheelbase, car.MaxSteer), Handbrake = stopped,
            });
        }

        /// <summary>The controls that bring a car to an intercept goal (intercept.js interceptControls).</summary>
        public static TrafficControls InterceptControls(TrafficCar car, InterceptGoal goal)
        {
            double error = goal.Speed - car.Speed;
            return new TrafficControls
            {
                Gear = 1, Throttle = error > 0 ? JsMath.Min(1, 0.12 + error * 0.5) : 0, Brake = error < 0 ? JsMath.Min(1, -error * 0.45) : 0,
                Steer = TrafficModel.PursuitSteering(car.Pose.X, car.Pose.Z, car.Pose.Yaw, goal.X, goal.Z, car.Wheelbase, car.MaxSteer), Handbrake = false,
            };
        }

        private void Drive(TrafficCar car, double dt)
        {
            if (car.Stationary) return;
            // 0.10.1: a pass is for a body-less car on its own (TrafficSystem.Pass.cs)
            if (car.Physics != PhysicsTier.None && (car.Pass != null || car.PassWait != null)) DropPass(car);
            if (car.Physics == PhysicsTier.None && car.Intercept != null)
            {
                // a steered car (TrafficSystem.Steered.cs): driven to its goal off the lane while it has one
                var steer = car.Intercept(car);
                if (steer.HasValue) { if (car.Pass != null) DropPass(car); Steered(car, steer.Value, dt); return; }
            }
            // 0.10.0: round something that stands for good in its lane (TrafficSystem.Pass.cs)
            if (car.Pass != null && car.Physics == PhysicsTier.None && Passing(car, dt)) return;
            if (car.Steered) Reseat(car);
            var edge = Network.Edge(car.Edge);
            var next = NextEdge(car);
            var config = TrafficQualityConfig.For(quality);
            if (car.Physics != PhysicsTier.None)
            {
                edge = CurrentPhysics(car, edge, next);
                next = NextEdge(car);
                if (adapter.Held(car)) { Index(car); return; }
                if (car.Abandoning)
                {
                    adapter.Control(car, TrafficControls.Park);
                    if (adapter.Stopped(car) ?? Math.Abs(car.Speed) <= 0.5) RemoveCar(car, "abandon");
                    else Index(car);
                    return;
                }
                if (adapter.Recover(car, now))
                {
                    adapter.Control(car, TrafficControls.Park);
                    Index(car);
                    return;
                }
                // A police unit carrying out a physical stop is steered to a goal instead of along its lane.
                var goal = car.Intercept?.Invoke(car);
                if (goal.HasValue)
                {
                    adapter.Control(car, InterceptControls(car, goal.Value));
                    Index(car);
                    return;
                }
            }
            if (car.PathVersion != Network.Version)
            {
                bool blocked = false;
                for (int i = 1; i < car.Route.Count; i++) if (Network.IsClosed(car.Route[i])) { blocked = true; break; }
                if (blocked)
                {
                    car.Route.RemoveRange(1, car.Route.Count - 1);
                    scheduler.Paths.Cancel(car.Id);
                }
                car.PathVersion = Network.Version;
            }
            if (next == null || (!string.IsNullOrEmpty(car.Goal) && car.Route[car.Route.Count - 1] != car.Goal)) RequestRoute(car, car.Goal);
            next = NextEdge(car);
            nearby.Clear();
            scheduler.Spatial.Query(car.Pose.X, car.Pose.Z, 29, (item, _) => item != car, nearby);
            double forward = Math.Sin(car.Pose.Yaw), along = Math.Cos(car.Pose.Yaw);
            double obstacle = double.PositiveInfinity, avoid = 0;
            bool siren = false, playerBlocked = false, avoiding = false;
            SpatialAgent blocker = null;
            if (bicycle && car.Body) Scan(car, edge, config, ref obstacle, ref playerBlocked, ref avoid, ref avoiding, ref blocker);
            foreach (var other in nearby)
            {
                if ((other.Role == "police" && !other.Stationary || other.Siren) && car.Role == "civilian") siren = true;
                if (bicycle && car.Body) continue;
                if (bicycle && PassingInLane(car, edge, other, ref obstacle, ref blocker)) continue;
                if (!other.Obstacle && other.Kind != "pedestrian") continue;
                var at = other.Pose;
                if (Math.Abs((at.HasY ? at.Y : 0) - (car.Pose.HasY ? car.Pose.Y : 0)) > 2.6) continue;
                if (PlayerVehicleAhead(car, other, ref obstacle, ref blocker)) continue;
                double dx = at.X - car.Pose.X, dz = at.Z - car.Pose.Z;
                double front = dx * forward + dz * along;
                double signedSide = dx * along - dz * forward;
                double side = Math.Abs(signedSide);
                if (front < 0 || front >= 19 || side > (other.Kind == "pedestrian" ? 1.15 : 2.05)) continue;
                double gapTo = JsMath.Max(0, front - (other.Kind == "pedestrian" || other.Kind == "player" ? car.Length / 2 + 0.325 : Span(car, other)));
                if (gapTo < obstacle) blocker = other;
                obstacle = JsMath.Min(obstacle, gapTo);
                if (other.Kind == "player" && gapTo < 12)
                {
                    playerBlocked = true;
                    if (config.Change && edge.IsLane && edge.Length - car.S > 10) avoid = signedSide >= 0 ? 0.72 : -0.72;
                }
            }
            car.Avoid = car.Avoid + (avoid - car.Avoid) * JsMath.Min(1, dt * 5);
            // 0.10.1: the car ahead in its lane waits to pass and wants room behind it to turn out in (Standoff: it backs off for it)
            if (bicycle && car.Physics == PhysicsTier.None && edge.IsLane)
            {
                Neighbors(edge.Id, car.S, car, out TrafficCar leader, out _);
                if (leader != null && WantsRoomNow(leader))
                {
                    double g = JsMath.Max(0, leader.S - car.S - Span(car, leader));
                    if (g < obstacle) { obstacle = g; blocker = leader; }
                }
            }
            bool standoff = Standoff(car, blocker, obstacle);
            PassCheck(car, edge, blocker, obstacle);
            // 0.10.0: it stops with room to turn out round something that stands for good in its lane
            if (bicycle && car.Physics == PhysicsTier.None && StandsBack(car, edge, blocker)) obstacle = JsMath.Max(0, obstacle - PassRoom + car.Idm.MinGap);
            double held = car.StandoffSince == null ? 0 : now - car.StandoffSince.Value;
            // head on, or across its lane: it will not drive round this one where it stands
            bool facing = standoff && Math.Cos(blocker.Pose.Yaw - car.Pose.Yaw) < 0.5;
            // 0.9.0: so it gives way (backs off, then holds) to one face to face with it, and to one that pulls out (or cuts in) beside it
            // 0.10.1: and to one ahead waiting to pass that wants room behind it to turn out in
            bool makeRoom = standoff && blocker is TrafficCar waiter && WantsRoomNow(waiter);
            bool giveWay = facing || makeRoom || standoff && Alongside(car);
            if (playerBlocked && now >= car.HonkAt)
            {
                car.HonkAt = now + 3 + random() * 2;
                adapter.Emit("traffic:honk", car);
            }
            double pace = car.Pursuit != null ? car.Pursuit.Pace : car.Role == "police" ? 1.12 : car.Criminal != null ? car.Criminal.Pace : car.EscapeUntil > now ? 1.14 : car.Pace;
            double target = edge.SpeedLimit * pace * (siren ? 0.53 : 1);
            if (avoiding) target = JsMath.Min(target, AvoidSpeed);
            var changed = car.Response != null && car.Response.Edge == edge.Id ? null : LaneChange(car, edge, target, playerBlocked || standoff && held > StandoffHonk, siren);
            if (changed != null)
            {
                edge = changed;
                next = NextEdge(car);
            }
            if (car.Speed < 0.48 && edge.Length - car.S < StopMargin(car) + 3) { if (car.StoppedAt == null) car.StoppedAt = now; }
            else car.StoppedAt = null;
            bool permit = RoadAhead(car, edge, next);
            var ahead = Clearance(car, edge, car.S);
            if (car.Role == "civilian" && quality != Quality.Minimal && permit && edge.IsLane &&
                edge.Length - car.S > 14 && car.Speed < 3 && ahead.Speed < 1.4 && ahead.Value < 7)
            {
                if (car.QueuedSince == null) car.QueuedSince = now;
                if (now - car.QueuedSince.Value > 4 && now >= car.HonkAt)
                {
                    car.HonkAt = now + 24;
                    adapter.Emit("traffic:honk", car);
                }
            }
            else car.QueuedSince = null;
            var gap = ahead.Value <= obstacle ? ahead : new Gap { Value = obstacle, Speed = 0 };
            if (next != null && permit)
            {
                double limit = next.SpeedLimit * pace;
                if (edge.Length - car.S < 13) target = JsMath.Min(target, Math.Sqrt(limit * limit + 2 * 1.1 * (edge.Length - car.S)));
                if (edge.IsLane && edge.Length - car.S < StopMargin(car) + 1.8) car.Committed = next.Id;
                TrafficCar beyond = laneCars.TryGetValue(next.Id, out var queue) && queue.Count > 0 ? queue[0] : null;
                if (beyond != null && edge.Length - car.S + beyond.S - Span(car, beyond) < gap.Value)
                {
                    gap.Value = edge.Length - car.S + beyond.S - Span(car, beyond);
                    gap.Speed = beyond.Speed;
                }
            }
            if (standoff && held > StandoffRelease && edge.IsLane)
            {
                // A player's vehicle that may never move does not keep this car's turn at the junction: the others go on in turn.
                car.Waited = null; car.Granted = null; car.Committed = null; car.Gate = null;
            }
            if (standoff && held > StandoffHonk && (facing || permit && !Waiting(edge, next, car.S + obstacle, ahead.Value - obstacle)) && now >= car.HonkAt)
            {
                car.HonkAt = now + 3 + random() * 2;
                adapter.Emit("traffic:honk", car);
            }
            double stop = edge.Length - car.S - StopMargin(car);
            if (!permit && stop < gap.Value)
            {
                gap.Value = stop;
                gap.Speed = 0;
            }
            // A halted car (boxed in by police, or held for an ambient crime) brakes to a stop in place.
            if (car.Response != null && car.Response.Edge == edge.Id)
            {
                double gapToScene = JsMath.Max(.5, car.Response.S - car.S + car.Idm.MinGap);
                if (gapToScene < gap.Value) { gap.Value = gapToScene; gap.Speed = 0; }
            }
            // T1 transit: a bus (or any car given a stopAt) halts at a point on its lane and holds there until the game clears it.
            if (car.StopAt != null && car.StopAt.Edge == edge.Id)
            {
                double gapToStop = JsMath.Max(.3, car.StopAt.S - car.S + 0.4);
                if (gapToStop < gap.Value) { gap.Value = gapToStop; gap.Speed = 0; }
                car.StopAt.Reached = car.Speed < 0.35 && car.StopAt.S - car.S < 2.4;
            }
            // halted, or giving way to the player's vehicle (once backed off, until it goes): it does not creep up on it
            if (car.HaltUntil > now || giveWay && held > StandoffRelease || car.BackedOff || car.BackLeft > 0)
            {
                gap.Value = JsMath.Min(gap.Value, JsMath.Max(0.5, car.Speed * car.Speed / 9));
                gap.Speed = 0;
            }
            double acceleration = TrafficModel.IdmAcceleration(car.Speed, target, gap.Value, gap.Speed, car.Idm);
            double cap = Math.Sqrt(JsMath.Max(0, 2 * (car.Idm.Braking + 0.4) * (gap.Value - 0.65) + gap.Speed * gap.Speed));
            if (car.Physics != PhysicsTier.None)
            {
                Steer(car, edge, next, acceleration, JsMath.Min(target, cap), permit);
            }
            else
            {
                // after a short wait it backs off a little, where there is room behind, so the player can get by
                if (giveWay && !car.BackedOff && held > StandoffBack) { car.BackLeft = BackDistance; car.BackedOff = true; }
                // 0.10.1: from a passing car face to face with it, again until it stands PassYield m off (room for it to finish its pass)
                else if (giveWay && car.BackedOff && car.BackLeft <= 0 && (makeRoom || obstacle < 0.3 && blocker is TrafficCar passing && passing.Pass != null)) car.BackLeft = BackDistance;
                if (car.BackLeft > 0 && Reverse(car, dt)) { Index(car); return; }
                double speed = JsMath.Max(0, JsMath.Min(target, cap, car.Speed + acceleration * dt));
                double before = car.Speed;
                if (bicycle) speed = JsMath.Max(speed, before - MaxBrake * dt);
                car.Braking = speed < car.Speed - 0.18 * dt || speed < 0.4 && target < 0.4;
                car.Speed = speed;
                double step = JsMath.Max(0, JsMath.Min(car.Speed * dt, gap.Value - 0.3));
                // the bounded brake cannot stop it in the gap left (something stepped out right in front): it stops at the gap regardless
                if (bicycle && dt > 0 && step < car.Speed * dt - 1e-9) { if (car.Speed - step / dt > 1) hardStops++; car.Speed = step / dt; }
                if (bicycle && dt > 0) car.Accel = (car.Speed - before) / dt;
                car.S += step;
                if (permit && car.S >= edge.Length) Advance(car, edge, next);
                // 0.11.0: a car put at the kerb (HoldOffset) keeps its sideways offset while halted, and pulls out once it goes
                if (!(car.HoldOffset && car.HaltUntil > now)) car.Lateral *= Math.Exp(-3.2 * dt);
                if (car.Layby != null || JsMath.Truthy(car.LaybyNow))
                {
                    car.LaybyNow = car.LaybyNow + ((car.Layby ?? 0) - car.LaybyNow) * JsMath.Min(1, dt * 1.6);
                    if (Math.Abs(car.LaybyNow) < 0.02 && !JsMath.Truthy(car.Layby ?? 0)) car.LaybyNow = 0;
                }
                if (bicycle && driveBand != SimulationBand.Far) StepBody(car, dt, step);
                else { UpdatePose(car); car.Body = false; car.Steer = 0; car.Curvature = 0; }
            }
            Index(car);

            // Red-light queues are normal. Only recover a route or a chassis that has remained stuck despite an open path, or a vehicle blocking an intersection.
            bool jammed = car.Role != "bus" && car.Speed < 0.35 && (edge.IsConnector || permit && gap.Value < 6 || next == null);
            if (!jammed) car.Stuck = null;
            else
            {
                if (car.Stuck == null) car.Stuck = now;
                if (now - car.Stuck.Value > 13 && car.Criminal == null && now >= car.HeldUntil &&
                    (edge.IsConnector || adapter.Visible(car.Pose) != true))
                {
                    recoveries++;
                    RemoveCar(car, "gridlock");
                }
            }
        }

        // R7-7a-2: a real-profile spawn is skipped on a lane that already has a queue, near a signal's stop line, and on a lane running the
        // player's way within 160 m ahead of a moving player: either would only add to the line a player meets at the next signal.
        private bool SpawnBlocked(TrafficEdge lane, double s, TrafficPose pose, double distance)
        {
            if (lane.Length - s < 28)
            {
                var next = Network.Edge(lane.Next.Count > 0 ? lane.Next[0] : null);
                if (next != null && next.Intersection != null && Network.Intersections.TryGetValue(next.Intersection, out var junction) && junction.Mode == "signal") return true;
            }
            if (laneCars.TryGetValue(lane.Id, out var list))
            {
                foreach (var car in list) if (car.S > s && car.S - s < 90 && car.Speed < 1.5) return true;
            }
            if (hasKeepClear && now < keepUntil && distance < 170)
            {
                var ahead = TrafficGraph.SampleArc(lane, JsMath.Min(lane.Length, s + 4));
                double dx = ahead.X - pose.X, dz = ahead.Z - pose.Z, run = JsMath.Hypot(dx, dz);
                if (!JsMath.Truthy(run)) run = 1;
                double toX = pose.X - keepX, toZ = pose.Z - keepZ, along = toX * keepFx + toZ * keepFz;
                if ((dx * keepFx + dz * keepFz) / run > 0.6 && along > -6 && Math.Abs(toX * keepFz - toZ * keepFx) < 30) return true;
            }
            if (hasHeading && distance < 160)
            {
                var ahead = TrafficGraph.SampleArc(lane, JsMath.Min(lane.Length, s + 4));
                double dx = ahead.X - pose.X, dz = ahead.Z - pose.Z, run = JsMath.Hypot(dx, dz);
                if (!JsMath.Truthy(run)) run = 1;
                double toX = pose.X - observerX, toZ = pose.Z - observerZ;
                if ((dx * headingX + dz * headingZ) / run > 0.6 && (toX * headingX + toZ * headingZ) / (JsMath.Truthy(distance) ? distance : 1) > 0.7) return true;
            }
            return false;
        }

        private sealed class SpawnOption { public TrafficEdge Lane; public double S; public TrafficPose Pose; public string Key; public double Order; }

        private void Populate(TrafficQualityConfig config, double density)
        {
            int cap = (int)JsMath.Max(1, JsMath.Round(config.Cars * density));
            var civilians = new List<TrafficCar>();
            foreach (var car in cars.Values) if (car.Role == "civilian") civilians.Add(car);
            JsMath.StableSort(civilians, (a, b) => JsMath.SortSign(FromObserver(b.Pose) - FromObserver(a.Pose)));
            int live = civilians.Count;
            foreach (var car in civilians)
            {
                double distance = FromObserver(car.Pose);
                if (car.Abandoning || adapter.Held(car) || now < car.HeldUntil) continue;
                if (distance > config.Outer + 30 || (live > cap && (adapter.Visible(car.Pose) != true || distance > config.Draw)))
                {
                    RemoveCar(car, "density");
                    live--;
                }
            }
            if (live >= cap) return;
            if (config.Change && now >= pullOutAt)
            {
                bool? pulledOut = adapter.PullOut(observerX, observerZ);
                if (pulledOut.HasValue)
                {
                    pullOutAt = now + (pulledOut.Value ? 80 : 8);
                    if (pulledOut.Value) return;
                }
            }
            var options = new List<SpawnOption>();
            var counts = new Dictionary<string, int>();
            foreach (var car in civilians)
            {
                if (!cars.ContainsKey(car.Id) || FromObserver(car.Pose) > config.Draw) continue;
                var lane = Network.Edge(car.Edge);
                if (!lane.IsLane) continue;
                string key = corridors[lane.Id];
                counts[key] = (counts.TryGetValue(key, out int n) ? n : 0) + 1;
            }
            foreach (var lane in Network.Lanes)
            {
                if (Network.IsClosed(lane.Id)) continue;
                double s = lane.Length * (0.25 + 0.5 * random());
                // R7-2: aim a long real-profile link's sample at the spawn ring.
                if (lane.Length > LongLane)
                {
                    double along = TrafficGraph.ProjectArc(lane, observerX, observerZ).S;
                    double reach = (config.Inner + config.Outer) / 2 * (0.7 + 0.6 * random());
                    s = JsMath.Min(lane.Length, JsMath.Max(0, along + (random() < 0.5 ? -reach : reach)));
                }
                var pose = TrafficGraph.SampleArc(lane, s);
                double distance = FromObserver(pose);
                if (distance < config.Inner || distance > config.Outer) continue;
                if (groupedJunctions && SpawnBlocked(lane, s, pose, distance)) continue;
                if (adapter.Loaded(pose) == false) continue;
                bool visible = adapter.Visible(pose) == true;
                double gap = double.PositiveInfinity;
                foreach (var item in scheduler.Spatial.Query(pose.X, pose.Z, 9, (item, _) => Ordinary(item) || item.Obstacle))
                    gap = JsMath.Min(gap, JsMath.Hypot(pose.X - item.Pose.X, pose.Z - item.Pose.Z));
                if (!TrafficModel.CanSpawnTraffic(distance, visible, gap, !bootstrapped, config.Inner, config.Outer)) continue;
                double classPenalty = 0;
                if (classWeights != null) classPenalty = (1 - (lane.Class != null && classWeights.TryGetValue(lane.Class, out double weight) ? weight : 1)) * 1.2;
                options.Add(new SpawnOption
                {
                    Lane = lane, S = s, Pose = pose, Key = corridors[lane.Id],
                    Order = random() * 0.22 + distance / config.Draw + (distance > config.Draw ? 1 : 0) + classPenalty,
                });
            }
            int add = Math.Min(cap - live, bootstrapped ? 3 : cap);
            int added = 0;
            while (added < add && options.Count > 0)
            {
                int best = 0;
                double score = double.PositiveInfinity;
                for (int i = 0; i < options.Count; i++)
                {
                    var option = options[i];
                    double weight = option.Order + (counts.TryGetValue(option.Key, out int n) ? n : 0) * 0.64;
                    if (weight < score) { best = i; score = weight; }
                }
                var chosen = options[best];
                options.RemoveAt(best);
                if (scheduler.Spatial.Query(chosen.Pose.X, chosen.Pose.Z, 8, (item, _) => Ordinary(item) || item.Obstacle).Count > 0) continue;
                if (Create(chosen.Lane, chosen.S) != null)
                {
                    counts[chosen.Key] = (counts.TryGetValue(chosen.Key, out int n) ? n : 0) + 1;
                    added++;
                }
            }
        }

        private void Bodies(TrafficQualityConfig config)
        {
            if (!adapter.HasPhysics) return;
            // Cars in a pursuit (the suspect and its units) get a body before the rest, so a stop can be physical.
            var sorted = cars.Snapshot();
            JsMath.StableSort(sorted, (a, b) =>
            {
                int p = (b.Priority ? 1 : 0) - (a.Priority ? 1 : 0);
                return p != 0 ? p : JsMath.SortSign(FromObserver(a.Pose) - FromObserver(b.Pose));
            });
            int attached = 0;
            foreach (var car in sorted) if (car.Physics != PhysicsTier.None) attached++;
            foreach (var car in sorted)
            {
                if (car.Physics == PhysicsTier.None) continue;
                bool held = car.Abandoning || now < car.HeldUntil || adapter.Held(car);
                var target = TrafficModel.TrafficPhysicsTier(FromObserver(car.Pose), car.Physics, quality, held);
                if ((!held && (target == PhysicsTier.None || attached > config.Bodies && FromObserver(car.Pose) > 25 && !car.Priority) ||
                     adapter.Loaded(car.Pose) == false) && adapter.Detach(car, "lod"))
                {
                    car.Physics = PhysicsTier.None;
                    attached--;
                }
                else if (target != PhysicsTier.None && target != car.Physics && adapter.Attach(car, target))
                {
                    car.Physics = target;
                }
            }
            foreach (var car in sorted)
            {
                if (attached >= config.Bodies && !car.Priority) break;
                if (car.Physics != PhysicsTier.None || car.Stationary || adapter.Loaded(car.Pose) == false) continue;
                var target = TrafficModel.TrafficPhysicsTier(FromObserver(car.Pose), PhysicsTier.None, quality);
                if (target != PhysicsTier.None && adapter.Attach(car, target))
                {
                    car.Physics = target;
                    attached++;
                }
            }
        }

        // A car without a body of its own is still a solid object near the player: the host gives it a cheap proxy collider.
        private void Proxies()
        {
            if (!adapter.HasProxies) return;
            foreach (var car in cars.Values)
            {
                bool want = car.Physics == PhysicsTier.None && FromObserver(car.Pose) < (car.Proxy ? TrafficModel.ProxyRange + 14 : TrafficModel.ProxyRange) &&
                    adapter.Loaded(car.Pose) != false;
                if (want != car.Proxy) car.Proxy = adapter.Proxy(car, want) && want;
            }
        }

        private void Update(double dt, double time, SchedulerContext context, Quality _)
        {
            now = time;
            if (groupedJunctions && watchedAt != null && time > watchedAt.Value)
            {
                double dx = context.ObserverX - observerX, dz = context.ObserverZ - observerZ, step = JsMath.Hypot(dx, dz), rate = step / (time - watchedAt.Value);
                if (rate > 3 && rate < 60)
                {
                    double mix = hasHeading ? 0.25 : 1;
                    double hx = (hasHeading ? headingX : 0) * (1 - mix) + dx / step * mix, hz = (hasHeading ? headingZ : 0) * (1 - mix) + dz / step * mix;
                    double norm = JsMath.Hypot(hx, hz);
                    if (!JsMath.Truthy(norm)) norm = 1;
                    hasHeading = true; headingX = hx / norm; headingZ = hz / norm;
                }
                else if (rate < 1) hasHeading = false;
            }
            watchedAt = time;
            observerX = context.ObserverX; observerZ = context.ObserverZ;
            var config = TrafficQualityConfig.For(quality);
            if (context.Ambient && now >= spawnAt)
            {
                Populate(config, context.Density);
                bootstrapped = true;
                spawnAt = now + 0.75;
            }
            Bodies(config);
            Proxies();
            RebuildLanes();
            if (actuated != null)
            {
                DriverReading? driver = null;
                var players = scheduler.Spatial.Query(observerX, observerZ, 8, (item, __) => item.Kind == "player-car");
                if (players.Count > 0)
                {
                    var player = players[0];
                    driver = new DriverReading { X = player.Pose.X, Z = player.Pose.Z, Speed = player.Speed, HasHeading = hasHeading, HeadingX = headingX, HeadingZ = headingZ };
                }
                actuated.Update(now, observerX, observerZ, config.Outer + 60, laneCars, driver);
            }
            // Drive only removes the car it drives, so a snapshot visits what a live Map iteration would.
            foreach (var car in cars.Snapshot())
            {
                if (!ReferenceEquals(cars.Get(car.Id), car)) continue;
                if (car.Due > now + 1e-8) continue;
                var band = SimulationScheduler.Band(FromObserver(car.Pose), adapter.Visible(car.Pose) ?? true, NearBand, config.Draw);
                double hz = config.Hz[(int)band];
                double elapsed = JsMath.Truthy(dt) ? JsMath.Min(0.55, JsMath.Max(0, now - car.Last)) : 0;
                car.Last = now;
                car.Due = now + 1 / hz - 0.002;
                driveBand = band;
                Drive(car, elapsed);
            }
        }

        // ---- public API (index.js's returned object) ---------------------------------------------------------------------------------

        public bool Physical { get { foreach (var car in cars.Values) if (car.Physics != PhysicsTier.None) return true; return false; } }
        public Quality Quality => quality;
        public double Now => now;

        public void SetQuality(Quality tier)
        {
            quality = tier;
            spawnAt = 0;
            scheduler.Invalidate("traffic");
        }

        /// <summary>The live cars in spawn order.</summary>
        public IEnumerable<TrafficCar> Cars => cars.Values;
        public int Count => cars.Count;
        public TrafficCar Get(string id) => cars.Get(id);

        public TrafficCar Spawn(string laneId, double s, SpawnOptions options = null)
        {
            var lane = Network.Edge(laneId);
            return lane != null && lane.IsLane ? Create(lane, JsMath.Min(lane.Length, JsMath.Max(0, s)), options) : null;
        }

        public TrafficEdge NearestLane(double x, double z, double? y = null)
        {
            TrafficEdge best = null;
            double score = double.PositiveInfinity;
            foreach (var lane in Network.Lanes)
            {
                if (Network.IsClosed(lane.Id)) continue;
                double next = TrafficGraph.ProjectArc(lane, x, z, y).Distance;
                if (next >= score) continue;
                score = next;
                best = lane;
            }
            return best;
        }

        /// <summary>T1: halt a car at <paramref name="s"/> on lane edge <paramref name="edge"/>; a null edge releases it.</summary>
        public bool StopAt(string id, string edge, double s = 0)
        {
            var car = cars.Get(id);
            if (car == null) return false;
            car.StopAt = edge != null ? new StopAtState { Edge = edge, S = s, Reached = false } : null;
            return true;
        }

        public void Retarget(string id, string lane)
        {
            var car = cars.Get(id);
            if (car != null && car.Goal != lane)
            {
                scheduler.Paths.Cancel(id);
                car.Goal = lane;
                RequestRoute(car, lane);
            }
        }

        /// <summary>A civilian reacts to a threat: "abandon" removes it, anything else makes it flee (drive away from the observer) for a while.</summary>
        public bool React(string id, string reaction, double seconds = 12)
        {
            var car = cars.Get(id);
            if (car == null || car.Role != "civilian") return false;
            if (reaction == "abandon") RemoveCar(car, "abandon");
            else
            {
                car.EscapeUntil = now + seconds;
                scheduler.Paths.Cancel(car.Id);
                RequestRoute(car);
            }
            return true;
        }

        /// <summary>
        /// R7-7a-2 / SIG-1: the player has just taken a car. Stopped ambient cars in front of it (the queue, followed out to 110 m) leave,
        /// and the road ahead stays free of fresh spawns for 25 s. Returns how many cars left.
        /// </summary>
        public int ClearAhead(double x, double z, double yaw, double radius = 15)
        {
            double fx = Math.Sin(yaw), fz = Math.Cos(yaw);
            const double chain = 14, reach = 110;
            var stopped = new List<KeyValuePair<TrafficCar, double>>();
            foreach (var car in cars.Values)
            {
                if (car.Role != "civilian" || car.Speed > 1.2 || car.Stationary || car.Priority || now < car.HeldUntil || car.Abandoning) continue;
                double dx = car.Pose.X - x, dz = car.Pose.Z - z, along = dx * fx + dz * fz;
                if (along > -3 && along < reach && Math.Abs(dx * fz - dz * fx) < 6) stopped.Add(new KeyValuePair<TrafficCar, double>(car, along));
            }
            JsMath.StableSort(stopped, (a, b) => JsMath.SortSign(a.Value - b.Value));
            int cleared = 0;
            double edge = radius;
            foreach (var item in stopped)
            {
                if (item.Value > edge) break;
                RemoveCar(item.Key, "cleared");
                cleared++;
                edge = JsMath.Max(edge, item.Value + chain);
            }
            hasKeepClear = true; keepX = x; keepZ = z; keepFx = fx; keepFz = fz; keepUntil = now + 25;
            return cleared;
        }

        /// <summary>R7-7a-2: move a halted car sideways by <paramref name="offset"/> metres out of its lane (a bus layby); 0 returns it.</summary>
        public bool LayBy(string id, double offset = 0)
        {
            var car = cars.Get(id);
            if (car == null) return false;
            car.Layby = offset;
            return true;
        }

        public bool StopDamaged(string id)
        {
            var car = cars.Get(id);
            if (car == null || car.Abandoning) return false;
            if (car.Physics == PhysicsTier.None || car.Stationary) RemoveCar(car, "abandon");
            else
            {
                car.Abandoning = true;
                scheduler.Paths.Cancel(id);
                adapter.Control(car, TrafficControls.Park);
            }
            return true;
        }

        /// <summary>Stop a car in place for <paramref name="seconds"/> (0 releases it).</summary>
        public bool Halt(string id, double seconds)
        {
            var car = cars.Get(id);
            if (car == null) return false;
            car.HaltUntil = seconds > 0 ? now + seconds : 0;
            if (seconds > 0) car.HeldUntil = JsMath.Max(car.HeldUntil, car.HaltUntil);
            return true;
        }

        /// <summary>Mark a civilian as a fleeing criminal (faster, runs signals, never culled); null stands it down.</summary>
        public bool SetCriminal(string id, CriminalState options)
        {
            var car = cars.Get(id);
            if (car == null || car.Role != "civilian") return false;
            car.Criminal = options;
            car.HeldUntil = options != null ? double.PositiveInfinity : now + 2;
            return true;
        }

        public bool SetIntercept(string id, Func<TrafficCar, InterceptGoal?> intercept)
        {
            var car = cars.Get(id);
            if (car == null) return false;
            car.Intercept = intercept;
            return true;
        }

        public bool SetPriority(string id, bool on)
        {
            var car = cars.Get(id);
            if (car == null) return false;
            car.Priority = on;
            return true;
        }

        /// <summary>A police unit in pursuit: faster and it runs signals; null stands it back down.</summary>
        public bool SetPursuit(string id, PursuitState options)
        {
            var car = cars.Get(id);
            if (car == null) return false;
            car.Pursuit = options;
            return true;
        }

        /// <summary>Where a car will be after <paramref name="seconds"/> if it keeps to its route (so units can cut it off).</summary>
        public GraphPoint? Predict(string id, double seconds)
        {
            var car = cars.Get(id);
            if (car == null) return null;
            var edge = Network.Edge(car.Edge);
            double s = car.S, meters = JsMath.Max(car.Speed, 6) * seconds;
            int index = 0;
            while (meters > edge.Length - s)
            {
                var next = Network.Edge(index + 1 < car.Route.Count ? car.Route[index + 1] : null);
                if (next == null) { meters = edge.Length - s; break; }
                meters -= edge.Length - s;
                edge = next;
                s = 0;
                index++;
            }
            var pose = TrafficGraph.SampleArc(edge, s + meters);
            return new GraphPoint(pose.X, pose.Z);
        }

        public void Collision(string id, double until)
        {
            var car = cars.Get(id);
            if (car != null) car.HeldUntil = JsMath.Max(car.HeldUntil, until);
        }

        public void MakeStationary(string id)
        {
            var car = cars.Get(id);
            if (car == null) return;
            if (car.Physics != PhysicsTier.None && adapter.Detach(car, "park")) car.Physics = PhysicsTier.None;
            scheduler.Paths.Cancel(id);
            car.Stationary = true; car.Obstacle = true; car.Speed = 0;
        }

        public void Suspend()
        {
            foreach (var car in cars.Values) if (car.Physics != PhysicsTier.None) adapter.Control(car, TrafficControls.Park);
        }

        public bool Remove(string id, string reason = "removed")
        {
            var car = cars.Get(id);
            if (car == null) return false;
            RemoveCar(car, reason);
            return true;
        }

        /// <summary>The signal of a signalled junction now (null otherwise).</summary>
        public SignalState? Phase(string intersectionId)
        {
            if (!Network.Intersections.TryGetValue(intersectionId, out var intersection) || intersection.Mode != "signal") return null;
            return SignalNow(intersection);
        }

        /// <summary>
        /// What keeps <paramref name="car"/> from entering the signalled junction at the end of its lane now, read the way the car itself
        /// reads its road ahead but without changing the car (a diagnostic for meters and soak tests): null when it is not on a lane that ends
        /// at a signal, when nothing holds it, or when the car's own road-ahead check would let it go regardless (further than 21 m from
        /// its line, a reckless driver, a car committed on a green that has just ended). Otherwise, in the order the car checks them:
        /// "player" (the player's vehicle moves across its way), "body" (another car's body is inside the junction across it), "runner"
        /// (a car runs the end of its green across it), "crosser" (a car in the junction takes its exit or crosses its path), "exit" (no
        /// room on its exit lane, or the exit is closed), "walker" (the host holds it for a walker on its crossing), "oncoming" (a left on
        /// its axis's through green waiting for a gap in the oncoming traffic, <see cref="TrafficSystemOptions.PermittedLefts"/>), "red"
        /// (its movement's group has no green). Reading the signal may run a junction's controller up to now, as the car's own check does
        /// (a junction nobody watched advances its clock).
        /// </summary>
        public string HoldReason(TrafficCar car)
        {
            if (car == null) return null;
            var edge = Network.Edge(car.Edge);
            var next = NextEdge(car);
            if (edge == null || next == null || !edge.IsLane || next.IsLane) return null;
            var intersection = Network.Intersections.Get(next.Intersection);
            if (intersection == null || intersection.Mode != "signal") return null;
            double remaining = edge.Length - car.S;
            if (remaining > 21 || Reckless(car)) return null;
            if (PlayerInJunction(next)) return "player";
            if (bicycle && BodyInJunction(next, car)) return "body";
            if (groupedJunctions)
            {
                if (bicycle && RunnerCrosses(intersection, car, next, SignalNow(intersection).Green)) return "runner";
                if (CrosserIn(intersection, car, next)) return "crosser";
            }
            else if (crossing.TryGetValue(intersection.Id, out TrafficCar inside) && inside != car) return "crosser";
            string outgoing = next.Next[0];
            TrafficCar first = laneCars.TryGetValue(outgoing, out var queue) && queue.Count > 0 ? queue[0] : null;
            if (Network.IsClosed(outgoing) || (first != null ? first.S - Span(car, first) : double.PositiveInfinity) < 2.5) return "exit";
            if (adapter.Crossing(intersection.Id, next)) return "walker";
            var phase = SignalNow(intersection);
            if (phase.Green == next.Group) return null;
            string why = "red";
            if (PermittedLeftApplies(next, phase.Green))
            {
                // the check without its side effect (it marks a car granted); one not first in its lane waits behind the first
                string granted = car.Granted;
                string left = PermittedLeftClear(intersection, car, edge, next);
                car.Granted = granted;
                if (left == null) return null;
                if (left != "queue") why = left;
            }
            if (car.Committed == next.Id && car.Speed > 1 && now - car.GreenAt < 0.9) return null;
            if (bicycle && car.Committed == next.Id && now - car.GreenAt < 3 && car.Speed * car.Speed / (2 * MaxBrake) > remaining - StopMargin(car)) return null;
            return why;
        }

        /// <summary>
        /// Whether <paramref name="car"/>'s next movement at a signal has a green it may take now: its own group's, or (with
        /// <see cref="TrafficSystemOptions.PermittedLefts"/>) its axis's through green for a left, which it takes when no oncoming car is
        /// within the gap (<see cref="HoldReason"/> then reads "oncoming"). False when the car is not before a signalled junction.
        /// </summary>
        public bool HasGreen(TrafficCar car)
        {
            if (car == null) return false;
            var next = NextEdge(car);
            if (next == null || !next.IsConnector) return false;
            var intersection = Network.Intersections.Get(next.Intersection);
            if (intersection == null || intersection.Mode != "signal") return false;
            string green = SignalNow(intersection).Green;
            return green != null && (green == next.Group || PermittedLeftApplies(next, green));
        }

        /// <summary>Seconds since <paramref name="group"/> last had green at a signalled junction (0 while it has it); null when out of the kept history.</summary>
        public double? SinceGreen(string intersectionId, string group)
        {
            if (!Network.Intersections.TryGetValue(intersectionId, out var intersection) || intersection.Mode != "signal") return null;
            if (actuated != null) { SignalNow(intersection); return actuated.SinceGreen(intersection, group, now); }
            var plan = PlanOf(intersection);
            double offset = FixedSignals.SignalOffset(intersection.X, intersection.Z, plan);
            for (double back = 0; back <= 60; back += 0.1)
            {
                if (FixedSignals.SignalPhase(now - back, offset, plan).Green == group)
                    return Math.Round(back, 1, MidpointRounding.AwayFromZero);
            }
            return null;
        }

        /// <summary>A pedestrian waits at this junction's crossing: an actuated signal serves it with a pedestrian interval.</summary>
        public void CallPedestrian(string intersectionId) => actuated?.CallPedestrian(intersectionId);
        /// <summary>A walker's press for the crossings of a junction walked along <paramref name="axis"/> ("x" or "z").</summary>
        public void CallPedestrian(string intersectionId, string axis) => actuated?.CallPedestrian(intersectionId, axis);
        public bool Actuated => actuated != null;
        public ActuatedSignals Signals => actuated;
        /// <summary>The signal controllers' state (null for fixed-time signals), for save / load.</summary>
        public ActuatedSnapshot SignalState() => actuated?.Snapshot();
        public void RestoreSignals(ActuatedSnapshot saved) { if (actuated != null && saved != null) actuated.Restore(saved); }

        public TrafficStats Stats()
        {
            int physical = 0;
            foreach (var car in cars.Values) if (car.Physics != PhysicsTier.None) physical++;
            var copy = new OrderedMap<string, int>();
            foreach (var pair in throughput.Pairs) copy.Set(pair.Key, pair.Value);
            return new TrafficStats
            {
                Active = cars.Count, Physical = physical, Spawned = spawned, Despawned = despawned, Entries = entries, Completed = completed,
                Recoveries = recoveries, LaneChanges = changes, Routing = Network.Stats(), Throughput = copy,
            };
        }

        public void Dispose()
        {
            unregister();
            foreach (var car in cars.Snapshot()) RemoveCar(car, "dispose");
        }
    }
}
