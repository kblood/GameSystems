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
    }
}
