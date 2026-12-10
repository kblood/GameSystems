using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Missions.Tests
{
    public class CatalogTests
    {
        static string ExportText() => File.ReadAllText(Readouts.GoldenPath("missions.export.json"));

        [Test]
        public void ExportMatchesItsLock()
        {
            using JsonDocument lockFile = JsonDocument.Parse(File.ReadAllText(Readouts.GoldenPath("missions.export.lock.json")));
            byte[] bytes = File.ReadAllBytes(Readouts.GoldenPath("missions.export.json"));
            using var sha = SHA256.Create();
            string hash = string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
            Assert.That(hash, Is.EqualTo(lockFile.RootElement.GetProperty("exportSha256").GetString()),
                "missions.export.json differs from the export OpenCity hashed (line endings? .gitattributes keeps it LF)");
        }

        [Test]
        public void LoadsEveryExportedMission()
        {
            MissionCatalog catalog = Readouts.Catalog();
            Assert.That(catalog.Missions.Select(m => m.Id), Is.EqualTo(new[] { "glass-invoice", "last-address", "night-manifest", "corner-courier" }));
            MissionDefinition courier = catalog.Find("corner-courier");
            Assert.That(courier.Name, Is.EqualTo("Corner Courier"));
            Assert.That(courier.Repeat, Is.True);
            Assert.That(courier.Payout, Is.EqualTo(115));
            Assert.That(courier.Vehicle, Is.Null);
            Assert.That(courier.Objectives.Select(o => o.Type), Is.EqualTo(new[] { "go", "go" }));
            Assert.That(courier.Objectives[1].Limit, Is.EqualTo(160));
            Assert.That(courier.Objectives[0].Limit, Is.Null);
            Assert.That(courier.Objectives.Select(o => o.Anchor), Is.EqualTo(new[] { "corner-courier/0", "corner-courier/1" }));
            MissionAnchor drop = catalog.Anchor("corner-courier/1");
            Assert.That(drop.Kind, Is.EqualTo("walk"));
            Assert.That((drop.GridX, drop.GridZ), Is.EqualTo((1, -2)));
            Assert.That(drop.NearestName, Is.Not.Null.And.Not.Empty);
            Assert.That(catalog.Find("glass-invoice").Vehicle.Model, Is.EqualTo("vireo_coupe"));
            Assert.That(catalog.Find("glass-invoice").Objectives[2].Anchor, Is.Null, "enter has no place");
            Assert.That(catalog.Find("last-address").Objectives[1].Type, Is.EqualTo("follow"));
        }

        [Test]
        public void ExportedRulesAreTheRunnerConstants()
        {
            MissionRules rules = Readouts.Catalog().Rules;
            Assert.That(rules.DefaultRadius, Is.EqualTo(Objectives.DefaultRadius));
            Assert.That(rules.ClearSeconds, Is.EqualTo(MissionRunner.ClearSeconds));
            Assert.That(rules.DeliverMaxSpeed, Is.EqualTo(Objectives.DeliverMaxSpeed));
            Assert.That(rules.FollowTargetRadius, Is.EqualTo(Objectives.FollowTargetRadius));
            Assert.That(rules.EscapeRadius, Is.EqualTo(Objectives.EscapeRadius));
            Assert.That(rules.RepeatStep, Is.EqualTo(MissionOutcomes.RepeatStep));
            Assert.That(rules.RepeatMaxCount, Is.EqualTo(MissionOutcomes.RepeatMaxCount));
        }

        static string Mutate(Action<Dictionary<string, object>> change)
        {
            var tree = (Dictionary<string, object>)MissionJson.Parse(ExportText());
            change(tree);
            return MissionJson.Write(tree);
        }

        static Dictionary<string, object> FirstObjective(Dictionary<string, object> tree) =>
            (Dictionary<string, object>)((List<object>)((Dictionary<string, object>)((List<object>)tree["missions"])[0])["objectives"])[0];

        [Test]
        public void RejectsBrokenExports()
        {
            Assert.DoesNotThrow(() => MissionCatalog.Parse(Mutate(t => { })), "round trip through MissionJson");
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Mutate(t => t["schema"] = "opencity.missions-export.v2")));
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Mutate(t => FirstObjective(t)["type"] = "dance")));
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Mutate(t => FirstObjective(t)["anchor"] = "nowhere/0")));
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Mutate(t => FirstObjective(t)["limit"] = -5.0)));
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Mutate(t => FirstObjective(t)["index"] = 3.0)));
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Mutate(t => ((List<object>)t["missions"]).Add(((List<object>)t["missions"])[0]))));
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Mutate(t => ((List<object>)t["anchors"]).Add(((List<object>)t["anchors"])[0]))));
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(ExportText() + ","));
        }

        [Test]
        public void JsonRoundTripsValuesAndRejectsSloppyText()
        {
            object tree = MissionJson.Parse("{\"a\":[1,2.5,-0.125,1e-7,true,false,null,\"q\\\"\\u00e9\\n\"],\"b\":{}}");
            Assert.That(MissionJson.Write(tree), Is.EqualTo("{\"a\":[1,2.5,-0.125,1E-07,true,false,null,\"q\\\"é\\n\"],\"b\":{}}"));
            Assert.That(MissionJson.Parse(MissionJson.Write(tree)), Is.EqualTo(tree));
            foreach (string bad in new[] { "[1,]", "{\"a\":1,}", "01", "[1 2]", "{a:1}", "'x'", "1.", "-", "[" , "nul" })
                Assert.Throws<FormatException>(() => MissionJson.Parse(bad), bad);
            Assert.Throws<ArgumentException>(() => MissionJson.State(new Dictionary<string, object> { ["x"] = double.NaN }));
            Assert.Throws<ArgumentOutOfRangeException>(() => MissionJson.State(new string('x', 20000), 16384));
        }

        [Test]
        public void TextIsUtf8AndUntouched()
        {
            MissionCatalog catalog = Readouts.Catalog();
            string text = catalog.Find("glass-invoice").Objectives[4].Text;
            Assert.That(text, Does.Contain("’"), "the curly apostrophe survives");
            Assert.That(Encoding.UTF8.GetByteCount(text), Is.GreaterThan(text.Length));
        }
    }
}
