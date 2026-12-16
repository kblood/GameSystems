using System;
using System.IO;
using GameSystems.Weapons;
using NUnit.Framework;

namespace GameSystems.Weapons.Tests
{
    public class WeaponPoseTests
    {
        static WeaponManifest manifest;

        [OneTimeSetUp]
        public void Load() => manifest = WeaponManifest.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "manifest.json")));

        [Test]
        public void ClassesByAnimClassOrClass()
        {
            Assert.That(PoseClass.For(manifest.Get("kestrel")), Is.SameAs(PoseClass.Pistol));
            Assert.That(PoseClass.For(manifest.Get("brant")), Is.SameAs(PoseClass.Rifle), "shotguns hold like a rifle");
            Assert.That(PoseClass.For(manifest.Get("corvid")), Is.SameAs(PoseClass.Rifle));
            Assert.That(PoseClass.Of("revolver"), Is.SameAs(PoseClass.Pistol));
            Assert.That(PoseClass.Of("bat"), Is.Null);
            Assert.That(PoseClass.For(null), Is.SameAs(PoseClass.Pistol));
            Assert.That(PoseClass.Rifle.Long && PoseClass.Rifle.Hands == 2, Is.True);
            Assert.That(PoseClass.Pistol.Run.OneHand, Is.True, "a pistol runs one-handed");
            Assert.That(PoseClass.Rifle.Hip.Place, Is.EqualTo(StancePlace.Stock));
            Assert.That(PoseClass.Pistol.Ads.Place, Is.EqualTo(StancePlace.Sight));
        }

        [Test]
        public void HandFramesAreOrthonormalEnough()
        {
            foreach (var h in new[] { HandFrame.Firing, HandFrame.FiringLong, HandFrame.PistolSupport, HandFrame.Handguard, HandFrame.MagHold, HandFrame.MagStrip, HandFrame.Slide, HandFrame.Pinch, HandFrame.Pouch })
            {
                Assert.That(Len(h.F), Is.EqualTo(1).Within(1e-9));
                Assert.That(Len(h.D), Is.EqualTo(1).Within(1e-9));
                Assert.That(Math.Abs(h.F.X * h.D.X + h.F.Y * h.D.Y + h.F.Z * h.D.Z), Is.LessThan(0.45), "F and D are near perpendicular");
            }
        }

        [Test]
        public void SocketsFromTheManifestWithFallbacks()
        {
            var rifle = PoseSockets.Of(manifest.Get("corvid"), PoseClass.Rifle);
            Assert.That(rifle.Stock.HasValue && rifle.Support.HasValue, Is.True);
            Assert.That(rifle.Muzzle.Z, Is.LessThan(rifle.Support.Value.Z), "the foregrip is behind the muzzle");
            Assert.That(rifle.Support.Value.Z, Is.LessThan(rifle.Grip.Z), "and in front of the grip");
            Assert.That(rifle.Stock.Value.Z, Is.GreaterThan(rifle.Grip.Z), "the stock is behind the grip");
            var shotgun = PoseSockets.Of(manifest.Get("brant"), PoseClass.Rifle);
            Assert.That(shotgun.Fallbacks, Does.Contain("magWell"), "a tube gun has no magazine well");
            Assert.That(shotgun.Fallbacks, Does.Not.Contain("stock"));
            var pistol = PoseSockets.Of(manifest.Get("kestrel"), PoseClass.Pistol);
            Assert.That(pistol.Stock.HasValue, Is.False);
            Assert.That(pistol.Support.HasValue, Is.True);
            var bare = PoseSockets.Of(null, PoseClass.Rifle);
            Assert.That(bare.Muzzle.Z, Is.LessThan(bare.Grip.Z - 0.4));
            Assert.That(bare.Fallbacks, Does.Contain("grip"));
        }

        [Test]
        public void RecoilPeaksFastAndSettles()
        {
            var r = new PoseRecoil(PoseClass.Pistol.Recoil, 7);
            r.Kick();
            double peak = 0, peakAt = 0, t = 0;
            for (int i = 0; i < 60; i++)
            {
                r.Update(1.0 / 120);
                t += 1.0 / 120;
                if (r.Pitch > peak) { peak = r.Pitch; peakAt = t; }
            }
            double rise = PoseClass.Pistol.Recoil.Rise * Math.PI / 180;
            Assert.That(peak, Is.InRange(rise * 0.8, rise * 1.5), "the muzzle rises about the profile's rise");
            Assert.That(peakAt, Is.InRange(0.02, 0.1), "and peaks quickly");
            for (int i = 0; i < 240; i++) r.Update(1.0 / 120);
            Assert.That(Math.Abs(r.Pitch), Is.LessThan(rise * 0.05), "then settles");
            Assert.That(Math.Abs(r.Back), Is.LessThan(0.002));
            var a = new PoseRecoil(PoseClass.Rifle.Recoil, 3);
            var b = new PoseRecoil(PoseClass.Rifle.Recoil, 3);
            a.Kick(); b.Kick(); a.Update(0.05); b.Update(0.05);
            Assert.That(a.Yaw, Is.EqualTo(b.Yaw), "seeded");
        }

        [Test]
        public void ReloadKeysAndTiers()
        {
            ReloadKey.Between(PoseClass.Rifle.ReloadKeys(false), 0.5, out var from, out var to, out var s);
            Assert.That(from.U, Is.LessThanOrEqualTo(0.5));
            Assert.That(to.U, Is.GreaterThan(0.5));
            Assert.That(s, Is.InRange(0.0, 1.0));
            Assert.That(PoseClass.Rifle.ReloadKeys(true), Is.SameAs(ReloadKey.TubeRound));
            Assert.That(PoseTier.For("minimal").Fingers || PoseTier.For("MINIMAL").Look, Is.False);
            Assert.That(PoseTier.For("HIGH").Fingers, Is.True);
            Assert.That(PoseMount.Named(PoseClass.Rifle.Holster), Is.SameAs(PoseMount.Back));
        }

        static double Len(WeaponPoint p) => Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
    }
}
