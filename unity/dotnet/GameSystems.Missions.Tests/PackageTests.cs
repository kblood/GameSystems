using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace GameSystems.Missions.Tests
{
    public class PackageTests
    {
        static string Package => Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../../Packages/com.gamesystems.missions"));

        [Test]
        public void CoreAssemblyHasNoEngineReference()
        {
            var assembly = typeof(MissionRunner).Assembly;
            Assert.That(assembly.GetReferencedAssemblies().Select(a => a.Name), Has.None.StartsWith("UnityEngine").And.None.StartsWith("UnityEditor"));
            string runtime = Path.Combine(Package, "Runtime/Core");
            Assert.That(Directory.Exists(runtime), runtime);
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string code = File.ReadAllText(file);
                Assert.That(code, Does.Not.Contain("UnityEngine").And.Not.Contain("UnityEditor"), file);
                // Deterministic: no clocks or unseeded randomness in the mission logic.
                Assert.That(Regex.IsMatch(code, @"\bSystem\.Random\b|\bnew Random\(|\bDateTime\b|\bStopwatch\b|\bEnvironment\.TickCount"), Is.False, file);
            }
            using JsonDocument asmdef = JsonDocument.Parse(File.ReadAllText(Path.Combine(runtime, "GameSystems.Missions.asmdef")));
            Assert.That(asmdef.RootElement.GetProperty("noEngineReferences").GetBoolean(), Is.True);
            Assert.That(asmdef.RootElement.GetProperty("references").GetArrayLength(), Is.Zero);
        }

        [Test]
        public void EveryAssetHasAStableGuidMeta()
        {
            using var md5 = MD5.Create();
            var entries = Directory.GetFileSystemEntries(Package, "*", SearchOption.AllDirectories).Where(p => !p.EndsWith(".meta")).ToList();
            Assert.That(entries, Is.Not.Empty);
            foreach (string path in entries)
            {
                string meta = path + ".meta";
                Assert.That(File.Exists(meta), meta);
                string relative = Path.GetRelativePath(Package, path).Replace('\\', '/');
                string guid = string.Concat(md5.ComputeHash(Encoding.UTF8.GetBytes("com.gamesystems.missions/" + relative)).Select(b => b.ToString("x2")));
                Assert.That(File.ReadAllText(meta), Does.Contain("guid: " + guid), relative);
            }
        }

        [Test]
        public void PackageManifestIsVersioned()
        {
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(Package, "package.json")));
            Assert.That(manifest.RootElement.GetProperty("name").GetString(), Is.EqualTo("com.gamesystems.missions"));
            Assert.That(manifest.RootElement.GetProperty("version").GetString(), Is.EqualTo("0.1.0"));
            Assert.That(manifest.RootElement.GetProperty("license").GetString(), Is.EqualTo("MIT"));
        }
    }
}
