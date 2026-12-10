using System;

namespace GameSystems.Weather
{
    /// <summary>
    /// A light budget (extensions/sky/core.js LIGHTING_PRESETS). Intensities are three.js units (physically based lights,
    /// ACES tone mapping); a Unity adapter maps them to its own light units. 'realistic' is a clear sun against a dim sky;
    /// 'legacy' is the flat look OpenCity had before LOOK-1, kept for A/B runs.
    /// </summary>
    public sealed class LightingPreset
    {
        public double Sun, SkyDay, SkyNight, CloudSky, StormSky, Moon, MoonCloud, AmbientNight, AmbientDay, ExposureDay, ExposureNight,
            EnvFill, EnvMin, EnvMax;

        public static LightingPreset Realistic => new LightingPreset
        {
            Sun = 3.8, SkyDay = 1.0, SkyNight = 0.2, CloudSky = 0.25, StormSky = 0.2, Moon = 0.45, MoonCloud = 0.3,
            AmbientNight = 0.08, AmbientDay = 0.0, ExposureDay = 1.06, ExposureNight = 1.0, EnvFill = 0.7, EnvMin = 0.3, EnvMax = 1.6,
        };

        public static LightingPreset Legacy => new LightingPreset
        {
            Sun = 2.5, SkyDay = 2.15, SkyNight = 0.42, CloudSky = 0.265, StormSky = 0.093, Moon = 0.53, MoonCloud = 0.29,
            AmbientNight = 0.15, AmbientDay = 0.03, ExposureDay = 1.12, ExposureNight = 0.92, EnvFill = 0, EnvMin = 0, EnvMax = 0,
        };

        public static LightingPreset Get(string name)
        {
            switch (name ?? "realistic")
            {
                case "realistic": return Realistic;
                case "legacy": return Legacy;
                default: throw new ArgumentException($"Unknown lighting preset \"{name}\" (realistic, legacy)");
            }
        }
    }

    /// <summary>This frame's light intensities (see SkyLighting.Compute).</summary>
    public readonly struct SkyLight
    {
        public readonly double Sun, Sky, Moon, Ambient, Exposure, Environment, Daylight;
        public SkyLight(double sun, double sky, double moon, double ambient, double exposure, double environment, double daylight)
        {
            Sun = sun; Sky = sky; Moon = moon; Ambient = ambient; Exposure = exposure; Environment = environment; Daylight = daylight;
        }
    }

    /// <summary>The sky kit's skyLighting(): sun, skylight, moon, ambient, exposure and environment intensity for a frame.</summary>
    public static class SkyLighting
    {
        static double Clamp01(double x) => Math.Max(0, Math.Min(1, x));
        static double Smooth(double a, double b, double x) { double t = Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }
        static double Mix(double a, double b, double t) => a + (b - a) * t;

        /// <summary>
        /// sunHeight: sin of the sun's elevation (SkyClock.SunDirection(hour).Y); sunlight: share of the direct sun the
        /// weather lets through (WeatherSystem.Sunlight); cloudCover and stormLevel 0..1; envIrradiance: upward irradiance of
        /// the baked environment map (0: none), which then takes the preset's EnvFill share of the skylight.
        /// </summary>
        public static SkyLight Compute(double sunHeight = 1, double sunlight = 1, double cloudCover = 0, double stormLevel = 0,
            double envIrradiance = 0, LightingPreset preset = null)
        {
            var p = preset ?? LightingPreset.Realistic;
            double daylight = Smooth(-0.18, 0.24, sunHeight);
            // The sun reaches full strength some 25 degrees up; under the horizon it is gone.
            double sun = p.Sun * Smooth(-0.02, 0.42, sunHeight) * Clamp01(sunlight);
            double skyAll = Mix(p.SkyNight, p.SkyDay * (1 - cloudCover * p.CloudSky - stormLevel * p.StormSky), daylight);
            double moon = (1 - daylight) * Math.Max(0, p.Moon - cloudCover * p.MoonCloud);
            double ambient = Mix(p.AmbientNight, p.AmbientDay, daylight);
            double exposure = Mix(p.ExposureNight, p.ExposureDay, daylight);
            double environment = 0, sky = skyAll;
            if (envIrradiance > 0 && p.EnvFill > 0)
            {
                double want = skyAll * p.EnvFill / Math.PI;
                environment = Math.Max(p.EnvMin, Math.Min(p.EnvMax, want / envIrradiance));
                sky = Math.Max(0, skyAll - environment * envIrradiance * Math.PI);
            }
            return new SkyLight(sun, sky, moon, ambient, exposure, environment, daylight);
        }

        /// <summary>Compute from the clock hour and the weather (sun height from SkyClock.SunDirection).</summary>
        public static SkyLight Compute(double hour, WeatherSystem weather, double envIrradiance = 0, LightingPreset preset = null) =>
            Compute(SkyClock.SunDirection(hour).Y, weather.Sunlight, weather.CloudCover, weather.StormLevel, envIrradiance, preset);
    }
}
