using GameSystems.PlayerState;
using NUnit.Framework;

namespace GameSystems.PlayerState.Tests
{
    public class VitalsTests
    {
        [Test]
        public void StartsAtTheBrowsersNumbers()
        {
            var v = new Vitals();
            Assert.AreEqual(100, v.Health); Assert.AreEqual(40, v.Armour); Assert.IsFalse(v.Dead);
        }

        [Test]
        public void ArmourTakesSixtyFivePercentWhileItLasts()
        {
            // resolve.js damagePlayer(100, 40, 20): absorbed min(40, 13) = 13, health 100 - 7.
            var v = new Vitals();
            var hit = v.Damage(20, "test");
            Assert.AreEqual(13, hit.Absorbed, 1e-9); Assert.AreEqual(7, hit.HealthLost, 1e-9);
            Assert.AreEqual(93, v.Health, 1e-9); Assert.AreEqual(27, v.Armour, 1e-9);
            // 100 more: the armour has 27 left of the 65 it would take, the health takes 73.
            v.Damage(100);
            Assert.AreEqual(0, v.Armour, 1e-9); Assert.AreEqual(20, v.Health, 1e-9);
            Assert.AreEqual((20.0, 0.0), Vitals.Split(20, 0, 0));
        }

        [Test]
        public void DeathStopsFurtherHitsAndRestoreRevives()
        {
            var v = new Vitals(armour: 0);
            int events = 0; string cause = null;
            v.Damaged += (h, c) => { events++; cause = c; };
            var hit = v.Damage(250, "crash");
            Assert.IsTrue(hit.Killed); Assert.IsTrue(v.Dead); Assert.AreEqual(0, v.Health);
            Assert.AreEqual(default(HitResult).Amount, v.Damage(10).Amount);
            Assert.AreEqual(0, v.Heal(10));
            Assert.AreEqual(1, events); Assert.AreEqual("crash", cause);
            v.Restore();
            Assert.AreEqual(100, v.Health); Assert.AreEqual(40, v.Armour); Assert.AreEqual(0, v.Hits);
        }

        [Test]
        public void HealAndArmourStopAtTheirMaximum()
        {
            var v = new Vitals();
            v.Damage(50);
            Assert.AreEqual(v.MaxHealth - (v.Health), v.Heal(1000), 1e-9);
            Assert.AreEqual(100, v.Health);
            Assert.AreEqual(32.5, v.AddArmour(100), 1e-9);
            Assert.AreEqual(40, v.Armour);
            Assert.AreEqual(0, v.Damage(double.NaN).Amount);
            Assert.AreEqual(0, v.Damage(-3).Amount);
        }
    }

    public class CrashInjuryTests
    {
        [Test]
        public void SmallKnocksDoNotHurt()
        {
            var c = new CrashInjury();
            Assert.AreEqual(0, c.Report(1, 3));
            Assert.AreEqual(0, c.Report(2, 6.9));
        }

        [Test]
        public void ACrashPaysItsLargestDeltaVOnce()
        {
            var c = new CrashInjury();
            double first = c.Report(5, 10);
            Assert.AreEqual(3 * 2.2, first, 1e-9);
            double more = c.Report(5, 14);
            Assert.AreEqual(4 * 2.2, more, 1e-9);
            Assert.AreEqual(0, c.Report(5, 12), "a smaller report of the same crash adds nothing");
            Assert.AreEqual(3 * 2.2, c.Report(6, 10), 1e-9, "another crash pays again");
        }

        [Test]
        public void ACrashIsCappedModestly()
        {
            var c = new CrashInjury();
            Assert.AreEqual(40, c.Report(1, 80));
            Assert.That(c.For(13.9), Is.InRange(14.0, 16.0), "a 50 km/h wall costs about 15 points");
        }
    }

    public class WalletTests
    {
        [Test]
        public void StartsAt350AndCredits()
        {
            var w = new Wallet();
            int cash = 0, delta = 0;
            w.Changed += (c, d) => { cash = c; delta = d; };
            Assert.AreEqual(350, w.Cash);
            w.Credit(115);
            Assert.AreEqual(465, w.Cash); Assert.AreEqual(465, cash); Assert.AreEqual(115, delta); Assert.AreEqual(115, w.Earned);
            w.Credit(0); w.Credit(-5);
            Assert.AreEqual(465, w.Cash);
        }

        [Test]
        public void SpendsWholeOrPartial()
        {
            var w = new Wallet(100);
            Assert.AreEqual(0, w.Spend(150));
            Assert.AreEqual(100, w.Cash);
            Assert.AreEqual(100, w.Spend(150, partial: true));
            Assert.AreEqual(0, w.Cash);
            w.Credit(int.MaxValue); w.Credit(10);
            Assert.AreEqual(int.MaxValue, w.Cash);
        }

        [Test]
        public void FormatsLikeTheBrowser()
        {
            Assert.AreEqual("$1,050", Wallet.Format(1050));
            Assert.AreEqual("$0", Wallet.Format(0));
            Assert.AreEqual("-$75", Wallet.Format(-75));
        }
    }

    public class CashTickerTests
    {
        [Test]
        public void TheFirstStepShowsTheCashAtOnce()
        {
            var t = new CashTicker();
            t.Step(0.016, 350);
            Assert.AreEqual(350, t.Shown); Assert.AreEqual("", t.DeltaText); Assert.AreEqual(0, t.Flash);
        }

        [Test]
        public void AGainPopsAndRollsUp()
        {
            var t = new CashTicker();
            t.Step(0.016, 350);
            t.Step(0.016, 465);
            Assert.AreEqual("+$115", t.DeltaText); Assert.AreEqual(1, t.Flash, 1e-9); Assert.IsTrue(t.FlashGain);
            Assert.AreEqual(350, t.Shown, "the roll starts with the next frame");
            t.Step(0.3, 465);
            Assert.That(t.Shown, Is.InRange(351, 464));
            for (int i = 0; i < 60; i++) t.Step(0.016, 465);
            Assert.AreEqual(465, t.Shown);
            Assert.AreEqual(0, t.Flash);
            Assert.AreEqual("+$115", t.DeltaText, "still up after 1.3 s");
            for (int i = 0; i < 100; i++) t.Step(0.016, 465);
            Assert.AreEqual("", t.DeltaText); Assert.AreEqual(0, t.DeltaAlpha);
        }

        [Test]
        public void GainsInARowAddUpAndALossStartsAgain()
        {
            var t = new CashTicker();
            t.Step(0.016, 0);
            t.Step(0.016, 115);
            t.Step(0.5, 115);
            t.Step(0.016, 265);
            Assert.AreEqual("+$265", t.DeltaText);
            t.Step(0.5, 265);
            t.Step(0.016, 190);
            Assert.AreEqual("-$75", t.DeltaText); Assert.IsFalse(t.FlashGain);
        }

        [Test]
        public void ThePopupFadesOverItsLastPart()
        {
            var t = new CashTicker();
            t.Step(0, 0); t.Step(0, 10);
            Assert.AreEqual(1, t.DeltaAlpha);
            t.Step(t.PopupSeconds - t.FadeSeconds / 2, 10);
            Assert.AreEqual(0.5, t.DeltaAlpha, 1e-6);
        }
    }
}

namespace GameSystems.PlayerState.Tests
{
    public class HospitalTests
    {
        static readonly HospitalSpot[] Four =
        {
            new HospitalSpot("hospital-1", 25, 0.16, 13.65, 1.5708), new HospitalSpot("hospital-2", -567.28, 0.16, 13.65, 1.5708),
            new HospitalSpot("hospital-3", -567.28, 0.16, -13.65, 1.5708), new HospitalSpot("hospital-4", 25, 0.16, -13.65, 1.5708),
        };

        [Test]
        public void TheNearestHospitalByFlatDistance()
        {
            // combat/index.js nearestHospital: the first strictly nearer one wins
            Assert.IsTrue(HospitalRules.Nearest(Four, 295.6, 277.7, out var h));
            Assert.AreEqual("hospital-1", h.Id);
            Assert.IsTrue(HospitalRules.Nearest(Four, 100, -300, out h));
            Assert.AreEqual("hospital-4", h.Id);
            Assert.IsTrue(HospitalRules.Nearest(Four, -500, -2, out h));
            Assert.AreEqual("hospital-3", h.Id);
            Assert.IsTrue(HospitalRules.Nearest(Four, -500, 0, out h), "a tie: the first listed");
            Assert.AreEqual("hospital-2", h.Id);
            Assert.IsFalse(HospitalRules.Nearest(new HospitalSpot[0], 0, 0, out _));
            Assert.IsFalse(HospitalRules.Nearest(null, 0, 0, out _));
        }

        [Test]
        public void TheBillIsSeventyFiveOrWhatThereIs()
        {
            // economy/model.js PRICES.hospital 75, index.js wallet.spend(PRICES.hospital, true)
            var w = new Wallet();
            Assert.AreEqual(75, HospitalRules.Bill(w));
            Assert.AreEqual(275, w.Cash);
            var poor = new Wallet(40);
            Assert.AreEqual(40, HospitalRules.Bill(poor));
            Assert.AreEqual(0, poor.Cash);
            Assert.AreEqual(0, HospitalRules.Bill(poor));
            Assert.AreEqual(0, HospitalRules.Bill(null));
            Assert.AreEqual(1.8, HospitalRules.DownSeconds, 1e-9);
            Assert.IsFalse(HospitalRules.LoseWeapons, "the browser keeps the guns");
        }
    }
}
