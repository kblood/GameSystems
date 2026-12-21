using System;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Reactions.Tests
{
    public class ReactionTableTests
    {
        static readonly ReactionTable T = ReactionTable.Street;

        [Test]
        public void NoEventAsksMoreThanEveryone()
        {
            foreach (var g in T.Rows.GroupBy(r => (r.Event, r.Who)))
            {
                Assert.That(g.Sum(r => r.Chance), Is.LessThanOrEqualTo(1 + 1e-9), g.Key.ToString());
                Assert.That(g.Select(r => r.What).Distinct().Count(), Is.EqualTo(g.Count()), "one row per answer");
            }
        }

        [Test]
        public void AHornMovesWhoIsAheadOfItOnly()
        {
            Assert.That(T.Pick(StreetEvent.Horn, Audience.Walker, 8, 1, 0.1), Is.EqualTo(Reaction.Hurry));
            Assert.That(T.Pick(StreetEvent.Horn, Audience.Walker, 8, 5, 0.1), Is.EqualTo(Reaction.None), "on the sidewalk");
            Assert.That(T.Pick(StreetEvent.Horn, Audience.Walker, -3, 0, 0.1), Is.EqualTo(Reaction.None), "behind");
            Assert.That(T.Pick(StreetEvent.Horn, Audience.Walker, 30, 0, 0.1), Is.EqualTo(Reaction.None), "far off");
        }

        [Test]
        public void ADriverMovesHonksBackGetsAngryOrDoesNothing()
        {
            Reaction At(double roll) => T.Pick(StreetEvent.Horn, Audience.Driver, 7, 0, roll);
            Assert.That(new[] { At(0), At(0.6), At(0.8), At(0.95) },
                Is.EqualTo(new[] { Reaction.Move, Reaction.HonkBack, Reaction.Angry, Reaction.None }));
        }

        [Test]
        public void OfficersHoldFireAllRoundWithinReach()
        {
            double reach = T.Reach(StreetEvent.HandsUp, Audience.Officer);
            Assert.That(T.Pick(StreetEvent.HandsUp, Audience.Officer, -reach * 0.7, reach * 0.7, 0.999), Is.EqualTo(Reaction.HoldFire));
            Assert.That(T.Pick(StreetEvent.HandsUp, Audience.Officer, reach + 1, 0, 0), Is.EqualTo(Reaction.None));
            Assert.That(T.Reach(StreetEvent.HandsUp, Audience.Walker), Is.Zero);
        }

        [Test]
        public void SomeoneAnswersOnceInAWhileAndTheMemoryStaysSmall()
        {
            var m = new ReactionMemory();
            Assert.That(m.Ask("a", 0), Is.True);
            Assert.That(m.Ask("a", 4.9), Is.False);
            Assert.That(m.Ask("a", 5), Is.True);
            for (int i = 0; i < 1000; i++) m.Ask("w" + i, 10 + i);
            Assert.That(m.Count, Is.LessThanOrEqualTo(64));
        }
    }

    public class HornVoicesTests
    {
        [Test]
        public void AFirstHonkIsATapAndTheNextOnesAreLonger()
        {
            var h = new HornVoices();
            double a = h.Ask("car", 0, 10, 0), b = h.Ask("car", 4, 10, 0), c = h.Ask("car", 8, 10, 0);
            Assert.That(a, Is.EqualTo(HornVoices.Tap));
            Assert.That(b, Is.GreaterThan(a));
            Assert.That(c, Is.GreaterThan(b).And.LessThanOrEqualTo(HornVoices.Longest));
            Assert.That(h.Ask("car", 60, 10, 0), Is.EqualTo(HornVoices.Tap), "forgotten");
        }

        [Test]
        public void FarOffOverTheCapOrTooSoonIsNotHeard()
        {
            var h = new HornVoices();
            Assert.That(h.Ask("far", 0, HornVoices.Range + 1, 0), Is.Zero);
            Assert.That(h.Ask("full", 0, 10, HornVoices.Voices), Is.Zero);
            Assert.That(h.Ask("a", 0, 10, 0), Is.GreaterThan(0));
            Assert.That(h.Ask("b", 0.1, 10, 1), Is.Zero, "in the same breath");
            Assert.That(h.Ask("a", 1, 10, 0), Is.Zero, "the same car again");
            Assert.That(h.Ask("a", 1, 10, 0, answer: true), Is.GreaterThan(0), "an answer to the player");
            Assert.That(h.Ask("c", 1.1, 10, HornVoices.Voices, answer: true), Is.Zero, "the cap holds for answers");
        }

        [Test]
        public void AJamOfFortyCarsIsNotAWallOfHorns()
        {
            var h = new HornVoices();
            var rng = new Random(3);
            var next = Enumerable.Range(0, 40).Select(_ => rng.NextDouble() * 4).ToArray();
            int heard = 0;
            double sounding = 0;
            for (double t = 0; t < 60; t += 0.05)
                for (int i = 0; i < next.Length; i++)
                    if (t >= next[i])
                    {
                        next[i] = t + 3 + rng.NextDouble() * 2;
                        double s = h.Ask("c" + i, t, 15, 0);
                        if (s > 0) { heard++; sounding += s; }
                    }
            Assert.That(heard, Is.InRange(12, HornVoices.Budget * 7));
            Assert.That(sounding, Is.LessThan(30), "horns sound less than half the time");
        }
    }

    public class BodyKnockTests
    {
        [Test]
        public void OnlyTheCarsOwnSpeedTowardsHimCounts()
        {
            Assert.That(BodyKnock.Meet(0, 0, 0, -6, 0, 1).Level, Is.EqualTo(KnockLevel.None), "sprinting into a parked car");
            Assert.That(BodyKnock.Meet(0, 14, 4, 0, -1, 0).Level, Is.EqualTo(KnockLevel.None), "walking into a passing flank");
            Assert.That(BodyKnock.Meet(0, 0.9, 0, 0, 0, 1).Level, Is.EqualTo(KnockLevel.None), "a car creeping up");
            Assert.That(BodyKnock.Meet(0, 5, 0, 4.5, 0, 1).Level, Is.EqualTo(KnockLevel.None), "running ahead of it");
        }

        [Test]
        public void SlowIsAStumbleFasterAFallAndDamageGrowsWithSpeed()
        {
            var slow = BodyKnock.Meet(0, 2.5, 0, 0, 0, 1);
            Assert.That(slow.Level, Is.EqualTo(KnockLevel.Stumble));
            Assert.That(slow.Damage, Is.LessThan(5));
            Assert.That(slow.Up, Is.Zero);
            var town = BodyKnock.Meet(0, 30 / 3.6, 0, 0, 0, 1);
            Assert.That(town.Level, Is.EqualTo(KnockLevel.Fall));
            Assert.That(town.Damage, Is.EqualTo(30).Within(0.5));
            Assert.That(town.PushZ, Is.InRange(5, 8.4));
            Assert.That(town.Up, Is.InRange(0.6, BodyKnock.UpMost));
            Assert.That(BodyKnock.Meet(0, 100 / 3.6, 0, 0, 0, 1).Damage, Is.GreaterThanOrEqualTo(99.9));
            Assert.That(BodyKnock.Meet(0, 4, 0, -9, 0, 1).Closing, Is.EqualTo(4 + BodyKnock.OwnShare), "his own running adds a little");
        }

        [Test]
        public void ALandingCostsFromAboutFourMetresAndSixteenKill()
        {
            double Speed(double metres) => Math.Sqrt(2 * 9.81 * metres);
            Assert.That(HardFall.Damage(Speed(1.5)), Is.Zero);
            Assert.That(HardFall.Level(Speed(1.5)), Is.EqualTo(KnockLevel.None));
            Assert.That(HardFall.Level(Speed(3)), Is.EqualTo(KnockLevel.Stumble));
            Assert.That(HardFall.Damage(Speed(4)), Is.Zero);
            Assert.That(HardFall.Damage(Speed(8)), Is.InRange(30, 50));
            Assert.That(HardFall.Level(Speed(8)), Is.EqualTo(KnockLevel.Fall));
            Assert.That(HardFall.Damage(Speed(16)), Is.GreaterThanOrEqualTo(100));
        }
    }

    public class ImpactFeelTests
    {
        [Test]
        public void AStrongerHitIsFeltMoreAndNoneIsNothing([Values] ImpactCause cause)
        {
            Feel weak = ImpactFeel.Of(cause, 0.3), strong = ImpactFeel.Of(cause, 1), over = ImpactFeel.Of(cause, 9);
            Assert.That(strong.Low, Is.GreaterThan(weak.Low));
            Assert.That(strong.RumbleSeconds, Is.GreaterThan(weak.RumbleSeconds).And.LessThan(1));
            Assert.That(over.Low, Is.EqualTo(strong.Low));
            foreach (double v in new[] { strong.Jolt, strong.Low, strong.High, strong.Arc }) Assert.That(v, Is.InRange(0, 1));
            Assert.That(ImpactFeel.Of(cause, 0).Low, Is.Zero);
            Assert.That(ImpactFeel.StrengthOf(0), Is.Zero);
            Assert.That(ImpactFeel.StrengthOf(8), Is.InRange(0.25, 0.5));
            Assert.That(ImpactFeel.StrengthOf(80), Is.EqualTo(1));
        }

        [TestCase(0, 0, 5, 0)]
        [TestCase(0, 5, 0, 90)]
        [TestCase(90, 5, 0, 0)]
        [TestCase(90, 0, 5, -90)]
        [TestCase(350, 0, 5, 10)]
        [TestCase(0, 0, -5, 180)]
        public void TheArcPointsAtTheSourceAsTheCameraSeesIt(double yaw, double dx, double dz, double expected) =>
            Assert.That(ImpactFeel.Bearing(yaw, dx, dz), Is.EqualTo(expected).Within(1e-6));

        [Test]
        public void TheMotorsFadeAndTheStrongestPulseIsFelt()
        {
            var m = new RumbleMix();
            m.Add(1, 0.2, 0.4);
            m.Add(0.3, 0.9, 0.2);
            Assert.That((m.Low, m.High), Is.EqualTo((1.0, 0.9)));
            m.Step(0.1);
            Assert.That(m.Low, Is.EqualTo(0.75).Within(1e-9));
            Assert.That(m.High, Is.EqualTo(0.45).Within(1e-9));
            m.Step(0.5);
            Assert.That(m.Low + m.High, Is.Zero);
            m.Add(1, 1, 1);
            m.Stop();
            Assert.That(m.Low + m.High, Is.Zero);
        }
    }
}
