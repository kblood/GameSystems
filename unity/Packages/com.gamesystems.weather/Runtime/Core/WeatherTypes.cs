using System;
using System.Collections.Generic;

namespace GameSystems.Weather
{
    /// <summary>
    /// An event from the weather system, named as in JS ("weather:change", "weather:settled", "weather:precipitation",
    /// "weather:wetness", "weather:puddles", "weather:snow-cover", "weather:lightning", "weather:thunder"). Only the fields the
    /// event carries in JS are meaningful; the rest keep their defaults (NaN / null / false).
    /// </summary>
    public sealed class WeatherEvent
    {
        public const string Change = "weather:change", Settled = "weather:settled", Precipitation = "weather:precipitation",
            Wetness = "weather:wetness", Puddles = "weather:puddles", SnowCover = "weather:snow-cover",
            Lightning = "weather:lightning", Thunder = "weather:thunder";

        public string Name;
        /// <summary>Simulated seconds when it happened (change, settled, lightning, thunder).</summary>
        public double Time = double.NaN;
        // change
        public string From, To, Cause;
        public double TransitionS = double.NaN;
        // settled
        public string Kind;
        // precipitation: Type is "none", "rain" or "snow"
        public string Type;
        public double Intensity = double.NaN;
        // wetness / puddles / snow-cover
        public bool Wet, Formed, Covered;
        public double WetnessValue = double.NaN, PuddlesValue = double.NaN, SnowCoverValue = double.NaN;
        // lightning / thunder (Intensity as above)
        public double DistanceM = double.NaN, Bearing = double.NaN, DelayS = double.NaN;
        public int Strokes;
        public bool CloudToGround;

        public override string ToString() => $"{Name} @{Time}";
    }

    /// <summary>The last lightning strike: bearing in radians around +y, cloud-to-ground when closer than 1.5 km.</summary>
    public struct LightningStrike
    {
        public double Intensity, DistanceM, Bearing, Time;
        public int Strokes;
        public bool CloudToGround;
    }

    /// <summary>A scheduled change: when (simulated seconds), how far ahead, and to what.</summary>
    public struct WeatherForecast
    {
        public double At, InS;
        public string Kind;
    }

    /// <summary>Thunder still on its way (a strike's sound, due at At).</summary>
    public struct PendingThunder
    {
        public double At, Intensity, DistanceM, Bearing;
    }

    /// <summary>
    /// Options of createWeatherSystem. Defaults are the JS defaults. Presets patch built-in kinds or add new ones (by
    /// channel name); States limits what the schedule may pick (null: every kind); Budgets replaces whole tiers.
    /// </summary>
    public sealed class WeatherOptions
    {
        public double Seed = 1;
        public string Quality = "high";
        public Action<WeatherEvent> Emit;
        public string Kind = "clear";
        public bool Auto;
        public double Hour = 12;
        public IDictionary<string, IDictionary<string, double>> Presets;
        public IList<string> States;
        public WeatherSchedule Schedule;
        public WeatherClimate Climate;
        public IDictionary<string, WeatherBudget> Budgets;
        public double DefaultTransitionS = 45;
        public double AutoTransitionMinS = 60, AutoTransitionMaxS = 150;
        public double ClearVisibilityM = 2000;
        public double WetRisePerS = 0.05, WetDryPerS = 1.0 / 240, PuddleRisePerS = 1.0 / 150, PuddleDryPerS = 1.0 / 700;
        public double SnowRisePerS = 1.0 / 180, SnowMeltPerCPerS = 1.0 / 3000;
    }

    /// <summary>
    /// A checkpoint (capture / restore), field for field the JS capture() object (schema "gamesystems.weather.v1"), so a
    /// save written by either client restores in the other. Null stands for JS Infinity / null.
    /// </summary>
    public sealed class WeatherSnapshot
    {
        public string Schema = WeatherSystem.Schema;
        public string Kind, PreviousKind;
        public double Progress, TransitionLen, Clock;
        public bool Auto, Overridden;
        public double? HoldUntil, NextChangeAt;
        public double Hour;
        /// <summary>Channel values by channel name (WeatherPreset.Channels).</summary>
        public Dictionary<string, double> Cur = new Dictionary<string, double>(), From = new Dictionary<string, double>();
        public double Wetness, Puddles, SnowCover, WindAngle, WindGoal;
        public double[] Phases;
        /// <summary>Schedule, wind and lightning stream states.</summary>
        public uint[] Rng;
        public double? NextStrikeAt;
        public List<PendingThunder> Thunder = new List<PendingThunder>();
        public string PrecipType = "none";
    }
}
