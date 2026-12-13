using System.Collections.Generic;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class CrashTrackerTests
    {
        static CrashContact Wall(double speed, double impulse, bool continuation = false) => new CrashContact
        {
            Point = new Vec3(0, 0.6, 2.2), Normal = new Vec3(0, 0, 1), Speed = speed, Impulse = impulse, Continuation = continuation,
        };

        [Test]
        public void GentleNewTouchIsIgnored()
        {
            var t = new CrashTracker();
            t.Report(Wall(1.5, 500), 1000);
            Assert.That(t.EndTick(0, 1000, DynamicsTuning.Aster()), Is.Empty);
            Assert.That(t.Impacts, Is.Zero);
        }

        [Test]
        public void DeltaVAddsOverTheFirstFourTicksOnly()
        {
            var tuning = DynamicsTuning.Aster();
            var t = new CrashTracker();
            var events = new List<CrumpleEvent>();
            for (long tick = 0; tick < 6; tick++)
            {
                t.Report(Wall(13.4, 3000, continuation: tick > 0), 1500);
                events.AddRange(t.EndTick(tick, 1500, tuning));
            }
            Assert.That(t.Impacts, Is.EqualTo(1));
            // 4 ticks x 3000 N s / 1500 kg
            Assert.That(t.PeakDeltaV, Is.EqualTo(8).Within(1e-12));
            Assert.That(events.FindAll(e => e.Crumple).Count, Is.EqualTo(4));
            Assert.That(events[0].Onset, Is.True);
            Assert.That(events[0].DeltaV, Is.EqualTo(2).Within(1e-12));
        }

        [Test]
        public void OnsetIsReportedEvenWhenItsFirstTickNeitherCrumplesNorDamages()
        {
            // a fast contact whose first tick carries almost no impulse (PhysX made it inside the contact offset): the onset still
            // carries the closing speed, and the crumple follows on the next tick
            var tuning = DynamicsTuning.Aster();
            var t = new CrashTracker();
            t.Report(Wall(12.8, 1e-3), 1500);
            List<CrumpleEvent> first = t.EndTick(0, 1500, tuning);
            Assert.That(first.Count, Is.EqualTo(1));
            Assert.That(first[0].Onset, Is.True);
            Assert.That(first[0].Crumple, Is.False);
            Assert.That(first[0].Damage, Is.Zero);
            Assert.That(first[0].Speed, Is.EqualTo(12.8));
            t.Report(Wall(12.8, 6000, continuation: true), 1500);
            List<CrumpleEvent> second = t.EndTick(1, 1500, tuning);
            Assert.That(second.Count, Is.EqualTo(1));
            Assert.That(second[0].Onset, Is.False);
            Assert.That(second[0].Crumple, Is.True);
            Assert.That(t.Impacts, Is.EqualTo(1));
        }

        [Test]
        public void QuietContinuingTicksReportNothing()
        {
            var tuning = DynamicsTuning.Aster();
            var t = new CrashTracker();
            t.Report(Wall(12.8, 6000), 1500);
            Assert.That(t.EndTick(0, 1500, tuning).Count, Is.EqualTo(1));
            t.Report(Wall(0.5, 0, continuation: true), 1500);
            Assert.That(t.EndTick(1, 1500, tuning), Is.Empty);
        }

        [Test]
        public void AStaticWallBoundsTheCrashToItsClosingSpeedSoItCrumplesOnce()
        {
            // physics-jolt.js maxDeltaV: the estimate stops the car on the first tick; the solver needs two more ticks, whose
            // estimates would add again, but the crash never takes more than the speed it hit at, and the 0.32 m/s that is left
            // is under the step that crumples again
            var tuning = DynamicsTuning.Aster();
            var t = new CrashTracker();
            var events = new List<CrumpleEvent>();
            double[] impulses = { 12.5 * 1500, 7.1 * 1500, 1.3 * 1500, 0.2 * 1500 };
            for (int tick = 0; tick < impulses.Length; tick++)
            {
                var contact = Wall(tick == 0 ? 12.82 : 7.3, impulses[tick], continuation: tick > 0);
                contact.MaxDeltaV = 12.82;
                t.Report(contact, 1500);
                events.AddRange(t.EndTick(tick, 1500, tuning));
            }
            Assert.That(events.FindAll(e => e.Crumple).Count, Is.EqualTo(1));
            Assert.That(events[0].Crumple, Is.True);
            Assert.That(events[0].DeltaV, Is.EqualTo(12.5).Within(1e-12));
            Assert.That(t.PeakDeltaV, Is.EqualTo(12.82).Within(1e-12));
            // the bound comes from the contact that started the crash; later ones do not move it
            Assert.That(events[events.Count - 1].DeltaV, Is.EqualTo(12.82).Within(1e-12));
        }

        [Test]
        public void ContinuationWithoutACrashStartsNothing()
        {
            var t = new CrashTracker();
            t.Report(Wall(5, 3000, continuation: true), 1500);
            Assert.That(t.EndTick(0, 1500, DynamicsTuning.Aster()), Is.Empty);
        }

        [Test]
        public void ChassisInertiaIsPositiveAndSymmetric()
        {
            DynamicsTuning tuning = Golden.Tuning("mote_hatch");
            var I = ChassisShape.Inertia(tuning, tuning.MassKg);
            Assert.That(I.xy, Is.EqualTo(0));
            Assert.That(I.xz, Is.EqualTo(0));
            var p = ChassisShape.Principal(tuning, tuning.MassKg);
            Assert.That(p.x, Is.GreaterThan(0));
            Assert.That(p.y, Is.GreaterThan(0));
            Assert.That(p.z, Is.GreaterThan(0));
            // the trace is invariant under the turn
            Assert.That(p.x + p.y + p.z, Is.EqualTo(I.xx + I.yy + I.zz).Within(1e-9));
            Assert.That(ChassisShape.Boxes(tuning).Length, Is.EqualTo(2));
        }
    }
}
