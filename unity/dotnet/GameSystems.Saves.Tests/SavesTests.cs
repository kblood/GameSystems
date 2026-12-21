using System;
using System.Collections.Generic;
using System.IO;
using GameSystems.Saves;
using NUnit.Framework;

namespace GameSystems.Saves.Tests
{
    static class Sample
    {
        public static SaveGame Game(int cash = 465, DateTime? when = null) => Fill(new SaveGame
        {
            Made = SaveGame.ByMission,
            Note = "Mission passed: Corner Courier",
            SavedUtc = when ?? new DateTime(2026, 12, 18, 14, 5, 9, DateTimeKind.Utc),
            PlaySeconds = 812.25,
            Area = "Ledger Heights",
            Player = new SavedPlace(295.598, 1.25, 277.679, Math.PI),
            Health = 94.75,
            Armour = 30.25,
            Cash = cash,
        });

        static SaveGame Fill(SaveGame s)
        {
            s.Weapons.Add(new SavedWeapon { Slot = 1, Id = "kestrel", Rounds = 9, Reserve = 24 });
            s.Weapons.Add(new SavedWeapon { Slot = 2, Id = "brant", Rounds = 6, Reserve = 12 });
            s.Weapons.Add(new SavedWeapon { Slot = 3, Id = "corvid", Rounds = 30, Reserve = 60 });
            s.Missions.Add(new SavedMission { Id = "corner-courier", Passes = 2 });
            s.Missions.Add(new SavedMission { Id = "glass-invoice", Passes = 0 });
            s.Cars.Add(new SavedCar { Model = "mote_hatch", Paint = "#396c6b", Place = new SavedPlace(412.5, 0.3, -118.25, -1.5707963267948966) });
            return s;
        }
    }

    public class SaveGameTests
    {
        [Test]
        public void RoundTripsEverythingItKeeps()
        {
            var a = Sample.Game();
            string text = a.ToJson();
            var b = SaveGame.FromJson(text);
            Assert.AreEqual(a.Made, b.Made); Assert.AreEqual(a.Note, b.Note); Assert.AreEqual(a.Area, b.Area);
            Assert.AreEqual(a.SavedUtc, b.SavedUtc); Assert.AreEqual(DateTimeKind.Utc, b.SavedUtc.Kind);
            Assert.AreEqual(a.PlaySeconds, b.PlaySeconds, 0.05);
            Assert.AreEqual(a.Player.X, b.Player.X); Assert.AreEqual(a.Player.Y, b.Player.Y); Assert.AreEqual(a.Player.Z, b.Player.Z); Assert.AreEqual(a.Player.Yaw, b.Player.Yaw);
            Assert.AreEqual(94.75, b.Health); Assert.AreEqual(30.25, b.Armour); Assert.AreEqual(465, b.Cash);
            Assert.AreEqual(3, b.Weapons.Count);
            Assert.AreEqual("brant", b.Weapons[1].Id); Assert.AreEqual(2, b.Weapons[1].Slot); Assert.AreEqual(6, b.Weapons[1].Rounds); Assert.AreEqual(12, b.Weapons[1].Reserve);
            Assert.AreEqual(2, b.Passes("corner-courier")); Assert.AreEqual(0, b.Passes("glass-invoice")); Assert.AreEqual(0, b.Passes("nope"));
            Assert.AreEqual(1, b.MissionsPassed);
            Assert.AreEqual(1, b.Cars.Count);
            Assert.AreEqual("mote_hatch", b.Cars[0].Model); Assert.AreEqual("#396c6b", b.Cars[0].Paint); Assert.AreEqual(SavedCar.LastDriven, b.Cars[0].Role);
            Assert.AreEqual(412.5, b.Cars[0].Place.X); Assert.AreEqual(-118.25, b.Cars[0].Place.Z); Assert.AreEqual(-1.5707963267948966, b.Cars[0].Place.Yaw);
            // the same save writes the same text again
            Assert.AreEqual(text, b.ToJson());
        }

        [Test]
        public void TheFileIsIndentedVersionedJson()
        {
            string text = Sample.Game().ToJson();
            StringAssert.StartsWith("{\n  \"schema\": \"gamesystems.save\",\n  \"version\": 1,", text);
            StringAssert.Contains("\"savedUtc\": \"2026-12-18T14:05:09Z\"", text);
            Assert.IsTrue(text.EndsWith("}\n"));
            var tree = (Dictionary<string, object>)SaveJson.Parse(text);
            Assert.AreEqual(1.0, tree["version"]);
        }

        [Test]
        public void NullPaintAndNoCarsOrWeaponsRead()
        {
            var a = new SaveGame { Player = new SavedPlace(1, 0, 2, 0), Health = 100, Armour = 40, Cash = 350 };
            a.Cars.Add(new SavedCar { Model = "vireo_coupe", Paint = null, Place = new SavedPlace(3, 0, 4, 0.5) });
            var b = SaveGame.FromJson(a.ToJson());
            Assert.IsNull(b.Cars[0].Paint);
            Assert.AreEqual(0, b.Weapons.Count); Assert.AreEqual(0, b.Missions.Count);
            Assert.AreEqual(SaveGame.ByMenu, b.Made);
        }

        [TestCase("")]
        [TestCase("{")]
        [TestCase("[]")]
        [TestCase("{\"schema\":\"other\",\"version\":1}")]
        [TestCase("{\"schema\":\"gamesystems.save\"}")]
        [TestCase("{\"schema\":\"gamesystems.save\",\"version\":1}")]
        [TestCase("{\"schema\":\"gamesystems.save\",\"version\":1,\"player\":{\"place\":{\"x\":1},\"health\":100}}")]
        [TestCase("{\"schema\":\"gamesystems.save\",\"version\":1,\"player\":{\"place\":{\"x\":1,\"z\":2},\"health\":0}}")]
        [TestCase("{\"schema\":\"gamesystems.save\",\"version\":1,\"player\":{\"place\":{\"x\":1,\"z\":2},\"health\":100,\"cash\":-5}}")]
        [TestCase("{\"schema\":\"gamesystems.save\",\"version\":1,\"player\":{\"place\":{\"x\":1,\"z\":2},\"health\":100,\"weapons\":7}}")]
        [TestCase("{\"schema\":\"gamesystems.save\",\"version\":1,\"player\":{\"place\":{\"x\":\"1\",\"z\":2},\"health\":100}}")]
        public void ANonSaveIsAFormatError(string text)
        {
            Assert.Throws<FormatException>(() => SaveGame.FromJson(text));
        }

        [Test]
        public void AnotherVersionIsRefusedNotMigrated()
        {
            string text = Sample.Game().ToJson().Replace("\"version\": 1,", "\"version\": 2,");
            var e = Assert.Throws<SaveVersionException>(() => SaveGame.FromJson(text));
            Assert.AreEqual(2, e.FileVersion);
            StringAssert.Contains("newer", e.Message);
            text = text.Replace("\"version\": 2,", "\"version\": 0,");
            StringAssert.Contains("older", Assert.Throws<SaveVersionException>(() => SaveGame.FromJson(text)).Message);
        }

        [Test]
        public void TheWriterRefusesNonFiniteNumbers()
        {
            var a = Sample.Game();
            a.Player = new SavedPlace(double.NaN, 0, 0, 0);
            Assert.Throws<ArgumentException>(() => a.ToJson());
        }

        [Test]
        public void StringsEscapeAndComeBack()
        {
            var a = Sample.Game();
            a.Note = "quote \" backslash \\ tab \t newline \n bell \u0007 é";
            Assert.AreEqual(a.Note, SaveGame.FromJson(a.ToJson()).Note);
        }
    }

    public class SaveStoreTests
    {
        string folder;

        [SetUp]
        public void MakeFolder() => folder = Path.Combine(Path.GetTempPath(), "gs-saves-" + Guid.NewGuid().ToString("N"), "saves");

        [TearDown]
        public void RemoveFolder()
        {
            string parent = Path.GetDirectoryName(folder);
            if (Directory.Exists(parent)) Directory.Delete(parent, true);
        }

        [Test]
        public void WritesAndReadsASlot()
        {
            var store = new SaveStore(folder);
            Assert.IsFalse(Directory.Exists(folder));
            store.Write("slot2", Sample.Game(cash: 1050));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "slot2.json")));
            Assert.IsFalse(File.Exists(Path.Combine(folder, "slot2.json.tmp")));
            var slot = store.Read("slot2");
            Assert.IsTrue(slot.Ok); Assert.AreEqual(1050, slot.Save.Cash); Assert.AreEqual("Slot 2", slot.Title); Assert.IsNull(slot.Problem);
            // over an existing save
            store.Write("slot2", Sample.Game(cash: 20));
            Assert.AreEqual(20, store.Read("slot2").Save.Cash);
            Assert.IsFalse(File.Exists(Path.Combine(folder, "slot2.json.tmp")));
        }

        [Test]
        public void AMissingSlotIsEmptyNotAnError()
        {
            var store = new SaveStore(folder);
            var slot = store.Read(SaveStore.Auto);
            Assert.AreEqual(SaveStatus.Missing, slot.Status); Assert.IsTrue(slot.Empty); Assert.IsNull(slot.Save); Assert.IsNull(slot.Problem);
            Assert.AreEqual("Autosave", slot.Title); Assert.IsTrue(slot.IsAuto);
            Assert.IsFalse(store.Latest(out _));
            Assert.IsFalse(store.Delete("slot1"));
        }

        [TestCase("")]
        [TestCase("{\"schema\":\"gamesystems.save\",\"version\":1,\"player\":")]
        [TestCase("not json at all")]
        public void ACorruptFileIsReportedNotThrown(string text)
        {
            var store = new SaveStore(folder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "slot1.json"), text);
            var slot = store.Read("slot1");
            Assert.AreEqual(SaveStatus.Corrupt, slot.Status);
            Assert.IsNull(slot.Save); Assert.IsNotNull(slot.Problem);
        }

        [Test]
        public void ACutShortWriteIsCorrupt()
        {
            var store = new SaveStore(folder);
            store.Write("slot3", Sample.Game());
            string path = store.PathOf("slot3");
            string text = File.ReadAllText(path);
            File.WriteAllText(path, text.Substring(0, text.Length / 2));
            Assert.AreEqual(SaveStatus.Corrupt, store.Read("slot3").Status);
        }

        [Test]
        public void AnOtherVersionFileIsListedAsSuch()
        {
            var store = new SaveStore(folder);
            store.Write("slot1", Sample.Game());
            string path = store.PathOf("slot1");
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"version\": 1,", "\"version\": 7,"));
            var slot = store.Read("slot1");
            Assert.AreEqual(SaveStatus.OtherVersion, slot.Status);
            StringAssert.Contains("version 7", slot.Problem);
        }

        [Test]
        public void ListsEverySlotAutosaveFirst()
        {
            var store = new SaveStore(folder);
            store.Write("slot3", Sample.Game(cash: 3));
            store.Write(SaveStore.Auto, Sample.Game(cash: 0));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "slot1.json"), "{oops");
            File.WriteAllText(Path.Combine(folder, "notes.json"), "{}"); // not a slot: ignored
            var all = store.List();
            CollectionAssert.AreEqual(new[] { "auto", "slot1", "slot2", "slot3" }, all.ConvertAll(s => s.Id));
            CollectionAssert.AreEqual(new[] { SaveStatus.Ok, SaveStatus.Corrupt, SaveStatus.Missing, SaveStatus.Ok }, all.ConvertAll(s => s.Status));
            CollectionAssert.AreEqual(new[] { "Autosave", "Slot 1", "Slot 2", "Slot 3" }, all.ConvertAll(s => s.Title));
            Assert.AreEqual(3, all[3].Save.Cash);
        }

        [Test]
        public void LatestIsTheNewestReadableSave()
        {
            var store = new SaveStore(folder);
            var t = new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);
            store.Write("slot1", Sample.Game(cash: 1, when: t.AddMinutes(5)));
            store.Write(SaveStore.Auto, Sample.Game(cash: 2, when: t.AddMinutes(9)));
            store.Write("slot2", Sample.Game(cash: 3, when: t));
            Assert.IsTrue(store.Latest(out var latest));
            Assert.AreEqual("auto", latest.Id); Assert.AreEqual(2, latest.Save.Cash);
            // a newer file that cannot be read does not count
            File.WriteAllText(store.PathOf("slot3"), "{}");
            Assert.IsTrue(store.Latest(out latest));
            Assert.AreEqual("auto", latest.Id);
            Assert.IsTrue(store.Delete(SaveStore.Auto));
            Assert.IsTrue(store.Latest(out latest));
            Assert.AreEqual("slot1", latest.Id);
        }

        [Test]
        public void OnlyTheFourSlotsAreSlots()
        {
            var store = new SaveStore(folder);
            Assert.Throws<ArgumentOutOfRangeException>(() => store.PathOf("slot4"));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.PathOf("../evil"));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Write(null, Sample.Game()));
            Assert.Throws<ArgumentException>(() => new SaveStore(""));
            CollectionAssert.AreEqual(new[] { "slot1", "slot2", "slot3" }, SaveStore.ManualSlots);
        }
    }

    public class SaveRulesTests
    {
        [Test]
        public void QuickSaveIsRefusedWhileWantedInAMissionOrBusy()
        {
            Assert.IsNull(SaveRules.SaveRefusal(new SaveFacts()));
            Assert.AreEqual(SaveRules.WantedRefusal, SaveRules.SaveRefusal(new SaveFacts { Wanted = true }));
            Assert.AreEqual(SaveRules.MissionRefusal, SaveRules.SaveRefusal(new SaveFacts { InMission = true }));
            Assert.AreEqual(SaveRules.WantedRefusal, SaveRules.SaveRefusal(new SaveFacts { Wanted = true, InMission = true }));
            Assert.AreEqual(SaveRules.BusyRefusal, SaveRules.SaveRefusal(new SaveFacts { Busy = true, Wanted = true }));
        }

        [Test]
        public void LoadIsRefusedOnlyWhileBusy()
        {
            Assert.IsNull(SaveRules.LoadRefusal(new SaveFacts { Wanted = true, InMission = true }));
            Assert.IsNotNull(SaveRules.LoadRefusal(new SaveFacts { Busy = true }));
        }
    }
}

namespace GameSystems.Saves.Tests
{
    public class SaveFlagsTests
    {
        [Test]
        public void FlagsRoundTripSortedAndAreLeftOutWhenNone()
        {
            var a = Sample.Game();
            string plain = a.ToJson();
            StringAssert.DoesNotContain("\"flags\"", plain);
            Assert.AreEqual(0, SaveGame.FromJson(plain).Flags.Count);
            a.Flags.Add("tip.map"); a.Flags.Add("tip.cars"); a.Flags.Add("tip.cars");
            string text = a.ToJson();
            StringAssert.Contains("\"flags\": [\"tip.cars\", \"tip.map\"]", text);
            var b = SaveGame.FromJson(text);
            CollectionAssert.AreEqual(new[] { "tip.cars", "tip.map" }, b.Flags);
            Assert.AreEqual(text, b.ToJson());
        }

        [Test]
        public void MalformedFlagsReadAsNone()
        {
            string text = Sample.Game().ToJson();
            string odd = text.Replace("\"cars\": [", "\"flags\": [1, \"\", null, \"tip.wanted\"],\n  \"cars\": [");
            CollectionAssert.AreEqual(new[] { "tip.wanted" }, SaveGame.FromJson(odd).Flags);
            string notList = text.Replace("\"cars\": [", "\"flags\": \"tip.map\",\n  \"cars\": [");
            Assert.AreEqual(0, SaveGame.FromJson(notList).Flags.Count);
        }
    }

    public class SaveHourTests
    {
        [Test]
        public void TheHourRoundTripsAndIsLeftOutWhenNotSet()
        {
            var a = Sample.Game();
            string plain = a.ToJson();
            StringAssert.DoesNotContain("\"hour\"", plain);
            Assert.IsNull(SaveGame.FromJson(plain).Hour);
            a.Hour = 21.7512;
            string text = a.ToJson();
            Assert.AreEqual(21.751, SaveGame.FromJson(text).Hour.Value, 1e-9);
            Assert.AreEqual(text, SaveGame.FromJson(text).ToJson());
            foreach (double bad in new[] { double.NaN, -1, 24, double.PositiveInfinity })
            {
                a.Hour = bad;
                Assert.AreEqual(plain, a.ToJson(), "an hour that is none is not written");
            }
        }

        [Test]
        public void AMalformedHourReadsAsNone()
        {
            string text = Sample.Game().ToJson();
            foreach (string bad in new[] { "\"noon\"", "null", "-3", "24", "[]" })
                Assert.IsNull(SaveGame.FromJson(text.Replace("\"cars\": [", $"\"hour\": {bad},\n  \"cars\": [")).Hour, bad);
        }
    }

    public class FirstRunTipsTests
    {
        static readonly string[] Cars = { "cars" }, Both = { "wanted", "cars" }, None = { };

        static FirstRunTips Tips(ISet<string> flags) => new FirstRunTips(flags) { ShowSeconds = 9, FadeSeconds = 0.5, GapSeconds = 10, FirstAfterSeconds = 3 };

        static string Run(FirstRunTips t, double seconds, IReadOnlyList<string> wanted, bool quiet = false)
        {
            string last = null;
            for (double s = 0; s < seconds - 1e-9; s += 0.1) last = t.Tick(0.1, quiet, wanted);
            return last;
        }

        [Test]
        public void OneTipAtATimeOncePerSaveInPriorityOrder()
        {
            var flags = new SortedSet<string>();
            var t = Tips(flags);
            Assert.IsNull(Run(t, 2.9, Both), "quiet at the start of play");
            Assert.AreEqual("wanted", Run(t, 0.3, Both), "the first unseen wanted tip wins");
            Assert.IsTrue(flags.Contains("tip.wanted"), "marked the moment it shows");
            Assert.AreEqual(1, t.Shown);
            Assert.Less(t.Alpha, 1.0, "fading in");
            Assert.AreEqual("wanted", Run(t, 0.6, Both));
            Assert.AreEqual(1.0, t.Alpha, 1e-9, "faded in");
            Assert.IsNull(Run(t, 9, Both), "gone after its time");
            Assert.IsNull(Run(t, 8, Both), "the gap");
            Assert.AreEqual("cars", Run(t, 3, Both));
            Run(t, 30, Both);
            Assert.AreEqual(2, t.Shown, "never again in this save");
            var again = Tips(flags);
            Assert.IsNull(Run(again, 60, Both), "a save that has seen them shows none");
        }

        [Test]
        public void QuietHoldsTheTipAndItsTime()
        {
            var t = Tips(new HashSet<string>());
            Run(t, 3.2, Cars);
            Assert.AreEqual("cars", t.Current);
            Run(t, 100, Cars, quiet: true);
            Assert.AreEqual("cars", t.Current, "a menu does not use the tip up");
            Assert.AreEqual(0, t.Alpha);
            Assert.AreEqual("cars", Run(t, 8, Cars));
            Assert.IsNull(Run(t, 1.2, Cars));
        }

        [Test]
        public void DismissAndDoneTakeItDownAndDoneMarksUnshown()
        {
            var flags = new HashSet<string>();
            var t = Tips(flags);
            t.Done("map");
            Assert.IsTrue(t.Seen("map"), "acted on before it showed");
            Assert.IsNull(Run(t, 5, new[] { "map" }));
            Run(t, 1, Cars);
            Assert.AreEqual("cars", t.Current);
            Assert.IsTrue(t.Dismiss());
            Assert.IsNull(t.Current);
            Assert.IsFalse(t.Dismiss(), "nothing to dismiss");
            Assert.IsTrue(t.Seen("cars"));
            Assert.AreEqual(1, t.Shown);
        }

        [Test]
        public void OffShowsAndMarksNothingAndALoadBringsItsOwnMarks()
        {
            var flags = new HashSet<string>();
            var t = Tips(flags);
            t.Enabled = false;
            Assert.IsNull(Run(t, 30, Both));
            t.Done("cars");
            Assert.AreEqual(0, flags.Count);
            t.Enabled = true;
            Run(t, 3.5, Both);
            Assert.AreEqual("wanted", t.Current);
            var loaded = new HashSet<string> { "tip.wanted" };
            t.Use(loaded);
            Assert.IsNull(t.Current, "a load takes the tip down");
            Assert.AreEqual("cars", Run(t, 3.5, Both), "the loaded save's marks count");
            Assert.IsTrue(loaded.Contains("tip.cars"));
            Assert.AreEqual("cars", Run(t, 0.1, None), "a tip up stays up when the moment passes");
        }
    }
}
