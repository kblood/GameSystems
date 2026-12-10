using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Weather.Tests
{
    /// <summary>
    /// The day clock and the sun/moon maths against goldens from extensions/sky/clock.js and core.js (the browser build's
    /// time-weather.js maths; Goldens/check-opencity.mjs ties the two), driven by each seed's weather.
    /// </summary>
    public class SkyGoldenTests
    {
        static JsonElement golden;
        static JsonElement Root => golden.ValueKind == JsonValueKind.Undefined ? golden = Golden.Load("sky.golden.json") : golden;

        [TestCaseSource(typeof(WeatherGoldenTests), nameof(WeatherGoldenTests.Seeds))]
        public void SeededDayWithItsWeather(double seed)
        {
            var expected = Root.GetProperty("runs").GetProperty(((long)seed).ToString());
            double start = seed % 2400 / 100;
            Assert.That(start, Is.EqualTo(expected.GetProperty("start").GetDouble()));
            var clock = new DayClock(start, 600);
            var w = new WeatherSystem(new WeatherOptions { Seed = seed, Auto = true, Hour = start });
            double[] dts = { 0.016, 0.033, 0.25, 1.7, 45, 0.5 };
            var frames = new List<object>();
            for (int i = 0; i < 2400; i++)
            {
                double dt = dts[i % dts.Length];
                double step = clock.Tick(dt);
                w.SetTimeOfDay(clock.Hour);
                w.Step(step);
                if (i % 8 != 0) continue;
                var frame = Readouts.SkyFrame(clock.Hour, w.RainIntensity, w.SnowIntensity, w.FogDensity, w.StormLevel, w.CloudCover, w.Sunlight,
                    w.ShelterUrgency(), i % 16 == 0 ? 0 : 0.05 + (i % 7) * 0.06);
                frame["i"] = i; frame["dt"] = dt; frame["step"] = step; frame["weatherKind"] = w.Kind;
                frames.Add(frame);
            }
            var g = new Golden();
            g.Compare(expected.GetProperty("frames"), frames, "frames");
            g.AssertClean($"sky day seed {seed}");
        }

        [Test]
        public void HourSweepUnderThreeSkies()
        {
            var expected = Root.GetProperty("sweep");
            var actual = new List<object>();
            foreach (var row in expected.EnumerateArray())
            {
                var sky = row.GetProperty("sky");
                double D(string k) => sky.GetProperty(k).GetDouble();
                var frame = Readouts.SkyFrame(row.GetProperty("hour").GetDouble(), D("rain"), D("snow"), D("fog"), D("storm"), D("cloud"), D("sunlight"),
                    D("shelter"), row.GetProperty("envIrradiance").GetDouble());
                var input = new Dictionary<string, object>();
                foreach (var p in sky.EnumerateObject()) input[p.Name] = p.Value.GetDouble();
                frame["sky"] = input;
                actual.Add(frame);
            }
            var g = new Golden();
            g.Compare(expected, actual, "sweep");
            g.AssertClean("sky sweep");
        }
    }
}
