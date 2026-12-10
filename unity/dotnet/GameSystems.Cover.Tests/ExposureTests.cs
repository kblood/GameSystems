using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>The posture table as world points (COVER_PLAN §6.3).</summary>
    public class ExposureTests
    {
        static ExposureInput In(string posture, double lip = 1.1, int side = 1) =>
            new ExposureInput { X = 0, Y = 0, Z = 0.42, Posture = posture, Nx = 0, Nz = 1, Side = side, Lip = lip, LastShotAt = double.NegativeInfinity };

        // A low wall of lip 1.1 along x at z in [-0.2, 0]; the stand line is at z = 0.42.
        static bool Los(double ax, double ay, double az, double bx, double by, double bz) =>
            CoverMath.SegmentBlocked(ax, ay, az, bx, by, bz, new Obb2(0, -0.1, 1, 0, 5, 0.1), 0, 1.1);

        [Test]
        public void LowHideIsHiddenPopIsNot()
        {
            var hide = Exposure.Of(In("low-hide"), Fx.Cfg);
            var pop = Exposure.Of(In("pop"), Fx.Cfg);
            Assert.That(Exposure.HiddenFrom(hide, 0, 1.6, -15, Los), Is.True);
            Assert.That(Exposure.HiddenFrom(pop, 0, 1.6, -15, Los), Is.False);
            Assert.That(Exposure.Hittable(pop, 0, 1.6, -15, Los)?.Name, Is.EqualTo("head"));
            Assert.That(pop.DamageMul, Is.EqualTo(0.6));
            Assert.That(hide.Muzzle.Y, Is.LessThan(1.1), "a hidden muzzle stays under the lip");
            Assert.That(pop.Muzzle.Y, Is.GreaterThan(1.1 + 0.05), "a popped muzzle clears the lip");
        }

        [Test]
        public void LeanShiftsSidewaysByLateral()
        {
            var l = Exposure.Of(In("lean", 2.5, side: -1), Fx.Cfg);
            Assert.That(l.Eye.X, Is.EqualTo(0.42).Within(1e-12), "tangent (-nz, nx) = (-1, 0), side -1 → +x");
            Assert.That(l.DamageMul, Is.EqualTo(0.5));
        }

        [Test]
        public void BlindFireExposesHandsOverLowLipAndAroundHighEnd()
        {
            var low = Exposure.Of(In("blind", 1.1), Fx.Cfg);
            Assert.That(low.Points.Single().Name, Is.EqualTo("hands"));
            Assert.That(low.Points[0].Y, Is.EqualTo(1.25).Within(1e-12));
            Assert.That(low.Points[0].Z, Is.EqualTo(0).Within(1e-12), "at the wall face");
            Assert.That(low.DamageMul, Is.EqualTo(0.15));
            Assert.That(Exposure.HiddenFrom(low, 0, 1.6, -15, Los), Is.False, "never invulnerable (question 7)");
            var high = Exposure.Of(In("blind", 2.5, side: 1), Fx.Cfg);
            Assert.That(high.Points[0].X, Is.EqualTo(-0.42).Within(1e-12), "around the end on the +t side");
            var cfg = new CoverConfig();
            cfg.player.blind.handsExposed = false;
            Assert.That(Exposure.Of(In("blind"), cfg).Points, Is.Empty);
        }

        [Test]
        public void FiringRevealsForExposeAfterFire()
        {
            var i = In("low-hide");
            i.LastShotAt = 10;
            var e = Exposure.Of(i, Fx.Cfg);
            Assert.That(Exposure.HiddenFrom(e, 0, 1.6, -15, Los, now: 11.0), Is.False);
            Assert.That(Exposure.HiddenFrom(e, 0, 1.6, -15, Los, now: 11.5), Is.True);
        }

        [Test]
        public void StandingIsSeenOverLowCover()
        {
            var s = Exposure.Of(In("stand"), Fx.Cfg);
            Assert.That(Exposure.HiddenFrom(s, 0, 1.6, -15, Los), Is.False);
            Assert.That(s.Points.Select(p => p.Name), Is.EqualTo(new[] { "head", "chest" }));
        }
    }
}
