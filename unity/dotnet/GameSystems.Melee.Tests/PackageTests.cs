using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace GameSystems.Melee.Tests
{
    public class PackageTests
    {
        static string Package => Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../../Packages/com.gamesystems.melee"));

        [Test]
        public void CoreAssemblyHasNoEngineReference()
        {
            var assembly = typeof(MeleeArena).Assembly;
            Assert.That(assembly.GetReferencedAssemblies().Select(a => a.Name), Has.None.StartsWith("UnityEngine").And.None.StartsWith("UnityEditor"));
            string runtime = Path.Combine(Package, "Runtime/Core");
            Assert.That(Directory.Exists(runtime), runtime);
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string code = File.ReadAllText(file);
                Assert.That(code, Does.Not.Contain("UnityEngine").And.Not.Contain("UnityEditor"), file);
                // Deterministic: no clocks or unseeded randomness in the rules.
                Assert.That(Regex.IsMatch(code, @"\bSystem\.Random\b|\bnew Random\(|\bDateTime\b|\bStopwatch\b|\bEnvironment\.TickCount"), Is.False, file);
            }
            using JsonDocument asmdef = JsonDocument.Parse(File.ReadAllText(Path.Combine(runtime, "GameSystems.Melee.asmdef")));
            Assert.That(asmdef.RootElement.GetProperty("noEngineReferences").GetBoolean(), Is.True);
            Assert.That(asmdef.RootElement.GetProperty("references").EnumerateArray().Select(r => r.GetString()), Is.EquivalentTo(new[] { "GameSystems.Core", "GameSystems.HitReact" }));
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
                string guid = string.Concat(md5.ComputeHash(Encoding.UTF8.GetBytes("com.gamesystems.melee/" + relative)).Select(b => b.ToString("x2")));
                Assert.That(File.ReadAllText(meta), Does.Contain("guid: " + guid), relative);
            }
        }

        [Test]
        public void PackageManifestIsVersioned()
        {
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(Package, "package.json")));
            Assert.That(manifest.RootElement.GetProperty("name").GetString(), Is.EqualTo("com.gamesystems.melee"));
            Assert.That(manifest.RootElement.GetProperty("version").GetString(), Is.EqualTo("0.1.0"));
            Assert.That(manifest.RootElement.GetProperty("license").GetString(), Is.EqualTo("MIT"));
        }

        /// <summary>The street weapons here are the ones in the shared catalog, with its ids, clip families and numbers.</summary>
        [Test]
        public void WeaponsAreTheCatalogs()
        {
            using JsonDocument catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(Package, "../../../export/weapons/manifest.json")));
            var melee = catalog.RootElement.GetProperty("weapons").EnumerateArray().Where(w => w.GetProperty("kind").GetString() == "melee")
                .Select(w => $"{w.GetProperty("id").GetString()} {w.GetProperty("animClass").GetString()} {w.GetProperty("class").GetString() == "melee-blunt"} " +
                    string.Join(" ", new[] { "damage", "reach", "speed" }.Select(k => w.GetProperty("melee").GetProperty(k).GetDouble()))).ToList();
            Assert.That(MeleeWeapon.Street.Select(w => $"{w.Id} {w.AnimClass} {w.Blunt} {w.Damage} {w.Reach} {w.Speed}"), Is.SubsetOf(melee));
        }
    }
}
