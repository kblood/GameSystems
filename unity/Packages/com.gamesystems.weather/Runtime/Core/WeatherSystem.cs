using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GameSystems.Weather
{
    /// <summary>
    /// Engine-free weather simulation, a line-for-line port of extensions/weather/core.js (createWeatherSystem). No timers:
    /// the host calls Step(dt).
    ///
    /// It owns a weather state (a preset kind) and blends continuously towards the next one, so every channel is smooth:
    /// cloud cover, rain and snow, fog, wind (mean, gusts, direction), temperature, plus slower surface state that
    /// integrates over time: wetness, puddles and snow cover. Lightning and thunder are discrete events.
    ///
    /// Determinism: the schedule, wind and lightning each draw from their own seeded stream, and a scheduled change fires
    /// at its exact time even inside a long step, so the same seed gives the same weather at any frame rate, and the same
    /// weather as the browser build (goldens in unity/dotnet/GameSystems.Weather.Tests). The simulation never depends on the
    /// quality tier. Coordinates (Wind, lightning bearing) are in the JS right-handed frame: +y up, angle 0 along +x.
    /// </summary>
    public sealed class WeatherSystem
    {
        public const string Schema = "gamesystems.weather.v1";
        const double MaxStep = 3600;       // one Step() call may span at most an hour; it is sliced internally
        const double Slice = 1;            // seconds per internal slice
        const double SpeedOfSound = 343;
        const double Tau = Math.PI * 2;
        const int Ch = WeatherPreset.ChannelCount;
        static readonly Regex NamePattern = new Regex("^[a-z][a-z0-9_-]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // How a channel eases while a transition is under way. Precipitation starts after the cloud has built and stops
        // before it clears, and lightning only fires well inside a storm. [rising lo, hi], [falling lo, hi].
        static readonly double[] FullEase = { 0, 1 };
        static double[] Ease(int channel, bool rising)
        {
            switch (channel)
            {
                case WeatherPreset.Rain:
                case WeatherPreset.Snow: return rising ? new[] { 0.3, 1.0 } : new[] { 0, 0.7 };
                case WeatherPreset.Storm: return rising ? new[] { 0.5, 1.0 } : new[] { 0, 0.5 };
                default: return FullEase;
            }
        }

        static double Smooth(double a, double b, double x)
        {
            double t = JsMath.Clamp((x - a) / (b - a), 0, 1);
            return t * t * (3 - 2 * t);
        }

        static double Clamp(double v, double a, double b) => JsMath.Clamp(v, a, b);

        static double Finite(double value, string name)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentException($"{name} must be finite", name);
            return value;
        }

        static double Positive(double value, string name, bool zero = false)
        {
            Finite(value, name);
            if (zero ? value < 0 : value <= 0) throw new ArgumentOutOfRangeException(name, $"{name} must be {(zero ? "nonnegative" : "positive")}");
            return value;
        }

        // ---- configuration
        readonly List<string> kindOrder = new List<string>();
        readonly Dictionary<string, WeatherPreset> table = new Dictionary<string, WeatherPreset>();
        readonly HashSet<string> allowed;
        readonly WeatherClimate climate;
        readonly WeatherSchedule schedule;
        readonly IDictionary<string, WeatherBudget> budgets;
        readonly double defaultTransitionS, autoMin, autoMax, clearVisibilityM;
        readonly double wetRisePerS, wetDryPerS, puddleRisePerS, puddleDryPerS, snowRisePerS, snowMeltPerCPerS;
        string quality;
        Action<WeatherEvent> emitter;

        // ---- state
        readonly WeatherRng schedRng, windRng, skyRng;
        readonly double[] phases = new double[5];
        readonly double[] cur = new double[Ch];
        readonly double[] from = new double[Ch];
        string target, previous;
        double progress = 1, transitionLen = 1, clock;
        bool disposed, isAuto, overridden, wasWet, wasPuddles, wasCovered, wasSettled = true;
        double holdUntil = double.PositiveInfinity, nextChangeAt = double.PositiveInfinity, hourNow;
        double wetness, puddles, snowCover, temperatureC, windSpeed, windAngle, windGoal, gustFactor;
        readonly double[] wind = new double[3];
        string precipType = "none";
        double nextStrikeAt = double.PositiveInfinity, flashAge = double.PositiveInfinity;
        readonly List<(double At, double Power)> strokes = new List<(double, double)>();
        LightningStrike? lastStrike;
        readonly List<PendingThunder> thunder = new List<PendingThunder>();
        readonly Queue<WeatherEvent> queue = new Queue<WeatherEvent>();
        bool flushing;

        public WeatherSystem(WeatherOptions options = null)
        {
            var o = options ?? new WeatherOptions();
            emitter = o.Emit ?? (_ => { });
            Finite(o.Seed, "seed");
            Positive(o.DefaultTransitionS, "defaultTransitionS", true);
            Positive(o.ClearVisibilityM, "clearVisibilityM");
            foreach (string name in WeatherPresets.Kinds) { kindOrder.Add(name); table[name] = WeatherPresets.Get(name); }
            if (o.Presets != null)
                foreach (var pair in o.Presets)
                {
                    if (!NamePattern.IsMatch(pair.Key)) throw new ArgumentException($"Invalid preset name: {pair.Key}");
                    var basis = table.TryGetValue(pair.Key, out var existing) ? existing : WeatherPresets.Get("clear");
                    if (!table.ContainsKey(pair.Key)) kindOrder.Add(pair.Key);
                    table[pair.Key] = basis.With(pair.Value, pair.Key);
                }
            if (!table.ContainsKey(o.Kind)) throw new ArgumentException($"Unknown weather kind: {o.Kind}");
            allowed = new HashSet<string>(o.States ?? (IEnumerable<string>)kindOrder);
            climate = o.Climate ?? new WeatherClimate();
            schedule = o.Schedule ?? WeatherSchedule.CreateDefault();
            budgets = o.Budgets;
            defaultTransitionS = o.DefaultTransitionS;
            autoMin = o.AutoTransitionMinS; autoMax = o.AutoTransitionMaxS;
            clearVisibilityM = o.ClearVisibilityM;
            wetRisePerS = o.WetRisePerS; wetDryPerS = o.WetDryPerS; puddleRisePerS = o.PuddleRisePerS; puddleDryPerS = o.PuddleDryPerS;
            snowRisePerS = o.SnowRisePerS; snowMeltPerCPerS = o.SnowMeltPerCPerS;
            WeatherBudget.ForTier(o.Quality);
            quality = o.Quality;

            schedRng = new WeatherRng(WeatherRng.SubSeed(o.Seed, "schedule"));
            windRng = new WeatherRng(WeatherRng.SubSeed(o.Seed, "wind"));
            skyRng = new WeatherRng(WeatherRng.SubSeed(o.Seed, "lightning"));
            for (int i = 0; i < phases.Length; i++) phases[i] = windRng.Next() * Tau;

            var start = table[o.Kind];
            for (int c = 0; c < Ch; c++) cur[c] = from[c] = start[c];
            target = previous = o.Kind;
            isAuto = o.Auto;
            hourNow = o.Hour;
            windAngle = windRng.Next() * Tau;
            windGoal = windAngle;

            Blend();
            ScheduleNext(0);
        }

        // ---------------------------------------------------------------- internals
        void Post(WeatherEvent e) => queue.Enqueue(e);

        void Flush()
        {
            if (flushing) return;
            flushing = true;
            try { while (queue.Count > 0) emitter(queue.Dequeue()); }
            finally { flushing = false; }
        }

        void Live() { if (disposed) throw new InvalidOperationException("Weather system is disposed"); }

        (double Min, double Max) DwellRange(string name) => schedule.Dwell.TryGetValue(name, out var d) ? d : (240, 600);

        double DwellFor(string name)
        {
            var (a, b) = DwellRange(name);
            return a + (b - a) * schedRng.Next();
        }

        double TransitionFor() => autoMin + (autoMax - autoMin) * schedRng.Next();

        static readonly List<(string Kind, double Weight)> ToClear = new List<(string, double)> { ("clear", 1) };

        string PickNext(WeatherRng rng, string current)
        {
            var options = new List<(string Name, double Weight)>();
            double total = 0;
            var weights = schedule.Next.TryGetValue(current, out var listed) ? listed : ToClear;
            foreach (var (name, weight) in weights)
            {
                if (!table.ContainsKey(name) || !allowed.Contains(name) || name == current) continue;
                double w = weight * (name == "snow" ? climate.Snowiness : 1);
                if (w > 0) { options.Add((name, w)); total += w; }
            }
            if (options.Count == 0) return table.ContainsKey("clear") && current != "clear" ? "clear" : current;
            double pick = rng.Next() * total;
            foreach (var (name, w) in options) { pick -= w; if (pick <= 0) return name; }
            return options[options.Count - 1].Name;
        }

        void Blend()
        {
            var goal = table[target];
            double t = progress;
            for (int c = 0; c < Ch; c++)
            {
                double a = from[c], b = goal[c];
                if (t >= 1) { cur[c] = b; continue; }
                var e = Ease(c, b > a);
                cur[c] = a + (b - a) * Smooth(e[0], e[1], t);
            }
            double daily = climate.BaseC + climate.DiurnalC * Math.Cos((hourNow - 15) / 24 * Tau);
            temperatureC = Clamp(daily + cur[WeatherPreset.TempC], cur[WeatherPreset.MinC], cur[WeatherPreset.MaxC]);
        }

        void StartTransition(string name, double seconds, string cause)
        {
            previous = target;
            Array.Copy(cur, from, Ch);
            target = name;
            transitionLen = Math.Max(seconds, 1e-6);
            progress = seconds > 0 ? 0 : 1;
            // A change of weather brings a change of wind: turn by up to a quarter circle either way.
            windGoal = windAngle + (windRng.Next() - 0.5) * Math.PI;
            Blend();
            wasSettled = progress >= 1;
            Post(new WeatherEvent { Name = WeatherEvent.Change, From = previous, To = target, TransitionS = seconds, Cause = cause, Time = clock });
            if (progress >= 1) { wasSettled = true; Post(new WeatherEvent { Name = WeatherEvent.Settled, Kind = target, Time = clock }); }
        }

        void ScheduleNext(double at) { nextChangeAt = isAuto && !overridden ? at + DwellFor(target) : double.PositiveInfinity; }

        double StrikeInterval()
        {
            double mean = 45 + (8 - 45) * cur[WeatherPreset.Storm];
            return Clamp(-Math.Log(1 - skyRng.Next()) * mean, 2, 80);
        }

        void Strike()
        {
            double near = skyRng.Next();
            double distanceM = JsMath.Round(250 + near * near * 6000);
            double intensity = Clamp((0.45 + 0.55 * skyRng.Next()) * (1.15 - distanceM / 9000), 0.15, 1);
            int count = 1 + (skyRng.Next() < 0.5 ? 1 : 0);
            count += skyRng.Next() < 0.2 ? 1 : 0;
            strokes.Clear();
            double at = 0;
            for (int i = 0; i < count; i++)
            {
                strokes.Add((at, intensity * (1 - 0.28 * i)));
                at += 0.09 + skyRng.Next() * 0.12;
            }
            flashAge = 0;
            double bearing = skyRng.Next() * Tau;
            var strike = new LightningStrike { Intensity = intensity, DistanceM = distanceM, Bearing = bearing, Strokes = count, CloudToGround = distanceM < 1500, Time = clock };
            lastStrike = strike;
            Post(new WeatherEvent { Name = WeatherEvent.Lightning, Intensity = intensity, DistanceM = distanceM, Bearing = bearing, Strokes = count, CloudToGround = strike.CloudToGround, Time = clock });
            if (thunder.Count < 8) thunder.Add(new PendingThunder { At = clock + distanceM / SpeedOfSound, Intensity = intensity, DistanceM = distanceM, Bearing = bearing });
        }

        void Advance(double h)
        {
            clock += h;
            // Scheduler: changes fire at their exact time, however long the step.
            if (overridden && holdUntil <= clock)
            {
                overridden = false; holdUntil = double.PositiveInfinity;
                ScheduleNext(clock);
            }
            while (!overridden && isAuto && nextChangeAt <= clock)
            {
                double at = nextChangeAt;
                string name = PickNext(schedRng, target);
                double seconds = TransitionFor();
                double keep = clock;
                clock = at;
                if (name != target) StartTransition(name, seconds, "schedule");
                clock = keep;
                // The dwell counts from the start of the change, plus the time the transition itself needs.
                nextChangeAt = at + seconds + DwellFor(target);
            }
            if (progress < 1)
            {
                progress = Math.Min(1, progress + h / transitionLen);
                if (progress > 1 - 1e-9) progress = 1;
                if (progress >= 1 && !wasSettled) { wasSettled = true; Post(new WeatherEvent { Name = WeatherEvent.Settled, Kind = target, Time = clock }); }
            }
            Blend();

            // Wind: slow veer towards a new heading after each change, a gust field from three incommensurate waves.
            double veer = windGoal - windAngle;
            windAngle += veer * (1 - Math.Exp(-h / 45));
            double n = 0.5 + 0.5 * (0.5 * Math.Sin(clock * 0.9 + phases[0]) + 0.3 * Math.Sin(clock * 2.1 + phases[1]) + 0.2 * Math.Sin(clock * 4.7 + phases[2]));
            gustFactor = Smooth(0.45, 0.95, n) * cur[WeatherPreset.Gust];
            double meanWind = cur[WeatherPreset.Wind];
            windSpeed = meanWind * (0.8 + 0.4 * n) + meanWind * 1.1 * gustFactor;
            double heading = windAngle + 0.3 * Math.Sin(clock * 0.05 + phases[3]);
            wind[0] = Math.Cos(heading) * windSpeed;
            wind[1] = 0;
            wind[2] = Math.Sin(heading) * windSpeed;

            // Surfaces.
            double rainI = cur[WeatherPreset.Rain], snowI = cur[WeatherPreset.Snow];
            bool warm = temperatureC > 0.5;
            double melt = 0;
            if (snowCover > 0 && warm) melt = (temperatureC - 0.5) * snowMeltPerCPerS + rainI * snowCover / 120;
            double dry = wetDryPerS * (1 + 0.5 * Clamp(windSpeed / 12, 0, 1)) * (1 - 0.6 * cur[WeatherPreset.Cloud]) * (temperatureC > 0 ? 1 : 0.3);
            double rise = rainI * wetRisePerS + (warm ? snowI * wetRisePerS * 0.3 : 0) + cur[WeatherPreset.Fog] * 0.002 + melt * 6;
            wetness = Clamp(wetness + (rise - (rainI < 0.05 ? dry : 0)) * h, 0, 1);
            double puddleRise = Math.Max(0, rainI - 0.22) * puddleRisePerS + melt * 2;
            double puddleDry = rainI <= 0.22 && melt == 0 ? puddleDryPerS * (temperatureC > 0 ? 1 : 0.2) : 0;
            puddles = Clamp(puddles + (puddleRise - puddleDry) * h, 0, 1);
            wetness = Math.Max(wetness, puddles * 0.9);
            if (snowI > 0.05 && temperatureC <= 0.5) snowCover = Clamp(snowCover + snowI * snowRisePerS * h, 0, 1);
            else if (melt > 0) snowCover = Clamp(snowCover - melt * h, 0, 1);

            // Lightning and thunder.
            if (cur[WeatherPreset.Storm] > 0.2)
            {
                if (double.IsPositiveInfinity(nextStrikeAt)) nextStrikeAt = clock + StrikeInterval();
                else if (clock >= nextStrikeAt) { Strike(); nextStrikeAt = clock + StrikeInterval(); }
            }
            else nextStrikeAt = double.PositiveInfinity;
            if (!double.IsPositiveInfinity(flashAge)) { flashAge += h; if (flashAge > 1.5) flashAge = double.PositiveInfinity; }
            while (thunder.Count > 0 && thunder[0].At <= clock)
            {
                var t = thunder[0];
                thunder.RemoveAt(0);
                Post(new WeatherEvent { Name = WeatherEvent.Thunder, Intensity = t.Intensity, DistanceM = t.DistanceM, Bearing = t.Bearing, DelayS = t.DistanceM / SpeedOfSound, Time = t.At });
            }

            // Edge events with hysteresis.
            double intensityNow = Math.Max(rainI, snowI);
            string type = intensityNow < (precipType == "none" ? 0.03 : 0.015) ? "none" : rainI >= snowI ? "rain" : "snow";
            if (type != precipType)
            {
                precipType = type;
                Post(new WeatherEvent { Name = WeatherEvent.Precipitation, Type = type, Intensity = intensityNow });
            }
            if (wetness > 0.12 && !wasWet) { wasWet = true; Post(new WeatherEvent { Name = WeatherEvent.Wetness, Wet = true, WetnessValue = wetness, PuddlesValue = puddles }); }
            else if (wetness < 0.06 && wasWet) { wasWet = false; Post(new WeatherEvent { Name = WeatherEvent.Wetness, Wet = false, WetnessValue = wetness, PuddlesValue = puddles }); }
            if (puddles > 0.2 && !wasPuddles) { wasPuddles = true; Post(new WeatherEvent { Name = WeatherEvent.Puddles, Formed = true, PuddlesValue = puddles }); }
            else if (puddles < 0.08 && wasPuddles) { wasPuddles = false; Post(new WeatherEvent { Name = WeatherEvent.Puddles, Formed = false, PuddlesValue = puddles }); }
            if (snowCover > 0.15 && !wasCovered) { wasCovered = true; Post(new WeatherEvent { Name = WeatherEvent.SnowCover, Covered = true, SnowCoverValue = snowCover }); }
            else if (snowCover < 0.05 && wasCovered) { wasCovered = false; Post(new WeatherEvent { Name = WeatherEvent.SnowCover, Covered = false, SnowCoverValue = snowCover }); }
        }

        double FlashValue()
        {
            if (double.IsPositiveInfinity(flashAge)) return 0;
            double level = 0;
            foreach (var (at, power) in strokes)
            {
                double age = flashAge - at;
                if (age >= 0) level = Math.Max(level, power * Math.Exp(-age / 0.055));
            }
            return level < 0.004 ? 0 : level;
        }

        // ---------------------------------------------------------------- tier and events
        /// <summary>"minimal", "low", "mid" or "high". Only what adapters draw depends on it.</summary>
        public string Quality => quality;

        public void SetQuality(string tier)
        {
            Live();
            WeatherBudget.ForTier(tier);
            quality = tier;
        }

        /// <summary>The adapter budget of the current tier (particles, splashes, wet-surface level); Budgets overrides whole tiers.</summary>
        public WeatherBudget Budget => budgets != null && budgets.TryGetValue(quality, out var b) && b != null ? b.Clone() : WeatherBudget.ForTier(quality);

        public void SetEmitter(Action<WeatherEvent> fn)
        {
            Live();
            emitter = fn ?? throw new ArgumentNullException(nameof(fn));
        }

        /// <summary>Advance by dt seconds (0..3600), sliced into steps of at most one second; events fire after the step.</summary>
        public void Step(double dt)
        {
            if (disposed) return;
            Positive(dt, "dt", true);
            if (dt > MaxStep) throw new ArgumentOutOfRangeException(nameof(dt), $"dt exceeds {MaxStep} seconds");
            double left = dt;
            while (left > 1e-9) { double h = Math.Min(left, Slice); left -= h; Advance(h); }
            Flush();
        }

        // ---------------------------------------------------------------- state of the sky
        public string Kind => target;
        public string PreviousKind => previous;
        public double Transition => progress;
        public bool Transitioning => progress < 1;
        public double TimeS => clock;
        public IReadOnlyList<string> Kinds => kindOrder;
        public double CloudCover => cur[WeatherPreset.Cloud];
        public double RainIntensity => cur[WeatherPreset.Rain];
        public double SnowIntensity => cur[WeatherPreset.Snow];
        /// <summary>"none", "rain" or "snow", with hysteresis.</summary>
        public string PrecipitationType => precipType;
        /// <summary>0..1, the larger of rain and snow.</summary>
        public double PrecipitationIntensity => Math.Max(cur[WeatherPreset.Rain], cur[WeatherPreset.Snow]);
        /// <summary>Mean wind plus gusts in m/s, the direction the air moves towards (JS frame).</summary>
        public double WindX => wind[0];
        public double WindY => wind[1];
        public double WindZ => wind[2];
        public double WindSpeed => windSpeed;
        public double WindDirection => Math.Atan2(wind[2], wind[0]);
        public double Gust => gustFactor;
        public double FogDensity => Clamp(cur[WeatherPreset.Fog], 0, 1);
        /// <summary>Visibility in metres through the weather alone (fog 1 = about 40 m).</summary>
        public double VisibilityM => Math.Max(40, clearVisibilityM * Math.Pow(1 - FogDensity, 3));
        public double TemperatureC => temperatureC;
        /// <summary>0..1 how much direct sun the sky lets through.</summary>
        public double Sunlight => Clamp(1 - 0.78 * cur[WeatherPreset.Cloud] - 0.12 * Math.Max(cur[WeatherPreset.Rain], cur[WeatherPreset.Snow]), 0.08, 1);
        /// <summary>Current lightning flash, 0..1. It decays in about 0.3 s; read it each frame.</summary>
        public double Lightning => FlashValue();
        public LightningStrike? LastLightning => lastStrike;
        /// <summary>0..1: the sky is stormy enough that lightning can fire.</summary>
        public double StormLevel => cur[WeatherPreset.Storm];
        /// <summary>The hour of day the temperature follows (SetTimeOfDay).</summary>
        public double Hour => hourNow;

        // ---------------------------------------------------------------- surfaces
        /// <summary>0..1 how wet exterior surfaces are. Rises with rain, dries over minutes.</summary>
        public double Wetness => wetness;
        /// <summary>0..1 standing water. Needs real rain, drains slowly, keeps surfaces wet while it lasts.</summary>
        public double Puddles => puddles;
        public double SnowCover => snowCover;
        /// <summary>0..1 wet surfaces below freezing.</summary>
        public double IceRisk => Clamp(wetness * Clamp(-temperatureC / 3, 0, 1) * (1 - snowCover * 0.5), 0, 1);

        // ---------------------------------------------------------------- control
        public bool Auto => isAuto;
        public bool Overridden => overridden;

        /// <summary>Switch the seeded schedule on or off. A manual override pauses it until released.</summary>
        public void SetAuto(bool flag)
        {
            Live();
            isAuto = flag;
            if (!isAuto) nextChangeAt = double.PositiveInfinity;
            else if (!overridden && double.IsPositiveInfinity(nextChangeAt)) nextChangeAt = clock + DwellFor(target);
        }

        /// <summary>
        /// Manual override. holdS (default forever) is how long the schedule stays paused. transitionS 0 changes at once;
        /// null uses the default transition. Returns the kind.
        /// </summary>
        public string SetWeather(string name, double? transitionS = null, double holdS = double.PositiveInfinity)
        {
            Live();
            if (name == null || !table.ContainsKey(name)) throw new ArgumentException($"Unknown weather kind: {name}");
            double seconds = transitionS ?? defaultTransitionS;
            Positive(seconds, "transitionS", true);
            if (!double.IsPositiveInfinity(holdS)) Positive(holdS, "holdS");
            overridden = true;
            holdUntil = double.IsPositiveInfinity(holdS) ? double.PositiveInfinity : clock + holdS;
            nextChangeAt = double.PositiveInfinity;
            if (name != target) StartTransition(name, seconds, "manual");
            else if (seconds == 0 && progress < 1)
            {
                progress = 1;
                Blend();
                wasSettled = true;
                Post(new WeatherEvent { Name = WeatherEvent.Settled, Kind = target, Time = clock });
            }
            Flush();
            return target;
        }

        /// <summary>Resume the seeded schedule from the current weather.</summary>
        public void ReleaseOverride()
        {
            Live();
            if (!overridden) return;
            overridden = false; holdUntil = double.PositiveInfinity;
            ScheduleNext(clock);
        }

        /// <summary>Next kind in declaration order (the debug / cheat cycle), or the previous with a negative direction.</summary>
        public string Cycle(int direction = 1, double? transitionS = null, double holdS = double.PositiveInfinity)
        {
            int i = kindOrder.IndexOf(target);
            int n = kindOrder.Count;
            return SetWeather(kindOrder[(i + (direction < 0 ? -1 : 1) + n) % n], transitionS, holdS);
        }

        /// <summary>The hour of day (wrapped to 0..24) the temperature's daily swing follows.</summary>
        public void SetTimeOfDay(double hour)
        {
            Finite(hour, "hour");
            hourNow = ((hour % 24) + 24) % 24;
            Blend();
        }

        /// <summary>The next count scheduled changes without consuming any randomness. Empty when off or overridden.</summary>
        public List<WeatherForecast> Forecast(int count = 3)
        {
            var output = new List<WeatherForecast>();
            if (!isAuto || overridden || double.IsPositiveInfinity(nextChangeAt)) return output;
            var rng = schedRng.Clone();
            double at = nextChangeAt;
            string current = target;
            for (int i = 0; i < count; i++)
            {
                string name = PickNext(rng, current);
                double seconds = autoMin + (autoMax - autoMin) * rng.Next();
                output.Add(new WeatherForecast { At = at, InS = at - clock, Kind = name });
                var (a, b) = DwellRange(name);
                at = at + seconds + a + (b - a) * rng.Next();
                current = name;
            }
            return output;
        }

        // ---------------------------------------------------------------- integration accessors
        /// <summary>
        /// Tyre grip multiplier in (0, 1] for a surface: wet, puddled, snowy and icy surfaces lose grip by the per-surface
        /// fractions in SurfaceGrip; min is the floor.
        /// </summary>
        public double GripScale(string surface = "asphalt", double min = 0.4)
        {
            var s = SurfaceGrip.Get(surface);
            double loss = s.Wet * wetness + s.Puddle * puddles + s.Snow * snowCover + s.Ice * IceRisk;
            return Clamp(1 - loss, min, 1);
        }

        /// <summary>0..1 how strongly open-air weather works against fire. Sheltered fires are not affected.</summary>
        public double FireSuppression(bool sheltered = false)
        {
            if (sheltered) return 0;
            return Clamp(cur[WeatherPreset.Rain] * 0.85 + cur[WeatherPreset.Snow] * 0.3 + wetness * 0.1, 0, 1);
        }

        /// <summary>0..1 how much people would like to be indoors: rain, snow, storms, cold.</summary>
        public double ShelterUrgency() =>
            Clamp(Math.Max(cur[WeatherPreset.Rain] * 0.8, cur[WeatherPreset.Snow] * 0.55) + cur[WeatherPreset.Storm] * 0.3 + (temperatureC < 0 ? 0.1 : 0), 0, 1);

        /// <summary>How far a person or camera can see through the weather (metres).</summary>
        public double Visibility() => VisibilityM;

        // ---------------------------------------------------------------- checkpoint
        public WeatherSnapshot Capture()
        {
            var s = new WeatherSnapshot
            {
                Kind = target, PreviousKind = previous, Progress = progress, TransitionLen = transitionLen, Clock = clock,
                Auto = isAuto, Overridden = overridden,
                HoldUntil = double.IsPositiveInfinity(holdUntil) ? (double?)null : holdUntil,
                NextChangeAt = double.IsPositiveInfinity(nextChangeAt) ? (double?)null : nextChangeAt,
                Hour = hourNow, Wetness = wetness, Puddles = puddles, SnowCover = snowCover, WindAngle = windAngle, WindGoal = windGoal,
                Phases = (double[])phases.Clone(), Rng = new[] { schedRng.State, windRng.State, skyRng.State },
                NextStrikeAt = double.IsPositiveInfinity(nextStrikeAt) ? (double?)null : nextStrikeAt,
                Thunder = new List<PendingThunder>(thunder), PrecipType = precipType,
            };
            for (int c = 0; c < Ch; c++) { s.Cur[WeatherPreset.Channels[c]] = cur[c]; s.From[WeatherPreset.Channels[c]] = from[c]; }
            return s;
        }

        public void Restore(WeatherSnapshot saved)
        {
            Live();
            if (saved == null || saved.Schema != Schema || saved.Kind == null || saved.PreviousKind == null ||
                !table.ContainsKey(saved.Kind) || !table.ContainsKey(saved.PreviousKind)) throw new ArgumentException("Invalid weather state");
            foreach (string channel in WeatherPreset.Channels)
            {
                if (saved.Cur == null || !saved.Cur.TryGetValue(channel, out double c)) throw new ArgumentException("saved channel must be finite");
                if (saved.From == null || !saved.From.TryGetValue(channel, out double f)) throw new ArgumentException("saved channel must be finite");
                Finite(c, "saved channel"); Finite(f, "saved channel");
            }
            foreach (double value in new[] { saved.Progress, saved.TransitionLen, saved.Clock, saved.Wetness, saved.Puddles, saved.SnowCover, saved.WindAngle, saved.WindGoal, saved.Hour })
                Finite(value, "saved value");
            if (saved.Rng == null || saved.Rng.Length != 3) throw new ArgumentException("Invalid weather state");
            target = saved.Kind; previous = saved.PreviousKind; progress = Clamp(saved.Progress, 0, 1); transitionLen = Math.Max(saved.TransitionLen, 1e-6);
            clock = saved.Clock; isAuto = saved.Auto; overridden = saved.Overridden;
            holdUntil = saved.HoldUntil ?? double.PositiveInfinity; nextChangeAt = saved.NextChangeAt ?? double.PositiveInfinity; hourNow = saved.Hour;
            for (int c = 0; c < Ch; c++) { cur[c] = saved.Cur[WeatherPreset.Channels[c]]; from[c] = saved.From[WeatherPreset.Channels[c]]; }
            wetness = Clamp(saved.Wetness, 0, 1); puddles = Clamp(saved.Puddles, 0, 1); snowCover = Clamp(saved.SnowCover, 0, 1);
            windAngle = saved.WindAngle; windGoal = saved.WindGoal;
            if (saved.Phases != null && saved.Phases.Length == phases.Length && Array.TrueForAll(saved.Phases, p => !double.IsNaN(p) && !double.IsInfinity(p)))
                Array.Copy(saved.Phases, phases, phases.Length);
            schedRng.State = saved.Rng[0]; windRng.State = saved.Rng[1]; skyRng.State = saved.Rng[2];
            nextStrikeAt = saved.NextStrikeAt ?? double.PositiveInfinity;
            thunder.Clear();
            if (saved.Thunder != null) thunder.AddRange(saved.Thunder);
            precipType = saved.PrecipType == "rain" || saved.PrecipType == "snow" ? saved.PrecipType : "none";
            flashAge = double.PositiveInfinity; strokes.Clear();
            wasSettled = progress >= 1; wasWet = wetness > 0.06; wasPuddles = puddles > 0.08; wasCovered = snowCover > 0.05;
            queue.Clear();
            Blend();
            Post(new WeatherEvent { Name = WeatherEvent.Change, From = previous, To = target, TransitionS = 0, Cause = "restore", Time = clock });
            Flush();
        }

        public void Dispose() { disposed = true; queue.Clear(); thunder.Clear(); }
    }
}
