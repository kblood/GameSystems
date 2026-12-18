using GameSystems.HitReact;
using NUnit.Framework;

namespace GameSystems.HitReact.Tests
{
    public class PersonHealthTests
    {
        [Test]
        public void RifleChestKillsInThreePistolInThreeHeadInTwo()
        {
            // OpenCity weapons.json: kestrel 38, brant 15 a pellet, corvid 47
            Assert.AreEqual(3, PersonHealth.HitsToKill(47, Region.Chest));
            Assert.AreEqual(2, PersonHealth.HitsToKill(47, Region.Head));
            Assert.AreEqual(3, PersonHealth.HitsToKill(38, Region.Chest));
            Assert.AreEqual(7, PersonHealth.HitsToKill(15, Region.Chest));
            var h = new PersonHealth();
            h.Take(47, Region.Chest);
            h.Take(47, Region.Chest);
            Assert.IsFalse(h.Dead);
            Assert.AreEqual(6, h.Health, 1e-9);
            Assert.AreEqual(6, h.Take(47, Region.Chest), 1e-9, "the damage done stops at zero health");
            Assert.IsTrue(h.Dead);
            Assert.AreEqual(0, h.Take(47, Region.Chest));
            h.Reset();
            Assert.AreEqual(PersonHealth.Max, h.Health);
        }

        [Test]
        public void RegionsByHeight()
        {
            Assert.AreEqual(Region.Head, PersonHealth.RegionAt(1.6, 1.75));
            Assert.AreEqual(Region.Chest, PersonHealth.RegionAt(1.2, 1.75));
            Assert.AreEqual(Region.Leg, PersonHealth.RegionAt(0.5, 1.75));
            Assert.AreEqual(Region.Chest, PersonHealth.RegionAt(1, 0));
        }
    }

    public class CarImpactTests
    {
        [Test]
        public void TheBrowsersCurve()
        {
            double fifty = 50 / 3.6;
            Assert.AreEqual(0, CarImpact.Damage(2));
            Assert.AreEqual(fifty * 4.9, CarImpact.Damage(fifty), 1e-9);
            Assert.Less(CarImpact.Damage(fifty), PersonHealth.Max, "50 km/h hurts, it does not kill");
            Assert.AreEqual(115, CarImpact.Damage(40));
            Assert.AreEqual(12, CarImpact.Impulse(3));
            Assert.AreEqual(32, CarImpact.Impulse(20), 1e-9);
            Assert.AreEqual(100 / 4.9, CarImpact.KillSpeed, 1e-9);
            Assert.GreaterOrEqual(CarImpact.DownSeconds(fifty), 1.8);
            Assert.LessOrEqual(CarImpact.DownSeconds(40), 4.5);
        }

        [Test]
        public void FootprintAndTimeToContact()
        {
            // a car at the origin heading +z (yaw 0), 2.2 m half length, 0.9 half width
            Assert.IsTrue(CarImpact.Touches(0, 0, 0, 2.2, 0.9, 0.5, 2.3, 0.3, out double ahead, out double side));
            Assert.AreEqual(2.3, ahead, 1e-9);
            Assert.AreEqual(0.5, side, 1e-9, "side is along (cos yaw, -sin yaw), as CrowdDirector.ClearTheWay has it");
            Assert.IsFalse(CarImpact.Touches(0, 0, 0, 2.2, 0.9, 1.5, 0, 0.3, out _, out _));
            // heading +x (yaw pi/2)
            Assert.IsTrue(CarImpact.Touches(0, 0, System.Math.PI / 2, 2.2, 0.9, 2.4, 0, 0.3, out ahead, out _));
            Assert.AreEqual(2.4, ahead, 1e-9);
            double ttc = CarImpact.TimeToContact(12.5, 0.2, 10, 2.2, 0.9, 0.3);
            Assert.AreEqual(1.0, ttc, 1e-9);
            Assert.IsTrue(double.IsPositiveInfinity(CarImpact.TimeToContact(12.5, 3, 10, 2.2, 0.9, 0.3)), "beside the path");
            Assert.IsTrue(double.IsPositiveInfinity(CarImpact.TimeToContact(-12.5, 0, 10, 2.2, 0.9, 0.3)), "behind it");
            Assert.AreEqual(1.0, CarImpact.TimeToContact(-12.5, 0, -10, 2.2, 0.9, 0.3), 1e-9, "reversing toward it");
            Assert.IsTrue(CarImpact.CanDodge(1.0, true));
            Assert.IsFalse(CarImpact.CanDodge(1.0, false));
            Assert.IsFalse(CarImpact.CanDodge(0.2, true), "too late");
            Assert.IsFalse(CarImpact.CanDodge(3, true), "not yet");
        }
    }

    public class HitReactionTests
    {
        [Test]
        public void APistolChestHitStaggersThreeKnockDown()
        {
            var r = new HitReaction();
            Assert.AreEqual(BodyState.Staggered, r.Hit(Region.Chest, 3.8)); // 1.41
            r.Update(0.05);
            Assert.AreEqual(BodyState.Staggered, r.Hit(Region.Chest, 3.8)); // 2.77
            r.Update(0.05);
            Assert.AreEqual(BodyState.Down, r.Hit(Region.Chest, 3.8));
            Assert.IsTrue(r.Changed);
            Assert.AreEqual(1, r.Downs);
            double t = 0;
            while (r.State == BodyState.Down && t < 10) { r.Update(0.1); t += 0.1; }
            Assert.AreEqual(BodyState.Recovering, r.State);
            Assert.AreEqual(r.Config.FallSeconds + r.Config.DownSeconds, t, 0.11);
            while (r.State == BodyState.Recovering && t < 20) { r.Update(0.1); t += 0.1; }
            Assert.AreEqual(BodyState.Standing, r.State);
            Assert.AreEqual(0, r.Instability);
        }

        [Test]
        public void AStaggerWearsOffAndAKillIsFinal()
        {
            var r = new HitReaction();
            r.Hit(Region.Arm, 3.8); // 0.77
            Assert.AreEqual(BodyState.Staggered, r.State);
            for (int i = 0; i < 10; i++) r.Update(0.1);
            Assert.AreEqual(BodyState.Standing, r.State);
            r.Kill();
            Assert.AreEqual(BodyState.Dead, r.State);
            r.Hit(Region.Chest, 50);
            r.KnockDown(3);
            r.Update(10);
            Assert.AreEqual(BodyState.Dead, r.State);
        }

        [Test]
        public void ACarKnocksDownForItsOwnTime()
        {
            var r = new HitReaction();
            r.KnockDown(CarImpact.DownSeconds(13.9));
            Assert.AreEqual(BodyState.Down, r.State);
            Assert.AreEqual(0, r.Fall);
            r.Update(r.Config.FallSeconds / 2);
            Assert.AreEqual(0.5, r.Fall, 1e-9);
            r.Update(r.Config.FallSeconds / 2 + r.DownFor + 0.01);
            Assert.AreEqual(BodyState.Recovering, r.State);
        }

        [Test]
        public void ManyLightHitsKnockDown()
        {
            var r = new HitReaction();
            for (int i = 0; i < 7; i++) { r.Hit(Region.Arm, 0.5); r.Update(0.1); }
            Assert.AreEqual(BodyState.Down, r.State);
        }

        [Test]
        public void TheSpringSettlesAndClamps()
        {
            var s = new Spring3();
            s.Kick(7, 0, 0);
            double peak = 0;
            for (int i = 0; i < 300; i++) { s.Step(1 / 60.0, 2.6, 0.42, 0.55); peak = System.Math.Max(peak, s.Length); }
            Assert.LessOrEqual(peak, 0.55 + 1e-9);
            Assert.Greater(peak, 0.15);
            Assert.IsTrue(s.Resting(1e-3), $"rest after 5 s: {s.X}");
        }
    }

    public class QualityAndBodyTests
    {
        [Test]
        public void Tiers()
        {
            Assert.AreEqual(8, InjuryQuality.Of("HIGH").Ragdolls);
            Assert.AreEqual(4, InjuryQuality.Of("LOW").Ragdolls);
            Assert.AreEqual(2, InjuryQuality.Of("MINIMAL").Ragdolls);
            Assert.AreEqual(0, InjuryQuality.Of("MINIMAL").Stains);
            Assert.AreSame(InjuryQuality.Medium, InjuryQuality.Of("anything"));
            Assert.Greater(InjuryQuality.High.Hitboxes, InjuryQuality.Minimal.Hitboxes);
        }

        [Test]
        public void BodiesGoOutOfSightAfterAWhile()
        {
            Assert.IsFalse(BodyRules.Due(5, 10, 10), "too fresh");
            Assert.IsFalse(BodyRules.Due(30, 0, 10), "in sight");
            Assert.IsTrue(BodyRules.Due(30, 3, 10));
            Assert.IsTrue(BodyRules.Due(30, 0, 100), "far away");
            Assert.IsTrue(BodyRules.Due(300, 0.1, 10));
        }
    }
}
