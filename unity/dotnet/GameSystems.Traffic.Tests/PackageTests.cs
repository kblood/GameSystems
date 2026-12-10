using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    public class PackageTests
    {
        [Test]
        public void CoreAssemblyHasNoEngineReference()
        {
            var assembly = typeof(TrafficSystem).Assembly;
            Assert.That(assembly.GetReferencedAssemblies().Select(a => a.Name), Has.None.StartsWith("UnityEngine").And.None.StartsWith("UnityEditor"));
            string runtime = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory,
                "../../../../../Packages/com.gamesystems.traffic/Runtime/Core"));
            Assert.That(Directory.Exists(runtime), runtime);
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
                Assert.That(File.ReadAllText(file), Does.Not.Contain("UnityEngine").And.Not.Contain("UnityEditor"), file);
            using JsonDocument asmdef = JsonDocument.Parse(File.ReadAllText(Path.Combine(runtime, "GameSystems.Traffic.asmdef")));
            Assert.That(asmdef.RootElement.GetProperty("noEngineReferences").GetBoolean(), Is.True);
            Assert.That(asmdef.RootElement.GetProperty("references").GetArrayLength(), Is.Zero);
        }

        [Test]
        public void EveryPackageFileHasAStableMeta()
        {
            string package = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../../Packages/com.gamesystems.traffic"));
            var guids = new System.Collections.Generic.HashSet<string>();
            foreach (string path in Directory.GetFileSystemEntries(package, "*", SearchOption.AllDirectories))
            {
                if (path.EndsWith(".meta")) continue;
                string meta = path + ".meta";
                Assert.That(File.Exists(meta), meta);
                string guid = File.ReadAllLines(meta).First(line => line.StartsWith("guid: ")).Substring(6);
                Assert.That(guids.Add(guid), Is.True, $"duplicate guid {guid}");
            }
        }
    }
}
