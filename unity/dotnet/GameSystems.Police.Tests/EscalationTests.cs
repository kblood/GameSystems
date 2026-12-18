using System;
using System.Linq;
using GameSystems.Traffic;
using GameSystems.Traffic.Tests;
using NUnit.Framework;

namespace GameSystems.Police.Tests
{
    public class RoadblockTests
    {
        static TrafficGraph Network() => new TrafficGraph(Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph")));

        /// <summary>A long lane of the test city and a point on it 20 m in, heading its way: where the police believe he is.</summary>
        static (TrafficEdge lane, TrafficPose at) Believed(TrafficGraph net)
        {
            var lane = net.Lanes.Where(l => l.Length > 60).OrderByDescending(l => l.Length).First();
            return (lane, TrafficGraph.SampleArc(lane, 20));
        }

        [Test]
        public void RulesEscalateByStars()
        {
            Assert.That(RoadblockRules.Cars(2), Is.EqualTo(0));
            Assert.That(RoadblockRules.Cars(3), Is.EqualTo(2));
            Assert.That(RoadblockRules.Cars(4), Is.EqualTo(3));
            Assert.That(RoadblockRules.Cars(5), Is.EqualTo(3));
            Assert.That(RoadblockRules.Spikes(2), Is.False);
            Assert.That(RoadblockRules.Spikes(3), Is.True);
            Assert.That(RoadblockRules.Heavy(3), Is.False);
            Assert.That(RoadblockRules.Heavy(4), Is.True);
        }

        [Test]
        public void NoBlockBelowThreeStarsOrWithoutAHeading()
        {
            var net = Network();
            var (_, at) = Believed(net);
            Assert.That(RoadblockPlanner.Plan(net, at.X, at.Z, at.Yaw, 2), Is.Null);
            Assert.That(RoadblockPlanner.Plan(net, at.X, at.Z, double.NaN, 3), Is.Null);
        }

        [TestCase(3)]
        [TestCase(4)]
        public void BlockStandsAheadOnTheRoadAcrossEveryLane(int stars)
        {
            var net = Network();
            var (lane, at) = Believed(net);
            var plan = RoadblockPlanner.Plan(net, at.X, at.Z, at.Yaw, stars, 30, 400);
            Assert.That(plan, Is.Not.Null, "a site ahead");
            TestContext.Progress.WriteLine(plan.ToString());
            Assert.That(plan.Ahead, Is.InRange(30, 400));
            Assert.That(plan.Cars.Count, Is.EqualTo(RoadblockRules.Cars(stars)));
            Assert.That(plan.Cars.Count(c => c.Heavy), Is.EqualTo(stars >= 4 ? 1 : 0));
            Assert.That(plan.Posts.Count, Is.EqualTo(plan.Cars.Count));
            Assert.That(plan.Lanes.Count, Is.EqualTo(plan.RoadLanes), "every lane across the road is listed for closing");
            foreach (var c in plan.Cars) Assert.That(plan.Lanes, Does.Contain(c.Lane));
            // the block is ahead of where he is believed to be, not behind
            double fx = Math.Sin(at.Yaw), fz = Math.Cos(at.Yaw);
            Assert.That(plan.Past(at.X, at.Z), Is.LessThan(-20), "the believed position is before the block");
            foreach (var car in plan.Cars)
            {
                var edge = net.Edge(car.Lane);
                Assert.That(edge, Is.Not.Null);
                Assert.That(car.S, Is.InRange(0, edge.Length));
                // the car's place is the lane pose moved by its lateral, turned by its yaw offset, as the traffic system places it
                var p = TrafficGraph.SampleArc(edge, car.S);
                double x = p.X - Math.Cos(p.Yaw) * car.Lateral, z = p.Z + Math.Sin(p.Yaw) * car.Lateral;
                Assert.That(Math.Sqrt((x - car.X) * (x - car.X) + (z - car.Z) * (z - car.Z)), Is.LessThan(0.6), "lateral and s put it where planned");
                double turned = Math.Atan2(Math.Sin(p.Yaw + car.YawOffset - car.Yaw), Math.Cos(p.Yaw + car.YawOffset - car.Yaw));
                Assert.That(Math.Abs(turned), Is.LessThan(1e-6));
                // across the road, not along it
                Assert.That(Math.Abs(Math.Cos(car.Yaw - plan.Yaw)), Is.LessThan(0.45));
                Assert.That(plan.Past(car.X, car.Z), Is.InRange(-2, RoadblockRules.RowGap + 2), "at the site (a second row just behind)");
            }
            // no two cars stand in each other: far enough apart across the road, or in different rows along it
            for (int i = 0; i < plan.Cars.Count; i++)
                for (int j = i + 1; j < plan.Cars.Count; j++)
                {
                    var a = plan.Cars[i];
                    var b = plan.Cars[j];
                    double across = Math.Abs((a.X - b.X) * fz - (a.Z - b.Z) * fx), along = Math.Abs(plan.Past(a.X, a.Z) - plan.Past(b.X, b.Z));
                    Assert.That(across >= RoadblockRules.CarCover - 0.6 || along >= 3.4, Is.True, $"cars {i} and {j}: {across:0.0} m across, {along:0.0} m along");
                }
            // the officers stand behind the cars, facing the way he comes
            foreach (var post in plan.Posts)
            {
                Assert.That(plan.Past(post.X, post.Z), Is.GreaterThan(2));
                Assert.That(Math.Cos(post.Yaw - plan.Yaw), Is.LessThan(-0.99));
            }
            // the strip lies before the cars, square across his lanes, and catches a wheel on his lane there
            Assert.That(plan.HasSpikes, Is.True);
            Assert.That(plan.Past(plan.Spikes.X, plan.Spikes.Z), Is.EqualTo(-RoadblockRules.SpikeBack).Within(0.5));
            var site = net.Edge(plan.Lane);
            var before = TrafficGraph.SampleArc(site, plan.S - RoadblockRules.SpikeBack);
            Assert.That(plan.Spikes.Covers(before.X, before.Z), Is.True, "a wheel on his lane at the strip");
            Assert.That(plan.Spikes.Covers(before.X - fx * 2, before.Z - fz * 2), Is.False, "2 m short of it");
        }

        [Test]
        public void TheBlockFollowsWhatThePoliceBelieveNotTheTruth()
        {
            var net = Network();
            var (_, at) = Believed(net);
            var believed = RoadblockPlanner.Plan(net, at.X, at.Z, at.Yaw, 3, 30, 400);
            // the same place, believed heading the other way: the block is on the other side
            var other = RoadblockPlanner.Plan(net, at.X, at.Z, at.Yaw + Math.PI, 3, 30, 400);
            Assert.That(believed, Is.Not.Null);
            if (other != null)
            {
                Assert.That(Math.Cos(other.Yaw - believed.Yaw), Is.LessThan(0), "headed the other way");
                Assert.That(other.Past(at.X, at.Z), Is.LessThan(0), "still ahead of him that way");
            }
        }

        [Test]
        public void ASecondBlockIsNotPlannedOnClosedLanes()
        {
            var net = Network();
            var (_, at) = Believed(net);
            var plan = RoadblockPlanner.Plan(net, at.X, at.Z, at.Yaw, 3, 30, 400);
            Assert.That(plan, Is.Not.Null);
            var closed = plan.Cars.Select(c => c.Lane).ToHashSet();
            var again = RoadblockPlanner.Site(net, net.Edge(plan.Lane), plan.S, 3, id => closed.Contains(id));
            Assert.That(again, Is.Null);
        }

        [Test]
        public void SpikeStripCoversItsRectangleOnly()
        {
            var strip = new SpikeStrip { X = 10, Z = 20, Yaw = 0, Length = 7, Depth = 0.55 };
            Assert.That(strip.Covers(10, 20), Is.True);
            Assert.That(strip.Covers(13.4, 20.2), Is.True, "across, inside its length");
            Assert.That(strip.Covers(13.6, 20), Is.False, "past its end");
            Assert.That(strip.Covers(10, 20.6), Is.False, "past its depth");
            var turned = new SpikeStrip { X = 0, Z = 0, Yaw = Math.PI / 2, Length = 7, Depth = 0.55 };
            Assert.That(turned.Covers(0, 3), Is.True, "a strip square to an east-going road runs north-south");
            Assert.That(turned.Covers(3, 0), Is.False);
        }
    }

    public class HelicopterTests
    {
        [Test]
        public void ItComesInAndCirclesTheBelievedPosition()
        {
            var h = HeliPilot.Arrive(0, 0, 0.7);
            Assert.That(Math.Sqrt(h.X * h.X + h.Z * h.Z), Is.EqualTo(HeliRules.ArriveFrom).Within(1e-6));
            double t = 0;
            for (; t < 40 && h.Phase == HeliPhase.Arriving; t += 0.05) h.Step(0.05, t, 5, true, 0, 0, false);
            Assert.That(h.Phase, Is.EqualTo(HeliPhase.Overhead), "overhead within 40 s");
            for (double end = t + 30; t < end; t += 0.05)
            {
                h.Step(0.05, t, 5, true, 0, 0, false);
                Assert.That(h.Speed, Is.LessThanOrEqualTo(HeliRules.Cruise + 1e-6));
            }
            double d = Math.Sqrt(h.X * h.X + h.Z * h.Z);
            Assert.That(d, Is.InRange(HeliRules.Orbit - 8, HeliRules.Orbit + 8), "orbiting");
        }

        [Test]
        public void TheBeamSitsOnHimWhileSeenAndSweepsWhileNot()
        {
            var h = HeliPilot.Arrive(0, 0, 0);
            double t = 0;
            for (; t < 40; t += 0.05) h.Step(0.05, t, 5, true, 0, 0, true);
            Assert.That(h.InBeam(0, 0), Is.True, "lit where he is");
            Assert.That(h.InBeam(HeliRules.BeamRadius + 1, 0), Is.False);
            Assert.That(h.Sweeping, Is.False);
            int outside = 0;
            for (double end = t + 12; t < end; t += 0.05)
            {
                h.Step(0.05, t, 5, true, 0, 0, false);
                if (!h.InBeam(0, 0)) outside++;
            }
            Assert.That(h.Sweeping, Is.True);
            Assert.That(outside, Is.GreaterThan(50), "the beam leaves the spot while sweeping");
            // a far point is never lit, whatever the beam does
            for (double end = t + 10; t < end; t += 0.05)
            {
                h.Step(0.05, t, 5, true, 0, 0, false);
                Assert.That(h.InBeam(60, 60), Is.False);
            }
        }

        [Test]
        public void TheBeamMovesNoFasterThanItsSlew()
        {
            var h = HeliPilot.Arrive(0, 0, 0);
            double t = 0;
            for (; t < 40; t += 0.05) h.Step(0.05, t, 5, true, 0, 0, true);
            double bx = h.BeamX, bz = h.BeamZ;
            h.Step(0.05, t, 5, true, 50, 0, true);
            Assert.That(Math.Sqrt((h.BeamX - bx) * (h.BeamX - bx) + (h.BeamZ - bz) * (h.BeamZ - bz)), Is.LessThanOrEqualTo(HeliRules.BeamSlew * 0.05 + 1e-9));
        }

        [Test]
        public void ItLeavesWhenTheStarsDrop()
        {
            var h = HeliPilot.Arrive(0, 0, 0);
            double t = 0;
            for (; t < 30; t += 0.05) h.Step(0.05, t, 5, true, 0, 0, true);
            for (double end = t + HeliRules.LeaveAfter - 1; t < end; t += 0.05) h.Step(0.05, t, 3, true, 0, 0, true);
            Assert.That(h.Phase, Is.Not.EqualTo(HeliPhase.Leaving), "a moment below four stars is not enough");
            for (double end = t + 2; t < end; t += 0.05) h.Step(0.05, t, 3, true, 0, 0, true);
            Assert.That(h.Phase, Is.EqualTo(HeliPhase.Leaving));
            Assert.That(h.InBeam(h.BeamX, h.BeamZ), Is.False, "no identifying from a leaving helicopter");
            for (double end = t + 60; t < end && h.Phase != HeliPhase.Gone; t += 0.05) h.Step(0.05, t, 0, false, 0, 0, false);
            Assert.That(h.Phase, Is.EqualTo(HeliPhase.Gone));
        }
    }

    public class LitTests
    {
        [Test]
        public void SomeoneInTheSpotlightIsIdentifiedAtOnceByWhoeverSeesHim()
        {
            var rules = PerceptionRules.Default;
            var eye = new Sighting("officer-1", ObserverKind.Foot);
            eye.Step(rules, 0, 0.05, 40, 0, true, 0, new Suspicion { Lit = true });
            Assert.That(eye.Identified, Is.True);
            var dark = new Sighting("officer-2", ObserverKind.Foot);
            dark.Step(rules, 0, 0.05, 40, 0, true, 0, new Suspicion());
            Assert.That(dark.Identified, Is.False, "unlit he takes a while and must match");
            var blind = new Sighting("officer-3", ObserverKind.Foot);
            blind.Step(rules, 0, 0.05, 40, 0, false, 0, new Suspicion { Lit = true });
            Assert.That(blind.Identified, Is.False, "lit but out of his sight");
        }
    }
}
