using System;
using GameSystems.Vehicles;
using NUnit.Framework;
using static GameSystems.TwoWheel.Tests.TurnTests;

namespace GameSystems.TwoWheel.Tests
{
    /// <summary>The wheels roll up and down a kerb: the tread meets it ahead of the hub and the support grows over the climb.</summary>
    public sealed class KerbTests
    {
        const double Kerb = 0.16;

        /// <summary>Flat ground, higher by <see cref="Step"/> from z = 0 on. Forces go nowhere: the tests move the bike.</summary>
        sealed class StepGround : IVehiclePhysics
        {
            public double Step = Kerb;

            public bool Raycast(Vec3 from, Vec3 to, RayFilter filter, out RayHit hit)
            {
                hit = default;
                double fraction = double.PositiveInfinity;
                Vec3 normal = Vec3.Up, d = to - from;
                // the lower ground, the raised ground and the kerb's face
                if (d.Y < 0)
                {
                    foreach (double y in new[] { 0, Step })
                    {
                        double f = (y - from.Y) / d.Y, z = from.Z + d.Z * f;
                        if (f >= 0 && f <= 1 && (y > 0) == (z >= 0) && f < fraction) { fraction = f; normal = Vec3.Up; }
                    }
                }
                if (d.Z > 0)
                {
                    double f = -from.Z / d.Z, y = from.Y + d.Y * f;
                    if (f >= 0 && f <= 1 && y >= 0 && y < Step && f < fraction) { fraction = f; normal = new Vec3(0, 0, -1); }
                }
                if (double.IsInfinity(fraction)) return false;
                hit = new RayHit { Point = from + d * fraction, Normal = normal, Fraction = fraction, DistanceM = d.Norm() * fraction };
                return true;
            }

            public Vec3 LinearVelocity(int handle) => Vec3.Zero;
            public void ApplyForce(int handle, Vec3 value) { }
            public void ApplyForce(int handle, Vec3 value, Vec3 point) { }
        }

        static TwoWheelWheel FrontAt(TwoWheelSpec spec, StepGround ground, double frontAxleZ, double bodyY = 0)
        {
            var solver = new TwoWheelSolver(spec);
            var pose = new BodyPose(new Vec3(0, bodyY, frontAxleZ - spec.FrontAxle.Z), Quat.Yaw(0));
            return solver.Tick(default, pose, default, ground, TwoWheelSolver.FixedStep).Front;
        }

        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void TheTreadMeetsTheKerbAheadOfTheHub(string id)
        {
            var spec = Spec(id);
            var ground = new StepGround();
            double radius = spec.FrontRadiusM, reach = Math.Sqrt(radius * radius - Math.Pow(radius - Kerb, 2));
            double flat = FrontAt(spec, ground, -1.5 * radius).NormalLoadN;
            Assert.That(FrontAt(spec, ground, -reach - 0.02).NormalLoadN, Is.EqualTo(flat).Within(1e-6), "touches too early");
            // up from the first touch on (to the edge search's millimetre: 3 % of the static load), no step in the support
            double last = flat, largest = 0, stiff = 0;
            for (double z = -reach - 0.02; z <= 0.02; z += 0.005)
            {
                double load = FrontAt(spec, ground, z).NormalLoadN;
                Assert.That(load, Is.GreaterThanOrEqualTo(last - 0.03 * flat), $"the support falls at {z:F3} m");
                largest = Math.Max(largest, load - last);
                stiff = Math.Max(stiff, load);
                last = load;
            }
            double half = FrontAt(spec, ground, -reach * 0.5).NormalLoadN;
            TestContext.WriteLine($"{id}: touches {reach:F3} m ahead, {flat:F0} N flat, {half:F0} N half way, {stiff:F0} N on top, largest step {largest:F0} N");
            Assert.That(largest, Is.LessThan(0.35 * flat));
            Assert.That(half, Is.GreaterThan(flat * 1.5));
            Assert.That(FrontAt(spec, ground, -reach + 0.03).NormalLoadN, Is.GreaterThan(flat), "a tread on the kerb carries nothing");
        }

        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void RollsOffTheKerbTheSameWay(string id)
        {
            // standing on the raised ground, the hub past the edge: the trailing tread still rests on it
            var spec = Spec(id);
            var ground = new StepGround();
            double on = FrontAt(spec, ground, 1, Kerb).NormalLoadN;
            var edge = FrontAt(spec, ground, -0.05, Kerb);
            Assert.That(edge.Grounded, Is.True);
            Assert.That(edge.NormalLoadN, Is.GreaterThan(on * 0.6));
            Assert.That(edge.Contact.Point.Y, Is.EqualTo(Kerb).Within(0.001));
        }

        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void AWallIsNotClimbed(string id)
        {
            var spec = Spec(id);
            var ground = new StepGround { Step = 0.75 * spec.FrontRadiusM };
            double flat = FrontAt(spec, ground, -1.5 * spec.FrontRadiusM).NormalLoadN;
            Assert.That(FrontAt(spec, ground, -0.8 * spec.FrontRadiusM).NormalLoadN, Is.EqualTo(flat).Within(1e-6));
        }
    }
}
