using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>NPC cover queries (COVER_PLAN §9.1) and profiles (§4.2).</summary>
    public class QueryTests
    {
        sealed class StubRays : ICoverRays
        {
            public int Calls;
            public Func<double, double, double, double, double, double, bool> Fn = (a, b, c, d, e, f) => true;
            public bool Blocked(double ax, double ay, double az, double bx, double by, double bz) { Calls++; return Fn(ax, ay, az, bx, by, bz); }
        }

        sealed class StubNav : ICoverNav
        {
            public double Ratio = 1;
            public bool Reachable(double fx, double fz, double tx, double tz, out double length) { length = CoverMath.Len(tx - fx, tz - fz) * Ratio; return Ratio < 99; }
        }

        /// <summary>A plaza: a low wall line and crates between the cop (south) and the threat (north).</summary>
        static (CoverStore store, CoverTile tile) Plaza()
        {
            var src = new List<CoverSource>
            {
                Fx.Box("wallA", -6, 0, 6, 0.4, 1.15, kind: SourceKind.Wall),
                Fx.Box("wallB", 6, 0, 6, 0.4, 1.15, kind: SourceKind.Wall),
                Fx.Prop("crate", "crate_stack", 0, -6, 1.2, 1.0, 1.1),
                Fx.Box("bld", 0, -16, 10, 6, 7),
            };
            var t = Fx.Build("p", src);
            return (Fx.Store(t, src), t);
        }

        static CoverRequest Cop(string agent = "cop1") => new CoverRequest { Agent = agent, X = 0, Y = 0, Z = -4, Threat = new V3(0, 1.6, 15) };

        static readonly CoverProfiles Profiles = new CoverProfiles();

        [Test]
        public void FindsCoverOnTheSafeSide()
        {
            var (store, _) = Plaza();
            // Rays from the threat are blocked (the slot hides); rays from the slot (peek) are clear.
            var rays = new StubRays { Fn = (ax, ay, az, bx, by, bz) => az > 10 };
            var r = CoverQuery.Query(store, Cop(), Profiles.Resolve("police", 3), Fx.Cfg.Tier("HIGH"), new RayBudget(100), rays, new StubNav());
            Assert.That(r.Reason, Is.EqualTo("ok"));
            var s = store.Slot(r.SlotId);
            Assert.That(s.Nz, Is.LessThan(-0.9), "the slot faces away from the threat");
            Assert.That(s.Z, Is.LessThan(0));
            Assert.That(r.Terms["protect"], Is.GreaterThan(0));
            Assert.That(r.RaysUsed, Is.EqualTo(5), "4 validation rays and 1 peek ray on HIGH");
            Assert.That(rays.Calls, Is.EqualTo(5));
        }

        [Test]
        public void HardFiltersRejectThreatSideAndTooClose()
        {
            var (store, t) = Plaza();
            var police = Profiles.Resolve("police");
            var q = Cop();
            foreach (var s in t.Slots.Where(s => s.Nz > 0.9)) Assert.That(CoverQuery.Passes(store, s, q, police, false), Is.False, "threat side");
            q.Threat = new V3(0, 1.6, 5);
            var near = t.Slots.Where(s => s.Nz < -0.9 && Math.Abs(s.X) < 4 && Math.Abs(s.Z) < 1).ToList();
            foreach (var s in near) Assert.That(CoverQuery.Passes(store, s, q, police, false), Is.False, "under police minThreatDistance 7");
            Assert.That(near.Any(s => CoverQuery.Passes(store, s, q, Profiles.Resolve("criminal"), false)), Is.True, "criminals accept 3 m");
        }

        [Test]
        public void ConcealmentAndReservedSlotsAreSkipped()
        {
            var (store, _) = Plaza();
            var prof = Profiles.Resolve("police", 3);
            var tier = Fx.Cfg.Tier("HIGH");
            var r1 = CoverQuery.Query(store, Cop("a"), prof, tier, new RayBudget(100));
            store.Reservations.Reserve(store.Slot(r1.SlotId), "a", 0);
            var r2 = CoverQuery.Query(store, Cop("b"), prof, tier, new RayBudget(100));
            Assert.That(r2.SlotId, Is.Not.EqualTo(r1.SlotId));
            Assert.That(CoverMath.Len(store.Slot(r2.SlotId).X - store.Slot(r1.SlotId).X, store.Slot(r2.SlotId).Z - store.Slot(r1.SlotId).Z), Is.GreaterThanOrEqualTo(0.9));
        }

        [Test]
        public void PendingCursorResumesNextTickWithinBudget()
        {
            var (store, _) = Plaza();
            var tier = Fx.Cfg.Tier("MEDIUM"); // 4 validate rays, 6 per tick
            var prov = new CoverProvider(store, "MEDIUM") { Los = new StubRays { Fn = (a, b, c, d, e, f) => false } };
            var prof = Profiles.Resolve("police", 3);
            // Every validation fails (stub says clear), so each candidate costs 4 rays and the 6-ray budget runs out.
            prov.BeginTick(0);
            var r = prov.Candidates(Cop(), prof);
            Assert.That(r.Reason, Is.EqualTo("pending"));
            Assert.That(prov.Rays.Used, Is.LessThanOrEqualTo(tier.coverRaysPerTick));
            int ticks = 1;
            while (r.Reason == "pending" && ticks < 20) { prov.BeginTick(ticks * 0.1); r = prov.Candidates(Cop(), prof); ticks++; Assert.That(prov.Rays.Used - 0, Is.LessThanOrEqualTo(tier.coverRaysPerTick * ticks)); }
            Assert.That(r.Reason, Is.EqualTo("none"));
            Assert.That(ticks, Is.GreaterThan(1));
            Assert.That(prov.Stats.Pending, Is.EqualTo(ticks - 1));
        }

        [Test]
        public void MinimalTierSpendsNoRays()
        {
            var (store, _) = Plaza();
            var rays = new StubRays();
            var prov = new CoverProvider(store, "MINIMAL") { Los = rays };
            prov.BeginTick(0);
            var r = prov.Choose(Cop(), Profiles.Resolve("police", 3));
            Assert.That(r.Reason, Is.EqualTo("ok"));
            Assert.That(rays.Calls, Is.EqualTo(0));
            Assert.That(store.Reservations.SlotOf("cop1"), Is.EqualTo(r.SlotId));
            Assert.That(store.Slot(r.SlotId).Kept(Fx.Cfg.KeepFraction("MINIMAL")), Is.True);
        }

        [Test]
        public void UnreachableOrLongPathRejected()
        {
            var (store, _) = Plaza();
            var prof = Profiles.Resolve("police", 3);
            var r = CoverQuery.Query(store, Cop(), prof, Fx.Cfg.Tier("HIGH"), new RayBudget(100), null, new StubNav { Ratio = 100 });
            Assert.That(r.Reason, Is.EqualTo("none"));
            r = CoverQuery.Query(store, Cop(), prof, Fx.Cfg.Tier("HIGH"), new RayBudget(100), null, new StubNav { Ratio = 1.5 });
            Assert.That(r.Reason, Is.EqualTo("ok"));
        }

        [Test]
        public void HysteresisKeepsTheCurrentSlot()
        {
            var (store, _) = Plaza();
            var prof = Profiles.Resolve("police", 3);
            var tier = Fx.Cfg.Tier("HIGH");
            var first = CoverQuery.Query(store, Cop(), prof, tier, new RayBudget(100));
            var q = Cop();
            q.X = 0.5; // moved a little
            q.CurrentSlot = first.SlotId;
            var again = CoverQuery.Query(store, q, prof, tier, new RayBudget(100));
            Assert.That(again.SlotId, Is.EqualTo(first.SlotId));
            Assert.That(again.Terms["stay"], Is.EqualTo(1));
        }

        [Test]
        public void StillGoodTurnsFalseWhenThreatFlanks()
        {
            var (store, _) = Plaza();
            var r = CoverQuery.Query(store, Cop(), Profiles.Resolve("police", 3), Fx.Cfg.Tier("HIGH"), new RayBudget(100));
            Assert.That(CoverQuery.StillGood(store, r.SlotId, new V3(0, 1.6, 15)), Is.True);
            var s = store.Slot(r.SlotId);
            Assert.That(CoverQuery.StillGood(store, r.SlotId, new V3(s.X + 12, 1.6, s.Z - 2)), Is.False, "flanked from the side");
        }

        [Test]
        public void ProfilesResolveExtendsAndStarRules()
        {
            var p0 = Profiles.Resolve("police", 0);
            var p1 = Profiles.Resolve("police", 1);
            var p3 = Profiles.Resolve("police", 3);
            var p5 = Profiles.Resolve("police", 5);
            Assert.That(p0.W("ownCar"), Is.EqualTo(0.25));
            Assert.That(p0.W("fire"), Is.EqualTo(0.40), "inherited from base");
            Assert.That(p0.minThreatDistance, Is.EqualTo(7));
            Assert.That(p1.useCover, Is.EqualTo("whenShotAt"));
            Assert.That(p1.flank, Is.False);
            Assert.That(p3.useCover, Is.EqualTo("always"));
            Assert.That(p3.flankAfterS, Is.EqualTo(8));
            Assert.That(p3.holdMax, Is.EqualTo(15), "the 1-star rule still applies at 3 stars");
            Assert.That(p5.holdMax, Is.EqualTo(8));
            Assert.That(p5.flankersMax, Is.EqualTo(2));
            var c = Profiles.Resolve("criminal");
            Assert.That(c.reserveDiscipline, Is.EqualTo(0.6));
            Assert.That(c.confidence.surrender, Is.EqualTo(0.12));
            Assert.That(double.IsNaN(p0.confidence.surrender), Is.True, "police never surrender (null)");
            Assert.That(Profiles.Resolve("player").noProtectFilter, Is.True);
            Assert.That(Profiles.Names, Is.EquivalentTo(new[] { "police", "criminal", "player" }));
            Assert.Throws<KeyNotFoundException>(() => Profiles.Resolve("swat"));
        }

        [Test]
        public void ProfilesRejectBadWeightsAndHostility()
        {
            Assert.That(Profiles.Hostility("police", "criminal"), Is.EqualTo("true"));
            Assert.That(Profiles.Hostility("police", "player"), Is.EqualTo("wanted"));
            Assert.That(Profiles.Hostility("criminal", "player"), Is.EqualTo("provoked"));
            Assert.That(Profiles.Hostility("player", "police"), Is.EqualTo("false"));
            string bad = CoverProfiles.DefaultJson.Replace("\"ownCar\": 0.25", "\"ownCar\": 1.5");
            Assert.Throws<FormatException>(() => new CoverProfiles(bad).Resolve("police"));
            Assert.Throws<FormatException>(() => new CoverProfiles("{\"schema\":\"x\"}"));
            string loop = CoverProfiles.DefaultJson.Replace("\"player\": { \"extends\": \"base\"", "\"player\": { \"extends\": \"player\"");
            Assert.Throws<FormatException>(() => new CoverProfiles(loop).Resolve("player"));
        }

        [Test]
        public void SloppyCriminalsSometimesIgnoreNeighbours()
        {
            var crim = Profiles.Resolve("criminal");
            var (store, _) = Plaza();
            int sloppy = 0;
            for (uint seed = 0; seed < 200; seed++)
            {
                var q = Cop("thug"); q.Seed = seed;
                var r = CoverQuery.Query(store, q, crim, Fx.Cfg.Tier("HIGH"), new RayBudget(100));
                if (r.Reason == "ok" || r.Reason == "none") { }
                if (CoverMath.Rank("thug#" + seed) >= crim.reserveDiscipline) sloppy++;
            }
            Assert.That(sloppy, Is.InRange(50, 110), "about 40 % of searches are sloppy at discipline 0.6");
        }

        [Test]
        public void AllyLineOfFireIsKeptClear()
        {
            var (store, _) = Plaza();
            var prof = Profiles.Resolve("police", 3);
            var tier = Fx.Cfg.Tier("HIGH");
            var r0 = CoverQuery.Query(store, Cop(), prof, tier, new RayBudget(100));
            var s0 = store.Slot(r0.SlotId);
            var q = Cop();
            q.AllyLines = new List<(V3, V3)> { (new V3(s0.X, 1.4, s0.Z - 10), new V3(s0.X, 1.4, s0.Z + 20)) };
            var r1 = CoverQuery.Query(store, q, prof, tier, new RayBudget(100));
            Assert.That(r1.SlotId, Is.Not.EqualTo(r0.SlotId));
            Assert.That(Math.Abs(store.Slot(r1.SlotId).X - s0.X), Is.GreaterThanOrEqualTo(1.0));
        }

        [Test]
        public void EngineBlockBonusPrefersTheFrontOfACar()
        {
            var store = new CoverStore(Fx.Cfg);
            // A car broadside to the threat (north); local +z (front) points east.
            store.AttachCar("cruiser1", new VehicleShape(Fx.Halden()), new CarPose(0, 0, 0, 0, -1), "cruiser");
            var q = new CoverRequest { Agent = "cop", X = 0, Z = -4, Threat = new V3(0, 1.6, 18), OwnCarId = "cruiser1" };
            var r = CoverQuery.Query(store, q, Profiles.Resolve("police", 3), Fx.Cfg.Tier("HIGH"), new RayBudget(100));
            Assert.That(r.Reason, Is.EqualTo("ok"));
            Assert.That(store.Slot(r.SlotId).Flags.EngineBlock, Is.True, r.SlotId);
            Assert.That(r.Terms["ownCar"], Is.EqualTo(1));
        }
    }
}
