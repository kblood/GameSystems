using System.Linq;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    /// <summary>rig.js partRig, visuals.js crushMode and strongerMode, deformation.js partDamage, case by case.</summary>
    public class DamagePartsTests
    {
        static System.Collections.Generic.List<DamagePart> Hatch() => DamageParts.Rig(new[] { "FL", "FR" }, "Hatch",
            new[] { ("Glass_Windshield", new[] { DamageZone.Front }) },
            new[] { ("Lamp_Head_L", new[] { DamageZone.Front, DamageZone.Left }) });

        [Test]
        public void TheRigHasWheelsBumpersDoorsBonnetRearPanesAndLamps()
        {
            var rig = Hatch();
            Assert.That(rig.Select(p => p.Node), Is.EqualTo(new[] { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR", "Bumper_Front", "Bumper_Rear",
                "Door_FL", "Door_FR", "Hood", "Hatch", "Glass_Windshield", "Lamp_Head_L" }));
            var door = rig.First(p => p.Node == "Door_FR");
            Assert.That(door.Zones, Is.EqualTo(new[] { DamageZone.Right }));
            Assert.That(door.Angle, Is.EqualTo(-0.75));
            var bumper = rig.First(p => p.Node == "Bumper_Front");
            Assert.That((bumper.Open, bumper.Detach, bumper.Angle), Is.EqualTo((0.32, 0.62, 0.16)));
        }

        [Test]
        public void CrushLimitsFollowTheKind()
        {
            var rig = Hatch();
            DamagePart hood = rig.First(p => p.Node == "Hood"), door = rig.First(p => p.Node == "Door_FL");
            DamagePart pane = rig.First(p => p.Node == "Glass_Windshield"), lamp = rig.First(p => p.Node == "Lamp_Head_L");
            Assert.That(DamageParts.CrushMode(hood, 0.07), Is.EqualTo(DamagePartMode.None));
            Assert.That(DamageParts.CrushMode(hood, 0.08), Is.EqualTo(DamagePartMode.Open));
            Assert.That(DamageParts.CrushMode(hood, 0.3), Is.EqualTo(DamagePartMode.Detached));
            // a door hinges on a vertical axis: it jams, opens only at 36 cm and never tears off from the crush
            Assert.That(DamageParts.CrushMode(door, 0.35), Is.EqualTo(DamagePartMode.None));
            Assert.That(DamageParts.CrushMode(door, 2), Is.EqualTo(DamagePartMode.Open));
            Assert.That(DamageParts.CrushMode(pane, 0.035), Is.EqualTo(DamagePartMode.Cracked));
            Assert.That(DamageParts.CrushMode(pane, 0.17), Is.EqualTo(DamagePartMode.Detached));
            Assert.That(DamageParts.CrushMode(lamp, 0.11), Is.EqualTo(DamagePartMode.None));
            Assert.That(DamageParts.CrushMode(lamp, 0.12), Is.EqualTo(DamagePartMode.Detached));
            Assert.That(DamageParts.CrushMode(hood, 0), Is.EqualTo(DamagePartMode.None));
        }

        [Test]
        public void ThePartTakesTheStrongerOfZoneDamageAndCrush()
        {
            var rig = Hatch();
            DamagePart hood = rig.First(p => p.Node == "Hood"), lamp = rig.First(p => p.Node == "Lamp_Head_L");
            var zones = new double[] { 0.3, 0, 0, 0 };
            Assert.That(DamageParts.Mode(hood, zones, 0), Is.EqualTo(DamagePartMode.Open));
            Assert.That(DamageParts.Mode(hood, zones, 0.31), Is.EqualTo(DamagePartMode.Detached));
            Assert.That(DamageParts.Mode(hood, new double[] { 0.8, 0, 0, 0 }, 0.09), Is.EqualTo(DamagePartMode.Detached));
            // a lamp reads the worst of its zones
            Assert.That(DamageParts.Mode(lamp, new double[] { 0, 0, 0.45, 0 }, 0), Is.EqualTo(DamagePartMode.Detached));
            Assert.That(DamageParts.Stronger(DamagePartMode.Open, DamagePartMode.Cracked), Is.EqualTo(DamagePartMode.Open));
            Assert.That(DamageParts.Mode(rig[0], zones, 1), Is.EqualTo(DamagePartMode.None), "a wheel goes with its tyre only");
            Assert.That(DamageParts.Mode(rig[0], zones, 0, tyreDetached: true), Is.EqualTo(DamagePartMode.Detached));
        }
    }
}
