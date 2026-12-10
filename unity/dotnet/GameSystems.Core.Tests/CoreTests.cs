using System;
using GameSystems.Core;
using NUnit.Framework;

namespace GameSystems.Core.Tests
{
    public class Mulberry32Tests
    {
        // Goldens from extensions/world-layout/geometry.js mulberry32(seed), first five values.
        [TestCase(1, new[] { 0.6270739405881613, 0.002735721180215478, 0.5274470399599522, 0.9810509674716741, 0.9683778982143849 })]
        [TestCase(42, new[] { 0.6011037519201636, 0.44829055899754167, 0.8524657934904099, 0.6697340414393693, 0.17481389874592423 })]
        [TestCase(20261209, new[] { 0.019491394516080618, 0.49587134132161736, 0.4658929107245058, 0.3634246445726603, 0.7807499496266246 })]
        public void MatchesTheJsGenerator(int seed, double[] expected)
        {
            var rng = new Mulberry32(seed);
            foreach (double value in expected) Assert.That(rng.NextDouble(), Is.EqualTo(value).Within(0));
        }
    }

    public class OriginShiftTests
    {
        [Test]
        public void StaysPutInsideTheCellAndJumpsWholeCellsOutside()
        {
            var o = new OriginShift(768, 64);
            Assert.IsFalse(o.Update(400, -400, out _, out _));
            Assert.IsTrue(o.Update(460, 0, out double sx, out double sz));
            Assert.AreEqual(768, sx);
            Assert.AreEqual(0, sz);
            o.ToLocal(460, 0, out float x, out _);
            Assert.AreEqual(460 - 768, x, 1e-4);
        }

        [Test]
        public void KeepsSubMillimetreAccuracyFarAway()
        {
            var o = new OriginShift();
            double far = 12_345.6789;
            o.Update(far, far, out _, out _);
            o.ToLocal(far + 0.0004, far, out float x, out _);
            o.ToWorld(x, 0, out double back, out _);
            Assert.That(Math.Abs(back - (far + 0.0004)), Is.LessThan(1e-3));
        }

        [Test]
        public void RejectsBadSizes()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new OriginShift(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new OriginShift(100, 50));
        }
    }
}

namespace GameSystems.Core.Tests
{
    public class JsFrameTests
    {
        static readonly double[] Yaws = { 0, 0.3, Math.PI / 2, 1.571, 3.142, -Math.PI / 2, -2.5, Math.PI, -Math.PI, 7.0 };

        [Test]
        public void NegatesXOnlyAndIsItsOwnInverse()
        {
            JsFrame.ToUnity(227.719, 0.16, 260.279, out double x, out double y, out double z);
            Assert.AreEqual(-227.719, x);
            Assert.AreEqual(0.16, y);
            Assert.AreEqual(260.279, z);
            JsFrame.FromUnity(x, y, z, out double jx, out double jy, out double jz);
            Assert.AreEqual(227.719, jx);
            Assert.AreEqual(0.16, jy);
            Assert.AreEqual(260.279, jz);
        }

        [Test]
        public void APointAlongTheJsYawLandsAlongTheUnityYaw()
        {
            foreach (double yaw in Yaws)
            {
                // JS: one metre ahead of (10, 0, 20) along yaw is (10 + sin yaw, 0, 20 + cos yaw).
                JsFrame.ToUnity(10 + Math.Sin(yaw), 0, 20 + Math.Cos(yaw), out double ax, out _, out double az);
                JsFrame.ToUnity(10, 0, 20, out double px, out _, out double pz);
                double u = JsFrame.YawToUnity(yaw);
                // Unity: Quaternion.Euler(0, θ, 0) * Vector3.forward = (sin θ, 0, cos θ).
                Assert.That(ax - px, Is.EqualTo(Math.Sin(u)).Within(1e-12), $"yaw {yaw}");
                Assert.That(az - pz, Is.EqualTo(Math.Cos(u)).Within(1e-12), $"yaw {yaw}");
                Assert.That(Math.Abs(JsFrame.AngleDelta(JsFrame.YawFromUnity(u), yaw)), Is.LessThan(1e-12), $"yaw {yaw}");
            }
        }

        [Test]
        public void WrapsYawIntoMinusPiToPi()
        {
            foreach (double yaw in Yaws)
            {
                double w = JsFrame.WrapRadians(yaw);
                Assert.That(w, Is.GreaterThanOrEqualTo(-Math.PI).And.LessThan(Math.PI));
                Assert.That(Math.Abs(Math.Sin(w) - Math.Sin(yaw)) + Math.Abs(Math.Cos(w) - Math.Cos(yaw)), Is.LessThan(1e-12));
            }
            Assert.That(JsFrame.YawToUnityDegrees(Math.PI / 2), Is.EqualTo(-90).Within(1e-12));
        }

        [Test]
        public void RectsKeepTheirMinimumCornerFirst()
        {
            JsFrame.RectToUnity(10, 20, 30, 50, out double x0, out double z0, out double x1, out double z1);
            Assert.AreEqual(new[] { -30.0, 20, -10, 50 }, new[] { x0, z0, x1, z1 });
        }
    }
}
