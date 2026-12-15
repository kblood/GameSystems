using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>The actuated signals and the car the player drives: what its detector reading calls.</summary>
    public class DriverCallTests
    {
        /// <summary>
        /// A lane with a protected left of its own stage, the junction resting green on the lane's straight stage and no ambient car about.
        /// The player's car waits at the line: the left stage must come, since nobody knows he wants to go straight. Without him it never does.
        /// </summary>
        [Test]
        public void APlayerWaitingAtTheLineGetsEveryMovementOfHisLane()
        {
            var network = new TrafficGraph(Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph")));
            var probe = new ActuatedSignals(network, _ => null);
            TrafficEdge lane = null, left = null, straight = null;
            TrafficIntersection junction = null;
            foreach (var candidate in probe.Signalled)
            {
                foreach (var approach in probe.Info.Get(candidate.Id).Lanes)
                {
                    var turns = approach.Next.Select(network.Edge).Where(e => e != null && e.IsConnector).ToList();
                    var l = turns.Find(e => e.Turn == "left");
                    var s = turns.Find(e => e.Turn == "straight");
                    if (l == null || s == null || l.Group == s.Group) continue;
                    lane = approach; left = l; straight = s; junction = candidate;
                    break;
                }
                if (lane != null) break;
            }
            Assert.That(lane, Is.Not.Null, "a signalled lane with a protected left in the golden graph");

            var at = TrafficGraph.SampleArc(lane, lane.Length - 4);
            var noCars = new OrderedMap<string, List<TrafficCar>>();
            double? LeftGreenAt(DriverReading? player)
            {
                var signals = new ActuatedSignals(network, _ => straight.Group.Split(':')[0]);
                for (int tick = 0; tick < 2400; tick++)
                {
                    double now = tick * 0.1;
                    signals.Update(now, at.X, at.Z, 400, noCars, player);
                    if (signals.Phase(junction, now).Green == left.Group) return now;
                }
                return null;
            }

            double? waiting = LeftGreenAt(new DriverReading { X = at.X, Z = at.Z, Speed = 0 });
            double? passing = LeftGreenAt(new DriverReading { X = at.X, Z = at.Z, Speed = 8, HasHeading = true, HeadingX = System.Math.Sin(at.Yaw), HeadingZ = System.Math.Cos(at.Yaw) });
            double? nobody = LeftGreenAt(null);
            TestContext.Progress.WriteLine($"{lane.Id} at {junction.Id}: left {left.Group} green after {waiting?.ToString("0.0") ?? "-"} s with the player waiting, {passing?.ToString("0.0") ?? "-"} s with him driving on, {nobody?.ToString("0.0") ?? "-"} s with nobody");
            Assert.That(waiting, Is.Not.Null.And.LessThan(120), "the left stage for the player waiting at the line");
            Assert.That(nobody, Is.Null, "the left stage with nobody to call it");
        }
    }
}
