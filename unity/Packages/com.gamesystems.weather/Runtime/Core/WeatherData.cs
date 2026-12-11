using System;
using System.Collections.Generic;

namespace GameSystems.Weather
{
    /// <summary>
    /// One weather kind's target for every blended channel (extensions/weather/presets.js):
    /// cloud 0..1 sky cover, rain and snow 0..1 intensity, fog 0..1 (1 = about 40 m visibility), wind m/s (mean),
    /// gust 0..1 gustiness, storm 0..1 lightning activity, tempC offset from the climate temperature, and minC / maxC that
    /// clamp the final temperature (rain never freezes, snow never thaws while it falls).
    /// </summary>
    public sealed class WeatherPreset
    {
        public const int ChannelCount = 10;
        /// <summary>Channel names in the JS order (CHANNELS); index i of a preset is channel Channels[i].</summary>
        public static readonly string[] Channels = { "cloud", "rain", "snow", "fog", "wind", "gust", "storm", "tempC", "minC", "maxC" };
        public const int Cloud = 0, Rain = 1, Snow = 2, Fog = 3, Wind = 4, Gust = 5, Storm = 6, TempC = 7, MinC = 8, MaxC = 9;

        readonly double[] values = new double[ChannelCount];

        public WeatherPreset(double cloud, double rain, double snow, double fog, double wind, double gust, double storm,
            double tempC, double minC, double maxC)
        {
            values[Cloud] = cloud; values[Rain] = rain; values[Snow] = snow; values[Fog] = fog; values[Wind] = wind;
            values[Gust] = gust; values[Storm] = storm; values[TempC] = tempC; values[MinC] = minC; values[MaxC] = maxC;
        }

        WeatherPreset(double[] source) { Array.Copy(source, values, ChannelCount); }

        public double this[int channel] => values[channel];

        public static int ChannelIndex(string name)
        {
            int i = Array.IndexOf(Channels, name);
            if (i < 0) throw new ArgumentException($"Unknown weather channel: {name}");
            return i;
        }

        /// <summary>This preset with some channels replaced (by channel name), validated like the JS checkPreset.</summary>
        public WeatherPreset With(IDictionary<string, double> patch, string name = "preset")
        {
            var copy = new WeatherPreset(values);
            if (patch != null) foreach (var pair in patch) copy.values[ChannelIndex(pair.Key)] = pair.Value;
            copy.Validate(name);
            return copy;
        }

        internal void Validate(string name)
        {
            for (int i = 0; i < ChannelCount; i++)
                if (double.IsNaN(values[i]) || double.IsInfinity(values[i])) throw new ArgumentException($"preset {name}.{Channels[i]} must be finite");
            foreach (int i in new[] { Cloud, Rain, Snow, Fog, Gust, Storm })
                if (values[i] < 0 || values[i] > 1) throw new ArgumentOutOfRangeException(name, $"preset {name}.{Channels[i]} must be 0..1");
            if (values[Wind] < 0) throw new ArgumentOutOfRangeException(name, $"preset {name}.wind must be nonnegative");
        }
    }

    /// <summary>The built-in kinds, presets, schedule, climate, grip table and tier budgets (presets.js).</summary>
    public static class WeatherPresets
    {
        public static readonly string[] Kinds = { "clear", "cloudy", "overcast", "rain", "storm", "fog", "snow" };

        public static WeatherPreset Get(string kind)
        {
            switch (kind)
            {
                case "clear": return new WeatherPreset(0.06, 0, 0, 0, 2.5, 0.15, 0, 2, -60, 60);
                case "cloudy": return new WeatherPreset(0.52, 0, 0, 0, 4, 0.25, 0, 0, -60, 60);
                case "overcast": return new WeatherPreset(0.88, 0, 0, 0.04, 4.5, 0.25, 0, -1, -60, 60);
                case "rain": return new WeatherPreset(0.92, 0.55, 0, 0.08, 6, 0.4, 0, -2, 1.5, 60);
                case "storm": return new WeatherPreset(1, 1, 0, 0.14, 12, 0.9, 1, -3, 1.5, 60);
                case "fog": return new WeatherPreset(0.55, 0, 0, 1, 1.2, 0.05, 0, -2, -60, 60);
                case "snow": return new WeatherPreset(0.95, 0, 0.6, 0.22, 3, 0.2, 0, -16, -60, -0.5);
                default: return null;
            }
        }
    }

    /// <summary>
    /// Seeded schedule: a Markov chain over the kinds (weights in declaration order, which the pick depends on) and the
    /// dwell time in seconds [min, max] per kind. Kinds missing from Next go to clear; kinds missing from Dwell dwell 240..600 s.
    /// </summary>
    public sealed class WeatherSchedule
    {
        public readonly Dictionary<string, (double Min, double Max)> Dwell = new Dictionary<string, (double, double)>();
        public readonly Dictionary<string, List<(string Kind, double Weight)>> Next = new Dictionary<string, List<(string, double)>>();

        public WeatherSchedule SetDwell(string kind, double min, double max) { Dwell[kind] = (min, max); return this; }

        public WeatherSchedule SetNext(string from, params (string Kind, double Weight)[] weights)
        {
            Next[from] = new List<(string, double)>(weights);
            return this;
        }

        public static WeatherSchedule CreateDefault() => new WeatherSchedule()
            .SetDwell("clear", 300, 900).SetDwell("cloudy", 180, 480).SetDwell("overcast", 180, 420).SetDwell("rain", 150, 420)
            .SetDwell("storm", 90, 240).SetDwell("fog", 150, 360).SetDwell("snow", 240, 600)
            .SetNext("clear", ("cloudy", 0.55), ("fog", 0.1), ("overcast", 0.1), ("rain", 0.05), ("snow", 0.03))
            .SetNext("cloudy", ("clear", 0.35), ("overcast", 0.3), ("rain", 0.15), ("fog", 0.08), ("snow", 0.05))
            .SetNext("overcast", ("cloudy", 0.25), ("rain", 0.35), ("fog", 0.15), ("clear", 0.1), ("snow", 0.1), ("storm", 0.05))
            .SetNext("rain", ("overcast", 0.4), ("cloudy", 0.15), ("storm", 0.2), ("fog", 0.1), ("clear", 0.05))
            .SetNext("storm", ("rain", 0.65), ("overcast", 0.25), ("cloudy", 0.1))
            .SetNext("fog", ("clear", 0.4), ("cloudy", 0.35), ("overcast", 0.2), ("rain", 0.05))
            .SetNext("snow", ("overcast", 0.45), ("cloudy", 0.3), ("fog", 0.1), ("clear", 0.15));
    }

    /// <summary>Climate: mean daily temperature, half the day/night swing (the day peaks at 15:00), and the weight of snow.</summary>
    public sealed class WeatherClimate
    {
        public double BaseC = 12;
        public double DiurnalC = 4;
        /// <summary>Multiplies the weight of snow in the schedule (0 removes it).</summary>
        public double Snowiness = 1;
    }

    /// <summary>What a surface loses to water and snow: fraction of grip at full wetness / puddles / snow cover / ice risk.</summary>
    public readonly struct SurfaceGrip
    {
        public readonly double Wet, Puddle, Snow, Ice;
        public SurfaceGrip(double wet, double puddle, double snow, double ice) { Wet = wet; Puddle = puddle; Snow = snow; Ice = ice; }

        public static readonly string[] Surfaces = { "asphalt", "concrete", "paving", "metal", "grass", "dirt" };

        /// <summary>The surface's grip losses; unknown surfaces read as asphalt.</summary>
        public static SurfaceGrip Get(string surface)
        {
            switch (surface)
            {
                case "concrete": return new SurfaceGrip(0.12, 0.1, 0.4, 0.3);
                case "paving": return new SurfaceGrip(0.16, 0.1, 0.4, 0.34);
                case "metal": return new SurfaceGrip(0.28, 0.1, 0.45, 0.4);
                case "grass": return new SurfaceGrip(0.2, 0.05, 0.3, 0.2);
                case "dirt": return new SurfaceGrip(0.3, 0.15, 0.3, 0.2);
                default: return new SurfaceGrip(0.1, 0.07, 0.36, 0.3);
            }
        }
    }

    /// <summary>
    /// What an adapter may draw on a tier. The simulation is identical on every tier (gameplay must not depend on graphics
    /// settings); MINIMAL is fog, sky tint and the lightning flash only.
    /// </summary>
    public sealed class WeatherBudget
    {
        public int Rain, Snow, Splashes, Surface;
        public bool Puddles, Ripples, Audio;
        public double Reflection;

        public WeatherBudget(int rain, int snow, int splashes, int surface, bool puddles, bool ripples, double reflection, bool audio)
        {
            Rain = rain; Snow = snow; Splashes = splashes; Surface = surface; Puddles = puddles; Ripples = ripples;
            Reflection = reflection; Audio = audio;
        }

        public WeatherBudget Clone() => new WeatherBudget(Rain, Snow, Splashes, Surface, Puddles, Ripples, Reflection, Audio);

        /// <summary>The tier names, lowest first, as the JS host uses them (SYSTEM_TIERS).</summary>
        public static readonly string[] Tiers = { "minimal", "low", "mid", "high" };

        public static WeatherBudget ForTier(string tier)
        {
            switch (tier)
            {
                case "minimal": return new WeatherBudget(0, 0, 0, 0, false, false, 0, true);
                case "low": return new WeatherBudget(520, 420, 0, 1, false, false, 0, true);
                case "mid": return new WeatherBudget(1100, 760, 56, 2, true, false, 0.5, true);
                case "high": return new WeatherBudget(2000, 1300, 140, 3, true, true, 1, true);
                default: throw new ArgumentOutOfRangeException(nameof(tier), $"Unknown quality: {tier}");
            }
        }

        /// <summary>
        /// The precipitation streaks drawn for a budget and an intensity (three-precip.js update): budget x min(1, intensity / 0.9)^0.85,
        /// rounded as JS Math.round (half up). Snow takes the same curve with its own budget.
        /// </summary>
        public static int PrecipitationCount(int budget, double intensity)
        {
            if (budget <= 0 || !(intensity > 0)) return 0;
            return (int)Math.Floor(budget * Math.Pow(Math.Min(1.0, intensity / 0.9), 0.85) + 0.5);
        }
    }
}
