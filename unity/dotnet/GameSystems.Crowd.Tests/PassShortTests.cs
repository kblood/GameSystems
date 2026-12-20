using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>
    /// BodyOptions.PassShort: a walker held up on its way onto a short line (a corner joint, a gate a body wide where a busy
    /// corner jammed) passes it for the line after it, when its route goes on at once.
    /// </summary>
    public class PassShortTests
    {
        private static WalkGraph Graph => Golden.Graph("units.json");

        private static (double longest, int passes, int crossings) Run(double passShort, double shortLength, int ambient)
        {
            var graph = Graph;
            var options = new CrowdOptions
            {
                Seed = 1704, Ambient = ambient, OriginX = 120, OriginZ = 120, Districts = Golden.Districts("units.json"), RefillPerTick = 24,
                PlazaSpots = new List<PlazaSpot>(), Bodies = new BodyOptions { PassShort = passShort },
                Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
            };
            var sim = new CrowdSim(graph, options);
            sim.SetQuality(new CrowdQuality("TEST", ambient, 60, 330, 24));
            var since = new Dictionary<CrowdActor, (WalkLink edge, double at)>();
            double longest = 0;
            for (double now = 0; now < 120; now += 1 / 30.0)
            {
                sim.Tick(now, 120, graph.Curb, 120, true);
                foreach (var a in sim.Ambient)
                {
                    // Making for a short line's strip on the way along the pavement (the route goes on along a line from its end).
                    var edge = !a.Expired && a.HasEntry && !a.Edge.IsCrossing && a.Edge.Length < shortLength &&
                        a.Route.Count > 0 && a.Route[0].From == a.Edge.To && !a.Route[0].IsCrossing ? a.Edge : null;
                    if (edge == null) { since.Remove(a); continue; }
                    if (!since.TryGetValue(a, out var s) || s.edge != edge) since[a] = s = (edge, now);
                    longest = Math.Max(longest, now - s.at);
                }
            }
            return (longest, sim.Stats.ShortPasses, sim.Stats.Crossings);
        }

        [Test]
        public void WalkersHeldUpOnTheirWayOntoAShortLinePassIt()
        {
            var lengths = Graph.Walks.Where(l => !l.IsCrossing).Select(l => l.Length).OrderBy(l => l).ToList();
            double shortLength = lengths[lengths.Count / 10] + 1e-6; // the shortest tenth of the lines (corner joints)
            var off = Run(0, shortLength, 900);
            var on = Run(1.5, shortLength, 900); // OpenCity's
            TestContext.Progress.WriteLine($"lines under {shortLength:F2} m: longest on the way onto one {off.longest:F1} s off, {on.longest:F1} s on " +
                $"({on.passes} passed); crossings {off.crossings} / {on.crossings}");
            Assert.That(off.passes, Is.Zero, "off: nobody passes a line");
            Assert.That(on.longest, Is.LessThanOrEqualTo(new BodyOptions().PassShortAfter + 0.1), "on: nobody is held up longer on the way onto a short line");
            Assert.That(on.crossings, Is.GreaterThan(off.crossings * 0.8), "walkers still get about");
        }
    }
}
