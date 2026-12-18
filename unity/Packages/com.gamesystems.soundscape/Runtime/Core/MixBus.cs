using System;

namespace GameSystems.Soundscape
{
    /// <summary>
    /// The buses of a game's audio mix: Master over five groups. Each bus has a default level (linear 0..1), a label for a
    /// settings page, and the decibel value a mixer group's volume takes for a level (-80 dB is silence, as in Unity's mixer).
    /// Defaults (lane audio-mix, OpenCityUnity BACKLOG 31): master at full scale, the music and the ambience a step under the
    /// effects, so the radio and the city sit under the engine and the guns; voices on top.
    /// </summary>
    public static class MixBus
    {
        public const string Master = "Master", Music = "Music", Sfx = "SFX", Vehicles = "Vehicles", Ambience = "Ambience", Voice = "Voice";

        /// <summary>Every bus, Master first (the order a settings page lists them in).</summary>
        public static readonly string[] All = { Master, Music, Sfx, Vehicles, Ambience, Voice };

        /// <summary>The groups under Master.</summary>
        public static readonly string[] Groups = { Music, Sfx, Vehicles, Ambience, Voice };

        /// <summary>The quietest a mixer group goes (dB): silence.</summary>
        public const double SilentDb = -80;

        /// <summary>A level step on a settings page (10 %).</summary>
        public const double Step = 0.1;

        public static bool IsBus(string bus) => Array.IndexOf(All, bus) >= 0;

        /// <summary>The level a bus starts at (linear 0..1).</summary>
        public static double Default(string bus) => bus switch
        {
            Master => 1.0,
            Music => 0.7,
            Sfx => 0.9,
            Vehicles => 0.8,
            Ambience => 0.7,
            Voice => 1.0,
            _ => throw new ArgumentException("no bus " + bus, nameof(bus)),
        };

        /// <summary>The name a settings page shows.</summary>
        public static string Label(string bus) => bus switch
        {
            Master => "Master volume",
            Music => "Music and radio",
            Sfx => "Effects",
            Vehicles => "Vehicles",
            Ambience => "City ambience",
            Voice => "Voices",
            _ => throw new ArgumentException("no bus " + bus, nameof(bus)),
        };

        /// <summary>A linear level as a mixer volume: 20 log10(level), -80 dB at or below 1e-4 (and for NaN).</summary>
        public static double ToDecibels(double level)
        {
            if (!(level > 1e-4)) return SilentDb;
            return Math.Max(SilentDb, Math.Min(20.0, 20.0 * Math.Log10(level)));
        }

        /// <summary>A mixer volume as a linear level (0 at -80 dB).</summary>
        public static double FromDecibels(double db) => db <= SilentDb ? 0 : Math.Pow(10.0, db / 20.0);

        /// <summary>A level clamped to 0..1 and rounded to 5 % (what a settings page stores).</summary>
        public static double Round(double level)
        {
            if (double.IsNaN(level)) return 0;
            return Math.Round(Math.Max(0, Math.Min(1, level)) * 20.0, MidpointRounding.AwayFromZero) / 20.0;
        }
    }
}
