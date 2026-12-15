using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameSystems.Radio;
using NUnit.Framework;

namespace GameSystems.Radio.Tests
{
    /// <summary>The radio core against OpenCity's radio-schedule.js (Goldens/schedule.json: the shipped manifest and a synthetic one).</summary>
    public class RadioTests
    {
        static JsonElement golden;

        [OneTimeSetUp]
        public void Load() => golden = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Goldens", "schedule.json"))).RootElement;

        static string Str(JsonElement o, string key) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static double Num(JsonElement o, string key) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;

        static List<RawRadioClip> Clips(JsonElement o, string key)
        {
            var list = new List<RawRadioClip>();
            if (!o.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
            foreach (var c in arr.EnumerateArray())
            {
                var clip = new RawRadioClip { Title = Str(c, "title"), Artist = Str(c, "artist"), Duration = Num(c, "duration") };
                if (c.TryGetProperty("src", out var src))
                {
                    if (src.ValueKind == JsonValueKind.Array) foreach (var s in src.EnumerateArray()) { if (s.ValueKind == JsonValueKind.String) clip.Sources.Add(s.GetString()); }
                    else if (src.ValueKind == JsonValueKind.String) clip.Sources.Add(src.GetString());
                }
                list.Add(clip);
            }
            return list;
        }

        public static List<RawRadioStation> Raw(JsonElement manifest)
        {
            var list = new List<RawRadioStation>();
            foreach (var s in manifest.GetProperty("stations").EnumerateArray())
            {
                var rotation = s.TryGetProperty("rotation", out var r) ? r : default;
                list.Add(new RawRadioStation
                {
                    Id = Str(s, "id"), Name = Str(s, "name"), Frequency = Str(s, "frequency"), Genre = Str(s, "genre"), Mood = Str(s, "mood"), Color = Str(s, "color"),
                    Gain = Num(s, "gain"), Placeholder = s.TryGetProperty("placeholder", out var p) && p.ValueKind == JsonValueKind.True,
                    Tracks = Clips(s, "tracks"), Dj = Clips(s, "dj"), Ads = Clips(s, "ads"),
                    TracksPerBreak = rotation.ValueKind == JsonValueKind.Object ? Num(rotation, "tracksPerBreak") : double.NaN,
                    AdEvery = rotation.ValueKind == JsonValueKind.Object ? Num(rotation, "adEvery") : double.NaN,
                });
            }
            return list;
        }

        [Test]
        public void HashTextIsFnv1a()
        {
            foreach (var kv in golden.GetProperty("hashes").EnumerateObject())
                Assert.That(RadioManifest.HashText(kv.Name), Is.EqualTo(kv.Value.GetUInt32()), kv.Name);
        }

        [TestCase("shipped")]
        [TestCase("synthetic")]
        public void ValidationAndScheduleMatchTheJs(string name)
        {
            var manifest = golden.GetProperty("manifests").EnumerateArray().First(m => m.GetProperty("name").GetString() == name);
            var problems = new List<string>();
            var stations = RadioManifest.Normalize(Raw(manifest.GetProperty("raw")), problems);
            Assert.That(problems, Is.EqualTo(manifest.GetProperty("problems").EnumerateArray().Select(p => p.GetString()).ToList()));
            var want = manifest.GetProperty("stations").EnumerateArray().ToList();
            Assert.That(stations.Select(s => s.Id), Is.EqualTo(want.Select(w => w.GetProperty("id").GetString())));
            for (int i = 0; i < want.Count; i++)
            {
                var s = stations[i];
                var w = want[i];
                Assert.That(s.Name, Is.EqualTo(Str(w, "name")));
                Assert.That(s.Frequency, Is.EqualTo(Str(w, "frequency")));
                Assert.That(s.Color, Is.EqualTo(Str(w, "color")));
                Assert.That(s.Gain, Is.EqualTo(Num(w, "gain")));
                Assert.That((s.Tracks.Count, s.Dj.Count, s.Ads.Count), Is.EqualTo(((int)Num(w, "tracks"), (int)Num(w, "dj"), (int)Num(w, "ads"))));
                var rotation = w.GetProperty("rotation");
                Assert.That((s.TracksPerBreak, s.AdEvery), Is.EqualTo(((int)Num(rotation, "tracksPerBreak"), (int)Num(rotation, "adEvery"))));
                Assert.That(s.Schedule.Length, Is.EqualTo(Num(w, "length")), s.Id + " length");
                Assert.That(s.Schedule.Phase, Is.EqualTo(Num(w, "phase")), s.Id + " phase");
                foreach (var at in w.GetProperty("locate").EnumerateArray())
                {
                    double t = s.Schedule.Time(Num(at, "unix"));
                    Assert.That(t, Is.EqualTo(Num(at, "t")));
                    var cur = s.Schedule.Locate(t);
                    string where = $"{s.Id} at {Num(at, "unix")}";
                    Assert.That((cur.Cycle, cur.Index, cur.Clip.Title), Is.EqualTo(((long)Num(at, "cycle"), (int)Num(at, "index"), Str(at, "title"))), where);
                    Assert.That(cur.Offset, Is.EqualTo(Num(at, "offset")).Within(1e-9), where);
                    Assert.That(cur.EndsAt, Is.EqualTo(Num(at, "endsAt")).Within(1e-6), where);
                    foreach (var step in at.GetProperty("chain").EnumerateArray())
                    {
                        Assert.That((cur.Cycle, cur.Index, cur.Clip.Title), Is.EqualTo(((long)Num(step, "cycle"), (int)Num(step, "index"), Str(step, "title"))), where + " chain");
                        Assert.That(cur.StartsAt, Is.EqualTo(Num(step, "startsAt")).Within(1e-6), where + " chain");
                        cur = s.Schedule.Next(cur);
                    }
                }
            }
        }

        [Test]
        public void TheDialIsARingOfOffAndEveryStationAndACarKeepsItsStation()
        {
            var manifest = golden.GetProperty("manifests").EnumerateArray().First(m => m.GetProperty("name").GetString() == "shipped");
            var stations = RadioManifest.Normalize(Raw(manifest.GetProperty("raw")), new List<string>());
            var tuner = new RadioTuner(stations, 12345);
            Assert.That(tuner.Step(1), Is.False, "no car, no radio");
            var first = tuner.Enter("mote_hatch");
            Assert.That(first, Is.Not.Null);
            Assert.That(tuner.Index, Is.EqualTo((int)((RadioManifest.HashText("mote_hatch") ^ 12345u) % (uint)stations.Count)));
            int start = tuner.Index;
            for (int k = 0; k < stations.Count + 1; k++) Assert.That(tuner.Step(1), Is.True);
            Assert.That(tuner.Index, Is.EqualTo(start), "a full turn of the dial");
            while (tuner.Index != stations.Count - 1) tuner.Step(1);
            tuner.Step(1);
            Assert.That(tuner.Index, Is.EqualTo(-1), "after the last station: off");
            Assert.That(tuner.Station, Is.Null);
            tuner.Step(-1);
            Assert.That(tuner.Index, Is.EqualTo(stations.Count - 1), "back from off: the last station");
            tuner.Step(-1);
            int kept = tuner.Index;
            tuner.Exit();
            Assert.That(tuner.Car, Is.Null);
            tuner.Enter("vireo_coupe");
            tuner.Exit();
            tuner.Enter("mote_hatch");
            Assert.That(tuner.Index, Is.EqualTo(kept), "the car remembers its station");
        }
    }
}
