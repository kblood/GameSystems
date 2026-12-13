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

        /// <summary>The key sequence of a first ride: W, W and D, S until it stands, then nothing. No wheel ever turns backwards.</summary>
        [Test]
        public void StopsOutOfATurnAndStaysStopped(
            [Values(TurnTests.Bicycle, TurnTests.Motorcycle)] string id, [Values(1, 2.5, 4, 8)] double run, [Values(0.4, 1.2, 2)] double turn,
            [Values(1, 0.7)] double surfaceGrip)
        {
            var bike = new TwoWheelReferencePhysics(TurnTests.Spec(id));
            var aids = new TwoWheelAids(bike.Solver);
            double maxLean = 0, least = 1;
            Run(bike, aids, new TwoWheelControls { Keyboard = true, Throttle = 1 }, run, surfaceGrip, "run", ref maxLean);
            Run(bike, aids, new TwoWheelControls { Keyboard = true, Throttle = 1, Steer = -1 }, turn, surfaceGrip, "turn", ref maxLean);
            for (int i = 0; i < 12 / Dt; i++)
            {
                bool stopped = least < 0.15;
                bike.Tick(aids.Apply(stopped ? new TwoWheelControls { Keyboard = true } : new TwoWheelControls { Keyboard = true, FrontBrake = 1, RearBrake = 1 },
                    bike.Output, surfaceGrip), Dt, surfaceGrip);
                least = Math.Min(least, bike.Output.SignedSpeedMps);
                Assert.That(bike.Output.Rear.SpinRateRadS, Is.GreaterThan(-1), $"rear wheel {i * Dt:F2} s into the stop at {bike.Output.SignedSpeedMps:F2} m/s");
                Assert.That(bike.Output.Front.SpinRateRadS, Is.GreaterThan(-1), $"front wheel {i * Dt:F2} s into the stop");
            }
            Assert.That(least, Is.GreaterThan(-0.3));
            Assert.That(bike.Output.SpeedMps, Is.LessThan(0.15));
        }

        [TestCase(TurnTests.Bicycle, 7, 3.5)]
        [TestCase(TurnTests.Motorcycle, 13.9, 5.5)]
        [TestCase(TurnTests.Motorcycle, 27.8, 5.5)]
        public void AidsStillStopHard(string id, double speed, double leastDecel)
        {
            var bike = new TwoWheelReferencePhysics(TurnTests.Spec(id));
            var aids = new TwoWheelAids(bike.Solver);
            bike.Reset(speed);
            double metres = 0;
            while (bike.Output.SignedSpeedMps > 0.3 && metres < 200)
            {
                bike.Tick(aids.Apply(new TwoWheelControls { FrontBrake = 1, RearBrake = 1 }, bike.Output), Dt);
                metres += bike.Output.SpeedMps * Dt;
            }
            double decel = speed * speed / (2 * metres);
            TestContext.WriteLine($"stop {id} {speed} m/s: {metres:F1} m, mean {decel:F2} m/s2");
            Assert.That(bike.Output.CrashCause, Is.EqualTo(TwoWheelCrashCause.None));
            Assert.That(decel, Is.GreaterThan(leastDecel));
        }

        [Test]
        public void AMotorcycleThrownSidewaysGoesDown()
        {
            // no aids: the rear brake alone, held with full lean, locks the wheel and the back comes round
            var bike = new TwoWheelReferencePhysics(TurnTests.Spec(TurnTests.Motorcycle));
            bike.Reset(25);
            for (int i = 0; i < 5 / Dt && bike.Output.CrashCause == TwoWheelCrashCause.None; i++)
            {
                bike.Tick(new TwoWheelControls { FrontBrake = 0.6, RearBrake = 1, Steer = 0.5 }, Dt);
                Assert.That(bike.Output.SignedSpeedMps, Is.GreaterThan(-0.3));
            }
            Assert.That(bike.Output.CrashCause, Is.Not.EqualTo(TwoWheelCrashCause.None));
        }
    }
}
