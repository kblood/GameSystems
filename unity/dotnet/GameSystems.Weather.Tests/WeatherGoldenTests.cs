using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Weather.Tests
{
    using Map = Dictionary<string, object>;

    /// <summary>The weather core against goldens from extensions/weather/core.js, three seeds (Goldens/generate.mjs).</summary>
    public class WeatherGoldenTests
    {
        static JsonElement golden;
        static JsonElement Root => golden.ValueKind == JsonValueKind.Undefined ? golden = Golden.Load("weather.golden.json") : golden;
        public static readonly double[] Seeds = { 1, 1704, 20261209 };

        static JsonElement Run(double seed, string scenario) =>
            Root.GetProperty("runs").GetProperty(((long)seed).ToString()).GetProperty(scenario);

        static List<object> RunFor(WeatherSystem w, double seconds, double every, double[] frames = null, Action<WeatherSystem, double> onFrame = null)
        {
            frames ??= Readouts.Frames;
            var output = new List<object>();
            double t = 0, next = every;
            int i = 0;
            while (t < seconds - 1e-9)
            {
                double dt = Math.Min(frames[i++ % frames.Length], seconds - t);
                onFrame?.Invoke(w, t);
                w.Step(dt);
                t += dt;
                if (t >= next - 1e-9) { output.Add(Readouts.Sample(w)); next += every; }
            }
            return output;
        }

        static void Check(JsonElement expected, List<object> samples, List<WeatherEvent> events, WeatherSystem w, string what, Map extra = null)
        {
            var g = new Golden();
            Assert.That(samples.Count, Is.EqualTo(expected.GetProperty("samples").GetArrayLength()), $"{what} sample count");
            g.Compare(expected.GetProperty("samples"), samples, "samples");
            g.Compare(expected.GetProperty("events"), Readouts.Events(events), "events");
            g.Compare(expected.GetProperty("capture"), Readouts.Capture(w.Capture()), "capture");
            if (extra != null) foreach (var pair in extra) g.Compare(expected.GetProperty(pair.Key), pair.Value, pair.Key);
            g.AssertClean(what);
        }

        [TestCaseSource(nameof(Seeds))]
        public void SeededScheduleOverThreeHours(double seed)
        {
            var events = new List<WeatherEvent>();
            var w = new WeatherSystem(new WeatherOptions { Seed = seed, Auto = true, Hour = 9, Emit = events.Add });
            var samples = RunFor(w, 3 * 3600, 60, null, (sys, t) => sys.SetTimeOfDay(9 + t / 600));
            Check(Run(seed, "auto"), samples, events, w, $"auto seed {seed}");
        }

        [TestCaseSource(nameof(Seeds))]
        public void ManualStormSnowThawAndIce(double seed)
        {
            var events = new List<WeatherEvent>();
            var w = new WeatherSystem(new WeatherOptions { Seed = seed, Kind = "clear", Hour = 14, Climate = new WeatherClimate { BaseC = 1, DiurnalC = 5 }, Emit = events.Add });
            var samples = new List<object>();
            w.SetWeather("storm", 20);
            samples.AddRange(RunFor(w, 600, 10, new[] { 0.25 }));
            w.SetTimeOfDay(3);
            w.SetWeather("rain", 30);
            samples.AddRange(RunFor(w, 300, 20));
            w.SetWeather("overcast", 10);
            samples.AddRange(RunFor(w, 900, 30));
            w.SetWeather("snow", 30, 600);
            samples.AddRange(RunFor(w, 1200, 30));
            w.SetWeather("snow", 0);
            w.SetTimeOfDay(15);
            w.SetWeather("clear", 0);
            samples.AddRange(RunFor(w, 2400, 40, new[] { 2.5, 0.1, 4 }));
            var budgets = new Map();
            foreach (string tier in WeatherBudget.Tiers) { w.SetQuality(tier); budgets[tier] = Readouts.Budget(w); }
            Check(Run(seed, "manual"), samples, events, w, $"manual seed {seed}", new Map { ["budgets"] = budgets });
        }

        [TestCaseSource(nameof(Seeds))]
        public void HeldOverrideReleaseCycleAndCustomTable(double seed)
        {
            var events = new List<WeatherEvent>();
            var schedule = new WeatherSchedule()
                .SetDwell("clear", 60, 120).SetDwell("cloudy", 40, 90).SetDwell("overcast", 40, 90).SetDwell("rain", 60, 120).SetDwell("storm", 30, 60)
                .SetNext("clear", ("cloudy", 1), ("rain", 0.5))
                .SetNext("cloudy", ("overcast", 1), ("clear", 0.4), ("drizzle", 0.3))
                .SetNext("overcast", ("rain", 1), ("storm", 0.6), ("cloudy", 0.2))
                .SetNext("rain", ("storm", 1), ("overcast", 1))
                .SetNext("storm", ("rain", 1), ("clear", 0.2));
            var w = new WeatherSystem(new WeatherOptions
            {
                Seed = seed, Auto = true, Hour = 18, States = new[] { "clear", "cloudy", "overcast", "rain", "storm" },
                Presets = new Dictionary<string, IDictionary<string, double>>
                {
                    ["rain"] = new Dictionary<string, double> { ["rain"] = 0.8, ["wind"] = 7 },
                    ["drizzle"] = new Dictionary<string, double> { ["cloud"] = 0.8, ["rain"] = 0.25, ["fog"] = 0.1, ["wind"] = 3, ["minC"] = 1 },
                },
                Schedule = schedule, AutoTransitionMinS = 20, AutoTransitionMaxS = 40, DefaultTransitionS = 12, Emit = events.Add,
            });
            var samples = new List<object>();
            samples.AddRange(RunFor(w, 400, 10));
            w.SetWeather("fog", null, 150);
            samples.AddRange(RunFor(w, 400, 10));
            w.SetWeather("storm", 5);
            samples.AddRange(RunFor(w, 120, 2, new[] { 0.05, 0.4 }));
            w.ReleaseOverride();
            samples.AddRange(RunFor(w, 600, 10));
            w.SetAuto(false);
            samples.AddRange(RunFor(w, 100, 10));
            w.Cycle(1);
            samples.AddRange(RunFor(w, 60, 10));
            w.Cycle(-1, 0);
            samples.Add(Readouts.Sample(w));
            w.Cycle(-1, 3);
            w.SetAuto(true);
            samples.AddRange(RunFor(w, 900, 15));
            Check(Run(seed, "control"), samples, events, w, $"control seed {seed}");
        }

        [TestCaseSource(nameof(Seeds))]
        public void RestoresABrowserSaveAndContinuesTheSameWeather(double seed)
        {
            var expected = Run(seed, "checkpoint");
            // The C# side takes the same save itself, and it equals the browser's...
            var original = new WeatherSystem(new WeatherOptions { Seed = seed, Auto = true, Hour = 20, Kind = "overcast" });
            original.SetWeather("storm", 15, 400);
            RunFor(original, 700, 50);
            var g = new Golden();
            g.Compare(expected.GetProperty("saved"), Readouts.Capture(original.Capture()), "saved");
            g.AssertClean($"checkpoint save seed {seed}");
            // ...and restoring the browser's save into a differently seeded system continues the same weather.
            var events = new List<WeatherEvent>();
            var restored = new WeatherSystem(new WeatherOptions { Seed = seed + 99, Auto = false, Hour = 1, Emit = events.Add });
            restored.Restore(Readouts.Snapshot(expected.GetProperty("saved")));
            var samples = RunFor(restored, 1800, 15);
            Check(expected, samples, events, restored, $"checkpoint seed {seed}");
        }
    }
}
