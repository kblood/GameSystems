using System;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>The drawn side of the bodies: <see cref="DrawnSpacing"/> and the near walker's <see cref="GaitFollower"/>.</summary>
    public class DrawnBodyTests
    {
        [Test]
        public void SpacingPartsOverlappingBodiesAndThePlayerSlidesRoundThem()
        {
            // Two walkers shoulder to shoulder, one of them brushing a figure, the other into the player's capsule.
            var s = new DrawnSpacing();
            s.Add(0, 0, false);
            s.Add(0.4, 0, false);
            s.Add(-0.45, 0.1, true);
            s.Add(0.4, 0, false); // on top of the second
            s.Separate(true, 0.9, -0.2);
            int o = 0, b = 0, po = 0;
            double gap = double.PositiveInfinity, pg = double.PositiveInfinity;
            s.Audit(0.25, 0.6, true, 0.9, -0.2, false, ref o, ref b, ref po, ref gap, ref pg);
            Assert.That(o, Is.Zero, $"apart (closest {gap:F3} m)");
            Assert.That(po, Is.Zero, $"off the player (closest {pg:F3} m)");
            Assert.That(s.DX[2] == 0 && s.DZ[2] == 0, "a figure is never pushed");
            // The player walks at a walker 0.3 m off its line: it slides past, never into the capsule.
            var w = new DrawnSpacing();
            w.Add(0, 1, false);
            double x = 0.3, z = 0;
            for (int i = 0; i < 150; i++)
            {
                double dx = 0, dz = 0.02;
                w.ClipPlayer(x, z, ref dx, ref dz);
                x += dx;
                z += dz;
                Assert.That(Math.Sqrt(x * x + (z - 1) * (z - 1)), Is.GreaterThanOrEqualTo(w.PlayerRadius + w.Radius - 1e-9));
            }
            Assert.That(z, Is.GreaterThan(1), "slid round it");
        }

        [Test]
        public void SpacingKeepsAWalkerOutOfASolid()
        {
            var field = new ObstacleField();
            field.AddCircle(0, 0, 0.12, 0, 4); // a lamp pole
            var s = new DrawnSpacing { Solids = field };
            s.Add(0.2, 0, false, 0);
            s.Separate(false, 0, 0);
            double c = field.Clearance(s.X[0], s.Z[0], 0.1, 1.75, 1, out _, out _);
            Assert.That(c, Is.GreaterThanOrEqualTo(s.Radius - 1e-6), $"clear of the pole ({c:F3} m)");
        }

        [Test]
        public void SpacingKeepsAWalkerOffTheCarriagewayUnlessItsSimulationIsThere()
        {
            // The kerb at x = 1: the carriageway beyond it.
            static bool Road(double x, double z) => x > 1.0;
            var s = new DrawnSpacing { Off = Road };
            int led = s.Add(1.2, 3, false, 0, 0.8, 3.1);     // drawn 40 cm off its place, over the kerb
            int shoved = s.Add(0.9, 5, false, 0, 0.9, 5);    // a walker pushed by another toward the kerb
            int other = s.Add(0.5, 5, false, 0, 0.5, 5);
            int crossing = s.Add(2.5, 8, false, 0, 2.4, 8);  // on a crossing: the simulation has it on the road
            s.Separate(false, 0, 0);
            Assert.That(Road(s.X[led], s.Z[led]), Is.False, $"led walker back on the pavement (x {s.X[led]:F3})");
            Assert.That(s.X[led], Is.GreaterThan(0.95), "moved only as far as the kerb, not all the way home");
            Assert.That(Road(s.X[shoved], s.Z[shoved]), Is.False, $"shoved walker on the pavement (x {s.X[shoved]:F3})");
            Assert.That(Math.Abs(s.X[shoved] - s.X[other]), Is.GreaterThanOrEqualTo(2 * s.Radius), "and the pair still apart");
            Assert.That(s.DX[crossing] == 0 && s.DZ[crossing] == 0, "a walker on a crossing is left where it is");
            Assert.That(s.FrameKeptOff, Is.GreaterThanOrEqualTo(1));
            // Pressed between the player and the kerb, the player wins: never inside the player's capsule.
            var p = new DrawnSpacing { Off = Road };
            int pressed = p.Add(0.8, 0, false, 0, 0.8, 0);
            p.Separate(true, 0.5, 0);
            double gap = Math.Sqrt((p.X[pressed] - 0.5) * (p.X[pressed] - 0.5) + p.Z[pressed] * p.Z[pressed]);
            Assert.That(gap, Is.GreaterThanOrEqualTo(p.Radius + p.PlayerRadius - 1e-9), $"out of the player ({gap:F3} m)");
        }

        [Test]
        public void FollowerWalksAGlideByItsFeetAndStopsFeetTogether()
        {
            var g = GaitCurve.Player();
            var f = new GaitFollower(g);
            double dt = 1.0 / 60, phase = 0, speed = 1.35, maxError = 0, minParam = double.PositiveInfinity;
            double tx = 0, tz = 0;
            f.Reset(0, 0, 0);
            for (int i = 0; i < 60 * 12; i++)
            {
                double t = i * dt;
                double v = t < 8 ? speed : 0;
                tz += v * dt;
                f.Step(tx, tz, 0, v, 0, dt, phase);
                phase += f.Rate * dt / g.CycleDuration(Math.Max(f.Param, 0.02));
                phase -= Math.Floor(phase);
                if (t > 1 && t < 8)
                {
                    maxError = Math.Max(maxError, f.Error);
                    minParam = Math.Min(minParam, f.Param);
                    Assert.That(f.Walking, Is.True, $"walking at {t:F2} s");
                }
            }
            Assert.That(maxError, Is.LessThan(f.MaxError), "follows the glide");
            Assert.That(minParam, Is.GreaterThanOrEqualTo(g.SlowestWalk * 0.99), "never blends toward standing while walking");
            Assert.That(f.Walking, Is.False, "stopped");
            Assert.That(Math.Abs(f.Z - tz), Is.LessThan(f.StartBeyond + 0.05), $"stopped by the simulation ({f.Z:F2} against {tz:F2})");
        }

        [Test]
        public void AWalkThatStopsBesideAStillPositionStaysStopped()
        {
            // The simulation's walker stands still 0.5 m beside the standing root (a queue at a crossing): the walk that starts
            // stops at once (the position is not ahead), feet together, and must not start again (StartBeyond is 0.3) and stop
            // again, over and over.
            var g = GaitCurve.Player();
            var f = new GaitFollower(g);
            double dt = 1.0 / 120, phase = double.NaN;
            f.Reset(0, 0, 0);
            int starts = 0, stops = 0;
            bool walked = f.Walking;
            for (int i = 0; i < 120 * 4; i++)
            {
                f.Step(0.5, 0, 0, 0, 0, dt, phase);
                if (f.Started) { starts++; phase = GaitFollower.MidStance[0]; }
                if (walked && !f.Walking) stops++;
                walked = f.Walking;
                if (f.Walking) { phase += f.Rate * dt / g.CycleDuration(Math.Max(f.Param, 0.02)); phase -= Math.Floor(phase); }
                else phase = double.NaN;
            }
            Assert.That(stops, Is.GreaterThanOrEqualTo(1), "stopped");
            Assert.That(f.Walking, Is.False, "stands at the end");
            Assert.That(starts, Is.LessThanOrEqualTo(1), $"{starts} starts and {stops} stops by a still position");
            // A position that then moves on (0.5 m farther) starts the walk again.
            f.Step(0.5, -0.8, 0, 0, 0, dt, phase);
            Assert.That(f.Started, Is.True, "starts once the position is well away");
        }

        [Test]
        public void ASlowWalkerTakesShorterStridesAndItsRootKeepsTheirPace()
        {
            var g = GaitCurve.Player();
            double v0 = g.AnimatedSpeed(g.SlowestWalk);
            foreach (double speed in new[] { 0.45, 0.7, 1.35 })
            {
                var f = new GaitFollower(g) { MinStrideWarp = 0.6 };
                double dt = 1.0 / 60, phase = 0, tz = 0;
                f.Reset(0, 0, 0, speed);
                double warp = 0, rate = 0, root = 0;
                int n = 0;
                for (int i = 0; i < 60 * 10; i++)
                {
                    tz += speed * dt;
                    double z0 = f.Z;
                    f.Step(0, tz, 0, speed, 0, dt, phase);
                    phase += f.Rate * dt / g.CycleDuration(Math.Max(f.Param, 0.02));
                    phase -= Math.Floor(phase);
                    if (i < 60 * 4) continue;
                    warp += f.StrideWarp; rate += f.Rate; root += (f.Z - z0) / dt; n++;
                    // Root-motion consistent: the root moves as the warped stride's feet do.
                    Assert.That(f.Speed, Is.EqualTo(g.AnimatedSpeed(f.Param) * f.StrideWarp * f.Rate).Within(1e-9));
                }
                warp /= n; rate /= n; root /= n;
                double want = speed >= v0 ? 1 : Math.Max(0.6, Math.Sqrt(speed / v0));
                Assert.That(warp, Is.EqualTo(want).Within(0.02), $"{speed} m/s: stride share");
                Assert.That(root, Is.EqualTo(speed).Within(0.03), $"{speed} m/s: the root keeps the walker's pace");
                if (speed < v0) Assert.That(rate, Is.GreaterThan(speed / v0 + 0.05), $"{speed} m/s: the cadence slows less than the speed");
                var off = new GaitFollower(g);
                off.Reset(0, 0, 0, speed);
                Assert.That(off.StrideWarp, Is.EqualTo(1), "unwarped by default");
            }
        }
    }
}
