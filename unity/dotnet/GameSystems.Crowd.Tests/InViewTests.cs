using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary><see cref="CrowdOptions.InView"/>: the street empties and fills with the hour, and nobody in view appears or vanishes.</summary>
    public class InViewTests
    {
        const double Far = 330;

        static CrowdSim Sim(Func<double, double, double, bool> seen, WalkGraph graph)
        {
            var sim = new CrowdSim(graph, new CrowdOptions
            {
                Seed = 1704, Ambient = 900, OriginX = 120, OriginZ = 120, Districts = Golden.Districts("units.json"), RefillPerTick = 24,
                StaggerMoves = true, SmoothGlide = true, InView = seen, Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
            });
            sim.SetQuality(new CrowdQuality("TEST", 900, 60, Far, 24));
            return sim;
        }

        [Test]
        public void ADensityChangeNeverShowsInView()
        {
            double angle = 0;
            // 70 degrees of view from the player, as a camera; it turns in the second half
            bool Seen(double x, double y, double z)
            {
                double dx = x - 120, dz = z - 120, d = Math.Sqrt(dx * dx + dz * dz);
                return d < 8 || (dx * Math.Sin(angle) + dz * Math.Cos(angle)) / d > Math.Cos(35 * Math.PI / 180);
            }
            var graph = Golden.Graph("units.json");
            var sim = Sim(Seen, graph);
            var before = new Dictionary<CrowdActor, (int gen, double x, double z)>();
            int full = 0, least = int.MaxValue, end = 0;
            var pops = new List<string>();
            for (int i = 0; i < 24 * 150; i++)
            {
                double now = i / 24.0;
                // full, down to 0.35 over 20 s, up again from 90 s
                double density = now < 20 ? 1 : now < 90 ? Math.Max(0.35, 1 - (now - 20) / 20) : Math.Min(1, 0.35 + (now - 90) / 20);
                if (now > 60) angle = (now - 60) * 0.05;
                sim.Tick(now, 120, 0, 120, true, density);
                var shown = new HashSet<CrowdActor>();
                foreach (var a in sim.Visible)
                {
                    if (a.Reserved) continue;
                    shown.Add(a);
                    double d = WalkGraph.Flat(a.X, a.Z, 120, 120);
                    bool known = before.TryGetValue(a, out var was) && was.gen == a.Generation;
                    if (i > 24 && !known && d < Far - 3 && Seen(a.X, a.Y, a.Z)) pops.Add($"{now:F2}: {a.Id} appeared at {d:F0} m");
                }
                foreach (var kv in before)
                {
                    double d = WalkGraph.Flat(kv.Value.x, kv.Value.z, 120, 120);
                    if (i > 24 && !(shown.Contains(kv.Key) && kv.Key.Generation == kv.Value.gen) && d < Far - 3 && Seen(kv.Value.x, 0, kv.Value.z))
                        pops.Add($"{now:F2}: {kv.Key.Id} vanished at {d:F0} m");
                }
                before.Clear();
                foreach (var a in shown) before[a] = (a.Generation, a.X, a.Z);
                if (now < 20) full = Math.Max(full, shown.Count);
                else if (now < 90) least = Math.Min(least, shown.Count);
                end = shown.Count;
            }
            TestContext.Progress.WriteLine($"in view: {full} at full density, {least} at 0.35, {end} at the end; {pops.Count} pops");
            Assert.That(pops, Is.Empty);
            Assert.That(least, Is.LessThan(full * 0.45), "the street empties");
            Assert.That(end, Is.GreaterThan(full * 0.85), "and fills again");
        }

        [Test]
        public void WithoutItTheBrowsersRulesStand()
        {
            var sim = Sim(null, Golden.Graph("units.json"));
            sim.Tick(0, 120, 0, 120, true);
            sim.Tick(0.05, 120, 0, 120, true, 0.4);
            Assert.That(sim.Live, Is.LessThanOrEqualTo(sim.PeopleCap), "trimmed at once");
        }
    }
}
