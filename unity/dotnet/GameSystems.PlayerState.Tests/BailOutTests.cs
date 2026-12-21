using System;
using GameSystems.PlayerState;
using NUnit.Framework;

namespace GameSystems.PlayerState.Tests
{
    public class BailOutTests
    {
        [Test]
        public void DivesOnlyAboveFifteenKmh()
        {
            Assert.IsFalse(BailOut.Dives(0));
            Assert.IsFalse(BailOut.Dives(14.9 / 3.6));
            Assert.IsTrue(BailOut.Dives(15.1 / 3.6));
            Assert.AreEqual(0, BailOut.Hurt(10 / 3.6));
        }

        [Test]
        public void HurtGrowsWithSpeedAndIsCapped()
        {
            double at20 = BailOut.Hurt(20 / 3.6), at50 = BailOut.Hurt(50 / 3.6), at100 = BailOut.Hurt(100 / 3.6), at200 = BailOut.Hurt(200 / 3.6);
            Assert.That(at20, Is.GreaterThan(BailOut.HurtAtMin).And.LessThan(8));
            Assert.That(at50, Is.InRange(18, 26));
            Assert.That(at100, Is.InRange(45, 55));
            Assert.Less(at20, at50); Assert.Less(at50, at100);
            Assert.AreEqual(BailOut.MaxHurt, at200);
            // never a kill from full health without armour
            var v = new Vitals(armour: 0);
            v.Damage(BailOut.Hurt(300 / 3.6), "dive");
            Assert.IsFalse(v.Dead);
        }

        [Test]
        public void LaunchKeepsMostOfTheSpeedOutOfTheDoorAndUp()
        {
            var (x, y, z) = BailOut.Launch(20);
            Assert.AreEqual(20 * BailOut.CarryShare, z, 1e-9);
            Assert.That(x, Is.InRange(BailOut.SideMps, BailOut.SideMax));
            Assert.AreEqual(BailOut.UpMps, y, 1e-9);
            var back = BailOut.Launch(-6);
            Assert.Less(back.z, 0); Assert.Greater(back.x, 0);
            Assert.AreEqual(BailOut.SideMax, BailOut.Launch(400).x, 1e-9);
        }

        [Test]
        public void SpinAndLyingGrowWithSpeedWithinBounds()
        {
            Assert.Less(BailOut.Spin(5), BailOut.Spin(15));
            Assert.AreEqual(BailOut.SpinMax, BailOut.Spin(100), 1e-9);
            Assert.That(BailOut.LieSeconds(5), Is.InRange(BailOut.LieMin, BailOut.LieMax));
            Assert.Less(BailOut.LieSeconds(5), BailOut.LieSeconds(20));
            Assert.AreEqual(BailOut.LieMax, BailOut.LieSeconds(100), 1e-9);
        }

        [Test]
        public void OwnSideWhenClearElseTheOther()
        {
            Assert.AreEqual(1, BailOut.Side(true, true));
            Assert.AreEqual(1, BailOut.Side(true, false));
            Assert.AreEqual(-1, BailOut.Side(false, true));
            Assert.AreEqual(0, BailOut.Side(false, false));
        }
    }
}
