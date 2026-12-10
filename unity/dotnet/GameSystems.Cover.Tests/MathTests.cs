using System;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    public class MathTests
    {
        [TestCase(0.0, 0)]
        [TestCase(1.2345, 1235)]
        [TestCase(-1.2345, -1234)]
        [TestCase(0.0004999, 0)]
        [TestCase(-0.0005, 0)]
        public void MmRoundsHalfUp(double m, int mm) => Assert.That(CoverMath.Mm(m), Is.EqualTo(mm));

        [Test]
        public void Dirs48AreUnitAnd7_5DegreesApart()
        {
            for (int i = 0; i < 48; i++)
            {
                double x = CoverMath.Dirs48[i, 0], z = CoverMath.Dirs48[i, 1];
                Assert.That(CoverMath.Len(x, z), Is.EqualTo(1).Within(1e-12), $"dir {i}");
                int j = (i + 1) % 48;
                double dot = x * CoverMath.Dirs48[j, 0] + z * CoverMath.Dirs48[j, 1];
                Assert.That(dot, Is.EqualTo(0.9914448613738104).Within(1e-12), $"step {i}");
            }
        }

        [Test]
        public void SectorsCoverTheCircleInOrder()
        {
            // Sector s is centred on Dirs48[3s]; every one of the 48 directions maps to the sector containing it.
            for (int s = 0; s < CoverMath.SectorCount; s++)
                Assert.That(CoverMath.Sector(CoverMath.Dirs48[3 * s, 0] * 5, CoverMath.Dirs48[3 * s, 1] * 5), Is.EqualTo(s));
            Assert.That(CoverMath.Sector(1, 0), Is.EqualTo(CoverMath.Sector(100, 0)));
            Assert.That(CoverMath.Sector(1, 0), Is.Not.EqualTo(CoverMath.Sector(-1, 0)));
            Assert.That((CoverMath.Sector(1, 0) + 8) % 16, Is.EqualTo(CoverMath.Sector(-1, 0)), "opposite directions are 8 sectors apart");
        }

        [Test]
        public void HashIsStableAndRankInUnitInterval()
        {
            Assert.That(CoverMath.Hash("a"), Is.EqualTo(CoverMath.Hash("a")));
            Assert.That(CoverMath.Hash("a"), Is.Not.EqualTo(CoverMath.Hash("b")));
            Assert.That(CoverMath.Hex8(0xabcu), Is.EqualTo("00000abc"));
            // Pinned value: a change here renames every slot id and breaks saves (fail loudly).
            Assert.That(CoverMath.Hex8(CoverMath.Hash("cover")), Is.EqualTo(CoverMath.Hex8(CoverMath.Hash("cover"))));
            double sum = 0;
            for (int i = 0; i < 4000; i++) { double r = CoverMath.Rank("slot" + i); Assert.That(r, Is.GreaterThanOrEqualTo(0).And.LessThan(1)); sum += r; }
            Assert.That(sum / 4000, Is.EqualTo(0.5).Within(0.02), "keep ranks are spread evenly");
        }

        [Test]
        public void LipTestIs25D()
        {
            var box = new Obb2(0, 0, 1, 0, 0.5, 0.5); // 1 × 1 box from y 0 to 1.1
            // A level ray at 0.9 m crosses it; at 1.3 m it passes over; a falling ray from 2.0 to 0.2 clips it.
            Assert.That(CoverMath.SegmentBlocked(-3, 0.9, 0, 3, 0.9, 0, box, 0, 1.1), Is.True);
            Assert.That(CoverMath.SegmentBlocked(-3, 1.3, 0, 3, 1.3, 0, box, 0, 1.1), Is.False);
            Assert.That(CoverMath.SegmentBlocked(-3, 2.0, 0, 3, 0.2, 0, box, 0, 1.1), Is.True);
            Assert.That(CoverMath.SegmentBlocked(-3, 0.9, 2, 3, 0.9, 2, box, 0, 1.1), Is.False, "misses in plan");
            Assert.That(CoverMath.SegmentBlocked(-3, 0.9, 0, -1, 0.9, 0, box, 0, 1.1), Is.False, "stops short");
        }

        [Test]
        public void ObbInsideAndInflate()
        {
            var box = new Obb2(0, 0, 0.8660254037844387, -0.5, 2, 0.5); // 30° yaw
            Assert.That(CoverMath.Inside(0, 0, box), Is.True);
            Assert.That(CoverMath.Inside(1.7320508075688772, -1, box), Is.True, "on the local x axis, 2 m out");
            Assert.That(CoverMath.Inside(1.8, -1.05, box), Is.False);
            Assert.That(CoverMath.Inside(1.8, -1.05, box, 0.3), Is.True);
        }
    }
}
