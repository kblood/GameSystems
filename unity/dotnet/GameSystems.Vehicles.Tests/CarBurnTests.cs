using System.Collections.Generic;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class CarBurnTests
    {
        static readonly Vec3 Size = new Vec3(1.8, 1.45, 4.4);
        static readonly Vec3 Door = new Vec3(0.9, 0.2, 0.1), Bonnet = new Vec3(0, 0.3, 1.9), Tank = new Vec3(-0.6, -0.2, -1.6);

        [Test]
        public void SpotsAreTheFrontQuarterAndTheLowRearQuarter()
        {
            Assert.That(CarBurn.SpotOf(Bonnet, Size), Is.EqualTo(HitSpot.Engine));
            Assert.That(CarBurn.SpotOf(Tank, Size), Is.EqualTo(HitSpot.Tank));
            Assert.That(CarBurn.SpotOf(Door, Size), Is.EqualTo(HitSpot.Body));
            Assert.That(CarBurn.SpotOf(new Vec3(0, 0.6, -1.8), Size), Is.EqualTo(HitSpot.Body), "the rear window is no tank");
        }

        [Test]
        public void ShotsRunTheStagesInOrderToAWreck()
        {
            var burn = new CarBurn();
            var seen = new List<EngineStage> { burn.Stage };
            int shots = 0;
            while (!burn.Burning && shots < 100)
            {
                burn.Hit(0.105, Door, Size);
                shots++;
                if (burn.Stage != seen[seen.Count - 1]) seen.Add(burn.Stage);
            }
            Assert.That(burn.Burning, "a car shot long enough burns");
            Assert.That(seen, Is.EqualTo(new[] { EngineStage.Clean, EngineStage.Light, EngineStage.Dark, EngineStage.Fire }));
            Assert.That(burn.EngineDead, "the health went first: the engine is dead");
            Assert.That(shots, Is.InRange(10, 20), "a pistol's rounds into the doors");
            BurnEvents events = BurnEvents.None;
            double t = 0;
            for (; t < 10 && !burn.Exploded; t += 0.05) events |= burn.Update(0.05);
            Assert.That(events.HasFlag(BurnEvents.Exploded));
            Assert.That(t, Is.EqualTo(CarBurn.FireFuseSeconds).Within(0.06));
            Assert.That(burn.Stage, Is.EqualTo(EngineStage.Wreck));
            Assert.That(burn.Drivable, Is.False);
            Assert.That(burn.Hit(0.5, Door, Size), Is.EqualTo(BurnEvents.None), "a wreck takes nothing");
        }

        [Test]
        public void TheEngineBayBurnsBeforeTheHealthIsGone()
        {
            var burn = new CarBurn();
            int shots = 0;
            while (!burn.Burning && shots < 100) { burn.Hit(0.105, Bonnet, Size); shots++; }
            Assert.That(shots, Is.LessThanOrEqualTo(7));
            Assert.That(burn.State.Health, Is.GreaterThan(0));
        }

        [Test]
        public void DarkMisfiresAndLosesPower()
        {
            var burn = new CarBurn();
            burn.State.Engine = 0.6;
            burn.Hit(0.01, Door, Size);
            Assert.That(burn.Stage, Is.EqualTo(EngineStage.Dark));
            double least = 1, most = 0;
            for (long tick = 0; tick < 29; tick++)
            {
                double p = burn.PowerScale(tick, "car-1");
                least = System.Math.Min(least, p);
                most = System.Math.Max(most, p);
            }
            Assert.That(most, Is.LessThan(0.6), "power loss");
            Assert.That(least, Is.LessThan(most * 0.5), "misfires");
        }

        [Test]
        public void TheTankLeaksThenBurnsOnTheNextHit()
        {
            var burn = new CarBurn();
            Assert.That(burn.Hit(0.05, Tank, Size).HasFlag(BurnEvents.Leak));
            Assert.That(burn.Leaking && !burn.Burning);
            Assert.That(burn.Hit(0.05, Tank, Size).HasFlag(BurnEvents.Ignited));
            Assert.That(burn.Burning && !burn.Leaking);
            Assert.That(burn.Stage, Is.EqualTo(EngineStage.Fire));
        }

        [Test]
        public void ALeakRunsDryWithoutFire()
        {
            var burn = new CarBurn();
            burn.Hit(0.05, Tank, Size);
            for (double t = 0; t < CarBurn.LeakSeconds + 1; t += 0.1) burn.Update(0.1);
            Assert.That(burn.Leaking, Is.False);
            Assert.That(burn.Burning, Is.False);
        }

        [Test]
        public void TheBlastFallsOffWithDistance()
        {
            Assert.That(CarBurn.BlastFalloff(0), Is.EqualTo(1));
            Assert.That(CarBurn.BlastFalloff(CarBurn.BlastCore), Is.EqualTo(1));
            Assert.That(CarBurn.BlastFalloff(CarBurn.BlastRadius), Is.EqualTo(0));
            Assert.That(CarBurn.BlastFalloff(50), Is.EqualTo(0));
            double last = 1;
            for (double d = CarBurn.BlastCore + 0.5; d < CarBurn.BlastRadius; d += 0.5)
            {
                double f = CarBurn.BlastFalloff(d);
                Assert.That(f, Is.LessThan(last).And.GreaterThan(0), $"at {d} m");
                last = f;
            }
        }

        [Test]
        public void ABlastCloseBySetsACarOnFireAndOneFarOffOnlyDamagesIt()
        {
            var near = new CarBurn();
            Assert.That(near.Blast(CarBurn.BlastFalloff(3)).HasFlag(BurnEvents.Ignited));
            var far = new CarBurn();
            far.Blast(CarBurn.BlastFalloff(7.5));
            Assert.That(far.Burning, Is.False);
            Assert.That(far.State.Health, Is.LessThan(1));
        }

        [Test]
        public void CrashDamageInTheSharedStateIsSeen()
        {
            var state = new DamageState();
            var burn = new CarBurn(state);
            VehicleDamage.Accumulate(state, 0.62, new Vec3(0, 0, 2), new Vec3(0, 0, 1), Size);
            Assert.That(burn.Update(0.02).HasFlag(BurnEvents.Ignited), "a front crash of 0.62 puts the engine past 0.72");
        }

        [Test]
        public void AWreckGoesOnlyWhenOldAndUnseen()
        {
            var burn = new CarBurn();
            burn.Explode();
            burn.Update(CarBurn.WreckSeconds - 1);
            Assert.That(burn.CanDespawn(false), Is.False);
            burn.Update(2);
            Assert.That(burn.CanDespawn(true), Is.False);
            Assert.That(burn.CanDespawn(false), Is.True);
            Assert.That(burn.PowerScale(0, "x"), Is.EqualTo(0));
        }
    
        [Test]
        public void ARepairTakesASmokingLeakingCarBackToClean()
        {
            var state = new DamageState();
            var burn = new CarBurn(state);
            for (int i = 0; i < 6; i++) burn.Hit(0.105, Door, Size);
            burn.Hit(0.05, Tank, Size);
            Assert.That(burn.Smoking && burn.Leaking, "shot up: smoking, the tank holed");
            Assert.That(burn.Repair(), Is.True);
            Assert.That(burn.Stage, Is.EqualTo(EngineStage.Clean));
            Assert.That(burn.Smoking || burn.Leaking || burn.Burning, Is.False);
            Assert.That(state.Health, Is.EqualTo(1));
            Assert.That(state.Engine, Is.EqualTo(0));
            Assert.That(state.Zones, Is.All.EqualTo(0));
            Assert.That(burn.Update(0.5), Is.EqualTo(BurnEvents.None), "nothing comes back on the next update");
            Assert.That(burn.PowerScale(10, "x"), Is.EqualTo(1).Within(1e-9));
        }

        [Test]
        public void ARepairPutsOutAFireButAWreckStaysAWreck()
        {
            var burn = new CarBurn();
            burn.Ignite();
            Assert.That(burn.Repair(), Is.True);
            Assert.That(burn.Burning, Is.False);
            Assert.That(burn.Update(CarBurn.FireFuseSeconds + 1).HasFlag(BurnEvents.Exploded), Is.False, "the fuse is out");
            var wreck = new CarBurn();
            wreck.Explode();
            Assert.That(wreck.Repair(), Is.False);
            Assert.That(wreck.Exploded && wreck.Stage == EngineStage.Wreck && wreck.State.Health == 0);
        }
}
}
