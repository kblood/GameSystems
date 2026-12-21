using System;
using NUnit.Framework;

namespace GameSystems.Weather.Tests
{
    public class CityRhythmTests
    {
        [Test]
        public void FullAtNoonFewerAtNightFewestInTheSmallHours()
        {
            Assert.That(CityRhythm.Walkers(12), Is.EqualTo(1));
            Assert.That(CityRhythm.Cars(12), Is.EqualTo(1));
            Assert.That(CityRhythm.Walkers(17.5), Is.GreaterThan(0.75), "people go home");
            Assert.That(CityRhythm.Cars(17.5), Is.EqualTo(1), "the evening rush");
            Assert.That(CityRhythm.Walkers(0), Is.InRange(0.35, 0.5));
            Assert.That(CityRhythm.Walkers(3), Is.InRange(0.3, 0.4));
            Assert.That(CityRhythm.Cars(3), Is.EqualTo(0.5).Within(1e-9));
        }

        [Test]
        public void RainThinsBothAndNeverEmptiesTheStreet()
        {
            for (double h = 0; h < 24; h += 0.25)
            {
                Assert.That(CityRhythm.Walkers(h, 1), Is.LessThan(CityRhythm.Walkers(h)));
                Assert.That(CityRhythm.Cars(h, 1), Is.LessThan(CityRhythm.Cars(h)));
                Assert.That(CityRhythm.Walkers(h, 1), Is.GreaterThan(0.2));
                Assert.That(CityRhythm.Cars(h, 1), Is.GreaterThan(0.4));
            }
        }

        [Test]
        public void EverythingIsContinuousRoundTheClock()
        {
            const double Step = 1 / 60.0; // a game minute: a second of play
            for (double h = 0; h < 24; h += Step)
            {
                Assert.That(CityRhythm.Walkers(h + Step), Is.EqualTo(CityRhythm.Walkers(h)).Within(0.01), $"walkers at {h}");
                Assert.That(CityRhythm.Cars(h + Step), Is.EqualTo(CityRhythm.Cars(h)).Within(0.01), $"cars at {h}");
                var a = DayLight.At(h); var b = DayLight.At(h + Step);
                Assert.That(b.Level, Is.EqualTo(a.Level).Within(0.03), $"light at {h}");
                Assert.That(b.Dark, Is.EqualTo(a.Dark).Within(0.03), $"dark at {h}");
                double turn = a.Direction.X * b.Direction.X + a.Direction.Y * b.Direction.Y + a.Direction.Z * b.Direction.Z;
                if (turn < 0.999) Assert.That(Math.Max(a.Level, b.Level), Is.LessThan(0.002), $"the light turns round at {h} while it shines");
            }
        }

        [Test]
        public void NoonIsTheHighSunAndMidnightTheMoonInItsPlace()
        {
            var noon = DayLight.At(12); var midnight = DayLight.At(0);
            Assert.That(noon.Moon, Is.False); Assert.That(midnight.Moon, Is.True);
            foreach (var l in new[] { noon, midnight })
            {
                Assert.That(l.Level, Is.EqualTo(1));
                Assert.That(l.Glow, Is.EqualTo(0));
                Assert.That(l.Direction.Y, Is.EqualTo(noon.Direction.Y).Within(1e-12));
                Assert.That(l.Direction.X, Is.EqualTo(0).Within(1e-12));
            }
            Assert.That(noon.Dark, Is.EqualTo(0)); Assert.That(noon.SunMix, Is.EqualTo(1));
            Assert.That(midnight.Dark, Is.EqualTo(1));
            Assert.That(DayLight.At(18).Glow, Is.EqualTo(1).Within(1e-6));
        }

        [Test]
        public void LampsComeOnOneAfterTheOtherAndAllEndLit()
        {
            int lit = 0, mixed = 0;
            for (double p = 0; p <= 1; p += 0.01)
            {
                Assert.That(LampSpread.Level(0, p), Is.EqualTo(0));
                Assert.That(LampSpread.Level(1, p), Is.EqualTo(1).Within(1e-12));
                double half = LampSpread.Level(0.5, p);
                if (half >= 1) lit++; else if (half > 0) mixed++;
            }
            Assert.That(lit, Is.InRange(20, 60)); Assert.That(mixed, Is.InRange(5, 50));
            for (double x = -3000; x < 3000; x += 97)
                for (double z = -3000; z < 3000; z += 101)
                {
                    double p = LampSpread.Phase(x, z);
                    Assert.That(p, Is.InRange(0, 1));
                    Assert.That(LampSpread.Phase(x + 15, z), Is.EqualTo(p).Within(0.08), "the next lamp in the street");
                }
        }
    }
}
