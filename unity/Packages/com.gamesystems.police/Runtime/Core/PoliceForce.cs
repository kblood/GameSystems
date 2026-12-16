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
        public int Officers;
        public double DispatchedAt, RetargetAt;
        /// <summary>Since when the responding car has stood (NaN while it moves).</summary>
        public double StillSince = double.NaN;
        public string Approach;
        public override string ToString() => $"{Id} {(Responding ? "responding" : "patrol")}{(Arrived ? " arrived" : "")}{(Siren ? " siren" : "")}";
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
    }

    /// <summary>
    /// The police of the OpenCity browser build (src/game/city/life.js updatePolice over traffic.dispatch / approachLane) on the C#
    /// traffic port: patrol cars in traffic (role "patrol", civilians do not pull over for them), a unit dispatched to the last
    /// sighting while the suspect is wanted (a patrol nearby first), pursuit (pace 1.3, runs signals, priority), a fresh approach lane
    /// every 1.2 s aimed 14 m ahead of a fleeing suspect, arrival, an officer out on foot, the unit whose siren a listener hears, and
    /// every unit back on patrol when the stars clear. Engine-free; the host draws the cars, runs the officers and plays the sounds.
    /// </summary>
    public sealed class PoliceForce
    {
        public const string PatrolRole = "patrol", UnitRole = "police";

        private readonly TrafficSystem traffic;
        private readonly DispatchWindow window;
        private readonly Random random;
        private readonly List<PoliceUnit> units = new List<PoliceUnit>();
        private double nextDispatch, nextPatrol;

        /// <summary>Rejects a spawn point (in view, not loaded), traffic frame.</summary>
        public Func<double, double, bool> Avoid;
        /// <summary>A clear view from the first point to the second, traffic frame; null treats every view as clear.</summary>
        public Func<double, double, double, double, bool> Sees;
        /// <summary>The model a new police car is spawned with.</summary>
        public string ModelId;

        public event Action<PoliceUnit> Dispatched, Arrived, Released, Lost;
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
        public TrafficCar Car(PoliceUnit unit) => unit == null ? null : traffic.Get(unit.Id);
        public PoliceUnit Unit(string id) { foreach (var u in units) if (u.Id == id) return u; return null; }

        public void Update(in PoliceSituation s)
        {
            double now = traffic.Now;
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
                unit.Officers = 0;
                unit.Approach = null;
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
        }

        /// <summary>The unit's officer is back in (or gone): the car may drive again.</summary>
        public void Recall(PoliceUnit unit)
        {
            if (unit == null || unit.Officers == 0) return;
            unit.Officers = 0;
            traffic.Halt(unit.Id, 0);
            unit.RetargetAt = 0;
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
                patrols++;
            }
            if (patrols >= s.Patrols || now < nextPatrol) return;
            nextPatrol = now + 2;
            var lanes = PoliceDispatch.LanesWithin(traffic, s.ObserverX, s.ObserverZ, Math.Min(55, s.Despawn * 0.5), Math.Max(60, s.Despawn - 25), Avoid);
            if (lanes.Count == 0) return;
            var lane = lanes[random.Next(lanes.Count)];
            var spawned = traffic.Spawn(lane.Id, lane.Length * 0.52, new SpawnOptions { Role = PatrolRole, ModelId = ModelId });
            if (spawned != null) units.Add(new PoliceUnit { Id = spawned.Id });
        }

        private void Respond(in PoliceSituation s, double now)
        {
            if (!s.Cooling && s.HasTarget && now >= nextDispatch && Responding < s.MaxUnits)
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
                unit.Siren = siren;
                traffic.SetPursuit(unit.Id, unit.Siren ? new PursuitState { Pace = PoliceRules.PursuitPace, Reckless = true } : null);
                if (s.HasTarget && unit.Officers == 0 && now >= unit.RetargetAt)
                {
                    unit.RetargetAt = now + PoliceRules.RetargetEvery;
                    double lead = s.Pursuit && s.Driving ? PoliceRules.Lead : 0;
                    double ax = s.TargetX + s.HeadingX * lead, az = s.TargetZ + s.HeadingZ * lead;
                    var lane = PoliceDispatch.ApproachLane(traffic, car, ax, az);
                    if (lane != null)
                    {
                        unit.Approach = lane.Id;
                        traffic.Retarget(unit.Id, lane.Id);
                        car.Response = new ResponseState { Edge = lane.Id, S = PoliceDispatch.StopShort(lane, ax, az), Siren = unit.Siren };
                    }
                }
                else if (car.Response != null) car.Response.Siren = unit.Siren;

                if (Math.Abs(car.Speed) >= PoliceRules.StuckSpeed) unit.StillSince = double.NaN;
                else if (double.IsNaN(unit.StillSince)) unit.StillSince = now;
                bool stuck = !double.IsNaN(unit.StillSince) && now - unit.StillSince >= PoliceRules.StuckAfter;
                double dy = car.Pose.HasY ? Math.Abs(car.Pose.Y - s.PlayerY) : 0;
                double dPlayer = PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, s.PlayerX, s.PlayerZ);
                double near = Math.Min(dPlayer, s.HasTarget ? PoliceDispatch.Dist(car.Pose.X, car.Pose.Z, s.TargetX, s.TargetZ) : double.PositiveInfinity);
                bool arrived = dy < PoliceRules.Level && (near < PoliceRules.ArriveNear || stuck && dPlayer < PoliceRules.StuckRange ||
                    now - unit.DispatchedAt > PoliceRules.ArriveSeenAfter && near < PoliceRules.ArriveSeen && (Sees == null || Sees(car.Pose.X, car.Pose.Z, s.PlayerX, s.PlayerZ)));
                if (arrived && !unit.Arrived) { unit.Arrived = true; Arrived?.Invoke(unit); }
                if (unit.Arrived && unit.Officers == 0 && officers < s.MaxOfficers && (!s.Driving || Math.Abs(s.PlayerSpeed) < PoliceRules.DeploySuspectSpeed) &&
                    (Math.Abs(car.Speed) < PoliceRules.DeployCarSpeed || now - unit.DispatchedAt > PoliceRules.DeployAfter) && dPlayer < (stuck ? PoliceRules.StuckRange : PoliceRules.DeployRange))
                {
                    traffic.Halt(unit.Id, 1e6);
                    unit.Officers = 1;
                    officers++;
                    double yaw = car.Pose.Yaw;
                    // the kerb side: right of the direction of travel (forward is sin/cos of the yaw)
                    double x = car.Pose.X + Math.Cos(yaw) * PoliceRules.OfficerSide, z = car.Pose.Z - Math.Sin(yaw) * PoliceRules.OfficerSide;
                    Deploy?.Invoke(unit, x, z, yaw);
                }
            }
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
                if (unit.Responding) continue;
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
            var unit = new PoliceUnit { Id = car.Id };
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
        }
    }
}
