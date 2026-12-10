using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>Cover-point generation from boxes, walls and props (COVER_PLAN §5), on the hand-built fixtures.</summary>
    public class GeneratorTests
    {
        static Rail RailFacing(CoverTile t, double nx, double nz) => t.Rails.Single(r => Math.Abs(r.Nx - nx) < 1e-6 && Math.Abs(r.Nz - nz) < 1e-6);

        [Test]
        public void BuildingCornerGivesFourHighRailsWithConvexEnds()
        {
            var t = Fx.Build("t", Fx.Corner());
            Assert.That(t.Rails.Count, Is.EqualTo(4));
            foreach (var r in t.Rails)
            {
                Assert.That(r.Cls, Is.EqualTo(RailClass.High));
                Assert.That(r.EndA, Is.EqualTo(EndKind.Convex));
                Assert.That(r.EndB, Is.EqualTo(EndKind.Convex));
                Assert.That(r.Length, Is.EqualTo(10).Within(0.002));
            }
            var east = RailFacing(t, 1, 0);
            Assert.That(east.Ax, Is.EqualTo(5.42).Within(1e-9), "stand line 0.42 m off the wall");
            Assert.That(east.Tx * -east.Nz + east.Tz * east.Nx, Is.EqualTo(1).Within(1e-9), "tangent is (-nz, nx)");
        }

        [Test]
        public void HighWallSlotsAtEndsAndEvery4m()
        {
            var t = Fx.Build("t", Fx.Corner());
            var east = t.Slots.Where(s => s.RailId == RailFacing(t, 1, 0).Id).OrderBy(s => s.Z).ToList();
            Assert.That(east.Select(s => s.Z), Is.EqualTo(new[] { -4.7, 0, 4.7 }).Within(1e-9));
            Assert.That(east[0].Flags.Corner && east[2].Flags.Corner && !east[1].Flags.Corner, Is.True);
            Assert.That(east.All(s => s.HidePosture == "high-hide"), Is.True);
            Assert.That(east[1].Shoot, Is.EqualTo(0), "no peek from the middle of a tall wall");
            Assert.That(east[0].Shoot, Is.Not.EqualTo(0), "corner slots can lean out");
            Assert.That(east[0].HasPeekA || east[0].HasPeekB, Is.True);
        }

        [Test]
        public void ProtectMaskPointsAwayFromTheWall()
        {
            var t = Fx.Build("t", Fx.Corner());
            var mid = t.Slots.Single(s => s.RailId == RailFacing(t, 1, 0).Id && Math.Abs(s.Z) < 1e-9);
            // Behind the east wall (threats to the west, -x) is protected; in front (+x) is not.
            Assert.That(mid.ProtectLevel & (1 << CoverMath.Sector(-1, 0)), Is.Not.EqualTo(0));
            Assert.That(mid.ProtectLevel & (1 << CoverMath.Sector(1, 0)), Is.EqualTo(0));
            Assert.That(mid.ProtectLevel & (1 << CoverMath.Sector(0, 1)), Is.EqualTo(0), "along the wall is open");
        }

        [Test]
        public void PartyWallFacesAreDropped()
        {
            var t = Fx.Build("t", Fx.PartyWall());
            Assert.That(t.Rails.Count, Is.EqualTo(4), "outer faces only; the shared x = 0 faces are clipped away");
            Assert.That(t.Rails.Any(r => Math.Abs(r.Ax) < 0.5 && Math.Abs(r.Bx) < 0.5), Is.False);
            var north = RailFacing(t, 0, 1);
            Assert.That(north.Length, Is.EqualTo(16).Within(0.002), "coplanar faces of both buildings merge into one rail");
            Assert.That(north.Lip, Is.EqualTo(6).Within(1e-9), "the merged lip is the lower top");
        }

        [Test]
        public void ThinPanelsMergeIntoOneLowRail()
        {
            var t = Fx.Build("t", Fx.Panels());
            Assert.That(t.Rails.Count, Is.EqualTo(2));
            foreach (var r in t.Rails)
            {
                Assert.That(r.Cls, Is.EqualTo(RailClass.Low));
                Assert.That(r.Length, Is.EqualTo(10.8).Within(0.002));
                Assert.That(r.SourceIds.Length, Is.EqualTo(5));
            }
            var slots = t.Slots.Where(s => s.RailId == t.Rails[0].Id).OrderBy(s => s.TMm).ToList();
            for (int i = 1; i < slots.Count; i++) Assert.That(slots[i].TMm - slots[i - 1].TMm, Is.LessThanOrEqualTo(1500 + 1));
        }

        [Test]
        public void RotatedBoxRailsFollowItsFaces()
        {
            const double c30 = 0.8660254037844387;
            var t = Fx.Build("t", new[] { Fx.Rotated("r", 0, 0, 6, 1, 1.2, c30, -0.5) });
            Assert.That(t.Rails.Count, Is.EqualTo(4));
            var lng = t.Rails.Where(r => r.Length > 4).ToList();
            Assert.That(lng.Count, Is.EqualTo(2));
            foreach (var r in lng)
            {
                Assert.That(Math.Abs(r.Nx * c30 + r.Nz * -0.5), Is.LessThan(1e-4), "long faces are normal to local x");
                Assert.That(r.Length, Is.EqualTo(6).Within(0.003));
            }
            foreach (var s in t.Slots) Assert.That(CoverMath.Inside(s.X, s.Z, new Obb2(0, 0, c30, -0.5, 3, 0.5), 0.3), Is.False);
        }

        [Test]
        public void HollowShellDropsInteriorFacesWithFootprint()
        {
            var (sources, footprint) = Fx.Shell();
            var withFp = Fx.Build("t", sources, interiors: new[] { footprint });
            var noFp = Fx.Build("t", sources);
            Assert.That(withFp.Rails.Count, Is.EqualTo(4));
            Assert.That(withFp.Stats.InteriorFaces, Is.EqualTo(4));
            Assert.That(withFp.Rails.All(r => r.EndA == EndKind.Convex && r.EndB == EndKind.Convex), Is.True);
            Assert.That(noFp.Rails.Count, Is.EqualTo(8), "without the footprint the inside faces are rails");
            Assert.That(noFp.Rails.Count(r => r.EndA == EndKind.Concave && r.EndB == EndKind.Concave), Is.EqualTo(4), "inside walls end in concave corners");
        }

        [Test]
        public void InsideCornerHasConcaveEnd()
        {
            var t = Fx.Build("t", Fx.InsideCorner());
            var inner = RailFacing(t, 0, 1);
            Assert.That(inner.EndB, Is.EqualTo(EndKind.Concave));
            Assert.That(inner.Bx, Is.EqualTo(0.3).Within(0.002), "the rail stops clipInflate past the other wall");
            Assert.That(inner.EndA, Is.Not.EqualTo(EndKind.Concave));
        }

        [Test]
        public void CratePropsGetOneSlotPerFaceAndVaultableAlongTheShortDepth()
        {
            var t = Fx.Build("t", Fx.Crates());
            Assert.That(t.Rails.Count, Is.EqualTo(12));
            Assert.That(t.Slots.Count, Is.EqualTo(12));
            Assert.That(t.Slots.All(s => s.Priority == 1 && s.Cls == RailClass.Low), Is.True);
            // COVER_PLAN §5.2: vaultable when the depth is <= 1.2 m; a 1.2 x 1.0 crate is 1.0 m deep across its long faces and 1.2 m across its short ones.
            Assert.That(t.Rails.Select(r => r.DepthMm).Distinct().OrderBy(d => d), Is.EqualTo(new[] { 1000, 1200 }));
            Assert.That(t.Rails.All(r => r.Vaultable), Is.True, "both depths are within vaultDepth");
        }

        [Test]
        public void BarrierIsLowVaultableCover()
        {
            var t = Fx.Build("t", Fx.Barrier());
            Assert.That(t.Rails.Count, Is.EqualTo(2));
            Assert.That(t.Rails.All(r => r.Cls == RailClass.Low && r.Vaultable), Is.True);
            Assert.That(t.Slots.All(s => s.HidePosture == "low-hide" && s.Shoot != 0), Is.True, "low cover can pop and shoot");
        }

        [TestCase("bin", 0, TestName = "Props_BinIsConcealmentRail")]
        [TestCase("bench", -1, TestName = "Props_BenchIsNotCover")]
        [TestCase("fence", 0, TestName = "Props_FenceIsConcealmentRail")]
        [TestCase("dumpster", 2, TestName = "Props_DumpsterIsCover")]
        public void PropUsesFromConfig(string kind, int expect)
        {
            var t = Fx.Build("t", new[] { Fx.Prop("p", kind, 0, 0, 1.8, 1.0, 1.25) });
            if (expect < 0) { Assert.That(t.Rails, Is.Empty); return; }
            Assert.That(t.Rails, Is.Not.Empty);
            if (expect == 0)
            {
                Assert.That(t.Rails.All(r => r.Cls == RailClass.Conceal), Is.True);
                Assert.That(t.Slots, Is.Empty, "concealment never gets NPC slots");
            }
            else Assert.That(t.Rails.All(r => r.Cls == RailClass.Low), Is.True);
        }

        [Test]
        public void FilterRulesPitchedRaisedShortPole()
        {
            var cfg = Fx.Cfg;
            var pitched = CoverSources.FromBox("pitch", SourceKind.Structure, 0, 2, 0, 4, 4, 4, 1, 0, 0.3, true, cfg);
            var raised = CoverSources.FromBox("raised", SourceKind.Building, 0, 3, 0, 4, 2, 4, 1, 0, 0, true, cfg);
            var shortB = Fx.Box("short", 0, 0, 4, 4, 0.6);
            var pole = Fx.Box("pole", 0, 0, 0.3, 0.3, 4);
            Assert.That(CoverSources.Filter(pitched, 0, cfg), Is.EqualTo(SourceFilter.Pitched));
            Assert.That(CoverSources.Filter(raised, 0, cfg), Is.EqualTo(SourceFilter.Raised));
            Assert.That(CoverSources.Filter(shortB, 0, cfg), Is.EqualTo(SourceFilter.Short));
            Assert.That(CoverSources.Filter(pole, 0, cfg), Is.EqualTo(SourceFilter.Pole));
            var t = Fx.Build("t", new[] { pitched, raised, shortB, pole });
            Assert.That(t.Rails, Is.Empty, "no rails from pitched, raised, short or pole sources");
            Assert.That(t.Stats.Pitched + t.Stats.Raised + t.Stats.Short + t.Stats.Poles, Is.EqualTo(4));
        }

        [Test]
        public void PolesAndShortBoxesStillBlockRailsNextToThem()
        {
            // A lamp (blocker) standing against a wall splits the stand line around it.
            var wall = Fx.Box("w", 0, 0, 12, 0.3, 2.5);
            var lamp = Fx.Prop("lamp", "lamp", 0, 0.45, 0.25, 0.25, 4);
            var t = Fx.Build("t", new[] { wall, lamp });
            var north = t.Rails.Where(r => r.Nz > 0.9).ToList();
            Assert.That(north.Count, Is.EqualTo(2), "the lamp splits the north rail");
            foreach (var s in t.Slots) Assert.That(CoverMath.Inside(s.X, s.Z, lamp.Box, 0.3), Is.False);
        }

        [Test]
        public void WaterEdgeBlockedAreaGetsNoSlots()
        {
            var wall = Fx.Box("w", 0, 0, 12, 0.3, 1.2);
            var water = new Obb2(3, 2, 1, 0, 3, 2); // x 0..6, z 0..4
            var t = Fx.Build("t", new[] { wall }, blocked: new[] { water });
            foreach (var s in t.Slots) Assert.That(CoverMath.Inside(s.X, s.Z, water), Is.False, s.Id);
            var north = t.Rails.Where(r => r.Nz > 0.9).ToList();
            Assert.That(north.Count, Is.EqualTo(1));
            Assert.That(Math.Max(north[0].Ax, north[0].Bx), Is.LessThan(0.01), "the north rail stops at the water");
        }

        [Test]
        public void SlotsNeverInsideInflatedSources()
        {
            var worlds = new List<List<CoverSource>> { Fx.Corner(), Fx.PartyWall(), Fx.Panels(), Fx.Shell().sources, Fx.Crates(), Fx.InsideCorner(), Fx.Barrier() };
            foreach (var w in worlds)
            {
                var t = Fx.Build("t", w);
                foreach (var s in t.Slots) Assert.That(Fx.InsideAny(s, w, Fx.Cfg.heights.capsuleRadius - 0.01), Is.False, s.Id);
            }
        }

        [Test]
        public void SubCellCapKeepsCornersFirst()
        {
            var cfg = new CoverConfig();
            cfg.generation.subCellCap = 6;
            // Five panels well inside one 24 m sub-cell.
            var panels = Enumerable.Range(0, 5).Select(i => Fx.Box($"p{i}", 2 + i * 2.2, 5, 2, 0.25, 1.2, kind: SourceKind.Wall)).ToList();
            Assert.That(Fx.Build("t", panels).Slots.Count, Is.EqualTo(16));
            var t = Fx.Build("t", panels, cfg: cfg);
            Assert.That(t.Slots.Count, Is.EqualTo(6));
            Assert.That(t.Slots.Count(s => s.Priority == 0), Is.EqualTo(4), "all four end slots survive the cap");
            Assert.That(t.Stats.Capped, Is.EqualTo(10));
        }

        [Test]
        public void HidePostureFollowsLip()
        {
            // Lip 1.5 m: high class (≥ 1.35) but hides only crouched (< 1.80); lip 2.5 m hides standing.
            var t = Fx.Build("t", new[] { Fx.Box("a", 0, 0, 6, 1, 1.5), Fx.Box("b", 20, 0, 6, 1, 2.5) });
            Assert.That(t.Slots.Where(s => s.SourceId == "a").All(s => s.Cls == RailClass.High && s.HidePosture == "low-hide"), Is.True);
            Assert.That(t.Slots.Where(s => s.SourceId == "b").All(s => s.Cls == RailClass.High && s.HidePosture == "high-hide"), Is.True);
        }

        [Test]
        public void RaisedFloorFromFloorAt()
        {
            var input = new CoverTileInput { TileId = "t", Own = new List<CoverSource> { Fx.Box("b", 0, 0, 6, 1, 1.2, y0: 0.16) }, FloorAt = (x, z) => 0.16 };
            var t = new CoverGenerator(Fx.Cfg).Build(input);
            Assert.That(t.Rails, Is.Not.Empty);
            Assert.That(t.Rails.All(r => r.YMm == 160 && r.Lip > 1.19 && r.Lip < 1.21), Is.True);
        }
    }
}
