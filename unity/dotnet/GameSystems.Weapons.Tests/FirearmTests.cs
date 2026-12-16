using System;
using System.IO;
using GameSystems.Weapons;
using NUnit.Framework;

namespace GameSystems.Weapons.Tests
{
    public class FirearmTests
    {
        static WeaponManifest manifest;

        [OneTimeSetUp]
        public void Load() => manifest = WeaponManifest.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "manifest.json")));

        [Test]
        public void ReadsTheFiringNumbersOfTheBrowserBuild()
        {
            var k = manifest.Get("kestrel").Fire;
            Assert.That(k.Capacity, Is.EqualTo(15));
            Assert.That(k.Damage, Is.EqualTo(38));
            Assert.That(k.Range, Is.EqualTo(70));
            Assert.That(k.Reload, Is.EqualTo(1.15).Within(1e-9));
            Assert.That(k.SpreadAim, Is.EqualTo(0.0016).Within(1e-9));
            Assert.That(k.RecoilVertical, Is.EqualTo(0.016).Within(1e-9));
            Assert.That(k.DefaultMode, Is.EqualTo("semi"));
            Assert.That(k.ReloadPerRound, Is.False);
            var b = manifest.Get("brant").Fire;
            Assert.That(b.Pellets, Is.EqualTo(9));
            Assert.That(b.ReloadPerRound, Is.True);
            Assert.That(b.Capacity, Is.EqualTo(6));
            var c = manifest.Get("corvid").Fire;
            Assert.That(c.DefaultMode, Is.EqualTo("auto"));
            Assert.That(c.Burst, Is.EqualTo(3));
            Assert.That(c.Modes, Is.EqualTo(new[] { "semi", "burst", "auto" }));
            Assert.That(manifest.Get("osprey").Fire.DefaultMode, Is.EqualTo("semi"), "the catalog's default, not the last mode");
            var w = manifest.Get("kestrel");
            Assert.That(w.SoundBank, Is.EqualTo("pistol"));
            Assert.That(w.Loudness, Is.EqualTo(35));
            Assert.That(w.SoundMix, Is.Not.Null);
            Assert.That(w.SoundMix.FarPop, Is.EqualTo(1400));
            foreach (var x in manifest.Weapons) Assert.That(x.Fire != null, Is.EqualTo(x.Firearm), x.Id);
        }

        [Test]
        public void MagazineReloadMovesRoundsFromTheReserve()
        {
            var s = new FirearmState(manifest.Get("kestrel").Fire, rounds: 2, reserve: 20);
            double t = 0;
            Assert.That(s.Fire(t, true), Is.EqualTo(TriggerResult.Shot));
            Assert.That(s.Fire(t + 0.05, true), Is.EqualTo(TriggerResult.None), "the interval holds the next shot");
            t += 0.2;
            Assert.That(s.Fire(t, true), Is.EqualTo(TriggerResult.Shot));
            t += 0.2;
            Assert.That(s.Fire(t, true), Is.EqualTo(TriggerResult.Empty));
            Assert.That(s.Fire(t, false), Is.EqualTo(TriggerResult.None), "semi: holding does not fire");
            Assert.That(s.Reload(t), Is.True);
            Assert.That(s.Reload(t), Is.False, "one reload at a time");
            Assert.That(s.Fire(t + 0.5, true), Is.EqualTo(TriggerResult.None), "no shot mid-magazine change");
            s.Update(t + 1.0);
            Assert.That(s.Rounds, Is.EqualTo(0));
            s.Update(t + 1.15);
            Assert.That(s.Rounds, Is.EqualTo(15));
            Assert.That(s.Reserve, Is.EqualTo(5));
            Assert.That(s.Reload(t + 2), Is.False, "a full magazine does not reload");
            s = new FirearmState(manifest.Get("kestrel").Fire, rounds: 0, reserve: 0);
            Assert.That(s.Reload(0), Is.False, "nothing to load");
        }

        [Test]
        public void TubeLoadsRoundByRoundAndMayFireMidReload()
        {
            var s = new FirearmState(manifest.Get("brant").Fire, rounds: 1, reserve: 10);
            Assert.That(s.Reload(0), Is.True);
            s.Update(0.5);
            Assert.That(s.Rounds, Is.EqualTo(2));
            s.Update(1.0);
            Assert.That(s.Rounds, Is.EqualTo(3));
            Assert.That(s.Fire(1.1, true), Is.EqualTo(TriggerResult.Shot), "a pump fires mid-reload");
            Assert.That(s.Reloading, Is.False);
            Assert.That(s.Rounds, Is.EqualTo(2));
            Assert.That(s.Reload(2), Is.True);
            s.Update(100);
            Assert.That(s.Rounds, Is.EqualTo(6));
            Assert.That(s.Reserve, Is.EqualTo(4));
        }

        [Test]
        public void AutoFiresWhileHeldAndBurstFinishesItself()
        {
            var stats = manifest.Get("corvid").Fire;
            var s = new FirearmState(stats);
            Assert.That(s.Mode, Is.EqualTo("auto"));
            int shots = 0;
            for (double t = 0; t < 1.0; t += 0.01) if (s.Fire(t, t == 0) == TriggerResult.Shot) shots++;
            Assert.That(shots, Is.EqualTo(12), "1 s of held trigger at 0.086 s");
            s = new FirearmState(stats);
            Assert.That(s.ToggleMode(), Is.EqualTo("semi"));
            Assert.That(s.ToggleMode(), Is.EqualTo("burst"));
            shots = 0;
            for (double t = 0; t < 1.0; t += 0.01) if (s.Fire(t, t == 0) == TriggerResult.Shot) shots++;
            Assert.That(shots, Is.EqualTo(3), "one press, one burst of three");
        }

        [Test]
        public void PickupFillsTheReserveToFiveMagazines()
        {
            var s = new FirearmState(manifest.Get("kestrel").Fire, reserve: 60);
            Assert.That(s.Pickup(30), Is.EqualTo(15));
            Assert.That(s.Reserve, Is.EqualTo(75));
            Assert.That(s.Pickup(5), Is.EqualTo(0));
        }

        [Test]
        public void RecoilBloomsTheConeAndRecovers()
        {
            var k = manifest.Get("kestrel").Fire;
            var r = new RecoilState();
            Assert.That(r.Spread(k, true), Is.EqualTo(0.0016).Within(1e-12));
            Assert.That(r.Spread(k, false), Is.EqualTo(0.0064).Within(1e-12));
            r.Shot(k);
            Assert.That(r.Spread(k, true), Is.EqualTo(0.0016 + 0.004).Within(1e-12));
            for (int i = 0; i < 20; i++) r.Shot(k);
            Assert.That(r.Heat, Is.EqualTo(RecoilState.MaxHeat).Within(1e-12));
            Assert.That(r.Spread(k, true), Is.EqualTo(0.0016 + 0.004 * 0.075 / 0.016).Within(1e-12), "the heat is capped");
            Assert.That(r.Spread(k, false), Is.LessThanOrEqualTo(k.SpreadMax));
            r.Recover(10, k);
            Assert.That(r.Heat, Is.EqualTo(0));
        }

        [Test]
        public void PelletsStayInsideTheCone()
        {
            var rng = new Random(3);
            double spread = 0.026, sumR = 0, sumU = 0;
            for (int i = 0; i < 2000; i++)
            {
                ShotCone.Sample(spread, rng.NextDouble(), rng.NextDouble(), out double right, out double up);
                Assert.That(Math.Sqrt(right * right + up * up), Is.LessThanOrEqualTo(spread + 1e-12));
                sumR += right; sumU += up;
            }
            Assert.That(Math.Abs(sumR / 2000), Is.LessThan(spread * 0.1), "centred");
            Assert.That(Math.Abs(sumU / 2000), Is.LessThan(spread * 0.1), "centred");
        }

        [Test]
        public void DamageFallsOffPastTheFalloffPoint()
        {
            var k = manifest.Get("kestrel").Fire;
            Assert.That(k.DamageAt(10), Is.EqualTo(38));
            Assert.That(k.DamageAt(70), Is.EqualTo(38 / 3.0).Within(1e-9));
            Assert.That(k.DamageAt(71), Is.EqualTo(0));
        }
    }

    public class GunshotMixTests
    {
        static readonly GunshotProfile Pistol = new GunshotProfile();

        [Test]
        public void OwnShotIsFullAndDistantShotIsAPopWithATail()
        {
            var limits = GunshotLimits.For("HIGH");
            var own = GunshotMix.Shot(0, 35, Pistol, limits, own: true);
            Assert.That(own.Crack, Is.EqualTo(1).Within(1e-12));
            Assert.That(own.Delay, Is.EqualTo(0));
            Assert.That(own.Mech, Is.GreaterThan(0));
            var near = GunshotMix.Shot(4.2, 35, Pistol, limits, own: false);
            Assert.That(near.Crack, Is.EqualTo(0.5).Within(1e-9), "-6 dB at 0.12 L");
            var far = GunshotMix.Shot(200, 35, Pistol, limits, own: false);
            Assert.That(far.Far, Is.True);
            Assert.That(far.Body, Is.EqualTo(0));
            Assert.That(far.Filter, Is.EqualTo(GunshotFilter.BandPass));
            Assert.That(far.Tail, Is.GreaterThan(far.Crack / 1.6), "a distant shot is mostly echo");
            Assert.That(far.Delay, Is.EqualTo(200 / 343.0).Within(1e-9));
            Assert.That(GunshotMix.Shot(350, 35, Pistol, limits, own: false), Is.Null, "out of earshot at 10 L");
        }

        [Test]
        public void MinimalTierDropsTheMechanics()
        {
            Assert.That(GunshotMix.Shot(0, 35, Pistol, GunshotLimits.For("MINIMAL"), own: true).Mech, Is.EqualTo(0));
            Assert.That(GunshotMix.Shot(0, 35, Pistol, GunshotLimits.For("LOW"), own: true).Mech, Is.GreaterThan(0));
            Assert.That(GunshotMix.Shot(5, 35, Pistol, GunshotLimits.For("LOW"), own: false).Mech, Is.EqualTo(0));
        }

        [Test]
        public void TakesNeverRepeatBackToBack()
        {
            var rng = new Random(1);
            int last = -1;
            for (int i = 0; i < 200; i++)
            {
                int take = GunshotMix.PickTake(3, last, rng.NextDouble());
                Assert.That(take, Is.InRange(0, 2));
                Assert.That(take, Is.Not.EqualTo(last));
                last = take;
            }
            Assert.That(GunshotMix.FileName("crack", "pistol", 0), Is.EqualTo("crack_pistol_01"));
        }
    }
}
