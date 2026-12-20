using System;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Missions.Tests
{
    /// <summary>Objectives.Evaluate, MissionOutcomes.Failure and .Payout against extensions/missions/runner.js.</summary>
    public class EvaluateGoldenTests
    {
        static readonly JsonElement Root = Golden.Load("evaluate.golden.json");

        [Test]
        public void ObjectivePredicatesMatchJs()
        {
            int n = 0, mismatches = 0;
            string first = null;
            foreach (JsonElement c in Root.P("cases").EnumerateArray())
            {
                bool want = c.P("result").GetBoolean();
                bool got = Objectives.Evaluate(Readouts.Objective(c.P("objective")), Readouts.World(c.P("world")), c.P("elapsed").GetDouble());
                if (got != want) { mismatches++; first ??= $"case {n}: {c.P("objective").GetRawText()} JS {want} C# {got}"; }
                n++;
            }
            TestContext.WriteLine($"{n} objective cases");
            Assert.That(n, Is.GreaterThan(1000));
            Assert.That(mismatches, Is.Zero, first);
        }

        [Test]
        public void EveryTypeIsCoveredBothWays()
        {
            foreach (string type in ObjectiveTypes.All)
            {
                if (type == ObjectiveTypes.Heat) continue; // 0.2.0, not in the JS runner: ExtensionTests
                bool seenTrue = false, seenFalse = false;
                foreach (JsonElement c in Root.P("cases").EnumerateArray())
                {
                    if (c.P("objective").P("type").GetString() != type) continue;
                    if (c.P("result").GetBoolean()) seenTrue = true; else seenFalse = true;
                }
                Assert.That(seenTrue && seenFalse, $"{type}: the golden needs both outcomes");
            }
        }

        [Test]
        public void UnknownObjectiveThrows()
        {
            Assert.Throws<ArgumentException>(() => Objectives.Evaluate(new ObjectiveDefinition { Type = "dance" }, new MissionWorld(), 0));
        }

        [Test]
        public void FailuresMatchJs()
        {
            var golden = new Golden();
            int k = 0;
            foreach (JsonElement c in Root.P("failures").EnumerateArray())
            {
                string reason = null;
                bool threw = false;
                try { reason = MissionOutcomes.Failure(Readouts.Objective(c.P("objective")), Readouts.Facts(c.P("facts"))); }
                catch (ArgumentException) { threw = true; }
                golden.Compare(c.P("threw"), threw, $"failures[{k}].threw");
                golden.Compare(c.P("reason"), reason, $"failures[{k}].reason");
                k++;
            }
            golden.AssertClean("failures");
        }

        [Test]
        public void PayoutsMatchJs()
        {
            MissionCatalog catalog = Readouts.Catalog();
            var golden = new Golden();
            int k = 0;
            foreach (JsonElement c in Root.P("payouts").EnumerateArray())
            {
                MissionDefinition mission = catalog.Find(c.P("mission").GetString());
                golden.Compare(c.P("payout"), MissionOutcomes.Payout(mission, c.P("count").GetInt32()), $"payouts[{k++}]");
            }
            golden.AssertClean("payouts");
        }
    }
}
