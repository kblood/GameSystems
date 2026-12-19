using System;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Parking;
using NUnit.Framework;

namespace GameSystems.Parking.Tests
{
    public class FillTests
    {
        [Test]
        public void UnitAndStreamMatchTheJsKit()
        {
            // extensions/parking/fill.js in node: unit(0, ''), unit(7, 'park:a#fill'), unit(42, 'kerb#12#car'), stream(42, 'kerb#12#car') x3
            Assert.That(ParkingFill.Unit(0, ""), Is.EqualTo(0.8339333257172257).Within(1e-15));
            Assert.That(ParkingFill.Unit(7, "park:a#fill"), Is.EqualTo(0.2550642497371882).Within(1e-15));
            Assert.That(ParkingFill.Unit(42, "kerb#12#car"), Is.EqualTo(0.699434649432078).Within(1e-15));
            var r = ParkingFill.Stream(42, "kerb#12#car");
            Assert.That(r(), Is.EqualTo(0.6959139024838805).Within(1e-15));
            Assert.That(r(), Is.EqualTo(0.3245999540667981).Within(1e-15));
            Assert.That(r(), Is.EqualTo(0.9746110099367797).Within(1e-15));
        }

        [Test]
        public void OccupantIsDeterministicPerSeedAndSlot()
        {
            var a = ParkingFill.OccupantOf("park:x#3", "downtown", SlotKind.Kerb, 12, 42, 3, 8, 16);
            var b = ParkingFill.OccupantOf("park:x#3", "downtown", SlotKind.Kerb, 12, 42, 3, 8, 16);
            Assert.That(a.HasValue, Is.EqualTo(b.HasValue));
            if (a.HasValue)
            {
                Assert.That(a.Value.Model, Is.EqualTo(b.Value.Model));
                Assert.That(a.Value.Paint, Is.EqualTo(b.Value.Paint));
                Assert.That(a.Value.Locked, Is.EqualTo(b.Value.Locked));
            }
        }

        [Test]
        public void DensityFollowsDistrictAndStaysUnderTheCap()
        {
            int Count(string district, SlotKind kind, double hour)
            {
                int n = 0;
                for (int i = 0; i < 4000; i++) if (ParkingFill.OccupantOf($"s{i}", district, kind, hour, 1, 3, 8) != null) n++;
                return n;
            }
            int downtownNoon = Count("downtown", SlotKind.Kerb, 12), suburbNoon = Count("suburb", SlotKind.Kerb, 12);
            Assert.That(downtownNoon / 4000.0, Is.EqualTo(0.72).Within(0.03));
            Assert.That(suburbNoon, Is.LessThan(downtownNoon));
            // offices empty at night, homes fill
            Assert.That(Count("downtown", SlotKind.Kerb, 2), Is.LessThan(downtownNoon * 0.75));
            Assert.That(Count("suburb", SlotKind.Kerb, 2), Is.GreaterThan(suburbNoon * 1.4));
            for (double h = 0; h < 24; h += 0.5)
                foreach (var d in new[] { "downtown", "midrise", "corridor", "suburb" })
                    foreach (SlotKind k in Enum.GetValues(typeof(SlotKind)))
                        Assert.That(ParkingFill.Rate(d, k, h), Is.InRange(0.0, ParkingFill.MaxRate));
        }

        [Test]
        public void ModelsPaintsAndLocksVary()
        {
            var cars = Enumerable.Range(0, 3000).Select(i => ParkingFill.OccupantOf($"s{i}", "downtown", SlotKind.Kerb, 12, 9, 3, 8, 16))
                .Where(o => o.HasValue).Select(o => o.Value).ToList();
            Assert.That(cars.Select(c => c.Model).Distinct().Count(), Is.EqualTo(3));
            Assert.That(cars.Select(c => c.Paint).Distinct().Count(), Is.EqualTo(8));
            double locked = cars.Count(c => c.Locked) / (double)cars.Count;
            Assert.That(locked, Is.EqualTo(0.55).Within(0.04));
            Assert.That(cars.All(c => Math.Abs(c.YawJitter) <= 0.05 && Math.Abs(c.LateralJitter) <= 0.12));

            // a host that wants most cars locked scales the unlocked share; the same draws, so the same cars and paints
            var most = Enumerable.Range(0, 3000).Select(i => ParkingFill.OccupantOf($"s{i}", "suburb", SlotKind.Kerb, 12, 9, 3, 8, 16, 1, 0.6))
                .Where(o => o.HasValue).Select(o => o.Value).ToList();
            Assert.That(most.Count(c => c.Locked) / (double)most.Count, Is.EqualTo(1 - 0.6 * 0.6).Within(0.04));
            var kit = Enumerable.Range(0, 3000).Select(i => ParkingFill.OccupantOf($"s{i}", "suburb", SlotKind.Kerb, 12, 9, 3, 8, 16))
                .Where(o => o.HasValue).Select(o => o.Value).ToList();
            Assert.That(most.Select(c => (c.Model, c.Paint)), Is.EqualTo(kit.Select(c => (c.Model, c.Paint))));
            Assert.That(most.Zip(kit, (m, k) => !k.Locked || m.Locked).All(x => x), "a car locked in the kit stays locked");
        }

        [Test]
        public void TablesForTheExportDistricts()
        {
            Assert.That(ParkingFill.TableOf("midrise"), Is.EqualTo("residential"));
            Assert.That(ParkingFill.TableOf("corridor"), Is.EqualTo("commercial"));
            Assert.That(ParkingFill.TableOf("suburb"), Is.EqualTo("suburbs"));
            Assert.That(ParkingFill.TableOf("downtown"), Is.EqualTo("downtown"));
        }
    }

    public class GeometryTests
    {
        [Test]
        public void FootprintIsTheCarRotated()
        {
            var f = SlotGeometry.Footprint(10, 20, 0);
            Assert.That(f.Where((_, i) => i % 2 == 0).Max() - f.Where((_, i) => i % 2 == 0).Min(), Is.EqualTo(1.9).Within(1e-9));
            Assert.That(f.Where((_, i) => i % 2 == 1).Max() - f.Where((_, i) => i % 2 == 1).Min(), Is.EqualTo(4.8).Within(1e-9));
            var g = SlotGeometry.Footprint(0, 0, Math.PI / 2);
            Assert.That(g.Where((_, i) => i % 2 == 0).Max(), Is.EqualTo(2.4).Within(1e-9));
        }

        [Test]
        public void OverlapAndClearance()
        {
            var car = SlotGeometry.Footprint(0, 0, 0);
            var box = new double[] { 2, -1, 4, -1, 4, 1, 2, 1 };
            Assert.That(SlotGeometry.Overlaps(car, box), Is.False);
            Assert.That(SlotGeometry.Clearance(car, box), Is.EqualTo(1.05).Within(1e-9));
            Assert.That(SlotGeometry.Overlaps(car, box, 1.1), Is.True);
            Assert.That(SlotGeometry.Overlaps(SlotGeometry.Footprint(2.5, 0, 0), box), Is.True);
            Assert.That(SlotGeometry.Clearance(SlotGeometry.Footprint(3, 0, 0), box), Is.LessThan(0));
        }
    }

    public class StreamTests
    {
        static SlotGrid Street(int n, double pitch = 5.9)
        {
            var slots = new List<Slot>();
            for (int i = 0; i < n; i++) slots.Add(new Slot($"kerb#{i}", 0, i * pitch, 0, SlotKind.Kerb, "downtown"));
            for (int i = 0; i < n; i++) slots.Add(new Slot($"kerb2#{i}", 9, i * pitch, Math.PI, SlotKind.Kerb, "downtown"));
            return new SlotGrid(slots, 32);
        }

        [Test]
        public void GridFindsWithinRadius()
        {
            var grid = Street(100);
            var found = new List<int>();
            grid.Within(0, 100, 20, found);
            Assert.That(found, Is.EquivalentTo(Enumerable.Range(0, grid.Slots.Count).Where(i =>
                Math.Pow(grid.Slots[i].X, 2) + Math.Pow(grid.Slots[i].Z - 100, 2) <= 400)));
        }

        [TestCase("HIGH")]
        [TestCase("MINIMAL")]
        public void PoolStaysBoundedWalkingTheWholeStreet(string tierName)
        {
            var grid = Street(600);   // 3.5 km of both kerbs, far more than any tier draws
            var stream = new ParkedStream(grid, 5, 3, 8) { Tier = ParkingTier.For(tierName) };
            var tier = stream.Tier;
            var changes = new StreamChanges();
            var views = new HashSet<int>(); var real = new HashSet<int>();
            int maxViews = 0, maxReal = 0, promoted = 0;
            for (double z = -50; z < 3600; z += 1.3)
            {
                stream.Update(4.5, z, true, changes);
                foreach (int s in changes.Demote) Assert.That(real.Remove(s), Is.True, "demoted a car that was not real");
                foreach (int s in changes.Hide) { Assert.That(views.Remove(s), Is.True); Assert.That(real.Contains(s), Is.False); }
                foreach (int s in changes.Show) Assert.That(views.Add(s), Is.True);
                foreach (int s in changes.Promote) { Assert.That(views.Contains(s), Is.True); Assert.That(real.Add(s), Is.True); promoted++; }
                Assert.That(changes.Promote.Count, Is.LessThanOrEqualTo(ParkedStream.PromotePerUpdate));
                Assert.That(views, Is.EquivalentTo(stream.Shown));
                Assert.That(real, Is.EquivalentTo(stream.Real));
                maxViews = Math.Max(maxViews, views.Count); maxReal = Math.Max(maxReal, real.Count);
                foreach (int s in views)
                {
                    var slot = grid.Slots[s];
                    Assert.That(Math.Sqrt(Math.Pow(slot.X - 4.5, 2) + Math.Pow(slot.Z - z, 2)), Is.LessThanOrEqualTo(tier.DrawRadius + ParkedStream.DrawHysteresis + 1e-9));
                }
            }
            Assert.That(maxViews, Is.LessThanOrEqualTo(tier.MaxViews));
            Assert.That(maxViews, Is.GreaterThan(10));
            Assert.That(maxReal, Is.LessThanOrEqualTo(tier.MaxReal));
            Assert.That(promoted, Is.GreaterThan(20));
        }

        [Test]
        public void DrivingPromotesNothingAndAnOccupantNeverChangesInView()
        {
            var grid = Street(60);
            var stream = new ParkedStream(grid, 3, 3, 8);
            var changes = new StreamChanges();
            stream.Update(4.5, 100, false, changes);
            Assert.That(changes.Promote, Is.Empty);
            var before = stream.Shown.ToDictionary(s => s, s => stream.OccupantAt(s).Value.Model);
            stream.Hour = 2;                                   // night: a different fill, but nothing in view changes
            stream.Tier = ParkingTier.Minimal;
            stream.Update(4.5, 100, false, changes);
            foreach (int s in stream.Shown) Assert.That(stream.OccupantAt(s).Value.Model, Is.EqualTo(before[s]));
            Assert.That(changes.Show, Is.Empty);
        }

        [Test]
        public void TakenAndRefusedSlotsStayEmpty()
        {
            var grid = Street(40);
            var refused = new HashSet<int> { 0, 1, 2, 3, 4, 5 };
            var stream = new ParkedStream(grid, 11, 3, 8) { Accept = s => !refused.Contains(s) };
            var changes = new StreamChanges();
            int target = -1;
            for (int i = 0; i < 40 && target < 0; i++)
            {
                stream.Update(1.5, 30, true, changes);
                target = stream.Real.FirstOrDefault(s => true) is int r && stream.Real.Count > 0 ? r : -1;
            }
            Assert.That(target, Is.GreaterThanOrEqualTo(0), "something near is promoted");
            Assert.That(stream.Shown.Any(refused.Contains), Is.False);
            stream.Take(target);
            Assert.That(stream.IsShown(target) || stream.IsReal(target), Is.False);
            for (double z = 30; z < 600; z += 5) stream.Update(1.5, z, true, changes);
            for (double z = 600; z > 0; z -= 5) { stream.Update(1.5, z, true, changes); Assert.That(changes.Show.Contains(target), Is.False); }
            Assert.That(stream.IsTaken(target), Is.True);
        }
    }

    public class AlarmTests
    {
        [Test]
        public void AlarmFlashesHonksAndRunsOut()
        {
            var alarm = new CarAlarm();
            int ended = 0; alarm.Ended += () => ended++;
            alarm.Trip();
            int flips = 0; bool lamps = false; double t = 0;
            while (alarm.Active && t < 60) { alarm.Tick(1 / 60.0, false); t += 1 / 60.0; if (alarm.LampsOn != lamps) { flips++; lamps = alarm.LampsOn; } }
            Assert.That(t, Is.EqualTo(CarAlarm.Seconds).Within(0.05));
            Assert.That(flips, Is.EqualTo((int)(CarAlarm.Seconds / CarAlarm.FlashSeconds)).Within(2));
            Assert.That(alarm.Pulses, Is.EqualTo((int)Math.Ceiling(CarAlarm.Seconds / CarAlarm.HonkSeconds)).Within(1));
            Assert.That(ended, Is.EqualTo(1));
            Assert.That(alarm.LampsOn || alarm.HornOn, Is.False);
        }

        [Test]
        public void DrivenCarGoesQuiet()
        {
            var alarm = new CarAlarm(); alarm.Trip();
            double t = 0;
            while (alarm.Active && t < 30) { alarm.Tick(0.1, true); t += 0.1; }
            Assert.That(t, Is.EqualTo(CarAlarm.DrivenStop).Within(0.15));
        }

        [Test]
        public void BreakInSmashesThenOpens()
        {
            Assert.That(BreakIn.Decide(true), Is.EqualTo(EntryAction.BreakWindow));
            Assert.That(BreakIn.Decide(false), Is.EqualTo(EntryAction.Open));
            var b = new BreakIn(); b.Begin();
            var steps = new List<(double, BreakInStep)>(); double t = 0;
            while (b.Running) { t += 0.05; var s = b.Tick(0.05); if (s != BreakInStep.None) steps.Add((t, s)); }
            Assert.That(steps.Select(s => s.Item2), Is.EqualTo(new[] { BreakInStep.Smash, BreakInStep.Done }));
            Assert.That(steps[0].Item1, Is.EqualTo(BreakIn.SmashAt).Within(0.051));
            Assert.That(steps[1].Item1, Is.EqualTo(BreakIn.Done).Within(0.051));
            var big = new BreakIn(); big.Begin();
            Assert.That(big.Tick(5), Is.EqualTo(BreakInStep.Smash));
            Assert.That(big.Tick(0), Is.EqualTo(BreakInStep.Done));
        }
    }
}
