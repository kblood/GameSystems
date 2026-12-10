using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>Car cover from the vehicle shape (COVER_PLAN §5.4): rails, template slots, lips never above the traced solid.</summary>
    public class CarTests
    {
        static CarCoverResult Build(VehicleDef d, double x = 0, double z = 0, double ux = 1, double uz = 0) =>
            CarCover.Build(d.Id, new VehicleShape(d), new CarPose(x, 0, z, ux, uz), Fx.Cfg);

        [Test]
        public void SmallCarNosesAreConcealmentOnly()
        {
            foreach (var d in new[] { Fx.Mote(), Fx.Vireo() })
            {
                var c = Build(d);
                var nose = c.Rails.Single(r => r.Id.EndsWith(":nose"));
                var tail = c.Rails.Single(r => r.Id.EndsWith(":tail"));
                Assert.That(nose.Cls, Is.EqualTo(RailClass.Conceal), d.Id);
                Assert.That(tail.Cls, Is.EqualTo(RailClass.Conceal), d.Id);
                Assert.That(c.Slots.Any(s => s.Id.EndsWith(":nose") || s.Id.EndsWith(":tail")), Is.False, "no slot behind a lip under 1.02 m");
            }
        }

        [Test]
        public void SuvAndVanGiveRealCover()
        {
            var suv = Build(Fx.Halden());
            Assert.That(suv.Slots.Select(s => s.Id.Split(':').Last()), Is.EquivalentTo(Fx.Cfg.sources.vehicle.templates));
            var van = Build(Fx.Tolvan());
            Assert.That(van.Rails.All(r => r.Cls == RailClass.High), Is.True);
            Assert.That(van.Slots.All(s => s.HidePosture == "high-hide"), Is.True);
        }

        [Test]
        public void NoLipAboveTheTracedSolid()
        {
            foreach (var d in Fx.Cars())
            {
                var shape = new VehicleShape(d);
                var c = Build(d);
                double top = shape.Body.Max(p => p.Cy + p.Sy / 2);
                if (Fx.Cfg.sources.vehicle.glassStopsBullets) top = Math.Max(top, shape.Cabin.Cy + shape.Cabin.Sy / 2);
                foreach (var r in c.Rails) Assert.That(r.Top, Is.LessThanOrEqualTo(top + 0.001), r.Id);
                foreach (var s in c.Slots)
                {
                    double localZ = s.Z; // pose at origin, local +z = world +z for (ux, uz) = (1, 0)
                    Assert.That(s.Lip, Is.LessThanOrEqualTo(shape.SideLipAt(Clamp(localZ, shape.BodyRear, shape.BodyFront), true) + 0.002).Or.LessThanOrEqualTo(shape.EndLip + 0.002), s.Id);
                    Assert.That(s.Lip, Is.LessThanOrEqualTo(d.DimensionsM[1] + 0.001), s.Id);
                }
                Assert.That(shape.UpperTop, Is.LessThanOrEqualTo(d.DimensionsM[1]));
            }
        }

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        [Test]
        public void SideRailsSplitAtTheCabin()
        {
            var c = Build(Fx.Mote());
            var left = c.Rails.Where(r => r.Id.Contains(":left:")).OrderBy(r => r.Az).ToList();
            Assert.That(left.Count, Is.EqualTo(3));
            Assert.That(left.Select(r => r.Cls), Is.EqualTo(new[] { RailClass.Conceal, RailClass.High, RailClass.Conceal }));
            Assert.That(left[0].EndA, Is.EqualTo(EndKind.Convex));
            Assert.That(left[2].EndB, Is.EqualTo(EndKind.Convex));
            Assert.That(left[1].EndA, Is.EqualTo(EndKind.Open));
        }

        [Test]
        public void EngineBlockSlotsAreAtTheFront()
        {
            var c = Build(Fx.Halden());
            var eb = c.Slots.Where(s => s.Flags.EngineBlock).Select(s => s.Id.Split(':').Last()).ToList();
            Assert.That(eb, Is.EquivalentTo(new[] { "nose", "wheelFL", "wheelFR" }));
        }

        [Test]
        public void RotatedCarSlotsRotateWithIt()
        {
            // Yaw 90°: local x → world (0, -1), local +z (forward) → world (1, 0).
            var a = Build(Fx.Halden());
            var b = Build(Fx.Halden(), 10, 20, 0, -1);
            Assert.That(b.Slots.Select(s => s.Id), Is.EqualTo(a.Slots.Select(s => s.Id)), "template ids do not depend on pose");
            var na = a.Slots.Single(s => s.Id.EndsWith(":nose"));
            var nb = b.Slots.Single(s => s.Id.EndsWith(":nose"));
            Assert.That(nb.X, Is.EqualTo(10 + na.Z).Within(0.002));
            Assert.That(nb.Z, Is.EqualTo(20 - na.X).Within(0.002));
            Assert.That(nb.Nx, Is.EqualTo(1).Within(1e-4));
        }

        [Test]
        public void SchemaOneFallbackUsesChassisBox()
        {
            var d = VehicleDef.Fallback("old", Fx.Cfg.sources.vehicle.fallbackDims);
            var shape = new VehicleShape(d);
            var c = CarCover.Build("old", shape, new CarPose(0, 0, 0, 1, 0), Fx.Cfg);
            Assert.That(c.Rails, Is.Not.Empty);
            Assert.That(c.Rails.Max(r => r.Top), Is.LessThanOrEqualTo(Math.Max(shape.UpperTop, shape.Cabin.Cy + shape.Cabin.Sy / 2) + 0.001));
            Assert.That(shape.UpperTop, Is.EqualTo(1.45 * 0.64).Within(1e-9), "schema 1: the chassis box");
        }

        [Test]
        public void GlassSettingLowersSideLip()
        {
            var cfg = new CoverConfig();
            cfg.sources.vehicle.glassStopsBullets = false;
            var shape = new VehicleShape(Fx.Mote());
            var c = CarCover.Build("m", shape, new CarPose(0, 0, 0, 1, 0), cfg);
            Assert.That(c.Rails.All(r => r.Cls == RailClass.Conceal), Is.True, "without glass the mote is under 1.02 m everywhere");
            Assert.That(c.Slots, Is.Empty);
        }
    }
}
