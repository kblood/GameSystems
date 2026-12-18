using System.Collections.Generic;
using GameSystems.Soundscape;
using NUnit.Framework;

namespace GameSystems.Soundscape.Tests
{
    public class MixTests
    {
        [Test]
        public void EveryBusHasADefaultAndALabel()
        {
            Assert.That(MixBus.All[0], Is.EqualTo(MixBus.Master));
            Assert.That(MixBus.Groups, Has.No.Member(MixBus.Master));
            foreach (string bus in MixBus.All)
            {
                Assert.That(MixBus.Default(bus), Is.InRange(0.5, 1.0), bus);
                Assert.That(MixBus.Label(bus), Is.Not.Empty, bus);
                Assert.That(MixBus.IsBus(bus), bus);
            }
            Assert.That(MixBus.Default(MixBus.Master), Is.EqualTo(1.0), "the master is not held back at 0.7 any more");
            Assert.That(MixBus.Default(MixBus.Music), Is.LessThan(MixBus.Default(MixBus.Sfx)), "the radio sits under the effects");
            Assert.That(MixBus.IsBus("Radio"), Is.False);
        }

        [Test]
        public void DecibelsRoundTripAndSilenceIsMinus80()
        {
            Assert.That(MixBus.ToDecibels(1), Is.EqualTo(0).Within(1e-9));
            Assert.That(MixBus.ToDecibels(0.5), Is.EqualTo(-6.0206).Within(1e-3));
            Assert.That(MixBus.ToDecibels(0), Is.EqualTo(MixBus.SilentDb));
            Assert.That(MixBus.ToDecibels(-1), Is.EqualTo(MixBus.SilentDb));
            Assert.That(MixBus.ToDecibels(double.NaN), Is.EqualTo(MixBus.SilentDb));
            Assert.That(MixBus.ToDecibels(1000), Is.EqualTo(20));
            foreach (double v in new[] { 0.05, 0.3, 0.7, 1.0 })
                Assert.That(MixBus.FromDecibels(MixBus.ToDecibels(v)), Is.EqualTo(v).Within(1e-9));
            Assert.That(MixBus.FromDecibels(-80), Is.EqualTo(0));
        }

        [Test]
        public void RoundClampsToFivePercent()
        {
            Assert.That(MixBus.Round(0.73), Is.EqualTo(0.75));
            Assert.That(MixBus.Round(0.72), Is.EqualTo(0.7));
            Assert.That(MixBus.Round(1.4), Is.EqualTo(1));
            Assert.That(MixBus.Round(-0.2), Is.EqualTo(0));
            Assert.That(MixBus.Round(double.NaN), Is.EqualTo(0));
        }

        [Test]
        public void LevelsStepClampMuteAndNotify()
        {
            var mix = new MixLevels();
            var seen = new List<string>();
            mix.Changed += b => seen.Add(b ?? "<mute>");
            Assert.That(mix.Level(MixBus.Music), Is.EqualTo(0.7));
            mix.Step(MixBus.Music, +1);
            Assert.That(mix.Level(MixBus.Music), Is.EqualTo(0.8).Within(1e-12));
            for (int i = 0; i < 5; i++) mix.Step(MixBus.Music, +1);
            Assert.That(mix.Level(MixBus.Music), Is.EqualTo(1.0));
            mix.Step(MixBus.Master, +1);
            Assert.That(seen, Is.EqualTo(new[] { "Music", "Music", "Music" }), "no event when a step changes nothing");

            mix.SetMuted(true);
            Assert.That(mix.Effective(MixBus.Master), Is.EqualTo(0));
            Assert.That(mix.Decibels(MixBus.Voice), Is.EqualTo(MixBus.SilentDb));
            Assert.That(mix.Level(MixBus.Voice), Is.EqualTo(1.0), "muting keeps the levels");
            mix.SetMuted(false);
            Assert.That(mix.Decibels(MixBus.Voice), Is.EqualTo(0).Within(1e-9));
            Assert.That(seen[seen.Count - 1], Is.EqualTo("<mute>"));

            mix.Reset();
            foreach (string bus in MixBus.All) Assert.That(mix.Level(bus), Is.EqualTo(MixBus.Default(bus)));
            Assert.Throws<System.ArgumentException>(() => mix.Level("Radio"));
        }

        [Test]
        public void LoadAndSaveRoundTripThroughAStore()
        {
            var store = new Dictionary<string, double>();
            var a = new MixLevels();
            a.Set(MixBus.Ambience, 0.25);
            a.Set(MixBus.Master, 0.6);
            a.SetMuted(true);
            a.Save("opencity.mix", (k, v) => store[k] = v);
            Assert.That(store.Keys, Is.SupersetOf(new[] { "opencity.mix.ambience", "opencity.mix.master", "opencity.mix.muted", "opencity.mix.sfx" }));

            var b = new MixLevels();
            b.Load("opencity.mix", k => store.TryGetValue(k, out double v) ? v : (double?)null);
            Assert.That(b.Level(MixBus.Ambience), Is.EqualTo(0.25));
            Assert.That(b.Level(MixBus.Master), Is.EqualTo(0.6));
            Assert.That(b.Muted, Is.True);

            var c = new MixLevels();
            c.Load("opencity.mix", k => k.EndsWith(".music") ? double.NaN : (double?)null);
            Assert.That(c.Level(MixBus.Music), Is.EqualTo(MixBus.Default(MixBus.Music)), "an unreadable value keeps the default");
            Assert.That(c.Muted, Is.False);
        }
    }

    public class AmbienceTests
    {
        static AmbienceMix At(string district, double hour, double rain = 0, double shelter = 0) =>
            Ambience.Evaluate(new AmbienceInput { District = district, Hour = hour, Rain = rain, Shelter = shelter });

        [Test]
        public void BirdsByDayInsectsByNight()
        {
            var noon = At("suburb", 12);
            var midnight = At("suburb", 0);
            Assert.That(noon.Birds, Is.GreaterThan(0.5));
            Assert.That(noon.Insects, Is.EqualTo(0));
            Assert.That(midnight.Birds, Is.EqualTo(0));
            Assert.That(midnight.Insects, Is.GreaterThan(0.4));
            Assert.That(At("suburb", 6.5).Birds, Is.GreaterThan(At("suburb", 9).Birds * 0.9), "a dawn chorus");
            Assert.That(Ambience.Daylight(-12), Is.EqualTo(Ambience.Daylight(12)));
            Assert.That(Ambience.Daylight(double.NaN), Is.EqualTo(1));
        }

        [Test]
        public void TheCityHumsLouderDowntownAndAtRushHour()
        {
            Assert.That(At("downtown", 12).Traffic, Is.GreaterThan(At("suburb", 12).Traffic * 1.5));
            Assert.That(At("downtown", 12).Birds, Is.LessThan(At("suburb", 12).Birds));
            Assert.That(At("downtown", 8).Traffic, Is.GreaterThan(At("downtown", 3).Traffic * 2));
            Assert.That(At("downtown", 3).Traffic, Is.GreaterThan(0.15), "a city is never silent");
            Assert.That(At("nowhere", 12).Traffic, Is.EqualTo(At("downtown", 12).Traffic), "unknown districts sound like downtown");
            Assert.That(Ambience.TrafficShare(23.999), Is.EqualTo(Ambience.TrafficShare(0)).Within(1e-3));
        }

        [Test]
        public void RainHushesTheWildlifeAndACarMufflesTheOutside()
        {
            Assert.That(At("suburb", 12).Rain, Is.EqualTo(0));
            var wet = At("suburb", 12, rain: 1);
            Assert.That(wet.Rain, Is.EqualTo(1));
            Assert.That(wet.Birds, Is.LessThan(At("suburb", 12).Birds * 0.2));
            Assert.That(At("suburb", 12, rain: 0.25).Rain, Is.EqualTo(0.5).Within(1e-9));

            var car = At("downtown", 12, rain: 1, shelter: 1);
            var street = At("downtown", 12, rain: 1);
            Assert.That(car.Traffic, Is.LessThan(street.Traffic));
            Assert.That(car.TrafficCutoffHz, Is.LessThan(street.TrafficCutoffHz));
            Assert.That(car.RainCutoffHz, Is.LessThan(street.RainCutoffHz));
            Assert.That(car.Rain, Is.GreaterThan(0.5), "rain still drums on the roof");
            foreach (var m in new[] { car, street, wet, At("midrise", 19.7, 0.4, 0.3) })
                foreach (double g in new[] { m.Traffic, m.Birds, m.Insects, m.Rain }) Assert.That(g, Is.InRange(0.0, 1.0));
        }

        [Test]
        public void ApproachEasesWithTheTimeConstant()
        {
            Assert.That(Ambience.Approach(0, 1, 1, 1), Is.EqualTo(1 - System.Math.Exp(-1)).Within(1e-12));
            Assert.That(Ambience.Approach(0.3, 1, 0, 1), Is.EqualTo(0.3));
            Assert.That(Ambience.Approach(0.3, 1, 0.1, 0), Is.EqualTo(1));
            double v = 0;
            for (int i = 0; i < 600; i++) v = Ambience.Approach(v, 0.8, 1 / 60.0, 1.5);
            Assert.That(v, Is.EqualTo(0.8).Within(0.02));
        }
    }

    public class ThunderTests
    {
        [Test]
        public void FarThunderIsLaterQuieterAndDuller()
        {
            var near = Thunder.Plan(300, 1, 5, 1);
            var far = Thunder.Plan(6000, 1, 5, 1);
            Assert.That(near.DelayS, Is.EqualTo(300 / 343.0).Within(1e-9));
            Assert.That(far.DelayS, Is.EqualTo(6000 / 343.0).Within(1e-9));
            Assert.That(far.Gain, Is.LessThan(near.Gain));
            Assert.That(far.CutoffHz, Is.LessThan(near.CutoffHz));
            Assert.That(far.Pitch, Is.LessThan(near.Pitch));
            Assert.That(near.Gain, Is.EqualTo(1));
            Assert.That(Thunder.Plan(50000, 1, 5, 1).CutoffHz, Is.EqualTo(Thunder.FarCutoffHz));
            Assert.That(Thunder.Plan(50000, 1, 5, 1).Gain, Is.GreaterThan(0));
            Assert.That(Thunder.Plan(double.NaN, double.NaN, 0, 1).Variant, Is.EqualTo(0));
        }

        [Test]
        public void SeedsSpreadOverTheVariants()
        {
            var hits = new int[5];
            for (uint s = 0; s < 500; s++) hits[Thunder.Plan(1000, 1, 5, s).Variant]++;
            foreach (int h in hits) Assert.That(h, Is.InRange(60, 140));
            Assert.That(Thunder.Plan(1000, 1, 5, 42).Variant, Is.EqualTo(Thunder.Plan(1000, 1, 5, 42).Variant));
        }
    }

    public class HornTests
    {
        [Test]
        public void EachClassHasItsOwnHorn()
        {
            Assert.That(Horns.ClassOf("mote_hatch"), Is.EqualTo("hatch"));
            Assert.That(Horns.ClassOf("Halden_SUV"), Is.EqualTo("suv"));
            Assert.That(Horns.ClassOf(null), Is.EqualTo("sedan"));
            var hatch = Horns.For("mote_hatch");
            var coupe = Horns.For("vireo_coupe");
            var suv = Horns.For("halden_suv");
            Assert.That(new[] { hatch.Voice, coupe.Voice, suv.Voice }, Is.Unique);
            Assert.That(Horns.For("some_limo").Class, Is.EqualTo("sedan"));
            Assert.That(Horns.For("big_truck").Pitch, Is.LessThan(suv.Pitch));
        }

        [Test]
        public void ATapStillBeepsAndAHoldHolds()
        {
            var env = new HornEnvelope();
            double dt = 1 / 60.0;
            env.Step(true, dt);
            Assert.That(env.Level, Is.EqualTo(1), "attack under a frame");
            Assert.That(env.Blasts, Is.EqualTo(1));
            double t = dt;
            while (env.Sounding && t < 1) { env.Step(false, dt); t += dt; }
            Assert.That(t, Is.InRange(HornEnvelope.MinimumS, HornEnvelope.MinimumS + HornEnvelope.ReleaseS + 3 * dt), "a tap is a short beep");

            for (int i = 0; i < 120; i++) env.Step(true, dt);
            Assert.That(env.Level, Is.EqualTo(1));
            Assert.That(env.Held, Is.EqualTo(2).Within(0.02));
            Assert.That(env.Blasts, Is.EqualTo(2));
            env.Step(false, 0.045);
            Assert.That(env.Level, Is.EqualTo(0.5).Within(1e-9));
            env.Stop();
            Assert.That(env.Sounding, Is.False);
        }
    }
}
