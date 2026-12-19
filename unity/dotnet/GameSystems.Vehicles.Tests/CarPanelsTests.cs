using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    /// <summary>CarPanelSet: togglePart and setPanel's rules, the swing rate, the shut at speed and the panel in reach.</summary>
    public class CarPanelsTests
    {
        // mote_hatch's parts (export/vehicles/mote_hatch.vehicle.json), anchors as catalog.js puts them
        static readonly Vec3 Dims = new Vec3(1.76, 1.5, 3.86);

        static CarPanelSet Mote()
        {
            var set = new CarPanelSet();
            set.Add(new CarPanel { Id = "door_fl", Node = "Door_FL", Kind = "door", Side = "left", Lockable = true, OpenSeconds = 1, OpenAngle = 1.15,
                Pivot = new Vec3(-0.8, 0.62, 0.855), Anchor = CarPanelSet.AnchorFor("left", new Vec3(-0.8, 0.62, 0.855), Dims, new Vec3(-1.4, 0, 0.3)) });
            set.Add(new CarPanel { Id = "hood", Node = "Hood", Kind = "hood", Side = "front", OpenSeconds = 1.2, OpenAngle = -1.12,
                Pivot = new Vec3(0, 0.937, 0.915), Anchor = CarPanelSet.AnchorFor("front", new Vec3(0, 0.937, 0.915), Dims) });
            set.Add(new CarPanel { Id = "hatch", Node = "Hatch", Kind = "hatch", Side = "rear", Lockable = true, OpenSeconds = 1.3, OpenAngle = 1.3,
                Pivot = new Vec3(0, 1.366, -1.452), Anchor = CarPanelSet.AnchorFor("rear", new Vec3(0, 1.366, -1.452), Dims) });
            set.Add(new CarPanel { Id = "fuel_flap", Node = "FuelFlap", Kind = "fuel_flap", Side = "right", Lockable = true, OpenSeconds = 0.5, OpenAngle = -1.45,
                Pivot = new Vec3(0.865, 0.865, -1.035), Anchor = CarPanelSet.AnchorFor("right", new Vec3(0.865, 0.865, -1.035), Dims) });
            return set;
        }

        [Test]
        public void AnchorsFollowTheCatalog()
        {
            var set = Mote();
            Assert.That(set.Find("door_fl").Anchor, Is.EqualTo(new Vec3(-1.4, 0, 0.3)), "a door's is its seat's entry point");
            Assert.That(set.Find("hood").Anchor.Z, Is.EqualTo(1.93 + 0.4).Within(1e-9));
            Assert.That(set.Find("hatch").Anchor.Z, Is.EqualTo(-1.93 - 0.4).Within(1e-9));
            Assert.That(set.Find("fuel_flap").Anchor, Is.EqualTo(new Vec3(0.88 + 0.4, 0, -1.035)));
            Assert.That(set.Find("hatch").Type, Is.EqualTo(PanelKind.Trunk));
            Assert.That(set.Find("fuel_flap").Type, Is.EqualTo(PanelKind.FuelFlap));
            Assert.That(set.Find("fuel_flap").Label, Is.EqualTo("fuel flap"));
        }

        [Test]
        public void TogglesOpenAndShutAtTheDoorsRate()
        {
            var set = Mote();
            var hood = set.Find("hood");
            Assert.That(CarPanelSet.Action(hood), Is.EqualTo("Open hood"));
            Assert.That(set.Toggle(hood, 0, false), Is.EqualTo(PanelRefusal.None));
            Assert.That(CarPanelSet.Action(hood), Is.EqualTo("Close hood"));
            set.Step(0.6, 0);
            Assert.That(hood.Fraction, Is.EqualTo(0.5).Within(1e-9), "1.2 s for the whole swing");
            set.Step(1, 0);
            Assert.That(hood.Fraction, Is.EqualTo(1));
            Assert.That(set.Toggle(hood, 0, false), Is.EqualTo(PanelRefusal.None));
            set.Step(0.3, 0);
            Assert.That(hood.Fraction, Is.EqualTo(0.75).Within(1e-9));
            Assert.That(set.Busy, Is.True);
            set.Step(2, 0);
            Assert.That(set.Busy, Is.False);
        }

        [Test]
        public void ALockHoldsTheDoorsRearAndFlapButNotTheBonnet()
        {
            var set = Mote();
            Assert.That(set.Toggle(set.Find("door_fl"), 0, true), Is.EqualTo(PanelRefusal.Locked));
            Assert.That(set.Toggle(set.Find("hatch"), 0, true), Is.EqualTo(PanelRefusal.Locked));
            Assert.That(set.Toggle(set.Find("fuel_flap"), 0, true), Is.EqualTo(PanelRefusal.Locked));
            Assert.That(set.Toggle(set.Find("hood"), 0, true), Is.EqualTo(PanelRefusal.None));
            Assert.That(CarPanelSet.Message(PanelRefusal.Locked), Is.EqualTo("That panel is locked."));
        }

        [Test]
        public void NothingOpensOnTheMove()
        {
            var set = Mote();
            Assert.That(set.Toggle(set.Find("door_fl"), 1.2, false), Is.EqualTo(PanelRefusal.Moving));
            Assert.That(set.Find("door_fl").Target, Is.EqualTo(0));
            Assert.That(set.Toggle(set.Find("door_fl"), -0.4, false), Is.EqualTo(PanelRefusal.None), "creeping at 0.4 m/s counts as stopped");
        }

        [Test]
        public void OpenPanelsStayOpenWhenRollingSlowlyAndSwingShutWhenDrivingOffFast()
        {
            var set = Mote();
            var door = set.Find("door_fl");
            var flap = set.Find("fuel_flap");
            set.Toggle(door, 0, false);
            set.Toggle(flap, 0, false);
            set.Step(2, 0);
            Assert.That(set.Step(0.1, 3), Is.EqualTo(0), "at 3 m/s the door stays open");
            Assert.That(door.Fraction, Is.EqualTo(1));
            Assert.That(set.Step(0.1, 6), Is.EqualTo(2), "faster than 4 m/s both swing shut");
            Assert.That(door.Target, Is.EqualTo(0));
            Assert.That(set.Slammed, Is.EqualTo(2));
            set.Step(2, 6);
            Assert.That(door.Fraction, Is.EqualTo(0));
            Assert.That(set.Step(0.1, 8), Is.EqualTo(0), "shut doors are not counted again");
        }

        [Test]
        public void TheNearestPanelInReachIsTheOneToWork()
        {
            var set = Mote();
            // at the nose: the bonnet
            int i = set.Nearest(new Vec3(0, 0, 2.6), CarPanelSet.Reach, null, out double d);
            Assert.That(set.Panels[i].Id, Is.EqualTo("hood"));
            Assert.That(d, Is.EqualTo(0.27).Within(1e-9));
            // by the right rear wheel: the fuel flap
            Assert.That(set.Panels[set.Nearest(new Vec3(1.5, 0, -1.2), CarPanelSet.Reach, null, out _)].Id, Is.EqualTo("fuel_flap"));
            // a locked car: the flap is passed over, nothing else is in reach there
            Assert.That(set.Nearest(new Vec3(1.5, 0, -1.2), CarPanelSet.Reach, p => !p.Lockable, out _), Is.EqualTo(-1));
            // far from the car: nothing
            Assert.That(set.Nearest(new Vec3(4, 0, 0), CarPanelSet.Reach, null, out _), Is.EqualTo(-1));
        }

        [Test]
        public void HoldPutsAPanelWhereSomeoneElseLeftIt()
        {
            var set = Mote();
            var door = set.Find("door_fl");
            set.Toggle(door, 0, false);
            set.Step(2, 0);
            CarPanelSet.Hold(door, 0);
            Assert.That((door.Fraction, door.Target), Is.EqualTo((0.0, 0.0)));
            Assert.That(door.Open, Is.False);
        }
    }
}
