using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>
    /// Anything the scheduler's spatial hash holds: traffic cars, and what hosts add (the player's car "player-car", the player on foot
    /// "player", pedestrians "pedestrian"). Traffic reads <c>Kind</c>, <c>Role</c>, <c>Stationary</c>, <c>Obstacle</c>, <c>Pose</c> (a pedestrian's
    /// position), <c>Length</c> (NaN: a standard car), <c>Speed</c> and <c>Siren</c>.
    /// </summary>
    public class SpatialAgent
    {
        public string Id, Kind, Role;
        public bool Stationary, Obstacle;
        public TrafficPose Pose;
        public double Length = double.NaN, Speed;
        /// <summary>The width of the player's vehicle (m; NaN: none given). With it a "player-car" is seen by its outline (TrafficSystem.PlayerVehicle.cs).</summary>
        public double Width = double.NaN;
        public virtual bool Siren => false;
    }

    /// <summary>Pedals and steering for a car with a physics body (the adapter applies them).</summary>
    public struct TrafficControls
    {
        public int Gear;
        public double Throttle, Brake, Steer;
        public bool Handbrake;
        public static readonly TrafficControls Park = new TrafficControls { Gear = 1, Throttle = 0, Brake = 1, Steer = 0, Handbrake = true };
    }

    /// <summary>A physics body's pose and forward speed (adapter.read).</summary>
    public struct PhysicsReading
    {
        public TrafficPose Pose;
        public double Speed;
    }

    /// <summary>A point a police unit is steered to instead of its lane (intercept.js), with the speed it should hold there.</summary>
    public struct InterceptGoal { public double X, Z, Speed; }

    public sealed class ResponseState { public string Edge; public double S; public bool Siren; }
    public sealed class PursuitState { public double Pace = 1.3; public bool Reckless = true; }
    public sealed class CriminalState { public double Pace = 1.2; public bool Reckless = true; }
    public sealed class StopAtState { public string Edge; public double S; public bool Reached; }
    /// <summary>A pass round a standing obstacle: the lane passed on, the obstacle, where along the lane the car is beside it (centre, m), the side it passes on (+ left), the time it gives up, and how far it still backs before it turns out.</summary>
    public sealed class PassState
    {
        public string Edge;
        /// <summary>The obstacle it passes, and those nose to tail beyond it, passed in the same go (0.10.1).</summary>
        public SpatialAgent Obstacle;
        public List<SpatialAgent> Others;
        public double Begin, End, Side, Until, Back;
        /// <summary>0.15.0: how far out (m) it passes: <see cref="TrafficSystem.SteerSidestep"/>, further for a wreck that lies across the lane.</summary>
        public double Offset = TrafficSystem.SteerSidestep;
        /// <summary>0.15.0: the room (m) it turns out in: <see cref="TrafficSystem.PassRoom"/>, more to pass further out.</summary>
        public double Room = TrafficSystem.PassRoom;
        /// <summary>0.10.1: how far back (m) the lane it steps into is watched for traffic coming up (a lane running its way; 0: oncoming).</summary>
        public double Behind;
        /// <summary>0.10.1: counted as given up (it timed out off its line and is still steered back to it).</summary>
        public bool GivenUp;
        /// <summary>0.10.1: given up before it was beside the obstacle, it turns back onto its own line.</summary>
        public bool Retreat;
        /// <summary>0.14.0: a through pass (no room to finish on its lane): the straight connector it crosses the junction by and the lane it is back on beyond it; null otherwise.</summary>
        public string Through, Exit;

        /// <summary>One of the obstacles it passes, still standing (one that drove off is braked for as anything else).</summary>
        public bool Passes(SpatialAgent agent) =>
            agent != null && agent.Stationary && agent.Obstacle && (agent == Obstacle || Others != null && Others.Contains(agent));
    }

    /// <summary>0.15.0: one short arc of a car's way back onto its lane: gear (1, -1) and curvature (1/m).</summary>
    internal struct ReturnLeg { public int Gear; public double Bend; }

    /// <summary>A traffic car (index.js create): where it is on the graph, its route, IDM profile and the latches of the junction logic.</summary>
    public sealed class TrafficCar : SpatialAgent
    {
        public string Edge, District, ModelId, Goal;
        public double S, Pace, Paint;
        public bool Passenger;
        public PhysicsTier Physics;
        public List<string> Route;
        public int PathVersion;
        public double Last, Due;
        public double? Waited, Stuck, StoppedAt, QueuedSince;
        public string Gate, Committed, Granted;
        public double HeldUntil, ChangeAt, HonkAt, EscapeUntil;
        public double HaltUntil = double.NegativeInfinity;
        public double GreenAt = double.NegativeInfinity;
        public double Lateral, YawOffset, Avoid, LaybyNow;
        public double? Layby;
        public bool CloseLane, Braking, Priority, Abandoning, Proxy;
        /// <summary>0.11.0: put at the kerb, it keeps its <see cref="Lateral"/> offset while halted (SpawnOptions.HoldOffset).</summary>
        public bool HoldOffset;
        public IdmTuning Idm;
        public double Wheelbase, MaxSteer, Lookahead, Politeness;
        /// <summary>
        /// Bicycle bodies (<see cref="TrafficSystemOptions.Bicycle"/>): whether <see cref="SpatialAgent.Pose"/> is an integrated body (false: the
        /// lane pose, set again from it), the front wheels' angle (rad, + turns to +yaw), the path curvature that gives (1/m) and the last
        /// step's acceleration (m/s^2), so a view can carry the body on between steps.
        /// </summary>
        public bool Body;
        public double Steer, Curvature, Accel;
        /// <summary>
        /// A standoff with the player's vehicle (<see cref="TrafficSystem.PlayerVehicle"/>): since when it has stood in this car's way, the
        /// metres the car still reverses to give it room, and whether it has reversed in this standoff already.
        /// </summary>
        public double? StandoffSince;
        public double BackLeft;
        public bool BackedOff;
        public ResponseState Response;
        public PursuitState Pursuit;
        public CriminalState Criminal;
        public StopAtState StopAt;
        public System.Func<TrafficCar, InterceptGoal?> Intercept;
        /// <summary>
        /// A body-less car driven off its lane by its <see cref="Intercept"/> goal (TrafficSystem.Steered.cs), and whether something in
        /// its corridor holds it up just now (it wants to go, and an obstacle within 6 m stops it).
        /// </summary>
        public bool Steered, Blocked;
        /// <summary>
        /// 0.10.0: passing something that stands for good in this car's lane (TrafficSystem.Pass.cs): the plan while it steers round it,
        /// since when it has waited behind it, and until when it does not try again after giving up a pass.
        /// </summary>
        public PassState Pass;
        public double? PassWait;
        public double PassAfter;
        /// <summary>0.10.1: the blocker the stand-back was last worked out for, whether it stands back for it, and when.</summary>
        public SpatialAgent StandFor;
        public bool StandOk;
        public double StandCheckedAt = double.NegativeInfinity;
        /// <summary>0.10.1: waiting to pass, it wants room behind it to turn out in: the car behind backs off for it.</summary>
        public bool WantsRoom;
        /// <summary>0.10.1: an obstacle it could not pass (it was put back on its lane short of it), and until when it does not try that one again.</summary>
        public SpatialAgent PassFailed;
        public double PassFailedUntil;

        /// <summary>0.15.0: what this car brakes for off its queue (null: nothing), as of its last step; for meters and tests.</summary>
        public SpatialAgent Blocker;
        /// <summary>
        /// 0.15.0: knocked out of its lane (TrafficSystem.Crash.cs), since when, and whether it stood for good before it was hit
        /// (a roadblock, an emptied police car: it is left standing, never driven back).
        /// </summary>
        public CrashState Crash;
        public double CrashAt;
        public bool StoodBefore;
        /// <summary>0.15.0: since when no one has seen it standing there, and when its lane is looked for again.</summary>
        internal double? UnseenSince;
        internal double LocateAt;
        /// <summary>0.15.0: driving back: to which lane, in which gear (1, -1; 0 none yet), and how fast (m/s). <see cref="SpatialAgent.Speed"/> is 0 in reverse.</summary>
        public string ReturnTo;
        public int ReturnGear;
        public double ReturnSpeed;
        internal double ReturnArc, ReturnBend, ReturnPlanAt, AsideAt, NoWayUntil;
        internal int ReturnPlans, KerbSide;
        internal readonly List<ReturnLeg> ReturnWay = new List<ReturnLeg>();
        /// <summary>0.15.0: a wreck being rolled to the kerb, and one that stands there.</summary>
        public bool ToKerb, AtKerb;
        internal double? ReturnStood;

        public TrafficCar() { Kind = "traffic"; }
        public override bool Siren => Response != null && Response.Siren;
        public override string ToString() => $"{Id} on {Edge} s={S} v={Speed}";
    }

    /// <summary>
    /// The host's side of the traffic system (index.js `adapter`). Every member is optional in the JS; here the defaults are what an
    /// absent member means there. Override what the host provides; <see cref="HasPhysics"/> and <see cref="HasProxies"/> say whether
    /// attach / detach and proxy exist.
    /// </summary>
    public class TrafficAdapter
    {
        /// <summary>Is a point visible to the player? null: no visibility test (cars count as visible where the JS defaults to that).</summary>
        public virtual bool? Visible(TrafficPose pose) => null;
        /// <summary>May this generated id be used (false when another system holds it)?</summary>
        public virtual bool IdAvailable(string id) => true;
        /// <summary>A profile for a new car (trucks: longer, slower), or null for the default.</summary>
        public virtual TrafficProfile Profile(TrafficCar car) => null;
        /// <summary>Is the world loaded at this point? false keeps cars and bodies out of unloaded tiles; null: no test.</summary>
        public virtual bool? Loaded(TrafficPose pose) => null;
        /// <summary>Is a pedestrian on this junction's crossing (cars wait)?</summary>
        public virtual bool Crossing(string intersectionId) => false;
        /// <summary>
        /// Is a walker on a crossing in the way of a car taking <paramref name="way"/> (a connector) through this junction? A host that
        /// knows which crossing a walker is on holds only the movements that cut it (a turner yields, the through cars beside the walk go
        /// on). Default: <see cref="Crossing(string)"/>.
        /// </summary>
        public virtual bool Crossing(string intersectionId, TrafficEdge way) => Crossing(intersectionId);
        /// <summary>Pull a parked car out into traffic near the observer; null: the host has no parked cars.</summary>
        public virtual bool? PullOut(double observerX, double observerZ) => null;

        /// <summary>
        /// 0.15.0: does a returning car's body fit here, clear of what the traffic does not know (a wall, a lamp post, a tree)? Asked a few
        /// times a second at most while one drives back onto its lane (<see cref="TrafficSystem.Rejoin"/>).
        /// </summary>
        public virtual bool Fits(TrafficCar car, TrafficPose pose) => true;

        /// <summary>0.15.0: can this wreck be rolled to the kerb (not one on its roof, or on fire)?</summary>
        public virtual bool Rolls(TrafficCar car) => true;

        public virtual bool HasPhysics => false;
        public virtual bool Attach(TrafficCar car, PhysicsTier tier) => false;
        /// <summary>Drop a car's body; false refuses (the car keeps it).</summary>
        public virtual bool Detach(TrafficCar car, string reason) => true;
        public virtual PhysicsReading? Read(TrafficCar car) => null;
        public virtual bool Held(TrafficCar car) => false;
        /// <summary>Has a body come to rest? null: judge by speed.</summary>
        public virtual bool? Stopped(TrafficCar car) => null;
        public virtual bool Recover(TrafficCar car, double now) => false;
        public virtual void Control(TrafficCar car, TrafficControls controls) { }

        public virtual bool HasProxies => false;
        /// <summary>Give a body-less car near the player a proxy collider (or take it away); false refuses.</summary>
        public virtual bool Proxy(TrafficCar car, bool want) => true;

        /// <summary>traffic:spawned, traffic:despawned (with the reason), traffic:honk.</summary>
        public virtual void Emit(string name, TrafficCar car, string reason = null) { }
        /// <summary>A car got a new route (index.js onRoute).</summary>
        public virtual void OnRoute(string id, string from, string to) { }
    }
}
