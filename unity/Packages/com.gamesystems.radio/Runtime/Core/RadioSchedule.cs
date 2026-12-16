using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GameSystems.Radio
{
    public enum RadioClipKind { Track, Dj, Ad }

    /// <summary>One playable item of a station: a track, a DJ clip or an ad. <see cref="Sources"/> are the manifest's paths, in fallback order.</summary>
    public sealed class RadioClip
    {
        public RadioClipKind Kind;
        public string Title = "", Artist = "";
        public string[] Sources = Array.Empty<string>();
        /// <summary>Seconds.</summary>
        public double Duration;
    }

    /// <summary>A station as the manifest describes it (OpenCity public/audio/radio/stations.json), before validation.</summary>
    public sealed class RawRadioStation
    {
        public string Id, Name, Frequency, Genre, Mood, Color;
        /// <summary>NaN: not given.</summary>
        public double Gain = double.NaN, TracksPerBreak = double.NaN, AdEvery = double.NaN;
        public bool Placeholder;
        public List<RawRadioClip> Tracks = new List<RawRadioClip>(), Dj = new List<RawRadioClip>(), Ads = new List<RawRadioClip>();
    }

    public sealed class RawRadioClip
    {
        public string Title, Artist;
        public List<string> Sources = new List<string>();
        /// <summary>NaN: not given.</summary>
        public double Duration = double.NaN;
    }

    /// <summary>A validated station (normalizeManifest of OpenCity src/game/sound/radio-schedule.js) with its live schedule.</summary>
    public sealed class RadioStation
    {
        public string Id, Name, Frequency, Genre, Mood, Color;
        public double Gain = 1;
        public bool Placeholder;
        public List<RadioClip> Tracks = new List<RadioClip>(), Dj = new List<RadioClip>(), Ads = new List<RadioClip>();
        public int TracksPerBreak = 2, AdEvery = 3;
        RadioSchedule schedule;
        public RadioSchedule Schedule => schedule ??= new RadioSchedule(this);
    }

    /// <summary>
    /// The radio manifest's validation (OpenCity src/game/sound/radio-schedule.js normalizeManifest, goal C9): bad stations or clips
    /// are dropped and listed in <c>problems</c>; texts are trimmed to 80 characters, gain clamped to 0..2, the rotation to 1..8.
    /// </summary>
    public static class RadioManifest
    {
        public const int MaxStations = 64, MaxClips = 512;
        public const double MinSeconds = 0.5;
        static readonly Regex ColourPattern = new Regex("^#[0-9a-fA-F]{3,8}$");

        /// <summary>FNV-1a over the UTF-16 code units (hashText).</summary>
        public static uint HashText(string text)
        {
            uint hash = 2166136261;
            unchecked { foreach (char c in text) hash = (hash ^ c) * 16777619; }
            return hash;
        }

        static string Text(string value, string fallback = "")
        {
            if (value == null) return fallback;
            string t = value.Trim();
            if (t.Length > 80) t = t.Substring(0, 80);
            return t.Length > 0 ? t : fallback;
        }

        static RadioClip Clip(RawRadioClip raw, RadioClipKind kind, List<string> problems, string where)
        {
            var sources = new List<string>();
            if (raw?.Sources != null) foreach (var s in raw.Sources) if (!string.IsNullOrEmpty(s)) sources.Add(s);
            if (sources.Count == 0) { problems.Add(where + ": no src"); return null; }
            double duration = raw.Duration;
            if (double.IsNaN(duration) || double.IsInfinity(duration) || duration < MinSeconds)
            {
                problems.Add(where + ": duration must be a number of seconds, got " + (double.IsNaN(raw.Duration) ? "undefined" : raw.Duration.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
                return null;
            }
            return new RadioClip
            {
                Kind = kind, Title = Text(raw.Title, kind == RadioClipKind.Track ? "Untitled" : kind == RadioClipKind.Ad ? "Ad break" : "DJ"),
                Artist = Text(raw.Artist), Sources = sources.ToArray(), Duration = duration,
            };
        }

        static int Rotation(double value, int fallback)
        {
            // Math.round(Number(x)) || fallback, then 1..8
            double r = double.IsNaN(value) ? double.NaN : Math.Floor(value + 0.5);
            int v = double.IsNaN(r) || r == 0 ? fallback : (int)Math.Max(-1e9, Math.Min(1e9, r));
            return Math.Max(1, Math.Min(8, v));
        }

        public static List<RadioStation> Normalize(IReadOnlyList<RawRadioStation> raw, List<string> problems)
        {
            var stations = new List<RadioStation>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (raw == null) { problems.Add("manifest has no stations array"); return stations; }
            for (int i = 0; i < raw.Count && i < MaxStations; i++)
            {
                var entry = raw[i];
                string id = Text(entry?.Id), where = "station " + (id.Length > 0 ? id : i.ToString());
                if (id.Length == 0 || !seen.Add(id)) { problems.Add(where + ": missing or repeated id"); continue; }
                List<RadioClip> Read(List<RawRadioClip> list, RadioClipKind kind, string key)
                {
                    var clips = new List<RadioClip>();
                    if (list == null) return clips;
                    for (int k = 0; k < list.Count && k < MaxClips; k++)
                    {
                        var clip = Clip(list[k], kind, problems, $"{where} {key}[{k}]");
                        if (clip != null) clips.Add(clip);
                    }
                    return clips;
                }
                var tracks = Read(entry.Tracks, RadioClipKind.Track, "tracks");
                if (tracks.Count == 0) { seen.Remove(id); problems.Add(where + ": no playable tracks"); continue; }
                stations.Add(new RadioStation
                {
                    Id = id, Name = Text(entry.Name, id), Frequency = Text(entry.Frequency), Genre = Text(entry.Genre), Mood = Text(entry.Mood),
                    Color = entry.Color != null && ColourPattern.IsMatch(entry.Color) ? entry.Color : "#f0c77e",
                    Gain = Math.Min(2, Math.Max(0, double.IsNaN(entry.Gain) || double.IsInfinity(entry.Gain) ? 1 : entry.Gain)),
                    Placeholder = entry.Placeholder, Tracks = tracks, Dj = Read(entry.Dj, RadioClipKind.Dj, "dj"), Ads = Read(entry.Ads, RadioClipKind.Ad, "ads"),
                    TracksPerBreak = Rotation(entry.TracksPerBreak, 2), AdEvery = Rotation(entry.AdEvery, 3),
                });
            }
            return stations;
        }
    }

    /// <summary>Where a station is: the cycle, the item's index in it, the item, the offset into it, and its start and end in station time.</summary>
    public readonly struct RadioCursor
    {
        public readonly long Cycle;
        public readonly int Index;
        public readonly RadioClip Clip;
        public readonly double Offset, StartsAt, EndsAt;

        public RadioCursor(long cycle, int index, RadioClip clip, double offset, double startsAt, double endsAt)
        {
            Cycle = cycle; Index = index; Clip = clip; Offset = offset; StartsAt = startsAt; EndsAt = endsAt;
        }
    }

    /// <summary>
    /// The shared "live" schedule of a station (createSchedule of OpenCity src/game/sound/radio-schedule.js, bit for bit). Every
    /// station is an endless programme: a cycle is one pass over its tracks in a seeded shuffle with a break (a DJ clip or an ad)
    /// after every <see cref="RadioStation.TracksPerBreak"/>-th track and the last; the break slots do not depend on the shuffle,
    /// so every cycle has the same <see cref="Length"/> and <see cref="Locate"/> jumps straight to any moment of the wall clock.
    /// Switching to a station lands in the middle of whatever is on air, and two stations never share a position.
    /// </summary>
    public sealed class RadioSchedule
    {
        readonly RadioStation station;
        readonly List<RadioClip> plan = new List<RadioClip>(); // null: a track slot
        readonly Dictionary<long, List<(RadioClip clip, double start)>> cycles = new Dictionary<long, List<(RadioClip, double)>>();
        readonly Queue<long> cached = new Queue<long>();
        readonly uint hash;
        /// <summary>Seconds of one cycle, and the station's offset from the wall clock.</summary>
        public readonly double Length, Phase;

        public RadioSchedule(RadioStation station)
        {
            this.station = station;
            var tracks = station.Tracks;
            int slot = 0, dj = 0, ad = 0;
            double trackTime = 0, breakTime = 0;
            for (int i = 0; i < tracks.Count; i++)
            {
                plan.Add(null);
                if ((i + 1) % station.TracksPerBreak != 0 && i != tracks.Count - 1) continue;
                bool isAd = station.Ads.Count > 0 && (++slot) % station.AdEvery == 0;
                RadioClip pick = isAd ? station.Ads[ad++ % station.Ads.Count] : station.Dj.Count > 0 ? station.Dj[dj++ % station.Dj.Count] : null;
                if (pick != null) plan.Add(pick);
            }
            foreach (var t in tracks) trackTime += t.Duration;
            foreach (var p in plan) if (p != null) breakTime += p.Duration;
            Length = trackTime + breakTime;
            hash = RadioManifest.HashText(station.Id);
            Phase = hash / 4294967296.0 * Length;
        }

        /// <summary>Station time for a unix-seconds timestamp.</summary>
        public double Time(double unix) => unix + Phase;

        List<RadioClip> Order(long cycle)
        {
            var tracks = station.Tracks;
            if (tracks.Count < 3) return tracks;
            uint seed;
            unchecked { seed = hash ^ ((uint)(cycle + 1) * 0x9E3779B1u); }
            var random = new Mulberry(seed);
            var list = new List<RadioClip>(tracks);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = (int)Math.Floor(random.Next() * (i + 1));
                (list[i], list[j]) = (list[j], list[i]);
            }
            return list;
        }

        List<(RadioClip clip, double start)> Items(long cycle)
        {
            if (cycles.TryGetValue(cycle, out var found)) return found;
            var list = new List<(RadioClip, double)>(plan.Count);
            var shuffled = Order(cycle);
            int next = 0;
            double at = 0;
            foreach (var entry in plan)
            {
                var item = entry ?? shuffled[next++];
                list.Add((item, at));
                at += item.Duration;
            }
            cycles[cycle] = list;
            cached.Enqueue(cycle);
            if (cached.Count > 4) cycles.Remove(cached.Dequeue());
            return list;
        }

        /// <summary>The item on air at station time <paramref name="t"/>.</summary>
        public RadioCursor Locate(double t)
        {
            long cycle = (long)Math.Floor(t / Length);
            var list = Items(cycle);
            double inside = t - cycle * Length;
            int index = list.Count - 1;
            while (index > 0 && list[index].start > inside) index--;
            var (clip, start) = list[index];
            double offset = Math.Min(clip.Duration, Math.Max(0, inside - start));
            return new RadioCursor(cycle, index, clip, offset, t - offset, t - offset + clip.Duration);
        }

        /// <summary>The item after <paramref name="cursor"/>, from its start.</summary>
        public RadioCursor Next(in RadioCursor cursor)
        {
            var list = Items(cursor.Cycle);
            int index = cursor.Index + 1;
            long cycle = cursor.Cycle;
            if (index >= list.Count) { cycle++; index = 0; }
            var clip = Items(cycle)[index].clip;
            return new RadioCursor(cycle, index, clip, 0, cursor.EndsAt, cursor.EndsAt + clip.Duration);
        }

        /// <summary>mulberry32 (public domain, Tommy Ettinger), as radio-schedule.js seeds it.</summary>
        struct Mulberry
        {
            uint a;
            public Mulberry(uint seed) { a = seed; }
            public double Next()
            {
                unchecked
                {
                    a += 0x6D2B79F5;
                    uint t = (a ^ (a >> 15)) * (a | 1);
                    t ^= t + (t ^ (t >> 7)) * (t | 61);
                    return (t ^ (t >> 14)) / 4294967296.0;
                }
            }
        }
    }

    /// <summary>
    /// The tuning of the car radio (OpenCity src/game/sound/radio.js without its audio graph): the dial is a ring of "off" and every
    /// station; getting into a car tunes to what that car played last, else to a station picked by the car's id and a per-session
    /// salt; getting out remembers it (64 cars at most).
    /// </summary>
    public sealed class RadioTuner
    {
        readonly IReadOnlyList<RadioStation> stations;
        readonly Dictionary<string, int> memory = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Queue<string> remembered = new Queue<string>();
        readonly uint salt;
        public string Car { get; private set; }
        /// <summary>The station tuned in, -1 for off.</summary>
        public int Index { get; private set; } = -1;
        public RadioStation Station => Index >= 0 && Index < stations.Count ? stations[Index] : null;

        public RadioTuner(IReadOnlyList<RadioStation> stations, uint salt)
        {
            this.stations = stations;
            this.salt = salt;
        }

        /// <summary>The player sits in car <paramref name="id"/>: the station it tunes to.</summary>
        public RadioStation Enter(string id)
        {
            Car = id;
            if (stations.Count == 0) { Index = -1; return null; }
            Index = memory.TryGetValue(id, out int last) && last >= -1 && last < stations.Count ? last : (int)((RadioManifest.HashText(id) ^ salt) % (uint)stations.Count);
            return Station;
        }

        public void Exit()
        {
            if (Car != null) Remember(Car, Index);
            Car = null;
        }

        /// <summary>One click of the dial (+1 next, -1 previous) round off and every station. False when not in a car.</summary>
        public bool Step(int direction)
        {
            if (Car == null || stations.Count == 0) return false;
            int slots = stations.Count + 1, at = Index + 1;
            Index = ((at + direction) % slots + slots) % slots - 1;
            Remember(Car, Index);
            return true;
        }

        void Remember(string id, int index)
        {
            if (!memory.ContainsKey(id)) remembered.Enqueue(id);
            memory[id] = index;
            while (memory.Count > 64) memory.Remove(remembered.Dequeue());
        }
    }
}
