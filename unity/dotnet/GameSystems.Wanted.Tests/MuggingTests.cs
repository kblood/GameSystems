using System.Collections.Generic;
using System.Linq;
using GameSystems.Wanted;
using NUnit.Framework;

namespace GameSystems.Wanted.Tests
{
    /// <summary>0.5.0: the mugging's state machine and the archetypes (the browser's economy/model.js numbers).</summary>
    public class MuggingTests
    {
        const double Dt = 1.0 / 60;

        /// <summary>Runs frames from <paramref name="t"/> for <paramref name="seconds"/>, collecting the events.</summary>
        static double Run(MuggingEncounter m, double t, double seconds, string aimed, bool held, bool longGun, List<MugEvent> events)
        {
            for (double end = t + seconds; t < end - 1e-9; t += Dt)
            {
                var e = m.Tick(t, aimed, held, longGun);
                if (e != MugEvent.None) events.Add(e);
            }
            return t;
        }

        static MuggingEncounter Fixed(MugArchetype who) => new MuggingEncounter { ArchetypeFor = _ => who };

        static MugArchetype Of(string name) => MuggingRules.Archetypes.First(a => a.Name == name);

        [Test]
        public void ArchetypesAreTheBrowsers()
        {
            var a = MuggingRules.Archetypes;
            Assert.AreEqual(new[] { "commuter", "student", "regular", "shopper" }, a.Select(x => x.Name).ToArray());
            Assert.AreEqual(new[] { 45, 22, 32, 61 }, a.Select(x => x.Cash).ToArray());
            Assert.AreEqual(MugOutcome.Pay, MuggingRules.OutcomeOf(Of("commuter"), false));
            Assert.AreEqual(MugOutcome.Flee, MuggingRules.OutcomeOf(Of("student"), true));
            // nobody squares up to a long gun
            Assert.AreEqual(MugOutcome.Fight, MuggingRules.OutcomeOf(Of("regular"), false));
            Assert.AreEqual(MugOutcome.Pay, MuggingRules.OutcomeOf(Of("regular"), true));
            Assert.AreEqual(MugOutcome.PayAndReport, MuggingRules.OutcomeOf(Of("shopper"), false));
            Assert.IsTrue(MuggingRules.Pays(MugOutcome.PayAndReport) && !MuggingRules.Pays(MugOutcome.Fight) && !MuggingRules.Pays(MugOutcome.Cancel));
            Assert.IsTrue(MuggingRules.VictimCalls(MugOutcome.PayAndReport) && !MuggingRules.VictimCalls(MugOutcome.Pay));
        }

        [Test]
        public void ArchetypeOfIsStableAndFollowsTheWeights()
        {
            Assert.AreSame(MuggingRules.ArchetypeOf("walker:12#3"), MuggingRules.ArchetypeOf("walker:12#3"));
            var counts = new Dictionary<string, int>();
            for (int slot = 0; slot < 4000; slot++)
            {
                string name = MuggingRules.ArchetypeOf($"walker:{slot}#{slot % 7}").Name;
                counts[name] = counts.TryGetValue(name, out int n) ? n + 1 : 1;
            }
            double total = MuggingRules.Archetypes.Sum(a => a.Weight);
            foreach (var a in MuggingRules.Archetypes)
                Assert.AreEqual(a.Weight / total, counts[a.Name] / 4000.0, 0.03, a.Name);
            // most people pay with a pistol on them; some fight back or run
            double pay = MuggingRules.Archetypes.Where(a => MuggingRules.Pays(a.Armed)).Sum(a => a.Weight) / total;
            Assert.That(pay, Is.InRange(0.5, 0.75));
        }

        [Test]
        public void HeldOnSomeoneTheyPutTheirHandsUpThenPay()
        {
            var m = Fixed(Of("commuter"));
            var ev = new List<MugEvent>();
            double t = Run(m, 0, 0.25, "walker:1#1", false, false, ev);
            Assert.AreEqual(new[] { MugEvent.Tracking }, ev);
            Assert.AreEqual(MuggingEncounter.Phase.Tracking, m.State);
            t = Run(m, t, 0.1, "walker:1#1", false, false, ev);
            Assert.AreEqual(MugEvent.HandsUp, ev.Last());
            Assert.AreEqual(MuggingEncounter.Phase.HandsUp, m.State);
            Assert.AreEqual("walker:1#1", m.Target);
            Assert.AreEqual(MugOutcome.Pay, m.Outcome);
            Assert.IsTrue(m.Claimed("walker:1#1"));
            ev.Clear();
            t = Run(m, t, MuggingRules.Hold - 0.05, "walker:1#1", true, false, ev);
            Assert.IsEmpty(ev, "nothing before the hold is over");
            Assert.That(m.HoldProgress(t), Is.GreaterThan(0.9));
            t = Run(m, t, 0.1, "walker:1#1", true, false, ev);
            Assert.AreEqual(new[] { MugEvent.Paid }, ev);
            Assert.AreEqual(MuggingEncounter.Phase.Idle, m.State);
            Assert.AreEqual("walker:1#1", m.LastTarget);
            Assert.AreEqual(MugOutcome.Pay, m.LastOutcome);
            Assert.AreEqual(1, m.Demands);
            Assert.AreEqual(1, m.PaidCount);
        }

        [Test]
        public void AGlanceIsNotADemand()
        {
            var m = Fixed(Of("commuter"));
            var ev = new List<MugEvent>();
            double t = Run(m, 0, 0.2, "walker:1#1", false, false, ev);
            t = Run(m, t, 0.2, "walker:2#1", false, false, ev);
            t = Run(m, t, 0.2, null, false, false, ev);
            Assert.IsFalse(ev.Contains(MugEvent.HandsUp));
            Assert.AreEqual(MuggingEncounter.Phase.Idle, m.State);
            Assert.AreEqual(0, m.Demands);
        }

        [Test]
        public void TheGunOffThemCancelsAfterTheGrace()
        {
            var m = Fixed(Of("commuter"));
            var ev = new List<MugEvent>();
            double t = Run(m, 0, 0.35, "walker:1#1", true, false, ev);
            Assert.AreEqual(MuggingEncounter.Phase.HandsUp, m.State);
            // a flicker off them is forgiven
            t = Run(m, t, 0.2, null, false, false, ev);
            t = Run(m, t, 0.2, "walker:1#1", true, false, ev);
            Assert.AreEqual(MuggingEncounter.Phase.HandsUp, m.State);
            t = Run(m, t, MuggingRules.LostGrace + 0.05, null, false, false, ev);
            Assert.AreEqual(MugEvent.Cancelled, ev.Last());
            Assert.AreEqual(MugOutcome.Cancel, m.LastOutcome);
            Assert.AreEqual(1, m.Cancelled);
            Assert.AreEqual(0, m.PaidCount);
        }

        [Test]
        public void StudentsRunAndRegularsFightBack()
        {
            var run = Fixed(Of("student"));
            var ev = new List<MugEvent>();
            Run(run, 0, 0.35 + MuggingRules.Hold + 0.05, "walker:1#1", true, false, ev);
            Assert.AreEqual(MugEvent.Fled, ev.Last());
            Assert.AreEqual(1, run.FledCount);

            var fight = Fixed(Of("regular"));
            ev.Clear();
            double t = Run(fight, 0, 0.35 + MuggingRules.Hold + 0.05, "walker:2#1", true, false, ev);
            Assert.AreEqual(MugEvent.FightBack, ev.Last());
            Assert.AreEqual(MuggingEncounter.Phase.Fighting, fight.State);
            Assert.AreEqual("walker:2#1", fight.Target);
            ev.Clear();
            // the fight goes on whether the gun is on him or not
            Run(fight, t, MuggingRules.FightSeconds + 0.05, null, false, false, ev);
            Assert.AreEqual(new[] { MugEvent.Punch, MugEvent.Punch, MugEvent.FightOver }, ev);
            Assert.AreEqual(MuggingRules.PunchTimes.Count, fight.Punches);
            Assert.AreEqual(MugOutcome.Fight, fight.LastOutcome);
            Assert.AreEqual(MuggingEncounter.Phase.Idle, fight.State);

            // with a long gun the regular pays
            var shotgun = Fixed(Of("regular"));
            ev.Clear();
            Run(shotgun, 0, 0.35 + MuggingRules.Hold + 0.05, "walker:3#1", true, true, ev);
            Assert.AreEqual(MugEvent.Paid, ev.Last());
        }

        [Test]
        public void NobodyIsMuggedTwiceAndDemandsWaitTheCooldown()
        {
            var m = Fixed(Of("commuter"));
            var ev = new List<MugEvent>();
            double t = Run(m, 0, 0.35 + MuggingRules.Hold + 0.05, "walker:1#1", true, false, ev);
            Assert.AreEqual(MugEvent.Paid, ev.Last());
            ev.Clear();
            // the same person again, after the cooldown: nothing
            t = Run(m, t, MuggingRules.Cooldown + 1, "walker:1#1", true, false, ev);
            Assert.IsEmpty(ev);
            // someone else, but within the cooldown of the first demand: nothing yet
            var m2 = Fixed(Of("commuter"));
            ev.Clear();
            double t2 = Run(m2, 0, 0.35 + MuggingRules.Hold + 0.05, "walker:1#1", true, false, ev);
            ev.Clear();
            t2 = Run(m2, t2, 2, "walker:2#1", true, false, ev);
            Assert.IsFalse(ev.Contains(MugEvent.HandsUp));
            t2 = Run(m2, t2, MuggingRules.Cooldown, "walker:2#1", true, false, ev);
            Assert.IsTrue(ev.Contains(MugEvent.HandsUp));
            Assert.AreEqual(2, m2.Demands);
        }

        [Test]
        public void AbortEndsAHoldAsACancel()
        {
            var m = Fixed(Of("commuter"));
            var ev = new List<MugEvent>();
            Run(m, 0, 0.35, "walker:1#1", true, false, ev);
            Assert.AreEqual(MuggingEncounter.Phase.HandsUp, m.State);
            m.Abort();
            Assert.AreEqual(MuggingEncounter.Phase.Idle, m.State);
            Assert.AreEqual(MugOutcome.Cancel, m.LastOutcome);
            Assert.AreEqual(1, m.Cancelled);
        }

        [Test]
        public void TheClaimsAreBounded()
        {
            var m = Fixed(Of("commuter"));
            double t = 0;
            for (int i = 0; i < MuggingEncounter.Remembered + 10; i++)
            {
                // each demand after the cooldown
                t += MuggingRules.Cooldown + 1;
                for (double s = 0; s < 0.4; s += Dt) m.Tick(t + s, "walker:" + i + "#1", true, false);
                m.Abort();
            }
            Assert.IsFalse(m.Claimed("walker:0#1"), "the oldest are forgotten");
            Assert.IsTrue(m.Claimed("walker:" + (MuggingEncounter.Remembered + 9) + "#1"));
        }
    }
}
