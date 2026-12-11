using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>
    /// What the goldens do not cover: the C#-only options (refill rate, spawn clearance, seeding on a tier change, conversations),
    /// the obstacle field, and the invariants the game relies on at full Unity scale (every walker inside its walk strip, never
    /// inside a solid, the crowd's CPU time).
    /// </summary>
    public class CrowdBehaviourTests
    {
        private static WalkGraph Graph => Golden.Graph("units.json");

        /// <summary>The scenario golden's posts (on and beside walk lines) plus a shelter-like box on every 13th walk line.</summary>
        private static ObstacleField Solids()
        {
            var field = new ObstacleField();
            foreach (var post in Golden.Load("scenario.json").P("runs")[0].P("posts").EnumerateArray())
                field.AddCircle(post[0].GetDouble(), post[1].GetDouble(), post[2].GetDouble(), -10, 10, "post");
            for (int i = 5; i < Graph.Walks.Count; i += 13)
            {
                var e = Graph.Walks[i];
                if (e.Length < 12) continue;
                double ux = (e.To.X - e.From.X) / e.Length, uz = (e.To.Z - e.From.Z) / e.Length;
                // 3 m long, 1.2 m deep, its near face 0.35 m off the line: half the strip stays open.
                double cx = e.From.X + ux * e.Length * 0.5 - uz * 0.95, cz = e.From.Z + uz * e.Length * 0.5 + ux * 0.95;
                field.AddBox(cx, cz, 1.2, 3, Math.Atan2(ux, uz), -10, 10, "shelter");
            }
            return field;
        }

        private static CrowdSim Crowd(double people, double near, double far, double hz, int refill = 1, ObstacleField solids = null, int conversations = 0,
            List<PlazaSpot> spots = null, double ox = 120, double oz = 120, int slots = 0)
        {
            var options = new CrowdOptions
            {
                Seed = 1704, Ambient = Math.Max(Math.Max(60, slots), (int)people), OriginX = ox, OriginZ = oz, Districts = Golden.Districts("units.json"),
                Obstacles = solids, RefillPerTick = refill, Conversations = conversations, PlazaSpots = spots ?? new List<PlazaSpot>(),
                Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
            };
            if (solids != null) options.SpawnClear = (x, y, z) => !solids.Inside(x, y + 0.65, z, -0.3, out _);
            var sim = new CrowdSim(Graph, options);
            sim.SetQuality(new CrowdQuality("TEST", people, near, far, hz));
            return sim;
        }

        [Test]
        public void ObstacleFieldHitsCirclesAndTurnedBoxesAtTheirHeight()
        {
            var field = new ObstacleField();
            field.AddCircle(0, 0, 0.5, 0, 2, "post");
            field.AddBox(10, 0, 1, 4, Math.PI / 2, 0, 3, "shelter");
            Assert.That(field.Hit(-1, 0.8, 0.2, 1, 0.8, 0.2, out string tag), Is.True);
            Assert.That(tag, Is.EqualTo("post"));
            Assert.That(field.Blocked(-1, 0.8, 0.6, 1, 0.8, 0.6), Is.False, "beside the post");
            Assert.That(field.Blocked(-1, 2.5, 0.2, 1, 2.5, 0.2), Is.False, "above the post");
            Assert.That(field.Blocked(0.1, 0.8, 0.1, 0.2, 0.8, 0.1), Is.True, "starting inside");
            // yaw pi/2 turns the 1 m (local x) by 4 m (local z) box to 4 m along x by 1 m along z.
            Assert.That(field.Hit(10, 1, -2, 10, 1, 2, out tag), Is.True);
            Assert.That(tag, Is.EqualTo("shelter"));
            Assert.That(field.Blocked(11.8, 1, -2, 11.8, 1, 2), Is.True, "inside the long side");
            Assert.That(field.Blocked(12.2, 1, -2, 12.2, 1, 2), Is.False, "past the long side");
            Assert.That(field.Blocked(8, 1, 0.7, 12, 1, 0.7), Is.False, "past the short side");
            Assert.That(field.Inside(11.5, 1, 0.2, 0, out tag) && tag == "shelter", Is.True);
            Assert.That(field.Inside(11.5, 1, 0.2, 0.4, out _), Is.False, "within the margin of the face");
            Assert.That(field.Inside(0.55, 1, 0, -0.1, out _), Is.True, "an inflated post");
        }

        [Test]
        public void SpawnClearKeepsNewPeopleOutOfSolids()
        {
            var solids = Solids();
            var sim = Crowd(300, 30, 170, 24, refill: 4, solids: solids);
            int spawned = 0;
            sim.Recycled += actor =>
            {
                spawned++;
                Assert.That(solids.Inside(actor.X, actor.Y + 0.65, actor.Z, -0.3, out string tag), Is.False, $"{actor} spawned in a {tag}");
            };
            for (int frame = 0; frame <= 60 * 30; frame++) sim.Tick(frame / 60.0, 120 + frame / 60.0 * 4, Graph.Curb, 120, true);
            Assert.That(spawned, Is.GreaterThan(150));
        }

        /// <summary>
        /// The Unity HIGH tier (SLICE_PLAN 3.1: 60 near + 300 mid + 1500 far = 1860 visible walkers) on the real-profile graph with
        /// posts and shelters, the observer walking then driving through downtown: every walker stays inside its link's walk strip
        /// (so never on the road outside a crossing), never inside a solid, and the whole crowd's step costs under 3 ms a frame.
        /// </summary>
        [Test]
        public void UnityHighCrowdStaysOnItsStripsOutOfSolidsAndInBudget()
        {
            var solids = Solids();
            var sim = Crowd(1860, 60, 330, 24, refill: 24, solids: solids);
            sim.Options.StaggerMoves = true;
            var times = new List<double>();
            int checks = 0, strip = 0, inside = 0, maxVisible = 0, minVisibleLate = int.MaxValue;
            var failures = new List<string>();
            var clock = new Stopwatch();
            const int Frames = 60 * 150;
            for (int frame = 0; frame <= Frames; frame++)
            {
                double now = frame / 60.0;
                // 60 s on foot along downtown's main street, then 60 s at 12 m/s across downtown into midrise, then 30 s standing.
                double ox = now < 60 ? 60 + now * 1.4 : now < 120 ? 144 + (now - 60) * 6 : 504;
                double oz = now < 60 ? 120 : now < 120 ? 120 + (now - 60) * 2 : 240;
                clock.Restart();
                sim.Tick(now, ox, Graph.Curb, oz, true);
                clock.Stop();
                if (frame > 120) times.Add(clock.Elapsed.TotalMilliseconds);
                maxVisible = Math.Max(maxVisible, sim.Visible.Count);
                if (now > 20 && now < 60) minVisibleLate = Math.Min(minVisibleLate, sim.Visible.Count);
                if (frame % 15 != 0) continue;
                foreach (var a in sim.Ambient)
                {
                    if (a.Expired || a.HasEntry) continue;
                    checks++;
                    var e = a.Edge;
                    double ux = (e.To.X - e.From.X) / e.Length, uz = (e.To.Z - e.From.Z) / e.Length;
                    double x = a.X - e.From.X, z = a.Z - e.From.Z;
                    double along = x * ux + z * uz, lateral = Math.Abs(z * ux - x * uz);
                    if (lateral > e.Width + 1e-9 || along < -1e-9 || along > e.Length + 1e-9)
                    {
                        strip++;
                        if (failures.Count < 10) failures.Add($"{now:F2}s {a} off {e} (along {along:F3} of {e.Length:F2}, lateral {lateral:F3} > {e.Width:F2})");
                    }
                    if (solids.Inside(a.X, a.Y + 0.65, a.Z, 0, out string tag))
                    {
                        inside++;
                        if (failures.Count < 10) failures.Add($"{now:F2}s {a} inside a {tag}");
                    }
                }
            }
            times.Sort();
            double mean = times.Average(), p99 = times[(int)(times.Count * 0.99)];
            TestContext.Progress.WriteLine($"HIGH 1860: visible max {maxVisible}, min on foot {minVisibleLate}; tick mean {mean:F3} ms, p99 {p99:F3} ms; " +
                $"{sim.Stats.Recycled} recycled, {sim.Stats.Crossings} crossings, {sim.Stats.StallEvents} stalls, {sim.Stats.Moves} moves; {checks} strip checks");
            Assert.That(failures, Is.Empty, $"{strip} off-strip, {inside} inside solids");
            Assert.That(maxVisible, Is.GreaterThanOrEqualTo(1860 * 0.9), "visible walkers");
            Assert.That(mean, Is.LessThan(3), "mean crowd tick, ms");
        }

        /// <summary>
        /// Bodies (<see cref="BodyOptions"/>) on the Unity HIGH tier with posts and shelters, a player walking through the crowd as
        /// a body (<see cref="Bodies.ClipPlayer"/>): no two capsules overlap (walker and walker, walker and player, walker and
        /// solid), every walker on its strip (its portal included) or walking onto it, and the step within budget.
        /// </summary>
        [Test]
        public void BodiesKeepWalkersApartFromEachOtherThePlayerAndSolids()
        {
            var solids = Solids();
            var options = new CrowdOptions
            {
                Seed = 1704, Ambient = 1860, OriginX = 120, OriginZ = 120, Districts = Golden.Districts("units.json"), Obstacles = solids,
                RefillPerTick = 24, StaggerMoves = true, PlazaSpots = new List<PlazaSpot>(), Bodies = new BodyOptions(),
                Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
                SpawnClear = (x, y, z) => !solids.Inside(x, y + 0.65, z, -0.3, out _),
            };
            var sim = new CrowdSim(Graph, options);
            sim.SetQuality(new CrowdQuality("TEST", 1860, 60, 330, 24));
            var audit = new BodyAudit();
            var failures = new List<string>();
            var walkers = new List<CrowdActor>();
            var clock = new Stopwatch();
            var times = new List<double>();
            int strip = 0, steps = 0, reversals = 0;
            // Each walker's last position and step: a near walker's steps must not flip back and forth (steering jitter).
            var last = new Dictionary<CrowdActor, (int gen, double x, double z, double dx, double dz)>();
            // The player walks the sidewalk at z 117.4 (x 50.85 to 121.55) against and with its walkers.
            const double Line = 117.4;
            double px = 60, pz = Line, portal = sim.Body.Options.Portal;
            for (int frame = 0; frame <= 60 * 60; frame++)
            {
                double now = frame / 60.0, ox = 60 + now * 1.4, oz = 120;
                double dx = ox - px, dz = Line - pz;
                sim.Body.ClipPlayer(px, pz, ref dx, ref dz);
                px += dx; pz += dz;
                if (WalkGraph.Flat(px, pz, ox, Line) > 3) { px = ox; pz = Line; }
                sim.SetPlayer(true, px, pz, 1.4, 0);
                clock.Restart();
                sim.Tick(now, ox, Graph.Curb, oz, true);
                clock.Stop();
                if (frame > 120) times.Add(clock.Elapsed.TotalMilliseconds);
                foreach (var a in sim.Simulated)
                {
                    if (a.Reserved || WalkGraph.Flat(a.X, a.Z, ox, oz) > 60) continue;
                    if (!last.TryGetValue(a, out var l) || l.gen != a.Generation) { last[a] = (a.Generation, a.X, a.Z, 0, 0); continue; }
                    double sx = a.X - l.x, sz = a.Z - l.z, s1 = Math.Sqrt(sx * sx + sz * sz), s0 = Math.Sqrt(l.dx * l.dx + l.dz * l.dz);
                    if (s1 < 1e-4) continue;
                    if (s0 > 0.015 && s1 > 0.015 && frame > 600)
                    {
                        steps++;
                        if ((l.dx * sx + l.dz * sz) / (s0 * s1) < -0.5) reversals++;
                    }
                    last[a] = (a.Generation, a.X, a.Z, sx, sz);
                }
                if (frame % 15 != 0) continue;
                walkers.Clear();
                walkers.AddRange(sim.Simulated.Where(a => !a.Reserved));
                audit.Add(Bodies.Audit(walkers, sim.Neighbours, solids, sim.Body.Options.Radius - 0.03, 0.5, true, px, pz, sim.Body.Options.PlayerRadius, failures, 10));
                foreach (var a in sim.Ambient)
                {
                    if (a.Expired || a.HasEntry || a.HasSpot) continue;
                    var e = a.Edge;
                    double ux = (e.To.X - e.From.X) / e.Length, uz = (e.To.Z - e.From.Z) / e.Length;
                    double x = a.X - e.From.X, z = a.Z - e.From.Z;
                    double along = x * ux + z * uz, lateral = Math.Abs(z * ux - x * uz);
                    if (lateral > Math.Max(e.Width, portal) + 1e-6 || along < -portal - 1e-6 || along > e.Length + portal + 1e-6)
                    {
                        strip++;
                        if (failures.Count < 10) failures.Add($"{now:F2}s {a} off {e} (along {along:F3} of {e.Length:F2}, lateral {lateral:F3})");
                    }
                }
            }
            times.Sort();
            double mean = times.Average();
            TestContext.Progress.WriteLine($"HIGH 1860 with bodies: tick mean {mean:F3} ms, p99 {times[(int)(times.Count * 0.99)]:F3} ms; {sim.Stats.Crossings} crossings, " +
                $"{sim.Stats.StallEvents} stalls, {sim.Stats.TurnBacks} turned back; {audit}; near steps {steps}, reversed {reversals} ({100.0 * reversals / Math.Max(1, steps):F2}%)");
            Assert.That(failures, Is.Empty, $"{strip} off-strip; {audit}");
            Assert.That(audit.WalkerOverlaps + audit.PlayerOverlaps + audit.SolidOverlaps, Is.Zero, audit.ToString());
            Assert.That(audit.Walkers, Is.GreaterThan(1860 * 200));
            Assert.That(mean, Is.LessThan(3), "mean crowd tick, ms");
            Assert.That(steps, Is.GreaterThan(10000));
            Assert.That(reversals, Is.LessThan(steps / 100), "near walkers' steps turned back (over 120 deg) from one tick to the next");
        }

        private sealed class RedLights : ICrossingGate
        {
            public bool CanCross(string crossing, bool jaywalk) => false;
        }

        /// <summary>
        /// Every light red, so people queue in rows at each crossing's mouth; the player then walks straight into the busiest
        /// queue, as a player heading for the crossing does. The walkers it presses on give way (straight back, or to the side
        /// when the kerb or their neighbours are behind them, squeezing past those if they must): the player is never held, and
        /// no capsules meet. Before crowd 0.3.8 a shove went only straight back, and the player stood held at the queue.
        /// </summary>
        [Test]
        public void ThePlayerWalksThroughAQueueAtACrossing()
        {
            var solids = Solids();
            var options = new CrowdOptions
            {
                Seed = 1704, Ambient = 1860, OriginX = 120, OriginZ = 120, Districts = Golden.Districts("units.json"), Obstacles = solids,
                RefillPerTick = 24, StaggerMoves = true, PlazaSpots = new List<PlazaSpot>(), Bodies = new BodyOptions(), Crossings = new RedLights(),
                Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
                SpawnClear = (x, y, z) => !solids.Inside(x, y + 0.65, z, -0.3, out _),
            };
            var sim = new CrowdSim(Graph, options);
            sim.SetQuality(new CrowdQuality("TEST", 1860, 60, 330, 24));
            const double Dt = 1 / 60.0;
            double now = 0;
            for (; now < 150; now += Dt) sim.Tick(now, 120, Graph.Curb, 120, true);
            // The crossing mouth with the most people within 2.5 m of it.
            WalkLink best = null;
            int queued = 0;
            foreach (var link in Graph.Edges)
            {
                if (!link.IsCrossing || WalkGraph.Flat(link.From.X, link.From.Z, 120, 120) > 80) continue;
                int n = sim.Simulated.Count(a => !a.Reserved && WalkGraph.Flat(a.X, a.Z, link.From.X, link.From.Z) < 2.5);
                if (n > queued) { queued = n; best = link; }
            }
            Assert.That(best, Is.Not.Null);
            Assert.That(queued, Is.GreaterThanOrEqualTo(4), "people queued at the busiest crossing (within 2.5 m of its mouth)");
            // From 5 m back along the crossing's line to its deepest wait row (1.7 m in), at a walk.
            double ux = (best.To.X - best.From.X) / best.Length, uz = (best.To.Z - best.From.Z) / best.Length;
            double px = best.From.X - ux * 5, pz = best.From.Z - uz * 5, tx = best.From.X + ux * 1.7, tz = best.From.Z + uz * 1.7;
            var audit = new BodyAudit();
            var walkers = new List<CrowdActor>();
            double held = 0, longest = 0, reached = double.PositiveInfinity, start = now;
            for (; now < start + 20; now += Dt)
            {
                double ex = tx - px, ez = tz - pz, left = Math.Sqrt(ex * ex + ez * ez);
                if (left < 0.1) { reached = now - start; break; }
                double v = Math.Min(1.4, left / Dt), dx = ex / left * v * Dt, dz = ez / left * v * Dt;
                sim.Body.ClipPlayer(px, pz, ref dx, ref dz);
                double got = Math.Sqrt(dx * dx + dz * dz);
                held = got < 0.2 * v * Dt ? held + Dt : 0;
                longest = Math.Max(longest, held);
                px += dx; pz += dz;
                sim.SetPlayer(true, px, pz, ex / left * 1.4, ez / left * 1.4);
                sim.Tick(now, 120, Graph.Curb, 120, true);
                walkers.Clear();
                walkers.AddRange(sim.Simulated.Where(a => !a.Reserved && WalkGraph.Flat(a.X, a.Z, px, pz) < 6));
                audit.Add(Bodies.Audit(walkers, sim.Neighbours, solids, sim.Body.Options.Radius - 0.03, 0.5, true, px, pz, sim.Body.Options.PlayerRadius));
            }
            TestContext.Progress.WriteLine($"queue of {queued} at {best}: reached its deepest row in {reached:F2} s (5 m + 1.7 m at 1.4 m/s: 4.8 s), " +
                $"longest hold {longest:F2} s; {audit}");
            Assert.That(audit.WalkerOverlaps + audit.PlayerOverlaps, Is.Zero, audit.ToString());
            Assert.That(reached, Is.LessThan(9), "seconds to walk through the queue");
            Assert.That(longest, Is.LessThan(1.5), "the longest the player stood held");
        }

        /// <summary>
        /// The player walks a busy sidewalk at a brisk 1.95 m/s with the crowd ticking at 8 Hz (the MINIMAL tier), with and
        /// against its walkers, both ways. Walkers in its path step aside (Bodies.YieldToPlayer) and one it presses on is pushed
        /// as far as the player comes on in a tick: the player is never held long, no capsules meet, and the pass that parts
        /// capsules found too close after a tick (Bodies.Untangle) finds none. Before crowd 0.3.11 a walker was only shoved to
        /// the player's gap, a centimetre a tick, and the OpenCity MINIMAL route stood held behind one for 4 s.
        /// </summary>
        [Test]
        public void ThePlayerWalksABusySidewalkAtALowTickRateWithoutBeingHeld()
        {
            var solids = Solids();
            var options = new CrowdOptions
            {
                Seed = 1704, Ambient = 1860, OriginX = 120, OriginZ = 120, Districts = Golden.Districts("units.json"), Obstacles = solids,
                RefillPerTick = 24, StaggerMoves = true, PlazaSpots = new List<PlazaSpot>(), Bodies = new BodyOptions(),
                Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
                SpawnClear = (x, y, z) => !solids.Inside(x, y + 0.65, z, -0.3, out _),
            };
            var sim = new CrowdSim(Graph, options);
            sim.SetQuality(new CrowdQuality("TEST", 1860, 30, 150, 8));
            const double Dt = 1 / 60.0, Line = 117.4, Speed = 1.95;
            double now = 0;
            for (; now < 60; now += Dt) sim.Tick(now, 86, Graph.Curb, 120, true);
            var audit = new BodyAudit();
            var walkers = new List<CrowdActor>();
            double px = 52, pz = Line, held = 0, longest = 0, walked = 0;
            for (int leg = 0; leg < 4; leg++)
            {
                double tx = leg % 2 == 0 ? 120 : 52;
                for (double end = now + 60; now < end; now += Dt)
                {
                    double ex = tx - px, ez = Line - pz, left = Math.Sqrt(ex * ex + ez * ez);
                    if (left < 0.2) break;
                    double v = Math.Min(Speed, left / Dt), dx = ex / left * v * Dt, dz = ez / left * v * Dt;
                    sim.Body.ClipPlayer(px, pz, ref dx, ref dz);
                    double got = Math.Sqrt(dx * dx + dz * dz);
                    // Held: under a fifth of the walk's pace (sliding round someone at an angle is not held).
                    held = got < 0.2 * v * Dt ? held + Dt : 0;
                    longest = Math.Max(longest, held);
                    walked += got;
                    px += dx; pz += dz;
                    sim.SetPlayer(true, px, pz, ex / left * Speed, ez / left * Speed);
                    sim.Tick(now, px, Graph.Curb, pz, true);
                    walkers.Clear();
                    walkers.AddRange(sim.Simulated.Where(a => !a.Reserved && WalkGraph.Flat(a.X, a.Z, px, pz) < 8));
                    audit.Add(Bodies.Audit(walkers, sim.Neighbours, solids, sim.Body.Options.Radius - 0.03, 0.5, true, px, pz, sim.Body.Options.PlayerRadius));
                }
            }
            TestContext.Progress.WriteLine($"8 Hz sidewalk at {Speed} m/s: walked {walked:F1} m, longest hold {longest:F2} s, {sim.Stats.PlayerYields} yields, " +
                $"{sim.Stats.Untangled} untangled; {audit}");
            Assert.That(audit.WalkerOverlaps + audit.PlayerOverlaps, Is.Zero, audit.ToString());
            Assert.That(longest, Is.LessThan(1.0), "the longest the player stood held");
            Assert.That(walked, Is.GreaterThan(4 * 60), "metres walked");
            Assert.That(sim.Stats.PlayerYields, Is.GreaterThan(0));
        }

        [Test]
        public void TheGlideKeepsAWalkersSpeedWhenFramesAreLongerThanItsTick()
        {
            // A host at 53 fps over a 24 Hz walk, drawing as a host does: each frame from the samples the last tick left, then
            // the next tick. With SmoothGlide a steady near walker's glide keeps its walking speed. The browser's timing moves
            // it 57, 75 or 94 ms apart and glides each move in 42 ms, at up to twice its speed, then holds it still.
            (int frames, int frozen, int burst) Glide(bool smooth)
            {
                var options = new CrowdOptions
                {
                    Seed = 1704, Ambient = 300, OriginX = 120, OriginZ = 120, Districts = Golden.Districts("units.json"), RefillPerTick = 24,
                    PlazaSpots = new List<PlazaSpot>(), SmoothGlide = smooth, Eligible = (x, y, z) => Math.Abs(x) < 520 && Math.Abs(z) < 520,
                };
                var sim = new CrowdSim(Graph, options);
                sim.SetQuality(new CrowdQuality("TEST", 300, 60, 170, 24));
                const double Dt = 1 / 53.0;
                double now = 0;
                for (; now < 20; now += Dt) sim.Tick(now, 120, Graph.Curb, 120, true);
                var last = new Dictionary<CrowdActor, (double x, double z, int generation)>();
                int n = 0, still = 0, fast = 0;
                for (double end = now + 10; now < end; now += Dt)
                {
                    foreach (var a in sim.Simulated)
                    {
                        bool steady = a.HasSample && !a.HiddenSimulated && a.Fixture == null && a.GroundSpeed > 0.8 &&
                                      WalkGraph.Flat(a.X, a.Z, 120, 120) < 50;
                        if (!steady) { last.Remove(a); continue; }
                        double t = a.SampleDuration > 0 ? Math.Min(1, Math.Max(0, (now - a.SampleStart) / a.SampleDuration)) : 1;
                        double x = a.SampleX + (a.X - a.SampleX) * t, z = a.SampleZ + (a.Z - a.SampleZ) * t;
                        if (last.TryGetValue(a, out var was) && was.generation == a.Generation)
                        {
                            double v = Math.Sqrt((x - was.x) * (x - was.x) + (z - was.z) * (z - was.z)) / Dt;
                            n++;
                            if (v < 0.5 * a.GroundSpeed) still++;
                            else if (v > 1.25 * a.GroundSpeed) fast++;
                        }
                        last[a] = (x, z, a.Generation);
                    }
                    sim.Tick(now, 120, Graph.Curb, 120, true);
                }
                TestContext.Progress.WriteLine($"SmoothGlide {smooth}: {n} walker frames, {still} stood still, {fast} ran over 1.25 times the walk");
                return (n, still, fast);
            }
            var browser = Glide(false);
            var (frames, frozen, burst) = Glide(true);
            Assert.That(browser.frozen + browser.burst, Is.GreaterThan(frames / 10), "the browser's timing at 53 fps (what SmoothGlide is for)");
            Assert.That(frames, Is.GreaterThan(1000));
            Assert.That((double)frozen / frames, Is.LessThan(0.03), "frames a steady walker's glide stood still");
            Assert.That((double)burst / frames, Is.LessThan(0.03), "frames a steady walker's glide ran ahead");
        }

        [Test]
        public void MoreRefillKeepsAMovingObserversCrowdFuller()
        {
            double Mean(int refill)
            {
                var sim = Crowd(300, 30, 170, 24, refill: refill);
                double sum = 0;
                int n = 0;
                for (int frame = 0; frame <= 60 * 90; frame++)
                {
                    double now = frame / 60.0;
                    sim.Tick(now, -300 + now * 8, Graph.Curb, 120, true);
                    if (now > 30) { sum += sim.Visible.Count; n++; }
                }
                return sum / n;
            }
            double one = Mean(1), many = Mean(12);
            TestContext.Progress.WriteLine($"mean visible at 8 m/s: refill 1 {one:F1}, refill 12 {many:F1}");
            Assert.That(many, Is.GreaterThan(one * 1.15));
        }

        [Test]
        public void TierChangeSeedsOnlyWhenAsked()
        {
            foreach (bool seed in new[] { false, true })
            {
                var sim = Crowd(40, 18, 106, 16, slots: 200);
                sim.Options.SeedOnTierChange = seed;
                for (int frame = 0; frame < 60; frame++) sim.Tick(frame / 60.0, 120, Graph.Curb, 120, true);
                int before = sim.Live;
                sim.SetQuality(new CrowdQuality("MORE", 200, 30, 170, 24));
                sim.Tick(1, 120, Graph.Curb, 120, true);
                TestContext.Progress.WriteLine($"seed on tier change {seed}: {before} -> {sim.Live}");
                if (seed) Assert.That(sim.Live, Is.GreaterThan(150));
                else Assert.That(sim.Live, Is.LessThanOrEqualTo(before + 1));
            }
        }

        [Test]
        public void TeleportReseedsOnlyWhenAsked()
        {
            foreach (double jump in new[] { 0.0, 60.0 })
            {
                var sim = Crowd(300, 30, 170, 24, refill: 12);
                sim.Options.ReseedJump = jump;
                int frame = 0;
                // Driving at 40 m/s is no teleport.
                for (; frame < 60 * 5; frame++) sim.Tick(frame / 60.0, 120 - frame / 60.0 * 40, Graph.Curb, 120, true);
                Assert.That(sim.Stats.Reseeds, Is.Zero, "reseeds while driving");
                double x = 120 - frame / 60.0 * 40;
                int before = sim.Visible.Count;
                // To the far side of the graph (beyond far), then a quarter of a second there.
                for (int end = frame + 15; frame < end; frame++) sim.Tick(frame / 60.0, 420, Graph.Curb, 120, true);
                int after = sim.Visible.Count, cap = sim.PeopleCap;
                int left = sim.Ambient.Count(a => !a.Expired && WalkGraph.Flat(a.X, a.Z, 420, 120) >= 170), pinned = sim.Ambient.Count(a => !a.Expired && a.OnCrossing);
                TestContext.Progress.WriteLine($"reseed jump {jump}: {before} drawn before the teleport, {after} of {cap} a quarter second after, {sim.Stats.Reseeds} reseeds; live {sim.Live}, left behind {left}, on crossings {pinned}, seeded {sim.Stats.Seeded}");
                Assert.That(420 - x, Is.GreaterThan(170 + 60), "the teleport leaves far");
                if (jump > 0)
                {
                    Assert.That(sim.Stats.Reseeds, Is.EqualTo(1));
                    Assert.That(after, Is.GreaterThanOrEqualTo(cap * 0.95));
                }
                else
                {
                    Assert.That(sim.Stats.Reseeds, Is.Zero);
                    Assert.That(after, Is.LessThan(cap * 0.5));
                }
            }
        }

        [Test]
        public void ConversationsHoldTwoWalkersFacingEachOther()
        {
            var spots = new List<PlazaSpot> { new PlazaSpot(124, 117.6, "talk", Math.PI / 2), new PlazaSpot(125.2, 117.6, "talk", -Math.PI / 2) };
            var sim = Crowd(56, 24, 130, 24, conversations: 2, spots: spots);
            int seen = 0, ended = 0;
            var talks = new HashSet<Conversation>();
            for (int frame = 0; frame <= 60 * 120; frame++)
            {
                double now = frame / 60.0;
                sim.Tick(now, 120, Graph.Curb, 120, true);
                Assert.That(sim.Talks.Count, Is.LessThanOrEqualTo(2));
                foreach (var talk in sim.Talks)
                {
                    talks.Add(talk);
                    seen++;
                    Assert.That(talk.A.Conversation, Is.SameAs(talk));
                    Assert.That(talk.B.Conversation, Is.SameAs(talk));
                    Assert.That(WalkGraph.Flat(talk.A.X, talk.A.Z, talk.B.X, talk.B.Z), Is.LessThanOrEqualTo(4));
                    if (now - talk.Started > 0.5) Assert.That(talk.A.Mode, Is.EqualTo("talk"), $"{talk.A} at {now:F2}");
                }
                foreach (var talk in talks) if (talk.Done && talk.A.Conversation != talk && talk.B.Conversation != talk) ended++;
            }
            TestContext.Progress.WriteLine($"conversations: {sim.Stats.Conversations} started, {talks.Count} seen, {talks.Count(t => t.Done)} done");
            Assert.That(sim.Stats.Conversations, Is.GreaterThanOrEqualTo(2));
            Assert.That(talks.Count(t => t.Done), Is.GreaterThanOrEqualTo(1));
            Assert.That(seen, Is.GreaterThan(0));
        }
    }
}
