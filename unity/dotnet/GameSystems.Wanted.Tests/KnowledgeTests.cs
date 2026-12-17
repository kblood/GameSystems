using System.Collections.Generic;
using GameSystems.Wanted;
using NUnit.Framework;

namespace GameSystems.Wanted.Tests
{
    /// <summary>0.4.0 knowledge mode: what the police know drives the state, the area and the description.</summary>
    public class KnowledgeTests
    {
        static readonly VehicleDescription Blue = VehicleDescription.Of("car-1", "mote_hatch", "Mote hatch", 0x2a4fb0);
        static readonly VehicleDescription Red = VehicleDescription.Of("car-2", "vireo_coupe", "Vireo coupe", 0xa1493d);
        static readonly Witness Officer = new Witness("officer-1", 0.1, official: true);

        sealed class Run
        {
            public readonly WantedLevel Level = new WantedLevel(rangeScale: 2.2) { Knowledge = true };
            public readonly WantedObservation Seen = new WantedObservation { HasPosition = true };
            public double Now;
            public readonly List<WantedState> States = new List<WantedState>();
            public readonly List<bool> Broken = new List<bool>();
            public Run()
            {
                Level.StateChanged += States.Add;
                Level.DescriptionBroken += Broken.Add;
            }
            public void At(double x, double z, VehicleDescription car = null, string look = "jacket-tan")
            {
                Seen.Position = new WantedPoint(x, 0, z);
                Seen.Vehicle = car;
                Seen.Look = look;
            }
            public void Step(double seconds, System.Action each = null)
            {
                for (double end = Now + seconds; Now < end - 1e-9;)
                {
                    Now += 0.05;
                    each?.Invoke();
                    Level.Tick(Now, Seen);
                }
            }
            /// <summary>A carjack reported where he stands, his car and clothes described.</summary>
            public void Report(VehicleDescription car)
            {
                Level.Crime(Crimes.Carjack, Seen.Position, new[] { Officer }, Now, car, 0, Seen.Look, true);
                Step(0.3);
            }
        }

        [Test]
        public void AReportSendsThePoliceToThePlaceNotThePursuit()
        {
            var r = new Run();
            r.At(0, 0, Blue);
            r.Report(Blue);
            Assert.AreEqual(1, r.Level.Stars);
            Assert.AreEqual(WantedState.Reported, r.Level.State);
            Assert.IsFalse(r.Level.Identified);
            Assert.AreEqual("jacket-tan", r.Level.Look);
            Assert.AreSame(Blue, r.Level.Description);
            Assert.AreEqual(88, r.Level.AreaRadius, 1, "40 m x 2.2 to begin");
            // he moves 60 m off: the police still go to the place of the report, nobody knows where he is now
            r.At(60, 0, Blue);
            r.Step(2);
            Assert.AreEqual(0, r.Level.LastSeen.Value.X, 1e-9);
            // a unit gets there: the search begins
            r.Level.OnScene(r.Now);
            r.Step(0.1);
            Assert.AreEqual(WantedState.Search, r.Level.State);
            Assert.Greater(r.Level.AreaRadius, 88, "the area grows unseen");
        }

        [Test]
        public void AnIdentificationIsAPursuitAndLosingHimASearch()
        {
            var r = new Run();
            r.At(0, 0, Blue);
            r.Report(Blue);
            r.At(30, 10, Blue);
            r.Step(1, () => r.Level.Identify("unit-1", r.Seen.Position, Blue, "jacket-tan", 0.5, r.Now, false));
            Assert.AreEqual(WantedState.Pursuit, r.Level.State);
            Assert.IsTrue(r.Level.Identified);
            Assert.AreEqual(30, r.Level.AreaCentre.Value.X, 1e-6);
            r.Step(1);
            Assert.AreEqual(WantedState.Search, r.Level.State, "lost sight");
            Assert.IsFalse(r.Level.Identified);
            // the area drifts along his heading
            r.Step(10);
            Assert.Greater(r.Level.AreaCentre.Value.X, 30);
        }

        [Test]
        public void ACarSwappedUnseenBreaksTheDescriptionAndOnFootTheClothesStillMatch()
        {
            var r = new Run();
            r.At(0, 0, Blue);
            r.Report(Blue);
            Assert.IsTrue(r.Level.Matches(Blue, "jacket-tan"));
            r.At(5, 0, Red);
            r.Step(0.2);
            Assert.IsTrue(r.Level.ChangedDescription, "another car, unseen");
            Assert.IsFalse(r.Level.Matches(Red, "jacket-tan"));
            Assert.AreEqual(new List<bool> { true }, r.Broken);
            r.At(5, 0, null);
            r.Step(0.2);
            Assert.IsFalse(r.Level.ChangedDescription, "on foot his clothes give him away");
            r.At(5, 0, null, "hoodie-grey");
            r.Step(0.2);
            Assert.IsTrue(r.Level.ChangedDescription, "and changed clothes, unseen");
        }

        [Test]
        public void SeenSwitchingCarsTheNewCarIsTheWantedOne()
        {
            var r = new Run();
            r.At(0, 0, Blue);
            r.Report(Blue);
            VehicleDescription said = null;
            r.Level.DescriptionChanged += (car, _) => said = car;
            r.At(5, 0, Red);
            r.Step(0.5, () => r.Level.Identify("unit-1", r.Seen.Position, r.Seen.Vehicle, r.Seen.Look, null, r.Now, false));
            Assert.AreSame(Red, r.Level.Description);
            Assert.AreSame(Red, said);
            Assert.IsFalse(r.Level.ChangedDescription);
            Assert.AreEqual("jacket-tan", r.Level.Look, "clothes not seen from the car: kept");
        }

        [Test]
        public void OutsideTheAreaUnseenTheStarsCoolAndInsideTheyStay()
        {
            var r = new Run();
            r.At(0, 0);
            r.Report(null);
            r.Level.OnScene(r.Now);
            r.Step(20);
            Assert.AreEqual(WantedState.Search, r.Level.State, "inside the area it is searched, not cooling");
            Assert.AreEqual(1, r.Level.Stars);
            r.At(250, 0);
            r.Step(0.2);
            Assert.AreEqual(WantedState.Cooling, r.Level.State, "unseen 12 s+ and outside");
            r.Step(5);
            Assert.AreEqual(0, r.Level.Stars);
            Assert.AreEqual(WantedState.Clear, r.Level.State);
            Assert.AreEqual(0, r.Level.AreaRadius);
            Assert.IsNull(r.Level.Look);
        }

        [Test]
        public void AHeardShotMovesTheArea()
        {
            var r = new Run();
            r.At(0, 0);
            r.Report(null);
            r.Level.OnScene(r.Now);
            r.Step(5);
            r.Level.Heard(new WantedPoint(150, 0, 40), r.Now);
            r.Step(0.1);
            Assert.AreEqual(150, r.Level.AreaCentre.Value.X, 1e-6);
            Assert.AreEqual(WantedState.Search, r.Level.State);
            Assert.AreEqual(88, r.Level.AreaRadius, 1, "small again");
        }

        [Test]
        public void ACrimeOnlyHeardDescribesNothing()
        {
            var r = new Run();
            r.At(0, 0, Blue);
            r.Level.Crime(Crimes.Gunshot, r.Seen.Position, new[] { Officer }, r.Now, Blue, 0, "jacket-tan", described: false);
            r.Step(0.3);
            Assert.AreEqual(1, r.Level.Stars);
            Assert.IsNull(r.Level.Description);
            Assert.IsNull(r.Level.Look);
            Assert.IsFalse(r.Level.Matches(Blue, "jacket-tan"));
        }

        [Test]
        public void WithoutKnowledgeTheBrowserRulesStay()
        {
            var level = new WantedLevel(rangeScale: 2.2);
            var seen = new WantedObservation { HasPosition = true, Position = new WantedPoint(0, 0, 0) };
            level.Crime(Crimes.Carjack, seen.Position, new[] { Officer }, 0);
            level.Tick(0.5, seen);
            Assert.AreEqual(WantedState.Pursuit, level.State, "the browser's 2 s of pursuit after a report");
        }

        [Test]
        public void ABrokenDescriptionCoolsOnlyAfterTheyHaveSearched()
        {
            var r = new Run();
            r.At(0, 0, Blue);
            r.Report(Blue);
            // into another car unseen, still inside the area, long before any unit gets there
            r.At(10, 0, Red);
            r.Step(25);
            Assert.IsTrue(r.Level.ChangedDescription);
            Assert.AreEqual(WantedState.Reported, r.Level.State, "nobody has looked yet: the stars stay");
            Assert.AreEqual(1, r.Level.Stars);
            // a unit on the scene: they search a while, then the trail goes cold
            r.Level.OnScene(r.Now);
            r.Step(1);
            Assert.AreEqual(WantedState.Search, r.Level.State);
            r.Step(r.Level.QuietSeconds * WantedLevel.BrokenQuietFactor - 2);
            Assert.AreEqual(WantedState.Search, r.Level.State, "still searching");
            r.Step(2);
            Assert.That(r.Level.State, Is.EqualTo(WantedState.Cooling).Or.EqualTo(WantedState.Clear), "searched long enough for someone who no longer looks like it");
        }
    }
}
