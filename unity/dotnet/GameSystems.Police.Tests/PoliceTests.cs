using System;
using System.Linq;
using GameSystems.Traffic;
using GameSystems.Traffic.Tests;
using NUnit.Framework;

namespace GameSystems.Police.Tests
{
    public class PoliceRulesTests
    {
        [Test]
        public void ArrestNeedsStarsRangeAndAStoppedCar()
        {
            Assert.That(PoliceRules.ArrestEligible(1, 2, false, 5), Is.True, "on foot, any pace");
            Assert.That(PoliceRules.ArrestEligible(0, 1, false, 0), Is.False, "not wanted");
            Assert.That(PoliceRules.ArrestEligible(2, 2.7, false, 0), Is.False, "out of reach");
            Assert.That(PoliceRules.ArrestEligible(2, 2, true, 3), Is.False, "driving off");
            Assert.That(PoliceRules.ArrestEligible(2, 2, true, 0.4), Is.True, "stopped in the car");
            Assert.That(PoliceRules.BailFrom(500), Is.EqualTo(150));
            Assert.That(PoliceRules.BailFrom(90), Is.EqualTo(90), "partial");
        }

        [Test]
        public void SirenCyclesWailYelpHiLo()
        {
            Assert.That(SirenSound.Pattern(1), Is.EqualTo(0));
            Assert.That(SirenSound.Pattern(6), Is.EqualTo(1));
            Assert.That(SirenSound.Pattern(11), Is.EqualTo(2));
            Assert.That(SirenSound.Pattern(16), Is.EqualTo(0));
            for (double t = 0; t < 15; t += 0.05) Assert.That(SirenSound.Sweep(t), Is.InRange(0.66, 1.7));
            Assert.That(SirenSound.Sweep(10.1), Is.EqualTo(1.58).Or.EqualTo(1.0));
            Assert.That(SirenSound.Doppler(-200), Is.EqualTo(1.15));
            Assert.That(SirenSound.Doppler(200), Is.EqualTo(0.86));
        }
    }

    public class PoliceForceTests
    {
        static double Hyp(double x, double z) => Math.Sqrt(x * x + z * z);
        internal sealed class World : IDisposable
        {
            public readonly SimulationScheduler Scheduler = new SimulationScheduler(() => 0);
            public readonly TrafficSystem Traffic;
            public readonly PoliceForce Force;
            public readonly TrafficEdge Scene;
            public readonly TrafficPose Player;
            public double Now;
            private readonly SchedulerContext context;

            public World()
            {
                var graph = Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph"));
                Traffic = new TrafficSystem(new TrafficSystemOptions { Graph = graph, Scheduler = Scheduler, Random = TrafficRun.Lcg(5), ParallelSpacing = 0, GroupedJunctions = true });
                Traffic.SetQuality(Quality.High);
                double cx = Traffic.Network.Lanes.Average(l => l.A.X), cz = Traffic.Network.Lanes.Average(l => l.A.Z);
                Scene = Traffic.Network.Lanes.Where(l => l.Length > 40)
                    .OrderBy(l => { var m = TrafficGraph.SampleArc(l, l.Length / 2); return Math.Abs(m.X - cx) + Math.Abs(m.Z - cz); }).First();
                Player = TrafficGraph.SampleArc(Scene, Scene.Length / 2);
                context = new SchedulerContext { Active = true, Ambient = false, ObserverX = Player.X, ObserverZ = Player.Z };
                Force = new PoliceForce(Traffic, DispatchWindow.RealCity, 7) { ModelId = "halden_suv" };
            }

            public int Patrols = 2;

            public PoliceSituation Wanted(int stars, bool cooling = false) => new PoliceSituation
            {
                Stars = stars, Cooling = cooling, Pursuit = !cooling && stars > 0, HasTarget = stars > 0,
                TargetX = Player.X, TargetZ = Player.Z, PlayerX = Player.X, PlayerZ = Player.Z,
                ObserverX = Player.X, ObserverZ = Player.Z, MaxUnits = Math.Min(5, stars + (stars > 2 ? 1 : 0)), MaxOfficers = 4, Patrols = Patrols, Despawn = 160,
            };

            public void Run(double seconds, Func<PoliceSituation> situation, Func<bool> until = null)
            {
                for (double end = Now + seconds; Now < end; )
                {
                    Now += 0.05;
                    Scheduler.Tick(Now, context);
                    Force.Update(situation());
                    if (until != null && until()) return;
                }
            }

            public void Dispose() { Traffic.Dispose(); Scheduler.Dispose(); }
        }

        [Test]
        public void PatrolsDriveInTrafficWithoutLightsOrSiren()
        {
            using var w = new World();
            w.Run(10, () => w.Wanted(0));
            Assert.That(w.Force.Units.Count, Is.EqualTo(2));
            foreach (var unit in w.Force.Units)
            {
                var car = w.Force.Car(unit);
                Assert.That(car.Role, Is.EqualTo(PoliceForce.PatrolRole));
                Assert.That(unit.Responding || unit.Siren || unit.Lights || car.Siren || car.Pursuit != null, Is.False);
            }
            Assert.That(w.Force.SirenUnit, Is.Null);
        }

        /// <summary>With patrols about the nearest by road is lent; with none a unit enters 40-190 m out. Either is there inside 45 s.</summary>
        [TestCase(2)]
        [TestCase(0)]
        public void OneStarDispatchesAUnitThatReachesTheSuspectAndPutsAnOfficerOut(int patrols)
        {
            using var w = new World { Patrols = patrols };
            int deployed = 0;
            w.Force.Deploy += (_, x, z, __) => { deployed++; Assert.That(Hyp(x - w.Player.X, z - w.Player.Z), Is.LessThan(PoliceRules.DeployRange)); };
            w.Run(45, () => w.Wanted(1), () => deployed > 0);
            var unit = w.Force.Units.FirstOrDefault(u => u.Responding);
            Assert.That(unit, Is.Not.Null, "a unit responds");
            var car = w.Force.Car(unit);
            TestContext.Progress.WriteLine($"{unit} at {w.Now:0.0} s, {Hyp(car.Pose.X - w.Player.X, car.Pose.Z - w.Player.Z):0.0} m from the suspect");
            Assert.That(unit.Arrived, Is.True, "arrived");
            Assert.That(deployed, Is.EqualTo(1), "an officer out");
            Assert.That(car.Role, Is.EqualTo(PoliceForce.UnitRole));
            Assert.That(car.Siren, Is.True);
            Assert.That(w.Force.Responding, Is.LessThanOrEqualTo(1), "one star calls one unit");
        }

        /// <summary>A unit sent from 300 m out closes in along the roads and pulls up 9-25 m from a suspect on the road, then the officer gets out.</summary>
        [Test]
        public void AUnitFrom300MetresPullsUpWithin25MetresOfTheSuspect()
        {
            using var w = new World { Patrols = 0 };
            var from = w.Traffic.Network.Lanes.Where(l => !w.Traffic.Network.IsClosed(l.Id))
                .Select(l => (lane: l, at: TrafficGraph.SampleArc(l, l.Length * 0.5)))
                .OrderBy(x => Math.Abs(Hyp(x.at.X - w.Player.X, x.at.Z - w.Player.Z) - 300)).First();
            double deployedAt = double.NaN;
            PoliceUnit unit = null;
            double Gap() { var c = w.Force.Car(unit); return Hyp(c.Pose.X - w.Player.X, c.Pose.Z - w.Player.Z); }
            w.Force.Deploy += (u, __, ___, ____) => { if (u == unit) deployedAt = Gap(); };
            // the stars, but no dispatch of its own: the window round the suspect is 40-190 m
            var situation = new Func<PoliceSituation>(() => { var s = w.Wanted(1); s.MaxUnits = 1; return s; });
            w.Run(0.1, situation);
            unit = w.Force.SendFrom(from.lane.Id, from.lane.Length * 0.5);
            Assert.That(unit, Is.Not.Null);
            TestContext.Progress.WriteLine($"sent from {Gap():0} m");
            bool closed = false;
            w.Run(90, situation, () => { closed |= unit.Closing; return !double.IsNaN(deployedAt); });
            var car = w.Force.Car(unit);
            TestContext.Progress.WriteLine($"{unit} at {w.Now:0.0} s, {Gap():0.0} m from the suspect, path wrong way {unit.Path?.WrongWay:0} m, steered {w.Traffic.SteeredSteps}");
            Assert.That(closed, Is.True, "it closed in off its lane");
            Assert.That(deployedAt, Is.InRange(8.0, 25.0), "pulled up 8-25 m from him when the officer got out");
            Assert.That(car.Speed, Is.LessThan(0.5), "standing");
        }

        /// <summary>0.5.0: a car's room ahead to another car: in its line, beside it, behind it, crosswise.</summary>
        [Test]
        public void RoomAheadKeepsTheGapToACarInTheLine()
        {
            const double L = 4.8, W = 2.3, Gap = PoliceRules.UnitGap;
            // nose to nose, 20 m centre to centre: 20 - 4.8 - gap
            Assert.That(PoliceForce.Room(0, 0, 0, L, W, 0, 20, Math.PI, L, W, Gap), Is.EqualTo(20 - L - Gap).Within(1e-9));
            // a little to one side: still in the way
            Assert.That(PoliceForce.Room(0, 0, 0, L, W, 1.5, 20, Math.PI, L, W, Gap), Is.EqualTo(20 - L - Gap).Within(1e-9));
            // a lane and more beside it: clear
            Assert.That(PoliceForce.Room(0, 0, 0, L, W, W + Gap + 0.1, 20, 0, L, W, Gap), Is.EqualTo(double.PositiveInfinity));
            // behind: never in the way
            Assert.That(PoliceForce.Room(0, 0, 0, L, W, 0, -8, 0, L, W, Gap), Is.EqualTo(double.PositiveInfinity));
            // crosswise ahead: its width counts along the line, not its length
            Assert.That(PoliceForce.Room(0, 0, 0, L, W, 0, 12, Math.PI / 2, L, W, Gap), Is.EqualTo(12 - L / 2 - W / 2 - Gap).Within(1e-9));
            // already too near: below zero
            Assert.That(PoliceForce.Room(0, 0, 0, L, W, 0, 6, Math.PI, L, W, Gap), Is.LessThan(0));
        }

        /// <summary>0.5.1: only the units pulling up round the suspect keep the gap; a patrol car or a unit far out is passed like any car.</summary>
        [Test]
        public void OnlyUnitsAtTheSceneKeepTheGap()
        {
            Assert.That(PoliceForce.AtTheScene(true, 15), Is.True);
            Assert.That(PoliceForce.AtTheScene(false, 15), Is.False, "a patrol car in the line");
            Assert.That(PoliceForce.AtTheScene(true, PoliceRules.DeployRange + 1), Is.False, "a unit held up far out");
        }

        /// <summary>
        /// 0.5.0: two units closing in on one suspect from either way along the same road (they came in nose to nose, nearly touching)
        /// stand with at least 2 m between their outlines, never one inside the other.
        /// </summary>
        [Test]
        public void TwoUnitsClosingInStandApart()
        {
            using var w = new World { Patrols = 0 };
            var situation = new Func<PoliceSituation>(() => { var s = w.Wanted(3); s.MaxUnits = 2; return s; });
            w.Run(0.1, situation);
            // both sent from lanes 60-110 m out on either side of him
            var lanes = w.Traffic.Network.Lanes.Where(l => !w.Traffic.Network.IsClosed(l.Id))
                .Select(l => (lane: l, at: TrafficGraph.SampleArc(l, l.Length * 0.5)))
                .Where(x => { double d = Hyp(x.at.X - w.Player.X, x.at.Z - w.Player.Z); return d > 60 && d < 110; })
                .OrderBy(x => Math.Atan2(x.at.X - w.Player.X, x.at.Z - w.Player.Z)).ToList();
            Assert.That(lanes.Count, Is.GreaterThan(1));
            var a = w.Force.SendFrom(lanes[0].lane.Id, lanes[0].lane.Length * 0.5);
            var b = w.Force.SendFrom(lanes[lanes.Count / 2].lane.Id, lanes[lanes.Count / 2].lane.Length * 0.5);
            Assert.That(a, Is.Not.Null);
            Assert.That(b, Is.Not.Null);
            double least = double.PositiveInfinity;
            w.Run(60, situation, () =>
            {
                least = Math.Min(least, Apart(w.Force.Car(a), w.Force.Car(b)));
                return a.PulledUp && b.PulledUp;
            });
            for (int i = 0; i < 60; i++) { w.Run(0.05, situation); least = Math.Min(least, Apart(w.Force.Car(a), w.Force.Car(b))); }
            TestContext.Progress.WriteLine($"{a} / {b} at {w.Now:0.0} s: {Apart(w.Force.Car(a), w.Force.Car(b)):0.00} m apart, least {least:0.00} m");
            Assert.That(least, Is.GreaterThanOrEqualTo(2.0), "at least 2 m between the two cars' outlines all the way in");
        }

        /// <summary>
        /// 0.7.2: a car whose crew all fell still keeps the next unit off: one sent up the same road after it was emptied stands at
        /// least 2 m short of it (0.7.0 dropped it from the gap with its closing, and the next car pulled up inside it).
        /// </summary>
        [Test]
        public void TheNextUnitStandsClearOfAnEmptiedCar()
        {
            using var w = new World { Patrols = 0 };
            var situation = new Func<PoliceSituation>(() => { var s = w.Wanted(3); s.MaxUnits = 2; return s; });
            w.Run(0.1, situation);
            var lane = w.Traffic.Network.Lanes.Where(l => !w.Traffic.Network.IsClosed(l.Id))
                .Select(l => (lane: l, at: TrafficGraph.SampleArc(l, l.Length * 0.5)))
                .Where(x => { double d = Hyp(x.at.X - w.Player.X, x.at.Z - w.Player.Z); return d > 60 && d < 110; })
                .OrderBy(x => Math.Atan2(x.at.X - w.Player.X, x.at.Z - w.Player.Z)).First().lane;
            var a = w.Force.SendFrom(lane.Id, lane.Length * 0.5);
            Assert.That(a, Is.Not.Null);
            w.Run(60, situation, () => a.PulledUp);
            Assert.That(a.PulledUp, Is.True, "the first unit pulled up");
            while (!a.Abandoned) w.Force.Fallen(a);
            var b = w.Force.SendFrom(lane.Id, lane.Length * 0.5);
            Assert.That(b, Is.Not.Null);
            double least = double.PositiveInfinity;
            w.Run(60, situation, () => { least = Math.Min(least, Apart(w.Force.Car(a), w.Force.Car(b))); return b.PulledUp; });
            for (int i = 0; i < 60; i++) { w.Run(0.05, situation); least = Math.Min(least, Apart(w.Force.Car(a), w.Force.Car(b))); }
            TestContext.Progress.WriteLine($"{a} / {b} at {w.Now:0.0} s: {Apart(w.Force.Car(a), w.Force.Car(b)):0.00} m apart, least {least:0.00} m");
            Assert.That(least, Is.GreaterThanOrEqualTo(2.0), "at least 2 m between the emptied car and the next unit all the way in");
        }

        /// <summary>The least distance between two cars' outlines (m; 0 when they overlap), from points round each outline.</summary>
        static double Apart(TrafficCar a, TrafficCar b)
        {
            var pa = Outline(a);
            var pb = Outline(b);
            if (pa.Any(p => Inside(b, p)) || pb.Any(p => Inside(a, p))) return 0;
            double least = double.PositiveInfinity;
            foreach (var p in pa) foreach (var q in pb) least = Math.Min(least, Hyp(p.x - q.x, p.z - q.z));
            return least;
        }

        static double Len(TrafficCar c) => double.IsNaN(c.Length) ? TrafficModel.CarLength : c.Length;
        static double Wid(TrafficCar c) => double.IsNaN(c.Width) ? PoliceRules.UnitWidth : c.Width;

        static (double x, double z)[] Outline(TrafficCar c)
        {
            double fx = Math.Sin(c.Pose.Yaw), fz = Math.Cos(c.Pose.Yaw), hl = Len(c) / 2, hw = Wid(c) / 2;
            var list = new System.Collections.Generic.List<(double, double)>();
            for (int i = 0; i <= 20; i++)
            {
                double t = -1 + i / 10.0;
                list.Add((c.Pose.X + fx * hl * t + fz * hw, c.Pose.Z + fz * hl * t - fx * hw));
                list.Add((c.Pose.X + fx * hl * t - fz * hw, c.Pose.Z + fz * hl * t + fx * hw));
                list.Add((c.Pose.X + fx * hl + fz * hw * t, c.Pose.Z + fz * hl - fx * hw * t));
                list.Add((c.Pose.X - fx * hl + fz * hw * t, c.Pose.Z - fz * hl - fx * hw * t));
            }
            return list.ToArray();
        }

        static bool Inside(TrafficCar c, (double x, double z) p)
        {
            double dx = p.x - c.Pose.X, dz = p.z - c.Pose.Z, fx = Math.Sin(c.Pose.Yaw), fz = Math.Cos(c.Pose.Yaw);
            return Math.Abs(dx * fx + dz * fz) < Len(c) / 2 && Math.Abs(dx * fz - dz * fx) < Wid(c) / 2;
        }

        /// <summary>A unit held up by something in its way near the suspect (under 45 m) counts as there after 5 s and the officer runs the rest.</summary>
        [Test]
        public void AUnitBlockedNearTheSuspectPutsTheOfficerOutToRun()
        {
            using var w = new World { Patrols = 0 };
            int deployed = 0;
            w.Force.Deploy += (_, __, ___, ____) => deployed++;
            PoliceUnit unit = null;
            double Gap() { var c = w.Force.Car(unit); return Hyp(c.Pose.X - w.Player.X, c.Pose.Z - w.Player.Z); }
            w.Run(60, () => w.Wanted(1), () => (unit = w.Force.Units.FirstOrDefault(u => u.Responding)) != null && unit.Closing && Gap() < 42 && Gap() > PoliceRules.ArriveNear + 6 && w.Force.Car(unit).Speed > 1);
            Assert.That(unit, Is.Not.Null, "a unit responds");
            Assert.That(unit.Arrived, Is.False);
            double at = Gap();
            Wall(w, w.Force.Car(unit), 7);
            w.Run(PoliceRules.StuckAfter + 3, () => w.Wanted(1), () => deployed > 0);
            TestContext.Progress.WriteLine($"{unit} held {at:0.0} m out ({Gap():0.0} m now), officer out at {w.Now:0.0} s");
            Assert.That(unit.Arrived, Is.True, "there, as far as it can get");
            Assert.That(deployed, Is.EqualTo(1), "the officer runs the rest");
        }

        /// <summary>
        /// 0.4.0: the suspect unseen, the police search the wanted area: the units drive from one road point in it to the next (several,
        /// all inside the area), lights on, no siren, slowly; now and then an officer gets out to check on foot and the check ends.
        /// No unit drives to where the suspect really is (40 m+ off the area's centre, outside it).
        /// </summary>
        [Test]
        public void AnUnseenSuspectIsSearchedForOnRoadPointsInTheArea()
        {
            using var w = new World { Patrols = 0 };
            var away = w.Traffic.Network.Lanes.Where(l => !w.Traffic.Network.IsClosed(l.Id))
                .Select(l => TrafficGraph.SampleArc(l, l.Length * 0.5))
                .OrderBy(p => Math.Abs(Hyp(p.X - w.Player.X, p.Z - w.Player.Z) - 140)).First();
            const double radius = 90;
            var points = new System.Collections.Generic.List<(double x, double z)>();
            int deployed = 0, checks = 0;
            w.Force.SearchPoint += u => points.Add((u.SearchX, u.SearchZ));
            w.Force.Deploy += (u, x, z, _) => { deployed++; Assert.That(u.Checking, Is.True, "out to check"); };
            w.Force.CheckDone += u => { checks++; w.Force.Recall(u); };
            double nearestToHim = double.PositiveInfinity;
            bool siren = false;
            var situation = new Func<PoliceSituation>(() =>
            {
                var s = w.Wanted(2);
                s.Pursuit = false;
                s.Searching = true; s.AreaX = w.Player.X; s.AreaZ = w.Player.Z; s.AreaRadius = radius;
                s.PlayerX = w.Player.X; s.PlayerZ = w.Player.Z; // the host passes what the police know, never where he is
                return s;
            });
            w.Run(180, () =>
            {
                foreach (var u in w.Force.Units)
                {
                    if (!u.Responding) continue;
                    var c = w.Force.Car(u);
                    nearestToHim = Math.Min(nearestToHim, Hyp(c.Pose.X - away.X, c.Pose.Z - away.Z));
                    siren |= u.Searching && (u.Siren || c.Siren);
                }
                return situation();
            }, () => points.Count >= 4 && checks > 0);
            TestContext.Progress.WriteLine($"{points.Count} points searched by {w.Now:0} s, {deployed} checks on foot ({checks} done); nearest to him {nearestToHim:0} m; units [{string.Join(", ", w.Force.Units)}]");
            Assert.That(points.Count, Is.GreaterThanOrEqualTo(4), "road points searched");
            foreach (var p in points) Assert.That(Hyp(p.x - w.Player.X, p.z - w.Player.Z), Is.LessThanOrEqualTo(radius + 1), "inside the area");
            Assert.That(points.Select(p => (Math.Round(p.x), Math.Round(p.z))).Distinct().Count(), Is.GreaterThanOrEqualTo(3), "different points");
            Assert.That(siren, Is.False, "no siren while searching");
            Assert.That(deployed, Is.GreaterThan(0), "an officer out to check on foot");
            Assert.That(checks, Is.GreaterThan(0), "the check ended");
            foreach (var u in w.Force.Units.Where(u => u.Responding))
            {
                Assert.That(u.Lights, Is.True);
                Assert.That(w.Force.Car(u).Pursuit.Pace, Is.EqualTo(PoliceRules.SearchPace));
            }
        }

        /// <summary>0.4.0: seen again, the search ends: the units leave their points and respond to where he is (siren back on).</summary>
        [Test]
        public void ASearchEndsWhenTheSuspectIsSeenAgain()
        {
            using var w = new World { Patrols = 0 };
            bool searching = true;
            var situation = new Func<PoliceSituation>(() =>
            {
                var s = w.Wanted(1);
                s.Searching = searching; s.Pursuit = !searching; s.AreaX = w.Player.X; s.AreaZ = w.Player.Z; s.AreaRadius = 80;
                return s;
            });
            w.Run(40, situation, () => w.Force.Units.Any(u => u.Searching && u.HasSearch));
            var unit = w.Force.Units.First(u => u.Responding);
            Assert.That(unit.Searching, Is.True);
            searching = false;
            w.Run(1, situation);
            Assert.That(unit.Searching, Is.False);
            Assert.That(unit.Siren, Is.True);
            Assert.That(w.Force.Car(unit).Pursuit.Pace, Is.EqualTo(PoliceRules.PursuitPace));
        }

        /// <summary>
        /// 0.7.0 (the owner's playtest at three to five stars: one car put out officer after officer as each was shot, eight from one car):
        /// every officer killed as soon as he is out, for three minutes. Each car puts out its own crew once (one or two) and no more; a car
        /// whose crew fell stands empty, out of the response, halted; new cars come in its place, never more responding than the stars call.
        /// </summary>
        [Test]
        public void KilledOfficersAreNotRefilledFromTheirCar()
        {
            using var w = new World { Patrols = 0 };
            var outOf = new System.Collections.Generic.Dictionary<PoliceUnit, int>();
            var dead = new System.Collections.Generic.List<(PoliceUnit unit, double at)>();
            int abandoned = 0, maxResponding = 0;
            w.Force.Deploy += (u, __, ___, ____) => { outOf[u] = outOf.TryGetValue(u, out int n) ? n + 1 : 1; dead.Add((u, w.Now + 1.5)); };
            w.Force.Abandon += u =>
            {
                abandoned++;
                Assert.That(u.Responding, Is.False, "an empty car is out of the response");
                Assert.That(w.Force.Car(u).Role, Is.EqualTo(PoliceForce.PatrolRole));
            };
            var situation = new Func<PoliceSituation>(() =>
            {
                // each officer shot dead 1.5 s after he is out
                for (int i = dead.Count - 1; i >= 0; i--)
                    if (w.Now >= dead[i].at) { w.Force.Fallen(dead[i].unit); dead.RemoveAt(i); }
                maxResponding = Math.Max(maxResponding, w.Force.Responding);
                return w.Wanted(3);
            });
            w.Run(180, situation);
            TestContext.Progress.WriteLine($"{outOf.Count} car(s), {outOf.Values.Sum()} officer(s) out, {abandoned} car(s) left empty; most responding {maxResponding}; " +
                string.Join(", ", outOf.Select(kv => $"{kv.Key.Id} crew {kv.Key.Crew}: {kv.Value} out")));
            Assert.That(outOf.Count, Is.GreaterThan(0), "units came and put officers out");
            foreach (var kv in outOf)
            {
                Assert.That(kv.Value, Is.LessThanOrEqualTo(kv.Key.Crew), $"{kv.Key.Id}: no more officers out of a car than its crew");
                Assert.That(kv.Key.Crew, Is.InRange(1, 2));
            }
            Assert.That(abandoned, Is.GreaterThan(0), "a car whose crew fell is left empty");
            Assert.That(maxResponding, Is.LessThanOrEqualTo(w.Wanted(3).MaxUnits), "never more cars responding than the stars call");
            foreach (var u in w.Force.Units.Where(u => u.Abandoned))
            {
                var car = w.Force.Car(u);
                Assert.That(Math.Abs(car.Speed), Is.LessThan(0.3), $"{u.Id}: the empty car stands");
                Assert.That(u.Responding || u.Siren || u.Lights, Is.False);
            }
            Assert.That(outOf.Count, Is.GreaterThan(1), "new cars come in the place of the emptied ones");
            Assert.That(outOf.Count, Is.LessThanOrEqualTo(w.Wanted(3).MaxUnits + PoliceRules.Reinforcements(3, w.Wanted(3).MaxUnits)), "but not for ever: the stars' cars and a few more");
            Assert.That(w.Force.Emptied, Is.LessThanOrEqualTo(w.Wanted(3).MaxUnits + PoliceRules.Reinforcements(3, w.Wanted(3).MaxUnits)));
        }

        /// <summary>0.7.0: a crew of two both get out, the second a moment after the first; one killed and the other recalled, the car
        /// drives on with one aboard and puts only him out next time.</summary>
        [Test]
        public void ACrewOfTwoGetsOutOnceEach()
        {
            Assert.That(Enumerable.Range(0, 200).Select(i => PoliceRules.CrewOf("traffic-" + i)).Distinct().OrderBy(n => n), Is.EqualTo(new[] { 1, 2 }), "crews of one and of two");
            var unit = new PoliceUnit { Id = "u", Crew = 2 };
            Assert.That(unit.Aboard, Is.EqualTo(2));
            unit.Officers = 2;
            Assert.That(unit.Aboard, Is.EqualTo(0));
            using var w = new World { Patrols = 0 };
            var times = new System.Collections.Generic.List<(PoliceUnit u, double t)>();
            w.Force.Deploy += (u, __, ___, ____) => times.Add((u, w.Now));
            w.Run(60, () => w.Wanted(1), () => times.Count > 0);
            Assert.That(times.Count, Is.EqualTo(1));
            var first = times[0].u;
            first.Crew = 2; // whatever its id gave it
            w.Run(PoliceRules.SecondOut + 0.3, () => w.Wanted(1));
            Assert.That(times.Count(x => x.u == first), Is.EqualTo(2), "the second of the crew out too");
            Assert.That(times[1].t - times[0].t, Is.InRange(PoliceRules.SecondOut - 0.06, PoliceRules.SecondOut + 0.11));
            w.Force.Fallen(first);
            Assert.That(first.Abandoned, Is.False);
            Assert.That(first.Officers, Is.EqualTo(1));
            w.Run(5, () => w.Wanted(1));
            Assert.That(times.Count(x => x.u == first), Is.EqualTo(2), "the fallen officer is not replaced");
            w.Force.Fallen(first);
            Assert.That(first.Abandoned, Is.True);
            Assert.That(first.Responding, Is.False);
            w.Run(10, () => w.Wanted(1));
            Assert.That(times.Count(x => x.u == first), Is.EqualTo(2), "nobody out of the empty car");
        }

        /// <summary>0.7.1: a car whose crew fell stays exactly where it stood (no snap back onto its lane once its steering goal is
        /// dropped), stationary, and is still there ten seconds on.</summary>
        [Test]
        public void AnEmptiedCarStaysWhereItStood()
        {
            using var w = new World { Patrols = 0 };
            PoliceUnit unit = null;
            w.Force.Deploy += (u, __, ___, ____) => unit ??= u;
            w.Run(60, () => w.Wanted(1), () => unit != null);
            Assert.That(unit, Is.Not.Null, "a unit came and put an officer out");
            w.Run(PoliceRules.SecondOut + 0.3, () => w.Wanted(1));
            for (int i = 0; i < unit.Crew && !unit.Abandoned; i++) w.Force.Fallen(unit);
            Assert.That(unit.Abandoned, Is.True);
            var car = w.Force.Car(unit);
            double x = car.Pose.X, z = car.Pose.Z, yaw = car.Pose.Yaw;
            w.Run(10, () => w.Wanted(1));
            car = w.Force.Car(unit);
            Assert.That(car, Is.Not.Null, "still there");
            Assert.That(car.Stationary, Is.True);
            Assert.That(Math.Abs(car.Pose.X - x) + Math.Abs(car.Pose.Z - z), Is.LessThan(0.05), "it did not move");
            Assert.That(Math.Abs(car.Pose.Yaw - yaw), Is.LessThan(0.01), "nor turn");
        }

        /// <summary>0.7.1: the second of a crew steps out only after the first got out on arrival: an officer out on a search check (or
        /// one back in) leaves no stale time behind for the second.</summary>
        [Test]
        public void OnlyAnArrivalArmsTheSecondOfACrew()
        {
            Assert.That(new PoliceUnit().NextOut, Is.EqualTo(double.PositiveInfinity));
            using var w = new World { Patrols = 0 };
            PoliceUnit unit = null;
            w.Force.Deploy += (u, __, ___, ____) => unit ??= u;
            w.Run(60, () => w.Wanted(1), () => unit != null);
            Assert.That(unit, Is.Not.Null);
            unit.Crew = 2;
            Assert.That(unit.NextOut, Is.LessThan(double.PositiveInfinity), "armed by the first one out");
            w.Force.Recall(unit);
            Assert.That(unit.Officers, Is.EqualTo(0));
            Assert.That(unit.NextOut, Is.EqualTo(double.PositiveInfinity), "back in: nothing armed");
        }

        /// <summary>0.7.1: the cars sent in place of emptied ones are bounded by the tier as well as the stars.</summary>
        [Test]
        public void ReinforcementsAreBoundedByTheTier()
        {
            Assert.That(PoliceRules.Reinforcements(0, 8), Is.EqualTo(0));
            Assert.That(PoliceRules.Reinforcements(5, 8), Is.EqualTo(PoliceRules.Reinforcements(5)));
            Assert.That(PoliceRules.Reinforcements(5, 2), Is.EqualTo(2));
            Assert.That(PoliceRules.Reinforcements(3, 0), Is.EqualTo(1));
            for (int stars = 1; stars <= 6; stars++)
                for (int units = 1; units <= 8; units++)
                    Assert.That(PoliceRules.Reinforcements(stars, units), Is.InRange(1, Math.Min(units, PoliceRules.Reinforcements(stars))));
        }

        /// <summary>Held up far from the suspect (over 45 m) it does not count as there: it keeps its officer in.</summary>
        [Test]
        public void AUnitBlockedFarOutKeepsTrying()
        {
            using var w = new World { Patrols = 0 };
            int deployed = 0;
            w.Force.Deploy += (_, __, ___, ____) => deployed++;
            PoliceUnit unit = null;
            double Gap() { var c = w.Force.Car(unit); return Hyp(c.Pose.X - w.Player.X, c.Pose.Z - w.Player.Z); }
            w.Run(60, () => w.Wanted(1), () => (unit = w.Force.Units.FirstOrDefault(u => u.Responding)) != null && unit.Closing && Gap() > 70 && w.Force.Car(unit).Speed > 1);
            Assert.That(unit, Is.Not.Null, "a unit closing in from afar");
            Wall(w, w.Force.Car(unit), 7);
            w.Run(PoliceRules.StuckAfter * 2, () => w.Wanted(1));
            TestContext.Progress.WriteLine($"{unit} {Gap():0.0} m out");
            Assert.That(unit.Arrived, Is.False);
            Assert.That(deployed, Is.EqualTo(0));
        }

        /// <summary>Obstacles across the road <paramref name="ahead"/> m in front of a car, every 2 m over 16 m: nothing gets by.</summary>
        static void Wall(World w, TrafficCar car, double ahead)
        {
            double fx = Math.Sin(car.Pose.Yaw), fz = Math.Cos(car.Pose.Yaw);
            for (int i = -4; i <= 4; i++)
            {
                double x = car.Pose.X + fx * ahead + fz * i * 2, z = car.Pose.Z + fz * ahead - fx * i * 2;
                var block = new SpatialAgent { Id = "wall-" + i, Kind = "barrier", Obstacle = true, Stationary = true, Pose = new TrafficPose(x, z, 0) { Y = car.Pose.Y, HasY = car.Pose.HasY } };
                w.Scheduler.Spatial.Set(block.Id, x, z, block);
            }
        }

        /// <summary>The roads either way: a path from any lane to any other, wrong-way stretches included, from end to end.</summary>
        [Test]
        public void RoadPathsJoinTheCityEitherWay()
        {
            using var w = new World();
            var paths = w.Force.Paths;
            var lanes = w.Traffic.Network.Lanes;
            var rng = new Random(3);
            int joined = 0, found = 0;
            for (int i = 0; i < 60; i++)
            {
                var a = lanes[rng.Next(lanes.Count)];
                var b = lanes[rng.Next(lanes.Count)];
                // the golden graph's districts are not all joined: only pairs the traffic itself can drive between count
                if (w.Traffic.Network.Route(a.Id, b.Id) == null) continue;
                joined++;
                var pa = TrafficGraph.SampleArc(a, a.Length / 2);
                var pb = TrafficGraph.SampleArc(b, b.Length / 3);
                var path = paths.Find(pa.X, pa.Z, pa.Yaw + Math.PI, pb.X, pb.Z);
                if (path == null) continue;
                found++;
                Assert.That(Hyp(path.Points[0].X - pa.X, path.Points[0].Z - pa.Z), Is.LessThan(4.5), "starts at the car (its lane or the one beside)");
                Assert.That(Hyp(path.End.X - pb.X, path.End.Z - pb.Z), Is.LessThan(3.5), "ends at the road point (that lane or the one beside)");
                Assert.That(path.Length, Is.GreaterThanOrEqualTo(Hyp(pa.X - pb.X, pa.Z - pb.Z) - 1));
                for (int k = 1; k < path.Points.Count; k++)
                    Assert.That(Hyp(path.Points[k].X - path.Points[k - 1].X, path.Points[k].Z - path.Points[k - 1].Z), Is.LessThan(RoadPaths.Spacing + 2.5), "no jumps");
            }
            Assert.That(joined, Is.GreaterThan(10));
            Assert.That(found, Is.EqualTo(joined), "wherever the traffic drives, the roads join either way");
        }

        [Test]
        public void SirenOnlyWhileRespondingAndBackOnPatrolWhenTheStarsClear()
        {
            using var w = new World();
            w.Run(4, () => w.Wanted(0));
            Assert.That(w.Force.SirenUnit, Is.Null, "no siren on patrol");
            w.Run(40, () => w.Wanted(2), () => w.Force.SirenUnit != null);
            Assert.That(w.Force.SirenUnit, Is.Not.Null, "a responding unit sounds within range");
            w.Run(1, () => w.Wanted(2, cooling: true));
            Assert.That(w.Force.Units.Any(u => u.Siren), Is.False, "silent while the level cools");
            int released = 0;
            w.Force.Released += _ => released++;
            w.Run(1, () => w.Wanted(0));
            Assert.That(released, Is.GreaterThan(0));
            foreach (var unit in w.Force.Units)
            {
                var car = w.Force.Car(unit);
                Assert.That(unit.Responding, Is.False);
                Assert.That(car.Role, Is.EqualTo(PoliceForce.PatrolRole));
                Assert.That(car.Pursuit, Is.Null);
                Assert.That(car.Response, Is.Null);
                Assert.That(car.Priority, Is.False);
            }
            w.Run(10, () => w.Wanted(0));
            Assert.That(w.Force.SirenUnit, Is.Null);
        }
    }
}
