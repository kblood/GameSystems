using System;
using NUnit.Framework;

namespace GameSystems.Police.Tests
{
    public class PerceptionTests
    {
        static readonly PerceptionRules R = PerceptionRules.Default;

        /// <summary>Steps <paramref name="seconds"/> at 60 Hz; returns the time (s) the observer took to identify, or NaN.</summary>
        static double Watch(Sighting w, double seconds, double distance, double offAxis, bool los, Suspicion s, double night = 0, double from = 0)
        {
            for (double t = 0; t < seconds; t += 1 / 60.0)
            {
                w.Step(R, from + t, 1 / 60.0, distance, offAxis, los, night, s);
                if (w.Identified) return t;
            }
            return double.NaN;
        }

        static readonly Suspicion Matching = new Suspicion { Matches = true, InArea = true };

        [Test]
        public void TheFieldIsAConeAheadAndACloseRingAllRound()
        {
            Assert.That(R.InField(ObserverKind.Foot, 50, 0, 0), Is.True, "ahead by day");
            Assert.That(R.InField(ObserverKind.Foot, 50, 0, 1), Is.False, "past the night range");
            Assert.That(R.InField(ObserverKind.Foot, 30, 0, 1), Is.True);
            Assert.That(R.InField(ObserverKind.Foot, 61, 0, 0), Is.False);
            Assert.That(R.InField(ObserverKind.Foot, 20, Math.PI * 0.75, 0), Is.False, "behind him");
            Assert.That(R.InField(ObserverKind.Foot, 6, Math.PI, 0), Is.True, "close: all round");
            Assert.That(R.InField(ObserverKind.Foot, 20, Math.PI, 0, alerted: true), Is.True, "turned round by a noise");
            Assert.That(PerceptionRules.OffAxis(0, 0, 10), Is.EqualTo(0).Within(1e-9));
            Assert.That(PerceptionRules.OffAxis(0, 10, 0), Is.EqualTo(Math.PI / 2).Within(1e-9));
        }

        [Test]
        public void AMatchingSuspectInViewIsIdentifiedWithinASecondAndAHalf()
        {
            double close = Watch(new Sighting("a", ObserverKind.Foot), 3, 12, 0, true, Matching);
            double far = Watch(new Sighting("b", ObserverKind.Car), 3, 55, 0.2, true, Matching);
            TestContext.Progress.WriteLine($"identified at 12 m in {close:0.00} s, at 55 m in {far:0.00} s");
            Assert.That(close, Is.InRange(0.45, 1.0));
            Assert.That(far, Is.InRange(1.0, 1.51));
        }

        [Test]
        public void BehindAWallNobodyIsIdentified()
        {
            var w = new Sighting("a", ObserverKind.Foot);
            Assert.That(double.IsNaN(Watch(w, 5, 15, 0, false, Matching)), Is.True);
            Assert.That(w.Confidence, Is.EqualTo(0));
            Assert.That(w.Sees, Is.False);
        }

        [Test]
        public void ShootingInViewIsIdentifiedAtOnce()
        {
            var w = new Sighting("a", ObserverKind.Foot);
            Assert.That(Watch(w, 0.1, 50, 0, true, new Suspicion { Shooting = true }), Is.EqualTo(0));
            var unseen = new Sighting("b", ObserverKind.Foot);
            Assert.That(double.IsNaN(Watch(unseen, 1, 50, Math.PI, true, new Suspicion { Shooting = true })), Is.True, "not behind him");
        }

        [Test]
        public void SomeoneNotMatchingIsSeenButNotIdentifiedUnlessCloseForLonger()
        {
            var far = new Sighting("a", ObserverKind.Car);
            Assert.That(double.IsNaN(Watch(far, 6, 25, 0, true, new Suspicion { InArea = true })), Is.True);
            Assert.That(far.Confidence, Is.EqualTo(1), "seen clearly");
            var outside = new Sighting("b", ObserverKind.Car);
            Assert.That(double.IsNaN(Watch(outside, 6, 25, 0, true, new Suspicion { Matches = true })), Is.True, "outside the area");
            var close = new Sighting("c", ObserverKind.Foot);
            double t = Watch(close, 6, 5, 0, true, new Suspicion { InArea = true });
            Assert.That(t, Is.InRange(R.CloseLook - 0.05, R.CloseLook + 0.1), "a long close look");
        }

        [Test]
        public void AnIdentificationHoldsThroughAMomentOutOfViewAndIsLostAfter()
        {
            var w = new Sighting("a", ObserverKind.Foot);
            Watch(w, 2, 20, 0, true, Matching);
            Assert.That(w.Identified, Is.True);
            // a different car now, still in view: he keeps him
            for (int i = 0; i < 60; i++) w.Step(R, 2 + i / 60.0, 1 / 60.0, 20, 0, true, 0, new Suspicion { InArea = true });
            Assert.That(w.Identified, Is.True, "followed into another car");
            for (int i = 0; i < 30; i++) w.Step(R, 3 + i / 60.0, 1 / 60.0, 20, 0, false, 0, Matching);
            Assert.That(w.Identified, Is.True, "half a second behind a van");
            for (int i = 0; i < 120; i++) w.Step(R, 4 + i / 60.0, 1 / 60.0, 20, 0, false, 0, Matching);
            Assert.That(w.Identified, Is.False, "lost");
        }

        [Test]
        public void NoisesCarryAndTurnTheOfficerRound()
        {
            Assert.That(PerceptionRules.Hears(NoiseKind.Gunshot, 140, true), Is.True);
            Assert.That(PerceptionRules.Hears(NoiseKind.Gunshot, 90, false), Is.False, "through walls half");
            Assert.That(PerceptionRules.Hears(NoiseKind.Sprint, 9, true), Is.True);
            Assert.That(PerceptionRules.Hears(NoiseKind.Sprint, 12, true), Is.False);
            var w = new Sighting("a", ObserverKind.Foot);
            w.Hear(NoiseKind.Sprint, 1, 2, 10, R);
            Assert.That(w.Alerted(11), Is.True);
            Assert.That(w.Alerted(13), Is.False);
            Assert.That(w.LeadX, Is.EqualTo(1));
        }

        [Test]
        public void TheBudgetIsCheapestOnMinimal()
        {
            Assert.That(PerceptionBudget.For("MINIMAL").RaysPerFrame, Is.LessThan(PerceptionBudget.For("HIGH").RaysPerFrame));
            Assert.That(PerceptionBudget.For("MINIMAL").Interval, Is.GreaterThan(PerceptionBudget.For("HIGH").Interval));
        }
    }
}
