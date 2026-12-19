using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// 0.9.0: the player's car (or motorcycle) pulls out from the kerb at once, without waiting for a gap, into a lane a traffic car
    /// comes along (OpenCity's play session no longer looks back first). The car brakes for the nose before it is in its way and stops
    /// behind it; when it still ends up beside it (both stopped, the nose in the car's way, the car in the way it turns in by) it backs
    /// off and holds until the player has gone, so neither stands for good. Before 0.9.0 a car stopped beside the player's vehicle stood
    /// there for good, and so did the player's.
    /// </summary>
    public class PullOutTests
    {
        /// <summary>OpenCity's box for a traffic car (its kinematic proxy).</summary>
        const double ProxyLength = 4.5, ProxyWidth = 1.9;
        /// <summary>Where along the lane the player's vehicle is parked (m).</summary>
        const double P = 100;

        sealed class Vehicle
        {
            public double Length, Width, Wheelbase, Kerb;
            public bool Motorcycle;
        }

        /// <summary>The play session's hatchback, parked with its centre 2.85 m off the lane's line; its motorcycle further out.</summary>
        static readonly Vehicle Hatch = new Vehicle { Length = 4.051, Width = 2.007, Wheelbase = 2.55, Kerb = 2.85 };
        static readonly Vehicle Motorcycle = new Vehicle { Length = 2.1, Width = 0.8, Wheelbase = 1.45, Kerb = 5.6, Motorcycle = true };

        /// <summary>The separation of two boxes on the ground (m; negative: overlap), as OpenCity's session meter measures it.</summary>
        static double BoxGap(double ax, double az, double ayaw, double al, double aw, double bx, double bz, double byaw, double bl, double bw)
        {
            double worst = double.NegativeInfinity, dx = bx - ax, dz = bz - az;
            void Axis(double nx, double nz)
            {
                double Reach(double yaw, double l, double w) => Math.Abs(Math.Sin(yaw) * nx + Math.Cos(yaw) * nz) * l / 2 + Math.Abs(Math.Cos(yaw) * nx - Math.Sin(yaw) * nz) * w / 2;
                worst = Math.Max(worst, Math.Abs(dx * nx + dz * nz) - Reach(ayaw, al, aw) - Reach(byaw, bl, bw));
            }
            Axis(Math.Sin(ayaw), Math.Cos(ayaw));
            Axis(Math.Cos(ayaw), -Math.Sin(ayaw));
            Axis(Math.Sin(byaw), Math.Cos(byaw));
            Axis(Math.Cos(byaw), -Math.Sin(byaw));
            return worst;
        }

        /// <summary>One lane, 400 m straight along +z at x 0: no lane to change to, so a car cannot go round.</summary>
        static LaneGraph OneLane()
        {
            var graph = new LaneGraph();
            graph.Nodes.Add(new LaneNode { Id = "a", X = 0, Z = 0 });
            graph.Nodes.Add(new LaneNode { Id = "b", X = 0, Z = 400 });
            graph.Edges.Add(new LaneEdge
            {
                Id = "lane:street#0", Kind = "lane", From = "a", To = "b", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1,
                LaneIndex = 0, Lanes = 1, Next = new List<string>(), Class = "collector",
            });
            return graph;
        }

        /// <summary>In the player's sight: no gridlock recovery takes a waiting car away.</summary>
        sealed class Seen : TrafficAdapter { public override bool? Visible(TrafficPose pose) => true; }

        static (TrafficSystem traffic, SimulationScheduler scheduler) Make(Quality quality)
        {
            var scheduler = new SimulationScheduler(() => 0);
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = OneLane(), Scheduler = scheduler, Random = TrafficRun.Lcg(3), ParallelSpacing = 0, GroupedJunctions = true, Bicycle = true,
                Adapter = new Seen(),
            });
            traffic.SetQuality(quality);
            return (traffic, scheduler);
        }

        /// <summary>
        /// OpenCity's play-session driver, cut down: it follows its way and stops 3.5 m short of a traffic car's box on it (0.3 m beside
        /// it counts), and for one in its nose's arc ahead; it does not look back for a car coming along the lane.
        /// </summary>
        sealed class Pilot
        {
            readonly List<(double X, double Z)> points = new List<(double, double)>();
            readonly List<double> cumulative = new List<double>();
            readonly Vehicle me;
            int segment = 1;
            public double At, Error, LookAhead, Want;

            public Pilot(Vehicle me) { this.me = me; }

            double Length => cumulative[cumulative.Count - 1];

            public Pilot Point(double x, double z)
            {
                if (points.Count > 0)
                {
                    var last = points[points.Count - 1];
                    cumulative.Add(Length + Math.Sqrt((x - last.X) * (x - last.X) + (z - last.Z) * (z - last.Z)));
                }
                else cumulative.Add(0);
                points.Add((x, z));
                return this;
            }

            (double X, double Z) Sample(double at)
            {
                at = Math.Max(0, Math.Min(Length, at));
                int i = 1;
                while (i < points.Count - 1 && cumulative[i] < at) i++;
                double span = cumulative[i] - cumulative[i - 1], t = span < 0.01 ? 0 : (at - cumulative[i - 1]) / span;
                return (points[i - 1].X + (points[i].X - points[i - 1].X) * t, points[i - 1].Z + (points[i].Z - points[i - 1].Z) * t);
            }

            public void Look(double x, double z, double yaw, double speed, double turnRate, IEnumerable<TrafficCar> cars)
            {
                while (segment < points.Count - 1)
                {
                    var a0 = points[segment - 1]; var b0 = points[segment];
                    double lx = b0.X - a0.X, lz = b0.Z - a0.Z;
                    if ((x - a0.X) * lx + (z - a0.Z) * lz >= lx * lx + lz * lz) segment++; else break;
                }
                var a = points[segment - 1]; var b = points[segment];
                double legX = b.X - a.X, legZ = b.Z - a.Z, leg2 = Math.Max(0.01, legX * legX + legZ * legZ);
                double t = Math.Max(0, Math.Min(1, ((x - a.X) * legX + (z - a.Z) * legZ) / leg2));
                At = Math.Max(At, cumulative[segment - 1] + t * Math.Sqrt(leg2));
                LookAhead = 2.6 + Math.Max(0, speed) * 0.48;
                var target = Sample(At + LookAhead);
                double cx = a.X + legX * t, cz = a.Z + legZ * t;
                double tx = target.X + (cx - x) * 0.4, tz = target.Z + (cz - z) * 0.4;
                double desired = Math.Atan2(tx - x, tz - z);
                Error = Math.Atan2(Math.Sin(desired - yaw), Math.Cos(desired - yaw));
                double Before(double m, double then = 0) => Math.Sqrt(then * then + 2 * 2.6 * Math.Max(0, m));
                double want = Math.Min(10.5, Before(Length - At - 0.2, 0.3));
                double gap = Gap(cars);
                if (gap < 42) want = Math.Min(want, Before(gap - 3.5));
                double curve = speed < 2.6 ? 2 * Math.Sin(Math.Max(-1.5, Math.Min(1.5, Error))) / Math.Max(2, LookAhead) : turnRate / Math.Max(1, speed);
                double reach = 2 + speed * speed / (2 * 2.6);
                double nose = Nose(x, z, yaw, curve, reach, cars);
                if (nose < reach) want = Math.Min(want, Before(nose - 0.6));
                Want = want;
            }

            double Gap(IEnumerable<TrafficCar> cars)
            {
                for (double d = 1; d < 42; d += 1)
                {
                    if (At + d > Length) break;
                    var p = Sample(At + d); var q = Sample(Math.Max(0, At + d - 1));
                    double yaw = Math.Atan2(p.X - q.X, p.Z - q.Z);
                    foreach (var car in cars)
                        if ((car.Pose.X - p.X) * (car.Pose.X - p.X) + (car.Pose.Z - p.Z) * (car.Pose.Z - p.Z) < 100 &&
                            BoxGap(p.X, p.Z, yaw, me.Length, me.Width, car.Pose.X, car.Pose.Z, car.Pose.Yaw, ProxyLength, ProxyWidth) < 0.3) return d;
                }
                return double.PositiveInfinity;
            }

            double Nose(double x0, double z0, double yaw, double curve, double reach, IEnumerable<TrafficCar> cars)
            {
                double x = x0, z = z0, h = yaw;
                for (double d = 0; d < reach; d += 0.5)
                {
                    foreach (var car in cars)
                        if ((car.Pose.X - x) * (car.Pose.X - x) + (car.Pose.Z - z) * (car.Pose.Z - z) < 100 &&
                            (car.Pose.X - x0) * Math.Sin(yaw) + (car.Pose.Z - z0) * Math.Cos(yaw) > 0 &&
                            BoxGap(x, z, h, me.Length, me.Width, car.Pose.X, car.Pose.Z, car.Pose.Yaw, ProxyLength, ProxyWidth) < 0.3) return d;
                    x += Math.Sin(h) * 0.5; z += Math.Cos(h) * 0.5; h += curve * 0.5;
                }
                return double.PositiveInfinity;
            }
        }

        sealed class Outcome
        {
            public double Least = double.PositiveInfinity, StoodMine, StoodCar;
            public bool Stuck;
            public int Reversals;
            public string Case;
            public override string ToString() => FormattableString.Invariant(
                $"{Case}: least gap {Least:0.00} m, player stood {StoodMine:0.0} s, car stood {StoodCar:0.0} s{(Stuck ? ", stuck" : "")}");
        }

        /// <summary>
        /// The player's vehicle, parked at the kerb at P, pulls out after <paramref name="start"/> s along the play session's way (in
        /// over 12 m, then the lane's line); a traffic car comes <paramref name="behind"/> m back at <paramref name="speed"/> m/s (and
        /// a second <paramref name="second"/> m behind that). It is a kinematic bicycle at 60 Hz (gaining 2.5 m/s a second, braking 6), seen
        /// by the kit as OpenCity's runner gives it: its outline, and a wide car's four corners. Stuck: it or a car is not 60 m past P
        /// after 60 s.
        /// </summary>
        static Outcome Run(Vehicle me, double behind, double speed, Quality quality, double start, double second)
        {
            var (traffic, scheduler) = Make(quality);
            var car = traffic.Spawn("lane:street#0", P - behind, new SpawnOptions { Speed = speed });
            if (!double.IsNaN(second)) traffic.Spawn("lane:street#0", P - behind - second, new SpawnOptions { Speed = speed });
            double x = me.Kerb, z = P, yaw = 0, v = 0, yawRate = 0;
            var pilot = new Pilot(me).Point(x, z);
            if (me.Motorcycle) pilot.Point(x - 0.6, z + 1.2).Point(x - 3.2, z + 4.5).Point(x - 4.2, z + 10);
            else pilot.Point(x - 0.3, z + 4).Point(x - 2.2, z + 12);
            for (double s = P + (me.Motorcycle ? 16 : 18); s <= 390; s += 6) pilot.Point(0, s);
            var agent = new SpatialAgent { Id = "player-car", Kind = "player-car", Obstacle = true, Length = me.Length, Width = me.Width };
            var corners = new SpatialAgent[4];
            var outcome = new Outcome { Case = FormattableString.Invariant($"{quality} car {behind} m back at {speed} m/s, player off after {start} s") };
            double movedAt = 0, anchorZ = z, carStoodSince = double.NaN;
            const double dt = 1 / 60.0;
            for (double now = 0; now < 60; now += dt)
            {
                pilot.Look(x, z, yaw, v, yawRate, traffic.Cars);
                double want = now >= start ? pilot.Want : 0;
                double steer = Math.Max(-0.6, Math.Min(0.6, Math.Atan2(2 * me.Wheelbase * Math.Sin(pilot.Error), pilot.LookAhead)));
                v = Math.Max(0, v + Math.Max(-6 * dt, Math.Min(2.5 * dt, want - v)));
                if (want < 0.4 && v < 0.6) v = Math.Max(0, v - 6 * dt);
                yawRate = v * Math.Tan(steer) / me.Wheelbase;
                yaw += yawRate * dt;
                x += Math.Sin(yaw) * v * dt;
                z += Math.Cos(yaw) * v * dt;
                if (z - anchorZ > 1) { anchorZ = z; movedAt = now; }
                outcome.StoodMine = Math.Max(outcome.StoodMine, now - movedAt);
                agent.Pose = new TrafficPose(x, z, yaw);
                agent.Speed = v;
                agent.Stationary = v < 0.3;
                scheduler.Spatial.Set(agent.Id, x, z, agent);
                if (!me.Motorcycle)
                {
                    double sin = Math.Sin(yaw), cos = Math.Cos(yaw), f = me.Length / 2 - 0.35, r = me.Width / 2 - 0.35;
                    for (int i = 0; i < 4; i++)
                    {
                        double cf = i < 2 ? f : -f, cr = i % 2 == 0 ? r : -r;
                        if (corners[i] == null) corners[i] = new SpatialAgent { Id = "player-car:corner" + i, Kind = "player-car-corner", Obstacle = true, Length = 0.4 };
                        corners[i].Pose = new TrafficPose(x + sin * cf + cos * cr, z + cos * cf - sin * cr, yaw);
                        corners[i].Speed = v;
                        corners[i].Stationary = v < 0.3;
                        scheduler.Spatial.Set(corners[i].Id, corners[i].Pose.X, corners[i].Pose.Z, corners[i]);
                    }
                }
                scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = x, ObserverZ = z });
                foreach (var other in traffic.Cars)
                    outcome.Least = Math.Min(outcome.Least, BoxGap(x, z, yaw, me.Length, me.Width, other.Pose.X, other.Pose.Z, other.Pose.Yaw, ProxyLength, ProxyWidth));
                if (car.Speed < 0.1)
                {
                    if (double.IsNaN(carStoodSince)) carStoodSince = now;
                    outcome.StoodCar = Math.Max(outcome.StoodCar, now - carStoodSince);
                }
                else carStoodSince = double.NaN;
                bool past = z > P + 60;
                foreach (var other in traffic.Cars) if (other.S <= P + 60) past = false;
                if (past) break;
            }
            outcome.Stuck = z < P + 60;
            foreach (var other in traffic.Cars) if (other.S < P + 60) outcome.Stuck = true;
            outcome.Reversals = traffic.Reversals;
            traffic.Dispose();
            scheduler.Dispose();
            return outcome;
        }

        static void Sweep(Vehicle me, Quality quality, double second, double[] starts)
        {
            var failed = new List<string>();
            int reversals = 0, runs = 0;
            foreach (double speed in new[] { 0.0, 4, 8, 12 })
                foreach (double behind in new[] { -2.0, 0, 2, 4, 6, 8, 10, 13, 16, 20, 25, 30, 40 })
                    foreach (double start in starts)
                    {
                        var o = Run(me, behind, speed, quality, start, second);
                        runs++;
                        reversals += o.Reversals;
                        if (o.Stuck || o.Least < 0.05 || o.StoodMine > 10 || o.StoodCar > 12) failed.Add(o.ToString());
                    }
            TestContext.Progress.WriteLine(FormattableString.Invariant($"{runs} pull-outs, {failed.Count} failed, {reversals} backed off"));
            Assert.That(failed, Is.Empty, string.Join("\n", failed));
        }

        /// <summary>
        /// A sweep of arrivals (the car from 2 m ahead of the player's vehicle to 40 m back, standing or at up to 12 m/s, the player
        /// off at once or up to 2 s later): no pull-out ends with the two touching (under 0.05 m apart), the player standing over 10 s
        /// or the car over 12 s, or either not getting by.
        /// </summary>
        [TestCase(Quality.High, false)]
        [TestCase(Quality.Minimal, false)]
        [TestCase(Quality.High, true)]
        [TestCase(Quality.Minimal, true)]
        public void NeitherStandsForGoodWhenThePlayerPullsOutAtOnce(Quality quality, bool motorcycle)
        {
            Sweep(motorcycle ? Motorcycle : Hatch, quality, double.NaN, new[] { 0.0, 0.5, 1, 1.5, 2 });
        }

        /// <summary>The same with a second car 7.5 m behind the first: little room to back off into, and still neither is pinned.</summary>
        [TestCase(Quality.High, false)]
        [TestCase(Quality.Minimal, true)]
        public void APairOfCarsLetsThePlayerOutToo(Quality quality, bool motorcycle)
        {
            Sweep(motorcycle ? Motorcycle : Hatch, quality, 7.5, new[] { 0.0, 1, 2 });
        }

        /// <summary>
        /// Pinned: the player's car stands at an angle half out from the kerb, its nose in the car's way and its tail beside the car's
        /// front (as when a car pulled up beside it as it came out). The car, stopped short of the nose, backs off 2.5 m after 3 s and
        /// holds there without touching it; once the player drives off it goes on.
        /// </summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void CarBacksOffFromThePlayersCarPinnedBesideIt(Quality quality)
        {
            var (traffic, scheduler) = Make(quality);
            var car = traffic.Spawn("lane:street#0", 50, new SpawnOptions { Speed = 0 });
            var me = new SpatialAgent
            {
                Id = "player-car", Kind = "player-car", Obstacle = true, Stationary = true, Speed = 0, Length = Hatch.Length, Width = Hatch.Width,
                Pose = new TrafficPose(2.0, 53, -0.45),
            };
            scheduler.Spatial.Set(me.Id, me.Pose.X, me.Pose.Z, me);
            double now = 0, stoodAt = double.NaN, least = double.PositiveInfinity;
            for (; now < 8; now += 0.05)
            {
                scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 0, ObserverZ = 50 });
                least = Math.Min(least, BoxGap(me.Pose.X, me.Pose.Z, me.Pose.Yaw, me.Length, me.Width, car.Pose.X, car.Pose.Z, car.Pose.Yaw, ProxyLength, ProxyWidth));
                if (double.IsNaN(stoodAt) && car.Speed < 0.1 && now > 0.5) stoodAt = car.S;
            }
            Assert.That(traffic.Reversals, Is.EqualTo(1), "it backs off once");
            Assert.That(car.S, Is.LessThan(stoodAt - 2), "and holds where it backed off to");
            Assert.That(least, Is.GreaterThan(0.1), "it never touches the player's car");
            // the player drives off along the lane: the car follows on
            for (double t = 0; t < 12; t += 0.05, now += 0.05)
            {
                double z = 60 + t * 6;
                me.Pose = new TrafficPose(0, z, 0);
                me.Speed = 6;
                me.Stationary = false;
                scheduler.Spatial.Set(me.Id, me.Pose.X, me.Pose.Z, me);
                scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 0, ObserverZ = z });
            }
            Assert.That(car.S, Is.GreaterThan(stoodAt + 20), "it goes on once he has gone");
            traffic.Dispose();
            scheduler.Dispose();
        }

        /// <summary>
        /// The lead: the player's car turns out from the kerb at 3 m/s, its nose's near corner 1.8 m off the lane's line (outside the
        /// car's path) and 12 m ahead of a car at 10 m/s. The car brakes for where the nose will be; for the same car standing there it
        /// keeps its speed.
        /// </summary>
        [TestCase(Quality.High)]
        [TestCase(Quality.Minimal)]
        public void CarBrakesForThePlayersCarPullingOutBeforeItsNoseIsInTheWay(Quality quality)
        {
            double SpeedAfter(double playerSpeed)
            {
                var (traffic, scheduler) = Make(quality);
                var car = traffic.Spawn("lane:street#0", 50, new SpawnOptions { Speed = 10 });
                const double yaw = -0.6;
                double half = Hatch.Length / 2, noseX = 1.8 + Hatch.Width / 2 * Math.Cos(yaw), noseZ = 50 + TrafficModel.CarLength / 2 + 12;
                var me = new SpatialAgent
                {
                    Id = "player-car", Kind = "player-car", Obstacle = true, Stationary = playerSpeed < 0.3, Speed = playerSpeed,
                    Length = Hatch.Length, Width = Hatch.Width, Pose = new TrafficPose(noseX - Math.Sin(yaw) * half, noseZ - Math.Cos(yaw) * half, yaw),
                };
                scheduler.Spatial.Set(me.Id, me.Pose.X, me.Pose.Z, me);
                for (double now = 0; now < 0.5; now += 0.05)
                    scheduler.Tick(now, new SchedulerContext { Active = true, Ambient = false, ObserverX = 0, ObserverZ = 50 });
                double speed = car.Speed;
                traffic.Dispose();
                scheduler.Dispose();
                return speed;
            }
            double standing = SpeedAfter(0), moving = SpeedAfter(3);
            Assert.That(standing, Is.GreaterThan(9.5), "nothing in its way: it keeps its speed");
            Assert.That(moving, Is.LessThan(standing - 1), "it brakes for the nose coming into its way");
        }
    }
}
