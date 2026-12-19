using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Weather.Tests
{
    public class PlayWeatherTests
    {
        static List<(double At, string Kind)> Run(double seed, double seconds, double dt = 0.5)
        {
            var changes = new List<(double, string)>();
            var w = new WeatherSystem(PlayWeather.Options(seed));
            w.SetEmitter(e => { if (e.Name == WeatherEvent.Change) changes.Add((e.Time, e.To)); });
            for (double t = 0; t < seconds; t += dt) w.Step(dt);
            return changes;
        }

        [Test]
        public void TheCycleVisitsOnlyClearOvercastAndRainInOrder()
        {
            foreach (double seed in new[] { 1.0, 7, 1704, 99 })
            {
                var changes = Run(seed, 4 * 3600);
                Assert.That(changes.Count, Is.GreaterThan(10), $"seed {seed}");
                Assert.That(changes.Select(c => c.Kind).Distinct(), Is.SubsetOf(PlayWeather.Kinds), $"seed {seed}");
                Assert.That(changes.Any(c => c.Kind == "rain"), $"seed {seed}: no rain in four hours");
                string last = "clear";
                foreach (var (at, kind) in changes)
                {
                    // clear never jumps straight to rain, and rain never clears at once: overcast lies between them.
                    Assert.That(last == "clear" && kind == "rain" || last == "rain" && kind == "clear", Is.False, $"seed {seed} at {at}: {last} -> {kind}");
                    last = kind;
                }
            }
        }

        [Test]
        public void TheScheduleIsSeededAndFrameRateFree()
        {
            var a = Run(1704, 3600, 1.0 / 60);
            var b = Run(1704, 3600, 0.5);
            Assert.That(a.Select(c => c.Kind), Is.EqualTo(b.Select(c => c.Kind)));
            for (int i = 0; i < a.Count; i++) Assert.That(a[i].At, Is.EqualTo(b[i].At).Within(1e-6));
            Assert.That(Run(2, 3600).Select(c => (c.At, c.Kind)), Is.Not.EqualTo(a.Select(c => (c.At, c.Kind))));
            // The first change comes inside the clear dwell (5-10 min).
            Assert.That(a[0].At, Is.InRange(300, 600));
            Assert.That(a[0].Kind, Is.EqualTo("overcast"));
        }

        [Test]
        public void ABlendIsSmoothAndTheRainComesAfterTheCloud()
        {
            var w = new WeatherSystem(PlayWeather.Options(5, "overcast"));
            w.SetWeather("rain", 60);
            double lastGloom = PlayWeather.Sky(w).Gloom, cloudAtRainStart = -1;
            for (int i = 0; i < 70 * 10; i++)
            {
                w.Step(0.1);
                var sky = PlayWeather.Sky(w);
                Assert.That(Math.Abs(sky.Gloom - lastGloom), Is.LessThan(0.01), $"step {i}");
                if (cloudAtRainStart < 0 && w.RainIntensity > 0.01) cloudAtRainStart = w.CloudCover;
                lastGloom = sky.Gloom;
            }
            Assert.That(cloudAtRainStart, Is.GreaterThan(0.88));
            Assert.That(w.RainIntensity, Is.EqualTo(0.55).Within(1e-9));
        }

        [Test]
        public void SkyWeights()
        {
            var clear = PlayWeather.Sky(WeatherPresets.Get("clear")[WeatherPreset.Cloud], 0);
            var cloudy = PlayWeather.Sky(WeatherPresets.Get("cloudy")[WeatherPreset.Cloud], 0);
            var overcast = PlayWeather.Sky(WeatherPresets.Get("overcast")[WeatherPreset.Cloud], 0, 0.04);
            var rain = PlayWeather.Sky(WeatherPresets.Get("rain")[WeatherPreset.Cloud], 0.55, 0.08);
            Assert.That(clear.Gloom, Is.EqualTo(0));
            Assert.That(clear.Sun, Is.EqualTo(1));
            Assert.That(clear.Rain, Is.EqualTo(0));
            Assert.That(cloudy.Gloom, Is.LessThan(0.1), "a few clouds are not gloomy");
            Assert.That(overcast.Gloom, Is.InRange(0.6, 0.8));
            Assert.That(overcast.Sun, Is.InRange(0.2, 0.35));
            Assert.That(rain.Gloom, Is.EqualTo(1).Within(1e-9));
            Assert.That(rain.Rain, Is.EqualTo(1).Within(1e-9));
            Assert.That(rain.Sun, Is.InRange(0.15, 0.2));
            // Monotone in the cloud.
            double last = -1;
            for (double c = 0; c <= 1; c += 0.01) { double g = PlayWeather.Sky(c, 0).Gloom; Assert.That(g, Is.GreaterThanOrEqualTo(last)); last = g; }
        }

        [Test]
        public void LampsSwitchWithHysteresis()
        {
            var lamps = new LampSwitch();
            Assert.That(lamps.Step(1, 0.2), Is.False);
            Assert.That(lamps.On, Is.False);
            Assert.That(lamps.Step(0.5, 0.55), Is.True);
            Assert.That(lamps.On && lamps.Level > 0 && lamps.Level < 1);
            // Hovering round the threshold does not flip it back.
            for (int i = 0; i < 50; i++) lamps.Step(0.1, i % 2 == 0 ? 0.45 : 0.52);
            Assert.That(lamps.On && lamps.Flips == 1);
            Assert.That(lamps.Level, Is.EqualTo(1));
            Assert.That(lamps.Step(0.1, 0.3), Is.True);
            Assert.That(lamps.On, Is.False);
            for (int i = 0; i < 30; i++) lamps.Step(0.1, 0.3);
            Assert.That(lamps.Level, Is.EqualTo(0));
            // Overcast and rain light them by day; a few clouds do not; the night does.
            Assert.That(LampSwitch.Darkness(0, PlayWeather.Sky(0.88, 0).Gloom), Is.GreaterThanOrEqualTo(lamps.OnAbove));
            Assert.That(LampSwitch.Darkness(0, PlayWeather.Sky(0.52, 0).Gloom), Is.LessThan(lamps.OffBelow));
            Assert.That(LampSwitch.Darkness(1, 0), Is.EqualTo(1));
            lamps.Reset(1);
            Assert.That(lamps.On && lamps.Level == 1);
        }

        [Test]
        public void WetGripCurve()
        {
            Assert.That(WetRoad.Grip(0, 0, 0), Is.EqualTo(1));
            double settled = WetRoad.Grip(1, 1, 1);
            Assert.That(settled, Is.EqualTo(0.72).Within(1e-9));
            Assert.That(WetRoad.Grip(1, 0, 0), Is.EqualTo(0.84).Within(1e-9));
            Assert.That(WetRoad.Grip(5, 5, 5), Is.EqualTo(settled), "inputs clamp");
            Assert.That(WetRoad.Grip(double.NaN, 0, 0), Is.EqualTo(1));
            // Monotone: wetter is never grippier.
            for (double w = 0; w <= 1; w += 0.05)
                Assert.That(WetRoad.Grip(w + 0.05, w, w), Is.LessThanOrEqualTo(WetRoad.Grip(w, w, w)));
            // A stop from 50 km/h: about 10 m dry, a third longer in settled rain, not twice.
            double v = 50 / 3.6, dry = WetRoad.StopDistance(v, 1, 1), wet = WetRoad.StopDistance(v, 1, settled);
            Assert.That(dry, Is.EqualTo(9.83).Within(0.01));
            Assert.That(wet / dry, Is.InRange(1.3, 1.45));
        }

        [Test]
        public void TheRoadGetsWetUnderRainAndDriesAfter()
        {
            var w = new WeatherSystem(PlayWeather.Options(3, "clear"));
            Assert.That(WetRoad.Grip(w), Is.EqualTo(1));
            w.SetWeather("rain", 0);
            for (int i = 0; i < 60; i++) w.Step(1);
            double wet = WetRoad.Grip(w);
            Assert.That(wet, Is.LessThan(0.85), "a minute of rain");
            for (int i = 0; i < 540; i++) w.Step(1);
            Assert.That(WetRoad.Grip(w), Is.EqualTo(0.72).Within(0.02), "settled rain");
            w.SetWeather("clear", 0);
            for (int i = 0; i < 1800; i++) w.Step(1);
            Assert.That(WetRoad.Grip(w), Is.GreaterThan(0.9), "half an hour of sun");
        }
    }
}
