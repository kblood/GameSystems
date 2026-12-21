using NUnit.Framework;

namespace GameSystems.Police.Tests
{
    public class OfficerTacticsTests
    {
        static OfficerSense Sense(double now, int stars, double distance, bool armed = false, bool aiming = false, bool fighting = false,
            bool hostile = false, double speed = 0, bool driving = false, bool sees = true) =>
            new OfficerSense { Now = now, Stars = stars, Distance = distance, Armed = armed, Aiming = aiming, Fighting = fighting,
                Hostile = hostile, Speed = speed, Driving = driving, Sees = sees };

        static int FiredOver(OfficerBrain b, double seconds, System.Func<double, OfficerSense> at)
        {
            int fired = 0;
            for (double t = 0; t < seconds; t += 1 / 60.0) if (b.Think(at(t)).Fire) fired++;
            return fired;
        }

        [Test]
        public void StanceFollowsTheStarsAndAnAttackOnThePolice()
        {
            Assert.That(OfficerRules.StanceAt(1, false), Is.EqualTo(OfficerStance.Arrest));
            Assert.That(OfficerRules.StanceAt(2, false), Is.EqualTo(OfficerStance.Warn));
            Assert.That(OfficerRules.StanceAt(3, false), Is.EqualTo(OfficerStance.Engage));
            Assert.That(OfficerRules.StanceAt(1, true), Is.EqualTo(OfficerStance.Engage));
            Assert.That(OfficerRules.WeaponAt(2, 1), Is.EqualTo(OfficerWeapon.Pistol));
            Assert.That(OfficerRules.WeaponAt(3, 1), Is.EqualTo(OfficerWeapon.Shotgun));
        }

        [Test]
        public void AtOneStarAnOfficerNeverFiresAndShoutsStop()
        {
            var b = new OfficerBrain();
            Assert.That(FiredOver(b, 20, t => Sense(t, 1, 8, armed: true)), Is.Zero);
            var first = new OfficerBrain().Think(Sense(0, 1, 20));
            Assert.That(first.Bark, Is.EqualTo(PoliceBarks.Stop));
            Assert.That(first.Move, Is.True);
            Assert.That(first.Drawn, Is.False);
        }

        [Test]
        public void AtOneStarTheOfficerGrabsAnUnarmedSuspectWithinReach()
        {
            var b = new OfficerBrain();
            Assert.That(b.Think(Sense(0, 1, 3)).Grab, Is.False);
            var it = b.Think(Sense(0.1, 1, 1.1));
            Assert.That(it.Grab, Is.True);
            Assert.That(it.Move, Is.False);
            Assert.That(new OfficerBrain().Think(Sense(0, 1, 1.1, fighting: true)).Grab, Is.False, "no cuffs on a fighting suspect");
            Assert.That(new OfficerBrain().Think(Sense(0, 1, 1.1, driving: true, speed: 6)).Grab, Is.False, "not on a moving car");
        }

        [Test]
        public void AtTwoStarsAnOfficerAimsThenFiresAtAnArmedSuspectWhoAims()
        {
            var b = new OfficerBrain();
            var first = b.Think(Sense(0, 2, 10, armed: true, aiming: true));
            Assert.That(first.Fire, Is.False, "no shot before the reaction delay");
            Assert.That(first.Drawn, Is.False);
            var aimed = b.Think(Sense(0.5, 2, 10, armed: true, aiming: true));
            Assert.That(aimed.Drawn && aimed.Aim, Is.True);
            Assert.That(aimed.Fire, Is.False, "the aim is held before the first shot");
            bool fired = false;
            for (double t = 0.5; t < 1.2 && !fired; t += 1 / 60.0) fired = b.Think(Sense(t, 2, 10, armed: true, aiming: true)).Fire;
            Assert.That(fired, Is.True);
        }

        [Test]
        public void AtTwoStarsAnUnarmedStandingSuspectIsOrderedDownAndNotShot()
        {
            var b = new OfficerBrain();
            Assert.That(FiredOver(b, 15, t => Sense(t, 2, 8)), Is.Zero);
            var it = new OfficerBrain().Think(Sense(0, 2, 8));
            Assert.That(it.Bark, Is.EqualTo(PoliceBarks.Ground));
        }

        [Test]
        public void AtTwoStarsAnArmedSuspectGetsAWarningBeforeTheShots()
        {
            var b = new OfficerBrain();
            OfficerIntent it = default;
            double firstShot = double.NaN;
            for (double t = 0; t < 10 && double.IsNaN(firstShot); t += 1 / 60.0)
            {
                it = b.Think(Sense(t, 2, 10, armed: true));
                if (t == 0) Assert.That(it.Bark, Is.EqualTo(PoliceBarks.DropIt));
                if (it.Fire) firstShot = t;
            }
            Assert.That(firstShot, Is.GreaterThanOrEqualTo(OfficerRules.WarnSeconds));
            Assert.That(it.Move, Is.False, "held at the order range");
        }

        [Test]
        public void HandsUpAtAnyStarsIsWalkedUpToAndCuffedWithoutAShot([Values(1, 2, 3, 5)] int stars)
        {
            OfficerSense Up(double t, double distance) { var s = Sense(t, stars, distance, hostile: stars >= 3); s.Surrendering = true; return s; }
            var b = new OfficerBrain();
            Assert.That(FiredOver(b, 15, t => Up(t, 25)), Is.Zero, "no shot, though he is far beyond the order range");
            var far = b.Think(Up(15, 25));
            Assert.That(far.Move && far.StopAt == 0 && !far.Cover, Is.True, "he is walked up to");
            Assert.That(far.Aim, Is.EqualTo(stars >= 2), "at gunpoint from two stars");
            var near = b.Think(Up(15.1, 1.1));
            Assert.That(near.Grab && !near.Move && !near.Fire, Is.True);
            Assert.That(new OfficerBrain().Think(Up(0, 20)).Bark, Is.EqualTo(PoliceBarks.HandsUp));
        }

        [Test]
        public void BreakingOffASurrenderStartsTheAimAgainAndAGunOutIsNone()
        {
            OfficerSense Up(double t, bool up, bool armed = false) { var s = Sense(t, 4, 15, armed: armed, speed: up ? 0 : 4); s.Surrendering = up; return s; }
            var b = new OfficerBrain();
            FiredOver(b, 5, t => Up(t, true));
            double first = double.NaN;
            for (double t = 5; t < 8 && double.IsNaN(first); t += 1 / 60.0) if (b.Think(Up(t, false)).Fire) first = t;
            Assert.That(first, Is.InRange(5 + OfficerRules.Telegraph - 0.02, 5 + OfficerRules.Telegraph + 0.1));
            Assert.That(FiredOver(new OfficerBrain(), 5, t => Up(t, true, armed: true)), Is.GreaterThan(0), "a gun in the hand is no surrender");
        }

        [Test]
        public void AtTwoStarsACarFleeingIsShotAt()
        {
            var b = new OfficerBrain();
            Assert.That(FiredOver(b, 2, t => Sense(t, 2, 15, driving: true, speed: 12)), Is.GreaterThan(0));
        }

        [Test]
        public void AtThreeStarsOfficersFireOnSightFromCoverAndReload()
        {
            var b = new OfficerBrain();
            var it = b.Think(Sense(0, 3, 18, armed: true));
            Assert.That(it.Cover, Is.True);
            Assert.That(it.Move, Is.False);
            int shots = FiredOver(b, 12, t => Sense(t, 3, 18, armed: true));
            // 12 rounds a magazine at 0.55 s, then 2.4 s of reload
            Assert.That(shots, Is.InRange(14, 20));
            Assert.That(FiredOver(new OfficerBrain(), 5, t => Sense(t, 3, 18, armed: true, sees: false)), Is.Zero, "no shots unseen");
        }

        [Test]
        public void SpreadGrowsWithRangeAndMotionAndSettles()
        {
            Assert.That(OfficerRules.Spread(0, 0), Is.EqualTo(1.0).Within(1e-9));
            Assert.That(OfficerRules.Spread(10, 0), Is.EqualTo(2.6).Within(1e-9));
            Assert.That(OfficerRules.Spread(10, 9), Is.EqualTo(10.6).Within(1e-9));
            Assert.That(OfficerRules.Spread(10, 0, 0, 10), Is.EqualTo(2.6 * 0.8).Within(1e-9));
        }

        [Test]
        public void CuffingTakesItsTimeAndMashingBreaksFree()
        {
            var idle = new CuffAttempt();
            double t = 0;
            while (!idle.Done) { idle.Step(1 / 60.0); t += 1 / 60.0; }
            Assert.That(idle.Result, Is.EqualTo(CuffResult.Busted));
            Assert.That(t, Is.GreaterThanOrEqualTo(2.0));

            var mash = new CuffAttempt();
            for (int f = 0; f < 600 && !mash.Done; f++)
            {
                if (f % 10 == 0) mash.Press(); // six a second
                mash.Step(1 / 60.0);
            }
            Assert.That(mash.Result, Is.EqualTo(CuffResult.BrokeFree));

            var slow = new CuffAttempt();
            for (int f = 0; f < 600 && !slow.Done; f++)
            {
                if (f % 30 == 0) slow.Press(); // two a second is not enough
                slow.Step(1 / 60.0);
            }
            Assert.That(slow.Result, Is.EqualTo(CuffResult.Busted));
        }

        /// <summary>0.7.3: a player mashing six or more a second breaks free though he starts 0.6 s late, at any frame rate; a
        /// frame that hitches does not eat the time; four a second is still busted.</summary>
        [TestCase(6.0, 60.0), TestCase(6.0, 12.0), TestCase(8.0, 60.0), TestCase(8.0, 8.0), TestCase(7.0, 25.0)]
        public void SixPressesASecondBreakFreeAtAnyFrameRate(double rate, double fps)
        {
            var c = new CuffAttempt();
            double t = 0, next = 0.6, dt = 1 / fps;
            while (!c.Done && t < 10)
            {
                t += dt;
                int n = 0;
                while (next <= t) { n++; next += 1 / rate; } // the presses inside this frame, all counted
                c.Press(n);
                c.Step(dt);
            }
            Assert.That(c.Result, Is.EqualTo(CuffResult.BrokeFree), $"{rate}/s at {fps} fps: {c.Presses} presses, progress {c.Progress:0.00}");
        }

        [Test]
        public void FourPressesASecondAreBustedAndAHitchDoesNotEatTheTime()
        {
            var c = new CuffAttempt();
            double t = 0, next = 0.3;
            while (!c.Done && t < 10)
            {
                t += 1 / 60.0;
                int n = 0;
                while (next <= t) { n++; next += 0.25; }
                c.Press(n);
                c.Step(1 / 60.0);
            }
            Assert.That(c.Result, Is.EqualTo(CuffResult.Busted));
            Assert.That(OfficerRules.CuffSeconds, Is.EqualTo(3.0));

            var hitch = new CuffAttempt();
            hitch.Step(0.8); // one stalled frame
            Assert.That(hitch.Elapsed, Is.EqualTo(OfficerRules.CuffMaxStep).Within(1e-9));
            Assert.That(hitch.Done, Is.False);
        }

        [Test]
        public void TheScannerHasALineForEachEscalation()
        {
            for (int s = 1; s <= 5; s++) Assert.That(PoliceBarks.Radio(s), Does.StartWith("Dispatch:"));
            Assert.That(PoliceBarks.Radio(3), Is.Not.EqualTo(PoliceBarks.Radio(2)));
        }

        /// <summary>0.5.0: the line follows the crime that raised the stars; breaking free of the cuffs is never "shots fired".</summary>
        [Test]
        public void TheScannerLineFollowsTheCrime()
        {
            for (int s = 1; s <= 5; s++)
            {
                string resisting = PoliceBarks.Radio(s, "resistingArrest");
                Assert.That(resisting, Does.StartWith("Dispatch:"));
                Assert.That(resisting.ToLowerInvariant(), Does.Not.Contain("shot"), $"{s} star(s)");
                Assert.That(resisting.ToLowerInvariant(), Does.Contain("fleeing"), $"{s} star(s)");
                Assert.That(PoliceBarks.Radio(s).ToLowerInvariant(), Does.Not.Contain("shots fired"), "a line that does not know the crime claims no shots");
                Assert.That(PoliceBarks.Radio(s, null), Is.EqualTo(PoliceBarks.Radio(s)));
                Assert.That(PoliceBarks.Radio(s, "noSuchCrime"), Is.EqualTo(PoliceBarks.Radio(s)));
            }
            Assert.That(PoliceBarks.Radio(3, "gunshot"), Does.Contain("shots fired"));
            Assert.That(PoliceBarks.Radio(1, "carjack"), Does.Contain("carjacking"));
        }
    }
}
