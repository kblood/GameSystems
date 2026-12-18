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
