using System;
using System.IO;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Smashables.Tests
{
    public class SmashablesTests
    {
        static JsonDocument Golden() => JsonDocument.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Goldens/smash.golden.json")));

        static double[] Vec(JsonElement e) => new[] { e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble() };

        [Test]
        public void TheLaunchAndTheCostMatchTheJsKit()
        {
            using var golden = Golden();
            int n = 0;
            foreach (var c in golden.RootElement.GetProperty("cases").EnumerateArray())
            {
                string id = c.GetProperty("id").GetString();
                Assert.That(SmashKinds.TryParse(c.GetProperty("kind").GetString(), out var kind), id);
                double dx = c.GetProperty("dx").GetDouble(), dz = c.GetProperty("dz").GetDouble(), speed = c.GetProperty("speed").GetDouble();
                Assert.That(SmashRules.Breaks(kind, speed), id);
                var launch = SmashRules.LaunchOf(kind, dx, dz, speed, SmashRules.Side(id));
                var v = Vec(c.GetProperty("velocity"));
                var w = Vec(c.GetProperty("spin"));
                Assert.That(new[] { launch.Vx, launch.Vy, launch.Vz }, Is.EqualTo(v).Within(1e-9), id + " velocity");
                Assert.That(new[] { launch.Wx, launch.Wy, launch.Wz }, Is.EqualTo(w).Within(1e-9), id + " spin");
                var spec = SmashKinds.Of(kind);
                Assert.That(spec.PieceMassKg, Is.EqualTo(c.GetProperty("mass").GetDouble()), id + " mass");
                var cost = SmashRules.Cost(kind, speed);
                Assert.That(cost.SpeedLossMps, Is.EqualTo(c.GetProperty("speedLoss").GetDouble()).Within(1e-9), id + " speed loss");
                var dent = c.GetProperty("dent");
                if (dent.ValueKind == JsonValueKind.Null) Assert.That(cost.Crumples, Is.False, id + " no crumple");
                else
                {
                    Assert.That(cost.Crumples, id + " crumples");
                    Assert.That(cost.DentDeltaV, Is.EqualTo(dent.GetDouble()).Within(1e-9), id + " dent");
                    Assert.That(cost.Damage, Is.EqualTo(c.GetProperty("damage").GetDouble()).Within(1e-12), id + " damage");
                }
                var jet = c.GetProperty("jetSeconds");
                if (jet.ValueKind != JsonValueKind.Null) Assert.That(SmashRules.JetSeconds(id), Is.EqualTo(jet.GetDouble()).Within(1e-9), id + " jet");
                n++;
            }
            Assert.That(n, Is.EqualTo(64));
        }

        [Test]
        public void TheHashIsTheJsFnv1a()
        {
            using var golden = Golden();
            foreach (var h in golden.RootElement.GetProperty("hashes").EnumerateArray())
                Assert.That(SmashRules.Hash(h.GetProperty("text").GetString()), Is.EqualTo(h.GetProperty("hash").GetUInt32()), h.GetProperty("text").GetString());
        }

        [Test]
        public void EachKindBreaksAtItsOwnSpeed()
        {
            Assert.That(SmashRules.Breaks(SmashKind.Lamp, 4.9), Is.False, "a lamp holds a slow bump");
            Assert.That(SmashRules.Breaks(SmashKind.Lamp, 5), Is.True);
            Assert.That(SmashRules.Breaks(SmashKind.Hydrant, 4.4), Is.False);
            Assert.That(SmashRules.Breaks(SmashKind.Hydrant, 4.5), Is.True);
            Assert.That(SmashRules.Breaks(SmashKind.Bin, 0.8), Is.True, "a bin goes over at a walking pace");
            Assert.That(SmashRules.Breaks(SmashKind.Bench, 1.4), Is.False);
            Assert.That(SmashRules.Breaks(SmashKind.Sign, 2.5), Is.True);
            foreach (var solid in new[] { SmashKind.Bollard, SmashKind.SignalPole })
            {
                Assert.That(SmashRules.Breaks(solid, 80), Is.False, solid + " never breaks");
                Assert.That(SmashRules.Cost(solid, 30).SpeedLossMps, Is.Zero, solid + ": the physics crash pays, not the rules");
                Assert.That(SmashKinds.Of(solid).Solid);
            }
            Assert.That(SmashRules.PersonBreaks(SmashKind.Bin, 1.2), Is.True, "a running person knocks a bin over");
            Assert.That(SmashRules.PersonBreaks(SmashKind.Lamp, 9), Is.False);
        }

        [Test]
        public void TheCarPaysMoreForHeavierPropsAndNeverTooMuch()
        {
            var bin = SmashRules.Cost(SmashKind.Bin, 15);
            var lamp = SmashRules.Cost(SmashKind.Lamp, 15);
            Assert.That(lamp.SpeedLossMps, Is.GreaterThan(bin.SpeedLossMps));
            Assert.That(lamp.Damage, Is.GreaterThan(0));
            Assert.That(bin.Damage, Is.Zero, "a bin never harms the car");
            var fast = SmashRules.Cost(SmashKind.Lamp, 60);
            Assert.That(fast.SpeedLossMps, Is.EqualTo(SmashRules.MaxSpeedLoss));
            Assert.That(fast.Damage, Is.EqualTo(SmashRules.MaxDamage));
            Assert.That(SmashRules.Cost(SmashKind.Lamp, 0.3).SpeedLossMps, Is.Zero, "pushed over at a crawl: nothing to pay");
        }

        [Test]
        public void ASnappedPostFallsAwayFromTheCar([Values(0.0, 0.7, 2.1, -2.6)] double heading)
        {
            double dx = Math.Sin(heading), dz = Math.Cos(heading);
            var l = SmashRules.LaunchOf(SmashKind.Lamp, dx, dz, 14, 0.2);
            // the top of the pole (0, h, 0) moves with spin x r: along the travel
            double h = SmashKinds.Of(SmashKind.Lamp).PieceHeight;
            double tx = l.Wy * 0 - l.Wz * h, tz = l.Wx * h - l.Wy * 0;
            Assert.That(tx * dx + tz * dz, Is.GreaterThan(0));
            Assert.That(l.Vx * dx + l.Vz * dz, Is.GreaterThan(0), "its middle moves on with the car");
        }

        [Test]
        public void AHydrantSpraysForTwentyToThirtySecondsTheSameEveryRun()
        {
            for (int i = 0; i < 50; i++)
            {
                double s = SmashRules.JetSeconds("hydrant-" + i);
                Assert.That(s, Is.InRange(20.0, 30.0));
                Assert.That(SmashRules.JetSeconds("hydrant-" + i), Is.EqualTo(s));
            }
        }

        [Test]
        public void ApproachCountsAGrazeAtHalfTheSpeed()
        {
            Assert.That(SmashRules.Approach(0, 5, 0, 10), Is.EqualTo(10).Within(1e-12), "head on");
            Assert.That(SmashRules.Approach(5, 0, 0, 10), Is.EqualTo(5).Within(1e-12), "a graze");
            Assert.That(SmashRules.Approach(0, -5, 0, 10), Is.EqualTo(5).Within(1e-12), "behind still counts half");
        }

        [Test]
        public void TheSweptBoxReachesAPropOneStepAhead()
        {
            var car = new CarBox(0, 0, 0, 1, 0.9, 2.2);
            // a lamp 3 m ahead of the bumper: out of reach standing, in reach of a 20 m/s sweep over 0.2 s
            Assert.That(SweptFootprint.Touches(car, SmashKind.Lamp, 0, 5.2, 1, 0), Is.False);
            var swept = car.Swept(0, 20, 0.2, SmashRules.Pad);
            Assert.That(SweptFootprint.Touches(swept, SmashKind.Lamp, 0, 5.2, 1, 0), Is.True);
            Assert.That(SweptFootprint.Touches(swept, SmashKind.Lamp, 0, 7, 1, 0), Is.False, "beyond the step");
            Assert.That(SweptFootprint.Touches(swept, SmashKind.Lamp, 1.2, 3, 1, 0), Is.False, "beside the car's path");
            // turned: a car heading +x
            var east = new CarBox(10, 10, 1, 0, 0.9, 2.2);
            Assert.That(SweptFootprint.Touches(east, SmashKind.Bin, 12.4, 10, 1, 0), Is.True);
            Assert.That(SweptFootprint.Touches(east, SmashKind.Bin, 10, 11.4, 1, 0), Is.False);
        }

        [Test]
        public void ABenchIsLongAlongItsYaw()
        {
            var car = new CarBox(0, 0, 0, 1, 0.9, 2.2);
            // a bench along x whose end reaches into the car's path, its middle 1.2 m off to the side
            Assert.That(SweptFootprint.Touches(car, SmashKind.Bench, 1.5, 2.4, 1, 0), Is.True);
            // the same bench turned along z: out of reach
            Assert.That(SweptFootprint.Touches(car, SmashKind.Bench, 1.5, 2.4, 0, 1), Is.False);
        }

        [Test]
        public void TheTiersShrinkTowardMinimalButMinimalStillSmashes()
        {
            var tiers = new[] { SmashTier.Minimal, SmashTier.Low, SmashTier.Medium, SmashTier.High };
            for (int i = 1; i < tiers.Length; i++)
            {
                Assert.That(tiers[i].LiveDebris, Is.GreaterThan(tiers[i - 1].LiveDebris));
                Assert.That(tiers[i].Pieces, Is.GreaterThan(tiers[i - 1].Pieces));
                Assert.That(tiers[i].JetParticles, Is.GreaterThan(tiers[i - 1].JetParticles));
                Assert.That(tiers[i].ArmMetres, Is.GreaterThanOrEqualTo(tiers[i - 1].ArmMetres));
            }
            foreach (var t in tiers)
            {
                Assert.That(t.Pieces, Is.GreaterThanOrEqualTo(t.LiveDebris));
                Assert.That(t.LiveDebris, Is.GreaterThan(0), t.Name + " keeps a loose piece");
                Assert.That(t.Jets, Is.GreaterThan(0), t.Name + " keeps a hydrant spray");
            }
            Assert.That(SmashTier.Of("nonsense"), Is.SameAs(SmashTier.Medium));
            Assert.That(SmashTier.Of("MINIMAL").LiveDebris, Is.EqualTo(3));
        }

        [Test]
        public void APropResetsOnlyFarUnseenAndNotAtOnce()
        {
            Assert.That(SmashReset.Due(30, 5, 80), Is.True);
            Assert.That(SmashReset.Due(30, 5, 40), Is.False, "near the camera");
            Assert.That(SmashReset.Due(30, 1, 80), Is.False, "seen a moment ago");
            Assert.That(SmashReset.Due(3, 5, 80), Is.False, "just smashed");
        }

        [Test]
        public void ALoosePieceSettlesWhenStillOrOld()
        {
            double still = 0;
            for (int i = 0; i < 3; i++) still = SmashRules.StillFor(still, 0.05, 0.1, 0.25);
            Assert.That(SmashRules.Settled(still, 2), Is.True);
            Assert.That(SmashRules.StillFor(still, 2, 0.1, 0.25), Is.Zero, "moving again");
            Assert.That(SmashRules.Settled(0, 14), Is.True, "put to rest after 14 s whatever it does");
            Assert.That(SmashRules.Settled(0.25, 3), Is.False);
        }

        [Test]
        public void TheLedgerRestsTheOldestLiveAndRecyclesTheOldestUnseen()
        {
            var ledger = new DebrisLedger(4, 2);
            var a = ledger.Take(0); var b = ledger.Take(1);
            Assert.That((a.Slot, a.Rest, a.Recycle), Is.EqualTo((0, -1, -1)));
            Assert.That((b.Slot, b.Rest, b.Recycle), Is.EqualTo((1, -1, -1)));
            var c = ledger.Take(2);
            Assert.That(c.Rest, Is.EqualTo(0), "the live cap rests the oldest live piece");
            Assert.That(ledger.Count(PieceState.Live), Is.EqualTo(2));
            ledger.Take(3);
            Assert.That(ledger.Count(PieceState.Free), Is.Zero);
            // the pool is full: slot 0 (oldest at rest) is in sight, slot 1 is not
            var e = ledger.Take(4, slot => slot == 0);
            Assert.That(e.Recycle, Is.EqualTo(1), "the oldest piece at rest nobody sees is taken back");
            Assert.That(e.Slot, Is.EqualTo(1));
            Assert.That(ledger.Count(PieceState.Live), Is.EqualTo(2));
            ledger.Free(2);
            Assert.That(ledger.Take(5).Slot, Is.EqualTo(2), "a freed slot is used before anything is taken back");
        }

        [Test]
        public void TheLedgerShrinksForALowerTier()
        {
            var ledger = new DebrisLedger(SmashTier.High);
            for (int i = 0; i < 10; i++) ledger.Take(i);
            int[] dropped = ledger.Resize(SmashTier.Minimal.Pieces, SmashTier.Minimal.LiveDebris, out int[] rested);
            Assert.That(dropped, Is.EquivalentTo(new[] { 6, 7, 8, 9 }));
            Assert.That(ledger.Pieces, Is.EqualTo(6));
            Assert.That(ledger.Count(PieceState.Live), Is.LessThanOrEqualTo(3));
            Assert.That(rested, Is.Not.Empty);
            var none = new DebrisLedger(0, 0);
            Assert.That(none.Take(0).Slot, Is.EqualTo(-1));
        }

        [Test]
        public void KindsParseByTheBrowserNames()
        {
            foreach (var name in new[] { "lamp", "hydrant", "bin", "bench", "sign", "bollard", "signal" })
            {
                Assert.That(SmashKinds.TryParse(name, out var kind), name);
                Assert.That(SmashKinds.Name(kind), Is.EqualTo(name));
            }
            Assert.That(SmashKinds.TryParse("signal-pole", out var pole) && pole == SmashKind.SignalPole);
            Assert.That(SmashKinds.TryParse("tree", out _), Is.False);
            Assert.That(SmashKinds.Count, Is.EqualTo(Enum.GetValues(typeof(SmashKind)).Length));
        }

        [Test]
        public void ARiderTakesAJoltByTheMassOfWhatTheyHit()
        {
            double lamp = SmashRules.RiderJolt(SmashKind.Lamp, 7, 95);
            Assert.That(lamp, Is.EqualTo(7 * 150.0 / 245).Within(1e-9));
            Assert.That(lamp, Is.GreaterThan(4), "a bicycle into a lamp at 7 m/s throws the rider");
            double bin = SmashRules.RiderJolt(SmashKind.Bin, 8, 95);
            Assert.That(bin, Is.EqualTo(8 * 16.0 / 111).Within(1e-9));
            Assert.That(bin, Is.LessThan(4), "a bin only shoves the bike");
            Assert.That(SmashRules.RiderJolt(SmashKind.SignalPole, 10, 95), Is.Zero, "a solid pole stops the bike with its collider");
            Assert.That(SmashRules.RiderJolt(SmashKind.Lamp, 0.3, 95), Is.Zero);
        }

        [Test]
        public void AFallenPieceBumpsTheCarLightly()
        {
            var b = SmashRules.BumpOf(150, 10, 1300);
            Assert.That(b.Any);
            Assert.That(b.JoltMps, Is.EqualTo(10 * 150.0 / 1450).Within(1e-9));
            Assert.That(b.Cost.SpeedLossMps, Is.EqualTo(b.JoltMps).Within(1e-9));
            Assert.That(b.Cost.Damage, Is.GreaterThan(0).And.LessThanOrEqualTo(SmashRules.MaxBumpDamage));
            Assert.That(b.PieceMps, Is.GreaterThan(0).And.LessThanOrEqualTo(12));
            var fast = SmashRules.BumpOf(150, 40, 1300);
            Assert.That(fast.Cost.SpeedLossMps, Is.LessThanOrEqualTo(SmashRules.MaxBumpLoss));
            Assert.That(fast.Cost.Damage, Is.LessThanOrEqualTo(SmashRules.MaxBumpDamage));
            Assert.That(SmashRules.BumpOf(16, 10, 1300).Cost.Damage, Is.LessThan(b.Cost.Damage), "a bin hurts less than a lamp pole");
            Assert.That(SmashRules.BumpOf(150, 0.5, 1300).Any, Is.False, "a creep does nothing");
            Assert.That(SmashRules.BumpOf(0, 10, 1300).Any, Is.False);
        }

        [Test]
        public void ARestingPieceWakesAndRestsTheOldestLiveOne()
        {
            var ledger = new DebrisLedger(4, 2);
            ledger.Take(0); ledger.Take(1); ledger.Take(2);
            Assert.That(ledger.Count(PieceState.Live), Is.EqualTo(2));
            int resting = -1;
            for (int i = 0; i < 4; i++) if (ledger.State(i) == PieceState.Resting) resting = i;
            Assert.That(resting, Is.GreaterThanOrEqualTo(0));
            Assert.That(ledger.Wake(resting, 5, out int rest));
            Assert.That(ledger.State(resting), Is.EqualTo(PieceState.Live));
            Assert.That(rest, Is.GreaterThanOrEqualTo(0).And.Not.EqualTo(resting));
            Assert.That(ledger.State(rest), Is.EqualTo(PieceState.Resting));
            Assert.That(ledger.Count(PieceState.Live), Is.EqualTo(2));
            Assert.That(ledger.Wake(resting, 6, out _), Is.False, "a live piece does not wake again");
            Assert.That(ledger.Wake(3, 6, out _), Is.False, "a free slot does not wake");
            Assert.That(ledger.Wake(-1, 6, out _), Is.False);
        }
    }
}
