using System.Collections.Generic;
using GameSystems.PlayerState;
using NUnit.Framework;

namespace GameSystems.PlayerState.Tests
{
    /// <summary>0.3.0: cash on the street (the browser's 35 s pickups, per-tier cap, 1 m reach) and the purse by district.</summary>
    public class CashDropsTests
    {
        [Test]
        public void AmountsFollowThePurseTheDistrictAndTheLuck()
        {
            Assert.AreEqual(27, CashDrops.Amount(45, "suburbs", 0));       // 45 x 0.6
            Assert.AreEqual(63, CashDrops.Amount(45, "suburbs", 1));       // 45 x 1.4
            Assert.AreEqual(45, CashDrops.Amount(45, "suburbs", 0.5));
            Assert.AreEqual(56, CashDrops.Amount(45, "downtown", 0.5));    // 45 x 1.25
            Assert.AreEqual(35, CashDrops.Amount(50, "docks", 0.5));       // 50 x 0.7
            Assert.AreEqual(45, CashDrops.Amount(45, "atlantis", 0.5));    // unknown district: 1
            Assert.AreEqual(0, CashDrops.Amount(0, "downtown", 0.5));
            Assert.AreEqual(1, CashDrops.Amount(1, "docks", 0));
            Assert.That(CashDrops.DistrictFactor("downtown"), Is.GreaterThan(CashDrops.DistrictFactor("industrial")));
        }

        [Test]
        public void ADropIsTakenByWalkingOverIt()
        {
            var c = new CashDrops();
            int id = c.Add(45, 10, 0, 10, 0, "mugging");
            Assert.AreEqual(1, id);
            Assert.AreEqual(1, c.Count);
            var got = new List<CashDrops.Drop>();
            Assert.AreEqual(0, c.Step(1, 11.2, 0, 10, true, got), "1.2 m off: not yet");
            Assert.AreEqual(0, c.Step(1, 10.5, 0, 10, false, got), "in a car: not taken");
            Assert.AreEqual(0, c.Step(1, 10.5, 3, 10, true, got), "a floor above: not taken");
            Assert.AreEqual(45, c.Step(1, 10.5, 0.1, 10, true, got));
            Assert.AreEqual(1, got.Count);
            Assert.AreEqual("mugging", got[0].Source);
            Assert.AreEqual(0, c.Count);
            Assert.AreEqual(1, c.Collected);
            Assert.AreEqual(45, c.CollectedCash);
        }

        [Test]
        public void ADropGoesAfterThirtyFiveSeconds()
        {
            var c = new CashDrops();
            var gone = new List<int>();
            c.Removed += d => gone.Add(d.Id);
            int id = c.Add(20, 0, 0, 0, 100);
            c.Step(134.9, 50, 0, 50, true);
            Assert.AreEqual(1, c.Count);
            Assert.AreEqual(0.1, CashDrops.Left(c.Drops[0], 134.9), 1e-9);
            c.Step(135, 50, 0, 50, true);
            Assert.AreEqual(0, c.Count);
            Assert.AreEqual(1, c.Expired);
            Assert.AreEqual(new[] { id }, gone);
        }

        [Test]
        public void TheCapPushesTheOldestOutPerTier()
        {
            Assert.AreEqual(20, CashDrops.CapFor("HIGH"));
            Assert.AreEqual(5, CashDrops.CapFor("MINIMAL"));
            Assert.AreEqual(20, CashDrops.CapFor("ULTRA"));
            var c = new CashDrops { Cap = CashDrops.CapFor("MINIMAL") };
            var gone = new List<int>();
            c.Removed += d => gone.Add(d.Id);
            for (int i = 0; i < 7; i++) c.Add(10 + i, i, 0, 0, i);
            Assert.AreEqual(5, c.Count);
            Assert.AreEqual(new[] { 1, 2 }, gone);
            Assert.AreEqual(3, c.Drops[0].Id);
            Assert.AreEqual(2, c.Evicted);
            c.Cap = 3;
            Assert.AreEqual(3, c.Count);
            Assert.AreEqual(5, c.Drops[0].Id);
            c.Cap = 0;
            Assert.AreEqual(1, c.Cap);
            Assert.AreEqual(1, c.Count);
        }

        [Test]
        public void NothingForNoCashOrNoPlace()
        {
            var c = new CashDrops();
            Assert.AreEqual(0, c.Add(0, 0, 0, 0, 0));
            Assert.AreEqual(0, c.Add(5, double.NaN, 0, 0, 0));
            Assert.AreEqual(0, c.Count);
            Assert.AreEqual(0, c.Dropped);
        }

        [Test]
        public void ShiftMovesTheDropsWithTheFrame()
        {
            var c = new CashDrops();
            c.Add(10, 5, 0, 5, 0);
            c.Shift(-100, 0, 20);
            Assert.AreEqual(-95, c.Drops[0].X, 1e-9);
            Assert.AreEqual(25, c.Drops[0].Z, 1e-9);
            Assert.AreEqual(10, c.Step(1, -95, 0, 25.5, true));
        }

        [Test]
        public void ClearRemovesAll()
        {
            var c = new CashDrops();
            int removed = 0;
            c.Removed += _ => removed++;
            c.Add(1, 0, 0, 0, 0);
            c.Add(2, 1, 0, 0, 0);
            c.Clear();
            Assert.AreEqual(0, c.Count);
            Assert.AreEqual(2, removed);
        }
    }
}
