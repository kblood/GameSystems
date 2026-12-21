using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Melee.Tests
{
    /// <summary>The port against the browser kit (Goldens/generate.mjs).</summary>
    public class GoldenTests
    {
        static readonly JsonElement Golden = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Goldens/melee.json"))).RootElement;

        static MeleeMove MoveOf(string id) => new[] { MoveSet.Jab, MoveSet.Cross, MoveSet.Hook, MoveSet.Kick, MoveSet.Whip, MoveSet.GroundTakedown, MoveSet.Sidestep }
            .Single(m => m.Id == id);

        [Test]
        public void MovesAndTiersAreTheBrowsers()
        {
            Assert.AreEqual(7, Golden.GetProperty("moves").GetArrayLength());
            foreach (var want in Golden.GetProperty("moves").EnumerateArray())
            {
                var m = MoveOf(want.GetProperty("id").GetString());
                double N(string key) => want.GetProperty(key).GetDouble();
                Assert.AreEqual(new[] { N("duration"), N("open"), N("close"), N("cost"), N("reach"), N("arc"), N("damage"), N("impulse"), N("height") },
                    new[] { m.Duration, m.Open, m.Close, m.Cost, m.Reach, m.Arc, m.Damage, m.Impulse, m.Height }, m.Id);
                Assert.AreEqual(m.Duration, m.WindUp + m.Active + m.Recovery, 1e-12);
            }
            foreach (var tier in Golden.GetProperty("tiers").EnumerateObject())
            {
                Assert.AreEqual(tier.Value.GetProperty("fighters").GetInt32(), MeleeTier.Of(tier.Name).Fighters);
                Assert.AreEqual(tier.Value.GetProperty("poseHz").GetInt32(), MeleeTier.Of(tier.Name).PoseHz);
            }
        }

        [TestCase(0), TestCase(1), TestCase(2)]
        public void FighterTimelineStaminaAndGuard(int index)
        {
            var run = Golden.GetProperty("fighters")[index];
            var ops = run.GetProperty("ops").EnumerateArray().ToList();
            var states = run.GetProperty("states").EnumerateArray().ToList();
            var contacts = run.GetProperty("contacts").EnumerateArray().Select(c => c.GetInt32()).ToList();
            var f = new MeleeFighter();
            int op = 0, state = 0, contact = 0, landAt = 0, steps = run.GetProperty("steps").GetInt32();
            for (int step = 1; step <= steps; step++)
            {
                for (; op < ops.Count && ops[op][0].GetInt32() == step; op++)
                {
                    var o = ops[op];
                    string at = $"seed {run.GetProperty("seed")} step {step}";
                    switch (o[1].GetString())
                    {
                        case "s":
                            Assert.AreEqual(o[4].GetBoolean(), f.Start(MoveOf(o[2].GetString()), o[3].GetInt32()), at);
                            landAt = o[5].GetInt32();
                            break;
                        case "g": f.Guard(o[2].GetBoolean()); break;
                        case "i": f.Interrupt(o[2].GetDouble()); break;
                        case "r":
                            var m = MoveOf(o[2].GetString());
                            var r = f.Receive(m.Damage, m.Impulse, o[3].GetDouble());
                            Assert.AreEqual(o[4].GetInt32(), (int)r.Defence, at);
                            Assert.AreEqual(o[5].GetDouble(), r.Damage, 1e-12, at);
                            Assert.AreEqual(o[6].GetDouble(), r.Impulse, 1e-12, at);
                            break;
                    }
                }
                if (f.Advance(1.0 / 180))
                {
                    Assert.Less(contact, contacts.Count);
                    Assert.AreEqual(contacts[contact++], step, "contact queried");
                    f.Landed = --landAt <= 0;
                }
                f.Finish();
                if (state < states.Count && states[state][0].GetInt32() == step)
                {
                    var s = states[state++];
                    Assert.AreEqual(s[1].GetDouble(), f.Stamina, 1e-9, $"stamina at {step}");
                    Assert.AreEqual(s[2].GetDouble(), f.Move == null ? -1 : f.MoveTime, 1e-9, $"time at {step}");
                    Assert.AreEqual(s[3].GetBoolean(), f.Guarding, $"guard at {step}");
                    Assert.AreEqual(s[4].GetBoolean(), f.Staggered, $"stagger at {step}");
                }
            }
            Assert.AreEqual(contacts.Count, contact);
            Assert.AreEqual(states.Count, state);
        }

        [TestCase(0), TestCase(1)]
        public void BrainDecidesAsInTheBrowser(int index)
        {
            var run = Golden.GetProperty("brains")[index];
            var p = run.GetProperty("profile");
            var brain = new FightBrain(run.GetProperty("seed").GetInt32(),
                new BrainProfile { Aggression = p.GetProperty("aggression").GetDouble(), GuardChance = p.GetProperty("guardChance").GetDouble() });
            var intents = run.GetProperty("intents").EnumerateArray().ToList();
            int next = 0, i = 0;
            foreach (var x in run.GetProperty("frames").EnumerateArray())
            {
                bool decided = brain.Think((i + 1) / 60.0, x[0].GetDouble(), x[1].GetDouble(), x[2].GetBoolean(), x[3].GetInt32(), x[4].GetBoolean(), MoveSet.Fists, 0, out var got);
                Assert.AreEqual(next < intents.Count && intents[next][0].GetInt32() == i, decided, $"frame {i}");
                if (decided)
                {
                    var want = intents[next++];
                    string move = want[4].GetString();
                    Assert.AreEqual(move, got.Move?.Id, $"frame {i}");
                    Assert.AreEqual(want[3].GetBoolean(), got.Guard, $"frame {i}");
                    if (move == "dodge") Assert.AreEqual(want[5].GetInt32(), got.MoveSide);
                    else
                    {
                        Assert.AreEqual(want[1].GetDouble(), got.Forward, 1e-12, $"frame {i}");
                        Assert.AreEqual(want[2].GetDouble(), got.Side, 1e-12, $"frame {i}");
                    }
                }
                i++;
            }
            Assert.AreEqual(intents.Count, next);
        }

        /// <summary>The browser's world is right-handed, so its left-to-right runs the other way: the cases are mirrored in x.</summary>
        [Test]
        public void SoftLockPicksTheSamePerson()
        {
            int n = 0;
            foreach (var c in Golden.GetProperty("targets").EnumerateArray())
            {
                n++;
                var people = c.GetProperty("people").EnumerateArray().Select(p => (x: -p[0].GetDouble(), z: p[1].GetDouble())).ToArray();
                double yaw = -c.GetProperty("yaw").GetDouble();
                int current = c.GetProperty("current").GetInt32(), want = c.GetProperty("want").GetInt32();
                bool cycle = c.GetProperty("cycle").GetBoolean();
                var arena = new MeleeArena(8);
                var ids = people.Select((p, k) => arena.Add(FighterSetup.Civilian(k), p.x, 0, p.z, 0)).ToArray();
                var me = arena.Add(FighterSetup.Player(), 0, 0, 0, 0);
                // Lock `current` by guarding with nobody else about, then look where the case looks.
                if (current >= 0)
                {
                    var (x, z) = people[current];
                    if (Math.Sqrt(x * x + z * z) > 4) current = -1; // the arena drops a lock past its range at once
                    else
                    {
                        for (int k = 0; k < ids.Length; k++) if (k != current) arena.SetOut(ids[k], true);
                        arena.SetPose(me, 0, 0, 0, Math.Atan2(x, z));
                    }
                }
                if (current < 0) foreach (var id in ids) arena.SetOut(id, true);
                arena.Guard(me, true);
                arena.Tick(1.0 / 180);
                foreach (var id in ids) arena.SetOut(id, false);
                arena.SetPose(me, 0, 0, 0, yaw);
                FighterId got;
                if (cycle) got = arena.CycleTarget(me);
                else
                {
                    arena.Press(me, MeleeInput.Light);
                    arena.Tick(1.0 / 180);
                    arena.View(me, out var v);
                    got = v.Target;
                }
                Assert.AreEqual(want < 0 ? FighterId.None : ids[want], got, $"case {n}");
            }
        }
    }
}
