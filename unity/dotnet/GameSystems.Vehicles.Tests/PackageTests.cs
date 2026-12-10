using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class PackageTests
    {
        [Test]
        public void CoreAssemblyHasNoEngineReference()
        {
            var assembly = typeof(ChassisSolver).Assembly;
            Assert.That(assembly.GetReferencedAssemblies().Select(a => a.Name), Has.None.StartsWith("UnityEngine").And.None.StartsWith("UnityEditor"));
            string runtime = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory,
                "../../../../../Packages/com.gamesystems.vehicles/Runtime/Core"));
            Assert.That(Directory.Exists(runtime), runtime);
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
                Assert.That(File.ReadAllText(file), Does.Not.Contain("UnityEngine").And.Not.Contain("UnityEditor"), file);
            using JsonDocument asmdef = JsonDocument.Parse(File.ReadAllText(Path.Combine(runtime, "GameSystems.Vehicles.asmdef")));
            Assert.That(asmdef.RootElement.GetProperty("noEngineReferences").GetBoolean(), Is.True);
            Assert.That(asmdef.RootElement.GetProperty("references").GetArrayLength(), Is.Zero);
        }

        [Test]
        public void AsterDefaultsMatchAsterDynamics()
        {
            Assert.That(Golden.Differences(DynamicsTuning.Aster(), Golden.Load("runs.json").P("tuning").P("aster_sedan")), Is.Empty);
        }

        [TestCase("mote_hatch"), TestCase("vireo_coupe"), TestCase("halden_suv")]
        public void SliceCarTuningsValidate(string carId)
        {
            DynamicsTuning tuning = Golden.Tuning(carId);
            Assert.That(Golden.Differences(tuning, Golden.Load("runs.json").P("tuning").P(carId)), Is.Empty);
        }

        [Test]
        public void TireProfileDefaultsMatchTireDamage()
        {
            Assert.That(Golden.Differences(new TireDamageTuning(), Golden.Load("runs.json").P("tuning").P("aster_sedan").P("tireDamage")), Is.Empty);
        }
    }
}
