using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Weather.Tests
{
    public class WeatherUnitTests
    {
        [Test]
        public void CoreHasNoUnityEngineReference()
        {
            var references = typeof(WeatherSystem).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToList();
            Assert.That(references.Any(n => n.StartsWith("UnityEngine", StringComparison.Ordinal) || n.StartsWith("Unity.", StringComparison.Ordinal)), Is.False,
                string.Join(", ", references));
            // The Unity side enforces the same with the asmdef.
            string asmdef = Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../../Packages/com.gamesystems.weather/Runtime/Core/GameSystems.Weather.asmdef");
            var json = JsonDocument.Parse(File.ReadAllText(asmdef)).RootElement;
            Assert.That(json.GetProperty("noEngineReferences").GetBoolean(), Is.True);
            Assert.That(json.GetProperty("references").GetArrayLength(), Is.EqualTo(0));
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(asmdef), "*.cs"))
                Assert.That(File.ReadAllText(file), Does.Not.Contain("UnityEngine"), file);
        }

        [Test]
        public void RngMatchesTheJsStreams()
        {
            // extensions/weather/rng.js: subSeed(1704, 'schedule') and the first values of createRng(1), createRng(0).
            Assert.That(WeatherRng.SubSeed(1704, "schedule"), Is.EqualTo(JsGolden.SubSeedSchedule1704));
            var a = new WeatherRng(1);
            foreach (double v in JsGolden.Rng1) Assert.That(a.Next(), Is.EqualTo(v));
            var zero = new WeatherRng(0);
            Assert.That(zero.State, Is.EqualTo(WeatherRng.ZeroSeedState));
            Assert.That(new WeatherRng(-1).State, Is.EqualTo(uint.MaxValue));
            Assert.That(new WeatherRng(4294967297.7).State, Is.EqualTo(1u));
        }

        [Test]
        public void RoundsHalvesUpLikeJs()
        {
            Assert.That(JsMath.Round(2.5), Is.EqualTo(3));
            Assert.That(JsMath.Round(-2.5), Is.EqualTo(-2));
            Assert.That(JsMath.Round(1234.4999), Is.EqualTo(1234));
        }

        [Test]
        public void ValidatesLikeJs()
        {
            Assert.Throws<ArgumentException>(() => new WeatherSystem(new WeatherOptions { Kind = "monsoon" }));
            Assert.Throws<ArgumentException>(() => new WeatherSystem(new WeatherOptions { Presets = new Dictionary<string, IDictionary<string, double>> { ["9bad"] = new Dictionary<string, double>() } }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherSystem(new WeatherOptions
            { Presets = new Dictionary<string, IDictionary<string, double>> { ["haze"] = new Dictionary<string, double> { ["fog"] = 2 } } }));
            var w = new WeatherSystem();
            Assert.Throws<ArgumentOutOfRangeException>(() => w.Step(3601));
            Assert.Throws<ArgumentOutOfRangeException>(() => w.Step(-1));
            Assert.Throws<ArgumentException>(() => w.SetWeather("hail"));
            Assert.Throws<ArgumentOutOfRangeException>(() => w.SetQuality("ultra"));
            w.Dispose();
            w.Step(1);
            Assert.Throws<InvalidOperationException>(() => w.SetWeather("rain"));
        }

        [Test]
        public void SameSeedSameWeatherAtAnyFrameRate()
        {
            var a = new WeatherSystem(new WeatherOptions { Seed = 7, Auto = true });
            var b = new WeatherSystem(new WeatherOptions { Seed = 7, Auto = true });
            for (int i = 0; i < 3600; i++) a.Step(1);
            for (int i = 0; i < 60; i++) b.Step(60);
            Assert.That(b.Kind, Is.EqualTo(a.Kind));
            Assert.That(b.Wetness, Is.EqualTo(a.Wetness).Within(1e-9));
            Assert.That(b.CloudCover, Is.EqualTo(a.CloudCover).Within(1e-12));
        }

        [Test]
        public void EventsRaisedInsideTheEmitterAreDeliveredInOrder()
        {
            var names = new List<string>();
            WeatherSystem w = null;
            w = new WeatherSystem(new WeatherOptions
            {
                Emit = e => { names.Add(e.Name + ":" + (e.To ?? e.Kind)); if (e.Name == WeatherEvent.Change && e.To == "rain") w.SetWeather("fog", 0); },
            });
            w.SetWeather("rain", 0);
            Assert.That(names, Is.EqualTo(new[] { "weather:change:rain", "weather:settled:rain", "weather:change:fog", "weather:settled:fog" }));
        }

        [Test]
        public void ClockAndSunBasics()
        {
            var noon = SkyClock.SunDirection(12);
            Assert.That(noon.Y, Is.GreaterThan(0.9));
            Assert.That(SkyClock.MoonDirection(12).Y, Is.EqualTo(-noon.Y));
            Assert.That(noon.ToLeftHanded().Z, Is.EqualTo(noon.Z));
            Assert.That(SkyClock.LampsOn(23), Is.True);
            Assert.That(SkyClock.LampsOn(12), Is.False);
            var clock = new DayClock(23.5, 1440);
            Assert.That(clock.Tick(60), Is.EqualTo(30));
            Assert.That(clock.Hour, Is.EqualTo(0.5));
            Assert.That(clock.Label, Is.EqualTo("00:30"));
            var lit = SkyLighting.Compute(12, new WeatherSystem());
            Assert.That(lit.Sun, Is.GreaterThan(3.5));
            Assert.Throws<ArgumentException>(() => LightingPreset.Get("neon"));
        }

        [Test]
        public void PrecipitationCountFollowsThreePrecip()
        {
            // three-precip.js update: Math.round(budget * Math.pow(Math.min(1, rain / 0.9), 0.85)).
            int[] budgets = WeatherBudget.Tiers.Select(t => WeatherBudget.ForTier(t).Rain).ToArray();
            Assert.That(budgets, Is.EqualTo(new[] { 0, 520, 1100, 2000 }));
            Assert.That(budgets.Select(b => WeatherBudget.PrecipitationCount(b, 0.55)), Is.EqualTo(new[] { 0, 342, 724, 1316 }));
            Assert.That(budgets.Select(b => WeatherBudget.PrecipitationCount(b, 1.0)), Is.EqualTo(budgets));
            Assert.That(WeatherBudget.PrecipitationCount(2000, 0.9), Is.EqualTo(2000));
            Assert.That(WeatherBudget.PrecipitationCount(2000, 0), Is.EqualTo(0));
            Assert.That(WeatherBudget.PrecipitationCount(2000, -1), Is.EqualTo(0));
            Assert.That(WeatherBudget.PrecipitationCount(2000, double.NaN), Is.EqualTo(0));
            // Half rounds up as in JS: 2 * (0.45 / 0.9)^0.85 = 1.11 -> 1; 1 * 1 = 1.
            Assert.That(WeatherBudget.PrecipitationCount(2, 0.45), Is.EqualTo((int)Math.Floor(2 * Math.Pow(0.5, 0.85) + 0.5)));
        }
    }

    static class JsGolden
    {
        // From extensions/weather/rng.js: subSeed(1704, 'schedule') and the first five createRng(1).next().
        public const uint SubSeedSchedule1704 = 91208628;
        public static readonly double[] Rng1 = { 0.6270739405881613, 0.002735721180215478, 0.5274470399599522, 0.9810509674716741, 0.9683778982143849 };
    }
}
