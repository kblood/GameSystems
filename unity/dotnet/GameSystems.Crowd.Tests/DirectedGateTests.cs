using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>
    /// A crossing gate that knows the way a walker steps out (ICrossingGateDirected): a junction whose crossings walk beside the
    /// parallel car green shows WALK on one axis and DON'T WALK on the other, and only that axis's walkers step out.
    /// </summary>
    public class DirectedGateTests
    {
        private static WalkGraph Graph => Golden.Graph("units.json");

        private sealed class XOnly : ICrossingGateDirected
        {
            public int AskedX, AskedZ, Undirected;
            public bool CanCross(string crossing, bool jaywalk) { Undirected++; return false; }
            public bool CanCross(string crossing, double dirX, double dirZ, bool jaywalk)
            {
                bool x = Math.Abs(dirX) >= Math.Abs(dirZ);
                if (x) AskedX++; else AskedZ++;
                return x;
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OnlyTheWalkingAxisStepsOut(bool bodies)
        {
            var gate = new XOnly();
            var options = new CrowdOptions
            {
                Seed = 1704, Ambient = 900, OriginX = 120, OriginZ = 120, Districts = Golden.Districts("units.json"), RefillPerTick = 24,
                PlazaSpots = new List<PlazaSpot>(), Crossings = gate, Bodies = bodies ? new BodyOptions() : null,
                Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
            };
            var sim = new CrowdSim(Graph, options);
            sim.SetQuality(new CrowdQuality("TEST", 900, 60, 330, 24));
            var on = new Dictionary<CrowdActor, WalkLink>();
            int stepX = 0, stepZ = 0;
            for (double now = 0; now < 120; now += 1 / 30.0)
            {
                sim.Tick(now, 120, Graph.Curb, 120, true);
                foreach (var a in sim.Ambient)
                {
                    var edge = a.Expired ? null : a.Edge;
                    var crossing = edge != null && edge.IsCrossing ? edge : null;
                    on.TryGetValue(a, out var before);
                    if (crossing != null && crossing != before && now > 1)
                    {
                        if (Math.Abs(crossing.To.X - crossing.From.X) >= Math.Abs(crossing.To.Z - crossing.From.Z)) stepX++; else stepZ++;
                    }
                    if (crossing != null) on[a] = crossing; else on.Remove(a);
                }
            }
            TestContext.Progress.WriteLine($"bodies {bodies}: stepped out along x {stepX}, along z {stepZ}; gate asked x {gate.AskedX}, z {gate.AskedZ}, undirected {gate.Undirected}; jaywalks {sim.Stats.Jaywalks}");
            Assert.That(gate.Undirected, Is.Zero, "the crowd asks the directed overload");
            Assert.That(gate.AskedZ, Is.GreaterThan(0), "z walkers asked and waited");
            Assert.That(stepX, Is.GreaterThan(0), "x walkers crossed");
            Assert.That(stepZ, Is.Zero, "no z walker stepped out");
        }
    }
}
