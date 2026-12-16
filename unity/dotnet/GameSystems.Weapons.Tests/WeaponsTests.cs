using System;
using System.IO;
using GameSystems.Weapons;
using NUnit.Framework;

namespace GameSystems.Weapons.Tests
{
    public class ManifestTests
    {
        static WeaponManifest manifest;

        [OneTimeSetUp]
        public void Load() => manifest = WeaponManifest.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "manifest.json")));

        [Test]
        public void ReadsTheExportedCatalog()
        {
            Assert.That(manifest.Weapons.Count, Is.GreaterThanOrEqualTo(25));
            var kestrel = manifest.Get("kestrel");
            Assert.That(kestrel.Name, Is.EqualTo("Kestrel Service"));
            Assert.That(kestrel.Class, Is.EqualTo("pistol"));
            Assert.That(kestrel.Slot, Is.EqualTo("sidearm"));
            Assert.That(kestrel.Firearm, Is.True);
            Assert.That(kestrel.Models[0], Is.EqualTo("kestrel.glb"));
            Assert.That(kestrel.Capacity, Is.EqualTo(15));
            Assert.That(kestrel.AimTime, Is.EqualTo(0.16).Within(1e-9));
            Assert.That(kestrel.DrySound, Is.EqualTo("dry-fire"));
            Assert.That(kestrel.TryAnchor("grip_primary", out var grip), Is.True);
            Assert.That(grip.Y, Is.EqualTo(-0.027).Within(1e-9));
            Assert.That(kestrel.TryAnchor("muzzle", out var muzzle), Is.True);
            Assert.That(muzzle.Z, Is.LessThan(-0.1), "the muzzle is toward -Z");
            Assert.That(manifest.Get("brant").Class, Is.EqualTo("shotgun"));
            Assert.That(manifest.Get("corvid").Slot, Is.EqualTo("primary"));
            Assert.That(manifest.Get("nothing"), Is.Null);
        }

        [Test]
        public void EveryWeaponHasAModelAndEveryFirearmAGrip()
        {
            foreach (var w in manifest.Weapons)
            {
                Assert.That(w.Models.Length, Is.GreaterThan(0), w.Id);
                Assert.That(w.Licence, Is.EqualTo("MIT").Or.EqualTo("CC0-1.0"), w.Id);
                if (w.Firearm) Assert.That(w.Anchors.ContainsKey("grip_primary") && w.Anchors.ContainsKey("muzzle"), Is.True, w.Id);
            }
        }

        [Test]
        public void RejectsWrongSchemaAndDuplicates()
        {
            Assert.Throws<FormatException>(() => WeaponManifest.Parse("{\"schema\":\"other\",\"weapons\":[]}"));
            const string one = "{\"id\":\"a\",\"kind\":\"melee\",\"lods\":[{\"file\":\"a.glb\"}]}";
            Assert.Throws<FormatException>(() => WeaponManifest.Parse($"{{\"schema\":\"{WeaponManifest.Schema}\",\"weapons\":[{one},{one}]}}"));
            Assert.Throws<FormatException>(() => WeaponManifest.Parse($"{{\"schema\":\"{WeaponManifest.Schema}\",\"weapons\":[{{\"id\":\"f\",\"kind\":\"firearm\",\"lods\":[{{\"file\":\"f.glb\"}}]}}]}}"));
            Assert.That(WeaponManifest.Parse($"{{\"schema\":\"{WeaponManifest.Schema}\",\"weapons\":[{one}]}}").Get("a").Firearm, Is.False);
        }
    }

    public class SlotTests
    {
        static WeaponSlots Three() => new WeaponSlots(new[] { "kestrel", "brant", "corvid" });

        [Test]
        public void HolsteredByDefault()
        {
            var s = Three();
            Assert.That(s.Holstered, Is.True);
            Assert.That(s.Current, Is.Null);
            Assert.That(s.Changes, Is.EqualTo(0));
        }

        [Test]
        public void SlotKeysDrawAndPressedAgainHolster()
        {
            var s = Three();
            Assert.That(s.Press(2), Is.True);
            Assert.That(s.Current, Is.EqualTo("brant"));
            Assert.That(s.Press(3), Is.True);
            Assert.That(s.Current, Is.EqualTo("corvid"));
            Assert.That(s.Press(3), Is.True);
            Assert.That(s.Holstered, Is.True);
            Assert.That(s.Last, Is.EqualTo(3));
            Assert.That(s.Press(4), Is.False);
            Assert.That(s.Press(0), Is.False);
            Assert.That(s.Changes, Is.EqualTo(3));
        }

        [Test]
        public void WheelCyclesRoundHolsteredAndSkipsEmptySlots()
        {
            var s = new WeaponSlots(new[] { "kestrel", null, "corvid" });
            Assert.That(s.Step(1), Is.EqualTo(1));
            Assert.That(s.Step(1), Is.EqualTo(3));
            Assert.That(s.Step(1), Is.EqualTo(0));
            Assert.That(s.Step(-1), Is.EqualTo(3));
            Assert.That(s.Step(-1), Is.EqualTo(1));
            Assert.That(s.Step(-1), Is.EqualTo(0));
            var empty = new WeaponSlots(new string[] { null, null });
            Assert.That(empty.Step(1), Is.EqualTo(0));
            Assert.That(empty.DrawLast(), Is.False);
        }

        [Test]
        public void DrawLastTakesOutTheWeaponLastHeld()
        {
            var s = Three();
            Assert.That(s.DrawLast(), Is.True);
            Assert.That(s.Current, Is.EqualTo("kestrel"));
            s.Press(3);
            s.Holster();
            Assert.That(s.DrawLast(), Is.True);
            Assert.That(s.Current, Is.EqualTo("corvid"));
        }

        [Test]
        public void EmptyingTheSlotInHandHolsters()
        {
            var s = Three();
            s.Press(2);
            s.Set(2, null);
            Assert.That(s.Holstered, Is.True);
            Assert.That(s.SlotOf("corvid"), Is.EqualTo(3));
            Assert.That(s.Select(2), Is.False);
        }
    }

    public class AimTests
    {
        [Test]
        public void EasesInAndOutOverTheAimTime()
        {
            var a = new AimState();
            a.Update(0.1, true, true, 0.2, 0.4);
            Assert.That(a.Ramp, Is.EqualTo(0.5).Within(1e-9));
            Assert.That(a.Weight, Is.EqualTo(0.5).Within(1e-9));
            a.Update(0.15, true, true, 0.2, 0.4);
            Assert.That(a.Full, Is.True);
            Assert.That(a.Weight, Is.EqualTo(1));
            a.Update(0.1, false, true, 0.2, 0.4);
            Assert.That(a.Ramp, Is.EqualTo(0.75).Within(1e-9));
            Assert.That(a.Aiming, Is.False);
            a.Update(1, false, true, 0.2, 0.4);
            Assert.That(a.Weight, Is.EqualTo(0));
        }

        [Test]
        public void NotAllowedEasesOutAndCancelDropsAtOnce()
        {
            var a = new AimState();
            a.Update(1, true, true);
            a.Update(0.05, true, false, 0.2, 0.2);
            Assert.That(a.Aiming, Is.False);
            Assert.That(a.Ramp, Is.EqualTo(0.75).Within(1e-9));
            a.Update(1, true, true);
            a.Cancel();
            Assert.That(a.Weight, Is.EqualTo(0));
        }

        [Test]
        public void WeightIsSmoothAtBothEnds()
        {
            Assert.That(AimState.Smooth(0.01), Is.LessThan(0.001));
            Assert.That(AimState.Smooth(0.99), Is.GreaterThan(0.999));
            Assert.That(AimState.Smooth(-1), Is.EqualTo(0));
            Assert.That(AimState.Smooth(2), Is.EqualTo(1));
        }

        [Test]
        public void ShoulderSwapEases()
        {
            var a = new AimState();
            Assert.That(a.Side, Is.EqualTo(1));
            a.SwapShoulder();
            a.Update(AimState.SwapSeconds / 2, true, true);
            Assert.That(a.Side, Is.EqualTo(0).Within(1e-9));
            a.Update(1, true, true);
            Assert.That(a.Side, Is.EqualTo(-1));
            a.Cancel(resetShoulder: true);
            Assert.That(a.Side, Is.EqualTo(1));
        }

        [Test]
        public void FramingsAreTheBrowserCamera()
        {
            Assert.That(ShoulderView.Hip.Boom, Is.EqualTo(4.65));
            Assert.That(ShoulderView.Aim.Boom, Is.EqualTo(2.45));
            Assert.That(ShoulderView.Aim.Fov, Is.EqualTo(46));
            var half = ShoulderView.Lerp(ShoulderView.Hip, ShoulderView.Aim, 0.5);
            Assert.That(half.Boom, Is.EqualTo(3.55).Within(1e-9));
            Assert.That(half.PivotHeight, Is.EqualTo(1.385).Within(1e-9));
            Assert.That(ShoulderView.ZoomedFov(46, 1), Is.EqualTo(46));
            // tan(fov'/2) = tan(fov/2) / zoom
            double z = ShoulderView.ZoomedFov(46, 4);
            Assert.That(Math.Tan(z * Math.PI / 360), Is.EqualTo(Math.Tan(46 * Math.PI / 360) / 4).Within(1e-12));
        }
    }
}
