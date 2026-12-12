using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;
using static GameSystems.TwoWheel.Tests.TurnTests;

namespace GameSystems.TwoWheel.Tests
{
    public sealed class PackageTests
    {
        const string Name = "com.gamesystems.twowheel";

        static string Package => Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory,
            "../../../../../Packages", Name));

        [Test]
        public void AssemblyReferencesOnlyTheVehiclesCore()
        {
            string path = Path.Combine(Package, "Runtime/Core/GameSystems.TwoWheel.asmdef");
            using var asm = JsonDocument.Parse(File.ReadAllText(path));
            Assert.That(asm.RootElement.GetProperty("noEngineReferences").GetBoolean(), Is.True);
            Assert.That(asm.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToArray(),
                Is.EqualTo(new[] { "GameSystems.Vehicles" }));
            Assert.That(typeof(TwoWheelSolver).Assembly.GetReferencedAssemblies().Select(a => a.Name),
                Has.None.StartsWith("UnityEngine"));
        }

        [Test]
        public void PackageManifest()
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(Package, "package.json")));
            var root = manifest.RootElement;
            Assert.That(root.GetProperty("name").GetString(), Is.EqualTo(Name));
            Assert.That(root.GetProperty("version").GetString(), Is.EqualTo("0.1.0"));
            Assert.That(root.GetProperty("dependencies").GetProperty("com.gamesystems.vehicles").GetString(), Is.EqualTo("0.4.1"));
        }

        [Test]
        public void EveryAssetHasItsStableUniqueMeta()
        {
            var known = new HashSet<string>();
            string[] entries = Directory.GetFileSystemEntries(Package, "*", SearchOption.AllDirectories);
            foreach (string entry in entries.Where(p => !p.EndsWith(".meta", StringComparison.Ordinal)))
            {
                string meta = entry + ".meta";
                Assert.That(File.Exists(meta), Is.True, meta);
                string guidSource = Name + "/" + Path.GetRelativePath(Package, entry).Replace('\\', '/');
                string expected = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(guidSource))).ToLowerInvariant();
                string actual = GuidOf(meta);
                Assert.That(actual, Is.EqualTo(expected), meta);
                Assert.That(known.Add(actual), Is.True, meta);
            }
            foreach (string meta in entries.Where(p => p.EndsWith(".meta", StringComparison.Ordinal)))
            {
                string asset = meta.Substring(0, meta.Length - 5);
                Assert.That(File.Exists(asset) || Directory.Exists(asset), Is.True, meta);
            }
            string packages = Path.GetDirectoryName(Package);
            foreach (string other in Directory.GetDirectories(packages).Where(p => p != Package))
            foreach (string meta in Directory.EnumerateFiles(other, "*.meta", SearchOption.AllDirectories))
                Assert.That(known.Contains(GuidOf(meta)), Is.False, meta);
        }

        static string GuidOf(string path) => Regex.Match(File.ReadAllText(path), @"(?m)^guid: ([0-9a-f]{32})").Groups[1].Value;

        [Test]
        public void SpecsPreserveGeometryAndMirrorOnlyTheLateralComponent()
        {
            var bicycle = Spec(Bicycle);
            Assert.That(bicycle.MassKg, Is.EqualTo(88));
            Assert.That(bicycle.HardPoints["gripL"].X, Is.EqualTo(0.27));
            Assert.That(bicycle.RiderEntry.X, Is.EqualTo(0.75));
            Assert.That(bicycle.FrontAxle.Z, Is.EqualTo(0.54));
            Assert.That(bicycle.GearRatios[0], Is.EqualTo(0.632 * 38 / 18).Within(1e-12));
            Assert.That(bicycle.FrontBrakeMaxDecel, Is.EqualTo(5.5));
            var motorcycle = Spec(Motorcycle);
            Assert.That(motorcycle.HardPoints["footR"].X, Is.EqualTo(-0.19));
            Assert.That(motorcycle.MassKg, Is.EqualTo(267));
            Assert.That(motorcycle.RearTravelM, Is.EqualTo(0.11));
            Assert.That(motorcycle.FrontBrakeMaxDecel, Is.EqualTo(12.5));
        }

        [Test]
        public void SpecRequiresTheDeclaredSchemaAndFrame()
        {
            string json = File.ReadAllText(Golden(Bicycle + ".json"));
            Assert.Throws<FormatException>(() => TwoWheelSpec.Parse(json.Replace("unity-model", "other-frame")));
            Assert.Throws<FormatException>(() => TwoWheelSpec.Parse(json.Replace(TwoWheelSpec.Schema, "v2")));
            Assert.Throws<FormatException>(() => TwoWheelSpec.Parse(json.Replace("1.08", "\"not-a-length\"")));
            Assert.Throws<FormatException>(() => TwoWheelSpec.Parse("{"));
        }
    }
}
