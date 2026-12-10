using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    public class ConfigTests
    {
        /// <summary>Regenerates the data files from the C# defaults (run explicitly after changing a default).</summary>
        [Test, Explicit]
        public void WriteDataFiles()
        {
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllText(Paths.ConfigJson, CoverJson.Write(new CoverConfig()).Replace("\r\n", "\n"));
            File.WriteAllText(Paths.ProfilesJson, CoverProfiles.DefaultJson.Replace("\r\n", "\n"));
        }

        [Test]
        public void DataFileEqualsCSharpDefaults()
        {
            var fromFile = CoverJson.Flatten(CoverJson.Parse(File.ReadAllText(Paths.ConfigJson)));
            var fromCode = CoverJson.Flatten(new CoverConfig());
            Assert.That(fromFile.Keys, Is.EquivalentTo(fromCode.Keys));
            foreach (var kv in fromCode) Assert.That(fromFile[kv.Key], Is.EqualTo(kv.Value), kv.Key);
            // And loading the file gives the same config.
            Assert.That(CoverJson.Flatten(CoverConfig.Load(File.ReadAllText(Paths.ConfigJson))), Is.EqualTo(fromCode));
        }

        [Test]
        public void ProfilesFileEqualsDefaults()
        {
            var a = CoverJson.Flatten(CoverJson.Parse(File.ReadAllText(Paths.ProfilesJson)));
            var b = CoverJson.Flatten(CoverJson.Parse(CoverProfiles.DefaultJson));
            Assert.That(a, Is.EqualTo(b));
        }

        [Test]
        public void LoadOverridesAndRejectsUnknownKeys()
        {
            var c = CoverConfig.Load("{\"player\":{\"entryMode\":\"hold\"},\"postures\":{\"lean\":{\"lateral\":0.5}}}");
            Assert.That(c.player.entryMode, Is.EqualTo("hold"));
            Assert.That(c.Posture("lean").lateral, Is.EqualTo(0.5));
            Assert.That(c.Posture("lean").eye, Is.EqualTo(1.55), "partial objects keep the other defaults");
            Assert.Throws<FormatException>(() => CoverConfig.Load("{\"player\":{\"entrymode\":\"hold\"}}"));
            Assert.Throws<FormatException>(() => CoverConfig.Load("{\"schema\":\"other\"}"));
            Assert.Throws<FormatException>(() => CoverConfig.Load("{\"generation\":{\"subCellCap\":1.5}}"));
        }

        [Test]
        public void PostureTableMatchesPlan()
        {
            var c = new CoverConfig();
            Assert.That(c.LowLip, Is.EqualTo(1.02).Within(1e-12));
            Assert.That(c.HighLip, Is.EqualTo(1.80).Within(1e-12));
            Assert.That(c.Posture("blind").damageMul, Is.EqualTo(0.15));
            Assert.That(c.Posture("lean").lateral, Is.EqualTo(0.42));
            Assert.That(c.Posture("low-hide").head, Is.LessThan(c.heights.lowMax));
            // Every hiding posture sits below a lip that classifies it: low-hide below LowLip, high-hide below HighLip.
            Assert.That(c.Posture("low-hide").head + c.heights.lipClearance, Is.LessThanOrEqualTo(c.LowLip + 1e-12));
            Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => c.Posture("prone"));
        }

        [Test]
        public void TierKeepFractionsAreNestedAndBalancedStepsDown()
        {
            var c = new CoverConfig();
            double prev = 0;
            foreach (var t in CoverConfig.TierOrder)
            {
                Assert.That(c.KeepFraction(t), Is.GreaterThan(prev));
                prev = c.KeepFraction(t);
            }
            Assert.That(c.KeepFraction("HIGH"), Is.EqualTo(1.0));
            Assert.That(c.KeepFraction("HIGH", balanced: true), Is.EqualTo(c.KeepFraction("MEDIUM")));
            Assert.That(c.KeepFraction("MINIMAL", balanced: true), Is.EqualTo(c.KeepFraction("MINIMAL")));
            Assert.That(c.Tier("MINIMAL").coverRaysPerTick, Is.EqualTo(0));
            Assert.That(c.Tier("HIGH").Has("perimeter"), Is.True);
            Assert.That(c.Tier("LOW").Has("flank"), Is.False);
        }

        /// <summary>Every config key an open question decides exists in the config or the profiles file.</summary>
        [Test]
        public void EveryQuestionKeyExists()
        {
            var cfg = CoverJson.Flatten(new CoverConfig()).Keys.Select(k => "cover." + k).ToList();
            var prof = CoverJson.Flatten(CoverJson.Parse(CoverProfiles.DefaultJson)).Keys.Select(k => "profiles." + k).ToList();
            var all = cfg.Concat(prof).ToList();
            foreach (var e in CoverQuestions.Pending)
                Assert.That(all.Any(k => k == e.Key || k.StartsWith(e.Key + ".")), Is.True, e.Key);
            // Questions 2-11 and 14 have keys; 1 (key binding), 12 and 13 have none in the core.
            foreach (int q in new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 14 }) Assert.That(CoverQuestions.KeysFor(q), Is.Not.Empty, $"Q{q}");
            foreach (int q in new[] { 1, 12, 13 }) Assert.That(CoverQuestions.KeysFor(q), Is.Empty, $"Q{q}");
        }

        [Test]
        public void RecommendedDefaults()
        {
            var c = new CoverConfig();
            Assert.That(c.player.entryMode, Is.EqualTo("tap"));
            Assert.That(c.player.autoCrouch, Is.False);
            Assert.That(c.sources.vehicle.blocksBullets, Is.True);
            Assert.That(c.sources.props["bin"], Is.EqualTo("conceal"));
            Assert.That(c.sources.props["bench"], Is.EqualTo("none"));
            Assert.That(c.player.abilities.dash && c.player.abilities.vault && c.player.abilities.wrap, Is.True);
            Assert.That(c.hud.promptPolicy, Is.EqualTo("combat"));
            Assert.That(c.player.blind.handsExposed, Is.True);
        }
    }
}
