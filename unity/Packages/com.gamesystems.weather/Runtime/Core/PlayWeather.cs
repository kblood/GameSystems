using System;

namespace GameSystems.Weather
{
    /// <summary>
    /// Weather for a city game's play session, on top of <see cref="WeatherSystem"/>: a short seeded cycle over clear, overcast
    /// and rain (<see cref="Options"/>), the blend weights a renderer needs from the blended channels (<see cref="Sky"/>: how
    /// gloomy the day is, how much rain, how much sun is left), a lamp switch with hysteresis that follows the gloom and the
    /// night (<see cref="LampSwitch"/>), and the wet road's grip (<see cref="WetRoad"/>). Engine-free, no allocations per step.
    /// </summary>
    public static class PlayWeather
    {
        /// <summary>The kinds the play cycle visits.</summary>
        public static readonly string[] Kinds = { "clear", "overcast", "rain" };

        /// <summary>How long a scheduled change blends (s): the cloud builds first, the rain starts in its last 70 %.</summary>
        public const double TransitionMinS = 40, TransitionMaxS = 80;

        /// <summary>
        /// The play cycle: clear to overcast, overcast to rain (or back to clear), rain back to overcast. Dwells in seconds of
        /// play: clear 5-10 min, overcast 2.5-5 min, rain 3-6 min, so a half-hour session sees the rain come and go.
        /// </summary>
        public static WeatherSchedule Schedule() => new WeatherSchedule()
            .SetDwell("clear", 300, 600).SetDwell("overcast", 150, 300).SetDwell("rain", 180, 360)
            .SetNext("clear", ("overcast", 1))
            .SetNext("overcast", ("rain", 0.6), ("clear", 0.4))
            .SetNext("rain", ("overcast", 1));

        /// <summary>
        /// Options for a <see cref="WeatherSystem"/> on the play cycle: seeded, scheduled (Auto), the three kinds only; a start
        /// kind outside them starts clear.
        /// </summary>
        public static WeatherOptions Options(double seed, string kind = "clear", double hour = 12) => new WeatherOptions
        {
            Seed = seed,
            Kind = Array.IndexOf(Kinds, kind) >= 0 ? kind : "clear",
            Hour = hour,
            Auto = true,
            States = Kinds,
            Schedule = Schedule(),
            Climate = new WeatherClimate { Snowiness = 0 },
            AutoTransitionMinS = TransitionMinS,
            AutoTransitionMaxS = TransitionMaxS,
        };

        /// <summary>The rain preset's intensity: <see cref="SkyBlend.Rain"/> is the rain against it.</summary>
        public const double RainPreset = 0.55;

        /// <summary>
        /// The blend weights of the sky for the blended channels (cloud 0..1, rain 0..1, fog 0..1; WeatherSystem's CloudCover,
        /// RainIntensity and FogDensity). Clear gives gloom 0, sun 1; overcast gloom 0.69, sun 0.27; rain gloom 1, sun 0.17.
        /// </summary>
        public static SkyBlend Sky(double cloud, double rain, double fog = 0)
        {
            cloud = Clamp01(cloud);
            double wet = Clamp01(rain / RainPreset);
            double cover = Smooth(0.45, 0.9, cloud);
            double gloom = Clamp01(cover * 0.7 + wet * 0.3 + Clamp01(fog) * 0.2);
            double sun = Math.Max(0.15, 1 - 0.75 * Smooth(0.2, 0.95, cloud) - 0.1 * wet);
            return new SkyBlend(gloom, wet, sun);
        }

        /// <summary><see cref="Sky(double, double, double)"/> of a weather system's current channels.</summary>
        public static SkyBlend Sky(WeatherSystem weather) =>
            weather == null ? new SkyBlend(0, 0, 1) : Sky(weather.CloudCover, weather.RainIntensity, weather.FogDensity);

        internal static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : double.IsNaN(v) ? 0 : v;

        internal static double Smooth(double a, double b, double x)
        {
            double t = Clamp01((x - a) / (b - a));
            return t * t * (3 - 2 * t);
        }
    }

    /// <summary>What the weather does to the light: gloom 0 (clear) .. 1 (rain), rain 0..1 of the rain preset, the sun's share 0.15..1.</summary>
    public readonly struct SkyBlend
    {
        public readonly double Gloom, Rain, Sun;
        public SkyBlend(double gloom, double rain, double sun) { Gloom = gloom; Rain = rain; Sun = sun; }
    }

    /// <summary>
    /// Street lamps and head lamps that switch on when it gets dark enough (night, or the gloom of overcast and rain) and off
    /// again with some margin, so a blend that hovers at the threshold never makes them flicker. <see cref="Level"/> fades
    /// 0..1 over <see cref="FadeS"/> as a lamp warms up.
    /// </summary>
    public sealed class LampSwitch
    {
        /// <summary>Darkness at or above which the lamps switch on, and at or below which they switch off again.</summary>
        public double OnAbove = 0.5, OffBelow = 0.35;
        /// <summary>Seconds from off to fully lit (and back).</summary>
        public double FadeS = 2;
        public bool On { get; private set; }
        /// <summary>0 off .. 1 lit.</summary>
        public double Level { get; private set; }
        /// <summary>How often the switch has flipped.</summary>
        public int Flips { get; private set; }

        /// <summary>The darkness the lamps answer to: the night (0..1) or the weather's gloom, whichever is darker.</summary>
        public static double Darkness(double night, double gloom) => Math.Max(PlayWeather.Clamp01(night), PlayWeather.Clamp01(gloom));

        /// <summary>Sets the switch for <paramref name="darkness"/> at once, fully lit or dark (a load, a restore).</summary>
        public void Reset(double darkness)
        {
            On = darkness >= OnAbove;
            Level = On ? 1 : 0;
        }

        /// <summary>Advances by <paramref name="dt"/> seconds at <paramref name="darkness"/>; true when the switch flipped.</summary>
        public bool Step(double dt, double darkness)
        {
            bool was = On;
            if (!On && darkness >= OnAbove) On = true;
            else if (On && darkness <= OffBelow) On = false;
            double goal = On ? 1 : 0, rate = FadeS > 0 ? Math.Max(0, dt) / FadeS : 1;
            Level = Level < goal ? Math.Min(goal, Level + rate) : Math.Max(goal, Level - rate);
            if (On != was) Flips++;
            return On != was;
        }
    }

    /// <summary>
    /// The wet road's grip for tyres, as a multiplier on the dry grip: a wet surface loses up to <see cref="WetLoss"/>, standing
    /// water another <see cref="PuddleLoss"/>, and falling rain (the fresh film) <see cref="RainLoss"/>; never below
    /// <see cref="MinGrip"/>. Settled rain (wet and puddled) gives 0.72: a third longer to stop, a car that slides earlier in a
    /// bend, and still a car, not ice.
    /// </summary>
    public static class WetRoad
    {
        public const double WetLoss = 0.16, PuddleLoss = 0.08, RainLoss = 0.04, MinGrip = 0.65;

        /// <summary>Grip multiplier for wetness 0..1, puddles 0..1 and rain 0..1 of the rain preset (<see cref="SkyBlend.Rain"/>).</summary>
        public static double Grip(double wetness, double puddles, double rain = 0) =>
            Math.Max(MinGrip, 1 - WetLoss * PlayWeather.Clamp01(wetness) - PuddleLoss * PlayWeather.Clamp01(puddles) - RainLoss * PlayWeather.Clamp01(rain));

        /// <summary><see cref="Grip(double, double, double)"/> of a weather system's surfaces and rain.</summary>
        public static double Grip(WeatherSystem weather) =>
            weather == null ? 1 : Grip(weather.Wetness, weather.Puddles, PlayWeather.Clamp01(weather.RainIntensity / PlayWeather.RainPreset));

        /// <summary>
        /// A friction-limited stop from <paramref name="speedMps"/> with a dry tyre friction <paramref name="mu"/> at grip
        /// multiplier <paramref name="grip"/> (m): v^2 / (2 mu grip g). The stop lengthens by 1 / grip.
        /// </summary>
        public static double StopDistance(double speedMps, double mu, double grip, double gravity = 9.81) =>
            speedMps * speedMps / (2 * Math.Max(1e-6, mu * grip) * gravity);
    }
}
