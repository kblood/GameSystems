using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>
    /// BodyOptions.PassShort: a walker at a corner whose next line is a short joint goes on to the line after it instead of
    /// walking onto the joint's strip (a gate a body wide at both ends, where a busy corner jammed).
    /// </summary>
    public class PassShortTests
    {
        private static WalkGraph Graph => Golden.Graph("units.json");

        private static (int ontoShort, int crossings) Run(double passShort, double shortLength)
        {
            var graph = Graph;
            var options = new CrowdOptions
            {
                Seed = 1704, Ambient = 600, OriginX = 120, OriginZ = 120, Districts = Golden.Districts("units.json"), RefillPerTick = 24,
                PlazaSpots = new List<PlazaSpot>(), Bodies = new BodyOptions { PassShort = passShort },
                Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
            };
            var sim = new CrowdSim(graph, options);
            sim.SetQuality(new CrowdQuality("TEST", 600, 60, 330, 24));
            var heading = new Dictionary<CrowdActor, WalkLink>();
            int onto = 0;
            for (double now = 0; now < 90; now += 1 / 30.0)
            {
                sim.Tick(now, 120, graph.Curb, 120, true);
                foreach (var a in sim.Ambient)
                {
                    // Making for a short line's strip (the gate at a corner joint) on the way along the pavement (one going on
                    // over a crossing that does not let it yet still waits at the joint's far end, at the crossing's mouth).
                    var edge = !a.Expired && a.HasEntry && !a.Edge.IsCrossing && a.Edge.Length < shortLength &&
                        a.Route.Count > 0 && a.Route[0].From == a.Edge.To && !a.Route[0].IsCrossing ? a.Edge : null;
                    if (edge != null && (!heading.TryGetValue(a, out var before) || before != edge)) onto++;
                    if (edge != null) heading[a] = edge; else heading.Remove(a);
                }
            }
            return (onto, sim.Stats.Crossings);
        }

        [Test]
        public void WalkersGoPastShortLinesWhenOn()
        {
            var lengths = Graph.Walks.Where(l => !l.IsCrossing).Select(l => l.Length).OrderBy(l => l).ToList();
            double shortLength = lengths[lengths.Count / 10] + 1e-6; // the shortest tenth of the lines (corner joints)
            var off = Run(0, shortLength);
            var on = Run(1.5, shortLength); // OpenCity's
            TestContext.Progress.WriteLine($"lines under {shortLength:F2} m: made for their strips {off.ontoShort} times off, {on.ontoShort} on; crossings {off.crossings} / {on.crossings}");
            Assert.That(off.ontoShort, Is.GreaterThan(0), "off: walkers walk the short lines");
            Assert.That(on.ontoShort, Is.Zero, "on: nobody makes for a short line's strip");
            Assert.That(on.crossings, Is.GreaterThan(off.crossings / 2), "walkers still get about");
        }
    }
}
