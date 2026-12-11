using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>TrafficRun (real-traffic-sim.mjs as a library) against the ambient scenario goldens: counts exact, the conflict count too.</summary>
    public class TrafficRunTests
    {
        [TestCase(7)]
        [TestCase(1704)]
        [TestCase(20261210)]
        public void AmbientRunMatchesJs(int seed)
        {
            var run = Golden.Load("scenario.json").P("runs").EnumerateArray().First(r => r.P("name").GetString() == "ambient-" + seed);
            var graph = Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph"));
            var report = TrafficRun.Run(new TrafficRunOptions { Graph = graph, Seconds = run.P("seconds").GetInt32(), Seed = seed, TrackStuck = true });
            var expected = run.P("report");
            foreach (string mode in new[] { "signal", "stop", "yield" }) Assert.That(report.Entries[mode], Is.EqualTo(expected.P("entries").P(mode).GetInt32()), mode);
            Assert.That(report.Conflicts, Is.EqualTo(expected.P("conflicts").GetInt32()), "conflicts");
            Assert.That(report.RedLight, Is.EqualTo(expected.P("redLight").GetInt32()), "redLight");
            Assert.That(report.CarsSeen.Count, Is.EqualTo(expected.P("carsSeen").GetInt32()), "carsSeen");
            Assert.That(report.MaxCars, Is.EqualTo(expected.P("maxCars").GetInt32()), "maxCars");
            Assert.That(report.StuckCars, Is.Empty);
        }

        [Test]
        public void SoakWith35CarsIsClean()
        {
            var graph = Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph"));
            var report = TrafficRun.Run(new TrafficRunOptions { Graph = graph, Seconds = 600, Seed = 1704, Quality = Quality.High, Density = 35.0 / 26 });
            TestContext.Progress.WriteLine($"soak: max cars {report.MaxCars}, entries {string.Join(",", report.Entries)}, conflicts {report.Conflicts}, red {report.RedLight}, stuck {report.StuckCars.Count}, still {report.LongestStandstill:0}s, recoveries {report.Stats.Recoveries}");
            Assert.That(report.MaxCars, Is.EqualTo(35));
            Assert.That(report.RedLight, Is.Zero);
            Assert.That(report.StuckCars, Is.Empty);
        }

        [Test]
        public void SignalFacesFollowTheGreenGroup()
        {
            var state = new SignalState { Green = "x", Interval = "green" };
            Assert.That(SignalFaces.For(state, "x"), Is.EqualTo(SignalLamp.Green));
            Assert.That(SignalFaces.For(state, "z"), Is.EqualTo(SignalLamp.Red));
            state = new SignalState { Green = "z:-1", Interval = "green" };
            Assert.That(SignalFaces.For(state, "z"), Is.EqualTo(SignalLamp.Left));
            Assert.That(SignalFaces.For(state, "x"), Is.EqualTo(SignalLamp.Red));
            state = new SignalState { Green = "x", Interval = "clear" };
            Assert.That(SignalFaces.For(state, "x"), Is.EqualTo(SignalLamp.Amber));
            Assert.That(SignalFaces.For(state, "x", amber: false), Is.EqualTo(SignalLamp.Green));
            Assert.That(SignalFaces.For(new SignalState { Green = null }, "x"), Is.EqualTo(SignalLamp.Red));
        }
    }
}
