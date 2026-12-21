using System;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Bindings;
using GameSystems.Saves;
using NUnit.Framework;

namespace GameSystems.Bindings.Tests
{
    static class Sample
    {
        // a small game: on foot F gets in, Shift+F rides, Shift sprints, LT aims and LT + X reloads; in a car F gets out, B is the
        // hazards, LB indicates; quick-save is LB + d-pad up everywhere; the mission and the gun share the d-pad's right on purpose
        public const string Json = @"{
  ""schema"": ""host.controls"",
  ""actions"": [
    { ""id"": ""enter"", ""name"": ""Get in or out"", ""contexts"": [""foot"", ""car""], ""keys"": ""F"", ""pad"": ""West"" },
    { ""id"": ""ride"", ""name"": ""Ride as a passenger"", ""contexts"": [""foot""], ""keys"": ""Shift+F"", ""pad"": ""LeftShoulder+West"" },
    { ""id"": ""sprint"", ""contexts"": [""foot""], ""keys"": ""Shift"", ""pad"": ""LeftStick"" },
    { ""id"": ""aim"", ""contexts"": [""foot""], ""keys"": ""Mouse.Right"", ""pad"": ""LeftTrigger"" },
    { ""id"": ""reload"", ""contexts"": [""foot""], ""keys"": ""R"", ""pad"": ""LeftTrigger+West"" },
    { ""id"": ""reverse"", ""contexts"": [""car""], ""keys"": ""R"", ""pad"": ""North"" },
    { ""id"": ""hazards"", ""contexts"": [""car""], ""keys"": ""B"", ""pad"": ""LeftShoulder+RightShoulder"", ""padFixed"": true },
    { ""id"": ""indicate-left"", ""contexts"": [""car""], ""keys"": ""Z"", ""pad"": ""LeftShoulder"" },
    { ""id"": ""throttle"", ""contexts"": [""car""], ""keys"": ""W"", ""keysAlt"": ""UpArrow"", ""pad"": ""RightTrigger"" },
    { ""id"": ""gun-next"", ""contexts"": [""foot""], ""keys"": """", ""keysFixed"": true, ""pad"": ""DpadRight"" },
    { ""id"": ""mission"", ""contexts"": [""global""], ""keys"": ""J"", ""pad"": ""LeftShoulder+DpadRight"", ""padAlt"": ""DpadRight"", ""shares"": [""gun-next""] },
    { ""id"": ""quicksave"", ""contexts"": [""global""], ""keys"": ""F5"", ""pad"": ""LeftShoulder+DpadUp"" },
    { ""id"": ""pause"", ""contexts"": [""global""], ""keys"": ""P"", ""keysAlt"": ""Escape"", ""pad"": ""Start"", ""padFixed"": true }
  ],
  ""names"": {
    ""keys"": { ""Mouse.Right"": ""right mouse"", ""UpArrow"": ""Up"" },
    ""pad"": { ""West"": ""X"", ""North"": ""Y"", ""LeftShoulder"": ""LB"", ""RightShoulder"": ""RB"", ""LeftTrigger"": ""LT"", ""RightTrigger"": ""RT"", ""DpadUp"": ""d-pad up"", ""DpadRight"": ""d-pad right"", ""LeftStick"": ""L3"", ""Start"": ""Start"" }
  }
}";

        public static BindingCatalog Catalog() => BindingCatalog.Parse(SaveJson.Parse(Json));
    }

    public class ChordTests
    {
        [Test]
        public void ParsesAndPrintsPlainAndModifiedChords()
        {
            Assert.AreEqual(new Chord("F", "Shift"), Chord.Parse("Shift+F"));
            Assert.AreEqual(new Chord("West", "LeftShoulder"), Chord.Parse("LeftShoulder + West"));
            Assert.AreEqual(new Chord("F"), Chord.Parse(" F "));
            Assert.IsTrue(Chord.Parse("").IsNone);
            Assert.IsTrue(Chord.Parse(null).IsNone);
            Assert.AreEqual("Shift+F", Chord.Parse("Shift+F").ToString());
            Assert.AreEqual("", Chord.None.ToString());
            Assert.AreEqual(new Chord("F"), new Chord("F", "F"), "a control is not its own modifier");
            Assert.Throws<FormatException>(() => Chord.Parse("Shift+"));
            Assert.Throws<FormatException>(() => Chord.Parse("Ctrl+Shift+F"));
        }
    }

    public class BindingSetTests
    {
        [Test]
        public void TheCatalogReadsActionsSidesAlternatesAndNames()
        {
            var c = Sample.Catalog();
            var set = c.Set;
            Assert.AreEqual(13, set.Actions.Count);
            Assert.AreEqual(new Chord("F", "Shift"), set.Get("ride", BindingSide.Keys));
            Assert.AreEqual(new Chord("West", "LeftShoulder"), set.Get("ride", BindingSide.Pad));
            Assert.AreEqual("Get in or out", set.Find("enter").Name);
            Assert.AreEqual("sprint", set.Find("sprint").Name, "no name: the id");
            Assert.IsTrue(set.Find("hazards").IsFixed(BindingSide.Pad));
            Assert.AreEqual(new Chord("UpArrow"), set.Find("throttle").Alternate(BindingSide.Keys));
            Assert.AreEqual("X", c.Names(BindingSide.Pad)["West"]);
            Assert.IsTrue(set.Get("nothing", BindingSide.Keys).IsNone);
        }

        [Test]
        public void ABadCatalogIsRefused()
        {
            Assert.Throws<FormatException>(() => BindingCatalog.Parse(SaveJson.Parse("[]")));
            Assert.Throws<FormatException>(() => BindingCatalog.Parse(SaveJson.Parse("{}")));
            Assert.Throws<FormatException>(() => BindingCatalog.Parse(SaveJson.Parse(@"{""actions"":[{""id"":""a"",""keys"":""F""}]}")), "no contexts");
            Assert.Throws<FormatException>(() => BindingCatalog.Parse(SaveJson.Parse(@"{""actions"":[{""id"":""a"",""contexts"":[""x""]},{""id"":""a"",""contexts"":[""x""]}]}")), "two ids alike");
            Assert.Throws<FormatException>(() => BindingCatalog.Parse(SaveJson.Parse(@"{""actions"":[{""id"":""a"",""contexts"":[""x""],""shares"":[""b""]}]}")), "shares with nothing");
            Assert.Throws<FormatException>(() => BindingCatalog.Parse(SaveJson.Parse(@"{""actions"":[{""id"":""a"",""contexts"":[""x""],""keys"":""A+B+C""}]}")));
        }

        [Test]
        public void TheShippedDefaultsHaveNoConflict()
        {
            var set = Sample.Catalog().Set;
            Assert.IsEmpty(set.Conflicts(), string.Join("; ", set.Conflicts()));
        }

        [Test]
        public void RebindingResetAndVersion()
        {
            var set = Sample.Catalog().Set;
            int changes = 0;
            set.Changed += () => changes++;
            Assert.IsTrue(set.Set("enter", BindingSide.Keys, new Chord("G")));
            Assert.AreEqual(new Chord("G"), set.Get("enter", BindingSide.Keys));
            Assert.IsFalse(set.IsDefault("enter", BindingSide.Keys));
            Assert.IsTrue(set.IsDefault("enter", BindingSide.Pad));
            Assert.AreEqual(1, changes);
            Assert.IsTrue(set.Set("enter", BindingSide.Keys, new Chord("G")));
            Assert.AreEqual(1, changes, "the same chord again changes nothing");
            Assert.IsFalse(set.Set("hazards", BindingSide.Pad, new Chord("South")), "a fixed side");
            Assert.IsFalse(set.Set("nothing", BindingSide.Keys, new Chord("Q")));
            Assert.IsTrue(set.Set("enter", BindingSide.Keys, new Chord("F")), "the default again");
            Assert.IsTrue(set.IsDefault("enter", BindingSide.Keys));
            Assert.IsFalse(set.AnyChanged);
            set.Set("reverse", BindingSide.Pad, Chord.None);
            Assert.IsTrue(set.Get("reverse", BindingSide.Pad).IsNone, "unbound");
            set.Set("aim", BindingSide.Keys, new Chord("Q"));
            set.Reset("aim", BindingSide.Keys);
            Assert.AreEqual(new Chord("Mouse.Right"), set.Get("aim", BindingSide.Keys));
            set.ResetAll();
            Assert.IsFalse(set.AnyChanged);
            Assert.AreEqual(new Chord("North"), set.Get("reverse", BindingSide.Pad));
            Assert.Greater(set.Version, 3);
        }

        [Test]
        public void ConflictsNeedASharedContextAndSkipDeliberateShares()
        {
            var set = Sample.Catalog().Set;
            set.Set("aim", BindingSide.Keys, new Chord("R"));
            var all = set.Conflicts();
            Assert.AreEqual(1, all.Count, string.Join("; ", all));
            Assert.AreEqual(("aim", "reload", BindingSide.Keys, new Chord("R")), (all[0].A, all[0].B, all[0].Side, all[0].Chord));
            CollectionAssert.AreEqual(new[] { "reload" }, set.ConflictsOf("aim", BindingSide.Keys), "reverse is R too, but only in a car");
            set.ResetAll();
            set.Set("sprint", BindingSide.Keys, new Chord("J"));
            CollectionAssert.AreEqual(new[] { "mission" }, set.ConflictsOf("sprint", BindingSide.Keys), "a global action meets every context");
            set.ResetAll();
            set.Set("reverse", BindingSide.Keys, new Chord("UpArrow"));
            CollectionAssert.AreEqual(new[] { "throttle" }, set.ConflictsOf("reverse", BindingSide.Keys), "a fixed alternate counts");
            set.ResetAll();
            set.Set("gun-next", BindingSide.Pad, new Chord("DpadRight"));
            Assert.IsEmpty(set.ConflictsOf("gun-next", BindingSide.Pad), "the mission and the gun share the d-pad's right on purpose");
            set.Set("aim", BindingSide.Pad, new Chord("West", "LeftShoulder"));
            CollectionAssert.AreEqual(new[] { "ride" }, set.ConflictsOf("aim", BindingSide.Pad), "chords compare with their modifiers");
            set.ResetAll();
            set.Set("gun-next", BindingSide.Pad, Chord.Parse("LeftShoulder+DpadRight"));
            CollectionAssert.AreEqual(new[] { "mission" }, set.ConflictsOf("gun-next", BindingSide.Pad), "a share covers the fixed alternate, not the mission's own chord");
        }

        [Test]
        public void TheModifierIndexFollowsARebind()
        {
            var set = Sample.Catalog().Set;
            var x = new Chord("West");
            Assert.IsTrue(set.Yields(x, BindingSide.Pad, "foot", c => c == "LeftShoulder"));
            set.Set("ride", BindingSide.Pad, Chord.Parse("RightShoulder+West"));
            Assert.IsFalse(set.Yields(x, BindingSide.Pad, "foot", c => c == "LeftShoulder"), "LB + X is no chord any more");
            Assert.IsTrue(set.Yields(x, BindingSide.Pad, "foot", c => c == "RightShoulder"));
            Assert.IsTrue(set.IsModifier("RightShoulder", BindingSide.Pad, "foot"));
            set.ResetAll();
            Assert.IsTrue(set.Yields(x, BindingSide.Pad, "foot", c => c == "LeftShoulder"));
        }

        [Test]
        public void APlainPressYieldsToAHeldModifiersChord()
        {
            var set = Sample.Catalog().Set;
            var f = set.Get("enter", BindingSide.Keys);
            Assert.IsTrue(set.Yields(f, BindingSide.Keys, "foot", c => c == "Shift"), "Shift+F rides");
            Assert.IsFalse(set.Yields(f, BindingSide.Keys, "foot", c => false));
            Assert.IsFalse(set.Yields(f, BindingSide.Keys, "car", c => c == "Shift"), "no ride from the driver's seat: F gets out");
            var x = set.Get("enter", BindingSide.Pad);
            Assert.IsTrue(set.Yields(x, BindingSide.Pad, "foot", c => c == "LeftTrigger"), "LT + X reloads, no door");
            Assert.IsTrue(set.Yields(x, BindingSide.Pad, "foot", c => c == "LeftShoulder"), "LB + X rides");
            Assert.IsFalse(set.Yields(set.Get("ride", BindingSide.Pad), BindingSide.Pad, "foot", c => true), "a chord never yields");
            Assert.IsTrue(set.Yields(new Chord("DpadRight"), BindingSide.Pad, "car", c => c == "LeftShoulder"), "LB + d-pad right is the mission, not the dial");
        }

        [Test]
        public void ModifiersAreFoundPerContext()
        {
            var set = Sample.Catalog().Set;
            Assert.IsTrue(set.IsModifier("LeftShoulder", BindingSide.Pad, "car"), "the global quick-save chord");
            Assert.IsTrue(set.IsModifier("Shift", BindingSide.Keys, "foot"));
            Assert.IsFalse(set.IsModifier("Shift", BindingSide.Keys, "car"));
            Assert.IsFalse(set.IsModifier("West", BindingSide.Pad, null));
            var chords = set.ModifierChords(BindingSide.Pad);
            CollectionAssert.Contains(chords, new Chord("DpadUp", "LeftShoulder"));
            CollectionAssert.Contains(chords, new Chord("RightShoulder", "LeftShoulder"));
            Assert.AreEqual(chords.Count, chords.Distinct().Count());
        }

        [Test]
        public void OverridesRoundTripThroughJson()
        {
            var set = Sample.Catalog().Set;
            set.Set("enter", BindingSide.Keys, new Chord("G"));
            set.Set("ride", BindingSide.Pad, new Chord("RightShoulder"));
            set.Set("reverse", BindingSide.Pad, Chord.None);
            string text = SaveJson.Write(set.OverridesTree());
            StringAssert.Contains("\"enter\": \"G\"", text);
            StringAssert.DoesNotContain("sprint", text, "only what differs from the defaults");

            var again = Sample.Catalog().Set;
            var problems = new List<string>();
            Assert.AreEqual(3, again.ReadOverrides(SaveJson.Parse(text), problems));
            Assert.IsEmpty(problems);
            Assert.AreEqual(new Chord("G"), again.Get("enter", BindingSide.Keys));
            Assert.AreEqual(new Chord("RightShoulder"), again.Get("ride", BindingSide.Pad));
            Assert.IsTrue(again.Get("reverse", BindingSide.Pad).IsNone);
            Assert.AreEqual(new Chord("F", "Shift"), again.Get("ride", BindingSide.Keys));
        }

        [Test]
        public void ABadSettingsFileIsSkippedNotThrown()
        {
            var set = Sample.Catalog().Set;
            set.Set("enter", BindingSide.Keys, new Chord("G"));
            var problems = new List<string>();
            Assert.AreEqual(0, set.ReadOverrides(SaveJson.Parse("{\"schema\":\"other\"}"), problems));
            Assert.AreEqual(1, problems.Count);
            Assert.AreEqual(new Chord("F"), set.Get("enter", BindingSide.Keys), "a refused file leaves the defaults");
            problems.Clear();
            var tree = SaveJson.Parse(@"{""schema"":""gamesystems.bindings.v1"",""keys"":{""enter"":""G"",""gone"":""Q"",""aim"":""A+B+C"",""ride"":7},""pad"":{""hazards"":""South""}}");
            Assert.AreEqual(1, set.ReadOverrides(tree, problems));
            Assert.AreEqual(4, problems.Count, string.Join("; ", problems));
            Assert.AreEqual(new Chord("G"), set.Get("enter", BindingSide.Keys));
            Assert.AreEqual(0, set.ReadOverrides(null, problems));
        }
    }

    public class BindingTextTests
    {
        [Test]
        public void LabelsAndTemplatesUseTheBoundChords()
        {
            var c = Sample.Catalog();
            var set = c.Set;
            string Label(string id, BindingSide side)
            {
                var chord = set.Get(id, side);
                return chord.IsNone ? "-" : BindingText.Label(chord, side, c.Names(side));
            }
            Assert.AreEqual("Shift+F", Label("ride", BindingSide.Keys));
            Assert.AreEqual("LB + X", Label("ride", BindingSide.Pad));
            Assert.AreEqual("right mouse", Label("aim", BindingSide.Keys));
            Assert.AreEqual("F  Enter", BindingText.Render("{enter}  Enter", Label));
            Assert.AreEqual("F at a door; pad X", BindingText.Render("{enter} at a door; pad {pad:enter}", Label));
            set.Set("enter", BindingSide.Keys, new Chord("G"));
            Assert.AreEqual("G  Enter", BindingText.Render("{enter}  Enter", Label));
            Assert.AreEqual("no {braces", BindingText.Render("no {braces", Label));
            CollectionAssert.AreEqual(new[] { ("enter", BindingSide.Keys), ("ride", BindingSide.Pad) }, BindingText.Ids("{enter} / {pad:ride}"));
        }
    }

    public class ChordCaptureTests
    {
        static ChordCapture Keys() => new ChordCapture(new[] { "Shift", "Ctrl", "Alt" }, new[] { "Escape" });

        [Test]
        public void APressIsTheChord()
        {
            var c = Keys();
            c.Down("G");
            Assert.IsTrue(c.Done);
            Assert.AreEqual(new Chord("G"), c.Result);
        }

        [Test]
        public void AModifierHeldMakesAChordAndAloneBindsItself()
        {
            var c = Keys();
            c.Down("Shift");
            Assert.IsFalse(c.Done);
            Assert.AreEqual("Shift", c.Holding);
            c.Down("F");
            Assert.AreEqual(new Chord("F", "Shift"), c.Result);

            var alone = Keys();
            alone.Down("Shift");
            alone.Up("Shift");
            Assert.IsTrue(alone.Done);
            Assert.AreEqual(new Chord("Shift"), alone.Result);

            var pad = new ChordCapture(new[] { "LeftShoulder", "RightShoulder", "LeftTrigger" }, new[] { "Start" });
            pad.Down("LeftShoulder");
            pad.Down("RightShoulder");
            Assert.AreEqual(new Chord("RightShoulder", "LeftShoulder"), pad.Result, "the second modifier is the control");
        }

        [Test]
        public void TheCancelKeyStopsWithoutAChord()
        {
            var c = Keys();
            c.Down("Shift");
            c.Down("Escape");
            Assert.IsTrue(c.Done && c.Cancelled);
            Assert.IsTrue(c.Result.IsNone);
            c.Down("G");
            Assert.IsTrue(c.Result.IsNone, "done is done");
        }
    }
}
