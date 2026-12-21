using System;

namespace GameSystems.Weather
{
    /// <summary>
    /// How busy a city is by the hour and the weather, as shares of a tier's full crowd and traffic. Both are exactly 1 at noon in
    /// clear weather, and both are continuous over midnight.
    /// </summary>
    public static class CityRhythm
    {
        /// <summary>What the small hours take off the pavements (on top of <see cref="SkyClock.StreetDensity"/>) and off the roads.</summary>
        public const double LateWalkers = 0.45, LateCars = 0.5;
        /// <summary>What heavy weather takes off the roads: people still drive in the rain.</summary>
        public const double RainCars = 0.1;

        /// <summary>0 by day .. 1 in the small hours: rises from <paramref name="from"/> to <paramref name="full"/> (evening hours that
        /// may pass 24), falls from <paramref name="until"/> to <paramref name="gone"/> (morning hours).</summary>
        public static double Late(double hour, double from, double full, double until, double gone)
        {
            hour = SkyClock.WrapHour(hour);
            double evening = hour < 12 ? hour + 24 : hour;
            return SkyClock.Smoothstep(evening, from, full) * (1 - SkyClock.Smoothstep(evening, until + 24, gone + 24));
        }

        /// <summary>The share of the crowd out walking: fewer at night, fewest from 1 to 4, up to a third fewer in bad weather.</summary>
        public static double Walkers(double hour, double shelterUrgency = 0) =>
            SkyClock.StreetDensity(hour, PlayWeather.Clamp01(shelterUrgency)) * (1 - LateWalkers * Late(hour, 21, 25, 4, 6.5));

        /// <summary>The share of the traffic on the road: full by day and through the evening rush, half of it from midnight to 4:30.</summary>
        public static double Cars(double hour, double shelterUrgency = 0) =>
            (1 - LateCars * Late(hour, 19.5, 24, 4.5, 7)) * (1 - RainCars * PlayWeather.Clamp01(shelterUrgency));
    }

    /// <summary>
    /// The one light that casts the street's shadows through the day: the sun while it is up, the moon (opposite the sun on the same
    /// path, so highest at midnight) while it is down. Its <see cref="Level"/> is 0 when one takes over from the other, so the light
    /// may turn round without a visible step.
    /// </summary>
    public readonly struct DayLight
    {
        /// <summary>The sun's height (y of its direction) and the light's direction (towards the light, JS frame).</summary>
        public readonly double SunY;
        public readonly Double3 Direction;
        public readonly bool Moon;
        /// <summary>0 at the horizon .. 1 high up: the share of the sun's, or the moon's, full intensity.</summary>
        public readonly double Level;
        /// <summary>0 by day .. 1 at night (<see cref="DayFactors.Dark"/>).</summary>
        public readonly double Dark;
        /// <summary>0 .. 1 how much of the horizon's glow shows: none at noon and at midnight.</summary>
        public readonly double Glow;
        /// <summary>0 the low warm sun .. 1 the high white one.</summary>
        public readonly double SunMix;

        DayLight(double sunY, Double3 direction, bool moon, double level, DayFactors f)
        {
            SunY = sunY; Direction = direction; Moon = moon; Level = level; Dark = f.Dark; Glow = f.Twilight; SunMix = f.SunMix;
        }

        /// <summary>The sun lights fully above <see cref="SunFull"/> (y of its direction; about 1 h 50 after sunrise), the moon above <see cref="MoonFull"/>.</summary>
        public const double SunFull = 0.42, MoonFull = 0.3;

        public static DayLight At(double hour)
        {
            Double3 sun = SkyClock.SunDirection(hour);
            var f = SkyClock.Factors(sun.Y);
            if (sun.Y >= 0) return new DayLight(sun.Y, sun, false, SkyClock.Smoothstep(sun.Y, 0, SunFull), f);
            Double3 moon = SkyClock.SunDirection(hour + 12);
            return new DayLight(sun.Y, moon, true, SkyClock.Smoothstep(moon.Y, 0, MoonFull), f);
        }
    }

    /// <summary>
    /// One switch, thousands of lamps: each comes on at its own moment of the switch's fade (<see cref="LampSwitch.Level"/>), set by a
    /// phase 0..1. Street lamps take theirs from where they stand (<see cref="Phase"/>, the same in a shader), so whole blocks come on
    /// one after the other as lamp circuits do; windows and cars from a hash. Level 0 is all off and 1 all lit, whatever the phase.
    /// </summary>
    public static class LampSpread
    {
        /// <summary>The share of the switch's fade over which the lamps come on one after the other; the rest is each one's own.</summary>
        public const double Spread = 0.75;

        public static double Level(double level, double phase, double spread = Spread) =>
            PlayWeather.Clamp01((PlayWeather.Clamp01(level) - spread * PlayWeather.Clamp01(phase)) / (1 - spread));

        /// <summary>The phase of a lamp at (x, z) in the world's metres: smooth over a few hundred metres.</summary>
        public static double Phase(double x, double z) =>
            0.5 + 0.25 * Math.Sin(x * 0.013 + z * 0.007) + 0.25 * Math.Sin(z * 0.017 - x * 0.005 + 1.3);
    }
}
