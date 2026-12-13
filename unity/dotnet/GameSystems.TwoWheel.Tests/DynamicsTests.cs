using System;
using System.Diagnostics;
using GameSystems.Vehicles;
using NUnit.Framework;
using static GameSystems.TwoWheel.Tests.TurnTests;

namespace GameSystems.TwoWheel.Tests
{
    public sealed class DynamicsTests
    {
        const double Dt = TwoWheelSolver.FixedStep;
        const double Degree = Math.PI / 180;

        [TestCase(Bicycle, false)]
        [TestCase(Motorcycle, false)]
        [TestCase(Bicycle, true)]
        [TestCase(Motorcycle, true)]
        public void RightLeanStartsWithLeftSteer(string id, bool keyboard)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            bike.Reset(8);
            double command = keyboard ? 1 : 0.32;
            var controls = new TwoWheelControls { Steer = -command, Keyboard = keyboard };
            double first = bike.Tick(controls).SteerRad;
            Assert.That(first, Is.GreaterThan(0));
            double reachedAt = double.PositiveInfinity;
            for (int tick = 2; tick <= 180; tick++)
            {
                Tow(bike, 8);
                TwoWheelOutput next = bike.Tick(controls);
                if (next.LeanRad <= -command * 0.9 * bike.Solver.Spec.MaxLeanRad)
                {
                    reachedAt = tick * Dt;
                    break;
                }
            }
            TestContext.WriteLine($"{id}, keyboard={keyboard}: first steer {first:F5} rad, 90% at {reachedAt:F3} s");
            NoCrash(bike);
            Assert.That(reachedAt, Is.LessThan(1.5));
        }

        [TestCase(Bicycle, 3)]
        [TestCase(Bicycle, 6)]
        [TestCase(Bicycle, 8)]
        [TestCase(Motorcycle, 5)]
        [TestCase(Motorcycle, 18)]
        [TestCase(Motorcycle, 40)]
        public void ZeroInputBalancesForSixtySeconds(string id, double speed)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            bike.Reset(speed, 0.2 * Degree);
            double leanPeak = 0;
            for (int tick = 0; tick < 60 * 120; tick++)
            {
                Tow(bike, speed);
                leanPeak = Math.Max(leanPeak, Math.Abs(bike.Tick(default).LeanRad));
            }
            NoCrash(bike);
            Assert.That(bike.Velocity.Norm(), Is.EqualTo(speed).Within(0.5));
            Assert.That(leanPeak, Is.LessThan(Degree));
        }

        [TestCase(Bicycle, false)]
        [TestCase(Motorcycle, false)]
        [TestCase(Bicycle, true)]
        [TestCase(Motorcycle, true)]
        public void ReleasedFromThirtyDegreesReturnsUpright(string id, bool keyboard)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            bike.Reset(8);
            // Settle at 30 degrees before switching to the requested release mode.
            var controls = new TwoWheelControls { Steer = 30 * Degree / bike.Solver.Spec.MaxLeanRad };
            for (int tick = 0; tick < 12 * 120; tick++)
            {
                Tow(bike, 8);
                bike.Tick(controls);
            }
            Assert.That(bike.Output.LeanRad / Degree, Is.EqualTo(30).Within(0.5));
            controls = new TwoWheelControls { Keyboard = keyboard };
            int lastOutside = 0;
            for (int tick = 1; tick <= 240; tick++)
            {
                Tow(bike, 8);
                if (Math.Abs(bike.Tick(controls).LeanRad) >= Degree) lastOutside = tick;
            }
            TestContext.WriteLine($"{id}, keyboard={keyboard}: upright after {(lastOutside + 1) * Dt:F3} s");
            NoCrash(bike);
            Assert.That((lastOutside + 1) * Dt, Is.LessThanOrEqualTo(1.5));
        }

        [Test]
        public void FirstGearLaunchLiftsFrontAndLimitsPitch()
        {
            var bike = new TwoWheelReferencePhysics(Spec(Motorcycle));
            var controls = new TwoWheelControls { Throttle = 1, ManualGears = true };
            double peak = 0;
            bool lifted = false;
            for (int tick = 0; tick < 3 * 120; tick++)
            {
                TwoWheelOutput next = bike.Tick(controls);
                peak = Math.Max(peak, next.PitchRad);
                lifted |= next.State == RiderState.Wheelie && !next.Front.Grounded && next.Front.NormalLoadN == 0;
            }
            TestContext.WriteLine($"Basalt first-gear launch peak: {peak:F5} rad");
            NoCrash(bike);
            Assert.That(lifted, Is.True);
            Assert.That(peak, Is.LessThanOrEqualTo(bike.Solver.Spec.WheelieLimitRad));
        }

        [TestCase(Motorcycle, 20, true)]
        [TestCase(Bicycle, 7, false)]
        public void FullFrontBrakeKeepsPitchInRange(string id, double speed, bool expectLift)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            bike.Reset(speed);
            double peak = 0;
            bool lifted = false;
            for (int tick = 0; tick < 4 * 120; tick++)
            {
                TwoWheelOutput next = bike.Tick(new TwoWheelControls { FrontBrake = 1 });
                peak = Math.Max(peak, -next.PitchRad);
                lifted |= next.State == RiderState.Stoppie && !next.Rear.Grounded && next.Rear.NormalLoadN == 0;
            }
            TestContext.WriteLine($"{id} full front brake peak: {peak:F5} rad");
            NoCrash(bike);
            Assert.That(lifted, Is.EqualTo(expectLift));
            Assert.That(peak, Is.LessThanOrEqualTo(bike.Solver.Spec.StoppieLimitRad));
            Assert.That(bike.Velocity.Norm(), Is.LessThan(0.13));
        }

        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void HardTurnRunsOutOfGrip(string id)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            bike.Reset(12);
            int i;
            // Deliberately command more lean than the grip of a wet surface can sustain.
            for (i = 0; i < 180 && bike.Output.State != RiderState.Crashed; i++)
            {
                Tow(bike, 12);
                bike.Tick(new TwoWheelControls { Steer = 1 }, surfaceGrip: 0.49);
            }
            TestContext.WriteLine($"{id} lowside after {i * Dt:F3} s");
            Assert.That(bike.Output.State, Is.EqualTo(RiderState.Crashed));
            Assert.That(bike.Output.CrashCause, Is.EqualTo(TwoWheelCrashCause.Lowside));
            Assert.That(i * Dt, Is.GreaterThan(0.21));
        }

        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void ImpactHasAClassSpecificThreshold(string id)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            var spec = bike.Solver.Spec;
            bike.Reset(12);
            bike.Solver.ReportImpact(spec.MassKg * (spec.ImpactDeltaVMps - 0.05));
            bike.Tick(default);
            NoCrash(bike);
            bike.Solver.ReportImpact(spec.MassKg * (spec.ImpactDeltaVMps + 0.05));
            Assert.That(bike.Tick(default).CrashCause, Is.EqualTo(TwoWheelCrashCause.Impact));
        }

        // A wall stops a pitching bike over several physics steps; pushing against it at walking pace never adds up to a crash.
        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void ImpactAddsUpOverConsecutiveTicks(string id)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            var spec = bike.Solver.Spec;
            bike.Reset(12);
            for (int i = 0; i < 240; i++)
            {
                bike.Solver.ReportImpact(spec.MassKg * 6 * Dt); // 6 m/s2 of steady push
                bike.Tick(default);
                NoCrash(bike);
            }
            bike.Reset(12);
            int ticks = 0;
            while (bike.Output.State != RiderState.Crashed && ticks < 6)
            {
                bike.Solver.ReportImpact(spec.MassKg * spec.ImpactDeltaVMps * 0.3);
                bike.Tick(default);
                ticks++;
            }
            Assert.That(bike.Output.CrashCause, Is.EqualTo(TwoWheelCrashCause.Impact));
            Assert.That(ticks, Is.GreaterThan(3));
        }

        // A locked wheel must not be spun backwards by its brake: the bike stops and stays stopped.
        [Test]
        public void FullBrakesStopAndStayStopped([Values(Bicycle, Motorcycle)] string id, [Values(2, 7, 20, 40)] double speed, [Values(1, 0.5)] double grip)
        {
            if (id == Bicycle && speed > 12) Assert.Ignore("faster than a bicycle");
            var bike = new TwoWheelReferencePhysics(Spec(id));
            bike.Reset(speed);
            double least = speed;
            int i = 0;
            for (; i < 1800 && bike.Output.CrashCause == TwoWheelCrashCause.None; i++)
            {
                // full brakes until the bike stands, then nothing
                bike.Tick(least > 0.15 ? new TwoWheelControls { FrontBrake = 1, RearBrake = 1 } : default, surfaceGrip: grip);
                least = Math.Min(least, bike.Output.SignedSpeedMps);
                Assert.That(bike.Output.Rear.SpinRateRadS, Is.GreaterThan(-1));
                Assert.That(bike.Output.Front.SpinRateRadS, Is.GreaterThan(-1));
            }
            Assert.That(least, Is.GreaterThan(-0.3));
            Assert.That(bike.Output.SpeedMps, Is.LessThan(0.15));
        }

        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void FootDownAndWalkBack(string id)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            var spec = bike.Solver.Spec;
            bike.Reset();
            var output = bike.Tick(default);
            Assert.That(output.State, Is.EqualTo(RiderState.FootDown));
            Assert.That(output.LeanRad, Is.EqualTo(spec.FootDownLeft ? spec.FootDownLeanRad : -spec.FootDownLeanRad));
            double maximum = 0;
            for (int i = 0; i < 6 * 120; i++)
                maximum = Math.Max(maximum, -bike.Tick(new TwoWheelControls { WalkBack = true }).SignedSpeedMps);
            Assert.That(maximum, Is.InRange(1.0, 1.2));
            NoCrash(bike);
        }

        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void StopSettlesOntoTheFoot(string id)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            var spec = bike.Solver.Spec;
            bike.Reset(4);
            double previous = bike.Solver.Output.LeanRad, largest = 0;
            for (int i = 0; i < 5 * 120; i++)
            {
                double lean = bike.Tick(new TwoWheelControls { FrontBrake = 0.6, RearBrake = 0.6 }).LeanRad;
                largest = Math.Max(largest, Math.Abs(lean - previous));
                previous = lean;
            }
            NoCrash(bike);
            Assert.That(bike.Solver.Output.State, Is.EqualTo(RiderState.FootDown));
            Assert.That(previous, Is.EqualTo(spec.FootDownLeft ? spec.FootDownLeanRad : -spec.FootDownLeanRad).Within(1e-4));
            Assert.That(largest, Is.LessThan(0.005), "the lean snapped at the stop");
        }

        [TestCase(Bicycle)]
        [TestCase(Motorcycle)]
        public void WalkingSpeedSteersDirectly(string id)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            bike.Reset(1.45);
            var input = new TwoWheelControls { Steer = -0.8 };
            for (int i = 0; i < 120; i++)
            {
                Tow(bike, 1.45);
                double steer = bike.Tick(input).SteerRad;
                if (i == 30) Assert.That(steer, Is.LessThan(-0.4), "the bars are not round after a quarter of a second");
            }
            Assert.That(bike.YawRad, Is.LessThan(-0.15));
            NoCrash(bike);
        }

        /// <summary>The bars turn at an arm's speed, never from one tick to the next: pulling away with the steering held, stopping
        /// with it held, from reverse to forward, and the other way over at walking pace and while riding.</summary>
        [TestCase(Bicycle, false)]
        [TestCase(Bicycle, true)]
        [TestCase(Motorcycle, false)]
        [TestCase(Motorcycle, true)]
        public void TheBarsTurnAndNeverJump(string id, bool keyboard)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            var aids = new TwoWheelAids(bike.Solver);
            double previous = 0, slow = 0, riding = 0, widest = 0;
            int stops = 0, reversed = 0;
            for (int round = 0; round < 4; round++)
            {
                double side = round % 2 == 0 ? 1 : -1;
                Ride(0.4, new TwoWheelControls { Steer = side });
                Ride(1.5, new TwoWheelControls { Steer = side, Throttle = 0.4 });
                Ride(0.5, new TwoWheelControls { Steer = -side, Throttle = 0.4 });
                Ride(2.5, new TwoWheelControls { Steer = -side, FrontBrake = 0.5, RearBrake = 0.5 });
                if (bike.Solver.Output.State == RiderState.FootDown) stops++;
                Ride(1.5, new TwoWheelControls { Steer = side, WalkBack = true });
                if (bike.ForwardSpeedMps < -0.3) reversed++;
                Ride(1.5, new TwoWheelControls { Steer = side, Throttle = 1 });
                Ride(3, new TwoWheelControls { Steer = side, FrontBrake = 0.5, RearBrake = 0.5 });
            }
            NoCrash(bike);
            Assert.That(stops, Is.EqualTo(4));
            Assert.That(reversed, Is.EqualTo(4));
            Assert.That(widest, Is.GreaterThan(0.5), "the bars never went over");
            // the bar angle is the road steer over the rake's cosine: at most 1.1 times as fast
            Assert.That(slow, Is.LessThanOrEqualTo(TwoWheelSolver.SlowBarRateRadS * 1.12));
            Assert.That(riding, Is.LessThanOrEqualTo(TwoWheelSolver.BalancingBarRateRadS * 1.12));

            void Ride(double seconds, TwoWheelControls controls)
            {
                controls.Keyboard = keyboard;
                for (int i = 0; i < seconds * 120; i++)
                {
                    var output = bike.Tick(aids.Apply(controls, bike.Solver.Output));
                    double rate = Math.Abs(output.SteerRad - previous) * 120;
                    previous = output.SteerRad;
                    widest = Math.Max(widest, Math.Abs(previous));
                    if (bike.ForwardSpeedMps < 1.55) slow = Math.Max(slow, rate); else riding = Math.Max(riding, rate);
                }
            }
        }

        /// <summary>Throttle and full steering held from a standstill or from a walk back, then the brakes with it still held: the
        /// steering held at walking pace must not wind up a lean the bike cannot catch when it starts to balance.</summary>
        [Test]
        public void PullsAwayWithTheSteeringHeld([Values(Bicycle, Motorcycle)] string id, [Values(true, false)] bool keyboard,
            [Values(0.15, 0.3, 0.6, 1)] double throttle, [Values(0, 1.5)] double walkBack, [Values(0.8, 1.2, 1.6, 2.5, 6)] double pull)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            var aids = new TwoWheelAids(bike.Solver);
            Ride(walkBack, new TwoWheelControls { Steer = 1, WalkBack = true });
            Ride(pull, new TwoWheelControls { Steer = 1, Throttle = throttle });
            Ride(4, new TwoWheelControls { Steer = 1, FrontBrake = 0.5, RearBrake = 0.5 });

            void Ride(double seconds, TwoWheelControls controls)
            {
                controls.Keyboard = keyboard;
                for (int i = 0; i < seconds * 120; i++)
                {
                    var o = bike.Tick(aids.Apply(controls, bike.Solver.Output));
                    if (o.State == RiderState.Crashed)
                        Assert.Fail($"{o.CrashCause} {i / 120.0:F2} s into throttle {controls.Throttle} at {o.SpeedMps:F2} m/s, lean {o.LeanRad:F2}, steer {o.SteerRad:F2}");
                }
            }
        }

        [Test]
        public void TopSpeedsAndMotorcycleSprint()
        {
            var bicycle = new TwoWheelReferencePhysics(Spec(Bicycle));
            var motorcycle = new TwoWheelReferencePhysics(Spec(Motorcycle));
            var controls = new TwoWheelControls { Throttle = 1 };
            double sprint = double.PositiveInfinity;
            for (int tick = 1; tick <= 120 * 120; tick++)
            {
                bicycle.Tick(controls);
                motorcycle.Tick(controls);
                if (double.IsInfinity(sprint) && motorcycle.Velocity.Norm() * 3.6 >= 100) sprint = tick * Dt;
            }
            double bicycleTop = bicycle.Velocity.Norm() * 3.6, motorcycleTop = motorcycle.Velocity.Norm() * 3.6;
            TestContext.WriteLine($"Top speeds: Tallow {bicycleTop:F3} km/h; Basalt {motorcycleTop:F3} km/h; 0–100 in {sprint:F3} s");
            NoCrash(bicycle);
            NoCrash(motorcycle);
            Assert.That(bicycleTop, Is.InRange(26.0, 28.0));
            Assert.That(motorcycleTop, Is.InRange(170.0, 200.0));
            Assert.That(sprint, Is.InRange(3.5, 5.5));
        }

        [Test]
        public void BicycleCadenceAndFreewheel()
        {
            var bike = new TwoWheelReferencePhysics(Spec(Bicycle));
            double min = double.PositiveInfinity, max = 0;
            for (int i = 30; i <= 80; i++)
            {
                bike.Reset(i / 10.0);
                TwoWheelOutput pedalling = bike.Tick(new TwoWheelControls { Throttle = 0.5 });
                min = Math.Min(min, pedalling.CadenceRpm);
                max = Math.Max(max, pedalling.CadenceRpm);
                TwoWheelOutput coasting = bike.Tick(default);
                Assert.That(coasting.CadenceRpm, Is.Zero);
                Assert.That(coasting.CrankRad, Is.EqualTo(pedalling.CrankRad));
                Assert.That(coasting.FreewheelRateHz, Is.Positive);
            }
            TestContext.WriteLine($"Auto cadence 3–8 m/s: {min:F2}–{max:F2} rpm");
            Assert.That(min, Is.GreaterThanOrEqualTo(60));
            Assert.That(max, Is.LessThanOrEqualTo(100));
        }

        [Test]
        public void ManualGearRequestsAreEdgeTriggered()
        {
            var bike = new TwoWheelReferencePhysics(Spec(Motorcycle));
            bike.Reset(10);
            var input = new TwoWheelControls { ManualGears = true, Shift = 1, Throttle = 0.8 };
            Assert.That(bike.Tick(input).Gear, Is.EqualTo(2));
            Assert.That(bike.Tick(input).Gear, Is.EqualTo(2));
            input.Shift = 0;
            Assert.That(bike.Tick(input).Gear, Is.EqualTo(2));
            input.Shift = 1;
            Assert.That(bike.Tick(input).Gear, Is.EqualTo(3));
            input.Shift = -1;
            Assert.That(bike.Tick(input).Gear, Is.EqualTo(2));
        }

        [Test]
        public void IdenticalRunsAreExact()
        {
            var a = new TwoWheelReferencePhysics(Spec(Motorcycle));
            var b = new TwoWheelReferencePhysics(Spec(Motorcycle));
            a.Reset(8);
            b.Reset(8);
            for (int i = 0; i < 5000; i++)
            {
                var input = new TwoWheelControls { Throttle = 0.36, Steer = 0.3 * Math.Sin(i * Dt), RearBrake = (i % 920 < 55) ? 0.6 : 0 };
                Assert.That(a.Tick(input), Is.EqualTo(b.Tick(input)));
                Assert.That(a.CenterPosition, Is.EqualTo(b.CenterPosition));
                Assert.That(a.YawRad, Is.EqualTo(b.YawRad));
            }
            NoCrash(a);
        }

        [Test]
        public void TickCostAndAllocations()
        {
            var bike = new TwoWheelReferencePhysics(Spec(Motorcycle));
            bike.Reset(14);
            var input = new TwoWheelControls { Throttle = 0.28, Steer = 0.17 };
            for (int i = 0; i < 32000; i++) bike.Tick(input);
            const int count = 60000;
            var timer = Stopwatch.StartNew();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; i++) bike.Tick(input);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            double ms = timer.Elapsed.TotalMilliseconds / count;
            TestContext.WriteLine($"Mean tick including planar integration and two rays: {ms:F6} ms");
            NoCrash(bike);
            Assert.That(ms, Is.LessThan(0.05));
            Assert.That(allocated, Is.Zero);
        }

        static void NoCrash(TwoWheelReferencePhysics bike) => Assert.That(bike.Output.CrashCause, Is.EqualTo(TwoWheelCrashCause.None));

        // Use an external longitudinal tow through the CoM to hold the test speed with no rider throttle/brake input.
        static void Tow(TwoWheelReferencePhysics bike, double speed)
        {
            Vec3 heading = Vec3.Horizontal(bike.YawRad);
            double force = Math.Clamp((speed - bike.Velocity.Norm()) * 20, -8, 8) * bike.Solver.Spec.MassKg;
            bike.ApplyForce(1, heading * force);
        }
    }
}
