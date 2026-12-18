using System;
using System.Collections.Generic;
using GameSystems.Traffic;

namespace GameSystems.Police
{
    /// <summary>
    /// Star escalation on the roads (0.6.0): from <see cref="FromStars"/> stars the police set up a roadblock across a road ahead of where
    /// they believe the suspect is heading, two units' cars and a spike strip; from <see cref="HeavyStars"/> a heavier one, three vehicles
    /// (the middle one a heavy box truck). One at a time; a new one no sooner than <see cref="Cooldown"/> s after the last is gone.
    /// Metres and seconds.
    /// </summary>
    public static class RoadblockRules
    {
        public const int FromStars = 3, HeavyStars = 4;
        /// <summary>The block goes this far ahead of the believed position along the road (m): the narrowest road in the range wins.</summary>
        public const double AheadMin = 95, AheadMax = 165;
        /// <summary>The spike strip lies this far before the cars (m), across the lanes the suspect comes along.</summary>
        public const double SpikeBack = 14, SpikeDepth = 0.55;
        /// <summary>Clear road wanted round the block (m from a lane's ends): the cars and the strip on one lane, not in a junction.</summary>
        public const double EndRoom = 9;
        /// <summary>Officers stand this far behind their car, on the far side from the suspect (m).</summary>
        public const double OfficerBack = 3.2;
        /// <summary>The cars stand this far off square across the road (radians, alternating sides).</summary>
        public const double CarAngle = 68 * Math.PI / 180;
        /// <summary>Seconds between one block gone and the next; a block is given up this long after it was set if never reached.</summary>
        public const double Cooldown = 20, Lifetime = 120;
        /// <summary>A block is behind the suspect once the believed position is this far past it (m), and is taken down.</summary>
        public const double PassedBy = 35;
        /// <summary>Half the width of a lane (m) beyond the outermost lane centre, to the kerb.</summary>
        public const double HalfLane = 1.75;
        /// <summary>What a car turned <see cref="CarAngle"/> covers across the road (m), and how far behind the first row the second stands
        /// (its footprint along the road, so the rows do not overlap).</summary>
        public const double CarCover = 4.4, RowGap = 3.8;

        /// <summary>How many vehicles block the road at <paramref name="stars"/> (0: none).</summary>
        public static int Cars(int stars) => stars >= HeavyStars ? 3 : stars >= FromStars ? 2 : 0;
        /// <summary>A spike strip with it (from three stars).</summary>
        public static bool Spikes(int stars) => stars >= FromStars;
        /// <summary>A heavy vehicle in the middle (four stars and up).</summary>
        public static bool Heavy(int stars) => stars >= HeavyStars;
    }

    /// <summary>One vehicle of a roadblock: the lane it stands on (a traffic car of role "roadblock" there), where, and how it is turned.</summary>
    public struct RoadblockCar
    {
        public string Lane;
        public double S, Lateral, YawOffset;
        /// <summary>Where it ends up (traffic frame) and its heading.</summary>
        public double X, Z, Y, Yaw;
        public bool Heavy;
    }

    /// <summary>An officer's post behind the block, facing the way the suspect comes (traffic frame, yaw).</summary>
    public struct RoadblockPost { public double X, Z, Yaw; }

    /// <summary>
    /// A spike strip lying across lanes: its middle, the road's heading (the strip runs square to it), its length across and depth along.
    /// </summary>
    public struct SpikeStrip
    {
        public double X, Z, Y, Yaw, Length, Depth;

        /// <summary>A wheel at (x, z) is on the strip (with <paramref name="margin"/> m of slack along the road).</summary>
        public bool Covers(double x, double z, double margin = 0.15)
        {
            double fx = Math.Sin(Yaw), fz = Math.Cos(Yaw);
            double dx = x - X, dz = z - Z;
            double along = dx * fx + dz * fz, across = dx * fz - dz * fx;
            return Math.Abs(along) <= Depth / 2 + margin && Math.Abs(across) <= Length / 2;
        }
    }

    /// <summary>A planned roadblock: the site on the road, the vehicles, the strip and the officers' posts.</summary>
    public sealed class RoadblockPlan
    {
        /// <summary>The site: a lane the suspect would come along, metres along it, and the point and heading there (traffic frame).</summary>
        public string Lane;
        public double S, X, Z, Y, Yaw;
        /// <summary>Metres along the road from the believed position.</summary>
        public double Ahead;
        /// <summary>The road's width across all its lanes (m), and its lane count both ways.</summary>
        public double Width;
        public int RoadLanes;
        public readonly List<RoadblockCar> Cars = new List<RoadblockCar>();
        public readonly List<RoadblockPost> Posts = new List<RoadblockPost>();
        /// <summary>Every lane across the carriageway at the site, both ways: the host closes them all to routing while the block stands
        /// (the cars cover the whole road, not only the lanes they stand on).</summary>
        public readonly List<string> Lanes = new List<string>();
        public bool HasSpikes;
        public SpikeStrip Spikes;

        /// <summary>Metres the point (x, z) is past the block along the road (negative: before it).</summary>
        public double Past(double x, double z) => (x - X) * Math.Sin(Yaw) + (z - Z) * Math.Cos(Yaw);

        public override string ToString() => $"roadblock on {Lane} at {S:0.0} m ({X:0.0}, {Z:0.0}), {Ahead:0} m ahead, {Cars.Count} car(s), {RoadLanes} lane(s) {Width:0.0} m{(HasSpikes ? ", spikes" : "")}";
    }

    /// <summary>
    /// Where the police put a roadblock (0.6.0): from where they believe the suspect is and the way they believe he heads (never where he
    /// really is), along the lane graph straight on through junctions, <see cref="RoadblockRules.AheadMin"/> to
    /// <see cref="RoadblockRules.AheadMax"/> m ahead, on the narrowest stretch with room; the cars angled across every lane both ways,
    /// the spike strip across the lanes he comes along, an officer behind each car. Engine-free.
    /// </summary>
    public static class RoadblockPlanner
    {
        /// <summary>A lane within this of the believed position (m) whose heading agrees within 60 degrees is where he is.</summary>
        public const double StartReach = 14;
        const double Step = 5;

        public static RoadblockPlan Plan(TrafficGraph network, double x, double z, double heading, int stars,
            double aheadMin = RoadblockRules.AheadMin, double aheadMax = RoadblockRules.AheadMax, Func<string, bool> closed = null)
        {
            int cars = RoadblockRules.Cars(stars);
            if (network == null || cars == 0 || double.IsNaN(heading)) return null;
            closed ??= network.IsClosed;
            var start = Start(network, x, z, heading, closed);
            if (start == null) return null;
            var (edge, s, _) = start.Value;
            double travelled = 0, yaw = heading;
            RoadblockPlan best = null;
            double bestScore = double.PositiveInfinity;
            var seen = new HashSet<string>();
            // walk the road ahead, a sample every few metres, until past the far end of the range
            for (int guard = 0; guard < 400 && travelled <= aheadMax; guard++)
            {
                if (edge.IsLane && travelled >= aheadMin && s >= RoadblockRules.SpikeBack + RoadblockRules.EndRoom && s <= edge.Length - RoadblockRules.EndRoom)
                {
                    var plan = Site(network, edge, s, stars, closed);
                    if (plan != null)
                    {
                        plan.Ahead = travelled;
                        // the narrowest road wins; nearer the middle of the range breaks ties
                        double score = plan.Width + Math.Abs(travelled - (aheadMin + aheadMax) / 2) * 0.02;
                        if (score < bestScore) { bestScore = score; best = plan; }
                    }
                }
                double left = edge.Length - s;
                if (left > Step) { s += Step; travelled += Step; continue; }
                travelled += left;
                yaw = TrafficGraph.SampleArc(edge, edge.Length).Yaw;
                if (!seen.Add(edge.Id)) break;
                var next = Straight(network, edge, yaw, closed);
                if (next == null) break;
                edge = next;
                s = 0;
            }
            return best;
        }

        /// <summary>The lane where he is believed to be: within <see cref="StartReach"/> m, heading his way.</summary>
        static (TrafficEdge edge, double s, double distance)? Start(TrafficGraph network, double x, double z, double heading, Func<string, bool> closed)
        {
            (TrafficEdge, double, double)? best = null;
            foreach (var lane in network.Lanes)
            {
                if (lane.Length <= 0) continue;
                var p = TrafficGraph.ProjectArc(lane, x, z);
                if (p.Distance > StartReach || Math.Cos(p.Yaw - heading) < 0.5) continue;
                if (best == null || p.Distance < best.Value.Item3) best = (lane, p.S, p.Distance);
            }
            return best;
        }

        /// <summary>The way on from the end of <paramref name="edge"/> that keeps closest to straight on (a connector, or a lane).</summary>
        static TrafficEdge Straight(TrafficGraph network, TrafficEdge edge, double yaw, Func<string, bool> closed)
        {
            TrafficEdge best = null;
            double bestCos = -2;
            foreach (string id in edge.Next)
            {
                var next = network.Edge(id);
                if (next == null || next.Length <= 0) continue;
                double end = TrafficGraph.SampleArc(next, next.Length).Yaw;
                double c = Math.Cos(end - yaw) + (next.Turn == "straight" ? 0.05 : 0);
                if (c > bestCos) { bestCos = c; best = next; }
            }
            return bestCos > 0.3 ? best : null;
        }

        /// <summary>The block at <paramref name="s"/> on <paramref name="lane"/>, or null when the road there will not take it.</summary>
        public static RoadblockPlan Site(TrafficGraph network, TrafficEdge lane, double s, int stars, Func<string, bool> closed = null)
        {
            closed ??= network.IsClosed;
            int count = RoadblockRules.Cars(stars);
            if (count == 0 || !lane.IsLane) return null;
            var at = TrafficGraph.SampleArc(lane, s);
            double fx = Math.Sin(at.Yaw), fz = Math.Cos(at.Yaw);
            // a lateral of +1 m moves a traffic car (-cos, +sin) of its own heading
            double rx = -Math.Cos(at.Yaw), rz = Math.Sin(at.Yaw);
            var across = new List<(TrafficEdge edge, double s, double offset, bool same, TrafficPose pose)>();
            foreach (var other in network.Lanes)
            {
                if (other.Length <= 0) continue;
                var p = TrafficGraph.ProjectArc(other, at.X, at.Z);
                if (p.Distance > 13) continue;
                double c = Math.Cos(p.Yaw - at.Yaw);
                if (Math.Abs(c) < 0.94) continue;
                var q = TrafficGraph.SampleArc(other, p.S);
                double dx = q.X - at.X, dz = q.Z - at.Z;
                // square across from the site, not a lane that only starts or ends beside it
                if (Math.Abs(dx * fx + dz * fz) > 1.5) continue;
                if (p.S < RoadblockRules.EndRoom * 0.6 || p.S > other.Length - RoadblockRules.EndRoom * 0.6) continue;
                if (closed(other.Id)) return null; // another block (or a closure) there
                across.Add((other, p.S, dx * rx + dz * rz, c > 0, q));
            }
            if (across.Count == 0) return null;
            across.Sort((a, b) => a.offset.CompareTo(b.offset));
            // one carriageway: a gap of more than two lanes between neighbours is a median or another road
            for (int i = 1; i < across.Count; i++)
                if (across[i].offset - across[i - 1].offset > 6.5)
                {
                    bool siteLow = across.FindIndex(a => a.edge == lane) < i;
                    across = siteLow ? across.GetRange(0, i) : across.GetRange(i, across.Count - i);
                    break;
                }
            double lo = across[0].offset - RoadblockRules.HalfLane, hi = across[across.Count - 1].offset + RoadblockRules.HalfLane;
            var plan = new RoadblockPlan { Lane = lane.Id, S = s, X = at.X, Z = at.Z, Y = at.HasY ? at.Y : 0, Yaw = at.Yaw, Width = hi - lo, RoadLanes = across.Count };
            foreach (var a in across) plan.Lanes.Add(a.edge.Id);
            // a car turned CarAngle off the road covers about its length times the sine across: two SUVs close a two-lane road, three a four-lane one
            if (plan.Width > count * 4.6 * Math.Sin(RoadblockRules.CarAngle) + 3.2) return null;
            double rowGap = plan.Width / count < RoadblockRules.CarCover ? RoadblockRules.RowGap : 0;
            for (int i = 0; i < count; i++)
            {
                double want = lo + plan.Width * (i + 0.5) / count;
                var host = across[0];
                foreach (var a in across) if (Math.Abs(a.offset - want) < Math.Abs(host.offset - want)) host = a;
                double side = i % 2 == 0 ? 1 : -1;
                double yaw = at.Yaw + side * RoadblockRules.CarAngle;
                // a lane against the site's direction has its lateral and its heading the other way round
                double lateral = host.same ? want - host.offset : host.offset - want;
                // cars closer across than they cover stand in two rows (every other one RowGap further on), not through each other
                double stagger = rowGap > 0 ? (i % 2 == 1 ? rowGap : 0) : (i - (count - 1) / 2.0) * 0.8;
                double carS = host.same ? host.s + stagger : host.s - stagger;
                double cx = at.X + rx * want + fx * stagger, cz = at.Z + rz * want + fz * stagger;
                plan.Cars.Add(new RoadblockCar
                {
                    Lane = host.edge.Id, S = carS, Lateral = lateral, YawOffset = Wrap(yaw - host.pose.Yaw),
                    X = cx, Z = cz, Y = host.pose.HasY ? host.pose.Y : plan.Y, Yaw = yaw, Heavy = RoadblockRules.Heavy(stars) && count == 3 && i == 1,
                });
                plan.Posts.Add(new RoadblockPost { X = cx + fx * RoadblockRules.OfficerBack, Z = cz + fz * RoadblockRules.OfficerBack, Yaw = Wrap(at.Yaw + Math.PI) });
            }
            if (RoadblockRules.Spikes(stars))
            {
                double sLo = double.PositiveInfinity, sHi = double.NegativeInfinity;
                foreach (var a in across) if (a.same) { sLo = Math.Min(sLo, a.offset); sHi = Math.Max(sHi, a.offset); }
                double mid = (sLo + sHi) / 2;
                plan.HasSpikes = true;
                plan.Spikes = new SpikeStrip
                {
                    X = at.X + rx * mid - fx * RoadblockRules.SpikeBack, Z = at.Z + rz * mid - fz * RoadblockRules.SpikeBack, Y = plan.Y,
                    Yaw = at.Yaw, Length = sHi - sLo + 2 * RoadblockRules.HalfLane - 0.3, Depth = RoadblockRules.SpikeDepth,
                };
            }
            return plan;
        }

        static double Wrap(double a) => Math.Atan2(Math.Sin(a), Math.Cos(a));
    }
}
