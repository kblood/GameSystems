using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GameSystems.HitReact;
using NUnit.Framework;
using K = GameSystems.Melee.MeleeEventKind;

namespace GameSystems.Melee.Tests
{
    public class BrawlTests
    {
        /// <summary>Someone who cannot be felled, in the middle of <paramref name="attackers"/> NPCs.</summary>
        static (Sim sim, Sim.Body me, List<Sim.Body> them) Gang(int attackers, MeleeConfig config, int seed = 1)
        {
            var sim = new Sim(attackers + 1, null, config, seed);
            var me = sim.Add(new FighterSetup { Reactions = new HitReactConfig { DestabilizedAt = 1e9, DownAt = 1e9, DownHits = 1000 } }, 0, 0);
            me.Walks = false;
            var them = new List<Sim.Body>();
            for (int i = 0; i < attackers; i++)
            {
                double a = i * 2 * Math.PI / attackers;
                them.Add(sim.Add(FighterSetup.Civilian(i, BrainProfile.Regular), 5 * Math.Sin(a), 5 * Math.Cos(a)));
                sim.Arena.Engage(them[i].Id, me.Id);
            }
            return (sim, me, them);
        }

        [TestCase(2), TestCase(4), TestCase(6)]
        public void AttackersTakeFairTurnsOneAtATime(int n)
        {
            var (sim, me, them) = Gang(n, new MeleeConfig { MaxNpcFighters = n });
            int most = 0;
            for (int i = 0; i < 60 * 90; i++)
            {
                sim.Frame();
                most = Math.Max(most, them.Count(b => sim.View(b).Move?.Kind == MoveKind.Strike));
            }
            Assert.AreEqual(1, most, "one blow in the air at a time");
            var swings = them.Select(b => sim.Number(K.Swing, b)).ToList();
            TestContext.WriteLine($"{n} attackers, 90 s: swings {string.Join(" ", swings)}, hits {sim.Number(K.Hit)}");
            Assert.Greater(swings.Min(), 90 / (n * 3.0), "nobody is left out");
            Assert.LessOrEqual(swings.Max() - swings.Min(), Math.Max(4, swings.Max() / 4), "and nobody hogs it");
            var hits = sim.Log.Where(e => e.Kind == K.Hit).ToList();
            for (int i = 1; i < hits.Count; i++)
                Assert.Greater(hits[i].Time - hits[i - 1].Time, .45, "time to answer after a hit");
        }

        [Test]
        public void TwoAtOnceWhenAllowed()
        {
            var (sim, _, them) = Gang(5, new MeleeConfig { MaxNpcFighters = 5, AttackersAtOnce = 2 });
            int most = 0;
            for (int i = 0; i < 60 * 60; i++) { sim.Frame(); most = Math.Max(most, them.Count(b => sim.View(b).Move?.Kind == MoveKind.Strike)); }
            Assert.AreEqual(2, most);
        }

        [Test]
        public void TheTierCapsTheFightersAndTheNextOneStepsIn()
        {
            var (sim, _, them) = Gang(4, new MeleeConfig { MaxNpcFighters = MeleeTier.Of("LOW").Fighters });
            sim.Run(5);
            Assert.AreEqual(2, them.Count(b => sim.View(b).Fighting));
            var gone = them.First(b => sim.View(b).Fighting);
            sim.Arena.SetOut(gone.Id, true);
            sim.Run(.2);
            Assert.AreEqual(2, them.Count(b => sim.View(b).Fighting));
            Assert.IsFalse(sim.View(gone).Fighting);
        }

        [Test]
        public void ThoseWaitingStandBackAndApart()
        {
            var (sim, me, them) = Gang(4, new MeleeConfig { MaxNpcFighters = 4 });
            sim.Run(10);
            double closest = double.PositiveInfinity, waiting = 0;
            int samples = 0;
            for (int f = 0; f < 60 * 30; f++)
            {
                sim.Frame();
                foreach (var a in them)
                {
                    if (!sim.View(a).HasTurn) { waiting += Math.Sqrt(a.X * a.X + a.Z * a.Z); samples++; }
                    foreach (var b in them) if (a != b) closest = Math.Min(closest, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z)));
                }
            }
            TestContext.WriteLine($"waiting at {waiting / samples:F2} m on average, closest two {closest:F2} m");
            Assert.That(waiting / samples, Is.InRange(1.4, 2.4));
            Assert.Greater(closest, .3);
        }

        [Test]
        public void FightsEndByTimeDistanceAndRemoval()
        {
            var (sim, me, them) = Gang(3, new MeleeConfig());
            foreach (var b in them) b.Walks = false;
            sim.Arena.Disengage(them[0].Id);
            sim.Arena.Engage(them[0].Id, me.Id, 1);
            sim.Run(1.2);
            Assert.IsFalse(sim.View(them[0]).Engaged);
            them[1].X = 40;
            sim.Run(.2);
            Assert.IsFalse(sim.View(them[1]).Engaged);
            Assert.IsTrue(sim.View(them[2]).Engaged);
            sim.Arena.Remove(me.Id);
            sim.Run(.2);
            Assert.IsFalse(sim.View(them[2]).Engaged);
            Assert.AreEqual(4, sim.Number(K.Disengaged));
        }

        [TestCase(30), TestCase(90), TestCase(180)]
        public void AScriptedFightIsTheSameAtAnyFrameRate(int hz)
        {
            string Play(int rate)
            {
                var sim = new Sim();
                var me = sim.Add(FighterSetup.Player(), 0, 0);
                var them = sim.Add(FighterSetup.Civilian(1), 0, 1, Math.PI);
                me.Walks = them.Walks = false;
                for (int f = 0; f < rate * 8; f++)
                {
                    // presses fall on tenths of a second, which every rate here hits
                    if (f % (rate / 10) == 0 && f / (rate / 10) % 7 == 0) sim.Arena.Press(me.Id, f / (rate / 10) % 3 == 0 ? MeleeInput.Heavy : MeleeInput.Light);
                    sim.Frame(1.0 / rate);
                }
                return string.Join("\n", sim.Log.Select(e => $"{e.Kind} {e.Time:F6} {e.Move} {e.Damage:R}"));
            }
            var want = Play(60);
            Assert.That(want, Does.Contain("KnockedDown"));
            Assert.AreEqual(want, Play(hz));
        }

        static Sim Crowd(int fighters, int bystanders, int seed)
        {
            var sim = new Sim(fighters + bystanders, new Wall(), new MeleeConfig { MaxNpcFighters = fighters }, seed);
            var bodies = new List<Sim.Body>();
            // threes: two on one, who hits back
            for (int i = 0; i < fighters; i++) bodies.Add(sim.Add(FighterSetup.Civilian(i, BrainProfile.Regular), i / 3 % 20 * 6 + i % 3, i / 3 / 20 * 6 + i % 2));
            for (int i = 0; i < bystanders; i++) sim.Add(FighterSetup.Civilian(i), i % 40 * 3, -4 - i / 40);
            for (int i = 0; i < fighters; i++) sim.Arena.Engage(bodies[i].Id, bodies[i % 3 == 0 ? Math.Min(i + 1, fighters - 1) : i / 3 * 3].Id);
            return sim;
        }

        [Test]
        public void TheSameSeedGivesTheSameBrawl()
        {
            string Play(int seed)
            {
                var sim = Crowd(60, 20, seed);
                sim.Run(10);
                return string.Join("\n", sim.Log.Select(e => $"{e.Kind} {e.Time:R} {e.Source} {e.Target} {e.Damage:R} {e.X:R}"));
            }
            string a = Play(3);
            Assert.Greater(a.Length, 1000);
            Assert.AreEqual(a, Play(3));
            Assert.AreNotEqual(a, Play(4));
        }

        /// <summary>200 people fighting at once and 200 looking on: far past what a game shows. The bound is loose, for a loaded machine;
        /// the printed number is the best of several stretches.</summary>
        [Test]
        public void ManyFightersCostLittleAndAllocateNothing()
        {
            var sim = Crowd(200, 200, 7);
            sim.Run(3); // warm up, everyone in range
            Assert.Greater(sim.Number(K.Hit), 50);
            sim.Keep = false;
            sim.Log.Clear();
            var bodies = sim.Bodies;
            var clock = new Stopwatch();
            double best = double.PositiveInfinity, total = 0;
            const int Stretches = 10, Frames = 60;
            long allocated = 0;
            int swings = 0;
            for (int k = 0; k < Stretches; k++)
            {
                double ticks = 0;
                for (int f = 0; f < Frames; f++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    sim.Frame();
                    allocated += GC.GetAllocatedBytesForCurrentThread() - before;
                    // the sim alone, on the places the last frame left
                    clock.Restart();
                    sim.Arena.Tick(1.0 / 60);
                    clock.Stop();
                    ticks += clock.Elapsed.TotalMilliseconds;
                    for (int i = 0; i < sim.Arena.EventCount; i++) if (sim.Arena.Event(i).Kind == K.Swing) swings++;
                }
                best = Math.Min(best, ticks / Frames);
                total += ticks;
            }
            TestContext.WriteLine($"200 fighting + 200 idle: {best:F3} ms a 60 Hz tick at best, {total / Stretches / Frames:F3} ms on average, {swings} swings, {allocated} bytes allocated in frames");
            Assert.AreEqual(0, allocated);
            Assert.Greater(swings, 50);
            Assert.Less(best, 4);
            Assert.AreEqual(400, bodies.Count);
        }

        [Test]
        public void AHighTierFightInACrowdIsNearlyFree()
        {
            var (sim, me, them) = Gang(4, new MeleeConfig { MaxNpcFighters = 4 });
            sim.Run(5);
            sim.Keep = false;
            var clock = new Stopwatch();
            double best = double.PositiveInfinity;
            for (int k = 0; k < 10; k++)
            {
                clock.Restart();
                for (int f = 0; f < 60; f++) sim.Arena.Tick(1.0 / 60);
                best = Math.Min(best, clock.Elapsed.TotalMilliseconds / 60);
            }
            TestContext.WriteLine($"4 on 1: {best * 1000:F1} us a tick");
            Assert.Less(best, .5);
        }
    }
}
