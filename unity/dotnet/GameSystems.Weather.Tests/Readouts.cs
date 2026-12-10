using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GameSystems.Weather.Tests
{
    using Map = Dictionary<string, object>;

    /// <summary>The C# side of the readouts generate.mjs records, shaped like the JS objects.</summary>
    static class Readouts
    {
        public static readonly double[] Frames = { 0.016, 0.033, 0.25, 1.7, 3.3, 0.5, 0.0167, 7.25 };

        static object Nullable(double v) => double.IsInfinity(v) || double.IsNaN(v) ? null : (object)v;

        public static Map Sample(WeatherSystem w) => new Map
        {
            ["kind"] = w.Kind, ["previousKind"] = w.PreviousKind, ["transition"] = w.Transition, ["auto"] = w.Auto,
            ["overridden"] = w.Overridden, ["timeS"] = w.TimeS, ["cloudCover"] = w.CloudCover, ["sunlight"] = w.Sunlight,
            ["precipitation"] = new Map { ["type"] = w.PrecipitationType, ["intensity"] = w.PrecipitationIntensity, ["rain"] = w.RainIntensity, ["snow"] = w.SnowIntensity },
            ["wind"] = new Map { ["vector"] = new List<object> { w.WindX, w.WindY, w.WindZ }, ["speed"] = w.WindSpeed, ["direction"] = w.WindDirection, ["gust"] = w.Gust },
            ["fogDensity"] = w.FogDensity, ["visibilityM"] = w.VisibilityM, ["temperatureC"] = w.TemperatureC,
            ["wetness"] = w.Wetness, ["puddles"] = w.Puddles, ["snowCover"] = w.SnowCover, ["iceRisk"] = w.IceRisk, ["lightning"] = w.Lightning,
            ["windSpeed"] = w.WindSpeed, ["gust"] = w.Gust, ["stormLevel"] = w.StormLevel, ["transitioning"] = w.Transitioning,
            ["grip"] = SurfaceGrip.Surfaces.Select(s => (object)w.GripScale(s)).ToList(), ["gripFloor"] = w.GripScale("asphalt", 0.95),
            ["fire"] = w.FireSuppression(), ["fireSheltered"] = w.FireSuppression(true), ["shelter"] = w.ShelterUrgency(),
            ["visibility"] = w.Visibility(),
            ["forecast"] = w.Forecast(3).Select(f => (object)new Map { ["at"] = f.At, ["inS"] = f.InS, ["kind"] = f.Kind }).ToList(),
        };

        public static Map Event(WeatherEvent e)
        {
            switch (e.Name)
            {
                case WeatherEvent.Change: return new Map { ["from"] = e.From, ["to"] = e.To, ["transitionS"] = e.TransitionS, ["cause"] = e.Cause, ["time"] = e.Time };
                case WeatherEvent.Settled: return new Map { ["kind"] = e.Kind, ["time"] = e.Time };
                case WeatherEvent.Precipitation: return new Map { ["type"] = e.Type, ["intensity"] = e.Intensity };
                case WeatherEvent.Wetness: return new Map { ["wet"] = e.Wet, ["wetness"] = e.WetnessValue, ["puddles"] = e.PuddlesValue };
                case WeatherEvent.Puddles: return new Map { ["formed"] = e.Formed, ["puddles"] = e.PuddlesValue };
                case WeatherEvent.SnowCover: return new Map { ["covered"] = e.Covered, ["snowCover"] = e.SnowCoverValue };
                case WeatherEvent.Lightning:
                    return new Map { ["intensity"] = e.Intensity, ["distanceM"] = e.DistanceM, ["bearing"] = e.Bearing, ["strokes"] = e.Strokes, ["cloudToGround"] = e.CloudToGround, ["time"] = e.Time };
                case WeatherEvent.Thunder:
                    return new Map { ["intensity"] = e.Intensity, ["distanceM"] = e.DistanceM, ["bearing"] = e.Bearing, ["delayS"] = e.DelayS, ["time"] = e.Time };
                default: throw new InvalidOperationException(e.Name);
            }
        }

        public static List<object> Events(List<WeatherEvent> events) =>
            events.Select(e => (object)new List<object> { e.Name, Event(e) }).ToList();

        public static Map Capture(WeatherSnapshot s) => new Map
        {
            ["schema"] = s.Schema, ["kind"] = s.Kind, ["previousKind"] = s.PreviousKind, ["progress"] = s.Progress, ["transitionLen"] = s.TransitionLen,
            ["clock"] = s.Clock, ["auto"] = s.Auto, ["overridden"] = s.Overridden, ["holdUntil"] = s.HoldUntil, ["nextChangeAt"] = s.NextChangeAt,
            ["hour"] = s.Hour, ["cur"] = s.Cur.ToDictionary(p => p.Key, p => (object)p.Value), ["from"] = s.From.ToDictionary(p => p.Key, p => (object)p.Value),
            ["wetness"] = s.Wetness, ["puddles"] = s.Puddles, ["snowCover"] = s.SnowCover, ["windAngle"] = s.WindAngle, ["windGoal"] = s.WindGoal,
            ["phases"] = s.Phases.Cast<object>().ToList(), ["rng"] = s.Rng.Select(r => (object)r).ToList(), ["nextStrikeAt"] = s.NextStrikeAt,
            ["thunder"] = s.Thunder.Select(t => (object)new Map { ["at"] = t.At, ["intensity"] = t.Intensity, ["distanceM"] = t.DistanceM, ["bearing"] = t.Bearing }).ToList(),
            ["precipType"] = s.PrecipType,
        };

        /// <summary>A JS capture() object (as JSON) to a snapshot: a save written by the browser build.</summary>
        public static WeatherSnapshot Snapshot(JsonElement j)
        {
            double? Opt(string key) => j.GetProperty(key).ValueKind == JsonValueKind.Null ? (double?)null : j.GetProperty(key).GetDouble();
            var s = new WeatherSnapshot
            {
                Schema = j.GetProperty("schema").GetString(), Kind = j.GetProperty("kind").GetString(), PreviousKind = j.GetProperty("previousKind").GetString(),
                Progress = j.GetProperty("progress").GetDouble(), TransitionLen = j.GetProperty("transitionLen").GetDouble(), Clock = j.GetProperty("clock").GetDouble(),
                Auto = j.GetProperty("auto").GetBoolean(), Overridden = j.GetProperty("overridden").GetBoolean(),
                HoldUntil = Opt("holdUntil"), NextChangeAt = Opt("nextChangeAt"), Hour = j.GetProperty("hour").GetDouble(),
                Wetness = j.GetProperty("wetness").GetDouble(), Puddles = j.GetProperty("puddles").GetDouble(), SnowCover = j.GetProperty("snowCover").GetDouble(),
                WindAngle = j.GetProperty("windAngle").GetDouble(), WindGoal = j.GetProperty("windGoal").GetDouble(),
                Phases = j.GetProperty("phases").EnumerateArray().Select(p => p.GetDouble()).ToArray(),
                Rng = j.GetProperty("rng").EnumerateArray().Select(p => p.GetUInt32()).ToArray(),
                NextStrikeAt = Opt("nextStrikeAt"), PrecipType = j.GetProperty("precipType").GetString(),
            };
            foreach (var p in j.GetProperty("cur").EnumerateObject()) s.Cur[p.Name] = p.Value.GetDouble();
            foreach (var p in j.GetProperty("from").EnumerateObject()) s.From[p.Name] = p.Value.GetDouble();
            foreach (var t in j.GetProperty("thunder").EnumerateArray())
                s.Thunder.Add(new PendingThunder { At = t.GetProperty("at").GetDouble(), Intensity = t.GetProperty("intensity").GetDouble(),
                    DistanceM = t.GetProperty("distanceM").GetDouble(), Bearing = t.GetProperty("bearing").GetDouble() });
            return s;
        }

        public static Map Budget(WeatherSystem w)
        {
            var b = w.Budget;
            return new Map
            {
                ["quality"] = w.Quality,
                ["budget"] = new Map { ["rain"] = b.Rain, ["snow"] = b.Snow, ["splashes"] = b.Splashes, ["surface"] = b.Surface, ["puddles"] = b.Puddles,
                    ["ripples"] = b.Ripples, ["reflection"] = b.Reflection, ["audio"] = b.Audio },
            };
        }

        static List<object> V(Double3 v) => new List<object> { v.X, v.Y, v.Z };

        static Map Light(SkyLight l) => new Map
        {
            ["sun"] = l.Sun, ["sky"] = l.Sky, ["moon"] = l.Moon, ["ambient"] = l.Ambient, ["exposure"] = l.Exposure, ["environment"] = l.Environment, ["daylight"] = l.Daylight,
        };

        /// <summary>skyFrame() of generate.mjs: rain, snow, fog, storm, cloud, sunlight, shelter as the weather inputs.</summary>
        public static Map SkyFrame(double hour, double rain, double snow, double fog, double storm, double cloud, double sunlight, double shelter, double envIrradiance)
        {
            var sun = SkyClock.SunDirection(hour);
            var moon = SkyClock.MoonDirection(hour);
            var f = SkyClock.Factors(sun.Y);
            var realistic = SkyLighting.Compute(sun.Y, sunlight, cloud, storm, envIrradiance, LightingPreset.Realistic);
            var legacy = SkyLighting.Compute(sun.Y, sunlight, cloud, storm, envIrradiance, LightingPreset.Get("legacy"));
            return new Map
            {
                ["hour"] = hour, ["label"] = SkyClock.ClockLabel(hour), ["angle"] = SkyClock.SunAngle(hour), ["elevation"] = SkyClock.SunElevation(hour),
                ["sun"] = V(sun), ["moon"] = V(moon), ["daylight"] = f.Daylight, ["twilight"] = f.Twilight, ["dark"] = f.Dark, ["sunMix"] = f.SunMix,
                ["night"] = SkyClock.SkyNight(sun.Y, fog), ["sunVisible"] = SkyClock.SunVisible(sun.Y, sunlight),
                ["lampsOn"] = SkyClock.LampsOn(hour, rain, snow, fog, storm), ["density"] = SkyClock.StreetDensity(hour, shelter),
                ["baseSky"] = V(SkyClock.BaseSkyColour(sun.Y)), ["sunColour"] = V(SkyClock.SunColour(sun.Y)),
                ["realistic"] = Light(realistic), ["legacy"] = Light(legacy),
                ["ground"] = V(SkyClock.GroundColour(realistic.Sun, sun.Y, realistic, envIrradiance)), ["envIrradiance"] = envIrradiance,
            };
        }
    }
}
