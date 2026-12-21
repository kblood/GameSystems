using System.Collections.Generic;
using GameSystems.Traffic;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    public class CarjackOddsTests
    {
        [Test]
        public void TapTakesTo18AndHoldTo25()
        {
            Assert.IsTrue(CarjackOdds.Takes(0, false));
            Assert.IsTrue(CarjackOdds.Takes(5, false));
            Assert.IsFalse(CarjackOdds.Takes(6, false));
            Assert.IsTrue(CarjackOdds.Takes(6, true));
            Assert.IsTrue(CarjackOdds.Takes(24.9 / 3.6, true));
            Assert.IsFalse(CarjackOdds.Takes(25.5 / 3.6, true));
            Assert.IsFalse(CarjackOdds.NeedsHold(4));
            Assert.IsTrue(CarjackOdds.NeedsHold(6));
            Assert.IsFalse(CarjackOdds.NeedsHold(8));
        }

        [Test]
        public void TheSameCarAlwaysRespondsTheSame()
        {
            for (int i = 0; i < 50; i++)
            {
                string id = "car-" + i;
                Assert.AreEqual(CarjackOdds.For(id, 6, true), CarjackOdds.For(id, 6, true));
            }
        }

        [Test]
        public void AboutFifteenFleeTwentyResistTheRestComply()
        {
            var n = new Dictionary<CarjackResponse, int> { [CarjackResponse.Comply] = 0, [CarjackResponse.Resist] = 0, [CarjackResponse.Flee] = 0 };
            const int cars = 4000;
            for (int i = 0; i < cars; i++) n[CarjackOdds.For("traffic-" + i, 6, true)]++;
            Assert.That(n[CarjackResponse.Flee] * 100.0 / cars, Is.InRange(12, 18));
            Assert.That(n[CarjackResponse.Resist] * 100.0 / cars, Is.InRange(16, 24));
            Assert.That(n[CarjackResponse.Comply] * 100.0 / cars, Is.InRange(58, 72));
        }

        [Test]
        public void OnlyAChasedMovingCarFlees()
        {
            int fled = 0;
            for (int i = 0; i < 2000; i++)
            {
                string id = "traffic-" + i;
                var chased = CarjackOdds.For(id, 6, true);
                if (chased == CarjackResponse.Flee) fled++;
                Assert.AreNotEqual(CarjackResponse.Flee, CarjackOdds.For(id, 6, false), id);
                Assert.AreNotEqual(CarjackResponse.Flee, CarjackOdds.For(id, 0.2, true), id);
                // the ones who would flee comply when they cannot; resisters resist either way
                if (chased == CarjackResponse.Flee) Assert.AreEqual(CarjackResponse.Comply, CarjackOdds.For(id, 0, false));
                if (chased == CarjackResponse.Resist) Assert.AreEqual(CarjackResponse.Resist, CarjackOdds.For(id, 0, false));
            }
            Assert.Greater(fled, 0);
        }
    }
}
