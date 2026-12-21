using System;
using System.Collections.Generic;

namespace GameSystems.Signage
{
    /// <summary>One glyph of a sign font, in em units (y up from the baseline, the pen at 0).</summary>
    public sealed class SignGlyph
    {
        public int Code;
        /// <summary>Pen advance to the next glyph.</summary>
        public double Advance;
        /// <summary>False for a blank (the space): it advances but draws nothing.</summary>
        public bool Visible;
        /// <summary>The quad from the pen on the baseline: left, bottom, right, top.</summary>
        public double Left, Bottom, Right, Top;
        /// <summary>The quad's atlas rectangle in UV, v up.</summary>
        public double U0, V0, U1, V1;
    }

    /// <summary>
    /// The metrics of a glyph atlas for sign lettering (schema gamesystems.sign-font.v1, written by a baking tool such as
    /// OpenCityUnity's tools/signs/sign_atlas.py): ascender, descender, line height and cap height in em, per glyph its
    /// advance, quad and atlas rectangle, and pair kerning. A character the atlas lacks is drawn as '?' (or skipped when that is
    /// missing too).
    /// </summary>
    public sealed class SignFont
    {
        public const string Schema = "gamesystems.sign-font.v1";

        public double Ascender, Descender, LineHeight, CapHeight;
        public int AtlasWidth, AtlasHeight;
        public readonly Dictionary<int, SignGlyph> Glyphs = new Dictionary<int, SignGlyph>();
        readonly Dictionary<long, double> kerning = new Dictionary<long, double>();

        public static SignFont Parse(string json)
        {
            var root = SignJson.Obj(SignJson.Parse(json), "sign font");
            if (SignJson.Str(root, "schema") != Schema) throw new FormatException($"sign font: schema is not {Schema}");
            var font = new SignFont
            {
                Ascender = SignJson.Num(root, "ascender"),
                Descender = SignJson.Num(root, "descender"),
                LineHeight = SignJson.Num(root, "lineHeight"),
                CapHeight = SignJson.Num(root, "capHeight"),
            };
            if (root.TryGetValue("atlas", out var a) && a is Dictionary<string, object> atlas)
            {
                font.AtlasWidth = (int)SignJson.Num(atlas, "width", 0);
                font.AtlasHeight = (int)SignJson.Num(atlas, "height", 0);
            }
            if (font.CapHeight <= 0 || font.LineHeight <= 0) throw new FormatException("sign font: no cap height or line height");
            foreach (var g in SignJson.Arr(root, "glyphs"))
            {
                var o = SignJson.Obj(g, "glyph");
                var glyph = new SignGlyph { Code = (int)SignJson.Num(o, "c"), Advance = SignJson.Num(o, "advance") };
                if (o.TryGetValue("plane", out var plane) && plane != null)
                {
                    var p = SignJson.Nums(plane, 4, "plane");
                    var uv = SignJson.Nums(o.TryGetValue("uv", out var u) ? u : null, 4, "uv");
                    glyph.Visible = true;
                    glyph.Left = p[0]; glyph.Bottom = p[1]; glyph.Right = p[2]; glyph.Top = p[3];
                    glyph.U0 = uv[0]; glyph.V0 = uv[1]; glyph.U1 = uv[2]; glyph.V1 = uv[3];
                }
                font.Glyphs[glyph.Code] = glyph;
            }
            if (root.TryGetValue("kerning", out var k) && k is List<object> pairs)
                foreach (var pair in pairs)
                {
                    var n = SignJson.Nums(pair, 3, "kerning pair");
                    font.kerning[Key((int)n[0], (int)n[1])] = n[2];
                }
            return font;
        }

        static long Key(int a, int b) => ((long)a << 32) | (uint)b;

        /// <summary>The glyph drawn for <paramref name="c"/>: its own, else '?', else null.</summary>
        public SignGlyph Glyph(char c) =>
            Glyphs.TryGetValue(c, out var g) ? g : Glyphs.TryGetValue('?', out var q) ? q : null;

        /// <summary>Pair kerning in em between two characters (0 when the font has none).</summary>
        public double Kern(char a, char b) => kerning.TryGetValue(Key(a, b), out var v) ? v : 0;

        /// <summary>Set width of <paramref name="text"/> in em: advances, kerning and <paramref name="tracking"/> between glyphs.</summary>
        public double Width(string text, double tracking = 0)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            double w = 0;
            for (int i = 0; i < text.Length; i++)
            {
                var g = Glyph(text[i]);
                if (g == null) continue;
                w += g.Advance;
                if (i + 1 < text.Length) w += Kern(text[i], text[i + 1]) + tracking;
            }
            return w;
        }
    }
}
