using System;
using GameSystems.TwoWheel;
using NUnit.Framework;

namespace GameSystems.TwoWheel.Tests
{
    /// <summary>Keys are all or nothing: with TwoWheelAids full throttle, full lean and full brakes in any order never throw the rider.</summary>
    public class AidsTests
    {
        const double Dt = 1.0 / 120;

        static void Run(TwoWheelReferencePhysics bike, TwoWheelAids aids, TwoWheelControls controls, double seconds, double surfaceGrip, string what, ref double maxLean)
        {
            for (int i = 0; i < seconds / Dt; i++)
            {
                bike.Tick(aids.Apply(controls, bike.Output, surfaceGrip), Dt, surfaceGrip);
                maxLean = Math.Max(maxLean, Math.Abs(bike.Output.LeanRad));
                Assert.That(bike.Output.CrashCause, Is.EqualTo(TwoWheelCrashCause.None),
                    $"{what}: {bike.Output.SpeedMps:F1} m/s, lean {bike.Output.LeanRad:F2}, {i * Dt:F2} s in");
            }
        }

        [Test]
        public void HeldInputsNeverThrowTheRider(
            [Values(TurnTests.Bicycle, TurnTests.Motorcycle)] string id, [Values(0, 3, 5, 8, 15, 28, 42)] double speed,
            [Values(true, false)] bool keyboard, [Values(1, 0.7)] double surfaceGrip)
        {
            if (id == TurnTests.Bicycle && speed > 12) Assert.Ignore("faster than a bicycle");
            var bike = new TwoWheelReferencePhysics(TurnTests.Spec(id));
            var aids = new TwoWheelAids(bike.Solver);
            bike.Reset(speed);
            double maxLean = 0;
            for (int turn = 0; turn < 6; turn++)
            {
                double side = turn % 2 == 0 ? 1 : -1;
                Run(bike, aids, new TwoWheelControls { Keyboard = keyboard, Throttle = 1, Steer = side }, 2.5, surfaceGrip, $"turn {turn}", ref maxLean);
                if (turn > 2) Run(bike, aids, new TwoWheelControls { Keyboard = keyboard, FrontBrake = 1, RearBrake = 1, Steer = side }, 1, surfaceGrip, $"turn {turn} braking", ref maxLean);
            }
            Run(bike, aids, new TwoWheelControls { Keyboard = keyboard, FrontBrake = 1, RearBrake = 1 }, 12, surfaceGrip, "stop", ref maxLean);
            Assert.That(bike.Output.SpeedMps, Is.LessThan(0.2));
            TestContext.WriteLine($"max lean {maxLean:F2}");
            Assert.That(maxLean, Is.GreaterThan(0.2));
        }
    }
}
