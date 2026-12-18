using System;

namespace GameSystems.Soundscape
{
    /// <summary>How busy a district sounds: its distant traffic, its birds by day and its insects by night (0..1 each).</summary>
    public sealed class AmbienceProfile
    {
        public readonly string Id;
        public readonly double Traffic, Birds, Insects;

        public AmbienceProfile(string id, double traffic, double birds, double insects)
        {
            Id = id; Traffic = traffic; Birds = birds; Insects = insects;
        }

        /// <summary>The OpenCity districts (OpenCityUnity districts.json ids): the towers hum loudest and have the fewest birds,
        /// the suburb the reverse. An unknown id sounds like downtown.</summary>
        public static readonly AmbienceProfile[] Known =
        {
            new AmbienceProfile("downtown", 1.0, 0.35, 0.2),
            new AmbienceProfile("corridor", 0.95, 0.3, 0.3),
            new AmbienceProfile("midrise", 0.75, 0.6, 0.55),
            new AmbienceProfile("suburb", 0.45, 1.0, 1.0),
        };

        public static AmbienceProfile For(string district)
        {
            foreach (var p in Known) if (string.Equals(p.Id, district, StringComparison.OrdinalIgnoreCase)) return p;
            return Known[0];
        }
    }

    /// <summary>Where the listener is and what the sky does.</summary>
    public struct AmbienceInput
    {
        /// <summary>The district id (see <see cref="AmbienceProfile.Known"/>).</summary>
        public string District;
        /// <summary>Clock hour 0..24.</summary>
        public double Hour;
        /// <summary>Rain intensity 0..1 (the weather's).</summary>
        public double Rain;
        /// <summary>0 out in the street, 1 in a closed car: the outside is muffled and quieter.</summary>
        public double Shelter;
    }

    /// <summary>The ambience layers' gains (0..1) and the low-pass cut-offs (Hz) of the outside.</summary>
    public struct AmbienceMix
    {
        public double Traffic, Birds, Insects, Rain;
        public double TrafficCutoffHz, RainCutoffHz;

        public override string ToString() => FormattableString.Invariant(
            $"traffic {Traffic:0.00} ({TrafficCutoffHz:0} Hz), birds {Birds:0.00}, insects {Insects:0.00}, rain {Rain:0.00} ({RainCutoffHz:0} Hz)");
    }

    /// <summary>
    /// The city's background by district, hour and rain (lane audio-mix, OpenCityUnity BACKLOG 34): a distant traffic hum that
    /// follows the day's rush hours, birds from dawn (a chorus round 06:30) to dusk, insects at night, quiet in the small hours,
    /// and a rain loop that grows with the rain and hushes the birds and the insects. A closed car muffles all of it.
    /// Pure functions of the input; <see cref="Approach"/> eases a host's gains towards them.
    /// </summary>
    public static class Ambience
    {
        /// <summary>The traffic's share of its district level by hour (0, 1, .. 24; linear between).</summary>
        static readonly double[] TrafficByHour =
        {
            0.42, 0.36, 0.32, 0.3, 0.32, 0.42, 0.62, 0.85, 1.0, 0.92, 0.82, 0.8,
            0.82, 0.82, 0.8, 0.84, 0.92, 1.0, 0.95, 0.85, 0.72, 0.62, 0.54, 0.48, 0.42,
        };

        /// <summary>0 at night, 1 by day: up from 05:00 to 07:00, down from 18:30 to 20:30 (smoothstep).</summary>
        public static double Daylight(double hour)
        {
            double h = Wrap(hour);
            if (h < 5 || h >= 20.5) return 0;
            if (h < 7) return Smooth((h - 5) / 2);
            if (h < 18.5) return 1;
            return 1 - Smooth((h - 18.5) / 2);
        }

        /// <summary>The traffic's share by hour.</summary>
        public static double TrafficShare(double hour)
        {
            double h = Wrap(hour);
            int i = (int)Math.Floor(h);
            double f = h - i;
            return TrafficByHour[i] + (TrafficByHour[i + 1] - TrafficByHour[i]) * f;
        }

        public static AmbienceMix Evaluate(in AmbienceInput input)
        {
            var p = AmbienceProfile.For(input.District);
            double rain = Clamp01(input.Rain), shelter = Clamp01(input.Shelter);
            double day = Daylight(input.Hour);
            double chorus = 1 + 0.6 * Bump(Wrap(input.Hour), 6.5, 1.25);
            // insects sing once it is properly dark: the evening ramp ends half an hour after the light's
            double dark = 1 - Daylight(input.Hour - 0.5);
            double hush = 1 - 0.9 * rain;
            double muffle = 1 - 0.55 * shelter;
            var mix = new AmbienceMix
            {
                Traffic = Clamp01(p.Traffic * TrafficShare(input.Hour) * (1 + 0.15 * rain) * 0.85) * muffle,
                Birds = Clamp01(p.Birds * day * chorus * hush * 0.8) * muffle,
                Insects = Clamp01(p.Insects * dark * hush * 0.6) * muffle,
                // the loop is a downpour: a drizzle is quieter than linear, a storm near full
                Rain = Clamp01(Math.Sqrt(rain)) * (1 - 0.25 * shelter),
                TrafficCutoffHz = Lerp(2400, 700, shelter),
                RainCutoffHz = Lerp(14000, 3500, shelter),
            };
            return mix;
        }

        /// <summary>One layer eased towards its target with time constant <paramref name="tau"/> s (1 - e^(-dt/tau)).</summary>
        public static double Approach(double current, double target, double dt, double tau)
        {
            if (!(dt > 0)) return current;
            if (!(tau > 0)) return target;
            return current + (target - current) * (1 - Math.Exp(-dt / tau));
        }

        static double Wrap(double h)
        {
            if (double.IsNaN(h) || double.IsInfinity(h)) return 12;
            h %= 24;
            return h < 0 ? h + 24 : h;
        }

        static double Smooth(double t) { t = Clamp01(t); return t * t * (3 - 2 * t); }
        static double Bump(double x, double centre, double width) { double d = (x - centre) / width; return Math.Exp(-d * d); }
        static double Clamp01(double v) => double.IsNaN(v) ? 0 : v < 0 ? 0 : v > 1 ? 1 : v;
        static double Lerp(double a, double b, double t) => a + (b - a) * Clamp01(t);
    }
}
