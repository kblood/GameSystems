using System;
using System.Linq;
using GameSystems.Signage;
using NUnit.Framework;

namespace GameSystems.Signage.Tests
{
    static class Fixtures
    {
        // A tiny monospaced font: cap height 0.7 em, every glyph 0.6 em wide with a 0.5 em quad, space blank, a kerning pair A-V.
        public static SignFont Font()
        {
            var glyphs = string.Join(",", Enumerable.Range(32, 95).Select(c => c == 32
                ? "{\"c\":32,\"advance\":0.25}"
                : $"{{\"c\":{c},\"advance\":0.6,\"plane\":[0.05,-0.1,0.55,0.8],\"uv\":[0.1,0.2,0.3,0.4]}}"));
            return SignFont.Parse("{\"schema\":\"gamesystems.sign-font.v1\",\"atlas\":{\"width\":1024,\"height\":512},"
                + "\"ascender\":0.93,\"descender\":-0.27,\"lineHeight\":1.2,\"capHeight\":0.7,"
                + $"\"glyphs\":[{glyphs}],\"kerning\":[[65,86,-0.1]]}}");
        }

        public const string Signs = @"{
          ""schema"": ""opencity-unity.signs.v1"",
          ""signs"": [
            { ""id"": ""fascia:shop-market"", ""kind"": ""fascia"", ""text"": ""Wren Corner Market"", ""colour"": ""#3f7a6c"", ""site"": ""Wren Plaza Row"",
              ""box"": { ""x"": 72.97, ""y"": 4.62, ""z"": 99.491, ""width"": 19.4, ""height"": 0.82, ""depth"": 0.18, ""yaw"": 3.142 },
              ""inside"": [78.97, 108.941], ""door"": [72.97, 98.291] },
            { ""id"": ""station-band:1_1"", ""kind"": ""station-band"", ""text"": ""Wren Police Station"", ""colour"": ""#1d3f7a"",
              ""box"": { ""x"": 227.719, ""y"": 9.16, ""z"": 143.221, ""width"": 52, ""height"": 1.2, ""depth"": 0.12, ""yaw"": 0 },
              ""inside"": [227.719, 155.241] },
            { ""id"": ""fascia:respray"", ""kind"": ""fascia"", ""text"": ""Slant Motor Works"", ""colour"": ""#346052"",
              ""box"": { ""x"": 221.219, ""y"": 4.62, ""z"": 119.891, ""width"": 12.4, ""height"": 0.82, ""depth"": 0.18, ""yaw"": 0 },
              ""inside"": [227.719, 111.441] }
          ]
        }";
    }

    public class FontTests
    {
        [Test]
        public void ParsesMetricsGlyphsAndKerning()
        {
            var f = Fixtures.Font();
            Assert.That(f.CapHeight, Is.EqualTo(0.7));
            Assert.That(f.AtlasWidth, Is.EqualTo(1024));
            Assert.That(f.Glyph(' ').Visible, Is.False);
            Assert.That(f.Glyph('H').Visible, Is.True);
            Assert.That(f.Kern('A', 'V'), Is.EqualTo(-0.1));
            Assert.That(f.Kern('V', 'A'), Is.EqualTo(0));
            Assert.That(f.Width("AV"), Is.EqualTo(1.1).Within(1e-12));
            Assert.That(f.Width("H H", 0.1), Is.EqualTo(0.6 + 0.25 + 0.6 + 0.2).Within(1e-12));
            Assert.That(f.Glyph('\u2603'), Is.SameAs(f.Glyph('?')), "a missing character draws as '?'");
        }

        [Test]
        public void RefusesAnotherSchema() =>
            Assert.Throws<FormatException>(() => SignFont.Parse("{\"schema\":\"x\",\"capHeight\":0.7,\"lineHeight\":1.2,\"glyphs\":[]}"));
    }

    public class PlacementTests
    {
        static void Normal(SignFace f, double x, double z)
        {
            Assert.That(f.NormalX, Is.EqualTo(x).Within(1e-3));
            Assert.That(f.NormalZ, Is.EqualTo(z).Within(1e-3));
        }

        [Test]
        public void FaceIsAwayFromTheBuildingWhateverTheYaw()
        {
            var signs = SignSet.Parse(Fixtures.Signs, "opencity-unity.signs.v1");
            // plaza row: yaw pi, building to +z: faces -z, onto the plaza where the door is
            var market = signs[0].Face();
            Normal(market, 0, -1);
            Assert.That(market.Z, Is.EqualTo(99.491 - 0.09 - SignPlacement.Lift).Within(1e-3));
            Assert.That(market.Width, Is.EqualTo(19.4));
            Assert.That(market.Height, Is.EqualTo(0.82));
            Assert.That(Math.Abs(market.Z - 98.291), Is.LessThan(Math.Abs(99.491 - 98.291)), "the face is on the door's side");
            // the station band has yaw 0 but faces -z (the building is to +z)
            Normal(signs[1].Face(), 0, -1);
            // the service row: yaw 0, building to -z: faces +z
            var slant = signs[2].Face();
            Normal(slant, 0, 1);
            Assert.That(slant.Z, Is.GreaterThan(119.891));
        }

        [Test]
        public void ReadersRightIsToTheirRight()
        {
            // A face looking -z (north, toward a reader standing north of it): the reader looks +z (south); with x east, z south and
            // y up (right-handed), facing south puts west on the right: -x.
            var f = SignPlacement.Face(new SignBoard(0, 3, 0, 4, 1, 0.2, 0), 0, 5);
            Assert.That(f.RightX, Is.EqualTo(-1).Within(1e-12));
            Assert.That(f.RightZ, Is.EqualTo(0).Within(1e-12));
            f.Point(2, 0.5, out var x, out var y, out var z);
            Assert.That(x, Is.EqualTo(-2).Within(1e-9));
            Assert.That(y, Is.EqualTo(3.5).Within(1e-9));
            Assert.That(z, Is.EqualTo(-0.1 - SignPlacement.Lift).Within(1e-9));
        }

        [Test]
        public void FaceTowardAndSides()
        {
            var b = new SignBoard(10, 3, 20, 5.6, 1, 0.12, 0);
            Normal(SignPlacement.FaceToward(b, Math.PI), 0, -1);
            Normal(SignPlacement.FaceToward(b, 0.2), 0, 1);
            var sides = SignPlacement.Sides(new SignBoard(0, 2, 0, 3.2, 0.4, 2.6, Math.PI / 2));
            Assert.That(sides.Length, Is.EqualTo(4));
            Normal(sides[0], 1, 0);
            Assert.That(sides[0].Width, Is.EqualTo(3.2));
            Assert.That(sides[0].X, Is.EqualTo(1.3 + SignPlacement.Lift).Within(1e-9));
            Normal(sides[1], 0, -1);
            Assert.That(sides[1].Width, Is.EqualTo(2.6));
            Assert.That(sides[1].Z, Is.EqualTo(-1.6 - SignPlacement.Lift).Within(1e-9));
            Normal(sides[2], -1, 0);
            Normal(sides[3], 0, 1);
        }
    }

    public class LayoutTests
    {
        [Test]
        public void OneLineFillsTheHeightAndStaysInsideTheMargins()
        {
            var f = Fixtures.Font();
            var t = SignLayout.Fit(f, "Wren Corner Market", 19.4, 0.82);
            Assert.That(t.Lines, Is.EqualTo(new[] { "Wren Corner Market" }));
            Assert.That(t.Cap, Is.EqualTo(0.82 * 0.56).Within(1e-9));
            Assert.That(t.Quads.Count, Is.EqualTo(16), "two spaces draw nothing");
            double pad = 0.5 * 0.82;
            Assert.That(t.Quads.Min(q => q.X0 + 0.05 * t.Size), Is.GreaterThanOrEqualTo(-19.4 / 2 + pad - 1e-9));
            Assert.That(t.Quads.Max(q => q.X1 - 0.05 * t.Size), Is.LessThanOrEqualTo(19.4 / 2 - pad + 1e-9));
            // centred: the set width is symmetric about u = 0, the cap height about v = 0
            Assert.That(t.Quads.Min(q => q.X0) + t.Quads.Max(q => q.X1), Is.EqualTo(0).Within(0.2 * t.Size));
            Assert.That(t.Quads[0].Y0 + 0.1 * t.Size, Is.EqualTo(-t.Cap / 2).Within(1e-9));
            Assert.That(t.Quads[0].U0, Is.EqualTo(0.1));
        }

        [Test]
        public void LongNamesShrinkToTheWidthOrWrap()
        {
            var f = Fixtures.Font();
            var shrunk = SignLayout.Fit(f, "Cask & Crown Liquor", 6.0, 0.82, new SignStyle { Wrap = false });
            Assert.That(shrunk.Lines.Count, Is.EqualTo(1));
            Assert.That(shrunk.Width, Is.LessThanOrEqualTo(6.0 - 2 * 0.41 + 1e-9));
            Assert.That(shrunk.Cap, Is.LessThan(0.82 * 0.56));

            var wrapped = SignLayout.Fit(f, "Lantern Fuel Stop and Car Wash", 4, 1.6, new SignStyle { MinCap = 0.3 });
            Assert.That(wrapped.Lines.Count, Is.EqualTo(2));
            Assert.That(wrapped.Height, Is.LessThanOrEqualTo(1.6 * 0.84 + 1e-9));
            var single = SignLayout.Fit(f, "Lantern Fuel Stop and Car Wash", 4, 1.6, new SignStyle { Wrap = false });
            Assert.That(wrapped.Cap, Is.GreaterThan(single.Cap));
            Assert.That(wrapped.Lines[0].Length + wrapped.Lines[1].Length, Is.EqualTo("Lantern Fuel Stop and Car Wash".Length - 1));
        }

        [Test]
        public void UpperAndEmpty()
        {
            var f = Fixtures.Font();
            Assert.That(SignLayout.Fit(f, "police", 3.6, 1.2, new SignStyle { Upper = true }).Lines[0], Is.EqualTo("POLICE"));
            Assert.That(SignLayout.Fit(f, "  ", 3.6, 1.2).Quads, Is.Empty);
            Assert.That(SignLayout.Fit(f, "X", 0, 1.2).Quads, Is.Empty);
        }

        [Test]
        public void KerningTightensThePair()
        {
            var f = Fixtures.Font();
            var av = SignLayout.Fit(f, "AV", 100, 1, new SignStyle { Tracking = 0 });
            var ax = SignLayout.Fit(f, "AX", 100, 1, new SignStyle { Tracking = 0 });
            Assert.That(av.Quads[1].X0 - av.Quads[0].X0, Is.EqualTo(0.5 * av.Size).Within(1e-9));
            Assert.That(ax.Quads[1].X0 - ax.Quads[0].X0, Is.EqualTo(0.6 * ax.Size).Within(1e-9));
        }
    }

    public class CullingTests
    {
        [Test]
        public void MinimalDropsLetteringPast40Metres()
        {
            int minimal = SignCulling.TierIndex("MINIMAL"), high = SignCulling.TierIndex("high");
            Assert.That(minimal, Is.EqualTo(0));
            Assert.That(high, Is.EqualTo(3));
            Assert.That(SignCulling.TierIndex("ULTRA"), Is.EqualTo(3));
            Assert.That(SignCulling.Range(minimal, 0.46), Is.EqualTo(40));
            Assert.That(SignCulling.Range(minimal, 0.9), Is.EqualTo(40), "never past 40 m on MINIMAL");
            Assert.That(SignCulling.Range(minimal, 0.1), Is.EqualTo(24).Within(1e-9), "small lettering goes sooner");
            Assert.That(SignCulling.Range(high, 0.45), Is.EqualTo(160));
            Assert.That(SignCulling.Range(high, 0.9), Is.EqualTo(240));
            Assert.That(SignCulling.Visible(false, 39, 40), Is.True);
            Assert.That(SignCulling.Visible(false, 41, 40), Is.False);
        }

        [Test]
        public void HysteresisKeepsASignAtTheEdgeSteady()
        {
            Assert.That(SignCulling.Visible(true, 42, 40), Is.True);
            Assert.That(SignCulling.Visible(true, 43.3, 40), Is.False);
            Assert.That(SignCulling.Visible(false, 40.5, 40), Is.False);
        }
    }

    public class InkAndDataTests
    {
        [Test]
        public void DarkInkOnLightBoards()
        {
            Assert.That(SignInk.Dark(SignInk.Rgb("#e0a23a")), Is.True, "Gullet Burger's amber");
            Assert.That(SignInk.Dark(SignInk.Rgb("#ff8a1f")), Is.True, "a dealer orange");
            Assert.That(SignInk.Dark(SignInk.Rgb("3f7a6c")), Is.False);
            Assert.That(SignInk.Dark(SignInk.Rgb("#4a8f86")), Is.False, "a mid teal keeps light lettering");
            Assert.That(SignInk.Dark(SignInk.Rgb("#1d3f7a")), Is.False);
            Assert.Throws<FormatException>(() => SignInk.Rgb("#fff"));
        }

        [Test]
        public void SignSetRefusesBadData()
        {
            Assert.Throws<FormatException>(() => SignSet.Parse(Fixtures.Signs, "gamesystems.other.v1"));
            Assert.Throws<FormatException>(() => SignSet.Parse("{\"signs\":[{\"id\":\"a\",\"text\":\"A\",\"box\":{\"x\":0,\"y\":0,\"z\":0,\"width\":0,\"height\":1,\"depth\":0.1},\"inside\":[0,1]}]}"));
            const string one = "{\"id\":\"a\",\"text\":\"A\",\"box\":{\"x\":0,\"y\":0,\"z\":0,\"width\":1,\"height\":1,\"depth\":0.1},\"inside\":[0,1]}";
            Assert.Throws<FormatException>(() => SignSet.Parse("{\"signs\":[" + one + "," + one + "]}"));
            var s = SignSet.Parse("{\"signs\":[" + one + "]}");
            Assert.That(s[0].Board.Yaw, Is.EqualTo(0));
            Assert.That(s[0].Kind, Is.EqualTo(""));
            Assert.Throws<FormatException>(() => SignJson.Parse("{\"a\":1"));
        }
    }
}
