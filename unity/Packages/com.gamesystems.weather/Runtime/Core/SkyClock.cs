using System;
using System.Globalization;

namespace GameSystems.Weather
{
    /// <summary>Three doubles: a direction (JS right-handed frame, +y up) or a linear RGB colour (X = r, Y = g, Z = b).</summary>
    public readonly struct Double3
    {
        public readonly double X, Y, Z;
        public Double3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Double3 operator -(Double3 v) => new Double3(-v.X, -v.Y, -v.Z);
        /// <summary>The same direction in Unity's left-handed frame (x negated; see OpenCityUnity SLICE_PLAN 5.1).</summary>
        public Double3 ToLeftHanded() => new Double3(-X, Y, Z);
        public override string ToString() => $"({X}, {Y}, {Z})";
    }

    /// <summary>The day/night factors from the sun's height (see SkyClock.Factors).</summary>
    public readonly struct DayFactors
    {
        /// <summary>0 (night) .. 1 (day); SkyLighting uses the same ramp.</summary>
        public readonly double Daylight;
        /// <summary>1 with the sun near the horizon, 0 well above or below it.</summary>
        public readonly double Twilight;
        /// <summary>0 by day .. 1 at night: windows, lamps and car lights glow with it.</summary>
        public readonly double Dark;
        /// <summary>How far the sun colour has gone from the low warm one to the high white one.</summary>
        public readonly double SunMix;
        public DayFactors(double daylight, double twilight, double dark, double sunMix) { Daylight = daylight; Twilight = twilight; Dark = dark; SunMix = sunMix; }
    }

    /// <summary>
    /// Time-of-day maths, a port of extensions/sky/clock.js (itself OpenCity's time-weather.js): the sun and moon
    /// directions, the day/night factors, when the street lamps come on, how busy the pavements are, and the clear-sky,
    /// sun and ground colours of the browser build (linear RGB, before the weather tint). Directions are in the JS
    /// right-handed frame: the sun rises along +x at 06:00, peaks at noon, sets along -x at 18:00, leaning towards -z.
    /// </summary>
    public static class SkyClock
    {
        const double Tau = Math.PI * 2;
        public const double DefaultHour = 12;
        public const double DefaultDaySeconds = 1440;
        public const double MaxWeatherStep = 30;
        /// <summary>z of the sun path before normalising: the sun stands to the south (-z).</summary>
        public const double SunTilt = -0.39;

        public static readonly string[] SkyColoursHex = { "#14213e", "#e59771", "#a8c9df", "#687481" };   // night, twilight, day, grey
        public static readonly string[] SunColoursHex = { "#ffd4a1", "#fff0d6" };                         // low sun, high sun
        public static readonly Double3 GroundAlbedo = new Double3(0.105, 0.1, 0.092);
        public static readonly Double3 GroundNight = new Double3(0.012, 0.010, 0.008);

        /// <summary>Hour of day wrapped into [0, 24).</summary>
        public static double WrapHour(double hour) => ((hour % 24) + 24) % 24;

        /// <summary>three.js MathUtils.smoothstep(x, min, max).</summary>
        public static double Smoothstep(double x, double min, double max)
        {
            if (x <= min) return 0;
            if (x >= max) return 1;
            x = (x - min) / (max - min);
            return x * x * (3 - 2 * x);
        }

        /// <summary>The sun's angle on its circle, radians: 0 at 06:00, pi/2 at noon.</summary>
        public static double SunAngle(double hour) => (hour - 6) / 24 * Tau;

        /// <summary>Sine of the sun's angle (before the tilt): 1 at noon, -1 at midnight. Lamps and the crowd key on it.</summary>
        public static double SunElevation(double hour) => Math.Sin(SunAngle(hour));

        /// <summary>Unit vector towards the sun, normalised the way THREE.Vector3.normalize does (times 1 / length).</summary>
        public static Double3 SunDirection(double hour, double tilt = SunTilt)
        {
            double angle = SunAngle(hour);
            double x = Math.Cos(angle), y = Math.Sin(angle), z = tilt;
            double length = Math.Sqrt(x * x + y * y + z * z);
            double inv = 1 / (length != 0 ? length : 1);
            return new Double3(x * inv, y * inv, z * inv);
        }

        /// <summary>Unit vector towards the moon: opposite the sun.</summary>
        public static Double3 MoonDirection(double hour, double tilt = SunTilt) => -SunDirection(hour, tilt);

        public static DayFactors Factors(double sunY) => new DayFactors(
            Smoothstep(sunY, -0.18, 0.24),
            1 - Smoothstep(Math.Abs(sunY), 0.04, 0.42),
            1 - Smoothstep(sunY, -0.10, 0.18),
            Smoothstep(sunY, 0, 0.55));

        /// <summary>0..1 how much night sky (stars, moon glow) shows; fog hides it.</summary>
        public static double SkyNight(double sunY, double fog = 0) => (1 - Smoothstep(sunY, -0.16, 0.02)) * (1 - 0.9 * fog);

        /// <summary>0..1 how visible the sun disc is: above the horizon and let through by the weather (Sunlight).</summary>
        public static double SunVisible(double sunY, double sunlight = 1) => Smoothstep(sunY, -0.03, 0.06) * sunlight;

        /// <summary>Street lights are on at night and in rain, snow, thick fog or a storm (all 0..1).</summary>
        public static bool LampsOn(double hour, double rain = 0, double snow = 0, double fog = 0, double storm = 0) =>
            SunElevation(hour) < 0.16 || rain > 0.15 || snow > 0.15 || fog > 0.55 || storm > 0.3;

        public static bool LampsOn(double hour, WeatherSystem weather) =>
            LampsOn(hour, weather.RainIntensity, weather.SnowIntensity, weather.FogDensity, weather.StormLevel);

        /// <summary>Pavement density multiplier: fewer people at night, up to a third fewer in bad weather.</summary>
        public static double StreetDensity(double hour, double shelterUrgency = 0)
        {
            double day = 0.62 + 0.38 * Smoothstep(SunElevation(hour), -0.55, 0.52);
            return day * (1 - 0.34 * shelterUrgency);
        }

        /// <summary>"HH:MM", minutes floored.</summary>
        public static string ClockLabel(double hour)
        {
            double minutes = Math.Floor(hour * 60);
            double hh = Math.Floor(minutes / 60), mm = minutes % 60;
            return hh.ToString(CultureInfo.InvariantCulture).PadLeft(2, '0') + ":" + mm.ToString(CultureInfo.InvariantCulture).PadLeft(2, '0');
        }

        /// <summary>THREE.SRGBToLinear.</summary>
        public static double SrgbToLinear(double c) => c < 0.04045 ? c * 0.0773993808 : Math.Pow(c * 0.9478672986 + 0.0521327014, 2.4);

        /// <summary>"#rrggbb" to linear RGB, as THREE.Color decodes it with colour management on.</summary>
        public static Double3 HexToLinear(string hex)
        {
            int n = Convert.ToInt32(hex.TrimStart('#'), 16);
            return new Double3(SrgbToLinear((n >> 16 & 255) / 255.0), SrgbToLinear((n >> 8 & 255) / 255.0), SrgbToLinear((n & 255) / 255.0));
        }

        static Double3 Lerp(Double3 a, Double3 b, double t) =>
            new Double3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

        /// <summary>The clear sky colour (linear) before the weather tints it: night, through the twilight glow, to day blue.</summary>
        public static Double3 BaseSkyColour(double sunY)
        {
            var f = Factors(sunY);
            return Lerp(Lerp(HexToLinear(SkyColoursHex[0]), HexToLinear(SkyColoursHex[1]), f.Twilight * f.Daylight),
                HexToLinear(SkyColoursHex[2]), f.Daylight * (1 - f.Twilight));
        }

        /// <summary>The sun's colour (linear): warm when low, near white when high.</summary>
        public static Double3 SunColour(double sunY) =>
            Lerp(HexToLinear(SunColoursHex[0]), HexToLinear(SunColoursHex[1]), Factors(sunY).SunMix);

        /// <summary>
        /// The street's radiance as reflections and the sky below the horizon see it (linear): lit by the sun and the sky
        /// by day, by the street lights' spill at night. lit: this frame's SkyLighting; envIrradiance as passed to it.
        /// </summary>
        public static Double3 GroundColour(double sunIntensity, double sunY, SkyLight lit, double envIrradiance = 0)
        {
            double fill = (sunIntensity * Math.Max(0, sunY) + lit.Sky + lit.Environment * envIrradiance * Math.PI) / Math.PI;
            return new Double3(GroundAlbedo.X * fill + GroundNight.X, GroundAlbedo.Y * fill + GroundNight.Y, GroundAlbedo.Z * fill + GroundNight.Z);
        }
    }

    /// <summary>
    /// The city clock (createDayClock in clock.js). Tick(dt) advances the hour by dt real seconds and returns the weather
    /// step for the frame (dt capped at MaxWeatherStep, so a long stall never skips a whole weather front): call
    /// weather.SetTimeOfDay(clock.Hour) then weather.Step(returned value).
    /// </summary>
    public sealed class DayClock
    {
        double hour, daySeconds;
        readonly double maxWeatherStep;

        public DayClock(double hour = SkyClock.DefaultHour, double daySeconds = SkyClock.DefaultDaySeconds, double maxWeatherStep = SkyClock.MaxWeatherStep)
        {
            this.hour = IsFinite(hour) ? SkyClock.WrapHour(hour) : SkyClock.DefaultHour;
            this.daySeconds = daySeconds > 0 && IsFinite(daySeconds) ? daySeconds : SkyClock.DefaultDaySeconds;
            this.maxWeatherStep = maxWeatherStep;
        }

        static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public double Hour => hour;
        /// <summary>Real seconds per game day.</summary>
        public double DaySeconds => daySeconds;
        public string Label => SkyClock.ClockLabel(hour);

        public void SetHour(double value) { if (IsFinite(value)) hour = SkyClock.WrapHour(value); }
        public void SetDaySeconds(double value) { if (IsFinite(value) && value > 0) daySeconds = value; }

        public double Tick(double dt)
        {
            double step = Math.Max(0, dt);
            hour = SkyClock.WrapHour(hour + 24 * step / daySeconds);
            return Math.Min(step, maxWeatherStep);
        }
    }
}
