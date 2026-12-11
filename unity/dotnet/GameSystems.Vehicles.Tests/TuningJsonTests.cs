using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class TuningJsonTests
    {
        static object Tree(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Object => e.EnumerateObject().ToDictionary(p => p.Name, p => Tree(p.Value)),
            JsonValueKind.Array => e.EnumerateArray().Select(Tree).ToList(),
            JsonValueKind.Number => (object)e.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => e.GetString(),
            _ => null,
        };

        [TestCase("mote_hatch"), TestCase("vireo_coupe"), TestCase("halden_suv"), TestCase("aster_sedan")]
        public void ResolvedTuningRoundTrips(string carId)
        {
            JsonElement json = Golden.Load("runs.json").P("tuning").P(carId);
            DynamicsTuning tuning = TuningJson.Tuning((Dictionary<string, object>)Tree(json));
            Assert.That(Golden.Differences(tuning, json), Is.Empty);
        }

        [Test]
        public void UnknownKeyThrows()
        {
            Assert.Throws<System.FormatException>(() => TuningJson.Tuning(new Dictionary<string, object> { ["warpDrive"] = 1.0 }));
        }
    }
}
