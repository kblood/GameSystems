using System;
using System.Collections.Generic;
using GameSystems.Traffic;

namespace GameSystems.Police
{
    /// <summary>A police car the force runs: on patrol (an ordinary car in traffic) or responding to the wanted suspect.</summary>
    public sealed class PoliceUnit
    {
        public string Id;
        public bool Responding, Arrived, Lights, Siren;
        /// <summary>Officers of this car out on foot now.</summary>
        public int Officers;
        /// <summary>0.7.0: the car's crew, fixed when the car comes (1 or 2, <see cref="PoliceRules.CrewOf"/>): they get out once each and
        /// are never refilled. <see cref="Fallen"/> counts the ones killed (<see cref="PoliceForce.Fallen"/>); a car whose whole crew fell is
        /// <see cref="Abandoned"/>: it stands where it stopped, empty, out of the response (a new car comes instead), and may be taken.</summary>
        public int Crew = 1, Fallen;
        /// <summary>0.7.0: the second of a crew of two steps out at this time (game s), a moment after the first. 0.7.1: armed only by
        /// the first one's getting out on arrival (infinite otherwise), so an officer out on a search check never brings out the second.</summary>
        public double NextOut = double.PositiveInfinity;
        /// <summary>Officers still in the car (not out, not fallen).</summary>
        public int Aboard => Math.Max(0, Crew - Fallen - Officers);
        public bool Abandoned => Fallen >= Crew;
        public double DispatchedAt, RetargetAt;
        /// <summary>Since when the responding car has stood (NaN while it moves).</summary>
        public double StillSince = double.NaN;
        public string Approach;
        /// <summary>
        /// Closing in: driven off its lane along <see cref="Path"/> (the roads either way, <see cref="RoadPaths"/>) to pull up short of
        /// the road point nearest the suspect; <see cref="PathAt"/> is how far along it the car is, <see cref="PulledUp"/> once it stands
        /// there. <see cref="Goal"/> is the speed it was last asked for.
        /// </summary>
        public bool Closing, PulledUp;
        /// <summary>Unused since 0.4.0 (the stale-sighting rule that drove a unit on to a suspect it had not seen is gone); kept so hosts still compile.</summary>
        public bool OnSuspect;
        /// <summary>0.4.0: searching the wanted area (the suspect unseen): driving slowly from one road point in the area to the next
        /// (<see cref="SearchX"/>, <see cref="SearchZ"/>, given up at <see cref="SearchUntil"/>), lights on, no siren. <see cref="Checking"/>
        /// while its officer checks round on foot until <see cref="CheckUntil"/>; <see cref="Searched"/> counts the points it reached.</summary>
        public bool Searching, HasSearch, Checking;
        public double SearchX, SearchZ, SearchUntil, CheckUntil;
        public int Searched;
        public RoadPath Path;
        public double PathAt, ReplanAt, PlanX, PlanZ, Goal;
        public override string ToString() => $"{Id} {(Responding ? "responding" : "patrol")}{(Searching ? " searching" : "")}{(Checking ? " checking" : "")}{(Closing ? " closing" : "")}{(Arrived ? " arrived" : "")}{(PulledUp ? " pulled-up" : "")}{(Siren ? " siren" : "")}";
    }

    /// <summary>What the force reads every tick, in the traffic frame (the JS frame).</summary>
    public struct PoliceSituation
    {
        /// <summary>Wanted stars; <see cref="Cooling"/> while the suspect is out of sight and the level cools; <see cref="Pursuit"/> while seen.</summary>
        public int Stars;
        public bool Cooling, Pursuit;
        /// <summary>The last place the suspect was seen, and his heading (unit vector, 0 when unknown).</summary>
        public bool HasTarget;
        public double TargetX, TargetZ, TargetY, HeadingX, HeadingZ;
        /// <summary>The suspect himself, whether he drives and how fast.</summary>
        public double PlayerX, PlayerZ, PlayerY, PlayerSpeed;
        public bool Driving;
        /// <summary>The camera / listener: patrols spawn out of its way and the siren is the nearest unit to it.</summary>
        public double ObserverX, ObserverZ;
        /// <summary>Units the stars call for (WantedQuality.PlayerDemand), officers on foot at most, patrol cars about, and the range past
        /// which a patrol is dropped (the traffic tier's outer radius).</summary>
        public int MaxUnits, MaxOfficers, Patrols;
        public double Despawn;
        /// <summary>
        /// 0.4.0: the suspect is not seen and the police search the wanted area round (<see cref="AreaX"/>, <see cref="AreaZ"/>) of
        /// <see cref="AreaRadius"/> m: the responding units drive from one road point in it to the next, slowly and without the siren,
        /// their officers now and then out to check on foot. The host then passes the last known position as the player's (the force
        /// never knows where an unseen suspect is).
        /// </summary>
        public bool Searching;
        public double AreaX, AreaZ, AreaRadius;
    }

    /// <summary>
    /// The police of the OpenCity browser build (src/game/city/life.js updatePolice over traffic.dispatch / approachLane) on the C#
    /// traffic port: patrol cars in traffic (role "patrol", civilians do not pull over for them), a unit dispatched to the last
    /// sighting while the suspect is wanted (a patrol nearby first), pursuit (pace 1.3, runs signals, priority), a fresh approach lane
    /// every 1.2 s aimed 14 m ahead of a fleeing suspect, arrival, an officer out on foot, the unit whose siren a listener hears, and
    /// every unit back on patrol when the stars clear. Engine-free; the host draws the cars, runs the officers and plays the sounds.
    /// Within <see cref="PoliceRules.CloseIn"/> of the suspect (or held up on its lane for <see cref="PoliceRules.LaneStuck"/> s) a unit
    /// closes in: off its lane along the roads either way (<see cref="RoadPaths"/>, the traffic's steered cars), round what stands in its
    /// way, to pull up <see cref="PoliceRules.PullUp"/> m short of the road point nearest him, never nearer him than
    /// <see cref="PoliceRules.PullUpNear"/>. Held up there by something in its way for <see cref="PoliceRules.StuckAfter"/> s within
    /// <see cref="PoliceRules.StuckRange"/> of him, it counts as there and the officer runs the rest.
    /// </summary>
    public sealed class PoliceForce
    {
        public const string PatrolRole = "patrol", UnitRole = "police";

        private readonly TrafficSystem traffic;
        private readonly DispatchWindow window;
        private readonly Random random;
        private readonly List<PoliceUnit> units = new List<PoliceUnit>();
        private double nextDispatch, nextPatrol;
        private RoadPaths paths;
        private double playerX, playerZ, playerY;

        /// <summary>Rejects a spawn point (in view, not loaded), traffic frame.</summary>
        public Func<double, double, bool> Avoid;
        /// <summary>A clear view from the first point to the second, traffic frame; null treats every view as clear.</summary>
        public Func<double, double, double, double, bool> Sees;
        /// <summary>The model a new police car is spawned with.</summary>
        public string ModelId;

        public event Action<PoliceUnit> Dispatched, Arrived, Released, Lost;
        /// <summary>0.4.0: a searching unit reached a road point of the wanted area; <see cref="CheckDone"/>: its officer's check on foot is over
        /// (the host walks him back and calls <see cref="Recall"/>).</summary>
        public event Action<PoliceUnit> SearchPoint, CheckDone;
        /// <summary>0.7.0: the unit's whole crew fell and its car stands empty (<see cref="Fallen"/>).</summary>
        public event Action<PoliceUnit> Abandon;
        /// <summary>An officer steps out of the unit at (x, z) facing yaw: the host spawns him.</summary>
        public event Action<PoliceUnit, double, double, double> Deploy;

        public PoliceForce(TrafficSystem traffic, DispatchWindow window, int seed = 1)
        {
            this.traffic = traffic ?? throw new ArgumentNullException(nameof(traffic));
            this.window = window;
            random = new Random(seed);
        }

        public IReadOnlyList<PoliceUnit> Units => units;
        /// <summary>The unit whose siren the observer hears (nearest sounding within 70 m), or null.</summary>
        public PoliceUnit SirenUnit { get; private set; }
        public int Responding { get { int n = 0; foreach (var u in units) if (u.Responding) n++; return n; } }
        public int Officers { get { int n = 0; foreach (var u in units) n += u.Officers; return n; } }
        /// <summary>0.7.0: cars whose whole crew fell since the stars last cleared (<see cref="PoliceRules.Reinforcements"/>).</summary>
        public int Emptied { get; private set; }
        public TrafficCar Car(PoliceUnit unit) => unit == null ? null : traffic.Get(unit.Id);
        public PoliceUnit Unit(string id) { foreach (var u in units) if (u.Id == id) return u; return null; }
        /// <summary>The roads either way (built on first use).</summary>
        public RoadPaths Paths => paths ??= new RoadPaths(traffic.Network);

        public void Update(in PoliceSituation s)
        {
            double now = traffic.Now;
            playerX = s.PlayerX; playerZ = s.PlayerZ; playerY = s.PlayerY;
            for (int i = units.Count - 1; i >= 0; i--)
            {
                if (traffic.Get(units[i].Id) != null) continue;
                var gone = units[i];
                units.RemoveAt(i);
                Lost?.Invoke(gone);
            }
            if (s.Stars <= 0) ReleaseAll();
            Patrol(s, now);
            if (s.Stars > 0) Respond(s, now);
            SirenUnit = null;
            double nearest = PoliceRules.SirenRange;
            foreach (var unit in units)
            {
                if (!unit.Siren) continue;
                var car = traffic.Get(unit.Id);
                double d = PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, s.ObserverX, s.ObserverZ);
                if (d < nearest) { nearest = d; SirenUnit = unit; }
            }
        }

        /// <summary>Every responding unit back on patrol: no pursuit, no priority, no stop, its officers recalled (Released fires per unit).</summary>
        public void ReleaseAll()
        {
            foreach (var unit in units)
            {
                if (!unit.Responding) continue;
                var car = traffic.Get(unit.Id);
                unit.Responding = unit.Arrived = unit.Lights = unit.Siren = false;
                unit.Searching = unit.HasSearch = unit.Checking = false;
                unit.Officers = 0;
                unit.Approach = null;
                Open(unit);
                if (car != null)
                {
                    traffic.Halt(unit.Id, 0);
                    traffic.SetPursuit(unit.Id, null);
                    traffic.SetPriority(unit.Id, false);
                    car.Response = null;
                    car.Role = PatrolRole;
                    car.HeldUntil = traffic.Now + 2;
                    if (car.Goal != null) traffic.Retarget(unit.Id, null);
                }
                Released?.Invoke(unit);
            }
            nextDispatch = 0;
            Emptied = 0;
            searched.Clear();
        }

        /// <summary>
        /// A unit sent from a lane of the host's choosing (a scripted response, a test): a police car spawned there responding at once.
        /// It counts against the stars' units like any other. Null when the lane cannot take a car.
        /// </summary>
        public PoliceUnit SendFrom(string laneId, double s)
        {
            var car = traffic.Spawn(laneId, s, new SpawnOptions { Role = UnitRole, ModelId = ModelId });
            if (car == null) return null;
            var unit = new PoliceUnit { Id = car.Id, Crew = PoliceRules.CrewOf(car.Id) };
            units.Add(unit);
            Enlist(unit, traffic.Now);
            Dispatched?.Invoke(unit);
            return unit;
        }

        /// <summary>One of the unit's officers is back in the car (or sent home alive): once none is out the car may drive again.
        /// An officer killed is <see cref="Fallen"/>, not recalled.</summary>
        public void Recall(PoliceUnit unit)
        {
            if (unit == null || unit.Officers == 0) return;
            unit.Officers--;
            if (unit.Officers > 0) return;
            unit.NextOut = double.PositiveInfinity;
            traffic.Halt(unit.Id, 0);
            unit.RetargetAt = 0;
        }

        /// <summary>
        /// 0.7.0: one of the unit's officers was killed: he is not replaced from the car (up to 0.6.0 the host recalled a dead officer and
        /// the car put out another, for ever). Once the whole crew has fallen the car is <see cref="PoliceUnit.Abandoned"/>: it stands
        /// where it stopped, empty, lights and siren off, out of the response (so the stars call a new car in its place), until the
        /// suspect is far off (then it goes with the patrols past <see cref="PoliceSituation.Despawn"/>) or the host takes it out of the
        /// traffic (the player stole it). <see cref="Abandon"/> fires then.
        /// </summary>
        public void Fallen(PoliceUnit unit)
        {
            if (unit == null || unit.Abandoned) return;
            if (unit.Officers > 0) unit.Officers--;
            unit.Fallen++;
            if (unit.Officers == 0) unit.NextOut = double.PositiveInfinity;
            if (!unit.Abandoned) return;
            var car = traffic.Get(unit.Id);
            unit.Responding = unit.Arrived = unit.Lights = unit.Siren = false;
            unit.Searching = unit.HasSearch = unit.Checking = false;
            unit.Officers = 0;
            unit.Approach = null;
            Open(unit);
            if (car != null)
            {
                // nobody at the wheel: it stays put
                traffic.Halt(unit.Id, 1e9);
                traffic.SetPursuit(unit.Id, null);
                traffic.SetPriority(unit.Id, false);
                car.Response = null;
                car.Role = PatrolRole;
                if (car.Goal != null) traffic.Retarget(unit.Id, null);
                // 0.7.1: and where it stands: a car pulled up off its lane (closing in, steered) was put back on the nearest lane by the
                // next Drive (Reseat, then StepBody snapping a body 3.5 m aside) once Open dropped its intercept: stationary, Drive
                // leaves it alone (as a roadblock car), and other traffic goes round it
                traffic.MakeStationary(unit.Id);
            }
            Emptied++;
            nextDispatch = Math.Max(nextDispatch, traffic.Now + PoliceRules.ReinforceAfter);
            Abandon?.Invoke(unit);
        }

        private void Patrol(in PoliceSituation s, double now)
        {
            int patrols = 0;
            for (int i = units.Count - 1; i >= 0; i--)
            {
                var unit = units[i];
                if (unit.Responding) continue;
                var car = traffic.Get(unit.Id);
                if (PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, s.ObserverX, s.ObserverZ) > s.Despawn)
                {
                    traffic.Remove(unit.Id, "patrol");
                    units.RemoveAt(i);
                    continue;
                }
                if (unit.Abandoned) continue; // an empty car is no patrol
                patrols++;
            }
            if (patrols >= s.Patrols || now < nextPatrol) return;
            nextPatrol = now + 2;
            var lanes = PoliceDispatch.LanesWithin(traffic, s.ObserverX, s.ObserverZ, Math.Min(55, s.Despawn * 0.5), Math.Max(60, s.Despawn - 25), Avoid);
            if (lanes.Count == 0) return;
            var lane = lanes[random.Next(lanes.Count)];
            var spawned = traffic.Spawn(lane.Id, lane.Length * 0.52, new SpawnOptions { Role = PatrolRole, ModelId = ModelId });
            if (spawned != null) units.Add(new PoliceUnit { Id = spawned.Id, Crew = PoliceRules.CrewOf(spawned.Id) });
        }

        private void Respond(in PoliceSituation s, double now)
        {
            // 0.7.0: the cars that come to one incident: those the stars call, and a few more in the place of emptied ones
            if (!s.Cooling && s.HasTarget && now >= nextDispatch && Responding < s.MaxUnits && Responding + Emptied < s.MaxUnits + PoliceRules.Reinforcements(s.Stars, s.MaxUnits))
            {
                var unit = Lend(s) ?? Spawn(s);
                if (unit != null)
                {
                    Enlist(unit, now);
                    nextDispatch = now + (Responding > 1 ? PoliceRules.DispatchNext : PoliceRules.DispatchFirst);
                    Dispatched?.Invoke(unit);
                }
            }
            bool siren = !s.Cooling;
            int officers = Officers;
            foreach (var unit in units)
            {
                if (!unit.Responding) continue;
                var car = traffic.Get(unit.Id);
                unit.Lights = true;
                if (s.Searching && s.AreaRadius > 0)
                {
                    Search(unit, car, s, now, ref officers);
                    continue;
                }
                if (unit.Searching) EndSearch(unit);
                unit.Siren = siren;
                traffic.SetPursuit(unit.Id, unit.Siren ? new PursuitState { Pace = PoliceRules.PursuitPace, Reckless = true } : null);
                double lead = s.Pursuit && s.Driving ? PoliceRules.Lead : 0;
                double ax = s.TargetX + s.HeadingX * lead, az = s.TargetZ + s.HeadingZ * lead, ay = s.TargetY;
                double dPlayer = PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, s.PlayerX, s.PlayerZ);
                // pulled up but too far from him to put the officer out: as good as held up
                bool short_ = unit.Closing && unit.PulledUp && unit.Officers == 0 && dPlayer >= PoliceRules.DeployRange;
                bool held = unit.Closing ? car.Blocked || short_ : Math.Abs(car.Speed) < PoliceRules.StuckSpeed && !unit.Arrived;
                if (!held) unit.StillSince = double.NaN;
                else if (double.IsNaN(unit.StillSince)) unit.StillSince = now;
                double heldFor = double.IsNaN(unit.StillSince) ? 0 : now - unit.StillSince;
                // 0.4.0: no "stale sighting" rule any more (a unit pulled up at an old sighting drove on to the player it had not seen):
                // the host passes the position the police know, and an unseen suspect is searched for (Search)
                if (!unit.Closing && s.HasTarget && unit.Officers == 0 &&
                    (PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, ax, az) < PoliceRules.CloseIn || heldFor >= PoliceRules.LaneStuck || unit.Approach == null && now - unit.DispatchedAt > 2))
                {
                    Close(unit);
                    heldFor = 0;
                }
                if (unit.Closing)
                {
                    if (s.HasTarget && (now >= unit.ReplanAt || PoliceDispatch.Dist(unit.PlanX, unit.PlanZ, ax, az) > 4)) Plan(unit, car, ax, az, ay);
                    if (car.Response == null) car.Response = new ResponseState { Edge = null, S = 0, Siren = unit.Siren };
                    else car.Response.Siren = unit.Siren;
                }
                else if (s.HasTarget && unit.Officers == 0 && now >= unit.RetargetAt)
                {
                    unit.RetargetAt = now + PoliceRules.RetargetEvery;
                    var lane = PoliceDispatch.ApproachLane(traffic, car, ax, az);
                    if (lane != null)
                    {
                        unit.Approach = lane.Id;
                        traffic.Retarget(unit.Id, lane.Id);
                        car.Response = new ResponseState { Edge = lane.Id, S = PoliceDispatch.StopShort(lane, ax, az), Siren = unit.Siren };
                    }
                }
                else if (car.Response != null) car.Response.Siren = unit.Siren;

                bool stuck = unit.Closing && heldFor >= PoliceRules.StuckAfter;
                double dy = car.Pose.HasY ? Math.Abs(car.Pose.Y - s.PlayerY) : 0;
                double near = Math.Min(dPlayer, s.HasTarget ? PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, s.TargetX, s.TargetZ) : double.PositiveInfinity);
                bool arrived = dy < PoliceRules.Level && (near < PoliceRules.ArriveNear || stuck && dPlayer < PoliceRules.StuckRange ||
                    now - unit.DispatchedAt > PoliceRules.ArriveSeenAfter && near < PoliceRules.ArriveSeen && (Sees == null || Sees(car.Pose.X, car.Pose.Z, s.PlayerX, s.PlayerZ)));
                if (arrived && !unit.Arrived) { unit.Arrived = true; Arrived?.Invoke(unit); }
                // 0.7.0: the crew gets out once each (the first, then the second of two a moment later from the other door); an officer
                // who fell is not replaced from the car (up to 0.6.0 every dead officer's Recall let the car put out another, for ever)
                if (unit.Officers > 0 && unit.Aboard > 0 && now >= unit.NextOut && officers < s.MaxOfficers)
                {
                    unit.Officers++;
                    unit.NextOut = double.PositiveInfinity;
                    officers++;
                    double yaw = car.Pose.Yaw;
                    // the driver's side: left of the direction of travel
                    Deploy?.Invoke(unit, car.Pose.X - Math.Cos(yaw) * PoliceRules.OfficerSide, car.Pose.Z + Math.Sin(yaw) * PoliceRules.OfficerSide, yaw);
                }
                else if (unit.Arrived && unit.Officers == 0 && unit.Aboard > 0 && officers < s.MaxOfficers && (!s.Driving || Math.Abs(s.PlayerSpeed) < PoliceRules.DeploySuspectSpeed) &&
                    (unit.Closing ? unit.PulledUp || stuck : Math.Abs(car.Speed) < PoliceRules.DeployCarSpeed || now - unit.DispatchedAt > PoliceRules.DeployAfter) &&
                    dPlayer < (stuck ? PoliceRules.StuckRange : PoliceRules.DeployRange))
                {
                    traffic.Halt(unit.Id, 1e6);
                    unit.Officers = 1;
                    unit.NextOut = now + PoliceRules.SecondOut;
                    officers++;
                    double yaw = car.Pose.Yaw;
                    // the kerb side: right of the direction of travel (forward is sin/cos of the yaw)
                    double x = car.Pose.X + Math.Cos(yaw) * PoliceRules.OfficerSide, z = car.Pose.Z - Math.Sin(yaw) * PoliceRules.OfficerSide;
                    Deploy?.Invoke(unit, x, z, yaw);
                }
            }
        }

        readonly List<(double x, double z)> searched = new List<(double, double)>();

        /// <summary>
        /// 0.4.0: one step of a unit searching the wanted area: its officer out checking stands it still until the check is over; at a
        /// road point it reached it may put him out (<see cref="PoliceRules.CheckChance"/>), else it drives on to the next one, slowly
        /// (<see cref="PoliceRules.SearchPace"/>, signals kept), the lights on and the siren off.
        /// </summary>
        private void Search(PoliceUnit unit, TrafficCar car, in PoliceSituation s, double now, ref int officers)
        {
            if (!unit.Searching)
            {
                if (unit.Closing) Open(unit);
                unit.Searching = true;
                unit.HasSearch = unit.Checking = false;
                unit.StillSince = double.NaN;
                unit.Approach = null;
            }
            unit.Siren = false;
            traffic.SetPursuit(unit.Id, new PursuitState { Pace = PoliceRules.SearchPace, Reckless = false });
            if (car.Response != null) car.Response.Siren = false;
            if (unit.Officers > 0)
            {
                if (unit.Checking && now >= unit.CheckUntil) { unit.Checking = false; CheckDone?.Invoke(unit); }
                return;
            }
            bool reached = unit.HasSearch && PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, unit.SearchX, unit.SearchZ) < PoliceRules.SearchReach && Math.Abs(car.Speed) < 2.5;
            if (reached)
            {
                unit.Searched++;
                unit.HasSearch = false;
                SearchPoint?.Invoke(unit);
                if (officers < s.MaxOfficers && unit.Aboard > 0 && random.NextDouble() < PoliceRules.CheckChance)
                {
                    traffic.Halt(unit.Id, 1e6);
                    unit.Officers = 1;
                    unit.NextOut = double.PositiveInfinity; // one checks; the second stays in
                    unit.Checking = true;
                    unit.CheckUntil = now + PoliceRules.CheckSeconds * (0.8 + 0.4 * random.NextDouble());
                    officers++;
                    double yaw = car.Pose.Yaw;
                    Deploy?.Invoke(unit, car.Pose.X + Math.Cos(yaw) * PoliceRules.OfficerSide, car.Pose.Z - Math.Sin(yaw) * PoliceRules.OfficerSide, yaw);
                    return;
                }
            }
            if (!unit.HasSearch || now >= unit.SearchUntil) PickSearch(unit, car, s, now);
        }

        /// <summary>The next road point of the area for <paramref name="unit"/>: a lane whose middle lies in it, not one searched lately nor
        /// another unit's, one of the nearer few at random; the car is routed to it and stops there.</summary>
        private void PickSearch(PoliceUnit unit, TrafficCar car, in PoliceSituation s, double now)
        {
            var network = traffic.Network;
            var options = new List<(TrafficEdge lane, double x, double z, double score)>();
            double r = Math.Max(20, s.AreaRadius);
            foreach (var lane in network.Lanes)
            {
                if (network.IsClosed(lane.Id)) continue;
                var at = TrafficGraph.SampleArc(lane, lane.Length * 0.5);
                double fromCentre = PoliceDispatch.Dist(at.X, at.Z, s.AreaX, s.AreaZ);
                if (fromCentre > r) continue;
                double fromCar = PoliceDispatch.Dist(at.X, at.Z, car.Pose.X, car.Pose.Z);
                if (fromCar < PoliceRules.SearchReach * 1.5) continue;
                double near = double.PositiveInfinity;
                foreach (var p in searched) near = Math.Min(near, PoliceDispatch.Dist(at.X, at.Z, p.x, p.z));
                foreach (var other in units)
                    if (other != unit && other.Searching && other.HasSearch) near = Math.Min(near, PoliceDispatch.Dist(at.X, at.Z, other.SearchX, other.SearchZ));
                double score = fromCar + (near < 30 ? 400 : 0) + random.NextDouble() * 40;
                options.Add((lane, at.X, at.Z, score));
            }
            unit.SearchUntil = now + PoliceRules.SearchGiveUp;
            if (options.Count == 0)
            {
                unit.HasSearch = true;
                unit.SearchX = s.AreaX; unit.SearchZ = s.AreaZ;
                var lane = PoliceDispatch.ApproachLane(traffic, car, s.AreaX, s.AreaZ);
                if (lane != null) Route(unit, car, lane, s.AreaX, s.AreaZ);
                return;
            }
            options.Sort((a, b) => a.score.CompareTo(b.score));
            // of the nearer few, the shortest drive (the traffic's routes are one way: a lane beside it may be a loop round the block)
            int best = -1;
            double bestMetres = double.PositiveInfinity;
            for (int i = 0; i < options.Count && i < 8; i++)
            {
                var o = options[i];
                double metres = PoliceDispatch.Metres(network, car, o.lane, o.lane.Length * 0.5) + random.NextDouble() * 30;
                if (metres < bestMetres) { bestMetres = metres; best = i; }
            }
            var pick = options[best < 0 ? 0 : best];
            unit.HasSearch = true;
            unit.SearchX = pick.x; unit.SearchZ = pick.z;
            searched.Add((pick.x, pick.z));
            if (searched.Count > 16) searched.RemoveAt(0);
            Route(unit, car, pick.lane, pick.x, pick.z);
        }

        private void Route(PoliceUnit unit, TrafficCar car, TrafficEdge lane, double x, double z)
        {
            unit.Approach = lane.Id;
            traffic.Halt(unit.Id, 0);
            traffic.Retarget(unit.Id, lane.Id);
            car.Response = new ResponseState { Edge = lane.Id, S = PoliceDispatch.StopShort(lane, x, z), Siren = false };
        }

        /// <summary>The search over (the suspect seen again, or a fresh report): the unit drives to the target as a responding unit.</summary>
        private void EndSearch(PoliceUnit unit)
        {
            unit.Searching = unit.HasSearch = unit.Checking = false;
            unit.RetargetAt = 0;
            unit.Arrived = false;
            unit.DispatchedAt = traffic.Now;
        }

        /// <summary>The patrol with the shortest drive to the suspect's lane, if that drive is within the dispatch window.</summary>
        private PoliceUnit Lend(in PoliceSituation s)
        {
            var goal = traffic.NearestLane(s.TargetX, s.TargetZ);
            if (goal == null) return null;
            double at = TrafficGraph.ProjectArc(goal, s.TargetX, s.TargetZ).S;
            PoliceUnit best = null;
            double shortest = window.Max;
            foreach (var unit in units)
            {
                if (unit.Responding || unit.Abandoned) continue;
                var car = traffic.Get(unit.Id);
                if (PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, s.TargetX, s.TargetZ) > window.Max) continue;
                double metres = PoliceDispatch.Metres(traffic.Network, car, goal, at);
                if (metres < shortest) { shortest = metres; best = unit; }
            }
            return best;
        }

        private PoliceUnit Spawn(in PoliceSituation s)
        {
            var lane = PoliceDispatch.PickLane(traffic, s.TargetX, s.TargetZ, window, Avoid);
            if (lane == null) return null;
            var goal = traffic.NearestLane(s.TargetX, s.TargetZ);
            var car = traffic.Spawn(lane.Id, lane.Length * 0.52, new SpawnOptions { Role = UnitRole, Goal = goal?.Id, ModelId = ModelId });
            if (car == null) return null;
            var unit = new PoliceUnit { Id = car.Id, Crew = PoliceRules.CrewOf(car.Id) };
            units.Add(unit);
            return unit;
        }

        private void Enlist(PoliceUnit unit, double now)
        {
            var car = traffic.Get(unit.Id);
            car.Role = UnitRole;
            car.HeldUntil = double.PositiveInfinity;
            traffic.SetPriority(unit.Id, true);
            unit.Responding = true;
            unit.Arrived = false;
            unit.Officers = 0;
            unit.StillSince = double.NaN;
            unit.DispatchedAt = now;
            unit.RetargetAt = now;
            unit.Lights = true;
            Open(unit);
        }

        /// <summary>The unit closes in off its lane: the traffic steers it to <see cref="Goal"/> from now on.</summary>
        private void Close(PoliceUnit unit)
        {
            unit.Closing = true;
            unit.PulledUp = unit.OnSuspect = false;
            unit.Path = null;
            unit.PathAt = 0;
            unit.ReplanAt = 0;
            unit.StillSince = double.NaN;
            traffic.Halt(unit.Id, 0);
            traffic.SetIntercept(unit.Id, c => Goal(unit, c));
        }

        /// <summary>Back to driving in its lane (patrol, or a fresh dispatch).</summary>
        private void Open(PoliceUnit unit)
        {
            if (unit.Closing) traffic.SetIntercept(unit.Id, null);
            unit.Closing = unit.PulledUp = unit.OnSuspect = false;
            unit.Path = null;
        }

        private void Plan(PoliceUnit unit, TrafficCar car, double ax, double az, double ay)
        {
            unit.ReplanAt = traffic.Now + PoliceRules.ReplanEvery;
            unit.PlanX = ax; unit.PlanZ = az;
            var path = Paths.Find(car.Pose.X, car.Pose.Z, car.Pose.Yaw, ax, az, car.Pose.HasY ? car.Pose.Y : (double?)null, ay);
            if (path == null) return;
            unit.Path = path;
            unit.PathAt = path.Project(car.Pose.X, car.Pose.Z, 0, 12);
        }

        /// <summary>
        /// Where a closing unit's car steers and how fast: a point a little ahead along its path; up to <see cref="PoliceRules.ClosingSpeed"/>,
        /// slower into a turn, braking to stand <see cref="PoliceRules.PullUp"/> m short of the path's end and no nearer the suspect than
        /// <see cref="PoliceRules.PullUpNear"/>; standing while its officer is out.
        /// </summary>
        public InterceptGoal? Goal(PoliceUnit unit, TrafficCar car)
        {
            if (!unit.Closing) return null;
            double toPlayer = PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, playerX, playerZ);
            double v;
            double gx, gz;
            var path = unit.Path;
            double stopIn = toPlayer - PoliceRules.PullUpNear;
            if (path == null || path.Points.Count < 2)
            {
                // no road path (yet): straight at him, slowly
                gx = unit.PlanX; gz = unit.PlanZ;
                v = Math.Min(6, Math.Sqrt(2 * PoliceRules.ClosingBrake * Math.Max(0, stopIn)));
            }
            else
            {
                double at = path.Project(car.Pose.X, car.Pose.Z, unit.PathAt - 4, unit.PathAt + 25, car.Pose.HasY ? car.Pose.Y : (double?)null);
                unit.PathAt = at;
                double look = Math.Max(5, Math.Min(13, 4.5 + car.Speed * 0.55));
                var carrot = path.Sample(at + look);
                gx = carrot.X; gz = carrot.Z;
                stopIn = Math.Min(stopIn, path.Length - at - PoliceRules.PullUp);
                v = Math.Min(PoliceRules.ClosingSpeed, Math.Sqrt(2 * PoliceRules.ClosingBrake * Math.Max(0, stopIn)));
                double off = Math.Abs(Math.Atan2(Math.Sin(Math.Atan2(gx - car.Pose.X, gz - car.Pose.Z) - car.Pose.Yaw), Math.Cos(Math.Atan2(gx - car.Pose.X, gz - car.Pose.Z) - car.Pose.Yaw)));
                if (off > 0.3) v = Math.Min(v, Math.Max(3.5, 13 - 9 * off));
            }
            // 0.5.0: never into another unit's car: stand UnitGap short of one in the way, pulled over to the right beside it
            double room = RoomAhead(unit, car);
            if (room < stopIn)
            {
                stopIn = room;
                v = Math.Min(v, Math.Sqrt(2 * PoliceRules.ClosingBrake * Math.Max(0, stopIn)));
                if (room < PoliceRules.StaggerWithin)
                {
                    double yaw = car.Pose.Yaw;
                    gx += Math.Cos(yaw) * PoliceRules.Stagger;
                    gz -= Math.Sin(yaw) * PoliceRules.Stagger;
                }
            }
            if (unit.Officers > 0 || stopIn <= 0.3) v = 0;
            unit.Goal = v;
            unit.PulledUp = v == 0 && car.Speed < 0.5;
            return new InterceptGoal { X = gx, Z = gz, Speed = v };
        }

        /// <summary>
        /// 0.5.0: how far (m) <paramref name="car"/> may still drive straight on before its outline comes within
        /// <see cref="PoliceRules.UnitGap"/> of another unit's car ahead of it (infinity: none in its way; below 0: too near already).
        /// </summary>
        public double RoomAhead(PoliceUnit unit, TrafficCar car)
        {
            double room = double.PositiveInfinity;
            foreach (var other in units)
            {
                if (other == unit) continue;
                var c = traffic.Get(other.Id);
                if (c == null || c == car) continue;
                // 0.7.2: an emptied car counts as well: Fallen's Open dropped its closing, and the next unit pulled up inside it
                if (!AtTheScene(other.Closing || other.Abandoned, PoliceDispatch.Dist(c.Pose.X, c.Pose.Z, playerX, playerZ))) continue;
                room = Math.Min(room, Room(car.Pose.X, car.Pose.Z, car.Pose.Yaw, Len(car), Wide(car), c.Pose.X, c.Pose.Z, c.Pose.Yaw, Len(c), Wide(c), PoliceRules.UnitGap));
            }
            return room;
        }

        /// <summary>
        /// 0.5.1: whether another unit's car counts for <see cref="RoomAhead"/>: only one closing in on the suspect (0.7.2: or one whose
        /// crew all fell, standing where it pulled up) and within
        /// <see cref="PoliceRules.DeployRange"/> of him (the cars that pull up round him). A patrol car, or a unit held up farther out, is
        /// passed like any car (a closing unit stood 50 m out behind a patrol car in its lane and never put its officer out).
        /// </summary>
        public static bool AtTheScene(bool closing, double toSuspect) => closing && toSuspect < PoliceRules.DeployRange;

        static double Len(SpatialAgent a) => double.IsNaN(a.Length) ? TrafficModel.CarLength : a.Length;
        static double Wide(SpatialAgent a) => double.IsNaN(a.Width) ? PoliceRules.UnitWidth : a.Width;

        /// <summary>
        /// How far (m) a car at (<paramref name="x"/>, <paramref name="z"/>) facing <paramref name="yaw"/> (length <paramref name="length"/>,
        /// width <paramref name="width"/>) may move straight ahead before its outline comes within <paramref name="gap"/> of the other's
        /// (infinity when the other is not ahead in its line). The other's outline is taken as the box that holds it in this car's frame.
        /// </summary>
        public static double Room(double x, double z, double yaw, double length, double width,
            double ox, double oz, double oyaw, double olength, double owidth, double gap)
        {
            double fx = Math.Sin(yaw), fz = Math.Cos(yaw);
            double dx = ox - x, dz = oz - z;
            double ahead = dx * fx + dz * fz, side = dx * fz - dz * fx;
            double turn = oyaw - yaw, c = Math.Abs(Math.Cos(turn)), s = Math.Abs(Math.Sin(turn));
            double oAlong = (c * olength + s * owidth) / 2, oAcross = (s * olength + c * owidth) / 2;
            if (ahead <= 0 || Math.Abs(side) >= width / 2 + oAcross + gap) return double.PositiveInfinity;
            return ahead - length / 2 - oAlong - gap;
        }
    }
}
