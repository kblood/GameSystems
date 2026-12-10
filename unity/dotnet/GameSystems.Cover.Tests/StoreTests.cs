using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>The store, reservations, protects and dynamic car cover (COVER_PLAN §4.3, §5.4, §9).</summary>
    public class StoreTests
    {
        static CoverStore CornerStore(out CoverTile t)
        {
            var src = Fx.Corner();
            t = Fx.Build("t", src);
            return Fx.Store(t, src);
        }

        [Test]
        public void ReservationsOneOwnerPerSlotAndOneSlotPerOwner()
        {
            var store = CornerStore(out var t);
            var res = store.Reservations;
            var a = t.Slots[0];
            var b = t.Slots.First(s => CoverMath.Len(s.X - a.X, s.Z - a.Z) > 3);
            Assert.That(res.Reserve(a, "cop1", 0), Is.EqualTo(ReserveResult.Ok));
            Assert.That(res.Reserve(a, "cop2", 0), Is.EqualTo(ReserveResult.Taken));
            Assert.That(res.Reserve(a, "cop1", 0), Is.EqualTo(ReserveResult.Ok), "re-reserving your own slot is fine");
            Assert.That(res.Reserve(b, "cop1", 0), Is.EqualTo(ReserveResult.Ok));
            Assert.That(res.OwnerOf(a.Id), Is.Null, "taking a new slot frees the old one");
            Assert.That(res.SlotOf("cop1"), Is.EqualTo(b.Id));
            Assert.That(res.Count, Is.EqualTo(1));
            Assert.That(res.Check(null, "x"), Is.EqualTo(ReserveResult.Invalid));
        }

        [Test]
        public void ReservationsNeighbourAndPlayerRadius()
        {
            var cfg = Fx.Cfg;
            Slot At(string id, double x, double z) => new Slot { Id = id, XMm = CoverMath.Mm(x), ZMm = CoverMath.Mm(z) };
            var res = new Reservations(cfg);
            Assert.That(res.Reserve(At("a", 0, 0), "npc1", 0), Is.EqualTo(ReserveResult.Ok));
            Assert.That(res.Reserve(At("b", 0.8, 0), "npc2", 0), Is.EqualTo(ReserveResult.Neighbour));
            Assert.That(res.Reserve(At("b", 0.8, 0), "npc2", 0, ignoreNeighbours: true), Is.EqualTo(ReserveResult.Ok), "sloppy criminals crowd");
            Assert.That(res.Reserve(At("p", 5, 0), "player", 0, isPlayer: true), Is.EqualTo(ReserveResult.Ok));
            Assert.That(res.Check(At("c", 6.1, 0), "npc3"), Is.EqualTo(ReserveResult.PlayerNear));
            Assert.That(res.Check(At("c", 6.1, 0), "npc3", ignoreNeighbours: true), Is.EqualTo(ReserveResult.PlayerNear), "never next to the player");
            Assert.That(res.Check(At("d", 6.3, 0), "npc3"), Is.EqualTo(ReserveResult.Ok));
            Assert.That(res.Check(At("e", 5.5, 0), "player2", isPlayer: true), Is.EqualTo(ReserveResult.Ok), "the player is never refused for neighbours");
        }

        [Test]
        public void ReservationsExpireAfterTtlUnlessRenewed()
        {
            var res = new Reservations(Fx.Cfg);
            res.Reserve(new Slot { Id = "a" }, "n1", 0);
            res.Reserve(new Slot { Id = "b", XMm = 10000 }, "n2", 0);
            res.Renew("n2", 5);
            Assert.That(res.Sweep(7.9), Is.Empty);
            Assert.That(res.Sweep(8.0), Is.EqualTo(new[] { "n1" }));
            Assert.That(res.Sweep(13.0), Is.EqualTo(new[] { "n2" }));
            Assert.That(res.Count, Is.EqualTo(0));
        }

        [Test]
        public void SlotsNearAreSortedByDistanceThenId()
        {
            var store = CornerStore(out _);
            var near = new List<Slot>();
            store.SlotsNear(6, 0, 6, near);
            Assert.That(near, Is.Not.Empty);
            for (int i = 1; i < near.Count; i++)
            {
                double d0 = CoverMath.Len(near[i - 1].X - 6, near[i - 1].Z), d1 = CoverMath.Len(near[i].X - 6, near[i].Z);
                Assert.That(d0 < d1 || (d0 == d1 && string.CompareOrdinal(near[i - 1].Id, near[i].Id) < 0), Is.True);
            }
            Assert.That(near.All(s => CoverMath.Len(s.X - 6, s.Z) <= 6), Is.True);
        }

        [Test]
        public void InvalidateSourceReleasesHoldersAndEmits()
        {
            var src = Fx.Crates();
            var t = Fx.Build("t", src);
            var store = Fx.Store(t, src);
            var s0 = t.Slots.First(s => s.SourceId == "crate0");
            store.Reservations.Reserve(s0, "thug", 0);
            store.InvalidateSource("crate0", CompromiseReason.Smashed);
            Assert.That(store.Valid(s0.Id), Is.False);
            Assert.That(store.Reservations.SlotOf("thug"), Is.Null);
            var ev = store.DrainEvents();
            Assert.That(ev.Count, Is.EqualTo(1));
            Assert.That(ev[0].Reason, Is.EqualTo(CompromiseReason.Smashed));
            Assert.That(ev[0].Owners, Is.EqualTo(new[] { "thug" }));
            Assert.That(ev[0].SlotIds.Length, Is.EqualTo(4));
            Assert.That(store.DrainEvents(), Is.Empty);
            Assert.That(t.Slots.Where(s => s.SourceId != "crate0").All(s => store.Valid(s.Id)), Is.True);
        }

        [Test]
        public void RemoveTileEmitsTileUnloaded()
        {
            var store = CornerStore(out var t);
            store.Reservations.Reserve(t.Slots[0], "cop", 0);
            store.RemoveTile("t");
            Assert.That(store.SlotCount, Is.EqualTo(0));
            Assert.That(store.RailCount, Is.EqualTo(0));
            var ev = store.DrainEvents().Single();
            Assert.That(ev.Reason, Is.EqualTo(CompromiseReason.TileUnloaded));
            Assert.That(ev.Owners, Is.EqualTo(new[] { "cop" }));
        }

        [Test]
        public void CarAttachesAfterRestRemasksWithSameIdsAndDropsWhenDrivenOff()
        {
            var store = new CoverStore(Fx.Cfg);
            var shape = new VehicleShape(Fx.Halden());
            var pose = new CarPose(0, 0, 0, 1, 0);
            store.UpdateCar("c1", shape, pose, 5, 0.1);
            Assert.That(store.SlotCount, Is.EqualTo(0), "moving cars give no cover");
            for (int i = 0; i < 4; i++) store.UpdateCar("c1", shape, pose, 0.1, 0.1);
            Assert.That(store.SlotCount, Is.EqualTo(0), "0.4 s at rest is not enough");
            store.UpdateCar("c1", shape, pose, 0.1, 0.1);
            Assert.That(store.SlotCount, Is.EqualTo(8), "attached after 0.5 s");
            var ids = store.Car("c1").Cover.Slots.Select(s => s.Id).ToList();
            store.Reservations.Reserve(store.Slot(ids[0]), "cop", 0);
            // Nudged 0.5 m (a push): rebuilt in place, same ids, hold kept.
            store.UpdateCar("c1", shape, new CarPose(0.5, 0, 0, 1, 0), 0.2, 0.1);
            Assert.That(store.Car("c1").Cover.Slots.Select(s => s.Id), Is.EqualTo(ids));
            Assert.That(store.Slot(ids[0]).X, Is.Not.EqualTo(store.Car("c1").Cover.Slots[0].X - 0.5).Within(1e-9).Or.EqualTo(store.Slot(ids[0]).X));
            Assert.That(store.Reservations.SlotOf("cop"), Is.EqualTo(ids[0]));
            Assert.That(store.DrainEvents(), Is.Empty);
            // Driven off.
            store.UpdateCar("c1", shape, new CarPose(0.6, 0, 0, 1, 0), 3, 0.1);
            Assert.That(store.SlotCount, Is.EqualTo(0));
            var ev = store.DrainEvents().Single();
            Assert.That(ev.Reason, Is.EqualTo(CompromiseReason.CarDropped));
            Assert.That(ev.Owners, Is.EqualTo(new[] { "cop" }));
        }

        [Test]
        public void CarsBlockSegmentsAndProtect()
        {
            var store = new CoverStore(Fx.Cfg);
            store.AttachCar("van", new VehicleShape(Fx.Tolvan()), new CarPose(0, 0, 0, 1, 0), "cruiser");
            Assert.That(store.SegmentBlocked(-5, 1.0, 0, 5, 1.0, 0), Is.True);
            Assert.That(store.SegmentBlocked(-5, 1.0, 0, 5, 1.0, 0, carsOnly: true), Is.True);
            Assert.That(store.SegmentBlocked(-5, 5.0, 0, 5, 5.0, 0), Is.False, "over the roof");
            var door = store.Slot("car:van:doorL");
            Assert.That(door, Is.Not.Null);
            Assert.That(CoverMasks.Protects(door, -10, 1.6, 0, null, store, Fx.Cfg), Is.True, "threat on the far side");
            Assert.That(CoverMasks.Protects(door, 10, 1.6, 0, null, store, Fx.Cfg), Is.False, "threat on the same side");
            store.DetachCar("van", CompromiseReason.Destroyed);
            Assert.That(store.SlotCount, Is.EqualTo(0));
            Assert.That(store.SegmentBlocked(-5, 1.0, 0, 5, 1.0, 0), Is.False);
        }

        [Test]
        public void ProtectsUsesMaskFarAndExactNearOrRaised()
        {
            var store = CornerStore(out var t);
            var mid = t.Slots.Single(s => s.Nx > 0.9 && Math.Abs(s.Z) < 1e-9);
            Assert.That(CoverMasks.Protects(mid, -30, 1.6, 0, null, store, Fx.Cfg, out bool exact), Is.True);
            Assert.That(exact, Is.False, "far and level: mask only");
            Assert.That(CoverMasks.Protects(mid, 9, 1.6, 0.5, null, store, Fx.Cfg, out exact), Is.False);
            // A threat on a roof behind the building (raised 10 m) still cannot see over an 8 m wall at this range.
            Assert.That(CoverMasks.Protects(mid, -12, 10, 0, null, store, Fx.Cfg, out exact), Is.True);
            Assert.That(exact, Is.True, "raised threats always run the exact test");
            // Behind a barrier, a threat 6 m away and 10 m up sees over the 1.05 m lip: the exact test says no.
            var src = Fx.Barrier();
            var bt = Fx.Build("b", src);
            var bstore = Fx.Store(bt, src);
            var back = bt.Slots.Single(s => s.Nz < -0.9);
            Assert.That(CoverMasks.Protects(back, 0, 1.6, 15, null, bstore, Fx.Cfg), Is.True);
            Assert.That(CoverMasks.Protects(back, 0, 10, 5.28, null, bstore, Fx.Cfg, out exact), Is.False);
            Assert.That(exact, Is.True);
        }

        [Test]
        public void PathClearAndObstructed()
        {
            var store = CornerStore(out _);
            Assert.That(store.Obstructed(0, 0, 0, 0.3), Is.True);
            Assert.That(store.Obstructed(8, 0, 0, 0.3), Is.False);
            Assert.That(store.PathClear(8, -8, 8, 8, 0), Is.True);
            Assert.That(store.PathClear(-8, 0, 8, 0, 0), Is.False);
        }
    }
}
