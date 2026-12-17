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

        /// <summary>A unit held in a jam within 120 m of the suspect does not wait for the road: after 6 s standing the officer gets out.</summary>
        [Test]
        public void AUnitStuckInAJamNearTheSuspectPutsTheOfficerOutToRun()
        {
            using var w = new World { Patrols = 0 };
            int deployed = 0;
            w.Force.Deploy += (_, __, ___, ____) => deployed++;
            PoliceUnit unit = null;
            double Gap() { var c = w.Force.Car(unit); return Hyp(c.Pose.X - w.Player.X, c.Pose.Z - w.Player.Z); }
            w.Run(45, () => w.Wanted(1), () => (unit = w.Force.Units.FirstOrDefault(u => u.Responding)) != null && Gap() < 110 && Gap() > PoliceRules.ArriveSeen + 4);
            Assert.That(unit, Is.Not.Null, "a unit responds");
            double at = Gap();
            Assert.That(at, Is.InRange(PoliceRules.ArriveSeen + 4, 110.0), "caught on the way in");
            w.Traffic.Halt(unit.Id, 30); // the jam
            w.Run(PoliceRules.StuckAfter + 2, () => w.Wanted(1), () => deployed > 0);
            TestContext.Progress.WriteLine($"{unit} held {at:0.0} m out, officer out at {w.Now:0.0} s");
            Assert.That(unit.Arrived, Is.True, "there, as far as it can get");
            Assert.That(deployed, Is.EqualTo(1), "the officer runs the rest");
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
