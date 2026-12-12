using System;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class CollisionEstimateTests
    {
        static CollisionEstimate.Body Car(double mass, Vec3 inertia, Vec3 linear, Vec3 angular = default) => new CollisionEstimate.Body
        {
            InverseMass = 1 / mass,
            InverseInertia = Mat3.RotatedDiagonal(Quat.Identity, new Vec3(1 / inertia.X, 1 / inertia.Y, 1 / inertia.Z)),
            Centre = Vec3.Zero, Linear = linear, Angular = angular,
        };

        [Test]
        public void HeadOnThroughTheCentreStopsTheWholeMass()
        {
            var car = Car(1500, new Vec3(2500, 2800, 900), new Vec3(0, 0, 12));
            double j = CollisionEstimate.Total(car, CollisionEstimate.Body.Static, new[] { new Vec3(0, 0, 2.2) }, new Vec3(0, 0, 1), 0.65, 0);
            Assert.That(j, Is.EqualTo(1500 * 12).Within(1e-6));
        }

        [Test]
        public void OneOffCentrePointTakesTheEffectiveMass()
        {
            // one point, no friction: one pass of 1 / (1/m + (I^-1 (r x n)) . (r x n)) times the closing speed at the point
            var car = Car(1500, new Vec3(2500, 2800, 900), new Vec3(0, 0, 12));
            var r = new Vec3(0.9, 0.3, 2.2);
            var n = new Vec3(0, 0, 1);
            Vec3 rn = Vec3.Cross(r, n);
            double k = 1 / 1500.0 + rn.X * rn.X / 2500 + rn.Y * rn.Y / 2800 + rn.Z * rn.Z / 900;
            double j = CollisionEstimate.Total(car, CollisionEstimate.Body.Static, new[] { r }, n, 0, 0);
            Assert.That(j, Is.EqualTo(12 / k).Within(1e-6));
            Assert.That(j, Is.LessThan(1500 * 12));
        }

        [Test]
        public void SymmetricFaceStopsTheWholeMassAndRestitutionAddsTheRebound()
        {
            var car = Car(1500, new Vec3(2500, 2800, 900), new Vec3(0, 0, 12));
            // a face round the centre (ten sequential-impulse passes, as Jolt: close to the exact stop, not exactly on it)
            var face = new[] { new Vec3(-0.8, -0.35, 2.2), new Vec3(0.8, -0.35, 2.2), new Vec3(0.8, 0.35, 2.2), new Vec3(-0.8, 0.35, 2.2) };
            var each = new double[4];
            double j = CollisionEstimate.Total(car, CollisionEstimate.Body.Static, face, new Vec3(0, 0, 1), 0.65, 0, impulses: each);
            Assert.That(j, Is.EqualTo(1500 * 12).Within(1.5).Percent);
            Assert.That(each.Sum(), Is.EqualTo(j).Within(1e-9));
            double bounce = CollisionEstimate.Total(car, CollisionEstimate.Body.Static, face, new Vec3(0, 0, 1), 0.65, 0.5);
            Assert.That(bounce, Is.EqualTo(1500 * 18).Within(1.5).Percent);
        }

        [Test]
        public void SeparatingContactTakesNoImpulse()
        {
            var car = Car(1500, new Vec3(2500, 2800, 900), new Vec3(0, 0, -3));
            Assert.That(CollisionEstimate.Total(car, CollisionEstimate.Body.Static, new[] { new Vec3(0.5, 0, 2.2) }, new Vec3(0, 0, 1), 0.65, 0),
                Is.Zero);
        }

        [Test]
        public void TwoEqualCarsHeadOnShareTheStop()
        {
            var a = Car(1500, new Vec3(2500, 2800, 900), new Vec3(0, 0, 10));
            var b = Car(1500, new Vec3(2500, 2800, 900), new Vec3(0, 0, -10));
            b.Centre = new Vec3(0, 0, 4.4);
            double j = CollisionEstimate.Total(a, b, new[] { new Vec3(0, 0, 2.2) }, new Vec3(0, 0, 1), 0, 0);
            // closing 20 m/s, reduced mass 750 kg
            Assert.That(j, Is.EqualTo(750 * 20).Within(1e-6));
        }

        /// <summary>
        /// The OpenCity wall run: a Vireo at 13.41 m/s into a wall 17.7 degrees off square, the front right corner's vertical edge
        /// on it. The browser (Jolt's estimate) reported delta-v 12.49 of a 12.79 m/s closing speed: the estimate stops nearly the
        /// whole car on the first tick, so the crash's one crumple comes at once (the next ticks, bounded by the closing speed, grow
        /// it by under the 0.4 m/s that would crumple again).
        /// </summary>
        [Test]
        public void VireoWallRunReportsTheCrashOnItsFirstTick()
        {
            DynamicsTuning tuning = Golden.Tuning("vireo_coupe");
            var (xx, yy, zz, angle) = ChassisShape.Principal(tuning, tuning.MassKg);
            var principal = new Quat(Math.Sin(angle / 2), 0, 0, Math.Cos(angle / 2));
            var car = new CollisionEstimate.Body
            {
                InverseMass = 1 / tuning.MassKg,
                InverseInertia = Mat3.RotatedDiagonal(principal, new Vec3(1 / xx, 1 / yy, 1 / zz)),
                Centre = tuning.CenterM, Linear = new Vec3(0, 0, 13.41),
            };
            var n = new Vec3(0.3041, 0, 0.9526).Unit();
            var edge = new[] { new Vec3(0.938, 0.45, 2.3285), new Vec3(0.938, 1.17, 2.3285) };
            double closing = Vec3.Dot(car.Linear, n);
            double deltaV = CollisionEstimate.Total(car, CollisionEstimate.Body.Static, edge, n, 0.65, 0) / tuning.MassKg;
            TestContext.WriteLine($"closing {closing:F3} m/s, estimate delta-v {deltaV:F3} m/s ({deltaV / closing:P1})");
            Assert.That(deltaV, Is.GreaterThan(closing - CrashTracker.CrumpleStepDeltaV));
            Assert.That(deltaV, Is.LessThanOrEqualTo(closing * 1.0001));
        }
    }
}
