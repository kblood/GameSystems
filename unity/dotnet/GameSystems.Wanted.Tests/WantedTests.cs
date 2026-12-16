using System.Collections.Generic;
using GameSystems.Wanted;
using NUnit.Framework;

namespace GameSystems.Wanted.Tests
{
    public class CrimesTests
    {
        [Test]
        public void HeatAndStarsAreTheBrowsers()
        {
            Assert.AreEqual(36, Crimes.HeatOf(Crimes.Carjack));
            Assert.AreEqual(24, Crimes.HeatOf(Crimes.Gunshot));
            Assert.AreEqual(46, Crimes.HeatOf(Crimes.Killing));
            Assert.AreEqual(0, Crimes.HeatOf("jaywalking"));
            Assert.AreEqual(0, Crimes.Stars(19.9));
            Assert.AreEqual(1, Crimes.Stars(20));
            Assert.AreEqual(2, Crimes.Stars(52));
            Assert.AreEqual(5, Crimes.Stars(Crimes.MaxHeat));
            Assert.IsTrue(Crimes.VictimReports(Crimes.Carjack));
            Assert.IsFalse(Crimes.VictimReports(Crimes.Gunshot));
        }

        [Test]
        public void PoliceDemandPerStar()
        {
            Assert.AreEqual(0, WantedQuality.PlayerDemand(0, 5));
            Assert.AreEqual(2, WantedQuality.PlayerDemand(2, 5));
            Assert.AreEqual(4, WantedQuality.PlayerDemand(3, 5));
            Assert.AreEqual(2, WantedQuality.PlayerDemand(5, 2));
            Assert.AreEqual(5, WantedQuality.Of("HIGH").Units);
            Assert.AreEqual(1, WantedQuality.Of("MINIMAL").Officers);
        }

        [Test]
        public void DescribesCarsAsWitnessesDo()
        {
            var red = VehicleDescription.Of("car-1", "mote_hatch", "Mote hatch", "#a1493d");
            Assert.AreEqual("red", red.Color);
            Assert.AreEqual("black", VehicleDescription.PaintName(0x101010));
            Assert.AreEqual("white", VehicleDescription.PaintName(0xf0f0f0));
            Assert.AreEqual("blue", VehicleDescription.PaintName(0x2040c0));
            Assert.IsNull(VehicleDescription.Of("x", "mote_hatch", null, "red"));
            Assert.IsNull(VehicleDescription.Of("x", "", null, 0x101010));
            Assert.IsTrue(VehicleDescription.Matches(red, VehicleDescription.Of("car-2", "mote_hatch", "Mote", 0xa1493d)));
            Assert.IsFalse(VehicleDescription.Matches(red, VehicleDescription.Of("car-2", "vireo_coupe", "Vireo", 0xa1493d)));
            Assert.IsFalse(VehicleDescription.Matches(red, null));
        }
    }

    public class WantedLevelTests
    {
        static readonly WantedPoint Scene = new WantedPoint(0, 0, 0);
        static Witness Walker(string id = "walker-1", double delay = 1.5) => new Witness(id, delay);

        static WantedObservation At(double x, double z, VehicleDescription car = null, IReadOnlyList<WantedUnit> units = null) =>
            new WantedObservation { HasPosition = true, Position = new WantedPoint(x, 0, z), Vehicle = car, Units = units, Visible = (u, p) => true };

        [Test]
        public void AWitnessedCarjackGivesAStarOnlyAfterTheCall()
        {
            var w = new WantedLevel();
            var pending = new List<(Witness, double)>();
            var stars = new List<int>();
            w.ReportPending += (who, when) => pending.Add((who, when));
            w.StarsChanged += (s, h) => stars.Add(s);
            Assert.IsTrue(w.Crime(Crimes.Carjack, Scene, new[] { Walker() }, 10));
            Assert.AreEqual(1, pending.Count);
            Assert.AreEqual(11.5, pending[0].Item2, 1e-9);
            Assert.IsTrue(w.Active);
            Assert.AreEqual(1, w.PendingStars);
            w.Tick(11.4, At(0, 0));
            Assert.AreEqual(0, w.Stars, "not before the call");
            w.Tick(11.5, At(0, 0));
            Assert.AreEqual(1, w.Stars);
            Assert.AreEqual(36, w.Heat);
            Assert.AreEqual(WantedState.Pursuit, w.State);
            CollectionAssert.AreEqual(new[] { 1 }, stars);
            Assert.AreEqual(Scene, w.LastSeen.Value);
        }

        [Test]
        public void NoWitnessNoReport()
        {
            var w = new WantedLevel();
            Assert.IsFalse(w.Crime(Crimes.Carjack, Scene, new Witness[0], 0));
            Assert.IsFalse(w.Crime(Crimes.Carjack, Scene, new[] { new Witness(null, 1) }, 0));
            Assert.IsFalse(w.Crime(Crimes.Carjack, Scene, new[] { new Witness("mute", 1, canReport: false) }, 0));
            Assert.IsFalse(w.Crime("jaywalking", Scene, new[] { Walker() }, 0));
            w.Tick(5, At(0, 0));
            Assert.AreEqual(0, w.Stars);
            Assert.IsFalse(w.Active);
        }

        [Test]
        public void AWitnessWhoCannotCallAnyMoreReportsNothing()
        {
            var w = new WantedLevel();
            w.Crime(Crimes.Carjack, Scene, new[] { Walker() }, 0);
            var seen = At(0, 0);
            seen.ValidWitness = who => false;
            w.Tick(2, seen);
            Assert.AreEqual(0, w.Stars);
            Assert.AreEqual(0, w.PendingCount);
            // an official witness (an alarm, an officer) always gets through
            w.Crime(Crimes.Carjack, Scene, new[] { new Witness("alarm", 0.5, official: true) }, 3);
            w.Tick(4, seen);
            Assert.AreEqual(1, w.Stars);
        }

        [Test]
        public void TheFirstWitnessWhoCanReportIsTakenAndReportsAreNotDoubled()
        {
            var w = new WantedLevel();
            Assert.IsTrue(w.Crime(Crimes.Carjack, Scene, new[] { new Witness("a", 3, canReport: false), new Witness("b", 1) }, 0));
            Assert.IsFalse(w.Crime(Crimes.Carjack, Scene, new[] { new Witness("b", 1) }, 0.1), "same kind, same witness: pending already");
            Assert.IsTrue(w.Crime(Crimes.Gunshot, Scene, new[] { new Witness("b", 1) }, 0.1));
            Assert.IsFalse(w.Crime(Crimes.Gunshot, Scene, new[] { new Witness("c", 1) }, 0.2), "one pending gunshot report in all");
            w.Tick(2, At(0, 0));
            Assert.AreEqual(60, w.Heat);
            Assert.AreEqual(2, w.Stars);
            Assert.AreEqual(2, w.ReportedCount);
        }

        [Test]
        public void HeatIsCapped()
        {
            var w = new WantedLevel();
            for (int i = 0; i < 6; i++) w.Crime(Crimes.StoreRobbery, Scene, new[] { new Witness("alarm-" + i, 0, official: true) }, 0);
            w.Tick(0, At(0, 0));
            Assert.AreEqual(Crimes.MaxHeat, w.Heat);
            Assert.AreEqual(5, w.Stars);
        }

        [Test]
        public void StarsCoolOnlyOutsideTheEscapeRadiusAndUnseen()
        {
            var w = new WantedLevel(rangeScale: 2.2);
            Assert.AreEqual(56 * 2.2, w.EscapeRange, 1e-9);
            var states = new List<WantedState>();
            int escapes = 0;
            w.StateChanged += s => states.Add(s);
            w.Escaped += () => escapes++;
            w.Crime(Crimes.Carjack, Scene, new[] { Walker(delay: 0) }, 0);
            w.Tick(0, At(0, 0));
            Assert.AreEqual(WantedState.Pursuit, w.State);
            // still near the crime: searched for, never cooling, however long
            for (double t = 0.5; t <= 30; t += 0.5) w.Tick(t, At(20, 0));
            Assert.AreEqual(WantedState.Search, w.State);
            Assert.AreEqual(1, w.Stars);
            Assert.AreEqual(w.EscapeRange, w.SearchRadius, 1e-9);
            // outside the radius: lost (unseen for 12 s since the report long ago), 36 heat cools at 20/s below 20 in 0.8 s
            w.Tick(30.5, At(200, 0));
            Assert.AreEqual(WantedState.Cooling, w.State);
            Assert.AreEqual(26, w.Heat, 1e-9, "20 a second for the half second since the last step");
            Assert.AreEqual(1, w.Stars);
            w.Tick(31.0, At(200, 0));
            Assert.AreEqual(0, w.Stars);
            Assert.AreEqual(WantedState.Clear, w.State);
            Assert.AreEqual(1, escapes);
            Assert.IsNull(w.LastSeen);
            Assert.AreEqual(0, w.Heat);
            CollectionAssert.AreEqual(new[] { WantedState.Pursuit, WantedState.Search, WantedState.Cooling, WantedState.Clear }, states);
        }

        [Test]
        public void APoliceUnitInSightKeepsThePursuitAndMovesTheLastSighting()
        {
            var w = new WantedLevel();
            w.Crime(Crimes.Carjack, Scene, new[] { Walker(delay: 0) }, 0);
            w.Tick(0, At(0, 0));
            var unit = new[] { new WantedUnit("police-1", new WantedPoint(300, 0, 10)) };
            for (double t = 1; t <= 40; t += 1) w.Tick(t, At(300, 0, units: unit));
            Assert.AreEqual(WantedState.Pursuit, w.State);
            Assert.AreEqual(300, w.LastSeen.Value.X, 1e-9);
            Assert.AreEqual(40, w.LastContact);
            // out of its sight: searched for round the new place
            var blind = At(330, 0, units: unit);
            blind.Visible = (u, p) => false;
            w.Tick(41, blind);
            Assert.AreEqual(WantedState.Search, w.State);
        }

        [Test]
        public void AnotherCarBreaksTheDescriptionAndHalvesTheWait()
        {
            var w = new WantedLevel();
            var red = VehicleDescription.Of("c1", "mote_hatch", "Mote", 0xa1493d);
            var blue = VehicleDescription.Of("c2", "vireo_coupe", "Vireo", 0x2040c0);
            VehicleDescription described = null;
            var broken = new List<bool>();
            w.DescriptionChanged += (d, h) => described = d;
            w.DescriptionBroken += b => broken.Add(b);
            w.Crime(Crimes.Carjack, Scene, new[] { Walker(delay: 0) }, 0, red, 1.0);
            w.Tick(0, At(0, 0, red));
            Assert.AreSame(red, described);
            Assert.AreSame(red, w.Description);
            Assert.AreEqual(1.0, w.Heading);
            w.Tick(3, At(10, 0, blue));
            Assert.IsTrue(w.ChangedDescription);
            CollectionAssert.AreEqual(new[] { true }, broken);
            Assert.AreEqual(56 * 0.4, w.SearchRadius, 1e-9);
            // 30 m away is outside the shrunken 22.4 m circle; 3.6 s unseen is enough (30 % of 12 s): cooling twice as fast
            w.Tick(3.5, At(30, 0, blue));
            Assert.AreEqual(WantedState.Search, w.State);
            w.Tick(3.6, At(30, 0, blue));
            Assert.AreEqual(WantedState.Cooling, w.State);
            w.Tick(3.8, At(30, 0, blue));
            Assert.AreEqual(36 - 40 * 0.3, w.Heat, 1e-9);
        }

        [Test]
        public void ClearForgetsEverything()
        {
            var w = new WantedLevel();
            w.Crime(Crimes.Carjack, Scene, new[] { Walker(delay: 0) }, 0);
            w.Crime(Crimes.Gunshot, Scene, new[] { Walker("b", 5) }, 0);
            w.Tick(0, At(0, 0));
            Assert.AreEqual(1, w.Stars);
            int last = -1;
            w.StarsChanged += (s, h) => last = s;
            w.Clear();
            Assert.AreEqual(0, last);
            Assert.AreEqual(0, w.Stars);
            Assert.AreEqual(0, w.PendingCount);
            Assert.AreEqual(WantedState.Clear, w.State);
            w.Tick(10, At(0, 0));
            Assert.AreEqual(0, w.Stars);
        }
    }
}
