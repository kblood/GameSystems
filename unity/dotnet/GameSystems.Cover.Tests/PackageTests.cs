using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>Package layout and the purity rule (SLICE_PLAN CV row): the core is engine-free and deterministic.</summary>
    public class PackageTests
    {
        [Test]
        public void CoreAssemblyHasNoEngineReference()
        {
            var asm = typeof(CoverConfig).Assembly;
            Assert.That(asm.GetReferencedAssemblies().Select(a => a.Name), Has.None.StartsWith("UnityEngine"));
            string asmdef = File.ReadAllText(Path.Combine(Paths.Core, "GameSystems.Cover.asmdef"));
            StringAssert.Contains("\"noEngineReferences\": true", asmdef);
            StringAssert.Contains("\"references\": []", asmdef);
        }

        [TestCase(@"\bUnityEngine\b", TestName = "Purity_NoUnityEngine")]
        [TestCase(@"\bSystem\.Random\b|\bnew Random\(", TestName = "Purity_NoSystemRandom")]
        [TestCase(@"\bDateTime\b|\bStopwatch\b|\bEnvironment\.TickCount", TestName = "Purity_NoClock")]
        [TestCase(@"Math\.(Atan2|Sin|Cos|Tan|Asin|Acos|Atan)\b", TestName = "Purity_NoTrig")]
        [TestCase(@"Math\.Round\b|MathF\.", TestName = "Purity_NoRoundOrFloat")]
        [TestCase(@"\bfloat\b", TestName = "Purity_NoFloatType")]
        public void CoreSourcesArePure(string pattern)
        {
            var files = Directory.GetFiles(Paths.Core, "*.cs", SearchOption.AllDirectories);
            Assert.That(files.Length, Is.GreaterThan(10));
            var rx = new Regex(pattern);
            var hits = files.SelectMany(f => File.ReadAllLines(f).Select((l, i) => (f, i, l)))
                .Where(x => !x.l.TrimStart().StartsWith("//") && !x.l.TrimStart().StartsWith("///") && rx.IsMatch(x.l))
                .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}: {x.l.Trim()}").ToList();
            Assert.That(hits, Is.Empty);
        }

        [Test]
        public void PackageManifestAndMetas()
        {
            string pkg = File.ReadAllText(Path.Combine(Paths.Package, "package.json"));
            StringAssert.Contains("\"name\": \"com.gamesystems.cover\"", pkg);
            StringAssert.Contains("\"version\": \"0.1.0\"", pkg);
            // Every file and folder in the package has a .meta with a unique 32-hex guid.
            var entries = Directory.GetFileSystemEntries(Paths.Package, "*", SearchOption.AllDirectories)
                .Where(p => !p.EndsWith(".meta")).ToList();
            var guids = new System.Collections.Generic.HashSet<string>();
            foreach (var e in entries)
            {
                string meta = e + ".meta";
                Assert.That(File.Exists(meta), Is.True, $"missing {meta}");
                var m = Regex.Match(File.ReadAllText(meta), @"guid: ([0-9a-f]{32})");
                Assert.That(m.Success, Is.True, meta);
                Assert.That(guids.Add(m.Groups[1].Value), Is.True, $"duplicate guid in {meta}");
            }
        }
    }
}
