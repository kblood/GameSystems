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

    public class StagedCallTests
    {
        static readonly WantedPoint Scene = new WantedPoint(0, 0, 0);
        static readonly CallTimeline Eight = new CallTimeline(2, 2, 4);

        static WantedObservation At(double x, double z) =>
            new WantedObservation { HasPosition = true, Position = new WantedPoint(x, 0, z), Visible = (u, p) => true };

        [Test]
        public void StagedTimesAreSixToTwelveSeconds()
        {
            foreach (string kind in new[] { Crimes.Carjack, Crimes.Gunshot, Crimes.Killing, Crimes.Assault, Crimes.Menacing })
            {
                var quick = WitnessRules.Staged(kind, 0, 0, 0, 0);
                var slow = WitnessRules.Staged(kind, 30, 1, 1, 1, heard: true);
                Assert.That(quick.Total, Is.InRange(5.4, 7.0), kind + " quickest " + quick);
                Assert.That(slow.Total, Is.InRange(9.0, 12.5), kind + " slowest " + slow);
                Assert.Less(quick.React, quick.Total);
            }
            Assert.That(WitnessRules.Staged(Crimes.Carjack, 500, 0.5, 0.5, 0.5).Total, Is.EqualTo(WitnessRules.Staged(Crimes.Carjack, 30, 0.5, 0.5, 0.5).Total), "distance capped at the radius");
            Assert.That(WitnessRules.Victim(0, 0, 0).Total, Is.InRange(5.0, 5.5));
            Assert.That(WitnessRules.Victim(1, 1, 1).Total, Is.InRange(7.0, 8.0));
            var w = new Witness("a", Eight);
            Assert.AreEqual(8, w.Delay, 1e-9);
            Assert.AreEqual(0, new Witness("b", 1.5).Call.React, "the old constructor is an instant call");
        }

        [Test]
        public void NoStarUntilTheCallEndsAndTheStagesFollowTheTimeline()
        {
            var w = new WantedLevel();
            Assert.IsTrue(w.Crime(Crimes.Carjack, Scene, new[] { new Witness("a", Eight) }, 10));
            var calls = new List<CallInfo>();
            w.Tick(11, At(0, 0));
            w.Calls(calls);
            Assert.AreEqual(1, calls.Count);
            Assert.AreEqual(CallStage.Reacting, calls[0].Stage(11));
            Assert.AreEqual(CallStage.Dialing, calls[0].Stage(12.5));
            Assert.AreEqual(CallStage.Talking, calls[0].Stage(15));
            Assert.AreEqual(0.5, calls[0].Progress(14), 1e-9);
            w.Tick(17.9, At(0, 0));
            Assert.AreEqual(0, w.Stars);
            w.Tick(18, At(0, 0));
            Assert.AreEqual(1, w.Stars);
        }

        [Test]
        public void ACancelledCallReportsNothingButAnOfficialOneCannotBeStopped()
        {
            var w = new WantedLevel();
            var stopped = new List<(string, CallStop)>();
            w.CallStopped += (who, kind, why) => stopped.Add((who.Id, why));
            w.Crime(Crimes.Carjack, Scene, new[] { new Witness("a", Eight) }, 0);
            w.Tick(5, At(0, 0));
            Assert.IsTrue(w.TryCall("a", out var call));
            Assert.AreEqual(CallStage.Talking, call.Stage(5));
            Assert.IsTrue(w.Cancel("a", CallStop.Threatened));
            Assert.IsFalse(w.Cancel("a", CallStop.Threatened), "nothing left to stop");
            w.Tick(20, At(0, 0));
            Assert.AreEqual(0, w.Stars);
            Assert.AreEqual(1, w.StoppedCount);
            CollectionAssert.AreEqual(new[] { ("a", CallStop.Threatened) }, stopped);
            w.Crime(Crimes.Carjack, Scene, new[] { new Witness("officer", 0.32, official: true) }, 21);
            Assert.IsFalse(w.Cancel("officer", CallStop.Hit));
            w.Tick(22, At(0, 0));
            Assert.AreEqual(1, w.Stars);
            Assert.IsFalse(w.Cancel("a", CallStop.Hit), "a call that went through is not taken back");
        }

        [Test]
        public void LosingSightBeforeThePhoneIsOutMeansNoCallAfterItTheCallGoesOn()
        {
            var w = new WantedLevel();
            bool sees = true;
            var seen = At(0, 0);
            seen.WitnessSees = who => sees;
            w.Crime(Crimes.Carjack, Scene, new[] { new Witness("a", Eight) }, 0);
            w.Tick(0.5, seen);
            sees = false;
            w.Tick(0.8, seen);
            Assert.AreEqual(1, w.PendingCount, "a moment out of sight is not enough");
            sees = true;
            w.Tick(1.0, seen);
            sees = false;
            w.Tick(1.3, seen);
            w.Tick(1.6, seen);
            Assert.AreEqual(0, w.PendingCount, "out of sight 0.6 s while reacting: no call");
            w.Tick(10, seen);
            Assert.AreEqual(0, w.Stars);

            // once the phone is out the call goes through whatever the witness sees
            var w2 = new WantedLevel();
            sees = true;
            w2.Crime(Crimes.Carjack, Scene, new[] { new Witness("a", Eight) }, 0);
            w2.Tick(2.1, seen);
            sees = false;
            for (double t = 2.2; t <= 8.5; t += 0.1) w2.Tick(t, seen);
            Assert.AreEqual(1, w2.Stars);
        }

        [Test]
        public void SeveralCallersTheFirstThroughCountsTheOthersAddLittle()
        {
            var w = new WantedLevel { MaxCallers = 2 };
            var reports = new List<WantedReport>();
            w.Reported += r => reports.Add(r);
            Assert.IsTrue(w.Crime(Crimes.Carjack, Scene, new[] { new Witness("a", Eight), new Witness("b", new CallTimeline(3, 2, 4)), new Witness("c", Eight) }, 0));
            Assert.AreEqual(2, w.PendingCount, "two callers, the third only saw it");
            Assert.AreEqual(1, w.PendingStars, "the crime counts once");
            // the first caller is stopped: the second still gets it through, in full
            w.Tick(3, At(0, 0));
            w.Cancel("a", CallStop.Hit);
            w.Tick(9, At(0, 0));
            Assert.AreEqual(36, w.Heat, 1e-9);
            Assert.IsFalse(reports[0].FollowUp);

            var w2 = new WantedLevel { MaxCallers = 2 };
            w2.Crime(Crimes.Carjack, Scene, new[] { new Witness("a", Eight), new Witness("b", new CallTimeline(3, 2, 4)) }, 0);
            w2.Tick(8, At(0, 0));
            Assert.AreEqual(36, w2.Heat, 1e-9);
            w2.Tick(9, At(0, 0));
            Assert.AreEqual(36 * (1 + WantedLevel.FollowUpShare), w2.Heat, 1e-9, "the later call adds a little");
            Assert.AreEqual(0, w2.PendingCount);
        }

        [Test]
        public void AGunshotBurstIsOneCrime()
        {
            var w = new WantedLevel { MaxCallers = 2 };
            Assert.IsTrue(w.Crime(Crimes.Gunshot, Scene, new[] { new Witness("a", Eight), new Witness("b", Eight) }, 0));
            Assert.IsFalse(w.Crime(Crimes.Gunshot, Scene, new[] { new Witness("c", Eight) }, 0.3));
            Assert.AreEqual(2, w.PendingCount);
        }
    }
}

namespace GameSystems.Wanted.Tests
{
    public class WitnessedByAnOfficerTests
    {
        [Test]
        public void ResistingArrestAddsAStarAtOnce()
        {
            var w = new WantedLevel();
            w.Witnessed(Crimes.Carjack, new WantedPoint(0, 0, 0), 0);
            w.Tick(0.1);
            Assert.That(w.Stars, Is.EqualTo(1));
            WantedReport got = default;
            w.Reported += r => got = r;
            w.Witnessed(Crimes.ResistingArrest, new WantedPoint(3, 0, 0), 1, atLeastStars: w.Stars + 1, officer: "officer 1");
            w.Tick(1.1);
            Assert.That(w.Stars, Is.EqualTo(2));
            Assert.That(got.Kind, Is.EqualTo(Crimes.ResistingArrest));
            Assert.That(got.Witness.Official, Is.True);
        }

        [Test]
        public void KillingAnOfficerIsAtLeastThreeStars()
        {
            var w = new WantedLevel();
            w.Witnessed(Crimes.PoliceAssault, new WantedPoint(0, 0, 0), 0, atLeastStars: 3);
            w.Tick(0.1);
            Assert.That(w.Stars, Is.EqualTo(3));
            Assert.That(Crimes.HeatOf(Crimes.ResistingArrest), Is.GreaterThan(0));
        }
    }
}
