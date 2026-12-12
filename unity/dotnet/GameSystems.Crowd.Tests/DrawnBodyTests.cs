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
        public void SteeredWalkersWalkRoundEachOtherInsteadOfBeingPushed()
        {
            // Two walkers whose simulated places pass 30 cm apart (closer than two bodies), head on, at walking speed: the hard
            // spacing alone parts the drawn roots by pushes; with the steer their feet walk round each other.
            (double pushes, double minGap, double maxOffset) Run(double reach)
            {
                var g = GaitCurve.Player();
                var s = new DrawnSpacing { SteerReach = reach };
                var a = new GaitFollower(g); var b = new GaitFollower(g);
                double dt = 1.0 / 60, v = 1.35, pa = 0, pb = 0.5, oax = 0, oaz = 0, obx = 0, obz = 0, pushes = 0, minGap = 9, maxOffset = 0;
                a.Reset(0, -6, 0, v); b.Reset(0.3, 6, 180, v);
                for (int i = 0; i < 60 * 9; i++)
                {
                    double t = i * dt, az = -6 + v * t, bz = 6 - v * t;
                    a.Step(0 + oax, az + oaz, 0, v, 0, dt, pa);
                    b.Step(0.3 + obx, bz + obz, 0, -v, 180, dt, pb);
                    pa = (pa + a.Rate * dt / g.CycleDuration(Math.Max(a.Param, 0.02))) % 1;
                    pb = (pb + b.Rate * dt / g.CycleDuration(Math.Max(b.Param, 0.02))) % 1;
                    s.Clear();
                    s.Add(a.X, a.Z, false, 0, 0, az);
                    s.Add(b.X, b.Z, false, 0, 0.3, bz);
                    s.Steer(dt, false, 0, 0);
                    s.Separate(false, 0, 0);
                    s.Carry(0, ref oax, ref oaz, dt);
                    s.Carry(1, ref obx, ref obz, dt);
                    a.Shift(s.DX[0], s.DZ[0]); b.Shift(s.DX[1], s.DZ[1]);
                    pushes += Math.Sqrt(s.DX[0] * s.DX[0] + s.DZ[0] * s.DZ[0]) + Math.Sqrt(s.DX[1] * s.DX[1] + s.DZ[1] * s.DZ[1]);
                    minGap = Math.Min(minGap, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z)));
                    maxOffset = Math.Max(maxOffset, Math.Sqrt(oax * oax + oaz * oaz));
                }
                Assert.That(Math.Sqrt(oax * oax + oaz * oaz), Is.LessThan(0.01), "the offset fades once they have passed");
                return (pushes, minGap, maxOffset);
            }
            var hard = Run(0);
            var soft = Run(0.4);
            TestContext.Progress.WriteLine($"pushed {hard.pushes:F3} m without the steer, {soft.pushes:F3} m with it; closest {hard.minGap:F3} / {soft.minGap:F3} m; offset up to {soft.maxOffset:F3} m");
            Assert.That(hard.pushes, Is.GreaterThan(0.1), "head on, the hard spacing pushes");
            Assert.That(soft.pushes, Is.LessThan(hard.pushes * 0.25), "the steer leaves little to push");
            Assert.That(soft.minGap, Is.GreaterThanOrEqualTo(2 * 0.25 - 1e-6), "and the two never overlap");
            Assert.That(soft.maxOffset, Is.LessThanOrEqualTo(0.4 + 1e-9), "within SteerMax");
            // A walker its simulation has standing takes no steer and keeps its offset (it stands where it stopped); one walking
            // past it takes the pair's whole steer. Two standing walkers close together are left alone.
            var w = new DrawnSpacing { SteerReach = 0.4 };
            int still = w.Add(0, 0, false, 0, 0, 0, true), passer = w.Add(0.6, 0, false, 0, 0.6, 0);
            w.Steer(0.1, false, 0, 0);
            Assert.That(w.SX[still] == 0 && w.SZ[still] == 0, "a standing walker takes no steer");
            Assert.That(w.SX[passer], Is.EqualTo(16 * 0.1 * (0.91 - 0.6)).Within(1e-9), "the passer takes all of it");
            double sx = 0.2, sz = 0.1;
            w.Carry(still, ref sx, ref sz, 0.5);
            Assert.That(sx == 0.2 && sz == 0.1, "and the standing walker keeps its offset");
            var pair = new DrawnSpacing { SteerReach = 0.4 };
            pair.Add(0, 0, false, 0, 0, 0, true); pair.Add(0.7, 0, false, 0, 0.7, 0, true);
            pair.Steer(0.1, false, 0, 0);
            Assert.That(pair.SX[0] == 0 && pair.SX[1] == 0, "two standing walkers are left alone");
            // The steer never aims a walker onto ground it may not be on: a walker by the kerb (x = 1) steered toward it keeps
            // its offset off the carriageway.
            var k = new DrawnSpacing { SteerReach = 0.4, Off = (x, z) => x > 1.0 };
            k.Add(0.9, 0, false, 0, 0.9, 0);
            k.Add(0.5, 0, true, 0);
            double ox = 0, oz = 0;
            for (int i = 0; i < 120; i++)
            {
                k.Steer(1.0 / 60, false, 0, 0);
                k.Carry(0, ref ox, ref oz, 1.0 / 60);
                Assert.That(0.9 + ox, Is.LessThanOrEqualTo(1.0), "offset stays off the carriageway");
            }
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
        public void ACarriedPushIsWalkedNotPushedAgain()
        {
            // A walker whose simulated line runs 10 cm inside a pole's reach (a fixed body at x = 0.45, the walker's line at
            // x = 0): the hard spacing pushes it off the pole each frame it walks there; with the push carried into its offset its
            // feet walk the line it was pushed onto (the offset fading as a steer does), and it is pushed in under half the frames.
            (double pushes, int frames) Run(double carry)
            {
                var g = GaitCurve.Player();
                var s = new DrawnSpacing { SteerReach = 0, PushCarry = carry };
                var a = new GaitFollower(g);
                double dt = 1.0 / 60, v = 1.35, ph = 0, ox = 0, oz = 0, pushes = 0;
                int pushed = 0;
                a.Reset(0, -2, 0, v);
                for (int i = 0; i < 120; i++)
                {
                    double z = -2 + v * i * dt;
                    a.Step(ox, z + oz, 0, v, 0, dt, ph);
                    ph = (ph + a.Rate * dt / g.CycleDuration(Math.Max(a.Param, 0.02))) % 1;
                    s.Clear();
                    s.Add(a.X, a.Z, false, 0, 0, z);
                    for (double pz = -0.5; pz <= 0.5; pz += 0.25) s.Add(0.45, pz, true, 0);
                    s.Separate(false, 0, 0);
                    s.Carry(0, ref ox, ref oz, dt);
                    a.Shift(s.DX[0], s.DZ[0]);
                    double d = Math.Sqrt(s.DX[0] * s.DX[0] + s.DZ[0] * s.DZ[0]);
                    pushes += d;
                    if (d > 0.002) pushed++;
                }
                return (pushes, pushed);
            }
            var plain = Run(0);
            var carried = Run(1);
            TestContext.Progress.WriteLine($"pushed {plain.pushes:F3} m in {plain.frames} frames without the carry, {carried.pushes:F3} m in {carried.frames} with it");
            Assert.That(plain.frames, Is.GreaterThan(10), "without the carry it is pushed frame after frame");
            Assert.That(carried.frames, Is.LessThan(plain.frames / 2), "with it, pushed in under half the frames");
            Assert.That(carried.pushes, Is.LessThan(plain.pushes * 0.6), "and less in all");
            // A standing walker keeps where it was pushed (its offset takes the push).
            var w = new DrawnSpacing { PushCarry = 1 };
            w.Add(0, 0, false, 0, 0, 0, true);
            w.DX[0] = 0.05;
            double sx = 0, sz = 0;
            w.Carry(0, ref sx, ref sz, 1.0 / 60);
            Assert.That(sx, Is.EqualTo(0.05).Within(1e-12), "a standing walker's offset takes the push");
        }

        [Test]
        public void APullTowardTheSimulationIsReportedAsAVector()
        {
            // The simulation's walker is put 1.2 m to the side of the standing root (a jump short of a snap): the follower pulls
            // the root to MaxError from it, and says by how much and which way (a rig keeps that on its feet's pins, as a push).
            var g = GaitCurve.Player();
            var f = new GaitFollower(g);
            double dt = 1.0 / 60;
            f.Reset(0, 0, 0);
            f.Step(1.2, 0, 0, 0, 0, dt);
            Assert.That(f.Pulled, Is.GreaterThan(0.3), "pulled");
            Assert.That(Math.Sqrt(f.PullX * f.PullX + f.PullZ * f.PullZ), Is.EqualTo(f.Pulled).Within(1e-9), "the vector's length is the pull");
            Assert.That(f.PullX, Is.GreaterThan(0.3), "toward the simulation");
            Assert.That(f.Error, Is.EqualTo(f.MaxError).Within(1e-9), "to MaxError from it");
            f.Step(1.2, 0, 0, 0, 0, dt);
            Assert.That(f.Pulled, Is.LessThan(0.05), "once");
            f.Reset(0, 0, 0);
            Assert.That(f.PullX == 0 && f.PullZ == 0 && f.Pulled == 0, Is.True, "a reset clears it");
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
